# Body cam lane

User request: "start an agent on making the cinematic cam that should have that body cam look and feel and be available when you click on a unit an eye should appear to see their view".

Status: **wired in and working in the player** (units-and-effects agent, 2026-12-23, on fb/vehicles). The original handoff is kept below, under Handoff.

## Changes (units and effects, 2026-12-23)

- **Wiring** (`App/GameBootstrap.BodyCam.cs`):
  - `InitBodyCam` runs after the commander is created. It subscribes `units.ShotNoted` and `fx.Blast`, and sets the HUD hooks.
  - In Present, `BodyCamBegin` runs right after `rts.Update` and handles the keys, leaving and `BeginFrame`.
  - `BodyCamEnd` runs right after `units.Update` and calls `EndFrame`.
  - `BodyCamPresent` runs after `atmosphere.Update`. It sets the eye-level fog (1.5 to 90), updates the footage pass, the close-mic and the overlay.
  - The commander gets `overUi` while the view is shown, so clicks give no orders.
  - `ShowMenu` resets the view.
  - The view also closes when the match leaves `Playing` or the menu opens.
- **Opening and leaving**:
  - The eye button sits on a single selected unit's card (`Hud.BodyCam.cs` `BodyCamEye`, called from `Hud.Selection.cs`). It shows for your own units, and for any unit when spectating.
  - The InputFacade action `bodycam` is V by default and N with the WASD camera keys. It is in the Camera key group in Settings.
  - To leave: the key again, the eye on the overlay, Escape (which sets `commander.EscapeFrame`, so the pause menu stays shut) or a right click.
- **Footage pass** (`Effects/BodyCamPost.cs`, `Resources/Shaders/BodyCam.shader`). This is a render-graph pass at `AfterRenderingPostProcessing` (`requiresIntermediateTexture`, `AddBlitPass` into a copy that becomes `cameraColor`). In order, it applies:
  1. Tearing bands while the feed glitches.
  2. Barrel distortion normalised to the corners.
  3. Radial colour fringing.
  4. A soft sensor, plus blast blur.
  5. The lagging auto-exposure.
  6. A crushed, contrasty, 60%-saturation grade with a faint green cast.
  7. Shadow-weighted noise.
  8. A vignette.
  9. Whiteout.
  10. Static with scan lines.
  11. Black for a lost signal.
  It costs nothing while no view is shown.
- **Depth of field.** `Atmosphere.NoDepthOfField` holds the close-zoom Gaussian blur off while viewing, so everything stays in focus as on a small sensor.
- **Close-mic sound** (`AudioDirector.CloseMic`). An AudioLowPassFilter sits on the focus listener: 7 kHz on foot and 4.2 kHz in a vehicle or aircraft. It dips toward 700 Hz after a close blast and recovers over about 1.6 s.
- **Overlay** (`Hud.BodyCam.cs`, `.se-bc*` in `SE.Hud.uss`):
  - The interface steps aside (the hide-interface pattern, lazily built elements included).
  - The burn-in shows a blinking REC dot, a running timestamp, the unit's call sign and type, a key hint that fades after 3.5 s, an eye button to leave, and SIGNAL LOST while the unit's signal dies.
- **Perf flags.** `-perf-off bodycam` removes the eye and the key. `-perf-off bodycamfx` shows the view without the footage look.
- **Mounts for the new aircraft models.** The helicopter's nose sight is at (0, .12, .60) and the Warthog's nose at (0, .04, .64).
- **Captures.** The client group `bodycam` runs in the `fbveh` staging: `node tools/fb-shots.mjs --scenario=veh --only=bodycam`. It opens the rifle squad, tank, technical, helicopter, Warthog and recon drone views, two frames each. The second is a window shot, with the overlay.

## Verified

- Player `player_units1`: every script compiled with 0 `error CS`.
- The captures in `D:\Projects\se_scratch\fb\bodycam_shots\a1` show these views working:
  - the rifleman's helmet view, with squad mates and the ruin ahead;
  - the tank commander's hatch, with the gun over the turret roof;
  - the technical's mount;
  - the helicopter's nose sight, banked over the coast;
  - the Warthog's nose;
  - the recon drone's gimbal.
- The log reports a category, kind and eye height for each: infantry eye .88, tank .96, helicopter 3.49.
- The first pass crushed the shadows to near black. The grade is now lifted (`(col - .45) * 1.16 + .457`). Player `player_units2` (`bodycam_shots\a2`) shows the backlit rifle view readable. Its `_b` frames are window captures, so the overlay shows in them: the REC dot, the date and clock, the unit number and type, the exit hint and the eye button.

- Final vehicles-lane pass (2026-12-23, after the HE, body cam, readable and Mire commits): `npm test` 822 tests, 821 passed, 0 failed, 1 skipped. Unity EditMode under the build and editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\vehicles_logs\editmode_final.xml`).

## Round 2 (units and effects, 2026-12-23)

- **Shadow lift** (`BodyCam.shader`). The exposure gets x1.12, then a toe lift (`pow(col, .74) * .94 + .025`), and the footage contrast eases from 1.16 to 1.1. A backlit soldier or ruin keeps its pack, helmet and wall detail instead of going to a black silhouette.
- **Squad-mates at the lens** (`UnitRenderer.BodyCam.cs` `PovTooClose`, called from `UnitRenderer.cs` `AddSquad`). A man within .062 world units (about 1.5 m; the standing eye is .066, about 1.65 m) of the infantry body cam's eye is left undrawn. This uses last frame's eye, for infantry only.
- Captures: `D:\Projects\se_scratch\fb\bodycam_shots\a3` (lift) and `a4` (lift and squad-mate fade).
  - In `a4\bodycam_rifle_b`, the two men ahead read with their packs and helmets, and the man who filled the right edge in `a2`/`a3` is gone.
  - The ruin is still dark against the bright sky, but its walls show.

## Release notes

- New body cam: select one of your units and press the eye on its card (or V) to see the battle through its eyes, from a rifleman's helmet camera, a tank commander's hatch, a gunship's nose sight or a drone's gimbal.
- The body cam looks like real helmet footage: a wide lens, grainy contrasty picture, exposure that catches up slowly, and jolts, blur and whiteout from close blasts. The sound is heard through its microphone. Escape, right click or V returns to command.
- The body cam lifts the shadows, so soldiers, vehicles and walls against a bright sky keep their detail, and squad-mates right beside the camera no longer block the view.

## Handoff

### Design plan
- **Eye button.** When a single unit is selected, add `UiKit.IconButton("eye", ...)` to the single-unit header in `Hud.Selection.cs` `UnitStatusCard` (the `if (single)` branch). Add the hotkey as InputFacade action `bodycam` (Default `V`, WASD scheme `N`), placed after `follow`. To leave the view: Esc (only when the commander is idle; set `commander.EscapeFrame`), right-click, the hotkey, or the eye button again.
- **POV camera** (`Runtime/Camera/BodyCam.cs`, written). It runs inside the normal frame:
  - `Enter(id, store, units)` saves the RTS camera state, sets `rts.UserControl = false`, sets `units.PovUnit`, and sets `UnitRenderer.PovTrueHeights = true`.
  - `BeginFrame` runs right after `rts.Update` in `GameBootstrap.Present`. It sets `rts.Focus` to the unit and `Distance = MinDistance`, so LOD, audio, fx and weather all behave as at the closest zoom. It then places the camera at last frame's pose and calls `ViewLod.Set(eye, 0, false)`.
  - `EndFrame` runs right after `units.Update`. It builds the exact pose from `units.Pov`, which `UnitRenderer.BodyCam.cs` records while drawing the unit:
    - Infantry: a helmet cam on one man of the squad. He is left undrawn. If he falls, the next man takes the camera with a glitch.
    - Vehicles: the commander's hatch on the turret, or the cab or weapon mount.
    - Aircraft: the heli chin sight, a jet's nose cam, or a drone's gimbal.
  - Motion is all in place: gait bob, sway and footfall jolts, a dip on stops, roll in turns, breathing drift, a glance toward incoming fire, eye height by stance and suppression, queued recoil kicks (squad volley, MG burst, tank cannon jolt), blast trauma with blur, whiteout and deafening, an underdamped vehicle mount with engine buzz, and auto-exposure with about 1.2 s of lag.
  - Hooks still to connect:
    - `units.ShotNoted += (s, t) => bodyCam.OnShot(s, t, store)`.
    - `fx.Blast += bodyCam.OnBlast`.
    - Pass `overUi = true` to `commander.Update` while viewing.
    - Exit when the menu opens or the game pauses.
- **Post-process** (not written). Add `Runtime/Effects/BodyCamPost.cs` with these parts:
  - Its own global Volume, priority 100, with weight 1 only while `bodyCam.Active`. It overrides:
    - DepthOfField Off (the atmosphere switches DOF to Gaussian below distance 7).
    - Vignette, FilmGrain, ChromaticAberration and LensDistortion at 0.
    - MotionBlur CameraOnly, Low quality, about 0.35.
    - ColorAdjustments: contrast about +18, saturation about -38, postExposure from `Exposure`.
  - A render-graph pass:
    - Enqueue it from `RenderPipelineManager.beginCameraRendering`, as `Terrain/Shroud.cs` does.
    - Run it at `AfterRenderingPostProcessing` with `requiresIntermediateTexture = true`.
    - Use `Blitter.BlitTexture(ctx.cmd, src, new Vector4(1,1,0,0), mat, 0)` into a texture made with `renderGraph.CreateTexture(GetTextureDesc(src))`, then `resourceData.cameraColor = dst`. I checked these against the URP 17 package source.
  - The shader goes in `Resources/Shaders/BodyCam.shader` (include Blit.hlsl). In order:
    1. Barrel distortion normalised to the corners.
    2. Radial chromatic aberration.
    3. Soft 4-tap sensor blur plus blast blur.
    4. A crushed, contrasty, desaturated grade with a greenish cast.
    5. Luminance-weighted noise.
    6. Vignette.
    7. Whiteout.
    8. Static and tearing lines (`Static`, `Glitch`).
    9. `Black`.
  - The perf flag `-perf-off bodycamfx` skips the pass.
- **Audio** (not written). AudioDirector gets a close-mic mode:
  - The listener moves to `bodyCam.EyeMap`.
  - A listener low-pass and a slight high-pass.
  - The unit's own shots louder; distant ones more muffled.
  - 2D loops: breathing driven by `Breath` (infantry), an interior engine bed by `Speed` (vehicles), footstep crunches on `Steps`, a tinnitus whine on `DeafenAt`/`Deafen`, and static on `StaticBurst`.
  - Synthesize the sounds in a new `AudioSynth.BodyCam.cs`, following the FillWorldCues pattern. They are original, so no licences are needed.
- **Death.** In `BeginFrame`, a unit that is gone, has 0 hp or is garrisoned switches the mode to `Lost`:
  - The camera tips over or lurches, static rises, and the screen goes to 85% black. The HUD should show "SIGNAL LOST" once `LostTime > 0.3`.
  - At 2.1 s, `Exit()` returns to the RTS camera over the unit's last position at the saved zoom. The mode is `Leaving` for a 0.3 s static fade.
- **HUD overlay** (not written). Add `Hud.BodyCam.cs`:
  - Hide the root children (the `SetHudHidden` pattern in Hud.Navigation.cs).
  - Show a REC dot, a unit ID and type line, a timestamp, a fading key hint, an exit eye button and the SIGNAL LOST text. Style them in SE.Hud.uss.
- **Perf flags.** Add `OffBodycam` (`bodycam`: no eye, no hotkey) and `OffBodycamFx` (`bodycamfx`) to `Core/PerfFlags.cs`, using the ParseOff/DescribeOff pattern.
- **Captures.** Add an `fbbodycam` server stage in `server/sim/devFeedbackScenario.js` (an infantry firefight, a tank on a move route, a helicopter on patrol). Hook it in actionGame.js (about line 1167), add `--scenario=bodycam` to tools/fb-shots.mjs, and add a client `Want("bodycam")` group in GameBootstrap.FeedbackShots.cs (TakeFeedbackStage list line 75, RunOf line 119, the block before `fb_done.txt`). Save the output to `D:\Projects\se_scratch\fb\bodycam_shots`.

### Files created or touched
- `Runtime/UI/Icons.cs`: new "eye" icon.
- `Runtime/Military/UnitRenderer.BodyCam.cs` (new): `PovUnit`, `PovFigure`, `Pov` (the `PovMount` struct), `PovTrueHeights`, the `ShotNoted` event, and the RecordFigurePov, RecordVehiclePov and RecordAirPov recorders.
- `Runtime/Military/UnitRenderer.cs`:
  - AddSquad records and skips the POV man, and calls `EndSquadPov`.
  - The POV unit is never frustum-culled.
  - `frameTime` is set.
  - `airEyeOk` is off while `PovTrueHeights` is set.
  - AddVehicle and AddAircraft record the mount.
  - NoteShot raises `ShotNoted`.
- `Runtime/Military/UnitRenderer.Emit.cs`: the GroundPrepass cull skips the POV unit.
- `Runtime/Military/UnitRenderer.Flight.cs`: SetAirZoom does no squeeze while `PovTrueHeights` is set.
- `Runtime/Camera/BodyCam.cs` (new): the controller and motion model described above.

### What works so far
Nothing can be seen in game yet. The pose recording and the camera controller are written but not compiled or wired in.

### Exact next steps
1. Take the BUILD_LOCK and batch-compile (template `D:\Projects\se_scratch\fb\_tools\verify-compile.sh`). Fix any errors in the two new files. The mount offsets in `RecordVehiclePov` and `RecordAirPov` are estimates; tune them from screenshots.
2. Wire it into GameBootstrap:
   - Create `bodyCam = new BodyCam(rts)` in Awake.
   - In Present: `BeginFrame` after `rts.Update`, `EndFrame` after `units.Update`.
   - After `atmosphere.Update`, override the fog in the POV view (start about 1.5, end about 90).
   - Subscribe the ShotNoted and Blast events.
   - Call `Reset` in ShowMenu.
3. Add the InputFacade action, the eye button in Hud.Selection.cs, and the Hud.BodyCam overlay.
4. Write BodyCamPost.cs and BodyCam.shader, then the PerfFlags entries.
5. Add the audio close-mic mode and AudioSynth.BodyCam.cs.
6. Build the capture scenario, take shots, and iterate on the look. Check near-clip, tree impostors and the fog of war at ground level.
7. Run `npm test` and Unity EditMode once, then add release notes.

