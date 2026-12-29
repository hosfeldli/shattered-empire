# Lane firelook (2026-12-29): fire that looks much better, and a burning death for infantry

Worktree `D:/Projects/se_scratch/fb/polishfx`, branch `fb/firelook`, base `3bdb0285`.
User: "I'm just tired of fire and trees looking so poor, they should look much better." Plan: the FIRE items of
`research/reports/Procedural fire and RTS trees.md`. Added by the coordinator: "have a horrifying death animation for
infantry that are on fire when they die".

Every new piece has a `-perf-off` switch (PerfFlags block "fb/firelook", all of them at once with `-perf-off firelook`):
`firegrade flameflow firesmoke6 burnfront crownburn firelightmap burnstages firefar burndeath flamespread flameproc`.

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
| 8 | Far zoom: one flame card per hex, oversized wind-blown stretched embers; heat haze checked | done | `EffectsRenderer.FireFar.cs` (new), `Wildfire.cs` one line |
| + | Burning death for infantry | done | server `actionCombat.js` (`deathVariant`: flame weapons → `DV.BURN`), `military.js` (fire kills carry `dv: 2`); client `UnitRenderer.BurnDeath.cs` (new), `UnitRenderer.Casualties.cs` (marked hooks), `EffectsRenderer.BurningMan.cs` (new), `GameBootstrap.cs` one line |
| + | Flamethrowers spaced out, jets only from the man and along his facing (coordinator, from the user) | done | `UnitRenderer.cs` (`FlameMan`, the flamer men face their target, wands registered at the far zoom too), `GameBootstrap.Horde.cs` `Flamer()`, `CityRenderer.FlameAim.cs` (new: `TryMuzzleAsDrawn`) |
| + | Procedural flames by default (coordinator, from the user: "is there any way to use the shader implementation?") | done | `Billboard.shader` block `fb/firelook procedural flame: begin … end` (`SE_ProcFlame`), the flame branch's `procFlame` lines, the ribbon's `procFlame` block, the final `outRgb`; `EffectsRenderer.FlameAtlas.cs` (`_SE_FlameProc`); `PerfFlags` `flameproc` |
| + | Captures | done | `devFeedbackScenario.js` `stageFlames` (a third flame squad on an ordinary enemy squad), `GameBootstrap.FeedbackShots.cs` group `flames` (burning-death stills + frame sequence, far and night shots) |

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

## Merge notes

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
* Server: `actionCombat.js` `deathVariant` one line, `military.js` the kill emit, `devFeedbackScenario.js` `stageFlames`.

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

## Verification

(filled in below after the build: tests, FPS, screenshots)

## Release notes

### Gameplay
* Infantry killed by flamethrowers, flame turrets, napalm or wildfire now die a horrifying burning death: some run a few flailing steps engulfed in flame, some beat at the flames, some drop at once, then the body burns on and chars black.

### Visuals
* Flames are now drawn procedurally: every tongue has its own torn, flickering shape with licks breaking off its tip, a bright yellow core and deep red edges, and leans with the wind. Flamethrower streams tear at their edges the same way.
* Fire has been regraded: flame bodies keep their colour instead of blowing out into orange blobs, only the hot root glows white, and fires keep one brightness from noon to midnight.
* Flames move smoothly: the flame animation now flows between frames along its own motion instead of cross-fading.
* All fire smoke is now properly lit by the sun on every effects setting, and glows warm from the fire beneath it.
* Forest fires burn with a thin glowing front where they meet unburnt woods, with dim smouldering spots in the fresh ash.
* Burning trees lose their crowns in ragged, glowing holes, and their trunks char black with breathing embers.
* Fires light their surroundings far better: a forest or city fire now lights all the ground, trees, buildings and units around it.
* Buildings burn in stages, from window fires under heavy smoke to a roaring, gutted roof; badly damaged vehicles burn on the deck.
* Forest fires read from far out as big flame tongues with embers carried on the wind, instead of orange specks.

### Fixes
* Flamethrower men are now spread across their squad, turn to face the target, and every jet leaves the man's own nozzle in the direction he faces. Flame turrets fire along their barrel. No more flames from the squad's centre or sideways.
