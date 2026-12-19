# Lane: ai (Workstream H) — progress

Branch `fb/ai`. Items in order: R54, R9 + R20, R10, R55 (H4).

Note on scope: the RTS ("action") ruleset that every match now runs uses `actionAI.js` + `actionAIOps.js` /
`actionAIWorks.js` / `actionAITactics.js`. `ai.js`, `ai2/`, `missions.js`, `governor.js`, `planner.js` and
`autonomy.js` belong to the classic (native) ruleset; they are touched only where `DIFFICULTY` changed shape.

## R54 — allied AIs capture sites their teammate holds — **done**

Root cause (not the scoring filter, which already excluded allied owners): the AI's objective is *sticky*
(`p.target`). When the human teammate captured the site the AI was walking to (or had been capturing together with it:
allied claimants share progress), the AI kept the objective: `secureSite` braced its squads inside the zone and, because
they were "holding, uncontested, not yet ours", refreshed `p.progressAt` every plan, so the bounded-operation timeout
never fired and the squads stood in the teammate's site for good. Sites the teammate was *in the middle of* capturing
were also picked as expansions, and pickets/raids read only `owner`.

Changes:
- `actionAIOps.js`: new `allyClaim(game, civ, siteId)` reads the **live** site (team vision and ownership are shared, so
  this is not cheating): true when an ally owns it, or an ally is the current claimant with progress. Used by pickets
  (no new picket, existing pickets released), raid captures (not chosen, an active one dropped).
- `actionAI.js`: the expansion candidates exclude `allyClaim` sites; a sticky objective that becomes ally-claimed is
  dropped at the next plan (`supportAllySite`): if enemy ground forces are within 7 of it, the committed troops (or the
  nearest, up to 16, ~1.4× the threat) guard it for 45 s (`p.guard`, which `troopsFor` now respects); the site is avoided
  as an objective for 2 minutes either way. The note log says why ("held by an ally" / "Helping an ally hold …").
- `troopsFor` now also gets `game` in the final expansion draft (it was missing, so `keepCapture` and the guard
  exclusion did not apply there).

Test (written, not run): `test/ai-ally-sites-2026-12-18.test.js` — a 2v2 (human + AI vs 2 AI) where the human holds the
two nearest ruins (the AI had them in intel as free: the stale-belief case) and is capturing a third; over 6 minutes the
allied AI never targets, pickets or raids them. Second case: the human takes the AI's current expansion target; the AI
drops it within 12 s and does not pick it again.

Verify: `node --test test/ai-ally-sites-2026-12-18.test.js`; in Play Mode, a 2v2 with an AI teammate: capture the ruin
nearest the AI's base early and watch that its squads turn away (the AI notes appear in the spectator inspector).

## R9 + R20 — one Adaptive difficulty that plays like a fun human — **done** (untested, per the lane rules)

**Difficulty collapse.** `constants.js`: `DIFFICULTY` has one entry, `adaptive`. The old levels' skills live on as
`SKILL_TIERS[0..4]` (the points of the band). `aiLevel(civ)` is the AI's current level (a float on the band,
`civ.aiPlan.adapt.level`, default `ADAPTIVE.start` 1.5), `aiTier(civ)` the nearest old key (`normal`/`hard`/`expert`, used
to index per-tier tables: task-force `PROFILES`, `AI_WORKS` rows, combat `FOCUS`), and `aiProfile(civ).skill` is
interpolated between the two tiers around the level (cached per 0.01 level, no allocation per call). No economic bonuses
at any level (`fairPlay`/Brutal advantages are gone; legacy saves keep their multipliers). Every old difficulty value maps
to `adaptive`: `game.js makeCiv`, `matches.js` (lobby `addAi`, `aiDifficulty`, New Skirmish `rivals`, closed seats; the old
keys are still *accepted* so old clients and saved setups do not error). Every `civ.difficulty === 'easy'/'brutal'`
branch in the action AI became either the band (plan interval 2.9 s → 1.9 s, evacuation threshold 30 % → 38 %) or the
ease-off (below); the Relaxed-only handicaps (slow settling, 1-item queues, 50 s breather) and Brutal-only extras
(economy-first upgrades, surplus fill) are retired.

**Client (Unity).** `MainMenu.cs`: the "Every AI" difficulty segment and its help line are replaced by one help line
(`AdaptiveHelp`); the per-AI difficulty chip is gone from the New Skirmish / Watch AI rows and from the lobby host's seat
row (the non-host chip reads "Adaptive · personality"); the personality chip stays. Defaults: `CampaignOptions` /
`AiSeatOption.Difficulty = "adaptive"`, the tutorial and the lobby preview send `adaptive`. `blightDifficulty` is untouched
(MainMenu.Blight.cs). `MainMenu.Rules.cs` had no AI difficulty picker (it lives in MainMenu.cs).

**The Adaptive layer** (new `server/sim/actionAIAdaptive.js`, called at the top of every plan):
- *Rubber band.* Every 20 s: power = army value at health + 3 minutes of income + 300 per base tier; ratio = own side's
  power ÷ the strongest hostile side's (team totals: a 4v4 compares teams, an FFA the strongest rival). Behind (ratio < 0.88)
  the level climbs toward Expert (3), ahead (> 1.12) it eases toward Standard (1), at most 0.12 per step.
- *Ease-off* (`adapt.ease`, 0..1 from ratio 1.3 to 2.0, fading out between minutes 35 and 45): longer breathers (+80 %),
  bigger pushes (+30 %), some surplus kept unspent and 1-item queues at ≥ 0.6. A lead is pressed over several pushes.
- *Beats*: `build → probe → push → consolidate | breather → build`. Probe (`runProbe`): 3–5 fast units attack-move to
  ~7 short of the nearest enemy base for ≤ 70 s, back when half-dead. Push: new attacks (`canAssault`, `closing`) only in
  this beat (after 45 min the beats never hold an attack back). Telegraphed: `actionAIOps.prepare` runs an artillery
  preparation before the task forces step off (guns drive into range and shell the HQ and known defences for the style's
  16–32 s; the objective's owner gets "Enemy artillery is ranging on X: expect an attack"). A push that took its objective
  → consolidate (free troops gather on the captured ground facing the enemy, `actionAIWorks.digConsolidation` digs a line
  and puts a bunker / AT emplacement behind it) → breather; a beaten or stalled push → breather × 1.2.
- *Per-match style* (deterministic from the seed and seat, weighted by personality): combined arms / raider / turtler.
  Opening 500–690 s, push size 0.85–1.2 × army floor, probes, breathers, works budget ×0.8–1.45, composition tilt (armour
  vs guns, in `compositionPick`, which also fixes the personality tilt that never applied: it read `.aggression` off a
  string), task-force raiders (style.raid shifts the tier's raid level).
- Holds a front (existing works + consolidation), retreats damaged units (now at every level), counters what it sees
  (existing counter rules, strength from the band's `skill.counter`).
- Diagnostics: `p.adapt` (level, style, beat, ratio, ease, pushes, won/lost, a beat log) rides in the spectator's
  `actionPlan`; `adaptReport(civ)` gives a summary.

Merge notes: `actionCombat.js` (1 import + the FOCUS line), `game.js` (default key; `siegeShield` in `CIV_LATE`),
`constants.js` (the difficulty block only), `matches.js`, `MainMenu.cs`, `GameActions.cs`. `actionAIUpgrades.js` (upgrades
lane) still has `civ.difficulty === 'brutal' || 'expert'` for `eager`: it is now always false; the upgrades lane may want
`aiTier(civ) === 'expert'` instead. Tests that compare difficulties (`--mix=easy,normal,hard` in
`tools/action-balance.mjs`, any test asserting Relaxed vs Standard separation, `ai-fair-scheduling` expecting 2 s plans for
brutal) will need their expectations updated: every seat is now Adaptive.

Verify: `node --test test/ai2.test.js test/ai-operations-2026-11-18.test.js test/ai-works-2026-11-18.test.js test/lobby-controls.test.js
test/match-lobby.test.js` (expect the difficulty-specific assertions to need updating); Play Mode: New Skirmish shows no
difficulty picker; in a 1v1 watch the AI's notes (spectator inspector): "Probing the enemy lines", "Artillery preparation
on …", "Barrage lifting", "Consolidating the new front", "Taking a breather"; as the defender you get the artillery warning.

## R10 — 4v4 matches no longer snowball inside 15 minutes — **done** (unmeasured: the lead runs the sims)

Why they ended in 15 minutes: the first push came at minute 4–5 (`opening` 240–300 s), "closing" (a Final Assault on
the weakest base) unlocked at minute 12 with superiority and at minute 16 with any 30-strong army, strategic missiles from
minute 17–22, and nothing slowed a side that got ahead: its lead bought a bigger army, the beaten side fell base by base.

Anti-snowball, in layers:
- **Adaptive band** (R9): the side behind plays better (Expert planning), the side ahead plays plainer (Standard) and
  *eases off* (longer breathers, bigger pushes, keeps some surplus unspent) until minute 35, fading out by 45.
- **Slower tempo**: first push at the style's opening, 8–11.5 min (probes from ~6 min); the closing bars move ~13 minutes
  later (superiority from 25 min, a 30-strong army from 30, parity from 35, any 16-strong army from 40) and only in the push
  beat; strategic missiles from minute 26–30 (`PROFILES.nukeAfter` 1560–1800 s).
- **Defender's advantage that scales with the attacker's lead** (`updateStanding`, every 10 s, for every civ incl. humans,
  while any AI plays): `civ.siegeShield` = 1 while the strongest hostile side is within 1.2× of its own side's power,
  falling linearly to 0.62 at 2.4×. Structures of that civ take ×shield damage (`actionCombat.damageActionTarget`), and
  while it was attacked in the last 60 s its field defences cost ×shield (`actionBases.fieldCost`). New civ field
  `siegeShield` is in `CIV_LATE`.
- **Team play**: shared fronts (an enemy base an allied AI is already attacking ranks 8 further, so teammates spread
  their pushes; when closing in, −6 so they join the final blow) and **relief** (`relieveAllies`: a teammate's base,
  human or AI, within 45 of the AI's main base, with ≥ 3 attackers stronger than 1/1.2 of the defenders there, gets a
  relief force: up to 40 % of the army, operation troops last, held 60 s on `p.guard`; a human teammate is told).

Measurement (not run, per the lane rules). `tools/action-balance.mjs` now defaults to Adaptive, records each seat's
level/style/beat/ease/shield/pushes per sample, and prints the match-length distribution and the Adaptive summary:

    node tools/action-balance.mjs iron_front,compass_rose 1,2,3,4,5,6,7,8,9,10 60 --teams=0,0,0,0,1,1,1,1 --out=4v4-adaptive.json

(20 4v4 matches, 60-minute cap; target: median 30–45 min, "over by 15 min: 0/20"). If the median comes out above 45,
lower `ADAPT.fade` (the ease's fade-out) and the closing bars first; if below 30, raise `SHIELD.min`'s effect (lower it
to ~0.5) or the styles' openings.

Merge notes: `actionCombat.js` (2 lines after `structureArmour`), `actionBases.js` (`fieldCost` only). Interaction
with the nuke lane (R26/R45): nukes still hit structures through `damageActionTarget`, so the siege shield also softens
a nuke on a far-behind side's base; R26's "two missiles wipe a base" test should run with no AI (no shield) or account
for it.

Verify: the command above; in Play Mode (2v2 with an AI ally) let the enemy attack your base and watch
"Allied forces are moving to relieve …"; spectating an AI 4v4, the losing side's HQs hold noticeably longer.

## R55 (H4) — the AI builds and uses an air arm — **done** (untested, per the lane rules)

Before: airfields built to a count cap (18 % of the units), the aircraft joined the ground operations (moved with the
assault, ROLE_ORDER 4) and only used their abilities opportunistically (`tacticalSupport`: helicopter strike on the
first vehicle within 12, Warthog gun run on uncovered ground forces).

Now (`server/sim/actionAIAir.js`, new):
- **Budget** (`airPick`, replaces `actionAI.airChoice`): air is bought to 16 % of the army's *value* at Tier II, 18 % at
  Tier III (at least 2 airframes once the army is 10 strong; ×0.6 while the enemy fields 4+ AA vehicles). Airfield mix
  helicopters 2 : Warthogs 1.5 : bombers 1 (Tier III), plus one recon drone from 20 units; the advanced lab adds one-way
  drones and strike swarms from Tier III (up to 8 drone-weights) inside the same budget.
- **Doctrine** (`airWing`, every plan; aircraft no longer enter the ground operations: `poolOf` and `troopsFor` skip
  them, `tacticalSupport` leaves them alone except the recon drone's scan). A "front" is the AI's base under attack,
  else its objective (0.9 of the way; 0.6 while Preparing), else 45 % of the way to the nearest enemy base.
  - Warthogs patrol the front (radius 4, 5 when defending) and attack an armour vehicle that reaches it.
  - Helicopters hunt armour within 13 of the front (or themselves) that no observed AA vehicle covers (4.5), two per
    target at most; else patrol the front.
  - Bombers attack the known static defence nearest the front (within 16; a visible one with Attack, an unseen one
    with a Strike on its last known position), else strike a massed force (4+ within 1.5).
  - One-way drones and strike swarms gather and launch together (weight 3, a swarm counts 2; any when defending) at the
    densest armour/troop cluster near the front.
  - Recon drones scout the objective, else the least recently checked enemy base (40 s re-tasks).
  - Below 32 % HP, or out of passes (`AIR_RUNS`), an aircraft returns to base; it repairs, refuels/rearms and the
    server relaunches it, then it is re-tasked. Tasks persist in `p.airTask` (saved; plain numbers).
- **AA**: one AA vehicle per two enemy aircraft seen recently (as before), plus one per further base against 4+
  aircraft, up to 8 (was 6).

**Air-lane adapter** (`send` in actionAIAir.js): the air lane's R14 orders are used when present, detected at load time
(`AIR_MISSIONS.includes('attack')`, `AIR_RUNS`, read through a namespace import so a missing export is not an error).
On `feature/unity-client` alone it falls back on `airMission` 'strike' (one pass, then home) for attacks, and the
patrol radius is ignored (one-point station patrol). **Nothing to switch over at merge**; after merging fb/air, the
Attack/area-Patrol/rearm paths are live. If fb/air renames `AIR_RUNS` or the 'attack' mission, update `LANE`/`RUNS`.

Files: `actionAIAir.js` (new), `actionAI.js` (buildArmy pick + AA count, tacticalSupport, troopsFor, the call),
`actionAIOps.js` (poolOf), `test/action-wave2.test.js` (airChoice test rewritten for airPick).
Merge: `actionAIOps.poolOf` is touched by R10/R20 here only. No shared-file edits.

Verify: `node --test test/action-wave2.test.js`; AI-vs-AI at Tier II+: aircraft ~1/6 of the AI's army value
(`tools/action-balance.mjs` unit counts), Warthogs circling the front, helicopters on tanks, bombers on bunkers/turrets,
drones arriving in a swarm, damaged aircraft going home. Against a human with air, the AI fields AA vehicles.

## Verification pass (2026-12-19)

- Code fix (R26 interaction, `actionAIOps.js`): with the strike radius at 9 the operation's rallies (5.5-8.5 from the
  objective) lie inside the blast. Only the assault phase kept troops clear; a force still mustering marched onto its
  rally, `pickStrike` kept returning the strike with `clear` set and the missile was never launched. The muster phase
  now uses the same `keepClear` step (hold point outside the blast along the force's axis).
- Tests rewritten to the new design (R9 one Adaptive AI, R10 nukes from minute 26-30): lobby-controls, observe-setup,
  overhaul (AI difficulty), telemetry-fixes (plans per seat), ai-works (scaling by adaptive level; axis check accepts
  any nearby base, not only the nearest), ai-operations (stalemate scenario starts at minute 31).

## R10 tuning pass (2026-12-19, verification)

4v4 duration check (`node tools/action-balance.mjs iron_front,compass_rose 1,...,10 75 --teams=0,0,0,0,1,1,1,1 --workers=3`),
merged with feature/unity-client incl. the AA damage change (7b65ea8):

| | median | quartiles | shortest | over by 15 min | unfinished at 75 |
|---|---|---|---|---|---|
| before (4v4-run1) | 57.9 | 49.0-63.3 | 35.5 | 0/20 | 2 |
| after | 55.8 (Iron Front 56.4, Compass Rose 51.9) | 47.8-57.1 | 39.5 | 0/20 | 3 |

**The 30-45 target is not reached.** Seven Iron-Front-only iterations (10 seeds each) landed at medians 50.6-65.5; the
spread between seeds (40-75 min) is larger than any constant's effect. What the probes showed: in late 4v4s every AI is
in a Final Assault, but the forces are 70-200 map units from their objectives (the base-to-base distances on these
maps), fight the enemy's armies in the field on the way (which refreshes the operation's progress, so it never times
out) and rarely reach a headquarters: no HQ damage at all for minutes at a time with all eight AIs "assaulting". Earlier
closing bars, earlier fades and earlier openings did not shorten matches (earlier openings: median 65.7, 4 unfinished).
The remaining levers are outside the AI tempo constants (map distances, HQ durability, production rates), or a
redesign of how operations handle a field battle en route.

Changed (commit "verify: R10 4v4 tempo ..."):
- Rubber band (`ADAPT.span`): the level moves toward a target proportional to the power gap; it used to integrate, so a
  lasting 15 % gap pinned the trailing team at Expert and the leader at Standard (seen in every long match).
- Consolidate beat: a push that ended this plan no longer chains into the next attack in the same plan (it was 0 %;
  now held, ~1 % of samples: most wins come after `ADAPT.free`, where the beats no longer hold attacks).
- `ADAPT.fade` 2100-2700 → 1500-2100; `ADAPT.close` (new; were inline 1500/1800/2100/2400) → 1200/1500/1800/2100;
  `ADAPT.free` (new; was 2700) → 2100; `SHIELD.min` .62 → .72, and the shield fades out over `SHIELD.fade` 2100-2700.
- Allied AIs' committed troops count in a final assault's odds; closing in, an ally's target ranks 25 nearer (was 6).
  After `ADAPT.free` a Final Assault skips the artillery preparation.
- `PROFILES.nukeAfter` 1560-1800 → 1380-1500 (strategic programme from minute 23-25).
- Early snowballs: 0/20 over by minute 15 (shortest 39.5 min).

Weapons:
- **One-way drones** do hit (probe: 5 drones on stationary or moving squads/tanks: 144-399 damage, all spent). The "0
  kills" was the balance tool: the drone is deleted as it fires, so its blast was credited to "structure:?". Fixed in
  `tools/action-balance.mjs` (shooter types remembered by id). Real effect is still small: 105 built in 20 matches, 7
  kills, ~12-16 damage a drone, because the AI's swarm struck a fixed point (targets moved off it). AI swarms now use
  an Attack on the cluster's unit (tracked dive). Few are built (8 drone-weights cap, Tier III lab).
- **Bombers**: the airfield idled when its next airframe was a bomber (last in the facility order, the stock was always
  spent first; no helicopters were bought meanwhile either). It now buys first in that case: 1 → 10 built in 20 matches,
  49 kills, 12.3 kills per loss.
- **HIMARS (missile_battery)**: 12 built in 20 matches, 14 kills, none lost, ~160-250 damage each (mostly buildings).
  Rare by design of the mix: indirect fire is 10 % of the ground army, HIMARS weight .5 of 2.5 in that role, Tier III
  and only at the Advanced Lab (one per AI, shared with autonomous tanks and drones). Not changed.

Air after the AA change (20 matches): helicopters 174 built / 101 lost / 1121 kills (11.1 per loss, was 8.2);
Warthogs 75 / 31 / 133; bombers 10 / 4 / 49; strike swarms 26 / 6 / 51; one-way drones 105 / 23 / 7. Air's share of
all unit kills 5.2 % (5.6 % before): no air snowball. AA vehicles: 636 built (590 before), 532 lost, 448 kills: the AI
still answers air with AA.

Tests: ai-*.test.js, overhaul, telemetry-fixes-2026-11-19, action-wave2, rules-feedback-2026-12-18, action-air, air:
73/73 pass. `ai-ally-sites` needed a fix: the enemy took the human's site and the allied AI retook it (correct), which
the test counted as a violation; a held site is now banned only while the human holds it, and the test checks the AI
never takes a site from the human directly.

## R10 operation fix: late attacks march as one body (2026-12-19, user's choice)

Traced first (iron_front seed 4, minutes 30-45): a Final Assault on a base 200-240 away "launched" after its minute of
muster with the force strung from home to the enemy; the head arrived alone and died, reinforcements trickled behind, the
median member stayed 110-180 away and the bounded-operation timeout ended it ("Operation ended after bounded recovery",
6 of 7 late operation ends), then a new target and a new march.

- `actionAIOps.approachMarch` (APPROACH): while the body (nearest 70 % of a force) of a Final Assault, or any attack
  after `ADAPT.free`, is more than 24 from its objective, it advances in bounds of 14 toward it; members ahead wait,
  stragglers catch up, the waypoint only moves forward. A field fight on the way holds the operation's clock (up to
  150 s) and is not a stall; once the local enemy is beaten the bounds resume. A body beaten 1.85x falls back one bound
  and regroups; the planner's whole-army withdrawal (2.4x for a Final Assault) is unchanged. Progress = distance the body
  closes, then damage at the objective (engage). Early raids, probes and pushes are unchanged.
- `actionAI`: a late operation already far out (mean 40+ from home) is recalled home only by a siege or an attack worth
  80 % of the army (was 45 %).
- Same trace after the fix: no late operation ended by the timeout; ends were captures, an ally taking the objective,
  or home-defence recalls.

20-match confirmation, merged with feature/unity-client at 4052b81 (jet fighters, new rosters): median 56.1 (was 55.8),
quartiles 48.5-62.4 (47.8-57.1), shortest 40.3, 0/20 over by minute 15, 2 unfinished (3). Iron Front 52.7 (was 56.4),
all 10 finished; Compass Rose 61.5 (was 51.9), 2 unfinished. Still above the 30-45 target; the roster change lands in the
same run, so the two effects cannot be separated. Air: helicopters 140 built / 105 lost / 590 kills, jet fighters 119 /
40 / 85, Warthogs 37 / 25 / 56, bombers 7 / 0 / 25, one-way drones 885 / 382 / 59, AA vehicles 607 / 465 / 598; air is
3.0 % of unit kills.

Tests: AI set 73/73; full server suite (test/*.test.js) 685 pass, 0 fail.

## Release notes (suggested, ≤ 260 chars each)

### AI
- Late in a match the AI's big attacks march as one army instead of a stream of stragglers: they fight through what they meet on the way and carry on to the target rather than giving up and starting over.
- AI drone swarms now chase the vehicle or squad they are sent at instead of diving onto where it stood, and AI air forces finally field bombers against your bunkers and turrets.
- The AI now fights with an air force: Warthogs patrol its front, helicopters hunt your armour, bombers go after your bunkers and turrets, drones arrive in swarms, and damaged aircraft fly home to repair. It brings anti-air when you fly.
- AI teams play as teams: allied AIs spread their attacks over different fronts and send relief forces to a teammate (you included) whose base is under heavy attack.
- Team matches no longer snowball: the first big pushes come after minute 8, and a side that falls far behind gets tougher structures and cheaper defences while under attack.
- One AI difficulty: Adaptive. It plays like a human opponent: builds up, probes your lines, shells you before a combined-arms push, digs in on ground it takes and catches its breath. It adapts to how the match is going.
- AI rivals now warn you when their artillery starts ranging on a base: an attack is coming. Each AI also picks a style per match: combined arms, raider or turtler.
- Fixed: an AI that had readied a strategic missile could hold it forever while its own troops gathered at the target.
- Allied AIs no longer send troops to capture sites you (or another ally) already hold or are capturing. If enemies threaten your site, the AI troops heading there help you hold it instead.
