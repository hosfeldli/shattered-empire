using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, user: "have a horrifying death animation for infantry that are on fire when they die"): the
    /// flames on a man dying burning (UnitRenderer.BurnDeath.cs calls <see cref="BurningMan"/> for every burning body near the
    /// view, every frame). While he is up he is engulfed: flame volumes stacked up his height, leaning back from the way he
    /// runs, licks tearing off his arms, a dense stream of sparks and a dark greasy smoke thread. Once he is down the flames
    /// run along the body, shrink and gutter over ~9 s into a smouldering thread with now and then an ember. His heat lights
    /// the ground and anything round him (a flame spot: the ground glow and a fire light candidate) and feeds the fire-crackle
    /// bed (<see cref="NearestFire"/>).
    /// Bounded: emission is a rate per body (frame-rate independent), a per-0.1 s budget of <see cref="BurnBudget"/> bodies
    /// spends the full volumes and the rest draw one, the Low tier (Intensity &lt; .4) draws a single volume and no smoke. All
    /// particles in the shared rings; nothing per man.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int BurnBudget = 14;
        int burnLeft = BurnBudget;
        float burnBudgetAt;
        float3 burnBodyAt; float burnBodyClock = -100f;

        /// <summary>
        /// One burning body this frame. <paramref name="at"/>: his chest (map units); <paramref name="life"/>: seconds since he
        /// fell burning; <paramref name="upright"/>: 1 standing .. 0 lying; <paramref name="charK"/>: how charred he is 0..1;
        /// <paramref name="heading"/>: his facing (map yaw: x = sin, z = cos).
        /// </summary>
        public void BurningMan(float3 at, float life, float upright, float charK, float heading)
        {
            if (PerfFlags.OffBurnDeath || life < 0f) return;
            float dt = Mathf.Min(Time.deltaTime, .1f);
            // how hard he burns: engulfed for the first seconds, guttering after ~4.5 s, a smoulder by ~9
            float burn = 1f - math.smoothstep(4.5f, 9f, life);
            float flare = 1f + .35f * math.saturate(1f - life / .8f);   // the fuel catching all at once
            if (fxClock - burnBudgetAt > .1f || fxClock < burnBudgetAt) { burnBudgetAt = fxClock; burnLeft = (int)(BurnBudget * math.max(.5f, Intensity)); }
            bool full = burnLeft-- > 0 && Intensity >= .4f;
            bool close = ViewDistance < 30f;
            float groundY = GroundOr(at);
            var fwd = new float3(math.sin(heading), 0f, math.cos(heading));
            burnBodyAt = at; burnBodyClock = fxClock;

            // heat on the ground round him (renewed in place while he burns)
            if (burn > .15f && R() < dt * 8f) FlameSpot(new float3(at.x, groundY, at.z), .06f + .05f * burn, .35f);

            // the flames: ~14 a second while he burns hard, fewer as it gutters
            float rate = (full ? 15f : 7f) * (.25f + .75f * burn);
            if (R() < dt * rate && burn > .02f)
            {
                // standing: up his height (feet to above the head); lying: along the body, head to heels
                float h = .11f * upright;
                float along = (R() - .5f) * .1f * (1f - upright);
                var root = new float3(at.x, groundY + .004f, at.z) + fwd * along;
                float rise = R();
                root.y += h * rise * .75f;
                // a running man's flames stream back from him
                var lean = new float3(Wind.x * .05f, .06f + R() * .05f, Wind.z * .05f) - fwd * .06f * upright;
                float s = (.05f + .03f * R()) * (.55f + .45f * burn) * flare * (upright > .5f ? 1f : .85f);
                FlameVolume(root, s, .6f + .4f * burn, lean, .3f + R() * .22f, close, .9f);
                // a second tongue at the head and shoulders while he is up, a lick off a flailing arm
                if (full && upright > .3f && R() < .6f)
                {
                    var side = new float3(fwd.z, 0f, -fwd.x) * ((R() - .5f) * .05f);
                    EmitFlipbook(new float3(at.x, groundY + h * (.7f + .3f * R()), at.z) + side, lean * 1.4f + new float3(0, .08f, 0),
                        s * (.6f + .3f * R()), s * .2f, .22f + R() * .14f, FlameCore, FlameHot, .8f, .75f, .5f, .1f);
                }
            }
            // sparks and burning scraps thrown off him
            if (R() < dt * (close ? 10f : 5f) * (.2f + .8f * burn))
            {
                var ev = new float3((R() - .5f) * .35f, .35f + R() * .45f, (R() - .5f) * .35f) + Wind * .25f;
                Emit(at + new float3((R() - .5f) * .03f, 0, (R() - .5f) * .03f), ev, .0035f + R() * .002f, 0, .6f + R() * .9f,
                    new float3(1f, .7f, .28f), new float3(.85f, .22f, .04f), 1f, true, 2.2f, .7f, .1f, Streak, default, true);
            }
            // greasy dark smoke: thin while he burns, a grey thread off the charred body after
            if (Intensity >= .4f && R() < dt * (full ? 4f : 2f))
            {
                float g = R() * .03f;
                var top = new float3(at.x, groundY + .06f + .09f * upright, at.z);
                var v = Wind * .08f + new float3((R() - .5f) * .03f, .12f + R() * .08f, (R() - .5f) * .03f);
                float a = .2f * (.35f + .65f * burn);
                if (full && Intensity >= .7f && !PerfFlags.OffExplosionFx)
                    EmitBlast(top, v, .05f + .03f * R(), .08f, 1.6f + R(), FlameSootFoot * .7f + g, FlameSootTop * .8f + g, a, .3f * burn, .45f, .05f,
                        24f + R() * 10f, false, .5f, groundY - .05f);
                else
                    Emit(top, v, .04f, .07f, 1.4f + R(), FlameSootFoot + g, FlameSootTop + g, a * .8f, false, 0, .45f, .05f);
            }
            // the smoulder after: a lingering ember on the black body now and then
            if (burn < .5f && life < 14f && R() < dt * 1.5f)
                Emit(new float3(at.x, groundY + .01f, at.z) + fwd * ((R() - .5f) * .08f), new float3(0, .02f, 0), .006f, -.002f, .5f + R() * .4f,
                    new float3(1f, .45f, .1f), new float3(.6f, .1f, .02f), .9f, true, 1.6f, 1f, 0f);
        }
    }
}
