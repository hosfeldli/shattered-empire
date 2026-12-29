# Lane music (fb/music, 2026-12-28)

User: "use a local open-weight open source model for more music generation for better in game music, also find and use
good audio, with spatial effects and music that matches the battle and the part of the map you're looking at" and "For
music and audio, remember, this isn't commercial and it's just for me and friends."

Base 7c8f50ea. Status per item below; numbers in **Verification**.

## Item 1: generated music (ACE-Step 1.5, local GPU)

- **Model: ACE-Step 1.5**, the 2B `acestep-v15-sft` DiT (MIT licence), DiT-only (the 5 Hz planning LM is not loaded),
  on the RX 7600 XT through **ROCm 7.2 PyTorch for Windows** (AMD's `torch-2.9.1+rocmsdk20260116` wheels; the card works
  natively as gfx1102). Why: of the open-weight music models it is the best for full-mix instrumental quality and
  long durations (10-600 s), it has an official Windows ROCm path, and the 2B SFT DiT fits the disk budget. MusicGen
  (mono 32 kHz, 30 s windows, CC-BY-NC weights) and Stable Audio Open (47 s cap, better at effects than score) are
  weaker for a looping orchestral score; the XL 4B DiT is 20 GB of weights (over the disk budget).
- Install, self-contained under `D:/Tools/musicgen/` (no system Python or PATH change): `uv` 0.14, uv-managed CPython
  3.12.16, a venv, the ROCm SDK core + custom-libraries wheels (the 6.2 GB devel SDK removed: not needed for inference),
  torch/torchaudio ROCm, ACE-Step 1.5 checkout (`ace/`), checkpoints `vae`, `Qwen3-Embedding-0.6B`, `acestep-v15-sft`.
  Note: `uv pip` rejects the ROCm core wheel (an entry point named `amdclang++`), so that one wheel goes through pip.
- Generation: `tools/music/acestep_generate.py` (plan `tools/music/score-plan.json`: 20 layers with caption, BPM, key,
  length), 50 steps, guidance 6, seeds 1000/1037/1074…, run in batches by `D:/Tools/musicgen/run_batch.sh` under
  BUILD_LOCK through low.ps1.
- Selection and mastering: `tools/music/master-score.mjs` measures every candidate (EBU R128 I/LRA/true peak via ffmpeg
  ebur128, clipped samples, low/mid/high band balance), builds a bar-aligned loop (seam where the band envelopes on
  both sides match best, one-bar equal-power crossfade), then checks the loop itself: near-silence inside it, the level
  jump across the wrap over 100 ms and over 1 s (a bar dropping out at the seam). It ranks, and
  masters the keepers to per-layer targets (calm -19, tension -17.5, battle -16.5/-15.5/-14.5, menu -16, recap -16.5,
  stingers -15 LUFS; -1 dBTP limiter), Ogg Vorbis q4 → `Runtime/Resources/Audio/Score/sc_*.ogg`, with
  `Score/score-report.json` (every candidate's numbers, seed, why kept or dropped).
- **Committed** (not git-ignored): ACE-Step is MIT and the outputs are ours; 23 Ogg files, 19 MB in all.
- Run: 60 candidates (3 seeds × 20 layers), 4038 s of GPU generation (≈ 77-93 s per 90-110 s track, 7-30 s per
  stinger) plus ~16 s model load per batch, in 6 batches between other lanes' Unity jobs (17:32-19:21). The kept takes
  (FLAC) stay in `D:/Tools/musicgen/out/kept/`; the other 37 were deleted. To re-master:
  `node tools/music/master-score.mjs <dir with the flacs>`, then `node tools/music/write-credits.mjs`.

| Track | Layer | Seed | Loop | Loudness / true peak |
|---|---|---|---|---|
| sc_menu_theme, _b | title screen | 1037, 1000 | 60 s, 90 s | -16.0 / -1.3, -16.1 / -2.8 |
| sc_calm_plains, _b | calm, plains | 1037, 1000 | 57 s, 69 s | -19.1 / -5.3, -19.1 / -5.1 |
| sc_calm_forest | calm, forest | 1037 | 79 s | -19.0 / -5.9 |
| sc_calm_highland | calm, highland | 1000 | 80 s | -19.1 / -7.2 |
| sc_calm_frost | calm, frost | 1074 | 56 s | -19.1 / -3.7 |
| sc_calm_ash | calm, ash | 1037 | 78 s | -19.0 / -4.7 |
| sc_calm_home | calm, own base | 1037 | 60 s | -19.0 / -3.9 |
| sc_tension | tension | 1037 | 56 s | -17.5 / -1.7 |
| sc_battle_low | battle low | 1000 | 61 s | -16.5 / -3.6 |
| sc_battle_med, _b | battle medium | 1000, 1037 | 70 s, 68 s | -15.6 / -1.1, -15.6 / -1.0 |
| sc_battle_high | battle high | 1000 | 60 s | -14.5 / -1.1 |
| sc_mire_calm / _tension / _battle | Mire set | 1037, 1037, 1074 | 80, 71, 51 s | -19.0, -17.5, -14.6 |
| sc_recap | recap / cinematic | 1000 | 82 s | -16.6 / -4.5 |
| sc_victory, sc_defeat | stingers | 1037, 1000 | 14 s | -15.1, -15.0 |
| sc_sting_wave / _breach / _captured | stingers | 1000 | 10 s | -15.1, -15.0, -15.0 |
- Existing tracks kept: the CC0 calm/combat/menu/intro tracks and the Workshop score still play (menu rotation, the
  intro, and the whole old calm/combat pair whenever the generated layers are missing).

## Item 2: recorded effects (freesound)

- `tools/freesound-fetch.mjs` + `tools/freesound-plan.json`: searches freesound's public pages per sound group, keeps
  CC0 / CC BY / CC BY-NC, downloads HQ previews with metadata (to `D:/Projects/se_scratch/fb/music_dl/fs`, not in git).
- Picks by measured level, clipping and band balance (`music_dl/analysis.txt`), edited by
  `tools/music/prepare-world-audio.mjs` (transient-aligned, 35 Hz HP, pitch variants, mono for positional, loudness
  matched to the existing pools, -1 dBTP, crossfaded loop seams) → 45 clips in `Audio/Recorded/` (2.8 MB), recipe and
  SHA-256 per output in `Recorded/world-edits.json`; credits in `Audio/SOURCES.md` and `Audio/Credits.txt` (in-game
  Credits) via `tools/music/write-credits.mjs`.
- What changed: rocket/missile launches (`launch` was one blast), flares (were the launch blast), far booms (new),
  artillery takes in the `cannon` pool, real incoming-shell whistles (were synthesized), Mire creature screeches, growls
  and hisses (mixed with the synthesized calls), building-site hammering/drills/welders (were synthesized), a recorded
  cheer beside the synthesized ones, jet flybys, a rotor loop, a track-squeal loop, a recorded distant-battle bed (was
  synthesized) and a birdsong bed.
- Not done: Sonniss/BBC bundles (multi-GB downloads, disk is tight); freesound originals need a login, previews are used.

## Item 3: spatial audio and adaptive music

- `AudioDirector.Music.cs` (new): the adaptive score. Layers calm (per region: plains, forest, highland, frost, ash,
  your base), tension, battle low/medium/high, and the Mire set (calm, tension, battle). Intensity is view-local (`BattleView`, the
  effects heat within ~0.4 of the camera distance, tighter than the rumble bed's `BattleNear`): the
  effects' battle heat around the focus, the combat sounds played weighted by distance to the view, losses near the
  view (yours count 2x), hostile troops inside the view (a tension floor), the Blight's nearness. Climb after 0.4-1.5 s
  over a threshold, fall only after 12 s on the layer and 8 s well below it (then a step every ~6 s while the view stays
  quiet). Two decks crossfade (about 3 s up, 6 s down);
  a layer revisited within two minutes resumes where it was left.
- Stingers (`Stinger(kind)`): victory, defeat, wave (Blight wave starts), breach (a wall piece falls near the view),
  captured (you take a site near the view); they duck the score; victory/defeat end it.
- **cinecam hook**: `AudioDirector.RecapMusic(bool on, float intensity = 1)` plays `sc_recap` over the score and hands it
  back; `ScoreOverride(string playlist, float gain)` for any other layer (e.g. "sc_battle_high"); `ScoreState` for
  diagnostics. cinecam can call these from its recap without touching the music code.
- Spatial: a reverb zone at the listener by region (City / Forest / Mountains / Quarry / Plain; off zoomed far out and
  in menus; `-perf-off audioreverb`), far sources send more to it; street-canyon occlusion (more top cut for far sources
  in towns); big events beyond the close reach (blasts, guns, collapses) come back as muffled far booms after the travel
  time, out to 420 units; a per-sound voice cap (7 rifles/MGs, 5 others, 3 far booms) on top of the 28-voice pool with
  priority stealing; 2D music/UI/body-cam/Blight beds kept dry.
- Settings: Master, Effects, Ambience and Music sliders already existed (SettingsView) and drive everything here.

## Verification
- Unity player build (Mono, 0 errors) → `D:/Projects/se_scratch/fb/player_music/`; EditMode `SE.Tests.AdaptiveScoreTests`
  3/3 passed (climb/hold/fall hysteresis, a fight 300 units away stays at tension or below, recap override).
- `node --test test/*.test.js`: 1033 tests, 1032 pass, 0 fail, 1 skipped; `npm run test:load`: 1/1 pass.
- Captures (`-music-shots DIR -music-scene menu|war|mire`, mix recorded at the listener, video from the window; default
  slider levels, master 100 % music 40 %) in `D:/Projects/se_scratch/fb/music_shots/`:

| Clip | Length | Mix loudness | Peak | Score layers seen |
|---|---|---|---|---|
| menu.mp4 | 25 s | -27.7 LUFS | -13.9 dBFS | menu theme |
| war_quiet.mp4 | 25 s | -31.2 LUFS | -18.0 dBFS | battle low → tension (stepping down, troops near) |
| war_pan_to_battle.mp4 | 20 s | -29.7 LUFS | -12.8 dBFS | tension → battle low → battle medium |
| war_battle.mp4 | 30 s | -27.2 LUFS | -8.8 dBFS | battle medium → battle high |
| mire_mire_wave.mp4 | 35 s | -24.3 LUFS | -4.7 dBFS | Mire battle (wave 5, ~7,800 creatures on the field) |

  Each clip is under 3 MB. The sandbox map is small, so its "quiet" ground is about 33 units from the fight; the pan
  still shows the climb with the view-local measure (view heat 0.00 → 2.9 over the pan).
- The game's whole mix is quiet at default levels (music slider 40 %, score factor 0.30 × 1.5): the menu theme lands
  near -28 LUFS. Not changed here: it is the Settings default; the score's relative levels are what this lane set.

## Merge notes
- Shared files touched minimally: `GameBootstrap.cs` (hooks: hostility callback, MyCiv/MireMatch per frame, victory/
  defeat stinger, captured/breach stingers, Loss calls in `kill`, music-shots start), `GameBootstrap.Air.cs` (flare
  sound key), `GameBootstrap.Horde.cs` (wave stinger, MireNear), `PerfFlags.cs` (`OffAudioReverb`), `HordeAudio.cs`
  (recorded takes join synthesized pools; dry 2D sources).
- cinecam may want recap music: use `RecapMusic` above; no conflict expected unless it edits `AudioDirector.cs`.

## What to check in Play Mode
- Menu: the generated main theme opens the title screen.
- A sandbox battle: quiet ground plays the region's calm layer; panning to the fight climbs to tension then battle in a
  few seconds; leaving it, the battle layer holds ~20 s before stepping down.
- Blight: near the mass the Mire set takes over; a wave start plays the wave stinger.

## Release notes
### Interface
- New music: a generated orchestral score that follows the fight you are looking at, calm themes per region and for your own base, tension and three battle intensities, and a darker set for the Mire.
- Stingers mark the big moments: victory, defeat, a Blight wave, a wall breached near you, a site you take.
### Visuals
- (none)
### Gameplay
- (none)
### Fixes
- Better sound: real rocket and missile launches, flare pops, artillery, incoming-shell whistles, building-site tools, jet flybys, a distant-battle bed and birdsong, all credited in Settings.
- Space in the mix: reverb that matches towns, forests and mountains, muffled far explosions heard from across the map, and a voice cap so huge battles no longer pile up into clipping.
### Mire
- The Mire's creatures now screech, growl and hiss with recorded voices mixed into their calls.
