# Open-country roads pass (shoreline lane, WIP at wind-down)

Lane `fb/shoreline`, 2026-12-23. Scope: open-country roads, meaning base access roads, roads between sites and dirt lanes. Roads inside settlements belong to the ruins lane. Every fix is behind one switch: `-perf-off roadfix` gives the roads as they were, so a single build shoots both before and after.

**Status:** the code is done and builds (Mono, 0 errors). Captures for seeds 3, 11 and 23 are taken; see "Shots". No tests have been run for this pass yet (see Handoff).

## What was found (from the code, and measured by the new audit)

1. **Draping (clipping and floating).**
   - Road vertices sat on `max(ground(x), ground(x ± .06))`, padded along x only.
   - On east-west slopes every road floated by slope × .06.
   - Creases running east-west were not covered at all. The road quads are about 0.1 across and the terrain triangles about 0.5, so ridge creases between quad corners poked through the road.
2. **Stair-stepping at hex boundaries.**
   - Every road crossed every hex edge square-on, at the edge midpoint.
   - So a road running between the six hex directions zig-zagged, with a bend in every hex.
3. **Hard ends at junctions.**
   - Where a lane met a wider road in a two-edge hex (a dirt track joining the paved road), the narrow half-street ended square against the wide one's side, with no mouth.
   - An edge that the hex beyond draws nothing on ended in a square cut at the hex edge.
4. **Base access roads as "beige tape".**
   - A country lane (class 1) entering a base compound was drawn as a plain asphalt-kind strip in the track's colour.
   - It had no verge, ruts or crown, and was as wide as the ring road at its start.
   - So the lane changed look abruptly at the compound portal.
5. **Dirt tracks looked flat.**
   - The verge band was lighter than the track, so the track read as a wide pale ribbon of constant width.
   - The edge fray used fine noise only, which aliases to a hard edge at range.

## Fixes

- **Draping.** `RoadCurve.CreaseLift` replaces the x-only pad. It is 0 on planar ground. Across a ridge crease it is the ground's rise over the chord through samples ±0.2 either side, in three directions, capped at 0.04. It is a function of the map point alone, so pieces, hexes and layers agree. This applies to every draped overlay, since `RoadCurve.Height` is shared.
- **Hex-edge tangents.** `RoadCurve.EdgeTangent`: between two through-hexes (two road edges, open country, no building, water, base or railway), the edge tangent is the sum of the two hexes' chords. The shared tangent makes the curve continuous. Next to a junction, a town, a bridge or a base it stays square-on. `HalfControl` and `Node` use it, so traffic and `RoadDistance` follow the same curve.
- **Junctions and ends.**
  - A two-edge hex whose roads differ in class gets a junction mouth (`ComposeStreets`).
  - A country road edge with nothing beyond gets a rounded end patch.
- **Base access roads.** `CompoundRoute.Country`: a class-1 approach keeps the lane width and is drawn in the country road bands (a verge band plus a dirt carriageway). It leaves a hub apron, which is now always drawn when an approach is a dirt lane.
- **Dirt track look** (`SERoads.hlsl`; the old look is kept behind `_SE_RoadsOld`):
  - the track's width wanders (`SER_TrackWobble`, shared by both bands);
  - the margin is darker trodden earth with grass through it;
  - the fray is broad noise at range and fine noise up close;
  - broad damp and dusty lengths along the track, with darker ruts.
- **Audit.** `CityRenderer.AuditCountryRoads` samples every carriageway quad's two triangles against `GroundHeight` and reports:
  - sunk samples (the ground more than 0.012 over the road);
  - floating samples (the road more than 0.03 over the ground);
  - one-sided edges, class steps and dead ends;
  - the worst hexes, which the shots then visit.
  It is logged as `FB-SHOTS roads audit`.

## Shots

`node tools/fb-shots.mjs --player=<exe> --out=<dir> --scenario=ref --only=roads --seed=N [--perf-off=roadfix]`. The script is `D:\Projects\se_scratch\fb\shoreline_logs\roadshots.sh`. Output is in `D:\Projects\se_scratch\fb\roads_shots\r1\{before,after}_s{3,11,23}`: seed 3 for temperate and boreal, seeds 11 and 23 for temperate. The views are:
- the audit's worst sunk, floating and hard-end spots;
- the access road, a junction (close and low), a bend, the steepest road edge;
- a dead end, a dirt lane (close, low and tactical), a bridge or ford;
- the network at tactical and operational zoom.

Audit, within 40 units of home. Floating means more than 0.03 over the ground; sunk means more than 0.012 under it.

| seed | before: floating samples (max) | after: floating samples (max) | sunk, before / after |
|---|---|---|---|
| 3 | 634 of 69,540, 0.91% (0.044) | 16, 0.02% (0.035) | 0 / 0 |
| 11 | 14 of 55,530 (0.032) | 0 (0.028) | 0 / 0 |
| 23 | 7 of 71,760 (0.036) | 4 (0.033) | 0 / 0 |

- The old x-only pad was the floating; the crease lift removes almost all of it.
- No sunk road was measured even before the fix; the overlay's view pull also hides small sinks.
- No one-sided edges or class steps were found.
- **Limitation:** the sandbox maps have almost no open-country hex roads near home. The audit found 2–3 pieces per map; the rest are base compound lanes, and the measured roads are mostly the base access road. So the junction, bend, dirt-lane and bridge views were not found (the spot finders returned -1), and the dirt-track look and the hex-edge tangent smoothing **have not been seen in a shot yet**.
- Next: stage a map with a country road network (a skirmish seed with towns, or widen the audit's reach past 40), then review the dirt-lane and bend views.

## Not covered (the brief's other items)

- **Bridges and water crossings:** not changed. Look at the `bridge_*` shots first.
- **Slope texture stretch:** the road noise is planar in world xz, so it stretches by 1/cos(slope). Not changed. A fix would pass the arc length along the road as a vertex attribute (`MeshBuilder` would need a second UV).
- **Z-fighting:** GroundOverlay already orders its layers by painter's order. None was confirmed. Check the `*_low` shots.

## Release notes

- Country roads sit properly on the ground: they no longer float on slopes or get cut by terrain creases, and roads running across the hex grid curve smoothly instead of zig-zagging at every hex edge.
- Dirt lanes look like worn tracks: a wandering edge fraying into the grass, darker ruts and damp patches, and lanes into a base stay dirt lanes instead of turning into flat beige strips. Lanes meeting a paved road now get a proper junction mouth.
