# artaudit: world and art lane

Lane `fb/artaudit` (worktree `D:\Projects\se_scratch\fb\artaudit`). From 2026-12-23 this lane is also the world and art agent. It inherits:
- fb/ruins: ruins, settlement roads, city walls;
- fb/shoreline: open-country roads, ocean seams, cliffs, infantry shadow banding;
- fb/mapevents-polish: flood water, drop smoke.

The before baseline is `D:\Projects\se_scratch\fb\artaudit_before`, at 4b5152fe47d10d15cd69fc467143501d9d36a42b. It does not have the master-materials commit 3bea9d3; a1 and later builds do.

## Done

### 898cffe: team colour as field paint, quieter glow, bridge materials
- **Field paint.** Structures, bridges and props wear team colour as weathered field paint: `TeamPalette.FieldPaint` gives 70% chroma at .85 value. This replaces the saturated tint.
- **Glow.** The facility team glow drops from .22 to .05 emission.
- **Bridge materials.** `build_bridges.py` now tags timber as WOOD and iron as painted SHEET. Before, they read as stone. 22 bridge models were re-tagged. Only their surface bytes changed; the geometry is as committed.

### 294c718: hover and selection ring; no boulders in plazas
- **What drew the white ring.** The thick opaque white ring or disc around and under round field structures was the commander's hover overlay. `Commander.DrawBuildingHover` drew `MeshKit.Ring` at footprint scale in pale `(.86,.96,.92)` with alpha .55. In the instanced shader, alpha is emission, so the ring glowed. A second halo ring sat at +.07.
  - The screen-centre cursor in the feedback captures hovers whatever is in the middle, so it showed in close shots.
  - In play it showed whenever the mouse was over a structure.
- **The new ring.** Hover and selection on round structures now draw one `MeshKit.RingThin` in the owner's field colour, with low emission (.38 hover, .5 selected). This matches the unit rings.
- **Boulders.**
  - Terrain rocks skip tiles that carry the new `Blocked` bit 4. That bit marks tiles within reach of any objective site: settlement plazas, base compounds and pads, point sites.
  - `CityRenderer.IsRockBlocked` sets the bit through `TerrainRenderer.RockBlockedAt`, which is applied in `SetBlocked`. This keeps `CityRenderer.Slicing.cs` untouched, because the user has uncommitted edits there.
  - Trees and grass are unchanged.
- **The faceted grey "icosahedron" in research plazas is not a rock.** It is `Part.Dome` (low-poly `MeshKit.Dome`) in `ActionRuin` case "research":
  ```
  Module(c, Part.Dome, .56f, -.35f, new float3(.24f,.14f,.24f), gray, .1f, .10f)
  ```
  It is lifted .10 with nothing under it. That code belongs to the ruins work (now inherited here), and it is handled in the ruins item.

### Barbed wire removed (user: "Remove the barbed wire line")
- **Server**
  - `wire` is out of `ACTION_BUILDINGS` and listed in `REMOVED_BUILDINGS`. Saves drop it and refund 12 Materials per post on load.
  - The `wireLine` command answers "Barbed wire is no longer built."
  - The AI blight gate works and the horde reward works no longer list wire.
  - The fbart staging no longer places wire.
  - `wireWorks.js` and `wireField.js` were deleted.
- **Client**
  - Removed:
    - the build wheel entry;
    - the wire stroke tool;
    - the tool chip, preview and hover card text;
    - the icon;
    - the `wire` defense kind;
    - the staged-model key (it was the last key, so no other slot moves);
    - `CityRenderer.WireRuns.cs`;
    - the `Bld_wire_*` models and `tools/blender/build_wire.py`.
  - The horde bench "flame" scene stages three barricades in place of the wire line.
- **Kept on purpose.** These are trench and battlefield scenery, or network-format names, not the structure:
  - trench wire belts (`Fw_wire`, `Part.Wire`);
  - the base perimeter wire;
  - warzone wire belts;
  - mire `OBS_WIRE`;
  - the horde `TRANSIENT` 'wire' keys.
- **Tests**
  - New: `test/wire-removed-2026-12-23.test.js`.
  - Full `npm test`: 805 pass, 1 fail.
  - The failure is `spectator-delta-2026-11-19` ("no deltas for an old client", a timing assertion). It fails the same way on the 4b5152f baseline, so it was already failing.

### Sandbags redesigned (user: "improve sandbag designs")
- **New primitive.** `se_meshkit.Asset.sandbag` (Rec kind `sandbag` in se_buildkit) makes one filled bag:
  - a flat, spread base, bulging sides and a rounded crown (a 10-point section, every turn under the exporter's 38 degree normal split);
  - a pillow along its length: a full middle with pressed-thin ends;
  - one end folded under, the other gathered into a tied neck with a small ear;
  - `bend` curves the bag round an arc, and `mud` puts the lower faces on a `sandbag_mud` key on the burlap atlas tile.
  - About 104 triangles per bag; the LOD build is 20, with no tie.
- **Placement.** `dk_bag_run` lays running bond along any polyline. Each bag bends with the run's heading change across its own length, the bottom course is muddied, and keys vary over three tones. All of these now go through it:
  - `bag_line` / `bag_arc` / `sandbags` in build_buildings;
  - the defence bodies, the fort tower parapet and the gate chicane (both were sandbag-coloured slabs);
  - the HQ flak pit;
  - the burst bags in destroyed stages;
  - the trench kit (`Fw_bags`, `_mgnest`, `_dugout`, `_foxhole`, `_debris`).
- **Code-built scenery.** The base perimeter courses, level dressing and upgrade walls use the new `Prop_Sandbag` model (`tools/blender/build_sandbag.py`) in place of the ellipsoid.
- **Damage.** Bags are 'detail' parts, except bottom-course bags, which stay 'ground'. A blast knocks whole bags out rather than refining every bag mesh.
- **Far LOD.** `se_lod.simplify_static` keeps bag islands where bags are at least 23% of the surface (the barricade, trench bags). Otherwise its s2 lod2 lost the whole wall (12 tris). Elsewhere bags drop with the other small parts, as before.
- **Cost.** LOD0 roughly doubles on defences and rises ~60% on the HQ (barricade s0 2524 to 4384, turret 4166 to 7886, town 5524 to 9228). The `_lo` levels rise 10–45% and lod2 is unchanged except where bags are kept. Fw_bags goes 308 / 84 / 46 to 728 / 140 / 108.
- **Exports.** Every export is checked against a fresh export from HEAD's scripts. The committed Bld_ models match those, apart from vertex order and a few dozen triangles in fort and depot, so the re-export loses nothing.
- **Known residual.** Faint seam lines on some bag tops, where the burlap atlas's per-face planar projection changes axis between faces. Fixing it needs a per-part projection in the exporter.
- **Shots.** `D:\Projects\se_scratch\fb\artaudit_shots\pairs_bags` (a2 before, a4 after), and `crop_aa4.png` close up.
- **Not done.** build_bases.py (`Base_*` models, only a fallback when the staged models are missing) still has box bags.

### Country roads (from fb/shoreline's roads pass)
- **A real road network to shoot.** A fresh sandbox has almost no roads outside the base compounds; claim roads come later in a match. The new `fbroads` staging (`server/sim/devFeedbackScenario.js` `stageCountryRoads`) lays the road planner's own routes from your headquarters:
  - paved roads to the three nearest cities, with bridges where they cross a river;
  - a dirt lane to the nearest point site;
  - a paved road over the nearest river when none of those crossed one.
- **Capturing.** `node tools/fb-shots.mjs --scenario=roads --seed=N --biomes=temperate [--perf-off=roadfix] --extra="-fb-roads-reach 60"`. It runs only the roads group. `-fb-roads-reach N` widens the audit and the spot search, which default to 40.
- **What the shots showed** (seeds 3 and 11; before = `--perf-off=roadfix`, after = the shoreline fixes):
  - **Wedges.** Pale verge wedges poked through the asphalt round junctions and at hex edges.
  - **Tents.** Junction discs stood as a tent on a crest.
  - **Zig-zag.** Long country roads zig-zagged at every hex.
- **The causes:**
  - **Wedges and tents.** Every draped band (verge, carriageway, junction disc) was one quad across its width. Only its two edges sampled the ground, so each layer cut through a crown or a hollow at a different place, and the lower layer showed through. `CreaseLift` (r .2, cap .04) lifted single vertices a lot on convex ground, which made it worse.
  - **Zig-zag.** `EdgeTangent` slanted each crossing along the line through both hexes. The road still crosses every edge at its midpoint, so a diagonal run S-bends inside each hex. The centre line stays smooth (the new kink audit measures 0 degrees everywhere); the saw-tooth comes from the midpoints, not from a broken tangent.
- **The fixes:**
  - **Strips.** Country bands are now split across their width into about 6 cm strips (`CityRenderer.RoadStrip` `across`, `Across()`), and junction discs into rings. The strip index rides in the vertex alpha (16 j + n), so `GroundOverlay.shader` puts uv.x back on the whole band's 0..1 and the SERoads shading is unchanged. Town streets keep one quad.
  - **Crease lift.** `CreaseLift` now uses r .08 and cap .025.
  - **Slant off.** `RoadCurve.SlantEdges` is false by default, so crossings are square-on again.
- **Audit** (`CityRenderer.AuditCountryRoads`, which now also counts kinks over 8 degrees):

  | Seed | Before: sunk / floating | Shoreline fixes | Now |
  |---|---|---|---|
  | 3 | 208 / 1687 | 108 / 694 | 0 / 482 |
  | 11 | 0 / 1471 | 3 / 327 | 31 / 5 (max sink .014) |

  Samples per run are about 100k to 160k.
- **Not covered.** Dirt lanes: the staged lane merges into the compound street, so the `dirt` spot finder found no two-edge dirt hex. Bridges are covered by the bridges item.
- **Shots.** `D:\Projects\se_scratch\fb\artaudit_shots\roads`: `before_s*`, `after_s*`, `a7_s*` and `a8_s11`, with side-by-side sheets in `pairs\`.

### Ocean seam (user: seams on open sea)
- **Seen.** A new `ocean` group (`--scenario=ref --only=ocean`) frames the sea hex on the map's rim nearest home, at close, tactical, operational and strategic zoom and at dusk. Along the map's edge it showed:
  - a dark hexagon outline round the outermost ring;
  - slivers of white sky on the ring's outer edges.
- **Cause.** The ocean beyond the map (`TerrainRenderer` horizon quad, `WaterSurface.shader` `_Horizon`) drew before the map's water. It cut the map's hexes out with its own hex test, which sits a hair off the mesh's. In the outermost ring it drew a band inside each hex (the outline, a slightly different tone) and missed slivers at the edge.
- **Fix:**
  - The horizon's queue is now one after the map's water.
  - The outermost ring is no longer cut, so the stencil keeps the ocean out wherever the map's water drew, and it fills only what was left uncovered.
  - Deep open sea is opaque, like the ocean beyond the map, so no tone step shows where they meet.
- **Shots.** `D:\Projects\se_scratch\fb\artaudit_shots\ocean`: `a6` and `a7` before, `a8` and `a8_s11` after, and `tri_dusk.png`.

### Ruins (fb/ruins 5add166 merged as da3d108) and the faceted dome
- **Merge.** feature/unity-client was merged first (33f9b81). Its conflicts were in actionGame.js, devFeedbackScenario.js, fb-shots.mjs, FeedbackShots.cs and PerfFlags.cs, each resolved as a union of both sides. npm test after that merge: 840 passed, 0 failed. Then fb/ruins: the only conflict was notes.json. It was resolved item by item: the ruins pass-3 bullets replaced the two old ruin bullets, and the walls bullet joined the map-events block.
- **Compiled at last.** Player a9 (Mono) built with 0 errors; Terrain.shader gives only an isnan warning. EditMode: 19 passed, 1 skipped, 0 failed.
- **Dome.** MeshKit.Dome is now a smooth 8x18 ellipsoid. It was Blob, a once-subdivided octahedron of 32 flat triangles, which read as the grey icosahedron in research plazas. The same mesh also serves observatories, radar, magazine mounds and the HQ domes.
- **Captures.** D:\Projects\se_scratch\fb\ruins_shots\after3 (--scenario=ruins), with pair_*.png sheets against after2:
  - the town plaza is broken flagstone, earth, craters and a fountain or column, instead of a bright paved disc;
  - fences, yard clutter and most lamps are gone;
  - houses carry holed roofs and lone chimneys;
  - the research dome is smooth;
  - the home base at defence level 2 shows the brick wall with gate piers;
  - the lost facility leaves a ruin.
- **Left as is.** The forecourt lot aprons and kerbs (Slicing.cs) are user-protected.

### Country roads on a real map
- `--scenario=ref --only=roads` (the ordinary fbref map, seed 3; temperate, autumn and boreal) with player a9. Audit: 3 pieces, 73k samples, sunk 0, floating 0 (max .020), kinks 0. Shots: D:\Projects\se_scratch\fb\artaudit_shots\roads\real_a9.
- slope_close shows a flat deck section with dark edges where the road crosses the stream. It belongs to the bridges item, now with the units agent.

### Building quality pass, part 1: airfield, heavy weapons, motor works, depot
- **Scale** (1 unit = 25 m; door at least .09, storey .12, vehicle bay at least .18):
  - **Airfield.** The two .35 arched hangars were smaller than the parked fighter (span .35). They are now one hangar, r .26 and .27 high, with a .42 x .22 door, end buttresses, a door head, crown strips and vents. The emblem sits on a plinth on its crown. The netted store, drums and gas bottles moved clear of it. Collision is one wall (.53 x .34) inside the old pair.
  - **Heavy weapons.** The gantry was .76 wide and .40 tall, over the whole hall and above the ridge. It now spans only the bay apron: legs at x -.05 and .29, girder at .30, short rails. The hall gained a concrete cornice, a gutter, a sill band, four tall windows between the front pilasters, and a mono-pitch stores lean-to on the right flank (new collision wall .065 x .24). The right-side windows moved to one upper row.
  - **Motor works.** The office is three storeys (.36), against the hall's .37 ridge. It has floor bands, a stair tower with a glazed slot, a plinth and a door canopy.
  - **Depot.** The roller doors are .18 x .14 (they were .17 tall). The loadout bin and chute come down to the truck: chute foot .125, roof .31, legs .30.
- **Badges.** FacilityAnchors.RankBadge (it arrives with feature/unity-client) has no entries. All four use the automatic roof anchor, which follows the new roofs.
- **Previews.** D:\Projects\se_scratch\fb\artaudit_logs\bq\png (*_f.png is the front; new is on the left, HEAD on the right).

## Drifted bridge pieces (left as committed)
These committed models differ from a fresh export of `build_bridges.py` in their geometry, not only their surfaces. They were not re-exported, so that someone's hand fix is not lost:
- Steel: BridgeSteel_Fallen, BridgeSteel_Rail, BridgeSteel_Rail_D
- Stone: BridgeStone_Bay, BridgeStone_Bay_D, BridgeStone_Fallen, BridgeStone_Rail, BridgeStone_Rail_D

BridgeTimber_Rail and BridgeTimber_Rail_D had also drifted. They keep their committed geometry, with the new WOOD surfaces spliced in.

Caveat, found later during the sandbag work: the exporter does not keep vertex order from run to run. Many "drifted" Bld_ models turned out to be the same triangles in a different order. The bridge comparison was byte-level, so some of these pieces may only be re-ordered. Before re-exporting them, compare their sorted triangle sets (D:\Projects\se_scratch\fb\artaudit_logs\sortcmp.mjs).

## Taken over by the units and effects agent (2026-12-23)

fb/artaudit is merged into fb/vehicles (4c0b9a6). The conflicts were in the capture plumbing only, and both sides were kept.
- **Barbed wire** (1f62f2e):
  - The server, AI, horde rewards, client and save refund are as described above. `test/wire-removed-2026-12-23.test.js` passes.
  - No upgrade line belonged to the wire, so no line became free. Every building keeps its four lines.
  - The barricade model's own pickets and hedgehogs, and the trench and battlefield wire belts, stay.
- **Sandbags** (f856e5b): captured in the merged player (`D:\Projects\se_scratch\fb\vehicles_shots\art1`).
  - `art_field_barricade`: two courses of slumped, overlapping bags in running bond, following the barricade's curve.
  - `art_road_close`: rings of bags round the gun pits and the AA battery, calm and muddy-tan at the foot.
- **The drifted bridge pieces are only reordered.** A fresh headless export of `build_bridges.py` (scratch dir; the live Blender was not used) was compared with sortcmp against every committed Steel, Stone and Timber Rail, Bay and Fallen piece, with their LODs. Every file has the same size and the same sorted triangle set. The one exception is `BridgeTimber_Rail_D`: 4 triangles differ, by less than .01 units, which is rounding. None need re-exporting, and the "Drifted bridge pieces" section above can be read as resolved.
- **The 22 surface-kind changes** (898cffe) touch only the surface bytes. The geometry matches a fresh export.
- **Open:** there is no in-game bridge capture. Neither `--scenario=roads --seed=3` (with `-fb-roads-reach 60`) nor `--scenario=ref` found a road over water ("crossing -1"; `ref1\temperate_river_close` shows a river with no road). A bridge shot needs staging that places a bridge where the capture looks.

## Release notes (also in docs/releases/0.13.0/notes.json, "World and art")
- Structures and bridges wear their team colour as weathered field paint instead of a bright plastic tint, and their team glow is much quieter.
- Timber bridges are now wood and steel bridges painted metal, instead of looking like stone.
- Hovering or selecting a round field structure now shows a thin ring in its owner's colour, like units have, instead of a thick glowing white disc under it.
- Boulders no longer sit in town squares, city plazas, research sites, base pads or point sites.
- Barbed wire has been removed from the game: it is no longer in the build menu or the AI's build lists. Wire in an older save is cleared and its cost refunded when the save loads.
- Sandbags are real filled bags now: slumped, pillow-ended and tied, laid in a running bond that bends round curved walls, muddy at the foot. Blasts knock whole bags out. Barricades, gun pits, bunkers, forts, the headquarters and trenches all use them.
- Country roads lie on hills properly: no more pale verge wedges poking through the asphalt, no more tented junctions on a crest, and far less road hanging over or sinking into a slope. Long roads also meander gently again instead of zig-zagging at every hex.
- The seam on open sea is gone: the edge of the map no longer shows a dark hexagon outline with slivers of white sky where the map's water meets the ocean beyond it, at any zoom or time of day.
- Factories are sized to what they build: the airfield has one hangar big enough for its fighter, the heavy weapons crane no longer towers over a plain box hall (now with windows, a cornice and a lean-to), and the motor works office is three storeys.
- The supply depot's truck doors are truck-sized, and its loading chute now comes down to the truck under it.
- Domes on research ruins, observatories, radar and earth-covered magazines are smooth instead of a faceted grey gem.

## Queue
(Coordinator 2026-12-23: bridges, sandbags and barbed wire moved to the units agent, and ocean seams and cliffs to the gameplay agent. Notes were sent to both.)
1. Building quality pass, the remaining types (barracks, power plant, labs, silo, field structures). Nothing urgent was seen in the previews.
