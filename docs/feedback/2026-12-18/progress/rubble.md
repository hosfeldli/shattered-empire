# rubble: destruction that reads, plays and paths better, and stays on the field

Lane `fb/rubble`, worktree `D:/Projects/se_scratch/fb/rubble`, from fb64a67. User: "I want to improve the destruction
visuals and make it more playable and ease pathing while keeping battlefields evolving".

## What there was

- **Wrecks**:
  - Hard hull obstacles at the fine level, with a soft-wreck route fallback and a push past after 2.5 s held.
  - They weigh on coarse crowding, live 80 min and then vanish.
  - Engineers tow them. Infantry got cover only from the hex's scar level.
  - A cold hull on a bridge end, in a one-hex pass or in a wall's gap held the way for its whole life.
  - The turret throw was guessed on the client from a hash (one tank in four), not from the kill.
- **Destroyed buildings**:
  - They left a drawn ruin and nothing else: no ground effect.
  - Units drove through the drawn ruin shells.
  - A wall breach was drawn rubble at full speed.
- **Craters** filled in completely in about 40 min, so a fought-over field went back to clean grass.

## What changed

### Pathing: nothing destroyed closes a way

- **Rubble is ground, never a wall.**
  - Every structure that comes down leaves a heap of its own material (concrete, brick, a wall's precast panels, steel,
    timber) round its plot, and a wall piece leaves one in its gap.
  - A crushed or long-dead wreck becomes a scrap heap where it lay (`battlefield.js` RUBBLE).
  - A heap only slows: tracked 0.94, wheeled 0.85 of pace in it; infantry climb it at a walk.
  - Routes pay a small price per level (the hex's `rubbleMask`: tracked +3 %, wheeled +10 % a level), so they prefer
    the clear way but never turn from the only one.
  - Heaps are never in the obstacle grid and never invalidate route caches.
- **A cold wreck never holds a choke** (`chokeStep`). Twenty seconds after its fire is out, a hull is shoved aside in
  any of these places:
  - on a deck or causeway (road-only ground for a tank): tipped over the side, nothing left;
  - beside a bridge end;
  - in a one-hex pass (two or more neighbours a tank cannot enter);
  - within 0.7 of a walled city's ring (a gate or a breach);
  - as part of a pile on a road (two or more hulls).
- **Heavy hulls crush what they press on** (`actionOrders.unitMotion`, PUSH.crush):
  - A tracked vehicle held 3 ticks against a wreck crushes it flat into scrap.
  - A wheeled vehicle does the same after 8 ticks, but only to light hulls.
  - Infantry climb over a wreck after 6 ticks (they used to wait the full 25 ticks).
- **Piles turn to scrap**: a fourth hull on a full hex pushes the oldest into a scrap heap instead of deleting it.
- **Clearing**:
  - Building on a plot clears its heaps (`clearFootprint`, `wallBuilt`).
  - An engineer's repair pass clears the heaps round it with the wrecks (`actionBases.repairInfrastructure`).

### Playable: cover from what is left

- Infantry in a heap fight from it: cover 0.12 + 0.06 × mass (`actionCombat.cover`).
- Behind a hull, toward a direct-fire shooter, they get 0.26 (`WRECK_SHIELD`).
- `seekCover` adds heap centres and the far side of nearby hulls to its candidate spots.

### Evolving: the field keeps its story

- Craters heal to 30 % of their depth and stay as shallow pocks (`IMPACT.rest`). Records stay bounded (6 a hex, 4,500 on
  the map).
- Heaps stay all match (8 a hex, 2,400 on the map, oldest first) and are saved with the battlefield.
- A wreck that rusts out becomes scrap and no longer vanishes.
- A burnt-out hull smoulders for 150 s (wire burn state 2).
  - This is drawn only.
  - An early version put server smoke on it. The smoke built up to a dense screen that hid fights and slowed matches.
    Found by the pacing runs; see below.
- A catastrophic kill is sent with the wreck (flag 1), so the thrown turret matches the kill.

### Visuals (client)

- **New Blender kit** (`tools/blender/build_town.py`, shipped as `.bytes` with `_lod1` / `_lod2`):
  - four low rubble aprons: `RubbleField_Concrete`, `_Brick`, `_Steel`, `_Wall`;
  - five loose pieces: `Chunk_Slab` (with rebar), `_Sheet` (corrugated), `_Girder`, `_Beam`, `_Brick`.
- **`WarzoneRenderer.Rubble.cs`** draws each heap in the per-tile battlefield cells: keyed, rebuilt incrementally and
  instanced, with no GameObjects.
  - A big structure's heap is three aprons slumped out round its ruin; a small one is one apron.
  - Loose chunks of its material lie round the edge.
  - A scrap heap is the dead vehicle's own wreck model, crushed flat and tipped.
  - All of it sits on a dust decal that is the passability cue: pale rough ground is slow going, an upright hull is a
    blocker.
  - The dust is pale and wide while fresh, settles over four minutes, then weathers in.
- **Effects**:
  - Fresh heaps drift low dust (`EffectsRenderer.RubbleDust`).
  - Smouldering wrecks trail a thin thread of smoke.
- **LOD and draw distance**: chunks go to `_lod1` at 22 and `_lod2` at 46 and stop drawing at 70; aprons stop at 140.
  No shadows past 26 / 40.
- **Switch and stress scene**:
  - `-perf-off rubble` turns the client half off: no heaps, the turret throw guessed again.
  - The stress scene seeds 150 settled heaps round each front and scraps its oldest wrecks, as the server does.

## Results

### Stuck and arrival (tools/path-probe.mjs, 4 maps × 6 seeds × 40 min)

Control (fb64a67) and this lane run side by side on the same load.

| | control | rubble |
|---|---|---|
| orders | 49,883 | 53,279 |
| arrived | 91.4 % | 92.3 % |
| halted short | 8.6 % | 7.7 % |
| gave up | 0 | 0 |
| stuck episodes (8 s or more) | 47 | 25 |
| seconds held stuck | 444 | 245 |
| stuck beside destruction | 32 (wrecks) | 8 (6 wreck, 2 rubble) |
| seconds held beside destruction | 98 | 33 |
| tick ms mean / p99 | 1.43 / 23.32 | 1.44 / 23.70 |
| ms a tick per 1,000 units | 21.69 | 21.46 |

Where the remaining rubble-lane stalls happen: base courtyards 15, open ground 9, walls 1. Wrecks scrapped over the set: crushed 125, choke-cleared 313, piled 70. 1,055 heaps were still on the field at the end.

### Pacing (48 matches, ops runner, 40 min cap)

Matches end at 40 minutes. "Mean all" counts an unfinished match as 40 minutes.

| set | seeds | ended | mean ended (min) | mean all (min) |
|---|---|---|---|---|
| control | 1-12 | 37 / 48 | 32.3 | 34.1 |
| control | 13-24 | 36 / 48 | 31.7 | 33.8 |
| rubble | 1-12 | 31 / 48 | 33.1 | 35.6 |
| rubble | 13-24 | 37 / 48 | 33.1 | 34.7 |
| **control, both** | 1-24 | **73 / 96** | 32.0 | **34.0** |
| **rubble, both** | 1-24 | **68 / 96** | 33.1 | **35.2** |

Matches run about 1.2 minutes longer (3.5 %), and 5 more of 96 reach the cap. Ablations on seeds 1-12 found no single cause; each one landed between 34.7 and 36.1. What was switched off: rubble cover, rubble movement, pace, cost, crush/climb/choke, cover spots, structure rubble. One real cause was found and fixed: smouldering wrecks built up smoke on the server that hid fights.

### Server tick

scale-bench, 8 civs × 1,000 units, 4,000 buildings, 60 s after a 15 s warm-up, run alternately on a quiet machine. Times are in ms.

| run | step mean | step p95 | step p99 | sim speed | tick + snapshots | unit motion | combat | path | warzone | snapshot build | wrecks at end |
|---|---|---|---|---|---|---|---|---|---|---|---|
| control 1 | 138.4 | 187.1 | 246.2 | 0.987 | 96.16 | 42.62 | 21.39 | 3.79 | 0.34 | 11.81 | 157 |
| control 2 | 131.0 | 176.3 | 287.5 | 0.977 | 96.82 | 45.19 | 20.29 | 4.09 | 0.33 | 11.67 | 145 |
| rubble 1 | 142.1 | 190.5 | 287.8 | 0.970 | 97.62 | 43.23 | 21.47 | 4.01 | 0.36 | 12.39 | 159 |
| rubble 2 | 139.8 | 186.0 | 261.4 | 0.978 | 96.95 | 42.52 | 21.42 | 4.24 | 0.35 | 12.32 | 152 |

Tick plus snapshots goes from 96.5 to 97.3 ms, about 0.8 %, which is inside run-to-run noise. Snapshot build costs about 0.6 ms more for the rubble rows. Wire size per player is unchanged at 40-41 KB/s. `scale-bench --verify`: 1,809 frames, 0 mismatches.

Load test (`test/perf/load.test.js`: four 12-empire matches on 256×256 maps, with AI). Times are in ms.

| | avg tick | tick p95 (four matches) | tick p99 (four matches) |
|---|---|---|---|
| control | 6.6 | 17.6 / 16.3 / 15.5 / 16.8 | 24.0 / 24.6 / 21.5 / 23.4 |
| rubble | 6.6 | 18.2 / 18.1 / 17.7 / 17.2 | 23.9 / 24.2 / 21.2 / 24.0 |

The average tick is the same. p95 is about 1 ms higher, which is near run-to-run noise. Both runs stay far inside the 100 ms budget.

### Client FPS (stress scene, 8 civs × 1000 units, 4000 buildings)

Run in the order off, on, off, on. "off" is `-perf-off rubble`. 1920×1080; the user's two Unity editors were open in the background.

| run | far fps | middle fps | close fps | warzone ms (update + draw), middle |
|---|---|---|---|---|
| off 1 | 44.6 | 11.0 | 21.0 | 0.04 + 0.00 |
| on 1 | 43.4 | 10.7 | 25.5 | 0.06 + 0.17 |
| off 2 | 43.5 | 11.4 | 25.1 | 0.04 + 0.00 |
| on 2 | 44.4 | 11.0 | 26.6 | 0.06 + 0.16 |

Rubble costs about 0.2 ms a frame on the client, the 2,400 heaps the stress scene stages included. On and off stay within noise in every segment. The low middle and close numbers come from the units phase, about 72-77 ms in the middle shot, whether rubble is on or off. That cost was there before this lane (see open questions).

## Screenshots

`D:\Projects\se_scratch\fb\rubble_shots\before` (the 'fbrubbleold' staging with `-perf-off rubble`: the old rules,
every hull standing, no heaps) and `\after` (the 'fbrubble' staging). Capture: `node tools/fb-shots.mjs --scenario=rubble`
or `--scenario=rubbleold`. Each set has:
- `rubble_wreck_*`: the fought-over field (burning, smouldering and cold hulls, two crushed to scrap, craters);
- `rubble_ruins_*`: the rival's destroyed base, ruins on settled aprons;
- `rubble_fresh_*`: the facility you just lost, with fresh dust;
- `rubble_cue_above`: the passability cue from above;
- `rubble_damage_*`: your damage bands;
- `rubble_battered_operational`: the field and both bases from operational zoom.

## Tests

`test/rubble-2026-12-25.test.js`:
- rubble is slow, never a wall, for every class;
- a tank crosses a rubble field;
- a cold wreck on a choke is shoved aside;
- crushing and piles turn wrecks to scrap;
- building and engineers clear heaps;
- a lost structure leaves its heap;
- save and restore are exact: heaps, index, scrap counts, smoulder and kill flags;
- fogged rubble is remembered as seen.

`test/destruction-healing.test.js` now expects craters to settle at their resting depth rather than vanish.

## Open questions

- **Pacing:** matches still run about 3.5 % longer than control, and 5 more of 96 hit the cap. No single mechanic accounts for it. Tune further (lighter vehicle pace, shorter heap life), or accept it as the price of fewer stalls?
- **Brick heaps** are darker and flatter now but can still read slightly warm or pink on some grass. A dedicated brick texture would help.
- The **dust decal under a heap** is hidden where a city plaza draws on top of it. The heap still shows.
- **No wall-breach shot:** the staged home base had no walls on the seed used. The breach code path is covered by the server test.
- **Stress middle shot runs at about 11 FPS**, with rubble on or off: the units phase takes about 75 ms with 50k instances. This was there before this lane, but it breaks the 30 FPS gate and is worth a look from the units/LOD lane.

## Release notes

- Destroyed buildings now leave rubble of what they were made of. Vehicles pick their way through it a little slower, and infantry fight from it. Rubble never blocks a road.
- A burnt-out wreck no longer blocks a bridge, a pass or a gap in a wall: crews shove it aside soon after the fire dies. Tanks crush wrecks they press against, and infantry climb over them.
- Old wrecks now rust down into flattened scrap instead of vanishing. Craters fade to shallow pocks instead of disappearing, so a fought-over field keeps its scars all match.
- New rubble art: low aprons of broken concrete, brick, precast wall panels and steel, with slabs, girders, roof sheets and beams strewn round them. Fresh rubble drifts dust as it settles.
- Pale, dusty ground shows slow going; an upright hull shows a blocker. Burnt-out wrecks smoulder a while after the fire, and a tank whose turret was blown off now always shows it thrown clear.
- Building on a ruined plot clears its rubble, and engineers clear rubble along with wrecks when they repair nearby.
