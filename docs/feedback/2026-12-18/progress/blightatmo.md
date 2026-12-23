# blightatmo: the Blight's atmosphere, telegraphs and sound (Round 3 "Blight look", part B)

Lane `fb/blightatmo`. Round 3 of the fun and visuals plan: the Blight should feel like weather and dread, not only a black slick.

## What changed

### 1. Blight weather (client)
- `Atmosphere.cs` has three new inputs, all 0 outside a Blight match: `BlightSky`, `Night` and `MassShade`. They only change constants on passes that already run, so they cost nothing extra.
  - **BlightSky:** a darker, olive-green sky and horizon, more overcast and less saturation. The sun and ambient light are a little weaker, there is less sun shaft and the fog is slightly closer.
  - **MassShade:** less light at the view when the camera is over thick slick. It samples 13 points round the focus at 4 Hz.
- `GameBootstrap.BlightAtmo.cs` (new partial):
  - **Gloom:** builds with wave pressure (.55 + .45 × pressure). It eases back in the breather, then climbs over the last 20 s before the next wave.
  - **Spore haze:** slow, wide, faint olive puffs drift off the thick slick near the view, using the shared particle ring. About 12 a second on High, 6 on Medium and none on Low or at strategic zoom.

### 2. Night waves (server decision, client look)
- `hordeDirector.js` `nightFor(wave, diff, finale, prev, frac)` decides whether a wave comes at night:
  - Never before wave 4, and never on a wave after a surge (wave % 5 = 1).
  - Never twice in a row.
  - The finale wave is always at night.
  - Otherwise the chance is 18 % plus .4 % per wave, or 45 % on a surge. It is scaled by difficulty (recruit .6 to apocalypse 1.4) and capped at 65 %.
- `horde.js` `planNight` decides when the breather starts.
  - It is deterministic: `hash2(wave, seed)` against the chance, in co-op modes only.
  - The value is saved in `h.night` (restore default 0, hash-stable) and sent on the wire as `horde.nt`.
  - The breather and 10 s warnings add "It comes after dark." and "Night is falling."
- Client: `HordeState.NightNext`. Dusk falls over the last 30 s of the breather and stays for the wave:
  - A moonlit blue sun at 20 %, blue ambient light and a dark sky dome.
  - More contrast and bloom, and no sun shafts.
- **Night lights** (`BlightNight.cs`): up to 4 illumination flares (1 on Low, 2 on Medium) over the front nearest the view. The user's note "the night-time flares do not look good" was handed to this lane, and the flares were reworked:
  - **The flare:** a hard magnesium-white star with a soft halo and a faint wide glow, hanging under a small pale parachute that its own light lights from below.
  - **Motion:** it sinks slowly, drifts with the wind and swings like a pendulum (about 3 s a swing, with a slower sideways sway). It flickers.
  - **Smoke trail:** puffs leave the star every .1 s. They are lit warm near the star, cool to the night's blue-grey as they spread, and stay up as the flare sinks.
  - **Moving light:** one pooled point light per flare follows the swinging star, capped by preset.
  - **Long, swinging shadows:** URP's additional-light shadows are off in this project, and per-flare shadow maps would be too expensive. Instead, the strongest flare near the view turns the main (moon) light toward the view from the flare's position, at 18–55° up. The main light warms to flare white and its shadows firm, so buildings, trees and units throw long shadows that swing with the flare. It reuses the main light's existing shadow map, so it costs nothing extra. It is off on the Low preset.
  - **Bloom and burnout:** the halo is kept small, so bloom stays soft without blowing out the screen. Over the last 18 % of a 24 s burn the flare gutters orange, sputters and fades, and its light fades with it.
  - **By day:** no illumination flares go up (only below night .55). The aircraft decoy flares (`EffectsRenderer.Air.cs`) are unchanged.
  - Front-line muzzle fire near the view briefly lights the ground. It uses the pooled combat lights, at most once every .08 s.

### 3. Corruption of the land (client)
- `MireCorruption.cs`: an R8 per-hex texture, `_SE_BlightTex`.
  - A hex held by the mass at half the fuse or more dies over about 45 s; a thicker mass kills it faster.
  - A hex the mass has left recovers over about 150 s.
  - It ticks at 4 Hz over the field's active list and the corrupted hexes only.
- `SECommon.hlsl`: `SE_Corruption` / `SE_CorruptionOwn`. They use the existing samplers (no new sampler) and return 0 when the flag is off.
- `Terrain.shader` (small, documented): one sampled input. Where the corruption is above 0, the albedo blends toward a grey, ashen dead earth with noisy edges. Shoreline aprons are left alone.
- `InstancedLit.shader`: trees read the corruption once per tree at the root, in the spare `fireI.r` channel. Corrupted foliage greys and darkens, and leaves thin a little.

### 4. Wave arrival
- Before a big wave (a surge or the finale), over the last 25 s:
  - The sky darkens further (`BlightSky` +.45, `Dim` up to −32 %).
  - At 12 s a distant horn sounds (the horn lowpassed with a long echo) over a 6 s ground rumble, with a slight camera shake.
- The announce line adds "They come in the dark." on night waves.

### 5. Minimap: where the next wave arrives
- `HordeMinimap.cs` draws a soft pulsing arc on the minimap rim, pointing at each lane the next wave will use, or at the living hives when there are no lanes yet (up to 4).
  - Amber between waves, pulsing faster over the last 20 s.
  - Red for the first 10 s of a wave.
- `Minimap.cs` exposes `DiscCentre`, `DiscRadius` and `MapToPanelFree` for it.

### 6. Sound (all synthesized in code, no recordings)
- **Heavy fire:** when the front near the view is under heavy fire (more than ~8 shots a second, full at ~38), extra machine-gun and rifle layers play, with Blight screeches and shrieks from the targets.
- **Big explosions in the mass:** shells and bombs with a blast radius of .2 or more on a thick mass play a wet burst (`blight_splat`: a thump through a swept two-pole resonator plus drops), followed by 1 to 3 delayed wet cracks.
- **Drone:** a low drone loop (16 s, seamless) rises slowly as a big wave approaches and follows the wave's pressure. It cuts to silence in the breather, and the bed music hushes too while more than 15 s are left.
- Credits: a line in `Resources/Audio/Credits.txt`.

### PerfFlags (`-perf-off=`)
`blightsky`, `sporehaze`, `corruption`, `nightlights`, `blightaudio`.

### Captures (tools/fb-shots.mjs, mire run)
New groups:
- `mireatmo`: the sky in a wave, haze at the edge and over the mass, a forced arrival and a forced night (wide, edge, close and operational views).
- `mirecorrupt`: the corruption aged 60 s, with the slick shown and then hidden.

Run them on their own (`--only=mireatmo,mirecorrupt`). After the mire, creature and hive groups the staged mass is mostly dead.

## Captures
- Before: `D:\Projects\se_scratch\fb\blightatmo_shots\before` (mire, mirecreatures, mirehive).
- After, first build: `D:\Projects\se_scratch\fb\blightatmo_shots\after` (all groups) and `after_atmo` (atmosphere and corruption alone).
- After, final build (stronger gloom and arrival, larger haze): `D:\Projects\se_scratch\fb\blightatmo_shots\after_atmo2`. This is also the "before" for the flare rework (its atmo_night_* frames).
- Night flares after the rework: `D:\Projects\se_scratch\fb\blightatmo_shots\after_flares2` (atmo_night_*, atmo_flare_0-2). The intermediate build is in `after_flares`.
  - The flare reads as a bright point with a soft halo and a lit smoke puff.
  - The ground under it is lit warm, and buildings, towers and trees throw long shadows away from it (atmo_flare_0, atmo_flare_2). The rest of the field stays dark.
  - Frame rate with 3–4 flares and 8,000–14,000 live particles: 46–64 FPS.

What I saw:
- **Night:** works and stays readable. Flares light a pool of ground, the slick's embers glow, and fire and tracers stand out (atmo_night_close, atmo_night_wide).
- **Corruption:** reads clearly once the slick is hidden or has gone. Grey, ashen land with dead, dark trees and a crisp edge to the green (corrupt_under_edge, corrupt_under_op).
- **Arrival and wave gloom:** visible but subtle at the default pitch. The sky band mutes and the land dims.
- **Spore haze:** too faint to see in stills over the black slick. It is a subtle effect in motion.

## Performance
Player at 1920×1080, High preset, same machine, frame rate at each capture:
- **Before:** mire_wide 53.7 / 75.4 / 66.5, mire_edge 76.4 / 60.7 / 79.0, creatures 77–128, hive 66 / 63.
- **After (all groups):** mire_wide 33.9 (first shot, warm-up) / 79.1 / 74.3, mire_edge 78.8 / 71.8 / 74.4, creatures 72–95, hive 68.6 / 68.4.
- **Atmosphere run alone, with 3,000–10,000 live particles:** sky and haze 69–105, arrival 64, night with 4 flares 59–70, corruption 65–72.
- No capture fell below 30 FPS except the first warm-up frame. All the new work runs at 4 Hz, or per corrupted hex, or reuses existing pools.

## Tests
Run after `git merge feature/unity-client`:
- `npm test`: 780 tests, 779 pass, 0 fail (1 skipped). This includes the two new night-wave tests in `test/blight-director.test.js`: the rules, and decided at the breather, on the wire, saved and restored, and off in Versus.
- Unity EditMode: 16 tests, 15 pass, 0 fail, 1 ignored (`D:\Projects\se_scratch\fb\blightatmo_logs\editmode.xml`).
  - The first two runs stopped at script compilation. One had an ILPostProcessor out-of-memory error and one a locked DLL, both while other lanes' editors were building.
  - The third run compiled and passed.
- Player builds: a1–a4 built cleanly, apart from two a4 attempts that failed on the same machine load (ILPP and Burst out of memory).

## Audio licences
- No new recordings. The drone, the far horn, the arrival rumble, the wet burst and the wet cracks are synthesized at load in `Horde/HordeAudio.cs`.
- The heavy-fire layers reuse sounds already shipped and credited (mg, rifle, blight_screech, blight_shriek).

## Release notes
- The Blight now brings its own weather: the sky turns a sick, darker green as a wave builds, spores drift off the slick, and the light fails over the thickest mass. It all eases back in the breather.
- Night waves: from wave 4 some Blight waves come after dark. You get a warning in the breather, the light fades, and flares hang over the front while muzzle flashes and fire light the ground. The finale always comes at night.
- The Blight kills the land it holds. Ground under the mass turns to grey ash and the trees die. It recovers slowly once the mass is driven off.
- Before a big wave the sky darkens, a distant horn sounds and the ground rumbles. A low drone rises as it comes and falls silent in the breather.
- Night flares look the part: a bright, flickering magnesium-white star under a small parachute that swings as it drifts down, trailing lit smoke, then gutters orange and fades.
- Night flares light the battlefield: the light moves with the swinging flare and throws long shadows that sweep across the ground, with a soft glow instead of a blown-out screen.
- The minimap rim pulses toward where the next wave will arrive: amber in the breather, quickening as it nears, then red as the wave lands.
- Heavy fire into the Blight sounds like it: layered gunfire and screams, and shells bursting wetly in the mass.
