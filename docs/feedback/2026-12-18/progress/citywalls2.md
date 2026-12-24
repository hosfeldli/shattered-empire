# City walls, round 2: concrete only, rubble, several gates, wall-aware pathing (fb/citywalls2, 2026-12-23)

The user: "The sandbag wall shouldn't be a thing. Only concrete and when they're destroyed they should leave some rubble.
Have there be multiple gates that friendly units can leave from." Then: "Make pathing a priority for this scenario."

Branch fb/citywalls2, from feature/unity-client b2904bae, with fb/wallpace (d8855ce8) merged in. Nothing pushed.

## Rules

**Concrete at every level.** The level system (cost, health, time) is unchanged; only the look and names changed.
- Level 1, Concrete Wall: cast panels with pilasters and a coping, end posts at each piece.
- Level 2, Reinforced Walls (Tier II): taller and thicker, with towers at the piece ends.
- Level 3, Fortress Walls (Tier III): taller again, with a crenellated parapet, crenellated towers and gatehouses (a
  lintel over the gate).
- Gates: concrete piers at every level; steel leaves from level 2.
- A piece being built or mended stands in plywood concrete forms with rebar, and the pour rises with its progress. This
  replaces the old footing.
- Damage shows on the piece itself. Under two-thirds health it is cracked. Under one-third it has chunks knocked out,
  with rebar showing and debris at its foot.

**Rubble.**
- A destroyed wall piece leaves a heap of concrete in its gap: dust, broken slabs, rubble mounds and bent rebar. The
  server keeps the spans (`site.wallRubble`) and sends them on the site wire (`wallRubble`, `wallR`).
- The heap is scenery. The gap stays open ground for every unit, as a breach was before.
- Mending a piece clears its rubble. Razing the walls (the headquarters falls) clears all of it.
- The old `walls_breach` capture had no rubble; it does now.

**Several gates.**
- Every ring has at least 4 gates, or one per 4.8 of ring length if that is more (`gateCount`). A typical ring of radius
  3.3 has 4. The road crossings are still gates.
- The extra gates are spread round the ring: each goes in the widest stretch of wall left, at the nearest bearing whose
  ground is clear (no water or cliff, and no structure within .2).
- Every gate is at least 1.4 wide (.7 either side of its middle), so a tank column and a formation fit through.
- Gates are open to the owner and allies, and shut to everyone else.

**Walls in the nav graph (server).** Walls are no longer handled by stopping a unit at the gate and re-routing it. The
router knows them.
- Each route is planned for a side: the moving unit's owner.
- A finished gate is solid ground for a hostile side, and open ground for the owner and allies. This applies in the
  obstacle test, in the escape test and in the fine corridor.
- The coarse hex graph knows the ring too. A step between two hexes that crosses a ring with no opening for that side is
  closed, in A* and in the flow fields. Openings are gaps (breaches) for everyone, and gates for the owner's side only.
- The result is cached per hex edge, once per wall version.
- Route, corridor, flow-field and failed-route caches are keyed by a side key: empty when no wall belongs to a power
  hostile to that side, otherwise a bitmask of the hostile wall owners.
  - With no hostile walls (most units, most of the time) every side shares the plain caches.
  - The number of variants is bounded by the number of players (8 at most, in free-for-all). Allies share a key.
  - The caches' existing size caps and invalidation apply unchanged.
- A goal inside a hostile ring with no opening for that side gets a route to the nearest gate from outside. A body that
  can damage buildings attacks that gate, then carries on to its goal when the gate falls. Group orders do the same per
  slot, so no group member stands idle outside the wall.
- A goal inside a breached ring routes through the breach (fb/wallpace's test, now by native routing).
- `nearestOpening(game, siteId, side, from, def)` (cityWalls.js) returns the opening that side would use:
  - a gap, or for the owner's side a gate too, as `{ a, inner, outer, kind }`;
  - for a hostile side with the ring shut, the nearest gate to batter, as `{ kind: 'shut', gate, outer }`.
- fb/wallpace's `breachMouth` is now a thin wrapper over `nearestOpening`. Its consumer-side detour in `gateRefused` is
  gone.
- `gateRefused` stays as a backstop. If a hostile body still meets a gate (an order given before the gate was finished),
  it waits up to 4 s, tries one fresh route, then attacks the gate or halts.
- How attackers path: with more gates, the gate an attacker batters is closer to its approach, so there is less walking
  round the wall. The AI's siege rules (fb/wallpace) and its cost, health and mend knobs are unchanged.

**Client.** The client draws the server's path (`wp`), so the drawn and predicted path match the server's. There is no
client pathfinder to keep in step. `UnitRenderer.FigureBlocked` already keeps soldier figures out of the wall arcs and
off rocks.

**Large rocks off the lanes** (AI match endings had dropped: armies choked on rocks between bases).
- At match start, the server finds the cheapest tank route from every start to every site and to the map's centre, then
  widens it by a hex either side. No rock goes on those hexes.
- Rocks are also kept out of:
  - hexes next to a river, so bridge and ford mouths stay clear;
  - narrow ground (5 or more impassable hexes within 2).
- Mountains are exempt from these rules; they are impassable anyway.
- Rocks keep at least .8 of open ground between them (blocking radii), so two rocks never seal a gap.
- Rock counts drop about 35 to 40 % (fortress_pass 286 to 166).

## What changed

Server (`server/sim`):
- `cityWalls.js`:
  - gate spreading, the gate count and the 1.4 gate width;
  - rubble records (`wallRubble`, `rubbleWire`), cleared by `wallBuilt` and `razeWalls`;
  - per-edge ring crossing in `wallIndex`, with openings for allies and for foes;
  - new `sideKey`, `gateBlocks`, `wallEdgeBlocked` and `nearestOpening`; `breachMouth` now wraps `nearestOpening`;
  - `wallBuilt` invalidates nav for gates too.
- `actionNavigation.js`:
  - `nav.side`, set by `route`, `coarsePath`, `fallback`, `avoidRoute` and group priming;
  - the gate test in `obstacleAt` and `escapeTileXZ`;
  - wall steps in `stepCost` and the flow fields;
  - side keys on the route, corridor, flow and failed-route caches;
  - fallback reason `walls` for a goal in a shut hostile ring;
  - corridor hit and miss counters in `navStats`.
- `actionOrders.js`:
  - `unitMotion` sets the side per unit;
  - `routeSlot` and `assignPick` handle group slots inside a shut ring;
  - `startOrder` handles the `walls` fallback;
  - `gateRefused` is rewritten as the backstop above, and wallpace's detour is removed.
- `actionGame.js`: a lost wall piece records its rubble; the site wire carries `wallRubble` and `wallR` (new fields,
  at the end).
- `staticObstacles.js`: `laneMask`, the river, narrow and spacing rules (`ROCK_GAP`, `ROCK_NARROW`).
- `baseMenuDefs.js`: level names Concrete Wall, Reinforced Walls, Fortress Walls (numbers untouched).
- `devWallsScenario.js`: new capture stagings `fbwallsdamage`, `fbwallsforms` and `fbwallsexit`; the reply lists every
  gate.

Client (`unity/Assets/ShatteredEmpires`):
- `CityRenderer.Walls.cs`: rewritten. It draws concrete at three heights, the forms, cracks and chunks, towers,
  gatehouses, gates and the rubble heaps.
- `Messages.cs` / `ProtocolDecoder.cs`: `ObjectiveSite.WallRubble`, `WallR`.
- `CityRenderer.Action.cs` and `CityRenderer.BaseCache.cs`: the rubble is part of the base's redraw key.
- `CityRenderer.UpgradeVisuals.cs`: `BasePerimeter` draws the rubble.
- `Hud.Base.cs`: the level names.
- `GameBootstrap.FeedbackShots.cs`, group `walls`: a low shot per level, damage, forms, exits and the breach close, low
  and tactical.

Tools:
- `tools/walls-path-probe.mjs` (new): the walled-base pathing probe.
- `tools/scale-bench.mjs`: `--walls` lays and finishes walls on every held base.

Release notes: the 0.14.0 walls line no longer mentions sandbags.

## Numbers

**Walled-base pathing probe** (`tools/walls-path-probe.mjs`, new).
- Setup: 6 seeds, pangaea 80. The home is Tier III with a barracks and motor works, a finished wall ring, and units
  stopped at the gate refusal before.
- Waves:
  - leave and enter: rifle squads x3, tanks x2 and armoured cars x4, in 8 directions;
  - produce: 10 of each type from the barracks and motor works with the rally outside, the rally switched halfway;
  - pass: hostiles sent to the far side of the city.
- Orders whose goal is in another region are skipped.
- Before is feature/unity-client b2904bae, after is this branch.

| | orders | arrived | halted short | time mean / p90 s | time ratio | detour mean / p90 | stuck episodes | gate queue s (per order) | tick ms |
|---|---|---|---|---|---|---|---|---|---|
| before | 1,176 | 93.5 % | 77 | 22.1 / 32.4 | 2.24 | 1.22 / 1.42 | 6 | 1,827 (1.55) | 0.181 |
| after | 1,176 | 99.7 % | 4 | 20.2 / 29.6 | 2.02 | 1.13 / 1.25 | 2 | 1,242 (1.06) | 0.165 |

Per wave (arrived):

| wave | before | after |
|---|---|---|
| leave | 99.3 % | 100 % |
| enter | 98.3 % | 99.3 % |
| produce | 100 % | 99.2 % |
| pass, hostiles round the city | 69 % | 100 % (gate queue 469 s to 32 s) |

- Before, the shorts were mostly hostile tanks and armoured cars pressed against the wall on the way round.
- After, 4 shorts remain: 2 armoured cars in the court when entering, 1 at a gate, and 1 produced tank.
- Output: `D:/Projects/se_scratch/fb/citywalls2_shots/wprobe-before.json`, `wprobe-a2.json`, `a2-short.txt`.
- After the merge with fb/aimarch (default 4 seeds, 776 orders): 100 % arrived, 0 stuck episodes, gate queue 1.1 s an
  order, detour 1.13 / 1.25 (`wprobe-a3.json`).

**AI-match path probe** (`tools/path-probe.mjs`, 9 maps x 2 seeds, 30 min, adaptive AI).

After merging feature/unity-client 7eecb43d (fb/aimarch: standPoint, groundSpot). Before is 7eecb43d, after is this
branch merged:

| | orders | arrived | halted short | stuck episodes (8 s+) | at a gate | at a wall | base court | open | tick ms / p99 |
|---|---|---|---|---|---|---|---|---|---|
| before | 67,349 | 97.0 % | 3.0 % | 192 (1,946 s held) | 25 | 18 | 43 | 101 | 2.35 / 38.6 |
| after | 64,666 | 96.9 % | 3.1 % | 167 (1,623 s held) | 7 | 3 | 65 | 86 | 1.84 / 11.2 |

- Gate and wall stuck episodes are cut from 43 to 10. aimarch measured 13 and 12 before this branch.
- Arrival is level. The shorts left are AI halts (`actionAIOps` callers), not wall stops.
- Base-court stuck episodes rose (43 to 65), as in the pre-merge pair below. They are units inside a court; which
  ones has not been traced yet. This is the next thing to look at.
- Output: `D:/Projects/se_scratch/fb/citywalls2_shots/pprobe-before3.txt` and `pprobe-after3.txt`.

Before the merge (before is d8855ce8, feature/unity-client with fb/wallpace; after is this branch before the merge):

| | orders | arrived | halted short | gave up | detour med / p90 | time ratio med / p90 | stuck episodes (8 s+) | at a gate | at a wall | base court | tick ms / p99 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| before | 68,278 | 97.2 % | 2.7 % | 0.1 % | 1.03 / 1.16 | 1.21 / 1.77 | 235 (2,362 s held) | 32 | 12 | 64 | 2.83 / 43.2 |
| after | 66,942 | 97.5 % | 2.5 % | 0.0 % | 1.03 / 1.15 | 1.21 / 1.77 | 191 (1,917 s held) | 10 | 4 | 79 | 3.10 / 33.7 |

- Stuck at gates fell from 32 to 10, and stuck at walls from 12 to 4. Total stuck time fell 19 %.
- Walled bases fell to an attack in 4 matches after, against 3 before. Matches that ended: 3 of 18 against 1 (the two
  fortress_pass games and twin_rivers 2).
- The remaining shorts are mostly AI goal picks (actionAIOps halts) on unstandable ground. That is fb/aimarch's side,
  not touched here.
- Two results got worse:
  - saltmarsh_estuary arrival dropped (96.5 to 93.8 %), all in AI-picked halts;
  - base-court stuck episodes went from 64 to 79.
- The after run shared the machine with this branch's Unity build, so its tick ms is not a clean comparison. Use the
  scale bench below for tick cost.
- Output: `D:/Projects/se_scratch/fb/citywalls2_shots/pprobe-before.txt` and `pprobe-after.txt`, each with a
  `.json` file.

**Tick cost and route cache** (`tools/scale-bench.mjs`).
- Setup: 8 civs, 8,000 units, 4,000 buildings, 60 s. Runs alternated before (b2904bae) and after.
- Plain is as the bench was. `--walls` gives every held base a finished wall ring: the walls-heavy case.
- Other lanes shared the machine, so absolute times swing. Production code is untouched, so path / production is the
  load-free ratio.

| run | step mean ms | path ms | production ms | path / production | routes | route fails | corridor hit rate |
|---|---|---|---|---|---|---|---|
| plain before 1 | 176.4 | 4.69 | 3.37 | 1.39 | 5,742 | 7 | 33.0 % |
| plain after 1 | 296.1 | 7.40 | 5.61 | 1.32 | 5,333 | 15 | 27.4 % |
| plain before 2 | 217.7 | 5.37 | 4.12 | 1.30 | 5,614 | 6 | 32.2 % |
| plain after 2 | 188.9 | 4.82 | 3.45 | 1.40 | 5,333 | 15 | 27.4 % |
| walls before 1 | 234.3 | 21.03 | 3.81 | 5.52 | 7,829 | 2,294 | 35.1 % |
| walls after 1 | 162.1 | 6.49 | 2.97 | 2.19 | 5,701 | 73 | 29.1 % |
| walls before 2 | 281.7 | 25.55 | 4.29 | 5.96 | 7,772 | 2,220 | 35.1 % |
| walls after 2 | 164.0 | 5.99 | 2.99 | 2.00 | 5,526 | 62 | 29.0 % |

- Plain: the path cost is flat (path / production 1.30 to 1.40 either way).
- Walls-heavy: the path cost is about a third of before. Before, about 2,250 routes a minute failed against the walls
  and were retried; after, about 70 do.
- The corridor cache hit rate is about 6 points lower. Corridors are now keyed by side where hostile walls exist, and
  the rocks moved.
  - Total corridor lookups also fell (plain 4,021 to 3,463; walls 5,114 to 3,892), so there is less routing to cache.
  - The path time per tick is flat or lower, not higher.
- Side-key variants: one per distinct pattern of hostile wall owners. In the 8-player free-for-all bench that is at most
  8, one per civ; in two teams it is 2. Allied sides share one.
- Output: `D:/Projects/se_scratch/fb/citywalls2_shots/bench-{before,after}-w{0,1}-{1,2}.txt` (the last line is the
  JSON).

**Match pacing with rocks on** (wallpace's 2-player ops set).
- Setup: twin_rivers, fortress_pass, serpentine and mirefen_gap, seeds 1 and 2, 40 min.
- Before is d8855ce8, after is this branch's server (the snapshot as of the rock change).

| | ended | match length (ended) | all 8, an unfinished one counted as 40 min |
|---|---|---|---|
| before | 3 / 8 | 31.2 min | 36.7 min |
| after | 8 / 8 | 32.0 min | 32.0 min |

- The target was about 7 of 8 ended at 34 to 35 min, as before walls. 8 of 8 now end.
- Mean length is about 2.5 min shorter than the pre-walls 34.7. The range is 27.6 to 38.1 min.
- No AI, cost, health or mend knob was changed. Walled cities now open faster to an army (the nearest gate is closer,
  and no attacker stands idle outside), which may account for some of it.
- Read with care: 8-match sets swing by about 2 endings (fb/aimarch's finding). fb/aimarch's 24-match set, with rocks
  on, ended 19 of 24 after its own AI ground fix. This set predates that merge and was not rerun on the merged tree.
- Output: `D:/Projects/se_scratch/fb/citywalls2_shots/ops/before`, `ops/after1` (`node sum.mjs <tag>` in that folder).

## Tests

Full `npm test` on the merged branch: 911 tests, 910 pass, 0 fail (log `D:/Projects/se_scratch/fb/citywalls2_shots/npm-test2.txt`). The first run, before the merge, had 7 failures. Four were tests that needed updating for native routing: a tank now reaches the gate and can bring it down within the run; a test used the wrong `obstacleAt` signature; a test routed from site centres; and `breachMouth` crashed on a shut ring for a body type with no `move`, which is now fixed in cityWalls.js. One release note was 262 characters. The AI defence-axis test failed on that match course and passes after the merge.

New in `test/city-walls-2026-12-23.test.js`:
- at least four spread gates, each 1.4 wide;
- friendly troops leave in 8 directions through their gates, and the gate is solid only for a hostile side;
- `nearestOpening` returns a gate, a shut gate or a gap;
- rubble on loss, on the wire, and cleared by mending;
- rocks keep apart and a tank routes between every pair of starts.

The raise-walls test title no longer says sandbags. wallpace's breach test passes under native routing.

## Screenshots

`D:/Projects/se_scratch/fb/citywalls2_shots/shots2/` (this branch merged, a player build,
`node tools/fb-shots.mjs --scenario=walls`):
- `walls_l1_*`, `walls_l2_*`, `walls_l3_*` (tactical, gate, close, low): the concrete wall, reinforced walls with end
  towers and steel gate leaves, and fortress walls with a parapet and crenellated gatehouse piers.
- `walls_gate_hostiles`: an enemy squad and tank attacking a gate.
- `walls_damage_*`: pieces at 45 % and 18 % health, cracked and with chunks out and rebar showing.
- `walls_forms_*`: two mended pieces in plywood forms with rebar, and the old rubble at their foot.
- `walls_exit_tactical_a` and `_b`, and `walls_exit_gate0_*` and `gate1_*` (close, low): rifle squads and tanks
  ordered out in six directions, leaving by four gates.
- `walls_breach` and `walls_breach_*` (close, low, tactical): the rubble of a destroyed fortress piece in its gap.
- `rocks_close`, `rocks_tactical`.

`shots1/` is the first build. Its level-3 gate had a lintel across the 1.4-wide opening that read as a bridge, so the
lintel was replaced by crenellated piers.

## Caveats

- Authored maps are not symmetric, so the rock lanes are not either. Each start gets its own lanes, so neither side is
  favoured, but the rock fields differ.
- Rubble is drawn only. Units walk over it as open ground.
- The side key splits the route caches only where hostile walls exist. A free-for-all with every base walled has up to
  8 variants.

## Release notes

- City walls are concrete at every level: a concrete wall, reinforced walls with towers at Tier II and fortress walls with gatehouses at Tier III. Pieces under construction stand in concrete forms; damaged ones crack and lose chunks.
- Destroyed wall sections leave concrete rubble in the breach, which troops can cross. Mending the wall clears it.
- Walled cities have at least four gates spread round the wall, each wide enough for tanks. Your troops leave and enter by the nearest gate, and production heads straight out to its rally point.
- Pathing knows the walls: your units route through your gates and round hostile walls without stopping at them. Troops sent into a hostile walled city go straight to its nearest gate or breach.
- Large rocks no longer appear on the routes between bases, at bridge and ford mouths or in narrow passes, and always leave room to pass between them.
