# mire2: the Mire, polished and hard to beat

Lane `fb/mire2`, base 68d90003. Brief: `BRIEF-1228b.md`.

User request: the mode should look and play polished, with more enemies and modifiers that make it harder and more fun. With the current strategy it is impossible to lose once you survive wave 2. Rename the mode in the UI, add a difficulty selection, and drop the cheesy look. Switching a lobby to the Mire switches it to the Mire UI. The Mire UI picks a player count, not 2v2/3v3/free for all.

## Items

### 1. Balance hole: proved, explained, fixed (done)

**Proof.** `tools/blight-sim.mjs` ran hollow_vale, Veteran, the scripted turtle (`--turtle 2 --players 2 --waves --seed 3`), against the base server and against the new one.
- At income 1 the base run hits the 60 min limit at wave 26 of 30 and is never in danger.
- At income 2 it wins 30/30. Kills to losses are 1055:1, and losses stay under 8 % of the army until wave 16.

**Why.**
- The director's siege grade only rises when the wall loses almost nothing.
- Its "lost" counts building damage, so a static wall that soaks damage and is repaired by engineers never raises the grade.
- Every wave comes head-on into the same wall.
- No wave can go over, under or round the wall: the only answer was "more of the same", and the gate, AA and flamers already kill that.

**Fix (server).**
- New strains:
  - the **Bulwark**, a slow armoured mound whose ward halves the damage pack hits deal to the creatures round it;
  - the **Delver**, which tunnels under the wall, is telegraphed by a tremor trail and erupts behind the line;
  - the **Swarm**, a low-flying cloud that only AA and small arms can hit (`lowair`).
- **Wave mutations** (`mireMutations.js`):
  - Fast Tide ×1.2 speed;
  - Armoured Hides ×1.35 health;
  - Night of the Swarm: three times the swarms, and the night;
  - Acid Rain: wears buildings 0.22 %/s to a floor of 25 %; engineers repair it;
  - Splitting: a Brute splits into two on death;
  - Swollen Hives: ×1.25 strains, and every approach opens. From wave 12.
- How mutations come:
  - rolled from wave 4, more often as waves grow;
  - always one on a surge wave (every fifth);
  - two from wave 20 and on the finale;
  - each mutation trims the wave's mass by 15 %, so it is a change of shape and not just more mass;
  - the next wave's mutation is announced in the breather.
- **Flanks**: from wave 4 a share of the wave (22 %, +3 % a grade, at most 45 %) comes down a second lane.
- The siege grade also rises ×1.3 faster when losses are below a quarter of target.
- Lobby rules: `blightMutations` (rolled / every wave / off) and `blightModifier` (a standing mutation on every wave).

**Numbers.** Per wave: wave size, then units lost as a % of army value.
- Before, income 1:
  - waves 1–9 at 0–6 %; w10 4601/43.9 %, w11 3426/7.5 %, w12 5177/5.4 %;
  - w13 7.1 %, w14 13.9 %, w15 19.0 %, w16 12.6 %, w17 18.1 %, w18 13.3 %, w19 18.9 %, w20 32.6 %, w21 11.1 %, w22 25.7 %, w23 15.1 %, w24 14.8 %, w25 34.8 %;
  - **time limit at wave 26/30, never close.** Killed 256k, lost 417.
- After, income 1:
  - w1 0 %, w2 0 %, w3 0.8 %, w4 1.3 %, w5 6.3 % (surge, Splitting), w6 2.2 %, w7 4.2 %, w8 3.3 %, w9 7.0 %;
  - w10 11.4 %, w11 6.1 %, w12 14.4 %, w13 21.5 % (Swollen Hives), w14 5.6 %, w15 15.0 %, w16 10.5 %, w17 8.1 %, w18 10.6 %;
  - w19 37.7 % (Acid), w20 66.0 % (Splitting + Hives), w21 62.5 %, w22 96.0 %;
  - **overrun at wave 23/30, 51 min.**
- Before, income 2:
  - w1–16 at 0.8–8 %, w17 15.3 %, w18 20.7 %, w20 32.8 %, w23 52.1 %, w28 45.4 %, w30 68.9 %;
  - **won 30/30, 69.5 min**, k/l 1055.
- After, income 2:
  - w1–12 at 0–3 %, w13 10.3 %, w14 9.9 %, w15 14.0 %, w16 8.8 %, w17 21.4 %, w18 25.4 %, w19 22.0 %;
  - w20 73.6 %, w21 36.5 %, w22 56.6 %, w23 58.3 %, w24 51.9 %;
  - **overrun at wave 25/30, 56 min**, k/l 337.
- Tuning history. These were too harsh; the mutations alone caused the early collapse:
  - the first version (×1.3 / ×1.45, hives ×2 from wave 8) was overrun at w15 on income 1 and at w24 or w26 on income 2;
  - with mutations off, income 1 was overrun at w27.
- Logs are `sim_*.log` in the lane scratchpad.
- The scripted turtle never adapts: it never builds AA against swarms or pulls a reserve behind the wall. A human who reacts should last longer than these numbers.

### 2. New enemies and mutations, with server tests (done)

- `server/sim/mireStrains.js` was rewritten for five kinds. `server/sim/mireMutations.js` is new.
- Tests:
  - `test/mire-mutations.test.js`, new, 12 tests: the rules, rolls, every effect, acid by time, the HQ rate, determinism and persistence;
  - `test/mire-strains.test.js`, extended to the new strains;
  - `test/blight-director.test.js`, expects `DIRECTOR.upFast`;
  - `test/horde-mode.test.js`, adds the 6-player seat check.
- The wire adds fields at the end of the horde block:
  - `mu: [current, next, standing]`;
  - `sd`: digging delvers;
  - `fk`: the flank lane.
- Events: `strain` dig/rise/erupt/split, `swarm`, `flank`.

### 3. The look (done; one open polish note)

- **Slick.** `MireHeap.hlsl` `MireTar` replaces the chitin carpet in `MireSlick.shader`. It is glossy, viscous tar:
  - slow swells;
  - ropy folds along the flow, only in patches, fading before they alias;
  - bubbles that swell, pop and ring, with an ember at the centre;
  - a tight specular over the whole surface, a wet bead along the edge and a faint oil film.
  - The fingerprint-contour look at command view seen in the first capture is gone.
- **Creatures.** The Bulwark, Delver and Swarm are made in Blender (`tools/blender/build_mire_strains2.py`). Each has 2 LODs and a VAT with clips for run, wade, attack, rise, slump and roar.
  - They are drawn instanced through `MireStrains.cs` / HordeBatch.
  - No per-unit objects. LOD1 of the swarm casts no shadow.
- **Telegraphs.**
  - Delver: a tremor-trail scuff every 0.4 s, a slam ring before it erupts, and a minimap ping.
  - A one-time banner for each new strain.
  - Flank: a ping, a horn and a banner.
  - Mutations are named in the wave caption, the objective line and the breather notice.
- **Audio.** The swarm chitter and the flank horn reuse the recorded Blight set.
- **Open.** In close-up the slick's smooth slopes show fine striation, which looks like specular aliasing in the tight highlight. It is not visible at tactical or command zoom. Worth a look if close-up cameras are a priority.

### 4. UI (done)

- **(a) Rename.** Every user-facing mode or enemy name now comes from `UI/ModeNames.cs` (`Mode`, `Enemy`, `EnemyLower`, `ModeUpper`, `EnemyUpper`). The current names, "Blight" and "The Mire", are kept until the user picks.
- **(b) Difficulty.**
  - It is the first row of the Mire's Threat block on the setup page.
  - In a Mire lobby the host now sets Difficulty, Mode, Mutations and Standing modifier in the Mire header at the top of the room, in a 2×2 grid.
  - Before, they sat under the map list. Guests read the threat line.
- **(c) Restyle.**
  - Gone: the animated tendril backdrop, the flicker, the glow, the italics, the serif title and the purple prose.
  - Now: a plain olive-grey panel, a muted rust accent, a still vignette, Barlow labels and a one-paragraph briefing.
  - The wave announcement uses Barlow 40px; it was Cormorant 52px.
- **(d) Mode switch.** Setting a lobby's victory to Blight switches the room to the Mire look: the header, the player-count row and the seats card. Switching back restores it.
- **(e) Player count.**
  - The setup page offers 1–8 players.
  - The lobby offers 2–8, mapped to formats on the wire (1v1, ffa3, 2v2, ffa5, 3v3, ffa7, 4v4).
  - The Teams / Free-for-all picker is hidden in a co-op Mire room.
  - Server `hordeSeats` now caps at 8 (it was 4).

## Verification

- Targeted tests: blight-*, horde-*, mire-*. 108 tests, all pass.
- Full run:
  - `node --test --test-concurrency=2 test/*.test.js`: **1019 tests, 1018 pass, 0 fail, 1 skipped**;
  - `npm run test:load`: **pass**, tick p95 24–28 ms.
  - Both ran on adad9b12. After that, only the dev staging (`devFeedbackScenario.js` fbmire task) changed on the server; no test covers it.
- Unity build: `D:/Projects/se_scratch/fb/player_mire2/ShatteredEmpires.exe` (Mono, 0 errors), last built on 0011aaf4's tree.
- Screenshots at 1920×1080:
  - Menus. After: `D:/Projects/se_scratch/fb/mire2_shots/after_menu/`. Before: `.../before_menu/`. Pages: `menu_blight_hud`, `menu_blight_teams_hud`, `menu_blight_versus_hud`, `menu_lobby_hud`, `menu_lobby_blight_hud`.
  - Slick at command and tactical zoom. After: `.../after_mire/mire_wide_0..2`, `mire_edge_0..2`. Before: `.../before_mire/` with the same names.
  - Each strain, close and tactical: `.../after_mire/` and `.../after_strains/` (`mire_strain_<brute|spitter|bulwark|delver|swarm>_<close|tactical>`).
  - The fbmire staging runs a mutated wave (Armoured Hides + Acid Rain), so these are mutation-wave frames.
  - There is no before for the new strains, because they did not exist. In the base, the fbmire task never ran live (the bug fixed in 0011aaf4), so the base has no strain frames at all. The old Brute and Spitter are in `D:/Projects/se_scratch/shots/mire_after_strains/`.
- Not captured: the HUD caption during a mutated wave. The fb mire groups shoot without the HUD.

## Merge notes (expected conflicts)

- `MainMenu.Blight.cs`: `BlightOptions` gained per-setting groups and a `part` argument. airctl removes map events from the same function.
- `GameBootstrap.Horde.cs`, `GameBootstrap.FeedbackShots.cs`, `HordeHud.cs`: cinecam's recap touches them too.
- `actionCombat.js`, `weapons.js`: `lowair` targeting. airctl edits air targeting.
- `matches.js`: `hordeSeats` cap.
- `SE.Menu.uss`, `SE.Hud.uss`: the Mire block and the announcement font.
- `MainMenu.cs`: lobby Mire header and players row (lobby layout).

## Play Mode checks for the user

- Host a Mire lobby. Set the difficulty in the header. Change players 2→6 and check that the open seats follow.
- Switch victory to Domination and back.
- Play Veteran to wave 10 or so:
  - the Delver tremor trail and eruption;
  - the swarm over the wall (AA answers it);
  - the flank banner and its lane;
  - the "next wave: <mutation>" notice in the breather.
- Check that Acid Rain wear is visible and that engineers repair it.

## Decisions for the user

- The final name: edit `ModeNames.cs`. See the proposals in the lane report.
- Whether Veteran is now the right difficulty: a strong scripted wall falls at wave 23–25 of 30.
- Whether 8-player co-op squads are fine for CPU on the scale target.

## Release notes

### Gameplay
- The Mire no longer stalls against a static wall: it reads a defence that loses nothing and answers with flanks down a second lane, tunnelling Delvers and low-flying Swarms. Waves 20 and up now press even a strong base hard.

### Mire
- New strains: the armoured Bulwark shields the creatures round it, the Delver tunnels under your wall and erupts behind it, and the Swarm flies low over walls; only AA and small arms can hit it.
- Wave mutations: Fast Tide, Armoured Hides, Night of the Swarm, Acid Rain, Splitting and Swollen Hives. The next wave's mutation is announced in the breather; surge waves always carry one.
- New lobby rules: Mutations (rolled, every wave or off) and a Standing modifier that applies one mutation to every wave.
- Co-op against the Mire now takes up to 8 players.

### Visuals
- The Mire's slick is now glossy, viscous tar that heaves, ropes along its flow and bubbles, instead of a carpet of shells.
- Delvers leave a tremor trail before they erupt; new strains and flanks are flagged with a ping and a one-time banner.

### Interface
- The Mire's setup is plainer and easier to read: difficulty first, then mode, mutations and modifier, with each rule's help in full.
- Pick a player count against the Mire instead of team formats. A lobby switched to the Mire takes its look, and the host sets the threat at the top of the room.

