# Blightaudio lane (2026-12-20): the Blight's sound leak, and a new swarm sound

Branch `fb/blightaudio`, worktree `D:/Projects/se_scratch/fb/blightaudio`, from `feature/unity-client` 7353abf (0.10.0).
Client only; the server is untouched.

User report: "After a blight game the blight noise stays playing in the background even after starting a regular game,
also find a new noise for the blight."

## 1. The leak

### Root cause

`HordeAudio` (0.10.0) owned three non-positional sources on a `DontDestroyOnLoad` object that lives for the whole
session: the wave horn, the tension bed and the **chorus** (an 8 s loop of synthesized screeches and growls whose level
followed the live count). `GameBootstrap.PresentHorde` drove them every frame:

- in a Blight match it called `hordeAudio.Update(pressure)` (the bed) and `hordeAudio.Chorus(mass)` (the chorus);
- outside one (the menu, a normal match, any phase but Playing) it called only `hordeAudio.Update(0, 0, dt)`.

So once a Blight match was over or left, the bed faded out but **nothing ever lowered the chorus again**: its loop kept
playing at the level it last had, through the menu and into every later match, until the game was closed.
`Silence()` on the server's `over` stopped it once, but the next frame (still Playing, the horde state still active)
`Chorus()` started it again, and leaving the match never called anything. The horde state itself was only cleared by
the next match's `welcome`.

### Fix: one teardown on the match lifecycle

- **`HordeAudio.Reset()`** stops every source it owns (horn, bed, both swarm loops) and zeroes every level and loop
  volume at once. **`HordeAudio.Fade(dt)`** fades all of them (not only the bed) while no Blight match is shown.
- **`GameBootstrap.EndMatchAudio()`** (GameBootstrap.Horde.cs) is the one teardown path: it forgets the last match's
  Blight (`ResetHordeMatch`: state, drawn creatures and ground, `HordeAudio.Reset`) and calls the new
  **`AudioDirector.ResetMatch()`**. It runs from `ShowMenu` (match over and left, lobby closed, back to the menu) and from
  `StartMatch` (any new match, with or without the Blight). `ResetHordeMatch` also runs on every `welcome`.
- On the server's `over` the Blight's sound stops and stays silent under the end card (`hordeOver`, cleared by the next
  welcome), for every match end, not only the Blight's own defeat card.
- `PresentHorde` calls `Fade` outside a Blight match, so even a horde state that lingers without a lifecycle event
  cannot hold a loop open.

### Other match-scoped audio checked

`AudioDirector`'s beds (wind, rain, river, fire, fire_large, construction, industry, storm, heavy rain, coast, the distant
battle, dread) are recomputed every frame from the current world and faded toward that target, so they do not latch the
way the chorus did; the fire and battle beds read the effects' emitters and hot spots, which `fx.ClearPersistent()`
clears on every welcome (the menu's included). What could still carry over was a few seconds of fade, plus one-shots
and engines still sounding. `AudioDirector.ResetMatch()` now stops every voice and engine, drops the match-only beds
(battle, fire, fire_large, industry, construction, storm, heavy rain) to zero at once and clears the battle heat and the
ducking. The beds keep playing at zero volume, as they were designed to, and fade back in from the new world.

### Tests

`unity/Assets/ShatteredEmpires/Tests/BlightAudioTests.cs` (EditMode):

- `ResetStopsEveryBlightSourceAndZeroesTheLevels`: drives the bed and both swarm loops up for 6 s and sounds the horn,
  then `Reset()`: every level is 0, no source plays, every loop volume is 0, and the horn keeps its volume for the next
  match.
- `FadeOutsideABlightMatchSilencesTheSwarmToo`: the 0.10.0 path. After a match, 20 s of `Fade` bring the bed and both
  swarm loops to 0 and pause them (in 0.10.0 the chorus never moved).
- `SwarmIsARoarFromAfarAndClicksUpClose`: the clips load from Resources and are mono; a dense distant tide plays the far
  loop and no near loop; up close the near loop leads; a thin horde is quieter than a dense one; then `Reset` silences all.

### Player run (`-audio-probe`)

`GameBootstrap.AudioProbe.cs` adds a dev launch option, `-audio-probe FILE` (inert without it). It starts a sandbox with
the Blight (the `fbmire` staging: a 15,000-creature Mire tide and the Worm), lets it run, moves the view onto the nearest
mass, leaves to the menu through `ShowMenu` (the path the Leave button and the post-match screen take), then starts an
ordinary sandbox battle. At each step it logs every playing, audible AudioSource. The run used a non-development Windows
player built from this branch (`D:/Projects/se_scratch/fb/player_blightaudio/`) against a local server from this
worktree; the full log is `D:/Projects/se_scratch/fb/blightaudio_logs/probe1/audio-probe.txt`.

| Step | Blight sources (bed / far / near) | Audible sources |
| --- | --- | --- |
| Blight match, starting view (6,375 alive) | playing at 0.056 / 0.014 / 0.068 | 38 (battle, chitters, the Worm's dive) |
| Blight match, at the nearest mass | playing at 0.054 / 0.009 / 0.069 | 42 (crunches, chitter shriek, Worm eruption) |
| Menu, 0.5 s after leaving | **all stopped, volume 0, levels 0** | 5: the menu music, wind, and the menu world's tanks and industry |
| Menu, 6.5 s after leaving | all stopped | the same 5 |
| Normal match, 2 s in | all stopped | 11: engines, wind, forest, the calm score; 0 voices |
| Normal match, 20 s in | all stopped | 42: the new battle's guns, blasts, fires, battle bed |

No Blight source was alive or audible after leaving, and nothing from the Blight match (its voices, its fire and battle
beds) reached the menu or the next match. (The absolute volumes are low because this machine's saved master volume is
low; the ratios are what matters.) I did not build a 0.10.0 player for a before run: the cause is plain in the code, and
`FadeOutsideABlightMatchSilencesTheSwarmToo` pins the 0.10.0 path.

## 2. The new Blight sound

### What it was

All procedural (`HordeAudio`, original synthesis): the chorus loop of 26 synthesized screeches and growls (FM chirps
and sawtooth growls, low-passed at 2.4 kHz), a tension bed (41 Hz drone, heartbeat, a little chitter), and one-shots
for screech, growl, a **wet squelch** (`blight_wet`, a filtered noise burst with a falling 120 Hz tone, played on every
Blight hit and death), spit, roar and so on. The Worm used the colossus roar, the generic blast and the tremor. Measured
from a port of the synthesis: the chorus as played at full level was -31.2 LUFS (peak -11.4 dBFS), the bed -27.3 LUFS;
the squelch had a 100 ms RMS of -13.6 dBFS, the roar -9.2 dBFS.

### What it is now

Built by `tools/blight-swarm-audio.mjs` (committed, deterministic, checks each source's SHA-256) into
`unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded/blight_*` with `blight-edits.json` beside them:

| Clip | What | Length | Level |
| --- | --- | --- | --- |
| `blight_swarm_far` | the tide from afar: ~950 leg-scrabbles a second swelling and sinking with a slow heave (1.7 s and 0.55 s random swells), air-softened (low-passed 4.2 kHz), over a dry grinding churn (grains pitched down 3-5x) and a 42-140 Hz rumble | 16 s seamless loop | -20.4 LUFS, peak -3.1 dBFS |
| `blight_swarm_near` | close up: single scrabbling legs (3-7 taps 14-38 ms apart, ~8.5 a second), single clicks, short carapace rasps, over a thin bed of the mass a little further off | 12 s seamless loop | -25.5 LUFS, peak -3.9 dBFS |
| `blight_chitter_0..3` | two stridulating click-trains (24-34 pulses/s) and two shrieks (the train speeds from 28 to 120 pulses/s into a rasping buzz while its resonance rises) | 0.3-0.8 s | peak -3.2 dBFS |
| `blight_crunch_0..3` | a carapace cracking: a cluster of dry taps, a lower crack, a short dry knock; replaces the wet squelch on every hit and death | 0.34 s | peak -1.4 to -1.8 dBFS |
| `blight_worm_leap_0/1` | the Worm rising and leaping: a dense grinding mass heaving up (its low-pass opening 400 Hz to 2.6 kHz), a rising sub swell, bodies skittering off the flank, a tearing rasp at the top | 2.6 s | -16.8/-17.8 LUFS, peak -1.1/-1.4 dBFS |
| `blight_worm_dive_0/1` | the Worm striking and diving: a crushing crack of 45 shell grains, a sub thump (58 to 26 Hz), the grind sinking away under the ground (low-pass closing 2.6 kHz to 220 Hz) | 2.4 s | -22.1/-22.6 LUFS, peak -1.1/-1.7 dBFS |
| `blight_worm_erupt_0/1` | the Worm bursting out: the grind rising muffled under the ground, a burst of cracking shell and earth with a sub thump, bodies spilling away | 2.8 s | -19.6/-20.3 LUFS, peak -1.1/-1.2 dBFS |

Nothing in them is wet. The grains are cut from the recordings only where a transient falls 12 dB within 22 ms and its
zero-crossing rate puts its energy above 1.6 kHz (clicks and taps, not slides or squelches), and they are high-passed at
500 Hz before use; everything else is synthesized chitin clicks (a noise tick through two shell resonances, 2.2-5.2
kHz), rasps (180-420 micro-clicks a second through a 2-4 kHz resonance) and filtered brown-noise rumble.

**Measured character** (`showspectrumpic`, a band-energy and onset script): the far loop's energy is 12% under 300 Hz,
43% at 300-1500 Hz, 35% at 1.5-6 kHz and 9% above, crest 18 dB, no isolated onsets (a continuous roar that heaves);
the near loop's is 3/28/40/29%, crest 23.6 dB, 5.4 distinct onsets a second with a median 20 ms decay (single clicks).
For comparison the old chorus was 9/56/20/15% with 500 ms decays (sustained screeches). The crunch peaks 4 dB lower in
100 ms RMS than the old squelch (-17.2 against -13.6 dBFS) but is clicky, so it reads as loud; the Worm one-shots sit
about 2 dB under the old roar (-10.7 to -11.2 against -9.2 dBFS RMS).

### How it plays

- `HordeAudio.Swarm(density, closeness, distance, pan, master)` drives both loops every frame of a Blight match:
  - density = the live count against a big horde (as the old chorus used);
  - the nearest threat mass decides the rest: closeness = 1 within 5 units of the view's focus, 0 at 40, times a zoom
    factor (1 at a camera distance of 12, 0 at 82); distance thins the far roar (to 40% at 120 units);
  - far gain = density x distance factor x (1 to 0.6 with closeness); near gain = sqrt(density) x closeness. So a dense
    tide far away is the rolling roar, and close up the single scrabbles lead with the roar still under them;
  - both pan toward the mass (the far loop only half as much), with a slight pitch rise with density;
  - level: the effects volume (it was the music volume for the chorus). Playback gains 0.37 (far) and 0.62 (near) put
    the far tide at full strength near -29 LUFS, about 2 dB over the old chorus, and the near layer at full closeness at
    about the same loudness.
- Every 0.2-6 s (more often the denser and closer the mass) a chitter or shriek plays positionally from the nearest mass.
- `blight_wet` now resolves to the crunch clips; `blight_blast` lost its wet layer.
- The Worm: rise plays the leap; impact the dive (with the blast at 0.55 under it); erupt the eruption (with the tremor
  at 0.6); its death the dive with the roar at 0.7.
- Import: `RecordedAudioImport` streams `blight_swarm_*` like the ambience loops (Streaming, load in background, no
  preload); the one-shots decompress on load. All Vorbis q0.85, mono files, `forceToMono` off (it would normalize).

### Sources and licences

All four are CC0 1.0 on freesound.org; the licence was checked on each sound's page, and the files used are the
freesound HQ previews (downloaded each into its own folder under `D:/Projects/se_scratch/blightaudio_dl/`, outside the
repo; only the derived clips are committed). Listed in `Resources/Audio/SOURCES.md` and the in-game credits
(`Resources/Audio/Credits.txt`), with SHA-256 in `blight-edits.json`.

| Source | Author | Link |
| --- | --- | --- |
| crab walking | stuniverso | https://freesound.org/people/stuniverso/sounds/761559/ |
| BS _Swarm of roaches.wav | szczur_banshee | https://freesound.org/people/szczur_banshee/sounds/380769/ |
| bug legs tapping | c64cosmin | https://freesound.org/people/c64cosmin/sounds/828623/ |
| Claws on smooth rock.wav | magzlurban | https://freesound.org/people/magzlurban/sounds/506687/ |

Also downloaded and inspected but not used: "Pile of Bugs" (TravieDoodle, clipped preview, a dense noise wash),
"Critters creeping" (jhumbucker, tagged as designed gross-out foley, risk of a wet layer), "Cockroaches scurrying and
scratching" (ThabzMalik, -57 LUFS with handling noise), "Skittering bugs" (Mendenhall02, a 4 s hiss), "Bug Insect Swarm"
(shatterstars, wing buzz). No Sonniss, no CC-BY, no NC or ND material.

**The user should listen to these and judge.** I cannot hear audio: everything above is judged by spectrograms, band
energies, onset counts and loudness against the old mix. Regenerate with different seeds or mix weights in the script if
a layer is wrong; the playback gains are the two constants at the top of `HordeAudio`.

## Test results

- **Unity compile** (6000.3.28f1, batch, `-projectPath D:/Projects/se_scratch/fb/blightaudio/unity`, Workshop assets
  copied from the main checkout and not committed): 0 errors, no warnings in the files touched here.
- **EditMode**: 10 tests, 9 passed, 0 failed, 1 skipped (the existing ignored CoreTests case). The first run caught a
  bug in my own `Reset` (it zeroed the horn's fixed one-shot volume, which would have silenced the wave horn in the next
  Blight match); fixed, and the test now checks the horn keeps its volume.
- **Windows player build** (`BuildScript.BuildWindows`): success, then the `-audio-probe` run above.
- **npm test**: not run; the server is untouched.
- `unity/ProjectSettings`, `SE_URP.asset` and `UniversalRenderPipelineGlobalSettings.asset` were restored with git
  checkout after each batch run.

### Open issues

- Nobody has listened to the new sounds yet. The user should play a Blight match (and a Mire match with the Worm) and
  judge the swarm, the chitters, the crunch and the Worm. The mix weights and seeds are in
  `tools/blight-swarm-audio.mjs`; the playback gains are `FarGain`/`NearGain` in `HordeAudio`.
- The swarm's density is the live count against half the horde's cap, as the old chorus used. In a Mire match with a
  very high cap a big tide may read as "half dense"; tune there if the Mire sounds thin.
- Other Blight one-shots are still the 0.10.0 synthesis (screech, growl, spit, roar, rise, burn, slam). Rise and spit
  have gurgling or retching parts; replace them the same way if they still read as liquid.
- `-audio-probe` is a dev option left in the client (like `-fb-shots`); it does nothing unless passed.

## Release notes

**Fixes**
- The Blight's swarm no longer keeps playing after a Blight match: its sound now stops when a match ends, when you leave it and when a new one starts, so the menu and your next normal match are quiet.
- Leaving any match now silences its leftover battle, fire, engine and storm sounds at once instead of letting them fade over the menu.

**Visuals & audio**
- The Blight has a new sound: a heaving mass of chitinous bodies. From afar a dense tide is a rolling roar of skittering legs over a low churn; up close you hear single clicks, scrabbles and rasping shells, with chitters and shrieks rising from the mass.
- Blight creatures now crack like shells when hit or killed instead of the old wet squelch.
- The Worm has heavier sounds of its own: a grinding heave when it leaps, a crushing dive into the ground and a cracking eruption when it bursts out.
