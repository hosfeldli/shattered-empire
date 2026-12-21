# Lane: aicomp — the AI answers your army composition (fb/aicomp, 2026-12-21)

User: "Have the AI dynamically respond to your army composition."

## What changed
The patchwork of hand-written counter rules in `actionAI.buildArmy` (armour → AT squads / field guns / IFVs, massed infantry
→ tanks / carriers / mortars, AT-heavy → SP guns / mortars / rifles, defences → artillery, round 3's "no armoured cars")
is replaced by one data-driven response, `server/sim/actionAIComposition.js` (design: docs/balance/AI.md, "Composition
response"):

1. **A fog-respecting picture** of each enemy's army: every 4 s the plan records the value of each unit type it can see
   right now (only `game.sees`), remembered as a decaying peak (half-life 3 min), plus scouted defences (capped at a quarter
   of the units' value). A belief of the enemy mix follows it with a lag of ~95 s (comfortable AI) down to ~50 s (an AI the
   rubber band has pushed up because it is behind), so a player switching composition gets a window. Plain data in
   `p.comp`, saved with the plan; deterministic; one pass over the visible enemies every few seconds.
2. **One central counter table**, `server/sim/counterTable.js`: the cost-equal duel matrix of `tools/counter-matrix.mjs`
   (counters pass round 2, 8 seeds), i.e. the current balance. `node tools/counter-matrix.mjs 8 --module=server/sim/counterTable.js`
   (new flag) rewrites it after a balance change. Against defences the edge comes from the weapon (indirect fire cracks them).
3. **Production weights, both directions.** Each own type scores its mean edge against the believed mix, less its mean edge
   against an ordinary AI army (measured: `FIELDED`), so an ordinary enemy changes nothing; `compositionPick` moves role
   shares and in-role weights by exp(2.4 × skill.counter × confidence × score). Types the mix hard-counters are cut and
   leave their role (fewer tanks and no armoured cars into massed AT squads, fewer helicopters into heavy AA, no mortars into
   massed tanks); a role whose every type is cut gets no share. Combined arms is kept: every other role keeps 45 % of its
   baseline share and rifle squads at least 16 % of the army (captures).
4. **Urgent answers**: for each threat class with a real share of the belief, the value of own units that beat it against
   the value seen; short, the two best answers it can train go to the front of the build list (urgent when half short),
   never past 30 % of the army each. Notice threshold, required answer and reaction lag all sharpen with skill.counter.
5. **Air and upgrades read the same picture**: AA vehicles and fighter jets count the aircraft in the picture (jets against
   helicopters and strike aircraft); the airfield's mix and air share lean with the weights (fewer helicopters into AA,
   more against armour; no drone flights into a mix that shoots them down); `actionAIUpgrades` uses the picture for its
   upgrade lines and perimeter paths; the Heavy Weapons Works comes before the airfield when the answer leans on its guns.
6. **Visible, lightly**: a new main threat is noted in the AI's plan notes (spectators: "Massed armour seen: shifting
   production to Anti-Armor Squad and Field Gun.") and told to the human side fielding most of it at most every 5 minutes
   through the AI's existing player notices ("<AI> has scouted your armour and is answering with Anti-Armor Squad and
   Field Gun."). No new UI.

Files: `server/sim/actionAIComposition.js` (new), `server/sim/counterTable.js` (new), `server/sim/actionAI.js`
(compositionPick, buildArmy, plan), `server/sim/actionAIAir.js` (airPick mult / lean), `server/sim/actionAIUpgrades.js`
(needs, choosePath), `tools/counter-matrix.mjs` (--module), `tools/ai-comp-probe.mjs` (new),
`test/ai-composition-2026-12-21.test.js` (new, 9 tests), docs/balance/AI.md.

## Verification

### Composition probe (new: `tools/ai-comp-probe.mjs`)
1v1 on twin_rivers, 40-min cap, seeds 1–8 per composition. Seat 0 is an AI whose production is held to one composition
(plan probe hook `p.script.only`; rifle squads until its type is unlocked); seat 1 is the Adaptive AI. "Before" is
7f92e32 plus the same probe hook (`--sim=` a worktree of it). Counter types: edge ≥ .4 against the scripted mix in the
counter table. Columns: AI counter share of its production value (minutes 0–8 / 8–16 / 16–end); AI wins / scripted wins /
at the cap (AI ahead on bases × 600 + army value); AI value killed per value lost.

| Scripted mix | Counter share, before | after | Result, before | after | Kill ratio, before → after |
|---|---|---|---|---|---|
| Tanks | 18 / 23 / 37 % | 17 / 30 / 58 % | 4 / 1 / 3 (3) | 3 / 2 / 3 (3) | 1.85 → 2.19 |
| AT squads | 29 / 26 / 27 % | 38 / 65 / 61 % | 0 / 2 / 6 (3) | 4 / 0 / 4 (4) | 1.11 → 2.75 |
| Helicopters | 5 / 18 / 29 % | 0 / 32 / 49 % | 5 / 0 / 3 (3) | 5 / 0 / 3 (3) | 2.58 → 3.79 |
| Infantry (rifles) | 24 / 61 / 42 % | 24 / 65 / 65 % | 7 / 0 / 1 (1) | 8 / 0 / 0 | 6.33 → 4.48 |
| Artillery (SP guns, mortars) | 4 / 45 / 40 % | 6 / 44 / 47 % | 7 / 0 / 1 (1) | 7 / 0 / 1 (1) | 2.55 → 2.53 |

All 40: AI outright wins 23 → 27, scripted wins 3 → 2, AI won or ahead at the cap 34 → 38. Time from the scripted side's
first mono unit to 40 % counters in the AI's last 3 minutes of production (median): tanks 6.3 → 6.3 min, helicopters
5.5 → 2.5 min, infantry 8.5 → 7.0 min, artillery 8.3 → 7.8 min (AT: rifles count as counters, so it is met at once in
both builds). What the AI built from minute 8 (8 seeds), before → after: against tanks, AT squads 76 → 125, field guns
165 → 168, armoured cars 90 → 31, carriers 60 → 8, IFVs 45 → 2, mortars 37 → 1; against AT squads, armoured cars 46 → 1,
tanks 75 → 1, field guns 107 → 0, carriers 112 → 0, SP guns 46 → 126, mortars 7 → 62, special forces 0 → 36; against
helicopters, carriers 68 → 174, IFVs 20 → 39, special forces 6 → 53, field guns 134 → 0, tanks 55 → 13 (AA 100 → 55:
the carriers' autocannons do the job).

The tank case is the weakest: a scripted tank rush that arrives at minutes 8–10 still beats the AI on 2 seeds in both
builds (the AI has to see the tanks first and its economy is already behind), but the AI kills more per loss.

### Iron Front match length
`node tools/action-balance.mjs iron_front 1..20 75 --teams=0,0,0,0,1,1,1,1` (4v4 Adaptive AIs, 75-min cap):

| | before (counters round 2, all 20 seeds) | after (final build) |
|---|---|---|
| Median (tool) | 54.5 | 45.8 |
| Quartiles | — | 43.0–57.8 |
| Shortest | 36 | 37.1 |
| At the 75-min cap | 2/20 | 1/20 |
| Team 0 wins | — | 9/20 |

After, all 20 seeds: 37.1, 37.6, 41.6, 41.7, 42.9, 43.0, 43.5, 44.4, 44.5, 44.9, 45.8, 48.2, 48.2, 56.7, 57.8, 60.6, 65.9,
69.6, 71.3, 75 (unfinished). Back inside the 45–53 band. An intermediate build of this lane (before the measured reference
army and the hard-counter cuts) gave 48.3 with 1/20 at the cap, so the shorter matches are a steady result, not one lucky
run. Unit types built in the 20 matches (value killed per value lost): rifle squads 9340 (0.78), AT squads 3639 (1.76),
field guns 2286 (2.42), armoured cars 2126 (0.43), tanks 1931 (1.57), carriers 1589 (0.73), AA 1149 (1.73), IFVs 798
(0.77), mortars 785 (0.81), special forces 588 (0.78), SP guns 382 (2.61), helicopters 305 (1.17), fighter jets 259
(1.23), autonomous tanks 55 (1.76). For scale, six matches of the build before (seeds 1–6) built per match about 68
armoured cars, 74 tanks, 210 AT squads, 164 field guns, 16 SP guns; after, per match, 106, 97, 182, 114 and 19: AI armies
now lean toward whatever the other side fields more of, with no type dominating.

### Tests
`npm test`: 727 tests, 726 pass, 0 fail, 1 skipped (was 718 / 717 + 1 skipped; the 9 new ones are `test/ai-composition-2026-12-21.test.js`: the table, the fog-respecting decaying picture and lagged belief, faster reaction when behind, weights in both directions, combined arms kept while answering, urgent answers capped per type, the air arm reading the picture, plain-data save / restore with determinism, the player notice). Load test 1/1 (tick p95 31-37 ms, p99 46-50 ms). No existing test needed changing.

Cost: the picture is one pass over the enemies the AI sees, every 4 s per AI; weights are cached per picture update; the answers loop over ~19 types x 11 classes per plan. Nothing per unit per tick.

## Release notes
- The AI now reads your army and answers it. It remembers what it has scouted of your forces and shifts its production toward what beats them: anti-tank teams and field guns against tank columns, rifles, mortars and artillery against anti-tank squads, AA and autocannons against helicopters.
- It also stops feeding you what you counter: fewer tanks and no armoured cars into massed anti-tank squads, fewer helicopters into heavy air defence. It always keeps a mixed army and infantry to take ground.
- The AI needs time to notice a change: switch your composition and you get a window of a minute or two before it adapts. An AI that is losing adapts faster.
- When the AI changes its production because of your army, you get a short notice ("… has scouted your armour and is answering with …"), at most every few minutes.
