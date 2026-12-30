# infantryanim (2026-12-29)

Lane `fb/infantryanim`, worktree `D:/Projects/se_scratch/fb/mirevol`, from main 967c9d11.

User: "the damage flinch that infantry has look so horrible and so does the kneel and there is no transition animation between
stances", "The little dig-in lines that infantry get look horrible", and (added mid-lane) "Also the infantry leave wheels
tracks, they should not".

## Items

| # | Item | Status | Files |
|---|------|--------|-------|
| 1 | Map of how infantry poses work today | done | below |
| 2 | Hit flinch: per man, scaled by the damage, on the stance he is in, no whole-body pop | done | `tools/blender/build_soldiers.py`, `Resources/Models/SoldierAnim0-8.bytes`, `Rendering/SoldierRig.cs`, `Military/UnitRenderer.InfantryAnim.cs` (new), `UnitRenderer.cs`, `UnitRenderer.RigJob.cs`, `UnitRenderer.Infantry.cs`, `UnitRenderer.Jobs.cs`, `UnitRenderer.Casualties.cs` (one line) |
| 3 | A real kneel: weight on the rear leg, right knee down, rifle up, feet planted, fitted to slopes | done | as 2, `UnitRenderer.Emit.cs` (far figures crouch instead of sinking) |
| 4 | Blended stance transitions (stand↔kneel stepped, kneel↔prone, move↔stop), per-man pace | done | as 2 |
| 5 | Instanced, cheaper far, PerfFlags switch | done | `Core/PerfFlags.cs` (`infantryanim`, `foxholes`, `footmarks`) |
| 6 | Foxholes instead of dig-in lines: a pit per man with a spoil berm, men in their holes | done | `Effects/EffectsRenderer.Foxholes.cs`, `Resources/Shaders/Foxhole.shader` (new), `UnitRenderer.InfantryAnim.cs`, `UnitRenderer.cs`, `UnitRenderer.RigJob.cs`, `App/GameBootstrap.cs` |
| 7 | Captures (close zoom: flinch, stance changes, a squad kneeling and standing, foxholes; day and night) | see Verification | `server/sim/devInfantryScenario.js` (new), `server/sim/actionGame.js`, `tools/fb-shots.mjs`, `App/GameBootstrap.InfantryShots.cs` (new), `App/GameBootstrap.FeedbackShots.cs` |
| 8 | Foot units leave no tread, rut or tyre marks (IFVs keep their tracks) | done | `App/GameBootstrap.cs`, `Core/PerfFlags.cs` |

## 1. How infantry poses worked (base 967c9d11)

- Server: `behaviour.js` / `infantryBehaviour.js` put a posture on each squad (unit flags bits 17-19: stand, cover, prone, rush,
  retreat, dive), its suppression (bits 20-21) and its dig-in level (bits 22-23: 1 after 20 s halted out of contact, 2 after
  50 s). Hp goes out as a percentage.
- Client, per man (`UnitRenderer.cs` AddSquad / AddRigged, mirrored in the Burst `RigJob`): the posture becomes a pose (auto,
  kneel, deploy, hop, dash, prone, crawl, cower, retreat, dive, work) and the pose a baked clip of the SEA2 bone animation
  (`SoldierAnim<role>.bytes`, built by `tools/blender/build_soldiers.py`: 14 bones, one texture row per frame). The instance colour
  carries frame A, frame B and a weight: 0..1 a crossfade, 2+w an upper-body layer that *replaces* the chest, head, arm and
  weapon bones' model-space matrices with frame B's.
- Stance changes: `to_kneel` / `from_kneel` (the body sank straight down, feet sliding into place), `to_prone` / `from_prone`;
  kneel to prone went through standing. Every other clip change was a fixed 0.2 s crossfade (moving to halted included).
- Kneel: hips down .2 with both legs bent symmetrically; the rear knee floated ~.07 above the ground (probe: joint z .069, the
  sole is at -.012) and the hips stayed level on slopes. Far simple figures (`AddSimpleFigure`, `SquadJob`) knelt by sinking
  .15 into the ground.
- Flinch: one clip (`flinch`, built on the standing aim) laid over the upper body of ~65 % of the squad for any hp drop, at
  full weight, all at once. Over a kneeling or prone man the layer put his chest, head and rifle at standing height for half
  a second: the "horrible" pop. The casualty's "struck" beat held the same clip's last frame at .8 (the same pop on the dying).
- Dig-in: `EffectsRenderer.Foxholes` stamped flat pit decals at hashed spots in the squad's disc and, at level 2, a thin
  scrape line at a hashed heading; the men stood beside them.
- Marks: in `GameBootstrap` the vehicle-fx loop treated every type containing "squad" or "infantry" as foot (so the IFVs
  `mech_infantry` / `exo_infantry` laid footpaths, not tracks) and every foot unit on the move called `TrampleMark` (a line of
  pressed-ground decals that read as tyre tracks); the repair drone team was skipped as an air target (`Contains("drone")`)
  and the Blight's creatures laid tank ruts and exhaust.

## What changed

- **Clips** (`build_soldiers.py`, rebaked with `--anim-only`: 1948 frames, 50 clips): a new kneel (`KNEELP`: hips down .235
  and back .06, the left foot forward flat, the right knee on the ground with the toes tucked, a slight forward lean, rifle
  up; probe: rear knee mesh at -.017, on the ground) with a breathing loop; `to_kneel` (20 frames: the front foot steps, the
  rear foot goes back onto its toes, the knee lands with a small give) and `from_kneel` (18: lean in, rise, the rear foot
  pivots and steps through); new `kneel_to_prone` / `prone_to_kneel` (22 each); five stance-matched flinches built on the
  pose they are layered over (`flinch_a` / `flinch_b` standing aim, `flinch_low` low ready, `flinch_kneel`, `flinch_prone`:
  a short jolt back and a twist, the head ducking, settled in .5 s). Push-up's hover fixed (root .2 → .095).
- **Flinch** (`UnitRenderer.InfantryAnim.cs`): the hp lost in the last .3 s (`HitLoss`) decides how many men react (18 % plus
  6× the loss share; all on a blast) and how hard (.5 + 4× the loss, ±28 % per man); each man starts on his own beat
  (.02-.18 s), never twice at once, with an envelope (in .05 s, out over .16 s); his clip matches his stance (kneel, prone, aim,
  low ready, a softer one on the run). The casualty's struck beat uses the same stance-matched clip.
- **Transitions**: the stepped clips above, kneel↔prone directly, each man at his own pace (.88-1.24×); moving↔halted
  crossfades over .3-.4 s (per man) instead of .2 s. Aim up/down was already blended (the `raise` ramp from low ready to the
  aim) and is unchanged.
- **Kneel on slopes**: `KneelOnGround` fits the kneeling man's lean to the ground under his front foot, knee and seat (55 % of
  the slope) and keeps the foot on the ground; far simple figures crouch (shorter, leaning) instead of sinking.
- **Foxholes**: when a squad digs in, each man gets a hole about two metres from the next, in two staggered ranks on a
  shallow arc across the squad's facing (`DugSpot`, shared by the renderer and the marks; the dug-in men reach past the
  squad ring to the outer holes), walks to it, faces out, works a few seconds (the `work` pose) and sinks into it (.009, deeper
  .019 at level 2). Each hole is one instance of `SE/Foxhole`: an analytic pit with a wobbly lip, a front-heavy lumpy spoil
  berm and clods, lit from finite-difference normals, tilted to the terrain, in the battlefield-mark queue (before units).
  The old flat decals and the scrape line are gone. On desert and on grass beside the sea (drawn as a beach) the spoil is
  pale sand (`UnitRenderer.SandyGround`). No grass grows through a hole: each is drawn into the GPU grass map's mask as a
  short worn lane (bare pit and spoil, flattened round it; `EffectsRenderer.FoxholeGrass.cs`, two lines in
  `GameBootstrap.GrassField.cs`), the grass map redrawn at most every 1.5 s when holes are dug.
- **Foot marks**: foot units are picked by the server's move class (`move: 'infantry'` in the definitions: the six squad
  types and the repair drone team), cached per type; they call no `TrampleMark` and no vehicle marks. The IFVs are
  'tracked' and now lay tracks; the Blight's creatures lay no ruts or exhaust. Troops' paths still show in the GPU grass
  trample.

### Off switches
`-perf-off infantryanim` (the old motion and the old dig-in marks), `foxholes` (only the dig-in marks), `footmarks` (the old
mark rule: squads trample a line of marks and the IFVs leave none). All off in a Burst job via a job field.

### Cost
No new GameObjects, materials per unit or per-frame allocations. Per man: a few floats of state (hit onset, weight, fade
length) in pinned arrays; one extra ground sample for kneelers. Per dug-in man one instance in one shared batch (`FadingMarks`,
alpha blend, no shadows); the old decals were two instances per hole plus the line. Far figures: unchanged cost (the
crouch replaces the sink).

## Merge notes
- `SoldierAnim0-8.bytes` are binary: any other lane that rebakes the soldiers conflicts. Take theirs and rerun
  `blender --background --python tools/blender/build_soldiers.py -- --anim-only` with both clip sets in `build_soldiers.py`.
- `SoldierRig.cs`: the `Clip` enum, `ClipNames` and `Fallback` arrays are appended (7 clips at the end); `FlinchFor` added.
  Includes the cherry-picked EditorReassert fix (c3f89179).
- `UnitRenderer.cs` (AddSquad / AddRigged) and `UnitRenderer.RigJob.cs` (Squad / Rigged) are kept in step: the managed and Burst
  paths both carry the hole lerp, the flinch, the transitions and the kneel fit. `AddFigure` / `AddRigged` / `Rigged` take a
  new final `hitW` parameter (default -1).
- `UnitRenderer.Casualties.cs`: one line (the struck beat's frame B) — firelook owns the burning death in that file.
- `GameBootstrap.cs`: the foot branch of the vehicle-fx loop (the type test, no TrampleMark, `TryGetDigFrame` for the
  foxholes, the Blight skip) and `IsFoot` / `footMove` after it.
- `Core/PerfFlags.cs`: `OffInfantryAnim, OffFoxholes, OffFootMarks` at the end of the Off block; ParseOff / DescribeOff appended.
- `GameBootstrap.GrassField.cs`: the grass map version adds `fx.FoxholeGrassVersion()`, and one `fx?.DrawFoxholeGrass` line after
  `GrassLanes` (grassgpu / grassfix may touch the same lines).
- `GameBootstrap.FeedbackShots.cs` line 77 (battleKey whitelist) and the dispatch line after `fbforest`; `actionGame.js` one
  import and one stageScenario line; `tools/fb-shots.mjs` one `--scenario=infantry` line — one-line conflicts.
- No protocol or server rule change (the staging is dev only).

## Check in Play Mode
- A squad under light fire: only some men flinch, each on his own beat; kneeling and prone men stay down while they flinch.
- Halt a squad out of contact for 20 s: the men walk to a shallow arc of holes, dig, and sink in facing out; at 50 s the holes
  deepen. Move it: the men climb out and the holes fade.
- Stand → kneel → prone → kneel → stand (cover, suppression): the steps play, no sliding feet, kneel↔prone does not stand up.
- Kneeling on a hillside: the knee and feet stay on the ground.
- Drive an IFV and walk a squad and the repair drone team over grass, mud and snow: tracks behind the IFV only.

## Verification
- Last build c15 (commit 3366323d, 0 errors): `D:/Projects/se_scratch/fb/player_infantryanim`. The merge of
  feature/unity-client (7507c9cf) is not built by this lane.
- Captures `D:/Projects/se_scratch/fb/infantryanim_shots/a5` (c14, seed 3: foxholes on grass and sand, all men in their holes)
  and `a6` (c15, seed 3, the full run: stances flat / slope / snow / night, man clips, dig-in on grass, mud, sand, snow, the
  marks lane, the burning death; `rec.mkv` uncut).
- Foot marks: in code (foot units have no TrampleMark; the server's notePassage skips infantry). The a6 lane stills show twin
  track lines and the worn lane only where the IFV drove; the squad and drone team are not in those frames, so the stills
  support but do not prove it.
- Not run by this lane: tests, the load test, the 8,000-unit FPS comparison (the coordinator runs them after the merge).

## Release notes

### Visuals
- Hit infantry now flinch one man at a time, harder for a heavier hit, in the stance they are in: kneeling and prone men no
  longer pop up to standing height for half a second.
- A new kneel: weight on the rear leg, the knee on the ground, rifle up, the feet planted, fitted to slopes. Soldiers step
  into and out of it, go from kneeling to prone and back without standing up, and ease between walking and standing still.
- Infantry that dig in now make a foxhole each, a couple of metres apart in two staggered ranks across their front, with a
  spoil berm and no grass growing through, and climb into them; the spoil is pale on sand. The thin dig-in lines are gone.

### Fixes
- Infantry and the Repair Drone Team no longer leave tyre-like marks on the ground; IFVs now leave tracks, and the Blight's
  creatures no longer leave tank ruts and exhaust.
