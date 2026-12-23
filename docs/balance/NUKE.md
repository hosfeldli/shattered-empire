# Strategic missile (nuke): balance, counterplay and presentation

Nuke agent, 2026-12-13. User: "don't forget the nuclear missile, its visuals and its balance". The goal is a late-game
decisive tool that is fair and fun to play with and against: it should be devastating, telegraphed and counterable,
and never an instant win. Earlier history: docs/gameplay-overhaul/NUKES.md (2026-11-19 blast model).

Code: `MISSILE_PROJECT`, `nukeFalloff`, `nukeFlight` (server/sim/actionDefinitions.js); `launchStrategic`,
`strategicWarned`, `strategicDodge`, `decideStrategic`, `strategicBlast`, `strategicGround` and `falloutStep`
(server/sim/actionCombat.js); `missileCommand` (actionBases.js); `strategicProgram` and `pickStrike` (actionAIOps.js);
snapshot `ms` / `fz` (actionGame.js). Tests: test/nukes-2026-11-19.test.js and the missile defence tests in
test/action-w3-squads-world.test.js.

## Before and after

| | Before (2026-11-19) | After (2026-12-13) |
|---|---|---|
| Path to it | Tier III base → Advanced Systems Lab → Strategic Missile Facility (750/500, 60 s, 1250 HP, fortified; 680/570 since pacing 2026-12-22) | unchanged |
| Missile cost | 1440 materials / 1140 energy | unchanged (about 10 min of a tier-III economy's energy) |
| Charge (assembly) | 52 s | **120 s**. One missile per silo; the next charge starts only after launch, so the charge is the cooldown. A damaged silo can be destroyed while charging. |
| Range | 58 | unchanged |
| Flight (the warning) | 5 + 0.09 d: 6.4 s at 15, 7.7 s at 30, 10.2 s at 58 | **14 + 0.2 d**: 17 s at 15, 20 s at 30, 23 s at 45, 25.6 s at 58 |
| Warning | "inbound" only to civs that could see the aim point (plus the launcher); the client never drew the target | **Global**: every player is told of the launch at once. Players with any unit or structure within radius + 3 (plus anyone who sees the aim point) get "NUCLEAR MISSILE INBOUND: impact in N s", the target marked on the ground (red core, amber blast edge, a closing countdown arc, crosshairs, a pulse that quickens), a countdown banner and the air-raid siren (at launch, at 10 s and in the last 4 s) |
| Interception | decided at launch by the interceptors already in range: AA battery 38 %, air defence vehicle 30 %, at most 4 shots, 8 s cooldown each | the same odds, but **decided at 60 % of the flight**: air defence rushed under the path during the warning counts. Probe: 1 vehicle 6/20, 2 vehicles 8/20, 4 vehicles 14/20 |
| Blast radius | 7.5, full within the 3.2 core, smooth falloff to 10 % at the rim | unchanged |
| Units | 1500 × falloff (then armour, cover, posture, squads man by man): 1500 / 717 / 400 / 193 at 3.2 / 5 / 6 / 7 | unchanged. Garrisoned troops shelter (GARRISON.protection); trenches and cover reduce it |
| Structures | 1.05 × max HP × falloff: every facility in the core destroyed from full health | **0.82**: a full-health facility in the core survives on ~18 %, a damaged one falls |
| Hardened structures | none | fortified structures other than the HQ (bunkers, forts, AA batteries, turrets, the silo) take **×0.7** |
| Headquarters | 0.9 × max HP: left on 10 % | **0.72**: left on 28 %. A second warhead (or an assault) finishes the base |
| Ground | crater, smoke, roads torn in the core, trenches −100 × falloff, forest flattened in the core | unchanged |
| Aftermath | none | **Fallout**: 60 s of contamination within 4.2 of ground zero. Hostile ground troops outside structures lose 1.2 % of max HP a second, fading to nothing (armour's def subtracts, so vehicles barely notice and infantry suffer). Drawn as a dashed green ring and a low haze |
| AI use | stalemate programme (AI_OPERATIONS.md): banks the price, builds lab and silo, launches at the blocking HQ with its own forces clear, times the assault to the impact | unchanged, with the longer flight in its timing |
| AI response | none | AI ground troops within radius + 1 of an inbound strike scatter outward in six sectors to radius + 3, at launch and again at the decision point |

## Probe (seed 41, 64-hex map; script in the nuke agent's scratchpad, reproduced by the tests)

- A direct hit on a full-health base: HQ 1450 → 406 (28 %); barracks, motor works and heavy weapons, ~1.8 out, all on 18 %. A second warhead destroys the HQ and every facility.
- A combined-arms army of 24 (rifles, tanks, AT, carriers) clumped within 2 of the aim point: wiped out. Spread to radius 9: 5 of 20 survive. Clumped but scattering on the warning: 18 of 24 survive with 75 % of their HP.
- Flight times: 17.0 / 20.0 / 23.0 / 25.6 s at 15 / 30 / 45 / 58. A tank (speed ~1) covers 17–25 units, infantry about half that: enough to leave the 7.5 radius from anywhere but the very centre if the player reacts.

## Counterplay summary
1. **Scout and kill the silo.** It takes 60 s to build and 120 s to charge, and it is a fortified 1250 HP target.
2. **Watch the warning.** You get 17–26 s. Scatter out of the marked zone, garrison infantry, or take the hit on the dispersed part of the army.
3. **Air defence.** AA batteries at home, air defence vehicles with the army. Moving them under the path during the warning still counts. Saturation works both ways: one interceptor gets one shot every 8 s.
4. **Hardened bases.** Fortified works keep 30 % more HP; a full-health base survives one warhead (badly hurt), so repair between strikes.
5. **Fallout.** Wait about a minute before sending infantry into the core, or go in with armour.

## Open / next
- The AI does not yet raise extra AA when it sees an enemy silo, and does not target enemy silos on purpose. Its troops do dodge.
- Diplomatic cost (the hex-mode `missiles.js`) has no action-mode equivalent.

## R26 (feedback pass 2026-12-18): 50 % dearer, 50 % harder, two warheads wipe a base

User: "Make the nuclear missile 50% more expensive and 50% more damaging. Two missiles should wipe a base completely."

| | 2026-12-13 | R26 |
|---|---|---|
| Cost | 1440 / 1140 | **2160 / 1710** (pacing 2026-12-22: **1800 / 2070**, the same total leaning toward energy; docs/balance/ECONOMY_PACING.md) |
| Unit damage | 1500 × falloff | **2250** × falloff |
| Core / radius | 3.2 / 7.5 | **4.2 / 9** (the whole base, perimeter included, is in the core) |
| Facility share | .82 (keeps 18 %) | **.95** (keeps 5 %) |
| Headquarters share | .72 (keeps 28 %) | **.85** (keeps 15 %; the second warhead kills it even after ~70 % repairs) |
| Hardened (fortified, not the HQ) | × .7 | **× .85** (.81 in the core, keeps 19 %) |

A flat × 1.5 on the structure shares would have erased the headquarters with one warhead (.72 × 1.5 > 1), so the
shares were raised only as far as "one leaves the HQ standing, two leave 0 HP on everything". Test:
`test/nuke-two-strikes-2026-12-18.test.js` (tier III base: HQ, seven ring facilities, six perimeter positions).

## R45 (feedback pass 2026-12-18): friendly fire outside Blight

User: "In everything but the blight game-mode have nuclear missiles do friendly damage as well." Outside `objective:
'horde'` the blast and the fallout hit every ground unit and structure, the launcher's and its allies' included
(`strategicFriendlyFire`, actionCombat.js; friendly kills are not credited as kills). AI players scatter from any
strike that can hurt them, their own and their allies' included. The AI's `pickStrike` already refused a point with own
or allied units or buildings within radius + 1. The client's targeting circle pulses magenta and the mode hint warns
when own or allied forces are inside the blast (defs `MISSILE_FRIENDLY_FIRE`, false in Blight).
