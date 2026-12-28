# fb/polishmove: movement and units polish (2026-12-28)

Lane: orders, movement, cameras, unit animation and capture feedback, after the 0.18.0 release. Branch `fb/polishmove`
from 9eb12bf5. Evidence (shots, clips, move-scenarios numbers) in `D:/Projects/se_scratch/fb/polishmove_shots/`.

## 1. Order lines cross in a tangle: done
**Cause** (three parts, found with route plots of move-scenarios `--dump`, `polishmove_shots/routes/cmp_*.png`):
- follow-allies routing (`shareRoute`): a member joining a leader's route went to the leader's own line and fanned out
  to its slot at the end, so every group route became a starburst converging on one point and fanning out (the
  trailer's s10_storm3 tangle; the plot of the open-ground march shows it plainly);
- slot assignment: the rank sort (front row = furthest along) keeps the arrangement only for a block; a column or a
  group turned to the move crossed (slot lines crossing at any angle: 62 / 153 / 30 / 116 pairs in open / angled /
  court / breach);
- the ribbons: thick slabs per member, segments shared by followers drawn on top of one another, and a dashed spoke
  from every member's slot to the clicked point.
**Changed**
- `server/sim/actionOrders.js`: `uncrossSlots` (pairwise 2-opt exchange on member-to-slot distances after the rank sort;
  bounded passes, deterministic) and `laneRoute` (a follower first tries a lane beside its leader: the leader's
  waypoints offset by the member's start offset easing into its slot offset, every leg line-tested; falls back to the
  old join at chokes). Counter `navStats.routeLane`.
- `Commander.Waypoints.cs`: ribbons thinner and fainter with group size, shared route segments drawn once, no dashed
  spoke from a routed member's own slot to the clicked point.
- `tools/move-scenarios.mjs`: new `angled` scenario (a column sent at an angle), metrics `slotCrossAll`, `pathCross`,
  `pathCrossSharp`, and `--dump=file_%.json` for route plots (`polishmove_shots/plot-routes.mjs` draws them).
**Verify**: select a 12+ unit mixed group, order a move across open ground and an attack-move into a city: lanes run
side by side; no starburst at the destination.

## Release notes
### Interface
- Group order lines no longer cross in a tangle: units take the slots that keep their paths apart, march in lanes side by side instead of all funnelling onto one leader's line, and big selections draw thinner, cleaner route lines.
