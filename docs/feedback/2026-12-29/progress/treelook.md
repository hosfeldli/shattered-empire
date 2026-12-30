# fb/treelook — trees that look like trees at every zoom

Branch `fb/treelook` (worktree `D:/Projects/se_scratch/fb/construct`, from 3bdb0285). Lane brief: implement the tree
recommendations of `D:/Projects/se_scratch/research/reports/Procedural fire and RTS trees.md` (the fire half is fb/firelook).
Every change has a `-perf-off` switch; `-perf-off treelook` turns them all off (the old tree look, for before shots and
cost checks). Shots: `D:/Projects/se_scratch/fb/treelook_shots/` (runs `r2/before`, `r4/after`, `r3/winter*`; best pairs in `picks/`).

| # | item | status | switch | files |
|---|---|---|---|---|
| 1 | Open question: GPU per-instance LOD vs per-chunk mesh override | settled (below) | – | TerrainRenderer.Trees.cs |
| 2 | Dithered per-tree LOD crossfade, no whole-chunk pops | done | `treefade` | SECull.compute, GpuCulling.cs, InstanceBatch.cs, SETreeLook.hlsl, Foliage.shader, TerrainRenderer.Trees.cs |
| 3 | Hemi-octahedral impostors past the Lo band (replace cross-cards and specks) | done | `impostors` | TreeImpostors.cs, SETreeLook.hlsl, Foliage.shader (SEImpostorBake pass, surface 16), TerrainRenderer.Trees.cs |
| 4 | Canopy shade on the ground past the tree shadow band | done | `canopyshade` | CanopyField.cs, Terrain.shader, TerrainRenderer.cs (3 lines) |
| 5 | MSAA / alpha-to-coverage check | done | – | GameBootstrap.ReleaseShots.cs (captures with the game's MSAA) |
| 6 | Variety: crown warp, lean, dead and winter-bare broadleaves, forest-edge saplings | done | `treeshape` | SETreeLook.hlsl, ChunkMeshJob.cs (TreeVariety), TerrainRenderer.cs (1 line) |
| 7 | Readability: x-ray silhouettes of own units, canopy cutout over the selection | done | `xray`, `canopycut` | SEXRay.shader, UnitRenderer.TreeLook.cs, UnitRenderer.cs (4 lines), SETreeLook.hlsl |
| 8 | Blast impulses and the vehicle "push" API (client side) | done | `treepush` | TreeInteraction.cs, SETreeLook.hlsl, GameBootstrap.cs (1 line), UnitRenderer.TreeLook.cs |
| 9 | Atmospheric depth on far stands | checked (below) | – | – |
| – | Shots: treelook views in the ref scenario | done | – | GameBootstrap.FeedbackShots.cs |

## Notes per item

1. **Open question settled: the per-chunk override won.** `InstanceBatch.Draw` takes the GPU path only without a mesh
   override, and TerrainRenderer passed one for every chunk whose nearest point was past 13 (Lo, cross-card, speck): the
   GPU's per-instance LODs only ever ran inside 13, and every other chunk switched its whole mesh at once as the camera
   moved (the pops). Now a chunk wholly inside one band draws that band's mesh in one CPU-path draw (as cheap as before),
   and only a chunk across a band edge takes the GPU path, which picks the LOD per tree.
2. In a band of ±3 % around each LOD distance (13 and 36 from the logical eye) a tree goes into both LOD lists; the
   visible-list entry carries the band progress in its top byte. Each copy keeps the pixels of a static interleaved
   gradient noise on its side of the progress, so the two dither into exactly one tree; the incoming copy casts no shadow
   (the outgoing one does until it is gone), so shadows never double. The shadow cut at 36 is per tree on the GPU path too.
3. Impostors: at load, each species (broadleaf, fir, oak, poplar, birch, and bare broadleaf, oak, poplar, birch) is drawn
   from 64 directions over the upper hemisphere (8 × 8 hemi-octahedral grid) straight into its atlas cell by the
   `SEImpostorBake` pass: sRGB albedo + coverage (1024² a set, from a 2048² bake), octahedral normal + crown occlusion + leaf
   mask (512²). At run time a tree past the Lo band is one camera-facing quad: the three frames around the view direction
   are blended, each sampled where the view ray meets that frame's plane (no flip when the camera turns), lit per pixel
   with the baked normals and occlusion like the crowns (instance tint, per-tree value and hue, fire char, Blight grey,
   fog). Past 150 one frame is sampled instead of three. The cross-card band (36–150) and the specks (150+) are gone.
   ~63 MB of texture arrays; bake time logged as "tree impostors baked".
4. CanopyField: every chunk rebuild splats its crowns into a map-wide R8 field (16 texels a hex across, crown radius .4 of the tree's width). Terrain.shader, past 32–40
   from the eye (where crowns stop casting into the shadow map), reads it once toward the sun by the crown height and takes
   out 62 % of the direct light there, and darkens 10 % under the crowns themselves (kept mild: the user turned the dark
   forest floor down on 2026-12-26).
5. MSAA: the shipped presets are SMAA (low), MSAA 2× (medium), 4× (high, ultra); the leaves use alpha-to-coverage on a
   sharpened alpha, which needs MSAA. In play that holds from medium up. The capture path (`RenderShot`, used by fb-shots
   and release shots) rendered into a target with `antiAliasing = 1`, and URP takes the target's sample count, so every
   screenshot showed hard-clipped leaf edges the game never shows. Captures now use the game's MSAA and resolve before
   reading. Low keeps the hard clip (SMAA smooths it; no change).
6. Per tree: a slow warp of the crown in object space (nothing at the trunk axis or the foot), a lean of up to ~4° (most
   nearly upright), ~3 % dead broadleaves in open woods and ~72 % of broadleaves bare in winter (instance alpha −1: the leaf
   cards collapse; the impostor shows the bare set), and along a wood's open edge a sapling or shrub at the foot of up to
   60 % of the edge trees. Hue, value and scale per tree were already there (foliage rounds).
7. Own ground units at a battle zoom draw a proxy (a box round a vehicle, an ellipsoid round a squad) with ZTest Greater after
   everything opaque and cutout: only the part something hides shows, as a soft team-colour fill with a brighter rim (two
   instanced draws a frame, no per-unit material). Around each selected unit (8 nearest the view) the crowns between it and
   the camera dissolve with a dither.
8. Blasts (EffectsRenderer.Blast, every detonation and launch) start a shock front at 30 units/s; trees, shrubs and impostors
   inside its radius lean away and spring back over about a second (8 at once). Heavy vehicles push the trees in their path (a box ahead of
   the hull, as wide as the hull) forward and out for as long as they are there; trees just beside the path only brush
   aside a quarter as far, and all spring back once it has passed (see the API below). Felling stays with fb/forestdrive.
9. Far stands: SE_ApplyFog's haze already lightens and blues them with distance; the impostors go through it like every
   other surface, so no extra depth term was added.

### Push API for fb/forestdrive

`SE.Runtime.Rendering.TreeInteraction` (Runtime/Rendering/TreeInteraction.cs), visual only, no server state:

- `TreeInteraction.Push(Vector3 unityPos, Vector2 heading, float reachAhead, float reachBehind, float halfWidth, float strength)`
  — call **every frame** while a hull shoves through the trees. `unityPos` is the hull centre, `heading` its facing (Unity
  xz, any length), and the path is the box `reachBehind` behind to `reachAhead` ahead, `halfWidth` either side. A tree whose
  root is **in the path** leans forward and out by `strength` (fading toward the box's front edge; ~.45 is a tank's hard
  shove); a tree **beside the path** (out to 1.6 half-widths) only brushes aside by a quarter of that; both spring back as
  soon as the hull has gone. The 16 offers nearest the view eye are kept each frame. UnitRenderer already calls it for every
  drawn tank, autonomous tank, SP gun, launcher and SPAAG (strength .45) and APC, IFV and truck (.30), with reach ahead
  .75 × ring size, behind .45 ×, half-width .36 ×. forestdrive: a tree your server code fells should stop being pushed
  (it is drawn felled from Growth); call Push yourself only for other shovers (dozers, felled trunks rolling).
- `TreeInteraction.Blast(float3 mapPos, float strength)` — a one-shot shock front (subscribed to `EffectsRenderer.Blast`).
- `TreeInteraction.Cut(Vector3 unityPos, float radius)` — canopy cutout (selected units).
- Shader side: `_SE_TreeFx` (counts), `_SE_TreePush[16]` = (x, strength, z, reach ahead), `_SE_TreePushDir[16]` = (heading x, heading z, half-width, reach behind), `_SE_TreeImpulse[8]` /
  `_SE_TreeImpulseK[8]`, read in `SE_NatureTransform` (Foliage.shader → SETreeLook.hlsl `SE_TreeFxLean`).
- For the gameplay half (slowdown, dirt tracks, felled trees): felling is a server change to TreeScars / growth; a felled
  tree is drawn by ChunkMeshJob from `Growth` (gStage/gDir), so a tracked "trampled" state can reuse that path. Pushing is
  purely the client lean above.

## Verification

- Unity player build: 0 errors (Mono2x, 459 MB). `npm test`: 1061 tests, 1060 pass, 0 fail (1 skipped). `npm run test:load`: pass (tick p95 34–38 ms, budget 100).
- FPS, fb-shots ref (temperate, 1920×1080, high preset), best of four runs each (after = this branch, before = the same
  build with `-perf-off treelook`). The PC was shared with three other lanes' builds and games, so single runs swung up to 2×;
  best-of is the least contended figure:

| view | before | after |
|---|---|---|
| treelook close (6) | 135.6 | 127.0 |
| treelook middle (60) | 152.8 | 155.4 |
| treelook far (200) | 150.6 | 146.6 |
| ref tactical | 132.6 | 120.9 |
| ref operational | 117.1 | 120.1 |
| ref strategic | 144.2 | 147.6 |

  Far and middle are within the run-to-run noise; close costs a few percent (the trees in a crossfade band are drawn twice).
- Decisions: no Blender mesh variants per species (each would be another draw per chunk and LOD; the crown warp, lean,
  bare and dead variants come from the one mesh), no impostor shadow proxies (past 36 the canopy field shades the ground
  instead), Low keeps the hard leaf clip (SMAA). A tree that stands inside a crossfade band while the camera rests keeps a
  dither, which is why the band is narrow (±3 %).

## Merge notes

- **Foliage.shader is shared with fb/firelook** (crown burn-away / char). Mine is localised: the include of
  `SETreeLook.hlsl` and the masked `SE_InstanceIndex` (top), two lines in `SE_NatureTransform` (crown shape, lean), the
  forward pass's four impostor varyings and its impostor vertex branch, the `SE_ImpostorShade` function and three lines at
  the top of `frag`, the ShadowCaster's first lines, the DepthOnly varyings/vertex branch/first lines of frag, and the new
  `SEImpostorBake` pass at the end. The impostor shading has its own (simplified) fire char: if firelook changes how crowns
  char, mirror it in `SE_ImpostorShade` (or leave it: past 36 the char reads from the albedo darkening alone).
- `SE_InstanceIndex` now masks the top byte of the visible-list entry (`& 0x00FFFFFF`); SE/InstancedLit's copy is unchanged
  (its batches never set `LodFade`).
- TerrainRenderer.cs: `partial` on the class, the tree draw block replaced by four `DrawTreeBatch` calls, `SplatCanopy`,
  `canopy.Update(); TreeInteraction.Flush(...)` in Draw, `canopy.Dispose()`, the job's `TreeLook` flag. The rest is in
  TerrainRenderer.Trees.cs. Terrain.shader: one texture declaration and one block after `SE_Shade` in the main fragment.
- PerfFlags: one new line at the end of the Off block, ParseOff and DescribeOff.

## Play Mode checks

- Fly from 2 to 260 over a wood: no chunk-wide pops at 13 or 36; trees dissolve one by one; no shimmer on leaf edges (MSAA).
- Turn the camera at 60–150: impostors morph, never flip; their light matches the Lo trees across the 36 band.
- Winter map (`-season winter`): broadleaves bare, conifers in leaf, impostors bare too.
- Drive a tank into a wood: trees lean aside and stand back up after it passes; a shell landing in a wood bends the stand.
- Select a squad inside a wood: crowns above it dissolve; own units hidden by crowns show a team-colour silhouette.

## Release notes

### Visuals
- Trees no longer pop from one detail level to the next as the camera moves: each tree dissolves smoothly into the next level.
- Forests seen from the middle and far zoom are real trees instead of crossed cards and dots: each tree is drawn from a baked view of the actual model, lit by the sun.
- Woods keep their shade on the ground when zoomed out, so a forest reads as a forest with dappled shade under it.
- Forests vary more: crowns differ tree to tree, trunks lean a little, a few dead trees stand among the living, and saplings and shrubs soften a wood's edge.
- In winter most broadleaf trees stand bare; conifers keep their needles.
- Blasts bend the trees around them, and tanks and other heavy vehicles push trees aside as they drive through a wood.

### Interface
- Your units hidden behind trees show as a soft team-colour silhouette, and the treetops over your selected units fade away so you can see them.

### Fixes
- Screenshots and release shots now show leaf edges smoothed as the game draws them, not hard-edged.
