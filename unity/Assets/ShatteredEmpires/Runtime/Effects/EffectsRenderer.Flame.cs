using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Flame Squad effects (blight-client, 2026-12-14; docs/blight/HORDE_PACKS.md §1.4): the flamer's jet and the burning
    /// ground it leaves. Map-space positions (x, ground height, z). The jet is a pressurised rod of fuel that blooms into
    /// a rolling cone of fire over its range, burning drips falling from it and black smoke boiling off the top; the
    /// ground fire is low, wide licking flames, embers and a smoke haze over a scorched patch for as long as it burns.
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
            d.y = 0;
            float len = math.length(d);
            if (len < .05f) return;
            var dir = d / len;
            var side = new float3(dir.z, 0, -dir.x);
            float spread = math.tan(math.clamp(halfAngle, .05f, 1.2f));
            int pulses = Mathf.Max(4, (int)(12 * Intensity));
            float speed = len / .42f;   // fuel reaches the end of the cone in ~0.4 s
            for (int k = 0; k < pulses; k++)
            {
                emitDelay = seconds * k / pulses;
                // the pressurised rod: thin, white-hot, fast
                Emit(from, dir * speed * 1.1f + new float3(0, .12f, 0), .014f, .02f, .16f, FlameCore, FlameHot, .9f, true, 2.4f, .3f, 0, Streak, dir * .06f, true);
                // the bloom: fireballs that slow, swell and roll outward to the cone's edge, lifting as they go
                for (int j = 0; j < 3; j++)
                {
                    float lateral = (R() - .5f) * 2f * spread;
                    var v = (dir + side * lateral) * speed * (.7f + R() * .35f) + new float3(0, .05f + R() * .1f, 0);
                    Emit(from + dir * .04f, v, .03f + R() * .02f, len * (.09f + .07f * R()), .42f + R() * .18f, FlameHot, FlameDeep, .75f, true, 1.6f, 2.6f, .06f);   // round, rolling fireballs (the tall Flame tongue read as spikes at this size)
                }
                // R6: sparks thrown off the stream, and the end of the cone licking up as flipbook fire where it lands
                if (R() < .6f)
                {
                    var sp = from + dir * len * (.2f + R() * .7f);
                    Emit(sp, (dir + side * (R() - .5f) * spread) * speed * .25f + new float3(0, .4f + R() * .5f, 0), .004f, 0, .6f + R() * .7f,
                        new float3(1f, .75f, .3f), new float3(.9f, .3f, .06f), 1f, true, 2.5f, .7f, -.2f, Streak, default, true);
                }
                if (k % 2 == 1) { emitDelay = seconds * k / pulses + .35f; EmitFlipbook(to + side * (R() - .5f) * len * spread * .8f, new float3(Wind.x * .05f, .12f, Wind.z * .05f), .05f + R() * .04f, .02f, .35f + R() * .2f, FlameCore, FlameHot, .8f, .6f, .5f, .03f); emitDelay = seconds * k / pulses; }
                // a hot glow puff at the nozzle
                Emit(from, dir * .2f, .045f, .03f, .12f, FlameCore, FlameHot, .55f, true, 2f, 1f, 0);
                // burning fuel dripping out of the stream
                if (R() < .5f)
                {
                    var p = from + dir * len * (.3f + R() * .6f);
                    Emit(p + new float3(0, .05f, 0), dir * .3f + new float3(0, -.25f, 0), .008f, 0, .4f, FlameHot, FlameDeep, 1f, true, 2f, .4f, -.4f, Streak, default, true);
                }
                // black, oily smoke boiling off the top of the cone
                if (k % 2 == 0)
                {
                    var p = from + dir * len * (.5f + R() * .5f) + new float3(0, .08f, 0);
                    float g = R() * .04f;
                    Emit(p, Wind * .06f + new float3(0, .16f + R() * .08f, 0), len * .1f, len * .35f, 1.4f + R() * .6f,
                        new float3(.12f + g, .11f + g, .1f + g), new float3(.3f, .29f, .27f), .26f, false, 0, .5f, .05f);
                }
            }
            emitDelay = 0;
            // R6: the air over the stream shimmers with heat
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
                // a glowing base and a licking tongue above it
                Emit(at + new float3(0, s * .4f, 0), new float3(Wind.x * .03f, .05f, Wind.z * .03f), s * 1.3f, s * .8f, .3f + R() * .2f, FlameHot, FlameDeep, .5f, true, 1.2f, .8f, .02f);
                EmitFlipbook(at, new float3(Wind.x * .04f, .1f + R() * .08f, Wind.z * .04f), s * 1.25f, -.01f, .32f + R() * .25f, FlameCore, FlameHot, .75f, .2f, .5f, .02f);   // R6 flipbook tongue
            }
            if (R() < .5f * strength)
            {
                var ev = new float3(R() - .5f, 1f + R(), R() - .5f) * .25f;
                Emit(new float3(p.x, y + .03f, p.z), ev, .003f, 0, 1f + R(), new float3(1f, .6f, .2f), new float3(.8f, .2f, .05f), 1f, true, 2f, .3f, .2f, Streak, default, true);
            }
            // R6: heat shimmer over a strong patch
            if (strength > .5f && R() < .06f) Distortion(new float3(p.x, y + .2f, p.z), radius * 1.2f, .5f, .25f * strength);
            if (R() < .35f * strength)
            {
                float g = R() * .05f;
                Emit(new float3(p.x + (R() - .5f) * radius, y + .12f, p.z + (R() - .5f) * radius), Wind * .08f + new float3(0, .12f, 0), radius * .35f, radius * .9f, 2f + R(),
                    new float3(.2f + g, .19f + g, .18f + g), new float3(.42f, .41f, .39f), .16f, false, 0, .4f, .05f);
            }
        }
    }
}
