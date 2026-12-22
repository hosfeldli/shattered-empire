# blightcore: Blight Survival could not be lost on Veteran

Lane `fb/blightcore`, from `feature/unity-client` 5f93e3f, with the wormdeath merge added at f1bcdd0.

The user's 0.12.0 run was Veteran Survival. It was impossible to lose and had no end: 236 min, wave 70, about 844k kills for 292 losses.

## Evidence

Telemetry: match e61a5e, last_bastion, 1 human + 1 AI ally.

| Seat | Minute | Units | Army value | Income/min | Notes |
|---|---|---|---|---|---|
| Human | 15 | 42 | 3,595 | | |
| Human | 45 | 151 | 16,050 | 1,234 | 22 casualties |
| Human | 65 | 445 | 51,845 | 3,073 | |
| Human | 210 | 3,754 | 438,770 | | 53 buildings |
| AI ally | 25 | 69 | | | |
| AI ally | 45 | 16 | | | casualties 53 → 171 |
| AI ally | 70 | | | | dead |

The human reached 4,235 units at most.

Causes:
1. **The wave budget was blind to the defenders.** It was a fixed function of wave and player count. Once one player's economy snowballed, each wave was a rounding error.
2. **There was no army limit in Blight modes.** Supply was unlimited.
3. **Survival had no finish line.** A winning run could only end when the player quit.

## What changed

### Wave director: `server/sim/hordeDirector.js`, new

- **Strength.** Each wave it measures the defenders' strength: army cost × health share, plus field works, plus structures × .3, plus recent income (EMA, τ 180 s) × 120 s.
- **Sizing.** It sizes the next wave as c × strength × phase. It learns c from how much of that strength the last cycle actually destroyed: unit losses plus .5 × damage taken. It steers toward a target loss that rises with the wave and the clock: 2% + .25%/wave + .05%/min, max 20%, × tier pressure.
- **Tension curve.** The cycle repeats every 5 waves: a breather .65 after each surge, a build-up .85 / 1 / 1.12, and every 5th wave a surge of 1.35. The swing ramps in over 15 waves. The Survival last stand gets a further × 1.35.
- **Bounds.** The size is clamped between a floor (the old curve × .3 → .55, × time pressure after minute 8) and a ramped ceiling (curve × 4).
- **Learning steps.** Each wave c moves at most ×1.15 up or ×.8 down, so one bad wave cannot snowball.
- **State.** It is deterministic, stored in `h.dir` (saved by serializeHorde, defaulted in restoreHorde, state hash stable), and samples every 100 ticks.
- **Wire.** It adds `nx` (next-wave size between waves). The HUD shows "NEXT WAVE ~12.4k".
- **Bounty.** Bounty is scaled by √(curve / directed size), so a large wave doesn't pay a large bonus.
- **Hard tiers.** Hard tiers ease in their budget, hp and damage multipliers over 15 waves. The director now does the hard work, so Nightmare and Apocalypse no longer die on wave 5.
- **Pace.** The directed wave time limit is 70 s + 2 s/wave, which puts relief at about an hour of play.
- **Scope.** Versus and Outbreak are not directed.

### Army limit in Blight modes

- The limit is the era base 160 / 260 / 360 × tier (Recruit 1.15, Veteran 1, Nightmare .92, Apocalypse .85), less 3.5% per extra player (at least 80%). On Veteran solo that is 360 supply at the last era.
- It goes through `armyCapacity`, so queues, the AI army limit and the client's supply display all work unchanged.
- The tier line in the supply tooltip says that defences need no capacity.

### Survival finish line and Endless

- Survival now has a relief wave: Recruit 20, Veteran 30, Nightmare 35, Apocalypse 40.
- The relief wave is a 180-second "last stand" (budget × 1.3 plus a worm). The HUD shows "LAST STAND IN" and then "RELIEF IN m:ss".
- Surviving it wins the match with +5,000 score and the normal end screen.
- The new match rule `blightMode: endless` keeps going after relief. The relief is banked: a later overrun still reports "Relieved on wave X, overrun on wave Y" as a win.
- Holdout (15 waves) and Purge are unchanged.

### Tools

`tools/blight-sim.mjs` gains:
- `--turtle N`: N scripted turtle seats. They don't strike, they build the heaviest unit at every facility up to the limit, and they build works between waves.
- `--income X`
- `--seeds a,b,c`
- per-wave records
- kills to losses and peak army

## Decisions

- **A cap, not upkeep.** A cap is readable (one number already on the HUD), bounded on the server (unit count is the CPU cost), and reuses the existing queue and "army limit" logic for both humans and the AI. Upkeep would have been a hidden tax that still allowed 4,000 units with enough income.
- **Endless is a match rule, not a post-win prompt.** The end screen and win flow stay as they are, and multiplayer needs no new vote or UI. The relief is still credited.
- **The director scales to measured strength, not to the players' choice.** Turtling or massing no longer beats it; it only changes where the losses land.
- **The AI weakness was left alone.** That is Round 2 work, see below.

## Numbers

The before and after tables are in docs/blight/BALANCE.md §9.4. In short:

| Tier | Before: last_bastion (2 AI / turtle + AI) | After: last_bastion, 3 seeds (2 AI / turtle + AI) | After: other maps |
|---|---|---|---|
| Recruit | standing at 90 min, w32 / standing at 120 min, w41 (1,057 units) | won 3/3 at 49–50 min / won 3/3 at 50 min | hollow_vale won ×2; citadel_hill turtle won, AI pair lost w19/20 |
| Veteran | lost w27 / w7 / w20 / turtle standing at 120 min, w43, K/L 3,042; lost w29, w30 | won 71 min, lost w25, lost w11 / lost in the last stand (w30), lost w25, won 71 min | hollow_vale won 70 and 69 min; citadel_hill lost w8 and w26 |
| Nightmare | lost w5 / w30 | lost w25 / 20 / 15 / lost w25 / 26 / 25 | hollow_vale lost 35/35 (AI), won 80 min (turtle); citadel_hill lost w11, w31 |
| Apocalypse | lost w5 / w20 | lost w20 / 10 / 7 / lost w25 / 25 / 21 | never won (w7, w29, w7, w20) |

Losses per wave on Veteran are 4–19, and kills to losses are 220–2,080, down from 3,042 in the base turtle run and about 2,900 in the live match.

Holdout Veteran still wins 15/15 at 34 min. Purge Veteran still ends (w26 / w20).

## Notes for Round 2

- **The AI is a weak Blight defender.** The AI ally in e61a5e collapsed by minute 70, and in the sims the 2-AI pair loses every tier on citadel_hill and sometimes falls on wave 11 of last_bastion, when the third lane opens.
- **Where to look.** The director sizes to the pair's combined strength, so a weak AI seat drags the human down with it. Look at AI lane coverage, field works, and re-garrison when a lane opens.

## Tests

- **npm test:** `node --test test/*.test.js` gave 751 tests: 749 pass, 1 skip, and 1 failure. The failure was spectator-delta-2026-11-19 "worker: spectator deltas", a timing race while sims loaded the CPU; it passes 4/4 when rerun alone.
- **Load test:** `npm run test:load` passed 1/1.
- **New tests:** `test/blight-director.test.js`, 10/10. It covers strength, floor and ceiling, learning steps, wound loss accounting, determinism and save/restore hash, the `nx` wire and Versus undirected, the army limit, the Survival relief win, Endless, and Holdout staying distinct.
- **Updated test:** `test/horde-packs.test.js` now expects the Blight army limit.
- **Unity batch:** compile gave 0 CS errors. EditMode: 11 tests, 10 passed, 1 skipped, 0 failed. This ran under the editor lock, and ProjectSettings was restored afterwards.

## Files

- **Server:**
  - server/sim/hordeDirector.js (new)
  - horde.js
  - hordeDefs.js
  - hordeCreatures.js
  - hordePacks.js
  - actionProduction.js
  - matchRules.js
- **Tools:** tools/blight-sim.mjs
- **Client:**
  - unity/Assets/ShatteredEmpires/Runtime/Horde/HordeState.cs, HordeHud.cs
  - GameActions.cs
  - MainMenu.Blight.cs
  - Hud.Shell.cs
- **Tests:** test/blight-director.test.js (new), test/horde-packs.test.js
- **Docs:** docs/blight/DESIGN.md §9, docs/blight/BALANCE.md §9

## Release notes

- Blight waves are now directed: each wave is sized from your army, defences, buildings and income, aiming at a rising share of your strength, with build-ups, surges and breathers. Out-building the Mire no longer makes it harmless.
- Blight Survival has a finish line: hold until the relief column arrives (wave 20 Recruit, 30 Veteran, 35 Nightmare, 40 Apocalypse) and survive the three-minute last stand to win.
- New Blight mode: Endless. The relief wave is banked as a win and the Mire keeps coming for as long as you can hold.
- Blight modes now have an army limit: 160 / 260 / 360 supply by era on Veteran (more on Recruit, less on harder tiers and in larger co-op games). Defences need no capacity, so hold with works and upgrades.
- Between Blight waves the HUD shows the size of the next wave, and in Survival it counts down to the last stand and the relief.
- Nightmare and Apocalypse ease in their extra health, damage and wave size over the first 15 waves, and directed waves come faster, so a Survival run to relief takes about an hour.
- Bounty from enlarged Blight waves grows more slowly than the wave itself, so huge waves no longer pay out a runaway economy.
