# Maps catalog

What exists in the maps area, as the code stands on 2026-12-12 (before the round 1 workstreams land).
Owner: **maps**. Progress, backlog and contracts: PROGRESS.md. Design rules: DESIGN.md.

Units used below: a **hex** is one tile; hex centres are √3 ≈ 1.73 world units (wu) apart. The world is a square
grid of `SIZE × SIZE` hexes (`constants.js` W = H = SIZE). It is √3 : 1.5 (1.155) wider than tall on screen.

## 1. Map sources at a glance

| Source | Map id | Code path | Terrain | Sites |
|---|---|---|---|---|
| Random (procedural) | `random` | `world.generate` → `finishTerrain` → `actionMap.buildActionMap` | plates, rift, climate, hydrology (seeded) | ring of starts, expansions, fill, outposts |
| Authored | catalog id | `authoredMaps.generateAuthored` → `actionMap.buildAuthoredMap` / `buildRotatedMap` | painted ops on fixed `MAP_SEED` noise | hand-placed, symmetric copies |
| Map builder sketch | `custom` | `sketchMaps.paintSketchWorld` → `finishTerrain` → `buildActionMap` | painted classes + natural pipeline | painted bases, POIs, auto cities and outposts |

After any of the three, `ActionGame` (actionGame.js, constructor) runs in this order: `buildActionMap` →
base compound streets (`baseStreets`, unless `gen.streets` is false) → `markDenseForest` (unless `gen.dense`
is `off`) → `seedMaterialCaches`.

## 2. Authored maps (server/sim/mapCatalog.js)

17 maps. Each is painted with the fixed seed `MAP_SEED` (authoredMaps.js), so a map looks the same every match.
Coordinates are normalised `[u, v]`. Symmetry 2 means point symmetry (a 180° turn about the centre: team 0 west,
team 1 east). Symmetry 3 or 4 means seat 0's sector is authored and turned 120° or 90° for each further seat.
Sites marked `center` are painted once.

Counts below are totals on the map (authored entries × symmetry, plus centre sites). "Main" = city ruins with an
8-parcel ring, including the starts.

| Id | Name | Format | Size | Sym | Style | Main | Outposts | Rivers / fords |
|---|---|---|---|---|---|---|---|---|
| twin_rivers | Twin Rivers | 1v1 | 76 | 2 | continents | 9 | 10 | 2 / 4 |
| mirefen_gap | Mirefen Gap | 1v1 | 84 | 2 | continents | 9 | 10 | 2 / 2 |
| fortress_pass | Fortress Pass | 1v1 | 84 | 2 | continents | 9 | 10 | 2 / 2 |
| serpentine | Serpentine | 1v1 | 80 | 2 | continents | 10 | 10 | 2 / 2 |
| saltmarsh_estuary | Saltmarsh Estuary | 2v2 | 108 | 2 | archipelago | 11 | 12 | 2 / 2 |
| highland_fork | Highland Fork | 2v2 | 100 | 2 | continents | 13 | 12 | 2 / 2 |
| stepping_stones | Stepping Stones | 2v2 | 104 | 2 | archipelago | 9 | 12 | 4 / 2 |
| fjordmark | Fjordmark | 2v2 | 108 | 2 | continents | 11 | 12 | 2 / 2 |
| continental_divide | Continental Divide | 3v3 | 132 | 2 | continents | 14 | 14 | 2 / 2 |
| iron_basin | Iron Basin | 3v3 | 128 | 2 | continents | 15 | 14 | 2 / 2 |
| twin_continents | Twin Continents | 3v3 | 128 | 2 | archipelago | 13 | 14 | 2 / 2 |
| three_crowns | Three Crowns | ffa3 | 96 | 3 | continents | 10 | 15 | 3 / 3 |
| shattered_delta | Shattered Delta | ffa3 | 104 | 3 | continents | 9 | 15 | 3 / 3 |
| ring_of_fire | Ring of Fire | ffa3 | 104 | 3 | continents | 13 | 15 | 3 / 3 |
| crossroads | Crossroads | ffa4 | 104 | 4 | continents | 13 | 20 | 4 / 4 |
| quarry_highlands | Quarry Highlands | ffa4 | 112 | 4 | continents | 12 | 20 | 4 / 4 |
| king_of_the_hill | King of the Hill | ffa4 | 104 | 4 | continents | 13 | 20 | 4 / 4 |

Every map has one of each outpost kind per seat (energy, supply, radar, defense, repair), and some have a second
energy or supply outpost. Ring of Fire has no radar outpost: it has two energy outposts per seat instead.

### Layouts

| Map | Lanes and chokepoints | Water | High ground | Centre objective |
|---|---|---|---|---|
| Twin Rivers | 3 lanes: north and south coast roads (bridged), direct route over fords to the ridge saddle | one river per side, 2 fords each | central ridge with two mountain spines; western uplands behind each start | Ridgeway (metro) on the saddle |
| Mirefen Gap | dry gap between two fen lakes; flanks over coastal bridges and upstream fords | two fen lakes and their feeder rivers, coast to coast | low; one ridge | Mirefen (metro) in the gap |
| Fortress Pass | one winding canyon to the centre; two narrow goat trails far north and south | one river per side | impassable peak wall across the map; terraced canyon | The Keep (metro) in the canyon |
| Serpentine | S-shaped route round ridge ends and the central Coil; hill saddle over the northern ridge (slow for infantry) | river fords cut the bends | long folding ridges | no centre site (the Coil ridge) |
| Saltmarsh Estuary | north and south land bridges over a tidal sound; a causeway from each shore to the isle | sound, lagoons, salt marsh, the Mere river | western bluffs, a coastal ridge | Tidewater Isle (metro) |
| Highland Fork | flanks need bridges or fords; centre climbs open hills; tarn and mountain spur guard the southern approaches | rivers fall north and south from the plateau | the Fork plateau | Fork Plateau (metro) |
| Stepping Stones | 3 island lanes (north islets, central isle, south islets) chained by causeways and bridged straits | open sea; each capital on its own island | modest | Midsea Isle (metro); long ground routes, air matters |
| Fjordmark | round a fjord head, or over the Narrows (a thin rock bridge) | two cliff-walled fjords | fjord cliffs | Fjordmark (metro) |
| Continental Divide | two high passes plus the lakeshore gates | Lake Meridian in the centre, fed by rivers from both highlands | mountain divide coast to coast (3 ridges per side) | no centre site (the lake) |
| Iron Basin | 3 fronts: centre lane narrows to the Iron Gate pass; north and south lanes along the lakeshores past fords | two lakes | mountain pass in the centre | Iron Gate (metro) |
| Twin Continents | thin isthmuses far north and south; a causeway from each shore to Midsea | inland sea between two continents | ridges inland | Midsea (metro); ground takes the long way, air does not |
| Three Crowns | each pair of realms split by a border river; each march town reached by one bridge and one ford | 3 border rivers | Crown plateau | The Crown (metro) |
| Shattered Delta | three rivers run from the coast into a central lagoon, one between each pair of realms | central lagoon, deltas | none | no centre site (the lagoon); shore towns ring it |
| Ring of Fire | a volcanic peak ring with three gates, each between two realms | 3 rivers | the ring; rich caldera inside | The Heart (metro) and the caldera forges |
| Crossroads | diagonal lakes split approaches into lanes; corner towns across a river from each capital | 4 diagonal lakes, 4 rivers | flat | The Hub (metro) |
| Quarry Highlands | impassable quarry massif in the centre; 4 passes over its shoulders between neighbours | a mill river between each capital and its southern neighbour | the massif | no centre site (impassable) |
| King of the Hill | sheer plateau with one ramp per realm | rivers split the lowland realms | the Summit plateau | The Summit (metro), sees everything |

### Authoring format (summary; full comment at the top of mapCatalog.js)
- `base { elev, moist }`, `noise { elev, moist, scale, warp, knolls }`, `border` (sea band in hexes).
- `ops` painted in order: `elev` (set / max / min), `ridge` (crest along a line), `moist`, `river` (path, flow range
  `[source, mouth]`, `fords`). Shapes: circle, ellipse, line (with width), poly.
- Elevation bands used by authors: sea < 0, plains .05-.3, hills .34-.52, mountains .52-.74, peaks > .74.
  Moisture: plains < .38, grass .38-.53, forest > .53, marsh > .7 on low ground.
- `sites`: main ruins `{ key, at, kind, name, start }`; `outposts`: `{ at, kind }`; `names`: names for the
  mirrored or rotated copies; `roads`: waypoint lists routed by the road planner (routed but not paved, see §6).
- Rotational maps are written in polar form, `P<size>(degrees, wu)`; in roads `~key` is the site in the next sector.
- `players` is the number of starts drawn. Any format with 2 to `players` seats plays on the map
  (`matches.js fitsMap`); unused starts stay neutral city ruins.

## 3. Random maps: the procedural pipeline

### 3.1 Sizes and formats (server/matches.js)

| Size key | Hexes a side | Hexes total | Used by default for |
|---|---|---|---|
| small | 104 | 10,816 | ≤ 2 seats |
| medium | 152 | 23,104 | 3-4 seats |
| large | 208 | 43,264 | 5+ seats |
| huge | 232 | 53,824 | host choice only |

- `ACTION_SIZES` (matches.js) and `SKETCH_SIZES` (sketchMaps.js) hold the same four values.
- Formats (`FORMATS`): 1v1, 2v2, 3v3, 4v4, ffa3 to ffa8. Team size is at most 4. Up to 8 seats.
- Objectives: domination, control, operation, horde (Blight co-op survival, or `blightMode: 'versus'`).
- Styles (`STYLES`): continents, pangaea, archipelago, inlandSea. A random match without a style draws one at random.
- The sandbox and test map is 64 hexes.

### 3.2 Terrain: world.generate (world.js)
1. **Plates.** A warped Voronoi of `WORLD_STYLES[style].plates` plates (continents 11, pangaea 8, archipelago 18,
   inlandSea 10). On bounded maps a plate near the centre (normalised distance < .33) is continental 85% of the
   time, elsewhere 25%. inlandSea drowns the plate nearest mid-map.
2. **Boundaries.** Relative plate motion at each boundary hex (convergent > 0) spreads 6 hexes by BFS.
3. **Elevation.** Continental base + two fbm octaves + radial falloff (bounded maps) + uplift at convergent
   boundaries (up to +.75) and sag at divergent ones. Fault tiles are recorded.
   The land-fraction sea level (`ST.land`) and the smoothing passes apply only to wrapped (cylinder) worlds.
   On bounded action maps, the style mainly changes the plate count and the continental odds.
4. **Rift.** `makeRift`: a random walk across 62-74% of the map, capped at elevation .16-.22: a lowland valley
   with a narrow isthmus.
5. **finishTerrain** (shared with sketches):
   - a 4-hex coastal border falls to deep water at the map edge;
   - **climate:** moisture = fbm + humidity + nearness to water. Rain shadows are computed only on wrapped worlds.
     Temperature on a bounded map rises from north (cold) to south (warm) and falls with elevation;
   - **hydrology** (`recomputeHydrology`): priority-flood depression filling, D6 flow directions, flow accumulation
     (each land hex adds `.45 + moist`, scaled by `flowScale`). A **lake** is a filled depression deeper than .045
     with flow > 8. A **river** hex has flow > 42 (`RIVER_FLOW`);
   - **classify** every hex (§4);
   - **volcanoes:** 3-4 on uplifting fault tiles above .3, at least 22 hexes apart (not on sketches);
   - **resources** (legacy 4X deposits: oil, iron, coal, rare, stone, fish, ruins), by terrain and chance;
   - legacy `pickStarts` and `moveRiverResources`. The action map overwrites `world.starts` later.

### 3.3 Sites: actionMap.buildActionMap
1. **massifs:** caps lone spikes and spreads high ground outward over 4 passes, so every peak has shoulders.
2. **Candidates:** hexes on the largest landmass (any landmass on a sketch) that are dry, not river or marsh,
   at least 3 hexes from the edge, with ≥ 5 dry neighbours, a dry radius-2 disk, and a valid 8-parcel ring
   (`planRing`: 8 lots at radius ≈ 1.88 wu, total relief ≤ .30). Each candidate is scored by
   `quality` (river, coast and hill hexes within 2, plus open ground).
3. **Spacing.** `gap` = min(13, 8.2 + (W − 80) × .045) wu between city ruins: 9.3 (104), 11.4 (152), 13 (208+).
4. **Centre.** The best-rated candidate near mid-map is the `central` site: Metropolitan Ruins, the Operation
   objective.
5. **Starts on a ring.** `goalRadius` = (20 for ≤ 2 starts, 24 for ≤ 4, else 31) × max(1, W / 90) × 1.18 wu.
   Start i aims at angle `θ + i·2π/n` (θ seeded). The score rewards being near the ring point, apart from earlier
   starts, not too close to the centre, and good quality. A hard minimum separation (the ring chord × .9, relaxed
   by 15% steps down to `gap`) applies, and the start must be road-reachable from the centre (heavy-vehicle
   flood fill; rivers count as bridgeable).
   **Fairness today:** separation only. There is no ground-distance equality check and no resource balance.
6. **Natural expansions:** one per start, the best candidate near the point 48% of the way from start to centre.
7. **Fill:** further main sites up to `desired` = min(24, round((4 + 2·starts) × density)), where density
   = min(1.8, .55 + W / 140). Each is ≥ `gap` from the others and kept within about 1.13 × goalRadius of the centre.
8. **Kinds** (`RUIN_TYPES`): starts are Industrial; the central site is Metropolitan; others follow the ground:
   coast ≥ 4 → Coastal, river ≥ 2 → Industrial, hills ≥ 5 → Military, rare seeded noise → Research, otherwise
   Provincial Town. A sketch's `ruins` option overrides this.
9. **gradeSites:** flattens each ruin to the median ground of its 3.7 wu core (clamped .045-.24), sets the core to
   PLAINS, and blends out to 5.6 wu.
10. **Outposts:** count = min(28, round((2·starts + 3) × density)). Outpost i stands near main site
    `i mod sites`, 3.6-10 × spread from it (target 5 × spread, spread = gap / 6.2), and clear of other sites.
    The first `starts` outposts are energy; the rest cycle supply, radar, repair, defense, energy.
11. **Corridors:** a spanning tree from the centre by nearest pairs (`nav.strategic` on heavy-vehicle ground, via
    `hubRoute`), plus a second link from each site to its second-nearest neighbour when that is within
    24 × gap / 6.2 wu. The corridors are planned but **not paved** (ROADS_AND_CLAIMS.md).
12. **compactBattlefield** (procedural maps only, not sketches): land more than 7.5 wu outside the convex hull of
    the sites and corridors is lowered into a coast over 5 wu, then sea. This keeps the battlefield compact.
13. Every site becomes a ruin (`game.addRuin`).

### 3.4 After the sites
- **markDenseForest** (`DENSE_FOREST = { siteGap: 3, lane: 5, minCore: 3, rounds: 12 }`):
  - which hexes are dense: interior forest hexes only (all six neighbours forest), off roads, rivers and lakes,
    3+ hexes from any site. Every 5th row and column stays open as a footpath grid. Cores under 3 hexes are dropped;
  - symmetry: on authored maps a hex is dense only if all its symmetric images are;
  - infantry connectivity is guaranteed unchanged: pockets are opened for up to 12 rounds;
  - wire: a base64 bitset (`denseWire`) in the welcome message. Thick dense forest (builder option) uses lane 8.
- **seedMaterialCaches** (actionEconomy.js):
  - each start gets materials caches of 55 (3.2 wu out), 55 (4.4 wu) and 110 (6.1 wu);
  - each neutral main site gets 110 (2.9 wu). Industrial, Military and Farmstead ruins also get a **restocking**
    cache of 55 (3.6 wu), which refills 180 s after it is emptied;
  - collection: 5 per second per unit within .5 wu, in chunks of 5 (`CACHE_COLLECT`).
- **Energy caches** (`ENERGY_CACHES`):
  - first at 60 s, then every 70-90 s, each holding 30-50 energy;
  - at most min(6, players + 1) on the map at once;
  - placed on neutral walkable ground ≥ 7 wu from bases, ≥ 3 wu from outposts and other caches, and reachable on
    foot from a living start;
  - the builder's `power` option scales the rate and the cap. Builder `power` POIs are fixed 60-energy caches that
    restock.

## 4. Terrain classes and gameplay

### 4.1 Classes (constants.js T / TERRAIN, world.classify)

| Id | Class | world.classify rule | Ground units | Notes |
|---|---|---|---|---|
| 0 | Deep | elev < −.12 | impassable (bridges and causeways only on roads) | |
| 1 | Shallow | elev < 0, or a lake | impassable off roads | fish |
| 2 | Grass | moist .38-.53 | open | best city ground |
| 3 | Plains | moist < .38 | open | site cores are graded to plains |
| 4 | Forest | moist > .53 (`forestLevel`) | slower for vehicles; cover .25 | dense cores block infantry |
| 5 | Desert | temp > .5, moist < .27 | slightly slow | |
| 6 | Tundra | temp < .24 | slightly slow | |
| 7 | Marsh | moist > .7, elev < .08 | slow; road-only for wheeled | no city parcels |
| 8 | Hills | elev .34-.52 | passable; infantry pace × .7; cover .3 | |
| 9 | Mountain | elev .52-.74 | **impassable to every ground unit** | aircraft fly over |
| 10 | Peak | elev > .74 | impassable | |
| 11 | Lava | lava timer | impassable | volcanic events |
| 12 | Ash | volcanic soil | near open | |

### 4.2 Movement (actionNavigation.js)
Terrain cost per move class (`TERRAIN_COST`):

| Class | Grass | Plains | Forest | Desert | Tundra | Marsh | Hills | Ash |
|---|---|---|---|---|---|---|---|---|
| infantry | 1 | 1 | 1.13 | 1.16 | 1.12 | 1.60 | 1.43 | 1.14 |
| wheeled | 1.14 | 1.07 | 1.73 | 1.39 | 1.26 | ∞ | 1.63 | 1.20 |
| tracked | 1 | 1 | 1.40 | 1.15 | 1.21 | 1.89 | 1.38 | 1.11 |

- **Mountains and peaks** are walls for every ground class, road or not (`isMountain`).
- **Slope limits** (`MAX_GRADIENT`): infantry .50 (26.6°), tracked .45, wheeled .31. Steeper ground is impassable
  without a road. Below the limit, cost grows with the gradient, so routes prefer valleys and passes.
- **Hills** (HILLS_MOUNTAINS): infantry pace × .7 off roads (`HILL_PACE`).
- **Dense forest:** infantry cannot enter off a road. Vehicles can, and heavy hulls clear it to grass.
- **Rivers:**
  - every river hex can be waded by infantry (cost × 1.34);
  - vehicles cross a narrow river (flow < 94) at cost × 2.35. These hexes are the **fords** (lobby preview class `ford`);
  - a wide river (flow ≥ 94) is road-only for vehicles over the whole hex, so it needs a bridge.
- **Roads:** cost capped at .84 or .66, depending on the road grade. A road also opens water (bridge or causeway,
  1.15), marsh and steep slopes (cuttings) to vehicles.

### 4.3 Roads and bridges (ROADS_AND_CLAIMS.md, NAV_BRIDGES.md)
- At match start no roads join cities, and **no bridges, causeways or cuttings exist** on any map type. Authored
  `roads` and procedural corridors are routed only to validate reachability and shape the coast.
- Starting bases get a ring road and three 3-hex compound streets (`compoundSpokes`, `baseStreets`).
- Claiming a city plans a claim road to the owner's nearest base. Establishing the HQ (the paid step) builds it,
  bridges included.
- Players and engineers build roads by stroke (`actionEconomy.roadBuild`, `roadRouteBetween` for the AI):
  15 materials per edge, 40 per bridge edge (`ROAD_EDGE_COST`, `ROAD_BRIDGE_COST`), at most 120 segments per route
  and 24 projects per player.

### 4.4 Biomes present today
- Temperate grass, plains and forest dominate.
- Desert appears in the warm south when it is dry; tundra in the cold north and on high ground.
- Marsh lies on wet lowland, and ash around volcanoes.
- Seasons (summer, autumn, winter, spring) and tree height are client-only looks, set on builder maps
  (`defs.MAP_STYLE`).
- There is no biome control for random or authored maps yet (round 1: `gen.biome`).

### 4.5 Site kinds (actionDefinitions.js)
Main ruins (`RUIN_TYPES`, 8-parcel ring, capture 20 s):

| Key | Name | Bonus |
|---|---|---|
| town | Provincial Town | quick HQ construction |
| industrial | Industrial City | vehicle production 12% faster |
| metro | Metropolitan Ruins | HQ 15% more health |
| military | Military Installation | infantry training 12% faster |
| coastal | Coastal City | aircraft production 12% faster |
| research | Research Complex | military upgrades 12% faster |
| farm | Farmstead (builder only) | its supply cache restocks |

Outposts (`OUTPOST_TYPES`, capture 12 s):

| Key | Name | Benefit |
|---|---|---|
| supply | Materials Relay | +90 materials/min |
| energy | Abandoned Energy Plant | +30 energy/min |
| radar | Radar Station | reveals terrain and units within 10 |
| repair | Repair Station | repairs nearby units |
| defense | Defensive Position | +.27 cover to ground forces in its zone |

## 5. Map builder (sketchMaps.js + Runtime/UI/MapBuilder.cs)

### 5.1 The sketch
- **Wire:** `{ v: 1, name, size, w, h, cells, bases, gen?, pois?, owners? }`.
- **Grid:** the client paints 64 × 64 cells; the server accepts 16-128 a side and at most 40,000 run-length
  characters. The four classes are `o` ocean, `l` land, `m` mountain and `h` hills.
- **Bases:** 2-8 points, not in the sea. Painted mountain within 2.2 cells of a base becomes hills.
- **POIs:** up to 24 `[u, v, kind]` in the kinds city, supply, energy, radar, repair, defense, cache and power. They
  may not stand in the sea, and a city or outpost may not stand on a mountain.
- **Land:** at least 8% of the cells must be walkable (land or hills).
- **Owners** (MAP_BUILDER_TEAMS.md):
  - one team index per base, or −1 for neutral;
  - seating: the k-th player of team T takes T's k-th base;
  - `baseOwnersProblem` refuses a sketch when a team has fewer bases than active seats, or a base names a team the
    format lacks;
  - `sketchForTeams` renumbers teams when seats close.
- **Painting** (`paintSketchWorld`):
  - each class is blurred into a soft field, sampled per hex with a .55-cell noise warp;
  - coasts are noisy, and lowland gets swells and knolls;
  - painted hills rise to .36-.49 (always HILLS). Painted mountain is ≥ .56, an unbroken wall with peaks in its heart;
  - `flowScale` = 1 / clamp(land / 2500, 1, 5), so a broad landmass gets fewer, longer rivers;
  - sketches get no volcanoes, no rift and no `compactBattlefield`.
- **Sites on a sketch:**
  - each base takes the nearest candidate ≥ `gap` from the others;
  - a POI city takes the nearest free candidate within 1.5 gap, or is skipped;
  - auto cities, if on, add the centre (only if it is ≥ 1.5 gap from the bases), one expansion per base, then fill;
  - POI outposts take the nearest free candidate within 6 wu;
  - POI caches and power supplies become fixed restocking caches.
- **Client UI:**
  - Paint tab: brushes (Land, Sea, Hills, Mountains), sizes S/M/L/XL (1/2/4/7 cells), Place base / Remove, POI
    kinds, map size, name, Undo (Ctrl+Z), Clear, 4 local save slots;
  - Generation tab: the options below;
  - the team window sets base owners;
  - the lobby preview is drawn from the sketch and seated with `sketchMetrics` (4-neighbour land steps).

### 5.2 Generation options (`SKETCH_GEN`; validated by `parseGen`, only non-default values stored)

| Key | Range / choices | Default | Effect |
|---|---|---|---|
| forest | 0..2 | 1 | forest coverage: classify threshold `.53 + (1 − forest) × .14`; 0 = no forest |
| dense | off / normal / thick | normal | dense forest cores; thick = lane 8 (bigger groves) |
| season | summer / autumn / winter / spring | summer | tree colours (client only) |
| treeHeight | .6..1.6 | 1 | tree size (client only) |
| hillHeight | 0..1 | .5 | painted hill top .35-.47 before noise |
| hillGradient | 0..1 | .5 | ramp width: 0 long gentle climb, 1 short steep |
| ruins | mixed / city / residential / farm | mixed | kind of generated neutral ruins |
| rivers | bool | true | hydrology rivers |
| lakes | bool | true | hydrology lakes |
| cities | bool | true | generated neutral cities (off: the POI city nearest the centre becomes the metro) |
| outposts | bool | true | generated outposts |
| caches | bool | true | supply caches beside cities |
| streets | bool | true | starting bases' compound streets |
| power | 0..3 | 1 | energy cache rate and cap multiplier (0 none) |

## 6. Lobby previews, seating and the wire

- **Preview** (`actionMap.mapPreview`): a 64 × 64 grid over the world rectangle, one byte per cell (base64), using
  the class list deep, shallow, open, forest, marsh, hills, mountains, peaks, river, ford, road, bridge. A cell
  shows bridge, road, river or ford if any of its hexes has one; otherwise it shows its majority terrain.
  The preview also carries `aspect` 1.1547, starts, neutral bases (kind), outposts (kind), `startSteps` and
  `startReach`.
- **Stored previews:** `mapPreviews.js` is generated by `node tools/map-previews.mjs [--ascii] [mapId...]`. The tool
  builds each catalog map in a worker thread at seed 1. Re-run it after any catalog change.
  `mapCatalog.mapList()` puts the stored preview in the lobby listing.
- **Seating:**
  - `assignStarts` / `chooseStarts`: when the teams match the map's design, seat i takes start i;
  - otherwise every civ → start permutation is scored, and the lowest score wins:
    `4·side + 3·spread(nearest-rival steps) + 3·spread(reach) + mean ally distance − 1.5·min(nearest rival)`.
    Distances are heavy-vehicle ground steps with rivers counted as crossable (`startMetrics`, `groundField`);
    `reach` is the mean steps to the 3 nearest neutral main sites;
  - the client ports the scoring (MapPreview.cs `SeatStarts`), so the lobby shows the seats the match will use.
- **Geo wire** (`terrainGeo.js`, GEO_VERSION 2, protocol capability `geo`):
  - 6 bytes per hex, sent in 16 × 16 chunks: elevation, terrain id, water depth, flags (river, lake, soil, ruin,
    drought, ash, lava, headwater stream), deposit + flow bucket, and `flowDir + 1` (bits 3-7 of byte 5 are 0 since the cover features were removed);
  - only explored hexes are sent at sync, then only visible changes;
  - a full sync of a 232 map is at most 323 KB raw.
- **Fairness sweep:** `tools/map-fairness.mjs` (new in round 1) builds random and catalog maps in workers and reports
  validity, fairness and generation time, reading `game.mapReport` when present.

## 7. Round 1 additions (2026-12-12; verified in the final generation pass, see PROGRESS.md)

### 7.1 Procedural RTS generator (`procMaps.js`)
Random bounded maps wider than 64 hexes no longer use the 4X plate generator: `World.generate` dispatches to
`generateProcedural(world, nCivs, mapGen)`. The seats stand on a ring (radius 0.50-0.60 of the battlefield circle by
seat count) and every macro feature is painted in sector space (mirror-symmetric sectors, one per seat). Layouts
(`gen.layout`, 'auto' draws one by lobby style: pangaea, continents, archipelago, inlandSea):

| Layout | Shape |
|---|---|
| open | rolling fields, knolls, scattered woods, a low central rise |
| lanes | mountain spines between neighbouring seats with hill passes; the centre stays open |
| canyons | peak walls between seats; narrow canyon floors through them |
| highlands | central hill plateau ringed by cliffs, one ramp facing each seat; hill spurs between seats |
| rivers | central watershed dome; valleys run out between seats to the sea (fords upstream, bridges downstream) |
| lakes | lakes between neighbouring seats, tarns in the home sectors |
| islands | a home island per seat, a central isle, causeways to the centre and to each neighbour |

Every seat gets the same home uplands, flank woods, a levelled start apron and a levelled natural-expansion apron.
After painting: thermal erosion (3 passes), hydrology, a flow carve that deepens valleys, re-levelled aprons, biome
climate, hydrology again, classification. `world.layout` (anchors, expansions, lanes) is read by `buildActionMap`.

### 7.2 Layout, fairness and hints (`actionMap.js`)
- Starts go to the candidate nearest each planned anchor; `balanceStarts` then evens the nearest-rival ground steps
  (at most 4 rounds of 6 trial floods).
- Natural expansions use the planned points; the fill penalises seats whose region already holds more cities.
- Blight matches seat the co-op players in a tight ring about the centre.
- `game.mapReport` / `fairnessReport(game)`: per-seat ground steps to rivals, expansions and outposts in its region,
  open/forest/hill/cover hexes near the start; spreads, `ok`, warnings.
- `game.mapHints`: `hiveZones` (far, open, reachable ground; a catalog map's own `hiveZones` first) and `approaches`;
  on a lane map (§7.7) `lanes` (resolved by `blightLanes`, which refuses a spawn that is not beyond its gate) and the
  hive zones are the lane spawns.

### 7.3 Cover features (removed 2026-12-13)
The countryside cover layer (`world.feat`: hedgerows, dry-stone walls, boulder fields, ruined hamlets, orchards, scrub;
`mapFeatures.js`) was removed at the user's request. Map cover is now forest, hills, urban hexes, ruins of destroyed
structures, craters and trenches. Geo byte 5 keeps its layout (GEO_VERSION 2) with bits 3-7 always 0; the `features`
generation option is ignored when an older sketch or lobby still sends it.

### 7.4 New authored maps
| Id | Format | Size | Symmetry | Design |
|---|---|---|---|---|
| compass_rose | ffa8 | 192 | 4-fold, 2 seats per sector | eight realms round the Rose plateau; spur between sector pairs; border rivers with fords near the centre |
| iron_front | 4v4 | 184 | half-turn | four seats a side; two spines make north, centre and south lanes; a flank river per side |
| six_realms | ffa6 | 160 | 3-fold, 2 seats per sector | six realms round the Crownfield; spur and harbour per pair; border rivers |
| last_bastion | 2v2 (Blight) | 104 | half-turn | cliff-ringed basin with four gates, all capitals inside; `horde: true`, `hiveZones` in the wild corners; lanes (2026-12-13): west and east gates from wave 1, north and south from wave 4 |

### 7.5 New generation options (`SKETCH_GEN`)
| Key | Range | Effect |
|---|---|---|
| biome | temperate, arid, boreal, wetland, highland, autumn | moisture / temperature bias (`climateOf`), client look (`MAP_STYLE.biome`) |
| water | 0-2 | river flow scale and lake depth threshold (`waterOf`); 0 = dry |
| relief | 0-2 | lowland swells and knolls (`reliefOf`; highland adds a quarter) |
| layout | auto + the seven layouts | procedural random maps only |

Random maps take the same options as `mapGen` (server: create / lobby `map` / `options`). The map builder's Generation
tab has biome, water and relief controls; the paint tools add symmetry painting (left-right, top-bottom,
half-turn, 3-fold, 4-fold) and a fairness readout (nearest-rival land steps per base, warning above 15%).

### 7.6 Round 2 (2026-12-12)
- (Removed 2026-12-13 with the cover features: sector-symmetric cover placement, `symmetrizeLayout` in mapFeatures.js.)
- Start aprons are low domes (+.06) so the home uplands drain round the city; canyon passes widen to 5 units on maps of
  6+ seats; `balanceStarts` runs up to 8 rounds of 16 trial floods.
- City cap 24 → 34 (40 names), outpost cap 28 → 34: 6-8 player random maps carry 29-34 cities and 27-34 outposts.
- Authored rivers carve two-hex valley shoulders below the mountains (natural valleys; previews regenerated).

### 7.7 Blight lane maps (2026-12-13, blight maps agent)
Co-op defence maps for the Blight's Holdout and Survival (and Purge): `horde: true, hordeOnly: true, symmetry: 1` (drawn
once: every seat is on one side, so there is no rival to be fair to), 4 starts seated together, size 112 (lobby format
ffa4: the format picks the squad, 1v1 solo to ffa4 four players). A `hordeOnly` map is always a Blight match (matches.js,
actionGame.js). Authoring: `O112(x, z)` (world units east and south of the centre); `lanes` (docs/blight/DESIGN.md §8).
Where a wall meets the coast, a sea bay closes it (the coast lowers cliffs within 4-6 hexes of the edge into a shore
path); bays go **after** the ridges in `ops` (a ridge raises what an earlier op lowered).

| Id | Lanes (opens on wave) | Design |
|---|---|---|
| hollow_vale | North Pass (1), South Pass (3) | a valley walled sea to sea; each pass a 20-unit cliff corridor; gun hills inside both mouths; the valley stream (two fords) runs below the southern starts, a moat before the South Pass; Westmead and Eastforge on the valley floor, Highfold and Low Barrow beyond the passes |
| mill_crossing | Mill Bridge (1), Ferry Causeway (3), Stone Bridge (6) | a river town on an island between two arms of the Mere (shallow water, impassable); three narrow necks are the only ways on; hills inside each crossing; a mill race with a ford; Westmill and Eastweir on the island, Northbank and Southbank across the water |
| citadel_hill | West Road (1), Quarry Road (2), Mill Road (5) | four capitals and the Citadel on a level summit (pads .32) inside a ring of cliffs; three stepped ramps; hills either side of each ramp head; Westgate Market and Eastvale in the lowland below |
| saltcliff | King's Gate (1), Shore Road (3), Cliff Path (6) | a harbour bastion with the sea behind; a mountain wall with three gates (a corridor in the middle, a shore road between the wall and a western inlet, a cliff path in the east); the Saltburn river with a ford; Westcove and Eastcliff inside, Moorgate on the moors |

Checks: test/action-maps.test.js (build, determinism, reachability, preview, and the seal: with each gate's last stretch
blocked no spawn reaches a start on foot), test/blight-lanes.test.js (the never-behind rule in play). The lobby preview
draws each lane in red (`preview.lanes`).

