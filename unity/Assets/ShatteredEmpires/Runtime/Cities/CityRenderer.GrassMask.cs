using SE.Runtime.Rendering;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/grassgpu (2026-12-29): the street meshes (roads, junctions, pavements and base yards, all one draped mesh per cell)
    /// into the GPU grass map's mask (Rendering/GrassField.cs): no blades grow through the paving.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>Changes whenever a cell's streets are composed (the grass map is redrawn).</summary>
        public int GrassMaskVersion => StreetsBuilt * 31 + StreetsReplayed * 7 + cells.Count;

        public void DrawGrassMask(GrassField g, float period, bool wrap)
        {
            foreach (var cell in cells.Values)
            {
                var m = cell.Streets;
                if (m == null) continue;
                var b = m.bounds;
                for (int k = -1; k <= 1; k++)
                {
                    if (!wrap && k != 0) continue;
                    float off = k * period;
                    if (b.max.x + off < g.MapMinX || b.min.x + off > g.MapMaxX || b.max.z < g.MapMinZ || b.min.z > g.MapMaxZ) continue;
                    g.MapMask(m, off);
                }
            }
        }
    }
}
