# Combat design: roles, counters, time to kill, pacing, readability, behaviour

Combat agent, 2026-12-12. Numbers live in code; the tables are in CATALOG.md (`node tools/balance-catalog.mjs`).
User goals: troops that look cool and realistic at small scale, epic battles, fun balance between weapons and vehicles,
visual effects that explain the balance, and death and destruction.

## 1. Pillars
1. **Every unit has a job and a counter you can see.** A player should name what kills a unit by looking at it.
2. **Position beats stats.** Cover, facing, hull-down, flanks and suppression swing a fight more than a 10% stat edge.
3. **Fights have a shape.** Contact → suppression → manoeuvre → break or breakthrough. Nothing evaporates in one volley,
   squads bleed men visibly, vehicles burn, the ground keeps the scars.
4. **Readable at a glance.** Every hidden multiplier that matters has a visual (posture, sparks, smoke, wreck, crater).

## 2. Roles and the counter web
| Role | Units | Beats | Loses to |
|---|---|---|---|
| Line infantry | militia, rifle squad | infantry in the open, mortars, light raiders (rifle rockets upgrade), captures | MBTs, MGs, artillery, armoured cars frontally |
| Anti-tank infantry | anti-armour squad | armour (frontally at equal cost, decisively from a flank), bunkers | rifles, MGs, tanks' coax at close range, mortars |
| Elite infantry | special forces | infantry, crews, scouting (infiltration) | tanks, artillery, detection |
| Indirect | mortar team, SP gun, missile battery, artillery emplacement | entrenched / massed infantry, static defences, clumps | anything that closes in (missile dead zone 3.5), counter-battery, aircraft |
| Light vehicles | scout buggy, armoured car | infantry without AT, scouting, raids | AT squads, IFVs, tanks, field guns |
| Mechanised | carrier (mech_infantry), IFV (exo_infantry) | infantry, light vehicles; IFV ATGM vs armour | tanks frontally, AT squads, field guns |
| Main battle tank | tank, autonomous tank | infantry (HE + coax), light and medium vehicles, structures | AT squads (flank), field guns, IFV ATGMs, helicopters, Warthogs, tanks on the flank |
| AT gun | field gun | armour at long range (5.1) | infantry, mortars, artillery (fragile, sets up) |
| Air attack | helicopter, Warthog, bomber, strike swarm, one-way drone | armour (top attack), columns, artillery | AA vehicles, AA batteries, flak turret path, autocannons (helicopters) |
| Air defence | air-defence vehicle, AA battery, AA turret path | aircraft, tactical missiles | any ground force (AA vehicles are weak on the ground) |
| Defences | perimeter turret, watchtower, bunker, AT emplacement, fortress/outpost | infantry and raids (MG), armour (cannon paths) | artillery, tanks (bunkers), engineers' absence (no repair) |
| Engineers | automatic, per base | build, repair, clear wrecks/rubble | everything (non-combat) |

Rock-paper-scissors core: **infantry → AT squads → tanks → infantry**, with **artillery → static/massed**, **air → armour**,
**AA → air**. Flanking turns any AT weapon into a hard counter; facing a tank head-on turns it into a slow fight.

## 3. Time-to-kill targets (one attacker, open ground, mid range, frontal; side/rear in CATALOG.md)
| Matchup | Target TTK | Live (front / side / rear) |
|---|---|---|
| Rifle vs rifle squad | 12–20 s | 16 s |
| MBT vs rifle squad | 3–6 s | 4.2 s |
| AT squad vs MBT | 25–35 s front, ≤ 2/3 of that from a flank | 25 / 20 / 16 s (round 2); round 3 atk 25: equal value about even head-on, 6/0 from a flank |
| MBT vs MBT | 20–30 s front, about half from a flank | 24 / 12 / 9 s |
| Field gun vs MBT | 18–25 s | 17 s (round 2: atk 33) |
| Helicopter vs MBT | 18–25 s (top) | 21 s |
| Rifle vs MBT | never (bounces) | — |
| Rifle vs armoured car | very slow frontally; flank/rear only | 270 / 60 / 34 s |

Equal-cost rule of thumb: the counter should win 1.5–2× its cost's worth; a unit fighting what it counters at equal cost
should keep 30–50% of its force. Squads never lose more than 40% of their men to one heavy round (the aimed squad; neighbours only catch the blast edge).
Round 2 duel results (equal value, combat-sim): docs/balance/LOG.md and PROGRESS.md.

## 4. Economy and pacing
- Income: headquarters 140 materials + 12 energy per minute; materials processor +170/min; energy generator +65/min;
  outposts' relays add materials (+90/min) or energy (+30/min).
- Tier II costs 480/240 (40 s), tier III 1000/600 (65 s).
- Targets: scouting and militia/rifle skirmishes in the first 2–4 minutes; anti-armour and mortars by 4–6; tier II
  (armoured cars, IFVs, tanks, field guns, artillery) at 6–10; air at 10–14; tier III at 14–20; decisive battles of 60–150
  units from minute 15; most matches decided in 25–35 by elimination (or territorial control). The Decisive Domination
  rule was removed in 0.8.1; the AI closes matches out itself (AI.md "Round 3").
- Infantry stay 3–7× cheaper per entity than armour, so they remain the screen and the capture force late.

## 5. Readability (what the player sees, and who renders it)
| Mechanic | Server signal | Visual (owner) |
|---|---|---|
| Penetration / bounce | `hit.ar` 1 bounced, 2 frontal pen, 3 flank pen | sparks + whine; spall + smoke puff (world) |
| Suppression | unit flags bits 20–21 (0 calm … 3 pinned) | dust kicks, cracks, heads down (world, art) |
| Posture | unit flags bits 17–19 | kneel, prone, crawl, sprint, retreat run, dive (art; decode client-perf) |
| Hull-down / reversing | posture 6 / 7 | dust at the turret only; tracks running backwards (art) |
| Deaths | `kill.dv` 0 shot, 1 blast, 2 burning, 3 crushed, 4 catastrophic | death clips; brew-up fire; turret pop (art, world) |
| Wreck fire | wreck `burn` seconds by death variant (30–90 s) | smoke column (world) |
| Cover | wrecks, ruins, features, structures, trenches | the objects themselves; UI cover marker (ui) |

## 6. Behaviour (server-side micro; `server/sim/behaviour.js`, `infantryBehaviour.js`, `vehicleBehaviour.js`)
Each ground unit thinks every 5 ticks (0.5 s); only units in contact do any lookups. Wire: unit record flags `[8]`
bits 17–19 posture, 20–21 suppression level (ratified, PROTOCOL.md §6). A posture is held ≥ 0.5 s.

**Infantry** (`INFANTRY` table)
- STAND calm; COVER (kneel) when halted in contact with cover ≥ .15 or just fired; PRONE when suppressed (≥ 40), or shelled
  (≥ 2 blasts in 8 s) without good cover; DIVE (1.2 s) when a blast lands among the squad (centre within radius × .45 + .12),
  then PRONE 2.5 s if suppressed, else COVER; a squad on the move gets up instead (2026-12-13).
- Damage by posture: prone/dive .6 direct, .55 blast; kneeling in cover .9; rushing .85 direct, 1.1 blast; broken 1.1.
- Moving: pinned (≥ 75) → crawl (pace .25); prone or diving but not pinned → up and RUSH (pace .2 for 0.5 s while it
  rises); unitMotion caps any prone squad at the crawl pace and a diving one at .1, every tick (2026-12-13); suppressed → pace .7; attack-move in contact → **bounding overwatch**: by id
  parity and a 3 s clock, half the squads RUSH (pace 1.25) while the other half kneel and cover (pace .15), then swap.
- **Breaking**: pinned with ≤ 35% of its men, or losing ≥ 40% of its men within 2.5 s while suppressed → RETREAT: falls back
  2.2 hexes from the threat, stops firing, pace 1.15; rallies 7 s after the fire stops (at most 14 s), suppression drops to
  "shaken", and the player's order resumes. Any new player order ends it at once. Hold position and direct move orders never break.
- **Scatter**: three blasts within 8 s → the squad rushes ~1.1 hexes sideways out of the barrage (10 s cooldown).
- Cover seeking (actionCombat.seekCover, every 10–14 s under fire) prefers trenches, forest, ruins, wrecks, map features,
  structures between squad and shooter, friendly armour, and spots with fewer friendly bodies (spread out).

**Vehicles**
- Armour facing and penetration as in CATALOG.md; hull-down front ×.65 and +3 armour.
- Turrets (MBT .8 rad/s, autonomous 1.05, SP gun .45, light turrets 1.6) traverse independently and fire only when laid
  within ~6°; the hull of a halted turreted vehicle holds 25° off the threat. Non-turreted vehicles turn bodily and fire
  inside ±15° (field gun ±25°).
- Hull-down: a halted vehicle in combat looks within 0.8 for ground (or a wreck) that masks its hull toward the threat but
  still gives a shot, moves there, and shows posture HULL_DOWN (every 10–14 s at most).
- Reverse: a vehicle whose next waypoint is behind it while the threat is in front, with < 3 hexes to go, backs away
  (posture REVERSE; unitMotion honours `u.reverse` — server request).

## 7. Death and destruction
- Death variants chosen from weapon, blast, overkill and armour result (`actionCombat.deathVariant`).
- Wrecks stay up to 10 minutes: infantry cover (.2 + .05 per wreck on the hex), hull-down masks, movement cost for vehicles;
  engineers clear them. Burning time follows the death.
- Destroyed structures leave ruins: .30 infantry cover; craters and shell-pocked ground (intensity) add cover and slow vehicles.

## 8. Round 3 (2026-12-13)
Anti-tank squads atk 25, IFV atk 14 (beats carriers at equal value 5/1), armoured car 110/25. Equal-value duels:
LOG.md "Round 3". The AI side of the counter web (flanking, support for pinned squads, focus fire, artillery
stand-off, pull-backs, trench networks) is in AI.md "Round 3".

## 9. Open questions / next
Carrier role; mortar effectiveness after behaviour; Blight-mode AI and anti-swarm weapons (blight request);
AI use of flanks and retreats (docs/balance/AI.md); balance harness results (final phase).
