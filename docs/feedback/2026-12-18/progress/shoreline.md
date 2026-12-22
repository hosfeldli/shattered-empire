# Lane: shoreline (graphics step 1: coasts, water, terrain blending, reference views)

Worktree `D:\Projects\se_scratch\fb\shoreline`, branch `fb/shoreline` (from feature/unity-client ae2f45f).
Commits: e190da4 (reference views tooling) and the shoreline commit after it.

## Approach

**One height function stays the single truth.** `TerrainView.GroundHeight` (Core/World) feeds all of these:
- the chunk meshes and the water clip;
- units (Burst ground job), roads, bridges, building pads, trees and trenches.

So the smoothing below moves everything together, and nothing floats, sinks or drifts. The server's hex data (sea / lake / land / river) is not changed and stays the gameplay truth. Only the drawn surface changes.

1. **Smooth coast in the mesh (`TerrainView.CoastField` / `CoastGround`).** A signed coast field: land > 0, water < 0, and the drawn waterline at 0.
   - **Blur:** the hexes' land/water membership is blurred with a compact (1 − r²/R²)³ kernel, R = 2.8. The blur covers the hex, its ring and the ring beyond (`Ring2`, 19 hexes).
   - **Warp:** the field is sampled at a domain-warped point (periodic two-octave noise, ±.6), plus a fine ripple, so the coast wanders.
   - **Centre protection:** a bump round every hex centre keeps each hex on its own side of the line. A one-hex island or inlet survives as a rounded patch. Land is favoured: radius 1.0 vs .8, plus a small bias, because units stand on land hexes.
   - **Height:** drawn height follows a beach/shelf profile near the line, scaled by the hexes' rise and depth.
     - Land that is already above the water is only ever lowered toward the profile, never raised.
     - The field acts only in the coast zone. The weight is 1 where every hex at a sector point is a shore hex and 0 at points shared with a non-shore hex, so the unrefined meshes beyond it meet exactly.
   - **Coarse LOD:** Lo-LOD shore hexes keep their full sector triangulation, so the coast is the same curve from the strategic camera.
   - **Rebuild range:** `WorldModel.ApplyGeo` re-meshes ring-2 chunks, since the field reaches two rings.
2. **Splat weights from the same field (`ChunkMeshJob`).**
   - **Blending:** `BlurAttrs` blends ground colour and biome material weights (sand / tundra / marsh / snow) with the same compact kernel at a warped point. This replaces the old per-sector hex means that drew every sand, marsh and snow patch as a hexagon.
   - **Coast colours (`CoastShade`):**
     - an underwater sandy shelf that darkens to the sea floor (`UnderwaterColor`, now shared by every water hex, open or shore);
     - a beach band of the map's sand by height over the water and by the field, its inland edge frayed by noise;
     - the wet band at the waterline, carried in vertex alpha (.5..1).
   - **Absolute-height sand rule:** removed (it drew sand on every low hex).
   - **Vegetation and boulders:** kept out of the water and off the beach (`AtWater`).
3. **Terrain shader (`Terrain.shader`).**
   - **Height-based blending:** `SE_HeightBlend`. At a border the higher surface wins: grass tufts over sand, ledges over turf.
   - **Biome borders:** frayed with the patch, tussock and macro fields.
   - **Macro variation:** a large-scale layer (ground noise at 1/5 of the macro scale) so nothing repeats from the strategic camera.
   - **Steep rock:** takes slopes over about 35°, with a broad, noisy, height-blended ramp, so no triangle edges show. The rock photo is triplanar, so cliffs never stretch.
   - **Wet band:** darkens the ground and adds a sun glint. It is `max(rainWetness, shoreWet)`, so rain wetness already drives it. No screen-space effects are used, so it is safe with STP and upscaling.
4. **New water shader `Resources/Shaders/WaterSurface.shader` ("SE/WaterSurface").** `Water.shader` is untouched. Sea, lakes, rivers, the ocean horizon and the coarse-LOD river ribbons all use it.
   - **Depth:** comes from the mesh, not a camera depth texture. The project turns the URP depth texture off, and every water vertex carries the true depth, sampled on the refined shore grid. This is exact at the waterline, holds at every LOD and costs nothing per pixel.
   - **Depth colour and opacity:** Beer–Lambert-like, from turquoise over sand to deep blue-green. Opacity runs from .16 to .965, so shallow and deep read at a glance.
   - **Normals:** two scrolling reads of a new generated wave map (`GroundNoise.BuildWater`, a Burst job of 40 tileable sine waves plus foam fbm/Worley), at different scales and headings, and a third close in. A slow macro noise swells and calms them patch by patch.
   - **Foam:** a band at the waterline driven by depth. It is suppressed over broad shallow flats (distance-to-shore from depth and its screen-space slope). Lapping wavelets ride on it, and whitecaps appear only in strong wind.
   - **Reflection and light:** Fresnel sky reflection, sun glitter that fades with distance (no white aliasing far off), and a gentle vertex swell away from the shore.
   - **Rivers flow:** river ribbon normals carry the downstream direction × speed, and the ripples scroll along it.
   - **One water layer per pixel (stencil bit 64):** neighbouring hex water overlaps by a hair to stay watertight, and this stops it double-blending into a hex-edge hairline. The ocean horizon cuts out every inner map hex whole and keeps the pixel overlap only on the map's outer ring.
   - **Hooks for later steps:**
     - wind, gusts and storm from `_SE_Wind`;
     - regional weather and rain rings from `SE_WeatherAt`;
     - a new global `_SE_SkyReflect` (rgb sky colour; a = how much it replaces the ambient-derived sky) for the sky / time-of-day step;
     - the terrain wet band already combines with `_SE_Wetness`.
5. **Reference views (one command).**
   - **Command:** `node tools/fb-shots.mjs --player=<exe> --out=<dir> --scenario=ref [--biomes=temperate,autumn,boreal,arid]`.
   - **What each run does:** for every biome it launches the player with `-battle fbref -biome X`. The server `stageRef` (`devFeedbackScenario.js`, `actionGame.js` key `fbref`) clears the units and stages two rifle squads and a tank on the coast nearest home.
   - **Shots (`GameBootstrap.FeedbackShots.cs`):** 14 per biome.
     - `<biome>_tactical`, `<biome>_operational`, `<biome>_strategic`;
     - `coast_close`, `coast_units`, `coast_low`, `coast_tactical`, `coast_operational`, `coast_far`;
     - `river_close`, `river_tactical`;
     - `mountain_close`, `mountain_tactical`;
     - `lake_tactical`.
   - **Perf lines:** fps at three zooms and the full terrain rebuild time.

## Files

- `unity/Assets/ShatteredEmpires/Core/World/TerrainView.cs`: coast field, zone, warp, `Ring2`, `CoastGround`, `CoastAt`.
- `unity/Assets/ShatteredEmpires/Core/World/WorldModel.cs`: ring-2 chunk invalidation.
- `unity/Assets/ShatteredEmpires/Runtime/Terrain/ChunkMeshJob.cs`: `BlurAttrs`, `CoastShade`, `UnderwaterColor`, `FloorShade`, `AtWater`, Lo shore hexes, river flow normals.
- `unity/Assets/ShatteredEmpires/Runtime/Terrain/GroundNoise.cs`: `BuildWater` (Burst wave/foam map).
- `unity/Assets/ShatteredEmpires/Runtime/Terrain/TerrainRenderer.cs`: water, horizon and far water use `WaterSurface`.
- `unity/Assets/ShatteredEmpires/Runtime/Rendering/RenderResources.cs`: the `WaterSurface` material.
- `unity/Assets/ShatteredEmpires/Runtime/Resources/Shaders/WaterSurface.shader` (+ .meta): new.
- `unity/Assets/ShatteredEmpires/Runtime/Resources/Shaders/Terrain.shader`: height blend, macro, steep rock, wet band.
- Commit e190da4: `server/sim/devFeedbackScenario.js` (`stageRef`), `server/sim/actionGame.js`, `GameBootstrap.cs` (`-biome`), `GameBootstrap.FeedbackShots.cs` (ref views), `tools/fb-shots.mjs` (`--scenario=ref`).

No textures were added; the wave/foam map is generated at start-up.

## Captures

- Before (e190da4 code): `D:\Projects\se_scratch\fb\shoreline_shots\before`
- After (final): `D:\Projects\se_scratch\fb\shoreline_shots\after`
- Matching names, 14 per biome × temperate / autumn / boreal / arid, plus `fb-shots-<biome>.log`.
- Intermediate iterations are kept in `after_iter1` … `after_iter4`.

Best pairs:
- `arid_mountain_tactical`: hex-stepped coast becomes a curved beach with a shallow shelf and depth colour.
- `temperate_coast_operational`: hexagonal sand patches and flat grey water become blended ground, foam-edged lakes and a readable shallow coast.
- `boreal_coast_far`: strategic view; the hex-outline coast becomes a natural one, with deep and shallow sea visible.

Iterations fixed, in order:
- the ocean horizon showing through the translucent water as a dark honeycomb;
- foam covering whole shallow flats;
- gale whitecaps turning a lake into a white sheet;
- hex-edge hairlines (stencil);
- open-water hexes showing their own bed colour as hexagons (`FloorShade`);
- triangle-edged rock;
- sky showing through gaps at the map edge.

Known residuals:
- At the closest zoom a faint darker crease can follow the coast zone's edge, a slope change where the shaped beach meets the original ground.
- A one-hex lake still reads as a rounded hexagon.
- Snow/rock borders on big mountains follow the coarse mountain triangles.

These are candidates for the next pass.

## Performance

Measured in the player at 1920×1080, quality high, on this PC. The perf block in the ref scenario logs 5 s per zoom. Other agents' Unity builds were running at the same time, so the same build varies by about ±40 % run to run: the before runs alone ranged from 63 to 123 fps. Medians over all runs:

| | before (4 runs × 3 zooms) | after (12 runs × 3 zooms, iterations 1, 4 and final) |
|---|---|---|
| fps, median (min–max) | 113.6 (63.4–122.6) | 87.9 (55.9–143.2) |
| best observed | 122.6 fps (8.15 ms) | 143.2 fps (6.98 ms) |
| full terrain rebuild, ~41 chunks | 278–382 ms | 264–444 ms |

- **Frame time:** the median moved from 8.8 ms to 11.4 ms, but under this contention a real cost of up to about 2.5 ms per frame cannot be told apart from the noise. The before set has only 12 samples, the after set 36. The best after-frame (6.98 ms) beats the best before-frame, and the worst after-frame (17.9 ms, 55.9 fps) is still above 30 fps at 1080p with 4–5 other Unity processes running. A quiet-machine A/B (same seed, both players back to back) is needed before step 2.
- **Water shader cost:**
  - texture reads: 3 per pixel (1 more than Water.shader), with the third skipped beyond about 55 units;
  - noise calls: 2 macro;
  - no screen copies or depth texture.
- **Mesh rebuild:**
  - stays in Burst jobs off the main thread;
  - the shore-hex work (19-tap kernels) adds roughly 0–15 %;
  - vertex count: shore hexes add 35 Lo vertices each.

The 8-player / 8,000-unit reference load was not part of this lane's capture. Re-measure on a quiet machine before release.

## Tests

- `npm test`: 741 tests, 739 pass, 1 skipped, 1 failed under load. The failure was `test/spectator-delta-2026-11-19.test.js` (worker timing), which ran during a parallel Unity build; that file passes 4/4 on its own.
- Unity EditMode (batch, this worktree, under the editor lock): 11 tests, 10 passed, 1 skipped (ignored), 0 failed; scripts and shaders compile, and the Windows player builds with 0 errors.

## Release notes

- Coastlines are now drawn as natural curves with sandy beaches, a wet band at the waterline and a shallow shelf, instead of following the hex grid. Units, roads and buildings sit exactly as before.
- New water: it darkens with depth so shallows and deep water read at a glance, with foam at the shore, moving waves, sky reflections and sun glitter. Rivers visibly flow downstream.
- Ground textures blend naturally: sand, marsh, tundra and snow patches have soft, frayed edges instead of hexagons, and steep slopes show rock that no longer stretches.
- Trees, shrubs and boulders no longer grow in the shallows or on the beach.
