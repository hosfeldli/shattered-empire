# Lane firelook (2026-12-29): fire that looks much better, and a burning death for infantry

Worktree `D:/Projects/se_scratch/fb/polishfx`, branch `fb/firelook`, base `3bdb0285`.
User: "I'm just tired of fire and trees looking so poor, they should look much better." Plan: the FIRE items of
`research/reports/Procedural fire and RTS trees.md`. Added by the coordinator: "have a horrifying death animation for
infantry that are on fire when they die".

Every new piece has a `-perf-off` switch (PerfFlags block "fb/firelook", all of them at once with `-perf-off firelook`):
`firegrade flameflow firesmoke6 burnfront crownburn firelightmap burnstages firefar burndeath flamespread flameproc flametongue firevolume firebody firesheet fireshape firestrip firefield`.

## Items

| # | Item | Status | Files |
|---|------|--------|-------|
| 1 | Fire graded for ACES: body near LDR (≤1.2), HDR only in the additive core and only toward the root, the near-white stop only at the root, one fire brightness through the day (night exposure lift taken back off) | done | `Billboard.shader` (`SE_FireRamp`, `fireRoot`, final `emis`), `Atmosphere.cs` (`_SE_FireGrade`) |
| 2 | Motion-vector blending of the flame flipbook | done | `tools/blender/build_flame_flow.py` (pyramidal Lucas-Kanade optical flow of the existing atlas, Blender numpy, ~2 min) → `Resources/Textures/FlameFlow.png` (512×1024, 8×8 frames, rg = .5 + d/(2·0.16)); `Billboard.shader` flipbook branch; `EffectsRenderer.FlameAtlas.cs` loads it |
| 3 | Six-way lit smoke for all fire smoke on every tier, fire underglow, thin low plumes | done | `EffectsRenderer.FireSmoke6.cs` (new), call sites in `Flames.cs`, `Wildfire.cs`, `BurningMan.cs`; underglow = negative heat in `BlastFrag` |
| 4 | Wildfire burn front: organic ragged front, thin glowing ember band, charred behind, smoulder spots | done (in-shader, no RT, see decisions) | `Terrain.shader` (one block after the ember code), `GroundField.cs` (weak smoulder value in g), `SECommon.hlsl` `_SE_BurnFront` |
| 5 | Crown burn-away dissolve with a glowing rim; charred trunks with ember speckles | done | `Foliage.shader`: separate block `fb/firelook crown burn: begin … end` (two functions) + 5 marked hook lines |
| 6 | Fire light map (128² top-down splat of every fire, sampled by terrain, buildings, units, trees), freeing the fx lights | done | `EffectsRenderer.FireLightMap.cs` (new), `SECommon.hlsl` `SE_FireLight` (called in `SE_Shade`), `Foliage.shader` one line, `Lights.cs` skips the fire candidates while it is live |
| 7 | Building burn stages; vehicle fires that read | done | `EffectsRenderer.BuildingFire.cs` (new), `EffectsRenderer.VehFx.cs` (`VehicleBurn`), `GameBootstrap.cs` one line |
| 8 | Far zoom: oversized wind-blown stretched embers, heat haze checked; the forest fire's flames far out now come from the arrival field's markers (checkpoint 2b), never one per hex | done | `EffectsRenderer.FireFar.cs` (new), `Wildfire.cs` one line |
| + | Burning death for infantry | done | server `actionCombat.js` (`deathVariant`: flame weapons → `DV.BURN`), `military.js` (fire kills carry `dv: 2`); client `UnitRenderer.BurnDeath.cs` (new), `UnitRenderer.Casualties.cs` (marked hooks), `EffectsRenderer.BurningMan.cs` (new), `GameBootstrap.cs` one line |
| + | Flamethrowers spaced out, jets only from the man and along his facing (coordinator, from the user) | done | `UnitRenderer.cs` (`FlameMan`, the flamer men face their target, wands registered at the far zoom too), `GameBootstrap.Horde.cs` `Flamer()`, `CityRenderer.FlameAim.cs` (new: `TryMuzzleAsDrawn`) |
| + | Procedural flames by default (coordinator, from the user: "is there any way to use the shader implementation?") | done | `Billboard.shader` block `fb/firelook procedural flame: begin … end` (`SE_ProcFlame`), the flame branch's `procFlame` lines, the ribbon's `procFlame` block, the final `outRgb`; `EffectsRenderer.FlameAtlas.cs` (`_SE_FlameProc`); `PerfFlags` `flameproc` |
| + | Flame redesign: persistent fire bodies as volumes, 3D tongue shells, raymarched volumes for big fires, the nine changes (coordinator, from the user) | done (6 and 9 handed to buildingfire) | see below |
| + | Captures | done | `devFeedbackScenario.js` `stageFlames` (a third flame squad on an ordinary enemy squad), `GameBootstrap.FeedbackShots.cs` group `flames` (burning-death stills + frame sequence, far and night shots) |

## Scope split (2026-12-29, coordinator)

Lane **buildingfire** (worktree `polishmove`) took over building and vehicle fire (nine-change items 6 and 9: window glow,
flames out of openings, soot streaks, char spreading from the origin, the building smoke column and collapse sparks; the
vehicle hatch/deck flame and its smoke) from checkpoint `829afdf8`. After that commit this lane did not edit
`BuildingFire.cs`, `VehFx.cs` `VehicleBurn`, `Plumes.cs` `WreckBurn` (one size line before the split: see below), or
InstancedLit's building burn block. The flame API they spawn through is unchanged and written up in
`docs/agents/REQUESTS.md` (main checkout, appended): `KeepFlame(key, kind, mapRoot, radius, height, level)`,
`RequestFireVolume(...)`, `EmitFlipbook*` → shell tongues, `SE_FireHeat`.

## The flame redesign: how fire is built now

The user: the fire "still looks like flat sprites"; "fires don't die they surge and smoulder ... the same flame licks and
grows"; then the lead's nine changes from a comparison with real fire photographs. **Since checkpoint 2 (`aa80f02f`) and 2b the
forest fire is drawn differently**: its front and its torching crowns are baked flame strips (`FireStrip.shader`, a Mantaflow
line fire seen from the game's pitch) on the arrival field's markers (below); the layers here remain for smoulder, hulls and
seats, napalm and burning men, and the `-perf-off firefield` path. The layers:

* **Persistent fire bodies** (`EffectsRenderer.FireBodies.cs`, `FireBody.shader`): every burning tree, front cell,
  smouldering patch, building seat and hull is ONE long-lived flame kept alive by its fuel (`KeepFlame`, keyed per
  tree/hex/seat; heat eases up and down on sim time, a smoulder can flare back). No spawn-and-die churn.
  Each body is a **true volume**: the instanced lathe mesh only bounds a sheared ellipsoid; the fragment intersects the view
  ray with it and samples a world-fixed rising noise field at two depths along the chord. So a flame thins to nothing at
  every outline (no rim, ring or crescent), has depth and parallax when the camera orbits, and neighbouring flames merge.
  One draw for all bodies (≤1400 instances), ZTest off with the depth texture (the ray ends at the scene depth).
* **3D flame-tongue shells** (`EffectsRenderer.FlameTongues.cs`, `FlameTongue.shader/.hlsl`): every flipbook flame emit
  (napalm, the flamer's landing fire, burning men, small fires) becomes an instanced teardrop shell at close and middle zoom.
* **Raymarched volumes** (`EffectsRenderer.FireVolumes.cs`, `FireVolume.shader`): high tier only, at most 8 nearest, for
  big fires near the camera (a gutted building).
* Far out (`FireFar.cs`): with the arrival field on, the forest fire's markers carry its flames (no flame per hex); per-hex
  bodies only with `-perf-off firefield`, cards only where bodies are off.

### The nine changes (what changed for each)

1. **Tempo from size**: the puffing law `f = 1.68/√D` Hz (D the flame's width in metres, ~12 m a map unit) drives each
   body's swell and the field's rise; one large slow octave and a mid octave; fine detail only near the camera. A tree
   pulses at ~.6 Hz, a front cell ~.45 Hz. Card flames were slowed 3–5× earlier (`Billboard.shader` time ×.45, far cards
   life ×2.2).
2. **Sheets, not shapes**: the field is anchored in the world and scaled to the flame's size, so a stand reads as one
   ragged mass; the root is a solid bed on the fuel line; erosion grows with height into tongues and detached pockets.
   Wide ground bodies draw as three narrower tongues across the front.
3. **Trees burn as themselves**: a crown body rises from each burning tree's foot through its crown; the trunk stands dark
   against the flame behind it (the ray stops at it). Burnt trees: charcoal grey-black with bark detail, ash grey on the
   lit side, some rust-brown (`Foliage.shader`, `InstancedLit` vegetation char); burnt ground grey-black ash, the ember
   line only at the live front.
4. **Long-lived flames with a smoulder that can flare back**: bodies live while fed (fed again within 1.2 s), die back
   over seconds; smoulder tiles keep a small body whose level breathes slowly.
5. **Smoke from the tips**: each body emits six-way-lit smoke from its top, a grey-black column over crowns and buildings,
   grey over smoulder; it climbs fast, spreads little, and its fire underglow was cut (it browned the whole haze).
6. **Buildings** (before the split, now buildingfire's): object-space char from the fire (no vein pattern), deep orange
   window glow with slow flicker, bodies at window tops and along the roof line late, heavy smoke; see their lane.
7. **Fire light**: the light map flickers at the flame's slow rate (`SE_FireLight`: ~.6 and ~.9 Hz), warmer and stronger
   at night, falling off fast.
8. **Colour**: mostly deep saturated orange, yellow-white only in the dense core near the root, dark red edges, then smoke;
   emissive and semi-transparent (premultiplied), ACES graded.
9. **Vehicles** (now buildingfire's): the smoulder kept; a small hull body instead of the grainy cone; grey smoke.

Look development ran in a live Unity Editor on this worktree (play mode, camera parked by `script eval`, shader edits hot
reloaded, game-view captures in seconds): `D:/Projects/se_scratch/fb/firelook_shots/ed/` (v1 … v5: the shell bug found by a
debug pass, the volume fix, then the colour, smoke and ground-band passes).

### Burning death (detail)

* Cause: the server marks a flame-weapon kill (`WEAPONS[w].flame`: the flamer burst, its cone and the burn it leaves, which
  `flames.js` deals as `flamer`; flame turrets) and a fire kill (`cause === 'fire'`: wildfire, burning ground) with `dv: 2` in
  the existing kill event. No new snapshot field, no protocol change. A squad's lost men burn when a flamer hit the squad in
  the last 3.5 s (`SquadLosses`, was 1.5 s).
* Three variants by the man's seed (so a squad never dies in step): **runner** (50 %: legs run, upper body thrashes on the
  upper-body mask, a weaving line of a few steps, then he buckles to his knees and pitches forward), **flailer** (30 %: beats
  at the flames standing, then the buckle), **drop** (20 %: `die_knees`, slowed). Timing per man.
* Engulfed: `UnitRenderer.BurningBody` → `EffectsRenderer.BurningMan` every frame for bodies within the operational zoom:
  flame volumes up his height while he stands, along the body once down, licks, sparks, greasy six-way-lit smoke, a heat
  spot (ground glow + fire light map), the fire-crackle bed (`NearestFire`). Guttering from 4.5 s, a smoulder to 12 s.
* Charred: the instance colour and team gear darken to a black silhouette over 5.5 s, then the normal body fade.
* Instanced: everything is in the existing casualty ring (4096) and the shared particle rings; no GameObjects, materials or
  lights per man. Budget: 14 bodies per 0.1 s draw full volumes, the rest one; Low tier one volume and no smoke.
* Audio: the existing synthesized fire crackle (`AudioSynth.FireCrackle`) plays near a burning man. **No scream/death cry
  exists** under the licence rules; noted for later (needs a sourced or synthesized cry).

### Procedural flames (detail)

The user: "I swear the flames are just looking worse and worse, is there any way to use the shader implementation?" Every
flame tongue (wildfire, buildings, wrecks, vehicles, burning men, napalm and the flamer's landing fire: every kind-1 flame
particle, flipbook or not) is now drawn from noise in `Billboard.shader` `SE_ProcFlame` instead of the baked flipbook atlas.
The flipbook stays behind `-perf-off flameproc` (also part of `-perf-off firelook`).
* Shape: a soft gaussian column, pinched at its foot, swelling and then narrowing, bent by a turbulence field (domain
  warping: one FBM pair rising faster than the flame warps a second, finer FBM) and leaned by the wind across the view
  (`_SE_Wind` in the vertex shader) and a slow per-tongue sway.
* Erosion: the noise eats the column harder the higher it goes, so the edges tear and the top breaks into separate licks
  that rise and vanish. Cooled wisps are cut (no dark-red streaks above the fire).
* Colour: heat from the eroded density (hotter in the noise lobes and low in the core, cooling with height), mapped as a
  luminous blackbody in linear light (`1.5h, 1.5h³, h⁶`: deep red edges, orange body, a yellow-white core), tinted a little by
  the particle colour, sooty at cool tips in the alpha body. The additive core pass adds a softer copy for the glow.
* Per tongue (its seed): rise speed, grain, sway and noise offsets, so no two tongues match and nothing loops.
* The flamer stream (ribbon) is torn by the same noise and coloured by the same ramp (cooler along the jet).
* Cost: about 11 value-noise lookups per flame pixel (two FBM pairs plus one octave), no texture reads; flames are small at
  RTS zoom. FPS below.
* Iterated in four rounds against the flipbook (`firelook_shots/p1..p5`), with a JS preview of the function
  (`D:/Projects/se_scratch/fb/firelook_tmp/prev/prev.js`, not in the repo) to tune its shape. Side by side:
  `D:/Projects/se_scratch/fb/firelook_shots/procedural_vs_flipbook/` (left: main's flipbook, base 3bdb0285 build; right:
  procedural; close/middle, day/night: wildfire, building, flamer squads, flame turret, wreck).
* Verdict: close and at night the procedural tongues are clearly better: real torn flame shapes with bright cores and red
  edges, each one different, instead of the flipbook's repeating orange smudges. At the middle zoom by day they are better
  defined and livelier, a little paler than the flipbook. The flamer jets are cleaner (a torn orange stream instead of a
  blown-out white bar).

### Flamethrowers (detail)

User: "space the flame throwers out in the unit and make sure they only leave the direction the unit it facing and from the
actual unit."
* A rifle squad's 1-3 flamer men are no longer the first places of the formation (bunched at its front): `FlameMan` picks the
  first, middle and last of the squad's full strength, so they are spread across it (`-perf-off flamespread`: as before).
* Each flamer man turns to face the target (his figure facing is set toward the squad's last shot point before
  `SteerFigure`).
* Every jet starts at that man's wand (the nozzle recorded as he is drawn) and goes along his facing, as far as the target
  (capped at the flame reach). It no longer goes from the squad centre or from empty space. A man more than ~55° off his
  target holds fire while he turns, but the best-facing man always fires if nobody else can.
* Flame turrets: the jet leaves the drawn nozzle along the drawn barrel (`TryMuzzleAsDrawn`, the slewing head's current aim),
  not along the bearing to the target, so it never fires sideways while the head is still turning.
* Server: `flames.flameCone` takes the squad centre → target for damage only, which is unchanged; the client now draws the
  jets from the men. The Blight flame squads still use the squad muzzle (not in scope).

## Rework, evening of 2026-12-29: tempo, shape and the baked A/B

The user: "the fire is way too fast and very cylindrical always". Plan: `D:/Projects/se_scratch/fb/REVIEW-fire-1229.md` and
`research/reports/Fire speed and shape fixes.md` (steps 1-3; steps 4, 5, 7, 8 wait for the A/B verdict).

**Step 1 (tempo, rows 1-3 and 9), `039ec42f`.** One advection for every octave at .6 H a puff, f = 1.5/√(24 r) Hz; rise and
phase integrated on the CPU per sub-flame (`AdvanceBodies`, effects clock), so a growing fire never jumps; the field counted in
its own cells and anchored on the body's root (it used to slide with the heat-varying radius); a two-phase regenerated field
on a cycle of two puffs (at one puff the outline re-formed too fast, measured); a closed root cap and a soft root fade (no
bright flat base on raised seats); the night close shot moved into the forest block (it was empty because the fire had
burnt out). Contact sheets: `firelook_shots/sheets/step1_*.png`.

**Sheet API, `46ffb055`.** `KeepSheet(key, mapRoot, normal, width, height, level)` (facades, windows, roof edges) and
`KeepFront(key, mapRoot, tangent, radius, height, level)` (a front segment; its field is anchored in the world so neighbours
run on as one band). Both fall back to nothing with `-perf-off firesheet`. Announced in `docs/agents/REQUESTS.md`.

**Step 2 (shape, rows 4-8 and 10).** `FireBody.shader` rewritten for the shaped flame (`-perf-off fireshape`: the old column):
* a 64³ tiling noise texture (one tap an octave, normalised to sd .2) with a domain warp;
* density `d = env + (n - .5)(.6 + 1.3 h) - (.08 + .5 h²)`: solid in the bed, the noise biting deeper with height until only
  tongues are left (the first form, `n - thr + k env` with ×3 contrast, made Swiss-cheese holes in the base);
* the envelope is a teardrop round a curved spine (lean 30-45° in the wind, more for small fires; a slow roll), per instance
  its own widest point, reach and field stretch;
* a puffing wave carried up with the field: necks and bulges and a sideways kink, one a puff, so no body stands as a column;
* 3-5 sub-flames a body with log-normal heights, budget 5 near / 3 middle / 1 far; a saw-tooth top; one clump a puff budding
  from inside the top, rising, shrinking and cooling into soot (dropped at operational range, where it read as a ball);
* colour by zone with the field's streaks in it: pale yellow only low, orange through the body, dark red tips, ≤ ~1.45 for
  ACES; at night the colour is pushed back against the night grade (saturation -18, cooler white balance), which had
  turned the fire pale peach;
* the bound (1.55 R, 1.5 H) follows the spine, so no flame is cut by a straight edge;
* burning crowns scorch while their hex burns (`Foliage.shader`, one condition in the char block).

**Step 3: the A/B.** `-firecards 1|2` draws the very same bodies (places, sizes, heat, lean, puff phase) as baked cards
(`FireCards.shader`): Unity Labs' CC0 `Flame03` (1) and `Flame02-temperature` (2) sequences
(https://unity.com/blog/technology/free-vfx-image-sequences-flipbooks, CC0 1.0; downloaded only from unity3d.com into
`D:/Projects/se_scratch/dl_unitylabs_cc0_1229/`), 64 source frames 2 apart cut to a seamless loop (the last 8 cross-fade into the
frames before the start), cropped to the flame, 8×8 cells of 128×256 (r heat, a coverage), with optical flow
(`firelook_tmp/cc0/flow.js`, a port of `tools/blender/build_flame_flow.py`: no Blender could be started, the memory gate held
2/2 Unity and the open Blender's tool asked a question nobody could answer). Cards are axis-locked (turn only about the
vertical, sheared by the body's lean at .6), tilt toward the camera past ~50° of pitch, depth-tested, soft at the ground, their
flat emitter foot torn raggedly, played on the body's own puff phase at a rate measured so each set decorrelates as fast as the
volume does. Default 0: the volumes. Captures in `firelook_shots/ab/` (from the editor on `fb/firelook`, the game paused so
the same bodies burn in every clip; 15 fps real time):
* `ab_op_sidebyside_{day,night}.mp4`: operational zoom (distance 12) orbit, volumes | Flame03 | Flame02-temperature;
* `ab_cl_sidebyside_{day,night}.mp4`: combat zoom (3.2) orbit, same order; singles `ab_{op,cl}_m{0,1,2}_{day,night}.mp4`;
* `sheet8fps_m{0,1,2}_{day,night}.png`: 8 fps contact sheets (133 ms a tile) of a parked close camera;
* stills `ab_close_frame20_{day,night}.png`, `ab_op_frame60_{day,night}_crop.png`.

Frame decorrelation of the parked clips (mean abs grey difference at k source frames, as a fraction of k = 30):

| | k1 (67 ms) | k2 | k4 | k8 | k16 |
|---|---|---|---|---|---|
| volumes day / night | .22 / .21 | .39 / .37 | .61 / .60 | .83 / .83 | .95 / .96 |
| Flame03 day / night | .29 / .28 | .47 / .45 | .66 / .63 | .86 / .82 | .96 / .93 |
| Flame02-temperature day / night | .23 / .26 | .36 / .41 | .52 / .59 | .70 / .76 | .91 / .93 |

What the A/B shows, and what is still wrong (judged on the clips and sheets, against the night acceptance list):
* **Combat zoom** (`ab_cl_*`, `ab_close_frame20_*`): the volumes read as fire on its fuel: uneven leaning tongues round the
  trunks, a pale-yellow bed, orange body, dark red tips, no flat feet. The Flame03 cards read as flat sheets stuck on the trees,
  with rounded pale "cup" feet (the sim's emitter is a flat-bottomed disc, which the torn foot hides only in part). The
  Flame02-temperature cards are fat columns with a smoky fringe: they fail the "no column" rule outright.
* **Operational zoom** (`ab_op_*`): close to even. The Flame03 cards have crisper, more pointed tongue silhouettes; the volumes
  are a little softer and paler. (Before the last change the volumes' rising clump read as an orange ball out there; it is now
  dropped beyond ~6 units.)
* **Tempo**: both follow the same puff phase; by eye one tongue can be followed tile to tile on every 8 fps sheet, and the
  decorrelation is near equal (table above).
* Still wrong on both sides: the forest is a flame per tree, not one ragged front (step 4, `KeepFront`, is not in yet); thin
  orange squiggles of the ember line show on the ground at operational zoom; at combat zoom the volumes can look a little smooth
  and "painted" in their lower half; the burnt crowns are bare black trunks while they still burn (the crown burn-away runs
  ahead of the flame).
* Recommendation: keep the procedural volumes for combat and close zoom; for operational and far zoom, a purpose-made bake
  (step 5, Mantaflow: ragged foot, tree-crown and front loops, a top view) on the card path built here would beat both CC0 sets.
  The CC0 cards are not good enough to ship as they are.


## Step 4 (structure) and crowns: checkpoint, night of 2026-12-29/30

The coordinator's verdict on the A/B (`9ad1be86`): tempo accepted, close/combat silhouettes in the right direction;
procedural volumes at close and combat zoom, a purpose-made bake on the card path from operational zoom out, the CC0 cards
not shipped. Order: structure (one ragged burning edge), crowns, volume fixes, bake, far LOD, profiling, with a checkpoint
after the first two. Commits `111dc80f`, `b8c0734c`, `060e5991`, `26f371ca`.

**The front (`FrontBodies`, `-perf-off firesheet` falls back to a flame per tree).** For each edge of a burning hex that faces
a neighbour not burning, not smouldering and not ash (`HexAsh` < .3), two `KeepFront` segments just inside the edge, one in
ten left out as a gap. An edge facing trees (`TreesNear(.9)` of the neighbour centre) is the running front: tall, uneven
tongues; an edge facing bare ground is a low line. Every segment surges on its own slow cycle (.25-.6 rad/s) and about one in
eight flares up to 1.6×. All fronts share one world-anchored field, so neighbours run on as one band; a noise bed under the
tongues (two scales) keeps the line continuous and the 4th-power along-envelope closes the seams. Fronts lean outward, smoke
from their tips, and light the ground and trunks through the fire light map.

**Behind the front.** A hex with no open edge left burns only as smoulder (one low glowing patch in five hexes) under smoke;
the ground chars on the game clock (`GroundField.CharAt`, 45 s to black; it no longer runs while paused) and its ash is darker
grey-black; snags stand black.

**Crowns.** One flame a tree (a tree comes back once a batch; repeats and bare snags are skipped), seated in the leaves (root at
.2 of the height, .62-.87 tall), shown through a window of the hex's char that opens first on the side facing the fire, so the
crowns light one after another into the hex and go out once they are charred. While a crown burns it keeps its leaves,
browning then blackening (`Foliage.shader`: the burn-away waits until char .66, blackening from ch .3).

**Second staged fire.** `stageFlames` lights a second wood 7-16 hexes from home (`fb.fire2`), which runs east through mixed
forest for ~5 minutes: the first one is penned by a river and is out by ~1:30.

Checkpoint captures (editor on `fb/firelook` at `26f371ca`'s code, game paused so the fire state holds, flames moving on the
effects clock; 15 fps real time, 90 frames each), `D:/Projects/se_scratch/fb/firelook_shots/ckpt/`:
`f1_{op,cb}_{day,night}` (fire 1, 0:41-0:48), `f2_{op,cb}_{day,night}` (fire 2, 4:24-4:31), each `.mp4`, `_still.png`,
`_sheet8fps.png`.

Still wrong at the checkpoint: at combat zoom the front tongues are separate orange blobs on the grass, not a line, and some
look as if they float; crown flames are blobs; the flames are smooth and "painted" with no dark red tips; at night the flames
are salmon-orange; the ember line's orange squiggles still show at combat zoom; the burnt wood is a field of black pine
spikes; a smoke blanket greys out the burnt area at operational zoom.

## Checkpoint 2b: the arrival field (2026-12-30)

The user's verdict on the strip fire: the flames look very good, but the fire "jolts between hexes and is clearly just the
outline of the hex". The cause: two strips on every burning hex's open edges, so the line teleported a hex every 20-35 s and
the ground line, char and ash followed hexes too. Now the client draws the fire from one smooth ARRIVAL FIELD; the server's
spread stays per hex.

* **The field** (`FireField.cs`, plain C#): a sparse raster of 1/8-unit cells in 32x32 chunks. Each cell ahead of the front has
  an arrival time from a fast-marching (eikonal) step off its burnt neighbours, at a speed varied by three octaves of noise
  (fingers and bays) and by the wind (as wildfire.js: x (1 + 1.5 wind cos), floored .35), with unburnt islands where the noise
  is low; and a clock that runs at 1 in ground the server has lit, slows to 3 % where the ground is not lit and catches up
  (to 2.6x, from 6 s after the hex lit) in a hex lit long ago. "Lit" is a smooth blend, not the hex: the seven nearest hexes' lit states blended with a
  compact kernel (1 - d^2/4)^3 (it reaches 2 units, so those seven are all that touch a hex and the blend is continuous),
  read at a point warped by noise at three scales, and the front waits where it falls below a level that noise varies
  along the line at two scales (.4-.66, about .35 unit of play). A lone lit hex waits on a circle (r .55-.8), a row's zigzag
  becomes a meandering curve: no hex side or corner survives (a warp of the hexes' own edges, the first try, only bent
  them; the 4x time-lapse still showed them). Joining mid-fire uses the same blend for its past. So the front creeps at
  the server's pace, waits short of an unlit hex, never jumps and never retreats. A newly lit hex with no front near it
  starts a zero-size lobe at a jittered point; joining a fire under way invents its past (no burst).
* **Heat**: per front cell from the blaze of the hex behind (.55-1), x.72 while it waits for a hex with trees, 0 while it
  waits for one without (a front with nothing to burn dies down over ~3 s; rain putting the hex out does the same).
* **Front markers** (`FireMarkers.cs`): up to 400 points riding the field's zero contour, each one strip with a persistent
  identity (seed and frame offset for life): projected onto the contour every frame and gliding there at most .4 unit/s;
  ten times a second the crowded give way (the younger fades over ~1 s) and stretched gaps fill (fading in), through a
  spatial hash. Each strip's two ends walk along the contour from the marker (two steps, each laid back on the line) and stop
  short where it turns hard (a finger's tip, a bay closing), so strips bend with the line, overlap by a third and never
  stick off it as a lone tongue; a marker off the line (fading where two fronts met) keeps its last ends. Spacing
  .55 close in, 1.5/2.5/4x from higher up, wider again while the markers crowd the bodies' budget.
* **The field window** (`EffectsRenderer.FireFront.cs`): 256x256 RGBA-half texels round the view (contour: seconds to the
  front clamped to +-5; heat; age), a cell apart close in and 2/4/8 cells apart from higher up, so every zoom reads the same
  front. Terrain.shader, GrassField.compute and the trees' char read it: `SE_FireFieldSmooth` (a quadratic B-spline over 3x3
  texels on the time itself, a little per-pixel warp) makes the burn's edge, bays and islands curves, never the cells' steps;
  it is read only within .6 unit of the line (deep in the black and far ahead the four-tap bilinear gives the same picture).
* **The ground**: black right behind the flames, a glowing bed of embers at their foot only, coals dying over seconds, a
  narrow uneven yellow-brown singed rim ahead (.06-.26), a scorched brown half-burnt rim, fresh char ageing to ash over
  minutes; grass blades burn and singe from the same edge; crowns torch as the front passes their trees (a third of them,
  ~10 s each), at combat zoom as baked strips standing in the crown.
* **Far out**: no flame per hex while the field draws (the markers carry the line); the fire lights sit on the flames
  (heat-weighted middle of the markers in their hex), not at hex centres; the per-hex ground light splats are off.
* Debug: `Shader.SetGlobalFloat("_SE_DebugHexGrid", 1)` draws the hex grid over the terrain (2: the burn sources, red per
  hex, green the field, blue its cover). `-perf-off firefield`: the per-hex fronts and ground as before.
* **Flame heights** (wrap-up step 2, `2187520e`): each strip takes its own height (x.6-1.4), width (x.72-1.28) and a
  smoothed noise along the line; about a fifth of the line is a quiet stretch of low flame (x.22), so combat zoom shows
  uneven tongues with gaps, not an even row of spikes. No new assets.
* **Cost** (`2187520e`): with the game running the field cost ~3 ms a frame (SE.Fire.Field), mostly the noise of each
  front cell's warp and hold level; both are fixed by where the cell lies, so they are worked out once per cell
  (Chunk.Wx/Wz/Lo). Harness Tick mean 1.24 -> .22 ms, max 4.4 -> 1.4 ms, identical output. The crowns use the baked strips
  at every zoom (`5bc74c17`); ProfilerMarkers SE.Fire.Field, .Bodies, .Forest, .Splat, .Draw.
* **Final motion proof** (`a9c8e1ac`, the merge with main, editor 13:17-13:23, 30 fps, 0 compile errors, 0 NRE),
  `D:/Projects/se_scratch/fb/firelook_shots/final/`:
  * `f60_day_1x.mp4` (60 s at 1x, operational zoom, sheet `f60_sheet.jpg`): 10 hexes lit during the clip (75 -> 85);
    largest flame step .0133 unit a frame (the .4 unit/s glide), 0 frames over .02; the line under a marker moved at most
    .049 a frame. The front creeps the whole clip; no hex jump.
  * `f_tl4x_top_grid.mp4` (4x time-lapse from above with the hex grid drawn, 450 shots, 8 frames apart, sheet
    `f_tl4x_sheet.jpg`): 23 hexes lit (85 -> 108); flame step .0133, 0 over .02; the contour under a marker leapt .11 where
    two fronts met (the flames glide over it). The burnt ground is organic, not hex-shaped.
  * Stills `f_cb_full.png` (combat zoom: a curving line, uneven flames, quiet gaps), `f_grid_cb_full.png`,
    `f_grid_top_full.png`, `f_op_full.png`.
  * What remains: where the server has not lit the next hex (or never will, a hex without trees), the waiting line stays
    within about +-.25 unit (3 m) of the shared side, wobbling along it; with the grid drawn a stretch of it can be seen
    to follow a side (`f_grid_cb_full.png`, upper middle). In the harness 32 % of the waiting line lies within .1 of the
    side (20 % for a line unrelated to the hexes); wider hold-level noise and a stronger warp changed that only to 30-32 %.
    Moving it further would mean the drawn fire running up to half a hex ahead of or behind the server. Left as accepted.
* Offline harness (not in the repo): `D:/Projects/se_scratch/fb/firelook_tmp/sim/Sim2.cs` replicates wildfire.js's spread on a
  22x18 grid and runs FireField and FireMarkers unchanged, writing frames and motion statistics.

## Wrap-up: flashing, jumping, clipping (2026-12-30)

The user accepted the look and the creeping motion, then watched it live: "noticing some clipping and flashing and jumping
with some of the flames". Stills had hidden it, so everything below was found and checked frame by frame in clips filmed at a
real 30 frames a second in the player. What was wrong and what was done:

| seen | cause | now |
|---|---|---|
| flames race and flash, worse as the match goes on | a strip's frame was time x a rate that changes with its size (-240 to +290 frames a second at 150 s) | each strip adds dt x rate to its own phase (`TickStrip`) |
| strips jump, shrink, mirror | ends, height and place set afresh every frame | they glide: root .6 unit/s, ends .25 (faster with the wider spacing from higher up), height .6; the ends never pass through each other |
| flames pop in and out | the new strip's fade followed the heat | `Vis`: up over about 1.1 s, down over about .7 s |
| overlapping flames swap | drawn in body order | back to front, last frame's order kept unless clearly wrong (`OrderStrips`, margin .15) |
| patches of glowing ground light up in one frame | the glow followed the field's distance, the splat and the field's heat | a texel's share of flame rises at most 1.5 a second and falls at most 1 (`SplatFlames`); its brightness is that share, not the field's heat |
| flat-cut flames | the ground, slopes and trunks cut the card; its lower edge cut the foot | depth taken toward the camera, a wider soft fade, a soft foot |
| a sideways comb, diagonal streaks | a strip seen end-on, or bent into the view | three narrow upright pieces on the line, by how steeply the two halves climb the screen; the glow under each piece only |
| from the middle zoom a big flame flashes on and off | the volume's axis was the field's gradient, which turns over from frame to frame where the field is level | the volume lies along the strip's glided ends (`GlideFront`) |
| a hard line sweeps over the flames while zooming | the volume shader took two depth samples nearer than 7.8 units and one beyond | the two close up before one takes over (also for buildings) |
| a thin black ring for one frame | a shock front drawn before the camera's colour copy existed; burning woods used it as shimmer | not drawn in its first frame; the woods no longer use it |
| a pale pink ribbon at night | the glow painted along the whole edge | deep orange, narrower, only under flames, broken into embers under low ones |

**Proof** (player build 44, `7758a874`, match time 621 to 705 s; `D:/Projects/se_scratch/fb/firelook_shots/player/final/`):
* `front.mp4` (621-631 s), `slope.mp4` (641-651), `trees.mp4` (661-671), `turn.mp4` (682-692), `zoom.mp4` (695-705), each 10 s at a real
  30 frames a second. A detector marks patches that change for one frame only; its worst spots in every clip were then looked at as
  consecutive zoomed frames. They are the flames' own flicker: no flash, no jump, no hard cut, the front creeps, no hex outlines. One
  real step is left, in the zoom clip (see What remains). Stills: `late_front.png`, `late_slope.png`, `late_turn.png`.
* Counters over 60 s with a live fire at 87 frames a second (build 41, `71523ec8`, match time 190-347 s; 5224 frames): playback never runs
  backwards and is off its own pace by at most .013 %; largest move in one frame .031 unit for a strip's end, .019 for its foot, .014 for its
  height, .05 for its fade; 9 changes of draw order; no marker moved more than .02 unit in a frame.
* The same counters at 733-793 s (build 44) are as low, but the staged fire was dying and the window ran at 5 frames a second, so
  they prove little. The staging and the counters were mended afterwards (`4ffd4422`) and not run again.
* Cost by stopwatch: strips about .10 ms and the glow's window about .06 ms a frame (CPU); the shader changes are a few instructions. No build of
  before the wrap-up was measured beside this one.

**The building fire lane's own order** (`FireBodies.cs`, "fb/buildingfire anti-flash") sorts the volumes, this lane's the strips:
two separate draws, so they do not fight. The combat stills of the three fire bands (build 44, by day) look the same as that lane's own.

**What remains**
* **Zooming past view distance about 9.2 (out; 7 on the way in), and again at 18 and 37:** the fire field's window goes from a cell to
  two cells a texel, so the burnt edge moves by a few pixels and a tree on the edge can catch or go out in one frame (`zoom.mp4`, frame 214). A
  few pixels, once per zoom. The cure is to blend the finer window towards the coarser over the last refills before the step
  (`UpdateFrontMap`), about 25 lines: not done.
* **Compiled but not seen in a build** (the last commit of the code): a smoulder's flame spreads into its three tongues by degrees
  (`Wide`; it switched in one frame), and the window sits on whole steps, so a pan zoomed out no longer moves the burnt edge.
* **Not checked in the player:** the night edge (seen in the editor only), the counters late in a match with a live fire, building fires at
  night and from close or middle distance.

The staging: `node tools/fb-shots.mjs --player=... --out=... --scenario=firelate --timeout=35 [--extra="-fl-part clips,stills,count,night,perf"]`
with `SE_FB_FIRELATE` the second the fire is lit (430: filmed from 610 s; 10: at once).

## Merge notes

* **Wrap-up** (after `b6d07a7d`), new files `App/GameBootstrap.FireFrontShots.cs`, `test/firelate-staging-2026-12-30.test.js`. This lane's own
  files: `FireFront.cs`, `FireMarkers.cs`, `FireStrips.cs`, `FireStrip.shader`, `FireBody.shader` (the volume's samples and a front's soft
  fade: take mine). Shared, small: `FireBodies.cs` (fields of `FireBody`, `Quick` in `KeepFront`, the strip and `GlideFront` lines in `DrawBodies`,
  the shimmer line gone from `ForestSparks`; the crown block is lane treepass's and untouched), `Distortion.cs` (`DrawDistortions`' first
  lines), `Terrain.shader` (the `core` and `frontGlow` lines only), `GameBootstrap.FeedbackShots.cs` (one line: the `firelate` group; treepass
  changes one line there too, keep both), `tools/fb-shots.mjs` (`--scenario=firelate`, `--timeout`), `devFeedbackScenario.js` `stageFlames` and
  one line in `actionGame.js` (`fbfirelate`).

* **Checkpoints 2 and 2b** (after `22f17849`): new files `FireField.cs`, `FireMarkers.cs`, `EffectsRenderer.FireFront.cs`,
  `EffectsRenderer.FireStrips.cs`, `FireStrip.shader`, `Textures/FireStripA{Atlas,Flow}.png`, `tools/blender/build_fire_strip.py`.
  Shared, small marked edits (`fb/firelook checkpoint 2b`): `SECommon.hlsl` (`SE_FireField`, `SE_FireFieldSmooth`, `SE_FieldChar`),
  `Terrain.shader` (the field lines inside the wildfire branch, `_SE_DebugHexGrid`), `GrassField.compute` + `GrassField.cs`
  (the blades burn and singe from the field; `_SE_FrontInfo` bound), `Foliage.shader` / `InstancedLit.shader` (one
  `SE_FieldChar` line each), `Wildfire.cs` (`ObserveFireField` / `ResetFireField` calls, `PlaceFireLightsOnFront()` at the end
  of `ChooseFireLights`), `FireLightMap.cs` (per-hex ground splats off while the field draws), `PerfFlags.cs` (`OffFireStrip`,
  `OffFireField` at the end of my line; keys `firestrip firefield`), `tools/fb-shots.mjs` (`-vsync` 2 by default, on the
  `-quality` line, as on fb/trackfix). Merged local main `b1d18409` (infantry animations) in `817d1aeb`: `PerfFlags.DescribeOff`
  and UnitRenderer's figure call (`ManTorso(..., flaming, full)` + `AddFigure(..., hitAge, hitW)`) resolved keeping both.
* `Foliage.shader`: lane **treelook** edits this shader too. All of mine is the block between
  `// ---- fb/firelook (2026-12-29) crown burn: begin` and `… crown burn: end` (after `SE_NHash`), plus single lines marked
  `fb/firelook` in `frag`: the `crownRim` declaration, the leaf `cut`/`clip` pair, two lines in the char block, the
  `SE_FireLight` light line and the glow line after the clamp. Take both sides; my lines only read `fireV`, `leaf`, `grass`.
* `UnitRenderer.Casualties.cs`: lane **infantryanim** reworks flinch/kneel/stances next. The burning death is its own file
  (`UnitRenderer.BurnDeath.cs`); in `Casualties.cs` the hooks are marked `fb/firelook`: 4 fields on `Casualty`, the
  `BurnSetup` call in `AddBody`, the `bodyAt` runner offset, the `BurnPose` call before `settled`, `facing`/`down`, the
  `else if (burning)` frames branch, `charK`/`BurnFlames`/`Charred`, the cached-path `figureTeam`, and the 3.5 s flame window.
* `PerfFlags.cs`: one new line of flags at the END of the Off block, one `firelook` group at the end of `ParseOff`, one
  appended term in `DescribeOff`.
* `SECommon.hlsl`: `_SE_BurnFront` after `SE_FireOwn`; `SE_FireLight` before `SE_Shade` and one line inside it.
* `Terrain.shader`: one block at the end of the wildfire branch (after the existing `albedo = lerp(... fireG.g ...)`).
* `Billboard.shader`: globals after `_DstBlend`, flow sampling and the graded ramp in the flipbook branch, `fireRoot` lines in
  the procedural-flame and ribbon branches, the final `emis`, the underglow in `BlastFrag`.
* `GameBootstrap.cs`: `units.BurningBody = fx.BurningMan;` after `fx = new EffectsRenderer();`, and the `b.Fire` line now calls
  `fx.BuildingFire(...)` (walls/gates keep `fx.Fire`).
* `Atmosphere.cs`: two `SetGlobalVector` after the `postExposure` line, one id line.
* `EffectsRenderer.cs` (`Draw`: `UpdateFireLightMap()` before `FlushLights()`), `Lights.cs` (the fire candidates wrapped),
  `Destruction.cs` (`NearestFire`: one line), `Wildfire.cs` (smoke calls → `FireSmoke6`, one `FarFireOn` line), `Flames.cs`
  (FlameSoot / Fire smoke), `VehFx.cs` (one early line + `VehicleBurn`), `GroundField.cs` (`FireGlow`).
* Server: `actionCombat.js` `deathVariant` one line, `military.js` the kill emit, `devFeedbackScenario.js` `stageFlames` (and its `fire2` block).
* Step 4: `GroundField.cs` (`CharSeconds` 45, `CharAt`, `AshAt`, `SimRate` and the `TickChar` argument), `GameBootstrap.cs` (`HexChar`/`HexAsh` after `SetSmoulder`, `ground.SimRate` before `ground.Update`), `Wildfire.cs` (`fireFuel`, the ash test in `FireFront`, `TreesNear .9`), `FireLightMap.cs` (night multiplier), `Terrain.shader` (ember-band fade, ash drift and colours), `Foliage.shader` (two lines in the char block).

* Redesign (after `11b87ea6`), new files: `EffectsRenderer.FireBodies.cs`, `EffectsRenderer.FlameTongues.cs`,
  `EffectsRenderer.FireVolumes.cs`, `FireBody.shader`, `FlameTongue.shader`, `FlameTongue.hlsl`, `FireVolume.shader` (+ metas).
  Shared files, small marked edits: `EffectsRenderer.cs` (`ParticleRing.Draw` optional mesh; tongue ring clear/rebase/retire;
  draw order alpha → tongues → bodies → volumes → additive; dispose; `ClearPersistent`; `TickBodies` after `markClock`),
  `FlameAtlas.cs` (`EmitFlipbook*` → `EmitTongue` when `TonguesOn`), `FireFar.cs`, `Wildfire.cs` (`BodiesOn` lines in the
  flame loop and `Smoulder`, one smoke glow), `FireLightMap.cs` (`SplatBodies`, night colour), `SECommon.hlsl`
  (`SE_FireHeat`, slow `SE_FireLight` flicker), `Billboard.shader` (`SE_ProcFlame` time ×.45), `InstancedLit.shader` (the
  building burn block — now lane buildingfire's — and the vegetation char), `Foliage.shader` (char lines inside my marked
  block), `CityRenderer.Footprints.cs` (`FootRect.Top` appended), `GameBootstrap.cs` (`BuildingFire` gets type and yaw),
  `GameBootstrap.FeedbackShots.cs` (`FireVideo` clips), `PerfFlags.cs` (`OffFlameTongue`, `OffFireVolume`, `OffFireBody` at
  the end of my line; keys `flametongue firevolume firebody`, all in `firelook`).
* Expected conflicts: **buildingfire** (branched from `829afdf8`) edits `BuildingFire.cs`, `VehFx.cs`, `Plumes.cs`,
  InstancedLit's building block; after the split this lane changed only `FireBodies.cs` (bodies, smoke, ground-band split,
  `MaxBodyShells` 1400), `FireBody.shader`, `Wildfire.cs` (one smoke line). If both touch `FireBody.shader`, take mine for
  the volume code. **treelook**: `Foliage.shader` (my lines are marked). **infantryanim**: `UnitRenderer.Casualties.cs`.

## Infantry poses and animation (for lane infantryanim)

* **Where poses are defined**: `tools/blender/build_soldiers.py` bakes every clip (`clip('kneel', 40, True, …)`,
  `to_kneel`/`from_kneel` 12-frame `transition(AIMP, KNEELP, …)`, `flinch` 12 frames as a `sequence` of keyed poses, the
  `die_*` set) into a bone-matrix animation texture (`Resources/Models/Soldier*`). Spec: `docs/art/ANIMATION.md`.
  `SoldierRig.Clip` (Rendering/SoldierRig.cs) is the enum; `Resolve` falls back to the closest baked clip, `Frame(clip, t)`
  and `Duration(clip)` map seconds to a frame in the texture, `UpperMask` marks the upper-body bones.
* **Per-instance data**: one `InstanceData` per figure; its colour carries the pose (`SoldierRig.Blend`): unblended
  `(tint.rgb, 2 + frameA)`; blended `(packed rgb, -(2 + frameB), w or 2 + w when upper-body only, 2 + frameA)`. The
  vertex shader blends the two frames' bone matrices (all bones, or only `UpperMask` bones). One blend per figure: a
  transition, the 0.2 s crossfade, the flinch layer and the low-ready layer all compete for that single frameB slot.
* **Live figures**: `UnitRenderer.AddRigged` (`UnitRenderer.cs` ~1408-1600) and its Burst twin in `UnitRenderer.RigJob.cs`
  (~970-1090; keep the two in step). Stance per figure `figStance[fig]` (0 stand, 1 kneel, 2 prone); a change starts
  `figTrans[fig]` = `ToKneel`/`FromKneel`/`ToProne`/`FromProne`/`Dive` at `figTransAt`, played whole, then the stance loop
  (`Kneel`/`KneelFire`/`KneelReload` via `Stance(...)`). Only those four transitions exist: there is no stand↔crouch-walk,
  kneel↔prone goes through stand, and nothing eases into or out of a transition except the 0.2 s `figFrom`/`figFadeAt`
  crossfade. The kneel pose itself is the `KNEELP` key pose in build_soldiers.py; `RigJob` also eases a `figKneel` 0..1
  (used for kit drop/lean).
* **Flinch**: `hitAge = time - hitAt[slot]` (squad hit time, or the posture reaction's own `flinch` from
  `PostureReaction`), then if no other layer/transition, `hitAge < Duration(Flinch)` and `Trait(seed,18) < .65`, the flinch
  clip is the upper-body layer at weight 1 (`UnitRenderer.cs` ~1548, `RigJob.cs` ~1086): it snaps in and out at full weight,
  which is why it reads harsh.
* **Deaths**: `UnitRenderer.Casualties.cs`: `AddBody` records a `Casualty` in a 4096 ring (clip from `DeathClip(variant,
  seed)`: 0 shot, 1 blast, 2 burning, 3 crushed), `DrawCasualties` plays it (`age = life * Rate`), lays it on the slope
  (`LieOnSurface`), caches a settled body's instance. The burning variant now goes through `UnitRenderer.BurnDeath.cs`.

## Decisions

* Rework: the field regenerates on a cycle of two puffs, not one (one re-formed the outline too fast); it is anchored on each
  body's root; `MaxBodyShells` 2400 (3-5 sub-flames a body); the A/B cards share the volume's bodies and switch with
  `-firecards` (not a PerfFlags entry: it is a test, off by default).

* The fire is bodies + shells + volumes by default; every layer has its own switch (`-perf-off firebody`, `flametongue`,
  `firevolume`, `flameproc`; `-perf-off firelook` = all of the lane, the old card fire).
* Fire bodies are analytic volumes (one ellipsoid per flame, intersected per pixel) rather than ray-marched boxes: the
  shells read as hollow sheets from the RTS camera (rings, crescents), boxes cost too much fill for hundreds of flames.
  The raymarched `FireVolume` stays for big building fires only (high tier, ≤8).
* New bodies are made only near the view; one that comes into view grows in over ~2 s (the stress scene's burning city
  scanned the whole table per call).
* Vehicles keep their smoulder (the user liked it); the grainy cone became a small hull body (vehicles are buildingfire's now).
* No scream exists in the licensed audio; the burning death uses the fire crackle.
* Night light from a forest fire is moderate (crowns now feed the light map at under half a building seat's strength, so
  a whole stand does not sum to white); stronger night light is a tuning knob (`SplatBodies` `k`).

## Verification

* **Tests**: area server tests passed earlier in the lane (overhaul, combat, buildfeel-defences, defence-slots,
  horde-packs). Full `npm test` on `7d3ed33a` (the redesign; later commits are client-only): 1061 tests, 1060 pass,
  0 fail, 1 skipped (631 s); `test:load` 1/1 pass (four 12-empire matches within the 100 ms tick budget).
* **Unity build**: `D:/Projects/se_scratch/fb/player_firelook/` (build 27, `fc9c3dcc`), 0 errors.
* **FPS**, 8k stress scene (`farfps_runs/run.sh`: 8000 units, 4000 buildings, far / middle / close), the PC shared with
  other lanes' editors and players, so the fair numbers are back-to-back pairs on the same build:
  | run | far | middle | close |
  |---|---|---|---|
  | base `3bdb0285` (earlier run `fl_base`, quieter PC) | 35.7 | 30.4 | 33.8 |
  | final, `-perf-off firelook` (`fl_q_off`) | 32.6 | 28.8 | 32.1 |
  | **final** (`fl_q_on`) | **32.4** | **25.3** | **29.7** |
  | first redesign build, before the perf pass (`fl_final`) | 20.8 | 13.2 | 14.8 |
  Far holds; middle −3.5 and close −2.4 FPS against the flags off. At middle the main thread is +1.7 ms (city phase
  +0.76 ms: the building fire path, now lane buildingfire's) and the GPU 1.7 ms lower. The perf pass (`fc9c3dcc`) took the
  redesign from 13–21 FPS back to this: early-Z kept, one chord sample away from the camera, a 40/s budget on body smoke,
  new bodies only near the view, the coolest body found once a tick instead of a 480-body scan per call.
* **FPS after checkpoints 2/2b** (editor on the merge `a9c8e1ac`, the staged forest fire running, vsync off
  only while measuring; the lane switched on and off at run time through the 18 firelook flags, on/off/on/off, 150 frames
  each): close 114.2 fps on vs 143.0 off (8.76 vs 6.99 ms), **middle 94.2 vs 110.4** (10.62 vs 9.06 ms; main 9.13 vs 7.56,
  GPU 8.15 vs 6.16; p99 15-17 ms), far 100.0 vs 112.1 (10.00 vs 8.92 ms). Far above 30 at every zoom; the 8k stress
  numbers above predate checkpoints 2 and 2b (not re-run: the coordinator runs the final build and FPS pairs after the merge).
* **Captures** (`D:/Projects/se_scratch/fb/firelook_shots/`): `z_day/`, `z_night/` (final build), `f_before/` (the same
  group with `-perf-off firelook`: the old card fire), `ed/` (the live-editor look development), videos in `video_final/`: `<clip>_after_day.mp4`, `<clip>_after_night.mp4`,
  `<clip>_before_day.mp4` and `<clip>_before_LEFT_after_RIGHT.mp4` for clip = `vidfire` (forest front), `vidbld` (building),
  `vidwreck` (vehicle), `orbitfire` / `orbitbld` (orbits), plus `singletree_after_day.mp4` / `singletree_before_day.mp4`;
  15 fps real time (`Time.captureFramerate` 30, 2 frames a shot).

## Release notes

### Gameplay
* Infantry killed by flamethrowers, flame turrets, napalm or wildfire now die a horrifying burning death: some run a few flailing steps engulfed in flame, some beat at the flames, some drop at once, then the body burns on and chars black.

### Visuals
* Forest fires now burn as a line of simulated flame along their front that licks, surges and dies back with its fuel, instead of a swarm of quick flat sprites; flames along the line differ in height and width, with quiet stretches of low flame.
* Forest fires now creep forward as one smooth, curving line of flame instead of jumping from hex to hex: the fire fingers ahead, leaves unburnt pockets, and the black ground, glowing edge and singed grass all follow the same front.
* Flames move at a real fire's pace, about half as fast as before: the same tongue can be followed as it licks up, big fires roll slowly, small ones flicker faster, and a smouldering patch can flare back up.
* Fire colour now matches real fire: pale yellow only low in the flame, orange through it, dark red tips, then smoke; at night it stays deep orange instead of turning pale.
* As the fire line passes, some trees torch: flame climbs into the crown for about ten seconds while the leaves brown and blacken, and a black snag is left.
* Burnt forest is black snags on charcoal ground with fine ash streaks; the glowing ember line shows only at the foot of the flames, with a narrow, uneven rim of singed yellow-brown grass just ahead.
* Burning woods pour a dark smoke column from the flame tips, lit by the sun on every effects setting.
* Fires light their surroundings with a slow, warm flicker from where the flames stand, much stronger at night.
* From far out a forest fire reads as a ragged front of flame under dark smoke instead of orange specks in a brown haze.
* Napalm, the flamethrower's landing fire and burning men burn as 3D flame tongues.

### Fixes
* Burnt ground, the fire's glowing edge and its light no longer trace hex outlines at any zoom, and a fire with nothing left to burn dies down over a few seconds.
* Flamethrower men are now spread across their squad, turn to face the target, and every jet leaves the man's own nozzle in the direction he faces. Flame turrets fire along their barrel. No more flames from the squad's centre or sideways.
* Burnt ground no longer goes on charring while the game is paused.
* Flames along a forest fire no longer flash, race or jump as a match goes on: each flame keeps its own steady pace, and its ends, height and place glide instead of snapping.
* Forest flames are no longer cut off along a hard line by slopes, trunks or the ground, and a fire line running away from the camera reads as upright flames instead of a sideways comb.
* Zooming out over a forest fire no longer makes big flames flash on and off or draws a hard line across them.
* A forest flame now flares up and dies down over about a second instead of popping in and out, and so does the glow on the ground beneath it.
* At night the burning edge of a forest fire glows deep orange in broken embers instead of a pale pink ribbon.
* Explosions and burning woods no longer flash a thin black ring for a single frame.
