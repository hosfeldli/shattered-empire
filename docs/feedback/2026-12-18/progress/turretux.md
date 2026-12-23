# Turret slots and upgrade UX: finishing pass (gameplay and UI agent, 2026-12-23)

Inherited from fb/mapevents-polish (804645f); the design and the first notes are in `mapevents.md` ("Every perimeter sandbag position can now become a turret", the turret choice cards). This lane merged it, built it, captured it and closed the gaps. The flood and smoke visuals went to the art agent.

## What this pass did

- **Merge.** fb/mapevents-polish merged into fb/ffapace (aa0ab51). Two conflicts:
  - `GameBootstrap.FeedbackShots.cs` RunOf: our version plus the turret clause.
  - `PerfFlags.cs`: our first line plus `turretui`.
- **Meta file.** `Runtime/UI/Hud.TurretChoice.cs.meta` was missing. It is now added (2-line script meta, new guid).
- **Build.** Batch compile and the Windows player build both finished with 0 CS errors.
- **AI uses the sandbag positions.** Section 2b of `actionAIUpgrades.aiUpgrades` was added. Once every perimeter turret at a base has a path and none is building or upgrading, the AI rebuilds one sandbag position as a turret (`perimeterTurret`), up to two per base (four perimeter turrets in all).
  - The usual reserve applies.
  - It comes after engineer upgrades and the path upgrades, so it shows up mostly in rich or long games.
  - In a 4-AI 30-minute match the AIs were too short of materials to use it. With resources topped up, the bases converted their sandbags.
- **Wheel label.** The sandbag wedge's centre text overflowed the ring ("Build a turret on sandbag position 2" plus a long description).
  - The ring centre now reads "Turret on sandbags 2" / "Picks a path" (the first wording still wrapped in the turret2 capture; this last string change was not rebuilt).
  - The full sentence moved to the side card.

## Captures

The player was built from this branch (`D:/se_ffapace/player`):
- `node tools/fb-shots.mjs --scenario=turret|turretoff --only=turret`, with shots in `D:/se_ffapace/shots/turret` and `/turretoff` (`turret_after_*`, `turret_before_*`);
- after the label fix, `D:/se_ffapace/shots/turret2`.

Each run captured 9 frames: base, open, bag, conv, aa1, ai3, wheel_paths, wheel_sandbag and wheel_upgrade.
- `wheel_sandbag`: the sandbag wheel, with the side card listing the cost (110 materials, 30 energy, 22 s), the Tier II rule and each path's role and counters.
- `conv`: a converted sandbag position standing as a turret with its sandbag ring.

The repair drone shots (`--only=veh`, in `D:/se_ffapace/shots/veh`) are:
- `veh_repair_drone_close`, `_rear` and `_battle`: the drone welding, with sparks under it;
- `veh_repair_team`: the three men with the open launch case, tablet and antenna;
- `veh_repair_drone_team_front`, `_side` and `_rear`.

## Tests

- New: `test/perimeter-sandbag-turrets-2026-12-23.test.js` "the AI rebuilds sandbags as turrets once its perimeter turrets have paths, two per base at most". The file has 7 tests and all pass.
- Full `npm test`: see the end of `repairdrone.md` (one run covers both items).

## Release notes

Gameplay
- AI commanders now rebuild their perimeter sandbags as turrets too, once their base's turrets have chosen paths: up to two extra turrets per base.

Interface
- The sandbag position's ring menu now reads "Turret on sandbags" with a short line, and the full explanation is on the side card, so the text no longer spills out of the ring.

## Follow-up (2026-12-23): one-way drone orders and the label rebuild

- **One-way drone orders.** Three checks in `actionAir.js` tested `d.oneWay`, which no action unit sets; the definitions carry `kamikaze`. They now test `d.kamikaze || d.oneWay`:
  - `airAttack`: an attack order on a one-way drone now becomes a strike on the target's position (it dives in). Before, it was a normal attack order.
  - `areaPatrol`: area patrols now leave one-way drones out. A selection of only one-way drones is refused with "Select aircraft to patrol."
  - The patrol scan (`missionScan`): skips one-way drones.
  - Test: `test/nofuel-oneway-2026-12-23.test.js`, "an attack order turns a one-way drone into a strike…". It fails on the old code and passes now.
- **Label rebuild.** After merging feature/unity-client 2d9f1c1, the Windows player was rebuilt with 33eae99 (0 CS errors) and the turret capture rerun in `D:/se_ffapace/shots/turret3`. In `turret_after_wheel_sandbag`, "Turret on sandbags 2 / Picks a path" with the cost line now sits inside the ring centre.
- **Tests after the merge.** `npm test`: 838 of 839 passed, 1 skipped, 0 failed.

### Release notes

Gameplay
- Attack orders on one-way strike drones now send them diving into the target, and area patrols no longer take one-way drones along: they only fly strikes.
