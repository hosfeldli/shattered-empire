using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 splash: the close-camera shell splash (-perf-off splash).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>splash: a shell landing in water near a close camera adds a crown of spray and a spreading wave ring,
        /// and froths the water white for a while.</summary>
        void CloseSplash(float3 p, float k, float D, float detail)
        {
            if (PerfFlags.OffSplash) return;
            float c = CloseK(p, 2.4f);
            if (c <= 0f) return;
            var white = new float3(.92f, .95f, .97f);
            int crown = (int)(10 + 14 * detail * c);
            for (int i = 0; i < crown; i++)
            {
                float a = i / (float)crown * 6.283f + R() * .3f;
                var v = new float3(math.cos(a) * .55f, 1.2f + R() * .6f, math.sin(a) * .55f) * D * (1.6f + R() * .6f);
                Emit(p + new float3(math.cos(a), 0, math.sin(a)) * D * .12f, v, .008f + .004f * k, .01f, .6f + R() * .4f, white, white * .9f, .9f, false, 0, .5f, -2.8f, Streak, default, true);
            }
            Emit(p + new float3(0, .006f, 0), float3.zero, D * .3f, D * 6f, 1.1f, white, white * .9f, .55f * c, false, 0, 0, 0, Ring);
            Emit(p + new float3(0, .006f, 0), float3.zero, D * .2f, D * 3.4f, 1.8f, white, white, .35f * c, false, 0, 0, 0, Ring);
            for (int i = 0; i < 2; i++)
                EmitBlast(p + new float3((R() - .5f) * D * .4f, 0, (R() - .5f) * D * .4f), new float3(0, .01f, 0), D * (1f + R() * .3f), D * .4f, 5f + R() * 2f,
                    white, white * .95f, .4f * c, 0f, 2f, 0f, 26f + R() * 10f, true, .1f, p.y - D * .04f);
        }

    }
}
