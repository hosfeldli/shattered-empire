# City walls, round 3: the base-court stuck rise, a pacing check, wall art (fb/citywalls3, 2026-12-24)

Coordinator's round 3, in order:
1. Trace and fix the base-court stuck rise (43 to 65 in the round 2 path probe). Pathing is still the user's priority.
2. A 24-match 2-player pacing check on the merged tree, rocks on, against pre-walls and the rocks-off control. Check that
   matches don't now end too fast.
3. Wall art. The level 2 and 3 slabs read as flat, dark-grey boxes. They need concrete texture, form-tie holes, panel
   joints, a cap and grime at the base. Damage must be clearly visible, and the gate opening must read as a gate.

Branch fb/citywalls3, from feature/unity-client f7528225. Nothing pushed.

## 1. Base-court stuck episodes

**Trace.** `tools/path-probe.mjs --trace` now logs every stuck episode (up to 150 a match). Each entry has the place, the
unit type, its order mode, and whose base it is (own, ally or hostile). It also has the distance to the base centre, the
wall radius and the goal's distance, plus path and blocking state, the nearest building and its gap, and how many units
are within .8.

Seeds 1 and 2 on the merged tree: 65 base-court episodes (43 before walls).
- Whose base: own 44, ally 20, hostile 1. Mostly assault orders forming up or setting out.
- Where: 34 inside a wall ring, 25 in bases with no wall. So the wall is not the main cause.
- Nearest building: the headquarters 21, motor works 9, depot 8.
- 17 of the 65 were within .8 of the headquarters' centre, against 9 before walls.

**Cause, at the headquarters.** Example: last_bastion seed 1 at t 1190.
- Only the main block of the headquarters' footprint is solid. The three thin wall parts are under the solid filter's
  minimum (`actionFootprints.json`, min half-dimension .06).
- The centre disc (`CENTRE_BLOCK.base`, .55) stood aside while the headquarters stood. So the courtyard between the
  blocks was open ground.
- Routes threaded armoured cars into the courtyard, and guard squads stood in it. The path segment out crossed a thin
  wall part that blocks bodies of radius .1 to .15, and the vehicle stuck.

**Seed noise.** On seeds 3 and 4 the court count did not rise at all: 62 before walls, 62 merged. The 43 to 65 on
seeds 1 and 2 is mostly match course. The headquarters courtyard is the one cause I found that is new with the
walls-era tree.

**Fix (kept).** `staticBlocks` (`server/sim/staticObstacles.js`): a settlement centre's disc now always blocks, also
while its headquarters stands. Goals at the headquarters already snap to standing ground (aimarch's `standPoint` and
`groundSpot`), so nothing else changed. Episodes within .8 of a headquarters went from 17 to 0 on seeds 1 and 2.

**Tried and dropped: gates in the alleys.**
- The second cause was a hotspot at hollow_vale seed 1: allies jammed at a gate's inner mouth, where a motor works'
  pad faced the gate across a narrow belt.
- I tried spreading the extra gates to the bearings between construction pads. It cut court episodes about as much as
  the headquarters fix did. But gate and wall episodes rose (50 to 69 over 6 seeds), so I reverted it.

**Path probe, 9 maps, 30-minute AI matches, seeds 1 to 6** (stuck = an episode of 8 s or more).

| Set | orders | arrived | base court | gate | wall | open ground | all stuck |
|---|---|---|---|---|---|---|---|
| merged tree | 202,770 | 96.6 to 96.9 % | 205 (1.01 / 1k) | 24 | 26 | 266 | 541 |
| headquarters fix (kept) | 201,288 | 96.4 to 97.0 % | 180 (.89 / 1k) | 30 | 20 | 328 | 572 |
| plus gates in alleys (dropped) | 201,627 | 96.2 to 96.5 % | 178 | 48 | 21 | 332 | 597 |

By seed pair, base court went 65 to 52, 62 to 71 and 78 to 57. Gate plus wall went 10 to 20, 14 to 15 and 26 to 15.
The walled-base probe (`tools/walls-path-probe.mjs`, 8 seeds, 1,576 orders) went from 99.7 % to 99.9 % arrived, with
halted-short 4 to 1 and stuck 3 to 9 (court 4, wall 5).

**Open-ground stuck rose** in all three seed pairs (86 to 100, 94 to 116, 86 to 112). I traced seeds 5 and 6:
- Almost all of these episodes are AI assault columns stopped by enemy barricades, bunkers and turrets 7 to 24 from
  any base. There are none at a headquarters, and they are scattered across different spots in each run.
- I found no way for the centre disc to cause them. The matches diverge from the change onward, and assault ops differ.
- I can't rule it out at this sample size, so I'm flagging it. Overall the fix trades about 25 fewer court episodes for
  a noisy rise elsewhere.

## 2. Pacing

4 maps (twin_rivers, fortress_pass, serpentine, mirefen_gap) by seeds 1 to 6, 2-player AI matches, 40-minute cap.
Final tree = merged plus the headquarters fix. "Mean all" counts unfinished matches at 40.

| Set | ended | mean ended | mean all | ended under 25 min | wall pieces laid |
|---|---|---|---|---|---|
| pre-walls (bf5a9f2) | 17 / 24 | 34.3 min | 36.0 min | 0 | 0 |
| final, rocks on | 13 / 24 | 32.9 min | 36.1 min | 0 | 1,047 |
| final, rocks off | 16 / 24 | 33.5 min | 35.7 min | 0 | 1,044 |

- **Matches don't end too fast.** None ended under 25 minutes in any set. The mean length over all 24 is the same as
  before walls (36.1 against 36.0). The slightly shorter "mean ended" is a selection effect: fewer matches finish, and
  the ones that do are the quicker ones. The same was true of round 2's 32.0 against 34.7.
- **Fewer matches end** with walls and rocks: 13 against 17 before walls, and 16 with rocks off. 24-match sets swing by
  2 or 3.
- **Serpentine is the outlier.** It ended 1 of 6 with rocks on, against 4 of 6 rocks off and 4 of 6 before walls.
  Fortress_pass (5 / 5 / 5), mirefen_gap (3 / 3 / 5) and twin_rivers (4 / 4 / 3) are close.
- So rocks, on serpentine in particular, cost about as many endings as walls do. That is worth a rock-lane look there.
  I didn't change the rock rules this round.

Ended lengths, in minutes, by map and seed (- = open at the cap):
- pre-walls: fortress_pass 25 37 34 28 38 -; mirefen_gap 31 37 - 33 34 39; serpentine 37 35 - 38 37 -; twin_rivers - 34 32 33 - -
- final: fortress_pass 31 31 28 30 34 -; mirefen_gap 32 - 34 30 - -; serpentine - - 40 - - -; twin_rivers 32 39 - - 34 33
- rocks off: fortress_pass 32 28 34 26 37 -; mirefen_gap - 36 34 33 - -; serpentine 36 38 36 39 - -; twin_rivers 30 - - 31 32 34

## 3. Wall art (`CityRenderer.Walls.cs`)

**Tone.** The wall concrete is BarrierConcrete x 1.18, used for panels, towers and piers alike. The authored dark
level-3 slab (`DefWall`) is dropped, and panels vary .95 to 1 in tone. The faces now read as the same concrete as the
towers and the jersey barriers. Shaded faces are still dark when the sun is behind the wall; that is scene lighting,
and the towers' shaded faces match them.

**Panels**, every level:
- a coping proud of both faces, with a dark drip line under it, and low merlons on the coping at level 3;
- a dark recessed joint between panels, with a pilaster at level 1;
- form-tie holes on both faces (one row at level 1, two rows above);
- a grime wash up the foot of each face.

**Damage:**
- Band 1 and up: fine stepped cracks running down the faces, and spalls as rough chips of fresh grey concrete. The first
  spalls had a dark frame and read as windows, so the frame is gone.
- Band 2 and up: a bared bar across the deeper spalls. Bites out of the top: a stepped stub of the lost top on one side,
  a spall strip along the break, four thin rusty bars standing out of it, and rubble at the foot.

**Gates:**
- The steel leaves are now framed, at every level: rails, a mid rail, stiles and bars, in lighter steel, swung open
  against the inside of the wall. The flat sheet read as more wall.
- A team stripe runs down each pier's opening face.
- Across the mouth is a pale concrete threshold with yellow lines along both edges and the leaves' steel track down the
  middle. It sits on the lowest ground under it, so it never floats on a slope; the first, dark version stuck out as
  black wedges there.
- The level-3 gatehouse piers are unchanged.

**Captures** (`tools/fb-shots.mjs --scenario=walls`; same names before and after):
- Before (feature/unity-client walls code, round 2 build): `D:\Projects\se_scratch\fb\citywalls2_shots\shots2\`
- After: `D:\Projects\se_scratch\fb\citywalls3_shots\art4\`
- Close / low / tactical: `walls_l1_*`, `walls_l2_*`, `walls_l3_*`, `walls_damage_*`, `walls_forms_*`,
  `walls_breach_*`, plus `walls_exit_gate0_close`, `walls_exit_gate0_low`, `walls_exit_tactical_a` and the `*_gate`
  shots.
- Best comparisons: `walls_l3_low` (panels in tower tone, tie holes, caps, framed leaves), `walls_damage_low` (cracks,
  bites, rebar, rubble), `walls_l2_close` and `walls_exit_gate0_close` (threshold and leaves).
- `walls_damage_close` frames the shell burst more than the wall; `walls_damage_low` is the one to judge damage by.

## What changed

- `server/sim/staticObstacles.js`: `staticBlocks`, so the centre disc always blocks; doc comments.
- `unity/Assets/ShatteredEmpires/Runtime/Cities/CityRenderer.Walls.cs`: panels, damage, gate leaves, threshold and new
  colours (`RebarRust`, `Spall`, `Grime`, `TieHole`, `GateSteel`, `Sill`, `Stripe`).
- `test/city-walls-2026-12-23.test.js`: a live headquarters' courtyard blocks, at 8 bearings.
- `test/ai-follow-2026-12-19.test.js`: the nosed-in technical starts at the edge of the centre disc, because the
  courtyard spot it used is solid now.
- `tools/path-probe.mjs`: `--trace` prints one line per stuck episode (`<map> s<seed> stuck {...}`).

## Tests

`npm test`: 911 tests, 910 pass, 0 fail, 1 skipped.

## Release notes

- The ground inside a headquarters is solid. Vehicles no longer get routed into the gaps between its blocks and stuck there, and guards no longer stand inside it.
- City walls look like cast concrete: capped panels with joints, form-tie holes and grime at the foot, in the same tone as their towers. Damaged walls show cracks, spalled chunks and bare rebar.
- Wall gates read as gates: framed steel leaves swung open, team stripes on the piers and a painted threshold across the opening.
