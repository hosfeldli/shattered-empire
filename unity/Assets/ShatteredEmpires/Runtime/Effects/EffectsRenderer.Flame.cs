using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Flamethrower effects (blight-client 2026-12-14; R47: the rifle squad's flame troopers; visfix 2026-12-19): the jet
    /// and the burning ground it leaves. Map-space positions (x, ground height, z). The jet is a pressurised rod of burning
    /// fuel thrown in an arc that falls onto the target; the stream widens and billows where it lands into rolling
    /// fireballs with flame licking up out of them, dark oily smoke trails off downwind, burning splashes keep burning on
    /// the ground and the target for a couple of seconds, and a small pilot flame flickers at the nozzle. The ground fire
    /// (Blight matches) is low, wide licking flames, embers and a smoke haze over a scorched patch for as long as it burns.
    /// Cost per volley is about the old one's (~90 particles at full effects), scaled by <see cref="Intensity"/>.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 FlameCore = new float3(1f, .93f, .7f), FlameHot = new float3(1f, .62f, .2f), FlameDeep = new float3(.78f, .24f, .05f);

        /// <summary>
        /// One flamer volley: a jet from the nozzle <paramref name="from"/> toward <paramref name="to"/> lasting about
        /// <paramref name="seconds"/>, blooming to <paramref name="halfAngle"/> (radians) at its far end.
        /// </summary>
        public void FlamerJet(float3 from, float3 to, float halfAngle, float seconds = .9f)
        {
            var d = to - from;
            float drop = d.y;
            d.y = 0;
            float len = math.length(d);
            if (len < .05f) return;
            var dir = d / len;
            var side = new float3(dir.z, 0, -dir.x);
            float spread = math.tan(math.clamp(halfAngle, .05f, 1.2f));
            int pulses = Mathf.Max(4, (int)(10 * Intensity));
            // the fuel's flight: it reaches the end of the cone in ~0.38 s on a ballistic arc that lifts a little and falls
            // onto the target (gravity `fall`, the launch climb worked out so the arc lands at the target's height)
            const float flight = .38f, fall = -2.6f;
            float speed = len / flight;
            float climb = (drop - .5f * fall * flight * flight) / flight;
            var launch = dir * speed + new float3(0, climb, 0);
            for (int k = 0; k < pulses; k++)
            {
                float t0 = seconds * k / pulses;
                emitDelay = t0;
                // the pressurised rod: a white-hot string of fuel along the arc
                Emit(from, launch, .013f, .02f, flight, FlameCore, FlameHot, .95f, true, 2.4f, .05f, fall, Streak, default, true);
                // the stream's body: burning globs that ride the arc and swell as they go (slight scatter in the cone)
                for (int j = 0; j < 2; j++)
                {
                    float lateral = (R() - .5f) * spread * .5f;
                    var v = launch * (.95f + R() * .1f) + side * lateral * speed;
                    Emit(from + dir * .03f, v, .02f + R() * .012f, len * (.05f + .04f * R()), flight * (.95f + R() * .15f), FlameCore, FlameHot, .8f, true, 1.8f, .05f, fall);
                }
                // where it lands it widens and billows: rolling fireballs that swell and climb, flame licking up from them
                emitDelay = t0 + flight * .9f;
                {
                    var at = to + side * (R() - .5f) * len * spread * .9f + dir * (R() - .3f) * .15f;
                    var roll = dir * (.2f + R() * .2f) + side * (R() - .5f) * .3f + new float3(0, .22f + R() * .22f, 0);
                    Emit(at + new float3(0, .03f, 0), roll, .045f + R() * .03f, .16f + R() * .12f, .45f + R() * .3f, FlameHot, FlameDeep, .8f, true, 1.5f, 2.2f, .3f);
                    EmitFlipbook(at, new float3(Wind.x * .05f, .14f, Wind.z * .05f), .06f + R() * .05f, .04f, .35f + R() * .25f, FlameCore, FlameDeep, .85f, .7f, .5f, .05f);
                }
                // dark, oily smoke trailing off the billow and the top of the stream, downwind
                if (k % 2 == 0)
                {
                    var p = math.lerp(from, to, .6f + R() * .4f) + new float3(0, .12f + R() * .06f, 0);
                    float g = R() * .04f;
                    Emit(p, Wind * .1f + dir * .1f + new float3(0, .2f + R() * .1f, 0), .05f + len * .04f, .3f + len * .15f, 1.6f + R() * .8f,
                        new float3(.07f + g, .065f + g, .06f + g), new float3(.30f, .29f, .27f), .36f, false, 0, .55f, .07f);
                }
                // sparks and burning drips thrown off the stream
                emitDelay = t0 + flight * (.3f + R() * .5f);
                if (R() < .5f)
                {
                    var sp = from + dir * len * (.3f + R() * .6f) + new float3(0, .05f, 0);
                    Emit(sp, dir * .3f + new float3((R() - .5f) * .3f, .1f + R() * .3f, (R() - .5f) * .3f), .005f, 0, .5f + R() * .4f,
                        new float3(1f, .75f, .3f), new float3(.9f, .3f, .06f), 1f, true, 2.4f, .5f, -1.2f, Streak, default, true);
                }
                // the nozzle flash
                emitDelay = t0;
                Emit(from, dir * .2f, .035f, .025f, .1f, FlameCore, FlameHot, .55f, true, 2f, 1f, 0);
            }
            // the pilot flame: a small flame flickering at the nozzle through the volley and a moment after it
            for (int k = 0; k < 5; k++)
            {
                emitDelay = (seconds + .7f) * k / 5f;
                EmitFlipbook(from + new float3(0, .004f, 0), dir * .04f + new float3(0, .03f, 0), .016f, 0, .3f, FlameCore, FlameHot, .85f, .6f, .5f, .02f);
            }
            // burning splashes: fuel that lands keeps burning on the ground and the target for 2-3 s
            int splashes = 2 + (int)(2 * Intensity);
            for (int s = 0; s < splashes; s++)
            {
                var at = to + side * (R() - .5f) * len * spread * 1.1f + dir * (R() - .4f) * .3f;
                if (s > 0) at.y = GroundOr(at);   // the first one burns on the target itself
                float start = flight + R() * seconds * .8f;
                for (int q = 0; q < 4; q++)
                {
                    emitDelay = start + q * (.5f + R() * .2f);
                    float fade = 1f - q * .18f;
                    EmitFlipbook(at + new float3((R() - .5f) * .03f, 0, (R() - .5f) * .03f), new float3(Wind.x * .03f, .06f, Wind.z * .03f),
                        (.028f + R() * .022f) * fade, .01f, .55f + R() * .25f, FlameCore, FlameHot, .8f, .5f, .5f, .02f);
                }
            }
            emitDelay = 0;
            if (R() < .35f) Scorch(new float3(to.x, GroundOr(to), to.z), .12f + len * spread * .25f);   // bounded: the decal ring is shared with craters
            // the air over the stream shimmers with heat
            Distortion(math.lerp(from, to, .55f) + new float3(0, .08f, 0), len * .45f, seconds + .3f, .3f);
        }

        /// <summary>A patch of ground catching fire: a flare and a scorch mark (the burning itself is <see cref="BurningGround"/>).</summary>
        public void Ignite(float3 p, float radius)
        {
            float y = GroundOr(p);
            var at = new float3(p.x, y, p.z);
            Scorch(at, radius * .9f);
            for (int k = 0; k < 4; k++)
            {
                var o = new float3(R() - .5f, 0, R() - .5f) * radius;
                Emit(at + o + new float3(0, .03f, 0), new float3(0, .2f, 0), radius * .3f, radius * .5f, .35f, FlameCore, FlameHot, .6f, true, 2f, 1.5f, .1f);
            }
        }

        /// <summary>
        /// Ground that is still burning (call a few times a second per burning patch): low, wide tongues of flame over the
        /// patch, embers, and a drifting smoke haze. <paramref name="strength"/> 0..1 fades it out as the fire dies.
        /// </summary>
        public void BurningGround(float3 p, float radius, float strength)
        {
            float y = GroundOr(p);
            int n = Mathf.Max(1, (int)((2 + radius * 4f) * strength * Intensity));
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, r = radius * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, y, p.z + math.sin(a) * r);
                at.y = GroundAt != null ? GroundAt(at.x, at.z) : y;
                float s = (.035f + R() * .035f) * (.6f + .4f * strength);
                // a licking tongue and a small glowing coal at its root (2026-12-19: was a wide glow puff, an orange wash)
                EmitFlipbook(at, new float3(Wind.x * .04f, .1f + R() * .08f, Wind.z * .04f), s * 1.25f, -.01f, .32f + R() * .25f, FlameCore, FlameDeep, .8f, .3f, .5f, .02f);
                Emit(at + new float3(0, .006f, 0), new float3(0, .01f, 0), s * .3f, 0, .4f + R() * .3f, new float3(1f, .55f, .16f), new float3(.55f, .1f, .02f), .7f, true, 1.2f, 2f, 0);
            }
            if (R() < .5f * strength)
            {
                var ev = new float3(R() - .5f, 1f + R(), R() - .5f) * .25f;
                Emit(new float3(p.x, y + .03f, p.z), ev, .003f, 0, 1f + R(), new float3(1f, .6f, .2f), new float3(.8f, .2f, .05f), 1f, true, 2f, .3f, .2f, Streak, default, true);
            }
            // heat shimmer over a strong patch
            if (strength > .5f && R() < .06f) Distortion(new float3(p.x, y + .2f, p.z), radius * 1.2f, .5f, .25f * strength);
            if (R() < .35f * strength)
            {
                float g = R() * .05f;
                Emit(new float3(p.x + (R() - .5f) * radius, y + .12f, p.z + (R() - .5f) * radius), Wind * .08f + new float3(0, .12f, 0), radius * .35f, radius * .9f, 2f + R(),
                    new float3(.12f + g, .11f + g, .1f + g), new float3(.38f, .37f, .35f), .2f, false, 0, .4f, .05f);
            }
        }
    }
}
