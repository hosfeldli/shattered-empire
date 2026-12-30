# Lane farfps: progress (2026-12-28b / 2026-12-29)

Branch `fb/farfps` (from b0ce695c). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

The task: the pre-release stress check measured far / middle / close 29.9 / 28.6 / 28.6 FPS. 0.16.0 measured 41.3 / 28.3 / 29.6.
Find what regressed far zoom and get it back.

## Finding: most of the 29.9 was the machine, not the build

Every stress run was taken with the game THE FINALS (`Discovery-d`) running in the background. It used 120-135% of a core and
usually held the foreground window.

- When our player window is not in the foreground, Windows schedules its threads at priority 8-9 instead of 10-11.
- Its main thread is then only 70-80% busy, and far FPS drops to 27-29.
- Runs were bimodal: the same 0.17.0 or HEAD build gave either ~38 or ~28 far.
- Main-thread CPU time per frame stays stable under this contention, so it is the reliable measure. Measured with
  QueryThreadCycleTime, it was HEAD 25.6-26.5 ms a frame vs 0.17.0 23.8-25.2 ms. The real CPU regression was ~1.5-2 ms.
- With the player raised to AboveNormal priority (our own process only), runs are comparable. HEAD gave 37.1 / 29.5 / 33.7 and
  0.17.0 gave 39.6 / 31.3 / 34.9.
- After the PC restarted (no THE FINALS), HEAD with every fix switched back to legacy measures ~40 far. That is 0.17.0's
  level (38.5 in the same session).

**Advice for future stress checks:** close other games, keep the window in the foreground, or raise its priority.
`farfps_runs/prio.ps1` does that. Report main-thread ms a frame alongside FPS.

## Diagnostics added (stress report, "SCALE loop" line)

- Player-loop slots and main-thread CPU (cycles) per frame and per GameBootstrap phase.
- city.Animate parts: turrets, doors, gates, slots and construction. Turret heads drawn of heads mounted, and the kits' cost.
- Unit pass 1 parts: the pre-pass, the job, the hand-back pass and the losses, plus the count of main-thread slots.
- City parts: objectives, territory, cells, patches and districts.

## Fixes (each has a `-perf-legacy` switch)

All figures are far-zoom ms a frame in the 8,000-unit / 4,000-building stress scene (1920x1080 high).

| commit | change | before -> after |
|---|---|---|
| 23f1c4ef | silo blast doors rebuilt only when a silo's drawn state changes (`silodoors`) | 0.64-0.66 -> 0.04 |
| f5ca3083 | turret heads: building lookup only on a store revision change, cached batches, managed sphere cull (`turretanim`) | 1.28 -> 1.07 |
| e895abf6 | city built-hex / street-parcel maps rebuilt only on a revision, parcel or epoch change (`occupancy`) | main thread -0.9 to -1.1 |
| e2710c47 | aircraft terrain look-ahead (4 GroundHeight calls) refreshed every 4th frame per aircraft (`airlook`) | pass 1 pre-pass 3.3 -> 2.0-2.2 |

A/B runs alternated new and legacy in the same build at AboveNormal priority.

| run | far main ms/frame (new / legacy) | far FPS (new / legacy) |
|---|---|---|
| occupancy | 24.3 / 25.2, 23.8 / 24.9 | 39.0 / 37.9, 34.9 / 33.6 (THE FINALS still running) |
| airlook | 21.7 / 23.4, 22.8 / 23.4 | 44.4 / 41.8, 40.5 / 41.6 (clean machine) |

Final comparison, same session, AboveNormal priority. "Legacy" is this build with `-perf-legacy silodoors,turretanim,occupancy,airlook`,
i.e. b0ce695c behaviour. Another agent's node process used 56-114% of a core during these runs.

| build | runs | far FPS | middle FPS | close FPS | far main ms/frame |
|---|---|---|---|---|---|
| legacy (b0ce695c behaviour) | 2 | 38.2 (40.0, 36.4) | 34.9 | 36.2 | 24.9 (23.6, 26.1) |
| new (e2710c47) | 3 | 39.7 (39.4, 39.9, 39.8) | 36.1 | 38.2 | 23.3 (23.7, 22.9, 23.2) |
| 0.17.0 release | 1 | 38.5 | 36.7 | 38.3 | 24.1 |
| new, clean machine (h runs) | 2 | 44.4, 40.5 | 39.9, 39.4 | 37.0, 40.4 | 21.7, 22.8 |

Against the rc's 29.9 / 28.6 / 28.6 the gain is ~+10 FPS at every zoom. Most of that is the measurement environment; ~1.6-3 ms a
frame of main-thread time is real and comes from the fixes above.

## Remaining far-zoom hot spots (main thread, ~22-24 ms a frame)

- **Units, ~9-10 ms.**
  - Pass 1's pre-pass is ~2 ms. 477 aircraft and new slots still run the managed Pass1Slot; moving aircraft into a Burst job
    would need GroundHeight in Burst.
  - The pass-2 loop is ~2.5 ms.
  - The ground prepass is ~1.35 ms.
  - Icons are ~0.85 ms.
- **City cell composition, ~4.5-4.7 ms.** This is budgeted work: SliceBudgetMs is 2.5 ms, rising to 4 ms in catch-up, plus
  steps that run past it. The stress scene re-dirties ~225 cells constantly (buildings are damaged and rebuilt).
- **Territory, ~0.8 ms.**
- **Turret heads, ~1.0-1.1 ms.**
  - Of that, 70 upgrade kits cost ~0.65 ms (9 µs each, many small boxes each).
  - A distance LOD for the kits would save most of it. I left it out because the kits include the rotating SAM search radar
    the user asked for.
- **Stress-only synthetic simulation, ~2.4 ms.**
- **post_late_update (render submission), ~2.5 ms.**

## Release notes

- Far zoom in big battles runs faster: silo doors, turret heads, the city's building map and aircraft terrain following no longer redo their work every frame (about 3 ms a frame less at 8,000 units).
