# Every ruin is a destroyed base (fb/allruins, 2026-12-23)

The user: "Replace all ruins with the destroyed base visual and remove the old ruins."

## What happened before

Three different looks drew ruins:
- **Destroyed bases** (fb/destroyedbase): a wrecked headquarters on a scorched compound, bare dark pads, burnt facility shells and a rubble perimeter.
- **Ruined cities from map generation and authored maps:** a bombed-out town. `ActionRuin` drew the centre's ruined houses, halls and mid-rise frames by city kind. `HistoricalBlock` put a ruined house, a yard and rubble on every parcel. `RuinPlaza` laid an old town square, and the streets got the abandoned-town wear.
- **Small objective sites** (radar, energy, supply, defense, repair): a code-built ruined facility (lattice mast, generator hall) with a ruin-kit shell.

The town ruin kit was its own art set: RuinHouse_A to E, RuinHall_A, RuinFrame_A/B, TownYard_A and an `_M` mirror of most of them, at three LODs each. They were instanced as 21 `Part`s (Shell, ShellB to ShellF, Broken, BrokenB, Collapse and so on), and `RuinKit` picked a variant per instance. Behind the models sat code-built fallback meshes (`WorldMeshes.Ruins.cs`, `MeshKit.BrokenTower`).

## Change

Client only. The rules, the wire, saves and the server's ruin kinds are untouched.

**One look for every ruin** (`CityRenderer.DestroyedBase.cs`):
- **Base sites with no headquarters** draw as a destroyed compound (`DestroyedLook`). This covers a ruined city of the map (never settled) and a base whose HQ fell, with the same slab, pads, soot, craters, rubble perimeter and wrecked HQ.
- **The wreck is sized to the city** (`DestroyedTier`):
  - a fallen base keeps the tier that fell;
  - a ruined city takes its tier from its kind: metro III; industrial, military, coastal and research II; town and farm I;
  - a parcel ring larger than ten adds one tier;
  - about a quarter of cities, seeded per tile, are one tier up.
  - The compound ground already follows the parcel ring (`FoundationRadius`), so a small town has a small slab and a big city a big one.
- **Parcels of a ruined city** (`ParcelWreck`, seeded per parcel):
  - about 44 % hold a burnt-out facility shell from the city kind's list, e.g. motor works, power plant and depot for industrial, or lab, sensor post and silo for research. Each is that facility's destroyed stage `s3`.
  - about 18 % hold a rubble heap;
  - the rest are bare scorched pads.
  - A parcel with a recorded history shows the facility that was lost there, as before. A pad with a wreck is charred.
- **Small sites** (`DestroyedSmallSite`) draw as their facility's wreck on a scorched yard sized to the site radius. Radar is a sensor post, energy a power plant, defense a bunker, repair a repair point, supply a depot. The yard also gets three to five rubble heaps on its edge with gaps, a crater or two, sometimes a burnt-out car, and the owner's flag when the site is held.
- **A facility lost on a held base** (`FacilityRuin`) draws its shell on soot, or a rubble heap. An outpost keeps its fort wreck.
- **Elsewhere:**
  - legacy ruin records in the non-action world (`RuinTile`) draw the lost building's wreck or a heap;
  - the menu's cinematic city draws its ruined blocks as rubble with soot, sometimes a burnt shell (`ShowcaseWreck`);
  - the random tower and suburb ruin landmarks of the legacy world are gone.
- `TerritoryField` gives every compound its paved ground, so the "abandoned old town ground" tint no longer shows.

**Removed:**
- **Models.** 19 models × 3 LODs, with their `.meta` files (114 files): RuinHouse_A to E and their mirrors, RuinHall_A/_M, RuinFrame_A/B and their mirrors, TownYard_A, RubbleMound_A_M and RubbleMound_C_M. RubbleMound_A, B and C stay as the heaps, along with StreetLamp_A and the wrecks.
- **Parts.** 21 `Part`s. `Collapse` became `RubbleA`, and the mesh table was rewritten to match the enum.
- **Client code paths:**
  - `RuinKit`, `ActionRuin`, `HistoricalBlock` and the yard;
  - `RuinPlaza`, `RuinGround` and `RuinWreck`;
  - the legacy `Ruin()` and its landmarks;
  - the code-built shell recipes in `HistoricalFacility`, which is now the staged `s3` or nothing;
  - the ruin-kit outbuilding on the code-built HQ.
- **Meshes.** `WorldMeshes.Ruins.cs` (ruined frame, masonry shell) and `MeshKit.BrokenTower` / `RuinShell` are gone, and `WorldMeshes.Tower` lost its damaged branch. `CollapsedBlock` moved to `WorldMeshes.cs` as the rubble fallback.
- **Tooling.** `tools/blender/build_town.py` now builds only the three rubble mounds and the lamp. The house, hall, frame and yard builders and their helpers are gone, and nothing is mirrored. A headless run gives the same RubbleMound_A/C bytes as before. `tools/blender/preview_ruins.py` was deleted.
- **Docs.** CATALOG.md and ART_BIBLE.md are updated.

**Files the coordinator merges:**
- `CityRenderer.Slicing.cs` changes in 3 small spots:
  - `restored` uses `DestroyedLook`;
  - the unheld parcel loop always calls `DestroyedBaseParcel(parcel, site)`;
  - `DestroyedBaseGround` is gated on `DestroyedLook`.
- `CityRenderer.BaseCache.cs` is unchanged. Its key already holds HQ state and RazedTier, and the new tier and wrecks are stable per site and parcel.
- The `!restored` street-wear branches in Slicing.cs are now dead code, because every compound counts as restored. They were left in place to keep that file's diff small.

## Captures

All under `D:/se_ffapace/shots/allruins/`, as before and after pairs (`before_*` / `after_*`):
- `*_sandbox`: the default sandbox, temperate. Metro, military, town and research ruins at close, low, tactical and operational zoom; the radar site; your base's damage bands and lost facility.
- `*_medium_autumn`: a medium procedural map, seed 7, autumn. Metro, research, military, town and the energy site.
- `*_small_boreal`: a small procedural map, seed 11, boreal. Metro, town, research, military and the energy site.
- `*_razed`: the destroyed-base scenario, as a check that it is unchanged.

**What the after frames show:**
- No ruined house, hall, frame or yard appears in any of them.
- Every ruined city is a scorched compound with a wrecked HQ and burnt shells or rubble on some pads.
- The small sites are wrecks on scorched yards.

## Tests

- `test/allruins-2026-12-23.test.js` checks:
  - the old models, tools and mesh file are gone, and the kept mounds and lamp are present;
  - no client code names a removed part, model or function;
  - the `Part` enum lines up with the mesh table;
  - every wreck type the look picks has an `s3` model, and every ruin path reaches the destroyed look;
  - ruined cities on the server keep their kinds and parcels and are not razed on the wire.
- Unity player build: 0 errors.

## Release notes

Visuals
- Every ruin now looks like a destroyed base: ruined cities are scorched compounds around a wrecked headquarters, with burnt-out facility shells and rubble on their pads. Wreck sizes follow the city's size and kind, and the wrecks vary from city to city.
- Small sites (radar, energy, supply, defense, repair) show their facility's wreck on a scorched, cratered yard instead of a half-standing building.
- The old bombed-out town ruins are gone: ruined houses, halls, mid-rise frames, garden yards and the old town squares. Capture, cover, restoring and site perks work exactly as before.
