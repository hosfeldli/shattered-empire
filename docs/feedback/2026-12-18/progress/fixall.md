# fixall: the remaining construction, fire and ground issues

Lane `fb/fixall` (cut from 9ef882d8, the 0.17.0 release). The user asked: "Fix the remaining issues with one agent that doesn't stop until it's perfect."

Client changes are visual or interface only. Server changes:
- Dev capture staging: `stageConstruct` stages turrets at 86-87 %, covered by `test/fixall-construct-staging.test.js`. `stageRazed` shells and strews the razed compound for the issue 18 shots.
- Issue 18: a headquarters going up clears its compound (`battlefield.clearBaseGround`, `actionBases.clearPadRuins`) and emits a `clean` event. This is deterministic and covered by `test/fixall-base-clean.test.js`.

Otherwise gameplay is unchanged. Slot clearings are drawn on the client from slot positions the server already sends. Issue 18 has one side effect: a cleared plot loses the infantry cover its ruin gave (combat reads `ruins.has`), as it would once rebuilt.

Shots are in `D:/Projects/se_scratch/fb/fixall_shots`:
- `before/` was taken with `player_flames_a6`.
- `a1`..`a11` are the iterations. `after/` holds the final shots: `flames`, `burnt`, `razed` and `turret` from build 11, `craters` from build 4, `base` and `construct` from build 3, and `ref` from build 5.
- `picks/` holds the before/after picks, and `sheets/` the contact sheets.

## Issues

| # | Issue | Status | What changed |
|---|-------|--------|--------------|
| 1 | Flamethrower landing fireballs show a straight bottom edge on slopes | Fixed | The landing billow's height fade now sits under the lowest ground it covers, and the billow rises clear of the highest (`SlopeUnder`). A free billow's soft-particle depth fade now grows with its size. Landing flames are rooted on the slope. The heat glow under a jet's landing, and under every burning hex, is laid on the ground's slope (`GlowOnGround`) instead of a level quad that cut the hillside along a straight edge. |
| 2 | Fire particle budget overflows (882 dropped) | Fixed | Each blend has two rings: a short one (particles that die within 1.1 s) and a long one (smoke, embers). Particles are routed by when they die, including delayed births. One 3 s smoke puff no longer holds up the slots of every flame born after it. Live windows (and drawn dead slots) roughly halved, and drops fell from 652 to almost none in the flame captures. No extra draw cost: the draws cover only live windows, with 4 instanced draws instead of 2. |
| 3 | Wildfire reads as separate per-tree flames | Fixed | Burning hexes beside unburnt forest form the front. Its outer edges carry a band of low ground fire, its trees a taller crown fire, and its ground the brighter glow, shifted out toward the forest. Hexes behind the front burn lower. Each cluster of burning hexes sends up one narrow smoke column (a plume) that reads from the operational and strategic zooms. Wide wildfire shots were added to the flame captures. |
| 4 | Round field defence formwork is octagonal or stepped, with a cross where the gun ring meets its pit | Fixed | The site measures the position's outline per angle (outer and inner radius per level). The shutter rings follow it, and the old grid shutters are kept only for uncaptured sites. |
| 5 | Bunker berm back panels stand proud of the berm | Fixed | A shutter segment that would lean over a sloped berm or glacis is dropped, so panels stand only against vertical faces. |
| 6 | Non-defence buildings get a square scaffold footprint | Fixed | The footprint is measured into faces (`MaskRuns`), and the scaffold, ring beams, slab edges and workers follow them, L-shapes included. |
| 7 | The earth pad hides the bottom 0.3 m of the rising building | Fixed | A pit instead of a raised pad: the soil frames stay round the plot, and the pit floor sits just over the base yard's paving (0.12 m instead of 0.33 m). The slab is poured on the pit floor. |
| 8 | City buildings without x/z snap into place only at middle zoom | Fixed | The construction site and the finished building share one parcel pose (`ParcelPose`), so a site stands where its building will. |
| 9 | Turret head craned on at 80-94 % never captured | Fixed | The construct captures stage a field turret at 87 % and a slot turret at 86 %. The head hangs on the hoist of a truck-mounted crane beside the position (the line used to hang from the sky), with its boom tip just over the head. |
| 10 | Construction sounds | Done | Own synthesis (`AudioSynth.Construction.cs`): digging, hammering, welding, crane and a completion chime. They play through the pooled `AudioDirector` voices: quiet (0.2-0.42), silent past camera distance 30, at most four site voices at once, and no per-site AudioSources. |
| 11 | A dark outline on the ground near the AA site | Fixed | Flat items (rings, aprons) no longer get the reveal shader's pour line: they appear whole at 90 %. |
| 12 | Turret slots can sit under trees | Fixed | Empty defence slots, placed city turrets and field positions being built clear trees, ferns and shrubs within their disc. This is a terrain mask bit, rebuilt only when the set changes. |
| 13 | AA barrel offset in `pt_aa` | Fixed | The barrels sit on the cradle stub axis, seated in it. The models were rebuilt and rendered (`picks/aa_barrel_before_after.jpg`). |
| 14 | Base junction patches where roads and service lanes meet | Fixed | The lighter round junction disc is now a crossing box in the roads' own asphalt: the spoke's width on the inner half, the access road's on the outer, across the ring road and its kerbs. |
| 15 | Craters faint on paving at tactical zoom | Fixed | From tactical zoom out, a paved crater carries a dark, ragged blast scorch and a darker hole. Close in, the slab detail replaces them. |
| 16 | Forests faint at overview zoom | Fixed | Past the strategic zoom, a wood's ground takes a canopy texture: lighter and darker mottling around the same tone, with a touch richer green. There is no darker hue or dark ground cover. |
| 17 | Burnt ground looks pixelated after a fire | Fixed | The fire mask is one texel per hex with odd rows offset, so a direct lookup gave blocks and stair-steps. The terrain now reads it through a four-tap tent over about a hex everywhere. Inside fire ground it uses a noise-warped tent blended in from that, so there is no seam where the branch starts. Ash drifts, green shoots and coals use rounded noise (two lattices, one turned 37 degrees) instead of square-cornered value noise. This covers wildfire, building fires and napalm, which share the mask. Memory is flat: same texture, no new buffers. `picks/17_*`. |
| 18 | Rebuilding on a destroyed base: rubble and ruins hide the pads | Fixed | When a headquarters goes up (a base founded or re-founded), the server clears everything within 2.8 of the hub: rubble heaps, wrecks, craters, impacts, scorch, scars and wear, plus the wrecked facilities on the base's empty plots. This is deterministic and tested. The client plays a short clean-up instead of a pop. Its crater, wreck and rubble marks fade nearest-first while a pale ring of dust rolls outward, and a slower billow covers the plots as their ruins go. That is 60 bounded puffs, once per founding. `picks/18_*`. |
| 19 | Turret slot UI too busy; clicking a turret shows everything | Fixed | Empty defence slots are faint and still by default. Locked (grey) and road-blocked (red) slots are hidden. Slots ease up to full (bright and breathing, with grey and red shown) when the pointer comes near, the base is selected, or its wheel or the build wheel is open. A clicked slot draws alone, and its wheel offers only that slot. A clicked turret hides the slots, and its wheel offers only that turret's upgrade or path, greyed with "Fully upgraded" at level III. The centre turret, gate turrets and walls stay on the base wheel. Click and wheel flow checked: slot click opens the slot wheel and builds, turret click opens upgrade or path, base click brings the slots up. `picks/19_*`. |

## FPS

Stress: 8 civs, 8,000 units, 4,000 buildings, 1920x1080, `player_flames_a6` (before) alternating with the final fixall build (after), 3 runs each. The figures are SCALE segment averages.

Final build (`player_fixall_11`, all 19 issues), `stress/g_*`:

| Zoom | Before runs | Before avg | After runs | After avg |
|------|-------------|-----------:|------------|----------:|
| close | 18.0 / 20.8 / 20.3 | 19.7 | 19.5 / 17.1 / 21.6 | 19.4 |
| middle | 15.0 / 16.3 / 16.5 | 15.9 | 16.4 / 15.4 / 16.8 | 16.2 |
| far | 23.8 / 25.0 / 25.1 | 24.6 | 26.6 / 22.8 / 27.1 | 25.5 |

Build 5 (issues 1-16), `stress/f_*`:

| Zoom | Before runs | Before avg | After runs | After avg |
|------|-------------|-----------:|------------|----------:|
| close | 13.9 / 8.9 / 19.5 | 14.1 | 13.1 / 23.0 / 16.9 | 17.7 |
| middle | 12.3 / 9.1 / 16.4 | 12.6 | 12.2 / 18.1 / 14.4 | 14.9 |
| far | 15.8 / 13.4 / 26.7 | 18.6 | 16.5 / 27.8 / 22.6 | 22.3 |

The machine was shared with other agents' editors and builds throughout, so absolute figures are low and noisy (a single run swings by up to 4 FPS). Only the alternating comparison means anything. Within that noise there is no regression at any zoom: the final close average is 0.3 lower, middle and far are higher. Draw calls stay in the same range in both builds (about 900-1,000 a frame). The slot UI and the clean-up sweep reuse existing batches and particle rings, and the burnt-ground taps are four lookups of a small texture.

## Release notes

- Construction sites now fit what they build: round formwork for gun pits and bunkers, scaffolding around the real shape of a building, a dug pit instead of a raised earth pad, and a truck crane lowering the turret on.
- Building sites stand exactly where the finished building will. Nothing jumps into place when you zoom.
- Building sites now sound like work: digging, hammering, welding, the crane and a chime when it's done. They're quiet and fade with distance.
- Trees and undergrowth no longer grow over defence slots, perimeter turrets or field positions being built.
- Forest fires now burn as a spreading front with ground fire, crown fire and glow, and send up a smoke column you can see from far out.
- Flamethrower fire sits properly on slopes: no more straight edges where a fireball or its glow meets a hillside.
- Big fires no longer use up the effects budget early, so flames and smoke stay on screen as long as they should.
- AA autocannon barrels now sit in their mounts.
- Base road junctions are clean crossings instead of round patches.
- Craters on paved ground now show from the tactical zoom.
- Forests read as woodland from the overview zoom without darkening the map.
- Burnt ground after a fire is now soft and natural at every zoom instead of blocky.
- Founding or re-founding a base now clears its compound in a quick sweep of dust. Rubble, wrecks, craters, scorch and the ruined buildings on its plots go, so the pads are easy to see.
- Defence slots are calmer. Empty slots stay faint until you point near them, select the base or open its menu. Locked and road-blocked slots show only then.
- Clicking a turret now shows just that turret and its upgrades. Clicking a defence slot shows just that slot.

## Tests

`npm test`, run once at the end: 957 tests: 955 pass, 1 fails, 1 skipped. The failure is `worker: spectator deltas, resync, reconnect and pace` (`test/spectator-delta-2026-11-19.test.js:207`): after a reconnect, a delta snapshot already in flight arrived before the full one. That test does not touch any code this lane changed, and it passes when run alone (4/4), so it is a timing race on the loaded machine. The lane's own tests, `test/fixall-construct-staging.test.js` and `test/fixall-base-clean.test.js`, pass.

## Left

- Small fern clumps still show inside a field turret site at 45 % (the clearing covers trees, shrubs and most ferns).
