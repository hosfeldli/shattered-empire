# Lane: pacing, a global economy and pacing pass (fb/pacing, 2026-12-22)

Goal: normal matches against the AI that run 25-40 minutes at the regular difficulty, without a faster early game. The
aimatch lane had found the remaining slowness was global: AI-only matches ran 40-65 minutes on most maps. Its suspected
cause was AIs that are energy-rich and short on materials, with a missile costing 2,160 materials. Design notes:
docs/balance/ECONOMY_PACING.md; code and reasons: `server/sim/pacing.js`.

## Approach
1. **Measure.** New probe `tools/pacing-probe.mjs` runs AI-only matches headless in worker threads. Per seat it records,
   every minute, materials and energy income and stock, army value and units, headquarters held and cities held without
   one, and posture. It also records what was spent (units, facilities, works, eras, the strategic programme), Tier II and
   III times, settlements, missiles launched and when each seat fell. Per match it records units lost per minute (the
   first major battle is the first minute with 1,500+ value lost) and how the match ended. Baseline: 8 maps x 8 seeds,
   100-minute cap, a `git archive` snapshot of this branch's base (5b9d423) run through `--sim=`. Ad hoc traces of single
   matches (per-minute plan state, then 20 s steps through a match's last stretch) found the causes.
2. **Telemetry** (BigQuery `se_telemetry`, December, prod, human seats against AI):
   - Human seats out-earned the AI about 2:1 in the mid game. Median materials income per minute: 994 / 1,322 / 1,914 at
     minutes 5 / 10 / 15, against 625 / 692 / 1,003 for AI seats.
   - Humans reached Tier III by minutes 15-20; the AI averaged era 1.5 at minute 30.
   - Humans banked both resources late: 4-11k materials and 4-9k energy at minutes 40-55. AI seats kept 400-550 materials
     against 1,000-1,400 energy.
   - Human-vs-AI matches that ended ran 23, 29, 52, 65 and 99.8 minutes (5 matches). The three long ones were on the
     paced maps (Stepping Stones, Fortress Pass, Saltmarsh Estuary), each with 1-3 AIs holding out.
3. **Tune** in four 24-match runs (8 maps x seeds 1-3), each change checked against the same seeds, then the final
   64-match run.

## What the baseline showed (64 matches)
- **The mid-game economy stood still.** Median materials income was 926 a minute at minute 10, 994 at 15 and 994 at 20.
  Armies stayed at 18-24 units until minute 25.
- **Captured cities went unsettled.** Cities beyond the second waited 15-30 minutes for a headquarters (twin_rivers seed 2:
  Ridgeway from minute 6 to 36). R19 prices a third city at 800 and a fourth at 1,000. The AI fed every material to troops
  while its army was under 70 % of its floor, which in an attrition war it nearly always was.
- **Materials short, energy banked.** The materials stock sat at 400-550 all match, while energy reached 830 at minute 15,
  2,077 at 35 and 4,295 left at the end.
- **Where materials went.** Units 58 %, facilities 12 %, works 5 %, eras 2 %, the strategic programme 2 %.
- **Two phases.** A 2:1 army lead over the strongest rival came at minute 38.7 on average, and the end 15.8 minutes after
  that. In the last stretch:
  - one operation kept a fallen headquarters' ruin as its objective for nine minutes;
  - a 150-strong army took the rival's last seven bases at about three minutes each: approach march, muster, a fall in
    under 30 s.
- **Postures.** AIs spent 47 % of their minutes in Final Assault. 63 of 64 matches ended by Military Domination; one hit
  the cap.

## Changes (server only)
1. **Settle first** (`SETTLE_FIRST`). From minute 10, a city held 60 s without a headquarters keeps its price in the bank:
   - the army counts as pressed only below 45 % of its floor;
   - facilities other than processors and generators wait, and so do the unit lines, perimeter paths and works;
   - Tier III waits for it at most 150 s.
2. **Energy-rich build lists** (`ENERGY_RICH`). Applies at Tier II+, past minute 10, with energy over 1,200 and over 2.5
   times materials. An outer base's Energy Generator slot then becomes a second Materials Processor, while the AI keeps
   one generator per two bases.
3. **Strategic missile 2,160 / 1,710 → 1,800 / 2,070, silo 750 / 500 → 680 / 570.** Same totals, so still R26's 1.5 times
   the old price. This change affects players too.
4. **Ruin move-on** (`RUIN_MOVE_ON`). A Final Assault on a fallen headquarters gives the ruin a minute, or up to 150 s while
   its own capture runs, then moves on to the rival's next base. A picket takes the ruin.
5. **Crush** (`CRUSH`). At 3:1 odds or better, the late approach march takes bounds twice as long and musters at most 15 s.
6. **Anti-snowball windows five minutes earlier** (none before minute 20):
   - the leader's ease, now minutes 20-30;
   - the trailing side's skill band, 30-40;
   - the defender's shield, 25-35;
   - the late structure wear, 30-40.
7. **Churn on every map** (`CHURN_EVERYWHERE`). A site that changed hands 3+ times in 10 minutes no longer resets the
   strategic programme's stalemate clock anywhere. Tuning run v3 had twin_rivers seed 1 traded back and forth to the
   100-minute cap.

`actionAIRush.js` and `actionAIStyles.js` are untouched. Nothing changes before minute 10.

## Tuning runs (24 matches each, seeds 1-3; before = baseline on the same seeds)
| Run | What | Median | p90 | Mean | 2:1 lead at (min) | Lead → end (min) | Tier III (median) |
|---|---|---|---|---|---|---|---|
| before | | 50.7 | 68.7 | 50.6 | 37.2 | 14.9 | 19.1 |
| v1 | settle first, energy-rich, missile 1440 / 2430 | 41.9 | 62.5 | 45.2 | 31.6 | 13.7 | 24.1 |
| v2 | + ruin move-on, stricter energy-rich | 42.3 | 59.5 | 42.5 | 23.9 | 17.3 | 25.1 |
| v3 | + crush, one generator per two bases, missile 1800 / 2070, no era gate | 44.2 | 57.0 | 46.6 | 28.1 | 15.8 | 13.9 |
| v4 | + windows five minutes earlier, churn everywhere, era gate at most 150 s | 40.8 | 54.2 | 41.8 | 23.9 | 15.2 | 21.3 |

- v1's swap of every outer generator starved energy from minute 30, which led to the one-per-two-bases floor.
- Gating Tier III behind every waiting city pushed it to minute 25. No gate let the settlement bank buy Tier III at
  minute 14. The bounded gate keeps it at minute 21, as before.
- v3 had one match at the cap (the churn trace above).

## Before / after (64 matches, 8 maps x 8 seeds, 100-minute cap)
| Map | Players | Median (before → after) | p90 (before → after) | Mean (before → after) |
|---|---|---|---|---|
| twin_rivers | 2 | 55.0 → **33.4** | 81.2 → 46.7 | 58.6 → 37.0 |
| mirefen_gap | 2 | 43.5 → **32.0** | 71.6 → 38.8 | 49.9 → 33.1 |
| serpentine | 2 | 53.1 → **38.5** | 60.5 → 53.0 | 49.6 → 40.8 |
| fortress_pass | 2 | 45.2 → **34.6** | 84.8 → 44.7 | 54.7 → 35.7 |
| highland_fork | 4 | 57.3 → **42.5** | 67.1 → 68.0 | 57.7 → 49.1 |
| crossroads | 4 | 70.7 → **53.3** | 81.6 → 71.4 | 71.2 → 56.9 |
| saltmarsh_estuary | 4 | 38.2 → 43.3 | 56.2 → 49.6 | 42.1 → 42.8 |
| stepping_stones | 4 | 51.8 → 54.0 | 65.5 → 62.7 | 52.6 → 52.4 |
| **all** | | **53.6 → 40.7** | **77.0 → 61.4** | **54.5 → 43.5** |

| How matches ended | Before | After |
|---|---|---|
| Military Domination | 63 | 64 |
| 100-minute cap | 1 | 0 |

| Economy (median of seats alive) | Before | After |
|---|---|---|
| Materials income /min, minutes 10 / 15 / 20 / 25 / 30 | 926 / 994 / 994 / 1,257 / 1,700 | 926 / 1,152 / 1,372 / 1,789 / 2,334 |
| Energy income /min, minutes 15 / 30 | 348 / 615 | 378 / 689 |
| Materials stock, minutes 20 / 40 | 419 / 574 | 428 / 926 |
| Energy stock, minutes 20 / 35 / 50 | 1,129 / 2,077 / 3,644 | 1,468 / 676 / 560 |
| Army value, minutes 20 / 30 | 3,205 / 4,900 | 4,210 / 6,760 |
| Headquarters held, minute 20 / 30 (mean) | n/a | 2.7 / 3.1 |
| Stock left at the end, materials / energy | 821 / 4,295 | 1,867 / 719 |
| Spent on units / facilities / works / eras / strategic (materials) | 58 / 12 / 5 / 2 / 2 % | 50 / 12 / 6 / 2 / 1 % |
| Missiles launched per match | 1.7 | 0.7 |
| Final Assault share of AI minutes | 47 % | 40 % |

| Phases | Before | After |
|---|---|---|
| 2:1 army lead over the strongest rival (mean minute) | 38.7 | 24.6 |
| From that lead to the end (mean minutes) | 15.8 | 17.3 |
| First player eliminated, 4-player maps (mean minute) | 39.8 | 36.2 |

**Early game unchanged.** Everything up to minute 10 is identical seat for seat. Over all 192 seats, before and after:

| Measure (median) | Before | After |
|---|---|---|
| Materials income /min at minute 5 / 10 | 310 / 926 | 310 / 926 |
| Army value at minute 5 / 10 | 1,405 / 1,773 | 1,405 / 1,773 |
| Tier II (min) | 4.1 | 4.1 |
| First push (min, p25-p75) | 15 (12-21) | 15 (12-18) |
| First major battle (min) | 14 | 15 |
| Tier III (min) | 21.0 | 21.1 |

**Reading it.**
- All four 2-player maps now have a median of 32-39 minutes, inside the target, and p90 fell by 8-40 minutes.
- Highland Fork and Crossroads lost 15-17 minutes of median but are still 42-53. They are 4-player free-for-alls that
  end with a duel between the two largest empires. The leader now holds more cities, so it has more bases to take, and the
  last stretch grew slightly (15.8 → 17.3 minutes).
- Saltmarsh Estuary and Stepping Stones, both already paced by aimatch, did not move.
- Missiles are rarer: fewer matches reach the strategic programme, and energy is the scarcer resource late now (stock
  500-700 from minute 35).

## Still open
- **The 4-player last stretch.** A leader with a 2:1 army takes the remaining bases one at a time. A split into two
  simultaneous Final Assaults would be the next lever. It is a larger operation change than this lane's scope.
- **Concession (not taken).** An AI conceding a hopeless match was checked offline against the per-minute data: under
  15-25 % of the leader's power with two bases or fewer, it would end matches only 0-1.4 minutes sooner.
- **The late energy balance** may need a look if missiles feel too rare in long matches. The first lever there is the
  `ENERGY_RICH` thresholds, not the price.
- **Measurement scope.** The sims are AI only. Human-vs-AI matches should shorten too, because the AI settles and
  builds faster mid game, and the windows (item 6) end sooner for both sides. This needs checking in telemetry after
  release.

## Tests
`test/pacing-2026-12-22.test.js`:
- **Settle first.** The timing rules (not before minute 10, a minute's wait, not while contested, oldest first, not in
  Blight modes). In a real plan the price is kept when a city has waited and spent when it was just taken. Facilities
  wait, economy buildings do not.
- **Energy-rich.** The thresholds, the swap and the one-generator-per-two-bases floor.
- **Ruin move-on.** The hold, finishing an own capture, the cap, staying when the rival has no other base, and a living
  headquarters.
- **Missile price.** Totals kept, energy-leaning.
- **Crush.** The short muster at crushing odds, the long one otherwise.
- **Windows.** The new values, and a far-behind side shielded at minute 24 but not at 36. Also churn everywhere.

Updated tests:
- `test/economy-2026-11-18.test.js` and `test/nuke-two-strikes-2026-12-18.test.js`: the new missile price.
- `test/ai-match-2026-12-22.test.js`: churn is now the default, with opt-out by `churn: false`.

Probe: `tools/pacing-probe.mjs` (new).

Results:
- `npm test` after merging feature/unity-client: 812 pass, 1 skipped, 0 fail after one fix. The settle-first plan
  test had set its scene up at Tier I, so the AI's Tier II advance and an economy upgrade spent the bank. Both are
  meant to go ahead.
- Post-merge sanity, seed 1 on all 8 maps, with ruinperks, mapevents and matchreport in: median 38.5, mean 38.9, all
  decided by Military Domination. The same seeds before the merge gave 37.1 and 40.8.

## Files
- New: server/sim/pacing.js, tools/pacing-probe.mjs, test/pacing-2026-12-22.test.js, docs/balance/ECONOMY_PACING.md.
- Changed:
  - server/sim/actionAI.js, actionAIWorks.js, actionAIOps.js, actionAIAdaptive.js and actionDefinitions.js;
  - test/economy-2026-11-18.test.js, test/nuke-two-strikes-2026-12-18.test.js and test/ai-match-2026-12-22.test.js;
  - docs/balance/AI.md, NUKE.md and CATALOG.md.

## Release notes
- AI opponents now settle the cities they capture instead of leaving them empty for half the match, so their economy and armies grow through the mid game and battles build to a conclusion sooner.
- AI opponents that bank more energy than they can spend build extra Materials Processors instead of more Energy Generators.
- The strategic missile now costs 1,800 Materials and 2,070 Energy (was 2,160 / 1,710), and the Strategic Missile Facility 680 / 570 (was 750 / 500): the same totals, drawing more on energy.
- When an AI destroys a headquarters, its army moves on to your next base after a minute instead of waiting at the ruin. An AI with overwhelming odds closes in faster.
- The AI's catch-up help for a losing side (tougher defences, sharper play) now fades out five minutes earlier, from minute 25 to 40, so a decided match ends sooner. The early game is unchanged.
- A site that keeps changing hands now counts as a stalemate on every map, so AI opponents turn to their strategic programme instead of trading it for an hour.
