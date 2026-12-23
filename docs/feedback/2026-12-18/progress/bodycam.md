# Body cam lane (WIP, wound down 2026-12-23)

User request: "start an agent on making the cinematic cam that should have that body cam look and feel and be available when you click on a unit an eye should appear to see their view".

Status: **work in progress, not wired into the game, and not compiled yet** (no Unity batch compile was run: the lock was held and the worktree has no Library). Every change does nothing unless `UnitRenderer.PovUnit > 0`, and nothing sets it yet, so the RTS view is unchanged.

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

## Release notes
(none yet: the feature is not player-visible)
