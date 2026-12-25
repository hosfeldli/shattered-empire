using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 bldcollapse: the close-camera building collapse (-perf-off bldcollapse).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>bldcollapse: a building coming down near a close camera sheds big masonry slabs off its upper storeys
        /// (they fall, bounce and rest), spills a wider heap of rubble and leaves a low dust pall hanging over the site.</summary>
        void CloseCollapse(float3 g, float r, float floor)
        {
            if (PerfFlags.OffBldCollapse) return;
            float c = CloseK(g, 3f);
            if (c <= 0f) return;
            int slabs = (int)((6 + 10 * r) * c * Intensity);
            for (int i = 0; i < slabs; i++)
            {
                float a = R() * 6.283f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                float s = (.018f + R() * .03f) * (.6f + r);
                EmitDebris(g + dir * r * (.3f + R() * .3f) + new float3(0, r * (.5f + R() * .6f), 0), dir * (.25f + R() * .35f) + new float3(0, .2f + R() * .3f, 0),
                    s, 2.2f + R() * 1.2f, new float3(.4f, .38f, .35f) * (.75f + R() * .4f), floor, -3f);
            }
            SpillRubble(g, r * 1.25f, (int)(18 * c), false);
            for (int i = 0; i < 3; i++)
                EmitBlast(g + new float3((R() - .5f) * r, r * .15f, (R() - .5f) * r), Wind * .04f + new float3(0, .006f, 0), (.5f + R() * .2f) * (.6f + r), .15f * (.6f + r), 14f + R() * 6f,
                    new float3(.5f, .48f, .44f), new float3(.62f, .6f, .57f), .42f * c, 0f, 2f, .002f, 26f + R() * 12f, true, .2f, floor - .02f);
        }

    }
}
