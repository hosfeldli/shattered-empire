using System.Collections.Generic;
using System.Linq;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Time-sliced cell composition (perf pass 2, 2026-11-18). A cell holding a base compound took 80–165 ms to
    /// compose even when the compound itself was replayed from its cache (its streets, draped hex by hex, and the
    /// street mesh build dominate), and neighbouring base cells were composed together in one frame (100–560 ms
    /// frames). Composition now runs as resumable steps (<see cref="ComposeSteps"/>) that stop whenever the frame's
    /// budget (<see cref="ComposeBudgetMs"/>) is spent and continue next frame. A sliced compose builds into the
    /// cell's back buffer while the previous result stays drawn, and the finished cell replaces it at once, so
    /// nothing flickers or pops. Coupled base cells (which re-dirty each other through the ring invalidation) are
    /// still taken off the dirty set together and composed by one job, one after the other.
    /// <see cref="PerfFlags.LegacyCompose"/> restores the old one-frame loop. This partial is not unsafe: C# does
    /// not allow iterators in an unsafe context.
    /// </summary>
    public sealed partial class CityRenderer
    {
        /// <summary>
        /// Compose time per frame for the sliced path (ms). Smaller than the legacy <see cref="ComposeBudgetMs"/>: a sliced job
        /// pays it on every frame it runs, so it sets the steady cost while a base recomposes (measured: 5 ms raised p95 by ~4 ms).
        /// </summary>
        public double SliceBudgetMs = 2.5;
        readonly Dictionary<int, Cell> backCells = new Dictionary<int, Cell>();
        // the one in-flight job's street layers and mesh builder, reused (the placement ghost keeps its own)
        GroundLayers pooledLayers;
        MeshBuilder streetBuilder;
        IEnumerator<bool> composeJob;
        bool sliceActive;
        long sliceDeadline, sliceStart, frameDeadline;
        double jobPriorMs;
        int jobFrames;
        readonly List<int> jobCells = new List<int>();

        /// <summary>Diagnostics: the longest compose time spent in one frame (ms), jobs that spanned frames, the most frames one took.</summary>
        public double ComposeSliceMsMax;
        public int ComposeJobsSliced, ComposeJobFramesMax;
        /// <summary>Diagnostics: the longest single base compound stage (ms): road network, its drawing, presentation, development, old-town blocks.</summary>
        public readonly double[] BaseStageMsMax = new double[5];

        /// <summary>The frame's compose budget is spent (always false outside a sliced job).</summary>
        bool ComposeOverBudget => sliceActive && System.Diagnostics.Stopwatch.GetTimestamp() > sliceDeadline;

        /// <summary>Compose time of the current job so far (ms), counting only the frames' active slices.</summary>
        double ComposeActiveMs() => jobPriorMs + (System.Diagnostics.Stopwatch.GetTimestamp() - sliceStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        Cell GetBackCell(int id)
        {
            if (!backCells.TryGetValue(id, out var cell)) backCells[id] = cell = CreateCell(false);
            return cell;
        }

        /// <summary>The back buffer is complete: it becomes the drawn cell, the old one the next back buffer.</summary>
        void PresentBackCell(int id)
        {
            var next = backCells[id];
            if (cells.TryGetValue(id, out var shown)) backCells[id] = shown; else backCells.Remove(id);
            cells[id] = next;
            CitySink.Value++;   // client phase 3: merged regions re-gather (CityRenderer.Regions.cs)
        }

        void DisposeBackCells()
        {
            foreach (var c in backCells.Values) DisposeCell(c);
            backCells.Clear();
        }

        /// <summary>Drop a job in progress (a new world): nothing it built is kept.</summary>
        void AbandonComposeJob()
        {
            composeJob = null;
            jobCells.Clear();
            instanceTap = null;
            if (streetGeometry != null) streetGeometry.Tap = null;
            sliceActive = false;
        }

        /// <summary>Run the job in progress within this frame's budget; true when there is none left (more may start).</summary>
        bool ResumeComposeJob()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            frameDeadline = now + (long)(FrameSliceMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            if (composeJob == null) return true;
            if (PerfFlags.LegacyCompose) { sliceActive = false; Drain(); return true; }
            BeginSlice(now, frameDeadline);
            jobFrames++;
            bool done = Advance();
            EndSlice();
            return done;
        }

        void BeginSlice(long start, long deadline) { sliceActive = true; sliceStart = start; sliceDeadline = deadline; }

        void EndSlice()
        {
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - sliceStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            jobPriorMs += ms;
            if (ms > ComposeSliceMsMax) ComposeSliceMsMax = ms;
            if (lastSliceFrame != Time.frameCount) { lastSliceFrame = Time.frameCount; LastSliceMs = 0; LastStepMs = 0; LastStepGc = 0; }
            LastSliceMs += ms;
            sliceActive = false;
        }

        /// <summary>fb/lateperf2 (diagnostics): compose time spent this frame, its longest single step and the collections
        /// that finished inside that step, for the soak's hitch lines.</summary>
        public double LastSliceMs, LastStepMs;
        public int LastStepGc;
        int lastSliceFrame = -1;
        public int LastSliceFrame => lastSliceFrame;

        bool TimedStep()
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            int g = System.GC.CollectionCount(0);
            bool more = composeJob.MoveNext();
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (lastSliceFrame != Time.frameCount) { lastSliceFrame = Time.frameCount; LastSliceMs = 0; LastStepMs = 0; LastStepGc = 0; }
            if (ms > LastStepMs) { LastStepMs = ms; LastStepGc = System.GC.CollectionCount(0) - g; }
            return more;
        }

        /// <summary>Step the job until it yields over budget or ends; true when it ended.</summary>
        bool Advance()
        {
            while (TimedStep()) if (ComposeOverBudget) return false;
            composeJob = null;
            if (jobFrames > 1) ComposeJobsSliced++;
            if (jobFrames > ComposeJobFramesMax) ComposeJobFramesMax = jobFrames;
            return true;
        }

        void Drain() { while (composeJob != null && composeJob.MoveNext()) { } composeJob = null; }

        /// <summary>
        /// The sliced form of the compose loop in <see cref="Update"/>: the nearest dirty cells in order, each run as a
        /// job until the frame's budget is spent; a job left unfinished continues next frame (<see cref="ResumeComposeJob"/>).
        /// </summary>
        void ScheduleSliced(int n, Landscape.TerrainRenderer terrain, float clock, long frameStart)
        {
            // one budget per frame, shared with the job resumed at the start of Update
            long deadline = frameDeadline != 0 ? frameDeadline : frameStart + (long)(FrameSliceMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            for (int k = 0; k < n; k++)
            {
                if (System.Diagnostics.Stopwatch.GetTimestamp() > deadline) break;
                jobCells.Clear();
                int c = scratch[k];
                jobCells.Add(c);
                // coupled base cells go together (see the legacy loop): all of them leave the dirty set now
                if (baseCells.Contains(c))
                    while (k + 1 < n && baseCells.Contains(scratch[k + 1])) jobCells.Add(scratch[++k]);
                NoteJob(c);   // R37/R41: what the job draws (preemption and the catch-up budget, CityRenderer.Patches.cs)
                foreach (int id in jobCells) { dirty.Remove(id); urgent.Remove(id); }
                composeJob = ComposeJob(new List<int>(jobCells), terrain, clock);
                jobPriorMs = 0; jobFrames = 1;
                BeginSlice(System.Diagnostics.Stopwatch.GetTimestamp(), deadline);
                bool done = Advance();
                EndSlice();
                if (!done) return;
            }
        }

        /// <summary>One or more cells composed in order, with the per-cell base accounting of the legacy loop.</summary>
        IEnumerator<bool> ComposeJob(List<int> ids, Landscape.TerrainRenderer terrain, float clock)
        {
            foreach (int c in ids)
            {
                double composeStart = ComposeActiveMs();
                var steps = ComposeSteps(c, terrain, true);
                while (steps.MoveNext()) yield return false;
                float ms = (float)(ComposeActiveMs() - composeStart);
                if (baseCells.Contains(c))
                {
                    BaseCellComposes++; BaseCellComposeMsTotal += ms; BaseCellComposeMsMax = Mathf.Max(BaseCellComposeMsMax, ms);
                    // a recompose costing ms (of compose work, not of waiting frames) holds the next one back ms x 0.05 s
                    if (baseComposedOnce.Contains(c)) baseHold = Mathf.Clamp(ms * .05f, 0f, 4f);
                    baseComposedOnce.Add(c);
                    // the hold runs from when the compose finished, not from when its job started frames ago
                    // (a slow sliced job otherwise let the next base recompose start almost at once)
                    lastBaseCompose = Time.realtimeSinceStartup;
                }
                else PlainComposeMsMax = System.Math.Max(PlainComposeMsMax, ms);
            }
        }

        /// <summary>
        /// A cell's composition as resumable steps. Sliced, it is built into the cell's back buffer, yielding whenever
        /// the frame's compose budget is spent, and the finished cell replaces the drawn one in one step; unsliced it
        /// composes straight into the drawn cell exactly as before.
        /// </summary>
        IEnumerator<bool> ComposeSteps(int cellId, Landscape.TerrainRenderer terrain, bool sliced)
        {
            Recomposed++;
            var cell = sliced ? GetBackCell(cellId) : GetCell(cellId);
            current = cell;
            cell.Flags.Clear();
            BeginCellRecord(cell, cellId);   // R37/R41: building keys and instance ranges (CityRenderer.Patches.cs)
            foreach (var b in cell.Batches) b.Clear();
            BeginStreetMesh();
            // perf pass 2 (GC): a sliced compose draws its quads into a pooled set of layer lists, not fresh ones
            if (sliced) { pooledLayers ??= new GroundLayers(); pooledLayers.Reset(); streetGeometry = pooledLayers; }
            bmin = new float3(1e9f); bmax = new float3(-1e9f);
            var g = world.Grid;
            double tp0 = ComposeActiveMs();
            int cs = WorldModel.ChunkSize, cx = cellId % world.ChunksW, cy = cellId / world.ChunksW;
            // streets and bridges of the cell's hexes (each edge drawn by its lower-index end), replayed from the
            // street cache while nothing they read has changed (CityRenderer.StreetCache.cs)
            if (!Showcase) { var streets = ComposeCellStreetsSteps(cellId); while (streets.MoveNext()) yield return false; }
            HexLoopMs[0] += ComposeActiveMs() - tp0;
            for (int lr = 0; lr < cs; lr++)
            {
                for (int lq = 0; lq < cs; lq++)
                {
                    int q = cx * cs + lq, r = cy * cs + lr;
                    if (q >= g.W || r >= g.H) continue;
                    int t = r * g.W + q;
                    if (world.Known[t] == 0) continue;
                    if (world.Road[t] != 0 && world.IsUrban(t) && !ActionRts && !Showcase) StreetLife(t);
                    if (world.IsUrban(t) && !hasBuildingAt(t) && !Ruins.ContainsKey(t) && !world.IsSea(t) && !world.IsLake(t)
                        && !ActionRts && !Showcase) Infill(t);
                    long th2 = System.Diagnostics.Stopwatch.GetTimestamp();
                    ComposeOldWorld(t);
                    long th3 = System.Diagnostics.Stopwatch.GetTimestamp();
                    terrain.SetBlocked(t, IsBlocked(t));
                    long th4 = System.Diagnostics.Stopwatch.GetTimestamp();
                    double kk = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    HexLoopMs[1] += (th3 - th2) * kk; HexLoopMs[2] += (th4 - th3) * kk;
                    NoteSlow("oldworld", (th3 - th2) * kk); NoteSlow("blocked", (th4 - th3) * kk);   // fb/lateperf2 diagnostics
                }
                if (ComposeOverBudget) yield return false;
            }
            double tp1 = ComposeActiveMs();
            if (ActionRts)
            {
                // copies: the site and building tables may change between the frames of a sliced compose
                var sites = new List<ObjectiveSite>();
                foreach (var site in objectiveByTile.Values) if (site.IsBase && world.ChunkOf(site.Tile) == cellId) sites.Add(site);
                foreach (var site in sites)
                {
                    var district = ComposeCityDistrictSteps(site);
                    while (district.MoveNext()) yield return false;
                    if (ComposeOverBudget) yield return false;
                }
            }
            double tp2 = ComposeActiveMs();
            if (ActionRts) foreach (var pickup in pickups.Values)
                if (world.ChunkOf(pickup.Tile) == cellId) MaterialsPickup(pickup);
            if (Showcase) ComposeShowcaseStreets(cellId);
            var buildings = new List<BuildingRecord>();
            foreach (var b in structures.Buildings.Values)
                if (b.Tile >= 0 && b.Tile < g.N && world.ChunkOf(b.Tile) == cellId && world.Known[b.Tile] != 0) buildings.Add(b);
            foreach (var b in buildings)
            {
                int spanBatches = SpanBegin(cell);
                ComposeBuilding(b);
                SpanEnd(cell, b, spanBatches);
                if (b.Done && !ActionRts && !Showcase) DistrictLinks(b.Tile);
                if (ComposeOverBudget) yield return false;
            }
            double tp3 = ComposeActiveMs();
            cell.Any = false;
            foreach (var batch in cell.Batches) if (batch.Count > 0) cell.Any = true;
            var finish = FinishStreetMeshSteps(cell, sliced);
            while (finish.MoveNext()) yield return false;
            double tp4 = ComposeActiveMs();
            ComposeMs[0] += tp1 - tp0; ComposeMs[1] += tp2 - tp1; ComposeMs[2] += tp3 - tp2; ComposeMs[3] += tp4 - tp3;
            var bounds = new Bounds();
            if (cell.Any) bounds.SetMinMax(new Vector3(bmin.x, bmin.y - 0.2f, bmin.z), new Vector3(bmax.x, bmax.y + 0.2f, bmax.z));
            cell.Bounds = bounds;
            foreach (var batch in cell.Batches) { batch.Bounds = bounds; batch.MarkDirty(); }
            if (sliced) { long pb0 = System.Diagnostics.Stopwatch.GetTimestamp(); PresentBackCell(cellId); NoteSlow("present", (System.Diagnostics.Stopwatch.GetTimestamp() - pb0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); }
            patchScan = true;   // R37/R41: patches of this cell's buildings are reconciled with what it now draws
        }

        /// <summary>The cell's street mesh: the draped quads walked in slices, then one mesh build.</summary>
        IEnumerator<bool> FinishStreetMeshSteps(Cell cell, bool sliced)
        {
            if (!sliced) { FinishStreetMesh(cell); yield break; }
            cell.StreetBatch?.Dispose();
            cell.StreetBatch = null;
            if (cell.Streets != null) Object.Destroy(cell.Streets);
            cell.Streets = null;
            if (streetQuads == 0) yield break;
            var geometry = streetGeometry;
            var builder = streetBuilder ??= new MeshBuilder();
            builder.Clear();
            int n = 0;
            foreach (var layer in geometry.Layers)
                for (int i = 0; i < layer.Count; i++)
                {
                    var q = layer[i];
                    builder.Surface(q.Surface).Quad(q.A, q.B, q.C, q.D, q.Color);
                    // the layer lists belong to this job's geometry alone, so they cannot change while it waits
                    if ((++n & 255) == 0 && ComposeOverBudget) yield return false;
                }
            long fb0 = System.Diagnostics.Stopwatch.GetTimestamp();
            cell.Streets = builder.Build("Continuous streets and pavements");
            NoteSlow("streetmesh", (System.Diagnostics.Stopwatch.GetTimestamp() - fb0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);   // fb/lateperf2 diagnostics
            builder.Clear();
            cell.StreetBatch = new InstanceBatch(cell.Streets, GroundOverlayMaterial, 1)
            { Bounds = cell.Streets.bounds, Shadows = ShadowCastingMode.Off };
            cell.StreetBatch.Add(InstanceData.TRS(float3.zero, 0, new float3(1), new float4(1, 1, 1, 0)));
            bmin = math.min(bmin, (float3)cell.Streets.bounds.min);
            bmax = math.max(bmax, (float3)cell.Streets.bounds.max);
            cell.Any = true;
        }

        /// <summary>The cell's road hexes' streets, composed or replayed hex by hex, yielding between hexes.</summary>
        IEnumerator<bool> ComposeCellStreetsSteps(int cellId)
        {
            var g = world.Grid;
            int cs = WorldModel.ChunkSize, cx = cellId % world.ChunksW, cy = cellId / world.ChunksW;
            ulong sites = BaseSitesKey();
            for (int lr = 0; lr < cs; lr++)
                for (int lq = 0; lq < cs; lq++)
                {
                    int q = cx * cs + lq, r = cy * cs + lr;
                    if (q >= g.W || r >= g.H) continue;
                    int t = r * g.W + q;
                    if (world.Known[t] == 0 || world.Road[t] == 0) { streetCache.Remove(t); continue; }
                    ulong key = HexStreetKey(t, sites);
                    if (streetCache.TryGetValue(t, out var rec) && rec.Key == key && !PerfFlags.LegacyStreets)
                    {
                        foreach (var (part, data) in rec.Instances)
                        {
                            if (part >= current.Batches.Length) EnsureModelBatches(current);
                            current.Batches[part].Add(data);
                        }
                        streetGeometry.Replay(rec.Quads);
                        streetQuads += rec.QuadCount;
                        if (rec.Min.x <= rec.Max.x) { bmin = math.min(bmin, rec.Min); bmax = math.max(bmax, rec.Max); }
                        StreetsReplayed++;
                        continue;
                    }
                    if (rec != null) for (int i = 0; i < StreetKeyParts; i++) if (rec.Parts[i] != streetParts[i]) StreetMissBy[i]++;
                    rec = new StreetRecord { Key = key };
                    System.Array.Copy(streetParts, rec.Parts, StreetKeyParts);
                    var outerMin = bmin; var outerMax = bmax;
                    bmin = new float3(1e9f); bmax = new float3(-1e9f);
                    int quads0 = streetQuads;
                    instanceTap = rec.Instances;
                    streetGeometry.Tap = rec.Quads;
                    long st0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    ComposeStreets(t);
                    NoteSlow("street", (System.Diagnostics.Stopwatch.GetTimestamp() - st0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);   // fb/lateperf2 diagnostics
                    instanceTap = null;
                    streetGeometry.Tap = null;
                    rec.Min = bmin; rec.Max = bmax; rec.QuadCount = streetQuads - quads0;
                    bmin = math.min(outerMin, bmin); bmax = math.max(outerMax, bmax);
                    streetCache[t] = rec;
                    StreetsBuilt++;
                    if (ComposeOverBudget) yield return false;   // between hexes: no record is open here
                }
        }

        /// <summary>
        /// A base compound (CityRenderer.Rings.cs ComposeCityDistrict) as stages: road network, its drawing, the
        /// presentation, the passive development and the old town's blocks, yielding between them when the budget is
        /// spent. The compound's record stays open across those frames; the placement ghost saves and restores it
        /// (CityRenderer.Catalog.cs SetGhost).
        /// </summary>
        IEnumerator<bool> ComposeCityDistrictSteps(ObjectiveSite site)
        {
            if (site.Parcels == null || site.Parcels.Length < MinRingParcels) yield break;
            // sockets in ring order (3, 5 or 7 open by tier; the server may send any count up to the ring size)
            var lots = site.Parcels.Where(p => p.Id > 0).OrderBy(p => p.Id).ToArray();
            if (lots.Length < MinRingParcels - 1 || lots.Length > 12) yield break;
            // The compound only changes with its own state (CityRenderer.BaseCache.cs): shells, damage and units
            // inside the cell replay the recorded compound instead of composing it again.
            ulong key = BaseSignature(site, lots);
            if (RoadCurve.CompoundLanes.ContainsKey(site.Id) && ReplayBase(site.Id, key)) yield break;
            var record = BeginBaseRecord(key, out var outerMin, out var outerMax, out int flagStart);
            var origin = new float2(site.X, site.Z);
            var nodes = lots.Select(p => origin + (new float2(p.X, p.Z) - origin) * .57f).ToArray();
            // a destroyed base keeps its paved roads and pads (scorched by DestroyedBaseGround), not an abandoned town's wear
            bool restored = site.Headquarters != 0 || DestroyedLook(site);
            double s0 = ComposeActiveMs();
            var network = BuildCompoundRoadNetwork(site, lots, nodes);
            // published for the road queries (trench crossings follow the roads actually drawn)
            var lanes = network.Where(r => r.Apron == 0).Select(r => new RoadCurve.Lane { Points = r.Points, Half = Mathf.Max(r.Width, r.EndWidth) * .5f }).ToArray();
            // a recompose usually rebuilds the same lanes: only a real change re-runs what follows the lanes
            // (the warzone's trench road gaps rebuild the whole battlefield on LaneRevision)
            bool lanesChanged = !RoadCurve.CompoundLanes.TryGetValue(site.Id, out var previousLanes) || !RoadCurve.SameLanes(previousLanes, lanes);
            if (PerfFlags.LegacyBaseKey || lanesChanged) RoadCurve.LaneRevision++;
            RoadCurve.CompoundLanes[site.Id] = lanes;
            // defenses near the compound stand beside its roads (RoadsidePosition): those composed in other cells
            // before these lanes existed (or changed) take their roadside place on their cell's next compose
            if (lanesChanged) DirtyRoadsideDefenses(site);
            double s1 = ComposeActiveMs(); NoteBaseStage(0, s1 - s0);
            if (ComposeOverBudget) yield return false;
            s1 = ComposeActiveMs();
            { var draw = DrawCompoundRoadNetworkSteps(network, restored); while (draw.MoveNext()) yield return false; }
            double s2 = ComposeActiveMs(); NoteBaseStage(1, s2 - s1);
            if (ComposeOverBudget) yield return false;
            s2 = ComposeActiveMs();
            { var presentation = ComposeBasePresentationSteps(site, lots, nodes); while (presentation.MoveNext()) yield return false; }
            double s3 = ComposeActiveMs(); NoteBaseStage(2, s3 - s2);
            if (ComposeOverBudget) yield return false;
            s3 = ComposeActiveMs();
            ComposeBaseDevelopment(site, lots);   // passive development outside the foundation (decoration only)
            double s4 = ComposeActiveMs(); NoteBaseStage(3, s4 - s3);
            if (ComposeOverBudget) yield return false;
            s4 = ComposeActiveMs();
            // A held base keeps clean sockets; only an unclaimed compound still shows the old town's ruins.
            bool held = site.Headquarters != 0 && site.Owner >= 0;
            for (int i = 0; i < lots.Length && !held; i++)
            {
                var parcel = lots[i];
                bool occupied = structures.Buildings.Values.Any(b => b.City == site.Id && b.Slot == parcel.Id);
                if (occupied) continue;
                DestroyedBaseParcel(parcel, site);   // allruins: a burnt shell, rubble or a bare pad (CityRenderer.DestroyedBase.cs)
            }
            NoteBaseStage(4, ComposeActiveMs() - s4);
            EndBaseRecord(site.Id, record, outerMin, outerMax, flagStart);
        }

        /// <summary>CityRenderer.RoadConnections.cs DrawCompoundRoadNetwork as resumable steps (between road segments).</summary>
        IEnumerator<bool> DrawCompoundRoadNetworkSteps(List<CompoundRoute> routes, bool restored)
        {
            // A small spatial hash clips verges at REAL junction mouths. Sidewalks
            // follow the union's edge instead of continuing across an intersecting lane.
            const float cell = .35f;
            var buckets = new Dictionary<long, List<(int route, int segment)>>();
            long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
            for (int r = 0; r < routes.Count; r++) for (int k = 0; k + 1 < routes[r].Points.Length; k++)
            {
                var route = routes[r]; var a = route.Points[k]; var b = route.Points[k + 1];
                float half = Mathf.Max(RouteHalf(route, k), RouteHalf(route, k + 1)) + .025f;
                int2 lo = (int2)math.floor((math.min(a, b) - half) / cell), hi = (int2)math.floor((math.max(a, b) + half) / cell);
                for (int x = lo.x; x <= hi.x; x++) for (int z = lo.y; z <= hi.y; z++)
                { long key = Key(x, z); if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<(int, int)>(); list.Add((r, k)); }
            }
            bool CrossesLane(float2 point, int own)
            {
                var key = (int2)math.floor(point / cell);
                if (!buckets.TryGetValue(Key(key.x, key.y), out var list)) return false;
                foreach (var segment in list)
                {
                    if (segment.route == own) continue;
                    var route = routes[segment.route]; var a = route.Points[segment.segment]; var delta = route.Points[segment.segment + 1] - a;
                    float t = math.saturate(math.dot(point - a, delta) / Mathf.Max(.000001f, math.lengthsq(delta)));
                    if (math.distance(point, a + delta * t) < RouteHalf(route, segment.segment + t) + .018f) return true;
                }
                return false;
            }
            for (int r = 0; r < routes.Count; r++)
            {
                var route = routes[r];
                if (route.Apron > 0)
                {
                    // under the carriageways (lift below 0), in the ring road's asphalt
                    var tone = restored ? route.BaseColor : math.lerp(route.BaseColor, new float3(.36f, .35f, .31f), .30f);
                    GroundDisc(route.Points[0], route.Apron, float.NegativeInfinity, -.0006f, tone, restored ? Yard2(SurfaceKind.Asphalt) : SurfaceKind.Asphalt);
                    if (ComposeOverBudget) yield return false;   // fb/lateperf: a junction disc is a few hundred draped quads
                    continue;
                }
                if (!restored && route.Lot >= 0) { LotApron(route); if (ComposeOverBudget) yield return false; continue; }   // env-art
                if (route.Country)
                {
                    // shoreline roads pass (2026-12-23): a dirt lane to the base, in the country road bands (SERoads.hlsl: verge,
                    // ruts, grassy crown), leaving the hub's asphalt mouth rather than starting inside it
                    float h = route.Width * .5f;
                    for (int k = 0; k + 1 < route.Points.Length; k++)
                    {
                        if (math.distance(route.Points[k], route.Points[0]) < .12f) continue;
                        var a = route.Points[k]; var b = route.Points[k + 1]; var sa = RouteSide(route, k); var sb = RouteSide(route, k + 1);
                        CompoundBand(a, b, sa, sb, -h * 2f, h * 2f, -h * 2f, h * 2f, -.003f, VergeColor(StreetStyle.Rural), RoadSurface(SurfaceKind.Soil, RoadVerge));
                        CompoundBand(a, b, sa, sb, -h, h, -h, h, 0, route.EndColor, RoadSurface(SurfaceKind.Soil, 0));
                        if (ComposeOverBudget) yield return false;
                    }
                    continue;
                }
                // fb/baseground: a held base's lanes are drawn in segments of about .12 (one centre-line dash each, SE_BaseYard2)
                int stride = Scheme && restored ? LaneStride(route) : 1;
                for (int k = 0; k + 1 < route.Points.Length; k += stride)
                {
                    int k1 = Mathf.Min(k + stride, route.Points.Length - 1);
                    var a = route.Points[k]; var b = route.Points[k1]; var sa = RouteSide(route, k); var sb = RouteSide(route, k1);
                    float ha = RouteHalf(route, k), hb = RouteHalf(route, k1), t = (k + k1) * .5f / (route.Points.Length - 1);
                    var color = math.lerp(route.BaseColor, route.EndColor, math.smoothstep(.3f, 1, t));
                    if (!restored) color = math.lerp(color, new float3(.36f, .35f, .31f), route.Surface == SurfaceKind.Asphalt ? .30f : .55f);   // env-art: dusty, weathered lot aprons
                    // base-art 2026-12-13: a held base's lanes are weathered yard roads (kerbed causeways, worn asphalt)
                    CompoundBand(a, b, sa, sb, -ha, ha, -hb, hb, 0, color, restored ? Yard2(route.Surface, LaneBit) : route.Surface);
                    if (!restored && ha > .05f) StreetWear(a, b, sa, sb, math.min(ha, hb), 0);   // env-art: abandoned streets and aprons
                    if (ComposeOverBudget) yield return false;
                    if (!route.Pavement) continue;
                    float pavement = math.lerp(.05f, route.EndPavement, math.smoothstep(.65f, 1, t));
                    if (pavement < .003f) continue;
                    // base-art 2026-12-13: held-base verges are dirty kerb concrete, not the palest strip on the map
                    // fb/baseground: in the compound scheme the pavements are the aprons' concrete and the kerbs its kerb stone
                    var verge = restored ? (Scheme ? ApronConcrete * .97f : new float3(.47f, .465f, .44f)) : new float3(.55f, .56f, .52f);
                    var kerb = restored ? (Scheme ? KerbConcrete : new float3(.54f, .535f, .50f)) : new float3(.63f, .64f, .59f);
                    var vergeKind = restored ? Yard2(SurfaceKind.Concrete) : SurfaceKind.Concrete;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var middle = (a + b + (sa * (ha + .025f) + sb * (hb + .025f)) * side) * .5f;
                        if (CrossesLane(middle, r)) continue;
                        CompoundBand(a, b, sa, sb, side * ha, side * (ha + pavement), side * hb, side * (hb + pavement), .0045f, verge, vergeKind);
                        CompoundBand(a, b, sa, sb, side * ha, side * (ha + .006f), side * hb, side * (hb + .006f), .0055f, kerb, vergeKind);
                    }
                }
            }
        }

        /// <summary>
        /// env-art 2026-12-12: in an unheld compound the docking causeway from the ring road to a socket is not a clean
        /// concrete slab but whatever the old town left there, hashed per lot (stable across recomposes): a broken flagged
        /// forecourt with slabs missing, a rutted earth track, a narrow garden footpath through the turf, or a plot strewn
        /// with rubble. A few quads and at most five instances per lot.
        /// </summary>
        void LotApron(CompoundRoute route)
        {
            var pts = route.Points;
            int n = pts.Length;
            var end = pts[n - 1];
            uint key = unchecked((uint)((int)math.floor(end.x * 61.7f) * 73856093 + (int)math.floor(end.y * 59.3f) * 19349663 + route.Lot * 83492791));
            float R(int i) { uint x = key + (uint)i * 2654435761u; x = (x ^ (x >> 13)) * 1274126177u; return ((x ^ (x >> 16)) & 0xffff) / 65536f; }
            float pick = R(0);
            var earth = new float3(.39f, .34f, .27f) * (.92f + R(1) * .14f);
            if (pick < .32f)
            {
                // forecourt: old flags in bands across the run, some lifted or gone (earth shows), a weathered grey
                var flag = new float3(.38f, .36f, .32f) * (.9f + R(2) * .12f);
                for (int k = 0; k + 1 < n; k++)
                {
                    float ha = RouteHalf(route, k) * .95f, hb = RouteHalf(route, k + 1) * .95f;
                    var sa = RouteSide(route, k); var sb = RouteSide(route, k + 1);
                    float r = R(10 + k);
                    if (r < .35f) CompoundBand(pts[k], pts[k + 1], sa, sb, -ha * .8f, ha * .7f, -hb * .7f, hb * .8f, .0004f, earth, SurfaceKind.Soil);
                    else CompoundBand(pts[k], pts[k + 1], sa, sb, -ha, ha, -hb, hb, .0004f, flag * (.88f + r * .2f), SurfaceKind.Concrete);
                }
                StreetWear(pts[0], pts[n / 2], RouteSide(route, 0), RouteSide(route, n / 2), RouteHalf(route, 0), .0004f);
            }
            else if (pick < .58f)
            {
                // a rutted earth track: two darker wheel ruts in a strip of packed soil
                for (int k = 0; k + 1 < n; k++)
                {
                    var sa = RouteSide(route, k); var sb = RouteSide(route, k + 1);
                    float w = .062f + R(30 + k) * .012f;
                    CompoundBand(pts[k], pts[k + 1], sa, sb, -w, w, -w, w, .0004f, earth, SurfaceKind.Soil);
                    for (int s = -1; s <= 1; s += 2)
                        CompoundBand(pts[k], pts[k + 1], sa, sb, s * .030f - .009f, s * .030f + .009f, s * .030f - .009f, s * .030f + .009f, .0007f, earth * .74f, SurfaceKind.Soil);
                }
            }
            else if (pick < .80f)
            {
                // a garden footpath through the turf, wavering a little
                float sway = (R(3) - .5f) * .05f;
                for (int k = 0; k + 1 < n; k++)
                {
                    var sa = RouteSide(route, k); var sb = RouteSide(route, k + 1);
                    float oa = sway * math.sin(k * .55f), ob = sway * math.sin((k + 1) * .55f);
                    CompoundBand(pts[k], pts[k + 1], sa, sb, oa - .022f, oa + .022f, ob - .022f, ob + .022f, .0004f, earth * 1.08f, SurfaceKind.Soil);
                }
            }
            else
            {
                // a plot strewn with rubble: trampled soil and broken brick and concrete thrown out of the house
                for (int k = n / 3; k + 1 < n; k++)
                {
                    float ha = RouteHalf(route, k) * .9f, hb = RouteHalf(route, k + 1) * .9f;
                    CompoundBand(pts[k], pts[k + 1], RouteSide(route, k), RouteSide(route, k + 1), -ha, ha, -hb, hb, .0004f, earth * .95f, SurfaceKind.Soil);
                }
                var side = RouteSide(route, n - 1);
                for (int i = 0; i < 5; i++)
                {
                    var q = math.lerp(pts[n / 3], end, .25f + R(40 + i) * .75f) + side * (R(50 + i) - .5f) * .22f;
                    float size = .022f + R(60 + i) * .03f;
                    bool brick = R(70 + i) < .6f;
                    Put(brick ? Part.Brick : Part.Concrete, new float3(q.x, Ground(q.x, q.y) - .005f, q.y), R(80 + i) * 6.28f,
                        new float3(size, size * (.4f + R(90 + i) * .3f), size * .8f), brick ? new float3(.58f, .38f, .29f) : new float3(.56f, .54f, .49f));
                }
            }
        }

        /// <summary>CityRenderer.BasePresentation.cs ComposeBasePresentation as resumable steps (after the foundation, after each socket).</summary>
        IEnumerator<bool> ComposeBasePresentationSteps(ObjectiveSite site, BaseParcel[] lots, float2[] nodes)
        {
            bool held = site.Headquarters != 0 && site.Owner >= 0;
            if (!held && DestroyedLook(site)) { var razed = DestroyedBaseGroundSteps(site, lots, nodes); while (razed.MoveNext()) yield return false; }
            if (!held) yield break;
            var origin = new float2(site.X, site.Z);
            float memory = site.Memory ? .62f : 1f;
            var team = CivColor(site.Owner).xyz;
            int tier = Mathf.Clamp(Mathf.Max(site.Tier, 1), 1, 3);
            float glow = site.Memory ? 0f : 1f;
            float foundation = FoundationRadius(origin, lots);

            // fb/baseground: the gravel hardstand and the plaza in the compound's one material scheme (CityRenderer.BaseGround.cs)
            double q0 = ComposeActiveMs();
            if (Scheme) { var hardstand = BaseHardstandSteps(site, origin, nodes, foundation, tier, team, glow, memory); while (hardstand.MoveNext()) yield return false; }
            else
            {
            // the shared round foundation, its kerb and a darker skirt where it meets the land
            // base-art 2026-12-13: weathered yard slab (SEBaseYard.hlsl) whose rim breaks up into gravel and dirt over the
            // terrain's verge instead of a kerbed disc ending in a hard circle
            GroundSector(origin, 0, foundation - .14f, 0, 2 * math.PI, -.0050f, FoundationConcrete * memory, Yard(SurfaceKind.Concrete));
            GroundBand(origin, foundation - .40f, foundation + .16f, -.0049f, FoundationConcrete * memory, Yard(SurfaceKind.Concrete, EdgeBit));

            // the hub: plaza, a dark collar round the HQ podium, the team ring and lamps
            GroundSector(origin, 0, .92f, 0, 2 * math.PI, -.0035f, FoundationConcrete * .95f * memory, Yard(SurfaceKind.Concrete));
            GroundSector(origin, .62f, .70f, 0, 2 * math.PI, -.0030f, PaintDark * 1.6f * memory, Yard(SurfaceKind.Asphalt));
            // base-art 2026-12-12/13: a worn, chipped painted line, mostly gone grey (bases read toy-like); ownership reads
            // from the flags, the insignia and the territory border
            GroundSector(origin, .735f, .752f, 0, 2 * math.PI, -.0015f, math.lerp(team, new float3(.62f, .60f, .55f), .55f) * memory, Yard(SurfaceKind.Plain));
            for (int k = 0; k < 8; k++)
            {
                float a = k * math.PI * .25f + math.PI * .125f;
                GroundLight(origin + Polar(a) * .87f, a, new float3(.026f, .010f, .026f), new float3(1f, .86f, .62f), .45f * glow);
            }
            }

            NotePresent(0, ComposeActiveMs() - q0);
            if (ComposeOverBudget) yield return false;
            double q1 = ComposeActiveMs();
            var occupants = new Dictionary<int, BuildingRecord>();
            foreach (var b in structures.Buildings.Values) if (b.City == site.Id && b.Slot > 0) occupants[b.Slot] = b;
            float hubY = BuildingDatum(origin.x, origin.y, site.Parcels[0].Yaw);
            // The server opens sockets in (parcel tier, ring index) order, `capacity` of them: 3 / 5 / 7 by base tier.
            // A socket's rank in that order says from which base tier it opens; one past the last tier never does.
            var order = (BaseParcel[])lots.Clone();
            System.Array.Sort(order, (a, b) => a.Tier != b.Tier ? a.Tier.CompareTo(b.Tier) : a.Id.CompareTo(b.Id));
            int RankOf(int id) { for (int r = 0; r < order.Length; r++) if (order[r].Id == id) return r; return order.Length; }
            int capacity = site.Capacity > 0 ? site.Capacity : 0;
            NotePresent(1, ComposeActiveMs() - q1);
            for (int i = 0; i < lots.Length; i++)
            {
                double q2 = ComposeActiveMs();
                var lot = lots[i];
                var center = new float2(lot.X, lot.Z);
                bool built = occupants.TryGetValue(lot.Id, out var building);
                int rank = RankOf(lot.Id);
                int needs = capacity > 0 ? (rank < 3 ? 1 : rank < 5 ? 2 : rank < 7 ? 3 : 0) : (lot.Tier <= 3 ? lot.Tier : 0);
                bool open = capacity > 0 ? rank < capacity : lot.Tier <= tier;
                float w = lot.Width > .1f ? lot.Width : .95f, d = lot.Depth > .1f ? lot.Depth : .88f;
                float alt = (i % 2) * .0002f;
                // 0.9.0: a troop producer stands turned round (doors outwards, server actionBases.exitsOutward); its pad's
                // hazard threshold and the tier wall's gate follow the building's front, not the parcel's
                bool outward = built && building.HasYaw && math.cos(building.Yaw - lot.Yaw) < 0;
                if (Scheme)
                {
                    // fb/baseground: plots and spokes in the compound scheme (CityRenderer.BaseGround.cs)
                    if (built) SocketPadV2(center, lot.Yaw, w, d, building.Type, memory, alt, outward);
                    else if (open) OpenSocketV2(center, lot.Yaw, w, d, team, glow, memory, alt);
                    else if (needs > 0) LockedSocketV2(center, lot.Yaw, w, d, needs, memory, alt);
                    if (built || open) DockingSpoke(origin, nodes[i], hubY, team, built && building.Done, glow, memory);
                }
                else
                {
                if (built) SocketPad(center, lot.Yaw, w, d, building.Type, team, memory, alt, outward);
                else if (open) OpenSocket(center, lot.Yaw, w, d, team, glow, memory, alt);
                else if (needs > 0) LockedSocket(center, lot.Yaw, w, d, needs, memory, alt);
                // (2026-11-19: the identity glyph moved off the causeway onto the building's roof, CityRenderer.FacilityIdentity.cs)
                if (built || open) DockingArm(origin, nodes[i], hubY, team, built && building.Done, glow, memory);
                }
                // fb/baseclean (2026-12-24, user: "remove the barricades and the fake watch tower"): no tier walls behind the
                // sockets behind the sockets (barrier blocks, T-wall runs, watch towers): the city wall is the only perimeter
                NotePresent(2, ComposeActiveMs() - q2);
                if (ComposeOverBudget) yield return false;
            }

            double q3 = ComposeActiveMs();
            YardClutter(site, lots, origin, memory);   // base-art 2026-12-13
            BasePerimeter(site, lots, origin, foundation, tier, team, memory);   // R23: sandbags / barriers / bastion walls by tier
            NotePresent(3, ComposeActiveMs() - q3);

            // tier 3: plaza flags in the team colour
            if (tier >= 3)
            {
                var c = new Ctx { X = site.X, Z = site.Z, Yaw = site.Parcels[0].Yaw, Seed = site.Id * 31 + 7, Tint = new float3(memory),
                    Civ = team, Era = 1, Level = 1, Tier = tier, FixedGround = true, GroundY = Ground(site.X, site.Z) - .01f };
                for (int k = 1; k < 3; k++)   // the rear corners: the headquarters' own two flags stand at the front ones
                {
                    float a = k * math.PI * .5f + math.PI * .25f;
                    math.sincos(a, out float s, out float co);
                    Flag(c, s * .84f, co * .84f, .7f);
                }
            }
        }

        void NoteBaseStage(int k, double ms) { if (ms > BaseStageMsMax[k]) BaseStageMsMax[k] = ms; NoteSlow(BaseStageNames[k], ms); }
        static readonly string[] BaseStageNames = { "base:network", "base:roads", "base:presentation", "base:development", "base:ruins" };

        /// <summary>fb/lateperf2 (diagnostics): the slowest single piece of city work this frame (a building by type, a street
        /// hex, a base stage), for the soak's hitch lines.</summary>
        public string SlowWhat = ""; public double SlowMs; int slowFrame = -1;
        void NoteSlow(string what, double ms)
        {
            if (slowFrame != Time.frameCount) { slowFrame = Time.frameCount; SlowMs = 0; SlowWhat = ""; }
            if (ms > SlowMs) { SlowMs = ms; SlowWhat = what; }
        }
        public int SlowFrame => slowFrame;
        /// <summary>fb/lateperf diagnostics: the longest base presentation parts (hardstand total, occupants, one socket, perimeter).</summary>
        public readonly double[] PresentPartMax = new double[4];
        void NotePresent(int k, double ms) { if (ms > PresentPartMax[k]) PresentPartMax[k] = ms; }
    }
}
