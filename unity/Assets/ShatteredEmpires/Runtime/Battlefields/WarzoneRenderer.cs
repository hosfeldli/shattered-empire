using System;
using System.Collections.Generic;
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
    /// The built battlefield, from the server's records: WW1-style trench networks (drawn by
    /// <see cref="TrenchRenderer"/>: continuous revetted works with duckboard floors, sandbagged parapets
    /// on the enemy side and a lower parados behind, following the terrain; construction shown as it
    /// progresses). No-man's land gets
    /// barbed-wire belts, shattered stumps and debris; destroyed vehicles stay where they fell.
    /// Cached per tile and rebuilt incrementally, a few tiles per frame, when trenches, battlefield or terrain change.
    /// </summary>
    public sealed unsafe partial class WarzoneRenderer : IDisposable
    {
        enum Part
        {
            Floor, Bag, Plank, Coil, Post, Stump, Debris, Wreck, LightWreck, GunWreck, AirWreck, Branch, TankObstacle, Scorch,
            // typed wrecks (art round 2, tools/blender/build_props.py), each with a _lod1; empty when not authored
            WreckTank, WreckTurret, WreckApc, WreckTruck, WreckLight, WreckGun, WreckHeli, WreckJet,
            WreckTankHull,   // env-art round 2: the hull a turret was blown off (open, burnt-out ring), drawn with WreckTurret beside it
            // fb/rubble (2026-12-25): the server's rubble heaps (tools/blender/build_town.py rubble_field / chunk), each with _lod1/_lod2
            RubbleConcrete, RubbleBrick, RubbleWall, RubbleSteel, ChunkSlab, ChunkSheet, ChunkGirder, ChunkBeam, ChunkBrick,
            // fb/fxweak (2026-12-25): ground marks with their own textures, drawn under units (WarzoneRenderer.GroundMarks.cs)
            CraterDecal, DustDecal,
            // fb/terrainlook (2026-12-28): ground vehicle wrecks from the live vehicle models (WarzoneRenderer.UnitWrecks.cs)
            UnitWreck, UnitWreckLast = UnitWreck + UnitWreckCount - 1,
            Count
        }
        const int FirstTyped = (int)Part.WreckTank, TypedCount = (int)Part.WreckTankHull + 1 - FirstTyped;
        static readonly string[] TypedNames = { "Wreck_Tank", "Wreck_TankTurret", "Wreck_Apc", "Wreck_Truck", "Wreck_Light", "Wreck_Gun", "Wreck_Heli", "Wreck_Jet", "Wreck_TankHull" };
        readonly bool[] typedReady = new bool[TypedCount];
        /// <summary>Eye distance where a typed wreck drops to its _lod1 (GPU path).</summary>
        static readonly float[] WreckLodDistances = { 28f };

        readonly InstanceBatch[] batches = new InstanceBatch[(int)Part.Count];
        readonly WorldModel world;
        readonly HashSet<int> trenchTiles = new HashSet<int>();
        // battlefx (2026-12-25): shelled tiles whose craters get a charred bowl and an ejecta ring as ground decals, so a crater
        // reads on paving and at tactical zoom (they were only terrain relief, flat on a city plaza); -perf-off craterfx drops them
        readonly HashSet<int> craterTiles = new HashSet<int>();
        readonly Dictionary<int, TrenchRecord> byTile = new Dictionary<int, TrenchRecord>();
        public readonly List<float3> BurningWrecks = new List<float3>();
        // fb/buildingfire: each burning wreck's heading (map yaw) and unit type, by BurningWrecks' index, so its fire burns from
        // its own deck and hatches (EffectsRenderer.WreckBurn) instead of round a guessed heading
        public readonly List<float> BurningWreckYaws = new List<float>();
        public readonly List<string> BurningWreckTypes = new List<string>();
        int trenchRev = -1, bfRev = -1, geoRev = -1, structRev = -1, roadRev = int.MinValue;
        readonly List<Mesh> ownedMeshes = new List<Mesh>();
        public Func<int, string> DefenceAt = _ => null;   // building type at a tile (joins trenches to defences)
        public Func<int, int> BuildingOwnerAt = _ => -1;
        /// <summary>The trench works (continuous terrain-following meshes and their details).</summary>
        public readonly TrenchRenderer Works;

        public WarzoneRenderer(WorldModel w)
        {
            world = w;
            Worn = new WornTracks(w);   // fb/forestdrive
            Works = new TrenchRenderer(w, t => DefenceAt(t), t => BuildingOwnerAt(t));
            var meshes = new Mesh[(int)Part.Count];
            Mesh[] generic = { MeshKit.Box, MeshKit.Sandbags, MeshKit.Box, MeshKit.Coil, MeshKit.Cylinder, WorldMeshes.SnappedTree(), MeshKit.Box, MeshKit.Wreck,
                WorldMeshes.LightVehicleWreck(), MeshKit.Wreck, WorldMeshes.AircraftWreck(), WorldMeshes.FallenBranch(), MeshKit.TankObstacle,
                MeshKit.Disc };
            Array.Copy(generic, meshes, generic.Length);
            foreach (int index in new[] { 5, 8, 10, 11 }) ownedMeshes.Add(meshes[index]);
            var typedLod = new Mesh[TypedCount];
            for (int k = 0; k < TypedCount; k++)
            {
                var m = ModelLibrary.Get(TypedNames[k]);
                typedReady[k] = m != null;
                meshes[FirstTyped + k] = m != null ? m : MeshKit.Wreck;   // placeholder: a missing type is never filled (the generic hull draws)
                var lod = m != null ? ModelLibrary.Get(TypedNames[k] + "_lod1") : null;
                typedLod[k] = lod;
            }
            LoadRubble(meshes);
            LoadMarks(meshes);
            LoadUnitWrecks(meshes);
            for (int i = 0; i < batches.Length; i++)
                batches[i] = new InstanceBatch(meshes[i], RenderResources.Instanced, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), GpuCull = true };   // client-perf: compute-culled (map-wide bounds)
            for (int k = 0; k < TypedCount; k++)
                if (typedLod[k] != null) { batches[FirstTyped + k].Lods = new[] { typedLod[k] }; batches[FirstTyped + k].LodDistances = WreckLodDistances; }
            SetupRubble();
            SetupUnitWrecks();
            batches[(int)Part.Floor].Shadows = ShadowCastingMode.Off;
            batches[(int)Part.Plank].Shadows = ShadowCastingMode.Off;
            batches[(int)Part.Scorch].Shadows = ShadowCastingMode.Off;
            // The burnt patch under a wreck is a soft-edged ground decal (SE/GroundDecal), not an opaque disc:
            // a hard dark polygon read as a hole in the map (Rowen: black patches).
            var decal = Resources.Load<Shader>("Shaders/GroundDecal");
            if (decal != null)
            {
                scorchTexture = ScorchTexture();
                scorchMaterial = new Material(decal) { name = "SE Wreck scorch", enableInstancing = true };
                scorchMaterial.SetTexture("_MainTex", scorchTexture);
                var quad = new Mesh { name = "SE scorch quad" };
                quad.SetVertices(new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) });
                quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
                quad.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
                quad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
                ownedMeshes.Add(quad);
                batches[(int)Part.Scorch].Dispose();
                batches[(int)Part.Scorch] = new InstanceBatch(quad, scorchMaterial, 256)
                { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
                SetupMarks(decal, quad);
            }
        }

        Texture2D scorchTexture;
        Material scorchMaterial;

        /// <summary>A charred-earth splash: dark core, ragged soft edge (alpha), white rgb so the instance colour tints it.</summary>
        internal static Texture2D ScorchTexture()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "SE scorch", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1;
                    float r = math.sqrt(u * u + v * v), ang = math.atan2(v, u);
                    float edge = .78f + .12f * math.sin(ang * 5 + 1.3f) + .07f * math.sin(ang * 11 + .4f);
                    float a = math.saturate((edge - r) / (edge * .55f));
                    a = a * a * (3 - 2 * a);
                    float grain = Hash(x, y) * .25f;
                    byte shade = (byte)(255 * (.82f + grain * .7f));
                    px[y * n + x] = new Color32(shade, shade, shade, (byte)(255 * a * (.9f - grain * .4f)));
                }
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        /// <summary>A finished trench at this tile (troops there stand down in it).</summary>
        public bool HasTrench(int tile) => byTile.TryGetValue(tile, out var t) && t.Built;

        static float Hash(int a, int b)
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777216f;
        }

        float Ground(float x, float z) => world.View.GroundHeight(x, z);

        /// <summary>The drawn ground: the shared height plus the terrain mesh's crater relief (lips, clods, pits).</summary>
        float Surface(float x, float z)
        {
            var view = world.View;
            float y = view.GroundHeight(x, z);
            int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
            if (tile >= 0 && tile < world.Grid.N && view.ImpactCounts != null)
                y += SE.Runtime.Landscape.ChunkMeshJob.CraterRelief(view, tile, x, z, out _, out _);
            return y;
        }

        void Put(Part part, float3 mapPos, float mapYaw, float3 size, float3 color)
            => scratch[(int)part].Add(InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), size, new float4(color, 0)));

        /// <summary>The soft scorch decal (rgb tint, a = opacity); the opaque disc fallback takes the tint only.</summary>
        /// <summary>battlefx: each crater of the tile as two ground decals, a pale ejecta ring and the charred bowl inside it.</summary>
        void CraterMarks(int tile)
        {
            if (marksReady) { CraterMarks2(tile); return; }
            int k = math.min(6, (int)world.ImpactCounts[tile]);
            float cx = world.Grid.CenterX(tile), cz = world.Grid.CenterZ(tile);
            bool paved = world.IsUrban(tile);
            for (int i = 0; i < k; i++)
            {
                int at = tile * 24 + i * 4;
                float x = cx + world.Impacts[at], z = cz + world.Impacts[at + 1], r = math.max(.05f, world.Impacts[at + 2]);
                float seed = math.frac(math.sin(tile * 12.9898f + i * 78.233f) * 43758.547f);
                float y = Surface(x, z);
                // the throw: broken earth and dust round the lip, strongest on paving where nothing else marks the hit
                PutScorch(new float3(x, y + .005f, z), seed * 6.283f, new float3(r * 2.7f, 1f, r * 2.35f), new float4(.4f, .36f, .31f, paved ? .5f : .3f));
                // the bowl: blackened and wet-dark
                PutScorch(new float3(x, y + .007f, z), seed * 4.1f + 1f, new float3(r * 1.55f, 1f, r * 1.4f), new float4(.09f, .08f, .07f, paved ? .82f : .58f));
            }
        }

        void PutScorch(float3 mapPos, float mapYaw, float3 size, float4 color)
            => scratch[(int)Part.Scorch].Add(InstanceData.TRS(MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), size,
                scorchMaterial != null ? color : new float4(color.xyz * .8f, 0)));

        void PutQ(Part part, float3 mapPos, quaternion unityRotation, float3 size, float3 color)
            => scratch[(int)part].Add(InstanceData.TRS(MapSpace.W(mapPos), unityRotation, size, new float4(color, 0)));

        /// <summary>Wreck size by vehicle type (the same scale the living vehicle is drawn at, never oversized).</summary>
        static float WreckScale(string type, bool air)
        {
            if (air) return type == "bomber" ? .34f : type == "helicopter" ? .22f : type.EndsWith("drone") ? .1f : type == "jet_fighter" ? .3f : .26f;
            if (type.Contains("tank") || type == "sp_artillery") return .235f;
            if (type == "mech_infantry" || type == "exo_infantry") return .22f;   // exo_infantry: the IFV (2026-11-18)
            if (type == "colonist" || type == "missile_battery" || type == "air_defense") return .2f;
            if (type == "armored_car") return .19f;
            if (type == "field_gun") return .16f;
            if (type == "scout_buggy") return .14f;
            if (type == "technical") return .16f;   // 2026-12-19: the pickup (server wreckHull .16)
            return .17f;
        }

        /// <summary>The typed wreck model for a dead unit's type (art round 2, CATALOG.md), or Part.Count for none.</summary>
        static Part TypedWreck(string type) => type switch
        {
            "tank" or "autonomous_tank" or "sp_artillery" => Part.WreckTank,
            "mech_infantry" or "exo_infantry" or "armored_car" => Part.WreckApc,
            "colonist" or "missile_battery" or "air_defense" => Part.WreckTruck,
            "scout_buggy" or "technical" => Part.WreckLight,
            "field_gun" => Part.WreckGun,
            "helicopter" => Part.WreckHeli,
            "fighter" or "jet_fighter" or "bomber" or "recon_drone" or "oneway_drone" => Part.WreckJet,
            _ => Part.Count,
        };

        /// <summary>
        /// A wreck resting on the ground: its pitch and roll follow the terrain under its hull, and it is bedded in
        /// (the mean ground under its footprint, a little sunk) rather than floating on the centre sample.
        /// </summary>
        void PlaceWreck(Part part, bool air, float x, float z, float yaw, float s, float3 color, out float groundY)
        {
            math.sincos(yaw, out float sn, out float cs);
            float halfLength = s * .45f, halfWidth = s * (air ? .25f : .3f);
            float front = Surface(x + sn * halfLength, z + cs * halfLength), back = Surface(x - sn * halfLength, z - cs * halfLength);
            float right = Surface(x + cs * halfWidth, z - sn * halfWidth), left = Surface(x - cs * halfWidth, z + sn * halfWidth);
            float centre = Surface(x, z);
            float pitch = Mathf.Clamp(-Mathf.Atan2(front - back, halfLength * 2f), -.45f, .45f);
            float roll = Mathf.Clamp(Mathf.Atan2(right - left, halfWidth * 2f), -.45f, .45f);
            // a wreck that came down hard sits a little askew
            pitch += (Hash((int)(x * 97f), (int)(z * 89f)) - .5f) * .06f;
            roll += (Hash((int)(z * 83f), (int)(x * 79f)) - .5f) * .08f;
            groundY = Mathf.Min(centre, (front + back + right + left + centre) * .2f);
            float sink = air ? .002f : s * .03f;
            var rot = quaternion.EulerZXY(pitch, MapSpace.Yaw(yaw), roll);
            PutQ(part, new float3(x, groundY - sink, z), rot, new float3(s, s * .92f, s), color);
        }

        // Crater spoil (destruction pass, 2026-11-18): the thrown earth around each crater is no longer up to 14k
        // instanced clods re-placed on every battlefield change (the per-tile SpoilKey / SpoilEntry cache of perf
        // pass C4 only made the re-placement cheaper). The terrain mesh already paints it: ChunkMeshJob.CraterRelief
        // returns a spoil and scorch weight that tints the vertex colour, and raises the lip and clod bumps in the
        // relief. That costs no draw calls or instances and fades with the server's crater healing (the spoil is
        // gone halfway through the heal, the bowl when the record is removed). Nothing is cached here any more.

        // ------------------------------------------------------------------ incremental battlefield (2026-11-19)
        // The no-man's-land dressing and the wrecks (hull, scorch decal, gun barrel, thrown debris) are cached per tile,
        // keyed by everything they read: the tile's wreck records and shelling stage, whether it is known, trenched or
        // urban, and the ground (heights, water, crater relief) within two hexes, where their samples can reach.
        // A battlefield, terrain or trench change only re-keys the tiles (cheap); the tiles whose key changed are
        // queued and rebuilt a few per frame within BudgetMs, and the instance batches are re-joined from the
        // per-tile arrays (a memcpy per tile and part) once per frame when anything changed. Trench works are re-keyed
        // only when the trenches, roads, defences or terrain change, and their changed nodes are pumped the same way.
        // Before this a battlefield change cleared and re-placed every wreck and patch on the map in one frame
        // (TELEMETRY_ANALYSIS_2026-11-19 B3: 10 ms/frame average, frames up to 5 s late in a 4v4).

        sealed class Cell
        {
            public ulong Key, PendingKey, GroundKey;
            public int GroundRev = int.MinValue, Stamp;
            public bool Pending;
            public InstanceData[] Items = Array.Empty<InstanceData>();
            public readonly int[] Start = new int[(int)Part.Count + 1];   // Items[Start[p]..Start[p+1]) belong to part p
            public float FieldWeight;   // fb/fxweak: what the fighting left here (GatherFields)
            public readonly List<float3> Burning = new List<float3>();
            public readonly List<float> BurningYaw = new List<float>();
            public readonly List<string> BurningType = new List<string>();
            public readonly List<float3> Smoulder = new List<float3>(), Dusting = new List<float3>();
            public readonly List<float4> Smoking = new List<float4>();   // fb/battlefx: fresh ruins (xyz, heap radius)
        }

        /// <summary>Main-thread milliseconds per frame for rebuilding changed trench nodes and battlefield tiles (at least one item each frame).</summary>
        public static double BudgetMs = 1.5;
        /// <summary>R37/R41: the trench works' own share (node rebuilds and group joins), so a line never waits behind the
        /// battlefield tiles; the tiles keep at least half of <see cref="BudgetMs"/> after it.</summary>
        public static double TrenchBudgetMs = 1.0;

        readonly Dictionary<int, Cell> cells = new Dictionary<int, Cell>();
        readonly List<int> pendingCells = new List<int>();
        readonly Dictionary<int, List<int>> wrecksByTile = new Dictionary<int, List<int>>();   // tile -> indices into the current wreck array
        readonly Stack<List<int>> listPool = new Stack<List<int>>();
        readonly Dictionary<int, float> stageByTile = new Dictionary<int, float>();
        readonly List<int> scratchTiles = new List<int>();
        readonly List<InstanceData>[] scratch = new List<InstanceData>[(int)Part.Count];
        ulong[] groundHash = Array.Empty<ulong>();
        int[] groundStamp = Array.Empty<int>();
        WreckRecord[] wrecks = Array.Empty<WreckRecord>();
        int cellStamp, epochSeen = int.MinValue;
        bool assemble, scanCells, keyTrenches;

        /// <summary>
        /// Diagnostics: re-key passes (battlefield or trench input changes), and their cumulative ms split into
        /// trench works (re-key and node rebuilds) / battlefield tiles (re-key and rebuilds) / joining the batches.
        /// </summary>
        public int Rebuilds;
        public readonly double[] PartMs = new double[3];
        /// <summary>Diagnostics: battlefield tiles rebuilt, and tiles waiting.</summary>
        public int CellsBuilt;
        /// <summary>Diagnostics: ms of the last re-key pass over the battlefield tiles.</summary>
        public double LastScanMs;
        public int CellsPending => pendingCells.Count;
        /// <summary>fb/lateperf diagnostics: battlefield cells held, and instances in every part batch.</summary>
        public int CellCount => cells.Count;
        public int InstanceTotal { get { int n = 0; foreach (var b in batches) n += b.Count; return n; } }

        static ulong Mix(ulong h, uint v) { unchecked { h ^= v; h *= 1099511628211UL; return h; } }
        static ulong MixF(ulong h, float v) => Mix(h, (uint)BitConverter.SingleToInt32Bits(v));
        static ulong MixL(ulong h, ulong v) => Mix(Mix(h, (uint)v), (uint)(v >> 32));

        public void Update(TrenchRecord[] trenches, int trenchRevision, BattlefieldState bf, int bfRevision, int structureRevision, Func<int, bool> wasteland)
        {
            if (!world.Ready) return;
            double msPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (epochSeen != world.Epoch)
            {
                // a new world: nothing cached survives
                epochSeen = world.Epoch;
                cells.Clear(); pendingCells.Clear(); BurningWrecks.Clear(); BurningWreckYaws.Clear(); BurningWreckTypes.Clear(); SmoulderingWrecks.Clear(); DustingRubble.Clear(); SmokingRubble.Clear(); SmokeFields.Clear();
                foreach (var b in batches) b.Clear();
                trenchRev = bfRev = geoRev = structRev = -1; roadRev = int.MinValue;
                int n = world.Grid.N;
                if (groundHash.Length != n) { groundHash = new ulong[n]; groundStamp = new int[n]; }
                Array.Clear(groundStamp, 0, groundStamp.Length);
            }
            // trenches stop at the roads drawn across them, so a change of roads re-keys them too
            int roads = world.LayoutRevision * 7919 + RoadCurve.LaneRevision;
            bool geo = geoRev != world.GeometryRevision;
            if (trenchRev != trenchRevision || structRev != structureRevision || geo || (trenches.Length > 0 && roadRev != roads))
            {
                if (trenchRev != trenchRevision)
                {
                    byTile.Clear(); trenchTiles.Clear();
                    foreach (var t in trenches) if (t.Tile >= 0 && t.Tile < world.Grid.N) { byTile[t.Tile] = t; trenchTiles.Add(t.Tile); }
                    scanCells = true;   // no-man's land is not dressed on trenched tiles
                }
                keyTrenches = true;
            }
            if (bfRev != bfRevision || geo || DustDue()) scanCells = true;
            trenchRev = trenchRevision; bfRev = bfRevision; geoRev = world.GeometryRevision; structRev = structureRevision; roadRev = roads;
            if (keyTrenches) { keyTrenches = false; Rebuilds++; Works.Build(trenches); }
            long w1 = System.Diagnostics.Stopwatch.GetTimestamp();
            Works.Pump(TrenchBudgetMs);
            long w2 = System.Diagnostics.Stopwatch.GetTimestamp();
            PartMs[0] += (w2 - w0) * msPerTick;
            if (scanCells) { scanCells = false; Rebuilds++; long s0 = System.Diagnostics.Stopwatch.GetTimestamp(); ScanCells(bf); LastScanMs = (System.Diagnostics.Stopwatch.GetTimestamp() - s0) * msPerTick; }
            double left = math.max(BudgetMs * .5, BudgetMs - (w2 - w1) * msPerTick);
            PumpCells(w2 + (long)(math.max(0, left) / msPerTick));
            long w3 = System.Diagnostics.Stopwatch.GetTimestamp();
            PartMs[1] += (w3 - w2) * msPerTick;
            if (assemble) { assemble = false; Assemble(); }
            Worn.Update(bf);   // fb/forestdrive: worn trails, tracks and dirt roads (rebuilt when the rows change)
            PartMs[2] += (System.Diagnostics.Stopwatch.GetTimestamp() - w3) * msPerTick;
        }

        /// <summary>Re-keys every tile carrying wrecks or shelled ground; queues the changed ones, drops the emptied ones.</summary>
        void ScanCells(BattlefieldState bf)
        {
            foreach (var l in wrecksByTile.Values) { l.Clear(); listPool.Push(l); }
            wrecksByTile.Clear(); stageByTile.Clear(); craterTiles.Clear();
            wrecks = bf?.Wrecks ?? Array.Empty<WreckRecord>();
            int n = world.Grid.N;
            if (bf != null)
            {
                for (int i = 0; i < wrecks.Length; i++)
                {
                    int t = wrecks[i].Tile;
                    if (t < 0 || t >= n || world.Known[t] == 0) continue;
                    if (!wrecksByTile.TryGetValue(t, out var l)) wrecksByTile[t] = l = listPool.Count > 0 ? listPool.Pop() : new List<int>(4);
                    l.Add(i);
                }
                GroupRubble(bf, n);
                foreach (var it in bf.Intensity)
                    if (it.Value >= 2f && it.Tile >= 0 && it.Tile < n && world.Known[it.Tile] != 0 && !trenchTiles.Contains(it.Tile)) stageByTile[it.Tile] = it.Value;
            }
            if (bf != null && !PerfFlags.OffCraterFx && world.ImpactCounts.Length >= n && world.Impacts.Length >= n * 24)
                foreach (var im in bf.Impacts)
                    if (im.Tile >= 0 && im.Tile < n && world.Known[im.Tile] != 0 && world.ImpactCounts[im.Tile] > 0 && !trenchTiles.Contains(im.Tile)) craterTiles.Add(im.Tile);
            cellStamp++;
            int geoRevision = world.GeometryRevision;
            foreach (var kv in wrecksByTile) KeyCell(kv.Key, geoRevision);
            foreach (var kv in stageByTile) if (!wrecksByTile.ContainsKey(kv.Key)) KeyCell(kv.Key, geoRevision);
            foreach (var kv in rubbleByTile) if (!wrecksByTile.ContainsKey(kv.Key) && !stageByTile.ContainsKey(kv.Key)) KeyCell(kv.Key, geoRevision);
            foreach (int t in craterTiles) if (!wrecksByTile.ContainsKey(t) && !stageByTile.ContainsKey(t) && !rubbleByTile.ContainsKey(t)) KeyCell(t, geoRevision);
            scratchTiles.Clear();
            foreach (var kv in cells) if (kv.Value.Stamp != cellStamp) scratchTiles.Add(kv.Key);
            foreach (int t in scratchTiles) { cells.Remove(t); assemble = true; }
            // drop queue entries whose cell went away or caught up again
            for (int i = pendingCells.Count - 1; i >= 0; i--)
                if (!cells.TryGetValue(pendingCells[i], out var c) || !c.Pending) { pendingCells[i] = pendingCells[pendingCells.Count - 1]; pendingCells.RemoveAt(pendingCells.Count - 1); }
        }

        void KeyCell(int tile, int geoRevision)
        {
            if (!cells.TryGetValue(tile, out var c)) cells[tile] = c = new Cell { Key = ulong.MaxValue };
            c.Stamp = cellStamp;
            if (c.GroundRev != geoRevision) { c.GroundRev = geoRevision; c.GroundKey = GroundKey(tile); }
            ulong h = c.GroundKey;
            h = Mix(h, (uint)tile); h = Mix(h, world.Known[tile]);
            h = Mix(h, (uint)((world.ActionLandscape ? 1 : 0) | (world.IsUrban(tile) ? 2 : 0)));
            h = MixF(h, stageByTile.TryGetValue(tile, out float stage) ? stage : 0f);
            h = Mix(h, craterTiles.Contains(tile) ? 1u : 0u);
            if (wrecksByTile.TryGetValue(tile, out var l))
                foreach (int i in l)
                {
                    var w = wrecks[i];
                    h = Mix(h, (uint)(w.Type?.GetHashCode() ?? 0));
                    h = Mix(h, (uint)((w.Burning ? 1 : 0) | (w.HasPosition ? 2 : 0) | (w.Smoulder ? 4 : 0) | (w.Thrown ? 8 : 0) | (w.HasFlags ? 16 : 0)));
                    if (w.HasPosition) { h = MixF(h, w.X); h = MixF(h, w.Z); h = MixF(h, w.Yaw); }
                }
            h = KeyRubble(h, tile);
            if (h == c.Key) { c.Pending = false; return; }
            c.PendingKey = h;
            if (!c.Pending) { c.Pending = true; pendingCells.Add(tile); }
        }

        /// <summary>The ground a tile's dressing samples: its own and every neighbour's heights and craters, two rings out.</summary>
        ulong GroundKey(int tile)
        {
            var nb = world.Grid.Nb;
            ulong h = 1469598103934665603UL;
            h = MixL(h, LocalGround(tile));
            for (int d = 0; d < 6; d++)
            {
                // the 19-hex disk: ring 1 (a), and ring 2 straight on (a's neighbour in direction d) and turning (d + 1)
                int a = nb[tile * 6 + d];
                if (a < 0) { h = Mix(h, 0xffffffffu); continue; }
                h = MixL(h, LocalGround(a));
                int b = nb[a * 6 + d], c = nb[a * 6 + (d + 1) % 6];
                h = b < 0 ? Mix(h, 0xffffffffu) : MixL(h, LocalGround(b));
                h = c < 0 ? Mix(h, 0xffffffffu) : MixL(h, LocalGround(c));
            }
            return h;
        }

        ulong LocalGround(int c)
        {
            int rev = world.GeometryRevision + 1;   // never 0, the cleared stamp
            if (groundStamp[c] == rev) return groundHash[c];
            ulong h = 1469598103934665603UL;
            h = Mix(h, world.Known[c]);
            h = MixF(h, world.Height[c]); h = MixF(h, world.Water[c]);
            h = Mix(h, world.GeoFlags[c]); h = Mix(h, world.Biome[c]);
            int k = world.ImpactCounts[c];
            h = Mix(h, (uint)k);
            for (int i = 0; i < k * 4; i++) h = MixF(h, world.Impacts[c * 24 + i]);
            if (c * 4 + 3 < world.TrenchGeometry.Length) for (int i = 0; i < 4; i++) h = MixF(h, world.TrenchGeometry[c * 4 + i]);
            groundStamp[c] = rev; groundHash[c] = h;
            return h;
        }

        double[] cellRank = new double[0];
        int[] cellRankIds = new int[0];
        int cellsSortedCount = -1, cellsSortedFrame;

        /// <summary>
        /// R37/R41: the queue is taken from its end, so it is kept sorted with the most urgent tile last: inside the view
        /// grown by the prefetch margin, nearest the led focus (Rendering.ViewPriority). Re-sorted when it grew or shrank by
        /// other means than this pump, and every 15 frames while the view moves.
        /// </summary>
        void SortPendingCells()
        {
            int n = pendingCells.Count;
            if (n < 2 || !ViewPriority.Valid) return;
            if (n == cellsSortedCount && Time.frameCount - cellsSortedFrame < 15) return;
            if (cellRank.Length < n) { cellRank = new double[n * 2]; cellRankIds = new int[n * 2]; }
            var g = world.Grid;
            for (int k = 0; k < n; k++)
            {
                int tile = pendingCells[k];
                cellRank[k] = -ViewPriority.Rank(g.CenterX(tile), g.CenterZ(tile), .9f);   // descending: best last
                cellRankIds[k] = tile;
            }
            Array.Sort(cellRank, cellRankIds, 0, n);
            for (int k = 0; k < n; k++) pendingCells[k] = cellRankIds[k];
            cellsSortedFrame = Time.frameCount;
        }

        void PumpCells(long until)
        {
            SortPendingCells();
            int done = 0;
            while (pendingCells.Count > 0 && (done == 0 || System.Diagnostics.Stopwatch.GetTimestamp() < until))
            {
                int last = pendingCells.Count - 1, tile = pendingCells[last];
                pendingCells.RemoveAt(last);
                if (!cells.TryGetValue(tile, out var c) || !c.Pending) continue;
                c.Pending = false;
                c.Key = c.PendingKey;
                BuildCell(tile, c);
                done++; CellsBuilt++;
                assemble = true;
            }
            cellsSortedCount = pendingCells.Count;
        }

        /// <summary>Places one tile's no-man's-land dressing and wrecks into its own arrays.</summary>
        void BuildCell(int tile, Cell c)
        {
            for (int p = 0; p < scratch.Length; p++) { if (scratch[p] == null) scratch[p] = new List<InstanceData>(); scratch[p].Clear(); }
            c.Burning.Clear(); c.BurningYaw.Clear(); c.BurningType.Clear(); c.Smoulder.Clear(); c.Dusting.Clear(); c.Smoking.Clear();
            if (stageByTile.TryGetValue(tile, out float stage)) NoMansLand(tile, stage);
            if (wrecksByTile.TryGetValue(tile, out var list))
                for (int k = 0; k < list.Count; k++) Wreck(wrecks[list[k]], k, c.Burning, c.Smoulder, c.BurningYaw, c.BurningType);
            if (rubbleByTile.TryGetValue(tile, out var heaps))
                for (int k = 0; k < heaps.Count; k++) Heap(rubbleRecs[heaps[k]], k, c.Dusting, c.Smoking);
            if (craterTiles.Contains(tile)) CraterMarks(tile);
            c.FieldWeight = FieldWeight(tile, list, heaps);
            int total = 0;
            for (int p = 0; p < scratch.Length; p++) total += scratch[p].Count;
            if (c.Items.Length != total) c.Items = total == 0 ? Array.Empty<InstanceData>() : new InstanceData[total];
            int at = 0;
            for (int p = 0; p < scratch.Length; p++)
            {
                c.Start[p] = at;
                scratch[p].CopyTo(c.Items, at);
                at += scratch[p].Count;
            }
            c.Start[scratch.Length] = at;
        }

        /// <summary>Joins every tile's arrays into the part batches (one memcpy per tile and part).</summary>
        void Assemble()
        {
            BurningWrecks.Clear(); BurningWreckYaws.Clear(); BurningWreckTypes.Clear(); SmoulderingWrecks.Clear(); DustingRubble.Clear(); SmokingRubble.Clear();
            const int parts = (int)Part.Count;
            int* total = stackalloc int[parts];
            int* at = stackalloc int[parts];
            InstanceData** dst = stackalloc InstanceData*[parts];
            for (int p = 0; p < parts; p++) { total[p] = 0; at[p] = 0; }
            foreach (var c in cells.Values)
            {
                var start = c.Start;
                for (int p = 0; p < parts; p++) total[p] += start[p + 1] - start[p];
                if (c.Burning.Count > 0) { BurningWrecks.AddRange(c.Burning); BurningWreckYaws.AddRange(c.BurningYaw); BurningWreckTypes.AddRange(c.BurningType); }
                if (c.Smoulder.Count > 0) SmoulderingWrecks.AddRange(c.Smoulder);
                if (c.Dusting.Count > 0) DustingRubble.AddRange(c.Dusting);
                if (c.Smoking.Count > 0) SmokingRubble.AddRange(c.Smoking);
            }
            for (int p = 0; p < parts; p++)
            {
                var b = batches[p];
                b.Clear();
                if (total[p] > 0) b.Grow(total[p]);
                dst[p] = (InstanceData*)NativeArrayUnsafeUtility.GetUnsafePtr(b.Data);
            }
            foreach (var c in cells.Values)
            {
                if (c.Items.Length == 0) continue;
                var start = c.Start;
                fixed (InstanceData* src = c.Items)
                    for (int p = 0; p < parts; p++)
                    {
                        int len = start[p + 1] - start[p];
                        if (len == 0) continue;
                        UnsafeUtility.MemCpy(dst[p] + at[p], src + start[p], (long)len * sizeof(InstanceData));
                        at[p] += len;
                    }
            }
            for (int p = 0; p < parts; p++)
            {
                batches[p].Count = total[p];
                batches[p].MarkDirty();
            }
            GatherFields();
        }

        /// <summary>One wreck (n: its index among its tile's wrecks, which seeds its scatter and char).</summary>
        void Wreck(in WreckRecord w, int n, List<float3> burning, List<float3> smoulder, List<float> burningYaw, List<string> burningType)
        {
            var g = world.Grid;
            float x = w.HasPosition ? w.X : g.CenterX(w.Tile) + (Hash(w.Tile, n) - 0.5f) * 0.9f, z = w.HasPosition ? w.Z : g.CenterZ(w.Tile) + (Hash(n, w.Tile) - 0.5f) * 0.9f;
            string wreckType = w.Type ?? "";
            // the dead unit's own wreck model when art has made it (typed), else the generic hulls as before
            var typed = TypedWreck(wreckType);
            bool useTyped = typed != Part.Count && typedReady[(int)typed - FirstTyped];
            var part = useTyped ? typed
                : wreckType == "sp_artillery" ? Part.GunWreck : wreckType == "fighter" || wreckType == "jet_fighter" || wreckType == "bomber" || wreckType == "helicopter" ? Part.AirWreck
                : wreckType.Contains("tank") ? Part.Wreck : Part.LightWreck;
            bool air = part == Part.AirWreck || part == Part.WreckHeli || part == Part.WreckJet;
            float s = WreckScale(wreckType, air);
            float wreckYaw = w.HasPosition ? w.Yaw : Hash(w.Tile, n + 7) * 6.28f;
            // burnt out: blackened, the paint gone to rust-brown; still burning ones darker still
            float char0 = .45f + Hash(w.Tile * 7 + n, 3) * .12f - (w.Burning ? .1f : 0f);
            var burnt = new float3(char0, char0 * .9f, char0 * .82f);
            // typed models carry their burnt palette (rust, soot, ash, surviving paint low down): only a light char tint
            // (env-art round 2: 40 % flattened the baked burn gradients to one brown)
            // fb/battlefx: a burnt hull reads burnt at tactical zoom: soot over the baked rust, darkest while it still burns
            // (the light .22 tint left cold wrecks a clean toy brown); -perf-off wreckfx keeps the old tint
            bool wfx = !PerfFlags.OffWreckFx;
            if (wfx) { float sootK = w.Burning ? .3f : w.Smoulder ? .36f : .42f; burnt = math.lerp(burnt, new float3(sootK, sootK * .9f, sootK * .8f), .55f); }
            if (useTyped) burnt = math.lerp(new float3(1f), burnt, wfx ? (w.Burning ? .68f : w.Smoulder ? .6f : .5f) : .22f);
            // a catastrophic kill threw the turret clear (no kill detail reaches the client: about one tank wreck in four);
            // the hull is then the turretless one with its open, burnt-out ring
            // fb/rubble: newer servers send the kill (flags bit 1), so the thrown turret matches the catastrophic kill seen
            bool thrown = part == Part.WreckTank && typedReady[(int)Part.WreckTurret - FirstTyped] && (wreckType == "tank" || wreckType == "autonomous_tank")
                && (w.HasFlags && !PerfFlags.OffRubble ? w.Thrown : Hash(w.Tile * 5 + n, 21) < .25f);
            var hullPart = thrown && typedReady[(int)Part.WreckTankHull - FirstTyped] ? Part.WreckTankHull : part;
            // fb/terrainlook: a ground vehicle's wreck is its own live model burnt out (WarzoneRenderer.UnitWrecks.cs)
            bool liveModel = UnitModelWreck(w, n, wreckType, x, z, wreckYaw, out float y);
            if (liveModel) useTyped = true;   // (its debris: the few small dark fragments of a typed wreck)
            else PlaceWreck(hullPart, air, x, z, wreckYaw, s, burnt, out y);
            if (thrown && !liveModel)
            {
                float ta = Hash(n, w.Tile + 23) * 6.283f, tr = s * (1f + Hash(w.Tile + 3, n) * 2f);
                float tx = x + Mathf.Sin(ta) * tr, tz = z + Mathf.Cos(ta) * tr;
                PutQ(Part.WreckTurret, new float3(tx, Surface(tx, tz) - s * .01f, tz), quaternion.RotateY(MapSpace.Yaw(Hash(w.Tile, n + 29) * 6.283f)), new float3(s), burnt);
            }
            // the scorched patch it burned out on, and fragments thrown around it
            if (!wfx) PutScorch(new float3(x, y + .004f, z), wreckYaw, new float3(s * 1.9f, 1f, s * 2.3f), new float4(.26f, .22f, .17f, .78f));   // soft burnt earth, not a black blob
            else
            {
                // fb/battlefx: the burnt earth the hull cooked out on, wider and darker, with a faint ash halo blown downwind of it
                bool hot = w.Burning || w.Smoulder;
                PutScorch(new float3(x, y + .004f, z), wreckYaw, new float3(s * 2.6f, 1f, s * 3.1f), hot ? new float4(.15f, .13f, .11f, .86f) : new float4(.2f, .17f, .14f, .8f));
                PutScorch(new float3(x + s * .3f, y + .003f, z + s * .2f), wreckYaw + 1.3f, new float3(s * 4.2f, 1f, s * 3.6f), new float4(.34f, .32f, .29f, .34f));
            }
            if (part == Part.GunWreck)
                Put(Part.Plank, new float3(x + math.sin(wreckYaw) * .055f, y + .05f, z + math.cos(wreckYaw) * .055f), wreckYaw,
                    new float3(.014f, .014f, .26f), new float3(.20f, .20f, .18f));
            // env-art round 2: typed wrecks carry their own debris skirt (torn plates, links, a wheel, cans); the loose
            // box fragments read as flat grey tiles, so only two small, dark ones stay for them
            int fragments = useTyped ? 2 : 5;
            for (int k = 0; k < fragments; k++)
            {
                float fa = Hash(w.Tile + n, k) * 6.283f, fr = s * (.6f + Hash(n + k, w.Tile) * .9f);
                float fx = x + Mathf.Cos(fa) * fr, fz = z + Mathf.Sin(fa) * fr, piece = s * (.05f + Hash(k, n + 5) * .08f) * (useTyped ? .6f : 1f);
                var tumble = quaternion.EulerZXY((Hash(k, n) - .5f) * .8f, fa * 3f, (Hash(n, k + 2) - .5f) * .8f);
                PutQ(Part.Debris, new float3(fx, Surface(fx, fz) + piece * .1f, fz), tumble, new float3(piece * 1.4f, piece * .35f, piece), useTyped ? new float3(.20f, .18f, .16f) : new float3(.30f, .28f, .25f));
            }
            if (w.Burning) { burning.Add(new float3(x, y + 0.05f, z)); burningYaw.Add(wreckYaw); burningType.Add(wreckType); }
            else if (w.Smoulder && !PerfFlags.OffRubble) smoulder.Add(new float3(x, y + 0.06f, z));
        }

        // ------------------------------------------------------------------ trenches
        // Drawn by TrenchRenderer (continuous meshes on the terrain; docs/gameplay-overhaul/TRENCHES.md).

        // ------------------------------------------------------------------ no-man's land
        void NoMansLand(int tile, float stage)
        {
            var g = world.Grid;
            float cx = g.CenterX(tile), cz = g.CenterZ(tile);
            int n = (int)(stage * 3);
            for (int k = 0; k < n; k++)
            {
                float a = Hash(tile, k) * 6.28f, r = 0.15f + Hash(k, tile) * 0.7f;
                float x = cx + Mathf.Cos(a) * r, z = cz + Mathf.Sin(a) * r;
                float y = Ground(x, z);
                float pick = Hash(tile * 3 + k, 11);
                if (world.ActionLandscape)
                {
                    // Damage preserves the landscape's material history. A shell in
                    // grassland does not invent a tree or an unbuilt wire defense.
                    if (world.Biome[tile] == 4 && pick < .35f)
                    {
                        float width = .023f + Hash(tile, k + 14) * .018f;
                        Put(Part.Stump, new float3(x, y - .006f, z), a,
                            new float3(width * 1.8f, .10f + Hash(tile, k + 15) * .15f, width * 1.8f), new float3(.85f, .82f, .74f));
                        if (stage > 2.7f)
                            Put(Part.Branch, new float3(x + math.sin(a) * .08f, y + .002f, z + math.cos(a) * .08f), a + .7f,
                                new float3(.19f + Hash(tile, k) * .15f), new float3(.84f, .81f, .73f));
                    }
                    else if (world.IsUrban(tile) || pick > .72f)
                    {
                        float size = .018f + Hash(tile, k + 16) * .025f;
                        Put(Part.Debris, new float3(x, y + .001f, z), a,
                            new float3(size, size * .28f, size * 1.35f), new float3(.41f, .39f, .34f));
                    }
                    continue;
                }
                if (pick < 0.35f)
                {
                    // shattered tree stumps
                    float s = 0.025f + Hash(k, 5) * 0.02f;
                    Put(Part.Stump, new float3(x, y - 0.005f, z), a, new float3(s, s * (2.5f + Hash(k, 6) * 3f), s), new float3(0.3f, 0.25f, 0.2f));
                }
                else if (pick < 0.7f)
                {
                    // barbed wire belts on pickets
                    float yaw = Hash(tile, 99) * 3.14f + (pick - 0.5f) * 0.6f;
                    Put(Part.Coil, new float3(x, y, z), yaw, new float3(.32f, .15f, .15f), new float3(.78f, .76f, .70f));
                    if (k % 3 == 1) Put(Part.TankObstacle, new float3(x + .13f, y, z + .12f), yaw + .7f,
                        new float3(.19f), new float3(.85f, .82f, .76f));
                }
                else
                {
                    // debris: timber, broken carts, spoil
                    Put(Part.Debris, new float3(x, y - 0.005f, z), a, new float3(0.04f + pick * 0.03f, 0.012f, 0.02f), new float3(0.28f, 0.24f, 0.2f));
                }
            }
        }

        public void Draw(WrapImages images) { RenderCraterField(images); Worn.Draw(images); foreach (var b in batches) b.DrawImages(images); Works.Draw(images); }
        /// <summary>fb/forestdrive: the tracks traffic wore into the ground.</summary>
        public readonly WornTracks Worn;

        public void Dispose() { Worn.Dispose(); Works.Dispose(); foreach (var b in batches) b.Dispose(); foreach (var mesh in ownedMeshes) UnityEngine.Object.Destroy(mesh); if (scorchMaterial != null) UnityEngine.Object.Destroy(scorchMaterial); if (scorchTexture != null) UnityEngine.Object.Destroy(scorchTexture); DisposeMarks(); DisposeUnitWrecks(); }
    }
}
