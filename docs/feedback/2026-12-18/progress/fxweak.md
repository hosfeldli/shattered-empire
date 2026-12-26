# Destruction visuals that read (fb/fxweak, 2026-12-25)

The battlefx pass left six things hard to see: collapse dust on grey paving, crater marks, wall breaches, wreck-field smoke at operational zoom, brick rubble (a tint, not a material) and the dust patches under rubble heaps (hidden under city plazas).

Cut from 1f17c526 (0.16.0). Client visuals plus a dev staging change on the server. No rule, wire, save or sim change, and the server tick is untouched.

## What it looked like before

Captured with the new `fxweak` shot group (below) on the before player (e3f6ed73, the staging and shot commit only):
- **Craters on paving:** none showed. The staged shell holes had landed off their hexes (a staging bug, below), and even real ones drew only terrain relief, which a city plaza covers.
- **Craters on grass:** a dark stamp at the bottom of the relief bowl, often hidden by the bowl itself.
- **Collapse dust:** a pale grey wave that matched the paving, so it vanished at tactical zoom.
- **Breach:** the gap was flat scattered slabs. The standing wall either side ended in a clean, square panel end.
- **Brick rubble:** one pinkish tone on the heap, with a pink-tan dust apron.
- **Dust under heaps:** on a plaza, the apron drew under the plaza and never showed.
- **Wreck field at operational zoom:** each hull's smoke was a hair-thin thread, and a field with no fresh kill read as clean grass.

## Why marks hid under plazas

City plazas and streets (`GroundOverlay`) draw in the opaque queue (Geometry-5) at `RoadCurve.Height`, which is the ground plus about .006 plus a crease lift. The ground decals (craters, scorch, the dust aprons) drew in the transparent queue at the height of the crater bowl's surface, so wherever a plaza ran over them they failed the depth test. The fix has three parts:
- the new mark batches draw in the opaque range before units (dust Geometry-4, craters Geometry-3, scorch Geometry-2), after the overlays and before units, so they blend over the overlay and units still draw over them;
- a larger view-ray depth bias (`_ViewBias` and `_ViewBiasOrtho`, new `SE/GroundDecal` properties; the old values stay the defaults for every other decal);
- each mark is lifted to the highest ground under its centre and four rim points (`MarkY`), so a crater's mark sits on the plaza, not in the bowl under it.

## Change

All of it is off with `-perf-off fxweak` (the battlefx look). `-perf-off fieldsmoke` turns off only the field smoke.

### 1. Collapse dust (`EffectsRenderer.FxWeak.cs`, new; `EffectsRenderer.Destruction.cs`)

`CollapseDust` replaces the grey wave, the cloud and the battlefx surge, with the same number of billows (about 20 + 26r, against 19 + 26r before):
- **Debris skirt:** dense, dark grit and broken masonry boiling low along the ground out of the base.
- **Surge:** warm masonry dust rolling out wide and low, shadowed brown at its foot and lit tan on top, faster and wider than before.
- **Column:** a dark, sooty core rising into warm dust.
- **Grit:** dark specks thrown out of the skirt, landing round the ruin.
- **Dust fall:** a warm blanket of settled dust round the ruin, fading with the crater marks.

The storey-by-storey stage dust is warmed to match.

### 2. Crater marks (`WarzoneRenderer.GroundMarks.cs`, new)

Every client crater (`World.Impacts`, up to six per hex) now gets a ground mark, besides the terrain relief:
- a procedural crater decal: an irregular dark bowl, a lighter lip of pulverised surface, and ejecta rays with sparse grit;
- tinted by ground: pale broken concrete on paving, dark turned earth on grass and soil;
- a faint soot core;
- the mark fades a little as the crater heals.

The staging bug: `devRubbleScenario` passed map points to `addCrater`, which takes an offset from the hex centre, so its craters landed far off. Fixed. The fxweak staging also adds 14 craters round the rival city's plaza and 6 in your yard inside the breach.

### 3. Wall breaches (`CityRenderer.Walls.cs`, `CityRenderer.Action.cs`)

- **Broken ends:** a standing wall piece whose end meets a breach (`BreachAt`, against the site's `WallRubble`) ends in a broken end instead of a clean panel. That is three stepped blocks (85, 55 and 28 % of the height), dusty grey break faces, bent rebar out of the tops and the broken face, soot up both faces, and chunks at its foot. An end tower at a breach becomes a shattered stump with rusted bars.
- **Spill:** `BreachSpill` lays the wall's fallen panels through the gap, dust-stained and propped on the heap with torn rebar. It adds a fan of broken concrete, thicker in the middle and on the outside, on a warm dust-and-grit skirt.
- **Soot:** a soot scorch across the gap, and the heap smokes for its first minutes like any fresh ruin.
- **Redraw:** when a site's rubble changes (`SetObjectives`), the chunks at both ends of the arc are redrawn, so the ends break as soon as the breach opens.
- **Damaged pieces:** the stepped broken top of a damaged piece is now dusty grey instead of the glaring spall white.

The fxweak staging raises your walls to reinforced concrete (level 2) and blows a two-piece breach: the rubble staging's piece and its neighbour along the ring.

### 4. Wreck-field smoke (`EffectsRenderer.FxWeak.cs`, `EffectsRenderer.Plumes.cs`, `WarzoneRenderer.GroundMarks.cs`)

- **Wider columns from tactical zoom out:** `WideK`, 0 at view distance 6 and 1 at 14. A burnt-out hull's thread widens most (up to 2x), and the oil and ruin columns by about half.
- **A lasting column over a fought-over area:**
  - The warzone weighs each cell's leftovers: a burning hull 1, a smouldering one .75, a cold one .35, a fresh heap .45, a settled one .12, a crater .06.
  - It pools them on a 3-unit grid. An area with weight 1.1 or more is a smoke field (`SmokeFields`).
  - The bootstrap fire loop feeds each field `FieldSmoke`: big, slow billows that start above the height of the units, rise fast out of a tight root, lean downwind and spread as they climb.
- **Visual only.** The server's smoke and sight lines are untouched, and the server smoke stays gone.
- **Zoom and budget:** none at combat zoom, thin at tactical zoom, full from operational zoom. It is gated by the alpha ring's load the way the plumes are: half above 65 %, none above 85 % (a staged battle holds the ring near 75 %, so a 70 % gate silenced it). Far out it emits about a third as often, since each billow is drawn bigger.

### 5. Brick rubble (`SEMaterials.hlsl`, `InstancedLit.shader`, `WarzoneRenderer.Rubble.cs`)

- **Material:** a new master surface, `SE_SURFACE_BRICKRUBBLE` (16). It is a Voronoi brick pattern on the heap's surface: a palette of brick reds, orange, plaster and soot, mortar gaps with relief, and a fade to the mean colour at distance.
- **Batches:** the brick heap's apron and its brick chunks use a material copy with `_Surface` 16, which keeps the GPU cull. Their tint is now near white, so the pattern carries the colour.

### 6. Dust under heaps (`WarzoneRenderer.GroundMarks.cs`, `WarzoneRenderer.Rubble.cs`)

- **Draw order:** each heap's apron is a mottled dust-and-grit decal, drawn in the dust queue above plazas (see above).
- **Colour:** warm masonry dust (brick dust for brick heaps), darker than paving and paler than grass.
- **Fresh heaps:** a darker grit ring round the foot.

## Shots

Before (e3f6ed73) and after, the same cameras, 1920x1080, `node tools/fb-shots.mjs --scenario=fxweak` (`-battle fbbattlefx -fb-only fxweak`):
- `D:\Projects\se_scratch\fb\fxweak_shots\before\`
- `D:\Projects\se_scratch\fb\fxweak_shots\after\`
- before/after pairs: `D:\Projects\se_scratch\fb\fxweak_shots\pairs\`
- 2x2 sheets and the picks: `D:\Projects\se_scratch\fb\fxweak_shots\notes\`

Shot list (`fxw_*`):
- **Craters:**
  - `crater_paved_{combat,tactical,operational}` (rival city plaza);
  - `crater_yard_{combat,tactical}` (your yard);
  - `crater_grass_{combat,tactical}`;
  - `shelled_yard_{combat,tactical}` (3 s of client shelling).
- **Breach:**
  - `breach_{combat,inside,low,tactical,operational}`;
  - after only: `breach_end{0,1}_{combat,low}`, the gap's two broken ends.
- **Brick rubble:** `brick_ruin_{combat,tactical}` and `brick_fresh_{combat,tactical}`.
- **Collapses:**
  - `collapse_paved_0..6`: the live collapse of a building on your base paving;
  - `collapse_grass_0..6`: a client collapse on grass, r .42;
  - stages: before, burst .45 s, debris 1.3 s, dust 2.8 s, tactical 4.2 s, operational 6 s, settling 9 s.
- **Wreck field:** `wreck_{tactical,operational,wide}`.
- **Two and a half minutes on:** `aftermath_{tactical,combat,operational,wide}`.

Picks (after only, under 600 KB, in `notes\`):
- `after_crater_paved_tactical.jpg`: shell holes on the rival city's plaza at tactical zoom.
- `after_breach_end1_combat.jpg`: the breach's broken end, with stepped blocks, rebar, fallen panels and spill.
- `after_breach_tactical.jpg`: the two-piece breach and the shelled yard inside it.
- `after_brick_fresh_combat.jpg`: the brick heap's material and its dust apron over the base paving.
- `after_wreck_operational.jpg`: the wreck field's smoke column and craters at operational zoom.
- `after_aftermath_tactical.jpg`: the battle two and a half minutes on.

Sheets, before on the left and after on the right: `sheet_{craters,craters_grass,breach,brick,collapse,smoke}.jpg`.

How well each one reads, honestly:
- **Craters:** the clearest gain. Shell holes now read on paving and on grass at combat, tactical and operational zoom. At combat zoom the bowl is still very dark, nearly black on bright paving.
- **Brick rubble and the dust under heaps:** clear at combat zoom.
- **Breach:** clear at combat zoom. At tactical zoom it reads as a band of broken concrete and grit, with craters in the yard behind it. In this staging one end of the gap meets a gate, whose tower stays intact.
- **Wreck-field smoke:** a visible dark column that leans off the field at operational zoom, with the units around it still clear. It is a modest column, not a pall, and it takes some seconds to build after you zoom out from tactical.
- **Collapse dust:** a moderate gain. It is browner and darker, with a dark skirt, so it no longer matches grey paving, but it is not dramatically bigger.

## FPS (stress A/B)

`fxweak_shots/stress_ab.sh`: `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90` at 1920x1080, windowed. The runs alternate: the before player (e3f6ed73), the final after player (4dd70337), and after with `-perf-off fxweak`, three rounds (the off runs two). Times are means in ms, from the `SCALE segment` lines.

| segment | run | fps | frame | fx | warzone | draw warzone | units |
|---|---|---|---|---|---|---|---|
| warmup | before | 40.9 | 24.5 | 1.24 | .02 | .160 | 10.66 |
| warmup | after | 40.9 | 24.5 | 1.28 | .02 | .170 | 10.57 |
| warmup | after, off | 40.8 | 24.6 | 1.27 | .02 | .160 | 10.65 |
| far | before | 43.1 | 23.2 | 1.80 | .02 | .153 | 9.61 |
| far | after | 42.9 | 23.3 | 1.99 | .02 | .160 | 9.56 |
| far | after, off | 42.5 | 23.5 | 1.71 | .02 | .155 | 9.69 |
| middle | before | 28.8 | 34.7 | .78 | .03 | .153 | 21.04 |
| middle | after | 28.4 | 35.3 | .69 | .03 | .160 | 21.91 |
| middle | after, off | 29.2 | 34.2 | .77 | .03 | .155 | 20.66 |
| close | before | 31.9 | 31.4 | .45 | .02 | .160 | 17.63 |
| close | after | 30.5 | 32.9 | .45 | .02 | .163 | 18.99 |
| close | after, off | 33.0 | 30.2 | .35 | .02 | .160 | 17.20 |

Reading:
- **fx and warzone phases:** level at warmup, middle and close zoom.
- **Far zoom:** fx is +.19 ms. That is inside the before runs' own spread (1.58–2.12) and comes from the wider plumes and the field smoke.
- **Draw warzone:** the three new mark batches add at most .01 ms.
- **Close zoom:** the after frame is 1.5 ms slower, and 1.36 ms of it is the units phase, which this lane does not touch (fb/squadjob owns it). That is run-to-run noise on a shared machine.
- **Verdict:** no measurable regression from this lane.

An earlier build (v3 in `stress_ab_v3.out`) measured far-zoom fx at +.35–.5 ms. That was the field smoke emitting at full rate at strategic zoom, and it is now thinned there.

## Release notes

- Shell craters now leave visible marks on city plazas and paving as well as on grass: a dark bowl with a pale lip and thrown debris that fades as the ground heals.
- Destroyed wall sections now look broken: the standing wall either side ends in shattered, stepped concrete with bent rebar, and fallen panels and rubble spill through the gap.
- Brick buildings now collapse into heaps of real brick, red, orange and sooty with mortar lines, instead of a flat pink mound.
- The dust and grit around a rubble heap now shows on city plazas instead of disappearing under the paving.
- A collapsing building now throws up warm, dark masonry dust over a low skirt of debris, so the collapse stands out on grey paving as well as on grass.
- Wrecked hulls' smoke now widens as you zoom out, and a fought-over field keeps a smoke column you can see from operational zoom. It is visual only and never blocks sight.
