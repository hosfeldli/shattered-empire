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
- The centre of every settlement blocks ground units.
  - While a base's headquarters stands, its own walls are what block (the headquarters stands on the centre).
  - Once the headquarters is destroyed, and on a base site never built, a disc of .55 round the site centre blocks.
  - Every other site (an energy plant, a radar station and so on) has a disc of .42 round its centre. Its capture radius,
    .91, is still reachable round the disc.
  - The disc is keyed on the site centre, not on ruin art, so a live compound and a destroyed one block the same
    ground.
  - Spawns and rally points test standable ground, which includes the discs, so nothing is placed inside one.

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
- `actionEngineers.js`: an engineer re-homed after its base fell is restamped with its new base's engineer lines, as a restore already did (an existing bug that this branch's match course exposed in the AI determinism test).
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

**Path probe.** `tools/path-probe.mjs` on stepping_stones, twin_rivers, iron_front and fortress_pass, seeds 1 and 2, 30
minutes each, adaptive AI. These are AI matches, so the AIs build perimeters and walls, and they attack walled cities.
Before is the base revision, after is this branch:

| | orders | arrived | halted short | gave up | stuck 8 s+ | detour med / p90 | time ratio med / p90 | stuck episodes (8 s+) |
|---|---|---|---|---|---|---|---|---|
| before | 32,290 | 97.9 % | 2.1 % | 0.0 % | 0.3 % | 1.02 / 1.17 | 1.16 / 1.70 | 97 (911 s held) |
| after | 32,795 | 97.8 % | 2.2 % | 0.0 % | 0.2 % | 1.02 / 1.15 | 1.17 / 1.60 | 69 (651 s held) |

- Stuck episodes went down, and "base court" stuck episodes went from 32 to 20.
- Arrival is unchanged within noise.
- Output: `D:/Projects/se_scratch/fb/citywalls_shots/probe-before.txt` and `probe-after.txt`, each with a `.json` file.

**Tick time.** `tools/scale-bench.mjs`: 8 civs, 8,000 units, 4,000 buildings, 40 s. Runs alternated between the base
(feature/unity-client bf5a9f2) and this branch:

| run | step mean ms | unitMotion ms | path ms | production ms | unitMotion / production |
|---|---|---|---|---|---|
| before 1 | 214.5 | 48.6 | 10.3 | 3.73 | 13.0 |
| after 1 | 161.8 | 37.8 | 5.9 | 2.93 | 12.9 |
| before 2 | 182.7 | 40.8 | 9.0 | 3.18 | 12.8 |
| after 2 | 324.9 | 78.1 | 10.2 | 6.40 | 12.2 |

- Other lanes' Unity builds shared the machine during these runs, so absolute times swing by up to 2x.
- Production code is untouched, so the ratio of unitMotion to production cancels the shared load. It is the same before
  and after.
- Within that noise, there is no measurable change.
- The new per-unit work is allocation-free:
  - one per-hex array scan for static discs in the obstacle test;
  - one cached-index lookup per moving ground unit for gates, and the gate test runs only inside a wall zone;
  - the shot test runs only when walls exist, and checks only the walls of cities whose wall zone holds either end of the shot.
- Output: `D:/Projects/se_scratch/fb/citywalls_shots/bench2-*.json`.

## Tests

Full `npm test` at the end: 899 tests, 898 pass, 0 fail (log `D:/Projects/se_scratch/fb/citywalls_shots/npm-test3.txt`). New file `test/city-walls-2026-12-23.test.js` (8 tests). Three existing tests were adjusted: the balance cost now counts the wall ring, and two spawn points moved off a settlement centre.

## Screenshots

`D:/Projects/se_scratch/fb/citywalls_shots/w2/`, from a player build of this branch with `node tools/fb-shots.mjs
--scenario=walls`:
- `walls_l1_tactical`, `walls_l1_gate`, `walls_l1_close`: the barrier line (jersey barriers and wire), and a gate with its
  raised boom.
- `walls_gate_hostiles`: an enemy rifle squad and tank ordered into the city, held at the gate and firing at it.
- `walls_l2_*`: sandbag walls on timber posts.
- `walls_l3_*`: concrete walls with buttress towers and a gatehouse.
- `walls_breach`: a destroyed piece leaves its gap.
- `rocks_close`, `rocks_tactical`: a server boulder, drawn where it blocks.

`w1/` is the first build. Its rock shots show no rock: the terrain job did not get the rock list then, which was fixed in w2.

## Release notes

- City walls: building a city's perimeter now lays a wall round it with gates at its roads. Hostile troops cannot pass the wall or its gates and their direct fire cannot cross it; artillery, mortars, missiles and aircraft still can.
- City walls rise in three levels from the headquarters: a barrier line, sandbag walls at Tier II and concrete walls with gatehouses at Tier III. Destroyed sections leave breaches; rebuilding the perimeter mends them.
- Troops sent into a hostile walled city attack its gate first, then carry on in once it falls; troops passing by go round the city. The AI breaches gates, shells over walls and mends its own.
- Large rocks (outcrops and big boulders) and the centre of every settlement, standing or destroyed, now block ground units. Small rocks are still scenery you walk through.
- Fixed: an engineer that moved to a new base after its own fell kept its old base's tool upgrades until the match was reloaded.
