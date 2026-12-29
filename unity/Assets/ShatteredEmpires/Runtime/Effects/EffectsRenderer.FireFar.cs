using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, research report fire item 8): a forest fire seen from far out. Past
    /// <see cref="FarFireDistance"/> the per-tree crown and ground tongues (a few pixels each: orange confetti over the woods,
    /// and the most particles of any effect at that zoom) give way to one big flame card per burning hex, the flipbook body
    /// and its hot core, sized to read at that zoom and taller along the front, plus a few oversized embers lifted off the front
    /// and carried far downwind, stretched along their flight. Fewer particles than the close look, so the far zoom gets no
    /// slower. The smoke stays the wildfire's columns and plumes. -perf-off firefar: the close look at every zoom.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const float FarFireDistance = 30f;

        /// <summary>This hex this tick draws its far look: past FarFireDistance, blended in over the next 14 units (hex by hex,
        /// at random, so there is no line where the look changes).</summary>
        bool FarFireOn => !PerfFlags.OffFireFar && FlameLook && ViewDistance > FarFireDistance && R() < (ViewDistance - FarFireDistance) / 14f;

        /// <summary>One wildfire tick (.08 s) of a burning hex seen from far out. Returns the particles spent.</summary>
        int FarFire(int i, float3 p, float level, bool front)
        {
            int spent = 0;
            float zoom = math.saturate((ViewDistance - FarFireDistance - 10f) / 90f);
            float k = (front ? 1f : .6f) * (.5f + .5f * level);
            // about one and a half cards alive per hex: a tongue of ~.8 s every ~.5 s
            if (R() < .16f * .45f * (front ? 1.25f : .8f))   // fb/firelook: fewer, longer-lived cards (the same count alive, moving slowly)
            {
                float a = R() * 6.283f, r = .45f * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, 0, p.z + math.sin(a) * r);
                at.y = GroundOr(at) + .02f;
                float s = (.42f + .3f * level) * (front ? 1.15f : .8f) * (1f + .7f * zoom);
                var lean = new float3(Wind.x * .06f, .1f + R() * .06f, Wind.z * .06f);
                if (front && fireOut[i].x * fireOut[i].x + fireOut[i].y * fireOut[i].y > .1f) { at.x += fireOut[i].x * .3f; at.z += fireOut[i].y * .3f; }
                bool rich = Intensity >= .7f;
                tongueCardOnly = true;   // far out a card (FlameTongues.cs)
                lean *= .45f;
                if (rich) { EmitFlipbookBody(at, lean * .9f, s, s * .1f, (.7f + R() * .3f) * 2.2f, FlameHot, FlameDeep, .75f * k + .15f, .35f, .6f, .015f); spent++; }
                EmitFlipbook(at + new float3(0, s * .03f, 0), lean, s * (rich ? .7f : 1f), s * .08f, (.55f + R() * .25f) * 2.2f, FlameCore, FlameHot, .85f, .6f + .6f * level, .6f, .015f);
                tongueCardOnly = false;
                spent++;
            }
            // oversized embers off the front, drifting far on the wind, stretched along their flight
            if (front && R() < .1f * level)
            {
                float es = .012f * (1f + 1.4f * zoom);
                var v = Wind * (.9f + R() * .6f) + new float3((R() - .5f) * .25f, .45f + R() * .5f, (R() - .5f) * .25f);
                Emit(p + new float3((R() - .5f) * .8f, .25f + R() * .3f, (R() - .5f) * .8f), v, es, 0, 2.2f + R() * 1.6f,
                    new float3(1f, .72f, .3f), new float3(.95f, .28f, .05f), 1f, true, 2.4f, .25f, .12f, Streak, default, true);
                spent++;
            }
            return spent;
        }
    }
}
