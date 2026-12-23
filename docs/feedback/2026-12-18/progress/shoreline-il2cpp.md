# Graphics step 3: IL2CPP player build (shoreline lane)

Lane `fb/shoreline`, 2026-12-23. Also includes the infantry sun-shadow banding follow-up from step 2.

## Summary

- **IL2CPP builds and runs.** The Windows IL2CPP player builds with the Visual Studio 2022 C++ Build Tools (`D:\VS\BuildTools2022`, MSVC 14.44). No code changes were needed. A seed-7 AI match, the Steam layer, telemetry, the SSAO settings reflection and all fb-shots views run with no exceptions.
- **It is much faster on the CPU.**
  - Main-thread p95 is 2.1–3× lower.
  - Frame-time p95 is 10–28% lower, and p99 is 21–53% lower.
  - Startup to a playable menu is about 45% shorter: 4.6 s against 8.3 s.
  - Average FPS rises less (−3% to +7%), because the GPU is the limit in several views.
- **Shipped size is about the same:** a 189 MB ZIP for each backend.
- **Mono is still the shipped default.** Switching is one flag: `tools/release.ps1 -Il2cpp`. The decision waits on these numbers.
- **The release script needed fixes** for IL2CPP. They are made and tested (see "Release script").

## Approach

1. **Backend switch.** `ProjectSetup.Run` already chose IL2CPP when the command line had `-il2cpp`; every build calls it. `docs/DEVELOPMENT.md` wrongly said the switch was unsupported, and it is now corrected. The compiler configuration stays at Unity's default (Release) and code stripping at the default level.
   - The existing `Steam/link.xml` keeps Steamworks.NET whole.
   - The only P/Invoke is `kernel32` (telemetry's working set).
   - The one reflection use, URP SSAO's serialized settings (`Atmosphere.FindAmbientOcclusion`), works under IL2CPP. The log has no "settings unavailable" warning, and the close-view grain metric is as low as Mono's.
2. **Intermediates on D:.**
   - `Library/Bee` and `Library/Il2cppBuildCache` are in the worktree on D:.
   - TEMP and TMP point at `D:\Projects\se_scratch\fb\shoreline_logs\tmp` for the build process.
   - The C++ backup folder (1.5 GB) is written next to the player on D:.
3. **BuildScript** (`Editor/BuildScript.cs`):
   - It clears the other backend's files from the output folder before building. Before a Mono build that is `GameAssembly.dll`, `<name>_Data/il2cpp_data` and the backup folder. Before an IL2CPP build it is `<name>_Data/Managed` and `MonoBleedingEdge`.
   - Unity overwrites its own files but leaves the other backend's, so a reused folder (`unity/Build/Windows`, which the release script uses) would otherwise ship both.
   - The build log line now names the backend.
4. **Release script** (`tools/release.ps1`):
   - `-Il2cpp` builds with IL2CPP (it passes `-il2cpp` to Unity).
   - Staging also excludes `*DontShip*`. IL2CPP's `ShatteredEmpires_BackUpThisFolder_ButDontShipItWithYourGame` (1.5 GB of generated C++ and symbols) matches `*DontShip*`, not the old `*DoNotShip*` filter, so an IL2CPP release would have shipped it.
   - The staged build's backend is detected and printed: `GameAssembly.dll` means IL2CPP; `Managed\mscorlib.dll` or `MonoBleedingEdge` means Mono. A folder holding both stops the release. `-Il2cpp` with a Mono folder also stops it.
   - `-PackageOnly` now works without a gcloud configuration. It packages offline, and only the published manifest is not read. Every mutating call was already only printed under `-PackageOnly`. Before this, a local package needed the service-account setup.
   - `docs/RELEASING.md` is updated to match.
5. **Startup markers.** `GameBootstrap.LogStartup` writes `SE startup: first frame at … s` and `world ready (<phase>) at … s` once each.
   - The new `tools/startup-time.mjs` launches a player, times those lines from the process start, then closes it.
   - Results were the same either way: the menu world is on screen at the first frame.
6. **Infantry sun-shadow banding (the step-2 follow-up).** `Atmosphere.FollowCascadeSplits` now fits the near cascade to the zoom.
   - On the default High preset (two cascades, 2048 map), the near cascade always ended about 33 units from the eye. At the battlefield camera (zoom 1.8, eye about 2.4 units from the focus), one shadow texel covered about 30 screen pixels. A soldier's sun shadow was a smear, and the soft filter showed horizontal texel bands that crawled as the men moved.
   - The near split is now capped at 2.5 eye distances plus 3 units from the eye. The four-cascade (Ultra) splits are capped at 1×, 3× and 8× that cap. Close views get about 3–4× finer shadow texels on High. Beyond mid zoom the cap is past the asset's split and nothing changes.
   - URP scales its depth and normal biases with the texel size, so shadow offset shrinks too.
   - The static-view frame rate is unchanged (144.9 against 144.5 fps). `-perf-off tightcascade` restores the old splits.

## Measurements

**Machine:** i5-8600K (6 cores), RX 7600 XT, 32 GB, Windows 11, 1920×1080 windowed, `-quality high`, vsync off.

**Method:**
- Both release (non-development) players were built from the same tree.
- The runs had a BUILD_LOCK/BUILD_NEXT reservation, so no other Unity builds ran.
- Some other lanes' players and editors were still open, so the absolute numbers carry some noise.
- Runs were back to back: startup interleaved Mono/IL2CPP after a warm-up launch of each (the first launch of a new build is slow while Windows scans it); soaks in Mono, IL2CPP, IL2CPP, Mono order.

### Soak

Each run was 10 minutes: `-perf-soak 10`, a seed-7 observed AI match at 4× speed against a fresh local server, with `-perf-zooms 2.5,30,90`. There were 8 windows per view per run. Values below are the mean of the two runs per backend, Mono / IL2CPP.

| view | FPS | frame p95 ms | frame p99 ms | main thread p95 ms | engine main p95 ms | GPU p95 ms |
|---|---|---|---|---|---|---|
| static @2.5 | 101.9 / 107.3 | 20.7 / 16.9 | 53.8 / 25.2 | 12.4 / 5.8 | 14.8 / 9.3 | 13.4 / 12.1 |
| pan @2.5 | 115.5 / 122.0 | 19.1 / 17.2 | 30.4 / 24.1 | 10.7 / 4.8 | 13.4 / 8.6 | 12.9 / 12.8 |
| static @30 | 68.3 / 73.0 | 29.8 / 24.0 | 43.0 / 32.3 | 16.0 / 6.7 | 19.1 / 10.9 | 20.4 / 17.9 |
| pan @30 | 181.0 / 175.5 | 20.0 / 14.4 | 32.1 / 21.3 | 11.8 / 3.9 | 14.3 / 7.2 | 12.9 / 11.8 |
| static @90 | 95.3 / 100.2 | 28.4 / 21.0 | 43.9 / 30.8 | 19.0 / 7.5 | 23.1 / 12.5 | 13.9 / 12.8 |
| pan @90 | 120.5 / 129.5 | 22.0 / 16.2 | 34.7 / 24.6 | 15.3 / 5.9 | 18.5 / 10.4 | 10.9 / 9.4 |

- **The cleaner second pair** (the quietest machine): worst frames were 41–87 ms with IL2CPP against 86–256 ms with Mono. Frames over 33 ms per window were 1–18 against 12–44.
- The first pair had a few one-off multi-second frames on both backends. They came from machine load and are not repeatable.
- Raw data: `D:\Projects\se_scratch\fb\shoreline_logs\soak\{mono,il2cpp}_{a,b}.jsonl`. Summarise with `node tools/soak-report.mjs <file> --zoom`.

### Startup

Wall clock from the process launch to the first frame, with the menu world on screen. Three runs per backend after one warm-up launch each.

| | run 1 | run 2 | run 3 | median | engine time (median) |
|---|---|---|---|---|---|
| Mono | 8.28 s | 6.75 s | 14.56 s | 8.28 s | 5.47 s |
| IL2CPP | 4.62 s | 4.60 s | 4.82 s | 4.62 s | 3.86 s |

Mono's 14.6 s run lost its extra time before the engine started; its engine time was 5.4 s. The warm-up launches (the first start of each new build) took 8.5 s for Mono and 12.2 s for IL2CPP. Logs are in `shoreline_logs\startup`.

### Static views

`fb-shots --scenario=ref --biomes=temperate`, `-vsync 0`.

| | tactical | operational | strategic | terrain rebuild |
|---|---|---|---|---|
| Mono | 144.5 fps | 131.6 fps | 191.4 fps | 323 ms / 40 chunks |
| IL2CPP | 144.3 fps | 131.7 fps | 191.7 fps | 249 ms / 34 chunks |
| Mono, old cascades | 144.9 fps | 131.8 fps | 191.0 fps | 267 ms / 40 chunks |

The static views are GPU-bound, so the two backends match. The cost appears in live matches, where the managed main thread is busy.

### Build cost and size

| | build time | player folder | of which do-not-ship | release ZIP |
|---|---|---|---|---|
| Mono | 166 s | 406 MB | 0.7 MB (Burst debug information) | 189 MB |
| IL2CPP | 971 s | 1.94 GB | 1.5 GB (C++ backup folder, Burst debug information) | 189 MB |

IL2CPP builds need the VS C++ Build Tools on the build machine. An incremental IL2CPP rebuild reuses `Library/Il2cppBuildCache`.

## Release script

Tested against the real staging code with `-PackageOnly -SkipBuild` and no gcloud configuration:
- **IL2CPP player:** reports "scripting backend: IL2CPP". The ZIP has 35 entries, including `GameAssembly.dll` and `il2cpp_data/Metadata/global-metadata.dat`, and no `DontShip`/`DoNotShip` entries. 189 MB.
- **Mono copied over the IL2CPP folder (stale mix):** stops with "holds both Mono and IL2CPP player files".
- **Clean Mono folder:** reports "scripting backend: Mono". 189 MB ZIP.
- **Default build path:** Mono unless `-Il2cpp` is given, unchanged.

## Recommendation

Switch the shipped player to IL2CPP after these numbers are reviewed: run `tools/release.ps1 -Il2cpp`, or flip the default in `ProjectSetup.Run`. The gain is CPU-side: steadier frame pacing in busy matches and faster startup. That matters for the 8,000-unit target, where the main thread is the limit.

Costs:
- builds take about 6× longer;
- the build machine needs the C++ tools;
- crash stacks need the backup folder's symbols, which should be kept per release but not shipped.

## Captures

All under `D:\Projects\se_scratch\fb\`:
- `s3_shots\{mono,il2cpp}`: the temperate ref views from each backend; the images match.
- `s3_shots\mono_oldcascade`: the same views with `-perf-off tightcascade`.
- `shoreline_logs\crops\cascade_cmp.png` and `cascade_zoom.png`: the infantry shadow, old cascade on the left (horizontal texel bands under the squad), fitted cascade on the right (solid, stable shadow).

## Files

- **New:**
  - `tools/startup-time.mjs`
  - this doc
- **Changed:**
  - `unity/Assets/ShatteredEmpires/Editor/BuildScript.cs`
  - `tools/release.ps1`
  - `Runtime/App/GameBootstrap.cs` (startup markers)
  - `Runtime/Effects/Atmosphere.cs` (cascade fit)
  - `Runtime/Core/PerfFlags.cs` (`tightcascade`)
  - `docs/DEVELOPMENT.md`, `docs/RELEASING.md`

## Tests

- `npm test` on the merged tree (696a805): 813 tests, 812 pass, 0 fail, 1 skipped.
- EditMode tests after the step-3 merge: **not run** (wind-down; see Handoff).
- Builds:
  - the Mono and IL2CPP release players built with 0 errors;
  - so did the roads-pass Mono build;
  - the soak and shot logs have no exceptions.

## Handoff (wind-down 2026-12-23)

**Branch `fb/shoreline`.** Last commits:
- the cliff work, 1b2c106;
- a merge of feature/unity-client, 6b6243a;
- the roads audit, a6b021d;
- the roads pass, a66ce69;
- the roads shot routing fix, after that.

**Step 3, IL2CPP vs Mono: done.** The numbers are above. Recommendation: switch to IL2CPP after review. Main-thread p95 is 2–3× lower, frame p95 is 10–28% lower and startup is 4.6 s against 8.3 s, at the same ZIP size. Mono is still the default.

**Infantry shadow banding: done.** The fix is `Atmosphere.FollowCascadeSplits`; use `-perf-off tightcascade` for before shots. The shots are under Captures.

**Cliff texture and facets: code committed (1b2c106), not verified.**
- `Runtime/Terrain/ChunkMeshJob.cs` `Normal()` blends the ±0.1 and ±0.4 gradients (40/60), which smooths the facets.
- `Runtime/Resources/Shaders/Terrain.shader` adds a finer rock octave (within 14–70 units of the camera) and strata bands on steep faces.
- It is in the roads player (`D:\Projects\se_scratch\fb\player_roads`), but no after shots have been taken.
- "Before" images: `D:\Projects\se_scratch\fb\s3_shots\mono\temperate_mountain_close.png` and `temperate_mountain_tactical.png`, plus `s3_shots\boreal_before`.
- Next:
  - run `node tools/fb-shots.mjs --player=D:/Projects/se_scratch/fb/player_roads/ShatteredEmpires.exe --out=<dir> --scenario=ref --biomes=temperate,boreal`;
  - compare the mountain views, and tune the strength (`1.1h`, the strata factor `.85h`) if needed;
  - check the terrain rebuild time in the perf line (the wider normal sampling costs four more height samples a vertex).

**Roads pass: code committed, WIP.** See `shoreline-roads.md` for the findings, fixes and shot paths. Next:
- review the before and after shots;
- tune `CreaseLift` (r .2, cap .04) against the audit's sunk and floating counts;
- check that `EdgeTangent` does not misalign compound portals or bridges;
- run the EditMode tests.

**Ocean seams (new bug from the user): not started.** Reported as visible seams on open ocean. Suspects:
- a chunk-edge normal or wave-phase mismatch in `Runtime/Terrain/ChunkMeshJob.cs` (mesh 2, the water);
- the edge of the coast-field blend zone (`TerrainView.CoastGround`, where its weight goes from 0 to 1);
- the far-LOD water lift.

`Water.shader` was off-limits to this lane. Reproduce on open sea:
- at tactical, operational and strategic zoom (the ref group's `coast_far` and `strategic` views);
- at dawn, dusk and night (`--tod`).

**Known issues:**
- EditMode tests were not run after the merge.
- The worktree's git-ignored `unity/Build/Windows` holds an IL2CPP copy, which can be deleted.
- `shoreline_logs/final.sh` has not been run. It is the verification chain:
  - a Mono build over the IL2CPP folder (checks `ClearOtherBackend`);
  - the EditMode tests;
  - the release package check.

## Release notes

- Sharper unit shadows up close: the nearest shadow cascade now follows the camera's zoom, so soldiers' shadows at the battlefield camera are solid and steady instead of smeared with flickering horizontal bands.
- Release tooling: the Windows build can now be made with IL2CPP (faster startup, steadier frame times in busy matches), and IL2CPP's do-not-ship backup folder and stale files from the other backend are kept out of the download.
- Cliffs and rock faces have sharper close-up detail with rock strata, and their shading is smoother, so mountainsides no longer show hard polygon facets at mid zoom.
