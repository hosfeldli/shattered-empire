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
- `GameBootstrap.cs` (2 lines after the `MAP_STYLE` read), `Minimap.cs` (static field + 3 colour lines),
  `MainMenu.Generation.cs`, `MapBuilder.cs`, `actionGame.js` (one line), `mapCatalog.js` (comment + fjordmark key).

## Release notes (suggested, 0.10.0)
**Visuals**
- New biomes, picked at random for every map (or choose one in the lobby): rocky desert with gravel plains, sand seas and rock outcrops; boreal tundra with dense spruce stands and large fields of snow; and thickly wooded temperate land with patches of autumn gold, orange and red.
- Forests are about twice as dense, grow in clumps with glades between them and thin out at their edges, so woods read as real stands instead of scattered trees.
