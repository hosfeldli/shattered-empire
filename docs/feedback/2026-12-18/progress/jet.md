# Lane: jet (art): progress

Branch `fb/jet`, cut from `feature/unity-client` at 5a0267b. One item: remodel the Fighter Jet (`jet_fighter`), which
the airwing lane added on 2026-12-19 with a placeholder model.

## Fighter Jet remodel: done

The old model had a thin lathed tube for a fuselage, box intakes, flat-plate wings and grey-on-grey air camouflage with
heavy panel lines. It is now an original twin-engine air-superiority fighter at the same true scale (1 model unit =
14.3 m, drawn at the Warthog's .48 x .74: 19 m long, 13 m span with the wingtip rounds).

- **Fuselage:** lofted through 17 superellipse sections. The radome droops and is chined, with a pitot and an IRST ball.
  The body is waisted over the wing root (area rule) and widens into a flat engine bay over two nacelles that bulge
  above and below it. A beaver tail sits between the nozzles, with ventral strakes under them.
- **Canopy:** a raised bubble canopy with a windscreen frame hoop and an aft hoop. A dorsal spine runs from it to the
  tail, with an antenna blade.
- **Intakes:** caret side intakes with raked mouths, light lips, dark ducts and a splitter gap with a diverter plate. The
  ducts run back into the engine bay. Leading-edge root extensions run from over the intakes into the wing leading edge.
- **Wings:** a shoulder wing with a 44 degree leading edge, built from NACA-style aerofoil sections. It tapers from root
  to tip and has slight anhedral.
- **Tail and engines:** twin fins canted out 20 degrees, with tip fairings and lights. All-moving aerofoil stabilators.
  Petalled nozzles (a 24-point star loft in bare metal) with dark liners, turbine faces and seam rings.
- **Missiles:** six AAMs, one on each wingtip rail and two on underwing pylons a side. Each has a light-grey body, a
  dark seeker and cruciform fins. They use a new `stores` palette key, so the camouflage and team mask never touch them.
- **Paint (atlas, `build_atlas_vehicles.py` `Jet`):** a new `CAMO_JET` two-tone air-superiority grey (light and medium
  grey in soft disruptive patches), with panel lines at .12. The old .34 read as graph paper. The team colour (atlas
  mask) goes on the wing roundels and on fin flashes high on both fins.
- **Upgrade kit (`UnitRenderer.UpgradeKit.cs`, `Kind.Jet`):** Missile Racks still adds one round a side per tier
  (6 / 8 / 10 / 12 a sortie), now on the remodel's empty stations: belly, mid wing and outer wing. These are
  `build_military.JET_KIT_STATIONS`; keep the two in step. Each kit round is a pylon reaching up to the wing or belly,
  a light-grey body (new `KitMissile` colour), a dark seeker and cruciform tail fins. The flare dispensers moved
  slightly to sit on the new tail.

### Triangles

| Mesh | Before | After | Warthog (reference) | Bomber |
|---|---|---|---|---|
| Jet (close) | 2756 | 3748 | 3704 | 634 |
| Jet_lod1 | 520 | 1300 | 1300 | 260 |
| Jet_lod2 (far) | 160 | 339 | 340 | 110 |

The LODs now use the shared aircraft budget (1300 / 340, as the Warthog and the helicopter). The airwing lane's 520 /
160 collapsed the old model to a cross. The merged-LOD atlas layer is the same `Jet` layer, already in `layers.txt`, so
there is no new layer. `UnitRenderer.MergedLods` loads `Jet_lod1` / `Jet_lod2` by name, unchanged.

### Files

- `tools/blender/build_military.py`: `jet_fighter` rewritten, with helpers `_jet_ring`, `_jet_surface`, `_jet_intake`,
  `_jet_inset`, `_jet_aam` and `JET_KIT_STATIONS`.
- `tools/blender/build_atlas_vehicles.py`: `MK_JET`, `CAMO_JET` and the `Jet` entry (paint, panels, LOD budget).
- `tools/blender/se_meshkit.py` and `se_atlas.py`: a new `stores` palette key, appended at the end, so other models'
  keys are unchanged.
- `unity/.../Military/UnitRenderer.UpgradeKit.cs`: the `Kind.Jet` kit and `KitMissile`.
- Regenerated: `Resources/Models/Jet.bytes`, `Jet_lod1.bytes` and `Jet_lod2.bytes`, and
  `Resources/Textures/UnitAtlas/Jet.png` (+ .meta).
- Rebuild: `blender -b --factory-startup --python tools/blender/build_atlas_vehicles.py -- <Models> <UnitAtlas> Jet`.
  The bake takes about 6 minutes on CPU. Pass the worktree's own paths, because the script's `ROOT` default points at the
  main checkout.

### Renders (Blender headless, from the exported .bytes with the atlas, team colour blue)

`D:/Projects/se_scratch/shots/jet/` holds these renders:
- `jet_front_three_quarter.png` and `jet_rear_three_quarter.png`
- `jet_top.png` and `jet_side.png`
- `jet_lineup_true_scale.png`, with the Warthog and bomber at their drawn scales
- `jet_rts_zoom.png` (game pitch about 46 degrees, distance 12, FOV 40) and `jet_rts_close.png` (distance 6)
- `jet_lods.png`

The script is `jet_pipeline.py` there.

### In the client

Checked in the client:
- The project batch-compiled under the editor lock. The first pass found a bad edit in `UnitRenderer.UpgradeKit.cs`,
  which I fixed; the second compile was clean.
- A Windows player (`D:/Projects/se_scratch/fb/player_jet`) built cleanly.
- I ran it with `-fb-shots` against this worktree's server, port 8097, seed 3.

The `fbshots` jet frames as committed miss the aircraft. They aim at a cruise height of 2.1 at camera distance 2.2,
which puts the eye below a jet flying at 2.6. For a local, uncommitted run I changed them to pitch 48, height 2.6 and
distance 4.2 to 6. In that run the jet renders correctly in game:
- the atlas paint, the blue team roundels and fin flashes, the canopy and missiles;
- banked hard in a turn, the jet reads as a twin-tail fighter.

The shots are `D:/Projects/se_scratch/shots/jet/ingame_jet_close.png` and `ingame_jet_banked.png`; the full set is in
`D:/Projects/se_scratch/shots/jet/ingame2/`. The staged jets have no upgrades, so I did not see the Missile Racks and
Flares kits in game. Better framing of the `fbshots` jet camera is left to the visfix lane's aircraft capture command.

### For the lead

- `docs/feedback/2026-12-18/progress/airwing.md` still says "Jet (2756 triangles), with LODs of 520 and 160". This
  lane leaves that file alone; the numbers above replace it.
- Verify in Play Mode:
  - Jets in flight close up: the model, the roundels and fin flashes in the team colour, and the canopy.
  - Missile Racks I to III: 2, 4 and 6 extra rounds on the belly and wing stations, not intersecting the wing.
  - Flares I to III dispensers.
  - Far zoom: the merged LOD reads as a swept-wing twin-tail jet.

## Release notes

**Visuals & audio**
- The Fighter Jet has a new model: a sleek twin-engine fighter with a bubble canopy, shaped side intakes, swept wings, twin canted tails, petalled nozzles and two-tone grey paint, with your team colour on its roundels and fin flashes.
- Fighter Jet missiles are now visible on wingtip rails and underwing pylons, and each Missile Racks level hangs two more under the wings and belly, so you can count a jet's load from the field.
