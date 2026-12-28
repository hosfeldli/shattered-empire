using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Cities
{
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>
        /// The draped ground layers of a cell (streets, verges, kerbs, base plazas, pads, markings), kept per
        /// layer and emitted lowest first. SE/GroundOverlay draws them in that order (painter's order, pulled
        /// toward the camera along the view ray), so layers a few millimetres apart never z-fight however far
        /// the orthographic camera is, while the true surface depth is still written for everything drawn
        /// later. A layer is a lift above the road surface: quads with the same lift share a layer, and a
        /// higher lift always paints over a lower one.
        /// </summary>
        sealed class GroundLayers
        {
            public struct QuadRecord { public Vector3 A, B, C, D; public Color Color; public SurfaceKind Surface; }
            readonly SortedDictionary<int, List<QuadRecord>> layers = new SortedDictionary<int, List<QuadRecord>>();
            List<QuadRecord> current;
            int currentKey;
            SurfaceKind surface;
            /// <summary>While set, every quad is also copied here with its layer (the base compose cache, CityRenderer.BaseCache.cs).</summary>
            public List<(int layer, QuadRecord quad)> Tap;

            /// <summary>Select the layer for this lift (0.05 mm buckets) and the surface of the following quads.</summary>
            public GroundLayers At(float lift, SurfaceKind kind)
            {
                int key = Mathf.RoundToInt(lift * 20000f);
                if (!layers.TryGetValue(key, out current)) layers[key] = current = new List<QuadRecord>();
                currentKey = key;
                surface = kind;
                return this;
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
            {
                var q = new QuadRecord { A = a, B = b, C = c, D = d, Color = color, Surface = surface };
                current.Add(q);
                Tap?.Add((currentKey, q));
            }

            /// <summary>Append recorded quads to their layers (a cached base compose).</summary>
            public void Replay(List<(int layer, QuadRecord quad)> quads)
            {
                List<QuadRecord> list = null; int key = int.MinValue;
                foreach (var (layer, q) in quads)
                {
                    if (layer != key || list == null)
                    {
                        key = layer;
                        if (!layers.TryGetValue(key, out list)) layers[key] = list = new List<QuadRecord>();
                    }
                    list.Add(q);
                }
            }

            /// <summary>Empty every layer, keeping the lists and their capacity (a pooled instance: CityRenderer.Slicing.cs).</summary>
            public void Reset() { foreach (var list in layers.Values) list.Clear(); current = null; Tap = null; }

            /// <summary>The layers lowest first (a time-sliced build walks them itself: CityRenderer.Slicing.cs).</summary>
            public SortedDictionary<int, List<QuadRecord>>.ValueCollection Layers => layers.Values;

            public Mesh Build(string name)
            {
                var builder = new MeshBuilder();
                foreach (var layer in layers.Values)
                    foreach (var q in layer) builder.Surface(q.Surface).Quad(q.A, q.B, q.C, q.D, q.Color);
                return builder.Build(name);
            }
        }

        static Material groundOverlay;
        static Material GroundOverlayMaterial
        {
            get
            {
                if (groundOverlay != null) return groundOverlay;
                var shader = Resources.Load<Shader>("Shaders/GroundOverlay");
                groundOverlay = shader != null && shader.isSupported ? new Material(shader) { name = "SE Ground overlay" } : RenderResources.Instanced;
                return groundOverlay;
            }
        }

        GroundLayers streetGeometry;
        int streetQuads;

        void BeginStreetMesh()
        {
            streetGeometry = new GroundLayers();
            streetQuads = 0;
        }

        void FinishStreetMesh(Cell cell)
        {
            cell.StreetBatch?.Dispose();
            cell.StreetBatch = null;
            if (cell.Streets != null) Object.Destroy(cell.Streets);
            cell.Streets = null;
            if (streetQuads == 0) return;
            cell.Streets = streetGeometry.Build("Continuous streets and pavements");
            cell.StreetBatch = new InstanceBatch(cell.Streets, GroundOverlayMaterial, 1)
            { Bounds = cell.Streets.bounds, Shadows = ShadowCastingMode.Off };
            cell.StreetBatch.Add(InstanceData.TRS(float3.zero, 0, new float3(1), new float4(1, 1, 1, 0)));
            bmin = math.min(bmin, (float3)cell.Streets.bounds.min);
            bmax = math.max(bmax, (float3)cell.Streets.bounds.max);
            cell.Any = true;
        }

        Vector3 StreetVertex(float2 point, float deck, float lift)
            => MapSpace.W(new float3(point.x, RoadCurve.Height(world, deck, point.x, point.y) + lift, point.y));

        void RoadStrip(float2 a, float2 b, float2 sideA, float2 sideB, float from, float to,
            float deck, float lift, float3 color, SurfaceKind surface, int across = 1)
        {
            // artaudit 2026-12-23: a draped band is split across its width (Across): with only its two edges sampled, a band
            // wider than the terrain's crease spacing cut straight through a ridge or hollow, and the layers under and over it
            // (verge, carriageway, junction disc) did so at different places, so a lower layer showed through in wedges
            // (GroundOverlay.shader reads the strip from the vertex alpha, 16 j + n, and puts uv.x back on the whole band's 0..1:
            // the shader runs it from the 'to' edge, 0, to the 'from' edge, 1)
            var layer = streetGeometry.At(lift, surface);
            for (int k = 0; k < across; k++)
            {
                float f0 = math.lerp(from, to, k / (float)across), f1 = math.lerp(from, to, (k + 1) / (float)across);
                float code = across > 1 ? ((across - 1 - k) * 16 + across + .25f) / 255f : 1f;
                layer.Quad(StreetVertex(a + sideA * f1, deck, lift), StreetVertex(a + sideA * f0, deck, lift),
                    StreetVertex(b + sideB * f0, deck, lift), StreetVertex(b + sideB * f1, deck, lift), new Color(color.x, color.y, color.z, code));
                streetQuads++;
            }
        }

        /// <summary>How many strips a draped country band of this width is split into (about 6 cm each; RoadStrip).</summary>
        public static int Across(float width) => Mathf.Clamp(Mathf.CeilToInt(width / .06f - .01f), 1, 8);

        /// <summary>
        /// A draped disc in one ground layer (a fan of thin wedges): junction mouths, turning circles and the
        /// verge or pavement under them, so half-streets meeting at an angle leave no notch or wedge.
        /// </summary>
        void GroundDisc(float2 c, float radius, float deck, float lift, float3 color, SurfaceKind surface, bool rings = false)
        {
            int segs = Mathf.Clamp(Mathf.CeilToInt(radius * 2 * math.PI / .05f), 12, 40);
            // (rings: a country disc in rings too, so it drapes over a crown or a hollow instead of standing as a tent on its centre)
            int across = rings ? Across(radius) : 1;
            for (int s = 0; s < segs; s++)
            {
                float ta = s * 2 * math.PI / segs, tb = (s + 1) * 2 * math.PI / segs;
                RoadStrip(c, c, new float2(math.sin(ta), math.cos(ta)), new float2(math.sin(tb), math.cos(tb)), 0, radius, deck, lift, color, surface, across);
            }
        }

        bool OverWater(float2 point)
        {
            int tile = world.Grid.TileAt(point.x, point.y);
            if (tile < 0) return false;
            if (world.View.Water[tile] > Ground(point.x, point.y) + .006f) return true;
            if (!world.IsRiver(tile)) return false;
            return OnRiverChannel(tile, point, .06f);
        }

        /// <summary>The drawn river's half-width in hex t (ChunkMeshJob.ChannelWidth: the server's navigation width by flow bucket).</summary>
        float RiverHalfWidth(int t) => math.min(.33f, .13f + (math.max(1, world.FlowBucket(t)) - 1) * .05f);

        /// <summary>
        /// Whether point lies on river hex t's channel (centre to its downstream edge and to each upstream inflow), its
        /// ±15% natural bank variation and wet margin included, plus pad.
        /// </summary>
        bool OnRiverChannel(int t, float2 point, float pad)
        {
            float reach = RiverHalfWidth(t) * 1.45f + pad;
            var c = new float2(world.Grid.NearX(world.Grid.CenterX(t), point.x), world.Grid.CenterZ(t));
            if (math.distancesq(point, c) < reach * reach) return true;
            int downstream = world.FlowDir(t);
            for (int d = 0; d < 6; d++)
            {
                int n = world.Grid.Nb[t * 6 + d];
                if (n < 0 || (d != downstream && !(world.IsRiver(n) && world.FlowDir(n) == (d + 3) % 6))) continue;
                var e = new float2(HexMath.DirX[d], HexMath.DirZ[d]) * RoadCurve.Inradius;
                float s = math.saturate(math.dot(point - c, e) / math.lengthsq(e));
                if (math.distancesq(point, c + e * s) < reach * reach) return true;
            }
            return false;
        }

        void DrapeParcel(float2 center, float yaw, float width, float depth, float3 color, SurfaceKind surface)
        {
            math.sincos(yaw, out float sn, out float cs);
            var forward = new float2(sn, cs); var left = new float2(-cs, sn);
            for (int row = 0; row < 4; row++)
            {
                var a = center + forward * (depth * (row / 4f - .5f));
                var b = center + forward * (depth * ((row + 1) / 4f - .5f));
                RoadStrip(a, b, left, left, -width * .5f, width * .5f, float.NegativeInfinity, -.002f, color, surface);
            }
        }

        /// <summary>Junction mouths of the hex being composed (x, z, radius): kerbs and painted lines stop there.</summary>
        readonly List<float3> streetClear = new List<float3>();

        bool Cleared(float2 p)
        {
            foreach (var c in streetClear) if (math.distancesq(p, c.xy) < c.z * c.z) return true;
            return false;
        }

        /// <summary>
        /// The ground of a junction or turning circle at <paramref name="at"/>, built from the same layers as
        /// the streets meeting there (gravel verge and shoulder on country roads, pavement in town, then the
        /// carriageway on top), so it fills the notches between half-streets meeting at an angle and their
        /// square ends, with no separate box to z-fight against the road surface.
        /// </summary>
        void JunctionPatch(int tile, float2 at, int cls, float radius, bool pavement)
        {
            var style = StyleOf(tile, cls);
            float deck = RoadCurve.Deck(world, tile, -1, -1);
            bool country = !world.IsUrban(tile) && style != StreetStyle.Service;
            var road = StreetColor(tile, -1, cls, false);
            // roads art 2026-12-13: a country junction is drawn in the road bands' own shading (SERoads.hlsl, disc flag)
            var kind = style == StreetStyle.Rural ? (cls == 5 ? SurfaceKind.Rock : SurfaceKind.Soil) : SurfaceKind.Asphalt;   // fb/infra: gravel is crushed stone
            if (!OverWater(at))
            {
                if (country) GroundDisc(at, radius * 2f, deck, -.003f, VergeColor(style), RoadSurface(kind, RoadVerge | RoadDisc), !PerfFlags.OffRoadFix);
                else
                {
                    GroundDisc(at, radius * 1.12f, deck, -.002f, style == StreetStyle.Rural ? new float3(.47f, .46f, .39f) : road * 1.10f,
                        style == StreetStyle.Rural ? SurfaceKind.Soil : SurfaceKind.Concrete);
                    if (pavement) GroundDisc(at, radius + .046f, deck, -.0015f, new float3(.62f, .62f, .58f), SurfaceKind.Concrete);
                }
            }
            // above the street surface and its wheel ruts, below the painted lines (which stop at the mouth)
            GroundDisc(at, radius, deck, .001f, road, country ? RoadSurface(kind, RoadDisc) : kind, country && !PerfFlags.OffRoadFix);
        }

        // roads art 2026-12-13: surface flags read by SERoads.hlsl (GroundOverlay); the low four bits stay the kind
        const int RoadBand = 128, RoadVerge = 256, RoadRuined = 512, RoadDisc = 1024, RoadDeck = 2048;
        static SurfaceKind RoadSurface(SurfaceKind kind, int flags) => (SurfaceKind)((int)kind | RoadBand | flags);
        /// <summary>The verge band's base tone (gravel shoulder; the grass is the terrain, the ditch the shader's own).</summary>
        static float3 VergeColor(StreetStyle style) => style == StreetStyle.Rural ? new float3(.50f, .46f, .38f) : new float3(.50f, .48f, .43f);

        // A single welded ribbon follows the same curves as traffic. Its cross-section
        // samples the terrain; a road on a slope is no longer a staircase of floating boxes.
        // roads art 2026-12-13: outside town the road is two flagged bands (a verge band under the carriageway band)
        // shaded by SERoads.hlsl: rutted dirt tracks with a grassy crown, cracked and patched country asphalt with
        // gravel shoulders, grass verges and ditches, worn by shelling; over water the deck is flagged too and the
        // structure is the Blender bridge kit (CityRenderer.Bridges.cs). endPier: this piece draws the pier at its end.
        void StreetRibbon(int tile, float2 start, float2 control, float2 end, int cls, bool broken, int na, int nb, bool endPier = false)
        {
            const int samples = 12;
            var style = StyleOf(tile, cls);
            float half = RoadCurve.Width(cls) * .5f;
            float deck = RoadCurve.Deck(world, tile, na, nb);
            var road = StreetColor(tile, -1, cls, broken);
            bool sidewalks = Sidewalked(tile) && cls >= 2 && style != StreetStyle.Rail;
            bool country = !world.IsUrban(tile) && style != StreetStyle.Rail && style != StreetStyle.Service;
            var curb = new float3(.59f, .60f, .57f);
            var pavement = new float3(.62f, .62f, .58f);
            var kind = style == StreetStyle.Rural ? (cls == 5 ? SurfaceKind.Rock : SurfaceKind.Soil) : SurfaceKind.Asphalt;   // fb/infra: gravel is crushed stone
            bool anySpan = false;
            for (int step = 0; step <= samples; step++)
                bridgePoint[step] = RoadCurve.Bezier(start, control, end, step / (float)samples, out _);
            // a span is the road over water, or held clear of the ground by the deck (a crossing's deck is level with its
            // highest bank, RoadCurve.SpanLevel, so a valley crossing is a viaduct): both get a deck and the bridge kit
            for (int step = 0; step < samples; step++)
            {
                var m = (bridgePoint[step] + bridgePoint[step + 1]) * .5f;
                anySpan |= bridgeSpan[step] = OverWater(m) || !float.IsNegativeInfinity(deck) && RoadCurve.Height(world, deck, m.x, m.y) - Ground(m.x, m.y) > BridgeLift;
            }
            // one dry step between two spans is still bridge (no abutment pair in the middle of a crossing)
            for (int step = 1; step < samples - 1; step++)
                if (!bridgeSpan[step] && bridgeSpan[step - 1] && bridgeSpan[step + 1]) bridgeSpan[step] = true;
            bool kit = anySpan && BridgeKit;
            bool damaged = kit && world.BridgeDamaged(tile, na);
            // fb/infra: a pontoon footbridge draws its own plank walk at the waterline (CityRenderer.Bridges PontoonStructure)
            bool pontoon = kit && (world.BridgeKind(tile) == 1 || world.BridgeKind(tile) == 0 && na >= 0 && world.BridgeKind(na) == 1);
            for (int step = 0; step < samples; step++)
            {
                float u0 = step / (float)samples, u1 = (step + 1) / (float)samples;
                var a = RoadCurve.Bezier(start, control, end, u0, out var ta);
                var b = RoadCurve.Bezier(start, control, end, u1, out var tb);
                ta = math.normalizesafe(ta, end - start); tb = math.normalizesafe(tb, end - start);
                var sa = new float2(-ta.y, ta.x); var sb = new float2(-tb.y, tb.x);
                bool span = bridgeSpan[step];
                bool gap = broken && BrokenStep(step);
                // a destroyed country road is cratered and broken up, not cut out; town streets and bridges keep the gap
                if (gap && (span || !country)) continue;
                if (style == StreetStyle.Rail)
                {
                    if (!(span && kit)) RoadStrip(a, b, sa, sb, -half * 1.20f, half * 1.20f, deck, 0, new float3(.43f, .42f, .39f), SurfaceKind.Concrete);
                    else RoadStrip(a, b, sa, sb, -half * 1.20f, half * 1.20f, deck, 0, new float3(.34f, .32f, .29f), SurfaceKind.Soil);   // ballast on the truss deck
                    RoadStrip(a, b, sa, sb, -half * .48f, -half * .35f, deck, .008f, new float3(.49f), SurfaceKind.Armor);
                    RoadStrip(a, b, sa, sb, half * .35f, half * .48f, deck, .008f, new float3(.49f), SurfaceKind.Armor);
                    if (step % 2 == 0)
                        RoadStrip(a, math.lerp(a, b, .18f), sa, sb, -half, half, deck, .003f, new float3(.36f, .32f, .27f), SurfaceKind.Plain);
                    continue;
                }
                int ruin = gap ? RoadRuined : 0;
                if (!span)
                {
                    if (country) { if ((DebugHideBridge & 128) == 0)
                        RoadStrip(a, b, sa, sb, -half * 2f, half * 2f, deck, -.003f, VergeColor(style), RoadSurface(kind, RoadVerge | ruin), PerfFlags.OffRoadFix ? 1 : Across(half * 4f)); }
                    else
                    {
                        float wobble = Mathf.Sin((a.x + a.y) * 8 + tile) * .022f;
                        float shoulder = half * (1.14f + wobble);
                        RoadStrip(a, b, sa, sb, -shoulder, shoulder, deck, -.002f,
                            style == StreetStyle.Rural ? new float3(.47f, .46f, .39f) : road * 1.10f,
                            style == StreetStyle.Rural ? SurfaceKind.Soil : SurfaceKind.Concrete);
                    }
                }
                if (span && kit && pontoon) continue;
                if (span && kit)
                {
                    // the deck: planks on a timber bridge, asphalt on the others; the structure is the kit's
                    var deckColor = style == StreetStyle.Rural ? new float3(.44f, .35f, .25f) : road;
                    if ((DebugHideBridge & 64) == 0) RoadStrip(a, b, sa, sb, -half, half, deck, 0, deckColor,
                        RoadSurface(style == StreetStyle.Rural ? SurfaceKind.Plain : SurfaceKind.Asphalt, RoadDeck | (damaged || broken ? RoadRuined : 0)));
                    continue;
                }
                RoadStrip(a, b, sa, sb, -half, half, deck, 0, road,
                    country ? RoadSurface(kind, ruin) : style == StreetStyle.Rural ? SurfaceKind.Soil : SurfaceKind.Asphalt, country && !PerfFlags.OffRoadFix ? Across(half * 2f) : 1);
                if (!span && !country && style == StreetStyle.Rural && cls != 5)
                    for (int side = -1; side <= 1; side += 2)   // wheel ruts worn into the track
                        RoadStrip(a, b, sa, sb, side * half * .56f - half * .12f, side * half * .56f + half * .12f, deck, .0008f, road * .74f, SurfaceKind.Soil);
                // inside a junction mouth the kerbs, pavements and painted lines give way to the crossing street
                bool mouth = Cleared((a + b) * .5f);
                if (!mouth && cls >= 2 && style != StreetStyle.Service && style != StreetStyle.Rural && step % 4 < 2 && !gap)
                    RoadStrip(a, b, sa, sb, -.002f, .002f, deck, .0012f, new float3(.71f, .70f, .62f), country ? RoadSurface(SurfaceKind.Plain, 0) : SurfaceKind.Plain);
                if (sidewalks && !span && !mouth)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float lo = side < 0 ? -half - .012f : half;
                        RoadStrip(a, b, sa, sb, lo, lo + .012f, deck, .006f, curb, SurfaceKind.Concrete);
                        lo = side < 0 ? -half - .048f : half + .012f;
                        RoadStrip(a, b, sa, sb, lo, lo + .036f, deck, .005f, pavement, SurfaceKind.Concrete);
                        if (step % 3 == 1)
                            RoadStrip(a, math.lerp(a, b, .18f), sa, sa, lo, lo + .036f, deck, .0055f, pavement * .82f, SurfaceKind.Plain);
                    }
                if (span)
                {
                    // (no kit models loaded) the old code-built crossing: a slim deck with sides, parapets and piers
                    foreach (int side in new[] { -1, 1 })
                    {
                        var pa = a + sa * (half * side); var pb = b + sb * (half * side);
                        var bottomA = StreetVertex(pa, deck, -.028f); var topA = StreetVertex(pa, deck, -.001f);
                        var bottomB = StreetVertex(pb, deck, -.028f); var topB = StreetVertex(pb, deck, -.001f);
                        if (side < 0) streetGeometry.At(-.03f, SurfaceKind.Concrete).Quad(bottomA, bottomB, topB, topA, new Color(.45f, .46f, .43f));
                        else streetGeometry.At(-.03f, SurfaceKind.Concrete).Quad(bottomB, bottomA, topA, topB, new Color(.45f, .46f, .43f));
                        streetQuads++;
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float edge = side * (half + .008f);
                        RoadStrip(a, b, sa, sb, edge - .004f, edge + .004f, deck, .024f, curb * .9f, SurfaceKind.Concrete);
                    }
                    if (step % 5 == 2)
                    {
                        var point = (a + b) * .5f;
                        float ground = Ground(point.x, point.y) - .015f;
                        float top = RoadCurve.Height(world, deck, point.x, point.y);
                        Put(Part.Concrete, new float3(point.x, ground, point.y), Mathf.Atan2(ta.x, ta.y),
                            new float3(half * .7f, Mathf.Max(.01f, top - ground), .025f), curb * .83f);
                    }
                }
            }
            if (kit) BridgeStructure(tile, na, cls, deck, half, broken, damaged, endPier);
        }
    }
}
