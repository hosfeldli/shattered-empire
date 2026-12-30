using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Collections;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// fb/treelook (2026-12-29): a map-wide coverage field of the tree crowns (about eight texels a hex, one byte each), splatted
    /// from each chunk's tree batches when the chunk is rebuilt. Terrain.shader reads it past the tree shadow band (36 from
    /// the logical eye, where trees stop casting into the shadow map): the ground takes the crowns' shade offset toward the
    /// sun by the crown height, and a little occlusion under the canopy, so the far forest keeps the dappled shade and the
    /// dark wood edges it has close in, at one texture read. Off with <c>-perf-off canopyshade</c>.
    /// </summary>
    public sealed class CanopyField : System.IDisposable
    {
        static readonly int TexId = Shader.PropertyToID("_SE_CanopyTex");
        static readonly int ParamsId = Shader.PropertyToID("_SE_CanopyParams");
        Texture2D tex;
        byte[] pixels;
        int tw, th;
        float period, depth;
        bool wrap, dirty;
        float lastUpload = -10f;

        public void Ensure(HexGrid g)
        {
            if (tex != null && Mathf.Approximately(period, g.Period) && Mathf.Approximately(depth, g.Depth)) return;
            Dispose();
            period = g.Period; depth = g.Depth; wrap = g.Wrap;
            tw = Mathf.Clamp(Mathf.NextPowerOfTwo(g.W * 16), 64, 4096);
            th = Mathf.Clamp(Mathf.RoundToInt(tw * depth / Mathf.Max(period, 1f)), 16, 4096);
            pixels = new byte[tw * th];
            tex = new Texture2D(tw, th, TextureFormat.R8, false, true)
            {
                name = "SE canopy field", filterMode = FilterMode.Bilinear,
                wrapModeU = wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
            };
            tex.SetPixelData(pixels, 0);
            tex.Apply(false, false);
            Shader.SetGlobalTexture(TexId, tex);
            dirty = false;
        }

        /// <summary>Clear the texels of a Unity-space rectangle (x, z), then splat the given batches' trees into it (clipped to it).</summary>
        public void Clear(Bounds rect, out int x0, out int y0, out int x1, out int y1)
        {
            Texel(rect.min.x, rect.max.z, out x0, out y0);
            Texel(rect.max.x, rect.min.z, out x1, out y1);
            if (x1 < x0) (x0, x1) = (x1, x0);
            if (y1 < y0) (y0, y1) = (y1, y0);
            x0 = Mathf.Max(x0, wrap ? x0 : 0); x1 = Mathf.Min(x1, wrap ? x1 : tw - 1);
            y0 = Mathf.Max(y0, 0); y1 = Mathf.Min(y1, th - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++) pixels[y * tw + Wrap(x)] = 0;
            dirty = true;
        }

        void Texel(float ux, float uz, out int x, out int y)
        {
            x = Mathf.FloorToInt(ux / period * tw);
            y = Mathf.FloorToInt(-uz / depth * th);
        }

        int Wrap(int x) => ((x % tw) + tw) % tw;

        public void Splat(InstanceBatch b, int x0, int y0, int x1, int y1)
        {
            if (b == null || b.Count == 0 || pixels == null) return;
            var data = b.Data;
            if (!data.IsCreated) return;
            float sx = tw / period, sy = th / depth;
            for (int i = 0; i < b.Count; i++)
            {
                var d = data[i];
                // the crown: about a third of the model's width (x scale), lighter for a bare tree
                float scale = Mathf.Sqrt(d.Row0.x * d.Row0.x + d.Row1.x * d.Row1.x + d.Row2.x * d.Row2.x);
                float rc = scale * .40f;
                float upright = d.Row1.y / Mathf.Max(Mathf.Sqrt(d.Row0.y * d.Row0.y + d.Row1.y * d.Row1.y + d.Row2.y * d.Row2.y), 1e-4f);
                if (upright < .6f || rc < .02f) continue;   // felled trunks lie on the ground
                float peak = d.Color.w < -.5f || d.Color.w > 50f ? .35f : 1f;   // fb/treepass: bare (whatever its snow) or burnt out
                float cx = d.Row0.w * sx, cy = -d.Row2.w * sy, rx = rc * sx, ry = rc * sy;
                int ax = Mathf.Max(Mathf.FloorToInt(cx - rx), x0), bx = Mathf.Min(Mathf.CeilToInt(cx + rx), x1);
                int ay = Mathf.Max(Mathf.FloorToInt(cy - ry), y0), by = Mathf.Min(Mathf.CeilToInt(cy + ry), y1);
                for (int y = ay; y <= by; y++)
                {
                    float fy = (y + .5f - cy) / ry;
                    for (int x = ax; x <= bx; x++)
                    {
                        float fx = (x + .5f - cx) / rx;
                        float q = 1f - (fx * fx + fy * fy);
                        if (q <= 0f) continue;
                        int o = y * tw + Wrap(x);
                        byte v = (byte)Mathf.Min(255, (int)(Mathf.Sqrt(q) * peak * 255f));
                        if (v > pixels[o]) pixels[o] = v;
                    }
                }
            }
            dirty = true;
        }

        /// <summary>Upload changes (at most a few times a second) and set the shader switch.</summary>
        public void Update()
        {
            Shader.SetGlobalVector(ParamsId, new Vector4(tex != null && !PerfFlags.OffCanopyShade ? 1f : 0f, .62f, .55f, .10f));
            if (!dirty || tex == null || Time.unscaledTime - lastUpload < .35f) return;
            lastUpload = Time.unscaledTime;
            dirty = false;
            tex.SetPixelData(pixels, 0);
            tex.Apply(false, false);
        }

        public void Dispose()
        {
            if (tex != null) Object.Destroy(tex);
            tex = null; pixels = null;
        }
    }
}
