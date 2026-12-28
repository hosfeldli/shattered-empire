# fb/lateperf2: late-game performance, second lane

Base: main 2eb2410f. Goal: late game in long matches at Ultra on the target PC (i5-8600K / RX 7600 XT) at 30 FPS or
better, no 0.5-1 s freezes, no visible quality loss.

## Diagnostics (c5538c42, 1b866af4, 4486b989, d441f239, 9269651f)

- Soak windows record per-phase managed allocations and collections, soldier batch paths, road query cost and drawn
  bodies; frames of 100 ms or more write a "hitch" line (phases with ms / allocations / collections, snapshot apply
  parts, compose slice and longest step, city parts, unit sub-phases, the slowest single piece of city work, frame
  timings), up to 1500 a run.
- Probe states 10-15: no bodies, and no shadows from terrain, trees, cities, warzone or units.

## Findings (base build, observer seed 7, Ultra 1920x1080; the PC was shared with 1-3 other game clients and Unity
builds the whole time: CPU 97-100 %, other processes 51-62 % of the GPU)

- Late probes (42-60 game min): 31-38M triangles; the sun's shadows are 22-29M of them. Warzone shadows 6-9.5M while
  the warzone's view pass is under 1M: its batches have map-wide bounds and, below 256 instances, took the CPU path,
  so every instance on the map went into all four cascades. Soldiers under 256 per batch were drawn at LOD 0
  (4434 triangles) in every pass.
- Road distance queries: up to 8000 calls and 650 ms per 15 s window with only 20 bases: each call ran the ring
  approach and redundant entrance tests, which scanned every objective.
- Freezes: single compose steps of 100-240 ms in base presentation (28-34 a match) and single building composes of
  80-300 ms in patch builds for base facilities (power plant, advanced lab, depot, barracks, motor works, heavy weapons,
  airfield: each type 2-3 times a match). Loading the staged models ahead did not remove the latter (tried, reverted).
- Units-phase spikes of 90-215 ms early in a match fall outside UnitRenderer's own sub-phases (likely first-use model
  loads); managed allocation late game 200-350 KB a frame, about half of it outside the measured phases (network /
  snapshot decode / HUD).

## Fixes

- 26fcac2f Road queries test a base's compound lanes only near that base (RoadCurve.cs; `-perf-legacy roadlanes`).
- 4be553f3 Ring approaches and redundant entrances cached per base layout (CityRenderer.Rings.cs, .cs, .Action.cs).
  Road query cost 144 -> 78 us a call (base2 vs after1, 20+ game min).
- dc301a93 Soldier batches take the GPU LOD path from 8 instances (InstanceBatch.cs, UnitRenderer.cs; `soldierlod`).
- 0e7201da Map-wide compute-culled batches take the GPU path from 16 instances (InstanceBatch.cs; `shadows2`).
- Triangles drawn, mid game (12-35 min): 15.4 / 14.2M (base) -> 11.2 / 10.8M (after); late: 20.7 / 13.8M -> 14.4 / 11.1M.

## Release notes

- Late-game battles draw far fewer shadow triangles: wreckage, trench details and rubble across the map no longer all go into every shadow cascade.
- Small groups of soldiers now use their simpler distant models instead of the full close-up model in every pass.
- Bases with many compound roads no longer slow down road and trench building in long matches.
