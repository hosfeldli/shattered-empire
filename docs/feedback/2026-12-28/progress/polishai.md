# polishai: AI and match pacing (2026-12-28)

Branch `fb/polishai` (from main 9eb12bf5). Server-side except two small HUD additions. Design notes also in
`docs/balance/AI.md` ("Closing out and fairness").

## Status

| Item | State | Commits |
|---|---|---|
| 1. 1v1s drag on against a turreted, beaten side (jank 34) | done | da7a2498, tuning in the final commit |
| 2. compass_rose endgame stalemates | done (shares item 1's concession) | da7a2498 |
| 3. AI fairness and fun (jank 35): passive players, show the boost, early tank rush | done | c1498cd3 + final commit |
| 4. Battlefield never repairs (design question) | proposal below | none |

## What changed

### 1 and 2: closing out decided matches
- `server/sim/endgame.js`: `CONCEDE` + `concedeStep(game, pw, tp, humanSide)`. A team with no human seat that has had
  at most 30 % of the strongest hostile team's power and at most half that team's headquarters for 3 minutes (from
  minute 25) concedes: `civ.concede = true`, notice "<names> concede(s) the war". `ENDGAME.crushing/most`: `decided()`
  also holds at a 3.5:1 power ratio against a rival with up to 6 bases (was 3 bases only).
- `server/sim/actionGame.js` checkVictory: a conceded civ falls at the next check (no 58 s recovery, no ruin capture);
  the match ends as `Surrender` when a conceded civ was involved.
- `server/sim/game.js`: `concede` in CIV_LATE.
- `server/sim/actionAIAdaptive.js`: `HUMAN.late` (minutes 30-45 of the map's late clock): the catch-up boost against
  a human side fades out over it. Kept up all match, it held a beaten AI level with a human 1.3-1.7x ahead (6 of the 8
  strong-stand-in 1v1s that hit the 60-minute cap had the stand-in ahead and the AI on a +6-28 % boost).
  `updateStanding` calls `concedeStep`.
- Turrets stay meaningful: the siege shield, turret HP and siege priorities are untouched. The AI simply stops holding
  out once it is plainly beaten, and a human who leads late no longer fights a boosted AI.
- `unity/.../Runtime/UI/Hud.Action.cs`: the result screen explains `Surrender`.

### 3: fairness and fun
- Passive human (`HUMAN.passive`, `passiveOf`): when none of the AI side's structures have been hit for 5-9 minutes,
  the handicap starts at 1.05x the human side's power (was 1.25x) and reaches -50 % (was -35 %) at 1.5x, the ease and
  the lower level start sooner, and after minute 30 the beats keep holding pushes back (`patient`). A strike on the AI
  ends it at once. All of it fades out with the boost over minutes 30-45, so a turtle that stays beaten still loses (the
  first probe without the fade had 5 of 24 strong-stand-in matches end at the cap with the AI ahead and holding back).
- AI allies of a human (`carried`): no easing off and no drop below the start of the band for a lead the human
  teammate built. Match 96d292 (2v2, human + AI ally vs 2 AIs, 81 min): the ally eased off behind the human's army,
  was eaten by seat 2 (5 -> 12 bases) and eliminated at minute 57; the human then lost.
- The boost is shown: snapshot `econ.aiScale = { b: percent, n: name }` (`scaleWire`: the hostile AI with the largest
  boost or handicap past 5 %), drawn beside the clock as "AI +N%" (warn colour) or "AI -N%" (good colour) in
  `Hud.Shell.cs`. Human seats get a notice when it starts, grows by 20 points (at most every 3 minutes) or ends
  ("... is drawing on its reserves: +N% income while your side leads." / "... is easing off while you recover: N% less
  income." / "... is back on its normal income.").
- Telemetry: `ai_decisions` gains an `adapt` row per AI per minute (level, boost, ease, gap, ratio, passive, beat,
  style) in `server/telemetry/probe.js`; schema description updated.
- Early tank rush (`actionAIRush.js`, `actionAI.js`): the rush alert ends as "repelled" only once at most 2 of the
  column's units are left (it ended while the column was intact and back out of sight); the counter-push needs 1.25:1
  odds while massed armour is about in the early window (`counterBar`, was .9); before minute 18 an attack on a rival
  with one known base is a normal push, not a Final Assault (mirefen s3: a minute-21 Final Assault into 31 units
  threw away the AI's army).

## Numbers (before = main 9eb12bf5, after = this branch; same seeds)

Strong human stand-in vs Adaptive AI, 1v1, 6 duel maps x seeds 1-4, 60-min cap (`tools/ai-play-probe.mjs strong`):

| | before | after |
|---|---|---|
| stand-in / AI / cap | 13 / 3 / 8 | 13 / 2 / 9 |
| caps with the stand-in ahead (>1.2x) | 4 | 4 |
| median match length | 44.7 min | 47.9 min |
| median stand-in win | 38.7 min | 32.4 min |
| mean minutes from "decided" (3:1 held to the end) to the end | 4.9 (n 16) | 2.9 (n 15) |

Caps with the AI ahead went 0 -> 3. Two of them (twin_rivers s2, serpentine s2) are matches the stand-in had led
until minutes 35-45 that then turned; the AI was 3-10x ahead only in the last 5-10 minutes and was closing in. The
AI-ahead handicap and Standard-floor level behind that slow finish are the existing "press a struggling player slowly"
rule, not new. The first after-run, before the passive easing faded late, had 5 such caps.

Weak stand-in (a passive, struggling player), same maps and seeds:

| | before | after |
|---|---|---|
| stand-in / AI / cap | 3 / 17 / 4 | 3 / 17 / 4 |
| AI wins before minute 25 | 1 | 0 |
| median AI win | 37.6 min | 37.5 min |
| median length | 39.0 min | 41.8 min |
| mean minutes from decided to the end | 4.8 | 6.6 (the AI presses a beaten player more slowly) |

compass_rose 4v4, all AI, seeds 5-12, 75-min cap (`tools/action-balance.mjs`):

| | before | after |
|---|---|---|
| lengths (min) | 41 44 51 52 57 70 71 75cap | 32 37 39 48 49 59 66 75cap |
| median | 54.5 | 48.5 |
| capped | 1 (s11, even to minute 70) | 1 (s11, same match: even to minute 70) |
| ended by Surrender | - | 6 of 7 |

AI vs AI 1v1, 6 duel maps x seeds 1-3, 60-min cap: median 41 -> 40 min, caps 1 -> 2 (both even, 1.3:1 at the cap),
13 of 16 finished matches ended by Surrender; seat 0 / seat 1 wins 5/12 -> 6/10.

Early tank rush (`tools/ai-comp-probe.mjs tanks`, twin_rivers seeds 1-6, 40-min cap): AI 6 / scripted 0 before and
after; counter share 12/22/60 % -> 12/20/61 %, value killed per lost 2.19 -> 2.10, time to 40 % counters 6.8 min.
(The seed list in the first baseline was mistyped as a range; re-run with 1,2,3,4,5,6.)

## Merge risks
- `server/sim/actionGame.js` (shared): checkVictory gains a `quit` guard on four lines and the endGame reason; econ
  gains `aiScale` at the end of the object; one import line.
- `server/sim/game.js`: one CIV_LATE entry (`concede`).
- `server/sim/actionAI.js`: import line, counterPush odds (`counterBar`), the one-base Final Assault rule, `beatOk`.
- `server/telemetry/probe.js` / `schema.js`: one extra `ai_decisions` row kind (`adapt`).
- C#: `Hud.Shell.cs` (clock label + `UpdateAiScale`), `Hud.Action.cs` (one `case`). Not compiled in Unity here.
- Victory reason `Surrender` is new: anything matching on `how` strings (results screen, telemetry dashboards) sees it.

## Item 4 proposal: battlefield damage that never repairs (design question, no code)

Today: `battlefield.js` `RECOVERY_SCALE = 8` (the user's R52: damage takes 8x longer to recover) and craters heal only
to `IMPACT.rest = .3` (fb/rubble: "keeping battlefields evolving"). Both are deliberate, so fields near the front stay
cratered and scorched for the whole match.

- **A. Keep it.** Scars are the record of the war; cost nothing. Downside: the player's own farmland and base ground
  look ruined for the rest of the match, which reads as "broken" rather than "history".
- **B. Territory-aware recovery (recommended).** Ground inside a player's own territory that has seen no fighting for
  about 5 minutes recovers at the pre-R52 rate: fields regrow, scorch fades, craters fill in fully, and repaired
  buildings drop their damaged look. No-man's land and contested ground keep R52's slow recovery and the .3 crater
  floor. Cheap (a territory lookup in the existing heal tick), keeps the evolving front the user asked for, and
  makes rebuilding a base visibly pay off.
- **C. Restoration work.** Engineers (or base engineers idling in their ring) get a "restore ground" job that fills
  craters and replants fields around them. Most control and flavour, but it adds a task to the engineer AI and a
  command to the UI.

Recommendation: B, optionally with C's base-engineer part later. Before that, check in play whether "damaged buildings
never repair" is a separate bug: repaired buildings may keep their damage visual (a client check, not a recovery rule).

## Release notes
- Beaten AI opponents now concede the war when they are plainly lost, instead of holding out with their last units until the time limit. The match ends as a Surrender.
- The AI's catch-up income boost now fades out between minutes 30 and 45, so a player who is clearly ahead late in a match can close it out.
- The HUD now shows when a rival AI is on a catch-up boost or an income handicap (beside the clock), and a notice tells you when it starts, grows or ends.
- The AI now eases off sooner against a player who is holding back and struggling, rather than piling on. It still finishes a match that stays one-sided late on.
- AI allies no longer slack off when their human teammate is winning the war for the team.
- The AI defends early tank rushes more sensibly: it no longer calls a rush beaten while the tanks are still around, or throws its army into a reckless early counter-attack.
