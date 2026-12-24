# Combined check 2: walls in AI matches (fb/combined-check2, 2026-12-23)

Tree: feature/unity-client 37b8d8e3, then 988694f4 merged in (heli, bodycam4, citywalls, foliage2).

## Checks

- npm test: 902 tests, 901 pass, 0 fail, 1 skipped (before the fix and after it).
- Unity player build of the merged tree including foliage2: 0 errors, Result: Success.

## AI probe

`tools/path-probe.mjs`: 16 AI-only matches (seeds 1 and 2, 40-minute cap).
- 2-player maps: twin_rivers, fortress_pass, serpentine, mirefen_gap.
- 4-player maps: crossroads, highland_fork, saltcliff, citadel_hill.
- The probe now also reports, per match: stuck units at a wall or gate, the walled bases and how many fell, wall pieces built and destroyed, siege unit-seconds (units whose target is a wall piece), and whether the match ended.

| | pre-walls (bf5a9f2) | walls (37b8d8e3) | walls + fix |
|---|---|---|---|
| arrived / halted short / gave up | 95.4 / 4.6 / 0.0 % | 95.2 / 4.8 / 0.0 % | 95.2 / 4.8 / 0.0 % |
| stuck episodes (8 s+), total s | 163, 1577 | 183, 1696 | 191, 1800 |
| stuck at a gate / at a wall | - | 11 / 5 | 27 / 8 |
| wedged vehicle-seconds | 599 | 628 | 607 |
| matches ended (2-player) | 7 of 16 (6 of 8) | 4 of 16 (3 of 8) | 4 of 16 (3 of 8) |
| siege unit-seconds | - | 15,693 | 6,311 |
| walled bases fell (of walled) | - | 22 of 76 | 21 of 81 |

**The stall.**
- In twin_rivers seed 2 an army sat at a walled base from minute 25 to the 40-minute cap.
- The defender mended each breach at once. Its new piece is a construction site, which does not block, but counted as closed. The attackers' breach order therefore went back to the gate while the gap stood open.
- Troops assault-moving in kept shooting the standing pieces round the gap, which were the buildings in range.

**The fix** (`cityWalls.wallOpen` and `openGaps`, `actionCombat.acquire`):
- A ring with a stretch that no finished piece covers is open.
- An open ring is not breached: the AI storms in.
- An open ring's pieces are no target of opportunity, unless a unit is ordered to attack one.
- In the same match the base fell at minute 31 and the next siege began.
- Across the 16 matches, siege time fell by 60 %.

**Still open (balance, not pathing).**
- 2-player matches end less often than before walls: 3 of 8 against 6 of 8. In the open 2-player games the attackers seldom reach the walled bases (in serpentine seed 2 there were 58 siege unit-seconds and no wall fight to speak of). The wall's cost and levels and the AI's mending make bases more durable, and the armies are smaller.
- Stuck units at gates rose from 11 to 27 episodes. A unit whose goal is inside still takes the gate route and attacks the gate even when a breach is open elsewhere. Making the planner treat hostile gates as shut while a breach exists would need a change to navigation.

**Foliage hand-off** (4 players, seed 9, 50 min; their aisim on this tree):
- `routeRefused` is the route budget's deferral, not a failed route. With forest masses on there were 283 deferrals at a mean of 0.65 s (2.6 s at most). With them off there were 81 deferrals. Forests make each search costlier, so more requests wait a tick or two. No route failed in either run.
- The "45 s stuck" engineers were not stuck. They stood 0.02 to 0.1 from their goal, repairing a unit (job `u…`). Their probe counts any unit with a goal that does not move.
- The other "stuck" units in that count were aircraft, one-way drones and deployed artillery.

## Release notes

Gameplay
- Armies storming a breached city now go through the gap instead of shooting the wall pieces around it, and a breach that is still being mended counts as open, so sieges of walled cities no longer stall.
