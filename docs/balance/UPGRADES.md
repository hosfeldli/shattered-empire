# Upgrades: four lines per unit, three levels per line (R49, R47; 2026-12-18)

Source: the user's note "Standardize the upgrade system, each building should have 4 units with 4 upgrades and then each
upgrade should have 3 levels that all make an actual difference in the function" and "Take the rocket launcher upgrade
away from the rifle-man, give them grenades", with the 2026-12-18 follow-up that a rifle upgrade adds flame troopers to
the squad and the Flame Squad stops being its own unit. Plan: `docs/feedback/2026-12-18/PLAN.md` Workstream E and R47.
The design below was approved on 2026-12-18 and is what the server runs: the tables are generated from
`server/sim/baseMenuDefs.js` (`UNIT_UPGRADE_LINES`), so the numbers here are the live ones.

## Rules

- **Every production building trains four units, and every unit has four upgrade lines of three levels.** A line is
  bought per building, one level at a time, and applies to every unit that building trains from then on, and to the
  living units it already made (they are restamped when the level completes).
- **Every level changes how the unit works**, never only a percentage: a new ability (flame troopers, grenades, an aimed
  shot, satchel charges, a missile, a SAM, smoke, a sprint, camouflage, self-repair, a repair or resupply aura), a new
  range band, an ammunition type (damage against one target class: infantry, armour, structures, aircraft, drones),
  armour against one weapon class (small arms, anti-tank, rockets, blast, anti-aircraft, flame), sight or detection,
  speed in one terrain (forest, hills, marsh), set-up time, or rate of fire. Where a level also raises a number, it does
  so alongside a new effect or a new threshold.
- **One research project per building at a time** (unchanged). The building's production keeps running beside it.
- **Era:** level n needs Era n, and never less than the unit's own tier (a Tier III unit's lines all need Era III).
  The engineers' levels also need a base of that tier.
- **Price:** from the unit's own cost: level I 0.5x, level II 0.85x, level III 1.3x (minimum 30 materials), times the
  line's weight (Flamethrowers 1.45, every engineer line 2). **Time:** 18 / 26 / 34 s. A full line costs about 2.65x
  the unit; all four lines about 10.6x.

## Rosters (`ACTION_BUILDINGS[*].trains`)

| Building | Units | Fix |
|---|---|---|
| Barracks | Rifle Squad, Anti-Armor Squad, Mortar Team, Special Forces | Was five with the Flame Squad. R47 folds it into the rifle squad's Flamethrowers line, so four. |
| Vehicle Works | Armored Car, Infantry Carrier (`mech_infantry`), Infantry Fighting Vehicle (`exo_infantry`), Tank | Four already. |
| Heavy Weapons | Field Gun, SP Artillery, Mobile Air Defense, Repair Drone Team | Four already. |
| Airfield | Helicopter, Warthog (`fighter`), Fighter Jet (`jet_fighter`), Strike Bomber | 2026-12-19: the Recon Drone moved to the Advanced Lab and the Fighter Jet took its place. Four. |
| Advanced Lab | One-way Drone, Recon Drone, Autonomous Tank, Missile Battery | 2026-12-19: the Strike Drone Swarm was removed (one-way drones swarm instead) and the Recon Drone moved here from the airfield. Four. |
| Headquarters | Militia, Scout Buggy, Technical (all three also at outposts: militia from tier 1, buggies and technicals from tier 2), the base's engineers (automatic, not trained) | **Proposal, implemented:** the headquarters' grid has four unit rows: Militia, Scout Buggy, Technical (added 2026-12-19, see below) and Engineers, then the Centre Turret's row (the centre turret on the right, the perimeter on the left). The engineers' three old upgrades (Armoured Vests, Utility Car, Power Tools) become four engineer lines (2026-12-19, the user's decision: the Utility Car line was removed, engineers never drive; Field Fortification replaces it) of three levels, bought at the headquarters like any unit line (`unitUpgrade { unit: 'engineer', line }`) and applied to that base's engineers. The centre turret is a structure, not a unit: it keeps its own three levels (High-Explosive Shells, Airburst Fuze, Heavy Gun) in its own row below the units. Units trained at an outpost use the outpost's own lines. The fourth trainable HQ unit proposed here, a cheap "technical" pickup, was approved and added on 2026-12-19 (its lines are below). |

## Data model

- `ACTION_UNITS[unit].upgrades = [line x4]`, each `{ key, name, desc, kit, tiers: [3 x { tier, cost, time, d, ...mechanics }] }`
  (`d` is the player-facing text). Built in `actionDefinitions.js` from `baseMenuDefs.UNIT_UPGRADE_LINES` after the
  balance patches, so prices follow the final unit costs.
- A building's levels: `b.ug[unit] = [l0, l1, l2, l3]`. An older save's `b.ug[unit] = n` reads as `[n, 0, 0, 0]`
  (`ugOf`); `persist.js` rewrites them on load and restamps every unit. Research: `b.upg = { kind: 'unit', key, level,
  left, total, line }`; the snapshot's `rs` gains the line as a fifth element.
- Command: `unitUpgrade { id, unit, line }` (line 0-3; a missing line is 0). `engineerUpgrade { site }` is kept for
  old clients and buys engineer line 0.
- A unit's `u.mods` is the merge of its four lines at their levels (`actionUnitUpgrades.lineMods`): numbers multiply
  (rof, hp, speed, fuel, setup, minRange, supp, suppOut, blast, build), add (range, vision, extra), or take the larger;
  `res` / `vs` / `terr` multiply per class; secondary weapons and passives are objects. `mods.kit` is the kit word the
  client draws (unit record extra[7]): the lines' kit bits, bits 24-25 the highest level owned, bits 2-3 the rifle
  squad's flame troopers. The word stays under 2^26, so the binary snapshot keeps four varint bytes for it.

## Mechanics and their hooks (`server/sim/actionUnitUpgrades.js`)

| Mechanic | Hook | Where it is read |
|---|---|---|
| `range`, `minRange`, `setup` | `rangeBonus`, `minRangeMul`, `setupMul` | `actionCombat` attackRange / acquire / hitChance / stanceStep / set-up |
| `vision`, `detect`, `camo` | `visionBonus`, `detectRadius`, `concealed` | `actionGame.sees` / revealSource |
| `rof` (+ the support truck's `resupply`) | `rofMul(actor, game)` | `actionCombat.fire`, the flame troopers |
| `extra`, `blast`, `shell` | `salvoExtra`, `blastRadius` | `actionCombat.fire` / bombard |
| `vs`, `camo.ambush` | `fireMul` | `actionCombat.fire` |
| `flame`, `grenade`, `charge`, `atgm` (lines), `pierce` | `afterFire` | after the main weapon fires |
| `res`, `dig`, `reactive` (+ `tandem` on the shooter), `flares` | `incoming(game, target, source, weapon, blast)` | `actionCombat.damageActionTarget` |
| `supp`, `suppOut`, `dig.supp` | `suppressMul` | squad suppression |
| `smoke` | `afterHit` | after a hit |
| `terr`, `sprint`, `speed` | `speedMul` | `actionOrders` ground pace |
| `crew` | `squadFirepower` | `actionUpgrades` (team weapons) |
| `fuel` | `maxFuel` | `actionAir` |
| `coax` (carrier ports) | `coaxStep(game, u, u.mods)` | `actionCombat` |
| `regen`, `aura`, `resupply`, `rocket` (aircraft), `snipe`, `sam`, stillness for `camo` / `dig` | `upgradeStep` (every 3 ticks) | `actionBases.productionStep` |

New unit fields (in `UNIT_KEYS`): `grenadeReady`, `reactiveReady`, `flareReady` (they were used before but missing from
the shape list), `flameReady`, `snipeReady`, `samReady`, `haltAt` (halted since, for entrenching), `resupUntil`,
`resupRof`. The scanning secondaries (aimed shot, SAM, aircraft rockets) query only while ready and on a staggered
tick, so they cost nothing between shots.

## R47: the rifle squad's Flamethrowers and Grenades

- The rocket line is gone. **Flamethrowers I-III** give 1 / 2 / 3 of the twelve men a flamethrower on their back as
  well as their rifle. They fire the existing `flamer` weapon (hitscan, the `flames.js` cone, burning ground against the
  Blight) on their own cooldown (`u.flameReady`, 1.7 s), from `afterFire` whenever the squad's target is within the
  flame reach (1.9 / 2.1 / 2.4); the burn time is 6 / 7 / 9 s. A volley is one old Flame Squad man's fire
  (16 x 1.65 / 6 = 4.4) per trooper still standing, plus 60% of it on up to six others in the cone. The event is an
  ordinary `fire` with `w` = the flamer and `fl` = the troopers firing.
- **flame2 (2026-12-20, user: "make sure the troops can also shoot as usual"): the flamer is an extra weapon.** Until
  then `fireMul` scaled the rifle volley by (12 - troopers) / 12, so a squad with the line fired 8-25% fewer rifle
  rounds and read on screen as a flame-only squad. Now the whole squad keeps its rifle volley at full strength and the
  flame troopers fire the flamer on top when a target is in reach. Rebalance: the line's price weight goes from 1.3 to
  1.45 (40 / 70 / 110 materials becomes 45 / 80 / 125).

  | Rifle squad (atk 10 / 1.8 s = 5.6 DPS, range 2.79) | Before (rifles scaled down) | After (additive) | Change |
  |---|---|---|---|
  | Flamethrowers I, target in flame reach | 5.1 rifle + 2.6 flame = 7.7 DPS | 5.6 + 2.6 = 8.2 DPS | +6% |
  | Flamethrowers II | 4.6 + 5.2 = 9.8 DPS | 5.6 + 5.2 = 10.7 DPS | +9% |
  | Flamethrowers III | 4.2 + 7.8 = 11.9 DPS | 5.6 + 7.8 = 13.3 DPS | +12% |
  | Flamethrowers III, target beyond 2.4 (rifles only) | 4.2 DPS | 5.6 DPS (the plain squad's) | +33%, back to an un-upgraded squad |
  | Price I / II / III | 40 / 70 / 110 | 45 / 80 / 125 | +12-14% |

  Close-range damage per material stays about level (+6-12% damage for +12-14% price); the cone's splash (60% on up to
  six more targets) and the burning ground are unchanged, so the Blight area denial per squad is as before. The line no
  longer makes the squad worse at range than an un-upgraded one, which was the visible bug.
- **Grenades I-III**: one / two / three frag grenades a throw (16-18 damage each, blast 0.45 / 0.5 / 0.6, reach
  1.7 / 1.9 / 2.1, every 9 / 8 / 6 s). Level I throws at infantry only; from level II they are also thrown at
  structures (bunkers, garrisons) and into trenches (grenades already ignore the trench's suppression protection).
- The Flame Squad unit is deleted everywhere: definitions, `SQUAD_MEN`, `SQUAD_HP_PER_MAN`, `UNIT_WEAPON`, its
  Fireproof Suits line, the barracks roster, the AI's Blight preference (now a rifle-squad quota; the AI buys the
  Flamethrowers line first against the Blight), the client roster, icons and texts. A saved Flame Squad loads as a
  rifle squad with Flamethrowers II.

### Blight balance impact (for `docs/balance/BLIGHT_HORDE.md`)

- Old: a Flame Squad (90/20, Tier I, six flamers, 72 HP) put out 26.4 flame damage a volley (15.5 DPS) for 90
  materials, and every volley lit the ground.
- New: a rifle squad (65, 108 HP, rifles) with Flamethrowers III fires 13.2 flame damage a volley (7.8 DPS), half the
  old squad, plus the whole squad's rifles (flame2: all twelve men; before 2026-12-20 nine). Flame DPS per material falls about 30%, but each squad keeps rifle fire and more
  health, and the whole barracks gets it at once.
- **Area denial is unchanged per squad**: the ground is lit once per volley, whatever the number of troopers, and the
  per-hit kill cap against packs (`packKills` 6) is per volley. So a single trooper (level I, 45 materials, 18 s at
  the barracks) already holds a gap with burning ground; the levels add damage, reach and burn time.
- Cost of entry: 45 + 80 + 125 materials (flame2; was 40 + 70 + 110) and 78 s of barracks research for level III, versus no research before. In
  the first waves a player should buy Flamethrowers I at once (18 s), which the AI does when the Blight is in the match.
- To verify in the final pass: the Blight sims (`tools/blight-sim` or the horde tests) at waves 1-10 with rifle squads
  plus Flamethrowers I-II against the old Flame Squad baseline; if the early waves break through, lower level I to
  30 materials or let level I give two troopers.

## Role reworks by other lanes (designed around the new roles)

- **One-way drone (R31, rules lane):** a cheap swarm munition, very weak to AA. Its lines strengthen the warhead
  (blast, shaped charge, thermobaric), cut AA damage (terrain-hugging flight), extend reach and sight (seeker head) and
  endurance. Prices follow its new cost automatically if the rules lane sets the cost before `d.upgrades` is built
  (the loop runs after the balance patches in `actionDefinitions.js`); if it is patched later, re-run that loop.
- **Missile battery (R30, rules lane: HIMARS deploy states):** Quick Deploy multiplies the set-up time
  (`setupMul(u)`): the rules lane's new deploying / packing durations should read it. Precision guidance shrinks the dead
  zone (`minRangeMul`). Extra Salvo, Warheads and Launcher Camouflage are independent of the state machine.
- **Autonomous tank (R42, railgun):** Capacitor Banks (rate of fire), Rail Penetrator (over-penetration onto the unit
  behind, defeats reactive tiles), Self-Maintenance and Active Protection fit the slower, harder-hitting railgun.
- **Aircraft (air lane, Strike / Attack / Patrol):** the lines are endurance, flares (R50 emits the `flare` event from
  `incoming`), armour against anti-aircraft fire and extra weapons (ATGM rails, hardpoint rockets, a strike kit), so
  they work under any order model.
- **Entrenching tools (R51, fieldworks lane):** the rifle squad's Entrenching Tools and the militia's drills read
  `dug(game, u)` (halted for `dig.delay` seconds); R51's passive dig-in can use `u.mods.dig.delay` as its timer.

## AI (`actionAIUpgrades.js`)

For each unit type it fields three or more of, at the building that made most of them, the AI scores every line by the
counters it needs (`needs`: the share of infantry, armour, aircraft and structures among the enemy units it has seen;
the threats to its own units: small arms, anti-tank weapons, artillery, air defence; hidden units; the Blight, which
weights flame and area fire highest) and buys the next level of the best line (a line already started counts 25% more
per level, so it finishes lines). Engineers: vests, then power tools, then field fortification, then smocks, up to the base's tier.

# The lines

Generated from the live definitions (costs are materials/energy; "Mechanics" lists the keys of level III).

## Barracks

### Rifle Squad (`rifle_squad`, Tier 1, 65)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Flamethrowers** (flame) | One flame trooper joins the squad (reach 1.9, the ground burns 6 s). | Two flame troopers; reach 2.1, burning 7 s. | Three flame troopers; reach 2.4, burning 9 s. | 45 · 80 · 125 | flame{men,reach,burn} |
| 2 | **Grenades** (grenades) | One grenade every 9 s at infantry within 1.7 (blast 0.45). | Two grenades a throw, also into bunkers, garrisons and trenches; every 8 s. | Three grenades a throw, blast 0.6, every 6 s. | 35 · 55 · 85 | grenade{damage,cooldown,radius,reach,n,cover} |
| 3 | **Entrenching Tools** (dig) | Shell scrapes after 10 s halted: blast damage x0.75. | Sandbagged scrapes after 7 s: blast x0.7 and small arms x0.85. | Foxholes after 4 s: blast x0.6, small arms x0.8, suppression x0.6. | 35 · 55 · 85 | dig{delay,blast,small,supp} |
| 4 | **Marksman** (optics) | The squad reaches 0.35 further. | Aimed shot: every 10 s he drops one man up to 1.2 beyond rifle range. | Scope and spotter: +0.6 reach, +0.8 sight, an aimed shot every 7 s. | 35 · 55 · 85 | range, vision, snipe{damage,cooldown,reach} (MANPADS tried 2026-12-22, retired 2026-12-23) |

### Anti-Armor Squad (`anti_armor`, Tier 1, 110/30)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Ghillie Camouflage** (camo) | Hidden after 5 s still and silent. | Hidden after 4 s; its first shot from hiding hits x1.25. | Shoot and vanish: hidden again 2 s after firing; ambush x1.35. | 55/15 · 95/25 · 145/40 | camo{delay,ambush} |
| 2 | **Tandem Warheads** (ammo) | A precursor charge: its hits ignore reactive armour tiles. | Top-attack mode: strikes the thin roof, x1.15 against armour. | Dual-purpose HEAT-frag: also x1.6 against infantry. | 55/15 · 95/25 · 145/40 | tandem vs{armour,inf} |
| 3 | **Thermal Sights** (optics) | Long-range sight: +0.3 reach. | Thermal imaging: +0.8 sight, detects hidden units within 2.5. | Laser rangefinder: +0.55 reach, detection 3. | 55/15 · 95/25 · 145/40 | range vision detect |
| 4 | **Spare Launchers** (rockets) | Full rate of fire down to two men (was three). | Reload drills: reload x0.85. | Every man carries a launcher: full rate to the last man, reload x0.75. | 55/15 · 95/25 · 145/40 | crew rof |

### Mortar Team (`mortar_team`, Tier 1, 150/45)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Heavy Bombs** (ammo) | Blast x1.2. | Pinning barrage: blast x1.25 and suppression x1.6 on every squad caught. | Delay fuzes: blast x1.4 and x1.35 against structures. | 75/25 · 130/40 · 195/60 | blast suppOut vs{bldg} |
| 2 | **Quick Setup** (not drawn) | Sets up in 60% of the time. | Sets up in 40%; reload x0.9. | Fires a second after halting; reload x0.8. | 75/25 · 130/40 · 195/60 | setup rof |
| 3 | **Forward Observer** (not drawn) | +1 sight. | Called fire: +1 reach. | Rangefinder: +1.8 reach, detects hidden units within 3. | 75/25 · 130/40 · 195/60 | vision range detect |
| 4 | **Dispersed Crew** (not drawn) | Blast damage x0.7. | Stays on the tube under fire: suppression x0.6. | One man works the tube at full rate; blast x0.6. | 75/25 · 130/40 · 195/60 | res{blast} supp crew |

### Special Forces (`special_forces`, Tier 2, 125/40)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Body Armour** (armour) | Small arms x0.8, suppression x0.6. | Fire-retardant suits: small arms x0.7, flame x0.6, suppression x0.45. | Blast inserts: small arms x0.6, flame x0.5, blast x0.75, suppression x0.3. | 65/20 · 105/35 · 165/50 | res{small,flame,blast} supp |
| 2 | **Demolition Charges** (grenades) | A satchel charge against a structure within 1.1, every 20 s. | Also against vehicles; every 16 s. | Shaped charges: 110 damage, reach 1.3, every 12 s. | 65/20 · 105/35 · 165/50 | charge{damage,cooldown,reach,armour} |
| 3 | **Silenced Weapons** (camo) | Hidden after 4 s still and silent. | Suppressors: firing no longer ends Infiltrate. | Hidden after 3 s; first shot from hiding x1.4. | 65/20 · 105/35 · 165/50 | camo{delay,ambush} silent |
| 4 | **Night Vision** (optics) | +1 sight. | Detects hidden units within 3. | Night optics: +0.4 reach, detection 3.5. | 65/20 · 105/35 · 165/50 | vision detect range |

## Vehicle Works

### Armored Car (`armored_car`, Tier 2, 110/25)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Smoke Launchers** (smoke) | Fires a smoke screen when below 70% health (every 45 s). | Fires at the first hit (below 90%), every 35 s. | A wide screen over the hexes around it, every 25 s. | 55/15 · 95/20 · 145/35 | smoke{cooldown,seconds,wide,at} |
| 2 | **Off-road Tyres** (not drawn) | Forest pace x1.3. | Hills pace x1.3 as well. | Run-flats: marsh pace x1.5. | 55/15 · 95/20 · 145/35 | terr{forest,hills,marsh} |
| 3 | **Heavy Machine Gun** (not drawn) | Armour-piercing rounds: x1.6 against vehicles. | AA mount: x2 against helicopters and drones. | Heavy barrel: +0.4 reach. | 55/15 · 95/20 · 145/35 | vs{armour,air} range |
| 4 | **Recon Suite** (mast) | +1 sight. | Detects hidden units within 3. | Hides once parked 5 s; detection 3.5. | 55/15 · 95/20 · 145/35 | vision detect camo{delay} |

### Mechanized Infantry (`mech_infantry`, Tier 2, 165/50)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Turbo Diesel** (exhaust) | Sprint x1.35 for 6 s (every 24 s). | Sprint x1.45 for 8 s (every 18 s). | Sprint x1.5 (every 14 s); forest pace x1.3. | 85/25 · 140/45 · 215/65 | sprint{mult,seconds,cooldown} terr{forest} |
| 2 | **Slat Armour** (slat) | Bar armour: rockets, launchers and missiles x0.7. | Side skirts: small arms x0.6. | Roof plates: blast x0.7; rockets x0.6. | 85/25 · 140/45 · 215/65 | res{rocket,small,blast} |
| 3 | **Autocannon Ammunition** (ammo) | APDS: x1.3 against vehicles. | HE-frag belt: x1.25 against infantry. | Programmable airburst: x2 against helicopters and drones. | 85/25 · 140/45 · 215/65 | vs{armour,inf,air} |
| 4 | **Firing Ports** (not drawn) | A machine gun through the ports at infantry within 2. | Every port manned: heavier fire out to 2.2. | An automatic grenade launcher on the hatch. | 85/25 · 140/45 · 215/65 | coax{atk,range,cooldown} grenade{damage,cooldown,radius,reach,n,cover} |

### Infantry Fighting Vehicle (`exo_infantry`, Tier 2, 235/85)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Field Repair Kit** (tools) | Repairs 1%/s after 6 s out of combat. | Repairs 1.5%/s after 3 s out of combat. | Keeps repairing under fire, at a third of the rate. | 120/45 · 200/70 · 305/110 | regen{rate,wait,combat} |
| 2 | **Missile Upgrades** (atgm) | Quick reload: a missile every 5 s. | Tandem warhead (defeats reactive armour), reach 4.0. | Twin launcher: a missile every 4 s, reach 4.4. | 120/45 · 200/70 · 305/110 | atgm{damage,cooldown,range} tandem |
| 3 | **Thermal Sights** (optics) | +1 sight. | Detects hidden units within 3. | Fire control: +0.4 reach. | 120/45 · 200/70 · 305/110 | vision detect range |
| 4 | **Spaced Armour** (slat) | Rockets, launchers and missiles x0.8. | Anti-tank rounds x0.85 as well. | Roof plates: blast x0.7. | 120/45 · 200/70 · 305/110 | res{rocket,at,blast} |

### Main Battle Tank (`tank`, Tier 2, 295/100)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Reactive Armour** (reactive) | Side tiles: the next anti-armour hit x0.5; a fresh tile every 14 s. | Turret cheeks: x0.4, every 11 s. | Full coverage: x0.3, every 8 s. | 150/50 · 250/85 · 385/130 | reactive{cut,cooldown} |
| 2 | **Tank Ammunition** (ammo) | APFSDS: x1.2 against armour and it defeats reactive tiles. | HE-frag: blast x1.25, x1.2 against infantry. | Gun-launched missile: an anti-armour missile out to 4.4 every 14 s. | 150/50 · 250/85 · 385/130 | vs{armour,inf} tandem blast atgm{damage,cooldown,range} |
| 3 | **Smoke Dischargers** (smoke) | Smoke when below 70% health (every 40 s). | A wide screen, every 30 s. | Fires at the first hit (below 85%), every 22 s. | 150/50 · 250/85 · 385/130 | smoke{cooldown,seconds,wide,at} |
| 4 | **Hunter-Killer Sights** (optics) | +1 sight. | Stabilised sight: +0.3 reach. | Independent commander sight: reload x0.85 (the next target is already laid). | 150/50 · 250/85 · 385/130 | vision range rof |

## Heavy Weapons

### Field Gun (`field_gun`, Tier 2, 170/60)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Camouflage Nets** (camo) | Hidden after 5 s still and silent. | Hidden after 4 s; first shot from hiding x1.25. | Hidden again 2.5 s after firing; ambush x1.4. | 85/30 · 145/50 · 220/80 | camo{delay,ambush} |
| 2 | **Gun Drill** (not drawn) | Sets up in 60% of the time. | Sets up in 40%; hills pace x1.3. | Sets up in 25%; forest pace x1.25. | 85/30 · 145/50 · 220/80 | setup terr{hills,forest} |
| 3 | **Gun Ammunition** (ammo) | APDS: x1.2 against armour. | HE shells: a 0.3 blast, x1.5 against infantry. | Sabot and a long barrel: defeats reactive tiles, +0.4 reach. | 85/30 · 145/50 · 220/80 | vs{armour,inf} shell tandem range |
| 4 | **Gun Shield** (not drawn) | Small arms x0.7. | Blast x0.8 as well. | Sloped plate: anti-tank rounds x0.85. | 85/30 · 145/50 · 220/80 | res{small,blast,at} |

### Self-Propelled Gun (`sp_artillery`, Tier 2, 250/115)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Airburst Shells** (ammo) | Blast x1.2, suppression x1.5. | Fragmentation: blast x1.35, x1.15 against infantry. | Blast x1.5, suppression x2. | 125/60 · 215/100 · 325/150 | blast suppOut vs{inf} |
| 2 | **Autoloader** (not drawn) | Reload x0.85. | MRSI: a second shell in every salvo. | Reload x0.75, two shells a salvo. | 125/60 · 215/100 · 325/150 | rof extra |
| 3 | **Rocket-Assisted Shells** (not drawn) | +1 reach. | +2 reach. | +3 reach. | 125/60 · 215/100 · 325/150 | range |
| 4 | **Shoot and Scoot** (not drawn) | Sprint x1.4 for 5 s when ordered to move (every 20 s). | Counter-battery protection: blast x0.75. | Hidden after 5 s still and silent. | 125/60 · 215/100 · 325/150 | sprint{mult,seconds,cooldown} res{blast} camo{delay} |

### Air Defense Vehicle (`air_defense`, Tier 2, 180/95)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Search Radar** (mast) | Detects hidden units within 3.5; +0.5 sight. | Detection 4.5; +0.5 reach. | Detection 5.5; +0.8 reach. | 90/50 · 155/80 · 235/125 | detect vision range |
| 2 | **Proximity Fuzes** (not drawn) | x1.2 against aircraft. | Swarm fuze: x1.6 against drones and swarms. | Reload x0.8. | 90/50 · 155/80 · 235/125 | vs{air,drone} rof |
| 3 | **SAM Launcher** (atgm) | A guided missile at aircraft within 5 (13 damage; was 40 before the 2026-12-19 AA cut), every 12 s. | 18 damage, every 10 s. | 23 damage, reach 6, every 9 s. | 90/50 · 155/80 · 235/125 | sam{damage,cooldown,range} |
| 4 | **Ground Mode** (not drawn) | HE ground shells: x1.4 against infantry. | Armoured cab: small arms x0.7. | Smoke when below 70% health (every 35 s). | 90/50 · 155/80 · 235/125 | vs{inf} res{small} smoke{cooldown,seconds,wide,at} |

### Repair Drone Team (`repair_drone_team`, Tier 2, 140/35)

2026-12-23: replaced the Support Truck (server/sim/repairDrones.js). The lines keep the truck's order, so a save's truck levels carry over line for line.

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Fast Welder** (tools) | Repairs x1.35 (6.75/s). | Repairs x1.7 (8.5/s). | Field medic kit: also treats infantry squads (the wounded return). | 70/20 · 120/30 · 180/45 | weld{rate,men} |
| 2 | **Drone Bay** (pods) | A second drone. | Relaunch after 15 s (was 25). | A third drone. | 70/20 · 120/30 · 180/45 | bay{drones,relaunch} |
| 3 | **Hardened Rotors** (armour) | Drone health x1.5. | Health x2; small arms x0.6. | Health x2.5; small arms x0.5, anti-air x0.7. | 70/20 · 120/30 · 180/45 | rotors{hp,res} |
| 4 | **Long-Range Link** (mast) | Leash 8 (was 6). | Leash 10; vision +1.5. | Leash 12; the camera feed detects hidden units within 3 of the team. | 70/20 · 120/30 · 180/45 | leash vision detect |

## Airfield

### Attack Helicopter (`helicopter`, Tier 2, 280/130)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Flares** (flares) | Decoys a hit every 18 s. | Every 14 s. | Every 10 s; exhaust suppressors: anti-aircraft x0.85. | 140/65 · 240/110 · 365/170 | flares{cooldown} res{air} |
| 2 | **Anti-tank Missiles** (atgm) | A missile at armour within 3.4 every 12 s. | 70 damage, reach 3.8, every 10 s. | 85 damage, reach 4.2, every 8 s. | 140/65 · 240/110 · 365/170 | atgm{damage,cooldown,range} |
| 3 | **Armoured Tub** (not drawn) | Small arms x0.6. | Anti-aircraft x0.85; small arms x0.5. | Self-sealing tanks: repairs 0.8%/s after 8 s out of combat. | 140/65 · 240/110 · 365/170 | res{small,air} regen{rate,wait,combat} |
| 4 | **Extended Tanks** (not drawn) | Endurance x1.3. | Mast sight: +1.5 sight. | Endurance x1.5; reload x0.85. | 140/65 · 240/110 · 365/170 | fuel vision rof |

### Warthog (`fighter`, Tier 2, 315/160)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Hardpoint Rockets** (hardpoints) | A rocket at armour within 2.4 every 10 s. | 55 damage, every 9 s. | 70 damage, every 8 s. | 160/80 · 270/135 · 410/210 | rocket{damage,cooldown,range} |
| 2 | **Flares** (flares) | Decoys a hit every 20 s. | Every 15 s. | Every 11 s. | 160/80 · 270/135 · 410/210 | flares{cooldown} |
| 3 | **Titanium Tub** (not drawn) | Anti-aircraft x0.85. | Small arms x0.5 as well. | Anti-aircraft x0.7. | 160/80 · 270/135 · 410/210 | res{air,small} |
| 4 | **Drop Tanks** (not drawn) | Endurance x1.25. | Endurance x1.5. | Endurance x1.75; cannon reload x0.85. | 160/80 · 270/135 · 410/210 | fuel rof |

### Fighter Jet (`jet_fighter`, Tier 2, 340/180; added 2026-12-19)

The airfield's air-superiority fighter. It carries six air-to-air missiles (`aam`) a sortie, then flies home to rearm and refuel like every jet. It hunts aircraft and drones, escorts strikes on patrol, and can shoot down incoming missiles. Its missiles are weak against ground targets.

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Long-Range Missiles** (not drawn) | +0.5 reach. | +1 reach. | +1.5 reach; x1.15 against aircraft. | 170/90 · 290/155 · 440/235 | range vs{air} |
| 2 | **Missile Racks** (hardpoints) | Two more missiles a sortie (8). | Four more (10). | Six more (12); reload x0.85. | 170/90 · 290/155 · 440/235 | racks rof |
| 3 | **Afterburner** (not drawn) | Speed x1.1. | Speed x1.18; endurance x1.2. | Speed x1.25; endurance x1.35. | 170/90 · 290/155 · 440/235 | speed fuel |
| 4 | **Flares** (flares) | Decoys a hit every 18 s. | Every 14 s. | Every 10 s; anti-aircraft x0.85. | 170/90 · 290/155 · 440/235 | flares{cooldown} res{air} |

### Tactical Bomber (`bomber`, Tier 3, 470/250)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Flares** (flares) | Decoys a hit every 20 s. | Every 16 s. | Every 12 s. | 235/125 · 400/215 · 610/325 | flares{cooldown} |
| 2 | **Heavy Bombs** (not drawn) | Blast x1.2. | Bunker busters: x1.3 against structures. | Blast x1.4; x1.5 against structures. | 235/125 · 400/215 · 610/325 | blast vs{bldg} |
| 3 | **Extended Bomb Bay** (not drawn) | One more bomb a release. | Faster release: reload x0.9. | Two more bombs a release. | 235/125 · 400/215 · 610/325 | extra rof |
| 4 | **ECM Suite** (not drawn) | Anti-aircraft x0.85. | Anti-aircraft x0.75; endurance x1.2. | Anti-aircraft x0.65; endurance x1.3. | 235/125 · 400/215 · 610/325 | res{air} fuel |

## Advanced Lab

### One-Way Strike Drone (`oneway_drone`, Tier 3, 125/80)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Warhead** (ammo) | Blast x1.2. | Shaped charge: x1.25 against armour. | Thermobaric: blast x1.4, x1.3 against structures. | 65/40 · 105/70 · 165/105 | blast vs{armour,bldg} |
| 2 | **Terrain-Hugging Flight** (not drawn) | Anti-aircraft x0.8. | Anti-aircraft x0.65. | Anti-aircraft x0.5; decoy flares every 20 s. | 65/40 · 105/70 · 165/105 | res{air} flares{cooldown} |
| 3 | **Seeker Head** (not drawn) | Homes in from 0.5 further. | Thermal seeker: +1.5 sight. | Detects hidden units within 3; +0.8 reach. | 65/40 · 105/70 · 165/105 | range vision detect |
| 4 | **Reinforced Airframe** (not drawn; was Fuel Cells until 2026-12-23) | +25% health. | +50% health. | +75% health; small arms x0.7. | 65/40 · 105/70 · 165/105 | hp, res |

### Recon Drone (`recon_drone`, Tier 3, 115/65; Advanced Lab since 2026-12-19)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Thermal Camera** (mast) | Detects hidden units within 4. | Detection 5. | Detection 6. | 60/35 · 100/55 · 150/85 | detect vision |
| 2 | **Low-Observable Airframe** (not drawn) | Anti-aircraft x0.75. | Decoy flares every 20 s. | Anti-aircraft x0.5; flares every 14 s. | 60/35 · 100/55 · 150/85 | res{air} flares{cooldown} |
| 3 | **Endurance** (not drawn) | Endurance x1.4. | Endurance x1.8. | Endurance x2.2; +1 sight. | 60/35 · 100/55 · 150/85 | fuel vision |
| 4 | **Strike Kit** (not drawn) | A missile at armour within 2 every 14 s. | 35 damage, every 12 s. | 45 damage, every 10 s. | 60/35 · 100/55 · 150/85 | rocket{damage,cooldown,range} |

### Autonomous Tank (`autonomous_tank`, Tier 3, 425/190)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Self-Maintenance** (tools) | Repairs 0.8%/s after 6 s out of combat. | 1.2%/s after 4 s. | Keeps repairing under fire, at a third of the rate. | 215/95 · 360/160 · 555/245 | regen{rate,wait,combat} |
| 2 | **Capacitor Banks** (not drawn) | Reload x0.85. | Reload x0.75. | Reload x0.65. | 215/95 · 360/160 · 555/245 | rof |
| 3 | **Rail Penetrator** (not drawn) | Over-penetration: the slug also hits the next enemy behind its target at half damage. | It defeats reactive tiles. | +0.5 reach; the slug behind keeps 60%. | 215/95 · 360/160 · 555/245 | pierce tandem range |
| 4 | **Active Protection** (not drawn) | The next anti-armour hit x0.5; ready again every 14 s. | x0.3, every 10 s. | Every 8 s; anti-aircraft x0.8. | 215/95 · 360/160 · 555/245 | reactive{cut,cooldown} res{air} |

### Missile Battery (`missile_battery`, Tier 3, 310/185)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Extra Salvo** (pods) | One more missile a salvo. | Reload x0.9. | Two more missiles a salvo. | 155/95 · 265/155 · 405/240 | extra rof |
| 2 | **Quick Deploy** (not drawn) | Sets up in 70% of the time. | Sets up in 50%. | Sets up in 35%; sprints x1.3 for 6 s when ordered to move. | 155/95 · 265/155 · 405/240 | setup sprint{mult,seconds,cooldown} |
| 3 | **Warheads** (ammo) | Bunker buster: x1.3 against structures. | Cluster: blast x1.25, x1.25 against infantry. | Precision guidance: dead zone x0.6, +1 reach. | 155/95 · 265/155 · 405/240 | vs{bldg,inf} blast minRange range |
| 4 | **Launcher Camouflage** (camo) | Hidden after 6 s still and silent. | Hidden after 4 s. | Hidden after 3 s; first salvo from hiding x1.25. | 155/95 · 265/155 · 405/240 | camo{delay,ambush} |

## Headquarters (and outposts for militia, buggies and technicals)

### Militia (`militia`, Tier 1, 40)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Rifle Grenades** (grenades) | One grenade every 7 s at infantry within 2.2 (blast 0.45). | Also into bunkers, garrisons and trenches; every 6 s. | Two grenades a volley, blast 0.65, every 5 s. | 30 · 35 · 50 | grenade{damage,cooldown,radius,reach,n,cover} |
| 2 | **Molotov Cocktails** (not drawn) | One man throws molotovs (reach 1.5, burning 5 s). | Two men; burning 6 s. | Three men; reach 1.8, burning 7 s. | 30 · 35 · 50 | flame{men,reach,burn} |
| 3 | **Local Knowledge** (camo) | Forest pace x1.3. | Hidden after 6 s still and silent; hills pace x1.25. | Hidden after 4 s; +1 sight. | 30 · 35 · 50 | terr{forest,hills} camo{delay} vision |
| 4 | **Militia Drills** (dig) | Steadier under fire: suppression x0.7. | Dig in after 8 s halted: blast x0.75, small arms x0.9. | Fire drills: reload x0.85. | 30 · 35 · 50 | supp dig{delay,blast,small,supp} rof |

### Scout Buggy (`scout_buggy`, Tier 1, 85/10)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Spotter Mast** (mast) | Detects hidden units within 3; +0.5 sight. | Detection 4; +1 sight. | Detection 5; +1.5 sight. | 45/5 · 70/10 · 110/15 | detect vision |
| 2 | **Rally Suspension** (not drawn) | Forest pace x1.3. | Hills pace x1.3 as well. | Marsh pace x1.5. | 45/5 · 70/10 · 110/15 | terr{forest,hills,marsh} |
| 3 | **Recoilless Rifle** (atgm) | An anti-armour round at vehicles within 2.8 every 14 s. | 50 damage, reach 3, every 12 s. | 60 damage, reach 3.2, every 10 s. | 45/5 · 70/10 · 110/15 | atgm{damage,cooldown,range} |
| 4 | **Smoke Launchers** (smoke) | Smoke when below 70% health (every 45 s). | At the first hit (below 90%), every 35 s. | A wide screen, every 25 s. | 45/5 · 70/10 · 110/15 | smoke{cooldown,seconds,wide,at} |

### Technical (`technical`, Tier 1, 80/10)

Added 2026-12-19 (user-approved follow-up to the R49 proposal): a civilian pickup with a machine gun on a pintle in the
bed and its gunner standing behind it, trained at the headquarters and at outposts from tier 2. The cheap, fast, fragile
harasser between the Scout Buggy and the Armored Car:

| | Scout Buggy | **Technical** | Armored Car |
|---|---|---|---|
| Where, tier | HQ / outpost 2, I | HQ / outpost 2, I | Vehicle Works, II |
| Cost, time | 85/10, 17 s | 80/10, 14 s | 110/25, 21 s |
| Health, armour (front/side/rear/top) | 60, 1/1/1/1 | 100, 2/1/1/1 (rifles go through) | 150, 4/3/2/2 (rifles bounce) |
| Speed, sight | 1.88, 8.8 | 1.75, 6.2 | 1.55, 7.2 |
| Gun | MG atk 3, reach 1.6 | MG atk 8, reach 2.45, x1.3 against infantry | MG atk 12, reach 2.8 |
| DPS against infantry / armour (before armour) | 3.1 / 3.1 | 10.7 / 8.3 | 12.4 / 12.4 |

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Heavy Gun** (not drawn) | 12.7 mm armour-piercing belts: x1.4 against vehicles. | AA ring sight: also x2 against helicopters and drones. | Twin guns on the mount: reload x0.75. | 40/5 · 70/10 · 105/15 | vs{armour,air} rof |
| 2 | **Grenade Launcher** (grenades) | One grenade every 8 s at infantry within 2.4 (blast 0.45). | Also into bunkers, garrisons and trenches; reach 2.6, every 7 s. | Two grenades a burst, blast 0.55, every 6 s. | 40/5 · 70/10 · 105/15 | grenade{damage,cooldown,radius,reach,n,cover} |
| 3 | **Hit and Run** (not drawn) | Sprint x1.35 for 6 s when ordered to move (every 22 s). | Sprint x1.45 (every 16 s); forest pace x1.3. | Sprint x1.5 (every 12 s); hills pace x1.3 as well. | 40/5 · 70/10 · 105/15 | sprint{mult,seconds,cooldown} terr{forest,hills} |
| 4 | **Improvised Armour** (armour) | Sandbagged bed and doors: small arms x0.75. | Gun shield and welded plates: small arms x0.6, blast x0.8. | Bar armour over the cab: rockets, launchers and missiles x0.75. | 40/5 · 70/10 · 105/15 | res{small,blast,rocket} |

Prices follow the rule above (0.5 / 0.85 / 1.3 x 80/10, weight 1). The client draws the Grenade Launcher as a squat
launcher on the cab roof (a second, shorter barrel from level III) and the Improvised Armour as sandbags along the bed
(level I), door plates and a gun shield (II) and a bar cage over the cab (III). **AI:** a Raider-style Adaptive AI buys
two technicals from minute 1.5 (one more per base after minute 10), Combined arms one from minute 4, a Turtler none; a
lost one is replaced after 40 s (`actionAI.buildArmy`). Technicals lead the Adaptive AI's probes (`runProbe`), and a
raiding AI with two or more forms a raid force from a 10-unit army (was 18; `actionAIOps.assignForces`).

### Engineer Team (`engineer`, Tier 1, 100/25)

| # | Line (kit) | Level I | Level II | Level III | Cost I / II / III (materials/energy) | Mechanics |
|---|---|---|---|---|---|---|
| 1 | **Armoured Vests** (armour) | +60% health. | Steady: they stay on the job under fire (they fall back only below half health). | Blast inserts: blast x0.6. | 100/25 · 170/45 · 260/65 | hp steady res{blast} |
| 2 | **Field Fortification** (dig) | Trenches dug x1.5 faster. | Trenches x2; repairs keep full pace under fire. | Trenches x2.5; field defences and new bases go up x1.4 faster. | 100/25 · 170/45 · 260/65 | trench underFire fieldBuild |
| 3 | **Power Tools** (tools) | Build, dig and repair x1.3. | x1.6. | x2. | 100/25 · 170/45 · 260/65 | build |
| 4 | **Camouflage Smocks** (camo) | Hidden after 6 s still. | Hidden after 4 s. | Hidden after 2 s. | 100/25 · 170/45 · 260/65 | camo{delay} |
