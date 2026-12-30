using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// fb/grassgpu (2026-12-29): the terrain's part of the GPU grass map (Rendering/GrassField.cs): every built chunk whose
    /// bounds reach the map's square, at each world image that reaches it, as its detailed mesh (height, normal, palette, biome
    /// and wood for the blades) and its river ribbons (no grass under the water). With the blade field on, the chunk jobs
    /// write no tuft cards (ChunkMeshJob.NoGrassCards) and Draw skips them.
    /// </summary>
    public sealed unsafe partial class TerrainRenderer
    {
        /// <summary>Changes whenever a chunk under the grass square is rebuilt (the grass map is redrawn): craters, worn
        /// tracks and felled woods all rebuild their chunks; chunks elsewhere on the map do not count.</summary>
        public int GrassMapVersion(GrassField g, float period, bool wrap)
        {
            int h = 17;
            for (int c = 0; c < chunks.Length; c++)
            {
                var ch = chunks[c];
                if (ch == null || !ch.HasMesh) continue;
                for (int k = -1; k <= 1; k++)
                {
                    if (!wrap && k != 0) continue;
                    if (Overlaps(ch.Bounds, k * period, g)) h = h * 31 + ch.GrassSerial * 7 + c;
                }
            }
            return h;
        }

        /// <summary>The height range of the chunks under the square (for the map's depth and the blades' bounds).</summary>
        public bool GrassMapHeights(GrassField g, float period, bool wrap, out float lo, out float hi)
        {
            lo = float.MaxValue; hi = float.MinValue;
            foreach (var ch in chunks)
            {
                if (ch == null || !ch.HasMesh) continue;
                for (int k = -1; k <= 1; k++)
                {
                    if (!wrap && k != 0) continue;
                    if (!Overlaps(ch.Bounds, k * period, g)) continue;
                    lo = Mathf.Min(lo, ch.Bounds.min.y); hi = Mathf.Max(hi, ch.Bounds.max.y);
                }
            }
            return hi >= lo;
        }

        public void DrawGrassMap(GrassField g, float period, bool wrap)
        {
            foreach (var ch in chunks)
            {
                if (ch == null || !ch.HasMesh) continue;
                for (int k = -1; k <= 1; k++)
                {
                    if (!wrap && k != 0) continue;
                    float off = k * period;
                    if (Overlaps(ch.Bounds, off, g)) g.MapTerrain(ch.Hi, ch.OriginX + off);
                }
            }
        }

        public void DrawGrassWater(GrassField g, float period, bool wrap)
        {
            foreach (var ch in chunks)
            {
                if (ch == null || !ch.HasMesh || !ch.HasWater) continue;
                for (int k = -1; k <= 1; k++)
                {
                    if (!wrap && k != 0) continue;
                    float off = k * period;
                    if (Overlaps(ch.Bounds, off, g)) g.MapMask(ch.Water, ch.OriginX + off);
                }
            }
        }

        static bool Overlaps(Bounds b, float off, GrassField g)
            => b.max.x + off >= g.MapMinX && b.min.x + off <= g.MapMaxX && b.max.z >= g.MapMinZ && b.min.z <= g.MapMaxZ;
    }
}
