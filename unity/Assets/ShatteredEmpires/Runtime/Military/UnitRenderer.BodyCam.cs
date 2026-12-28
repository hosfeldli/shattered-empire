using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Body cam (2026-12-23, user: "the cinematic cam that should have that body cam look and feel ... an eye should appear to
    /// see their view"). While a unit's point of view is shown (SE.Runtime.CameraControl.BodyCam), this records where its camera
    /// is mounted in the same frame the unit is drawn, so the view never lags its own hull by a frame:
    /// <list type="bullet">
    /// <item>infantry: one man of the squad (<see cref="PovFigure"/>), his foot point, facing, stance and gait. He is not drawn
    /// (the camera is his helmet), so neither his helmet nor his rifle cuts across the lens;</item>
    /// <item>ground vehicles: the hull's attitude (suspension pitch, roll and heave, the gun's run-back) and the turret or weapon
    /// mount it carries (the commander's hatch turns with the turret);</item>
    /// <item>aircraft: the airframe's position and attitude (pitch, bank, hover bob), for a nose or chin camera.</item>
    /// </list>
    /// While <see cref="PovTrueHeights"/> is set aircraft fly at their true heights (no zoom compression, which follows the RTS
    /// camera's pitch and would bob them with every step of a walking camera) and are not scaled for the strategic camera's
    /// perspective. Presentation only; nothing is recorded while no point of view is shown.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>The camera mount recorded for <see cref="PovUnit"/> this frame.</summary>
        public struct PovMount
        {
            /// <summary>The frame it was recorded on (<see cref="PovFrame"/> when current).</summary>
            public int Frame;
            /// <summary>0 on foot, 1 ground vehicle, 2 aircraft.</summary>
            public int Category;
            /// <summary>The renderer's kind name (Infantry, Tank, Heli ...).</summary>
            public string KindName;
            /// <summary>Unity space: the mount point and its rotation (forward = where the mount faces).</summary>
            public Vector3 Point;
            public Quaternion Rotation;
            /// <summary>Unity space: the hull or airframe's own rotation (a turret mount turns on it).</summary>
            public Quaternion Body;
            /// <summary>Map yaw the mount faces (radians, atan2(dx, dz)) and the hull or figure's.</summary>
            public float Facing, HullFacing;
            public float Scale;
            /// <summary>Drawn speed (map units / s) and turn rate (rad / s).</summary>
            public float Speed, TurnRate;
            /// <summary>On foot: gait phase (radians), walking 0..1, running 0..1, kneeling 0..1, the pose (UnitRenderer pose ids).</summary>
            public float Gait, Loco, Run, Kneel;
            public int Pose;
            /// <summary>Seconds since the unit last fired (large: not recently).</summary>
            public float ShotAge;
            /// <summary>Aircraft: drawn height above the ground; a tank's gun elevation (rad).</summary>
            public float Altitude, GunElevation;
        }

        /// <summary>The unit whose point of view is shown, or -1.</summary>
        public int PovUnit = -1;
        /// <summary>The man of the squad carrying the camera (-1: the first man drawn).</summary>
        public int PovFigure = -1;
        /// <summary>Set when the man with the camera fell and another took it this frame (a short glitch on the feed).</summary>
        public bool PovFigureChanged;
        /// <summary>bodycam2: the mouse look's turn of the camera man's body (map radians, added to his drawn facing; BodyCam.cs).</summary>
        public float PovBodyTurn;
        public PovMount Pov;
        /// <summary>The renderer's frame counter (compare with <see cref="PovMount.Frame"/>).</summary>
        public int PovFrame => frameNo;
        /// <summary>Aircraft at their true heights, unscaled for perspective (see the class notes).</summary>
        public static bool PovTrueHeights;

        /// <summary>Fired for every shot the combat stream presents: shooter, target (0 when unknown).</summary>
        public System.Action<int, int> ShotNoted;

        // the man drawn first this frame (a fallback when the camera's man is not drawn)
        int povFirstFigure = -1;
        bool povFigureSeen;

        bool IsPov(int slot) => PovUnit > 0 && slot < ids.Length && ids[slot] == PovUnit;

        /// <summary>AddSquad: this figure carries the camera (record him and leave him undrawn).</summary>
        bool PovFigureHere(int id, int f)
        {
            if (PovUnit <= 0 || id != PovUnit) return false;
            if (povFirstFigure < 0) povFirstFigure = f;
            if (PovFigure < 0) PovFigure = f;
            return f == PovFigure;
        }

        void RecordFigurePov(int slot, float3 foot, float facing, float squadFacing, float scale, in FigureGait gait, int pose, float shotAge)
        {
            povFigureSeen = true;
            Pov = new PovMount
            {
                Frame = frameNo, Category = 0, KindName = kindOf[slot].ToString(),
                Point = MapSpace.W(foot), Rotation = quaternion.RotateY(MapSpace.Yaw(facing)), Body = quaternion.RotateY(MapSpace.Yaw(squadFacing)),
                Facing = facing, HullFacing = squadFacing, Scale = scale,
                Speed = slot < sqVx.Length ? math.sqrt(sqVx[slot] * sqVx[slot] + sqVz[slot] * sqVz[slot]) : speed[slot], TurnRate = turnRate[slot],
                Gait = gait.Valid ? gait.Phase : gaitPhase[slot], Loco = gait.Valid ? gait.Loco : math.saturate(speed[slot] * 20f), Run = gait.Valid ? gait.Run : 0f,
                Kneel = gait.Valid ? gait.Kneel : 0f, Pose = pose, ShotAge = shotAge,
            };
        }

        /// <summary>AddSquad: a man within about 1.5 m of the infantry body cam (last frame's eye), left undrawn so a squad-mate
        /// does not block the view. The body cam's standing eye is .066 world units (about 1.65 m, BodyCam.cs), so 1.5 m is about .06.</summary>
        bool PovTooClose(float3 foot, float scale)
        {
            if (PovUnit <= 0 || Pov.Category != 0 || frameNo - Pov.Frame > 2) return false;
            var w = MapSpace.W(foot);
            float dx = w.x - Pov.Point.x, dz = w.z - Pov.Point.z, r = .062f;
            return dx * dx + dz * dz < r * r;
        }

        /// <summary>AddSquad, after its men: the camera's man was not drawn (he fell), so the next man drawn takes it.</summary>
        void EndSquadPov(int id)
        {
            if (PovUnit <= 0 || id != PovUnit) return;
            if (!povFigureSeen && povFirstFigure >= 0 && povFirstFigure != PovFigure) { PovFigure = povFirstFigure; PovFigureChanged = true; }
            povFirstFigure = -1; povFigureSeen = false;
        }

        /// <summary>AddVehicle: the hull (at, rot: Unity space, heave and recoil included) and the mount on it.</summary>
        void RecordVehiclePov(Kind kind, int slot, float3 at, quaternion rot, float scale, float shotAge)
        {
            float facing = yaw[slot];
            bool turreted = HasTurret(kind) && kind != Kind.Launcher;
            var swivel = turreted ? math.mul(rot, quaternion.RotateY(facing - turret[slot])) : rot;
            // where the camera rides, in model units: the commander's hatch on a turret, the gunner at a pintle mount, the
            // driver's hatch or the cab otherwise (tools/blender/build_military.py proportions; true-proportion tracked hulls)
            float3 local; bool onTurret = turreted, onGun = kind == Kind.Tank || kind == Kind.AutoTank;
            switch (kind)
            {
                // bodycam2 (2026-12-23): on a tank the camera is bolted to the gun's sleeve ahead of the mantlet, on its right
                // (a gun camera), so it traverses with the turret and elevates with the gun (pivoting on the trunnion), with the
                // barrel running out in frame beside it
                case Kind.Tank: local = new float3(.085f, .47f, .34f); break;
                case Kind.AutoTank: local = new float3(.075f, .41f, .3f); break;
                case Kind.SpGun: local = new float3(.09f, .64f, .05f); break;
                case Kind.Ifv: local = new float3(.06f, .52f, .04f); break;
                case Kind.ArmoredCar: local = (float3)CarRing + new float3(0f, .2f, -.03f); break;
                case Kind.Technical: local = (float3)TechMount + new float3(.02f, .34f, -.13f); break;   // bodycam2: the gunner's eye over the gun (was in its top cover)
                case Kind.AirDefense: local = new float3(.08f, .5f, .1f); break;
                case Kind.Buggy: local = new float3(0f, .568f, -.205f); onTurret = false; break;   // bodycam2: the gunner's helmet camera over the pintle gun (build_support.py SC_EYE)
                case Kind.FieldGun: local = new float3(.05f, .2f, -.32f); onTurret = false; break;
                case Kind.Apc: local = new float3(-.1f, .43f, .26f); onTurret = false; break;
                default: local = new float3(-.09f, .4f, .34f); onTurret = false; break;   // truck cabs, the launcher's cab
            }
            var mount = onTurret ? swivel : rot;
            float3 point = at + math.rotate(mount, local * scale);
            if (onGun)
            {
                // the trunnion (the barrel's pivot, AddVehicle: y .42, .17 forward): the camera swings about it with the gun
                float3 trunnion = new float3(0f, kind == Kind.AutoTank ? .362f : .42f, .17f);
                mount = math.mul(swivel, quaternion.RotateX(-gunElev[slot]));
                point = at + math.rotate(swivel, trunnion * scale) + math.rotate(mount, (local - trunnion) * scale);
            }
            Pov = new PovMount
            {
                Frame = frameNo, Category = 1, KindName = kind.ToString(),
                Point = (Vector3)point, Rotation = mount, Body = rot, GunElevation = onGun ? gunElev[slot] : 0f,
                Facing = onTurret ? turret[slot] : facing, HullFacing = facing, Scale = scale,
                Speed = speed[slot], TurnRate = turnRate[slot], ShotAge = shotAge,
            };
        }

        /// <summary>AddAircraft: the airframe (pos: map, rot: Unity) and a nose or chin camera.</summary>
        void RecordAirPov(Kind kind, int slot, float3 pos, quaternion rot, float s, float alt)
        {
            float3 local; float size;
            switch (kind)
            {
                case Kind.Heli: size = .28f * s; local = new float3(0f, .10f, .61f); break;   // aircombat: the rebuilt nose turret (.59 forward, .096 up)          // the gunner's nose sight (aircraft2 model: sensor at .575 forward, .12 up)
                case Kind.Fighter: size = .48f * s; local = new float3(0f, .04f, .64f); break;       // the Warthog's nose (aircraft2 model: nose at .57)
                case Kind.Jet: size = .48f * s; local = new float3(0f, .03f, .78f); break;
                case Kind.Bomber: size = .64f * s; local = new float3(0f, -.02f, .66f); break;
                default: size = .12f * s; local = new float3(0f, -.16f, .25f); break;                // a drone's gimbal ball
            }
            var at = MapSpace.W(pos);
            Pov = new PovMount
            {
                Frame = frameNo, Category = 2, KindName = kind.ToString(),
                Point = (Vector3)(at + math.rotate(rot, local * size)), Rotation = rot, Body = rot,
                Facing = airH[slot], HullFacing = airH[slot], Scale = size,
                Speed = speed[slot], TurnRate = slot < flTurn.Length ? flTurn[slot] : 0f, Altitude = alt,
                ShotAge = lastShot.TryGetValue(ids[slot], out var shot) ? frameTime - shot.time : 100f,
            };
        }

        float frameTime;
        // bodycam2: the shown aircraft's turn rate, averaged over its circuit (Fly)
        float povTurn;
    }
}
