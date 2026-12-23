# vehicles: less cartoonish, more real

Lane `fb/vehicles`. The user said: "The main issue with the game is that the vehicles, some of them at least look too cartoonish and they don't match the rest of the game, like the tank and other vehicles, they need to look more real."

## What made them look like toys (before captures)

The before captures are in `D:\Projects\se_scratch\fb\vehicles_shots\`:
- `before_ingame/` holds the `fb-shots --scenario=veh` player shots.
- `blender/before_*` holds the review renders (`tools/blender/render_vehicles.py`).

From most to least cartoonish:

1. **Autonomous tank.**
   - A 0.5 m-thick gun with a bulbous muzzle shroud.
   - A lollipop sensor mast.
   - Glowing team-colour light strips along both skirts and round the turret edge, plus a big team plate.
   - Toy-cyan lenses.
2. **Tank.**
   - A fat, short gun: a 0.41 m tube with a 0.64 m fume extractor.
   - Five big road wheels in a stadium-shaped track.
   - Large saturated team panels on the turret roof, flanks and glacis, and cyan optics.
   - Drawn at 1.25x true scale, so it dwarfed the IFV and the infantry.
3. **IFV.**
   - White or team bands the full length of both skirts.
   - Cyan sight blocks and a stubby cannon.
   - Five big road wheels.
4. **SP howitzer.**
   - A fat barrel with a box muzzle brake.
   - A full-width team band on the turret flank.
   - Five big road wheels.
5. **AA gun and 8x8 carrier.** Team panels on the flank modules and roof, and cyan sights.
6. **Wheeled vehicles** (armoured car, rocket truck, cargo truck, scout, technical) and **aircraft.** Mostly fine. The issues were oversized team plates and cyan lenses, which the shared fixes below cover.

## What changed

### Shared: paint and markings (every atlas vehicle re-baked)

- **Camouflage is muted** (`se_atlas.CAMO`): lower saturation and a little darker. Lower-hull dust is darker and weaker.
- **Lenses** (`optic`, `glow`) are dark coated glass and teal instead of toy cyan.
- **Team colour is a marking, not a panel.**
  - Every vehicle's mask is cut to small tactical plates, an air-recognition square on the roof, and thin stripes.
  - This covers `MK_*` in `build_atlas_vehicles.py` and the tank markings in `build_tank_atlas.py`.
  - `UnitRenderer.TeamMarking` draws it as field paint: 68% saturation and x.82 brightness (was 85% and x.92).

### Tank (`build_tank_atlas.py`)

- **Gun:** a slim 120 mm-class tube, 5.6 m from the trunnion. It has a fume evacuator, thermal-sleeve straps, a muzzle reference sensor and its cable.
- **Turret:** wedge add-on armour on both cheeks, with edge beams and bolts, and a smaller mantlet sleeve.
- **Running gear:**
  - Seven paired road wheels: rubber tyres, dished discs and hub bolts.
  - A raised toothed drive sprocket at the rear and a dished idler at the front.
  - Three return rollers a side.
- **Track:** follows the real path. It runs flat under the wheels, ramps up to the sprocket and idler, and returns over the rollers.
  - Both the LOD track band (`track_path`) and the renderer's animated links (`UnitRenderer.TrackCircles`) use this path.
  - The links are 40 shorter, darker links a side (was 26 long plates).
- **Scale:** drawn at 1.1x true scale (was 1.25x). It is still the biggest vehicle on the field. The muzzle point and selection ring follow the new size.

### IFV, SP howitzer, autonomous tank (`build_support.py`, `build_tanks.py`, `build_atlas_vehicles.py`)

- **Running gear:** the same sprocket, idler and return rollers as the tank. Six road wheels on the IFV and the autonomous tank (R 0.064), seven on the howitzer. `UnitRenderer` draws them to match.
- **IFV cannon:** a longer, slimmer 30 mm barrel with a cylindrical muzzle brake and a jacket.
- **Howitzer:** a slim 155 mm-class tube with a two-port muzzle brake and recoil cylinders.
- **Autonomous tank:**
  - A slim sleeved gun with cooling collars and a compact shroud.
  - A short sensor mast with a compact head.
  - The light strips are now small marker lights at the skirt ends, a short IFF stripe, a small roof square and two tail lamps (`AutoTrim`, `RemoteTrim`).

### Merged LODs stay on budget (`se_atlas.lod`, `se_atlas.lod_mesh`)

- **The problem:** the detailed gear is many small closed parts, and one collapse pass left the merged LODs at 2,000-2,200 triangles. LOD2 had been 480.
- **The fix:**
  - The LOD wheels share one decimated wheel mesh.
  - Tracked whole-vehicle LOD2 drops the wheels, as the tank always did.
  - Decimation now runs in passes. If a mesh is still over target, its smallest islands are dropped.

### Capture staging (`devFeedbackScenario.js stageVehicles`, `fb-shots --scenario=veh`)

- **Layout:** the vehicles stand in two rows of seven. The search looks wider round the HQ and prefers rows with no forest within a tile, so trees no longer hide the close shots.
- **Fallback fix:** the first version fell back to a row inside a forest, and three vehicles failed to spawn.

## Triangle counts (before -> after)

| model | before | after |
|---|---|---|
| Tank (hull) | 3946 | 4966 |
| Turret | 2548 | 2812 |
| GunBarrel | 886 | 1374 |
| RoadWheel (x14) | 520 | 836 |
| Tank_lod1 | 1800 | 1762 |
| Tank_lod2 | 519 | 520 |
| TankBase_lod1 / lod2 | 1099 / 339 | 1090 / 339 |
| Autonomous (hull) | 1658 | 2834 |
| AutoBarrel | 714 | 850 |
| Autonomous_lod1 / lod2 | 1800 / 479 | 1928 / 480 |
| AutonomousBase_lod1 / lod2 | 1100 / 340 | 1072 / 340 |
| AutoTrim / RemoteTrim | 144 / 200 | 180 / 60 |
| Ifv (hull) | 3302 | 4494 |
| Ifv_lod1 / lod2 | 1800 / 479 | 1756 / 479 |
| IfvBase_lod1 / lod2 | 1100 / 339 | 1092 / 339 |
| Howitzer (hull) | 4072 | 5068 |
| HowitzerBarrel | 1034 | 1290 |
| Howitzer_lod1 / lod2 | 1800 / 479 | 1778 / 480 |
| HowitzerBase_lod1 / lod2 | 1100 / 339 | 1098 / 340 |

The wheeled vehicles and aircraft have the same counts; only their paint was re-baked.

- **The far tiers did not grow.** The merged LODs, which draw everything beyond close zoom, are at their old budgets: within 1%, except Autonomous_lod1 at +7%.
- **Only the close detail grew.** That is LOD0: about +25-70% per part, plus seven wheels a side instead of five.
  - A close tank is about 4,966 + 2,812 + 1,374 + 14 x 836, roughly 20.9k triangles. Before it was about 12.6k.
  - Only the few vehicles near the camera draw this.
- **Track links:** 80 instanced boxes a vehicle, 40 a side (was 52).

## Perf

The `fb-shots` capture player logs FPS on each shot (1920x1080, quality high, the staged row of 12 vehicles and 6 aircraft):
- before: 53-115 fps;
- after: 88-141 fps.

The machine was more loaded during the before run, so these numbers show no regression, not a speed-up. The logs are `vehicles_shots/{before,after}_ingame/fb-shots.log`.

The large-army cost is set by the merged LOD tiers. Those are unchanged in triangle count, and instancing is unchanged.

## Before / after pairs

All are under `D:\Projects\se_scratch\fb\vehicles_shots\`.

- **Tank:**
  - `blender/before_Tank_front.png` -> `blender/v3_Tank_front.png`
  - `before_ingame/veh_tank_front.png` -> `after_ingame/veh_tank_front.png`
- **Autonomous tank:**
  - `blender/before_Autonomous_front.png` -> `blender/v3_Autonomous_front.png`
  - `before_ingame/veh_autonomous_tank_front.png` -> `after_ingame/...`
- **IFV:** `blender/before_Ifv_front.png` -> `blender/v3_Ifv_front.png`
- **SP howitzer:**
  - `blender/before_Howitzer_front.png` -> `blender/v3_Howitzer_front.png`
  - `before_ingame/veh_sp_artillery_side.png` -> `after_ingame/...`
- **Carrier and AA:** `blender/before_{Carrier,AirDefense}_front.png` -> `blender/v3_*`

## Tests

These ran after `git merge feature/unity-client`. The merge conflicts were the capture-staging registrations; both the `fbveh` and `fbridge` stagings are kept.

- **`npm test`:** 779 tests: 777 pass, 1 fail, 1 skipped. The failure was the known-flaky `worker: spectator deltas, resync, reconnect and pace`. Rerun alone (`test/spectator-delta-2026-11-19.test.js`), it passes 4/4.
- **Unity EditMode** (batch, under the editor lock and BUILD_LOCK): 16 tests, 15 passed, 1 ignored, 0 failed. The post-merge code compiled.

The after player (`player_vehicles_after`) was built before the last fix. That fix moved the autonomous tank's skirt marker lights onto the skirt ends (`AutoTrim`), and it is not in the after captures, which show the lights floating just past the hull ends.

## Release notes

- Tanks, IFVs, self-propelled guns and the autonomous tank were rebuilt to look like real armour. They have slim, full-length guns, seven or six paired road wheels, a raised drive sprocket and idler with return rollers, and tracks that follow them.
- Vehicle paint is more muted and weathered. Team colour now shows as small tactical plates and thin stripes instead of large bright panels. Sights and sensors are dark coated glass instead of bright cyan.
- Tanks are drawn closer to true scale (1.1x, was 1.25x), so they no longer dwarf the infantry and the other vehicles.
- The autonomous tank's glowing light strips are now small marker lights, and its sensor mast is a compact real-world sensor head.
