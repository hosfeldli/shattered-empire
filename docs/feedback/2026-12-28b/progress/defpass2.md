# Lane defpass2 — progress (2026-12-28b)

Branch `fb/defpass2` (from feature/unity-client 2f43ff9f). The user's decisions for this lane:
1. Walls and gates "need a definite improvement" (models, materials, damage states that read from the command camera).
2. Half the effort on a clear second upgrade of the defensive buildings themselves (models, silhouettes, materials).
3. Placing on mouse release is not okay: a click places at once; a line only with Ctrl+drag. Keep auto-facing and line snap.
4. Construction sites grant no vision until the building is finished.

## D1 — Construction sites grant no vision — DONE (server)

**Before:** `actionGame.refreshVisibility` stamped every building's sight, finished or not, so a bunker placed in the fog
lifted the fog round it the moment the site was laid (buildfeel did not touch vision).
**Now:** an unfinished building (`!b.done`) is skipped in the vision pass; a stamp it had (a finished building put back
under construction) is taken off with the other stale sources, and it is stamped when it finishes. Its owner and allies
still see the site itself (`sees`: allied entities are always visible). Owned sites (territory) keep their own vision.
- `server/sim/actionGame.js` (one line in `refreshVisibility`).
- `test/visibility-equivalence.test.js`: the reference implementation skips unfinished buildings too.
- `test/construction-no-vision-2026-12-28.test.js` (new): a site in the fog reveals nothing, the same building finished
  reveals its hex and round it, and back under construction its stamp goes.
- Knock-on fix (AI): on last_bastion an AI seat's far gate (the East Gate) had been in sight only through its ally's
  unfinished site, so with the rule it laid no works there in the first waves (test/blight-ally 'fortify them' failed).
  `actionAIBlight.fortifyLanes` now sends a lookout (the nearest free unit, infantry first) to the hold of any sector
  gate out of sight while the army is not deployed (`actionAI.js` passes the free ground units). The test passes unchanged.

## D2 — A click places at once; Ctrl+drag lays a line — DONE (client)

`Session/Commander.cs` (PointMode, fieldBuild branch): a plain click calls `FieldBuildClick` on the press, as before
buildfeel. Only a press with Ctrl held goes to `FieldPressBegin` (Commander.BuildFeel.cs): a drag lays the line, a
Ctrl+click with no drag places one on release. Auto-facing, line snap (Alt frees it) and the settle stamp are unchanged.
The mode hint says "Click to place · Ctrl+drag for a line"; the Field Guide's Build entry mentions auto-facing, line snap
and Ctrl+drag.

## D3 — City walls and gates — DONE (client)

`Cities/CityRenderer.Walls2.cs` (new), entered from `WallPiece` (Walls.cs) for finished pieces and gates:
- **Profile:** heavier (height .115/.165/.215 by level, was .085/.13/.175; thickness .07/.09/.11, was .055/.075/.095), a
  dark poured footing proud of both faces, a battered body (thick lower course, upper course set back), a coping with a
  drip line, and from level 2 a rampart walk behind the parapet (pale walk on a darker fill), so from the command camera
  the wall is a wide two-tone band, not a thin grey line. Merlons from level 2 (two a panel at level 3), counterforts on
  the inside at level 1, ribs at each panel joint, a team band along the outer face, trodden earth along the outer foot.
- **Towers:** square towers on a footing with dark firing slits, an overhanging roof slab and a team banner on the
  outer face; level 3 taller with a projecting fighting top, corner merlons and a lamp.
- **Gates:** gate towers (larger piers: .15/.22/.31 high, .09/.12/.16 wide), yellow-and-black hazard bands down the mouth
  faces, a team banner on each outer face, a lamp over the mouth, a chicane of angled concrete blocks on the approach.
  The sliding leaves (Gates.cs, unitexit) now take the gate towers' size and get a steel plate and a hazard band, so a
  shut gate reads as shut. `-perf-off gates` still composes static open leaves (now in `WallGate2` too).
- **Damage in three steps:** chipped (soot across the top and up the outer face, merlons knocked off, spalls), breached
  (deep bites, the rampart walk fallen in as a tilted slab with rubble under it, rebar, rubble at the outer foot), wrecked
  (most panels bitten down, upper courses leaning out, tower tops thrown down beside the tower;
  gate towers cut down, lamps out, banners gone). Breaches keep fxweak's broken ends; rubble heaps scale to the new wall.
- Under construction the forms and the rising pour take the new size.
- `-perf-off walls2` (or `defpass2`) draws the old wall, gates and damage.

## D4 — Trenches — DONE (client)

`Battlefields/TrenchRenderer.cs`: a darker cut under a paler fresh-spoil crest (contrast at command zoom), a continuous
two-course sandbag parapet on the front (the top course paler), and an unbroken wire belt on timber pickets in front.
Trenches cannot be destroyed (R17), so they have no damage stages. `-perf-off trench2`: as before.

## D5 — Defensive buildings, second upgrade — DONE (models)

`tools/blender/build_defense_bodies.py` (+ `camo_brown` in build_buildings.py's palette), rebuilt
`Bld_bunker`, `Bld_turret` (anti-armour pit), `Bld_aa_battery`, `Bld_artillery_post` (all four stages, LODs, layout):
- **Bunker:** a cast observation cupola on the roof (concrete collar, drum, steel cap, vision slit under a hood) so the
  pillbox rises out of its bank; disruptive olive/brown camouflage paint over the casemate faces and the slab edge. Team
  mark moved behind the cupola.
- **Anti-armour gun pit:** a poured-concrete revetment inside the bags, standing proud of them and coped, with two
  ready-round niches; a higher earth bank; a pale concrete gun apron round the turntable; a concrete ready-ammunition
  locker at the rear.
- **AA battery:** a coped concrete parapet (a ready-round niche in every other face) in place of the sandbag ring, a bag
  course only on the front faces, bearing marks painted on the gun floor, a concrete fire-control hut at the rear gap,
  heavier director-mast legs. (Fewer triangles than before: 3,682 vs 6,122 at s0.)
- **Artillery post:** a plank revetment on leaning posts inside the bags (proud of them) with shell niches, a higher bank,
  a pale gun apron.
- The damage stages come from the kit as before (blasts, collapse, ruin extras) plus buildfeel's dressing (chipped,
  breached, wrecked). Collision walls, mounts, plates and the embrasure contract are unchanged.
- Triangles (s0 full/_lo/_lod2), before → after: bunker 4542/986/226 → 5128/1316/410; turret 7886/1610/130 →
  9210/1858/306; aa_battery 6122/1250/110 → 3682/838/294; artillery_post 10692/2322/270 → 12552/2942/498. Same staged
  model and GPU LOD path; no per-frame work. No runtime switch (the old models are not kept): compare an older build.

## Merge notes
- `CityRenderer.Walls.cs`: two hook lines in `WallPiece` (h/t, the gate and piece hand-over), rubble sized by
  `WallHigh/WallThick`. `CityRenderer.Gates.cs` (unitexit): `GateLeaves` reads `GatePierH/GatePierW/WallThick` and adds
  the plate and hazard band.
- `Commander.cs` (one line, the fieldBuild branch), `Commander.BuildFeel.cs` (comments), `FieldGuide.cs` (Build entry).
- `PerfFlags.cs`: `OffWalls2`, `OffTrench2` (`walls2`, `trench2`, `defpass2`) appended after polishfx's flags.
- `Resources/Models/Bld_{bunker,turret,aa_battery,artillery_post}_s*` and `BuildingLayout.txt` (a partial rebuild moves
  those four keys' records to the end of the file). If another lane rebuilt these models, merge the Blender script and
  rebuild: `blender -b --factory-startup --python tools/blender/build_buildings.py -- <Models dir> Bld_bunker Bld_turret Bld_aa_battery Bld_artillery_post`.
- `server/sim/actionGame.js` refreshVisibility (one line); `actionAIBlight.js` fortifyLanes (lookouts, a `scouts`
  option) and `actionAI.js` (the call passes `scouts`).

## Verification
- Unity player build (Mono, batch): 0 errors (`D:/Projects/se_scratch/fb/player_defpass2`).
- Screens: `D:/Projects/se_scratch/fb/defpass2_shots/pairs/*.jpg` (before | after; before = the player_unitexit build).
  Raw: `defpass2_shots/raw/{walls,def}_{before,after,off}`, final walls `raw/walls_after3` / `raw/walls_off3`.
- Cost, walls scene uncapped (`--vsync=0`, 28 shots, the same build with and without `-perf-off defpass2`): new walls
  mean 75.4 FPS / min 56.8; old walls 70.5 / 58.0. The difference is noise: the walls are static cells, with nothing
  added per frame except the plate and band on each gate leaf. Defence scene (vsync-capped): 59.7 / 56.0 after vs 59.4 / 55.3 before.
- Tests: `node --test` 1051 tests, 1050 pass, 0 fail, 1 skipped; `npm run test:load` pass.

## Check in Play Mode
- Arm a bunker, click: it is placed on the press. Hold Ctrl and drag: a row; Ctrl+click: one.
- Lay a bunker in the fog: no fog lifts round the site until it is finished.
- A walled Tier II/III city at command zoom: a wide two-tone wall with towers and banners; gates with hazard bands and a
  chicane; a column leaving: the plated leaves slide open. Damage a wall piece to each band.
- A trench line: dark cut, pale double bag parapet, wire belt on pickets.
- Bunker, AT pit, AA battery and artillery post at command zoom and close.

## Release notes
### Gameplay
- Defences are placed the moment you click again. Hold Ctrl and drag to lay a whole row; defences still face away from your base and line up beside their neighbours on their own.
- A construction site no longer lifts the fog around it: a building only gives vision once it is finished.
- AI allies in Survival send a lookout to a gate they cannot see, so they still fortify far gates.
### Visuals
- City walls are rebuilt as real fortifications: thicker battered concrete on a dark footing, a rampart walk behind a crenellated parapet, towers with firing slits and team banners, and three damage steps from scorched to fallen-in to wrecked.
- City gates have gate towers with hazard bands, banners and a lamp, a concrete chicane on the approach, and plated steel leaves that clearly read as shut.
- Trenches read better from above: a darker cut, a pale two-course sandbag parapet and an unbroken wire belt on pickets.
- Bunkers gain a cast observation cupola and camouflage paint; gun pits and artillery posts get concrete and timber revetments and gun aprons; AA batteries become concrete gun platforms with a fire-control hut.
