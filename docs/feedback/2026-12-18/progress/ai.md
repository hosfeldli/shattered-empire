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

## Release notes (suggested, ≤ 260 chars each)

### AI
- AI teams play as teams: allied AIs spread their attacks over different fronts and send relief forces to a teammate (you included) whose base is under heavy attack.
- Team matches no longer snowball: the first big pushes come after minute 8, and a side that falls far behind gets tougher structures and cheaper defences while under attack.
- One AI difficulty: Adaptive. It plays like a human opponent: builds up, probes your lines, shells you before a combined-arms push, digs in on ground it takes and catches its breath. It adapts to how the match is going.
- AI rivals now warn you when their artillery starts ranging on a base: an attack is coming. Each AI also picks a style per match: combined arms, raider or turtler.
- Allied AIs no longer send troops to capture sites you (or another ally) already hold or are capturing. If enemies threaten your site, the AI troops heading there help you hold it instead.
