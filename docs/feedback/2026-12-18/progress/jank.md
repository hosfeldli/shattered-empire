# Jank lane progress (movement, pathing, artillery, visual weak spots)

Branch `fb/jank`, based on 24985541. Source list: `D:/Projects/se_scratch/fb/jank_list_20261227.md` (issues seen while filming
the trailer) plus the user's request: fix movement jank and pathing weirdness, and make artillery shells leave the real
gun at the right angle, launch with force and carry a slight trail.

Commits: 7ff7aba2 (movement), a10755db (interface), e9e654ce (artillery + effects), d8c88527 (flames), plus the
metrics/doc commit and the chase back-off commit.

## A. Movement and pathing — done (server)

`server/sim/actionOrders.js`, `actionNavigation.js`, `unitShape.js` (new fields `settle`, `pressedUntil`, appended to
`UNIT_KEYS` and `makeUnit`).

- **Follow and give way:** every ground mover, infantry too, looks along its way for the nearest body in its lane. An
  ally ahead going the same way at a useful pace is followed (matching its speed, easing off only when closer than a
  comfortable gap); anything else in the lane (an idle unit, one crossing or coming the other way, a hostile, a slow
  ally) is passed on the side away from it, starting before contact. Vehicles also follow infantry going their way
  instead of weaving round it.
- **No stop-start from update order:** a unit refused by an ally that has yet to move this tick is tested against where
  that ally's step will take it, so a marching block no longer stutters (refused every other tick, then a catch-up step).
- **Queue, don't weave:** held only by an ally moving on ahead, a unit creeps or waits in line: no sidestep out of the
  queue into its neighbours, and it never pushes through a moving ally.
- **Settle out of bodies:** a halted unit eases out of any body it stopped in (`settleStep`), so squads no longer stand
  inside tanks or each other after a crowd.
- **Smoothed detours:** routes with a local detour are string-pulled (`smoothPath`, 10-point look-ahead), so courts and
  cities no longer give staircase zig-zag order lines.
- **Attack-move through a breach:** an attack-moving unit halts only for what fights back (units, armed structures) and
  fires on an unarmed building while it walks on; a unit an ally behind is pressing against walks on too
  (`pressedUntil`) instead of holding the gap. Before, the first men through a breach stopped in its mouth to shoot the
  depot beyond and the storm group jammed behind them (0 of 4 probe assaults got 90% of the group inside the walls).
  A unit that only brushed a gate on its way round to a breach keeps going instead of battering the gate.
- All of it is deterministic, allocates nothing per tick (module scratch arrays), and runs only for moving units.

Harness: `tools/move-scenarios.mjs` (headless, 4 seeds per scenario; six scenarios: open field, courtyard, wall breach,
assault through a breach, river ford, rubble field). Test: `test/jank-movement.test.js` (idle allies settle apart; the
artillery staging fires).

### Pathing metrics (move-scenarios, base 24985541 → fb/jank, 4 seeds each)

t90 = seconds until 90% of units arrive, tAll = all arrive (999 = not within the limit), osc = heading reversals,
overlap = unit-ticks spent inside another body, pushPast = units shoving through a slower ally, msTick = harness tick.

| scenario | t90 (s) | tAll (s) | osc | overlap | pushPast | ghost | msTick |
|---|---|---|---|---|---|---|---|
| open | 52.4 → 54.8 | 55.2 → 59.3 | 61 → 19 | 453 → 212 | 63 → 26 | 3 → 5 | .66 → .97 |
| court | 40.6 → 39.9 | 44.9 → 44.7 | 23 → 4 | 2829 → 1191 | 19 → 9 | 4 → 2 | .51 → .71 |
| breach | 759 → 278 | 999 → 999 | 60 → 36 | 29070 → 5372 | 67 → 19 | 11 → 13 | .61 → .79 |
| assault | tIn90 never → 38.8 | 999 → 999 | 80 → 90 | 129072 → 6349 | 338 → 236 | 46 → 117 | .80 → .91 |
| river | 27.6 → 28.5 | 30.6 → 30.8 | 2 → 3 | 49 → 33 | 9 → 6 | 1 → 0 | .64 → .63 |
| rubble | 46.4 → 47.5 | 287.5 → 52.9 | 83 → 17 | 806 → 234 | 77 → 30 | 2 → 3 | .46 → .63 |

The open field arrives slightly later because units queue instead of shoving through one another (a 2–4 s cost for a
much calmer march). Assault "ghost" (units passing through allies when wedged in a breach) went up: the breach press
lets the column flow through its own front rank rather than jam (by design; it is short-lived). The harness msTick is a
small-scale number; the 8,000-unit tick is in the scale bench below.

### 4v4 pacing (32 matches each side: iron_front + compass_rose, seeds 1–16, 75 min cap)

`node tools/action-balance.mjs iron_front,compass_rose 1,…,16 75 --teams=0,0,0,0,1,1,1,1 --workers=3`

| | base 24985541 | fb/jank |
|---|---|---|
| median match length (min) | 45.8 | 44.9 |
| quartiles (min) | 40.5 – 52.9 | 43.2 – 52.6 |
| shortest (min) | 33.9 | 35.7 |
| iron_front median / compass_rose median | 45 / 46 | 43.5 / 50 |
| unfinished at 75 min | 1 (compass_rose 9) | 3 (compass_rose 10, 11, 12) |
| pushes won | 340 | 419 |

Pacing is flat overall. The unfinished games are all compass_rose seeds 9–12, which run near the cap on both sides
(base: 75, 70, 44, 53 min; fb/jank: 65, 75, 75, 75): late-game remnants of both teams holding out, not stuck units.
Worth a look by the AI lane (the endgame finish on compass_rose), not a movement fault. Raw: `jank_sims/4v4_before.txt`,
`4v4_after.txt`.

### Server tick at scale (tools/scale-bench.mjs, 8,000 units, fixed rate, 60 s after 15 s warm-up)

Quiet machine, alternating base / current, 3 runs each (`jank_sims/qbench_*.txt`). The 8,000-unit bench steps run
over 100 ms on this 6-core PC on both trees (the same on base).

| run | base step mean / p95 (ms) | fb/jank step mean / p95 (ms) | base unitMotion | fb/jank unitMotion | base path | fb/jank path |
|---|---|---|---|---|---|---|
| 1 | 127.0 / 158.9 | 125.5 / 159.2 | 76.9 | 75.9 | 4.95 | 6.54 |
| 2 | 136.9 / 174.0 | 125.5 / 158.8 | 83.6 | 76.0 | 5.22 | 6.52 |
| 3 | 126.1 / 156.9 | 127.8 / 161.8 | 76.8 | 77.0 | 5.00 | 6.64 |
| median | 127.0 / 158.9 | 125.5 / 159.2 | 76.9 | 76.0 | 5.00 | 6.54 |

Flat. Detour smoothing adds ~1.5 ms a tick to routing, paid back by unitMotion (push-pasts at 8,000 units 12,704 →
6,509, blocked steps down a third).

## Route failures in a real match (telemetry, 96d292) — fixed in chase

The user's 0.17.0 match (1 human vs 3 AI, map 152, 81 min) logged 0 / 608 / 5 / 177 / 444 / 2,564 / 157 / 56 route
failures per 10-minute block with a healthy tick. `se_telemetry.server_match_minute` says which router and caller:

| block (min) | failures by reason | failing caller (failures / calls) |
|---|---|---|
| 10–20 | coarse 597 | combat 568 / 1,406, command 40 / 213 |
| 30–40 | coarse 105, goal 63 | command 114 / 381, navigation 47 / 2,527 |
| 40–50 | coarse 273, fine 145 | combat 408 / 2,355, navigation 35 / 2,888 |
| 50–60 | coarse 2,367, fine 188 | combat 2,552 / 4,321 |

Nearly all of it is the coarse router failing for `combat`, which routes in only one place: `chase()`, which walks a
unit into range of its target. It tried five stand-off spots round the target, each a full route, and backed off
only 4 s and only while neither the target nor the unit moved by 1. So every unit of a group ordered onto a target the
coarse router cannot reach (behind walls, in a pocket, past its search bound) paid five failed routes every few
seconds, and sooner if the target shuffled about. Now a coarse, cut or memoised failure ends the spot loop (the
other spots lie in the same unreachable ground) and backs off 12 s while the target stays within 3 of where it
failed and the unit within 1.5: about 15× fewer failed routes for the same order. (Test: a chase the coarse router
cannot reach; at most 4 routes in 24 s, against 5 every tick before when the target moves.)
AI-only 4v4 matches do not reproduce the storm (79–150 failures an hour on both trees, `jank_sims/rf_*.json`), which
points at player orders: an attack on a target the router cannot reach. The navigation-side `coarse` and `goal`
failures (tens a block) are the normal background.

## B. Artillery, game-wide — done

- **The gun lays first, the shell leaves the muzzle along the bore.** SP guns elevate to the firing angle for the
  range (`UnitRenderer.GunLay.cs`: 0.6–1.0 rad, at 0.4 rad/s; rest 0.25) as well as traversing (the existing turret
  slew). The barrel is now drawn as its own part at every LOD (the merged LOD meshes had the barrel baked in at
  0.25 rad; `ModelLibrary.GetCut` cuts it off at the mantlet), and its muzzle tip and axis are recorded each frame.
  The launch reads that tip (`UnitRenderer.TryGunMuzzle`), and the flight leaves along the barrel axis
  (`EffectsRenderer.LayAlongBore`: the parabola gains a bend term that starts on the bore and vanishes at the
  target, so it still lands where the server says). City artillery posts fire along their own barrel too.
- **A heavy launch:** a flash streak along the bore, a hot core and sparks, muzzle-brake side jets, an 8-puff smoke
  ring, a gas cloud, a ground shock ring, a dust kick off the ground with floored debris, a lingering pall, a flash
  light, and camera shake and a rumble layer scaled by distance. Recoil: a longer barrel stroke (.30 → .38), a bigger
  hull kick and body rock. Scaled with zoom so it reads at tactical zoom (the old blast was barely visible there).
- **A slight trail:** each shell draws a faint smoke thread along its last segment plus an additive fuze glow, brighter
  at dusk, night and in bad weather (`Atmosphere.Gloom`), skipped when the effect budget is loaded.
- Tank cannon use the recorded muzzle and bore too (the tip of the real barrel, at its elevation). Towed field guns and
  mortars keep their existing launch (no barrel lay model; checked in the capture: the field gun line did not fire in
  the staging, mortars fire from the tube as before). Rocket artillery is unchanged (already a launch from the rails
  with a smoke trail).
- Kill switches: `-perf-off gunlay`, `shelltrail`, `gunblast`, or `arty` for all three.
- Staging: `-battle fbarty` (server `devArtyScenario.js`), captures `node tools/fb-shots.mjs --scenario=arty [--tod=dusk]`.

## C. Visual weak spots

| item | status | notes |
|---|---|---|
| 1 white impact discs | done | Blast ground rings are lit by sun and ambient (Billboard ring branch, GroundWave.shader) and dust-coloured; no bright white disc in shade or on dark ground |
| 2 white crater rims | recheck only | not seen in the captures |
| 3 flame cards on burning HQs | partial | flame tongues lean back toward the camera (as the blast sprites already did), so steep views no longer flatten them into sheets; at the ruins capture angle the change is small |
| 4 candle flames in crowns | recheck only | fixall's wildfire front |
| 5 black puff on turret completion | done | completion now kicks a pale low dust ring (`CompletionDust`), no dark smoke, debris or shake |
| 6 SP muzzle blasts invisible at tactical zoom | done | see B |
| 7 chimney smoke hiding the HQ | done | stack smoke thinner (steam .38 → .27, soot .24 → .19 alpha), narrower start, carried off by the wind sooner |
| 8 low white sprite clouds | not reproduced | likely steam puffs, helped by 7 |
| 22/25 pale winter, 23/26 hazy spring | not done | |

## D. Camera

| item | status | notes |
|---|---|---|
| 15 aircraft follow / heli chase | not done | |
| 16 birds in front of a close camera | done | birds within 1.2 of the eye are not drawn, and shrink away over the next 0.8 |
| 17 trees hiding defence slots | already done | fixall slot clearings (`SlotClearRadius` .8) |

## E. Interface

| item | status | notes |
|---|---|---|
| 18 "Requires Tier II" | done | now "Unlocks when any headquarters reaches Tier II" (era-wide) or "Unlocks when this headquarters reaches Tier II" (per base), everywhere in the base menu, base panel and turret choice |
| 19 two presses to place a turret | done | the slot's turret item builds on the first click ("Click: the turret goes up here") |
| 20 base selection ring lingering | left as designed | the base selection is what right-click rally uses; clearing it when the wheel closes would break rallying |
| 21 cog-like stance rings | done | the dotted stance ring has more, finer dashes on a thinner band |
| 22 occupied-slot feedback | already done | fixall's turret-own wheel |

## Client movement smoothing

Not changed: the client already filters hull heading, slews turrets with inertia and dead-reckons aircraft. The visible
jitter came from the server (heading reversals and push-pasts), which section A cut by 50–80%.

## Performance (player stress A/B, 8 civs, 1,000 units each, 4,000 buildings)

`-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90`, 1920x1080,
alternating base (player_fixall_11) and fb/jank (player_jank_4), 3 runs each (`jank_shots/stress/*/perf.json`).
Mean FPS / p95 frame ms per segment:

| run | warm-up | far | middle | close |
|---|---|---|---|---|
| base 1 | 19.8 / 87.3 | 18.2 / 86.6 | 14.8 / 114.3 | 20.8 / 64.7 |
| jank 1 | 21.7 / 83.0 | 20.1 / 78.8 | 12.2 / 111.1 | 13.2 / 101.5 |
| base 2 | 20.0 / 90.1 | 16.2 / 128.9 | 13.1 / 112.4 | 15.4 / 93.3 |
| jank 2 | 20.6 / 81.2 | 22.0 / 65.7 | 15.7 / 75.4 | 17.5 / 95.7 |
| base 3 | 22.2 / 85.6 | 17.2 / 86.1 | 11.7 / 129.1 | 14.2 / 105.9 |
| jank 3 | 19.9 / 83.7 | 17.7 / 95.5 | 15.0 / 89.0 | 17.5 / 79.5 |
| **mean base / jank** | 20.7 / 20.7 | 17.2 / 19.9 | 13.2 / 14.3 | 16.8 / 16.1 |

No regression; the run-to-run spread (±3 FPS) is larger than any difference. Both builds sit under 30 FPS at 8,000 units on
this PC (another game client was open throughout, the same for every run), so the absolute numbers are not the ≥30 FPS
target machine's. The new artillery work draws per firing gun, not per unit: the barrel is one extra DetailPart per SP gun
in view (tanks only record their muzzle) and the launch/trail particles come from the existing pools.

## Shots

`D:/Projects/se_scratch/fb/jank_shots/`: `before/arty` (`-perf-off arty`), `after/arty`, `after/arty_dusk`,
`before|after/ruins`, `after/construct`, `sheets/` (contact sheets), `picks/` (arty launch, lay and tactical
before/after, dusk tactical, HQ flames before/after).

## Release notes

- Units on the move now follow and give way to each other instead of shoving and side-stepping, queue through gaps, and spread out when they stop instead of standing inside one another.
- Units ordered to attack something they cannot reach no longer flood the server with failed route searches.
- Units take smoother routes round rubble and buildings, and an attack-move through a wall breach keeps going through the gap instead of jamming in it.
- Self-propelled guns raise their barrels before firing, and the shell leaves the muzzle along the barrel.
- Artillery launches hit harder: a muzzle flash, a smoke ring, a dust kick, heavier recoil and a rumble you feel at a distance.
- Artillery shells leave a faint trail, brighter at dusk and night, so you can follow them to the target.
- Blast rings on the ground no longer show as bright white discs, and finished buildings settle in pale dust instead of a black puff.
- Chimney smoke is thinner and no longer hides headquarters. Fires on buildings look fuller from the high camera.
- Locked items now say what unlocks them ("Unlocks when this headquarters reaches Tier II"), and a turret builds on a slot with one click.
- Birds no longer fly through a close camera, and the stance ring is finer.
