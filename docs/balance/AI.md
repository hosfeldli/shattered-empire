# AI combat play (combat agent)

## Audit (2026-12-12)
The action AI (`actionAI.js` planner, `actionAIOps.js` task forces, `actionAIWorks.js` field works, `actionAIUpgrades.js`) is
already layered: role-share composition by era, urgent answers to air and armour, staged task forces with flank axes,
artillery stand-off and bombardment, a 1.85× (2.4× in a final assault) outmatched withdrawal, evacuation of wounded units
(not on Relaxed), pickets, raids, stalemate handling and a strategic missile programme. Difficulty shows in planning
cadence, attack size, opening time and the `skill` profile in constants.js DIFFICULTY.

Gaps found:
1. Counter-composition ignored `skill.counter`: every level answered enemy armour with "AT squad or tank" and nothing else,
   and nothing answered massed infantry or scouted defences. With armour facing, rifles and MGs no longer hurt armour, so an
   AI that fields infantry against tanks loses badly.
2. The Blight's civ counted as a rival with bases to attack; no preparation before waves (blight request).
3. `force()` judges strength by attack × health; acceptable after this pass (it tracks cost closely), but it ignores facing,
   cover and posture. Open.
4. Micro (postures, bounding, hull-down, reversing, breaking and rallying) is automatic on the server for every owner, so
   the AI gets it without orders.

## Changes
- `buildArmy`: counters scale with `skill.counter` (Relaxed 0, Standard .35, Hard .7, Expert .85, Brutal 1):
  armour seen × (1 + .8 counter) against AT capacity (AT squads, tanks, 1.5 × field guns, IFVs, 1.5 × autonomous tanks);
  from Standard at tier II the answer is AT squads, field guns and IFVs (tanks only on Relaxed / tier I);
  massed enemy infantry (≥ 8, > 60% of the seen ground army) → tanks and carriers (tier I: mortars);
  ≥ 3 scouted enemy defences (Expert+, counter ≥ .5) → SP artillery (tier I: mortars).
- The Blight's civ is never chosen as an operation target; the AI fortifies during the Blight's prep and breather phases.

## Per difficulty (after)
| Level | Counters | Notes |
|---|---|---|
| Relaxed | old plain rule (AT squad / tank vs armour) | slow plan cadence, larger attack size, readable mistakes |
| Standard | AT squads, field guns, IFVs vs armour; HE vs infantry swarms | the fair benchmark |
| Hard | stronger counter weighting (×1.56 armour) | screens, longer plans |
| Expert / Brutal | also artillery vs scouted defences | raids, multi-axis; Brutal's economic help only with Fair Play off |

## Open
- Hive burning and husk-aware infantry placement in Blight modes.
- Use `u.posture` / suppression to reinforce pinned squads and pull broken ones; deliberate flanking against tanks.

## Round 2 (2026-12-12)
- **Blight co-op modes** (survival, holdout, purge): during a wave the whole ground army (operations included) attack-moves
  back to the main base and the planner runs no operations (`blightStep` returns true). Versus / outbreak keep the old
  rule (idle infantry fall back). Hive strikes: hive and Heart positions are public, so an army at its floor sends up to
  16 units (vehicles first, infantry only from a surplus over the floor, never mortars) to the nearest hive within 60 in
  any phase; the group is excluded from operations (`troopsFor`) and from the wave recall, relieved when its target dies,
  it falls below 3, or after 240 s; next strike 20 s later.
- Co-op Blight: saving for Tier II beats saving for another settlement after 135 s, and only settlements within 18 of the
  main base are taken. From Tier II the AI keeps an SP gun per 8 units and carriers/tanks for a fifth of the army.
- All modes: when a tank tops the vehicle works' list but is not yet affordable, the works saves for it (from half its
  price) instead of buying a cheaper hull (AI-vs-AI log: 20 tanks in 46 matches at 5.5× value).
- blight-sim (veteran, seeds 3–5): survival overrun at waves 5–7 (was 6), hives burned 0–2 (was 0); purge 1–3 burned.
  The AI still loses its main base by wave 6–7 on Veteran; see PROGRESS.md.

## Round 3 (2026-12-13, 0.8.0 and 0.8.1): fun to play against
Code: `actionAITactics.js` (new), `actionAI.js`, `actionAIOps.js`, `actionAIWorks.js`, `actionCombat.acquire` (focus).
Harness: `node tools/action-balance.mjs <maps> <seeds> 30 --mix=easy,normal` (difficulty table; same personality on
every seat of a match).

**Battle tactics** (`aiTactics`, once per plan, at most 8 single-unit orders; cooldowns in `p.tac`):
| Behaviour | Relaxed | Standard | Hard+ |
|---|---|---|---|
| Flank a tank seen front-on (to ~75° off its nose, inside weapon range) | – | AT squads | + IFVs, tanks |
| Armour onto whatever pins or breaks a squad; a mortar / SP gun shells it | – | 1 helper | 2 helpers |
| Mortars and SP guns step back from enemies that closed in | – | yes | yes |
| Damaged vehicles (< 42 %) back out of contact | – | – | yes |
| Focus fire (self-chosen targets prefer damaged ones; acquire score − focus × health lost) | 0 | .25 | .55 / .7 / .8 |
| Evacuate wounded | – | < 30 % | < 38 % |
Broken squads are never re-ordered (an order cancels a break). `battleForce` (armour share against each weapon, posture:
hull-down / garrisoned 1.35, cover / prone 1.2, broken .4) replaces attack × health in the withdraw, regroup and raid checks.

**Operations:** members of a launched force already at the objective fight there (they were sent back to their rally
with a plain move and never fired); siege orders every 8 s; reinforcements go in groups of 3+ (4 on Relaxed) or after
30 s; members in a firefight are not re-ordered by `advance`; militia stay out of assaults (home guard, pickets,
capture squads); lost scouts are replaced after 2 minutes; a lone scout no longer recalls the army; contested
settlements are taken by most of the army (Standard+); one picket in the first ten minutes.

**Closing out:** closing escalates with time (minute 19 at parity, minute 23 with any 16-strong army); Standard+ ranks
weakly held objectives and nearly eliminated rivals first; Hard+ counter-attacks within 45 s of beating off an attack.
The Decisive Domination rule was removed in 0.8.1 (user), so matches end by elimination or territorial control.

**Economy:** savings for an unsettled settlement's headquarters and for the next tier hold unless the army is badly short
(< 70 % of its floor, or below it in the first 5 minutes); scouts and trucks are not "armour" for the counter rule; no
armoured cars against AT-heavy enemies.

**Difficulty separation (0.8.1).** Before: Relaxed beat Standard 14–0 … 20–4 in 2-player mixed matches. Bisecting found
no single cause: every Standard-only activity cost a little, and Relaxed's quick second headquarters (minute 3–4) was
the biggest edge. Relaxed now expands slowly and readably (first new headquarters from minute 6, then one every five
minutes), keeps one item queued per facility, opens at minute 7 and never all-ins before closing; Hard's planned works
budget is Standard's (its heavier works cost it the army). Results: docs/balance/LOG.md.

**Trench networks (0.8.1, user):** base fire lines of 4+ hexes are drawn as zig-zags of fire bays toward the threat;
Hard+ (Standard from minute 12) links each line back to its strongpoint with a communication trench; idle home infantry
(militia first, about one squad per two hexes) walk into finished trenches near their base, where `manTrenches` sets
them on the fire step. `trenchNear` read trench entries' x / z, which they do not have, so every line counted as clear
ground; it now uses the tile centre.

## Composition response (aicomp, 2026-12-21)
User: "Have the AI dynamically respond to your army composition." The hand-written counter rules in `buildArmy` (armour →
AT squads / field guns / IFVs; massed infantry → tanks, carriers or mortars; AT-heavy → SP guns, mortars and rifles;
defences → artillery; round 3's "no armoured cars") are replaced by one data-driven response, `server/sim/actionAIComposition.js`:

- **Picture.** Every 4 s (`COMP.every`) the plan records, per hostile side, the value (materials + 2 × energy) of each unit
  type it can see right now, kept as a decaying peak (half-life 3 min), plus its scouted defences (`knownDefences`, capped
  at a quarter of the units' value). No map hacks: only `game.sees`. A *belief* of the enemy mix follows that picture with a
  time constant of 130 s at skill.counter 0 down to 35 s at 1 (Adaptive band .35–.85: about 95–50 s), so a player who
  switches composition gets a window, and an AI the rubber band has pushed up (behind) catches on faster. Plain data in
  `p.comp`, saved with the plan.
- **Counter table.** `server/sim/counterTable.js` is the cost-equal duel matrix of `tools/counter-matrix.mjs` (counters
  pass round 2, 8 seeds); `node tools/counter-matrix.mjs 8 --module=server/sim/counterTable.js` regenerates it after a
  balance change. The edge of a over b is (score(a, b) − score(b, a)) / 100; against defences it comes from the weapon
  (indirect fire +.7, infantry −.3).
- **Weights** (both directions). Each own type scores its mean edge against the believed mix less its mean edge against a
  reference army (Tier I: the AI's ROLES mix; from Tier II: what Adaptive AIs actually fielded, `FIELDED`), so an ordinary
  enemy changes nothing. Multiplier = exp(2.4 × strength × score), clamped .3–2.8; strength = skill.counter × confidence
  (value seen / 1400). `compositionPick` moves each role's share by its types' mean multiplier (every role keeps 45 % of its
  baseline share, line infantry at least 16 % of the army; a role whose every type is cut gets none) and the weights within
  a role; a type under .5 leaves its role, and one under .9 is not trained past its own share of the role (the motor works
  stops adding tanks against massed tanks while the field guns catch up). A type the mix hard-counters is cut below .5: against a
  massed mix (one class ≥ 45 %), any type with mean edge ≤ −.6; against any mix, a direct-fire ground type that 60 %+ of
  the mix beats outright (the armoured car into anti-tank weapons: round 3's rule, generalised). Rifle squads are never cut.
- **Answers** (urgent). For each threat class with a real share of the belief (24 % → 12 % of it with skill), the value of
  own units that beat it (value × edge) against the value seen × .45–.95: short, the two best answers it can train go to
  the front of the build list (urgent when half short), never past 30 % of the army each.
- **Air and upgrades.** AA vehicles and fighter jets count the aircraft of the picture (jets: helicopters and strike
  aircraft, drones half); the airfield's mix is weighted by the multipliers and the air share scaled by their mean (.5–1.4:
  fewer helicopters into massed AA and autocannons, more against armour); drones stop against a mix that shoots them down.
  `actionAIUpgrades` reads the picture for its line choices (`needs`) and perimeter paths (`choosePath`). The Heavy Weapons
  Works comes before the airfield when the answer leans on field guns or SP guns.
- **Visible.** A new main threat is noted in the plan ("Massed armour seen: shifting production to Anti-Armor Squad and
  Field Gun.", spectators) and told to the human side fielding most of it, at most every 5 minutes, through the existing
  player notices ("<AI> has scouted your armour and is answering with …").
- Not against the Blight (its creatures are not in the table; the horde rules stay).

Verification: `tools/ai-comp-probe.mjs` (1v1 on twin_rivers, a scripted side held to one composition via the plan's probe
hook `p.script.only` against an Adaptive AI); numbers in docs/feedback/2026-12-18/progress/aicomp.md.
