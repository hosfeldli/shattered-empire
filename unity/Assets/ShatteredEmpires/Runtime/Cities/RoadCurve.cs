using System;
using System.Collections.Generic;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Street geometry, shared by the street meshes and the traffic on them so cars sit exactly on the
    /// road. The server only says which hex edges carry a road; how a street runs inside a hex is ours:
    ///
    /// - every street crosses a hex edge at that edge's midpoint (so neighbours always join up);
    /// - in an open hex the streets meet at a junction placed off-centre (stable per hex), with gentle
    ///   bends, so a city's network meanders instead of drawing a hex lattice;
    /// - in a hex with a building the streets never cut through it: they wrap around the block along
    ///   the hex's edge, linking the road edges in order around the hex (leaving the widest gap open),
    ///   and a lone road edge stops at the kerb instead of laying a private driveway.
    ///
    /// A path through a hex (in edge → out edge) is a chain of up to six quadratic Bézier pieces.
    /// </summary>
    public static unsafe class RoadCurve
    {
        public const float Inradius = 0.8660254f;
        public const float BlockRadius = .64f;
        /// <summary>Hexes holding a building (kept current by the city renderer).</summary>
        public static bool[] Occupied = Array.Empty<bool>();
        public static bool Built(int t) => t >= 0 && t < Occupied.Length && Occupied[t];

        // fb/infra: class 5 is the Infrastructure tool's gravel road (server infrastructure.js), between the dirt track and paved
        public static float Width(int cls) => cls == 1 ? .115f : cls == 2 ? .235f : cls == 3 ? .34f : cls == 5 ? .185f : .09f;

        static float H(int a, int b) => CityRenderer.Hash(a, b);

        public static float2 Centre(WorldModel w, int t) => new float2(w.Grid.CenterX(t), w.Grid.CenterZ(t));

        /// <summary>Where the street on edge d of hex t crosses the edge (in t's coordinates).</summary>
        public static float2 Mid(WorldModel w, int t, int d) => Centre(w, t) + new float2(HexMath.DirX[d], HexMath.DirZ[d]) * Inradius;
        public static float2 Portal(WorldModel w, int t, int d) => Centre(w, t) + new float2(HexMath.DirX[d], HexMath.DirZ[d]) * BlockRadius;
        public static float2 ArcControl(WorldModel w, int t, int a, int b) => Centre(w, t)
            + math.normalizesafe(new float2(HexMath.DirX[a] + HexMath.DirX[b], HexMath.DirZ[a] + HexMath.DirZ[b])) * (BlockRadius / .8660254f);

        /// <summary>
        /// Where a hex's streets meet. In an open hex: off-centre by a stable amount, so streets meander.
        /// In a hex with a building: pushed to the street side, so the streets pass along one side and
        /// the building keeps a whole parcel (no street ever runs through or round a block).
        /// </summary>
        public static float2 Node(WorldModel w, int t)
        {
            int* edges = stackalloc int[6];
            int count = Edges(w, t, edges);
            float2 control = JunctionControl(w, t);
            // De Casteljau midpoint: the two half-streets share exactly one tangent.
            if (count == 2 && !PerfFlags.OffRoadFix && !Built(t)) return (HalfControl(w, t, edges[0], control) + HalfControl(w, t, edges[1], control)) * .5f;
            if (count == 2) return (Mid(w, t, edges[0]) + Mid(w, t, edges[1])) * .25f + control * .5f;
            return control;
        }

        /// <summary>
        /// shoreline roads pass (2026-12-23): an open-country hex a road simply passes through (two road edges, no building,
        /// no water, not a town or a base compound, no railway). Its edges may cross the hex boundary at a slant.
        /// </summary>
        static bool Through(WorldModel w, int t)
        {
            if (t < 0 || w.Road[t] == 0 || Built(t) || SkipHex(t) || IsWet(w, t) || w.IsUrban(t)) return false;
            int* e = stackalloc int[6];
            return Edges(w, t, e) == 2 && w.RoadClass(t, e[0]) != 4 && w.RoadClass(t, e[1]) != 4;
        }

        static int OtherEdge(WorldModel w, int t, int d)
        {
            int* e = stackalloc int[6];
            Edges(w, t, e);
            return e[0] == d ? e[1] : e[0];
        }

        /// <summary>
        /// The road's direction where it crosses edge d of hex t (unit, out of t). It used to cross every edge square-on, so a
        /// road running between the six hex directions zig-zagged, a bend in every hex (the stair-step at the hex
        /// boundaries). Between two through-hexes it now follows the line through both hexes (the sum of their chords), the
        /// same tangent from either side; next to a junction, a town, a building, a bridge or a base it stays square-on.
        /// </summary>
        /// <summary>Whether a road between two through-hexes crosses their edge on the line through both (EdgeTangent); off.</summary>
        public static bool SlantEdges;

        public static float2 EdgeTangent(WorldModel w, int t, int d)
        {
            var normal = new float2(HexMath.DirX[d], HexMath.DirZ[d]);
            // artaudit 2026-12-23: off by default. The road still has to cross every edge at its midpoint, so a slanted crossing
            // made a diagonal run S-bend inside each hex: a saw-tooth at tactical zoom, worse than the square-on crossings'
            // gentle meander (road captures seeds 3 and 11, fb-shots --scenario=roads)
            if (PerfFlags.OffRoadFix || !SlantEdges) return normal;
            int n = w.Grid.Nb[t * 6 + d], back = (d + 3) % 6;
            if (n < 0 || w.RoadClass(t, d) == 0 || !Through(w, t) || !Through(w, n)) return normal;
            var outT = math.normalizesafe(Mid(w, t, d) - Mid(w, t, OtherEdge(w, t, d)), normal);
            var inN = math.normalizesafe(Mid(w, n, OtherEdge(w, n, back)) - Mid(w, n, back), normal);
            var tangent = math.normalizesafe(outT + inN, normal);
            return math.dot(tangent, normal) < .8f ? normal : tangent;
        }

        static float2 JunctionControl(WorldModel w, int t)
        {
            var center = Centre(w, t);
            if (!Built(t)) return center;
            Parcel(w, t, out var direction, out float room);
            return center - direction * Mathf.Lerp(.20f, .49f, room);
        }

        /// <summary>
        /// The parcel of a built hex: the direction of the widest side free of streets (unit vector, map
        /// x/z) and how wide that free side is (0–1, 1 = no streets at all). The building is composed
        /// there, facing the streets.
        /// </summary>
        public static void Parcel(WorldModel w, int t, out float2 dir, out float room)
        {
            int* e = stackalloc int[6];
            int n = Edges(w, t, e);
            if (n == 0) { float a = H(t, 503) * 6.2832f; dir = new float2(Mathf.Cos(a), Mathf.Sin(a)); room = 1f; return; }
            // the widest angular gap between consecutive road edges
            int bestGap = -1, from = 0;
            for (int i = 0; i < n; i++)
            {
                int gap = n == 1 ? 6 : ((e[(i + 1) % n] - e[i]) + 6) % 6;
                if (gap == 0) gap = 6;
                if (gap > bestGap) { bestGap = gap; from = e[i]; }
            }
            // its bisector (edge directions are d·60°, measured as (cos, −sin))
            float mid = (from + bestGap * 0.5f) * 60f * Mathf.Deg2Rad;
            dir = new float2(Mathf.Cos(mid), -Mathf.Sin(mid));
            room = Mathf.Clamp01((bestGap - 1) / 5f);
        }

        /// <summary>
        /// Control point of the half-street from edge d's midpoint to the junction: straight in from
        /// the edge (so it lines up with the neighbour's half), bending toward the off-centre junction.
        /// </summary>
        public static float2 HalfControl(WorldModel w, int t, int d, float2 node)
        {
            float2 m = Mid(w, t, d);
            int* edges = stackalloc int[6];
            if (Edges(w, t, edges) == 2)
                return PerfFlags.OffRoadFix || Built(t) ? (m + JunctionControl(w, t)) * .5f : m - EdgeTangent(w, t, d) * (Inradius * .5f);
            return m - new float2(HexMath.DirX[d], HexMath.DirZ[d]) * (math.distance(m, node) * 0.5f);
        }

        /// <summary>Road edges of hex t (usable or not), in direction order.</summary>
        public static int Edges(WorldModel w, int t, int* outDirs)
        {
            int n = 0;
            for (int d = 0; d < 6; d++) if (w.RoadClass(t, d) != 0 && w.Grid.Nb[t * 6 + d] >= 0) outDirs[n++] = d;
            return n;
        }

        /// <summary>
        /// For a built hex: the order the streets are linked around the block. The chain starts after
        /// the widest gap between consecutive road edges and goes round from there.
        /// </summary>
        public static int Chain(WorldModel w, int t, int* chain)
        {
            int* e = stackalloc int[6];
            int n = Edges(w, t, e);
            if (n == 0) return 0;
            int bestGap = -1, start = 0;
            for (int i = 0; i < n; i++)
            {
                int gap = ((e[(i + 1) % n] - e[i]) + 6) % 6;
                if (n == 1) gap = 6;
                if (gap > bestGap) { bestGap = gap; start = (i + 1) % n; }
            }
            for (int i = 0; i < n; i++) chain[i] = e[(start + i) % n];
            return n;
        }

        /// <summary>The control point that carries a street from edge e round the block to edge f.</summary>
        public static float2 AroundControl(WorldModel w, int t, int e, int f)
        {
            int steps = ((f - e) + 6) % 6;
            if (steps == 0) steps = 6;
            float theta = steps * 60f * Mathf.Deg2Rad;
            float2 me = new float2(HexMath.DirX[e], HexMath.DirZ[e]), mf = new float2(HexMath.DirX[f], HexMath.DirZ[f]);
            // (opposite edges: no bisector; go round on the side the edge order turns toward)
            float2 bis = math.normalizesafe(me + mf, new float2(me.y, -me.x));
            // keep the curve's middle at about the edge-midpoint radius, hugging the hex boundary
            float avg = Inradius * Mathf.Cos(theta * 0.5f);
            float r = 2f * 0.84f - avg;
            // the inner-side bisector for steps > 3 would point the wrong way: walk round the other side
            if (steps > 3) bis = -bis;
            return Centre(w, t) + bis * r;
        }

        /// <summary>
        /// Bézier pieces of the path through hex t from edge a to edge b (b == a: a dead end, in and back).
        /// Returns the number of pieces written into p0/p1/p2 (at most 6).
        /// </summary>
        public static int Pieces(WorldModel w, int t, int a, int b, float2* p0, float2* p1, float2* p2)
        {
            if (Built(t))
            {
                var pa = Portal(w, t, a); var pb = Portal(w, t, b);
                p0[0] = Mid(w, t, a); p1[0] = (p0[0] + pa) * .5f; p2[0] = pa;
                int count = 1;
                if (a != b)
                {
                    int* chain = stackalloc int[6]; int n = Chain(w, t, chain), ia = 0, ib = 0;
                    for (int j = 0; j < n; j++) { if (chain[j] == a) ia = j; if (chain[j] == b) ib = j; }
                    int step = ib > ia ? 1 : -1, edge = a;
                    for (int j = 0; edge != b && j < 5; j++)
                    {
                        int next = (edge + step + 6) % 6;
                        p0[count] = Portal(w, t, edge); p1[count] = ArcControl(w, t, edge, next); p2[count] = Portal(w, t, next);
                        count++; edge = next;
                    }
                }
                p0[count] = pb; p1[count] = (pb + Mid(w, t, b)) * .5f; p2[count] = Mid(w, t, b);
                return count + 1;
            }
            // two half-streets meeting at the junction, each leaving its edge square-on; in a built hex the
            // junction sits on the street side, clear of the building's parcel (b == a: in and back out)
            float2 ma = Mid(w, t, a), mb = Mid(w, t, b);
            float2 node = Node(w, t);
            p0[0] = ma; p1[0] = HalfControl(w, t, a, node); p2[0] = node;
            p0[1] = node; p1[1] = HalfControl(w, t, b, node); p2[1] = mb;
            return 2;
        }

        public static float2 Bezier(float2 a, float2 c, float2 b, float s, out float2 tangent)
        {
            float u = 1f - s;
            tangent = 2f * u * (c - a) + 2f * s * (b - c);
            return u * u * a + 2f * u * s * c + s * s * b;
        }

        // ------------------------------------------------------------------ what is drawn where (road queries)

        /// <summary>Hexes whose streets are not drawn from the hex graph (a base compound draws them; set by the city renderer).</summary>
        public static Func<int, bool> SkipHex = _ => false;
        /// <summary>Road edges of a hex that are not drawn (a redundant second entrance into a base compound).</summary>
        public static Func<int, int, bool> HiddenEdge = (_, _) => false;

        /// <summary>A drawn compound road (base ring, spurs, entrances): a polyline and its carriageway half-width.</summary>
        public struct Lane { public float2[] Points; public float Half; }

        /// <summary>Compound roads per base site, as last composed (set by the city renderer).</summary>
        public static readonly Dictionary<int, Lane[]> CompoundLanes = new Dictionary<int, Lane[]>();
        public static int LaneRevision;

        /// <summary>Whether two lane sets are identical (same order, widths and points).</summary>
        public static bool SameLanes(Lane[] a, Lane[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                var pa = a[i].Points; var pb = b[i].Points;
                if (a[i].Half != b[i].Half || pa == null || pb == null || pa.Length != pb.Length) return false;
                for (int k = 0; k < pa.Length; k++) if (!pa[k].Equals(pb[k])) return false;
            }
            return true;
        }

        static void Nearest(float2 p, float2 a, float2 b, float half, ref float best, ref float2 axis, ref float bestHalf)
        {
            var d = b - a; float len2 = math.lengthsq(d);
            float t = len2 > 1e-10f ? math.saturate(math.dot(p - a, d) / len2) : 0;
            // measured against the carriageway's edge, so wide and narrow roads compare fairly
            float dist = math.distance(p, a + d * t) - half;
            if (dist < best) { best = dist; axis = len2 > 1e-10f ? d * math.rsqrt(len2) : axis; bestHalf = half; }
        }

        static void NearestCurve(float2 p, float2 a, float2 c, float2 b, float half, ref float best, ref float2 axis, ref float bestHalf)
        {
            // cheap reject: the curve lies inside the hull of its control points
            var lo = math.min(math.min(a, b), c) - half - .3f; var hi = math.max(math.max(a, b), c) + half + .3f;
            if (math.any(p < lo) || math.any(p > hi)) return;
            var prev = a;
            for (int k = 1; k <= 12; k++) { var q = Bezier(a, c, b, k / 12f, out _); Nearest(p, prev, q, half, ref best, ref axis, ref bestHalf); prev = q; }
        }

        /// <summary>
        /// How far point p is outside the nearest drawn carriageway (negative: on the asphalt), the road's
        /// direction there and its half-width. Follows exactly the curves the street meshes are drawn on
        /// (hex half-streets, the streets wrapping built blocks, and base compound roads). +inf when no road is near.
        /// </summary>
        public static float RoadDistance(WorldModel w, float2 p, out float2 axis, out float half)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); DistanceCalls++;   // fb/lateperf2: diagnostics (soak "roads")
            float best = float.PositiveInfinity; axis = new float2(1, 0); half = 0;
            int home = w.Grid.TileAt(p.x, p.y);
            if (home >= 0)
            {
                int* e = stackalloc int[12];   // [0..5] edges, [6..11] the block chain
                for (int k = -1; k < 6; k++)
                {
                    int t = k < 0 ? home : w.Grid.Nb[home * 6 + k];
                    if (t < 0 || w.Road[t] == 0 || SkipHex(t)) continue;
                    int n = Edges(w, t, e);
                    if (n == 0) continue;
                    if (Built(t))
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (HiddenEdge(t, e[i])) continue;
                            var mid = Mid(w, t, e[i]); var portal = Portal(w, t, e[i]);
                            Nearest(p, mid, portal, Width(w.RoadClass(t, e[i])) * .5f, ref best, ref axis, ref half);
                        }
                        int* chain = e + 6;
                        int count = Chain(w, t, chain);
                        for (int pair = 0; pair + 1 < count; pair++)
                        {
                            int d = chain[pair], stop = chain[pair + 1];
                            float h = Mathf.Max(Width(w.RoadClass(t, d)), Width(w.RoadClass(t, stop))) * .5f;
                            for (int arc = 0; d != stop && arc < 5; arc++)
                            {
                                int next = (d + 1) % 6;
                                NearestCurve(p, Portal(w, t, d), ArcControl(w, t, d, next), Portal(w, t, next), h, ref best, ref axis, ref half);
                                d = next;
                            }
                        }
                        continue;
                    }
                    var node = Node(w, t);
                    for (int i = 0; i < n; i++)
                    {
                        if (HiddenEdge(t, e[i])) continue;
                        var m = Mid(w, t, e[i]);
                        NearestCurve(p, m, HalfControl(w, t, e[i], node), node, Width(w.RoadClass(t, e[i])) * .5f, ref best, ref axis, ref half);
                    }
                }
            }
            if (PerfFlags.LegacyRoadLanes) LanesLegacy(p, ref best, ref axis, ref half);
            else
            {
                // fb/lateperf2: a base's lanes are tested only when p is within the reach of the lane test below (5 units of
                // any lane's sampled points) of the box round all of them: late game, every query (a trench node makes ~100)
                // walked every lane of every base on the map. The same lanes are tested as before, so the answer is the same.
                if (laneBoxRevision != LaneRevision || laneBoxCount != CompoundLanes.Count) RebuildLaneBoxes();
                foreach (var kv in CompoundLanes)
                {
                    if (laneBoxes.TryGetValue(kv.Key, out var box) && (p.x < box.x || p.y < box.y || p.x > box.z || p.y > box.w)) continue;
                    foreach (var lane in kv.Value)
                    {
                        var pts = lane.Points;
                        if (pts == null || pts.Length < 2) continue;
                        if (math.distancesq(p, pts[0]) > 25f && math.distancesq(p, pts[pts.Length - 1]) > 25f && math.distancesq(p, pts[pts.Length / 2]) > 25f) continue;
                        for (int k = 0; k + 1 < pts.Length; k++) Nearest(p, pts[k], pts[k + 1], lane.Half, ref best, ref axis, ref half);
                    }
                }
            }
            DistanceTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            return best;
        }

        /// <summary>fb/lateperf2 (diagnostics): <see cref="RoadDistance"/> calls and Stopwatch ticks spent in them so far.</summary>
        public static long DistanceCalls, DistanceTicks;

        // per base site: the box round its lanes' sampled points (ends and middles), grown by the 5-unit reach of the lane test
        static readonly Dictionary<int, float4> laneBoxes = new Dictionary<int, float4>();
        static int laneBoxRevision = -1, laneBoxCount = -1;

        static void RebuildLaneBoxes()
        {
            laneBoxes.Clear();
            foreach (var kv in CompoundLanes)
            {
                var box = new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
                foreach (var lane in kv.Value)
                {
                    var pts = lane.Points;
                    if (pts == null || pts.Length < 2) continue;
                    Grow(ref box, pts[0]); Grow(ref box, pts[pts.Length - 1]); Grow(ref box, pts[pts.Length / 2]);
                }
                laneBoxes[kv.Key] = box + new float4(-5f, -5f, 5f, 5f);
            }
            laneBoxRevision = LaneRevision; laneBoxCount = CompoundLanes.Count;
        }

        static void Grow(ref float4 box, float2 q) => box = new float4(math.min(box.xy, q), math.max(box.zw, q));

        static void LanesLegacy(float2 p, ref float best, ref float2 axis, ref float half)
        {
            foreach (var lanes in CompoundLanes.Values)
                foreach (var lane in lanes)
                {
                    var pts = lane.Points;
                    if (pts == null || pts.Length < 2) continue;
                    // compound roads are local to their base: skip whole lanes far away
                    if (math.distancesq(p, pts[0]) > 25f && math.distancesq(p, pts[pts.Length - 1]) > 25f && math.distancesq(p, pts[pts.Length / 2]) > 25f) continue;
                    for (int k = 0; k + 1 < pts.Length; k++) Nearest(p, pts[k], pts[k + 1], lane.Half, ref best, ref axis, ref half);
                }
        }

        /// <summary>A point at fraction s of the path through hex t from edge a to edge b, and its heading.</summary>
        public static void Route(WorldModel w, int t, int a, int b, float s, out float x, out float z, out float yaw)
        {
            float2* p0 = stackalloc float2[8]; float2* p1 = stackalloc float2[8]; float2* p2 = stackalloc float2[8];
            int n = Pieces(w, t, a, b, p0, p1, p2);
            s = Mathf.Clamp01(s) * n;
            int i = Math.Min(n - 1, (int)s);
            var p = Bezier(p0[i], p1[i], p2[i], s - i, out var tan);
            x = p.x; z = p.y;
            yaw = math.lengthsq(tan) > 1e-8f ? Mathf.Atan2(tan.x, tan.y) : 0f;
        }

        /// <summary>Approximate length of the path through hex t from edge a to edge b.</summary>
        public static float Length(WorldModel w, int t, int a, int b)
        {
            float2* p0 = stackalloc float2[8]; float2* p1 = stackalloc float2[8]; float2* p2 = stackalloc float2[8];
            int n = Pieces(w, t, a, b, p0, p1, p2);
            float len = 0;
            for (int i = 0; i < n; i++) len += (math.distance(p0[i], p1[i]) + math.distance(p1[i], p2[i]) + math.distance(p0[i], p2[i])) * 0.5f;
            return Mathf.Max(0.05f, len);
        }

        /// <summary>How high a bridge deck stands above the water (roads art 2026-12-13: .055 → .07, so arches and girders show).</summary>
        public const float DeckClearance = .07f;

        public static bool IsWet(WorldModel w, int t) => t >= 0 && (w.IsRiver(t) || w.View.Water[t] > -1e8f);

        static WorldModel bridgeWorld;
        static int bridgeGeometry = -1, bridgeRoads = -1;
        static readonly Dictionary<int, float> bridgeLevels = new Dictionary<int, float>();

        static float SpanLevel(WorldModel w, int start)
        {
            if (bridgeWorld != w || bridgeGeometry != w.GeometryRevision || bridgeRoads != w.RoadRevision)
            { bridgeWorld = w; bridgeGeometry = w.GeometryRevision; bridgeRoads = w.RoadRevision; bridgeLevels.Clear(); }
            if (bridgeLevels.TryGetValue(start, out float cached)) return cached;
            var queue = new List<int> { start }; var visited = new HashSet<int> { start };
            float level = float.NegativeInfinity;
            for (int k = 0; k < queue.Count && k < 96; k++)
            {
                int tile = queue[k];
                float water = w.View.Water[tile] > -1e8f ? w.View.Water[tile] : w.Height[tile] + WorldModel.RiverDepth;
                level = Mathf.Max(level, water + DeckClearance);
                for (int d = 0; d < 6; d++)
                {
                    int n = w.Grid.Nb[tile * 6 + d];
                    if (n < 0 || w.RoadClass(tile, d) == 0 || w.RoadBroken(tile, d)) continue;
                    if (IsWet(w, n)) { if (visited.Add(n) && queue.Count < 96) queue.Add(n); }
                    else
                    {
                        // roads art 2026-12-13: the bank where the road meets it (the shared edge), not the far bank hex's
                        // centre, so a crossing below a hillside is not lifted to the hill's height on a long viaduct
                        var bank = Mid(w, tile, d);
                        level = Mathf.Max(level, w.GroundHeight(bank.x, bank.y) + .008f);
                    }
                }
            }
            foreach (int tile in queue) bridgeLevels[tile] = level;
            return level;
        }

        /// <summary>Bridge deck height for a street piece in hex t that leaves by the edges toward na and nb, or -inf.</summary>
        public static float Deck(WorldModel w, int t, int na, int nb)
        {
            if (!IsWet(w, t) && !IsWet(w, na) && !IsWet(w, nb)) return float.NegativeInfinity;
            return Mathf.Max(DeckAt(w, t), Mathf.Max(DeckAt(w, na), DeckAt(w, nb)));
        }

        static float DeckAt(WorldModel w, int tile) => !IsWet(w, tile) ? float.NegativeInfinity
            : w.Road[tile] != 0 ? SpanLevel(w, tile)
            : (w.View.Water[tile] > -1e8f ? w.View.Water[tile] : w.Height[tile] + WorldModel.RiverDepth) + DeckClearance;

        /// <summary>
        /// worldart 2026-12-23: how far (x, z) lies outside the drawn channel of river hex t (CityRenderer.OnRiverChannel's
        /// shape: the centre to the upstream and downstream edges, its half-width by flow bucket), in world units; 0 on it.
        /// </summary>
        public static float ChannelDistance(WorldModel w, int t, float x, float z)
        {
            float half = math.min(.33f, .13f + (math.max(1, w.FlowBucket(t)) - 1) * .05f) * 1.45f;
            var c = new float2(w.Grid.NearX(w.Grid.CenterX(t), x), w.Grid.CenterZ(t));
            var p = new float2(x, z);
            float best = math.distance(p, c);
            int downstream = w.FlowDir(t);
            for (int d = 0; d < 6; d++)
            {
                int n = w.Grid.Nb[t * 6 + d];
                if (n < 0 || (d != downstream && !(w.IsRiver(n) && w.FlowDir(n) == (d + 3) % 6))) continue;
                var e = new float2(HexMath.DirX[d], HexMath.DirZ[d]) * Inradius;
                float s = math.saturate(math.dot(p - c, e) / math.lengthsq(e));
                best = math.min(best, math.distance(p, c + e * s));
            }
            return math.max(0f, best - half);
        }

        /// <summary>Over this much ground beside a river's drawn channel the level deck grades back down to the terrain.</summary>
        const float ChannelRamp = .75f;

        /// <summary>
        /// worldart 2026-12-23: the deck height at (x, z) in wet hex t. A lake or the sea keeps the level span; in a river hex
        /// the deck is level over the drawn channel and its banks and grades down to the ground beyond (a road that runs along
        /// a river hex no longer rides a viaduct over the dry part of the hex).
        /// </summary>
        static float WetDeck(WorldModel w, int t, float deck, float x, float z, float ground)
        {
            if (!w.IsRiver(t) || w.View.Water[t] > -1e8f) return Mathf.Max(ground, deck);
            // the nearest drawn channel of this hex and its river neighbours, so two river hexes agree on their shared edge
            float dist = ChannelDistance(w, t, x, z);
            for (int d = 0; d < 6; d++) { int n = w.Grid.Nb[t * 6 + d]; if (n >= 0 && w.IsRiver(n) && w.View.Water[n] <= -1e8f) dist = math.min(dist, ChannelDistance(w, n, x, z)); }
            float ramp = math.smoothstep(0f, 1f, math.saturate((dist - .08f) / ChannelRamp));
            return Mathf.Max(ground, math.lerp(deck, ground, ramp));
        }

        public static float SupportHeight(WorldModel w, float x, float z)
        {
            float ground = w.GroundHeight(x, z);
            int tile = w.Grid.TileAt(x, z);
            if (tile < 0 || w.Road[tile] == 0) return ground;
            if (IsWet(w, tile)) return WetDeck(w, tile, SpanLevel(w, tile) + .006f, x, z, ground);
            for (int d = 0; d < 6; d++)
            {
                int n = w.Grid.Nb[tile * 6 + d];
                if (n < 0 || !IsWet(w, n) || w.RoadClass(tile, d) == 0 || w.RoadBroken(tile, d)) continue;
                var edge = Mid(w, tile, d); var away = math.normalizesafe(Centre(w, tile) - edge);
                float along = math.dot(new float2(x, z) - edge, away);
                float ramp = math.smoothstep(0, 1, math.saturate(along / 1.65f));
                // the approach starts from the wet hex's deck where the road meets it (graded too, so the two hexes agree)
                float start = WetDeck(w, n, SpanLevel(w, n) + .006f, edge.x, edge.y, w.GroundHeight(edge.x, edge.y));
                ground = Mathf.Max(ground, math.lerp(start, ground, ramp));
            }
            return ground;
        }

        /// <summary>
        /// shoreline roads pass (2026-12-23): the height of a draped road vertex at (x, z) over ground y, raised as far as it must so the terrain's creases
        /// between it and its neighbours (the road quads are a tenth of a hex across, the terrain's triangles half a hex) do
        /// not poke through the road. The ground is piecewise flat, so on a plane the lift is 0 (the old pad, the highest of
        /// x ± .06, floated every road on an east-west slope and covered no crease running east-west); across a ridge crease
        /// it is the ground's rise over the chord through two samples either side, in three directions. Valleys need none.
        /// A function of the map point alone, so neighbouring pieces, hexes and layers agree.
        /// </summary>
        public static float CreaseLift(in TerrainView v, float x, float z, float y)
        {
            const float r = .08f;   // artaudit 2026-12-23: .2 (cap .04) tented junction discs on a crown; the bands are now sampled every 6 cm across
            float lift = 0;
            for (int k = 0; k < 3; k++)
            {
                float dx = k == 0 ? r : r * .5f, dz = k == 0 ? 0 : (k == 1 ? r : -r) * .8660254f;
                float a = v.GroundHeight(x + dx, z + dz), b = v.GroundHeight(x - dx, z - dz);
                // a cliff or the edge of the known map is not a crease
                if (math.abs(a - y) > .8f || math.abs(b - y) > .8f) continue;
                lift = math.max(lift, y - (a + b) * .5f);
            }
            return y + math.min(lift, .025f);
        }

        /// <summary>Road surface height at (x, z): the ground across the road's width, or the bridge deck.</summary>
        public static float Height(WorldModel w, float deck, float x, float z)
        {
            var v = w.View;
            float y = PerfFlags.OffRoadFix ? Mathf.Max(v.GroundHeight(x, z), Mathf.Max(v.GroundHeight(x + 0.06f, z), v.GroundHeight(x - 0.06f, z)))
                : CreaseLift(v, x, z, v.GroundHeight(x, z));
            if (float.IsNegativeInfinity(deck)) return Mathf.Max(y + .006f, SupportHeight(w, x, z));
            int tile = w.Grid.TileAt(x, z);
            // The span is level; its dry bank tiles grade back into the terrain.
            return tile >= 0 && !IsWet(w, tile) ? Mathf.Max(y + .006f, SupportHeight(w, x, z)) : (tile >= 0 ? WetDeck(w, tile, deck, x, z, y) : Mathf.Max(y, deck)) + .006f;
        }
    }
}
