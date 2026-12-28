# Lane infra — progress (2026-12-28b)

Branch `fb/infra` (from bf62702a). User: "Make the default map generator have more interesting ground level height
changes. Also improve road and bridge placement. Move those out of the defenses UI and remove the terrain modifier button
and change that to infrastructure to allow to build bridges and roads with a better effect where you can see what the
road will look like or bridge will look like and allow different quality and bridge types. Also make it more clear what
rivers are and aren't crossable with larger differences between the infantry rivers and the vehicle rivers."

## I1 — Readable ground relief on the default generator — DONE (server)

`server/sim/procMaps.js` (generateProcedural, every layout but islands), after hydrology and before the base aprons:
- **Rolling hills** (low-frequency fbm), **ridgelines** (a thin band along an fbm contour, masked so they come and go),
  **terraces / escarpments** (a stepped fbm field: flats with a short steep step), **dales** (shallow depressions).
- Only lowland gets it (elevation .02–.34): mountains, coasts (fades out within .08 of the sea level) and base aprons
  (levelled after) keep their shape; islands are untouched.
- **Drivable:** `limitLowlandGrade` caps every lowland neighbour step at `RELIEF_GRADE` (.135 elevation, below the wheeled
  climb limit of about .168), so no new cliff or impassable choke.
- **No new lakes:** `guardReliefPits` (priority flood) lifts any cell whose enclosed pit depth exceeds the larger of the
  lake threshold's .6 and what the map had before the relief; runs after the erosion and again after the flow carve.
- `SE_RELIEF` (env or globalThis) scales it: 0 = the old ground, 1 = default.
- `tools/infra-terrain-metrics.mjs`: relief numbers and random-pair routing (infantry / wheeled / tracked) per map with
  SE_RELIEF 0 and the after scale (`--seeds --layouts --size --pairs --json --relief`).
- The relief is bounded by the drivable-grade cap: at SE_RELIEF 1.6 the height spread rises only 6 % more (std .0735 vs
  .0696, readable .525 vs .503), so the default stays 1. Bolder ground needs steeper (non-drivable) slopes: a user call.
- Base aprons (your start, its expansion, the centre) stay level as before, so the relief shows from about 15 hexes out.

## I2 — River crossability: deep rivers and fords — DONE (server + client)

One rule everywhere (`RIVER_CLASS` in `server/sim/infrastructure.js`): flow ≥ 94 is a **deep river**, below that a
**shallow ford**.
- **Navigation** (`actionNavigation.js` costRaw / roadOnly / edgeOk): a ford is crossed by every unit (infantry ×1.12,
  wheeled ×1.6, tracked ×1.5; was ×2.35 for vehicles); a deep river is road-only for vehicles (a bridge that carries their
  class) and swum by infantry at ×1.85 (was ×1.34).
- **Wire:** geo byte 5 bit 3 = deep river (`terrainGeo.js`; `WorldModel.IsDeepRiver`); flow direction stays in bits 0–2.
- **Water** (`ChunkMeshJob.cs` ribbon + `WaterSurface.shader`): fords are wider, pale and green-grey, fast ripples and
  riffle foam over a visible bed, broad pale gravel banks; deep rivers are dark blue-black, opaque, faster, with long
  flow streaks and narrow dark wet-earth banks.
- **Minimap:** deep rivers dark navy, fords pale aqua (bridges stay tan).
- **Alt tile info:** "deep river · Vehicles need a bridge · infantry swim it slowly" / "shallow river (ford) · Every unit
  fords it · vehicles slowly"; a bridge line says what it carries.
- **Infrastructure tool armed:** every unbridged river hex near the view is marked red (deep) or green (ford).

## I3 — The Infrastructure tool — DONE (server + client + AI)

**Server** (`server/sim/infrastructure.js` new; `roads.js`, `actionEconomy.js` roadBuild, `actionGame.js`,
`actionEngineers.js`, `actionNavigation.js`, AI):
- **Road qualities:** dirt track (6 Materials/link, ×.84 cost = ~1.19× speed, quick), gravel road (10, ~1.33×), paved road
  (15, ~1.52×, slowest to build). Edge types 1 / 5 / 2; a damaged road (cond < 50) is dirt speed.
- **Bridge types** (edge field `bridge`, saved, kept by the better-of rule when rebuilt):
  pontoon footbridge (14/span segment, 45 HP, infantry only), timber trestle (26, 70 HP, infantry + wheeled), steel
  girder (40, 160 HP, every unit). Damage to a bridge scales by 160/HP. Automatic roads keep girder bridges (bridge 0).
- **Navigation:** `edgeLevel` gives each move class its speed level on an edge (0 where the bridge does not carry it);
  `roadAt`, `costRaw` and `edgeOk` use it, so routes, regions and coarse components agree. The nav ground print now
  includes the bridge kind (a bridge rebuilt as another kind invalidates the regions; found by the new test).
- **roadBuild:** `quality`, `bridge`, `crossing` (one click on or beside a river: `crossingAt` walks across the flow to the
  nearest dry banks, ≤ 5 river hexes; laid straight bank to bank, never snapped or rerouted) and `snap` (an end within 1.25 of a road hex joins it; never onto a bridge's river hex). Routes on easy grades
  (strategic search weighs a fresh edge by its grade above 10 %). Preview reply adds per-link `bridge`, `quality`,
  `bridgeKind`, `bridges`, `grade`, `ends`; refusal code `crossing` when no river is near the click.
- **Snapshot:** tile record `roadsPacked` bits 24–25 = bridge kind; projects carry `q` and `bk`.
- **AI:** `aiBridgeKind`: a girder bridge when any cut-off unit is tracked, else a timber trestle (infantry swim, so no
  footbridges); roads paved.

**Client:**
- **Dock:** the Terrain button is now **Infrastructure · T** (new icon). The Build wheel no longer has Road.
- **Infrastructure wheel** (Hud.Base): inner ring dirt / gravel / paved and footbridge / trestle / girder (icons, cost,
  speed, HP, who crosses); outer arc keeps the **earthworks brush** (raise, lower, flatten, smooth) — the old Terrain wheel's
  tools are folded in, not dropped.
- **Tool** (`Commander.Infrastructure.cs`): roads by click-click (auto-routed, snapped) or drag; bridges by hovering a river
  (the shortest crossing previewed) and clicking; Enter builds; Shift chains from the end.
- **Live ghost:** the road surface in its quality's width and colour following the ground with green kerbs; bridge spans per
  type (pontoon floats and rope rails / timber deck with trestle legs / steel deck with girders and concrete piers) and the
  abutment; red bands where a link is skipped; snapped ends ringed; tool chip shows cost, links, spans (type), steepest
  grade, seconds and the refusal reason.
- **Built look:** gravel roads have their own colour and width (rural, no ruts); the pontoon footbridge has its own model
  (dark floats, plank walk, rope rails); trestle = the timber kit, girder = the steel kit.

## Verification

- **Tests:** `test/infra-2026-12-28.test.js` 8/8 (qualities and bridges, deep river components per class, ford costs,
  road speed, crossingAt, roadBuild preview / build / packTile / save, straight crossings, geo bit, aiBridgeKind).
  Full run: 1029 tests, 1028 pass, 0 fail, 1 skipped (`--test-concurrency=2`).
- **Mire tests:** `horde-mode` "the wave closes in" and `horde-packs` "tank crushed bodies" are seed-tuned scenarios whose
  hive / trample spots moved with the relief; both pinned to `SE_RELIEF = 0` (they pass on it and on bf62702a). A probe
  showed the Mire reaches the HQ equally with the relief (seeds 7 and 11).
- **Terrain metrics** (15 maps: auto / open / rivers / lanes / highlands × 3 seeds, 152 hexes, 60 random pairs per class;
  both runs with the new river classes, only the relief toggled):

  | | std | p10–p90 | mean step | readable slopes | steepest | wheeled-blocked hexes | route failures | cut pairs | path / straight |
  |---|---|---|---|---|---|---|---|---|---|
  | before | .0602 | .1434 | .0223 | 37.0 % | .2927 | 146.5 | 0 | 4.12 % | 1.338 |
  | after | .0696 | .1719 | .0269 | 50.3 % | .2977 | 132.9 | 0 | 1.51 % | 1.239 |
- **Load:** `npm run test:load` passes: four 12-empire 256 matches, tick p95 26.2–27.2 ms (p99 ≤ 42.6).
- **Unity build:** player_infra, 0 errors (builds 1–5).
- **Captures** (1920×1080, vertical monitor, procedural 152-hex sandbox `--map=medium`; the default 64-hex sandbox uses the
  legacy generator): `D:/Projects/se_scratch/fb/infra_runs/shots4/{after,relief0}_infra_s{3,777,12019}/` (relief on / off,
  the same build), `shots2/{after,before}_map_s*/` (rivers and strategic groups; before = player_unitexit on bf62702a),
  `shots2/before_bridges_s3/`.
- **Iterations from the captures:** river markers became rings (discs hid the water); the bridge ghost spans only the
  water; gravel got its own crushed-stone surface (it looked like a dirt two-track); deep banks darker and wider; a
  one-click crossing next to an existing bridge snapped onto it and ran along the river (now straight bank to bank); the
  wheel's road / bridge notes no longer show in red like a refusal; relief frames moved off the levelled base aprons.

## Play Mode checks

Checked in the built player (fb-shots 'infra' group, seeds 3 / 777 / 12019): the Infrastructure dock button and wheel
(3 qualities, 3 bridges, earthworks arc), each road quality's live ghost from a click start to the hovered end, each bridge
type's one-click crossing ghost on a deep river (straight bank to bank, red / green river rings, tool chip with cost,
links, spans, grade and seconds), each built road quality and bridge type close / low / tactical, deep and ford rivers
close and tactical. Not checked by hand: committing a build with the mouse, Shift chaining, Enter, right-click drop.

## Merge notes

- Shared files touched with small local edits: `actionNavigation.js` (costRaw, roadAt, edgeOk, roadOnly, strategic grade
  weight, ground print), `actionGame.js` (roadBuild case, projects snapshot, `fbinfra` staging hook), `actionDefinitions.js`
  (RULESET.infrastructure), `actionEconomy.js` (roadBuild, fieldEconomyStep), `roads.js`, `terrainGeo.js`, `procMaps.js`,
  `actionAIOps.js` / `actionAI.js` (bridge type), `Hud.Base.cs` (build + terrain wheels), `Hud.Console.cs` (dock),
  `Hud.DefenseBar.cs` (tool chip), `Hud.cs` (Alt tile info), `Commander.cs` / `Commander.Action.cs` (Mode.Road dispatch),
  `CityRenderer*.cs` (gravel, pontoon), `ChunkMeshJob.cs`, `WaterSurface.shader`, `Minimap.cs`, `Icons.cs`,
  `GameBootstrap.FeedbackShots.cs` ('infra' group), `tools/fb-shots.mjs`.
- unitexit edits CityRenderer (city dressing, gates): expect small conflicts in `CityRenderer.cs` / `CityRenderer.Bridges.cs`.
- No PROTOCOL_VERSION bump: every wire change is an extra optional JSON field or unused bits (geo byte 5 bit 3, roadsPacked
  bits 24–25); an old client reading byte 5 whole would misread a deep river's flow direction, so ship client and server
  together.

## Release notes (draft)

**Gameplay**
- The default map generator now shapes rolling hills, ridgelines, terraces and dales across open ground; slopes stay drivable and bases keep their flat pads.
- Rivers come in two kinds: shallow fords every unit wades (vehicles slowly), and deep rivers only infantry can swim; vehicles need a bridge that carries them.
- Roads in three qualities: dirt tracks (cheap, quick to lay), gravel roads and paved roads (fastest, dearest).
- Bridges in three types: pontoon footbridges (infantry only, cheap, fragile), timber trestles (infantry and wheeled vehicles) and steel girder bridges (every unit, tough).

**AI**
- AI engineers bridge rivers with the type their cut-off army needs: timber trestles for wheeled columns, steel girder bridges when tanks must cross.

**Visuals**
- Fords are wide, pale and rippled over gravel banks; deep rivers are dark, fast and opaque between steep wet banks.
- Gravel roads and pontoon footbridges have their own look; the minimap shows deep rivers dark and fords pale.

**Interface**
- The Terrain button is now Infrastructure (T): roads and bridges moved there from the Build wheel, with the earthworks brush on its outer ring.
- Infrastructure shows a live ghost of the road or bridge you are planning: its surface, spans, piers or floats, skipped links, cost, grade and build time.
- Roads: click a start and an end and the route is planned on easy grades, snapping to roads nearby; or drag a route. Bridges: hover a river and click.
- While Infrastructure is armed, nearby rivers are marked red (deep: vehicles need a bridge) or green (a ford anyone can cross); Alt shows the same.
