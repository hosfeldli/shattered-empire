using System.Collections.Generic;
using System.Linq;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    public sealed unsafe partial class CityRenderer
    {
        sealed class CompoundRoute
        {
            public float2[] Points;
            public float Width = .235f, EndWidth = .235f, EndPavement = .05f;
            public bool Closed, Pavement = true;
            public float3 EndColor = new float3(.286f, .288f, .296f), BaseColor = new float3(.286f, .288f, .296f);
            public SurfaceKind Surface = SurfaceKind.Asphalt;
            /// <summary>A junction apron (radius) at Points[0] instead of a lane: drawn as a disc, not published as a lane.</summary>
            public float Apron;
            /// <summary>env-art: the socket id a docking causeway leads to (-1: not a causeway). Unheld compounds draw it as a lot apron.</summary>
            public int Lot = -1;
            /// <summary>shoreline roads pass (2026-12-23): a country lane (class 1) arriving at the base, drawn as the lane it is
            /// outside (a rutted dirt track with its verge) all the way to the hub, not as a flat strip of track-coloured asphalt.</summary>
            public bool Country;
        }

        /// <summary>The hex base height under a map point (no craters or relief: a stable input for road layout).</summary>
        float HexHeightAt(float2 p)
        {
            int tile = world.Grid.TileAt(p.x, p.y);
            return tile >= 0 ? world.Height[tile] : 0f;
        }

        static float2 Cubic(float2 a, float2 b, float2 c, float2 d, float t)
        { float u = 1 - t; return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d; }

        /// <summary>
        /// Client skip radius of a compound: hexes whose centre lies within it draw no hex streets; their road
        /// edges become compound approaches that end on the outer portals. It covers the first two hex rings
        /// so every portal lies outside the base foundation and no outside street can cross a socket pad.
        /// </summary>
        const float CompoundSkipRadius = 3.6f;

        /// <summary>The radius of a base's round foundation: it holds every socket pad with a margin.</summary>
        static float FoundationRadius(float2 origin, BaseParcel[] lots)
        {
            float reach = 1.9f;
            foreach (var lot in lots)
            {
                float w = lot.Width > .1f ? lot.Width : .95f, d = lot.Depth > .1f ? lot.Depth : .88f;
                // the pad's outer corners (the socket faces the hub, so its back edge is farthest)
                float along = math.distance(origin, new float2(lot.X, lot.Z)) + d * .5f + .07f;
                reach = math.max(reach, math.sqrt(along * along + (w * .5f + .07f) * (w * .5f + .07f)) + .06f);
            }
            return math.min(reach, 3.0f);
        }

        List<CompoundRoute> BuildCompoundRoadNetwork(ObjectiveSite site, BaseParcel[] lots, float2[] nodes)
        {
            var result = new List<CompoundRoute>();
            var loop = new List<float2>(); var origin = new float2(site.X, site.Z);
            int count = lots.Length;
            for (int i = 0; i < count; i++) for (int k = 0; k < 20; k++)
                loop.Add(Catmull(nodes[(i + count - 1) % count], nodes[i], nodes[(i + 1) % count], nodes[(i + 2) % count], k / 20f));
            loop.Add(loop[0]);
            // fb/baseground: in the compound scheme the base's own roads are one asphalt (CityRenderer.BaseGround.cs)
            var tar = Scheme ? RoadAsphalt : new float3(.286f, .288f, .296f);
            result.Add(new CompoundRoute { Points = loop.ToArray(), Closed = true, BaseColor = tar, EndColor = tar });
            // Docking causeways: concrete spurs from the ring road to each socket's threshold.
            for (int i = 0; i < count; i++)
            {
                var front = new float2(math.sin(lots[i].Yaw), math.cos(lots[i].Yaw));
                float depth = lots[i].Depth > .1f ? lots[i].Depth : .88f;
                var end = new float2(lots[i].X, lots[i].Z) + front * (depth * .5f - .02f);
                var points = new float2[12];
                for (int k = 0; k < points.Length; k++) points[k] = math.lerp(nodes[i], end, k / (float)(points.Length - 1));
                // fb/baseground: the access road to a plot is asphalt with kerbed pavements like the ring road it leaves (it was a
                // concrete causeway laid half across the ring road)
                if (Scheme) result.Add(new CompoundRoute { Points = points, Width = .19f, EndWidth = .23f, Pavement = true, EndPavement = .022f,
                    BaseColor = tar, EndColor = tar, Surface = SurfaceKind.Asphalt, Lot = lots[i].Id });
                else
                result.Add(new CompoundRoute { Points = points, Width = .19f, EndWidth = .24f, Pavement = false,
                    BaseColor = CausewayConcrete, EndColor = CausewayConcrete, Surface = SurfaceKind.Concrete, Lot = lots[i].Id });
            }
            float clear = FoundationRadius(origin, lots) + .16f;

            // Only authoritative road edges can produce entrances. Each continuation
            // terminates at the SAME edge portal as the outside half-street, with its
            // tangent and carriageway width. No independent decorative road stubs.
            var anchors = new Dictionary<int, List<(int tile, int direction)>>();
            var g = world.Grid; int row = site.Tile / g.W, column = site.Tile % g.W;
            for (int r = Mathf.Max(0, row - 4); r <= Mathf.Min(g.H - 1, row + 4); r++)
                for (int q0 = column - 5; q0 <= column + 5; q0++)
                {
                    int q = g.Wrap ? HexMath.PosMod(q0, g.W) : q0;
                    if (q < 0 || q >= g.W) continue;
                    int tile = r * g.W + q;
                    if (world.Known[tile] == 0 || math.distance(RoadCurve.Centre(world, tile), origin) < CompoundSkipRadius) continue;
                    for (int d = 0; d < 6; d++)
                    {
                        int n = g.Nb[tile * 6 + d];
                        if (n < 0 || world.RoadClass(tile, d) == 0 || world.RoadClass(tile, d) == 4 || world.RoadBroken(tile, d)
                            || math.distance(RoadCurve.Centre(world, n), origin) >= CompoundSkipRadius || RedundantEntrance(tile, d)) continue;
                        var bearing = math.normalizesafe(RoadCurve.Mid(world, tile, d) - origin);
                        int gap = 0; float best = -2;
                        for (int i = 0; i < count; i++)
                        {
                            var between = loop[i * 20 + 10];
                            float score = math.dot(math.normalizesafe(between - origin), bearing);
                            if (score > best) { best = score; gap = i; }
                        }
                        if (!anchors.TryGetValue(gap, out var list)) anchors[gap] = list = new List<(int, int)>();
                        list.Add((tile, d));
                    }
                }
            foreach (var entry in anchors.OrderBy(a => a.Key))
            {
                // Every entrance leaves the ring road straight out through the gap between two sockets and
                // only bends toward its portal once it is past the foundation, so it never crosses a pad.
                var mouth = loop[entry.Key * 20 + 10];
                var radial = math.normalizesafe(mouth - origin);
                var hub = origin + radial * clear;
                var trunk = new float2[24];
                for (int k = 0; k < trunk.Length; k++) trunk[k] = math.lerp(mouth, hub, k / (float)(trunk.Length - 1));
                result.Add(new CompoundRoute { Points = trunk, BaseColor = tar, EndColor = tar });
                // where the trunk leaves the ring road and where its approaches fork: a junction apron, so the
                // mouths read as real intersections rather than lanes overlapping at a point
                result.Add(new CompoundRoute { Points = new[] { mouth }, Apron = .17f, BaseColor = tar });
                bool countryApproach = !PerfFlags.OffRoadFix && entry.Value.Any(x => world.RoadClass(x.tile, x.direction) == 1);
                // (a dirt lane starting at the hub needs the mouth too: the asphalt trunk would end square there)
                if (entry.Value.Count > 1 || countryApproach) result.Add(new CompoundRoute { Points = new[] { hub }, Apron = .16f, BaseColor = tar });
                foreach (var anchor in entry.Value)
                {
                    var end = RoadCurve.Mid(world, anchor.tile, anchor.direction);
                    var outward = math.normalizesafe(RoadCurve.HalfControl(world, anchor.tile, anchor.direction, RoadCurve.Node(world, anchor.tile)) - end, radial);
                    float reach = math.distance(hub, end);
                    var a = hub + radial * Mathf.Min(.75f, reach * .45f);
                    var b = end - outward * Mathf.Min(.5f, reach * .38f);
                    // Varied bends: past the foundation an approach swings to one side, the side that keeps it
                    // nearest level ground (hex heights, so craters never re-route it), with a stable per-entrance
                    // preference; short approaches stay nearly straight.
                    var lateral = new float2(-radial.y, radial.x);
                    float swing = Mathf.Min(.42f, reach * .2f) * (.55f + .45f * Hash(site.Id * 131 + anchor.tile, anchor.direction + 17));
                    float bias = Hash(site.Id * 137 + anchor.tile, anchor.direction + 29) - .5f;
                    float best = float.MaxValue, chosen = 0;
                    for (int option = -1; option <= 1; option++)
                    {
                        var ca = a + lateral * (option * swing); var cb = b + lateral * (option * swing * .55f);
                        float climb = 0, previous = HexHeightAt(hub);
                        for (int k = 1; k <= 6; k++) { float h = HexHeightAt(Cubic(hub, ca, cb, end, k / 6f)); climb += math.abs(h - previous); previous = h; }
                        // a straight run is the default only on flat ground; otherwise the bend with less climbing wins
                        float cost = climb + (option == 0 ? 0 : .02f - .005f * option * math.sign(bias));
                        if (cost < best - 1e-5f) { best = cost; chosen = option; }
                    }
                    if (chosen == 0 && math.abs(bias) > .18f) chosen = math.sign(bias) * .5f;   // gentle bend on flat ground
                    a += lateral * (chosen * swing); b += lateral * (chosen * swing * .55f);
                    var points = new float2[40];
                    for (int k = 0; k < points.Length; k++) points[k] = Cubic(hub, a, b, end, k / (float)(points.Length - 1));
                    int cls = world.RoadClass(anchor.tile, anchor.direction);
                    if (cls == 1 && !PerfFlags.OffRoadFix)
                    {
                        result.Add(new CompoundRoute { Points = points, Width = RoadCurve.Width(1), EndWidth = RoadCurve.Width(1), Pavement = false, Country = true,
                            BaseColor = StreetColor(anchor.tile, -1, 1, false), EndColor = StreetColor(anchor.tile, -1, 1, false), Surface = SurfaceKind.Soil });
                        continue;
                    }
                    // country roads (class 1) arrive as kerbless lanes in their own surface colour; streets keep the verge
                    result.Add(new CompoundRoute { Points = points, EndWidth = RoadCurve.Width(cls), BaseColor = tar,
                        EndPavement = Sidewalked(anchor.tile) && cls >= 2 ? .048f : 0, Pavement = cls >= 2,
                        EndColor = StreetColor(anchor.tile, -1, cls, false) });
                }
            }
            return result;
        }

        static bool EntranceEdge(WorldModel w, int tile, int d)
            => w.RoadClass(tile, d) != 0 && w.RoadClass(tile, d) != 4 && !w.RoadBroken(tile, d);

        float2 CompoundCentreAround(int tile)
        {
            var c = RoadCurve.Centre(world, tile);
            foreach (var s in objectiveByTile.Values)
                if (s.IsBase && s.Parcels != null && s.Parcels.Length >= MinRingParcels && math.distancesq(c, new float2(s.X, s.Z)) < CompoundSkipRadius * CompoundSkipRadius) return new float2(s.X, s.Z);
            return c;
        }

        /// <summary>
        /// One entrance per outside hex. The hex road graph often runs two parallel links from one hex into a
        /// compound; drawn literally they become two approach roads crossing in an X at that hex. Only the road
        /// edge nearest the base centre enters: the others get neither an approach nor a half-street.
        /// </summary>
        bool RedundantEntrance(int tile, int d)
        {
            if (!ActionRts || ComposeRingApproaches(tile) || !EntranceEdge(world, tile, d)) return false;
            int n = world.Grid.Nb[tile * 6 + d];
            if (n < 0 || !ComposeRingApproaches(n)) return false;
            int keep = -1; float best = float.MaxValue;
            for (int k = 0; k < 6; k++)
            {
                int m = world.Grid.Nb[tile * 6 + k];
                if (m < 0 || !EntranceEdge(world, tile, k) || !ComposeRingApproaches(m)) continue;
                float distance = math.distancesq(RoadCurve.Mid(world, tile, k), CompoundCentreAround(m));
                if (distance < best - 1e-6f) { best = distance; keep = k; }
            }
            return keep >= 0 && keep != d;
        }

        /// <summary>fb/baseground: how many of a lane's points one drawn segment spans, so segments run about .12 long (SE_BaseYard2
        /// dashes the centre line once per drawn segment).</summary>
        static int LaneStride(CompoundRoute route)
        {
            int n = route.Points.Length;
            if (n < 3) return 1;
            float length = 0;
            for (int k = 0; k + 1 < n; k++) length += math.distance(route.Points[k], route.Points[k + 1]);
            return Mathf.Clamp(Mathf.RoundToInt(.12f / math.max(1e-4f, length / (n - 1))), 1, 4);
        }

        static float RouteHalf(CompoundRoute route, float sample)
            => .5f * math.lerp(route.Width, route.EndWidth, math.smoothstep(.25f, 1, sample / (route.Points.Length - 1)));

        static float2 RouteSide(CompoundRoute route, int sample)
        {
            int last = route.Points.Length - 1;
            int previous = sample == 0 ? route.Closed ? last - 1 : 0 : sample - 1;
            int next = sample == last ? route.Closed ? 1 : last : sample + 1;
            var tangent = math.normalizesafe(route.Points[next] - route.Points[previous], new float2(1, 0));
            return new float2(-tangent.y, tangent.x);
        }

        void CompoundBand(float2 a, float2 b, float2 sa, float2 sb, float fromA, float toA, float fromB, float toB, float lift, float3 color, SurfaceKind material)
        {
            streetGeometry.At(lift, material).Quad(StreetVertex(a + sa * math.max(fromA, toA), float.NegativeInfinity, lift),
                StreetVertex(a + sa * math.min(fromA, toA), float.NegativeInfinity, lift), StreetVertex(b + sb * math.min(fromB, toB), float.NegativeInfinity, lift),
                StreetVertex(b + sb * math.max(fromB, toB), float.NegativeInfinity, lift), new Color(color.x, color.y, color.z));
            streetQuads++;
        }

        void DrawCompoundRoadNetwork(List<CompoundRoute> routes, bool restored)
        {
            // one source for both paths (CityRenderer.Slicing.cs): it only yields inside a sliced compose
            var steps = DrawCompoundRoadNetworkSteps(routes, restored);
            while (steps.MoveNext()) { }
        }
    }
}
