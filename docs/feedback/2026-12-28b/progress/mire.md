# Lane mire: the Mire overhaul (pass 2026-12-28b)

Branch `fb/mire` from `feature/unity-client` at 0511a9a1. The user: "Do a full overhaul on the mire visuals and gameplay
and remove the rewards like turrets and artillery barrages that aren't very good."

## What I read first
Server: `mire.js` (the density field, knots, blasts, wire), `mireMoves.js` (flank / breach / lunge / volley),
`mireWorm.js`, `mireSpires.js`, `horde.js` (waves, groups, hives, rot), `hordeDirector.js`, `hordeRewards.js`,
`hordePacks.js`, `hordeCreatures.js`, `hordeDefs.js`. Client: `MireField`, `MireSurface`, `MireHeap(.hlsl)`, `MireBodies`,
`MireCreature.shader`, `MireSlick.shader`, `MireWounds`, `HordeTelegraphs`, `HordeHud.Rewards`, `GameBootstrap.Horde`.
Plans: `docs/feedback/2026-12-18/PLAN.md` Workstream K, `docs/blight/DESIGN.md` §9-12; progress of mirevol, mirepolish,
miremoves, blightfx, polishmove (lunges and dives), polishfx (the muzzle-light core).

## Diagnosis
- **One shape.** The Mire is one tide of identical bodies. The moves (flank, breach, lunge, volley) are clever but are
  all the same black mass doing something; nothing in the tide is a thing you can point at and say "kill that first".
  That is a large part of "plain and confusing" in the trailer shot: a dark slick, no focal threats, no read of direction.
- **Nests are optional.** A hive pays out when burned, but nothing about the waves changes while it lives, so there is no
  pressing reason to go out and burn it.
- **Flat pacing inside a wave.** Groups rise evenly over the wave's window: a stream, not a push.
- **Rewards.** Of six, three were weak or unclear: the turret section (works the engineers still had to build, at a gate
  already fortified), the artillery barrage (late, unaimed salvos), the weapon upgrade (tied to the old three-level
  upgrade lines that lane upgrade1 replaces).

## Design
1. **Rewards: nothing in their place.** The pick is now always the same three: Reinforcements, Armoured / Vehicle group,
   Supply cache, each worth the same. Reasoning: those three are clearly worth having and easy to read (troops, vehicles,
   money); a fixed choice is quicker to make every breather than a random draw, and the "something special" a reward used
   to promise now comes from the fight itself (burning a hive removes that hive's strains, see 3).
2. **Strains: creature types with roles** (`server/sim/mireStrains.js`), riding the tide, few in number (at most 10 + 8):
   - **Brute** (the breaker): big, slow, walks the hard flow field toward the defences, telegraphs a slam (0.9 s ring) and
     smashes structures (x3.4). Small arms hit it at 40 %; AT guns and tank guns in full. Bursts back into the slick when it
     dies. Counter: anti-tank and focused fire before it reaches the line.
   - **Spitter** (the artillery): hangs in the mass, marks a reticle (1.1 s), lobs a glob up to 6.5 away over the slick at
     troops not already in it; the glob bursts and its tar lands alive (seeds the slick behind the line). Counter: outrange it
     (artillery, mortars), snipe it, step off the reticle.
3. **Nests with a reason to attack.** Strains are born only at hives (and the Heart): each hive that feeds a wave sends its
   share. Burn the hives and the waves are only the tide. The rot round a hive is the Mire's ground: the mass and the
   strains run 25 % faster on it. **Pushback**: armed ground troops standing on a hive's rot shrink it a hex every 4 s; it
   regrows a hex per 30 s once they leave (the client shows the rot recede).
4. **Pacing that builds**: from wave 3 a wave comes in three beats: a thin vanguard, the main body (with the strains), then the
   crest a few seconds later. The main body and the crest announce themselves (event `beat`, a horn and a banner).
5. **Visuals**: (a) the slick: a molten ember front edge where the mass thins, flow streaks showing which way it moves, hotter
   glow on tall piles (the danger); (b) the strains as their own Blender models with VAT clips (run, wade, attack, rise,
   slump, roar), instanced like the bodies; (c) telegraphs: the brute's slam ring and the spitter's reticle, glob arcs and
   splashes; (d) audio cues for the strains and the beats.
6. **Tuning**: for Veteran. The strains scale with the tiers' existing hp / dmg multipliers; I did not touch the Nightmare
   or Apocalypse tables.

## Items
| # | Item | Status | Files |
|---|---|---|---|
| 1 | Rewards: works, barrage, upgrade removed | done | `hordeRewards.js`, `horde.js`, `HordeState.cs`, `HordeHud.Rewards.cs`, `Tests/BlightRewardsTests.cs`, `test/blight-ally.test.js` |
| 2 | Strains: Brute and Spitter | done | `mireStrains.js`, `hordeDefs.js`, `hordePacks.js` (scoring), `actionCombat.js` (one line: `hide`), `horde.js`, `mire.js` (mireClear) |
| 3 | Nests: strains born at hives, rot pace, pushback | done | `horde.js` (hiveStep, pushers), `mire.js` (advect `MIRE.rot`) |
| 4 | Wave beats | done | `horde.js` (beatOf; from wave 3 a wave is at least four groups so the beats show from wave 3, not only past wave 15) |
| 5 | Visuals and audio | done | `MireStrains.cs` (new), `tools/blender/build_mire_strains.py` + `Models/MireBrute*`, `MireSpitter*`, `MireSlick.shader` (front), `GameBootstrap.Horde.cs` (events), `HordeTelegraphs.cs` (spit reticle), `HordeRenderer.cs` (skips strains), `HordeHud.cs` (kill names), `FieldGuide.cs` |
| 6 | Tests | done | `test/mire-strains.test.js` (new, 8 tests), `test/blight-ally.test.js` (rewards) |
| 7 | Captures | done | `devFeedbackScenario.js` (fbmire keeps 3 Brutes and 2 Spitters in the tide), `GameBootstrap.FeedbackShots.cs` (group `mirestrains`), `tools/mire-bench.mjs` (`--strains N`) |

## Visuals (item 5)
- **Strains** (`MireStrains.cs`): Blender models built headless (`tools/blender/build_mire_strains.py`, reusing `build_mire.py`'s
  kit): the Brute a hulking knuckle-walking tar ape (951 / 192 vertices), the Spitter lean and long-legged with a glowing sac
  on its back (952 / 162). Each has its own VAT (96 frames: run, wade, attack, rise, slump, roar). Drawn from the unit store,
  one instanced draw per kind and level (SE/MireCreature), standing on the heap; the attack clip is timed so the blow lands on
  the server's strike; the Spitter's sac swells and brightens through its windup; dead strains slump and sink. Never under
  14 px tall (up to 2.5x) so they read from the command view. At most 160 tracked, no per-frame allocation.
- **Telegraphs and effects**: the Brute's slam ring on its aim point (was centred on the creature), the Spitter's reticle,
  the glob arc (MireGlob), the splash and a short fire where it lands, a tar eruption where a strain is born and where it dies
  (a Brute bursts into bodies: NoteThrow), a camera nudge for a near slam.
- **Audio**: windup roar (Brute) / swell (Spitter), spit, wet splash, rise or roar on birth, wet burst on death, the horn on
  the main body and the crest, a burst when troops push the rot back.
- **The slick's front** (`MireSlick.shader`, vertex: 6 texel loads; fragment: one noise): ground the mass is gaining burns
  along a molten lip that pulses forward along the flow; ground it is losing dries to a pale crust (pushback and fire read at
  a glance); streaks drift along the flow direction inside the mass. Visual only (no CPU twin).
- **HUD**: wave banner names the strains in the wave notice; "THE MAIN BODY" / "THE CREST" banners; kill tally names Brutes
  and Spitters; a Field Guide entry.

## Verification
- `node --test test/mire-strains.test.js`: 8/8. Blight / horde / Mire suites (`blight-*`, `horde-*`, `mire-*`): all pass.
- `npm test`: 977 tests, 976 pass, 1 skipped, 0 fail; `test:load` passes.
- Server bench (`tools/mire-bench.mjs --bodies 50000 --seconds 40 --warm 15`, before = b9dc58d3's server, after = this branch
  with `--strains 18`; another lane's Unity build was running, so treat as noise-level): horde step median 0.19 -> 0.20 ms,
  p99 5.0 -> 3.6 ms; whole tick median 0.88 -> 0.78 ms, p99 8.0 -> 6.5 ms; wire 7.79 -> 7.73 KB/s deflated per player.


## Merge notes
- `actionCombat.js`: one line (the horde branch of the infantry multiplier reads `d.hide`).
- `hordePacks.js`: two lines in `hordeHit` (a strain's death scores).
- `HordeState.cs`: the reward kind constants (`RewardCache` is now 2; `RewardWorks` / `RewardUpgrade` / `RewardBarrage` removed).
- `GameBootstrap.FeedbackShots.cs`: one block (group `mirestrains`) after `mirehive`. `GameBootstrap.Horde.cs`: a field, Update/Draw/Clear/Dispose
  calls and new event cases (`sglob`, `sland`, `strain`, `beat`) after `recede`.
- Wire: no new snapshot fields. New horde events: `strain` (ty born / die), `sglob`, `sland`, `beat`; `windup` gains ty
  `spit`; `recede` gains ty `push`. The reward kind indices changed (0 squad, 1 armour, 2 cache): server and client together.

## Release notes
### Mire
- The Mire has strains: Brutes walk with the tide and smash walls and guns (small arms barely scratch them: bring anti-tank weapons and tanks), and Spitters hang back in the slick and lob burning tar over it at your troops.
- Strains are born at the hives. Burn a hive and its Brutes and Spitters stop coming.
- The Mire runs faster over a hive's rot. Troops standing on the rot push it back a hex every few seconds; it grows back when they leave.
- Waves build: a thin vanguard first, then the main body with its strains, then the crest, the heaviest push, a few seconds later.
- The Mire's front glows where it is advancing and dries to a pale crust where it is losing ground, and streaks show which way it flows.
- A Brute's slam ring now sits where the blow lands; Spitters mark a reticle before they spit.
### Interface
- Wave notices name the Brutes and Spitters coming, and banners mark the main body and the crest.
- Breather rewards are always the same three: reinforcements, a vehicle group or a supply cache. The turret section, the artillery barrage and the weapon upgrade are gone.

## Screenshots (1920x1080, `tools/fb-shots.mjs --scenario=mire`)
Before = `player_lateperf2_after` (b9dc58d3) with b9dc58d3's server; after = `player_mire` with this branch's server. The
after staging (`fbmire`) also keeps 3 Brutes and 2 Spitters in the tide and pours the tide for 600 s (was 300 s).
- Before: `D:/Projects/se_scratch/shots/mire_before/` (mire_wide_*, mire_edge_*, mire_creatures_*, mire_hive_*, mirescale_*).
- After: `D:/Projects/se_scratch/shots/mire_after/` (same names) and `D:/Projects/se_scratch/shots/mire_after_strains/`
  (mire_strain_brute_close / _tactical, mire_strain_spitter_close / _tactical).
- Client frame rate over the 24 shared shots (other lanes' Unity builds were running, so noise): before mean 38.0 fps,
  after 44.6 fps; no regression.

## Play Mode checks (for the user)
- A Brute walks ahead of the tide to your line, rears (a ring on the ground where it will hit), then smashes; small arms
  barely mark it, an AT gun or a tank does.
- A Spitter's sac swells and glows, a reticle marks the ground, a burning glob arcs over and lands as live tar.
- From wave 3: the "THE MAIN BODY" and "THE CREST" banners and horns some seconds into the wave.
- Park two armed squads in a hive's rot: it shrinks a ring every 4 s (the rot dries and flakes).
- The breather reward offers exactly Reinforcements / Armoured (Vehicle) group / Supply cache.
