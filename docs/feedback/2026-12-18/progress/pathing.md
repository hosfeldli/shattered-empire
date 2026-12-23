# Pathing in recent games (fb/pathing, 2026-12-23)

The user: "Check recent pathing issues in games to make it better."

## Evidence

**Prod telemetry** (`se_telemetry.server_match_minute`, last 21 days, 40 matches, human and AI):

| Server version (from) | Matches | Route failure rate | Gave up (stuck ladder) |
|---|---|---|---|
| 1142373 (12-23) | 6 | 0.18 % | 4 |
| 7353abf (12-21) | 3 | 0.12 % | 40 |
| 5f93e3f (12-21) | 3 | 0.02 % | 2 |
| eeb8971 (12-14) | 12 | 0.15 % | 14 |
| 5e57ceb (12-14) | 10 | 1.31 % | 1,714 |

- The bad period was 5e57ceb, which has since been fixed. Most of its give-ups (1,495) came from one 4-AI Blight match on hollow_vale, along with 10,198 'fine' route failures.
- Since 12-19 the matches with give-ups are:
  - 8c65de: random 232 map, 8 AIs, 39 give-ups, 229 repeat stalls;
  - 61388b: stepping_stones, one human, 31 give-ups;
  - e1f603: mill_crossing Blight, 4 give-ups, 113 fine failures in 9 minutes;
  - e61a5e and 0bc8a4.
- Only 8c65de has a match save (`gs://stem-471602-se-snapshots/matches/8c65de.json.gz`).
- Telemetry had no per-order signal (arrival, time, detour), so I built a probe for that.

**Probe.** New tool `tools/path-probe.mjs` follows every ground move order to its end, through a probe hook, `actionOrders.PATH_DIAG`, which is off in play. It runs:
- Adaptive-AI matches on 10 maps, chosen for the worst prod matches plus two 8-player maps;
- seeds 1 and 2, 30 minutes each;
- the 8c65de save, run on for 30 minutes from where it was saved (minute 101, 460 units, a bridge end full of wrecks).

For each order it records:
- outcome: arrived within 1 + 2r of its goal, halted short, gave up, superseded, or died;
- the time ratio: time taken against the straight line at cruising pace;
- the detour ratio: distance driven against the straight line, for orders of 6+ with no combat;
- stuck episodes: 8+ s with a goal, no combat, and under .15 moved per second. For each it notes where (bridge, river, base court, forest, open) and how crowded;
- who halted a unit that stopped short.

Engineers are counted apart, because their job logic ends most of their orders.

What it found:
1. **Engineers gave up far jobs halfway.** The "stuck on the way" clock was 45 s from picking the job. An engineer cruises at about 0.54 u/s, so any job more than about 24 away was dropped on the way, and the engineer turned back and picked another job. This happened 1,026 times in 21 matches (20 away on average), and was the largest cause of orders ending far from their target.
2. **A unit held by a wreck and a body at the same time never pushed through.**
   - The wreck pass counts only ticks held by a wreck alone, and the body pass only ticks held by bodies alone.
   - With both in the way, for example a column queued through a wreck pile at a bridge end, it waited 6-12 s for the stuck ladder's escape rung.
   - On the 8c65de save, a field gun, an armoured car and tanks stood 60-120 ticks each at the bridge end. The hex there held four buggy wrecks, a missile battery and an air-defence wreck, plus an idle self-propelled gun.
3. **Wheeled vehicles wedged nose-in.**
   - A wheeled vehicle at rest turns at the 0.1 rad/s floor. Where it cannot back out (between a barracks and an airfield, or with a crowd behind) it crept round for 20-40 s, longer when a replan flipped the side it turned to.
   - One probe trace: an armoured car held 22 s at a base court, yaw moving 0.07 rad/s, back-out never possible.
   - The probe counted 1,312 vehicle-seconds of vehicles held 3 s+ facing away from their way.
4. Smaller items, not changed:
   - AI halts (actionAIOps recalls and regroups) and the near-arrival rules account for most other short halts.
   - 30-40 orders whose path ran out far from the goal were fallback routes to unreachable goals.

## Changes (server sim)

- `actionEngineers.js`: an engineer's 45 s "stuck on the way" clock starts once its trip should be over, at its cruising pace beyond the first 30 s. Near jobs keep the 45 s limit; far ones keep the job for the trip.
- `actionOrders.js` `PUSH.both = 40`: held 40 ticks by a wreck and a body together, a unit passes both, as it already did for each alone. This comes after the single-obstacle rules (12 / 25 ticks) and before the escape rung (90).
- `actionOrders.js` `WEDGE_TURN = .6` rad/s: a wheeled vehicle held 6+ ticks with 0.6+ rad of heading error, and not backing out, shuffles round at 0.6 rad/s instead of 0.1. Bodies are circles, so turning never collides, and the back-out rule still goes first when there is room behind.
- Telemetry: `game.navStats.moves` counts `started`, `arrived` and `short` for ground move orders, so `nav_counters` gets `moves.*` each minute. This gives an arrival rate per match. The goals are held by identity in `nav.orderGoals`, a WeakSet, so chase spots never count. The cost is a few operations per order. Documented in `docs/TELEMETRY.md`.

## Before / after (probe, 21 runs: 20 matches plus the 8c65de save twice; baseline = this branch's parent with the probe hook only)

| Metric | Before | After |
|---|---|---|
| Army orders arrived (of ended) | 97.3 % | 97.6 % |
| 8c65de late game: arrived / gave up / orders stuck 8 s+ | 90.4 % / 1.2 % / 3.1 % | 94.0 % / 0.0 % / 2.0 % |
| Engineer orders arrived | 87.7 % | 92.7 % |
| Engineers dropping a job on the way (45 s clock) | 1,026 | 0 |
| Stuck episodes (8 s+): count / total seconds / p90 seconds | 387 / 4,608 / 18 | 344 / 3,417 / 12 |
| Stuck at bridges | 26 | 20 |
| Wedged vehicle-seconds (held 3 s+ facing away) | 1,312 | 1,046 |
| Stuck-ladder give-ups | 9 | 4 |
| Detour ratio, median / p90 | 1.02 / 1.14 | 1.02 / 1.16 |
| Time ratio, median / p90 | 1.19 / 1.72 | 1.20 / 1.74 |

Detours are already near straight-line, and no map shows long detours. The time ratio is mostly convoy pace (a group moves at its slowest member's pace) and traffic, and is unchanged.

**Tick cost.** All runs single-worker on the same machine, interleaved base / new.

| Bench | Before | After |
|---|---|---|
| iron_front, 8 AIs, 20 min (ms a tick per 1,000 units) | 10.42 / 10.32 | 10.24 / 10.63 |
| 8c65de save, 8 min, 460 units (ms per 1,000 units) | 18.72 / 18.41 | 17.66 / 17.36 |
| scale-bench 8,000 units / 4,000 buildings, 40 s: step mean / navigation / unit motion (ms) | 211.8 / 56.2 / 47.9 | 211.2 / 56.8 / 48.5 |

These are within noise. The late-game save is about 5 % cheaper, because fewer units sit retrying.

No captures: nothing changed on screen beyond units moving on sooner.

## Not changed / caveats

- Body-cam WASD drive: vehicles stop at obstacles rather than path round them (the units agent's caveat). This is direct drive, not the pathfinder, so I left it to the units lane. These fixes don't touch it.
- 61388b (stepping_stones, one human, 31 give-ups) has no save, and human orders aren't in telemetry. The new `moves.*` counters, together with `stuck.gaveUp`, will show whether human matches still lose orders.
- Engineers still drop jobs that turn dangerous on the way (by design, engineer safety 2026-11-19); this happens about 2,500 times in 21 matches.

## Test

`test/pathing-2026-12-23.test.js`:
- an engineer sent 28 away keeps its job past 48 s; the baseline dropped it at 45 s, 6.6 away;
- telemetry: 3 orders begun and 2 arrived, with a superseded order not counted;
- a wheeled vehicle boxed in a one-hex pocket gets out and arrives (a guard; the back-out rule frees this pocket too);
- the PUSH.both ordering.

## Release notes

Pathing
- Engineers sent to distant jobs now finish the trip: they no longer give up halfway after 45 seconds, turn back and pick another job.
- Units held by a wreck and other units at the same time, such as a column queued through a wreck pile at a bridge end, now push through in about 4 seconds instead of standing for up to 12.
- Wheeled vehicles wedged nose-in between buildings, or against a crowd with no room to back out, now shuffle round in a couple of seconds instead of creeping round for 20-40 seconds.
