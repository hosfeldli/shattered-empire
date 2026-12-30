using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Merged vehicle and aircraft LODs (integration pass 2026-12-12; art's tools/blender/se_lod.py). Beyond the
    /// vehicle detail distance (<see cref="VehicleDetailDistance"/>, or at operational zoom) a vehicle is one instance of
    /// its merged <c>&lt;name&gt;_lod1</c> (hull, turret, gun, wheels and track loop baked in the default pose, in the hull's
    /// space) instead of the multi-part detailed model or the MeshKit stand-in; tanks add the matching trim LOD. Each
    /// merged batch carries <c>&lt;name&gt;_lod2</c> as its GPU LOD (<see cref="InstanceBatch.Lods"/>, picked per instance
    /// by eye distance from <see cref="VehicleLodDistances"/>); a batch too small for the GPU path swaps to lod2 as a whole
    /// once the camera is past that distance. A missing <c>_lod1</c> leaves the batch null and the old path draws.
    /// Instances go through the Burst emitter (<see cref="PutLod"/>), targets after the model and stance-ring batches.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        enum VLod
        {
            Tank, TankTrim, Autonomous, AutoTrim, Howitzer, Ifv, Carrier, ArmoredCar, CargoTruck, RocketTruck, AirDefense, Scout, FieldGun,
            Warthog, Bomber, Helicopter, ReconDrone, StrikeDrone,
            // split-turret LODs (motion pass 3, tools/blender/se_lod.py split_turret): hull and running gear, then turret and gun
            TankBase, TankTop, TankTrimBase, TankTrimTop, AutoBase, AutoTop, AutoTrimBase, AutoTrimTop, HowitzerBase, HowitzerTop, IfvBase, IfvTop,
            Technical,   // 2026-12-19
            Jet,         // 2026-12-19: the fighter jet
            AirDefenseBase, AirDefenseTop, AirDefenseGuns,   // aamodel 2026-12-20: the AA gun split three ways (hull, turret + radar, guns)
            ArmoredCarDown, TechnicalDown, ScoutDown,   // fb/gunner 2026-12-30: burning, nobody at the gun (UnitRenderer.GunnerDown.cs)
            Count
        }

        static readonly string[] VLodNames =
        {
            "Tank", "TankTrim", "Autonomous", "AutoTrim", "Howitzer", "Ifv", "Carrier", "ArmoredCar", "CargoTruck", "RocketTruck", "AirDefense", "Scout", "FieldGun",
            "Warthog", "Bomber", "Helicopter", "ReconDrone", "StrikeDrone",
            "TankBase", "TankTop", "TankTrimBase", "TankTrimTop", "AutonomousBase", "AutonomousTop", "AutoTrimBase", "AutoTrimTop", "HowitzerBase", "HowitzerTop", "IfvBase", "IfvTop",
            "Technical",
            "Jet",
            "AirDefenseBase", "AirDefenseTop", "AirDefenseGuns",
            "ArmoredCar", "Technical", "Scout",   // fb/gunner: the same models, the gunner left out as they load
        };

        const int VLodCount = (int)VLod.Count;
        /// <summary>Emitter target of the first merged batch (after the model batches and the six stance-ring batches).</summary>
        const int VLodTarget0 = (int)Model.Count + 6;

        readonly InstanceBatch[] merged = new InstanceBatch[VLodCount];
        readonly Mesh[] mergedFar = new Mesh[VLodCount];
        /// <summary>Eye distance where merged vehicles switch from lod1 to lod2 (GPU path; shared, updated in place by <see cref="ApplyBattleDetail"/>).</summary>
        readonly float[] VehicleLodDistances = { 48f, 1e30f };
        // this frame: merged LODs in use (not -perf-legacy unitlod), and the camera past the lod2 distance (CPU fallback swap)
        bool mergedOn, mergedFarView;

        void CreateMergedLods()
        {
            for (int i = 0; i < VLodCount; i++)
            {
                var lod1 = ModelLibrary.Get(VLodNames[i] + "_lod1");
                if (lod1 == null) continue;   // not authored (or unreadable): the old path draws this type
                var lod2 = ModelLibrary.Get(VLodNames[i] + "_lod2");
                if (i >= (int)VLod.ArmoredCarDown && i <= (int)VLod.ScoutDown)
                {
                    lod1 = GunnerDownMesh(VLodNames[i] + "_lod1", lod1);
                    if (lod2 != null) lod2 = GunnerDownMesh(VLodNames[i] + "_lod2", lod2);
                }
                if (i == (int)VLod.HowitzerTop && !PerfFlags.OffGunLay)
                {
                    // fb/jank: the SP gun's turret without its baked barrel (cut past the cabin face); the barrel is drawn as its
                    // own part and lays for range (UnitRenderer.GunLay.cs)
                    var cut1 = ModelLibrary.GetCut(VLodNames[i] + "_lod1", HowitzerCabinFace);
                    if (cut1 != null)
                    {
                        lod1 = cut1; howitzerTopCut = true;
                        if (lod2 != null) lod2 = ModelLibrary.GetCut(VLodNames[i] + "_lod2", HowitzerCabinFace) ?? lod2;
                    }
                }
                bool trim = i == (int)VLod.TankTrim || i == (int)VLod.AutoTrim || i == (int)VLod.TankTrimBase || i == (int)VLod.TankTrimTop
                    || i == (int)VLod.AutoTrimBase || i == (int)VLod.AutoTrimTop;
                merged[i] = new InstanceBatch(lod1, RenderResources.UnitInstanced, 64)
                {
                    Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f),
                    Buffering = 3,   // rewritten every frame
                    Shadows = trim ? ShadowCastingMode.Off : ShadowCastingMode.On,   // the trim lies on the hull (as the detailed trim)
                    GpuCull = true, Lods = lod2 != null ? new[] { lod2 } : null, LodDistances = VehicleLodDistances,
                    ShadowCut = shadowCut,
                };
                mergedFar[i] = lod2;
            }
        }

        /// <summary>Per tier ("Large battle detail"): where merged vehicles drop from lod1 to lod2.</summary>
        void ApplyMergedLodDistances(int tier)
            => VehicleLodDistances[0] = tier <= 0 ? 24f : tier == 1 ? 34f : tier == 2 ? 48f : 70f;

        /// <summary>A merged-LOD instance (Unity position and rotation): queued for the Burst emitter, or added at once (legacy).</summary>
        void PutLod(VLod m, float3 unityPos, quaternion q, float3 s, float4 c)
        {
            var b = merged[(int)m];
            if (b == null) return;
            if (!emitting) { b.Add(InstanceData.TRS(unityPos, q, s, c)); return; }
            PushPrim(VLodTarget0 + (int)m, unityPos, 0f, q, true, s, c);
        }

        /// <summary>The authored hull model of a ground vehicle kind (its LODs are <c>&lt;name&gt;_lod1/_lod2</c>).</summary>
        static string HullModel(Kind kind) => kind switch
        {
            Kind.Tank => "Tank", Kind.AutoTank => "Autonomous", Kind.SpGun => "Howitzer", Kind.Ifv => "Ifv", Kind.Apc => "Carrier",
            Kind.ArmoredCar => "ArmoredCar", Kind.Buggy => "Scout", Kind.Truck => "CargoTruck", Kind.Launcher => "RocketTruck",
            Kind.AirDefense => "AirDefense", Kind.FieldGun => "FieldGun", Kind.Technical => "Technical", _ => null
        };

        // 0 unknown, 1 vertex-colour hull, 2 atlas hull (cached per kind; ModelLibrary decodes each model once)
        static readonly byte[] atlasKind = new byte[64];

        /// <summary>
        /// Atlas-textured vehicle (art 2026-12-12, ModelLibrary SEM2): its paint, camouflage and wear are in the texture and
        /// its markings are the atlas team mask, so every part is drawn with the team colour (<see cref="TeamMarking"/>)
        /// instead of a team-tinted paint, and the separate trim meshes and glacis plates are not drawn.
        /// </summary>
        static bool AtlasVehicle(Kind kind)
        {
            int k = (int)kind;
            if ((uint)k >= (uint)atlasKind.Length) return false;
            if (atlasKind[k] == 0)
            {
                var name = HullModel(kind);
                atlasKind[k] = (byte)(name != null && ModelLibrary.UsesAtlas(name) ? 2 : 1);
            }
            return atlasKind[k] == 2;
        }

        /// <summary>
        /// Instance colour of an atlas vehicle: the team colour its markings are painted in (alpha 0, no emission). A touch
        /// desaturated and darkened like field paint, so the markings read clearly without glowing like UI swatches.
        /// </summary>
        static float4 TeamMarking(float4 team)
        {
            float l = math.dot(team.xyz, new float3(.3f, .59f, .11f));
            // vehicles lane: field paint, sun-faded, not a swatch (.85 / .92 before; .68 / .82 in the first pass)
            return new float4(math.saturate(math.lerp(new float3(l), team.xyz, .34f) * .66f + .04f), 0);
        }

        static readonly byte[] atlasAirKind = new byte[64];

        /// <summary>Atlas-textured airframe (Warthog, Bomber, Helicopter, drones): drawn with the team marking colour, like vehicles.</summary>
        static bool AtlasAir(Kind kind)
        {
            int k = (int)kind;
            if ((uint)k >= (uint)atlasAirKind.Length) return false;
            if (atlasAirKind[k] == 0)
            {
                string name = kind == Kind.Fighter ? "Warthog" : kind == Kind.Jet ? "Jet" : kind == Kind.Bomber ? "Bomber" : kind == Kind.Heli ? "Helicopter"
                    : kind == Kind.Drone ? "ReconDrone" : null;   // 2026-12-13: both drones are atlas models (art)
                atlasAirKind[k] = (byte)(name != null && ModelLibrary.UsesAtlas(name) ? 2 : 1);
            }
            return atlasAirKind[k] == 2;
        }

        // the real camera's position this frame (perspective compensation of aircraft, AddAircraft)
        float3 airEye;
        bool airEyeOk;

        /// <summary>The detailed hull's paint (AddVehicle), so the merged LOD matches it across the switch.</summary>
        static float4 VehiclePaint(Kind kind, float4 body)
        {
            var paint = new float4(body.xyz * 1.2f + .012f, 0);
            if (kind == Kind.Tank || kind == Kind.AutoTank)
                paint = new float4(math.lerp(paint.xyz, kind == Kind.AutoTank ? new float3(.30f, .32f, .35f) : new float3(.42f, .43f, .36f), kind == Kind.AutoTank ? .7f : .6f), 0);
            return paint;
        }

        /// <summary>
        /// A ground vehicle beyond the detail distance as its merged LOD, with the detailed hull's transform (tracked prop
        /// scale, the autonomous tank's 1.12, buggy / field gun .84) on the ground's yaw (no suspension: it is not simulated
        /// out here). False when the type has no merged LOD (the caller draws the stand-in).
        /// </summary>
        bool MergedVehicle(Kind kind, int slot, float3 p, float scale, float4 body, float4 team, float shotAge)
        {
            if (!mergedOn) return false;
            VLod m;
            switch (kind)
            {
                case Kind.Tank: m = VLod.Tank; break;
                case Kind.AutoTank: m = VLod.Autonomous; break;
                case Kind.SpGun: m = VLod.Howitzer; break;
                case Kind.Ifv: m = VLod.Ifv; break;
                case Kind.Apc: m = VLod.Carrier; break;
                case Kind.ArmoredCar: m = VLod.ArmoredCar; break;
                case Kind.Buggy: m = VLod.Scout; break;
                case Kind.Technical: m = VLod.Technical; break;
                case Kind.Truck: m = VLod.CargoTruck; break;
                case Kind.Launcher:
                    // the pod is baked lowered: a battery setting up or deployed keeps the stand-in and its raised pod rig
                    if (LauncherPodMoved(slot)) return false;   // airhimars: or traversed / raised
                    m = VLod.RocketTruck; break;
                case Kind.AirDefense: m = VLod.AirDefense; break;
                case Kind.FieldGun: m = VLod.FieldGun; break;
                default: return false;
            }
            m = GunnerDownLod(m, slot);
            if (merged[(int)m] == null) return false;
            bool tracked = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun || kind == Kind.Ifv;
            // motion pass: the same tilt, suspension and heave as the close-up model (UnitRenderer.Vehicles.cs)
            var rot = HullAttitude(kind, slot, p, scale, shotAge, attView, speed[slot] > .02f, attPosture, out float heave);
            p.y += heave;
            p += RecoilOffset(HasTurret(kind) ? turret[slot] : yaw[slot], BodyRecoil(kind, shotAge) * scale);   // as AddVehicle
            if (kind == Kind.AutoTank) scale *= 1.12f;
            if (kind == Kind.AirDefense) scale *= AirDefenseScale;   // R38: the rebuilt AA gun carrier, sized against the tanks
            if (kind == Kind.Buggy || kind == Kind.FieldGun) scale *= .84f;
            float3 size = (tracked ? new float3(.64f, 1f, 1.12f) : new float3(1f)) * scale;
            var at = MapSpace.W(p);
            // aamodel: the AA gun's hull, its turret on the ring and the guns on their trunnions apart, so it traverses and
            // elevates out here too (UnitRenderer.AirDefense.cs)
            if (kind == Kind.AirDefense && merged[(int)VLod.AirDefenseBase] != null && merged[(int)VLod.AirDefenseTop] != null && merged[(int)VLod.AirDefenseGuns] != null)
            {
                var adPaint = AtlasLod(VLod.AirDefenseBase) ? TeamMarking(team) : VehiclePaint(kind, body);
                PutLod(VLod.AirDefenseBase, at, rot, size, adPaint);
                AirDefenseRig(slot, at, rot, scale, adPaint, shotAge, true);
                return true;
            }
            // a turreted tracked hull: hull and turret apart, the turret on its own swivel (motion pass 3: the merged mesh
            // baked the gun forward, so at mid zoom a tank could not turn its turret toward what it was shooting)
            if (SplitTurret(kind, out var baseLod, out var topLod, out var trimBase, out var trimTop))
            {
                var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
                bool atlasSplit = AtlasLod(baseLod);   // these parts carry the atlas only if they were exported with it
                var paint = atlasSplit ? TeamMarking(team) : VehiclePaint(kind, body);
                PutLod(baseLod, at, rot, size, paint);
                PutLod(topLod, at, swivel, new float3(scale), paint);
                // fb/jank: the SP gun's barrel lays for range out here too (its turret LOD is cut); the tanks' muzzles recorded
                if (kind == Kind.SpGun ? howitzerTopCut : kind == Kind.Tank || kind == Kind.AutoTank)
                    GunBarrel(kind, slot, at, swivel, scale, BarrelRecoil(kind, shotAge), paint, kind == Kind.SpGun);
                if (trimBase != VLod.Count && (!atlasSplit || kind == Kind.AutoTank))
                {
                    var trimColor = TankTrimColor(kind, team);
                    PutLod(trimBase, at, rot, size, trimColor);
                    PutLod(trimTop, at, swivel, new float3(scale), trimColor);
                }
                return true;
            }
            bool atlas = AtlasVehicle(kind);
            PutLod(m, at, rot, size, atlas ? TeamMarking(team) : VehiclePaint(kind, body));
            if (kind == Kind.Tank && !atlas || kind == Kind.AutoTank)   // the autonomous tank keeps its emissive light strips
                PutLod(kind == Kind.AutoTank ? VLod.AutoTrim : VLod.TankTrim, at, rot, size, TankTrimColor(kind, team));
            return true;
        }

        static readonly byte[] atlasLod = new byte[VLodCount];

        /// <summary>Whether a merged-LOD model was exported with the texture atlas (cached; ModelLibrary.UsesAtlas).</summary>
        static bool AtlasLod(VLod m)
        {
            int i = (int)m;
            if (atlasLod[i] == 0) atlasLod[i] = (byte)(ModelLibrary.UsesAtlas(VLodNames[i] + "_lod1") ? 2 : 1);
            return atlasLod[i] == 2;
        }

        /// <summary>The split-turret LODs of a turreted tracked hull, when all of its parts are authored (else the merged mesh draws).</summary>
        bool SplitTurret(Kind kind, out VLod hull, out VLod top, out VLod trimHull, out VLod trimTop)
        {
            trimHull = trimTop = VLod.Count;
            switch (kind)
            {
                case Kind.Tank: hull = VLod.TankBase; top = VLod.TankTop; trimHull = VLod.TankTrimBase; trimTop = VLod.TankTrimTop; break;
                case Kind.AutoTank: hull = VLod.AutoBase; top = VLod.AutoTop; trimHull = VLod.AutoTrimBase; trimTop = VLod.AutoTrimTop; break;
                case Kind.SpGun: hull = VLod.HowitzerBase; top = VLod.HowitzerTop; break;
                case Kind.Ifv: hull = VLod.IfvBase; top = VLod.IfvTop; break;
                default: hull = top = VLod.Count; return false;
            }
            if (merged[(int)hull] == null || merged[(int)top] == null) return false;
            return trimHull == VLod.Count || merged[(int)trimHull] != null && merged[(int)trimTop] != null;
        }

        /// <summary>The merged LOD of an aircraft drawn beyond the detail distance (null: none, the stand-in draws).</summary>
        InstanceBatch MergedAir(Kind kind, int slot)
        {
            if (!mergedOn) return null;
            switch (kind)
            {
                case Kind.Fighter: return merged[(int)VLod.Warthog];
                case Kind.Jet: return merged[(int)VLod.Jet];
                case Kind.Bomber: return merged[(int)VLod.Bomber];
                case Kind.Heli: return merged[(int)VLod.Helicopter];
                case Kind.Drone: return merged[(int)(strikeDrone[slot] ? VLod.StrikeDrone : VLod.ReconDrone)];
                default: return null;
            }
        }

        void ClearMerged() { foreach (var b in merged) b?.Clear(); }
        void UploadMerged() { foreach (var b in merged) b?.Upload(); }
        int MergedInstances() { int n = 0; foreach (var b in merged) if (b != null) n += b.TotalCount; return n; }
        void DisposeMerged() { foreach (var b in merged) b?.Dispose(); }

        void DrawMerged()
        {
            for (int i = 0; i < VLodCount; i++)
            {
                var b = merged[i];
                if (b == null) continue;
                // CPU fallback (too few instances for the GPU path): the whole batch at lod2 once the camera is that far out
                b.Draw(meshOverride: !b.GpuPath && mergedFarView ? mergedFar[i] : null);
            }
        }
    }
}
