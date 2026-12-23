using System.Collections.Generic;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>
        /// shoreline roads pass (2026-12-23): a measured check of the open-country roads (hex half-streets outside town and
        /// the base compound roads), for the fb-shots 'roads' group. Every carriageway quad the street mesh would draw is
        /// sampled inside its two triangles against the ground (GroundHeight, the terrain mesh's own surface): how far the
        /// ground pokes through the road (sunk) and how far the road hangs over it (floating). Edge checks count road edges
        /// drawn on one side only (a hard end at the hex edge) and class steps (a width step with no junction disc).
        /// Bridge spans are left out (their decks are meant to stand clear).
        /// </summary>
        public struct RoadAuditResult
        {
            public int Pieces, Samples, Sunk, Floating, OneSided, ClassSteps, DeadEnds, CompoundLanes, Kinks;
            public float MaxSink, MaxFloat, MeanAbs, MaxKink;
            public float2 SinkAt, FloatAt;
            public List<float2> HardEndsAt, SinkSpots, FloatSpots, KinkSpots;
        }

        /// <summary>Sunk: the ground over the road surface by more than this (the overlay's pull no longer hides it at low angles).</summary>
        public const float AuditSink = .012f;
        /// <summary>Floating: the road over the ground by more than this (a visible step at the band's edge).</summary>
        public const float AuditFloat = .03f;
        /// <summary>Kink (artaudit 2026-12-23): the centre line turning by more than this many degrees at one point (a hex edge or a
        /// through-hex's middle), where the half-streets on either side should share one tangent.</summary>
        public const float AuditKink = 8f;

        public bool CountryRoadHex(int t)
            => t >= 0 && world.Known[t] != 0 && world.Road[t] != 0 && !world.IsUrban(t) && !RoadCurve.Built(t) && !RoadCurve.SkipHex(t) && !RoadCurve.IsWet(world, t);

        public RoadAuditResult AuditCountryRoads(float2 near, float reach)
        {
            var r = new RoadAuditResult { HardEndsAt = new List<float2>(), SinkSpots = new List<float2>(), FloatSpots = new List<float2>(), KinkSpots = new List<float2>() };
            var kinkByTile = new Dictionary<int, float>();
            void Kink(float2 inDir, float2 outDir, float2 at, int tile)
            {
                float deg = math.degrees(math.acos(math.clamp(math.dot(math.normalizesafe(inDir), math.normalizesafe(outDir)), -1f, 1f)));
                if (deg > r.MaxKink) r.MaxKink = deg;
                if (deg > AuditKink) { r.Kinks++; if (!kinkByTile.TryGetValue(tile, out float k) || deg > k) kinkByTile[tile] = deg; }
            }
            var g = world.Grid;
            double sumAbs = 0;
            int* e = stackalloc int[6];
            var sinkByTile = new Dictionary<int, float>(); var floatByTile = new Dictionary<int, float>();
            void Sample(float2 a, float2 b, float2 c, float2 d, float ya, float yb, float yc, float yd, int tile)
            {
                // the quad's two triangles (a b c) and (a c d), as MeshBuilder.Quad winds them
                for (int tri = 0; tri < 2; tri++)
                {
                    float2 p0 = a, p1 = tri == 0 ? b : c, p2 = tri == 0 ? c : d;
                    float h0 = ya, h1 = tri == 0 ? yb : yc, h2 = tri == 0 ? yc : yd;
                    for (int i = 0; i <= 4; i++) for (int j = 0; j <= 4 - i; j++)
                    {
                        float u = i / 4f, v = j / 4f, w = 1 - u - v;
                        var p = p0 * w + p1 * u + p2 * v;
                        float road = h0 * w + h1 * u + h2 * v, ground = Ground(p.x, p.y);
                        float diff = road - ground;
                        r.Samples++; sumAbs += math.abs(diff);
                        if (-diff > AuditSink) { r.Sunk++; if (!sinkByTile.TryGetValue(tile, out float s) || -diff > s) sinkByTile[tile] = -diff; }
                        if (diff > AuditFloat) { r.Floating++; if (!floatByTile.TryGetValue(tile, out float f) || diff > f) floatByTile[tile] = diff; }
                        if (-diff > r.MaxSink) { r.MaxSink = -diff; r.SinkAt = p; }
                        if (diff > r.MaxFloat) { r.MaxFloat = diff; r.FloatAt = p; }
                    }
                }
            }
            float Y(float2 p) => RoadCurve.Height(world, float.NegativeInfinity, p.x, p.y);
            for (int t = 0; t < g.N; t++)
            {
                if (!CountryRoadHex(t)) continue;
                var centre = RoadCurve.Centre(world, t);
                if (math.distancesq(new float2(g.NearX(centre.x, near.x), centre.y), near) > reach * reach) continue;
                int all = RoadCurve.Edges(world, t, e), n = 0;
                for (int i = 0; i < all; i++) if (!RedundantEntrance(t, e[i])) e[n++] = e[i];
                if (n == 0) continue;
                if (n == 1) r.DeadEnds++;
                if (n == 2 && world.RoadClass(t, e[0]) != world.RoadClass(t, e[1])) r.ClassSteps++;
                var node = RoadCurve.Node(world, t);
                // the centre line's kinks: through the middle of a two-edge hex, and across each edge into a neighbour that
                // draws the same kind of half-street (not a built hex: its streets wrap round the block)
                if (n == 2 && all == 2)
                    Kink(node - RoadCurve.HalfControl(world, t, e[0], node), RoadCurve.HalfControl(world, t, e[1], node) - node, node, t);
                for (int i = 0; i < n; i++)
                {
                    int d = e[i], nb0 = g.Nb[t * 6 + d];
                    if (world.RoadClass(t, d) == 4 || nb0 < 0 || nb0 < t && CountryRoadHex(nb0) || RoadCurve.Built(nb0) || RoadCurve.SkipHex(nb0) || RoadCurve.IsWet(world, nb0)) continue;
                    int back = (d + 3) % 6;
                    if (world.RoadClass(nb0, back) == 0 || RedundantEntrance(nb0, back)) continue;
                    var nodeB = RoadCurve.Node(world, nb0);
                    var m = RoadCurve.Mid(world, t, d);
                    Kink(m - RoadCurve.HalfControl(world, t, d, node), RoadCurve.HalfControl(world, nb0, back, nodeB) - RoadCurve.Mid(world, nb0, back), m, t);
                }
                for (int i = 0; i < n; i++)
                {
                    int d = e[i], cls = world.RoadClass(t, d), nb = g.Nb[t * 6 + d];
                    if (cls == 4) continue;
                    // the other side of the edge: a hex that draws no street on it leaves this one ending square at the edge
                    if (nb >= 0 && !RoadCurve.SkipHex(nb) && !RoadCurve.IsWet(world, nb) && (world.RoadClass(nb, (d + 3) % 6) == 0 || RedundantEntrance(nb, (d + 3) % 6)))
                    { r.OneSided++; r.HardEndsAt.Add(RoadCurve.Mid(world, t, d)); }
                    if (!float.IsNegativeInfinity(RoadCurve.Deck(world, t, nb, -1))) continue;
                    r.Pieces++;
                    float half = RoadCurve.Width(cls) * .5f;
                    var m = RoadCurve.Mid(world, t, d); var ctl = RoadCurve.HalfControl(world, t, d, node);
                    const int samples = 12;
                    for (int step = 0; step < samples; step++)
                    {
                        var a = RoadCurve.Bezier(m, ctl, node, step / (float)samples, out var ta);
                        var b = RoadCurve.Bezier(m, ctl, node, (step + 1) / (float)samples, out var tb);
                        ta = math.normalizesafe(ta, node - m); tb = math.normalizesafe(tb, node - m);
                        var sa = new float2(-ta.y, ta.x); var sb = new float2(-tb.y, tb.x);
                        // (in the strips the street mesh draws it in: CityRenderer.Streets.cs RoadStrip, Across)
                        int across = PerfFlags.OffRoadFix ? 1 : Across(half * 2f);
                        for (int k = 0; k < across; k++)
                        {
                            float f0 = math.lerp(-half, half, k / (float)across), f1 = math.lerp(-half, half, (k + 1) / (float)across);
                            float2 qa = a + sa * f1, qb = a + sa * f0, qc = b + sb * f0, qd = b + sb * f1;
                            Sample(qa, qb, qc, qd, Y(qa), Y(qb), Y(qc), Y(qd), t);
                        }
                    }
                }
            }
            foreach (var lanes in RoadCurve.CompoundLanes.Values)
                foreach (var lane in lanes)
                {
                    var pts = lane.Points;
                    if (pts == null || pts.Length < 2 || math.distancesq(pts[0], near) > reach * reach) continue;
                    r.CompoundLanes++;
                    for (int k = 0; k + 1 < pts.Length; k++)
                    {
                        var ta = math.normalizesafe(pts[math.min(k + 1, pts.Length - 1)] - pts[math.max(k - 1, 0)], new float2(1, 0));
                        var tb = math.normalizesafe(pts[math.min(k + 2, pts.Length - 1)] - pts[k], ta);
                        var sa = new float2(-ta.y, ta.x); var sb = new float2(-tb.y, tb.x);
                        float2 qa = pts[k] + sa * lane.Half, qb = pts[k] - sa * lane.Half, qc = pts[k + 1] - sb * lane.Half, qd = pts[k + 1] + sb * lane.Half;
                        int tile = g.TileAt(pts[k].x, pts[k].y);
                        if (RoadCurve.IsWet(world, tile)) continue;
                        Sample(qa, qb, qc, qd, Y(qa), Y(qb), Y(qc), Y(qd), tile);
                    }
                }
            r.MeanAbs = r.Samples > 0 ? (float)(sumAbs / r.Samples) : 0;
            // the worst hexes of each kind (for the close-up shots)
            foreach (var kv in Worst(sinkByTile, 3)) r.SinkSpots.Add(RoadCurve.Centre(world, kv));
            foreach (var kv in Worst(floatByTile, 3)) r.FloatSpots.Add(RoadCurve.Centre(world, kv));
            foreach (var kv in Worst(kinkByTile, 3)) r.KinkSpots.Add(RoadCurve.Centre(world, kv));
            return r;
        }

        static IEnumerable<int> Worst(Dictionary<int, float> byTile, int count)
        {
            var list = new List<KeyValuePair<int, float>>(byTile);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            for (int i = 0; i < list.Count && i < count; i++) yield return list[i].Key;
        }
    }
}
