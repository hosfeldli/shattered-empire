# Art lane progress (feedback pass 2026-12-18)

Worktree `D:/Projects/se_scratch/fb/art`, branch `fb/art`, based on feature/unity-client 0695d90. Blender 5.3 headless only.
Review renders (Workbench, vertex colour, no atlas texture) are in `D:/Projects/se_scratch/shots/art/fb_*.png`.

## R44: base building redesign (done)

**What was wrong** (`fb_before.png`, with an in-game tank and two soldiers in front of each building for scale): every
facility used its own storey height (the heavy weapons hall stood a storey above the rest, the depot hall a storey
below), the vehicle bays were half the width of the tank the building makes (.14 vs .26), and the vehicles parked on
the lots were "model railway" props at 60-75 % of the size the game draws the real units (a jeep 2.5 m long, a tank
.21 long next to the .27 in-game tank). The power plant's hyperbolic cooling towers were 12 m tall: they read as
chimney pots beside the hall.

**Grammar now shared by the six facilities** (`tools/blender/build_buildings.py`, constants `EAVE_HALL/EAVE_2ST/EAVE_1ST`,
`UNIT_K`): a storey is .12 (3 m); offices and barrack blocks are two storeys (eave .24); vehicle halls have a .28 eave and
.30 x .23 bays; stacks, towers and masts stop around .65; parked or displayed vehicles are at their in-game size
(`tank(k=1.3)`, `jet(k=1.15)`, `jeep(k=1.6)`, `cargo_truck(k=1.5)`; all default to the old size, so the defence bodies
that use `jeep()` are unchanged).

- **Materials Processor** (`depot`): a gabled processing hall (.24 eave, ochre roof, ridge ventilators, emblem on the
  front slope) fed by a ground hopper with a grizzly and a conveyor through its front wall; a crusher-house tower rising
  out of the back; a gallery conveyor over the roof to the three-silo battery; the truck loadout tower with a cargo truck
  under the chute; the bunded fuel farm, an ore heap and a spill heap. The bermed ammunition bunker is gone (it did not
  say "materials").
- **Energy Generator** (`power_plant`): a brick turbine hall with pilasters, tall windows and a glazed roof monitor; twin
  banded steel exhaust stacks; a pipe rack to a mechanical-draft cooling block (three louvred cells, three fan stacks
  breathing steam); day fuel tanks in a bund; the transformer yard as before. The cooling-tower accent bands are gone.
- **Barracks**: a two-storey brick barrack block under an olive-green gable (chimneys, ridge vents, porch with steps,
  emblem on the front slope) replaces the two Nissen billets and the orderly room; the Nissen mess hall, water tower and
  drill yard stay (scout car at game size).
- **Vehicle Works** (`motor_works`): one hall under twin gables, .28 eave, two tank-sized bays (one open on a tank at
  in-game size), side glazing, ridge lights, roof extract stacks under the client's spinning vent cowls; a two-storey
  office; the gantry crane over the apron with a power pack.
- **Heavy Weapons**: hall down to the .28 eave (ridge .33, monitor .40), the gantry crane to .40, bay .30 x .23,
  the howitzer on the test pad at in-game size.
- **Airfield**: the parked fighter at in-game size (with undercarriage), glazed crown strips, ridge vents and door
  tracks on the hangars.

Collision walls (`wall` records) are unchanged for all six, so `server/sim/actionFootprints.json` still matches. All four
destruction stages, `_lo` and `_lod2` rebuilt headless; triangles stay in the old range (s0 1.8k-3.8k).
`tools/blender/preview_buildings.py` now reads SEM2 (it crashed on the atlas models) and takes `--stages`, `--ref`
(tank + soldiers for scale), `--yaw`, `--pitch`, `--res`; a single stage lays the names out in one row.

**Merge notes:** only `build_buildings.py` (the six facility functions plus the `tank/jet/jeep/cargo_truck` helpers),
the regenerated `Bld_{depot,power_plant,barracks,motor_works,heavy_weapons,airfield}_s*` models and their records in
`BuildingLayout.txt`. If another lane also rebuilt `BuildingLayout.txt`, regenerate rather than hand-merge:
`tools/blender/run-headless.ps1 tools/blender/build_buildings.py <Models> <keys...>` (a partial build replaces only its
own keys' records).

**Verify in Play Mode:** a tier-3 base (stronghold showcase): the six facilities read as one family; the tank leaving the
vehicle works fits its bay; the level chevrons (G1) sit on the new roofs (the roof sampler reads the s0 mesh, so they
follow automatically); power-plant steam rises from the three fan stacks and smoke from the two stacks; damaged stages
s1/s2 and the s3 ruin of each (checked in Blender: `fb_after1_dmg.png`).

## Release notes

**Visuals**
- Base buildings redesigned to one consistent scale: the Materials Processor is a working plant with a crusher house, conveyors and silos, the Energy Generator a turbine hall with stacks and steaming fan coolers, and the Barracks a two-storey brick block.
- Vehicle Works and Heavy Weapons bays are now big enough for the vehicles they build, and the tanks, aircraft and trucks parked around your base match the size of the real units.
