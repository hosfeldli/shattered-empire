# fb/necks: vehicles in narrow ground (2026-12-24)

Branch fb/necks from feature/unity-client 5d99b8e8 (with fb/aisiege), with fb/endgame (01adf605) merged in before the final
measurements. Server only: `server/sim/actionOrders.js` (vehicle slide), `server/sim/actionNavigation.js` (neck price),
`tools/path-probe.mjs` (trace fields), `test/necks-2026-12-24.test.js`.

## What the open-ground episodes were

aisiege's trace was re-run on the baseline (path-probe, 4 maps x seeds 1-6, 40 min, `--trace`): 169 episodes of 8 s or
more, 94 of them on open ground. The probe's trace now also records, for each episode, the hexes beside the unit its class
cannot enter (`imp`), whether its hex is road-only for it (`ro`), its clearance, what holds it on the way to its next
waypoint (`ahead`: terrain, a structure / rock / wreck, or other units) and how far its hull faces off that way (`off`).

- **No episode was in a road-only hex** (`ro` false in all 169), so cuttings and bridge lanes were not the jam.
- **Hex-level one-cell necks hardly exist.** A step whose two shared neighbours are both ground a vehicle cannot enter
  (the way is one hex edge, 1.0 wide: tanks pass single file) occurs 0-8 times per map at match start on 16 of the 17
  2-player-and-up maps (stepping_stones 30, twin_continents 16), and **none of them lies on a road** on any map. No stuck
  episode was within a hex of one. So there was nothing on a main road or lane to widen at world generation (fix 2):
  no map generator change was made.
- **The jams were vehicles pressed against things they cannot stand on**: in the baseline's open-ground episodes, 33 had
  terrain ahead (lone scout buggies and columns grinding into a jagged cliff foot, `imp` 2-5, blocked 60-80 ticks) and 21
  a structure (barricade lines on roads, facility corners), 40 other units. A vehicle cannot sidestep: its sidesteps only
  turn by `turnRate * dt`, so with every step into the edge refused it sat until the stuck ladder ghosted or replanned it.

## Changes

1. **Neck pricing (fix 1).** `nav.neck(t, n, def)`: the step t -> n is a one-cell neck when both hexes the two share as
   neighbours have infinite centre cost for the class (road-only ends excluded: bridge and cutting lanes are single file by
   design and keep their price). Vehicles pay `NECK_COST` = 3 more for such a step, in `stepCost` (A*, strategic, coarse
   cost) and in the flow-field build (the inlined step price), so a column takes a detour of up to about three hexes
   instead. Infantry pay nothing. Read from the cached centre costs: no new cache, no invalidation change.
2. **Slide (fix 3).** In `unitMotion`, after the sidesteps, a vehicle whose first step's ground test failed (`ground0`:
   terrain, a structure, a rock, a wreck, a closed gate) and that is not reversing or backing out moves `.75` of its step
   at `SLIDES` = .5, .85, 1.2, 1.45 rad either side of its way (the side its hull already leans to first) onto the first
   point `steerAllowed` accepts, and turns toward it. Never through ground or bodies; a vehicle held by other units alone
   does not slide (push-past handles a crowd). Counted as `stuckStats.slide` (declared in the literal).

   A first version slid only along terrain (impassable cost under the body): 169 -> 114 episodes, open 94 -> 50, river /
   ford 11 -> 0, terrain-ahead 33 -> 0. Extending it to any ground block gave 169 -> 34 and is what ships.

## Base courts

The baseline's 50 court episodes: 47 vehicles, 49 in their own base, ahead units 45 / structure 5, mostly within 1 of a
depot, power plant, barracks or headquarters. With the slide the courts fell to 15 (on the merged tree). Of those, 8 are
held by other units and 7 by a structure; several are field guns and AA at `near` -0.08 to .2 of a power plant or depot,
i.e. standing in or against a facility's footprint (a facility laid where they stood); their way out is the existing
escape rung. That is a placement question, not a nav one, and was left alone.

## Measurements

Path probe, twin_rivers, fortress_pass, serpentine, mirefen_gap, seeds 1-6, 40 min cap (3 workers each, run side by side):

| Tree | orders | arrived | stuck 8 s+ | held s total | open | court | river/ford | gate | wedged veh-s | tick ms | p99 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 5d99b8e8 (aisiege) | 60297 | 90.2 % | 169 | 1605 | 94 | 50 | 11 | 11 | 286 | 2.07 | 55.8 |
| + slide (terrain only) + neck | 58930 | 90.8 % | 114 | 1083 | 50 | 53 | 0 | 10 | - | 2.10 | 57.8 |
| + slide (any ground) + neck | 56223 | 94.1 % | 34 | 349 | 14 | 19 | 0 | 0 | 107 | 1.73 | 47.2 |
| 01adf605 (endgame) | 54463 | 91.2 % | 177 | 1687 | 105 | 54 | 11 | 8 | 273 | 1.43 | 26.6 |
| **fb/necks (merged)** | 54548 | **94.0 %** | **36** | **346** | 18 | 15 | 3 | 0 | **67** | 1.36 | 23.3 |

Stuck-ladder rungs, endgame -> merged: ghost 5199 -> 3358, laneHop 1836 -> 319, replan 857 -> 312, localReplan 613 -> 203,
wreckPass 506 -> 56, escape 92 -> 4, wedge 49 -> 19, pushPast 10620 -> 9644; slide 18525 over the 24 matches.

48-match pacing set (4 maps x seeds 1-12, 40 min, ops runner as in citywalls4; aisiege's 33 reproduced exactly on
5d99b8e8, endgame's 36 exactly on 01adf605):

| Tree | ended | mean of ended | mean of all | under 25 min |
|---|---|---|---|---|
| 5d99b8e8 (aisiege) | 33 / 48 | 33.9 | 35.8 | 0 |
| 5d99b8e8 + necks | 32 / 48 | 32.7 | 35.1 | 1 |
| 01adf605 (endgame) | 36 / 48 | 33.5 | 35.1 | 0 |
| **fb/necks (merged)** | **35 / 48** | 32.9 | **34.8** | 1 (fortress_pass s1, 24.8 min) |

The set is chaotic per match (the same seed moves by up to 10 min either way between the two trees: twin_rivers s1 28.5 ->
39.4, mirefen_gap s1 36.9 -> 26.9), so 35 vs 36 is within its noise; fortress_pass matches ran a little shorter overall
(faster columns). The 24.8 min match is fortress_pass s1 (28.5 on endgame). No AI, cost or HP knob was touched.

Scale bench (8 civs x 1,000 units, 4,000 buildings, 256 map, 60 s, worker): endgame step 137.6 ms mean / 218 p99,
interval 168 ms, sim speed 0.988; fb/necks step 141.0 / 255, interval 172, speed 0.978; unitMotion 43.1 -> 43.5 ms a
tick, path 4.4 -> 3.7, ghost 2329 -> 1285, slide 5817. Within run-to-run noise of this bench (a few %).

## Release notes

- Vehicles pressed against a cliff, a riverbank, a building, a barricade or a wreck now slide along it instead of grinding to a halt. Columns get round base corners and jagged hill edges without stalling.
- Vehicle routes avoid one-hex gaps between impassable ground when a short detour exists, so columns no longer funnel single file through them.

## Not done

- Fix 2 (widening necks on main roads at world generation): no road runs through a one-cell neck on any map, so there was
  nothing to widen.
- Units stuck inside a facility's footprint in their own court (see Base courts).

## Tests

`npm test` once at the end: 920 tests, 918 pass, 1 skipped, 1 failed: nav-soft-obstacles "a one-hex chokepoint between
lakes jammed by wrecks", whose precondition asserted a tank had no route at all. The gap is a one-cell neck, so the coarse
search now prices the way round the lake wall's end within reach and returns it. The precondition now asserts that no
route goes through the hulls; the rest of the test (the mixed column gets through, nobody gives up) is unchanged and the
file passes (5 / 5). New: test/necks-2026-12-24.test.js (neck geometry and price, a column routing round a neck, a tank
sliding along a cliff). `npm run test:load` (skipped by the failure) run after: 1 / 1 pass.
