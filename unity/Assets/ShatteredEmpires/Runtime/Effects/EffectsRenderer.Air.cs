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
            // explosions lane (2026-12-22): a simulated burst: a fiery core that is gone in a third of a second inside a
            // jet-black ball of smoke that thins to grey (blast sprites, EffectsRenderer.Explosions), not flat grey discs
            if (!PerfFlags.OffExplosionFx)
            {
                int billows = alphaRing.Window > alphaRing.Capacity * 3 / 5 ? 1 : close ? 3 : 2;   // a big air fight: the dark core only
                EmitBlast(p, float3.zero, .16f * scale, .5f * scale, .34f, new float3(.1f, .08f, .07f), new float3(.2f, .18f, .16f), .95f, 2.8f, 2f, 0, 12f + R() * 4f, false, .5f, -1e6f);
                for (int k = 0; k < billows; k++)
                {
                    float g = k == 0 ? .06f + R() * .03f : .14f + R() * .05f;
                    var offset = k == 0 ? float3.zero : RandDir() * .06f * scale;
                    EmitBlast(p + offset, RandDir() * .02f * scale + Wind * .03f + new float3(0, .01f, 0), (.17f + R() * .05f) * scale, .07f * scale, 5f + R() * 3f,
                        new float3(g, g, g * 1.04f), new float3(.36f, .36f, .38f), k == 0 ? .88f : .5f, 0f, .7f, .006f, 18f + R() * 14f, false, .5f, -1e6f);
                }
                Detonated?.Invoke(new BlastInfo { Point = p, Radius = .08f * scale, Strength = .2f, Kind = BlastKind.Flak, Air = true });
                return;
            }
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

        // ---- decoy flares (R50; fb/flares 2026-12-21, user: "make flares visually appear when used") ------------------
        // A salvo is eight magnesium stars fanned out behind and below the aircraft. Each star is a white-hot core with a
        // soft halo (both additive, moved on the GPU under drag and a gentle gravity) re-lit once so it burns at full
        // brightness for ~1.8 s before guttering out over another second; its trail is a line of white-grey smoke puffs
        // laid along the same path (computed here with the shader's exact drag formula, born in sequence with emitDelay so
        // the trail draws itself) that linger 3-4 s and drift with the wind. A brief pooled light pops with the ejection.
        // Bounded: ~16 additive + ~130 smoke particles a salvo, salvos capped (FlareCap) and thinned in a busy air fight.
        const int FlareStars = 8;
        const float FlareDrag = 1.1f, FlareGravity = -.32f, FlareBurn = 2.9f;
        /// <summary>The most flare salvos drawn in any <see cref="FlareWindow"/> seconds; past half of it, salvos thin out.</summary>
        public const int FlareCap = 6;
        const float FlareWindow = 3f;
        readonly float[] flareSalvos = new float[FlareCap];

        /// <summary>Diagnostics: flare salvos drawn (and dropped by the cap) since start.</summary>
        public int FlaresPresented, FlaresCapped;

        /// <summary>Displacement under drag k and vertical acceleration g after t seconds (Billboard.shader SE_DragMotion).</summary>
        static float3 DragOffset(float3 v0, float g, float k, float t, out float3 vel)
        {
            float e = math.exp(-k * t), k1 = (1 - e) / k, k2 = (t - k1) / k;
            vel = v0 * e + new float3(0, g * k1, 0);
            return v0 * k1 + new float3(0, g * k2, 0);
        }

        /// <summary>
        /// A salvo of decoy flares from an aircraft at p (heading: its nose, forward = (sin, cos)); scale grows with camera
        /// distance so the salvo reads at operational zoom; groundY: the ground under it (stars burn out before they reach it).
        /// </summary>
        public void Flares(float3 p, float heading, float scale, float groundY = float.NegativeInfinity)
        {
            // cap concurrent salvos: count those still burning
            int live = 0, slot = 0;
            for (int i = 0; i < flareSalvos.Length; i++)
            {
                if (flareSalvos[i] > 0f && fxClock - flareSalvos[i] < FlareWindow) live++;   // 0: an empty slot
                if (flareSalvos[i] < flareSalvos[slot]) slot = i;
            }
            if (live >= FlareCap) { FlaresCapped++; return; }
            flareSalvos[slot] = fxClock + 1e-4f;
            FlaresPresented++;
            bool busy = live >= FlareCap / 2;
            scale = math.max(.8f, scale);
            var back = new float3(-math.sin(heading), 0, -math.cos(heading));
            var side = new float3(back.z, 0, -back.x);
            float g = FlareGravity * scale;
            // the dispenser pop: a white flash, a puff of ejection smoke and a brief light
            Emit(p, float3.zero, .09f * scale, .3f * scale, .14f, new float3(1f, .98f, .92f), new float3(1f, .7f, .35f), 1f, true, 3f);
            Emit(p + back * .04f * scale, back * .05f * scale, .05f * scale, .12f * scale, 1.6f, new float3(.8f, .8f, .78f), new float3(.62f, .62f, .6f), .45f, false, 0, 1.2f, .004f);
            FlashLight(p, 2.6f, 1.2f + math.min(scale, 3f) * .9f, 0f, .4f);
            var smoke = new float3(.86f, .86f, .84f);
            int trail = busy ? 12 : 24;
            for (int k = 0; k < FlareStars; k++)
            {
                // a fan: alternate sides, wider for the later stars, thrown back and a little up before they fall
                float s = (k % 2 == 0 ? 1f : -1f) * (.25f + (k >> 1) * .22f + R() * .12f);
                var v = (back * (.55f + R() * .3f) + side * s + new float3(0, .12f + R() * .2f, 0)) * scale;
                float ripple = (k >> 1) * .07f;   // the pairs leave the dispensers in a quick ripple
                // how long it may burn: until it would sink to just above the ground
                float life = FlareBurn + R() * .5f;
                if (!float.IsNegativeInfinity(groundY))
                    for (float t = .3f; t < life; t += .15f)
                        if (p.y + DragOffset(v, g, FlareDrag, t, out _).y < groundY + .04f) { life = t; break; }
                float relight = life * .5f;
                emitDelay = ripple;
                // the burning star (white-hot, yellowing as it falls) and its halo, which carries it at distance
                Emit(p, v, (.034f + R() * .01f) * scale, 0, relight + .4f, new float3(1f, 1f, .96f), new float3(1f, .86f, .55f), 1f, true, 4f, FlareDrag, g);
                Emit(p, v, .11f * scale, .02f * scale, relight + .4f, new float3(1f, .9f, .7f), new float3(1f, .6f, .25f), .32f, true, 1.6f, FlareDrag, g);
                // relit at its half-life so it stays at full brightness, then gutters orange as it burns out
                var q = p + DragOffset(v, g, FlareDrag, relight, out var vq);
                emitDelay = ripple + relight;
                Emit(q, vq, (.03f + R() * .008f) * scale, -.01f * scale, life - relight, new float3(1f, .97f, .88f), new float3(1f, .5f, .14f), 1f, true, 3.6f, FlareDrag, g);
                Emit(q, vq, .1f * scale, -.02f * scale, life - relight, new float3(1f, .85f, .6f), new float3(1f, .45f, .12f), .26f, true, 1.4f, FlareDrag, g);
                // the smoke trail along its path: thin where it is fresh, spreading and thinning as it lingers
                for (int j = 0; j < trail; j++)
                {
                    float t = .05f + (j + R() * .5f) * (life - .05f) / trail;
                    var at = p + DragOffset(v, g, FlareDrag, t, out _);
                    emitDelay = ripple + t;
                    float age = (float)j / trail;
                    // thin and dense, so it reads as a streak rather than a haze
                    Emit(at, float3.zero, (.016f + age * .008f) * scale, .05f * scale, 2.8f + R() * 1.2f, smoke, smoke * .92f,
                        .62f - age * .22f, false, 0, .9f, .003f);
                }
            }
            emitDelay = 0;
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
