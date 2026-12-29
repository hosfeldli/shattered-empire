using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/construct (2026-12-26, user: "work on the construction graphics and visuals, they should be improved"; scope:
    /// buildings going up, turrets and defences included). Every structure under construction, of any type, and every
    /// structural upgrade or level-up in progress, is drawn as one generic staged building site scaled to the structure's
    /// own bounds, so new models (the turret lane's turrets, any later facility) get it with no per-type work:
    /// <list type="number">
    /// <item><b>Survey and grading</b> (0-12 %): the plot is graded to bare earth and fenced with mesh panels; survey stakes
    /// and tape mark the footprint, an excavator digs the pit and throws spoil heaps.</item>
    /// <item><b>Foundations</b> (10-30 %): a rebar mat in the pit inside timber formwork, then the slab poured across it
    /// from one side while a mixer truck stands at the chute.</item>
    /// <item><b>Frame</b> (24-55 %): columns rise over the footprint (steel in primer from era 2, concrete before) with ring
    /// beams and floor slabs at each storey and rebar standing out of the column heads; scaffolding wraps the bounds bay by
    /// bay and lift by lift, a little ahead of the work, with braces and debris netting.</item>
    /// <item><b>Walls, floors, roof</b> (36-92 %): the finished structure itself is revealed from the ground up by a clip height
    /// (SE/InstancedLit, _SE_Build): raw concrete, timber formwork boards at the working edge and dark unfinished insides;
    /// the roof is the last thing to close. Turret heads are lowered onto their ring near the end.</item>
    /// <item><b>Finishing</b> (88-100 %): the raw tint gives way to the finished paint and the scaffold comes down from the top.
    /// At completion the rest of the scaffold drops, dust rolls off the site and the structure flashes (ConstructionFx).</item>
    /// </list>
    /// A tower crane slews over big sites, workers in hard hats and hi-vis vests hammer, carry boards and weld (sparks), and
    /// materials stand in stacks by the gate. A level or tier upgrade (econ <c>bu</c>, seen by everyone) stands the finished
    /// structure in the same scaffold, rising by quarters, with its workers, materials and (big buildings) crane.
    /// How it works: a site's finished look is composed once with the ordinary recipe (<see cref="ComposeBuilding"/>, detached
    /// like a building patch) and its instances kept; each refresh re-encodes them with the reveal height and draws them
    /// through copies of their materials with culling off (<see cref="BuildMaterial"/>). Site geometry is regenerated only
    /// when a site's shown progress or level of detail changes; the animated pieces (workers, crane, excavator, sparks) are
    /// rebuilt each frame for the nearest sites only. Far sites draw a handful of boxes. -perf-off construct: the old sites.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        public static bool ConstructionOn => !SE.Runtime.PerfFlags.OffConstruct;

        /// <summary>A construction effect for the bootstrap to play (map position; kind 0 weld sparks, 1 a dust puff, 2 a structure
        /// just completed, with its radius and owner; fixall: 3 hammering and 4 a crane winch, sounds only).</summary>
        public struct BuildFx { public float3 At; public int Kind, Owner; public float Radius; }
        /// <summary>Construction effects, drained by the bootstrap each frame.</summary>
        public readonly List<BuildFx> ConstructionFx = new List<BuildFx>();
        /// <summary>Diagnostics: sites tracked, sites with their finished look captured, static and dynamic instances.</summary>
        public int BuildSites, BuildCaptured, BuildStatic, BuildDynamic;

        enum Kit { Box, Concrete, Soil, Bay, BayBrace, Net, Fence, Mast, Slew, Hook, DigBase, DigTop, Mixer, Hut, StackA, StackB, StackC, WorkerA, WorkerB, WorkerC, WorkerD, Spoil, Truck, Wheel, Count }
        static readonly string[] KitModels = { null, null, null, "Cn_bay", "Cn_bay_brace", "Cn_net", "Cn_fence", "Cn_mast", "Cn_slew", "Cn_hook", "Cn_dig_base", "Cn_dig_top",
            "Cn_mixer", "Cn_hut", "Cn_stack_a", "Cn_stack_b", "Cn_stack_c", "Cn_worker_a", "Cn_worker_b", "Cn_worker_c", "Cn_worker_d", "Fw_spoil", "CargoTruck", "Wheel" };
        const float M = 1f / WorldScale.MetresPerUnit;   // kit models are in metres
        const int ItemCode = 1000, HeadCode = 1000000;
        const int Grid = 12;
        /// <summary>The graded pad's top over the floor (just over a paved plot's ground layer).</summary>
        const float PadLift = .013f, FieldPadLift = .0018f;
        /// <summary>fixall: the pit and the slab under the structure (and a strip round it) stand at the floor, not on the pad, so the
        /// rising structure shows down to its foot (the pad used to hide its lowest .013, 0.3 m, until completion).</summary>
        const float PitLift = .005f, PitStrip = .02f;   // the pit floor clears the base yard's paving (about .004 over the ground) by a hair
        /// <summary>The scaffold: its gap from the face, depth, bay length and lift height.</summary>
        const float ScafGap = .008f, ScafDepth = .8f * M, ScafBay = 2.5f * M, ScafLift = 2f * M;
        /// <summary>fixall: a field position's outline in polar form round its centre, PolarA angles by PolarL heights.</summary>
        const int PolarA = 48, PolarL = 16;

        /// <summary>
        /// fixall: one straight face of the structure's real footprint (the 12x12 occupancy mask, so an L-shaped or scattered
        /// facility is scaffolded round its own blocks, not a rectangle round all of them). Side 0/1: the -z/+z face (runs
        /// along x), 2/3: the -x/+x face; Face its coordinate, A0..B0 its extent along the face, A..B the scaffold's (out past
        /// a convex corner, short of a concave one).
        /// </summary>
        struct Run { public int Side; public float Face, A0, B0, A, B; }

        sealed class BuildSite
        {
            public int Id, Seed, Owner;
            public long Look;
            public bool Upgrade, Captured, Memory, Paused, Small, Big, Field;
            public int UpgradeStage;
            public float Target, Shown = -1f, GenShown = -2f;
            public int GenLod = -1, Lod = 2, Stamp;
            public float DoneAt = -1f, NextFx, NextWeld, NextHammer, NextCrane;   // completion time (teardown), -1 while building; sound and fx timers
            public bool ItemsGone;       // the cell (or its patch) now draws the finished structure itself
            public float X, Z, Yaw, Sn, Cs, Ox, Oz, HalfW, HalfD, Base, Top;
            public float3 Team;
            public int Era;
            public readonly float[] Height = new float[Grid * Grid];
            public readonly List<(int part, InstanceData data)> Items = new List<(int, InstanceData)>();
            public readonly List<float4> ItemBox = new List<float4>();   // per item: unity min y, max y (x, y)
            public readonly List<(int code, InstanceData data)> Static = new List<(int, InstanceData)>();
            public string Head; public float3 HeadPivot, HeadColor; public float HeadRest, HeadScale;
            public readonly List<Run> Runs = new List<Run>();   // fixall: the footprint's faces (scaffold, ring beams, workers)
            public float[] ROut, RIn;   // fixall: a field position's outline, outer and inner radius per angle and level (-1: none)
            public float PolarTop;      // the height of the top level
            public float3 Local(float lx, float lz, float y) { lx += Ox; lz += Oz; return new float3(X + lx * Cs + lz * Sn, y, Z - lx * Sn + lz * Cs); }
            public float TopAt(float lx, float lz)
            {
                int i = math.clamp((int)((lx + HalfW) / math.max(1e-4f, 2f * HalfW) * Grid), 0, Grid - 1);
                int k = math.clamp((int)((lz + HalfD) / math.max(1e-4f, 2f * HalfD) * Grid), 0, Grid - 1);
                return Height[k * Grid + i];
            }
        }

        readonly Dictionary<int, BuildSite> buildSites = new Dictionary<int, BuildSite>();
        /// <summary>fb/buildfeel: structures whose construction just finished (id, time), for the turret head waking; at most 64, pruned by AnimateTurrets.</summary>
        readonly Dictionary<int, float> JustBuilt = new Dictionary<int, float>();
        readonly List<int> buildGone = new List<int>();
        readonly List<BuildSite> buildQueue = new List<BuildSite>();
        readonly Dictionary<int, InstanceBatch> buildStatic = new Dictionary<int, InstanceBatch>();
        readonly Dictionary<int, InstanceBatch> buildDynamic = new Dictionary<int, InstanceBatch>();
        readonly Dictionary<Material, Material> buildMaterials = new Dictionary<Material, Material>();
        readonly List<string> headNames = new List<string>();
        Mesh[] kitMeshes;
        Cell buildScratch;
        GroundLayers buildLayers;
        bool capturing, buildStaticDirty;
        float capX, capZ, capYaw;
        int buildRevision = int.MinValue, buildStamp;
        float buildClock = float.NaN, buildRefreshAt, buildScanAt, lastCamDist = -1f;
        float3 lastBuildFocus;
        /// <summary>Main-thread time per frame for capturing finished looks (ms; at least one capture a frame when queued).</summary>
        public double BuildCaptureBudgetMs = .8;

        /// <summary>A copy of a city material for revealed structures: culling off (the inside of an unfinished wall shows) and the reveal on.</summary>
        Material BuildMaterial(Material source)
        {
            if (source == null || source.shader == null || source.shader.name != "SE/InstancedLit") source = RenderResources.Instanced;   // only it reads the reveal
            if (buildMaterials.TryGetValue(source, out var m)) return m;
            m = new Material(source) { name = source.name + " Build" };
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_SE_Build", 1f);
            buildMaterials[source] = m;
            return m;
        }

        Mesh KitMesh(Kit k)
        {
            if (kitMeshes == null)
            {
                kitMeshes = new Mesh[(int)Kit.Count];
                for (int i = 0; i < kitMeshes.Length; i++) kitMeshes[i] = KitModels[i] != null ? ModelLibrary.Get(KitModels[i]) : null;
                kitMeshes[(int)Kit.Box] = kitMeshes[(int)Kit.Concrete] = kitMeshes[(int)Kit.Soil] = MeshKit.Box;
                if (kitMeshes[(int)Kit.Wheel] == null) kitMeshes[(int)Kit.Wheel] = MilitaryMeshes.Wheel;   // fb/terrainlook: the units' own wheel
            }
            return kitMeshes[(int)k] ?? MeshKit.Box;
        }

        /// <summary>The batch for a code: kit pieces, a captured structure's part or model slot (with its LOD), or a turret head.</summary>
        InstanceBatch BuildBatch(Dictionary<int, InstanceBatch> set, int code, bool dynamic)
        {
            if (set.TryGetValue(code, out var batch)) return batch;
            Mesh mesh; Material material;
            if (code >= HeadCode) { mesh = ModelLibrary.Get(headNames[code - HeadCode]) ?? MeshKit.Box; material = RenderResources.Instanced; }
            else if (code >= ItemCode)
            {
                int index = (code - ItemCode) >> 1; bool lo = ((code - ItemCode) & 1) != 0;
                int parts = (int)Part.Count;
                if (index < parts) { var src = ScratchCell().Batches[index]; mesh = src.Mesh != null ? src.Mesh : MeshKit.Box; material = BuildMaterial(src.Material); }
                else { int slot = index - parts; mesh = (lo ? LoMesh(slot) : null) ?? HiMesh(slot) ?? MeshKit.Box; material = BuildMaterial(RenderResources.Surface(SurfaceKind.Plain)); }
            }
            else
            {
                var k = (Kit)code;
                mesh = KitMesh(k);
                material = k == Kit.Concrete ? RenderResources.Surface(SurfaceKind.Concrete) : k == Kit.Soil ? RenderResources.Surface(SurfaceKind.Soil) : RenderResources.Instanced;
            }
            batch = new InstanceBatch(mesh, material, 64) { AutoBounds = true, Buffering = dynamic ? 3 : 2 };
            set[code] = batch;
            return batch;
        }

        Cell ScratchCell()
        {
            if (buildScratch == null) { buildScratch = CreateCell(false); Quiet(buildScratch); }
            return buildScratch;
        }

        // ------------------------------------------------------------------ sites
        static bool Dormant(string state) => state != null && (state.Contains("wait") || state.Contains("stall") || state.Contains("plan") || state.Contains("paused") || state.Contains("blocked"));

        static long LookKey(in BuildingRecord b)
        {
            unchecked
            {
                long k = (b.Type ?? "").GetHashCode();
                k = k * 31 + b.Owner; k = k * 31 + b.Level; k = k * 31 + b.Tier; k = k * 31 + b.Era; k = k * 31 + b.Tile;
                k = k * 31 + (b.Memory ? 1 : 0); k = k * 31 + (b.Path ?? "").GetHashCode(); k = k * 31 + b.Gun;
                if (b.HasPosition) { k = k * 31 + b.X.GetHashCode(); k = k * 31 + b.Z.GetHashCode(); }
                if (b.HasYaw) k = k * 31 + b.Yaw.GetHashCode();
                return k;
            }
        }

        /// <summary>Sites follow the buildings: a new construction or upgrade starts one, a finished one tears down, a lost one goes.</summary>
        void ScanBuildSites(float time)
        {
            buildRevision = structures.Revision;
            buildStamp++;
            var g = world.Grid;
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Id < 0 || b.Tile < 0 || b.Tile >= g.N || b.IsWall || world.Known[b.Tile] == 0) continue;
                bool building = !b.Done && b.State != "ruin";
                bool upgrading = b.Done && b.Upgrading > 0 && b.HasPosition;
                buildSites.TryGetValue(b.Id, out var s);
                if (!building && !upgrading)
                {
                    if (s != null)
                    {
                        s.Stamp = buildStamp;
                        if (!s.Upgrade && s.DoneAt < 0 && b.Done)
                        {
                            s.DoneAt = time; s.Target = 1f; s.GenLod = -1;
                            float r = math.clamp(math.max(s.HalfW, s.HalfD) * 1.1f, .15f, .8f);
                            var c = s.Local(0, 0, s.Base);
                            if (!b.Memory) ConstructionFx.Add(new BuildFx { At = c, Kind = 2, Radius = r, Owner = b.Owner });
                            if (JustBuilt.Count < 64) JustBuilt[b.Id] = time;   // fb/buildfeel: its turret head wakes (AnimateTurrets)
                        }
                        else if (s.Upgrade || s.DoneAt < 0) s.Stamp = -1;   // an upgrade landed (its flash is StructureStore.Upgraded), or the site was razed
                    }
                    continue;
                }
                long look = LookKey(b);
                if (s == null || s.Upgrade != upgrading || s.DoneAt >= 0)
                {
                    if (s != null) ReleaseSite(s);
                    s = new BuildSite { Id = b.Id, Upgrade = upgrading, Look = look };
                    buildSites[b.Id] = s;
                    PlaceSiteApprox(s, b);
                }
                else if (s.Look != look) { s.Look = look; s.Captured = false; s.Items.Clear(); s.GenLod = -1; PlaceSiteApprox(s, b); }
                s.Stamp = buildStamp;
            }
            buildGone.Clear();
            foreach (var kv in buildSites) if (kv.Value.Stamp != buildStamp) buildGone.Add(kv.Key);
            foreach (int id in buildGone) { ReleaseSite(buildSites[id]); buildSites.Remove(id); }
            buildStaticDirty = true;
        }

        void ReleaseSite(BuildSite s) { s.Items.Clear(); s.Static.Clear(); }

        /// <summary>Until the finished look is captured: the site placed from the record and the type's visual extent.</summary>
        void PlaceSiteApprox(BuildSite s, in BuildingRecord b)
        {
            s.Owner = b.Owner; s.Memory = b.Memory; s.Field = FieldType(b.Type); s.Era = b.Era >= 0 ? b.Era : Age;
            s.Seed = DistrictPlanner.StableHash(Seed, b.Id, b.Tile);
            s.Team = CivColor(b.Owner).xyz;
            // fixall: the exact spot the building will stand on (its parcel in the hex, or its own position), as ComposeBuilding
            // places it, so an unpositioned city building no longer jumps from the tile centre when its look is captured
            ParcelPose(b, out s.X, out s.Z, out s.Yaw, out float scale);
            math.sincos(s.Yaw, out s.Sn, out s.Cs);
            s.Ox = s.Oz = 0;
            float r = VisualExtent(b.Type, out float h);
            if (r <= 0) { r = b.HasPosition ? .4f : .34f; h = .32f; }
            if (!b.HasPosition) r *= scale;
            s.HalfW = s.HalfD = r * .62f;
            s.Base = b.HasPosition ? BuildingDatum(s.X, s.Z, s.Yaw) : Ground(s.X, s.Z) - .012f;
            s.Top = s.Base + math.min(h, .6f);
            for (int i = 0; i < s.Height.Length; i++) s.Height[i] = s.Top - s.Base;
            s.ROut = s.RIn = null;
            RectRuns(s);
            SiteClass(s);
        }

        /// <summary>The footprint's four faces when nothing finer is known (not captured yet, or no mask).</summary>
        static void RectRuns(BuildSite s)
        {
            s.Runs.Clear();
            float ext = ScafGap + ScafDepth;
            for (int side = 0; side < 4; side++)
            {
                bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                float half = alongX ? s.HalfW : s.HalfD;
                s.Runs.Add(new Run { Side = side, Face = sgn * (alongX ? s.HalfD : s.HalfW), A0 = -half, B0 = half, A = alongX ? -half - ext : -half, B = alongX ? half + ext : half });
            }
        }

        /// <summary>
        /// fixall: the faces of the footprint from its occupancy mask (Grid x Grid over the bounds): each run of cells whose
        /// neighbour outward is empty is one face. A face running along x reaches past a convex corner (to meet the side's
        /// scaffold) and stops short of a concave one (where the other face's scaffold stands).
        /// </summary>
        static void MaskRuns(BuildSite s, bool[] mask)
        {
            s.Runs.Clear();
            float cw = 2 * s.HalfW / Grid, cd = 2 * s.HalfD / Grid, ext = ScafGap + ScafDepth;
            bool In(int i, int k) => i >= 0 && k >= 0 && i < Grid && k < Grid && mask[k * Grid + i];
            for (int side = 0; side < 4; side++)
            {
                bool alongX = side < 2; int sgn = (side & 1) == 0 ? -1 : 1;
                float span = alongX ? cw : cd, half = alongX ? s.HalfW : s.HalfD;
                for (int line = 0; line < Grid; line++)
                {
                    float face = alongX ? -s.HalfD + (line + (sgn > 0 ? 1 : 0)) * cd : -s.HalfW + (line + (sgn > 0 ? 1 : 0)) * cw;
                    int run0 = -1;
                    for (int j = 0; j <= Grid; j++)
                    {
                        int i = alongX ? j : line, k = alongX ? line : j;
                        bool isFace = j < Grid && In(i, k) && !In(alongX ? i : i + sgn, alongX ? k + sgn : k);
                        if (isFace && run0 < 0) run0 = j;
                        if (isFace || run0 < 0) continue;
                        int j0 = run0, j1 = j - 1; run0 = -1;
                        float a0 = -half + j0 * span, b0 = -half + (j1 + 1) * span, a = a0, b = b0;
                        if (alongX)
                        {
                            a += In(j0 - 1, line) ? ext : -ext;
                            b += In(j1 + 1, line) ? -ext : ext;
                        }
                        if (b - a < span * .5f) continue;
                        s.Runs.Add(new Run { Side = side, Face = face, A0 = a0, B0 = b0, A = a, B = b });
                    }
                }
            }
            if (s.Runs.Count == 0) RectRuns(s);
        }

        /// <summary>The height of the structure just inside a face at a point along it (for the scaffold and the frame).</summary>
        static float RunTop(BuildSite s, in Run r, float along)
        {
            bool alongX = r.Side < 2; float sgn = (r.Side & 1) == 0 ? -1 : 1;
            float t = math.clamp(along, r.A0 + 1e-4f, r.B0 - 1e-4f);
            float inX = s.HalfW / Grid, inZ = s.HalfD / Grid;
            return alongX ? s.TopAt(t, r.Face - sgn * inZ) : s.TopAt(r.Face - sgn * inX, t);
        }

        /// <summary>
        /// fixall: a field position's outline in polar form round its centre, from the fine occupancy grid: per angle and
        /// height level the outermost and innermost radius where the structure stands at least that tall, interpolated to
        /// the crossing and smoothed round the ring, so the formwork and footings follow round shapes cleanly (they followed
        /// the 12x12 cells: octagons, steps and a cross where a gun ring met its pit).
        /// </summary>
        void MeasurePolar(BuildSite s, float R, float cell)
        {
            s.ROut ??= new float[PolarA * PolarL]; s.RIn ??= new float[PolarA * PolarL];
            float top = s.Top - s.Base;
            s.PolarTop = top;
            float step = cell * .35f, reach = R * 1.42f;
            int steps = math.max(2, (int)(reach / step));
            for (int a = 0; a < PolarA; a++)
            {
                math.sincos(a * 2f * math.PI / PolarA, out float sn, out float cs);
                for (int j = 0; j < PolarL; j++)
                {
                    float lv = (j + .5f) / PolarL * top;
                    float rin = -1, rout = -1, prev = OccAt(s.Ox, s.Oz, R, cell);
                    if (prev >= lv) rin = 0;
                    for (int n = 1; n <= steps; n++)
                    {
                        float rr = n * step, h = OccAt(s.Ox + cs * rr, s.Oz + sn * rr, R, cell);
                        if (h >= lv && prev < lv && rin < 0) rin = rr - step * math.saturate((h - lv) / math.max(1e-5f, h - prev));
                        if (h < lv && prev >= lv) rout = rr - step * math.saturate((lv - h) / math.max(1e-5f, prev - h));
                        prev = h;
                    }
                    if (prev >= lv) rout = reach;
                    s.ROut[j * PolarA + a] = rout; s.RIn[j * PolarA + a] = rout < 0 ? -1 : rin;
                }
            }
            // smooth round the ring (twice, 1-2-1), skipping angles with no outline
            var tmp = polarTmp;
            for (int pass = 0; pass < 2; pass++)
                foreach (var arr in new[] { s.ROut, s.RIn })
                    for (int j = 0; j < PolarL; j++)
                    {
                        for (int a = 0; a < PolarA; a++)
                        {
                            float c = arr[j * PolarA + a], l = arr[j * PolarA + (a + PolarA - 1) % PolarA], r = arr[j * PolarA + (a + 1) % PolarA];
                            tmp[a] = c <= 0 || l <= 0 || r <= 0 ? c : (l + 2 * c + r) * .25f;
                        }
                        for (int a = 0; a < PolarA; a++) arr[j * PolarA + a] = tmp[a];
                    }
        }
        readonly float[] polarTmp = new float[PolarA];

        /// <summary>The fine occupancy grid (heights over the floor, the site's frame before its centre offset) at a point, bilinear.</summary>
        float OccAt(float lx, float lz, float R, float cell)
        {
            float fx = (lx + R) / cell - .5f, fz = (lz + R) / cell - .5f;
            int x0 = (int)math.floor(fx), z0 = (int)math.floor(fz);
            float tx = fx - x0, tz = fz - z0;
            float O(int x, int z) => x < 0 || z < 0 || x >= Occ || z >= Occ ? 0f : occ[z * Occ + x];
            return math.lerp(math.lerp(O(x0, z0), O(x0 + 1, z0), tx), math.lerp(O(x0, z0 + 1), O(x0 + 1, z0 + 1), tx), tz);
        }

        /// <summary>The polar level for a height over the floor: the lowest level at or above it (-1 above the top).</summary>
        static int PolarLevel(BuildSite s, float h)
        {
            if (s.PolarTop <= 0 || h > s.PolarTop) return -1;
            return math.clamp((int)math.ceil(h / s.PolarTop * PolarL - .5f), 0, PolarL - 1);
        }

        static void SiteClass(BuildSite s)
        {
            float r = math.max(s.HalfW, s.HalfD);
            s.Small = r < (s.Field ? .2f : .17f);
            s.Big = !s.Field && r >= .26f;   // a field defence never gets a tower crane
        }

        /// <summary>A field defence: built in formwork lifts, no frame, scaffold only on a tall one, no crane or lorries.</summary>
        static bool FieldType(string type)
        {
            switch (type)
            {
                case "barricade": case "sandbags": case "guard_post": case "watchtower": case "bunker": case "turret": case "at_emplacement":
                case "aa_battery": case "city_turret": case "fort": case "outpost": case "sensor_post": case "artillery_post": case "repair_point": return true;
                default: return false;
            }
        }

        /// <summary>
        /// The structure's finished look, composed now on its own exactly as its cell will compose it once it is done (the
        /// patch method: a sliced compose may be waiting mid-record, so its state is kept and restored), its instances kept
        /// for the reveal and its bounds measured (footprint in its own frame, a coarse height map) for the scaffold.
        /// </summary>
        void CaptureSite(BuildSite s, in BuildingRecord record)
        {
            var b = record;
            bool construction = !b.Done;
            // an upgrade composes exactly as its cell does (the same side effects); a construction as it will look when done
            if (construction)
            {
                b.Done = true; b.Progress = 100; b.Hp = 100; b.Fire = false; b.Upgrading = 0;
                if (b.State == null || b.State == "construction" || Dormant(b.State)) b.State = "ok";
            }
            var scratch = ScratchCell();
            var keep = current;
            var keepStreets = streetGeometry;
            int keepStreetQuads = streetQuads;
            var keepMin = bmin; var keepMax = bmax; var keepTap = instanceTap; int keepComposing = composing;
            float keepScale = parcelScale; int keepStyle = styleSeed;
            current = scratch;
            foreach (var batch in scratch.Batches) if (batch.Count > 0) batch.Clear();
            scratch.Flags.Clear();
            buildLayers ??= new GroundLayers();
            buildLayers.Reset();
            streetGeometry = buildLayers; streetQuads = 0;
            bmin = new float3(1e9f); bmax = new float3(-1e9f);
            s.Items.Clear();
            instanceTap = s.Items;
            capturing = true; capX = s.X; capZ = s.Z; capYaw = s.Yaw;
            ComposeBuilding(b);
            capturing = false;
            instanceTap = keepTap;
            current = keep;
            streetGeometry = keepStreets; streetQuads = keepStreetQuads;
            bmin = keepMin; bmax = keepMax; composing = keepComposing;
            parcelScale = keepScale; styleSeed = keepStyle;
            Quiet(scratch);
            if (construction)
            {
                // nothing of an unfinished structure may act finished: its turret head (lowered on by the site instead),
                // smoke stacks, embrasure, rank badge anchor and destruction stage
                if (mounts.TryGetValue(b.Id, out var mount))
                {
                    s.Head = mount.Head; s.HeadPivot = mount.Pivot; s.HeadRest = mount.Rest; s.HeadScale = mount.Scale; s.HeadColor = mount.Color;
                    mounts.Remove(b.Id);
                }
                embrasures.Remove(b.Id); Stacks.Remove(b.Id); stageOf.Remove(b.Id); FacilityAnchors.Placed.Remove(b.Id); DamageEmitters.Remove(b.Id);
            }
            // drop foliage (parcel trees stand already) and measure
            for (int i = s.Items.Count - 1; i >= 0; i--)
            {
                int part = s.Items[i].part;
                if (part == (int)Part.Tree || part == (int)Part.Shrub) s.Items.RemoveAt(i);
            }
            s.X = capX; s.Z = capZ; s.Yaw = capYaw;
            math.sincos(s.Yaw, out s.Sn, out s.Cs);
            MeasureSite(s, record);
            s.Captured = true;
            s.GenLod = -1;
        }

        const int Occ = 48;
        readonly float[] occ = new float[Occ * Occ];

        /// <summary>
        /// The structure's bulk, from the meshes themselves (ModelLibrary's per-model height grids, so an authored facility's
        /// flat apron, a lamp post or a crate in its yard does not stretch the site): every item splats its cells' heights above
        /// the ground into a grid in the site's frame; the footprint is the height-weighted 4-96 % span of the cells standing
        /// clear of the ground, and the coarse height map is taken from the same grid.
        /// </summary>
        void MeasureSite(BuildSite s, in BuildingRecord b)
        {
            s.ItemBox.Clear();
            var g = world.Grid;
            int parts = (int)Part.Count;
            // the floor: the building datum (the highest ground under a positioned building), but on a slope never far above the
            // ground at the centre (a site must not float off a hillside or a beach)
            float centre = Ground(s.X, s.Z);
            float ground = b.HasPosition ? math.min(BuildingDatum(s.X, s.Z, s.Yaw), centre + .015f) : centre - .012f;
            float extent = VisualExtent(b.Type, out _);
            float R = extent > 0 ? math.clamp(extent * 1.15f, .12f, 1f) : .6f;
            float cell = 2f * R / Occ;
            System.Array.Clear(occ, 0, occ.Length);
            bool any = false;
            foreach (var (part, d) in s.Items)
            {
                Mesh mesh = part < parts ? ScratchCell().Batches[part].Mesh : HiMesh(part - parts);
                var mb = mesh != null ? mesh.bounds : new Bounds(new Vector3(0, .5f, 0), Vector3.one);
                {
                    float3 c = mb.center, e = mb.extents;
                    float cy = math.dot(d.Row1.xyz, c) + d.Row1.w, ey = math.dot(math.abs(d.Row1.xyz), e);
                    s.ItemBox.Add(new float4(cy - ey, cy + ey, 0, 0));
                }
                float[] tops = null;
                int G = 1;
                if (mesh != null && ModelLibrary.TryProfile(mesh, out tops)) G = ModelLibrary.ProfileGrid;
                else if (mesh != null && ModelLibrary.TryFootprint(mesh, out tops)) G = ModelLibrary.FootprintGrid;
                float3 size = mb.size, min = mb.min;
                for (int k = 0; k < G; k++)
                    for (int i = 0; i < G; i++)
                    {
                        float top = tops != null ? tops[k * G + i] : mb.max.y;
                        if (top == float.MinValue) continue;
                        // the cell's top centre and half size, model space, to the world (map z is Unity -z)
                        var mc = new float3(min.x + (i + .5f) * size.x / G, top, min.z + (k + .5f) * size.z / G);
                        var me = new float3(size.x * .5f / G, 0, size.z * .5f / G);
                        float wx = math.dot(d.Row0.xyz, mc) + d.Row0.w, wy = math.dot(d.Row1.xyz, mc) + d.Row1.w, wz = math.dot(d.Row2.xyz, mc) + d.Row2.w;
                        float hx = math.dot(math.abs(d.Row0.xyz), me), hz = math.dot(math.abs(d.Row2.xyz), me);
                        float h = wy - ground;
                        if (h < .012f) continue;   // paving, aprons, decals
                        float dx = g.DxWrap(s.X, wx), dz = -wz - s.Z;
                        float lx = dx * s.Cs - dz * s.Sn, lz = dx * s.Sn + dz * s.Cs;
                        float ex = math.abs(hx * s.Cs) + math.abs(hz * s.Sn), ez = math.abs(hx * s.Sn) + math.abs(hz * s.Cs);
                        int x0 = (int)math.floor((lx - ex + R) / cell), x1 = (int)math.floor((lx + ex + R) / cell);
                        int z0 = (int)math.floor((lz - ez + R) / cell), z1 = (int)math.floor((lz + ez + R) / cell);
                        if (x1 < 0 || z1 < 0 || x0 >= Occ || z0 >= Occ) continue;
                        x0 = math.max(x0, 0); z0 = math.max(z0, 0); x1 = math.min(x1, Occ - 1); z1 = math.min(z1, Occ - 1);
                        for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) if (h > occ[z * Occ + x]) occ[z * Occ + x] = h;
                        any = true;
                    }
            }
            if (!any) return;   // keep the approximate placement
            // the bulk: cells at least a fifth of the (90th percentile) height; its span, outliers trimmed by weight
            float maxH = 0; int filled = 0;
            for (int i = 0; i < occ.Length; i++) if (occ[i] > 0) filled++;
            var heights = new float[filled]; int f = 0;
            for (int i = 0; i < occ.Length; i++) if (occ[i] > 0) heights[f++] = occ[i];
            System.Array.Sort(heights);
            float ref90 = heights[math.min(filled - 1, (int)(filled * .9f))];
            float thr = math.max(.02f, ref90 * .2f);
            float total = 0;
            var wx0 = new float[Occ]; var wz0 = new float[Occ];
            for (int z = 0; z < Occ; z++)
                for (int x = 0; x < Occ; x++)
                {
                    float h = occ[z * Occ + x];
                    if (h < thr) continue;
                    wx0[x] += h; wz0[z] += h; total += h; maxH = math.max(maxH, h);
                }
            if (total <= 0) return;
            int xa = Span(wx0, total, .04f), xb = Span(wx0, total, .96f), za = Span(wz0, total, .04f), zb = Span(wz0, total, .96f);
            float lx0 = -R + xa * cell, lx1 = -R + (xb + 1) * cell, lz0 = -R + za * cell, lz1 = -R + (zb + 1) * cell;
            s.Ox = (lx0 + lx1) * .5f; s.Oz = (lz0 + lz1) * .5f;
            s.HalfW = math.clamp((lx1 - lx0) * .5f, .04f, R); s.HalfD = math.clamp((lz1 - lz0) * .5f, .04f, R);
            s.Base = ground;
            // the coarse map: each of its cells the tallest of the fine cells under it (sampled, so a small footprint has no gaps)
            for (int k = 0; k < Grid; k++)
                for (int i = 0; i < Grid; i++)
                {
                    float ax = s.Ox - s.HalfW + i * 2 * s.HalfW / Grid, bx = ax + 2 * s.HalfW / Grid;
                    float az = s.Oz - s.HalfD + k * 2 * s.HalfD / Grid, bz = az + 2 * s.HalfD / Grid;
                    int x0 = math.clamp((int)math.floor((ax + R) / cell + .01f), 0, Occ - 1), x1 = math.clamp((int)math.floor((bx + R) / cell - .01f), 0, Occ - 1);
                    int z0 = math.clamp((int)math.floor((az + R) / cell + .01f), 0, Occ - 1), z1 = math.clamp((int)math.floor((bz + R) / cell - .01f), 0, Occ - 1);
                    float h = 0; int over = 0, all = 0;
                    for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) { float o = occ[z * Occ + x]; h = math.max(h, o); all++; if (o >= thr) over++; }
                    s.Height[k * Grid + i] = h;
                    footMask[k * Grid + i] = over >= math.max(1, all * .35f);   // fixall: the real footprint (by cover, not by the tallest cell)
                }
            // close one-cell gaps between blocks (a jog in a facade, a light well) so the faces stay long and straight
            for (int k = 0; k < Grid; k++)
                for (int i = 0; i < Grid; i++)
                {
                    if (footMask[k * Grid + i]) continue;
                    bool lr = i > 0 && i < Grid - 1 && footMask[k * Grid + i - 1] && footMask[k * Grid + i + 1];
                    bool ud = k > 0 && k < Grid - 1 && footMask[(k - 1) * Grid + i] && footMask[(k + 1) * Grid + i];
                    if (lr || ud) footFill[k * Grid + i] = true;
                }
            for (int i = 0; i < footMask.Length; i++) { footMask[i] |= footFill[i]; footFill[i] = false; }
            // a thin mast or dish must not raise the whole scaffold: the site works to the bulk (cells above 1.5x the 75th
            // percentile are capped)
            var sorted = (float[])s.Height.Clone(); System.Array.Sort(sorted);
            float upper = math.max(.04f, sorted[sorted.Length * 3 / 4]);
            float tallest = 0;
            for (int i = 0; i < s.Height.Length; i++) { s.Height[i] = math.min(s.Height[i], upper * 1.5f); tallest = math.max(tallest, s.Height[i]); }
            s.Top = s.Base + math.max(tallest, .05f);
            SiteClass(s);
            MaskRuns(s, footMask);
            if (s.Field) MeasurePolar(s, R, cell); else s.ROut = s.RIn = null;
        }
        readonly bool[] footMask = new bool[Grid * Grid], footFill = new bool[Grid * Grid];

        static int Span(float[] w, float total, float at)
        {
            float run = 0;
            for (int i = 0; i < w.Length; i++) { run += w[i]; if (run >= total * at) return i; }
            return w.Length - 1;
        }

        // ------------------------------------------------------------------ per frame
        void UpdateConstruction(float time, float3 focus, float camDist)
        {
            if (!ConstructionOn) { if (buildSites.Count > 0) ClearConstruction(); return; }
            float dt = float.IsNaN(buildClock) ? 0f : math.clamp(time - buildClock, 0f, .25f);
            buildClock = time;
            // the records change often in a battle (damage bands): the sites follow them at most four times a second
            if (world.Ready && buildRevision != structures.Revision && (time >= buildScanAt || time < buildScanAt - 1f)) { buildScanAt = time + .25f; ScanBuildSites(time); }
            BuildSites = buildSites.Count;
            foreach (var d in buildDynamic.Values) d.Clear();
            BuildDynamic = 0;
            if (buildSites.Count == 0)
            {
                if (buildStaticDirty) { foreach (var b in buildStatic.Values) b.Clear(); buildStaticDirty = false; BuildStatic = 0; }
                return;
            }
            var g = world.Grid;
            bool moved = math.abs(g.DxWrap(lastBuildFocus.x, focus.x)) + math.abs(focus.z - lastBuildFocus.z) > math.max(1.5f, camDist * .15f)
                || math.abs(camDist - lastCamDist) > math.max(.5f, lastCamDist * .2f);
            if (moved) { lastBuildFocus = focus; lastCamDist = camDist; }
            // progress: the records' (finer than the 10 % visual key), eased toward
            buildQueue.Clear();
            int captured = 0;
            buildGone.Clear();
            foreach (var s in buildSites.Values)
            {
                if (!structures.Buildings.TryGetValue(s.Id, out var b)) continue;
                if (s.DoneAt >= 0)
                {
                    s.Target = 1f;
                    if (!s.ItemsGone && DrawnAsIs(s.Id, b)) { s.ItemsGone = true; s.GenLod = -1; }
                    if (time - s.DoneAt > 1.6f && s.ItemsGone) { buildGone.Add(s.Id); continue; }
                }
                else if (s.Upgrade) { s.UpgradeStage = math.clamp(b.Upgrading, 1, 4); s.Target = s.UpgradeStage / 4f; }
                else s.Target = math.saturate(b.Progress / 100f);
                s.Paused = !s.Upgrade && Dormant(b.State);
                s.Memory = b.Memory;
                if (s.Shown < 0) s.Shown = s.Target;
                else s.Shown += (s.Target - s.Shown) * (1f - math.exp(-dt * 2.5f));
                // level of detail from the camera
                float dx = g.DxWrap(focus.x, s.X), dz = s.Z - focus.z, dist = math.sqrt(dx * dx + dz * dz);
                int lod = camDist < 12f && dist < 4f + camDist * .8f ? 0 : camDist < 50f && dist < 24f + camDist ? 1 : 2;
                if (moved || s.GenLod < 0) s.Lod = lod;
                if (s.Lod <= 1 && !s.Captured) buildQueue.Add(s);
                if (s.Captured) captured++;
            }
            foreach (int id in buildGone) { ReleaseSite(buildSites[id]); buildSites.Remove(id); buildStaticDirty = true; }
            BuildCaptured = captured;
            // capture finished looks, nearest first, within the budget
            if (buildQueue.Count > 0)
            {
                buildQueue.Sort((a, c) => (DistSq(a, focus)).CompareTo(DistSq(c, focus)));
                long until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(BuildCaptureBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
                int n = 0;
                foreach (var s in buildQueue)
                {
                    if (n > 0 && System.Diagnostics.Stopwatch.GetTimestamp() > until) break;
                    if (!structures.Buildings.TryGetValue(s.Id, out var b)) continue;
                    CaptureSite(s, b); n++;
                }
            }
            // regenerate the sites whose look moved, then re-gather the static batches (at most ~7 times a second)
            if (time >= buildRefreshAt || buildStaticDirty)
            {
                bool any = buildStaticDirty;
                foreach (var s in buildSites.Values)
                {
                    float step = s.Lod == 0 ? .004f : s.Lod == 1 ? .01f : .03f;
                    bool tear = s.DoneAt >= 0;
                    if (s.GenLod == s.Lod && math.abs(s.Shown - s.GenShown) < step && !tear) continue;
                    GenerateSite(s, time);
                    s.GenLod = s.Lod; s.GenShown = s.Shown;
                    any = true;
                }
                if (any)
                {
                    buildRefreshAt = time + .14f;
                    buildStaticDirty = false;
                    foreach (var b in buildStatic.Values) b.Clear();
                    int count = 0;
                    foreach (var s in buildSites.Values)
                        foreach (var (code, data) in s.Static) { BuildBatch(buildStatic, code, false).Add(data); count++; }
                    BuildStatic = count;
                }
            }
            // the animated pieces of the nearest sites
            foreach (var s in buildSites.Values)
                if (s.Lod == 0 && !s.Memory) AnimateSite(s, time);
        }

        static float DistSq(BuildSite s, float3 f) { float dx = s.X - f.x, dz = s.Z - f.z; return dx * dx + dz * dz; }

        /// <summary>Whether the drawn cell (or a live patch) shows the building as it is now (popin.md: no frame with neither).</summary>
        bool DrawnAsIs(int id, in BuildingRecord b)
        {
            if (b.Id != id || b.Tile < 0 || !structures.TryGetVisualKey(id, out long key)) return true;
            if (patches.TryGetValue(id, out var p) && p.Live && p.Key == key) return true;
            return cells.TryGetValue(world.ChunkOf(b.Tile), out var cell) && cell.Keys.TryGetValue(id, out long had) && had == key && !cell.Hidden.Contains(id);
        }

        void ClearConstruction()
        {
            foreach (var s in buildSites.Values) ReleaseSite(s);
            buildSites.Clear();
            foreach (var b in buildStatic.Values) b.Clear();
            foreach (var b in buildDynamic.Values) b.Clear();
            buildRevision = int.MinValue;
        }

        void DrawConstruction(WrapImages images)
        {
            if (!ConstructionOn) return;
            foreach (var b in buildStatic.Values) if (b.Count > 0) b.DrawImages(images);
            foreach (var b in buildDynamic.Values) if (b.Count > 0) b.DrawImages(images);
        }

        void DisposeConstruction()
        {
            foreach (var b in buildStatic.Values) b.Dispose();
            foreach (var b in buildDynamic.Values) b.Dispose();
            buildStatic.Clear(); buildDynamic.Clear();
            foreach (var m in buildMaterials.Values) if (m != null) Object.Destroy(m);
            buildMaterials.Clear();
            if (buildScratch != null) { DisposeCell(buildScratch); buildScratch = null; }
            buildSites.Clear();
        }

        // ------------------------------------------------------------------ the site, regenerated when it changes
        static float Ramp(float p, float a, float b) => math.saturate((p - a) / (b - a));
        static float Ease(float t) => t * t * (3f - 2f * t);
        /// <summary>The reveal height's share of the structure at progress p (walls from 36 %, the roof closed at 92 %).</summary>
        static float RevealOf(BuildSite s, float p) => s.Field ? Ease(Ramp(p, .2f, .9f)) : Ease(Ramp(p, .36f, .92f));   // a field position has no frame stage

        static readonly float3 CnEarth = new float3(.42f, .35f, .26f), CnEarthDark = new float3(.27f, .22f, .16f), CnConcrete = new float3(.63f, .62f, .58f),
            CnTimber = new float3(.52f, .42f, .29f), CnRust = new float3(.42f, .27f, .18f), CnPrimer = new float3(.46f, .27f, .19f), CnTape = new float3(.85f, .42f, .16f),
            CnColumn = new float3(.58f, .57f, .53f), CnWhite = new float3(1f);

        BuildSite gen;
        float genTint;

        void S(int code, float3 mapPos, float mapYaw, float3 size, float3 color, float emission = 0f)
            => gen.Static.Add((code, InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), size, new float4(color * genTint, emission))));
        void S(Kit k, float3 mapPos, float mapYaw, float3 size, float3 color, float emission = 0f) => S((int)k, mapPos, mapYaw, size, color, emission);

        /// <summary>
        /// fb/terrainlook (2026-12-28, user: the site trucks stay only if they are as good as the game's other vehicles): a site
        /// lorry is the units' cargo truck as they draw it close up: the atlas body with the owner's field-paint markings
        /// (UnitRenderer.TeamMarking) on its six wheels. The body model has no wheels (the units add them), so the site trucks
        /// stood on their mudguards, with yellow or grey markings. <c>-perf-off sitetrucks</c>: that old look.
        /// </summary>
        void STruck(BuildSite s, float3 at, float mapYaw, float scale, float3 oldColor)
        {
            if (PerfFlags.OffSiteTrucks) { S(Kit.Truck, at, mapYaw, new float3(scale), oldColor); return; }
            float l = math.dot(s.Team, new float3(.3f, .59f, .11f));
            S(Kit.Truck, at, mapYaw, new float3(scale), math.saturate(math.lerp(new float3(l), s.Team, .34f) * .66f + .04f));
            math.sincos(mapYaw, out float sn, out float cs);
            for (int side = -1; side <= 1; side += 2)
                for (int a = 0; a < 3; a++)
                {
                    float ax = side * TruckTrack, az = TruckAxles[a];   // the unit truck's axles (UnitRenderer.AddVehicle, Kind.Truck)
                    var wheel = new float3(at.x + (ax * cs + az * sn) * scale, at.y + TruckWheelY * scale, at.z + (-ax * sn + az * cs) * scale);
                    S(Kit.Wheel, wheel, mapYaw, new float3(scale), new float3(.71f, .73f, .70f));
                }
        }
        static readonly float[] TruckAxles = { -.38f, -.01f, .36f };
        const float TruckTrack = .277f, TruckWheelY = .104f;

        /// <summary>fixall: a square beam of width w from map point a to b (a crane boom, a hoist line).</summary>
        void SBeam(float3 a, float3 b, float w, float3 color)
        {
            float3 ua = MapSpace.W(a), d = MapSpace.W(b) - ua;
            float len = math.length(d);
            if (len < 1e-5f) return;
            quaternion q = Quaternion.FromToRotation(Vector3.up, (Vector3)(d / len));
            gen.Static.Add(((int)Kit.Box, InstanceData.TRS(ua, q, new float3(w, len, w), new float4(color * genTint, 0))));
        }

        /// <summary>A box in the site frame: centre (lx, lz) on the floor y, size (sx, sy, sz) along the site axes.</summary>
        void SBox(Kit k, float lx, float lz, float y, float3 size, float3 color, float yawOff = 0f)
            => S(k, gen.Local(lx, lz, y), gen.Yaw + yawOff, size, color);

        void GenerateSite(BuildSite s, float time)
        {
            s.Static.Clear();
            gen = s;
            genTint = s.Memory ? .6f : 1f;
            float p = s.DoneAt >= 0 ? 1f : s.Shown;
            float tear = s.DoneAt >= 0 ? math.saturate((time - s.DoneAt) / 1.2f) : 0f;
            float hw = s.HalfW, hd = s.HalfD, H = s.Top - s.Base, y = s.Base;
            bool far = s.Lod >= 2, near = s.Lod == 0;
            float margin = Margin(s);
            if (!s.Upgrade)
            {
                // ---- the plot: graded earth, then (survey) stakes and tape, the pit and its spoil, rebar and forms, the slab
                // graded: a pad of earth cut and filled level with the floor (just over a paved plot, whose ground layer is
                // pulled toward the camera), its sides down to the lowest ground under it
                float low = math.min(math.min(Ground(s.Local(-hw - margin, -hd - margin, 0).x, s.Local(-hw - margin, -hd - margin, 0).z), Ground(s.Local(hw + margin, -hd - margin, 0).x, s.Local(hw + margin, -hd - margin, 0).z)),
                    math.min(Ground(s.Local(-hw - margin, hd + margin, 0).x, s.Local(-hw - margin, hd + margin, 0).z), Ground(s.Local(hw + margin, hd + margin, 0).x, s.Local(hw + margin, hd + margin, 0).z)));
                low = math.min(low, y) - .012f;
                var earth = math.lerp(CnEarth, CnEarth * .9f, Hash(s.Seed, 1));
                if (s.Field)
                {
                    // a field position is dug out of the ground where it stands: the stripped earth follows the terrain
                    if (tear < .5f)
                    {
                        float pw = hw + margin, pd = hd + margin;
                        int tx = math.clamp((int)math.ceil(2 * pw / .11f), 1, 5), tz = math.clamp((int)math.ceil(2 * pd / .11f), 1, 5);
                        for (int k = 0; k < tz; k++)
                            for (int i = 0; i < tx; i++)
                            {
                                float lx = -pw + (i + .5f) * 2 * pw / tx, lz = -pd + (k + .5f) * 2 * pd / tz;
                                var at = s.Local(lx, lz, 0);
                                float gy = Ground(at.x, at.z);
                                bool pit = p < .2f && math.abs(lx) < hw && math.abs(lz) < hd;
                                SBox(Kit.Soil, lx, lz, gy - .02f, new float3(2 * pw / tx + .004f, .02f + FieldPadLift + (pit ? .0008f : 0), 2 * pd / tz + .004f), pit ? math.lerp(CnEarthDark, CnEarth * .8f, Ramp(p, .1f, .2f)) : earth);
                            }
                    }
                }
                else if (tear < .5f)
                {
                    // fixall: the pad is a frame round the pit; the pit (the footprint and a working strip round it) is dug to the
                    // floor, where the slab is poured and the structure rises, so the pad never hides the structure's foot
                    float ow = hw + margin + .01f, od = hd + margin + .01f, iw = hw + PitStrip, id = hd + PitStrip;
                    float padH = y + PadLift - low;
                    SBox(Kit.Soil, 0, -(od + id) * .5f, low, new float3(2 * ow, padH, od - id), earth);
                    SBox(Kit.Soil, 0, (od + id) * .5f, low, new float3(2 * ow, padH, od - id), earth);
                    SBox(Kit.Soil, -(ow + iw) * .5f, 0, low, new float3(ow - iw, padH, 2 * id), earth);
                    SBox(Kit.Soil, (ow + iw) * .5f, 0, low, new float3(ow - iw, padH, 2 * id), earth);
                    SBox(Kit.Soil, 0, 0, low, new float3(2 * iw, y + PitLift - low, 2 * id), p < .2f ? math.lerp(CnEarthDark, CnEarth * .8f, Ramp(p, .1f, .2f)) : CnEarth * .8f);
                }
                float yPad = y + (s.Field ? FieldPadLift : PadLift);   // the plot's ground-level work outside the pit stands on the pad
                y += s.Field ? FieldPadLift : PitLift;                 // inside it, on the pit floor
                if (!far && p < .16f)
                {
                    float stake = .05f;
                    for (int k = 0; k < 8; k++)
                    {
                        float sx = k < 4 ? ((k & 1) == 0 ? -hw : hw) : (k == 4 ? 0 : k == 5 ? 0 : (k == 6 ? -hw : hw));
                        float sz = k < 4 ? ((k & 2) == 0 ? -hd : hd) : (k == 4 ? -hd : k == 5 ? hd : 0);
                        SBox(Kit.Box, sx, sz, y, new float3(.004f, stake, .004f), CnTimber);
                        SBox(Kit.Box, sx, sz, y + stake - .008f, new float3(.006f, .008f, .006f), CnTape, 0);
                    }
                    if (p < .1f)
                        for (int side = 0; side < 4; side++)
                        {
                            bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                            SBox(Kit.Box, alongX ? 0 : sgn * hw, alongX ? sgn * hd : 0, y + .028f, alongX ? new float3(2 * hw, .0025f, .0025f) : new float3(.0025f, .0025f, 2 * hd), CnTape);
                        }
                }
                if (!far && p > .02f && p < .32f && !s.Small)
                    for (int k = 0; k < 2; k++)
                        S(Kit.Spoil, s.Local(-hw * .5f + k * hw * .9f, -hd - margin * .55f, yPad - .004f), s.Yaw + math.PI * .5f, new float3(.1f * (.7f + hw), .1f * (.9f + .5f * k), .1f * (.7f + hw)), new float3(.9f, .86f, .8f));
                if (!far && p >= .1f && p < .21f)
                {
                    int nx = math.clamp((int)(2 * hw / .03f), 3, 14), nz = math.clamp((int)(2 * hd / .03f), 3, 14);
                    for (int i = 0; i <= nx; i++) SBox(Kit.Box, -hw + 2 * hw * i / nx, 0, y + .003f, new float3(.0022f, .0022f, 2 * hd), CnRust);
                    for (int k = 0; k <= nz; k++) SBox(Kit.Box, 0, -hd + 2 * hd * k / nz, y + .0052f, new float3(2 * hw, .0022f, .0022f), CnRust);
                }
                if (!far && p >= .12f && p < .3f)
                    for (int side = 0; side < 4; side++)
                    {
                        bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                        SBox(Kit.Box, alongX ? 0 : sgn * (hw + .004f), alongX ? sgn * (hd + .004f) : 0, y - .002f, alongX ? new float3(2 * hw + .016f, .017f, .005f) : new float3(.005f, .017f, 2 * hd + .016f), CnTimber);
                    }
                if (p >= .15f)
                {
                    float f = Ramp(p, .15f, .24f);
                    var wet = math.lerp(CnConcrete * .78f, CnConcrete, Ramp(p, .2f, .32f));
                    // fixall: a thin slab on the pit floor (its top just over the floor), the structure's foot rising out of it
                    if (!s.Field) SBox(Kit.Concrete, -hw + hw * f, 0, y - .01f, new float3(2 * hw * f + .004f, .011f, 2 * hd + .004f), wet);
                    else if (s.ROut != null)
                    {
                        // fixall: a field position's footings follow its round outline at the foot (polar wedges), poured round the ring
                        for (int a = 0; a < PolarA; a++)
                        {
                            if ((a + .5f) / PolarA > f) break;
                            float ro = s.ROut[a], ri = s.RIn[a];
                            if (ro <= .005f) continue;
                            if (ri < ro * .25f) ri = 0;
                            float th = (a + .5f) * 2f * math.PI / PolarA;
                            math.sincos(th, out float sn, out float cs);
                            float mid = (ri + ro) * .5f, wid = 2f * math.PI * ro / PolarA * 1.12f + .002f;
                            SBox(Kit.Concrete, cs * mid, sn * mid, y - .01f, new float3(ro - ri + .003f, .011f, wid), wet, -th);
                        }
                    }
                    else
                    {
                        // a field position's footings: poured under the structure only (a ring, a gun pit, a tower's base)
                        float cw = 2 * hw / Grid, cd = 2 * hd / Grid;
                        for (int k = 0; k < Grid; k++)
                            for (int i = 0; i < Grid; i++)
                            {
                                if (!Footing(s, i, k) || (i + .5f) / Grid > f) continue;
                                int run = 1;   // one box per run of cells along the row
                                while (i + run < Grid && Footing(s, i + run, k) && (i + run + .5f) / Grid <= f) run++;
                                SBox(Kit.Concrete, -hw + (i + run * .5f) * cw, -hd + (k + .5f) * cd, y - .01f, new float3(cw * run + .002f, .011f, cd + .002f), wet);
                                i += run - 1;
                            }
                    }
                }
            }
            // ---- the frame: columns, ring beams and floor slabs over the footprint, rebar out of the column heads
            if (!s.Upgrade) y -= s.Field ? FieldPadLift : PitLift;
            float reveal = s.Upgrade ? 1f : RevealOf(s, p), clipY = y + H * reveal;
            float frame = s.Upgrade ? 0f : Ramp(p, .24f, .52f);
            if (s.Field && !s.Upgrade && !far && p >= .2f && p < .9f && H > .02f && s.ROut != null)
            {
                // fixall: a field defence goes up in formwork lifts that follow its outline at the pour (polar, round where it is
                // round): a ring of timber shutters outside the part still rising and, round a pit or a gun well, one inside it.
                // No shutter where the face slopes back within the lift (a berm, a glacis): earth is not cast, and a shutter there
                // stood proud of the slope.
                float rel = clipY - y, top = y + rel + .016f, bottom = math.max(y, clipY - .03f);
                int j = PolarLevel(s, rel + .004f), jUp = PolarLevel(s, rel + .014f);
                if (j >= 0)
                    for (int a = 0; a < PolarA; a++)
                    {
                        int b = (a + 1) % PolarA;
                        for (int inner = 0; inner < 2; inner++)
                        {
                            float[] arr = inner == 0 ? s.ROut : s.RIn;
                            float ra = arr[j * PolarA + a], rb = arr[j * PolarA + b];
                            float oa = s.ROut[j * PolarA + a], ob = s.ROut[j * PolarA + b];
                            if (ra <= .004f || rb <= .004f || oa <= 0 || ob <= 0) continue;
                            if (inner == 1 && (ra < oa * .3f || rb < ob * .3f || oa - ra < .015f)) continue;   // no well, or a sliver
                            // the face's lean over the lift: outer faces narrow going up, inner ones widen
                            if (jUp >= 0 && jUp != j)
                            {
                                float ua = s.ROut[jUp * PolarA + a], ia = s.RIn[jUp * PolarA + a];
                                float lean = inner == 0 ? (ua <= 0 ? 1f : ra - ua) : (ia <= 0 ? 1f : ia - ra);
                                if (lean > .008f) continue;
                            }
                            float off = inner == 0 ? .0025f : -.0025f;
                            math.sincos(a * 2f * math.PI / PolarA, out float sa, out float ca);
                            math.sincos(b * 2f * math.PI / PolarA, out float sb, out float cb);
                            float ax = ca * (ra + off), az = sa * (ra + off), bx = cb * (rb + off), bz = sb * (rb + off);
                            float dx = bx - ax, dz = bz - az, len = math.sqrt(dx * dx + dz * dz);
                            if (len < 1e-4f) continue;
                            // the lift's top: a little over the pour, but never over the structure's own top there
                            float segTop = jUp < 0 || s.ROut[jUp * PolarA + a] <= 0 || s.ROut[jUp * PolarA + b] <= 0 ? math.min(top, y + math.min(s.PolarTop, rel + .008f) + .003f) : top;
                            SBox(Kit.Box, (ax + bx) * .5f, (az + bz) * .5f, bottom, new float3(len + .0025f, segTop - bottom, .004f),
                                CnTimber * (.9f + .2f * Hash(s.Seed + a, inner + 3)), math.atan2(-dz, dx));
                        }
                    }
            }
            else if (s.Field && !s.Upgrade && !far && p >= .2f && p < .9f && H > .02f)
            {
                // (not captured yet) a field defence goes up in formwork lifts: timber shutters round the outline of the part still rising (the cells
                // of the height map taller than the pour), from just under the pour to a little over it
                float rel = clipY - y;
                float cw = 2 * hw / Grid, cd = 2 * hd / Grid;
                for (int k = 0; k < Grid; k++)
                    for (int i = 0; i < Grid; i++)
                    {
                        float ch = s.Height[k * Grid + i];
                        if (ch < rel + .004f || ch < .02f) continue;
                        float top = y + math.min(rel + .016f, ch + .004f), bottom = math.max(y, clipY - .03f);
                        float cx = -hw + (i + .5f) * cw, cz = -hd + (k + .5f) * cd;
                        for (int e = 0; e < 4; e++)
                        {
                            int ni = i + (e == 0 ? -1 : e == 1 ? 1 : 0), nk = k + (e == 2 ? -1 : e == 3 ? 1 : 0);
                            bool open = ni < 0 || nk < 0 || ni >= Grid || nk >= Grid || s.Height[nk * Grid + ni] < rel + .004f;
                            if (!open) continue;
                            bool alongX = e >= 2; float sgn = e == 0 || e == 2 ? -1 : 1;
                            SBox(Kit.Box, alongX ? cx : cx + sgn * (cw * .5f + .002f), alongX ? cz + sgn * (cd * .5f + .002f) : cz, bottom,
                                alongX ? new float3(cw + .004f, top - bottom, .004f) : new float3(.004f, top - bottom, cd + .004f), CnTimber * (.9f + .2f * Hash(s.Seed + i, k + e)));
                        }
                    }
            }
            if (frame > 0 && tear < .01f && !far && !s.Field)
            {
                bool steel = s.Era >= 2;
                var col = (steel ? CnPrimer : CnColumn);
                float thick = s.Small ? .009f : .013f;
                int nx = s.Small ? 1 : math.clamp((int)math.round(2 * hw / .22f), 1, 5), nz = s.Small ? 1 : math.clamp((int)math.round(2 * hd / .22f), 1, 5);
                const float storey = WorldScale.Storey;
                for (int k = 0; k <= nz; k++)
                    for (int i = 0; i <= nx; i++)
                    {
                        bool edge = i == 0 || k == 0 || i == nx || k == nz;
                        if (!edge && s.Lod > 0) continue;
                        float lx = -hw + 2 * hw * i / nx, lz = -hd + 2 * hd * k / nz;
                        float top = s.TopAt(lx * .98f, lz * .98f);
                        if (top < .03f) continue;
                        float h = top * frame;
                        if (y + h <= clipY - .002f) continue;   // inside the walls already
                        SBox(Kit.Box, lx, lz, y, new float3(thick, h, thick), col);
                        if (frame < 1f && near)
                        {
                            SBox(Kit.Box, lx - thick * .25f, lz, y + h, new float3(.0025f, .022f, .0025f), CnRust);
                            SBox(Kit.Box, lx + thick * .25f, lz + thick * .2f, y + h, new float3(.0025f, .018f, .0025f), CnRust);
                        }
                    }
                float frameTop = H * frame;
                for (float ly = storey; ly < frameTop - .01f; ly += storey)
                {
                    if (y + ly < clipY - .004f) continue;
                    // ring beams round the footprint, cross beams inside, a slab edge reading as a grey band
                    // fixall: along the footprint's own faces (an L-shaped building's beams no longer cross its empty corner),
                    // only where that part of the structure stands this tall; the slab's edge a grey band inside each
                    foreach (var r in s.Runs)
                    {
                        bool alongX = r.Side < 2; float sgn = (r.Side & 1) == 0 ? -1 : 1;
                        float c0 = (r.A0 + r.B0) * .5f, l0 = r.B0 - r.A0;
                        if (RunTop(s, r, c0) < ly - .004f) continue;
                        SBox(Kit.Box, alongX ? c0 : r.Face, alongX ? r.Face : c0, y + ly - .012f, alongX ? new float3(l0 + thick, .012f, thick) : new float3(thick, .012f, l0 + thick), col);
                        if (RunTop(s, r, c0) <= ly + .02f) continue;
                        float strip = math.min(.035f, (alongX ? hd : hw) * .3f);
                        SBox(Kit.Concrete, alongX ? c0 : r.Face - sgn * strip * .5f, alongX ? r.Face - sgn * strip * .5f : c0, y + ly - .006f,
                            alongX ? new float3(l0 * .97f, .006f, strip) : new float3(strip, .006f, math.max(.002f, l0 * .97f - 2 * strip)), CnConcrete * .95f);
                    }
                }
            }
            // ---- the structure itself, revealed from the ground up (raw at first, painted at the end)
            if (!s.ItemsGone)
            {
                // (an upgraded building draws itself through its cell: its site only adds the scaffold, workers and stores)
                // (far: the block below; the whole structure's instances are not worth their draw from the operational view)
                if (s.Captured && !s.Upgrade && !far)
                {
                    float raw = 1f - Ramp(p, .88f, .985f);
                    float rawCode = math.round(math.saturate(raw) * 8f) * 16f;
                    int lo = s.Lod >= 1 ? 1 : 0;
                    for (int i = 0; i < s.Items.Count; i++)
                    {
                        var (part, data) = s.Items[i];
                        if (s.ItemBox[i].x > clipY) continue;   // not begun
                        // fixall: flat ground work (an apron, paving, a gravel ring) is laid at the end, whole: revealed at the working
                        // edge it took the dark pour line along its whole length (the dark outline by the AA site)
                        bool flat = s.ItemBox[i].y < s.Base + .012f;
                        if (flat && p < .9f) continue;
                        data.Color = new float4(data.Color.xyz * genTint, 1000f + rawCode + (flat ? 15.99f : math.clamp(clipY - data.Row1.w + 2f, 0f, 15.99f)));
                        gen.Static.Add((ItemCode + part * 2 + (part >= (int)Part.Count ? lo : 0), data));
                    }
                }
                else if (!s.Upgrade && reveal > 0 && s.DoneAt < 0)
                {
                    // far, or not captured yet: a raw block of the footprint to the reveal height
                    SBox(Kit.Concrete, 0, 0, y, new float3(2 * hw * .94f, H * reveal * .8f, 2 * hd * .94f), CnConcrete * .92f);
                }
                // a turret head lowered onto its ring at the end (from 80 %), on a crane line
                if (!s.Upgrade && s.Head != null && p >= .8f && !far)
                {
                    int hi = headNames.IndexOf(s.Head); if (hi < 0) { headNames.Add(s.Head); hi = headNames.Count - 1; }
                    float drop = (1f - Ease(Ramp(p, .8f, .94f))) * .22f;
                    var at = s.HeadPivot + new float3(0, drop, 0);
                    S(HeadCode + hi, at, s.HeadRest + (1f - Ramp(p, .8f, .94f)) * .8f, new float3(s.HeadScale), s.HeadColor);
                    if (drop > .002f && p < .95f)
                    {
                        // fixall: a truck-mounted crane beside the position holds it on its line (it hung from the sky)
                        float side = Hash(s.Seed, 47) < .5f ? -1f : 1f;
                        var truck = Lg(s, side * (hw + margin + .07f), -hd * .3f);
                        float tipY = at.y + .11f;   // just over the head on its line
                        var tip = new float3(s.HeadPivot.x, tipY, s.HeadPivot.z);
                        float tyaw = math.atan2(world.Grid.DxWrap(truck.x, tip.x), tip.z - truck.z);
                        STruck(s, truck, tyaw + math.PI, WorldScale.Vehicle * .85f, new float3(.78f, .62f, .2f));
                        var foot = truck + new float3(0, .035f, 0);
                        SBeam(foot, tip, .011f, new float3(.82f, .66f, .18f));
                        SBeam(new float3(tip.x, at.y + .045f, tip.z), tip, .0018f, new float3(.2f));
                        SBeam(foot + new float3(0, -.005f, 0), math.lerp(foot, tip, .35f) + new float3(0, -.01f, 0), .006f, new float3(.4f));   // the ram
                    }
                }
            }
            // ---- scaffold round the bounds, bay by bay and lift by lift, a little ahead of the work; down from the top at the end
            float scaffold = s.Upgrade ? s.UpgradeStage / 4f : Ramp(p, .18f, .5f);
            if (s.Field && H < .3f) scaffold = 0;   // a low defence is shuttered, not scaffolded
            float strike = s.Upgrade ? 0f : Ramp(p, .95f, 1f);
            if (scaffold > 0 && tear < 1f)
            {
                const float bayLen = ScafBay, lift = ScafLift, depth = ScafDepth, gap = ScafGap;
                // fixall: round the footprint's own faces (MaskRuns), so an L-shaped or scattered facility is scaffolded round
                // its blocks, not in one rectangle round all of them
                for (int ri = 0; ri < s.Runs.Count; ri++)
                {
                    var run = s.Runs[ri];
                    int side = run.Side;
                    bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                    float len = run.B - run.A, mid = (run.A + run.B) * .5f;
                    float edge = run.Face + sgn * gap;   // the inner edge of the bays (signed, in the site frame)
                    float yaw = s.Yaw + (alongX ? (sgn > 0 ? 0 : math.PI) : (sgn > 0 ? math.PI * .5f : -math.PI * .5f));
                    int n = math.max(1, (int)math.round(len / bayLen));
                    float bl = len / n;
                    if (s.Lod == 1)
                    {
                        // middle distance: ledgers and decks per lift along the face, a standard every other bay
                        float hgt1 = RunTop(s, run, mid);
                        if (hgt1 < .02f) hgt1 = H * .5f;
                        hgt1 = (hgt1 + .028f) * scaffold * (1f - strike) * (1f - Ease(tear));
                        int lifts1 = math.max(tear < .8f ? 1 : 0, (int)math.ceil(hgt1 / lift - .15f));
                        float cx = alongX ? mid : edge + sgn * depth * .5f, cz = alongX ? edge + sgn * depth * .5f : mid;
                        float ox = alongX ? 0 : sgn * depth * .5f, oz = alongX ? sgn * depth * .5f : 0;
                        for (int k = 1; k <= lifts1; k++)
                        {
                            float ly = y + k * lift;
                            SBox(Kit.Box, cx + ox, cz + oz, ly - .003f, alongX ? new float3(len, .003f, .003f) : new float3(.003f, .003f, len), new float3(.58f, .59f, .57f));
                            SBox(Kit.Box, cx, cz, ly - lift + .001f, alongX ? new float3(len, .003f, depth) : new float3(depth, .003f, len), new float3(.52f, .42f, .29f));
                        }
                        for (int i = 0; i <= n; i += 2)
                        {
                            float t = run.A + i * bl;
                            SBox(Kit.Box, alongX ? t : cx + ox, alongX ? cz + oz : t, y, new float3(.003f, lifts1 * lift, .003f), new float3(.58f, .59f, .57f));
                        }
                        continue;
                    }
                    if (far)
                    {
                        float hgt = RunTop(s, run, mid) * scaffold * (1f - strike) * (1f - tear) + lift;
                        SBox(Kit.Box, alongX ? mid : edge + sgn * depth * .5f, alongX ? edge + sgn * depth * .5f : mid, y, alongX ? new float3(len, hgt, depth) : new float3(depth, hgt, len), new float3(.52f, .52f, .5f));
                        continue;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        float t = -len * .5f + (i + .5f) * bl;
                        float lx = alongX ? mid + (sgn > 0 ? t : -t) : edge, lz = alongX ? edge : mid + (sgn > 0 ? -t : t);
                        float local = RunTop(s, run, alongX ? lx : lz);
                        if (local < .02f) local = H * .5f;
                        float want = (local + .028f) * scaffold;
                        want *= 1f - strike;
                        want *= 1f - Ease(tear);
                        int lifts = math.max(scaffold > 0 && tear < .8f ? 1 : 0, (int)math.ceil(want / lift - .15f));
                        uint h = (uint)(s.Seed * 31 + ri * 7 + i * 13);
                        bool brace = (i + ri) % 3 == 1;
                        for (int k = 0; k < lifts; k++)
                        {
                            var at = s.Local(lx, lz, y + k * lift);
                            S(brace ? Kit.BayBrace : Kit.Bay, at, yaw, new float3(bl / (2.5f) , M, M), CnWhite);
                            if (!s.Upgrade && k >= 1 && k < lifts - 1 + (lifts > 2 ? 1 : 0) && p > .3f && p < .93f && Hash((int)h, k + 5) < .32f)
                                S(Kit.Net, at, yaw, new float3(bl / 2.5f, M, M), CnWhite);
                        }
                    }
                }
            }
            if (far || tear >= .5f) return;
            // ---- the fence round the plot (gate on the front), stacks of materials by the gate, the site cabin
            if (!s.Upgrade && p < .999f && near)
            {
                const float panel = 3.5f * M;
                float fx = hw + margin, fz = hd + margin;
                for (int side = 0; side < 4; side++)
                {
                    bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                    float len = alongX ? 2 * fx : 2 * fz;
                    int n = math.max(1, (int)math.round(len / panel));
                    float pl = len / n;
                    float yaw = s.Yaw + (alongX ? 0 : math.PI * .5f);
                    for (int i = 0; i < n; i++)
                    {
                        if (side == 1 && n >= 3 && i == n / 2) continue;   // the gate
                        float t = -len * .5f + (i + .5f) * pl;
                        float lx = alongX ? t : sgn * fx, lz = alongX ? sgn * fz : t;
                        var at = s.Local(lx, lz, 0); at.y = Ground(at.x, at.z) - .004f;
                        S(Kit.Fence, at, yaw, new float3(pl / 3.5f, M, M), CnWhite);
                    }
                }
            }
            if ((s.Upgrade || (p > .04f && p < .97f)) && !s.Small)
            {
                float gz = hd + margin * .45f;
                S(Kit.StackA, Lg(s, -hw * .55f, gz), s.Yaw + .1f, new float3(M * .8f), CnWhite);
                S(Kit.StackB, Lg(s, hw * .2f, gz + .005f), s.Yaw + math.PI * .5f, new float3(M * .8f), CnWhite);
                if (s.Big) S(Kit.StackC, Lg(s, hw * .7f, gz), s.Yaw + math.PI * .5f + .15f, new float3(M * .8f), CnWhite);
                if (s.Big && !s.Upgrade) S(Kit.Hut, Lg(s, -hw - margin * .2f, -hd - margin * .2f), s.Yaw + math.PI * .5f, new float3(M * .8f), CnWhite);
            }
            else if (s.Small && p > .04f && p < .97f)
                S(Kit.StackB, Lg(s, -hw - margin * .4f, 0), s.Yaw, new float3(M * .6f), CnWhite);
            // ---- plant: the excavator at the pit, the mixer at the pour, a lorry with materials during the frame and walls
            if (!s.Upgrade && !s.Small && near && !s.Field)
            {
                if (p < .21f) S(Kit.DigBase, DigAt(s), s.Yaw + math.PI, new float3(M * .85f), CnWhite);
                if (p >= .13f && p < .3f) S(Kit.Mixer, Lg(s, -hw * .3f, hd + margin + .09f), s.Yaw + math.PI * .5f, new float3(M * .85f), CnWhite);
                if (p >= .3f && p < .85f && s.Big) STruck(s, Lg(s, hw * .2f, hd + margin + .1f), s.Yaw - math.PI * .5f, WorldScale.Vehicle * .85f, new float3(.62f, .63f, .6f));
            }
            // ---- the tower crane over big sites (its slewing top is animated near the camera)
            if (s.Big && ((!s.Upgrade && p >= .1f && p < .985f) || s.Upgrade))
            {
                CraneAt(s, out var mast, out float mastH, out float reach);
                S(Kit.Concrete, mast, s.Yaw, new float3(.085f, .012f, .085f), CnConcrete * .9f);
                S(Kit.Mast, mast + new float3(0, .01f, 0), s.Yaw, new float3(M, mastH / (10f * M) * M, M), CnWhite);
                if (!near) S(Kit.Slew, mast + new float3(0, mastH + .01f, 0), CraneHome(s, mast), new float3(math.clamp(reach / (24f * M), .4f, .85f) * M), CnWhite);
            }
        }

        /// <summary>A field position's footing cell: under the structure, inside the ellipse of its footprint (most are round).</summary>
        static bool Footing(BuildSite s, int i, int k)
        {
            float u = (i + .5f) / Grid * 2f - 1f, v = (k + .5f) / Grid * 2f - 1f;
            return s.Height[k * Grid + i] >= .02f && u * u + v * v <= 1.05f;
        }

        static float Margin(BuildSite s) => math.clamp(.045f + .1f * math.max(s.HalfW, s.HalfD), .045f, .11f);
        float3 DigAt(BuildSite s) => Lg(s, s.HalfW * .45f, s.HalfD + Margin(s) * .2f);

        /// <summary>A point on the ground in the site's frame: on the graded pad inside the plot, else on the terrain.</summary>
        float3 Lg(BuildSite s, float lx, float lz)
        {
            var p = s.Local(lx, lz, 0); p.y = Ground(p.x, p.z) - .003f;
            float m = Margin(s) + .01f;
            if (!s.Upgrade && s.DoneAt < 0 && math.abs(lx) <= s.HalfW + m && math.abs(lz) <= s.HalfD + m)
                p.y = s.Field ? p.y + .003f + FieldPadLift
                    : math.abs(lx) <= s.HalfW + PitStrip && math.abs(lz) <= s.HalfD + PitStrip ? math.max(p.y, s.Base + PitLift - .0005f)   // fixall: in the pit
                    : math.max(p.y, s.Base + PadLift - .001f);
            return p;
        }

        void CraneAt(BuildSite s, out float3 mast, out float mastH, out float reach)
        {
            float hw = s.HalfW, hd = s.HalfD;
            float lx = (Hash(s.Seed, 41) < .5f ? -1 : 1) * (hw + .05f), lz = -(hd + .05f);
            mast = s.Local(lx, lz, s.Base);
            mastH = (s.Top - s.Base) + .16f;
            reach = math.sqrt((2 * hw + .05f) * (2 * hw + .05f) + (2 * hd + .05f) * (2 * hd + .05f)) * .9f;
        }

        float CraneHome(BuildSite s, float3 mast)
        {
            var c = s.Local(0, 0, 0);
            return math.atan2(world.Grid.DxWrap(mast.x, c.x), c.z - mast.z);
        }

        // ------------------------------------------------------------------ the animated pieces of the nearest sites
        void D(Kit k, float3 mapPos, float mapYaw, float3 size, float3 color, float emission = 0f)
        {
            BuildBatch(buildDynamic, (int)k, true).Add(InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), size, new float4(color, emission)));
            BuildDynamic++;
        }

        void AnimateSite(BuildSite s, float time)
        {
            float p = s.DoneAt >= 0 ? 1f : s.Shown;
            if (s.DoneAt >= 0) return;
            bool active = !s.Paused;
            float hw = s.HalfW, hd = s.HalfD, y = s.Base, H = s.Top - s.Base;
            float phase = (s.Seed & 1023) * .37f;
            // crane: slow slews back and forth over the work, the hook rising and falling with a load
            if (s.Big && ((!s.Upgrade && p >= .1f && p < .985f) || s.Upgrade))
            {
                CraneAt(s, out var mast, out float mastH, out float reach);
                float sj = math.clamp(reach / (24f * M), .4f, .85f);
                float home = CraneHome(s, mast);
                float yaw = home + (active ? math.sin(time * .11f + phase) * .7f : 0f);
                var top = mast + new float3(0, mastH + .01f, 0);
                D(Kit.Slew, top, yaw, new float3(sj * M), CnWhite);
                float r = 15f * M * sj * (.75f + .25f * math.sin(time * .07f + phase * 2f));
                float drop = active ? .5f + .5f * math.sin(time * .23f + phase) : .2f;
                float hookY = math.lerp(top.y - .02f, s.Base + H * RevealOf(s, p) + .04f, drop);
                var hook = top + new float3(math.sin(yaw) * r, 0, math.cos(yaw) * r); hook.y = hookY;
                D(Kit.Hook, hook, yaw, new float3(sj * M * 1.4f), CnWhite);
                D(Kit.Box, hook + new float3(0, .03f * sj, 0), 0, new float3(.0018f, top.y + .03f - hook.y - .03f * sj, .0018f), new float3(.2f));
                if (active && drop > .25f) D(Kit.Box, hook - new float3(0, .025f, 0), yaw + 1.2f, new float3(.012f, .008f, .1f), CnTimber);
                // fixall: the winch now and then (a sound, CityRenderer.ConstructionFx kind 4)
                if (active && time >= s.NextCrane) { s.NextCrane = time + 6f + Hash(s.Seed, (int)time) * 6f; ConstructionFx.Add(new BuildFx { At = top, Kind = 4 }); }
            }
            if (!active) return;
            // excavator: the house swings between the pit and the spoil
            if (!s.Upgrade && !s.Small && p < .21f)
            {
                var at = DigAt(s);
                float swing = math.sin(time * .6f + phase) * .9f;
                D(Kit.DigTop, at, s.Yaw + math.PI + swing, new float3(M * .85f), CnWhite);
                if (time >= s.NextFx) { s.NextFx = time + 1.6f + Hash(s.Seed, (int)time) * 1.5f; ConstructionFx.Add(new BuildFx { At = at + new float3(math.sin(s.Yaw + math.PI + swing) * .2f, 0, math.cos(s.Yaw + math.PI + swing) * .2f), Kind = 1 }); }
            }
            // workers: on the ground early, welding on the frame, then on the scaffold decks at the working edge
            int n = s.Small ? 2 : s.Big ? 5 : 3;
            if (s.Upgrade) n = s.Small ? 1 : 3;
            const float lift = 2f * M, depth = .8f * M;
            float clipY = y + H * (s.Upgrade ? 1f : RevealOf(s, p));
            float frameTop = H * (s.Upgrade ? 0f : Ramp(p, .24f, .52f));
            for (int w = 0; w < n; w++)
            {
                float u = Hash(s.Seed, 60 + w), v = Hash(s.Seed, 80 + w);
                float wp = phase + w * 1.7f;
                int side = (int)(u * 4) & 3;
                bool alongX = side < 2; float sgn = (side & 1) == 0 ? -1 : 1;
                // a carrier walks back and forth along a side; the others work at a spot
                bool carrier = w == n - 1 && n > 1;
                float t = carrier ? math.sin(time * .35f + wp) : (v * 2f - 1f) * .8f;
                float3 at; float yaw;
                float deckY;
                bool onScaffold = s.Upgrade || p >= .5f;
                bool welder = !s.Upgrade && p >= .26f && p < .6f && !carrier && w % 2 == 0;
                if (welder && frameTop > .04f)
                {
                    // on the top floor of the frame, at a column on the edge
                    float level = math.floor(frameTop / WorldScale.Storey) * WorldScale.Storey;
                    float lx = alongX ? t * hw : sgn * hw * .92f, lz = alongX ? sgn * hd * .92f : t * hd;
                    at = s.Local(lx, lz, y + math.max(level, .0f) + .001f);
                    yaw = s.Yaw + (alongX ? (sgn > 0 ? 0 : math.PI) : (sgn > 0 ? math.PI * .5f : -math.PI * .5f)) + math.PI;
                    D(Kit.WorkerD, at, yaw, new float3(M), CnWhite);
                    // sparks at the torch: a few hot specks, re-thrown every frame
                    float3 tip = at + new float3(math.sin(yaw) * .62f * M, .42f * M, math.cos(yaw) * .62f * M);
                    for (int k = 0; k < 4; k++)
                    {
                        float a = Hash((int)(time * 30f) + w * 7, k) * 6.283f, rr = Hash((int)(time * 30f) + w * 7, k + 9) * .006f;
                        D(Kit.Box, tip + new float3(math.cos(a) * rr, -Hash((int)(time * 30f), k + 3) * .006f, math.sin(a) * rr), 0, new float3(.0012f), new float3(1f, .78f, .42f), 7f);
                    }
                    if (time >= s.NextWeld) { s.NextWeld = time + .35f + Hash(s.Seed + w, (int)(time * 10f)) * .9f; ConstructionFx.Add(new BuildFx { At = tip, Kind = 0 }); }
                    continue;
                }
                if (onScaffold && !carrier)
                {
                    // on a scaffold deck at the working edge, facing the wall (fixall: on one of the footprint's faces)
                    var run = s.Runs.Count > 0 ? s.Runs[(int)(u * 997f) % s.Runs.Count] : default;
                    if (s.Runs.Count > 0) { alongX = run.Side < 2; sgn = (run.Side & 1) == 0 ? -1 : 1; }
                    float edge = s.Runs.Count > 0 ? run.Face + sgn * (.008f + depth * .5f) : sgn * ((alongX ? hd : hw) + .008f + depth * .5f);
                    float along = s.Runs.Count > 0 ? (run.A0 + run.B0) * .5f + t * (run.B0 - run.A0) * .5f : t * (alongX ? hw : hd);
                    int k = math.max(0, (int)math.floor((clipY - y) / lift) - (s.Upgrade ? 1 : 0));
                    if (s.Upgrade) k = math.min(k, math.max(0, s.UpgradeStage - 1));
                    if (s.Runs.Count > 0) k = math.min(k, math.max(0, (int)math.ceil((RunTop(s, run, along) + .028f) / lift - .15f) - 1));
                    deckY = y + k * lift + .004f;
                    float lx = alongX ? along : edge, lz = alongX ? edge : along;
                    at = s.Local(lx, lz, deckY);
                    yaw = s.Yaw + (alongX ? (sgn > 0 ? math.PI : 0) : (sgn > 0 ? -math.PI * .5f : math.PI * .5f));
                }
                else
                {
                    // on the ground: at the forms early, between the stacks and the building later
                    float edge = (alongX ? hd : hw) + (carrier ? .05f : .012f);
                    float lx = alongX ? t * hw : sgn * edge, lz = alongX ? sgn * edge : t * hd;
                    at = Lg(s, lx, lz);
                    if (!s.Upgrade && p >= .15f && !carrier) at.y = math.max(at.y, y + PitLift + .001f);
                    bool ahead = math.cos(time * .35f + wp) > 0;
                    yaw = carrier ? s.Yaw + (alongX ? (ahead ? math.PI * .5f : -math.PI * .5f) : (ahead ? 0f : math.PI))
                        : s.Yaw + (alongX ? (sgn > 0 ? math.PI : 0) : (sgn > 0 ? -math.PI * .5f : math.PI * .5f));
                }
                if (carrier)
                {
                    float bob = math.abs(math.sin(time * 5.5f + wp)) * .0015f;
                    D(Kit.WorkerC, at + new float3(0, bob, 0), yaw, new float3(M), CnWhite);
                }
                else
                {
                    bool up = math.frac(time * 1.6f + wp * .31f) < .55f;
                    D(up ? Kit.WorkerA : Kit.WorkerB, at, yaw, new float3(M), CnWhite);
                    // fixall: hammering now and then (a sound, ConstructionFx kind 3)
                    if (time >= s.NextHammer) { s.NextHammer = time + 1.6f + Hash(s.Seed + w, (int)(time * 3f)) * 2.4f; ConstructionFx.Add(new BuildFx { At = at, Kind = 3 }); }
                }
            }
        }
    }
}
