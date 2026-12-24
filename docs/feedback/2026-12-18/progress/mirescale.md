# mirescale: the Mire at its true size at every zoom

Lane `fb/mirescale`. The user: "the mire zoomed out are getting too large compared to their actual size".

## Cause
`MireBodies.cs` (the Mire's bodies, drawn out of the density field) had a legibility rule from the 2026-12-19 verification pass. It drew every body at least about 14 px long on screen:
`grow = clamp(14 / (px * 1.4), 1, 3.5)`.

The scale went up as the camera pulled back:

| zoom (camera distance) | body length at true size (1080p) | grow before |
|---|---|---|
| close (2.5) | ~33 px | 1x |
| tactical (7) | ~12 px | ~1.2x |
| operational (18) | ~4.6 px | ~3x |
| strategic (40) | ~2 px | 3.5x (the cap) |

At operational and strategic zoom, a 1.4 m creature was drawn 4 to 5 m long. That is about the size of a tank. Red-backed "giants" were scattered over the mass and spilled well past its edge.

The same rule (with caps of 2.5x to 3.5x) also grew:
- the thrown bodies (`Fly`);
- the bodies on the Worm and climbing walls (`Cling`, from `MireWorms` through `AddClinger`);
- the husks (`DrawHusks`).

The slick itself (`MireSlick.shader`, `MireHeap`) was never zoom-scaled. Its camera term is only a depth bias along the view ray.

## Fix
- **`MireBodies.cs`.** Every body path (per-hex bodies, thrown, clinging and husks) now draws at its true size at every zoom.
  - The grow factor is gone, so there is nothing to jump between levels of detail. The level of detail is still picked by true on-screen size.
  - A body under `MinBodyPixels` (1.6 px long) is not drawn, and the slick carries the mass there. That is about camera distance 50 at 1080p.
  - The old "grown bodies cover more, so draw fewer" thinning went with the grow.
  - The ember-glow fade for bodies that are small on screen is kept (`TileWork.Far`, the same curve as before), so there is still no orange speckle at range. It dims the glow only, never the size.
- **Readability at range.** Nothing new was needed. The slick's far shading from mirepolish (lumpy brown-green clumps, occlusion held at range) already makes the mass read as a dense swarm, and at true size the bodies add fine grain on top of it instead of giant specks. The captures confirm it at operational and strategic zoom.
- **`GameBootstrap.BlightFx.cs` `MireFireFx`.** The flames and oily smoke over a burning mass are true size (`scale = 1`). They grew with the zoom, up to 2.6x for the flames and 1.56x for the smoke. Hit puffs, globs and the Worm's and spires' event effects keep the game-wide effect zoom scale (`BlightFxScale`), as weapon effects do elsewhere (air, AA, flares).
- **Captures.** A `mirescale` group in `GameBootstrap.FeedbackShots.cs` (`--scenario=mire --only=mirescale`) shoots the tide on the defended line beside your units, and your base behind it, at close, tactical, operational and strategic zoom (two passes 20 s apart). Each shot is logged with the bodies drawn at each level.

Not changed:
- `HordeRenderer` (the legacy Blight creature kinds) still has a zoom grow. The server spawns none of those kinds any more: only `blight_mire`, Worm, hive, Heart and spire. Hive and Heart were never grown.
- The packs' `zoomBody` is unchanged for the same reason.

## Captures
`D:\Projects\se_scratch\fb\mirescale_shots\`:
- `before\`: player `player_mirescale_before` (commit e91000ad, the capture group only).
- `a1\`: player `player_mirescale_a1` (the fix).
- `compare\`: side-by-side crops:
  - `op_coast_before_vs_a1.png`: operational zoom, the bodies past the mass's edge on the coast;
  - `op_mass_before_vs_a1.png`: operational zoom, the mass beside a tank;
  - `strat_mass_before_vs_a1.png`: strategic zoom;
  - `tac_hill_before_vs_a1.png`: tactical zoom.

Each run has `mirescale_{close,tactical,operational,strategic}_{0,1}.png`, plus `mire_wide_*` and `mire_edge_*`.

The pairs show:
- **Before.** At operational and strategic zoom the mass is dotted with tank-sized red creatures, and a fringe of them stands far out on the grass and the coast.
- **After.** The mass reads as a fine-grained swarm beside the tanks and buildings. At close zoom the creatures are soldier-sized beside the riflemen and the armoured car, as before.

Left alone: the black smoke pall over the burning front, from many burning hexes' smoke columns. It is the same size at every zoom, so it is not a scaling problem. It could be lightened in a later look pass.

## Performance
Mean FPS over each capture wait (1920x1080, High preset, tide of about 15,000). Bodies drawn are given per level as LOD1 / impostor.

| zoom | before FPS | after FPS | bodies before (LOD1 / impostor) | bodies after (LOD1 / impostor) |
|---|---|---|---|---|
| close | 79 / 89 | 96 / 92 | ~1,100-1,250 / ~0 | ~1,250-1,320 / ~0 |
| tactical | 51 / 60 | 52 / 58 | ~3,950 / ~10 | ~3,000-3,600 / 670-860 |
| operational | 70 / 72 | 65 / 69 | ~3,650-4,000 / ~10 | 0 / ~4,500-4,700 |
| strategic | 57 / 88 | 89 / 90 | 0 / ~3,800-3,970 | 0 / ~4,800-4,900 |

No measurable cost; the readings are noisy (other lanes were building). Somewhat more bodies are drawn at range, because the thinning went with the grow, but they are now mostly impostors instead of the 300-triangle LOD1. Everything stays above 50 FPS, and well above the 30 FPS target.

## Tests
`npm test` (once, at the end): 923 tests, 922 passed, 0 failed, 1 skipped; the load test (four 12-empire matches on 256x256) passed. Log: `D:\Projects\se_scratch\fb\mirescale_logs\npmtest.log`. The a1 player build compiled with no errors (`mirescale_logs\build_a1.log`). Unity EditMode tests were not run.

## Release notes
- The Mire no longer swells as you zoom out: its creatures stay their true size beside your soldiers, tanks and buildings at every zoom, and from afar the swarm reads as a dense living mass instead of a scatter of giants.
