# fb/baseclean: no jersey barriers or fake watch towers in bases (2026-12-24)

User: "In the image there's those jersey walls and a little fake watch tower or something in the base, remove the
barricades and the fake watch tower, I asked for all of those to be removed."

Branch fb/baseclean from feature/unity-client 447c9038. Client only; no server change.

## Where they came from

The grey jersey barriers with black knobs (lifting loops), the light-blue team panel on them, and the tall concrete pillar
with an olive slatted cab, a corrugated roof and a team beacon came from **one client function**:
`CityRenderer.SocketWall` (CityRenderer.BasePresentation.cs), called for every base socket from
`CityRenderer.Slicing.cs` once the base reached tier 2:

- tier 2: a row of small concrete barrier blocks behind every socket pad;
- tier 3: a run of T-wall sections (the authored `Def_wall` mesh, the jersey barriers in the shots) with a painted team
  panel on its last section, and at every other socket a watch tower at the run's end (a concrete pillar, a `Siding` cab
  in olive, a steel roof and a glowing team-colour cube on top: the "blue-topped post");
- behind a troop producer facing outwards the run opened into a gate with two hazard-striped posts.

It was purely decorative: the server knew no wall there (pathing never saw it), it did not shoot or detect, and it was
drawn only round the sockets inside the concrete city wall. It was the last leftover of the old tier-wall dressing.

Also removed, already switched off: the old decorative perimeter ring in `CityRenderer.BasePerimeter`
(CityRenderer.UpgradeVisuals.cs, `LegacyPerimeterRing = false` since fb/citywalls): sandbag lines at tier 1, concrete
barriers at tier 2, `Def_wall` bastion walls with corner bastions rising into roofed watch towers at tier 3. It no longer
drew, but it was the other copy of the same dressing. `BasePerimeter` keeps the gravel apron and the rubble of destroyed
wall pieces.

The `Def_wall` model itself is gone: `Part.DefWall` (enum, mesh table, authored mapping), the three
`Resources/Models/Def_wall*.bytes` meshes and the `perimeter_wall()` builder in tools/blender/build_defenses.py. Nothing
else used it.

## Checked and not the same object

- **Perimeter turrets (`city_turret`)**, two per City perimeter purchase plus up to two more on sandbag positions at Tier II:
  drawn as the MG emplacement (`Def_mg_base` + `Def_mg_head`), outside the concrete wall. Real gameplay: an MG tower
  (360 HP, attack 13, range 3.4, vision 7) with three upgrade paths (anti-infantry / anti-vehicle / anti-air; the
  anti-air path at level 2+ is the base's air cover), AI path choices (actionAIUpgrades.js). Not the pillar tower; left.
- **Perimeter sandbag positions** (`barricade` with `perimeterSlot` 1-4, the same piece as the player-buildable Sandbag
  Barricade): drawn as the `Def_barricade` sandbag arc with wire pickets and hedgehogs, outside the wall. Cover for
  infantry (lowCover, cover .25), a road block for hostiles, and the spot a perimeter turret can be built on at Tier II.
  Not a jersey barrier; left.
- **Watchtower (`guard_post`, buildable)**: a braced timber tower (`Def_guard_post`), not the concrete pillar; left.
- **Defence blast rings** (concrete blocks round a level 2/3 defence) and the destroyed-base rubble ring's "toppled
  barrier block" (a plain concrete box in the rubble): not the jersey barrier model; left.
- City districts' own dressing (a militia camp's sandbag walls and watchtower, compound walls round industry): town art,
  not bases; left.

## Pathing

No server file changed, so the server's movement and pathing are exactly what they were (the sims are deterministic):
walls-path-probe and path-probe give the same numbers as on 447c9038. SocketWall was never in the server's world, so its
removal cannot open or close a way for any unit.

## Captures

Before: citywalls4 art2 (D:/Projects/se_scratch/fb/citywalls4_shots/art2, the same SocketWall code). After:
D:/Projects/se_scratch/fb/baseclean_shots/after (tools/fb-shots.mjs --scenario=walls on the fb/baseclean player build).
walls_l2_low, walls_gate_hostiles, walls_l3_tactical and walls_exit_gate0_close: the barrier rows round the pads and the
pillar towers by the roads are gone; inside the concrete wall stand only the pads, the HQ and the yard. The sandbag arcs
and MG emplacements outside the wall are the perimeter's sandbag positions and turrets (above), unchanged.

Build note: the first two player builds on this worktree (Library moved over from citywalls4) shipped with the Main
scene's GameBootstrap reference unresolved ("Script attached to 'Game' ... is missing"), so the player sat at a blank
start. A one-line touch of GameBootstrap.cs forced its script to reimport; the third build was fine (the touch was
reverted, nothing committed).

## Release notes

- Bases no longer draw the old rows of jersey barriers and the concrete watch towers behind their buildings. The city wall is now the only perimeter.

## Tests

`npm test` once at the end: 920 tests, 919 pass, 1 skipped, 0 fail; load test 1 / 1. Unity player build clean (no
compiler errors) on the Accelerator.
