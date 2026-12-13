# Combat agent progress (handoff)

Rule since the usage-limit stop: no subagents; the lead works inline, one item at a time.

## Done (round 1)
- Scaffold: behaviour.js (postures, wire bits 17-21 ratified by server), hooks in actionCombat.
- Vehicles: armour.js + vehicleBehaviour.js (facing/penetration, turret traverse, hull angling, hull-down, reverse flag).
- Infantry: infantryBehaviour.js (postures, prone, crawl, bounding, breaking/rallying, dive, scatter).
- Destruction: death variants (kill.dv), wreck burn time, ruins/feature/structure cover.
- Balance: CATALOG.md (generated: tools/balance-catalog.mjs; assemble via the before/after tables), DESIGN.md, first data pass.
- Release notes (0.8.0 "Combat" section), LOG.md.

## Done (round 2)
- AI: skill-scaled counters, Blight-aware allies (blightStep), docs/balance/AI.md. Carrier role. armour on unit defs.
- PROTOCOL.md §6: hull-down decode, hit.ar, kill.dv (stable encodings).

## Final phase: NOT RUN (permission denied for running the sim from this agent; the lead runs it)
- node tools/balance-catalog.mjs --facing=front|side|rear (static, already reflected in CATALOG.md)
- node tools/combat-sim.mjs 3 > docs/balance/DUELS.md   (equal-value duels; expectations in the table's column)
- node tools/action-balance.mjs all 1,2 25 --difficulty=normal (AI vs AI; compare with docs/gameplay-overhaul/BALANCE_TESTS.md)
- node tools/blight-sim.mjs (blight's harness: AI allies' losses per wave)
combat-sim.mjs has never been executed: expect small fixes (spawn placement, removeBuilding of HQs, event read).

## Backlog (next, in order)
1. AI: audit + fixes (counter-composition from scouting, concentrate force, retreat damaged units, flank at Hard+,
   use abilities, Blight-aware allies — blight request). Write docs/balance/AI.md.
2. Carrier role (mech_infantry) distinct from the IFV; mortar check; special forces watch.
3. Second behaviour pass: squads in buildings/towns, engineer clear of rubble, vehicle crush (dv 3).
4. Final phase: tools/combat-sim.mjs (unit-vs-unit duels on a flat test map) + tools/action-balance.mjs AI-vs-AI; run; report.

## Open requests (docs/agents/REQUESTS.md, from:combat)
server: u.paceMul / u.reverse in unitMotion (in progress), SLOT_NEAR duplicate in actionOrders (their in-flight edit).
client-perf: decode posture bits. art: clips (in progress). world: ar/dv/burn effects. ui: state readout (in progress).
To combat: server actionFlight perf (asked them to do it), blight AI request (backlog item 1).

## Round 2 (2026-12-12, new combat lead): DONE
Details, numbers and the bug list: LOG.md "Round 2". Logs in D:/Projects/se_scratch/checkpoint/:
combat-sim-r2-final.log, action-balance-combat-r2.log, server-tests-combat-r2b.tap (616/616 pass).
1. Garrison regression fixed (actionGarrison.unindex vs the server's MoverIndex).
2. Counter web: six real bugs fixed (blasts hit the roof, HE floor on every squad in a blast, no target leading,
   blast smoke blinding the attacker, hull-down creeping forward, AT teams breaking after 2 losses), a seek-shooter
   behaviour added, and the data pass in the LOG table. combat-sim (3 seeds, gap 5): every expectation holds except
   exo_infantry vs mech_infantry (1/2 at 3 seeds, 3/2 at 5: about even) and field guns attack-moving (A?, 1/2; in the
   hold layout, their real use, 2/1). Mortars lose to equal-value rifles in both layouts (expectation "?").
3. Blight AI: blightStep rewritten (AI.md "Round 2"). blight-sim Veteran: survival overrun at waves 5–7 (was 6),
   hives burned 0–2 (was 0), purge 1–3. NOT solved: the AI still loses its main base by wave 6–7.
4. Balance tests: all resolved (intended changes commented in the tests; regressions fixed in code).
5. AI-vs-AI (8 maps, 1 seed, normal): tanks 90 built in 8 matches (was 20 in 46), 2.9× value (was 5.5×); IFV 1.7×
   (2.2×), carrier 1.0× (1.85×), AT 1.7×. 5/8 matches decided (these maps were 5/16). Twin Continents, Compass Rose
   and Iron Front still end undecided at 25 min.
Release notes: Combat section rewritten (14 bullets, all ≤ 260); the other sections' length errors belong to other agents.

## Backlog (round 3, in order)
1. Blight holding: why the main base falls at wave 6–7 on Veteran. Ideas: garrison infantry in bunkers during waves
   (husk-proof), mortars/SP guns firing on the approach (wave staging points), engineer repair of walls between waves,
   fortifyBase budget scaling with the wave number. Coordinate with blight (creature numbers are theirs).
2. Undecided matches (Twin Continents, Compass Rose, Iron Front): look at actionAI closing/Final Assault odds on large
   maps; consider the strategic programme starting earlier when the army is idle.
3. Weak units in AI play: militia 0.3×, armored car 0.5×, mortar 0.4×. Armored cars now bounce rifles but die to AT;
   consider cheaper armored car or AI using it only for raids/scouting; mortars need the AI to keep them behind the line
   (setup at max range) — check actionAIOps artillery stand-off for mortar teams.
4. exo vs carrier at equal value is about even; decide whether the IFV should win (raise ATGM damage) or accept.
5. Regenerate CATALOG.md (node tools/balance-catalog.mjs) for the round-2 numbers; the TTK table in DESIGN.md §3 is
   updated by hand.
6. Old open items: posture-aware AI (reinforce pinned squads, pull broken ones), deliberate flanking against tanks,
   vehicle crush (dv 3), squads in towns.
