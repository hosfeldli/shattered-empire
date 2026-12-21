using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Anti-aircraft flak (workstream D): the server's 'flak' event gives the burst centre at altitude and the
    /// offsets of each shell in the volley. Every shell is a short hot flash, a spray of shrapnel streaks and a
    /// charcoal puff that lingers and drifts for five to eight seconds. `scale` grows with camera distance so
    /// volleys stay readable from mid zoom.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>One flak shell bursting at map point p (already at altitude).</summary>
        public void FlakBurst(float3 p, float scale, bool close = false)
        {
            scale = math.max(.5f, scale);
            // flash: a hot white-gold pop with an orange bloom (the part that reads as "flak")
            Emit(p, float3.zero, .12f * scale, .62f * scale, .10f, new float3(1f, .93f, .7f), new float3(1f, .55f, .2f), 1f, true, 3f);
            Emit(p, float3.zero, .06f * scale, .24f * scale, .24f, new float3(1f, .72f, .35f), new float3(.9f, .3f, .08f), .85f, true, 2f);
            // shrapnel streaks: a crisp starburst
            int streaks = close ? 10 : 7;
            for (int k = 0; k < streaks; k++)
            {
                var v = RandDir() * (1.4f + R() * 1f) * scale;
                Emit(p, v, .006f * scale, 0, .2f + R() * .16f, new float3(1f, .88f, .55f), new float3(1f, .45f, .12f), 1f, true, 2.2f, 1.4f, -.6f, Streak, default, true);
            }
            // 2026-12-19 (user: "longer lasting smoke"): a dark core puff and a paler wisp that linger 5–8 s, drift with
            // the wind and spread as they thin (was one puff fading in 2–3 s). The server now sends twice the bursts.
            int puffs = close ? 3 : 2;
            // perf (2026-12-19): in a big air fight, once the smoke ring is 60% full each shell keeps only its dark core
            // puff (same 5-8 s life), so long-lived flak smoke never pushes out older battle smoke
            if (alphaRing.Window > alphaRing.Capacity * 3 / 5) puffs = 1;
            for (int k = 0; k < puffs; k++)
            {
                float g = k == 0 ? .1f + R() * .04f : .2f + R() * .06f;
                var offset = k == 0 ? float3.zero : RandDir() * .05f * scale;
                Emit(p + offset, RandDir() * .025f * scale + Wind * .03f + new float3(0, .01f, 0), (.075f + R() * .03f) * scale, .11f * scale,
                    5f + R() * 3f, new float3(g, g, g * 1.05f), new float3(.42f, .42f, .44f), k == 0 ? .6f : .32f, false, 0, .7f, .006f);
            }
        }

        /// <summary>
        /// R32 (user: "improve the anti-air visual"): a burst of anti-aircraft fire climbing to an aircraft at altitude: twin
        /// barrels alternating, each round a bright heavy tracer with a short muzzle flash, spread over <paramref name="span"/>
        /// seconds (born in sequence with emitDelay: no timers) and scattered a little around the aim, so a volley reads as
        /// a stream reaching up into the sky; the flak event bursts it at altitude. About 3 particles a round.
        /// </summary>
        public void AAStream(float3 muzzle, float3 target, int rounds, float span, float scale) => AAStream(muzzle, target, rounds, span, scale, float3.zero);

        /// <summary>aamodel (2026-12-20): <paramref name="twin"/> is the offset from the muzzle midpoint to the right-hand
        /// barrel's tip (the mobile air defense's twin guns), so the rounds leave both barrels in turn; zero: the default
        /// small spread about the muzzle.</summary>
        public void AAStream(float3 muzzle, float3 target, int rounds, float span, float scale, float3 twin)
        {
            var d = target - muzzle;
            float len = math.length(d);
            if (len < .1f || rounds <= 0) return;
            var dir = d / len;
            var side = math.normalizesafe(math.cross(dir, Up), new float3(1, 0, 0));
            for (int k = 0; k < rounds; k++)
            {
                emitDelay = k * span / rounds;
                var from = muzzle + (math.lengthsq(twin) > 0f ? twin : side * .022f) * (k % 2 == 0 ? 1f : -1f);
                var to = target + RandDir() * len * .035f;
                Emit(from + dir * .02f, float3.zero, .03f * scale, .06f * scale, .05f, new float3(1f, .9f, .6f), new float3(1f, .5f, .15f), .9f, true, 2f);
                Tracer(from, to, true);
                if (k % 3 == 0) Emit(from, Wind * .05f + new float3(0, .04f, 0), .04f, .14f, .9f + R() * .5f, new float3(.6f, .6f, .58f), new float3(.7f, .7f, .68f), .2f, false, 0, .8f, .03f);
            }
            emitDelay = 0;
        }

        /// <summary>
        /// R50: a salvo of decoy flares from an aircraft at p (heading: its nose): eight white-hot stars thrown out behind
        /// and to both sides, falling in arcs, each laying a thin grey smoke trail (puffs born in sequence along the arc,
        /// so the trails draw themselves with no timers). About 60 pooled particles per salvo, once per decoy (cooldown 10–20 s).
        /// </summary>
        public void Flares(float3 p, float heading, float scale)
        {
            scale = math.max(.6f, scale);
            var back = new float3(-math.sin(heading), 0, -math.cos(heading));
            var side = new float3(back.z, 0, -back.x);
            Emit(p, float3.zero, .07f * scale, .25f * scale, .12f, new float3(1f, .96f, .85f), new float3(1f, .6f, .25f), .9f, true, 2.5f);
            var smoke = new float3(.62f, .62f, .6f);
            for (int k = 0; k < 8; k++)
            {
                float s = (k % 2 == 0 ? 1f : -1f) * (.35f + R() * .75f);
                var v = (back * (.3f + R() * .35f) + side * s * .6f + new float3(0, .2f + R() * .25f, 0)) * scale;
                // the burning decoy: a hot white star that dims to orange as it falls
                Emit(p, v, (.03f + R() * .012f) * scale, -.008f * scale, 1.5f + R() * .7f, new float3(1f, .98f, .9f), new float3(1f, .5f, .15f), 1f, true, 3.2f, .8f, -.5f);
                // its smoke trail along the arc (drag and fall roughly as the star's)
                for (int j = 1; j <= 6; j++)
                {
                    float t = j * .2f;
                    var q = p + v * (t * (1f - .3f * t)) + new float3(0, -.25f * t * t * scale, 0);
                    emitDelay = t;
                    Emit(q, Wind * .05f, .022f * scale, .1f * scale, 1.8f + R() * .8f, smoke, smoke * 1.12f, .38f - j * .035f, false, 0, .9f, .006f);
                }
                emitDelay = 0;
            }
        }

        /// <summary>A volley: one burst per (dx, dy, dz) triple in offsets around the centre.</summary>
        public void FlakVolley(float3 centre, float[] offsets, float scale, bool hit)
        {
            if (offsets == null || offsets.Length < 3) { FlakBurst(centre, scale, hit); return; }
            float spread = math.max(1f, scale * .6f);
            // the shells of a volley pop in a quick ripple over about half a second instead of all at once
            int shells = offsets.Length / 3;
            for (int i = 0; i + 2 < offsets.Length; i += 3)
            {
                emitDelay = shells > 1 ? (i / 3) * .5f / shells + R() * .04f : 0;
                FlakBurst(centre + new float3(offsets[i], offsets[i + 1], offsets[i + 2]) * spread, scale, hit && i == 0);
            }
            emitDelay = 0;
        }
    }
}
