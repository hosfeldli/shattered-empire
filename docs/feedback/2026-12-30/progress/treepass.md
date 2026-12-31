# treepass (branch fb/treepass, from 53757277): trees and bushes, full pass

Stage 1 (one oak, one bush) was accepted from the r4 pictures; stage 2 brings the same recipe to every broadleaf and bush, the seasons and the far views.

## Items
| # | Brief | State |
|---|---|---|
| 1 | Giant leaves | done: a card is a branchlet of 300 to 450 small leaves (leaf_sprays.py), own leaf shapes for oak, broadleaf, birch and hazel |
| 2 | Black shaded sides by day | done: one occlusion term, scatter, ground bounce; crowns lie darker than the meadow at combat and far zoom |
| 3 | Lollipop trees | done: broadleaf (oval crown on a clear trunk), poplar (a column of upright sprays), birch (light crown, hanging twigs, pale marked bark), oak; per-tree bend, value and hue |
| 4 | Bushes | done: hazel dome and dry scrub, leafy to the ground, with Lo and far models; blossom, heather and red-leaved variants as before; at wood edges and in the understory |
| 5 | Snow | done: a white cover on the up-facing leaves and limbs, only where the ground under the plant carries lying snow (the same field as the terrain). No grass cards, no ferns there. The white-spotted ShrubSnow model is no longer used |
| 6 | Dot noise | done: the sprays do not use the edge-on dither |
| 7 | Pines | unchanged, as asked (the upright card at the tip is still there) |
| 8 | Colour | done: hue and value per tree and per species, autumn by species (birch and poplar gold, oak brown and rust, broadleaf gold to red), bare winter crowns with fine twigs |
| 9 | Ground contact | bushes stand .045 into the ground; trunks cast their own shadow again; ferns are today's model |
| 10 | Placement | a real rule gap, not staging, NOT changed: `CityRenderer.IsBlocked(tile)` (CityRenderer.cs, about line 127) keeps trees off buildings, roads and urban ground but not off `Ruins`, so a wood grows through a ruined building. `\|\| Ruins.ContainsKey(tile)` there would close it |

## Burnt woods
What was wrong: the moment a wood burnt out, the server turns the hex into grassland, and the client swapped its 14 or so trees for 4 to 6 thin fir snags, took its bushes away and moved and shrank the trees beside it.
- A hex that burns down now keeps its own trees and bushes, every one in its place, charred (`ChunkMeshJob` `gStand`, `WasWood`; `TerrainRenderer.RememberWoods` notes which hexes are woods before the fire takes them). Green, brown, black and leafless run on the fire's own char without a swap at any distance.
- Ash turning to scrub (400 s later): a third of the trunks stay, the others topple one after another over about half a minute, low bushes come up between them.
- The far models burn with the same charcoal and the same thinned crown as the near ones (`SE_ImpostorShade`). Leaves that have burnt away cast no shadow and hide no unit. The burn's holes are fixed to the plant and no longer swim in the wind.
- Crown flames get the kind's own height and crown width (`TerrainRenderer.Crowns`): an oak burns wide, a poplar as a column. The flames themselves are the fire lane's.

## Falling trees
What was wrong: a pushed tree was replaced by a generic one of another shape, turn and size, without a shadow, swayed while lying, and sank by a quarter of its size before it vanished.
- The very tree that stood there goes over (`EffectsRenderer.FallingTrees.cs`): same model, detail levels, turn, colour, snow or char, with its shadow. It turns about its foot, slow at first and then fast, rocks once, and comes to rest along the slope with the crown pressed on the ground side. It lies 22 s, then sinks away fully before it is removed.
- A hull that drives over a felled tree presses it to the ground. Bushes under a hull go flat and stay flat, also after a rebuild (`TerrainRenderer.CrushShrubs`, 8 x 8 cells per hex), until the lane grows over.
- Charred trunks can be pushed over like green ones.
- The falling trees' models are dropped when the look changes (`UpdateFallingTrees`): a birch no longer falls as a broadleaf after a change of climate.

## Trees burn before they are black
The user: "sometimes it doesn't look like the trees are catching on fire from the wildfire, they just become dead". Real: about two thirds of the trees never got a flame, a tree the front missed faded to black in silence after the hex burnt out, and the burning edge of a crown was nearly invisible.
- Every plant has its own fire clock: it starts when the front passes its foot, or, for what the front never reached, at a second of its own within eight seconds after its hex burnt out (`ChunkMeshJob.Burnt` puts it in the instance alpha).
- On that clock a glowing edge climbs the plant from foot to top (`Foliage.shader` `SE_BurnLine`): green ahead of it, scorched brown just before it, black only behind it. The same line runs on trunks, twigs, bushes and the far models. A wood no longer turns brown hex by hex ahead of the fire.
- Tall oaks and broadleaf trees torch, the tallest first (`EffectsRenderer.TreeFires.cs`, `TorchShare`): a flame seated inside the crown and no wider than its leaves (a broadleaf has two, one above the other), catching .8 to 5.3 s after the fire reaches them and burning 6 to 10 s. No limit per hex. The trees left in a burnt-out hex burn the same way (`LateCrowns`, `TerrainRenderer.LateTrees`).
- Narrow crowns (fir, poplar, birch: height over 4.8 x crown radius) burn by the climbing glow alone up to zoom 6.5, and have a flame only further out, where flames are volumes. Tried and dropped: a strip on the trunk's axis (flames only in the gaps between the boughs) and one in front of the boughs. The bake is a row of eight tongues, and at a fir's width it reads as rows of small candles.
- Small trees and bushes get no flame, only the edge.
- The glow is a narrow deep-orange band: the lit leaf is darkened under it, so it stays orange in sunlight and does not wash out to cream at night (`SE_BurnGlow`).
- `-perf-off treefire`: the line off and a third of the crowns torching, as before.

## Files
- `tools/blender/leaf_sprays.py` (new): the leaf-spray rasterizer (numpy only). `tools/blender/build_trees4.py` (new): F4 models, FoliageAtlas3, FoliageLeafN.
- `tools/blender/preview_trees.py` (new): a software preview of a model with today's and the new shading, and an overdraw count.
- `Runtime/Rendering/FoliageSprays.cs` (new): loads the textures, builds the atlas mips, the `-treepass-dir=<folder>` look-development folder.
- `Runtime/App/GameBootstrap.TreePassShots.cs` (new): capture groups `treepass` (the plants in a row), `treeseason` (a real wood edge: summer, night, autumn, winter, snow at four zooms, and the canopy cutout), `treefire` (a burning wood on the default staging; `-tf-lapse <s>` a picture every half second), `treefront` (`--scenario=flames`: the front through a mixed wood as a 30 fps clip, stills by day and night, and the count of plants that went black with no flame or glow; `-fx-clock 660` starts the fire's clock late in a match; `-tp-perfonly` its cost; pass `-fb-only treefront` among the player arguments, because the scenario adds its own `-fb-only flames` and the last one counts), `treeburn` (every kind through its burning, staged), `treefall` (every kind going over, clips), `treepush` (`--scenario=forest` with `-fb-only treepush`: a tank through a wood, clips; alone, or the column is through the wood before the later clips).
- `Runtime/Effects/EffectsRenderer.TreeFires.cs` (new), `EffectsRenderer.FallingTrees.cs` (rewritten), `Terrain/ChunkMeshJob.ForestDrive.cs`, `Terrain/TerrainRenderer.ForestDrive.cs`, `App/GameBootstrap.ForestDrive.cs`.
- `Runtime/Resources/Shaders/Foliage.shader`: blocks marked `fb/treepass`. `Editor/FoliageImport.cs`, `ModelLibrary.Get`, `RenderResources`, `PerfFlags` (at the end of each block), `TerrainRenderer.CaptureClearing`, three lines in `GameBootstrap.FeedbackShots.cs`.
- `Runtime/Terrain/ChunkMeshJob.cs` (blocks `fb/treepass`: snow weight per plant, autumn colours per species, bare trees and bushes, no ferns or grass cards on snow), `TerrainRenderer.cs` (the job flags).
- Assets: `Resources/Models/F4_*.bytes`, `Resources/Textures/FoliageAtlas3.png`, `FoliageLeafN.png`.

## Off switch
`-perf-off treepass`: today's F3 models, FoliageAtlas2 and shading.
With `-perf-off treepass` the F3 files are loaded by the same names (`ModelLibrary.Get`), so nothing else changes.

## Checks on the last build (build 12, 006dd4ce, 2026-12-30)
- Build: 0 errors, no shader errors.
- `treefront`, fire clock from 666 s, 167 s followed, 324 plants: 103 trees and 51 bushes went black, 11 of them after their hex burnt out, **0 without a flame or a glowing edge first**. Shortest burn 7.9 s, largest char step in a frame .009.
- The clip (2250 frames in 72 s) searched for single-frame steps: none on a tree. Those left are on the ground and belong to fb/firelook (front strips re-forming, embers cutting out, the burnt ground's edge, the dark ring); its newer commits (from 71523ec8) are not in this branch.
- Cost, GPU, three alternating pairs, 1920 x 1080 high (`-perf-off treefire` -> on): combat zoom 9.33 -> 9.23 ms, middle zoom 11.29 -> 11.56 ms. The fire grows during the run and "on" is always the second of a pair, so the middle figure is if anything too high.
- The whole tree pass, no fire (`-perf-off treepass` -> on, two runs each, in separate launches): close 7.50 -> 7.07, middle 8.42 -> 7.19, far 6.85 -> 6.26 ms.
- Falling and pushed trees were captured on build 10; only `EffectsRenderer.TreeFires.cs` changed after it. Seasons, cutout and burnt woods were captured on build 12.
- Known: a small tree (crown radius under .125, mostly small firs) can still show a row of small flames at close and combat zoom: the radius is clamped to at least .1, so it does not count as narrow. `|| cr < .125f` beside the `h > cr * 4.8f` test closes it; it was built and looked right, but its only clip ran at 12 frames a second on a busy machine, so it is not in this branch.
- Known: the crown of a tree felled on a sharp knoll and driven over pokes through the grass as dark specks, seen only at close zoom.

## Look development without a build
- `bash D:/Projects/se_scratch/fb/treepass_work/b.sh b` builds the F4 models and textures to a folder (Blender's own python, numpy only, no Blender window) and previews them.
- `-treepass-dir=<folder>` loads `F4_*.bytes`, `FoliageAtlas3.png`, `FoliageLeafN.png` and `tune.txt` from that folder instead of the installed ones; `-tp-tunes a,b` shoots the row once per `tune_<x>.txt`; `-tp-noperf` leaves the timing out.
- `node tools/fb-shots.mjs --scenario=ref --biomes=temperate --only=treepass --vsync=0`: the comparison pictures (`tp_row_*`, `tp_today_*`, `tp_new_*`) and the "FB-SHOTS perf treepass" lines.

## Merge notes
- **For fb/firelook:** in `FireBodies.cs` `FrontBodies` only the head of the crown loop changed (`!fieldOn &&`, and one call to `CrownFires` above it); the loop's body is untouched, so firelook's own line in it (`CrownStripKey(t.x, t.y)`) merges without a conflict and is only used without the arrival field. The new crown flames use the same key per tree (`CrownFireKey`, same hash and range 0x58000000), never a slot. One line in `EffectsRenderer.Wildfire.cs` (`LateCrowns()`).
- `_SE_BurnFront.z` is 2 with the climbing line, 1 without it, 0 with `-perf-off crownburn`.
- Merged with local main cf5b58bf (the Humvee gunner): no conflicts.
- Merged with local main ba3a03c1 (the finished forest fire): conflicts only in `PerfFlags.cs` (both entries kept) and one line of `Foliage.shader` (the fire's leaf cut and the spray's edge, both kept).
- **Instance alpha of trees and shrubs** has a new meaning: a leafy plant carries its shrub variant (0, .2, .4, .6, .8) plus k, a bare one -1 - k, where k (0 to 16) is the lying-snow weight in sixteenths. **Burnt out: 1100 + the second it catches (Time.time) + variant, or -(1101 + second) when bare** (`ChunkMeshJob.Burnt`; -1000 as the second: burnt before this client looked; test with `abs(a) > 50`). Read it with `SE_PlantVariant` / `SE_PlantSnow` (Foliage.shader) and test "bare" with `a < -.5`.
- `TerrainRenderer.OnFall` now hands over the instance itself, its batch (0 broadleaf or birch, 1 conifer, 2 oak, 3 poplar), its foot and the fall angle (100 and up: a charred trunk in its own time). `SetGrowth` also takes the burning rows.
- The bush batches set `_SE_ImpParams.w` to 1 (a bush: pressed flat under a pusher).
- Bare trees show their leaf cards as winter twigs (surface 17, a second row of cells in FoliageAtlas3); in the depth and shadow passes the cards still collapse. `FoliageSprays.BuildMips` keeps the twigs' coverage down the mips.
- Trunks and limbs cast shadows without the normal bias (it is wider than a twig, so thin limbs were turned inside out and a bare crown threw a solid shadow).
- `Foliage.shader`: every change sits in a block marked `fb/treepass`; the fire hooks of the fire lanes are not touched. New properties are at the end of the property block and of the CBUFFER.
- `PerfFlags`: `treepass` is the last entry of each block. `FoliageImport.cs`: FoliageAtlas3 and FoliageLeafN import like FoliageAtlas2.
- Model names are unchanged for the callers (`TreeOak`, `TreeBroadleaf`, `TreePoplar`, `TreeBirch`, `Shrub`, `ShrubDry` and their Lo and far models): crown flames, toppling and the impostor bake read the new meshes by the old names. Heights and half widths stay close to today's.
- `RenderResources.FoliageLeafMean4` and `SE_SPRAY_MEAN` in the shader must stay equal to the "LEAF_MEAN4" line that `build_trees4.py` prints.

## Sources and licences
Every leaf, spray, normal and model is generated by the two scripts above: no photograph or bought asset is in the repo.
Photographs used only to judge against (not committed), all from Wikimedia Commons: Hainich linden (Membeth, CC BY-SA 4.0), Corylus avellana shrub (MPF, CC BY-SA 3.0), Aerial view of Vrapac (Pan Domaci, CC0), Moonlit Landscape near Dark Lane (Andy Beecroft, CC BY-SA 2.0), Arkhyz moonlight (Vyacheslav Argenberg, CC BY 4.0).

## Overdraw (software count, `preview_trees.py`; the same view of one plant, today -> new)
| Plant and view | Pixels covered | Card layers per covered pixel | Shaded per covered pixel (z-tested, draw order) | All card layers | All shaded |
|---|---|---|---|---|---|
| Oak close (330 px, pitch 32) | 61722 -> 74074 | 6.54 -> 4.54 | 3.91 -> 2.68 | 404k -> 336k | 241k -> 199k |
| Bush close (150 px, pitch 32) | 21354 -> 27200 | 5.74 -> 3.96 | 3.60 -> 2.47 | 123k -> 108k | 77k -> 67k |
| Oak combat (135 px, pitch 50) | 10652 -> 14827 | 6.29 -> 4.85 | 4.13 -> 2.76 | 67k -> 72k | 44k -> 41k |
| Bush combat (55 px, pitch 50) | 3057 -> 4250 | 5.56 -> 3.90 | 3.72 -> 2.28 | 17.0k -> 16.6k | 11.4k -> 9.7k |
| Oak Lo model (135 px, pitch 50) | 10148 -> 14279 | 4.93 -> 3.26 | 3.82 -> 2.24 | 50k -> 47k | 39k -> 32k |
| Bush Lo model (55 px, pitch 50) | 1667 -> 4932 | 3.56 -> 3.24 | 3.22 -> 1.95 | 5.9k -> 16.0k | 5.4k -> 9.6k |
| Broadleaf close (330 px, pitch 32) | 24223 -> 27583 | 6.76 -> 3.75 | 3.96 -> 2.50 | | |
| Poplar close | 12589 -> 14366 | 9.22 -> 3.48 | 4.72 -> 2.18 | | |
| Birch close | 14403 -> 16003 | 8.08 -> 3.63 | 5.34 -> 2.43 | | |

The new crowns are closed, so they cover more of the screen with fewer layers. Only the Lo bush costs more in total: today's is a few loose leaves.

| Model | Triangles today -> new | Lo model |
|---|---|---|
| TreeOak | 1546 -> 1972 | 382 -> 222 |
| TreeBroadleaf | 1398 -> 1640 | 328 -> 185 |
| TreePoplar | 1158 -> 1380 | 298 -> 167 |
| TreeBirch | 1184 -> 1116 | 274 -> 134 |
| Shrub | 318 -> 940 | 58 -> 144, past 26 units 6 -> 39 |
| ShrubDry | 172 -> 770 | 32 -> 114, past 26 units 33 |

## Release-note lines
- Oaks and bushes are rebuilt: crowns of many small leaves on real boughs instead of a few huge leaves, bushes leafy to the ground, and shaded sides that stay green instead of turning black.
- Broadleaf trees, poplars and birches each have their own shape, their own autumn colours, and bare winter crowns with fine twigs.
- In snowy country trees and bushes carry snow on their upper sides, and no grass or ferns grow through the snow.
- A forest fire visibly takes every tree: a glowing edge climbs it from the foot to the top, the big oaks and broadleaf trees go up in flames one after another, and nothing turns black without burning first.
- A wood that burns down keeps its trees as charred snags, each in its place, near and far, instead of turning into a few thin stumps when the fire goes out. Later most of them topple and scrub comes up.
- A tree pushed over by a tank is the very tree that stood there: it falls from its foot with crown, snow and shadow and comes to rest on the ground. Bushes under the tracks go flat and stay flat.
