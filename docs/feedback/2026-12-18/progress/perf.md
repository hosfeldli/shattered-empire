# Perf and fixes lane (2026-12-19)

Branch `fb/perf`, worktree `D:/Projects/se_scratch/fb/perf`. Builds are non-development Windows players, benched at
1920x1080 windowed, `-quality high`. Baseline is `player_14c75d2`. The final numbers come from the merged build
(feature/unity-client with Mire anti-air, the flak change and the air wing). Each base/fix pair ran back to back.

**CPU contention.** Every run shared the machine with other agents' work: two node AI-trace sims at about 18% CPU each,
a batch Unity build (airwing), and "Discovery-d" at about 19%. Repeat runs of the same build varied by ±15% on CPU-bound
segments, and the massive battle is not deterministic: 470–700 units were visible at the end. Read single numbers with
that in mind.

## Findings

1. **GPU at mid zoom (z40 in the massive bench): rocks and shrubs drew full detail.** `InstanceBatch` takes the GPU-cull
   LOD path only at 256 or more instances per chunk (`GpuCulling.MinInstances`). Most rock chunks (R13) and many shrub
   chunks (2026-12-19) hold fewer, so they took the CPU path with no level of detail: the 128-triangle boulder out to
   260 units (shadowed within 36) and the ~120-triangle shrub out to 60. On the head build, turning both off took z40 from
   40.6 to 83.6 fps (GPU 17.3 to 9.0 ms). The fix: chunks on the CPU path now draw the LOD band of their nearest
   point (far boulder past 45; shrub Lo past 10, Far past 26). GPU-path chunks are unchanged.
2. **InstancedLit compile failure (caught before commit).** The tree-char change sampled `_SE_FireTex` through
   `sampler_SE_GroundTex`, which InstancedLit never declares. The forward pass failed to compile and every InstancedLit
   object (units, buildings, trees, shrubs) drew only its shadow. My first two players had this bug, so their benches are
   invalid and are not reported. `SE_FireOwn` now uses the fire texture's own sampler.
3. **Close-zoom triangles and setpass in the 8k scale bench are not terrain.** With shrubs and rocks, density, tree shadows,
   or trees off, close zoom still drew about 22–24M tris and 490–560 setpass (baseline 13.8M / 372), while frame rate was
   at or above baseline (43–45 vs 43.2 fps). The growth comes from unit and city content (city level dressing, wire runs,
   upgrade visuals, unit kit, new vehicle models). Tree shadows account for about 45 casters and 45 setpass.
4. **Main-thread CPU in the scale bench.** The city phase is +2–3 ms. That is the R37/R41 building patches (1 ms) and
   urgent compose slices (4 ms) traded for pop-in, which is the user's in-progress CityRenderer slicing/base-cache area,
   so I did not touch it. The units phase is +3–5 ms: the R40 planted-figure walk, the flamer torso and kit checks, with
   most of the noise from worker contention.
5. **Mire spires** are built lazily, skipped when there are none, and capped at 16 instances in two batches. No measurable cost.
6. **Flak (twice the bursts, 2–3 puffs, 5–8 s smoke).** In the sandbox air battle: 4,584 live particles at the end
   (the 12,288-slot alpha ring was never full), 0 skipped. GPU at z40 is 7.1 vs 4.9 ms on the baseline (139 vs 197 fps),
   which includes the air wing and the rest of the merge. As a guard, once the smoke ring is 60% full each shell keeps
   only its dark core puff, with the same 5–8 s life.
7. **Trench queue (74 → 387).** Digging progress re-keyed a node on every percent, so a line being dug re-queued all
   of its nodes. Nodes now re-key in 10% steps, and the pump's budget scales with the queue length and the nodes in view
   (up to 2.5× the 1 ms budget while something in view waits), so the queue drains.
8. **Far rivers (G2), sea seam, burning trees, flames.** See Release notes. Shots are in `D:/Projects/se_scratch/shots/perf/`.
9. **Warthog roundels.** `tools/blender/build_atlas_vehicles.py` builds the MK_WARTHOG wing roundels as `('disc', ...)`
   team-mask shapes, so a plain disc in the owner's colour (red for team red) is by design, not a bug.

## Numbers (final merged build vs `player_14c75d2`)

| Bench | Baseline | This branch |
|---|---|---|
| Massive overall fps | 33.0 | **38.5** |
| Massive z14 fps (main / GPU ms) | 15.4 (56.9 / 35.0) | **19.8** (45.9 / 32.1) |
| Massive z40 fps (main / GPU ms) | 50.7 (15.1 / 13.5) | **57.3** (14.0 / 12.3) |
| Scale far fps | 31.5 | 24.8–34.1 (5 runs) |
| Scale middle fps | 21.8 | 20.7–23.5 (5 runs) |
| Scale close fps | 43.2 | 40.2–45.0 (5 runs) |
| Scale close tris / setpass / shadow casters | 13.8M / 372 / 206 | 22.4M / 549 / 320 |
| Air battle z40 fps (GPU ms) | 196.9 (4.9) | 139.3 (7.1), 0 particles skipped |

For comparison, the lead's verification had the regressed build at massive overall 37.3 and z40 55.1 (GPU 17.8).

## Open items

- Burning ground still shows a translucent orange wash with the ash pattern under it. Softening the four fire point lights
  and the terrain ember glow did not remove it, so it is most likely the lit low smoke and flame-bed particles. Look in
  `EffectsRenderer.Wildfire`.
- In the fbshots staging, the fire spread from 10 lit hexes across a whole forest within 40 s (server wildfire spread rate).
- Scale-bench close-zoom tris/setpass growth from city and unit content (finding 3).
- The close Warthog and Fighter Jet shots (`warthog_N`, `jet_N`) do not hold the aircraft in frame: the scripted camera
  does not keep up with a jet at 2.2–3.2 units. Earlier wider frames show both only as small silhouettes, so a proper look at the
  jet's shape and the roundels still needs a slower or parked aircraft (or the showcase camera).
- `-perf-off clouds,shrubs,rocks,density,trees,riverfar,wildfire,treeshadows` is available for future bisects.

## Release notes

### Visuals

- Burning forests now char: trees brown and then blacken as the fire works through them, leaving burnt trunks behind.
- Wildfire flames are taller and lean with the wind, tree crowns catch in a big blaze, and dark smoke curls up from the canopy.
- Rivers seen from far out are thin, continuous blue lines that wind with the land, instead of wide straight slabs with gaps.

### Fixes

- Fixed a thin zigzag line that could cut across open sea.
- Trenches under construction no longer fall further and further behind on screen during long matches; new works appear promptly.
- Smoother frame rate over wooded and rocky ground at mid zoom: distant rocks and shrubs now use simpler models.
- In very large air battles, flak smoke thins out a little so it never crowds out other battle smoke; it still lingers just as long.
