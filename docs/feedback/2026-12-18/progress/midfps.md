# Middle-zoom frame rate (fb/midfps, 2026-12-25)

The user: "have another agent make framerate improvements at mid level".

The stress scene is 8 civs × 1000 units (8,000 units) with 4,000 buildings at 1920x1080 on a Radeon RX 7600 XT. At the start, middle zoom (operational, camera 20) ran at about 8–11 FPS, against a target of at least 30. Far was about 41 and close about 25.

**Result:** middle zoom is now about 2.5× faster:
- 11.2 → 27.8 FPS on a quiet machine;
- 8.5 → 23.7 FPS (median of 2 A/B pairs) on the shared, loaded machine.

**30 FPS is not reached.** The rest of the cost is spread out (see "What is left").

Other zooms:
- close: +7 to +35 %;
- tactical (camera 6): 11.4 → 17.9 FPS;
- far: unchanged.

## Profile (what middle zoom spent its time on)

`GameBootstrap` now splits the units phase into update / animate / overlays. `UnitRenderer` times its pass-2 loop by category (`SubNames`: pass1, avoid, prepass, rigsq, simplesq, vehicle, other, emit, icons, glyphs, casualties, upload, merged). The stress harness prints one `SCALE sub <segment>` line per segment.

Middle zoom baseline, old renderer (`-perf-legacy squadtwice,squadslice,vehiclelod,trackjob`):

| | ms per frame |
|---|---|
| frame | 96–130 |
| GPU | 38–41 (45M triangles, 52k unit instances) |
| units phase | 100 |
| detailed vehicles (`AddVehicle`) | **44–56** |
| rigged squads (`AddSquad`) | **20–32** |
| simple squads (main thread) | 2.2 |
| pass 1 | 5 |
| other | 2–3 |

The profile found three problems:

1. **Tank detail drawn too far out.** On High, every vehicle within eye distance 34 was built as its multi-part model: hull, turret, barrel, trim, 7 road wheels each probing the ground, and 2 × 40 track links each with a grouser. That is the whole operational view. Past about 14 a tank is under 15 px long, and the merged LOD 1 mesh (the same hull, tracks and wheels in one mesh, built by the Burst emitter) looks the same.
2. **Squads built twice (a bug from trailer pass 3).** In PassTwo, the `else` that should have kept emitter squads off the main thread covered only the `squadCheer` assignment. So every squad handed to the Burst emitter was also built by `AddSquad`. Its simple figures were drawn twice, and its men were stepped twice a frame.
3. **Distant rigged squads rebuilt every frame.** Squads at eye distance 10–24 (LOD 1/2 meshes, 5–10 px tall men) were rebuilt every frame at full main-thread cost.

## Changes (all client, `unity/Assets/ShatteredEmpires/Runtime`)

Each change has a `-perf-legacy` switch for A/B: `squadtwice`, `squadslice`, `vehiclelod` and `trackjob` (`Core/PerfFlags.cs`).

1. **Squad double build fixed** (`Military/UnitRenderer.cs`, PassTwo). Emitter squads skip `AddSquad`. Simple squads at middle zoom: 2.2 → 0.3 ms.
2. **Detailed vehicle distance** (`ApplyBattleDetail`). The multi-part vehicle distance is now 14 on High (was 34), 12 on Medium (was 22) and 10 on Low (was 14). Ultra is unchanged (infinite). Every combat and tactical view of a vehicle stays inside 14, so combat zoom is unchanged. Middle zoom vehicles: 44–56 → 0 ms, plus 3.6–4.2 ms on the merged path.
3. **Time-sliced builds of distant units** (`Military/UnitRenderer.Slicing.cs`, new). A unit's build can be recorded and then replayed on the next frames, moved by how far the unit has moved:
   - `InstanceBatch.Recorder` notes every `Add`.
   - The Burst emitter's `PushPrim` and the track job's requests are noted too.
   - Replay re-adds them with the translation offset.

   What is sliced:
   - Rigged squads: every frame inside LOD 1 (10 on High), every 2nd frame on LOD 1, every 3rd on LOD 2 (from 18).
   - Detailed vehicles, and merged or stand-in vehicles: every 2nd frame beyond eye distance 8.

   What is never sliced: the body-cam unit, orbit shots, and flamethrower squads (their flame is a per-frame effect).

   Each unit's beat is staggered by slot, so not all units rebuild on the same frame.

   Men keep their identity across the gap (`BeginFigures` `figGap`), and their spring follow is substepped at 0.05 s over the longer step. With `figGap == 1` this is the same code as before. Rigged squads at middle zoom: 20–29 → 9.5–11 ms.
4. **Track links on a Burst job** (`Military/UnitRenderer.Tracks.cs`, new). A close tank's 160 link and grouser instances were half its build cost: a path lookup, two rotations and two matrix builds each, on the main thread.

   `AddVehicle` now queues one request per tank: its point, its rotation, its size and each track's run. A parallel Burst `TrackJob` places the same links, and they go to the plate batch, and its no-shadow far half, in one append each. The instances are the ones the old loop made; the close-zoom crops match.

   Detailed vehicles: close 18.4 → 5.5 ms, tactical 35.8 → 8.5 ms.
5. **Stress harness** (`App/GameBootstrap.Scale.cs`):
   - the `SCALE sub` lines;
   - `-stress-tactical`, a camera 6 hold;
   - `-stress-ab-shots`: after each segment's shot, it switches on the four legacy flags and captures `<segment>_legacy.png` 6 frames later. The two shots are 6 frames apart, not the same frame, so moving units differ a little.

No server, gameplay, day-night or wire changes.

## A/B (median per zoom, ms per frame unless noted)

**Run A, shared machine, loaded** (another lane was building). Build a5, 2 pairs, interleaved B/N/B/N (`runs/e5b1,e5n1,e5b2,e5n2`). B = `-perf-legacy squadtwice,squadslice,vehiclelod,trackjob`.

| zoom | metric | before | after |
|---|---|---|---|
| far | FPS | 33.0 | 32.6 |
| far | frame / GPU | 33.6 / 17.8 | 33.7 / 17.0 |
| far | units phase | 13.2 | 12.4 |
| middle | FPS | **8.5** | **23.7** |
| middle | frame / GPU | 127.9 / 38.1 | 44.6 / 28.5 |
| middle | triangles / instances | 45.7M / 52.5k | 32.7M / 13.6k |
| middle | units phase | 101 | 26.8 |
| middle | rigsq / simplesq / vehicle / merged | 28.7 / 2.2 / 56.2 / 0 | 11.2 / 0.3 / 0 / 3.6 |
| close | FPS | 18.1 | 24.3 |
| close | frame / GPU | 59.4 / 27.0 | 44.9 / 25.9 |
| close | units phase | 39.4 | 26.5 |
| close | rigsq / vehicle | 9.9 / 18.4 | 10.0 / 5.5 |
| tactical | FPS | 11.4 | 17.9 |
| tactical | frame / GPU | 94.7 / 39.0 | 57.8 / 33.8 |
| tactical | units phase | 69.4 | 37.5 |
| tactical | rigsq / vehicle | 21.5 / 35.8 | 18.0 / 8.5 |

**Run B, quieter machine.** Build a3, before track job and merged slicing, 1 pair (`runs/c3b1, c3n1`).

| zoom | FPS before → after | frame | GPU | units phase |
|---|---|---|---|---|
| far | 34.9 → 41.6 | 28.6 → 24.0 | 15.5 → 16.1 | 11.6 → 9.8 |
| middle | **11.2 → 27.8** | 89.4 → 36.0 | 40.5 → 24.1 | 71.2 → 22.7 |
| close | 23.0 → 26.1 | 43.5 → 38.4 | 26.5 → 24.1 | 28.5 → 23.9 |

Far zoom does not reach any changed code; its swings are machine load (pass 1 and city move with it).

## Screenshots

Shots in `D:\Projects\se_scratch\fb\midfps_shots\`:
- `before\` holds the `_legacy` shots;
- `after\` holds the normal shots;
- both were taken in one run (`runs\e5shots`), with the same camera;
- each folder has far, middle, close and tactical.

What the shots show:
- At close and tactical zoom, the tanks, track links, men and kit match.
- Crops of one tank show the same links and grousers.
- At middle zoom the far tanks are the merged mesh in both, at 10–15 px.

## What is left (why middle zoom is not at 30)

At middle zoom after the change (quiet: 36 ms; loaded: 44 ms):
- **Main thread:** units 23–27 ms. Of that, rigged squads take 9.5–11 ms, pass 1 5 ms, merged 3.6 ms and other 2 ms. City takes 6–9 ms.
- **GPU:** 24–28 ms with 30–33M triangles, close to the 33 ms budget itself.

Next steps:
- A Burst path for the rigged squads (clip sampling and figure placement in a job). This is the biggest single item, and it would also help combat zoom.
- Handing squads in the 18–24 band to the simple-figure emitter. Rejected for now: it shows 4 figures in place of 12 men at 5 px, a density change you can see at middle zoom.
- Finding where the GPU time goes at middle zoom (tree, men and shadow triangles).

Render scale or dynamic resolution was not used.

## Release notes

- Middle (operational) zoom on huge battles runs about 2.5× faster: tanks far from the camera use their one-mesh model sooner, and distant soldiers are re-posed every second or third frame.
- Fixed squads seen at mid and far zoom being built twice each frame, which drew their figures twice and cost frame rate on big battles.
- Tank tracks are now placed on worker threads, so close and tactical views of tank battles run noticeably smoother.
