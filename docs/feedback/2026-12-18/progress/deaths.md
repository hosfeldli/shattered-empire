# fb/deaths: infantry death falls and bodies that stay (2026-12-24)

User: "Improve the infantry dying animations and have more of their bodies stay lying around."

Branch fb/deaths from feature/unity-client 905ca854. Client only (the Blender rig bake and the Unity renderer); no server
change, no AI, cost, HP or mend knob touched, nothing in the Mire renderer (Horde/Mire*).

## Audit: how infantry died before

- **Clips.** The baked soldier rig (tools/blender/build_soldiers.py, SoldierAnim<role>.bytes) had seven death clips:
  die (back), die_fwd, die_spin, die_kneel, die_prone, die_blast, die_burn. The weapon stayed welded to the hands, so a
  dead man lay holding his rifle.
- **Who fell.** Only the squad's kill event left a body: one body at the event point (UnitRenderer.Casualties.cs). Men
  lost to damage while the squad lived simply vanished from the formation, so a squad shot down to its last man left
  one body. The clip was picked from the kill variant (shot / blast / burning / crushed) and a random choice; the fall
  never looked at where the shot or the blast came from, and the whole squad's figures went at once.
- **Bodies.** A ring of 96, each lying 22 s, drawn only within 30 m and only at camera distance up to 26 (tactical).
  So after any real fight the field was empty within half a minute, and nothing past tactical zoom.

## What changed

### New falls (tools/blender/build_soldiers.py, all nine roles rebaked)

`--anim-only` rebakes only the animation (`SoldierAnim<r>.bytes`), meshes untouched; an unchanged script reproduced the
committed SoldierAnim0.bytes byte for byte before any change. Six clips added after die_burn (the earlier clips keep their
frames; 42 clips, 1759 frames):

- **die_back** (48): hit in the chest, knocked back a step, sits down hard and goes over onto the back.
- **die_knees** (52): the knees buckle, he drops to them, sags, then folds forward onto his face.
- **die_crumple** (44): goes limp where he stands and crumples down and sideways into a curl.
- **die_tumble / die_tumble_l** (46 each): thrown sideways by a blast, a roll in the air, lands on the side (both ways).
- **die_thrown** (44): thrown forward off his feet by a blast behind him, lands face down and slides.

Every death clip now **drops the weapon**: at a release frame per clip the rifle (or launcher, MG, tube) leaves the hand,
arcs out and lands lying on its side beside the hips, while the hands keep their pose. SoldierRig.Fallback maps the new
clips onto the old ones, so an older bake still draws.

### Who falls, how and when (UnitRenderer.Casualties.cs)

- **Every man leaves a body.** `SquadLosses` watches each squad's man count each frame; a man lost to damage falls where
  his figure stood (his drawn position, heading, stance and last animation frame), not only at the squad's death.
  At the kill event every man still standing falls.
- **Desync.** Men cut down together each fall on their own beat: .05-.5 s apart at the kill, .04-.34 s for the extras
  of one hit, each clip played at .88-1.12 speed. Before his beat a man shows a flinch over his last frame, then the fall
  crossfades in over .2 s from the frame he was on (no pop, no T-pose).
- **By cause and direction.** The shooter's point (kill events now carry it), recent blasts (a ring of 64 from the
  impact events) and flame decide the fall:
  - shot from the front: knocked back (die, die_back) facing the shooter, or knees buckling / crumpling;
  - shot from behind: pitched forward (die_fwd) or knees buckling, away from the shooter;
  - shot from the side: spun round, crumpling or knees;
  - blast: facing it, thrown back (die_blast); with it behind, thrown forward (die_thrown); from the side, tumbling away
    from it (die_tumble, die_tumble_l); at the edge of the radius only knees or a crumple;
  - burning: die_burn; crushed: die_fwd or die_crumple; a prone man dies prone, a kneeling man falls from the knee.
- **On the ground.** A body lies on the terrain surface including crater relief (ChunkMeshJob.CraterRelief), so it sinks
  into a crater rather than floating over it; the pose is laid on the local slope (LieDead), and turns onto its heading
  over the first .3 s.

### Bodies stay (budget)

| | before | after |
|---|---|---|
| ring | 96 | 4096 |
| drawn at once (budget) | 96 | 3000 (Mire matches 1500) |
| lifetime | 22 s | 6 min, sinking away over the last 25 s |
| drawn to | camera 26, within 30 m | camera 52 (strategic), reach 2.4 x camera distance |

- Oldest first: past the budget the oldest tenth sinks into the ground before it is reused.
- LOD: at tactical zoom bodies are the rigged close figures with team gear; past 26 they go into the same instanced
  soldier batches as the far figures, thinned by seed up to 70% towards 52, and nothing past 52 (strategic), so the
  strategic map stays clean.
- Cheap at scale: frustum culled; a settled body caches its pose and instance (refreshed every 128 frames), so thousands
  of still bodies cost a copy each, no animation sampling.

`-perf-off deaths` (PerfFlags.OffDeaths) restores the old behaviour (96 bodies, 22 s, 30 m, kill-event only) for A/B;
`-stress-bodies N` lays N bodies round the first front of the stress scene and logs `SCALE bodies <segment>: laid, drawn`.

## FPS (stress scene: 8 civs, 8000 units, 4000 buildings)

Same player, A/B with `-perf-off deaths`, run interleaved off/on/off/on. The machine was not quiet: another lane's Unity
player build ran throughout, so the numbers swing by 2x between identical runs.

| run | far fps | middle fps | close fps | bodies laid / drawn (close) |
|---|---|---|---|---|
| before (baseclean player, quiet) | 36.1 | 10.0 | 22.3 | - |
| after, first build (quiet) | 38.3 | 10.0 | 20.3 | - |
| off 1 (loaded) | 15.3 | 3.0 | 6.5 | 0 |
| on 1 (loaded) | 8.5 | 2.7 | 6.2 | 1336 / 45 |
| off 2 (loaded) | 22.1 | 6.5 | 10.8 | 0 |
| on 2 (loaded) | 31.8 | 4.9 | 9.5 | 1328 / 49 |
| on, 3000 seeded (loaded) | 9.8 | 3.0 | 6.4 | 4335 / 327 (middle 3999 / 2108) |

The difference between off and on is inside the noise. The quiet before/after pair (far 36 to 38, middle 10 to 10,
close 22 to 20, units 29 to 33 ms close) is the best estimate: a few ms at the close zoom where the most rigged figures
are already drawn. The middle segment's low fps is the existing cost of 52k detailed instances, the same off and on.
**Re-measure on a quiet machine before release.**

## Captures (D:/Projects/se_scratch/fb/deaths_shots)

- `after3/deaths_cam_00..29` (tools/fb-shots.mjs --scenario=deaths): the body cam of an enemy rifleman as our squad
  opens up: the kneeling man beside him buckles and folds forward (01-04), bodies lying in the grass with rifles beside
  them (20-23), then the camera's own man falls (26-29). Ten frames .1 s apart per new body.
- `after2/deaths_close_*`: a close orbit over the squad while it is cut down; the men go at different moments.
- `after3/deaths_field_{close,tactical,battle,operational,far,strategic}`: the same twelve bodies after the fight at
  six zooms; at strategic nothing of them is drawn (no clutter).
- `q_seed_z10/fixed@10.png`: tactical view of a battlefield with 3000 bodies (2799 drawn) strewn over the field.
- `q_seed3000/{far,middle,close}.png`: the stress scene with 3000 seeded bodies; far (camera 80) draws none.
- `sheet/deaths1.png`: Blender contact sheet of the new clips with the weapons landing beside the bodies.

## Build note

One Unity build at a time through _tools/BUILD_LOCK; Accelerator flags on every build; ProjectSettings, the URP global
settings and SE_URP restored after each build. All builds clean (no compiler errors, no missing scripts).

## Release notes

- Infantry now fall by how they died: knocked back or pitched forward by where the shot came from, knees buckling, crumpling, thrown and tumbling away from a blast. They drop their weapons, and men in a squad fall on their own beat.
- Every soldier lost now leaves a body where he stood, not only the squad's last man. Bodies settle onto slopes and into craters.
- Bodies now stay on the battlefield for six minutes (up to 3,000 at once, 1,500 in Mire matches) and can be seen out to the operational zoom; the oldest sink away first, and the strategic map stays clear.

## Tests

`npm test` once at the end: 923 tests, 922 pass, 1 skipped, 0 fail; load test 1 / 1. Unity player build clean on the
Accelerator.
