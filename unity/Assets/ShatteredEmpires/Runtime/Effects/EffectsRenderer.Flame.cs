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
    /// flame2 (2026-12-20): the flames are the simulated-fire flipbook (FlameAtlas); simulated tongues roll along the stream,
    /// burning drips fall out of it and catch where they land, fuel splatters off the target, a brief heat light flickers on
    /// the target, and the stream and its fire grow with the camera distance so a volley still reads at operational zoom.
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
            // flame2 (2026-12-20): readable when zoomed out: the stream and its fire grow with the camera distance (not
            // their count), so at operational zoom a volley still reads as a jet of fire rather than a few orange pixels
            float zs = 1f + 1.3f * math.saturate((ViewDistance - 12f) / 50f);
            bool near = ViewDistance < 32f;
            int pulses = Mathf.Max(4, (int)(10 * Intensity));
            // the fuel's flight: it reaches the end of the cone in ~0.38 s on a ballistic arc that lifts a little and falls
            // onto the target (gravity `fall`, the launch climb worked out so the arc lands at the target's height)
            const float flight = .38f, fall = -2.6f;
            float speed = len / flight;
            float climb = (drop - .5f * fall * flight * flight) / flight;
            var launch = dir * speed + new float3(0, climb, 0);
            float groundTo = GroundOr(to);
            for (int k = 0; k < pulses; k++)
            {
                float t0 = seconds * k / pulses;
                emitDelay = t0;
                // the pressurised rod: a white-hot string of fuel along the arc (the stream's bright core)
                Emit(from, launch, .02f * zs, .03f * zs, flight, FlameCore, FlameHot, .95f, true, 2.6f, .05f, fall, Streak, default, true);
                // burning globs riding the arc and swelling as it goes (slight scatter in the cone)
                for (int j = 0; j < 2; j++)
                {
                    float lateral = (R() - .5f) * spread * .5f;
                    var v = launch * (.95f + R() * .1f) + side * lateral * speed;
                    // flame2: the first glob additive (the white-hot core), the second alpha-blended orange so the stream's body reads
                    // as fire over bright daytime ground (additive alone washed out to pale puffs there)
                    if (j == 0) Emit(from + dir * .03f, v, (.03f + R() * .015f) * zs, len * (.08f + .06f * R()) * zs, flight * (.95f + R() * .15f), FlameCore, FlameHot, .8f, true, 1.8f, .05f, fall);
                    else Emit(from + dir * .05f, v, (.035f + R() * .015f) * zs, len * (.1f + .07f * R()) * zs, flight * (1f + R() * .15f), FlameHot, FlameDeep, .85f, false, 1.2f, .05f, fall);
                }
                // rolling flame billows along the stream: simulated-fire tongues born a third of the way out, riding the arc
                // and growing as the fuel spreads and burns (the stream reads as fire, not a tracer)
                emitDelay = t0 + flight * (.25f + R() * .15f);
                {
                    float u0 = .3f + R() * .15f;
                    var p0 = from + launch * flight * u0 + new float3(0, .5f * fall * (flight * u0) * (flight * u0), 0);
                    var v0 = launch + new float3(0, fall * flight * u0, 0) + side * (R() - .5f) * spread * speed * .4f;
                    EmitFlipbook(p0, v0 * .92f, (.06f + R() * .03f) * zs, (.26f + R() * .14f) * len * zs, flight * (1f - u0) * 1.1f, FlameCore, FlameHot, .95f, .9f, .15f, fall * .8f);
                }
                // where it lands it widens and billows: rolling fireballs that swell and climb, flame licking up from them
                emitDelay = t0 + flight * .9f;
                {
                    var at = to + side * (R() - .5f) * len * spread * .9f + dir * (R() - .3f) * .15f;
                    var roll = dir * (.2f + R() * .2f) + side * (R() - .5f) * .3f + new float3(0, .22f + R() * .22f, 0);
                    Emit(at + new float3(0, .03f, 0), roll, (.055f + R() * .03f) * zs, (.18f + R() * .12f) * zs, .4f + R() * .25f, FlameHot, FlameDeep, .7f, true, 1.4f, 2.2f, .3f);
                    EmitFlipbook(at, roll * .5f + new float3(Wind.x * .05f, .1f, Wind.z * .05f), (.1f + R() * .07f) * zs, .05f * zs, .4f + R() * .3f, FlameCore, FlameDeep, .85f, .8f, .5f, .08f);
                }
                // dark, oily smoke boiling off the end of the stream and drifting downwind (alpha ring: it can be dark)
                if (k % 2 == 0)
                {
                    emitDelay = t0 + flight + R() * .2f;
                    var p = to + dir * (R() - .4f) * .25f + side * (R() - .5f) * len * spread * .6f + new float3(0, .14f + R() * .08f, 0);
                    float g = R() * .035f;
                    Emit(p, Wind * .12f + dir * .06f + new float3(0, .22f + R() * .12f, 0), (.06f + len * .035f) * zs, (.28f + len * .14f) * zs, 1.8f + R() * 1f,
                        new float3(.055f + g, .05f + g, .047f + g), new float3(.27f, .26f, .25f), .42f, false, 0, .5f, .08f);
                }
                // sparks thrown off the stream
                emitDelay = t0 + flight * (.3f + R() * .5f);
                if (R() < .5f)
                {
                    var sp = from + dir * len * (.3f + R() * .6f) + new float3(0, .05f, 0);
                    Emit(sp, dir * .3f + new float3((R() - .5f) * .3f, .1f + R() * .3f, (R() - .5f) * .3f), .005f, 0, .5f + R() * .4f,
                        new float3(1f, .75f, .3f), new float3(.9f, .3f, .06f), 1f, true, 2.4f, .5f, -1.2f, Streak, default, true);
                }
                // burning drips: fuel falling out of the stream (a short bright streak) and catching where it lands
                if (near && R() < .4f)
                {
                    float u = .35f + R() * .5f, tu = flight * u;
                    var dp = from + launch * tu + new float3(0, .5f * fall * tu * tu, 0);
                    float floor = GroundOr(dp), h = math.max(.01f, dp.y - floor), tf = math.sqrt(2f * h / 3.2f);
                    emitDelay = t0 + tu;
                    Emit(dp, dir * .25f + new float3(0, -.05f, 0), .006f, 0, tf, new float3(1f, .8f, .4f), new float3(1f, .45f, .1f), .95f, true, 2.2f, .2f, -3.2f, Streak, default, true);
                    emitDelay = t0 + tu + tf;
                    var lp = new float3(dp.x + dir.x * .25f * tf, floor, dp.z + dir.z * .25f * tf);
                    EmitFlipbook(lp, new float3(Wind.x * .03f, .05f, Wind.z * .03f), .018f + R() * .012f, .006f, .5f + R() * .5f, FlameHot, FlameDeep, .8f, .45f, .5f, .02f);
                }
                // the nozzle flash
                emitDelay = t0;
                Emit(from, dir * .2f, .035f * zs, .025f, .1f, FlameCore, FlameHot, .55f, true, 2f, 1f, 0);
            }
            // the impact: fuel splattering off the target in burning droplets that arc out and fall, and a brief heat glow
            // lighting the target and the trooper (a pooled flash light; no glow decal on the ground)
            emitDelay = flight;
            for (int s = 0; s < (near ? 6 : 2); s++)
            {
                var v = dir * (.25f + R() * .45f) + side * (R() - .5f) * .9f + new float3(0, .35f + R() * .45f, 0);
                Emit(to + new float3(0, .04f, 0), v, .007f, 0, .45f + R() * .3f, new float3(1f, .78f, .35f), new float3(.95f, .32f, .06f), 1f, true, 2.2f, .6f, -2.6f, Streak, default, true);
            }
            emitDelay = 0;
            FlashLight(new float3(to.x, groundTo, to.z), .45f, .4f, .1f);   // local: it lights the target, not the field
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
                        (.03f + R() * .024f) * fade * zs, .01f, .55f + R() * .25f, FlameCore, FlameHot, .8f, .5f, .5f, .02f);
                }
                // a thin dark wisp off the burning splash as it dies (only near: smoke stays where fire is)
                if (near && R() < .5f)
                {
                    emitDelay = start + 1.2f + R() * .6f;
                    Emit(at + new float3(0, .08f, 0), Wind * .08f + new float3(0, .14f, 0), .04f, .16f, 1.6f + R() * .8f,
                        new float3(.10f, .095f, .09f), new float3(.34f, .33f, .32f), .22f, false, 0, .5f, .05f);
                }
            }
            emitDelay = 0;
            if (R() < .35f) Scorch(new float3(to.x, groundTo, to.z), .12f + len * spread * .25f);   // bounded: the decal ring is shared with craters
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
