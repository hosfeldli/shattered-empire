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

## R16 + R43: props, base dressing and ruins at true scale (done)

What `decorative-issues.jpg` shows, traced to the code:
- **Grey crate boxes on a slab with blue rails, bare black poles** = the base development "utility" lot
  (`CityRenderer.BaseDevelopment.cs DecorUtility`, code boxes). The yard and camp lots were the same kind of code boxes.
- **Toy tree** = `DecorGreenery` (and the park, ruin-lot and HQ-corner trees): the forest broadleaf at .15-.21
  (4-5 m) while the forest draws it at .38-.61.
- **Oversized hedgehogs next to tiny sandbags** = the sandbag `barricade` field defence (`build_defense_bodies.py d_barricade`).

Changes:
- New Blender vignettes in `build_buildings.py` (R43 section): `decor_utility` (two pad-mounted transformers with radiator
  fins, bushings and conservators, a block switch kiosk, a galvanised three-rail fence with a gate, and a wooden pole line
  with crossarms, pin insulators, a pole transformer and sagging conductors running toward the hub), `decor_yard`
  (corrugated store with a roller door, fuel tanks on saddles, pallets, drums, light mast), `decor_camp` (two squad tents
  with guy lines, a timber hut, a water bowser, fire pit). Only `_s0` (+ `_lo`/`_lod2`) is installed: they never take damage.
  New helpers `utility_pole`, `sag_wire`, `chain_fence`, `pad_transformer`.
- `CityRenderer.StagedModels.cs`: keys `decor_yard`, `decor_utility`, `decor_camp` appended to `StagedKeys` (after `wire`).
  `CityRenderer.BaseDevelopment.cs`: new `DecorModel` puts the vignette with `PutStaged` (same frame and yaw as YardClutter,
  memory tint kept); the old code recipes stay as the fallback when a model is missing. Trees there are forest-sized
  (.34-.44, shrubs .11-.15) and keep further from roads, the foundation and obstacles (crowns are bigger).
- Other toy trees to forest scale: park (`CityRenderer.cs Park`), ruined parcel (`Architecture.cs`), HQ/lab corners.
- **Ruins (R16):** `CityRenderer.RuinKit` grows any ruined-house shell smaller than .30 units (7.5 m) across up to .30
  (at most x1.35). The objective-site recipes (metro / military / default villages, Action.cs) asked for 5.5-7 m houses
  that read as sheds beside a tank. Mounds, frames and the facility ruins are unchanged.
- **Barricade:** flank hedgehogs .046 -> .032 (about 1.6 m across, .7 m tall) in s0 and the ruin.
- **Outposts and base yard clutter:** the jeeps in the outpost forts (all three tiers) at true scale (k=1.4), the motor-pool
  vignette's trucks and scout car at in-game size (`yard_motorpool`).
- Review renders: `fb_decor1.png` (decor lots and motor pool beside a tank and soldiers), `fb_fort.png` (fort tiers, barricade).

**Cross-lane:** fieldworks (R22) draws the wire runs and their hedgehogs in its own `CityRenderer.WireRuns.cs`; I did not
touch wire, trenches or that file. The barricade hedgehogs are a separate model (d_barricade) and only their size changed.
If fieldworks or the upgrades lane also appended to `StagedKeys`, keep every appended key, in any order after `wire`.
`build_defense_bodies.py` changes are two call arguments in `d_barricade` and three in `d_fort`; R23 may edit other d_* bodies.

**Verify in Play Mode:** a base held for 10+ minutes at tier 2-3 (the development lots grow): transformer yards with pole
lines, store yards and camps with tall trees around them, no tree crowns over roads; the vignette's pole line should
point at the hub. A sandbag barricade on a road. A ruined village objective site: houses at least tank-and-a-bit wide.
The infantry avoidance footprints of the ruin shells come from the recipe size, so a grown house may be up to 35 % larger
than its footprint (visual only).

## Release notes

**Visuals**
- Base buildings redesigned to one consistent scale: the Materials Processor is a working plant with a crusher house, conveyors and silos, the Energy Generator a turbine hall with stacks and steaming fan coolers, and the Barracks a two-storey brick block.
- Vehicle Works and Heavy Weapons bays are now big enough for the vehicles they build, and the tanks, aircraft and trucks parked around your base match the size of the real units.
- The dressing that grows around a held base was rebuilt: real transformer yards with fenced pads and pole lines, store yards and army camps, with full-size trees instead of grey boxes and toy trees.
- Ruined villages, outpost vehicles and sandbag barricades are now at the right scale next to your troops and tanks.
