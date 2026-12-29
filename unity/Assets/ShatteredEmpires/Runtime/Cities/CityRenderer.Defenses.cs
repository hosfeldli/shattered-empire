using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Field defenses built in Blender (tools/blender/build_defenses.py): one static body per emplacement
    /// (Def_*.bytes, laid out by Models/DefenseLayout.txt) and, for gun positions, a separate turret head
    /// (Def_*_head*.bytes) that is drawn every frame so it can track what it shoots at.
    ///
    /// - Readable at strategic zoom: bodies are larger than the old recipes, heads take a team-tinted paint.
    /// - AA reads as AA: elevated twin (level 1) or quad (level 2+) barrels, a fire-control radar at level 3;
    ///   it scans the sky when idle and slews toward each target it fires at (<see cref="NoteShot"/>).
    /// - Upgrade levels are visible: team rank bars on the front plate (one per level), a ring of blast
    ///   blocks from level 2 that becomes a banded wall at level 3, and heavier heads (twin guns, shields).
    /// Types without a model keep their module recipe.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        enum TurretKind { AntiTank, AntiAir, MachineGun, Fortress, Artillery }

        sealed class DefenseKind
        {
            public Part Body;
            public string Layout, Head;
            public bool StagedOnly;   // the staged model is the whole body (no Def_ body under it, also on the construction site)
            public TurretKind Kind;
            public bool Levelled;          // heads come in three upgrade levels (Def_*_head1..3)
            public float Ring;             // radius of the level 2/3 blast-block ring (0: none)
        }

        static readonly Dictionary<string, DefenseKind> DefenseKinds = new Dictionary<string, DefenseKind>
        {
            // fb/turrets (2026-12-26): the sandbag barricade ("barricade" / "sandbags") is retired: old saves refund it (server persist.retireBuildings)
            ["guard_post"] = new DefenseKind { Body = Part.DefGuardPost, Layout = "guard_post", Ring = .25f },
            ["watchtower"] = new DefenseKind { Body = Part.DefGuardPost, Layout = "guard_post", Ring = .25f },
            ["bunker"] = new DefenseKind { Body = Part.DefBunker, Layout = "bunker", Ring = .43f },
            ["turret"] = new DefenseKind { Body = Part.DefAtBase, Layout = "turret", Head = "Def_at_head", Kind = TurretKind.AntiTank, Levelled = true, Ring = .38f },
            ["at_emplacement"] = new DefenseKind { Body = Part.DefAtBase, Layout = "turret", Head = "Def_at_head", Kind = TurretKind.AntiTank, Levelled = true, Ring = .38f },
            ["aa_battery"] = new DefenseKind { Body = Part.DefAaBase, Layout = "aa_battery", Head = "Def_aa_head", Kind = TurretKind.AntiAir, Levelled = true, Ring = .37f },
            ["city_turret"] = new DefenseKind { Body = Part.DefMgBase, Layout = "city_turret", Head = "Def_mg_head", Kind = TurretKind.MachineGun, Levelled = true, Ring = .23f },
            ["fort"] = new DefenseKind { Body = Part.DefFort, Layout = "fort", Head = "Def_fort_head", Kind = TurretKind.Fortress },
            ["outpost"] = new DefenseKind { Body = Part.DefFort, Layout = "fort", Head = "Def_fort_head", Kind = TurretKind.Fortress },
            ["sensor_post"] = new DefenseKind { Body = Part.DefSensor, Layout = "sensor_post", Ring = .27f },
            ["artillery_post"] = new DefenseKind { Body = Part.DefArtilleryBase, Layout = "artillery_post", Head = "Def_artillery_head", Kind = TurretKind.Artillery, Ring = .47f },
            ["repair_point"] = new DefenseKind { Body = Part.DefRepair, Layout = "repair_point" },
        };

        sealed class TurretMount
        {
            public float3 Pivot, Color;
            public float Rest, Aim, ShotAt = -100f;
            public float2 Target;
            public string Head;
            public TurretKind Kind;
            public int Level;
            public bool Memory;
            /// <summary>Head scale and the upgrade props drawn with it (CityRenderer.UpgradeKit.cs).</summary>
            public float Scale = 1f;
            public int Kit;
            /// <summary>fb/buildfeel: when the turret came alive (its construction finished; the head sweeps its arc once), -1 never.</summary>
            public float Wake = -1f;
            /// <summary>fb/defpass3: the head's team-painted panels (&lt;head&gt;_team, null when it has none or -perf-off deftrim), the
            /// head they were looked up for, and their paint (zero: the head's own colour).</summary>
            public string Trim, TrimFor;
            public float3 Team;
            /// <summary>fb/farfps: the head's batch and its trim's, looked up once per head (AnimateTurrets), and the head they are for.</summary>
            public InstanceBatch Batch, TrimBatch;
            public string BatchFor;
        }
        int turretRevision = int.MinValue;
        /// <summary>fb/farfps (diagnostics): turret mounts animated, and heads drawn, this frame.</summary>
        public static int HeadMounts, HeadsDrawn, KitHeads;
        public static double KitMs;   // fb/farfps diagnostics: heads with an upgrade kit drawn this frame and their cost (MountKit)
   // fb/farfps: the structure revision the mounts were last checked against

        readonly Dictionary<int, TurretMount> mounts = new Dictionary<int, TurretMount>();
        /// <summary>Headless MG positions (the bunker, 2026-11-18): the embrasure centre per building id (map space). Its
        /// sustained bursts (server def.burst) leave the firing slit facing the target instead of the roof.</summary>
        readonly Dictionary<int, float3> embrasures = new Dictionary<int, float3>();
        const float EmbrasureReach = .24f, EmbrasureHeight = .11f;
        readonly Dictionary<string, InstanceBatch> headBatches = new Dictionary<string, InstanceBatch>();
        readonly List<int> staleMounts = new List<int>();
        float turretClock = float.NaN;

        /// <summary>Whether a structure type is kept off the carriageway: every field defense.</summary>
        static bool RoadsideDefense(string type)
            => type != null && DefenseKinds.ContainsKey(type);

        /// <summary>How far a defense's body reaches from its centre (its plinth / blast ring), for the roadside offset.</summary>
        static float DefenseClearance(string type)
        {
            if (type == "fort" || type == "outpost") return .40f;
            if (type == "artillery_post") return .36f;
            var kind = DefenseKinds[type];
            return kind.Ring > 0 ? kind.Ring * .78f : .22f;
        }

        /// <summary>
        /// Roads keep their natural line; a defense never deflects them (it marks no street parcel, CityRenderer.Update).
        /// Instead a defense whose body would reach onto a drawn carriageway (hex streets or compound roads,
        /// <see cref="RoadCurve.RoadDistance"/>) is drawn beside it: pushed square off the road to the side it already
        /// leans to (a building exactly on the crown line picks a side from its id), at most <see cref="MaxRoadsideShift"/>.
        /// The server refuses or snaps defense placement on road tiles, so this is normally a few centimetres; it
        /// covers older saves and the half-streets that cross into a neighbouring hex. Deterministic: it depends only
        /// on the drawn roads (hex roads, built parcels and the published compound lanes) and the building id.
        /// </summary>
        float2 RoadsidePosition(in BuildingRecord b, float2 p)
        {
            if (!RoadsideDefense(b.Type)) return p;
            float clear = DefenseClearance(b.Type) + .03f;
            var start = p;
            for (int pass = 0; pass < 3; pass++)
            {
                float distance = RoadCurve.RoadDistance(world, p, out var axis, out _);
                if (!(distance < clear)) break;
                var normal = new float2(-axis.y, axis.x);
                float plus = RoadCurve.RoadDistance(world, p + normal * .04f, out _, out _);
                float minus = RoadCurve.RoadDistance(world, p - normal * .04f, out _, out _);
                float sign = math.abs(plus - minus) < 1e-4f ? (Hash(b.Id, 911) < .5f ? 1f : -1f) : plus > minus ? 1f : -1f;
                p += normal * sign * (clear - distance + .01f);
            }
            var shift = p - start;
            float length = math.length(shift);
            return length > MaxRoadsideShift ? start + shift * (MaxRoadsideShift / length) : p;
        }

        const float MaxRoadsideShift = .55f;

        /// <summary>Re-dirty the cells of roadside defenses within reach of a compound whose lanes changed (not its own cell).</summary>
        void DirtyRoadsideDefenses(in ObjectiveSite site)
        {
            int home = world.ChunkOf(site.Tile);
            var origin = new float2(site.X, site.Z);
            foreach (var b in structures.Buildings.Values)
            {
                if (!b.HasPosition || b.Tile < 0 || b.Tile >= world.Grid.N || !RoadsideDefense(b.Type)) continue;
                var at = new float2(world.Grid.NearX(b.X, site.X), b.Z);
                if (math.distancesq(at, origin) > 7.5f * 7.5f) continue;
                int cell = world.ChunkOf(b.Tile);
                if (cell != home) dirty.Add(cell);
            }
        }

        /// <summary>A defense's ground datum: low enough that its plinth meets the slope, not the corner peaks.</summary>
        float DefenseDatum(float x, float z, float radius)
        {
            float sum = Ground(x, z), low = sum;
            for (int k = 0; k < 4; k++)
            {
                math.sincos(k * math.PI * .5f + .4f, out float s, out float co);
                float h = Ground(x + s * radius, z + co * radius);
                sum += h; low = Mathf.Min(low, h);
            }
            return Mathf.Max(low, sum / 5f - .012f) - .006f;
        }

        /// <summary>Draw an authored field defense; false keeps the module recipe.</summary>
        /// <summary>
        /// A field defense under construction: its own body rising with progress in raw concrete and timber, on its
        /// own small footprint (Review V: the generic construction site drew a house-sized plot and a gable house).
        /// </summary>
        bool DefenseSite(in BuildingRecord b, float cx, float cz, float yaw)
        {
            if (!b.HasPosition || !DefenseKinds.TryGetValue(b.Type, out var kind) || AuthoredMesh(kind.Body, null) == null) return false;
            float prog = Mathf.Clamp01(b.Progress / 100f);
            float ground = DefenseDatum(cx, cz, kind.Ring > 0 ? kind.Ring * .55f : .2f);
            float memory = b.Memory ? .6f : 1f;
            // a staged-only kind: its stage s0 going up, not a raw concrete body
            if (b.Type == "city_turret" && Turret2) PutStaged("city_turret2", 0, new float3(cx, ground, cz), yaw, new float3(1, math.max(.2f, prog), 1), new float3(1) * memory);   // fb/turrets
            else if (kind.StagedOnly && HasStaged(b.Type)) PutStaged(b.Type, 0, new float3(cx, ground, cz), yaw, new float3(1, math.max(.2f, prog), 1), new float3(1) * memory);
            else Put(kind.Body, new float3(cx, ground, cz), yaw, new float3(1, math.max(.2f, prog), 1), new float3(.86f, .84f, .80f) * memory);
            // scaffold posts and a timber stack round the work, the team's survey tape on the posts
            float r = kind.Ring > 0 ? kind.Ring * .62f : .2f;
            var timber = new float3(.55f, .44f, .30f) * memory;
            var team = CivColor(b.Owner).xyz * memory;
            for (int k = 0; k < 4; k++)
            {
                float a = yaw + k * math.PI * .5f + math.PI * .25f;
                var p = new float3(cx + math.sin(a) * r, ground, cz + math.cos(a) * r);
                Put(Part.Box, p, yaw, new float3(.012f, .09f, .012f), timber);
                Put(Part.Box, p + new float3(0, .07f, 0), yaw, new float3(.018f, .012f, .018f), team, .4f);
            }
            Put(Part.Box, new float3(cx + math.sin(yaw + 2.4f) * r * .8f, ground, cz + math.cos(yaw + 2.4f) * r * .8f), yaw + .6f, new float3(.07f, .025f, .04f), timber);
            return true;
        }

        bool AuthoredDefense(in Ctx original, in BuildingRecord b)
        {
            if (!DefenseKinds.TryGetValue(b.Type, out var kind) || AuthoredMesh(kind.Body, null) == null) return false;
            // fb/turrets: the perimeter turret's base emplacement has its own layout records (plate, mark) and model
            bool turret2 = b.Type == "city_turret" && Turret2;
            Layouts().TryGetValue(turret2 ? "city_turret2" : kind.Layout, out var layout);
            var c = original;
            c.FixedGround = true;
            c.GroundY = DefenseDatum(c.X, c.Z, kind.Ring > 0 ? kind.Ring * .55f : .2f);
            int level = Mathf.Clamp(b.Level, 1, 3);
            // the staged Blender body (intact / damaged / heavily damaged, CityRenderer.StagedModels.cs), else the single model
            // outpost 0.8.1: an outpost draws the model of its tier (level 1-3); its layout records stay the tier-1 ones
            bool outpost = b.Type == "fort" || b.Type == "outpost";
            string staged = turret2 ? "city_turret2" : StagedKey(b.Type, outpost ? level : 1);
            if (staged != null) PutStaged(staged, c.Stage, new float3(c.X, c.GroundY, c.Z), c.Yaw, new float3(1), c.Tint);
            else if (!(kind.StagedOnly && staged != null)) Put(kind.Body, new float3(c.X, c.GroundY, c.Z), c.Yaw, new float3(1), c.Tint);
            math.sincos(c.Yaw, out float sn, out float cs);
            float3 Map(float3 at) => new float3(c.X + at.x * cs + at.z * sn, c.GroundY + at.y, c.Z - at.x * sn + at.z * cs);
            var team = c.Civ * c.Tint;
            if (layout != null)
            {
                // 0.8.1 polish: the marks are painted, weathered recognition squares (a saturated team square glared off the
                // bunker roof): 65 % toward a dirty grey, half as bright in emission
                var markPaint = math.lerp(team, new float3(.40f, .39f, .36f) * c.Tint, .65f);
                for (int i = 0; i < layout.Marks.Count; i++)
                    if (layout.MarkMax[i] >= c.Stage) Put(Part.Box, Map(layout.Marks[i].at) - new float3(0, layout.Marks[i].size.y * .5f, 0), c.Yaw, layout.Marks[i].size, markPaint, .15f);
                foreach (var f in layout.Flags) if (f.w >= c.Stage) Flag(c, f.x, f.y, f.z);
                // rank bars on the front plate: one per upgrade level
                for (int i = 0; i < layout.Plates.Count; i++)
                    for (int k = 0, plateMax = layout.PlateMax[i]; k < level && plateMax >= c.Stage; k++)
                    {
                        var at = layout.Plates[i] + new float3((k - (level - 1) * .5f) * .024f, -.016f, .006f);
                        Put(Part.Box, Map(at), c.Yaw, new float3(.014f, .032f, .006f), team, .12f);
                    }
                if (recording != null) foreach (var w in layout.Walls) if (!recording.Contains(w)) recording.Add(w);
            }
            if (kind.Ring > 0 && level >= 2 && !turret2) BlastRing(c, kind.Ring, level, team);   // fb/turrets: the new heads show the level
            // R23: a level badge beside the emplacement, scaffolding while its next level is being built
            if (!outpost && c.Stage < 2) LevelBadge(c, level, kind.Ring > 0 ? kind.Ring : .2f);
            if (b.Upgrading > 0 && !b.Memory) UpgradeScaffold(new float2(c.X, c.Z), c.Yaw, kind.Ring > 0 ? kind.Ring * .7f : .2f, kind.Ring > 0 ? .2f : .14f, b.Upgrading, team, 1f);
            if (b.Type == "bunker" && b.Id >= 0) embrasures[b.Id] = new float3(c.X, c.GroundY + EmbrasureHeight, c.Z);
            // per-type silhouette features and team rim (CityRenderer.Facilities.cs, workstream B); a wrecked emplacement keeps only its rim
            if (staged != null && c.Stage >= 2) DefenseRim(c, b, level); else DefenseSignature(c, b, level);
            DefenceDress(c, b, level);   // fb/buildfeel: crates, nets, crew and the damage debris (CityRenderer.DefenceDress.cs)
            // the tracking head (drawn per frame by AnimateTurrets)
            if (kind.Head != null && b.Id >= 0)
            {
                float3 pivot = new float3(0, .03f, 0);
                if (layout != null && layout.Mounts.Count > 0) pivot = layout.Mounts[0];
                string head = kind.Levelled ? kind.Head + level : kind.Head;
                if (ModelLibrary.Get(head) == null && kind.Levelled) head = kind.Head + 1;
                if (!mounts.TryGetValue(b.Id, out var mount)) mounts[b.Id] = mount = new TurretMount { Aim = c.Yaw };
                mount.Pivot = Map(pivot); mount.Rest = c.Yaw; mount.Head = head; mount.Kind = kind.Kind; mount.Level = level;
                mount.Memory = b.Memory;
                // defences 2026-12-13: heads are painted olive drab in the model (Base atlas); the team colour only tints them
                // faintly (team colour lives in the small plates, marks and flags), it no longer paints the whole gun
                mount.Color = math.lerp(new float3(1f, 1f, .97f), c.Civ, .1f) * c.Tint;
                // fb/defpass3: the team panels on the head (its _team mesh) take the team colour, a little weathered
                mount.Team = math.lerp(c.Civ, new float3(.55f, .55f, .52f), .22f) * c.Tint;
                UpgradeMount(b, mount, level);   // perimeter path heads, outpost radar (CityRenderer.UpgradeKit.cs)
            }
            return true;
        }

        /// <summary>Level 2: a ring of blast blocks with a gap at the back. Level 3: taller blocks with a concrete coping.</summary>
        void BlastRing(in Ctx c, float radius, int level, float3 team)
        {
            const int Count = 14;
            var stone = new float3(.54f, .53f, .49f) * c.Tint;   // defences 2026-12-13: weathered, matches the base yard
            float height = level >= 3 ? .085f : .05f;
            for (int k = 0; k < Count; k++)
            {
                if (k == Count / 2 || k == Count / 2 - 1) continue;   // the rear gap (behind the front at angle 0)
                float a = c.Yaw + (k + .5f) * 2 * math.PI / Count;
                math.sincos(a, out float s, out float co);
                float x = c.X + s * radius, z = c.Z + co * radius;
                float y = Ground(x, z) - .012f;
                float chord = 2 * math.PI * radius / Count * .78f;
                Put(Part.Concrete, new float3(x, y, z), a, new float3(chord, height, .045f), stone);
                // defences 2026-12-13: level 3 caps the blocks with a weathered concrete coping (was a lit team band)
                if (level >= 3) Put(Part.Concrete, new float3(x, y + height, z), a, new float3(chord * .94f, .012f, .052f), stone * .9f);
            }
        }

        /// <summary>The bootstrap reports every building shot so the turret head can slew onto its target.</summary>
        public void NoteShot(int shooter, float3 target, float time)
        {
            if (!mounts.TryGetValue(shooter, out var m)) return;
            m.Target = target.xz; m.ShotAt = time;
        }

        /// <summary>Where a defense's barrel ends when it fires at target (map space, x near the target).</summary>
        public bool TryMuzzle(int shooter, float3 target, out float3 muzzle) => TryMuzzle(shooter, target, out muzzle, out _);

        /// <summary>fb/jank: as above, with the bore's direction for the Artillery Emplacement's howitzer (else zero), so its shell
        /// leaves along the barrel (EffectsRenderer.LayAlongBore).</summary>
        public bool TryMuzzle(int shooter, float3 target, out float3 muzzle, out float3 bore)
        {
            muzzle = default; bore = default;
            if (!mounts.TryGetValue(shooter, out var m))
            {
                // a bunker: the slit on the side facing the target (a demolished bunker's entry is dropped here)
                if (!embrasures.TryGetValue(shooter, out var slit)) return false;
                if (!structures.Buildings.ContainsKey(shooter)) { embrasures.Remove(shooter); return false; }
                float ex = world.Grid.DxWrap(slit.x, target.x), ez = target.z - slit.z, el = math.sqrt(ex * ex + ez * ez);
                if (el < 1e-4f) return false;
                muzzle = slit + new float3(ex / el * EmbrasureReach, 0, ez / el * EmbrasureReach);
                muzzle.x = world.Grid.NearX(muzzle.x, target.x);
                return true;
            }
            // an AA mount (a battery, or the city AA on an HQ that also fires its own ground weapon) only takes air targets
            if (m.Kind == TurretKind.AntiAir && target.y < m.Pivot.y + .2f) return false;
            float dx = world.Grid.DxWrap(m.Pivot.x, target.x), dz = target.z - m.Pivot.z;
            float yaw = dx * dx + dz * dz > 1e-6f ? math.atan2(dx, dz) : m.Aim;
            float forward, up;
            switch (m.Kind)
            {
                case TurretKind.AntiAir: forward = .10f; up = .18f; break;   // fb/defpass3: the SAM launcher's missile tips (tools/blender/se_sam.py)
                case TurretKind.MachineGun: forward = .2f; up = .045f; break;
                case TurretKind.Fortress: forward = .42f; up = .055f; break;
                case TurretKind.Artillery: forward = .46f; up = .23f; break;
                default: forward = m.Level >= 2 ? .37f : .31f; up = .07f; break;   // fb/defpass3: the remodelled AT tubes
            }
            // fb/defpass3: the head is drawn at its scale (CityRenderer.UpgradeKit HeadScale), so is its muzzle
            forward *= m.Scale; up *= m.Scale;
            math.sincos(yaw, out float s, out float co);
            muzzle = m.Pivot + new float3(s * forward, up, co * forward);
            if (m.Kind == TurretKind.Artillery) bore = math.normalize(new float3(s, .36f, co));   // the head's tube lays at atan .36 (build_defenses.py artillery_head)
            muzzle.x = world.Grid.NearX(muzzle.x, target.x);
            return true;
        }

        static readonly Dictionary<string, string> trimNames = new Dictionary<string, string>();

        /// <summary>fb/defpass3: the name of a head's team-panel mesh (tools/blender build_defenses.py / build_turrets.py
        /// &lt;head&gt;_team), or null when it has none or -perf-off deftrim. Cached per head name.</summary>
        static string TrimOf(string head)
        {
            if (head == null || PerfFlags.OffDefTrim) return null;
            if (trimNames.TryGetValue(head, out var name)) return name;
            name = head + "_team";
            if (ModelLibrary.Get(name) == null) name = null;
            trimNames[head] = name;
            return name;
        }

        InstanceBatch HeadBatch(string name)
        {
            if (headBatches.TryGetValue(name, out var batch)) return batch;
            var mesh = ModelLibrary.Get(name);
            // art round 2: the heads' own _lod1 / _lod2 as GPU LODs (used once a head type has enough instances for the GPU path)
            var lods = AuthoredLods(mesh);
            batch = mesh == null ? null : new InstanceBatch(mesh, RenderResources.Instanced, 32)
            {
                Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f),
                GpuCull = lods != null, Lods = lods, LodDistances = PartLodDistances,
            };
            headBatches[name] = batch;
            return batch;
        }

        /// <summary>
        /// Every turret head, every frame, at every zoom (a head never pops out): idle heads sweep their arc
        /// (AA scans the sky), a head that fired in the last few seconds slews onto its target at its traverse rate.
        /// </summary>
        void AnimateTurrets(float time)
        {
            float dt = float.IsNaN(turretClock) ? 0 : math.clamp(time - turretClock, 0, .25f);
            turretClock = time;
            // scale phase 2: with ~2,000 field defences on a big map every head was built and drawn (1e5 bounds, every
            // shadow cascade, at every wrap image) each frame. Aim still advances for all; only heads in view (last
            // frame's frustum, padded) are built, and the batches take tight bounds. PerfFlags.LegacyTurrets: as before.
            bool cullHeads = !PerfFlags.LegacyTurrets && turretImages != null;
            foreach (var batch in headBatches.Values) if (batch != null) { batch.AutoBounds = cullHeads; batch.Clear(); }
            staleMounts.Clear();
            // fb/farfps (2026-12-29): with a couple of thousand heads on the map this loop cost 1.3 ms a frame at the far zoom
            // (8,000-unit stress scene). A head's building is only looked up again (a large record copied out of the store)
            // when the store's revision moved (a removal, completion or move always bumps it); its batches are looked up by
            // name once per head, not twice a frame; and it is culled with a sphere test in managed code instead of three box
            // tests through the engine. -perf-legacy turretanim: the old loop.
            bool legacy = PerfFlags.LegacyTurretAnim;
            HeadMounts = mounts.Count; HeadsDrawn = 0; KitHeads = 0; KitMs = 0;
            bool recheck = legacy || structures.Revision != turretRevision;
            turretRevision = structures.Revision;
            foreach (var pair in mounts)
            {
                if (recheck && (!structures.Buildings.TryGetValue(pair.Key, out var b) || !b.Done || !b.HasPosition)) { staleMounts.Add(pair.Key); continue; }
                var m = pair.Value;
                InstanceBatch batch;
                if (legacy) batch = HeadBatch(m.Head);
                else
                {
                    if (!ReferenceEquals(m.BatchFor, m.Head)) { m.BatchFor = m.Head; m.Batch = HeadBatch(m.Head); m.TrimFor = null; }
                    batch = m.Batch;
                }
                if (batch == null) continue;
                float want, slew;
                switch (m.Kind)
                {
                    case TurretKind.AntiAir: slew = 2.6f; break;
                    case TurretKind.MachineGun: slew = 3.2f; break;
                    case TurretKind.Artillery: slew = .7f; break;
                    default: slew = 1.3f; break;
                }
                // fb/buildfeel: a turret just finished comes alive: a beat, then a fast sweep out to each side and back to its rest
                if (m.Wake < 0f && !PerfFlags.OffBuildFeel && JustBuilt.Count > 0 && JustBuilt.TryGetValue(pair.Key, out float built)) { JustBuilt.Remove(pair.Key); m.Wake = built + .45f; if (!m.Memory && structures.Buildings.TryGetValue(pair.Key, out var wb) && wb.Owner >= 0) ConstructionFx.Add(new BuildFx { At = m.Pivot, Kind = 6, Owner = wb.Owner, Radius = .2f }); }
                float woke = m.Wake >= 0f ? time - m.Wake : -1f;
                if (woke >= 0f && woke < 2.4f && !m.Memory)
                {
                    want = m.Rest + (woke < .75f ? 1.05f : woke < 1.6f ? -1.05f : 0f);
                    slew = math.max(slew, 4.2f);
                }
                else if (m.Memory) want = m.Rest;
                else if (time - m.ShotAt < 5f)
                    want = math.atan2(world.Grid.DxWrap(m.Pivot.x, m.Target.x), m.Target.y - m.Pivot.z);
                else if (m.Kind == TurretKind.AntiAir) want = m.Rest + math.sin(time * .23f + pair.Key * .71f) * 1.6f;
                else want = m.Rest + math.sin(time * .13f + pair.Key * 1.3f) * .35f;
                float delta = Mathf.DeltaAngle(m.Aim * Mathf.Rad2Deg, want * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                float step = slew * dt;
                m.Aim += math.clamp(delta, -step, step);
                // recoil (effects pass, 2026-11-18): the head runs back along its aim on each shot, then returns
                float back = m.Memory ? 0 : HeadRecoil(m.Kind, time - m.ShotAt);
                var pivot = m.Pivot - new float3(math.sin(m.Aim), 0, math.cos(m.Aim)) * back;
                if (cullHeads)
                {
                    var at = MapSpace.W(pivot);
                    if (!legacy) { if (!turretImages.AnyVisible(at, (m.Scale * 2f + 3f) * .87f)) continue; }   // the old box's half-diagonal
                    else
                    {
                        var hb = new Bounds(new Vector3(at.x, at.y, at.z), Vector3.one * (m.Scale * 2f + 3f));
                        if (turretImages.For(hb, out _, out _, out _) == 0) continue;
                    }
                }
                batch.Add(InstanceData.TRS(MapSpace.W(pivot), MapSpace.Yaw(m.Aim), new float3(m.Scale), new float4(m.Color, 0)));
                HeadsDrawn++;
                // fb/defpass3: the head's team-painted panels in their own batch (looked up once per head; no allocation per frame)
                if (!ReferenceEquals(m.TrimFor, m.Head)) { m.TrimFor = m.Head; m.Trim = TrimOf(m.Head); m.TrimBatch = m.Trim != null ? HeadBatch(m.Trim) : null; }
                if (m.Trim != null)
                {
                    var trim = legacy ? HeadBatch(m.Trim) : m.TrimBatch;
                    var paint = math.any(m.Team != 0f) ? m.Team : m.Color;
                    trim?.Add(InstanceData.TRS(MapSpace.W(pivot), MapSpace.Yaw(m.Aim), new float3(m.Scale), new float4(paint, 0)));
                }
                if (m.Kit != 0)
                {
                    long tk = System.Diagnostics.Stopwatch.GetTimestamp();
                    MountKit(m, pivot, time, pair.Key);   // CityRenderer.UpgradeKit.cs
                    KitMs += (System.Diagnostics.Stopwatch.GetTimestamp() - tk) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; KitHeads++;
                }
            }
            foreach (int id in staleMounts) mounts.Remove(id);
            // memory pass 8: smoke/fire emitters and embrasures of buildings that are gone (only recomposed buildings
            // replaced theirs), every two seconds
            if (time >= gonePruneAt || time < gonePruneAt - 10f)
            {
                gonePruneAt = time + 2f;
                staleMounts.Clear();
                foreach (int id in DamageEmitters.Keys) if (!structures.Buildings.ContainsKey(id)) staleMounts.Add(id);
                foreach (int id in staleMounts) DamageEmitters.Remove(id);
                staleMounts.Clear();
                foreach (int id in embrasures.Keys) if (!structures.Buildings.ContainsKey(id)) staleMounts.Add(id);
                foreach (int id in staleMounts) embrasures.Remove(id);
                // fb/buildfeel: completions no turret head took up (every other structure) after ten seconds
                staleMounts.Clear();
                foreach (var kv in JustBuilt) if (time - kv.Value > 10f || kv.Value > time + 1f) staleMounts.Add(kv.Key);
                foreach (int id in staleMounts) JustBuilt.Remove(id);
            }
        }
        float gonePruneAt;

        /// <summary>Turret-head run-back (world units) at `age` seconds after a shot: sharp kick, slower return; guns more than MGs.</summary>
        static float HeadRecoil(TurretKind kind, float age)
        {
            float amount, settle;
            switch (kind)
            {
                case TurretKind.Artillery: amount = .055f; settle = 4f; break;
                case TurretKind.Fortress: amount = .04f; settle = 5.5f; break;
                case TurretKind.AntiTank: amount = .03f; settle = 6.5f; break;
                case TurretKind.AntiAir: amount = .004f; settle = 12f; break;   // aircombat: a missile launch jolts the tubes (no gun recoil)
                default: amount = .006f; settle = 18f; break;   // machine gun: a shudder
            }
            if (age < 0f || age > 6f / settle) return 0f;
            return amount * math.exp(-age * settle) * (1f - math.exp(-age * 120f));
        }

        // the wrap images (frustum) of the last draw, for culling turret heads while animating them (scale phase 2)
        WrapImages turretImages;

        void DrawTurrets(WrapImages images)
        {
            turretImages = images;
            foreach (var batch in headBatches.Values) if (batch != null && batch.Count > 0) batch.DrawImages(images);
        }

        void DisposeTurrets()
        {
            foreach (var batch in headBatches.Values) batch?.Dispose();
            headBatches.Clear();
        }
    }
}
