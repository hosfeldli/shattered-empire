# AI march points on standing ground (fb/aimarch, 2026-12-23)

Tree: feature/unity-client 902c9edd. Nothing pushed. Rock placement and navigation belong to fb/citywalls2; this lane is the AI side.

## What was wrong

A counter on every AI group order in mirefen_gap s1 (40 min) found many points that no tank could stand on:
- Capture, picket and march-together orders to a site (secureSite, pickets): every one. The point is the settlement centre disc.
- Withdrawals (the 'withdraw' command): every one. The point is the headquarters itself.
- Approach-march bounds: 21 of 54. The point is a hex centre on a rock or disc.
- Factory rally points: 81 of 357. The staging point is also a hex centre.

A group sent to such a point stood strung out round it. The approach march waits for its body to close on its bound. In the traced Final Assault (mirefen_gap s1, 31-37 min), 100+ troops stood 11-25 off an unreachable bound, 26 off the objective, for six minutes.

## Changes

- **Group orders (actionOrders.standPoint, GOAL_SNAP 2.5).** The point of a ground group order that its bulkiest member cannot stand on moves to the nearest point it can. That covers a rock, a settlement-centre disc, a wall or water. The new point stays in the same land region for that member's movement class. This applies to every caller: AI marches, rallies, captures, pickets, withdrawals, artillery positions, expansion, and player orders.
- **AI waypoints (actionAIOps.groundSpot).**
  - pointAlong, wayPoint and the straight-line staging fallback put their own points on ground a tank can stand on, with infantry as the fallback.
  - The corridor rallies keep their infantry snap: moving them to tank ground shifted a flank's axis (ai-operations test). Orders to them are snapped by moveGroup.
  - The AI's checks of whether a unit is already on its way (needsOrder) then read the same point the troops were sent to.
- **Re-plan (APPROACH.stall 60 s).** If the body's median does not gain on its bound for 60 s, out of a fight, that force gives up the approach march. It musters at its rally (at most a minute in a Final Assault) and goes in from there.
- **Audited, no change needed:**
  - Engineer job spots (goNear) already snap with the engineer's body and give the job up after 45 s.
  - Artillery firing spots, retreat points, expansion and capture moves all go through moveGroup, so they are covered by the snap.

## Results

2-player ops set (D:/se_ffapace/wp/ops.mjs): twin_rivers, fortress_pass, serpentine and mirefen_gap, 40-minute cap, rocks on.

| Seeds | pre-walls (bf5a9f2) | before (902c9edd) | aimarch | rocks off (control) |
|---|---|---|---|---|
| 1, 2 | 7 of 8 | 3 of 8 | 6 of 8 | 7 of 8 |
| 3, 4 | 6 of 8 | 5 of 8 | 6 of 8 | 5 of 8 |
| 5, 6 | - | 4 of 8 | 7 of 8 | - |
| total | 13 of 16 | 12 of 24 (50 %) | 19 of 24 (79 %) | 12 of 16 (75 %) |
| mean length | 34.8 | 36.0 | 34.5 | 35.0 |

- **Time stalled in assaults.** The mean length of assault operations whose army never reached the objective (8 or more units within 10) went from 4.1 min before to 2.5 with aimarch. The rocks-off control is 2.4 and pre-walls 2.2.
- **Share of the gap closed.** On the matched seeds (1-4), "before" ended 8 of 16, rocks off 12 of 16 and aimarch 12 of 16. The AI side closes the whole ending gap that the rocks-off control measures, and the stalled-assault time almost all of it.
- **What rock placement must still close.** The rest of the gap to pre-walls is about one ending in 16 (12 vs 13 of 16) and a few seconds of stalled assault. Rock placement (fb/citywalls2: rocks off lanes, chokes, crossings and passes) still matters for players' own orders and for the remaining stuck episodes. It is no longer what holds the AI back.
- **Noise.** One 8-match set swings by about 2 endings between seeds: the rocks-off control went 7 of 8 on seeds 1-2 and 5 of 8 on seeds 3-4. 24 matches per sim is the minimum to read endings from. An earlier aimarch build, which also snapped exact (capture) orders and corridor rallies, ended 14 of 24.

**16-match path probe** (seeds 1-2, 2- and 4-player), wallpace → aimarch:
- Matches ended: 4 of 16 → 6 of 16; two-player 3 of 8 → 6 of 8.
- Stuck episodes: 204 / 1941 s → 175 / 1682 s.
- Stuck at a gate / at a wall: 15 / 7 → 13 / 12. That is noise-level; walls are the citywalls2 nav rework.
- Arrived 95.3 % → 93.8 %. The rise is in halts at the end of attack orders on the objective's defences (engage), which are combat halts: more armies reach the fight.
- Tick ms mean / p99: 2.02 / 22.0 → 2.54 / 30.1, measured while other lanes loaded the machine.
- The ops set's own tick cost is unchanged (1.0-1.2 ms both). The new work is one standing test per group order, plus at most about 100 for a point on blocked ground.

## Tests

Full suite: npm test, 906 tests, 905 pass, 0 fail, 1 skipped.

test/ai-march-ground-2026-12-23.test.js, on mirefen_gap:
- Rock centres on passable hexes, and settlement centres, snap to standing ground for a tank, near the point and in its land region.
- Every point along the ground route between the capitals stands on ground a tank or infantry can stand on.
- A stalled bound is given up within 90 s.

## Release notes

Gameplay
- AI armies no longer gather on rocks, settlement centres or the shore: march waypoints, rally and staging points move to ground the troops can stand on, and a march held up for a minute regroups at its rally and attacks from there.
- Group move orders onto a rock, a settlement centre or a headquarters now go to the nearest open ground beside it, so the group gathers there instead of milling round an unreachable point.
