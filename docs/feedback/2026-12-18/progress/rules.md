# Lane: rules (combat rules, balance and unit roles)

Branch `fb/rules`, worktree `D:/Projects/se_scratch/fb/rules`. Items in the order assigned: R17, R26, R45, R46, R19,
R24, R31, R42, R30 + R39, R29. Nothing was compiled, tested or run (lane rule); `node --check` only.

## R17: trenches can't be destroyed (done)
- `server/sim/fieldworks.js`: `damageFieldworks` is a no-op (kept as an export); the crew repair loop and the weathering
  of abandoned finished works are gone; a finished segment with hp != 100 (old save) is restored to 100. Unfunded plans
  still lapse; city growth and the owner's elimination still remove segments (not destruction by combat).
- `server/sim/combat.js`: the HE wear call is removed (legacy ruleset).
- `server/sim/actionCombat.js`: the strategic-blast trench wear (`strategicGround`) and the per-shell wear in
  `resolveProjectiles` are removed; `TRENCH.wear` deleted. Troop protection rules (`TRENCH.*` cover) untouched, so
  blasts still hurt the troops inside.
- Client `Runtime/Battlefields/TrenchRenderer.cs`: `curDamage` is always 0 (no caved-in arms, knocked-off bags, tilted
  revetments) and `Hp` no longer feeds the rebuild hash. The `Hp` protocol field is still sent (always 100); no protocol change.
- `test/fieldworks.test.js`: the "degrades the trench" assertion now asserts the trench is untouched.
- Verify: `node --test test/fieldworks.test.js`; in Play Mode shell a finished trench line with mortars/artillery and a
  nuke: troops inside take losses, the trench mesh stays intact and never disappears.

## R26: nuke cost +50%, two warheads wipe a tier III base (done)
- `server/sim/actionDefinitions.js` MISSILE_PROJECT: cost 2160/1710, damage 1500 -> 2250, core 3.2 -> 4.2, radius 7.5 -> 9,
  structure .82 -> .95, hq .72 -> .85, hardened .7 -> .85 (edge .1 kept: the wider, harder blast already reaches further).
- Why not the plan's fractions (facility .6, HQ .55): the old .82/.72 already wiped core structures with two hits; the
  plan's values would have made one warhead *weaker* against buildings, against the user's "50% more damaging". The new
  shares keep the HQ alive after one (15 %) and kill it after two even if ~70 % was repaired in between; the core now
  covers the ring parcels (~2) and the perimeter positions (3-3.7), so every base structure takes the full blast.
- New test (not run): `test/nuke-two-strikes-2026-12-18.test.js` (cost; tier III base with 7 facilities + 6 perimeter
  pieces: HQ survives one, nothing survives two). Updated expectations in `test/nukes-2026-11-19.test.js` (geometry,
  falloff at 6/7, HQ ~15 %, rim/outside tanks at 8.6/10.5, outer-ring cities at 6.2/7.8). `docs/balance/NUKE.md` R26 table.
- Verify: `node --test test/nuke-two-strikes-2026-12-18.test.js test/nukes-2026-11-19.test.js test/ai-operations-2026-11-18.test.js`.
  The client reads radius/core from defs (no client change).

## R45: strategic missiles hurt friendly and allied forces, except in Blight (done)
- `server/sim/actionCombat.js`: `strategicFriendlyFire(game)` (scenario !== 'horde'); a module flag `FRIENDLY_FIRE` lets
  `damageActionTarget` skip its hostility check while `strategicBlast` (now split into `strategicHits`) and `falloutStep`
  resolve. Friendly kills are not credited to the launcher. `strategicDodge`: AI troops of the launcher and its allies
  scatter too. `server/sim/actionGame.js`: defs getter `MISSILE_FRIENDLY_FIRE`.
- AI launch safety: `actionAIOps.pickStrike` already excluded points with own **or allied** units/buildings within
  radius + 1 (`!game.hostile`), so no change was needed there; with R26 the radius it reads grew to 9.
- Client `Runtime/Session/Commander.Action.cs`: while aiming a missile, own/allied ground units and structures inside the
  outer radius are counted (one pass, only in targeting mode); the outer ring pulses magenta and the mode hint reads
  "Warning: N of your or your allies' units and structures are inside the blast…" (string cached per count).
- Verify: aim a missile over your own army in a skirmish (ring + hint), launch it, own units die; repeat in Blight (no
  warning, no friendly damage). Tests: `test/nukes-2026-11-19.test.js`, `test/ai-operations-2026-11-18.test.js`.

## R46: engineers don't count towards the troop limit (done)
- Base engineers were already skipped by `armyCapacity` through `u.auto`; now `ACTION_UNITS.engineer.capacity` is 0 and
  `armyCapacity` also skips any unit whose type is `auto` (`server/sim/actionDefinitions.js`, `actionProduction.js`), so
  the unit card no longer shows a command cost of 2 and an engineer without the flag can never count.
- Test (not run): `test/rules-feedback-2026-12-18.test.js` (R46).

## R19: electricity buff, dearer new cities (done)
- `server/sim/actionDefinitions.js`: Energy Generator 65 -> 110 energy/min, headquarters 12 -> 20 energy/min.
- `server/sim/actionBases.js`: `settlementCost` scales the headquarters price by `1 + CITY_PRICE_STEP (.5) x citiesHeld`
  (the "+50 % per city owned" option: 600/180 for the first expansion, 800/240 for the second (= the plan's x2),
  1000/300 for the third; rounded to 10). The recovery price (140 with no base left) and the claim road are unchanged.
  Every caller (establish, the ruin's `settle` wire the HUD shows, the AI's materials reserve) goes through it.
- AI: it already reserves `settlementCost(...).materials` before expanding, so it saves the larger sum automatically; with
  more energy the `energyBound` stalemate path (extra generators) triggers less often, which is the intended effect.
  Not checked by sims (lane rule): the lead should run the 20-AI economy probe (`test/economy-probe.mjs`) to confirm
  energy is no longer the binding constraint most of the time and that AIs still reach 3-5 bases.
- Tests: `test/roads-and-claims.test.js` now reads the scaled price; `test/rules-feedback-2026-12-18.test.js` (R19).

## R24: bunkers spray a near-continuous MG stream, the anti-infantry defence (done)
- `server/sim/actionDefinitions.js` bunker: burst 6/.3/2.7/.39 -> **12 rounds, .2 s gap, .6 s rest, share .13**, plus
  `vsInfantry: 1.6` and a new def-level `vsArmor: .55` (applied in `actionCombat.fire` for structures only). Net DPS vs a
  rifle squad in the open 13.0 -> 18.4 (+41 %); vs structures ~14.6 (unchanged); vs vehicles about -45 % on top of the mg's .4.
- `server/sim/actionCombat.js`: a bursting bunker is polled every 2 ticks (was 3, the .2 s gap), and keeps the 2-tick poll
  through its short rest (`streaming`, read from `b.lastCombat`) so the cycle stays ~2.8 s. The plan's .08 s gap is below
  the 10 Hz tick, so the server fires 12 rounds at .2 s and the client fills the stream in.
- **Traffic note:** a firing bunker now emits ~4.3 `fire` events/s (was ~1.4). Only bunkers in combat; no per-unit snapshot change.
- Client: `EffectsRenderer.Combat.cs` `MgStream` draws each server round as 4 rounds over .2 s (every 3rd a heavy tracer,
  muzzle flicker, ejected brass, impact dust, an embrasure dust puff); `GameBootstrap.cs` bunker-burst branch calls it
  (one-line swap). Pooled particles only.
- Test updated: `test/action-units-defenses-2026-11-18.test.js` (12 x .2 s, cycle 2.7-3.5 s, infantry DPS +25-60 %).
- Verify in Play Mode: a bunker engaging a rifle squad shows an unbroken tracer stream with short pauses; AI still places
  bunkers vs infantry and AT emplacements vs armour (`actionAIWorks` unchanged).

## R31: drones become cheap swarm munitions (done; strike_swarm kept as the heavy swarm)
- New `server/sim/droneSwarm.js` (owned by this lane): `itemCapacity`, `kamikazeDive`, `DRONE_SWARM`.
- `oneway_drone` (`actionDefinitions.js`): one production item = a flight of **5** (`batch`), 225/125 and 15 s per flight
  (45/25 and 3 s a drone; was 125/80 and 18 s for one), capacity 1 a drone (was 2), 30 HP, atk 34, range .32, blast .5,
  `aaVulnerable: 3` (AA weapons do 3x), `kamikaze`. Capacity: I used capacity 1 per drone rather than the plan's .5 to keep
  the capacity sums integer (the HUD reads them as ints); a flight reserves 5.
- Weapon `drone_charge` (`weapons.js`, appended): near-instant projectile, blast .5, vsArmor 1.3, pen 18. `UNIT_WEAPON.oneway_drone`
  changed from 'warhead'.
- `actionCombat.fire`: a kamikaze unit is deleted right after firing its charge (it never fires twice; before, a drone on an
  attack order kept firing warheads forever). `actionProduction`: reservations use `itemCapacity`; `deliver` spawns the
  rest of the flight. `actionAir.strafePath`: a kamikaze flies straight at its target instead of circling it (one line).
  `actionFlight.rotary`: `kamikazeDive` after the cruise climb (one line + import): drones dive from 1.05 to .1 over the last 2.2.
  **Air lane:** these two one-line hooks sit in your files (strafePath top, rotary after `climb`); if R33 changes the cruise
  altitude, update `DRONE_SWARM.cruise`.
- Server swarm = many ordinary units (no group object): a flight is 5 units; no new unit fields, no snapshot change.
- Client: `UnitRenderer.cs` AddAircraft: strike drones weave across their track (per-drone phase, boids-like flutter that eases
  out in the dive); `GameBootstrap.cs` launch: `drone_charge` draws a short streak, the blast is the impact event;
  `Hud.Action.cs` / `Hud.CombatInfo.cs` role lines.
- **strike_swarm decision:** kept as the **heavy swarm**: a reusable, rearming drone group with guided loitering munitions
  (`drone_strike`, vs armour), 335/210. The one-way drone is the expendable mass. No stat change; the HUD now says so.
- Test (not run): `test/rules-feedback-2026-12-18.test.js` (R31: flight of 5, capacity, a drone detonates on a tank).
- Verify in Play Mode: queue one-way drones at the Advanced Systems Lab (5 lift off per item), right-click an enemy tank: they
  weave, dive and explode; an AA vehicle swats them one hit each. The AI does not build them in action mode (H4, AI lane).

## R42: autonomous tank railgun (done)
- `server/sim/weapons.js` (appended): `WEAPONS.railgun` (projectile, flight .04 = instant, no blast, vsArmor 1.4, pen 32) and
  `UNIT_WEAPON.autonomous_tank = 'railgun'` (set after the literal, so the literal line is untouched).
- `actionDefinitions.js` autonomous_tank: atk 100 -> 200, fireCooldown 3.2 -> 5.8 plus `charge: .6` (a 6.4 s cycle: 2x damage,
  2x cooldown, same DPS), HE `blast` and `vsInfantry` removed (AP slug; the twin coax MGs handle infantry).
- `actionCombat.fire`: `def.charge` windup: the first call emits a `charge` event (`f` = seconds) and holds the gun, the call
  after the charge fires; a stale charge restarts. **New unit field `chargeAt`** (added to `UNIT_KEYS` and `makeUnit` at the end
  in `unitShape.js`). One extra event per railgun shot; no snapshot change.
- Client: new `Runtime/Effects/EffectsRenderer.Railgun.cs` (+ .meta): `RailCharge` (sparks drawn into the muzzle, a swelling
  core glow) and `RailgunShot` (instant blue-white beam with halo, lingering drifting ion motes, blue flash, two shock rings,
  a small `Distortion` pulse (quality-tier gated), strike sparks, pooled flash light). `GameBootstrap.cs`: `case "charge"` and a
  `railgun` branch in `launch` (no projectile drawn).
- Tests updated: `test/tank-pass-2026-11-20.test.js` (weapon, no blast, cycle includes the charge),
  `test/action-balance-2026-11-17.test.js` (vsInfantry assertion now tank only).
- Verify in Play Mode: an autonomous tank engaging armour glows blue at the muzzle for ~.6 s, then a blue beam with a
  lingering trail and a ring; about one shot every 6.4 s. The rail-barrel kit is the upgrades lane's (R49).

## R30 + R39: missile truck -> HIMARS-style launcher, rebuilt at true scale (done)
- States: mobile -> deploying (`setup` 6 s, was 5; existing `setupUntil`, flag 1024) -> deployed (`deployed`, flag 512) ->
  packing (`pack` 5 s) -> mobile. A move order to a deployed (or part-deployed) battery starts packing in
  `actionOrders.unitMotion`: it stands still until `packUntil` (part-deployed: packs for the time it had spent deploying).
  `actionCombat` skips a packing battery (no firing, no re-deploying). It never fires while mobile (existing setup rule).
  **New unit field `packUntil`** (UNIT_KEYS / makeUnit, appended). No snapshot change: packing = neither flag + standing
  still, which the client already draws as the pod folding down.
- New weapon `himars` (weapons.js, appended; `UNIT_WEAPON.missile_battery = 'himars'` after the literal): unguided, `arc`
  (so no lead and no line of fire), flies to the point captured at launch (2.2 s + up to .65 s), blast 1.1, `moving: .45`
  (resolveProjectiles: a unit moving when it lands takes 45%), interceptable (`MISSILE_DEFENSE.tactical`), heavy kill,
  missile crater. `missile_battery.antiBuilding = 1.35`. The IFV ATGM keeps the guided 'missile' profile unchanged.
- Client: `EffectsRenderer.Combat.Projectile`: "himars" is a missile flight lofted far higher (arc up to 7.5) with a bigger
  launch flare; no gun muzzle flash (GameBootstrap). `UnitRenderer.Launcher`: raise 5.8 s, stow over 4.8 s when packing.
- R39 model: new `himars_truck` / `himars_pod` in `tools/blender/build_military.py` (6x6, armoured forward-control cab,
  tandem rear bogie, launcher module with turntable and cradle, six-cell box pod; ~7 m long, ~2.4 m wide, ~3 m tall at
  WorldScale.Vehicle). Baked through `build_atlas_vehicles.py RocketTruck` (headless, output to scratch then copied):
  `Resources/Models/RocketTruck*.bytes`, `RocketPod.bytes`, `Textures/UnitAtlas/RocketTruck.png` (metas untouched;
  layers.txt untouched). `se_lod.py` updated to match. Client: `PodHinge`/`PodMuzzle`/`JackSpots` moved to the new
  geometry (the operational stand-in keeps the old ones as `JackSpotsLo`), `LauncherTrack`/`LauncherAxles` used by
  `UnitRenderer.AddVehicle` for the wheels. A headless preview beside the tank and cargo truck confirmed size and the
  raised pod (scratch renders only).
- Merge notes: the air lane drew the AA vehicle at 1.18x via `UnitRenderer.AirDefenseScale`; the HIMARS truck is its own
  model at true scale (no extra scale), but expect small textual overlaps in `UnitRenderer.cs` (AddVehicle wheel lines).
  `build_atlas_vehicles.py` hard-codes ROOT to the main checkout for live runs: always pass output dirs headless.
- Tests updated (not run): `missile-setup-2026-11-19` (6 s set-up, 5 s packing that holds position and fire),
  `action-w3-squads-world` (round weapon 'himars'), new R30 test in `rules-feedback-2026-12-18` (no lead, flight >= 2.2 s).
- Verify in Play Mode: a battery stops, jacks down, pod rises over ~6 s, rockets climb high and come down on the aim point;
  ordering it away makes it fold for ~5 s before it drives; a moving tank usually escapes, a building takes heavy damage.

## R29: indirect-fire animations and ballistic paths (done, client only)
- `EffectsRenderer.Combat.Projectile`: mortar and howitzer rounds already flew a parabola (FlightPosition); the apex now
  scales with range and is far higher: mortar `min(5, .4 + .6 d)` (a steep high-angle lob, was `min(3.4, .27 d)`),
  howitzer `min(4.4, .3 + .36 d)`. Flight times are the server's (unchanged).
- `EffectsRenderer.Shells.ShellTravel`: with the camera pulled out (ViewDistance 25 -> 95) the shell is drawn up to 2.4x
  larger, gets a faint additive fuze-tracer glow and a longer, denser smoke line, so arcs read at long zoom.
- New `EffectsRenderer.GunDustRing`: flash (straight up from a mortar tube, forward from a gun), muzzle gas and a ring of
  ground dust (thrown forward by a gun). `GameBootstrap` launch: called for unit-fired mortar / howitzer / atgun shots.
- Incoming whistle: new `AudioSynth.ShellWhistle` (synthesized falling tone + air noise, ~1.3 s; a recording named
  whistle_01/02 would replace it, `RecordedAudio` "whistle"); `GameBootstrap` schedules it at the impact point to end at the
  impact for mortar / howitzer rounds with flights over 1.4 s (priority 0: never steals a voice; rate-limited by name).
- Recoil: the existing curves (`UnitRenderer.Recoil.cs`: field gun run-back, SP-gun barrel stroke and hull kick) already
  cover the guns; no new per-unit state. Not done: a separate mortar-tube recoil / crew reload loop beyond the existing
  crew poses (would need new rig work in `UnitRenderer.Emit.cs`; left for the polish/art lanes if wanted).
- Performance: one extra short additive particle per shell per frame only when zoomed out; the dust ring is 7-9 particles
  per shot; no allocations (the whistle clips are built once at audio load).
- Verify in Play Mode: mortar bombs climb steeply and drop almost vertically; SP artillery shells arc high over long
  range; zoomed out the arcs stay visible as glowing dots with smoke lines; each shot puffs a dust ring; a whistle rises
  just before each impact near the camera.

## Release notes
### Gameplay
- The missile truck is now a HIMARS-style launcher: it takes 6 s to set up and 5 s to pack up, and its rockets fly a high arc to where the target stood at launch. Deadly against buildings and dug-in guns; moving vehicles can drive out from under it.
- Trenches can no longer be destroyed. Shelling, bombs and even nuclear strikes still hurt the troops inside, but the
  works themselves stay put for the rest of the match.
- Nuclear missiles cost 50% more (2160 materials, 1710 energy) and hit much harder over a wider area: one leaves a headquarters burning on a sliver of health, two leave nothing of even a fully upgraded base.
- Outside Blight matches, nuclear strikes now hurt your own and allied troops and buildings too. The targeting circle pulses and warns you when friendly forces are inside the blast.
- Engineers no longer count towards your troop limit.
- Energy Generators now make 110 energy a minute (was 65) and headquarters 20 (was 12). To balance it, every city you hold makes the next one 50% more expensive to establish.
### Visuals
- Mortars and artillery fire on true high arcs that grow with range, stay visible as glowing rounds with smoke trails when zoomed out, kick up a ring of dust as they fire, and whistle in before they land.
- The missile launcher truck has a new model at the same scale as the other vehicles: a six-wheeled armoured truck whose boxed rocket pod rises on its cradle while stabiliser jacks come down.
