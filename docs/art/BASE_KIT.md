# The base kit: how every building in a base is designed

2026-12-30. The user judged the headquarters worse than the other buildings, then the rebuilt headquarters better than all of them: "all the other buildings in the base need to be this quality level as well and the wall as well … stick to the design system". This page is that design system. The reference is the headquarters (`tools/blender/build_headquarters.py`, `Bld_town`, `Bld_town_t2`, `Bld_town_t3`). The general rules are in `ART_BIBLE.md`; this page is only about base buildings and the wall.

## 1. What makes a building pass

Put it beside `Bld_town_t2` at the same scale, front (yaw 215) and back (yaw 25). It passes when all of these are true:

1. **One composition.** A dominant mass, one or two lower masses against it at different heights, then yard kit. Not a box with things around it.
2. **Its job reads from the shape in one second**, without its roof sign: hangar, chimneys, silo and so on. Two facilities never share a silhouette.
3. **Three materials in contrast**: a wall family, a roof family, and pale concrete trim. Never grey on grey.
4. **Walls have depth.** Piers, a band at every floor, a plinth, a cornice or eave. No flat wall longer than about .15 without a pier, door, window, pipe or buttress.
5. **Windows have frames, mullions and sills** (`kit_window`). No flat dark rectangles.
6. **Roofs are finished.** Pitched: eave, ridge cap, ribs, vents or roof lights, chimneys through the slope. Flat: parapet with coping, dark deck, and real plant on it (`kit_flat_roof`, `kit_ac`, ducts, hatches, railings).
7. **Nothing floats, clips or repeats like a stamp.** Every pipe ends in something, every mast has a foot, every awning has posts or brackets.
8. **All four sides are designed.** Players see the back of half the buildings.
9. **The yard is used**: paving with joints, a worn centre, kerb, lamps, stores of that trade. No large empty concrete and no dark smudges on the ground.

## 2. Measures

- Written at map scale: 1 unit is 25 m. **A storey is .12** (`ST`), a door for people about .036 × .085, a vehicle door as in the door table, a parapet .03, a railing .034, a pier .018 wide standing .014 proud, a window .040–.050 × .050–.060.
- A lot is about 1.0 × .9. Heights: halls .30–.45 to the ridge, office blocks 2–4 storeys. A facility's main mass stays below the Tier II headquarters (.594); chimneys, masts and control towers may go to about .75.
- Bevel large edges by .002–.004, small details not at all.

## 3. Colour

Shared by all: `hq_wall` pale concrete, `hq_trim` its trim, `hq_deck` / `roofl` roof felt, `concrete2`, `conc_d`, `brick` and `brickr`, `hq_frame` dark steel, `hq_glass` / `window`, `steel`, `siding` / `sidingd`, `hazard` (sparingly: door frames, bollards), `timber`, `crate`, `sandbag`, `olive`.

Each facility keeps its own roof colour, so a base reads from far above:

| Type | Roof family | Walls |
|---|---|---|
| barracks | `roof_bar` olive green | brick, pale trim |
| motor_works | `roof_veh` blue grey | brick offices, pale piers and siding halls |
| heavy_weapons | `roof_hvy` oxide red | brick and heavy concrete piers |
| airfield | `roof_air` pale arches | siding, concrete tower |
| power_plant | `roof_gen` dark | brick between concrete piers, concrete coolers |
| depot | `roof_dep` ochre | siding, timber, concrete silos |
| advanced_lab | `roof_lab` white | pale concrete and long glass bands |
| missile_silo | sod and concrete | cast concrete, steel |

New keys go into the file of the building with `PAL.update` followed by `finalize_palette()`, with its own prefix, and only when no shared key fits. Muted and weathered, nothing brighter than `radome`.

## 4. Rules from the user

- **No parked vehicles, aircraft, tanks or trailers in the models.** None of them match the game's own.
- **Buildings grow upwards** when they get bigger; never into the street.
- No coloured washes on the ground. No clutter that hides units.
- The base looks cared for when intact. Dirt and soot belong to the damage stages.

## 5. What the game expects (do not break)

- **`a.wall(...)` records are the solid outline on the server. Copy them unchanged**, and keep all masses that soldiers cannot walk through inside them, and everything outside them low, thin or overhead. Only loose yard kit (crates, bollards, lamps) may stand outside.
- **Doors.** `CityRenderer.FacilityDoors.cs` draws the opening door over the modelled one: same place, width and height (its x is mirrored: a recipe's +x is the model's −x). Same for the server's `FACILITY_DOORS`. Keep the way out in front of a door clear.
- **Records.** Keep `mark`, `flag`, `smoke`, `accent`, `band`, `beacon`; move them with the part they sit on. Smoke comes out of a real chimney. Keep the roof sign (`emblem`) on the main roof.
- **Tables in the client that hold spots on the model**: `CityRenderer.FacilityIdentity.cs` (`RecipeRoofs`), `CityRenderer.Activity.cs` (welding and fan spots), `CityRenderer.Architecture.cs`, `CityRenderer.Facilities.cs` (heights), `CityRenderer.Action.cs`. If you move the part, change the numbers of your own type there.
- **Triangles**: s0 at most 14,000, aim for 8–11,000; `_lo` about 3,000; `_lod2` about 500. Small repeated things use `role='detail'`, `segs` 3–6 and no bevel. The Tier II headquarters is an exception at 32,000: there are few.

## 6. Parts (`tools/blender/build_base_kit.py`)

`kit_block` a storeyed block with bands, piers and framed windows · `kit_window` · `kit_sides` · `kit_flat_roof` · `kit_rail` · `kit_hip` · `kit_dish` · `kit_radome` · `kit_ac` · `kit_star` · `kit_guard_tower` · `kit_lift` raise parts · `kit_square` · damage: `kit_drop`, `kit_clear`. Older yard helpers in `build_buildings.py`: `plinth`, `pad`, `gable_x`, `gable_y`, `roller_door`, `floodlight`, `lattice_mast`, `sandbags`, `bag_line`, `hesco`, `silo`, `conveyor`, `nissen`, `drums`, `crates`, `pallet_stack`, `camo_net`, `emblem`. Do not use `tank`, `jet`, `jeep`, `cargo_truck` or `oil`.

One building, one file: `tools/blender/build_fac_<type>.py`. It defines the maker of the same name as in `build_buildings.py` (`barracks`, `vehicle_works`, `heavy_weapons`, `airfield`, `generator`, `processor`, `lab`, `missile_silo`) and so replaces it. A part that only one building needs stays in that file.

## 7. Damage

Four stages: s0 intact, s1 damaged, s2 heavily damaged, s3 destroyed. The kit cuts holes and adds rubble round each blast.

- Place the blasts by hand: `a.blast_override = {1: [Blast(centre, r, rz)], 2: [...]}` (`from se_buildkit import Blast`). s1: one roof corner or wall. s2: about a third of the main mass open, one lower mass down. The building still reads as itself.
- `a.damage_extra = f(b, stage)` for what fell (a chimney, a tower, a crane), `a.ruin_extra = f(b)` for the ruin: a surviving corner or gable, slabs, fallen roof sheets. `a.cut_glass = True` removes panes whose wall is gone.
- Nothing may hang in the air at any stage, and fallen pieces stay on the lot.
- Fire uses the solid outline and the modelled top; nothing to do.

## 8. The wall

The base wall is drawn along an arc of any radius (`CityRenderer.Walls.cs`), so it is built from modules, not one model. It follows sections 1–4: cast pale concrete in panels with piers, a coping, a plinth and joints; it grows upwards with its level; gates and towers use the headquarters' forms (`kit_guard_tower`, the red and white barrier, the gate piers).
