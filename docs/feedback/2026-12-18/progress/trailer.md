# Trailer and body cam audio (trailer)

Lane `fb/trailer`, from feature/unity-client fbb0f53. Trailer agent, 2026-12-24.

The 0.14 trailer leans on body cam footage, so the body cam's sound had to come into the game first: whatever the trailer plays under a body cam shot, the game's body cam view now plays too. There is no trailer-only body cam audio. The trailer itself (picture, music and edit) lives outside the repo, in `D:\Projects\se_scratch\trailer`.

## What changed

### Body cam sound (`AudioDirector.BodyCam.cs`, `GameBootstrap.BodyCam.cs`)
- **Breathing.** On foot, a calm breath loop eases into a hard one as the man's breathing rate rises (BodyCam.Breath: running, under fire). In a vehicle or an aircraft he does not breathe on the mic.
- **Footsteps.** Each footfall (BodyCam.Steps) plays a step, louder at a run (StepStrength):
  - snow when the lying snow is deep enough (Atmosphere.SnowCover over .35)
  - hard ground in the city (the urban echo over .45)
  - soil otherwise
- **His own rifle.** When the viewed man fires, a close rifle shot plays: the rifle recordings without the distance filter, a heavier one for a sniper. The rifle action and the case tinks follow it 45 ms later, and now and then a cloth rustle.
- **Radio.** Squad radio chatter with a squelch every 9 to 22 seconds, more often in a heavy battle (battleHeat). It is wordless, garbled formant noise, and it is not played in aircraft.
- **Static.** A burst of static as the view opens and when the signal drops (BodyCam.StaticBurst).
- **Cloth.** Now and then a cloth rustle with his steps.
- Everything is 2D, on the close mic (the existing low-pass on the listener), and stops when the body cam closes.

### The sounds (`tools/bodycam-audio.mjs`, `Recorded/bc_*`)
- 25 clips, all synthesized from scratch and seeded (deterministic), so no licence applies: two breath loops, four steps each on soil, snow and hard ground, four radio calls, two static bursts, three rifle actions and two cloth rustles.
- `node tools/bodycam-audio.mjs [ffmpeg] [out-dir]` rebuilds them (44.1 kHz mono, Ogg q6).
- Credited in `Resources/Audio/SOURCES.md` and `Credits.txt`.

### Body cam stability at a low frame rate (`BodyCam.cs`)
- The camera kick springs (pitch, yaw, push-back) and the on-foot eye-height spring were stepped once a frame. Below about 12 fps (frame steps near the .1 s clamp) the stiff springs went unstable and the eye became NaN: the body cam showed black on foot. They now use the substepped spring the attitude already used, stable at any frame rate.

## Not done
- No cheering sound: the game has none, and none was made. The trailer's victory beat plays fire and wind instead.
- The radio is wordless on purpose (no voice in the trailer, no voice assets in the repo).

## Checks
- The editor compiled the changes with no errors; the body cam was captured on foot, in a buggy, a tank and a helicopter for the trailer.
- `npm test` in the lane, once, at the end (result in the agent's report).

## Release notes
- Body cam view now has sound: your soldier's breathing, footsteps on soil, snow or pavement, his own rifle up close, squad radio chatter and signal static.
- Fixed the body cam going black on foot when the game ran at a low frame rate.
- Body cam firing now reads on screen: your soldier's own rifle flashes at the muzzle and lights the ground and men around him, a tracer leaves the barrel, a brass case flies out and smoke drifts off, with the camera recoil landing on the same frame as the rifle's kick.
- A tank's body cam shot now throws up a muzzle blast, a shock of smoke and a ring of dust around the hull.
- The body cam is steadier: the head camera no longer passes on the walk cycle's frame-to-frame jitter, turns ease in instead of snapping, footfalls nod the view less, and the handheld sway runs on the game clock.

## Second pass (2026-12-24): firing and a steadier body cam
- Cause of the jolts in the trailer captures: BodyCam.cs ran its springs, head sway and handheld noise on real time (Time.unscaledDeltaTime / unscaledTime), which Time.captureFramerate does not slow, so a frame-locked capture at ~6 fps ran every wobble about 6x fast. It now runs on the game clock (Time.timeScale is never changed in play, so players see the same timing), and BodyCamPost's grain clock too.
- Real body cam faults fixed for players too: the head bone pose is low-passed (45 ms position, 70 ms rotation), the yaw follow is .13 s (was .06, so a path corner snapped the view), and the footfall nod is about half.
- Why firing did not show: a rifle squad's volley is drawn spread over the squad (EffectsRenderer.Volley), never at the camera man's own rifle, so the first-person rifle kicked (the fire clip) with no flash. Now the wearer's shot waits for his fire clip's first frame (UnitRenderer.PovFiring) and EffectsRenderer.PovShot draws the flash, light, tracer, brass and smoke at his muzzle (weapon bone 13, flash hider at (.056, .765, .45) rig units), with the recoil kick in the same frame. Vehicles: PovShot adds the blast and dust ring at the gun.

## Third pass (2026-12-24): smooth driving, weak beats, models and battle look

### Vehicles drove in stop-and-go bursts (a game fault, not only the capture)
- Cause: the body cam drive keys send a move order a short step ahead of the vehicle, aimed from the client's interpolated position. That position trails the server by the snapshot delay (about 0.6 s in a frame-locked capture, less but non-zero for players). Each step therefore ended level with or behind where the server had the vehicle, so the arrival braking in actionOrders stopped it, and the next order started it again.
- Fix (`server/sim/actionGame.js`, `actionOrders.js`, `GameBootstrap.BodyCamControl.cs`): when the keys drive straight on, the client also sends the direction. The server lays the step out from its own position (`DRIVE_STEP` .5 ahead) and holds a run-on (`DRIVE_HOLD` .35 s) during which arrival braking allows for the distance still to come. A stop order clears it. In `test/action-bodycam-drive.test.js`, a lagged-view emulation (6 ticks) of the buggy, technical, armoured car and tank used to stall below half speed. It now holds above 95% of top speed. The vehicle still stops when the orders stop, and at once on a stop order.
- Capture check: 480 frames of the autumn drive moved an average of 6.4 thousandths per frame with 210 frames stalled before the fix (`b_drive_aut2`), and 22.7 with 0 stalled after (`b_drive_aut4`, `b_drive_win3`).

### Gunner's sight (`BodyCam.cs`, `BodyCamPost.cs`, `BodyCam.shader`)
- In a tank, holding the right mouse button looks through the gunner's sight.
  - The view is 22 degrees wide behind an illuminated reticle: a chevron, a stadia line with ticks and a range ladder.
  - The lens is round and dark at the rim, with no fisheye distortion.
  - The near plane sits past the muzzle, so the tank's own gun never crosses the glass.
- When the main gun fires, the sight jolts and blurs. The recoil is scaled down to what a narrow optic shows.

### Trench defenders stand on the fire step (`UnitRenderer.cs`, `UnitRenderer.Emit.cs`)
- Men manning a finished trench step forward onto the front fire step (.023 out, .016 up). Their heads and rifles now clear the parapet, so the body cam looks and fires over it instead of into the bank. This is visual only.

### Captures, walls and victory (`GameBootstrap.cs`, `EffectsRenderer.FlagRaise.cs`, `UnitRenderer.Cheer.cs`, `SoldierRig.cs`, `build_soldiers.py`)
- When a site is captured, the side's flag runs up a new pole at the capture point over 4.5 s and waves (one instanced draw, up to 16 flags).
- The capturing side's soldiers within 2.2 map units of the point cheer with their rifles up for 16 s, each man on his own beat. The cheer is a new 48-frame clip in the baked soldier rigs.
- A hit of 30 damage or more on a city wall, gate or tower now brings down a short fall of dust and debris at the impact. Along with the wall's crack and break damage bands, the wall visibly crumbles in stages before the last hit drops it into rubble.

### Battle look at distance (`EffectsRenderer.cs`, `EffectsRenderer.Combat.cs`, `EffectsRenderer.Tracks.cs`, `PerfFlags.cs`)
- Muzzle flashes, volley flashes and their dust scale with the camera distance (up to 3.4x at the far zooms, with a glow past 1.6x). Heavy-gun smoke scales the same way, so firing lines read at the wide and middle zooms.
- Tread marks no longer form a ladder of black rectangles. Each vehicle's marks chain from where its last mark ended, sit on the highest of three ground samples so bumps do not bury them, and are an earthy churned tone. On snow they are faint grey-blue ruts.
- `-perf-off battlefx` restores the old flash sizes and track tint for A/B.

### Models (`tools/blender`, rebuilt `.bytes` and atlases)
- Scout buggy pintle gun: a detailed heavy machine gun (riveted receiver plates, top cover, sights, spade grips, perforated barrel jacket and a brass ammunition belt). It replaces the plain grey block and uses a new gunmetal `gun` material key.
- Tank: the cupola has periscope hoods, a hinge, a handle, a locking wheel and a detailed machine gun. The barrel is smoother (28 segments), with a canvas mantlet cover, sleeve seams and latches.
- The LOD1 and LOD2 models are unchanged in budget: the new detail is in LOD0, which is drawn close only.

### FPS (stress scene: 8 civs, 8,000 units, 4,000 buildings; player built from this tree)
Runs alternated off/on. The Unity editor was open, so the machine was not quiet.

| run | far | middle | close |
|---|---|---|---|
| `-perf-off battlefx` (before) 1 | 28.9 | 14.6 | 39.0 |
| on (after) 1 | 30.5 | 14.8 | 37.1 |
| `-perf-off battlefx` (before) 2 | 29.8 | 13.9 | 32.8 |
| on (after) 2 | 29.5 | 14.9 | 38.0 |

The difference is within the noise. The middle segment's low frame rate is the existing cost of its instance count, the same off and on.

### Release notes
- Fixed vehicles driven from the body cam moving in stop-and-go bursts; they now drive smoothly and stop when you let go.
- Tanks: hold the right mouse button in the body cam to look through the gunner's sight, with its reticle and the jolt of the main gun.
- Soldiers manning a trench now stand on its fire step and fire over the parapet.
- Capturing a site raises your flag there, and your soldiers nearby cheer.
- City walls now crumble in stages under fire before they fall.
- Muzzle flashes and gun smoke now read from the wider zooms.
- Tread marks are now continuous earthy ruts (pale ruts in snow) instead of dark blocks.
- More detailed models: the scout buggy's machine gun, the tank's cupola and gun barrel.
