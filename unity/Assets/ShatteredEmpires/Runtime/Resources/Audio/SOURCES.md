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

<!-- fb/music begin -->
## Recorded effects from freesound.org — CC0 / CC BY / CC BY-NC (fb/music, 2026-12-28)

This game is non-commercial: it is played by its owner and friends. Non-commercial (NC) licences are therefore acceptable, and NC files
may be redistributed non-commercially with credit, so they are committed. `Recorded/world-edits.json` lists each output's exact edit
(excerpt, pitch, gain, loop crossfade) and the SHA-256 of the HQ preview it was made from. Rebuild with
`node tools/freesound-fetch.mjs tools/freesound-plan.json <dl-dir>` and `node tools/music/prepare-world-audio.mjs <dl-dir>`.

| Outputs | Sound | Author | Licence |
|---|---|---|---|
| rocket_01 | [M142 HIMARS Rocket Launch 8](https://freesound.org/people/qubodup/sounds/854476/) | qubodup | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| rocket_02 | [Missile firing fl.mp3](https://freesound.org/people/NHMWretched/sounds/151858/) | NHMWretched | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| rocket_03 | [Rapid Missile launch](https://freesound.org/people/Alxy/sounds/190469/) | Alxy | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| rocket_04 | [Missile](https://freesound.org/people/Jacco18/sounds/428360/) | Jacco18 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| flare_01, flare_02 | [Guns & Explosions Album - Flare gun 5-2.wav](https://freesound.org/people/OGsoundFX/sounds/423109/) | OGsoundFX | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| far_boom_01 | [Distant Explosion](https://freesound.org/people/Qvantor/sounds/879283/) | Qvantor | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| far_boom_02 | [Distant Explosion](https://freesound.org/people/Mr_KeybOred/sounds/372086/) | Mr_KeybOred | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| far_boom_03 | [Far_Off_Boom.wav](https://freesound.org/people/CaCtUs2003/sounds/147584/) | CaCtUs2003 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| far_boom_04 | [distant explosion w32t](https://freesound.org/people/Setuniman/sounds/131967/) | Setuniman | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/) |
| far_boom_05 | [Distant Huge Explosion.wav](https://freesound.org/people/RogerBoyX69/sounds/396795/) | RogerBoyX69 | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| artillery_01 | [120mm Mortar Shell Shot 2](https://freesound.org/people/qubodup/sounds/854478/) | qubodup | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| artillery_02 | [Ship artillery blast classic.wav](https://freesound.org/people/CGEffex/sounds/95749/) | CGEffex | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| artillery_03 | [Telskuf_IRAQ_Gun.aif](https://freesound.org/people/ikbenraar/sounds/339976/) | ikbenraar | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| whistle_01 | [Incoming mortar 1](https://freesound.org/people/Zagge28/sounds/241840/) | Zagge28 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| whistle_02 | [Incoming mortar 2](https://freesound.org/people/Zagge28/sounds/241839/) | Zagge28 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| whistle_03 | [Incoming mortar 3](https://freesound.org/people/Zagge28/sounds/241838/) | Zagge28 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| whistle_04 | [Incoming mortar 4](https://freesound.org/people/Zagge28/sounds/241837/) | Zagge28 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_screech_01 | [Monster Screech.wav](https://freesound.org/people/YuriNikolai/sounds/361051/) | YuriNikolai | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| mire_screech_02 | [Monster screech](https://freesound.org/people/Elth2010/sounds/807383/) | Elth2010 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_screech_03 | [Monster Scream](https://freesound.org/people/Mega-X-stream/sounds/427412/) | Mega-X-stream | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_growl_01 | [Slow Monster Growl](https://freesound.org/people/MeijstroAudio/sounds/531500/) | MeijstroAudio | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/) |
| mire_growl_02 | [Growl - Large Creature, Fantasy.wav](https://freesound.org/people/8bitmyketison/sounds/699932/) | 8bitmyketison | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_growl_03 | [Deep Growl Echo 1.wav](https://freesound.org/people/noahpardo/sounds/345732/) | noahpardo | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_growl_04 | [Creature Monster Alien Vocal FX (part 2)-070.wav](https://freesound.org/people/CVLTIV8R/sounds/803951/) | CVLTIV8R | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_hiss_01 | [Insects - Madagascar Hissing Cockroach, Short Hiss](https://freesound.org/people/TheKingOfGeeks360/sounds/758900/) | TheKingOfGeeks360 | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| mire_hiss_02 | [Creature Monster Alien Vocal FX-61.wav](https://freesound.org/people/CVLTIV8R/sounds/803035/) | CVLTIV8R | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| cn_hammer_01 | [Hitting nails with Hammer.wav](https://freesound.org/people/aidansamuel/sounds/540139/) | aidansamuel | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| cn_hammer_02 | [hammer v1.wav](https://freesound.org/people/blukotek/sounds/337816/) | blukotek | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| cn_hammer_03 | [02052 wooden hammering.wav](https://freesound.org/people/Robinhood76/sounds/106481/) | Robinhood76 | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/) |
| cn_hammer_04 | [Pneumatic Drill Song.wav](https://freesound.org/people/ton_macht_musik/sounds/179212/) | ton_macht_musik | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| cn_hammer_05 | [Estlack_pneumatic_rattly_1.aif](https://freesound.org/people/estlacksensory/sounds/118726/) | estlacksensory | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) |
| cn_weld_01 | [welder 4.wav](https://freesound.org/people/SpeedY/sounds/62925/) | SpeedY | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| cn_weld_02 | [ac_welding.wav](https://freesound.org/people/Ferdinger/sounds/146231/) | Ferdinger | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/) |
| cn_weld_03 | [Alien Welding 3.wav](https://freesound.org/people/FiveBrosStopMosYT/sounds/554407/) | FiveBrosStopMosYT | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| cheer_01, cheer_02 | [3 Men Cheering](https://freesound.org/people/jbeetle/sounds/274510/) | jbeetle | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| jet_pass_01 | [Jet Flyby 02](https://freesound.org/people/mrspivey/sounds/805169/) | mrspivey | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| jet_pass_02 | [Eurofighter Typhoon Flyby 005 – Close Proximity](https://freesound.org/people/TimoSchmied/sounds/640505/) | TimoSchmied | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| engine_rotor_02 | [Helicopter Rotor Loop.flac](https://freesound.org/people/qubodup/sounds/187681/) | qubodup | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| tracks_01 | [t26_moving_01.wav](https://freesound.org/people/greatmganga/sounds/329800/) | greatmganga | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| amb_battle | [BattleField Ambience (Loop)](https://freesound.org/people/banan_/sounds/385895/) | banan_ | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) |
| amb_birds | [The Awakening Forest-Early Morning Birds Symphony](https://freesound.org/people/Funkelfang/sounds/851196/) | Funkelfang | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |

Edits: excerpted at the transient, 35 Hz high-pass, mono for positional playback (the battle and birdsong beds stay stereo),
gain-matched to a loudness target, peak-limited to -1 dBTP, short fades (loops: an equal-power crossfaded seam), Ogg Vorbis.

## Score — generated with ACE-Step 1.5 (fb/music, 2026-12-28)

The `Score/sc_*` tracks were generated on the owner's PC with [ACE-Step 1.5](https://github.com/ace-step/ACE-Step-1.5) (MIT licence;
the 2B `acestep-v15-sft` DiT, DiT-only, 50 steps, guidance 6), from the captions in `tools/music/score-plan.json`, then
ranked, looped on bar lines, loudness-matched and encoded by `tools/music/master-score.mjs`. `Score/score-report.json` holds every
candidate's measurements (EBU R128 loudness, true peak, clipping, band balance, loop seam) and the seed of each keeper.

| Track | Layer | Seed | Loudness | True peak |
|---|---|---|---|---|
| sc_menu_theme | menu_theme | 1037 | -16 LUFS | -1.3 dBTP |
| sc_menu_theme_b | menu_theme | 1000 | -16.1 LUFS | -2.8 dBTP |
| sc_calm_plains | calm_plains | 1037 | -19.1 LUFS | -5.3 dBTP |
| sc_calm_plains_b | calm_plains | 1000 | -19.1 LUFS | -5.1 dBTP |
| sc_calm_forest | calm_forest | 1037 | -19 LUFS | -5.9 dBTP |
| sc_calm_highland | calm_highland | 1000 | -19.1 LUFS | -7.2 dBTP |
| sc_calm_frost | calm_frost | 1074 | -19.1 LUFS | -3.7 dBTP |
| sc_calm_ash | calm_ash | 1037 | -19 LUFS | -4.7 dBTP |
| sc_calm_home | calm_home | 1037 | -19 LUFS | -3.9 dBTP |
| sc_tension | tension | 1037 | -17.5 LUFS | -1.7 dBTP |
| sc_battle_low | battle_low | 1000 | -16.5 LUFS | -3.6 dBTP |
| sc_battle_med | battle_med | 1000 | -15.6 LUFS | -1.1 dBTP |
| sc_battle_med_b | battle_med | 1037 | -15.6 LUFS | -1 dBTP |
| sc_battle_high | battle_high | 1000 | -14.5 LUFS | -1.1 dBTP |
| sc_victory | victory | 1037 | -15.1 LUFS | -1.8 dBTP |
| sc_defeat | defeat | 1000 | -15 LUFS | -4.2 dBTP |
| sc_sting_wave | sting_wave | 1000 | -15.1 LUFS | -1.7 dBTP |
| sc_sting_breach | sting_breach | 1000 | -15 LUFS | -3.6 dBTP |
| sc_sting_captured | sting_captured | 1000 | -15 LUFS | -2.2 dBTP |
| sc_mire_calm | mire_calm | 1037 | -19 LUFS | -5 dBTP |
| sc_mire_tension | mire_tension | 1037 | -17.5 LUFS | -4.9 dBTP |
| sc_mire_battle | mire_battle | 1074 | -14.6 LUFS | -0.4 dBTP |
| sc_recap | recap | 1000 | -16.6 LUFS | -4.5 dBTP |

<!-- fb/music end -->
