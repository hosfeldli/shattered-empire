namespace SE.Runtime.CameraControl
{
    /// <summary>
    /// Trailer pass 4 (user: "the mire shot clips below the mire"): what stands on the ground that a camera must stay above,
    /// beside the terrain itself. <see cref="Lift"/> gives the height (world units) of the surface drawn over the ground at a
    /// map point (the Mire's heap today: GameBootstrap.Horde.cs sets it to MireBodies.HeapTop, 0 off the heap), so the
    /// battlefield camera (RtsCamera) and the unit view (BodyCam) keep the lens above the tar the way they keep it above the
    /// hillside. The camera rises at once and settles back slowly, so the heap's churn never bobs the picture.
    /// -perf-off camfloor turns it off.
    /// </summary>
    public static class CameraFloor
    {
        /// <summary>Map x, z to the height of the drawn surface above the terrain there (world units); null: none.</summary>
        public static System.Func<float, float, float> Lift;
        /// <summary>Clearance kept over the surface (world units): bodies and spires stand ~1.5 m out of the heap.</summary>
        public const float Margin = .07f;

        /// <summary>Map x, z to the terrain height (world units); set with <see cref="Lift"/>.</summary>
        public static System.Func<float, float, float> Ground;

        /// <summary>The lowest a lens may sit at a map point (world y): over the drawn surface there, or -infinity off it.</summary>
        public static float TopAt(float x, float z)
        {
            float l = At(x, z);
            return l > 0f && Ground != null ? Ground(x, z) + l : float.NegativeInfinity;
        }

        /// <summary>The surface's lift at a map point, or 0.</summary>
        public static float At(float x, float z)
        {
            if (Lift == null || SE.Runtime.PerfFlags.OffCamFloor) return 0f;
            float h = Lift(x, z);
            return h > 1e-4f ? h + Margin : 0f;
        }
    }
}
