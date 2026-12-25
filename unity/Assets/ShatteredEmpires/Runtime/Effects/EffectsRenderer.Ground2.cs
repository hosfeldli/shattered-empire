using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 ground2: trampled paths (-perf-off ground2).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>ground2: a moving infantry squad near the view tramples a path (a soft, narrow churn in mud, packed
        /// grey-blue snow), chained per squad like the vehicle treads; at most the vehicle loop's budget per tick.</summary>
        public void TrampleMark(int id, float3 point, float3 velocity, float wet)
        {
            if (PerfFlags.OffGround2) return;
            TrackMark(id, point, velocity, .07f, math.saturate(wet + .25f));
        }

    }
}
