# Body cam, round 4 (bodycam4)

Lane `fb/bodycam4`, from feature/unity-client b361f7d. Units and effects agent, 2026-12-23. The helicopter is left alone, because a separate heli lane owns it.

The coordinator's notes on `b8/sheets/rifle_fire`:
1. The near-lens leaf fade is a coarse screen-door dither over half the frame, with see-through canopies. It should read as a soft fade, only right at the lens, and the city-piece dither the same.
2. The first-person rifle is still a blocky grey shape. It needs a real first-person model with proper materials, a little sway and a recoil kick, in the first-person view only.
3. The close soldiers look chunky up close, the backpack and boots in particular.

## What changed

### Soft lens fade (`InstancedLit.shader`, `Foliage.shader`)
- **Dither.** The per-pixel sine hash was replaced with interleaved gradient noise (`SE_LensNoise`), re-seeded every frame. It is a fine, even pattern with no visible cells. Frame to frame it shimmers rather than standing as a screen door, so a fading leaf or wall reads as a fade.
  - The fade ramp is smoothstepped.
  - The same function runs in the colour and depth passes, so the depth prepass and the colour pass agree.
- **Bands, shortened to what is really at the lens:**

  | Surface | Gone within | Solid again by | bodycam3: solid again by |
  |---|---|---|---|
  | Leaves and twigs (`Foliage.shader`) | ~.5 m | ~1.6 m | 3.25 m |
  | InstancedLit leaves | ~.5 m | ~1.4 m | ~2 m |
  | City pieces, ruins and rubble | ~15 cm | ~60 cm | ~1.2 m |

  Whole canopies no longer go see-through.
- **Not done: steering the camera's own squad out of foliage.** The squad's figures are placed by the formation code, and changing their paths is outside this lane.

### First-person rifle (`tools/blender/build_soldier_close.py` `fp_rifle`, `SoldierArms<r>`)
- **The model.** Roles armed with the AR rifle or carbine (0, 3, 6, 8) get a dedicated first-person rifle in their `SoldierArms` cut. It is about 8,500 triangles; the arms budget is raised to 16,000, and only the camera man draws it. It has:
  - **Receiver and controls.** Matte black upper and lower receivers. A full-length top rail with cross slots. An ejection port and its cover, a brass deflector and a forward assist. A charging handle with its latch, a bolt catch, a selector, a trigger and a trigger guard.
  - **Handguard and muzzle.** An octagonal free-float handguard with M-LOK slots on the sides and bottom, a gas block and the barrel. The rifle has a four-prong flash hider; the carbine has a suppressor with an end cap and a bore.
  - **Furniture.** A curved dark-earth polymer magazine with grip ribs and a base plate. A dark-earth pistol grip with a beavertail. A buffer tube with a castle nut. A dark-earth stock with a cheek riser, a rubber butt pad and a QD socket.
  - **Optic.** A low-power variable optic on a cantilever mount: two rings, the objective and ocular bells, a power ring with a throw lever, three turrets, a coated objective lens, and a dark ocular glass that catches the sky.
  - **Other.** Folded back-up sights, and a webbing sling from the QD socket to a front swivel.
- **Materials.** New palette keys:
  - `fpblack`: phosphate black, with edges worn toward grey metal by the edge-wear bake.
  - `fde`: dark-earth polymer.
  - `fpdark`: slots and bores.
  - `fplens` and `fpglint`: glass.
- **Fit and scope.** The layout and grips match the close figure's weapon, so the gloved hands, the clips and the sight point line up as before. Squad-mates keep the close figure's weapon.
- **Sway and kick** (`BodyCam.cs`). When shouldered:
  - **Trailing eye.** The eye now trails the sight line by about 1/16 s (an exponential follow).
  - **Recoil.** It takes 45% of the camera kick, down from 70%, so the rifle visibly jumps and settles in the frame.
  - **Drift.** His breathing (and a slow yaw noise of about .35°) drifts the eye a little off the sight, so the rifle sways in the frame.
  - **Sight point.** The eye sits a little higher: `OverSight` (.045, .868, .02), so the rail and handguard show ahead of the optic.

### Leaner close soldiers (`build_soldier_close.py` `pack`, `boot`)
- **Assault pack (rifleman).** About 12% slimmer and shallower, rounded at the shoulders. It has a lid, a front pocket with three MOLLE rows, straps, side compression straps, a grab handle and a slimmer bedroll.
- **Boots (all roles).** About 8% slimmer, on a 16-sided last with a narrowing toe and a slight toe spring. They have a padded ankle collar, a lugged sole a touch wider than the upper, and a heel block. A tongue and laces were tried and dropped, because they read as flaps.
- **Triangle budget.** Every role stays under the 20,000 budget for figure plus team. Strips and flat parts are left unsubdivided to make room.

## Limitations
- The fade shimmers rather than averaging out. There is no TAA in the pipeline, and the grade has no temporal filter. In stills the pattern is a fine noise instead of cells.
- Ground-hugging grass clumps still show the foliage lane's own LOD crossfade dither. That is not the lens fade.
- In ADS the optic still fills the lower middle of the frame. The view is over the scope, not through it, because there is no scope-picture render.
- The camera man's sleeve shows the infantry camouflage atlas at low resolution up close.

## Captures
`D:\Projects\se_scratch\fb\bodycam_shots\`:
- `b9`: the final set.
- `b9a`: the first pass, with a bright ocular lens and a lower eye.

Contact sheets are in `sheets`.

## Release notes

- The body cam's fade for leaves and walls right at the lens is now a fine, soft fade, and only for what is really at the lens. Nearby bushes and tree canopies no longer turn see-through.
- Your own rifle in the body cam is a detailed model: rail, slotted handguard, curved magazine, flash hider or suppressor, an optic with coated lenses, and a sling, in matte black and dark-earth polymer with worn edges.
- Shouldering your rifle in the body cam, you see it kick up with each shot and settle, and sway gently with your breathing.
- Close up, soldiers have a slimmer assault pack with straps and webbing, and trimmer boots with padded collars and lugged soles.

## Verified
- `npm test`: 859 tests, 858 pass, 1 skipped, 0 fail. The load test passes separately.
- EditMode, under the locks (`vehicles_logs/editmode_bodycam4.log`): 20 tests, 19 pass, 1 skipped, 0 fail.
- `player_bc4c` built successfully. The Blender build of all eight close roles stays within the triangle budgets.

The first bc4a build failed with the D: drive full; it was rebuilt once space was freed.
