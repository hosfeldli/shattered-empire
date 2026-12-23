# The AI uses its air arm (fb/aiair, 2026-12-23)

The user: "The AI also has an aversion to using air vehicles."

## Evidence

**Telemetry** (BigQuery `se_telemetry.player_minute`, prod, last 60 days, seats in matches that lasted 15 minutes or more and reached Tier II):

| | AI seats | Human seats |
|---|---|---|
| Seats | 186 | 31 |
| Built any aircraft | 75 (40 %) | 19 (61 %) |
| First aircraft, median minute | 24 | 15 |
| Aircraft as a share of units built | 2.5 % | 7.3 % |

Most of the AI's aircraft were the lab's one-way drones (2,162). It built 525 helicopters, 334 fighter jets, 211 Warthogs and 40 bombers, about six airfield airframes per seat per match.

**Probe.** New tool `tools/ai-air-probe.mjs` runs Adaptive-AI-only matches:
- 12 maps of 2 to 4 players, seeds 1 to 3, 40-minute cap, so 36 matches and 117 seats;
- it counts the airfield's decisions through a probe hook, `actionAIAir.AIR_DIAG`, which is off in play.

It found the gates, largest first:

1. **The main base's airfield came seventh in its build list.** It sat behind a second Materials Processor, so it needed Tier III's slots. The median first airfield was minute 19.6, and 23 of 117 seats never built one.
2. **The airfield was starved.** When it had a free queue slot, its pick (a helicopter 59 %, a Warthog 17 %, a bomber 9 %) was unaffordable in 85 % of plans. The vehicle works and barracks spent each plan's stock first, and their queued items held the rest.
3. **Lab drones filled the air share.** `airPick` priced every one-way drone at a whole flight's price (one item gives five drones), so each drone weighed five times its cost. The air share also counted lab drones and the recon drone, which have their own budget.
4. **What was not the cause:**
   - the share `lean` (`airTilt`) blocked only 2 % of picks, and the enemy-AA cut (enemyAA ≥ 4, ×.6) another 2 %;
   - `airPlanner.js` (the fuel < 60 early return) belongs to the legacy ruleset;
   - AI aircraft relaunch by themselves once serviced. The 12 % of aircraft-seconds parked were refuelling and repair;
   - repair drones are already left out of the AI's own wing and of the enemy picture.

## Changes

- **Airfield in the last Tier II slot.** The main base's build list puts the airfield fifth. Against enemy air, the Heavy Weapons Works (AA vehicles) still comes first and the airfield follows it, as before.
- **The airfield trains first.** It is now first in the facility order whenever the wing is short of its share, not only for a bomber.
- **The next airframe is saved for.** While the wing is under 80 % of its share in an army of ten or more (`wingShort`, `AIR_WING.short`), the other facilities leave its price in the stock.
  - Exceptions: urgent answers, the lab, an army badly short of its floor, and the co-op Blight modes.
  - The rule ends once the airframe is bought.
- **Prices and the drone budget.**
  - A unit's price is now its share of the item's (a one-way drone is a fifth of a flight).
  - The airfield's share counts airfield airframes only: helicopters, Warthogs, fighter jets and the bomber.
  - The lab's drone budget (`AIR_WING.drones`) goes from .12 to .025 at the per-drone price, the same drone budget as before.
- **Unchanged:**
  - the air share (.16 / .18 from Tier II);
  - the airframe mix and the answer to the enemy mix (fighter jets against enemy air, fewer helicopters into massed AA);
  - the wing's tasks: helicopters hunt armour that no air defence covers, Warthogs patrol the front, bombers strike known defences, jets hunt aircraft and escort, one-way drones swarm;
  - pulling back from heavy AA (covered targets, the AA share cut);
  - difficulty: the levels differ as before (the Relaxed queue cap, slack), and no level's numbers changed.

## Before and after

`node tools/ai-air-probe.mjs <12 maps> 1,2,3 40`. Before is HEAD with only the probe hook added (`--sim`).

| Metric | Before | After |
|---|---|---|
| Tier II / Tier III minute (median) | 4.1 / 23.9 | 4.1 / 20.6 |
| First airfield minute (median) | 19.6 (23 of 117 seats never) | 8.8 (17 never) |
| First airframe minute (median) | 22.6 (38 never) | 13.3 (18 never) |
| Airframes alive at minute 15 (mean; share of army value) | 0.1 (0.4 %) | 1.0 (8.7 %) |
| Airframes at minute 25 | 0.7 (3.4 %) | 2.3 (10.1 %) |
| Airframes at minute 35 | 1.3 (3.3 %) | 3.7 (11.4 %) |
| Seats alive with no aircraft, minute 25 / 35 | 68 of 105 / 52 of 84 | 35 of 104 / 15 of 76 |
| Built: helicopter, fighter jet, Warthog, bomber | 216, 68, 57, 6 | 467, 222, 151, 13 |
| Built: one-way drones, recon drones | 1,397, 100 | 1,377, 128 |
| Sorties (take-offs) per seat | 27.8 | 58.7 |
| Air orders: patrol / attack / strike / scout | 1,707 / 2,578 / 9 / 270 | 5,776 / 3,839 / 81 / 272 |
| Air's share of kills (count / value) | 1.7 % / 6.6 % | 3.7 % / 13.4 % |
| Match length (mean minutes) / matches ended by 40 | 36.2 / 16 of 36 | 35.5 / 16 of 36 |
| Wins by seat | 0: 10, 1: 6 | 0: 10, 1: 5, 2: 1 |

The wing is flown:
- patrols over the front and base defence, 5,776 aircraft orders;
- attacks on armour and aircraft, 3,839;
- bomber and Warthog strikes.

It still dies to air defence: helicopters were shot down by AA vehicles (133), enemy fighter jets (128) and the IFV and exo-suit autocannons (86). It is replaced from the budget.

Match length and the share of decided matches did not move.

The wing's mean share of army value (10 to 11 %) stays under its 16 to 18 % budget. Losses and the energy price of airframes (130 to 250) keep it there.

## Tests

- New test `test/aiair-2026-12-23.test.js` checks four things:
  - lab drones do not fill the airfield's share;
  - the lab's drone budget is unchanged at the per-drone price;
  - `wingShort` holds only for a wing well short of its share in an army of ten or more, from Tier II;
  - the main base's fifth Tier II slot goes to the airfield.
- `npm test` (run once, with fb/destroyedbase in the same tree): 849 tests, 846 passed, 1 skipped and 2 failed. Both failures came from this lane and are fixed; their two files then passed (15 of 15).
  - `action-wave2`: the 16 % share case had one more airframe added, since the recon drone no longer counts toward the airfield's share.
  - `ai-works-2026-11-18`: seed 41's match now ends at minute 13. The winner's threat axes are recomputed after the last rival falls, so a guard post built toward the attackers at minute 12 read as off-axis. The per-structure axis check now runs only while a rival is alive, as the main-axis check already did.

## Release notes

AI
- AI opponents now build an air arm from Tier II: the airfield goes up around minute 9 instead of 20, and the AI saves for helicopters, Warthogs and fighter jets instead of letting its ground factories spend everything first.
- AI air wings are about three times larger in the mid game, fly twice as many sorties (patrols over the front, attacks on armour and aircraft, strikes) and still keep away from heavy air defence.
