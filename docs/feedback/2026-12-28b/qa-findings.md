# Harsh QA round — group moves, orders, selection, UI (lane qamove, 2026-12-28b)

User: "Do a harsh feedback round where behavioral tests are done on the UI and unit behavior. Moving large groups of units will often result in them not moving or only a few moving, especially with objective moves."
Added during the round: "All infantry like units should be able to capture an objective. The shift click objective captures still don't work and ctrl + q doesn't select all like units."

Build under test (before): `D:/Projects/se_scratch/fb/player_allybuild/` (0.18.0 + crashreport, server at 47841361).
After: `D:/Projects/se_scratch/fb/player_qamove/` (this branch).
Severity: **S1** = the order visibly fails (units stand still, a key does the wrong thing); **S2** = wrong or ugly but
the order completes; **S3** = friction or confusion.

## How it was measured

| harness | what it does |
|---|---|
| `tools/qa-group-moves.mjs` | Clean field on mill_crossing and hollow_vale with 20, 50, 100 or 200 mixed units. Orders: move, attack-move (`amove`), capture, attack (right-click an enemy). Grounds: open, town, river, rubble, gate, ally, enemy. Counts units with no order, units that respond within 2 s, units that arrive, time to 90 % and 95 %, units that never moved, stragglers with their reasons, and route failures by reason. `--sim=<tree>` runs another sim, such as the before tree. |
| `tools/qa-midgame-orders.mjs` | Runs a 30-minute all-AI match on the same map recipe as the reported match aca0dc (random continents, seed 1529124093, size 104, 2v2), then hands seat 0 to the harness. Army, near40 and far60 groups are ordered to move, attack-move, capture and attack. |
| `test/qa-group-moves-2026-12-28.test.js` | The cases as server tests with thresholds (listed below). |
| `tools/qa-ui-round.ps1` + `server/sim/devQaScenario.js` (`-battle fbqa`) | The real player in sandbox with 108 mixed units, 8 helicopters, 4 jets and an enemy squad. Uses SendInput to drive box select, control groups, F1, double-click, Q, attack-move, H, S, the wheels, the event log, pause, speed, the minimap, alerts, Esc, and an air box plus patrol. Saves a PNG after each step. The window goes on the vertical monitor. |
| `tools/fb-shots.mjs --scenario=qa` (`GameBootstrap.QaChecks.cs`) | In the player, through the click and key code paths: select-like-units on screen and map-wide, and a right-click capture followed by a Shift + right-click capture. |
| telemetry (BigQuery `se_telemetry.server_match_minute`, read-only) | Route calls and failures by caller and reason for real matches. |

## Telemetry: what players hit

Match **aca0dc** (0.18.0, 2 humans + 2 AIs, 41 min, max 289 units):

| caller | routes | failed |
|---|---|---|
| command (player orders) | 1828 | **628 (34 %)** |
| navigation | 3481 | 643 |
| combat | 1508 | 39 |

Failure reasons over the match: coarse 659, goal 488, fine 153, cut 10; `cutOff` 1434.
Player-order route failures in other matches: 92e0af 5.5 %, 96d292 10.7 %, 639edc 5.3 %, 2c5273 0.4 %.
AIs stay under 0.5 %: they never click unreachable ground and never right-click an unseen building.

## Findings, ranked

### 1. S1 — Right-clicking an enemy or a base (the "objective move") leaves most of the army standing — FIXED
*Steps:* in the 30-minute match, take a 186-unit army and right-click a hostile guard post about 18 away. The client
sends `{c:'attack'}` for a click within 19 px of an enemy or on a hostile building.
*Expected:* the whole army sets off.
*Actual:*
- 17 % moved within 2 s.
- After 15 s, only 9.4 % were any closer, and 41 units were still idle at 5 s.
- In 200-unit clean-field runs, 33 units never moved at all.

*Cause:* an attack order had no group move.
- Each member chased the target alone, only on one tick in nine, and only while the target was in sight.
- A building seen through the fog goes out of sight for 2 s after the order, so every member waited.
- Members out of range of a visible target waited for their 1-in-9 tick.

*Fix:* `attackOrder` (server/sim/actionOrders.js).
- Members further than 6 from their stand-off spot march there together as one assault group move.
- Every member keeps the target, with its own stand-off spot.
- While the target is out of sight, a member still walks to its spot (`attackLost`). It drops the attack only once it is
  there with nothing in sight.
- A lost target no longer stops a marching member dead.

*After:*
- 186-unit midgame attack: starts within 2 s went from 17.1 % to 77.5 % (the rest are in combat or garrisoned), and
  closer after 15 s from 9.4 % to 99.4 %.
- near40 group: starts 17.5 % → 82.5 %, closer 21.6 % → 100 %.
- Clean field, attack with 200 units: never moved 33 → 0; lowest arrival 85.8 % → 99.5 %; routes 9667 → 4703, so the
  same order now costs half the routing.

### 2. S1 — Shift + right-click captures on a large group: the first capture is skipped or done last — FIXED
*Steps:* select 60 or more units, right-click or Shift + right-click site A, then quickly Shift + right-click site B.
The client sends `{c:'capture', queue: true}` (Commander.Action.cs ActionContextOrder). That client path is correct, so
the fault is on the server.
*Actual:*
- With 60 units, a capture on A followed by a Shift-capture on B in the same moment: A was never taken, and the whole
  group went to B.
- With 150 units, a move, then a Shift-capture on A, then a Shift-capture on B (a few ticks apart): before the fix, A was
  taken at once and the move was lost. With only the first part of the fix, B was taken at 121 s and A at 172 s, the
  wrong order.
- Small groups (8 to 10) worked, which is why it looked random.

*Causes:*
- (a) Every field order, queued or not, cleared a member's place in the group route queue (`groupJob`). Most members of
  a large order wait there for a few ticks, so a Shift-click in that window erased the first order for all of them.
- (b) Members of a large *queued* order that were already busy were deferred into a new route job. They took the queued
  order only when that job reached them, after any order queued in the meantime.

*Fix:*
- A Shift-queued move, capture, attack, deploy or collect goes behind the waiting route.
- A busy member queues the order at once with no route; it is routed when taken up.
- The waiting route's own turn keeps what was queued after it.

*After:* both tests below pass: both sites are taken in order with 60 units and with 150 units. Both fail on the old sim. In the rebuilt player, the click path (`qaqueue`) with 108 units right-clicked site 9, then Shift + right-clicked site 12. Both orders were accepted, and the sites were taken at 8 s and 39 s, in that order.

### 3. S1 — Ctrl+Q doesn't select like units — FIXED (key scheme)
*Steps:* in the WASD camera scheme (Settings › Controls), select a rifle squad and a tank, then press Ctrl+Q.
*Expected:* every rifle squad and tank on the map, which is what Q means in the Arrow scheme and in the help text.
*Actual:* in the WASD scheme, Q was *select all units on screen*, and Ctrl+Q selected every unit you own. Select like
units was on Y. A player whose own binding took Q also had select-like-units left unbound (None) by the v8 key
migration.
*Fix:*
- Q is select like units in both schemes. On screen by default, the whole map with Ctrl, matching the hint "Select
  every unit on screen of the selected units' types (Ctrl: whole map; Shift adds)".
- WASD's select-on-screen moved to Y.
- Key migration v9 gives an unbound select_type back its Q (unless one of the player's own bindings holds Q).
- The Settings scheme note says so.

*Verified in the player:* the `qatype` check (`FB-QA qatype` lines in `D:/Projects/se_scratch/fb/qamove_qa_after/fb-shots.log`). For a rifle squad plus a tank, it selected 35/37 and 22/22 on screen and 37/37 and 22/22 map-wide, with no other types. This PC's player prefs are on the WASD scheme, which fits the report.

### 4. S1 — Mortar crews and repair drone teams could not capture — FIXED
Of the players' squads, only these two could not capture:
- `mortar_team` was excluded as cat `artillery`.
- `repair_drone_team` had an explicit `capture: false`.

Engineers are base-managed and can't be ordered, so they are unchanged. The tracked "infantry" vehicles (Mechanized
Infantry, Infantry Fighting Vehicle) are vehicles and still can't capture. **Decision for the user:** should those capture too?

*Fix:* `capture` is now every infantry squad. Garrison eligibility used to be "can capture", so it moves to a separate
`garrison` flag (server actionGarrison.canGarrison, client Commander.Cursor / Hud.Base). Mortar crews and drone teams
still can't enter buildings. The AI's capture groups now also count these two.

### 5. S1 — In 200-unit moves, a few units get no order at all — FIXED
*Steps:* 200 mixed units, plain move or attack-move across a river or through rubble.
*Actual:* every run on the bad grounds had 4 units with no order and 6 that never moved.
*Cause:* the formation route queue left a member with no route to its slot and no fallback, so it kept its old order
(usually none).
*Fix:* `leftBehind`: such a member takes the best way it has to the group's point. This applies in the same region only,
to at most 24 members per order, counted as `navStats.leftBehind`.
*After:* move 200 and amove 200 went from 4 to 0 with no order, 6 to 0 never moved, and lowest arrival 97.4 % → 100 %.

### 6. S2 — An order onto the fog over sea or onto another island makes a third of the army stand still — FIXED
*Steps:* 700 units on the continents map, 40 random right-clicks, some over undiscovered water or across the sea.
*Actual:* 264 of 700 units got no goal. Every member logged a failed 'goal' route (700 failures), a large share of the
'goal' failures in real matches.
*Fix:* `bestWay` fails the goal once for the whole order. Members go to the shore point that way (`shoreToward`): the
furthest point they can stand on along the line to the click.
*After:* 3 of 700 with no goal; 'goal' failures 700 → 0.

### 7. S2 — Lanes overlap at rivers and rubble (a regression) — FIXED in part
*Steps:* `move-scenarios` (4 maps): 60+ units in formation through open ground, at an angle, over a bridge, through
rubble and through a breach.
*Actual:* bodies overlap where they shouldn't. Overlap in body-ticks: open 207, angled 239, river 158, rubble 405,
breach 5071.
*Cause:* `uncrossSlots` (the 2-opt that keeps slot paths from crossing) swapped a front-rank unit with one behind it, so
lanes crossed again at the first narrowing. The lanes themselves are not the cause: with lanes on and uncross off,
overlap is low.
*Fix:* the swap keeps ranks in order along the line of travel. A unit more than .3 behind is never swapped to the front.
*After:*

| scenario | overlap before | overlap after |
|---|---|---|
| open | 207 | 23 |
| angled | 239 | 0 |
| river | 158 | 16 |
| rubble | 405 | 136 |
| breach | 5071 | 2671 |
| court | 505 | 480 |
| assault | 5945 | 4896 |
| gatefall | 1124 | 836 |

Time to 90 % arrived is the same or better: open 41.9 → 39.6 s, rubble 45.4 → 39.8 s.
*Still open:* single file where the lane narrows. Two versions were tried and reverted:
- Using the leader's waypoint whenever there is no room beside the lane point: rubble got worse (136 → 309) and so did
  open ground (23 → 74), though breach improved (2671 → 2068).
- Testing for no room on either side: it never fired on these maps.

Breach and assault overlap stays in the thousands. That is the crowd at the wall, and it needs a queue at the gap
rather than lane geometry.

### 8. S2 — Attack-move: up to 17 % of the group "doesn't move" in the first 2 s — by design, needs a visual
In amove runs, 83–92 % respond within 2 s at 100–200 units. The rest have stopped to fire at a target on the way (an
enemy in range near the river). That is attack-move doing its job, but from the camera it looks like part of the group
ignored the order.
*Proposal:* a short "engaging" pulse on those units' rings, or a march order that never stops to fire.

### 9. S2 — Air: there is no way to select only the aircraft — NOT FIXED (UI; the airctl lane's area)
There is no hotkey or button that selects only aircraft. A box near the HQ also picks up ground units with the
helicopters, and Q needs an aircraft selected first.
*Proposal:* a "select all aircraft" key (Alt+Q, or the idle-air button) and a separate air row on the selection panel.

### 10. S2 — The base wheel and its info panel cover a third of the screen — NOT FIXED (base UI lanes)
`D:/Projects/se_scratch/fb/qamove_ui_before/21_base_wheel.png`: at 1408x792 the wheel sits on the base and the panel
covers the bottom right. The user called this "useless and glitchy". It is the other lanes' area (base perimeter UI).

### 11. S3 — Shared hotkeys
- **P** is both pause and *aircraft patrol*. Patrol wins while aircraft are selected, so with a mixed selection P does
  not pause. With no aircraft selected it pauses the match (where allowed) when the player meant to patrol.
- **F** is both attack-move and *flip line facing*. Flip only applies while drawing a line, but the settings list shows
  both on F with no note.

*Proposal:* move air patrol to Shift+P or the air panel, and mark shared keys as shared in Settings.

### 12. S3 — 'coarse' route failures are the biggest bucket in real matches — NOT INVESTIGATED
aca0dc had 659 'coarse' failures (the coarse region graph finds no way). In the 30-minute match they are a few per
order, and in clean fields they never happen. The next step is to replay aca0dc's failed orders, but telemetry doesn't
store their points. That needs a `route_fail` sample (point pair and reason) in the minute rows.

### 13. S3 — `cutOff` 1434 in aca0dc
Units are cut off mid-route by a building placed on the path or a bridge that is gone. Each one replans, which the
player sees as a "stop and think" pause. It isn't measured per order yet.

### 14. S3 — The OS-input UI round can't run reliably on a shared desktop
Other lanes' players take the foreground. In the first runs, 46 of 60 inputs were skipped: the script refuses to type
into a window that isn't ours. With the window on the vertical monitor, 19 were skipped, and the minimap click moved the
camera off the base, so the air box step found nothing. The in-player checks (`--scenario=qa`) don't need focus, and the
order and selection results rest on them and the server tests.

## Tests with thresholds (`test/qa-group-moves-2026-12-28.test.js`, 8 tests)
1. 200 mixed units, plain move across mill_crossing: no member left without an order, ≥ 98 % respond within 2 s, ≥ 95 %
   arrive within 75 s.
2. 200 mixed units, attack order on a far enemy squad: same thresholds, plus ≥ 90 % keep the attack.
3. An attacked HQ out of sight after the order is still closed in on: mean distance falls by more than 5 in 15 s.
4. An order onto undiscovered sea: at most one 'goal' failure, and ≥ 8 of 10 members move.
5. `uncrossSlots` keeps rank order.
6. A Shift-click pair of captures, 60 units, issued in one moment: both sites are taken, A before B.
7. A move, then two Shift-queued captures, 150 units: ≥ 140 hold both captures, and A is taken before B.
8. Every player infantry squad can capture; mortar crews and drone teams can't garrison; a lone mortar crew takes a site.

On the old sim, 6 of the 8 fail. Tests 1 and 4 pass: test 1's clean field has no river to strand members, and test 4 is
a guard.

## Server cost (8 civs × ~1000 units, 4000 buildings, `tools/scale-bench.mjs`)

| run | step mean ms | step p95 | navigation | path | routes / fails |
|---|---|---|---|---|---|
| before (base sim) | 197.4 | 300.5 | 52.8 | 6.7 | 4074 / 6 |
| after | 199.7 | 296.2 | 52.1 | 8.2 | 4549 / 12 |

These two runs were made one after the other as a matched pair. An earlier pair ran while other lanes loaded the
machine: map generation was 55 % slower and step time read 235 vs 310 ms. Systems I didn't touch were 22–30 % slower in
that pair too, so it was discarded. The after run does 12 % more routes for 1.5 ms more path time per tick: attack
orders now move as a group, and left-behind members now get a route.
