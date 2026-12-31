using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// Chunked terrain. Only dirty chunks are rebuilt (new geometry, or a change to where trees may
    /// grow), nearest the camera first, by a bounded number of Burst jobs that run across frames;
    /// the main thread never waits for a mesh. Each visible chunk is drawn at the wrap images the
    /// camera sees, with a coarse LOD at distance and trees only where they can be told apart.
    /// </summary>
    public sealed unsafe partial class TerrainRenderer : System.IDisposable
    {
        sealed class Chunk
        {
            public Mesh Hi, Lo, Water;
            public Bounds Bounds;
            public bool HasMesh, Dirty, Building, HasWater;
            public int GrassSerial;   // fb/grassgpu: ChunksBuilt when this chunk last finished (the grass map redraws for its own square only)
            public float OriginX;
            public InstanceBatch TreesA, TreesB, Grass, Understory;
            public InstanceBatch TreesC, TreesD;   // oak, poplar (art round 2; empty when not authored)
            public InstanceBatch Rocks;            // R13: boulders (foliage lane 2026-12-22: tools/blender/build_rocks.py RockBoulder)
            public InstanceBatch Outcrops, Scree;  // foliage lane: stratified bedrock outcrops and the scree spilled below them
            public bool Birch;                     // foliage lane: TreesA draws the birch (boreal maps) instead of the broadleaf
            public int ShrubKind = -1;             // 2026-12-19: which shrub the Understory batch draws (ShrubMeshes)
            public InstanceBatch Floor;            // foliage round 2: forest-floor fern clumps (F2_ShrubFern; null without foliage2)
        }

        sealed class Pending
        {
            public int Chunk;
            public JobHandle Handle;
            public Mesh.MeshDataArray Meshes;
            public NativeArray<byte> Blocked;
            public NativeArray<ushort> Growth;   // R1/R15/R52 burnt and felled ground (TerrainRenderer.Growth)
            public NativeArray<uint> TreeScars;
            public NativeArray<ulong> GrassScars;
            public NativeArray<InstanceData> TreesA, TreesB, Grass, Understory, TreesC, TreesD;
            public NativeArray<InstanceData> Floor;   // foliage round 2
            public NativeArray<int> Counts;
            public NativeArray<float> Bounds;
            public NativeArray<InstanceData> Rocks;   // R13
            public NativeArray<Unity.Mathematics.float3> Clearings;   // fixall: tree-free discs (TerrainRenderer.SetClearings)
            public ForestDriveArrays ForestDrive;   // fb/forestdrive (TerrainRenderer.ForestDrive.cs)
        }

        readonly WorldModel world;
        Chunk[] chunks = new Chunk[0];
        readonly List<Pending> pending = new List<Pending>();
        readonly List<int> order = new List<int>();
        readonly Mesh[] applyTargets = new Mesh[3];
        System.Comparison<int> sortByDistance;
        Vector3 sortCamera;
        float sortPeriod;
        public byte[] Blocked = new byte[0];   // per tile: towns, buildings and roads keep trees away
        public int MaxJobs = 6;
        public float LodDistance = 70f, TreeDistance = 110f, TreeShadowDistance = 36f;   // 2026-12-19 perf: shadow band 45 -> 36
        /// <summary>Tree LOD bands (distance from the camera to the chunk): authored mesh, Blender low LOD, distant silhouette, single-crown speck.</summary>
        public float TreeLoDistance = 13f, TreeFarDistance = 36f, TreeSpeckDistance = 150f;   // 2026-12-19 perf (denser world-gen funded here): were 18 / 55
        // GPU LODs of the near band (eye distance; updated each Draw from the bands above): Lo, then the cross-card _lod2
        readonly float[] treeLodDistances = { 13f, 36f };

        // Art round 2 species (tools/blender/build_trees.py): oak and poplar, each with Lo and a cross-card _lod2; null when not authored
        static Mesh oak, oakLo, oakFar, poplar, poplarLo, poplarFar;
        // foliage lane (2026-12-22): the birch, the broadleaf of boreal maps (TreesA there)
        static Mesh birch, birchLo, birchFar;
        static bool speciesLoaded;
        static int SpeciesMask()
        {
            if (!speciesLoaded)
            {
                speciesLoaded = true;
                oak = ModelLibrary.Get("TreeOak"); oakLo = ModelLibrary.GetLod("TreeOak", 1); oakFar = ModelLibrary.GetLod("TreeOak", 2);
                poplar = ModelLibrary.Get("TreePoplar"); poplarLo = ModelLibrary.GetLod("TreePoplar", 1); poplarFar = ModelLibrary.GetLod("TreePoplar", 2);
                birch = ModelLibrary.Get("TreeBirch"); birchLo = ModelLibrary.GetLod("TreeBirch", 1); birchFar = ModelLibrary.GetLod("TreeBirch", 2);
            }
            return (oak != null ? 1 : 0) | (poplar != null ? 2 : 0);
        }
        public float TreeDensity = 1f;
        /// <summary>Ticket 4: a custom map's tree season (0 summer, 1 autumn, 2 winter, 3 spring) and tree height (server defs.MAP_STYLE).
        /// Set through <see cref="SetMapStyle"/>, which rebuilds the chunks when either changes.</summary>
        public int Season { get; private set; }
        public float TreeHeight { get; private set; } = 1f;
        /// <summary>R13 (feedback 2026-12-18): the map's biome look (<see cref="BiomeLook"/>, server defs.MAP_STYLE.biome).</summary>
        public int Look { get; private set; }

        public void SetMapStyle(int season, float treeHeight, int look = BiomeLook.Temperate)
        {
            treeHeight = Mathf.Clamp(treeHeight <= 0 ? 1f : treeHeight, .5f, 2f);
            if (season == Season && Mathf.Approximately(treeHeight, TreeHeight) && look == Look) return;
            Season = season; TreeHeight = treeHeight; Look = look;
            MarkAllDirty();
        }

        // R13: the boulder meshes (built on first use) and their far-LOD band; foliage lane (2026-12-22): the Blender rocks
        // (boulder, outcrop, scree, each with a Lo), the code-built boulder only when they are missing
        static Mesh boulder, boulderLo, outcrop, outcropLo, scree, screeLo;
        static void LoadRocks()
        {
            if (boulder != null) return;
            boulder = ModelLibrary.Get("RockBoulder") ?? VegetationMeshes.Boulder(false);
            boulderLo = ModelLibrary.Get("RockBoulderLo") ?? VegetationMeshes.Boulder(true);
            outcrop = ModelLibrary.Get("RockOutcrop") ?? boulder; outcropLo = ModelLibrary.Get("RockOutcropLo") ?? boulderLo;
            scree = ModelLibrary.Get("RockScree") ?? boulderLo; screeLo = ModelLibrary.Get("RockScreeLo") ?? boulderLo;
        }
        readonly float[] rockLodDistances = { 45f };
        // Decision 2026-12-19 (user: "fix the bush"): the understory, scattered shrubs and hedgerows draw the Blender shrub
        // (tools/blender/build_shrubs.py, ~120 / 20-30 / 6 triangles): broadleaf, dry desert scrub, or snow-laden on a boreal
        // winter map. Null without the authored models (then the code-built VegetationMeshes.Understory as before).
        static readonly string[] shrubNames = { "Shrub", "ShrubDry", "ShrubSnow" };
        static readonly Mesh[] shrubHi = new Mesh[3], shrubLo = new Mesh[3], shrubFar = new Mesh[3];
        static bool shrubsLoaded;
        readonly float[] shrubLodDistances = { 10f, 26f };
        // foliage round 2: the forest-floor fern clumps (knee high; Lo past 8, the cross cards past 18, none past FloorDistance)
        static Mesh fernHi, fernLo, fernFar;
        static bool fernLoaded;
        readonly float[] floorLodDistances = { 8f, 18f };
        public float FloorDistance = 34f;
        static void LoadFern()
        {
            if (fernLoaded) return;
            fernLoaded = true;
            if (!RenderResources.Foliage2) return;
            fernHi = ModelLibrary.Get("ShrubFern");
            fernLo = fernHi != null ? ModelLibrary.GetLod("ShrubFern", 1) : null;
            fernFar = fernHi != null ? ModelLibrary.GetLod("ShrubFern", 2) : null;
        }
        /// <summary>Shrubs past this eye distance are not drawn (GPU path); the chunk band below ends them too.</summary>
        public float ShrubDistance = 60f;
        /// <summary>foliage2: grass patches past this eye distance are not drawn (they have shrunk away in the shader by 5.6); the two-card Lo past 3.6.</summary>
        public float GrassDistance = 7.2f;   // foliage round 2: the shrink runs to 6.4 (was 6.5 / 5.6)
        readonly float[] grassLodDistances = { 4.0f };
        int ShrubKindNow() => Look == BiomeLook.Desert ? 1 : Look == BiomeLook.Boreal && Season == 2 && !FoliageSprays.On ? 2 : 0;   // fb/treepass: the snow lies on the bush itself (SE/Foliage), not in its model
        static void LoadShrubs()
        {
            if (shrubsLoaded) return;
            shrubsLoaded = true;
            for (int k = 0; k < 3; k++)
            {
                shrubHi[k] = ModelLibrary.Get(shrubNames[k]);
                shrubLo[k] = shrubHi[k] != null ? ModelLibrary.GetLod(shrubNames[k], 1) : null;
                shrubFar[k] = shrubHi[k] != null ? ModelLibrary.GetLod(shrubNames[k], 2) : null;
            }
        }
        public int ChunksBuilt { get; private set; }
        public int DrawnChunks { get; private set; }
        public int DirtyCount { get; private set; }
        /// <summary>Diagnostics (perf soak): main-thread time collecting finished chunks (total, worst), chunks finished, tree instances drawn and of those casting shadows.</summary>
        public double FinishMsTotal, FinishMsMax;
        public int ChunksFinished, TreeInstancesDrawn, TreeShadowInstances, RockInstancesDrawn, GrassInstancesDrawn;   // grass: foliage round 2b (patches in the drawn chunks, before the GPU cull)   // rocks: foliage lane, boulders + outcrops + scree
        /// <summary>Diagnostics: chunk tree refills, the net tree count change summed over them, and trees that came back (a refill with more trees than before).</summary>
        public int TreeRefills, TreeChurn, TreesRegrown;
        int epoch = -1, seed, denseRevision = -1;

        NativeArray<VertexAttributeDescriptor> layout;
        Mesh oceanHorizon;
        Material horizonMaterial;
        /// <summary>G2: the water material for chunks drawn with the coarse ground LOD (_RiverFar = 1: river ribbons rise over it).</summary>
        Material farWaterMaterial;

        public TerrainRenderer(WorldModel model)
        {
            world = model;
            layout = new NativeArray<VertexAttributeDescriptor>(TerrainVertex.Layout, Allocator.Persistent);
        }

        public void SetSeed(int s) => seed = s;

        void EnsureLayout()
        {
            if (!world.Ready) return;
            if (epoch == world.Epoch && chunks.Length == world.ChunksW * world.ChunksH) return;
            CompleteAll();
            foreach (var c in chunks) DisposeChunk(c);
            epoch = world.Epoch;
            chunks = new Chunk[world.ChunksW * world.ChunksH];
            for (int i = 0; i < chunks.Length; i++)
            {
                int cx = i % world.ChunksW;
                chunks[i] = new Chunk { OriginX = cx * WorldModel.ChunkSize * HexMath.Sqrt3 };
            }
            if (Blocked.Length != world.Grid.N) Blocked = new byte[world.Grid.N];
            TreeScars = new uint[world.Grid.N]; GrassScars = new ulong[world.Grid.N];   // a new world: nothing destroyed yet
            Growth = new ushort[world.Grid.N];
            BuildOceanHorizon();
        }

        void BuildOceanHorizon()
        {
            if (oceanHorizon != null) Object.Destroy(oceanHorizon);
            if (horizonMaterial == null)
            {
                horizonMaterial = new Material(RenderResources.WaterSurface) { name = "Ocean horizon", renderQueue = RenderResources.WaterSurface.renderQueue + 1 };   // artaudit 2026-12-23: after the map's water (WaterSurface.shader _Horizon)
                horizonMaterial.SetFloat("_Horizon", 1);
            }
            var mesh = new MeshBuilder(); var grid = world.Grid;
            var color = new Color(0, 1, 1, 1);
            horizonMaterial.SetVector("_OceanBounds", new Vector4(grid.W, grid.H, grid.Wrap ? 1 : 0, 0));
            // The camera far plane lies well inside this continuous ocean. No repeated map images
            // or visible water edge, even at maximum strategic zoom.
            const float horizon = 12000;
            mesh.Quad(new Vector3(-horizon, 0, horizon), new Vector3(grid.Period + horizon, 0, horizon),
                new Vector3(grid.Period + horizon, 0, -grid.H * 1.5f - horizon), new Vector3(-horizon, 0, -grid.H * 1.5f - horizon), color);
            oceanHorizon = mesh.Build("Ocean beyond playable geography");
        }

        public void MarkDirty(IEnumerable<int> chunkIds)
        {
            EnsureLayout();
            foreach (int c in chunkIds) if (c >= 0 && c < chunks.Length) chunks[c].Dirty = true;
        }

        public void MarkAllDirty()
        {
            EnsureLayout();
            foreach (var c in chunks) c.Dirty = true;
        }

        /// <summary>Set the no-tree flag of a tile; rebuilds its chunk only when the flag changes.</summary>
        public void SetBlocked(int tile, bool blocked)
        {
            SetBlockBit(tile, BlockCity, blocked);
            if (RockBlockedAt != null) SetBlockBit(tile, BlockRock, RockBlockedAt(tile));
        }

        /// <summary>artaudit 2026-12-23: whether a tile is under a settlement plaza, base compound or point site (no boulders
        /// there; trees and grass are unaffected). CityRenderer supplies it; <see cref="SetBlocked"/> applies it as the city
        /// composes the tile.</summary>
        public System.Func<int, bool> RockBlockedAt;

        /// <summary>
        /// Mark a tile as battle wasteland (no trees). Perf pass 2: this used to share the town flag, so the ground
        /// field (wasteland: blocked) and every city cell recompose (no road or building: not blocked) flipped it back
        /// and forth in battle areas; each flip rebuilt the chunk and its trees popped in and out. The two sources are
        /// now separate bits (PerfFlags.LegacyTrees restores the shared flag).
        /// </summary>
        public void SetWasteland(int tile, bool wasteland) => SetBlockBit(tile, PerfFlags.LegacyTrees ? BlockCity : BlockWaste, wasteland);

        const byte BlockCity = 1, BlockWaste = 2, BlockRock = 4, BlockClear = 8;

        /// <summary>
        /// fixall (2026-12-26): discs (x, z, radius in map units) where no tree or shrub grows: the empty defence slots of
        /// your bases (CityRenderer.DefenceSlots), so a slot never sits under a canopy. A disc's hex and its six neighbours
        /// carry bit 8 (BlockClear); the chunk job tests only trees in those hexes against the discs. Rebuilds the chunks
        /// of old and new discs only when the set changes.
        /// </summary>
        /// <summary>fb/treepass captures: one more disc kept clear while a capture stages plants of its own (GameBootstrap.TreePassShots).</summary>
        public static Unity.Mathematics.float3? CaptureClearing;
        public void SetClearings(List<Unity.Mathematics.float3> discs)
        {
            EnsureLayout();
            if (CaptureClearing.HasValue) discs = new List<Unity.Mathematics.float3>(discs) { CaptureClearing.Value };
            if (discs.Count == clearings.Length)
            {
                bool same = true;
                for (int k = 0; k < discs.Count && same; k++) same = Unity.Mathematics.math.all(discs[k] == clearings[k]);
                if (same) return;
            }
            foreach (int t in clearTiles) { SetBlockBit(t, BlockClear, false); if (t >= 0 && t < Blocked.Length) chunks[world.ChunkOf(t)].Dirty = true; }
            clearTiles.Clear();
            clearings = discs.ToArray();
            foreach (var d in clearings)
            {
                int t0 = world.Grid.TileAt(d.x, d.y);
                if (t0 < 0 || t0 >= Blocked.Length) continue;
                for (int k = -1; k < 6; k++)
                {
                    int t = k < 0 ? t0 : world.Grid.Neighbor(t0, k);
                    if (t < 0 || t >= Blocked.Length || clearTiles.Contains(t)) continue;
                    clearTiles.Add(t);
                    SetBlockBit(t, BlockClear, true);
                    chunks[world.ChunkOf(t)].Dirty = true;
                }
            }
        }
        Unity.Mathematics.float3[] clearings = new Unity.Mathematics.float3[0];
        readonly List<int> clearTiles = new List<int>();

        void SetBlockBit(int tile, byte bit, bool on)
        {
            EnsureLayout();
            if (tile < 0 || tile >= Blocked.Length) return;
            byte was = Blocked[tile];
            byte b = on ? (byte)(was | bit) : (byte)(was & ~bit);
            if (was == b) return;
            Blocked[tile] = b;
            // only a change of "trees may grow" (bits 1, 2) or "rocks may lie" (bit 4) rebuilds
            if (((was & 3) != 0) != ((b & 3) != 0) || ((was ^ b) & BlockRock) != 0) chunks[world.ChunkOf(tile)].Dirty = true;
        }

        /// <summary>
        /// Per tile, the tree (bit t of TreeScars) and groundcover (GrassScars) slots a crater or trench has destroyed
        /// (perf pass 2). The server keeps only the newest few craters per tile, so older bowls drop out of the impact
        /// list as new shells land; trees used to be re-derived from the current list and grew back under every
        /// forgotten crater, then vanished under the next (continuous popping, and a chunk rebuild each time).
        /// A destroyed tree now stays destroyed for the life of the world. Off with PerfFlags.LegacyTrees.
        /// </summary>
        public uint[] TreeScars = new uint[0];
        public ulong[] GrassScars = new ulong[0];

        /// <summary>
        /// Wildfire and blast damage to the woods (feedback 2026-12-18 R1 / R15 / R52), per tile from the server's burnt-ground
        /// rows (wildfire.js 'bn'): bits 0-1 stage (1 ash, 2 scrub, 3 young forest), bit 2 burnt (else felled only), bits
        /// 3-8 fall direction + 1 (0: the trees burnt standing). The chunk job draws charred snags on ash, fallen trunks
        /// pointing away from the blast where trees were felled, low scrub, then young (small) trees as the forest returns.
        /// </summary>
        public ushort[] Growth = new ushort[0];

        /// <summary>Apply the burnt / felled ground of a battlefield snapshot; rebuilds only the chunks whose tiles changed.</summary>
        public void SetGrowth(SE.Core.Protocol.BurntRecord[] burnt, SE.Core.Protocol.TileValue[] burning = null)
        {
            EnsureLayout();
            int n = Growth.Length;
            if (n == 0 || burnt == null) return;
            if (growthNext == null || growthNext.Length != n) growthNext = new ushort[n];
            System.Array.Clear(growthNext, 0, n);
            foreach (var b in burnt)
                if (b.Tile >= 0 && b.Tile < n && b.Stage > 0)
                    growthNext[b.Tile] = (ushort)(System.Math.Min(3, b.Stage) | (b.Burnt ? 4 : 0) | ((b.Dir >= 0 && b.Dir < 36 ? b.Dir + 1 : 0) << 3));
            RememberWoods(burning);   // fb/treepass (TerrainRenderer.ForestDrive.cs)
            for (int t = 0; t < n; t++)
            {
                ushort was = Growth[t], now = growthNext[t];
                if (was == now) continue;
                Growth[t] = now;
                if ((was & 7) == 5 && (now & 7) == 6 && t < trackFresh.Length) trackFresh[t] |= 2;   // fb/treepass: ash to scrub, most charred trunks topple
                // the forest coming back: slots a shell or blast destroyed grow again
                if ((now & 3) == 3 && (was & 3) != 3 && t < TreeScars.Length) { TreeScars[t] = 0; if (t < crushed.Length) crushed[t] = 0; }
                chunks[world.ChunkOf(t)].Dirty = true;
            }
        }
        ushort[] growthNext;

        /// <summary>While set, no new chunk jobs start (geometry updates are waiting for the running ones to finish).</summary>
        public bool HoldScheduling;

        /// <summary>Collect finished jobs without waiting; true while any job is still reading the world's arrays.</summary>
        public bool PollBusy()
        {
            for (int k = pending.Count - 1; k >= 0; k--)
            {
                if (!pending[k].Handle.IsCompleted) continue;
                Finish(pending[k]);
                pending.RemoveAt(k);
            }
            return pending.Count > 0;
        }

        /// <summary>Wait for running jobs (call before the world's arrays change).</summary>
        public void CompleteAll()
        {
            for (int k = pending.Count - 1; k >= 0; k--) Finish(pending[k]);
            pending.Clear();
        }

        public void Update(Vector3 cameraPos)
        {
            EnsureLayout();
            if (!world.Ready) return;
            // collect finished meshes (never block on one still running)
            for (int k = pending.Count - 1; k >= 0; k--)
            {
                if (!pending[k].Handle.IsCompleted) continue;
                Finish(pending[k]);
                pending.RemoveAt(k);
            }
            // §30: a new dense-forest set (welcome) regrows every chunk's trees
            if (denseRevision != world.DenseRevision) { denseRevision = world.DenseRevision; foreach (var c in chunks) c.Dirty = true; }
            // schedule the nearest dirty chunks
            order.Clear();
            int dirty = 0;
            for (int i = 0; i < chunks.Length; i++)
                if (chunks[i].Dirty && !chunks[i].Building) { order.Add(i); dirty++; }
            DirtyCount = dirty;
            if (order.Count == 0 || pending.Count >= MaxJobs || HoldScheduling) return;
            float period = world.Grid.Period;
            sortCamera = cameraPos; sortPeriod = period;
            if (ViewPriority.Valid) SortByView();
            else
            {
                sortByDistance ??= (a, b) => ChunkDistance(a, sortCamera, sortPeriod).CompareTo(ChunkDistance(b, sortCamera, sortPeriod));
                order.Sort(sortByDistance);
            }
            for (int k = 0; k < order.Count && pending.Count < MaxJobs; k++) Schedule(order[k]);
            JobHandle.ScheduleBatchedJobs();
        }

        double[] rankKeys = new double[0];
        int[] rankIds = new int[0];

        /// <summary>
        /// R37/R41: dirty chunks in build order. A chunk that has never had a mesh (a hole in the ground) goes before a
        /// rebuild (which keeps drawing its old mesh meanwhile); within each, chunks inside the view grown by the prefetch
        /// margin go first, nearest the (pan-led) focus first (<see cref="ViewPriority"/>), not nearest the eye behind it.
        /// </summary>
        void SortByView()
        {
            int n = order.Count;
            if (rankKeys.Length < n) { rankKeys = new double[n * 2]; rankIds = new int[n * 2]; }
            int cs = WorldModel.ChunkSize;
            float half = cs * HexMath.Sqrt3 * .5f;
            for (int k = 0; k < n; k++)
            {
                int c = order[k];
                var ch = chunks[c];
                float x = (c % world.ChunksW + 0.5f) * cs * HexMath.Sqrt3, z = (c / world.ChunksW + 0.5f) * cs * 1.5f;
                float lo = ch.HasMesh ? ch.Bounds.min.y : -.5f, hi = ch.HasMesh ? ch.Bounds.max.y : 3f;
                // never built: ahead of a rebuild in the same band (in view: holes, then stale meshes; then the same outside)
                rankKeys[k] = (ch.Hi == null ? 0 : .5 * ViewPriority.Outside) + ViewPriority.Rank(x, z, half, lo, hi);
                rankIds[k] = c;
            }
            System.Array.Sort(rankKeys, rankIds, 0, n);
            for (int k = 0; k < n; k++) order[k] = rankIds[k];
        }

        float ChunkDistance(int c, Vector3 cam, float period)
        {
            int cs = WorldModel.ChunkSize;
            float x = (c % world.ChunksW + 0.5f) * cs * HexMath.Sqrt3, z = (c / world.ChunksW + 0.5f) * cs * 1.5f;
            float dx = HexMath.DxWrap(cam.x, x, period, world.Grid.Wrap);
            return dx * dx + (z - cam.z) * (z - cam.z);
        }

        void Schedule(int c)
        {
            var ch = chunks[c];
            ch.Dirty = false;
            ch.Building = true;
            int cs = WorldModel.ChunkSize, cx = c % world.ChunksW, cy = c / world.ChunksW;
            var p = new Pending
            {
                Chunk = c,
                Meshes = Mesh.AllocateWritableMeshData(3),
                Blocked = new NativeArray<byte>(cs * cs, Allocator.Persistent),
                Growth = new NativeArray<ushort>(cs * cs, Allocator.Persistent),
                TreeScars = new NativeArray<uint>(cs * cs, Allocator.Persistent),
                GrassScars = new NativeArray<ulong>(cs * cs, Allocator.Persistent),
                // R12: up to 30 trees a hex (dense stands), all of one kind in a boreal spruce wood
                TreesA = new NativeArray<InstanceData>(cs * cs * 30, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                TreesB = new NativeArray<InstanceData>(cs * cs * 30, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Grass = new NativeArray<InstanceData>(cs * cs * 72, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Understory = new NativeArray<InstanceData>(cs * cs * 14, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),   // 2026-12-19: + scattered shrubs and hedgerows
                TreesC = new NativeArray<InstanceData>(cs * cs * 8, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                TreesD = new NativeArray<InstanceData>(cs * cs * 8, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Counts = new NativeArray<int>(10, Allocator.Persistent),   // foliage lane: 7, 8 outcrops and scree (in Rocks' second and third thirds); foliage round 2: 9 floor
                Floor = new NativeArray<InstanceData>(cs * cs * 12, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Rocks = new NativeArray<InstanceData>(cs * cs * 9, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                Bounds = new NativeArray<float>(6, Allocator.Persistent),
                Clearings = new NativeArray<Unity.Mathematics.float3>(System.Math.Max(1, clearings.Length), Allocator.Persistent),
            };
            for (int k = 0; k < clearings.Length; k++) p.Clearings[k] = clearings[k];
            for (int lr = 0; lr < cs; lr++)
                for (int lq = 0; lq < cs; lq++)
                {
                    int q = cx * cs + lq, r = cy * cs + lr;
                    if (q < world.Grid.W && r < world.Grid.H)
                    {
                        int t = r * world.Grid.W + q;
                        p.Blocked[lr * cs + lq] = Blocked[t];
                        p.Growth[lr * cs + lq] = t < Growth.Length ? Growth[t] == 0 && JustBurnt(t) ? (ushort)5 : Growth[t] : (ushort)0;   // fb/treepass: burnt down, its row still on the way
                        p.TreeScars[lr * cs + lq] = TreeScars[t];
                        p.GrassScars[lr * cs + lq] = GrassScars[t];
                    }
                }
            // the model pins its arrays for the life of the world; jobs read them in place
            var v = world.View;
            var job = new ChunkMeshJob
            {
                Height = v.Height, Water = v.Water, Known = v.Known, GeoFlags = v.GeoFlags, Biome = v.Biome, Nb = v.Nb, Geo = world.GeoPtr, Dense = world.DensePtr,
                Impacts = v.Impacts, ImpactCounts = v.ImpactCounts,
                Trenches = v.Trenches, Pads = v.Pads, ServerRockSlots = v.Rocks, ServerRocks = v.ServerRocks,   // fb/citywalls
                HardIndex = v.HardIndex, HardData = v.HardData,   // fb/groundfix
                W = world.Grid.W, H = world.Grid.H, WrapFlag = world.Grid.Wrap ? 1 : 0, Period = world.Grid.Period,
                Cx = cx, Cy = cy, Cs = cs, Seed = seed, OriginX = ch.OriginX, TreeDensity = PerfFlags.OffDensity ? TreeDensity * .5f : TreeDensity, Season = Season, TreeHeight = TreeHeight,
                Meshes = p.Meshes, Layout = layout, Blocked = p.Blocked, Growth = p.Growth, TreeScars = p.TreeScars, GrassScars = p.GrassScars, StickyScars = PerfFlags.LegacyTrees ? 0 : 1, TreesA = p.TreesA, TreesB = p.TreesB, Grass = p.Grass, Understory = p.Understory, Counts = p.Counts, BoundsOut = p.Bounds,
                TreesC = p.TreesC, TreesD = p.TreesD, Species = SpeciesMask(), Floor = p.Floor,
                Look = Look, Rocks = p.Rocks,   // R13
                Clearings = p.Clearings, ClearingCount = clearings.Length,   // fixall: defence slots kept clear of trees
                ClearFerns = PerfFlags.OffSiteFerns ? 0 : 1,   // fb/polishfx: and of ferns
                Grass2 = RenderResources.Grass2 ? 1 : 0, Foliage2 = RenderResources.Foliage2 ? 1 : 0,   // foliage2: grass patches
                TreeLook = PerfFlags.OffTreeShape ? 0 : 1,   // fb/treelook
                TreePass = FoliageSprays.On ? 1 : 0,   // fb/treepass
                NoGrassCards = SE.Runtime.Rendering.GrassField.Supported ? 1 : 0,   // fb/grassgpu
            };
            ForestDriveSchedule(p, ref job, cx, cy, cs);   // fb/forestdrive: worn lanes and felled trees
            p.Handle = job.Schedule();
            pending.Add(p);
        }

        void Finish(Pending p)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            FinishCore(p);
            p.Rocks.Dispose();   // R13 (FinishCore copied them)
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            FinishMsTotal += ms; if (ms > FinishMsMax) FinishMsMax = ms;
            ChunksFinished++;
        }

        void FinishCore(Pending p)
        {
            p.Handle.Complete();
            var ch = p.Chunk < chunks.Length ? chunks[p.Chunk] : null;
            if (ch != null && epoch == world.Epoch)
            {
                if (ch.Hi == null)
                {
                    ch.Hi = new Mesh { name = "terrain-" + p.Chunk };
                    ch.Lo = new Mesh { name = "terrain-lo-" + p.Chunk };
                    ch.Water = new Mesh { name = "water-" + p.Chunk };
                    ch.Hi.MarkDynamic(); ch.Lo.MarkDynamic(); ch.Water.MarkDynamic();
                }
                applyTargets[0] = ch.Hi; applyTargets[1] = ch.Lo; applyTargets[2] = ch.Water;
                Mesh.ApplyAndDisposeWritableMeshData(p.Meshes, applyTargets, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                applyTargets[0] = applyTargets[1] = applyTargets[2] = null;
                var b = p.Bounds;
                var bounds = new Bounds();
                bounds.SetMinMax(new Vector3(b[0], b[1], b[2]), new Vector3(b[3], b[4], b[5]));
                ch.Hi.bounds = bounds; ch.Lo.bounds = bounds; ch.Water.bounds = bounds;
                bounds.center += new Vector3(ch.OriginX, 0, 0);
                // Tree batches share the terrain chunk's culling bounds. Include the
                // canopy and wind motion so edge-of-screen forests do not disappear.
                bounds.Expand(new Vector3(1.2f, 1.9f, 1.2f));
                ch.Bounds = bounds;
                ch.HasMesh = ch.Hi.vertexCount > 0;
                ch.HasWater = ch.Water.vertexCount > 0;
                if (ch.TreesA == null)
                {
                    // client-perf: compute-culled; in the near band (no band override) each tree also picks Lo / _lod2 on the GPU
                    ch.TreesA = new InstanceBatch(MeshKit.Deciduous, RenderResources.TreeFoliage, 256) { GpuCull = true, Lods = new[] { MeshKit.DeciduousLo, MeshKit.DeciduousFar }, LodDistances = treeLodDistances };
                    ch.TreesB = new InstanceBatch(MeshKit.Conifer, RenderResources.TreeFoliage, 256) { GpuCull = true, Lods = new[] { MeshKit.ConiferLo, MeshKit.ConiferFar }, LodDistances = treeLodDistances };
                    SpeciesMask();
                    ch.TreesC = new InstanceBatch(oak != null ? oak : MeshKit.Deciduous, RenderResources.TreeFoliage, 64) { GpuCull = true, Lods = new[] { oakLo, oakFar }, LodDistances = treeLodDistances };
                    ch.TreesD = new InstanceBatch(poplar != null ? poplar : MeshKit.Deciduous, RenderResources.TreeFoliage, 64) { GpuCull = true, Lods = new[] { poplarLo, poplarFar }, LodDistances = treeLodDistances };
                    // foliage2: the grass patches are GPU-culled per instance (they shrink to nothing by the battle zoom's edge, so
                    // nothing past GrassDistance is drawn), with a two-card Lo past GrassLoDistance
                    ch.Grass = RenderResources.Grass2
                        ? new InstanceBatch(MeshKit.Grass, RenderResources.GroundCover, 512) { GpuCull = true, MaxDistance = GrassDistance, Lods = new[] { MeshKit.GrassLo }, LodDistances = grassLodDistances }
                        : new InstanceBatch(MeshKit.Grass, RenderResources.GroundCover, 512);
                }
                int shrubKind = ShrubKindNow();
                if (ch.Understory == null || ch.ShrubKind != shrubKind)
                {
                    // 2026-12-19: the Blender shrub for the map's look, GPU-culled with its own LODs and an end distance
                    LoadShrubs();
                    ch.Understory?.Dispose();
                    ch.ShrubKind = shrubKind;
                    var hiShrub = shrubHi[shrubKind] ?? shrubHi[0];
                    ch.Understory = hiShrub != null
                        ? new InstanceBatch(hiShrub, RenderResources.TreeFoliage, 128) { GpuCull = true, Lods = new[] { shrubLo[shrubKind] ?? shrubLo[0], shrubFar[shrubKind] ?? shrubFar[0] }, LodDistances = shrubLodDistances, MaxDistance = ShrubDistance, ExtraId = TreeImpostors.ParamsId, Extra = new Vector4(0, 0, 0, 1) }   // fb/treepass: Extra.w 1: a bush, pressed down under a hull (SE/Foliage)
                        : new InstanceBatch(MeshKit.Understory, RenderResources.Foliage, 128);
                }
                if (ch.Floor == null)
                {
                    LoadFern();
                    if (fernHi != null)
                        ch.Floor = new InstanceBatch(fernHi, RenderResources.TreeFoliage, 64) { GpuCull = true, Lods = new[] { fernLo ?? fernHi, fernFar ?? fernLo ?? fernHi }, LodDistances = floorLodDistances, MaxDistance = FloorDistance };
                }
                if (ch.Floor != null) Fill(ch.Floor, p.Floor, p.Counts[9], bounds);
                if (ch.Rocks == null)
                {
                    LoadRocks();
                    var rockMat = RenderResources.Rock != null ? RenderResources.Rock : RenderResources.Instanced;
                    ch.Rocks = new InstanceBatch(boulder, rockMat, 64) { GpuCull = true, Lods = new[] { boulderLo }, LodDistances = rockLodDistances };
                    ch.Outcrops = new InstanceBatch(outcrop, rockMat, 16) { GpuCull = true, Lods = new[] { outcropLo }, LodDistances = rockLodDistances };
                    ch.Scree = new InstanceBatch(scree, rockMat, 32) { GpuCull = true, Lods = new[] { screeLo }, LodDistances = rockLodDistances };
                }
                // foliage lane: boulders, outcrops and scree share one job array in thirds (ChunkMeshJob.PlaceRocks)
                int third = p.Rocks.Length / 3;
                Fill(ch.Rocks, p.Rocks, p.Counts[6], bounds);
                Fill(ch.Outcrops, p.Rocks.GetSubArray(third, third), p.Counts[7], bounds);
                Fill(ch.Scree, p.Rocks.GetSubArray(third * 2, third), p.Counts[8], bounds);
                bool wantBirch = Look == BiomeLook.Boreal && birch != null;
                if (ch.Birch != wantBirch)
                {
                    // foliage lane: a boreal map's broadleaves are birches (same batch, its own mesh and LODs)
                    ch.TreesA.Dispose();
                    ch.TreesA = wantBirch
                        ? new InstanceBatch(birch, RenderResources.TreeFoliage, 256) { GpuCull = true, Lods = new[] { birchLo, birchFar }, LodDistances = treeLodDistances }
                        : new InstanceBatch(MeshKit.Deciduous, RenderResources.TreeFoliage, 256) { GpuCull = true, Lods = new[] { MeshKit.DeciduousLo, MeshKit.DeciduousFar }, LodDistances = treeLodDistances };
                    ch.Birch = wantBirch;
                }
                int oldTrees = ch.TreesA.Count + ch.TreesB.Count + ch.TreesC.Count + ch.TreesD.Count, newTrees = p.Counts[0] + p.Counts[1] + p.Counts[4] + p.Counts[5];
                if (oldTrees > 0 || newTrees > 0) { TreeRefills++; TreeChurn += System.Math.Abs(newTrees - oldTrees); if (newTrees > oldTrees && ch.HasMesh) TreesRegrown += newTrees - oldTrees; }
                Fill(ch.TreesA, p.TreesA, p.Counts[0], bounds);
                Fill(ch.TreesB, p.TreesB, p.Counts[1], bounds);
                Fill(ch.TreesC, p.TreesC, p.Counts[4], bounds);
                Fill(ch.TreesD, p.TreesD, p.Counts[5], bounds);
                TreeVersion++;   // TreePoints readers (infantry avoidance) re-read
                SplatCanopy(ch);   // fb/treelook: the crowns' shade on the far ground (CanopyField)
                Fill(ch.Grass, p.Grass, p.Counts[2], bounds);
                Fill(ch.Understory, p.Understory, p.Counts[3], bounds);
                // keep what the job destroyed (scars only ever gain bits; this chunk owns these tiles)
                {
                    int cs = WorldModel.ChunkSize, cx = p.Chunk % world.ChunksW, cy = p.Chunk / world.ChunksW;
                    for (int lr = 0; lr < cs; lr++)
                        for (int lq = 0; lq < cs; lq++)
                        {
                            int q = cx * cs + lq, r = cy * cs + lr;
                            if (q >= world.Grid.W || r >= world.Grid.H) continue;
                            int t = r * world.Grid.W + q;
                            TreeScars[t] |= p.TreeScars[lr * cs + lq];
                            GrassScars[t] |= p.GrassScars[lr * cs + lq];
                        }
                }
                ch.Building = false;
                ChunksBuilt++;
                ch.GrassSerial = ChunksBuilt;   // fb/grassgpu
            }
            else p.Meshes.Dispose();
            ForestDriveFinish(p);   // fb/forestdrive: the trees that fell, then its arrays
            p.Blocked.Dispose(); p.Growth.Dispose(); p.TreeScars.Dispose(); p.GrassScars.Dispose(); p.TreesA.Dispose(); p.TreesB.Dispose(); p.Grass.Dispose(); p.Understory.Dispose(); p.TreesC.Dispose(); p.TreesD.Dispose(); p.Floor.Dispose(); p.Counts.Dispose(); p.Bounds.Dispose(); p.Clearings.Dispose();
        }

        /// <summary>Bumped whenever a chunk's trees are rebuilt (TreePoints results may have changed).</summary>
        public int TreeVersion { get; private set; }

        /// <summary>
        /// Trunks of the built trees within <paramref name="radius"/> of map point (x, z), for infantry avoidance (motion
        /// agent, UnitRenderer.Formation.cs): dst gets (map x in the base image, map z, trunk radius), nearest chunks'
        /// trees first, up to its length. Reads the chunks' tree batches; allocates nothing.
        /// </summary>
        public int TreePoints(float x, float z, float radius, Unity.Mathematics.float3[] dst)
        {
            int n = 0;
            if (dst == null || chunks.Length == 0 || !world.Ready) return 0;
            var g = world.Grid;
            float r2 = radius * radius;
            foreach (var ch in chunks)
            {
                if (ch == null || ch.TreesA == null || !ch.HasMesh) continue;
                // the chunk's bounds (Unity space: map z negated) against the query disc, wrap-aware in x
                var b = ch.Bounds;
                float cdx = Mathf.Abs(g.DxWrap(x, b.center.x)) - b.extents.x, cdz = Mathf.Abs(-z - b.center.z) - b.extents.z;
                if (cdx > radius || cdz > radius) continue;
                n = TreeTrunks(ch.TreesA, x, z, r2, dst, n, g);
                n = TreeTrunks(ch.TreesB, x, z, r2, dst, n, g);
                n = TreeTrunks(ch.TreesC, x, z, r2, dst, n, g);
                n = TreeTrunks(ch.TreesD, x, z, r2, dst, n, g);
                if (n >= dst.Length) break;
            }
            return n;
        }

        /// <summary>
        /// flame2 pass 2 (a burning tree burns as one): the built trees within <paramref name="radius"/> of map point (x, z)
        /// for the wildfire's flames: dst gets (map x in the base image, map z, height, crown radius), up to its length.
        /// </summary>
        public int TreeCrowns(float x, float z, float radius, Unity.Mathematics.float4[] dst) => TreeCrowns(x, z, radius, dst, 0, null, -1);

        // fb/treepass: born (with a tile): instead the trees of that burnt-out hex, and the second each one catches (Time.time)
        int TreeCrowns(float x, float z, float radius, Unity.Mathematics.float4[] dst, int n, float[] born, int tile)
        {
            if (dst == null || chunks.Length == 0 || !world.Ready) return 0;
            var g = world.Grid;
            float r2 = radius * radius;
            foreach (var ch in chunks)
            {
                if (ch == null || ch.TreesA == null || !ch.HasMesh) continue;
                var b = ch.Bounds;
                float cdx = Mathf.Abs(g.DxWrap(x, b.center.x)) - b.extents.x, cdz = Mathf.Abs(-z - b.center.z) - b.extents.z;
                if (cdx > radius || cdz > radius) continue;
                n = Crowns(ch.TreesA, x, z, r2, dst, n, g, born, tile);
                n = Crowns(ch.TreesB, x, z, r2, dst, n, g, born, tile, .8f);   // a fir's skirt is its widest: its crown where its flame sits
                n = Crowns(ch.TreesC, x, z, r2, dst, n, g, born, tile);
                n = Crowns(ch.TreesD, x, z, r2, dst, n, g, born, tile);
                if (n >= dst.Length) break;
            }
            return n;
        }

        static int Crowns(InstanceBatch batch, float x, float z, float r2, Unity.Mathematics.float4[] dst, int n, HexGrid g, float[] born, int tile, float slim = 1f)
        {
            if (batch == null || batch.Count == 0) return n;
            // fb/treepass: the kind's own height and crown (an oak spreads, a poplar is a column), so a torching crown's flames sit in it
            float tall = 1.1f, wide = .33f;
            if (FoliageSprays.On && batch.Mesh != null) { var mb = batch.Mesh.bounds; tall = mb.max.y; wide = (mb.extents.x + mb.extents.z) * .5f * .82f * slim; }
            var data = batch.Data;
            for (int i = 0; i < batch.Count && n < dst.Length; i++)
            {
                var d = data[i];
                float tx = d.Row0.w, tz = -d.Row2.w;
                float dx = g.DxWrap(x, tx), dz = tz - z;
                if (dx * dx + dz * dz > r2 || Mathf.Abs(d.Color.w) > 50f != (born != null)) continue;   // fb/treepass: burnt out (LateTrees), or not
                if (born != null) { if (g.TileAt(tx, tz) != tile) continue; born[n] = Mathf.Floor(Mathf.Abs(d.Color.w)) - (d.Color.w < 0f ? 1101f : 1100f); }
                float width = Mathf.Sqrt(d.Row0.x * d.Row0.x + d.Row2.x * d.Row2.x);
                float height = Mathf.Sqrt(d.Row0.y * d.Row0.y + d.Row1.y * d.Row1.y + d.Row2.y * d.Row2.y);
                // the tree meshes stand about 1.1 tall with a crown about .35 across (VegetationMeshes, the Fir/Broadleaf models)
                dst[n++] = new Unity.Mathematics.float4(tx, tz, tall * height, .33f * width >= .1f ? Mathf.Max(.1f, wide * width) : wide * width);
            }
            return n;
        }

        static int TreeTrunks(InstanceBatch batch, float x, float z, float r2, Unity.Mathematics.float3[] dst, int n, HexGrid g)
        {
            if (batch == null || batch.Count == 0) return n;
            var data = batch.Data;
            for (int i = 0; i < batch.Count && n < dst.Length; i++)
            {
                var d = data[i];
                float tx = d.Row0.w, tz = -d.Row2.w;
                float dx = g.DxWrap(x, tx), dz = tz - z;
                if (dx * dx + dz * dz > r2) continue;
                float width = Mathf.Sqrt(d.Row0.x * d.Row0.x + d.Row2.x * d.Row2.x);   // the tree's horizontal scale
                dst[n++] = new Unity.Mathematics.float3(tx, tz, .03f * width);
            }
            return n;
        }

        static void Fill(InstanceBatch batch, NativeArray<InstanceData> src, int count, Bounds bounds)
        {
            batch.Clear();
            batch.Grow(count);
            NativeArray<InstanceData>.Copy(src, batch.Data, count);
            batch.Count = count;
            batch.Bounds = bounds;
            batch.MarkDirty();
        }

        public void Draw(WrapImages images, Vector3 cameraPos)
        {
            DrawnChunks = 0; TreeInstancesDrawn = 0; TreeShadowInstances = 0; RockInstancesDrawn = 0; GrassInstancesDrawn = 0;
            treeLodDistances[0] = TreeLoDistance; treeLodDistances[1] = TreeFarDistance;
            if (ViewLod.Valid) cameraPos = ViewLod.Eye;   // detail bands follow the zoom, not the telephoto eye
            canopy.Update(); TreeInteraction.Flush(cameraPos);   // fb/treelook
            var terrainParams = new RenderParams(RenderResources.Terrain) { shadowCastingMode = SE.Runtime.Rendering.InstanceBatch.ProbeNoShadows ? ShadowCastingMode.Off : ShadowCastingMode.On, receiveShadows = true };
            var waterParams = new RenderParams(RenderResources.WaterSurface) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            if (farWaterMaterial == null)
            {
                farWaterMaterial = new Material(RenderResources.WaterSurface) { name = "Water (coarse ground LOD)" };
                farWaterMaterial.SetFloat("_RiverFar", 1);
            }
            var farWaterParams = new RenderParams(farWaterMaterial) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            if (oceanHorizon != null)
            {
                int count = images.For(oceanHorizon.bounds, out float a, out float b, out float c);
                for (int i = 0; i < count; i++)
                {
                    float offset = i == 0 ? a : i == 1 ? b : c;
                    var bounds = oceanHorizon.bounds; bounds.center += new Vector3(offset, 0, 0);
                    Graphics.RenderMesh(new RenderParams(horizonMaterial) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off }, oceanHorizon, 0,
                        Matrix4x4.Translate(new Vector3(offset, 0, 0)));
                }
            }
            foreach (var ch in chunks)
            {
                if (!ch.HasMesh) continue;
                int n = images.For(ch.Bounds, out float o0, out float o1, out float o2);
                for (int k = 0; k < n; k++)
                {
                    float off = k == 0 ? o0 : k == 1 ? o1 : o2;
                    var b = ch.Bounds;
                    b.center += new Vector3(off, 0, 0);
                    float dist = Vector3.Distance(cameraPos, b.ClosestPoint(cameraPos));
                    var m = Matrix4x4.Translate(new Vector3(ch.OriginX + off, 0, 0));
                    terrainParams.worldBounds = b;
                    bool coarse = dist > LodDistance;
                    Graphics.RenderMesh(terrainParams, coarse ? ch.Lo : ch.Hi, 0, m);
                    // G2: over the coarse ground the river ribbons rise by their packed lift, so they never break into dashes
                    if (ch.HasWater)
                    {
                        if (coarse && !PerfFlags.OffRiverFar) { farWaterParams.worldBounds = b; Graphics.RenderMesh(farWaterParams, ch.Water, 0, m); }
                        else { waterParams.worldBounds = b; Graphics.RenderMesh(waterParams, ch.Water, 0, m); }
                    }
                    // forests never vanish when zoomed out: past every band they still draw as single-crown specks
                    // (TreeDistance now only ends the silhouette band early on low quality)
                    if (!PerfFlags.OffTrees)
                    {
                        // fb/treelook: per batch in TerrainRenderer.Trees.cs (impostors past the Lo band, per-tree crossfades)
                        float dmax = FarthestDistance(b, cameraPos);
                        int trees = ch.TreesA.Count + ch.TreesB.Count + ch.TreesC.Count + ch.TreesD.Count;
                        TreeInstancesDrawn += trees;
                        bool shA = DrawTreeBatch(ch.TreesA, off, k, ch.Birch ? 4 : 0, ch.Birch ? 8 : 5, ch.Birch ? birchLo : MeshKit.DeciduousLo, ch.Birch ? birchFar : MeshKit.DeciduousFar, MeshKit.DeciduousSpeck, dist, dmax);
                        bool shB = DrawTreeBatch(ch.TreesB, off, k, 1, 1, MeshKit.ConiferLo, MeshKit.ConiferFar, MeshKit.ConiferSpeck, dist, dmax);
                        // oak and poplar (art round 2): the same bands with their own Lo and cross-card _lod2
                        DrawTreeBatch(ch.TreesC, off, k, oak != null ? 2 : 0, oak != null ? 6 : 5, oakLo, oakFar, MeshKit.DeciduousSpeck, dist, dmax);
                        DrawTreeBatch(ch.TreesD, off, k, poplar != null ? 3 : 0, poplar != null ? 7 : 5, poplarLo, poplarFar, MeshKit.DeciduousSpeck, dist, dmax);
                        if (shA || shB) TreeShadowInstances += trees;
                    }
                    // R13: rocks share the trees' shadow band and stay to the strategic zoom (a rocky desert keeps its texture)
                    if (ch.Rocks != null && ch.Rocks.Count > 0 && dist < 260f && !PerfFlags.OffRocks)
                    {
                        // perf (2026-12-19): a chunk under the GPU-cull threshold (most of them: rocks are sparse) took the
                        // CPU path at the full 128-triangle boulder out to 260; past the LOD band it draws the far boulder
                        ch.Rocks.Shadows = dist < TreeShadowDistance && !PerfFlags.OffTreeShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        RockInstancesDrawn += ch.Rocks.Count;
                        ch.Rocks.Draw(off, k, meshOverride: ch.Rocks.GpuPath || dist < rockLodDistances[0] ? null : boulderLo);
                    }
                    // foliage lane: outcrops and scree, the same bands (an outcrop reads from further out: it is bigger)
                    if (ch.Outcrops != null && ch.Outcrops.Count > 0 && dist < 260f && !PerfFlags.OffRocks)
                    {
                        ch.Outcrops.Shadows = dist < TreeShadowDistance && !PerfFlags.OffTreeShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        RockInstancesDrawn += ch.Outcrops.Count;
                        ch.Outcrops.Draw(off, k, meshOverride: ch.Outcrops.GpuPath || dist < rockLodDistances[0] ? null : outcropLo);
                    }
                    if (ch.Scree != null && ch.Scree.Count > 0 && dist < 120f && !PerfFlags.OffRocks)
                    {
                        ch.Scree.Shadows = ShadowCastingMode.Off;
                        RockInstancesDrawn += ch.Scree.Count;
                        ch.Scree.Draw(off, k, meshOverride: ch.Scree.GpuPath || dist < rockLodDistances[0] ? null : screeLo);
                    }
                    if (dist < 28f * Mathf.Clamp(TreeDensity, .55f, 1.1f) && !SE.Runtime.Rendering.GrassField.Supported)   // fb/grassgpu: the blade field replaces the cards
                    { ch.Grass.Shadows = ShadowCastingMode.Off; GrassInstancesDrawn += ch.Grass.Count; ch.Grass.Draw(off, k); }
                    if (dist < ShrubDistance * Mathf.Clamp(TreeDensity, .6f, 1.1f) && !PerfFlags.OffShrubs)   // shrubs, understory, hedgerows (was 65)
                    {
                        // perf (2026-12-19): the same for shrubs: a chunk on the CPU path drew every shrub at its full mesh
                        // to 60; it now takes the shrub LOD its nearest point is in (GPU-path chunks pick per instance)
                        Mesh shrubMesh = null;
                        if (ch.Understory.GpuCull && !ch.Understory.GpuPath && dist >= shrubLodDistances[0])
                        {
                            int sk = ch.ShrubKind < 0 ? 0 : ch.ShrubKind;
                            shrubMesh = dist >= shrubLodDistances[1] ? shrubFar[sk] ?? shrubFar[0] : shrubLo[sk] ?? shrubLo[0];
                        }
                        ch.Understory.Shadows = ShadowCastingMode.Off; ch.Understory.Draw(off, k, meshOverride: shrubMesh);
                    }
                    // foliage round 2: the forest floor's fern clumps (GPU-culled with their own LODs and end distance)
                    if (ch.Floor != null && ch.Floor.Count > 0 && dist < FloorDistance && !PerfFlags.OffShrubs)
                    {
                        Mesh floorMesh = null;
                        if (!ch.Floor.GpuPath && dist >= floorLodDistances[0]) floorMesh = dist >= floorLodDistances[1] ? fernFar : fernLo;
                        ch.Floor.Shadows = ShadowCastingMode.Off; ch.Floor.Draw(off, k, meshOverride: floorMesh);
                    }
                    DrawnChunks++;
                }
            }
        }

        void DisposeChunk(Chunk c)
        {
            if (c == null) return;
            if (c.Hi != null) { Object.Destroy(c.Hi); Object.Destroy(c.Lo); Object.Destroy(c.Water); }
            c.TreesA?.Dispose(); c.TreesB?.Dispose(); c.TreesC?.Dispose(); c.TreesD?.Dispose(); c.Grass?.Dispose(); c.Understory?.Dispose(); c.Floor?.Dispose();
            c.Rocks?.Dispose(); c.Outcrops?.Dispose(); c.Scree?.Dispose();
        }

        public void Dispose()
        {
            CompleteAll();
            foreach (var c in chunks) DisposeChunk(c);
            chunks = new Chunk[0];
            if (oceanHorizon != null) Object.Destroy(oceanHorizon);
            if (horizonMaterial != null) Object.Destroy(horizonMaterial);
            if (farWaterMaterial != null) Object.Destroy(farWaterMaterial);
            if (layout.IsCreated) layout.Dispose();
            canopy.Dispose();   // fb/treelook
        }
    }
}
