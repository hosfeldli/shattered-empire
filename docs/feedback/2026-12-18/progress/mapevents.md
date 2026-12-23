# mapevents: map events that change plans

Lane `fb/mapevents`. Round 4 item: occasional, telegraphed, deterministic map events in normal matches.

Status: **done**. The three events, the lobby option, save/restore, the wire format, the AI hooks and the client presentation are all in. Captures and test results are listed below.

## What changed

### Simulation (server/sim)

**`mapEvents.js` (new)** holds the scheduler and the three events.
- **Seeded.** State lives in `game.mapEvents` (GAME_LATE), with its own mulberry32 stream (`seed ^ 0x3ea7e5`). Gameplay RNG is untouched, so a match with events off plays exactly as before.
- **Timing.**
  - The first event is due at 600–750 s.
  - After that, the gap is 330 s / sqrt(map width / 128), ±22 %, shrinking to 70 % over the next 50 minutes. So a 128 map gets one about every 5½ minutes, and a 256 map one about every 4 minutes.
  - The kind is drawn with weights. An event is never the same kind twice running. If no site can be found, it retries 75 s later.
- **Off for** the lobby option `mapEvents: off`, Blight (`game.horde`), tutorials, the sandbox (unless the fbmev scenario forces one), and games with fewer than two civs.

**Storm front**
- Warned 45 s ahead, then live for 120 s.
- It covers a disc of radius 16 + 6·size around a contested point. The whole map is covered with chance .25/√size.
- `stampStorms` hooks `Weather.step` through a new `weather.stamp` callback. It writes cloud/rain/storm into the weather cells, ramping in during the warning and fading over the last 15 s. The storm value stays at .46, under the existing .5 "stormy" threshold, so the weather's own rules (vision, AA) are unchanged. Only aircraft are affected, through `stormGrounds`.
- The client's existing weather renderers (clouds, rain, darkening, lightning) therefore show the front with no new client code. StormClouds.cs was not edited.
- **`actionAir.js`:**
  - Aircraft cannot take off from a pad under the storm.
  - Airborne aircraft under it are sent home, every 5th tick per aircraft, with one throttled notice to a human owner.
  - Landing is still allowed.

**River flood**
- Warned 40 s ahead, then live for 150–210 s.
- It picks a ford: the lowest narrow river hex (no road, no lake, no bridge, not by a headquarters) within 40 hexes of a contested point. The flood is the river hexes within 3 of it (4 on large maps), and needs at least 3.
- **`actionNavigation.js`:**
  - New `setFlood(tiles, on)` marks the tiles in `nav.flood` (NAV_LATE).
  - `costRaw` returns Infinity for flooded tiles, and roadOnly treats them as blocked.
  - `invalidateTerrain` runs for the tiles, and the change goes into `changeLog`, so cached paths and stuck ladders replan.
- At flood start:
  - Units standing on a flooded tile are moved to the nearest standable tile.
  - Goals on the flood are moved off it.
  - Units whose path crosses the flood get `replanWant = 2`.

**Supply drop**
- Warned 30 s ahead, live up to 150 s.
- Lands at a contested point: roughly midway between two hostile sides' field armies (or headquarters, if their armies are at home), on ground both can reach, never within 8 hexes of a headquarters.
- Contents: materials, 240 + 60 per minute past minute 10, capped at 840. Three drops in ten are energy instead, at .4× the amount.
- It is a normal material cache (`drop: true`) with reach .9 and a crew cap of 5. `actionEconomy.cacheStep` stops collection while units of two teams stand on it (`contested`). Otherwise up to 5 units per owner collect 5/s each, as with ordinary caches.
- When it ends it is removed. The log records the taker, the teams that reached it, seconds contested, and the combat damage dealt within 9 hexes while it was live.

**Wire.**
- The 1 Hz econ message carries `mev`: one short array per active event, `[id, kind, phase, secondsLeft, x, z, …]`.
- The tail is the radius for a storm (0 = whole map), the tile ids for a flood, and `amount, energy, contested, cacheId` for a drop.
- Usually empty. At most ~12 numbers per event.

**Save/restore.** `persist.js` saves `serializeMapEvents` (RNG state, schedule, active list, log) in the action block. `restoreMapEvents` restores it and re-applies flood tiles to nav. The determinism check matched: the probe saved mid-event, restored, and the next 60 s matched exactly.

**Lobby.** `matchRules.js` gains `mapEvents: on | off` ("Map events"). `on` is the default and is not stored. `describeRules` lists "Map events off".

**AI (`actionAIEvents.js`, new).** It is wired with one call after `planActionAI` in `runAI`, so the aimatch lane's actionAI*.js files stay untouched.
- **Storms.** Airborne aircraft whose mission point lies under a live storm, or one due within 20 s, are recalled before they are grounded out in the field.
- **Drops.** When the crate is live, or lands within 15 s, the AI counts its armed ground units within 18 hexes against seen enemies within 9 (attack × health).
  - It needs at least 2 units, and its strength must be at least 1.3× the enemy's + 4.
  - If so, it sends a squad of max(6, foes + 2): idle units first, then the nearest. They collect if the crate is visible, otherwise they assault-move to it.
  - It re-orders at most every 12 s.
- **Floods.** These need no AI code: nav cost and replans route around them.

**Feedback scenario.** `devFeedbackScenario.js` `stageMapEvents` (`-battle fbmev` / `fbmevoff`) stages three things:
- a ford with a mixed column ordered across it;
- two rifle squads at a drop site;
- two helicopters patrolling into a storm.

`fbmev` forces all three events, and `fbmevoff` is the same staging with no events. `tools/fb-shots.mjs` gains `--scenario=mev|mevoff`.

### Client (unity/Assets/ShatteredEmpires)

- **Protocol.**
  - `Messages.cs` and `ProtocolDecoder.cs` add `MapEvents` (the `mev` array).
  - `Session/MapEventRecord.cs` (new) parses it into pooled records.
  - `ClientSession` keeps `MapEvents` and a revision counter.
- **Banner.**
  - `Hud.Shell.UpdateDominance` uses the existing top banner when no nuke banner is up: "STORM FRONT · AIRCRAFT GROUNDED IN 0:32", "FLOOD WARNING · CROSSING CLOSES IN …", "SUPPLY DROP · LANDS IN …", "SUPPLY CRATE DOWN / CONTESTED · …".
  - The text is rebuilt only when the code changes.
  - Server notices also go to the event log.
- **Minimap** (`Minimap.EventsOverlay`, drawn in `GameBootstrap.MapEvents.cs`):
  - Storm: a dark disc with a ring, a countdown arc and a no-fly mark. A whole-map storm gets a rim ring instead.
  - Flood: waves over the ford with an arc.
  - Drop: a crate square with an arc, pulsing while warned or contested.
  - The overlay is only marked as animating while events exist.
- **Ford water** (`GameBootstrap.MapEvents.cs`).
  - One pooled mesh of hex fans per flood, drawn with the existing `RenderResources.WaterSurface` material (vertex alpha = depth, running-water flag). This is the same path the river uses, so no shader was edited.
  - The level rises to half over the warning and to the banks when live, then falls over the last 12 s.
  - It is rebuilt at 10 Hz, only while a flood exists, with pooled churn rings near the camera.
- **Drop crate.** It is the normal cache pickup, plus pooled orange signal smoke (`EffectsRenderer.SignalSmoke`) every .25 s while the drop is near the view.
- **Storm darkening.** This comes through the existing weather fields from the server (see above).
- **Lobby.** `MainMenu.Blight.cs` adds a "Map events: On / Off" row for normal matches (hidden for Blight). `GameActions.MatchRulesOptions.MapEvents` carries it.
- **FeedbackShots.** New `mev` group: warning UI, ford rising, drop warning, ford flooded, drop crate, live UI, the storm close and far, and the column's detour. It also logs fps.

## Visual polish pass (2026-12-23, branch fb/mapevents-polish)

The coordinator reviewed the captures and asked for changes to the flood water and the drop smoke. The storm was fine as it was.

**Flood water** (new `Resources/Shaders/FloodWater.shader`, plus the mesh in `GameBootstrap.MapEvents.cs`; WaterSurface.shader and Water.shader are untouched)
- **Fitted to the flooded hexes.**
  - Each hex is a fan over its true outline: 6 corners and 6 edge midpoints at radius 1. Before, it was a circle of radius 1.25, which reached about 25 % past the tiles, so tanks on the dry bank looked like they were wading.
  - Corner heights are shared between the flooded hexes that meet there, so the water is one continuous sheet.
  - Each vertex carries how far it is inside the flood: 1 inside, 0 on the outline. The shader fades the margin over the outer hex and breaks it with two octaves of noise, so no polygon outline shows.
- **Real floodwater.**
  - Muddy brown-green: shallow silt colour, darker and greener with depth, with drifting silt swirls.
  - Opaque where deep (≥ 93 % at the river channel), so the river ribbon underneath is hidden. Almost clear at the margin.
  - Dull sky reflection and glints, rain rings in rain, a thin dirty scum line near the edge, and sparse froth streaks.
  - The water now stands 0.3 above the bed and 0.1 above the bank, so tree bases standing in it are hidden under opaque water, which draws a waterline at the trunk.
  - It is drawn after the river ribbon (queue Transparent-40), and the ribbon still shows faintly where it enters through the clear margin.
- **Wet bank band.** A second material of the same shader multiplies the ground darker and browner in a band from 0.35 inside the water to 0.55 outside, draped on the terrain (5 samples per outline edge). It follows the rising level.
- **Cost.** Two dynamic meshes (about 13 vertices per hex for the water and 12 per outline edge for the bank), rebuilt at 10 Hz only while the level moves, and two draws.

**Supply-drop smoke** (`EffectsRenderer.MapEvents.cs`)
- **Before:** one puff every 0.25 s that grew 0.6 a second to house size.
- **Now, a signal-flare column:**
  - At the crate, a small, bright, dense orange source puff that is slightly self-lit.
  - Above it, a thin plume, about 8 puffs a second. Each starts 0.045 wide, grows 0.13–0.17 a second and lives 5–6.6 s, rising about 2–3 hexes.
  - It billows wider and paler toward the top, and leans downwind through the wind drift and the particle shader's smoke shear.
  - Opacity is 0.3, so the fight under it stays readable. About 50 live particles per drop.
- The optional parachute or landing moment was skipped, as the coordinator asked.

Captures: see below. `mev_after_*` in the earlier "after" folder is the before state for this pass.

## Turret choice and upgrade pass (2026-12-23, branch fb/mapevents-polish)

The user asked: "Improve the turret choice and upgrade experience. There are sandbag placements that never become turrets but are clickable, which is confusing."

**What was wrong.**
- A base perimeter is six positions. Slots 1–4 are sandbag barricades and slots 5–6 are machine-gun turrets (`fortifyBase`).
- Clicking a sandbag position opened the perimeter wheel, which only listed the two turrets and the centre turret. `upgradeBuilding` refused with "Sandbag positions have no upgrades". So four clickable placements could never hold a turret.
- A first version of the fix also turned up a real never-usable case. Sandbags may stand on a road, but turrets never may, and on the test map slot 1 sat on the base street. The spot search now handles this (see below).

**Server (fix: every clickable placement is buildable)**
- New command `perimeterTurret { id }` (`actionBases.sandbagTurret`). It rebuilds a perimeter sandbag position as a perimeter turret that keeps its slot.
  - It needs a Tier II base. Cost 110 materials and 30 energy, built in 22 s (`PERIMETER_POST` in baseMenuDefs.js, in the ruleset as `perimeterPost`).
  - The new turret then chooses its path and deepens it exactly like the two built-in turrets (`perimeterUpgrade`, the same costs).
- `sandbagTurretSpot`: the turret stands where the sandbags were. If that spot is on a road or blocked, it uses the nearest spot on the perimeter ring (the bearing swung by up to 0.5 rad, radius 2.6–4.0) that is off the road, standable and clear of the other perimeter pieces.
- `sandbagTurretBlock` gives the reason a position cannot take a turret now: not yours, still building, Tier I base, busy, or no room. The command and the tests share it.
- If a converted turret is destroyed, `fortifyBase` rebuilds sandbags there, as before.
- `upgradeBuilding` on a sandbag position now points to the turret: "A sandbag position is upgraded by building a turret on it (Tier II base)."
- **Ruleset.** Each perimeter path gains `role` and `counters`:
  - Anti-air: helicopters, gunships, jets and drones.
  - Anti-infantry: squads, crews and light trucks.
  - Anti-vehicle: tanks, armoured cars and other vehicles.
  - `perimeterGain` (+30 % health, +25 % damage and +0.35 range per level) is what the building levels already do (actionUpgrades.structureDamage/structureRange, setLevel). Only the client reads it.
- **AI.** It does not convert sandbags; that was outside the scope. It already upgrades any perimeter turret, including converted ones (actionAIUpgrades).

**Client (existing HUD: the radial wheel and its side card, the hover card; no new styles)**
- **Clicking a sandbag position** opens a wheel titled "Sandbag position N · base". Its first wedge is "Build a turret on sandbag position N", showing cost and time.
  - It is locked with "Requires a Tier II base" until the base is Tier II, and takes two clicks once it is.
  - The side card lists the three paths with what each counters.
- **Path choice:** each card gives the role and what it counters, and the side card gives the level I stats (health, damage, range) and the three levels.
- **Upgrade wedge:** the centre reads "Turret 5 · II → III: <the new ability>". The side card shows "Now II: health · damage · range" and "Next III: <ability>" with the new numbers.
- **Field defenses' era level** (watchtower, bunker, AT and AA emplacements, artillery) shows the same current-against-next numbers on the side card.
- **Hover card:** a sandbag position says "click to build a turret on it", or "takes a turret at a Tier II base". A perimeter turret names its path and what it counters, or says "click to choose its path".
- **The turret you clicked** comes first in the perimeter wheel, numbered by its position.
- **The model** changes with each upgrade through the existing upgrade kit (CityRenderer.UpgradeKit.cs): the head by path and level, the grenade box, searchlight, radar and missile box, the level badge and the blast-block ring. A converted sandbag position becomes a full turret model. The sandbag meshes are untouched; the artaudit lane owns them.
- **Before shots:** `-perf-off turretui` turns off the new wedge, cards and hover roles.

**Tests:** test/perimeter-sandbag-turrets-2026-12-23.test.js (6 tests):
- the slot layout;
- the Tier II refusal and the ruleset fields;
- every sandbag converting, keeping its slot, then taking a path and an upgrade;
- the refusals (not yours, not a sandbag, busy, funds, the upgradeBuilding message);
- save and restore;
- on five maps, every perimeter sandbag position of every starting base finding room for a turret.

**Captures:** `fbturret` / `fbturretoff` staging and the `turret` shot group (`node tools/fb-shots.mjs --scenario=turret|turretoff --only=turret`). See Captures below.

## Sim results

Probe: `D:/Projects/se_scratch/fb/mapevents_sims/probe-match.mjs` (AI-only matches, events on vs off, same seed).

| seed / map | events | match end | events fired (first) | drops: teams reached / fight dmg near crate |
|---|---|---|---|---|
| 1 · 2p 128 | on | 40:07 domination | drop, storm, drop, flood (12:02) | 2 teams / 587; 1 team / 4443 |
| 1 · 2p 128 | off | still going at 45:00 | — | — |
| 2 · 2p 128 | on | still going at 45:00 | storm, drop, storm (whole map), flood, drop (11:51) | 2 teams, 73 s contested / 5480 |
| 2 · 2p 128 | off | 41:19 domination | — | — |
| 3 · 2p 128 | on | still going at 45:00 | flood, drop, storm, flood, drop (12:37) | 2 teams / 1746; 1 team / 0 |
| 3 · 2p 128 | off | still going at 45:00 | — | — |
| 4 · 2p 128 | on | still going at 45:00 | drop, storm (whole map), drop, flood, drop (11:06) | 2 teams / 115; 1 / 6024; 2 teams / 9565 |
| 4 · 2p 128 | off | still going at 45:00 | — | — |
| 1 · 4p 192 | on | 3 alive at 50:00 | storm (whole), flood, drop, storm, drop, storm (11:02) | 3 teams / 114; 3 teams / 545 |
| 1 · 4p 192 | off | 3 alive at 50:00 | — | — |
| 2 · 4p 192 | on | 3 alive at 50:00 | flood, storm (whole), drop, flood, storm, drop (11:46) | 1 team / 0; 1 team / 694 |
| 2 · 4p 192 | off | 3 alive at 50:00 | — | — |

- **Timing.** No event fired before minute 10; the earliest was 11:02. Matches see 4–6 events in 45–50 minutes. 2-player 128 maps got one about every 5½ minutes, and 4-player 192 maps one about every 4½.
- **Match length.** There is no systematic change. One seed ended earlier with events on, one ended later, and the rest ran the full length either way.
- **Fights.**
  - Drops are the event that makes fights. 9 of 13 drops were reached by two or more teams, and most saw hundreds to thousands of damage dealt within 9 hexes while the crate was down.
  - Every drop was claimed by an AI; none expired untouched.
  - In every drop, at least one AI committed a squad (`aiPlan.mevDrop`), and in 7 of 13, two or more AIs did.
- **Storms.** On average 0.01–0.09 aircraft were airborne inside a live storm. These are aircraft already on the way home when the front broke. Without the recall, sorties into the storm footprint would be grounded wherever they were.
- **Floods.** These rarely coincide with fights, as expected. They make armies take another crossing for ~3 minutes.
- **Sandbox staging (fbmev, seed 3).**
  - The column took the long way around the 5-tile flood, and no ground unit stood on a flooded tile once it began.
  - Both helicopters were grounded and returned to base.
  - The two squads emptied the 600-material crate in about 60 s.

## Captures

`node tools/fb-shots.mjs --scenario=mevoff|mev --only=mev`, using a player built from this branch (`D:/Projects/se_scratch/fb/player_mapevents`). Shots are in `D:/Projects/se_scratch/fb/mapevents_shots/before` and `/after`, named `mev_before_*` and `mev_after_*`. Both runs use the same staging, seed 3, 1920×1080, high quality.

- **`warn_ui` / `live_ui`**: the top banner ("STORM FRONT · AIRCRAFT GROUNDED IN 0:05", then "SUPPLY CRATE DOWN · 3:46 LEFT" with the materials left), the event notices in the log, and the minimap marks.
- **`ford_rising` / `ford_flooded`**:
  - Before: the narrow river with the column driving straight over the ford.
  - After: the ford floods out to its banks under rain, and the column stops on the bank and turns away.
- **`drop_warn` / `drop_crate`**: the crate with its orange signal smoke and the claim ring, with the rifle squads collecting it.
- **`storm_op` / `storm_far`**: the darker, rainy storm area with clouds along the edge (the existing weather renderers fed by the stamped cells). The before shots show clear skies and the helicopters still flying.
- **`column`**: the vehicle tracks bending around the flooded ford.

**Frame rate** (FB-SHOTS perf lines, same machine, other lanes building at the same time):
- Ford, tactical zoom: 72.5 fps before, 62.6 after. The after scene adds rain, flood water and smoke.
- Storm, operational zoom: 61.1 fps before, 56.0 after.
- Particles peaked at about 3.7k live, with 0 skipped.

## Tests

- **`npm test`**
  - Before the merge: 778 of 779 passed, 1 skipped, 0 failed. The load test also passed.
  - After `git merge feature/unity-client` (2ba991b): 804 of 805 passed, 1 skipped, 0 failed. The load test passed again.
- **Unity EditMode** (batch, this lane's project, before the merge): 15 of 16 passed, 1 ignored, 0 failed. The player build from this branch compiled with no errors.
  - Not rerun after the merge. Shoreline reserved the build lock (BUILD_NEXT) for about 1.5 hours.
  - The merge changed only one C# file, GameBootstrap.FeedbackShots.cs. It was a two-line conflict: adding the fbmev/fbmevoff keys next to fbfx/fbruins. Rerun EditMode at final verification.
- **Probes** (`D:/Projects/se_scratch/fb/mapevents_sims/`):
  - `probe-stage.mjs` stages the fbmev sandbox: the column detours, the helicopters are grounded and the drop is collected. Its save/restore determinism check passed ("restore same true") both before and after the merge.
  - `probe-match.mjs` runs the on/off matches in the table above.

## For the lead: merge and verification

- **Shared files with small edits:**
  - Server: actionGame.js (import, GAME_LATE key, setup call, scheduler task, one AI call, the econ `mev` key, scenario branch), actionNavigation.js (NAV_LATE `flood`, `setFlood`, two cost checks), actionAir.js, actionEconomy.js (drop cache rules), weather.js (`stamp` hook), persist.js, matchRules.js.
  - Client: Hud.Shell.cs, Minimap.cs, ClientSession.cs, GameBootstrap.cs, MainMenu.Blight.cs, GameActions.cs.
- **No new unit keys.** Nothing was added to UNIT_KEYS.
- **Play Mode check.** Run `-battle fbmev`, or `node tools/fb-shots.mjs --scenario=mev`. Look for:
  - the banner;
  - minimap marks (a storm disc, flood waves, the crate);
  - darker skies and rain over the storm;
  - ford water rising at 0–5 s;
  - orange smoke on the crate;
  - helicopters heading home.
- **Normal match check.** Map events appear only after minute 10. Use the dev console or a long AI match.
- **Tests to run:** `npm test` (matchRules, persist and snapshot suites), plus Unity EditMode.

## Release notes

Gameplay
- Map events: after the tenth minute, storm fronts, river floods and supply drops now shake up normal matches. Each is announced ahead of time, shown on the minimap and the top banner, and can be turned off in the lobby. Blight matches have none.
- Storm fronts darken the sky over part of the map, or all of it, for about two minutes. Aircraft caught under one return to base, and none can take off beneath it. You get 45 seconds of warning.
- River floods close a ford or shallow crossing for about three minutes. The water rises during a 40-second warning, units on the crossing step clear, and armies route around it until the water goes down.
- Supply drops land a crate of materials or energy on contested ground, marked by orange smoke. Units standing on it collect it; if two sides stand on it, nobody does. Later drops are worth more.

- Every perimeter sandbag position can now become a turret: click it at a Tier II base to build a perimeter turret there, which then picks anti-air, anti-infantry or anti-vehicle like the others. Before Tier II the button says what it needs.

Interface
- Turret choices now show each path's role and what it counters, with its health, damage and range. Upgrades show the current level against the next, and field defenses show what their next level adds.
- Hovering a perimeter position says what it can become; the turret you click comes first in the perimeter menu.

Visuals
- Floods now look like muddy floodwater that fits the flooded crossing, with soaked, darker banks, and no longer spills onto dry ground. Supply drops send up a thin orange signal-smoke column that drifts with the wind.

AI
- The AI recalls aircraft from storm fronts before they are grounded, and fights over supply drops it is close enough and strong enough to take.

## Handoff (2026-12-23, lane wound down)

Branch `fb/mapevents-polish` (commits 7bdded3, 5fc5962, merge 9be1b81 with feature/unity-client, plus this doc commit). Not pushed.

**Status: WIP. The client C# from the turret pass has never been compiled, and nothing from either pass is visually verified.**

**Flood and smoke polish: code done, the last tweaks not captured**
- One build was captured (player_mapevents2): mev_after_* in `D:\Projects\se_scratch\fb\mapevents_shots\polish`.
  - The smoke column was good.
  - The flood was fitted to the tiles but too grey, with a wide whitish scum band and a hard-edged, dark bank wedge.
- Fixes since then, not captured: browner colours, a narrow scum line, the bank fading to 0 at its outer edge, and a lighter wet multiply (.66).
- Files:
  - `Runtime/Resources/Shaders/FloodWater.shader`
  - `Runtime/App/GameBootstrap.MapEvents.cs` (BuildFloodMesh, the bank strip)
  - `Runtime/Effects/EffectsRenderer.MapEvents.cs` (SignalSmoke)
- Next: build, then run `node tools/fb-shots.mjs --player=<exe> --out=D:/Projects/se_scratch/fb/mapevents_shots/polish2 --scenario=mev --only=mev`. Compare with `...\mapevents_shots\after` (pre-polish) and `...\before` (events off).

**Turret slots and upgrade UX: server done and tested; client written but not compiled**
- **Findings:**
  - Perimeter slots 1–4 are sandbag barricades and slots 5–6 are city_turrets (fortifyBase).
  - The sandbags were clickable (they opened the perimeter wheel), but no command could ever turn one into a turret. upgradeBuilding refused them outright.
  - Sandbags can also sit on a road, where a turret may not stand. On seed maps slot 1 often lands on the base street, so a naive in-place conversion fails with "no room".
- **Server fix (tested, 6/6 in `test/perimeter-sandbag-turrets-2026-12-23.test.js`):**
  - New `perimeterTurret {id}` command: Tier II base, 110 materials and 30 energy, 22 s.
  - Code is in `actionBases.js` (sandbagTurret, sandbagTurretBlock, and sandbagTurretSpot with its ring search off roads).
  - `PERIMETER_POST`, `PERIMETER_LEVEL_GAIN` and the path role/counters are in `baseMenuDefs.js`. The ruleset gains `perimeterPost` and `perimeterGain`.
  - Staging scenarios `fbturret` and `fbturretoff` are in `devFeedbackScenario.js` (stageTurrets).
- **Client (never compiled):**
  - New `Runtime/UI/Hud.TurretChoice.cs`. Its .meta is not created yet; Unity makes it on import, so commit it then.
  - Edits in Hud.BaseMenu.cs, Hud.Base.cs, Hud.HoverCard.cs, RadialMenu.cs (FbHoverId), Core/PerfFlags.cs (`turretui`), App/GameBootstrap.FeedbackShots.cs (the `turret` group) and tools/fb-shots.mjs (`turret`/`turretoff`).
- **Next steps:**
  1. Build under BUILD_LOCK (`D:/Projects/se_scratch/fb/mapevents_sims/unity.sh build`) and fix any `error CS`.
  2. Capture `--scenario=turret --only=turret` to `D:\Projects\se_scratch\fb\mapevents_shots\turret_after` and `--scenario=turretoff --only=turret` to `...\turret_before`. Review the wheel_sandbag, wheel_upgrade and wheel_paths shots plus the closeups.
  3. Run `npm test` once (rerun spectator-delta alone if it flakes), then EditMode.
  4. Revert the build side effects in ProjectSettings, SE_URP.asset and the URP global settings, and rmdir an empty Assets/Resources.
- **Not done:**
  - The AI never converts sandbags.
  - Model upgrade visuals were not changed. They already exist in CityRenderer.UpgradeKit.cs and cover converted turrets.
  - The sandbag meshes were left to the artaudit lane.
- The release notes above (Gameplay, Interface, Visuals) are drafted. Ship them only once the client is verified.
