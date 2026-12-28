# Audio sources

The runtime uses `Recorded/`, a selected set of edited recordings and music tracks.
Archives and conversion executables stay outside Unity Assets. `Recorded/edits.json`
records the input, filters, channel conversion and gain for every output.
Recreate the edits with `node tools/prepare-unity-audio.cjs <download-directory> <ffmpeg-executable>`.

## Weapons — CC0 1.0

`rifle_01/02/03`, `mg_01/02`, `pistol_01`: **The Free Firearm Sound Library**, recorded by
Ben Jaszczak, Brian Nelson, Kevin Heras and Matthew Nanney.
[Source and CC0 declaration](https://opengameart.org/content/the-free-firearm-sound-library).
AR-15 D_24P / D_32P, AK-47 C_31P / C_34P, Carl Gustav M45 G_24P, 1911 A_34P.
First discharge trimmed, high-pass filtered, mono, tail fade, gain reduced, Vorbis encoded.

`cannon_01`: **Cannon fire**, Thimras, CC0.
[Source](https://opengameart.org/content/cannon-fire).
Trimmed, high-pass filtered, mono, faded, gain reduced, Vorbis encoded.

## Explosions and heavy engines — CC BY 3.0

`blast_01`, `blast_02`: **2 High Quality Explosions**, Michel Baradari (submitted by qubodup),
[source](https://opengameart.org/content/2-high-quality-explosions),
[Creative Commons Attribution 3.0](https://creativecommons.org/licenses/by/3.0/).
Original `explode.wav`, `explodemini.wav`. High-pass filtered, mono, tail fade, gain reduced,
limited and Vorbis encoded. Used for impact, launch, flak and strategic blast layers.

`engine_tank`: **Engine-loop heavy vehicle/tank**, Nayckron, based on work by qubodup,
[source](https://opengameart.org/content/engine-loop-heavy-vehicletank),
[Creative Commons Attribution 3.0](https://creativecommons.org/licenses/by/3.0/).
The offered CC BY license is selected. Original `engine_heavy_loop_1.ogg`.
Trimmed, crossfaded, band-limited, mono, gain reduced and Vorbis encoded.
This is a designed heavy engine loop, not a recording of a particular tank.

## Material impacts — CC0 1.0

`debris_01/02`, `metal_01`, `wood_01`, `glass_01`, `confirm_01`:
**75 CC0 breaking / falling / hit sfx**, rubberduck,
[source](https://opengameart.org/content/75-cc0-breaking-falling-hit-sfx).
Respectively bfh1_rock_falling_03, rock_breaking_01, metal_hit_01, wood_breaking_01,
glass_breaking_02, metal_hit_04. Trimmed where appropriate, filtered, gain reduced and encoded.

## Environmental and vehicle recordings — CC0 1.0

BigSoundBank permits editing, commercial use and redistribution under CC0.
The source pages below identify the recordings and authors.

| Output | Original / author | Source |
|---|---|---|
| amb_wind | Wind in Tall Grass 0908 — Joseph SARDIN | [Source](https://bigsoundbank.com/wind-in-tall-grass-s0908.html) |
| amb_rain | Rain on Puddle 1290 — Joseph SARDIN | [Source](https://bigsoundbank.com/rain-on-puddle-s1290.html) |
| amb_river | Small Stream #4 1354 — Joseph SARDIN | [Source](https://bigsoundbank.com/small-stream-4-s1354.html) |
| amb_forest | Forest 0100 — Joseph SARDIN | [Source](https://bigsoundbank.com/forest-s0100.html) |
| amb_industry | Generator 1 kW 0115 — Joseph SARDIN | [Source](https://bigsoundbank.com/generator-1-kw-s0115.html) |
| engine_truck | Truck engine 1145 — Joseph SARDIN | [Source](https://bigsoundbank.com/truck-engine-s1145.html) |
| engine_rotor | Helicopter #1 0263 — DenisChardonnet | [Source](https://bigsoundbank.com/helicopter-1-s0263.html) |
| engine_jet | Airplane, pass #3 3006 — Dj Lio | [Source](https://bigsoundbank.com/airplane-pass-3-s3006.html) |
| thunder_01 | Thunder #4 3115 — Joseph SARDIN & Axeline T. | [Source](https://bigsoundbank.com/thunder-4-s3115.html) |

Loops are excerpts with crossfaded joins, filtering and reduced gain; local machinery, water and
engines are mono for spatial playback. Wind, rain and forest preserve stereo environmental width.
The aircraft pass is an edited source, not an exact military jet recording.
`countryside.mp3` remains a compatibility asset: Countryside 0097, Joseph SARDIN,
[source](https://bigsoundbank.com/countryside-s0097.html), CC0.

## Music — CC0 1.0

`music_calm`: **Unexplored Expansion**, Bo Jingles,
[source](https://opengameart.org/content/unexplored-expansion).
`music_combat`: **Determined Pursuit (epic orchestra loop)**, Emma_MA,
[source](https://opengameart.org/content/determined-pursuit-epic-orchestra-loop).
High-pass filtered, gain reduced, Vorbis encoded; these are the adaptive match music layers.

## Cinematic score and additional combat detail — CC0 1.0

`music_intro`: **Generic trailer music**, Emma_MA.
[Source and author's public-domain declaration](https://opengameart.org/content/generic-trailer-music).
The author released this track into the public domain in January 2017. The introduction uses
a 64-second excerpt beginning at 00:28, with a high-pass filter, reduced gain, fades and limiting.
The recorded orchestral score is stereo; it is independent of the spatial world effects.

`music_menu`: **A Legend Will Rise (Orchestral)**, CodeManu, CC0 1.0.
[Source](https://opengameart.org/content/a-legend-will-rise-orchestral).
Full 69.6-second orchestral theme with filtering, reduced gain, opening and ending fades, limiting
and stereo Vorbis encoding. The menu theme crossfades independently of the match score.

`cannon_02/03`, `blast_03/04`, `flak_01`: **25 CC0 bang / firework SFX**, rubberduck.
[Source](https://opengameart.org/content/25-cc0-bang-firework-sfx).
Selected cannon, firework and shot recordings, trimmed, filtered, gain reduced, limited,
converted to mono for positional playback and Vorbis encoded. These are designed battle
layers, not recordings of specific modern weapons.

`pickup_01`, `energy_01`: **Residue-sfx**, FacadeGaikan.
[Source](https://opengameart.org/content/residue-sfx).
Original ammopickup and healthboost cues, shortened, band-limited, gain reduced,
converted to mono and Vorbis encoded. Used as restrained positional collection cues.

`Recorded/oga-edits.json` includes source checksums and exact processing. Recreate these
additions with `node tools/prepare-oga-audio.cjs <download-directory> <ffmpeg-executable>`.

## Local ambience, warning and destruction additions — CC0 1.0

**100 CC0 SFX #2**, rubberduck: [source](https://opengameart.org/content/100-cc0-sfx-2).
`amb_construction` uses the construction-site loop; `amb_city` uses the highway loop for the
pre-collapse cinematic only; `amb_river_close` uses water_02 for a close water layer;
`tracks_detail` uses machine_03 as a quiet designed mechanical layer under moving tracked vehicles.
These are filtered, gain reduced and mono for positional playback. The track layer is a designed
mechanical texture, not a claim to be an authentic tank-track recording.

**Storm & Siren**, TinyWorlds: [source](https://opengameart.org/content/storm-siren).
`siren_01` is a filtered 24-second excerpt of the June 2013 flood-warning recording. It accompanies
the cinematic warning and stops when the sequence enters the long winter.

**Mechanical Explosion**, Spring Spring: [source](https://opengameart.org/content/mechanical-explosion).
`mechanical_blast` is a trimmed, filtered and limited metal-destruction layer.

**Muffled Distant Explosion**, NenadSimic: [source](https://opengameart.org/content/muffled-distant-explosion).
`distant_blast` is a filtered, gain reduced designed low-frequency impact and reverberation layer.
The source is a pitched log-drum design, not a field recording of a nuclear explosion.

**Fireplace Sound loop**, PagDev: [source](https://opengameart.org/content/fireplace-sound-loop).
`amb_fire` uses a filtered 20-second excerpt, with short joining fades and mono conversion.
Playback follows visible burning wrecks and buildings, subject to a bounded local mix.

## The Blight's swarm — CC0 1.0 (blightaudio, 2026-12-20)

The `blight_*` clips in `Recorded/` are built by `node tools/blight-swarm-audio.mjs <download-dir> <ffmpeg>` from four
freesound.org recordings, each released under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) (licence
checked on each sound's page; the HQ previews were used, SHA-256 checksums in `Recorded/blight-edits.json`):

| Source | Author | Link |
|---|---|---|
| crab walking | stuniverso | [freesound 761559](https://freesound.org/people/stuniverso/sounds/761559/) |
| BS _Swarm of roaches.wav | szczur_banshee | [freesound 380769](https://freesound.org/people/szczur_banshee/sounds/380769/) |
| bug legs tapping | c64cosmin | [freesound 828623](https://freesound.org/people/c64cosmin/sounds/828623/) |
| Claws on smooth rock.wav | magzlurban | [freesound 506687](https://freesound.org/people/magzlurban/sounds/506687/) |

Only short dry transients are taken from them (clicks and taps that fall 12 dB within 22 ms, with their energy above
1.6 kHz: no wet or sliding sounds), then scattered, pitched and layered with synthesized chitin clicks, carapace rasps and
a low rumble. Outputs: `blight_swarm_far` / `blight_swarm_near` (seamless mono loops, streamed), `blight_chitter_0..3`,
`blight_crunch_0..3` and `blight_worm_leap|dive|erupt_0..1`. The importer does not normalize these clips; their levels
are set by the script (loops -20 and -25.5 LUFS integrated, one-shots peak-limited) and the playback gains in code.

`mg_burst_01/02` layer the already credited Free Firearm Sound Library recordings into short,
three-discharge bursts, filtered, faded and limited. Authoritative firing events trigger the bursts.

## Body camera — synthesized (trailer, 2026-12-24)

The `bc_*` clips in `Recorded/` are synthesized from scratch by `node tools/bodycam-audio.mjs [ffmpeg] [out-dir]` (seeded,
deterministic; no recordings, so no licence applies): `bc_breath_calm` / `bc_breath_hard` (mono loops), footsteps on soil, snow
and hard ground (`bc_step_soil|snow|hard_0..3`), squad radio chatter with squelch (`bc_radio_0..3`, wordless formant noise),
signal static (`bc_static_0..1`), the rifle action and case tinks (`bc_rifle_mech_0..2`) and cloth rustle (`bc_cloth_0..1`).
The body camera's close rifle shot (`bc_rifle_close`) reuses the credited `rifle_01..03` recordings, heard without the
distance filter. AudioDirector.BodyCam.cs plays them while a body camera is live.

Credits are available in the in-game Field Guide and Settings. No endorsement by the authors is implied.

## Capture cheer — synthesized at start-up (fb/polishmove, 2026-12-28)

The `cheer` cue (a squad's "hur-RAH!" when its side takes a site) has no recording: `AudioSynth.Cheer` builds it at start-up
from formant-filtered pulse trains and noise (original, no licence). A recording named `cheer_01` / `cheer_02` in
`Recorded/` (or the ingested Workshop library) replaces it; any added recording must be CC0 or similarly free and credited here.
