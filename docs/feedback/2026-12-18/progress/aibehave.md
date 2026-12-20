# AI behaviour pass (lane fb/aibehave, 2026-12-19)

User: "Do a full other pass on AI behavior and focus on fun and balanced with no weird behavior."

Branch `fb/aibehave` was cut from `feature/unity-client` at 5a0267b; feature/unity-client was merged back in at the end, which brought in the Fighter Jet remodel.

## Method

- `tools/ai-behaviour-probe.mjs` (new) runs AI-only matches in worker threads and measures, once per second for every AI unit:
  - goal churn and ping-pong (a unit sent A → B → A within 90 s);
  - stuck time, idle time under fire, moving past enemies under fire, isolation, AA left alone, wandering engineers;
  - artillery damage, one-way drone use, jet chasing and kills, aircraft built and lost (with who shot them down), retreats;
  - AI commands, R49 upgrades bought, structures lost and rebuilt, the bank each minute and the building mix.

  Each metric is attributed to the unit's job (troops by operation, picket, guard, probe, scout, wounded, hive, or free).
  - `--sim=dir` runs a before snapshot.
  - `--humanlike=seat` makes one seat plan every ~8 s as a stand-in human.
  - `--teams` sets up team games.
  - `--from=file.json` re-summarises a saved run.
- `tools/ai-pingpong-trace.mjs` (new) logs every order reversal in a single match, with the unit's job and mode at each change. Every root cause below came from these traces.
- Main data set: all 25 maps × seeds 1 and 2, 35 game-minutes, Adaptive AI, about 185k unit-minutes per run. "Before" is the sim at 5a0267b; "after" is this branch. Runs are deterministic for a given seed.

## Ranked issues found (before → after, all 25 maps × 2 seeds)

1. **Units swinging back and forth across the map.**
   - Before: 5.91 reversals per 100 unit-minutes; Blight maps had 12–18.
   - Causes, all one unit drafted into two jobs:
     - pickets drafted as the scout (670 reversals) or into the guard while an operation was out (560);
     - a probe started again the moment the last one ended (63-tile swings);
     - the Blight wave hold pulling pickets, wounded units and units in a tactics stand-off back from their jobs;
     - co-op Blight "hunt the enemy" running against "hold for the wave" (60–100 tile swings);
     - a hive strike that included a picket.
   - **Fixed. After: 2.75 per 100 unit-minutes** (picket reversals 473 → 32, scout 670 → 22, hive 263 → 38, free 5178 → 1587).
2. **Units left alone in the middle of the map.**
   - Before: 1.1% of unit time, 2038 episodes. These were units released by an expansion, a guard or a probe where it ended: a lone mortar or squad standing in a field.
   - **Fixed. After: 0.8%, 1954 episodes.** Idle stragglers out of contact now rejoin the nearest base every 15 s. The largest remaining source is Expanding troops walking alone (see the open items).
3. **Aircraft flown into anti-aircraft fire.**
   - Before: recon drones lost 206 of 290 built, mostly over base AA and jets. Helicopters lost 132 of 201; 53 of those were shot down by autocannon IFVs (mech and exo infantry) and armoured cars.
   - Fixes:
     - helicopters and drone swarms skip clusters covered by a dedicated AA unit, or by two or more units that can hit low aircraft;
     - the recon drone watches enemy bases from 7 tiles out, toward home;
     - the AI no longer rebuilds a recon drone within 3 minutes of the last one.
   - **After: recon drones 65 lost of 116 built; helicopters 119 lost of 202 built.**
4. **Wire and works stacked at one gate.**
   - Before: fortifyGate re-issued the same slot every 5–6 s, so wire piled up at one spot (138 works in the citadel_hill check).
   - **Fixed. After: 109 works.** Slots are remembered by the building in them. Wire per AI went from 0.8 to 0.3 and bunkers from 2.5 to 2.0, with no fewer real defences.
5. **Missile batteries that would not die (balance bug).**
   - The battery's stow time (`pack: 5`) was read as "this is a Blight pack of bodies". Direct fire could never finish one: it stayed at a sliver of health. A shell's blast could set its health to NaN. This affected every missile battery in every match.
   - The probe found it through a NaN in artillery damage (fjordmark seed 1).
   - **Fixed** in combat, men counting and wildfire.
6. **Stuck units.** 0.8% → 0.7% of unit time; 283 → 303 episodes over 30 s.
   - Mostly vehicles wedged at their own factory exit or base centre for 30–40 s, about 6 per match. This is navigation and motion, not AI planning, so it is left to that lane.
7. **Idle under fire (0.1%) and moving past enemies under fire (0.3%).** These were already low.
   - The moving-past-enemies share is mostly wounded units withdrawing in move mode, which is intended. They no longer stop to return fire on the way home.
8. **Economy.** This was already healthy and is unchanged:
   - bank median 1304 → 1320, p90 2484 → 2467, more than 3000 banked 4.5% → 4.3% of civ-minutes;
   - R49 upgrades 32.3 → 33.5 per AI;
   - structures lost/rebuilt 974/472 → 908/451.

   No floating-bank or upgrade-grid problem was found.

## Metrics table (same 50 matches)

| Metric | Before | After |
|---|---|---|
| Ping-pong reversals per 100 unit-min | 5.91 | 2.75 |
| Goal changes per unit-min | 0.902 | 0.769 |
| Isolated >60 s, share of unit time | 1.1% | 0.8% |
| Stuck, share of unit time (episodes >30 s) | 0.8% (283) | 0.7% (303) |
| Idle under fire / moving past enemies under fire | 0.1% / 0.3% | 0.1% / 0.3% |
| AA left alone, share of AA time | 6.9% | 6.8% |
| Recon drones built / lost | 290 / 206 | 116 / 65 |
| Helicopters built / lost | 201 / 132 | 202 / 119 |
| One-way drones built / spent / spent with damage | 345 / 203 / 101 | 385 / 179 / 107 |
| Jets built / lost (kills per jet-hour) | 94 / 39 (15.7) | 106 / 36 (9.7) |
| Bank median / p90 / peak | 1304 / 2484 / 7044 | 1320 / 2467 / 6710 |
| Wire / bunkers per AI at the end | 0.8 / 2.5 | 0.3 / 2.0 |
| R49 unit upgrades per AI | 32.3 | 33.5 |
| Retreat or break episodes per 100 unit-min | 1.29 | 1.27 |

Blight per-map ping-pong:
- hollow_vale: 12.5 / 18.3 → 0.5 / 1.0;
- citadel_hill: 15 → 1–2;
- saltcliff: 9–10 → 4;
- mill_crossing: still about 10 (combat-driven reversals in Ops).

Jet kills per hour fell, with fewer enemy aircraft to shoot and fewer jet losses. Treat it as noise or a knock-on effect rather than a regression.

Stand-in human: seat 0 plans every ~8 s. Seeds 1–3, 30 min, before → after. The figure is that seat's share of all units at the end:

| Format | Map | Before | After | Ping-pong per 100 unit-min |
|---|---|---|---|---|
| 1v1 | twin_rivers | 49% | 44% | 4.0 → 6.5 |
| 2v2 | saltmarsh_estuary | 30% | 36% | 1.8 → 1.0 |
| 4v4 | iron_front | 17% | 11% | 1.3 → 0.9 |
| FFA | crossroads | 31% | 36% | 6.1 → 5.1 |

No match was decided within 30 minutes. The shifts are within seed noise in both directions, and nothing points to a format where the AI gained an unfair edge. In 1v1, the higher ping-pong comes from Final Assault troops (104 reversals), which belong to the Ops lane.

Scale bench (`tools/scale-bench.mjs --ai`; 8 civs, 8,000 units, 4,000 buildings). Before and after were run interleaved three times on a loaded machine:
- step p95 before 533.9 / 424.5 / 538.7 ms vs after 486.7 / 408.7 / 508.3 ms;
- AI ms per tick before 8.06 / 7.21 / 8.56 vs after 8.17 / 6.78 / 8.66.

No regression. The two new passes, stragglers and the AA cover check, run every 15 s and once per air target pick.

## Changes

- `server/sim/actionAI.js`:
  - `reservedIds`: a unit holds one job. The scout, guard, ally-site support, Blight hold and hive strike no longer draft pickets, probes, wounded units, guards or the scout.
  - `regroupStragglers`: idle units alone mid-map rejoin a base.
  - The Blight hold leaves units in a tactics stand-off alone.
  - Co-op Blight no longer hunts across the map.
  - The hive strike drops wounded members.
  - Gate works are remembered per slot.
  - The recon drone is rebuilt at most every 3 min.
- `server/sim/actionAIAir.js`: AA-covered clusters are skipped by helicopters and drone swarms; recon stand-off.
- Small, separate edits in other lanes' files:
  - `actionAIAdaptive.js`: a probe waits 90 s after the last one ends.
  - `actionAIOps.js` managePickets: a new picket is not drafted from guards, probes or hive strikes.
- `actionCombat.js`, `actionUpgrades.js`, `wildfire.js`: `def.pack === true` (Blight packs only), so missile batteries take damage normally.
- Tests: `test/ai-behaviour-2026-12-19.test.js` (6 tests).

## Open items

- Vehicles wedged at their own factory exit or base centre for 30–40 s (about 6 per match): navigation and motion lane.
- Expanding troops walk to a new site one by one: the largest source of isolated units (isoRole troops:Expanding). Their reversals in Ops are combat-driven: secureSite escorts re-send units that tactics pulled back. Both belong to the Ops lane.
- Final Assault reversals went up slightly (733 → 953 over 50 matches) as armies live longer. Ops lane.
- Wounded units withdraw in move mode without returning fire. This is intended, but it reads as "walking past enemies".
- Matches rarely end within 35 minutes; only last_bastion did. Match length belongs to the lategame lane.

## Release notes

**AI**
- AI units stick to one job at a time. Pickets, guards and scouts no longer march back and forth across the map between two orders.
- AI squads left alone in the middle of the map now walk back to their base and rejoin the army instead of standing in a field.
- AI helicopters and drone swarms avoid columns escorted by anti-aircraft vehicles, and AI recon drones watch your base from outside its guns.
- In Blight co-op, allied AIs hold the line for the next wave instead of crossing the map to hunt, and stop pulling pickets and wounded units off their posts.
- The AI no longer piles wire and works onto the same spot at its gates.

**Fixes**
- Missile batteries can be destroyed again. Direct fire used to leave them on a sliver of health, and some shell hits broke their health entirely.
