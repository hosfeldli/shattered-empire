# Lane blightmaps: progress (2026-12-29)

Branch `fb/blightmaps` (from main de2d58ff, after tidemass). Worktree `D:/Projects/se_scratch/fb/polishmove`.

The user (2026-12-29): "create a blight world generator that generates maps that are playable in the blight mode".

## Item 1: what made random maps bad for Blight (status: done)

Read: `horde.js` (lanes, safe spawns, hive spots), `mire.js`, `actionMap.js` (buildActionMap, mapHints, blightLanes,
compactBattlefield), `procMaps.js`, the authored lane maps (`mapCatalog.js` Hollow Vale and friends). Before this lane a
random Blight map was the PvP generator with the plan thrown away (picture: `shots/blightmaps/before/`):

1. **The plan is discarded.** `procMaps` plans a ring of rival seats with ridges, rivers and passes *between* them;
   for `horde` actionMap ignores the anchors and crams the co-op seats round the centre (`goalRadius`). The layout's
   features end up nowhere useful.
2. **The battlefield shrinks to a blob.** The site fill then packs ~20 cities round the clustered seats (4 players, 152)
   and `compactBattlefield` drowns everything more than 7.5 beyond their hull: the island is about a quarter of the map.
3. **Waves from every side.** Without lanes, `mapHints` puts 3-6 hive zones on the farthest dry ground (the coast all
   round) and the approaches are BFS parent chains over open fields: no front, open flanks, nothing to hold.
4. **Spawns too close.** The hive ring sits ~25-35 world units from the bases (the lane-map rule is 40+).
5. **No chokepoints.** Nothing a wall or turret line can hold; the Tide's routes are straight across open ground (trivial
   paths), and hives may grow wherever they find dry ground 17 from a base.
6. **Unfair per player.** Hive zones are not symmetric about the seats: some seats face two hives, some none.
7. **Resources in the wrong place.** Expansions are "half way to the centre" of a cluster that *is* the centre, so they
   sit on the open edge beside the hives instead of behind a front.

Measured with AI defenders (Veteran Survival, 2 players, 104, seeds 3/4/5; old layouts lanes/rivers/canyons): overrun on
waves 12, 15, 19.

## Item 2: the Blight world generator (status: done)

`server/sim/blightMaps.js` (plan and painting), wired into `procMaps.js` as layout `blight`, `actionMap.js` (seats,
sites, lanes) and `ActionGame` (the default).

- **Default for Blight.** A Blight match on a random map whose layout is Any (or unset) is generated with `blight`
  (`ActionGame` `blightLayoutOptions`); a host's explicit layout stands. Any other match reads `blight` as Any. Lobby:
  New Skirmish / Blight / lobby "Generation" rows have a **Blight** layout (`MainMenu.Generation.cs`).
- **The heartland.** The co-op seats stand close on a small ring about the centre (one player: in the middle), a
  mountain wall rings them, broken by **G gates** (G = players, at least 3, at most 8; the user, 2026-12-29: 2 players get 3). Each gate faces
  a seat (or, for 1-2 players, the gates are spread evenly), so every player stands the same march from a gate.
- **Gates (chokepoints).** A 4-7 hex corridor through the wall, its cheeks running ~6 out along the lane; a hill platform
  either side of its inner mouth (guns over the gate). Measured: 4-7 hexes across on every seed. Several gates, opening
  one after another, so a turret line holds one but not all.
- **Behind the front.** One expansion between each pair of gates, behind the wall (G per map), woods for cover between
  the bases and the wall, an open way from each seat to its gate; the central plaza site for 2+ players.
- **The Tide's wilds.** Outside the wall: rough ground (knolls, hills, thick woods), split into one valley per gate by
  mountain spurs on the bisectors. Down each valley a lane of open ground runs from a hive meadow near the coast (the
  spawn: waves and hives come from there) through a bend to the gate. An outlying town per valley, across the lane from
  the bend: worth taking, exposed.
- **Lanes, as on the authored lane maps.** The plan's lanes become `game.mapHints.lanes` (`plannedLanes`: spawn,
  waypoints, gate, checked open in straight legs), so `horde.js` runs it exactly like Hollow Vale: hives at the lane
  spawns, waves rising there and flowing down the lane, the next lanes chosen per wave, the Blight-aware AI holding the
  gate (`laneHold`). Lane j opens on wave `1 + round(11 j / (G-1))`: the first on wave 1, the last on wave 12, in an
  order that alternates round the ring.
- **Flow-field friendly.** No lakes (a walled basin would hold one: every hollow is filled to a dip), fewer and
  smaller streams (`flowScale` x .6; what is left drains out through the gates, wadeable fords, bridgeable for vehicles),
  the spawns' meadows are kept on the battlefield (`compactBattlefield` includes them in its hull).
- **Thematic look: corrupted wilds.** `blightWilds` (server, from the saved lane state) grades the land from clean
  inside the wall to grey and dead toward the hive meadows, patchy, never the heartland; sent once as
  `defs.BLIGHT_WILDS` (4 bits a hex, ~11 KB base64 on 152) and laid by the client under the Mire's own corruption
  (`MireCorruption.SetFloor`): grey dead ground and greyed trees (the existing `_SE_BlightTex` path, no new shader, no
  new texture, `-perf-off corruption` still turns it off). It reads as the Blight's land without hiding units (a tint, not
  a cover).
- Deterministic per seed; generation 0.4-1.9 s (no slower than the other layouts on the same map: 8 players on 208,
  world 190-320 ms against 155-313 ms for `open`).

## Item 3: the validator (status: done)

`server/sim/blightMapCheck.js` `checkBlightMap(game)` and `tools/blight-maps.mjs` (many seeds, every player count, worker
per size, `--png` overview pictures). Every check is on the ground the Tide walks (`hordeCreatures.MOVE` through the
navigation's cost), marches by a 12-neighbour chamfer (within ~3 % of the straight line in any bearing):

- every lane resolved (one per gate), every spawn reaches every start, no spawn within 40 of a start;
- lane fairness: each spawn's march to the defended centre within 15 %; seat fairness: each start's march to its
  nearest gate within 15 %;
- the wall is sealed: with every gate's corridor closed no spawn reaches a start;
- gate width 4-8 hexes; no hex inside the wall the Tide cannot reach (no cheese spot); 80 % buildable ground within 6
  hexes of every start; at least one expansion per seat inside the wall;
- reported: outlying towns, outposts, rivers, gates with a stream, gates a tank reaches without a bridge.

`test/blight-maps.test.js`: the default and the fallbacks, gates and openings, the validator on 3 seeds x 1-4
players (152), the wilds (clean starts, corrupted spawns, same after save/restore), a short match (waves rise beyond
the gates).

## Item 4: headless AI Blight matches (status: done; no Veteran tuning change)

`tools/blight-sim.mjs --layout <x>` (new): a random Blight map is now the Blight generator; `--layout lanes|rivers|...`
reproduces the old maps (what seeds 3/4/5 drew before: lanes, rivers, canyons). Veteran Survival, AI defenders, relief
wave 30. Before = the old maps, after = the Blight generator.

| run | before (wave reached / result) | after |
|---|---|---|
| 2 players, 104, seed 3 | overrun w12 (23.6 min) | overrun w19 (41.2 min) |
| 2 players, 104, seed 4 | overrun w15 (32.8 min) | overrun w15 (33.8 min) |
| 2 players, 104, seed 5 | overrun w19 (41.3 min) | overrun w21 (45.2 min) |
| 4 players, 152, seed 3 | won w30 (71 min); a seat lost on w7 | won w30 (70.9 min); seats lost w27, w29, w30 |
| 4 players, 152, seed 4 | won w30 (71 min); no seat lost | won w30 (70.9 min); seats lost w29, w30 |
| 4 players, 152, seed 5 | won w30 (72 min); seats lost w7, w12, w30 | won w30 (71.5 min); no seat lost |

- The early seat losses of the old maps (a seat on the open edge facing two hive zones, gone on wave 7 or 12) are gone:
  every seat holds into the late waves, and the pressure rises to the end (peak Tide 60-78 k, against 52-72 k).
- Kills per loss rise (4 players: 414-533 against 363-559; 2 players: 168-213 against 101-193): the gates work.
- Lanes share the waves evenly (4 players, waves per lane: 55/78/64/44, 63/71/82/58, 73/61/67/63).
- The AI burns no hives on the new maps (16/6/2 before): it holds the gates (`laneHold`) and never sorties down a
  valley. Not tuned here (AI behaviour, not the map).
- 2 players still fell on Veteran with four gates (as before, later). The user (2026-12-29): two players get three gates (see below).

## Item 5: screenshots (status: done)

- Map pictures (`tools/blight-maps.mjs --png`): before `D:/Projects/se_scratch/shots/blightmaps/before/`, after
  `D:/Projects/se_scratch/shots/blightmaps/dev/` and `dev2/`.
- In game (observe, 4 AIs; `10_overview_far`, `10b_overview_mid` plus the review's close frames):
  `shots/blightmaps/after_s3_day/`, `after_s3_night/`, `after_s4_medium/`, `after_s5_large/`, `after_s6_small/`;
  `rev2_4p_s3/` is the same map before the wilds drew (the bug below).
- Fix found on the way: the wilds were sent and decoded but drew at the tidemass after-grey's .55 strength, which the
  shader's ramp all but hid. With wilds, the after-tide grey is now scaled into the texture instead and the wilds draw at
  full strength (no change on maps without wilds).

## Verification

- Server: `test/blight-maps.test.js` 8/8; the 13 horde test files pass; full `npm test` 1063/1066. The 3 failures:
  two AI-notice tests (`ai-match-2026-12-22` styles, `ai-polish-2026-12-28` scaleNotice) fail the same on the base
  de2d58ff (notifications removed upstream); the mode-name check failed on a validator message, fixed.
  `npm run test:load`: pass (tick p95 36-52 ms).
- `tools/blight-maps.mjs`: 12 maps (3 seeds x 1/2/4/8 players) and 18 earlier (1-8 players), 0 failed after the
  fixes; generation 0.5-2.4 s.
- Unity player build: succeeded (0 errors).
- FPS (observe, 4 AIs, 152, seed 3, Ultra, 1920x1080, speed 4, 5 cycles; median of the static windows at camera
  distance 8 / 30 / 90): wilds on 97.9 / 58.8 / 82.5, `-perf-off corruption` 44.6 / 32.1 / 46.0. The runs are noisy
  (the Tide grows over the soak), but the wilds cost nothing measurable: the terrain already reads the texture.

## Decisions for the user

- 2 players on Veteran still lose (waves 15-21, later than before): two seats against four gates. Three gates for
  two players, or a later last gate, would ease it.
- The AI never burns a hive on these maps: it holds the gates. A sortie down a valley would need AI work.
- The wilds are a strong grey-brown at full strength; the after-tide grey keeps its fainter look.

## Merge notes

- `actionMap.js`: `buildActionMap` (blightPlan, the layout branch for horde, planned sites, skipped fill),
  `compactBattlefield(…, extra)`, `mapHints` (plannedLanes). `procMaps.js`: the `blight` branches (sector count = gates).
  `actionGame.js`: `blightLayoutOptions`, the `BLIGHT_WILDS` defs getter, imports. `sketchMaps.js`: the layout choice.
- `test/horde-mode.test.js`, `test/horde-packs.test.js`: their mechanics tests now pin the map they were measured on
  (`mapGen: { layout: 'open' }`, what seed 7 drew before).
- Client: `MireCorruption.cs` (floor), `GameBootstrap.BlightAtmo.cs` (reads the wilds), `GameBootstrap.Review.cs`
  (`-review-far <distance>`: two overviews from over the map centre), `MainMenu.Generation.cs` (the Blight layout).
- No protocol change (an optional defs key; older clients ignore it).

## What to check in Play Mode

- New Skirmish → Blight → a random map: the heartland wall, the gates (yellow-green floor between grey mountain), the
  hills inside each gate, the valleys and the grey wilds outside; waves come only down the lanes, one more opening
  every few waves; the AI holds the gates.
- The wilds' grey must read as dead land, not as a colour wash; units on it stay as readable as on grass.

## Release notes

### Gameplay
- Blight random maps have their own world generator: your bases share a walled heartland, the Tide comes down valleys
  from hives near the coast to its gates, and a new gate opens every few waves. Every player stands the same march from a gate.
- Each gate is a 4-7 hex pass with high ground on the inside: a turret line can hold one, but not all of them at once.
  Expansions lie behind the wall between the gates; an outlying town in every valley pays for the risk.

### Visuals
- The Tide's wilds beyond the heartland's wall are grey and dead, darkening toward the hive meadows; the heartland stays green.

### Fixes
- Blight random maps no longer cram a base on the open edge between two hive zones: no seat falls in the first waves.

### Interface
- The random map Generation options have a Blight layout (the default for Blight matches; other modes read it as Any).

## Follow-up: three gates for two players (blight3gates, 2026-12-29)

The user: "three gates for 2 players". `blightGates`: one or two seats get 3 gates (was 4 for two).

- **Seat fairness.** Snapping the planned seats to the nearest hex candidate could leave one seat two steps further
  from its gate (13 vs 11 on 104: the validator's 15 %; already 2/12 on the old four-gate rule). `actionMap` now aims
  every Blight seat at one common straight-line distance to its gate's inner mouth (the mean of the anchors' own), a
  hex off it costing twice a hex of drift. Validator sweeps (`tools/blight-maps.mjs --seeds 12`): 2 players 104 and 152,
  1 and 3 players 152: 12/12 ok each. 4 players 152: 11/12; seed 24881 fails as before (seat [13,13,13,11], was
  [13,13,13,10]): a river runs through seat 3's apron, so no candidate within 7 of its anchor. Left for the generator
  (rivers through a seat apron).
- **AI matches, Veteran Survival, 2 players, 104, seeds 3-11** (`tools/blight-sim.mjs`; runs in
  `fb/blight3gates_runs`): four gates 19/15/21/15/16/17/17/21/18 (mean 17.7), three gates 22/15/15/14/20/16/18/16/19
  (mean 17.2): every run overrun, no measurable change for the AI. All gates are open by wave 12 either way and the AI
  falls later; it still never sorties against hives (AI work). A human pair has one gate fewer to hold.
