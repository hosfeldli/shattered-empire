# intro: the trailer plays before the title screen

Lane `fb/intro`, worktree `D:/Projects/se_scratch/fb/intro`, from 0.15.0 (fb64a67). Server code is unchanged.

User ask: when the game starts, play the new trailer full-screen before the title screen.

## What changed

- `Runtime/App/IntroPlayer.cs` (new) does the following:
  - On an ordinary launch it plays `StreamingAssets/Intro/intro.mp4` through a `VideoPlayer` into a RenderTexture. The texture is shown in its own UI Toolkit panel (sorting order 1000, above the HUD and the menu) on black, scaled to fit, so any aspect ratio is letterboxed or pillarboxed.
  - While the intro covers the screen, the mouse cursor is hidden and the overlay takes all clicks.
  - The menu world and the title screen build behind the intro, so the boot is not held up. The video is prepared at `Start` and starts once the boot's heavy frames are over (ten frames under 50 ms, or at the latest 4 s after it is ready). The main camera rests while the opaque video plays and wakes 2 s before the end, so shaders warm up under the last frames.
  - **Skip:** any key (Alt or Windows held excluded, so Alt+Tab doesn't skip), any mouse button, or any gamepad or joystick button. It reads the Input System and also the legacy input manager; both are enabled. The skip is a 0.28 s fade.
  - **Hint:** "Press any key to skip", small and at 55 % opacity at the bottom right, fades in from 1.0 s to 1.6 s.
  - **End:** a 1.1 s cross-fade into the live title screen, whose entrance animation replays. The skip key does nothing in the menu (`Hud.Update` waits for `IntroPlayer.Blocking`).
  - **Audio:**
    - During the intro, `AudioListener.volume` is 0, so the menu world's ambience is silent. The trailer's AudioSource ignores the listener volume.
    - Trailer volume = Master × min(1, Music / 0.4): the default Music setting (40 %) plays it at full level, and Music at 0 mutes it.
    - At the handoff the trailer's sound is already over (or, on a skip, cut within a few frames). The listener then fades back in, and the title theme starts from silence (`AudioDirector.ScoreHeld`), so the two never overlap.
  - Clock: `UnscaledGameTime`. On the default DSP clock the Windows player dropped 885 of 4110 frames; on this clock it drops 5 (see Checks).
  - Cleanup: after the fade, the VideoPlayer is stopped, the RenderTexture is released and destroyed, and the PanelSettings and the GameObject are destroyed (log line "SE intro: released").
  - If the file is missing, fails to load (`errorReceived`), isn't prepared within 8 s, or stalls for 3 s, the game goes straight to the title screen with one `SE intro:` log line and no dialog.
- When the intro does not play (the reason is logged as `SE intro: not played (...)`):
  - Settings › Display › "Play intro video on launch" is off (`GameSettings.IntroVideo`, PlayerPrefs `se.set.introVideo`, on by default; "Restore defaults" on Display turns it back on).
  - The game runs with `-no-intro`, or in batch mode.
  - The game runs in the editor, so the trailer showcase and Play Mode never see it. `Showcase.Start` and `StartMatch` (for example, a Steam invite accepted during the intro) also end it at once.
  - Any `-mode` is given. This covers stress, `-fb-shots` / `-release-shots` / feedback captures (they set a mode) and matches.
  - The run is automated: `-no-ui -perf -review -release-shots -fb-shots -fb-only -shots -audio-probe -battle -bench -whats-new`, or any option starting with `perf- stress- review- fb- showcase`.
  - `tools/fb-shots.mjs` and the other capture tools are unchanged and never see the intro. `tools/startup-time.mjs` launches without a mode and does see it, but its "world ready" mark is unaffected because the world builds behind the video.
- Developer options: `-intro` forces it, `-intro-shots DIR` saves four proof frames, `-intro-url PATH` plays another file, `-intro-clock dsp|game|unscaled` sets the clock, and `-intro-trace` logs the video and audio clocks every 2 s.
- `LaunchOptions.Keys` (new) lists the given options.
- `Packages/manifest.json` and `packages-lock.json` add the built-in `com.unity.modules.video`.
- `.gitignore` adds `unity/Assets/StreamingAssets/Intro/`, `unity/Assets/StreamingAssets/Intro.meta` and `unity/Assets/StreamingAssets.meta`.

## The video (git-ignored, shipped in builds)

The trailer's music ("Ashes of Valor", AI Music free tier) must stay out of the public repository, but builds shared among friends may carry it. This follows the Workshop (Asset Store) precedent. The file is `unity/Assets/StreamingAssets/Intro/intro.mp4`. Unity copies StreamingAssets verbatim into `ShatteredEmpires_Data/StreamingAssets/Intro/intro.mp4`.

| | |
|---|---|
| Master | `D:/Projects/se_scratch/trailer/final/ShatteredEmpires_trailer_0.14.mp4` (1080p60, 68.5 s, 292 MB, 36.5 Mbit/s) |
| Encoded | 60,983,130 bytes (58.2 MB), 68.5 s |
| Video | H.264 High 4.2, yuv420p, 1920x1080, 60 fps, two-pass about 6.9 Mbit/s (maxrate 11.2), keyframe every 2 s, bt709 |
| Audio | AAC-LC 48 kHz stereo 192 kbit/s, `+faststart` |
| Quality | SSIM against the master: Y 0.934, all 0.949. Side-by-side crops look the same apart from slightly softer film grain. 30 fps at 6 Mbit/s (50 MB) had no advantage once the 60 fps playback was smooth, so it stays at 60 fps. |

**Regenerate** (for example, after a new trailer cut), in one step:

```
node tools/make-intro-video.mjs [master.mp4] [--out PATH] [--fps 60|30] [--kbps 7000] [--ffmpeg PATH]
```

With no arguments, it reads the 0.14 master above and writes `unity/Assets/StreamingAssets/Intro/intro.mp4`. It uses `D:/Tools/ffmpeg/ffmpeg.exe` when present, otherwise `$FFMPEG` or `ffmpeg`. Then build the player as usual. The file never shows in `git status`, which `git check-ignore -v` confirms.

**Release builds** come from the main checkout (`D:/Projects/shattered_empires`, editor menu "Shattered Empires/Build Windows x64"). The file must exist there as `D:/Projects/shattered_empires/unity/Assets/StreamingAssets/Intro/intro.mp4`: copy it from this lane, or run the script in the main checkout. Lane and CI builds without it simply open on the title screen.

## Checks (Windows player `D:/Projects/se_scratch/fb/player_intro`, Mono, windowed 1920x1080)

Frames are in `D:/Projects/se_scratch/fb/intro_shots/`:

- `1_intro_playing.png`: the intro playing, before the hint.
- `2_skip_hint.png`: the hint shown, bottom right.
- `3_handoff.png`: halfway through the cross-fade at the natural end; the trailer ends on black.
- `4_title.png`: the title after the intro.
- `5_click_skip_handoff.png`: the cross-fade after a click skip.
- `6_title_after_key_skip.png`: the title after a Space skip; no menu action fired.

Logs are `run_*.log` in the same folder. `run.sh`, `skip.ps1` and `setting.ps1` are the drivers.

| Check | Result |
|---|---|
| Full play | 68.5 s. 4105 of 4110 video frames shown, 5 dropped. 143 fps, 0 frames over 34 ms, worst 28 ms. Picture against sound clock stays within −50 to +34 ms; the 2 s trace stays inside about 20 ms of the DSP clock throughout (`run_final.log`, `run_trace.log`). |
| Before the clock fix | DSP clock: 3094 shown, 882 dropped. Direct audio output and a 60 fps cap made no difference; only the clock did. |
| Skip on a key (Space, injected) | "skipped after 0.7 s", title live 0.28 s later. The Space didn't reach the menu. |
| Skip on a click (injected) | "skipped after 0.5 s". |
| Setting off (PlayerPrefs set to 0, then removed again) | `SE intro: not played (setting off)`; the title opens directly. |
| `-no-intro` | `not played (-no-intro)` |
| Missing file (moved away) | `not played (no video at …/StreamingAssets\Intro/intro.mp4)`; the title opens directly. |
| Undecodable file (`-intro-url` to random bytes) | `could not play: VideoPlayer cannot play url …`, then "released"; the title opens with no dialog. |
| `-mode stress` | No intro: the stress scene starts at once ("world ready (Stress)"). |
| `-fb-shots` | No intro (the capture sets its mode first). |
| In the build | `player_intro/ShatteredEmpires_Data/StreamingAssets/Intro/intro.mp4`, 60,983,130 bytes. |

Notes:
- Input was injected with `keybd_event` / `mouse_event`. The Input System ignored injected input, which is why the legacy input manager is read too. Real keyboards, mice and pads go through the Input System path.
- From `Start`, the picture starts after about 4 to 5 s of black. Preparing takes 2 to 3 s during the boot frames, then it waits for smooth frames. Without the intro, the title appears at the same moment the video now starts.
- The Settings toggle was not captured in a screenshot. It is a standard `UiKit.SettingRow` + `UiKit.Switch` under Display.

`npm test` (lane, once at the end): 930 passed, 1 skipped, 0 failed of 931, plus the load test 1/1. Server code is untouched.

## Release notes
- The game now opens with the new trailer, full-screen before the title screen. Press any key, click or press a controller button to skip straight to the menu.
- The trailer follows your Master and Music volume, and the title music fades in after it ends.
- Turn the opening trailer off under Settings › Display › "Play intro video on launch". The -no-intro launch option also skips it.
