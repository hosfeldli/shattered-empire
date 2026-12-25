# Destruction and battle visuals pass (fb/battlefx, 2026-12-25)

The user: "do a pass to improve the visuals of all destruction and battles".

## What it looked like before

Captured with the `fbbattlefx` staging (below) at 26869266 + the capture-only commits:
- **Battles:** already dense, with heavy brown smoke, blasts and missile trails. Craters on grass show as dark stamps. At tactical zoom the battle haze was off (it faded in only above view distance 6).
- **Persistent fires:**
  - A burning wreck the server keeps drew only a small `Fire(.15)`.
  - A burnt-out one drew a thin, short `Smoke(.16)`.
  - A damaged building's breach drew `Smoke`, and its fire came only at band 3 (under 35 % hp).
  - So once the kill's own 35–120 s emitter column ended, a fought-over field read as clean.
- **Wrecks:** typed wrecks kept their toy colours (only a .22 lerp toward char), with a small scorch.
- **Ruins:** facility ruins were low shells on soot with no silhouette. Fresh rubble heaps did not smoke.
- **Brick rubble:** one pinkish tone on grass, with a pink-tan dust apron.
- **Collapse:** the dust wave was a mid grey that disappeared on base paving.
- **Craters:** drawn only as terrain relief, so they were flat and invisible on a city plaza.

## Change

Client visuals, plus a dev staging on the server. No rule, wire or save changes.

### Smoke columns over what still burns (`EffectsRenderer.Plumes.cs`, new)

`Plume(p, size, kind, vigour)` feeds a column of sun-lit blast-sprite billows. Each column climbs, leans downwind and thins. There are four kinds:
- **oil:** black over burning fuel;
- **ash:** grey-brown over a burning building;
- **thread:** a thin grey line over a burnt-out hull;
- **ruin:** smoke plus pale masonry dust, with the odd lick of flame, over a heap younger than four minutes.

Limits:
- at most one billow per call, from the bootstrap fire loop's 0.15 s tick;
- no column off the view;
- no column where a kill's event emitter already pours one;
- fewer billows as the alpha ring fills: half above 60 %, none above 85 %.

`WreckBurn` gives a burning wreck a bigger fire, spilt fuel burning beside it and its oil column.

**Wired up** in `GameBootstrap.cs`:
- damage emitters (ash);
- burning wrecks (`WreckBurn`);
- smouldering wrecks (thread);
- new: `WarzoneRenderer.SmokingRubble`, the heaps in dust stage 0 or 1 (ruin).

### Wrecks look burnt (`WarzoneRenderer.Wreck`)

- Typed wrecks lerp .5–.68 toward soot, where they used to lerp .22.
- A larger scorch sits under the wreck, hot or cold, with a pale ash halo around it.

### Buildings and ruins

- **Band 2 burns** (`CityRenderer.Damage.cs`): a building at 35–60 % hp has a small fire in its breach, so it reads as hit and not only dirty.
- **Ruins have a silhouette** (`CityRenderer.Ruins.cs`): two or three charred wall stubs with jagged tops, plus a bent frame, stand out of a facility ruin.
- **Collapse surge** (`EffectsRenderer.Destruction.cs`):
  - a warm tan masonry-dust surge rolls out wider and lower than the old grey wave;
  - a dust column climbs out of the fall.
- **Brick rubble** (`WarzoneRenderer.Rubble.cs`):
  - heaps vary per seed between grey plaster, sooted brick and dull brick;
  - fresh heaps are darker;
  - the dust apron is a greyer tan.

### Ground

- **Craters read on paving** (`WarzoneRenderer.CraterMarks`): every server crater (`world.Impacts`) gets a charred bowl and a broken-earth ejecta ring as ground decals. They are stronger on urban tiles.
- **Battle haze at tactical zoom** (`EffectsRenderer.Battle.cs`):
  - The pall now fades in from view distance 2.5 (it used to be 6).
  - Near the ground the puffs are smaller.

### Perf switches (`Core/PerfFlags.cs`)

| Switch | Turns off |
|---|---|
| `-perf-off plumes` | the smoke columns |
| `-perf-off wreckfx` | the wreck charring |
| `-perf-off ruinfx` | band-2 fire, ruin stubs, collapse surge and brick tint |
| `-perf-off haze2` | tactical haze |
| `-perf-off craterfx` | crater decals |
| `-perf-off destfx` | all of the above |

### Capture staging (`server/sim/devBattleFxScenario.js`, `tools/fb-shots.mjs --scenario=battlefx`)

`fbbattlefx` is built on `fbrubble` (wreck field, ruins, breach) and adds the following.
- **Damage that holds still for the camera:**
  - wall pieces at 30 % and 55 % hp;
  - the rival city's depot at 15 % hp and its HQ at 30 %;
  - each holds a repair job that never progresses, so engineers don't mend them within ten seconds.
- **A big battle on open ground near your base:** tanks, rifles, mortars, SP guns, field guns, technicals and a missile battery on both sides, at 4× hp and in guard mode.
  - The lines face the rival city with yours on the far side, so your guns can't reach the staged damage. At 9 tiles out, the depot fell to your missiles in 5 ticks.
- **`fbbattlefxcollapse`** (sent mid-run) brings the depot down with `loseBuilding`. It carries the `demolish` event so the client draws the collapse.
- **The capture also stages:**
  - a seeded 8 s howitzer/mortar barrage;
  - a collapse sequence at 0.45 s, 1.3 s, 2.8 s, 6.5 s and 14 s;
  - an aftermath set at 120 s.

## Shots

- **Before:** `D:\Projects\se_scratch\fb\battlefx_shots\before\`, taken with the player built at 6d512b64, which has no visual changes. Both sets ran against the same lane server and staging (a25f3885).
- **After:** `D:\Projects\se_scratch\fb\battlefx_shots\after\`, the same staging and cameras.

Both sets have the same names, all prefixed `bfx_`:

| Subject | Combat | Tactical | Operational |
|---|---|---|---|
| Battle | `battle_combat` | `battle_tactical` | `battle_operational` |
| Barrage | `barrage_combat` | `barrage_tactical`, `barrage_after_tactical` | `barrage_operational` |
| Aftermath | `aftermath_combat` | `aftermath_tactical` | `aftermath_operational` |
| Wreck field | `wreck_combat` | `wreck_tactical` | `wreck_operational` |
| Ruin | `ruin_combat` | `ruin_tactical` | `ruin_operational` |
| Damaged building | `damaged_combat`, `damaged20_combat`, `damagedhq_combat` | `damaged_tactical` | — |
| Wall breach | `breach_combat` | `breach_tactical` | — |
| Collapse | `collapse_0_before`, `_1_burst`, `_2_debris`, `_3_dust`, `_4_settling`, `_5_shell` | `collapse_6_tactical` | — |

Side-by-side sheets (before on the left): `battlefx_shots\ba2_*.jpg` and `ba_*.jpg`.

**Release-note picks:** `D:\Projects\se_scratch\fb\battlefx_shots\notes\`

| File | Size |
|---|---|
| `battlefx_ruin_tactical.jpg` | 277 KB |
| `battlefx_aftermath_operational.jpg` | 341 KB |
| `battlefx_aftermath_tactical.jpg` | 261 KB |
| `battlefx_collapse_3_dust.jpg` | 180 KB |
| `battlefx_wreck_combat.jpg` | 271 KB |

All are 1920x1080.

**How visible it is:**
- **Clearly visible:**
  - the burning-building smoke columns at tactical and operational zoom (`ruin_tactical`, the HQ);
  - the field-wide pall and lingering columns in the aftermath at tactical and operational zoom;
  - the charred, burning wrecks at combat zoom.
- **Moderate:**
  - the collapse, which now has more smoke and dust (the pale surge is still subtle on grey paving);
  - the ruin stubs at combat zoom.
- **Small:**
  - wreck columns at operational zoom;
  - brick tint;
  - crater decals (few craters fell on paving in this staging).
- **Unchanged:** muzzle flashes, tracers and impacts, which were already busy, and wall breaches beyond the band-2 fire.

## FPS (stress A/B)

The release-like player was run with `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90`, at 1920x1080 windowed, reading the `SCALE segment` lines. The machine was shared with other lanes, so whole-frame FPS swung ±20 % between identical runs.

| Run | Far fps | Middle fps | Close fps | fx phase ms (far / mid / close) | warzone phase ms (far / mid / close) |
|---|---|---|---|---|---|
| off1 (`-perf-off destfx`) | 23.9 | 5.6 | 11.7 | 3.14 / 0.98 / 1.57 | 0.03 / 0.13 / 0.09 |
| on1 | 23.4 | 6.7 | 13.7 | 3.32 / 1.14 / 0.84 | 0.03 / 0.11 / 0.07 |
| off2 | 26.0 | 7.1 | 16.4 | 2.77 / 0.96 / 0.56 | 0.08 / 0.11 / 0.06 |
| on2 | 23.6 | 7.1 | 15.5 | 2.73 / 1.01 / 0.55 | 0.03 / 0.10 / 0.11 |
| off3 | 42.5 | 10.8 | 28.8 | 2.24 / 0.77 / 0.44 | 0.02 / 0.06 / 0.02 |
| on3 | 27.9 | 6.0 | 16.6 | 2.69 / 1.19 / 0.48 | 0.03 / 0.13 / 0.05 |
| before1 (6d512b64 player) | 24.9 | 6.8 | 14.5 | 2.37 / 0.78 / 0.78 | 0.03 / 0.16 / 0.05 |
| before2 | 24.4 | 7.1 | 14.2 | 2.75 / 1.06 / 0.71 | 0.03 / 0.12 / 0.05 |

The off3 run is an outlier: the machine was briefly idle. Every phase in it is faster, including city and units, which this pass does not touch.

Means without off3:

| Set | Far fps | Middle fps | Close fps |
|---|---|---|---|
| on | 25.0 | 6.6 | 15.3 |
| off | 25.0 | 6.35 | 14.05 |
| before | 24.65 | 6.95 | 14.35 |

The phases this pass touches stay within noise. These are the effects update (`fx`) and the warzone dressing (`warzone`, which includes the crater decals and smoking-rubble list). Middle zoom stays at its pre-existing level, which is dominated by the units phase (100+ ms on this loaded machine).

**Server tick:** no simulation code changed. The only server change is the dev staging (`devBattleFxScenario.js`, plus the dispatch line in `actionGame.js`), which runs only when the capture asks for it.

## Release notes

- Burning wrecks and buildings now send up lasting smoke columns, oily black over fuel and ash grey over buildings, so a fought-over field stays smoky after the fighting stops.
- Destroyed vehicles look burnt out: scorched hulls, spilt fuel burning beside them and an ash ring on the ground.
- Badly damaged buildings now burn in their breaches, and facility ruins keep charred wall stubs standing, so they read as ruins from a distance.
- A collapsing building now throws out a rolling surge of masonry dust and a dust column.
- Shell craters get charred bowls and thrown earth that show on city paving. Battle haze now also hangs over long fights at tactical zoom.
- Brick rubble varies between plaster grey, sooted and dull brick instead of one pinkish tone.
