# heli: attack helicopters line up their shots (2026-12-23)

Lane `fb/heli`, branched from `feature/unity-client` at 1f3b2fc.

The user asked: "The helicopter should launch the missiles straight in front of it, this will help with the body cam as well. It doesn't need to continuously fly, it can line up the shots."

Before this change the helicopter flew a ring round its target and fired whenever its reload was up. The rockets were drawn from the middle of the airframe straight at the target. Measured at launch, the target was on average 92-115 degrees off the helicopter's nose, so most rounds left sideways or backwards.

## What changed

### Server: hover, yaw and fire straight ahead

Files: `server/sim/actionAir.js`, `actionFlight.js`, `actionCombat.js`, `unitShape.js`.

- **Firing spot.** The helicopter now picks a firing spot when it has a ground target. The target is either the one it was ordered onto or one its gunner picked up in reach.
  - The spot is on the helicopter's own side of the target, at 0.8 × its weapon range (2.23).
  - The helicopter flies there and brakes into a hover. Patrol and station orders no longer let it fly through without stopping.
  - Code: `actionAir.lineUpStep`; the spot is stored in `u.heliHold`, which is in `UNIT_KEYS`.
- **Nose on target.** While it hovers, and over the last 1.4 of its approach, the nose stays on the target (`actionFlight.rotary`). It turns at the helicopter's existing yaw rate.
- **Fire only when aligned.** `actionCombat` fires the rockets only while the target is within 9 degrees of the nose (`LINE_UP.cone` .16 rad; `lineUpFire`).
  - The helicopter's chase step is skipped, because it flies its own approach.
  - The upgrade anti-tank missile (`fireAtgm`) is limited to targets within 29 degrees of the nose. It is no longer fired over the shoulder.
- **Between salvos.**
  - The helicopter holds its spot while the target stays within ±0.55 of the standoff. If the target leaves that band, it lines up again from where it is.
  - After 3 launches from one spot it sidesteps 0.5 rad round the target, alternating sides, with its nose still on the target. It can keep firing during the sidestep.
  - If the target drops out of sight for a moment (smoke, the edge of vision) the helicopter keeps its spot for up to 4 s (`LINE_UP.grace`) instead of falling back to circling.
- **What is unchanged.**
  - With no ground target it flies its order's circuit as before.
  - A `return` order, bingo fuel, a dry tank or a `move` order drops the firing spot.
  - The AI's helicopter jobs are unchanged: hunt armour (`attack`), front `patrol`, and `return` when damaged.
  - The helicopter has no gun weapon on the server, so there was no gun behaviour to change. The chin gun is model detail only.
- **Performance.**
  - Per helicopter per tick: two map lookups and a distance, and only while it has a target.
  - The firing spot is one object per helicopter, reused, and a path array is made only when it re-plans.
  - No new snapshot traffic: the client reads the existing yaw.

### Client: rail launches, hover attitude, body cam

Files: `unity/Assets/ShatteredEmpires/Runtime/...`.

- **Rail mouths (`Military/UnitRenderer.Flight.cs`).**
  - Each aircraft's drawn pose (position, rotation with pitch and bank, scale) is noted as it is drawn (`NoteAirPose`, called from `AddAircraft`).
  - `TryAirRail` returns the mouth and axis of the weapon rail, alternating sides.
  - Helicopter positions, from `tools/blender/build_military.py helicopter`: rocket pods at (±.135, .105, .08) and the four-missile racks at (±.215, .094, .055).
  - The Warthog, fighter jet, bomber and drones have approximate wing stores.
  - The pose is stored in per-slot arrays that grow with the slots. Nothing is allocated per frame or per launch.
- **The launch (`App/GameBootstrap.cs` "launch").** Rockets, AAM, the anti-tank missile and the Warthog's kit rockets fired by an aircraft now leave from its rail along the nose.
  - The muzzle flash, the ground-unit back-blast and MissileLaunch's ground dust are replaced by `RailLaunch`: a small flash at the mouth, a back-blast and a puff of smoke blown back past the pod.
- **The flight (`Effects/EffectsRenderer.Rails.cs`, new; `Effects/EffectsRenderer.Combat.cs`, `Effects/EffectsRenderer.Missiles.cs`).**
  - The path is a cubic Bezier whose first leg lies along the rail: .45 of the range, at most 1.2.
  - The round starts at 30% of its mean speed and accelerates, then curves onto the target.
  - It arrives at the server's impact time.
  - The rocket body and trail, and the missile's body and trail, are the existing ones.
- **Hover and yaw (`Military/UnitRenderer.cs` FlySnapshot, `Military/UnitRenderer.Flight.cs` FlightAttitude).**
  - The drawn helicopter's nose follows the server's yaw, not its velocity. It is seen hovering with a pedal turn onto the target, and side-slipping with its nose on it.
  - Its attitude is worked out in the body frame: pitch from speed and acceleration along the nose, and a roll of up to 12 degrees into a side-slip.
- **Body cam.** Nothing in the BodyCam files changed. The helicopter cam already sits at the nose sight and banks with the airframe.
  - The rounds now start beside and below the lens (0.03 out, 0.13 behind) and leave straight ahead through the view.
- **Item 3, other aircraft.**
  - The fighter jet's missiles (fired within its 60 degree nose cone) and the Warthog's kit rockets now leave their rails along the nose, then turn onto the target.
  - Not changed: the Warthog's kit rocket can still be fired at armour behind it on the server (`actionUnitUpgrades.airRocket`). It would leave forward and swing round.

### Capture staging

- `server/sim/devFeedbackScenario.js` ('fbshots'): a helicopter of yours on a made-to-last, hold-fire enemy tank clear of the group (`heliLine` / `heliMark`).
- `App/GameBootstrap.FeedbackShots.cs` adds the group `helilaunch`. Run it with `node tools/fb-shots.mjs --player=... --only=helilaunch`. It shoots:
  - `helilaunch_hover_NN`: wide, every 0.5 s, with FB-HELI log lines giving the heading, bearing, angle off and speed.
  - Three series that begin on a launch: `_side_NN` (side-on), `_behind_NN` (from behind along the nose) and `_pov_NN` (the body cam).

## Numbers (tools/heli-lineup-probe.mjs, 4 seeds; E: a separate moving-tank probe)

| | before | after |
|---|---|---|
| A: time to kill a hold-fire tank from 5 away (s) | 21.6 | 21.6 |
| A: first launch (s) | 1.5-1.6 | 1.5-1.6 |
| target off the nose at launch, attack order (deg) | 92-115 | 0.0-0.3 |
| D: damage/s on a 1e5-HP tank | 22.8 | 23.5 (one seed 22.8) |
| B: area-patrol damage/s over three tanks | 22.8 | 22.8 |
| target off the nose at launch, patrol (deg) | 98-101 | 0.0-0.1 |
| C: survival against one air-defence vehicle (s) | 8.8-9.0 | 8.8-9.0 |
| E: damage/s on a tank driving past | 18.2 (16.3-19.1) | 21.5 (19.1-22.8) |

- Time to kill, patrol damage and survival under AA are unchanged.
- Damage per second is reload-limited (2.4 s), so the ceiling did not move. The helicopter wastes fewer reloads now: it holds range instead of drifting out of it on its ring.
- Against a moving tank it does about 18% more. It still cannot beat its reload.
- Raw output: `D:\Projects\se_scratch\fb\heli_shots\probe-before.txt` and `probe-after.txt`.

## Screenshots

All in `D:\Projects\se_scratch\fb\heli_shots` (build 2; the first run's frames are in `run1\`).

- `helilaunch_pov_01.png`: the body cam. A missile leaves the right rack straight ahead under the nose through the view, toward the target.
- `helilaunch_pov_00.png`, `_pov_06.png`: the body cam lined up on the target, which sits centred under the nose.
- `helilaunch_hover_00..15.png` and the FB-HELI lines in `fb-shots.log`: speed 0 while hovering, the drawn heading on the bearing to the target (off 0.0 degrees) and a pedal turn of about 30 degrees, then a new lineup after a sidestep (frames 07-10).
- `helilaunch_side_NN.png`, `helilaunch_behind_NN.png`: third-person series. These are weak: the camera misses the helicopter in most of them, and a nearby rocket truck's launches show instead. The "since launch" timer the series keys on counts any aircraft rail launch, not only this helicopter's.

## To verify

- `npm test` (run once at the end): 862 tests, 860 pass, 1 skipped, 1 failed: `flares-2026-12-21` "flares fire against flak, airburst guns and the autocannon". The IFV case got 1 flare, not 2. The helicopter now hits from standoff and kills the 170-HP IFV before it draws a second flare (fire taken: 140 shots before, 51 after). The test now makes that IFV durable (1e5 HP), and its file passes: 4/4. New focused test `test/heli-lineup-2026-12-23.test.js` covers the nose cone at launch, the standoff and the hold release: 3/3 pass.
- The relevant suites are air, action-air, warthog-flight, airhimars, airwing, aiair, flares and ai-behaviour.
- Play Mode: order a helicopter onto a tank.
  - It should stop at about two hexes, turn its nose on, and fire straight out of the stub wings.
  - It should sidestep every third shot.
  - In the body cam (nose sight) the rounds leave forward through the view.

## Release notes

### Air
- Attack helicopters now line up their shots: they hover at standoff range, turn their nose onto the target and fire only once it is in front of them, sidestepping between salvos instead of circling.
- Helicopter rockets and missiles leave the stub-wing pods and racks straight ahead out of the nose, then curve onto the target. Through the helicopter's body cam they streak forward through the view.
- Fighter jet missiles and Warthog kit rockets also leave their wing rails along the nose before turning onto the target, instead of flying out sideways from the middle of the aircraft.
