# Body cam, round 2 (bodycam2)

Lane `fb/bodycam2`, from 1142373 (0.13.0). Units and effects agent, 2026-12-23.

The user's requests, relayed by the coordinator:
- Close-up soldiers and their animation in the body cam, and a first-person weapon.
- "Infantry must bring their weapons up to fire."
- A grade that reads as real helmet-cam footage, not fog.
- Cameras physically attached to what carries them.
- Later in the round:
  - a rebuilt scout buggy;
  - mouse look and WASD driving in the body cam;
  - the strategy overlays hidden in first person.

## What changed

### Close-up soldiers and the first-person weapon
- **Close figure.** `tools/blender/build_soldier_close.py` (new) builds `Models/SoldierClose<r>` and `SoldierCloseTeam<r>` for roles 0, 1, 2, 3, 5, 6, 7 and 8. Each figure has:
  - a covered helmet;
  - a plate carrier with pouches, and a pack;
  - rolled sleeves, boots, and gloved hands with separate fingers;
  - the rifle with its optic, a charging handle, rail ribs and a sling.

  The figures use the same skeleton and clips as the field soldier, so every animation plays on them: idle breathing, walk, run, kneel and aim, fire with recoil, reload and hit react. The team tint is muted and limited to the helmet band and shoulder patches.
- **Where it is drawn.** Only in the body cam. `UnitRenderer.CloseSoldier.cs` swaps a squad-mate within .32 world units (about 8 m) of the lens to the close figure. The command view keeps the LOD chain.
- **First-person cut.** `Models/SoldierArms<r>` is the camera man's own arms, gloved hands, sleeves and weapon. It plays at his own animation frame, and the camera rides his head bone (`PovHead`). His rifle therefore sways and bobs with his gait, kicks when he fires and comes down for the reload. He turns his head with the mouse and then his body.
- **Weapons up to fire** (`UnitRenderer.WeaponRaise`).
  - **Raise.** An engaged figure, aiming or with a shot in the last 2.5 s, brings the weapon to the shoulder in about .35 s.
  - **Hold.** It stays up while he fights.
  - **Lower.** It comes back down to low ready in about .6 s once the fight stops.
  - **Fire.** A shot plays only once the rifle is fully up. Nobody fires from the hip or from a lowered rifle.

  The same rule drives the squad-mates and the camera man.
- **Shouldered view.** With the rifle shouldered (`UnitRenderer.PovRaise`, `UnitRenderer.PovWeapon`, bone 13), the camera moves from the helmet to just over and left of the optic, as a helmet camera does when the cheek goes down onto the stock. The camera then looks along the rifle, and each shot kicks the view with the gun.
- **Triangle budgets.** The script stops if a role goes over budget.

  | Mesh | Budget | Actual |
  |---|---|---|
  | Close figure plus team overlay | 20,000 | 14,304 (Militia) to 19,820 (Flame Rifleman) |
  | First-person arms and weapon | 7,000 | 3,446 (Engineer) to 5,054 (Mortar Crew) |

  At most the squad-mates within 8 m (typically 5 to 12) and one arms mesh are drawn.

### Grade (`BodyCam.shader`, `BodyCamPost.cs`)
- The look is helmet footage rather than haze:
  - a crisp small-sensor picture;
  - a sun-aware lagging exposure;
  - a contrasty, desaturated grade with a faint warm cast;
  - shadow-weighted grain and a vignette.
- Eye-level fog runs from 4 to 150 (was 1.5 to 90), so the distance stays clear. The lens is 84 degrees.

### Physically attached cameras (`BodyCam.cs`, `UnitRenderer.BodyCam.cs`)
- **Bolted mounts.** Each view takes the mount's own rotation every frame, with no smoothing of yaw or attitude. All that is added is a stiff bracket spring, judder and gun kick.
- **Per vehicle.**

  | Unit | Camera |
  |---|---|
  | Tank | On the gun sleeve. It traverses with the turret and elevates with the gun. |
  | Technical | Follows its gun. |
  | Scout buggy | The gunner's helmet over the pintle gun. |
  | Other vehicles | Follow the hull. |
  | Aircraft | Follow the airframe. |
  | Drones | A level, stabilised gimbal that slews after the heading. |
  | Infantry | The head bone. The head nod is held between 25 degrees up and 10 degrees down, so a prone man looks ahead rather than into the ground. |
- **Helicopter tilt.** The 21 to 22 degree roll in the captures is a real coordinated bank. The helicopter turns at about 60 degrees a second (logged turn rate about 1.05 rad/s), so this is not a bug. The extra fixed tilt the old mount added on top has been removed.

### Scout buggy (`tools/blender/build_support.py` `scout()`, re-exported)
- **The rebuild.** A light recon buggy:
  - a low tub with a nose and an engine bay, with panel seams, Dzus fasteners, louvres and rivets;
  - an open tubular roll cage with A pillars, roof rails, a main hoop, stays, door bars, an X brace and gussets;
  - exposed long-travel suspension: wishbones and coil-over dampers with reservoirs in front, trailing arms and radius rods behind;
  - tube fenders and mud flaps;
  - a light bar;
  - two crew in bucket seats, and a standing gunner on a pintle gun with an ammo can and spade grips;
  - on the rear rack: a spare wheel, two jerry cans, a crate, a tarp roll and a whip antenna.
- **Finish.** A matte, weathered three-tone sand camo (`CAMO_SCOUT`), with panel lines baked in (`panels=.16`).
- **Team mark.** A small plate on the nose. It is faded and scuffed by the new `mark_fade` (`se_atlas.bake`): the mask is scaled to about half and broken by a fine wear noise. The old mark was a vivid square.
- **Triangles.**

  | LOD | Budget | Now | Before |
  |---|---|---|---|
  | LOD0 | 6,500 | 6,342 | 3,876 |
  | LOD1 | 1,300 (wheeled LOD budget) | 1,300 | 1,300 |
  | LOD2 | 340 (wheeled LOD budget) | 340 | 340 |

  LOD0 is drawn only close up, and the field view uses the LOD budgets unchanged.
- **Gunner's view.** The body cam is the gunner's helmet camera, `SC_EYE` (0, -.205, .568), looking over the gun.

### Mouse look and WASD (`GameBootstrap.BodyCamControl.cs`, new; `BodyCam.cs`; `InputFacade.cs`; `actionGame.js`)
- **Mouse look.**
  - **Infantry.** The head turns first, up to 35 degrees, and then the body. The look is clamped to 180 degrees of yaw, 55 degrees up and 50 down. With the rifle shouldered, the whole look goes to the body.
  - **Vehicles and aircraft.** The view looks around from the mount and keeps moving with it.

    | View | Yaw | Up | Down |
    |---|---|---|---|
    | Tank, other turreted vehicles and the technical (turret free-look) | ±150 | 20 | 20 |
    | Buggy | ±140 | 25 | 25 |
    | Other vehicles | ±100 | 20 | 25 |
    | Helicopter | ±110 | 25 | 45 |
    | Other aircraft | ±60 | 20 | 30 |
    | Drones | Full | 45 | 45 |
  - **Settling.** Two seconds after the mouse stops, the view settles back to the mount's direction, with a time constant of .7 s.
- **Cursor.**
  - While the view is open the cursor is locked and hidden.
  - Left Alt frees it, and pressing it again locks it.
  - Leaving the view, or the window losing focus, frees it.
- **WASD.**
  - **Infantry.** The unit moves relative to where the camera faces: W forward, S back, A and D strafe.
  - **Vehicles.** W drives along the hull and S reverses. A and D steer by 38 degrees, inverted when reversing.
  - **Orders.** The client sends a short `move` order with `drive: true` when a key goes down, then every .25 s while it is held (every .15 s while the direction swings). Infantry orders reach .14 ahead, vehicle orders .5.
  - **Release.** Letting go sends `drive: true, stop: true`, and the unit halts where it is.
- **Server.** `driveOrder` in `actionGame.js` goes through the normal command path and the unit-ownership filter, and adds no new trust in the client. It accepts:
  - one unit at a time (`drive_one`);
  - a ground unit only, alive and not inside anything (`drive_unit`);
  - a point at most .6 away (`drive_far`);
  - at most one order per .12 s of game time (`drive_rate`).

  After that it is an ordinary `moveGroup` move order, with pathing and blocking as usual.
- **Keys.**
  - While the body cam is open it takes W, A, S, D, the arrow keys and Left Alt from the camera scheme (`InputFacade.BodyCamKeys` and `BodyCamClaims`). The key bound to the body cam is never claimed.
  - N on the WASD scheme and V on the default scheme still toggle the view. Escape and right click still exit.
  - On exit every key goes back to the camera.
- **Multiplayer.**
  - Driving is allowed only for one of your own living, non-air units, and never while spectating.
  - Spectators and viewers of another player's unit can look around but not drive.
  - The hint drops the "W A S D: move" part when you cannot drive.

### Strategy overlays hidden in first person
- **Hidden while the body cam is open:**
  - movement and path lines, waypoint flags and attack-move markers (`commander.DrawOverlay` is skipped);
  - objective, capture and point-site markers, and the minimap pulse arrows (all under the HUD's interface hide);
  - selection, team and stance rings (`UnitRenderer.HideOverlays` skips the Ring, RingThin and Disc batches);
  - zoomed-out unit icons and glyphs, building rank badges, health bars and floating text;
  - territory lines on the ground (`_SE_FirstPerson` in `Terrain.shader`);
  - build and placement grids and the ghost (`city.ClearGhost`, influence strength 0);
  - the hover highlight.
- **Kept:**
  - the body cam's own overlay (REC, timestamp, unit label, key hint, eye button);
  - critical notices such as "under attack", shown in a small red line (`.se-bc-alert`) under the timestamp.
- **On exit** everything returns as it was. The flags are restored from state and nothing is rebuilt (checked in the before, in-view and after window shots).

### Foliage at the lens (`Foliage.shader`)
- While the body cam is open, the leaves and twigs of a tree or shrub near the lens dither away. They are gone within about 1 m and whole again past about 2.75 m. Their shadows stay, and rocks are unaffected. A bush beside the rifleman had filled the whole frame for the length of the firing sequence.

## Captures
- **Before:**
  - `D:\Projects\se_scratch\fb\bodycam_shots\a4` (0.13.0 body cam);
  - `D:\Projects\se_scratch\fb\bodycam_shots\buggy_before` (the old scout buggy: front, side and rear).
- **During the round:** `b2` to `b6`.
- **Final:** `D:\Projects\se_scratch\fb\bodycam_shots\b7` (player `player_bc2g`). Contact sheets are in `b7\sheets`. Each shot below is `bodycam_<name>_NN.png`.

  | Shots | What they show |
  |---|---|
  | `rifle_ready_*`, `rifle_fire_*` (24 frames at .12 s), `rifle_lower_*` | Low ready while prone; the first-person raise (`raise` .29 then 1.00 in the log) with a squad-mate rising with his rifle up; shouldered fire at the enemy squad. The lowering after the hold order starts at `rifle_lower_07` in `b7`; `b5\rifle_lower_06`/`07` show it complete (.38, then 0) |
  | `tank_trav_*`, `tank_hull_*` | The tank traversing onto a target off its flank, then driving off with the hull turning |
  | `buggy_view_front/side/rear/tactical`, `scout_buggy_a/b` | The new buggy in the normal view, and its gunner's view |
  | `overlay_before/in/after` | Window shots: overlays shown, hidden in the view, restored |
  | `look_<rifle/tank/buggy/drone>_0/1/2/settled` | Mouse look and the settle |
  | `drive_buggy_*`, `drive_rifle_*` | WASD driving, with positions and speeds in `fb-shots.log` |

## Verified
- **Player builds.** `player_bc2c` to `player_bc2g` built with 0 `error CS`.
- **`npm test`.**
  - 843 tests: 841 passed, 1 failed, 1 skipped.
  - The failure was the known flaky `spectator-delta-2026-11-19`, which passes alone (4 of 4).
  - The new `test/action-bodycam-drive.test.js` passes both of its tests.
- **Unity EditMode,** under the build and editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\vehicles_logs\editmode_bodycam2.xml`).

## Perf
- **Normal view, before and after.** Both runs were back to back under the build lock, on the same server and staging: `node tools/fb-shots.mjs --scenario=veh --only=veh`, 56 shots. Results are in `D:\Projects\se_scratch\fb\bodycam_shots\perf`.

  | Build | Mean fps |
  |---|---|
  | 0.13.0 (`player_units6`) | 48.5 |
  | This lane (`player_bc2f`) | 53.3 |

  There is no regression. The machine was shared with other lanes, so the absolute numbers are low and noisy. Nothing new runs or draws in the command view: the close figures, the arms, the look and the drive only work while the body cam is open, and the overlay flags are plain bools.
- **Body cam.**
  - In the quietest run (`b4`, `player_bc2d`): command view 126 fps, rifle about 92 fps while firing with 9 to 12 close figures, tank 140 fps.
  - The other views logged 95 to 143 fps: technical, buggy, helicopter, fighter and drone.
  - Later runs (`b5` to `b7`) shared the machine with other builds. They logged a command view of 29 to 119 fps, with the body cam views in the same proportion.

## Release notes

- The body cam shows close soldiers in full detail: covered helmets, plate carriers, packs, gloved hands and rifles with optics, moving through every animation. You see your own arms and rifle, which sway as you walk, kick when you fire and drop for the reload.
- Infantry raise their rifles to the shoulder before they shoot, hold them up while they fight and lower them to low ready when the fight stops. Nobody fires from the hip any more.
- In the body cam, the mouse looks around and W A S D moves your own unit: soldiers walk and strafe where you look, vehicles drive and steer. Left Alt frees the cursor. Spectators can look but not drive.
- Body cam views are mounted on the unit: the tank's sight turns with the turret and gun, other vehicles ride the hull, aircraft bank with the airframe and drones keep a level gimbal. The picture looks like real helmet footage and stays clear in the distance.
- The body cam hides the command overlays (path lines, rings, icons, health bars, markers and build grids) and brings them all back when you leave. Warnings such as "under attack" still show.
- The scout buggy has been rebuilt as a light recon buggy: an open roll cage, long-travel suspension, big off-road tyres, a pintle gun, a spare wheel and jerry cans, in matte weathered paint with a small faded team mark.
