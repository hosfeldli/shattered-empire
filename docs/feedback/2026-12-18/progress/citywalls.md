# City walls, large rocks and settlement centres (fb/citywalls, 2026-12-23)

The user: "Have the walls around the cities be tied to building up the city perimeter and actually have it block hostiles
from entering and damaging the city with direct fire, indirect and air can still damage. Have collisions on large rocks and
the center area of the settlements, destroyed or not destroyed."

## Rules

**Walls are part of the perimeter.**
- A base has no wall until its perimeter is built. The perimeter purchase (`baseDefenses`) lays the four sandbag
  positions, the two turrets and a closed ring of wall pieces round the city at once.
- The ring sits just outside the base's building ring: the client's foundation radius plus .62, clamped to 3.0 to 3.6.
  The perimeter positions were moved out to stand just beyond it.
- Each piece is a building of its own (`city_wall`, or `city_gate` where a road crosses the ring). Pieces span at most
  40 degrees. A ring with no road through it still gets two gates on opposite sides.
- The ring rises in three levels, bought from the headquarters as a project (`raiseWalls`):
  - level 1, Barrier Line: concrete barriers with wire, 700 health a piece, laid by the perimeter;
  - level 2, Sandbag Walls: Tier II base, 200 materials and 40 energy, 30 s, 1,200 health;
  - level 3, Concrete Walls: Tier III base, 320 materials and 120 energy, 40 s, 1,900 health, gatehouses.
- The wall's cost (120 materials a ring times its level) is part of the perimeter's price, and of a rebuild's share.

**Walls block hostile ground troops.**
- Wall pieces are solid for every ground unit, in the planner and in motion.
- Gates are open to their owner and allies.
- A hostile ground unit is never allowed to step into a standing gate towards the city.
  - If its goal is inside the walls and it can damage buildings, it attacks the gate, then carries on to its goal once
    the gate falls.
  - If its goal is inside and it cannot damage buildings, it halts.
  - If its goal is past the city, it is re-routed round the city's inside. If no way round is found, or a gate turns it
    back again within 20 s, it halts.
- Hostile units cannot get stuck in a wall. A new or rebuilt piece moves any unit standing in its band out to the side it
  was on.

**Walls block direct fire, not indirect fire or aircraft.**
- Hostile direct fire whose line crosses a standing wall piece is blocked. This covers rifles, machine guns, tank guns,
  anti-tank weapons and the like.
- The wall's owner and allies fire out over their own wall.
- A shot at the wall piece itself is never blocked by that piece.
- Arc weapons (artillery, mortars, rocket and missile batteries) and aircraft, firing or fired at, are not affected.
  They never use the line-of-fire test.

**Breaches.**
- A wall piece has health and can be destroyed. A destroyed piece leaves a gap (a breach): ground units walk through it
  and fire passes through it.
- The owner is told "The walls of X are breached."
- Rebuilding the perimeter mends every breach at the wall's current level. The base menu shows "Mend the walls (N
  breaches)".

**Capture is unchanged.**
- A headquarters site is never captured while its headquarters stands.
- When the headquarters falls, its walls fall with it: the ring is razed and the site becomes neutral as before.
- A new owner builds its own perimeter and wall.

**AI.**
- The AI rebuilds its perimeter when its wall is breached.
- It raises its walls a level when its base tier allows and it can afford it.
- When it attacks a walled city with no breach, its direct-fire troops attack the nearest gate (or wall piece). Its
  artillery attacks the headquarters over the wall and bombards it.
- The gate rule above means no AI unit is left pressed against a wall: it attacks the gate, is re-routed, or halts.

**Large rocks and settlement centres.**
- Large rocks block ground movement but never block sight. They are placed by the server:
  - outcrops and big boulders, mostly on hills, mountains, desert and tundra;
  - never on roads, rivers or lakes, within 4.9 of a base site or 2.1 of an outpost, or where a hex already has two
    impassable neighbours.
- The client draws them from the welcome's `world.rocks` list at the server's place and size. Small boulders and scree
  stay local scenery that units walk through.
- A road later built through a rock's hex clears that rock.
- The centre of every settlement blocks ground units: a disc of .55 round a base site (built, being built or destroyed)
  and .42 round an outpost centre.
  - The disc is keyed on the site centre, not on buildings or ruin art, so a live headquarters and a destroyed compound
    block the same ground.
  - The headquarters stands there already. Nothing else spawns there: spawns and rally points test standable ground,
    which includes these discs.

## What changed

Server (`server/sim`):
- `wallShape.js` (new): arc geometry, a leaf module.
- `staticObstacles.js` (new): rocks and centre discs, indexed per hex (allocation-free in the obstacle test).
- `cityWalls.js` (new): layout, laying, mending, raising and razing the walls; the per-version wall index; the gate
  refusal; the shot test; the breach target.
- `actionNavigation.js`: `obstacleAt` and the escape test see wall arcs and static discs; `clearShot` checks walls;
  new `avoidRoute`.
- `actionOrders.js`: gate refusal in the step test and its handler (`gateRefused`).
- `actionBases.js`: perimeter lays and mends the wall; `raiseBaseWalls`; walls project; positions moved out.
- `actionGame.js`: rocks at match start; wall pieces registered on the hexes they touch; breach notice; HQ loss razes
  walls; `raiseWalls` command; site wire `wall`, `wallBreaches`; building wire `wl`.
- `actionAIWorks.js`, `actionAIOps.js`: the AI rules above.
- `persist.js`, `worker.js`: rocks saved and sent in the welcome.
- `devWallsScenario.js` (new): capture staging.
- Definitions: `city_wall` and `city_gate` in `actionDefinitions.js`, `WALLS` in `baseMenuDefs.js`; shape keys in
  `unitShape.js`.

Client (`unity/Assets/ShatteredEmpires`):
- `CityRenderer.Walls.cs` (new): draws each piece along its arc by level. It shows the footing while the piece is being
  built and rubble sections when it is heavily damaged; a gate stands between piers.
- `BasePerimeter` no longer draws the decorative ring: no perimeter, no wall.
- `ChunkMeshJob` draws the server's rocks and no local crags or big boulders.
- `UnitRenderer.FigureBlocked` keeps soldier figures out of wall arcs and rocks.
- HUD: a "Raise walls" item; the perimeter item also mends breaches; walls are kept out of the field-build wheel.
- Protocol: `wl`, `wall`, `wallBreaches`, `world.rocks`.

## Numbers

(filled in below)

## Screenshots

(filled in below)

## Release notes

- City walls: building a city's perimeter now lays a wall round it with gates at its roads. Hostile troops cannot pass the wall or its gates and their direct fire cannot cross it; artillery, mortars, missiles and aircraft still can.
- City walls rise in three levels from the headquarters: a barrier line, sandbag walls at Tier II and concrete walls with gatehouses at Tier III. Destroyed sections leave breaches; rebuilding the perimeter mends them.
- Troops sent into a hostile walled city attack its gate first, then carry on in once it falls; troops passing by go round the city. The AI breaches gates, shells over walls and mends its own.
- Large rocks (outcrops and big boulders) and the centre of every settlement, standing or destroyed, now block ground units. Small rocks are still scenery you walk through.
