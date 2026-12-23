# ruins: ruin overhaul (scale, silhouettes, no mini skyscrapers)

Lane `fb/ruins`. The user's request: "The ruins also don't match the game's design they're very detailed but very blocky at the same time, do an overhaul of the ruins so that they are scaled better to the game, the mini skyscrapers look ridiculous too."

## What was wrong

**Blocky**
- Wall tops were stepped brick courses.
- Rubble was cube bricks.
- Plinths were stone boxes.
- The military ruin site had a plain grey box at its centre.

**Too detailed**
- Window frames, mullions, glass and blue shutters.
- Floorboards, ridge caps and quoins.
- At RTS zoom all of this read as noise.

**Scale**
- The kit's doors were smaller than a soldier, and house ruins were drawn about 7.5 m wide.

**Mini skyscrapers**
- The RuinFrame_A model was eight storeys (H 2.4).
- It was drawn about .35 wide by .85 tall: a 21 m pencil tower on an 8 m plot.
- Metro sites placed two of them. Damage cavities also used it.
- The legacy Skyscraper towers and the ModernBlock offices went up to 2.5 units tall.

**Destroyed facilities on a held base**
- These were simply removed and left no ruin.

## What changed

### The kit (`tools/blender/build_town.py`, re-exported to `Resources/Models`)

**Silhouettes**
- `organic_profile`: noise-driven ragged wall tops with occasional shoulders and deep bites. It replaces stepped brick courses.
- `rock()`: faceted convex chunks replace cube rubble.
- Rubble heaps:
  - fewer chunks, but bigger;
  - slopes and spill aprons;
  - halved beams;
  - baked ground scorch (a darkened ring at the foot).

**Houses (RuinHouse_A–E)**
- Authored at true size: 10 m frontage, 2.2 m doors and 1.5 m windows.
- Openings are a sill and lintel plus a soot plume. Frames, glass, shutters and mullions are gone.
- A fallen floor slab and a roof remnant with five rafters.
- Thicker timber framing and big plaster patches.
- A thin slab and a dust apron instead of a stone plinth.

**Mid-rise blocks (replace the mini skyscraper)**
- `RuinFrame_A`: four storeys, about 16 m frontage, with a collapsed corner, hanging slabs, a stair core and rebar.
- `RuinFrame_B`: three storeys with a lost wing.
- Both are mirrored (`_M`) and have LOD1 and LOD2.

**Halls**
- Corner pilasters only; the window grid is removed.

**Triangle counts at LOD0** (LOD1 is about 40% of these, LOD2 about 12%)

| Model | Triangles |
|---|---|
| RuinHouse_A | 3,432 |
| RuinFrame_A | 4,062 |
| RuinFrame_B | 3,836 |
| RuinHall_A | 2,636 |
| RubbleMound_A | 2,134 |

**Preview tool**
- `tools/blender/preview_ruins.py` renders a scale line-up: the models at game width next to a tank box and soldiers.

### Renderer (Unity `Runtime/Cities`)

**`CityRenderer.cs` RuinKit**
- Minimum sizes: a house is never under .38 units (9.5 m) across, a mid-rise block never under .46 (11.5 m). The scale-up is capped at 1.5x.
- Natural heights: houses .92, blocks .88 or .68.
- Each instance picks one of four mid-rise variants by its map position.
- New parts `BrokenB`, `BrokenM` and `BrokenBM` are appended after `Shrub`.

**Site recipes**
- Metro sites: two wide three-to-four-storey blocks and a rubble mound, instead of two pencil towers.
- Military sites: a burnt-out drill hall instead of a grey box.
- The default non-base ruin is a rubble heap.
- Remembered facilities (HistoricalFacility) and airfields use concrete rubble mounds instead of scaled-down towers.

**Legacy era towers, district towers and offices**
- Lower and wider: the House era-3 towers are .68–.96 tall, and ModernBlock is capped at 7 levels × .1.
- The wonder spire is lowered.

**Damage overlay**
- Heaps and corner cavities use the faceted rubble mound, not a smooth cone and box.

**`CityRenderer.Ruins.cs` (new partial)**
- A facility lost on a held base leaves the remembered-facility ruin on its parcel.
- The ruin sits on scorched soil.

**Not changed**
- No edits to `CityRenderer.BaseCache.cs` or `CityRenderer.Slicing.cs`.
- Building footprints are unchanged (ruins are not footprints), so `actionFootprints.json` was not re-exported.

### Capture staging

**`fb-shots --scenario=ruins`** (`devFeedbackScenario.stageRuins`, `GameBootstrap.FeedbackShots.cs`)
- Four ruined sites of different kinds, each with a tank and a rifle squad parked beside it for scale.
- Remembered facilities on one ruined site's ring.
- On the home base: one facility lost outright, and others at 45% and 20%.
- The base engineers are held off, so the damage is still there when the shots are taken.
- Each site is shot at close, low, tactical and operational zoom, with perf lines.

## Before / after

Captures are in `D:\Projects\se_scratch\fb\ruins_shots\before` and `...\after`, under the same file names.

| What | File |
|---|---|
| Mini skyscrapers replaced by mid-rise blocks | `ruins_0_metro_close.png` |
| The same at tactical zoom | `ruins_0_metro_tactical.png` |
| Organic wall tops, no shutters or brick steps | `ruins_2_town_close.png` |
| Grey box replaced by a drill hall | `ruins_1_military_close.png` |
| Scale beside soldiers and a tank | `ruins_3_research_low.png` |
| Kit sheet and line-up, before | `before/kit_sheet.png`, `before/lineup_*.png` |

Two shots exist only in after:
- `ruins_damage_0.png`: a lost facility now leaves a ruin.
- `ruins_damage_20.png`: the damage bands are visible.

In the before run, the engineers had already repaired the damage before the shots were taken.

## Performance

Release player at 1920x1080, high quality, with other lanes building on the same machine.

| View | Before | After |
|---|---|---|
| Tactical | 69.6 fps (14.4 ms) | 76.3 fps (13.1 ms) |
| Operational | 64.5 fps (15.5 ms) | 66.4 fps (15.1 ms) |
| Strategic | 73.1 fps (13.7 ms) | 75.4 fps (13.3 ms) |

- An intermediate run on a quieter machine reached 98, 78 and 97 fps.
- Ruins are still GPU-instanced per part, with authored LOD1 and LOD2.
- The instance count is unchanged.
- Per-model triangle counts are about the same as the old kit: fewer small trim pieces and fewer but bigger chunks.

## Tests

These ran after merging `feature/unity-client`.

- `npm test`: 779 tests, 778 passed, 0 failed (the remaining one skipped). The 256x256 tick-budget test passed.
- Unity EditMode (batch, under the editor lock): 16 tests, 15 passed, 1 ignored, 0 failed.

Building footprints are unchanged, so `server/sim/actionFootprints.json` was not touched.

## Release notes

- Ruins have been rebuilt at the game's true scale. Ruined houses now have proper 10 m frontages with doors a soldier fits through, ragged broken wall tops, collapsed floors and rubble slopes, in place of stepped, blocky walls.
- The ruined "mini skyscrapers" at metro sites are gone. Wide three- and four-storey concrete blocks with a collapsed corner, hanging floor slabs and rubble spill now stand in their place.
- Ruins are cleaner to read from the RTS camera. Fussy shutters, window frames and floorboards are gone, rubble is faceted stone rather than cubes, and soot and scorch mark where the fire was.
- A facility destroyed on your base now leaves a scorched ruin on its plot instead of vanishing. Heavy-damage rubble heaps on buildings use the same broken-stone rubble.
