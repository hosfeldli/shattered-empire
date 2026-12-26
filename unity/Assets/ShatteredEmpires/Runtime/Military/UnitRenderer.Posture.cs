using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Military
{
    /// <summary>
    /// The server's posture and suppression (unit flags bits 17-21, docs/art/ANIMATION.md §5) mapped to each man's pose.
    /// Shared by AddSquad (UnitRenderer.cs, rigged men) and the Burst SquadJob (UnitRenderer.Emit.cs, simple figures):
    /// plain static arithmetic only, so both paths pick the same pose for the same man.
    ///
    /// 2026-12-13 (prone fix, docs/art/MOTION.md "Prone and blast reactions"):
    ///  - Posture and drawn speed always agree. A prone squad drawn faster than a crawl (CrawlMaxSpeed) is never shown
    ///    lying down: its men are up and running (the stance change plays from_prone, then the dash). Slower, they crawl,
    ///    the crawl locked to the distance they cover (AddRigged, CrawlLock).
    ///  - A blast dive (posture 5) is a per-man reaction, staggered by his reaction trait: about four men in ten hit the
    ///    dirt, the rest duck to a knee (or a crouching run on the move), tuck their heads, or flinch and carry on.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Map units per second above which a prone squad is drawn up and running instead of crawling.</summary>
        public const float CrawlMaxSpeed = .28f;

        // Clip cycles per gait cycle (AddRigged's `cycle`: one per .056 map units covered, the rig's walk lock), from the
        // ground each baked cycle covers (tools/blender/build_soldiers.py; 1 rig unit = WorldScale.Soldier = .07 map units):
        //  - crawl: each knee draws up .14 and pushes the body on by as much, two knees a cycle = .28 rig = .0196 map units;
        //  - dash: gait stride .27, planted .40 of the cycle: 2 x .27 / .40 = 1.35 rig = .0945 map units.
        // The crawl used 1.6 (it covered .035 a cycle, so the knees skated) and the dash ran on a fixed 1.45 cycles a second
        // whatever its speed (a rushing squad slid on running feet).
        const float CrawlLock = .056f / .0196f, DashLock = .056f / .0945f;

        // A lying man's body along his facing, in rig units from his origin (tools/blender/build_soldiers.py PRONEP: hips .45
        // behind the origin, head just ahead of it, feet ~.95 behind). Dead bodies fall either way: centred, ±.9.
        const float ProneCentre = -.45f, ProneHead = .1f, ProneFeet = -.98f, DeadReach = .9f, MaxLieTilt = .62f;

        /// <summary>
        /// A man lying on the ground (prone, crawling, diving, dead): his yaw tilted onto the ground plane under his body
        /// (central differences round its middle), at that plane's height under his origin, lifted where the ground under
        /// his head or feet rises above the plane, so he neither sticks out of a hillside into the air nor sinks into it.
        /// <paramref name="weight"/> blends from upright (0) to lying (1) through the stance transitions. Burst-safe
        /// (TerrainView sampling and math only); 7 ground samples. Only rigged close-zoom men lie down: the far simple
        /// figures (Burst SquadJob) are drawn upright in every posture.
        /// </summary>
        static quaternion LieOnGround(in TerrainView view, float3 foot, float mapFacing, float scale, float weight, bool dead, out float y)
        {
            math.sincos(mapFacing, out float fs, out float fc);   // map forward
            float centre = dead ? 0f : ProneCentre, head = dead ? DeadReach : ProneHead, feet = dead ? -DeadReach : ProneFeet;
            float cx = foot.x + fs * centre * scale, cz = foot.z + fc * centre * scale, d = .45f * scale;
            float hc = view.GroundHeight(cx, cz);
            float gx = (view.GroundHeight(cx + d, cz) - view.GroundHeight(cx - d, cz)) / (2f * d);
            float gz = (view.GroundHeight(cx, cz + d) - view.GroundHeight(cx, cz - d)) / (2f * d);
            float hHead = view.GroundHeight(foot.x + fs * head * scale, foot.z + fc * head * scale);
            float hFeet = view.GroundHeight(foot.x + fs * feet * scale, foot.z + fc * feet * scale);
            return LieCore(foot, fs, fc, mapFacing, scale, weight, centre, head, feet, hc, gx, gz, hHead, hFeet, out y);
        }

        /// <summary>A fallen man (UnitRenderer.Casualties.cs): as LieOnGround, sampled on the world model, centred on him.</summary>
        static quaternion LieDead(WorldModel world, float3 foot, float mapFacing, float scale, float weight, out float y)
        {
            math.sincos(mapFacing, out float fs, out float fc);
            float d = .45f * scale, x = foot.x, z = foot.z;
            float hc = world.GroundHeight(x, z);
            float gx = (world.GroundHeight(x + d, z) - world.GroundHeight(x - d, z)) / (2f * d);
            float gz = (world.GroundHeight(x, z + d) - world.GroundHeight(x, z - d)) / (2f * d);
            float hHead = world.GroundHeight(x + fs * DeadReach * scale, z + fc * DeadReach * scale);
            float hFeet = world.GroundHeight(x - fs * DeadReach * scale, z - fc * DeadReach * scale);
            return LieCore(foot, fs, fc, mapFacing, scale, weight, 0f, DeadReach, -DeadReach, hc, gx, gz, hHead, hFeet, out y);
        }

        /// <summary>LieOnGround's arithmetic from the ground samples (also used by casualties, sampled on the WorldModel).</summary>
        static quaternion LieCore(float3 foot, float fs, float fc, float mapFacing, float scale, float weight, float centre, float head, float feet,
            float hc, float gx, float gz, float hHead, float hFeet, out float y)
        {
            var yaw = quaternion.RotateY(MapSpace.Yaw(mapFacing));
            float along = gx * fs + gz * fc;   // rise per map unit along his facing
            float planeAt(float k) => hc + along * (k - centre) * scale;
            float lift = math.max(0f, math.max(hHead - planeAt(head), hFeet - planeAt(feet)));
            y = math.lerp(foot.y, math.max(planeAt(0f) + lift, foot.y - .02f), weight);
            // the ground normal in world space (MapSpace flips z): map surface y = h(x, z) -> (-dh/dx, 1, +dh/dz)
            var n = math.normalize(new float3(-gx, 1f, gz));
            var axis = new float3(n.z, 0f, -n.x);   // up x n
            float len = math.length(axis);
            if (len < 1e-5f || weight <= 0f) return yaw;
            float angle = math.min(math.acos(math.clamp(n.y, -1f, 1f)), MaxLieTilt) * weight;
            return math.mul(quaternion.AxisAngle(axis / len, angle), yaw);
        }

        /// <summary>A/B captures only (like UnitStore.LegacyMotion): the managed path's pre-2026-12-13 posture mapping and
        /// clip clocks. The Burst simple figures always use the current mapping.</summary>
        public static bool LegacyPosture;

        static int LegacyPostureReaction(int pose, int posture, int suppression, bool moving, float time, float since, float order, ref float poseTime)
        {
            bool late = since < .15f + order * .45f;
            if (posture == 5) { poseTime = math.max(0f, since - order * .2f); return PoseDive; }
            if (posture == 2) return moving ? PoseCrawl : late ? pose : PoseProne;
            if (suppression >= 3 && !moving) return late ? pose : PoseCower;
            if (posture == 1 && !moving) return late ? pose : PoseKneel;
            if (posture == 3 && moving) { poseTime = time * 1.45f + order; return PoseDash; }
            if (posture == 4 && moving) return PoseRetreat;
            return pose;
        }

        /// <summary>
        /// The pose the server's posture asks of man <paramref name="seed"/>, given the client's own pick
        /// (<paramref name="pose"/>). <paramref name="since"/>: seconds since the posture changed; <paramref name="order"/>:
        /// his reaction trait (0 first .. 1 last). Sets <paramref name="poseTime"/> for a dive (seconds into it) and
        /// <paramref name="flinchAge"/> (seconds since his flinch, or -1) for a man who only flinches at a blast.
        /// </summary>
        static int PostureReaction(int pose, int posture, int suppression, bool moving, float squadSpeed, float since, float order, int seed,
            ref float poseTime, out float flinchAge)
        {
            flinchAge = -1f;
            bool late = since < .15f + order * .45f;   // he has not reacted yet
            if (posture == 5)
            {
                // a blast landed close: each man reacts on his own beat and in his own way
                float delay = .05f + order * .3f;
                if (since < delay) return pose;
                float r = TraitD(seed, 51);   // fb/squadjob: the double sine (Mono's math.sin(float)), so Burst picks the same
                if (r < .4f) { poseTime = since - delay; return PoseDive; }   // hits the dirt
                if (r < .75f) return moving ? PoseDash : PoseKneel;            // ducks low (a crouching run on the move)
                flinchAge = since - delay;
                if (r < .9f && !moving) return PoseCower;                     // head tucked, flinching
                return pose;                                                   // flinches and carries on
            }
            if (posture == 2)
            {
                if (moving && squadSpeed > CrawlMaxSpeed) return PoseDash;   // never lying flat at a run: up and going
                return moving ? PoseCrawl : late ? pose : PoseProne;
            }
            if (suppression >= 3 && !moving) return late ? pose : PoseCower;
            if (posture == 1 && !moving) return late ? pose : PoseKneel;
            if (posture == 3 && moving) return PoseDash;
            if (posture == 4 && moving) return PoseRetreat;
            return pose;
        }
    }
}
