using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    public sealed unsafe partial class CityRenderer
    {
        // ------------------------------------------------------------------ roads art 2026-12-13: the bridge kit
        // A bridge is the road over water: the deck is the street ribbon (SE/GroundOverlay, SERoads.hlsl deck flag) and
        // its structure is the Blender kit (tools/blender/build_bridges.py), instanced per cell like every city part and
        // drawn with its authored LODs by the merged region batches. Per run of over-water steps of a street piece:
        //   bays   (arch, girders, stringers or truss) of about one target length each, on the chord between their ends;
        //   rails  (parapet, railing or fence) on the same chords;
        //   piers  at the joints between bays (and at the piece's ends where the span carries on into the next piece);
        //   abutments where the span meets the bank.
        // The type follows the road class (dirt: timber; rail: a steel truss; paved: a stone arch or a steel girder
        // bridge, stable per crossing). Condition: below half (server econ `bridges`, WorldModel.BridgeDamaged) the bays
        // and rails take their damaged models; a destroyed crossing (road edge cond 0, RoadBroken) loses the middle of
        // the span, which lies in the river as a collapsed heap, its neighbours left broken.

        enum BridgeStyle { Timber, Stone, Steel, Truss, Pontoon }

        /// <summary>Model sizes at reference (build_bridges.py REF_W, REF_L, ABUT_L): bays and rails are scaled to fit.</summary>
        const float BridgeRefW = .275f, BridgeRefL = .2f, BridgeAbutL = .09f;
        /// <summary>Height of the deck above the water (RoadCurve.DeckAt): the waterline for collapsed spans.</summary>
        const float BridgeClearance = RoadCurve.DeckClearance;
        /// <summary>A road this far above the ground under it stands on the bridge (an elevated approach or a viaduct).</summary>
        const float BridgeLift = .08f;

        /// <summary>Dev (polish-2, finding batches on a bridge): skip parts by bit, then DirtyAll(). 1 bays, 2 rails, 4 piers,
        /// 8 steel caps, 16 abutments, 32 fallen spans, 64 the deck strip, 128 the verge band of non-span steps; 256 restores
        /// the old bay split (no curve subdivision, for before/after).</summary>
        public static int DebugHideBridge;

        static bool? bridgeKitCache;
        static bool BridgeKit => bridgeKitCache ??= ModelLibrary.Get("BridgeStone_Bay") != null;

        static BridgeStyle StyleOfBridge(int cls, float deck, int kind = 0)
        {
            // fb/infra: a bridge built with the Infrastructure tool shows its type (server roads.js bridge, WorldModel.BridgeKind):
            // a pontoon footbridge on floats, a timber trestle, a steel girder bridge on concrete piers
            if (kind == 1) return BridgeStyle.Pontoon;
            if (kind == 2) return BridgeStyle.Timber;
            if (kind == 3) return BridgeStyle.Steel;
            if (cls == 1) return BridgeStyle.Timber;
            if (cls == 4) return BridgeStyle.Truss;
            // one crossing shares one deck level (RoadCurve.SpanLevel), so every piece of it picks the same type
            int key = (int)math.round(deck * 400f) * 7 + cls;
            return Hash(key, 977) < (cls == 3 ? .3f : .55f) ? BridgeStyle.Stone : BridgeStyle.Steel;
        }

        static float BridgeBayLength(BridgeStyle s) => s == BridgeStyle.Timber ? .11f : s == BridgeStyle.Stone ? .17f : s == BridgeStyle.Truss ? .26f : .22f;
        /// <summary>How far below the deck top the piers start (the arch springing, the girders' or stringers' underside).</summary>
        static float BridgePierTop(BridgeStyle s) => s == BridgeStyle.Timber ? .028f : s == BridgeStyle.Stone ? .045f : s == BridgeStyle.Truss ? .032f : .052f;

        static Part BayPart(BridgeStyle s, bool dmg) => s switch
        {
            BridgeStyle.Timber => dmg ? Part.BrTimberBayD : Part.BrTimberBay,
            BridgeStyle.Stone => dmg ? Part.BrStoneBayD : Part.BrStoneBay,
            BridgeStyle.Truss => dmg ? Part.BrTrussBayD : Part.BrTrussBay,
            _ => dmg ? Part.BrSteelBayD : Part.BrSteelBay,
        };
        static Part RailPart(BridgeStyle s, bool dmg) => s switch
        {
            BridgeStyle.Timber => dmg ? Part.BrTimberRailD : Part.BrTimberRail,
            BridgeStyle.Stone => dmg ? Part.BrStoneRailD : Part.BrStoneRail,
            _ => dmg ? Part.BrSteelRailD : Part.BrSteelRail,
        };
        static Part PierPart(BridgeStyle s) => s == BridgeStyle.Timber ? Part.BrTimberPier : s == BridgeStyle.Stone ? Part.BrStonePier : Part.BrSteelPier;
        static Part AbutPart(BridgeStyle s) => s == BridgeStyle.Timber ? Part.BrTimberAbut : s == BridgeStyle.Stone ? Part.BrStoneAbut : Part.BrConcAbut;
        static Part FallenPart(BridgeStyle s) => s == BridgeStyle.Timber ? Part.BrTimberFallen : s == BridgeStyle.Stone ? Part.BrStoneFallen : Part.BrSteelFallen;

        /// <summary>The street piece being drawn, sampled at its step ends (StreetRibbon fills these).</summary>
        readonly float2[] bridgePoint = new float2[13];
        readonly bool[] bridgeSpan = new bool[12];

        /// <summary>Whether step s of a broken piece is gone (StreetRibbon's gap: the middle third of the piece).</summary>
        static bool BrokenStep(int s) => s >= 4 && s <= 7;

        /// <summary>
        /// The bridge structure of one street piece (12 steps, points in <see cref="bridgePoint"/>, over-water flags in
        /// <see cref="bridgeSpan"/>). startShared: the piece starts on a hex edge it shares with the next hex's piece (a
        /// pier stands there only once: drawn by the lower tile index). endPier: draw the pier at the piece's end (the
        /// hex's junction, once per hex).
        /// </summary>
        void BridgeStructure(int tile, int na, int cls, float deck, float half, bool broken, bool damaged, bool endPier)
        {
            if (!BridgeKit) return;
            int kind = world.BridgeKind(tile);
            if (kind == 0 && na >= 0) kind = world.BridgeKind(na);
            var style = StyleOfBridge(cls, deck, kind);
            if (style == BridgeStyle.Pontoon) { PontoonStructure(tile, deck, half, broken); return; }
            float width = (half + .02f) * 2f / BridgeRefW;
            float bayTarget = BridgeBayLength(style);
            float tone = .92f + Hash((int)math.round(deck * 400f), 31) * .14f;
            var color = new float3(tone, tone * .985f, tone * .96f);
            for (int s = 0; s < 12;)
            {
                if (!bridgeSpan[s]) { s++; continue; }
                int e = s;
                while (e < 12 && bridgeSpan[e]) e++;
                BridgeRun(tile, na, style, s, e, deck, width, bayTarget, broken, damaged, endPier, color);
                s = e;
            }
        }

        void BridgeRun(int tile, int na, BridgeStyle style, int s0, int s1, float deck, float width, float bayTarget,
            bool broken, bool damaged, bool endPier, float3 color)
        {
            // arc length along the run's steps
            float* acc = stackalloc float[13];
            acc[s0] = 0;
            for (int s = s0; s < s1; s++) acc[s + 1] = acc[s] + math.distance(bridgePoint[s], bridgePoint[s + 1]);
            float length = acc[s1];
            if (length < .02f) return;
            int bays = math.max(1, (int)math.round(length / bayTarget));
            // 0.8.1 polish-2: a bay is straight (on the chord between its ends) while the deck ribbon follows the curve, so on
            // a tight curve the chord cuts inside the arc and the bay's pale slab and its rail showed beside the asphalt as
            // light rectangles (the steep viaduct's curved approach). Split such runs into shorter bays until no bay strays
            // more than BridgeMaxSag from the road's centre line.
            while ((DebugHideBridge & 256) == 0 && bays < 24 && BaySag(acc, s0, s1, length, bays) > BridgeMaxSag) bays++;
            float pierTop = BridgePierTop(style);
            var dmgColor = color * new float3(.86f, .84f, .82f);
            for (int k = 0; k < bays; k++)
            {
                var q0 = RunPoint(acc, s0, s1, length * k / bays);
                var q1 = RunPoint(acc, s0, s1, length * (k + 1) / bays);
                var mid = (q0 + q1) * .5f;
                var dir = q1 - q0;
                float bayLength = math.length(dir);
                if (bayLength < 1e-4f) continue;
                float yaw = math.atan2(dir.x, dir.y);
                // on an approach ramp the deck slopes: the bay follows it (pitched about its middle)
                float h0 = RoadCurve.Height(world, deck, q0.x, q0.y), h1 = RoadCurve.Height(world, deck, q1.x, q1.y);
                // (a curved ramp sags below the chord: sink the bay by the sag so its slab never shows through the deck)
                float top = math.min((h0 + h1) * .5f, RoadCurve.Height(world, deck, mid.x, mid.y)) - .003f;
                var tilt = math.mul(quaternion.RotateY(MapSpace.Yaw(yaw)), quaternion.RotateX(-math.atan2(h1 - h0, bayLength)));
                // which step the bay's middle falls in: a destroyed piece loses the bays over its gap
                int step = StepAt(acc, s0, s1, length * (k + .5f) / bays);
                bool gone = broken && BrokenStep(step);
                bool nearGap = broken && !gone;
                bool hurt = damaged && Hash(tile * 13 + k, 641) < .6f || nearGap;
                var tint = hurt ? dmgColor : color;
                var size = new float3(width, 1f, bayLength / BridgeRefL * 1.015f);
                if (gone)
                {
                    // the collapsed span lies in the river at the waterline, or on the ground under a viaduct
                    float ground = Ground(mid.x, mid.y);
                    float water = OverWater(mid) ? math.max(ground, top - BridgeClearance - .004f) : ground - .004f;
                    if ((DebugHideBridge & 32) == 0) Put(FallenPart(style), new float3(mid.x, water, mid.y), yaw + (Hash(tile, k + 70) - .5f) * .5f,
                        new float3(width * 1.1f, 1f, bayLength / BridgeRefL), dmgColor * .9f);
                    continue;
                }
                if ((DebugHideBridge & 1) == 0) PutRot(BayPart(style, hurt), new float3(mid.x, top, mid.y), tilt, size, tint);
                if (style != BridgeStyle.Truss && (DebugHideBridge & 2) == 0)
                {
                    // 0.8.1 polish: on a curve the straight rails of neighbouring bays leave a gap on the outside of each
                    // joint; each rail grows by the deck half-width times the larger turn to its neighbours, closing it
                    float turn = 0;
                    if (k > 0) turn = math.max(turn, TurnAngle(RunPoint(acc, s0, s1, length * (k - 1) / bays), q0, q1));
                    if (k + 1 < bays) turn = math.max(turn, TurnAngle(q0, q1, RunPoint(acc, s0, s1, length * (k + 2) / bays)));
                    float railLength = bayLength * 1.015f + width * BridgeRefW * .5f * math.min(turn, .6f);
                    PutRot(RailPart(style, hurt), new float3(mid.x, top, mid.y), tilt, new float3(width, 1f, railLength / BridgeRefL), tint);
                }
            }
            // piers: between bays, and at the piece's ends where the span carries on into the neighbouring piece
            for (int k = 0; k <= bays; k++)
            {
                if (k == 0 && (s0 != 0 || na >= 0 && na < tile)) continue;
                if (k == bays && (s1 != 12 || !endPier)) continue;
                var q = RunPoint(acc, s0, s1, length * k / bays);
                var dir = RunPoint(acc, s0, s1, math.min(length, length * k / bays + .01f)) - RunPoint(acc, s0, s1, math.max(0, length * k / bays - .01f));
                float yaw = math.atan2(dir.x, dir.y);
                float top = RoadCurve.Height(world, deck, q.x, q.y) - pierTop;
                float bed = Ground(q.x, q.y) - .03f;
                if (top - bed < .01f) continue;
                if (style == BridgeStyle.Steel || style == BridgeStyle.Truss)
                {
                    // a steel crossing's pier: the cap beam at its real size, the columns scaled down to the ground
                    if ((DebugHideBridge & 8) == 0) Put(Part.BrSteelCap, new float3(q.x, top, q.y), yaw, new float3(width, 1f, 1f), color * .97f);
                    top -= .04f;
                    if (top - bed < .01f) continue;
                }
                if ((DebugHideBridge & 4) == 0) Put(PierPart(style), new float3(q.x, top, q.y), yaw, new float3(width, top - bed, 1f), color * .97f);
            }
            // abutments where the run meets the bank (not at a piece boundary, where the span continues)
            if (s0 > 0) Abutment(style, bridgePoint[s0], bridgePoint[s0 - 1], deck, width, color);
            if (s1 < 12) Abutment(style, bridgePoint[s1], bridgePoint[s1 + 1], deck, width, color);
        }

        void Abutment(BridgeStyle style, float2 at, float2 landward, float deck, float width, float3 color)
        {
            var dir = math.normalizesafe(landward - at);
            float yaw = math.atan2(dir.x, dir.y);
            float top = RoadCurve.Height(world, deck, at.x, at.y) - .002f;
            if ((DebugHideBridge & 16) == 0) Put(AbutPart(style), new float3(at.x, top, at.y), yaw, new float3(width, 1f, 1f), color * .97f);
        }

        /// <summary>
        /// fb/infra: a pontoon footbridge (the Infrastructure tool's infantry-only crossing): a narrow plank walk on a row of
        /// dark steel floats moored at the waterline, rope rails on short posts, a timber landing ramp at each bank. Built
        /// from the shared primitives (no kit model), on the same span steps as the kit bridges; a destroyed one loses the
        /// floats over its gap.
        /// </summary>
        void PontoonStructure(int tile, float deck, float half, bool broken)
        {
            var floatColor = new float3(.20f, .23f, .22f);
            var plank = new float3(.47f, .37f, .25f);
            var rope = new float3(.62f, .55f, .40f);
            float walk = math.min(half, .07f);
            for (int s = 0; s < 12; s++)
            {
                if (!bridgeSpan[s]) continue;
                if (broken && BrokenStep(s)) continue;
                var a = bridgePoint[s]; var b = bridgePoint[s + 1];
                var mid = (a + b) * .5f; var dir = b - a;
                float len = math.length(dir);
                if (len < 1e-4f) continue;
                float yaw = math.atan2(dir.x, dir.y);
                var side = new float2(dir.y, -dir.x) / len;
                float top = RoadCurve.Height(world, deck, mid.x, mid.y);
                float water = OverWater(mid) ? math.max(Ground(mid.x, mid.y), top - BridgeClearance) : Ground(mid.x, mid.y);
                // a float under every other step (a boat hull across the walk), the walk's planks on it
                if (s % 2 == 0 && OverWater(mid))
                    Put(Part.Box, new float3(mid.x, water - .012f, mid.y), yaw, new float3(walk * 3.1f, .032f, len * .78f), floatColor);
                float deckY = math.max(water + .02f, top - .03f);
                Put(Part.Box, new float3(mid.x, deckY - .008f, mid.y), yaw, new float3(walk * 2f, .01f, len * 1.04f), plank);
                // stringers from the floats up to the walk where the banks hold it high
                if (deckY - water > .03f && s % 2 == 0)
                    for (int k = -1; k <= 1; k += 2)
                        Put(Part.Box, new float3(mid.x + side.x * walk * k, water, mid.y + side.y * walk * k), yaw, new float3(.008f, deckY - water, .008f), plank * .8f);
                // rope rails on posts
                for (int k = -1; k <= 1; k += 2)
                {
                    var px = mid + side * walk * 1.05f * k;
                    Put(Part.Box, new float3(px.x, deckY + .028f, px.y), yaw, new float3(.0035f, .0035f, len * 1.02f), rope);
                    if (s % 2 == 0) Put(Part.Box, new float3(px.x, deckY - .002f, px.y), yaw, new float3(.006f, .034f, .006f), plank * .85f);
                }
            }
        }

        /// <summary>The most a straight bay may stray from the curved deck's centre line (map units).</summary>
        const float BridgeMaxSag = .006f;

        /// <summary>The largest distance of the run's curve from its bays' chords, with the run cut into <paramref name="bays"/> bays.</summary>
        float BaySag(float* acc, int s0, int s1, float length, int bays)
        {
            float worst = 0f;
            for (int k = 0; k < bays; k++)
            {
                var q0 = RunPoint(acc, s0, s1, length * k / bays);
                var q1 = RunPoint(acc, s0, s1, length * (k + 1) / bays);
                var d = q1 - q0; float l = math.length(d);
                if (l < 1e-5f) continue;
                for (int f = 1; f < 4; f++)
                {
                    var p = RunPoint(acc, s0, s1, length * (k + f * .25f) / bays) - q0;
                    worst = math.max(worst, math.abs(d.x * p.y - d.y * p.x) / l);
                }
            }
            return worst;
        }

        /// <summary>The turn (radians, unsigned) at b between the chords a-b and b-c.</summary>
        static float TurnAngle(float2 a, float2 b, float2 c)
        {
            float2 u = math.normalizesafe(b - a), v = math.normalizesafe(c - b);
            return math.acos(math.clamp(math.dot(u, v), -1f, 1f));
        }

        float2 RunPoint(float* acc, int s0, int s1, float d)
        {
            for (int s = s0; s < s1; s++)
                if (d <= acc[s + 1] || s == s1 - 1)
                {
                    float seg = math.max(1e-6f, acc[s + 1] - acc[s]);
                    return math.lerp(bridgePoint[s], bridgePoint[s + 1], math.saturate((d - acc[s]) / seg));
                }
            return bridgePoint[s1];
        }

        static int StepAt(float* acc, int s0, int s1, float d)
        {
            for (int s = s0; s < s1; s++) if (d <= acc[s + 1]) return s;
            return s1 - 1;
        }

        /// <summary>The kit's meshes, in <see cref="Part"/> order from <see cref="Part.BrStoneBay"/> (CreateCell).</summary>
        static Mesh[] BridgeMeshes() => new[]
        {
            ModelLibrary.Or("BridgeStone_Bay", MeshKit.Box), ModelLibrary.Or("BridgeStone_Bay_D", MeshKit.Box),
            ModelLibrary.Or("BridgeStone_Rail", MeshKit.Box), ModelLibrary.Or("BridgeStone_Rail_D", MeshKit.Box),
            ModelLibrary.Or("BridgeStone_Pier", MeshKit.Box), ModelLibrary.Or("BridgeStone_Abut", MeshKit.Box), ModelLibrary.Or("BridgeStone_Fallen", MeshKit.Box),
            ModelLibrary.Or("BridgeSteel_Bay", MeshKit.Box), ModelLibrary.Or("BridgeSteel_Bay_D", MeshKit.Box),
            ModelLibrary.Or("BridgeSteel_Rail", MeshKit.Box), ModelLibrary.Or("BridgeSteel_Rail_D", MeshKit.Box),
            ModelLibrary.Or("BridgeSteel_Pier", MeshKit.Box), ModelLibrary.Or("BridgeConc_Abut", MeshKit.Box), ModelLibrary.Or("BridgeSteel_Fallen", MeshKit.Box),
            ModelLibrary.Or("BridgeTimber_Bay", MeshKit.Box), ModelLibrary.Or("BridgeTimber_Bay_D", MeshKit.Box),
            ModelLibrary.Or("BridgeTimber_Rail", MeshKit.Box), ModelLibrary.Or("BridgeTimber_Rail_D", MeshKit.Box),
            ModelLibrary.Or("BridgeTimber_Pier", MeshKit.Box), ModelLibrary.Or("BridgeTimber_Abut", MeshKit.Box), ModelLibrary.Or("BridgeTimber_Fallen", MeshKit.Box),
            ModelLibrary.Or("BridgeTruss_Bay", MeshKit.Box), ModelLibrary.Or("BridgeTruss_Bay_D", MeshKit.Box), ModelLibrary.Or("BridgeSteel_Cap", MeshKit.Box),
        };
    }
}
