# Late-game lane (fb/lategame, 2026-12-19)

User (2026-12-19): "Over time, the troop caps should increase past 300 to speed up the late game and the AI should become
more aggressive and have better pushes and waves."

Status: **partial**.
- The supply growth, waves and team offensives are done.
- The two Final Assault reversal issues the AI behaviour lane flagged are fixed.
- The match-length target is **not met**. Compass Rose now sits inside 30–45 min (median 45.1, was 62.4). Iron Front
  got longer (median 60.6, was 55.1, with 3 unfinished).
- `feature/unity-client` (eab00a4, the AI behaviour pass) is merged in. One conflict, in the probe timer in
  `actionAIAdaptive`, was resolved by keeping both changes.

## 1. Supply limit that grows (done)

### The curve

`actionProduction.SUPPLY_GROWTH = { start: 1200, every: 180, step: 30, bonus: 240, budget: 4000, income: .08 }`

- From minute 20 every civ's army limit rises by 30 every 3 minutes.
- Tier III goes 300 → 330 (min 20) → 360 (23) → 390 (26) → 420 (29) → 450 (32) → 480 (35) → 510 (38) → 540 (41).
- Earlier tiers rise by the same amount.
- The match-wide limit is `budget / players`, so with 8 players the most is **500 each**. 8 × 500 = 4,000 capacity units:
  - **Typical:** about 0.35 units per capacity, so about 1,400 units.
  - **Worst case:** every unit a one-capacity drone, 4,000 units.
  - Either way it stays inside the 8,000-unit scale target.
- The lobby `armyLimit` default went from 400 to 600, so it does not cut the growth off.

### Why war production

The AI runs showed late armies of only 40–60 units per player, far below the old 300 limit. Income held armies back, not
the limit. So each raise also adds **+8% income** (`warProduction`, materials and energy, up to +64%), the same for everyone.

On its own (variant F: the baseline AI with only the economy change) this left Iron Front unchanged (49–61 min, 6 seeds).
With the AI changes it is what lets late armies grow: 118–130 units per alive player after minute 55, against 59–86 before.

### Visible to players

- **Notification** when the limit rises: "Supply limit raised to 360, war production +16%. Next raise to 390 at minute 26."
  It goes to human players only, and `game.supplyStage` (a `GAME_LATE` field) stops repeats.
- **Snapshot:** `econ.capacity` gains `nextAt` and `nextLimit`. These are additive and older clients ignore them. The HUD
  number already read `capacity.limit`.
- **HUD:** the command-capacity breakdown (`Hud.Shell.cs CommandBreakdown`) shows "Supply limit rises to N at mm:ss".
- Blight horde matches (no limit) are unaffected.

### Files

`actionProduction.js` (curve, `eraLimit`, `nextSupply`, `supplyStep`, `warProduction`), `actionBases.js` (income
multiplier, one line), `actionGame.js` (default `armyLimit`, `GAME_LATE`, the supply step on the victory task),
`Hud.Shell.cs`.

## 2. AI aggression, waves and pushes (done, tuned in rounds)

The new module is `server/sim/actionAIWaves.js`.

### Aggression curve

- `tempo(game)` runs from 0 at minute 20 to 1 at minute 30.
- With it, breathers shorten (×(1 − .6·tempo)) and consolidation shortens (×(1 − .5·tempo)) (`actionAIAdaptive`).
- `ADAPT.free` 2100 → 1800: the beats no longer hold an attack after minute 30.
- `SHIELD.fade` [2100, 2700] → [1800, 2400].

### Waves

- Reinforcements of a late operation used to walk to the front one at a time. Now they gather at the staging point (the
  factories' rally) and go forward as a **follow-up wave** of 8–18, or after 70 s.
- A released member is never called back (`op.wave.out`).
- Every wave is logged in `p.waves`: time, size, and kind (main, final or follow-up). `tools/action-balance.mjs` reports it.

### Team offensives (4v4)

- Late, a team converges on its lead AI's objective (`teamBias`, rank −40·tempo).
- The highest seat of three or more AIs **feints** at another base.
- An AI with 60% of a push ready joins a teammate's push that started in the last 40 s (`teamPushing`). This also cuts
  a breather short, so the prongs step off together.

### Composition

The combined-arms mix (`compositionPick`, AA by enemy air, counters) was already in place and is unchanged. Waves carry
whatever the facilities trained, which is that mix.

### Sieges that finish

- **Late siege factor** (`SHIELD.late`): structures take up to 1.6× damage from minute 35 to 45, applied through
  `civ.siegeShield` (`actionCombat` now applies values above 1).
- **Rubber band fades** (`ADAPT.band`): the trailing side's skill boost fades over minutes 35–45. Two-against-two remnants
  of 4v4s had ground on past minute 75, held level by the band.

### Finding the last bases

Traced on Compass Rose seed 2: one rival on a single base the winners had never seen survived 20 minutes against two
110–137-unit armies.

- From tempo 1, a rival down to two bases or fewer, with none of them known, has its headquarters sites presumed as
  objectives (`presumeBases`).
- With no enemy base known, a 30+ army hunts before it expands (`huntFirst`).

### Kept unchanged

The early game: raids, probes, the opening, and the closing bars before minute 20.

### Tried and dropped

Measured on Iron Front, 10 seeds each:
- teammates spreading over bases once they had won the field;
- moving the first base the army could take to the front of the objective list;
- presuming any rival ruin rebuilt.

These were the v3/v4 experiments. Iron Front's median went 57 → 70 with them; Compass Rose did not gain. Single removals
in isolation runs stayed at 63–70, all within seed noise.

## 3. Final Assault order reversals (fix for the AI behaviour lane's finding)

`tools/ai-behaviour-probe.mjs twin_rivers,mill_crossing,crossroads,saltmarsh_estuary 1,2 35`, 8 matches, about
27.5k unit-minutes:

| | pre (merged tree, before fixes) | after |
|---|---|---|
| Reversals per 100 unit-min | 6.36 | **4.48** |
| Final Assault reversals | 300 (7.1% of 4,253 FA goal changes) | **254** (6.1% of 4,160) |
| Free-unit reversals | 1078 | 667 |

An intermediate build without the wave-release fix measured 393 Final Assault reversals. The causes came from
`tools/ai-pingpong-trace.mjs` on crossroads 1 and twin_rivers 2:
- **Wave release:** released follow-up units still behind the body were held again and sent back to the staging point.
  Fixed: never re-held.
- **One bad exchange:** a force beaten on one reading went back to its rally and forward again 25 s later. Fixed: it
  must be beaten at two checks at least 5 s apart; the regroup is 40 s, and the approach regroup goes 20 → 35 s.
- **Guard drafting:** the home guard drafted Final Assault troops every 10–20 s. Fixed: it no longer does
  (`actionAI`, one condition).
- **Combat-driven reversals:** `needsOrder` now treats a unit's `tacticalResume` goal as its goal, so a unit in a cover
  move or pull-back is not re-ordered.

## 4. Match length (20 seeded 4v4s, both maps × seeds 1–10, 75-min cap)

`node tools/action-balance.mjs iron_front,compass_rose 1,...,10 75 --teams=0,0,0,0,1,1,1,1`

| | before (5a0267b) | after (bc88bfd) |
|---|---|---|
| Median, all | 56.1 | **52.9** |
| Quartiles | 48.5–62.4 | 45.1–60.6 |
| Over by minute 15 | 0/20 | 0/20 |
| Unfinished | 2 | 3 |
| Compass Rose median (lengths) | 62.4 (40,41,44,55,61,62,64,67,75,75) | **45.1** (32,38,42,44,44,45,45,49,60,69) |
| Iron Front median (lengths) | 55.1 (47,48,49,49,50,55,56,58,62,63) | 60.6 (47,52,53,55,57,61,64,75,75,75) |
| Units per alive player, min 40 / 50 / 60 / 70 | 52 / 55 / 67 / 75 | 72 / 101 / 118 / 122 |
| Peak units, one player | 159 | 202 |
| Peak units, whole match | 446 | 638 (of the 8,000 target) |

Eliminations by 10-min bucket:
- before: 10: 7, 20: 17, 30: 20, 40: 24, 50: 14, 60: 8, 70: 1
- after: 10: 5, 20: 17, 30: 22, 40: 25, 50: 13, 60: 5, 70: 1

Waves (after): 87 per match. 46 main, 674 Final Assault and 1,021 follow-up waves over 20 matches. Mean wave size by
match minute:

| Minute | 20 | 25 | 30 | 35 | 40 | 45 | 50 | 55 | 65 | 70 |
|---|---|---|---|---|---|---|---|---|---|---|
| Mean size | 19 | 14 | 17 | 17 | 19 | 26 | 27 | 33 | 28 | 49 |

Pushes grow with the supply limit.

Caveat: the "before" run predates the merge of the AI behaviour pass; the "after" run includes it.

### Still open

Iron Front's long, single-lane fronts. The traces show both teams in Final Assault for 20–30 minutes: four 85–145-unit
armies march 60–250 tiles to one base while the other front holds.

The next levers would be outside AI tempo constants:
- headquarters durability per tier;
- the elimination rule (a civ on one base);
- or a shorter approach on that map.

Variance is large (single seeds swing 45 → 72 between builds), and 20 matches take about 75 minutes of wall time on this
machine.

## 5. Performance

- **Unit count:** a 4v4 peaks at 638 units now (446 before), far under 8,000.
- **AI cost:** the new AI code is O(force) per plan; there are no per-tick hot-path allocations.
- **Snapshot:** two numbers added to the 1 Hz econ capacity object; no per-unit traffic.
- **Late-game bench** (`tools/late-game-bench.mjs compass_rose --minutes=50 --window=10 --seed=4 --census=off`, 8 AI),
  tick ms in the last window (minutes 40–50):

  | | units | p50 | p95 | p99 | max | mean | ticks >50 ms |
  |---|---|---|---|---|---|---|---|
  | before | 262 | 4.17 | 20.88 | 40.87 | 157 | 6.55 | 29 |
  | after | 362 | 6.90 | 30.86 | 45.53 | 109 | 10.32 | 37 |

  Cost per unit is about the same (0.025 → 0.028 ms mean per unit), and navigation leads (4.25 ms). The rise comes from
  the bigger late armies, not from the new AI code: `ai` stays at 0.85 ms.
- `tools/scale-bench.mjs` was not rerun. It spawns fixed unit counts, so the supply limit and AI tempo do not change
  what it measures.

## Verification

- **Tests:**
  - `test/lategame-supply-waves-2026-12-19.test.js` (new, 8 tests): curve, budget, notification, tempo, team focus and
    feint, follow-up waves, track-down and hunt, late siege factor.
  - Full `npm test` after the last merge of feature/unity-client (82fea5f): 703 tests, 702 pass, 0 fail, 1 skipped; the
    load test passes. One earlier run failed `spectator-delta` (a worker timing test) under machine load; it passed 3 of 3 runs on its own.
- **Unity:** batch compile of the worktree's `unity` project under the editor lock: 0 `error CS`, exit code 0.
- **Play Mode, to check:**
  - At minute 20 the note "Supply limit raised to 330, war production +8%..." appears.
  - The HUD command chip reads x/330.
  - The capacity popover shows the next raise.

## Release notes

### Gameplay
- From minute 20 the supply limit grows by 30 every 3 minutes, from 300 up to 540 (500 in 8-player matches). Each raise also adds 8% to your income, so late-game armies get bigger and are rebuilt faster.
- Late in a match (from minute 35) structures take more damage, so long sieges end instead of dragging on.

### AI
- AI attacks late in a match come in waves: reinforcements gather and go forward together instead of walking to the front one by one, and the next wave arrives before you have recovered.
- In team games, allied AIs join each other's offensives late in a match, converge on one of your bases and send a feint at another. Their breathers between pushes get shorter as the match goes on.
- AI armies that have won the field now hunt down a beaten rival's last hidden bases instead of wandering off to take empty sites.
- AI troops in a final assault no longer swing back and forth between orders: they hold on through a single bad exchange, stay with the attack instead of being pulled into home guard duty, and keep their cover moves.

### Interface
- The supply limit's popover shows when the next raise comes, and a notice tells you each time it rises.
