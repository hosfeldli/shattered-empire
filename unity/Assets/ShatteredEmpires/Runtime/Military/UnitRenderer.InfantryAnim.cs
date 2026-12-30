using System;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/infantryanim (2026-12-29, user: "the damage flinch that infantry has look so horrible and so does the kneel and there
    /// is no transition animation between stances"; "the little dig-in lines that infantry get look horrible").
    /// - Hit flinch, per man: a hit on the squad reaches a share of its men that grows with the loss (a graze one or two, a
    ///   heavy hit most), each after his own beat, with a stance-matched upper-body clip (aiming a / b, low ready, kneeling,
    ///   prone; tools/blender/build_soldiers.py) weighted by the loss, eased in and out. The old flinch was one standing-aim
    ///   clip at full weight on 65 % of the squad at once, so a kneeling or prone man's torso jumped to standing height.
    /// - Stance changes: kneel &lt;-&gt; prone without standing up (kneel_to_prone / prone_to_kneel), each man's transitions at his
    ///   own pace, and a longer crossfade between moving and standing still (the feet no longer snap when a man stops).
    /// - The kneel fits the slope: the figure tilts part way with the ground under its front foot and rear knee and lifts so
    ///   neither goes into the hillside (as LieOnGround does for prone men).
    /// - Dug in (server flags bits 22-23): each man goes to his own hole (<see cref="DugSpot"/>), faces out of it and stands,
    ///   kneels or crouches in it a little below the ground; EffectsRenderer.Foxholes stamps one foxhole per man at the
    ///   same spots (a bowl with a spoil berm thrown up toward the front, SE/Foxhole), so the holes and the men agree.
    /// All per-man state is in flat arrays (no allocation); the Burst RigJob mirrors every step (UnitRenderer.RigJob.cs).
    /// Off: <c>-perf-off infantryanim</c> (the old flinch, transitions and kneel placement) and <c>-perf-off foxholes</c>
    /// (the old dig-in marks, men keep their formation places).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        // per slot: the squad's loss in its last hit (0..1 of its strength; the wire carries hp as a percentage)
        float[] hitAmt = new float[0];
        // per slot: dug in - the level (0 none, 1 foxholes, 2 deeper), the dig frame (raw map centre and facing), when it rose,
        // and how far the men have gone into their holes (0..1, eased)
        int[] digLevel = new int[0];
        float[] digX = new float[0], digZ = new float[0], digYaw = new float[0], digAt = new float[0], digW = new float[0];
        // per man: the onset of the last hit he weighed, his own flinch (start, peak weight) and his last clip change's crossfade length
        float[] figHitSeen = new float[0], figFlinchAt = new float[0], figFlinchW = new float[0], figFadeLen = new float[0];

        /// <summary>How deep a man stands in his hole at dig level 1 / 2 (world units; a man is ~.07 tall).</summary>
        public const float DigDepth1 = .009f, DigDepth2 = .019f;
        /// <summary>How far from the squad's point a dug-in man may stand (his hole: the holes spread past the team ring).</summary>
        const float DugReach = .40f;

        void EnsureInfantryAnim(int s, int n)
        {
            int oldS = hitAmt.Length, oldN = figHitSeen.Length;
            Array.Resize(ref hitAmt, s); Array.Resize(ref digLevel, s);
            Array.Resize(ref digX, s); Array.Resize(ref digZ, s); Array.Resize(ref digYaw, s); Array.Resize(ref digAt, s); Array.Resize(ref digW, s);
            Array.Resize(ref figHitSeen, n); Array.Resize(ref figFlinchAt, n); Array.Resize(ref figFlinchW, n); Array.Resize(ref figFadeLen, n);
            for (int i = oldN; i < n; i++) { figHitSeen[i] = -100f; figFlinchAt[i] = -100f; figFadeLen[i] = .2f; }
        }

        /// <summary>The loss in one hit, as a share of the squad (hp drop in percent points; a burst inside .3 s adds up).</summary>
        static float HitLoss(float before, float since, int hpWas, int hp) => (since < .3f ? before : 0f) + math.max(0, hpWas - hp) * .01f;

        /// <summary>
        /// One man's hit flinch (shared with the RigJob). hitAge: time since the squad was hit (or since his own blast reaction:
        /// blasted, then he reacts for sure); amt: the squad's loss in that hit. A new hit reaches a share of the men that grows
        /// with the loss, each after his own beat (beat 0..1); a man mid-jolt keeps his. Returns the age of his flinch (-1:
        /// none) and its peak weight.
        /// </summary>
        static float FlinchStep(ref float seen, ref float at, ref float peak, float time, float hitAge, float amt, bool blasted, int seed, float beat, out float weight)
        {
            weight = 0f;
            if (hitAge >= 0f && hitAge < 1.5f)
            {
                float onset = time - hitAge;
                if (math.abs(onset - seen) > .04f)
                {
                    seen = onset;
                    uint h = math.hash(new int2(seed, (int)(onset * 61f)));
                    float r0 = (h & 1023u) / 1023f, r1 = ((h >> 10) & 1023u) / 1023f;
                    float share = blasted ? 1f : math.saturate(.18f + amt * 6f);
                    bool busy = time >= at && time - at < .3f;
                    if (!busy && r0 < share)
                    {
                        at = onset + .02f + beat * .16f;
                        peak = math.saturate(.5f + math.max(amt, blasted ? .1f : 0f) * 4f) * (.72f + .28f * r1);
                    }
                }
            }
            float age = time - at;
            if (age < 0f || age >= FlinchLength) return -1f;
            // eased in over a frame or two and out over the recovery, so a stance whose pose differs a little from the clip's
            // base (a walking chest, a breathing kneel) never snaps
            weight = peak * math.smoothstep(0f, .05f, age) * (1f - math.smoothstep(FlinchLength - .16f, FlinchLength, age));
            return age;
        }

        /// <summary>The flinch clips' length (15 frames at 30 fps).</summary>
        const float FlinchLength = .5f;

        /// <summary>
        /// The flinch to layer over a man's clip (shared with the RigJob): by stance and what he is doing, or -1 (in a
        /// transition, a dive, a crawl, a dash, at work or at the tube: he keeps going). scale: how much of it shows.
        /// </summary>
        static int FlinchClip(int pose, bool moving, int gaitClip, bool aiming, int seed, float at, out float scale)
        {
            scale = 1f;
            bool b = math.hash(new int2(seed, (int)(at * 61f) + 7)) % 2u == 1u;
            switch (pose)
            {
                case PoseKneel: return (int)SoldierRig.Clip.FlinchKneel;
                case PoseProne: scale = .85f; return (int)SoldierRig.Clip.FlinchProne;
                case PoseAuto:
                    if (moving)
                    {
                        if (gaitClip == (int)SoldierRig.Clip.Run) { scale = .4f; return (int)SoldierRig.Clip.FlinchLow; }
                        scale = .75f;
                        return gaitClip == (int)SoldierRig.Clip.WalkAim ? (b ? (int)SoldierRig.Clip.FlinchB : (int)SoldierRig.Clip.FlinchA) : (int)SoldierRig.Clip.FlinchLow;
                    }
                    return aiming ? (b ? (int)SoldierRig.Clip.FlinchB : (int)SoldierRig.Clip.FlinchA) : (int)SoldierRig.Clip.FlinchLow;
                default: return -1;
            }
        }

        /// <summary>Whether a clip key is a gait (moving) clip.</summary>
        static bool GaitKey(int key) => key == (int)SoldierRig.Clip.Walk || key == (int)SoldierRig.Clip.WalkAim || key == (int)SoldierRig.Clip.Run
            || key == (int)SoldierRig.Clip.Dash || key == (int)SoldierRig.Clip.Retreat || key == (int)SoldierRig.Clip.Crawl;

        /// <summary>A clip change's crossfade: longer between moving and standing still (starting off, pulling up), each man his own.</summary>
        static float FadeLength(int from, int to, int seed) => GaitKey(from) != GaitKey(to) ? .3f + .1f * TraitD(seed, 28) : .2f;

        /// <summary>The transition clip for a stance change (shared with the RigJob; kneel &lt;-&gt; prone without standing up).</summary>
        static int TransitionClip(int from, int to, int pose, bool kneelProne)
        {
            if (to == 2) return pose == PoseDive ? (int)SoldierRig.Clip.Dive : from == 1 && kneelProne ? (int)SoldierRig.Clip.KneelToProne : (int)SoldierRig.Clip.ToProne;
            if (from == 2) return to == 1 && kneelProne ? (int)SoldierRig.Clip.ProneToKneel : (int)SoldierRig.Clip.FromProne;
            return to == 1 ? (int)SoldierRig.Clip.ToKneel : (int)SoldierRig.Clip.FromKneel;
        }

        /// <summary>Each man's pace through a stance transition (.88-1.12).</summary>
        static float TransitionRate(int seed) => .88f + .24f * TraitD(seed, 27);

        /// <summary>How far a transition has him lying down (0 up .. 1 prone), for LieOnGround.</summary>
        static float TransitionLie(int trans, int stance, float t)
            => trans == (int)SoldierRig.Clip.FromProne || trans == (int)SoldierRig.Clip.ProneToKneel ? 1f - t : stance == 2 ? t : 0f;

        /// <summary>
        /// A kneeling man on a slope: tilted part way with the ground between his front foot and his rear knee, and lifted so
        /// neither goes into it (LieCore with the kneel's reach; about half the tilt of a man lying down). scale: his height.
        /// </summary>
        static quaternion KneelOnGround(in TerrainView view, float3 foot, float mapFacing, float scale, float weight, out float y)
        {
            math.sincos(mapFacing, out float fs, out float fc);
            const float Front = .15f, Back = -.19f, Centre = -.02f;
            float cx = foot.x + fs * Centre * scale, cz = foot.z + fc * Centre * scale, d = .2f * scale;
            float hc = view.GroundHeight(cx, cz);
            float gx = (view.GroundHeight(cx + d, cz) - view.GroundHeight(cx - d, cz)) / (2f * d);
            float gz = (view.GroundHeight(cx, cz + d) - view.GroundHeight(cx, cz - d)) / (2f * d);
            float hFront = view.GroundHeight(foot.x + fs * Front * scale, foot.z + fc * Front * scale);
            float hBack = view.GroundHeight(foot.x + fs * Back * scale, foot.z + fc * Back * scale);
            // fitted from the ground under him, then shifted by where he stood (a man down in a hole or on a fire step keeps it)
            float g0 = view.GroundHeight(foot.x, foot.z);
            var q = LieCore(new float3(foot.x, g0, foot.z), fs, fc, mapFacing, scale, weight * .55f, Centre, Front, Back, hc, gx, gz, hFront, hBack, out float fitted);
            y = foot.y + (fitted - g0);
            return q;
        }

        // ------------------------------------------------------------------------------------------------- dug in

        /// <summary>
        /// Man f's hole of a squad of <paramref name="men"/> dug in (squad id): (across, forward) in the dig frame, map units. A
        /// loose, slightly bowed line abreast facing the dig heading in two staggered ranks, about two metres between holes so
        /// each pit and its spoil stand apart in the grass (packed into the squad's disc they ran together into a trench line),
        /// uneven intervals and depth (shared with EffectsRenderer).
        /// </summary>
        public static float2 DugSpot(int f, int men, int id)
        {
            men = math.max(1, men);
            uint h = math.hash(new int2(id, f * 13 + 5));
            float j0 = (h & 1023u) / 1023f - .5f, j1 = ((h >> 10) & 1023u) / 1023f - .5f;
            float gap = math.min(.062f, .56f / math.max(1, men - 1));
            float across = (f - (men - 1) * .5f) * gap + j0 * gap * .22f;
            float forward = ((f & 1) == 0 ? .027f : -.027f) + j1 * .012f - across * across * .9f;
            return new float2(across, forward);
        }

        /// <summary>A dug-in man's hole in map space: the dig centre plus his DugSpot turned to the dig heading.</summary>
        static float2 DugHole(float cx, float cz, float yaw, int f, int men, int id)
        {
            var s = DugSpot(f, men, id);
            math.sincos(yaw, out float sn, out float cs);
            return new float2(cx + s.x * cs + s.y * sn, cz - s.x * sn + s.y * cs);
        }

        /// <summary>PassTwo, every foot unit: follow the server's dig level (UnitFlags.Dug) and ease the men into their holes.</summary>
        void UpdateDig(int s, int level, bool moving, float facing, float time, float dt)
        {
            if (s >= digLevel.Length) return;
            if (PerfFlags.OffFoxholes) { digLevel[s] = 0; digW[s] = 0f; return; }
            float dx = s < px.Length ? px[s] : 0f, dz = s < pz.Length ? pz[s] : 0f;
            if (level > 0 && (digLevel[s] == 0 || (digX[s] - dx) * (digX[s] - dx) + (digZ[s] - dz) * (digZ[s] - dz) > .05f * .05f && digW[s] <= 0f))
            {
                digX[s] = dx; digZ[s] = dz; digYaw[s] = facing; digAt[s] = time;
            }
            digLevel[s] = level;
            bool want = level > 0 && !moving;
            digW[s] = Mathf.MoveTowards(digW[s], want ? 1f : 0f, dt * (want ? .55f : 2.5f));
        }

        /// <summary>How sandy the ground at map point (x, z) is for the foxholes' spoil: 1 desert, .85 open ground on the sea (the
        /// beach band), 0 other soil.</summary>
        public static float SandyGround(WorldModel w, float x, float z)
        {
            if (w == null || !w.Ready) return 0f;
            int t = w.Grid.TileAt(x, z);
            if (t < 0 || t >= w.Terrain.Length) return 0f;
            int k = w.Terrain[t];
            if (k == 5) return 1f;   // desert (server T.DESERT)
            if (k != 2 && k != 3) return 0f;   // only grass and plains have a beach
            for (int d = 0; d < 6; d++) { int n = w.Grid.Nb[t * 6 + d]; if (n >= 0 && w.IsSea(n)) return .85f; }
            return 0f;
        }

        /// <summary>The dig frame of squad <paramref name="id"/> while it is dug in: raw map centre, heading and full strength.</summary>
        public bool TryGetDigFrame(UnitStore store, int id, out Vector2 xz, out float yaw, out int men)
        {
            xz = default; yaw = 0f; men = 0;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= digLevel.Length || ids[s] != id || digLevel[s] <= 0) return false;
            xz = new Vector2(digX[s], digZ[s]); yaw = digYaw[s];
            men = Math.Max(1, Math.Min(MaxFigures, (int)menMax[s]));
            return true;
        }

        /// <summary>
        /// Captures (GameBootstrap.InfantryShots): man f of squad <paramref name="id"/> where he stands (map, drawn image) and how
        /// long ago his last flinch began (large when never); false when the squad is not drawn man for man this frame.
        /// </summary>
        public bool TryGetMan(UnitStore store, int id, int f, out Vector2 xz, out float flinchAge)
        {
            xz = default; flinchAge = 1e6f;
            if (f < 0 || f >= MaxFigures || !store.SlotOf.TryGetValue(id, out int s) || s >= ids.Length || ids[s] != id) return false;
            int i = s * MaxFigures + f;
            if (i >= figPx.Length || s >= figFrame.Length || figFrame[s] < frameNo - 2 || f >= figKnown[s]) return false;
            xz = new Vector2(figPx[i], figPz[i]);
            if (i < figFlinchAt.Length) flinchAge = frameTime - figFlinchAt[i];
            return true;
        }

        /// <summary>Captures (the burning death): squad <paramref name="id"/> is under a stand-in flame weapon this frame, so a man
        /// it loses now dies burning (the casualty pass's cause test, UnitRenderer.Casualties.cs). No effect unless called.</summary>
        public void CaptureFlame(int id)
        {
            const int Stand = int.MaxValue - 7;   // no unit has this id
            incoming[id] = (frameTime, Stand); flameAt[Stand] = frameTime;
        }

        /// <summary>Captures: the drawn facing of squad <paramref name="id"/> (map radians, atan2(dx, dz)), which its men kneel,
        /// lie and dig in toward.</summary>
        public bool TryGetFacing(UnitStore store, int id, out float facing)
        {
            facing = 0f;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= ids.Length || ids[s] != id || s >= yaw.Length) return false;
            facing = yaw[s];
            return true;
        }
    }
}
