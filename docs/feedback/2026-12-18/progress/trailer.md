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
