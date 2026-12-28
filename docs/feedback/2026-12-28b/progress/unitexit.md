# Lane unitexit — progress (2026-12-28b)

Branch `fb/unitexit` (from 2c190980). User: "make it so vehicles and troops actually come out of their buildings with
animations, also remove the decoration vehicles around buildings, they look horrible and have gates open and close as
vehicles go through them, this will be mostly visual." and "vehicle should pitch and yaw based on the ground they are
driving in not just stay upright the whole time".

Captures: `node tools/fb-shots.mjs --player=<exe> --out=<dir> --scenario=exit` (staging `fbexit`,
`server/sim/devExitScenario.js`; client group `unitexit`, `App/GameBootstrap.UnitExitShots.cs`). Before frames of the
client parts: `--perf-off=unitexit` (tilt, gates and doors off; the decoration vehicles are in the models, so use an
older build for those).

## U1 — Units come out of their buildings — DONE (server + client)

**Root cause:** the server's `emerge` event (actionGame.emerge) carried points but no `b` hex, and `combat.eventsFor`
shows an event with points by its `b` end, so only god views ever received it: players never saw a unit come out, it
just appeared at the assembly point. The door table (`FACILITY_DOORS`) was also stale since the 2026-12-23 facility
resize (three motor works bays where the model has two, two airfield hangars where it has one).

**Server (`server/sim/actionGame.js`):** the event now has `b` (the unit's hex), `t` (the facility), `ty` (the unit
type), `f` (its speed), and its origin is the doorway itself on the wall face. `FACILITY_DOORS` matches the models:
barracks `[.17, -.016]`, motor works two bays `[-.10, .09]` / `[.30, .09]`, heavy weapons `[-.12, .05]`, airfield one
hangar `[-.10, -.12]`, advanced lab `[-.22, .005]` (it gains a roller door in the model).
`test/production-exits-outward-2026-12-14.test.js`: the outward margin is .12 (was .2): the barracks door is where the
model has it, on the block set back behind the centre.

**Client:**
- `Core/Units/UnitStore.cs`: a new emergence model (`Emerge(id, door, stand, speed, class)`): the unit starts as deep
  inside as its own length (vehicles .19, aircraft .16, troops .03), waits for the door (.5 / .25 / .3 s), then
  accelerates out along the door's axis to its standing point and on to its live position, and hands back to the
  ordinary interpolation once it has caught up. It faces the way it is driving while it comes out (`EmergeHeading`).
- `Military/UnitRenderer.cs` / `UnitRenderer.Exit.cs`: a squad coming out files out of the door one man behind another
  (.062 apart) and spreads to its formation once clear; men still behind the door plane are not drawn.
- `Cities/CityRenderer.FacilityDoors.cs` (new): the facility doors open for the unit and close behind it: roller
  shutters (motor works bays, heavy weapons bay, lab) roll up with ribs and a bottom rail over a dark bay, the barracks
  door swings open on its hinge. Infantry hold the door 4.2 s, vehicles 2.9 s; a closing door reopens from where it is.
  One instanced batch for all doors (at most 128 animating), nothing per frame when no door moves. The airfield hangar
  is open-fronted (no door).
- `App/GameBootstrap.cs`: the emerge event drives both (`session.Units.Emerge` and `city.FacilityExit`).
- `-perf-off doors` restores the old pop-in.

**Merge notes:** `UnitRenderer.cs` (PassTwo emerge heading, squad filing in `AddSquad`), `GameBootstrap.cs` (the
emerge case), `actionGame.js` (FACILITY_DOORS and emerge).

**Play Mode check:** train a tank at a Motor Works and a rifle squad at a Barracks at combat zoom: the shutter rolls
up, the tank rolls out of the bay and the shutter comes down; the squad files out of the barracks door.

## U2 — Decoration vehicles removed — DONE (models + client)

Baked into the Blender models (`tools/blender/build_buildings.py`, `build_defense_bodies.py`), rebuilt:
- barracks: the parked scout car; motor works: the tank on the proof stand, the interior box and hazard posts (its
  right bay is now a proper roller door); heavy weapons: the parked howitzer (the pad stays); airfield: the parked jet
  and its revetment berms; depot: the cargo truck; fort (all three tiers): the three jeeps.
- Client recipes: the motor works proof tank and the airfield parked jets in the facility signatures
  (`CityRenderer.Facilities.cs`, `CityRenderer.FacilityIdentity.cs`); car wrecks in city dressing (`Part.CarWreck`, like
  `Part.Car` / `Part.Truck` before).
- Kept on purpose: the construction site trucks (they work the site and leave) and the main-menu district's wrecks
  (scene props, not base dressing).
- `BuildingLayout.txt` was regenerated with the nine models: it had been stale since 2026-12-23 (two airfield hangar
  accents where the model has one; heavy weapons accent and the depot marks at their old size).

**Merge notes:** the `Bld_*` model files and `BuildingLayout.txt` (regenerate after merging if another lane rebuilt
them: `blender -b --factory-startup --python tools/blender/build_buildings.py -- <Models dir> <names>`).

**Play Mode check:** a Tier III base: no parked vehicles at any facility or the fort.

## U3 — City gates open and close for friendly units — DONE (client)

`Cities/CityRenderer.Gates.cs` (new): each city gate has two steel leaves (rails and bars) that slide along the wall's
arc behind the piers when a unit of yours or an ally comes within reach of the gate mouth (ground units only), stay
open 1.1 s after the last one and close over 1.2 s. Hostile units never open it (the server turns them back). Fogged
(remembered) gates stay closed. One instanced batch; a per-hex lookup of the gate mouths (the mouth and two rings),
one pass over the unit records every third frame, no allocations. The static open leaves composed into the wall cells are
gone (they come back with `-perf-off gates`).

**Merge notes:** `CityRenderer.Walls.cs` (WallGate), `CityRenderer.cs` / `CityRenderer.Activity.cs` (one call each),
`ClientSession.SameSide`.

**Play Mode check:** order a column out of your walled city: the gate slides open in front of it and shuts behind it;
an enemy tank at the gate finds it shut.

## U4 — Vehicles pitch and roll with the ground — DONE (client)

`Military/UnitRenderer.Vehicles.cs` (`HullAttitude`): the hull samples the ground at its four corners (front/back at
its half length, left/right at its half width) and pitches and rolls to the plane through them with the existing
spring-damper, so it settles over bumps instead of snapping, and keeps the suspension bounce, turn lean and wheel spin.
On road tiles it reads the road's support height, so a vehicle on a bridge follows the deck, not the river bed under it.
Fixes: the roll read the opposite side (vehicles leaned into a slope instead of with it) and the turn lean was the wrong
way round. Limits ±24° pitch, ±23° roll. Wheeled, tracked, artillery and towed guns all tilt; infantry stays upright.
`-perf-off tilt` restores the old attitude.

**Merge notes:** `UnitRenderer.Vehicles.cs`, `PerfFlags.cs` (OffTilt, OffGates, OffDoors).

**Play Mode check:** drive a tank column across a hillside and over a bridge: hulls pitch on the climb, roll on the
side slope, and sit level on the deck.

## Verification

- Server tests: `unitexit-2026-12-28`, `gameplay-2026-11-19`, `orders-vision-2026-11-20`,
  `production-exits-outward-2026-12-14`: 22/22 pass. Full run (`node --test --test-concurrency=2 test/*.test.js`): 1010 tests, 1009 pass, 0 fail, 1 skipped
  (377 s); `npm run test:load`: pass (tick avg 9.6-9.9 ms, p95 24.9-27.9 ms, p99 31.7-36.8 ms).
- Unity build `D:/Projects/se_scratch/fb/player_unitexit/` (0 errors).
- Captures (1920x1080, vertical monitor), `D:/Projects/se_scratch/fb/unitexit_shots/`:
  - `after/` this lane; `before/` the same build with `--perf-off=unitexit` (old pop-in, static open gates, old tilt);
  - `art_before/` (`player_buildfeel`) and `art_after/` (`--scenario=art`) for the decoration vehicles
    (`art_fac_heavy_weapons`: the parked howitzer is gone);
  - sequences: `exit_tank_NN` (shutter up, tank rolls out, shutter down), `exit_rifle_squad_NN` (files out of the
    barracks door), `exit_sp_artillery_NN`, `exit_helicopter_NN` (taxis out of the hangar, then climbs away),
    `exit_armored_car_NN`, `exit_gate_NN` (opens as the column arrives, closes behind it), `exit_gate_hostile`;
  - tilt: `exit_slope_up_*` (pitch) and `exit_slope_across_*` (roll), before and after.
- Cost (3,785 units walking across the walled base, cost probes in the same run, medians of 16 four-second windows
  over two runs): the hull attitude costs 11-13.5 µs per close hull against 8.4-10.5 µs for the old one (about +3 µs,
  +0.4 ms/frame for the ~140 hulls drawn close; HullAttitude runs only for close and merged-LOD vehicles, so it
  scales with what is on screen, not the army); gates 0.17 ms/frame before the unit pass went to every third frame.
  Whole-frame times were too noisy to separate (the local server walks the army: 26-120 ms windows).

## Release notes

### Gameplay
- Units you train now come out of their building's door instead of appearing in front of it. Vehicles roll out of the bay, squads file out of the barracks door one by one, aircraft taxi out of the hangar.

### Visuals
- Facility doors open and close as units come out: roller shutters at the Motor Works, Heavy Weapons Plant and Advanced Lab roll up and come down behind the vehicle, and the Barracks door swings open.
- City gates now open for your and your allies' units and close behind them. Enemy units find them shut.
- Vehicles now pitch and roll with the ground on slopes, ramps and rubble, and settle on a spring instead of snapping. On a bridge they follow the deck.
- The parked decoration vehicles around buildings are gone: no more jeeps, tanks, jets and trucks standing at the Barracks, Motor Works, Heavy Weapons Plant, Airfield, depot and fort.

### Fixes
- Vehicles on a side slope leaned into the hill instead of with it, and leaned the wrong way in turns.
- Units leaving the Motor Works and Airfield came out where doors used to be before the buildings were resized.
