# beach: the dark strip along every wide beach (fb/beach, 2026-12-23)

Lane: WORLD AND ART (artaudit worktree), branch `fb/beach` from `feature/unity-client` (278c440). Nothing pushed.

## The bug

Every wide, low beach had a dark band running parallel to the water, a little way up the sand. It was made of
straight segments with a sawtooth on its water side. It showed on temperate, autumn and boreal coasts at close, low
and tactical zoom. On boreal, the snow edge followed it.

## What it was not (each ruled out with a capture)

The first diagnosis blamed CoastShade's sand-height term. That was wrong. Fixing it (the sand edge now follows the
smooth coast field) left the strip exactly where it was. These changes also left it unchanged, and debug views
ruled out the rest:

| Tried or checked | Result |
|---|---|
| Sand weight from the coast field (b1) | Strip unchanged (the change is kept: the sand edge no longer follows hex facets) |
| Shaping the land ring behind the shore hexes, `CoastShaped` (b2) | Unchanged. Reverted: it cost +4 to 17 % on `GroundHeight` |
| Rise cap on the beach profile (b3), plain-field hand-back (b4) | Unchanged. Reverted |
| SSAO off, contact shadows off | Unchanged |
| Debug: lambert shading of the mesh normal | Smooth, so the strip is not geometry |
| Debug: vertex palette, pre-biome albedo, sand weight, district field | No strip |
| Debug: albedo after biome materials, after slope rock, after town and apron, before woodland, before the wet pass | No strip |
| Debug: final albedo; the weather pass's `wet` | **Strip present** |

## The cause

The strip is the shoreline **wet band**, but in the wrong place.

- **Where the band sat.** The band was a shader darkening, about 22 % plus the wet-ground darkening and mud tint. It
  was driven by the vertex alpha, which `ChunkMeshJob.CoastShade` set from the drawn height just over the water
  (`h < .03 to .055`).
- **Why it ended so sharply.** On a broad low beach, the coast shaping holds the ground at its floor, a few
  centimetres over the water level. So wet or dry was decided by millimetres of mesh height. The band then stopped
  dead at the first vertex under the water level (alpha 0, no wetness). Across the refined triangles that edge became
  the sawtooth.
- **Why it read as a strip.** Beyond that edge lies the shallow bed under clear water. The water is transparent at
  depth 0, and the bed was pale sand. So a dark band sat between pale dry sand inland and pale bed seen through the
  water.

Debug view `(shoreRamp, shoreWet, landK)` showed the band's water side as triangle teeth, where alpha drops to 0.
`sw.wet` showed exactly the strip's shape.

## The fix

**`Runtime/Terrain/ChunkMeshJob.cs`, `CoastShade`**
- The wet band is now part of the vertex colour, on **both sides** of the drawn waterline:
  `wet = saturate(1 - |s| / (.30 + .10 n2))` from the smooth coast field `s`, applied as `col *= 1 - .26 wet`.
- It covers wet sand above the water and the same darker sand under the shallow water. Because it is linear in the
  field, it interpolates smoothly across the triangles.
- The sand's inland edge is a contour of the coast field. Its width comes from the beach profile's rise (b1). It is
  capped on high ground and fades out with `SmoothCoastZone`.
- `UnderwaterColor`: the bed starts as the beach's own sand at the waterline. The cooler wet tint begins only 6 cm
  down. The bed's sand weight is .9, matching the beach, so there is no colour or material step at `h = 0`.

**`Runtime/Resources/Shaders/Terrain.shader`**
- The shader no longer darkens by `shoreWet`. It no longer feeds `shoreWet` into the weather pass's `wet`.
- `shoreWet` still drives the wet-sand sun glint.
- Grass detail (`lushland`) fades out with the sand weight, so half-sand ground near the sand edge no longer takes
  grass soil patches and tussock shade.
- These edits are away from the foliage lane's `cover`, `swVis` and `sward` lines.

## The 515 failing standalone centre-height checks: stale, updated

- **Which checks failed.** Every failure was a shore hex: server 44 water + 4 land, stress 246 water + 220 land. No
  inland hex failed.
- **Why they are stale.** Since the shoreline lane (2026-12-22), a shore hex is drawn on the smooth coast
  (`TerrainView.CoastGround`). So its centre is not its hex height, by design. The check predates that.
- **The new check (`unity/Tests.Standalone/Program.cs`).**
  - Inland hexes keep the exact centre-height check.
  - Shore hexes are checked against what the coast promises. The coast field is positive at a land centre and
    negative at a water centre.
  - Where the hex data puts the centre on its own side of the water, the drawn ground does too.
- **Synthetic-data exception.** Three stress-world land hexes have their own hex height below the lake beside them.
  This is a synthetic-data artefact, so the side check does not apply to them.

**Real bug found on the way (fixed, `Core/World/TerrainView.cs`, `CoastGround`).** The beach target was capped with
`min(target, d0)` only when `d0 > 0`. So where the plain ground sat at the water line, the target jumped from the
floor to the full profile: a step of up to .0387 in the drawn ground at a lake edge (stress world). It is now
continuous: `min(target, max(d0, s * .05))` for every `s > 0`.

Standalone: `OK: 12298 checks passed`.

## Captures (`D:\Projects\se_scratch\fb\artaudit_shots\beach\`)

| Folder | What it holds |
|---|---|
| `before\` | autumn and boreal before the fix. Temperate before: `artaudit_shots\w3\ref\temperate_coast_close.png` |
| `b13\` | the final build: temperate, autumn and boreal; coast close, low, tactical, far and operational |
| `b5_dbg*`, `b6_dbg*`, `b8_dbg*`, `b9_dbg*`, `b10_dbg*`, `b12_dbg*` | the debug bisection (temporary debug views, removed) |
| `b11\` | an intermediate attempt (wet band sharpened in the shader): the strip was crisper, proof it was the band |

In b13 the strip is gone on all three biomes at close, low and tactical zoom. The sand runs smoothly into grass
inland and into the shallow bed at the water. On boreal the snow edge no longer follows a straight line.

## Release notes

- Beaches no longer have a dark, straight-edged strip running along them a little way up the sand. Wet sand now runs
  smoothly to the water and on under the clear shallows, on every coast and at every zoom.
- The sand's inland edge follows the curve of the coast instead of breaking into straight segments along the map's
  hexes, and grass no longer draws a dark brown fringe where it fades into sand.
- Fixed a small step in the ground at some lake edges.

## Tests

| Suite | Result |
|---|---|
| `npm test` | pass |
| `node --test test/map-look.test.js` | 27 pass, 0 fail |
| Standalone .NET (`unity/Tests.Standalone`) | OK, 12298 checks |
| EditMode | 20 passed, 0 failed |
