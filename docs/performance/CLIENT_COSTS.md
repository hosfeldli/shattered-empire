# Client costs at scale, backlog and progress (client-perf)

Scenario: 8-player free-for-all, 8,000 units, ~4,000 buildings, i5-8600K (6 cores, Mono JIT) + RX 7600 XT at 1080p.
Target: >= 30 FPS, then headroom for higher detail tiers. Three zooms: strategic (camera distance ~80, badges),
operational / middle (~20), close (~2.5). **Every number below is an estimate from reading the code; nothing is
measured** (user rule: development first, one benchmark pass at the end; procedure in section 5).

This file is the client-perf progress document. A successor should read sections 3 and 4 first.

## 1. Cost catalog (per frame, 8k units / 4k buildings)

| # | Where | What | Scales with | Main ms (far / mid / close) | GPU | State |
|---|---|---|---|---|---|---|
| 1 | `UnitRenderer.Update` pass 1 | interpolation (`UnitStore.Position`), speed / phase updates, squad springs, aircraft | every unit on the map | 2-4 / 2-4 / 2-4 | - | **Burst job** (CP3-JOBS) |
| 2 | `UnitRenderer` pass 2 (`PassTwo`) | frustum test, ground height, roads, facing, target lookup, team ring, glyph, models / rigged figures / vehicle parts, kit | units in view; figures per squad | 1 / 2-3 / 2-4 | VAT figures at mid | **Burst ground + emission** (CP3-B1); rigged close figures managed |
| 3 | Unit batch upload | `InstanceBatch.Upload` of every rebuilt batch (SetData) | instances in view | 0.3 / 0.6 / 0.3 | - | ok |
| 4 | City draw submission | one draw per non-empty part batch per cell x wrap image x (camera + 2 cascades) | cells in view x parts | 2-3 / 1 / 0.3 | many small draws | **merged regions** (CP3-CITY); staged models GPU-culled with per-instance hi / lo (CP3-B3) |
| 5 | Warzone / trench / trees | map-wide 1e5-bound batches drawn at every wrap image and every cascade | wrecks, craters, trench props, trees | 0.2 | thousands of off-screen instances x 3 passes | **GPU cull** (CP3-GPU) |
| 6 | Shadows | 2 cascades; near cascade wasted behind the telephoto offset at far zoom | casters in cascade | - | 1-3 ms | **split remap** (CP3-SHADOW); unit shadow cut (Phase 2) |
| 7 | Turret heads | aim for every mount; build only in view | defences | 0.3 | - | Phase 2 |
| 8 | Snapshot decode | JSON tree per snapshot on the pool; main-thread apply | units changed | 0.5-1 (apply) | - | **binary frames** (CP3-NET); decode off-thread already |
| 9 | `UnitStore.Apply` frame record | copies every slot into the history frame per snapshot (5 Hz) | all units | 0.1 avg | - | ok |
| 10 | Health bars, hover, cursor picks | per unit in view | units in view | 0.5-1.5 | UI | Phase 2 culled-skip |
| 11 | Minimap | gathers units at 8 Hz | all units | 0.3 | - | ok (unmeasured) |
| 12 | Effects | managed particle sim (16k cap), tracers, impacts | shots per second | 1-3 in a big battle | overdraw | world agent budgets; see 4 |
| 13 | Shroud | full-screen ray march | pixels | - | 0.5-1 | world agent |
| 14 | Post / AA | MSAA + SMAA options, AO, bloom | pixels | - | 1-3 by tier | tiers |
| 15 | GC | per-frame allocations in UI and effects (closures, LINQ, strings in readouts) | - | spikes | - | client-perf code done (CP3-B5); HUD items filed to ui |

Frame budget estimate (before Phase 3, 8k / 4k, High): strategic ~22-28 ms main, middle ~25-35 ms main (pass 2 +
figures), close ~15 ms. After Phase 3 items 1, 4, 5, 6: strategic ~16-20 ms, middle ~20-28 ms. Pass 2 at middle
zoom is now the largest single cost, hence B1. After B1 (estimate): middle ~16-23 ms main, strategic ~15-18 ms.

## 2. Done in Client Phase 3 (details in IMPLEMENTATION_LOG.md, "Client Phase 3")

| id | change | legacy switch |
|---|---|---|
| CP3-NET | snap-bin-v1 binary snapshots (decoder, pooled receive, resync) | `snapbin` |
| CP3-GPU | compute-culled indirect draws (`InstanceBatch.GpuCull`, SECull.compute, InstancedLit indirection); on for warzone, trenches, trees, merged city regions | `gpucull` |
| CP3-SHADOW | cascade splits remapped past the telephoto offset; 4 cascades on Ultra | `cascades` |
| CP3-CITY | merged region batches for city cells (4x4 chunks) | `cityregions` |
| CP3-JOBS | unit pass 1 as a Burst job | `unitjobs` |
| CP3-B9 | art soldier LOD 1 / 2 meshes chosen per figure on the GPU (body and team overlay), distances per battle-detail tier | `gpucull` |
| CP3-B2 | merged regions re-hash only when a city batch changed (shared change sink) | `cityregions` |
| CP3-B1 | unit pass 2: ground / ring heights in a Burst job; simple squads (AddSquad level 1), hull + turret bodies and rings emitted by Burst jobs, bulk `InstanceBatch.AppendRange` | `unitemit` |
| CP3-B3 | staged building models merged under their hi mesh with GPU per-instance hi / lo; authored base / defence part LODs picked up automatically when art ships `_lod1/_lod2` | `gpucull` (per-instance LOD), `cityregions` |
| CP3-B5 | per-frame allocations: SetPickups, compose-order lambdas, footprint lists, stress harness snapshots (pooled binary section) | `snapbin` (stress harness JSON shape) |

## 3. Backlog (priority order)

- **B1 (done, CP3-B1) Burst instance emission for simple units (pass 2).** Follow-ups, in order of value: (a) done
  (strategic badges' `BadgeGround` runs in `GroundJob`); (b) role glyphs (hostiles: up to 6 plates each) through `PutQ`-style records; (c) operational
  vehicle kit (`OperationalKit` / `VehicleKit`) through records; (d) the managed loop's own per-unit cost (dictionary
  lookups for shots / incoming, `civColor` delegate, `Paint`) is now the largest part of pass 2: cache the paint per
  slot (owner, kind, hp) and the team colour per owner per frame.
- **B3 (done for staged models, CP3-B3).** Authored base / defence parts wait for art's `Base_*_lod1/_lod2`,
  `Def_*_lod1/_lod2` (REQUESTS.md); the code picks them up by name, no further client work.
- **B4 Impostors** for buildings at strategic zoom (octahedral atlas baked at load from the authored meshes, drawn
  through Billboard / a new impostor shader). Shader belongs to the world agent; only worth it if B3's LOD 2 is not
  cheap enough. Units at strategic zoom are already badges. After the benchmark.
- **B5 (client-perf part done, CP3-B5) Zero-GC frame.** Next: a Development-build GC.Alloc capture in the stress scene to
  find what reading missed; the HUD selection card (ui) is filed. The F3 readout itself allocates (IMGUI + a 1 KB
  string 4x a second; GameBootstrap.Scale.cs, shared): subtract it or switch it off for the GC measurement.
- **B6 Frame pacing.** Today: VSync or `targetFrameRate` cap; FrameTimingManager readout exists. Add a pacing check in
  the benchmark (1 % low, frame-time variance) and, if needed, `QualitySettings.maxQueuedFrames = 1` with
  `-frame-latency` to compare. After the benchmark.
- **B7 Unlock detail** once the benchmark shows headroom: raise `BattleDetail` distances (UnitRenderer tier table),
  figures per squad on High / Ultra, building `ModelLoDistance`, shadow distance per tier, and a 5th "Epic" tier.
  Effects budgets for the world agent come from the measured headroom. After the benchmark.
- **B8 Posture / suppression decode** (combat request): helpers done (`UnitFlags`); the art agent reads the bits in
  AddSquad / AddRigged directly. Nothing left for client-perf unless the clips need per-slot state.
- **B10 Remaining receive-path allocations (judged negligible: ~5-10 small objects a second).** `WebSocketLink` still
  allocates a `Slot` per message and `BinarySnapshotDecoder.Emit` a `WorldPoint[]` per changed route. Pool if the GC
  capture shows them.
- **B11 Pass 1 / pass 2 fusion.** Pass 1 (Burst) and the ground pre-pass both walk every slot; the cull test and ground
  query could run inside the pass 1 job for ground slots (one walk, no managed cull loop). Small (~0.3 ms at 8k).
- **Hi-Z occlusion: rejected** for now (telephoto top-down view hides little; see CP3-GPU).

## 4. Requests and coordination

- world: 4 cascades on Ultra (done), `Atmosphere.FollowCascadeSplits` (small edit in their file, done).
  GpuCull switched on in `WarzoneRenderer`, `TrenchRenderer`, `TerrainRenderer` trees (one property each).
- art: building LOD meshes for `Base_*` / `Def_*` (B3; the code is ready and picks them up by name), new infantry
  clips (B8). Any edit to AddSquad's simple-figure path, FollowFigure, SteerFigure, AddSimpleFigure or SimpleKit must be
  mirrored in `UnitRenderer.Emit.cs SquadJob` (or ask client-perf).
- ui: `GroundRing` (UnitRenderer.Readability.cs) now adds its rings through `PutRing`: new ring instances there must use
  `PutRing` / `Put` (a direct `batch.Add` still works but bypasses the Burst emitter and lands before the emitted ones).
  HUD selection-card allocations filed in REQUESTS.md.
- server: snap-bin-v1 client done; the server agent's scale-bench measures bytes.

## 5. Benchmark procedure (for the lead's final pass)

1. Server tests and the Unity compile, then EditMode tests (new: `BinarySnapshotTests`). Burst compiles the three new
   jobs of `UnitRenderer.Emit.cs` at first use in the editor (watch the console for Burst errors; with Burst off they run
   as managed code and are slow but correct).
2. Standalone Development player, 1080p, then:
   `ShatteredEmpires.exe -mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -shots D:/Projects/se_scratch/scale -stress-quit -perf-out D:/Projects/se_scratch/scale/phase3.json`
   Read the three "SCALE segment" lines (far 80, middle 20, close 2.5): average and 1 % low FPS, main / render / GPU
   ms, draw calls, SetPass calls, units drawn / culled, instances. F3 readout: `GpuCulling.LastFrameBatches`,
   `CityRenderer.RegionsDrawn`. `UnitRenderer.BuildMs` (pass 2) is the number B1 should move most at middle zoom.
3. Before / after in the same build: repeat with
   `-perf-legacy unitjobs,unitemit,cityregions,gpucull,cascades` (Phase 3 off) and with
   `-perf-legacy unitjobs,unitemit,cityregions,gpucull,cascades,unitbounds,unitlod,turrets,unitui` (Phase 2 and 3 off).
   One switch at a time for attribution; `unitemit` alone isolates B1. Note: `snapbin` now also switches the stress
   harness back to JSON-shaped unit arrays (more GC), so compare GC with and without it separately.
4. Ultra: add `-battle-detail 3` and set the graphics preset to Ultra (4 cascades).
5. Network: `node tools/scale-bench.mjs --per=1000 --buildings=4000 --wire=bin` vs `--wire=compact` (server agent's
   harness) for bytes per viewer; then a live 2-client local match to check binary frames end to end (F3 shows
   binary frames and errors; `-perf-legacy snapbin` for the JSON path).
6. Visual checks: city regions (no missing or doubled buildings, damage stages update, staged models swap hi / lo per
   building at ~24 units from the eye, not per region), GPU-culled trees / craters (no popping at screen edges, shadows
   of off-screen trees present), cascades at far zoom.
7. B1 visual checks (zoom slowly from close to middle over a battle, then compare with `-perf-legacy unitemit`): simple
   figures at the same places, walking / kneeling / taking cover / dropping into trenches; no jump when a squad crosses
   the full-detail distance (a small step in per-man spacing is expected, see risk 2 of CP3-B1); team, stance,
   suppressed / pinned halo and selection rings at the same heights on slopes, bridges and water; tank / IFV / gun truck
   bodies and turrets at mid zoom; far units without shadows past the shadow LOD distance (shadow cut still applied).

## 6. Handoff state (end of the third inline batch, 2026-12-12)
- Done this batch (all untested, nothing compiled): **B1** (CP3-B1, `UnitRenderer.Emit.cs`), **B3** for staged models
  (CP3-B3; authored parts wait for art's meshes, code ready), **B5** in client-perf code (CP3-B5; HUD items filed to ui),
  protocol check (CP3-PROTO: nothing undecoded). Details and risks: IMPLEMENTATION_LOG.md, Client Phase 3.
- Compile risks to check first: `UnitRenderer.Emit.cs` (generic `T*` pin helper with `unmanaged` constraint; nested
  private enums `Model` / `Kind` / `Detail` used inside Burst job structs; `CrewSpot` (outer static) called from a job;
  `TerrainView*` field; `NativeArray.GetUnsafePtr` from Unity.Collections.LowLevel.Unsafe); `CityRenderer.Regions.cs`
  (`ConfigureLods`, `AuthoredLods`, `InstanceBatch.GpuPath`); `StressScale` (`BinaryMove` / `BinaryUnitSection` from
  SE.Core.Protocol); `CityRenderer.Rings.SetPickups` overload (call in GameBootstrap binds to the ValueCollection one).
- Runtime risks: SquadJob duplicates AddSquad level 1 (edits must be mirrored); per-man traits differ slightly between the
  Burst and Mono paths (sin precision); mortar crates read deployState a frame late; staged-model regions now take the
  GPU path (first time those batches use it: check hi / lo meshes share the instance layout and material).
- Next, in order: B1 follow-ups (b)-(d) in section 3 (glyphs, operational kit, per-slot paint cache), B11 (fold the cull / ground pre-pass into the pass 1 job), then the benchmark. After the benchmark: B4, B6, B7.
