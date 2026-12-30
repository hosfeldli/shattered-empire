# fb/bombchevron — the bomb run drawn as gradient chevrons

Branch `fb/bombchevron` (worktree `D:/Projects/se_scratch/fb/lateperf2`), base main 967c9d11. Client-only (plus a dev
capture scenario on the server).

User: "change the bombing run line to something more resembling the gradient chevrons for the tide attack lanes" (and,
standing: no coloured washes on the ground).

## Items

| # | Item | Status |
|---|------|--------|
| 1 | Why the airflight lane's attempt drew a solid orange band with stepped edges | done (diagnosis below) |
| 2 | BombRunMark redrawn as chevrons (even spacing, gradient toward release/target, soft edges, follows the ground) | done |
| 3 | Line-up, release, stick footprint (blast width) and egress kept | done |
| 4 | Instanced GroundDecal path, no per-frame allocation, no GameObjects; OffAirCtl still hides it; own -perf-off switch | done |
| 5 | Optional slow pulse along the run | done (a glint every 2.4 s; the stick brightens with the bay open) |
| 6 | Other air marks (AirAreaRing dotted rings, strike/escort lines, target ring) | not touched — asked in REQUESTS.md |
| 7 | Before/after stills close/mid/far, flat and hill, next to a Tide gate lane; sand and snow | done (see Verification) |
| 8 | Release notes | below |

### 1. Why the airflight attempt was a solid orange band with stepped edges
The Commander's overlay batches (`rings`, `routeLines`, `discs`) all draw with SE/InstancedLit (RenderResources.Instanced):
opaque, untextured, and the instance colour's alpha is read as **emission**, not opacity. A lane band put into one of
those batches therefore ignores any lane texture (no chevrons, no soft sides) and the strike colour's alpha (.85) turns
into glow: a solid, glowing orange slab. The stepped edges: the band was a few long flat slabs (InstanceData.TRS, a yaw
only), each at the ground height under its own centre, so on any slope each slab sits flat at its own height, its ends
step against the next one, the uphill side sinks into the hill and the downhill side floats (aircombat_bomb_stick.png in
airflight_shots/bomb_after shows exactly that). Even through the decal shader, one long quad carrying the whole lane
texture would have smeared the chevrons (texture stretched over the run) and still sat flat at one height.
Reproduced in this lane's build with a temporary path (six flat slabs, .8 / 1.56 wide, into `routeLines` at their
centres' heights; removed before commit): the same opaque glowing orange slabs, stepped and separating on the hill —
`D:/Projects/se_scratch/fb/bombchevron_shots/composites/diag_repro.jpg` (the airflight attempt beside the repro).

### 2–5. The new run (Session/Commander.AirWing.cs BombRunMark / RunTiles / BombLanes / RunLaneTexture)
- One instanced batch on **SE/GroundDecal** (the Tide lanes' shader: lit like the ground, soft alpha, pulled toward the eye,
  no shadows cast), its own chevron texture (256², generated once), one chevron per tile, each with **its own gradient**: a
  crisp bright leading edge (the front, a rounded tip pointing down the run: a lip at full strength, then .45 just behind it,
  fading as a square to nothing about a third of a tile back — blending is in linear light, where a straight fade looked like
  a solid band with a blurred back), the arms
  fading toward their ends at the lane's sides (distances measured square to the edge in world proportions, so the arms'
  edge is as crisp as the tip's), and **nothing between the chevrons** — no tinted band (a first version had a faint band under the chevrons; even at 4 % opacity the orange over
  green grass read as a brown strip, so it went). The texture's mips are built to keep the strokes' coverage (each level
  leans to the brightest of the four texels under it), so from far out the chevrons stay bold strokes instead of averaging
  away into the grass.
- **One chevron per tile**, tiles evenly spaced in world units: approach lane .8 wide with chevrons .6 apart, ending exactly
  at the release point; the stick's footprint a blast wide (1.56, the server's bomb radius .78 × 2) from the release point to
  the far edge of the last bomb's blast; then 4 egress chevrons fading out.
- **Drawn under shrubs, trees and hulls**: the batch's queue is Geometry-1, right after the ground's own marks (worn tracks,
  craters, scorch) and before units (Geometry) and vegetation (AlphaTest), so whatever stands on the run is drawn over the
  paint. At the Tide lanes' queue (2460, the first version) the decal, lifted .025 and pulled toward the eye, tinted every
  shrub or hull lower than that lift. The Tide's gate lanes still do (one flat quad at the centre's height + .02, queue
  2460: low shrubs in a lane are painted amber, and on a slope the quad floats or sinks) — not changed here.
- **Gradient along the run**: the approach brightens from 6 % to 70 % toward the release point (eased), the stick is brightest at the
  release point and stays strong over the target, the egress fades from 50 % to 4 %. Peak opacity is .75 × the order
  colour's alpha (up to 1.5 × that from far out, zoom 14 → 45, where the run is small on screen), in the player's own
  air-order (strike) colour, not Tide amber/red.
- **Night**: the decal is lit like the ground, so at night the run darkened to a dull red under the pale order lines (which
  the units' moonlit lift brightens). With the atmosphere's night weight (`_SE_UnitNight.x`) the colour is lifted toward a
  pale salmon (55 % at full night) and 20 % stronger.
- **Far zoom** (zoom 14 → 45, nothing changes nearer in): the whole run 1.5 × stronger, and its faint ends come up — the
  line-up end of the approach from 6 % to 30 % (the release end 70 % → 85 %), the egress 50 % → 65 % and 4 % → 20 % — so
  from far out the run is one line of chevrons from the line-up point to past the target instead of a few stick
  chevrons on their own.
- **Follows the ground with no steps or gaps**: each tile is an affine quad (InstanceData rows) whose two ends lie on the
  run's centre line on the ground, whose cross axis tilts with the slope across the run, and which is raised by as much as the
  ground bulges over it (a crest under its middle, a corner on a side slope); neighbouring tiles share that raise at their
  common edge, so the run is one continuous sheet on hills.
- **Pulse**: a soft glint (Gaussian, ±1.1 units) runs down the whole run every 2.4 s, lifting each chevron's opacity by up to
  70 % in turn; with the bomb bay open the stick is 20 % brighter.
- Cost: ≤ ~22 instances per selected bomber, about 90 GroundHeight samples, no allocation per frame (scratch arrays), no
  GameObjects; pixels between the chevrons are clipped by the shader (alpha under .02), so only the strokes are shaded. Hidden with the rest of the air orders under `-perf-off airctl` (the batch is cleared before that early
  return). New switch `-perf-off bombchevron` draws the old dashed lines (for A/B).

### 6. Other air marks
Not restyled. REQUESTS.md: `to:coordinator from:bombchevron` — ask the user whether the dotted AirAreaRing, the
strike/escort route lines and the target ring/crosshair should get the same chevron language.

## Files
- `unity/Assets/ShatteredEmpires/Runtime/Session/Commander.AirWing.cs` — the chevron run (BombRunMark, RunTiles, BombLanes,
  RunLaneTexture, DrawBombLanes, DisposeBombLanes); the old body kept as BombRunDashes (-perf-off bombchevron).
- `Runtime/Session/Commander.Action.cs` — one line: `DrawBombLanes(images)` after `DrawAirOrders(time)`.
- `Runtime/Session/Commander.cs` — Dispose: `DisposeBombLanes()`.
- `Runtime/Core/PerfFlags.cs` (shared) — `OffBombChevron` at the end of each block (field, ParseOff, DescribeOff).
- Test: `test/bombrun-staging-2026-12-29.test.js` (the staging: flat and hill runs, never releasing, the Tide held).
- Captures: `server/sim/devBombRunScenario.js` (new; dev battle `fbbombrun`: two bombers held on their runs beside the
  Tide's gate lane for the first wave, one on the flattest ground running with the lane, one on the steepest slope on the
  lane's other side, never releasing), `server/sim/actionGame.js` (import + one stage line),
  `Runtime/App/GameBootstrap.BombRunShots.cs` (new), `Runtime/App/GameBootstrap.FeedbackShots.cs` (whitelist + dispatch line),
  `tools/fb-shots.mjs` (`--scenario=bombrun`, `--map-id=` for another Blight lane map).

## Merge notes
- PerfFlags.cs: one field, one ParseOff line, one DescribeOff term, each at the end of its block — conflicts only if another
  lane appended at the same ends (keep both).
- GameBootstrap.FeedbackShots.cs: the `fbbombrun` key on the whitelist line (after `fbairflight`) and one dispatch line
  after the airflight one.
- actionGame.js: one import after the airflight import, one `fbbombrun` line after the `fbairflight` line.
- tools/fb-shots.mjs: three lines after the airflight scenario line.
- Commander.Action.cs: one line after `DrawAirOrders(time);`. Commander.cs: Dispose's last statement.
- Commander.AirWing.cs: BombRunMark replaced (old body renamed BombRunDashes); airflight/aircombat lanes edit this file too.

## What to check in Play Mode
- Select an own bomber with a strike order: the run shows as chevrons pointing toward the target, faint far back, brightening to
  the release point, the wide stick chevrons over the target, a short fading egress; a glint runs down it every ~2.4 s.
  No tint between the chevrons.
- On a hillside: no stepped or separated pieces, nothing sinking into the slope, chevrons evenly spaced.
- Night: still readable (lifted toward a pale salmon at night, as bright as the order lines over it).
- `-perf-off bombchevron`: the old dashed run. `-perf-off airctl`: no run at all.

## Verification
All on the branch's own player (`D:/Projects/se_scratch/fb/player_bombchevron/`), staged by the dev battle `fbbombrun`
(two or three bombers held on their runs beside the Tide's gate lane, never releasing), `tools/fb-shots.mjs --scenario=bombrun`.

**Builds** (BuildScript.BuildWindows, Accelerator): seven, all 0 errors. Build 6 = b4f34f12 (275 s), build 7 = 391dedc6 (150 s),
the final code (later commits are this doc only). Build 7 changes only what is drawn from zoom 14 out, so the close, combat
and middle captures of build 6 show the final drawing; the far ones were taken again with build 7.

**Captures** (`D:/Projects/se_scratch/fb/bombchevron_shots/`; before = the same build with `-perf-off bombchevron`, the
same camera):
- Build 6 (b4f34f12): `composites_final/hv` — Hollow Vale, flat run (range .37 under it) and hill run (range .59, steepest
  .14/unit) beside the gate lane: `ba_*` before|after at close 3.2 / combat 6 / middle 14 / far 40 / along the run and night
  combat + far; `grid_hv_tide_lane_beside_bomb_run.jpg` (Tide lane beside the run: combat and far × flat and hill × day and
  night); `clip_hv_flat_combat.mp4`, `clip_hv_hill_combat.mp4`, `clip_hv_flat_far.mp4` (real game speed, 24 fps, 4.8 s)
  with `*_8fps_sheet.jpg`. `composites_final/ch` — Citadel Hill (a second place; hill run .73, steepest .19/unit, climbing a
  rock face), the same set and `grid_ch_…`. `composites_final/mc` — Mill Crossing: `grid_mill_…`, a run along the shore
  (`ba_mill_shore_*`) and `crop_mill_hill_combat_chevrons_on_sand.jpg` (chevrons over the tan gravel and sand patches).
  `composites_final/snow` — Hollow Vale in a boreal winter look (`grid_hv_…`, `ba_*`), and Citadel Hill in winter
  (`after_chsnow_final`, `ch_winter_hill_combat.jpg`, `crop_ch_winter_hill_combat_chevron_on_snow.jpg`).
  Raw frames: `after_{hv,ch,mc,snow}_final`, `before_{hv,ch,mc,snow}_final`, `after_chsnow_final`.
- Build 7 (391dedc6): `b7far_hollow_vale`, `b7far_mill_crossing` (far, flat and hill, day and night) and
  `composites_b7far/b6b7_*.jpg` (build 6 | build 7, the same camera; `*_crop.jpg` the run at 2×).
- Sand: the desert biome is retired (user, 2026-12-22), so the only sand is the shore band and the tan patches on Mill
  Crossing's hill; the chevrons read on both (the bright front clearly, the faded body less so on tan). Snow: the staging
  cannot aim a run at the client's snowfields; on Citadel Hill in winter the stick chevrons cross snow patches and read
  more strongly there than on grass.

**FPS**, in the same player, the run on screen, chevrons vs `-perf-off bombchevron` (the old dashes) alternated 12 × 2.5 s
per zoom (build 6, Hollow Vale): close 55.1 vs 52.4, combat 57.9 vs 58.8, middle 59.8 vs 58.6, far 67.1 vs 67.6 — no zoom
more than 0.9 below. Cost per selected bomber: ≤ ~22 instances in one draw, ~90 height samples, no allocation per frame.
The 8k stress A/B was not run: the stress scene has no selected bomber on a strike, so the run is never drawn there (on and
off draw the same); the PC stopped at 01:52 before it was reached, and the coordinator then closed the list.

**Tests**: the air area, 8 files (action-air, air, aircombat-2026-12-28, airctl-2026-12-28, airflight-2026-12-29,
airhimars-2026-12-20, airwing-2026-12-19, bombrun-staging-2026-12-29): 49 / 49 pass, 19.7 s, after the last server change.
The full `npm test` and `test:load` were not run (coordinator: no tests until asked).

**Still weak**
- Far zoom: the run is 0.8 to 1.56 wide against the Tide lane's 3.2, so from far out it is a thin line of small chevrons; at
  a heading across the screen (45°) each reads as a hook rather than a V. At night from far out it is pale and low in
  contrast.
- Night: lifted toward a pale salmon, so less saturated than by day (it matches the pale order lines over it).
- The decal is lit with a flat normal, so on a slope facing away from the sun it is brighter than the shaded ground (Citadel
  Hill's rock face); the Tide lanes share the shader and do the same.
- The target ring sits at the target hex's centre (as before), which can be off the run's axis.
- Tide gate lanes (not changed): drawn at queue 2460 they paint low shrubs amber, and as one flat quad at the centre's
  height + .02 they float or sink on slopes.

## Release notes

### Visuals
- A selected bomber’s run now looks like the Black Tide’s attack lanes: chevrons in your air-order colour, each a bright front fading out behind it, faint where it lines up, brightest at the release point, a blast-wide band over the target, no steps on hills.
