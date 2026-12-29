# Lane rcpolish — progress (2026-12-28b)

Branch `fb/rcpolish` from b0ce695c (all lanes merged). The pre-release check's open items
(`D:/Projects/se_scratch/fb/rc_shots`, `rc_rec`, `rc_logs`).

## Items

1. **Storm card over placement hints — DONE.** The hurricane card showed anywhere under the storm's cloud and followed the
   cursor, covering "Click to place · Ctrl+drag for a line". Now it shows only over the storm's centre (a hurricane's eye,
   within max(2.6, radius × .2) of the centre; `StormSystems.CentreDistance`, `WeatherPresenter.SystemInfo`) and never
   while any tool is armed (`Commander.Current != Select`: build, road, bridge, trench, rally, target).
   Files: `Effects/StormSystems.cs`, `Effects/WeatherPresenter.cs`, `UI/Hud.HoverCard.cs`. A storm with no system centre
   (a plain field storm) now shows no card at all. Verified live (sandbox seed 3): `rcpolish_shots/storm_placement_hint.jpg`
   (bunker ghost in the storm rain, hint visible, no card).
2. **Zero-length road message — DONE.** A road clicked on one spot (every point in one hex) now says "Pick a second point
   for the road, or drag along its route." (code `single`) instead of "That route already has an
   operational paved road…". `server/sim/actionEconomy.js` (roadBuild); test in `test/infra-2026-12-28.test.js`. Verified live:
   `rcpolish_shots/road/road_single_point.jpg` (the first, longer wording was cut off by the toast, so it was shortened).
3. **Rivers end square on open grass — DONE (drawing only).** The server's rivers start at springs inland (procMaps) and
   the ribbon (`Terrain/ChunkMeshJob.cs`) had only a rounded tip over 10 % of the first reach, so a spring looked cut off.
   A river's first reach (no channel upstream) and a reach that ends on dry land now narrow over the whole reach (to 18 %),
   the water thins to nothing (depth → 0: WaterSurface.shader's coverage fades it into the ground), the wet margin stays a
   little wider than the water (a damp, marshy head) and closes into dry ground at the tip. Navigation, the server's river
   hexes and widths are unchanged. Shots: `rcpolish_shots/pairs/river_spring_before_after.jpg`,
   `rcpolish_shots/terrainlook/tl_relief_0_low.png`.
4. **"Mirefen Gap" — DONE.** Renamed "Tarfen Gap" (its central city "Tarfen") in `server/sim/mapCatalog.js`, the menu's
   offline catalogue (`UI/MainMenu.cs`) and `docs/maps/CATALOG.md`. The map id `mirefen_gap` stays (saves, tests, previews).
5. **HQ roof SAM — VERIFIED, no fix needed.** `HeadquartersAaMount` (authored HQ) and `HeadquartersTierDressing` (recipe HQ) draw
   `Def_aa_head2` / `Def_aa_head3` at defence level 2 / 3; those are the rebuilt SAM launchers (defpass3). The centre-turret
   upgrade (Gun ≥ 1) takes the mount with the anti-tank gun heads, as designed. Staging `fbsamroof2` / `fbsamroof3`; shots
   `rcpolish_shots/samroof/rc_samroof_l{2,3}_{tactical,close,back,low}.png` show the launcher on the roof.
6. **Construction sites give no vision — VERIFIED.** Staging `fbsitefog` / `fbsitefogdone` (fog on: a guard post
   site 40 % built out in the fog, then finished): `rcpolish_shots/sitefog/rc_sitefog_before_tactical.png` (site still
   in fog) vs `rc_sitefog_after_tactical.png` (fog lifts once it is finished).
7. **Tree through the SAM site's berm — DONE.** The tree-free disc round a finished field defence reached only its blast
   ring (aa_battery: .51); it now covers the drawn extent (`VisualExtent`, plus .12 for the SAM site's and the artillery
   post's dump and net) plus a canopy's overhang (.3): aa_battery .82. `Cities/CityRenderer.DefenceSlots.cs`. Shot:
   `rcpolish_shots/construct/cons_def_aa_battery_100_close.png` (before: `rc_shots/construct/` same name).
8. **Version stamp — FIXED (menu, telemetry).** tools/release.ps1 builds with `-buildId <sha> -buildVersion <version>` and
   rewrites `build_id.txt` (build, version, date) in the release ZIP, so a release's crash reports already send the
   release's version (`ClientTelemetry.Version` = `ReleaseNotes.CurrentVersion` = build_id.txt version=). But the main menu
   showed `v{Application.version}` (the bundle version, always "1.0"), even in releases. Now the menu shows the stamped
   version ("v0.18.1 · Windows preview · build <sha>"); a local build without a version stamp says "Development build ·
   build <sha>", and its telemetry and crash reports say version "dev" instead of "1.0". The build stamp is the HEAD the
   player was built from (BuildScript `git rev-parse --short=7 HEAD`; "c652212" in the check was the HEAD of those builds:
   rc_logs/build1.log and build2.log say `build_id.txt = c652212`, build3.log `d860d4d`). Application.version stays "1.0"
   (Steam lobby matching and the hosted server's APP_VERSION use it).
9. **Black Tide on the walls clip.** Why the check's attempt failed: the `fbwalls` staging clears every unit (your army
   too) and orders a hostile rifle squad and tank into the city. In a Black Tide match the only hostile civ is the Black
   Tide's, so they were its units; the level 1 gate turrets did not stop the tank, it broke a gate and killed the HQ in about
   a minute (a 104-hex seed-3 probe: HQ 1450 → 0 by t=105 s, wave 1 at t=75 s). New staging `fbwallstide`: your Tier III base
   with reinforced walls and perimeter level 3, an army inside the wall (3 tanks, 4 rifle squads, mech infantry, an AA
   vehicle, a mortar), and the tide poured ~17 out beyond one wall (it reaches the army's line in ~10 s and breaks on the wall
   at ~40 s); a dev task keeps the wall pieces above a third, the HQ above 60 % and the army above half for 90 s. Clip: `D:/Projects/se_scratch/fb/rc_videos/black_tide_walls.mp4` (33.5 s, 1280x720 H.264,
   AAC 48 kHz stereo, 6.8 MB; real game mix recorded with -mix-rec; the tide reaches the wall at ~0:13).

## Release notes

### Interface
- The hurricane card now appears only when you point at the storm's eye, and never while you are placing something, so it no longer covers the placement hints.
- Clicking a road on one spot now asks for a second point instead of saying the route already has a road.
- The main menu shows the game's release version (it said v1.0).

### Visuals
- Rivers no longer stop square on open grass: a spring narrows to a thin trickle that fades into damp ground.
- Trees no longer grow through a SAM site's berm, camouflage net or radar mast.

### Fixes
- The map Mirefen Gap is now Tarfen Gap.
