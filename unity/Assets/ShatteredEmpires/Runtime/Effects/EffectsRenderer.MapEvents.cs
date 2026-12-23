using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Map events (Round 4, 2026-12-22; server mapEvents.js, GameBootstrap.MapEvents.cs): the supply drop's signal smoke, a
    /// thick orange column standing over the landing point through the warning and over the crate while it waits, so both
    /// sides can see where to fight. Pooled particles from the shared pool, a few a second, near the view only.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>A puff of the drop's signal smoke at map point p (call about four times a second; strength 0..1).</summary>
        public void SignalSmoke(float3 p, float strength)
        {
            float floor = GroundOr(p), g = R() * .05f;
            var at = new float3(p.x + (R() - .5f) * .08f, floor + .05f, p.z + (R() - .5f) * .08f);
            Emit(at, Wind * .1f + new float3((R() - .5f) * .02f, .3f + R() * .12f, (R() - .5f) * .02f), .07f, .6f, 4.5f + R() * 2.5f,
                new float3(.98f, .46f + g, .12f), new float3(.82f, .55f + g, .38f), .5f * strength, false, 0, .5f, .05f);
        }

        /// <summary>A brief dark ripple of churned water on a flooding hex at map point p (the rising water's edge).</summary>
        public void FloodChurn(float3 p, float size)
        {
            var at = new float3(p.x + (R() - .5f) * size, p.y + .01f, p.z + (R() - .5f) * size);
            Emit(at, float3.zero, .02f, size * .35f, .9f + R() * .5f, new float3(.62f, .58f, .48f), new float3(.5f, .48f, .42f), .28f, false, 0, 0, 0, Ring);
        }
    }
}
