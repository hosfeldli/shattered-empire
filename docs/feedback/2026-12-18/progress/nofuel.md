# One-way drones: fuel removed (2026-12-23)

The user asked to "remove the fuel system from the suicide drones".

- `server/sim/actionAir.js`: one-way (kamikaze) drones no longer burn fuel, turn for home on fuel, or limp when dry. They report no fuel to the client (`-1`), so the HUD shows no fuel row for them.
- `server/sim/airOperations.js`: the same applies in the classic air model.
- `server/sim/baseMenuDefs.js`: the drone's 4th upgrade line, Fuel Cells, is replaced by Reinforced Airframe (+25 / +50 / +75 % health; small arms x0.7 at level 3). The costs are unchanged. Saves stay loadable because levels are stored by line index.
- Docs: UPGRADES.md and CATALOG.md are updated.
- Test: `test/nofuel-oneway-2026-12-23.test.js`.
- Not changed: two older `d.oneWay` checks in actionAir.js never fire (the action definitions carry `kamikaze`, not `oneWay`). They govern the attack-to-strike conversion and the area-patrol filter. I left them as they are, because they are not part of this change.

## Release notes
- Suicide drones no longer carry fuel: they fly until they strike their target or are shot down, with no fuel gauge and no turning back for home.
- The suicide drone's Fuel Cells upgrade is replaced by Reinforced Airframe: +25 %, +50 % and then +75 % health with small arms x0.7.
