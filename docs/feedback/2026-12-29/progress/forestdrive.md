# fb/forestdrive — heavy hulls in forest, felled lanes, worn tracks and dirt roads

Branch `fb/forestdrive` (worktree `D:/Projects/se_scratch/fb/lateperf2`), base 10ffec90.

User: "It should be harder for vehicles to push trees over and it should only be in their immediate path" (later);
"large vehicles should push trees and slow as they drive through forests to make dirt roads as traffic goes";
"trees should fall over if they are directly in front of a large vehicle, this should create paths for infantry and
other vehicles".

## Items

| # | Item | Status |
|---|------|--------|
| 1 | Heavy hulls slower in forest (0.6, dense core 0.5), light vehicles unchanged, routing priced the same | done |
| 2 | Traffic wear per hex edge → trail / track / dirt road, felled lanes, thinning, decay; compact delta | done |
| 3 | Client: tracks and ruts at every zoom, felled trees topple away, lane cut through the wood, trees bend round hulls | done |
| 4 | Tests, release notes, captures, FPS | see Verification |

### How it works (server, `server/sim/forestDrive.js`)
- Heavy hulls (`def.heavyHull`): tank, autonomous tank, SP artillery, mech infantry, mobile AA, missile battery, field gun.
  Light vehicles (buggy, technical, armoured car) keep the 0.8 forest floor and wear a third as much; infantry wear nothing.
- Pace in forest: 0.6 of open for a tank. Fell strength per hull (tank and autonomous tank 1, SP artillery .85, missile
  battery .8, mobile AA .75, mech infantry .7, field gun .6): a hull shoving through standing forest (no lane yet) moves at
  .6 × (.8 + .2 × strength), × .85 in a dense core (tank .6 / .51, mech infantry .56 / .48). Navigation prices forest at
  open cost / .6 for every vehicle class (a dense core costs vehicles the same: dense only bars infantry).
- Light vehicles fell nothing and wear no track into standing forest (they slip between the trees at the old 0.8 floor).
- Wear per hex edge (`game.ruts`): a heavy pass adds 1. Levels: trail 3, track 12, dirt road 30 (hysteresis 0.7).
  A heavy hull driving through forest fells the lane (level 1 after a settle of 6 s / strength, so the felling hull
  itself pushes at its slow pace). Level effects (rough ground only, over 1.1× the class's open cost; on open grass a track is drawn but
  changes no route: game.trackNav): rough ground smoothed toward open cost (×1 / .7 / .4 / .1 of the extra), vehicles
  ×.97 / .94 / .90 cost (at most +11 % speed, below a built dirt road's +19 %). A lane through a dense core clears
  `dense` (infantry and every vehicle may use it). A hex whose six edges sum to 9 levels is driven bare (grass).
- Decay: an edge unused for 120 s loses .004/s; a dirt road falls back over ~40 min and a lane regrows when it reaches 0.
- Snapshot: battlefield block `tk` rows `[tile, mask]` (2 bits per direction), keyed per-tile delta (changed hexes only),
  live where seen and remembered elsewhere; saved with the battlefield (`ruts`).

### Felled path and column numbers
- Server: one lane per hex edge a hull crosses (the whole hex edge is the path for routing).
- Client: a hull's push builds at its strength; after .8 s of sustained push the trees in a disc of radius .75 × hull
  radius just ahead of the bow (about the hull's width, along its heading) topple away from it. Nothing beside the path
  falls; trees beside it only bend and spring back. The lane cut from the server mask is 0.48 wide (felled lane / trail),
  0.64 (track), 0.84 (dirt road). Tracks across a base or city's ground are not worn (they run up to its edge).
- A column (server probe, tanks through a 6-hex wood, 12.1 units end to end): open ground 15.7 s; the lead tank 20.5 s;
  the tanks following its lane 17.7–18.3 s (≈12 % faster than the lead). In forest: lead .6 of open pace (.51 in a dense
  core), followers on the lane ≈.70. A dense core opens to infantry 6 s / strength after the first hull (6 s for a tank).
  30 heavy passes make a dirt road (one 10-tank column passing three times).

### Files
Server: `server/sim/forestDrive.js` (new), `battlefield.js`, `actionNavigation.js`, `actionOrders.js`,
`actionDefinitions.js` (heavyHull loop), `server/delta.js` (BF_SUBS 'tk'), `devForestDriveScenario.js` (new, dev),
`actionGame.js` (one staging line), `tools/fb-shots.mjs` (--scenario=forest).
Client: `Core/Protocol/WorldRecords.cs` (Tracks rows), `Runtime/Core/PerfFlags.cs` (OffWornTracks, OffTreePush,
OffTreeFell at the end of the off block; `-perf-off forestdrive|worntracks|treepush|treefell`),
`Runtime/Battlefields/WornTracks.cs` (new), `WarzoneRenderer.cs`, `Runtime/Terrain/ChunkMeshJob.cs` +
`ChunkMeshJob.ForestDrive.cs` (new), `TerrainRenderer.cs` + `TerrainRenderer.ForestDrive.cs` (new),
`Runtime/App/GameBootstrap.ForestDrive.cs` (new), `GameBootstrap.cs` (one line), `GameBootstrap.ForestDriveShots.cs`
(new), `GameBootstrap.FeedbackShots.cs` (two lines), `Resources/Shaders/Foliage.shader` (separated pusher block).
Tests: `test/forestdrive.test.js` (new), `test/action-w3-squads-world.test.js` (Test E and passes test rewritten: the
old 3-pass clearing is gone, `FOREST_CLEAR.legacy`).

### Merge notes
- Protocol version NOT bumped: `tk` is an additive battlefield sub-key; older clients ignore it (as with `rb`).
- treelook (Foliage.shader): no pusher API there yet. Mine is one separated block "fb/forestdrive pushers"
  (`_SE_Pushers[16]`, `_SE_PusherCount`, `SE_PushOffset`) and two call sites (SE_NatureTransform lean, SE_GrassWorld
  flatten). If treelook adds its own wind/bend, keep the block and add the push offset after its bend.
- qa-group-moves test: the 90 s budget above.
- Expected small conflicts: Foliage.shader, TerrainRenderer.cs (Pending field + two calls), ChunkMeshJob.cs (tree and
  grass loops), WarzoneRenderer.cs, GameBootstrap.cs, PerfFlags.cs, WorldRecords.cs, GameBootstrap.FeedbackShots.cs,
  actionGame.js, fb-shots.mjs.
- Worn tracks are not road edges (no economy, supply or trade effects); they are their own cost layer.

### Play Mode checks
- Order a tank column through a wood: the lead tank slows, trees in front topple away from it, trees beside it lean
  away and spring back; a lane appears; the next tanks are quicker; infantry follow the lane through a dense core.
- Long match: tracks and ruts visible close, middle and far; busy lanes become wider brown dirt roads; unused ones fade.
- `-perf-off forestdrive` removes all client parts.

## Verification
- Area tests: test/forestdrive.test.js (9), action-w3-squads-world, dense-forest, qa-group-moves, blight-lanes: all pass.
- Full npm test (final code): 1070 tests, 1069 pass, 0 fail, 1 skipped (the macOS-only one). Load test passes (tick p95 35–48 ms).
- Unity: compiles and builds clean (player_forestdrive, build 1abfaac; base player_forestdrive_base, 10ffec9).
- FPS, 8k stress (8 civs, 4,000 buildings, AboveNormal priority), two runs each, base → mine:
  far 35.6 / 35.6 → 37.4 / 33.8; middle 23.5 / 23.7 → 24.6 / 25.6; close 28.3 / 23.5 → 34.6 / 29.8.
  Main-thread CPU at far: base 23.3 / 22.8 ms a frame, mine 22.9 / 23.7. No regression beyond run-to-run noise.
- Captures: D:/Projects/se_scratch/fb/forestdrive_shots/after (feature on) and /before (same staging with
  -perf-off forestdrive and SE_FOREST_DRIVE=0: no lanes, no felling, no tracks); fd_column_*, fd_push_*, fd_lane_*
  (+ _night), fd_worn_* (+ _night). tools/fb-shots.mjs --scenario=forest.
- Changed another lane's gate: test/qa-group-moves-2026-12-28.test.js's attack march gets 90 s (was 75): the march crosses
  woods where heavy hulls are now slower; at 75 s 91–95 % arrived (threshold 95 %).

## Release notes

### Gameplay
- Tanks and other heavy vehicles now push through forests at reduced speed (lighter ones slower still), knocking down only the trees in their path. The lane they leave is quicker for vehicles behind and opens dense woods to infantry. Light vehicles fell nothing.
- Vehicle traffic wears trails into the ground that grow into tracks and then dirt roads, slightly faster than open ground but slower than built roads. Busy crossroads in a wood get driven bare; unused tracks slowly grow back.

### Visuals
- Trees directly in front of a heavy vehicle are shoved over after a moment of pushing and fall away from it; trees alongside only bend aside and spring back, and worn tracks, ruts and dirt roads are drawn at every zoom level.
