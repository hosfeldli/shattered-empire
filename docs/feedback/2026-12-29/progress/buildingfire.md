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
* Burnt buildings char from where the fire started, with ash, glowing cracks and soot streaks over the windows that stay after the fire. A collapse throws up one big gout of flame, then the rubble burns down to a smoulder.
* Burning vehicles and wrecks burn from their engine deck, hatches, windows and wheel arches, the fire spreading from one compartment to the next under black smoke.
* Flamethrowers throw a torn stream of burning fuel that leaves a short fire line and small flames where it lands, with no orange haze or glow on the ground. Napalm burns as a low, very sooty pool that smoulders after.
* At night burning windows and roofs light the walls and the street around them.
