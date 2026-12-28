# Lane airctl: progress (2026-12-28b)

Branch `fb/airctl` (from dfe93a44). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

The user: "There needs to be a better way to select air troops and control them." And: "Also remove the flooding and
airdrop events."

## Item 1: air selection and control (DONE, verification below)

**What was there.** Aircraft were picked at their drawn height already (airhimars), the command view already drew air
icons with their own frames, and the selection panel had Strike, Attack, Patrol and Return. What was missing: a way to
reach the air wing (only clicking aircraft in flight or a control group), any way to pull aircraft out of a mixed box of
tanks and helicopters, any order that keeps aircraft with an army, and any feedback of what a selected aircraft is doing
(the snapshot carried the mission and its hex, and nothing drew them).

**What changed, and why**
- **Select the air wing: `select_air` (J), and the air wing chip.** One key and one HUD chip select every aircraft you
  own, map-wide. Shift adds; pressing again within 0.4 s brings the camera to them. The chip sits first in the
  control-group row (bottom right), shows how many aircraft you have, how many are flying, how many are at base
  (refuelling, rearming or ready) and how many are on the way back, warns amber when none are flying and some are
  heading home, and lights when the whole wing is selected. Map-wide (not on screen) because aircraft are spread over
  the map and are usually off screen when you want them.
- **Split a mixed selection with the same key.** With aircraft and ground units selected, J keeps the aircraft and
  remembers the ground part; J again swaps to the ground units and back (SC2's Tab idea, without Tab, which UI Toolkit
  uses for focus). Shift+J keeps only the ground units. The selection panel shows "Aircraft only (n)" and "Ground units
  only (n)" buttons while the selection is mixed. This covers "box select that can filter air vs ground" without a
  modifier on the box drag itself: box once, split with one key.
- **Aircraft are easier to click:** a drawn aircraft is picked about 24 px out (ground units 18 px).
- **Escort (new order, server `actionAir.airEscort`).** Click one of your ground units (or an ally's): the aircraft fly
  over it wherever it goes and attack enemies within 3.5 of it (jets fly their oval round it, helicopters and drones
  re-centre their circuit, fighter jets hunt aircraft there). They refuel and rearm on their own and come back to it;
  if the unit is lost they orbit where it was. With only aircraft selected, a right-click on a friendly ground unit
  gives the same order. Also in the unit command wheel's Air missions. Why: there was no way to keep helicopters with
  an armoured push except re-ordering them every few seconds.
- **Air attack and escort clicks name the unit clicked** (picked where it is drawn), so the server does not guess
  from the ground point.
- **Order feedback at altitude** (`Commander.DrawAirOrders`): for every selected own aircraft a fine line from where it
  flies to what it is doing (patrol area, escorted unit, target, base), the order's area as a dotted ground ring, a
  target crosshair for attacks and strikes, and a small ground mark with a drop line under the aircraft so its place
  over the map reads at every zoom. Colours: patrol sky blue, attack/strike red, escort green, return white.
- **Tool chip:** while an air order waits for its click it says what to click ("Attack · click an enemy", "Escort ·
  click one of your ground units").
- **Snapshot:** the air array's two unused slots now carry the order's radius x 10 (slot 2: area patrol, escort) and
  its unit (slot 5: escorted unit or attack target). No new fields, no extra traffic for ground units; old clients
  ignore them. Protocol version not bumped (compatible both ways).
- Help kept in step: Field guide ("Aircraft and patrols", "Selecting"), a loading tip, the key list (binding v9,
  `select_air`, pinned unbound if a player already uses J), wheel texts.

**Files**
- server: `server/sim/actionAir.js` (AIR.escortRadius/escortRepath, AIR_MISSIONS + 'escort', airEscort, escortFollow,
  missionScan, airWire slots 2 and 5), `server/sim/actionGame.js` (dispatch), `server/sim/actionFlight.js`
  (ORBIT_ORDERS + escort).
- client: new `Runtime/Session/Commander.AirWing.cs`; small hooks in `Commander.cs` (pick scale, attack/escort target),
  `Commander.Action.cs` (right-click escort, overlay call), `Commander.Groups.cs` (key); `Runtime/UI/Hud.Air.cs` (Escort
  button, split buttons, air wing chip, chip titles), `Hud.Command.cs` (chip in the group row), `Hud.DefenseBar.cs`
  (tool chip), `Hud.Base.cs` (wheel), `Hud.cs` (tip), `FieldGuide.cs`, `Input/InputFacade.cs`, `SE.Hud.uss`;
  protocol decode: `Core/Protocol/Messages.cs`, `BinarySnapshot.cs`, `ProtocolDecoder.cs`, `Core/Units/UnitStore.cs`.
- test: `test/airctl-2026-12-28.test.js`.
- captures: `server/sim/devAirScenario.js` ('fbair', hooked in actionGame.stageScenario), group 'airctl' in
  `GameBootstrap.FeedbackShots.cs`, `--scenario=air` in `tools/fb-shots.mjs`, `PerfFlags.OffAirCtl` (`-perf-off airctl`).
- `Commander.Waypoints.cs`: one line, aircraft on a drawn air order skip the ground route lines.

**Play Mode checks:** J with nothing selected (whole wing, J twice: camera), box a mixed army then J, J, Shift+J;
the chip counts while aircraft take off, return and refuel; Escort a tank and drive it; right-click a tank with only
helicopters selected; selected aircraft show their lines and areas; attack a moving enemy and see the crosshair.

## Item 2: remove the flooding and airdrop map events (DONE)

- Removed completely: the flood (river crossings closed, units pushed out, routes re-planned, navigation flood mask,
  the flood water meshes and SE/FloodWater shader, churn particles) and the supply drop (the crate, its claim and
  contest rules in the cache collection, signal smoke, the AI's contest of it, its banner, minimap marks and staged
  shots).
- Kept: the **storm front** (not named by the user): grounding, AI avoidance, warnings, weather stamp, minimap ring and
  banner all still work. So `mapEvents.js`, `MapEventRecord.cs` and `GameBootstrap.MapEvents.cs` stay, trimmed to the
  storm (the brief listed them for removal; deleting them would have removed the storm too). The lobby option "Map
  events" stays (it now only turns the storm off) with new help text.
- Wire: `mev` entries are storm only, `[id, 0, phase, left, x, z, r]`; the client skips any other kind.
- Files: `server/sim/mapEvents.js`, `actionAIEvents.js`, `actionEconomy.js`, `actionNavigation.js` (setFlood and its
  two checks removed: a small edit in qamove's area, no routing behaviour change otherwise), `actionGame.js`,
  `devFeedbackScenario.js`, `matchRules.js`, `persist.js`, `tools/fb-shots.mjs`; client `GameBootstrap.MapEvents.cs`,
  `MapEventRecord.cs`, `Hud.Shell.cs`, `MainMenu.Blight.cs`, `GameActions.cs`, `Minimap.cs`, `GameBootstrap.cs`,
  `GameBootstrap.FeedbackShots.cs`; deleted `EffectsRenderer.MapEvents.cs`, `Resources/Shaders/FloodWater.shader`.

## Merge notes
- `actionNavigation.js` (qamove owns): three removed lines (`'flood'` in NAV_LATE, the flood checks in roadOnly and
  costRaw) and the `setFlood` method. Take both sides.
- `Commander.cs` / `Commander.Action.cs` / `Commander.Groups.cs` (qamove may touch selection/orders): one-line hooks.
- `Hud.Command.cs`, `Hud.Selection.cs` area, `SE.Hud.uss` (upgrade1 moves the base perimeter bar to the bottom): the air
  wing chip lives in the bottom-right control-group row; check it does not collide with the new bottom bar.
- `actionGame.js` airMission dispatch and the 'fbair' staging: one line each.
- `Commander.Waypoints.cs` (qamove may touch routes): one line in DrawOrderRoutes (`if (AirOrderShown(id)) continue;`).
- `GameBootstrap.FeedbackShots.cs`: the battleKey allow-list and RunOf gain 'fbair'/'airctl' (other lanes add theirs to the same lines).

## Verification
- `node --test test/airctl-2026-12-28.test.js`: 4/4 pass. Air suites (action-air, air, aiair, airwing, airhimars,
  nofuel-oneway, weather-storms, mire-air, repair-drone-team): 55/55 pass.
- Full `npm test` (run once, before the new rules on test workers): 1000 tests, 999 pass, 0 fail (1 skipped), exit 0.
- Unity build (BUILD_LOCK, cache server): Succeeded, 0 errors -> `D:/Projects/se_scratch/fb/player_airctl/`.
- Captures (1920x1080, staging 'fbair' = `server/sim/devAirScenario.js`, group 'airctl',
  `node tools/fb-shots.mjs --scenario=air`; before = same build with `--perf-off=airctl`, which turns off the chip,
  the split row, the escort button, the air order lines and the click radius):
  `D:/Projects/se_scratch/fb/shots_airctl/{before,after}/airctl_{hud,mixed,split,wing,wing_close}.png`.
- Fixed after looking at the shots: (1) selected aircraft on patrol or escort drew their server routes as a tangle of
  thick green slabs over the whole area (also in the before shots); an aircraft whose order the air overlay draws now
  leaves its route out of the ground route lines; (2) the split buttons were pushed off the right edge of a mixed
  selection's full order strip, so they now have their own labelled row above it; (3) the area ring dots are denser and
  smaller so the ring reads as a ring; (4) air order line widths follow the zoom (thin slabs close up before);
  (5) the chip's state text is 12 px (10 px was hard to read).

## Release notes
### Gameplay
- Aircraft can escort: click one of your ground units (or right-click it with only aircraft selected) and they fly over it wherever it goes, attacking enemies that come near it, refuelling and rearming on their own.
- The flood and supply-drop map events are gone. The storm front that grounds aircraft is the one map event left; the lobby's Map events option now only turns storms on or off.
### Interface
- New air wing chip at the bottom right: how many aircraft you have, how many are flying and how many are at base. Click it, or press J, to select every aircraft; press twice to bring the camera to them.
- With aircraft and ground units selected together, J keeps only the aircraft and pressing it again swaps to the ground units (Shift+J: ground units only). The selection panel offers the same split as two buttons.
- Selected aircraft on patrol or escort no longer draw their flight routes as a tangle of thick lines over the map.
- Selected aircraft now show what they are doing: a line from the aircraft to its patrol area, escorted unit, target or base, the order's area on the ground, and a mark on the ground under each aircraft.
- Aircraft are easier to click in flight, air attacks and escorts take the unit you click, and the order chip says what to click.
