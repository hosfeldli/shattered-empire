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

## Fourth pass (2026-12-25): the Mire clip, close soldiers, a cloth flag and close-range battle effects

Every addition has its own `-perf-off` switch (PerfFlags), so each can be compared before and after and in the stress scene. Close-range additions only spend particles when the camera is close: the body cam, or the command camera under a distance of 6. At tactical and strategic zoom each costs one distance test.

### The camera never goes under the Mire (`CameraFloor.cs`, `RtsCamera.cs`, `BodyCam.cs`, `GameBootstrap.Horde.cs`; `-perf-off camfloor`)
- Cause: the cameras were held above the terrain only. The Mire's heap stands up to a man's height over the ground, so a low camera (and the trailer's Mire shot) went under its surface.
- Both cameras are now held above the heap top (`MireBodies.HeapTop`) under the eye and a little ahead of it. The lift rises at once and eases back down.
- The trailer's Mire shot was re-shot. It was checked every 12 frames from frame 60 to 420, and the camera never goes under the surface.

### Close soldiers (`se_soldier.py`, rebuilt `Soldier*.bytes`, `UnitRenderer.CloseSoldier.cs`, `InstancedLit.shader`; `-perf-off soldier2`)
- Proportions: heads (with headgear and team band) are at .91 scale and hands at .88, so the men no longer read as toys. Both soldier sets were rebuilt with LODs. The close figure stays within budget: the rifleman is 19,236 of 20,000 triangles.
- Materials within about 20 m of the lens:
  - cloth: a finer weave with relief and a matte response;
  - skin: a soft sheen;
  - helmets and plates: matte.
  The detail fades out with distance and is skipped past it.
- The command camera at its closest zoom (under a distance of 2.5) now draws the nearest men, at most 48, with the detailed close figure the body cam uses.

### Cloth flag (`FlagCloth.shader`, `EffectsRenderer.FlagRaise.cs`; `-perf-off clothflag`)
- A captured site's flag is now a 24 x 12 cloth grid, bent into a travelling wave by its vertex shader.
- It is two-sided, lit by the sun with shadows, and shows the side's colour with a pale hoist band and an emblem (a ring and a five-point star) under a fine weave. The panel flag returns with the switch off.

### Mire up close (`MireSlick.shader`, `MireCreature.shader`; `-perf-off mirewet`)
- Near the lens the tar is wet and glossy: a capped Fresnel sky reflection and a tight highlight, with ember veins that glow into the bloom.
- A creature that is hit flares its cracks with a small warm rim. Before, a flat cream sheen made struck creatures look like pale ghosts.

### Body cam lens (`BodyCam.shader`, `BodyCamPost.cs`, `BodyCam.cs`, Settings > Camera > Body cam lens effects; `-perf-off lensfx`)
- The edges of the lens fall a little out of focus.
- A fast turn smears sideways along the turn, scaled by the view's yaw rate. Slow turns stay sharp, and Reduced motion turns it off.
- Lens dirt (smudges, wipe streaks and specks) only shows when something bright behind it lights it, such as a blast, a fire or the sun.
- The grain has a faint colour in it.
- Players can turn all of this off with the new setting.

### Smoke and light (`Billboard.shader`, `EffectsRenderer.SmokeLight.cs`, `Atmosphere.cs`; `-perf-off smokelight`)
- Fires and blasts light smoke from inside and from below (the effect lights are summed at more than twice the old weight), and the sun's rim on smoke is stronger.
- Battle haze builds with each blast in view and settles over about 12 s. It thickens the sun shafts, by up to 1.9 times.

### Close blasts (`EffectsRenderer.Blast2.cs`; `-perf-off blast2`)
- A ground burst near a close camera throws:
  - a column of earth straight up that hangs and falls back;
  - more clods;
  - a fast dust shock ring.
- It leaves a crater that fills by biome (snow sifts back in on snow, dark water pools on wet ground) and a scorch that stays.
- At combat zoom the command camera shakes, scaled by the shake setting. The body cam already shook.

### Buildings and water (`EffectsRenderer.BldCollapse.cs`, `EffectsRenderer.Splash.cs`; `-perf-off bldcollapse`, `-perf-off splash`)
- A building coming down near a close camera sheds big masonry slabs from its upper storeys, spills a wider rubble heap and leaves a low dust pall over the site. This adds to the existing storey-by-storey collapse.
- A shell landing in water near a close camera throws a crown of spray and two spreading wave rings, and leaves the water frothing white.

### Ground and vehicles (`EffectsRenderer.Ground2.cs`, `EffectsRenderer.VehFx.cs`; `-perf-off ground2`, `-perf-off vehfx`)
- Moving infantry squads near the view trample a path into the ground: churned mud, or packed grey-blue snow. The path chains per squad, like the tread marks, within the vehicle loop's existing budget.
- Vehicles at speed raise a rolling dust plume on dry ground (snow spray in snow).
- Hurt vehicles show their state: under 70% health they trail grey smoke; under 35% they pour black smoke and flames lick from the deck and light the hull.

### Grade (`Atmosphere.cs`; `-perf-off grade2`)
- More contrast (+7) and colour (+6 saturation).
- A lower bloom threshold (1.1, was 1.35) and a little more bloom, so muzzle flashes, tracers, fires and blasts glow.
- Day-night is unchanged and still visual only.

### Tactical zoom (`InstancedLit.shader`; `-perf-off tactical`)
- Between combat and tactical zoom, troops and vehicles carry a thin rim of their side's pure hue on their sides (not their decks). A side reads without the selection rings, and a unit stands off the ground as a silhouette. It fades in from a distance of 1.2 to 4 and out from 45 to 80.

### Not done
- Vehicle suspension bob and animated road wheels: not changed. Tracks already scroll in InstancedLit surface 14.
- Mire creature movement: not changed. Only their materials were changed.
- No new shoreline foam shader. Shell splashes were improved instead.

### FPS (stress scene: 8 civs, 8,000 units, 4,000 buildings; player built from this tree)
For each switch the runs went off, on, off, on, where "on" means everything is on. Each cell is far / middle / close fps. The editor was idle (play mode stopped) and no other build ran, but another agent's editor process was open.

| switch | off 1 | on 1 | off 2 | on 2 | mean change (on minus off) |
|---|---|---|---|---|---|
| `all 13` | 28 / 13.4 / 35 | 30.5 / 15.1 / 36.2 | 28.2 / 14.5 / 33.8 | 26.2 / 14.6 / 36.2 | 0.3 / 0.9 / 1.8 |
| `lensfx` | 31.8 / 14.2 / 32.9 | 29.6 / 14.1 / 30 | 30.2 / 14.9 / 32.5 | 31.9 / 15.5 / 36 | -0.3 / 0.3 / 0.3 |
| `smokelight` | 31.6 / 14.3 / 37.4 | 29.6 / 14.7 / 37.2 | 29.8 / 14.8 / 41.8 | 29.2 / 14.8 / 33.7 | -1.3 / 0.2 / -4.1 |
| `blast2` | 30.9 / 14.6 / 34.4 | 29.7 / 14.3 / 38 | 30.9 / 14.4 / 40.4 | 30.1 / 14.4 / 36.6 | -1.0 / -0.1 / -0.1 |
| `ground2` | 30.6 / 14.2 / 32.5 | 29.3 / 15.3 / 40.7 | 29.8 / 15.2 / 32.1 | 30.3 / 14.5 / 36.2 | -0.4 / 0.2 / 6.2 |
| `vehfx` | 29.8 / 15.3 / 32.8 | 30.4 / 15 / 40.7 | 30.5 / 14.7 / 36.2 | 31.5 / 14.5 / 31.2 | 0.8 / -0.3 / 1.5 |
| `bldcollapse` | 29.3 / 14.7 / 33.1 | 30.3 / 15.3 / 37.2 | 30.9 / 14.9 / 34 | 30.8 / 14.5 / 36.5 | 0.4 / 0.1 / 3.3 |
| `mirewet` | 29.1 / 14.2 / 36.9 | 30.5 / 13.8 / 36.1 | 30.9 / 14.4 / 37.1 | 30.1 / 14.2 / 34.3 | 0.3 / -0.3 / -1.8 |
| `splash` | 29.5 / 15.3 / 35.4 | 30 / 15.2 / 30.9 | 29 / 14.8 / 39.4 | 30.9 / 14.2 / 32.2 | 1.2 / -0.4 / -5.8 |
| `grade2` | 29.3 / 15.2 / 39.3 | 30.3 / 15.4 / 40.7 | 28.7 / 15.1 / 40.6 | 31.1 / 14.3 / 37.7 | 1.7 / -0.3 / -0.8 |
| `tactical` | 30 / 14.7 / 33.8 | 30.7 / 14.4 / 33.4 | 30.8 / 15.1 / 37.6 | 30.7 / 14.9 / 36.8 | 0.3 / -0.2 / -0.6 |
| `soldier2` | 28.3 / 14.5 / 31.2 | 30.6 / 14.6 / 37.1 | 29.6 / 14.5 / 41.6 | 31.3 / 14.2 / 32.4 | 2.0 / -0.1 / -1.6 |
| `clothflag` | 31.6 / 14.2 / 41.4 | 29.9 / 14.4 / 39.7 | 29.1 / 15.2 / 39 | 30.3 / 14.6 / 37.7 | -0.3 / -0.2 / -1.5 |
| `camfloor` | 30.1 / 14.5 / 35.8 | 31.1 / 14.9 / 35.4 | 30 / 13.8 / 36 | 28.5 / 14.7 / 34.7 | -0.3 / 0.7 / -0.9 |

- No switch has a cost that repeats across both pairs. The far and middle figures move by under 2 fps either way.
- The close segment varies by up to 9 fps between identical runs, so its changes are noise. The close-camera effects (blast2, splash, bldcollapse) do not fire in the stress scene: it has no close camera.
- The middle segment (about 14.5 fps) and the far segment (about 30 fps) are the same with everything off. Those are existing costs of the stress scene, not of these changes.
- After these runs the smoke's fire light was cut from two light sums per smoke pixel to one, the same count as before pass 4.

### Release notes (fourth pass)
- Fixed the camera dipping under the Mire's surface. Neither the command camera nor the body cam can go below it now.
- Close-up soldiers look more natural: smaller heads and hands, real cloth weave, skin sheen and matte helmets, and full detail at the closest zoom.
- Captured sites now fly a waving cloth flag in your colour with an emblem.
- The Mire up close is wet, glossy tar with glowing embers. Struck creatures no longer flash pale.
- Body cam lens: subtle edge focus, a smear on fast turns, lens dirt that catches explosions, and film grain. Turn it off in Settings > Camera > Body cam lens effects.
- Fires light the smoke above them, and sun shafts thicken as battle haze builds.
- Blasts near the camera throw a column of earth and a shock ring, and leave craters that fill with snow or water.
- Shells landing in water nearby throw spray crowns and wave rings.
- Infantry trample paths into mud and snow as they move.
- Vehicles kick up dust at speed and smoke, then burn, as they take damage.
- Buildings collapsing nearby shed big slabs and leave a dust pall.
- A firmer colour grade; muzzle flashes, fires and blasts now glow.
- At tactical zoom, troops and vehicles carry a thin rim of their side's colour, so sides read without the selection rings.
