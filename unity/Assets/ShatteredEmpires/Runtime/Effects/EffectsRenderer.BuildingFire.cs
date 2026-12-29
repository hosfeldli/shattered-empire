using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, fire item 7): a burning building burns in stages. It used to be one small fire jittered round
    /// its centre (fx.Fire(p, .35) every tick, whatever its state), which read as a few cards on the roof. Now, by its damage
    /// band (StructureStore.DamageBand):
    ///   * band 0-1, it has just caught: smoke pours from it (a lit column) and one or two small fires show in its windows;
    ///   * band 2: fires at two or three seats across its footprint (fixed per building, so they burn in place and do not
    ///     hop round), bigger, with sparks and a dark column;
    ///   * band 3, gutted: it roars: three or four big seats through the roof, a tall tongue now and then, a thick column.
    /// The seats are spread over the building's footprint radius. Budgeted like every fire (FireDetail). The building's
    /// own roof char and holes come from its damage overlay and staged models (CityRenderer.Damage.cs). -perf-off burnstages:
    /// the single fire as before.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>One tick (~.15 s) of a burning building at p (its roof-fire point), footprint radius, damage band 0..3 and a
        /// stable per-building seed.</summary>
        public void BuildingFire(float3 p, float radius, int band, int seed)
        {
            if (PerfFlags.OffBurnStages) { Fire(p + new float3(R() - .5f, 0, R() - .5f) * .5f, .35f); return; }
            radius = math.clamp(radius, .15f, .7f);
            int seats = band <= 1 ? 1 + (Hash01(seed, 1) < .5f ? 1 : 0) : band == 2 ? 2 + (Hash01(seed, 2) < .5f ? 1 : 0) : 3 + (Hash01(seed, 3) < .6f ? 1 : 0);
            float size = band <= 1 ? .17f : band == 2 ? .27f : .36f;
            for (int k = 0; k < seats; k++)
            {
                // a seat: a fixed spot on the footprint, the first near the middle
                float a = Hash01(seed, 10 + k) * 6.283f, d = radius * (k == 0 ? .15f : .35f + .4f * Hash01(seed, 20 + k));
                var at = p + new float3(math.cos(a) * d, (Hash01(seed, 30 + k) - .3f) * .04f, math.sin(a) * d);
                // each seat flares and dies back on its own beat
                float beat = .75f + .25f * math.sin(fxClock * (1.3f + Hash01(seed, 40 + k)) + k * 2.1f);
                if (band <= 1 && k > 0 && R() > .5f) continue;   // the second small fire flickers in and out
                Fire(at + new float3(R() - .5f, 0, R() - .5f) * size * .25f, size * beat * (.85f + .3f * Hash01(seed, 50 + k)));
            }
            // a tall tongue through the gutted roof
            if (band >= 3 && R() < .25f && ViewDistance < 60f)
            {
                float a = R() * 6.283f, d = radius * .3f * R();
                EmitFlipbook(p + new float3(math.cos(a) * d, .03f, math.sin(a) * d), new float3(Wind.x * .06f, .2f, Wind.z * .06f),
                    .3f + R() * .15f, .08f, .32f + R() * .14f, FlameCore, FlameHot, .8f, .9f, .45f, .12f);
            }
            // the smoke: heavier the further it has gone (the band 0-1 building is mostly smoke)
            if (R() < (band <= 1 ? .45f : .35f)) Plume(p + new float3(0, .02f, 0), band <= 1 ? .3f : band == 2 ? .4f : .5f, PlumeAsh, band <= 1 ? .8f : 1f);
        }

        static float Hash01(int seed, int k) => math.frac(math.sin(seed * 12.9898f + k * 78.233f) * 43758.5453f);
    }
}
