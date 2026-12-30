# Lane buildingfire (2026-12-29): building fires and vehicle fires that look like real ones

Worktree `D:/Projects/se_scratch/fb/polishmove`, branch `fb/buildingfire`, base the firelook checkpoint `829afdf8`
("firelook checkpoint for buildingfire"), with firelook's two later commits `7d3ed33a` (fire bodies as ray-marched
volumes) and `a750609a` cherry-picked in (`-x`, identical changes, so they merge cleanly with fb/firelook).
Owned: `EffectsRenderer.BuildingFire.cs`, `EffectsRenderer.VehFx.cs` (`VehicleBurn`), the building/vehicle surface burn.
firelook keeps the flame shader and motion, forest fire, smoke and fire light, flamethrowers, burning death; this lane
calls its API (`KeepFlame`, `RequestFireVolume`, `FlameSpot`, `Plume`, `FireSmoke6`) and changes no signature of it.

Every new piece has a `-perf-off` switch (PerfFlags block "fb/buildingfire", all at once with `-perf-off buildingfire`):
`bldseats` (window/roof flames and the window list), `bldsurface` (per-building char, window glow, soot), `vehfire2`
(the hull fires). With all three off the building and vehicle fires are firelook's checkpoint ones.

## Items

| # | Item | Status | Files |
|---|------|--------|-------|
| 6 | Building fire: windows glow deep orange from inside behind dark glass (slow beat, the room's fire moving behind, brightest on upper floors; city light out), flames pour out of the real window heads and lick up the wall, one window first then spreading outward, the roof gives at band 2 and the roof line is lined with tall tongues at band 3 (with a volume and sparks), soot streaks grow above each burnt-out opening, char spreads from the origin window by a low-frequency object-space noise threshold (swirly vein pattern removed), a heavy grey-black column, sparks, falling debris and a flare on collapse then a smouldering ruin, the seats light the building and the ground at night | done | `Effects/EffectsRenderer.BuildingFire.cs` (`BuildingFireOpenings`, `Surge`, `BreachFire`), `Effects/EffectsRenderer.BurnSurface.cs` (new: per-building burn records, shader globals, soot instances, `BurnCollapse`), `Cities/CityRenderer.BurnOpenings.cs` (new: `OpeningsOf`, the glazing of the staged model or the recipe windows), `Cities/CityRenderer.Footprints.cs` (one line), `Resources/Shaders/SEBuildingBurn.hlsl` (new), `Resources/Shaders/SootStreak.shader` (new), `InstancedLit.shader` (include + one block before firelook's burn block + `cityEmit` on the emission argument), `EffectsRenderer.cs` (Draw/Dispose one line each), `EffectsRenderer.Destruction.cs` (one line), `GameBootstrap.cs` (breach loop → `BreachFire`) |
| 9 | Vehicle fire: the smoulder kept; the speckled particle cone replaced by two or three persistent flames on the hull as drawn (the engine deck at the back of a tracked hull / the front of a wheeled one, the turret hatch or cabin, a second grille when big), each surging and settling on its own 8-17 s curve, a volume over the engine up close, white-grey smoke, the ground lit (fire light map + ground spot); burning wrecks use the same | done | `Effects/EffectsRenderer.VehFx.cs` (`VehicleFx` optional id/yaw/type, `HullFire`), `Effects/EffectsRenderer.Plumes.cs` (`WreckBurn` → `HullFire`), `Military/UnitRenderer.HullPose.cs` (new: `HullYaw`), `GameBootstrap.cs` (the `VehicleFx` call passes id, heading, type) |
| + | Captures: `fbbldfire` staging and `--scenario=bldfire` | done | `server/sim/devBuildingFireScenario.js` (new), `server/sim/actionGame.js` (two lines), `tools/fb-shots.mjs`, `GameBootstrap.FeedbackShots.cs` (group `bldfire`) |

## Rework (2026-12-29, after review)

The user: "the fire is way too fast and very cylindrical always" and "really doesn't look good and needs much more work";
the coordinator relayed "If that fails, go to baked". Read first: `D:/Projects/se_scratch/fb/REVIEW-fire-1229.md`
(buildingfire final notes, item 5) and `D:/Projects/se_scratch/research/reports/Fire speed and shape fixes.md`. firelook
runs the A/B of baked flipbooks against its fixed procedural volumes; this lane's placement is renderer-agnostic so the
switch only changes the draw call. Merged fb/firelook at fc9c3dcc/39f491ef and at its step-1 checkpoint 039ec42f (the
flame tempo 1.5/sqrt(D), a closed root with no flat-cut base).

| # | Rework item | Status | Files |
|---|-------------|--------|-------|
| R0 | Element layer: every flame is a tongue, sheet or flamelet with its own place, size, stage and seed (`PutFlame`), mapped to firelook's API: tongues and flamelets `KeepFlame`, sheets `KeepSheet` (a window one sheet, a longer line 2-3 overlapping segments of uneven height), ground lines `KeepFront` (`ElFront`); with `-perf-off firesheet` 1-3 plain bodies along the line, as wide as it so the tempo stays slow; baked elements, if the A/B goes that way, in the same one function; distance budget 5 / 3 / 1 sub-flames (`FireLod`) | done | `Effects/EffectsRenderer.FireAnatomy.cs` (new) |
| R1 | Windows: staged by compartment (rooms on one side and floor share a compartment; the fire reaches each by its distance from the origin): growth (dark smoke pouring from the head), flaming, burnt out; the strongest 6 / 3 / 1 flaming windows get a sheet rooted in the upper half of the opening, tip .1-.25 over the head, hugging the wall, own seed and surge | done | `EffectsRenderer.BurnSurface.cs` (`WindowAge`, `WindowStage`, `Compartments`), `EffectsRenderer.BuildingFire.cs` (`BuildingFireOpenings`) |
| R2 | Roof breach: 4-8 uneven flamelets ~.3 tall over the origin rooms (band 2 on, the whole roof at band 3), roots sunk .03-.08, a burst every 2-5 s to ~1.5x, a roof-edge sheet in the lee, the dark column over the breach | done | `EffectsRenderer.BuildingFire.cs` |
| R3 | Gutted interior: each opening's room drawn behind it (interior mapping, depth-tested, occluded by the frames): smoke banking down and a hot ceiling layer while it grows, flames rolling across the ceiling while it burns, char, ember speckle and an occasional small flame when burnt out; ember speckle and crack glow on the char (not evenly black) | done | `Resources/Shaders/BurnWindow.shader` (new), `InstancedLit.shader` (the char block), `SEBuildingBurn.hlsl` |
| R4 | Collapse: a one-off gout of 5 / 3 / 1 flamelets over 3.5 s, then a rubble fire of 6 / 3 / 1 flamelets decaying over 100 s into three smouldering beds and a grey thread; capture framed on the building's live position | done | `EffectsRenderer.BurnSurface.cs` (`CollapseFire`), `GameBootstrap.FeedbackShots.cs` |
| R5 | Vehicles and wrecks: 2-4 tongues from the engine grilles, hatches, cabin windows and wheel arches, growing from one compartment over 4-24 s, roots sunk in the hull, a black column from the biggest; the smoulder unchanged; spilt fuel by a wreck as two lasting flamelets | done | `EffectsRenderer.VehFx.cs` (`HullFire`), `EffectsRenderer.Plumes.cs` (`WreckBurn`) |
| R6 | Flamethrower and napalm: the jet a torn stream (ribbon segments whose tear noise flows down the stream at the fuel's speed, a narrow core, torn pieces past two thirds; no haze, shimmer, flash light, ground glow or teardrop flames); the landing a sheet .3-.8 long across the jet plus 2-4 small flames living 2-6 s and a char decal; napalm a wide, short, very sooty pool (low flamelets, a downwind-edge sheet, 1-2 black columns) then a 25 s smoulder; no ground-glow quads while the fire light map is on | done | `EffectsRenderer.FlameJet2.cs` (new), `EffectsRenderer.FlameGround.cs` (new), `EffectsRenderer.Flames.cs` (dispatch), `Billboard.shader` (ribbon flow mode), `EffectsRenderer.cs` (one tick line) |
| R7 | Night: each flaming window and roof breach adds a tight, strong light core to the fire light map just out from the wall (lights the facade and the street, falls off within a few tenths), up to 1.6x as the night darkens; the flames' emission unchanged | done | `EffectsRenderer.BurnSurface.cs` (`BuildingLight`, `SplatBuildingBurns`), `EffectsRenderer.FireLightMap.cs` (one line) |
| R8 | Captures: 8 fps contact sheets and real-tempo orbits, day and night, for band 2, band 3, a collapse, a burning tank, the flamethrower and napalm; the scenario adds two made-to-last squads at the level-III flamethrower turret and raises a new doomed building after each fall | done | `server/sim/devBuildingFireScenario.js`, `GameBootstrap.FeedbackShots.cs`, `D:/Projects/se_scratch/fb/buildingfire_mkvid.sh` |

### Rework 2 (night of 2026-12-29/30, the coordinator's review of the rework captures)

Merged fb/firelook step 2 (`9ad1be86`, as `c93785d3`, firelook's side on `FireBody.shader` and `EffectsRenderer.FireBodies.cs`).
The review: a roof flame "lies on the slope like a sticker", a "curtain" with a dead-straight foot behind the front roof,
walls and roof "one even black", "almost no smoke over a building burning this hard"; after the merge, flames hovering
beside a burning hull, hull flames leaning flat, buildings evenly black at night with little light round them.

| # | Item | Status | Files |
|---|------|--------|-------|
| R9 | Roof holes: under the roof flames a ragged hole burned through the roof (its edge wandering .75-1.25 of its radius), near-black inside with the fire showing only in a few gaps, a thin broken rim of burning board ends, a charred margin, the tiles just round it lit by the fire (as light); kept once burned through; radius .04-.22 (a first version, glowing and lit out to 2.5 radii, read as an orange disc) | done | `SEBuildingBurn.hlsl` (`_SE_BldBurnC/D`, `SE_BldHole`), `InstancedLit.shader` (the char block), `EffectsRenderer.BurnSurface.cs` (`Breach`, `Breach2`), `EffectsRenderer.BuildingFire.cs` |
| R10 | The roof-edge sheet only on an eave (where the roof holds one height along it; on a gable end it hung as a curtain with a straight foot), its foot just inside the edge and under the roof; the roof flames, sparks and column at the roof height of the model as it stands (per damage stage: `CityRenderer.RoofAt(type, stage, ...)`, a lightly damaged model's flames at most .1 under the intact roof) | done | `EffectsRenderer.BuildingFire.cs` (`RoofHeight`), `CityRenderer.BurnOpenings.cs` (staged roof grids) |
| R11 | Uneven char: about half the surface chars even near the seat, in patches that thin out raggedly toward the burn's edge (no hard arc), heat-browned and rusted patches, pale grey ash on roofs and walls, the deepest soot near the seat | done | `InstancedLit.shader`, `SEBuildingBurn.hlsl` (`fade`) |
| R12 | Smoke: dark billows off the roof flames' tips and the flaming windows, leaning off downwind and greying as they thin, under the column | done | `EffectsRenderer.BuildingFire.cs` (`BuildingSmoke`) |
| R13 | Hulls and wrecks: a wreck burns from its own heading and type (`WarzoneRenderer.BurningWreckYaws/Types`; a guessed heading hung a flame beside the truck), narrower tongues, no ray-marched volume over the grille (its box cut the tongue with a straight side), a billowing black column lit only low (lit all its life it read as an orange beam), one spilt-fuel flamelet by a wreck | done | `EffectsRenderer.VehFx.cs`, `EffectsRenderer.Plumes.cs`, `WarzoneRenderer.cs`, `GameBootstrap.cs` (one loop) |
| R14 | Night: a burning building's light on its walls and the street stronger and wider at night (the flames' emission unchanged), the roof round a breach lit less (it went a pale cream) | done | `EffectsRenderer.BurnSurface.cs`, `EffectsRenderer.BuildingFire.cs` |
| R15 | Flamethrower: the stream's front and its torn pieces end in rounded, frayed tufts (a straight cut left a hard rectangle when a volley ended); napalm pools fuller (5 edge flames and 5 tongues near, was 4 and 3) | done | `Billboard.shader` (the flow mode, flag 8), `EffectsRenderer.FlameJet2.cs`, `EffectsRenderer.FlameGround.cs` |
| R16 | Roof holes, round 2 (rework8 read them as smooth black blots with big tan blobs inside, peach at night): the edge torn at two scales, the debris inside uneven, only small sparse embers between the fallen boards, the rim a few short glowing ends, the margin charred unevenly, the light on the tiles a narrow broken flicker that is faint by day; radius at most .18 | done | `InstancedLit.shader`, `EffectsRenderer.BuildingFire.cs` |
| R17 | Hulls: hotter tongues (taller, a yellow core) so they read from the play camera instead of small flat-orange flecks behind the deck stowage; a burning car's windows show uneven fire and smoke behind the glass instead of flat orange panes (firelook's spatial-burn glass term) | done | `EffectsRenderer.VehFx.cs`, `InstancedLit.shader` |
| R18 | Night: the light of a building's burning windows and roof holes 3.2x at full dark (was 2.1x) and reaching 1.45x as far, so the walls and the street round it read lit | done | `EffectsRenderer.BurnSurface.cs` |
| R19 | Flamethrower: deeper orange toward the stream's end and at night (the night grade desaturates and cools the frame, and the end went a pale peach), the end thinner and more torn (the overlapping segments piled into one soft bright ball), twice the black smoke shed off it | done | `EffectsRenderer.FlameJet2.cs` |
| R20 | Napalm pool and flamethrower landing lower (they stood 4-5x a man's height): ring .085-.135 (was .14-.22), tongues .055-.105, landing line .08-.13 | done | `EffectsRenderer.FlameGround.cs` |
| R21 | Capture framing: the staging's `cycle` period (96) overwrote the `cycle` role, so the collapse clip filmed the cycling building (which jumps from 4 % back to 100 %, never falls: "fell at -1") and the lapse filmed nothing; the period is now `cyclePeriod`. And the doomed building never fell: let go at .5 % at the end of its ramp, the base repaired it to full health, so no collapse was ever filmed; it is now felled (`damageBuilding`) at the end of the ramp and a new one raised 200 s later (60 s raised it inside the capture's rubble shots), a collapse every ~234 s; the capture waits up to 220 s for it and takes rubble stills 30, 70 and 120 s after the fall (the wait run ten times fast) | done | `server/sim/devBuildingFireScenario.js`, its test |
| R22 | A building with a burn record owns its whole footprint (`_SE_BldBurnE`, its radius x 1.1): outside the burn's reach it keeps its paint. Before, a young or reset record left most of the building to the fire light map's char: one flat black with a hard circular edge where the map's heat crossed the threshold, and flat orange window panes (rework9/10's "flat-black re-raised barracks"). A fallen building's record covers only its rubble (.12 up), so a building raised on the plot is not charred by the old fire | done | `SEBuildingBurn.hlsl`, `EffectsRenderer.BurnSurface.cs` |
| R23 | Firelook's light-map char (buildings and props with no record) patchy with a ragged edge, the surface's texture kept under the soot, pale ash on roofs, embers small and sparse; its glass glow held under the clip (it clipped to flat cream panes, by night most of all) | done | `InstancedLit.shader` (firelook's spatial-burn branch) |
| R24 | Night: a building's own fire lights its walls (brightest round the rooms on fire and the upper floors, at the rooms' slow beat, less on the soot; as light on the surface, none by day); the fire light map lights the smoke over the flames from below (it read as a dark hole over the fire); the jet, its torn pieces and the burning rooms pushed further from grey before the night grade (about -28 saturation and cooler at full dark) so they stay orange instead of pale peach and cream | done | `InstancedLit.shader`, `Billboard.shader`, `EffectsRenderer.FlameJet2.cs`, `BurnWindow.shader` |
| R25 | Hull tongues about 1.6x taller (from the play camera they drew about half the hull's height; the photos show a tongue 1-2x the hull) | done | `EffectsRenderer.VehFx.cs` |
| R26 | A building burned to the ground comes down. The server's `bkill` (destroyed by fire alone) carries no `bhit`, so the client never collapsed it: its lit rooms, soot streaks and window flames hung in a grid over the empty plot for minutes (rework12). Each fire tick `SweepBurnRecords` collapses a burning record whose building has left the store (`BuildingCollapse`: the dust, the burst out of the fall, the rubble fire), only that record (`BurnCollapse` took the first burning record in reach, so a burning neighbour could fall instead), and its own window and roof flames go out in a couple of seconds under the dust; a record not seen for 3 s just goes. A fallen record draws no soot. Real gameplay had the same fault | done | `EffectsRenderer.BurnSurface.cs`, `GameBootstrap.cs` (one call) |
| R27 | No long straight hard edge on burnt ground on a slope: the scorch decal is a flat quad (depth-tested), so on a hillside under a napalm pool or a flamethrower landing it cut into the slope along a straight line; on uneven ground (8 samples round it) only the ground damage map's stamp marks it | done | `EffectsRenderer.Destruction.cs` (`Scorch`) |
| R28 | Collapse, round 2 (rework13c, the first fire-only fall filmed): the heap kept smoking only while its flames burned hard (the column stopped at ~66 s and the ruin lay clean for minutes): now dark oily smoke while it burns, then grey-brown billows off the heap, and a grey thread off each smouldering spot to 210 s; the rubble flames a little taller; the flare out of the fall soft by day (it washed the whole yard pale yellow) and fuller at night, and a fire-only fall has no white explosion flash; the collapse orbit turns away from the neighbouring column that hid half of it | done | `EffectsRenderer.BurnSurface.cs` (`CollapseFire`, `BurnCollapse`), `EffectsRenderer.Destruction.cs` (`BuildingCollapse`, one condition), `GameBootstrap.FeedbackShots.cs` |
| R29 | The fall hides the model going: a burning building that falls is engulfed at once in a dense cloud of smoke and dust over its whole height (thick while the city chunk redraws without it, thinning over ~6 s); before, the model left between two frames behind a thin haze (rework14c) | superseded by R31 | `EffectsRenderer.BurnSurface.cs` (`BurnCollapse`) |
| R30 | No flashing, jumping or popping flames (the user, watching live). Draw order: the bodies are sorted back to front by view depth (ties by key) before upload; drawn in body order, a removed body's slot was taken by the last, so two overlapping premultiplied flames swapped order in one frame and flashed. No steps: a new flame grows in over ~.4 s (it popped in at a third of its height); a dying one shrinks away before it is removed (it vanished from a third of its height); a body the budget evicts fades out first and the new one takes its place after; a building's and a hull's flame eases a step in height, radius or root (a hit adding fire, a floor going, the roof's flamelets laid out afresh) over ~.2 s; the 5 -> 3 -> 1 sub-flames, a building's 6 / 3 / 1 windows and their sheet / tongue, its roof flamelets (laid out at one count at every level now), its roof edge and a hull's tongues blend across the detail level's edge instead of switching when the view pans or zooms; a building's window light fades in. Phase: every flame's motion was already integrated (FireBody's phase and rise, FireVolume, BurnWindow, the surges at constant rates). Clipping: FireBody already fades softly into the scene depth (a tenth of its height) | done | `EffectsRenderer.FireBodies.cs` (marked "anti-flash"), `EffectsRenderer.BuildingFire.cs`, `EffectsRenderer.VehFx.cs`, `EffectsRenderer.BurnSurface.cs` |
| R31 | Collapse, round 3 (rework16c: the hall and the water tower stood complete, .7 s later the plot was empty, the veil covering only the upper part): one short, dense burst of smoke and dust over every box of the fallen building's footprint (hall, wings, tower) at the fall, before its chunk redraws without it, gone within ~3 s: rows of billows round each box's walls a little way out, up its height, an outer ring a billow further out, small low billows along its foot (a billow fades out over its lowest part and where a wall stands close behind it, so in rework17 a ring hugging the walls still let the hall's foot and the tower show through), billows over its roof; and dust rolling out low along the ground round its foot. The rubble as it was | done | `EffectsRenderer.BurnSurface.cs` (`CollapseCover`; the record keeps its type) |
| R32 | Rising smoke (the user: "it blocks a lot of the screen"): at combat zoom a burning building's column, the smoke off its flames' tips and its windows .62x the size and .58x the opacity, and its flames shed .58x as many billows; easing to .86x / .9x by a view distance of 20, so from far out it still reads as a dark column. A burning hull's and a wreck's column a little thinner too (.77x / .75x at combat zoom): in the proof clip three wreck columns covered a third of the view | done | `EffectsRenderer.BuildingFire.cs` (`SmokeThin`, `BuildingColumn`, `BuildingSmoke`), `EffectsRenderer.FireBodies.cs` (`BodySmoke`, buildings only), `EffectsRenderer.VehFx.cs`, `EffectsRenderer.Plumes.cs` (`WreckBurn`, one line) |

Merged `feature/unity-client` (the grass fix, `d583a2ec`) as `ef9f14a1` before the final captures (conflicts only in
`PerfFlags.cs` and `GameBootstrap.FeedbackShots.cs`: both sides kept). Merged `fb/firelook` (`2a41e0dd`, the forest fire
from an arrival field and baked front strips) as `a462617d` (a conflict only in `PerfFlags.cs`: both sides' switches kept;
`FireBody.shader` and `EffectsRenderer.FireBodies.cs` are firelook's).

New switches: `bldinterior` (rooms and char speckle), `collapse2`, `flamejet2`, `napalm2`, `bldlight` (all under
`buildingfire` too).

**Capture tempo finding.** A `Shot()` is two rendered frames, so the old clips (`Time.captureFramerate = 30`) took a
shot every 1/15 s of game time and the mp4s, encoded at 30 fps, played at twice the real speed. That is part of "way too
fast". The clips now set the clock to twice the playback rate (8 fps sheets: 16; 30 fps orbits: 60).

## Decisions

* The burn is kept per building (`BldBurn`, at most 48, the 16 nearest the view go to the shader) so the char and soot grow
  over the fire's life from where it started and outlast it, which the fire light map alone (firelook's spatial burn) cannot
  do; firelook's spatial burn still applies to everything else in a fire (props, buildings without a record).
* Window positions come from the building's real glass: the staged model's glass triangles are welded into panes
  (`ScanGlass`), the recipe buildings' glazing modules are recorded where they are laid (`RecordOpening`).
  `ModelLibrary.GetEdited` is used read-only to see the mesh (one cached empty mesh per type, small).
* Soot is instanced quads on the walls (multiplied in, `Blend DstColor Zero`), not a shader term, so it can sit exactly over
  each opening without per-building textures.
* Tempo: window glow beats at ~.3 and ~.13 Hz, each flame swells on a 7-20 s curve over the body shader's own pulse
  (f ≈ 1.68/√D); nothing spawns and dies per tick.

## Requests

* REQUESTS.md → firelook: FireBody noise scale relative to the body radius for small bodies (already answered by their
  `7d3ed33a`: "the field's scale follows the flame's size").
* REQUESTS.md → tideclean: apology, three unityMCP calls went to their editor when my session lost its pinned instance.

## Expected merge conflicts with fb/firelook

`EffectsRenderer.BuildingFire.cs` (rewritten around firelook's `BuildingFireOnWalls`, kept verbatim as the fallback),
`EffectsRenderer.VehFx.cs`, `EffectsRenderer.Plumes.cs` (`WreckBurn` one line), `InstancedLit.shader` (the burn block's
condition line and the `SE_Shade` line), `PerfFlags.cs` (the `DescribeOff` end), `EffectsRenderer.cs` (Draw/Dispose),
`CityRenderer.Footprints.cs`, `GameBootstrap.cs`, `GameBootstrap.FeedbackShots.cs`.

## Verification

* Unity: compiles clean in the editor; Windows player build `player_buildingfire` succeeded (0 errors, 527 s).
* Tests: area `test/buildingfire-staging-2026-12-29.test.js` + `fixall-construct-staging` pass; full `npm test` 1062 tests, 1061 pass,
  1 skipped, 0 fail; `test:load` (inside npm test) passes (tick p95 33-34 ms, budget 100 ms).
* Captures (`node tools/fb-shots.mjs --scenario=bldfire`): before `D:/Projects/se_scratch/fb/buildingfire_shots/before`, after
  `D:/Projects/se_scratch/fb/buildingfire_shots/after`: stills band 1-3 close/mid, far, strategic, vehicles, day and night; videos
  `bf_vidbld_*` (band 3, real time), `bf_vidb1_day` (band 1), `bf_vidveh_*` (tank, wreck), `bf_lapse_*` (one building through every
  band), `bf_collapse`.
* FPS (FB-SHOTS perf bldfire, home zoom 2.6 / 9 / 40, 1920x1080 High): before 18.9 / 44.3 / 44.6; after 26.3 / 24.0 / 21.8 in the
  capture run, but the PC was loaded (other lanes' builds and players): interleaved runs of the same build with the lane on and
  `-perf-off buildingfire` gave on 58 / 38 / 46 and 74 / 48 / 70, off 44 / 36 / 37 and 66 / 23 / 18, so no cost is measurable
  above the noise. Budget by construction: at most 16 buildings in the shader loop, 384 soot quads, 6 window + 10 roof bodies a
  building, 3 bodies a vehicle.

## Release notes

### Visuals
* Burning buildings burn room by room: some windows only glow and pour smoke, some throw flames that hug the wall and lick above the window head, some are burnt out and dark with embers inside. Flames move at a real fire's slow pace.
* A gutted building's roof breaks open into a ragged field of flames with bursts every few seconds, its edge lined with fire downwind, under a heavy dark column. Through the windows you see the rooms burning inside.
* Burnt buildings char unevenly from where the fire started, with pale ash, soot over the windows and ragged roof holes that stay after the fire. A falling building goes down in sparks, smoke and dust, and its rubble burns down to a smoking smoulder.
* Burning vehicles and wrecks burn from their engine deck, hatches, windows and wheel arches, the fire spreading from one compartment to the next under black smoke.
* Flamethrowers throw a torn stream of burning fuel that leaves a short fire line and small flames where it lands, with no orange haze or glow on the ground. Napalm burns as a low, very sooty pool that smoulders after.
* At night a burning building lights its own walls, the street around it and the smoke above it, and fire keeps its orange instead of turning pale.
* A burning car's windows show the fire and smoke moving inside, and burning tanks throw a bright tongue of flame from the engine deck under a leaning black column.
* A building that burns to the ground now comes down in dust and burning rubble, instead of leaving its burning rooms and window flames hanging in the air over the empty plot.
* Flames no longer flash, jump or pop: they grow in and die away smoothly, keep their order where they overlap, and blend between detail levels as you zoom or pan.
* The smoke rising from burning buildings and wrecks is thinner and more see-through up close, so it no longer hides the fighting, and still reads as a dark column from far out.
