# fb/upgrade1: one upgrade per unit (unique and visible), simpler turret UI, one-click upgrades in the wheel (2026-12-28b)

Lane **upgrade1**, branch `fb/upgrade1` from 0511a9a1 (worktree `D:/Projects/se_scratch/fb/polishmove`, historical name).
Brief: `D:/Projects/se_scratch/fb/BRIEF-1228b.md`. Evidence (before/after shots) in `D:/Projects/se_scratch/fb/upgrade1_shots/`.

## The upgrade picks and why
The user: "Pick unique and visually apparent upgrades that can change gameplay and are useful." Each unit's one upgrade
gives it something new to do (or changes what it counters), never a plain +X%, and shows on the battlefield: its kit on
the model, its own effect, or both. No two units share one. Numbers: `docs/balance/UPGRADES.md`.

| Unit | Upgrade | What changes in play | What you see | Why this one |
|---|---|---|---|---|
| Militia | **Foxholes** | Hold still 4 s and they dig in: half damage from bullets, 40% less from blasts, hard to pin | a spade on each pack | Militia hold the base; this makes them the cheap line that will not break. (Rifle Grenades moved to the technical) |
| Scout Buggy | **Recoilless Rifle** | An anti-tank round every 8 s (50 damage, reach 3.2) | the rifle on the roll bar, its round | The scout can now kill light armour and raid. Detection stays the recon drone's job |
| Technical | **Grenade Launcher** | Three grenades every 6 s, into trenches and bunkers | the launcher on the cab, the lobbed grenades | The infantry raider gets an answer to dug-in squads (was a stat-only Heavy Gun) |
| Engineers | **Power Tools** | Build, dig and repair twice as fast | nothing new on the model (faster building) | Kept: speed is the engineers' whole job; the one exception to "visible" |
| Rifle Squad | **Flamethrowers** | Three men carry flamers: a flame cone, burning ground, the Blight will not cross | flamer soldiers, the flames | Kept (R47) |
| Anti-Armour Squad | **Ghillie Ambush** | Hidden after 4 s still and silent; first volley from hiding +50% | ghillie netting; the squad fades from view | AT teams become tank ambushers; armour has to scout first (was Tandem Warheads, a stat) |
| Mortar Team | **Smoke Rounds** | Every 20 s a smoke round: a 12 s screen over the target; those in it are blind and cannot shoot out | ammo crates by the tube, the smoke screen | The mortar can blind a strongpoint for an assault (was Heavy Bombs, a stat) |
| Special Forces | **Demolition Charges** | A satchel charge every 12 s at a structure or vehicle | grenades on the belt, the charge | Kept |
| Armoured Car | **Smoke Dischargers** | Below 80% health it pops a smoke screen round itself (every 25 s) | dischargers on the hull, the screen | The raider can break contact and escape (was a stat-only HMG) |
| Mechanised Infantry | **Firing Ports** | The squad inside fights from the carrier (MG and a grenade) | gunfire and grenades from the carrier | Kept: a behaviour, not a stat |
| Exo (IFV) | **Active Protection** | Shoots down the next rocket, missile or anti-tank shell every 10 s | a sensor box on the turret, the counter-charge, the warhead bursting short | AT squads stop being a hard counter (was Twin Missiles) |
| Tank | **Reactive Armour** | Tiles cut the next anti-armour hit by 70% (every 8 s) | tiles on the hull, a tile blowing off | Kept; now visibly pops (the user's example) |
| Field Gun | **HE Shells** | Every round bursts: the anti-tank gun hits squads round its target | the bursts | Dual-purpose gun (was Sabot Rounds, a stat) |
| SP Gun | **Star Shells** | Every 20 s a star shell lights 3 hexes round its target for 12 s: your side sees everything there, hidden units too | a flare drifting down under its parachute, the lit ground | Artillery spots for itself and the army (the user's example "a spotter flare"; was Autoloader) |
| Air Defence | **SAM Launcher** | A guided missile at aircraft out to 7 (past its flak) every 8 s | SAM tubes, the launch | Jets meet it before they reach the flak (was Proximity Fuzes, a stat) |
| Repair Drone Team | **Drone Bay** | Three drones aloft, faster relaunch | three drones in the air | Kept |
| Helicopter | **Anti-tank Missiles** | An ATGM beside its rockets | rails, the missile | Kept (turns it into a tank hunter) |
| Warthog | **Hardpoint Rockets** | A rocket at armour on its gun runs | rocket pods, the rockets | Kept |
| Fighter Jet | **Flares** | Decoys the next missile or AA hit every 10 s | dispensers, the flares | Survives SAMs and other jets (was Missile Racks, a stat) |
| Bomber | **Incendiary Bombs** | Bombs set the infantry they catch alight and leave the ground burning | the fires | An area-denial bomber against infantry (was Countermeasures; flares went to the jet) |
| One-Way Drone | **Cluster Warhead** | Bursts into four bomblets round its target | a bigger warhead, the bomblets | The anti-armour drone gets an anti-squad use (was Thermobaric, a stat) |
| Recon Drone | **Thermal Camera** | Detects hidden units within 6, sees further | a sensor ball | Kept: the counter to the new ghillie and foxholes |
| Autonomous Tank | **Over-penetration** | Each slug also hits the next enemy behind its target for 60% | the hit behind the target | Punishes columns and blobs (was Capacitor Banks, a stat) |
| Missile Battery | **Close-in Guidance** | No dead zone (fires at targets right up close), one more missile a salvo | two extra launch tubes | It can defend itself when rushed (was Extra Salvo, a stat) |

## U1. One upgrade per unit, single level: done (picks revised)
The user: "Change the upgrade system so that each unit only has 1 upgrade that has a single level."

**Server**
- `server/sim/baseMenuDefs.js`: R49's `UNIT_UPGRADE_LINES` (4 lines × 3 levels per unit) replaced by `UNIT_UPGRADES`:
  one `{ key, name, kit, desc, mech, w }` per unit (24, engineers included), the picks above. Cost
  `unitUpgradeCost(unitCost, w)` = 1.25 × the unit's cost (× weight, at least 40 Materials); time 30 / 40 / 50 s by tier.
- `server/sim/actionDefinitions.js`: `d.upgrade = { key, name, desc, kit, cost, time, mech }` (was `d.upgrades`).
- `server/sim/actionUnitUpgrades.js`: research without lines or levels (`unitUpgrade`, `ugLevel`, `upgradeMods`). New
  mechanics: `smokeShell` and `star` (afterFire lobs a no-damage shell; `shellBurst` lays the smoke or puts a star shell
  light in `game.starShells`), `aps` (in `incoming`: the next rocket or missile does nothing, event `hit` `ra: 2`),
  `napalm` and `cluster` (`bombAfter`: burning infantry and ground, four bomblets). The reactive armour's hit event gains
  `ra: 1`; the `smoke` event gains `f` (seconds) and `r` (wide). Cooldowns reuse existing unit fields (`smokeReady` for the
  mortar, `samReady` for the SP gun, `reactiveReady` for the exo): no new unit keys.
- `server/sim/actionCombat.js` (shared, three small edits): `resolveProjectiles` hands smoke rounds and star shells to
  `shellBurst` and tagged bombs to `bombAfter`; `projectile()` returns the projectile; `bombard` tags its bombs.
- `server/sim/actionGame.js`: `starShells` in `GAME_LATE`; `refreshVisibility` stamps each star shell as a vision and
  detection source of its team (through the existing `visStamp` records: taken off when it burns out); the
  `fbupgrades` staging. `persist.js` saves `starShells`.
- `server/sim/actionAIUpgrades.js`: `upgradeScore` knows the new mechanics.
- `server/sim/hordeRewards.js`: the Blight "Weapon upgrade" reward grants the fielded unit's one upgrade at once.
- `server/sim/devUpgradeScenario.js` (new): the `fbupgrades` capture staging.
- Tests: `test/upgrade-picks-2026-12-28.test.js` (new: each upgrade unique and shown; smoke rounds; star shells see,
  detect, save and burn out; active protection; incendiary bombs; cluster bomblets), and updated base-menu-rework,
  readable-upgrade-sync, airwing (jet: Flares), nofuel-oneway (Cluster Warhead), repair-drone-team, airhimars,
  horde-packs, ruinperks.

**Client**
- `Hud.BaseMenu.cs`: `UnitUpgradeItem` (one wedge per unit: icon, name, cost and time, progress while it researches, a
  tick once owned, the reason when it cannot be bought: "Build what trains it first", the era, "Busy with another
  upgrade"; the tooltip is its one line). `LineIcon` knows the new keys.
- `EffectsRenderer.Upgrades.cs`: `ReactivePop` (a tile blowing off: flash, sparks, fragments, a brief light),
  `ApsIntercept` (the counter-charge and the warhead bursting short), `SmokeScreen` (white billows that hold for the
  screen's seconds, in relays; the armoured car's smoke was never drawn before), `StarShell` (a flare drifting down with
  its halo and a warm pool on the ground; particles only, no long-lived light). `GameBootstrap.cs`: `smoke`, `star` and
  the `ra` hits. `Messages.cs` / `ProtocolDecoder.cs`: `CombatEvent.Reactive` (`ra`, added at the end).
- Kits: every new pick uses kit the client already draws (spade, recoilless rifle, grenade launcher, ghillie, mortar
  crates, smoke dischargers, IFV sight, SAM tubes, jet flare dispensers, the bigger drone warhead, extra launch tubes).
- `RadialMenu.cs` (`Pips` removed), `Hud.CommandGrid.cs` (the R49 strip removed), `Hud.CombatInfo.cs`, `FieldGuide.cs`.

**Decision for the user**: the rifle squad keeps Flamethrowers (R47); grenades are on the technical and the carrier.

## U2. Simpler turret type choice and turret upgrade: done
The user: "Simplify the turret type selection and upgrade UI."
- A new turret clicked in the world offers its three paths straight away (was: one wedge, enter its ring, then click a
  path twice). One click picks it; the wedge says what it beats ("Beats aircraft"); its levels are on the side card with
  "The path is permanent for this turret". `Hud.BaseMenu.cs` `PathChoices`, `PerimeterItems`.
- A turret's upgrade is one wedge: "Upgrade to Anti-air II" with the next level's effect in one line; the side card of
  health/damage/range numbers is gone (`PathInfo`, `TurretUpgradeInfo` removed from `Hud.TurretChoice.cs`).
- The empty slot's wedge: "Then choose its path: anti-air, flamethrower or anti-tank" (no side card).
- Kept: one-click slot turrets (a10755db), "click a turret and show just that one" (6cbbce6c), the turret ghost (a0e0ab62).

## U3. Upgrades in the circle, one click: done (the bottom bar is reverted)
The user first asked for the perimeter UI at the bottom with the upgrades to the left, then: "No, keep it in the circle,
where the upgrade icon was previously, but now it just does the upgrade instead of opening another menu."
- The bottom base bar (`Hud.BaseBar.cs`, its styles and hooks) is gone; the selection panel's base card is back to the
  wheel's layout.
- **Headquarters wheel**: tier upgrade on top; militia, scout buggy, technical and engineers down the right; each one's
  upgrade beside it on the left (320°, 280°, 240°, 200°), where the Upgrades sub-menu's icon was. One click starts the
  upgrade; there is no sub-menu any more. The walls (build / rebuild / mend while the perimeter has work, else raise a
  level) and the centre gun moved to the circle buttons under the ring (with this base's production, the rally point
  and every base's production), and to the last row of the selection panel's grid (`CommandLayout.Arc`).
- **Production buildings**: unchanged layout: each unit with its one upgrade just to its left, one click.
- **Wall-entry rule kept (allybuild's tier-3 fix)**: the wall button shows whenever `PerimeterWorkDue(site)` (wall
  missing or breached, or a gate turret missing), however many slot turrets stand.
- **No building in a teammate's base** (the user, via allybuild): nothing here builds on the ally items; the bar's ally
  branch went with the bar. allybuild removes its own ally wall and slot items.

## Merge notes (shared files)
- `server/sim/actionCombat.js`: three localised hooks (import line, `resolveProjectiles` two lines, `projectile` return,
  `bombard` tag). `server/sim/actionGame.js`: `GAME_LATE` + `starShells`, the star-shell loop in `refreshVisibility`,
  the `fbupgrades` import and case. `persist.js`: two lines. `actionDefinitions.js`: the unit-upgrade loop.
- `server/sim/hordeRewards.js`: the upgrade reward. **mire** lane also edits this file (removing weak rewards): keep
  both; if mire removes the upgrade reward, drop `upgradeTarget` and the `ugLevel` import.
- `Hud.Base.cs` (the outer arc and the structure key, a few lines), `Hud.BaseMenu.cs`, `Hud.CommandGrid.cs`,
  `Hud.TurretChoice.cs`, `RadialMenu.cs`, `Messages.cs` (field at the end of `CombatEvent`), `ProtocolDecoder.cs` (one
  line), `GameBootstrap.cs` (two event cases), `GameBootstrap.FeedbackShots.cs` (the `upgrades` group, `fbupgrades` in
  the two key lists), `FieldGuide.cs`, `SE.Command.uss` (the R49 strip styles removed), `tools/fb-shots.mjs`.
- **allybuild**: feature/unity-client at 01253c15 is merged in (9933193c). The `upgrades` capture uses allybuild's
  `Hud.FbOpenBase` (Hud.AllyBase.cs): if allybuild's removal deletes it, move it to Hud.TurretChoice.cs.
  `Hud.AllyBase.cs` and `GateTurretsMissing` are untouched here.
- Protocol: new event keys only (`ra` on hits; `f`, `r` on smoke; the `star` event), all optional: older clients ignore
  them; version not bumped. `UNITS[type].upgrades` is now `UNITS[type].upgrade`.
- Stale tools (not tests): `tools/air-answer-duel.mjs`, `tools/ruin-perk-sims.mjs`, `tools/ai-behaviour-probe.mjs` refer to
  removed R49 lines.

## Play Mode checks
1. Click your headquarters: the wheel shows militia, scout buggy, technical and engineers on the right and their
   upgrades beside them on the left; no "Upgrades" segment. Hover one: name, cost, time and its one line.
2. Click the militia upgrade with funds: it starts at once (no sub-menu), shows its progress, then a tick; the living
   militia of that base gain the spade and dig in when they halt.
3. The circle buttons under the ring: the walls (build / mend while due; raise a level otherwise) and the centre gun,
   then production, rally and all production. A Tier III base with all six slot turrets and no wall still shows the wall.
4. Click a new turret in the world: its three paths at once, one click. Click it again: "Upgrade to … II", one click.
5. A barracks: each unit with its upgrade to its left; buy Smoke Rounds and watch a mortar screen its target.
6. Tank with Reactive Armour under rocket fire: a tile blows off; an exo with Active Protection: the rocket bursts short.
7. An SP gun with Star Shells: a flare drifts down over its target and hidden units there show.
8. An armoured car with Smoke Dischargers: below 80% health a screen blooms round it.

## Release notes
**Gameplay**
- Every unit now has one single-level upgrade that changes how it plays: smoke rounds for mortars, star shells for SP guns, active protection for the exo, foxholes for militia, a recoilless rifle for scout buggies, incendiary bombs and more.
- New upgrade effects you can see: reactive tiles blow off tanks, smoke screens bloom round armoured cars and over mortar targets, star shells drift down over the battlefield.
- The engineers' upgrade is Power Tools (they build and repair twice as fast), bought at the headquarters.

**AI**
- AI factions buy the engineers' upgrade early, then the one upgrade of each unit type they field in numbers.

**Interface**
- The base wheel: each unit's upgrade sits right beside it and one click starts it; no more Upgrades sub-menu. The walls and centre gun moved to the circle buttons under the wheel.
- Turrets: a new turret offers its three paths at once, one click each; an upgrade is a single click with the next level's effect in one line.

**Fixes**
- The armoured car's smoke dischargers now show their smoke screen.

## Verification
- Upgrade test set (upgrade-picks-2026-12-28, base-menu-rework, readable-upgrade-sync, airwing, repair-drone-team, airhimars, horde-packs, ruinperks, nofuel-oneway): 60/60 pass.
- Full `npm test` at 3dd861e3: 985 tests, 984 pass, 0 fail, 1 skipped; `test:load` 1/1 pass.
- C# compile check (csc over SE.Core and SE.Runtime): 0 errors.
- Unity player build 3dd861e (cache server on): exit 0, 0 `error CS`, in `D:/Projects/se_scratch/fb/player_upgrade1/`.
- Screenshots, 1920×1080: before `D:/Projects/se_scratch/fb/upgrade1_shots/before/` (0511a9a1); after `D:/Projects/se_scratch/fb/upgrade1_shots/after3turret/` (turret scenario) and `D:/Projects/se_scratch/fb/upgrade1_shots/after3/` (upgrades scenario). `turret_after_base_selected`: the cluttered 4×4 upgrade icon strip is gone, each upgrade is one named row. `ug_wheel_hq` / `ug_wheel_barracks`: each unit's upgrade sits on the wheel beside the unit and buys in one click (the reason shows when it can't, such as "Busy with another upgrade"). `ug_tank_*`: reactive armour bricks are visible on the tank.
- Not captured well: the fbupgrades staging falls back to a cliff by a lake near the HQ on seed 3, so the smoke-screen, star-shell and APS frames show mostly terrain. These effects are covered by the server tests (events fire: smoke 4, star 4, hit with `ra` set 5 in the staging run) but are not shown on screen. Bomber napalm/cluster and jet flares are not staged.

## Proposals for the user (not done; approve any you like)
1. Shift-click a unit's upgrade to buy it at every building that trains that unit (today: the selected buildings).
2. A short pulse on the unit icons when an upgrade finishes (today: a toast only).
3. Name the unit's upgrade on its hover card ("Mortar Team · Smoke Rounds").
4. A new turret suggests the path the base lacks (no anti-air yet → Anti-air first).
5. Engineers' upgrade: something visible (e.g. a field repair kit that also mends vehicles near them) instead of speed.
6. Rifle squad: keep Flamethrowers, or an "Assault Kit" (grenades + smoke).
7. Star shells at night could add a real light (today: glow particles only, to keep the light budget).
8. The base panel's ruin perk line is cut off at the right edge ("…build 15% fa"): wrap it to two lines.
