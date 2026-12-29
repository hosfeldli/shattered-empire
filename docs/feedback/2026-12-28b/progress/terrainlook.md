# Lane terrainlook: progress (2026-12-28b)

Branch `fb/terrainlook` (from 7d6aedbb). Worktree `D:/Projects/se_scratch/fb/polishmove`.

The user, asked whether the generator should add steep slopes vehicles can't climb so hills read clearly: "Nothing that
would hinder gameplay." On the construction-site trucks and the main-menu wrecks: "They can stay as long as they are as
high quality as other vehicles in the game."

**Status:** items 1 and 2 done, in separate commits. Verified by the full test suite, a Unity build and before/after
captures on three seeds (below).

## Item 1: relief you can see from the command camera (done, client only)

**What was there.** fb/infra's relief pass (I1) gives open ground rolling hills, ridgelines and dales, but every slope
must stay drivable. That means at most about 8 degrees, within a lowland band of .02 to .34 elevation. From the command
camera (zoom 30, pitch about 60 degrees) the sun barely shades slopes that gentle, so the ground looked flat.

**Rejected first: bolder relief on the server.** I tried broad swells in `server/sim/procMaps.js` (larger-scale lowland
waves under the same grade cap) and measured them with `tools/infra-terrain-metrics.mjs --compare` on 15 maps (auto,
open, rivers, lanes and highlands, 3 seeds each):

| | height std | readable | wheeled-blocked hexes | route failures | cut-pair rate | path / straight |
|---|---|---|---|---|---|---|
| infra relief (base) | .0696 | .5032 | 132.9 | 0 | 1.51 % | 1.239 |
| + broad swells | .0696 | .5088 | 147.7 | 0 | 1.44 % | 1.312 |

The lowland band clamp, not the grade cap, limits how much relief there can be. So the swells added no height spread,
blocked about 11 % more wheeled hexes and made routes 6 % longer. I reverted them. **The server is unchanged**, so route
failures, cut pairs and wheeled-blocked hexes are exactly as on base. For reference, infra's own relief-off vs relief-on
numbers: height std .0602→.0696, blocked 146.5→132.9, cut pairs 4.12 %→1.51 %, failures 0→0.

**What changed (shading only; heights, slopes, pathing and the material choice untouched)**
- **The lie of the land (`Landscape/ReliefField.cs`).** A per-hex RGHalf texture with the same mapping and sampler as
  the ground texture.
  - r: the hex's height minus its surround about 2 hexes out (3 blur passes).
  - g: the hex's height minus its surround about 6 hexes out (14 passes).
  - The blur runs over land hexes only, on a worker task, re-run when the terrain geometry changes (at most every 1.5 s).
  - Heights are capped at the lowland top (1.14), so mountain feet don't read as hollows. Rivers count at bank height.
- **Hillshade (`Terrain.shader`).** On gentle land the light sees the large-scale slope steepened (x1.6, less at close
  zoom). Steep ground, base aprons and town paving are left alone. The material and grass choice still read the true slope.
- **Hollow shade and height tint (`SECommon.hlsl` `SE_LieOfLand`/`SE_HollowShade`, `Terrain.shader`, `GroundOverlay.shader`
  roads).**
  - Hollows and dales are a little darker (up to -17 %); crowns are a touch lighter (+7 %).
  - Crowns lean drier and hollows lusher in the grass mix.
  - Roads get the same hollow shade, so they don't float over it.
- **`-perf-off relief`** (or `terrainlook`): no relief texture is built, and the ground is lit as before.

**Perf.** FB-SHOTS tlperf A/B at the command camera, the shading toggled in 3 s windows six times. The captures ran four
players in parallel, so absolute FPS is low.

| seed | relief on | relief off |
|---|---|---|
| 3 (earlier, single run) | 78.4 | 75.1 |
| 3 | 19.5 (17.6 in the before run) | 19.5 (17.4) |
| 777 | 16.8 (20.0) | 16.3 (20.6) |
| 12019 | 16.3 (15.0 in the before run) | 15.7 (15.1) |

The difference is within noise. The cost per pixel is one extra texture sample. The CPU cost is a background blur of
about 70 k hexes when the terrain changes.

## Item 2: construction-site trucks and the wrecks (done)

**What was there.**
- **Site lorries.** The cargo-truck body model has no wheels (the units add them), so the materials lorry and the crane
  truck stood on their mudguards, in flat yellow or grey.
- **Wrecks** (on the battlefield and in the main-menu scene: tank, armored car, technical). They used the typed wreck
  models of 2026-12-13. Those predate the realistic vehicle passes of 2026-12-22/23 and carry about a third of the detail;
  the armored car even used the APC wreck. Close up, they were visibly cruder than the live vehicles beside them.

**What changed**
- **Site trucks (`Cities/CityRenderer.Construction.cs` `STruck`).** The atlas body with the owner's field-paint markings
  (UnitRenderer.TeamMarking style), on six wheels at the units' axle positions. `-perf-off sitetrucks`: the old look.
- **Wrecks from the live models (`Battlefields/WarzoneRenderer.UnitWrecks.cs`, `InstancedLit.shader` `_SE_Wreck`).**
  - Each wrecked vehicle is drawn with the current merged LOD model of its type: 16 models, LOD2 beyond 48. Each sits at
    the type's live scale and track or wheel stance, tilted to the ground and sunk a little.
  - A wreck material burns the paint to soot and rust in patches, lays grey ash on upper faces, keeps a little faded paint
    low down, removes team markings and is matte.
  - The instance colour carries the burn stage: burning, smouldering or cold.
  - A thrown tank turret uses the model's own turret, set aside and askew.
  - Air wrecks and unknown types keep the typed wrecks. `-perf-off unitwrecks`: the old typed wrecks. The menu wrecks are
    battlefield wrecks, so they get the same upgrade.

## Verification

- **Tests:**
  - `npm test`: 1060 tests, 1059 pass, 1 skipped, 0 fail; `test:load` 1/1 pass. This includes horde-mode, horde-packs
    (SE_RELIEF=0) and infra-2026-12-28.
  - The server is unchanged from base.
- **Unity:** player build succeeded, 0 errors (`D:/Projects/se_scratch/fb/terrainlook_runs/build2.log`), only the
  pre-existing shader warnings.
- **Captures** (`node tools/fb-shots.mjs --scenario=terrainlook --map=medium --seed=N`, before with
  `--perf-off=relief,unitwrecks`), all in `D:/Projects/se_scratch/fb/terrainlook_runs/`:
  - Relief, seeds 3, 777 and 12019: `after_sN/` and `before_sN/`, in `tl_relief_K_cmd` (command camera), `_mid` and `_low`.
    The three lowland spots with the most relief are chosen automatically, and `tl_home_cmd` is the start base.
  - Vehicles beside their wrecks: `tl_veh_<type>_close`, `_tactical`, `tl_veh_row_battle` and `tl_veh_row_command`, in the
    same folders.
  - Site trucks: `after_construct/` and `before_construct/` (`--scenario=construct`, `--perf-off=sitetrucks`). The lorry is
    in `cons_barracks_60_combat`.
  - Main menu: `after_menu/` and `before_menu/` (the player alone with `-tl-menu <dir>`, before with
    `-perf-off unitwrecks`): `tl_menu_view` and `tl_menu_wreck_K_<type>_close` / `_mid`.

## Play Mode checks

- Command camera over open lowland: hills, ridges and dales should read as soft light and shade. There should be no dark
  rings at mountain feet or around base pads.
- `-perf-off relief`: the old flat look.
- Wrecks: a destroyed tank, armored car or technical should look like its live model burnt out, not a blocky stand-in.
- Construction: the materials lorry (frame and walls stage of big buildings) and the crane truck should stand on wheels.

## Merge notes

- `Battlefields/WarzoneRenderer.cs`: an enum range, two setup calls and a branch in `Wreck()`. fb/defpass2 works on
  trenches and defences nearby.
- `Cities/CityRenderer.Construction.cs`: a new `STruck`, the `Wheel` kit entry and both truck call sites. fb/defpass2
  works on placement in this file.
- Small additions to `Core/PerfFlags.cs`, `App/GameBootstrap.cs`, `App/GameBootstrap.FeedbackShots.cs`,
  `InstancedLit.shader`, `Terrain.shader`, `SECommon.hlsl`, `GroundOverlay.shader` and `tools/fb-shots.mjs`.
- New files: `Landscape/ReliefField.cs`, `Battlefields/WarzoneRenderer.UnitWrecks.cs` and
  `App/GameBootstrap.TerrainLookShots.cs`.

## Open decisions

- Relief that reads more boldly than this needs steeper slopes (not drivable) or a wider lowland band (more hills-class
  ground), and the user ruled out anything that hinders gameplay. The shading is as far as it goes without that.
- The live models include their crew figures, so a technical's wreck keeps its gunner, charred. That could be stripped
  with a crew-free mesh if it reads oddly.

## Release notes

**Visuals**
- Hills, ridges and dales on open ground now read clearly from the command camera: gentle slopes catch the light, hollows sit a little darker and lusher, and crowns a touch drier. Slopes, pathing and gameplay are unchanged.
- Construction-site lorries and crane trucks now stand on wheels and wear their owner's field paint, matching the cargo trucks in your army.
- Destroyed vehicles (on the battlefield and in the main-menu scene) now leave burnt-out wrecks of their real models: soot, rust and ash, with a tank's turret thrown aside.
