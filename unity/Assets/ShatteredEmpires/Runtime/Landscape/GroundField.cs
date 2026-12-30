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
        // b = felled timber and forest litter, a = how charred the standing trees are (2026-12-19: grows while the hex burns,
        // InstancedLit darkens foliage toward black by it). Same size and filtering as the ground texture. visfix 2026-12-19:
        // a hex that has just burnt out smoulders for SmoulderSeconds: g carries its glow (up to SmoulderGlow, under any blaze),
        // so the terrain shows ember glints in the ash cracks that die away as the ground cools to dull ash.
        static readonly int FireTex = Shader.PropertyToID("_SE_FireTex");
        Texture2D tex, fireTex;
        Color32[] px, firePx;
        float[] ash = new float[0], blaze = new float[0], litter = new float[0], charT = new float[0];
        // 2026-12-19: hexes whose trees are charring (burning) or recovering their colour (fire out), ticked a few times a second
        readonly System.Collections.Generic.List<int> charring = new System.Collections.Generic.List<int>();
        bool[] charListed = new bool[0];
        float charClock;
        /// <summary>Seconds a full blaze takes to char a hex's standing trees black (the server's fuel lasts ~60-150 s).</summary>
        public const float CharSeconds = 45f;   // fb/firelook: 30; a tree's crown fire now lasts its char window (EffectsRenderer.ForestBodies), as long as the front takes to reach the next hex
        /// <summary>visfix 2026-12-19: seconds a burnt-out hex smoulders, and its glow (in g) when the fire has just gone out.</summary>
        public const float SmoulderSeconds = 150f, SmoulderGlow = 0f;   // user 2026-12-19: smouldering ash glowed like lava; it is dark ash now (wisps and rare glints are particles)
        float[] smoulder = new float[0];
        readonly System.Collections.Generic.List<int> smouldering = new System.Collections.Generic.List<int>(), wasBurning = new System.Collections.Generic.List<int>();
        /// <summary>Hexes smouldering now (EffectsRenderer.Wildfire: wisps and ember glints); read only.</summary>
        public System.Collections.Generic.List<int> SmoulderTiles => smouldering;
        /// <summary>Smoulder 0..1 by tile (1: just burnt out).</summary>
        public float[] SmoulderLevel => smoulder;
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
                    ash = new float[g.N]; blaze = new float[g.N]; litter = new float[g.N]; charT = new float[g.N]; charListed = new bool[g.N];
                    charring.Clear();
                    smoulder = new float[g.N]; smouldering.Clear();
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
                if (epoch != world.Epoch) { System.Array.Clear(charT, 0, charT.Length); System.Array.Clear(charListed, 0, charListed.Length); charring.Clear(); System.Array.Clear(smoulder, 0, smoulder.Length); smouldering.Clear(); }
                epoch = world.Epoch;
                urbanRev = bfRev = wxRev = -1;
                resized = true;
            }
            TickChar(Time.deltaTime * SimRate);
            if (urbanRev == urbanRevision && bfRev == bfRevision && wxRev == wxRevision) return false;
            bool bfChanged = bfRev != bfRevision;
            urbanRev = urbanRevision; bfRev = bfRevision; wxRev = wxRevision;
            if (bfChanged && bf != null)
            {
                System.Array.Clear(scar, 0, scar.Length);
                System.Array.Clear(crater, 0, crater.Length);
                foreach (var t in bf.Intensity) if (t.Tile >= 0 && t.Tile < scar.Length) scar[t.Tile] = Mathf.Clamp01(t.Value / 4f);
                foreach (var c in bf.Craters) if (c.Tile >= 0 && c.Tile < crater.Length) crater[c.Tile] = Mathf.Clamp01(c.Depth / 3f);
                // the hexes burning until now (all of them are on the charring list): those that are out now smoulder
                wasBurning.Clear();
                foreach (var t in charring) if (blaze[t] > 0f) wasBurning.Add(t);
                System.Array.Clear(ash, 0, ash.Length); System.Array.Clear(blaze, 0, blaze.Length); System.Array.Clear(litter, 0, litter.Length);
                foreach (var b in bf.Burnt)
                {
                    if (b.Tile < 0 || b.Tile >= ash.Length) continue;
                    if (b.Burnt) ash[b.Tile] = b.Stage <= 1 ? 1f : b.Stage == 2 ? .55f : .2f;
                    litter[b.Tile] = b.Dir >= 0 ? (b.Stage <= 2 ? 1f : .4f) : b.Stage <= 1 ? .5f : .2f;
                }
                foreach (var f in bf.Burning)
                    if (f.Tile >= 0 && f.Tile < blaze.Length)
                    {
                        blaze[f.Tile] = Mathf.Clamp01(f.Value / 3f); ash[f.Tile] = Mathf.Max(ash[f.Tile], .35f + .3f * blaze[f.Tile]);
                        if (!charListed[f.Tile]) { charListed[f.Tile] = true; charring.Add(f.Tile); }
                    }
                foreach (var t in wasBurning)
                    if (blaze[t] <= 0f && ash[t] >= .5f)
                    {
                        if (smoulder[t] <= 0f) smouldering.Add(t);
                        smoulder[t] = 1f;
                    }
                for (int i = 0; i < g.N; i++) firePx[i] = new Color32((byte)(ash[i] * 255), FireGlow(i), (byte)(litter[i] * 255), (byte)(charT[i] * 255));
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

        /// <summary>
        /// 2026-12-19 (verification: burning trees stayed green): the trees of a burning hex char over
        /// <see cref="CharSeconds"/> (faster in a full blaze), so the canopy browns and blackens before it burns out into the
        /// charred snags the terrain draws; when the fire goes out the char fades again (by then the chunk has rebuilt the hex:
        /// snags on ash, or the unburnt trees of a doused hex). Only the hexes concerned are walked, four times a second, and
        /// the small fire texture is re-sent only then.
        /// </summary>
        void TickChar(float dt)
        {
            if (charring.Count == 0 && smouldering.Count == 0 || fireTex == null) return;
            charClock += dt;
            if (charClock < .25f) return;
            float step = charClock / CharSeconds;
            charClock = 0;
            for (int k = charring.Count - 1; k >= 0; k--)
            {
                int t = charring[k];
                if (t >= charT.Length) { charring.RemoveAt(k); continue; }
                if (blaze[t] > 0f) charT[t] = Mathf.Min(1f, charT[t] + step * (.6f + .8f * blaze[t]));
                else charT[t] = Mathf.Max(0f, charT[t] - step * 3f);
                firePx[t].a = (byte)(charT[t] * 255);
                if (charT[t] <= 0f) { charListed[t] = false; charring[k] = charring[charring.Count - 1]; charring.RemoveAt(charring.Count - 1); }
            }
            // smouldering ground cools: its glow dies away over SmoulderSeconds (a hex that catches again blazes instead)
            float cool = step * CharSeconds / SmoulderSeconds;
            for (int k = smouldering.Count - 1; k >= 0; k--)
            {
                int t = smouldering[k];
                if (t >= smoulder.Length) { smouldering.RemoveAt(k); continue; }
                smoulder[t] = blaze[t] > 0f ? 0f : Mathf.Max(0f, smoulder[t] - cool);
                firePx[t].g = FireGlow(t);
                if (smoulder[t] <= 0f) { smouldering[k] = smouldering[smouldering.Count - 1]; smouldering.RemoveAt(smouldering.Count - 1); }
            }
            fireTex.SetPixels32(firePx);
            fireTex.Apply(false, false);
        }

        /// <summary>g of the fire texture: the blaze, or the glow of smouldering ash.</summary>
        byte FireGlow(int t) => (byte)(Mathf.Max(blaze[t], smoulder[t] * (PerfFlags.OffBurnFront ? SmoulderGlow : 0f)) * 255);
        /// <summary>fb/firelook: a weak smoulder value in g (below any blaze's third) that the terrain draws only as a few
        /// dim spots breathing in fresh ash (Terrain.shader burn front), never as the glowing sheet the user disliked.</summary>
        const float SmoulderSpots = .12f;

        /// <summary>fb/firelook: how charred the hex's standing trees are, 0..1 (a of the fire texture): the crown fires burn
        /// through its window and die as it fills.</summary>
        public float CharAt(int tile) => tile >= 0 && tile < charT.Length ? charT[tile] : 0f;
        /// <summary>fb/firelook: the game's rate (0 paused, 2 at 2x): the trees char on the game's clock, as their flames burn.</summary>
        public float SimRate = 1f;
        /// <summary>fb/firelook: a hex's ash 0..1 (1 burnt out, .55 / .2 later stages, .35+ burning; 0 unburnt).</summary>
        public float AshAt(int tile) => tile >= 0 && tile < ash.Length ? ash[tile] : 0f;

        /// <summary>Is the hex burning (as last drawn)? For effects that react to the fire.</summary>
        public float BlazeAt(int tile) => tile >= 0 && tile < blaze.Length ? blaze[tile] : 0f;

        public void Dispose() { if (tex != null) Object.Destroy(tex); if (fireTex != null) Object.Destroy(fireTex); }
    }
}
