using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/tidemass (2026-12-29; the user: the tide "isn't physical enough, it doesn't feel like it's really in the world"):
    /// what the Black Tide's creatures kick up as they run (MireCrowd picks a few running bodies near the lens a frame):
    /// a low puff of dry dirt off the ground and a grain or two of soil, or, on the corrupted ground under the mass, a flick of
    /// wet tar. Shared particle pool; 2-4 particles a call. -perf-off tidedust: none.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 TideDirt = new float3(.42f, .37f, .3f), TideDirtPale = new float3(.58f, .54f, .47f);

        /// <summary>A running creature's feet at p (map, on the ground), moving at mapVel (map units a second); wet: on the corrupted film.</summary>
        public void TideKick(float3 p, float3 mapVel, bool wet, float scale)
        {
            var back = new float3(-mapVel.x * .12f, 0, -mapVel.z * .12f);
            if (!wet)
            {
                Emit(p + new float3(0, .004f, 0), back + new float3((R() - .5f) * .05f, .06f + R() * .06f, (R() - .5f) * .05f),
                    .01f * scale, .045f * scale, .55f + R() * .45f, TideDirt, TideDirtPale, .32f, false, 0, 2.6f, -.4f);
                if (R() < .5f) EmitDebris(p + new float3(0, .004f, 0), back * 2f + new float3((R() - .5f) * .15f, .25f + R() * .2f, (R() - .5f) * .15f),
                    (.0025f + R() * .002f) * scale, .4f + R() * .2f, TideDirt * .7f, p.y - .002f, -3.6f);
            }
            else
            {
                Emit(p + new float3(0, .004f, 0), back + new float3(0, .04f, 0), .008f * scale, .022f * scale, .3f + R() * .2f, TarWet, Tar, .55f, false, 0, 3f, -.2f);
                EmitDebris(p + new float3(0, .004f, 0), back * 2.5f + new float3((R() - .5f) * .12f, .3f + R() * .25f, (R() - .5f) * .12f),
                    (.002f + R() * .002f) * scale, .45f + R() * .2f, R() < .3f ? BileDark : Tar, p.y - .002f, -3.8f);
            }
        }
    }
}
