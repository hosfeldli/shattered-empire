# Lane: ffapace, the 4-player last stretch and the snowball check (fb/ffapace, 2026-12-23)

Goal: bring the 4-player AI-only medians toward 40-45 minutes, with the early game (minutes 0-15) unchanged, and check
whether the early leader nearly always wins. Code: `server/sim/lateFronts.js` (constants, reasons, helpers); hooks in
`actionAI.js`, `actionAIAdaptive.js` (`probeIds`), `actionGame.js` (`hostile`) and `persist.js`.

## Method
- Probe: `tools/pacing-probe.mjs`, 8 maps x seeds 1-8, 100-minute cap, same as the pacing lane. A private copy
  (`D:\se_ffapace\scripts\probe.mjs`) also records the fronts each seat opened and won, and the coalitions. It can switch
  each rule off (`LATE_FRONTS`).
- Before: a `git archive` of feature/unity-client b8f0b55 (pacing plus the Marksman merge). After: this branch at
  e67cad5. Data: `D:\se_ffapace` (before.json, after.json, compare.txt, traces).
- The Marksman merge alone moved the baseline: Crossroads 53.3 → 51.9, Stepping Stones 54.0 → 50.4, Highland Fork
  42.5 → 44.9, Saltmarsh Estuary 43.3 → 34.5. Single seeds swing by 10-20 minutes from small changes, so only 8-seed
  medians are compared below.

## What the traces showed
1. **Stepping Stones (seed 1, minutes 25-44): an objective behind another base.**
   - The winning team's two armies (100-150 units each, 3-4x the rivals) held a Final Assault on Gullhaven for 19 minutes.
   - The body of the army stood 64-70 from the objective for 8+ minutes, jammed at the island of Rockpool. Rockpool was
     the other rival's last base, and it lay on the ground route.
   - Rockpool was never the objective. The ranking used the straight line: Gullhaven is 125 away as the crow flies,
     Rockpool 147.
   - Once Gullhaven fell, both rivals were gone within four minutes.
2. **Crossroads (seed 1, minutes 33-48): one base at a time.**
   - The leader (124-157 units against 16-45) took seat 0's four bases in turn, about three minutes each.
   - Seat 2 sat on its last base from minute 37 to 48, until the main army got round to it.
3. **Elimination momentum.**
   - A side's first minute on one headquarters came 10-11 minutes before its fall, on average over 50 seats.
   - In the traces, that time went to waiting to be targeted, not to a hopeless defence. Items 1-2 target it, so there
     is no separate rule.

## Changes (server only)
1. **Second front** (`SECOND_FRONT`, `openFront`, `runFront`). A Final Assault can open a second front when all of these
   hold:
   - crushing odds on its objective (`CRUSH.odds`, 3:1);
   - a clear lead in the match (the side's power at least twice the strongest rival side's);
   - 50+ ground combat units;
   - minute 18 or later in real time, and minute 25 or later on the late-game clock.

   It detaches enough troops for 1.6x what is known to hold another rival's base:
   - at most 35 % of the strike force, and 12-45 units, with 3+ squads that can capture;
   - only if the main thrust keeps at least 2:1 on its own objective.

   A rival's last base ranks first, then a base of a different rival. The front runs its own operation (march, muster,
   capture, timeouts) on a shadow of the plan. It ends when:
   - it takes the base (it leaves a picket);
   - it is beaten off (under 35 % of its strength; the base is then avoided for 4 minutes);
   - it stalls, or runs 7 minutes.

   On a 2-player map it never opens.
2. **Objectives by the ground route** (`ROUTE_RANK`, `rankDistance`). Closing in from minute 15, the objective ranking
   uses the length of the ground route (the cached coarse A*) instead of the straight line. A base on the way now ranks
   before the one behind it.
3. **Rivals ally against a runaway human leader** (`COALITION`, `coalitionStep`). All of these must hold:
   - a free-for-all, minute 20 or later, three or more sides alive;
   - the leader is a human, with 1.8x the power of the next side;
   - every rival is an AI.

   The AI rivals then stop fighting each other: a pact in `ActionGame.hostile`. They converge on the leader's bases,
   their committed troops count together in the odds, and everyone is told "Rivals are allying against <leader>".
   - It ends when the leader drops under 1.3x the next side, a member falls, or only two sides are left. It cannot
     re-form for 5 minutes after it ends.
   - It is never formed against an AI leader. In AI-only Crossroads that made matches longer: 6 seeds, median 54.5 →
     61 minutes (seed 3: 41 → 63). The rivals stopped wearing each other down.
   - It never binds a human, and it does not run in team games.
   - It is saved with the match (`persist.js`: `coalition`, `coalitionEnded`).

`actionAIRush.js`, `actionAIStyles.js`, the difficulty tuning and the anti-snowball windows are untouched.

## Tuning runs (4-player maps, seeds 1-4, before = b8f0b55)
| Run | Saltmarsh | Crossroads | Highland Fork | Stepping Stones | All (median) |
|---|---|---|---|---|---|
| before | 32.2 | 48.7 | 45.8 | 55.7 | 47.8 |
| v1: fronts + route + coalition (any leader) | 35.4 | 61.1 | 43.8 | 48.3 | 46.4 |
| Crossroads seeds 1-6, coalition off | | 54.5 (before 52.5) | | | |

The coalition was then limited to a human leader.

## Before / after (64 matches, 8 maps x 8 seeds, 100-minute cap)
| Map | Players | Median (before → after) | Mean | p90 |
|---|---|---|---|---|
| twin_rivers | 2 | 36.7 → 35.7 | 38.8 → 41.0 | 50.6 → 56.7 |
| mirefen_gap | 2 | 35.3 → 35.3 | 34.8 → 35.5 | 44.9 → 46.4 |
| serpentine | 2 | 39.7 → 40.6 | 38.4 → 38.9 | 46.0 → 46.2 |
| fortress_pass | 2 | 43.5 → 43.3 | 47.9 → 47.5 | 67.5 → 66.8 |
| saltmarsh_estuary | 4 (2v2) | 34.5 → **33.9** | 36.3 → 34.2 | 45.0 → 40.3 |
| highland_fork | 4 (2v2) | 44.9 → **43.9** | 49.1 → 46.8 | 64.4 → 55.5 |
| stepping_stones | 4 (2v2) | 50.4 → **45.9** | 53.8 → 46.7 | 67.8 → 52.1 |
| crossroads | 4 (FFA) | 51.9 → 54.6 | 53.1 → 54.3 | 61.0 → 66.2 |
| **all** | | **42.5 → 40.8** | 44.0 → 43.1 | 59.6 → 58.2 |

- All 64 were Military Domination, before and after.
- Second fronts: 70 opened, 19 took their base. On Crossroads 20 opened and 10 took their base; on Highland Fork 21 and
  5; on Saltmarsh 7 and 4. On Stepping Stones 22 opened and none took its base: the causeways jam. The time went down
  there anyway, from the route ranking.
- Seat falls on the 4-player maps: the first and second came sooner (37.1 → 34.8 and 42.4 → 41.5 minutes). The mean
  match fell from 48.1 to 45.5 minutes.
- The 2-player maps are seat-for-seat identical except four seeds where the route ranking changed a late target:
  twin_rivers 1 (52 → 72), mirefen 3 (50 → 55), serpentine 5 and 7 (+2).

**Early game unchanged.** Minutes 5, 10 and 15 are identical seat for seat. Over all 192 seats:
- materials income 310 / 966 / 1,174 a minute;
- army value 1,405 / 1,765 / 2,918;
- Tier II at minute 4.1, first battle at minute 15.0, both before and after.

## Snowball check (Round 4 #6)
**Sims** (`scripts/snowball.mjs`; side = team on the 2v2 maps). P(the side with the larger army at minute m wins):

| | min 15 | min 20 | min 25 |
|---|---|---|---|
| 2-player, before / after | 88 / 84 % | 71 / 68 % | 90 / 87 % |
| 2v2, before / after | 58 / 63 % | 67 / 79 % | 88 / 92 % |
| Crossroads FFA (base rate 25 %), before / after | 13 / 25 % | 13 / 50 % | 50 / 75 % |
| All, before / after | 67 / 69 % | 62 / 70 % | 84 / 87 % |

- With a 1.5x lead at minute 20 the leader wins 81-85 % of the time; with a 2x lead, 86-92 %.
- **The minute-20 army leader loses 38 % of matches before and 30 % after.** Comebacks happen; a 2x lead is rarely
  turned around.
- Measured at the same share of each match's length, the halfway leader wins 69 % before and 64 % after. The pacing
  lane's data gave 71 % before pacing and 80 % after it. The faster economy made the game somewhat more
  snowball-prone, but it is not decided early.

**Human matches** (BigQuery `se_telemetry`, prod, `match_results` + `player_minute`, decided and not Blight; 16 with a
human seat; teams' army values summed; no personal data read):
- Of 12 matches with a reading at minute 20, the army leader won 8 (67 %).
- Humans leading at minute 20 won 6 of 6. AIs leading a human at minute 20 won 2 of 5: humans came back three times
  (81, 93 and 122 minutes).
- In 8 of 16 matches the eventual winner had trailed in army value for some minutes, often by 2-4x. All matches over
  60 minutes had a swing like that.
- Army value understates a human's defence (works, positions), so these are rough.

**The anti-snowball windows** (ADAPT ease 20-30, band 30-40, SHIELD fade 25-35, wear 30-40) are **unchanged**:
- In the sims, a minute-20 lead is not decisive (30-38 % of leaders lose). The windows do not stop decided matches
  from ending: the leader's ease and the shield fade before the last stretch.
- Human leads hold against the AI, and human comebacks against AI leads happen. Nothing in the data asks for earlier or
  later windows, and 16 human matches are too few to tune on.
- Worth re-checking after 0.13.0 has been played.

## Tests
`test/ffapace-2026-12-23.test.js`:
- **Second front.** Its gates: minute 18, lead, crushing odds, Final Assault, army size, not in Blight. The detachment
  (other rival, size, squads, out of the main operation and the drafts). The main thrust's floor, and none on 2-player
  maps. Its end when taken (and when beaten, with the avoidance), its own operation state, plain data.
- **Route ranking.** Straight line early and when not closing; the route never shorter than the line; cached.
- **Coalition.** None before minute 20, at 1.5x, or against an AI leader. It forms at 2.25x against a human leader: no
  fighting inside, still at war with the leader, announced. It is kept, breaks under 1.3x, and does not re-form at once.
  No pact when a human is a rival, after a member falls, in team games, or with only two sides. A save/restore round
  trip.

`npm test` (once, after development, merged with feature/unity-client b8f0b55): 818 pass, 1 skipped, 0 fail; load test 1/1. No fixes were needed.

## Open issues
- **Crossroads is unchanged: 51.9 → 54.6 median, within seed noise.** Its last stretch is a duel between two large
  empires, which a second front against the one remaining rival barely shortens. The next lever is the duel itself, for
  example a stronger late structure wear when one side holds most bases. Not done.
- Stepping Stones' second fronts never succeed: causeway jams. They could be limited to targets with an open ground
  route, but its time fell anyway.
- The coalition only shows in matches with a human leader, so it is covered by tests, not by the sims.

## Release notes
- AI opponents with an overwhelming army now open a second front: a detachment strikes another rival's base while the main army presses its attack, so a lost 4-player match no longer drags on base by base.
- AI armies now choose their next objective by the actual ground route, so on island and river maps they take the base on the way first instead of marching past it.
- In free-for-all matches, a player who runs away with the game now faces an alliance: the remaining AI rivals stop fighting each other and turn on the leader until the lead shrinks. You are told when it forms and when it breaks up.
