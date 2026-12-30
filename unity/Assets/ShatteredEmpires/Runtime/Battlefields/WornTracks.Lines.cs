using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// fb/groundfix (2026-12-29, user: "The worn traffic lines also aren't seamless, there are segments that are disconnected,
    /// that's not how it should look."): the worn tracks as continuous ribbons instead of a decal per hex segment.
    /// - A graph of the worn edges: a node at every worn edge's midpoint (shared by the two hexes) and at the centre of a hex
    ///   where tracks meet, turn sharply or end; a hex a track just passes through links its two midpoints directly (the chord
    ///   the woods are cut along, ChunkMeshJob.OnLane).
    /// - Its chains (between ends and junctions, or closed loops) become polylines, unwrapped across the world seam, smoothed
    ///   with a centripetal Catmull-Rom spline and swept into one draped ribbon mesh: the width, tint, opacity and trail-to-road
    ///   blend ease along the line from node to node instead of stepping per hex; a free end fades out over half a unit; a
    ///   junction (Y or X) ends its branches at the hex centre under one trodden patch.
    /// - One mesh for the whole map, independent of the terrain chunks (no seams), rebuilt only when the rows change; drawn as
    ///   a single identity instance (SE/WornTrack) so it gets the world-wrap images. Off: <c>-perf-off trackline</c>.
    /// </summary>
    public sealed partial class WornTracks
    {
        const float Step = .1f, FadeLen = .5f, VRepeat = 1.1f;
        Mesh ribbonMesh;
        Material ribbonMat;
        Texture2D trailLoop, roadLoop;
        InstanceBatch ribbon;
        /// <summary>Diagnostics: polylines in the ribbon mesh.</summary>
        public int Lines { get; private set; }

        readonly Dictionary<long, int> nodeOf = new Dictionary<long, int>();
        readonly List<float2> nodePos = new List<float2>();
        readonly List<float> nodeLvl = new List<float>();
        readonly List<int2> gEdges = new List<int2>();
        readonly List<int> pts = new List<int>();
        readonly List<float2> ctrl = new List<float2>();
        readonly List<float> ctrlLvl = new List<float>();
        readonly List<float2> smp = new List<float2>();
        readonly List<float> smpLvl = new List<float>(), smpDist = new List<float>();
        readonly List<Vector3> rv = new List<Vector3>();
        readonly List<Vector2> ruv = new List<Vector2>(), ruv2 = new List<Vector2>();
        readonly List<Color> rcol = new List<Color>();
        readonly List<int> rtri = new List<int>();
        int[] adjStart = new int[0], adj = new int[0], deg = new int[0];
        bool[] used = new bool[0];

        bool EnsureRibbon()
        {
            if (ribbonMat != null) return true;
            var shader = Resources.Load<Shader>("Shaders/WornTrack");
            if (shader == null) return false;
            trailLoop = Loop(false); roadLoop = Loop(true);
            ribbonMat = new Material(shader) { name = "SE worn track ribbon", enableInstancing = true, renderQueue = Queue };
            ribbonMat.SetTexture("_MainTex", trailLoop);
            ribbonMat.SetTexture("_RoadTex", roadLoop);
            ribbonMat.SetFloat("_ViewBias", .03f);
            ribbonMat.SetFloat("_ViewBiasOrtho", .0012f);
            ribbonMesh = new Mesh { name = "SE worn track ribbon", indexFormat = IndexFormat.UInt32 };
            ribbonMesh.MarkDynamic();
            ribbon = new InstanceBatch(ribbonMesh, ribbonMat, 16) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            return true;
        }

        /// <summary>The strips of <see cref="Strip"/> made to repeat along v (no faded ends, the ruts' wander periodic).</summary>
        static Texture2D Loop(bool roadWidth)
        {
            const int W = 64, Hh = 128;
            var t = new Texture2D(W, Hh, TextureFormat.RGBA32, true) { name = roadWidth ? "SE dirt road loop" : "SE trail loop", wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color32[W * Hh];
            for (int y = 0; y < Hh; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = (x + .5f) / W, v = (y + .5f) / Hh;
                    float wob = (math.sin(v * 2f * math.PI + (roadWidth ? 1.3f : 0f)) * .5f + math.sin(v * 6f * math.PI) * .25f) * .02f;
                    float rut = math.max(1f - math.saturate(math.abs(u - .3f - wob) / .085f), 1f - math.saturate(math.abs(u - .7f - wob) / .085f));
                    rut = math.smoothstep(0f, .8f, rut);
                    float grit = H(x, y, roadWidth ? 7 : 3), grit2 = H(x / 4, y / 4, 11);
                    float shade, a;
                    if (roadWidth)
                    {
                        float body = math.smoothstep(.02f, .16f, u) * math.smoothstep(.02f, .16f, 1f - u);
                        shade = .92f - .2f * rut + .08f * (grit2 - .5f) + .06f * (grit - .5f);
                        a = body * (.82f + .18f * rut) * (.9f + .1f * grit2);
                    }
                    else
                    {
                        float crown = math.smoothstep(.0f, .5f, 1f - math.abs(u - .5f) / .5f);
                        shade = .95f - .25f * rut + .08f * (grit - .5f);
                        a = math.max(rut * (.85f + .15f * grit), crown * .22f * grit2);
                    }
                    byte g = (byte)(255 * math.saturate(shade));
                    px[y * W + x] = new Color32(g, g, g, (byte)(255 * math.saturate(a)));
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        static long CentreKey(int t) => ((long)t << 32) | 0xFFFFFFFFL;
        static long MidKey(int a, int b) => ((long)math.min(a, b) << 32) | (uint)math.max(a, b);

        int Node(long key, float2 p, float lvl)
        {
            if (nodeOf.TryGetValue(key, out int i)) { nodeLvl[i] = math.max(nodeLvl[i], lvl); return i; }
            i = nodePos.Count;
            nodeOf[key] = i; nodePos.Add(p); nodeLvl.Add(lvl);
            return i;
        }

        /// <summary>Rebuild the ribbon mesh and the junction patches from <see cref="masks"/>.</summary>
        void BuildLines()
        {
            if (!EnsureRibbon()) return;
            var grid = world.Grid;
            nodeOf.Clear(); nodePos.Clear(); nodeLvl.Clear(); gEdges.Clear();
            foreach (var kv in masks)
            {
                int t = kv.Key, mask = kv.Value, count = 0, d1 = -1, d2 = -1, best = 0;
                var c = new float2(grid.CenterX(t), grid.CenterZ(t));
                for (int d = 0; d < 6; d++)
                {
                    int l = (mask >> (d * 2)) & 3;
                    if (l == 0 || grid.Neighbor(t, d) < 0) continue;
                    count++; best = math.max(best, l);
                    if (d1 < 0) d1 = d; else d2 = d;
                }
                if (count == 0) continue;
                if (count == 2 && Chord(d1, d2))
                {
                    int n1 = grid.Neighbor(t, d1), n2 = grid.Neighbor(t, d2);
                    int a = Node(MidKey(t, n1), Mid(t, c, d1), (mask >> (d1 * 2)) & 3);
                    int b = Node(MidKey(t, n2), Mid(t, c, d2), (mask >> (d2 * 2)) & 3);
                    gEdges.Add(new int2(a, b));
                    continue;
                }
                int centre = Node(CentreKey(t), c, best);
                for (int d = 0; d < 6; d++)
                {
                    int l = (mask >> (d * 2)) & 3;
                    int n = grid.Neighbor(t, d);
                    if (l == 0 || n < 0) continue;
                    gEdges.Add(new int2(centre, Node(MidKey(t, n), Mid(t, c, d), l)));
                }
            }
            int nn = nodePos.Count, ne = gEdges.Count;
            if (adjStart.Length < nn + 1) { deg = new int[nn * 2 + 1]; adjStart = new int[nn * 2 + 1]; }
            if (adj.Length < ne * 2) adj = new int[ne * 4];
            if (used.Length < ne) used = new bool[ne * 2];
            System.Array.Clear(deg, 0, nn);
            System.Array.Clear(used, 0, ne);
            for (int e = 0; e < ne; e++) { deg[gEdges[e].x]++; deg[gEdges[e].y]++; }
            adjStart[0] = 0;
            for (int i = 0; i < nn; i++) adjStart[i + 1] = adjStart[i] + deg[i];
            var fill = new int[nn];   // a rebuild happens only when the rows change
            for (int e = 0; e < ne; e++)
            {
                int a = gEdges[e].x, b = gEdges[e].y;
                adj[adjStart[a] + fill[a]++] = e;
                adj[adjStart[b] + fill[b]++] = e;
            }
            rv.Clear(); ruv.Clear(); ruv2.Clear(); rcol.Clear(); rtri.Clear();
            Lines = 0;
            for (int i = 0; i < nn; i++)
            {
                if (deg[i] == 2) continue;
                for (int k = adjStart[i]; k < adjStart[i + 1]; k++) if (!used[adj[k]]) Walk(i, adj[k]);
                if (deg[i] >= 3) Junction(nodePos[i].x, nodePos[i].y, (int)math.round(nodeLvl[i]));
            }
            for (int e = 0; e < ne; e++) if (!used[e]) Walk(gEdges[e].x, e);   // closed loops
            ribbon.Clear();
            ribbonMesh.Clear();
            if (rv.Count == 0) return;
            ribbonMesh.SetVertices(rv);
            ribbonMesh.SetUVs(0, ruv);
            ribbonMesh.SetUVs(1, ruv2);
            ribbonMesh.SetColors(rcol);
            ribbonMesh.SetTriangles(rtri, 0, false);
            ribbonMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            ribbon.Add(InstanceData.TRS(float3.zero, 0f, new float3(1f), new float4(1f)));
        }

        void Walk(int start, int e)
        {
            var grid = world.Grid;
            pts.Clear(); pts.Add(start);
            int cur = start;
            while (true)
            {
                used[e] = true;
                int nxt = gEdges[e].x == cur ? gEdges[e].y : gEdges[e].x;
                pts.Add(nxt);
                if (deg[nxt] != 2 || nxt == start) break;
                int next = -1;
                for (int k = adjStart[nxt]; k < adjStart[nxt + 1]; k++) if (!used[adj[k]]) { next = adj[k]; break; }
                if (next < 0) break;
                e = next; cur = nxt;
            }
            int n = pts.Count;
            if (n < 2) return;
            bool closed = pts[0] == pts[n - 1] && n > 3;
            // unwrapped along the line: each point the near image of the next
            ctrl.Clear(); ctrlLvl.Clear();
            var p = nodePos[pts[0]];
            ctrl.Add(p); ctrlLvl.Add(nodeLvl[pts[0]]);
            for (int i = 1; i < n; i++)
            {
                var q = nodePos[pts[i]];
                p = new float2(p.x + grid.DxWrap(p.x, q.x), q.y);
                ctrl.Add(p); ctrlLvl.Add(nodeLvl[pts[i]]);
            }
            bool fade0 = !closed && deg[pts[0]] == 1, fade1 = !closed && deg[pts[n - 1]] == 1;
            smp.Clear(); smpLvl.Clear(); smpDist.Clear();
            for (int i = 0; i < n - 1; i++)
            {
                float2 p1 = ctrl[i], p2 = ctrl[i + 1];
                float2 p0 = i > 0 ? ctrl[i - 1] : closed ? ctrl[n - 2] + (p1 - ctrl[n - 1]) : 2 * p1 - p2;
                float2 p3 = i + 2 < n ? ctrl[i + 2] : closed ? ctrl[1] + (p2 - ctrl[0]) : 2 * p2 - p1;
                int steps = math.max(2, (int)math.ceil(math.distance(p1, p2) / Step));
                int last = i == n - 2 ? steps : steps - 1;
                for (int s = 0; s <= last; s++)
                {
                    float t = s / (float)steps;
                    var q = CatmullRom(p0, p1, p2, p3, t);
                    smpDist.Add(smp.Count == 0 ? 0f : smpDist[smpDist.Count - 1] + math.distance(smp[smp.Count - 1], q));
                    smp.Add(q);
                    smpLvl.Add(math.lerp(ctrlLvl[i], ctrlLvl[i + 1], math.smoothstep(0f, 1f, t)));
                }
            }
            int m = smp.Count;
            if (m < 2) return;
            float total = smpDist[m - 1];
            int baseV = rv.Count;
            for (int k = 0; k < m; k++)
            {
                var a = smp[k];
                var tan = smp[math.min(k + 1, m - 1)] - smp[math.max(k - 1, 0)];
                if (closed && (k == 0 || k == m - 1)) tan = smp[1] - smp[m - 2];
                tan = math.lengthsq(tan) > 1e-10f ? math.normalize(tan) : new float2(0, 1);
                var nrm = new float2(-tan.y, tan.x);
                float lvl = smpLvl[k], w = WidthAt(lvl), dist = smpDist[k];
                float4 col = ColourAt(lvl);
                float fade = 1f;
                if (fade0) fade *= math.smoothstep(0f, FadeLen, dist);
                if (fade1) fade *= math.smoothstep(0f, FadeLen, total - dist);
                var c = new Color(col.x, col.y, col.z, col.w * fade);
                float road = math.saturate(lvl - 2f);
                for (int j = 0; j < 3; j++)
                {
                    float u = j * .5f;
                    var v = a + nrm * (w * (u - .5f));
                    float y = Ground(new float2(world.Grid.BaseX(v.x), v.y));
                    rv.Add(MapSpace.W(new float3(v.x, y + .006f, v.y)));
                    ruv.Add(new Vector2(u, dist / VRepeat));
                    ruv2.Add(new Vector2(road, 0));
                    rcol.Add(c);
                }
                if (k == 0) continue;
                int r0 = baseV + (k - 1) * 3, r1 = baseV + k * 3;
                for (int j = 0; j < 2; j++)
                {
                    rtri.Add(r0 + j); rtri.Add(r1 + j); rtri.Add(r1 + j + 1);
                    rtri.Add(r0 + j); rtri.Add(r1 + j + 1); rtri.Add(r0 + j + 1);
                }
            }
            Lines++;
        }

        /// <summary>Centripetal Catmull-Rom (alpha .5: no cusps or loops at the sharp turns of a hex grid) from p1 to p2.</summary>
        static float2 CatmullRom(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            float t0 = 0f;
            float t1 = t0 + math.max(1e-4f, math.sqrt(math.distance(p0, p1)));
            float t2 = t1 + math.max(1e-4f, math.sqrt(math.distance(p1, p2)));
            float t3 = t2 + math.max(1e-4f, math.sqrt(math.distance(p2, p3)));
            float u = math.lerp(t1, t2, t);
            var a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
            var a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
            var a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
            var b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
            var b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
            return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
        }

        /// <summary>Width at a fractional wear level (1 trail .36, 2 track .5, 3 dirt road .74), eased between them.</summary>
        public static float WidthAt(float l) => l <= 2f ? math.lerp(.36f, .5f, math.saturate(l - 1f)) : math.lerp(.5f, .74f, math.saturate(l - 2f));

        static float4 ColourAt(float l)
        {
            var c1 = new float4(.42f, .36f, .27f, .55f); var c2 = new float4(.50f, .41f, .30f, .85f); var c3 = new float4(.62f, .52f, .38f, .95f);
            return l <= 2f ? math.lerp(c1, c2, math.saturate(l - 1f)) : math.lerp(c2, c3, math.saturate(l - 2f));
        }

        void DisposeLines()
        {
            ribbon?.Dispose();
            foreach (var o in new Object[] { ribbonMat, ribbonMesh, trailLoop, roadLoop }) if (o != null) Object.Destroy(o);
        }
    }
}
