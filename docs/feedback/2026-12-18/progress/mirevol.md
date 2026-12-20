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

- Contact detail where buildings and trees meet the Mire: the heap butts against them, but nothing climbs or piles up
  against walls and trunks. MireBodies has no structure data yet.
- The white blotch by the outposts (shots2 `4a`) did not appear in any of these captures, so it is not confirmed fixed.
- The maw still has a dark ring rim under its lip of bodies. The spire's seams are still big orange patches, because
  they come from the model's own glow paint.
- In the operational wide shots of the shots2 `fbmire` staging, the tide is sometimes not on screen at capture time.
  This is a timing problem in the staging, not a rendering one.

## Release notes

**Visuals & audio**
- The Mire now heaps up where it is dense: low at its edges, it rises into mounds and towers of bodies several storeys high where the swarm is thickest, instead of lying as a flat slick.
- Dense Mire is now a seething carpet of chitin bodies, stacked in layers that climb over each other, slide and tumble down the heaps and twitch and writhe faster where the crowd is thicker.
- The Mire no longer looks liquid: dark matte shells over crusty crevices, lit only by ember eyes. The orange flecks, glowing line web and orange beetle look are gone.
- The Worm is now a flowing mass of the swarm. Hundreds of creatures stream over it from tail to head and fall off as it leaps. Its mound boils with bodies and a ring of them seethes round its maw.
- The Worm no longer splits into a stack of discs when it rises steeply.
- Spore Spires are now the Mire's dark chitin with ember seams, instead of olive grey.
