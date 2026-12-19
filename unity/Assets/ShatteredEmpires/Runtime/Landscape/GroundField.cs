using SE.Core.Protocol;
using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// Per-hex ground state for the terrain shader, one small RGBA texture: developed city ground
    /// (r), shelled no-man's land (g), rain-wet ground (b) and crater density (a). Rebuilt only when the
    /// urban districts, the battlefield or the weather change.
    /// </summary>
    public sealed class GroundField : System.IDisposable
    {
        static readonly int GroundTex = Shader.PropertyToID("_SE_GroundTex");
        // Wildfire (feedback 2026-12-18 R1): r = burnt ash (1 fresh .. fading as it recovers), g = burning now (blaze),
        // b = felled timber and forest litter, a = unused. Same size and filtering as the ground texture.
        static readonly int FireTex = Shader.PropertyToID("_SE_FireTex");
        Texture2D tex, fireTex;
        Color32[] px, firePx;
        float[] ash = new float[0], blaze = new float[0], litter = new float[0];
        int urbanRev = -1, bfRev = -1, wxRev = -1, epoch = -1;
        float[] scar = new float[0], crater = new float[0];

        /// <summary>Hexes scarred enough to clear trees (no-man's land stage 2+).</summary>
        public bool IsWasteland(int tile) => tile >= 0 && tile < scar.Length && scar[tile] >= 0.45f;

        public bool Update(WorldModel world, BattlefieldState bf, int bfRevision, WeatherState wx, int wxRevision, int urbanRevision)
        {
            if (!world.Ready) return false;
            var g = world.Grid;
            bool resized = false;
            if (tex == null || tex.width != g.W || tex.height != g.H || epoch != world.Epoch)
            {
                if (tex == null || tex.width != g.W || tex.height != g.H)
                {
                    if (tex != null) Object.Destroy(tex);
                    if (fireTex != null) Object.Destroy(fireTex);
                    fireTex = new Texture2D(g.W, g.H, TextureFormat.RGBA32, false, true)
                    {
                        name = "SE fire ground", filterMode = FilterMode.Bilinear,
                        wrapModeU = g.Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                    };
                    firePx = new Color32[g.N];
                    ash = new float[g.N]; blaze = new float[g.N]; litter = new float[g.N];
                    fireTex.SetPixels32(firePx); fireTex.Apply(false, false);   // starts clear (no fire anywhere)
                    Shader.SetGlobalTexture(FireTex, fireTex);
                    tex = new Texture2D(g.W, g.H, TextureFormat.RGBA32, false, true)
                    {
                        name = "SE ground", filterMode = FilterMode.Bilinear,
                        wrapModeU = g.Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                    };
                    px = new Color32[g.N];
                    scar = new float[g.N]; crater = new float[g.N];
                    Shader.SetGlobalTexture(GroundTex, tex);
                }
                epoch = world.Epoch;
                urbanRev = bfRev = wxRev = -1;
                resized = true;
            }
            if (urbanRev == urbanRevision && bfRev == bfRevision && wxRev == wxRevision) return false;
            bool bfChanged = bfRev != bfRevision;
            urbanRev = urbanRevision; bfRev = bfRevision; wxRev = wxRevision;
            if (bfChanged && bf != null)
            {
                System.Array.Clear(scar, 0, scar.Length);
                System.Array.Clear(crater, 0, crater.Length);
                foreach (var t in bf.Intensity) if (t.Tile >= 0 && t.Tile < scar.Length) scar[t.Tile] = Mathf.Clamp01(t.Value / 4f);
                foreach (var c in bf.Craters) if (c.Tile >= 0 && c.Tile < crater.Length) crater[c.Tile] = Mathf.Clamp01(c.Depth / 3f);
                System.Array.Clear(ash, 0, ash.Length); System.Array.Clear(blaze, 0, blaze.Length); System.Array.Clear(litter, 0, litter.Length);
                foreach (var b in bf.Burnt)
                {
                    if (b.Tile < 0 || b.Tile >= ash.Length) continue;
                    if (b.Burnt) ash[b.Tile] = b.Stage <= 1 ? 1f : b.Stage == 2 ? .55f : .2f;
                    litter[b.Tile] = b.Dir >= 0 ? (b.Stage <= 2 ? 1f : .4f) : b.Stage <= 1 ? .5f : .2f;
                }
                foreach (var f in bf.Burning) if (f.Tile >= 0 && f.Tile < blaze.Length) { blaze[f.Tile] = Mathf.Clamp01(f.Value / 3f); ash[f.Tile] = Mathf.Max(ash[f.Tile], .35f + .3f * blaze[f.Tile]); }
                for (int i = 0; i < g.N; i++) firePx[i] = new Color32((byte)(ash[i] * 255), (byte)(blaze[i] * 255), (byte)(litter[i] * 255), 0);
                fireTex.SetPixels32(firePx);
                fireTex.Apply(false, false);
            }
            for (int i = 0; i < g.N; i++)
            {
                byte wet = wx != null ? (byte)(wx.Sample(wx.Wet, i, g.W) * 255) : (byte)0;
                px[i] = new Color32(world.IsUrban(i) ? (byte)255 : (byte)0, (byte)(scar[i] * 255), wet, (byte)(crater[i] * 255));
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return bfChanged || resized;
        }

        /// <summary>Is the hex burning (as last drawn)? For effects that react to the fire.</summary>
        public float BlazeAt(int tile) => tile >= 0 && tile < blaze.Length ? blaze[tile] : 0f;

        public void Dispose() { if (tex != null) Object.Destroy(tex); if (fireTex != null) Object.Destroy(fireTex); }
    }
}
