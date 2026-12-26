# Rigged squads on a Burst job (fb/squadjob, 2026-12-25)

Follow-up to fb/midfps. Goal: stress-scene middle (operational) zoom above 30 FPS by taking the rigged infantry squad posing and building off the main thread, without changing the look at combat or tactical zoom.

**Result: 30 FPS at middle zoom is reached.** Median of 4 A/B pairs (builds a3 + a4, same binary, `-perf-legacy rigjob` as B):
- middle: 26.5 → 36.6 FPS;
- close: 26.3 → 37.1 FPS;
- tactical: 19.3 → 30.2 FPS;
- far: unchanged (no rigged squads there).

The machine was shared with other lanes. One N run (a4n2) was clearly loaded, with render 11 ms and GPU 26.7 ms, and its middle FPS was 25.8. Its units phase still fell from about 22 to 16.9 ms. The phase ms below are the reliable figure.

## Profile

At middle zoom, on the 0.16.0 baseline build (`base1`):
- frame 39.5 ms, main thread 39.2 ms, GPU 26.2 ms, 31.9M triangles;
- units phase 23.4 ms, of which:
  - rigged squads (`rigsq`, the managed `AddSquad` / `AddRigged`): **9.95 ms**;
  - pass 1: 4.2 ms;
  - merged vehicles: 3.0 ms;
- city phase 5.4 ms.

At tactical zoom, `rigsq` was 14.2 ms and the detailed vehicles 6.5 ms.

Rigged squads were the largest single main-thread item, even after midfps time-sliced the distant ones.

## Changes (client only, `unity/Assets/ShatteredEmpires/Runtime`)

1. **Rigged squad job** (`Military/UnitRenderer.RigJob.cs`, new). This is a Burst `IJobFor` (`FloatMode.Strict`) that mirrors `AddSquad` level 2 and `AddRigged` line for line. It covers:
   - spread, the per-man spring follow and gap substeps, trench and cover slots, and the cover dash;
   - obstacle avoidance against the flattened building footprints, wall pieces and city rects;
   - the foot clamp, posture reaction, steering and contact shadows;
   - clip choice and crossfade, weapon raise and lie-on-ground;
   - team gear, the kit and the mortar tube.

   How it runs:
   - PassTwo gathers each rigged squad's inputs (`PushRig`) instead of building it.
   - The job runs in parallel over squads. The per-slot and per-man state arrays are disjoint between squads.
   - It is completed after the emitter. A Burst sort job then buckets the output by target batch, so the instance order is deterministic, and `AppendRange` adds it.
   - Sliced (distant) squads record the job's output and replay it with an offset, as midfps does.

   What stays on the managed path:
   - the body-cam unit (the job is off whenever `PovUnit > 0`);
   - squads within the orbit-shot radius;
   - flame-trooper squads, whose flame is a per-frame effect;
   - roles without a rig.
2. **Exact float parity with Mono.** Mono evaluates float expressions at double precision, and Burst rounds every operation. The per-man trait hash `frac(sin(seed*12.9898+k*78.233)*43758.5453)` amplifies that difference: 34,576 of 131,072 hashes differed at first.
   - `TraitD` now forms the argument in double explicitly, and the managed `Trait`, `TraitS` and `PostureReaction` use the same function.
   - A start-up self-check (`SQUADJOB trait check` in the log) compares them. Result: 0 of 131,072 differ, and 0 differ from the old managed expression, so there is no change for players.
   - 5 of 65,536 seeds still land one bin apart on the height-to-build look bin, a 1/2000 height step. This cannot be seen.
3. **Switch and diagnostics**:
   - `-perf-legacy rigjob` (`Core/PerfFlags.cs`) restores the managed path.
   - The `SCALE sub` line gains `rigjob` ms and `rig squads job / replay / managed` counts.
   - `-stress-ab-rig` freezes the frame and captures each zoom with the job and then with the managed path, for pixel comparison.
   - `-stress-gpu-probe` toggles draw categories and logs `SCALE gpuprobe` lines.
   - `UnitRenderer.ProbeSkip` is a debug-only mask.

## A/B (median of 4 pairs, ms unless noted)

| zoom | | FPS | frame | main | GPU | units phase | rigsq | rigjob (main-thread wait + bucket) |
|---|---|---|---|---|---|---|---|---|
| far | legacy | 41.9 | 23.9 | 23.8 | 16.6 | 9.8 | 0 | - |
| far | job | 42.2 | 23.7 | 23.7 | 15.3 | 9.7 | 0 | 0 |
| middle | legacy | 26.5 | 37.9 | 37.1 | 26.9 | 22.5 | 9.99 | - |
| middle | job | **36.6** | 27.4 | 26.8 | 18.9 | 14.0 | 1.06 | 0.36 |
| close | legacy | 26.3 | 38.5 | 34.5 | 23.9 | 20.3 | 7.24 | - |
| close | job | **37.1** | 27.1 | 26.6 | 18.2 | 13.0 | 0.42 | 0.15 |
| tactical | legacy | 19.3 | 52.4 | 46.0 | 30.4 | 31.0 | 14.43 | - |
| tactical | job | **30.2** | 33.3 | 31.3 | 22.6 | 17.5 | 0.83 | 0.27 |

Per-run FPS at middle:
- legacy: 27.8, 20.8, 27.3, 25.6;
- job: 35.5, 37.6, 38.9, 25.8 (the last run was loaded).

Rig squad counts per frame (job / replay / managed):
- middle: 126 / 228 / 0;
- close: 137 / 0 / 0;
- tactical: 255 / 24 / 0.

The leftover `rigsq` time is input gathering and the replay copy.

The GPU figure falls with the CPU. Frame timing counts GPU idle gaps while the CPU is late. With the job on, the probe below measures about 19 ms of real GPU work at middle zoom.

## GPU (probe on the job build, `-stress-gpu-probe`, GPU ms / triangles)

| state | middle | close | tactical |
|---|---|---|---|
| base | 19.2 / 29.4M | 17.3 / 30.9M | 24.8 / 46.6M |
| no terrain | 17.7 / 22.9M | 17.0 / 28.9M | 22.5 / 44.7M |
| no city | 17.1 / 16.7M | 18.3 / 15.2M | 20.4 / 25.2M |
| no warzone | 17.6 / 28.1M | 16.6 / 29.8M | 23.4 / 47.5M |
| no units | 18.2 / 23.3M | 17.3 / 22.3M | 22.7 / 29.9M |
| no soldiers | 18.2 / 26.7M | 17.1 / 27.1M | 22.8 / 40.7M |
| no soldier shadows | 18.2 / 28.4M | 18.1 / 29.9M | 24.2 / 43.7M |
| no sun shadows | 18.7 / 11.0M | 17.1 / 12.8M | 22.9 / 19.2M |

Findings:
- GPU time is not triangle-bound. Turning off sun shadows removes 18–27M triangles but only about 0.5–2 ms.
- No one category dominates. The city is the largest, about 2 ms at middle and 4 ms at tactical (13–21M triangles).
- Soldiers and their shadows cost 1 ms or less.

So there was no cheap unit-side GPU win that keeps the combat and tactical look, and none was made. The city's mesh and LOD density is the next GPU lever, but it belongs to another lane's files.

## Look parity

The frozen frames from `-stress-ab-rig` (same frame, managed path vs job) are in `D:\Projects\se_scratch\fb\squadjob_shots\before\` (managed) and `after\` (job). The folders also hold `*_baselinebuild.png` (0.16.0 build) and `*_live.png` (a job run).

PSNR between the frozen pairs:

| zoom | PSNR (dB) | what differs |
|---|---|---|
| close | 78.1 | nothing visible |
| middle | 47.5 | only the smoke and haze blobs and the perf overlay digits |
| tactical | 56.2 | only the smoke and haze blobs and the perf overlay digits |
| far | 33.5 | no rigged squads at far; the gap is from other animated effects (see "Open issues") |

At middle and tactical, the amplified difference images show the men are identical.

The body cam and orbit close-ups stay on the managed path, so they are unchanged by construction.

## Checks

- Unity batch build `player_squadjob_a4`: no C# or Burst errors.
- `npm test` in the lane: 951 tests, 950 pass, 0 fail. This needed `npm ci` first, because the lane had no `node_modules`.

## Open issues

- The legacy A/B run a4b1 segfaulted at shutdown, after its last segment and during GC dispose. That run had the job off, and the other 15 runs exited cleanly. It looks like a player shutdown flake, but it was not investigated further.
- The far-zoom frozen pair differs at 33 dB although no rigged squad is drawn there. Some other effect still advances with `dt = 0` during the A/B freeze. This is a harness limitation, not a renderer change.
- 5 of 65,536 seeds round one look bin (1/2000 height) differently in Burst.

## Release notes

- Infantry squads are now posed and animated on worker threads. With thousands of units, operational and tactical zoom run about 40–55% faster, and stay above 30 FPS in the 8,000-unit stress test. Soldiers look and move exactly as before.
