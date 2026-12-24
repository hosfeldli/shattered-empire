# worldart: the 0.13.0 visual leftovers (for 0.14.0)

Lane `fb/artaudit` (the world and art agent). These are the coordinator's five known leftovers from 0.13.0, in order.

## 1. Smoke at night

**Problem.** Black smoke plumes read as black holes at night (`dnf_night_selected`). A dark plume's colour times the weak night light came out near zero. The puff's light clamp is .18 and the flipbook smoke has no floor at all.

**Fix.** `SE_SmokeNight` in `SECommon.hlsl` runs in both smoke paths of `Billboard.shader`, the lit puffs and the blast flipbook. It does two things:
- lightens the smoke colour toward grey and gives it a moonlit floor;
- adds moonlight to the plume's thin edges: the puff's rim, and the flipbook's low coverage.

It is driven by `_SE_UnitNight`, the night weight plus .45 of dusk, with the moon colour. That is the same global as the units' night lift, so it is 0 by day. The fire light on the smoke (`SE_FxLights`) is unchanged. A plume now reads dark grey-blue with lit edges.

## 3. Dark dots in shallow shelf water (fixed)

**Problem.** A faint lattice of dark hex-centred dots showed in shallow shelf water (`temperate_coast_far`). The opaque deep-water fix does not cover it: it makes only the open sea opaque, and the dots sit in the clear shallows.

**Cause.** In `TerrainView.CoastGround`, `CoastZone` interpolated a 0/1 weight piecewise-linearly over the hex's sector points. The weight peaked at every hex centre, so the shaping's depth target pressed each shelf hex centre a little deeper than the water around it. Those small pits showed through the clear water as dots.

**Fix.** `CoastGround` now uses `SmoothCoastZone`: a weight from the real distance to the nearest hex without a shore (within two rings), with a smoothstep fall from 1.0 to 1.9 hex. It is round and has no centre peaks. It is exactly 0 wherever the old weight was 0, so shore meshes still meet the coarse hexes beside them. `CoastZone` stays for the coarse chunk LOD, which only asks whether a hex is outside the zone.

**Seen.** In `w3/ref/temperate_coast_far` the shelf water is clean, with no lattice. The waterline in `temperate_coast_close` also curves more smoothly.

**Check.** The standalone .NET core checks (`dotnet run --project unity/Tests.Standalone`) are unchanged against HEAD:
- 515 "centre height" failures, the same 48 server-world and 466 stress-world ones;
- 1 continuity jump, worst .0387, also the same.

The "centre height" checks have been failing since the shoreline lane's coast shaping. That gate is not part of `npm test`.

## 2. The sawtooth crease at the beach's inland edge (NOT fixed)

**Problem.** A darker hex-sawtooth band runs along the beach's inland edge (`temperate_coast_close`). It is still there in `w3` and `w4`.

**Ruled out** (each tried and captured; none moved the band):
- **The coast zone weight's piecewise-linear fold.** Smoothed by `SmoothCoastZone` above. A slope probe over the zone's fall band also found it no steeper than the rest of the shore (server world p50 .21 against .23).
- **The land clamp `s * .05`.** Capped at .012.
- **Water depth from the field without its centre bumps.**
- **The beach sand stopping dead where a shore hex meets an inland hex.** `CoastShade` runs only on shore hexes, so I faded the beach weight out before the inland hexes (w4). There was no visible change, so it was reverted.

**Likely cause** (untested). The sand's height term in `ChunkMeshJob.CoastShade` (`h < .16` over the water) follows the polygonal hex-sector base ground, so its inland contour is made of straight segments. Along that contour the vertex colour is half sand while `Terrain.shader`'s crisp height blend still draws grass, and grass over a sandy tint reads as a darker brown strip. The next step is to make the shader's sand edge and the vertex colour switch together, or to drive the sand from the smooth coast field rather than the drawn height. Both need a few build-and-capture rounds.

## 4. AutoTrim_lod2 "unreadable (size mismatch)"

**Cause.** `AutoTrim_lod2`, `AutoTrimBase_lod2` and `AutoTrimTop_lod2` were 12-byte SEM1 headers with 0 vertices and 0 indices. The vehicles lane (2026-12-22) shrank the autonomous tank's trim to tiny marker lights. At LOD2, `se_lod.finish` then drops every part as too small, and the exporter still wrote the empty mesh. The loader rejects `v <= 0` as a size mismatch, so the release build logged the warning. The fallback was already the intended behaviour: `GetLod` falls back to lod1.

**Fix.**
- The three empty files and their metas are deleted.
- `se_lod.finish` no longer writes an empty level; it prints that the level above draws there.
- `ModelLibrary.Get` treats an empty SEM header as "not authored", without a warning.

## 5. Bridges captured

**Staging.** `fbbridges` (`devFeedbackScenario.stageBridges`, `--scenario=bridges`, client group `bridges`) is a paved trunk road across the river nearest your base, plus four more intact crossings: timber, paved, timber, paved. `devRoadScenario.stageRoads` now takes the crossings' kinds.

**Shots.** Each crossing is shot close, low along the deck and at tactical zoom, and the first two again at night.

**Seen.** The 898cffe materials read correctly:
- the timber bridge is warm planked wood on timber trestles;
- the stone bridge is grey masonry arches;
- the steel bridge is a girder deck with railings on concrete piers.

**Problem found.** A road running along a river hex rode a level viaduct over the dry part of the hex. Most of the stone bridge's arches stood on grass, with the water under only the first one. The deck was held level across every wet hex, wherever the narrow drawn channel ran.

**Fix.** `RoadCurve` now holds the deck level only over the drawn channel and its banks. That is `ChannelDistance`, the same channel shape as `OnRiverChannel`: the nearest channel of the hex and its river neighbours, so that two river hexes agree on their shared edge. Beyond the channel, the deck grades back down to the ground over .75. A bank hex's approach starts from that graded height, so the two hexes still meet. Bridge bays and piers follow, so a bridge now spans the water and its banks. Lakes and the sea keep the level span.

## 6. Blight matches skipped the rest of their welcome (found while capturing)

**Problem.** The Blight-map look captures never started. In a Blight match the server sends `DAY_CYCLE: null` (there is no day-night cycle there). The client read that as a JSON null value rather than a missing token, and `ReadDayCycle` threw on `cycle["period"]`. Everything after it in `OnWelcomed` was skipped:
- the map's season, tree height and biome (`SetMapStyle`);
- the gameplay mood, the HUD and the descent;
- the saved rejoin token.

This came in with the day-night cycle (6244a6f). It is not in any release tag.

**Fix.** `ReadDayCycle` treats any non-object token as no cycle.

## Verification

Captures come from release players built with the Accelerator flags, under `D:/Projects/se_scratch/fb/artaudit_shots/`:
- **Smoke:** `w2/fight/dnf_night_selected.png`. The plumes read dark grey-blue, not black. In w1 the floor was too light and blue, so it was lowered.
- **Bridges:** `w1/bridges` and `w2/bridges` (`bridge_<k>_<timber|paved>_close|low|tactical|night`). The planking, the arches and the girders read correctly, and w2 has shorter spans with no deck steps. Bridge 2 runs along its river, so its channel lies under the deck; that is a staging artefact.
- **Coast:** `w3/ref/temperate_coast_far` shows the dots gone. `w3/ref` and `w4/ref/temperate_coast_close` show the crease still there.
- **AutoTrim:** no "unreadable" line in any w3 capture log.

Tests:
- `npm test`: 872 tests, 871 pass, 0 fail.
- EditMode: 20/20 pass.
- Standalone .NET checks: 515 failures, the same as the HEAD baseline.

## Release notes

- Smoke at night is lit by the moon and the fires: dark grey-blue with lit edges, instead of black holes.
- Shallow coastal water no longer shows a pattern of dark dots on the sea bed.
- A bridge now spans the river and its banks, instead of running as a long viaduct over the dry ground beside a stream.
- Fixed a warning in the log about the autonomous tank's far-away model.
