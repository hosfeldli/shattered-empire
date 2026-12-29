# fb/broadleaf — oaks, broadleaf trees and bushes rebuilt

Branch `fb/broadleaf` (worktree `D:/Projects/se_scratch/fb/mirevol`). Lane brief: `D:/Projects/se_scratch/fb/QUEUED-broadleaf.md`.
User words: "the geometry of a tree is very clear and honestly this isn't how a tree looks, the pine are fine, but oak trees
have such clear geometry that we need to find a better design, the oak trees and bushes have the same issue of strange shading."
Pines (TreeFir) are untouched. `-perf-off broadleaf` brings back the old (F2) broadleaf models and shading (the before shots).
Shots: `D:/Projects/se_scratch/fb/broadleaf_shots/` (`r2/after`, `r2/before`, side-by-sides in `r2/cmp/`, oak orbit `oak_orbit.mp4`).

| # | item | status | switch | files |
|---|---|---|---|---|
| 1 | Shape: real branch skeleton, many small clumps, ragged crowns with sky holes and visible limbs; bushes of many small clumps | done | `broadleaf` | tools/blender/build_foliage2.py, Models/F3_*.bytes, ModelLibrary.cs |
| 2 | Lighting: crown-envelope normals, ray-cast crown AO, softer terminator (transmission kept) | done | `broadleaf` | build_foliage2.py, Foliage.shader, RenderResources.cs |
| 3 | Edge-on card fade on the true card plane, smaller cards | done | `broadleaf` | Foliage.shader (forward + DepthOnly), build_foliage2.py |
| 4 | Lo, `_lod2` and impostors match | done | `broadleaf` | F3 Lo/_lod2 models, FoliageAtlas2.png, F2_*_lod2.bytes |

## Notes per item

1. **Shape.** The four broadleaf species (Oak, Broadleaf, Poplar, Birch) are now grown by space colonisation (Runions et al.
   2007) in `branch_tree`: attractors fill a lumpy ellipsoid per species, the skeleton grows toward them, radii follow the
   pipe model (exponent 2), chains are smoothed and tapered to thin twigs. Leaves sit in 100–240 small clumps per tree at the
   twig tips (and along the outer limbs), so the outline is ragged and the sky shows through. Each species has its own habit:
   the oak a short heavy trunk, 4 low near-horizontal limbs and a dome wider than tall; the broadleaf a taller trunk and a
   round crown; the poplar a narrow column; the birch a light, drooping, narrow crown with white marked bark. Bushes (`bush3`)
   are 6–7 stems from the ground, each branching twice, with many small clumps near the ground and a grass/fern skirt. New
   models are written as `F3_*` next to the F2 set (F2 kept for the switch). Tris (hi/Lo): oak 1546/382 (F2 1356/402),
   broadleaf 1398/328 (1306/388), poplar 1158/298 (922/322), birch 1184/274 (924/318), shrub 318/58 (300/60), snow shrub
   284/48 (126/30).
2. **Lighting.** Every leaf card's normal is 75 % the gradient of an ellipsoid fitted to the crown and 25 % its own clump,
   so a crown shades as one mass instead of a pile of lit balls. Crown occlusion is ray cast per card corner (40 sky-weighted
   directions through the clumps as soft spheres) and stored in vertex alpha and value; bark is darkened by the same. In
   `Foliage.shader`, broadleaf cards (atlas u < .5, `_Broadleaf` on) use a wrapped terminator `(nl+.52)/1.52` scaled by the
   occlusion (`lerp(.40, 1, ao)`), in the forward pass and in the impostor shade, so there is no hard shading band; the
   back-light transmission is unchanged.
3. **Edge-on fade.** The fragment's true card plane comes from `cross(ddy(posWS), ddx(posWS))`, separate from the bent
   lighting normal. Cards seen within about 4–16° of edge-on fade out with a static interleaved-gradient noise (the same in
   DepthOnly, so depth and colour agree; shadows unchanged). Skipped when the material's `_Wind` is 1.5 or more. Cards are smaller
   (per species `size`), with more of them.
4. **LODs.** Lo is built from the same skeleton and seed (half the clumps at 1.25× radius, fewer bark segments, no twigs).
   The in-game impostors (fb/treelook `TreeImpostors`) are baked at load from the hi meshes, so they match the F3 trees
   automatically (and the bare winter sets show the new limbs). The builder's own impostor cells in FoliageAtlas2 (used only
   by the `_lod2` cross-cards under `-perf-off impostors`) are re-rendered from the F3 set; F3 `_lod2` cards were added and
   the F2 `_lod2` UVs follow the moved cells.

## Merge notes

- `Foliage.shader`: one `_Broadleaf` property, one small HLSLINCLUDE block (`SE_BroadleafCard`, `SE_CardPlane`,
  `SE_EdgeOnClip`), one line in the forward leaf branch, one diffuse line after the v2 diffuse, one guarded line in
  `SE_ImpostorShade`, and the DepthOnly surface-12 branch turned into a block. Fire hooks (`fireV`, char) untouched; firelook
  edits elsewhere in the file should merge cleanly.
- `PerfFlags.cs`: `OffBroadleaf` added at the end of each block (declaration, ParseOff, DescribeOff).
- `ModelLibrary.Get`: tries `Models/F3_<name>` for Tree*/Shrub* first, then F2.
- `RenderResources.cs`: one line sets `_Broadleaf` on the tree material.
- Binary: `FoliageAtlas2.png` (impostor cells only; leaf cells byte-identical in content) and the five `F2_*_lod2.bytes`
  change; anyone else regenerating build_foliage2.py should rebase on this. F2 hi/Lo models are byte-identical.
- New: `Models/F3_*.bytes` + `.meta` (16 files).

## Play Mode checks (player build, fb-shots `--scenario=ref`)

- Temperate, autumn, boreal (winter) at close, tactical, oblique, middle (60/110) and far (160/260), plus dawn/dusk/night:
  crowns read as one leafy mass with visible limbs and sky holes; no dark lower halves; no flat planes edge-on; far
  impostor views are indistinguishable between before and after; winter bare broadleaves show the new limbs.
- `-perf-off broadleaf` gives back the old look exactly (before shots).

## FPS

Temperate `ref` scenario, 1920×1080 high, player build; after = default, before = `-perf-off broadleaf`. Five runs each
(r1, r2 and three interleaved A/B pairs in `broadleaf_shots/perf/`) while other lanes built Unity players and ran shots on the
same PC, so single runs swung by 2–10×; best of the five:

| view | trees drawn | after (fps) | before (fps) |
|---|---|---|---|
| treelook close (hi + Lo, shadows) | 2006 | 154 | 102 |
| treelook middle (Lo + impostors) | 2693 | 139 | 147 |
| treelook far (impostors) | 2693 | 136 | 147 |
| ref tactical | 2006 | 98 | 119 |
| ref operational | 2425 | 109 | 118 |
| ref strategic | 2425 | 135 | 146 |

In the interleaved pairs, after was ahead at the treelook views in the first two pairs and behind in the third. Read: no regression above the noise. By construction the far
band draws the same impostor quads (runtime bake from the hi mesh, same atlas size), the Lo models have fewer tris than F2
(274–382 vs 318–402), and the hi models 7–28 % more (only inside 13 of the eye). The shader adds one cross product and a
dither clip on already alpha-tested leaves. Terrain rebuild unchanged (592 vs 450–647 ms across runs).

## Tests

- Unity player build (Mono2x): 0 errors, no new shader warnings (`broadleaf_logs/build2.log`).
- `npm test`: 1057/1058 passed; the one failure was the Saltmarsh Estuary generation-time limit (8.05 s under load while other
  lanes built), which passes on its own re-run. This lane changes no server code.
- `npm run test:load`: passed.

## Open decisions

- ShrubDry and the ferns were not rebuilt (they use the sprig cells, which the brief did not name).
- The F3 hi models are 7–28 % more tris than F2 (only inside 13 of the eye); Lo models are fewer.
- The edge-on fade is keyed on atlas u < .5, so pines, sprigs and grass skirts are left out by design.

## Release notes

### Visuals
- Oaks, broadleaf trees, poplars, birches and bushes were rebuilt with real branching and many small leaf clumps: oaks have a short heavy trunk and wide low limbs, and you can see branches and sky through the crowns.
- Tree crowns now light as one leafy mass, without the hard dark bands on the shaded side.
- Leaves no longer show as flat planes when seen edge-on.
- Distant forests use the new trees too, so they match up close and far away.
