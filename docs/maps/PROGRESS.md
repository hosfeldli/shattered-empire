# Maps agent: progress, backlog and contracts

Owner: **maps** (map generation and design). Rules: docs/agents/COORDINATION.md. Catalog: CATALOG.md. Principles: DESIGN.md.

## State at the start (2026-12-12)
- Random action maps (bounded, 104/152/208/232) run the old 4X generator (`world.js` plates + rift, `finishTerrain`),
  then `actionMap.buildActionMap` grades city pads, places starts on a ring, expansions, outposts, drowns land outside
  the objective hull (`compactBattlefield`). Fairness is only a separation penalty: no ground-distance check, no
  per-seat resource balance, no report.
- 17 authored maps (`mapCatalog.js`): 1v1 x4, 2v2 x4, 3v3 x3, ffa3 x3, ffa4 x3. None for 5-8 players, none designed
  for Blight (co-op) play. Lobby formats stop at ffa6 / 4v4 (`matches.js`).
- Map builder (`sketchMaps.js` + `MapBuilder.cs`): paint ocean/land/hills/mountain, bases, POIs, 13 gen options.
- Cover on the map: forest, hills, (late) urban districts only. No hedgerows, walls, rocks, rubble.

## Round 1 workstreams (disjoint files)
| Stream | Files | Goal |
|---|---|---|
| A docs | docs/maps/CATALOG.md, DESIGN.md | catalog + design principles |
| B terrain | **new** server/sim/procMaps.js; claim world.js (dispatch), game.js (pass mapGen to World) | RTS procedural generator: layouts, symmetric-feeling sectors, erosion, rivers/lakes, biomes |
| C layout & fairness | actionMap.js | starts honour `w.layout`, ground-distance fairness, per-seat expansions/outposts balance, horde layout, `game.mapReport` |
| D authored | mapCatalog.js, authoredMaps.js, test/action-maps*.test.js | 8-player maps (ffa8, 4v4), ffa6, a Blight map, polish existing |
| E features & cover | **new** server/sim/mapFeatures.js, terrainGeo.js; claim Core/World/WorldModel.cs | hedgerows, walls, rocks, rubble hamlets: cover layer `w.feat`, packed in geo byte 5 |
| F builder | sketchMaps.js; claim Runtime/UI/MapBuilder.cs | biome, rivers/relief/feature amounts, symmetry painting |

## Contracts (all streams must follow)
1. **Feature layer** `world.feat` (Uint8Array N), codes in `mapFeatures.js` `FEAT`:
   0 none, 1 HEDGE (hedgerow / bocage), 2 WALL (dry-stone wall), 3 ROCKS (boulder field / outcrop), 4 RUBBLE (ruined hamlet),
   5 ORCHARD (orchard / tree rows), 6 SCRUB (brush). Only on dry, passable land (never water, river, lake, mountain, peak,
   road, site parcels or within 2 hexes of a start). `placeFeatures(game)` is deterministic per seed, called at the end
   of `buildActionMap` (both procedural and authored paths) and returns nothing. Wire: geo byte 5 = `(flowDir + 1) | feat << 3`
   (GEO_VERSION 2). Clients read flow dir as `b5 & 7`, feature as `b5 >> 3`.
2. **Generation options** (`gen`): the existing SKETCH_GEN keys keep their meaning. New keys (sketchMaps.js owns the
   schema, defaults = today's behaviour):
   - `biome`: 'temperate' | 'arid' | 'boreal' | 'wetland' | 'highland' | 'autumn' (default 'temperate') -- moisture/temperature bias.
   - `water`: 0..2 river and lake amount (1 standard; 0 = dry; the `rivers` / `lakes` booleans still switch them off).
   - `relief`: 0..2 roughness of lowland (knolls, swells) (1 standard).
   - `features`: 0..2 density of cover features (1 standard, 0 none).
   - `layout` (procedural maps only): 'auto' | 'open' | 'lanes' | 'highlands' | 'rivers' | 'lakes' | 'islands' | 'canyons' (default 'auto').
   A random map's options reach the World as `world.opts.mapGen` (validated with `parseGen`). Sketch maps keep
   `sketchGen(sketch)`.
3. **Procedural layout** (`procMaps.js` writes, `actionMap.js` reads): `world.layout = { center: {x, z}, angle, ring,
   symmetry, anchors: [{x, z}] (one planned start per seat, in seat order), expansions: [{x, z, seat}], lanes: [[{x,z}...]] }`.
   Absent on authored and sketch maps. buildActionMap places start i on the buildable candidate nearest anchors[i].
4. **Map report** (`actionMap.js` writes `game.mapReport`, not saved, not sent): per seat `{ seat, tile, rivalSteps[],
   nearestRival, expansions (main sites nearer to it than to any rival), outposts (same), caches, openHexes, forestHexes,
   hillHexes, coverHexes }` plus `{ spread: {...}, ok, warnings: [] }`. Used by tests and tools/map-fairness.mjs.
5. **Horde hints**: `game.mapHints = { hiveZones: [tile...] (far, reachable, open ground), approaches: [tile...] }` for
   horde.js (blight). Lane maps add `lanes: [{ key, name, opens, width, spawn, gate, path: [tile...] }]` (2026-12-13; the
   hive zones are then the lane spawns, the approaches the lane paths). When `game.scenario === 'horde'`, co-op starts are seated close together.
6. Generation stays deterministic per seed (no Math.random, no time), allocation-light, and well under 1.5 s on a 232 map.

## Round 1 status after the usage-limit cut (inline from here on: no subagents, user rule)
Done: mapFeatures.js (feature layer, cover numbers, symmetric on authored maps), terrainGeo.js (byte 5 packing, GEO v2),
WorldModel.cs (FlowDir mask, Feature), sketchMaps.js (biome/water/relief/features/layout schema, parseMapGen, climateOf,
waterOf, reliefOf, mapStyleOf with biome), test expectation for MAP_STYLE, CATALOG.md (first version).
Half-done: MapBuilder.cs (gen standards list + unused symmetry/fairness fields only).
Not started: procMaps.js, actionMap.js changes, authored maps, DESIGN.md, world.js/game.js wiring.

Inline backlog (in order):
1. actionMap.js: call placeFeatures (all three build paths); mapHints; mapReport + fairnessReport; layout anchors; horde seating; balanced expansions.
2. game.js -> World mapGen pass-through; world.js: climate bias + lakeScale + dispatch to procMaps (claims).
3. procMaps.js procedural RTS generator (layouts, sector symmetry, erosion, biomes).
4. MapBuilder.cs: Generation tab controls, symmetry painting, fairness readout.
5. Authored: ffa8, 4v4, ffa6, Blight map; tests.
6. DESIGN.md; CATALOG.md refresh; release notes.
7. Final phase: previews regeneration, tools/map-fairness.mjs sweep, map tests.

All seven backlog items are done (see Log).

## Round 2 (done 2026-12-12): canyon spread, symmetric cover, city cap, authored valleys
All four lead items are done; validation below in the Log. Round-1 open items are closed except where listed next.

## Open items / next round (handoff)
- Forest share near each start still varies by about ±10% per seat on procedural maps (moisture threshold sampling at
  hex scale; cover features themselves are even). Could level it by mirroring the final classification per sector.
- Outposts per seat differ by 3 on 2 of 414 random maps (lanes, 6-7 seats): the outpost balancer cannot always find
  ground in the poorest seat's region; let pickBase widen its radius for that seat.
- Authored maps: round 2 gave them valleys and symmetric cover; a per-map art pass (landmarks, coast shapes, more
  varied woods) and AI-vs-AI pace checks per map (first contact 3-6 min) are still to do.
- 2-player random maps all use a half-turn plan; a mirror (left-right) variant would add variety.
- Done (2026-12-13, blight maps agent): horde.js uses the lanes of a lane map (hives at the spawns, waves down the lanes);
  on other maps hive placement is still horde.js's own far-ground search (`hiveZones` there are a hint only).
- Tools: `node tools/map-fairness.mjs [--seeds= --players= --layouts= --catalog-only --random-only --json=]` (sweep);
  `node tools/map-previews.mjs [ids] [--ascii]` (lobby previews; rerun after any authored-map or painter change).

## Log
- 2026-12-12 round 1 planned.
- 2026-12-12 usage-limit cut; state audited, stale claims cleared (WorldModel.cs, sketch-gen test), backlog above.
- 2026-12-12 actionMap.js: placeFeatures on all paths; layout anchors; balanceStarts (travelField chamfer distance, two
  trials per round); ground-region balancing of the city fill and the outposts; Blight seating and mapHints (catalog
  hiveZones first); fairnessReport (team totals on team maps); exact-centre street tie-break with a half-turn-invariant
  tie (Last Bastion symmetry).
- 2026-12-12 world.js/game.js (claims, released): mapGen reaches the World; climate bias; lakeScale; dispatch to procMaps.
- 2026-12-12 procMaps.js: the RTS generator (7 layouts, sector-space symmetry, erosion, flow carve, biomes).
- 2026-12-12 MapBuilder.cs (claim, released): biome/water/relief/cover controls, symmetry painting, fairness readout.
- 2026-12-12 mapCatalog.js: compass_rose (ffa8), iron_front (4v4), six_realms (ffa6), last_bastion (Blight 2v2); tests.
- 2026-12-12 DESIGN.md written, CATALOG.md section 7, 0.8.0 release notes "Maps" section.
- 2026-12-12 final phase (scratch copy, actionOrders.js duplicate renamed locally): 414 random maps (2-8 players, 7
  layouts, 8 seeds) + 22 catalog builds all valid; mean nearest-rival spread 0-3.4% per player count; expansions per
  seat differ by at most 1, outposts by at most 2; generation 0.5 s (2p/104) to 2.8 s max (6-7p/208). Map tests 49/49.
- 2026-12-12 test pass (scratch copy, full suite 605 tests): every map test passes (49/49 map, sketch and builder tests).
  The nav regression scenarios (test/action-pathing-scenarios.mjs) pin fixed seeds with known rivers and hills, so they
  now set `globalThis.SE_LEGACY_TERRAIN` and keep the former generator (switch in world.js dispatch); with it the nav,
  geo and protocol suites pass except two unit-speed balance assertions (not maps). Other failures seen belong to other
  areas: combat/garrison balance numbers, horde save/restore (horde serialization loses `v`/`civ`), and tests that
  need desktop/ or godot/ files the scratch copy lacked. Scratch copy: D:/Projects/se_scratch/maps-run (disposable).
- 2026-12-12 round 2: canyon passes 5 units wide on 6+ seats; balanceStarts 8 rounds x 16 floods; start aprons are low
  domes (+.06) so home uplands drain round the city (this fixed the remaining outliers: a river through the apron sent
  the start off its anchor); procedural cover sector-symmetric (symmetrizeLayout, thinned by placement priority to
  ~4.5%); world-space moisture detail halved; 40 names, city cap 34, outpost cap 34; authored rivers carve two-hex valley
  shoulders below the mountains (all 21 previews regenerated). Validation in the repo (sim loads again): 414 random maps
  + 22 catalog builds all valid; nearest-rival spread over 15% on 0 maps (mean 0-3% per player count, max 14%);
  cover features 3.7-4.3% of land; generation 0.5 s (2p/104) to 2.9 s max (8p/208); 2 maps warn on outposts (spread 3).
  Map, builder and geo tests 53/53.
- 2026-12-13 (blight maps agent; claims on mapCatalog, authoredMaps, actionMap, mapPreviews, test/action-maps): symmetry 1
  (`hordeOnly` Blight maps drawn once; rectangular coast; buildRotatedMap with one sector); `lanes` on catalog maps,
  `blightLanes` (far-side rule, LANE_RULE) in mapHints, lanes in the lobby preview; four Blight co-op maps (hollow_vale,
  mill_crossing, citadel_hill, saltcliff, all 112) and lanes for last_bastion; the seal check in the map test; previews
  regenerated. Lesson: a ridge op after a sea op raises the sea back to land, and the coast lowers a cliff that runs to
  the map edge into a 2-hex shore path: close wall ends with a bay placed after the ridges.


## 2026-12-13: cover features removed (user request)
The user dropped the countryside cover layer. Removed: `server/sim/mapFeatures.js` and its call in `actionMap.finishMap`,
the `coverHexes` fairness count, `world.feat` in saves, the feature bits of geo byte 5 (now always 0; GEO_VERSION 2
unchanged), the `features` generation option (an old sketch or lobby value is ignored), the map builder's and New
Skirmish's Cover controls, the client renderer (CoverFeatures.cs) and `featureCover` in actionCombat.cover. Contract 1 and
the feature notes above are historical.
