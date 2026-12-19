using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// The Mire against aircraft (2026-12-19; server mireSpires.js, mireWorm.js swat): a Spore Spire's glob lobbed at an
    /// aircraft, its splash, and the Worm snapping an aircraft out of the air. Everything is laid out when the event
    /// arrives with delayed births (emitDelay): the glob is a chain of short-lived tar beads with ember cores born one after
    /// another along its arc, so it travels with no per-frame work. Map space (x, height, z), the Mire's palette: black
    /// tar, ember orange.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 Tar = new float3(.03f, .026f, .024f), TarSheen = new float3(.09f, .08f, .07f);
        static readonly float3 Ember = new float3(1f, .45f, .1f), EmberDeep = new float3(.75f, .16f, .03f);

        /// <summary>
        /// A glob lobbed from a spire's mouth to where the aircraft will be, over <paramref name="flight"/> seconds: it rises
        /// on an arc above the higher end, sheds smoking drops as it climbs and bursts at the end (the server decides the hit:
        /// MireGlobHit). <paramref name="scale"/> grows it with the camera distance so it reads at mid zoom.
        /// </summary>
        public void MireGlob(float3 from, float3 to, float flight, float scale)
        {
            flight = math.max(.3f, flight);
            float d = math.distance(from.xz, to.xz);
            float apex = math.max(from.y, to.y) + .12f * d + .15f;
            var mid = (from + to) * .5f;
            mid.y = 2f * apex - (from.y + to.y) * .5f;   // the control point of a parabola through apex
            int n = Mathf.Clamp((int)(18 * Intensity), 8, 24);
            float step = flight / n;
            for (int k = 0; k <= n; k++)
            {
                float t = k / (float)n, u = 1f - t;
                var p = u * u * from + 2f * u * t * mid + t * t * to;
                emitDelay = t * flight;
                // the head: a glossy black bead with an ember heart, alive until the next one is born
                Emit(p, float3.zero, .045f * scale, 0f, step * 1.7f, TarSheen, Tar, 1f, false, 0, 0, 0);
                Emit(p, float3.zero, .024f * scale, 0f, step * 1.7f, Ember, EmberDeep, .9f, true, 1.4f, 0, 0);
                // the trail: drops that fall away smoking
                if ((k & 1) == 0)
                {
                    Emit(p, new float3(0, -.12f, 0), .014f * scale, .006f, .55f + R() * .3f, Tar, Tar, .85f, false, 0, .4f, -.4f);
                    Emit(p, new float3(R() - .5f, R() * .3f, R() - .5f) * .05f, .03f * scale, .06f * scale, .9f + R() * .5f, new float3(.2f, .17f, .14f), new float3(.35f, .32f, .3f), .35f, false, 0, 1.2f, .05f);
                }
            }
            emitDelay = flight;
            MireGlobBurst(to, scale, false);
            emitDelay = 0f;
        }

        /// <summary>A glob bursting: black tar flung outward with ember sparks; on a hit (the aircraft as drawn) bigger and burning.</summary>
        public void MireGlobBurst(float3 p, float scale, bool hit)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(4, (int)((hit ? 12 : 6) * Intensity));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * .6f - .1f, R() - .5f) * (hit ? 1.4f : .9f) * scale;
                EmitDebris(p, v, (.008f + R() * .01f) * scale, 1f + R() * .8f, Tar, floor, -3.4f);
            }
            Emit(p, float3.zero, .04f * scale, (hit ? .22f : .12f) * scale, .3f, Ember, EmberDeep, .9f, true, 1.6f, 2f);
            for (int k = 0; k < (hit ? 6 : 3); k++)
                Emit(p, new float3(R() - .5f, R() - .3f, R() - .5f) * .5f * scale, .012f * scale, 0f, .5f + R() * .4f, Ember, EmberDeep, 1f, true, 1.8f, .6f, -.8f);
            Emit(p, float3.zero, .05f * scale, (hit ? .3f : .16f) * scale, 1.4f, new float3(.12f, .1f, .09f), new float3(.3f, .28f, .26f), .55f, false, 0, 1.4f, .06f);
        }

        /// <summary>The Worm snapping an aircraft out of the air: a slap of tar, a burst of ember and a shock in the camera.</summary>
        public void MireSwat(float3 p, float scale)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(6, (int)(16 * Intensity));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * .8f, R() - .5f) * 1.8f * scale;
                EmitDebris(p, v, (.012f + R() * .016f) * scale, 1.2f + R(), R() < .7f ? Tar : TarSheen, floor, -3.2f);
            }
            Emit(p, float3.zero, .08f * scale, .5f * scale, .35f, Ember, EmberDeep, 1f, true, 2f, 2f);
            Emit(p, float3.zero, .1f * scale, .6f * scale, .5f, Tar, Tar, .7f, false, 0, 0, 0, Ring);
            Emit(p, float3.zero, .1f * scale, .45f * scale, 1.8f, new float3(.1f, .09f, .08f), new float3(.3f, .28f, .26f), .6f, false, 0, 1.2f, .08f);
            ShakeAt(p, .18f);
        }
    }
}
