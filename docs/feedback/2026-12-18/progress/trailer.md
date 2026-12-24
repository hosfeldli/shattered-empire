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
