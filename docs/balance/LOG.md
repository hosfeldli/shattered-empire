# Combat log (combat agent: combat feel, micro behaviour, balance, AI)

Technical log, newest last. Player-facing changes also go to docs/releases/0.8.0/notes.json.

## 2026-12-12 — Round 1 scaffold (combat lead)
- New `server/sim/behaviour.js`: posture enum, wire bits (unit flags bits 17-19 posture, 20-21 suppression level), time-sliced
  `behaviourStep` (each ground unit thinks every 5 ticks). Stubs `infantryBehaviour.js`, `vehicleBehaviour.js`.
- Hooks in `actionCombat.js`: `behaviourStep` at the start of `actionCombat`; `postureDefence` / `armourFacing` multipliers in
  `damageActionTarget`; `onBlastNear` for squads in or near a blast in `resolveProjectiles`; `faceTarget` replaces the hull snap
  for halted vehicles about to fire.
- `actionGame.unitRecord` (server-owned, short claim): `| behaviourBits(u, time)` on the flags field.
- Requests filed: server (ratify wire bits, `u.paceMul` / `u.reverse` in unitMotion, `NOT_AIR` undefined in nearestHostile),
  client-perf (decode), art (animation states, death variants), world (armour-result and death-variant effects), ui (state readout).

## 2026-12-12 — Round 1 (inline after the subagent stop)
- Subagents were stopped by a usage limit before writing anything; their files were unchanged (verified with git diff).
  New rule: no subagents; the combat lead works inline.
- Armour facing (`server/sim/armour.js` tables + `vehicleBehaviour.armourFacing`): per-vehicle front/side/rear/top armour,
  weapon `pen` (weapons.js), obliquity in the front arc, penetration chance by margin, bounce .35, facing multipliers
  .9/1.15/1.45/1.2, hull-down front ×.65 +3 armour. `hit.ar` event field; bounces emitted even under 6 damage.
- Turret traverse and hull angling (`faceTarget`, returns false until laid → actionCombat skips the shot); hull-down search
  and reverse flag (`vehicleThink`).
- Infantry postures, bounding overwatch, breaking/rallying, dive and scatter (`infantryBehaviour.js`), u.paceMul for
  unitMotion (server request pending).
- actionCombat: `coverAt` export; map feature cover (removed 2026-12-13 with the cover features), ruins rubble cover (.30), directional structure cover (.30);
  allocation-free density count in seekCover; death variants `kill.dv` and wreck burn time.
- actionUpgrades.killCap: a tank HE round kills at most 45% of the men standing (was 6 flat).
- Data (actionDefinitions ACTION_BALANCE): anti_armor atk 22, helicopter atk 28, autonomous_tank range 4.3 / hp 700 / atk 85.
- tools/balance-catalog.mjs: static catalog generator; docs/balance/CATALOG.md and DESIGN.md written.
- AI (actionAI.js): skill-scaled counters (AT/field gun/IFV vs armour, tanks/carriers vs infantry swarms, artillery vs
  defences); Blight civ excluded from rivals; fortify in horde prep/breather. docs/balance/AI.md.
- Carrier (mech_infantry) 165/50, speed ×1.15, upgrade tiers re-priced.
- tools/combat-sim.mjs: equal-value duel harness (behaviour and event counters).
- Blight AI (actionAI.blightStep), `armour` on unit definitions (armour.js), PROTOCOL.md §6 hull-down decode + hit.ar / kill.dv.

## 2026-12-12 — Round 2 (new combat lead; sims and tests allowed)
Checkpoint: garrison suite crashed, AT lost to tanks 0/3 even on the flank, field guns 0/3, 20 test failures, Blight AI
burned no hives. Tools: `tools/combat-sim.mjs` gained `--diag` (damage / hits / armour results per shooter→target pair,
shots, alive and targeting seconds), `--gap` (start distance, default 5 so range matters; was a fixed 3.2), a `hold`
layout (side A receives the attack) and a flank layout that starts just inside the flanker's range.

Bugs found and fixed (regressions, not balance):
- `actionGarrison.unindex` read `index.cells`, which the server's Scale Phase 2 `MoverIndex` no longer has → every
  garrison entry threw (#269–#278). It now reads the flat grid / `far` map.
- Every blast (tank HE has `def.blast`) was resolved with `indirect = true`, so tank rounds struck the 5-thick ROOF of the
  tank they hit and blast cover rules applied to direct fire. Now `indirect = w.arc`.
- A tank's HE kill floor applied to every squad in the blast, not just the aimed one: one round took 2 men from each of
  3–4 AT teams .45 apart. Now the floor is for the aimed squad; others are caught by the blast edge (`radius - range`
  feeds killCap), and vehicles/guns the round was not aimed at take fragments only (×.25).
- Projectiles aimed where the target stood: AT rounds flew behind charging tanks. Direct-fire, unguided projectiles now
  lead a moving ground target by velocity × flight.
- Blast smoke screened the hit unit's own hex (.36 per blast, ≥.55 hides): the more a target was hit, the less its
  attackers saw it, while it kept firing out. Direct-fire blasts now leave .18 for 7 s, and a direct-fire shooter in thick
  smoke cannot engage outside its hex (air targets exempt).
- Hull-down search could move a tank 1.2 closer to the threat (brought it into coax range, #566). Now ≤ .25 closer.
- A 5-man AT team broke (RETREAT, no fire) after any 2 losses under suppression; sudden-loss break now needs ≥ 3 men.
New behaviour: `vehicleBehaviour.seekShooter` (vehicles and squads): idle, not braced / hold fire, hit by direct fire
from a shooter it cannot see within 2.5 s → moves up to 1.2 toward the fire to find a line of sight (once per 6 s).

Balance (ACTION_BALANCE / SQUAD_HP_PER_MAN / PEN):
| Item | Before | After | Why |
|---|---|---|---|
| atgun pen | 19 | 22 | angled glacis at 25–50° is 16.6–22.5 effective; most AT rounds bounced |
| anti_armor atk / range / HP per man | 22 / 3.25 / 22 | 23 / 3.35 / 26 | lost to MBTs at equal value; 3.35 keeps the turret (3.4) outranging infantry |
| AT team fire | men/5 | full while ≥ 3 men (`TEAM_WEAPON`) | launchers stay manned |
| tank HE kill floor | ceil(45%) of men standing | round(40%), aimed squad only | AT team 2 of 5, rifles 5 of 12 |
| field_gun atk / hp / lowProfile | 27 / 130 / – | 33 / 170 / .5 when set up | lost 3/3 to tanks |
| autonomous_tank | round 1: 4.3 / 700 / 85 | reverted to 4.95 / 760 / 100 | round 1 tuned it under the roof-armour bug; cut unit lost 0/3 to 2 MBTs |
| rifle_squad atk | 9 | 10 | lost to militia at equal value |
| special_forces | 24 atk, 26/man, 140/45 | 28 atk, 32/man, 125/40, marksmen | lost 3/3 to rifles at equal value |
| exo_infantry (IFV) | atk 15, ATGM 10 s | atk 13, ATGM 6.5 s | lost to carriers; AI log 2.2× value |
| mech_infantry | atk 17, hp 190 | atk 15, hp 170 | AI log 1.85× value |

Tests updated as intended balance (comments in the tests): #8 (rifles bounce off armour), #98/#96/#97 (IFV numbers,
missile by facing), #100 (infantry numbers), #565 (HE floor 40%). Fixed by code: garrison suite, #561–#563 (autonomous
revert), #566 (hull-down), AA flak test (smoke exemption for air targets).

AI: blightStep rewritten (hold the base in co-op waves, hive strike groups from public hive positions, strike group
excluded from operations), tier II before expansion and expansions within 18 in co-op Blight modes, Tier II horde
composition (SP guns, carriers/tanks), vehicle works saves for a tank instead of buying the cheaper hull.

## 2026-12-13 — Prone motion and blast reactions (prone-fix agent, user reports)
User: "prone movement ... they are just sliding around at full speed" and "whenever an explosion goes off everyone just
lays down". Code: `server/sim/infantryBehaviour.js`, `actionOrders.unitMotion` (claimed), client
`UnitRenderer.Posture.cs`. Test: `test/prone-motion-2026-12-13.test.js`.
- **Sliding (cause):** a posture's hold (PRONE 1.5 s halted, 2.5 s after a dive) blocked the switch to STAND/RUSH when a
  move order came, so the squad lay PRONE with `paceMul` undefined (full pace); a dive or prone set between two thinks
  (0.5 s) likewise ran at full pace; and the braking limit scales with the new pace, so a squad dropping to a crawl slid on
  for ~1-3 s. Fix: a moving, unpinned prone/diving squad rises (RUSH, pace .2 for one think, then normal); pinned forces
  PRONE + crawl; unitMotion caps posture 2 at crawl and 5 at .1 and clamps speed at once. Crawl pace .35 → .25.
- **Everyone lying down (cause):** every squad within blast radius + .57 of any impact dove (artillery .92 → 1.5 map units,
  several squads per shell), then lay PRONE 2.5 s; a halted squad "shelled" in the last 6 s also went PRONE. Fix: dive only
  when the squad centre is within radius × .45 + .12 (artillery .53, tank HE .33); after a dive a halted squad is PRONE only
  if suppressed (else COVER); shelled-prone needs ≥ 2 blasts in 8 s. Squads further off are still suppressed (+10).
- **Balance:** PRONE/DIVE blast damage ×.55 now applies to fewer squads after a single stray round. Under a real barrage
  the near-miss suppression (+10 a round, +22-34 on hits) reaches 40 within 2-3 rounds and the second round meets the
  shelled-prone rule, so sustained artillery still finds squads down; only the first round of a barrage on a distant squad
  is slightly deadlier. No numbers changed; watch mortar/howitzer value vs infantry in the next balance sim.

## 2026-12-13 — Strategic missile: decisive, telegraphed, counterable (nuke agent; NUKE.md)
User: don't forget the nuclear missile's visuals and balance; a fun late-game decisive tool, not an instant win.
Code: actionDefinitions `MISSILE_PROJECT` / `nukeFlight`; actionCombat `launchStrategic`, `strategicWarned`,
`strategicDodge`, `decideStrategic`, `falloutStep`, hardening in `strategicBlast`; actionGame snapshot `ms` (warn list,
total flight, radius, owner, launch point) and `fz`, sandbox scenario `nuke`; actionAIOps impact timing.
- Charge 52 → 120 s. Flight 5 + .09 d (6–10 s) → 14 + .2 d (17–26 s). Global launch notice; the warned see the target.
- Interception decided at 60 % of the flight (was at launch); interceptors moved in during the warning count.
- Structures .82 (was 1.05: everything in the core erased), hardened fortified ×.7, HQ .72 (was .9: left on 10 %, now 28 %).
- Fallout zone 60 s / 4.2 / 1.2 % max HP per second (new). AI troops scatter from inbound strikes (new).
- Probe: a full-health base keeps its HQ on 28 % and its facilities on 18 %, and a second warhead finishes it; a clumped army
  dies, the same army scattering on the warning keeps 75 % of its HP; interception with 1 / 2 / 4 air defence vehicles is
  6 / 8 / 14 of 20.
- Tests: nukes-2026-11-19 (direct-hit expectations updated; warning, late interceptors, fallout, hardening and AI dodge
  added); action-w3-squads-world missile defence (decided in flight, not at launch).

## 2026-12-13 — Round 3: balance and AI pass (partial, shipped in 0.8.0)
Sims: `D:/Projects/se_scratch/balance3/` (combat-before.log, ab-*-before.log, blight-before.log, ab-normal-r2*.log, ab-mix-*.log).
- **Data:** anti_armor atk 23 → 25 (combat-sim AT vs tank front 0/3 → 3/2/1 over 6 seeds after the posture changes; flank
  6/0); exo_infantry atk 13 → 14 (IFV vs carrier 1/2 → 5/1); armored_car 125/30 → 110/25, upgrade tiers re-priced (traded
  at 0.56× in AI play). Tests updated: action-units-defenses-2026-11-18 (IFV and AT numbers, commented).
- **Stalemates:** a launched task force sent members that had reached the objective back to their rally (a plain move on a
  flank's leg), so a Compass Rose Final Assault stood beside the enemy HQ for 8 minutes without firing. Fixed in
  actionAIOps.march; siege attack orders every 8 s (was 13). Closing escalates with time (minute 19 at parity, minute 23
  with any 16-strong army); Standard+ ranks weakly held objectives first. 35-min runs, 6 large maps × 2 seeds: 7/12 decided,
  the rest down to 2–4 survivors (at 25 min: 3/8, baseline 4/8; eliminations up).
- **AI tactics (new actionAITactics.js):** AT squads flank tanks (Standard+; IFVs and tanks too at Hard+); armour and mortars
  support pinned or broken squads; mortars and SP guns step back when enemies close; damaged vehicles pull back (Hard+);
  broken squads are never re-ordered; `battleForce` (armour and posture aware) replaces attack × health in the withdraw,
  regroup and raid checks; AI focus fire in actionCombat.acquire (Standard .25 … Brutal .8; humans and the Blight 0).
- **AI other:** reinforcements go in groups of 3+ (4 on Relaxed) or after 30 s; militia never join assaults; no armoured
  cars against AT-heavy enemies; lost scouts replaced after 2 min; Hard+ counter-attacks after repelling an attack and
  evacuates wounded at 38 %; Relaxed opens at 7 min, never all-ins early and rests 50 s after a beaten attack; savings for
  an unsettled HQ and the next tier hold unless the army is badly short; a lone scout no longer recalls the whole army.
- **Results (normal, 8 maps, 25 min, value killed / lost):** mortar 0.37 → 0.40–0.65, militia 0.27 → 0.24, armoured car
  0.56 (unchanged before the price cut), IFV 1.18 → 0.90–1.08, tank 2.8, AT 2.0–2.2. Blight-sim Veteran (baseline only):
  overrun at waves 11–12, 7–8 hives burned.
- **Open (next update):** Relaxed beats Standard ~15–4 in 2-player mixed matches (`--mix=easy,normal`, same personality per
  match); Hard vs Standard about even. Single-feature ablations (works, evacuation, tactics, counters, opening, profiles,
  focus) do not explain it; Relaxed settles its second HQ and reaches Tier II earlier. Not done: combat once per 2-tick step,
  ruin footprints in navigation (ruins have no server footprint), post-change blight-sim, docs AI.md / DESIGN.md.

## 2026-12-13 — 0.8.1: difficulty separation, no Decisive Domination, AI trench networks
Logs: `D:/Projects/se_scratch/balance3/` (ab-mix-*-final1.log, ab-normal-after-35.log, combat-after.log, blight-after.log).
- **Difficulty separation.** 2-player maps (twin_rivers, mirefen_gap, fortress_pass, serpentine) × seeds 1–6, 30 min,
  `--mix`, the same personality on both seats. Before: Relaxed beat Standard 14–0 … 20–4. Bisected with temporary
  switches: no single Standard-only feature explains it (works, evacuation, tactics, counters, profiles, focus, defence
  radius, plan cadence: each a little); with all of Standard switched to Relaxed's values the pairing was even (13–10).
  Relaxed's quick second headquarters (minute 3–4) was the one clear edge. Changes: Relaxed settles its first new base from
  minute 6, then one every 5 minutes; one item queued per facility; keeps 160 materials / 50 energy unspent; opens at
  minute 7 and never all-ins before closing. Hard's planned works budget is Standard's (share .075 → .055, wallet 560 → 440,
  start 240 → 300 s; Hard 7–8 → 10–8 against Standard in that test). Also for every level: `advance` no longer re-orders
  members in a firefight; scouts and unarmed vehicles are not "armour" for the counter rule; contested settlements are
  taken with most of the army (Standard+); one picket before minute 10. Tried and dropped: a Standard expansion tempo
  (it lost to Relaxed again), eager economy upgrades for Hard (Hard 5–10), a slower Hard plan cadence (no change).
  | Pairing (24 seats each) | Wins | Seats alive at 30 min | Army value @12 |
  |---|---|---|---|
  | Relaxed v Standard (before) | 4 v 20 … 0 v 14 | – | ~4,000 v ~2,900 |
  | Relaxed v Standard | 5 v 11 | 13 v 19 | 2,891 v 3,510 |
  | Hard v Standard | 7 v 8 | 16 v 17 | 3,815 v 3,522 |
  | Hard v Relaxed | 7 v 6 | 18 v 17 | 3,608 v 2,955 |
  Relaxed is now below Standard. Hard is not clearly above Standard in AI-vs-AI mirror matches: its edge is in battle
  tactics a human meets (flanks, focus fire, pull-backs, counter-attacks), which the mirror largely cancels. Open.
- **Decisive Domination removed (user).** Server: `actionGame.dominanceStep`, DOMINANCE, the econ `dominance` field and
  its save field. Client: the countdown branch of Hud.Shell `UpdateDominance` (the banner stays for strategic strikes),
  the end-card line, the Field Guide sentence. Tests: action-wave2 (now checks superiority alone does not end a match),
  review-s (save test removed). Closing in, a rival's last base ranks 14 nearer and each further base 8 further.
  Normal, 35 min, 8 maps × 2 seeds: 1v1 and 3-player maps mostly end (Fortress Pass 2/2, Ring of Fire 2/2, Crossroads
  1/2, Three Crowns 1/2 after the last-base rule); 6–8 player maps (Compass Rose, Iron Front, Six Realms, Twin Continents)
  are down to 2–4 survivors but not finished at 35 min.
- **AI trench networks (user):** zig-zag fire lines, communication trenches back to strongpoints, infantry sent into
  finished trenches (AI.md "Round 3"). Bug: `trenchNear` measured trench entries' x / z (undefined): every line counted as
  clear ground. Field works at the end of a 35-min match: 17–60 per map (was 7–20); armies were no smaller.
- **Combat-sim (3 seeds) after:** AT vs tank front 2/1, flank 3/0; IFV vs carrier 2/1; tank vs AT 2/1 (B expected: about
  even head-on, by design now); everything else as in round 2.
- **Blight-sim Veteran after** (seed 3): survival and holdout reach the 30-minute limit at wave 12 (baseline: overrun at
  12), purge overrun at wave 9 (baseline 11; seed 4 won at wave 5, seed 5 overrun at 8). Survival seed 4: overrun at 10.
- **Not done:** ruin footprints (ruins are `game.ruins` entries with no obstacle, mutated in a dozen places across hex and
  action modules: not a contained change; trucks still drive through drawn ruins); combat once per 2-tick step (fire
  slots are `(tickN + id) % 3` per tick and projectiles resolve per tick, so halving the passes changes who fires when:
  not safe without a redesign).

## 2026-12-14 — 0.9.0: trench protection (fieldcraft)

User: "give trenches better protection"; trench cover was weak, especially against artillery. Before, a squad in a
finished trench had .43 cover from the front, .27 from behind and .21 against any arcing blast, and every heavy shell
took 13 of a section's 100 hp (four mortar teams levelled a line in seconds, after which the squads were in the open).

- **Now (`TRENCH` in `actionCombat.js`):** small arms and machine guns .66 front / .32 behind; heavy direct fire (tank HE,
  field guns, autocannon, rockets) .48 / .26; arcing blasts (mortar, howitzer, bombs) .68 unless the shell drops straight
  into the bay (a direct hit: 15 % per shell and squad, bombs 22 %, deterministic hash, no rng draw), then .10; grenades
  .12, flame .04 (any weapon key starting `flame` or with `flame: true`), strategic warhead .21 as before. Suppression on
  a squad holding a trench is halved (not from grenades or flame), and a shelled squad in a trench no longer scatters
  out of it (`infantryBehaviour.onBlastNear`). Shell wear per section: mortar 5, howitzer 8, bombs 12 (others 13).
- **Harness:** `node tools/trench-sim.mjs 4` — 14 rifle squads hold a line (trench or the same open ground) against an
  equal-value attacker that attack-moves on them for 90 s (defenders hold). Runs with no contact are left out. Note: the
  harness disables `checkVictory`; with no headquarters both sides are eliminated at 58 s (combat-sim.mjs has the same
  cut-off for fights longer than that).

| Attacker (equal value) vs 14 rifle squads | Open: dmg/hit, defenders kept | Trench before: dmg/hit, kept | Trench after: dmg/hit, kept |
|---|---|---|---|
| 14 rifle squads | 6.7, 0 % (attackers win 4/4) | 4.0, 15 % (attackers keep 22 %) | 2.6, 49 % (attackers keep 12 %; 1 defender win) |
| 6 armoured cars (MG) | 13.3, 10 % | 9.5, 10 % | 6.0, 13 % (attackers keep 79 %, was 87 %) |
| 2 tanks (HE + coax) | 14.5, 20 % | 14.8, 11 % | 11.9, 15 % |
| 4 mortar teams | 8.9, 46 % | 8.6, 53 % | 3.7, 62 % |
| 2 SP artillery | 20.6, 16 % | 21.7, 8 % | 10.0, 33 % |
| 23 militia with rifle grenades | 5.5, 5 % | 5.4, 0 % | 4.9, 1 % (the counter: unchanged) |

Damage to the defenders per second (the whole fight): rifles 14.3 → 9.0, MG 19.5 → 15.3, tanks 14.9 → 14.3, mortars
7.9 → 6.4, artillery 16.4 → 11.2, grenades 20.8 → 21.6. An equal-value infantry assault on a held trench now fails; it
takes the counters (grenades, flame, tanks at close range, massed artillery over time) or a flank. Tests:
`test/trench-protection-2026-12-14.test.js`; the 84 combat, fieldworks, squad and behaviour tests still pass.

## 2026-12-20 — Counters pass (rock beats paper)
User: "increase the rock beats paper balancing on units"; "every unit should have a weakness or multiple ... the AT units
are super strong with basically no weakness". Full report, matrices and release notes:
docs/feedback/2026-12-18/progress/counters.md. New tool `tools/counter-matrix.mjs`: every pair of 21 units at equal value,
many seeds, in parallel (indirect fire and field guns hold their ground).
- weapons.js: new `vsInf` (mortar 2.2, howitzer 1.4, atgun .3 (was the hard-coded .58), rockets .4, drone_charge .5) and
  `vsLight` (drone_charge 1.3 on wheeled hulls); drone_charge vsArmor 1.3 -> 2.2; flak groundMul .6 -> .35.
- actionCombat.js: SMALL_ARMS_VS_LOWAIR rifle .12 -> .05, carbine .1 -> .04, smg .15 -> .06, LMG .2 -> .15; small arms do no
  minimum damage to tracked hulls or aircraft; Blight creatures keep the old infantry rule.
- actionDefinitions.js COUNTERS: helicopter groundFireVulnerable 2 (flak, AA guns, autocannons; not jet missiles); anti_armor speed x.75 (.58) and atk 25 -> 30. A .4-.8 s set-up
  for AT squads was tried and dropped (bounding overwatch re-packed them; they lost to MBTs 10/12).
- actionAI.buildArmy: an enemy army heavy in AT squads is answered with mortars / SP guns and rifles.
- Key cells (row win %, equal value): AT vs MBT 50 -> 88; mortar vs AT 33 -> 100; SP gun vs AT 17 -> 88; mortar vs rifles
  0 -> 100; AA vs helicopter 17 -> 100; IFV vs helicopter 0 -> 88; one-way drones vs MBT 8 -> 81; militia vs IFV 83 -> 0;
  rifles vs helicopter 100 -> 0.

## 2026-12-21 — Counters pass, round 2
Coordinator follow-up on the round-1 open issues (docs/feedback/2026-12-18/progress/counters.md "Round 2").
- Autonomous tank: vision 7.2 -> 4.5 (needs spotters for its 4.95 reach); railgun vsLight .45 (the slug over-penetrates
  field guns and other wheeled hulls). Field guns vs autonomous tank 13 -> 100%; it now loses to AT squads, field guns,
  helicopters, Warthogs, bombers and (56%) one-way drones.
- AT squad: new def.armourReach .5 (actionCombat.attackRange / acquire): 3.85 against vehicles, 3.35 against infantry and
  structures (under the perimeter turret's 3.4). AT vs MBT 88% keeping 20% -> 100% keeping 33%.
- Howitzer vsInf 1.4 -> 1.6 so SP guns still beat AT squads (75%).
- Infantry against aircraft: no infantry unit or upgrade engages aircraft (grenades and launchers are ground-only; the SAM
  line belongs to the AA vehicle). Special forces' assault rifles are the only foot answer to a helicopter (75% in duels).

## 2026-12-30: the technical is retired
The user: "Remove the technical". The headquarters trains militia and scout buggies (and has the engineers).
- `ACTION_UNITS.technical` stays (`retired: true`) so saved matches and replays that hold one still run; nothing trains it.
- AI: the raid vehicle is the armoured car, from Tier II (`raidCars` in actionAI.js, same numbers per style as before), so a
  Raider-style AI no longer raids with vehicles in the first minutes.
- Blight breather reward "armour" at Tier I: armoured car, scout buggy, armoured car (was technical, technical, buggy).
