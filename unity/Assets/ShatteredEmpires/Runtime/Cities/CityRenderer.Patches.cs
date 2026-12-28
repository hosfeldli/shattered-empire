using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// R37/R41 (feedback pass 2026-12-18, "defences, roads, trenches and other map elements take a long time to appear;
    /// this must never happen"). Causes found in the compose queue:
    /// <list type="bullet">
    /// <item>A building was drawn only when its whole 16×16-hex cell was recomposed. Cells are re-dirtied all the time in
    /// a big match (every crater and its 30 s healing step, construction progress in 10 % steps, harvested pickups), and
    /// cells holding a base compound were sorted after every other dirty cell on the map and then held back for
    /// 1.25–4 s per recompose. Spectating an 8-AI match, a new defence or facility at a base waited many seconds.</item>
    /// <item>The queue sorted by distance from the logical eye, which stands behind the focus of the tilted camera: cells
    /// behind the view ranked with the middle of the screen, and nothing ahead of a pan started early.</item>
    /// <item>One sliced compose runs at a time: a routine base recompose (up to ~170 ms of work in 2.5 ms slices) kept a
    /// newly explored cell in view empty until it finished.</item>
    /// </list>
    /// Fixes here:
    /// <list type="number">
    /// <item><b>Building patches.</b> Every building whose look changed since its cell was composed (new, finished,
    /// upgraded, damaged) is composed on its own, at once, through the same <see cref="ComposeBuilding"/> recipe (as the
    /// placement ghost is), into a small overlay drawn with the cells; its old instances in the drawn cell are hidden in
    /// place (the cell records each building's instance ranges while composing). The swap is atomic: the old look stays
    /// until the new one exists, never nothing. When the cell is composed again with the current look, the patch goes.
    /// A patch takes a fraction of a millisecond; <see cref="PatchBudgetMs"/> bounds them per frame, nearest the view first.</item>
    /// <item><b>Cell order</b> by <see cref="ViewPriority"/>: in the view grown by the prefetch margin first; within that,
    /// cells never drawn, then cells whose roads changed, then routine recomposes, then base recomposes.</item>
    /// <item><b>Urgent cells</b> (never drawn, or roads changed) in view preempt a routine compose in flight, are exempt
    /// from the base hold and get <see cref="UrgentSliceBudgetMs"/> per frame until drawn.</item>
    /// </list>
    /// What stays to the cell compose: streets, compounds, ground pads, flags and the old world's ruins. Trench works,
    /// terrain chunks and battlefield props use the same view order (TrenchRenderer, TerrainRenderer, WarzoneRenderer).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        sealed class Patch
        {
            public long Key;
            public int Cell = -1, Stamp;
            public bool Live;
            public float3 Min, Max;
            public readonly List<(int part, InstanceData data)> Items = new List<(int, InstanceData)>();
        }

        readonly Dictionary<int, Patch> patches = new Dictionary<int, Patch>();
        readonly Stack<Patch> patchPool = new Stack<Patch>();
        readonly List<int> patchQueue = new List<int>();
        readonly List<int> patchGone = new List<int>();
        double[] rankKeys = new double[0];
        int[] rankIds = new int[0];
        int patchHead, patchStamp, patchRevision = int.MinValue, patchEpoch = int.MinValue;
        bool patchScan, overlayDirty;
        Cell overlay, patchScratch;
        GroundLayers patchLayers;
        int[] spanCounts = new int[0];

        /// <summary>Main-thread time for building patches per frame (ms; at least one patch a frame).</summary>
        public double PatchBudgetMs = 1.0;
        /// <summary>Diagnostics: patches drawn now, built since start, cell jobs preempted by urgent cells.</summary>
        public int PatchesLive, PatchesBuilt, Preempted;
        /// <summary>Diagnostics: patches waiting to be built.</summary>
        public int PatchesQueued => patchQueue.Count - patchHead;

        // cells drawn with nothing yet or with stale roads (urgent), and the compose job in flight
        readonly HashSet<int> urgent = new HashSet<int>();
        int roadSeen = int.MinValue, jobClass = 2;
        bool jobInView, catchUp;
        /// <summary>Compose time per frame (ms) while an urgent cell is in view (never drawn, or its roads changed).</summary>
        public double UrgentSliceBudgetMs = 4.0;
        double FrameSliceMs => catchUp ? System.Math.Max(SliceBudgetMs, UrgentSliceBudgetMs) : SliceBudgetMs;

        public void Update(Vector3 cameraPos, Landscape.TerrainRenderer terrain)
        {
            if (terrain != null) terrain.RockBlockedAt ??= IsRockBlocked;   // artaudit 2026-12-23: no boulders in plazas and sites
            FrameParts[1] = 0; FrameParts[4] = 0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            UpdateCells(cameraPos, terrain);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            UpdatePatches();
            PrewarmStaged();   // fb/lateperf2 (CityRenderer.StagedModels.cs)
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            double k = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            FrameParts[2] = (t1 - t0) * k; FrameParts[3] = (t2 - t1) * k;
        }

        /// <summary>fb/lateperf2 (diagnostics): this frame's city work by part, for the soak's hitch lines: objectives and
        /// pickups, territory, cells (territory, districts and compose included), patches, districts.</summary>
        public readonly double[] FrameParts = new double[5];

        // ------------------------------------------------------------------ cell order and urgency
        void CellCentre(int c, out float x, out float z)
        {
            int cs = WorldModel.ChunkSize;
            x = (c % world.ChunksW + 0.5f) * cs * HexMath.Sqrt3; z = (c / world.ChunksW + 0.5f) * cs * 1.5f;
        }

        bool CellInView(int c)
        {
            CellCentre(c, out float x, out float z);
            float lo = -.5f, hi = 3f;
            if (cells.TryGetValue(c, out var cell) && cell.Any) { lo = cell.Bounds.min.y; hi = cell.Bounds.max.y; }
            return ViewPriority.InView(x, z, WorldModel.ChunkSize * HexMath.Sqrt3 * .5f, lo, hi);
        }

        /// <summary>The dirty cells (scratch) in build order: view band, then class (never drawn, roads changed, routine, base), then distance.</summary>
        void SortCellsByView()
        {
            int n = scratch.Count;
            if (n < 2) return;
            if (rankKeys.Length < n) { rankKeys = new double[n * 2]; rankIds = new int[n * 2]; }
            float half = WorldModel.ChunkSize * HexMath.Sqrt3 * .5f;
            for (int k = 0; k < n; k++)
            {
                int c = scratch[k];
                int cls = !cells.TryGetValue(c, out var cell) ? 0 : urgent.Contains(c) ? 1 : baseCells.Contains(c) ? 3 : 2;
                CellCentre(c, out float x, out float z);
                float lo = -.5f, hi = 3f;
                if (cell != null && cell.Any) { lo = cell.Bounds.min.y; hi = cell.Bounds.max.y; }
                // ranks inside the view stay below 1e10 (squared map distances), so the class sorts within each band
                rankKeys[k] = ViewPriority.Rank(x, z, half, lo, hi) + cls * 1e10;
                rankIds[k] = c;
            }
            System.Array.Sort(rankKeys, rankIds, 0, n);
            for (int k = 0; k < n; k++) scratch[k] = rankIds[k];
        }

        /// <summary>The roads of a cell's known hexes, folded (a road built or cut through a drawn cell makes it urgent).</summary>
        long RoadHash(int cellId)
        {
            var g = world.Grid;
            int cs = WorldModel.ChunkSize, cx = cellId % world.ChunksW, cy = cellId / world.ChunksW;
            long h = 17;
            for (int lr = 0; lr < cs; lr++)
                for (int lq = 0; lq < cs; lq++)
                {
                    int q = cx * cs + lq, r = cy * cs + lr;
                    if (q >= g.W || r >= g.H) continue;
                    int t = r * g.W + q;
                    unchecked { h = h * 31 + (world.Known[t] != 0 ? world.Road[t] : -1); }
                }
            return h;
        }

        /// <summary>After a road change, every dirty drawn cell whose roads differ from what it drew becomes urgent.</summary>
        void NoteRoadChanges()
        {
            if (roadSeen == world.RoadRevision) return;
            roadSeen = world.RoadRevision;
            foreach (int c in dirty)
                if (cells.TryGetValue(c, out var cell) && cell.RoadHash != RoadHash(c)) urgent.Add(c);
        }

        /// <summary>Remember what the job starting on cell c draws (before it leaves the dirty and urgent sets).</summary>
        void NoteJob(int c)
        {
            jobClass = !cells.ContainsKey(c) ? 0 : urgent.Contains(c) ? 1 : 2;
            jobInView = !ViewPriority.Valid || CellInView(c);
        }

        /// <summary>
        /// Sets the catch-up budget while an urgent cell is in view (waiting, or being composed), and drops a routine
        /// compose in flight (its cells go back to the dirty set) so the urgent cell starts this frame.
        /// </summary>
        void PreemptForUrgent()
        {
            bool waiting = false;
            if (ViewPriority.Valid && !Showcase)
                foreach (int c in dirty)
                {
                    if (cells.ContainsKey(c) && !urgent.Contains(c)) continue;
                    if (CellInView(c)) { waiting = true; break; }
                }
            catchUp = waiting || (composeJob != null && jobClass <= 1 && jobInView);
            if (!waiting || composeJob == null || jobClass <= 1 || PerfFlags.LegacyCompose) return;
            foreach (int id in jobCells) dirty.Add(id);
            AbandonComposeJob();
            Preempted++;
        }

        // ------------------------------------------------------------------ per-building records in a composed cell
        void BeginCellRecord(Cell cell, int cellId)
        {
            cell.Keys.Clear(); cell.SpanAt.Clear(); cell.Spans.Clear(); cell.Hidden.Clear();
            cell.RoadHash = RoadHash(cellId);
        }

        /// <summary>Note every batch's count before a building is composed; returns how many batches there were.</summary>
        int SpanBegin(Cell cell)
        {
            int n = cell.Batches.Length;
            if (spanCounts.Length < n) spanCounts = new int[n + 64];
            for (int i = 0; i < n; i++) spanCounts[i] = cell.Batches[i].Count;
            return n;
        }

        /// <summary>Record the instance ranges the building just added and the visual key it was composed with.</summary>
        void SpanEnd(Cell cell, in BuildingRecord b, int before)
        {
            if (b.Id < 0) return;
            int from = cell.Spans.Count;
            var batches = cell.Batches;   // staged models may have grown the array during the compose
            for (int i = 0; i < batches.Length; i++)
            {
                int start = i < before ? spanCounts[i] : 0, end = batches[i].Count;
                if (end > start) cell.Spans.Add(new int3(i, start, end));
            }
            cell.SpanAt[b.Id] = new int2(from, cell.Spans.Count - from);
            cell.Keys[b.Id] = StructureStore.VisualKey(b);
        }

        /// <summary>Hide a building's instances in a drawn cell (shrunk and sunk out of sight), once; its patch draws it instead.</summary>
        void HideSpan(Cell cell, int id)
        {
            if (cell == null || !cell.SpanAt.TryGetValue(id, out var at) || !cell.Hidden.Add(id)) return;
            for (int k = at.x; k < at.x + at.y; k++)
            {
                var s = cell.Spans[k];
                if (s.x >= cell.Batches.Length) continue;
                var batch = cell.Batches[s.x];
                int end = math.min(s.z, batch.Count);
                if (end <= s.y) continue;
                var data = batch.Data;
                for (int i = s.y; i < end; i++)
                {
                    var d = data[i];
                    d.Row0.xyz *= 1e-4f; d.Row1.xyz *= 1e-4f; d.Row2.xyz *= 1e-4f;
                    d.Row1.w -= 10000f;
                    data[i] = d;
                }
                batch.MarkDirty();
            }
        }

        // ------------------------------------------------------------------ patches
        static void Quiet(Cell cell) { foreach (var b in cell.Batches) b.Sink = null; }   // off the regions' change counter

        void UpdatePatches()
        {
            if (!world.Ready) return;
            if (patchEpoch != world.Epoch) { patchEpoch = world.Epoch; ClearPatches(); urgent.Clear(); roadSeen = int.MinValue; }
            if (Showcase || PerfFlags.LegacyCompose) { if (patches.Count > 0) ClearPatches(); return; }
            // a presented cell only matters while patches exist (it may make them redundant or draw an old look again)
            if (patchRevision != structures.Revision || (patchScan && patches.Count > 0)) ScanPatches();
            patchScan = false;
            BuildPatches();
            if (overlayDirty) RebuildOverlay();
        }

        void ClearPatches()
        {
            foreach (var p in patches.Values) { p.Items.Clear(); p.Live = false; patchPool.Push(p); }
            patches.Clear();
            patchQueue.Clear(); patchHead = 0;
            patchRevision = int.MinValue;
            overlayDirty = true;
        }

        /// <summary>
        /// Compare every building with what its drawn cell drew: up to date (any patch goes), patched with its current
        /// look (the re-presented cell's old instances are hidden again), or queued for a patch. Runs when the buildings
        /// changed or a cell was presented, never per frame.
        /// </summary>
        void ScanPatches()
        {
            patchScan = false;
            patchRevision = structures.Revision;
            patchStamp++;
            patchQueue.Clear(); patchHead = 0;
            var g = world.Grid;
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Id < 0 || b.Tile < 0 || b.Tile >= g.N || world.Known[b.Tile] == 0) continue;
                int c = world.ChunkOf(b.Tile);
                if (!cells.TryGetValue(c, out var drawn)) continue;   // a cell never drawn composes whole, first (SortCellsByView)
                if (!structures.TryGetVisualKey(b.Id, out long key)) continue;
                if (drawn.Keys.TryGetValue(b.Id, out long had) && had == key && !drawn.Hidden.Contains(b.Id)) continue;   // drawn as it is
                if (!patches.TryGetValue(b.Id, out var p))
                {
                    p = patchPool.Count > 0 ? patchPool.Pop() : new Patch();
                    p.Live = false; p.Key = 0; p.Cell = -1; p.Items.Clear();
                    patches[b.Id] = p;
                }
                p.Stamp = patchStamp;
                if (p.Live && p.Key == key && p.Cell == c) HideSpan(drawn, b.Id);
                else patchQueue.Add(b.Id);
            }
            patchGone.Clear();
            foreach (var kv in patches) if (kv.Value.Stamp != patchStamp) patchGone.Add(kv.Key);
            foreach (int id in patchGone)
            {
                var p = patches[id];
                if (p.Live) overlayDirty = true;
                p.Items.Clear(); p.Live = false;
                patches.Remove(id);
                patchPool.Push(p);
            }
            patchGone.Clear();
            // nearest the view first
            int n = patchQueue.Count;
            if (n < 2 || !ViewPriority.Valid) return;
            if (rankKeys.Length < n) { rankKeys = new double[n * 2]; rankIds = new int[n * 2]; }
            for (int k = 0; k < n; k++)
            {
                int id = patchQueue[k];
                var b = structures.Buildings[id];
                float x = b.HasPosition ? b.X : g.CenterX(b.Tile), z = b.HasPosition ? b.Z : g.CenterZ(b.Tile);
                rankKeys[k] = ViewPriority.Rank(x, z, .6f);
                rankIds[k] = id;
            }
            System.Array.Sort(rankKeys, rankIds, 0, n);
            for (int k = 0; k < n; k++) patchQueue[k] = rankIds[k];
        }

        void BuildPatches()
        {
            if (patchHead >= patchQueue.Count) return;
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(PatchBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            int done = 0;
            while (patchHead < patchQueue.Count && (done == 0 || System.Diagnostics.Stopwatch.GetTimestamp() < until))
            {
                int id = patchQueue[patchHead++];
                if (!patches.TryGetValue(id, out var p) || !structures.Buildings.TryGetValue(id, out var b)) continue;
                if (b.Tile < 0 || b.Tile >= world.Grid.N || world.Known[b.Tile] == 0) continue;
                int c = world.ChunkOf(b.Tile);
                if (!cells.TryGetValue(c, out var drawn) || !structures.TryGetVisualKey(id, out long key)) continue;
                if (p.Live && p.Key == key && p.Cell == c) continue;
                ComposePatch(b, p);
                p.Key = key; p.Cell = c; p.Live = true;
                HideSpan(drawn, id);
                overlayDirty = true;
                done++; PatchesBuilt++;
            }
            if (patchHead >= patchQueue.Count) { patchQueue.Clear(); patchHead = 0; }
        }

        /// <summary>
        /// One building composed on its own into the patch's instance list, exactly as its cell composes it (the
        /// placement ghost's method: a sliced compose may be waiting mid-record, so its state is kept and restored).
        /// Ground quads (pads, outpost yards) are not patched: they come with the cell's next compose.
        /// </summary>
        void ComposePatch(in BuildingRecord b, Patch p)
        {
            if (patchScratch == null) { patchScratch = CreateCell(false); Quiet(patchScratch); }
            var keep = current;
            var keepStreets = streetGeometry;
            int keepStreetQuads = streetQuads;
            var keepMin = bmin; var keepMax = bmax; var keepTap = instanceTap; int keepComposing = composing;
            float keepScale = parcelScale; int keepStyle = styleSeed;
            current = patchScratch;
            foreach (var batch in patchScratch.Batches) if (batch.Count > 0) batch.Clear();
            patchScratch.Flags.Clear();
            patchLayers ??= new GroundLayers();
            patchLayers.Reset();
            streetGeometry = patchLayers; streetQuads = 0;
            bmin = new float3(1e9f); bmax = new float3(-1e9f);
            p.Items.Clear();
            instanceTap = p.Items;
            ComposeBuilding(b);
            p.Min = bmin; p.Max = bmax;
            instanceTap = keepTap;
            current = keep;
            streetGeometry = keepStreets; streetQuads = keepStreetQuads;
            bmin = keepMin; bmax = keepMax; composing = keepComposing;
            parcelScale = keepScale; styleSeed = keepStyle;
            Quiet(patchScratch);   // staged-model batches grown during the compose
        }

        /// <summary>The overlay: every live patch's instances, re-gathered when a patch came or went.</summary>
        void RebuildOverlay()
        {
            overlayDirty = false;
            if (overlay == null) { overlay = CreateCell(false); Quiet(overlay); }
            foreach (var b in overlay.Batches) if (b.Count > 0) b.Clear();
            var min = new float3(1e9f); var max = new float3(-1e9f);
            bool any = false;
            int live = 0;
            foreach (var p in patches.Values)
            {
                if (!p.Live) continue;
                live++;
                foreach (var (part, data) in p.Items)
                {
                    if (part >= overlay.Batches.Length) { EnsureModelBatches(overlay); Quiet(overlay); }
                    overlay.Batches[part].Add(data);
                    any = true;
                }
                if (p.Min.x <= p.Max.x) { min = math.min(min, p.Min); max = math.max(max, p.Max); }
            }
            var bounds = new Bounds();
            if (any && min.x <= max.x) bounds.SetMinMax(new Vector3(min.x, min.y - 0.2f, min.z), new Vector3(max.x, max.y + 0.2f, max.z));
            overlay.Bounds = bounds;
            overlay.Any = any;
            foreach (var b in overlay.Batches) { b.Bounds = bounds; b.MarkDirty(); }
            PatchesLive = live;
        }

        void DrawPatches(WrapImages images)
        {
            if (overlay == null || !overlay.Any) return;
            DrawCellBatches(overlay, images);   // staged models get their meshes at draw time, hi or lo by distance
        }

        void DisposePatches()
        {
            if (overlay != null) DisposeCell(overlay);
            if (patchScratch != null) DisposeCell(patchScratch);
            overlay = patchScratch = null;
            patches.Clear(); patchQueue.Clear(); patchHead = 0;
        }
    }
}
