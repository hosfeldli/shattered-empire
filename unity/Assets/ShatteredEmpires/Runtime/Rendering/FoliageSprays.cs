using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// fb/treepass (2026-12-30): the leaf sprays of the fourth-generation broadleaves and bushes. Loads FoliageAtlas3 (the top left
    /// 1024 square holds the sprays, tools/blender/leaf_sprays.py; the rest is FoliageAtlas2's bark, spruce and ferns) and FoliageLeafN
    /// (the sprays' own normals and thickness) into the tree material, and builds the atlas's mip chain.
    /// Look development: <c>-treepass-dir=&lt;folder&gt;</c> reads F4_*.bytes, FoliageAtlas3.png, FoliageLeafN.png and tune.txt (lines of
    /// "_Property x y z w" for the tree material) from a folder instead, so a model or leaf change needs no new build.
    /// </summary>
    public static class FoliageSprays
    {
        public const float Cutoff = .35f;
        /// <summary>The sprays are in the tree material (the F4 trees, their seasons and their snow are on).</summary>
        public static bool On { get; private set; }
        static string devDir;
        static bool devLooked;
        static string DevDir
        {
            get
            {
                if (devLooked) return devDir;
                devLooked = true;
                foreach (var a in Environment.GetCommandLineArgs())
                    if (a.StartsWith("-treepass-dir=", StringComparison.Ordinal)) devDir = a.Substring("-treepass-dir=".Length);
                if (devDir != null && !Directory.Exists(devDir)) devDir = null;
                return devDir;
            }
        }

        public static byte[] DevModel(string name)
        {
            if (DevDir == null) return null;
            var path = Path.Combine(DevDir, name + ".bytes");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        static Texture2D DevTexture(string name, bool linear, bool leafMips)
        {
            if (DevDir == null) return null;
            var path = Path.Combine(DevDir, name + ".png");
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = name + " (dev)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = leafMips ? 4 : 2 };
            t.LoadImage(File.ReadAllBytes(path), false);
            if (leafMips) BuildMips(t);
            t.Apply(!leafMips, true);
            return t;
        }

        public static void Apply(Material m)
        {
            var atlas = DevTexture("FoliageAtlas3", false, true) ?? Resources.Load<Texture2D>("Textures/FoliageAtlas3");
            var leafN = DevTexture("FoliageLeafN", true, false) ?? Resources.Load<Texture2D>("Textures/FoliageLeafN");
            if (atlas == null || leafN == null) return;
            m.SetTexture("_LeavesTex", atlas);
            m.SetTexture("_LeafNTex", leafN);
            m.SetFloat("_TreePass", 1f);
            On = true;
            Tune(m, "tune.txt");
        }

        /// <summary>Look development: material vectors from a text file in the dev folder ("_Property x [y z w]" a line).</summary>
        public static void Tune(Material m, string file)
        {
            if (DevDir == null || m == null) return;
            var path = Path.Combine(DevDir, file);
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2 || p[0][0] != '_') continue;
                var v = Vector4.zero;
                for (int k = 0; k < 4 && k + 1 < p.Length; k++) if (float.TryParse(p[k + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) v[k] = f;
                if (p.Length == 2) m.SetFloat(p[0], v.x); else m.SetVector(p[0], v);
            }
        }

        // ---------------------------------------------------------------- mips
        /// <summary>
        /// The atlas's mip chain: colour averaged by coverage (no dark or pale fringes), and in every 512 cell of the leaf half the
        /// alpha of each mip scaled so that the share of the cell over the cutoff stays that of the full-size leaves: a spray of a
        /// hundred leaves drawn sixteen pixels wide keeps its density and its broken outline instead of melting to a disc or to dust.
        /// </summary>
        public static void BuildMips(Texture2D t)
        {
            int w = t.width, h = t.height;
            const int cell = 512;
            var src = t.GetPixels(0);
            for (int k = 0; k < src.Length; k++) src[k] = new Color(Lin(src[k].r), Lin(src[k].g), Lin(src[k].b), src[k].a);
            var t0 = src; var twigWant = new float[2];
            int cx = Mathf.Max(1, w / cell), cy = Mathf.Max(1, h / cell);
            var want = new float[cx * cy];
            for (int c = 0; c < want.Length; c++) want[c] = Coverage(src, w, c % cx * cell, c / cx * cell, Mathf.Min(cell, w), 1f);
            for (int mip = 1; mip < t.mipmapCount; mip++)
            {
                int pw = w, ph = h;
                w = Mathf.Max(1, w / 2); h = Mathf.Max(1, h / 2);
                var dst = new Color[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float r = 0, g = 0, b = 0, a = 0, wsum = 0;
                        for (int j = 0; j < 4; j++)
                        {
                            var p = src[Mathf.Min(ph - 1, y * 2 + (j >> 1)) * pw + Mathf.Min(pw - 1, x * 2 + (j & 1))];
                            float k = p.a + 1f / 512f;
                            r += p.r * k; g += p.g * k; b += p.b * k; wsum += k; a += p.a;
                        }
                        dst[y * w + x] = new Color(r / wsum, g / wsum, b / wsum, a * .25f);
                    }
                int size = cell >> mip;
                var outp = (Color[])dst.Clone();
                if (size >= 2)
                    for (int c = 0; c < want.Length; c++)
                    {
                        if (want[c] < .02f || want[c] > .98f) continue;   // empty or solid (bark)
                        int x0 = c % cx * size, y0 = c / cx * size;
                        float lo = .25f, hi = 6f;
                        for (int it = 0; it < 14; it++) { float mid = (lo + hi) * .5f; if (Coverage(dst, w, x0, y0, size, mid) < want[c]) lo = mid; else hi = mid; }
                        float s = (lo + hi) * .5f;
                        for (int y = y0; y < y0 + size; y++) for (int x = x0; x < x0 + size; x++) outp[y * w + x].a = Mathf.Clamp01(dst[y * w + x].a * s);
                    }
                // the winter twigs (build_trees4.py TWIGS): thin lines, so their share of the cell may grow a little with distance
                foreach (var rc in Twigs)
                {
                    int s0 = rc.z >> mip, x0 = rc.x >> mip, y0 = rc.y >> mip;
                    if (s0 < 5 || t.width != 2048) continue;
                    if (mip == 1) twigWant[rc.x > 0 ? 1 : 0] = Coverage(t0, 2048, rc.x, rc.y, rc.z, 1f);
                    float goal = twigWant[rc.x > 0 ? 1 : 0] * Mathf.Lerp(1f, 1.8f, mip / 4f), lo = .25f, hi = 8f;
                    for (int it = 0; it < 14; it++) { float mid = (lo + hi) * .5f; if (Coverage(dst, w, x0, y0, s0, mid) < goal) lo = mid; else hi = mid; }
                    float s = (lo + hi) * .5f;
                    for (int y = y0; y < y0 + s0; y++) for (int x = x0; x < x0 + s0; x++) outp[y * w + x].a = Mathf.Clamp01(dst[y * w + x].a * s);
                }
                src = dst;   // the next mip averages the true coverage, not the scaled one
                var px = new Color[outp.Length];
                for (int k = 0; k < px.Length; k++) px[k] = new Color(Gam(outp[k].r), Gam(outp[k].g), Gam(outp[k].b), outp[k].a);
                t.SetPixels(px, mip);
            }
        }

        static readonly Vector3Int[] Twigs = { new Vector3Int(0, 704, 320), new Vector3Int(320, 704, 320) };   // x, y, size

        static float Coverage(Color[] p, int w, int x0, int y0, int size, float scale)
        {
            int n = 0;
            for (int y = y0; y < y0 + size; y++) for (int x = x0; x < x0 + size; x++) if (p[y * w + x].a * scale > Cutoff) n++;
            return n / (float)(size * size);
        }
        static float Lin(float c) => c <= .04045f ? c / 12.92f : Mathf.Pow((c + .055f) / 1.055f, 2.4f);
        static float Gam(float c) => c <= .0031308f ? c * 12.92f : 1.055f * Mathf.Pow(c, 1f / 2.4f) - .055f;
    }
}
