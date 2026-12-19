# Technical lane progress (feedback pass 2026-12-18, follow-up approved 2026-12-19)

Branch `fb/technical`. A fourth trainable unit at the headquarters: the **technical**, a civilian pickup with a pintle
heavy machine gun in the bed. Cheap (80 materials / 10), fast and soft-skinned. It shreds infantry and folds to anything
armoured.

## Step 1: server (done, 83f289e)
- `actionDefinitions.js`: `technical` (tier 1, town and fort, 80/10, 14 s, hp 100, atk 8, def 3, speed 1.75, range 2.45,
  vision 6.2, the `mg` weapon, vsInfantry 1.3, antiBuilding .6, no capture, ability `focused_fire`). The HQ and outpost
  descriptions mention it.
- `weapons.js` `UNIT_WEAPON.technical = 'mg'` (the existing small-arms rules). `armour.js` (2/1/1/1).
  `vehicleBehaviour.js` turret 2.2. `actionNavigation.wreckHull` .16.
- `baseMenuDefs.js`: a `technical` block in `UNIT_UPGRADE_LINES` (Heavy Gun, Grenade Launcher (KIT.grenades),
  Hit and Run, Improvised Armour (KIT.armour)). Prices 40/5 · 70/10 · 105/15. `OUTPOST.trainsAt.technical = 2`.
- AI (`actionAI.js` buildArmy): raider-style AIs keep 2 technicals after 90 s (up to 5 with more bases), combined-style AIs
  keep 1 after 240 s, turtlers none. There is a 40 s training gap (`p.technicalAt`). `actionAIAdaptive.runProbe` sends
  technicals first. `actionAIOps.assignForces` forms a raid force when there are at least 2 technicals.
- `docs/balance/UPGRADES.md`: the HQ roster row, plus a new Technical section (stats compared, four lines, kit, AI).
- Test: `test/base-menu-rework-2026-11-20.test.js` covers town.trains, outpost tier 2 and the HQ / fort training.

## Step 2: model (done, d3a3c5d)
- `tools/blender/build_military.py`: `technical()` (a single-cab pickup with a bed, a sport bar, a bull bar and fender flares) and
  `technical_mount()` (a pintle post, a finned 12.7 mm gun, an ammo box and a standing gunner; its origin is the post foot on the bed floor).
- `build_atlas_vehicles.py`: a `Technical` entry with a faded tan/white camo and its own markings. `ATLAS_MODELS.txt` lists it.
- The baked models in `Resources/Models` are Technical (3432 tris), TechnicalMount (1836), Technical_lod1 (1300) and _lod2 (340).
  There is a new atlas layer `Textures/UnitAtlas/Technical.png`, appended to `layers.txt`.
- Previews:
  - `D:/Projects/se_scratch/shots/technical/technical_close_34.png`
  - `technical_close_rear34.png`
  - `technical_lineup.png` (beside the buggy and the armoured car)
  - `technical_lineup_rts.png`

## Step 3: client (done, 84b3dd0; not compiled here, every API checked against existing usage)
- `UnitRenderer`:
  - new `Kind.Technical`, `Detail.Technical/TechnicalMount` and `VLod.Technical` (merged LOD), each appended at the end.
  - AddVehicle draws the pickup on its own axles and wheels, and the bed mount turning with the turret.
  - The operational fallback is the buggy with the car gun.
  - Turret slew as the gun truck. Recoil, ring size and recon glyph as the buggy and car.
  - Upgrade kit: an AGL on the cab roof (bit 32, twin barrel at III); sandbags → door plates and gun shield → cab bar cage.
- `GameBootstrap`: MG sound and muzzle point. `AudioDirector`: truck engine. `WarzoneRenderer`: light wreck (.16).
- UI:
  - a side-view icon, the role line, combat info and armour fallback, and the field guide;
  - HQ and outpost train-list fallbacks.
  - The HQ wheel now has 5 unit rows, so its upgrades and the perimeter move into the "Upgrades · perimeter" sub-ring.

## Merge notes
- `docs/balance/UPGRADES.md`: the HQ roster row was rewritten. This conflicts with the engineer-car lane, which edits the same row. Keep both.
- `baseMenuDefs.js`: only the new `technical` block and `OUTPOST.trainsAt.technical` were added. Nothing was touched near the engineers' lines.
- The edits to shared files are one-line additions: actionDefinitions, weapons, armour, vehicleBehaviour, actionNavigation, the AI files,
  UnitRenderer*, GameBootstrap*, Hud.*, Icons, FieldGuide, AudioDirector and WarzoneRenderer.
- The new enum members are appended at the end: `Kind`, `Detail` (before Count, after Flamer) and `VLod` (after IfvTop). If another lane appends too,
  keep the order of `VLodNames` and of the `detailed` mesh array in step with those enums.
- New atlas layer `Technical` at the end of `layers.txt`.
- No snapshot or protocol change: the unit type is sent by name from the definitions.

## Verification
- `node --test test/base-menu-rework-2026-11-20.test.js`: 9/9 pass.
- Full suite `node --test --test-concurrency=4 test/*.test.js`: 675 tests, 674 pass, 0 fail, 1 skipped.
- AI probe (adaptive AIs, seeds 23–25, 10 minutes): raider-style AIs keep 2 technicals and combined-style AIs 0–1.
- The client has not been compiled or looked at in game. The kit placement and the mount height need one check in game.

## Release notes
- New unit: the Technical, a pickup with a heavy machine gun, trained at your headquarters (and at outposts from tier 2). It is cheap and fast and shreds infantry in the open, but its thin skin folds to armoured cars, IFVs, tanks and anti-armour squads.
- Technical upgrades: Heavy Gun (better against armour and aircraft, then faster fire), Grenade Launcher (a roof launcher that lobs blasts into groups and cover), Hit and Run (sprint bursts, faster over rough ground) and Improvised Armour (sandbags, plates, a cab cage).
- Raider-minded AI opponents now field technicals to probe your lines and raid your economy.
- The headquarters wheel now keeps every unit upgrade, and the perimeter, in one "Upgrades · perimeter" ring to make room for the fourth unit.
