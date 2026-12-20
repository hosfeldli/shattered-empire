# Lane: airhimars — progress

User request (verbatim): "The himars missiles should be smaller, launch fairly slow and launch in the direction that the tubes are facing and turn like the tank turrets. Also raise the flying height and have the flying units go up and down to attack or when in dog fights"

Branch `fb/airhimars` (from feature/unity-client 314597e). Done; captured, tested, balance-checked.

## HIMARS (missile battery)

- **The pod turns like a tank turret (server).** `vehicleBehaviour.faceTarget` now traverses a `turretYaw` for `missile_battery` at .7 rad/s (POD table) and the truck's hull stays put. A deployed battery only fires once the pod is laid within the shared LAY tolerance. The traverse keeps running during the reload, like the tanks. While packed, or while still setting up, the pod sits fore-aft (turretYaw = hull yaw).
- **The pod on the client.** `UnitRenderer.Launcher.cs` was rewritten:
  - The pod uses the tank-turret path (`TurretSlew`, Launcher rate .7, accel 1.4), so the client's traverse matches the server's.
  - It elevates in two stages. While turning it holds a small 6° lift; once within 90° of the aim it raises to the firing angle, 30° near to 55° far, at .45 rad/s. It holds there while engaged, then folds back to rest at .9 rad/s and swings fore-aft once the battery packs up.
  - The extra-tubes kit follows the pod frame.
- **Rockets leave along the tubes.**
  - `TryLauncherTube` gives each rocket one of the six tube mouths in turn, plus the pod's bore axis.
  - The flight (`EffectsRenderer.Himars.cs`) is a Bezier whose first leg runs along that axis, then curves over to the target.
  - It starts slow and accelerates, with progress = .15t + .85t² over the unchanged server flight time, so the rocket still lands at the same moment.
- **Smaller.** The body is .058 (was the generic missile size), with a small motor glow and a thin trail.
- **Launch light.** The yellow area flood is gone. Instead there are two small local flashes, at the mouth (range .42) and the backblast (range .34). Add a short backblast core, smoke pushed out behind the pod, a dust skirt and a few sparks.
- **Ripple.** With Extra Salvo the bonus rockets now leave .7 s apart (`WEAPONS.himars.ripple`, the launch event carries `dl`) and land as much later. Damage per rocket, the rocket count, and the 4.8 s cooldown are unchanged, so damage per minute is the same. Interceptors can only engage a rippled rocket after it has launched.

## Aircraft heights (server-authoritative; the client draws ground + altitude)

| Unit | Before | After |
|---|---|---|
| Helicopter, cruise / engaged | 1.25 / .8 | 1.65 / .95 |
| Drone, cruise / engaged | 1.5 / 1.0 | 1.95 / 1.2 |
| Drone swarm, cruise / dive / sink | 1.5 / 2.2 / .14 | 1.95 / 2.4 / .16 |
| Warthog (fighter), cruise / run / dive slope | 2.1 / .52 / .5 | 2.8 / .52 / .6 |
| Fighter Jet, cruise / attack run | 2.6 / 1.2 | 3.4 / .8 |
| Bomber, cruise / bomb run | 3.4 / 2.6 | 4.4 / 3.3 |
| Aircraft spawned aloft, high / low | 2 / .8 | 2.6 / 1.05 |
| Spore Spire, reaches up to / hit height | 1.7 / 1 | 2.2 / 1.2 |
| Mire worm swat, low-flier cut-off / alt | 1.1 / 1.1 | 1.4 / 1.3 |

The order is kept: helicopters lowest, then drones and Warthogs, with jets and bombers highest. The Spire and worm thresholds moved with the heights, so they still reach only low fliers: helicopters, drones, and Warthogs low on a strafing run. Anti-air guns, flak, missiles and bombing use distance and altitude windows that already covered these heights; the new test checks the order and the thresholds.

## Up and down to attack and in dogfights

- `actionFlight.dogfightAlt` replaces the flat "foe altitude + .35".
- Against a ground target, jets and Warthogs dive onto it: the height falls with the distance to the target, down to the attack-run height, and the aircraft climbs back to cruise afterwards.
- Against another aircraft, the height weaves around the foe's height. The weave is ±.9 for fixed-wing and ±.45 otherwise, and is phased per unit so two jets don't mirror each other. A hard turn costs up to .5 of height, and the result is clamped to [1, cruise + .8].
  - Probe: a jet in a dogfight ranged 1.05–4.2, with several climb and dive reversals.
  - Capture log: two jets between 1.0 and 3.2.
- Helicopters climb to cruise and drop to their engaged height (.95) to fire, then climb again. The landing let-down is faster (.06/tick, was .045), so landing takes about as long as before from the higher cruise.

## Client follow-ups

- Selection: aircraft are now picked at their drawn position (ground + altitude), in `Commander.ScreenOf`. With higher flight, picking at the ground point would miss.
- The fallback draw heights for aircraft without a server altitude match the new table.

## Drawn height compressed with zoom (client only, follow-up)

At the normal battle zoom (pitch about 50°, distance 8–9), a jet at 3.4 or a bomber at 4.4 straight above the screen centre was drawn above the top of the screen. `UnitRenderer.SetAirZoom` and `DrawAlt` (in `UnitRenderer.Flight.cs`) now compress the drawn height each frame from the camera's distance, pitch and FOV.
- Up to a knee, an aircraft is drawn at its true height. The knee is 1.3, or 0.25 × the camera distance when that is lower.
- Above the knee the height is squeezed so that the highest cruise (4.4), straight above the focus, stays within 80% of the top half of the view.
- The squeeze never goes below 0.3, so a dive still reads close in.
- From about distance 13 at the battle pitch outwards, nothing is compressed.
- The mapping is monotonic, so the height order and every climb and dive are kept.
- At distance 9 a bomber at 4.4 is drawn at 2.2, a jet at 3.4 at about 1.9, and a helicopter at 1.65 at about 1.5.

The server altitude and all gameplay (anti-air, Spores, the worm, bombing) are unchanged. Every client use of an aircraft's height goes through `DrawAlt`, so these stay together:
- the model, and with it its cast shadow;
- `TryGetAirPose`: gun runs, anti-air tracers and flares;
- `TryGetDrawnPoint`: selection through `Commander.ScreenOf`, and the camera follow;
- `EventPoint`: missile and rocket launch and impact points at aircraft;
- flak bursts, Spore Spire globs, and the worm's snap.

The FB-ALT capture lines now log drawn and server heights (`id=drawn/server`).

## Gameplay effect

- The HIMARS no longer turns its whole truck. A deployed battery facing away now waits up to about 4.5 s for its pod to come round before the first volley, where the hull used to turn. After that, retargets within the arc are quicker.
- Extra Salvo rockets land .7 s apart instead of together, with the same damage per minute and a slightly wider window for interceptors.
- Air combat numbers: see the balance check below.

## Balance check

`node tools/ai-behaviour-probe.mjs all 1,2 35` (25 maps × seeds 1,2 × 35 game-minutes, Adaptive AI), before (git archive 314597e server/sim) and after:

| Metric (50 matches) | Before | After |
|---|---|---|
| Jet kills per jet-hour (chasing share) | 20.0 (8.9%) | 18.7 (8.7%) |
| Jet kills: helicopter / jet / recon drone / one-way drone / Warthog / bomber | 72 / 39 / 41 / 44 / 19 / 2 | 50 / 45 / 40 / 24 / 20 / 1 |
| Built / lost: helicopter | 246 / 194 | 242 / 185 |
| Built / lost: Warthog | 75 / 47 | 81 / 48 |
| Built / lost: jet | 129 / 58 | 130 / 65 |
| Built / lost: bomber | 7 / 3 | 8 / 4 |
| Built / lost: recon drone | 167 / 117 | 173 / 119 |
| Built / lost: one-way drone | 575 / 448 | 675 / 497 |
| One-way drones landing damage | 224 of 448 (50%) | 270 of 497 (54%) |
| Aircraft lost, all types | 867 | 918 (the extra losses are the extra one-way drones built) |
| Artillery damage per gun-minute | 48.7 | 50.0 |
| Structures lost | 1305 | 1287 |

Air balance is broadly unchanged. Jets score 6% fewer kills per jet-hour, with fewer helicopter and one-way-drone kills (helicopters now cruise below the jets' weave), and more jet-vs-jet kills, since dogfights now resolve through climbs and dives. Helicopter losses fell 194 → 185. More one-way drones were built and a larger share landed damage. No retune was needed; it is worth watching helicopter survival in play.

## Shots

All under `D:/Projects/se_scratch/shots/airhimars/best/`.
- `D:/Projects/se_scratch/shots/airhimars/best/sheet_turn2.png`: eight frames of the turning battery. The pod swings on the bed, elevates, and a small rocket leaves along the tubes with a thin trail, followed by the second ripple rocket. There is no yellow flood.
- `D:/Projects/se_scratch/shots/airhimars/best/himarsturn_40.png`, `himarsturn_42.png`, `himarsturn_44.png`, `himarsturn_46.png`: single frames from the same sequence.
- `D:/Projects/se_scratch/shots/airhimars/best/himarsarc_06.png`: wider view of the rockets arcing to the target.
- `D:/Projects/se_scratch/shots/airhimars/best/sheet_dive.png`: Warthogs and jets diving onto an enemy group. The log shows the Warthogs cycling between about .75 and 2.7.
- `D:/Projects/se_scratch/shots/airhimars/best/sheet_dogfight.png`, `dogfight_08.png`, `dogfight_24.png`: two jets dogfighting over a town at different heights.
- `D:/Projects/se_scratch/shots/airhimars/best/heli_10.png`: a helicopter aloft over the village. The HIMARS pods are raised on the left.
- `D:/Projects/se_scratch/shots/airhimars/best/sheet_airzoom.png`: battle-zoom views before the height compression. HIMARS arcs show, but the high jets are mostly out of frame.
- `D:/Projects/se_scratch/shots/airhimars/best/airframe_06.png` and `sheet_airframe.png`: with the compression, at the default battle pitch and distance 9. The bomber (server 4.3–4.4, drawn 2.2) and a jet are both in frame, with their shadows. Helicopters are low over the field.
- `D:/Projects/se_scratch/shots/airhimars/best/diveclose_09.png`, `diveclose_10.png` and `sheet_diveclose.png`: closer in (distance 5.5), following a Warthog. It levels out low over a burning tank and fires its gun run, then climbs back. The drawn height goes from 1.73 down to 0.81 and back, against a server height of 2.8 down to 0.77. The dive reads, but it is shallower on screen than its true height.

## Tests

- New: `test/airhimars-2026-12-20.test.js` has 5 tests:
  - the pod traverses with the hull still;
  - the Extra Salvo ripple, with damage unchanged;
  - the height order and the Spire and worm thresholds;
  - the dogfight climb and dive, and the helicopter dip;
  - determinism.
- `npm test`: 712 tests, 711 pass, 0 fail, 1 skipped (the existing skip).
- The Unity player build compiled with 0 errors. After the merges of feature/unity-client 16aaeac (e385c62) and 1c0e04d (87ec2b2), with the height compression, npm test again gives 712 tests: 711 pass, 0 fail, 1 skipped. The Unity build again succeeds with 0 errors.

## Open issues

- **Battle-zoom framing: fixed** by the client-side height compression above. Close in, the squeeze stops at 0.3, so in a close, low view the very highest fliers (a bomber at 4.4) can still leave the top of the frame. That is a deliberate trade so the dives stay readable.
- The capture camera sits somewhat farther out than the requested distances. This affects the shots only.
- Pre-existing staging quirk: dev-feedback battery himars[1] sits 3.4 from its mark, inside the 3.5 minimum range, so it repositions first.
- AA tracers and flak bursts draw at the server altitude. They follow the raised heights correctly, but now cover a longer climb.

## Release notes

**Gameplay**
- The HIMARS now turns its launcher pod like a tank turret instead of turning the whole truck, and only fires once the pod is laid on the target. Extra Salvo rockets ripple out of the pod 0.7 s apart; damage is unchanged.
- Aircraft fly higher: helicopters lowest, then drones and Warthogs, with jets and bombers highest. Spore Spires and the Mire worm still reach only low fliers.
- Jets and Warthogs dive onto ground targets and climb back out, helicopters dip down to fire, and dogfighting jets now climb and dive around each other instead of circling on one level.

**Visuals & audio**
- HIMARS rockets are smaller, leave slowly along the pod's tubes and accelerate as they curve toward the target. The pod swivels, raises to fire and folds back to rest. The launch is a local flash and backblast instead of a yellow flood.
- Aircraft are selected where they are drawn in the sky, not at the ground below them.
- Zoomed in, high aircraft are drawn closer to the ground so jets and bombers stay on screen over the battle. Shadows, selection, tracers and missiles follow the drawn aircraft. Zoomed out, they fly at full height.
