# Repair Drone Team (replaces the Support Truck): progress

Lane: fb/ffapace (gameplay and UI agent), item 2. User request: "Remove supply trucks from the game, replace them with
something else"; the user chose a Repair Drone Team.

## What changed

### Server (action ruleset)

- **Support Truck removed.** `supply_truck` is gone from `ACTION_UNITS`, from the Heavy Weapons Facility's train list, from
  armour.js, navigation radii, matchReport labels, the Mire's prize set, the dev feedback scenario and the review showcase.
  Its passive Field Repair burst (39 HP every 28 s to up to four targets within 2.35) and its four lines (Mobile Workshop,
  Ammunition Resupply, Smoke Generator, Armoured Cab) went with it. The legacy ruleset (constants.js, logistics.js convoys,
  sandbox.js, armies.js) still has its own truck, since those systems are legacy-only and nothing in the shipped game runs them.
- **Repair Drone Team added** (`repair_drone_team`, server/sim/repairDrones.js):
  - The same slot as the truck: Heavy Weapons Facility, Tier II, 140/35, capacity 3, 21 s.
  - Three men at 20 HP each (60 HP): a controller with a tablet and two men with the launch case.
  - They carry carbines for self-defence only.
  - The team launches a quadcopter (`repair_drone`) onto the most damaged friendly vehicle, grounded aircraft or finished
    structure within its leash (6 map units from the team).
  - The drone flies there at 2.6/s and hovers over the target. It welds 5 HP/s, then moves on to the next hurt target, or flies
    back, lands and is stowed with no cooldown.
- **The drone is fragile:**
  - 40 HP and no armour.
  - Small arms (rifles, carbines, machine guns) hit it at 0.5, where other aircraft take 4-30 %.
  - Anti-aircraft fire hits it x2.
  - When it is shot down the team relaunches after 25 s.
  - Shot-down drones leave no wreck.
- **How the drone works under the hood:**
  - It is an ordinary aircraft unit on the wire, so there is no protocol change.
  - It flies its own simple kinematic model (repairDrones.droneFly, called from actionOrders.unitMotion in place of
    actionFlight). It has no fuel, weapon or air mission (actionCombat skips `def.drone`).
  - Its definition is `auto`. No player or AI order moves it, it takes no troop capacity, the AI never drafts it, and the
    client cannot select it (flag 4096).
  - It deliberately does not use `u.auto` or `u.home`. Those mark base engineers, and engineerStep would have deleted the drone.
- **Repair rate per cost on Veteran:** one drone welds 5 HP/s on one target, 6.75 / 8.5 HP/s with the Fast Welder. The truck
  gave about 1.4 HP/s to each of up to four targets in a 2.35 radius, 4-8 HP/s each with its workshop line. The single-target
  rate is higher and the reach is far longer (6-12 vs 2.35), but the team works one target per drone, loses time flying, and
  can lose its drone. At equal cost the two come out about level.
- **Four upgrade lines** (baseMenuDefs.js), in the truck's line order:
  1. **Fast Welder:** repair x1.35, then x1.7, then a medic kit that also treats infantry squads.
  2. **Drone Bay:** a second drone, then relaunch 15 s, then a third drone.
  3. **Hardened Rotors:** drone HP x1.5, then x2 with small arms x0.6, then x2.5 with small arms x0.5 and anti-air x0.7.
  4. **Long-Range Link:** leash 8, then 10 with vision +1.5, then 12 with hidden-unit detection within 3 of the team.
- **AI:**
  - From Tier II the AI buys one team per ten ground vehicles, two at most.
  - Operations never draft a repair unit (actionAIOps.poolOf), so the team stays at home by the Heavy Weapons Facility. There it
    repairs the base and the wounded that evacuateWounded sends back. That is where the truck worked (the AI never bought trucks
    on purpose; this makes the team a real purchase).
  - The AI's tacticalSupport treats it as automatic, like the truck.

### Resupply: dropped (not carried by the drone)

- The truck's resupply role in **logistics.js** belongs to the legacy ruleset's convoy system. The action game never ran it:
  test/logistics.test.js already asserted that no supply trucks are raised there.
- The truck's **Ammunition Resupply** line (reload x0.9-0.8 near it) was its only action-game resupply. No unit, AI or
  system depended on it.
- So resupply is **dropped**, not given to the drone. The generic `resupply` mechanic in actionUnitUpgrades stays (it is
  harmless with nothing granting it).

### Saves and replays

- **Saves (persist.restoreGame → repairDrones.migrateSupplyTrucks):**
  - A saved Support Truck is kept through the unknown-type filter and **converted** into a Repair Drone Team. It keeps the same
    position and the same health fraction, at the team's 60 HP maximum.
  - Upgrades bought for the truck at a building (`b.ug.supply_truck`) **carry over line for line**:
    - workshop → Fast Welder
    - resupply → Drone Bay
    - smoke → Hardened Rotors
    - cab → Long-Range Link
  - Research under way, queued trucks, the repeat order and the production order are renamed too.
  - Nothing is refunded, because nothing is lost.
- **Replays and old clients:** ActionGame.command maps a `unit` / `type` of `supply_truck` to `repair_drone_team`, so a train,
  queue or upgrade order from an older replay or client still does the equivalent thing.
- **Protocol:** type names go on the wire as strings, so there is no id table to keep. The client's batching table
  (UnitTypes.Known) puts `repair_drone_team` at the truck's old index 7 and appends `repair_drone`.

### Client (Unity)

- **Models** (tools/blender/build_repair_drone.py, built headless and checked in an own Blender scene, `SE_RepairDrone`, via
  Blender MCP):
  - `RepairDrone`: a quadcopter airframe with carbon arms, motor bells, prop-guard arcs, landing legs, a camera gimbal, a GPS mast,
    a folded welding arm with a brass torch tip and a gas cartridge.
  - `RepairRotor`: a two-blade propeller.
  - `DroneCase`: an open hard case with its foam cradle, the controller's ground station (a rugged tablet on a tripod) and a
    whip antenna with a radio.
  - All are vertex-coloured with baked AO in the military palette, so the paint takes the faction colour. Code-built fallbacks
    are in MilitaryMeshes.
- **Rendering** (UnitRenderer.RepairDrone.cs):
  - The drone is a new aircraft kind, `Quad`. It is drawn at ~1.8x figure scale so it reads beside the hulls. Its four
    propellers spin in counter-rotating pairs. It pitches and bobs with the helicopter flight model and hovers at the server's
    height while it welds.
  - The team uses the engineer figures (three men). Its launch case and ground station are drawn beside it while it stands
    still at close zoom.
- **FX** (EffectsRenderer.Weld.cs, GameBootstrap.RepairDrones.cs): while a drone welds (wire flag 256), a white-blue arc point
  and hot sparks spray and fall from the torch tip under the drawn drone.
- **Sound:** all synthesized (AudioSynth.Drone.cs), with no recordings needed. Recorded takes named weld_01 / drone_launch_01
  would override them.
  - The hover hum is the drone engine loop.
  - A crackling arc-weld burst about once a second while the drone welds.
  - A motor spool-up as a drone lifts off.
- **HUD:**
  - Icons for the team (the controller with a tablet, a quadcopter and a spark) and for the drone.
  - The team's role line ("Flies a repair drone onto damaged vehicles, landed aircraft and structures · the drone is easily
    shot down").
  - Glyph `RD`.
- The truck's client references (truck model kind, wreck, engine sound, armour fallback, icon, stress mixes) are removed or
  renamed. The legacy Godot/JS clients are not touched.

## Tests

- New: test/repair-drone-team-2026-12-23.test.js. It covers:
  - the definitions;
  - launch, fly, weld and land;
  - small-arms and flak damage, and the relaunch cooldown;
  - orders not reaching drones, the Drone Bay and Link lines;
  - converting a truck save;
  - the old train-order alias.
- Updated: the base-menu test (the facility trains the team), and the nav tests and tools that used `supply_truck` as a
  wheeled type (they now use `technical`).
- Results (one full `npm test` after both items, 2026-12-23): 830 of 832 passed, 1 skipped, 1 failed. The failure was
  `action-w3-squads-world`, which pins the SQUAD_MEN table and did not list the new `repair_drone_team: 3`. The expected
  table is updated and that file passes (10/10).
- Sims: a 4-AI 30-minute match (seed 7, no errors): teams appear by minute 25, at most 8 teams (2 per AI), up to 2
  drones aloft, welding seen. Unity: batch compile and Windows player build, 0 CS errors.

## Release notes

- Repair Drone Team replaces the Support Truck at the Heavy Weapons Facility (same cost and tier): a three-man team flies a repair quadcopter onto damaged vehicles, landed aircraft and structures within reach and welds them back up.
- Repair drones are fragile: rifles, machine guns and anti-air can shoot them down, and the team relaunches after 25 seconds. Watch for the welding sparks; protect the team and its drone to keep your armour in the fight.
- New Repair Drone Team upgrades: Fast Welder (faster repairs, then field medics for infantry), Drone Bay (second and third drones, quicker relaunch), Hardened Rotors (tougher drones), Long-Range Link (longer reach and detection).
- Older saves and replays still load: every Support Truck becomes a Repair Drone Team with its health kept, and truck upgrades carry over line for line. The truck's ammunition resupply is gone; nothing else used it.
- AI commanders now field a Repair Drone Team or two at home once they have a vehicle force, patching up their base and the damaged units they pull back.
