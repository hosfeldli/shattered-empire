# foliage: trees, rocks and their placement

Lane `fb/foliage`. The user asked: "Improve the trees, rocks…". Earlier feedback this answers:
- pine needles read as speckle noise, and trees were sized oddly (plan visual area 3);
- foliage looked "grainy up close";
- the direction is stylized realism with low clutter.

## Grain: found and fixed (foliage was a source)

**The grain was foliage.** InstancedLit drew leaf cards with `AlphaToMask On` on the raw leaf alpha above a .35 clip. With MSAA 4x (the default), every soft leaf edge, and every mip where the alpha averages out, became a 4-sample screen-door pattern. That made the dithered "grain" on conifers, which was worst on far LODs and in motion.

**The fix is in the new foliage shader only.** It uses sharpened alpha-to-coverage: `a = (alpha - cutoff) / fwidth(alpha) + .5`. That is a one-pixel ramp at the cutoff, so there is no dither at any distance.

**Alpha coverage is kept through the mips.** A new TextureImporter postprocessor (`FoliageImport.cs`) sets:
- preserve coverage on, with an alpha reference of .35;
- trilinear filtering, aniso 4, and a 2048 maximum.

As a result, distant crowns don't thin out or shimmer.

**Crown self-shadow speckle is fixed.** A leaf now samples the sun shadow at a point lifted toward the sun by a tenth of the tree's height. Shade from other trees and from buildings stays, but a crown no longer shadows itself into dots.

The lighting and post stack, and Terrain.shader, were not touched.

## What changed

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

## Captures

- Before: `D:\Projects\se_scratch\fb\foliage_shots\before`
- After: `D:\Projects\se_scratch\fb\foliage_shots\after`
- Both hold temperate, autumn and boreal, with matching names. Iterations are in `a1` and `a2`; the back-to-back perf pair is in `ab_before` and `ab_a3`.

**Best pairs**
- `boreal_mountain_close`: the dithered far spruces become solid little trees. This is the grain fix in one picture.
- `temperate_rocks_close` and `boreal_rocks_close`: the screen-door spruce crowns become clean fronds.
- `temperate_forest_close` and `temperate_forest_low`: lollipop trees with high, thin crowns become full, low crowns on flared trunks. The size against the barn and houses is unchanged.
- `temperate_forest_tactical`: the crowns read as trees, not as soft blobs, with no speckle.
- `boreal_forest_close`: grainy firs become solid spruces, with birch among them.

## Perf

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

## Tests

Run after development was finished and feature/unity-client was merged (merge f57c897; the FeedbackShots conflict was resolved by keeping both sets of views).

- `npm test`: 804 pass, 1 skipped, 0 fail. The load test passes (four 12-empire matches stay within the 100 ms tick budget).
- Unity EditMode (batch, under the build and editor locks): 16 tests, 15 passed, 1 skipped (ignored), 0 failed.
- Player build after the merge: 0 errors. One shader warning (potentially uninitialized variable) is in SECommon's `SE_CloudShadow`, not in foliage code.

**Ported from the merge.** InstancedLit gained Mire corruption die-back and effect lights on canopies. Both are ported into SE/Foliage, since trees and shrubs now draw with it.

## Release notes

- Trees rebuilt: fuller, lower crowns on proper trunks; denser spruces; birches on boreal maps; distant trees now match the near ones instead of turning dark and ragged.
- Fixed the grainy, dithered look of trees and pines, up close and far off: leaf edges are now clean at every zoom, and crowns no longer speckle with their own shadow.
- Leaves flutter in the wind and glow softly when the sun is behind them; each tree and crown varies a little in colour, and trunks darken into the soil.
- New rocks: weathered boulders, layered bedrock outcrops and scree, textured like the cliffs around them, gathered in natural clusters and seated in the ground on slopes. They never float or sit in water.
- Forests thin out at their edges, with smaller trees stepping down into the open fields.
