using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SE.Core.Protocol;

namespace SE.Core.World
{
    /// <summary>
    /// The client's mirror of the terrain and tile state the server has told this viewer. Nothing here
    /// is simulated. Arrays are allocated once per world and pinned, so Burst jobs can read them
    /// through a <see cref="TerrainView"/> without copying.
    /// </summary>
    public sealed unsafe class WorldModel : IDisposable
    {
        public const int GeoStride = 6;
        public const float LandScale = 3.2f;
        public const float SeaScale = 1.4f;
        public const float LakeDepth = 0.14f;
        public const float RiverDepth = 0.07f;
        public const int ChunkSize = 16;

        public HexGrid Grid { get; private set; }
        public bool ActionLandscape;
        public int ChunksW { get; private set; }
        public int ChunksH { get; private set; }

        // terrain geometry ('geo' capability)
        public byte[] Geo = Array.Empty<byte>();
        public byte[] Known = Array.Empty<byte>();
        public byte[] Biome = Array.Empty<byte>();
        /// <summary>
        /// §30 dense forest from the welcome (world.dense), 1 per hex. A hex is dense while this is set AND it is still
        /// forest (<see cref="IsDense"/>): cleared forest becomes grass. Kept across view resets of the same match.
        /// </summary>
        public byte[] Dense = Array.Empty<byte>();
        public byte* DensePtr { get; private set; }
        public int DenseRevision { get; private set; }
        public bool IsDense(int t) => t >= 0 && t < Dense.Length && Dense[t] != 0 && Biome[t] == 4;

        /// <summary>Unpack the welcome's dense-forest bitset (hex t = bit (t &amp; 7) of byte t &gt;&gt; 3); null clears it.</summary>
        public void SetDense(byte[] bits)
        {
            if (Grid == null) return;
            for (int t = 0; t < Dense.Length; t++)
                Dense[t] = bits != null && (t >> 3) < bits.Length && (bits[t >> 3] & (1 << (t & 7))) != 0 ? (byte)1 : (byte)0;
            DenseRevision++;
        }
        /// <summary>fb/citywalls: the server's large rocks per hex (TerrainView.Rocks layout); see <see cref="SetRocks"/>.</summary>
        public float[] Rocks = Array.Empty<float>();
        public int RocksRevision { get; private set; }

        /// <summary>
        /// fb/citywalls: unpack the welcome's rock list (five numbers a rock: tile, x*1000, z*1000, size*1000, kind*256 + seed)
        /// into the per-hex slots; null (an older server) leaves the terrain's own scenery rocks.
        /// </summary>
        public void SetRocks(float[] wire)
        {
            if (Grid == null) return;
            Array.Clear(Rocks, 0, Rocks.Length);
            view.ServerRocks = wire != null ? 1 : 0;
            if (wire != null)
                for (int k = 0; k + 4 < wire.Length; k += 5)
                {
                    int t = (int)wire[k];
                    if (t < 0 || t >= Grid.N) continue;
                    int at = t * TerrainView.RockSlots * 4;
                    if (Rocks[at + 2] > 0) at += 4;
                    if (Rocks[at + 2] > 0) continue;
                    Rocks[at] = wire[k + 1] / 1000f; Rocks[at + 1] = wire[k + 2] / 1000f; Rocks[at + 2] = wire[k + 3] / 1000f; Rocks[at + 3] = wire[k + 4];
                }
            RocksRevision++;
        }

        public byte[] GeoFlags = Array.Empty<byte>();
        public float[] Height = Array.Empty<float>();
        public float[] Water = Array.Empty<float>();
        float[] waterBefore = Array.Empty<float>(), heightBefore = Array.Empty<float>();
        public float[] Impacts = Array.Empty<float>();
        public byte[] ImpactCounts = Array.Empty<byte>();
        public float[] TrenchGeometry = Array.Empty<float>();
        /// <summary>
        /// fb/lateperf (2026-12-27): per hex, the <see cref="GeometryRevision"/> at which its geometry inputs (height, water, flags,
        /// biome, known, craters, trench geometry, pads) last changed, so a renderer keyed on a neighbourhood re-keys only what
        /// lies near the hexes changed since it last looked (<see cref="GeometryChangedSince"/>) instead of everything on
        /// every crater. Never read by the terrain jobs.
        /// </summary>
        public int[] GeometryStamp = Array.Empty<int>();
        /// <summary>Building pads, TerrainView.PadSlots x [local x, local z, radius, height] per hex (see TerrainView.Pads).</summary>
        public float[] PadGeometry = Array.Empty<float>();
        readonly HashSet<int> padTiles = new HashSet<int>();
        readonly HashSet<int> trenchTiles = new HashSet<int>();
        readonly HashSet<int> impactTiles = new HashSet<int>();
        /// <summary>fb/groundfix: hard ground per hex, [start, count] into <see cref="HardData"/> (see TerrainView.HardIndex).</summary>
        public int[] HardIndex = Array.Empty<int>();
        /// <summary>fb/groundfix: hard ground records, TerrainView.HardStride floats each; a fixed pool (never re-pinned).</summary>
        public float[] HardData = Array.Empty<float>();
        public const int HardCapacity = 24576;
        /// <summary>fb/groundfix: per site, a hash of the hard ground last applied for it (the base compose cache keys on it).</summary>
        public readonly Dictionary<int, long> HardSiteKey = new Dictionary<int, long>();
        readonly HashSet<int> hardTiles = new HashSet<int>();

        // tile records (protocol 1)
        public byte[] Terrain = Array.Empty<byte>();
        public int[] Owner = Array.Empty<int>();
        public int[] Road = Array.Empty<int>();
        public int[] TileFlags = Array.Empty<int>();
        public byte[] Resource = Array.Empty<byte>();
        public uint[] ServerColor = Array.Empty<uint>();
        public byte[] Visible = Array.Empty<byte>();   // packed bits, as sent
        /// <summary>0.8.1 Halo Wars fog: packed bits of every hex seen this session (the union of all visibility updates).
        /// The whole map is known from the start; this tells ground seen before (last-known state) from never-seen ground
        /// (match-start state). Cleared on a world reset.</summary>
        public byte[] Seen = Array.Empty<byte>();
        public bool IsSeen(int i) => (Seen[i >> 3] & (1 << (i & 7))) != 0;
        public byte[] Urban = Array.Empty<byte>();     // packed bits, as sent

        /// <summary>Increments whenever heights change (anything sampling the ground re-samples).</summary>
        public int GeometryRevision { get; private set; }
        public int VisibilityRevision { get; private set; }
        public int RoadRevision { get; private set; }
        /// <summary>Increments on a welcome or reset, even when the same match is rejoined.</summary>
        public int Epoch { get; private set; }

        readonly List<GCHandle> pins = new List<GCHandle>();
        TerrainView view;

        public TerrainView View => view;
        public bool Ready => Grid != null;

        public void Reset(int width, int height, bool wraps)
        {
            if (Grid == null || Grid.W != width || Grid.H != height || Grid.Wrap != wraps)
            {
                Unpin();
                Grid = new HexGrid(width, height, wraps);
                int n = Grid.N;
                Geo = new byte[n * GeoStride];
                Known = new byte[n];
                Biome = new byte[n];
                Dense = new byte[n];
                Rocks = new float[n * TerrainView.RockSlots * 4];   // fb/citywalls
                GeoFlags = new byte[n];
                Height = new float[n];
                Water = new float[n];
                waterBefore = new float[n]; heightBefore = new float[n];
                Impacts = new float[n * 24]; ImpactCounts = new byte[n];
                TrenchGeometry = new float[n * 4];
                GeometryStamp = new int[n];
                PadGeometry = new float[n * TerrainView.PadSlots * 4];
                HardIndex = new int[n * 2]; HardData = new float[HardCapacity * TerrainView.HardStride];   // fb/groundfix
                Terrain = new byte[n];
                Owner = new int[n];
                Road = new int[n];
                TileFlags = new int[n];
                Resource = new byte[n];
                ServerColor = new uint[n];
                Visible = new byte[(n + 7) / 8];
                Seen = new byte[(n + 7) / 8];
                Urban = new byte[(n + 7) / 8];
                Pin();
            }
            else
            {
                Array.Clear(Geo, 0, Geo.Length); Array.Clear(Known, 0, Known.Length);
                Array.Clear(Biome, 0, Biome.Length); Array.Clear(GeoFlags, 0, GeoFlags.Length);
                Array.Clear(Height, 0, Height.Length); Array.Clear(Terrain, 0, Terrain.Length);
                Array.Clear(Road, 0, Road.Length); Array.Clear(TileFlags, 0, TileFlags.Length); damagedBridges.Clear();
                Array.Clear(Resource, 0, Resource.Length); Array.Clear(ServerColor, 0, ServerColor.Length);
                Array.Clear(Visible, 0, Visible.Length); Array.Clear(Seen, 0, Seen.Length); Array.Clear(Urban, 0, Urban.Length);
                Array.Clear(Impacts, 0, Impacts.Length); Array.Clear(ImpactCounts, 0, ImpactCounts.Length);
                Array.Clear(TrenchGeometry, 0, TrenchGeometry.Length);
                Array.Clear(GeometryStamp, 0, GeometryStamp.Length);
                Array.Clear(PadGeometry, 0, PadGeometry.Length);
                Array.Clear(HardIndex, 0, HardIndex.Length);   // fb/groundfix
                Array.Clear(Rocks, 0, Rocks.Length); view.ServerRocks = 0;   // fb/citywalls
            }
            impactTiles.Clear();
            padTiles.Clear();
            trenchTiles.Clear();
            hardTiles.Clear(); HardSiteKey.Clear();   // fb/groundfix
            for (int i = 0; i < Owner.Length; i++) Owner[i] = -1;
            for (int i = 0; i < Water.Length; i++) Water[i] = TerrainView.NoWater;
            ChunksW = (Grid.W + ChunkSize - 1) / ChunkSize;
            ChunksH = (Grid.H + ChunkSize - 1) / ChunkSize;
            Epoch++; GeometryRevision++; VisibilityRevision++; RoadRevision++; LayoutRevision++;
        }

        void Pin()
        {
            view = new TerrainView
            {
                W = Grid.W, H = Grid.H, Wrap = Grid.Wrap ? 1 : 0, Period = Grid.Period,
                Height = (float*)PinArray(Height), Water = (float*)PinArray(Water),
                Known = (byte*)PinArray(Known), GeoFlags = (byte*)PinArray(GeoFlags),
                Biome = (byte*)PinArray(Biome), Nb = (int*)PinArray(Grid.Nb),
                Impacts = (float*)PinArray(Impacts), ImpactCounts = (byte*)PinArray(ImpactCounts),
                Trenches = (float*)PinArray(TrenchGeometry),
                Pads = (float*)PinArray(PadGeometry),
                Rocks = (float*)PinArray(Rocks),   // fb/citywalls
                HardIndex = (int*)PinArray(HardIndex), HardData = (float*)PinArray(HardData),   // fb/groundfix
            };
            GeoPtr = (byte*)PinArray(Geo);
            DensePtr = (byte*)PinArray(Dense);
            // ridge-noise cache for main-thread height queries (pure function of position: never stale)
            ridgeCache = new float[Grid.N * 42];
            ridgeFilled = new byte[Grid.N];
            view.RidgeCache = (float*)PinArray(ridgeCache);
            view.RidgeFilled = (byte*)PinArray(ridgeFilled);
        }

        float[] ridgeCache;
        byte[] ridgeFilled;

        /// <summary>The pinned raw geo bytes (6 per hex), for jobs that need flow and deposit data.</summary>
        public byte* GeoPtr { get; private set; }

        IntPtr PinArray(Array a)
        {
            var h = GCHandle.Alloc(a, GCHandleType.Pinned);
            pins.Add(h);
            return h.AddrOfPinnedObject();
        }

        void Unpin()
        {
            foreach (var h in pins) if (h.IsAllocated) h.Free();
            pins.Clear();
            view = default;
        }

        public void Dispose() => Unpin();

        public int ChunkOf(int i)
        {
            int q = i % Grid.W, r = i / Grid.W;
            return (r / ChunkSize) * ChunksW + q / ChunkSize;
        }

        public void ApplyTrenches(TrenchRecord[] records, Action beforeChange, HashSet<int> chunks, HashSet<int> cells)
        {
            if (!Ready) return;
            var next = new Dictionary<int, TrenchRecord>();
            foreach (var r in records) if (r.HasPosition && r.Tile >= 0 && r.Tile < Grid.N && r.Progress > 0) next[r.Tile] = r;
            // Which neighbouring nodes each dug node is joined to (TrenchNetwork.Linked, the rule TrenchRenderer draws
            // links by), so troops, the works' footprint and its scar follow the drawn line and stop where it stops
            // (TerrainView.TrenchNearest).
            var links = new Dictionary<int, int>();
            foreach (var kv in next)
            {
                var r = kv.Value; int mask = 0;
                for (int d = 0; d < 6; d++)
                {
                    int nb = Grid.Nb[kv.Key * 6 + d];
                    if (nb < 0 || !next.TryGetValue(nb, out var o) || o.Owner != r.Owner) continue;
                    float lx = Grid.DxWrap(r.X, o.X), lz = o.Z - r.Z, len = (float)Math.Sqrt(lx * lx + lz * lz);
                    if (TrenchNetwork.Linked(r, o, d, len)) mask |= 1 << d;
                }
                links[kv.Key] = mask;
            }
            var candidates = new HashSet<int>(trenchTiles); candidates.UnionWith(next.Keys);
            bool changed = false;
            foreach (int tile in candidates)
            {
                next.TryGetValue(tile, out var r);
                float x = r.HasPosition ? Grid.DxWrap(Grid.CenterX(tile), r.X) : 0, z = r.HasPosition ? r.Z - Grid.CenterZ(tile) : 0;
                float depth = r.HasPosition ? (float)Math.Ceiling(r.Progress / 25f) * .013f : 0;
                int i = tile * 4;
                links.TryGetValue(tile, out int linkMask);
                float facing = r.HasPosition ? TerrainView.EncodeTrenchFacing(r.Facing, linkMask) : 0;
                if (TrenchGeometry[i] == x && TrenchGeometry[i + 1] == z && TrenchGeometry[i + 2] == facing && TrenchGeometry[i + 3] == depth) continue;
                if (!changed) { beforeChange?.Invoke(); changed = true; }
                TrenchGeometry[i] = x; TrenchGeometry[i + 1] = z; TrenchGeometry[i + 2] = facing; TrenchGeometry[i + 3] = depth;
                GeometryStamp[tile] = GeometryRevision + 1;
                chunks.Add(ChunkOf(tile)); cells.Add(ChunkOf(tile));
                for (int d = 0; d < 6; d++) { int n = Grid.Nb[tile * 6 + d]; if (n >= 0) { chunks.Add(ChunkOf(n)); cells.Add(ChunkOf(n)); } }
            }
            trenchTiles.Clear(); trenchTiles.UnionWith(next.Keys);
            if (changed) GeometryRevision++;
        }

        /// <summary>A building's footprint for <see cref="ApplyPads"/>: centre and radius (map units).</summary>
        public struct PadSource { public float X, Z, Radius; }

        readonly Dictionary<int, List<float>> padNext = new Dictionary<int, List<float>>();
        readonly HashSet<int> padCandidates = new HashSet<int>();
        readonly float[] padValues = new float[TerrainView.PadSlots * 4];

        /// <summary>
        /// Building pads (2026-11-20): every building on sloping ground levels the terrain under its footprint to the
        /// natural ground height at its centre (where it is drawn), easing back over TerrainView.PadBlend. Buildings on
        /// level ground (within ~1 cm round the footprint) get none, so flat bases keep their coarse mesh. Rewritten from
        /// the whole building list; the chunks and render cells of every hex whose pads changed are marked dirty.
        /// </summary>
        public void ApplyPads(List<PadSource> sources, Action beforeChange, HashSet<int> chunks, HashSet<int> cells)
        {
            if (!Ready || PadGeometry.Length == 0) return;
            var bare = view; bare.Pads = null;   // the natural ground (pads never stack on themselves)
            foreach (var l in padNext.Values) l.Clear();
            var next = padNext;
            const int Stride = TerrainView.PadSlots * 4;
            foreach (var p in sources)
            {
                int tile = Grid.TileAt(p.X, p.Z);
                if (tile < 0 || Known[tile] == 0 || p.Radius <= 0) continue;
                float h = bare.GroundHeight(p.X, p.Z), dev = 0;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * (float)Math.PI / 4f;
                    dev = Math.Max(dev, Math.Abs(bare.GroundHeight(p.X + (float)Math.Cos(a) * p.Radius, p.Z + (float)Math.Sin(a) * p.Radius) - h));
                }
                if (dev < .012f) continue;
                float reach = p.Radius + TerrainView.PadBlend + 1f;
                for (int c = -1; c < 6; c++)
                {
                    int n = c < 0 ? tile : Grid.Nb[tile * 6 + c];
                    if (n < 0 || Known[n] == 0) continue;
                    float lx = Grid.DxWrap(Grid.CenterX(n), p.X), lz = p.Z - Grid.CenterZ(n);
                    if (lx * lx + lz * lz >= reach * reach) continue;
                    if (!next.TryGetValue(n, out var list)) next[n] = list = new List<float>(Stride);
                    if (list.Count >= Stride) continue;
                    list.Add(lx); list.Add(lz); list.Add(p.Radius); list.Add(h);
                }
            }
            bool changed = false;
            var candidates = padCandidates; candidates.Clear(); candidates.UnionWith(padTiles);
            foreach (var kv in next) if (kv.Value.Count > 0) candidates.Add(kv.Key);
            padTiles.Clear();
            foreach (int tile in candidates)
            {
                Array.Clear(padValues, 0, Stride);
                if (next.TryGetValue(tile, out var list) && list.Count > 0) { list.CopyTo(padValues); padTiles.Add(tile); }
                int offset = tile * Stride;
                bool same = true;
                for (int k = 0; k < Stride && same; k++) same = PadGeometry[offset + k] == padValues[k];
                if (same) continue;
                if (!changed) { beforeChange?.Invoke(); changed = true; }
                Array.Copy(padValues, 0, PadGeometry, offset, Stride);
                GeometryStamp[tile] = GeometryRevision + 1;
                chunks.Add(ChunkOf(tile)); cells.Add(ChunkOf(tile));
            }
            if (changed) GeometryRevision++;
        }

        /// <summary>fb/groundfix: a hard-ground shape for <see cref="ApplyHardGround"/>: a capsule a to b of half-width Half (map units), of site Site.</summary>
        public struct HardShape { public int Site; public float Ax, Az, Bx, Bz, Half; }

        readonly Dictionary<int, List<float>> hardNext = new Dictionary<int, List<float>>();
        readonly Stack<List<float>> hardLists = new Stack<List<float>>();
        readonly HashSet<int> hardCandidates = new HashSet<int>();
        readonly HashSet<int> hardReach = new HashSet<int>();

        /// <summary>
        /// fb/groundfix (2026-12-29): the hard ground (TerrainView.HardIndex), rewritten from the whole shape list: every hex a shape
        /// reaches (with the blend) holds it, local to its centre. Only hexes whose records changed AND that carry a crater near
        /// (their ground actually changes) are marked dirty; <see cref="HardSiteKey"/> gets each site's hash of its shapes.
        /// Shapes past <see cref="HardCapacity"/> records are dropped.
        /// </summary>
        public void ApplyHardGround(List<HardShape> shapes, Action beforeChange, HashSet<int> chunks, HashSet<int> cells)
        {
            if (!Ready || HardIndex.Length == 0) return;
            foreach (var l in hardNext.Values) { l.Clear(); hardLists.Push(l); }
            hardNext.Clear();
            HardSiteKey.Clear();
            const int S = TerrainView.HardStride;
            int total = 0;
            foreach (var sh in shapes)
            {
                unchecked
                {
                    HardSiteKey.TryGetValue(sh.Site, out long key);
                    key = key * 31 + (long)Math.Round(sh.Ax * 1000); key = key * 31 + (long)Math.Round(sh.Az * 1000);
                    key = key * 31 + (long)Math.Round(sh.Bx * 1000); key = key * 31 + (long)Math.Round(sh.Bz * 1000);
                    key = key * 31 + (long)Math.Round(sh.Half * 1000) + 1;
                    HardSiteKey[sh.Site] = key;
                }
                float bx = sh.Ax + Grid.DxWrap(sh.Ax, sh.Bx), reach = sh.Half + TerrainView.HardBlend + 1.02f;
                // every hex whose centre lies within reach of the capsule (sampled finer than a hex's inradius)
                hardReach.Clear();
                float x0 = Math.Min(sh.Ax, bx) - reach, x1 = Math.Max(sh.Ax, bx) + reach, z0 = Math.Min(sh.Az, sh.Bz) - reach, z1 = Math.Max(sh.Az, sh.Bz) + reach;
                for (float z = z0; z <= z1 + .3f; z += .6f)
                    for (float x = x0; x <= x1 + .3f; x += .6f)
                    {
                        int t = Grid.TileAt(Grid.BaseX(x), z);
                        if (t >= 0) hardReach.Add(t);
                    }
                foreach (int t in hardReach)
                {
                    float lax = Grid.DxWrap(Grid.CenterX(t), sh.Ax), laz = sh.Az - Grid.CenterZ(t);
                    float lbx = lax + (bx - sh.Ax), lbz = sh.Bz - Grid.CenterZ(t);
                    float ux = lbx - lax, uz = lbz - laz, len2 = ux * ux + uz * uz;
                    float u = len2 > 1e-8f ? Math.Max(0f, Math.Min(1f, -(lax * ux + laz * uz) / len2)) : 0f;
                    float qx = lax + ux * u, qz = laz + uz * u;
                    if (qx * qx + qz * qz > reach * reach || total >= HardCapacity) continue;
                    if (!hardNext.TryGetValue(t, out var list)) hardNext[t] = list = hardLists.Count > 0 ? hardLists.Pop() : new List<float>(S * 4);
                    list.Add(lax); list.Add(laz); list.Add(lbx); list.Add(lbz); list.Add(sh.Half);
                    total++;
                }
            }
            // which hexes change (their records differ) and need re-meshing (a crater near)
            bool changed = false, differs = false;
            var candidates = hardCandidates; candidates.Clear(); candidates.UnionWith(hardTiles); candidates.UnionWith(hardNext.Keys);
            foreach (int t in candidates)
            {
                hardNext.TryGetValue(t, out var list);
                int count = list == null ? 0 : list.Count / S, oldCount = HardIndex[t * 2 + 1], o = HardIndex[t * 2] * S;
                bool same = count == oldCount;
                for (int k = 0; k < count * S && same; k++) same = HardData[o + k] == list[k];
                if (same) continue;
                differs = true;
                bool craterNear = ImpactCounts[t] != 0;
                for (int d = 0; d < 6 && !craterNear; d++) { int n = Grid.Nb[t * 6 + d]; craterNear = n >= 0 && ImpactCounts[n] != 0; }
                if (!craterNear) continue;
                if (!changed) { beforeChange?.Invoke(); changed = true; }
                GeometryStamp[t] = GeometryRevision + 1;
                chunks.Add(ChunkOf(t)); cells.Add(ChunkOf(t));
            }
            if (!differs) return;
            if (!changed) beforeChange?.Invoke();   // the pool is rewritten in place below
            // rewrite the pool: tiles in index order
            foreach (int t in hardTiles) { HardIndex[t * 2] = 0; HardIndex[t * 2 + 1] = 0; }
            hardTiles.Clear();
            int at = 0;
            foreach (var kv in hardNext)
            {
                var list = kv.Value; int count = list.Count / S;
                if (count == 0) continue;
                HardIndex[kv.Key * 2] = at; HardIndex[kv.Key * 2 + 1] = count;
                list.CopyTo(HardData, at * S);
                at += count;
                hardTiles.Add(kv.Key);
            }
            if (changed) GeometryRevision++;
        }

        // ApplyImpacts scratch (reused: this runs on every econ frame and allocated per tile before)
        readonly Dictionary<int, List<ImpactRecord>> impactNext = new Dictionary<int, List<ImpactRecord>>();
        readonly Stack<List<ImpactRecord>> impactLists = new Stack<List<ImpactRecord>>();
        readonly HashSet<int> impactCandidates = new HashSet<int>();
        readonly float[] impactValues = new float[24];

        public void ApplyImpacts(ImpactRecord[] records, Action beforeChange, HashSet<int> chunks, HashSet<int> cells)
        {
            if (!Ready) return;
            var next = impactNext;
            foreach (var l in next.Values) { l.Clear(); impactLists.Push(l); }
            next.Clear();
            foreach (var r in records)
            {
                if (r.Tile < 0 || r.Tile >= Grid.N) continue;
                if (!next.TryGetValue(r.Tile, out var list)) next[r.Tile] = list = impactLists.Count > 0 ? impactLists.Pop() : new List<ImpactRecord>(6);
                if (list.Count < 6) list.Add(r);
            }
            var candidates = impactCandidates; candidates.Clear(); candidates.UnionWith(impactTiles); candidates.UnionWith(next.Keys);
            bool changed = false;
            var values = impactValues;
            foreach (int tile in candidates)
            {
                next.TryGetValue(tile, out var list);
                int count = list?.Count ?? 0, offset = tile * 24;
                Array.Clear(values, 0, 24);
                for (int k = 0; k < count; k++)
                {
                    var r = list[k];
                    float power = r.Class == "strategic" ? 1f : r.Class == "bomb" || r.Class == "missile" ? .72f : r.Class == "mortar" ? .28f : .47f;
                    values[k * 4] = r.X; values[k * 4 + 1] = r.Z;
                    float radius = .15f + power * .35f + r.Severity * .08f;
                    // the bowl fills in as the server heals it (Heal steps every 30 s map-wide, so this re-meshes
                    // a cratered chunk at most that often); the radius stays put so the crater does not creep
                    values[k * 4 + 2] = radius;
                    values[k * 4 + 3] = radius * TerrainView.ImpactDepthPerRadius * Math.Max(0f, Math.Min(1f, r.Heal));
                }
                bool same = ImpactCounts[tile] == count;
                for (int k = 0; k < 24 && same; k++) same = Impacts[offset + k] == values[k];
                if (same) continue;
                if (!changed) { beforeChange?.Invoke(); changed = true; }
                ImpactCounts[tile] = (byte)count;
                GeometryStamp[tile] = GeometryRevision + 1;
                Array.Copy(values, 0, Impacts, offset, 24);
                chunks.Add(ChunkOf(tile)); cells.Add(ChunkOf(tile));
                for (int d = 0; d < 6; d++) { int n = Grid.Nb[tile * 6 + d]; if (n >= 0) { chunks.Add(ChunkOf(n)); cells.Add(ChunkOf(n)); } }
            }
            impactTiles.Clear(); impactTiles.UnionWith(next.Keys);
            if (changed) GeometryRevision++;
        }

        /// <summary>fb/lateperf: the hexes whose geometry changed after revision <paramref name="revision"/> (see <see cref="GeometryStamp"/>).</summary>
        public void GeometryChangedSince(int revision, List<int> tiles)
        {
            tiles.Clear();
            var s = GeometryStamp;
            for (int i = 0; i < s.Length; i++) if (s[i] > revision) tiles.Add(i);
        }

        public float Elevation(int i) => Geo[i * GeoStride] / 127.5f - 1f;
        public int Deposit(int i) => Geo[i * GeoStride + 4] & 15;
        public int FlowBucket(int i) => Geo[i * GeoStride + 4] >> 4;
        // geo byte 5 (GEO_VERSION 2): low 3 bits river flow dir + 1 (0 = none); the high bits are 0 (they carried the map
        // cover features, removed 2026-12-13)
        public int FlowDir(int i) => (Geo[i * GeoStride + 5] & 7) - 1;
        /// <summary>
        /// fb/infra: a deep river (geo byte 5 bit 3, server RIVER_CLASS.deepFlow): vehicles need a bridge that carries them,
        /// infantry swim it slowly. Any other river hex is a shallow ford every unit crosses.
        /// </summary>
        public bool IsDeepRiver(int i) => (GeoFlags[i] & 1) != 0 && (Geo[i * GeoStride + 5] & 8) != 0;
        public bool IsLake(int i) => (GeoFlags[i] & 2) != 0;
        public bool IsRiver(int i) => (GeoFlags[i] & 1) != 0;
        public bool IsSea(int i) => Biome[i] <= 1 && (GeoFlags[i] & 2) == 0;
        public bool IsVisible(int i) => (Visible[i >> 3] & (1 << (i & 7))) != 0;
        public bool IsUrban(int i) => (Urban[i >> 3] & (1 << (i & 7))) != 0;

        /// <summary>World height of hex i from its quantized elevation (WorldState.gd _tile_height).</summary>
        public static float TileHeightFromGeo(byte elevByte, byte biome, byte flags)
        {
            float e = elevByte / 127.5f - 1f;
            bool lake = (flags & 2) != 0, river = (flags & 1) != 0;
            bool sea = biome <= 1 && !lake;
            if (sea) return Math.Min(e, -0.03f) * SeaScale;
            float relief = Math.Max(e - 0.32f, 0f);
            float y = Math.Max(e, 0f) * LandScale + relief * relief * 6f + 0.05f;
            if (lake) y -= LakeDepth;
            else if (river) y -= RiverDepth;
            return y;
        }

        /// <summary>
        /// Apply terrain geometry. Returns the chunks whose meshes must be rebuilt: a hex's shape changes
        /// its neighbours' corners, so neighbouring chunks are included.
        /// </summary>
        public HashSet<int> ApplyGeo(GeoMessage m, bool keepExisting = false)
        {
            var touched = new HashSet<int>();
            if (!Ready) return touched;
            bool watchBasins = ActionLandscape && (!m.Full || keepExisting);
            if (watchBasins) { Array.Copy(Water, waterBefore, Water.Length); Array.Copy(Height, heightBefore, Height.Length); }
            int cs = m.ChunkSize > 0 ? m.ChunkSize : ChunkSize;
            int stride = m.Stride > 0 ? m.Stride : GeoStride;
            if (m.Full && !keepExisting)
            {
                Array.Clear(Known, 0, Known.Length);
                Array.Clear(Height, 0, Height.Length);
                for (int c = 0; c < ChunksW * ChunksH; c++) touched.Add(c);
                for (int t = 0; t < GeometryStamp.Length; t++) GeometryStamp[t] = GeometryRevision + 1;
            }
            int w = Grid.W;
            bool heightChanged = m.Full && !keepExisting;
            foreach (var chunk in m.Chunks)
            {
                int k = 0;
                for (int cell = 0; cell < cs * cs; cell++)
                {
                    if ((chunk.Mask[cell >> 3] & (1 << (cell & 7))) == 0) continue;
                    int q = chunk.Cx * cs + cell % cs;
                    int r = chunk.Cy * cs + cell / cs;
                    int i = r * w + q;
                    if (q >= w || r >= Grid.H || k * stride + GeoStride > chunk.Data.Length) { k++; continue; }
                    if (keepExisting && Known[i] != 0)
                    {
                        // a re-send after a reconnect: skip hexes that are exactly as we have them
                        bool same = true;
                        for (int b = 0; b < GeoStride && same; b++) same = Geo[i * GeoStride + b] == chunk.Data[k * stride + b];
                        if (same) { k++; continue; }
                    }
                    for (int b = 0; b < GeoStride; b++) Geo[i * GeoStride + b] = chunk.Data[k * stride + b];
                    Biome[i] = Geo[i * GeoStride + 1];
                    GeoFlags[i] = Geo[i * GeoStride + 3];
                    float y = TileHeightFromGeo(Geo[i * GeoStride], Biome[i], GeoFlags[i]);
                    if (Known[i] == 0 || Height[i] != y) heightChanged = true;
                    Height[i] = y;
                    Known[i] = 1;
                    GeometryStamp[i] = GeometryRevision + 1;
                    k++;
                    touched.Add(ChunkOf(i));
                    for (int d = 0; d < 6; d++)
                    {
                        int nb = Grid.Nb[i * 6 + d];
                        if (nb < 0) continue;
                        touched.Add(ChunkOf(nb));
                        // shoreline (2026-12-22): the drawn coast blends over two rings (TerrainView.CoastField)
                        int nb2 = Grid.Nb[nb * 6 + d];
                        if (nb2 >= 0) touched.Add(ChunkOf(nb2));
                    }
                }
            }
            RecomputeWater();
            if (watchBasins) for (int tile = 0; tile < Grid.N; tile++)
            {
                if (Known[tile] == 0 || Water[tile] == waterBefore[tile] && Height[tile] == heightBefore[tile]) continue;
                // Discovering an upstream part of a lake can change its common level.
                // Refresh existing banks too, so an old water mesh cannot leave a seam.
                heightChanged = true; touched.Add(ChunkOf(tile));
                GeometryStamp[tile] = GeometryRevision + 1;
                for (int d = 0; d < 6; d++) { int n = Grid.Nb[tile * 6 + d]; if (n >= 0) touched.Add(ChunkOf(n)); }
            }
            // without the basin watch a lake's shared level may move anywhere along it: stamp every lake hex
            else if (heightChanged) for (int tile = 0; tile < Grid.N; tile++) if (Known[tile] != 0 && IsLake(tile)) GeometryStamp[tile] = GeometryRevision + 1;
            if (heightChanged) GeometryRevision++;
            return touched;
        }

        /// <summary>Standing water: sea level 0; a lake's surface is shared by its connected hexes.</summary>
        public void RecomputeWater()
        {
            int n = Grid.N;
            for (int i = 0; i < n; i++) Water[i] = Known[i] != 0 && IsSea(i) ? 0f : TerrainView.NoWater;
            var queue = new List<int>();
            var visited = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (visited[i] || Known[i] == 0 || !IsLake(i)) continue;
                queue.Clear(); queue.Add(i); visited[i] = true;
                float level = float.NegativeInfinity;
                for (int cursor = 0; cursor < queue.Count; cursor++)
                {
                    int t = queue[cursor];
                    float rawBed = TileHeightFromGeo(Geo[t * GeoStride], Biome[t], GeoFlags[t]);
                    level = Math.Max(level, rawBed + LakeDepth * .8f);
                    for (int d = 0; d < 6; d++)
                    {
                        int nb = Grid.Nb[t * 6 + d];
                        if (nb >= 0 && !visited[nb] && Known[nb] != 0 && IsLake(nb)) { visited[nb] = true; queue.Add(nb); }
                    }
                }
                if (ActionLandscape)
                {
                    float bank = float.PositiveInfinity;
                    foreach (int t in queue) for (int d = 0; d < 6; d++)
                    {
                        int n2 = Grid.Nb[t * 6 + d];
                        if (n2 >= 0 && Known[n2] != 0 && !IsLake(n2)) bank = Math.Min(bank, Height[n2] - .025f);
                    }
                    level = Math.Min(level, bank);
                    // The marked lake is impassable in the simulation. Give its basin one
                    // coherent water plane and a bed below it, without drowning dry parcels.
                    foreach (int t in queue)
                        Height[t] = Math.Min(TileHeightFromGeo(Geo[t * GeoStride], Biome[t], GeoFlags[t]), level - LakeDepth);
                }
                foreach (int t in queue) Water[t] = level;
            }
        }

        /// <summary>
        /// Apply tile records. Fills the changed tile list, adds the render cells a road change touches
        /// (the hex and its neighbours, which share its streets) and returns whether any road changed.
        /// </summary>
        public bool ApplyTiles(TileRecord[] tiles, List<int> changed, HashSet<int> roadCells = null)
        {
            bool roads = false;
            foreach (var t in tiles)
            {
                int i = t.Index;
                if (i < 0 || i >= Grid.N) continue;
                Terrain[i] = (byte)t.Terrain;
                Resource[i] = (byte)t.Resource;
                if (Road[i] != t.Roads)
                {
                    roads = true;
                    if (roadCells != null) TouchAround(i, roadCells);
                }
                Road[i] = t.Roads;
                TileFlags[i] = t.Flags;
                Owner[i] = t.Owner;
                ServerColor[i] = (uint)t.Color;
                changed?.Add(i);
            }
            if (roads) RoadRevision++;
            return roads;
        }

        public void ApplyVisibility(byte[] bits)
        {
            if (bits == null || bits.Length != Visible.Length) return;
            Buffer.BlockCopy(bits, 0, Visible, 0, bits.Length);
            for (int k = 0; k < bits.Length; k++) Seen[k] |= bits[k];   // 0.8.1 Halo Wars fog: ground seen at least once
            VisibilityRevision++;
        }

        /// <summary>Apply district bits; the render cells of every changed hex (and its neighbours) go into <paramref name="cells"/>.</summary>
        public void ApplyUrban(byte[] bits, HashSet<int> cells = null)
        {
            if (bits == null || bits.Length != Urban.Length) return;
            if (!ReferenceEquals(bits, Urban))
            {
                bool any = false;
                for (int k = 0; k < bits.Length; k++)
                {
                    int diff = bits[k] ^ Urban[k];
                    if (diff == 0) continue;
                    any = true;
                    if (cells != null)
                        for (int b = 0; b < 8; b++)
                            if ((diff & (1 << b)) != 0 && k * 8 + b < Grid.N) TouchAround(k * 8 + b, cells);
                }
                if (!any) return;
                Buffer.BlockCopy(bits, 0, Urban, 0, bits.Length);
            }
            UrbanRevision++;
        }

        void TouchAround(int i, HashSet<int> cells)
        {
            cells.Add(ChunkOf(i));
            for (int d = 0; d < 6; d++) { int nb = Grid.Nb[i * 6 + d]; if (nb >= 0) cells.Add(ChunkOf(nb)); }
        }

        public int UrbanRevision { get; private set; }

        /// <summary>Increments when the whole street layout must be redrawn (a reset, or a locally composed scene).</summary>
        public int LayoutRevision { get; private set; }

        /// <summary>For locally composed scenes (stress test, intro) that write road bits directly.</summary>
        public void MarkRoadsChanged() { RoadRevision++; LayoutRevision++; }

        /// <summary>Road type on edge d of hex i (0 none; server roads.js edge.type), packed 4 bits per edge.</summary>
        public int RoadClass(int i, int d) => (Road[i] >> (d * 4)) & 7;
        /// <summary>Whether the road on edge d of hex i is destroyed (condition 0).</summary>
        public bool RoadBroken(int i, int d) => ((Road[i] >> (d * 4)) & 8) != 0;
        /// <summary>fb/infra: the bridge type of hex i's bridge edges (server roads.js packTile bits 24-25): 1 pontoon
        /// footbridge, 2 timber trestle, 3 steel girder, 0 an automatic road's bridge (drawn as before).</summary>
        public int BridgeKind(int i) => (Road[i] >> 24) & 3;

        // roads art 2026-12-13: bridge condition for the bridge art. The tile records carry only 'destroyed' (RoadBroken);
        // the econ snapshot's `bridges` list ([a, b, type, cond] per visible bridge edge) says which are damaged (cond
        // below 50: slow, still usable), and CityRenderer draws those spans with their damaged models.
        readonly HashSet<long> damagedBridges = new HashSet<long>();
        readonly HashSet<long> bridgeScratch = new HashSet<long>();
        static long EdgeKey(int a, int b) => a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;

        /// <summary>Whether the bridge edge between hexes a and b is damaged (condition 1..49).</summary>
        public bool BridgeDamaged(int a, int b) => a >= 0 && b >= 0 && damagedBridges.Count > 0 && damagedBridges.Contains(EdgeKey(a, b));

        /// <summary>Apply the damaged bridge edges (flattened a, b pairs); touches the cells of every edge that changed.</summary>
        public void ApplyBridges(int[] damaged, HashSet<int> cells)
        {
            bridgeScratch.Clear();
            for (int k = 0; k + 1 < damaged.Length; k += 2)
                if (damaged[k] >= 0 && damaged[k] < Grid.N && damaged[k + 1] >= 0 && damaged[k + 1] < Grid.N) bridgeScratch.Add(EdgeKey(damaged[k], damaged[k + 1]));
            if (bridgeScratch.SetEquals(damagedBridges)) return;
            foreach (long e in damagedBridges) if (!bridgeScratch.Contains(e)) TouchEdge(e, cells);
            foreach (long e in bridgeScratch) if (!damagedBridges.Contains(e)) TouchEdge(e, cells);
            damagedBridges.Clear(); damagedBridges.UnionWith(bridgeScratch);
            RoadRevision++;
        }

        void TouchEdge(long e, HashSet<int> cells)
        {
            if (cells == null) return;
            TouchAround((int)(e >> 32), cells); TouchAround((int)(e & 0xffffffff), cells);
        }

        public float GroundHeight(float x, float z) => view.GroundHeight(x, z);
    }
}
