# foliage: trees, shrubs, grass and forest masses (foliage2, 2026-12-23)

Lane `fb/foliage`. The user asked for "super duper good looking bushes, trees, and grass". A later addition asked for "more dense forests around the world". The trees2 pass (a4740b8) answered "too thick, blocks the ground". This pass keeps the crowns open and the ground visible, and adds more and larger woods.

Every new look is behind `-perf-off foliage2`, so one build gives both the before and the after. The forest masses are server world generation. They can be turned off for a measurement with `SE_FOREST_MASS=0`.

## What changed

### New tree, shrub and grass assets (tools/blender/build_foliage2.py)

All assets are procedural. There are no third-party assets, so nothing new to credit.

- **Builder.** One headless Blender script paints two atlases and builds every model.
  - It writes `Models/F2_*.bytes` and `Textures/FoliageAtlas2.png` / `GrassAtlas.png`.
  - It also prints the leaf and grass means used by the shader.
- **Trees: broadleaf, oak, poplar, birch and spruce.**
  - Crowns are clumps of leaf cards on visible branches, with gaps between the clumps.
  - The cards are rolled about their outward axis, with blended normals.
  - Each clump has its own value, and each card a small hue shift.
  - Bark is painted: a furrowed strip, and a pale birch strip.
  - The spruce has 17 drooping tiers. Some branches are missing, and there are dead stubs low on the stem.
  - Every species has a Lo mesh and an 8-triangle impostor rendered in Cycles, so the LODs match.
- **Shrubs.**
  - A low mound whose lowest leaves hang down, darker toward the ground.
  - A skirt of grass and fern cards round the foot, so a shrub sits into the ground instead of floating.
  - Dry and snow variants.
- **Grass: GrassPatch, 11 tufts × 3 fanned cards, and GrassPatchLo, 7 × 2.**
  - Atlas rows: lush tufts, dry and seeding tufts, wildflowers (daisy, buttercup, purple, poppy), and the forest floor (fern clump, bracken, broad herbs, bramble).
  - The fern fronds have airy, spaced leaflets, not a solid leaf shape.

### Rendering (SE/Foliage, RenderResources, ModelLibrary, MeshKit, TerrainRenderer)

- **Asset loading.** With foliage2 on, ModelLibrary loads `F2_<name>` for every Tree / Shrub / Grass model. The tree material switches to FoliageAtlas2.
- **Grass is a new SE/Foliage material** (`_Grass 1`), GPU-culled per instance.
  - It is drawn out to an eye distance of 6.5, and the two-card Lo is used past 3.6.
- **The grass shader reads Terrain.shader's ground fields**: macro dry, clump, patch, sparse and worn.
  - Tufts thin out on sparse ground and vanish on worn patches.
  - Tussocks stand taller, and the tint drifts from lush to olive to straw the way the ground does.
  - Each patch takes its colour from the ground under it, so it never reads as a green square.
- **Grass size fades with the eye distance.**
  - It is full size at close zoom (to 2.6).
  - It is all but gone by tactical zoom (5.6).
  - So the ground texture carries the tactical view with no speckle, and grass (0.3 to 0.55 m) never hides infantry.
- **Grass in the wind.** The tips bow in the shared gust front.
- **Grass lighting.** Blades get a soft diffuse, and the tips glow when the sun is low behind them.
- **Wildflowers are separate cards** with their own colours. Their share comes from a meadow noise field and the season: none in winter, fewer in autumn and boreal.
- **Bark.** The painted strip wraps by girth, with relief from its value. The sRGB strip is stored at half value and scaled ×4.59 in linear.
- **Leaves.** Each clump is a little lighter or darker.
  - Autumn crowns run gold to russet across their clumps.
  - Sunlight through the leaves is warmer and strongest at the thin outer leaves.
  - There is a soft sky rim on the clump outlines, and a faint sheen.

### Placement (ChunkMeshJob)

- **Grass patches per hex by biome:** 64 on grass and plains, 44 in woods, 48 in marsh, 40 on hills, 22 on tundra, 16 in desert.
  - Lying snow cuts them.
  - Winter and snow leave a few dry straw stalks: no leafy herbs or ferns on snow.
- **Class per hex:** meadow, dry grassland, or woodland floor (ferns and herbs).
- **Autumn maps** (foliage2) turn 56% of their groves (was 42%). A green grove has a few trees turning.
- **Fuller woods, still readable at the edge.**
  - A wood's interior hexes have a quarter more trees.
  - The infantry-proof dense cores have 18% more trees. Infantry can't enter them, so hiding the floor there hides no one.
  - Forest fringes stay as thin as trees2 made them, so units at an edge stay in view.

### World generation: forest masses (server/sim/procMaps.js, sketchMaps.js)

- **A coarse field adds moisture inside big continuous woods.**
  - It is in sector space, so every seat gets the same forest.
  - The amount is the biome's new `mass`: temperate .24, autumn .17, boreal .17, wetland .08, highland .12.
- **The masses keep off each seat's lanes**: start to expansion to centre, and start to shared pass. The approaches stay open fields.
- **The planned aprons still clear the starts, the expansions and the centre.**
- **What is unchanged:**
  - Authored maps, Blight lane maps and custom sketch maps don't use this generator.
  - Saves store the terrain, so they load as they were.
  - The sandbox can now take `mapSize` (`fb-shots --map=small`) to capture a procedural map.

Measured over 12 random maps (104 size; temperate, autumn and boreal; seeds 3, 9, 17, 41; `foliage_work/wg/measure.mjs`):

| | before | after |
|---|---|---|
| forest, % of land | 26.2 | 37.2 |
| open (grass, plains, tundra), % of land | 65.6 | 53.7 |
| dense (infantry-proof) cores, % of land | 4.0 | 5.6 |
| forest in bodies of 40+ hexes | 77% | 90% |
| largest body, temperate seed 41 | 45 | 199 |

**AI-only matches** (`foliage_work/wg/aisim.mjs`, hard AIs, random maps; before = `SE_FOREST_MASS=0`):

| | before | after |
|---|---|---|
| 2 players, 6 seeds, mean match length | 30.6 min | 35.4 min |
| 2 players, all ended | 6 of 6 | 6 of 6 |
| 4 players, 2 seeds, after 50 min | 0 of 2 ended | 1 of 2 ended (40.5 min) |
| path failures (no route, cut off) | 0 | 0 |

- **Stuck units.**
  - Stuck episodes (a unit with a goal that moved under .4 in 45 s, out of combat) went from 2 to 10 over the six 2-player matches.
  - Logging where they happen shows drones loitering and an engineer or mortar on open ground. That is not the woods, and the stuck check counts drones that are only loitering as stuck.
  - Only one stuck unit was on a forest hex.
- **Server time per tick** (`msPerTick`) stays small. 2-player matches: 0.7 to 1.6 ms before, 1.4 to 1.9 ms after. 4-player matches: 3.8 to 3.9 ms before, 2.5 to 4.5 ms after. These are one machine shared with other work, so treat them as noisy.
- **The 4-player results are mixed.** Refused routes (`routeRefused`, the AI dropping an order it judges unreachable) were 74 and 24 before. The two runs after gave 30 and 23, then 135 and 9.
- **The load test passes** (in `npm test`).

## Captures

Every shot is at `D:/Projects/se_scratch/fb/foliage_shots/`.

- `f2_before4` / `f2_after4`: the ref scenario (sandbox, seed 3), `--perf-off=foliage2` against the default, same build (a4).
- `wg_before4` / `wg_after4`: the ref scenario on a 104 procedural map (`--map=small`).
  - Before is `SE_FOREST_MASS=0` plus `-perf-off foliage2`. After is everything on.
  - In these, the land you can't currently see is dimmed (fog of war), so the forest-edge shots are darker.

**Best pairs** (before, then after):

1. **Temperate forest edge with units:** `f2_before4/temperate_forest_units_close.png`, then `f2_after4/temperate_forest_units_close.png`.
   - The trees stay open, the squads and the tank stay clear, and grass tufts and a shrub skirt now break up the ground.
   - Tactical: `temperate_forest_units.png`.
2. **Meadow grass close:** `f2_before4/temperate_meadow_close.png`, then `f2_after4/temperate_meadow_close.png`.
   - Flat ground becomes tufts that follow the ground's lush, dry and worn patches.
   - Low view: `temperate_forest_low.png`.
3. **Autumn woods:** `f2_before4/autumn_operational.png`, then `f2_after4/autumn_operational.png`.
   - The groves turn gold, orange and red.
   - Close: `autumn_forest_close.png`.
4. **Boreal forest at tactical zoom:** `f2_before4/boreal_forest_tactical.png`, then `f2_after4/boreal_forest_tactical.png`.
   - Clean snow at tactical zoom, with no grass specks.
5. **Shrubs:**
   - At the forest edge: the shrub at the units in pair 1, and `f2_after4/temperate_forest_close.png`.
   - The base edge itself (`*_base_edge.png`) stays bare: the apron and the defence line keep shrubs off it.
6. **World generation, map overviews:**
   - Before: `wg_before4/{temperate,autumn,boreal}_map_overview.png`.
   - After: `wg_after4/{temperate,autumn,boreal}_map_overview.png`.
   - The big dark-green woods are larger and joined, with the fields kept along the routes between bases.
   - Forest edge with units: `wg_after4/temperate_forest_units.png`.

**Earlier iterations** (`f2_after1`, `f2_after3`, `wg_before`, `wg_after`) fixed four problems:
- dark grass specks at tactical zoom;
- tufts too dark;
- leafy herbs on snow;
- forest-floor ferns drawn as solid leaf blobs.

## Perf

AMD RX 7600 XT, 1920×1080, high quality, `-vsync 0`. Two alternating A/B runs (`perf_before_1/2`, `perf_after_1/2`).

The FB-SHOTS perf lines are the frame time over 5 s at three zooms over the coast. Each value is the mean of the two runs; one external spike in `perf_after_2` autumn is left out.

| biome | zoom | before ms | after ms | trees drawn before → after |
|---|---|---|---|---|
| temperate | tactical (6) | 6.51 | 6.19 | 1831 → 2018 |
| temperate | operational (22) | 8.43 | 7.99 | 2213 → 2440 |
| temperate | strategic (110) | 6.17 | 6.18 | 2213 → 2440 |
| autumn | tactical | 6.40 | 6.29 | 1916 → 2111 |
| autumn | operational | 8.11 | 8.08 | 2311 → 2547 |
| autumn | strategic | 6.16 | 6.17 | 2311 → 2547 |

- **Boreal** (`f2_*4`, one run each, on a busy machine, so less reliable): 7.12 → 6.17 ms tactical, 7.79 → 7.27 operational. Trees drawn: 2131 → 2338 tactical, 2560 → 2810 operational.
- **Close views** (the Settle frame rate): temperate meadow close 169 → 178 fps, forest close 146 → 148, forest units close 169 → 166.
- **Why it isn't slower.** The grass is now GPU-culled per instance and gone past an eye distance of 6.5. The old 102-triangle code grass was drawn for every chunk within 28.
- **Vegetation cost at tactical zoom is about 0 ms (−0.3 to +0.1 ms), inside the +1.5 ms budget.**

**Forest-heavy procedural map** (`wg_*4`, one run each; after = forest masses + foliage2):

| biome | zoom | before ms | after ms | trees drawn before → after |
|---|---|---|---|---|
| temperate | operational | 5.74 | 6.33 | 1754 → 2273 |
| temperate | strategic | 5.48 | 5.57 | 3969 → 5136 |
| autumn | operational | 6.00 | 6.72 | 2490 → 3194 |
| autumn | strategic | 5.54 | 5.72 | 5484 → 6960 |
| boreal | operational | 5.92 | 6.10 | 2763 → 3716 |
| boreal | strategic | 5.78 | 5.81 | 6575 → 7951 |

- With the bigger woods, operational zoom costs up to +0.7 ms and strategic up to +0.2 ms. Tree instances rise by about 30%.
- The terrain rebuild (all chunks) takes 620 to 900 ms, against 620 to 1000 before.

**Triangles per LOD** (LOD0 / Lo / far):

| model | before | foliage2 |
|---|---|---|
| broadleaf | 794 / 312 / 8 | 1014 / 380 / 8 |
| oak | 892 / 340 / 8 | 1108 / 412 / 8 |
| poplar | 600 / 268 / 8 | 724 / 320 / 8 |
| birch | 570 / 260 / 8 | 746 / 316 / 8 |
| spruce (fir) | 374 / 170 / 8 | 536 / 202 / 8 |
| shrub / dry / snow | 124 / 156 / 114 | 198 / 172 / 126 (Lo 48 / 32 / 30, far 6) |
| grass | 102 (code blades) | patch 74, Lo 28 |

- Oak (1108) and broadleaf (1014) are over the art bible's 900, within its 1.5× allowance. The reason is the gaps: separate clumps on visible branches need more, smaller cards than one blob.
- The Lo and impostor meshes carry the counts at distance.

## Tests

- **`npm test`: 845 tests, 844 pass, 0 fail, 1 skipped.** The skipped test is the macOS swap script, which needs a POSIX shell. It includes the dense-forest pathing tests, the save-migration tests and the map tests.
- **Server load test (`test:load`): 1 of 1 pass.**
  - Four runs: mean tick 7.7 to 8.1 ms, p95 18.3 to 20.8 ms, p99 26.3 to 27.9 ms.
  - The slowest systems are economy, AI and trade. World generation runs once per match and is not in the tick.
- **C# and shader compile: player build a4 (`foliage_work/build_a4.log`) compiled with 0 C# errors and 0 shader errors.**
- **Unity EditMode: 20 tests, 19 pass, 0 fail, 1 ignored.** The batch compile in `foliage_work/editmode.log` has 0 `error CS`.
- **Release notes:** `node tools/release-notes.mjs validate 0.14.0 --allow-draft` passes; the only warnings are the draft and TODO ones.
- **Before maps are reproducible:** with `SE_FOREST_MASS=0`, maps match the old generator exactly. Authored, Blight and sketch maps don't use the new term.

## Release notes

- Trees are rebuilt: oak, broadleaf, poplar, birch and spruce now show real branches and separate leaf clumps with gaps between them, painted bark, and sunlight glowing through the thin outer leaves.
- Grass now grows as tufts on open ground near the camera, following the ground's lush, dry and worn patches, with wildflowers in meadows and ferns on the forest floor. It bends in the wind and fades out before battle zoom, so units stay clear.
- Shrubs now sit into the ground, with grass and ferns round their foot, instead of floating on it.
- Autumn maps turn more of their woods to gold, orange and red, with a few turning trees among the green ones.
- Random maps now grow large forests: big continuous woods cover about 37% of the land (was about 26%), and open fields stay clear along the routes between bases.
- Woods are fuller inside, but their edges stay thin, so units at a forest edge stay in view.

## Earlier pass (2026-12-22): trees, rocks and their placement

Lane `fb/foliage`. The user asked: "Improve the trees, rocks…". Earlier feedback this answers:
- pine needles read as speckle noise, and trees were sized oddly (plan visual area 3);
- foliage looked "grainy up close";
- the direction is stylized realism with low clutter.

### Grain: found and fixed (foliage was a source)

**The grain was foliage.** InstancedLit drew leaf cards with `AlphaToMask On` on the raw leaf alpha above a .35 clip. With MSAA 4x (the default), every soft leaf edge, and every mip where the alpha averages out, became a 4-sample screen-door pattern. That made the dithered "grain" on conifers, which was worst on far LODs and in motion.

**The fix is in the new foliage shader only.** It uses sharpened alpha-to-coverage: `a = (alpha - cutoff) / fwidth(alpha) + .5`. That is a one-pixel ramp at the cutoff, so there is no dither at any distance.

**Alpha coverage is kept through the mips.** A new TextureImporter postprocessor (`FoliageImport.cs`) sets:
- preserve coverage on, with an alpha reference of .35;
- trilinear filtering, aniso 4, and a 2048 maximum.

As a result, distant crowns don't thin out or shimmer.

**Crown self-shadow speckle is fixed.** A leaf now samples the sun shadow at a point lifted toward the sun by a tenth of the tree's height. Shade from other trees and from buildings stays, but a crown no longer shadows itself into dots.

The lighting and post stack, and Terrain.shader, were not touched.

### What changed

### Trees (`tools/blender/build_trees.py`, headless Blender; the source of truth)

**Leaf atlas** (`Textures/FoliageAtlas.png`, 2048²)
- Painted broadleaf twig clusters: shaded fill leaves plus back and front leaf layers, at about 65% coverage.
- Spruce fronds: 14 branchlet pairs on solid lens-shaped needle beds, with needle strokes about 3 px wide. Up close they are solid sprays, not hair-thin needles that alias.
- The script prints `LEAF_MEAN`, the mean luminance of the painted leaves. The shader divides by it (`RenderResources.FoliageLeafMean`), so the tint stays the colour authority.

**Species**
- **Broadleaf, oak and poplar.** Crowns are fuller and carried lower: from about .3 of the height up, where the old trunk was bare to .5. The old trees read as "lollipops" against barns and houses. Each now has a flared trunk and branches.
- **Fir.** A narrow spruce cone with alternately tilted fronds and a darker trunk.
- **Birch (new).** White bark with dark marks and a light, hanging crown. On boreal maps it replaces the broadleaf in the same batch.
- **Bark.** Bark is its own surface (13), so it keeps its warm albedo and is never tinted green.

**Impostors.** The far LOD (`_lod2`) is three crossed vertical cards plus a top card, 8 triangles. It is rendered by Cycles from the tree itself: vertex colour × atlas, with the same alpha cut. The far trees now match the near ones in colour and shape; the old far conifers looked ragged and dark.

**Triangles per tree**

| Species | LOD0 (before) | Lo (before) | far (before) |
|---|---|---|---|
| Broadleaf | 792 (788) | 300 (274) | 8 (6) |
| Fir | 554 (546) | 210 (110) | 8 (8) |
| Oak | 872 (876) | 340 (288) | 8 (6) |
| Poplar | 644 (600) | 268 (236) | 8 (6) |
| Birch (new) | 608 | 248 | 8 |

LOD0 is unchanged within 1–7%. The Lo meshes are fuller (up to +100 triangles for fir) so the Lo-to-far step doesn't pop. The speck pine (`VegetationMeshes`) is narrowed to match the spruce.

### Shader (`Resources/Shaders/Foliage.shader`, "SE/Foliage", new)

Trees, shrubs and rocks use it. Grass stays on InstancedLit, and InstancedLit itself is unchanged.

**Wind and instancing**
- The same instance buffer, GPU visible list and wind bend as InstancedLit, so grass, shrubs and trees still bow together in a gust front.
- Leaf cards add a small flutter, a few centimetres per card corner, stronger in gusts and higher in the crown.

**Crowns**
- Wrapped diffuse.
- Soft sun transmission: a glow on the far side of the crown and toward a low sun behind it.
- A slow value and hue drift across each crown and per tree, so a canopy is never one flat green.
- Leaf detail eased 25% toward flat, so crowns stay calm at the tactical zoom.

**Bark.** Fine vertical furrows with surface-gradient relief.

**Ground contact.** The foot of each trunk, shrub or rock darkens into the soil over its first metre or so.

**Fire and weather.** Fire char and embers, and weather (wet and snow), work as on InstancedLit.

### Rocks (`tools/blender/build_rocks.py`, new; `ChunkMeshJob.PlaceRocks`)

**Models**

| Model | What it is | Triangles (LOD0 / Lo) |
|---|---|---|
| `RockBoulder` | A noise-swollen boulder with fracture planes and ledges | 320 / 80 |
| `RockOutcrop` | Stacked, dipping bedrock beds (strata) with bevelled edges | 385 / 175 |
| `RockScree` | A spill of 7 stones | 560 / 140 |

- Each model reaches a fifth of its height below its ground line, so it sits in the ground on a slope.
- Normals are split at 38°, and AO is baked into the vertex colour.

**Texture.** The shader samples the terrain's own rock photo (TerrainAtlas quadrant 2), triplanar at the terrain's .73/unit scale, plus a finer detail octave. Boulders therefore match the cliffs beside them.

**Placement**
- Boulders gather about one point per hex: two-thirds clustered, the rest strays. There is no even scatter.
- On rocky ground where the outcrop noise peaks, bedrock breaks the surface. An outcrop appears, with boulders round it and one or two scree spills on its downhill side.
- Each rock is seated tilted to the slope under it, at the lowest ground of its footprint.
- The shoreline lane's `AtWater` check is kept on every rock, so rocks stay off beaches and out of water. The channel, trench and crater checks are also kept.
- Densities per biome are unchanged.

### Forest edges (`ChunkMeshJob`)

Trees on a wood's open edge grow up to 30% smaller (`EdgeOpen`). A forest now steps down into the field instead of ending in a wall.

### Reference views and perf lines (`GameBootstrap.FeedbackShots.cs`)

**New ref views:**
- `forest_close`, `forest_low`, `forest_tactical` and `forest_operational`, at the nearest forest hex with an open neighbour;
- `rocks_close`, at the nearest hill or mountain.

**Perf lines** now report the tree and tree-shadow instances drawn, and the rock instances.

### Captures

- Before: `D:\Projects\se_scratch\fb\foliage_shots\before`
- After: `D:\Projects\se_scratch\fb\foliage_shots\after`
- Both hold temperate, autumn and boreal, with matching names. Iterations are in `a1` and `a2`; the back-to-back perf pair is in `ab_before` and `ab_a3`.

**Best pairs**
- `boreal_mountain_close`: the dithered far spruces become solid little trees. This is the grain fix in one picture.
- `temperate_rocks_close` and `boreal_rocks_close`: the screen-door spruce crowns become clean fronds.
- `temperate_forest_close` and `temperate_forest_low`: lollipop trees with high, thin crowns become full, low crowns on flared trunks. The size against the barn and houses is unchanged.
- `temperate_forest_tactical`: the crowns read as trees, not as soft blobs, with no speckle.
- `boreal_forest_close`: grainy firs become solid spruces, with birch among them.

### Perf

**Method.** FB-SHOTS ref perf lines: 1920×1080, high quality, the same seed and scenario. The tree and rock instance counts drawn are in each line.

**Load caveat.** Up to 9 other lanes' Unity builds were sharing the machine, so single runs swing by ±40%. Only back-to-back pairs are compared.

**Temperate**

| Zoom | Before (fps) | After a1 (fps) |
|---|---|---|
| Tactical | 105.5 | 114.4 |
| Operational | 109.9 | 107.3 |
| Strategic | 119.3 | 122.1 |

The difference is within noise.

**Boreal** (heaviest trees, 3,036 instances)

| Zoom | Before (fps) | After, final (fps) |
|---|---|---|
| Tactical | 143.8 | 128.5 |
| Operational | 144.0 | 128.3 |
| Strategic | 144.0 | 124.4 |

- The before run is pinned at the 144 Hz cap, so its real headroom is unknown.
- The after run costs at most about 0.85 ms/frame.
- The after build also contains the lighting pass merged from feature/unity-client (effect lights, unit lift, and so on), so not all of that cost is foliage.

**Instances.** Tree instances drawn are unchanged: 2,196–3,036 per view, as before. Rocks drawn are 69–110 on temperate and 236–313 on boreal, about the same numbers as before, now split across three batches.

**Why the shader costs little extra**
- It is one extra shadow-map sample per leaf pixel.
- It has no extra passes. Shadow and depth clip at the same cutoff.
- Grass is untouched.

**Terrain rebuild** (41 chunks): about 300–420 ms, against 290–500 ms before. The rock seating takes 5 height samples per rock, and the forest-edge test reads 6 neighbours per forest hex.

**Budgets kept**
- Everything is GPU-instanced with no per-object GameObjects, materials or allocations.
- The near LOD band is GPU-picked per instance, and the CPU picks Lo/far/speck per chunk.
- Scree draws only out to 120 and casts no shadow.

### Tests

Run after development was finished and feature/unity-client was merged (merge f57c897; the FeedbackShots conflict was resolved by keeping both sets of views).

- `npm test`: 804 pass, 1 skipped, 0 fail. The load test passes (four 12-empire matches stay within the 100 ms tick budget).
- Unity EditMode (batch, under the build and editor locks): 16 tests, 15 passed, 1 skipped (ignored), 0 failed.
- Player build after the merge: 0 errors. One shader warning (potentially uninitialized variable) is in SECommon's `SE_CloudShadow`, not in foliage code.

**Ported from the merge.** InstancedLit gained Mire corruption die-back and effect lights on canopies. Both are ported into SE/Foliage, since trees and shrubs now draw with it.

### Release notes

- Trees rebuilt: fuller, lower crowns on proper trunks; denser spruces; birches on boreal maps; distant trees now match the near ones instead of turning dark and ragged.
- Fixed the grainy, dithered look of trees and pines, up close and far off: leaf edges are now clean at every zoom, and crowns no longer speckle with their own shadow.
- Leaves flutter in the wind and glow softly when the sun is behind them; each tree and crown varies a little in colour, and trunks darken into the soil.
- New rocks: weathered boulders, layered bedrock outcrops and scree, textured like the cliffs around them, gathered in natural clusters and seated in the ground on slopes. They never float or sit in water.
- Forests thin out at their edges, with smaller trees stepping down into the open fields.
