# Upgrades: one upgrade per unit, one level (fb/upgrade1, 2026-12-28)

Source: the user, 2026-12-28: "Change the upgrade system so that each unit only has 1 upgrade that has a single level."
It replaces R49 (2026-12-18: four lines of three levels per unit, about 100 upgrade levels in all). The tables below are
generated from the live definitions (`server/sim/baseMenuDefs.js`, `UNIT_UPGRADES`).

## Rules

- **Every unit has exactly one upgrade with one level.** It is bought per building and applies to every unit that
  building trains from then on, and to the living units it already made (they are restamped when the research completes).
  The engineers' upgrade is bought at the base's headquarters and applies to that base's engineers.
- **What each one is** (the user, 2026-12-28: "Pick unique and visually apparent upgrades that can change gameplay and are
  useful"): a new behaviour or ability, or a change in what the unit counters, never a plain +X% stat, and it shows on the
  battlefield (its kit on the model, or its own effect). No two units share an upgrade name. The reasoning per unit is at
  the top of `docs/feedback/2026-12-28b/progress/upgrade1.md`.
- **Where it is bought:** the unit's wheel segment beside the unit (one click; the headquarters' three upgrades sit beside
  militia, scout buggy and engineers; the technical was retired on 2026-12-30, so its row below only applies to old saves).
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
| `smokeShell`, `star` (fb/upgrade1) | `afterFire` lobs a no-damage shell; `shellBurst` at its arrival | `actionCombat.resolveProjectiles`; star shells are vision and detection sources in `refreshVisibility` (`game.starShells`, saved) |
| `aps` (fb/upgrade1) | `incoming` (returns 0 for the next rocket or missile) | `actionCombat.damageActionTarget` |
| `napalm`, `cluster` (fb/upgrade1) | `bombard` tags the bombs; `bombAfter` after the burst | `actionCombat.resolveProjectiles` |

New unit fields (in `UNIT_KEYS`): `grenadeReady`, `reactiveReady`, `flareReady` (they were used before but missing from
the shape list), `flameReady`, `snipeReady`, `samReady`, `haltAt` (halted since, for entrenching), `resupUntil`,
`resupRof`. The scanning secondaries (aimed shot, SAM, aircraft rockets) query only while ready and on a staggered
tick, so they cost nothing between shots.

## The upgrades

## Headquarters

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| Militia (militia, 40) | **Foxholes** | Hold still 4 s and they dig in: half damage from bullets, 40% less from blasts, hard to pin. | 50 | 30 s | a spade on each pack; the squad holds its ground | Rifle Grenades (now on the technical) |
| Scout Buggy (scout_buggy, 85/10) | **Recoilless Rifle** | An anti-tank round every 8 s within 3.2 (50 damage): the scout can now kill light armour. | 105/15 | 30 s | a recoilless rifle on the roll bar; its round | Spotter Mast (detection stays with the recon drone) |
| Technical (technical, 80/10) | **Grenade Launcher** | Three grenades every 6 s at infantry within 2.4, into trenches and bunkers too. | 100/15 | 30 s | a grenade launcher on the cab; the lobbed grenades | Heavy Gun |
| Engineer Team (engineer, 100/25) | **Power Tools** | Engineers build, dig trenches and repair twice as fast. | 200/50 | 30 s | nothing new on the model: faster building and repair | unchanged |

## Barracks

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| Rifle Squad (rifle_squad, 65) | **Flamethrowers** | Three men carry flamethrowers: a short flame cone that sets the ground alight. The Blight will not cross it. | 100 | 30 s | three flamer soldiers; the flame cone and burning ground | unchanged |
| Anti-Armor Squad (anti_armor, 110/30) | **Ghillie Ambush** | Hidden after 4 s still and silent; the first volley from hiding hits 50% harder. | 140/40 | 30 s | ghillie netting; the squad fades from view | Tandem Warheads |
| Mortar Team (mortar_team, 150/45) | **Smoke Rounds** | Every 20 s a smoke round: a 12 s screen over the target. Enemies in it are blind and cannot shoot out. | 190/55 | 30 s | ammunition crates by the tube; the smoke screen on the target | Heavy Bombs |
| Special Forces (special_forces, 125/40) | **Demolition Charges** | A satchel charge every 12 s at a structure or vehicle within 1.3 (110 damage). | 155/50 | 40 s | grenades on the belt; the satchel charge | unchanged |

## Vehicle Works

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| Armored Car (armored_car, 110/25) | **Smoke Dischargers** | Below 80% health it fires a smoke screen round itself (every 25 s) and slips away unseen. | 140/30 | 40 s | smoke dischargers; the screen round it | Heavy Machine Gun |
| Mechanized Infantry (mech_infantry, 165/50) | **Firing Ports** | The squad inside fights from the carrier: a machine gun at infantry within 2.2 and a grenade every 8 s. | 205/65 | 40 s | gunfire and grenades from the carrier | unchanged |
| Infantry Fighting Vehicle (exo_infantry, 235/85) | **Active Protection** | Shoots down the next rocket, missile or anti-tank shell fired at it, every 10 s. | 295/105 | 40 s | a sensor box on the turret; the counter-charge and the missile bursting short | Twin Missiles |
| Main Battle Tank (tank, 295/100) | **Reactive Armour** | Explosive tiles blow off the next anti-armour hit and cut it by 70%; a fresh tile every 8 s. | 370/125 | 40 s | explosive tiles; a tile blowing off the hull | unchanged |

## Heavy Weapons

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| Field Gun (field_gun, 170/60) | **HE Shells** | Every round bursts: the anti-tank gun now hits squads and crews round its target too. | 215/75 | 40 s | its rounds burst | Sabot Rounds |
| Self-Propelled Gun (sp_artillery, 250/115) | **Star Shells** | Every 20 s a star shell over its target lights 3 hexes for 12 s: your side sees all there, hidden units too. | 315/145 | 40 s | the star shell drifting down, the lit ground | Autoloader |
| Air Defense Vehicle (air_defense, 180/95) | **SAM Launcher** | A guided missile at aircraft out to 7, past its flak, every 8 s (40 damage). | 225/120 | 40 s | SAM tubes; the missile launch | Proximity Fuzes |
| Repair Drone Team (repair_drone_team, 140/35) | **Drone Bay** | Three repair drones aloft instead of one; a lost drone relaunches after 15 s (was 25). | 175/45 | 40 s | three drones aloft | unchanged |

## Airfield

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| Attack Helicopter (helicopter, 280/130) | **Anti-tank Missiles** | Fires an anti-tank missile beside its rockets: 85 damage within 4.2, every 8 s. | 350/165 | 40 s | missile rails; the missile | unchanged |
| Warthog (fighter, 315/160) | **Hardpoint Rockets** | Fires a rocket at armour on its gun runs: 70 damage within 2.4, every 8 s. | 395/200 | 40 s | rocket pods; the rockets | unchanged |
| Fighter Jet (jet_fighter, 340/180) | **Flares** | Flares pull the next missile or anti-aircraft hit off it, every 10 s. | 425/225 | 40 s | flare dispensers; the flares | Missile Racks |
| Tactical Bomber (bomber, 470/250) | **Incendiary Bombs** | Its bombs set the infantry they catch alight and leave the ground burning. | 590/315 | 50 s | the fires its bombs leave | Countermeasures |

## Advanced Lab

| Unit | Upgrade | What it does | Cost (materials/energy) | Time | Shows as | Was (first pass) |
|---|---|---|---|---|---|---|
| One-Way Strike Drone (oneway_drone, 225/125) | **Cluster Warhead** | Bursts into four bomblets round its target: deadly to squads and crews. | 280/155 | 50 s | a bigger warhead; the bomblets scattering | Thermobaric Warhead |
| Recon Drone (recon_drone, 115/65) | **Thermal Camera** | Detects hidden units within 6 and sees 1.5 further. | 145/80 | 50 s | a sensor ball | unchanged |
| Autonomous Tank (autonomous_tank, 425/190) | **Over-penetration** | Each railgun slug goes on through and hits the next enemy behind its target for 60%. | 530/240 | 50 s | the hit on the next enemy behind the target | Capacitor Banks |
| Missile Battery (missile_battery, 310/185) | **Close-in Guidance** | Two guided tubes: it fires at targets right up close (no dead zone), one more missile a salvo. | 390/230 | 50 s | two extra launch tubes | Extra Salvo |

## Flame troopers and the Blight (R47, flame2)

- The rifle squad's one upgrade is **Flamethrowers**: three of the twelve men carry a flamethrower as well as their rifle
  (R49's level III: reach 2.4, burning ground 9 s). The squad's rifle volley is untouched; the flamers fire on their own
  cooldown when a target is within reach (flame2). A volley is one old Flame Squad man's fire per trooper standing, plus
  60% on up to six others in the cone; the ground is lit once per volley (area denial per squad unchanged).
- Price 100 materials, 30 s at the barracks (R49: 45 / 80 / 125 materials and 78 s for level III). Against the Blight the
  AI buys it first; a player can have every squad of a barracks flaming by the first waves for less than two squads.
- **Decision for the user:** the rifle squad's **Grenades** line (R47) is gone with the others. Grenades stay in the game
  on the technical (Grenade Launcher) and the carrier (Firing Ports).
  If the riflemen should keep grenades, the cleanest change is a second effect on the same upgrade (an "Assault Kit").

## What the single upgrade means for balance

- An upgrade's strength is about that of an R49 line at level III, but each now adds something the unit could not do
  (smoke screens, star shells, hiding, digging in, an anti-tank round, a SAM, burning bombs, bomblets, shooting rockets
  down); it no longer stacks three more lines. The total upgrade spend for a full army falls from
  about 10.6x each unit's cost to 1.25x, so upgrades come earlier and matter as a choice against more units.
- Mechanics no upgrade grants now (sprint, terrain pace, the aimed shot, regeneration, the support auras, tandem, racks)
  keep their generic hooks; tests and staging can still set them on a unit.
- New events: `smoke` gains `f` (seconds) and `r` (1: wide); `star` {bx, bz, f, r, gl}; a `hit` with `ra` 1 (a
  reactive tile) or 2 (active protection). The client draws them (EffectsRenderer.Upgrades.cs); older clients ignore them.
