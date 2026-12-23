# daynight: the day-night cycle (for 0.14.0)

Lane `fb/artaudit` (the world and art agent). The user's request: "add a day-night cycle to the game".

## Design

**The cycle**
- One full cycle is 20 minutes: 16 minutes of daylight with dawn and dusk at its ends, and 4 minutes of night. Night is a quarter of the daytime.
- A match starts 90 s after sunrise, in the morning.
- The cycle blends the four existing time-of-day presets (dawn, day, dusk, night, each on the biome's own light). Over the 16-minute day:
  - dawn eases into day over the first 2 minutes;
  - day holds until the last 2 minutes, which ease into dusk.
- Over the 4-minute night:
  - dusk eases into full night over the first minute;
  - night holds for 2 minutes;
  - the last minute eases back into dawn.

**The light**
- The sun moves along one arc:
  - it rises at the dawn preset's bearing (east);
  - it reaches the biome's noon height at the day preset's bearing;
  - it sets at the dusk preset's bearing (west).
- Then the moon carries the light on round through the north, highest mid-night, back to the sunrise bearing.
- The direction is continuous all the way round, so shadows turn smoothly with no jump at sunset or sunrise.
- Sky, fog and the grade blend between the presets:
  - sun tint and strength, ambient, horizon and fog colour, fog range;
  - exposure, saturation, white balance, shadow strength;
  - valley mist, sun shafts, lit windows, unit lift and water reflection.
- The sky panorama follows the dominant phase (the dawn, day, dusk or night photograph). The night photograph carries the stars.
- **Night lights.** The lit windows of bases and towns (`_SE_CityPower`) come up through dusk and are brightest at night.
- **Readability at night.** Night is the existing night preset, a dark blue moonlight, not black. Units are kept brighter than the land (`_SE_UnitLift` 1.32), and rings and icons are unaffected.

**Server-authoritative**
- The server sends `defs.DAY_CYCLE { period: 1200, day: 960, start: 90 }` (`server/sim/dayCycle.js`).
- The hour is the match clock (`game.time`), which is saved with the match. Every player and spectator, a restored save and a rejoin see the same hour.
- The client reads the snapshots' interpolated match time (`UnitStore.RenderTime`), so the light never steps between snapshots. The cycle pauses with the match and speeds up with it.

**Blight**
- Blight matches have no cycle. The server sends `DAY_CYCLE: null` there and in tutorials.
- The Blight keeps its own scripted, wave-driven nights (dusk over the breather before a night wave, the wave fought in the dark under flares).
- Should a scripted night ever run with the cycle on, it overrides the cycle: `Atmosphere.CycleFrame` eases the cycle's weights back to the day as the scripted night darkens, so the two never stack.
- Why: the Blight's nights are a gameplay telegraph tied to the waves. A clock-driven night on top would either double the darkness or blur that signal.

**Gameplay**
- Visual only. Night changes no vision, detection or combat.

**Off switches**
- Settings, Graphics: "Day-night cycle" (default on). Off keeps a fixed day.
- `-tod dawn|day|dusk|night` fixes a preset, as before.
- Feedback captures run with a fixed day unless `-daycycle` is given.
- `-daytime S` pins the clock S seconds into the cycle.

**HUD**
- A small dial beside the match clock: a sky arc over a horizon line, with the sun crossing it by day (amber when low) and a crescent moon by night.
- It is hidden when the cycle is off.
- It is repainted only when the body moves a visible step (about 120 steps an arc), not every frame.

## Files

| Side | File | Change |
|---|---|---|
| Server | `server/sim/dayCycle.js` | New: `DAY_CYCLE`, `dayCycleOf(game)`, `timeOfDayAt(t)` |
| Server | `server/sim/actionGame.js` | `defs.DAY_CYCLE` getter |
| Client | `Effects/Atmosphere.cs` | `CycleTime`, `CycleWeights`, `CycleSun`, `BlendMood`, `CycleFrame` |
| Client | `App/GameBootstrap.DayNight.cs` | New: reads the cycle at the welcome; sets the cycle time every frame |
| Client | `UI/Hud.DayDial.cs` | New: the dial |
| Client | `UI/Hud.Shell.cs`, `Resources/UI/SE.uss` | The dial in the clock |
| Client | `App/GameSettings.cs`, `UI/SettingsView.cs` | The setting |
| Client | `App/GameBootstrap.FeedbackShots.cs` | The `daynight` capture group (`--scenario=ref --only=daynight`) |
| Test | `test/day-cycle.test.js` | The cycle tests |

In `Atmosphere.cs`, every preset lookup `T*[tod]` is now a weighted blend. The fixed time of day puts all the weight on one preset, so the fixed presets look as before.

## Verification

**Captures** (player dn2, Mono, `node tools/fb-shots.mjs --scenario=ref --only=daynight --biomes=temperate,boreal,autumn`)
- Location: `D:\Projects\se_scratch\fb\artaudit_shots\daynight\dn2` (`dn1` was the first build).
- Per biome, at tactical zoom with the clock pinned: `*_dawn|noon|dusk|night_units` (the staged units) and `*_base` (the home base).
- `*_dusk_seq_0..8` steps through dusk every 20 s of cycle time (880 to 1040 s).
- `sheet_<biome>_units.png` lays the four phases side by side.
- Seen:
  - warm long-shadowed dawns, a high noon sun, amber dusks with the sun low in the west;
  - a dark blue moonlit night where the land, water and pads all read;
  - the base's lamps and lit windows come up at night;
  - the dusk sequence moves smoothly, with no jump in the light or the shadows.
- Night units: `TUnitLift` was raised (dusk 1.26, night 1.55; `pair_night_lift.png`). Infantry are still small and low in contrast at night at tactical zoom. Rings and icons are drawn by the HUD and are unaffected.

**Frame time** (6 s per case at the staged units, tactical zoom, the clock running at 20x real time in the cycle cases; Mono player, other lanes building on the same machine)

| Biome | Fixed day | Noon | Dusk | Night |
|---|---|---|---|---|
| Temperate | 17.77 ms (p99 33.0) | 16.94 (32.3) | 17.35 (32.1) | 18.47 (40.5) |
| Boreal | 17.79 (23.2) | 17.86 (28.5) | 18.08 (29.3) | 18.65 (35.9) |
| Autumn | 19.31 (52.8) | 19.83 (40.5) | 20.99 (107.3) | 20.63 (40.4) |

- The cycle costs nothing measurable by day. Night is about 1 ms slower (lit windows and lamps).
- The worst single frames, 50 to 150 ms in every case including the fixed day, track the load from the other lanes.
- Per frame, the cycle adds a few dozen multiply-adds. The ambient probe is re-written only when its colour has moved past a small step, about every half second during a transition. The sky panorama changes four times a cycle and crossfades.
- Shadows rotate at about .15 to .25 degrees a second by day, so the cascades do not visibly shimmer. The moon swings faster (about .9 degrees a second) under weak night shadows.

**Tests**
- `npm test`: 844 passed, 0 failed (includes `test/day-cycle.test.js`, 4 tests: the cycle in defs, none in Blight or tutorials, the morning start and phase order, the hour across a save and restore).
- EditMode: 20 tests, 19 passed, 1 skipped, 0 failed.

## Follow-ups (2026-12-23)

**Night units.** The fix is a unit-only lift; exposure and the terrain are unchanged.
- `SE_UnitNightLift` in `SECommon.hlsl` runs on troops and vehicles only (`InstancedLit` surfaces 6 and 8). It does three things:
  - raises the floor of the unit colour to a cool moonlight share of its albedo;
  - adds a moonlit top light;
  - adds a cool rim that is stronger on the upper surfaces.
- `Atmosphere` drives it through `_SE_UnitNight` (weight, then a moon colour). The weight is the night weight plus .45 of dusk, so it is 0 by day and in non-biome grades.
- Vehicle headlights and marker lights were skipped. The meshes have no light tags, so placing lights would need per-model authoring. That is not cheap.

**Dawn.**
- Dawn mist was cut from 2.0 to 1.1 and the fog range pushed from .86 to .97.
- Dawn exposure was cut from .14 to .07 and the horizon tint tempered.
- The sky reflection on water at dawn and noon dropped (dawn .36, noon .3, dusk and night still .55), so the lake no longer turns milky.

**Settings switch.** The Settings switch now also overrides the pinned capture clock, so it can be checked live in a capture run. Two dev hooks on `Hud` support the check: `DevDayDialShown` and `DevSettingsPage`.

**Captures** (player dn4, `node tools/fb-shots.mjs --scenario=readable --only=daynightfight`, opt-in group on the 'fbreadable' fight; dawn from dn3 `--scenario=ref --only=daynight`)
- Locations:
  - `D:\Projects\se_scratch\fb\artaudit_shots\daynight\dn4fight` (and `dn3fight`);
  - `D:\Projects\se_scratch\fb\artaudit_shots\daynight\dn3` (dawn; compare with `dn2`).
- `dnf_<noon|dusk|night>_selected`: six tanks selected, HUD on, with the dial beside the match clock (a sun by day, a moon at night). A `_clean` copy of each has no HUD.
- `dnf_<noon|dusk|night>_infantry`: five rifle squads selected at tactical zoom. At night the squads read as moonlit figures inside their rings, and the tanks have a cool rim. The ground stays dark blue.
- `dnf_night_fight_0..3`: the lines trading fire at night. Muzzle flashes, tracers and fires read bright against the dark.
- Live switch: `dnf_switch_off` and `dnf_switch_on`, plus `dnf_settings`, the Settings > Graphics page with the switch. The log:
  - with the switch off: `cycle time -1, dial shown False` (a fixed day, the dial hidden);
  - with it back on: `cycle time 1080, dial shown True` (night again).
- Dawn (`dn3/*_dawn_*` against `dn2`): low warm light with long shadows. The haze is lighter, and the lake and the ground keep their colour instead of washing out.

**Tests**
- `npm test`: 845 tests, 844 passed, 0 failed.
- EditMode: 20 tests, 19 passed, 1 skipped, 0 failed.

## Release notes

- New day-night cycle: matches now pass through dawn, day, dusk and night. A full day lasts about 20 minutes, with about 4 minutes of night, and every match starts in the morning.
- The sun crosses the sky and shadows turn with it. The sky, haze and colour grade shift through warm dawns, amber dusks and a dark blue moonlit night with stars, and the lights of bases and towns come on at dusk.
- Night stays readable: moonlight is a dark blue, not black, and units, rings and icons stay clear. The cycle is visual only and does not change vision or combat.
- Everyone in a match sees the same time of day: it follows the match clock, so spectators, a reconnect and a loaded save all match.
- Blight modes keep their own wave-driven nights instead of the cycle.
- A small sun-and-moon dial beside the match clock shows the time of day. Settings > Graphics > "Day-night cycle" turns the cycle off for a fixed day.
- Units stand out at night: troops and vehicles catch a cool moonlit rim and top light, so infantry no longer disappear into the dark ground. The terrain stays dark.
- Dawns are clearer: less mist and a softer glare on water, so dawn reads as low warm light with long shadows instead of fog.
