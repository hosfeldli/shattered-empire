using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 (user: "also try to improve things that are visible at combat/tactical levels"): what the close-range
    /// additions (EffectsRenderer.Blast2, Splash, BldCollapse) share: where the camera's eye is and whether it is close (the body
    /// cam, or the orbit camera at combat zoom). At tactical and strategic zoom each addition costs one distance test.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>The camera's eye in map space and whether it is close to the ground (body cam, or orbit zoom under
        /// about 30 m); set per frame by GameBootstrap.</summary>
        public float3 CloseEye;
        public bool CloseView;
        /// <summary>Ground wetness under the view 0..1 (Atmosphere.Wet, set per frame): craters pool water.</summary>
        public float GroundWet;

        /// <summary>0 far .. 1 at the lens: how close a point is to a close camera (0 when the camera is not close).</summary>
        float CloseK(float3 p, float reach)
        {
            if (!CloseView) return 0f;
            float dx = p.x - CloseEye.x, dz = p.z - CloseEye.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            return math.saturate(1f - math.sqrt(dx * dx + dz * dz) / reach);
        }
    }
}
