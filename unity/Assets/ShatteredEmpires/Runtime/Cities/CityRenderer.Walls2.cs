using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// The city wall from authored modules (2026-12-30, user: "all the other buildings in the base need to be this quality
    /// level as well and the wall as well"). tools/blender/build_base_wall.py models it with the headquarters' kit
    /// (docs/art/BASE_KIT.md): cast pale concrete with piers, coping, plinth and joints, no castle forms.
    /// <list type="bullet">
    /// <item><b>Level 1:</b> a low wall of sunk fields between piers; square lamp posts at the joints; gate posts with a small guard
    /// room and a red and white sliding barrier.</item>
    /// <item><b>Level 2:</b> T-wall panels with tapered buttresses, wire on leaning posts and a firing step inside; low square towers;
    /// square gate towers.</item>
    /// <item><b>Level 3:</b> tall battered panels, a parapet with firing slits and a railed walk; the concrete guard tower of the
    /// headquarters; two-storey gate houses.</item>
    /// </list>
    /// This file sets the modules along a piece's arc exactly as the server blocks it: whole bays of <see cref="Bay"/>, stretched a
    /// little to fit. A module's +x points to LOWER bearings and its own pier stands at its -x end, so a bay brings the pier of its
    /// higher end; a tower stands at the higher end of a piece, and at the lower one only where no finished piece follows. At a
    /// gate the last bay stops at the gate house. Work runs along the piece bay by bay (bars, forms, the finished bay). Damage
    /// swaps bays for chipped, breached and fallen ones by band. A destroyed neighbour leaves a broken end, its gap a line of
    /// rubble. The team's colour is a narrow muted band in a recess of every pier, tower and gate house.
    /// The modules are batch slots behind the staged buildings (CityRenderer.StagedModels.cs), so the base cache, patches and
    /// region batches treat them like any building; the sliding leaves are drawn every frame (CityRenderer.Gates.cs).
    /// -perf-off walls2, or a build without the models: the box wall of CityRenderer.Walls.cs.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        // a level's modules, then the shared ones (Models/Wall_<level><kind>, Wall_<shared>)
        enum WallKind { A, B, C, Chipped, Breached, Fallen, EndLow, EndHigh, Tower, TowerTorn, TowerStump, GateLow, GateHigh, GateLowTorn, GateHighTorn, Count }
        enum WallShared { Sill, Cage, Form, RubbleA, RubbleB, RubbleC, Count }
        static readonly string[] WallKindNames = { "a", "b", "c", "d", "e", "s", "x", "y", "t", "td", "ts", "gl", "gr", "gld", "grd" };
        static readonly string[] WallSharedNames = { "sill", "cage", "form", "r1", "r2", "r3" };
        const int WallModelCount = 3 * (int)WallKind.Count + (int)WallShared.Count;
        /// <summary>The first model slot of the wall's modules, after the staged buildings.</summary>
        static int WallSlots => StagedKeys.Length * StageCount;
        static int WallModel(int li, WallKind kind) => li * (int)WallKind.Count + (int)kind;
        static int WallModel(WallShared shared) => 3 * (int)WallKind.Count + (int)shared;
        static string WallModelName(int model)
        {
            int kinds = (int)WallKind.Count;
            return model < 3 * kinds ? "Wall_" + (model / kinds + 1) + WallKindNames[model % kinds] : "Wall_" + WallSharedNames[model - 3 * kinds];
        }

        /// <summary>The authored wall is drawn: not switched off, and its models are in this build.</summary>
        static bool Walls2
        {
            get
            {
                if (PerfFlags.OffWalls2) return false;
                StagedTables();
                return HiMesh(WallSlots) != null;
            }
        }

        /// <summary>A bay's length, and where its pier stands from its middle.</summary>
        const float Bay = .23f, BayPier = Bay * .5f;
        // how far a gate house reaches from the end of the mouth into the wall, at the mouth's lower and higher bearing; the width of
        // its pier in the mouth; the coping's height; the height of its forms
        static readonly float[] GateTailLow = { .134f, .092f, .146f }, GateTailHigh = { .085f, .092f, .146f }, GatePierWidth = { .09f, .10f, .12f };
        static readonly float[] WallTop = { .114f, .170f, .247f }, GateTop = { .158f, .236f, .270f };
        const float FormTop = .17f;   // the height Wall_form and Wall_cage are modelled at

        /// <summary>A gate pier's width at a level (CityRenderer.Gates.cs).</summary>
        static float GatePierH(int li) => li == 0 ? .11f : li == 1 ? .16f : .25f;
        static float GatePierW(int li) => Walls2 ? GatePierWidth[li] : li == 0 ? .065f : li == 1 ? .085f : .125f;

        // the team's bands, in the recesses the modules leave: width along the wall, height, depth, foot, shift outward (gate: shift
        // along the wall away from the mouth)
        struct TeamBand { public float W, H, D, Y, Out; public TeamBand(float w, float h, float d, float y, float o) { W = w; H = h; D = d; Y = y; Out = o; } }
        static readonly TeamBand[] PierBand = { new TeamBand(.0402f, .012f, .0772f, .092f, 0f), new TeamBand(.0324f, .013f, .0472f, .155f, .001f), new TeamBand(.0304f, .015f, .0168f, .194f, .0384f) };
        static readonly TeamBand[] TowerBand = { new TeamBand(.0892f, .013f, .0892f, .114f, 0f), new TeamBand(.084f, .022f, .1244f, .164f, 0f), new TeamBand(.050f, .017f, .1432f, .105f, 0f) };
        static readonly TeamBand[] GateBand = { new TeamBand(.031f, .031f, .0950f, .0885f, -.005f), new TeamBand(.090f, .018f, .1144f, .154f, .0255f), new TeamBand(.050f, .013f, .1400f, .2775f, .0515f) };

        // ------------------------------------------------------------------ who stands next to a piece's end
        struct WallArc { public int Id, Tile, Level; public float Low, High, Radius; public bool Gate, Done; }
        enum WallEnd { Free, Work, Wall, Gate, Breach }
        readonly Dictionary<int, List<WallArc>> wallArcs = new Dictionary<int, List<WallArc>>();
        int wallArcsRevision = int.MinValue;
        /// <summary>The end states a piece was last composed with, by building id: when a neighbour changes them, it is composed again.</summary>
        readonly Dictionary<int, int> wallEndsDrawn = new Dictionary<int, int>();
        const float EndReach = .045f;   // a wall ends within half a step (.035 rad) of its gate's edge (cityWalls.js)

        /// <summary>Every city's wall pieces by site, rebuilt when a building changed.</summary>
        void IndexWalls()
        {
            if (wallArcsRevision == structures.Revision) return;
            wallArcsRevision = structures.Revision;
            foreach (var list in wallArcs.Values) list.Clear();
            foreach (var b in structures.Buildings.Values)
            {
                if (!b.IsWall || b.WallRadius <= 0f || b.WallHalf <= 0f) continue;
                if (!wallArcs.TryGetValue(b.WallSite, out var list)) wallArcs[b.WallSite] = list = new List<WallArc>(32);
                list.Add(new WallArc { Id = b.Id, Tile = b.Tile, Level = Mathf.Clamp(b.Level, 1, 3), Low = b.WallAngle - b.WallHalf, High = b.WallAngle + b.WallHalf, Radius = b.WallRadius, Gate = b.Type == "city_gate", Done = b.Done });
            }
        }

        /// <summary>Captures only: wall records were changed behind the store's back; index and draw them again.</summary>
        public void RefreshWalls() { wallArcsRevision = int.MinValue; gateScanAt = -1f; DirtyAll(); }

        /// <summary>What a piece's end meets; <paramref name="level"/> is the gate's.</summary>
        WallEnd EndOf(int site, int id, float edge, bool low, out int level)
        {
            level = 1;
            if (wallArcs.TryGetValue(site, out var list))
                foreach (var w in list)
                {
                    if (w.Id == id || math.abs(AngleOff(low ? w.High : w.Low, edge)) > EndReach) continue;
                    level = w.Level;
                    return w.Gate ? WallEnd.Gate : w.Done ? WallEnd.Wall : WallEnd.Work;
                }
            return BreachAt(site, edge, EndReach) ? WallEnd.Breach : WallEnd.Free;
        }

        static int EndsKey(WallEnd low, int lowLevel, WallEnd high, int highLevel)
            => (int)low + 8 * (low == WallEnd.Gate ? lowLevel : 0) + 64 * ((int)high + 8 * (high == WallEnd.Gate ? highLevel : 0));

        /// <summary>Once a second (CityRenderer.Gates.cs): pieces whose neighbour came, went or was finished since they were composed.
        /// The neighbour may lie in another chunk, whose change does not reach them.</summary>
        void RecheckWallEnds()
        {
            if (!Walls2 || wallEndsDrawn.Count == 0) return;
            IndexWalls();
            foreach (var site in wallArcs)
                foreach (var w in site.Value)
                {
                    if (w.Gate || !wallEndsDrawn.TryGetValue(w.Id, out int drawn)) continue;
                    var low = EndOf(site.Key, w.Id, w.Low, true, out int ll);
                    var high = EndOf(site.Key, w.Id, w.High, false, out int hl);
                    if (EndsKey(low, ll, high, hl) == drawn) continue;
                    wallEndsDrawn.Remove(w.Id);   // asked for once; composing notes the new state
                    dirty.Add(world.ChunkOf(w.Tile));
                }
        }

        // ------------------------------------------------------------------ placing
        /// <summary>Place a wall module at bearing <paramref name="a"/> of the ring, on the ground there; false over water.</summary>
        bool PutWall(int model, float2 origin, float a, float r, float3 size, float tint, float lift = Lift, float turn = 0f)
        {
            var at = origin + Polar(a) * r;
            if (OverWater(at)) return false;
            int slot = WallSlots + model;
            var mesh = HiMesh(slot);
            if (mesh == null) return false;
            EnsureModelBatches(current);
            var p = MapSpace.W(new float3(at.x, Ground(at.x, at.y) - .004f, at.y));
            var data = InstanceData.TRS(p, MapSpace.Yaw(a) + turn, size, new float4(new float3(tint), lift));
            slot += (int)Part.Count;
            current.Batches[slot].Add(data);
            instanceTap?.Add((slot, data));
            var mb = mesh.bounds;
            float reach = (new Vector2(mb.center.x, mb.center.z).magnitude + new Vector2(mb.extents.x, mb.extents.z).magnitude) * math.max(size.x, size.z);
            bmin = math.min(bmin, p - new float3(reach, .06f, reach)); bmax = math.max(bmax, p + new float3(reach, mb.max.y * size.y, reach));
            return true;
        }

        /// <summary>A piece of the city wall or a gate, finished or in work (WallPiece hands over). tint: fog memory times damage.</summary>
        void WallModules(in BuildingRecord b, float2 origin, float r, float mid, float half, int level, int band, bool gate, float3 civ, float memory, float tint, int seed)
        {
            int li = level - 1;
            // muted like the old socket walls' band: 40 % toward grey
            var team = math.lerp(civ, new float3(.5f, .5f, .47f), .4f) * memory;
            float laid = b.Done ? 1f : Mathf.Clamp01(b.Progress / 100f);
            if (gate) { GateModules(origin, r, mid, half, li, band, b.Done, laid, team, memory, tint); return; }
            IndexWalls();
            float a0 = mid - half, a1 = mid + half;
            var low = EndOf(b.WallSite, b.Id, a0, true, out int lowLevel);
            var high = EndOf(b.WallSite, b.Id, a1, false, out int highLevel);
            wallEndsDrawn[b.Id] = EndsKey(low, lowLevel, high, highLevel);
            // the gate's own edge, not the wall's: the wall ends on the ring's step nearest to it
            if (low == WallEnd.Gate) a0 = GateEdge(b.WallSite, b.Id, a0, true) + GateTailHigh[lowLevel - 1] / r;
            if (high == WallEnd.Gate) a1 = GateEdge(b.WallSite, b.Id, a1, false) - GateTailLow[highLevel - 1] / r;
            if ((a1 - a0) * r < .03f) return;
            int n = Mathf.Max(1, Mathf.RoundToInt((a1 - a0) * r / Bay));
            float da = (a1 - a0) / n, sx = da * r / Bay;
            float pierA = math.atan(BayPier * sx / r), pierR = math.sqrt(r * r + BayPier * sx * BayPier * sx);
            var pb = PierBand[li];
            for (int k = 0; k < n; k++)
            {
                float a = a0 + (k + .5f) * da;
                if (!b.Done)
                {
                    // the gang works along the wall: starter bars everywhere, then a bay's cage, its forms, the finished bay
                    float q = laid * (n + 2) - k;
                    if (q < 2f)
                    {
                        PutWall(WallModel(q < 1f ? WallShared.Cage : WallShared.Form), origin, a, r, new float3(sx, WallTop[li] / FormTop * (q <= 0f ? .4f : 1f), 1f), memory);
                        continue;
                    }
                }
                float roll = Hash(seed, k);
                WallKind kind;
                if (high == WallEnd.Breach && k == n - 1) kind = WallKind.EndHigh;
                else if (low == WallEnd.Breach && k == 0) kind = WallKind.EndLow;
                else if (band == 1 && roll < .40f) kind = WallKind.Chipped;
                else if (band == 2 && roll < .70f) kind = roll < .28f ? WallKind.Breached : WallKind.Chipped;
                else if (band >= 3 && roll < .90f) kind = roll < .26f ? WallKind.Fallen : roll < .66f ? WallKind.Breached : WallKind.Chipped;
                else
                {
                    float v = Hash(seed + 7, k);
                    // the leaves of an open gate slide along the first bays: no steps or ladder there
                    bool leaf = li > 0 && (low == WallEnd.Gate && k < 5 || high == WallEnd.Gate && k >= n - 5);
                    kind = v < .5f || leaf && v < .75f ? WallKind.A : v < .75f ? WallKind.B : WallKind.C;
                }
                if (!PutWall(WallModel(li, kind), origin, a, r, new float3(sx, 1f, 1f), tint)) continue;
                // the team's band on the bay's pier; none where the pier fell or stands inside a tower or gate house
                if (kind == WallKind.Fallen || kind == WallKind.EndHigh || k == n - 1 && high != WallEnd.Breach) continue;
                var at = origin + Polar(a) * r;
                float y = Ground(at.x, at.y) - .004f;
                var pier = origin + Polar(a + pierA) * (pierR + pb.Out);
                Put(Part.Box, new float3(pier.x, y + pb.Y, pier.y), a, new float3(pb.W, pb.H, pb.D), team, Lift);
                if (li == 2 && kind != WallKind.Breached && kind != WallKind.EndLow)
                {
                    // level 3 hides its pier behind the walk: a plate on the walk's edge instead
                    var edge = origin + Polar(a + (BayPier * sx - .026f) / r) * (r - .0724f);
                    Put(Part.Box, new float3(edge.x, y + .164f, edge.y), a, new float3(.036f, .012f, .006f), team, Lift);
                }
            }
            if (!b.Done) return;
            if (high != WallEnd.Gate && high != WallEnd.Breach) WallTower(origin, a1, r, li, band, team, tint);
            if (low == WallEnd.Free || low == WallEnd.Work) WallTower(origin, a0, r, li, band, team, tint);
        }

        /// <summary>The post or tower at a piece's end, torn or a stump with the piece's damage.</summary>
        void WallTower(float2 origin, float a, float r, int li, int band, float3 team, float tint)
        {
            var kind = band >= 3 ? WallKind.TowerStump : band == 2 ? WallKind.TowerTorn : WallKind.Tower;
            if (!PutWall(WallModel(li, kind), origin, a, r, new float3(1f), tint) || band >= 2) return;
            var at = origin + Polar(a) * r;
            var tb = TowerBand[li];
            Put(Part.Box, new float3(at.x, Ground(at.x, at.y) - .004f + tb.Y, at.y), a, new float3(tb.W, tb.H, tb.D), team, Lift);
        }

        /// <summary>The bearing at which the gate next to a wall's end begins.</summary>
        float GateEdge(int site, int id, float edge, bool low)
        {
            foreach (var w in wallArcs[site])
                if (w.Id != id && w.Gate && math.abs(AngleOff(low ? w.High : w.Low, edge)) <= EndReach) return edge + AngleOff(edge, low ? w.High : w.Low);
            return edge;
        }

        /// <summary>A gate: the threshold across the mouth and a gate house at each end of it. Friendly troops pass, hostiles are refused
        /// by the server's navigation. No lintel: a 1.4-wide opening spanned at wall height read as a bridge.</summary>
        void GateModules(float2 origin, float r, float mid, float half, int li, int band, bool done, float laid, float3 team, float memory, float tint)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(2f * half * r / .2f));
            for (int k = 0; k < n; k++)
                PutWall(WallModel(WallShared.Sill), origin, mid - half + (k + .5f) / n * 2f * half, r, new float3(2f * half * r / n / .2f, 1f, 1f), memory);
            var gb = GateBand[li];
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                if (!done)
                {
                    bool bars = laid < .4f;
                    PutWall(WallModel(bars ? WallShared.Cage : WallShared.Form), origin, a + e * .04f / r, r, new float3(.17f / Bay, GateTop[li] / FormTop * (bars ? .6f : 1f), 1.15f), memory);
                    continue;
                }
                var kind = e < 0 ? band >= 2 ? WallKind.GateLowTorn : WallKind.GateLow : band >= 2 ? WallKind.GateHighTorn : WallKind.GateHigh;
                if (!PutWall(WallModel(li, kind), origin, a, r, new float3(1f), tint) || band >= 2) continue;
                // the team's plates on the outer and the inner face
                var at = origin + Polar(a) * r;
                float y = Ground(at.x, at.y) - .004f + gb.Y;
                for (int s = -1; s <= 1; s += 2)
                {
                    // on the gate house's own flat face, so along its tangent and not along the arc
                    var plate = at + Tan(a) * (e * gb.Out) + Polar(a) * (s * (gb.D * .5f - .002f));
                    Put(Part.Box, new float3(plate.x, y, plate.y), a, new float3(gb.W, gb.H, .004f), team, Lift);
                }
            }
        }

        /// <summary>The rubble of a destroyed piece: heaps of broken slabs along its arc, low enough to read as passable ground (the server
        /// keeps the breach open).</summary>
        void BreachModules(float2 origin, float r, float mid, float half, int seed, float memory)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(2f * half * r / .24f));
            for (int k = 0; k < n; k++)
            {
                float a = mid - half + (k + .5f) / n * 2f * half, h = Hash(seed, k);
                PutWall(WallModel(WallShared.RubbleA) + (k + (int)(h * 3f)) % 3, origin, a, r + (h - .5f) * .03f, new float3(2f * half * r / n / .24f, .85f + .3f * Hash(seed, k + 40), 1f),
                    memory, .04f, Hash(seed, k + 80) < .5f ? math.PI : 0f);
            }
        }
    }
}
