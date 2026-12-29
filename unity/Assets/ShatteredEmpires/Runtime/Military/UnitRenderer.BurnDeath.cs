using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/firelook (2026-12-29, user: "have a horrifying death animation for infantry that are on fire when they die"). A man who
    /// dies burning (the kill event's dv 2: a flamethrower burst, its cone or the burn it leaves, a flame turret, burning ground
    /// or wildfire; a squad's lost man when a flamer hit it in the last seconds) no longer just plays the short burning stagger:
    /// he goes one of three ways, picked by his seed so a squad never dies in step:
    ///   * the runner (half of them): his legs run (the Run clip) while his upper body thrashes (die_burn's flailing arms,
    ///     looped, on the upper-body mask), a few staggering steps on a weaving line, then he buckles to his knees and pitches
    ///     forward (die_burn from its buckle);
    ///   * the flailer (three in ten): stands in place beating at the flames, the flailing held a little longer, slower, then
    ///     the buckle and fall;
    ///   * the drop (the rest): the knees give at once (die_knees, slow), and he burns where he falls.
    /// Engulfed: every burning body near the view calls <see cref="BurningBody"/> each frame (the bootstrap hands it to
    /// EffectsRenderer.BurningMan): flame volumes up his height while he stands, along the body once he is down, then a
    /// smouldering thread and embers. Charred: his paint and team gear darken to a blackened silhouette over the first seconds
    /// (the instance colour, no new material). Then the ordinary body fade. All in the existing casualty ring: no per-man
    /// objects. -perf-off burndeath: the plain die_burn as before. Kept apart from the rest of the deaths so the infantry
    /// animation lane can rework flinch, kneel and stance transitions without touching it.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>A burning body this frame: map point (his chest), seconds since he caught, how upright he is 0..1 (1
        /// standing, 0 lying), how charred 0..1, his heading (map yaw). Set by the bootstrap (EffectsRenderer.BurningMan).</summary>
        public System.Action<float3, float, float, float, float> BurningBody;

        const byte BurnNone = 0, BurnRunner = 1, BurnFlailer = 2, BurnDrop = 3;
        /// <summary>Seconds over which a burning body chars black, and how long it keeps burning and smouldering (flames).</summary>
        const float BurnCharSeconds = 5.5f, BurnFlameSeconds = 12f;
        static readonly float3 Charcoal = new float3(.045f, .038f, .034f);

        static bool BurnDeathOn => !PerfFlags.OffBurnDeath;
        static int burnDeaths;
        static float3 lastBurnAt;
        /// <summary>Burning deaths so far and where the last one fell (the feedback captures film them).</summary>
        public int BurnDeaths => burnDeaths;
        public float3 LastBurnAt => lastBurnAt;

        /// <summary>At the fall: which burning death, and its timing (all from the seed).</summary>
        static void BurnSetup(ref Casualty c, int seed)
        {
            if (!BurnDeathOn || c.Clip != (int)SoldierRig.Clip.DieBurn) return;
            float pick = Trait(seed, 60);
            c.Burn = pick < .5f ? BurnRunner : pick < .8f ? BurnFlailer : BurnDrop;
            burnDeaths++; lastBurnAt = c.Point;
            if (c.Burn == BurnDrop) c.Clip = (int)SoldierRig.Clip.DieKnees;
            // seconds of running (or of standing and flailing) before the buckle
            c.BurnHold = c.Burn == BurnRunner ? .75f + .8f * Trait(seed, 61) : c.Burn == BurnFlailer ? .5f + .9f * Trait(seed, 62) : 0f;
            // the runner's line: off his heading by up to ~50 degrees, weaving
            c.BurnTurn = (Trait(seed, 63) - .5f) * 1.7f;
            c.BurnSpeed = .16f + .1f * Trait(seed, 64);
            c.Rate = c.Burn == BurnDrop ? .72f + .16f * Trait(seed, 65) : .8f + .2f * Trait(seed, 65);
        }

        /// <summary>The runner's offset from where he caught, and his heading, at t seconds (a weaving line, slowing as he
        /// stumbles into the buckle; fixed after it).</summary>
        static float2 BurnTravel(in Casualty c, float t, out float heading)
        {
            float run = math.clamp(t, 0f, c.BurnHold), after = math.saturate((t - c.BurnHold) / .45f);
            const int Steps = 6;
            float2 p = 0f;
            heading = c.From + c.BurnTurn;
            float dt = run / Steps;
            for (int k = 0; k < Steps; k++)
            {
                float tk = (k + .5f) * dt;
                heading = c.From + c.BurnTurn + .55f * math.sin(tk * 4.1f + c.Seed * 9f) * math.saturate(tk * 2f);
                p += new float2(math.sin(heading), math.cos(heading)) * c.BurnSpeed * dt * (1f - .35f * tk / math.max(c.BurnHold, .1f));
            }
            // the stumble into the buckle carries him a little further
            p += new float2(math.sin(heading), math.cos(heading)) * c.BurnSpeed * .18f * (after * (2f - after));
            return p;
        }

        /// <summary>
        /// A burning body's pose at age (seconds, already times its rate): where he is (map), his heading, how far down he is
        /// (LieOnSurface's weight), the frames and blend for the instance, and the age at which he lies settled.
        /// </summary>
        void BurnPose(ref Casualty c, SoldierRig rig, float age, ref float3 point, out float facing, out float down,
            out float frameA, out float frameB, out float weight, out bool upper, out float settleAge)
        {
            var clip = (SoldierRig.Clip)c.Clip;
            float dur = rig.Duration(clip);
            frameB = 0f; weight = 0f; upper = false;
            facing = c.From;
            if (c.Burn == BurnDrop)
            {
                // the knees give at once: the clip as it is, slowed (Rate), turned a little off his heading
                facing = c.From + c.BurnTurn * .3f;
                frameA = rig.Frame(clip, age);
                down = Mathf.SmoothStep(0f, 1f, age / Mathf.Max(.1f, dur * .7f));
                settleAge = dur;
                return;
            }
            // die_burn: its flailing between ~10% and ~45% of the clip, the buckle from ~55%
            float flailA = dur * .1f, flailB = dur * .45f, buckle = dur * .55f;
            float hold = c.BurnHold;
            if (c.Burn == BurnRunner)
            {
                var off = BurnTravel(c, age, out facing);
                point.x += off.x; point.z += off.y;
            }
            else facing = c.From + .25f * math.sin(age * 2.3f + c.Seed * 7f) * math.saturate(1.5f - age / math.max(hold, .1f));
            if (age < hold)
            {
                // still up: the arms beat at the flames (the flail section looped, a little faster as the panic grows)
                float flail = flailA + Mathf.Repeat(age * (1.05f + .25f * c.Seed), flailB - flailA);
                if (c.Burn == BurnRunner && rig.Has(SoldierRig.Clip.Run))
                {
                    // the legs run, the upper body thrashes
                    frameA = rig.Frame(SoldierRig.Clip.Run, age * (.85f + .2f * c.Seed));
                    frameB = rig.Frame(clip, flail); weight = 1f; upper = true;
                    // the first moment: from the frame he last showed
                    if (c.FromFrame >= 0f && age < .2f) { float w = 1f - age / .2f; frameB = c.FromFrame; weight = w * w * (3f - 2f * w); upper = false; frameA = rig.Frame(SoldierRig.Clip.Run, 0f); }
                }
                else frameA = rig.Frame(clip, flail);
                down = 0f;
                settleAge = hold + (dur - buckle) + .4f;
                return;
            }
            // the buckle and the fall: die_burn from its buckle, crossfading out of the running or flailing pose
            float t = age - hold;
            frameA = rig.Frame(clip, buckle * .9f + t);
            if (t < .25f)
            {
                float w = 1f - t / .25f;
                frameB = c.Burn == BurnRunner && rig.Has(SoldierRig.Clip.Run) ? rig.Frame(SoldierRig.Clip.Run, hold * (.85f + .2f * c.Seed)) : rig.Frame(clip, flailB);
                weight = w * w * (3f - 2f * w);
            }
            down = Mathf.SmoothStep(0f, 1f, t / Mathf.Max(.1f, (dur - buckle) * .8f));
            settleAge = hold + (dur - buckle * .9f);
        }

        /// <summary>How charred a burning body is at life seconds after he caught (0 before).</summary>
        static float BurnChar(float life) => Mathf.SmoothStep(0f, 1f, (life - .3f) / BurnCharSeconds);

        /// <summary>The body's colour and team gear charred toward a blackened silhouette (the instance colour).</summary>
        static float3 Charred(float3 color, float k) => math.lerp(color, Charcoal, k * .96f);

        /// <summary>This frame's flames on a burning body (near the view only: the callback's effects are budgeted there).</summary>
        void BurnFlames(in Casualty c, float3 point, float life, float down, float facing, float distance)
        {
            if (BurningBody == null || life < 0f || life > BurnFlameSeconds || distance > OperationalDistance) return;
            // his chest: about two thirds of his height standing (.12 map units), a hand's height lying
            float upright = 1f - down;
            var at = new float3(point.x, point.y + .025f + .055f * upright, point.z);
            BurningBody(at, life, upright, BurnChar(life), facing);
        }
    }
}
