# Lane: airwing — progress

Branch `fb/airwing`, cut from `feature/unity-client` (2561311). It merges `feature/unity-client` at the AI tuning
lane (d3b10b1), which keeps the "airfield buys first when the next airframe is a bomber" fix.

User request (2026-12-19): "Move the drones to the advanced unit building and add an actual fighter jet. Let's replace
the strike drone in the advanced with the swarm one-way drones to keep 4 in every building."

## Rosters (four units in every building)

| Building | Before | After |
|---|---|---|
| Airfield | Helicopter, Warthog, Recon Drone, Strike Bomber | Helicopter, Warthog (`fighter`), **Fighter Jet** (`jet_fighter`), Strike Bomber |
| Advanced Lab | One-way Drone, Autonomous Tank, Strike Drone Swarm, Missile Battery | One-way Drone, **Recon Drone** (Tier 3), Autonomous Tank, Missile Battery |

## Strike Drone Swarm removed (as the Flame Squad was)

- The unit definition, the unit-weapon map entry, the upgrade lines, the fuel and pace entries, the AI drone set and the
  dev rosters are gone. The `drone_strike` weapon profile stays, so the weapon indices in the snapshot are unchanged.
- **Old saves:** `persist.js` already drops unknown unit types and refunds queued units the building no longer trains.
  `migrateBaseMenu` now also clears an unknown unit's line levels (`b.ug`) and any line research in progress (`b.upg`).
  Tested in `test/airwing-2026-12-19.test.js`: a save holding a swarm, its queue item and its lines loads cleanly, gets
  the refund, and replays deterministically.
- **Client:** `UnitStore.Known` keeps the `strike_swarm` entry, because it is append-only. `UnitRenderer.Kind.Swarm` stays
  as a dead kind; nothing classifies into it now. Every other client reference (icons, HUD role text, combat info,
  audio, wrecks, weather, stress mixes, field guide) was removed or replaced by the jet.
- The legacy (classic-ruleset) files `constants.js`, `game.js`, `ai.js` and `airPlanner.js` still name `strike_swarm`.
  They were left alone on purpose: the action ruleset does not read them.

## Recon Drone moved to the Advanced Lab

`recon_drone` is now Tier 3 at `advanced_lab`. Its cost, stats and four lines are unchanged, and the lines moved with
it. The AI's lab picks a recon drone when it has none and an army of 20 or more. Otherwise the lab builds one-way drones,
up to 8. The airfield's recon branch is gone.

## Fighter Jet (`jet_fighter`)

Tier 2 airfield unit, 340 materials and 180 energy, 36 s to build, cap 7. Stats: 170 hp, defence 10, sight 9.5,
missile reach 4.2. It flies at high altitude with pace 1.6 (the fastest airframe). Fuel is 50 s, and it carries six
air-to-air missiles (`aam`) a sortie. When the missiles run out it flies home on the jets' existing rearm and refuel
cycle. Its ability is `patrol`.

- **Air combat** (`server/sim/airSuperiority.js`, new) makes the jet dogfight. It prefers bombers, then jets, Warthogs,
  helicopters, recon drones and one-way drones, in that order. It holds its target and fires only when the target is in
  range and inside its nose cone (about 60°), so a target that turns away costs it time. `actionFlight.js` adds
  lead-pursuit flight while it chases. It strikes a ground target only when ordered to; the AAM does about 7 damage to a
  tank.
- **Missile defence:** the jet intercepts missiles from 3.5 away, at 25% chance against strategic missiles and 35%
  against tactical ones.
- **Player orders:** only jets can be ordered onto aircraft. Other aircraft get "Only fighter jets can engage other
  aircraft: air defense answers them."
- **Balance:** measured with no upgrades. It never kills in one shot:

  | Target | Time to kill | Missiles |
  |---|---|---|
  | Helicopter | 7.1 s | 3 |
  | Warthog | 3.0 s | 2 |
  | Bomber | 9.1 s | 4 |
  | One-way drone | 0.7 s | 1 |
  | Recon drone | 0.7 s | 1 |
  | Jet vs jet | 8.8 s | 4 (winner) |

  One sortie therefore kills one or two aircraft before the jet goes home, so jets cannot clear the sky alone. It costs
  more than the Warthog (315/160) and less than the bomber (470/250).
- **Lines** (3 levels each): Long-Range Missiles (reach, then x1.15 against aircraft), Missile Racks (8, 10 and 12
  missiles; hardpoints kit), Afterburner (speed and endurance), Flares (flares kit).
- **AI** (`server/sim/actionAIFighters.js`, new; small hooks in `actionAI.js`, `actionAIAir.js` and
  `actionAIUpgrades.js`):
  - **Building jets:** from Tier 2, once enemy air has been seen, the AI wants `ceil(enemy air × 0.5) + 1` jets (6 at
    most). It also keeps 0.5 weight in the normal air mix.
  - **Bombers first:** a wanted jet gives way while the wing's next airframe is a bomber.
  - **Lab budget:** the lab holds its one-way drones to 12% of the army's value (at most 8), separate from the
    airframes' air share.
  - **Tasks, in order:** hunt the nearest threatening enemy aircraft with an attack order. Otherwise, escort a bomber or
    Warthog strike on a patrol of radius 3.5. Otherwise, fly cover over the front.
  - **Threat:** enemy jets count as an air threat that brings anti-air.
- **Client:**
  - Model: Blender model `Jet` (2756 triangles), with LODs of 520 and 160 triangles on the unit atlas.
  - Rendering: `Kind.Jet` and `Detail.Jet` in the unit renderer, plus an entry in the merged-LOD atlas.
  - Kit visuals: extra missiles under the wings by Racks level, and flare dispensers by Flares level.
  - Other hooks: a new icon, HUD role text, a combat info row, jet audio, a jet wreck, and line icons for afterburner
    and racks.

## One-way drones still die to one anti-aircraft hit

`actionCombat.js` cuts anti-aircraft damage against air targets (`AA_DAMAGE`). Kamikaze airframes are now exempt from
that cut (`d.air && !d.kamikaze`), so a one-way drone takes flak at full damage. It still dies to one flak hit and one
city airburst, while a helicopter keeps more than 90% of its health. The test covers this.

## Verification

- `node --test test/airwing-2026-12-19.test.js` covers:
  - the rosters, and training at the right buildings;
  - the old-save migration;
  - jet duels: a helicopter, jet against jet, a jet on patrol against a bomber;
  - damage bands, and one missile per drone;
  - one-way drones dying to one anti-aircraft hit;
  - the interceptor entry;
  - the AI building jets and sending them after enemy helicopters.
- The full server suite passes.
- The full server suite passes: 686 tests, exit 0.
- **4-AI sims** (`tools/action-balance.mjs`, crossroads and highland_fork, 35 minutes, 4 games per run). Columns are
  built / lost / kills:

  | Unit | Run 1 (seeds 1–2) | Run 2 (seeds 3–4) | Run 3 (seeds 3–4, final code) |
  |---|---|---|---|
  | Fighter jet | 13 / 3 / 12 | 13 / 2 / 6 | 17 / 5 / 13 |
  | Warthog | 5 / 2 / 16 | 7 / 1 / 26 | 8 / 2 / 27 |
  | Helicopter | 21 / 13 / 201 | 17 / 13 / 98 | 16 / 7 / 113 |
  | Bomber | 0 | 2 | 0 |
  | One-way drone | 35 / 14 / 7 | 0 | 10 / 7 / 1 |
  | Recon drone | 23 | 12 | 19 |

  - Run 1 led to the bomber change: a wanted jet now gives way at the airfield while the next airframe is a bomber.
  - Run 2 showed the lab idling, which led to the lab's own one-way drone budget.
  - Bombers are still rare, because the AIs field few aircraft (0 to 5 each). The AI lane's baseline is 1 bomber in 20
    4v4s, and its airfield-first fix is kept.
- Unity batch compile (6000.3.28f1, full import, editor lock held): 0 C# errors, exit 0.
- Renders are in `D:/Projects/se_scratch/shots/airwing/`. They use a preview material, not the in-game shader.

Not verified in game: how the jet looks while flying and banking, and the kit visuals. Contrails were not added, to
avoid colliding with the perf lane on effects; the AAM trail already exists as a rocket projectile.

## Release notes

### Gameplay
- New unit: the Fighter Jet (Airfield, Tier 2). It hunts helicopters, bombers and drones with air-to-air missiles, escorts your strikes on patrol and can shoot down incoming missiles. Six missiles a sortie, then home to rearm.
- The Recon Drone now trains at the Advanced Lab (Tier 3), and the Strike Drone Swarm is gone: one-way drones are the swarm now. Every building trains four units.
- Fighter Jet lines: Long-Range Missiles, Missile Racks (up to 12 missiles a sortie), Afterburner and Flares.
- Only Fighter Jets can be ordered to attack other aircraft. Everything else leaves the sky to air defence.
- One-way drones still fall to a single anti-aircraft hit.
- Saves with a Strike Drone Swarm still load: the swarm is removed and anything queued is refunded.

### AI
- The AI now builds Fighter Jets once you fly. Its jets hunt your aircraft, escort its bombers and Warthogs, and patrol over its front. It answers your jets with more jets and air defence.

### Visuals & audio
- The Fighter Jet has its own swept-wing model with jet engine sound. It visibly carries more missiles and flare dispensers as you upgrade it.
