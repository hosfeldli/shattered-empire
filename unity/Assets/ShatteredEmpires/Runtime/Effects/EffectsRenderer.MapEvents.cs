using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Map events (Round 4, 2026-12-22; server mapEvents.js, GameBootstrap.MapEvents.cs): the supply drop's signal smoke and
    /// the churn of a rising flood. Pooled particles from the shared pool, a few a second, near the view only.
    /// mapevents polish (2026-12-23): the smoke was one house-sized orange blob. It is now a signal-flare column: a bright
    /// orange source at the crate, a thin plume rising two to three hexes that billows wider and paler as it climbs and leans
    /// downwind (the smoke flag: wind shear and eddies in the particle shader). It is partly transparent, so the fight under
    /// it stays readable.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>The drop's signal smoke at map point p (call about eight times a second; strength 0..1).</summary>
        public void SignalSmoke(float3 p, float strength)
        {
            float floor = GroundOr(p), g = R() * .06f;
            // the source: a small, bright, dense puff hugging the crate
            Emit(new float3(p.x + (R() - .5f) * .03f, floor + .12f, p.z + (R() - .5f) * .03f),
                new float3((R() - .5f) * .03f, .22f + R() * .06f, (R() - .5f) * .03f), .035f, .09f, .55f + R() * .25f,
                new float3(1f, .52f + g, .10f), new float3(1f, .45f + g, .14f), .85f * strength, false, .35f, .6f, .02f);
            // the column: thin at the bottom, billowing wider and paler as it rises, leaning with the wind
            Emit(new float3(p.x + (R() - .5f) * .04f, floor + .18f, p.z + (R() - .5f) * .04f),
                Wind * .16f + new float3((R() - .5f) * .025f, .40f + R() * .10f, (R() - .5f) * .025f), .045f, .13f + R() * .04f, 5f + R() * 1.6f,
                new float3(.98f, .50f + g, .12f), new float3(.84f, .66f + g, .52f), .30f * strength, false, 0, .16f, .055f);
        }

        /// <summary>A brief dark ripple of churned water on a flooding hex at map point p (the rising water's edge).</summary>
        public void FloodChurn(float3 p, float size)
        {
            var at = new float3(p.x + (R() - .5f) * size, p.y + .01f, p.z + (R() - .5f) * size);
            Emit(at, float3.zero, .02f, size * .35f, .9f + R() * .5f, new float3(.42f, .38f, .28f), new float3(.36f, .33f, .26f), .28f, false, 0, 0, 0, Ring);
        }
    }
}
