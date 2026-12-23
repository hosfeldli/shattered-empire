# Body cam, round 3 (bodycam3)

Lane `fb/bodycam3`, from feature/unity-client 2f5f682. Units and effects agent, 2026-12-23.

The user's notes on the round 2 captures, relayed by the coordinator:
1. Dark silhouettes up close: ruins, rubble and interiors read as black or untextured flat shapes.
2. The camera pushes into geometry: the tank's sleeve camera ends up inside ruin walls, and the buggy drives into a building.
3. The first-person rifle sits low, centre-bottom, and looks blocky. It should come up into a proper ADS or shoulder framing when firing, with more shading.
4. A bush near the lens intrudes on the frame.
5. If cheap: the squad lying prone at rest in the body cam looked odd.

## What changed

### Shadows up close (`BodyCam.shader`, `InstancedLit.shader`, `GameBootstrap.BodyCamControl.cs`)
- **Ambient fill for the body cam only.** A global `_SE_BodyCamFill` (.6 while a body cam view is open, 0 otherwise) adds the sky ambient again, scaled by the surface's own albedo. Vegetation gets 40% of it. A wall, a rubble face or a hull side in shade now shows its brick, plaster or paint, not a black shape. The command view is unchanged.
- **Grade.** The body-cam grade's shadow lift is stronger and its desaturation now spares the shadows:
  - the black floor is .035 (was .03);
  - the toe lift is `.09 * (1 - 2.5 g)^2` (was `.05 * (1 - 3.2 g)^2`);
  - the .42 desaturation fades in only above about 12% luminance.
- **Ruin textures.** Close to the lens, ruin and rubble faces show their brick and plaster textures (checked in the `rifle_fire` and `drive_buggy` captures).

### Keeping the lens out of solid meshes
- **World geometry dithers at the lens** (`InstancedLit.shader`, `SE_LensClip`). With the body cam open:
  - city pieces, ruins, rubble and props within about 30 cm of the lens dissolve with a screen-space dither, solid again by about 1.2 m;
  - InstancedLit leaves fade within about .75 m and are solid again by about 2 m;
  - the dither runs in the forward and depth passes, but not in the shadow caster, so the wall still shadows.
- **Units never dither.** Unit materials are excluded: new `RenderResources.UnitInstanced` and `UnitInstancedGloss` carry `_KeepLens`, and skinned soldiers are excluded too. A hull you ride on, or the gun in front of you, stays solid.
- **Client drive guard** (`CityRenderer.DriveGuard.cs`, new). The server's navigation does not know ruins, decor houses and base dressing, because they are composed only on the client, so WASD drove a unit straight through their walls.
  - **How it checks.** `ClearAhead` walks the drive line through the composed cells nearby. Each city instance is tested as an oriented box: the mesh bounds through its own transform, so a diagonal wall is not inflated.
  - **What counts.** Only boxes across the unit's body height count, so roofs and eaves above it and decals below it are ignored.
  - **Effect.** The drive order is shortened to stop short of the first wall. When it is blocked outright, the unit stops.
  - **Backing out.** A box the unit already stands in, or was stopped against, never blocks the way out or along it.
  - **Sizes.** Vehicles use a .035 radius and .05 height; on foot, .009 and .06.
  - **Result.** In the `drive_buggy` capture the buggy now pulls up at the house front, where before it drove through the house.

### First-person rifle (`BodyCam.cs`, `InstancedLit.shader`)
- **ADS framing.** When the weapon is shouldered, the camera now goes all the way to the sight line (the old blend stopped at 85% toward the head). It sits just above and behind the optic at weapon-bone point (.045, .856, .012), and looks along the rifle 1.5 deg below its line. Each shot kicks the view at 70%.
  - In ADS the optic, front sight and handguard stand up in the lower middle of the frame. Lowering the weapon lifts the head back off the stock.
- **Shading.** The camera man's own skinned arms and weapon get an extra fill and a soft key from above. Skinned fragments within about 30 cm of the lens get up to .55, fading out by about 80 cm. Squad-mates are never drawn that close, so the receiver, optic and handguard read as grey metal forms instead of one dark mass.
- **Root cause of the missing rifle in the first b8 pass.** The new sight point (.047, .83, .032) put the camera inside the optic housing, so its back faces were culled and the rifle vanished. The point now sits above it.

### Foliage at the lens (`Foliage.shader`)
- Leaves and twigs near the lens dither out sooner and over a wider band. They are gone within about 1.4 m and solid again past about 3.25 m (bodycam2: .6 m and 1.75 m). The bush at the left of `rifle_fire_b` no longer fills the frame.

### Squad posture at rest (`UnitRenderer.cs`)
- The squad that carries the body cam kneels where the server has it lying prone by choice, as its expected-fight posture. Pinned under suppression, it stays down. Other squads and the command view are unchanged.

### Capture diagnostics
- The body-cam capture log lines now include:
  - the first-person arms batch count;
  - the sight state (raise, camera-to-sight distance, sight pitch);
  - the drive guard's clear distance.

## Limitations
- The drive guard covers the client-composed city instances: ruins, decor houses, base dressing and walls. It does not cover trees, rocks or terrain. Server buildings were already blocked by the server's navigation.
- The guard shortens or stops the body-cam drive order only. Ordinary move orders from the command view still follow the server's path.
- The rifle's geometry is unchanged. The near weapon reads better through shading and framing only; no new modelling was done this round.

## Captures
`D:\Projects\se_scratch\fb\bodycam_shots\`:
- `b8`: final set.
- `b8a`: first pass, rifle missing.
- `b8b`: debug pass.
- `b8c`: drive guard and rifle fix.

Contact sheets are in each set's `sheets` folder.

## Verified
- `npm test`: 847 tests: 846 pass, 1 skipped, 0 fail. The load test passes separately (1/1).
- EditMode, under the locks: 20 tests, 19 pass, 1 skipped, 0 fail.
- The final player build (`player_bc3d`) has 0 compile errors.
- Capture logs:
  - **Rifle.** While shouldered, `arms 1 sight ok raise 1.00 cam-sight 0.0000`.
  - **Buggy.** Clear distance .500, then .088, then .053; it stops at the house front and reverses away.
  - **On foot.** Clear .140; the man walks and strafes.

## Perf
Normal view, `veh` capture, same seed:
- **Before** (`player_bc2g`): 66.7 fps average over 58 samples.
- **After** (`player_bc3d`): 107.7 fps average over 56 samples.

The gap is mostly machine load, since other lanes were building at the time; it is not a speed-up. Every bodycam3 change is gated to the open body cam (`_SE_FirstPerson`, `_SE_BodyCamFill`), and InstancedLit already had a `clip` in both passes, so the command view should be unaffected. The drive guard runs only on a body-cam drive order. With the body cam open, captures ran at 60-80 fps.

## Release notes

- Body cam views lift deep shade close to the lens, so walls, rubble and hull sides show their brick, plaster and paint instead of black shapes.
- In the body cam, walls, rubble and leaves right at the lens fade out, so a camera brushing a ruin or bush sees past it. Units and your own vehicle stay solid.
- Driving from the body cam stops short of ruins and village houses instead of going through them. You can still back out or turn away.
- Firing from the body cam brings the rifle up to the sight: you look along the optic and handguard, and your own rifle is lit so its shape reads.
- The squad you watch through the body cam kneels at rest instead of lying flat. It still goes prone when pinned down.
