using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// Fog of war as one small texture sampled by every world shader (SE_ApplyFog).
    /// 0.8.1 Halo Wars fog (fog agent): the whole map is known from the start (the server sends the static map, never-seen
    /// ground as it was at match start), so there is no opaque shroud any more. Everything outside current vision is
    /// greyed: desaturated, darkened and cooled, with soft edges around sight.
    /// R: visible now. G: seen at least once this session (WorldModel.Seen): ground seen before shows its last-known
    /// state a little lighter than never-seen ground. B: the burial height for the optional volumetric bank
    /// (Shroud.UnexploredBank, off by default; computed only while it is on). Updated only when visibility changes.
    /// </summary>
    public sealed class FogField : System.IDisposable
    {
        static readonly int FogTex = Shader.PropertyToID("_SE_FogTex");
        static readonly int FogParams = Shader.PropertyToID("_SE_FogParams");
        public const float HeightRange = 8f;   // B channel: 0..1 = 0..8 world units
        Texture2D tex;
        byte[] pixels;
        float[] bury, blur;
        int revision = -1, epoch = -1, geometry = -1;
        public bool Enabled = true;
        /// <summary>Fill the B channel (burial heights) for the old volumetric cloud bank (Shroud.UnexploredBank).</summary>
        public bool BankHeights;
        /// <summary>Strength of the grey outside vision (SE_ApplyFog: 0 = none, 1 = the full grade).</summary>
        public float UnseenDim = 1f;

        public void Update(WorldModel world)
        {
            if (!world.Ready) return;
            var g = world.Grid;
            if (tex == null || tex.width != g.W || tex.height != g.H)
            {
                if (tex != null) Object.Destroy(tex);
                tex = new Texture2D(g.W, g.H, TextureFormat.RGBA32, false, true)
                {
                    name = "SE fog", filterMode = FilterMode.Bilinear, wrapModeU = g.Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                };
                pixels = new byte[g.N * 4];
                revision = epoch = geometry = -1;
                Shader.SetGlobalTexture(FogTex, tex);
            }
            Shader.SetGlobalVector(FogParams, new Vector4(1f / g.Period, 1f / g.Depth, Enabled ? 1 : 0, UnseenDim));
            bool heights = BankHeights && (geometry != world.GeometryRevision || epoch != world.Epoch);
            if (revision == world.VisibilityRevision && epoch == world.Epoch && !heights) return;
            revision = world.VisibilityRevision; epoch = world.Epoch;
            var vis = world.Visible; var seen = world.Seen;
            for (int i = 0; i < g.N; i++)
            {
                int bit = 1 << (i & 7), b = i >> 3;
                int o = i * 4;
                pixels[o] = (vis[b] & bit) != 0 ? (byte)255 : (byte)0;
                pixels[o + 1] = (seen[b] & bit) != 0 ? (byte)255 : (byte)0;
                pixels[o + 3] = 255;
            }
            if (heights) { geometry = world.GeometryRevision; RebuildHeights(world); }
            tex.SetPixelData(pixels, 0);
            tex.Apply(false, false);
        }

        // Burial heights for the optional cloud bank: each hex's ground, smoothed over six passes so the crown rolls.
        void RebuildHeights(WorldModel world)
        {
            var g = world.Grid;
            var known = world.Known; var height = world.Height;
            if (bury == null || bury.Length != g.N) { bury = new float[g.N]; blur = new float[g.N]; }
            for (int i = 0; i < g.N; i++) bury[i] = Mathf.Max(0, known[i] != 0 ? height[i] : 0);
            for (int pass = 0; pass < 6; pass++)
            {
                for (int i = 0; i < g.N; i++)
                {
                    float total = bury[i] * 2, w = 2;
                    for (int d = 0; d < 6; d++) { int n = g.Neighbor(i, d); if (n >= 0) { total += bury[n]; w++; } }
                    blur[i] = Mathf.Max(bury[i] * .85f, total / w);
                }
                (bury, blur) = (blur, bury);
            }
            for (int i = 0; i < g.N; i++) pixels[i * 4 + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt(bury[i] / HeightRange * 255f), 0, 255);
        }

        public void Dispose() { if (tex != null) Object.Destroy(tex); }
    }
}
