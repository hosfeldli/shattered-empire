# Lane: polish (client fixes and UI), feedback pass 2026-12-18

Items in order: G1, G2, R36, R40, R27, R3, R53, R48.

## G1: building level chevrons anchored to the roof (done)
- `Runtime/Cities/CityRenderer.LevelDressing.cs`: `RankSpotOf` rewritten. Each staged model's roof is sampled once
  per model and stage on a 25×25 grid (`RoofGridOf`, same `MeshTopData`/`MeshTop` scan the damage marks use). The plaque's
  spot is searched per level: every grid point inside the plaque's circle (its half diagonal, so the fit holds for any
  building yaw, because the plaque is laid out in screen terms) must be roof, the flattest spot nearest the roof's centroid wins,
  and the plaque rests on the highest point under it. The flatness test relaxes in three passes (5 mm, 35 mm, 80 mm) so
  curved Quonset roofs and crowded roofs still get a roof spot; the ground in front of the doors is used only for a model
  without any roof. The old power-plant/lab apron exception is gone. The 5 mm first pass rejects the modelled roof emblem's
  rim, so the plaque goes beside the emblem, not over it.
- Improvement on the plan: the plan said "footprint roof height and centre". The exact centre is usually where the
  modelled emblem sits, so the spot is the flat area nearest the centre instead.
- Verify: a base with every facility at levels 1–3 from the default camera (compare `level-labels.jpg`). Each plaque lies
  flat on its own roof, inside the roof edges, not over the emblem; the AFV hall (Quonset) and the power plant have theirs
  on the roof too. Check a stage-1/2 damaged building as well.

## G2: rivers stay continuous when zoomed out (done)
- Cause: past `TerrainRenderer.LodDistance` a chunk draws its coarse ground LOD (a 6-triangle fan per hex, no carved
  channel). The river ribbon is laid on the detailed ground (+.014), so the coarse ground stood over it everywhere except
  about one spot per hex. Those spots also sat lower, in the valley height fog, so they read as pale dashes.
- `Runtime/Terrain/ChunkMeshJob.cs`: `CoarseHeight` (the Lo mesh's own plane) and `RiverLift`: each ribbon vertex packs its
  lift over the coarse ground into the TexCoord0 (`Biome`) slot, which water never used. Bank vertices also carry their
  outward direction and the ribbon's half width.
- `Runtime/Terrain/TerrainRenderer.cs`: chunks drawn with the Lo mesh draw their water with a second material
  (`farWaterMaterial`, `_RiverFar = 1`). It's a per-material float, so the SRP batcher still works; near chunks are unchanged.
- `Runtime/Resources/Shaders/Water.shader`: the vertex stage lifts by `uv0.r * .6 * _RiverFar` and, far away, widens a
  ribbon to at least ~3 px (`SE_ViewDistance * .0016` half width). Without that a sub-pixel stream still rasterises into dashes.
  There is no river foam to fade: the shader already keeps whitecaps off rivers (`1 - river`).
- Merge note: R36 (below) edits the same Water.shader fragment; the main checkout has someone's uncommitted Water.shader
  edits, so the lead must merge three ways.
- Verify: zoom fully out over a map with rivers and streams (compare `dotted-river.jpg`): one unbroken line, no white
  dashes. Zoom in through the LOD band (Settings → Terrain detail): no floating sheet over the channel near the camera.

## Release notes
### Fixes
- Rivers and streams no longer break into a dotted white line when you zoom out; they stay one continuous line at every zoom.
- Building level chevrons now sit on each building's roof instead of hanging off the edge or lying on the ground beside it.
