# Lane: polish (client fixes and UI), feedback pass 2026-12-18

Items in order: G1, G2, R36, R40, R27, R3, R53, R48.

## G1: building level chevrons anchored to the roof (done)
- `Runtime/Cities/CityRenderer.LevelDressing.cs`: `RankSpotOf` rewritten. Each staged model's roof is sampled once
  per model and stage on a 25×25 grid (`RoofGridOf`, same `MeshTopData`/`MeshTop` scan the damage marks use). The plaque's
  spot is searched per level: every grid point inside the plaque's circle (its half diagonal, so the fit holds for any
  building yaw, because the plaque is laid out in screen terms) must be roof, the flattest spot nearest the roof's centroid wins,
  and the plaque rests on the highest point under it. The flatness test relaxes in three passes (5 mm, 35 mm, 80 mm) so
  curved Quonset roofs and crowded roofs still get a roof spot; the ground in front of the doors is used only for a model
  without any roof. The old power-plant/lab apron exception is gone. The 5 mm first pass rejects the modelled roof emblem's
  rim, so the plaque goes beside the emblem, not over it.
- Improvement on the plan: the plan said "footprint roof height and centre". The exact centre is usually where the
  modelled emblem sits, so the spot is the flat area nearest the centre instead.
- Verify: a base with every facility at levels 1–3 from the default camera (compare `level-labels.jpg`). Each plaque lies
  flat on its own roof, inside the roof edges, not over the emblem; the AFV hall (Quonset) and the power plant have theirs
  on the roof too. Check a stage-1/2 damaged building as well.

## Release notes
### Fixes
- Building level chevrons now sit on each building's roof instead of hanging off the edge or lying on the ground beside it.
