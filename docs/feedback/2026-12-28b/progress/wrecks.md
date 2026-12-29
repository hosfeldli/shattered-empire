# Lane wrecks: progress (2026-12-28b)

Branch `fb/wrecks` (from dd6dbf0a). Worktree `D:/Projects/se_scratch/fb/polishmove`.

**Goal (lead's review of fb/terrainlook):** the burnt live-model wrecks looked almost like live tanks, only darker; a player
could mistake one for a working vehicle. The technical's wreck kept a charred gunner, and a pale panel on the tank wreck stayed
light. Wrecks must read as destroyed at close and at tactical/command zoom, without going back to the low-detail models.

**Status:** done, client only (server unchanged).

## What changed

- **Damage built into the models once at load** (`Battlefields/WarzoneRenderer.UnitWrecks.cs` `EditWreck`, through a new
  `ModelLibrary.GetEdited` hook). Each model and LOD is copied and edited once. There is one batch per model, as before, and
  nothing is allocated per wreck. The model is split into its connected pieces, and parts are found by shape:
  - **Burnt away:** fabric, skin and glass triangles (crews riding on the vehicle, canvas covers and tarps, windows and
    lamps), plus thin posts at the top (aerial whips).
  - **Tracked** (tank, autonomous tank, SP gun, IFV and the split tank hulls): the left track loop lies flattened on the ground
    beside the hull, slewed out at the rear. The side skirt over it is gone, so the bare road wheels show. The hull sits down on
    that side.
  - **Wheeled** (carrier, armoured car, lorry, rocket truck, AA vehicle, buggy, technical, field gun): the front-left wheel is
    gone and the nose drops onto that corner.
  - **Gun:** the tube (the longest slim piece on the centre line that reaches the model's front), plus whatever rides along
    it, droops 8 to 14 degrees about the breech. This applies to the tank, autonomous tank, SP gun, IFV and the thrown
    turrets.
  - The hull sits a little lower, and lies at more varied pitch and roll.
- **Material** (`InstancedLit.shader`, `_SE_Wreck` = 2):
  - Blackened metal: soot over the upper hull and streaking down the sides.
  - Rust-orange patches on the sides and low down, at a finer grain than the camouflage, so they don't read as paint.
  - Grey ash on the decks.
  - None of the paint, light panels or team markings survive.
  - No unit lift, rim light, team rim or specular sheen: the sky's sheen was what lit the "pale panels".
  - Burning wrecks glow orange in flickering patches low in the hull, and smouldering ones glow faintly. The heat is carried in
    the instance colour's alpha.
- Smoke and fire were already there and are unchanged: a burning wreck has fire and an oily column, then smoulders with thin
  smoke for 150 s (server `WRECK.smoulder`). The scorch decals under the wreck are also unchanged.
- **`-perf-off wreck2`**: the fb/terrainlook wrecks exactly as they were (plain models, `_SE_Wreck` 1, old tint and sink).
  **`-perf-off unitwrecks`** still gives the old typed wreck models.
- **Fixed in the base:** `PerfFlags.DescribeOff()` had a stray `;` from the terrainlook merge (`""); + (OffTrench2 …`), which
  broke compilation. It is now one expression, the same fix as main's 21e4132b.

## Files

- `Runtime/Battlefields/WarzoneRenderer.UnitWrecks.cs` (most of the work)
- `Runtime/Rendering/ModelLibrary.cs`: `GetEdited` plus an optional `edit` parameter on both decoders.
- `Runtime/Resources/Shaders/InstancedLit.shader`: the `_SE_Wreck > 1.5` branch, the glow, and the lift and specular
  exclusions.
- `Runtime/Core/PerfFlags.cs`: `OffWreck2` and the DescribeOff fix.
- `Runtime/App/GameBootstrap.WreckShots.cs` (new), a line in `GameBootstrap.FeedbackShots.cs`, and `tools/fb-shots.mjs`
  `--scenario=wrecks`.

## Verification

- Unity player build: 0 errors (`D:/Projects/se_scratch/fb/wrecks_runs/build3.log`).
- Captures: `node tools/fb-shots.mjs --scenario=wrecks --map=medium --seed=3`. The before run adds `--perf-off=wreck2`.
  Output is in `D:/Projects/se_scratch/fb/wrecks_runs/after3/` (final) and `before1/`:
  - `wr_<type>_close` and `wr_<type>_tactical`: each vehicle beside its cold wreck.
  - `wr_row_battle`, `_tactical`, `_command` and `_strategic`: the live row with a wreck behind each vehicle.
  - `wr_row_burning`, `wr_row_smoulder` and `wr_tank_burning_close`.
  - `wr_field_tactical`: 600 wrecks.
  - The main menu is in `menu_after/` and `menu_before/` (`-tl-menu`).
- Perf (`FB-SHOTS wreckperf`): tactical camera, a field of 600 wrecks against the row's 12, alternated 3 s windows. Other
  players ran on the PC at the same time, so the numbers are noisy:

  | build | 600 wrecks | 12 wrecks |
  |---|---|---|
  | before (wreck2 off) | 73.4 | 80.8 |
  | after, pass 1 | 75.2 | 77.7 |
  | after, pass 2 | 60.4 | 67.0 (a loaded run; the gap is the same) |
| after, final (`after3/`) | 76.9 | 80.1 |

  The cost of 600 wrecks is about the same before and after. The edited meshes have fewer triangles (crew, canvas and glass
  are gone), and the extra shader work is a few noise samples on the wreck material only.

## Play Mode checks

- Kill a tank, an IFV and a technical:
  - The tank and IFV: no crew, no aerials, the gun drooped, and the left track flat on the ground with the road wheels bare.
  - The technical: no gunner and a front wheel gone.
  - All: black and rust, never the side's colour. A burning hull glows.
- At tactical and command zoom, wrecks are dark brown-black blocks with no blue or red rim. Live vehicles keep theirs.
- `-perf-off wreck2`: the previous look.

## Merge notes

- `PerfFlags.cs`: my DescribeOff fix matches main's 21e4132b. If git shows a conflict there, keep one expression ending in
  `(OffWreck2 ? "wreck2," : "") + (OffTrench2 ? "trench2," : "");`.
- `InstancedLit.shader`: the wreck branch and two conditions. Any lane touching the unit lift block or `SE_Specular` lines
  will conflict nearby.
- `ModelLibrary.cs`: an additive method and a parameter.

## Release notes

**Visuals**
- Destroyed vehicles now read as wrecks at a glance: crews and canvas are burnt away, glass and aerials are gone, guns droop, tracks are thrown, and wheels are blown off. The hull sits low and askew, black with rust, and never shows its side's colours.
- Burning wrecks glow from inside as they burn, then smoulder faintly.
