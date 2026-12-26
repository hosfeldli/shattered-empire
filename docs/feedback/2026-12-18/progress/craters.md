# Shell craters shaded into the ground (fb/craters, 2026-12-26)

The user: "Those craters look horrible, and when they overlap they just look like stickers."

Cut from 43ec5dd6 (fxweak merged). Client visuals only. No rule, wire, save, sim or server change. Day-night is untouched.

## What it looked like before

There were two kinds of crater mark, both decals:
- **Server craters (`World.Impacts`):** the fxweak procedural decal.
- **Client craters (`EffectsRenderer.Crater`, plus the Blast2 crater fill and explosion scorch):** sprite decals.

Each one drew its own disc:
- **Paving:** a black hole inside a pale smoky ring.
- **Grass:** a dark blot.
- **Overlaps:** discs stacked on discs, ring over ring. A shelled yard turned into a heap of black stickers.

## Change

### Crater field (`Rendering/CraterField.cs`, `CraterSplat.shader`, `SECraterField.hlsl`, all new)

- **The masks:** a shared, ref-counted field of two 2048² world-space masks that follows the camera.
  - Mask 0 (half float): churned ground, bowl depth, lip height (world units) and soot.
  - Mask 1 (8-bit): radial cracks, chunks and clods, and ejecta rays.
- **Writing the masks:** each crater writes its shape with `BlendOp Max`.
  - The shape is an oval with a lobed, noisy outline, a lumpy bowl, a torn lip, ragged churn, spokes of cracks and tongues of thrown earth.
  - Where craters overlap, the deepest bowl, the highest lip and every crack win, so a shelled area becomes one field, never discs on discs.
  - Freshness narrows and shallows the crater, so old ones fade toward pocks.
  - Each crater gets its own seed, oval shape, rotation and size.
- **When the masks redraw:** only when a source's version changes or the view leaves the covered rectangle, so a still frame costs no splats.
- **Window size:** 12 world units at combat zoom, about 14 at tactical zoom, about 30 at operational zoom, with a maximum of 150.
- **Ground height:** a 65² height grid under the window, filled from `GroundHeight`.

### Composite (`CraterGround.shader`, new)

- **One draw per crater:** each crater draws a quad draped on that height grid. The colour comes only from the masks at the pixel's ground position.
- **Each pixel shaded once:** stencil bit 32 marks a pixel as shaded, so overlaps cost no extra shading and leave no seams.
- **Bowl and lip from light, not black paint:**
  - normals come from the mask height (lip minus bowl);
  - a soft shadow from the sun-side rim falls into the bowl;
  - the floor gets a little occlusion.
- **Paving:** a new stencil bit 16, written by `SE/GroundOverlay`, marks paved pixels.
  - Round the hole, the paving breaks into Voronoi slabs with dark joints, each slab tipped its own way. Not every joint opens.
  - Each slab decides from the bowl depth under its middle whether it is gone, so the hole's edge is jagged and follows the slabs.
  - The hole is dusty dirt with broken concrete pieces, heaped in places.
  - Radial cracks run out from it, under a faint film of dust and light soot. It is never a black hole.
- **Open ground:**
  - turned soil, damp in the bowl, with drier spoil on the lip;
  - broad lighter and darker patches, so a shelled field never goes flat;
  - tongues of thrown earth, clods, torn and surviving turf, and soft soot.
- **Zoom:** fine detail fades with the pixel's footprint before it can shimmer.

### Wiring

- **`WarzoneRenderer.GroundMarks.cs`:** server craters draw through the field (`CraterMarks3`), with no scorch core.
- **`EffectsRenderer.Craters.cs` (new):** client shell craters go into the field (up to 2000, fading with the old crater timing).
- **Big blasts:** the Blast2 crater fill and big explosion scorch now feed the field too. They were the dark blots on grass.
- **Draw order:** queue Geometry-3, after plazas and before units, with the fxweak view bias.

### Redraw throttle

New or fading craters redraw the masks at most five times a second (a moving view still redraws at once). The ground height grid refills only when the window moves.

### Turning it off

`-perf-off craters` (or `-perf-off fxweak`) restores the old decals.

## Shots

Paths:
- Before: `D:\Projects\se_scratch\fb\craters_shots\before\`. This is the 43ec5dd6 code plus the shot group only.
- After: `D:\Projects\se_scratch\fb\craters_shots\after\`.
- Side-by-side pairs: `D:\Projects\se_scratch\fb\craters_shots\notes\`.

Capture with `node tools/fb-shots.mjs --scenario=craters`, which uses the new `craters` group. It covers:
- paving, yard and grass at three zooms;
- a heavy shelling (about 45 shells in 6 s) of the yard and of grass, at close, combat, tactical and operational zoom;
- the aftermath at 120 s.

Release-note picks are in `D:\Projects\se_scratch\fb\craters_shots\picks\`: `craters_shelled_grass_tactical.jpg`, `craters_shelled_yard_combat.jpg` and `craters_crater_paved_combat.jpg`.

## Performance

Stress A/B at 1920x1080 (`-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90`). Before and after runs alternated three times, plus one run with `-perf-off craters`. The numbers are means of the runs; the warzone phase was 0.02 ms in every run.

| segment | before fps | after fps | off fps | before draw ms | after draw ms | off draw ms |
|---|---|---|---|---|---|---|
| far | 42.6 | 41.8 | 42.5 | 0.79 | 0.81 | 0.79 |
| middle | 37.9 | 37.6 | 37.7 | 0.76 | 0.79 | 0.78 |
| close | 38.6 | 38.3 | 38.7 | 0.72 | 0.74 | 0.73 |

**The fps differences are within run-to-run noise** (one after run's close segment was 34.6, another's 41.2).

**An earlier version cost about 0.4 ms of draw time.** It redrew the masks and refilled the height grid every frame while shells landed. The fix:
- new or fading craters now redraw the field at most five times a second;
- the height grid refills only when the window moves.

Logs are in `D:\Projects\se_scratch\fb\craters_shots\t_*` (the final runs) and `s_*` (the earlier version; another lane's compile overlapped its last runs).

## Open issues

- **Paved craters at tactical zoom:** they are now subtle. The hole is a dusty brown patch with faint joints, so it reads less strongly than the old black disc did.
- **Paving up close (yard close shot):** the broken concrete in a hole can look like cobbles.
- **Grass up close:** churned soil is smooth and a little soft.
- **Meadow grass blades:** they still draw over the craters.

## Release notes

- Shell craters are now shaded into the ground instead of stamped on it: lit lips, shadowed bowls, ragged soft edges, and no more black discs or smoky rings.
- Overlapping craters merge into one continuous patch of torn ground, so a shelled area reads as a battlefield, not a sheet of stickers.
- On paving, shells break the concrete into slabs with cracks, a dusty hole and broken pieces; on grass they churn soil, throw spoil and tear turf.
- Craters vary in size, shape and rotation, and fade toward shallow pocks as they age.
