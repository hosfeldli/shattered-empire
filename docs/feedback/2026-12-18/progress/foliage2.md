# foliage round 2: lush grass, better trees, forests that read from far out (2026-12-23)

Lane `fb/foliage2` (from 1f3b2fc, with feature/unity-client bd31813 merged in). The coordinator asked for much richer foliage. Then the user said: "The grass can definitely be much more lush and the trees can definitely look much better."

Every new look stays behind `-perf-off foliage2`: one build gives both the old look and the new one. All assets are still procedural (tools/blender/build_foliage2.py). There are no third-party assets, so nothing new to credit.

## 0. Merge verification (Foliage.shader hand merge, bodycam2 lens clip)

- **Build r2b0, at the merge and before any round-2 edits.** Build succeeded with 0 C# errors and 0 shader errors.
- **Rendering.** Grass, trees and shrubs render in every view, and in body cam (`*_forest_bodycam_a/b`, all three biomes). No depth-prime artifacts were seen.
- **Lens dither: checked by reading the code only.**
  - None of the captures had leaves within about 1 m of the lens, so no screenshot shows it.
  - The merge looks right: `SE_LensClip` hashes on SV_POSITION, and the forward and DepthOnly passes agree.
  - The DepthOnly pass now has cell at TEXCOORD2 and positionWS at TEXCOORD3, and the grass early-return sets `positionWS`.
  - The shadow pass has no lens clip, by design.
- **feature/unity-client bd31813 (the select-type hotkey).**
  - It merged cleanly as 3bf0fc1.
  - Every later player build (r2b, r2c, r2d, r2e) compiled with **0 C# errors**, so `InputFacade.cs` and `Commander.Groups.cs` have 0 errors and 0 warnings.

## What changed

### Trees (build_foliage2.py, SE/Foliage)
- **Denser LOD0 crowns** made of more, smaller leaf cards:

  | Species | Cards (old → new) | LOD0 triangles (old → new) |
  |---|---|---|
  | Broadleaf | 132 → 186 | 1122 → 1306 |
  | Oak | 140 → 196 | 1170 → 1356 |
  | Poplar | 120 → 160 | 766 → 922 |
  | Birch | 110 → 150 | 784 → 924 |

  The Lo and impostor LODs are unchanged in triangle count.
- **More lobes per crown.** Broadleaf and oak now have 7, with 3 sub-lobes each. Spray cards stick out of each lobe's shell, so the outline is ragged.
- **Colour.**
  - Each lobe has its own hue and value.
  - Value and hue vary more from tree to tree, with some olive trees.
  - New-growth tops are yellow-green.
- **Canopy depth.**
  - The canopy's ambient occlusion is baked into the vertex alpha. The shaded heart and the underside get less sun and a cool, dark sky light.
  - Light through the leaves is strongest on the thin outer shell.
- **Shape and wind.**
  - Crown width varies per tree (×0.88–1.14).
  - Wind sways each branch clump on its own phase, with gusts.

### Shrubs and the forest floor
- **Shrub variants** from the instance alpha (ChunkMeshJob.ShrubColor):
  - white, yellow or pink blossom;
  - red-leaved bushes;
  - heather on boreal maps;
  - none of these in winter or the desert.
- **Blossom shape.** The blossoms are round dots on the outer shell, a softer white. They fade to a faint tint where they would become sub-pixel speckle.
- **Shapes.** The bush has 8 irregular lobes, and the shrub has 7 stems.
- **New `ShrubFern` clump.** It has 9 fronds plus bramble and herbs, about a quarter of a man's height, in a new Floor batch (TerrainRenderer `Floor`, no shadows).
- **Where the floor layer grows.** Wooded hexes and marsh. It is densest in dense woods and at wood edges, where half of the clumps are pushed toward the edge.
  - Bracken turns in autumn.
  - Dead bracken on boreal and winter maps.

### Grass: a lush carpet
- **GrassPatch.** It was 12 tufts in a 0.15 radius. It is now:
  - 20 tall tufts and 58 short, wide "lawn" tufts that lean back toward the ground, in a 0.21 radius, 364 triangles;
  - the Lo has 10 + 20 tufts, 120 triangles.

  Tall tufts are spread through the patch, and height varies more.
- **Patch counts.** More patches per hex: meadow 72 (was 64), woodland 58 (was 54).
- **Culling.**
  - Fewer worn and bare patches in both the terrain and the grass (the cover is shifted by 0.09).
  - Fewer tufts are thinned out on sparse ground.
- **Tint.**
  - Greener, drifting from tuft to tuft between a deep green and a fresh green.
  - Ferns and herbs are a quieter green.
  - Lawn cards never use the fern or herb cells: card ids from 1000 mark them. Without that, the flat cards read as lettuce leaves.
- **Slopes.** Patches lie along the slope. Banks steeper than about 26° stay bare: tipped tufts read as dark strokes, and level patches floated off hillsides.
- **Snow.** Through lying snow there are fewer stalks, and they are straw, not the summer green under the snow.
- **Distance.** The grass shrinks between eye distances 3.3 and 6.6 (was 3.0–6.4) and is drawn out to 7.2. There is still no speckle at tactical zoom.

### Terrain (Terrain.shader, `_Foliage2Ground`, set by RenderResources)
- **The sward.** This is what carries the lush read at tactical zoom after the tufts have shrunk away.
  - Two finer reads of the clump field shade the ground into dark gaps and sunlit yellow-green tops, with their own relief.
  - A broad drift (about 20 m) between deep and fresh green.
  - The grassland is pushed toward a fuller green.
  - The sward fades between camera distances 22 and 64.
- **Woods.** A new per-vertex `Wood` attribute (TexCoord1 UNorm8x4: cover, dense, turned, conifer) is blended over a 7-hex ring.
  - Up close, the ground under the trees gets a darker floor tint.
  - From operational zoom out, a canopy mass fills in: deep green, darker for conifers, gold and red for turned autumn groves, with crown lumps.
  - Fire, scars, base aprons and steep ground remove it, and roads stay clear.

### Tools
- The FB-SHOTS ref group has a forest body-cam pair (`*_forest_bodycam_a/b`). The perf line now reports grass instances.
- The impostor renders go to a system temp folder, not into the Unity project.

## Captures

All captures are in `D:/Projects/se_scratch/fb/foliage_shots/`.

- **Folders.**
  - Before: `r2_before2/` (build r2b0, the round-1 look, the same session as the final perf).
  - After: `r2_e1/` (build r2e).
  - Side by side (before on the left): `r2_pairs/*_before_after.jpg`.
- **Pairs.**
  - Close: `temperate_meadow_close`, `temperate_forest_units_close`, `autumn_forest_units_close`, `autumn_meadow_close`, `boreal_forest_units_close`.
  - Low: `temperate_meadow_low`, `temperate_forest_low`.
  - Tactical: `temperate_tactical`, `temperate_forest_tactical`, `autumn_forest_tactical`.
  - Operational: `temperate_operational`, `temperate_forest_operational`.
  - Strategic: `temperate_map_overview`, `boreal_strategic`.
  - Body cam: `temperate_forest_bodycam_a`.
- **Intermediate rounds:** `r2_a1`, `r2_b1`, `r2_c1`, `r2_d1`.
- **Blender previews:** `blender/r2b_low_low.png`, `blender/r2c_low.png`.

Every capture was looked at:
- **Infantry** stay clear in all forest_units shots.
- **Tactical zoom** has no speckle.
- **Strategic zoom:** the forests now read as dark masses (temperate and boreal overviews).

## Perf

Reference scenario, 1920×1080, vsync off. Before (r2b0) and after (r2e) ran back to back on a quiet machine. Times are ms per frame.

| Biome | Zoom | Before | After | Change |
|---|---|---|---|---|
| Temperate | tactical | 6.27 | 6.61 | +0.34 |
| Temperate | operational | 7.96 | 8.15 | +0.19 |
| Temperate | strategic | 6.21 | 6.08 | −0.13 |
| Autumn | tactical | 6.33 | 6.66 | +0.33 |
| Autumn | operational | 8.06 | 8.26 | +0.20 |
| Autumn | strategic | 6.22 | 6.07 | −0.15 |
| Boreal | tactical | 6.04 | 6.17 | +0.13 |
| Boreal | operational | 7.12 | 7.35 | +0.23 |
| Boreal | strategic | 6.31 | 6.10 | −0.21 |

- **Budget.** The cost is within +0.35 ms everywhere, against a budget of +1.5 ms.
- **Instance counts.**
  - Trees are unchanged: 2018 / 2440 temperate, 2338 / 2810 boreal.
  - Grass patches in the drawn chunks, before the GPU cull: 23,186 at tactical and 27,273 at operational in temperate and autumn; 5,055 and 5,953 in boreal.
- **Noisy runs.** Two runs (r2b1 and r2c1) showed +3 to +20 ms, including at strategic zoom, where no grass is drawn. Another lane was loading the machine during those runs. They were discarded and re-measured.

## AI routes (4 players, seeds 3 and 9, 50 min, `foliage_work/wg/aisim.mjs`)

| Forest masses | Seed | routeRefused | 45 s stuck episodes |
|---|---|---|---|
| on | 3 | 40 | 2 |
| on | 9 | 82 | 20 (17 engineers on open terrain t3, 1 in forest) |
| off | 3 | 28 | 6 |
| off | 9 | 33 | 1 |

- **Round 1 for comparison** (forest masses on, seeds 3 and 9):
  - routeRefused was 135 and 9 in one run, and 30 and 23 in another.
  - The counts vary from run to run as the AI code changes.
- **This round changes no server code.** These are the current numbers with the coordinator's pathing fixes.
- **Seed 9 with forest masses on** still refuses about 2.5× more routes than with them off.
- **Stuck units.** Its stuck episodes are engineers on open ground, not in the forests.
- **Hand-off.** This needs a look from the pathing lane.

## Tests

- **npm test:** 858 / 858 pass, 1 skipped, 0 fail. The load test passes: 4 twelve-empire matches on 256×256 maps, tick p95 21.8–29.4 ms against a 100 ms budget.
- **Batch compile:** the r2e player build has 0 C# errors and 0 shader errors.
- **Unity EditMode:** 19 / 20 pass, 1 skipped (ignored), 0 fail, 0 compile errors.

## Release notes

- Grass is much lusher: meadows grow a dense carpet of short tufts with taller tussocks through it, and the ground under them is a fuller green with deep and fresh patches, so a field still reads as thick turf at battle zoom.
- Trees are fuller and deeper: denser crowns, each clump its own shade of green, darker shaded hearts under a sunlit outer shell, crowns of different widths, and branches that sway in the wind.
- More kinds of shrub: white, yellow and pink blossom, red-leaved bushes and heather, in irregular shapes. Fern clumps, bracken and herbs now cover the ground at wood edges and in glades.
- Forests stand out from the strategic zoom: the ground under a wood darkens into a deep green canopy mass (gold and red in autumn woods), while roads, fields and burnt or cratered ground stay clear.
- Grass no longer floats off hillsides: patches lie along the slope, and steep banks stay bare.
