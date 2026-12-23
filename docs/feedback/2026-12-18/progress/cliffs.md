# Cliffs and ocean seams (gameplay and UI agent, 2026-12-23)

Two items moved from the art agent's queue.

## Ocean seams: already fixed on fb/artaudit (not duplicated here)

The art agent fixed this in 9a6e3c5 on fb/artaudit, which is not yet in feature/unity-client:
- the horizon draws after the map's water and no longer cuts the outermost ring;
- deep open sea is opaque.

The fix touches the water shader and `TerrainRenderer.cs`. To avoid two competing edits to the user-dirty water shader, this lane changed neither.

My before frames (`D:/se_ffapace/shots/ref0`, `temperate_coast_far`) show the boundary that fix removes: a straight light/dark line where the in-map sea meets the ocean beyond the map. They also show a faint lattice of darker hex-centred dots in shallow shelf water (the per-hex seabed showing through partly transparent water). I passed that to the art agent to check against its opaque-at-depth change.

## Cliffs: captured, strata reworked

- **Before:** `D:/Projects/se_scratch/fb/s3_shots/mono/temperate_mountain_*`. These were taken before the shoreline agent's 1b2c106 (smoothed normals and strata).
- **With 1b2c106 only:** `D:/se_ffapace/shots/ref0/*_mountain_*`.
  - The hard shading facets on the faces are gone.
  - The new strata read as evenly spaced, unbroken lines, like ruled contour lines rather than rock.
- **This pass (Terrain.shader):**
  - the beds dip across the range (a slow tilt) and warp more;
  - about 45% of the partings are skipped, so beds are one to three units thick;
  - each parting fades in and out along its length;
  - the tone spread between beds is a little wider.
- **After:** `D:/se_ffapace/shots/ref1/{temperate,boreal}_mountain_close|tactical`. The faces now read as weathered, layered rock in both biomes.
- **Still there, out of scope:**
  - Mountain ridges keep a polygonal silhouette. That comes from mesh resolution, not shading.
  - The beach's inland edge shows a darker hex-sawtooth band (`ref0/temperate_coast_close`; the art agent saw it too). That is shoreline colouring, not cliffs.
- **Build:** the Windows player compiled with 0 CS errors.

## Release notes

World and art
- Cliff faces now show irregular rock beds that dip and break along their length, instead of evenly ruled lines, so mountainsides read as weathered layered rock up close.
