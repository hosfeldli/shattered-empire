# treepass (branch fb/treepass, from 53757277): trees and bushes, full pass

Stage 1 (this hand-over): one oak and one bush. The other species, seasons, snow, falling and burning trees, ferns, ShrubDry,
the pine's tip card and the placement report follow only after the oak and the bush are accepted.

## Items
| # | Brief | State |
|---|---|---|
| 1 | Giant leaves | done for oak and bush: a card is a branchlet of 300 to 450 small leaves (leaf_sprays.py) |
| 2 | Black shaded sides by day | done for oak and bush: one occlusion term, scatter, ground bounce |
| 3 | Lollipop trees | oak only: slimmer leaning trunk, low boughs, a crown built from masses |
| 4 | Bushes | one kind (hazel): a leafy dome to the ground with young shoots |
| 5-10 | Snow, dot noise, pines, colour, ground contact, placement | dot noise done for oak and bush; the rest not started |

## Files
- `tools/blender/leaf_sprays.py` (new): the leaf-spray rasterizer (numpy only). `tools/blender/build_trees4.py` (new): F4 models, FoliageAtlas3, FoliageLeafN.
- `tools/blender/preview_trees.py` (new): a software preview of a model with today's and the new shading, and an overdraw count.
- `Runtime/Rendering/FoliageSprays.cs` (new): loads the textures, builds the atlas mips, the `-treepass-dir=<folder>` look-development folder.
- `Runtime/App/GameBootstrap.TreePassShots.cs` (new): capture group `treepass`.
- `Runtime/Resources/Shaders/Foliage.shader`: blocks marked `fb/treepass`. `Editor/FoliageImport.cs`, `ModelLibrary.Get`, `RenderResources`, `PerfFlags` (at the end of each block), `TerrainRenderer.CaptureClearing`, one line in `GameBootstrap.FeedbackShots.cs`.
- Assets: `Resources/Models/F4_*.bytes`, `Resources/Textures/FoliageAtlas3.png`, `FoliageLeafN.png`.

## Off switch
`-perf-off treepass`: today's F3 models, FoliageAtlas2 and shading.
