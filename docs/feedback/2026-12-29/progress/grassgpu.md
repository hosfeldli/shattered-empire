# fb/grassgpu — GPU grass: thick, wind-swept blades out to combat view

Branch `fb/grassgpu` (worktree `D:/Projects/se_scratch/fb/lateperf2`), base 68753814.

User: "Would it be possible to make a shader for the grass so that we can have good looking, thick, and performant grass
across the world at combat view?" — then "That sounds good, let's do it".

## Items

| # | Item | Status |
|---|------|--------|
| 1 | GPU blade field: compute-generated blades round the camera, culled, one indirect draw per level of detail, nothing stored per blade | done |
| 2 | Distance tiers: curved blades near, coarser blades and tussocks mid, the terrain's sward beyond, no seam | done |
| 3 | Look: curved blades, translucency, root-to-tip gradient, root shade, full (not see-through) sward | done |
| 4 | Wind: the trees' gust front plus rolling gusts and a sheen across the field | done |
| 5 | Interaction: trample buffer (troops, vehicles) with spring-back; no grass on roads, yards, water, rock, craters, scorch, burnt ground; worn lanes; the Blight lies it flat | done |
| 6 | Performance: cost bound by screen area, Grass density setting, PerfFlags off switch | see Verification |
| 7 | Old tuft cards removed where the blade field runs (kept behind `-perf-off grassgpu`); forest floor and understory kept | done |

### How it works
- **The grass map** (`Rendering/GrassField.cs`, `Resources/Shaders/GrassMap.shader`): the terrain chunk meshes round
  the view are rasterised from above into a 1024² map (height, normal, palette, biome weights, wood cover) and a mask
  (roads, junctions, base yards and city streets, rivers and lakes, the worn lanes of fb/forestdrive). Redrawn when the
  square moves on, when a terrain chunk under it is rebuilt (craters, worn tracks and felled woods rebuild their chunks)
  or the streets change, and every 30 s. A small kernel reduces the map to a 32 × 32 height range, read back
  asynchronously, which bounds the tiles (and drops tiles over the sea).
- **The blades** (`Resources/Shaders/GrassField.compute`): each frame a quadtree (a Burst job on the main thread,
  0.15–0.4 ms) cuts the visible ground into tiles of
  16 × 16 candidates on a global lattice; a tile's level follows its pixel footprint, so blades are about 2.4 px apart at
  density 1 wherever they are (cost follows screen area, not world area). Each candidate's persistence (trailing zero
  bits of its lattice index) against the view's level gives its weight, so blades thin out with distance by shrinking
  into the ground, never by popping. Each blade reads the grass map and the same ground fields the terrain paints its
  grass with (macro dry, clump, patch, cover / sparse / worn, foliage2 sward, biomes, snow), then the battle masks
  (craters, churn, scorch, wildfire, base aprons, towns, the Blight's rot), lying snow (the biome's and the weather's),
  rock (the terrain's own steep weight), the wind and the trample buffer, and appends
  itself to one of three lists (4, 2 and 1 segment blades). Deterministic per lattice point.
- **Tussocks** (~1.7 m Voronoi): the shape the sward keeps at combat zoom — each a low mound of its own height and
  shade, lit on its sunward flank, darker along the seams; small clumps (~35 cm) give the blades' lean near.
- **Shading** (`Resources/Shaders/GrassBlade.shader`): a quadratic Bezier blade (lean, wind and trample in its tip),
  turned toward the camera with distance; lit like the ground (SE_Shade's diffuse) varied by the blade's own facing (lit
  face brighter, far face lit through), backlit translucency, root shade and a paler, drier tip, cloud shadow, ambient and
  effect lights per vertex, the sun's shadow per pixel, fog. Far blades take the ground's normal and mean colour. The
  territory border and ring-of-influence glow (Terrain.shader's line) is drawn over the blades, so borders stay readable.
- **Seam**: `Terrain.shader` darkens the ground under the blades (the sward's shaded floor) with exactly the blades'
  fade (their square's edge, their far level, the zoom), so the field reads full near and meets the terrain's own grass
  layer with no line.
- **Trample** (`Military/UnitRenderer.GrassTrample.cs`): every ground unit drawn in detail inside the square stamps its
  footprint once a frame into a 1024² buffer over 32 units round the view (a squad a soft disc, a vehicle a capsule
  along its heading pushing the grass out and forward). The buffer scrolls with the view and springs back with a 5 s
  e-fold. Trodden blades lie over and show their paler sides. Hulls in the woods also push it (forestdrive's pushers).
- **Graphics setting**: Settings → Graphics → Grass density (25–150 %, preset low 50 / medium 75 / high 100 / ultra
  125 %); `-grass-density` for benchmarks. Off: `-perf-off grassgpu` (the old tuft cards), `grasstrample`.
- Diagnostics: `-grass-debug` draws trampled blades magenta, `-grass-debug-snow` colours blades by the snow weights; the
  feedback shots group logs candidate counters and the grass's own main-thread ms.

### Files
New: `Rendering/GrassField.cs`, `Resources/Shaders/GrassField.compute`, `GrassBlade.shader`, `GrassMap.shader`,
`SEGrass.hlsl`, `Terrain/TerrainRenderer.GrassField.cs`, `Cities/CityRenderer.GrassMask.cs`,
`Military/UnitRenderer.GrassTrample.cs`, `App/GameBootstrap.GrassField.cs`, `App/GameBootstrap.GrassShots.cs`.
Shared (small): `Core/PerfFlags.cs` (OffGrassGpu, OffGrassTrample at the end of the off block), `App/GameSettings.cs`
(GrassDensity), `UI/SettingsView.cs` (one row), `App/GameBootstrap.cs` (three lines), `Military/UnitRenderer.cs` (one
line), `Terrain/ChunkMeshJob.cs` (NoGrassCards), `Terrain/TerrainRenderer.cs` (two lines), `Resources/Shaders/Terrain.shader`
(one block), `App/GameBootstrap.FeedbackShots.cs` (one line), `tools/fb-shots.mjs` (comment).

### Merge notes
- Expected small conflicts: Terrain.shader (my block after the foliage2 sward), TerrainRenderer.cs, ChunkMeshJob.cs,
  PerfFlags.cs, GameBootstrap.cs, UnitRenderer.cs, GameSettings.cs, SettingsView.cs, GameBootstrap.FeedbackShots.cs.
- Foliage.shader untouched: its `_Grass` path still draws the old cards when the blade field is off.
- Burn, scorch, crater, road, yard and worn-track data are only read. The compute reads `_SE_FireTex`,
  `_SE_GroundTex`, `_SE_DamageTex`, `_SE_BaseGroundTex`, `_SE_BlightTex`, `_SE_ReliefTex` and the weather textures as
  main has them; if fb/firelook changes the fire texture's channels, `GrassField.compute`'s fire/scorch cut needs the same change.
- Trial merges (`git merge-tree`, 2026-12-29 evening): against fb/firelook and fb/broadleaf only `Core/PerfFlags.cs`
  conflicts (everyone appends at the end of the off block: keep all entries); against fb/buildingfire `PerfFlags.cs` and
  `App/GameBootstrap.FeedbackShots.cs` (one dispatch line each: keep both). Terrain.shader, TerrainRenderer.cs,
  UnitRenderer.cs, GameBootstrap.cs merge cleanly. main has not moved since 68753814.

## Verification
- `npm test` (includes `npm run test:load`): 1070 / 1070 and 1 / 1 pass (no server code changed).
- Unity player builds 1–8 (batchmode, Accelerator): 0 errors; shader warnings only (integer modulus in GrassField.compute,
  SECommon's SE_CloudShadow); ProjectSettings and SE_URP.asset reverted after each build.
- Stills, before (`--perf-off=grassgpu`: the old tuft cards) and after, temperate and boreal, close / low / combat 4, 6, 10 /
  fade 16 / far 20 / command 30, day and night, forest edge, trample: `D:/Projects/se_scratch/shots/grassgpu/final_before`,
  `final8` (final build); side by side (left before, right after) in `D:/Projects/se_scratch/shots/grassgpu/compare`.
- Videos (8 fps): `compare/grass_wind.mp4` (gusts and sheen), `compare/grass_trample.mp4` (a squad and a tank driving
  through), `compare/grass_springback.mp4` (10 s of recovery). `it3` holds the `-grass-debug` run (trampled blades magenta).
- In-game A/B (ref scenario meadow, final build, ABBA windows in one session; "off" = no blades at all; grass CPU = the
  field's own main-thread ms by stopwatch; GPU from FrameTimingManager):

  | zoom | blades | grass CPU ms | GPU ms on / off (temperate) | GPU ms on / off (boreal) |
  |---|---|---|---|---|
  | close 2.4 | 404k | 0.45 | 15.5 / 13.0 | 13.3 / 12.1 |
  | combat 6 | 304k | 0.38 | 16.9 / 15.6 | 14.9 / 14.4 |
  | far 20 | 117k | 0.21 | 17.2 / 16.3 | 16.3 / 16.0 |
  | command 30 | (off) | 0.00 | 18.7 / 18.0 | 15.6 / 15.3 |

  Before the Burst quadtree and the GPU height range the field cost 3–5 ms of main thread (it3: close 8.44 vs 3.63 ms).
  The FrameTimingManager main-thread on/off gap (~1 ms) shows at command zoom too, where the field does not run in
  either case: it is the measurement, not the grass.
- 8,000-unit stress scene (`-mode stress -stress-scale -stress-tactical`, 8 civs × 1,000 units, 4,000 buildings), the same
  build with the blade field against `-perf-off grassgpu` (the old cards), three runs each, interleaved; FPS median
  (GPU ms median). The machine was shared with other lanes' builds and runs, so main-thread time swung 25–50 ms:

  | hold | blade field | old cards |
  |---|---|---|
  | far 80 | 23.4 (19.1) | 22.9 (18.8) |
  | middle 20 | 29.1 (30.0) | 28.3 (32.7) |
  | close 2.5 | 34.9 (20.7) | 34.3 (20.4) |
  | tactical 6 | 27.3 (26.4) | 23.2 (27.8) |

  No hold is slower; the far zoom is untouched (the field does nothing past zoom 25).

## Open decisions
- Trampling reads clearly in the debug view, but in normal colours the laid, paler blades are subtle at combat zoom
  (the terrain's own worn patches look alike). A stronger cue (a bruised darker tint, wider stamps) is a taste call.
- Density 100 % on the high preset costs about 1–2.5 ms of GPU at close and combat zoom on this machine; the low preset
  is 50 %. The blades end by zoom 24 (FadeEnd), the terrain's sward carries on; it could reach further at more GPU cost.
- The old tuft cards stay for GPUs without compute shaders and behind `-perf-off grassgpu` (Foliage.shader untouched).
- The shots' meadow picker finds no hex meeting all its rules on the ref map and falls back to a fixed hillside near
  home; the spot works (and every iteration compared the same ground), but it is not a flat meadow.

## Release notes

### Visuals
- Thick, wind-swept grass across the battlefield out to combat view, flattened by troops and vehicles and growing back, with no seam where it meets the ground.

### Interface
- Graphics settings: a Grass density slider.
