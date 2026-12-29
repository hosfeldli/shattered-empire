using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// fb/terrainlook (2026-12-28, user: map relief should read clearly from the command camera, with nothing that hinders
    /// gameplay): the lie of the land for the terrain shader, so gentle, drivable hills read from above through shading alone
    /// (Terrain.shader, SECommon SE_Relief*). One small per-hex texture (RGHalf, same mapping and sampler as the ground
    /// texture): r = the hex's height less its surround over about two hexes (local hollows and crests), g = less its surround
    /// over about six hexes (dales, valleys and broad rises), both in world units, signed (negative in a hollow). Water hexes
    /// read 0 and are left out of their neighbours' surround, so coasts and lake shores are not lit as crests. A river hex
    /// counts at its bank height (its channel already shows). Built off the main thread when the ground changes (load,
    /// earthworks), at most every <see cref="MinInterval"/> seconds; nothing per frame otherwise.
    /// <c>-perf-off relief</c> leaves the shading off (the old look; no texture, no work).
    /// </summary>
    public sealed class ReliefField : System.IDisposable
    {
        static readonly int ReliefTex = Shader.PropertyToID("_SE_ReliefTex");
        static readonly int ReliefParams = Shader.PropertyToID("_SE_ReliefParams");
        /// <summary>Shader strengths: y hillshade (extra slope the sun sees on gentle ground), z hollow shade, w height tint.</summary>
        public float Hillshade = 1.6f, Hollow = 1f, Tint = 1f;
        public const float MinInterval = 1.5f;
        const int FinePasses = 3, BroadPasses = 14;
        // the top of the server's lowland relief band (elevation .34 * 3.2 + .05): hills and mountains are levelled to it, so their feet
        // are not shaded as hollows
        const float LowlandTop = 1.14f;

        Texture2D tex;
        ushort[] pixels;
        float[] src, a, b, fine, broad;
        byte[] land;
        int[] nb;
        int n, geometry = -1, epoch = -1;
        float lastBuild = -99f;
        System.Threading.Tasks.Task job;
        bool uploaded;

        public void Update(WorldModel world)
        {
            if (PerfFlags.OffRelief || world == null || !world.Ready)
            {
                Shader.SetGlobalVector(ReliefParams, Vector4.zero);
                return;
            }
            var g = world.Grid;
            if (job != null)
            {
                if (!job.IsCompleted) return;
                bool ok = !job.IsFaulted;
                job = null;
                if (ok && tex != null && tex.width == g.W && tex.height == g.H)
                {
                    tex.SetPixelData(pixels, 0);
                    tex.Apply(false, false);
                    uploaded = true;
                }
            }
            if (tex == null || tex.width != g.W || tex.height != g.H)
            {
                if (tex != null) Object.Destroy(tex);
                tex = new Texture2D(g.W, g.H, TextureFormat.RGHalf, false, true)
                {
                    name = "SE relief", filterMode = FilterMode.Bilinear,
                    wrapModeU = g.Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                };
                n = g.N;
                pixels = new ushort[n * 2];
                src = new float[n]; a = new float[n]; b = new float[n]; fine = new float[n]; broad = new float[n]; land = new byte[n];
                nb = g.Nb;
                geometry = epoch = -1;
                uploaded = false;
                Shader.SetGlobalTexture(ReliefTex, tex);
            }
            Shader.SetGlobalVector(ReliefParams, uploaded ? new Vector4(1f, Hillshade, Hollow, Tint) : Vector4.zero);
            if (geometry == world.GeometryRevision && epoch == world.Epoch) return;
            if (Time.unscaledTime - lastBuild < MinInterval && epoch == world.Epoch) return;
            geometry = world.GeometryRevision; epoch = world.Epoch; lastBuild = Time.unscaledTime;
            // snapshot the inputs on the main thread; the blur runs on a worker
            var height = world.Height; var known = world.Known;
            for (int i = 0; i < n; i++)
            {
                bool wet = known[i] == 0 || world.IsSea(i) || world.IsLake(i);
                land[i] = wet ? (byte)0 : (byte)1;
                src[i] = wet ? 0f : Mathf.Min(height[i] + (world.IsRiver(i) ? WorldModel.RiverDepth : 0f), LowlandTop);
            }
            job = System.Threading.Tasks.Task.Run(Build);
        }

        void Build()
        {
            // surround: repeated neighbour averaging over land hexes only (a hex-graph blur, so wrap and the offset rows are exact)
            System.Array.Copy(src, a, n);
            for (int pass = 1; pass <= BroadPasses; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    if (land[i] == 0) { b[i] = 0f; continue; }
                    float total = a[i], w = 1f;
                    int o = i * 6;
                    for (int d = 0; d < 6; d++) { int j = nb[o + d]; if (j >= 0 && land[j] != 0) { total += a[j]; w += 1f; } }
                    b[i] = total / w;
                }
                (a, b) = (b, a);
                if (pass == FinePasses) System.Array.Copy(a, fine, n);
            }
            System.Array.Copy(a, broad, n);
            for (int i = 0; i < n; i++)
            {
                float r = land[i] != 0 ? src[i] - fine[i] : 0f, gg = land[i] != 0 ? src[i] - broad[i] : 0f;
                // (Unity.Mathematics: plain C#, safe off the main thread)
                pixels[i * 2] = (ushort)Unity.Mathematics.math.f32tof16(Mathf.Clamp(r, -4f, 4f));
                pixels[i * 2 + 1] = (ushort)Unity.Mathematics.math.f32tof16(Mathf.Clamp(gg, -4f, 4f));
            }
        }

        public void Dispose()
        {
            try { job?.Wait(); } catch { }
            if (tex != null) Object.Destroy(tex);
            Shader.SetGlobalVector(ReliefParams, Vector4.zero);
        }
    }
}
