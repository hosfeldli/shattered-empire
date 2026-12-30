using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/buildingfire rework (2026-12-29; the research report's flamethrower rows; the review: "a big orange haze plus an orange
    /// wash on the ground and small teardrop candle shells"; the user dislikes coloured ground washes): the flamethrower jet as a
    /// torn stream with no haze.
    ///   * The stream: fire-ribbon segments re-laid along the fuel's arc through the volley (Billboard kind 4) whose tear noise
    ///     rides down the stream at the fuel's own speed, continuous from one segment into the next (<see cref="EmitRibbon"/>:
    ///     its place along the stream and the speed in the particle's spare spin fields; Billboard's flow mode), never rising; a
    ///     narrow white-hot core over its first half; past two thirds it tears into separate pieces that the air brakes.
    ///   * Gone: the additive halo over the stream, the heat shimmer, the flash light, the ground glow under it, the teardrop
    ///     flames along it, at the nozzle and where it lands. Its light is the fire light map's (FlameSpot).
    ///   * Where it lands: a short fire on the splash line (EffectsRenderer.FlameGround.cs AddLanding: a low band .3-.8 long across
    ///     the jet, as wide as the fan, plus 2-4 small flames living 2-6 s), a char decal where it first lands, fuel splattering
    ///     off the target, dark oily smoke boiling off it.
    /// -perf-off flamejet2: the jet as fb/flames left it (FlamerJet).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        void FlamerJet2(float3 from, float3 to, float halfAngle, float seconds, bool lead, float maxReach, float bulk)
        {
            var d = to - from;
            d.y = 0;
            float len = math.length(d);
            if (len < .05f) return;
            var dir = d / len;
            if (maxReach > .1f && len > maxReach)
            {
                float lift = to.y - GroundOr(to);
                to = from + dir * maxReach;
                to.y = GroundOr(to) + math.clamp(lift, 0f, .1f);
                len = maxReach;
            }
            float drop = to.y - from.y;
            if (lead && !JetDetail()) lead = false;
            var side = new float3(dir.z, 0, -dir.x);
            float spread = math.tan(math.clamp(halfAngle, .05f, 1.2f));
            float zs = 1f + 1.3f * math.saturate((ViewDistance - 12f) / 50f);
            bool near = ViewDistance < 32f, far = ViewDistance > 45f;
            const float flight = .38f, fall = -2.6f;
            float speed = len / flight;
            float climb = (drop - .5f * fall * flight * flight) / flight;
            var launch = dir * speed + new float3(0, climb, 0);
            float groundTo = GroundOr(to);
            float endW = math.clamp(len * spread * .2f, .06f, .2f);
            // (rework8 review: by night the stream's end went a pale peach, near white: the night grade desaturates and cools the
            // whole frame) deeper orange toward the end and at night, so it stays fire-coloured; the core only near the nozzle
            float gloom = math.saturate(UnityEngine.Shader.GetGlobalVector(BurnFrontLightId).w);
            // ---- the stream
            const int segs = 6;
            float step = far ? .1f : .075f;
            int laps = Mathf.Max(4, (int)(seconds / step * math.max(.6f, Intensity)));
            float lapStep = seconds / laps;
            float wob = R() * 6.28f, wob2 = R() * 6.28f;
            float arcLen = math.length(new float2(len, drop)) * 1.03f;
            for (int k = 0; k < laps; k++)
            {
                float t0 = k * lapStep;
                float reach = math.saturate((t0 + lapStep) / flight);
                float tail = math.saturate((seconds - t0) / (flight * .8f));
                float sway = (math.sin(wob + t0 * 9f) * .1f + math.sin(wob2 + t0 * 15.7f) * .05f) * spread;
                float heave = math.sin(wob2 + t0 * 7.3f) * .025f;
                for (int i = 0; i < segs; i++)
                {
                    float u0 = reach * i / segs, u1 = reach * (i + 1) / segs;
                    var a = ArcPoint(from, launch, fall, flight * u0) + side * (sway * len * u0) + new float3(0, heave * len * u0 * u0, 0);
                    var b = ArcPoint(from, launch, fall, flight * u1) + side * (sway * len * u1) + new float3(0, heave * len * u1 * u1, 0);
                    var mid = (a + b) * .5f;
                    var axis = (b - a) * 1.5f;
                    if (i == segs - 1) mid -= (b - a) * .25f;   // the last segment ends where the stream does
                    float um = (u0 + u1) * .5f;
                    float width = (.014f + .06f * um + endW * .9f * math.pow(um, 1.6f)) * bulk * zs * (.55f + .45f * tail);
                    float breakUp = 1f - .85f * math.smoothstep(.55f, 1f, um);   // the end is torn pieces, not a blunt tube (rework8: the overlapping laps piled into one soft bright ball)
                    // its place along the stream and the fuel's speed, in this segment's half-lengths
                    float half = math.max(math.length(axis) * .5f, 1e-3f);
                    emitDelay = t0;
                    var c0 = NightSat(math.lerp(math.lerp(FlameHot, FlameCore, (1f - um) * .35f * (1f - .6f * gloom)), FlameDeep, math.saturate(um * 1.4f - .6f) * .45f + .22f * gloom), gloom);
                    EmitRibbon(mid, new float3(0, .015f * um, 0), width, width * .5f * um, lapStep * 2.6f, c0, FlameDeep,
                        .92f * breakUp, false, .45f, um * arcLen / half, speed / half, axis, 0f, i == segs - 1);
                    // a soft hot core near the nozzle only (a full-length bright streak read as a laser beam)
                    if (um < .32f && (lead || (k & 1) == 0))
                        Emit(mid, float3.zero, width * .5f, 0, lapStep * 2.2f, FlameCore, FlameHot, .3f * (1f - um / .32f), true, 1.1f, 0, 0, Streak, axis * .8f);
                }
                // torn pieces: past two thirds the fuel breaks off the stream in tufts the air brakes hard (never far past its end)
                if ((k & (lead ? 1 : 3)) == 0)
                {
                    float u = .62f + R() * .33f;
                    emitDelay = t0 + flight * u;
                    var p0 = ArcPoint(from, launch, fall, flight * u) + side * (sway * len * u + (R() - .5f) * endW * .8f);
                    float room = math.max(0f, len * (1f - u));
                    var v0 = dir * math.min(speed * .2f * (1f - u), room * 3f) + side * (R() - .5f) * .12f + new float3(Wind.x * .04f, .03f + R() * .04f, Wind.z * .04f);
                    float s = (.035f + endW * .55f * u) * bulk * zs * (.8f + R() * .4f);
                    float half = s * 1.2f;
                    EmitRibbon(p0, v0, s, s * .9f, .28f + R() * .14f, NightSat(math.lerp(FlameHot, FlameDeep, .3f + .25f * gloom), gloom), FlameDeep, .76f, false, .35f, R() * 20f, speed * .15f / half, dir * s * 2.4f, 3.2f, true);
                    // and black smoke curling off the burning fuel as it goes (a real stream sheds it all along its last half)
                    if (lead && near && (k & 1) == 0)
                        FireSmoke6(p0 + new float3(0, s * .6f, 0), v0 * .5f + new float3(Wind.x * .06f, .12f + R() * .06f, Wind.z * .06f), s * .6f, s * 1.6f, 1.4f + R() * .8f,
                            new float3(.05f, .045f, .04f), new float3(.2f, .19f, .18f), .35f, .45f, .05f, .2f, groundTo);
                }
            }
            // the nozzle flash (no teardrop pilot flames)
            emitDelay = 0;
            Emit(from, dir * .2f, .04f * zs, .03f, .12f, FlameCore, FlameHot, .45f, true, 1.8f, 1f, 0);
            if (!lead) return;

            var foot = new float3(to.x, groundTo, to.z);
            FlameSpot(foot, (.08f + endW * .6f) * bulk * zs, seconds + flight + 1.4f);   // its light: the fire light map
            // the fire on the splash line, as wide as the fan where it lands
            if (BodiesOn && AddLanding(foot, dir, math.clamp(endW * 3.4f * bulk, .3f, .8f), seconds + flight + 2f + 2.5f * R())) Scorch(foot, .12f + len * spread * .25f);
            else if (R() < .2f) Scorch(foot, .12f + len * spread * .25f);   // bounded: the decal ring is shared with craters
            int pulses = Mathf.Max(3, (int)(6 * Intensity));
            for (int k = 0; k < pulses; k++)
            {
                float t0 = seconds * k / pulses;
                // dark, oily smoke boiling off where it lands, drifting downwind (a dull belly, no orange billow)
                if (k % 2 == 0)
                {
                    emitDelay = t0 + flight + R() * .2f;
                    var p = to + dir * (R() - .8f) * .2f + side * (R() - .5f) * endW + new float3(0, .1f + R() * .06f, 0);
                    float gs = R() * .03f, ss = (.07f + endW * .5f) * zs;
                    FireSmoke6(p, Wind * .09f + new float3((R() - .5f) * .04f, .18f + R() * .1f, (R() - .5f) * .04f), ss * .7f, ss * 1.2f, 1.8f + R() * 1.2f,
                        new float3(.04f + gs, .037f + gs, .034f + gs), new float3(.17f, .16f, .15f), .4f, .45f, .06f, .2f, groundTo);   // black, barely lit from below (no orange billow)
                }
                // sparks thrown off the stream
                emitDelay = t0 + flight * (.3f + R() * .5f);
                if (R() < .4f)
                {
                    var sp = from + dir * len * (.3f + R() * .6f) + new float3(0, .05f, 0);
                    Emit(sp, dir * .3f + new float3((R() - .5f) * .3f, .1f + R() * .3f, (R() - .5f) * .3f), .005f, 0, .5f + R() * .4f,
                        new float3(1f, .75f, .3f), new float3(.9f, .3f, .06f), 1f, true, 2.4f, .5f, -1.2f, Streak, default, true);
                }
                // burning drips falling out of the stream
                if (near && R() < .35f)
                {
                    float u = .35f + R() * .5f, tu = flight * u;
                    var dp = ArcPoint(from, launch, fall, tu);
                    float floor = GroundOr(dp), h = math.max(.01f, dp.y - floor), tf = math.sqrt(2f * h / 3.2f);
                    emitDelay = t0 + tu;
                    Emit(dp, dir * .25f + new float3(0, -.05f, 0), .006f, 0, tf, new float3(1f, .8f, .4f), new float3(1f, .45f, .1f), .95f, true, 2.2f, .2f, -3.2f, Streak, default, true);
                }
            }
            // the impact: fuel splattering off the target in burning droplets that arc out sideways and fall
            emitDelay = flight;
            for (int s = 0; s < (near ? 6 : 2); s++)
            {
                var v = dir * (R() * .1f - .05f) + side * (R() - .5f) * 1f + new float3(0, .35f + R() * .45f, 0);
                Emit(to + new float3(0, .04f, 0), v, .007f, 0, .45f + R() * .3f, new float3(1f, .78f, .35f), new float3(.95f, .32f, .06f), 1f, true, 2.2f, .6f, -2.6f, Streak, default, true);
            }
            emitDelay = 0;
        }

        /// <summary>(rework10 night review: the stream still read a pale peach by night) the night grade takes about a quarter of
        /// the frame's saturation and cools it: the stream's colour is pushed that much further from grey first, so it stays orange.</summary>
        static float3 NightSat(float3 c, float gloom)
        {
            float l = math.dot(c, new float3(.3f, .59f, .11f));
            return math.saturate(l + (c - l) * (1f + .5f * gloom));
        }

        /// <summary>A fire-ribbon segment (Billboard kind 4) whose tear noise flows down the stream: arc its place along the stream
        /// and flow the fuel's speed, both in the segment's half-lengths (Billboard: shape.x, shape.z - 1000). frayed: its ends
        /// rounded and torn (the stream's front, a torn piece; stretch flag 8).</summary>
        void EmitRibbon(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, bool additive,
            float heat, float arc, float flow, float3 mapAxis, float drag = 0f, bool frayed = false)
        {
            if (life <= 0f) return;
            float born = fxClock + emitDelay;
            var g = new ParticleGpu
            {
                PosBirth = new float4(MapSpace.W(mapPos), born),
                VelLife = new float4(MapSpace.W(mapVel), life),
                Color0 = new float4(c0, alpha),
                Color1 = new float4(c1, Ribbon),
                Motion = new float4(size, grow, drag, 0f),   // no buoyancy: the stream is thrown, it does not rise
                Spin = new float4(arc % 512f, 0f, 1000f + math.clamp(flow, 0f, 400f), heat),
                Stretch = new float4(MapSpace.W(mapAxis), frayed ? 8f : 0f),
                Ground = new float4(-1e9f, 0, 0, 0),
            };
            bool brief = emitDelay + life < LongLife;
            if (!(additive ? (brief ? addRing : addLong) : (brief ? alphaRing : alphaLong)).Write(g, born + life)) Skipped++;
        }

        /// <summary>A patch of napalm catching (fb/buildingfire rework): a char decal, a dark rolling burst of flame and smoke, its
        /// light; the burning itself is the pool (FlameGround.cs).</summary>
        void Ignite2(float3 p, float radius)
        {
            float y = GroundOr(p);
            var at = new float3(p.x, y, p.z);
            Scorch(at, radius * .9f);
            FlameSpot(at, radius * .8f, .8f);
            if (Intensity >= .7f && !PerfFlags.OffExplosionFx)
                EmitBlast(at + new float3(0, .02f, 0), new float3(0, .18f, 0), radius * .6f, radius * .55f, .65f, new float3(.07f, .06f, .05f), new float3(.26f, .25f, .24f),
                    .85f, .35f, 1.2f, .1f, 3f + R() * 3f, false, .5f, y - .02f);   // heat .35: a dark, sooty roll (was 2: an orange ball)
            FeedPool(at, radius, 1f);
        }
    }
}
