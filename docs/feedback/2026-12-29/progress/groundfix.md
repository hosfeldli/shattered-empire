# fb/groundfix — units under the ground (craters by the base walls), canopy cutout, x-ray wedge

Branch `fb/groundfix` (worktree `D:/Projects/se_scratch/fb/lateperf2`), base 7dc2cb8a.

User: "near base walls when there is a crater tanks can sit in them and appear under the ground."
Coordinator (review of treelook): the canopy cutout round selected units is far too aggressive (a whole stand vanishes, its
shadows stay); an odd blue wedge under the selected tank.
User (via coordinator): "The worn traffic lines also aren't seamless, there are segments that are disconnected, that's not
how it should look."

## Items

| # | Item | Status |
|---|------|--------|
| 1 | Crater by the wall: units sink under the base's paving | done |
| 2 | Audit of other places units can appear under the ground | done (see below) |
| 3 | Canopy cutout per tree, partial, shadow follows | done |
| 4 | Blue wedge under a selected tank (x-ray proxy self-occlusion) | done |
| 5 | Tests, captures, release notes | see Verification |
| 6 | Worn tracks drawn as disconnected segments | done |

### 1. Why tanks sat under the ground by the walls
Not a server/client disagreement: the server has no heights (vehicle Y and tilt are client-only, from TerrainView.GroundHeight,
which includes the crater bowls). The base compound's ground (the gravel hardstand and plaza, plot aprons, ring road, plot
roads and the approach roads out of the gates) is draped once and replayed by the base compose cache
(CityRenderer.BaseCache.cs) — craters are deliberately not in its key, so shells never recompose a base. So a crater landing
on the yard after it was composed was drawn by the terrain mesh *under* the flat paving, while the tank standing there sank to
the bowl's floor (up to 0.16 deep for a bomb): the hull under the yard surface, right inside the walls where sieges shell.

Fix: **hard ground** (TerrainView.HardIndex/HardData, WorldModel.ApplyHardGround): a compound's paving is a disc over the yard
(as far as its draped rim reaches: hardstand outer + .24 for a held base in the base scheme, foundation + .16 for the legacy
yard and a destroyed base's slab) plus capsules along every compound lane outside it (RoadCurve.CompoundLanes: approach roads,
trunks, plot roads; half-width + .05 for the kerbs). The crater bowls, rims (DamageHeight) and the mesh's drawn crater relief
and scorch (ChunkMeshJob.CraterRelief) fade out over .14 as they reach hard ground — for the terrain, the units, trees and the
paving alike, so nothing disagrees. The fresh-shell crater decals (CraterField) still mark the paving, so a shelled yard
still shows its shell holes, flat. Built in ClientSession.UpdateHardGround (only when the sites, their parcels, tier or defence
level, or the composed lanes change; a geometry update, deferred while terrain jobs run); only hexes whose records change *and*
carry a crater are re-meshed. The base cache key includes the site's applied hard ground (WorldModel.HardSiteKey), so a base
composed before its hard ground was applied (a captured base with craters in it) recomposes once, on crater-free ground.

Also: **hulls rest on their tracks.** UnitRenderer.Vehicles HullAttitude: the hull sits on the plane through its four footprint
corners (their mean) when that is above the ground under its centre (a dip narrower than the hull: a shell hole, a crater's
bowl), capped at .22 × scale + .02; and the corners and centre read the *drawn* ground (crater relief: lip, broken floor,
thrown clods), so a track on a crater lip rests on it. On a plane or a crest this adds nothing.

### 2. Audit (other places units can appear under the ground)
- Town streets: their cache keys on craters (StreetCache) — they re-drape into a crater, units agree. OK.
- Bridges, ramps, graded roads: HullGround / GroundJob use RoadCurve.SupportHeight (the deck). OK.
- Shorelines: the coast field is inside GroundHeight (mesh, units, roads all sample it). OK.
- Building pads (slopes): TerrainView.Pads are inside GroundHeight. OK.
- Trenches: drawn as their own mesh on the ground; troops stand at grade. OK.
- Forest lanes, worn tracks (forestdrive): decals on GroundHeight, no terrain deformation; felled trunks lie on the ground. OK.
- Crater lips (render-only relief, up to ~5 cm): hulls now read it (above). Infantry still stand on the shared datum (a few cm
  into a lip at most, hidden by their feet).
- The coarse terrain LOD (chunks > 70 from the camera) has no crater dips or relief; units there are icon-sized. Left as is.
- Neutral towns' compounds (ring road and approaches, also cached): covered by the lane capsules.

### 3. Canopy cutout (SETreeLook.hlsl SE_CanopyCut, TreeInteraction.Cut, UnitRenderer.TreeLook.cs)
It was a per-pixel hole of radius .4–.5 down the whole unit-to-camera ray, "clean hole in the middle": every crown along it
vanished outright (a stand round a selected squad), while the shadow pass kept them all. Now per tree: a crown is thinned
only when the ray from the selected unit to the eye passes through the core of the crown (within about .55-.9 of its radius, plus the unit's) of the trunk's axis at a
height inside the crown, in front of the unit (closest approach of ray and axis; crown from the broadleaf model's bounds,
_SE_TreeCrown, × the tree's height scale). The cut radius is the unit's own (ring radius, .10–.30), not .4–.5. Its leaves
dither to about half (50 % of the pixels); the bark (surface 13) stays. The shadow pass applies the same per-tree thinning
(with the cut's own eye, _SE_TreeCutEye), so the shadow fits the thinned tree. Off: -perf-off canopycut.

### 4. The blue wedge under a selected tank
The x-ray proxy (SEXRay: ZTest Greater, a box round a vehicle) drew wherever *anything* hid it — including the tank's own hull,
barrel and tracks poking out of the box and the ground cutting its lower edge: the blue wedge on the ground, the blue gun line
and the tinted flanks in the treelook shot. Now (when the depth texture is there, `_SE_SoftParticles`) only an occluder at least
~.07–.17 nearer the camera than the proxy shows it (a crown, a building), so the unit's own parts and its ground never do.

### 6. Worn tracks as continuous lines (Battlefields/WornTracks.Lines.cs, Resources/Shaders/WornTrack.shader)
forestdrive drew each worn edge as up to three separate decal quads per hex (centre to edge midpoint, or one chord), every
quad with its own faded ends and its own lifted height: at every hex boundary and every segment the line broke, faded and
stepped, and the width and tint stepped per hex. Now the worn edges become a graph (a node at each worn edge's midpoint,
shared by both hexes; a hex centre where tracks meet, turn sharply or end; a pass-through hex links its two midpoints, the
chord its lane of trees is cut along). Its chains between ends and junctions (and closed loops) become polylines unwrapped
across the world seam, smoothed with a centripetal Catmull-Rom spline (no cusps at the grid's sharp turns), sampled every
.1 and swept into **one draped ribbon mesh** for the whole map (three vertices across, each on the ground; independent of the
terrain chunks, so no chunk seams). Width, tint, opacity and the trail-to-dirt-road texture blend ease along the line from
node to node; the strips repeat along the line (no faded ends inside it); a free end fades out over .5; a Y or X junction
ends its branches at the hex centre under one trodden patch (patches only at junctions now, not on every hex of a level-2
track). Rebuilt only when the rows change; one draw (an identity instance through InstanceBatch, so the world-wrap images
work). The lane of felled trees and trodden grass (ChunkMeshJob.OnLane) still follows the straight chords; the spline stays
close to them except at sharp corners, where it cuts the corner a little. Off (the old decals): `-perf-off trackline`.

### Files
Client: `Core/World/TerrainView.cs` (HardIndex, HardData, HardMask; DamageHeight masked), `Core/World/WorldModel.cs` (pool,
ApplyHardGround, HardSiteKey), `Runtime/Cities/CityRenderer.HardGround.cs` (new: the shapes), `CityRenderer.BaseCache.cs`
(one key line), `Runtime/Session/ClientSession.cs` (UpdateHardGround), `Runtime/Terrain/ChunkMeshJob.cs` (view fields,
CraterRelief masked), `TerrainRenderer.cs` (two fields), `Runtime/Military/UnitRenderer.Vehicles.cs` (bridge, drawn relief),
`UnitRenderer.TreeLook.cs` (cut radius), `Runtime/Rendering/TreeInteraction.cs` (crown, eye), `Resources/Shaders/SETreeLook.hlsl`,
`Foliage.shader` (three call sites, rootS interpolators), `SEXRay.shader`, `Runtime/Core/PerfFlags.cs` (OffGroundFix, at the end:
`-perf-off groundfix`), `Runtime/App/GameBootstrap.GroundFixShots.cs` (new), `GameBootstrap.FeedbackShots.cs` (two lines),
`Tests/GroundFixTests.cs` (new EditMode test), `Runtime/Battlefields/WornTracks.cs` (partial, four one-line hooks),
`WornTracks.Lines.cs` (new), `Resources/Shaders/WornTrack.shader` (new), PerfFlags.OffTrackLine (`-perf-off trackline`).
Server (dev only): `server/sim/devGroundFixScenario.js` (new 'fbcrater' staging), `actionGame.js` (import + one line),
`tools/fb-shots.mjs` (--scenario=crater).

### Merge notes
- No protocol change, no server gameplay change.
- Expected small conflicts: PerfFlags.cs (end of the off block), GameBootstrap.FeedbackShots.cs (the staging list and one
  dispatch line), actionGame.js (import and stage line), fb-shots.mjs, Foliage.shader / SETreeLook.hlsl (treelook's canopy cut
  replaced), ChunkMeshJob.cs (two view fields), TerrainRenderer.cs (one line), WornTracks.cs (forestdrive's file: the
  partial keyword and four one-line hooks).
- `-perf-off groundfix` restores the old ground (craters under the paving) and hull resting, for before shots.

### Play Mode checks
- Shell your own walled base (or `--scenario=crater`): tanks on the yard, in a gate and on the approach road stay on the paving;
  craters on the open ground outside still have bowls the tanks drop into, and their tracks ride the lips.
- Select a squad at a wood's edge: only the crown(s) actually over it thin to a dither, trunks stay, shadows thin with them.
- Select a tank in the open: no blue wedge or tint; push it under a tree: its silhouette shows through the crown.

## Verification
- Server: full `npm test` 1070 tests, 1069 pass, 0 fail, 1 skipped; `npm run test:load` passes (tick p95 39.3 / 36.9 / 30.9 /
  44.8 ms, four 12-empire matches within the 100 ms budget). The only server change is the dev staging `fbcrater`.
- Unity: player build compiles with 0 errors (Mono, 459 MB); EditMode `GroundFixTests` 7/7 passed (run filter).
- Crater audit (fbcrater, `FB-SHOTS groundfix audit`): before, the court/yard/approach/gate/squad spots had crater depth -.09 to
  -.12 under the paving (hard mask 1); after, 0.00 there (mask 0) and the open-ground crater outside the wall keeps its -.12 bowl.
- Captures (D:/Projects/se_scratch/fb/groundfix_shots/): crater by the wall `before|after/gf_*` (court, yard, gate, approach,
  outside, squad; close and low, plus gf_base_tactical and _night; the after audit is in `after_crater/`); worn tracks
  `before|after/fd_worn_{close,mid,far}` (+ _night; before = `-perf-off trackline`); canopy and x-ray
  `before|after_canopy/temperate_forest_units_selected{,_close}` (before = `-perf-off canopycut`; the wedge's before is
  treelook's `treelook_shots/picks/forest_units_selected_close_after.png`).
- FPS (same build, temperate ref, all on vs `-perf-off groundfix,trackline,canopycut`, two alternating rounds; other lanes'
  builds and players were running, so the spread is ±50 % and no difference is measurable): treelook close/middle/far on
  75.7/74.0/73.3 and 49.3/63.6/56.3, off 41.3/37.8/35.3 and 59.2/64.6/60.7; ref tactical/operational/strategic on
  45.6/45.5/61.9 and 53.9/52.5/110.5, off 35.3/41.8/62.6 and 105.0/97.4/76.2. Costs by construction: the worn tracks are one
  draw (was three instanced batches), hard ground is a per-hex record lookup only where craters are, the canopy cut is the same
  per-cut loop as before (only with a selection).

## Release notes

### Fixes
- Tanks and other units no longer sink under the paving of a base when a shell has cratered its yard, gate or approach roads: the base's hard standing stays level under fire, and craters elsewhere keep their bowls.
- Vehicles now rest on their tracks or wheels over shell holes and crater lips instead of dropping their whole hull into a dip narrower than they are.
- Selecting a unit near trees now thins only the crown actually hiding it, to a see-through dither with trunk and branches kept, and its shadow thins to match; whole stands no longer vanish.
- Worn tracks and dirt roads are now drawn as continuous, smoothly curving lines that widen into dirt roads gradually and fade out at their ends, instead of disconnected straight pieces per hex.
- A selected vehicle no longer shows a stray blue wedge on the ground or a blue tint on its own hull; its silhouette appears only when trees or buildings really hide it.
