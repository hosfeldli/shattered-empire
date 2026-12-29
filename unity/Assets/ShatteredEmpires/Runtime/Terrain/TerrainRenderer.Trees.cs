using SE.Runtime.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// fb/treelook (2026-12-29): the tree bands of <see cref="Draw"/>. With the impostors baked (TreeImpostors), the LOD chain
    /// is the authored model (to 13 from the logical eye), the Blender Lo model (to 36, the tree shadow band) and the impostor
    /// quad beyond, at every distance (the cross-card and speck bands are gone). A chunk wholly inside one band draws that
    /// band's mesh in one CPU-path draw; a chunk across a band edge takes the GPU path, which picks the LOD per tree and
    /// dissolves each tree from one LOD into the next over a band of ±3 % of the distance (SECull.compute, SETreeLook.hlsl),
    /// with the shadow cut per tree at the shadow band. Before, the whole chunk switched mesh at once by its nearest point
    /// (the open question of the research note: the per-chunk override always won past 13, so the GPU LODs never ran there).
    /// </summary>
    public sealed unsafe partial class TerrainRenderer : System.IDisposable
    {
        const float TreeFadeBand = .03f;
        readonly CanopyField canopy = new CanopyField();

        /// <summary>Re-splat the crowns over chunk ch's area (its own trees and its neighbours' that reach in).</summary>
        void SplatCanopy(Chunk ch)
        {
            if (PerfFlags.OffCanopyShade || ch.TreesA == null) return;
            canopy.Ensure(world.Grid);
            var rect = ch.Bounds;
            canopy.Clear(rect, out int x0, out int y0, out int x1, out int y1);
            var reach = rect;
            reach.Expand(new Vector3(.8f, 1e4f, .8f));
            foreach (var c in chunks)
            {
                if (c == null || c.TreesA == null || !c.Bounds.Intersects(reach)) continue;
                canopy.Splat(c.TreesA, x0, y0, x1, y1);
                canopy.Splat(c.TreesB, x0, y0, x1, y1);
                canopy.Splat(c.TreesC, x0, y0, x1, y1);
                canopy.Splat(c.TreesD, x0, y0, x1, y1);
            }
        }
        static Mesh[][] impLods;
        int treeLookFrame = -1;
        bool treeLookImp;

        static float FarthestDistance(Bounds b, Vector3 p)
        {
            var mn = b.min; var mx = b.max;
            float dx = Mathf.Max(Mathf.Abs(p.x - mn.x), Mathf.Abs(p.x - mx.x));
            float dy = Mathf.Max(Mathf.Abs(p.y - mn.y), Mathf.Abs(p.y - mx.y));
            float dz = Mathf.Max(Mathf.Abs(p.z - mn.z), Mathf.Abs(p.z - mx.z));
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// One tree batch of one chunk image. set / bareSet: its impostor sets; lo: its Lo model; far / speck: the old bands
        /// (impostors off). dmin: the chunk's nearest point, dmax: its farthest, from the logical eye. Returns the shadow mode.
        /// </summary>
        bool DrawTreeBatch(InstanceBatch b, float off, int k, int set, int bareSet, Mesh lo, Mesh far, Mesh speck, float dmin, float dmax)
        {
            if (b == null || b.Count == 0) return false;
            if (treeLookFrame != Time.frameCount) { treeLookFrame = Time.frameCount; treeLookImp = TreeImpostors.Ready; }
            bool shadowsOk = !PerfFlags.OffTreeShadows;
            b.LodFade = PerfFlags.OffTreeFade ? 0f : TreeFadeBand;
            if (!treeLookImp)
            {
                // the old bands (cross-card past 36, specks past 150), per chunk by its nearest point
                b.ExtraId = -1;
                float dist = dmin >= TreeDistance ? Mathf.Max(dmin, TreeSpeckDistance) : dmin;
                b.Shadows = dmin < TreeShadowDistance && shadowsOk ? ShadowCastingMode.On : ShadowCastingMode.Off;
                b.Draw(off, k, meshOverride: dist < TreeLoDistance ? null : dist < TreeFarDistance ? lo : dist < TreeSpeckDistance ? far : speck);
                return b.Shadows == ShadowCastingMode.On;
            }
            impLods ??= new Mesh[16][];
            int slot = set;
            if (slot >= impLods.Length) slot = impLods.Length - 1;
            var lods = impLods[slot];
            if (lods == null || lods[0] != lo || lods[1] != TreeImpostors.Quad(set)) impLods[slot] = lods = new[] { lo, TreeImpostors.Quad(set) };
            b.Lods = lods;
            b.LodDistances = treeLodDistances;
            b.GpuMinCount = 1;
            b.NoShadowDistance = TreeShadowDistance;
            b.ExtraId = TreeImpostors.ParamsId;
            b.Extra = new Vector4(set, bareSet, dmin < TreeSpeckDistance ? 1f : 0f, 0f);
            float l0 = TreeLoDistance, l1 = TreeFarDistance, h0 = l0 * b.LodFade, h1 = l1 * b.LodFade;
            Mesh mesh;
            bool shadows;
            if (PerfFlags.OffTreeFade)
            {
                // -perf-off treefade: the whole chunk by its nearest point (the old pops), impostors past the Lo band
                mesh = dmin < l0 ? b.Mesh : dmin < l1 ? lo : TreeImpostors.Quad(set);
                shadows = dmin < TreeShadowDistance;
            }
            else if (dmax < l0 - h0) { mesh = b.Mesh; shadows = true; }
            else if (dmin >= l0 + h0 && dmax < l1 - h1) { mesh = lo; shadows = true; }
            else if (dmin >= l1 + h1) { mesh = TreeImpostors.Quad(set); shadows = false; }
            else
            {
                // across a band edge: per tree on the GPU path (LOD, crossfade, shadow cut); without it, by the nearest point
                b.Shadows = shadowsOk ? ShadowCastingMode.On : ShadowCastingMode.Off;
                if (b.GpuPath) { b.Draw(off, k); return shadowsOk; }
                mesh = dmin < l0 ? b.Mesh : dmin < l1 ? lo : TreeImpostors.Quad(set);
                shadows = dmin < TreeShadowDistance;
            }
            shadows &= shadowsOk;
            b.Shadows = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            b.Draw(off, k, meshOverride: mesh);
            return shadows;
        }
    }
}
