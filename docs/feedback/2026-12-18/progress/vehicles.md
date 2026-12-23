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

---

# Second pass (2026-12-23): "The tanks don't look correct"

The user's critique was that the first-pass turret covered the deck like a casemate, the gun came off-centre, the paint read as matte plastic, the skirts hid the wheels, and team colour glowed. Each point was fixed in the headless scripts; no hand-edited meshes. All captures were in-game, from the same fb-shots staging and angles as the first pass.

## What changed, by critique point

1. **Turret proportions** (`build_tank_atlas.py turret()`).
   - The turret is now about 58% of hull length, with sides inset (`T_INSET`) and a two-plane wedge front (add-on plates).
   - It is lower: the roof is at .452, from .47.
   - It sits on a visible dark ring collar with a shadow gap, so the deck shows all round it.
   - It has a short bustle rack, stowage boxes, smoke launchers, a cupola and loader hatch, a sight, a wind mast and antennas.
2. **Gun placement.** The gun comes out of a centred mantlet with a gun-shield plate, a sleeve and a coax port. The barrel is longer (1.10) and slimmer (r .0205 to .0158). The evacuator is toned down to r .0232, set at 38-51% of the length, with thin straps.
3. **Turret and hull read as separate parts.**
   - A dark crease prism sits under the turret overhang and a shadow gap at the ring.
   - The baked AO reaches further (.09, was .06).
   - There are three paint tones: turret `paint2` (lighter), hull, and skirts `skirt` (darker, more worn and grimy).
4. **Material.**
   - Weld-seam beams run along the glacis and deck joints, the roof edges and the rear deck.
   - Bolts and hatches are added. Edge wear is brighter (.52/.51/.47).
   - Camo is smaller and crisper (`CAMO_SCALE_GROUND` 4.6, noise detail 2, distortion .35).
   - The grime and dust band on the lower hull is stronger (.78, was .58) and there are rain streaks.
5. **Running gear.**
   - Skirts end at .19, so the upper half of the road wheels shows, and each skirt has a rubber lower edge.
   - The track's upper run sags between the return rollers. This is done in Blender (`sag()`) and in the instanced link path (`UnitRenderer.BuildTrackPath`), and the two match.
   - The instanced links are darker dusty steel with alternating shade and a grouser plate on every link.
   - The merged LODs now use a purpose-built 100-triangle road wheel (`road_wheel_lod`) instead of a decimated one, which had turned into diamonds.
6. **Team colour.** `TeamMarking` is mixed only 34% toward the team hue, darkened to .66 and lifted .04, so it reads as faded field paint. The markings are smaller: a roof patch, a turret-side patch and front plates. The autonomous tank's markers drop from emission .9 in the first pass to .04, so they are lit paint, not lights.
7. **Grounding.** feature/unity-client already has the lighting lane's contact shadow under every ground unit (`UnitRenderer.ContactShadows.cs`). I had written a vehicle-only version; it was removed before the merge so there is no double blob.
8. **Inconsistency.**
   - The autonomous tank's sensor faces and lenses use a new `lens` palette and atlas key: dark coated glass (.11/.14/.15). They were teal in the first pass and toy cyan before that. The atlas bake and the `AutoTrim`/`RemoteTrim` vertex colour both drew them from 'glow'. Buildings still use 'glow', so it is unchanged.
   - The `AutoTrim*` LODs were regenerated, so the old glowing strips are gone from every LOD.
   - The same lessons were applied to the IFV, howitzer and autonomous tank: shorter `skirt`-keyed skirts, LOD wheels and track sag. The autonomous turret was scaled down to .82 of the old plan and lowered to .415.

## Triangle counts (first pass -> second pass)

| model | pass 1 | pass 2 |
|---|---|---|
| Tank (hull) | 4966 | 5264 |
| Turret | 2812 | 2832 |
| GunBarrel | 1374 | 1374 |
| Tank_lod1 / lod2 | 1762 / 520 | 1800 / 520 |
| TankBase_lod1 / Top_lod1 | 1090 / 700 | 1099 / 699 |
| Autonomous_lod1 / lod2 | 1928 / 480 | 1800 / 480 |
| Ifv_lod1 / lod2 | 1756 / 479 | 1799 / 479 |
| Howitzer (hull) | 5068 | 5392 |
| Howitzer_lod1 / lod2 | 1778 / 480 | 1800 / 480 |
| AutoTrim_lod1 | 292 | 108 |

Every merged LOD is at or under its budget (1800 / 480). Autonomous_lod1 is back on budget: it was +7% in the first pass.

## Before / after (second pass)

All are under `D:\Projects\se_scratch\fb\vehicles_shots\`. The same staging and camera are used throughout.

- **The pair the coordinator asked for:** `after_ingame/veh_tank_front.png` (first pass) -> `after2_ingame/veh_tank_front.png`.
  - The turret is now a low, inset wedge turret on a ring, with deck visible all round it.
  - The gun is long and slim and comes from a centred mantlet.
  - The road wheels show under the shorter skirts, and the track is linked and sagging.
  - The camo is crisper and the markings are faded.
- **Original to now:** `before_ingame/veh_tank_front.png` -> `after2_ingame/veh_tank_front.png`.
- **Side views:**
  - `after_ingame/veh_tank_side.png` -> `after2_ingame/veh_tank_side.png`: the skirts, wheels and track sag;
  - `veh_autonomous_tank_*`, `veh_sp_artillery_*`, `veh_mech_infantry_*`.
- **Operational zoom:** `after_ingame/veh_row_operational.png` -> `after2_ingame/veh_row_operational.png`. At this zoom a vehicle is a few pixels, so the shot only shows that nothing glows or floats.
- **Cyan check:** pixels in `veh_autonomous_tank_front` with a cyan or teal hue (G and B both 40 above R) went from 178 (first pass) and 138 (pass 2 before the lens fix) to 0.
- **Intermediate sets:** `after2a_ingame` is pass 2 before the faded markings and lens fix. `after2b_ingame` has the faded markings but still the teal lenses.

## Perf (second pass)

- fb-shots fps across the vehicle shots: 44-114 in the final run and 55-136 in the run before it, with the same models and only the lens colour changed. Both were at 1920x1080, high quality, with other lanes' builds running. The swing between two runs of nearly the same build is the machine load.
- The first pass gave 88-141 after and 53-115 before. There is no regression beyond machine noise, since the merged LOD tiers are on budget and instancing is unchanged.
- Each tracked vehicle has a grouser plate per link, which doubles the instanced link boxes at close zoom only (Plate batch).

## Tests (second pass and trees2)

These ran after the last merge of feature/unity-client (`git merge` at bf615b3).

- **`npm test`:** 810 tests: 807 pass, 2 fail, 1 skipped.
  - The release-notes schema test failed on my added bullets: one Highlights block reached 20 bullets, over the limit of 14. The block was split (bf615b3), and the test now passes 5/5.
  - The other failure was the known-flaky `worker: spectator deltas, resync, reconnect and pace`. Rerun alone, it passes 4/4.
- **Unity EditMode** (batch, under the editor lock and BUILD_LOCK): 20 tests, 19 passed, 0 failed, 1 skipped.

## Handoff (2026-12-23)

**Done and committed on fb/vehicles (never pushed):**
- vehicles pass 2 (all 8 critique points);
- trees2 (`trees2.md`);
- the forest-edge units ref views.

**Not started.** The coordinator's units-and-effects queue arrived during this pass. Each item below is unstarted, with the briefs given:
1. **Helicopter and Warthog redesign.**
   - Proportions:
     - helicopter: a tandem-cockpit attack helicopter with stub wings, pylons, a chin gun, tail boom, tail rotor and fin;
     - Warthog: straight wings, twin engine pods high on the rear fuselage, twin tails, the nose cannon and hardpoints.
   - Panel and rivet normals, framed canopy glass, a matte weathered finish with soot, faded markings, and no emissive lights.
   - A rotor disc with a believable blade count and droop, and correct scale.
   - The models come from `tools/blender/build_atlas_vehicles.py` (Helicopter, Warthog) with `se_atlas` bakes.
2. **fb/readable** (HEAD 6d4e31a; handoff in `readable.md` on that branch). The upgrade-icon sync bug and the roof rank badges come first. Drop its counter-tag plating and that release note, because feature/unity-client 0171d04 removed counter tags.
3. **fb/explosions** (HEAD 42d8d78; NOT merged by the coordinator). The user's direction:
   - "Not so much fire is needed": HE detonations get a few-frame flash and light pulse, then dust, dirt, smoke, debris, a shock ring and a ground dust surge.
   - No mushroom caps and no stacked blobs.
   - Ballistic debris that lands and stops.
   - Buoyant smoke that slows and drifts for 10-20 s, with no bobbing or hovering sprites.
   - Soft particles.
   - Fire only for fuel, cook-offs, incendiaries and wrecks, plus a small, brief core in bombs.
   - Fix the hard water-foam sheet.
   - Keep the barrage cap: 41 fps at tactical.
   - Judge on `explosions_shots\after_final\barrage_tactical.png`.
4. The rest of readable: zoom icons and team rings (mostly done), and infantry helmets.
5. **fb/bodycam** (ec74864, WIP, not compiled; handoff in `bodycam.md` on that branch).
6. **fb/mirepolish:**
   - e713852 is built and verified;
   - 88275e1 is WIP: brighter slick and creatures;
   - handoff in `mirepolish.md`;
   - build script `mirepolish_logs\build3.sh`.

**Tooling for whoever continues** (scratchpad scripts in this session):
- `build3.ps1 -name <tag> -caps "veh=<dir>;ref=<dir>"` waits on BUILD_NEXT and BUILD_LOCK, reserves BUILD_NEXT, builds the player, runs fb-shots, and restores the build-rewritten settings.
- `editmode.ps1` runs EditMode under both locks.
