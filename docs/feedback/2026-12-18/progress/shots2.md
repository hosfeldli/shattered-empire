# Shots2 lane (2026-12-20): in-game screenshots for the review page

Branch `fb/shots2`, worktree `D:/Projects/se_scratch/fb/shots2`, from `feature/unity-client` f4cfa80. Capture staging only:
no gameplay rule or art changed. No release-notes entry (nothing a player sees).

## Player build

- Non-development Windows player, 1920x1080, `-quality high`: `D:/Projects/se_scratch/fb/player_shots2/ShatteredEmpires.exe`.
- Built as the visfix lane did: `Unity.exe -batchmode -quit -nographics -projectPath unity -executeMethod
  SE.EditorTools.BuildScript.BuildWindows -buildOutput <exe>`. This ran under the worktree's editor lock (`shots2`). Three
  builds, all with 0 errors. Logs are in `D:/Projects/se_scratch/fb/shots2_logs/build1..3.log`.
- Workshop assets: copied (robocopy) from the main checkout's `Resources/Workshop/` and `Workshop.meta` into this
  worktree. They are git-ignored and were not committed. The main checkout was only read.
- After each batch run, the settings files that `ProjectSetup` rewrites were restored with `git checkout`:
  `ProjectSettings/*`, `SE_URP.asset` and `UniversalRenderPipelineGlobalSettings.asset`.
- The coordinator later suggested using the user's open editor in Play Mode. I kept the player build: the new capture
  hooks exist only in this worktree, and the editor runs the main checkout.

## Staging (what was added)

- **`fbmire` scenario** (`server/sim/devFeedbackScenario.js` `stageMire`, routed in `actionGame.stageScenario`). It runs on
  a sandbox created with objective `horde`, so the Blight is a real civ, with hives grown as in Survival.
  - It pours a 15,000-creature Mire tide 12 out from your HQ, toward the middle of the map.
  - A defended line stands 5.5 out: 2 tanks, 4 rifle squads, 2 Flamethrower III squads and an armoured car.
  - A Worm pool lies off to one side. The Worm is planned through `wormPlan`, as a boss wave does it.
  - A third pool has 4 of your helicopters held at altitude 1 over it, so Spore Spires grow there.
  - A dev task in the scheduler, inserted before `horde`, keeps the staging going:
    - it tops the pools up;
    - it holds the helicopters in place;
    - it heals the line, your buildings and the Worm (so it keeps leaping), and re-plans the Worm if it dies.
  - The rest is the ordinary Mire, Worm and spire code.
- **Client groups** (`GameBootstrap.FeedbackShots.cs`):
  - `mireworm`: the gather column, leap frames at 35% and 60% of each arc, impact and eruption bursts on the server's
    `worm` events, and the mound.
  - `mirespire`: a standing spire close up, then a series on each glob event.
  - `mire`: operational-zoom wides and battle-zoom shots of the defended edge.
  - `mirecreatures`: the heaviest threat cells and the edge.
  - `mirehive`.
  - The `fbshots` staging gained a `technical` group: a technical parked by a scout buggy and an armoured car, on hold fire.
- **HIMARS framing reworked.** It is side-on or three-quarter to the line of fire, 1.6–2 out, at a pitch of 30–38. The
  first frame is the launch frame itself.
- **Camera fix.** `Cam()` now puts the focus on the ground height. It used to hand `rts.Focus` y = 0, and `Apply` eases y
  over several frames. While that settled, `AimAt` and `AimAir` aimed off the subject. That is why the earlier low HIMARS
  frames showed only grass and trees, and probably why the jet lane's first jet frames missed.
- **`UnitRenderer.CaptureHideRings`** (static, set only by `-fb-shots`): no team or stance rings under the subjects.
- **`GameBootstrap.Horde.cs`**: one line feeds `worm` and `glob` events to the capture (`FbHordeEvent`).
- **Commands:**
  - `node tools/fb-shots.mjs --player=<exe> --out=<dir> --scenario=mire [--only=mireworm,mirespire,mire,mirecreatures,mirehive]`
    takes about 4 minutes.
  - `--only=technical` is the technical alone.
- **Server probe.** In the `fbmire` staging, the Worm cycles through gather, leap, impact, mound and eruption. Two spires
  grow within about 10 s and fire globs. The Mire holds at about 9–12k creatures against the line.

## Shots (`D:/Projects/se_scratch/shots/shots2/`)

The best shot per subject is copied to `best/`. The raw runs are `run1_mire`, `run2_mire`, `run3_mire`, `run1_base`,
`run2_base` and `run3_base`; `sheets/` holds review contact sheets.

| File (`best/`) | What it shows |
| --- | --- |
| `1a_mire_operational_base.png` | Operational zoom: the tide has swallowed the town districts north of your HQ. A lobe of slick and a crowd of creatures are inside the HQ ring, and the Worm is rising through the HQ. |
| `1b_mire_operational_wide.png` | Wider operational view of the same tide next to the base, from the base side. |
| `1c_mire_defended_edge.png` | Battle zoom at the defended line. The slick front stops at the ruined houses, creatures cross the yards, and the tanks, armoured car and squads fire (blast at centre). |
| `2a_mire_creatures_close.png` | Mire creatures close up, wading in the slick: four-legged hunched bodies, readable as creatures. |
| `2b_spore_spire_and_worm_maw.png` | A Spore Spire close up (spiked sac, glowing bands), with the Worm's toothed maw breaking the surface behind it. |
| `2c_blight_hive.png` | A Blight hive in forest (operational-close). |
| `3a_worm_gather.png` | The Worm rearing out of its pool as it gathers, with creatures in front. |
| `3b_worm_leap.png` | The Worm mid-leap, side-on: full ridged body with molten bands and spines, over the hill and the slick. The best Worm shot. |
| `3c_worm_impact.png` | The Worm diving into the slick by a farmhouse at the impact, body still arcing down. |
| `3d_worm_eruption.png` | The Worm bursting up through a defence outpost, next to a Spore Spire, with a helicopter over it. |
| `4a_spire_vs_helicopter.png` | A spire on the slick with a held helicopter and an outpost. The glob in flight is only a few pixels (top centre): see below. |
| `5a_technical_with_buggy.png` | The technical close up (pickup, pintle HMG, standing gunner, team markings) with a scout buggy behind. |
| `5b_technical_with_armoured_car.png` | The technical side-on with an armoured car behind it. |
| `6a_himars_launch.png` | HIMARS launch: raised pod, launch flash and glow, one rocket in flight with its motor plume and a second leaving. |
| `6b_himars_launch_pair.png` | Both launchers, one firing (flash at the pod) and one with its pod raised. |

**Flamethrower:** re-shot in `run1_base` and `run3_base`. These frames are no better than
`D:/Projects/se_scratch/shots/visfix/final/flamer_*.png`, which stay the ones to use. The staged flamers stand on a steep
slope beside a ridge. The flame bursts read on the tanks, but the jet from the squad does not stand out.

**Not captured readably: a glob in flight at a helicopter.** The spires fire (the log shows globs and hits, and the
event-driven series ran 4 times). At 2.6–5 units out, the glob is a 3–6 px orange spark with no visible trail
(`run3_mire/mire_glob_*`). No frame shows a readable glob arc. I did not fake one.

## What looks wrong in game (for the user)

1. **The Mire slick still does not match the approved look.**
   - Flat orange squares are scattered all over it, at every zoom. Up close they are hard-edged tiles up to about 2 m
     across; operational zoom shows them as confetti.
   - Cause: `MireSlick.shader` line 198, `fleck = step(.992, MireHash(floor(m * 18) + ...))`. Each hash cell lights as a
     whole square.
   - The "sparse ember cracks" still read as a web of thin, sinuous orange lines in large patches, with soft orange pool
     blobs: `seam` × `open`.
   - The surface reads dark and flat, with only a faint sheen. It is not the glossy tar of `blight-mockups/mire/*.jpg`.
   - No ground tears through on slopes in these shots: that fix holds.
   - Seen in `3c_worm_impact.png`, `2a_mire_creatures_close.png` and `1c_mire_defended_edge.png`.
2. **The Worm's body comes apart when it rises steeply.** In eruptions and steep climbs, its 22 segments separate into a
   stack of flat discs with gaps between them, like a stack of pots (`3d_worm_eruption.png`,
   `run1_mire/mire_worm_mound_1.png`). In the flat arc (`3b`) it reads as one body.
3. **Creatures are mostly orange.** Close up, the ember cracks cover most of the body, so they read as orange beetles
   rather than dark tar creatures with ember cracks (`2a`). At operational zoom the size exaggeration turns them into an
   orange speckle over the slick (`1a`).
4. **The Spore Spire is olive grey-brown, not glossy black** like the Worm and the slick (`2b`). A soft white blotch
   sometimes lies on the slick by the outposts (`4a`). I could not tell whether it is a spore cloud or a specular
   artefact.
5. **The HIMARS launch light floods a wide circle** of ground and trees bright yellow for a moment (`6a`, `6b`).
6. **Minor issues:**
   - The parked technical clips into the base's sandbag ring, because the staging placed it there (`5a`).
   - Buildings and trees stand in the slick with no wading or contact detail.
   - The flamer staging puts tanks hanging off a ridge edge.
