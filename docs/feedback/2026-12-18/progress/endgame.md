# A dominant AI finishes the match (fb/endgame, 2026-12-24)

Tree: feature/unity-client 5d99b8e8. Nothing pushed. This lane changes AI ops code only (actionAI, actionAIOps, lateFronts, pacing, and the new endgame.js). It does not touch walls, unit stats, the economy, pathing or nav files.

## What was wrong

After aisiege, 33 of 48 two-player matches ended in 40 minutes. In the open ones a leader with 100-145 units took the last one or two bases of a rival one at a time, at about 3 minutes per base. Traced on serpentine s3, civ 0, at 94-97 units against 23:
- Final Assault at Coiltail at 30.0 min; the assault launched at 33.0 and the base fell at 35.0.
- Upper Bend was next.
- Wrenby was still mustering at the cap.

Causes:
- **Bounds.** The late approach march advances in bounds and waits for the body at each one, even at crushing odds. This is the 3 minutes from 30.0 to 33.0.
- **Ruin hold.** After a headquarters fell, the army held its ruin for 60 s (RUIN_MOVE_ON.hold) before moving on.
- **Next objective.** The next target was the base ranked nearest the capital, not the one nearest the army. Its rallies were laid out from the capital's side.
- **No second front in a duel.** The second-front rule (lateFronts) never opened in a 2-player match, because it needs three or more sides for a front against the same owner. None opened in the baseline set.

## Changes (server/sim/endgame.js)

All of these apply only when the match is decided (`decided`). That means all of the following hold:
- it is minute 25 of real time or later (ENDGAME.real 1500);
- the AI is in a Final Assault with crushing odds on the objective (CRUSH.odds 3, counting the garrison and the armed works seen there);
- its side has at least 2.5 times the strongest rival side's power (ENDGAME.lead, actionAIAdaptive ratio);
- the objective's owner holds at most 3 bases (ENDGAME.left).

The changes:
- **No approach bounds (p.finish).** The forces go straight to their rallies, then use the existing short crushing muster (CRUSH.muster, 15 s).
- **Forward staging (stagingHome).** The operation's rallies and the march's way back are laid out from the AI's own base nearest the objective, usually a captured city, when that base is nearer than the capital.
- **Onward to the nearest (nearestOnward, ENDGAME.hold 20 s).** When the objective's headquarters falls, the army moves on after 20 s, not 60. It goes to the rival's base nearest the fallen one. A picket takes the ruin as before.
- **Parallel fronts in a duel.** lateFronts.openFront takes a `duel` flag, so a second front may go to another base of the same rival. Its existing limits still apply:
  - at most 35 % of the strike force;
  - 1.6 times what holds the second objective;
  - the main thrust keeps 2:1 odds on its own objective;
  - the front is beaten off below 35 % strength.

Fairness:
- A close match never meets the power-ratio condition.
- A trailing side that holds a strong choke keeps the AI's odds there under 3:1, so the careful approach and the full muster stay.
- Nothing acts before minute 25.

## Measurements

The sets are 48 two-player matches: twin_rivers, fortress_pass, serpentine and mirefen_gap, seeds 1-12, with a 40-minute cap. The tools are citywalls4_shots/ops (runops.sh, stats.mjs).

| Set | Ended | Mean ended | Mean all | Ended under 25 min | Second fronts |
|---|---|---|---|---|---|
| e0: 5d99b8e8 | 33 | 33.9 | 35.8 | 0 | 0 |
| e1: staging, onward, duel fronts (from minute 18) | 34 | 33.0 | 35.1 | 1 (mirefen_gap s4, 23.5) | 19 |
| e2 (final): + no bounds, from minute 25 | 36 | 33.5 | 35.1 | 0 (shortest 26.6) | 19 |

- **Newly ended in e2:** mirefen_gap s5 (36.4), serpentine s1 (39.3) and twin_rivers s9 (39.7).
- **Shorter:** serpentine s10 went from 36.0 to 30.9, and twin_rivers s2 from 38.7 to 35.0.
- **Still open:**
  - Close matches with about 20-40 units each side, both attacking: fortress_pass s8 and s10, serpentine s6 and s12, twin_rivers s3, s4 and s11.
  - Leaders stopped at the rival's walled capital: serpentine s2 and s3, mirefen_gap s6.

## Tests

test/ai-endgame-2026-12-24.test.js:
- the `decided` conditions, including no effect in a close match, against strong defences, before minute 25 or against the Blight;
- forward staging;
- onward to the nearest base;
- the shortened ruin hold, with the default hold unchanged.

## Release notes

- From minute 25, an AI with a decided lead finishes faster. Its armies march straight in, stage from the cities they already took, and move on to the nearest remaining base.
- An AI that has a 1v1 match won can now split off a second front against another of its rival's bases. A rival holding a strong position still faces the full, careful assault.
