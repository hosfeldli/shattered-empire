using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// airflight (2026-12-29, user: "I also don't see any explosions for the sam site missiles"). Since aircombat every AA weapon
    /// fires a guided missile (server weapons.js: the AA Battery's 'airburst' became 'SAM missiles' with airburst off, so no
    /// 'flak' event any more), and the only thing drawn where a missile met its aircraft was <see cref="AAMissileBurst"/>: a
    /// .09 s pop a few pixels wide and six sparks, gone before the eye found it. An aircraft shot down simply vanished (the
    /// 'kill' event drew nothing for aircraft). Now:
    /// - a missile that reaches its aircraft bursts as a real proximity airburst (<see cref="AirDetonation"/>): the shared
    ///   blast path (<see cref="Detonate"/>, air: the white-hot flash, the pooled light pulse that lights the ground below,
    ///   fragment streaks and the sun-lit six-way smoke that drifts with the wind for ~10 s) plus a short orange warhead core and a
    ///   ring of fragment streaks, each held to a minimum size on screen so it reads at middle zoom;
    /// - one that kills the aircraft (<see cref="AircraftShotDown"/>): a bigger fuel fireball in the air, debris thrown out
    ///   along the aircraft's motion, and the burning wreck falling on a ballistic arc trailing fire and black smoke until it hits
    ///   the ground and bursts there;
    /// - a missile that misses or is fooled by flares or chaff self-destructs among the decoys with a small pale puff
    ///   (<see cref="AAMissileFizzle"/>, held to a minimum size).
    /// Bounded: at most <see cref="FallCap"/> wrecks falling at once (the oldest is finished early), a few particles each a frame,
    /// fewer at the lower effects tiers (<see cref="Intensity"/>). No allocation. -perf-off airblast: the old pop, no shoot-down.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>A missile's proximity burst at map point p: warhead size d (map units), scale the camera's distance factor.</summary>
        public void AirDetonation(float3 p, float d, float scale, bool kill)
        {
            var c = kill ? new Calibre(d, .9f, 0f, 1.3f, .85f, 1.4f, BlastKind.Vehicle) : new Calibre(d, .25f, 0f, .8f, .62f, .8f, BlastKind.Missile);
            Detonate(p, c, 2, true);
            // the warhead's core: a hot orange ball gone in a quarter of a second, and a ring of fragment streaks
            float core = math.max(d * .45f, PixelWorld(kill ? 14f : 10f));
            Emit(p, float3.zero, core, core * 2.4f, kill ? .32f : .22f, new float3(1f, .9f, .62f), new float3(1f, .42f, .1f), 1f, true, 2.6f);
            int frags = Intensity >= .5f ? (kill ? 16 : 10) : (kill ? 9 : 6);
            float fw = math.max(.006f, PixelWorld(1.6f));
            for (int k = 0; k < frags; k++)
                Emit(p, RandDir() * (1.2f + R() * 1.1f) * math.max(1f, math.min(scale, 2.5f)) * (kill ? 1.2f : 1f), fw, 0, .22f + R() * .18f,
                    new float3(1f, .9f, .6f), new float3(1f, .45f, .12f), 1f, true, 2.2f, 1.2f, -.8f, Streak, default, true);
            // a dark puff that holds its shape a moment at the burst point, readable from the command view
            float puff = math.max(d * .7f, PixelWorld(18f));
            EmitBlast(p, Wind * .03f + new float3(0, .008f, 0), puff, puff * .4f, 4.5f + R() * 2f, new float3(.1f, .09f, .085f), new float3(.34f, .33f, .33f),
                .85f, kill ? 1.6f : .9f, 1.2f, .004f, 14f + R() * 6f, false, .5f, -1e6f);
            FlashLight(p, kill ? 2.6f : 2f, (kill ? 1.6f : 1.1f) + math.min(scale, 3f) * .35f, 0f, kill ? .22f : .15f);
        }

        // ---- the falling wreck ----------------------------------------------------------------------------------------
        struct FallingWreck { public float3 P, V; public float Age, Size, Trail, Floor; }
        const int FallCap = 16;
        readonly FallingWreck[] falls = new FallingWreck[FallCap];
        int fallCount;
        /// <summary>Diagnostics (captures): aircraft shot down and drawn falling since start.</summary>
        public int AirKillsDrawn;
        /// <summary>Diagnostics: burning wrecks falling now.</summary>
        public int FallsLive => fallCount;

        /// <summary>
        /// An aircraft destroyed in the air at map point p, flying along <paramref name="velocity"/> (map units/s): the fireball,
        /// debris and its burning wreck falling to the ground. <paramref name="size"/>: the airframe's length (map units).
        /// </summary>
        public void AircraftShotDown(float3 p, float3 velocity, float size, float scale)
        {
            AirKillsDrawn++;
            AirDetonation(p, math.clamp(size * .9f, .35f, .8f), scale, true);
            float floor = GroundOr(p);
            int chunks = Intensity >= .5f ? 10 : 5;
            for (int k = 0; k < chunks; k++)
            {
                var v = velocity * (.35f + R() * .4f) + RandDir() * (.6f + R() * .7f);
                float g = .14f + R() * .12f;
                EmitDebris(p, v, (.01f + R() * .016f) * math.max(1f, size * 2f), 2.4f + R() * 1.5f, new float3(g, g * .95f, g * .9f), floor, -3.2f);
            }
            if (fallCount >= falls.Length) { Land(ref falls[0]); falls[0] = falls[--fallCount]; }
            falls[fallCount++] = new FallingWreck { P = p, V = velocity * .55f + new float3(0, .3f, 0), Size = math.max(.12f, size * .5f), Floor = floor };
        }

        void UpdateFalls(float dt)
        {
            if (dt <= 0f) return;
            for (int i = 0; i < fallCount; i++)
            {
                ref var w = ref falls[i];
                w.Age += dt;
                w.V.y -= 3.4f * dt;
                float drag = math.exp(-.35f * dt);
                w.V.x *= drag; w.V.z *= drag;
                var step = w.V * dt;
                w.P += step;
                w.Floor = GroundOr(w.P);
                if (w.P.y <= w.Floor + .02f || w.Age > 12f) { Land(ref w); falls[i--] = falls[--fallCount]; continue; }
                // the burning airframe: a hot flicker at its heart and the fire streaming back off it
                float s = w.Size, fire = math.max(s * .55f, PixelWorld(7f));
                var back = math.normalizesafe(-w.V, new float3(0, 1, 0));
                Emit(w.P, float3.zero, fire, fire * .6f, .09f, new float3(1f, .85f, .5f), new float3(1f, .4f, .1f), 1f, true, 2.4f);
                Emit(w.P + back * s * .2f, back * .25f + new float3(0, .1f, 0), fire * .8f, fire * 1.4f, .3f + R() * .15f, new float3(1f, .62f, .22f), new float3(.6f, .16f, .04f), .85f, true, 1.8f, 1.5f, .2f, Flame);
                // black smoke laid by distance travelled (the trail of a falling aircraft)
                w.Trail += math.length(step);
                float spacing = math.max(s * (Intensity >= .9f ? .75f : Intensity >= .5f ? 1.1f : 1.8f), .05f);   // (a thinner trail: the first pass smothered the base)
                int budget = 3;
                while (w.Trail >= spacing && budget-- > 0)
                {
                    w.Trail -= spacing;
                    var at = w.P + back * w.Trail;
                    float g = .06f + R() * .05f;
                    EmitBlast(at, Wind * .05f + new float3(0, .02f, 0), math.max(s * .8f, PixelWorld(8f)), s * .5f, 3f + R() * 1.5f,
                        new float3(g, g * .95f, g * .9f), new float3(.3f, .29f, .29f), .6f, .15f, 1.4f, .006f, 18f + R() * 10f, false, .5f, w.Floor);
                }
                if (w.Trail > spacing * 3f) w.Trail = 0f;
            }
        }

        // the wreck hits the ground: a burst of burning fuel where it lands
        void Land(ref FallingWreck w)
        {
            var at = new float3(w.P.x, w.Floor, w.P.z);
            Detonate(at, new Calibre(math.clamp(w.Size * 1.3f, .3f, .6f), .9f, .6f, 1.1f, .8f, 1.2f, BlastKind.Vehicle), 2, false);
        }
    }
}
