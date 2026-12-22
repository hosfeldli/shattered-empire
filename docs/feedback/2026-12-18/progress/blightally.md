# blightally: the AI as a Blight defender and ally, the fallen ally's handover, breather rewards

Lane `fb/blightally`, worktree `D:/Projects/se_scratch/fb/blightally`, from `feature/unity-client` 62e5e14. Design:
`docs/blight/DESIGN.md` §10. Numbers: `docs/blight/BALANCE.md` §10.

## Evidence

Telemetry, match e61a5e (0.12.0, last_bastion, Veteran Survival), seat 1, the AI ally:
- Income fell from about 1,750 to 460 materials a minute.
- It kept 1,000-1,700 materials banked while its army fell from 70 units to 13 and its buildings from 17 to 2-6.
- At t=1869 it logged "Stalemate (front unchanged for 6 min): strategic strike programme", then built a Strategic Missile
  Facility and an Advanced Systems Lab: it was saving for a nuke against the Blight.
- It struck hives repeatedly, mid-wave too.
- It died at about minute 65. Its units and income vanished with it.

In the code:
- The old gate hold (`laneHold`) only took gates within 50 of home. On last_bastion the East Gate is 51 from both starts,
  so nobody held it.
- Two AIs both held their own nearest gate, so they stacked on the same side.
- `strategicProgram` counted the Blight among its rivals.

Lane geometry from a probe:

| Map | Lane | Opens on wave | Distance from start 0 | Distance from start 1 |
|---|---|---|---|---|
| last_bastion | West | 1 | 18.7 | 16.5 |
| last_bastion | North | 4 | 46.1 | 26.7 |
| last_bastion | East | 1 | 51.0 | 51.2 |
| last_bastion | South | 4 | 27.9 | 46.1 |
| hollow_vale | North | 1 | 26.2 | 43.7 |
| hollow_vale | South | 3 | 42.3 | 23.3 |
| citadel_hill | West | 1 | 22.9 | 47.5 |
| citadel_hill | Quarry | 2 | 31.8 | 12.1 |
| citadel_hill | Mill | 5 | 49.6 | 40.5 |

## What changed

### 1. The AI as a Blight defender (`server/sim/actionAIBlight.js`, new; called from `actionAI.blightStep`)

- **Sectors** (`blightSectors`, cached per tick).
  - A human's lane: one where the human has units or field works worth at least 250, and a quarter of their own total,
    within 14 of the gate.
  - The AIs share the rest: lanes are handed out nearest first, with a load penalty of 15 for each lane already taken.
  - Every lane has an owner, so the East Gate is held. A scripted stand-in (`civ.standIn`, the sims' turtle) counts as
    human.
- **Deployment** (`blightDefend`): the infantry screen ahead of each of its gates in use, the artillery 2.6 behind, and
  the vehicles as a reserve behind the hottest lane.
  - It holds from 25 s before the wave. A lane that opens next wave is held from the start of the breather.
  - An AI with no lane in use supports the teammate's most pressed lane.
- **Breaking.** A lane whose local strength falls below 35 % of its wave peak, with the Mire massed there, falls back
  urgently. It goes to the teammate's line (a human's first), else the teammate's HQ, else home.
- **Field works** (`fortifyLanes`, between waves). At every gate of its sector that is open or opens within two waves,
  the 13-slot gate set goes up, plus a trench across the gate every 150 s. The coming wave's lanes come first.
  - A bare gate there (fewer than four works) is built on a 40 reserve, with cheap wire and barricades when the bunker
    is out of reach. In a probe, seat 0 built nothing at its East Gate before wave 4 under the normal 280 reserve.
- **Rebuilding.** A lost work's slot is empty on the next pass and is rebuilt. Lost units are retrained by the normal
  production plan, toward the Blight army limit.
- **No nuke against the Blight.** `strategicProgram`'s rivals exclude the Blight. Hive strikes in co-op are only made at
  70 % or more of the army limit, outside a wave, with more than 35 s of breather left. A strike in progress is
  recalled when the wave starts.
- `fortifyGate` moved here from `actionAI.js`, which still re-exports it.

### 2. A fallen ally hands over (`server/sim/hordeAllies.js`, new; from `ActionGame.checkVictory`)

In the Blight co-op modes (not an Outbreak), when a seat with a living teammate is eliminated:
- **Units and works.** Its surviving units (but not its free base engineers) and its field works go to the nearest
  living teammate. Unit jobs are cleared.
- **Stockpile.** 60 % of its materials and energy are split among the heirs.
- **Stipend.** Half its own income average (an EMA with τ 180 s, sampled every 10 s, that leaves out any income it had
  itself inherited) is paid to the heirs for the rest of the match (`h.bequest`, added in the rates pass).
- **Army limit.** The heirs share +50 % army limit (`capacity.inherited`). The supply tooltip shows "+N from a fallen
  ally".
- What the fallen seat had itself inherited passes on in full.
- **The director.** Its strength already skipped dead seats (`strengthOf`). The fallen seat's share of the income average
  now leaves `h.dir.inc` at once.
- **The players count.** `h.squad` keeps the match's starting count, so the base army limit does not drop. The breather
  supply drop is now shared by the living seats (× squad / living, not × √).
- `h.handovers` keeps a record of each handover. Each heir is told what passed to them.

### 3. Breather rewards (`server/sim/hordeRewards.js`, new; client `HordeHud.Rewards.cs`)

- **The offer.** At each breather every living seat is offered three of these: reinforcements, an armoured group, a
  turret section, a weapon upgrade (from wave 3), an artillery barrage (from wave 4) or a supply cache.
  - Value: (220 + 42 × wave) × the tier factor.
  - The draw is a hash of the seed, the wave and the seat. It never touches the match RNG.
- **The pick.** `blightPick { i }` is validated (`unavailable`, `none`, `picked`, `closed`, `invalid`) and applied by the
  server.
  - An AI seat picks at once, by its army against its limit, the works at its line, its materials and the wave.
  - A human's open offer is settled with that choice when the wave starts ("Reward chosen for you").
- **Saving.** Offers, picks, barrages and shells in flight are saved. Barrages fire at the largest Mire mass near the
  seat's line once the wave comes.
- **The director.** It needs no special rule: the reward's units and works count in its strength.
- **The client.** Three compact cards under the wave panel during the breather, chosen with 1 / 2 / 3 or a click. While
  the picker waits, the digits are not taken as control groups. `HordeState` parses `rw` only when an offer, wave or
  pick changes.

### Tools

- `tools/blight-sim.mjs`:
  - per-seat fall time and wave (`seats`), and the `handovers` and `rewards` counts;
  - turtles are marked `standIn`;
  - `--trace [--every N]` prints each seat's army, base, stock and the Worms every N ticks.
- `tools/fb-shots.mjs --scenario=reward` (staging `fbreward` in `devFeedbackScenario.js`, group `reward` in
  `GameBootstrap.FeedbackShots.cs`, with the hook `HordeHud.DevChooseReward`).

### Hook for the miremoves lane

`actionAIBlight.blightThreat` reads `game.horde.moves`, a list of `{ x, z, n }`. Each entry near a gate adds n (or 60)
to that lane's threat. If the director publishes its scheduled moves there, the AI reinforces the lanes they head for.
I did not touch `mire.js` or the director's move scheduling.

## Results (blight-sim, Survival, all four tiers, seeds 3/4/5, last_bastion + hollow_vale + citadel_hill)

Before is 62e5e14 plus the per-seat instrumentation only (a copy at `D:/Projects/se_scratch/fb/blightally_base`). The
outputs are in `D:/Projects/se_scratch/fb/blightally_sims/` (`before_*`, `after1_*`). The full table is in BALANCE §10.2.

| Config | Tier | Won before → after | Mean wave before → after | AI seats standing at the end, before → after |
|---|---|---|---|---|
| AI + AI | Recruit | 8/9 → **9/9** | 19.9 → 20.0 | 13/18 → 18/18 |
| AI + AI | Veteran | 3/9 → 9/9 | 20.3 → 30.0 | 5/18 → 16/18 |
| AI + AI | Nightmare | 0/9 → 0/9 | 15.1 → 30.2 | 0 → 0 (mean seat time 29 → 59 min) |
| AI + AI | Apocalypse | 0/9 → 0/9 | 8.8 → 20.8 | 0 → 0 (15 → 33 min) |
| turtle + AI | Recruit | 6/9 → 9/9 | 18.8 → 20.0 | 6/9 → 9/9 |
| turtle + AI | Veteran | 0/9 → 6/9 | 19.6 → 26.7 | 0/9 → 6/9 |
| turtle + AI | Nightmare | 0/9 → 1/9 | 12.0 → 25.9 | 0/9 → 1/9 |
| turtle + AI | Apocalypse | 0/9 → 0/9 | 10.8 → 13.1 | 0/9 → 0/9 |

Against the targets:
- **The AI pair wins Recruit everywhere.** Met: 9/9.
- **On Veteran the AI ally survives most runs the human side survives.** Met: in all 6 turtle wins the AI ally is
  standing at the end. Before, there were no turtle wins at all.
- **Turtle + AI on Veteran still sometimes loses between waves 20 and 35.** Met: it lost 3 of 9, on waves 25, 23 and 12.
- **Handovers.** 40 handovers ran, one for every elimination that had a living teammate.
- **Rewards.** Rewards were picked at every breather: a full Veteran run makes 58 picks.

The AI pair on Veteran is now 9/9. The director still scales the waves to the defence, and Nightmare and Apocalypse
are still never won by AIs.

### Not solved: the first Worm on an AI headquarters

Most early AI deaths happen on wave 5-6, between minutes 10 and 13. Of the 53 AI seat deaths at Nightmare and Apocalypse,
11 came that early, and so did the ally deaths in the 3 lost Veteran turtle runs. The cause is the first Worm:
- It leaps toward the nearest player structure, so it lands on an AI headquarters behind the lines.
- It strikes the same spot until the headquarters falls, healing from the slick while it is under the ground.

The trace (`--trace`): on last_bastion, Veteran, seed 3, 39 ally units at the headquarters did not stop it, and the
headquarters fell in about 25 s.

I tried a base guard: it sends the reserve, the guns and part of the screen to the structure the Worm heads for. I ran
it on Veteran and Nightmare, three maps, both configurations. The results moved both ways (one Nightmare pair lost on
wave 7 instead of 35, and one Veteran turtle win became a loss), so I removed it. The fix belongs to the Worm's tuning
or targeting, which is the worm lanes' work.

## Verification

- **npm test** (`node --test test/*.test.js`): 759 tests, 758 passed, 1 skipped, 0 failed. That is the 751 from before
  plus the 8 new ones.
- **Load test** (`npm run test:load`): 1 of 1 passed. Four 12-empire matches on 256×256 maps stayed within the 100 ms
  tick budget (worst p99 69 ms).
- **New tests.**
  - `test/blight-ally.test.js`, 8 tests:
    - the handover: units, works, stockpile, stipend, army limit, director and save;
    - no handover without an heir or outside the Blight;
    - the reward draw is deterministic and scales;
    - `blightPick` validation, a single pick per breather, closing at the wave, settling an open offer;
    - save and restore of an offer and a pick, with an identical continuation;
    - the AI's sensible picks;
    - sectors on last_bastion: the East Gate is held, two AIs split the lanes, a human's lane is respected;
    - both AI seats fortify their own lanes over the first waves.
  - `unity/.../Tests/BlightRewardsTests.cs` (EditMode): `rw` is parsed per seat, an unchanged offer is not re-parsed, a
    pick is followed, and the offers close with the wave.
- **Unity 6000.3.28f1 batch run on this worktree** (under the editor lock; Workshop copied from the main checkout, not
  committed): 0 CS errors; EditMode 12 tests: 11 passed, 1 skipped (the existing ignored case), 0 failed.
  - Windows player build: `D:/Projects/se_scratch/fb/player_blightally/ShatteredEmpires.exe`.
  - `unity/ProjectSettings`, `SE_URP.asset` and `UniversalRenderPipelineGlobalSettings.asset` were restored with git
    checkout after each run.
- **Capture:** `node tools/fb-shots.mjs --player=… --scenario=reward --only=reward` →
  `D:/Projects/se_scratch/fb/blightally_shots/` (`reward_0_offer.png`, `reward_1_chosen.png`, `reward_2_confirmed.png`).
  - The wave panel first read "NEXT WAVE IN 16666:33": the fbreward staging holds its breather for 1e6 s. No real path
    sets a phase that long (prep and breathers are minutes; picks and handovers never touch `phaseEnd`). A phase
    countdown above 99:59 now reads HELD (`HordeHud.Countdown`, EditMode test `A_held_phase_reads_HELD_not_a_huge_clock`),
    and the reward hint drops its timer. After the rebuild, EditMode ran 13 tests: 12 passed, 1 skipped, 0 failed.
  - Port 8097 was taken by the miremoves lane's capture, so I used port 8123.
  - The first capture showed no cards. `UiKit.Fx` hides its element, and I had called it after showing the box. The
    picker now uses `UiKit.Show` and `UiKit.Hide`. The build and capture were redone.

## Release notes

- Blight co-op: AI allies now hold their own sector. They take the gates you are not holding, split the lanes between them (the far East Gate on Last Bastion too), and garrison a newly opened lane during the breather before its first wave.
- AI allies keep their artillery behind an infantry screen and a mobile vehicle reserve behind the hardest-pressed gate, fall back to your line when a gate breaks, and fortify and rebuild their gates between waves.
- AI allies no longer save for strategic missiles against the Blight, and only strike hives between waves when their army is strong; a strike is called back when the wave comes.
- When a Blight co-op teammate falls, their surviving units and field works pass to the living teammates, with 60% of their stockpile, half their income for the rest of the run and a larger army limit.
- The Blight's supply drop between waves is now shared in full among the surviving players, so losing a teammate no longer loses most of their share.
- New: breather rewards. After each Blight wave choose one of three (reinforcements, an armoured group, a turret section, a weapon upgrade, an artillery barrage or a supply cache), with 1 / 2 / 3 or a click. Rewards grow with the wave.
- An artillery barrage reward fires its salvos at the largest Mire mass near your line once the next wave arrives.
- If you don't choose a breather reward before the next wave, one is chosen for you.
