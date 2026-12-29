# Map design principles

How Shattered Empires maps should play and look. The procedural generator (`server/sim/procMaps.js`,
`actionMap.js`) follows these rules in code; map authors (`mapCatalog.js`, the map builder) follow
them by hand. Catalog of what exists: [CATALOG.md](CATALOG.md). Work log and contracts: [PROGRESS.md](PROGRESS.md).

## 1. The game the maps serve
- Hex grid; a start is a city ruin with an eight-parcel ring, plus neutral city ruins (expansions) and outposts
  (energy, supply, radar, repair, defence). Supply caches sit beside cities; energy caches appear over time.
- Movement: mountains and peaks are walls for every ground unit; hills are passable but slow infantry and give cover;
  dense forest cores stop ordinary infantry; rivers with flow of 94 or more stop vehicles until a road bridges them;
  fords and upstream reaches are wadeable. Aircraft ignore all of it.
- Scale: up to 8 players, 8,000 units and 4,000 buildings. Armies are big, so chokepoints must be wide enough to
  fight through, and every pair of seats needs at least two ground routes.

## 2. Fair starts (2 to 8 players)
- **Symmetry.** Team maps use a half-turn (team 0 west, team 1 east). Free-for-all maps use 3- or 4-fold rotation;
  6 and 8 players put two seats in each sector, and that sector is authored mirror-symmetric about its axis. Random
  maps are planned in sector space (one sector per seat, each mirror-symmetric) on a true circle, then given
  low-amplitude world-space detail so they look natural rather than stamped.
- **Measured fairness** (`fairnessReport`, contract 4): every seat's nearest rival within 10% (warning above 15%)
  in ground steps; the same number of natural expansions per seat (difference at most 1); outposts per seat within 2;
  similar open ground and cover within 9 hexes of each start.
- Seats on team maps: allies side by side, rivals on the opposite side. Fewer players than starts: `assignStarts`
  picks spread, equal starts; spare starts stay neutral cities.
- Each start has a level, dry apron (radius about 9 world units) and its own uplands behind it: a view over the base
  and cover on the back approach, never a wall that traps it.

## 3. Expansions and resource flow
- **Natural expansion**: one per seat, about 18-22 world units toward the centre, safer than anything else and the
  same distance for every seat.
- **Contested ring**: further cities between neighbours and on the bisectors; the fill balances each seat's region so
  no seat sits next to more free cities than another.
- **Centre**: the metropolis (the Operation objective) on open ground or a plateau: high value, many approaches.
- **Outposts**: an energy plant at a similar distance from every seat first; radar, defence and repair outposts at
  crossings and on the lanes, where holding them matters.
- **Risk and reward**: the richer the site, the more open its approaches. Coastal and far-flank cities pay for their
  exposure with distance from help.

## 4. Chokepoints, open fields, high ground and cover
- Every lane mixes open fields (where armour and artillery win) with cover (woods, hills, towns and ruins:
  where infantry win). Never a featureless plain from base to base, never a maze.
- Chokepoints (passes, gates, fords, causeways) are 4-8 hexes wide: narrow enough to defend, wide enough for a large
  army. Each has a bypass that is longer or more exposed.
- High ground (hills, plateaus) sees further and gives cover; it is reached by ramps, not cliffs, unless it is a
  deliberate fortress with marked gates.
- Map cover features (hedgerows, walls, boulders, hamlets; `world.feat`) were removed on 2026-12-13 at the user's request.
  Woods, hills, towns, the ruins of destroyed structures, craters and trenches are the cover.

## 5. Lanes, flanks and rush distance
- Two to three lanes between any two neighbouring seats: a direct one (shortest, most contested) and one or two flanks
  (longer, through a pass, over a ford or along a coast).
- Rush distance: start-to-nearest-rival of roughly 40-60 hexes on 1v1 maps, 45-70 on 2v2 and FFA4, up to 80 on 8-player
  maps; first contact in 3-6 minutes.
- No seat may have a "back door" route that is shorter than its front.

## 6. Natural terrain
- Relief comes from noise warped in sector space, ranges as continuous spines with passes (no lone one-hex spires:
  `massifs`), and a thermal erosion pass that softens every slope below the mountains.
- Water: hydrology fills depressions and routes flow; a flow-based carve deepens valleys where water gathers, so rivers
  lie in valleys and run to the sea or a lake. Rivers are fordable upstream and need bridges downstream.
- Coasts have bays and headlands; the battlefield ends in deep sea that meets the client's ocean.
- Forests follow moisture (wetter valleys, lee of ranges); marsh only on wet lowland.
- Roads are not pre-built (a road reaches a city only when it is claimed), but the planned corridors follow valleys,
  cross rivers at narrows and meet at city hubs; towns stand at crossings, harbours and junctions.

## 7. Variety and readability
- Biomes (`gen.biome`): temperate, arid (desert, scrub, rocks, little water), boreal (cold, tundra on the heights),
  wetland (marsh, lakes), highland (hills, walls), autumn (temperate, autumn colours).
- Layouts (`gen.layout`): open, lanes, canyons, highlands, rivers, lakes, islands. The lobby style picks among them.
- Readability: passable and impassable ground must look different at strategic zoom (mountain rock and snow against
  hills and fields); each map has landmarks (the centre plateau, the spur, the harbour) so players can call positions.

## 8. Blight (zombie) layouts
- The co-op players stand together in a defensible heartland (random maps seat them in a tight ring about the centre;
  Last Bastion walls a basin with four gates).
- Hives grow on the periphery (`game.mapHints.hiveZones`, or a catalog map's `hiveZones`), and the hordes come down a
  few readable approaches (`mapHints.approaches`) where gates, rivers and cover let players build trench lines.
- Escalation: outlying farms and outposts are worth taking but lie toward the hives.
- **Random Blight maps** (2026-12-29, `server/sim/blightMaps.js`, layout `blight`, the default for a Blight match on a random
  map): the seats in a walled heartland, G gates (players, at least 3; two players 4) of 4-7 hexes with hill platforms inside,
  one valley per gate outside (mountain spurs between them) with a lane from a hive meadow near the coast through a bend to the
  gate, an expansion behind the wall between each pair of gates and an outlying town per valley; lanes open on waves 1 to 12.
  The lanes become `mapHints.lanes`, so it plays as a lane map. `node tools/blight-maps.mjs` validates seeds (blightMapCheck.js).
- **Lane maps** (2026-12-13, CATALOG.md §7.7): a Blight co-op map may name its approaches (`lanes`: spawn, waypoints, gate,
  opening wave). Rules: the defended ground is sealed except at the gates (walls run into the sea through a bay, never to a
  bare coast); each gate is a 4-8 hex chokepoint with high ground and room for works on the inside; expansions sit inside
  the gates, riskier ones beyond them; every spawn lies beyond its gate as seen from the starts, 40+ from every start (the
  build refuses it otherwise); one lane from wave 1, more open later; 1-4 seats close together.

## 9. Scale and data
- Map size by player count: 104 for 1v1, 152 for up to 4, 208 for up to 6-8 (232 "huge" for 8 with big armies);
  authored: 1v1 72-88, 2v2 96-110, 3v3 120-136, FFA3 88-112, FFA4 96-120, FFA6 150-170, 4v4 and FFA8 176-200.
- Generation is deterministic per seed and fast (target under 1.5 s on the largest map, measured by
  `tools/map-fairness.mjs`).
- Map data stays compact: terrain geo records are 6 bytes per hex; byte 5 holds the river flow direction; dense forest is a bitset sent once.

## 10. Checklist for an authored map
1. Symmetric (half-turn, or rotation with mirror-symmetric two-seat sectors).
2. Every site reachable on foot from every start, and roadable (bridges allowed).
3. At least one river with a ford; no bridge at the start.
4. Main sites at least players + 3; outposts at least 2 per player.
5. Each seat: a natural expansion, a lane to every neighbour plus a flank, cover on its approaches, its own uplands.
6. Size within the format's range; previews regenerated (`node tools/map-previews.mjs`).
7. `tools/map-fairness.mjs --catalog-only` reports no warnings.
