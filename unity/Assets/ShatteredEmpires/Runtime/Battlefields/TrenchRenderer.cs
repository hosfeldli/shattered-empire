using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// Trench works as continuous meshes standing on the drawn terrain (2026-11-18, docs/gameplay-overhaul/TRENCHES.md).
    ///
    /// Each node of a trench network draws the half of every link it is joined to (TrenchNetwork.Linked), so the
    /// two halves of a link meet in one identical cross-section and a line is one unbroken work. A link is swept
    /// with a single cross-section: a floor of duckboards, a fire step and a timber-revetted wall up to the sandbagged
    /// parapet on the enemy side, a lower parados behind, and earth banks sloping down to a buried toe. Every vertex
    /// sits on the terrain mesh's actual surface (MeshSurface replicates ChunkMeshJob's triangulation), sampled
    /// densely and refined where the ground bends, so the works follow slopes and height steps without floating
    /// or sinking. Where several links leave a node, each link's banks and walls are pressed down to the floor
    /// inside the other links' slots (so corners and T/X junctions open into one pit), and the outer side of a
    /// corner, a free end and a lone pit are closed by sweeping the same profile round the node. A line that meets
    /// a road ends square at the verge behind a sandbag wall and a steel plate carries it over the road.
    ///
    /// Budget: one mesh (one draw) per 8×8-hex group holding trenches, plus three instanced detail
    /// batches (sandbag courses, timber and tape, wire). Geometry is cached per node, keyed by everything it reads
    /// (its record, its linked neighbours and the terrain within three hexes), so the 1 Hz trench progress only
    /// rebuilds the nodes being dug and the groups holding them. Changed nodes are queued and rebuilt within a per-frame
    /// budget (Pump), so a burst of shelling along a line is spread over several frames instead of one long one.
    /// </summary>
    public sealed unsafe class TrenchRenderer : IDisposable
    {
        // ---------------------------------------------------------------- cross-section (map units: 1 = 25 m)
        const float FloorHalf = .019f;      // duckboard floor, either side of the centre line
        const float StepOuter = .030f;      // fire step (front), a narrow ledge (rear)
        const float WallFoot = .034f;       // revetment foot
        const float WallTop = .041f;        // revetment top = inner edge of the crest
        const float CrestOuter = .075f;     // outer edge of the bank's crest
        const float ToeFront = TerrainView.TrenchWorksReach - .005f, ToeRear = .11f;
        const float ParapetHeight = .050f, ParadosHeight = .034f, StepHeight = .017f;
        const float FloorLift = .0016f;     // the floor floats this far above the terrain mesh
        const float ToeSink = .004f;        // the banks' outer edge tucks under the ground
        const float Flatten = .0015f;       // banks pressed into another link's slot end this far below its floor
        const float RoadClearance = .075f;  // how close outside a carriageway's edge the cut may come

        // trenches agent 2026-12-13: the cut reads as a dark slot between lighter spoil banks (the walls behind the
        // revetment are wet dark earth; the timber, sheet, bags and duckboards are Blender Fw_* instances on the atlas)
        static readonly float3 Board = new float3(.20f, .16f, .115f), StepEarth = new float3(.19f, .15f, .11f);
        // fb/defpass2: a darker slot under a paler, fresh-spoil crest, so the line reads at command zoom (-perf-off trench2: as before)
        static float3 Mud => PerfFlags.OffTrench2 ? new float3(.16f, .125f, .09f) : new float3(.115f, .09f, .065f);
        static readonly float3 RevetFoot = new float3(.11f, .085f, .065f), RevetTop = new float3(.17f, .135f, .10f);
        static readonly float3 Toe = new float3(.26f, .235f, .165f);
        static float3 Crest => PerfFlags.OffTrench2 ? new float3(.34f, .275f, .195f) : new float3(.42f, .345f, .245f);
        static float3 CrestOut => PerfFlags.OffTrench2 ? new float3(.31f, .25f, .175f) : new float3(.37f, .30f, .21f);
        static readonly float3 Concrete = new float3(.46f, .45f, .42f);
        static readonly float3 Steel = new float3(.29f, .30f, .29f);

        enum Detail { Bags, Boxes, Wire, Planks, Sheet, Duck, Dugout, MgNest, Foxhole, Spoil, Debris, Count }
        // the Blender kit (tools/blender/build_fieldworks.py, modelled at ten times map scale: drawn at .1), LOD distances
        // and how far each kind is drawn at all (0: always); Boxes stays the code cube (posts, tape, plates, sign posts)
        static readonly string[] DetailModel = { "Fw_bags", null, "Fw_wire", "Fw_planks", "Fw_sheet", "Fw_duck", "Fw_dugout", "Fw_mgnest", "Fw_foxhole", "Fw_spoil", "Fw_debris" };
        static readonly float[] DetailMaxDistance = { 0f, 60f, 70f, 45f, 45f, 32f, 0f, 0f, 90f, 0f, 70f };
        static readonly float[] DetailLodDistances = { 12f, 26f };
        const float Kit = .1f;              // the kit's scale
        enum End { Open, Round, Square }

        struct Arm
        {
            public float2 Dir;          // unit, from the node
            public float Length;        // to the link's midpoint (or the free end)
            public float DugStart;      // the dug stretch runs DugStart..Dug from the node (DugStart > 0: dug from the far side)
            public float Dug;           // end of the dug stretch (0 while planned)
            public float2 EdgeFacing;   // enemy side at the far end (shared by both halves of a link)
            public End Far;
            public bool Planned;
            // a link to a neighbouring node: its whole length, whether this node is its lower-numbered end, and the
            // canonical normal of its traverse zig-zag (TrenchNetwork.Zig); LinkLen 0 = a straight arm
            public float LinkLen;
            public bool Lower;
            public float2 Nc;
            public float4 Slumps;       // shell damage: where the works have caved in (distance from the node; < 0 none)
            public float NestS, DugoutS; // an MG nest on the front crest / a dugout in the rear wall at this distance (< 0 none)
        }

        sealed class NodeGeo
        {
            public ulong Key;
            public int Stamp, Chunk = -1;
            /// <summary>R37: built at least once (a node that never was draws nothing yet, so it goes first).</summary>
            public bool Built;
            public readonly List<float3> Pos = new List<float3>();
            public readonly List<float3> Nrm = new List<float3>();
            public readonly List<Color32> Col = new List<Color32>();
            public readonly List<byte> Kind = new List<byte>();
            public readonly List<int> Idx = new List<int>();
            public readonly List<InstanceData>[] Items = NewItems();
            static List<InstanceData>[] NewItems() { var a = new List<InstanceData>[(int)Detail.Count]; for (int i = 0; i < a.Length; i++) a[i] = new List<InstanceData>(); return a; }
            public void Clear() { Pos.Clear(); Nrm.Clear(); Col.Clear(); Kind.Clear(); Idx.Clear(); foreach (var l in Items) l.Clear(); }

            // the finished node packed for joining (a memcpy per node instead of per-element list reads)
            public Vtx[] Verts = Array.Empty<Vtx>();   // P in map space (the group origin is subtracted when joined)
            public int[] Indices = Array.Empty<int>();
            public readonly InstanceData[][] Details = NewDetails();
            static InstanceData[][] NewDetails() { var a = new InstanceData[(int)Detail.Count][]; for (int i = 0; i < a.Length; i++) a[i] = Array.Empty<InstanceData>(); return a; }

            public void Bake()
            {
                int n = Pos.Count;
                if (Verts.Length != n) Verts = new Vtx[n];
                for (int i = 0; i < n; i++) Verts[i] = new Vtx { P = Pos[i], N = Nrm[i], C = Col[i], Uv0 = float2.zero, Uv1 = new float2(Kind[i], 0) };
                if (Indices.Length != Idx.Count) Indices = new int[Idx.Count];
                Idx.CopyTo(Indices);
                for (int d = 0; d < Details.Length; d++)
                {
                    if (Details[d].Length != Items[d].Count) Details[d] = Items[d].Count == 0 ? Array.Empty<InstanceData>() : new InstanceData[Items[d].Count];
                    Items[d].CopyTo(Details[d]);
                }
            }
        }

        /// <summary>
        /// Nodes are joined into one mesh per 8×8-hex group (a quarter of a terrain chunk): the join, re-done when a
        /// node in the group changes, stays small enough for one frame.
        /// </summary>
        const int GroupSize = 8;
        int GroupOf(int tile)
        {
            var g = world.Grid;
            int q = tile % g.W, r = tile / g.W;
            return (r / GroupSize) * ((g.W + GroupSize - 1) / GroupSize) + q / GroupSize;
        }

        sealed class ChunkDraw { public Mesh Mesh; public InstanceBatch Batch; }   // one per 8×8 group (see GroupOf)

        /// <summary>One cross-section: 17 rows (floor 0-2, left side 3-9, right side 10-16).</summary>
        sealed class Sec
        {
            public readonly float3[] P = new float3[17];
            public readonly float[] Ground = new float[17];
            public readonly Color32[] C = new Color32[17];
            public readonly byte[] K = new byte[17];
            public float3 InL, InR;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Vtx { public float3 P, N; public Color32 C; public float2 Uv0, Uv1; }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2),
        };

        // bands of rows swept along an arm (one vertex set each: hard creases between bands)
        static readonly int[] FloorRows = { 0, 1, 2 }, FanFloorRows = { 1, 0 };
        static readonly int[] LStep = { 3, 4 }, LWall = { 5, 6 }, LBank = { 7, 8, 9 };
        static readonly int[] RStep = { 10, 11 }, RWall = { 12, 13 }, RBank = { 14, 15, 16 };
        // the closed outline of a square end, from the left toe to the right toe
        static readonly int[] Outline = { 9, 8, 6, 5, 4, 3, 1, 10, 11, 12, 13, 15, 16 };

        readonly WorldModel world;
        readonly Func<int, string> defenceAt;
        readonly Func<int, int> buildingOwnerAt;
        readonly InstanceBatch[] details = new InstanceBatch[(int)Detail.Count];
        readonly Dictionary<int, TrenchRecord> byTile = new Dictionary<int, TrenchRecord>();
        readonly Dictionary<int, NodeGeo> nodes = new Dictionary<int, NodeGeo>();
        readonly Dictionary<int, ChunkDraw> chunks = new Dictionary<int, ChunkDraw>();
        readonly HashSet<int> dirtyChunks = new HashSet<int>();
        readonly List<int> stale = new List<int>();
        readonly Dictionary<int, ulong> pending = new Dictionary<int, ulong>();   // node tile -> the key it is being rebuilt to
        readonly List<int> pumped = new List<int>();
        bool detailsDirty;
        readonly Dictionary<long, float> vertexHeight = new Dictionary<long, float>();
        int stamp, epoch = -1;

        // node build scratch
        NodeGeo cur;
        float2 curP;
        int curSeed;
        bool curReinforced;
        float curDamage;    // 0 intact .. 1 nearly levelled (1 - hp / 100)
        readonly List<Arm> arms = new List<Arm>();
        readonly List<Sec> secPool = new List<Sec>();
        readonly List<float> ts = new List<float>();
        readonly List<float> angles = new List<float>();

        /// <summary>Diagnostics: nodes rebuilt / replayed from cache, and the vertices of the trench meshes.</summary>
        public int NodesBuilt, NodesReplayed, Vertices;
        /// <summary>Diagnostics: the last <see cref="Pump"/>: ms building nodes / joining chunk meshes / collecting details.</summary>
        public readonly double[] LastPumpMs = new double[3];

        public TrenchRenderer(WorldModel w, Func<int, string> defenceAt, Func<int, int> buildingOwnerAt)
        {
            world = w;
            this.defenceAt = defenceAt;
            this.buildingOwnerAt = buildingOwnerAt;
            for (int i = 0; i < details.Length; i++)
            {
                string name = DetailModel[i];
                var mesh = name != null ? ModelLibrary.Get(name) : null;
                var batch = details[i] = new InstanceBatch(mesh ?? MeshKit.Box, RenderResources.Instanced, 256)
                {
                    Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), GpuCull = true,   // client-perf: compute-culled (map-wide bounds)
                    MaxDistance = DetailMaxDistance[i],
                };
                if (mesh != null)
                {
                    var l1 = ModelLibrary.GetLod(name, 1); var l2 = ModelLibrary.GetLod(name, 2);
                    if (l1 != null && l2 != null) { batch.Lods = new[] { l1, l2 }; batch.LodDistances = DetailLodDistances; }
                }
                // small pieces cast no shadow past battle zoom (the banks' shadow carries the line)
                if (i == (int)Detail.Duck || i == (int)Detail.Planks || i == (int)Detail.Sheet || i == (int)Detail.Wire) batch.NoShadowDistance = 20f;
            }
        }

        static float Hash(int a, int b)
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777216f;
        }

        static Color32 C32(float3 c) { c = math.saturate(c); return new Color32((byte)(c.x * 255f), (byte)(c.y * 255f), (byte)(c.z * 255f), 255); }
        static float3 U(float2 mapDir) => new float3(mapDir.x, 0, -mapDir.y);
        float RoadGap(float2 p) => RoadCurve.RoadDistance(world, p, out _, out _);

        // ================================================================ the terrain mesh's own surface
        /// <summary>
        /// The height of the drawn terrain at (x, z): ChunkMeshJob's triangulation replicated exactly (a damaged or
        /// shore hex is split 3×3, or 4×4 by craters, into triangles whose corners carry GroundHeight plus the
        /// crater relief; other hexes are the plain sector triangles). Linear between those vertices, so works
        /// placed on it neither float over nor sink into the ground the player sees.
        /// </summary>
        float MeshSurface(float x, float z)
        {
            var v = world.View;
            int tile = HexMath.TileAt(x, z, v.W, v.H, v.Wrap != 0);
            if (tile < 0 || v.Known[tile] == 0) return v.GroundHeight(x, z);
            float cx = HexMath.CenterX(tile, v.W), cz = HexMath.CenterZ(tile, v.W);
            float dx = HexMath.DxWrap(cx, x, v.Period, v.Wrap != 0), dz = z - cz;
            TerrainView.LocateSector(dx, dz, out int k, out float u, out float w);
            if (!(v.HasDamage(tile) || v.HasShore(tile)))
            {
                float* h7 = stackalloc float[7];
                v.SectorHeights(tile, k, h7, true);
                return TerrainView.SectorPoint(h7, u, w);
            }
            int div = CraterHex(tile) ? 4 : 3;
            int tri;
            if (u + w <= .5f) tri = u >= w ? 0 : 1;
            else if (u >= w) tri = u >= .5f ? 2 : 3;
            else tri = w >= .5f ? 4 : 5;
            int ia = TerrainView.SectorTris[tri * 3], ib = TerrainView.SectorTris[tri * 3 + 1], ic = TerrainView.SectorTris[tri * 3 + 2];
            var pa = new float2(TerrainView.SectorU[ia], TerrainView.SectorV[ia]);
            var e1 = new float2(TerrainView.SectorU[ib], TerrainView.SectorV[ib]) - pa;
            var e2 = new float2(TerrainView.SectorU[ic], TerrainView.SectorV[ic]) - pa;
            var q = new float2(u, w) - pa;
            float det = e1.x * e2.y - e1.y * e2.x;
            if (math.abs(det) < 1e-9f) return v.GroundHeight(x, z);
            float s = (q.x * e2.y - q.y * e2.x) / det * div, r = (e1.x * q.y - e1.y * q.x) / det * div;
            int row = math.clamp((int)math.floor(s), 0, div - 1);
            int col = math.clamp((int)math.floor(r), 0, div - 1 - row);
            float fs = s - row, fr = r - col;
            long baseKey = (((long)tile * 6 + k) * 6 + tri) * 64;
            if (fs + fr <= 1f || row + col >= div - 1)
                return Vertex(tile, k, cx, cz, pa, e1, e2, div, row, col, baseKey) * (1 - fs - fr)
                    + Vertex(tile, k, cx, cz, pa, e1, e2, div, row + 1, col, baseKey) * fs
                    + Vertex(tile, k, cx, cz, pa, e1, e2, div, row, col + 1, baseKey) * fr;
            return Vertex(tile, k, cx, cz, pa, e1, e2, div, row + 1, col + 1, baseKey) * (fs + fr - 1)
                + Vertex(tile, k, cx, cz, pa, e1, e2, div, row, col + 1, baseKey) * (1 - fs)
                + Vertex(tile, k, cx, cz, pa, e1, e2, div, row + 1, col, baseKey) * (1 - fr);
        }

        /// <summary>One vertex of the refined terrain mesh (ChunkMeshJob.DamageVertex's height), cached for this rebuild.</summary>
        float Vertex(int tile, int k, float cx, float cz, float2 pa, float2 e1, float2 e2, int div, int row, int col, long baseKey)
        {
            long key = baseKey + row * 8 + col;
            if (vertexHeight.TryGetValue(key, out float y)) return y;
            var v = world.View;
            float2 uv = pa + e1 * ((float)row / div) + e2 * ((float)col / div);
            int k2 = (k + 1) % 6;
            float x = cx + uv.x * HexMath.CornerX[k] + uv.y * HexMath.CornerX[k2];
            float z = cz + uv.x * HexMath.CornerZ[k] + uv.y * HexMath.CornerZ[k2];
            y = v.GroundHeight(x, z) + SE.Runtime.Landscape.ChunkMeshJob.CraterRelief(v, tile, x, z, out _, out _);
            vertexHeight[key] = y;
            return y;
        }

        bool CraterHex(int tile)
        {
            var counts = world.ImpactCounts;
            if (counts.Length <= tile) return false;
            if (counts[tile] != 0) return true;
            for (int d = 0; d < 6; d++) { int n = world.Grid.Nb[tile * 6 + d]; if (n >= 0 && counts[n] != 0) return true; }
            return false;
        }

        // ================================================================ update
        static ulong Mix(ulong h, uint v) { unchecked { h ^= v; h *= 1099511628211UL; return h; } }
        static ulong MixF(ulong h, float v) => Mix(h, (uint)BitConverter.SingleToInt32Bits(v));

        static ulong MixRecord(ulong h, in TrenchRecord r)
        {
            // 2026-12-19 perf: digging progress keys in steps of 10 (and finished), so a line being dug by many squads (R51:
            // infantry dig in by themselves) rebuilds a node and its neighbours ~10 times, not on every percent
            int dug = r.Progress >= 100 ? 100 : r.Progress / 10 * 10;
            h = Mix(h, (uint)r.Tile); h = Mix(h, (uint)r.Owner); h = Mix(h, (uint)dug); h = Mix(h, (uint)r.State);
            h = Mix(h, (uint)r.Route); h = Mix(h, (uint)r.RoadMask); h = Mix(h, (uint)r.Dir);
            h = Mix(h, (uint)((r.Reinforced ? 1 : 0) | (r.HasPosition ? 2 : 0)));
            // R17 (2026-12-18): trenches cannot be destroyed, so shell damage (r.Hp) no longer changes the works
            h = MixF(h, r.X); h = MixF(h, r.Z); return MixF(h, r.Facing);
        }

        /// <summary>Everything a node's geometry reads: its record, its neighbours' records, and the ground within three hexes.</summary>
        ulong NodeKey(int tile, in TrenchRecord t, int roads)
        {
            var g = world.Grid;
            ulong h = 1469598103934665603UL;
            h = Mix(h, (uint)world.Epoch);
            h = MixRecord(h, t);
            for (int d = 0; d < 6; d++)
            {
                int nb = g.Nb[tile * 6 + d];
                h = Mix(h, (uint)nb);
                if (nb < 0) continue;
                h = Mix(h, world.Known[nb]);
                if (byTile.TryGetValue(nb, out var o)) h = MixRecord(h, o);
                if (t.HasPosition) continue;
                string def = defenceAt(nb);
                h = Mix(h, (uint)(def?.GetHashCode() ?? 0)); h = Mix(h, (uint)buildingOwnerAt(nb));
            }
            // fb/lateperf: the ground within three hexes is cached per node and re-hashed only where WorldModel stamped a
            // change (the late-game cost was this 7x7 box re-hashed for every node on every crater: 10-20 ms a frame)
            if (!groundKeys.TryGetValue(tile, out var ground)) groundKeys[tile] = ground = GroundKey(tile);
            h = Mix(h, (uint)ground.hash); h = Mix(h, (uint)(ground.hash >> 32));
            // roads near the node: its crossings and stubs follow the streets actually drawn
            if (ground.road) h = Mix(h, (uint)roads);
            return h;
        }

        /// <summary>fb/lateperf: per node, the hash of the ground within three hexes (and whether a road crosses it).</summary>
        readonly Dictionary<int, (ulong hash, bool road)> groundKeys = new Dictionary<int, (ulong hash, bool road)>();
        readonly List<int> geoChanged = new List<int>();
        int geoSeen = int.MinValue, roadsSeen = int.MinValue;

        (ulong hash, bool road) GroundKey(int tile)
        {
            var g = world.Grid;
            ulong h = 1469598103934665603UL;
            bool road = false;
            int row = tile / g.W, column = tile % g.W;
            for (int r = row - 3; r <= row + 3; r++)
            {
                if (r < 0 || r >= g.H) continue;
                for (int q0 = column - 3; q0 <= column + 3; q0++)
                {
                    int q = g.Wrap ? HexMath.PosMod(q0, g.W) : q0;
                    if (q < 0 || q >= g.W) continue;
                    int c = r * g.W + q;
                    h = Mix(h, world.Known[c]);
                    h = MixF(h, world.Height[c]); h = MixF(h, world.Water[c]);
                    h = Mix(h, world.GeoFlags[c]); h = Mix(h, world.Biome[c]);
                    int n = world.ImpactCounts[c];
                    h = Mix(h, (uint)n);
                    for (int k = 0; k < n * 4; k++) h = MixF(h, world.Impacts[c * 24 + k]);
                    if (c * 4 + 3 < world.TrenchGeometry.Length) for (int k = 0; k < 4; k++) h = MixF(h, world.TrenchGeometry[c * 4 + k]);
                    if (c < world.Road.Length && world.Road[c] != 0) road = true;
                }
            }
            return (h, road);
        }

        /// <summary>fb/lateperf: drop the cached ground hash of every node within three hexes of a hex whose geometry changed
        /// since the last <see cref="Build"/> (the same box <see cref="GroundKey"/> reads, so the test is symmetric).
        /// Roads are not cached: their flag is re-read with the box, and a road change bumps the layout revision.</summary>
        void InvalidateGround()
        {
            var g = world.Grid;
            int rev = world.GeometryRevision;
            if (geoSeen == rev) return;
            int since = geoSeen;
            geoSeen = rev;
            if (groundKeys.Count == 0) return;
            if (since == int.MinValue || world.GeometryStamp.Length != g.N) { groundKeys.Clear(); return; }
            world.GeometryChangedSince(since, geoChanged);
            if (geoChanged.Count > g.N / 8) { groundKeys.Clear(); return; }
            foreach (int c in geoChanged)
            {
                int row = c / g.W, column = c % g.W;
                for (int r = row - 3; r <= row + 3; r++)
                {
                    if (r < 0 || r >= g.H) continue;
                    for (int q0 = column - 3; q0 <= column + 3; q0++)
                    {
                        int q = g.Wrap ? HexMath.PosMod(q0, g.W) : q0;
                        if (q < 0 || q >= g.W) continue;
                        groundKeys.Remove(r * g.W + q);
                    }
                }
            }
        }

        /// <summary>
        /// Re-key every node against its inputs (see <see cref="NodeKey"/>): nodes whose key changed are queued for
        /// <see cref="Pump"/> (which rebuilds them a few at a time, so a crater landing beside a long line never
        /// rebuilds the whole line in one frame), nodes that left are dropped at once. Cheap when nothing changed.
        /// </summary>
        public void Build(TrenchRecord[] trenches)
        {
            if (!world.Ready) return;
            long d0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var g = world.Grid;
            if (epoch != world.Epoch)
            {
                epoch = world.Epoch;
                nodes.Clear();
                pending.Clear();
                groupNodes.Clear(); dirtyChunks.Clear();
                foreach (var c in chunks.Values) DestroyChunk(c);
                chunks.Clear();
                groundKeys.Clear(); geoSeen = int.MinValue;
            }
            byTile.Clear();
            foreach (var t in trenches) if (t.Tile >= 0 && t.Tile < g.N) byTile[t.Tile] = t;
            int roads = world.LayoutRevision * 7919 + RoadCurve.LaneRevision;
            if (roads != roadsSeen) { roadsSeen = roads; groundKeys.Clear(); }   // the cached road flags follow the layout
            InvalidateGround();
            stamp++;
            foreach (var kv in byTile)
            {
                int tile = kv.Key;
                if (world.Known[tile] == 0) continue;
                var t = kv.Value;
                ulong key = NodeKey(tile, t, roads);
                if (!nodes.TryGetValue(tile, out var geo)) nodes[tile] = geo = new NodeGeo { Key = ~key };
                geo.Stamp = stamp;
                if (geo.Key != key) pending[tile] = key;
                else { pending.Remove(tile); NodesReplayed++; }
            }
            stale.Clear();
            foreach (var kv in nodes) if (kv.Value.Stamp != stamp) stale.Add(kv.Key);
            foreach (int tile in stale) { int group = nodes[tile].Chunk; dirtyChunks.Add(group); Leave(group, tile); nodes.Remove(tile); pending.Remove(tile); groundKeys.Remove(tile); }
            if (stale.Count > 0) detailsDirty = true;
            NoteDiag(0, d0);
        }

        /// <summary>fb/lateperf diagnostics (soak JSON "worksMs"): sum and max ms of Build, one node build, one group join, the
        /// detail collection. Reset by the soak harness each window.</summary>
        public static readonly double[] Diag = new double[8];
        static void NoteDiag(int k, long t0)
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Diag[k] += ms; if (ms > Diag[k + 1]) Diag[k + 1] = ms;
        }

        double overrunMs;
        /// <summary>fb/lateperf: the most pump time carried over to later frames (ms), so the works never stall for long.</summary>
        public double MaxOverrunMs = 24;

        /// <summary>Node rebuilds still queued by <see cref="Build"/>.</summary>
        public int Pending => pending.Count;
        /// <summary>R37: trench groups waiting to be joined into their mesh (diagnostics for the pop-in sweep).</summary>
        public int GroupsPending => dirtyChunks.Count;

        // R37/R41 (pop-in): the node and group queues in view order, and the group membership
        readonly Dictionary<int, List<int>> groupNodes = new Dictionary<int, List<int>>();
        readonly Stack<List<int>> memberPool = new Stack<List<int>>();
        readonly List<int> order = new List<int>();
        double[] rankKeys = new double[0];
        int[] rankIds = new int[0];
        float detailsAt = -100f;
        /// <summary>Share of the pump budget the node rebuilds may take before the groups are joined (at least one of each a frame).</summary>
        public float NodeShare = .6f;
        /// <summary>Seconds between detail re-collections while nodes or groups are still queued (immediately once both are empty).</summary>
        public float DetailInterval = .25f;
        /// <summary>Budget multiplier while a node that was never built lies in view (a line the camera just reached, or a
        /// spectator joining a running match): the gap closes in a few frames instead of a node per frame.</summary>
        public float CatchUp = 2.5f;

        void Join(int group, int tile)
        {
            if (group < 0) return;
            if (!groupNodes.TryGetValue(group, out var list)) groupNodes[group] = list = memberPool.Count > 0 ? memberPool.Pop() : new List<int>(16);
            list.Add(tile);
        }

        void Leave(int group, int tile)
        {
            if (group < 0 || !groupNodes.TryGetValue(group, out var list)) return;
            list.Remove(tile);
            if (list.Count == 0) { groupNodes.Remove(group); memberPool.Push(list); }
        }

        /// <summary>
        /// Sort the queued node tiles (or groups) already in <see cref="order"/> into build order: inside the view grown by the prefetch margin first, nearest
        /// the led focus first (Rendering.ViewPriority); and within that, work that draws something where nothing is drawn yet
        /// (a node never built, a group without a mesh) before work that refreshes what is already drawn.
        /// </summary>
        void Order(bool groups)
        {
            int n = order.Count;
            if (!ViewPriority.Valid || n < 2) return;
            if (rankKeys.Length < n) { rankKeys = new double[n * 2]; rankIds = new int[n * 2]; }
            var g = world.Grid;
            int groupsW = (g.W + GroupSize - 1) / GroupSize;
            for (int k = 0; k < n; k++)
            {
                int id = order[k];
                float x, z, half;
                bool fresh;
                if (groups)
                {
                    x = ((id % groupsW) * GroupSize + GroupSize * .5f) * HexMath.Sqrt3; z = ((id / groupsW) * GroupSize + GroupSize * .5f) * 1.5f;
                    half = GroupSize * HexMath.Sqrt3 * .5f;
                    fresh = !chunks.ContainsKey(id);
                }
                else
                {
                    x = g.CenterX(id); z = g.CenterZ(id); half = .9f;
                    fresh = !nodes.TryGetValue(id, out var geo) || !geo.Built;
                }
                rankKeys[k] = (fresh ? 0 : .5 * ViewPriority.Outside) + ViewPriority.Rank(x, z, half);
                rankIds[k] = id;
            }
            Array.Sort(rankKeys, rankIds, 0, n);
            for (int k = 0; k < n; k++) order[k] = rankIds[k];
        }

        /// <summary>
        /// Rebuild queued nodes, nearest the view first, until <see cref="NodeShare"/> of <paramref name="budgetMs"/> is
        /// spent (always at least one), then re-join the groups they changed in the same order until the budget is spent
        /// (always at least one a frame, R37: groups used to be joined only once no node was waiting, so under steady
        /// shelling and digging a line could stay a bare terrain scar for a long time), and re-collect the details every
        /// <see cref="DetailInterval"/> s while work is queued, at once when none is. Returns true when any drawn geometry changed.
        /// </summary>
        public bool Pump(double budgetMs)
        {
            if (pending.Count == 0 && dirtyChunks.Count == 0 && !detailsDirty) return false;
            // fb/lateperf (2026-12-27): one node and one group are always done, and one can take several ms; the time spent over
            // the frame's budget is repaid from the next frames' budgets, so a standing backlog under steady shelling costs about
            // the budget per frame on average instead of the slowest piece every frame
            if (overrunMs > 0) { overrunMs -= budgetMs; if (overrunMs > 0) return false; }
            overrunMs = 0;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long limit = start + (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            long nodeLimit = start + (long)(budgetMs * NodeShare * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            if (pending.Count > 0)
            {
                vertexHeight.Clear();   // heights memoised for this slice only (the terrain may change between frames)
                pumped.Clear();
                order.Clear();
                foreach (var kv in pending) order.Add(kv.Key);
                Order(false);
                // 2026-12-19 perf (the queue grew 74 -> 387 over a verification run, draining one node a frame): the budget
                // grows with the backlog, more for work in view (up to 3x; CatchUp while a never-built node is on screen), so a
                // burst of re-keyed nodes clears in seconds; work outside the view only gets the backlog's own growth (to 2x)
                double scale = 1.0 + Math.Min(1.0, order.Count / 160.0);
                if (order.Count > 1 && ViewPriority.Valid)
                {
                    int inView = 0;
                    while (inView < order.Count && rankKeys[inView] < ViewPriority.Outside) inView++;
                    if (rankKeys[0] < .5 * ViewPriority.Outside) scale = Math.Max(scale, CatchUp);
                    else if (inView > 0) scale = Math.Max(scale, 1.0 + Math.Min(2.0, inView / 24.0));
                }
                if (scale > 1.0)
                {
                    nodeLimit = start + (long)(budgetMs * scale * NodeShare * System.Diagnostics.Stopwatch.Frequency / 1000.0);
                    limit = start + (long)(budgetMs * scale * System.Diagnostics.Stopwatch.Frequency / 1000.0);
                }
                foreach (int tile in order)
                {
                    if (pumped.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() > nodeLimit) break;
                    pumped.Add(tile);
                    if (!nodes.TryGetValue(tile, out var geo) || !byTile.TryGetValue(tile, out var t)) continue;
                    geo.Key = pending[tile];
                    long n0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    BuildNode(geo, tile, t);
                    geo.Bake();
                    NoteDiag(2, n0);
                    geo.Built = true;
                    int group = GroupOf(tile);
                    dirtyChunks.Add(group);
                    if (geo.Chunk != group)
                    {
                        if (geo.Chunk >= 0) dirtyChunks.Add(geo.Chunk);
                        Leave(geo.Chunk, tile); Join(group, tile);
                    }
                    geo.Chunk = group;
                    NodesBuilt++;
                }
                foreach (int tile in pumped) pending.Remove(tile);
                detailsDirty = true;
            }
            long b1 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (dirtyChunks.Count > 0)
            {
                pumped.Clear();
                order.Clear();
                foreach (int group in dirtyChunks) order.Add(group);
                Order(true);
                foreach (int group in order)
                {
                    if (pumped.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() > limit) break;
                    pumped.Add(group);
                    long a0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    Assemble(group);
                    NoteDiag(4, a0);
                }
                foreach (int group in pumped) dirtyChunks.Remove(group);
            }
            long b2 = System.Diagnostics.Stopwatch.GetTimestamp();
            float now = Time.realtimeSinceStartup;
            if (detailsDirty && ((pending.Count == 0 && dirtyChunks.Count == 0) || now - detailsAt >= DetailInterval))
            {
                detailsDirty = false;
                detailsAt = now;
                for (int i = 0; i < details.Length; i++)
                {
                    int total = 0;
                    foreach (var geo in nodes.Values) total += geo.Details[i].Length;
                    var b = details[i];
                    b.Clear();
                    if (total > 0)
                    {
                        b.Grow(total);
                        var dst = (InstanceData*)NativeArrayUnsafeUtility.GetUnsafePtr(b.Data);
                        int at = 0;
                        foreach (var geo in nodes.Values)
                        {
                            var src = geo.Details[i];
                            if (src.Length == 0) continue;
                            fixed (InstanceData* s = src) UnsafeUtility.MemCpy(dst + at, s, (long)src.Length * sizeof(InstanceData));
                            at += src.Length;
                        }
                        b.Count = total;
                    }
                    b.MarkDirty();
                }
            }
            Vertices = 0;
            foreach (var c in chunks.Values) Vertices += c.Mesh != null ? c.Mesh.vertexCount : 0;
            double tick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long b3 = System.Diagnostics.Stopwatch.GetTimestamp();
            LastPumpMs[0] = (b1 - start) * tick; LastPumpMs[1] = (b2 - b1) * tick; LastPumpMs[2] = (b3 - b2) * tick;
            Diag[6] += LastPumpMs[2]; if (LastPumpMs[2] > Diag[7]) Diag[7] = LastPumpMs[2];
            double over = (b3 - start - (limit - start)) * tick;
            if (over > 0 && !PerfFlags.LegacyTrenchPump) overrunMs = Math.Min(MaxOverrunMs, over);
            return true;
        }

        void DestroyChunk(ChunkDraw c)
        {
            c.Batch?.Dispose();
            if (c.Mesh != null) UnityEngine.Object.Destroy(c.Mesh);
            c.Batch = null; c.Mesh = null;
        }

        readonly List<NodeGeo> members = new List<NodeGeo>();

        /// <summary>Joins the baked geometry of every node in an 8×8 group into that group's one trench mesh.</summary>
        void Assemble(int chunk)
        {
            if (chunk < 0) return;
            int vertexCount = 0, indexCount = 0;
            float3 origin = float3.zero; bool first = true;
            // R37: the group's own nodes (it scanned every node on the map for each group it joined)
            members.Clear();
            if (groupNodes.TryGetValue(chunk, out var tiles))
                foreach (int tile in tiles)
                    if (nodes.TryGetValue(tile, out var member) && member.Chunk == chunk && member.Verts.Length > 0) members.Add(member);
            foreach (var geo in members)
            {
                if (first) { origin = math.floor(geo.Verts[0].P); first = false; }
                vertexCount += geo.Verts.Length; indexCount += geo.Indices.Length;
            }
            if (!chunks.TryGetValue(chunk, out var draw)) chunks[chunk] = draw = new ChunkDraw();
            DestroyChunk(draw);
            if (vertexCount == 0 || indexCount == 0) { chunks.Remove(chunk); return; }
            var vertices = new NativeArray<Vtx>(vertexCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var indices = new NativeArray<int>(indexCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var vp = (Vtx*)NativeArrayUnsafeUtility.GetUnsafePtr(vertices);
            var ip = (int*)NativeArrayUnsafeUtility.GetUnsafePtr(indices);
            float3 min = new float3(1e9f), max = new float3(-1e9f);
            int vi = 0, ii = 0;
            foreach (var geo in members)
            {
                int baseVertex = vi;
                fixed (Vtx* src = geo.Verts)
                {
                    UnsafeUtility.MemCpy(vp + vi, src, (long)geo.Verts.Length * sizeof(Vtx));
                    for (int i = 0; i < geo.Verts.Length; i++)
                    {
                        var p = vp[vi].P - origin;
                        vp[vi].P = p;
                        min = math.min(min, p); max = math.max(max, p);
                        vi++;
                    }
                }
                var idx = geo.Indices;
                for (int i = 0; i < idx.Length; i++) ip[ii++] = baseVertex + idx[i];
            }
            var mesh = new Mesh { name = "SE trench works " + chunk };
            mesh.SetVertexBufferParams(vertexCount, Layout);
            mesh.SetVertexBufferData(vertices, 0, 0, vertexCount, 0, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indexCount, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            var local = new Bounds((Vector3)((min + max) * .5f), (Vector3)(max - min));
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount) { bounds = local, vertexCount = vertexCount }, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            mesh.bounds = local;
            mesh.UploadMeshData(true);
            vertices.Dispose(); indices.Dispose();
            draw.Mesh = mesh;
            draw.Batch = new InstanceBatch(mesh, RenderResources.Instanced, 1)
            {
                Bounds = new Bounds((Vector3)(origin + (min + max) * .5f), (Vector3)(max - min) + Vector3.one * .02f),
                Shadows = ShadowCastingMode.On, ReceiveShadows = true,
            };
            draw.Batch.Add(InstanceData.TRS(origin, 0f, new float3(1), new float4(1, 1, 1, 0)));
            draw.Batch.MarkDirty();
        }

        public void Draw(WrapImages images)
        {
            foreach (var c in chunks.Values) c.Batch?.DrawImages(images);
            foreach (var b in details) b.DrawImages(images);
        }

        public void Dispose()
        {
            foreach (var b in details) b.Dispose();
            foreach (var c in chunks.Values) DestroyChunk(c);
            chunks.Clear(); nodes.Clear();
        }

        // ================================================================ one node
        void BuildNode(NodeGeo geo, int tile, in TrenchRecord t)
        {
            geo.Clear();
            cur = geo;
            var g = world.Grid;
            float2 p = t.HasPosition ? new float2(t.X, t.Z) : new float2(g.CenterX(tile), g.CenterZ(tile));
            float facingAngle = TrenchNetwork.FacingOf(t);
            var facing = new float2(math.sin(facingAngle), math.cos(facingAngle));
            float built = TrenchNetwork.ProgressOf(t);
            bool planned = built <= 0;
            curP = p; curSeed = tile; curReinforced = t.Reinforced;
            arms.Clear();
            for (int d = 0; d < 6; d++)
            {
                int nb = g.Nb[tile * 6 + d];
                if (nb < 0 || !byTile.TryGetValue(nb, out var o)) continue;
                var q = o.HasPosition ? new float2(o.X, o.Z) : new float2(g.CenterX(nb), g.CenterZ(nb));
                var delta = new float2(g.DxWrap(p.x, q.x), q.y - p.y);
                float length = math.length(delta);
                if (!TrenchNetwork.Linked(t, o, d, length)) continue;
                float otherFacing = TrenchNetwork.FacingOf(o);
                var edgeFacing = math.normalizesafe(facing + new float2(math.sin(otherFacing), math.cos(otherFacing)), facing);
                // 2026-11-18: the link's digging is one stretch grown from the more advanced node (TrenchNetwork.HalfDug),
                // so a finished node and a part-dug neighbour are joined by one trench instead of two pits with a gap
                bool known = world.Known[nb] != 0;
                float otherBuilt = TrenchNetwork.ProgressOf(o), half = length * .5f;
                TrenchNetwork.HalfDug(tile, built, nb, otherBuilt, known, out float from, out float to);
                TrenchNetwork.ZigNormal(tile, nb, delta.x, delta.y, out float zx, out float zz);
                arms.Add(new Arm
                {
                    Dir = delta / length, Length = half, DugStart = to > from ? from * half : 0, Dug = to > from ? to * half : 0,
                    EdgeFacing = edgeFacing, Far = TrenchNetwork.MeetsOpen(built, otherBuilt, known) ? End.Open : End.Round, Planned = to <= from,
                    LinkLen = length, Lower = tile < nb, Nc = new float2(zx, zz), Slumps = -1, NestS = -1, DugoutS = -1,
                });
            }
            if (!t.HasPosition)
                for (int d = 0; d < 6; d++)
                {
                    // hex-centred records (older rulesets): the trench runs into the owner's defences beside it
                    int nb = g.Nb[tile * 6 + d];
                    if (nb < 0 || byTile.ContainsKey(nb) || defenceAt(nb) == null || buildingOwnerAt(nb) != t.Owner) continue;
                    AddArm(new float2(HexMath.DirX[d], HexMath.DirZ[d]), .87f, facing, planned, built, End.Round);
                }
            if (arms.Count == 0)
            {
                // a lone node: a straight run across its facing, rounded off at both ends
                var across = new float2(-facing.y, facing.x);
                AddArm(across, .42f, facing, planned, built, End.Round);
                AddArm(-across, .42f, facing, planned, built, End.Round);
            }
            RoadStubs(t, tile, p, facing, planned, built);
            curDamage = 0f;   // R17: trenches cannot be destroyed; the works never cave in (the slump/knock-off paths stay idle)
            Furnish(built);

            // the links: dug stretches (split where a road crosses), steel plates on the road, tape where still planned
            for (int i = 0; i < arms.Count; i++) ArmWorks(i, facing);
            // the node: the outer side of every corner (and a free end, a lone pit) closed by the profile swept round it
            if (!planned && RoadGap(p) >= RoadClearance)
            {
                // only stretches dug from the node shape it (a stretch dug from the far side ends in its own face)
                angles.Clear();
                bool dugAway = false;
                for (int i = 0; i < arms.Count; i++)
                {
                    if (arms[i].Dug - arms[i].DugStart > .015f && arms[i].DugStart > 1e-4f) dugAway = true;
                    if (arms[i].DugStart <= 1e-4f && arms[i].Dug > .015f && RoadGap(p + arms[i].Dir * .02f) >= RoadClearance) angles.Add(math.atan2(arms[i].Dir.y, arms[i].Dir.x));
                }
                angles.Sort();
                if (angles.Count == 0 && !dugAway) Fan(p, 0, 2 * math.PI, facing, -1, 0);
                for (int i = 0; i < angles.Count; i++)
                {
                    float a = angles[i], b = i + 1 < angles.Count ? angles[i + 1] : angles[0] + 2 * math.PI;
                    if (b - a > math.PI + 1e-3f) Fan(p, a + math.PI * .5f, b - a - math.PI, facing, -1, 1 + i);
                }
                if (angles.Count >= 3)   // a sign post at the crossing
                    Box(new float3(p.x, MeshSurface(p.x, p.y) + FloorLift, p.y), 0, 0, new float3(.005f, .045f, .005f), new float3(.40f, .32f, .22f));
                // a listening post: a one-man foxhole out beyond the wire on the enemy side of some finished nodes
                if (built >= 1 && Hash(curSeed, 53) > .80f)
                {
                    float side = Hash(curSeed, 56) - .5f;
                    var hole = p + facing * (ToeFront + .24f) + new float2(-facing.y, facing.x) * side * .25f;
                    int ht = HexMath.TileAt(hole.x, hole.y, world.View.W, world.View.H, world.View.Wrap != 0);
                    if (ht >= 0 && world.Known[ht] != 0 && RoadGap(hole) >= RoadClearance)
                        Item(Detail.Foxhole, new float3(hole.x, MeshSurface(hole.x, hole.y) - .002f, hole.y), YawForX(facing), 0, 0, Kit * (.9f + .2f * Hash(curSeed, 57)), new float3(1));
                }
            }
            // vertex normals: the sum of the faces around each vertex
            for (int i = 0; i < geo.Nrm.Count; i++) geo.Nrm[i] = math.normalizesafe(geo.Nrm[i], new float3(0, 1, 0));
            cur = null;
        }

        void AddArm(float2 dir, float length, float2 edgeFacing, bool planned, float built, End far)
            => arms.Add(new Arm { Dir = dir, Length = length, Dug = planned ? 0 : length * built, EdgeFacing = edgeFacing, Far = built >= 1 ? far : End.Round, Planned = planned, Slumps = -1, NestS = -1, DugoutS = -1 });

        /// <summary>
        /// Per node, from its tile hash and damage: where shellfire has caved the works in (up to three slumps per arm,
        /// more as hp falls), and which finished nodes carry a set piece (a dugout entrance in the rear wall, an MG nest
        /// on the front crest). Presentation only; the same record always furnishes the same way.
        /// </summary>
        void Furnish(float built)
        {
            bool dugout = built >= 1 && Hash(curSeed, 51) < .45f, nest = built >= 1 && Hash(curSeed, 52) is >= .45f and < .80f;
            for (int i = 0; i < arms.Count; i++)
            {
                var a = arms[i];
                a.Slumps = -1; a.NestS = a.DugoutS = -1;
                if (a.Far == End.Square && a.LinkLen <= 0) { arms[i] = a; continue; }   // road stubs stay plain
                if (curDamage > .12f)
                {
                    int n = math.min(3, (int)(curDamage * 3.4f + Hash(curSeed, 90 + i) * .9f));
                    var sl = new float4(-1);
                    for (int j = 0; j < n; j++) sl[j] = math.max(a.DugStart, 0) + (a.Dug - math.max(a.DugStart, 0)) * (.12f + .76f * Hash(curSeed * 3 + i, 60 + j));
                    a.Slumps = sl;
                }
                bool long_ = a.Dug - a.DugStart > .36f && a.DugStart < 1e-4f;
                if (dugout && long_) { a.DugoutS = .30f + .08f * Hash(curSeed, 54); dugout = false; }
                else if (nest && long_) { a.NestS = .24f + .06f * Hash(curSeed, 55); nest = false; }
                arms[i] = a;
            }
        }

        /// <summary>How much of the works has caved in at distance s along arm a (0 none .. 1 the middle of a slump).</summary>
        static float Slump(in Arm a, float s)
        {
            float v = 0f;
            for (int j = 0; j < 4; j++)
            {
                float sj = a.Slumps[j];
                if (sj < 0f) continue;
                float d = (s - sj) / .055f;
                v = math.max(v, 1f - d * d);
            }
            return math.smoothstep(0f, 1f, v);
        }

        /// <summary>The centre line of arm a at distance s from the node: straight, plus a link's traverse zig-zag.</summary>
        float2 Center(in Arm a, float s)
        {
            var c = curP + a.Dir * s;
            if (a.LinkLen > 0f)
            {
                float u = a.Lower ? s / a.LinkLen : 1f - s / a.LinkLen;
                c += a.Nc * TrenchNetwork.Zig(u, a.LinkLen);
            }
            return c;
        }

        /// <summary>The bank's crest height on a side (frontness w), along the arm (a little lumpy) and after shelling.</summary>
        float BankAt(float w, float along, float slump)
        {
            float lump = 1f + .07f * math.sin(along * 41f + curSeed) + .05f * math.sin(along * 97f + curSeed * 3);
            return math.lerp(ParadosHeight, ParapetHeight, w) * lump * (1f - .12f * curDamage) * (1f - .55f * slump);
        }

        /// <summary>
        /// The server never digs on a road hex (a road leaves a gap in the line) and flags the node's road
        /// neighbours (TrenchRecord.RoadMask). Where the line would carry on into such a neighbour it runs on from
        /// the node to the road's verge (found on the street geometry actually drawn) and ends square there behind
        /// a sandbag wall, so the gap reads as a deliberate crossing. A road beside the line adds nothing.
        /// </summary>
        void RoadStubs(in TrenchRecord t, int tile, float2 c, float2 facing, bool planned, float built)
        {
            if (t.RoadMask == 0) return;
            var g = world.Grid;
            int count = arms.Count;
            // 2026-11-18: a free end of a line (one link) beside a road runs on to the road it points most toward
            // (anything but back along its own link), so a line drawn up to a road visibly joins it
            int freeEndRoad = -1;
            if (count == 1)
            {
                float best = -2f;
                for (int d = 0; d < 6; d++)
                {
                    int nb = g.Nb[tile * 6 + d];
                    if ((t.RoadMask & (1 << d)) == 0 || nb < 0) continue;
                    var to = math.normalizesafe(new float2(g.DxWrap(c.x, g.CenterX(nb)), g.CenterZ(nb) - c.y));
                    float ahead = math.dot(to, -arms[0].Dir);
                    if (math.dot(to, arms[0].Dir) < .5f && ahead > best) { best = ahead; freeEndRoad = d; }
                }
            }
            for (int d = 0; d < 6; d++)
            {
                if ((t.RoadMask & (1 << d)) == 0) continue;
                int nb = g.Nb[tile * 6 + d];
                if (nb < 0) continue;
                var toward = new float2(g.DxWrap(c.x, g.CenterX(nb)), g.CenterZ(nb) - c.y);
                float reach = math.length(toward);
                if (reach < .1f) continue;
                toward /= reach;
                bool continues = count == 0, linked = false;
                for (int i = 0; i < count; i++)
                {
                    if (math.dot(toward, -arms[i].Dir) > .5f) continues = true;
                    if (math.dot(toward, arms[i].Dir) > .8f) linked = true;
                }
                if (d == freeEndRoad) continues = true;
                else if (count == 1) continues = false;   // a free end joins one road only
                if (!continues || linked) continue;
                float stop = -1;
                for (float s = .05f; s < reach; s += .02f)
                    if (RoadGap(c + toward * s) < RoadClearance) { stop = s; break; }
                if (stop < .1f) continue;   // the road is right at the node: the pit's rim closes the line
                arms.Add(new Arm { Dir = toward, Length = stop, Dug = planned ? 0 : stop * built, EdgeFacing = facing, Far = End.Square, Planned = planned });
            }
        }

        /// <summary>Arm i's dug stretches, road plates and planned tape.</summary>
        void ArmWorks(int i, float2 nodeFacing)
        {
            var arm = arms[i];
            float yaw = math.atan2(arm.Dir.x, arm.Dir.y);
            if (arm.Dug - arm.DugStart > .015f)
            {
                // march along the dug stretch, splitting it where it runs onto a road
                float s0 = arm.DugStart; bool onRoad = RoadGap(Center(arm, s0)) < RoadClearance;
                const float probe = .02f;
                for (float s = s0 + probe; ; s += probe)
                {
                    bool last = s >= arm.Dug;
                    float at = math.min(s, arm.Dug);
                    bool road = !last && RoadGap(Center(arm, at)) < RoadClearance;
                    if (road == onRoad && !last) continue;
                    float s1 = last ? arm.Dug : at - probe * .5f;
                    if (onRoad) Plates(arm, s0, s1, yaw);
                    else if (s1 - s0 > .03f)
                    {
                        // a stretch dug from the far side (TrenchNetwork.HalfDug) starts at its digging face
                        End start = s0 > arm.DugStart + 1e-4f ? End.Square : arm.DugStart > 1e-4f ? End.Round : End.Open;
                        End end = !last ? End.Square : arm.Dug < arm.Length - 1e-4f ? End.Round : arm.Far;
                        Sweep(i, nodeFacing, s0, s1, start, end);
                    }
                    if (last) break;
                    s0 = s1; onRoad = road;
                }
            }
            if (arm.Dug - arm.DugStart <= .015f) { Tape(arm.Dir, 0, arm.Length, yaw); return; }
            if (arm.DugStart > .02f) Tape(arm.Dir, 0, arm.DugStart, yaw);
            if (arm.Dug < arm.Length - .02f) Tape(arm.Dir, arm.Dug, arm.Length, yaw);
        }

        void Plates(in Arm arm, float s0, float s1, float yaw)
        {
            int pieces = math.max(1, (int)math.ceil((s1 - s0) / .12f));
            float step = (s1 - s0) / pieces;
            for (int k = 0; k < pieces; k++)
            {
                var m = Center(arm, s0 + (k + .5f) * step);
                Box(new float3(m.x, RoadCurve.Height(world, float.NegativeInfinity, m.x, m.y) + .0004f, m.y), yaw, 0,
                    new float3(.082f, .0025f, step * 1.01f), Steel * (.92f + .16f * Hash(curSeed + k, 7)));
            }
        }

        /// <summary>Planned works: pegged white tape along the line on the ground.</summary>
        void Tape(float2 dir, float s0, float s1, float yaw)
        {
            int pieces = math.max(1, (int)math.round((s1 - s0) / .12f));
            float step = (s1 - s0) / pieces;
            for (int k = 0; k <= pieces; k++)
            {
                var a = curP + dir * (s0 + k * step);
                if (RoadGap(a) < RoadClearance) continue;   // the road stays clear
                Box(new float3(a.x, MeshSurface(a.x, a.y), a.y), 0, 0, new float3(.004f, .016f, .004f), new float3(.55f, .45f, .32f));
                if (k == pieces) continue;
                var b = curP + dir * (s0 + (k + 1) * step);
                if (RoadGap(b) < RoadClearance) continue;
                float ha = MeshSurface(a.x, a.y), hb = MeshSurface(b.x, b.y);
                var m = (a + b) * .5f;
                Box(new float3(m.x, (ha + hb) * .5f + .006f, m.y), yaw, -math.atan2(hb - ha, step), new float3(.006f, .003f, step * .9f), new float3(.85f, .82f, .70f));
            }
        }

        // ---------------------------------------------------------------- the swept profile
        float2 FacingAt(in Arm arm, float2 nodeFacing, float s)
            => math.normalizesafe(math.lerp(nodeFacing, arm.EdgeFacing, math.saturate(s / math.max(arm.Length, 1e-3f))), nodeFacing);

        /// <summary>
        /// Whether map point p lies in the open slot of another dug link of this node (along it, within the slot's
        /// half-width): this link's banks, steps and walls there are pressed down to the floor, so the links open
        /// into one another at a corner or junction instead of walling each other off.
        /// </summary>
        bool InOtherSlot(float2 p, int self)
        {
            if (self < 0) return false;
            var g = world.Grid;
            var rel = new float2(g.DxWrap(curP.x, p.x), p.y - curP.y);
            for (int j = 0; j < arms.Count; j++)
            {
                if (j == self) continue;
                var a = arms[j];
                if (a.Dug - a.DugStart <= .015f) continue;
                float along = math.dot(rel, a.Dir);
                // strictly ahead of the node: on a straight run the other arm's section at the node itself is not pressed
                // (it was, which notched the fire step and wall foot at every node)
                if (along < math.max(a.DugStart, .001f) || along > a.Dug) continue;
                if (math.abs(rel.x * a.Dir.y - rel.y * a.Dir.x) < WallTop - .001f) return true;
            }
            return false;
        }

        Sec NextSec(int index)
        {
            while (secPool.Count <= index) secPool.Add(new Sec());
            return secPool[index];
        }

        /// <summary>
        /// Fills one side (rows b..b+6) of a section: fire step, revetted wall, crest and outer bank, placed along
        /// side (unit, map) from centre c. Frontness (how squarely the side faces the enemy) sets the bank's height,
        /// the fire step and the toe's reach.
        /// </summary>
        void Side(Sec sec, int b, float2 c, float2 side, float2 facing, int self, float wobble, float along = 0f, float slump = 0f, float notch = 0f)
        {
            float w = math.smoothstep(-.25f, .25f, math.dot(side, facing));
            // an MG nest's seat: the parapet is cut down where the nest sits on it (ArmDetails)
            float cut = 1f - .4f * notch * w;
            // 2026-12-13: a lumpy crest, lowered by shelling; a caved-in stretch spills its bank into the cut and over the toe
            float bank = BankAt(w, along, slump) * cut, step = StepHeight * w * w * (1f - slump), toe = math.lerp(ToeRear, ToeFront, w) * (1f + .35f * slump);
            bool hard = curReinforced;
            var crest = (hard ? math.lerp(Crest, Concrete, .18f) : Crest) * (.9f + .2f * wobble);
            float3 wallFoot = math.lerp(RevetFoot, Mud, slump), wallTop = math.lerp(RevetTop, Mud * 1.2f, slump);
            // fresh spoil darkens toward scorched earth as the works are shelled
            crest = math.lerp(crest, Mud * 1.15f, math.saturate(slump + curDamage * .35f));
            float spill = .010f * slump;   // fallen earth lifts the fire step and the foot of the wall
            Point(sec, b + 0, c + side * FloorHalf, FloorLift + spill * .5f, StepEarth * .9f, SurfaceKind.Soil, self);
            Point(sec, b + 1, c + side * StepOuter, FloorLift + step + spill, StepEarth, SurfaceKind.Soil, self);
            Point(sec, b + 2, c + side * WallFoot, FloorLift + step + spill, wallFoot, SurfaceKind.Soil, self);
            Point(sec, b + 3, c + side * (WallTop + .012f * slump), bank, wallTop * (.92f + .16f * wobble), SurfaceKind.Soil, self);
            Point(sec, b + 4, c + side * (WallTop + .012f * slump), bank, crest, SurfaceKind.Soil, self);
            Point(sec, b + 5, c + side * CrestOuter, bank * .93f, CrestOut * (.92f + .16f * wobble), SurfaceKind.Soil, self);
            Point(sec, b + 6, c + side * toe, -ToeSink, Toe, SurfaceKind.Soil, -1);
        }

        void Point(Sec sec, int row, float2 p, float lift, float3 color, SurfaceKind kind, int self)
        {
            float ground = MeshSurface(p.x, p.y);
            if (self >= 0 && InOtherSlot(p, self)) { lift = FloorLift - Flatten; color = Mud; kind = SurfaceKind.Soil; }
            sec.P[row] = MapSpace.W(p.x, ground + lift, p.y);
            sec.Ground[row] = ground;
            sec.C[row] = C32(color);
            sec.K[row] = (byte)kind;
        }

        void Floor(Sec sec, int row, float2 p, float lift, float3 color, SurfaceKind kind)
        {
            float ground = MeshSurface(p.x, p.y);
            sec.P[row] = MapSpace.W(p.x, ground + lift, p.y);
            sec.Ground[row] = ground;
            sec.C[row] = C32(color);
            sec.K[row] = (byte)kind;
        }

        /// <summary>A link's cross-section at distance s from the node.</summary>
        void ArmSection(Sec sec, int i, float2 nodeFacing, float s, int index)
        {
            var arm = arms[i];
            var c = Center(arm, s);
            var n = new float2(-arm.Dir.y, arm.Dir.x);
            var f = FacingAt(arm, nodeFacing, s);
            float wobble = Hash(curSeed * 7 + i, index), slump = Slump(arm, s);
            // the floor: trodden mud (the duckboards are Fw_duck instances laid on it, ArmDetails), a caved-in stretch
            // half filled with the bank that fell into it
            float fill = .006f * slump;
            Floor(sec, 0, c + n * FloorHalf, FloorLift + fill, Mud * (.9f + .2f * wobble), SurfaceKind.Soil);
            Floor(sec, 1, c, FloorLift + fill * 1.2f, math.lerp(Board, Mud, slump), SurfaceKind.Soil);
            Floor(sec, 2, c - n * FloorHalf, FloorLift + fill, Mud * (.9f + .2f * wobble), SurfaceKind.Soil);
            float front = math.dot(n, f) > 0 ? 1f : .55f;   // the parapet takes the shells' brunt
            float notch = arm.NestS >= 0f ? math.saturate(1f - math.abs(s - arm.NestS) / .05f) : 0f;
            Side(sec, 3, c, n, f, i, wobble, s, slump * front, notch);
            Side(sec, 10, c, -n, f, i, wobble, s, slump * (1.55f - front), notch);
            sec.InL = U(-n); sec.InR = U(n);
        }

        /// <summary>A section of the profile swept round a point (a node's open side, or a rounded end).</summary>
        void FanSection(Sec sec, float2 c, float angle, float2 facing, int self, int index)
        {
            var r = new float2(math.cos(angle), math.sin(angle));
            float wobble = Hash(curSeed * 13 + index, 5);
            Floor(sec, 1, c, FloorLift, Mud, SurfaceKind.Soil);
            Floor(sec, 0, c + r * FloorHalf, FloorLift, Mud * (.9f + .2f * wobble), SurfaceKind.Soil);
            Side(sec, 3, c, r, facing, self, wobble);
            sec.InL = U(-r);
        }

        /// <summary>Sweeps the profile along arm i from s0 to s1, with the given caps, and sets its sandbags, posts and wire.</summary>
        void Sweep(int i, float2 nodeFacing, float s0, float s1, End start, End end)
        {
            var arm = arms[i];
            // sections: close together near the node (where links open into each other), then every .05; a section
            // is added wherever the ground between two bends by more than a couple of centimetres
            ts.Clear();
            ts.Add(s0);
            for (float s = s0; s < s1 - 1e-4f;)
            {
                s = math.min(s1, s + (s < .2f ? .02f : arm.LinkLen > 0f || arm.Slumps.x >= 0f ? .025f : .05f));   // finer along traverses and slumps
                ts.Add(s);
            }
            for (int pass = 0; pass < 2; pass++)
                for (int k = ts.Count - 2; k >= 0; k--)
                {
                    float a = ts[k], b = ts[k + 1];
                    if (b - a < .012f) continue;
                    var pa = Center(arm, a); var pb = Center(arm, b); var pm = Center(arm, (a + b) * .5f);
                    float bend = MeshSurface(pm.x, pm.y) - (MeshSurface(pa.x, pa.y) + MeshSurface(pb.x, pb.y)) * .5f;
                    if (math.abs(bend) > .0012f) ts.Insert(k + 1, (a + b) * .5f);
                }
            int count = ts.Count;
            for (int k = 0; k < count; k++) ArmSection(NextSec(k), i, nodeFacing, ts[k], k);
            Bands(count, FloorRows, 0);
            Bands(count, LStep, 1); Bands(count, LWall, 1); Bands(count, LBank, 1);
            Bands(count, RStep, 2); Bands(count, RWall, 2); Bands(count, RBank, 2);
            float yaw = math.atan2(arm.Dir.x, arm.Dir.y);
            if (start == End.Square) SquareEnd(secPool[0], -arm.Dir, Center(arm, s0), yaw, i);
            if (start == End.Round)
            {
                // the digging face of a stretch dug from the far side: the profile swept round its near end
                float a = math.atan2(arm.Dir.y, arm.Dir.x);
                Fan(Center(arm, s0), a + math.PI * .5f, math.PI, FacingAt(arm, nodeFacing, s0), i, 70 + i);
            }
            if (end == End.Square) SquareEnd(secPool[count - 1], arm.Dir, Center(arm, s1), yaw, i);
            if (end == End.Round)
            {
                float a = math.atan2(arm.Dir.y, arm.Dir.x);
                Fan(Center(arm, s1), a - math.PI * .5f, math.PI, FacingAt(arm, nodeFacing, s1), i, 40 + i);
            }
            ArmDetails(i, nodeFacing, s0, s1, start, end, yaw);
        }

        /// <summary>
        /// The profile swept round point c from angle a0 through sweep radians (counter-clockwise in the map's
        /// x/z angle): the open outer side of a corner, a rounded end, or a lone pit.
        /// </summary>
        void Fan(float2 c, float a0, float sweep, float2 facing, int self, int seed)
        {
            int steps = math.max(2, (int)math.ceil(sweep / (math.PI / 12f)));
            for (int k = 0; k <= steps; k++) FanSection(NextSec(k), c, a0 + sweep * k / steps, facing, self, seed * 31 + k);
            Bands(steps + 1, FanFloorRows, 0);
            Bands(steps + 1, LStep, 1); Bands(steps + 1, LWall, 1); Bands(steps + 1, LBank, 1);
        }

        /// <summary>Emits a band: the given rows of sections 0..count-1 as one grid of shared vertices.</summary>
        void Bands(int count, int[] rows, int inwardSide)
        {
            int baseVertex = cur.Pos.Count, n = rows.Length;
            for (int k = 0; k < count; k++)
            {
                var sec = secPool[k];
                for (int r = 0; r < n; r++)
                {
                    cur.Pos.Add(sec.P[rows[r]]); cur.Nrm.Add(float3.zero); cur.Col.Add(sec.C[rows[r]]); cur.Kind.Add(sec.K[rows[r]]);
                }
            }
            for (int k = 0; k + 1 < count; k++)
            {
                var sec = secPool[k];
                float3 want = new float3(0, 1, 0) + (inwardSide == 1 ? sec.InL : inwardSide == 2 ? sec.InR : float3.zero);
                for (int r = 0; r + 1 < n; r++)
                {
                    int a = baseVertex + k * n + r, b = a + n, c = b + 1, d = a + 1;
                    Tri(a, b, c, want); Tri(a, c, d, want);
                }
            }
        }

        /// <summary>A triangle wound so its face points toward want (Unity's front face: normal = (p1 - p0) × (p2 - p0)).</summary>
        void Tri(int i0, int i1, int i2, float3 want)
        {
            var p0 = cur.Pos[i0];
            var nrm = math.cross(cur.Pos[i1] - p0, cur.Pos[i2] - p0);
            if (math.lengthsq(nrm) < 1e-14f) return;
            if (math.dot(nrm, want) < 0) { int swap = i1; i1 = i2; i2 = swap; nrm = -nrm; }
            cur.Idx.Add(i0); cur.Idx.Add(i1); cur.Idx.Add(i2);
            cur.Nrm[i0] += nrm; cur.Nrm[i1] += nrm; cur.Nrm[i2] += nrm;
        }

        /// <summary>
        /// A square end (at a road verge, or where a road splits the line): the cut faces of the banks closed down
        /// into the ground. 2026-11-18: the slot stays open onto the road (it was walled off with sandbags, which read as
        /// the line stopping short of the road): timber posts frame the opening and a duckboard step spans the verge to
        /// the carriageway, so a trench crossing a road (a covered crossing: steel plates on the road, Plates) or ending
        /// at one visibly runs into it.
        /// </summary>
        void SquareEnd(Sec sec, float2 outward, float2 at, float yaw, int self)
        {
            var want = U(outward);
            for (int k = 0; k + 1 < Outline.Length; k++)
            {
                int ra = Outline[k], rb = Outline[k + 1];
                var top0 = sec.P[ra]; var top1 = sec.P[rb];
                var bottom0 = new float3(top0.x, sec.Ground[ra] - .012f, top0.z); var bottom1 = new float3(top1.x, sec.Ground[rb] - .012f, top1.z);
                if (math.abs(top0.y - bottom0.y) < 1e-4f && math.abs(top1.y - bottom1.y) < 1e-4f) continue;
                int b0 = cur.Pos.Count;
                var color = C32(StepEarth * .85f);
                cur.Pos.Add(top0); cur.Pos.Add(top1); cur.Pos.Add(bottom1); cur.Pos.Add(bottom0);
                for (int j = 0; j < 4; j++) { cur.Nrm.Add(float3.zero); cur.Col.Add(color); cur.Kind.Add((byte)SurfaceKind.Soil); }
                Tri(b0, b0 + 1, b0 + 2, want); Tri(b0, b0 + 2, b0 + 3, want);
            }
            // timber posts framing the opening, at the foot of each revetted wall
            var across = new float2(-outward.y, outward.x);
            for (int side = -1; side <= 1; side += 2)
            {
                var post = at - outward * .004f + across * (side * WallFoot);
                float py = MeshSurface(post.x, post.y) + FloorLift;
                float top = math.max(sec.P[6].y, sec.P[13].y);   // the revetment tops
                Box(new float3(post.x, py - .002f, post.y), yaw, 0, new float3(.006f, math.max(.012f, top - py + .004f), .006f), new float3(.30f, .24f, .17f));
            }
            // a duckboard step across the verge onto the road, level with the carriageway
            var inner = at - outward * .02f; var outer = at + outward * (RoadClearance + .02f);
            float hi = MeshSurface(inner.x, inner.y) + FloorLift, ho = RoadCurve.Height(world, float.NegativeInfinity, outer.x, outer.y) + .0004f;
            float span = math.distance(inner, outer);
            var mid = (inner + outer) * .5f;
            float yawOut = math.atan2(outward.x, outward.y);
            Box(new float3(mid.x, (hi + ho) * .5f, mid.y), yawOut, -math.atan2(ho - hi, span), new float3(FloorHalf * 1.7f, .0016f, span), Board * .9f);
        }

        // ---------------------------------------------------------------- details
        // tints over the kit's own baked colours (vertex colour x Base atlas): reinforced works use greyer, newer bags
        static float3 BagTint(bool reinforced) => reinforced ? new float3(.74f, .76f, .78f) : new float3(.80f, .77f, .72f);

        void Item(Detail d, float3 mapPos, float mapYaw, float pitch, float roll, float3 size, float3 color)
            => cur.Items[(int)d].Add(InstanceData.TRS(MapSpace.W(mapPos), quaternion.EulerZXY(pitch, MapSpace.Yaw(mapYaw), roll), size, new float4(color, 0)));

        void Item(Detail d, float3 mapPos, float mapYaw, float pitch, float roll, float size, float3 color)
            => Item(d, mapPos, mapYaw, pitch, roll, new float3(size), color);

        /// <summary>The yaw (map) that turns a kit piece's +X toward map direction f (its +Z then runs along the line).</summary>
        static float YawForX(float2 f) => math.atan2(f.y, -f.x);

        void Box(float3 mapPos, float mapYaw, float pitch, float3 size, float3 color)
            => cur.Items[(int)Detail.Boxes].Add(InstanceData.TRS(MapSpace.W(mapPos), quaternion.EulerZXY(pitch, MapSpace.Yaw(mapYaw), 0), size, new float4(color, 0)));

        /// <summary>
        /// Along a dug stretch (trenches agent, 2026-12-13; Blender kit, tools/blender/build_fieldworks.py), bay by bay:
        /// duckboards down the floor; plank (or, on reinforced works and here and there, corrugated-sheet) revetment on
        /// both walls; sandbag courses on the parapet's crest (every bay in front, every third behind); spoil heaps
        /// beyond the parados; a concertina belt out in front (a double belt on reinforced works); an MG nest and a
        /// dugout entrance where Furnish put them. Shelling (curDamage, the arm's slumps) knocks bags off, tilts and
        /// strips the revetment, breaks the duckboards and the wire, and piles wreckage where the works caved in.
        /// Nothing is set where the works are pressed into another link's slot.
        /// </summary>
        void ArmDetails(int i, float2 nodeFacing, float s0, float s1, End start, End end, float yaw)
        {
            var arm = arms[i];
            var n = new float2(-arm.Dir.y, arm.Dir.x);
            const float bay = .12f;
            float from = s0 + (start == End.Open ? .07f : .045f), to = s1 - (end == End.Open ? .01f : .045f);
            var tint = BagTint(curReinforced);
            int k = 0;
            for (float s = from; s <= to; s += bay, k++)
            {
                var c = Center(arm, s);
                var f = FacingAt(arm, nodeFacing, s);
                float slump = Slump(arm, s);
                // duckboards: two to a bay, laid on the floor along the (zig-zagging) line
                for (int d = 0; d < 2; d++)
                {
                    float sd = s + (d - .5f) * bay * .5f;
                    if (sd < s0 + .03f || sd > s1 - .03f || Slump(arm, sd) > .2f || Hash(curSeed * 29 + k, d + i * 7) < curDamage * .55f) continue;
                    var a0 = Center(arm, sd - .03f); var a1 = Center(arm, sd + .03f);
                    if (InOtherSlot(a0, i) || InOtherSlot(a1, i)) continue;
                    float h0 = MeshSurface(a0.x, a0.y), h1 = MeshSurface(a1.x, a1.y);
                    var m = (a0 + a1) * .5f; var along = a1 - a0;
                    float wob = Hash(curSeed * 31 + k, d + i * 5);
                    Item(Detail.Duck, new float3(m.x, (h0 + h1) * .5f + FloorLift - .003f, m.y), math.atan2(along.x, along.y) + (wob - .5f) * (.06f + curDamage * .4f),
                        -math.atan2(h1 - h0, math.length(along)), (wob - .5f) * .05f, Kit, new float3(.9f + .2f * wob));
                }
                for (int side = -1; side <= 1; side += 2)
                {
                    var sv = n * side;
                    float w = math.smoothstep(-.25f, .25f, math.dot(sv, f));
                    float sl = slump * (w > .5f ? 1f : .55f);
                    float bank = BankAt(w, s, sl), step = StepHeight * w * w * (1f - sl);
                    bool front = w > .5f;
                    float wobble = Hash(curSeed * 17 + k, side + 3 + i * 5);
                    float sideYaw = YawForX(sv);
                    bool nest = front && arm.NestS >= 0f && math.abs(s - arm.NestS) < .085f;
                    bool dugout = !front && arm.DugoutS >= 0f && math.abs(s - arm.DugoutS) < .07f;
                    // revetment: one panel per bay on each wall, leaning back with the wall (stripped where it caved in)
                    var foot = c + sv * (WallFoot - .001f);
                    var footA = Center(arm, s - bay * .45f) + sv * WallFoot; var footB = Center(arm, s + bay * .45f) + sv * WallFoot;
                    if (sl < .35f && !dugout && !InOtherSlot(foot, i) && !InOtherSlot(footA, i) && !InOtherSlot(footB, i) && Hash(curSeed * 37 + k, side + i * 3) > curDamage * .35f)
                    {
                        float y = MeshSurface(foot.x, foot.y) + FloorLift + step;
                        float height = math.max(.012f, bank - step);
                        bool sheet = curReinforced || Hash(curSeed * 41 + k, side + i) < .22f;
                        float ha = MeshSurface(footA.x, footA.y), hb = MeshSurface(footB.x, footB.y);
                        var run = footB - footA;
                        float lean = math.atan2(WallTop - WallFoot, height) + (wobble - .5f) * curDamage * .6f;
                        // +X of the panel faces the earth behind it (outward, sv): its top leans that way
                        Item(sheet ? Detail.Sheet : Detail.Planks, new float3(foot.x, y - .002f, foot.y), YawForX(sv),
                            -math.atan2(hb - ha, math.length(run)) * side, -lean, new float3(Kit, height / .035f * Kit, math.length(run) / .108f * Kit), new float3(.9f + .2f * wobble));
                    }
                    // sandbags on the crest: every bay in front (continuous on a reinforced line), every third behind
                    if ((front || k % 3 == 1) && !nest && sl < .3f && Hash(curSeed * 43 + k, side + i * 9) > curDamage * .6f)
                    {
                        bool t2 = !PerfFlags.OffTrench2;   // fb/defpass2: a continuous front parapet, two courses high
                        float length = front ? (curReinforced || t2 ? .112f : .088f) : .062f;
                        var mid = c + sv * ((WallTop + CrestOuter) * .5f - .006f);
                        var a = Center(arm, s - length * .5f) + sv * ((WallTop + CrestOuter) * .5f - .006f);
                        var b = Center(arm, s + length * .5f) + sv * ((WallTop + CrestOuter) * .5f - .006f);
                        if (!InOtherSlot(mid, i) && !InOtherSlot(a, i) && !InOtherSlot(b, i))
                        {
                            float ha = MeshSurface(a.x, a.y), hb = MeshSurface(b.x, b.y);
                            float y = (ha + hb) * .5f + bank * .93f - .007f;
                            var run = b - a;
                            Item(Detail.Bags, new float3(mid.x, y, mid.y), math.atan2(run.x, run.y) + (wobble - .5f) * (.05f + curDamage * .3f), -math.atan2(hb - ha, length),
                                (wobble - .5f) * curDamage * .3f, new float3(Kit * (front ? 1.05f : .9f), Kit * (front ? 1f : .8f), math.length(run) / .082f * Kit), tint * (.92f + .16f * wobble));
                            if (t2 && front)
                            {
                                // the top course, set back a little toward the trench, the bags a shade paler (fresh)
                                var top = mid - sv * .008f;
                                Item(Detail.Bags, new float3(top.x, y + .011f, top.y), math.atan2(run.x, run.y) + (wobble - .5f) * .08f, -math.atan2(hb - ha, length), 0f,
                                    new float3(Kit * .85f, Kit * .85f, math.length(run) / .082f * Kit * .94f), tint * (1.02f + .1f * wobble));
                            }
                        }
                    }
                    // spoil heaps thrown up beyond the parados
                    if (!front && w < .25f && k % 3 == 2 && Hash(curSeed * 47 + k, side + i) < .75f)
                    {
                        var sp = c + sv * (ToeRear * .78f + .025f);
                        if (RoadGap(sp) >= RoadClearance && !InOtherSlot(sp, i))
                        {
                            float h = Hash(curSeed * 53 + k, i);
                            Item(Detail.Spoil, new float3(sp.x, MeshSurface(sp.x, sp.y) - .003f, sp.y), yaw + (h - .5f) * .7f, 0, 0,
                                new float3(Kit * (.7f + .5f * h), Kit * (.6f + .6f * wobble), Kit * (.8f + .6f * h)), new float3(.92f + .14f * wobble));
                        }
                    }
                    // the wire belt: straight out in front, beyond the reach of the traverses (gappy on earthworks)
                    bool belt2 = !PerfFlags.OffTrench2;   // fb/defpass2: an unbroken belt on its timber pickets
                    if (front && (belt2 || (curReinforced ? k % 2 == 0 : k % 3 == 1)))
                    {
                        if (belt2)
                        {
                            var pk = curP + arm.Dir * s + sv * (ToeFront + .065f + TrenchNetwork.ZigAmplitude);
                            if (RoadGap(pk) >= .03f && !InOtherSlot(pk, i))
                                Box(new float3(pk.x, MeshSurface(pk.x, pk.y) - .004f, pk.y), yaw, (wobble - .5f) * .2f, new float3(.006f, .05f, .006f), new float3(.30f, .23f, .15f));
                        }
                        for (int row = 0; row < (curReinforced ? 2 : 1); row++)
                        {
                            var wire = curP + arm.Dir * (s + row * bay * .5f) + sv * (ToeFront + .065f + TrenchNetwork.ZigAmplitude + row * .07f);
                            if (RoadGap(wire) < .03f || InOtherSlot(wire, i) || Hash(curSeed * 59 + k, row + i * 3) < curDamage * .5f) continue;
                            float h = Hash(curSeed * 61 + k, row);
                            Item(Detail.Wire, new float3(wire.x, MeshSurface(wire.x, wire.y) - .002f, wire.y), yaw + (h - .5f) * .25f, 0, (h - .5f) * curDamage * .5f,
                                new float3(Kit, Kit * (.85f + .3f * h - curDamage * .3f), Kit * (.9f + .2f * h)), new float3(.95f));
                        }
                    }
                    // an MG nest on the front crest, its open back to the trench
                    if (nest && math.abs(s - arm.NestS) < bay * .5f)
                    {
                        var at = Center(arm, arm.NestS) + sv * (WallTop + .002f);
                        float y = MeshSurface(at.x, at.y) + BankAt(w, arm.NestS, 0) * .62f;
                        Item(Detail.MgNest, new float3(at.x, y, at.y), sideYaw, 0, 0, Kit * (1f - .15f * curDamage), new float3(1f));
                    }
                    // a dugout entrance in the rear wall, its doorway on the trench
                    if (dugout && math.abs(s - arm.DugoutS) < bay * .5f)
                    {
                        var at = Center(arm, arm.DugoutS) + sv * (WallFoot - .002f);
                        Item(Detail.Dugout, new float3(at.x, MeshSurface(at.x, at.y) + FloorLift, at.y), sideYaw, 0, 0, Kit, new float3(1f));
                    }
                }
            }
            // where the works caved in: split boards, a snapped post, burst bags and clods across the floor
            for (int j = 0; j < 4; j++)
            {
                float sj = arm.Slumps[j];
                if (sj < s0 || sj > s1) continue;
                var c = Center(arm, sj);
                float h = Hash(curSeed * 67 + j, i);
                Item(Detail.Debris, new float3(c.x, MeshSurface(c.x, c.y) + FloorLift, c.y), yaw + (h - .5f) * 2f, 0, 0, Kit * (.85f + .3f * h), new float3(.9f + .2f * h));
            }
        }
    }
}
