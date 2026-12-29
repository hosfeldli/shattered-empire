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
* Burning buildings burn like real ones: the fire starts in one window and spreads room to room, windows glow deep orange behind dark glass, flames pour out of the window heads and lick up the walls, the roof line catches as it is gutted.
* Burning buildings char from where the fire started and soot streaks climb the walls above every burnt-out window; both stay after the fire is out. A heavy dark column rises over them and they come down in sparks and flame.
* Burning vehicles burn from their engine deck and hatches with slow, smooth flames under white-grey smoke, and light the ground round them at night; burning wrecks too.
