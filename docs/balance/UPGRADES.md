# Upgrades: one upgrade per unit, one level (fb/upgrade1, 2026-12-28)

Source: the user, 2026-12-28: "Change the upgrade system so that each unit only has 1 upgrade that has a single level."
It replaces R49 (2026-12-18: four lines of three levels per unit, about 100 upgrade levels in all). The tables below are
generated from the live definitions (`server/sim/baseMenuDefs.js`, `UNIT_UPGRADES`).

## Rules

- **Every unit has exactly one upgrade with one level.** It is bought per building and applies to every unit that
  building trains from then on, and to the living units it already made (they are restamped when the research completes).
  The engineers' upgrade is bought at the base's headquarters and applies to that base's engineers.
- **What each one is:** the old line that mattered most for the unit, at its old level III (the bomber's Flares and ECM
  merged), so an upgraded unit fights about as it did with that line full. The other three lines are gone.
- **One research project per building at a time** (unchanged). The building's production keeps running beside it.
- **Era:** the unit's own tier (a Tier II unit's upgrade needs Era II). No base-tier requirement any more.
- **Price:** 1.25x the unit's own cost (materials and energy), at least 40 materials; Flamethrowers x1.2, Power Tools x1.6.
  About the price of one more unit: the choice is "one more now, or every later one better".
  **Time:** 30 / 40 / 50 s for Tier I / II / III units.
- **Visible:** units with an upgrade that has a kit bit draw it at its full look (the kit word's tier bits are 3).

## Data model

- `ACTION_UNITS[unit].upgrade = { key, name, desc, kit, cost, time, mech }` (`mech`: the mechanic keys below).
- A building's state: `b.ug[unit] = 1` once bought. An older save's R49 levels (`[l0, l1, l2, l3]` or a number) count as
  bought when any level was (`ugLevel`). Research: `b.upg = { kind: 'unit', key, level: 1, left, total }`; the
  snapshot's `rs` is `[kind, key, 1, pct]` (R49's fifth element, the line, is gone; the client reads it as optional).
- Command: `unitUpgrade { id, unit }` (an older client's `line` is ignored). `engineerUpgrade { site }` is kept.
  Refusals: `unit` (not trained here), `tier`, `max` (already researched), `era`, `busy`, `funds`.
- A unit's `u.mods` is a copy of its upgrade's mechanics (`actionUnitUpgrades.upgradeMods`) and the kit word.
- **AI** (`actionAIUpgrades.js`): for the unit types it fields three or more of, it buys their upgrade at the building
  that made most of them, the types ordered by count x how well the upgrade answers what it faces (`upgradeScore`, the
  old `lineScore`: against the Blight the rifle squads' Flamethrowers come first). Engineers: Power Tools at its first
  two bases.
- **Blight rewards** (`hordeRewards.js`): the Weapon upgrade reward finishes the upgrade of the unit the player fields
  most, at the building that made them.

## Mechanics and their hooks (generic; a mechanic no upgrade grants today stays available) (`server/sim/actionUnitUpgrades.js`)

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

## The upgrades

## Headquarters

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| Militia (militia, 40) | **Rifle Grenades** | Two rifle grenades every 5 s at infantry within 2.4, into bunkers and trenches too. | 50 | 30 s | Rifle Grenades III |
| Scout Buggy (scout_buggy, 85/10) | **Spotter Mast** | Detects hidden units within 5 and sees 1.5 further. | 105/15 | 30 s | Spotter Mast III |
| Technical (technical, 80/10) | **Heavy Gun** | Twin heavy guns: 40% more damage to vehicles, double to helicopters and drones, reloads 25% faster. | 100/15 | 30 s | Heavy Gun III |
| Engineer Team (engineer, 100/25) | **Power Tools** | Engineers build, dig trenches and repair twice as fast. | 200/50 | 30 s | Power Tools III |

## Barracks

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| Rifle Squad (rifle_squad, 65) | **Flamethrowers** | Three men also carry flamethrowers: a short flame cone that sets the ground alight. The Blight will not cross it. | 100 | 30 s | Flamethrowers III |
| Anti-Armor Squad (anti_armor, 110/30) | **Tandem Warheads** | Rockets ignore reactive armour and hit vehicles 20% harder. | 140/40 | 30 s | Tandem Warheads II (armour x1.15 -> x1.2; the x1.6 against infantry dropped) |
| Mortar Team (mortar_team, 150/45) | **Heavy Bombs** | Blasts 40% wider that pin squads harder; 35% more damage to structures. | 190/55 | 30 s | Heavy Bombs III |
| Special Forces (special_forces, 125/40) | **Demolition Charges** | A satchel charge every 12 s at a structure or vehicle within 1.3 (110 damage). | 155/50 | 40 s | Demolition Charges III |

## Vehicle Works

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| Armored Car (armored_car, 110/25) | **Heavy Machine Gun** | 60% more damage to vehicles, double to helicopters and drones, and +0.4 reach. | 140/30 | 40 s | Heavy Machine Gun III |
| Mechanized Infantry (mech_infantry, 165/50) | **Firing Ports** | The squad inside fights from the carrier: a machine gun at infantry within 2.2 and a grenade every 8 s. | 205/65 | 40 s | Firing Ports III |
| Infantry Fighting Vehicle (exo_infantry, 235/85) | **Twin Missiles** | A heavier anti-tank missile every 4 s out to 4.4 (was 6.5 s and 3.6) that defeats reactive armour. | 295/105 | 40 s | Missile Upgrades III |
| Main Battle Tank (tank, 295/100) | **Reactive Armour** | Explosive tiles cut the next anti-armour hit by 70%; a fresh tile every 8 s. | 370/125 | 40 s | Reactive Armour III |

## Heavy Weapons

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| Field Gun (field_gun, 170/60) | **Sabot Rounds** | 25% more damage to vehicles, defeats reactive armour, and +0.4 reach. | 215/75 | 40 s | Gun Ammunition III without the HE shells |
| Self-Propelled Gun (sp_artillery, 250/115) | **Autoloader** | Two shells a salvo and reloads 25% faster. | 315/145 | 40 s | Autoloader III |
| Air Defense Vehicle (air_defense, 180/95) | **Proximity Fuzes** | 20% more damage to aircraft, 60% more to drones, and reloads 20% faster. | 225/120 | 40 s | Proximity Fuzes III |
| Repair Drone Team (repair_drone_team, 140/35) | **Drone Bay** | Three repair drones aloft instead of one; a lost drone relaunches after 15 s (was 25). | 175/45 | 40 s | Drone Bay III |

## Airfield

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| Attack Helicopter (helicopter, 280/130) | **Anti-tank Missiles** | Fires an anti-tank missile beside its rockets: 85 damage within 4.2, every 8 s. | 350/165 | 40 s | Anti-tank Missiles III |
| Warthog (fighter, 315/160) | **Hardpoint Rockets** | Fires a rocket at armour on its gun runs: 70 damage within 2.4, every 8 s. | 395/200 | 40 s | Hardpoint Rockets III |
| Fighter Jet (jet_fighter, 340/180) | **Missile Racks** | Twelve missiles a sortie instead of six, and reloads 15% faster. | 425/225 | 40 s | Missile Racks III |
| Tactical Bomber (bomber, 470/250) | **Countermeasures** | Flares decoy one anti-aircraft hit or missile every 12 s; jammers cut anti-aircraft damage by 25%. | 590/315 | 50 s | Flares III + ECM Suite II |

## Advanced Lab

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Was (R49) |
|---|---|---|---|---|---|
| One-Way Strike Drone (oneway_drone, 225/125) | **Thermobaric Warhead** | Blast 40% wider; 25% more damage to armour and 30% more to structures. | 280/155 | 50 s | Warhead III |
| Recon Drone (recon_drone, 115/65) | **Thermal Camera** | Detects hidden units within 6 and sees 1.5 further. | 145/80 | 50 s | Thermal Camera III |
| Autonomous Tank (autonomous_tank, 425/190) | **Capacitor Banks** | The railgun reloads 35% faster. | 530/240 | 50 s | Capacitor Banks III |
| Missile Battery (missile_battery, 310/185) | **Extra Salvo** | Two more missiles a salvo, and reloads 10% faster. | 390/230 | 50 s | Extra Salvo III |

## Flame troopers and the Blight (R47, flame2)

- The rifle squad's one upgrade is **Flamethrowers**: three of the twelve men carry a flamethrower as well as their rifle
  (R49's level III: reach 2.4, burning ground 9 s). The squad's rifle volley is untouched; the flamers fire on their own
  cooldown when a target is within reach (flame2). A volley is one old Flame Squad man's fire per trooper standing, plus
  60% on up to six others in the cone; the ground is lit once per volley (area denial per squad unchanged).
- Price 100 materials, 30 s at the barracks (R49: 45 / 80 / 125 materials and 78 s for level III). Against the Blight the
  AI buys it first; a player can have every squad of a barracks flaming by the first waves for less than two squads.
- **Decision for the user:** the rifle squad's **Grenades** line (R47) is gone with the others. Grenades stay in the game
  on the militia (Rifle Grenades) and the carrier (Firing Ports).
  If the riflemen should keep grenades, the cleanest change is a second effect on the same upgrade (an "Assault Kit").

## What the single upgrade means for balance

- At "full upgrade" a unit is about where it was with its chosen R49 line at level III; it no longer stacks three more
  lines (no smoke, camouflage, terrain pace, armour skirts and so on). The total upgrade spend for a full army falls from
  about 10.6x each unit's cost to 1.25x, so upgrades come earlier and matter as a choice against more units.
- Mechanics no upgrade grants now (camouflage, smoke, sprint, terrain pace, entrenching, the aimed shot, the SAM pod,
  regeneration, the support auras) keep their generic hooks; tests and staging can still set them on a unit.
