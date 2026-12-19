# Lane: biomes (world, biomes and atmosphere), feedback pass 2026-12-18

Items in order: R13, R12, R2. Worktree branched from feature/unity-client at 9f026ae.

## R13: new biomes picked at random per map (done)
User: "rocky desert, boreal tundra with large patches of tree and snow, or temperate environments with lots of trees and
patches of autumn colours ... unique and randomly picked on maps and worked into the existing map set". All three were built.

What already existed: a map-builder / lobby `biome` option (temperate, arid, boreal, wetland, highland, autumn) that only
biased the server's moisture/temperature fields, defaulting to temperate, and a client that only read `season`/`treeHeight`.

Server (`server/sim/sketchMaps.js`, `procMaps.js`, `actionGame.js`, `mapCatalog.js`):
- New biome choice `'auto'`, now the default of `SKETCH_GEN.biome`. `biomeOf(gen, seed)` keeps an explicit choice and
  otherwise picks from `RANDOM_BIOMES` by the world seed (temperate .30, autumn .23, boreal .24, arid = rocky desert .23).
  `climateOf`, `reliefOf` and `mapStyleOf` take the seed, so the generator and the client's `defs.MAP_STYLE.biome` always
  agree and a restored save (same seed) resolves the same biome. No new world/game field.
- Climate retune: arid moist −.20 → −.14 (gravel plains with patches of sand sea, about 10 % DESERT hexes; start aprons
  stay PLAINS, not 1.5× slow desert); boreal temp −.22 → −.25 (the uplands behind the starts turn to TUNDRA snowfields,
  ~7 %; forest ~24 %); autumn moist .02 → .04 (forest 14 % → 24 %, "lots of trees"); arid lowland relief ×1.12 (more knolls).
  Probe (152 map, seed 1234, `SE_WRAP=0`): temperate forest 10 %, autumn 24 %, boreal forest 24 % + tundra 7 %, arid plains
  69 % / desert 10 % / forest 1.4 %.
- `mapStyleOf`: a boreal biome turns the default summer season to winter (bare birches, frosted spruce, straw grass); the
  autumn biome no longer forces the autumn season (the client paints autumn *patches* instead; an explicit autumn season
  still turns most groves).
- Catalog maps: `MAP_STYLE` uses `mapDef.biome` (new optional catalog key) or `'auto'`. Their painted terrain classes are
  unchanged (authored maps keep their temp .62, so no new desert/tundra hexes and no balance change); the biome is the look.
  Fjordmark pins `biome: 'boreal'`.
- Lobby (`MainMenu.Generation.cs`) and map builder (`MapBuilder.cs`): a "Random" biome option (default), labels "Rocky
  desert" / "Boreal tundra", help text updated; `GenStandard.biome = "auto"`.
- `test/match-settings-sketch-gen-2026-11-20.test.js`: the `MAP_STYLE` expectations now use `biomeOf(null, 9)` /
  `mapStyleOf(null, 9)` (seed 9 resolves to autumn).

Client:
- `Runtime/Terrain/ChunkMeshJob.cs`: new `BiomeLook` constants (+ `Parse`) and job field `Look`.
  - Ground palette per look (`LookGround`): desert gravel/ochre/red rock (no snow caps), boreal cold grey-green and pale
    snowfields with a dark needle floor, autumn olive-gold grass and leaf-litter forest floor.
  - Vertex biome weights are now float4 (`HexBiome`; `MeanColor`/`SectorColor`/`GroundColor` carry 4 channels): the
    spare alpha is **lying snow**. Desert lays the sand material over plains/grass/hills; boreal adds tundra moss and snow
    weights to the open land, forest floor and fells.
  - Trees per look: boreal = spruce (88 %, darker, frosted in winter) with birch, large spruce stands across tundra and
    groves on grass; desert = sparse, smaller pine/juniper and dusty scrub oak (forest ×.35, grass ×.15); autumn =
    ~42 % of 12-unit groves turn gold / orange / maple red per tree (10 % stay green; conifers stay dark among them).
  - Rocks (`PlaceRocks`): boulders and 8 m crags in outcrops by a broad noise; many in the desert, granite erratics on
    boreal tundra and fells, a few on hills/fells elsewhere. Scenery only (no server meaning, never block). Skip river
    margins, craters, trench works.
  - Grass tufts: sun-bleached and 62 % sparser on desert maps, a little turned on autumn maps.
- `Runtime/Rendering/VegetationMeshes.cs`: `Boulder(low)`, a lumpy subdivided octahedron cut by fracture planes, rock
  surface, 128 / 32 triangles.
- `Runtime/Terrain/TerrainRenderer.cs`: `SetMapStyle(season, treeHeight, look = Temperate)`, `Look`; a per-chunk
  `Rocks` batch (GPU-culled, far LOD at 45, shadows in the trees' band, drawn to distance 260); `Counts` has 7 entries;
  pending `Rocks` array (`cs*cs*9`) disposed in `Finish`.
- `Runtime/Resources/Shaders/Terrain.shader`: `biome` varying is half4; new lying-snow block: large patches from the macro
  field, frayed by the patch/tussock fields, shed on slopes, cool blue in hollows, and it smooths the ground relief.
- `Runtime/UI/Minimap.cs`: `Minimap.BiomeLook` (static) recolours open land, woods and tundra for desert/boreal/autumn.
- `Runtime/App/GameBootstrap.cs`: parses `MAP_STYLE.biome` → `terrain.SetMapStyle(..., look)` and `Minimap.BiomeLook`.
  `GameBootstrap.MenuDistrict.cs`: the menu district resets to temperate summer.
- Not done: frozen ponds (a frozen-looking lake that units can't cross would mislead; left for a later pass).

Verify (Play Mode): start random skirmishes with seeds that resolve to each biome (`biomeOf(null, seed)` in node: seed 1
arid, 2 boreal, 3 temperate, 7 autumn) or pick each in the lobby. Desert: gravel/sand ground, ochre sand seas, rock
outcrops on hills, few small trees, no green minimap. Boreal: snow patches several hexes across, dense dark spruce, birches
bare, snowfields on the uplands, pale minimap tundra. Autumn: woods with gold/orange/red patches among green. Also a
catalog map (biome from the seed) and Fjordmark (boreal). Tests: `test/match-settings-sketch-gen-2026-11-20.test.js`,
`test/action-maps*.test.js`, `test/map-builder*.test.js` (procedural maps now vary their climate by seed).

## R12: denser, clustered forests (done; committed with R13, same functions)
- `ChunkMeshJob.TreeCount`: forest 11–17 trees a hex (was 5.5–9.5), dense (§30, infantry-proof) 20–24 (was 11–12). Edge
  thinning: ×(.42 + .58 × wooded neighbours / 6), so an edge hex with open land on half its sides has ~30 % fewer trees.
  Glades: a gap noise (scale .21) cuts the count to 30 % where it dips. Dense hexes keep no glades (they are gameplay walls).
- `ChunkMeshJob.TreePosition`: in woods each tree is the best of three candidate points for a stand field: a clump noise
  (~20 m clumps) minus an "open edge" term that rises toward a sector edge facing a non-wooded neighbour. Trees gather in
  clumps with gaps and draw back from the wood's edge (Poisson-like spacing from the stratified candidates, plan's intent).
  Outside woods the first candidate is exactly the former placement (TreeScars bits keep their meaning).
- At most 30 slots per hex (inside the 32 sticky scar bits). `TerrainRenderer` pending tree arrays A/B grew 12 → 30 per hex.
- `Military/UnitRenderer.Formation.cs`: `TreeCap` 3072 → 8192 (the avoidance list of trunks round the focus filled up).
- Budget: tree instances roughly double in forest; all through the existing GPU culling and LOD bands (no change to bands).
  **Pop-in lane overlap:** I did not touch LOD/culling distances; if the pop-in lane retunes `TreeLoDistance`/`TreeFarDistance`
  /shadow bands, the doubled count is what they should measure against.
- Verify: perf soak / 8-AI spectate (TerrainRenderer `TreeInstancesDrawn`, `TreeShadowInstances`, `FinishMsMax`), FPS ≥ 30
  at strategic zoom over a boreal map (the most trees); woods read as closed stands with ragged thin edges and glades.

## R2: push the atmosphere, graded by biome (done)
- `Runtime/Effects/Atmosphere.cs`: new `public int Biome` (BiomeLook), set by GameBootstrap before `GameplayMood`, which now
  takes the biome's sun elevation (temperate 48°, desert 56°, boreal 36°, autumn 40°), sun tint and amount, ambient tint, haze
  and exposure. Each frame (matches only; `MenuMood` switches the grade off so the menu look is unchanged): the horizon/haze
  colour is tinted per biome (dusty warm desert, cold blue boreal, golden autumn), the linear fog range is scaled
  (atmospheric perspective: desert .86, wetland .82, autumn .90, highland 1.08), saturation offset and a white-balance
  temperature per biome (the profile's `WhiteBalance` is now kept as a field), sun-shaft strength and haze height per biome.
- **Valley height fog:** new global `_SE_Valley` (x ceiling, y fade, z amount). The ceiling is the 30th percentile of known land
  heights + .22 (`UpdateValley`, re-read every 4 s into a preallocated array, no allocation), so basins and river bottoms carry
  a standing mist in dry weather while hills stand clear. `SECommon.hlsl SE_FogBank` takes `max(weather fog, valley mist)` and
  then runs the existing bank logic (lobes, drift, zoom thinning). Amounts: temperate .20, desert 0, boreal .32, wetland .45,
  highland .30, autumn .36. Only where regional weather is live and the player's weather setting is on (same gate as before).
- **Drifting low cloud shadows:** `_SE_Clouds.w` (was always 0) is the biome's floor of fair-weather cloud (desert .10 to
  highland .40, scaled by the weather visual setting). `SE_CloudShadow` (both branches) and `StormSky.shader`'s background
  cover use `max(weather cover, floor)`, so the scattered cumulus overhead and its shadows on the land match and drift with
  the wind even in clear weather.
- **Sun shafts:** `SunShafts.Draw` gets an optional `hazeHeight` (default 2.2, as before); strength ×1.2–1.3 for desert and
  autumn, ×.9 boreal/highland. Ultra only, as before.
- **Canopy tonal variation:** done in R12's `TreeColor` (a broad drift noise lightens/darkens and warms/cools stands).
- Files: `Atmosphere.cs`, `SunShafts.cs`, `SECommon.hlsl` (SE_CloudShadow, SE_FogBank), `StormSky.shader` (one line),
  `GameBootstrap.cs` (one line).
- Verify: Play Mode on each biome at battle and strategic zoom, clear weather: misty valleys and river bottoms with dry
  hills; scattered cumulus overhead whose shadows drift across the land (strategic zoom: each cloud over its shadow);
  desert warm and hazy with a high sun, boreal low cold light, autumn golden. Ultra: shafts. Check the menu is unchanged and
  that weather (storms/overcast/fog) still dominates. Perf: the StormSky deck now draws its background layer over most of the
  view at strategic zoom on every map (it was discarded in clear weather): check GPU time at strategic zoom on Low/Medium; if
  costly, scale `BCloudFloor` down or zero it below High.

## Shared-file touches (for the merge)
- `ChunkMeshJob.cs` tree loop: **fire lane** (R1/R15/R52) inserts its `Growth`/`gStage` block after `if (dense) count = ...`
  (I changed that line: dense count 20–24) and after `bool conifer = ...` (unchanged by me). Expect one conflict at the
  dense line: keep my line and their inserted block below it. Their `TreeScars` line change and plants lines don't overlap
  mine (I moved the placement into `TreePosition`, the colour into `TreeColor`, added `PlaceRocks` after the loop and a
  desert skip inside the plants loop).
- `TerrainRenderer.cs`: fire lane adds `Growth` to `Pending`/`Schedule`/dispose line; I add `Rocks` on separate lines
  (job init line after `TreesC = ...`, dispose in `Finish`). Should merge cleanly or with a trivial conflict.
- `Terrain.shader`: fire lane edits after the damage block and the surface-weather call; mine are the varying and the
  biome block. No overlap.
- `SECommon.hlsl`: fire, art and fieldworks lanes each add 3 lines near the top (texture declarations); mine are in
  `SE_CloudShadow` and `SE_FogBank` lower down. No overlap.
- `GameBootstrap.cs` (3 lines after the `MAP_STYLE` read), `Minimap.cs` (static field + 3 colour lines),
  `MainMenu.Generation.cs`, `MapBuilder.cs`, `actionGame.js` (one line), `mapCatalog.js` (comment + fjordmark key).

## Release notes (suggested, 0.10.0)
**Visuals**
- New biomes, picked at random for every map (or choose one in the lobby): rocky desert with gravel plains, sand seas and rock outcrops; boreal tundra with dense spruce stands and large fields of snow; and thickly wooded temperate land with patches of autumn gold, orange and red.
- The air now changes with the land: misty valleys and river bottoms, scattered clouds whose shadows drift across the map in fair weather, hazier distances, and light graded by biome, from the high hot desert sun to low cold boreal light and golden autumn afternoons.
- Forests are about twice as dense, grow in clumps with glades between them and thin out at their edges, so woods read as real stands instead of scattered trees.

## Decisions (2026-12-19): the bush, denser world-gen, and the GPU budget
User: "Also fix the bush that's in-game, it looks bad and make sure world-gen is more dense." Clarified: "a plant that has 4
different branches coming from the ground with leaves at the end of the branches". Lead: the denser world must not add net
GPU cost (bench regressed 87.7 -> 55.1 FPS at zoom 40 after this pass).

### The bush (done)
- The plant the user meant is `VegetationMeshes.Understory()` ("Fern and woodland understory": six bare stalks from one
  point, three flat cards at each tip), drawn by every terrain chunk in woods, groves and forest edges. The round green
  lumps by the ruins were a second offender: the ellipsoid bushes baked into `TownYard_A` (build_town.py) and the base
  greenery's squashed broadleaf (`DecorGreenery`).
- New `tools/blender/build_shrubs.py` (headless, pure SEM1 writer + optional before/after preview render): a low irregular
  multi-lobed mound of crossed leaf-cluster cards on the FoliageAtlas twig over a few short woody stems, crown-style normals
  and baked occlusion. Variants: `Shrub` (temperate/autumn), `ShrubDry` (desert scrub, needle sprigs on wiry stems),
  `ShrubSnow` (dark green leaves in the vertex colour, snow on the upper leaves; drawn with a near-white instance colour).
  Triangles: Shrub 124 / Lo 30 / _lod2 6; ShrubDry 156 / 24 / 6; ShrubSnow 114 / 24 / 6 (old understory ~72, no LODs).
  Models in `Runtime/Resources/Models/Shrub*.bytes` (+ new .meta files).
- `TerrainRenderer`: the Understory batch draws the shrub for the map's look (desert -> dry, boreal winter -> snow, else
  broadleaf), TreeFoliage material, GPU-culled with LODs at eye 10 / 26 and `MaxDistance` = `ShrubDistance` 60 (was drawn to
  65 with no LOD), no shadows; rebuilt when the look changes (`Chunk.ShrubKind`). Pending array 6 -> 14 per hex.
- `ChunkMeshJob`: understory instances rescaled to the new mesh (3-6 m bushes) with `ShrubColor` (season, biome, autumn
  patches, dense shade); the fire lane's regrowth "scrub" (a squashed broadleaf in TreesA) is the shrub now (Understory).
- Towns: `TownYard_A` rebuilt without the ellipsoid bushes (`YARD_SHRUBS = False`, rnd draws kept so the clutter stays put);
  `HistoricalBlock` instances three `Part.Shrub` at those spots. New `Part.Shrub` (before `Count`, mesh appended after the
  bridge kit, TreeFoliage, no footprint); `DecorGreenery` shrubs use it. `MeshKit.Shrub` = the Blender shrub.
- Preview: `D:/Projects/se_scratch/shots/bush/bush_before_after.png` (left to right: the old four/six-stalk understory, the
  old yard blob, then Shrub summer, Shrub autumn, ShrubDry, ShrubSnow; second row Lo, _lod2, ShrubDryLo, ShrubSnowLo).
  Blender preview shading only approximates InstancedLit (`.72 + leaf * 1.15`).

### Denser world-gen (done)
- Server: `BIOME_CLIMATE[*].wood` = moisture added inside **woodland patches** (sector-space fbm in `procMaps`, so every seat
  gets the same woods; `world.finishTerrain` for sketch maps): temperate .065, autumn .045, boreal .05, arid .035 (moist
  -.14 -> -.15 so the sand seas stay), wetland .04, highland .05. Start, expansion and centre aprons clamp moisture after the
  patches (unchanged), so bases and the planned lanes stay open; dense cores keep their lane grid and connectivity guarantee.
- Probe (no wrap, 4 seats, seeds 11 / 1234 / 777, explicit biome, share of land hexes), before -> after:

  | size | biome | forest | dense core | grass | plains | desert | tundra |
  |---|---|---|---|---|---|---|---|
  | 152 | temperate | 13.1 -> 20.0 | 2.5 -> 3.8 | 72.9 -> 67.2 | 9.6 -> 8.4 | 0 | 0 |
  | 152 | autumn | 23.5 -> 30.1 | 5.0 -> 6.6 | 64.6 -> 57.9 | 7.5 -> 7.4 | 0 | 0.1 |
  | 152 | boreal | 22.5 -> 28.9 | 4.6 -> 5.8 | 60.8 -> 54.3 | 7.5 -> 7.5 | 0 | 4.9 -> 4.8 |
  | 152 | arid | 1.9 -> 2.0 | 0 -> 0 | 14.7 -> 15.4 | 65.7 -> 65.2 | 12.8 -> 12.5 | 0 |
  | 104 | temperate | 16.9 -> 22.4 | 1.9 -> 2.9 | 63.2 -> 58.3 | 12.7 -> 12.1 | 0 | 0 |
  | 104 | autumn | 23.8 -> 28.8 | 3.5 -> 4.4 | 57.5 -> 52.3 | 11.4 -> 11.5 | 0 | 0.2 |
  | 104 | boreal | 22.7 -> 27.8 | 2.6 -> 3.5 | 50.4 -> 45.4 | 11.5 -> 11.5 | 0 | 8.5 -> 8.2 |
  | 104 | arid | 4.9 -> 4.8 | 0.3 -> 0.3 | 23.7 -> 25.1 | 57.0 -> 55.3 | 8.6 -> 8.9 | 0 |
  Open (grass + plains) stays 55-81 % everywhere. (A first try at wood .13/.12 gave temperate 31 %, autumn 42 %: too closed.)
  Blight: `test/horde-mode.test.js` "the wave closes in" now measures over 130 ticks (was 50): on seed 7 (104, autumn) the
  forest share went 41 -> 49 % and the first wave starts in woods, where the Mire flows at .6 pace (mire.js PACE_OF). The desert is filled by client scrub and rocks, not woods.
- Client (`ChunkMeshJob.PlaceShrubs`): scattered shrubs on open ground in thickets (broad noise), shrubby wood edges, many dry
  scrub bushes in the rocky desert (plains 1.7, grass 1.9, sand 1.1, fells 1.3 per hex before the thicket factor), tundra
  shrubs on boreal maps, regrowth scrub on felled/burnt ground; **hedgerows**: 4 shrubs along hex edges where a field boundary
  (wobbled 7 x 6 unit grid) or a road/town (blocked neighbour in the chunk) runs, on grass/plains (none in the desert, half on
  boreal), each field edge once, 30 % with a hedge tree (TreesA, sticky scar bits 30/31, so felled hedge trees stay felled).
  Ground cover: grass tufts 48 -> 56 (grass/plains), 30 -> 36 (forest/marsh), 18 -> 24 (hills), 0 -> 18 (desert sand, tundra);
  stray boulders in temperate/autumn fields (.14/hex) and woods (.10/hex). All scenery: nothing on blocked tiles, river
  margins, craters or trench works; no server meaning.

### GPU budget (funded, not added)
- Tree LOD bands tightened: `TreeLoDistance` 18 -> 13, `TreeFarDistance` 55 -> 36 (GPU per-instance bands follow), tree
  shadow band 45 -> 36. At zoom 40 forests now draw the 6-8 triangle cross-card _lod2 instead of the 110-274 triangle Lo.
- Trees per forest hex trimmed: 11-17 -> 9.5-14.5, dense 20-24 -> 17-21 (more forest hexes, fewer trees in each).
- R2's clear-weather cloud deck (`_SE_Clouds.w` floor, StormSky over most of the view): **Ultra only** now.
- Shrubs: no shadows, GPU LODs, culled past 60 (the old understory drew full mesh to 65).
- Estimated per 16 x 16 chunk (counts from the job's formulas; the lead should measure `TreeInstancesDrawn` and triangles):
  - all-forest chunk: trees ~3,070 -> ~2,610 (-15 %); understory/shrubs ~490 -> ~560. Triangles at close zoom (all trees in
    the hi band, ~708 avg): ~2.17M -> ~1.85M trees + shrubs ~35k -> ~69k (hi). In the 13-36 band trees ~274/110 -> same;
    past 36 (was 55) 6-8 triangles: at zoom 40 a forest chunk drops from ~0.6M to ~20k triangles.
  - open temperate chunk: trees ~256 -> ~280 (hedge trees); shrubs ~70 -> ~560; grass tufts ~12k -> ~14k (drawn to 28 only).
  - map-wide: forest hexes +53 % temperate, +28 % autumn/boreal (152 map), so tree instances rise ~+30 % temperate and ~+10 %
    autumn/boreal before LODs (the per-hex trim takes ~15 % back); the LOD tightening cuts drawn triangles at zoom >= 36 by an order of magnitude.
- Verify: massive live bench at zoom 40 and 8k stress at close zoom vs the 55.1 / 36.9 FPS runs; `TreeInstancesDrawn`,
  `TreeShadowInstances`; look for an LOD pop at 13/36 (raise to 15/42 if the switch is visible).

### Release notes (Decisions 2026-12-19)
**Visuals**
- The spindly four-stalk woodland plant is gone: bushes are now full, leafy shrubs with woody stems, in dusty scrub form in the desert and laden with snow in boreal winters. Town gardens and base greenery use them too.
- Maps are fuller: more woods and copses on every biome except the desert, hedgerows and tree lines along fields and roads, thickets of shrubs, more grass and undergrowth, and stray boulders. The desert gets dry scrub instead of bare ground.
**Fixes**
- Distant forests switch to their light far detail sooner, and the fair-weather cloud deck is now Ultra-only, so the denser world costs no more frame time than before.
