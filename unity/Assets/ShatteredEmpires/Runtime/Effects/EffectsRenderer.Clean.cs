using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fixall (2026-12-27, user: "when a base is built restore the ground and remove the rubble"): a base founded or re-founded
    /// clears its compound (server battlefield.clearBaseGround, event 'clean'). The client's own marks there (crater decals,
    /// wreck and rubble boxes) fade away nearest-first over about a second while a low ring of dust rolls outward across the
    /// ground, so the plots come back with a sweep rather than a pop. Bounded: 60 dust puffs per sweep.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        public void CleanSweep(float3 at, float radius)
        {
            craters.ExpireNear(at.x, at.z, radius, markClock);
            wrecks.ExpireNear(at.x, at.z, radius, markClock);
            rubble.ExpireNear(at.x, at.z, radius, markClock);
            const int Puffs = 44, Plots = 16;
            for (int k = 0; k < Puffs + Plots; k++)
            {
                // a ring rolling outward over about a second as the ground clears, then a slower billow over the ring of plots
                // that hangs while their wrecks go (the plots' ruins leave with the next economy update, a second or two on)
                bool plot = k >= Puffs;
                float u = plot ? (k - Puffs + R()) / Plots : (k + R()) / Puffs, a = plot ? (k - Puffs + R() * .6f) * (6.2832f / Plots) : R() * 6.2832f;
                float r = plot ? radius * (.62f + R() * .2f) : radius * (.1f + .9f * math.sqrt(u));
                float size = plot ? .38f + R() * .16f : .26f + R() * .14f;
                var p = new float3(at.x + math.cos(a) * r, 0, at.z + math.sin(a) * r);
                p.y = GroundOr(p) + size * .7f;   // clear of the ground, so the soft depth fade does not eat the puff
                emitDelay = plot ? .7f + u * .9f : u * .9f;
                float out_ = plot ? .1f : .22f;
                var v = new float3(math.cos(a) * out_, .16f + R() * .1f, math.sin(a) * out_);
                float g = R() * .06f;
                // pale, billowing and rising a little: dust kicked up, not a stain on the ground
                Emit(p, v, size, .8f + R() * .4f, (plot ? 2.2f : 1.5f) + R() * .7f, new float3(.68f + g, .62f + g, .53f + g), new float3(.80f, .77f, .72f), plot ? .5f : .58f, false, 0, 1.4f, .1f);
            }
            emitDelay = 0f;
        }
    }
}
