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
