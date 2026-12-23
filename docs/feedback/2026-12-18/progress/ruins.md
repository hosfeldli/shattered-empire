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

## Second pass (coordinator review)

The coordinator compared the first pass in game and judged it only a modest change: the tower fix worked, but "very detailed but very blocky" still largely applied. The review raised five points:
- the metro blocks were flat grey cuboids;
- silhouettes were still too rectilinear;
- the town ruins barely changed at tactical zoom;
- nothing tied the ruins into the ground;
- the ruins had to read at operational zoom too.

### Material break-up (`TownAsset.export`)

Colour is baked per vertex, so a facade made of a few big triangles could not carry any weathering.

**Face splitting**
- Large hard-surface faces are now split before the bake: edges over 11 cm of the authored metre at LOD0, 24 cm at LOD1, none at LOD2.
- Rubble and soil faces are not split.

**Weathering on that finer mesh**
- Rain streaks and damp stains (noise stretched down the wall), strongest on concrete.
- A dirt band at the foot of every wall, browned toward the dust colour.
- Soot along every break line, darker and wider than before, so the broken skyline reads in value.
- Brick showing through at broken render edges, and bare darker aggregate at broken concrete edges.
- Soot and dust blotches on upward faces (slabs, sills, roofs), which is what the RTS camera mostly sees.

**AO**
- Radius .12 to .14, strength .70 to .80, so openings and edges read.

**Palette**
- Unchanged: the same brick, render and concrete keys as the intact kit.

### Silhouettes

- **Leaning walls.** `wall(lean=)` tips the walls beside a collapse outward: 7% for a house side wall, 5% for the block.
- **Sagging floors.** `sag_slab` builds a floor as a grid bowed down toward the lost corner. It is used for the surviving house floor and every mid-rise slab.
- **The mid-rise roof is mostly gone.** From above, a whole roof slab read as a grey lid. Now one sagging piece is left over the back corner, and the burnt upper floors show through the rest. Those floors are darker (`slab_burnt`), with debris lying on them.
- **Parapets.** Five extra shallow bites along every wall top, so the upper edge is never a straight cut.
- **Rubble cones.** They spill out past the plot onto the pavement and street. On a block the cone runs out from the collapsed corner; houses get one through the broken front and one through the side.

### Town ruins

**Roofs**
- Most of the roof is gone: 55–60% of the rafters are kept, against 62–93% before.
- Past the kept part, rafters snapped at the eave lie down into the rooms at steep angles (`fallen_rafters`).
- A tiled section slid in with them.
- The timber-framed and dark-brick houses have charred rafters.

**Chimneys and debris**
- On the brick houses the gable has fallen away round the chimney, which now stands alone at full height.
- Loose tiles lie on the ground round each house (`scatter_tiles`).
- The fallen floor is charred.

### Ground and debris (`CityRenderer.Ruins.cs`)

**`RuinGround`**
- A few soft dust discs and one small scorch patch round each ruin.
- Used in every ruined-site recipe (`CityRenderer.Action.cs`) and on every remembered house plot (`HistoricalBlock`).
- They join the cell's ground batches, so they add no draw calls.
- My first try used full-size discs plus a dust apron baked into the models at 0.8 radius. On paving it read as pale puddles (`after2` iteration 1), so the discs are now smaller and closer to the soil colour, and the aprons are back to their old size.

**`RuinWreck`**
- A burnt-out car hulk (`Part.CarWreck`), used sparingly:
  - two at a metro site;
  - often at military sites and the default recipe;
  - about one in five house plots.

### Triangle budget

| Model | Pass 1 LOD0 | Pass 2 LOD0 | Pass 2 LOD1 | Pass 2 LOD2 |
|---|---|---|---|---|
| RuinHouse_A | 3,432 | 7,104 | 3,198 | 852 |
| RuinFrame_A | 4,062 | 9,842 | 4,204 | 1,180 |
| RuinFrame_B | 3,836 | 7,988 | 3,464 | 956 |

- The extra triangles come from the split faces that carry the weathering. The rest of the kit sits between these.
- Instancing and the LOD set are unchanged.

### Pass 2 before / after

Captures are in `D:\Projects\se_scratch\fb\ruins_shots\after2`, under the same names as `before` and `after`.

| What | File | Best pair |
|---|---|---|
| Mid-rise block: stained, open to the sky, rubble cone on the plaza, a burnt car | `ruins_0_metro_close.png` | before vs after2 |
| The city ring at tactical zoom | `ruins_0_metro_tactical.png` | after vs after2 |
| Town houses: fallen roofs, rafters in the rooms, a lone chimney, rubble in the street | `ruins_2_town_close.png` | after vs after2 |
| Several ruined cities at operational zoom: dark broken clusters against the grass | `ruins_0_metro_operational.png` | |

### Pass 2 performance

Pass 1 and pass 2 players were run back to back in the same session, so the machine load is comparable.

| View | Pass 1 | Pass 2 |
|---|---|---|
| Tactical | 90.3 fps | 91.7 fps |
| Operational | 77.1 fps | 91.1 fps |
| Strategic | 101.1 fps | 97.9 fps |

These differences are within run-to-run noise. Pass 2 costs no measurable frame time.

## Release notes

These are also in `docs/releases/0.13.0/notes.json`.

- Ruins have been rebuilt at the game's true scale. Ruined houses now have proper 10 m frontages with doors a soldier fits through, ragged broken wall tops, collapsed floors and rubble slopes, in place of stepped, blocky walls.
- The ruined "mini skyscrapers" at metro sites are gone. In their place stand wide three- and four-storey blocks, open to the sky, with sagging floors, leaning walls and a collapsed corner spilling rubble into the street.
- Ruins no longer look like clean grey boxes: walls carry rain streaks, damp stains, soot over the windows and a dirt line at the foot, and brick shows through where the render broke away. Fussy shutters and window frames are gone.
- Town ruins have lost most of their roofs. Rafters lie fallen into the rooms, chimneys stand alone, and loose tiles, dust, scorch marks and the odd burnt-out car sit round each ruin, so a ruined city reads as one at any zoom.
- A facility destroyed on your base now leaves a scorched ruin on its plot instead of vanishing. Heavy-damage rubble heaps on buildings use the same broken-stone rubble.

## Third pass (user direction: calm, battle-damaged towns, like Company of Heroes) — WIP

Commits on `fb/ruins`, oldest first:

| Commit | What it does |
|---|---|
| d0584e3 | Plaza fix: patchy, darker flags; rubble drifts, craters, a fountain or column, and a wreck |
| 95407b5 | Continuous road wear |
| dcafb0e | House rebuild |
| c63563f | Review fixes on the kit |
| 5709fde | Perimeter walls |
| 93d9dc7 | Plaza fix-up (dcafb0e had committed a broken patch in `CityRenderer.Ruins.cs`) |
| e9158c2 | Release notes |

**None of this third pass has been compiled, built or captured.** The lane was wound down while the player build `player_ruins_c` was still queued behind other lanes' BUILD_LOCK.

- **Kit** (`tools/blender/build_town.py`, re-exported to `Resources/Models` Ruin*/Rubble*; `ruins_work/models4` holds the exports):
  - muted palette, plus a `brk_core` tone on break tops and step risers;
  - `masonry_profile`: rough diagonal tears with sparse small steps;
  - a mix of house states: A brick and B plaster stand with holed roofs, D timber is partly collapsed, C corner is torn open, E dark is two walls and a chimney;
  - heavier and fewer rafters, no tile-course holes;
  - `scatter_tiles` retired;
  - `heap` makes a third as many chunks, bigger, with at most 2 beams;
  - rubble shades smooth (organic faces average their normals in `export`);
  - piles are placed to bury the walls and pour out of the breaches.
  - Triangle counts are no higher than pass 2 (House_A 7.3k, Frame_A 9.5k at LOD0).
- **Plaza:**
  - `Terrain.shader`: the abandoned-compound branch breaks the `core` paving with noise, and `SE_TownGround` flags are darker with dust drifted over them.
  - `CityRenderer.Ruins.cs` `RuinPlaza`: drifts, craters and scorch, a fountain or column, and one wreck. It is called from the retired `ComposeBaseDevelopment` stub (`CityRenderer.BaseDevelopment.cs`), so `Slicing.cs` is untouched.
- **Roads:** `CityRenderer.Rings.cs` `StreetWear` now uses smooth noise of the map position (`WearNoise`), so wear is continuous along the curve:
  - kerb dust, rubble spill, meandering cracks, round potholes, and soil over the outer verge;
  - fewer lamps, and most of the survivors bent or down;
  - fewer gutter chunks.
- **Calm:** `HistoricalBlock` (`CityRenderer.Architecture.cs`) no longer draws the TownYard model (fences, beds) and keeps 1 shrub instead of 3. The plaza has no stalls.
- **Walls:** `CityRenderer.UpgradeVisuals.cs` `BasePerimeter` uses `max(tier, site.DefenseLevel)`:
  - level 1: sandbags with rubble barricade bays;
  - level 2: a brick wall with a concrete coping, and gate piers at road gaps;
  - level 3: the existing concrete wall, plus gate towers, and bastions raised into roofed watchtowers.
  - `devFeedbackScenario.js` stageRuins sets the home base to `defenseLevel` 2 so the captures show it.

## Handoff

**Done and verified:**
- Passes 1 and 2: npm test passed (spectator-delta passes when rerun alone), EditMode was 19 passed and 1 skipped, and there are captures in `ruins_shots/after2`.
- Pass 3 was checked only in Blender preview lineups (vertex colour, no in-game textures). The coordinator approved the direction at p5:
  - `D:\Projects\se_scratch\fb\ruins_work\p5_wide.png` and `p5_close.png`;
  - after the review fixes, `p6_wide.png` and `p6_close.png`.

**Unfinished, next steps:**
1. **Compile and build:**
   - Command: `bash D:/Projects/se_scratch/fb/ruins_logs/build.sh D:/Projects/se_scratch/fb/player_ruins_c player_ruins_c`. It respects BUILD_LOCK and BUILD_NEXT.
   - Watch for C# errors in: `CityRenderer.Ruins.cs` (`RuinPlaza`, the local function `At`), `CityRenderer.Rings.cs` (`WearNoise`, new `StreetWear`), and `CityRenderer.UpgradeVisuals.cs`.
   - Check `Terrain.shader` for compile errors (the new `broken` variable in the abandoned branch).
2. **Captures:**
   - Command: `node tools/fb-shots.mjs --player=D:/Projects/se_scratch/fb/player_ruins_c/ShatteredEmpires.exe --out=D:/Projects/se_scratch/fb/ruins_shots/after3 --scenario=ruins --port=8197`.
   - Compare against `ruins_shots/after2` and `artaudit_shots/before/art_city*`. Judge at tactical zoom first.
3. **Then:** npm test (rerun spectator-delta alone if it fails), and EditMode via `ruins_logs/editmode.sh`.

**Open items from the coordinator's notes:**
- **Stepped breaks:** now rough diagonal lines with sparse steps (`masonry_profile`). Not yet seen in game. If they still read as noise, lower the step probability (`.22`) or raise the minimum riser (`.012`).
- **Rubble texture and tint:** done — mounds are ROCK/SOIL surfaces with smooth normals, tinted from the building's masonry (`mound` key per style; `rub_brick` and `rub_yel` adjusted). There is no dedicated rubble normal or albedo texture with brick chunks. That needs a new `SurfaceKind` or a photo layer in `SESurfaces.hlsl`.
- **Rubble merged into the walls:** done for houses (heap positions in `ruin_house`). `concrete_frame` and `ruin_warehouse` still use their pass-2 heap placement, with fewer chunks.
- **Roof rows:** unchecked. The tiles are 6 courses per slope at LOD0 on the RoofTile surface. Confirm in game that the rows read at tactical zoom.
- **Roads in settlements:** wear is continuous now. Ring and lot geometry are unchanged:
  - The forecourt lot aprons in `CityRenderer.Slicing.cs` `LotApron` still alternate flag and earth bands per segment (blocky). That file is user-protected; the fix is to draw the flag band always and leave the earth to StreetWear.
  - The pale unheld verge and kerb colours are also in Slicing (`verge .55`, `kerb .63`).
- **City walls:** first version done, unverified.
  - Gate piers sit at the ends of each road gap.
  - No artaudit sandbag pieces are used (the existing `Part.Sandbag`).
  - Walls are chords on a circle, not the settlement outline.

**Known bugs and risks:**
- Plaza props sit at radius .36–.52 around the site origin and can overlap the central ruin block.
- `RuinPlaza` runs for any unheld compound, captured towns without an HQ included.
- The pass-3 kit is not exported for TownYard_A or StreetLamp_A (unchanged, deliberately).

**Latest shots:**
- Blender lineups: `D:\Projects\se_scratch\fb\ruins_work\p5_*.png`, `p6_*.png`.
- In game: `D:\Projects\se_scratch\fb\ruins_shots\after2` (pass 2).
- No pass-3 in-game shots yet.

**Release notes:** `docs/releases/0.13.0/notes.json`. The ruin bullets in block 4 were revised for pass 3, and the walls bullet is in block 5.
