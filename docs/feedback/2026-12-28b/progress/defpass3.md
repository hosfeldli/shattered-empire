# Lane defpass3: progress (2026-12-28b)

Branch `fb/defpass3` (from 620115e1). Worktree `D:/Projects/se_scratch/fb/polishfx`. Client and Blender only; no server
change.

The goal: every defensive building should be clearly better and recognisable on its own from the command and tactical
cameras. Two requirements were added during the lane:
- The AA should look like a SAM site.
- The walls should look realistic, not like a castle.

## P1: SAM sites (done)

- **The AA battery body** (`build_defense_bodies.py d_aa`) is now a revetted SAM site:
  - a horseshoe earth berm with a sandbag lip, open at the rear;
  - an octagon launcher pad with a turntable ring, hazard bearing marks and launch scorch;
  - a fire-control shelter with a door, AC unit and antennas;
  - a radar trailer on outriggers with a mast;
  - a generator, cable runs and a reload rack of two missiles.
- **The AA heads** (`build_defenses.py aa_head`) and **the perimeter AA turret** (`build_turrets.py pt_aa`) are trainable
  missile launchers built from the shared kit `tools/blender/se_sam.py`:
  - one, two or three missiles a side by level, each with a red band and a radome;
  - an optical tracker from level 2, a tracking dish at level 3;
  - no gun barrels.
- **Search radar** (client, `CityRenderer.UpgradeKit` MountSearch): a pale slatted array with an IFF bar turns on the
  trailer mast. It goes away at damage stage 2 and above. Switch it off with `-perf-off=samradar`.
- **The construction site** shows the SAM site: `Def_aa_base` is copied from the new `Bld_aa_battery_s0`.
- Not checked: the HQ AA. The HQ roof mount (`CentreTurret`) draws `AtHeads`, not the AA heads, so whether it shows the
  new launcher was not seen in any capture.

## P2: All defences readable from above (done)

- **Team trim.** Every turret head has a separate `<head>_team` mesh (12–72 triangles), drawn in the team colour in its
  own instanced batch (`CityRenderer.Defenses AnimateTurrets`, `TrimOf`). The team stripes on shield lips, roofs and
  breeches stay visible even when the body is dimmed. Switch: `-perf-off=deftrim`.
- **Bigger heads.** Field heads are drawn larger, and the muzzle points scale with them (`HeadScale`):

  | Type | Scale |
  |---|---|
  | turret and AT pit | 1.25 |
  | SAM | 1.2 |
  | artillery | 1.15 |
  | perimeter turret | 1.2 |
- **AT gun:**
  - a heavier tube with a thermal sleeve;
  - camo on the pedestal, shields and roof;
  - level 2 has a closed roof plate.
- **Artillery:** camo, a barrel sleeve, a rusted breech, a team stencil and red/white aiming poles.
- **Bunker:**
  - a pale concrete roof-slab rim with camo patches;
  - MG barrels in the flank slits;
  - soot over the visors.
- **AT pit and artillery post:** concrete revetment caps and apron soot.
- **Perimeter turret (city_turret2):** a pale coping and a 16-segment hazard/gun ring round the race.
- **Kept:**
  - buildfeel's dressing (`DefenceDress.cs`: two small edits, so the AA has no shell pile and its dressing is moved
    aside);
  - defpass2's four damage stages;
  - the staged `_lo`/`_lod2` bodies and the GPU-LOD head batches.

## P3: Walls and gates as a modern perimeter (done)

`CityRenderer.Walls2.cs` is rewritten, and the merlons, castle towers and banners are gone.

| Level | Wall | End posts |
|---|---|---|
| 1 | HESCO cells with mesh joints, straps and concertina wire every two cells | sangars: HESCO with a sandbag parapet and tin roof |
| 2 | concrete T-walls with foot and stem, joints, lifting loops, rust runs and grime; team paint on every other panel top | concrete guard posts with hooded slits and a lamp |
| 3 | taller blast walls with wire every three panels | guard towers on four legs with a cab, a bag sill and a floodlight pole |

- **Gates:**
  - HESCO piers at level 1, team-capped concrete columns from level 2;
  - hazard stripes, lamps and a guard booth;
  - a raised red/white barrier arm and a jersey-block chicane.
- **Kept:** unitexit's sliding leaves, and the static leaves under `-perf-off=gates`.
- **Damage** keeps three steps:
  - cracked: spalling and soot;
  - toppled: panels lying outward with rebar, or burst HESCO cells spilling fill;
  - wrecked: stumps and a post stump at the breach.
- The cost is unchanged, the colours carry the team, and `GatePierH` and `GatePierW` are retuned (used by Gates.cs).
- **No fallback:** there is no switch back to defpass2's castle look. `-perf-off=walls2` still draws the pre-defpass2
  wall.

## Triangles

Full / `_lo` / `_lod2` for the bodies; full / `_lod1` / `_lod2` for the heads.

| Model | Before (620115e1) | After |
|---|---|---|
| Bld_bunker_s0 | 5128 / 1316 / 410 | 5360 / 1516 / 428 |
| Bld_turret_s0 | 9210 / 1858 / 306 | 9222 / 1870 / 318 |
| Bld_aa_battery_s0 | 3682 / 838 / 294 | 5962 / 1522 / 310 |
| Bld_artillery_post_s0 | 12552 / 2942 / 498 | 12564 / 2954 / 510 |
| Bld_city_turret2_s0 | 1488 / 456 / 118 | 1772 / 484 / 140 |
| Def_at_head1 / 2 / 3 | 836 / 924 / 656 | 1004 / 1184 / 800 |
| Def_aa_head1 / 2 / 3 | 1028 / 1500 / 1872 | 1052 / 1624 / 2260 |
| Def_artillery_head | 764 / 304 / 114 | 1164 / 464 / 174 |
| Def_pt_aa1 / 3 | 976 / 1780 | 1012 / 2116 |
| `_team` trim meshes | - | 12–72 each |

## Perf

Method: the construct scenario with the defence field (`SE_FB_DEFENCES=1`), `--vsync=0`, 1920×1080, high quality. FPS is
the per-shot figure from fb-shots.log. Other lanes' players were running at the same time, so the numbers carry noise.

| Run | Field tactical | Field command | Mean of 59 defence shots | Min |
|---|---|---|---|---|
| after | 62.8 | 58.7 | 72.3 | 27.3 |
| `-perf-off=defpass3` | 59.3 | 56.5 | 76.5 | 56.5 |
| before (player_defpass2) | 53.5 | 49.4 | 55.0 | 30.6 |

There is no measurable cost. The min of 27.3 is the first close shot after load. The walls scenario averaged 65.7 FPS
(min 40.9).

## Shots

- Before | after pairs, at the same camera: `D:/Projects/se_scratch/fb/defpass3_shots/pairs/` (66 jpgs).
  - Defences: `cons_def_<type>_<hp>_{close,tactical}`, covering the damage stages (80/50/15, chipped, breached,
    wrecked).
  - Walls: `walls_l{1,2,3}_{close,low,tactical,gate}`, `walls_damage_*`, `walls_breach_*`, `walls_exit_*`.
- Overview at command height: `pairs/cons_field_operational.jpg` and `pairs/cons_field_tactical.jpg`.
- Raw captures: `D:/Projects/se_scratch/fb/defpass3_shots/raw/`, sets `def_after2`, `def_before`, `def_off`,
  `walls_after` and `walls_before`.

## Tests

`node --test test/*.test.js`: 1062 pass, 0 fail, 1 skipped. `npm run test:load`: pass.

## Play Mode checks still to do

- Watch the SAM launcher train and fire. The muzzle is at forward .10 and up .18, times the scale.
- Check that the team trim follows the head yaw.
- Check that the walls' sliding gates open with units leaving.

## Release notes
### Visuals
- AA batteries are now SAM sites: a missile launcher that turns to track aircraft, a spinning search radar, a fire-control shelter and spare missiles, all dug in behind an earth berm. Perimeter AA turrets carry missile launchers too.
- Every defence is easier to tell apart from above: bigger guns, camouflage paint and wear, pale concrete roofs and rims, and team-coloured stripes on every turret.
- City walls are now a modern military perimeter: HESCO barriers, then concrete T-walls, then tall blast walls, with razor wire, sangars and guard towers with floodlights. Damaged walls crack, then panels topple, then the wall is wrecked.
- City gates are steel gates with a guard booth, a barrier arm, hazard stripes and a concrete-block chicane on the approach.
