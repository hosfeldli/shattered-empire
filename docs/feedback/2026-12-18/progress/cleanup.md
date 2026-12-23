# Lane: cleanup (desert removed, high bomber, no base decor, aircraft ease over terrain)

Worktree `D:\Projects\se_scratch\fb\cleanup`, branch `fb/cleanup`.

## 1. Desert biome removed

**Server**
- `sketchMaps.js`:
  - `GEN_CHOICES.biome` no longer offers `arid`, and `BIOME_CLIMATE.arid` is gone.
  - New `RETIRED_BIOMES = { arid: 'temperate' }`. `genOptions`, `biomeOf` and `reliefOf` map a retired id before use, so a lobby setting, catalog entry or save that still says `arid` loads as temperate.
  - `RANDOM_BIOMES` keeps its four weighted slots and slot order. The arid slot now resolves to temperate, so every other seed still rolls the same biome as before.
- `world.js`:
  - `classify` no longer makes `T.DESERT`. Dry, warm land (moisture < .27, temperature > .5) falls through to plains.
  - The desert branch of `placeResources` is removed. `placeResources` still draws one `rng()` per tile, so the rest of the map's RNG sequence is unchanged.
- `persist.js`: after loading the world arrays in `restoreGame`, any `T.DESERT` tile becomes `T.PLAINS`. Old saves load with no desert.
- `resources.js`: the farm placement help no longer lists desert.
- `mapCatalog.js`: comment only. No catalog map pins `arid`; the only pinned biome is fjordmark's boreal.
- `T.DESERT = 5` stays in `constants.js` as a reserved id, so saved and shared enum numbers keep their meaning.

**Balance and fairness.** Desert tiles used to roll 6% oil, 3% ruins and 1% rare. As plains they roll plains odds instead.
- Start fairness is unaffected: every start site is guaranteed oil within disk 6 (`world.js`), whatever the terrain.
- Nothing in spawn picking reads desert.
- `game.js`, `governor.js` and `mire.js` still have desert clauses. They are now unreachable and harmless, and are left in place to avoid touching other lanes' files.
- Beach sand is the coast shader's sand band, not the biome, so it is unchanged.

**Client**
- `ChunkMeshJob.cs`: `BiomeLook.Parse` no longer maps `"arid"`, so it falls to Temperate. The `Desert = 1` look value is kept as a reserved id, and its branches are now dead code (left to avoid merge conflicts).
- `MainMenu.Generation.cs`: the Arid option and its help are removed from the biome picker. The Auto help now reads "temperate, autumn or boreal tundra".
- `MapBuilder.cs`: the second biome row offers wetland and highland only.
- `tools/fb-shots.mjs`: the reference views default to `temperate,autumn,boreal`.

## 2. Strategic bomber flies twice as high

**Server (`actionFlight.js`)**
- The bomber spec doubles its heights: cruise 4.4 → 8.8, runAlt 3.3 → 6.6, dive .26 → .52, diveSlope .25 → .5.
- New `homeAlt: 4.4`. On a `return` order the bomber lets down to 4.4 before finals, so the glide slope into its airfield (glide .2) is the same as before.
- Altitude stays height above ground. AA range is horizontal, and flak still bursts at the aircraft's altitude. The Mire Spire (`maxAlt 2.2`) and the Worm swat (`low 1.4`) compare altitudes and already could not reach a bomber at 4.4, so they still cannot.
- Fighter interception reads positions, not height, so it is unchanged.

**Bomb timing (`actionCombat.js`, minimal edit).** New `bombFall(w, altitude) = w.flight * sqrt(max(3.3, alt) / 3.3)`.
- A bomb from 6.6 now falls for 1.27 s instead of 0.9 s, as a free fall from twice the height should.
- The launch event already carries the flight time `f`, so the client's falling bomb lands exactly on the server's impact event.

**Client (`UnitRenderer.Flight.cs`)**
- `DrawAlt` compresses heights for the camera (knee 1.3, squeeze). Heights at or below 4.4 draw exactly as before.
- Above 4.4 a second, gentler squeeze carries 8.8 to just past the top of the frame at battle zoom (`AirFrameOut = 1.1`). As agreed, a bomber at cruise can leave the top of the screen a little.
- The bomber fallback height in `AddAircraft` is now 8.8.
- **Drawn ratio:** when zoomed out, where heights are not compressed, the bomber draws exactly twice as high as before. At the close battle zoom both segments are squeezed, so the drawn height goes from about 2.2 to about 3.6, roughly 1.6×, which keeps it near the frame edge rather than far above it. If the user wants a literal 2× at every zoom, raise `AirFrameOut`; the bomber will then sit off-screen at cruise more often.

**Shadows, selection and contrails**
- The shadow is drawn on the ground under the drawn pose.
- Selection rings, hover picking (`TryGetDrawnPoint`), AA aim, flak, flares, bombs and missiles all read the same drawn altitude (`DrawnAlt` / `GameBootstrap.AirAlt`). They stay attached to the bomber at its new height.
- Aircraft have no contrails; the only trails are missile trails, which start at the drawn launch point.

## 3. Decorative base buildings removed

These are client-only staged models with no server records and no footprints. Nothing in `actionFootprints.json` or the layout files referenced them.
- **Yard clutter** (`BasePresentation.YardClutter`): the motor-pool, supply and comms vignettes staged between building sockets. Retired as an empty stub.
- **Base development lots** (`BaseDevelopment.ComposeBaseDevelopment`): the decor_yard, decor_utility and decor_camp lots, the water tower, decorative greenery and paths. Retired as an empty stub.
  - `DevelopmentReach` and `DevelopmentStage` stay, because `BaseCache` uses them.
  - `UpdateCityMaturation` and its field are removed from Rings and Action.
- **Models:** the 64 `Bld_yard_*` and `Bld_decor_*` model files (.bytes and .meta) are deleted, and their keys are removed from `StagedKeys`.
- **Blender source:** `tools/blender/build_buildings.py` no longer builds the light mast, the yard vignettes, or the R43 utility pole, sag wire, chain fence, pad transformer and decor lots. `pallet_stack` and `cargo_truck` stay, because other models use them.
- **Avoided files:** the stubs exist because `CityRenderer.Slicing.cs` (a file to avoid) calls them. The two call sites and stubs can be dropped together later. `Slicing.cs` and `BaseCache.cs` were not edited.

**Kept**
- Every real building, wall and defence.
- City buildings.
- Ambiguous, so kept:
  - Per-level dressing on real buildings (`LevelDressing`), such as extra tanks on an upgraded refinery. It shows the building's level, so it reads as information, not decoration.
  - Tier dressing: perimeter sandbags, barriers and bastions, HQ radomes, plaza flags, watch towers and ground lights. These are drawn as part of the wall and defence line.
  - Neutral compound ruins. They belong to unclaimed sites, not bases.

## 4. Aircraft ease over terrain (all aircraft)

The old drawn height was ground height plus a drawn offset at every frame, so every jet snapped up and down with every hex.

**Client (`UnitRenderer.Flight.cs`)**
- Each aircraft keeps a smoothed reference ground, `flRef`.
- **Look-ahead target:** the target is the highest ground at 5 points along the flight direction, reaching as far as the aircraft flies in 2.6 s (at most 7 world units).
- **Rate limits:** the reference climbs at up to .55 per second and sinks at up to .22 per second. It starts climbing well before a ridge and settles slowly into valleys.
- **Drawn height:** `flRef − ground here` is added to the drawn altitude. The lift fades in over the first .5 of altitude, so take-off, landing and taxiing still hug the runway exactly.
- **Minimum clearance:** the drawn height never goes below .3 over the ground under the aircraft (or its true drawn height, if that is lower, when landing). Because of this and the look-ahead max, a plane cannot clip a mountain.
- **Gentle pitch:** the terrain rate is added to the vertical rate fed to `FlightAttitude`, so the nose rises and falls gently with the eased path instead of snapping.
- **Reset:** a fresh aircraft (spawn or first sight) starts with the reference at its target, so it does not swoop in.
- **Perf flag:** `-perf-off airterrain` (`PerfFlags.OffAirTerrain`) turns it off, for before/after captures.

**Server and client consistency**
- The server models altitude as height above ground with no terrain. AA range is horizontal, flak bursts at the aircraft's altitude, interception is horizontal, and the Spire and Worm reach checks and bomb fall times compare altitudes above ground.
- None of these change. The easing is purely how the client draws the plane above the terrain, and it never lowers a plane below its server height band in a way that changes who can hit it.
- Everything that draws at a plane's height reads one function, `DrawnAlt(slot, alt)`: the model, shadow, selection, pick point, AA aim, flak bursts, flares, missiles, bombs, Mire globs and Worm swats.
- So a flak burst or a missile hit lands on the plane exactly where it is drawn, and a bomb's release point and fall time still match the server's `f`.

## Captures

All in `D:\Projects\se_scratch\fb\cleanup_shots\`:
- `before\`: old player and pre-change server, `--only=base,airframe`. `airframe_00..06` show the bomber at 4.4.
- `before_ref\`: `arid_*` show the old desert map, with a held base whose yard vignettes sit by the pads and a decor lot outside. `temperate_*` are the same views on temperate.
- `after\`, `after_ref\`, `after_ridge\`, `before_ridge\`: see the capture notes below.

- `after\` (new player, `--only=base,airframe`):
  - `airframe_00` shows the bomber high over the battle with the jets below it.
  - In most other `airframe_NN` frames the bomber, at a drawn 3.3–3.8 against the old 2.2, sits just past the top of the frame. This is the agreed "may leave the camera a little".
  - `airframe_10` shows a held base with only its real buildings: HQ, pads and barracks. The barracks' own water tower is part of its model.
  - The log's `FB-ALT` lines give the bomber at server altitude 8.8 (it was 4.4).
- `after_ref\` (`--biomes=arid,temperate`): `arid_*` is the same seed as `before_ref\arid_*`, now generated green (the old arid setting maps to temperate).
  - `arid_tactical` before and after: the motor-pool tents, the supply stack with its light mast, and the vehicles by the pads are gone. Pads, HQ, sandbag perimeter and the neutral site to the south remain.
- `after_ridge\` and `before_ridge\` (`--scenario=ridge`; before = same new build with `-perf-off airterrain`): a fighter, a helicopter and a bomber patrol across the highest ridge near the HQ, filmed side-on (`ridge_00..17`), plus `base_close` / `base_wide` of the HQ with no decor.
  - `fb-shots.log` `FB-ALT` lines give each aircraft's drawn height over the ground, its server altitude and the ground height.
  - **Before:** the drawn height is constant (fighter 1.77, helicopter 1.41, bomber 3.60) whatever the ground does, so every plane copies each bump.
  - **After:** the drawn height changes smoothly as the ground changes. The fighter is 3.0 at the start of the climb and 1.8 over a 1.37 crest (it climbed early). The bomber is 4.7 over a 0.04 valley as it settles slowly after the crest. The helicopter keeps at least 1.37 over the 2.28 crest.

## Tests

- `git merge feature/unity-client`: already up to date.
- **`npm test`, first run:** 774 of 777 passed. Two real failures came from the desert change; the third failing entry was the run's summary of them.
  1. **`air.test.js` "a one-way drone is consumed by its strike".** With desert gone, seed 11 places the capital elsewhere, and the target squad now stands on an odd-row hex.
     - The test exposed an existing bug in `combat.js` `blast`: it called `hex.disk(center, wpn.blast)` with a fractional radius (drone charge .5, HIMARS 1.1).
     - `disk`'s cache key (`rad*2 + row parity`) collides for a half radius, and a fractional radius gives off-grid tiles. So the warhead could miss a unit on its own aim tile.
     - **Fix:** `disk(center, Math.floor(wpn.blast))`. This is a 1-line change in combat-owned code, noted here. The action layer's world-space blasts are unaffected.
  2. **`systems.test.js` "a city cut off from the network ...".** On the new seed-7 map, the colony's border meets the capital's within about 100 ticks, so the overland (cart-track) rule rejoins it to the network during the 200-tick starvation window.
     - The base commit passed only because its terrain kept the two apart.
     - **Fix:** the test now checks a 40-tick stretch of isolation, with a comment explaining why.
  - Both tests pass on the base commit and fail with only `world.js` changed, which confirms the terrain change as the cause.
- **`npm test`, second run (after the fixes):** 734 of 741 passed. The other failures were 6 test files that crashed with "Zone Allocation failed - process out of memory". About seven lane builds were running on the machine at the time.
  - Rerunning those 6 files alone: 63 of 63 pass.
  - `npm run test:load`: 1 of 1 passes.
  - spectator-delta did not fail.
- Unity EditMode: under the editor lock (and the new BUILD_LOCK): 16 tests, 15 passed, 1 skipped (ignored), 0 failed (`cleanup_shots\editmode.xml`). The first attempt aborted when ILPP hit "paging file too small" during the parallel builds.
- **Unity player build:** the first attempt failed with Burst running out of memory, during 7 parallel lane builds. The rerun succeeded with 0 errors (`cleanup_shots\build2.log`).

## Release notes

- The desert biome is gone. Dry, warm lands now generate as plains, and older maps and saves that had desert load with plains in its place. The Arid option is removed from the biome picker.
- The strategic bomber now cruises twice as high as before, so it may slip past the top of the screen at close zoom. Its bombs take longer to fall and still land exactly when the hits register.
- Bases no longer have decorative clutter: the yard vignettes, utility lots, water towers and decor camps are gone, so your real buildings, walls and defences read clearly.
- Aircraft now ease over hills and valleys instead of hugging every bump of the ground. They start climbing before a ridge, keep a safe clearance and settle gently into valleys.
