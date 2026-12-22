# Blight balance

2026-12-12, blight agent. Constants live in `server/sim/hordeDefs.js`; the design in [DESIGN.md](DESIGN.md). The numbers
below are worked out from the formulas (no simulation yet: the user's rule is development first); the headless runs of
`tools/blight-sim.mjs` at the end of the pass are reported in §6.

## 1. Pressure and budgets

Pressure `L = (wave − 1) + seconds × tier.level / 240`. **Change:** the clock of the time term now starts with the first
wave (`h.clockAt`), not at match start: the 75 s build-up no longer counts against the players (wave 1 was L 0.31).

Wave budget `wavePoints = 30 (1 + .7 L)^1.45 × (1 + .55 (players − 1))` × tier budget. **Was** `30 (1 + L)^1.3`.
Gentler opening, steeper tail:

| Wave (1 player, ~95 s per wave cycle) | 0.7.0 formula | **now** (veteran) | bodies (after elites) | hp × |
|---|---|---|---|---|
| 1 | 38 | **30** | 10 | 1.00 |
| 2 | 110 | **81** | 21 | 1.10 |
| 3 | 188 | **144** | 28 | 1.20 |
| 5 | 369 | **301** | 42 | 1.43 |
| 10 | 916 | **820** | 77 | 2.07 |
| 15 | 1556 | **1475** | 112 | 2.83 |
| 20 | 2265 | **2237** | 147 | 3.70 |
| 25 | 3030 | **3091** | 153 (cap) | 4.69 |
| 40 | 5588 | **6108** | 153 (cap) | 8.37 |

Per tier (1 player; points / bodies / hp ×):

| Wave | Recruit | Veteran | Nightmare | Apocalypse | Veteran, 4 players (points) |
|---|---|---|---|---|---|
| 1 | 21 / 7 / .85 | 30 / 10 / 1.0 | 41 / 13 / 1.15 | 54 / 14 / 1.30 | 80 |
| 3 | 95 / 27 / 1.01 | 144 / 28 / 1.20 | 211 / 29 / 1.41 | 302 / 30 / 1.61 | 382 |
| 5 | 194 / 37 / 1.19 | 301 / 42 / 1.43 | 447 / 44 / 1.69 | 652 / 47 / 1.96 | 798 |
| 10 | 522 / 72 / 1.68 | 820 / 77 / 2.07 | 1233 / 82 / 2.50 | 1814 / 88 / 2.97 | 2174 |
| 15 | 935 / 105 / 2.27 | 1475 / 112 / 2.83 | 2225 / 120 / 3.48 | 3287 / 128 / 4.20 | 3909 |
| 20 | 1416 / 130 / 2.94 | 2237 / 147 / 3.70 | 3380 / 158 / 4.61 | 5004 / 169 / 5.63 | 5929 |
| 25 | 1954 / 130 / 3.69 | 3091 / 153 / 4.69 | 4676 / 175 / 5.90 | 6928 / 198 / 7.26 | 8192 |

Live cap (`capFor`): 180 + 60 per extra player, max 600, × tier (.85 / 1 / 1.15 / 1.3): 1 player 153 / 180 / 207 / 234;
4 players 306 / 360 / 414 / 468; 8 players (Versus 4v4) 510 / 600. A wave fields at most `min(.85 cap, 14 + 5 L)` bodies;
strength beyond that becomes elite levels.

## 2. Tension curve (Veteran, solo, targets)

| Phase | Waves | What the player should feel | Check |
|---|---|---|---|
| Opening | 1-2 | "I can handle this": 10-20 crawlers against the HQ gun (atk 8, range 2.6) and 2-4 rifle squads | rifle squad ≈ 5 dps at full strength: 3 squads + HQ kill wave 1 (10 × 30 hp) in ~15 s |
| Build-up | 3-5 | spitters and maulers arrive, walls start to matter | wave 5: 42 bodies, 3-4 maulers (260 × 1.43 hp) ⇒ AT / tanks needed |
| Mid game | 6-12 | leapers flank, bloaters breach, the first Colossus (wave 5, 10); burrows from wave 8 | a perimeter (2 turrets + 4 sandbags) and 1-2 tanks per front |
| Climax | 13-25 | screamers frenzy masses, elites, multiple Colossi; the Tide (Holdout) | a full economy and combined arms; most solo runs end here |
| Endless | 25+ | every body is an elite; survival is about score | strength grows without bound (no stall) |

## 3. Creatures against the human weapons (wave 1 values)

> **Historical (2026-12-19):** the creature roster described in this section (crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers, the Colossus), its packs, husk infection and per-creature steering were removed when the Mire replaced it. The Blight is now only the Mire (`server/sim/mire.js`) plus the nests (hives, the Heart). Kept for the record.

Rifle squad: 12 men, atk 9 per volley, rifle cooldown 1.8 s (≈ 5 dps at full strength, falling as men die). MG bunker:
sustained ≈ 14.7 dps; perimeter turret ≈ 11.9 dps; tank: 67 per round every 3.5 s with blast .46 and a coax MG (8 per 1.2 s).
Creatures are `move: 'infantry'`, `def 0`: small arms hit them at full weight, cover does not apply to them.

| Creature | hp | dps | points | rifle squad seconds to kill | bunker seconds | counter | role check |
|---|---|---|---|---|---|---|---|
| Crawler | 30 | 3.3 | 3 | 6 | 2 | MG, mortar, tank coax | cheap fodder: dies fast, kills by numbers |
| Husk | 48 | 3.5 | (risen) | 10 | 3.3 | don't feed infantry | free bodies: the infection's tax |
| Spitter | 52 | 2.6 + splash .45 | 7 | 10 | 3.5 | outrange (field gun 3.3+, tank 3.5) | punishes clumped infantry behind walls |
| Mauler | 260 | 11 (44 vs structures) | 16 | 52 | 18 | AT (atk 16, ×.58 vs infantry types), tanks | breaks walls: must be focused |
| Broodsac | 120 | 2.7 | 12 (+4 crawlers) | 24 | 8 | artillery away from lines | punishes killing it at the wall |
| **Leaper** | 70 | 8.2 + pounce 27, pins 1.5 s | 9 | 14 | 4.8 | vehicles (not pinned, not infantry), interior guards | flanks round guns: keep a reserve |
| **Bloater** | 150 | 2.7; burst 60 (×3.5 vs structures: 210) | 14 | 30 | 10 | kill it at range: dud pops at 35 % | one breaches a sandbag wall (240 hp) |
| **Screamer** | 90 | 2.5; shriek: +30 % speed and damage to all within 3.2 for 6 s, every 13 s | 15 | 18 | 6 | marksmen, mortars, artillery, aircraft | force-multiplier behind the swarm |
| Colossus | 2400 | slam 45 in .85 (0.9 s wind-up); charge 63 trample, ×5 into a structure | 120 (bonus) | – | – | spread out, side-step, AT + air | a boss with readable moves |
| **Heart** | 6000 (×1 + .15 L) | – | – | – | – | burn the hives first (shield 25 %) | Purge's final objective; Colossi at 50 % and 25 % |

Composition weights (`compositionWeights`): crawler 10; spitter from L 1 (.6 + .25 L, max 4); mauler from L 2 (.4 + .2 L,
max 3.5); leaper from L 3 (.3 + .15 L, max 3); broodsac from L 4 (.2 + .12 L, max 2.5); bloater from L 5 (.2 + .1 L, max 2);
screamer from L 6 (.1 + .06 L, max 1.2).

## 4. Economy

| Payout | Formula | Wave 1 | Wave 5 | Wave 10 | Wave 20 |
|---|---|---|---|---|---|
| Supply drop (cleared) | (140 + 32 w) m + (35 + 10 w) e × tier.supply | 172 m / 45 e | 300 / 85 | 460 / 135 | 780 / 235 |
| Not cleared | half | | | | |
| Regroup (lost ≥ 8 × .75 × players units in the wave) | × 1.3, breather + 15 s | | | | |
| Fallen ally | survivors' share × √(squad / alive) | | | | |
| Hive burned | (260 m + 90 e) × (1 + .08 w) × tier.hiveReward | 281 / 97 | 364 / 126 | 468 / 162 | 676 / 234 |

Infection: a wave may raise at most 30 % of its size as husks (× tier.rise; was 40 %), 0.17 husks per man killed.

Breathers: 40 s − 1.3 s per wave, floor 14 s, × tier.breather (Recruit 52 → 18 s; Apocalypse 26 → 9 s).

## 5. Modes

| Mode | Parameter | Recruit | Veteran | Nightmare | Apocalypse |
|---|---|---|---|---|---|
| Holdout | waves to win | 12 | 15 | 20 | 25 |
| Holdout | The Tide | budget × 1.6, +2 Colossi, no time limit | | | |
| Purge | hives | 3 + 1 per extra player; regrow every 2nd breather while any live | | | |
| Purge | time pressure | × 1.6 (the clock is the enemy) | | | |
| Purge | retaliation surge on each burn | 50 % of a wave budget at 35 % of the cap | | | |
| Versus | spite | each team's kills since the last wave × .02 → rivals' budget, max +60 % | | | |
| Versus | sudden death | wave 20+: budget × 1.5 | | | |
| Outbreak low / high | first hives at | 7 min / 5 min; 1 / 2 hives, max 3 / 5; waves every 150 / 110 s at 45 % / 75 % budget, cap × .5 / .75 | | | |

Score multiplier per tier: .6 / 1 / 1.5 / 2.2. Best runs are kept per map, mode and tier.

## 6. Simulation results (2026-12-12, tools/blight-sim.mjs)

AI defenders on difficulty brutal, pangaea 152, seed 3 (4-player runs seed 5), up to 30 game minutes. Run in a scratch copy
(D:/Projects/se_scratch/blight) with server/sim/actionOrders.js from HEAD, because the server agent's in-progress copy
did not parse at the time. **Caveat:** the action AI is not Blight-aware yet (no walls before waves, infantry fed to the
infection, no hive raids; REQUESTS.md to:combat), so these are a floor, not a human run.

| Mode | Tier | Players | Outcome | Wave | Minutes | Peak / cap | Killed | Lost | Risen | Creature step median / p95 ms | Tick median / p99 ms |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Survival | Recruit | 2 | overrun | 12 | 28.9 | 106 / 204 | 781 | 476 | 113 | 0.11 / 1.37 | 2.76 / 15.3 |
| Survival | Veteran | 2 | overrun | 6 | 12.5 | 71 / 240 | 214 | 168 | 58 | 0.09 / 0.63 | 0.85 / 9.7 |
| Survival | Nightmare | 2 | overrun | 4 | 8.6 | 79 / 276 | 73 | 92 | 42 | 0.07 / 0.58 | 0.62 / 7.8 |
| Survival | Apocalypse | 2 | overrun | 3 | 6.8 | 48 / 312 | 60 | 79 | 37 | 0.07 / 0.57 | 0.55 / 9.5 |
| Holdout | Veteran | 2 | overrun | 6 / 15 | 12.5 | 109 / 240 | 157 | 140 | 63 | 0.06 / 0.29 | 0.50 / 3.8 |
| Purge | Veteran | 2 | overrun | 4 | 8.5 | 54 / 240 | 98 | 97 | 42 | 0.05 / 0.21 | 0.40 / 3.5 |
| Versus | Veteran | 1 v 1 | one side won | 3 | 7.1 | 60 / 240 | 120 | 60 | 42 | 0.06 / 0.22 | 0.44 / 3.5 |
| Outbreak (high) | – | 4 FFA | domination won by civ 3 | 6 | 15.1 | 98 / 270 | 150 | 129 | 51 | 0.10 / 0.96 | 1.99 / 23.5 |
| Survival | Nightmare | 4 | overrun | 5 | 9.5 | 123 / 414 | 73 | 169 | 43 | 0.19 / 1.58 | 1.28 / 13.2 |
| Holdout | Nightmare | 4 | overrun | 5 / 20 | 9.5 | 123 / 414 | 73 | 169 | 43 | 0.17 / 1.35 | 1.27 / 12.8 |

(The Holdout, Purge and Versus rows ran before the husk budget went from 40 % to 30 %; Survival veteran before: wave 6,
157 killed, 140 lost, 63 risen.) Reading:
- The tiers order cleanly (Recruit 12 waves / 29 min, Veteran 6, Nightmare 4, Apocalypse 3) and the Blight's own cost is
  small: the creature step stays under 0.2 ms median and 1.6 ms p95 at 120+ creatures; the flow fields are a few ms
  every 2.5-5 s. The wave-50 test (240 cap, defended base) still holds the cap with elites.
- Unaware AI loses 30-50 units a wave from wave 3 and feeds the husks; a human who walls up should last far longer.
  Retune the opening (budgets for waves 2-5 on Veteran, Purge's 1.6× clock) once the Blight-aware AI lands, with the
  same harness: `node tools/blight-sim.mjs --mode all --tier all --players 2`.
- The Outbreak runs as intended: a third party that costs every player units, never decides the match.

## 7. Lane maps (2026-12-13, blight maps agent)

**Tuning** (`HORDE.lanes`, horde.js `startWave`; eased in §8 to budget × 1, siege × 1.25): on a lane map (not Versus) from wave 4 the budget is × 1.1, and the
strains that break a static line weigh × 1.35 (Maulers and Bloaters breach, Spitters outrange). Why: every wave meets a
chokepoint that a player can fortify in advance (the gate is announced a whole breather ahead) and nothing flanks it,
so works earn far more than on an open map. Escalation comes from the map itself: later waves open more gates (one lane
for waves 1-5, two for 6-10, …, every lane for The Tide), splitting the defence. Hives grow only at lane spawns (lanes
open or opening within two waves), so burning them means a sortie down a lane.

**Simulations** (tools/blight-sim.mjs, 2 AI defenders on Brutal, seed 3, 30 game minutes max; files in
D:/Projects/se_scratch/blightmaps/). The wave each run was overrun on; Holdout runs follow Survival exactly until then
(same seed), so a Holdout cell reads "overrun on wave N of 12/15/20/25":

| Map | Recruit | Veteran | Nightmare | Apocalypse | spawns: closest player / behind a gate |
|---|---|---|---|---|---|
| Random (pangaea 152, baseline) | 12 (Holdout 12/12 lost in The Tide) | 7 | 5 | 3 | 0.2 (burrows next to bases: by design on random maps) / – |
| Hollow Vale | 11 | 5 | 4 | 3 | ≥ 14.6 / 0 |
| Mill Crossing | 10 | 6 | 4 | 3 | ≥ 15.5 / 0 |
| Citadel Hill | 10 | 6 | 5 | 4 | ≥ 30.6 / 0 |
| Saltcliff (after the Shore Road fix) | 12 (Holdout 12/12 lost in The Tide) | 7 | 5 | 4 | ≥ 26.9 / 0 |
| Last Bastion | 10 | 5 | 5 | 4 | ≥ 14.05 / 0 |

Reading:
- **The rule holds**: in every run no wave came up within 14 of a player building or ground unit (the closest, 14.05-14.6,
  are groups pushed out by troops), and none came up nearer the players than a gate.
- **The AI is a floor, not a human**: the AI defenders survive about as long on lane maps as on random ones (Veteran
  5-7 waves). They do not use the chokepoints the way a player does: even holding inside the gate in use and building
  works across it (actionAI.blightStep / fortifyGate) they feed rifle squads to the husks and lose the army in one bad
  wave. `--human` (300 materials plus 60 % of every supply drop into gate works) did not do better (Veteran: Hollow Vale 5,
  Mill Crossing 6, Citadel Hill 6, Saltcliff 7; four defenders on Citadel Hill also 6): the money comes out of the army. A player who fortifies the announced gate with bunkers,
  sandbags and anti-armour, keeps infantry behind the works and brings mortars and tanks for the Maulers and Bloaters
  should hold far longer; Veteran Holdout (15 waves) is meant to be won that way, and needs a real play test to confirm.
- **Four AI defenders** (co-op cap 306-414): Recruit Holdout reaches The Tide on all four new maps (lost in it, 12/12) and
  11/12 on Last Bastion; Veteran Holdout 6-7/15; Recruit Survival wave 12 everywhere; Nightmare Survival on Mill
  Crossing wave 5 (creature step median 0.05 ms, p95 0.33 ms).
- **Purge** (2 defenders, Recruit, 20 min): waves 7-8 reached and 2-3 hives burned (Hollow Vale, Citadel Hill), but no Purge won: the AI does not push down a lane to finish the hives.
- **Survival escalates to an overrun everywhere**: every run ended overrun (the budget and creature toughness grow
  without bound; from wave 6 two gates are in use at once, from wave 11 three).
- **Noise**: one seed per cell. Seeds 3-6 on Mill Crossing Recruit Holdout ended on waves 6, 9, 8 and 10 (after the nesting
  change of hives to lanes opening soon; the table predates it): read differences under ~3 waves as noise.
- Cost: lane following adds nothing measurable (creature step median ≤ 0.08 ms, p95 ≤ 0.45 ms at 100-160 creatures).
- Retune when a human run exists: if Veteran Holdout is won with margin, raise `HORDE.lanes.budget` (1.1 → 1.2) before
  touching the global curve; if it is lost before wave 10, open the second lane later (`opens`).

## 8. Difficulty pass (2026-12-13; user: "the blight difficulty is way too high")

Goal: Recruit relaxed, Veteran winnable for a reasonable player, Nightmare and Apocalypse the real challenge. All modes.

| Knob | Before | After |
|---|---|---|
| Wave budget `wavePoints` | 30 (1 + .7 L)^1.45 | **26 (1 + .6 L)^1.4** (still unbounded: Survival always ends) |
| Time pressure (`hordeLevel`) | +1 level per 4 min | **per 6 min** |
| Creature hp × / dmg × at level L | 1 + .07 L + .0012 L² / 1 + .045 L | **1 + .06 L + .001 L² / 1 + .04 L** |
| Strains join at level (spitter, mauler, leaper, broodsac, bloater, screamer) | 1, 2, 3, 4, 5, 6 | **2, 3, 4, 5, 6, 8**, lower weights and caps |
| Breathers | 40 s − 1.3 / wave, floor 14 | **48 s − 1.2 / wave, floor 20** |
| Supply drop | 140 + 32 w m, 35 + 10 w e | **160 + 34 w, 40 + 11 w** |
| Husks a wave may raise | 30 % of its size | **25 %** |
| Recruit (budget, hp, dmg, clock, prep, breather, rise, supply) | .7, .85, .8, .75, 1.4, 1.3, .6, 1.25 | **.6, .8, .75, .7, 1.5, 1.4, .5, 1.35** |
| Nightmare | 1.35, 1.15, 1.15, 1.3, .8, .8, 1.3, .9 | **1.4, 1.15, 1.12, 1.25, .85, .85, 1.2, .95** |
| Apocalypse | 1.8, 1.3, 1.3, 1.6, .65, .65, 1.6, .8 | **1.9, 1.3, 1.25, 1.5, .7, .7, 1.5, .85** |
| Purge clock / retaliation | × 1.6 / .5 | **× 1.3 / .4** |
| Versus spite cap | +60 % | **+50 %** |
| Outbreak budget low / high | .45 / .75 | **.4 / .65** |
| Lane maps (`HORDE.lanes`) | budget × 1.1, siege × 1.35 | **× 1, siege × 1.25** |

Wave points / creature hp × per tier (1 player, ~95 s per wave cycle; the 4-player column is points):

| Wave | Recruit | Veteran | Nightmare | Apocalypse | Veteran, 4 players | Veteran breather s |
|---|---|---|---|---|---|---|
| 1 | 21 / 0.85 → **16 / 0.80** | 30 / 1.00 → **26 / 1.00** | 41 / 1.15 → **36 / 1.15** | 54 / 1.30 → **49 / 1.30** | 80 → **69** | 40 → **48** |
| 2 | 54 / 0.93 → **33 / 0.86** | 81 / 1.10 → **57 / 1.08** | 116 / 1.28 → **83 / 1.24** | 164 / 1.45 → **116 / 1.41** | 214 → **152** | 39 → **47** |
| 3 | 95 / 1.01 → **54 / 0.92** | 144 / 1.20 → **95 / 1.16** | 211 / 1.41 → **139 / 1.34** | 302 / 1.61 → **196 / 1.53** | 382 → **251** | 37 → **46** |
| 5 | 194 / 1.19 → **103 / 1.05** | 301 / 1.43 → **183 / 1.33** | 447 / 1.69 → **270 / 1.55** | 652 / 1.96 → **388 / 1.78** | 798 → **485** | 35 → **43** |
| 8 | 379 / 1.47 → **191 / 1.25** | 594 / 1.80 → **343 / 1.61** | 890 / 2.16 → **510 / 1.89** | 1307 / 2.54 → **733 / 2.19** | 1574 → **908** | 31 → **40** |
| 10 | 522 / 1.68 → **257 / 1.40** | 820 / 2.07 → **463 / 1.81** | 1233 / 2.50 → **690 / 2.14** | 1814 / 2.97 → **994 / 2.49** | 2174 → **1228** | 28 → **37** |
| 15 | 935 / 2.27 → **445 / 1.82** | 1475 / 2.83 → **806 / 2.37** | 2225 / 3.48 → **1204 / 2.83** | 3287 / 4.20 → **1739 / 3.32** | 3909 → **2135** | 22 → **31** |
| 20 | 1416 / 2.94 → **659 / 2.29** | 2237 / 3.70 → **1196 / 3.02** | 3380 / 4.61 → **1791 / 3.63** | 5004 / 5.63 → **2590 / 4.28** | 5929 → **3170** | 15 → **25** |
| 25 | 1954 / 3.69 → **896 / 2.81** | 3091 / 4.69 → **1628 / 3.74** | 4676 / 5.90 → **2439 / 4.52** | 6928 / 7.26 → **3530 / 5.37** | 8192 → **4314** | 14 → **20** |

The top tiers' multipliers went up (Nightmare 1.35 → 1.4, Apocalypse 1.8 → 1.9) so they stay a real step above Veteran on
the lower base curve: Nightmare now sits a little below the old Veteran, Apocalypse a little above it.
**Simulations, before → after** (tools/blight-sim.mjs, 2 AI defenders on Brutal, seed 3, 30 game minutes; "before" ran
on a scratch copy of the server with the old numbers restored, D:/Projects/se_scratch/blightmaps/diff/). The wave the
defenders were overrun on; "≥ N" = still standing when the 30 minutes ran out:

| Map | Mode | Recruit | Veteran | Nightmare | Apocalypse |
|---|---|---|---|---|---|
| Random (pangaea 152) | Survival | 12 → **≥ 12** | 7 → **12** | 5 → **7** | 3 → **5** |
| Random | Holdout | 12/12 → **won (32 min, 45-min run)** | 7/15 → **12/15** | 5/20 → **7/20** | 3/25 → **5/25** |
| Random | Purge | 8 → **≥ 11** | 5 → **11** | 4 → **6** | 3 → **4** |
| Random | Versus (1 v 1) | won on wave 4 → **5** | 4 → **4** | 2 → **3** | 2 → **3** |
| Random | Outbreak high (4 FFA) | the Blight lasted to wave 4 → **7**; the match is decided by domination either way | | | |
| Hollow Vale | Survival / Holdout | 11 → **≥ 12** (Holdout: lost in The Tide, 12/12) | 5 → **10** | 4 → **5** | 3 → **4** |
| Saltcliff | Survival / Holdout | 12 → **≥ 12** (Holdout: **won**, 43.7 min) | 7 → **≥ 13** (Holdout 13/15) | 5 → **6** | 4 → **5** |
| Mill Crossing | Survival / Holdout | 10 → **≥ 12** (Holdout: lost in The Tide) | 6 → **9** (Holdout 45 min: 8/15) | 4 → **6** | 3 → **3** |
| Citadel Hill | Survival / Holdout | 10 → **≥ 12** (Holdout: **won**, 34.8 min) | 6 → **10** | 5 → **6** | 4 → **5** |
| Last Bastion | Holdout (45 min) | 10/12 → **12/12, lost in The Tide** | 5 → **7** | | |

(Mill Crossing and Citadel Hill "before" come from the §7 matrix, which ran with the lane tuning at its old strength.)

Reading (AI defenders are clearly weaker than people: they feed infantry to the husks, rarely burn hives, and hold one
gate at a time):
- **Recruit is relaxed**: the AI floor reaches The Tide on every map and wins it on three of six; a person should win.
- **Veteran is winnable**: the AI floor goes from wave 5-7 to wave 8-13 of 15 in Holdout; a reasonable player who
  fortifies and keeps infantry behind the works should finish it.
- **Nightmare and Apocalypse stay the challenge**: the AI floor still falls on waves 5-7 and 3-5.
- Versus, Purge and the Outbreak all ease the same way (Purge's clock was the harshest; × 1.3 now).
- **Fix found on the way**: The Tide has no time limit, and one Colossus wedged against a cliff kept a won Holdout
  running forever (Citadel Hill). The Tide now counts as held once it has run 1.5 normal wave limits with at most 3
  creatures (or 3 %) left (horde.js `phaseStep`).

## 9. Wave director, army limit and finish line (2026-12-18, blightcore lane)

Trigger: match e61a5e (0.12.0, last_bastion, Veteran Survival, 1 human + 1 AI ally). The human reached 4,235 units, about 844k kills for 292 losses, and quit at minute 236 on wave 70. The fixed budget curve could not keep up with an uncapped economy (army value 3.6k at minute 15, 52k at minute 65, 439k at minute 210).

### 9.1 Director (server/sim/hordeDirector.js, see DESIGN §9)

| Knob | Value |
|---|---|
| Strength P | army cost × health share + field works + structures × .3 + income EMA (τ 180 s) × 120 s |
| Target loss per cycle | 2% + .25%/wave + .05%/min, max 20%, × tier `press` (.6 / 1 / 1.3 / 1.6) |
| Learning | gain .4, per wave at most ×1.15 up and ×.8 down, c in [.05, 60], start .55 |
| Phase, a cycle of 5 waves | breather .65, build-up .85 / 1 / 1.12, surge 1.35 on every 5th wave; the swing ramps in over 15 waves; the last stand gets a further × 1.35 |
| Floor | the curve × .3 → .55 over 12 waves × time pressure (+1.2%/min after minute 8) |
| Ceiling | curve × 4, ramped by .12/wave |
| Bounty | × √(curve / directed size), so bounty grows slowly on enlarged waves |
| Pace | directed wave time limit 70 s + 2 s/wave (the old one was much longer in co-op) |
| Hard-tier ease-in | the tier budget, hp and damage multipliers ramp from 1 to the full tier value over 15 waves |

### 9.2 Army limit (Blight modes)

`blightArmyLimit(age, tier, players)`: era base 160 / 260 / 360 × tier `army` (Recruit 1.15, Veteran 1, Nightmare .92, Apocalypse .85) × (1 − .035 per extra player, at least .8), rounded to 10. Defences take no supply. The AI uses the same limit.

### 9.3 Finish line

Survival relief waves: Recruit 20, Veteran 30, Nightmare 35, Apocalypse 40. The relief wave is a 180 s last stand with budget × 1.3 and 1 worm. Surviving it wins (+5,000 score). The match rule blightMode `endless` banks the relief and continues. Holdout (15 waves) and Purge are unchanged.

### 9.4 Results (tools/blight-sim.mjs; 2 defenders; `--turtle 3` = scripted turtle seat + AI ally)

Before, base feature/unity-client: there was no finish line, so runs were capped at 90 or 120 min.

| Map | Defender | Tier | Seed | Result | Wave | Min | Lost | Lost/wave | K/L | Peak units |
|---|---|---|---|---|---|---|---|---|---|---|
| last_bastion | 2 AI | recruit | 3 | standing at 90 min | 32 | 90 | 376 | 11.8 | 786 | 227 |
| last_bastion | 2 AI | veteran | 3 | lost | 27 | 69 | 340 | 12.6 | 784 | 154 |
| last_bastion | 2 AI | veteran | 4 | lost | 7 | 17 | 89 | 12.7 | 105 | 56 |
| last_bastion | 2 AI | veteran | 5 | lost | 20 | 50 | 328 | 16.4 | 442 | 132 |
| last_bastion | 2 AI | nightmare | 3 | lost | 5 | 12 | 97 | 19.4 | 40 | 35 |
| last_bastion | 2 AI | apocalypse | 3 | lost | 5 | 10 | 84 | 16.8 | 35 | 32 |
| last_bastion | turtle + AI | recruit | 3 | standing at 120 min | 41 | 120 | 553 | 13.5 | 1135 | 1057 |
| last_bastion | turtle + AI | veteran | 3 | standing at 120 min | 43 | 120 | 327 | 7.6 | 3042 | 932 |
| last_bastion | turtle + AI | veteran | 4 | lost | 29 | 73 | 293 | 10.1 | 1383 | 526 |
| last_bastion | turtle + AI | veteran | 5 | lost | 30 | 79 | 471 | 15.7 | 972 | 590 |
| last_bastion | turtle + AI | nightmare | 3 | lost | 30 | 77 | 535 | 17.8 | 1230 | 480 |
| last_bastion | turtle + AI | apocalypse | 3 | lost | 20 | 47 | 329 | 16.4 | 682 | 189 |
| hollow_vale | 2 AI | veteran | 3 | lost | 11 | 27 | 164 | 14.9 | 140 | 58 |
| hollow_vale | turtle (1) + AI | veteran | 3 | lost | 6 | 13 | 38 | 6.3 | 177 | 81 |
| citadel_hill | 2 AI | veteran | 3 | lost | 20 | 51 | 263 | 13.2 | 458 | 70 |
| citadel_hill | turtle (1) + AI | veteran | 3 | lost | 10 | 25 | 159 | 15.9 | 137 | 78 |

After (this lane):

| Map | Defender | Tier | Seed | Result | Wave | Min | Lost | Lost/wave | K/L | Peak units |
|---|---|---|---|---|---|---|---|---|---|---|
| last_bastion | 2 AI | recruit | 3/4/5 | won ×3 | 20/20 | 49–50 | 121–133 | 6.0–6.7 | 480–616 | 205–256 |
| last_bastion | 2 AI | veteran | 3 | won | 30/30 | 71 | 317 | 10.6 | 861 | 130 |
| last_bastion | 2 AI | veteran | 4 | lost | 25/30 | 56 | 302 | 12.1 | 490 | 80 |
| last_bastion | 2 AI | veteran | 5 | lost | 11/30 | 22 | 48 | 4.4 | 224 | 76 |
| last_bastion | 2 AI | nightmare | 3/4/5 | lost | 25 / 20 / 15 | 55 / 43 / 30 | 449 / 308 / 184 | 18.0 / 15.4 / 12.3 | 569 / 386 / 244 | 166 / 112 / 86 |
| last_bastion | 2 AI | apocalypse | 3/4/5 | lost | 20 / 10 / 7 | 41 / 19 / 13 | 359 / 84 / 61 | 17.9 / 8.4 / 8.7 | 437 / 111 / 65 | 110 / 46 / 48 |
| last_bastion | turtle + AI | recruit | 3/4/5 | won ×3 | 20/20 | 50 | 130–158 | 6.5–7.9 | 597–698 | 229–255 |
| last_bastion | turtle + AI | veteran | 3 | lost in the last stand | 30/30 | 71 | 348 | 11.6 | 898 | 226 |
| last_bastion | turtle + AI | veteran | 4 | lost | 25/30 | 56 | 152 | 6.1 | 962 | 95 |
| last_bastion | turtle + AI | veteran | 5 | won | 30/30 | 71 | 432 | 14.4 | 991 | 191 |
| last_bastion | turtle + AI | nightmare | 3/4/5 | lost | 25 / 26 / 25 | 55 | 231–301 | 9.2–11.6 | 928–1029 | 109–191 |
| last_bastion | turtle + AI | apocalypse | 3/4/5 | lost | 25 / 25 / 21 | 41–53 | 149–327 | 7.1–13.1 | 737–1199 | 80–110 |
| hollow_vale | 2 AI | R / V / N / A | 3 | won / won / lost / lost | 20 / 30 / 35 / 7 | 49 / 70 / 81 / 13 | 96 / 566 / 740 / 64 | 4.8 / 18.9 / 21.1 / 9.1 | 854 / 797 / 1165 / 60 | 235 / 220 / 229 / 51 |
| hollow_vale | turtle + AI | R / V / N / A | 3 | won / won / won / lost | 20 / 30 / 35 / 29 | 49 / 69 / 80 / 60 | 59 / 244 / 468 / 284 | 3.0 / 8.1 / 13.4 / 9.8 | 2003 / 2082 / 2186 / 2299 | 225 / 235 / 186 / 148 |
| citadel_hill | 2 AI | R / V / N / A | 3 | all lost | 19 / 8 / 11 / 7 | 46 / 16 / 23 / 13 | 86 / 33 / 113 / 57 | 4.5 / 4.1 / 10.3 / 8.1 | 416 / 131 / 97 / 76 | 80 / 66 / 61 / 54 |
| citadel_hill | turtle + AI | R / V / N / A | 3 | won / lost / lost / lost | 20 / 26 / 31 / 20 | 50 / 57 / 68 / 40 | 64 / 165 / 407 / 198 | 3.2 / 6.3 / 13.1 / 9.9 | 917 / 1059 / 1558 / 810 | 110 / 137 / 182 / 158 |
| last_bastion | 2 AI, Holdout | veteran | 3 | won | 15/15 | 34 | 88 | 5.9 | 472 | 118 |
| random | 2 AI, Holdout | veteran | 3 | won | 15/15 | 34 | 163 | 10.9 | 261 | 78 |
| last_bastion | 2 AI, Purge | veteran | 3 | lost | 26 | 58 | 338 | 13.0 | 561 | 159 |
| random | 2 AI, Purge | veteran | 3 | lost | 20 | 44 | 195 | 9.8 | 391 | 37 |

What this shows:
- Veteran on last_bastion and hollow_vale now either wins at about 70 min or falls between wave 25 and 30. The open-ended 120-minute turtle (kills to losses 3,042) is gone.
- Recruit is won in every run except the citadel_hill AI pair, which lost on wave 19 of 20.
- Apocalypse was never won.
- Nightmare was won once (the hollow_vale turtle).

Open issues:
- **The AI defender is weak.** Citadel_hill has a wide perimeter, and the 2-AI pair loses there on every tier. Last_bastion seed 5 Veteran loses on wave 11, when the third lane opens.
- **This matches the telemetry.** The 0.12.0 AI ally in e61a5e fell at about minute 70 while the human held.
- **Next step.** The fix belongs to the AI's defence behaviour in Round 2, not to the director: the director already scales to the measured strength of the pair.

## 10. The AI ally, the handover and the breather rewards (2026-12-22, blightally lane)

The design is in DESIGN §10. The trigger was telemetry from match e61a5e, seat 1 (the AI ally):
- Income fell from about 1,750 to 460 materials a minute.
- It kept 1,000-1,700 materials banked while its army fell from 70 units to 13.
- From minute 31 it was saving for a strategic missile against the Blight.
- Nobody held the East Gate.
- It died at about minute 65.

### 10.1 Knobs

| Knob | Value |
|---|---|
| Sector claim (a human's lane) | units and works worth ≥ 250 and ≥ 25 % of the human's total within 14 of the gate |
| Sector split (AIs) | nearest lane first, + 15 a lane already held |
| Deployment | screen .8 out of the hold point, guns 2.6 back (+ up to 5 by range), reserve 2.4 behind the most pressed lane, support 3 behind a teammate's line |
| Pre-wave hold | from 25 s before the wave (from the start of the breather for a lane that opens next wave) |
| Breaking | local strength < 35 % of its wave peak (peak ≥ 300) with ≥ 40 creatures massed at the gate: urgent fall-back to the teammate's line, else their HQ, else home |
| Gate works | 13 slots (bunker, wire, barricades, city turrets, turret, bunkers, artillery post), 2 a pass, reserve 150 (280 when the army is under 60 % of the limit); a bare gate on the coming wave's lanes (fewer than 4 works): reserve 40, cheap works first; a trench across every gate in use every 150 s |
| Hive strikes in co-op | army ≥ 70 % of the limit, not during a wave, > 35 s of breather left; recalled when a wave starts |
| Handover | units and field works to the nearest heir; 60 % of the stockpile; stipend 50 % of the fallen seat's income EMA (τ 180 s, sampled 10 s); +50 % army limit, all split evenly; director income EMA − the fallen seat's EMA × .5 |
| Breather supply drop | squad drop shared by the living seats: × squad / living (it was × √(squad / living)) |
| Reward value | (220 + 42 × wave) × tier (1.15 / 1 / .9 / .85) at list price |
| Reward pool | reinforcements, armoured group (×1.15 of the value from Tier II, ×.8 in Tier I), turret section, weapon upgrade (from wave 3), barrage (from wave 4: 3 + wave/10 salvos, at most 6, 6 shells, 520 damage, radius 1.5), cache (.8 V materials, .3 V energy) |
| Reward draw | 3 of the pool by hash(seed, wave, seat), shown in pool order |

### 10.2 Results (tools/blight-sim.mjs, Survival, every tier, seeds 3/4/5, at most 110 min; `--turtle 1` puts the scripted turtle in seat 0 with the AI ally beside it)

Before is feature/unity-client 62e5e14 with the per-seat survival instrumentation only. After is this lane's code. Each
cell covers three maps × three seeds, and the AI seat counts are over all AI seats.

| Config | Tier | Before: won | Before: mean wave | Before: AI seats standing at the end | Before: mean AI seat time | After: won | After: mean wave | After: AI seats standing | After: mean AI seat time | After: handovers |
|---|---|---|---|---|---|---|---|---|---|---|
| AI + AI | Recruit | 8/9 | 19.9 | 13/18 | 46.7 min | **9/9** | 20.0 | 18/18 | 49.4 min | 0 |
| AI + AI | Veteran | 3/9 | 20.3 | 5/18 | 38.2 min | **9/9** | 30.0 | 16/18 | 66.6 min | 2 |
| AI + AI | Nightmare | 0/9 | 15.1 | 0/18 | 29.4 min | 0/9 | 30.2 | 0/18 | 59.0 min | 9 |
| AI + AI | Apocalypse | 0/9 | 8.8 | 0/18 | 14.8 min | 0/9 | 20.8 | 0/18 | 33.2 min | 9 |
| turtle + AI | Recruit | 6/9 | 18.8 | 6/9 | 41.2 min | **9/9** | 20.0 | 9/9 | 49.4 min | 0 |
| turtle + AI | Veteran | 0/9 | 19.6 | 0/9 | 36.6 min | 6/9 | 26.7 | 6/9 | 49.9 min | 3 |
| turtle + AI | Nightmare | 0/9 | 12.0 | 0/9 | 21.5 min | 1/9 | 25.9 | 1/9 | 44.8 min | 8 |
| turtle + AI | Apocalypse | 0/9 | 10.8 | 0/9 | 17.8 min | 0/9 | 13.1 | 0/9 | 21.0 min | 9 |

How these numbers compare with the targets:
- **The AI pair wins Recruit everywhere: 9/9.** Before, citadel_hill seed 3 lost on wave 19.
- **On Veteran the AI ally survives every run the human side survives: 6/6 turtle wins, with the AI standing at the end
  of each.**
- **Turtle + AI on Veteran still loses 3 of 9.** The losses came on wave 25 (last_bastion seed 3), wave 23 (citadel_hill
  seed 5) and wave 12 (last_bastion seed 5). In each of those runs the AI ally fell on wave 5-6. The turtle then held
  alone, with the ally's surviving army, its stockpile share and its stipend.
- **Every elimination with a living teammate made a handover**, 40 in all, with no errors.
- **The AI picked a reward at every breather it reached.** A whole Veteran run makes 58 picks for two seats.

### 10.3 Open issue: the Worm on an AI headquarters

The early AI deaths (wave 5-6, minute 10-13; 11 of the 53 AI seat deaths at Nightmare and Apocalypse after the change,
and the 3 Veteran turtle-run deaths) are nearly all the first Worm. It leaps from its pool toward the nearest player
structure, crosses the lines and lands on an AI headquarters. There it splashes, burrows and erupts on the same spot
until the headquarters falls. Under the ground it drinks the slick, so it heals.

I traced it on last_bastion Veteran, seed 3, turtle + AI. 39 of the ally's units stood at the headquarters and did not
kill the Worm: the headquarters fell from 100 % to 0 in about 25 s. An emergency headquarters went up at a ruin and was
struck in turn.

I tried a base guard, which sends the reserve, the guns and 40 % of the screen to the structure the Worm is heading for
(Veteran and Nightmare, 3 maps × 3 seeds × both configurations). Results moved both ways:
- the citadel_hill Nightmare AI pair, seed 3, lost on wave 7 instead of wave 35;
- the last_bastion Veteran turtle run, seed 4, lost instead of winning;
- the hollow_vale and citadel_hill Nightmare pairs each won one run.

I left it out. The counter belongs to the Worm's tuning or targeting (the worm lanes), not to the AI.

## 11. The Worm as a boss (2026-12-22, wormtarget lane)

This closes §10.3. The design is in DESIGN §12.

### 11.1 Knobs (`server/sim/mireWorm.js` `WORM`)

| Knob | Value |
|---|---|
| Headquarters gate `hqWave` | 15: before it the Worm never aims at a headquarters; one is the target only when nothing else of the team stands |
| Headquarters clearance `hqClear` | 2.6: before the gate, every landing and eruption is pushed out to at least this from a headquarters |
| Headquarters ward `hqWard` | × .35 building damage from its blows to a headquarters before the gate |
| Target cost `cost` | distance + 0 for field works, − 1 for a ground unit, + 6 for another structure (+ 1 from the gate), + 2 for a headquarters (from the gate) |
| Rear `rear` | before every leap: 3.2 s on wave 5, falling linearly to 1.6 s by wave 20 (`rearLate`); a target for every gun; the `mark` event names the landing spot |
| Wounds `mend` | damage persists; under the ground it drinks back only up to full health − wounds; each burrow mends 15 % of the wounds |

### 11.2 Results (tools/blight-sim.mjs, last_bastion, Survival, seeds 3-7, at most 110 min)

Before is this lane's base (`feature/unity-client` 24490b6) with the new instrumentation only. After is this lane's code.
A headquarters fall is worm-led when one of the Worm's blows reached it in the 30 s before it fell. The Worm's splash
leaves a pool of the Mire on the headquarters, and that pool often lands the last blow.

| Config | Tier | Run | Won | Mean wave | AI seats fallen by wave 10 | AI seats standing at the end | Worm-led HQ falls before wave 15 | Worm-led HQ falls, all | Worms killed | Mean worm life | Worm blows within 4 of an HQ from wave 15, per run |
|---|---|---|---|---|---|---|---|---|---|---|---|
| AI + AI | Veteran | before | 5/5 | 30.0 | 0/10 | 10/10 | 0 | 4 | 54/55 | 1.04 min | 21 |
| AI + AI | Veteran | after | 5/5 | 30.0 | 0/10 | 10/10 | 0 | 5 | 54/55 | 1.33 min | 14 |
| turtle + AI | Veteran | before | 3/5 | 25.4 | **2/5** | 3/5 | **3** | 12 | 43/43 | 1.39 min | 34 |
| turtle + AI | Veteran | after | **4/5** | 29.2 | **0/5** | 3/5 | **0** | 3 | 52/52 | 1.38 min | 21 |
| AI + AI | Nightmare | before | 0/5 | 29.4 | 0/10 | 0/10 | 2 | 15 | 49/52 | 1.28 min | 33 |
| AI + AI | Nightmare | after | 2/5 | 34.6 | 0/10 | 3/10 | 0 | 9 | 62/67 | 1.44 min | 28 |
| turtle + AI | Nightmare | before | 0/5 | 27.0 | 0/5 | 0/5 | 5 | 14 | 43/43 | 1.25 min | 20 |
| turtle + AI | Nightmare | after | 0/5 | 31.4 | 0/5 | 0/5 | 0 | 6 | 47/51 | 1.63 min | 21 |

What changed:
- **The wave-5 Worm.** Before, on turtle + AI Veteran, in 4 of 5 seeds it made 12-34 leaps with 8-22 blows on a headquarters and lived 1.4-4
  minutes. In seeds 3 and 5 the ally fell on wave 6 and wave 5, and the runs were lost on waves 25 and 12. After, it made
  6-9 leaps with no blows on a headquarters, lived 1.0-1.6 minutes and was killed every time. Seed 3 is now won; seed 5
  holds to wave 26, with the ally falling on wave 24.
- **No worm-led headquarters fall before wave 15** in any of the 20 runs (10 before).
- **It is still a threat later.** From wave 15 its blows on a headquarters run at 14-28 a run, and it led 3-9 headquarters
  falls per configuration. Mean worm life rose a little in three of the four configurations: the rear adds time
  in which it stands as a target.
- **Nightmare got easier.** The AI pair won 2 of 5 (0 before) and every Nightmare configuration lasted 4-5 waves longer.
  Apocalypse was not run. The director scales with the measured strength, so no further retune was made here.
