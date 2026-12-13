# Animation contract (GPU-baked, instanced)

- **Owner:** art agent. **Started:** 2026-12-12. Direction: [VISUAL_DIRECTION.md §10](VISUAL_DIRECTION.md#10-animation-direction).
- This file is the contract between the people who **author** clips (tools/blender/build_soldiers.py, build_horde.py) and the people who **play** them (SoldierRig.cs, the skinning code in InstancedLit.shader, UnitRenderer infantry code, HordeLit). Change it here first, then on both sides.

**Skeleton (2026-12-12, stylised-realism pass):** real proportions: shoulders at .748 (0.78 of the 0.96 height to the crown), chest bone .58 to .785, head bone from .785, elbows .565, wrists .415, weapon bone at (.056, .15, .752) so the aim poses put the cheek on the stock (head pitched .38). Same 14 deform bones, same clip names and layout.

**Status (2026-12-12):** implemented on both sides. All 7 roles are baked in SEA2 with every clip in §3 (layout in CATALOG.md, "Infantry animation"); `SoldierRig`, the shader and `UnitRenderer` play them as in §4 and §5. Not yet used: `die_kneel` and `die_prone` (casualties don't know the man's stance), and `throw` (no grenade event is mapped yet).

## 1. Hard constraints

- One instanced draw per role (body) plus one per role (team overlay). No Animator, SkinnedMeshRenderer, GameObject, material or allocation per soldier.
- Every vertex follows one or two bones: `uv0.x` = first deform bone; `uv0.y` = 0 (rigid) or (second bone + 1) + its weight, the weight in [0, 0.5] (2026-12-12, smooth skinning for the remodelled infantry; tools/blender/se_skin.py writes it, the skinning block of InstancedLit.shader reads it; older rigid meshes stay valid). The bone matrices for every baked frame live in one float texture per role (`_SE_AnimTex`, 3 texels per bone per row, row = frame).
- Clips are baked in place (no root motion). The renderer moves, turns and grounds the figure; clips only pose it. Exceptions that need a body offset (prone drop, blast death travel) are keyed on the `root` bone and stay within about one body length.
- A per-instance float4 colour is the only per-soldier channel. Its encoding is in §4.

## 2. Bake format (SEA2)

```
'SEA2'  u32 bones  u32 frames  u32 clips  u32 upperMask
clips x { char name[16] (ASCII, NUL padded)  u32 start  u32 count  f32 fps  u32 flags }   // 32 bytes each
frames x bones x 3 rows x float4   // the 3x4 skinning matrix (Unity space) of each deform bone, row-major
```
- `flags` bit 0: loops. Bit 1: holds the last frame (deaths, transitions end poses). Bit 2: has a contact (fire) key at frame `start + 1` (reserved).
- Each clip is followed by one spare frame that repeats its loop-closing key (loops) or its last key (one-shots), so the shader can interpolate `f` to `f + 1` without bleeding into the next clip. `count` excludes the spare.
- `upperMask`: bit b set when deform bone b belongs to the upper body (chest, head, arms, weapon, and any spine or hand bones that are added). Used by the layered blend (§4).
- `SoldierRig` reads SEA2 and still reads SEA1 (14 bones, `upperMask` defaulting to chest, head, arms and weapon).
- Bone order is free (the file says how many), but the mesh's `uv0.x` and `uv0.y` must index the same order. The 14-bone skeleton from 2026-11 is the baseline: `hips chest head upperarm.L forearm.L upperarm.R forearm.R thigh.L shin.L foot.L thigh.R shin.R foot.R weapon`. Adding bones (spine, neck, hands, a second weapon or prop bone) is allowed.

## 3. Clip set (infantry, every role)

All names are lower case, at most 15 characters. Every role bakes every clip with its own weapon handling (pistol, rifle, carbine, launcher, mortar crew). Frame counts are guidance at 30 fps.

| Clip | Loop | Frames | Use and notes |
|---|---|---|---|
| `idle` | yes | 60–90 | Calm, weight on both feet, breathing, small drift. |
| `idle_look` | yes | 90–120 | Looks around slowly, shifts weight, glances behind. |
| `idle_check` | yes | 90–120 | Checks the weapon or adjusts kit, then settles. |
| `walk` | yes | 30 | Low ready. Stride is the baked cycle length the renderer locks to distance (see the gait lock note below the table). |
| `walk_aim` | yes | 30 | Advancing with the weapon shouldered, knees bent, smooth upper body. |
| `run` | yes | 20 | Port arms. |
| `dash` | yes | 18 | Bounding sprint (posture 3 rush/bound, and dashes to cover): crouched, head low, weapon low across the body. |
| `retreat` | yes | 40 | Broken, falling back (posture 4): running, weapon low, glancing back over the shoulder. Two strides per loop. |
| `dive` | no | 30 | Hit the dirt (posture 5, about 1.2 s): lunge forward and down, land on the elbows in the `prone` pose. |
| `crawl` | yes | 40 | Prone crawl, elbows and knees. |
| `aim` | yes | 40 | Standing, shouldered, staggered stance, sway. |
| `fire` | no | 8 | Standing shot: kick into the shoulder, muzzle climb, recovery (1.5x real amplitude). Must start and end on the `aim` pose. |
| `reload` | no | 60–75 | Standing magazine change; ends on `aim`. Launcher: reload a rocket. |
| `kneel` | yes | 40 | Kneeling aim (right knee down). |
| `kneel_fire` | no | 8 | Ends on `kneel`. |
| `kneel_reload` | no | 60–75 | Ends on `kneel`. |
| `prone` | yes | 60 | Prone aim, elbows planted, small breathing. Root keyed down. |
| `prone_fire` | no | 8 | Ends on `prone`. |
| `prone_reload` | no | 75 | Ends on `prone`. |
| `to_kneel` | no | 12 | Stand (aim) to kneel. Anticipation: hips drop first. |
| `from_kneel` | no | 12 | Kneel to stand. |
| `to_prone` | no | 20 | Stand to prone: drop to a knee, hands forward, down. |
| `from_prone` | no | 24 | Prone to stand: push up, knee, rise. |
| `cower` | yes | 45 | Suppressed: crouched low, head tucked, weapon held close, flinching. |
| `flinch` | no | 12 | Hit reaction while standing (upper body snaps back and recovers). Played as an upper-body layer. |
| `throw` | no | 30 | Grenade throw from a crouch. |
| `work` | yes | 48 | Kneeling at work (engineer repairs, digging, setting charges). Every role bakes it. |
| `hop` | no | 16 | Short step down into a trench (existing). |
| `deploy` | yes | 48 | Kneeling over a weapon, working it: mortar crew (existing). |
| `die` | no | 40 | Shot, falls backward (existing). Holds the last frame. |
| `die_fwd` | no | 40 | Crumples forward onto the knees and face. |
| `die_spin` | no | 40 | Hit from the side, twists and falls sideways. |
| `die_blast` | no | 45 | Thrown by an explosion: lifted and tumbled backward, limbs loose, lands and settles (ragdoll-like, keyed with a ballistic arc). |
| `die_kneel` | no | 36 | From kneeling: slumps sideways. |
| `die_prone` | no | 30 | From prone: a jolt, then still. |
| `die_burn` | no | 60 | Burning: staggers, arms up and flailing, drops to the knees and collapses forward. |

**Gait lock (2026-12-13, unit art; no foot skating):** every gait clip is keyed on each frame, so a planted foot moves back at one constant speed, and the hips vault over the stance leg by what the straight leg needs to reach the foot (`build_soldiers.py` `LEG`), so the IK always lands it. Each clip covers `2 x stride / planted share` of ground per loop, in rig units (`SoldierRig.Travel`): walk .607, walk_aim .5, run 1.364 (a short 22 % contact with a flight phase; it swept +-.29, out of reach, before), dash 1.35, retreat 2.727 (two strides), crawl .28. `UnitRenderer.AddRigged` plays each one loop per that travel x the man's build (his x/z instance scale): the man's rig phase turns once per `RigCycleUnit` (.8) x figure scale of ground. The old shared .056 lock ran the walk 32 % fast and the run at 58 % of its baked stride. A clip re-tuned in Blender must update `SoldierRig.Travel`.

The runtime falls back gracefully when a clip is missing (SoldierRig.Has): `walk_aim` to `walk`, `dash` to `run`, `crawl` to `prone` or `walk`, transitions to a crossfade, `*_reload` to the stance's idle, deaths to `die`, `cower` to `kneel`, `work` to `deploy`, `idle_*` to `idle`.

## 4. Per-instance encoding (skinned instances)

The instance colour alpha marks a skinned instance (`a >= 1.5`, as before).

- **Single clip (legacy, still valid):** `rgb` = tint, `a` = 2 + frame (fractional frames interpolate).
- **Two-pose blend:** `g < 0` marks it.
  - `r` = packed tint: `R8 * 65536 + G8 * 256 + B8` (an exact integer in a float; R8 = round(saturate(r) * 255)).
  - `a` = 2 + frame A (the current clip).
  - `g` = -(2 + frame B) (the clip being blended with).
  - `b` = weight of B in [0, 1] for a **full-body crossfade**, or 2 + weight in [2, 3] for an **upper-body layer** (only bones in `upperMask` take B; the legs and hips keep A).
- Uses: crossfades between clips (0.15–0.3 s; deaths and transitions start without a fade), firing and reloading on the move (`fire` or `reload` layered over `walk_aim`), flinches layered over anything.
- The team-colour overlay instance repeats the same encoding with its own tint.
- The shader blends the two bones' 3x4 matrices linearly (each already interpolated between its frame and the next). This is exact for identical poses and acceptable for crossfades of 0.3 s or less between related poses.

## 4b. Per-man variety (2026-12-13)

- **Seed:** the man's height-to-build ratio (instance scale y / x), which `AddRigged` snaps to 1/2000 steps; casualties get a position-seeded ratio. The shader (InstancedLit `SE_ManSeed`) hashes it, so no instance channel is used.
- **Vertex colour alpha** of a skinned vertex carries a variant code (255 = none): code = mode * 32 + bit. Modes: 0 show the part if the bit is set, 1 hide it (it collapses to its bone origin), 2 uniform becomes skin (rolled sleeves), 3 stubble, 4 alternate kit colour. Bits and odds: 0 no glasses .6, 1 helmet goggles .35, 2 rolled sleeves .35, 3 grenade pouches .5, 4 no bedroll .4, 5 stubble .45, 6 scarf .3, 7 no knee pads .2, 8 ranger-green pouches .4. Authoring: material `<key>~<variant>` in se_soldier.py (VARIANT table).
- **Always per man:** skin tone (6 tones on SKIN vertices), uniform fade, camouflage mirrored and/or moved to the other half of the layer.

## 5. Runtime state machine (UnitRenderer)

Inputs: squad motion (speed, direction), combat state (fighting, under fire, shot times, reload cadence), the server's stance and flags, trench, cover and mortar state, death events. The combat agent decides which state a unit is in on the server (stance, suppression, reload); the renderer maps that state to clips and adds per-man variation.

Server wire (combat, docs/agents/REQUESTS.md; decoded into UnitStore by client-perf): unit flags bits 17–19 = posture (0 stand, 1 cover/kneel, 2 prone, 3 rush/bound, 4 retreat/broken, 5 dive ≈1.2 s, 6 hull-down, 7 reversing); bits 20–21 = suppression (0 calm, 1 shaken, 2 suppressed, 3 pinned). The `kill` event's `dv` = death variant: 0 shot, 1 blast, 2 burning, 3 crushed, 4 catastrophic (vehicles). Posture wins over the client's own derivation when present; the client derivation (cover dash, trench, mortar crew) stays as the fallback and for detail the server does not send.

| Posture / suppression | Clips |
|---|---|
| 0 stand | as below by motion and combat |
| 1 cover / kneel | `to_kneel` → `kneel` (+ `kneel_fire`, `kneel_reload`); `dash` while reaching the spot |
| 2 prone | `to_prone` → `prone` (+ `prone_fire`, `prone_reload`); `crawl` when moving |
| 3 rush / bound | `dash` |
| 4 retreat / broken | `retreat` |
| 5 dive | `dive`, then `prone` |
| suppression 2 | stance kept, heads down: `kneel`/`prone` favoured, fewer shots shown |
| suppression 3 pinned | `cower` (or `prone` if prone) |
| `dv` 0 shot | `die`, `die_fwd` or `die_spin` by the shooter's direction; `die_kneel` / `die_prone` by stance |
| `dv` 1 blast | `die_blast`, the figure yawed away from the blast |
| `dv` 2 burning | `die_burn` |
| `dv` 3 crushed | `die_fwd`, flattened by the renderer |

| State | Clip (with per-man variation) |
|---|---|
| Halted, calm | `idle` / `idle_look` / `idle_check`, picked per man and re-picked every 6–15 s |
| Moving, calm | `walk` or `run` by speed |
| Moving, engaged | `walk_aim`, with `fire` layered on his shots |
| Engaged, standing / kneeling / prone | `aim` / `kneel` / `prone`; `*_fire` on each shot after his reaction delay; `*_reload` every N shots |
| Going to cover | `to_kneel` or `to_prone`, then the stance; `dash` when the spot is more than about 1.5 m away |
| Suppressed (pinned) | `cower`, or `prone` and `crawl` |
| Hit, survives | `flinch` layer |
| Killed | death picked by cause and stance: explosive → `die_blast`; kneeling → `die_kneel`; prone → `die_prone`; otherwise `die`, `die_fwd` or `die_spin` by the shooter's direction |
| Engineer building or repairing | `work` |

## 6. Vehicles (no skeleton)

Vehicles are rigid parts drawn as separate instances (hull, turret, barrel, wheels, trims) or one merged low LOD. Motion is computed per vehicle on the CPU from server state, with no allocation:
- turret traverse and gun elevation at a limited, eased rate toward the target; barrel recoil (fast back, slow return) and a hull rock along the firing axis;
- suspension: pitch on acceleration and braking, roll in turns, small terrain bumps; weight follows a damped spring per vehicle;
- wheels and road wheels spin by the distance travelled; idler and sprocket likewise; track scrolling needs shader support (request to the world agent) or modelled link segments;
- aircraft: bank and pitch from the flight model; rotor discs spin with blur cards at speed.
