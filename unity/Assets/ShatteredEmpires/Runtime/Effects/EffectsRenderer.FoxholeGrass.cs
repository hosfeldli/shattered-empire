using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/infantryanim (2026-12-30): no grass grows through a foxhole. Each per-man hole (EffectsRenderer.Foxholes.cs) is
    /// remembered in a fixed ring (map x, z, radius, when) and drawn into the GPU grass map's mask as a short worn lane
    /// (Rendering/GrassField.MapLane): the pit and its spoil bare, the grass round it flattened. The grass map is redrawn
    /// only when the holes change, at most every 1.5 s. Off with the foxholes (-perf-off foxholes).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        readonly Vector4[] holeGrass = new Vector4[MaxFoxholes];
        int holeGrassNext, holeGrassCount, holeGrassVersion;
        bool holeGrassDirty;
        float holeGrassAt = -10f;

        void HoleGrass(float x, float z, float radius)
        {
            holeGrass[holeGrassNext] = new Vector4(x, z, radius, markClock);
            holeGrassNext = (holeGrassNext + 1) % MaxFoxholes;
            if (holeGrassCount < MaxFoxholes) holeGrassCount++;
            holeGrassDirty = true;
        }

        /// <summary>Changes when foxholes were dug (GameBootstrap.GrassField.cs redraws the grass map), at most every 1.5 s.</summary>
        public int FoxholeGrassVersion()
        {
            if (holeGrassDirty && Time.realtimeSinceStartup - holeGrassAt > 1.5f)
            {
                holeGrassVersion++; holeGrassDirty = false; holeGrassAt = Time.realtimeSinceStartup;
            }
            return holeGrassVersion;
        }

        /// <summary>The live foxholes inside the grass map into its mask (between GrassField.BeginMask and EndMap).</summary>
        public void DrawFoxholeGrass(GrassField g, float period, bool wrap)
        {
            if (holeGrassCount == 0 || PerfFlags.OffFoxholes) return;
            float midX = (g.MapMinX + g.MapMaxX) * .5f, life = FoxholeHold + FoxholeFade;
            for (int i = 0; i < holeGrassCount; i++)
            {
                var h = holeGrass[i];
                if (markClock - h.w > life) continue;
                float ux = h.x, uz = -h.y;   // MapSpace.W
                if (wrap && period > 1f) ux += period * Mathf.Round((midX - ux) / period);
                if (ux < g.MapMinX - .1f || ux > g.MapMaxX + .1f || uz < g.MapMinZ - .1f || uz > g.MapMaxZ + .1f) continue;
                g.MapLane(new Vector2(ux, uz), new Vector2(ux + 1e-3f, uz), h.z, true, 1f);
            }
        }
    }
}
