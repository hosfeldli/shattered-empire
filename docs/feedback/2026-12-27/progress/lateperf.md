# Late-game performance lane (fb/lateperf)

Source: match 96d292 (0.17.0, 1 human vs 3 AI, map 152, 81 min, Ultra 1920x1080, i5-8600K + RX 7600 XT): FPS 105 -> ~19,
CPU/GPU/triangles roughly x3 with visible units flat, hitches up to 1007 ms. Plus the user report "Ultra body cam is dark/black".

## Diagnosis (soak harness, `-perf-soak 21 -perf-speed 4 -perf-window 15`, new `-perf-probe` GPU category probe)

- Warzone trench works: `TrenchRenderer.Build` re-keyed every trench node on every geometry revision (every crater), each
  key hashing a 7x7 hex box of heights, impacts and trench geometry. Late game: 7 -> 20 ms per frame on average, single
  frames 100-400 ms (the 406 ms warzone minute in the telemetry).
- City: a base recompose's hardstand (three draped discs, ~1500 ground strips) ran as one unsliced step: 50-190 ms frames
  all match long (sliceMax = baseStage[2] in every window).
- GPU/render: probe late game (27.8 M tris): no units -10 M tris, no terrain -10 M, no city -4 M, no warzone -4 M, no sun
  shadow -21 M. The units' share grew from ~1 M to ~10 M tris while live units barely grew: up to 3000 bodies kept, each
  drawn again into every shadow cascade.
- Ultra body cam: bisected with perf-off switches; only `-perf-off shroudfull` fixed it. The Ultra-only full-resolution
  shroud draw (plain `Graphics.RenderMesh` of pass 0) darkened the body-cam view; the render graph pass used below Ultra
  was correct.

## Fixes (commits on fb/lateperf)

- `WorldModel.GeometryStamp` / `GeometryChangedSince`: per hex, the geometry revision that changed it.
- `TrenchRenderer`: node key split into the record/neighbour part (cheap, every build) and a cached ground hash dropped
  only within three hexes of a stamped hex (and on road layout or epoch changes).
- `CityRenderer.BaseGround/BasePresentation/Slicing`: hardstand and its discs are resumable steps; junction discs yield.
- `UnitRenderer.Casualties/CloseSoldier`: settled bodies go to the no-shadow half (`-perf-legacy bodyshadows` restores).
- `Shroud`: Ultra runs the render graph pass at full resolution; the plain draw is only a fallback.
- Diagnostics: `-perf-probe`, works counters in the soak JSON, `-perf-off shafts,shroudfull,softhigh`.

## Release notes

- Late-game smoothness: trench works no longer re-check every trench on the map each time a shell lands, removing the frame drops and long hitches that built up over long matches with many craters and trenches.
- Fixed hitches of up to a fifth of a second whenever a base's compound was redrawn; its paved yard is now drawn a little at a time.
- Long battles stay faster: fallen soldiers lying on the field no longer cast shadows (theirs lay hidden under them), which had multiplied the shadow work as casualties piled up.
- Fixed the body cam turning almost black on the Ultra preset.
