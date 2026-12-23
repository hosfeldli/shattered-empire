using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    public sealed partial class EffectsRenderer
    {
        /// <summary>
        /// 2026-12-23: a repair drone's welding torch at work (server/sim/repairDrones.js, wire flag 256): a white-blue arc
        /// point and a few hot sparks spraying off it and falling, called a few times a second while the drone welds.
        /// <paramref name="p"/> is the torch tip in map space; sparks are scaled with the camera distance (<paramref name="scale"/>).
        /// </summary>
        public void WeldSparks(float3 p, float scale = 1f)
        {
            Emit(p, float3.zero, .012f * scale, .01f, .09f + R() * .05f, new float3(.85f, .93f, 1f), new float3(.55f, .75f, 1f), 1f, true, 2.5f, 1f, 0f);
            int n = 3 + (int)(R() * 4f * Intensity);
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * .5f - .05f, R() - .5f) * (1.1f + R()) * scale;
                Emit(p, v, .0035f * scale, 0, .25f + R() * .35f, new float3(1f, .9f, .6f), new float3(1f, .45f, .1f), 1f, true, 2f, .6f, -2.2f, Streak, default, true);
            }
        }
    }
}
