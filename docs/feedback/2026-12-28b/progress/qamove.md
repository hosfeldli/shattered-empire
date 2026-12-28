# Lane qamove — progress (2026-12-28b)

Branch `fb/qamove`, from 47841361 (feature/unity-client 0511a9a1 with crashreport merged). Full findings, ranked, with
steps and numbers: `docs/feedback/2026-12-28b/qa-findings.md`.

## Items

| # | item | status | files |
|---|---|---|---|
| Q1 | Attack orders (right-click an enemy or base) leave most of the army standing | DONE | server/sim/actionOrders.js (`attackOrder`, `attackLost`, `chase` spread), actionGame.js (case 'attack'), actionCombat.js (explicit-attack block) |
| Q2 | Members with no slot route got no order in 200-unit moves | DONE | actionOrders.js (`leftBehind`) |
| Q3 | Orders onto undiscovered sea or another island: a third of the army stood still, one failed route per member | DONE | actionOrders.js (`bestWay`, `shoreToward`, `unknownGoal`) |
| Q4 | Lane overlap regression at rivers and rubble | DONE (overlap); single file at narrows tried, reverted | actionOrders.js (`uncrossSlots` ranks) |
| Q5 | Shift-click capture pairs on large groups skip or reorder the first | DONE | actionGame.js (QUEUES_AFTER_JOB), actionOrders.js (`assign` behind, moveGroup busy members queue at once, job opts) |
| Q6 | Every infantry squad can capture | DONE | actionDefinitions.js (`capture` = infantry; new `garrison` flag), actionGarrison.js, actionCapture.js (comment), Commander.Cursor.cs, Hud.Base.cs |
| Q7 | Ctrl+Q doesn't select like units | DONE | InputFacade.cs (WASD: Q select_type, Y select_local; v9 migration; DevShift), SettingsView.cs, Commander.Groups.cs (comments) |
| Q8 | QA tooling | DONE | tools/qa-group-moves.mjs, tools/qa-midgame-orders.mjs, tools/qa-ui-round.ps1, tools/fb-shots.mjs (`--scenario=qa`, vertical monitor), server/sim/devQaScenario.js (`fbqa`), GameBootstrap.QaChecks.cs, GameBootstrap.FeedbackShots.cs (two lines) |
| Q9 | Tests with thresholds | DONE | test/qa-group-moves-2026-12-28.test.js (8 tests; 6 fail on the old sim) |
| — | Air-only selection, base wheel panel size, P/F shared keys, 'coarse' failures, cutOff replans | RANKED for the lead | qa-findings.md 8–13 |

## Numbers (before → after)
- **Midgame, 186-unit attack:** starts within 2 s 17.1 % → 77.5 %; closer after 15 s 9.4 % → 99.4 %.
- **Clean field, attack with 200 units:**
  - never moved 33 → 0
  - lowest arrival 85.8 % → 99.5 %
  - routes 9667 → 4703
- **Clean field, move and amove with 200 units:**
  - no order 4 → 0
  - never moved 6 → 0
  - lowest arrival 97.4 % → 100 %
- **Clicks onto undiscovered sea:** 264 / 700 with no goal → 3; 'goal' failures 700 → 0.
- **Overlap:**
  - open 207 → 23
  - angled 239 → 0
  - river 158 → 16
  - rubble 405 → 136
  - breach 5071 → 2671
- **Shift-click capture pair, 60 units:** the first site was never taken → both taken in order. With 150 units after a
  move: wrong order → right order.
- **Scale bench (8 × 1000 units, 4000 buildings), matched pair:** step 197.4 → 199.7 ms mean, p95 300.5 → 296.2;
  path 6.7 → 8.2 ms. This bench ran before Q5 and Q6. Q5 only touches Shift-queued orders, which the bench does not
  issue.

Raw outputs:
- clean-field harness: `D:/Projects/se_scratch/fb/qamove_runs_before.txt`, `qamove_runs_after1.txt`
- midgame harness: `qamove_mid30_before.txt`, `qamove_mid30_after.txt`
- scale bench: `qamove_bench_before2.json`, `qamove_bench_after2.json`

## Play Mode / player checks
- Old build (player_allybuild), UI round with real input on the vertical monitor:
  `D:/Projects/se_scratch/fb/qamove_ui_before/` (30 PNGs, log `qamove_ui_before.txt`). 19 of the inputs were skipped
  because another lane's player had the foreground.
- New build (player_qamove): `--scenario=qa` in-player checks, plus the UI round again. Results are in the "After"
  section below.

## After (player_qamove, `node tools/fb-shots.mjs --scenario=qa`, log `D:/Projects/se_scratch/fb/qamove_qa_after/fb-shots.log`)
- `FB-QA qatype screen`: a rifle squad and a tank selected, select like units selected rifle_squad 35/37 and tank 22/22 (two squads were off screen); `map` (Ctrl) 37/37 and 22/22; no other types. The keys read `scheme WASD select_type Q select_local Y`. This PC's player is on the WASD scheme, where Ctrl+Q used to select every unit.
- `FB-QA qaqueue`: 108 units, a right-click capture of site 9 then a Shift + right-click capture of site 12. Both were accepted; the first site was taken at 8 s and the second at 39 s, in order. Screens: `D:/Projects/se_scratch/fb/qamove_qa_after/qaqueue_0_issued.png`, `qaqueue_1_first_taken.png`, `qaqueue_2_second_taken.png`, `qatype_screen.png`, `qatype_map.png`.
- The build compiled with 0 errors (`D:/Projects/se_scratch/fb/qamove_logs/build.log`).
- `npm test`: 994 pass, 1 skipped, 0 fail; the load test passes.

## Merge notes
- `server/sim/actionOrders.js`: assign, startOrder neighbours, moveGroup, groupRouteStep, laneRoute untouched, chase, and
  new functions at the end of the group-move section. Expect conflicts with any lane that edits moveGroup or assign.
- `server/sim/actionGame.js`: imports (`stageQa`, `attackOrder`), a new const by MAX_TEAMS, the field-order loop's
  groupJob line, case 'attack', and the `fbqa` stage key.
- `server/sim/actionCombat.js`: the explicit-attack block only.
- `server/sim/actionDefinitions.js`: the `unit()` capture line, and `repair_drone_team`'s capture → garrison.
- `InputFacade.cs`: the select_local / select_type rows, BindingVersion 9, UnpinSelectType, DevShift, and the Shift
  getters.
- `GameBootstrap.FeedbackShots.cs`: the `fbqa` stage key and one line calling QaChecks.

## Decisions for the user
1. Should the tracked infantry vehicles (Mechanized Infantry, Infantry Fighting Vehicle) capture objectives too? Today
   only foot squads do (Q6).
2. In the WASD scheme, select-units-on-screen moved from Q to Y, so that Q is select like units in both schemes (Q7).
3. Single file where lanes narrow: both versions made rubble worse, so it is not in. A queue at gaps (breach, gate) is
   the next step.

## Release notes

### Gameplay
- Right-clicking an enemy or a base now sends the whole selection there as one group: everyone sets off at once and
  keeps closing in while the target is out of sight, instead of most of the army standing still.
- Large groups no longer leave a few units behind with no order when some can't reach their place in the formation:
  they take the best way there.
- Orders onto unexplored sea or another island send units to the nearest shore that way, instead of leaving a third of
  the army standing.
- Every infantry squad can now capture objectives, mortar crews and repair drone teams included. They still can't
  garrison buildings.

### Interface
- Shift + right-click captures now work for big groups: queue several objectives and they are taken in order. A quick
  second Shift-click used to cancel the first order.
- Q selects every unit of the selected types in both key schemes, and Ctrl+Q does it across the whole map. In the WASD
  scheme, selecting all units on screen moved to Y.

### Fixes
- Formation slots no longer swap front and rear ranks, so columns stop crossing and piling up at river crossings and in
  rubble.
- Players whose select-like-units key had become unbound after a keybinding update get Q back, unless one of their own
  bindings uses Q.
