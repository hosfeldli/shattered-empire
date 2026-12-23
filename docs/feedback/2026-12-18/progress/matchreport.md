# Counters you can see + end-of-match report (fb/matchreport, 2026-12-22)

Round 4, two items: (1) make the counter system visible in play, (2) a match report on the victory/defeat screen.

## Changes

### Server (server/sim)
- **matchReport.js** (new): all of the lane's server logic in one module.
  - `counterMark`: after each damaging hit (actionCombat.js) classifies the hit against the target with the same rules the
    damage used (weaponVs table, AA damage, air/ground vulnerability, vsArmor/vsLight, small arms on armour, vsInf). It emits
    `{k:'cx', a, b, t, d:±1}` only when the multiplier is ≥ 1.45 ("Effective") or ≤ 0.4 ("Resisted"). Throttle: one per
    target every 2 s, plus a budget of 30 per second for the whole match. Horde units are skipped. The throttle state is
    saved (persist.js combat.cx), so a restored game stays hash-identical.
  - Battle counter line: each kill in an engagement is tallied (vo|ko|vt|kt plain object, saved with the engagement). The
    battle notice now ends with one line per side, e.g. "Your tanks lost 6 to anti-armour squads (a hard counter)." or
    "Your mortars destroyed 4 rifle squads.". Pairs are scored by kills × counter edge, same-type trades count half, and
    there must be at least 3 kills. This replaces "X caused the most damage."
  - AI adaptation notice: when an AI's composition planner (actionAIComposition `told`) starts answering one player's army,
    that player gets `notify(kind:'adapt')`: "Varn Dominion is massing anti-armour squads against your tanks." It is read
    from the AI's existing state; actionAI*.js is unchanged.
  - Report state `game.matchReport` (GAME_LATE, saved). It is sampled from the 1 s warzone task every 10 s:
    - army value per player (materials + 2 × energy; workers, support and horde excluded). Capped at 120 points: on overflow,
      pairs are averaged and the step doubles.
    - battles (from engagement reports; merged by name; top 24 by size);
    - base captures, plus outposts taken from someone (80 max);
    - the AI's biggest moves (from plan state and notes: final assault, axis assault, strategic strike, counter-production,
      artillery prep, missile programme, raids; 48 max, deduped within 10 min). The wire sends the top 10, by weight with a
      time spread.
    - Blight: wave count/strength per wave (120 max), the Mire's army value (60 points), and its moves by kind.
  - `reportWire` is attached to the `over` message (game.js endGame and the draw path in actionGame.js). A 25-minute
    4-AI match sends about 4.5 KB.
- **devReportScenario.js** (new): dev stage `-battle fbreport`. It places three counter fights on open ground near the
  player's HQ (tanks vs AT squads, rifles vs tanks, mortars vs rifles) and adds a synthetic 38-minute history (5 battles,
  7 captures, 6 AI moves; Blight fields in `-objective horde`). It sends the adapt notice at 8 s and ends the match at 46 s.
- actionGame.js (imports, GAME_LATE fields, engagement hooks, `overReport`, stage), game.js (over.report), actionCombat.js
  (1 line), actionCapture.js (1 line), persist.js (save/restore), devFeedbackScenario.js (exports `addDevTask`).

### Client (unity)
- **Hud.Counters.cs** (new): `cx` events become floating "EFFECTIVE" (amber) / "RESISTED" (grey-blue) tags over the target.
  - Pooled: 16 labels in one layer, moved by translate only, so there is no layout pass.
  - Client throttle: 1.8 s per target.
  - Nearby tags of the same kind fold into "EFFECTIVE ×3".
  - Tags are hidden when the camera is zoomed far out. Each one rises 22 px over 1.4 s and fades out.
  - Adapt notices show a small "ENEMY ADAPTING" card top-right for 7 s.
- **Hud.Report.cs** (new): the report inside the post-match summary.
  - Painter2D timeline: army value per player (you drawn on top and filled), numbered battle badges, capture diamonds, axis
    clock and y-max.
  - KEY BATTLES column: the top 5, with time, sides and losses (yours in brackets), plus a base-capture footer.
  - Right column: AI'S BIGGEST MOVES. In Blight it shows THE MIRE instead: the Mire's value band, wave ticks labelled W5,
    W10…, the peak wave and its moves by kind.
- Hud.PostMatch.cs: uses the server report when it is present. The frame widens to 960 and scrolls (BoundedScroll), with
  the old client-side unit chart as the fallback. The game-over result card is removed when the summary opens; before, it
  showed through.
- Hud.cs (adapt notice routing), Hud.Overlay.cs (marker update and hide), GameBootstrap.cs (`cx` event), SE.Hud.uss (styles),
  PerfFlags.cs (`--perf-off=counters,matchreport` for A/B and before shots).
- tools/fb-shots.mjs: `--scenario=report` and `--scenario=reportblight`. GameBootstrap.FeedbackShots.cs adds the counters
  shots (side-on camera over the three fights, eight frames, then the adapt card) and the report shots (summary, then
  scrolled).

## Captures (D:\Projects\se_scratch\fb\matchreport_shots\)
Both runs use the same player build (D:\Projects\se_scratch\fb\player_matchreport). The before run passes `--perf-off=counters,matchreport`, which turns off the markers, the adapt card and the report and gives the old army-only chart.
- `after_final/` (`node tools/fb-shots.mjs --scenario=report`):
  - `counters_00`..`counters_07`: the staged counter fight seen side-on, with EFFECTIVE markers over the anti-armour squads and the mortar targets.
  - `adapt_notice`: the ENEMY ADAPTING card.
  - `report`: the victory screen with the report (timeline, numbered battles, captures, KEY BATTLES, AI'S BIGGEST MOVES).
- `before_final/` (the same run with `--perf-off=counters,matchreport`): the same frames without markers or card, and the old post-match card with only a unit-count chart.
- `after_blight/` (`--scenario=reportblight`): the Blight report, with the Mire's value band, wave ticks (W5, W10, W15) and THE MIRE column (15 waves, peak, moves by kind).

What I changed after reviewing the captures:
- The staged fight first came up out of range, and in a town plaza or over water. It now stands inside both sides' reach on open, flat, standable ground that is clear of every town, and the camera follows the middle of the staged units.
- The game-over result card showed through the summary. It is now removed when the summary opens.
- The badge numbers sat low in their rings, and the markers were too small. Both are fixed.

Known nits:
- In the Blight capture the W10 tick label touches battle badge 3.
- The staged Blight match ends through endGame, so the HordeHud top strip still shows above the card. A real Blight game ends on its own card first, and the summary opens after it closes.
- The battle counter lines are server-side notices, so they also appear in the before shots.

## Tests
- `npm test`, final run after the last change and the merge of feature/unity-client: 805 tests, 804 passed, 1 skipped, 0 failed. The load test passed and spectator-delta did not fail. An earlier run on the branch alone gave 778 passed and 1 skipped.
- Unity EditMode (batch, under BUILD_LOCK, on the branch before the final merge): 16 tests, 15 passed, 1 skipped, 0 failed. Not re-run after the merge: shoreline has reserved the next build turn (BUILD_NEXT). Every build after the last client change compiled. The merged tree has not been compiled yet.
- Windows player build: success, no compile errors (D:\Projects\se_scratch\fb\player_matchreport).
- Headless smoke (4 AIs, 25 min):
  - 467 cx events, 12 per second at peak;
  - adapt notices sent;
  - counter lines read correctly;
  - report 4.5 KB (76 points per side, 19 battles, 19 captures, 10 moves);
  - save → restore → stateHash equal.
- Blight smoke (12 min): waves, Mire samples and Mire moves recorded.
- `git merge feature/unity-client`, merge commit 2da52fc. It had conflicts in PerfFlags.cs, actionGame.js (imports and stage keys), actionCapture.js (imports) and GameBootstrap.FeedbackShots.cs (stage keys). I resolved each one by keeping both lanes.

## Release notes
- Hits that exploit a counter now show a brief "Effective" tag over the target, and hits a unit shrugs off show "Resisted". Tags are throttled and fold together so big fights stay readable.
- Battle reports end with one line per side on how the counters played out, for example "Your tanks lost 6 to anti-armour squads (a hard counter)."
- When an AI rival changes its production to answer your army, a short "Enemy adapting" notice tells you what it is massing and against which of your units.
- The victory and defeat screen has a match report: a timeline of every army's value, numbered key battles, base captures and the AI's biggest moves. In Blight it shows the waves and the Mire's moves instead.
