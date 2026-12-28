using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/unitexit (2026-12-28, user: "make it so vehicles and troops actually come out of their buildings with animations"):
    /// the doors of the production facilities open for the unit coming out. The staged models
    /// (tools/blender/build_buildings.py) are drawn with every door shut; when a unit is trained (the bootstrap's 'emerge'
    /// event, <see cref="FacilityExit"/>) the door it comes out of is drawn here, over the modelled one, for as long as it
    /// moves: a roller shutter (motor works, heavy weapons, the lab) rolls up into its head and shows the dark bay behind
    /// it, the barrack block's door swings outward on its hinge; it stays open while the unit drives or files out
    /// (UnitStore.Emerge), then closes. The airfield hangar's doors are modelled open. Nothing is drawn for a closed door.
    /// Cost: a few box instances per opening door (a handful at a time), two instance batches, no allocation per frame.
    /// The door table matches the server's FACILITY_DOORS (server/sim/actionGame.js) with each door's size and kind.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        enum DoorKind : byte { Roller, Hinged, Open }

        struct FacilityDoor { public float X, Z, W, H; public DoorKind Kind; }

        // [x, z] in the building frame (+z the front, x mirrored from Blender's), width, height; main door first
        static readonly FacilityDoor[] BarracksDoors = { new FacilityDoor { X = .17f, Z = -.016f, W = .06f, H = .09f, Kind = DoorKind.Hinged } };
        static readonly FacilityDoor[] MotorWorksDoors =
        {
            new FacilityDoor { X = -.10f, Z = .09f, W = .30f, H = .23f, Kind = DoorKind.Roller },
            new FacilityDoor { X = .30f, Z = .09f, W = .30f, H = .23f, Kind = DoorKind.Roller },
        };
        static readonly FacilityDoor[] HeavyWeaponsDoors = { new FacilityDoor { X = -.12f, Z = .05f, W = .30f, H = .23f, Kind = DoorKind.Roller } };
        static readonly FacilityDoor[] LabDoors = { new FacilityDoor { X = -.22f, Z = .005f, W = .24f, H = .12f, Kind = DoorKind.Roller } };
        static readonly FacilityDoor[] AirfieldDoors = { new FacilityDoor { X = -.10f, Z = -.12f, W = .42f, H = .22f, Kind = DoorKind.Open } };

        static FacilityDoor[] DoorsOf(string type) => type switch
        {
            "barracks" => BarracksDoors,
            "motor_works" => MotorWorksDoors,
            "heavy_weapons" => HeavyWeaponsDoors,
            "advanced_lab" => LabDoors,
            "airfield" => AirfieldDoors,
            _ => null,
        };

        struct DoorAnim { public int Building, Door; public float OpenAt, CloseAt; }
        readonly List<DoorAnim> doorAnims = new List<DoorAnim>();
        InstanceBatch doorDark, doorSteel;
        const float DoorOpenSeconds = .55f, DoorCloseSeconds = .8f;
        static readonly float3 DoorShutter = new float3(.40f, .41f, .41f), DoorRib = new float3(.47f, .49f, .49f), DoorBay = new float3(.035f, .035f, .04f);
        static readonly float3 DoorLeaf = new float3(.30f, .27f, .22f);

        /// <summary>
        /// A unit of exit class <paramref name="exitClass"/> (UnitRenderer.ExitClass: 0 vehicle, 1 on foot, 2 aircraft) is coming out
        /// of building <paramref name="buildingId"/> at the doorway (doorX, doorZ): open that door, or keep it open longer.
        /// </summary>
        public void FacilityExit(int buildingId, float doorX, float doorZ, int exitClass)
        {
            if (PerfFlags.OffDoors || !structures.Buildings.TryGetValue(buildingId, out var b) || !b.HasPosition) return;
            var doors = DoorsOf(b.Type);
            if (doors == null) return;
            // the door nearest the doorway the server named
            float facing = b.HasYaw ? b.Yaw : 0f;
            math.sincos(facing, out float sn, out float cs);
            int best = 0;
            float bestD = float.MaxValue;
            for (int k = 0; k < doors.Length; k++)
            {
                float wx = b.X + doors[k].X * cs + doors[k].Z * sn, wz = b.Z - doors[k].X * sn + doors[k].Z * cs;
                float dx = world.Grid.DxWrap(doorX, wx), dz = wz - doorZ, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = k; }
            }
            if (doors[best].Kind == DoorKind.Open) return;
            // open while it drives out (~2.5 s for a tank from the back of the bay) or the squad files out (~4 s)
            float now = Time.time, hold = exitClass == 1 ? 4.2f : 2.9f;
            for (int i = 0; i < doorAnims.Count; i++)
            {
                var a = doorAnims[i];
                if (a.Building != buildingId || a.Door != best) continue;
                float open = DoorOpen(a, now);
                if (now < a.CloseAt) a.CloseAt = Mathf.Max(a.CloseAt, now + hold);
                else { a.OpenAt = now - open * DoorOpenSeconds; a.CloseAt = now + hold; }   // closing: open again from where it is
                doorAnims[i] = a;
                return;
            }
            if (doorAnims.Count >= 128) return;   // a backstop; a match opens a few at a time
            doorAnims.Add(new DoorAnim { Building = buildingId, Door = best, OpenAt = now, CloseAt = now + hold });
        }

        /// <summary>How far door animation a stands open at time t (0 shut .. 1 open).</summary>
        static float DoorOpen(in DoorAnim a, float t)
        {
            if (t < a.CloseAt) return math.smoothstep(a.OpenAt, a.OpenAt + DoorOpenSeconds, t);
            return 1f - math.smoothstep(a.CloseAt, a.CloseAt + DoorCloseSeconds, t);
        }

        void AnimateFacilityDoors()
        {
            if (doorDark == null)
            {
                var bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
                doorDark = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 16) { Bounds = bounds };
                doorSteel = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 128) { Bounds = bounds };
            }
            doorDark.Clear(); doorSteel.Clear();
            if (doorAnims.Count == 0) return;
            float now = Time.time;
            for (int i = doorAnims.Count - 1; i >= 0; i--)
            {
                var a = doorAnims[i];
                if (now > a.CloseAt + DoorCloseSeconds || !structures.Buildings.TryGetValue(a.Building, out var b) || !b.HasPosition)
                { doorAnims.RemoveAt(i); continue; }
                if (!b.Done || b.Memory || StructureStore.DamageBand(b.Hp) >= 3) continue;
                var doors = DoorsOf(b.Type);
                if (doors == null || a.Door >= doors.Length) continue;
                float open = DoorOpen(a, now);
                if (open <= .002f) continue;
                DrawFacilityDoor(b, doors[a.Door], open);
            }
        }

        void DrawFacilityDoor(in BuildingRecord b, in FacilityDoor d, float open)
        {
            float x = b.X, z = b.Z, facing = b.HasYaw ? b.Yaw : 0f;
            float y = BuildingDatum(x, z, facing);
            math.sincos(facing, out float sn, out float cs);
            float yaw = MapSpace.Yaw(facing);
            float3 Local(float lx, float lz, float lift) => new float3(x + lx * cs + lz * sn, y + lift, z - lx * sn + lz * cs);
            if (d.Kind == DoorKind.Roller)
            {
                // the modelled shutter's face is .008 proud of the wall line (its ribs .011, its frame .012): the dark bay goes
                // just in front of the ribs, the moving shutter in front of that, so the closed model door never shows through
                const float bottom = .01f;
                doorDark.Add(InstanceData.TRS(MapSpace.W(Local(d.X, d.Z + .0125f, bottom)), yaw, new float3(d.W, d.H, .003f), new float4(DoorBay, 0)));
                // the shutter rolls up into its head: what is left hangs from the top, its lowest slat a darker bottom rail
                float left = d.H * (1f - open);
                if (left > .004f)
                {
                    float lift = bottom + d.H - left;
                    doorSteel.Add(InstanceData.TRS(MapSpace.W(Local(d.X, d.Z + .0155f, lift)), yaw, new float3(d.W, left, .004f), new float4(DoorShutter, 0)));
                    for (float r = lift + .014f; r < bottom + d.H - .004f; r += .028f)
                        doorSteel.Add(InstanceData.TRS(MapSpace.W(Local(d.X, d.Z + .018f, r)), yaw, new float3(d.W, .004f, .003f), new float4(DoorRib, 0)));
                    doorSteel.Add(InstanceData.TRS(MapSpace.W(Local(d.X, d.Z + .0185f, lift)), yaw, new float3(d.W * .99f, .008f, .005f), new float4(DoorShutter * .6f, 0)));
                }
                return;
            }
            // a hinged door: the dark doorway, and the leaf swung out on its hinge (the side nearer the building centre)
            doorDark.Add(InstanceData.TRS(MapSpace.W(Local(d.X, d.Z + .0055f, .005f)), yaw, new float3(d.W, d.H, .002f), new float4(DoorBay, 0)));
            float hingeX = d.X - math.sign(d.X) * d.W * .5f, hingeZ = d.Z + .009f;
            float theta = open * 1.75f;   // ~100 degrees, out from the wall
            math.sincos(theta, out float ts, out float tc);
            // the leaf's local direction from the hinge: across the doorway (toward the door's middle), turning outward (+z)
            float ax = math.sign(d.X), ux = ax * tc, uz = ts;
            var at = Local(hingeX + ux * d.W * .5f, hingeZ + uz * d.W * .5f, .005f);
            // a box's x axis turned from the building's +x by angle phi (toward +z) has map yaw facing - phi
            float phi = math.atan2(uz, ux);
            doorSteel.Add(InstanceData.TRS(MapSpace.W(at), MapSpace.Yaw(facing - phi), new float3(d.W, d.H, .006f), new float4(DoorLeaf, 0)));
        }

        void DrawFacilityDoors(WrapImages images) { doorDark?.DrawImages(images); doorSteel?.DrawImages(images); }
        void DisposeFacilityDoors() { doorDark?.Dispose(); doorSteel?.Dispose(); }
    }
}
