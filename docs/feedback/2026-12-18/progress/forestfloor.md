# Forest floor that matches the grass from high up (fb/forestfloor, 2026-12-26)

User: "When really zoomed out the ground cover in forests is too high contrast to the grass, there's already a lot of trees it doesn't need to be dark green or brown."

Cut from 43ec5dd6. Client visuals only (terrain shader and the chunk palette). No rule, wire, save, sim or server change. Day-night untouched.

## What made the dark patches

Three things stacked under every wood:
1. **A painted canopy mass (the big one).** `Terrain.shader` (foliage round 2, 2026-12-23 "forest masses") blended every wood's ground 88 % toward a near-black crown colour from view distance 10 to 44. That covered the operational zoom outward. The colour was green (.05 .08 .04), spruce blue-green, or, in autumn groves, dark orange-brown and red. That made the dark green and brown blotches, with hard, lumpy edges, behind the trees.
2. **A floor shade at every zoom.** The same block multiplied the ground by (.78 .84 .72), about 20 % darker and greener, down to about 30 % in dense cores, at all distances.
3. **A darker forest palette.** The hex colour for forest (`ChunkMeshJob.BiomeColor` 4 and `LookGround`) sat 17–30 % below the grass: temperate .36 .42 .31 against .46 .50 .37, boreal .30 .34 .29 against .44 .48 .41, autumn a brown .40 .37 .27. On boreal maps the woods also held less lying snow (.40 against .58 for grass), so every spruce stand showed as a dark hole in the snowfield.

Trees already draw at every zoom (speck LOD past the far band, `TerrainRenderer`), so the canopy paint was not needed to show where the woods are.

## Change

- **`Terrain.shader`:** the canopy mass is gone (one texture read and its ALU less). The floor shade is now a gentle leaf-litter tint, (.93 .92 .80), a little darker and yellower, 5 % more in a dense core, drifting with the clump field. It fades out between view distance 12 and 40, so it shows at combat and tactical zoom and is gone by the operational zoom. It still follows `WoodAt`'s soft support, so the edge blends into the grass with no hex outline. Burnt, felled and shelled woods still lose it.
- **`ChunkMeshJob` palette:** the forest floor is now close to each biome's grass, a touch darker and yellower:
  - temperate .44 .48 .34;
  - autumn .48 .48 .34 (no longer brown);
  - boreal .42 .46 .38;
  - desert look .58 .52 .38.
- **Boreal snow:** woods hold lying snow at .55, like the open ground (was .40).
- **Dense-core grass:** the grass tufts in a dense core are shaded .92 (was .80).
- **Shots:** the `ref` shot group adds `forest_far` (distance 40) and `forest_strategic` (85) over the same wood edge as `forest_tactical` and `forest_operational`.

## Shots

`D:\Projects\se_scratch\fb\forestfloor_shots\`:
- **Shot sets:** `before\{small,legacy}` (43ec5dd6 plus the shot commit) and `after\{small,legacy}`. Each is `tools/fb-shots.mjs --scenario=ref` on temperate, autumn and boreal, on the small procedural map (`--map=small`) and on the default sandbox.
- **Side-by-side sheets:** `pairs\<map>_<biome>_<view>.jpg` (before left, after right) for forest_close, forest_tactical, forest_operational, forest_far, forest_strategic, operational, strategic and map_overview.
- **Release note picks** (in `picks\`):
  - `forestfloor_temperate_far.jpg` (1920x1080, 248 KB);
  - `forestfloor_autumn_operational.jpg` (1920x1080, 221 KB).
- **Review sheets** (also in `picks\`):
  - `sheet_temperate_far.jpg`;
  - `sheet_autumn_operational.jpg`;
  - `sheet_boreal_strategic.jpg`;
  - `sheet_temperate_overview.jpg`.

Results:
- **Far and strategic zoom:** the dark green and brown masses are gone on all three biomes. A wood reads by its trees on ground the colour of the meadow around it.
- **Autumn:** the orange and red now come from the trees only, with no brown ground blotch.
- **Boreal:** the woods are snowy like the fields around them.
- **Tactical and close:** the floor is a little darker and yellower under the trees, with a soft edge.

## FPS (stress A/B)

1920x1080, `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90`, before and after alternating, three runs each (`stress_ab.sh`, `stress_ab.out`).

| segment | before fps (runs) | mean | after fps (runs) | mean |
|---|---|---|---|---|
| far | 34.0 / 35.1 / 35.6 | 34.9 | 35.4 / 35.0 / 34.9 | 35.1 |
| middle | 23.7 / 25.9 / 26.0 | 25.2 | 27.7 / 25.1 / 24.6 | 25.8 |
| close | 31.5 / 31.8 / 31.7 | 31.7 | 34.3 / 29.4 / 31.5 | 31.7 |

No regression. The terrain draw stays at 0.21–0.26 ms either way.

## Open

- From the whole-map overview, a wood now shows only as its tree specks, so forests read much more faintly than before. That is what was asked for. If it ever reads too faint, a very slight value-only hint could come back past the strategic zoom, without the dark hue.

## Release notes

- Forests no longer sit on dark green or brown ground when zoomed out: the forest floor now matches the surrounding grass, and the trees alone show where the woods are.
- Up close, the ground under the trees gets a gentle leaf-litter tone that fades softly into the meadow, with no hard hex edge.
- On snowy maps the woods now hold snow like the open fields around them, instead of showing as dark holes in the snowfield.
