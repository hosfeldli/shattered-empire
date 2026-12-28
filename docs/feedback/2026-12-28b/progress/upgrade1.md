# fb/upgrade1: one upgrade per unit, simpler turret UI, base bar (2026-12-28b)

Lane **upgrade1**, branch `fb/upgrade1` from 0511a9a1 (worktree `D:/Projects/se_scratch/fb/polishmove`, historical name).
Brief: `D:/Projects/se_scratch/fb/BRIEF-1228b.md`. Evidence (before/after shots) in `D:/Projects/se_scratch/fb/upgrade1_shots/`.

## U1. One upgrade per unit, single level: done
The user: "Change the upgrade system so that each unit only has 1 upgrade that has a single level."

**Server**
- `server/sim/baseMenuDefs.js`: R49's `UNIT_UPGRADE_LINES` (4 lines × 3 levels per unit, `line()`, `TIER_PRICE`, the
  level tables) replaced by `UNIT_UPGRADES`: one `{ key, name, kit, desc, mech, w }` per unit (24 units, engineers
  included). Cost `unitUpgradeCost(unitCost, w)` = 1.25 × the unit's cost (× weight, at least 40 Materials); time
  `UPGRADE_TIME` 30 / 40 / 50 s by unit tier. Every pick and why is in `docs/balance/UPGRADES.md`; the strongest R49
  line of each unit at roughly its level-III strength, so balance stays near the old fully upgraded level.
- `server/sim/actionDefinitions.js`: `d.upgrade = { key, name, desc, kit, cost, time, mech }` (was `d.upgrades`, an array
  of lines). Sent to the client in the defs as before.
- `server/sim/actionUnitUpgrades.js`: research without lines or levels. `unitUpgrade(game, civ, id, unit)` (refusals:
  not trained here, `max` when owned, `era`, busy, funds); `b.ug[unit] = 1`; `ugLevel(b, unit)`; `upgradeMods(d)` builds a
  unit's mods (the kit word's look bits stamped 3, "full", so the client's kit visuals read as before). The engineers'
  upgrade (Power Tools) is bought at the headquarters with the same command; `engineerUpgrade` still answers. All the
  mechanic hooks (fireMul, afterFire, incoming, salvo, grenade, flame, atgm, bay …) are untouched.
- `server/sim/actionGame.js`: the command passes `{ id, unit }` (a `line` is ignored); econ `rs` is `[kind, key, level, pct]`.
- `server/sim/actionAIUpgrades.js`: the AI buys the engineers' upgrade at its first two bases, then the upgrade of each
  unit type it fields three or more of (scored by count and how well the upgrade answers its need), at the building
  that made most of them.
- `server/sim/hordeRewards.js`: the Blight "Weapon upgrade" reward grants the fielded unit's one upgrade at once.
- `server/sim/persist.js`: old saves' `ug` arrays become 1 (any level owned) or 0, research in progress keeps going as
  the single upgrade, the R47 flame_squad migration uses `upgradeMods`.
- `server/sim/devFeedbackScenario.js`, `devReadableScenario.js`: stagings use the single upgrade.
- Tests updated: base-menu-rework-2026-11-20, readable-upgrade-sync-2026-12-23, airwing-2026-12-19,
  repair-drone-team-2026-12-23, airhimars-2026-12-20, horde-packs, ruinperks-2026-12-22.
- Flame troopers (R47) stay: the rifle squad's one upgrade is Flamethrowers (three men carry projectors, reach 2.4).

**Client**
- `Hud.BaseMenu.cs`: `UnitUpgradeItem` (one tile/wedge per unit: name, one-line effect, cost, time, Complete once
  owned; id `ug:<unit>` so the grid shows the unit with the upgrade mark) replaces `UnitUpgradeGroup` / `UpgradeLineItem`
  / `UpgradeLineText`. `CommandLayout.UnitRow(unit, upgrade)` (no `Lines`).
- `Hud.CommandGrid.cs`: the four-line strip with level pips (`LineStrip`, mini tiles) is gone; `SE.Command.uss` its styles.
- `RadialMenu.cs` (`RadialItem.Pips` removed), `Messages.cs` (the per-line `UnitUpgrade(unit, line)` removed; comments),
  `Hud.CombatInfo.cs` (cache), `FieldGuide.cs` (base and production texts).
- The decoder already reads `ug[unit]` as a bare number and `rs` with four parts: protocol version not bumped.

**Decision for the user**: the rifle squad's Grenades line is gone with the other R49 lines (its one upgrade is
Flamethrowers). Grenades remain on militia (Rifle Grenades) and mechanised infantry (Firing Ports). An "Assault Kit"
(grenades + smoke) for riflemen instead of flamethrowers is the alternative (UPGRADES.md).

## U2. Simpler turret type choice and turret upgrade: done
The user: "Simplify the turret type selection and upgrade UI."
- A new turret clicked in the world offers its three paths straight away (was: one wedge, enter its ring, then click a
  path twice). One click picks it; the wedge says what it beats ("Beats aircraft"); its three levels are on the side
  card. `Hud.BaseMenu.cs` `PathChoices`, `PerimeterItems`.
- On the base bar (U3) a new turret's tile shows "Path?" and opens three path cards above it (icon, name, "vs …"); one
  click chooses (`Hud.BaseBar.cs` path cards).
- A turret's upgrade is one wedge: "Upgrade to Anti-air II" with the next level's effect in one line; the side card of
  health/damage/range numbers is gone (`PathInfo`, `TurretUpgradeInfo` removed from `Hud.TurretChoice.cs`).
- The empty slot's wedge: "Then choose its path: anti-air, flamethrower or anti-tank" (no side card).
- Kept: one-click slot turrets (a10755db), "click a turret and show just that one" (6cbbce6c), the predicted turret
  ghost (a0e0ab62).

## U3. Base perimeter bar at the bottom, upgrades to its left: done
The user: "Make the base perimeter UI easier, just put it at the bottom and put the upgrades to the left with the
updated upgrade system."
- New `Hud.BaseBar.cs` (+ styles in `SE.Command.uss`): a bar at the bottom centre while an own operational base is
  selected (or its headquarters, or one of its perimeter turrets).
  - **Upgrades** (left): one icon per unit the base's finished buildings train (headquarters first, the engineers, then
    the barracks, factory …), with the upgrade mark; lit when it can be bought, a progress line while it researches, a
    tick once every building here has it; locked ones dim with a lock. Name, effect, cost and why it is locked in the
    tooltip. A click buys it at the first free building of the base that trains the unit.
  - **Defences** (right), top row: walls and gates (build, mend, raise a level), gate turrets 5 and 6, the centre gun,
    Trench (starts the trench tool). Second row: the outer defence slots 1–4. An empty slot builds a turret in one click;
    a new turret asks for its path; a turret with a path upgrades in one click. A word under each icon (Walls II,
    Build, Path?, AT II, Gun I, Trench), the slot number in the corner.
  - The Build · Terrain dock steps up above the bar while it shows. The wheels keep clear of it.
- The selection panel for a base keeps the tier upgrade, production and the units (two to a row, same wheel digits);
  its upgrades and perimeter column moved to the bar (`BaseCardLayout`, `CommandLayout.Pairs`).
- **Rule kept from allybuild (tier-3 walls fix)**: the walls tile is the city wall entry whenever
  `PerimeterWorkDue(site)` is true (wall missing or breached, or a gate turret missing), however many slot turrets
  stand; otherwise it raises the walls a level. allybuild's own fix of the wheel (`BaseLayout`) is merged in.
- **Ally's base (allybuild, merged)**: selecting a teammate's operational base shows the same bar with the head
  "ALLY'S BASE · DEFENCES" and no upgrades: their city wall (`AllyWallItem`, priced: you pay, the wall is theirs), a
  turret for each empty slot (`SlotTurretItem`, yours: you choose its path and upgrade it on the bar), their own
  turrets shown with their path and level (theirs to change). The ally's-base wheel (`Hud.AllyBase.cs`) still opens too.
- Hooks: `Hud.Base.cs` (BuildBaseBar / UpdateBaseBar / HideBaseBar, three lines), `Hud.Action.cs` (the base card's grid),
  `GameBootstrap.FeedbackShots.cs` ('turret' group: `turret_after_bar_paths`).

## Merge notes (shared files)
- `server/sim/actionDefinitions.js`: the unit-upgrade loop and its import (localised).
- `server/sim/actionGame.js`: the `unitUpgrade` case line and the `rs` wire line.
- `server/sim/hordeRewards.js`: the upgrade reward (`upgradeTarget`, the offer text, the grant). **mire** lane also
  edits this file (removing weak rewards): expect a conflict around the reward pool; keep both (if mire removes the
  upgrade reward, drop `upgradeTarget` and the `ugLevel` import).
- `server/sim/persist.js`: the upgrade migration block.
- `Hud.Base.cs` (3 hook lines), `Hud.Action.cs` (2 lines), `Hud.BaseMenu.cs`, `Hud.CommandGrid.cs`, `Hud.TurretChoice.cs`,
  `RadialMenu.cs`, `Messages.cs`, `FieldGuide.cs`, `SE.Command.uss`, `GameBootstrap.FeedbackShots.cs`.
- **allybuild**: feature/unity-client (01253c15, allybuild merged) is merged into this branch (clean merge); the bar
  uses its `IsAllyBase`, `AllyWallItem`, `WallWorkCost` and `GateTurretsMissing` (counts teammates' gate turrets).
  Placement rules were not changed here.
- Protocol version not bumped (only value shapes the decoder already reads); `UNITS[type].upgrades` is now
  `UNITS[type].upgrade` (old clients show no unit upgrades against this server).
- Stale tools (not tests): `tools/air-answer-duel.mjs`, `tools/ruin-perk-sims.mjs`, `tools/ai-behaviour-probe.mjs` refer to
  removed R49 lines.

## Play Mode checks
1. Select your headquarters: the bar appears at the bottom centre (Upgrades | Defences), the dock steps up over it.
2. Click the militia upgrade icon with funds: it researches (progress line), then ticks; living militia of that base gain it.
3. Click an empty defence slot tile: the turret ghost stamps at once. When it is built its tile says "Path?": click it,
   pick a path card: done in two clicks. Click the turret tile again: it upgrades a level.
4. Walls tile: Walls → Walls II/III (Tier II/III), "Mend" after a breach.
5. Trench tile starts the trench tool; Escape returns with the base still selected.
6. Click a new turret in the world: its three paths at once on the wheel, one click.
7. Select a barracks: the panel's left column has one upgrade per unit (no strip of four).
8. In a team match select a teammate's base: the bar reads "ALLY'S BASE · DEFENCES" with their wall (priced) and a
   Build tile on each empty slot; their own turrets show their path, greyed.

## Release notes
**Gameplay**
- Every unit now has one upgrade with a single level instead of four lines of three: Flamethrowers for riflemen, Reactive Armour for tanks, Proximity Fuzes for air defence and so on. Each is strong, costs about one and a quarter units and takes 30–50 s.
- The engineers' upgrade is Power Tools (they build and repair twice as fast), bought at the headquarters.

**AI**
- AI factions buy the engineers' upgrade early, then the one upgrade of each unit type they field in numbers.

**Interface**
- Selecting a base opens a bar at the bottom of the screen: its unit upgrades on the left, its defences on the right (walls and gates, gate turrets, centre gun, trenches and the four defence slots). A teammate's base shows its wall and empty slots there for you to build.
- Turrets: a new turret offers its three paths at once, one click each; an upgrade is a single click with the next level's effect in one line.
- The base's selection panel is shorter: tier upgrade, production and units; upgrades and defences moved to the bottom bar.

**Fixes**
- A base with every defence slot built still offers to build or mend its walls (on the bottom bar).

## Verification
- Tests: the upgrade-related files (51 tests) pass; full `npm test`: 980 tests, 1 failure (`nofuel-oneway`: still
  expected four R49 lines; updated to the one upgrade, passes), `test:load` passes.
- C# checked with csc against Unity's own compile response files, then the Windows player build:
  `D:/Projects/se_scratch/fb/player_upgrade1/` (0 errors).
- Shots (1920×1080, `tools/fb-shots.mjs --scenario=turret`; before: player b9dc58d3 with the 0511a9a1 server):
  `D:/Projects/se_scratch/fb/upgrade1_shots/before/turret_after_*.png` against `.../after2/turret_after_*.png`
  (base_selected: the bar and the shorter panel; bar_paths: the path cards; wheel_paths; wheel_upgrade; wheel_slot).
  The before files carry the scenario's own "after" tag.

## Proposals for the user (not done; approve any you like)
1. Shift-click an upgrade tile on the bar to buy it at every base that trains that unit.
2. A brief pulse on the bar tile and on the units when an upgrade finishes (today: a toast only).
3. Name the unit's upgrade on its hover card and selection panel ("Rifle Squad · Flamethrowers").
4. A new turret suggests the path the base lacks (no anti-air yet → Anti-air first on the cards).
5. The same bottom bar for a production building (its units' upgrades), so upgrades are always in one place.
6. Rifle squad: keep Flamethrowers, or an "Assault Kit" (grenades + smoke) instead (see U1 decision).
7. The base panel's ruin perk line is cut off at the right edge ("…build 15% fa"): wrap it to two lines.
