# AI follow-up pass (lane fb/aifollow, 2026-12-19)

This pass follows the AI behaviour pass (fb/aibehave, progress/aibehave.md). The user asked for AI that is "fun and balanced with no weird behavior". This pass fixes the weird behaviours the first pass left open:

- vehicles wedged at their own factory or base centre;
- expansion troops walking out one at a time;
- the drop in Fighter Jet kills.

It also fixes the largest new issue the probes found.

Branch `fb/aifollow` was cut from `feature/unity-client` at 8c29f4b. feature/unity-client was merged in twice: once at dfb2850 (visfix), then at 005b7e8 (the late-game lane, with bigger late armies and AI waves).

## Method

- `tools/ai-behaviour-probe.mjs` (from the first pass) now also records:
  - jet kills by target type (`jetKill`);
  - lone air defence by job (`aaAloneRole`).
- `tools/ai-stuck-trace.mjs` (new) runs one AI match. For every stuck episode it logs:
  - the unit, its job, and its order and path;
  - the nearest own building;
  - the movers around it;
  - which ways it could step (a 16-direction ring);
  - its heading against the waypoint.

  `--watch=id:from:to` logs one unit every tick. `--iso` logs isolated units with their job, their mates and the march state.
- Data sets: all 25 maps × seeds 1 and 2, 35 game-minutes, Adaptive AI. These are the same seeds as the first pass.
  - **Before** is 8c29f4b. It reproduces the first pass's "after" figures exactly.
  - **After** is this branch without the merges, measured on the same base.
  - The **merged** pair was run again after the late-game merge: feature/unity-client 005b7e8 against this branch's HEAD.
  - **Pre-pass** is 5a0267b (before fb/aibehave). It was run again with the new jet breakdown for item 3.

## 1. Vehicles wedged at the factory exit or base centre (done)

**Cause.** A wheeled vehicle turns from rest at only 0.1 rad/s (motion pass: it rolls round instead of turning on the spot). Technicals and scout buggies come out of the headquarters, and idle units gather at the base centre (stragglers, recalls). These vehicles parked in the headquarters court nose-in against the main block or a side wall. Armoured cars did the same at motor works fronts and next to bunkers. When the next waypoint lay behind or beside the vehicle:

- every step pressed into the wall;
- blocked units only try every other tick, so the vehicle turned at half that rate;
- the stuck ladder's escape and replan waypoints kept flipping the side it turned toward.

The result was 30–40 s wedged (traced tick by tick in crossroads seed 1: 9 episodes). `pinned()` never fired because sideways steps were open, so the unstick rung never ran.

**Fix** (`server/sim/actionOrders.js`, `BACK`). A wheeled vehicle that is:

- held for 6 ticks;
- more than 0.6 rad off its heading;
- with open ground behind it;

now backs out in a three-point turn. It reverses at half pace for up to 1.8 s while its nose swings toward the way it wants to go. It stops once it faces within 0.3 rad, or when it backs into something, then drives on. There is a 1.5 s cooldown.

- New unit field: `backUntil`, added to `UNIT_KEYS` and `makeUnit`.
- This is server only, with no snapshot change. The client already draws reversing (velocity against hull yaw).
- Stragglers now rejoin a base 3.5 tiles out at its edge on their side, not at the HQ centre (`regroupStragglers`, `STRAGGLE.edge`).

**Result:** stuck episodes over 30 s fell from 303 to 8 (after) and from 235 to 12 (merged). Crossroads seed 1 went from 9 to 0. Iron_front went from 4 to 1, and that one is a short stall, not a wedge.

## 2. Expansion troops walking one at a time (done)

**Cause.** `secureSite` sends the three capturers nearest the zone first, and the escorts on their own 12 s timer, each from wherever it stood. `troopsFor` also tops the group up as units leave the factories. Expansions therefore crossed the map as a string of single squads.

**Fix** (`server/sim/actionAI.js`, `marchTogether`, `MARCH`). Troops more than 11 tiles from the site first muster:

- where most of them already stand, if that crowd is out in the field or already past the base edge;
- otherwise 5 tiles out from the base nearest the site, on the side facing it.

When 70% are there, or after 35 s, the batch leaves as **one group order**: a convoy at its slowest member's pace, to a staging point just short of the zone. Units that join later follow in batches of three. Only troops already near the site are handed to `secureSite`, which works as before.

Other rules:

- A unit already further along than the muster is never walked back to it.
- A site within 18 tiles of a base is walked to directly.
- The plan's progress clock is kept while the march musters, so the expansion does not time out on the walk.
- If nobody musters within 90 s, the old behaviour takes over.

**Blight pre-wave fix, found while tuning.** In co-op Blight the last 15 s before a wave already pulled the army to the gate, but the planner still ran operations. An expansion sent its troops out every plan while the hold pulled them back (3 s order flips at saltcliff). That window now holds like the wave itself and runs no operations (`blightPre`). Saltcliff seed 1 reversals went from 253 to 51.

**Result:**
- isolated-unit episodes fell from 1954 to 1588 (after) and from 1859 to 1419 (merged);
- isolated episodes in the Expanding job fell from 968 to 635 and from 817 to 550;
- crossroads seed 1 isolated episodes went from 39 to 25.

## 3. Fighter Jet kills per jet-hour (investigated: not a regression; improved anyway)

The first pass did not touch the jets (`actionAIFighters.js` and `airSuperiority.js` are unchanged since 5a0267b). Jet kills by target, over the same 50 matches:

| Target | Pre-pass (5a0267b) | Before (8c29f4b) |
|---|---|---|
| Recon drone | 68 | 19 |
| One-way drone | 13 | 1 |
| Helicopter | 39 | 37 |
| Fighter jet | 25 | 24 |
| Warthog | 13 | 6 |
| Total / jet-hours | 159 / 10.1 h | 88 / 9.1 h |

Kills of the real air threats per jet-hour stayed the same: 7.7 before the first pass and 7.5 after it. The drop is almost entirely recon and one-way drones. The first pass made the **opponent** AI's drones smarter:

- recon drones are rebuilt every 3 min at most, so 290 were built before and 116 after;
- recon drones watch from 7 tiles out;
- drone swarms skip clusters covered by AA, and enemy jets count as AA.

Fewer drones fly into the jets, so the jets had fewer easy kills. That is the opponent playing better, not the jets doing worse.

**Improvement anyway:** jets are meant to be the main counter to air. Before, the hunt only looked near the bases, the front and the AI's own aircraft. Now an enemy aircraft over any of the AI's own ground units hit in the last 5 s is also hunted (`fighterContext` `under`, up to 32 units). This covers expansion columns and pickets strafed by helicopters away from the front.

Result:
- kills per jet-hour went from 9.7 to 15.5 (after) and from 16.8 to 19.5 (merged);
- helicopters shot down by jets went from 37 to 51, and from 41 to 74 merged;
- jet losses held at 36 → 33 and 53 → 58.

## 4. Other probe flags, ranked by frequency (after, same base)

1. **Order reversals: 2.52 per 100 unit-minutes (was 2.75).**
   - Final Assault: 1165 (late-game lane).
   - Free: 1228. About two thirds are on mill_crossing, where they are hive strikes returning to the gate hold after the hive burns. The trace shows the hives destroyed and the members at the hive, so this is intended.
   - Expanding: 1152 (972 before). Expanding churn is 1.5× higher because the march adds a leg, and reversals per goal change fell from 3.1% to 2.4%. The rest is combat-driven: a withdraw, or the tactics pulling a unit back, then the march sending it on. In the merged run, Expanding reversals fell from 892 to 820.
2. **Isolated units: 0.6% of unit time (was 0.8%).** Expanding 635 (later batches), free 325, Final Assault 275.
3. **Moving past enemies under fire: 0.3%.** Mostly wounded units withdrawing in move mode, which is intended (first pass).
4. **AA alone: 5.7% of AA time (was 6.8%).** Spread over the Final Assault, free and wounded jobs. Nothing concentrated.
5. **Stuck: 0.5% of unit time, 8 episodes over 30 s.** Fixed (item 1).

No new weird behaviour shows at a meaningful rate. Economy, upgrades and the building mix are unchanged within noise:
- bank median went from 1320 to 1284;
- R49 upgrades per AI went from 33.5 to 33.9.

## Metrics table

| Metric | Before (8c29f4b) | After | Merged base (005b7e8) | Merged after (HEAD) |
|---|---|---|---|---|
| Stuck share (episodes over 30 s) | 0.7% (303) | 0.5% (8) | 0.6% (235) | 0.4% (12) |
| Isolated over 60 s share (episodes) | 0.8% (1954) | 0.6% (1588) | 0.7% (1859) | 0.6% (1419) |
| Isolated episodes, Expanding job | 968 | 635 | 817 | 550 |
| Ping-pong per 100 unit-min | 2.75 | 2.52 | 3.38 | 3.20 |
| Goal changes per unit-min | 0.769 | 0.872 | 0.776 | 0.898 |
| Idle under fire / moving past enemies | 0.1% / 0.3% | 0.1% / 0.3% | 0.1% / 0.3% | 0.1% / 0.2% |
| AA alone share | 6.8% | 5.7% | 4.5% | 5.8% |
| Jet kills per jet-hour (chasing share) | 9.7 (5.1%) | 15.5 (8.4%) | 16.8 (6.4%) | 19.5 (8.8%) |
| Helicopters shot down by jets | 37 | 51 | 41 | 74 |
| Jets built / lost | 106 / 36 | 91 / 33 | 134 / 53 | 134 / 58 |
| Retreat or break per 100 unit-min | 1.27 | 1.27 | 1.29 | 1.36 |
| Bank median / p90 | 1320 / 2467 | 1284 / 2538 | - | - |

Scale bench (`tools/scale-bench.mjs --ai`; 8 civs, 8,000 units, 4,000 buildings). The merged base and merged HEAD were run interleaved twice:

| Measure | Base | HEAD |
|---|---|---|
| Step p95 (ms) | 209.5 / 211.5 | 204.3 / 208.6 |
| AI ms per tick | 3.46 / 3.62 | 3.50 / 3.64 |
| unitMotion ms per tick | 36.2 / 36.1 | 38.0 / 36.3 |

No regression. The back-out test runs only for a held wheeled vehicle. The march runs once per plan, over the expansion group only.

## Tests

- `test/ai-follow-2026-12-19.test.js` (new, 3 tests):
  - a technical nosed into the HQ back wall leaves the court within 12 s (seeds 3 and 7; it stayed wedged for 30 s and more before the fix);
  - expansion troops muster at the base edge, nobody heads for the site alone, most of the group leaves in one batch, and the batch stays together on the road.
- First-pass tests (`test/ai-behaviour-2026-12-19.test.js`): green.
- Full `npm test` on the merged tree (HEAD includes 005b7e8): 705 pass, 0 fail, 1 skipped; the load test passes (tick p95 17-21 ms).

## Changes

- `server/sim/actionOrders.js`: `BACK` (three-point turn out of a wedge) in `unitMotion`; backing units are not cruisers.
- `server/sim/unitShape.js`: `backUntil`.
- `server/sim/actionAI.js`:
  - `marchTogether`/`MARCH`;
  - the Blight pre-wave hold (`blightPre`);
  - stragglers rejoin at the base edge.
- `server/sim/actionAIFighters.js` and `actionAIAir.js`: the jets' hunt also covers own ground units under fire.
- Tools: `tools/ai-stuck-trace.mjs` (new); `tools/ai-behaviour-probe.mjs` (`jetKill`, `aaAloneRole`).
- No edits in `actionAIOps.js` or `actionAIAdaptive.js`.

## What to check in the final pass

- In Play Mode, watch a technical or scout buggy come out of the HQ and get ordered back past the HQ. It should back up and turn, with no wall-hugging. Check how the reverse reads on the client; it is a server velocity against hull yaw.
- Watch an AI expansion. A group should gather at the base edge and drive out together.
- Run `node --test test/ai-follow-2026-12-19.test.js`.

## Open items

- Final Assault reversals (2874 in the merged run): late-game lane.
- Some Expanding reversals are combat-driven (a withdraw or a tactics pull-back, then the march sending the unit on).
- The Blight hold-then-wave pause still lets an expansion's 85 s progress clock run out during a wave. This is pre-existing.
- last_bastion seed 2 no longer ends at 12 min (it was a Blight overrun); the AIs now last the full 35 min.

## Release notes

**AI**
- AI expansion forces now gather at the edge of their base and drive out to the new site together, instead of trickling across the map one squad at a time.
- AI fighter jets now also go after enemy helicopters and aircraft attacking AI troops away from the front, so jets do more of the work of clearing the sky.
- In Blight co-op, allied AIs stop starting new moves in the last seconds before a wave and hold the gate, instead of sending troops out and calling them straight back.

**Fixes**
- Wheeled vehicles no longer get stuck nose-first against a wall in the headquarters courtyard, at a factory or next to a bunker. They now back up and turn round, three-point-turn style.
- Units sent back to base now gather at its edge rather than squeezing into the headquarters courtyard.
