# miremoves: the Mire's moves (Round 2, fun and visuals)

Status: **done**. The design is in docs/blight/DESIGN.md §11.

## What was built
The wave director (`hordeDirector.movesFor`) gives each co-op wave a number of moves:
- none before wave 3 and none on the breather wave;
- one on each build-up wave and two on the surge;
- one more every 15 waves and one more on the finale;
- tier multipliers: Recruit 0.55, Veteran 1, Nightmare 1.2, Apocalypse 1.5.

`server/sim/mireMoves.js` plays them out. Each move has a tell (an `mmove` event at d:0, a ground marker, a minimap ping and a deformation of the slick) and does nothing until the tell ends. The first time each kind appears, a notice names its counter.

| Move | Tell | Counter |
|---|---|---|
| Flank surge (from wave 3) | 4 s: chevrons sweep round the perimeter, the slick ripples and leans | A mobile reserve; defend every approach |
| Breach pile (from wave 7) | 3 s tell, then a pile that must stand 9 s at its crest height; ring markers fill toward the crest | Shell or burn the mound: under 45 % of its peak it collapses |
| Tendril lunge (from wave 4) | 1.5 s: the slick bulges and stretches, a lane and a reticle on the target | An infantry screen (screened targets are never picked); fire at the bulge (under 60 creatures it fizzles) |
| Tar volley (from wave 12) | 2.5 s: a pile of 2 or more layers coils, a reticle on the target | Artillery on the piles (a pile shot under half fizzles) |

The burrow ambush already exists (`burrow` groups), so it was not duplicated. Spore fog was left for the fog lane.

How the moves act on the field:
- Zones that mire.js `advect` asks about per hex (direction, run, pile). They are rebuilt from the saved records each step, so play is deterministic and survives a restore.
- One-off transfers use `mireTake` and `mirePour`.
- There is no per-creature work.

What is saved and sent:
- State: `h.mv`, saved with the horde state.
- Wire: `mv`, one 12-number record per live move.
- What each move cost the defenders: `movesLoss`, which `hordeCreatures.wound` calls.

AI (`actionAIMireMoves.js`, kept minimal):
- **Flank:** up to 6 mobile armed vehicles go to the line on the weak side.
- **Breach, lunge and volley:** ready guns bombard the pile, bulge or coil.
- **Lunge target:** steps back from the bulge.

`game.horde.moves` (`[{x, z, n}]`) feeds the blightally lane's `blightThreat` with live flank, breach and lunge targets.

Decisions made during tuning:
- **The breach crests only after the pile has stood 9 s.** In the first build the pile reached its crest during the tell, so no counter was possible.
- **Flank surges no longer crowd out the other moves.** A flank finds a target almost every time, and in the first sims it made up 81 % of the moves fired. While flanks outnumber the others, a flank now waits up to 4 attempts for another kind; flanks fell to about 60 %.
- **The AI's flank reserve stands just inside the line.** It used to go outside the perimeter in assault mode, where it bled out.
- **Each move reads the base under the most pressure.** The context anchors on the headquarters with the most heavy mass round it and looks 18 units out from it (it was 30), so a move reads one base, not a cluster of cities.
- **Move markers sit on the top of the heap** (`HordeTelegraphs.Top` via `MireBodies.HeapTop`). Drawn at ground level, they were hidden under the tar.
- **The staging calls `addDevTask`.** A sandbox can be staged before its first tick; the staging task was then never added and no move played.

## Files
- Server:
  - new: mireMoves.js, actionAIMireMoves.js
  - changed: mire.js (hooks `mireMoveHooks` and `mireTake`; run and pile in advect), horde.js, hordeDirector.js, hordeCreatures.js, actionAI.js, actionGame.js, devFeedbackScenario.js (`fbmoves`)
  - tools: blight-sim.mjs (per-move stats), fb-shots.mjs (`--scenario=moves`)
- Client:
  - new: MireMoves.cs (`MireMoveSet`)
  - changed: MireHeap.hlsl and MireHeap.cs (slick and body lift), MireBodies.cs, HordeState.cs, HordeTelegraphs.cs, HordeMinimap.cs, GameBootstrap.Horde.cs (sounds, banners and first-time counter notice), GameBootstrap.FeedbackShots.cs (group `moves`)
- Tests: test/mire-moves.test.js (9 tests), Tests/MireMovesTests.cs (3 EditMode tests).

## Numbers (tools/blight-sim.mjs, Survival, 100 min cap)
Setup:
- Maps: last_bastion (seeds 3–5), hollow_vale and citadel_hill (seeds 3–4).
- AI and turtle defenders.
- 14 runs per tier.
- "Before" is the unmodified server. "After" is the final code before merging feature/unity-client.

| Tier | Runs | Won (min) | Lost on wave 20+ | Median wave | Mean wave | Units lost per wave | Value lost per wave |
|---|---|---|---|---|---|---|---|
| Veteran before | 14 | 2 (69.8, 70.9) | 5 | 21 | 19.6 | 11.7 | 2,586 |
| Veteran after | 14 | 2 (70.9, 71.5) | 4 | 19 | 19.6 | 11.4 | 2,539 |
| Nightmare before | 14 | 0 | 4 | 15 | 15.3 | 14.6 | 2,930 |
| Nightmare after | 14 | 0 | 0 | 11 | 12.9 | 10.7 | 2,278 |

Moves across the 28 "after" runs (fired / landed / beaten, and the value lost to them):

| Move | Fired | Landed | Beaten | Value lost |
|---|---|---|---|---|
| Flank | 237 | 129 | 106 | 67,954 |
| Breach | 76 | 51 | 25 | 64,645 |
| Lunge | 63 | 60 | 2 | 10,611 |
| Volley | 12 | 10 | 2 | 6,839 |

The sims are very noisy. Identical configurations range from wave 6 to wave 35, and many runs collapse on waves 7–11 before and after this change; that is the existing early-wave balance, not this lane.
- **Veteran:** on par with the baseline. Wins still take about 70 minutes.
- **Nightmare:** somewhat harder.
- **Moves land:**
  - a breach pile the AI does not shell costs about 1,250 per crest;
  - a lunge costs about 170 per lunge, and the AI never screens its guns, so lunges almost always land.
- **Earlier tuning passes:** the folder D:/Projects/se_scratch/fb/miremoves_sim holds before, after, after2, after3, after4 and after5.

## Verification
- After merging feature/unity-client (blightally):
  - `npm test`: 768 tests, 767 pass, 1 skipped; the load test passes.
  - EditMode: 15 pass, 1 skipped.
  - last_bastion, Veteran, AI defenders, seeds 3–5: all three won, at 70.3, 71.0 and 69.6 min, with every move kind firing.
- Before the merge, `npm test` gave 760 tests, 759 pass, 1 skipped; the load test passed. This includes the 9 new tests: each move triggers, is telegraphed before it acts, gives one counter notice and resolves; a shelled breach collapses; a shot bulge fizzles; a screened gun is not picked; play is deterministic; a mid-move save restores; the director plays a wave's moves.
- Unity batch compile: clean. EditMode: 13 pass, 1 skipped (3 new MireMoves tests). Player build: OK.
- Captures: D:/Projects/se_scratch/fb/miremoves_shots (`node tools/fb-shots.mjs --scenario=moves --only=moves`).
  - Breach rings and fill, volley rings and lunge lane: read clearly at operational zoom.
  - Flank: the chevron arc and the weak-side ring read, but on the sandbox map the weak side is a neighbouring city about 20 units from the HQ, so its marker sits away from the mass.

## For the lead
- **Merge:** feature/unity-client is merged in (blightally, blightcore).
  - Conflicts were all keep-both, in DESIGN.md (moves are now §11), actionAI.js, actionGame.js, devFeedbackScenario.js, horde.js, blight-sim.mjs, fb-shots.mjs, FeedbackShots.cs and HordeState.cs.
  - `game.horde.moves` is filled for blightally's `blightThreat`. It is transient: in TRANSIENT and rebuilt each step.
  - On lane maps, my flank reserve stands down and leaves the reserve to actionAIBlight.
- **Worm targeting:** out of scope; it gets its own lane.
- **Workshop folder:** copied locally only and never committed.

## Release notes
### Blight
- The Mire now has moves. Mid-wave it may surge round to your weakest side, pile against one stretch of wall to climb it, lash a tendril at an exposed gun, or fling tar over your walls. Each one is telegraphed on the ground and the minimap first.
- Every Mire move has a counter, named the first time it appears. Keep a mobile reserve against flank surges, shell breach piles before they crest, screen your guns with infantry against tendrils, and put artillery on the piles that throw tar.
- Moves come with the wave's rhythm: none on the breather after a surge, more on the surge and the finale, and more often on harder tiers.
- AI allies answer the Mire's moves: they shell breach piles and coiling mounds, pull their guns back from a bulging slick and send a reserve to the threatened side.
