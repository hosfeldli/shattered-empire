# Visual fixes lane (visfix, 2026-12-19): progress

Branch `fb/visfix`, worktree `D:/Projects/se_scratch/fb/visfix`, cut from `feature/unity-client` at 5a0267b. It has since
merged `feature/unity-client` (the Fighter Jet remodel, b5745f2). Players are non-development Windows builds at 1920x1080,
`-quality high`:
- before: `D:/Projects/se_scratch/fb/player_visfix_before`
- final: `D:/Projects/se_scratch/fb/player_visfix3`

Shots are in `D:/Projects/se_scratch/shots/visfix/`:
- `before/`: the unchanged build;
- `after1/` and `after/`: intermediate builds;
- `final/`: the final build, all groups except air;
- `air/`: the final build, Warthog and Fighter Jet.

## Capture command (one command, re-runnable)

```
node tools/fb-shots.mjs --player=<path>/ShatteredEmpires.exe --out=<dir> [--only=jet] [--port=8095]
```

The command:
- starts this worktree's server on the port, with a temporary snapshot dir;
- runs the player with `-fb-shots <dir> -seed 3` (sandbox, the `fbshots` staging in `server/sim/devFeedbackScenario.js`);
- writes PNGs of the game camera with no UI, at least 1600 px wide, then `fb_done.txt`, and stops the server.

`--only` takes any of these groups: `base, flamer, himars, warthog, jet, wildfire, rivers, strategic, burnt`. The jet alone
is `--only=jet`, about 2 minutes.

Each shot's log line (`<dir>/fb-shots.log`, `FB-SHOTS name (particles live N, skipped so far M)`) carries the particle ring
state.

Aircraft framing follows the jet lane:
- jet: pitch 48, distance 4.2–6, aimed at the drawn altitude;
- Warthog: distance 2.4–3.4;
- both: in flight only (altitude > 0.5).

The staged jets carry Missile Racks III and Flares III, so the remodel's kit shows.

## 1. Wildfire spread (server, `server/sim/wildfire.js`): done

| Rule | Old | New |
| --- | --- | --- |
| spread | 1.7 | 0.36, normalised by burning neighbours (`spreadCrowd` 0.5) |
| blaze ramp | 0.3 | 0.12 |
| cooling | 0.06 / 0.02 | 0.02 / 0.01 |
| fuel | 42 / 64 s | 80 / 120 s |

- Roads and rivers are firebreaks: no heat crosses into a road or river hex. Burnt and cleared ground has no fuel.
- Measured from one ignition at moisture 0.5:

  | Conditions | Old | New |
  | --- | --- | --- |
  | wind 0.45 | about 4 s per hex (26 hexes in 2 min) | about 24 s per hex downwind; upwind stalls |
  | calm | – | about 33 s per hex in every direction |
  | gale | – | about 17 s per hex |

  A forest fire now creeps over minutes and runs with the wind.
- It is still the wall against the Blight: `g.fireMask` and the Mire's OBS_FIRE are unchanged, and each hex burns about
  twice as long.
- Tests: `test/wildfire-spread-2026-12-19.test.js` covers the pace downwind, the upwind stall, the calm, and road and river
  firebreaks.

## 2. and 6. Fire, burnt ground, smoke and smoulder (client): done

**Root cause of the orange wash.** Three things lit the whole hex orange:
- The burnt-ground "crack" mask covered most of the ground and carried an additive ember glow.
- Additive flame-bed puffs sat on the ground.
- Burning trees used an orange scorch tint.

All three are gone.

**Fire (`EffectsRenderer.Wildfire.cs`)**
- Flames: layered flipbook tongues, each a body plus a white-hot core, with side licks, crown fire among the branches,
  sparks blown downwind, and tiny root coals when close.
- The flame atlas root is narrower and rounded. It no longer reaches the frame edge, which had cut tongues off square.

**Smoke (user feedback 2026-12-19)**
- Columns rise only where the front is blazing. A hex that is burning down sends at most a faint thin wisp.
- Columns are narrow and short-lived (3–5 s), with 5 per tick across the whole fire.
- Far out, only about one hex in four smokes, paler and fainter. The strategic view shows a light plume, not a black disc.

**Fire light.** The heat light is softer and smaller, so it lights the trunks rather than painting a red disc on the ground.

**Burnt ground (`Terrain.shader`)**
- A ragged, clear border where the fire stopped, with a band of singed brown grass outside it.
- Charcoal-black ground with grey and white ash drifts. Aged ash cools to dull grey-brown, and the first green shoots
  appear in the scrub stage. Regrowth (server) is ash, then scrub at 8 min, then young forest at 20 min.
- Cracks are dark fissures. The only glow is sparse small coals under a live blaze.

**Smoulder (`GroundField.cs`, user feedback "looks like lava")**
- A hex that has just burnt out smoulders for 150 s with no terrain glow.
- It shows faint grey wisps and a rare, tiny ember glint (particles, within 30 of the camera), then cools to plain ash.

**Vegetation.** The scorch tint is less orange: (.78, .56, .38), was (.92, .60, .32).

**Flamethrower (`EffectsRenderer.Flame.cs`, R47)**
- A pressurised jet on a ballistic arc that lands on the target, swelling into globs and billowing fireballs, with dark
  smoke.
- Burning splashes on the target and the ground: 4 flipbook flames in sequence, about 2.5 s each.
- A nozzle flash and a small pilot flame.

**GPU budget**
- Flames: 90 emissions per 0.08 s tick. Smoke: 5 per tick. Smoulder: 8 per tick. Fire lights: 4.
- In the final capture run the wildfire added 0 skipped particles. All 579 skips came at staging and in the flamer
  series, before any fire shot.

## 3. Rivers (`ChunkMeshJob.cs`): done

- The ribbon and the vegetation clearing now share one centreline: a Hermite curve per reach plus a smooth meander field
  (0.32 across the river's axis, periodic with a wrapping world).
  - The meanders run continuously from reach to reach, so the river no longer follows the hex rows.
  - Trees stay out of the water on the bends. The clearing used to be straight segments from the hex centre to the edge.
- The source and end tapers are short and blunt instead of a long spike.
- The far-zoom fix (Water.shader `_RiverFar`) is untouched. **No Water.shader change.**
- The thin, sharp-cornered blue lines in some shots (`before/burnt_border.png`, `air/warthog_1.png`) are the territory
  border and order lines, not rivers.

## 4. Captures

| Subject | Status | Shots |
| --- | --- | --- |
| Fighter Jet | in frame in all 6 shots | `air/jet_0..5.png` (`jet_4` closest) |
| Warthog | 1 good close shot | `air/warthog_4.png` |
| HIMARS launch | **open** | none |
| Flamethrower | target burning | `final/flamer_0..9.png`, `after1/flamer_1.png` (closest) |

- **HIMARS:** no launch reached the client in any run. The capture now waits for the client's own `launch` event (weapon
  `himars`) for up to 75 s, then shoots a burst. The batteries were also moved within range (5.5–6.3 of the group;
  range 8). They still did not fire in the window: see Open items.
- **Flamethrower:** the squads are placed on flat, standable ground 1.4 from two hold-fire tanks.

## 5. After-fix shots

| Subject | Final | Before |
| --- | --- | --- |
| Wildfire at battle zoom | `final/wildfire_battle_0.png`, `final/wildfire_battle_1.png` | `before/wildfire_battle_0.png` |
| Close fire | `final/wildfire_close_0.png`, `final/wildfire_close_1.png` | `before/wildfire_close_*.png` |
| Burnt ground, fresh | `final/burnt_fresh.png` | `before/burnt_fresh.png` |
| Burnt ground, smouldering | `final/burnt_smoulder.png` | `before/burnt_smoulder.png` |
| Burnt ground, border | `final/burnt_border.png` | `before/burnt_border.png` |
| Burnt ground, cold | `final/burnt_cold.png` | `before/burnt_cold.png` |
| Rivers | `final/rivers_battle.png`, `final/rivers_operational.png`, `final/rivers_far.png` | `before/rivers_*.png` |
| Far views with fire | `final/strategic_fire.png`, `final/operational_fire.png` | `before/strategic_fire.png`, `before/operational_fire.png` |

`after1/` shows the intermediate glowing-crack ("lava") version that the user's feedback replaced.

## Verification

- Unity batch build: 0 errors, final player `player_visfix3`.
- EditMode tests: 7 total, 6 passed, 0 failed, 1 skipped (`visfix_logs/editmode.xml`).
- `npm test`: 689 tests, 688 pass, 0 fail, 1 skipped. Load test 1/1.
- Massive live bench (`-battle massive -perf 30 -perf-zooms 14,40`), before and after back to back. Other agents' work
  shared the machine.

  | Build | Overall | Zoom 14 | Zoom 40 |
  | --- | --- | --- | --- |
  | before | 22.5 fps | 10.6 fps, CPU 92.6, GPU 30.2 | 34.4 fps, CPU 21.4, GPU 18.7 |
  | after | 22.8 fps | 10.7 fps, CPU 85.6, GPU 28.9 | 34.9 fps, CPU 19.5, GPU 18.8 |

  The ring skips in this battle are the combat effects in both builds: 640k before, 571k after.
- Wildfire scenario (the capture run): 0 skips added while the fire burned. Live particles were 3.0k–5.9k of the 16k slots.

## Follow-up (coordinator review of `final/wildfire_battle_0.png`)

Merged `feature/unity-client` first. Final player: `D:/Projects/se_scratch/fb/player_visfix5`. Shots are in
`D:/Projects/se_scratch/shots/visfix/final2/`.

**1. Burning trees (`InstancedLit.shader`).** Crowns read as flat orange-brown cut-outs for two reasons.
- **An orange ember emission filled the whole crown.**
  - Embers are now small, soft specks from a smooth field, at 0.5 strength.
  - They show only while the hex is blazing.
- **The char level was sampled per pixel from `_SE_FireTex`.** Its hex-sized texels cut crowns on a hex border into
  square tan and black blocks.
  - The fire state is now read once per tree at its root, in the vertex shader (`fireI`, nointerpolation).
  - Each char stage multiplies the textured, lit foliage colour, so leaf detail and shading stay: green, then dry brown
    (`albedo × (.68, .50, .34)`), then near-black (`albedo × .11`).
  - The crown thins as before, and trunks go dark.
- Shots: `final2/wildfire_battle_0.png`, `final2/wildfire_battle_1.png`.

**2. Close flames (`Billboard.shader`, `EffectsRenderer.Wildfire.cs`).**
- Flipbook tongues are 1.35 tall instead of 1.7.
- A tongue within 3 units of the camera shrinks, to as little as 0.45 of its size.
- The largest tongues are smaller (0.22 instead of 0.30) and grow less.
- Shots: `final2/wildfire_close_0.png`, `final2/wildfire_close_1.png`.

**3. HIMARS launch (`devFeedbackScenario.js`).**
- **Staging:**
  - The batteries are placed on flat ground the wheeled launcher can stand on, falling back to the old spot if needed.
  - They are already deployed (`deployed = true`), face the target, and are ordered to attack it.
  - The target is a hold-fire enemy tank about 5 units away (range 8), on the first flat spot down the field from the
    first battery.
  - A hold-fire squad of yours stands 1.2 short of the tank and spots it.
- **Result:**
  - A server probe shows launches within the first seconds.
  - The capture caught 4 salvos: `final2/himars_0`, `_4`, `_8` and `_12` are the launch frames (raised rails, launch
    glow, sparks). The frames after each show the backblast smoke and the rocket trails.

**Checks**
- Unity build: 0 errors, no shader errors.
- EditMode tests: 7, 6 pass, 0 fail, 1 skipped (`visfix_logs/editmode3.xml`).
- `npm test`: 695, 694 pass, 0 fail.
- Load test: it failed once while a Unity build was running (average tick 41.8 ms). It passed when re-run alone.
- In `final2`, the HIMARS staging adds impacts and small fires, so the ring skipped 291–524 particles during the wildfire
  shots. The earlier wildfire-only run added 0.

## Open items

- **Massive battle ring overflow.** The skip count is large in both builds. This is a perf-lane matter.
- **HIMARS rockets.** The rockets themselves are small in flight at capture distance 1.9. The launch flash and backblast
  carry the shot.

## Release notes

**Gameplay**
- Forest fires now creep over minutes instead of racing across a forest. They run with the wind, stall against it, and
  stop at roads, rivers and ground that has already burnt. Each hex burns about twice as long, so fire stays a wall
  against the Blight.

**Visuals & audio**
- Fire is drawn as layered, flickering flames with hot cores, sparks and crown fire. Dark smoke rises only from the
  burning front, and only a light plume shows from far away.
- Burnt ground has a clear, ragged edge. Inside it is charcoal-black with grey and white ash. Freshly burnt ground
  smoulders with faint wisps and rare ember glints, then cools to dull ash with the first green shoots.
- The flamethrower fires a pressurised arcing jet that billows into fireballs and dark smoke. It leaves burning
  splashes on its target and the ground, and keeps a small pilot flame at the nozzle.
- Rivers meander in smooth, continuous curves at every zoom instead of running straight from hex to hex. Trees stay
  clear of the water on the bends.

**Fixes**
- Burning and burnt ground no longer glows in a flat orange wash or a web of lava-like cracks.
- Burning trees keep their leaf detail and lighting as they char from green through brown to near-black, with small
  ember glints, instead of turning into flat orange cut-outs.
- Flames right in front of the camera no longer stretch into tall columns.
- Smoke from a large forest fire no longer blankets the view at close range or covers the map at strategic zoom.
