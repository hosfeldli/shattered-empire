using System;
using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Cities;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>Where the obstacle field lies (no containers: a job copies it). N = 0: no field.</summary>
    public struct MireObstParams
    {
        public float Cx, Cz, Cs, Period;
        public int N;
        public bool Wrap;
    }

    /// <summary>
    /// 2026-12-20 (mirepile; the user: "make the mire pile around trees and buildings and walls"): a coarse signed
    /// distance field of what stands on the ground round the camera's focus, which the Mire's heap banks up against
    /// (MireHeap.Bank, SE/MireSlick's MireBank: the two sample the same cells, so the drawn drift and the creatures on it
    /// agree) and which the creatures press against, climb and never pass through (MireBodies).
    /// A square window of <see cref="Size"/>² cells of <see cref="Cell"/> world units (1.5 m: ~770 m across) centred on
    /// the focus; each cell holds (signed distance to the nearest obstacle in metres, negative inside one; that
    /// obstacle's height in metres). Sources: the drawn city (CityRenderer.CollectObstacles: buildings, base models,
    /// walls, fences, sandbags, ruins, street trees) and the terrain's trees (TerrainRenderer.TreePoints). Rebuilt only
    /// when the city or the trees changed (at most once a second) or the focus moved a fifth of the window, in a Burst job
    /// over a frame; the shader reads the cells from a float texture uploaded once per rebuild.
    /// </summary>
    public sealed class MireObstacles : IDisposable
    {
        public const int Size = 512;
        public const float Cell = .06f;
        const float TreeHeight = 6f;   // metres of trunk a body can climb before the crown

        static readonly int TexId = Shader.PropertyToID("_MireObst"), RectId = Shader.PropertyToID("_MireObstRect");

        /// <summary>The live field: (signed distance m, height m) per cell, row-major (v = map z).</summary>
        public NativeArray<float2> Cells;
        public MireObstParams Params;
        /// <summary>fb/tidemass: the uploaded field (the GPU crowd samples it), null before the first build.</summary>
        public Texture Texture => tex;
        /// <summary>Diagnostics: obstacles and trees in the last build, its main-thread collect time (ms), builds so far.</summary>
        public int Obstacles, Trees, Builds;
        public double CollectMs;

        NativeArray<float2> back;
        NativeArray<Obs> obs;
        NativeArray<int> seedA, seedB;
        NativeArray<float> height;
        JobHandle job;
        bool running;
        MireObstParams pending;
        Texture2D tex;
        readonly List<MireObstacle> list = new List<MireObstacle>(4096);
        readonly float3[] treeBuf = new float3[24576];
        int citySig = int.MinValue, treeVer = int.MinValue;
        float builtX = float.NaN, builtZ, nextAt;

        struct Obs { public float2 C, U; public float Hw, Hd, H; }

        public MireObstacles()
        {
            Cells = new NativeArray<float2>(1, Allocator.Persistent);
            Cells[0] = new float2(99f, 0f);
            Shader.SetGlobalVector(RectId, Vector4.zero);
        }

        /// <summary>Per frame (while the Mire is drawn): finish a build, or start one when something changed.</summary>
        public void Update(WorldModel world, CityRenderer city, Landscape.TerrainRenderer terrain, Vector3 focus, float time)
        {
            if (running)
            {
                if (!job.IsCompleted) return;
                job.Complete(); running = false;
                (Cells, back) = (back, Cells);
                Params = pending;
                if (tex == null)
                {
                    tex = new Texture2D(Size, Size, TextureFormat.RGFloat, false, true) { name = "Mire obstacles", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                }
                tex.SetPixelData(Cells, 0);
                tex.Apply(false, false);
                Shader.SetGlobalTexture(TexId, tex);
                Shader.SetGlobalVector(RectId, new Vector4(Params.Cx, Params.Cz, Params.Cs, Params.N));
                Builds++;
                return;
            }
            if (world == null || !world.Ready) return;
            var g = world.Grid;
            float fx = g.Wrap ? g.BaseX(focus.x) : focus.x, fz = focus.z;
            float span = Size * Cell;
            bool moved = float.IsNaN(builtX) || Mathf.Abs(g.DxWrap(builtX, fx)) > span * .2f || Mathf.Abs(fz - builtZ) > span * .2f;
            int cs = city != null ? city.ObstacleSignature : 0, tv = terrain != null ? terrain.TreeVersion : 0;
            bool changed = cs != citySig || tv != treeVer;
            if (!moved && !(changed && time >= nextAt)) return;
            if (moved && time < nextAt - .75f) return;   // a fast pan: at most four builds a second
            citySig = cs; treeVer = tv; builtX = fx; builtZ = fz; nextAt = time + 1f;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            float half = span * .5f;
            city?.CollectObstacles(fx, fz, half, list, 60000);
            int trees = terrain != null ? terrain.TreePoints(fx, fz, half * 1.42f, treeBuf) : 0;
            int n = list.Count + trees;
            if (!obs.IsCreated || obs.Length < n)
            {
                if (obs.IsCreated) obs.Dispose();
                obs = new NativeArray<Obs>(Mathf.Max(1024, Mathf.NextPowerOfTwo(n)), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            const float M = 25f;   // metres a world unit
            int k = 0;
            // window-local map coordinates (x relative to the focus, wrap-aware), heights in metres
            foreach (var o in list)
                obs[k++] = new Obs { C = new float2(g.DxWrap(fx, o.C.x), o.C.y - fz), U = o.U, Hw = o.Hw, Hd = o.Hd, H = o.Height * M };
            for (int i = 0; i < trees; i++)
            {
                float3 t = treeBuf[i];
                float r = Mathf.Max(.012f, t.z);
                obs[k++] = new Obs { C = new float2(g.DxWrap(fx, t.x), t.y - fz), U = new float2(1f, 0f), Hw = r, Hd = r, H = TreeHeight };
            }
            Obstacles = list.Count; Trees = trees;
            int cells = Size * Size;
            if (!back.IsCreated || back.Length != cells)
            {
                // (after the first build, back is the one-cell placeholder the field started with)
                if (back.IsCreated) back.Dispose();
                back = new NativeArray<float2>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            if (!seedA.IsCreated)
            {
                seedA = new NativeArray<int>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                seedB = new NativeArray<int>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                height = new NativeArray<float>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            pending = new MireObstParams { Cx = fx, Cz = fz, Cs = Cell, N = Size, Period = g.Period, Wrap = g.Wrap };
            job = new BuildJob { Obs = obs, Count = k, N = Size, Cs = Cell, Out = back, SeedIn = seedA, SeedOut = seedB, Height = height }.Schedule();
            running = true;
            CollectMs = sw.Elapsed.TotalMilliseconds;
        }

        public void Dispose()
        {
            job.Complete(); running = false;
            if (Cells.IsCreated) Cells.Dispose();
            if (back.IsCreated) back.Dispose();
            if (obs.IsCreated) obs.Dispose();
            if (seedA.IsCreated) seedA.Dispose();
            if (seedB.IsCreated) seedB.Dispose();
            if (height.IsCreated) height.Dispose();
            if (tex != null) UnityEngine.Object.Destroy(tex);
            Shader.SetGlobalVector(RectId, Vector4.zero);
        }

        // ------------------------------------------------------------------ the field (Burst)

        [BurstCompile]
        struct BuildJob : IJob
        {
            [ReadOnly] public NativeArray<Obs> Obs;
            public int Count, N;
            public float Cs;
            public NativeArray<float2> Out;
            public NativeArray<int> SeedIn, SeedOut;   // per cell: the nearest inside cell (SeedIn), the nearest outside cell (SeedOut)
            public NativeArray<float> Height;

            public void Execute()
            {
                int cells = N * N;
                for (int i = 0; i < cells; i++) Height[i] = -1f;
                float h0 = N * .5f;
                // rasterise: a cell is inside when its centre lies within the rectangle grown by half a cell (so a wall
                // thinner than a cell still makes an unbroken line); the tallest obstacle wins
                for (int o = 0; o < Count; o++)
                {
                    var b = Obs[o];
                    float2 u = b.U, v = new float2(-u.y, u.x);
                    float hw = b.Hw + Cs * .5f, hd = b.Hd + Cs * .5f;
                    float ex = math.abs(u.x) * hw + math.abs(v.x) * hd, ez = math.abs(u.y) * hw + math.abs(v.y) * hd;
                    int i0 = math.max(0, (int)math.floor((b.C.x - ex) / Cs + h0)), i1 = math.min(N - 1, (int)math.floor((b.C.x + ex) / Cs + h0));
                    int j0 = math.max(0, (int)math.floor((b.C.y - ez) / Cs + h0)), j1 = math.min(N - 1, (int)math.floor((b.C.y + ez) / Cs + h0));
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            float2 q = new float2((i + .5f - h0) * Cs, (j + .5f - h0) * Cs) - b.C;
                            if (math.abs(math.dot(q, u)) > hw || math.abs(math.dot(q, v)) > hd) continue;
                            int c = j * N + i;
                            Height[c] = math.max(Height[c], math.max(.01f, b.H));
                        }
                }
                // nearest inside cell for every cell, and nearest outside cell (8-neighbour vector propagation, two sweeps)
                for (int i = 0; i < cells; i++) { bool inside = Height[i] >= 0f; SeedIn[i] = inside ? i : -1; SeedOut[i] = inside ? -1 : i; }
                Sweep(SeedIn); Sweep(SeedOut);
                const float M = 25f;
                for (int c = 0; c < cells; c++)
                {
                    if (Height[c] >= 0f)
                    {
                        int s = SeedOut[c];
                        float d = s < 0 ? 50f : math.max(0f, Dist(c, s) - .5f) * Cs * M;
                        Out[c] = new float2(-d, Height[c]);
                    }
                    else
                    {
                        int s = SeedIn[c];
                        Out[c] = s < 0 ? new float2(99f, 0f) : new float2(math.max(0f, Dist(c, s) - .5f) * Cs * M, Height[s]);
                    }
                }
            }

            float Dist(int a, int b)
            {
                int ax = a % N, ay = a / N, bx = b % N, by = b / N;
                float dx = ax - bx, dy = ay - by;
                return math.sqrt(dx * dx + dy * dy);
            }

            void Try(NativeArray<int> seed, int c, int x, int y)
            {
                if (x < 0 || y < 0 || x >= N || y >= N) return;
                int s = seed[y * N + x];
                if (s < 0) return;
                int cur = seed[c];
                if (cur < 0 || Dist(c, s) < Dist(c, cur)) seed[c] = s;
            }

            void Sweep(NativeArray<int> seed)
            {
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++) { int c = y * N + x; Try(seed, c, x - 1, y); Try(seed, c, x - 1, y - 1); Try(seed, c, x, y - 1); Try(seed, c, x + 1, y - 1); }
                    for (int x = N - 1; x >= 0; x--) { int c = y * N + x; Try(seed, c, x + 1, y); }
                }
                for (int y = N - 1; y >= 0; y--)
                {
                    for (int x = N - 1; x >= 0; x--) { int c = y * N + x; Try(seed, c, x + 1, y); Try(seed, c, x + 1, y + 1); Try(seed, c, x, y + 1); Try(seed, c, x - 1, y + 1); }
                    for (int x = 0; x < N; x++) { int c = y * N + x; Try(seed, c, x - 1, y); }
                }
            }
        }

        // ------------------------------------------------------------------ sampling (Burst-safe; SE/MireSlick MireObstSample)

        /// <summary>
        /// The field at map point m: (signed distance m, obstacle height m), bilinear over the cells; fade 0..1 falls to 0
        /// over the window's outer 6 % (and is 0 outside it or with no field).
        /// </summary>
        public static float2 Sample(in NativeArray<float2> cells, in MireObstParams p, float2 m, out float fade)
        {
            fade = 0f;
            if (p.N <= 0) return new float2(99f, 0f);
            float dx = m.x - p.Cx;
            if (p.Wrap) dx -= p.Period * math.round(dx / p.Period);
            float u = dx / p.Cs + p.N * .5f - .5f, v = (m.y - p.Cz) / p.Cs + p.N * .5f - .5f;
            float edge = math.min(math.min(u, v), math.min(p.N - 1 - u, p.N - 1 - v));
            fade = math.saturate(edge / (p.N * .06f));
            if (fade <= 0f) return new float2(99f, 0f);
            int iu = (int)math.floor(u), iv = (int)math.floor(v);
            float fu = u - iu, fv = v - iv;
            int iu1 = math.min(iu + 1, p.N - 1), iv1 = math.min(iv + 1, p.N - 1);
            iu = math.max(iu, 0); iv = math.max(iv, 0);
            float2 a = cells[iv * p.N + iu], b = cells[iv * p.N + iu1], c = cells[iv1 * p.N + iu], d = cells[iv1 * p.N + iu1];
            return math.lerp(math.lerp(a, b, fu), math.lerp(c, d, fu), fv);
        }
    }
}
