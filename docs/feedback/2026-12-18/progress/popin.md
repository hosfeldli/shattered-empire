# Lane: popin (R37 + R41), feedback pass 2026-12-18

Branch `fb/popin` from `feature/unity-client` at 9f026ae. Client-only changes: no server, protocol or snapshot change.
Nothing was compiled or run (lane rule). Every API used was checked against existing usage in the codebase.

## R37 + R41: map elements must never pop in late (done, needs the verification sweep)

### Root causes found (code reading; the plan's guesses were partly right)
1. **Trenches (`popin.jpg`: dark scars, no works).** `TrenchRenderer.Pump` joined a changed node into its 8×8 group
   mesh only once *no node was waiting*. In an 8-AI match nodes are re-queued all the time (1 Hz digging progress, and
   every crater within three hexes re-keys a node), so groups could go unjoined indefinitely. The terrain chunk draws
   the scar from `TrenchGeometry` at once, so the player saw scars with no works. The details (sandbags, wire, timber)
   were re-collected only when both queues were empty, which starved them as well. The node queue was also processed
   in `Dictionary` order, and each group join scanned every node on the map.
2. **Defences, facilities, any building (`popin.jpg`: an empty base slab with only icons).** A building was drawn
   only when its whole 16×16-hex render cell was recomposed. Cells are re-dirtied constantly in a big match: craters
   and their 30 s map-wide healing steps, construction progress in 10 % steps, harvested pickups. Cells holding a base
   compound were sorted after *every* other dirty cell on the map, then held back 1.25–4 s per recompose. So a new
   defence or facility at a base could wait many seconds. Buildings were also composed last within the cell's
   compose, after the streets and the compound.
3. **Wrong order everywhere.** The city, terrain and trench queues sorted by distance from the camera's logical eye.
   With the tilted RTS camera the eye stands behind the focus, so ground behind the view (never seen) ranked level
   with the middle of the screen. There was no prefetch ahead of a pan.
4. **One compose at a time.** A routine base recompose (up to ~170 ms of work in 2.5 ms slices) kept a newly explored
   or re-roaded cell in view empty or stale until it finished.

### Changes
- `Runtime/Rendering/ViewPriority.cs` (new): this frame's camera frustum, grown by a prefetch margin (a quarter of the
  zoom distance plus the pan lead), and a focus point led ~0.6 s along the pan. `Rank()` puts in-view work first,
  then nearest the led focus. Set once per frame in `GameBootstrap.Present` (one line, before `terrain.Update`).
- **City (`Runtime/Cities/CityRenderer.Patches.cs`, new; small hooks in `CityRenderer.cs`, `CityRenderer.Slicing.cs`,
  `Core/World/StructureStore.cs`):**
  - *Building patches:* every building whose look changed since its cell was composed (new, finished, upgraded,
    damaged) is composed **on its own, at once**, through the same `ComposeBuilding` recipe (the placement ghost's
    method, which saves and restores an in-flight sliced compose). It goes into a small overlay cell drawn with the
    city. Its old instances in the drawn cell are hidden in place: the cell now records each building's instance
    ranges and visual key while composing. The swap is atomic (old look until the new one exists, never nothing).
    When the cell is recomposed with the current look, the patch is dropped in the same frame. Budget: `PatchBudgetMs`
    1 ms a frame (at least one patch), nearest the view first. Not patched: ground quads (pads, outpost yards), flags,
    and compound lanes. They arrive with the cell's next compose, as before.
  - *Cell order:* in view (with margin) first. Within the view band: never-drawn cells, then cells whose roads
    changed (a `RoadHash` per cell is compared when `World.RoadRevision` moves), then routine recomposes, then base
    recomposes. Then the same order outside the view.
  - *Urgent cells* (never drawn, or roads changed) in view preempt a routine job in flight (its cells go back to dirty),
    are exempt from the base hold, and get `UrgentSliceBudgetMs` (4 ms instead of 2.5) a frame until drawn.
  - `StructureStore.TryGetVisualKey`: one accessor, so the patch scan does not re-hash every building.
- **Trenches (`Runtime/Battlefields/TrenchRenderer.cs`, `WarzoneRenderer.cs`):** nodes and groups are pumped in view
  order. Within a band, never-built nodes and groups without a mesh come before refreshes. At least one group is
  joined every frame (nodes take 60 % of the budget). Details are re-collected every 0.25 s while work is queued.
  Groups keep a member list, so a join no longer scans the whole map. While a never-built node is in view the budget
  is multiplied by `CatchUp` (2.5), for a line the camera just reached or a spectator joining mid-match. The trench
  pump has its own `TrenchBudgetMs` (1 ms). The battlefield tiles keep at least half of `BudgetMs` after it, and
  their queue (wrecks and no-man's-land props) is sorted in view order too.
- **Terrain (`Runtime/Terrain/TerrainRenderer.cs`):** dirty chunks are scheduled in view order. Within a band,
  never-built chunks (holes) come before rebuilds (which keep drawing their old mesh).
- **Vegetation:** only through the chunk order above. Tree, grass and understory LOD distances and densities are
  untouched, to avoid conflicts with the biomes lane.

### Performance budget
- Main thread, worst case per frame: city compose slice 2.5 ms (4 ms only while an urgent cell is in view), patches
  ~1 ms (only while queued), trenches 1 ms (2.5 ms only while a never-built node is in view), battlefield tiles
  ≥ 0.75 ms. Steady state with nothing queued: the same as before.
- No new per-unit or per-building GameObjects, materials or lights. The overlay is one extra cell of instanced
  batches. Hiding writes a building's instances in place (one batch re-upload). The patch scan iterates the buildings
  only when the structure revision changes, or when a cell is presented while patches exist. The scan uses dictionary
  lookups with no allocation (pooled patch objects). Sorting uses reused arrays.
- More is now drawn sooner, so frames in a big battle may carry slightly more compose work than before. Compare the
  benchmark p95 against the previous run.

### Merge notes
- Shared files touched minimally: `GameBootstrap.cs` (1 line), `StructureStore.cs` (1 accessor),
  `CityRenderer.cs` (Cell fields, `Update` → `UpdateCells` plus a new public `Update` in Patches.cs, the sort and hold
  lines, the draw and dispose hooks), `CityRenderer.Slicing.cs` (5 hooks), `TerrainRenderer.cs` (sort only),
  `TrenchRenderer.cs` / `WarzoneRenderer.cs` (pump scheduling only; the cross-section and BuildNode are untouched).
- **fieldworks lane (R22 barbed wire as a trench-like line):** if it adds wire runs to `TrenchRenderer`, they go
  through the same `Pump`/`Assemble`. Keep the `Join`/`Leave` group membership when a node changes group, or
  `Assemble` will miss the node.
- **biomes lane (R13/R12/R2):** no overlap in tree code. Denser forests make chunk rebuilds heavier, and the new
  order puts in-view chunks first, which helps.
- **fire lane (R1/R6):** burning trees re-dirty chunks; the same view order applies. If wildfire adds a per-frame
  chunk dirtying path, it should not mark chunks dirty every frame (that would keep `HoldScheduling`/jobs busy).
- **R17 (rules lane, trenches indestructible):** `TrenchRecord.Hp` stays in the node key. With no more damage it
  simply never changes.

### Final verification: what the lead's 8-AI spectate pop-in sweep should check
Compile first: these files have never been compiled. Watch for C# errors in `CityRenderer.Patches.cs`,
`ViewPriority.cs`, and the `TrenchRenderer.Pump`/`Order` changes.
1. **Setup:** 8-AI FFA, spectate, play to ~30 min (bases full of defences, trench lines, roads between bases), then
   sweep the camera: (a) a fast pan across the whole map at the default zoom; (b) jump (minimap clicks) to each base
   in turn; (c) zoom from strategic down to battle zoom over a base; (d) hold over an active front for 60 s.
2. **Per frame, a known structure must be drawn.** Log these diagnostics every frame (all public):
   - `city.PatchesQueued`, `city.PatchesLive`, `city.PatchesBuilt`, `city.Preempted`, `city.DirtyCount`;
   - `warzone.Works.Pending` (trench nodes waiting) and `warzone.Works.GroupsPending` (trench groups waiting to be joined);
   - `terrain.DirtyCount`.
   Pass: within ~2–3 frames of a jump, `PatchesQueued` is 0 and no never-built trench node is pending **in view**.
   Patches may stay live for seconds; that is expected (they are drawn).
3. **Visual checks (screenshots, compare `popin.jpg`):**
   - every base after a jump shows its facilities, defences and turret heads immediately. No bare slab with icons.
   - trench lines show their works (banks, sandbags, timber) wherever the terrain scar shows, including along a front
     under steady shelling. No scar without works for more than a frame or two.
   - a defence finishing construction swaps site → finished body in one frame: no frame with neither, no frame with
     both overlapping. Check one in a base and one in the field.
   - an upgraded or damaged building (stage change): one swap, the dust burst plays once, no double geometry.
   - a newly built road appears within a frame or two in view, also while a base nearby is recomposing.
4. **No new artefacts:** hidden instances must not show anywhere. They are shrunk to 1e-4 and sunk 10,000 units.
   Look for odd specks or shadows below the map at strategic zoom. Building ghost placement still works (the ghost
   and the patches share the save/restore of an in-flight compose). The first frames of a match (warm-up) still
   compose nearest-first.
5. **Benchmark:** run the usual city/scale bench and the 4v4 soak. Frame p95/p99 must not regress beyond noise.
   Watch `ComposeSliceMsMax`, the trench `LastPumpMs` and `BaseCellComposeMsMax`.
6. **Units:** not changed. Their per-frame frustum cull (`UnitRenderer`, margin 1.2) was already exact. If the sweep
   still shows units appearing late at screen edges on a fast pan, raise `UnitRenderer.CullMargin`.

## Release notes (suggested heading: Fixes)
- Defences, base buildings and other structures now appear the moment they are built or come into view, also in
  large 8-player matches. Changed buildings swap to their new look at once instead of waiting for the area to rebuild.
- Trench lines no longer show as bare dark scars: their banks, sandbags and timber are built first where you are
  looking, even under heavy shelling.
- Roads, terrain and battlefield wrecks now load in the direction you are looking and panning first, so moving the
  camera across the map no longer reveals half-built areas.
