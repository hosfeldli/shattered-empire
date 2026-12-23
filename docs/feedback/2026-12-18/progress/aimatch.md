# Lane: aimatch, normal matches that are fun (fb/aimatch, 2026-12-22)

Fun and visuals plan, round 4: normal (non-Blight) matches against the AI. Four items: the missile-programme
demolish/rebuild loop, an answer to the early tank rush, recognisable AI styles, and per-map pacing. Design notes:
docs/balance/AI.md, "Normal matches". "Before" in every table is a `git archive` snapshot of 64a6ea7 (this branch's
base), run with the same probe through `--sim=`.

## 1. Strategic programme demolish/rebuild loop
**Root cause.** In the preparation phase `siloStep` cleared a ring slot on the host base for the missile lab. Only
`p.nuke.saving` made `buildArmy` leave a slot open, and preparation never set it, so the next plan step refilled the
freed slot with an ordinary facility. On the step after that the host could change (it was re-chosen by sort every
time), and the AI cleared another building. The result was a demolish/rebuild every half minute that never got the lab
built.

**Fix** (`actionAIOps.siloStep`, `programmeHold`, `actionAI.buildArmy`): the cleared site is held for 90 s with one or
two slots kept open, the host is sticky, the lab goes in as soon as two slots are free, and at most one building is
pulled down every 45 s. The hold ends when the silo stands.

The final test run turned up a second cause: a demolition is refused while a facility is training, and the AI keeps both
its Heavy Weapons Works busy, so the second site for the lab could stay blocked for good. The programme now pulls down
an idle spare first and, when every spare is training, cancels that facility's queue (refunded) first, as a player
would. The probe numbers below were measured before this last fix, so they understate the lab and silo counts if
anything.

`node tools/ai-demolish-probe.mjs` on twin_rivers, fortress_pass, crossroads and stepping_stones, seeds 1 and 2, 45 min
(8 matches):

| | Before | After |
|---|---|---|
| Self-demolitions | 83 (10.4 per match) | 29 (3.6 per match) |
| Ordinary facility rebuilt on a cleared site | 55 | 3 |
| Lab or silo built on a cleared site | 21 | 18 |
| Silos built | 6 | 9 |
| Missiles launched | 4 | 7 |

## 2. Early tank rush (minutes 8 to 10)
**Before.** The AI saw the tanks only when its own push ran into them (seed 6: first contact at minute 12, lost at
minute 16). The 0.12.0 composition response did answer, but too late, and the AI kept meeting the column in the open.

**Fix** (`server/sim/actionAIRush.js`, reusing the `p.comp` picture and the 0.12.0 answers):
- The scout buggy looks at the nearest enemy base every 140 s from minute 6.
- An armour mass (900+ value, half of what that owner shows) between minutes 5 and 21 puts anti-tank squads and field
  guns at the front of the build list while short.
- It braces the threatened base with mines and AT works on the column's axis.
- It holds its own assault while short.
- When the column is within 34 of a base, the free army pulls back to the defences instead of meeting it in the open.
- Once the column is spent, a 60 s counter-attack follows.

None of this runs unless armour is actually massed, so ordinary games do not change (see item 3, first push and rush
alerts).

`node tools/ai-comp-probe.mjs tanks 1..16 40` (twin_rivers 1v1, a scripted side that builds only tanks against an
Adaptive AI, 40-min cap):

| | Before (16 seeds) | After (16 seeds) |
|---|---|---|
| AI wins / scripted wins / at the cap (AI ahead) | 8 / 1 / 7 (7) | 8 / 0 / 8 (7) |
| Scripted side ahead at the end | 1 of 16 (seed 6: AI destroyed at 16 min) | 1 of 16 (seed 1: at the cap, AI still alive) |
| Seeds 1–8, scripted side ahead (brief's "2 of 8" on HEAD, first run) | 2 (seeds 4, 6) | 1 (seed 1, at the cap) |
| Anti-tank units by minute 15 (sum over seeds) | 103 | 116 |
| Delay to 40 % counters in production (median) | 7.3 min | 5.5 min |
| Counter share of production, min 0–8 / 8–16 / 16–end | 17 / 22 / 60 % | 17 / 29 / 57 % |
| AI value killed per value lost (mean) | 2.22 | 2.11 |

The AI no longer loses a match to the rush (seed 6: alert at about 9.5 min, held, won at 25 min). Seed 1 is now the weak
one: the AI survives to the cap but is behind (kill ratio 0.86). The mean kill ratio is about the same.

## 3. Recognisable AI styles
**Before.** The three Adaptive styles differed only in opening time, push size, the works budget and a composition tilt.
In AI-only sims they played much alike: no raid parties at all, raiders sent only inside the push's task forces (0.6 per
AI per match), and no counter-attacks.

**Fix** (`server/sim/actionAIStyles.js`, `STYLES.*.fort / worksStart / counter` in actionAIAdaptive):
- **Raider.** A raid party every 130 s between its own assaults (3 to 6 units: technicals, armoured cars or carriers plus
  up to two rifle squads). It goes for supply relays, outposts and lightly held economy through `actionAIOps.runRaid`, and
  comes home after 150 s or once it has lost 35 % of its strength. One armed work per base fewer, and works start a
  minute later.
- **Turtler.** Two more armed works per base, works start 150 s sooner, and a counter-attack at any level once an attack
  on its bases has been beaten off.
- **Combined arms.** The baseline: an artillery preparation, then a combined push on several axes.
- **Told to the player.** On first contact each human side gets one notice through the existing player notices:
  "<AI>: their commander favours raids: guard your outposts and supply relays." (or "…favours a fortified defence and
  sharp counter-attacks", or "…favours combined-arms pushes behind an artillery barrage"). There is no client change.

`node tools/ai-style-probe.mjs <8 maps> 1..8 100` (twin_rivers, mirefen_gap, serpentine, crossroads, highland_fork,
fortress_pass, stepping_stones, saltmarsh_estuary; 64 all-Adaptive matches; per AI per match):

| Style | AIs | Raid parties (before → after) | Raiders sent | Armed works | Counter-attacks | First push (min) | Win share |
|---|---|---|---|---|---|---|---|
| Combined arms | 64 | 0 → 0 | 0.3 → 0.2 | 23.6 → 18.9 | 0 → 1.1 | 15.3 → 15.3 | 0.69 → 0.89 |
| Raider | 44 | 0 → 4.0 (7.6 targets) | 0.6 → 9.6 | 16.7 → 16.4 | 0 → 1.2 | 14.5 → 13.8 | 1.14 → 1.02 |
| Turtler | 84 | 0 → 0 | 0 → 0 | 33.1 → 30.8 | 0 → 1.4 | 19.4 → 17.5 | 1.16 → 1.07 |

Win share is wins divided by a fair seat share in decided matches, so 1.00 is fair. The spread narrowed from .69–1.16 to
.89–1.07. An earlier version (raids every 95 s, pulling back at half strength) cost raiders too much: 0.80 on 8 maps and
0.57 on the two slow maps. Rush alerts in these ordinary games come to 0.5–0.7 per AI per match, and the first push did
not move later, so the AI has not become paranoid or slow.

## 4. Per-map pacing
Telemetry (BigQuery `se_telemetry.match_lifecycle`, AI matches): saltmarsh_estuary 99.8 min, fortress_pass 42 min
average (65.6 max), stepping_stones 25–52 min. In the sims, two patterns explained the long matches:
- **Fortress Pass.** The Keep changed hands for 60 minutes. Every flip reset the stalemate clock, so the strategic
  programme never started, while both sides sat in Final Assault and banked energy.
- **Stepping Stones and Saltmarsh.** The last players hold out on island capitals or behind land bridges.

**Fix** (`server/sim/mapPace.js`, a `pace` entry on those three maps only; other maps are unchanged):
- `late` speeds the late-game clock: strategic programme start, the AI's closing bars, the siege-shield fade and the
  waves tempo.
- `siege` speeds the wear on a long-held defence.
- `churn` keeps a site that changed hands 3+ times in 10 minutes out of the stalemate key.

| Map | Pace | Median (before → after) | Mean (before → after) |
|---|---|---|---|
| saltmarsh_estuary | late 1.3, siege 1.15 | 40.5 → 37.6 | 52.2 → 45.8 (one match at the cap) |
| fortress_pass | late 1.3, siege 1.2, churn | 45.4 → 42.6 | 51.0 → 49.4 |
| stepping_stones | late 1.4, siege 1.25, churn | 58.9 → 54.6 | 61.3 → 55.3 |
| twin_rivers (no pace entry) | | 57.9 → 52.4 | 61.6 → 54.3 |
| mirefen_gap (no pace entry) | | 50.9 → 39.2 | 52.2 → 49.8 |
| highland_fork (no pace entry) | | 57.2 → 55.6 | 60.6 → 55.7 |
| crossroads (no pace entry) | | 58.1 → 62.8 | 60.8 → 65.5 |
| serpentine (no pace entry) | | 40.2 → 44.8 | 45.1 → 45.2 |

Tuning runs on fortress_pass and stepping_stones (8 seeds each):
- Late and siege alone made Fortress Pass worse: median 55.5, two matches at the 100 cap, Keep tug of war.
- Adding `churn` brought it to median 46.1 with all 8 decided.
- A stronger setting (late 1.4/1.5, siege 1.3/1.35) gave no better median and heavier tails (94, 96 and a cap), so it was
  reverted.

Still open: the maps without a pace entry run 40–65 min in AI-only sims. The cause is global, not per map: AIs are
energy-rich and materials-starved, and a missile costs 2160 materials. That is outside this lane's map-specific scope. A
human player usually ends a match sooner than AI against AI.

## Tests
`test/ai-match-2026-12-22.test.js`:
- **Programme.** A cleared ring site is held for the lab, with no ordinary refill and at most two demolitions in 240 s,
  and the lab goes up even when the only spare facilities are training; `programmeHold` semantics.
- **Rush.** The alert is raised for massed tanks, not for a combined mix and not outside the window. Also covered: the
  anti-tank answer, the assault hold and its lapse, the fall-back line and the counter after the column is spent, and
  the scout watch timing.
- **Styles.** The style leanings, a raider's raid party (size, types, kept out of other drafts, ends, cooldown, none while
  its own assault is under way, none for other styles), and the first-contact notice being sent once.
- **Pacing.** The catalog entries; lateClock, paceSiege and the waves tempo; the siege factor in updateStanding; a
  churned site not resetting the stalemate clock (and still resetting it without the map flag).

Probes: `tools/ai-demolish-probe.mjs` (new), `tools/ai-style-probe.mjs` (new), `tools/ai-comp-probe.mjs` (existing).

## Files
- New: server/sim/actionAIRush.js, server/sim/actionAIStyles.js, server/sim/mapPace.js, tools/ai-demolish-probe.mjs,
  tools/ai-style-probe.mjs, test/ai-match-2026-12-22.test.js.
- Changed: server/sim/actionAI.js, actionAIOps.js, actionAIWorks.js, actionAIAdaptive.js, actionAIWaves.js,
  mapCatalog.js; docs/balance/AI.md, docs/gameplay-overhaul/AI_OPERATIONS.md.

## Release notes
- AI opponents no longer tear down and rebuild a facility every half minute while preparing their strategic missile programme: they clear one ring site, hold it and build the missile lab there.
- AI opponents now see an early tank rush coming: their scout watches your base, they rush anti-tank squads and field guns, mine the approach and fall back to their defences, then counter-attack once the push is spent.
- AI commanders now play to their style: raiders send fast raid parties against your outposts and supply relays, turtlers dig in with extra works and counter-attack, combined-arms commanders make balanced pushes. You are told which on first contact.
- Fortress Pass, Stepping Stones and Saltmarsh Estuary play to a finish sooner against the AI: a site that keeps changing hands no longer stalls the endgame, and long-held last strongholds wear down faster.
