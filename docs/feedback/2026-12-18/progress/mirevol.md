# mirevol: the Mire as a heap of bodies, and the Worm as the swarm (2026-12-20)

User feedback: "The mire needs the be volumetric when dense, growing vertically in dense spots with more creatures
clambering over each other, they look very relaxes and the worm looks way too simple they need to be a flowing worm
mass". Then: "It looks too liquidy". The shots2 review (`shots2.md`) listed five defects:
- orange fleck squares and a web of ember lines on a flat slick;
- sparse orange beetles;
- the Worm splitting into discs on steep rises;
- olive grey spires and a white blotch;
- no contact detail.

Branch `fb/mirevol`. Commits:
- `c643e42`: first pass;
- `1859f3a`: merge of the shots2 staging;
- `8ddec89`: tuning, performance, Worm and spire fixes;
- the commit that adds this file.

The server was not touched.

## What changed

**The heap (`MireHeap.hlsl`, new; `MireHeap.cs`, new and Burst-safe; `MireSlick.shader`; `MireSurface.cs`)**
- The height comes from each hex's creature count and the server's pile (`HexHeap`), blended across the hex lattice.
  - Thin edges stay low.
  - One layer is about 4 m.
  - Dense cores reach 7-14 m, broken into lumps, mounds and towers by noise of about 15 m.
  - A heave term churns faster and deeper where the heap is denser.
- C# has an exact copy of the height maths, so creatures can stand on the surface the shader draws (`MireBodies.HeapTop`).
- The surface is a carpet of bodies with no liquid shading:
  - two layers of crawling chitin shells;
  - each shell has its own size and build, banded plates, a split down the wing cases, a neck groove and three pairs of
    stepping legs;
  - they move in jerky fits and starts, and the motion is faster where the heap is denser;
  - they sink and recycle at the ends of their crawl;
  - between them are matte near-black crevices;
  - the only gloss is a dull sheen on the shell tops; ember eyes are the only light.
- Removed: the fleck squares, the ripples, the sky sheen and the wavy seam web.
  - A smoulder is left only in the deepest compressed crevices, at 7% of the first pass.
- Cost controls:
  - the carpet is skipped where a body would be a few pixels across;
  - the second layer is drawn only up close;
  - the heap normal uses 3 height samples instead of 5, and only in the lit pass (the depth and shadow passes use up);
  - chunk grids are 81² vertices, up from 65 before this work (97 in the first pass).

**The creatures (`MireBodies.cs`, `MireCreature.shader`)**
- Dense hexes draw up to 192 bodies, stacked in 1-6 layers over the heap top. They take roles:
  - climbers, facing uphill;
  - spillers, sliding and tumbling downhill;
  - writhers on their backs on the top layer;
  - shovers.
- Pitch and roll follow the slope. Bodies jerk at 5-11 Hz and hop over their neighbours.
- Agitation, which rises with density, adds a travelling S-bend writhe, a shudder and twitches of yaw, pitch and roll.
  The impostors jitter and hop.
- Ember: only the model's hottest crack cores glow, at about a third of the old strength, and the cracks' orange paint
  is darkened.
  - Far creatures, which are drawn larger to stay readable, glow less.
  - The result is dark chitin with ember eyes and seams, not orange beetles or orange speckle.

**The Worm (`MireWorms.cs`, `MireWorm.shader`)**
- The hide is a lumpy mass of bodies that streams from tail to head: the same carpet as the heap, in coordinates that
  flow toward the maw. It is matte. The seam glow is now only a faint smoulder deep in the crevices.
- Over 400 creatures cling all over it in layers, carried from tail to head and swirling round it.
  - They fade in and out at the ends.
  - They fall off: 7 a second in the arc, 3 otherwise.
- Gather: the swarm spirals in over the heap and climbs the foot of the column, which now rises from the heap's top
  rather than the ground under it.
- Mound: the humps now heave up through the heap's top (before, they were hidden under the mass), with bodies boiling
  over them.
- The maw's lip is a ring of 40 bodies spilling into the throat and climbing back out.
- Disc gaps: each segment now spans the distance to its neighbours, so a steep rise no longer splits it into stacked
  discs.

**Spires (`MireWorm.shader`)**
- The spire model paints its tar into the vertex colour at about .04, and the shader read that as "tooth" everywhere.
  That is what turned spires olive grey.
- Teeth are now marked only by g = 0 exactly. Spires use the dark chitin hide with a crusty mottle at distance, and their
  seams are toned down.

**Bench and captures (`GameBootstrap.HordeBench.cs`, `GameBootstrap.FeedbackShots.cs`, `tools/fb-shots.mjs`)**
- New HordeBench scenes:
  - `mire-heap`: lumpy cores up to 900 creatures a hex, a ragged base and a thin fringe;
  - `mire-worm`: a cycling Worm through gather, arc, under and back.
- New capture group `benchmire`, separate from the shots2 `mire*` groups. Run it with
  `node tools/fb-shots.mjs --player=<exe> --only=benchmire`.
  - It logs `FB-SHOTS perf <scene>` for heap 20k, flow 100k and Worm + heap.

## Performance

Measured with the `benchmire` capture at 1920x1080 on high quality, before and after, back to back in the same quiet
window (other agents' Unity builds made earlier runs vary by ±5 ms, so these pairs are the fair comparison). Display
vsync is 144 Hz, so GPU ms is the meaningful number.

| Scene | Before: GPU ms | Before: Mire CPU ms | After: GPU ms | After: Mire CPU ms | Bodies drawn (before → after) |
|---|---|---|---|---|---|
| heap 20k, battle zoom | 6.38 | 0.11 | 7.99 | 0.51 | 1138 → 3207 |
| heap 20k, operational zoom | 7.56 | 0.19 | 9.16 | 0.65 | 2365 → 4576 |
| flow 100k, operational zoom | 8.83 | 0.30 | 9.95 | 0.80 | 3554 → 4168 |
| flow 100k, battle zoom | 7.20 | 0.20 | 8.13 | 0.38 | 684 → 336 |
| Worm + heap 20k | 7.40 | 0.12 | 8.72 | 1.15 | 508 → 1750 |

- The cost is +0.9 to +1.6 ms GPU and up to +1 ms Mire CPU. Every scene stays at or below 10 ms GPU, well inside the
  33 ms (30 fps) frame.
- The first pass had cost +6 ms at operational zoom. The cost controls above brought it back down.
- Not measured: the Mire on top of the full 8,000-unit, 4,000-building, 8-player load scene.

## Overlap with the user's uncommitted edits

None. The user's diff touches `Runtime/Horde/HordeRenderer.cs`, `HordeRenderer.Packs.cs` and
`Runtime/Resources/Shaders/HordeLit.shader`, and this lane edits none of them.
- The Mire draws through its own files: `MireBodies`, `MireSurface`, `MireWorms`, `MireSpires`, and the shaders `SE/Mire*`
  and `MireHeap.hlsl`.
- The Mire still uses the shared `HordeBatch` and `HordeInstance` (64 B) unchanged.
- `GameBootstrap.Horde.cs` changed only in the Mire present order (worms before bodies) and the bench draw.

## Screenshots

Before:
- `D:/Projects/se_scratch/shots/mirevol/before/mire_heap_side.png`: a flat blue-grey slick with orange squares and sparse
  orange beetles.
- `D:/Projects/se_scratch/shots/mirevol/before/worm_arc_close_0.png`: the Worm as a ringed tube.
- `D:/Projects/se_scratch/shots/shots2/best/2b_spore_spire_and_worm_maw.png`: an olive spire, and the maw splitting into discs.

After:
- `D:/Projects/se_scratch/shots/mirevol/final/mire_heap_side.png`: low view, mounds of stacked dark bodies with
  creatures clambering over them.
- `D:/Projects/se_scratch/shots/mirevol/final/mire_heap_close_0.png`: battle zoom, a dense carpet of shells, legs and
  ember eyes.
- `D:/Projects/se_scratch/shots/mirevol/final/mire_heap_op.png`: operational zoom, a dark crusty mass with no orange
  speckle.
- `D:/Projects/se_scratch/shots/mirevol/final/worm_arc_close_0.png`: the Worm rising as a column of bodies.
- `D:/Projects/se_scratch/shots/mirevol/a5_fbmire/mire_worm_erupt_1_1.png`: a Worm eruption in the shots2 staging, a
  column of bodies.
- `D:/Projects/se_scratch/shots/mirevol/a5_fbmire/mire_spire_0.png`: the spire in black chitin with ember seams.

## Open issues

- Contact detail at buildings and trees: addressed in the mirepile round below.
- The white blotch by the outposts (shots2 `4a`) did not appear in any of these captures, so it is not confirmed fixed.
- The maw still has a dark ring rim under its lip of bodies. The spire seams were addressed in the mirepile round below.
- In the operational wide shots of the shots2 `fbmire` staging, the tide is sometimes not on screen at capture time.
  This is a timing problem in the staging, not a rendering one.

## Round 2: mirepile, the Mire piles against trees, buildings and walls (2026-12-20)

The user asked: "make the mire pile around trees and buildings and walls".

### What changed

- **One obstacle field, shared by the shader and the CPU.** `Runtime/Horde/MireObstacles.cs` is new.
  - It is a 512² signed-distance field of 1.5 m cells, about 770 m across, centred on the camera focus.
  - Each cell holds the distance to the nearest obstacle (negative inside one) and that obstacle's height.
  - A Burst job builds it: the obstacles are rasterised, then the distances spread outward from them and inward from
    the free ground.
  - It is uploaded as an RGFloat texture, `_MireObst`, with `_MireObstRect` describing its window.
  - It is rebuilt only when the drawn city's signature or the terrain's tree version changes (at most once a second),
    or when the focus moves 20 % of the window (at most four builds a second).
  - SE/MireSlick (`MireHeap.hlsl` MireObstSample/MireBank) and `MireHeap.cs` (Sample/Bank) read it with the same
    bilinear filter and edge fade, so the drawn surface and the creatures stand on the same drift.
- **What counts as an obstacle.** `Cities/CityRenderer.MireObstacles.cs` is new.
  - Every composed city cell's instances and the patch overlay are read back from their batches. That covers
    buildings, staged base models, walls, fences, sandbags, ruins and street trees.
  - A street tree counts only as its trunk.
  - Left out: roofs and anything not on the ground, glass, asphalt, wires, vehicles, lamps, ships, cranes and bridges.
    Anything lower than 0.75 m is also left out, so pads and kerbs are simply buried.
  - Staged models now use their real mesh. The cell batch only holds a placeholder box, and taking its bounds was
    what dug the square pits in the p4/p5 shots.
  - Staged models wider than about 6 m are split into their footprint. At decode time, `ModelLibrary.TryFootprint`
    records an 8×8 grid of the highest point over each cell. A camp's tents and a fort's walls pile, but the open ground
    between them does not.
  - Terrain trees come from `TerrainRenderer.TreePoints` (only chunks already built), as 6 m trunks.
- **The drift itself** (`MireHeap.Bank` / `MireBank`).
  - Against an obstacle the heap rises by up to 1.5 m where the Mire is thin and 5.5 m where it is densest.
  - The rise reaches 4–9 m out from the obstacle and eases in smoothly.
  - It never goes past 70 % of the obstacle's height. A tree or hut already lower than the heap is simply engulfed.
  - From more than a metre inside a footprint, the heap sinks to a 0.3 m skin (and is gone by 3 m in), but only when
    the structure is taller than the heap there. A tall building therefore stands up out of a drift banked round its
    walls instead of under a slab.
- **Climbers** (`MireBodies` BodyJob).
  - Near an obstacle taller than 0.8 m, within 2.6 m of it, a share of bodies climbs it: 25 % plus up to 45 % more
    where the Mire is dense.
  - A climber is pushed to the face, turned to the wall, pitched up, and climbs from the heap top to as high as 92 % of
    the obstacle (at most 3–13 m, by density) on its own cycle, fading in and out at the ends of the cycle.
  - The other bodies are pushed out of the obstacle along the distance gradient, so they no longer clip through walls.
- **Spore Spire seams.** The cause was in the shader, not the model.
  - The spire's hide coordinates assumed a unit-radius mesh, like the Worm's segments. The spire is a slim column,
    so its hide ran about 10 times too fast round it.
  - As a result, the ember-crack noise aliased into flat orange patches, and its body carpet into vertical streaks.
  - The hide now uses the spire's own radius (`MireWorm.shader`). The glow paint shows as thin branching ember cracks
    over a body-textured column.
- **A/B switch:** `-perf-off mirepile`; fb-shots `--perf-off=mirepile`.
- **New capture group:** `benchpile` (`--only=benchpile`).
  - It places a 20k HordeBench heap at the focus and finds a building, a wall and the densest grove in the drawn city.
  - For each it shoots battle zoom from two sides and an operational view.
  - It logs a probe of the field and the heap top, then measures performance at both zooms.

### Performance (benchpile, 20k-body heap, 1920×1080, p7 build back to back, machine quiet)

| | GPU battle | GPU op | Mire CPU battle | Mire CPU op |
|---|---|---|---|---|
| piling off (`-perf-off mirepile`) | 7.04 ms | 10.15 ms | 0.43 ms | 0.64 ms |
| piling on | 7.01 ms | 10.10 ms | 0.53 ms | 0.77 ms |

- GPU cost is within noise: each slick vertex takes four extra texture loads.
- Mire CPU rises by about 0.1 ms a frame. That is the extra field samples in the body job, plus the amortised builds.
- Collecting obstacles costs about 1.0–1.3 ms on the main thread, only on a frame that rebuilds the field. That
  happened 14–18 times in the whole benchmark, mostly while the camera flew between subjects.
- The field held about 250–380 city obstacles and 1,100–2,200 terrain trees.
- Earlier runs (p3–p6) gave GPU numbers between 11 and 37 ms in both modes, because other agents were loading the
  machine. They are not comparable.

### Screenshots (before = `pile7_off`, after = `pile7_on`, same build)

- `D:/Projects/se_scratch/shots/mirevol/pile7_off/pile_building_battle.png` and
  `D:/Projects/se_scratch/shots/mirevol/pile7_on/pile_building_battle.png`: a house in a ruined town.
  - Before: the heap covers its lower half evenly.
  - After: its front wall and roof stand clear, with the Mire banked against them and bodies climbing the roof.
- `D:/Projects/se_scratch/shots/mirevol/pile7_off/pile_wall_battle.png` and
  `D:/Projects/se_scratch/shots/mirevol/pile7_on/pile_wall_battle.png`: the outpost's hex wall.
  - After: a ridge of bodies runs up to the wall top.
  - The wall sits at the top edge of the frame, which is a framing weakness of the capture.
- `D:/Projects/se_scratch/shots/mirevol/pile7_on/pile_building_op.png` (operational view): the town's houses stand
  up out of the heap with drifts round them.
- `D:/Projects/se_scratch/shots/mirevol/pile7_on/pile_trees_battle.png` and `_battle_b.png`: trees.
  - Honestly, the difference is hard to see. The canopies hide the trunks, and where the heap is about 10 m deep it is
    already taller than the trees, so they are engulfed rather than banked.
- `D:/Projects/se_scratch/shots/mirevol/p8_spire/mire_glob_5.png`: in the shots2 staging, the Mire piled up against the
  village houses and walled round the fort.
- `D:/Projects/se_scratch/shots/mirevol/p8_spire/mire_spire_0.png` and `mire_spire_2.png`: the Spore Spire with thin
  ember cracks.
  - Before: `D:/Projects/se_scratch/shots/mirevol/p7_spire/mire_spire_0.png`, with flat orange patches.
- Intermediate rounds, kept for comparison:
  - `pile4_on`/`pile5_on` show the square pits that the placeholder-box bounds dug round tents.
  - `pile3_on` shows a whole outpost buried under a slab, from the first bank formula.

### Open issues

- **White blotch.** I looked again at the outposts in the `fbmire` staging (`p8_spire/mire_glob_*`, 20 shots). It did
  not appear, so it is still neither reproduced nor confirmed fixed.
- **Coarse drift.** The heap mesh has about 4 m between vertices, so a drift against a thin wall is a broad ramp, not a
  sharp lip. Where the heap sinks inside a tall building, the edge of the pit can show as a steep cliff of bodies.
- **Trees.** Terrain trees are all assumed to be 6 m tall, and a tree counts only after its terrain chunk has been built.
- **Distant spires.** At a distance (LOD1) the spire's mouth cap and lowest collar still glow solid orange. Near the
  axis, the hide coordinates collapse.
- **Obstacle cache.** Footprints are cached per decoded mesh and kept for the whole session, at 256 bytes a model.

## Release notes

**Visuals & audio**
- The Mire now heaps up where it is dense: low at its edges, it rises into mounds and towers of bodies several storeys high where the swarm is thickest, instead of lying as a flat slick.
- Dense Mire is now a seething carpet of chitin bodies, stacked in layers that climb over each other, slide and tumble down the heaps and twitch and writhe faster where the crowd is thicker.
- The Mire no longer looks liquid: dark matte shells over crusty crevices, lit only by ember eyes. The orange flecks, glowing line web and orange beetle look are gone.
- The Worm is now a flowing mass of the swarm. Hundreds of creatures stream over it from tail to head and fall off as it leaps. Its mound boils with bodies and a ring of them seethes round its maw.
- The Worm no longer splits into a stack of discs when it rises steeply.
- Spore Spires are now the Mire's dark chitin with ember seams, instead of olive grey.
- The Mire now piles up against buildings, walls, fences, sandbags and trees like a drift, deeper where the swarm is dense. Tall buildings stand up out of the heap with bodies banked round their walls.
- Creatures of the Mire now climb walls, roofs and tree trunks and cling to them, more where the swarm is dense, and no longer clip through walls.
- Spore Spire seams are now thin branching ember cracks over a column of bodies, instead of flat orange patches and streaks.
