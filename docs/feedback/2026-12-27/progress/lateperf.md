# Late-game performance lane (fb/lateperf)

Source: match 96d292 (0.17.0, 1 human vs 3 AI, map 152, 81 min, Ultra 1920x1080, i5-8600K + RX 7600 XT): FPS 105 -> ~19,
CPU/GPU/triangles roughly x3 with visible units flat, hitches up to 1007 ms. Plus the user report "Ultra body cam is dark/black".

## Diagnosis (soak harness `-perf-soak 19 -perf-speed 4 -perf-window 15`, new `-perf-probe` GPU category probe)

- Warzone trench works: `TrenchRenderer.Build` re-hashed a 7x7 hex ground box for every trench node on every geometry
  revision (every crater), and `Pump` always built one node and joined one group a frame even when a node cost 5-67 ms.
  Baseline late game: warzone phase 14-19 ms a frame on average.
- City: base recomposes ran long unsliced steps (sliceMax = baseStage[2] = 50-290 ms in most baseline windows).
- GPU (probe at 29 game min, 27.8 M tris): no units -10 M tris, no terrain/trees -10 M, no city -4 M, no warzone -4 M,
  no sun shadow -21 M. The units' share grew from ~1 M to ~10 M tris over the match (up to 3000 bodies, each drawn into
  every shadow cascade). Terrain + trees and the 4-cascade 4096 sun shadow are the largest GPU cost from the first minute.
- Ultra body cam: bisected with perf-off switches; only `-perf-off shroudfull` fixed it. The Ultra-only full-resolution
  shroud draw (plain `Graphics.RenderMesh` of pass 0) turned the body-cam view almost black; the render graph pass used below
  Ultra was correct.

## Fixes (commits on fb/lateperf)

- `WorldModel.GeometryStamp` / `GeometryChangedSince`: per hex, the geometry revision that changed it.
- `TrenchRenderer`: node key = record/neighbour part + cached ground hash, dropped only within three hexes of a stamped hex
  (and on road layout or epoch changes); pump overruns repaid from later frames (`-perf-legacy trenchpump` restores).
- `CityRenderer.BaseGround/BasePresentation/Slicing`: hardstand and its discs are resumable steps; junction discs yield.
- `UnitRenderer.Casualties/CloseSoldier`: settled bodies go to the no-shadow half (`-perf-legacy bodyshadows` restores).
- `Shroud`: Ultra runs the render graph pass at full resolution; the plain draw is only a fallback.
- Diagnostics: `-perf-probe`, works counters and part timers, frames over 50/100 ms, `-perf-off shafts,shroudfull,softhigh`.

## A/B (same seed, observed 4-AI soak, Ultra 1920x1080; shared machine: the user's own game was running on the same GPU)

base2 = 24985541 + frame counters only; after2 = fb/lateperf. Early = game 0-12 min, late = game 35 min to match end.

| | base early | after early | base late | after late |
|---|---|---|---|---|
| FPS (static / pan) | 16.1 / 26.9 | 19.7 / 32.6 | 10.2 / 16.7 | 9.3 / 17.8 |
| main thread ms (all) | 6.4 | 5.4 | 29.6 | 23.7 |
| warzone phase ms avg (all) | 0.28 | 0.02 | 14.4 | 4.0 |
| GPU ms (all) | 45.3 | 37.9 | 63.1 | 65.6 |
| draws / tris M (all) | 509 / 11.3 | 509 / 11.0 | 1056 / 23.0 | 924 / 21.3 |
| frames >50 / >100 ms per 10 min | 6298 / 75 | 4590 / 7 | 5654 / 2173 | 5288 / 2137 |

Late game is GPU-bound in this setup (GPU contended), so the CPU savings do not show as FPS; see the lane report.

## Release notes

- Late-game smoothness: trench works no longer re-check every trench on the map each time a shell lands, and rebuilding them under heavy shelling is spread over frames, cutting the trench cost late in long matches by about three quarters.
- Fewer hitches when a base's compound is redrawn: its paved yard is now drawn a little at a time.
- Long battles: fallen soldiers lying on the field no longer cast shadows (theirs lay hidden under them), so piles of casualties stop adding shadow work.
- Fixed the body cam turning almost black on the Ultra preset.
