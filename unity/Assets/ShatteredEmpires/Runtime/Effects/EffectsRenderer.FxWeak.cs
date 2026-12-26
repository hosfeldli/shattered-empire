using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/fxweak (2026-12-25): the destruction effects the battlefx pass left hard to see.
    /// - A collapse's dust (<see cref="CollapseDust"/>): the old surge was pale grey and vanished on grey paving. It is now a
    ///   warm, darker masonry dust with shadowed volume (darker, browner billows low down, tan above), rolling out over a
    ///   dense, near-black debris skirt hugging the ground with grit thrown out of it, under a column with a dark core, and it
    ///   leaves a warm dust fall on the ground round the ruin. Reads on paving and on grass.
    /// - Wide zoom (<see cref="WideK"/>): the persistent columns (Plumes.cs) were sized only for strategic zoom, so at
    ///   operational zoom (view distance about 13) a smouldering hull was a hair-thin thread; they widen and climb taller
    ///   from tactical zoom out.
    /// - A fought-over area (WarzoneRenderer.SmokeFields: several hulls, heaps and craters together) keeps a lasting smoke
    ///   column over it at operational zoom (<see cref="FieldSmoke"/>): a few big, slow billows that start above the height of
    ///   the units and climb, lean downwind and spread. Visual only (the server's smoke and sight lines are untouched), kept
    ///   faint near the ground so it never hides the units under it, and none at combat zoom.
    /// Off: <c>-perf-off fxweak</c> (the battlefx look), <c>-perf-off fieldsmoke</c> (only the field smoke).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>0 at tactical zoom and closer, 1 from about operational zoom (view distance 14) out.</summary>
        float WideK => PerfFlags.OffFxWeak ? 0f : math.saturate((ViewDistance - 6f) / 8f);

        /// <summary>The collapse's dust: debris skirt, shadowed warm surge, a dark-cored column and the dust fall it leaves.</summary>
        void CollapseDust(float3 g, float r, float floor, float boost)
        {
            // the debris-laden skirt: dense, dark grit and broken masonry boiling low along the ground out of the base
            int skirt = 8 + (int)(r * 12);
            for (int k = 0; k < skirt; k++)
            {
                float a = (k + R() * .7f) / skirt * 6.283f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                float s = .15f + R() * .06f;
                EmitBlast(g + dir * r * (.35f + R() * .3f) + new float3(0, .015f, 0), dir * (.4f + R() * .3f) * (.45f + r) + new float3(0, .006f, 0),
                    (.16f + R() * .08f) * (.6f + r) * boost, .3f * (.6f + r), 3.8f + R() * 2f, new float3(s, s * .86f, s * .7f), new float3(.38f, .32f, .25f), .95f, 0f,
                    2.1f, .004f, 22f + R() * 14f, false, .5f, floor);
            }
            // the surge: warm masonry dust rolling out wide and low, shadowed brown at its foot and lit tan on top
            int surge = 9 + (int)(r * 11);
            for (int k = 0; k < surge; k++)
            {
                float a = (k + R() * .6f) / surge * 6.283f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                bool low = (k & 1) == 0;
                float s = low ? .26f + R() * .06f : .38f + R() * .07f;
                EmitBlast(g + dir * r * (.55f + R() * .3f) + new float3(0, low ? .025f : .06f + r * .08f, 0), dir * (.7f + R() * .4f) * (.45f + r) + new float3(0, low ? .01f : .03f, 0),
                    (.28f + R() * .14f) * (.6f + r) * boost, .44f * (.6f + r), 5.2f + R() * 2.5f, new float3(s, s * .84f, s * .66f), new float3(.56f, .48f, .37f), low ? .92f : .82f, 0f,
                    1.7f, .016f, 30f + R() * 18f, false, .5f, floor);
            }
            // the column out of the fall: a dark, sooty core rising into warm dust
            for (int k = 0; k < 3 + (int)(r * 3); k++)
            {
                float s = .2f + R() * .06f;
                EmitBlast(g + new float3((R() - .5f) * r * .5f, r * (.4f + R() * .5f), (R() - .5f) * r * .5f), new float3((R() - .5f) * .05f, .2f + R() * .12f, (R() - .5f) * .05f) + Wind * .06f,
                    (.4f + R() * .2f) * (.5f + r) * boost, .26f * (.5f + r), 8.5f + R() * 4f, new float3(s, s * .88f, s * .74f), new float3(.52f, .45f, .36f), .78f, 0f, .45f, .03f, 26f + R() * 14f, false, .5f, floor);
            }
            // grit thrown out of the skirt: dark specks landing round the ruin
            for (int i = 0; i < 10 + (int)(r * 14); i++)
            {
                float a = R() * 6.283f, sp = (.5f + R() * .8f) * (.5f + r);
                float c = .12f + R() * .12f;
                EmitDebris(g + new float3(math.cos(a) * r * .4f, .04f, math.sin(a) * r * .4f), new float3(math.cos(a) * sp, .5f + R() * .6f, math.sin(a) * sp),
                    .006f + R() * .008f, 1.6f + R(), new float3(c, c * .9f, c * .78f), floor);
            }
            // the dust fall: a warm blanket of settled masonry dust round the ruin (fades with the crater marks)
            var d = InstanceData.TRS(MapSpace.W(new float3(g.x, floor, g.z)) + new float3(0, .009f, 0), R() * 6.28f,
                new float3(r * 4.6f, 1, r * 4.6f * (.8f + R() * .3f)) * MarkScale, MarkColor(new float3(.58f, .5f, .4f), .55f));
            craters.Add(d, markClock);
        }

        /// <summary>
        /// One tick of the lasting smoke over a fought-over area (the bootstrap's fire loop calls it about seven times a second
        /// per field in reach). weight: the field's WarzoneRenderer weight (about 1 a burning hull, .35 a cold one).
        /// </summary>
        public void FieldSmoke(float3 p, float weight)
        {
            if (PerfFlags.OffFieldSmoke) return;
            // from tactical zoom (thin, high) to full strength at operational zoom, so the column has built by the time you pull out
            float wide = math.saturate((ViewDistance - 3.5f) / 8f);
            if (wide <= .05f) return;
            BlastLod(p, out float zoomOut, out bool offView);
            if (offView) return;
            float load = alphaRing.Window / (float)alphaRing.Capacity;
            if (load > .85f) return;   // as the plumes (a staged battle holds the ring near 75 %)
            // a billow every second or two per field, more for a bigger one
            // far out each billow is drawn larger (zoomOut), so fewer of them: about a third at strategic zoom
            float rate = math.min(.42f, .12f + weight * .06f) * wide * (1f - zoomOut * .65f) * (load > .65f ? .5f : 1f);
            if (R() > rate) return;
            float spread = .16f + math.min(weight, 6f) * .05f;
            float a = R() * 6.283f, dd = math.sqrt(R()) * spread;
            float floor = GroundOr(p);
            // it starts above the units (a tank stands about .1 tall) and climbs, leaning downwind and spreading
            // a column, not a pall: the billows rise fast out of a tight root and only spread as they climb and thin
            var at = new float3(p.x + math.cos(a) * dd, floor + .26f + R() * .1f, p.z + math.sin(a) * dd);
            float g = .2f + R() * .08f;
            float size = (.2f + math.min(weight, 6f) * .035f) * (1f + zoomOut) * (1f + wide * .5f);
            EmitBlast(at, Wind * .12f + new float3((R() - .5f) * .02f, .3f + R() * .08f, (R() - .5f) * .02f), size, size * 1.4f, 12f + R() * 5f,
                new float3(g, g * .95f, g * .9f), new float3(.46f, .45f, .43f), (.5f + .06f * math.min(weight, 4f)) * (.35f + .65f * wide), 0f, .22f, .04f,
                26f + R() * 14f, false, .5f, floor - .05f);
        }
    }
}
