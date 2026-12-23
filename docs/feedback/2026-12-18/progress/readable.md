# readable lane (fb/readable): progress

Branch `fb/readable`, branched from `feature/unity-client` at 2e25b40. Plan area 6 is "the player can always tell what every unit is
and whose it is, at every zoom, without losing the realistic look". The user later added two items: "the upgrade icons don't sync
up" and "the upgrade icons on buildings need to be done correctly as well".

## Changes

- **Zoom-dependent unit icons** (`Runtime/Military/UnitRenderer.Icons.cs`, `Runtime/Resources/Shaders/UnitIcon.shader`).
  - Units fade into NATO-style icons between zoom 17 and 32. Each icon is drawn by class (16 classes) in its team colour, with a dark outline.
  - Friendly units get a rectangle, hostile units a diamond and friendly aircraft a circle.
  - Units within about one icon width of each other merge into one icon with a count tag (`Hud.BadgeCounts`, `.badge-count--icon`). Neighbouring clusters of the same owner stack in a row.
  - Selected and hovered units keep a ring around their icon.
  - Drawing uses one procedural instanced draw, is depth-blind and keeps a constant pixel size.
  - The enemy role glyphs and the old strategic badges stand down while the icons are shown.
- **Ground team ring** at mid zoom, from 6.5 to 11, fading out as the icons come in (`TeamPool`).
  - It is a soft ring decal under each ground unit in its team colour: own 0.62 alpha, enemy 0.52, ally 0.4 (muted).
  - Vehicle meshes and materials are untouched.
- **Infantry helmets** (`UnitRenderer.Readability.cs` `HelmetPaint`, also used by `UnitRenderer.Casualties.cs`).
  - The saturated glossy team blue becomes a drab helmet cover with a muted field-paint tint (the artaudit FieldPaint recipe: 70% chroma, value ×0.85, 62% over a drab cover).
- **Counter tags**: the plated EFFECTIVE/RESISTED tags were dropped on merge, because feature/unity-client 0171d04 removed counter tags. Hud.Counters.cs and SE.Hud.uss are unchanged by this lane.
- **Upgrade-icon sync** (user: "The upgrade icons don't sync up"). The mismatches found are listed below.
  1. **Client: stale cost, time and description in the wheel.**
     - `UpgradeLineItem` (`UI/Hud.BaseMenu.cs`) fixed the next level's cost, time and description when the item was built.
     - `RadialMenu.ReplaceRoot` only rebuilds the root ring. An open sub-ring (a unit's Upgrades ring, or the HQ's "Upgrades · perimeter" ring) kept its old items.
     - So after a level finished, a line showed "Armour II" with the pips right, but with level I's cost, time and text.
     - Fix: `RadialItem.Cost`/`Seconds` are now properties with live `CostNow`/`SecondsNow` hooks (`UI/RadialMenu.cs`), and the line item reads the next level from the live level.
  2. **Server: a unit that changed hands was restamped by its former building.**
     - When a line finished, `researchStep` restamped every unit with `u.src === b.id`, whatever its owner. So did the save restore (`persist.js`) and `promoteUnits`.
     - A unit handed to an heir (hordeAllies) therefore gained or lost kit and veterancy from another civ's building.
     - Fix: an owner check in all three places. Covered by `test/readable-upgrade-sync-2026-12-23.test.js`.
  3. **Verified consistent by that test:**
     - units built before, during and after a line's research;
     - `b.ug` on the wire;
     - the research bar (`rs`);
     - the unit record's kit (`extra[7]`);
     - the building level `lv` after a level upgrade;
     - all of the above after save and restore, including research in flight at the save.
- **Facility level badges**, replacing the roof rank plaques. The user said "the upgrade icons on buildings need to be done correctly as well".
  - The old plaques (`CityRenderer.LevelDressing.cs` `RankMark`) were baked into the composed cell batches. So they turned with each building's yaw, lay on ridges and sloped roofs, and overlapped roof details.
  - They also showed one chevron on every level-1 building.
  - Now `RankMark` only records an anchor in `Cities/FacilityAnchors.cs` (`Placed`).
  - `Military/UnitRenderer.RankBadges.cs` draws a screen-facing badge (UnitIcon shader frame 4: a dark plate, a team border and one gold chevron per level), standing up from the anchor.
  - The level is read live from the structure store every frame, so the badge is right straight after an upgrade or a restore.
  - The badge shows from level 2 (N chevrons, matching the menu's "Lv N"), at tactical zoom only. It fades out from 14 to 20, where the building-type cards take over.
  - **Per-model anchors for the art lanes:** `FacilityAnchors.RankBadge` (model key → recipe-frame point, map units, before yaw). With no entry, the anchor sits above the roof's centroid at the roof's highest point + 0.06 (`CityRenderer.RankAnchorOf`). artaudit can move a badge by adding an entry there.
- `-perf-off readable` turns all of this off: the old badges, glyphs, helmets and roof plaques come back. Use it for before shots.
- Capture staging: `-battle fbreadable` (`server/sim/devReadableScenario.js`, `tools/fb-shots.mjs --scenario=readable`, `GameBootstrap.FeedbackShots.cs` `Want("readable")`).
  - It stages a big three-sided combined-arms fight and the shots at 7 zooms, a perf log per zoom and 8 counter-tag shots.
  - It also stages three facilities at levels 3, 2 and 1 on your base, with badge shots from two sides plus close, fade and far views.

## Perf

Measured on 2026-12-23 in the `fbreadable` battle (player `player_units2`). Each row gives the FB-SHOTS perf line with the lane on, then with `-perf-off readable`.

| Zoom | fps on / off | Unit build on / off |
|---|---|---|
| 6 | 56.5 / 56.2 | 10.6 / 10.7 ms |
| 22 | 55.5 / 54.0 | 12.0 / 12.1 ms |
| 38 | 107.4 / 107.7 | 1.05 / 1.21 ms |
| 70 | 133.6 / 134.2 | 0.47 / 0.43 ms |
| 140 | 137.5 / 140.8 | 0.45 / 0.43 ms |

The icons, rings and badges cost within the run-to-run noise at every zoom. Zoomed out, the merged icons cut instances, from 110 to 65.

## Tests

- `npm test`: 808 tests, 807 pass, 0 fail (1 skipped), with the new `test/readable-upgrade-sync-2026-12-23.test.js`, which has 3 tests.
- Unity EditMode: run with the vehicles lane's final test pass (see the units and effects report).
- Player build `units2` (2026-12-23): 0 script errors. The first build had a shader error: `UnitIcon.shader` called `SRGBToLinear` without including core `Color.hlsl`, so the icons did not draw. The include is now added, and the rebuild compiles every shader cleanly.
- Captures in `D:\Projects\se_scratch\fb\readable_shots\after2` and `\before`:
  - map icons by type in team colour at operational and strategic zoom, with merged groups;
  - soft team rings at mid zoom;
  - upright chevron badges over the level 1 to 3 facilities, from both sides.

- Final vehicles-lane pass (2026-12-23, after the HE, body cam, readable and Mire commits): `npm test` 822 tests, 821 passed, 0 failed, 1 skipped. Unity EditMode under the build and editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\vehicles_logs\editmode_final.xml`).

## Release notes

- Zoomed out, units turn into clear military map icons by type in their team's colour, and close groups merge into one icon with a count. Selected units keep their ring.
- At mid zoom, each unit has a soft team-coloured ring on the ground, so you can tell sides apart without cartoon colours on the vehicles.
- Infantry helmets now wear a muted field-paint team tint instead of a bright glossy colour.
- Fixed: an upgrade line's cost, time and description in an open upgrade ring now update the moment a level finishes, instead of showing the level you had just bought.
- Fixed: units that change hands no longer gain or lose upgrades or veterancy when their former building finishes research, including after loading a save.
- Building levels now show as a small upright badge with one chevron per level above upgraded facilities. It always faces you, never clips into roofs, and updates when an upgrade completes.

## Handoff

The lane was wound down on 2026-12-23 with the user's move to 3 agents. The vehicles agent continues from `fb/readable`.

**Done.**
- All the development above is done.
- The server changes are verified: `npm test` is green, and the new test reproduces mismatch 2 and passes with the fix.

**Update, 2026-12-23 (vehicles agent).** Everything below is now verified in the player: see Perf and Tests. The counter-tag plating was dropped, because feature/unity-client removed counter tags.

**Not verified in the player at wind-down** (the C# scripts compile: the player build's script compilation passed with no errors, readable_build1.log):
- zoom icons and team rings;
- infantry helmets;
- the client half of the upgrade-icon sync (`RadialMenu.cs`, `Hud.BaseMenu.cs`);
- the facility level badges and anchors (`FacilityAnchors.cs`, `UnitRenderer.RankBadges.cs`, `LevelDressing.cs` `RankMark`/`RankAnchorOf`, UnitIcon shader frame 4).

**Upgrade-icon mismatches found.** Items 1 and 2 under Changes are fixed. Item 3 was checked and found consistent.

**Files.**
- `Runtime/Military/UnitRenderer.Icons.cs`, `UnitRenderer.RankBadges.cs`, `UnitRenderer.Readability.cs`, `UnitRenderer.Casualties.cs`, `UnitRenderer.cs`
- `Runtime/Resources/Shaders/UnitIcon.shader`
- `Runtime/Cities/FacilityAnchors.cs`, `CityRenderer.LevelDressing.cs`
- `Runtime/UI/RadialMenu.cs`, `Hud.BaseMenu.cs`, `Hud.Counters.cs`, `Hud.cs`
- `Runtime/Resources/UI/SE.Hud.uss`, `SE.uss`
- `Runtime/Core/PerfFlags.cs`, `Runtime/App/GameBootstrap.FeedbackShots.cs`
- `server/sim/actionUnitUpgrades.js`, `persist.js`, `devReadableScenario.js`, `actionGame.js`
- `tools/fb-shots.mjs`, `test/readable-upgrade-sync-2026-12-23.test.js`

**Next steps.**
1. A player built from a9ebc80 is at D:\Projects\se_scratch\fb\player_readable\ShatteredEmpires.exe (Unity exit 0, no compile errors; log D:\Projects\se_scratch\fb\readable_build1.log). Rebuild under BUILD_LOCK after any change.
2. Run the captures:
   - after: `node tools/fb-shots.mjs --player=<exe> --out=D:\Projects\se_scratch\fb\readable_shots\after --scenario=readable`
   - before: the same with `--perf-off=readable` into `...\readable_shots\before`.
3. Look at the shots and tune:
   - icon fade 17–32, icon size 21 px, pools 6.5–11 (statics in `UnitRenderer.Icons.cs`);
   - badge fade 14–20 and size 17 px (`UnitRenderer.RankBadges.cs`);
   - helmet mix 0.62 (`HelmetPaint`).
4. Run the stress A/B:
   - `ShatteredEmpires.exe -mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -perf-out X.json -stress-quit`
   - then the same with `-perf-off readable`.
   - The FB-SHOTS perf lines in the capture log give the unit build time per zoom.
5. Run Unity EditMode once.
6. Tell artaudit where the anchors live (`FacilityAnchors.RankBadge`).

**Perf and shots.** None measured or taken yet. The expected cost is small:
- one instanced draw for the icons (at most 4,096 instances, only at zoom 17 and above);
- one draw for the team rings;
- one draw for the badges (at most 512);
- an O(units) hash pass inside the existing unit loop.

Shot folders, still empty: `D:\Projects\se_scratch\fb\readable_shots\before` and `\after`.
