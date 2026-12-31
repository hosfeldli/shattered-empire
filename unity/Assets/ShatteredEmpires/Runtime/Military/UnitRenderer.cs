using System;
using System.Collections.Generic;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using SE.Runtime.Cities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Every unit drawn from compact records with one instanced batch per model, in three continuous
    /// presentation levels: strategic (readable markers), operational (vehicles, small figure groups)
    /// and tactical (full squads, turret tracking, walking figures, rotors). No GameObject per unit
    /// and no per-unit Update(): one loop fills the instance buffers, uploaded once per frame.
    /// Vehicles turn hull or turret toward what they last fired at; aircraft keep moving on patrol
    /// orbits around the server position instead of hovering; vehicles ride bridge decks.
    /// </summary>
    public sealed partial class UnitRenderer : IDisposable
    {
        enum Model { Soldier, Hull, Turret, Apc, Truck, Car, Buggy, Gun, Launcher, Exo, Fighter, Bomber, Heli, Rotor, Drone, Marker, Ring, AutoHull, AutoTurret, Plate, Disc, CarGun, RingThin, LauncherPod, Count }
        enum Detail
        {
            Tank, Autonomous, Howitzer, Turret, RemoteTurret, HowitzerTurret, Barrel, HowitzerBarrel,
            Carrier, Scout, ArmoredCar, ArmoredCarMount, Truck, RocketTruck, AirDefense, FieldGun, Mortar, ReconDrone, StrikeDrone,
            Fighter, Bomber, Helicopter, Rotor, Wheel, RoadWheel, Rifle, Engineer, Militia, Special, Exo, AntiArmor, MortarCrew,
            Thigh, Shin, UpperArm, Forearm, RifleWeapon, LauncherWeapon, PistolWeapon, Ifv, IfvTurret, RocketPod,
            TankTrim, TurretTrim, AutoTrim, RemoteTrim, AutoBarrel,   // stylized tanks (2026-11-20): team trim and the autonomous gun
            Flamer,   // Flame Squad torso (2026-12-14): rig role 7 (SoldierRig "Soldier7"); the procedural fallback is the rifleman's
            Technical, TechnicalMount,   // 2026-12-19: the technical's pickup body and its bed gun mount with the gunner
            Jet,   // 2026-12-19: the fighter jet
            FlameRifle,   // flame2 2026-12-20: a flame trooper between flamer volleys, rifle in hand and the wand on his pack (rig role 8)
            AirDefenseTurret, AirDefenseGuns, AirDefenseRadar,   // aamodel 2026-12-20: the AA gun's turret, twin guns and search radar (UnitRenderer.AirDefense.cs)
            RepairDrone, RepairRotor, DroneCase,   // 2026-12-23: the repair drone team's quadcopter, its propeller and the launch case (UnitRenderer.RepairDrone.cs)
            FieldGunCarriage, FieldGunTube,   // fb/polishmove 2026-12-28: the towed gun's carriage and its elevating tube (UnitRenderer.GunLay.cs)
            ArmoredCarMountDown, TechnicalMountDown, ScoutDown,   // fb/gunner 2026-12-30: the open mounts with nobody at the gun (UnitRenderer.GunnerDown.cs)
            Count
        }

        enum Kind { Infantry, Exo, Tank, AutoTank, Apc, ArmoredCar, Buggy, Truck, FieldGun, SpGun, Launcher, AirDefense, Heli, Fighter, Bomber, Drone, Swarm, Mortar, Ifv, Technical, Jet, Quad }   // Ifv: exo_infantry since 2026-11-18; Technical 2026-12-19; Jet (jet_fighter) 2026-12-19; Swarm: no unit since the strike swarm went (2026-12-19), kept as a harmless kind

        readonly InstanceBatch[] batches = new InstanceBatch[(int)Model.Count];
        readonly InstanceBatch[] details = new InstanceBatch[(int)Detail.Count];
        Kind[] kindOf = new Kind[0];
        Detail[] torsoOf = new Detail[0];
        bool[] strikeDrone = new bool[0];
        bool[] droneTeam = new bool[0];   // 2026-12-23: a repair drone team (its launch case is drawn beside it)
        float[] yaw = new float[0], turret = new float[0], px = new float[0], pz = new float[0], seen = new float[0];
        float[] speed = new float[0], wheelPhase = new float[0], spread = new float[0];
        float[] gaitPhase = new float[0], turnRate = new float[0], suspensionPitch = new float[0], suspensionRoll = new float[0], treadTravel = new float[0];
        // Vehicle weight: a spring-damper body on its suspension (pitch, roll and their rates), the speed last frame
        // (acceleration squat and braking dive) and the shot that last rocked the hull.
        float[] pitchRate = new float[0], rollRate = new float[0], lastSpeed = new float[0], kickedAt = new float[0];
        float frameDt = 1f / 60f;
        // flight state per slot: aircraft fly continuously toward where the server says they are
        float[] airX = new float[0], airZ = new float[0], airH = new float[0], airBank = new float[0];
        // smoothed altitude, and the server track last frame with its measured speed (fast aircraft are chased at that speed)
        float[] airAlt = new float[0], srvX = new float[0], srvZ = new float[0], srvSpeed = new float[0];
        bool[] airLive = new bool[0];
        int[] ids = new int[0];
        // Squad behaviour (per slot): how long it has stood still, how far its men have gone to cover, how far they
        // have dropped into a trench, how far a mortar is set up, and the friendly vehicle they shelter behind.
        float[] stillFor = new float[0], coverBlend = new float[0], trenchIn = new float[0], deployState = new float[0];
        int[] coverArmor = new int[0];
        // per soldier (slot * MaxFigures + figure): the fold of ground each man picked when the squad went to ground
        float[] coverDx = new float[0], coverDz = new float[0];
        const int MaxFigures = 12;   // the largest squad drawn man for man (see SquadMen)
        /// <summary>Unit flag: the squad is garrisoned inside a structure (server actionGarrison.js).</summary>
        public const int GarrisonedFlag = 16384;
        // armoured vehicles this frame (slots), for infantry sheltering behind them
        int[] armorSlots = new int[32];
        int armorCount;
        readonly Dictionary<int, (int target, float time, Vector2? point)> lastShot = new Dictionary<int, (int, float, Vector2?)>();
        readonly Dictionary<int, int> shotCounts = new Dictionary<int, int>();
        // the last shot aimed at each unit (time, shooter): squads under fire go to ground, facing the shooter
        readonly Dictionary<int, (float time, int shooter)> incoming = new Dictionary<int, (float, int)>();
        /// <summary>
        /// Server unit flag bits for crew weapons (mortar team, field gun): 512 deployed / ready to fire, 1024 setting
        /// up (2.5-3 s). When a server sends neither, deployment is derived from standing still and firing.
        /// </summary>
        public int DeployedFlag = 512, SettingUpFlag = 1024;
        public readonly HashSet<int> Selected = new HashSet<int>();
        /// <summary>Whether a tile holds a finished trench (troops there are drawn down in it).</summary>
        public Func<int, bool> InTrench;
        /// <summary>High-contrast markers (accessibility): stronger ownership rings and fully saturated strategic markers.</summary>
        public bool HighContrast;
        public int Drawn { get; private set; }

        /// <summary>A strategic badge: where it is (map), how many units it stands for, their role and owner.</summary>
        public struct Badge { public float3 MapPos; public int Count, Category, Owner; public float Px; public float2 Offset; }   // fb/readable: icon pixels and stack offset (0: the old badges)
        /// <summary>This frame's strategic badges (empty at closer zoom), for the count labels.</summary>
        public readonly List<Badge> Badges = new List<Badge>();
        readonly Dictionary<long, int> badgeIndex = new Dictionary<long, int>();
        // Positioned buildings by every tile their walls can reach (a hex may hold several buildings).
        readonly Dictionary<int, List<SE.Core.Protocol.BuildingRecord>> footprints = new Dictionary<int, List<SE.Core.Protocol.BuildingRecord>>();
        int footprintRevision = -1, footprintEpoch = -1;
        readonly Stack<List<SE.Core.Protocol.BuildingRecord>> footprintPool = new Stack<List<SE.Core.Protocol.BuildingRecord>>();
        public int Instances { get; private set; }
        /// <summary>Last frame's cost by phase (diagnostics and stall attribution).</summary>
        public double PositionsMs, BuildMs, UploadMs;
        /// <summary>fb/midfps: last frame's unit cost split finer (diagnostics, the stress scene's "SCALE sub" line).</summary>
        public static readonly string[] SubNames = { "pass1", "avoid", "prepass", "rigsq", "simplesq", "vehicle", "other", "emit", "icons", "glyphs", "casualties", "upload", "merged", "rigjob" };
        public readonly double[] SubMs = new double[14];
        const int SubPass1 = 0, SubAvoid = 1, SubPrepass = 2, SubRig = 3, SubSimple = 4, SubVehicle = 5, SubOther = 6, SubEmit = 7, SubIcons = 8, SubGlyphs = 9, SubCasualties = 10, SubUpload = 11, SubMerged = 12, SubRigJob = 13;
        long subLast;
        static readonly double SubTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        void SubMark(int k) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); SubMs[k] += (now - subLast) * SubTick; subLast = now; }
        /// <summary>Units skipped this frame because they are outside the view (perf pass 2; PerfFlags.LegacyUnitCull turns it off).</summary>
        public int Culled { get; private set; }
        /// <summary>How far outside the view frustum (world units) a unit is still built: shadows and the screen edge.</summary>
        public static float CullMargin = 1.2f;
        readonly Plane[] viewPlanes = new Plane[6];
        // (workstream A) badges take over at 52, not 75: between those zooms true-scale vehicles and squads were
        // only a few pixels tall and read as gone; a badge is always drawn at least a dozen pixels wide
        public float OperationalDistance = 26f, StrategicDistance = 52f;
        static readonly Vector3 Up = Vector3.up;

        // ------------------------------------------------------------------ scale phase 2 (2026-12-12): distance LOD
        // Set from the graphics settings ("Large battle detail", GameSettings.BattleDetail, GameBootstrap.ApplyQuality).
        // Distances are from the logical eye (ViewLod), in world units; infinity keeps the pre-phase-2 behaviour.
        /// <summary>Squads drawn man for man as rigged soldiers, and vehicles as their detailed models, only this close to the eye.</summary>
        public float FullDetailDistance = float.PositiveInfinity;
        /// <summary>Detailed vehicle models (tracks, wheels, turrets as parts) only this close to the eye.</summary>
        public float VehicleDetailDistance = float.PositiveInfinity;
        /// <summary>Simple figures drawn for a squad beyond <see cref="FullDetailDistance"/> (was 4).</summary>
        public int SimpleFigures = 4;
        /// <summary>Beyond this eye distance a squad is drawn with at most two simple figures.</summary>
        public float SparseFigureDistance = float.PositiveInfinity;
        /// <summary>Units further than this from the eye cast no shadows (InstanceBatch shadow cut).</summary>
        public float ShadowLodDistance = float.PositiveInfinity;
        readonly ShadowCut shadowCut = new ShadowCut();
        // per slot: the frame the unit was skipped by the view test (UI picking skips those) and the eye distance squared
        int[] culledFrame = new int[0];
        float eyeDistSq;
        int squadFigureCap = 4;

        static float Sq(float v) => v * v;

        /// <summary>
        /// The "Large battle detail" tiers (GameSettings.BattleDetail, 0 low .. 3 ultra). A rigged soldier is ~0.07 world
        /// units tall: about 105 / eye distance pixels at 1080p, so beyond ~24 he is under 5 px and four simple figures
        /// read the same as twelve rigs. Ultra keeps the pre-phase-2 look (everything in view in full detail, all shadows).
        /// </summary>
        /// <summary>The "Large battle detail" tier last applied (<see cref="ApplyBattleDetail"/>).</summary>
        public int BattleTier { get; private set; } = 2;

        public void ApplyBattleDetail(int tier)
        {
            BattleTier = tier;
            const float Inf = float.PositiveInfinity;
            switch (tier)
            {
                case 0: FullDetailDistance = 10f; VehicleDetailDistance = 14f; SimpleFigures = 2; SparseFigureDistance = 30f; ShadowLodDistance = 14f; break;
                case 1: FullDetailDistance = 16f; VehicleDetailDistance = 22f; SimpleFigures = 3; SparseFigureDistance = 42f; ShadowLodDistance = 22f; break;
                case 2: FullDetailDistance = 24f; VehicleDetailDistance = 34f; SimpleFigures = 4; SparseFigureDistance = 60f; ShadowLodDistance = 34f; break;
                default: FullDetailDistance = Inf; VehicleDetailDistance = Inf; SimpleFigures = 4; SparseFigureDistance = Inf; ShadowLodDistance = Inf; break;
            }
            // fb/midfps (2026-12-25): the multi-part vehicles (80 track links a side pair, seven road wheels each probing the
            // ground, turret, barrel, trim) cost ~35 us apiece on the main thread and ~2,000 triangles of links alone; past
            // ~14 eye distance a tank is under ~15 px long and its merged LOD 1 (the same hull, tracks and wheels baked in one
            // mesh, built by the Burst emitter) looks the same. Every combat and tactical zoom view stays within it.
            // -perf-legacy vehiclelod keeps the old distances.
            if (!PerfFlags.LegacyVehicleLod && tier <= 2) VehicleDetailDistance = tier <= 0 ? 10f : tier == 1 ? 12f : 14f;
            // client phase 3 (B9): where rigged figures switch to the art agent's LOD 1 / LOD 2 meshes (GPU-selected; the
            // array is shared by the soldier batches, so it is updated in place). ~10 px tall at 10 units, ~6 px at 18.
            SoldierLodDistances[0] = tier <= 0 ? 6f : tier == 1 ? 8f : tier == 2 ? 10f : 14f;
            SoldierLodDistances[1] = tier <= 0 ? 10f : tier == 1 ? 14f : tier == 2 ? 18f : 26f;
            ApplyMergedLodDistances(tier);   // merged vehicle / aircraft lod1 -> lod2 (UnitRenderer.MergedLods.cs)
        }

        /// <summary>LOD 1 / LOD 2 start distances of the rigged soldier batches (eye distance, world units).</summary>
        readonly float[] SoldierLodDistances = { 10f, 18f };

        /// <summary>True when the unit in this slot was outside the view in the last frame (not drawn; its screen point is off screen).</summary>
        public bool WasCulled(int slot, int id) => slot >= 0 && slot < culledFrame.Length && culledFrame[slot] == frameNo && slot < ids.Length && ids[slot] == id;

        /// <summary>Tight per-frame bounds on every unit batch (PerfFlags.LegacyUnitBounds restores the 1e5 bounds).</summary>
        void ConfigureBatches(bool auto)
        {
            foreach (var b in batches) b.AutoBounds = auto;
            foreach (var b in details) b.AutoBounds = auto;
            foreach (var b in soldiers) if (b != null) b.AutoBounds = auto;
            foreach (var b in merged) if (b != null) b.AutoBounds = auto;
            foreach (var b in soldierTeam) if (b != null) b.AutoBounds = auto;
            // fb/lateperf2: rigged men and their team gear take the GPU path (a LOD per figure) from 8 figures a role, not 256:
            // below it every figure was drawn at the 4,400-triangle LOD 0 into the view and each shadow cascade, and late game
            // the smaller roles (engineers, militia, anti-armour, mortar crews) and their bodies rarely reached 256
            int gpuMin = PerfFlags.LegacySoldierLod ? -1 : 8;
            foreach (var b in soldiers) if (b != null) b.GpuMinCount = gpuMin;
            foreach (var b in soldierTeam) if (b != null) b.GpuMinCount = gpuMin;
            foreach (var b in stanceRings) if (b != null) b.AutoBounds = auto;
            if (glyphs != null) glyphs.AutoBounds = auto;
            if (badgeDiscs != null) badgeDiscs.AutoBounds = auto;
            if (badgePlates != null) badgePlates.AutoBounds = auto;
            if (badgeRings != null) badgeRings.AutoBounds = auto;
        }

        // Rigged, animated infantry (Blender, tools/blender/build_soldiers.py), one batch per role:
        // Rifle, Engineer, Militia, Special, Exo, AntiArmor, MortarCrew (the Detail torso order).
        // + FlameTrooper (7, the flamer in his hands) and FlameRifleman (8, his rifle in hand and the wand stowed; flame2)
        readonly SoldierRig[] rigs = new SoldierRig[9];
        readonly InstanceBatch[] soldiers = new InstanceBatch[9];

        public UnitRenderer()
        {
            Mesh[] meshes =
            {
                // Model.Car is the armored car: the whole gun truck (wheels included) with its roof mount as CarGun
                MeshKit.Soldier, MeshKit.TankHull, MeshKit.TankTurret, MeshKit.Apc, MeshKit.Truck, MilitaryMeshes.ArmoredCarLo, MeshKit.Buggy, MeshKit.Gun,
                MeshKit.Rocket, MeshKit.Mech, MeshKit.Fighter, MeshKit.Bomber, MeshKit.HeliBody, MeshKit.Rotor, MeshKit.Drone, MeshKit.Marker, MeshKit.Ring, MeshKit.AutoTankHull, MeshKit.AutoTankTurret, MeshKit.Box, MeshKit.Disc,
                MilitaryMeshes.ArmoredCarMount, MeshKit.RingThin, MeshKit.RocketPod,
            };
            for (int i = 0; i < batches.Length; i++)
            {
                batches[i] = new InstanceBatch(meshes[i], i == (int)Model.Fighter || i == (int)Model.Bomber ? RenderResources.UnitInstancedGloss : RenderResources.UnitInstanced, 512)
                {
                    Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f),
                    Buffering = 3,   // rewritten every frame
                };
            }
            batches[(int)Model.Ring].Shadows = ShadowCastingMode.Off;
            batches[(int)Model.RingThin].Shadows = ShadowCastingMode.Off;
            batches[(int)Model.Marker].Shadows = ShadowCastingMode.Off;
            batches[(int)Model.Plate].Shadows = ShadowCastingMode.Off;
            batches[(int)Model.Disc].Shadows = ShadowCastingMode.Off;
            Mesh[] detailed =
            {
                MilitaryMeshes.Tank, MilitaryMeshes.Autonomous, MilitaryMeshes.Howitzer, MilitaryMeshes.Turret, MilitaryMeshes.RemoteTurret,
                MilitaryMeshes.HowitzerTurret, MilitaryMeshes.GunBarrel, MilitaryMeshes.HowitzerBarrel, MilitaryMeshes.Carrier,
                MilitaryMeshes.Scout, MilitaryMeshes.ArmoredCar, MilitaryMeshes.ArmoredCarMount, MilitaryMeshes.CargoTruck, MilitaryMeshes.RocketTruck,
                MilitaryMeshes.AirDefense, MilitaryMeshes.FieldGun, MilitaryMeshes.Mortar, MilitaryMeshes.ReconDrone, MilitaryMeshes.StrikeDrone,
                MilitaryMeshes.Fighter, MilitaryMeshes.Bomber, MilitaryMeshes.Helicopter, MilitaryMeshes.Rotor, MilitaryMeshes.Wheel,
                MilitaryMeshes.RoadWheel, MilitaryMeshes.Torsos[0], MilitaryMeshes.Torsos[1], MilitaryMeshes.Torsos[2],
                MilitaryMeshes.Torsos[3], MilitaryMeshes.Torsos[4], MilitaryMeshes.Torsos[5], MilitaryMeshes.Torsos[6],
                MilitaryMeshes.Thigh, MilitaryMeshes.Shin, MilitaryMeshes.UpperArm, MilitaryMeshes.Forearm, MilitaryMeshes.Rifle, MilitaryMeshes.InfantryLauncher,
                MilitaryMeshes.Pistol, MilitaryMeshes.Ifv, MilitaryMeshes.IfvTurret, MilitaryMeshes.RocketPod,
                MilitaryMeshes.TankTrim, MilitaryMeshes.TurretTrim, MilitaryMeshes.AutoTrim, MilitaryMeshes.RemoteTrim, MilitaryMeshes.AutoBarrel,
                MilitaryMeshes.Torsos[0],
                MilitaryMeshes.Technical, MilitaryMeshes.TechnicalMount,
                MilitaryMeshes.Jet,
                MilitaryMeshes.Torsos[0],   // FlameRifle: the procedural fallback is the rifleman's
                MilitaryMeshes.AirDefenseTurret, MilitaryMeshes.AirDefenseGuns, MilitaryMeshes.AirDefenseRadar,
                MilitaryMeshes.RepairDrone, MilitaryMeshes.RepairRotor, MilitaryMeshes.DroneCase,
                MilitaryMeshes.FieldGunCarriage ?? MilitaryMeshes.FieldGun, MilitaryMeshes.FieldGunTube ?? MilitaryMeshes.FieldGun,
                GunnerDownMesh("ArmoredCarMount", MilitaryMeshes.ArmoredCarMount), GunnerDownMesh("TechnicalMount", MilitaryMeshes.TechnicalMount), GunnerDownMesh("Scout", MilitaryMeshes.Scout),
            };
            for (int i = 0; i < detailed.Length; i++)
                details[i] = new InstanceBatch(detailed[i], RenderResources.UnitInstanced, 64)
                {
                    Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f),
                    Buffering = 3,
                    Shadows = i >= (int)Detail.Wheel && i < (int)Detail.Ifv || i >= (int)Detail.TankTrim && i <= (int)Detail.RemoteTrim ? ShadowCastingMode.Off : ShadowCastingMode.On
                };
            for (int r = 0; r < rigs.Length; r++)
            {
                rigs[r] = SoldierRig.Load(r);
                if (rigs[r] != null)
                    soldiers[r] = new InstanceBatch(rigs[r].Mesh, rigs[r].Material, 128)
                    {
                        Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3,
                        // client phase 3 (B9): the art agent's soldier LODs, picked per figure on the GPU by eye distance
                        GpuCull = true, Lods = new[] { rigs[r].Lods[1], rigs[r].Lods[2] }, LodDistances = SoldierLodDistances,
                    };
            }
            // scale phase 2: far units cast no shadows (the cut is enabled per frame from the graphics settings)
            foreach (var b in batches) b.ShadowCut = shadowCut;
            foreach (var b in details) b.ShadowCut = shadowCut;
            foreach (var b in soldiers) if (b != null) b.ShadowCut = shadowCut;
            CreateMergedLods();   // UnitRenderer.MergedLods.cs (sets the shadow cut itself)
            CreateReadability();
        }

        static Kind Classify(string type)
        {
            switch (type)
            {
                case "tank": return Kind.Tank;
                case "autonomous_tank": return Kind.AutoTank;
                case "mech_infantry": return Kind.Apc;
                case "armored_car": return Kind.ArmoredCar;
                case "scout_buggy": return Kind.Buggy;
                case "technical": return Kind.Technical;
                case "colonist": return Kind.Truck;
                case "repair_drone": return Kind.Quad;   // 2026-12-23: the repair drone team's quadcopter (the team itself is infantry)
                case "field_gun": return Kind.FieldGun;
                case "sp_artillery": return Kind.SpGun;
                case "missile_battery": return Kind.Launcher;
                case "air_defense": return Kind.AirDefense;
                case "helicopter": return Kind.Heli;
                case "fighter": return Kind.Fighter;
                case "jet_fighter": return Kind.Jet;
                case "bomber": return Kind.Bomber;
                case "recon_drone": case "oneway_drone": return Kind.Drone;
                case "exo_infantry": return Kind.Ifv;   // an infantry fighting vehicle since 2026-11-18 (was the exo squad)
                case "mortar_team": return Kind.Mortar;
                default: return Kind.Infantry;
            }
        }

        /// <summary>fb/unitexit: how a unit of this type comes out of its facility (UnitStore.Emerge): 0 a vehicle (rolls out of a
        /// bay), 1 on foot (files out of a door), 2 an aircraft (taxis out of the hangar).</summary>
        public static int ExitClass(string type)
        {
            var k = Classify(type ?? "");
            return IsAir(k) ? 2 : IsFoot(k) ? 1 : 0;
        }

        static bool IsAir(Kind k) => k == Kind.Heli || k == Kind.Fighter || k == Kind.Bomber || k == Kind.Drone || k == Kind.Swarm || k == Kind.Jet || k == Kind.Quad;
        // Gun truck (armored car) layout, in step with tools/blender/build_military.py (CAR_* constants): wheel track,
        // axle offset, wheel centre height and wheel scale; the roof ring the weapon station turns on.
        const float CarTrack = .27f, CarAxle = .31f, CarWheelY = .12f, CarWheelScale = 1.15f;
        static readonly float3 CarRing = new float3(0, .447f, -.06f);

        // The technical (2026-12-19), in step with build_military.py TECH_*: wheel track, rear and front axles, wheel centre
        // height and scale (the shared wheel at .62: a pickup's 0.78 m tyres); the bed floor point its gun mount turns on.
        const float TechTrack = .138f, TechAxleRear = -.245f, TechAxleFront = .29f, TechWheelY = .066f, TechWheelScale = .62f;
        static readonly float3 TechMount = new float3(0, .15f, -.27f);

        static bool HasTurret(Kind k) => k == Kind.Tank || k == Kind.AutoTank || k == Kind.SpGun || k == Kind.ArmoredCar || k == Kind.AirDefense || k == Kind.Ifv || k == Kind.Technical || k == Kind.Launcher;   // airhimars: the launcher's pod turntable
        static Detail Torso(string type) => type switch
        {
            "engineer" => Detail.Engineer, "militia" => Detail.Militia, "special_forces" => Detail.Special, "exo_infantry" => Detail.Exo,
            "anti_armor" => Detail.AntiArmor, "mortar_team" => Detail.MortarCrew, "repair_drone_team" => Detail.Engineer, _ => Detail.Rifle
        };

        /// <summary>
        /// R47 (2026-12-18): a rifle squad's Flamethrowers line gives its first 1 / 2 / 3 men a flamethrower (fuel tanks and
        /// projector; equipment bits 2-3, server baseMenuDefs.js KIT_FLAME_SHIFT); everyone else keeps his torso.
        /// flame2 (2026-12-20, user: the squad read as flame-only): a flame trooper carries his rifle and fires it with the
        /// squad (<see cref="Detail.FlameRifle"/>, the wand stowed on his pack); he swaps to the wand only while his squad's
        /// flamer volleys are coming (<paramref name="flaming"/>, <see cref="NoteFlame"/>), and back to the rifle after.
        /// </summary>
        static Detail ManTorso(Detail torso, int equipment, int man, bool flaming = false, int full = 0)
            => torso == Detail.Rifle && FlameMan(man, (equipment >> KitFlameShift) & 3, full) ? (flaming ? Detail.Flamer : Detail.FlameRifle) : torso;

        /// <summary>fb/firelook (2026-12-29, user: "space the flame throwers out in the unit"): which of a squad's men carry the
        /// flamethrowers. They were men 0..n-1, the front knot of the formation; now they are spread across it (the first, the
        /// last and the middle man of the <paramref name="full"/> places). full 0 (unknown) or -perf-off flamespread: the
        /// first n as before.</summary>
        static bool FlameMan(int man, int flameMen, int full)
        {
            if (flameMen <= 0) return false;
            if (full <= flameMen || PerfFlags.OffFlameSpread) return man < flameMen;
            if (flameMen == 1) return man == 0;
            for (int k = 0; k < flameMen; k++)
                if (man == (int)math.round(k * (full - 1) / (float)(flameMen - 1))) return true;
            return false;
        }

        /// <summary>Seconds a squad's flame troopers keep the wand in hand after a flamer volley (the cooldown is 1.7 s, so
        /// steady flaming keeps it there; a pause puts the rifles back up).</summary>
        const float FlameHold = 2.3f;
        readonly Dictionary<int, float> flameAt = new Dictionary<int, float>();

        /// <summary>A flamer volley from this squad (GameBootstrap.Horde.cs Flamer): its flame troopers take up the wand.</summary>
        public void NoteFlame(int shooter, float time) { if (shooter > 0) flameAt[shooter] = time; }
        /// <summary>Seconds since the squad's last flamer volley (a large number if it never flamed): the capture waits on it.</summary>
        public float FlameAge(int id, float time) => flameAt.TryGetValue(id, out float at) ? time - at : 1e9f;
        /// <summary>flame2 pass 2: where a squad's flame troopers stood when last drawn up close (map foot point, facing in w),
        /// so a volley's stream leaves their wands rather than the squad's centre. Up to three men.</summary>
        struct WandSet { public float4 A, B, C; public int N; public float At; }
        readonly Dictionary<int, WandSet> wands = new Dictionary<int, WandSet>();

        /// <summary>The flame troopers of squad <paramref name="id"/> drawn within the last half second: their foot points
        /// (facing in w) into <paramref name="dst"/>; returns how many (0: not drawn up close, use the squad's muzzle).</summary>
        public int FlameTroopers(int id, float time, float4[] dst)
        {
            if (dst == null || !wands.TryGetValue(id, out var w) || time - w.At > .5f) return 0;
            int n = Math.Min(w.N, dst.Length);
            if (n > 0) dst[0] = w.A;
            if (n > 1) dst[1] = w.B;
            if (n > 2) dst[2] = w.C;
            return n;
        }

        bool Flaming(int id, float time) => flameAt.TryGetValue(id, out float at) && time - at >= 0f && time - at < FlameHold;

        /// <summary>A shot seen in the combat stream: the shooter keeps facing its target for a while.</summary>
        public void NoteShot(int shooter, int target, float time, Vector2? point = null)
        {
            if (shooter > 0) { lastShot[shooter] = (target, time, point); shotCounts.TryGetValue(shooter, out int shots); shotCounts[shooter] = shots + 1; }
            if (target > 0) incoming[target] = (time, shooter);
            ShotNoted?.Invoke(shooter, target);   // bodycam: recoil and incoming fire (SE.Runtime.CameraControl.BodyCam)
        }

        void Ensure(int n)
        {
            if (yaw.Length >= n) return;
            int s = Math.Max(n, yaw.Length * 2);
            Array.Resize(ref yaw, s); Array.Resize(ref turret, s); Array.Resize(ref px, s); Array.Resize(ref pz, s);
            Array.Resize(ref seen, s); Array.Resize(ref kindOf, s);
            Array.Resize(ref torsoOf, s); Array.Resize(ref strikeDrone, s); Array.Resize(ref gunnerDown, s); Array.Resize(ref droneTeam, s);
            Array.Resize(ref speed, s); Array.Resize(ref wheelPhase, s); Array.Resize(ref spread, s);
            Array.Resize(ref gaitPhase, s); Array.Resize(ref turnRate, s);
            Array.Resize(ref suspensionPitch, s); Array.Resize(ref suspensionRoll, s);
            Array.Resize(ref pitchRate, s); Array.Resize(ref rollRate, s); Array.Resize(ref lastSpeed, s); Array.Resize(ref kickedAt, s);
            Array.Resize(ref treadTravel, s);
            Array.Resize(ref airX, s); Array.Resize(ref airZ, s); Array.Resize(ref airH, s); Array.Resize(ref airBank, s); Array.Resize(ref airLive, s);
            Array.Resize(ref airAlt, s); Array.Resize(ref srvX, s); Array.Resize(ref srvZ, s); Array.Resize(ref srvSpeed, s);
            Array.Resize(ref stillFor, s); Array.Resize(ref coverBlend, s); Array.Resize(ref trenchIn, s); Array.Resize(ref deployState, s);
            Array.Resize(ref coverArmor, s);
            Array.Resize(ref coverDx, s * MaxFigures); Array.Resize(ref coverDz, s * MaxFigures);
            Array.Resize(ref culledFrame, s);
            EnsureReadability(s);
            EnsureInfantry(s); EnsureFormation(s); EnsureVehicleMotion(s);
            int old = ids.Length;
            Array.Resize(ref ids, s);
            for (int i = old; i < s; i++) ids[i] = -1;
        }

        // Military paint: each faction fields its own camouflage scheme, with only a hint of its colour.
        // Aircraft wear lighter sky greys; autonomous machines a dark gunmetal.
        static readonly float3[] Camo =
        {
            new float3(0.33f, 0.35f, 0.22f),   // olive drab
            new float3(0.37f, 0.39f, 0.38f),   // field grey
            new float3(0.56f, 0.49f, 0.35f),   // desert sand
            new float3(0.22f, 0.29f, 0.21f),   // forest green
            new float3(0.31f, 0.35f, 0.39f),   // slate
            new float3(0.4f, 0.33f, 0.25f),    // dark earth
            new float3(0.45f, 0.44f, 0.36f),   // khaki
            new float3(0.27f, 0.3f, 0.28f),    // dark green-grey
        };

        static float3 Paint(int owner, Kind kind, float3 team)
        {
            float3 camo = Camo[((owner % Camo.Length) + Camo.Length) % Camo.Length];
            if (IsAir(kind)) camo = math.lerp(camo, new float3(0.55f, 0.58f, 0.6f), 0.65f);
            if (kind == Kind.AutoTank || kind == Kind.Exo) camo = math.lerp(camo, new float3(0.32f, 0.33f, 0.35f), 0.5f);
            // 2026-11-16: stronger team colour on vehicles (the hull paint carries it, not just a marking) and a lift
            // so nothing reads near-black under the grade; troops keep a field uniform (their helmet and shoulders
            // carry the team colour) but a lighter one.
            bool troop = kind == Kind.Infantry || kind == Kind.Mortar || kind == Kind.Exo;
            // Review V: the Blender models were drawn inside-out until ModelLibrary fixed their winding; lit properly
            // the old lift and 36 % tint read as pastel toys, so the paint is back near its camouflage value.
            // Final pass: at 24 % the red team's hulls read salmon (a pale mix of olive and red, then lifted). The team
            // colour is now first brought down to the camouflage's own brightness, so a strong tint saturates the
            // hull without lightening it, and the lift is multiplicative (an added constant greys colours out).
            const float lr = .3f, lg = .59f, lb = .11f;
            float camoLum = math.dot(camo, new float3(lr, lg, lb));
            float3 deep = math.saturate(team * (camoLum * 1.15f / math.max(math.dot(team, new float3(lr, lg, lb)), .05f)));
            float tint = troop ? 0.2f : IsAir(kind) ? 0.42f : 0.48f;   // aircraft: their light sky grey turned pink at .3
            var paint = math.lerp(camo, deep, tint);
            if (!troop)
            {
                float l = math.dot(paint, new float3(lr, lg, lb));
                paint = math.saturate(l + (paint - l) * 1.15f);
            }
            return troop ? paint * 1.12f + 0.02f : paint * 1.1f;
        }

        /// <summary>Capture aid (art): equipment bits added to every rigged soldier, to review the barracks kit in the showcase
        /// (`UnitRenderer.DebugKit = 32 | 64 | 128 | 256` from a script eval). 0 in play.</summary>
        public static int DebugKit;

        /// <summary>The operational figure's instance colour: the team colour for the atlas figure (its headgear takes it, the
        /// uniform a light cast; art 2026-12-13), else the old 45 % team blend over the whole box figure.</summary>
        static float4 SimpleFigureColor(float4 body, float3 team) => new float4(simpleAtlas ? team : math.lerp(body.xyz, team, .45f), 0);
        static readonly bool simpleAtlas = ModelLibrary.UsesAtlas("SoldierSimple0");

        static float Approach(float a, float b, float rate)
        {
            float d = Mathf.DeltaAngle(a * Mathf.Rad2Deg, b * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            return a + Mathf.Clamp(d, -rate, rate);
        }

        public unsafe void Update(UnitStore store, WorldModel world, Func<int, float4> civColor, float camX, Vector3 focus, float camDist, float time, float dt, StructureStore structures = null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Array.Clear(SubMs, 0, SubMs.Length); subLast = t0;
            frameDt = Mathf.Clamp(dt, 0f, .1f);
            frameNo++;
            ConfigureBatches(!PerfFlags.LegacyUnitBounds);   // scale phase 2: tight bounds (set before Clear resets the tracking)
            foreach (var b in batches) b.Clear();
            foreach (var b in details) b.Clear();
            foreach (var b in soldiers) b?.Clear();
            ClearMerged();
            readabilityCamDist = camDist;
            BeginReadability(civColor);
            Badges.Clear(); badgeIndex.Clear();
            BeginIcons(camDist, Camera.main, focus);   // fb/readable: unit icons and ground team rings (UnitRenderer.Icons.cs)
            BeginTreeLook();   // fb/treelook (UnitRenderer.TreeLook.cs)
            armorCount = 0;
            if (!world.Ready) return;
            var grid = world.Grid;
            var view = world.View;
            airGround = view;   // fb/cleanup: the ground the aircraft's terrain reference follows (UnitRenderer.Flight.cs)
            if (structures != null && (footprintRevision != structures.Revision || footprintEpoch != world.Epoch))
            {
                footprintRevision = structures.Revision; footprintEpoch = world.Epoch;
                // B5: the per-tile lists are pooled (a revision bump, several a second in a big battle, rebuilt ~4,000 lists)
                foreach (var old in footprints.Values) { old.Clear(); footprintPool.Push(old); }
                footprints.Clear();
                wallPieces.Clear();
                foreach (var b in structures.Buildings.Values)
                {
                    if (!b.HasPosition || b.Memory) continue;
                    // fb/citywalls: wall arcs are tested on their own (a gate lets men through)
                    if (b.IsWall) { if (b.Done && b.Type != "city_gate") wallPieces.Add(b); continue; }
                    int tile = HexMath.TileAt(b.X, b.Z, view.W, view.H, view.Wrap != 0);
                    if (tile < 0) continue;
                    if (!footprints.TryGetValue(tile, out var list))
                        footprints[tile] = list = footprintPool.Count > 0 ? footprintPool.Pop() : new List<SE.Core.Protocol.BuildingRecord>();
                    list.Add(b);
                }
            }
            Ensure(store.SlotCount);
            LastWallPieces = wallPieces.Count; LastFootprintTiles = footprints.Count;   // fb/midfps diagnostics
            frameTime = time;
            SetAirZoom(camDist, Camera.main);   // airhimars: aircraft draw-height compression for this zoom (UnitRenderer.Flight.cs)
            int level = camDist > StrategicDistance ? 0 : camDist > OperationalDistance ? 1 : 2;
            var viewCam = Camera.main;
            airEyeOk = viewCam != null && !PovTrueHeights;   // bodycam: true sizes seen from the unit's own eye
            if (airEyeOk) airEye = viewCam.transform.position;
            bool cullView = !PerfFlags.LegacyUnitCull && viewCam != null;
            if (cullView) GeometryUtility.CalculateFrustumPlanes(viewCam, viewPlanes);
            Culled = 0;
            float vehicleScale = WorldScale.Vehicle;
            float markerScale = Mathf.Clamp(camDist * 0.0065f, 0.3f, 2.4f);
            // scale phase 2: distance LOD from the logical eye (ViewLod), and the shadow cut on the unit batches
            bool lod = !PerfFlags.LegacyUnitLod && viewCam != null;
            Vector3 eyeU = viewCam != null ? ViewLod.EyeOr(viewCam) : Vector3.zero;
            float fullD2 = lod ? Sq(FullDetailDistance) : float.PositiveInfinity;
            float vehicleD2 = lod ? Sq(VehicleDetailDistance) : float.PositiveInfinity;
            float sparseD2 = lod ? Sq(SparseFigureDistance) : float.PositiveInfinity;
            int simpleFigures = lod ? Mathf.Clamp(SimpleFigures, 1, 4) : 4;
            shadowCut.Enabled = lod && !float.IsInfinity(ShadowLodDistance);
            shadowCut.Eye = new float3(eyeU.x, eyeU.y, eyeU.z);
            shadowCut.RadiusSq = Sq(ShadowLodDistance);
            mergedOn = !PerfFlags.LegacyUnitLod;   // merged vehicle LODs (UnitRenderer.MergedLods.cs); unitlod keeps the stand-ins
            mergedFarView = camDist > VehicleLodDistances[0];
            // strategic badges are wide: a larger margin so a badge straddling the screen edge is still built
            float cullMargin = level == 0 ? CullMargin + markerScale * 3f : CullMargin;
            // pass 1: positions (base image) for every live slot, so turrets can aim at other units
            if (PerfFlags.LegacyUnitJobs)
            {
                for (int s = 0; s < store.SlotCount; s++)
                {
                    ref var u = ref store.Records[s];
                    if (!u.InUse || SE.Runtime.Horde.HordeTypes.Is(store.Types, u.TypeIndex)) continue;   // the Blight draws itself (HordeRenderer)
                    Pass1Slot(s, store, grid, time, dt);
                }
            }
            else Pass1Jobs(store, grid, time, dt);   // client phase 3: Burst job over the plain ground slots (UnitRenderer.Jobs.cs)
            long tl = System.Diagnostics.Stopwatch.GetTimestamp();
            SquadLosses(store, world, time);   // fb/deaths: men a squad lost fall where they stood (UnitRenderer.Casualties.cs)
            Pass1Parts[3] = MsSince(ref tl);
            SubMark(SubPass1);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            PassTwo(store, world, structures, civColor, camX, focus, camDist, time, dt, t0, t1, grid, view, level, cullView, vehicleScale, markerScale,
                eyeU, fullD2, vehicleD2, sparseD2, simpleFigures, cullMargin);
        }

        /// <summary>Pass 1 for one slot on the main thread: new slots, aircraft, units emerging from a door, and (with
        /// -perf-legacy unitjobs) every slot.</summary>
        void Pass1Slot(int s, UnitStore store, HexGrid grid, float time, float dt)
        {
            {
                ref var u = ref store.Records[s];
                bool fresh = ids[s] != u.Id;
                float oldX = px[s], oldZ = pz[s];
                if (fresh)
                {
                    ids[s] = u.Id;
                    string type = store.Types.Name(u.TypeIndex);
                    kindOf[s] = Classify(type);
                    torsoOf[s] = Torso(type);
                    menMax[s] = (byte)Math.Min(MaxFigures, SquadMen(type));
                    ringSize[s] = RingSizeOf(kindOf[s], menMax[s]);
                    strikeDrone[s] = type == "oneway_drone";
                    droneTeam[s] = type == "repair_drone_team";
                    store.Heading(s, out float hx0, out float hz0);
                    yaw[s] = turret[s] = u.Motion.Present ? store.Facing(s) : hx0 != 0 || hz0 != 0 ? Mathf.Atan2(hx0, hz0) : (u.Id * 0.618f) % 6.283f;
                    airLive[s] = false;
                    speed[s] = spread[s] = wheelPhase[s] = 0f;
                    gaitPhase[s] = (u.Id * .618f % 1f) * math.PI * 2;
                    turnRate[s] = suspensionPitch[s] = suspensionRoll[s] = pitchRate[s] = rollRate[s] = lastSpeed[s] = 0; kickedAt[s] = -100;
                    treadTravel[s] = 0;
                    stillFor[s] = coverBlend[s] = trenchIn[s] = deployState[s] = 0; coverArmor[s] = -1;
                    if (s < podElev.Length) { podElev[s] = 0; podTube[s] = 0; }   // airhimars: the launcher pod starts stowed
                    srvSpeed[s] = 0; airAlt[s] = u.Motion.Present ? u.Motion.Altitude : 0;
                }
                store.Position(s, out px[s], out pz[s]);
                // an aircraft on server motion: oldX is where it was drawn (FlySnapshot's dead-reckoned track), not the
                // interpolated point just read, so this difference was noise (its speed swung 1-3 u/s at 2 u/s cruise and
                // shook the hover bob and pitch); FlySnapshot sets its speed from the track instead (motion pass 3)
                if (!fresh && dt > 0f && !(u.Motion.Present && IsAir(kindOf[s])))
                {
                    float dx = grid.DxWrap(oldX, px[s]), dz = pz[s] - oldZ;
                    speed[s] = Mathf.Lerp(speed[s], Mathf.Min(4f, Mathf.Sqrt(dx * dx + dz * dz) / dt), 1f - Mathf.Exp(-dt * 10f));
                    float rolled = Mathf.Sqrt(dx * dx + dz * dz) * (SE.Core.Units.UnitFlags.Reversing(u.Flags) ? -1f : 1f);   // reversing vehicles roll their wheels / tracks backwards (combat behaviour bits)
                    wheelPhase[s] = (wheelPhase[s] + rolled / .0247f) % (Mathf.PI * 2f);
                    treadTravel[s] += rolled;
                    gaitPhase[s] = (gaitPhase[s] + Mathf.Sqrt(dx * dx + dz * dz) / (kindOf[s] == Kind.Exo ? .068f : .056f) * math.PI * 2) % (math.PI * 2);
                }
                if (IsFoot(kindOf[s])) TrackFoot(s, fresh, oldX, oldZ, u.Hp, grid, dt, time);   // UnitRenderer.Infantry.cs
                if (IsAir(kindOf[s]))
                {
                    if (u.Motion.Present) FlySnapshot(s, kindOf[s], u.Motion, store, grid, fresh, dt);
                    else Fly(s, u.Id, kindOf[s], store, grid, time, dt);
                }
                else
                {
                    stillFor[s] = speed[s] > .012f ? 0 : stillFor[s] + dt;
                    var k0 = kindOf[s];
                    if (k0 == Kind.Tank || k0 == Kind.AutoTank || k0 == Kind.Apc || k0 == Kind.ArmoredCar || k0 == Kind.SpGun || k0 == Kind.Ifv)
                    {
                        if (armorCount >= armorSlots.Length) Array.Resize(ref armorSlots, armorSlots.Length * 2);
                        armorSlots[armorCount++] = s;
                    }
                }
            }
        }

        unsafe void PassTwo(UnitStore store, WorldModel world, StructureStore structures, Func<int, float4> civColor, float camX, Vector3 focus, float camDist, float time, float dt,
            long t0, long t1, HexGrid grid, TerrainView view, int level, bool cullView, float vehicleScale, float markerScale,
            Vector3 eyeU, float fullD2, float vehicleD2, float sparseD2, int simpleFigures, float cullMargin)
        {
            int drawn = 0;
            BuildAvoidance(store, focus, camDist, level);   // men step round vehicles, other squads and trees (UnitRenderer.Formation.cs)
            SubMark(SubAvoid);
            // client phase 3 (B1, UnitRenderer.Emit.cs): cull and ground heights up front (Burst), simple instances queued for
            // the Burst emitter; -perf-legacy unitemit builds everything here as before
            emitting = !PerfFlags.LegacyUnitEmit;
            int visible = store.SlotCount;
            if (emitting) { BeginEmit(); visible = GroundPrepass(store, world, grid, view, camX, level, cullView, cullMargin, markerScale, camDist); }
            BeginRig(view);   // fb/squadjob: rigged squads for the Burst RigJob (UnitRenderer.RigJob.cs)
            SubMark(SubPrepass);
            int subCat = SubOther;
            for (int it = 0; it < visible; it++)
            {
                SubMark(subCat); subCat = SubOther;
                int s = emitting ? visSlot[it] : it;
                exitFile = false;   // fb/unitexit: set for a squad filing out of a door (below)
                ref var u = ref store.Records[s];
                if (!u.InUse || SE.Runtime.Horde.HordeTypes.Is(store.Types, u.TypeIndex)) continue;   // the Blight draws itself (HordeRenderer)
                // garrisoned squads are inside their structure (server flag 16384, actionGarrison.js): not drawn
                if ((u.Flags & GarrisonedFlag) != 0) continue;
                var kind = kindOf[s];
                bool foot = IsFoot(kind);   // soldiers are drawn at their smoothed squad point (UnitRenderer.Infantry.cs)
                float x = grid.NearX(foot ? sqX[s] : px[s], camX), z = foot ? sqZ[s] : pz[s];
                float fx = grid.DxWrap(focus.x, x), fz = z - focus.z;
                bool close = level == 2 && fx * fx + fz * fz < (camDist + 3f) * (camDist + 3f);
                int tile = u.Tile;
                float tileHeight = tile >= 0 && tile < grid.N ? view.Height[tile] : 0f;
                // perf pass 2: below strategic zoom every unit on the map used to be built as a detailed model or a
                // squad of rigged figures (and drawn, with shadows) wherever it was; only those in view are now.
                // The margin covers shadows cast into the frame and men stepping in at the screen edge.
                // Scale phase 2: strategic badges are culled too (wider margin); LegacyUnitCull turns all culling off,
                // LegacyUnitLod only the strategic part.
                if (!emitting && cullView && (level > 0 || !PerfFlags.LegacyUnitLod) && !IsAir(kind) && u.Id != PovUnit)   // emitting: culled in GroundPrepass; bodycam: never its own unit
                {
                    var wp = new Vector3(x, tileHeight, -z);
                    bool inView = true;
                    for (int k = 0; k < 6 && inView; k++) inView = viewPlanes[k].GetDistanceToPoint(wp) > -cullMargin;
                    if (!inView) { Culled++; culledFrame[s] = frameNo; continue; }
                }
                {
                    float ex = x - eyeU.x, ey = tileHeight - eyeU.y, ez = -z - eyeU.z;
                    eyeDistSq = ex * ex + ey * ey + ez * ez;
                }
                // scale phase 2: full detail (rigged soldiers man for man, vehicles as parts) only near the eye
                bool closeVehicle = close && eyeDistSq < vehicleD2;
                if (close && eyeDistSq >= fullD2) close = false;
                squadFigureCap = eyeDistSq >= sparseD2 ? Math.Min(2, simpleFigures) : simpleFigures;
                float ground = emitting ? visGround[it] : view.GroundHeight(x, z);   // emitting: GroundJob did all of this
                // vehicles and troops cross bridges on the deck, not the river bed
                if (emitting) { }
                else if (tile >= 0 && tile < grid.N && world.Road[tile] != 0 && (world.IsRiver(tile) || view.Water[tile] > -1e8f))
                    ground = Mathf.Max(ground, RoadCurve.SupportHeight(world, x, z));
                else if (tile >= 0 && tile < grid.N && world.Road[tile] != 0)
                    ground = Mathf.Max(ground, RoadCurve.SupportHeight(world, x, z));
                else if (tile >= 0 && tile < grid.N && view.Water[tile] > ground) ground = view.Water[tile];   // embarked
                // Troops in a trench stand on its floor, which is the shared ground height (TrenchRenderer draws the
                // works standing on the terrain), so nothing is subtracted here (an extra drop sank them into the ground).
                // facing: along the path when moving; toward the last target when engaging
                store.Heading(s, out float hx, out float hz);
                bool moving = hx != 0 || hz != 0;
                // fb/unitexit: a unit rolling out of its facility faces the way it is drawn moving (out of the door, then on
                // toward where the server has it) and counts as moving until it has caught up
                float exHx = 0f, exHz = 0f;
                bool exitRoll = store.EmergingCount > 0 && store.EmergeHeading(u.Id, out exHx, out exHz);
                if (exitRoll) { hx = exHx; hz = exHz; moving = true; }
                float wantHull = exitRoll ? Mathf.Atan2(hx, hz) : u.Motion.Present ? store.Facing(s) : moving ? Mathf.Atan2(hx, hz) : yaw[s];
                float wantTurret = wantHull, aimRange = -1f, aimDy = 0f;
                int aimSlot = -1;   // aamodel: the target's slot (the AA guns elevate toward an aircraft as drawn)
                int target = u.Target;
                float shotAge = lastShot.TryGetValue(u.Id, out var shot) ? time - shot.time : 100f;
                if (shotAge < 6f && shot.target > 0) target = shot.target;
                if (target > 0 && store.SlotOf.TryGetValue(target, out int ts))
                {
                    float tx = grid.DxWrap(px[s], px[ts]), tz = pz[ts] - pz[s];
                    if (tx * tx + tz * tz > 1e-6f)
                    {
                        wantTurret = Mathf.Atan2(tx, tz); aimRange = Mathf.Sqrt(tx * tx + tz * tz); aimSlot = ts;
                        if (kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.FieldGun) aimDy = view.GroundHeight(px[ts], pz[ts]) - ground;   // bodycam2: the gun elevates to it
                        if (!moving && !HasTurret(kind)) wantHull = wantTurret;   // guns, infantry and cars turn bodily
                    }
                }
                else if (shotAge < 3f && shot.point.HasValue)
                {
                    var aim = shot.point.Value;
                    wantTurret = Mathf.Atan2(grid.DxWrap(x, aim.x), aim.y - z); aimRange = new Vector2(grid.DxWrap(x, aim.x), aim.y - z).magnitude;
                    if (kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.FieldGun) aimDy = view.GroundHeight(aim.x, aim.y) - ground;
                    if (!moving && !HasTurret(kind)) wantHull = wantTurret;
                }
                float previousFacing = yaw[s];
                // Continuous snapshots already interpolate authoritative steering. A second,
                // slower hull filter made fast vehicles visibly slide sideways through turns.
                yaw[s] = u.Motion.Present ? wantHull : Approach(yaw[s], wantHull, dt * 2.2f);
                turnRate[s] = Mathf.Lerp(turnRate[s], Mathf.DeltaAngle(previousFacing * Mathf.Rad2Deg, yaw[s] * Mathf.Rad2Deg) * Mathf.Deg2Rad / Mathf.Max(.001f, dt), 1 - Mathf.Exp(-dt * 8));
                // Turrets traverse at a believable rate (a main-gun turret ~45°/s, light mounts faster),
                // independently of the hull: a tank keeps its gun on the target while it drives past.
                // Motion pass: the turret is a heavy mass on a traverse motor (UnitRenderer.Vehicles.cs TurretSlew): it
                // accelerates up to its rate and decelerates onto the target, instead of snapping between full rate and none.
                // airhimars: the missile battery's pod traverses on its turntable only while the battery is on its jacks
                if (kind == Kind.Launcher) wantTurret = LauncherAim(s, u.Flags, moving, yaw[s], wantTurret, aimRange);
                TurretSlew(s, kind, wantTurret, time, dt);
                if (kind == Kind.Tank || kind == Kind.AutoTank) GunElevate(s, aimDy, aimRange, dt);   // bodycam2 (UnitRenderer.Vehicles.cs)
                else if (kind == Kind.SpGun && !PerfFlags.OffGunLay) GunLay(s, aimRange, dt);   // fb/jank: the barrel lays for range (UnitRenderer.GunLay.cs)
                else if (kind == Kind.FieldGun && !PerfFlags.OffGunLay) FieldGunLay(s, aimDy, aimRange, dt);   // fb/polishmove: the towed gun too
                if (kind == Kind.AirDefense) AirDefenseStep(s, aimSlot, aimRange);   // gun elevation (UnitRenderer.AirDefense.cs)
                float4 team = civColor(u.Owner);
                float hp = Mathf.Clamp01(u.Hp / 100f);
                StepGunner(s, u.Hp);   // fb/gunner: off the open mount while the vehicle burns
                float4 body = new float4(Paint(u.Owner, kind, team.xyz) * (0.84f + 0.16f * hp), 0);
                var p = new float3(x, ground, z);
                drawn++;
                figureTeam = HelmetPaint(team.xyz);   // fb/readable: field paint on the helmet cover, not a saturated sticker
                bool selectedUnit = Selected.Contains(u.Id);
                bool hostile = !IsAir(kind) && IsHostile != null && IsHostile(u.Owner);
                // engineers carry no team circle (user request 2026-11-18): only the selection ring when selected
                bool ringless = torsoOf[s] == Detail.Engineer && !selectedUnit;
                // battle-feel declutter (2026-12-12, user: "without too much clutter"): close in, the team reads from the
                // models (helmets, shoulders, hull paint), so a ground ring is drawn only for the selection and the unit
                // under the cursor; from TeamRingDistance out, where models shrink, a faint team ring fades back in.
                // Enemy role glyphs likewise appear only when hovered or zoomed out to GlyphDistance.
                bool hovered = u.Id == HoverId;
                bool marked = selectedUnit || hovered;
                // 0.8.1: a subtle ring under friendly ground units (yours: 1, allies: 2) at every battle zoom (GroundRing)
                // 0.9.0: both are Settings › Interface switches; an enemy's (3, off by default) is the same ring in a muted enemy tint
                int friend = IsAir(kind) ? 0 : hostile ? (EnemyRings ? 3 : 0) : FriendlyRings ? (IsOwn == null || IsOwn(u.Owner) ? 1 : 2) : 0;
                // the switches cover the zoomed-out team rings too (friend > 0 already fades them in from TeamRingDistance);
                // enemy role glyphs stay whatever the switch says
                bool ring = marked || friend > 0;
                // fb/readable: every drawn unit into this frame's icons (aircraft at their drawn height), whose and what
                bool foe = IsHostile != null && IsHostile(u.Owner);
                if (iconsActive) IconUnit(s, kind, x, IsAir(kind) ? ground + (u.Motion.Present ? Mathf.Max(0f, DrawnAlt(s, airAlt[s])) : .6f) : ground + .04f, z,
                    u.Owner, team, foe, selectedUnit, hovered, !foe && (IsOwn == null || IsOwn(u.Owner)));
                if (level > 0 && (selectedUnit || !IsAir(kind)) && (ring || (hostile && camDist >= GlyphDistance)))
                {
                    // whose unit it is: the team outline circle (or the selection ring)
                    if (!ringless && ring) GroundRing(x, emitting ? visRingGround[it] : RingGround(view, x, ground, z, s), z, s, team, selectedUnit, camDist, marked ? RingStyleOf(u.Stance, u.Flags) : RingSolid, u.Flags, marked, friend);
                    // and what it is: a role glyph over an enemy under the cursor, or over every enemy when zoomed out
                    if (hostile && iconAlpha <= 0f && (hovered || camDist >= GlyphDistance)) RoleGlyph(s, kind, p, team, camDist);   // fb/readable: the icons say it once they show
                }
                else if (selectedUnit)
                    Put(Model.Ring, new float3(x, ground + 0.015f, z), 0, new float3(markerScale * 1.4f), new float4(.54f, .86f, .65f, .18f));
                if (level > 0 && !IsAir(kind))
                {
                    ContactShadow(kind, s, x, ground, z, yaw[s], close);   // grounding blob (UnitRenderer.ContactShadows.cs)
                    TeamPool(kind, s, x, ground, z, team, foe ? 3 : IsOwn == null || IsOwn(u.Owner) ? 1 : 2, camDist);   // fb/readable: the team ring on the ground at mid zoom
                    TreeLookUnit(kind, s, x, ground, z, team, selectedUnit, !foe && (IsOwn == null || IsOwn(u.Owner)), yaw[s], level, vehicleScale, view);   // fb/treelook: pushes trees, canopy cutout, x-ray
                    GrassTrampleUnit(kind, s, x, z, yaw[s]);   // fb/grassgpu: presses the blade field flat (UnitRenderer.GrassTrample.cs)
                }
                if (level == 0)
                {
                    if (iconsActive) continue;   // fb/readable: the icons stand for the unit (UnitRenderer.Icons.cs); -perf-off readable keeps these badges
                    // strategic (bible §29): one badge per type of unit on a hex, shaped by role (circle:
                    // infantry, rectangle: vehicles, diamond: aircraft) with a dark rim so shape, not
                    // colour alone, tells them apart; units of one kind sharing a hex merge into one
                    // badge whose count the interface prints beside it
                    int cat = IsAir(kind) ? 2 : kind == Kind.Infantry || kind == Kind.Mortar || kind == Kind.Exo ? 0 : 1;
                    long key = ((long)u.Owner << 40) | ((long)Math.Max(0, tile) << 2) | (uint)cat;
                    if (badgeIndex.TryGetValue(key, out int bi)) { var bd = Badges[bi]; bd.Count++; Badges[bi] = bd; continue; }
                    float alt = cat == 2 ? 1.2f : 0.05f;
                    var mc = HighContrast ? new float4(math.saturate(team.xyz * 1.6f), 0.8f) : new float4(team.xyz, cat == 2 ? 0.35f : 0.2f);
                    var rim = new float4(team.xyz * 0.25f, 0f);
                    float m = markerScale;
                    // 2026-11-19 (dots under the terrain): on the highest ground under the whole badge (its team circle,
                    // m * 1.15 across the radius) plus a zoom-scaled clearance, drawn depth-blind (UnitRenderer.Badges.cs)
                    var bp = cat == 2 ? p + new float3(0, alt, 0) : new float3(p.x, emitting ? visRingGround[it] : BadgeGround(view, x, z, ground, m * 1.15f, camDist), p.z);   // B1: GroundJob
                    var discs = badgeDiscs ?? batches[(int)Model.Disc];
                    var plates = badgePlates ?? batches[(int)Model.Plate];
                    switch (cat)
                    {
                        case 0:
                            discs.Add(T(bp, 0, new float3(m * 1.5f, 1f, m * 1.5f), rim));
                            discs.Add(T(bp + new float3(0, 0.01f, 0), 0, new float3(m * 1.2f, 1f, m * 1.2f), mc));
                            break;
                        case 1:
                            plates.Add(T(bp, 0, new float3(m * 1.7f, m * 0.08f, m * 1.15f), rim));
                            plates.Add(T(bp + new float3(0, m * 0.04f, 0), 0, new float3(m * 1.45f, m * 0.08f, m * 0.92f), mc));
                            break;
                        default:
                            plates.Add(T(bp, 0.785f, new float3(m * 1.3f, m * 0.08f, m * 1.3f), rim));
                            plates.Add(T(bp + new float3(0, m * 0.04f, 0), 0.785f, new float3(m * 1.05f, m * 0.08f, m * 1.05f), mc));
                            break;
                    }
                    // battle-feel declutter (2026-12-12): the badge's own dark rim and team fill carry the side at strategic
                    // zoom; the extra team circle and an enemy glyph on every badge are drawn only for the hovered unit
                    if (cat != 2 && u.Id == HoverId)
                    {
                        (badgeRings ?? batches[(int)Model.Ring]).Add(T(bp + new float3(0, 0.012f, 0), 0, new float3(m * 2.3f), new float4(TeamWear(team.xyz), .3f)));
                        if (hostile) RoleGlyph(s, kind, p, team, camDist);
                    }
                    badgeIndex[key] = Badges.Count;
                    Badges.Add(new Badge { MapPos = bp, Count = 1, Category = cat, Owner = u.Owner });
                    continue;
                }
                // 2026-11-20 tank pass: both tanks are drawn larger (10% since the vehicles lane, 2026-12-22) (the server hitbox is unchanged)
                float sc = vehicleScale * (kind == Kind.Tank || kind == Kind.AutoTank ? TankVisualScale : 1f);
                attView = view; attWorld = world; attPosture = (int)((u.Flags >> 17) & 7);   // hull attitude for the merged LOD (UnitRenderer.Vehicles.cs)
                if (KitBegin(s, kind, p, sc, body, team, u.Motion.Equipment)) continue;   // upgrade kit hook (UnitRenderer.UpgradeKit.cs; never replaces the model since 2026-12-19)
                if (kind == Kind.Launcher) LauncherStep(s, u.Flags, moving);   // pod and stabilisers (UnitRenderer.Launcher.cs)
                if (closeVehicle && kind != Kind.Infantry && kind != Kind.Mortar && kind != Kind.Exo && !IsAir(kind))
                {
                    subCat = SubVehicle;
                    // fb/midfps: past VehicleSliceDistance rebuilt every 2nd frame and replayed between (UnitRenderer.Slicing.cs)
                    int every = IsPov(s) ? 1 : VehicleEvery();
                    if (SliceReplay(s, u.Id, p, 0, every)) continue;
                    var slice = BeginSliceRecord(s, u.Id, every, out float sliceDt);
                    float keepDt = frameDt;
                    if (sliceDt >= 0f) frameDt = sliceDt;   // suspension and turret springs advance by the time since the last build
                    AddVehicle(kind, s, p, sc, body, team, shotAge, view, moving, u.Motion.Equipment, (int)((u.Flags >> 17) & 7));
                    if (kind == Kind.FieldGun) AddCrew(u.Id, p, yaw[s], 3, body, time, view, x, z);
                    frameDt = keepDt;
                    if (slice != null) EndSliceRecord(slice, p, 0);
                    continue;
                }
                // fb/midfps: a ground vehicle as its merged LOD or stand-in, past VehicleSliceDistance: rebuilt every 2nd frame
                // and replayed between (UnitRenderer.Slicing.cs; key 1 keeps it apart from a detailed build of the same slot)
                UnitSlice mergedSlice = null;
                float mergedKeepDt = frameDt;
                if (!IsFoot(kind) && !IsAir(kind))
                {
                    subCat = SubMerged;
                    int every = IsPov(s) ? 1 : MergedEvery();
                    if (SliceReplay(s, u.Id, p, 1, every)) continue;
                    mergedSlice = BeginSliceRecord(s, u.Id, every, out float mergedDt);
                    if (mergedDt >= 0f) frameDt = mergedDt;
                }
                switch (kind)
                {
                    case Kind.Infantry:
                    case Kind.Mortar:
                    case Kind.Exo:
                    {
                        // Under fire: the squad goes to ground facing whoever is shooting at it, behind a friendly
                        // vehicle when one stands close by.
                        var threat = new float2(Mathf.Sin(yaw[s]), Mathf.Cos(yaw[s]));
                        NoteMenPath(s, close);   // fb/deaths: which men a later loss removes
                        UpdateDig(s, UnitFlags.Dug(u.Flags), moving, yaw[s], time, dt);   // fb/infantryanim: the men go to their holes (UnitRenderer.InfantryAnim.cs)
                        bool underFire = incoming.TryGetValue(u.Id, out var inc) && time - inc.time < 5f && time >= inc.time;
                        if (underFire && inc.shooter > 0 && store.SlotOf.TryGetValue(inc.shooter, out int shooterSlot) && shooterSlot < px.Length)
                        {
                            var toShooter = new float2(grid.DxWrap(px[s], px[shooterSlot]), pz[shooterSlot] - pz[s]);
                            if (math.lengthsq(toShooter) > 1e-6f) threat = math.normalize(toShooter);
                        }
                        // while the men are still coming back out from behind a vehicle, keep that vehicle as their reference
                        int keptArmor = coverArmor[s];
                        bool keepValid = keptArmor >= 0 && keptArmor < store.SlotCount && store.Records[keptArmor].InUse && coverBlend[s] > 0f && !moving;
                        coverArmor[s] = underFire && !moving && kind != Kind.Mortar ? FindCoverArmor(s, u.Owner, store, grid) : keepValid ? keptArmor : -1;
                        int deployHint = (u.Flags & DeployedFlag) != 0 ? 2 : (u.Flags & SettingUpFlag) != 0 ? 1 : 0;
                        subCat = close ? SubRig : SubSimple;
                        // fb/unitexit: a squad filing out of a door is built on the managed path (AddSquad: the men in single
                        // file, each drawn once he is through the doorway), not by the Burst emitter or rig job
                        exitFile = store.ExitingCount > 0 && !PerfFlags.OffDoors && store.ExitDoor(u.Id, out exitDoorX, out exitDoorZ, out exitDirX, out exitDirZ, out _);
                        if (exitFile) exitDoorX = grid.NearX(exitDoorX, x);
                        bool viaEmitter = emitting && !close && !exitFile;
                        if (viaEmitter)   // B1: simple figures built by the Burst emitter (UnitRenderer.Emit.cs SquadJob)
                            PushSquad(s, u.Id, kind, x, z, ground, yaw[s], moving, target > 0 || shotAge < 2.4f, shotAge, body, u.Motion.Equipment,
                                (u.Flags & 256) != 0, underFire, threat, deployHint, AliveMen(s, u.Id, u.Hp), (u.Flags >> 17) & 7, (u.Flags >> 20) & 3, view);
                        // fb/midfps: trailer pass 3 put the cheer test between this else and AddSquad, so every squad handed to the
                        // Burst emitter was built a second time here (its simple figures drawn twice and its men's springs stepped
                        // twice a frame); -perf-legacy squadtwice restores that for A/B timing
                        if (!viaEmitter || PerfFlags.LegacySquadTwice)
                        {
                            int alive = AliveMen(s, u.Id, u.Hp);
                            // fb/midfps: a distant rigged squad is rebuilt every 2nd / 3rd frame and replayed between (UnitRenderer.Slicing.cs)
                            bool sliceable = close && !exitFile && u.Id != PovUnit && OrbitRange <= 0f && !(torsoOf[s] == Detail.Rifle && ((u.Motion.Equipment >> KitFlameShift) & 3) != 0);
                            int every = sliceable ? SquadEvery() : 1;
                            // fb/squadjob: the Burst RigJob builds (or replays) it unless it needs the managed path (UnitRenderer.RigJob.cs)
                            if (close && !exitFile && RigJobFor(s, u.Id, p, u.Motion.Equipment))
                            {
                                if (!RigSliceReplay(s, u.Id, p, alive, every))
                                {
                                    ownerOfRig = u.Owner;
                                    PushRig(s, u.Id, kind, p, yaw[s], moving, target > 0 || shotAge < 2.4f, time, dt, shotAge, body, x, z, u.Motion.Equipment,
                                        (u.Flags & 256) != 0, underFire, threat, deployHint, alive, (u.Flags >> 17) & 7, (u.Flags >> 20) & 3, every, view);
                                }
                            }
                            else if (!SliceReplay(s, u.Id, p, alive, every))
                            {
                                var slice = BeginSliceRecord(s, u.Id, every, out float sliceDt);
                                float keepDt = frameDt;
                                if (sliceDt >= 0f) frameDt = sliceDt;   // the men advance by the time since their last build
                                if (close) rigManaged++;   // fb/squadjob diagnostics
                                squadCheer = cheerCount > 0 && CheersAt(x, z, u.Owner, time);
                                AddSquad(s, u.Id, kind, p, yaw[s], close ? 2 : 1, moving, target > 0 || shotAge < 2.4f, time, sliceDt >= 0f ? sliceDt : dt, shotAge, body, ground, view, x, z, u.Motion.Equipment,
                                    (u.Flags & 256) != 0, underFire, threat, deployHint, alive, (u.Flags >> 17) & 7, (u.Flags >> 20) & 3);
                                frameDt = keepDt;
                                if (slice != null) EndSliceRecord(slice, p, alive);
                            }
                        }
                        if (close && droneTeam[s] && !moving) AddDroneCase(x, z, yaw[s], body, view);   // UnitRenderer.RepairDrone.cs
                        exitFile = false;
                        break;
                    }
                    case Kind.Tank:
                    case Kind.AutoTank:
                    case Kind.SpGun:
                    {
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;   // merged LOD (UnitRenderer.MergedLods.cs)
                        float k = kind == Kind.AutoTank ? 1.18f : 1f;
                        var tint = kind == Kind.AutoTank ? new float4(body.xyz, 0.05f) : body;
                        bool auto = kind == Kind.AutoTank;
                        Put(auto ? Model.AutoHull : Model.Hull, p, yaw[s], new float3(sc * k * .64f, sc * k, sc * k * 1.12f), tint);   // true proportions (see AddVehicle)
                        Put(auto ? Model.AutoTurret : Model.Turret, p + RecoilOffset(turret[s], BarrelRecoil(kind, shotAge) * .4f * sc * k), turret[s], new float3(sc * k * .8f, sc * k, sc * k * (kind == Kind.SpGun ? 1.5f : 1f)), tint);   // recoil: UnitRenderer.Recoil.cs
                        break;
                    }
                    case Kind.Apc:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        Put(Model.Apc, p, yaw[s], new float3(sc), body);
                        break;
                    case Kind.Ifv:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        // operational zoom: a shorter, taller tank hull under a small turret (the IFV mesh is drawn close up)
                        Put(Model.Hull, p, yaw[s], new float3(sc * .64f, sc * 1.12f, sc * 1.0f), body);
                        Put(Model.Turret, p + new float3(0, sc * .06f, 0), turret[s], new float3(sc * .55f, sc * .8f, sc * .62f), body);
                        break;
                    case Kind.ArmoredCar:
                    {
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        // the gun truck at true scale (as close up), its roof mount turning on the ring
                        Put(Model.Car, p, yaw[s], new float3(sc), body);
                        var ringAt = MapSpace.W(p) + math.rotate(quaternion.RotateY(MapSpace.Yaw(yaw[s])), CarRing * sc);
                        PutQ(Model.CarGun, ringAt, quaternion.RotateY(MapSpace.Yaw(turret[s])), new float3(sc), body);
                    }
                        break;
                    case Kind.Buggy:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        Put(Model.Buggy, p, yaw[s], new float3(sc * 0.75f), body);
                        break;
                    case Kind.Technical:
                        // 2026-12-19: its merged LOD; without one, the buggy stand-in with the gun truck's mount on the bed
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        Put(Model.Buggy, p, yaw[s], new float3(sc * 0.8f), body);
                        PutQ(Model.CarGun, MapSpace.W(p) + math.rotate(quaternion.RotateY(MapSpace.Yaw(yaw[s])), TechMount * sc), quaternion.RotateY(MapSpace.Yaw(turret[s])), new float3(sc * .8f), body);
                        break;
                    case Kind.Truck:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        Put(Model.Truck, p, yaw[s], new float3(sc * 0.9f), body);
                        break;
                    case Kind.FieldGun:
                        if (!MergedVehicle(kind, s, p, sc, body, team, shotAge))
                            Put(Model.Gun, p + RecoilOffset(yaw[s], BodyRecoil(kind, shotAge) * sc), yaw[s], new float3(sc * 0.85f), body);   // recoil: UnitRenderer.Recoil.cs
                        if (level == 2 && eyeDistSq < fullD2) AddCrew(u.Id, p, yaw[s], 3, body, time, view, x, z);
                        break;
                    case Kind.Launcher:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;   // pod lowered only (else the stand-in and its rig)
                        Put(Model.Launcher, p, yaw[s], new float3(sc), body);
                        AddLauncherRig(s, MapSpace.W(p), quaternion.RotateY(MapSpace.Yaw(yaw[s])), sc, body, true);
                        break;
                    case Kind.AirDefense:
                        if (MergedVehicle(kind, s, p, sc, body, team, shotAge)) break;
                        Put(Model.Truck, p, yaw[s], new float3(sc * 0.95f), body);
                        Put(Model.Turret, p + new float3(0, sc * 0.05f, 0), turret[s], new float3(sc * 0.6f, sc * 0.6f, sc * 0.4f), body);
                        break;
                    default:
                        kitBay = kind == Kind.Bomber && u.AirArea < 0 && -u.AirArea - 1 >= 10000;   // aircombat: the bay open on its run (UpgradeKit.cs)
                        AddAircraft(kind, s, u.Id, p, level, closeVehicle, time, AtlasAir(kind) ? TeamMarking(team) : body, u.Motion.Present ? Mathf.Max(0f, DrawnAlt(s, airAlt[s])) : -1f);   // airhimars: drawn height compressed with zoom; fb/cleanup: plus the slow terrain lift (Flight.cs)
                        break;
                }
                OperationalKit(kind, s, p, sc, u.Motion.Equipment, level);   // UnitRenderer.UpgradeKit.cs
                if (mergedSlice != null) { frameDt = mergedKeepDt; EndSliceRecord(mergedSlice, p, 1); }
            }
            SubMark(subCat);
            var rigJob = ScheduleRig(view, time);   // fb/squadjob: runs on the workers alongside the track and emitter jobs
            if (emitting) { FinishTracks(); FinishEmit(view, time, dt); emitting = false; }   // fb/midfps: track links (UnitRenderer.Tracks.cs); B1: squads, sort, one append per batch half
            SubMark(SubEmit);
            FinishRig(rigJob);   // fb/squadjob: the rigged squads' output into their batches (UnitRenderer.RigJob.cs)
            SubMark(SubRigJob);
            EndIcons();   // fb/readable: clusters into icons and count labels
            SubMark(SubIcons);
            BuildingGlyphs(structures, world, civColor, camX, focus, camDist, time);   // §37 building-type cards (UnitRenderer.BuildingGlyphs.cs)
            RankBadges(structures, world, civColor, camX, focus, camDist);   // fb/readable: facility level badges (UnitRenderer.RankBadges.cs)
            SubMark(SubGlyphs);
            DrawCasualties(time, world, focus, camDist);
            SubMark(SubCasualties);
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var b in batches) b.Upload();
            foreach (var b in details) b.Upload();
            foreach (var b in soldiers) b?.Upload();
            UploadMerged();
            UploadReadability();
            SubMark(SubUpload);
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            PositionsMs = (t1 - t0) * f; BuildMs = (t2 - t1) * f; UploadMs = (t3 - t2) * f;
            Drawn = drawn;
            int inst = 0;
            foreach (var b in batches) inst += b.TotalCount;
            foreach (var b in details) inst += b.TotalCount;
            foreach (var b in soldiers) if (b != null) inst += b.TotalCount;
            inst += MergedInstances();
            inst += ReadabilityInstances();
            Instances = inst;
            // forget shots nobody remembers any more
            if (lastShot.Count > 4096) { lastShot.Clear(); shotCounts.Clear(); }
            if (flameAt.Count > 1024) flameAt.Clear();
            if (wands.Count > 1024) wands.Clear();
            if (incoming.Count > 4096) incoming.Clear();
        }

        // Rigged figure poses. Auto picks walk / run / aim / fire / idle from motion and combat.
        const int PoseAuto = 0, PoseKneel = 1, PoseDeploy = 2, PoseHop = 3, PoseDash = 4;
        // 2026-12-12 (docs/art/ANIMATION.md §5): server postures and suppression, and engineers at work
        const int PoseProne = 5, PoseCrawl = 6, PoseCower = 7, PoseRetreat = 8, PoseDive = 9, PoseWork = 10;

        /// <summary>The friendly armoured vehicle (slot) close to this squad and still enough to shelter behind, or -1.</summary>
        int FindCoverArmor(int s, int owner, UnitStore store, HexGrid grid)
        {
            int keep = coverArmor[s], found = -1;
            float best = .45f * .45f;
            for (int i = 0; i < armorCount; i++)
            {
                int a = armorSlots[i];
                if (a == s || a >= store.SlotCount) continue;
                ref var r = ref store.Records[a];
                if (!r.InUse || r.Owner != owner || speed[a] > .08f) continue;
                float dx = grid.DxWrap(px[s], px[a]), dz = pz[a] - pz[s];
                float d2 = dx * dx + dz * dz;
                if (a == keep) d2 *= .6f;   // stay with the vehicle already chosen
                if (d2 < best) { best = d2; found = a; }
            }
            return found;
        }

        /// <summary>Where each man of a set-up mortar team works (lateral, forward of the tube, map units).</summary>
        static float2 CrewSpot(int f) => f switch
        {
            0 => new float2(-.03f, -.012f),    // loader, at the muzzle
            1 => new float2(.032f, -.02f),     // gunner, at the sight
            2 => new float2(-.006f, -.062f),   // ammunition bearer, behind
            3 => new float2(-.085f, .045f),    // the rest kneel out to the flanks and front, watching
            4 => new float2(.085f, .05f),
            _ => new float2(0f, .095f),
        };

        /// <summary>
        /// A squad as individual soldiers. On the move: a column or line, each man on his own gait phase. Halted:
        /// calm idle, or engaged (some kneel). Under fire: each man in turn dashes to cover (behind a friendly
        /// vehicle on the far side from the shooter, else the lowest fold of ground near his place: a shell hole,
        /// a ditch) and kneels facing the threat. A trench is entered with a short hop down, one man after another.
        /// A mortar team halts, kneels round the tube while it is laid down and raised on its baseplate, then
        /// works it. Every choice is seeded by unit id and figure, and nothing here allocates.
        /// </summary>
        unsafe void AddSquad(int slot, int id, Kind kind, float3 p, float facing, int level, bool moving, bool fighting, float time,
            float dt, float shotAge, float4 body, float ground, SE.Core.World.TerrainView view, float x, float z, int equipment, bool assisting,
            bool underFire, float2 threat, int deployHint, int alive = 6, int posture = 0, int suppression = 0)
        {
            // bodycam3 (coordinator: "the squad lying prone at rest in body cam looked odd"): the squad carrying the body cam
            // kneels where the server has it lying down by choice (the expected-fight posture); pinned (suppressed) it stays down
            if (id == PovUnit && posture == 2 && suppression < 2) posture = 1;
            bool flaming = level == 2 && Flaming(id, time);   // flame2: the flame troopers hold the wand while volleys come
            int flameMen = torsoOf[slot] == Detail.Rifle ? (equipment >> KitFlameShift) & 3 : 0;
            var wandSet = new WandSet();
            // up close every man of the squad at full strength has his place and the fallen are left out (the rest
            // keep theirs); further out a few stand for the squad
            int full = Math.Max(1, Math.Min(MaxFigures, (int)menMax[slot]));
            alive = Math.Max(1, Math.Min(full, alive));
            // further out a few simple figures stand for the squad (scale phase 2: how many follows the graphics settings)
            int figures = level == 2 ? full : Math.Min(alive, kind == Kind.Exo ? Math.Min(2, squadFigureCap) : squadFigureCap);
            float scale = kind == Kind.Exo ? WorldScale.Soldier * 1.20f : WorldScale.Soldier;
            spread[slot] = Mathf.Lerp(spread[slot], fighting ? 1f : 0f, 1f - Mathf.Exp(-dt * 3.5f));
            int known = BeginFigures(slot, figures);   // per-soldier motion state (UnitRenderer.Infantry.cs)
            if (level == 2 && !moving && slot < digW.Length && digW[slot] >= 1f && known < figures) known = 0;   // fb/infantryanim: closing in on a dug-in squad, its men start in their holes
            if (posture != postureSeen[slot]) { postureSeen[slot] = posture; postureAt[slot] = time; }
            float rigCycle = RigCycleUnit * scale;   // ground per turn of a man's rig phase (AddRigged locks each gait clip to it)
            math.sincos(facing, out float sn, out float cs);
            bool trench = TryTrenchFrame(view, x, z, out float trenchX, out float trenchZ, out float trenchDirX, out float trenchDirZ, out float trenchFacing, out float trenchBlend);
            var model = kind == Kind.Exo ? Model.Exo : Model.Soldier;
            bool still = !moving && stillFor[slot] > .3f;
            // into a trench: the men drop into the cut one after another (and climb out the same way)
            float trenchGoal = trench && !moving && trenchBlend > .5f ? 1f : 0f;
            float trenchBefore = trenchIn[slot];
            trenchIn[slot] = Mathf.MoveTowards(trenchBefore, trenchGoal, dt * (trenchGoal > trenchBefore ? 1.1f : 2.2f));
            bool trenchShift = trenchIn[slot] != trenchBefore, climbingIn = trenchIn[slot] > trenchBefore;
            // a mortar team sets up when it halts to fire (or the server reports it emplaced) and packs up to move
            bool mortar = kind == Kind.Mortar;
            if (mortar)
            {
                // server flags when present (1 setting up: ~2.8 s to ready, 2 deployed: finish quickly); otherwise derived
                bool wantDeploy = !moving && (deployHint > 0 || stillFor[slot] > .5f && (deployState[slot] > 0f || fighting || shotAge < 20f));
                float rate = !wantDeploy ? 1.6f : deployHint == 2 ? 1.5f : deployHint == 1 ? 1f / 2.8f : 1f / 3.2f;
                deployState[slot] = Mathf.MoveTowards(deployState[slot], wantDeploy ? 1f : 0f, dt * rate);
            }
            float deploy = mortar ? deployState[slot] : 0f;
            float setup = Mathf.SmoothStep(0f, 1f, deploy);
            // fb/infantryanim: dug in, each man in his own hole (UnitRenderer.InfantryAnim.cs; the Burst RigJob mirrors this)
            float dugW = level == 2 && !moving && slot < digW.Length ? digW[slot] : 0f, dugCx = 0f, dugCz = 0f, dugDepth = 0f;
            if (dugW > 0f) { dugCx = x + HexMath.DxWrap(px[slot], digX[slot], view.Period, view.Wrap != 0); dugCz = z + digZ[slot] - pz[slot]; dugDepth = digLevel[slot] >= 2 ? DigDepth2 : DigDepth1; }
            // going to ground under fire (not in a trench, not a mortar crew at its tube; not out of his hole either)
            bool canCover = still && underFire && trenchGoal < .5f && !(mortar && deploy > .05f) && dugW < .5f;
            float coverBefore = coverBlend[slot];
            bool chooseCover = canCover && coverBefore <= 0f;   // each man picks his spot once, as the squad reacts
            coverBlend[slot] = Mathf.MoveTowards(coverBefore, canCover ? 1f : 0f, dt * (canCover ? 1.1f : 1.8f));
            float cover = coverBlend[slot];
            bool coverShift = cover != coverBefore, takingCover = cover > coverBefore;
            int armor = coverArmor[slot];
            float tankX = 0f, tankZ = 0f;
            if (armor >= 0)
            {
                tankX = x + HexMath.DxWrap(px[slot], px[armor], view.Period, view.Wrap != 0);
                tankZ = pz[armor];
            }
            var across = new float2(threat.y, -threat.x);
            float threatYaw = Mathf.Atan2(threat.x, threat.y);
            bool reloadCycle = shotCounts.TryGetValue(id, out int shots) && shots > 0 && shots % 8 == 0;
            // loose squads (UnitRenderer.Formation.cs): halted at ease they loosen into a knot; the file bends along the trail
            float settle = moving || fighting ? 0f : math.smoothstep(.6f, 2.5f, stillFor[slot]);
            float squadSpeed = math.sqrt(sqVx[slot] * sqVx[slot] + sqVz[slot] * sqVz[slot]);
            float squadReach = SquadReach(RingReach(slot), spread[slot], cover);   // in contact the men fan out past the ring (Formation.cs)
            fixed (float* trailRing = trailYaw, trailTime = trailAt)
            {
            TrailStep(trailRing, trailTime, slot, facing, time, known == 0);
            float3* obs = stackalloc float3[MaxObstacles];
            int nObs;
            fixed (int* ah = avoidHead, an = avoidNext) fixed (float* ar = avoidRadius, avx = avoidX, avz = avoidZ)
                nObs = GatherObstacles(slot, sqX[slot], sqZ[slot], ah, an, ar, avx, avz, view.Period, view.Wrap != 0, obs);
            // fb/unitexit (2026-12-28): a squad just trained files out of its barracks door one man at a time. The men stand in
            // single file behind the squad's point (which leads them out, UnitStore.Emerge) and loosen into the squad's usual
            // places once the last man is a few steps clear of the doorway; a man still behind the doorway (inside) is not
            // drawn, so they appear through the door one after another.
            float fileW = 0f, fileGap = level == 2 ? FileGap : FileGap * 1.25f;
            if (exitFile)
            {
                float along = (HexMath.DxWrap(exitDoorX, x, view.Period, view.Wrap != 0)) * exitDirX + (z - exitDoorZ) * exitDirZ;
                float tail = (figures - 1) * fileGap;
                fileW = 1f - math.smoothstep(tail + .06f, tail + .4f, along);
            }
            for (int f = 0; f < figures; f++)
            {
                if (level == 2 && alive < full && Fallen(f, id, full, alive)) continue;   // a casualty: his place stays empty
                // centred on the squad's position and sized to stand inside its fixed team ring (SquadRingReach): a loose
                // file on the move, a ragged firing line when fighting, a knot at ease; every man wanders about his place
                float2 o = SquadSlot(f, figures, id, spread[slot], settle, time, math.max(SquadRingReach, squadReach)) * (level == 2 ? 1f : 1.25f);
                if (fileW > 0f) o = math.lerp(o, new float2(0f, -f * fileGap), fileW);   // fb/unitexit: single file out of the door
                float j = (id * 7 + f * 13) % 17 / 17f - 0.5f;   // per-man facing spread (below)
                if (mortar && setup > 0f) o = math.lerp(o, CrewSpot(f), setup);
                // the men behind the centre turn where the squad turned (its heading when it was where they are)
                float slotYaw = TrailFacing(trailRing, trailTime, slot, facing, time, math.max(0f, -o.y) / math.max(.04f, squadSpeed) * (1f - spread[slot]));
                math.sincos(slotYaw, out float ssn, out float scs);
                float ox = o.x * scs + o.y * ssn, oz = -o.x * ssn + o.y * scs;
                float fx = x + ox, fz = z + oz;
                int seed = id * 31 + f * 7;
                float order = Trait(seed, 12);   // who reacts first
                float bowl = 0f;
                if (trench)
                {
                    // spread along the dug line (around bends and junctions too) and never past its end
                    float along = (f - (figures - 1) * .5f) * Mathf.Min(.071f, 2f * (SquadRingReach - .03f) / Mathf.Max(1, figures - 1));
                    float wx = trenchX + trenchDirX * along, wz = trenchZ + trenchDirZ * along;
                    int wt = HexMath.TileAt(wx, wz, view.W, view.H, view.Wrap != 0);
                    if (view.TrenchNearest(wt, wx, wz, out float sx, out float sz, out _, out _, out _, out _) < .3f) { wx = sx; wz = sz; }
                    fx = Mathf.Lerp(fx, wx, trenchBlend);
                    fz = Mathf.Lerp(fz, wz, trenchBlend);
                    // trailer pass 3 (user: "a soldier in a dug trench, firing over the parapet"): a man manning the line stands
                    // up on the fire step at the front wall (TrenchRenderer StepOuter/StepHeight), his head and rifle over the
                    // parapet instead of below it (visual only: the server position is the trench tile either way)
                    float onStep = trenchBlend * Mathf.SmoothStep(0f, 1f, trenchIn[slot]);
                    math.sincos(trenchFacing, out float stepS, out float stepC);
                    fx += stepS * FireStepOut * onStep; fz += stepC * FireStepOut * onStep;
                }
                int coverIndex = slot * MaxFigures + Mathf.Min(f, MaxFigures - 1);
                if (chooseCover)
                {
                    // the lowest spot a few metres around him, preferring ground away from the shooter
                    float bestScore = view.GroundHeight(fx, fz) - .003f, bestX = 0f, bestZ = 0f;
                    float turn = Trait(seed, 15) * 1.5708f;
                    for (int c = 0; c < 4; c++)
                    {
                        float a = turn + c * 1.5708f;
                        float cdx = Mathf.Sin(a) * .085f, cdz = Mathf.Cos(a) * .085f;   // motion pass 3: a longer dash (the reach opens in contact)
                        float score = view.GroundHeight(fx + cdx, fz + cdz) + (cdx * threat.x + cdz * threat.y) * .03f;
                        if (score < bestScore) { bestScore = score; bestX = cdx; bestZ = cdz; }
                    }
                    coverDx[coverIndex] = bestX; coverDz[coverIndex] = bestZ;
                }
                float myCover = cover > 0f ? math.saturate(cover * 1.45f - order * .45f) : 0f;
                float dashYaw = facing;
                if (myCover > 0f)
                {
                    float gx, gz;
                    if (armor >= 0)
                    {
                        // tucked in behind the hull, spread along it, on the side away from the shooter
                        float lateral = (f - (figures - 1) * .5f) * .04f + j * .015f;
                        float back = .17f + Trait(seed, 13) * .05f;
                        gx = tankX - threat.x * back + across.x * lateral;
                        gz = tankZ - threat.y * back + across.y * lateral;
                    }
                    else { gx = fx + coverDx[coverIndex]; gz = fz + coverDz[coverIndex]; }
                    if ((gx - fx) * (gx - fx) + (gz - fz) * (gz - fz) > 1e-6f) dashYaw = Mathf.Atan2(gx - fx, gz - fz);
                    float blend = Mathf.SmoothStep(0f, 1f, myCover);
                    fx = Mathf.Lerp(fx, gx, blend); fz = Mathf.Lerp(fz, gz, blend);
                }
                float2 hole = default;
                float holeW = 0f;
                if (dugW > 0f && trenchBlend < .5f && fileW <= 0f && !(mortar && setup > .05f))
                {
                    // fb/infantryanim: to his own hole, the men going one after another (the marks are stamped at the same spots)
                    hole = DugHole(dugCx, dugCz, digYaw[slot], f, figures, id);
                    holeW = math.smoothstep(0f, 1f, math.saturate(dugW * 1.5f - order * .5f));
                    fx = math.lerp(fx, hole.x, holeW); fz = math.lerp(fz, hole.y, holeW);
                }
                if (fileW <= 0f && level == 2 && (footprints.Count > 0 || wallPieces.Count > 0 || view.ServerRocks != 0))   // fb/unitexit: not while filing out of a building
                    for (int attempt = 0; attempt < 6 && FigureBlocked(world: view, x: fx, z: fz); attempt++)
                    {
                        // Slide toward the squad's own (server-legal) position first; then fan sideways.
                        if (attempt < 4) { fx = math.lerp(fx, x, .45f); fz = math.lerp(fz, z, .45f); }
                        else { float side = (f % 2 == 0 ? 1 : -1) * .05f; fx += Mathf.Cos(facing) * side; fz -= Mathf.Sin(facing) * side; }
                    }
                // every man stands inside the squad's fixed team ring (cover dashes, trench places and the slide out of
                // walls included): pulled straight in toward the centre if he would stand beyond it
                {
                    float rx = fx - x, rz = fz - z, r2 = rx * rx + rz * rz, reach = fileW > 0f ? math.max(squadReach, math.lerp(squadReach, (figures - 1) * fileGap + .05f, fileW)) : squadReach;
                    if (holeW > 0f) reach = math.lerp(reach, math.max(reach, DugReach), holeW);   // fb/infantryanim: dug in, out to his hole
                    if (r2 > reach * reach) { float k = reach / math.sqrt(r2); fx = x + rx * k; fz = z + rz * k; }
                    // and steps round a vehicle or another squad standing in his way (UnitRenderer.Formation.cs)
                    if (nObs > 0 && trenchBlend < .5f && fileW <= 0f) { float ax = fx - x, az = fz - z; AvoidObstacles(ref ax, ref az, obs, nObs, seed); fx = x + ax; fz = z + az; }
                }
                // each man moves to that place on a spring of his own, on his own gait (UnitRenderer.Infantry.cs)
                var gait = FollowFigure(slot, f, seed, known, x, z, ref fx, ref fz, fileW > 0f ? math.max(squadReach, (figures - 1) * fileGap + .05f) : holeW > 0f ? math.lerp(squadReach, math.max(squadReach, DugReach), holeW) : squadReach, rigCycle, dt, time, out float rigStride, out float rigPhase);
                // fb/unitexit: still behind the doorway (inside the building): not drawn yet
                if (fileW > 0f && HexMath.DxWrap(exitDoorX, fx, view.Period, view.Wrap != 0) * exitDirX + (fz - exitDoorZ) * exitDirZ < -.004f) continue;
                float fy = level == 2 || trench ? view.GroundHeight(fx, fz) : ground;
                float sunk = holeW > 0f ? dugDepth * holeW * math.saturate(1.4f - math.distance(new float2(fx, fz), hole) / .012f) : 0f;   // fb/infantryanim: down in it
                // manning a trench: stood on its floor between the parapet and the parados, facing the enemy side. Each
                // man drops in on his own beat with a little hop. 2026-11-18: the trench floor is the shared ground itself
                // (TrenchRenderer stands the works on the terrain instead of cutting it), so no rim lift is added; bowl
                // stays 0 and the line's banks hide the men to the chest.
                float drop = trench ? math.saturate(trenchIn[slot] * 1.5f - order * .5f) : 0f;
                float stand = trench ? Mathf.SmoothStep(0f, 1f, drop) * trenchBlend : 0f;
                bool hopping = trenchShift && drop > .02f && drop < .98f;
                float hopLift = hopping ? Mathf.Sin(drop * Mathf.PI) * .012f : 0f;
                var foot = new float3(fx, trench ? fy + bowl * (1f - stand) + (.004f + FireStepLift) * stand + hopLift : Mathf.Max(fy, ground - 0.05f) - sunk, fz);
                float figureFacing = stand > .5f ? trenchFacing + j * .25f : facing + j * .20f + settle * (Trait(seed, 44) - .5f) * 1.8f;   // at ease each man faces his own way
                if (holeW > .5f && stand < .5f) figureFacing = digYaw[slot] + j * .3f;   // fb/infantryanim: facing out of his hole
                int pose = PoseAuto;
                float poseTime = 0f;
                if (!moving)
                {
                    if (hopping) { pose = PoseHop; poseTime = climbingIn ? drop : 1f - drop; }
                    else if (mortar && setup > .05f)
                    {
                        // loader and ammunition bearer work the tube, the gunner lays it (then kneels at the
                        // sight), the rest kneel out to the front and flanks
                        bool atTube = f == 0 || f == 2 || f == 1 && deploy < .98f;
                        pose = atTube ? PoseDeploy : PoseKneel;
                        if (atTube && (x - fx) * (x - fx) + (z - fz) * (z - fz) > 1e-6f) figureFacing = Mathf.Atan2(x - fx, z - fz);
                    }
                    else if (coverShift && myCover > .02f && myCover < .98f)
                    {
                        // a crouching dash to his spot (or back up to the line)
                        pose = PoseDash; poseTime = time * 1.45f + order;
                        figureFacing = takingCover ? dashYaw : dashYaw + Mathf.PI;
                    }
                    else if (myCover >= .98f) { pose = PoseKneel; figureFacing = threatYaw + j * .15f; }
                    else if (fighting && stand < .5f && Trait(seed, 14) < .35f) pose = PoseKneel;
                    else if (assisting && kind == Kind.Infantry) pose = PoseWork;   // an engineer building or repairing
                    else if (holeW > .9f && digLevel[slot] > 0 && time - digAt[slot] < 4.5f + order * 2.5f) pose = PoseWork;   // fb/infantryanim: digging in
                }
                // the server's posture and suppression (unit flags bits 17-21, docs/art/ANIMATION.md §5) win over the
                // client's own derivation, except a trench hop and a mortar crew at its tube; each man reacts on his own beat
                // (UnitRenderer.Posture.cs, shared with the Burst SquadJob: prone by drawn speed, per-man blast reactions)
                float hitAge = time - hitAt[slot];
                bool blasted = false;
                if (pose != PoseHop && pose != PoseDeploy && (posture != 0 || suppression >= 3))
                {
                    int before = pose;
                    float flinch = -1f;
                    if (LegacyPosture) pose = before = LegacyPostureReaction(pose, posture, suppression, moving, time, time - postureAt[slot], order, ref poseTime);
                    else pose = PostureReaction(pose, posture, suppression, moving, squadSpeed, time - postureAt[slot], order, seed, ref poseTime, out flinch);
                    if (pose == PoseDash && before != PoseDash) poseTime = time * 1.45f + order;   // the dash's clock when he is not moving himself
                    if (flinch >= 0f && flinch < hitAge) { hitAge = flinch; blasted = true; }
                }
                // fb/infantryanim: his own flinch, if this hit reaches him (UnitRenderer.InfantryAnim.cs FlinchStep)
                float hitW = -1f;
                if (level == 2 && !PerfFlags.OffInfantryAnim)
                {
                    int fi = slot * MaxFigures + f;
                    hitAge = FlinchStep(ref figHitSeen[fi], ref figFlinchAt[fi], ref figFlinchW[fi], time, hitAge, hitAmt[slot], blasted, seed, Trait(seed, 24), out hitW);
                }
                // fb/firelook: a flame trooper turns to face what he is burning (his jet leaves along his facing: Horde.cs Flamer)
                if (flaming && FlameMan(f, flameMen, full) && lastShot.TryGetValue(id, out var flShot) && flShot.point.HasValue)
                {
                    float tdx = HexMath.DxWrap(fx, flShot.point.Value.x, view.Period, view.Wrap != 0), tdz = flShot.point.Value.y - fz;
                    if (tdx * tdx + tdz * tdz > 1e-6f) figureFacing = Mathf.Atan2(tdx, tdz);
                }
                // turned at an eased, limited rate; along his own path when free to (UnitRenderer.Infantry.cs)
                figureFacing = SteerFigure(slot, f, seed, figureFacing, pose == PoseAuto && !fighting && stand < .5f && !(mortar && setup > .05f) && holeW < .5f,
                    pose == PoseKneel || pose == PoseDeploy, dt, time, ref gait);
                if (level == 2)
                {
                    // bodycam: the man carrying the camera is its eye; he is recorded and left undrawn (UnitRenderer.BodyCam.cs)
                    if (PovFigureHere(id, f))
                    {
                        figureFacing += PovBodyTurn;   // bodycam2: the mouse look turned his body past what his head turns
                        RecordFigurePov(slot, foot, figureFacing, facing, scale, gait, pose, shotAge);
                        // bodycam2: his arms and weapon at his own animation frame, the camera on his head (UnitRenderer.CloseSoldier.cs)
                        var povTorso = ManTorso(torsoOf[slot], equipment, f, flaming, full);
                        if (PovArmsFor(povTorso))
                        {
                            povArmsDraw = true;
                            AddFigure(povTorso, foot, figureFacing, scale, body, rigStride, Mathf.Max(spread[slot], stand * .6f),
                                rigPhase, shotAge, equipment, view, assisting, reloadCycle, seed, pose, poseTime, gait, slot * MaxFigures + f, hitAge, hitW);
                            povArmsDraw = false;
                        }
                    }
                    else if (PovTooClose(foot, scale)) { }   // a squad-mate right at the body cam's lens is left out (he filled the frame)
                    else
                    {
                    if (stand < .5f) FigureContactShadow(foot, scale);   // not for a man down in a trench (UnitRenderer.ContactShadows.cs)
                    AddFigure(ManTorso(torsoOf[slot], equipment, f, flaming, full), foot, figureFacing, scale, body, rigStride, Mathf.Max(spread[slot], stand * .6f),
                        rigPhase, shotAge, equipment, view, assisting, reloadCycle, seed, pose, poseTime, gait, slot * MaxFigures + f, hitAge, hitW);
                    }
                    if (FlameMan(f, flameMen, full) && wandSet.N < 3)
                    {
                        var wp = new float4(foot, figureFacing);
                        if (wandSet.N == 0) wandSet.A = wp; else if (wandSet.N == 1) wandSet.B = wp; else wandSet.C = wp;
                        wandSet.N++;
                    }
                    if (mortar && f == 0 && setup < .15f)
                    {
                        // packed: the tube rides on the loader's back
                        var carry = quaternion.RotateY(MapSpace.Yaw(figureFacing));
                        var slung = MapSpace.W(foot) + math.rotate(carry, new float3(.045f, .6f, -.14f) * scale);
                        batches[(int)Model.Plate].Add(InstanceData.TRS(slung, math.mul(carry, quaternion.RotateX(-.32f)), new float3(.075f, .76f, .075f) * scale, new float4(.18f, .19f, .17f, 0)));
                    }
                }
                else
                    // too small for helmets and shoulders to read: the simple figure carries the team colour itself
                {
                    AddSimpleFigure(model, foot, figureFacing + j * 0.1f, scale, SimpleFigureColor(body, figureTeam), gait);
                    SimpleKit(foot, figureFacing + j * 0.1f, scale, equipment, ManTorso(torsoOf[slot], equipment, f));   // UnitRenderer.UpgradeKit.cs
                    // fb/firelook: further out the simple figures' jets leave the flame men too (not the squad's centre)
                    if (f < flameMen && wandSet.N < 3)
                    {
                        var wp = new float4(foot, figureFacing + j * 0.1f);
                        if (wandSet.N == 0) wandSet.A = wp; else if (wandSet.N == 1) wandSet.B = wp; else wandSet.C = wp;
                        wandSet.N++;
                    }
                }
            }
            if (flameMen > 0 && wandSet.N > 0) { wandSet.At = time; wands[id] = wandSet; }
            if (level == 2) EndSquadPov(id);
            }   // fixed (trail)
            if (mortar && level == 2 && setup > .15f)
            {
                // the tube is laid on the ground, then raised on its baseplate and bipod; each round kicks it down
                float raise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, .9f, deploy));
                float kick = deploy > .98f && shotAge >= 0f && shotAge < .4f ? Mathf.Exp(-shotAge * 12f) * (1f - Mathf.Exp(-shotAge * 90f)) * .006f : 0f;
                var tube = quaternion.EulerZXY((1f - raise) * 1.3f, MapSpace.Yaw(facing), (1f - raise) * .25f);
                float baseY = view.GroundHeight(x, z);
                details[(int)Detail.Mortar].Add(InstanceData.TRS(MapSpace.W(new float3(x, baseY - kick, z)), tube, new float3(.09f * Mathf.Lerp(.9f, 1f, raise)), body));
            }
        }

        /// <summary>
        /// The dug trench line near a squad (TerrainView.TrenchNearest: along its actual links, never past its last
        /// node): the nearest point, the direction along the line, the node's facing (enemy side) and how fully the
        /// squad stands in it. Only a finished cut counts (depth at full progress).
        /// </summary>
        const float FireStepOut = .023f, FireStepLift = .016f;   // trailer pass 3: onto the fire step (TrenchRenderer: step .019-.030 out, .017 high)

        static unsafe bool TryTrenchFrame(TerrainView view, float x, float z, out float tx, out float tz, out float dirX, out float dirZ, out float facing, out float blend)
        {
            blend = 0;
            int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
            float distance = view.TrenchNearest(tile, x, z, out tx, out tz, out dirX, out dirZ, out facing, out float depth);
            if (distance >= .27f || depth < .05f) { tx = x; tz = z; return false; }
            blend = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.06f, .27f, distance));
            return blend > 0;
        }

        /// <summary>fb/citywalls: the standing city wall pieces (their arcs, BuildingRecord.IsWall), rebuilt with the footprints.</summary>
        readonly List<SE.Core.Protocol.BuildingRecord> wallPieces = new List<SE.Core.Protocol.BuildingRecord>();

        unsafe bool FigureBlocked(TerrainView world, float x, float z)
        {
            int tile = HexMath.TileAt(x, z, world.W, world.H, world.Wrap != 0);
            if (tile < 0) return true;
            // fb/citywalls: a wall arc (its band .08 either side of the ring line) and the server's large rocks
            foreach (var w in wallPieces)
            {
                float wx = HexMath.DxWrap(w.WallCx, x, world.Period, world.Wrap != 0), wz = z - w.WallCz;
                float r = Mathf.Sqrt(wx * wx + wz * wz);
                if (Mathf.Abs(r - w.WallRadius) > .1f) continue;
                if (Mathf.Abs(Mathf.DeltaAngle(w.WallAngle * Mathf.Rad2Deg, Mathf.Atan2(wx, wz) * Mathf.Rad2Deg)) <= w.WallHalf * Mathf.Rad2Deg) return true;
            }
            for (int d = -1; d < 6; d++)
            {
                int n = d < 0 ? tile : world.Nb[tile * 6 + d];
                if (n >= 0 && world.ServerRocks != 0 && world.Rocks != null)
                    for (int s = 0; s < TerrainView.RockSlots; s++)
                    {
                        float* rk = world.Rocks + (n * TerrainView.RockSlots + s) * 4;
                        if (rk[2] <= 0) continue;
                        float rx = HexMath.DxWrap(rk[0], x, world.Period, world.Wrap != 0), rz = z - rk[1], rr = rk[2] * .85f + .018f;
                        if (rx * rx + rz * rz < rr * rr) return true;
                    }
                if (!footprints.TryGetValue(n, out var list)) continue;
                foreach (var b in list)
                {
                    // Recorded walls when this type has been drawn; the old circle until then.
                    if (Cities.CityRenderer.Footprints.ContainsKey(b.Type))
                    {
                        if (Cities.CityRenderer.InsideFootprint(b, x, z, .018f, world.Period, world.Wrap != 0)) return true;
                        continue;
                    }
                    float dx = HexMath.DxWrap(x, b.X, world.Period, world.Wrap != 0), dz = b.Z - z;
                    float radius = b.Type == "motor_works" ? .58f : b.Type == "town" ? .53f * Cities.CityRenderer.HqScale : .46f;
                    if (dx * dx + dz * dz < radius * radius) return true;
                }
            }
            return false;
        }

        /// <summary>The rigged soldier for a torso role, if it was built and baked.</summary>
        SoldierRig RigFor(Detail torso, out int role)
        {
            role = torso == Detail.Flamer ? 7 : torso == Detail.FlameRifle ? 8 : (int)torso - (int)Detail.Rifle;
            if (role == 8 && rigs[8] == null) role = 0;   // no FlameRifleman model: the rifleman (the pack is drawn as kit then)
            return role >= 0 && role < rigs.Length ? rigs[role] : null;
        }

        /// <summary>
        /// One animated soldier: run or walk locked to the distance-driven gait phase (no foot sliding as
        /// speed changes), the firing clip on a fresh shot, aiming while engaged, otherwise idle breathing
        /// and scanning. Per-figure offsets keep a squad from moving in lockstep.
        /// </summary>
        /// <summary>The rigged gait phase advances one turn per this many rig units of ground (x the figure scale).</summary>
        const float RigCycleUnit = .8f;
        const float WalkRunSwitch = .6f;   // rigStride above which a moving man runs (0.8.1: was .72)

        // fb/squadjob: written as the double sine math.sin(float) already runs on Mono, so Burst code (RigJob) hashes the same
        static float Trait(int seed, int k) => TraitD(seed, k);

        /// <summary>
        /// One soldier, as an individual. Stable per-man traits (seeded by squad and position): height
        /// (1.66-1.86 m), build, stride length and cadence, how often he shifts his weight, scans the horizon or
        /// brings his rifle up when nothing is happening, and how quickly he reacts to a volley (so a squad's
        /// shots ripple instead of firing as one). Kit from the barracks upgrades is worn on the body.
        /// </summary>
        /// <summary>A stance's clip this frame: its shot after his reaction delay, its reload after a magazine's worth of shots, else the hold.</summary>
        static SoldierRig.Clip Stance(SoldierRig.Clip hold, SoldierRig.Clip fire, SoldierRig.Clip reload, bool firing, bool reloading, float shotAge,
            float reaction, float reloadAt, SoldierRig rig)
        {
            if (firing) return fire;
            if (reloading && shotAge - reloadAt < rig.Duration(reload)) return reload;
            return hold;
        }

        void AddRigged(int role, float3 foot, float facing, float scale, float4 color, float stride, float aim, float phase, float shotAge, int seed = 0, int equipment = 0,
            int pose = PoseAuto, float poseTime = 0f, int fig = -1, bool reloadCycle = false, float hitAge = -1f, in TerrainView groundView = default, float hitW = -1f)
        {
            var rig = rigs[role];
            equipment |= DebugKit;
            float height = .95f + Trait(seed, 1) * .11f, build = .96f + Trait(seed, 2) * .09f;
            // per-man look (art 2026-12-13): the shader reads his seed from the height-to-build ratio of the instance scale,
            // snapped to 1/2000 so it survives rotation exactly (InstancedLit SE_ManSeed: skin tone, kit and variant parts)
            height = build * ((math.floor(height / build * 2000f) + .5f) / 2000f);
            float reaction = Trait(seed, 4) * .22f;
            // gaits are locked to the ground (2026-12-13, run skating): phase advances one turn per RigCycleUnit x scale of
            // ground; each clip plays one loop per its own baked travel, scaled by his build (the instance x/z scale), so the
            // planted foot stays put at any speed and in every gait (taller, broader men take longer strides, fewer of them)
            float cycle = phase / (2 * Mathf.PI);
            float Locked(SoldierRig.Clip c) { float t = SoldierRig.Travel(rig.Resolve(c)); return t > 0f ? cycle * RigCycleUnit / (t * build) : cycle; }
            float clock = Time.time, now = clock + Trait(seed, 5) * 40f;
            float frame, layer = -1f;   // layer: an upper-body clip frame over the main one (fire on the move, flinch)
            int key;                    // which clip is showing (a change starts a crossfade)
            float look = 0;
            // kit offsets follow the torso down when he kneels or leans over the tube; prone men carry none
            float kitDrop = 0f, kitForward = 0f, kitLean = 0f;
            bool kit = true;
            // the stance he is in, and a transition clip when it changes (docs/art/ANIMATION.md §3, §5)
            int stance = pose == PoseKneel || pose == PoseDeploy || pose == PoseWork || pose == PoseCower ? 1
                : pose == PoseProne || pose == PoseCrawl || pose == PoseDive ? 2 : 0;
            int trans = -1;
            // fb/infantryanim: kneel <-> prone without standing up, each man at his own pace (UnitRenderer.InfantryAnim.cs)
            bool animOn = !PerfFlags.OffInfantryAnim;
            float transRate = animOn ? TransitionRate(seed) : 1f, transAge = 0f;
            if (fig >= 0)
            {
                if (figStance[fig] < 0) figStance[fig] = stance;
                else if (figStance[fig] != stance)
                {
                    figTrans[fig] = TransitionClip(figStance[fig], stance, pose, animOn && rig.Has(SoldierRig.Clip.KneelToProne) && rig.Has(SoldierRig.Clip.ProneToKneel));
                    figTransAt[fig] = clock; figStance[fig] = stance;
                }
                trans = figTrans[fig];
                transAge = (clock - figTransAt[fig]) * transRate;
                if (trans >= 0 && transAge >= rig.Duration((SoldierRig.Clip)trans)) trans = figTrans[fig] = -1;
            }
            // bodycam2 (2026-12-23, user: "infantry must bring their weapons up to fire"): the rifle comes up to the shoulder
            // when he engages (about a third of a second), stays up while he fights and comes down to low ready ~2.5 s after
            // his last shot; a shot is shown only once the rifle is up (UnitRenderer.CloseSoldier.cs WeaponRaise)
            bool engaged = aim > .25f || shotAge < 2.5f;
            float raise = WeaponRaise(fig, engaged);
            if (povArmsDraw) PovRaise = raise;
            bool firing = aim > .25f && raise >= .97f && shotAge >= reaction && shotAge < reaction + rig.Duration(SoldierRig.Clip.Fire);
            if (povArmsDraw) PovFiring = firing;   // trailer lane 2026-12-24: the body cam fires its own muzzle flash with the clip (BodyCam.cs)
            float lowReady = -1f;   // standing, raising or lowering: the low-ready frame blended under the aim by 1 - raise
            float reloadAt = reaction + .35f;
            bool reloading = reloadCycle && shotAge >= reloadAt;   // the clip itself ends the window
            if (trans >= 0)
            {
                frame = rig.Frame((SoldierRig.Clip)trans, transAge);
                key = 100 + trans;
                kit = stance != 2 && trans != (int)SoldierRig.Clip.FromProne && trans != (int)SoldierRig.Clip.ProneToKneel;
            }
            else switch (pose)
            {
                case PoseDash:
                    // on the move his strides are locked to the ground he covers (UnitRenderer.Posture.cs DashLock); a dash
                    // on the spot (cover shuffle with no motion yet) runs on its own clock
                    frame = rig.Cycle(SoldierRig.Clip.Dash, stride > .08f && !LegacyPosture ? Locked(SoldierRig.Clip.Dash) : poseTime); key = (int)SoldierRig.Clip.Dash;
                    break;
                case PoseRetreat:
                    frame = rig.Cycle(SoldierRig.Clip.Retreat, Locked(SoldierRig.Clip.Retreat)); key = (int)SoldierRig.Clip.Retreat;   // two strides per clip
                    break;
                case PoseHop:
                    frame = rig.Frame(SoldierRig.Clip.Hop, poseTime * rig.Duration(SoldierRig.Clip.Hop)); key = (int)SoldierRig.Clip.Hop;
                    break;
                case PoseKneel:
                {
                    var c = Stance(SoldierRig.Clip.Kneel, SoldierRig.Clip.KneelFire, SoldierRig.Clip.KneelReload, firing, reloading, shotAge, reaction, reloadAt, rig);
                    frame = c == SoldierRig.Clip.Kneel ? rig.Frame(c, now * (.8f + Trait(seed, 6) * .4f)) : rig.Frame(c, shotAge - (c == SoldierRig.Clip.KneelFire ? reaction : reloadAt));
                    key = (int)c;
                    if (rig.Has(SoldierRig.Clip.Kneel)) { kitDrop = .19f; kitLean = .1f; }
                    if (rig.Has(SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.035f; }   // fb/infantryanim: the new kneel sits lower and back
                    look = Mathf.Sin(now * .3f) * .04f;
                    break;
                }
                case PoseProne:
                case PoseDive:
                {
                    if (pose == PoseDive && poseTime < rig.Duration(SoldierRig.Clip.Dive)) { frame = rig.Frame(SoldierRig.Clip.Dive, poseTime); key = (int)SoldierRig.Clip.Dive; kit = false; break; }
                    var c = Stance(SoldierRig.Clip.Prone, SoldierRig.Clip.ProneFire, SoldierRig.Clip.ProneReload, firing, reloading, shotAge, reaction, reloadAt, rig);
                    frame = c == SoldierRig.Clip.Prone ? rig.Frame(c, now * (.8f + Trait(seed, 6) * .4f)) : rig.Frame(c, shotAge - (c == SoldierRig.Clip.ProneFire ? reaction : reloadAt));
                    key = (int)c; kit = !rig.Has(SoldierRig.Clip.Prone);
                    break;
                }
                case PoseCrawl:
                    frame = rig.Cycle(SoldierRig.Clip.Crawl, LegacyPosture ? cycle * 1.6f : Locked(SoldierRig.Clip.Crawl)); key = (int)SoldierRig.Clip.Crawl; kit = !rig.Has(SoldierRig.Clip.Crawl);
                    break;
                case PoseCower:
                    frame = rig.Frame(SoldierRig.Clip.Cower, now * (.9f + Trait(seed, 6) * .2f)); key = (int)SoldierRig.Clip.Cower;
                    if (rig.Has(SoldierRig.Clip.Cower)) { kitDrop = .24f; kitForward = .05f; kitLean = .65f; }
                    break;
                case PoseWork:
                    frame = rig.Frame(SoldierRig.Clip.Work, now * (.9f + Trait(seed, 6) * .25f)); key = (int)SoldierRig.Clip.Work;
                    if (rig.Has(SoldierRig.Clip.Work)) { kitDrop = .19f; kitForward = .04f; kitLean = .45f; }
                    if (rig.Has(SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.01f; }
                    break;
                case PoseDeploy:
                    frame = rig.Frame(SoldierRig.Clip.Deploy, now * (.9f + Trait(seed, 6) * .2f)); key = (int)SoldierRig.Clip.Deploy;
                    if (rig.Has(SoldierRig.Clip.Deploy)) { kitDrop = .21f; kitForward = .04f; kitLean = .5f; }
                    if (rig.Has(SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.01f; }
                    break;
                default:
                    if (stride > .08f)
                    {
                        // advancing while engaged: weapon up (walk_aim), each shot layered over the upper body
                        // 0.8.1 polish: the walk switches to the run at stride .6 (was .72, ~2 m/s): the baked walk covers only
                        // ~1.1 m a cycle, so near the old switch the locked walk cadence reached ~1.9 Hz and looked hurried
                        bool advance = aim > .25f && stride <= WalkRunSwitch && rig.Has(SoldierRig.Clip.WalkAim);
                        var gaitClip = stride > WalkRunSwitch ? SoldierRig.Clip.Run : advance ? SoldierRig.Clip.WalkAim : SoldierRig.Clip.Walk;
                        frame = rig.Cycle(gaitClip, Locked(gaitClip)); key = (int)gaitClip;
                        if (advance && firing) layer = rig.Frame(SoldierRig.Clip.Fire, shotAge - reaction);
                    }
                    else if (aim > .25f || raise > .03f)
                    {
                        var c = Stance(SoldierRig.Clip.Aim, SoldierRig.Clip.Fire, SoldierRig.Clip.Reload, firing, reloading, shotAge, reaction, reloadAt, rig);
                        if (raise < .97f) { c = SoldierRig.Clip.Aim; lowReady = rig.Frame(SoldierRig.Clip.Idle, now * (.85f + Trait(seed, 8) * .3f)); }
                        frame = c == SoldierRig.Clip.Aim ? rig.Frame(c, now * (.8f + Trait(seed, 6) * .4f)) : rig.Frame(c, shotAge - (c == SoldierRig.Clip.Fire ? reaction : reloadAt));
                        key = (int)c;
                        if (c == SoldierRig.Clip.Aim) look = Mathf.Sin(now * .35f) * .05f;
                    }
                    else
                    {
                        // at ease: calm idle, now and then looking around or checking his weapon (each man on his own
                        // schedule, re-picked every 9-15 s); the head and shoulders only drift a little
                        float span = 9f + 6f * Trait(seed, 16);
                        float pick = Trait(seed * 7 + (int)(now / span), 17);
                        var c = pick < .6f ? SoldierRig.Clip.Idle : pick < .8f ? SoldierRig.Clip.IdleLook : SoldierRig.Clip.IdleCheck;
                        // trailer pass 3: men at ease at a site their side has just taken cheer (each on his own phase and pace)
                        if (squadCheer && rig.Has(SoldierRig.Clip.Cheer) && Trait(seed, 21) < .85f)
                        {
                            frame = rig.Frame(SoldierRig.Clip.Cheer, now * (.9f + Trait(seed, 22) * .25f) + Trait(seed, 23) * 3f);
                            key = (int)SoldierRig.Clip.Cheer; look = 0f;
                            break;
                        }
                        frame = rig.Frame(c, now * (.85f + Trait(seed, 8) * .3f));
                        key = (int)rig.Resolve(c);
                        look = Mathf.Sin(now * (.05f + Trait(seed, 9) * .04f)) * .07f;
                    }
                    break;
            }
            // hit but alive: a flinch over the upper body (most men; never over a transition or a dive)
            float layerW = 1f;
            if (hitW < 0f)   // -perf-off infantryanim: the old one (one standing-aim clip, most of the squad at once)
            {
                if (layer < 0f && trans < 0 && pose != PoseDive && hitAge >= 0f && hitAge < rig.Duration(SoldierRig.Clip.Flinch) && Trait(seed, 18) < .65f
                    && rig.Has(SoldierRig.Clip.Flinch))
                    layer = rig.Frame(SoldierRig.Clip.Flinch, hitAge);
            }
            else if (layer < 0f && trans < 0 && hitAge >= 0f && hitW > .01f && key != (int)SoldierRig.Clip.Cheer && fig >= 0)
            {
                // fb/infantryanim: his own flinch, on the stance he is in, weighted by the hit (UnitRenderer.InfantryAnim.cs)
                int fc = FlinchClip(pose, stride > .08f, key, raise >= .5f, seed, figFlinchAt[fig], out float fscale);
                if (fc >= 0 && rig.Has((SoldierRig.Clip)fc)) { layer = rig.Frame((SoldierRig.Clip)fc, hitAge); layerW = hitW * fscale; }
            }
            // crossfade from the frame shown when the clip changed (0.2 s), else the upper-body layer
            float frameB = 0f, weight = 0f;
            bool upper = false;
            if (fig >= 0)
            {
                if (figClip[fig] != key)
                {
                    if (figClip[fig] >= 0) { figFrom[fig] = figLast[fig]; figFadeAt[fig] = clock; figFadeLen[fig] = animOn ? FadeLength(figClip[fig], key, seed) : .2f; } else figFadeAt[fig] = -10f;
                    figClip[fig] = key;
                }
                figLast[fig] = frame;
                float fade = 1f - (clock - figFadeAt[fig]) / figFadeLen[fig];   // fb/infantryanim: longer between moving and standing
                if (fade > 0f) { frameB = figFrom[fig]; weight = fade * fade * (3f - 2f * fade); }
            }
            if (weight <= .004f && layer >= 0f) { frameB = layer; weight = layerW; upper = true; }
            if (weight <= .004f && lowReady >= 0f) { float w = 1f - raise; frameB = lowReady; weight = w * w * (3f - 2f * w); upper = true; }
            facing += look;
            var rot = quaternion.RotateY(MapSpace.Yaw(facing));
            // lying down (prone, crawl, dive, and through to_prone / from_prone): along the ground's slope, never into it
            // (UnitRenderer.Posture.cs LieOnGround; 2026-12-13, user: men sticking out of hillsides and clipping under them)
            float lie = stance == 2 && trans < 0 ? 1f : 0f, transT = 0f;
            if (trans >= 0 && fig >= 0)
            {
                transT = math.saturate(transAge / math.max(.01f, rig.Duration((SoldierRig.Clip)trans)));
                lie = TransitionLie(trans, stance, transT);
            }
            if (lie > 0f && groundView.IsValid && !LegacyPosture) { rot = LieOnGround(groundView, foot, facing, scale * height, lie, false, out float lieY); foot.y = lieY; }
            else if (animOn && groundView.IsValid && !LegacyPosture && (stance == 1 && trans < 0 || trans == (int)SoldierRig.Clip.ToKneel || trans == (int)SoldierRig.Clip.FromKneel))
            {
                // fb/infantryanim: kneeling along the slope, the front foot and rear knee on it (UnitRenderer.InfantryAnim.cs KneelOnGround)
                float kneelW = trans < 0 ? 1f : trans == (int)SoldierRig.Clip.ToKneel ? transT : 1f - transT;
                rot = KneelOnGround(groundView, foot, facing, scale * height, kneelW, out float kneelY); foot.y = kneelY;
            }
            var at = MapSpace.W(foot);
            var figure = InstanceData.TRS(at, rot, new float3(scale * build, scale * height, scale * build), SoldierRig.Blend(color.xyz, frame, frameB, weight, upper));
            // bodycam2: close to a body cam's lens the close figure, the camera's own man his first-person cut (UnitRenderer.CloseSoldier.cs)
            if (!PlaceRigged(role, figure, at, rot, new float3(scale * build, scale * height, scale * build), frame, frameB, weight, upper)) return;
            if (!kit) return;   // lying down: the worn kit plates follow a standing torso, so they are left off
            if ((equipment & (KitArmour | KitCamo)) != 0) RiggedKit(role, at, rot, scale * height, build, kitDrop, kitForward, kitLean, equipment, seed);   // UnitRenderer.UpgradeKit.cs
            if ((equipment & (32 | 64 | 128 | 256 | KitDig)) == 0) return;
            // barracks kit, worn on the torso (offsets in model units, ~1.02 tall)
            float s = scale * height;
            var kitTint = new float4(.20f, .22f, .17f, 0);
            var torsoRot = kitLean != 0f ? math.mul(rot, quaternion.RotateX(kitLean)) : rot;
            float3 P(float x, float y, float z) => at + math.rotate(rot, new float3(x * build, y - kitDrop, z * build + kitForward) * s);
            // 2026-12-13 (art, the remodelled soldier already wears a plate carrier, pouches and a pack): the kit sits ON them.
            if ((equipment & 128) != 0)   // body armour: a heavier front plate over the carrier's top and deltoid guards
            {
                batches[(int)Model.Plate].Add(InstanceData.TRS(P(0, .705f, .118f), torsoRot, new float3(.17f, .085f, .028f) * s, kitTint));
                for (int g = -1; g <= 1; g += 2)
                    batches[(int)Model.Plate].Add(InstanceData.TRS(P(g * .158f, .735f, -.005f), math.mul(torsoRot, quaternion.RotateZ(-g * .38f)), new float3(.07f, .026f, .105f) * s, kitTint));
            }
            if ((equipment & 32) != 0)    // grenades clipped to the belt front
                for (int g = -1; g <= 1; g += 2)
                    batches[(int)Model.Plate].Add(InstanceData.TRS(P(g * .07f, .515f, .118f), torsoRot, new float3(.036f, .046f, .036f) * s, new float4(.26f, .30f, .20f, 0)));
            if ((equipment & KitDig) != 0 && Trait(seed, 11) < .7f)   // R49 Entrenching Tools: a folding spade strapped to the pack
            {
                var spade = math.mul(torsoRot, quaternion.RotateZ(-.35f));
                batches[(int)Model.Plate].Add(InstanceData.TRS(P(-.05f, .64f, -.226f), spade, new float3(.026f, .3f, .026f) * s, new float4(.34f, .27f, .17f, 0)));
                batches[(int)Model.Plate].Add(InstanceData.TRS(P(-.1f, .5f, -.228f), spade, new float3(.085f, .1f, .018f) * s, new float4(.28f, .30f, .26f, 0)));
            }
            if ((equipment & 64) != 0 && (role == 0 || role == 2 || role == 3) && Trait(seed, 10) < .5f)   // a disposable rocket strapped across the back of the pack
                batches[(int)Model.Plate].Add(InstanceData.TRS(P(.03f, .69f, -.222f), math.mul(torsoRot, quaternion.RotateZ(.55f)), new float3(.048f, .56f, .048f) * s, new float4(.30f, .33f, .24f, 0)));
            // the marksman's long scope is not drawn on the rig: the modelled carbine already carries an optic, and a box on
            // the torso cannot follow the weapon through the clips (it floated above the muzzle)
        }

        unsafe void AddFigure(Detail torso, float3 foot, float facing, float scale, float4 color, float stride, float aim, float phase, float shotAge, int equipment, TerrainView groundView = default, bool assisting = false, bool reloadCycle = false, int seed = 0,
            int pose = PoseAuto, float poseTime = 0f, in FigureGait gait = default, int fig = -1, float hitAge = -1f, float hitW = -1f)
        {
            if (RigFor(torso, out int rigRole) != null) { AddRigged(rigRole, foot, facing, scale, color, stride, aim, phase, shotAge, seed, equipment, pose, poseTime, fig, reloadCycle, hitAge, groundView, hitW); return; }
            // the procedural figure: a full walk/run cycle on the soldier's own motion when AddSquad supplies it,
            // otherwise approximated from the pose (UnitRenderer.Infantry.cs)
            ProceduralFigure(torso, foot, facing, scale, color, stride, aim, phase, shotAge, equipment, groundView, assisting, reloadCycle, seed, pose, poseTime, gait);
        }

        void DetailPart(Detail part, float3 unity, quaternion rotation, float scale, float4 color)
            => details[(int)part].Add(InstanceData.TRS(unity, rotation, new float3(scale), color));

        static quaternion LimbRotation(quaternion facing, float3 direction)
        {
            float3 local = math.rotate(math.inverse(facing), direction);
            var q = Quaternion.FromToRotation(Vector3.down, new Vector3(local.x, local.y, local.z));
            return math.mul(facing, new quaternion(q.x, q.y, q.z, q.w));
        }

        /// <summary>Both tanks are drawn this much larger than true scale (2026-11-20 tank pass; the server hitbox is unchanged).</summary>
        // vehicles lane (2026-12-22): 1.25 -> 1.1 (user: vehicles "too cartoonish"; a 9.6 m tank dwarfed the IFV and the infantry);
        // still the biggest vehicle on the field. GameBootstrap.WeaponMuzzle and RingSizeOf follow it.
        const float TankVisualScale = 1.1f;
        /// <summary>vehicles lane (2026-12-22): tracked running gear, in step with tools/blender/build_tank_atlas.py wheel_layout: the
        /// RoadWheel mesh is built at RoadWheelR7 (seven wheels: tank, SP gun); six-wheel hulls (IFV, autonomous tank) draw it at
        /// RoadWheelR6; axles evenly from RoadWheelRear to RoadWheelFront (hull model y, x1.12 drawn), centres .022 + R up.</summary>
        const int TrackLinks = 40;
        const float RoadWheelR7 = .055f, RoadWheelR6 = .064f, RoadWheelRear = -.31f, RoadWheelFront = .30f;
        /// <summary>R38 (2026-12-18): the AA gun carrier is drawn 18% larger than true scale, so it reads as a heavy weapon beside the tanks (1.25).
        /// aamodel (2026-12-20): the 8x8 SPAAG remodel keeps it (7.7 m long, ~4.9 m to the top of the radar).</summary>
        const float AirDefenseScale = 1.18f;

        /// <summary>
        /// Colour of a tank's trim meshes: the team colour, lifted so it reads on the hull; the autonomous tank's trim
        /// is a brighter, emissive (alpha) light strip in the team colour, its sensor lenses cyan (tint-exempt).
        /// </summary>
        static float4 TankTrimColor(Kind kind, float4 team)
        {
            float3 c = math.saturate(team.xyz * 1.15f + .04f);
            // vehicles lane, second pass (2026-12-22): the autonomous tank's marker lights are faded team paint with a faint
            // glow (was team x .9 + .18 at emission .9: glowing toy strips and teal lenses)
            return kind == Kind.AutoTank ? new float4(TeamMarking(team).xyz, .04f) : new float4(c, 0f);
        }

        void AddVehicle(Kind kind, int slot, float3 p, float scale, float4 body, float4 team, float shotAge,
            SE.Core.World.TerrainView view, bool moving, int equipment, int posture = 0)
        {
            float facing = yaw[slot];
            math.sincos(facing, out float sn, out float cs);
            bool tracked = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun || kind == Kind.Ifv;
            var rot = HullAttitude(kind, slot, p, scale, shotAge, view, moving, posture, out float heave);   // UnitRenderer.Vehicles.cs
            p.y += heave;
            p += RecoilOffset(HasTurret(kind) ? turret[slot] : facing, BodyRecoil(kind, shotAge) * scale);   // run-back (UnitRenderer.Recoil.cs)
            if (posture == 6 && tracked) p.y -= .022f * scale;   // hull-down: settled low in its scrape
            var at = MapSpace.W(p);
            Detail model = kind switch
            {
                Kind.Tank => Detail.Tank, Kind.AutoTank => Detail.Autonomous, Kind.SpGun => Detail.Howitzer, Kind.Ifv => Detail.Ifv,
                Kind.Apc => Detail.Carrier, Kind.ArmoredCar => Detail.ArmoredCar, Kind.Buggy => gunnerDown[slot] ? Detail.ScoutDown : Detail.Scout, Kind.Truck => Detail.Truck,
                Kind.Launcher => Detail.RocketTruck, Kind.AirDefense => Detail.AirDefense, Kind.Technical => Detail.Technical, _ => Detail.FieldGun
            };
            if (kind == Kind.AutoTank) scale *= 1.12f;
            if (kind == Kind.AirDefense) scale *= AirDefenseScale;   // R38: the rebuilt AA gun carrier, sized against the tanks
            if (kind == Kind.Buggy || kind == Kind.FieldGun) scale *= .84f;
            if (IsPov(slot)) RecordVehiclePov(kind, slot, at, rot, scale, shotAge);   // bodycam (UnitRenderer.BodyCam.cs)
            var paint = new float4(body.xyz * 1.2f + .012f, 0);   // Paint already carries the team tint and the lift (no big additive grey: it washed red to salmon)
            // True proportions: the tracked hull models are drawn 64% as wide and 12% longer than built, so a
            // main battle tank is ~4 m wide, ~7.7 m long and ~2.4 m tall beside 1.75 m soldiers.
            float3 prop = tracked ? new float3(.64f, 1f, 1.12f) : new float3(1f);
            // stylized tanks (2026-11-20): a near-neutral hull with only a hint of the team under bold team-colour trim;
            // the autonomous tank in dark gunmetal with glowing trim
            bool tank = kind == Kind.Tank || kind == Kind.AutoTank;
            var trim = tank ? TankTrimColor(kind, team) : default;
            if (tank) paint = VehiclePaint(kind, body);   // shared with the merged LOD (UnitRenderer.MergedLods.cs)
            // atlas vehicles (art 2026-12-12): paint and camouflage come from the texture; the instance colour is the team
            // colour, which only reaches the atlas's marking texels; no trim overlays or glacis plates
            bool atlas = AtlasVehicle(kind);
            if (atlas) { paint = TeamMarking(team); tank = kind == Kind.AutoTank; }   // the autonomous tank keeps its emissive light strips
            if (kind == Kind.FieldGun && FieldGunSplit) FieldGunParts(slot, at, rot, scale, paint);   // fb/polishmove: carriage and laid tube (UnitRenderer.GunLay.cs)
            else details[(int)model].Add(InstanceData.TRS(at, rot, prop * scale, paint));
            VehicleKit(kind, slot, at, rot, scale, equipment, true);   // upgrade kit (UnitRenderer.UpgradeKit.cs)
            if (tank) details[(int)(kind == Kind.AutoTank ? Detail.AutoTrim : Detail.TankTrim)].Add(InstanceData.TRS(at, rot, prop * scale, trim));
            if (kind == Kind.FieldGun) return;
            if (kind == Kind.Launcher) AddLauncherRig(slot, at, rot, scale, paint, false);
            if (tracked)
            {
                // vehicles lane (2026-12-22): 40 shorter links a side (was 26 long plates: a toy track up close)
                // fb/midfps: the same links placed by a Burst job (UnitRenderer.Tracks.cs); the loop below is the legacy path
                if (TrackJobOn)
                {
                    float run = 1f / math.max(.01f, scale);
                    PushTrack(at, rot, prop * scale, scale, (treadTravel[slot] - treadTurn[slot]) * run, (treadTravel[slot] + treadTurn[slot]) * run);
                }
                else for (int side = -1; side <= 1; side += 2) for (int link = 0; link < TrackLinks; link++)
                {
                    float travel = (treadTravel[slot] + side * treadTurn[slot]) / math.max(.01f, scale);   // a pivot turns the tracks against each other (UnitRenderer.Vehicles.cs)
                    TrackPoint(link / (float)TrackLinks + travel / TrackLength(), out float ty, out float tz, out float tangentAngle);
                    var center = at + math.rotate(rot, new float3(side * .434f, ty, tz) * prop * scale);
                    var tangent = math.mul(rot, quaternion.RotateX(tangentAngle));
                    // second pass (2026-12-22): shorter links with a gap between them (the track no longer reads as one band),
                    // each with a raised grouser across its outer face; dusty dark steel, every other link a shade apart
                    float shade = (link & 1) == 0 ? 1f : .9f;
                    batches[(int)Model.Plate].Add(InstanceData.TRS(center, tangent, new float3(.143f * prop.x, .014f, .040f * prop.z) * scale, new float4(.20f * shade, .19f * shade, .17f * shade, 0)));
                    var outward = math.mul(tangent, new float3(0, -1f, 0));   // the link's outer face (the path runs counter-clockwise)
                    batches[(int)Model.Plate].Add(InstanceData.TRS(center + outward * (.010f * scale), tangent, new float3(.150f * prop.x, .007f, .012f * prop.z) * scale, new float4(.16f, .15f, .135f, 0)));
                }
                if ((equipment & 2) != 0) for (int side = -1; side <= 1; side += 2) for (int tile = 0; tile < 4; tile++)
                {
                    var center = at + math.rotate(rot, new float3(side * .367f, .25f, -.31f + tile * .20f) * prop * scale);
                    batches[(int)Model.Plate].Add(InstanceData.TRS(center, rot, new float3(.052f, .113f, .16f) * scale, new float4(body.xyz * .82f, 0)));
                }
            }
            bool airDefense = kind == Kind.AirDefense;   // aamodel: the 8x8 SPAAG (UnitRenderer.AirDefense.cs)
            // vehicles lane (2026-12-22): real running gear: seven road wheels on the tank and the SP gun (the MBT chassis), six on
            // the IFV and the autonomous tank, between the sprocket and the idler (RoadWheelR7 / R6; build_tank_atlas.wheel_layout)
            int axles = tracked ? (kind == Kind.Tank || kind == Kind.SpGun ? 7 : 6) : kind == Kind.Apc || airDefense ? 4 : kind == Kind.Truck || kind == Kind.Launcher ? 3 : 2;
            float axleWidth = tracked ? .432f : kind == Kind.Buggy ? .239f : kind == Kind.Apc ? .30f : kind == Kind.ArmoredCar ? CarTrack : kind == Kind.Launcher ? LauncherTrack : kind == Kind.Technical ? TechTrack : airDefense ? AdTrack : .277f;
            // the gun truck rides big off-road tyres (the shared wheel at 1.15x) under its fender arches; the technical small
            // pickup tyres (.62x)
            bool gunTruck = kind == Kind.ArmoredCar, pickup = kind == Kind.Technical;
            float wheelScale = gunTruck ? CarWheelScale : pickup ? TechWheelScale : 1f;
            float roadR = axles == 7 ? RoadWheelR7 : RoadWheelR6;   // tracked: the drawn road-wheel radius
            if (tracked) wheelScale = roadR / .084f;   // spin: the phase is rolled for the old .084 wheel (wheelPhase, .0247)
            for (int side = -1; side <= 1; side += 2)
                for (int a = 0; a < axles; a++)
                {
                    float z = gunTruck ? (a == 0 ? -CarAxle : CarAxle) : pickup ? (a == 0 ? TechAxleRear : TechAxleFront) : kind == Kind.Launcher ? LauncherAxles[a] : airDefense ? AdAxles[a] : tracked ? Mathf.Lerp(RoadWheelRear, RoadWheelFront, (float)a / (axles - 1)) : Mathf.Lerp(-.38f, .36f, (float)a / (axles - 1));
                    float sx = p.x + (side * axleWidth * prop.x * cs + z * prop.z * sn) * scale;
                    float sz = p.z + (-side * axleWidth * prop.x * sn + z * prop.z * cs) * scale;
                    float response = Mathf.Clamp((view.GroundHeight(sx, sz) - p.y) / scale + (tracked ? WheelBump(slot, sx, sz) : 0f), -.027f, .027f);   // fb/polishmove: each road wheel rides its own bumps
                    float y = (tracked ? .022f + roadR : gunTruck ? CarWheelY : pickup ? TechWheelY : airDefense ? AdWheelY : .104f) + response;
                    var pivot = at + math.rotate(rot, new float3(side * axleWidth, y, z) * prop * scale);
                    float steer = !tracked && a >= axles - 1 ? Mathf.Clamp(-turnRate[slot] * .34f, -.49f, .49f)
                        : airDefense && a == axles - 2 ? Mathf.Clamp(-turnRate[slot] * .2f, -.3f, .3f) : 0;   // 8x8: the second axle steers less
                    var wheel = math.mul(rot, math.mul(quaternion.RotateY(steer), quaternion.RotateX((wheelPhase[slot] + (tracked ? side * treadTurn[slot] / .0247f : 0f)) / wheelScale)));
                    DetailPart(tracked ? Detail.RoadWheel : Detail.Wheel, pivot, wheel, scale * (tracked ? roadR / RoadWheelR7 : wheelScale), new float4(.71f, .73f, .70f, 0));
                    // fb/polishmove (jank item 27: "road wheels don't turn"): they did, but a round dished wheel with a ring of
                    // tiny bolts reads as still. A dark hub bar across each outer face turns with the wheel, so the spin shows.
                    if (tracked)
                    {
                        float ws = scale * roadR / RoadWheelR7;
                        var face = pivot + math.rotate(wheel, new float3(side * .0262f * ws, 0, 0));
                        batches[(int)Model.Plate].Add(InstanceData.TRS(face, wheel, new float3(.0028f, RoadWheelR7 * 1.25f, RoadWheelR7 * .2f) * ws, new float4(.13f, .13f, .12f, 0)));
                    }
                }
            if (gunTruck)
            {
                // roof-ring weapon station (gunner's shield, pintle HMG and gunner) turning on the cab roof
                var swivel = math.mul(rot, quaternion.RotateY(facing - turret[slot]));
                var ring = at + math.rotate(rot, CarRing * scale);
                details[(int)(gunnerDown[slot] ? Detail.ArmoredCarMountDown : Detail.ArmoredCarMount)].Add(InstanceData.TRS(ring, swivel, new float3(scale), paint));
            }
            else if (pickup)
            {
                // technical (2026-12-19): the pintle HMG and its standing gunner turn on a post in the pickup bed
                var swivel = math.mul(rot, quaternion.RotateY(facing - turret[slot]));
                details[(int)(gunnerDown[slot] ? Detail.TechnicalMountDown : Detail.TechnicalMount)].Add(InstanceData.TRS(at + math.rotate(rot, TechMount * scale), swivel, new float3(scale), paint));
            }
            else if (airDefense) AirDefenseRig(slot, at, rot, scale, paint, shotAge, false);   // turret, guns, radar (UnitRenderer.AirDefense.cs)
            else if (kind == Kind.Ifv)
            {
                // IFV (2026-11-18): the autocannon turret (gun and missile box built in) turns on the hull's ring; the
                // turret rocks back a touch with each burst instead of a barrel recoil
                var swivel = math.mul(rot, quaternion.RotateY(facing - turret[slot]));
                float kick = shotAge >= 0f && shotAge < .3f ? Mathf.Exp(-shotAge * 14f) * .012f : 0f;
                var ring = at + math.rotate(swivel, new float3(0, 0, .02f - kick) * scale);
                details[(int)Detail.IfvTurret].Add(InstanceData.TRS(ring, swivel, new float3(.86f, 1f, 1f) * scale, paint));
            }
            else if (tracked)
            {
                var swivel = math.mul(rot, quaternion.RotateY(facing - turret[slot]));
                const float k = 1f;
                var ring = at;
                details[(int)(kind == Kind.AutoTank ? Detail.RemoteTurret : kind == Kind.SpGun ? Detail.HowitzerTurret : Detail.Turret)].Add(InstanceData.TRS(ring, swivel, new float3(.8f, 1f, 1f) * (scale * k), paint));
                if (tank) details[(int)(kind == Kind.AutoTank ? Detail.RemoteTrim : Detail.TurretTrim)].Add(InstanceData.TRS(ring, swivel, new float3(.8f, 1f, 1f) * (scale * k), trim));
                // barrel recoil: a sharp run-back, then a slower return to battery
                float recoil = BarrelRecoil(kind, shotAge);   // UnitRenderer.Recoil.cs (effects pass): longer stroke, artillery more
                GunBarrel(kind, slot, ring, swivel, scale * k, recoil, paint, true);   // drawn, and its muzzle recorded (UnitRenderer.GunLay.cs)
            }
            // team markings: a pair of bold squares on the glacis, readable from the RTS camera
            var wear = new float4(TeamWear(team.xyz), .12f);
            if (tank || atlas) return;   // the tanks carry their colours in their trim, atlas vehicles in their texture
            for (int side = -1; side <= 1; side += 2)
            {
                var marking = at + math.rotate(rot, gunTruck ? new float3(side * .17f, .296f, .33f) * scale   // on the gun truck's hood
                    : new float3(side * .17f, kind == Kind.Ifv ? .379f : tracked ? .287f : .246f, .36f) * scale);   // the IFV's front deck is at .375 (build_support.py)
                batches[(int)Model.Plate].Add(InstanceData.TRS(marking, rot, new float3(.1f, .008f, .09f) * scale, wear));
            }
        }

        unsafe void AddCrew(int id, float3 p, float facing, int n, float4 body, float time, SE.Core.World.TerrainView view, float x, float z)
        {
            math.sincos(facing, out float sn, out float cs);
            for (int f = 0; f < n; f++)
            {
                float ox = (f - 1) * 0.06f, oz = -0.09f;
                float fx = x + ox * cs + oz * sn, fz = z - ox * sn + oz * cs;
                // the loader works the breech; the layer and the third man kneel by the trail
                AddFigure(Detail.MortarCrew, new float3(fx, view.GroundHeight(fx, fz), fz), facing + (f - 1) * .5f,
                    .062f, body, 0, .7f, time * .8f + id + f, 10, 0, view, false, false, id * 31 + f * 7, f == 0 ? PoseDeploy : PoseKneel);
            }
        }

        // vehicles lane (2026-12-22): the track runs as on a real tank, not round a stadium: raised drive sprocket at the rear,
        // raised idler at the front, the lower run flat under the road wheels and ramping up to both, the upper run over the
        // return rollers. The path is the convex hull of the sprocket, idler and end road wheels (hull model space: z fore-aft,
        // y up; in step with tools/blender/build_tank_atlas.py TRACK_*), sampled once into an arc-length table.
        static readonly float4[] TrackCircles = { new float4(-.375f, .150f, .060f, 0), new float4(-.31f, .077f, .055f, 0), new float4(.30f, .077f, .055f, 0), new float4(.372f, .140f, .056f, 0) };
        static float2[] trackPath;
        static float[] trackS;
        static float trackLength;

        static void BuildTrackPath()
        {
            var pts = new System.Collections.Generic.List<float2>();
            foreach (var c in TrackCircles)
                for (int k = 0; k < 40; k++) { float a = k / 40f * math.PI * 2f; pts.Add(new float2(c.x + math.cos(a) * c.z, c.y + math.sin(a) * c.z)); }
            pts.Sort((p, q) => p.x != q.x ? p.x.CompareTo(q.x) : p.y.CompareTo(q.y));
            float Cross(float2 o, float2 a, float2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            var hull = new System.Collections.Generic.List<float2>();
            foreach (var p in pts) { while (hull.Count >= 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
            int lower = hull.Count + 1;
            for (int i = pts.Count - 2; i >= 0; i--) { var p = pts[i]; while (hull.Count >= lower && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
            hull.RemoveAt(hull.Count - 1);   // counter-clockwise in (fore-aft, up): forward along the bottom, up the front, back over the top
            // second pass (2026-12-22): the upper run sags between the sprocket, the three return rollers and the idler
            // (build_tank_atlas.py sag: ROLLER_Y, ROLLER_TOP, TRACK_SAG), sampled every .02
            var sup = new[] { new float2(TrackCircles[0].x, TrackCircles[0].y + TrackCircles[0].z), new float2(-.20f, .203f), new float2(-.02f, .203f),
                new float2(.17f, .203f), new float2(TrackCircles[3].x, TrackCircles[3].y + TrackCircles[3].z) };
            var fine = new System.Collections.Generic.List<float2>();
            for (int i = 0; i < hull.Count; i++)
            {
                float2 p0 = hull[i], p1 = hull[(i + 1) % hull.Count];
                int k = math.max(1, (int)math.ceil(math.distance(p0, p1) / .02f));
                for (int j = 0; j < k; j++)
                {
                    var q = math.lerp(p0, p1, j / (float)k);
                    if (q.y > .17f && q.x > sup[0].x && q.x < sup[4].x)
                        for (int m = 0; m < 4; m++)
                            if (q.x >= sup[m].x && q.x <= sup[m + 1].x)
                            {
                                float t = (q.x - sup[m].x) / (sup[m + 1].x - sup[m].x);
                                q.y = math.min(q.y, math.lerp(sup[m].y, sup[m + 1].y, t) - .007f * 4f * t * (1f - t));
                                break;
                            }
                    fine.Add(q);
                }
            }
            trackPath = fine.ToArray();
            trackS = new float[trackPath.Length + 1];
            for (int i = 0; i < trackPath.Length; i++) trackS[i + 1] = trackS[i] + math.distance(trackPath[i], trackPath[(i + 1) % trackPath.Length]);
            trackLength = trackS[trackPath.Length];
        }

        static float TrackLength() { if (trackPath == null) BuildTrackPath(); return trackLength; }

        static void TrackPoint(float phase, out float y, out float z, out float angle)
        {
            if (trackPath == null) BuildTrackPath();
            float s = math.frac(phase) * trackLength;
            int lo = 0, hi = trackPath.Length - 1;
            while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (trackS[mid] <= s) lo = mid; else hi = mid - 1; }
            float2 a = trackPath[lo], b = trackPath[(lo + 1) % trackPath.Length];
            float t = (s - trackS[lo]) / math.max(1e-6f, trackS[lo + 1] - trackS[lo]);
            z = math.lerp(a.x, b.x, t); y = math.lerp(a.y, b.y, t);
            angle = -math.atan2(b.y - a.y, b.x - a.x);
        }

        /// <summary>
        /// Flight model (presentation only). The server moves aircraft hex by hex along strafing passes
        /// and patrol rings; here each aircraft chases that position with a limited turn rate. Jets
        /// never slow below cruise, so they overshoot, bank and swing round for the next pass;
        /// helicopters slow down but keep circling their station; nothing hovers in a clump.
        /// </summary>
        void Fly(int s, int id, Kind kind, UnitStore store, HexGrid grid, float time, float dt)
        {
            float cruise, top, turn, lead;
            switch (kind)
            {
                case Kind.Fighter: cruise = 1.5f; top = 2.6f; turn = 1.5f; lead = 0.6f; break;
                case Kind.Jet: cruise = 2.2f; top = 3.6f; turn = 2.0f; lead = 0.7f; break;
                case Kind.Bomber: cruise = 0.9f; top = 1.4f; turn = 0.65f; lead = 0.8f; break;
                case Kind.Heli: cruise = 0.22f; top = 1.2f; turn = 2.2f; lead = 0.35f; break;
                case Kind.Swarm: cruise = 0.5f; top = 1.9f; turn = 3.2f; lead = 0.3f; break;
                default: cruise = 0.35f; top = 1.6f; turn = 2.8f; lead = 0.3f; break;
            }
            float sx = px[s], sz = pz[s];
            store.Heading(s, out float hx, out float hz);
            bool moving = hx != 0 || hz != 0;
            // however fast the server now moves this aircraft, chase it at least that fast (no lagging or snapping)
            if (airLive[s] && dt > 0f)
            {
                float mdx = grid.DxWrap(srvX[s], sx), mdz = sz - srvZ[s];
                float measured = Mathf.Sqrt(mdx * mdx + mdz * mdz) / dt;
                if (measured < 30f) srvSpeed[s] = Mathf.Lerp(srvSpeed[s], measured, 1f - Mathf.Exp(-dt * 2f));
            }
            srvX[s] = sx; srvZ[s] = sz;
            float server = srvSpeed[s];
            top = Mathf.Max(top, server * 1.35f);
            if (kind == Kind.Fighter || kind == Kind.Bomber || kind == Kind.Jet) cruise = Mathf.Max(cruise, server * .85f);
            lead = Mathf.Max(lead, server * .35f);
            turn *= Mathf.Max(1f, Mathf.Sqrt(server / Mathf.Max(.1f, cruise)));
            if (!airLive[s] || Mathf.Abs(grid.DxWrap(airX[s], sx)) + Mathf.Abs(sz - airZ[s]) > Mathf.Max(8f, server * 3f))
            {
                airLive[s] = true;
                airX[s] = sx; airZ[s] = sz; airH[s] = yaw[s]; airBank[s] = 0;
            }
            // the point being chased: ahead along the server path, or a station ring when on station
            float tx, tz;
            if (moving) { float l = Mathf.Sqrt(hx * hx + hz * hz); tx = sx + hx / l * lead; tz = sz + hz / l * lead; }
            else
            {
                float phase = (id * 0.6180339f) % 1f * 6.283f;
                float r = kind == Kind.Heli ? 0.55f : kind == Kind.Fighter || kind == Kind.Jet ? 1.3f : kind == Kind.Bomber ? 1.8f : 0.45f;
                float a = phase + time * (kind == Kind.Heli ? 0.45f : 0.8f);
                tx = sx + Mathf.Cos(a) * r; tz = sz + Mathf.Sin(a) * r * 0.85f;
            }
            float dx = grid.DxWrap(airX[s], tx), dz = tz - airZ[s];
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float want = d > 1e-4f ? Mathf.Atan2(dx, dz) : airH[s];
            float before = airH[s];
            airH[s] = Approach(airH[s], want, turn * dt);
            float turnRate = Mathf.DeltaAngle(before * Mathf.Rad2Deg, airH[s] * Mathf.Rad2Deg) * Mathf.Deg2Rad / Mathf.Max(dt, 1e-4f);
            float speed = Mathf.Clamp(d * 1.6f, cruise, top);
            airX[s] += Mathf.Sin(airH[s]) * speed * dt;
            airZ[s] += Mathf.Cos(airH[s]) * speed * dt;
            float bankWant = Mathf.Clamp(turnRate * (kind == Kind.Heli ? 0.12f : 0.45f), -1.0f, 1.0f);
            airBank[s] = Mathf.Lerp(airBank[s], bankWant, 1f - Mathf.Exp(-dt * 4f));
            // aircraft are drawn (and shoot from) where they fly, not where the server hex is
            px[s] = airX[s]; pz[s] = airZ[s];
        }

        /// <summary>
        /// Aircraft with continuous server motion. Snapshot interpolation is piecewise linear, so a fast jet showed
        /// kinks at every snapshot and froze then jumped whenever playback reached the newest one. Instead the
        /// drawn aircraft dead-reckons along the server velocity and bleeds off its error toward the interpolated
        /// track; heading follows the smoothed velocity at a turn-rate limit, and the bank is the coordinated-turn
        /// angle for that speed and turn rate. Altitude is eased the same way.
        /// </summary>
        void FlySnapshot(int s, Kind kind, in SE.Core.Protocol.WorldMotion m, UnitStore store, HexGrid grid, bool fresh, float dt)
        {
            // the track to follow: a Hermite curve through the snapshots (server velocity as tangents), not the
            // piecewise-linear interpolation, so curving flight paths have no kinks at the snapshot boundaries
            store.SmoothPosition(s, out float tx, out float tz, out float vx, out float vz);
            EnsureFlight(px.Length);
            if (!fresh && airLive[s] && dt > 0f)
            {
                // the interpolated track's own velocity, for when the server sends none
                float mdx = grid.DxWrap(srvX[s], tx), mdz = tz - srvZ[s];
                float measured = Mathf.Sqrt(mdx * mdx + mdz * mdz) / dt;
                if (measured < 30f) srvSpeed[s] = Mathf.Lerp(srvSpeed[s], measured, 1f - Mathf.Exp(-dt * 3f));
                if (vx * vx + vz * vz < 1e-6f && measured > 1e-4f && measured < 30f)
                { float k = srvSpeed[s] / measured; vx = mdx / dt * k; vz = mdz / dt * k; }
            }
            srvX[s] = tx; srvZ[s] = tz;
            float v = Mathf.Sqrt(vx * vx + vz * vz);
            if (fresh || !airLive[s])
            {
                airLive[s] = true;
                airX[s] = tx; airZ[s] = tz; airH[s] = store.Facing(s); airBank[s] = 0; airAlt[s] = m.Altitude;
                ResetFlight(s, vx, vz, m.Altitude);
                FollowTerrain(s, airX[s], airZ[s], vx, vz, 0f, true);   // fb/cleanup: the terrain reference starts on the ground ahead
                px[s] = airX[s]; pz[s] = airZ[s];
                return;
            }
            if (dt <= 0f) { px[s] = airX[s]; pz[s] = airZ[s]; return; }
            // fb/unitexit: an aircraft coming out of its hangar follows the drawn roll-out (UnitStore emergence: out of the
            // door, then closing on the server's track), nose along it and kept low until it is clear, then climbs away;
            // dead-reckoning on the server velocity had it already flying off from the first frame
            if (store.EmergingCount > 0 && !PerfFlags.OffDoors && store.EmergeHeading(store.Records[s].Id, out float ehx, out float ehz))
            {
                airX[s] = tx; airZ[s] = tz; airH[s] = Mathf.Atan2(ehx, ehz); flTurn[s] = 0f; flTrackH[s] = airH[s]; flTrackW[s] = 0f;
                airBank[s] = Mathf.Lerp(airBank[s], 0f, 1f - Mathf.Exp(-dt * 6f));
                airAlt[s] = Mathf.Lerp(airAlt[s], Mathf.Min(store.SmoothAltitude(s), .06f), 1f - Mathf.Exp(-dt * 4f));
                speed[s] = Mathf.Lerp(speed[s], v, 1f - Mathf.Exp(-dt * 6f));
                px[s] = airX[s]; pz[s] = airZ[s];
                return;
            }
            // airflight (2026-12-29): fixed-wing aircraft fly the track nose first (UnitRenderer.Flight.cs WingTrack)
            bool wing = (kind == Kind.Fighter || kind == Kind.Jet || kind == Kind.Bomber) && !PerfFlags.OffJetFlight;
            float px1 = airX[s] + vx * dt, pz1 = airZ[s] + vz * dt;
            float ex = grid.DxWrap(px1, tx), ez = tz - pz1;
            if (wing) WingTrack(s, kind, tx, tz, vx, vz, v, store.Facing(s), grid, dt);
            else if (ex * ex + ez * ez > Mathf.Max(1.5f, v * 1.2f) * Mathf.Max(1.5f, v * 1.2f)) { airX[s] = tx; airZ[s] = tz; }   // teleported (respawn, long gap)
            else
            {
                float pull = 1f - Mathf.Exp(-dt * 4.5f);
                airX[s] = px1 + ex * pull; airZ[s] = pz1 + ez * pull;
            }
            float altBefore = airAlt[s];
            airAlt[s] = Mathf.Lerp(airAlt[s], store.SmoothAltitude(s), 1f - Mathf.Exp(-dt * 4f));
            // fb/cleanup: the slow terrain reference (UnitRenderer.Flight.cs FollowTerrain); its climb and sink pitch the nose too
            float terrainRate = FollowTerrain(s, airX[s], airZ[s], vx, vz, dt, false) * Mathf.Clamp01((airAlt[s] - .12f) / TerrainBlend);
            FlightAttitude(s, kind, vx, vz, (airAlt[s] - altBefore) / dt + terrainRate, dt);
            float limit, bankMax;
            switch (kind)
            {
                case Kind.Fighter: limit = 3.2f; bankMax = .96f; break;   // air-movement pass: the server's bank limits (PROTOCOL.md §6)
                case Kind.Jet: limit = 3.6f; bankMax = 1.2f; break;   // 2026-12-19: the fighter jet banks to 69° (server FLIGHT.jet_fighter)
                case Kind.Bomber: limit = 1.6f; bankMax = .8f; break;
                case Kind.Heli: limit = 3.5f; bankMax = .45f; break;   // motion pass 3: a gunship banks ~24° in a hard turn (it sat at 18° in every turn)
                default: limit = 4f; bankMax = .55f; break;
            }
            if (wing)
            {
                // airflight: the heading and turn rate are WingTrack's (the nose along the drawn path); the bank is the
                // coordinated-turn angle for that turn rate and speed (server AIR_G = 4), rolled in and out briskly
                float wr = flTurn[s];
                if (IsPov(s)) { povTurn = Mathf.Lerp(povTurn, wr, 1f - Mathf.Exp(-dt / 1.1f)); wr = povTurn; }
                float wingBank = Mathf.Clamp(Mathf.Atan(wr * Mathf.Max(.3f, v) * .25f), -bankMax, bankMax);
                airBank[s] = Mathf.Lerp(airBank[s], wingBank, 1f - Mathf.Exp(-dt * 8f));
                NoseAim(s, dt);   // airflight: the Warthog's nose on its gun's impacts (UnitRenderer.Flight.cs)
                speed[s] = Mathf.Lerp(speed[s], v, 1f - Mathf.Exp(-dt * 6f));
                px[s] = airX[s]; pz[s] = airZ[s];
                return;
            }
            // fb/heli: a helicopter's nose is the server's (it hovers and side-slips with its nose on the target it lines up)
            float want = kind == Kind.Heli || v <= .05f ? store.Facing(s) : Mathf.Atan2(vx, vz);
            // motion pass (docs/art/MOTION.md): the heading turns with an eased turn rate of its own (it used to jump
            // between none and the full limit, so the bank snapped in and out); roll-in and roll-out now take time, as
            // with a real aircraft, and the bank is the coordinated-turn angle for that rate and speed
            float err = Mathf.DeltaAngle(airH[s] * Mathf.Rad2Deg, want * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            float rateWant = Mathf.Clamp(err * (kind == Kind.Heli ? 3f : 2.4f), -limit, limit);
            flTurn[s] += (rateWant - flTurn[s]) * (1f - Mathf.Exp(-dt * (kind == Kind.Bomber ? 2.5f : 4f)));
            airH[s] += flTurn[s] * dt;
            float rate = flTurn[s];
            // bodycam2 (2026-12-23): the aircraft whose view is shown banks for its mean turn, not for every corner of its
            // circuit (a helicopter's idle circuit is eight legs: chasing each corner pinned its bank at the 26 deg limit, a
            // 30 deg horizon through its nose sight). The coordinated bank for the circuit's own curvature is ~10-14 deg.
            if (IsPov(s)) { povTurn = Mathf.Lerp(povTurn, rate, 1f - Mathf.Exp(-dt / 1.1f)); rate = povTurn; }
            // coordinated turn with the server flight model's gravity AIR_G = 4 (PROTOCOL.md §6): a 64°/s loiter turn at
            // 3.2 u/s is a ~42° bank, a hard 90°/s break 55° (with .8 every jet turn pinned at the limit)
            float bankWant = Mathf.Clamp(Mathf.Atan(rate * Mathf.Max(.3f, v) * .25f) + (kind == Kind.Heli ? flSide[s] : 0f), -bankMax, bankMax);   // fb/heli: + the roll into a side-slip
            airBank[s] = Mathf.Lerp(airBank[s], bankWant, 1f - Mathf.Exp(-dt * 6f));
            speed[s] = Mathf.Lerp(speed[s], v, 1f - Mathf.Exp(-dt * 6f));
            px[s] = airX[s]; pz[s] = airZ[s];
        }

        void AddAircraft(Kind kind, int slot, int id, float3 p, int level, bool close, float time, float4 body, float altitude)
        {
            float phase = (id * 0.6180339f) % 1f * 6.283f;
            float alt = kind == Kind.Heli ? 1.65f : kind == Kind.Fighter ? 2.8f : kind == Kind.Bomber ? 8.8f : kind == Kind.Jet ? 3.4f : kind == Kind.Quad ? 1.05f : 1.95f;   // the server cruise heights (fallback only; airhimars 2026-12-20, actionFlight; fb/cleanup: the bomber 8.8)
            if (altitude >= 0) alt = altitude; else alt = DrawAlt(alt);   // airhimars: the caller passes the drawn height; the fallback is compressed here
            float a = phase + time * 1.6f;
            float heading = airH[slot];
            float bank = -airBank[slot];
            // Hover is subtle, and ground servicing has neither banking nor bobbing.
            float flightBlend = math.saturate(alt / .24f);
            // pitch from the flight model (UnitRenderer.Flight.cs): helicopters dip the nose to accelerate and flare to
            // brake, jets pitch down into a gun or bombing run and up as they climb out
            float pitch = AirPitch(slot, kind) * flightBlend;
            var pos = p + new float3(0, alt + HoverBob(slot, kind, time, phase) * flightBlend, 0);
            if (kind == Kind.Drone && slot < strikeDrone.Length && strikeDrone[slot])
            {
                // R31 (2026-12-18): one-way drones weave in their swarm (a per-drone phase, boids-like flutter across the
                // track and a little in height), easing out as they dive onto the target
                float weave = .055f * flightBlend * math.saturate((alt - .15f) / .5f);
                pos += new float3(math.cos(heading), 0, -math.sin(heading)) * (math.sin(time * 2.7f + phase * 3f) * weave)
                    + new float3(0, math.sin(time * 3.4f + phase * 5f) * weave * .4f, 0);
            }
            var rot = quaternion.EulerZXY(pitch, MapSpace.Yaw(heading), -bank);   // map heading into Unity space; mirroring flips the roll
            // motion pass (docs/art/MOTION.md): aircraft were drawn ~1.3-1.4x true size beside the ground units (a fighter
            // spanned two tank lengths); trimmed toward true scale, the helicopter least (its rotor disc carries it)
            float s = (altitude >= 0 ? 1f : level == 2 ? 1f : 1.5f) * (kind == Kind.Fighter || kind == Kind.Jet ? .74f : kind == Kind.Bomber ? .8f : kind == Kind.Heli ? 1.55f : 1f);   // aircombat 2026-12-28 (user: "the helicopter model is way too skinny and small"): the rebuilt gunship ~13 m long beside a tank (was .88: shorter than a tank)
            // perspective compensation (art 2026-12-12): at the close zooms an aircraft at altitude is much nearer the eye
            // than the ground it flies over, so it looked several times its true size beside the tanks (a Warthog as long
            // as a four-storey building). Scale it by its eye distance over the ground point's, mostly, so it reads at its
            // true size relative to the ground units; a little of the depth cue is kept.
            if (airEyeOk && alt > .02f)
            {
                float dAir = math.distance(airEye, (float3)MapSpace.W(pos)), dGround = math.distance(airEye, (float3)MapSpace.W(p));
                s *= math.lerp(1f, math.clamp(dAir / math.max(dGround, 1e-3f), .4f, 1f), .85f);
            }
            if (IsPov(slot)) RecordAirPov(kind, slot, pos, rot, s, alt);   // bodycam (UnitRenderer.BodyCam.cs)
            NoteAirPose(slot, pos, rot, s);   // fb/heli: weapon rails launch from the airframe as drawn (UnitRenderer.Flight.cs TryAirRail)
            var heliColor = AtlasAir(kind) ? body : new float4(body.xyz * 1.35f + .07f, 0);   // atlas airframes: the team marking colour as is
            // beyond the detail distance: the merged LOD with the detailed model's transform (UnitRenderer.MergedLods.cs);
            // its helicopter LODs have no rotors, so the detailed main rotor turns over it
            var lodAir = close ? null : MergedAir(kind, slot);
            if (lodAir != null)
            {
                float ms = (kind == Kind.Heli ? .28f : kind == Kind.Fighter || kind == Kind.Jet ? .48f : kind == Kind.Bomber ? .64f : .12f) * s;
                var mat = MapSpace.W(pos);
                lodAir.Add(InstanceData.TRS(mat, rot, new float3(ms), kind == Kind.Heli ? heliColor : body));
                if (kind == Kind.Heli)
                    DetailPart(Detail.Rotor, mat + math.rotate(rot, new float3(0, .346f, .08f) * ms),
                        math.mul(rot, quaternion.RotateY(time * (19f + flightBlend * 32f) + phase)), ms * 1.05f, new float4(.75f, .77f, .72f, 0));
                AirKit(kind, slot, pos, rot, s, close, a);
                return;
            }
            switch (kind)
            {
                case Kind.Heli:
                    if (close)
                    {
                        float scale = .28f * s;
                        var center = MapSpace.W(pos);
                        DetailPart(Detail.Helicopter, center, rot, scale, heliColor);
                        // air lane 2026-12-23: the main rotor at a real attack helicopter's proportion (disc about .48 of the
                        // fuselage length; it was 1.55, a disc wider than the whole aircraft), the tail rotor to match
                        DetailPart(Detail.Rotor, center + math.rotate(rot, new float3(0, .346f, .08f) * scale),
                            math.mul(rot, quaternion.RotateY(time * (19f + flightBlend * 32f) + phase)), scale * 1.05f, new float4(.75f, .77f, .72f, 0));
                        var tail = center + math.rotate(rot, new float3(.06f, .295f, -.665f) * scale);
                        var tailSpin = math.mul(rot, math.mul(quaternion.RotateZ(math.PI * .5f), quaternion.RotateY(time * 74f + phase)));
                        DetailPart(Detail.Rotor, tail, tailSpin, scale * .20f, new float4(.51f, .54f, .50f, 0));
                    }
                    else
                    {
                        batches[(int)Model.Heli].Add(Q(pos, rot, new float3(0.28f * s), body));
                        batches[(int)Model.Rotor].Add(Q(pos + new float3(0, 0.085f * s, 0), quaternion.EulerZXY(0, time * 40f + phase, 0), new float3(0.62f * s, 0.28f * s, 0.62f * s), new float4(0.2f, 0.2f, 0.2f, 0)));
                    }
                    break;
                case Kind.Fighter:
                    (close ? details[(int)Detail.Fighter] : batches[(int)Model.Fighter]).Add(Q(pos, rot, new float3(0.48f * s), body));
                    break;
                case Kind.Jet:   // 2026-12-19: the fighter jet, at the Warthog's true-scale factor (model 1.30 long: 19.5 m against its 16.3 m)
                    (close ? details[(int)Detail.Jet] : batches[(int)Model.Fighter]).Add(Q(pos, rot, new float3(0.48f * s), body));
                    break;
                case Kind.Bomber:
                    (close ? details[(int)Detail.Bomber] : batches[(int)Model.Bomber]).Add(Q(pos, rot, new float3(0.64f * s), body));
                    break;
                case Kind.Quad:   // 2026-12-23: the repair drone (UnitRenderer.RepairDrone.cs)
                    AddQuad(pos, rot, s, time, phase, body);
                    break;
                case Kind.Swarm:
                    for (int k = 0; k < 6; k++)
                    {
                        float b = a * 1.3f + k * 1.047f;
                        var d = pos + new float3(Mathf.Cos(b) * 0.12f, Mathf.Sin(b * 2) * 0.03f, Mathf.Sin(b) * 0.12f);
                        batches[(int)Model.Drone].Add(Q(d, quaternion.EulerZXY(0, MapSpace.Yaw(b + 1.57f), 0), new float3(0.07f * s), body));
                    }
                    break;
                default:
                    (close ? details[(int)(strikeDrone[slot] ? Detail.StrikeDrone : Detail.ReconDrone)] : batches[(int)Model.Drone])
                        .Add(Q(pos, rot, new float3(0.12f * s), body));
                    break;
            }
            AirKit(kind, slot, pos, rot, s, close, a);   // upgrade kit (UnitRenderer.UpgradeKit.cs)
        }

        /// <summary>An instance from map position and map heading (converted once, here).</summary>
        static InstanceData T(float3 mapPos, float mapYaw, float3 s, float4 c) => InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), s, c);
        /// <summary>An instance from map position and a rotation already in Unity space.</summary>
        static InstanceData Q(float3 mapPos, quaternion unityRotation, float3 s, float4 c) => InstanceData.TRS(MapSpace.W(mapPos), unityRotation, s, c);

        /// <summary>bodycam2 (2026-12-23): set while a body cam is open: the strategy overlays (selection, team and stance
        /// rings, order pulses, role glyphs, badges, team pools, rank badges, icons) are not drawn in first person.</summary>
        public static bool HideOverlays;

        /// <summary>fb/squadjob (-stress-gpu-probe, diagnostics only): 1 skips the rigged soldiers and their team overlays, 2 draws them without shadows.</summary>
        public static int ProbeSkip;

        public void Draw()
        {
#if UNITY_EDITOR
            foreach (var rig in rigs) rig?.EditorReassert();   // fb/polishmove: a shader re-import during Play (SoldierRig.EditorReassert)
#endif
            for (int i = 0; i < batches.Length; i++)
                if (!HideOverlays || (i != (int)Model.Ring && i != (int)Model.RingThin && i != (int)Model.Disc)) batches[i].Draw();
            foreach (var b in details) b.Draw();
            if ((ProbeSkip & 1) == 0)
                foreach (var b in soldiers)
                {
                    if (b == null) continue;
                    var keep = b.Shadows;
                    if ((ProbeSkip & 2) != 0) b.Shadows = ShadowCastingMode.Off;   // fb/squadjob GPU probe: rigged men without shadows
                    b.Draw();
                    b.Shadows = keep;
                }
            DrawMerged();
            DrawReadability();
            DrawTreeLook();   // fb/treelook
        }

        /// <summary>Current drawn position of a unit (camera image), for selection and effects.</summary>
        public bool TryGetPosition(UnitStore store, int id, out Vector2 xz)
        {
            xz = default;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= px.Length || ids[s] != id) return false;
            xz = new Vector2(px[s], pz[s]);
            return true;
        }

        public void Dispose()
        {
            foreach (var b in batches) b.Dispose();
            foreach (var b in details) b.Dispose();
            foreach (var b in soldiers) b?.Dispose();
            DisposeMerged();
            DisposeReadability();
            DisposeTreeLook();   // fb/treelook
            DisposeEmit();   // B1 (UnitRenderer.Emit.cs)
            DisposeTracks();   // fb/midfps (UnitRenderer.Tracks.cs)
            DisposeRig();   // fb/squadjob (UnitRenderer.RigJob.cs)
            foreach (var r in rigs) r?.Dispose();
        }
    }
}
