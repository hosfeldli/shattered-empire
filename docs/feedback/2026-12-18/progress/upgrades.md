# Upgrades lane: progress (2026-12-18 feedback pass)

Branch `fb/upgrades` (from `feature/unity-client` at b4ced74). Design and every line's numbers: `docs/balance/UPGRADES.md`.
Nothing was run (BRIEF: no tests, sims, Unity compiles or Play Mode). Checks done: `node --check` on every
`server/sim/*.js`, the edited tests and `tools/trench-sim.mjs`; `import('./server/sim/actionGame.js')` loads; a probe
merged every unit × line × level through `lineMods` without error (23 units, 92 lines).

## R49: standardised upgrade system: done (server + client), unverified

**Rules.** Every unit trained at a production building has exactly four upgrade lines of three levels (`I`/`II`/`III`).
Each level is a real mechanical change (stat multipliers, resistances, terrain bonuses, or a new secondary such as
grenades, flame, satchel charges, ATGM, SAM, smoke, camouflage, regeneration, resupply aura, dig-in). Levels are bought
per building (`b.ug[unit] = [l0, l1, l2, l3]`) and apply to what the building trains and the living units it made.
Level n needs era max(n, unit tier). One research per building at a time. Price: `TIER_PRICE [.5, .85, 1.3]` × unit
cost × line weight (Flamethrowers 1.3, engineer lines 2), at least 30 Materials; time 18 / 26 / 34 s.

**Roster.** Every production building already trained exactly four units once `flame_squad` left the barracks
(barracks: rifle squad, anti-armour, mortar team, special forces). The headquarters trained two (militia, scout buggy):
its rows are now Militia, Scout Buggy, **Engineers** (their four lines are bought at the HQ, `unitUpgrade {unit:
'engineer', line}`; level n also needs base tier n) and the **Centre Turret** (keeps its own three levels). No new unit
was invented; if the user wants a fourth trained HQ unit, a "technical" (pickup with a machine gun) is the natural fit
(proposal in UPGRADES.md).

**Server files.** `server/sim/baseMenuDefs.js` (all 92 lines, `KIT` bits, `UPGRADE_TIME`, `unitUpgradeCost`),
`actionDefinitions.js` (`d.upgrades` built from the lines after the balance patches; flame squad removed),
`actionUnitUpgrades.js` (rewritten: `unitUpgrade(…, line)`, `lineMods` merge, `stampUnit`, every mechanics hook),
`actionCombat.js` (13 small hook calls), `actionOrders.js` (`speedMul`), `actionAir.js` (fuel), `actionUpgrades.js`
(crew), `flames.js` (`burn` from the def), `actionGame.js` (command `line`; `rs[4]` = line), `unitShape.js` (new unit
keys appended), `actionAI.js`, `actionAIUpgrades.js` (AI picks lines by needed counters), `persist.js` (old saves:
`ug` numbers → arrays, flame squads → rifle squads with Flamethrowers II, see R47).

**Client files.** `Core/Protocol/ProtocolDecoder.cs` + `Messages.cs` (`ug` arrays → `UnitUpgrades["unit:k"]` plus
`"unit"` = highest level for older readers; `rs[4]` → `ResearchLine`; `UnitUpgrade(unit, line)`),
`Runtime/UI/Hud.BaseMenu.cs` (`UnitUpgradeGroup` / `UpgradeLineItem` replace `UnitUpgradeItem`; `CommandLayout.Lines`;
HQ rows; the engineer panel's three legacy upgrade wedges removed), `Hud.CommandGrid.cs` (`LineStrip`: four mini tiles
with three level pips per unit row: the 4×4 grid), `RadialMenu.cs` (`RadialItem.Pips`), `Resources/UI/SE.Command.uss`
(`.se-tile-strip`, `.se-tile--mini`, `.se-tile-pip`), `Icons.cs` (`ug_flame`, `ug_smoke`),
`Military/UnitRenderer.UpgradeKit.cs` (new kit bits drawn: tank smoke and sight, IFV ATGM box / sight / spaced armour,
APC slat cage, buggy recoilless rifle and smoke, SAM canisters, truck smoke, helicopter missile rails, flame-trooper
tanks at operational zoom), `UnitRenderer.cs` (`ManTorso`, entrenching spade on the rig), `UnitRenderer.Emit.cs`
(Burst path mirrors the flame troopers).

**Merge notes.**
- **Wire format:** `ug` values changed from a number to a four-number array (JSON econ record only; the binary
  snapshot is unchanged). The protocol version was not bumped: the handshake version is not tied to field shapes, and
  the new decoder reads both forms. An old client would read an array as 0 levels (no crash expected, but not checked).
  The unit kit word stays below 2^26 (flame-trooper count in bits 2-3, tier in 24-25), so its varint stays 4 bytes:
  no added per-unit snapshot traffic.
- **Shared files** touched minimally: `actionDefinitions.js`, `weapons.js` (flame squad entry), `actionCombat.js`,
  `unitShape.js` (keys appended at the end: grenadeReady, reactiveReady, flareReady, flameReady, snipeReady, samReady,
  haltAt, resupUntil, resupRof), `actionGame.js` (two lines), `RadialMenu.cs` (one field), `Hud.Action.cs` /
  `Hud.CombatInfo.cs` (one flame-squad line each).
- **Rules lane (R30 / R31 / R42):** their unit defs were not edited. Lines for missile_battery, recon_drone,
  oneway_drone, strike_swarm and autonomous_tank follow the PLAN roles (HIMARS salvo / deploy / warheads / camo; drone
  thermal / stealth / endurance / strike; railgun capacitor / rail / APS). `d.upgrades` is priced from the final unit
  cost in the loop just before `export const TIERS` in actionDefinitions.js: if they change a cost, do it above that
  loop. Setup and minimum range go through `setupMul(u)` / `minRangeMul(u)` in actionCombat.js; keep those calls when
  merging their missile-truck changes.
- **Air lane:** aircraft lines only touch fuel (`fuelMul` in actionAir.js), flares (`incoming`), rockets/bombs via
  `u.mods`. No order code was changed.
- **R51 (trenches/dig-in) / R48 (grenade visuals) / R50 (flares):** `dug(game, u)` and `u.mods.dig` are available;
  grenades are lobbed through the existing `lob` path with `GRENADE_SPREAD`; flares are consumed in `incoming`.
- **Tests updated** (not run): `test/base-menu-rework-2026-11-20.test.js`, `test/action-w3-squads-world.test.js`,
  `test/horde-packs.test.js`; `tools/trench-sim.mjs`.
- `docs/blight/HORDE_PACKS.md` and `docs/art/CATALOG.md` still mention the Flame Squad as history; left for the lead.

**Verify.**
- `node --test test/base-menu-rework-2026-11-20.test.js test/action-w3-squads-world.test.js test/horde-packs.test.js`,
  then the full suite (persistence of old saves with numeric `ug`).
- Play Mode: select a barracks: the left column shows four rows of four line tiles with pips beside the four units;
  hover for name / effect / cost; click one, its bar fills, a pip lights when done, the unit model gains its kit.
  Select the HQ: Militia, Scout Buggy, Engineers (lines need base tier), Centre Turret rows. Open the wheel: each left
  segment is the unit's upgrade group and opens its four lines.
- Kit look-over at close and operational zoom: tank smoke/sight, IFV ATGM/spaced plates, APC slat cage, buggy recoilless,
  SAM canisters, heli rails, rifle-squad spades and flame troopers. Positions were set by reading the existing kit
  offsets, not by looking: expect a nudge or two.
- AI games: AI buys lines (`unitUpgrade` with `line`) that match what it sees (anti-armour vs tanks etc.).

## R47: riflemen flamethrowers and grenades; flame squad deleted: done (server + client), unverified

Rifle squad lines: **Flamethrowers I–III** (1 / 2 / 3 men become flame troopers with the existing `flamer` weapon and
`flames.js` cone and ground burning, firing on their own cooldown beside the rifles; the rifle share shrinks by the men
converted), **Grenades I–III**, Entrenching Tools, Marksman. The rocket line is gone from riflemen. `flame_squad` is
removed from the unit defs, barracks roster, `SQUAD_MEN` / `SQUAD_HP_PER_MAN`, `UNIT_WEAPON`, the Fireproof Suits line,
the AI's Blight preference (now more rifle squads), the client torso map, casualties, help text and combat info. Its
icon is reused for the Flamethrowers line (`ug_flame`). Old saves: a Flame Squad becomes a rifle squad with
Flamethrowers II, two flame troopers (persist.js).

**Blight balance impact (for the lead).** Old Flame Squad: 26.4 flame DPS (15.5 per volley) for 90 Materials / 20 s.
A rifle squad with Flamethrowers III: 13.2 flame DPS (7.8 per volley) plus nine rifles, for squad cost + three levels.
Ignition per volley is unchanged, so packs still burn and ground fire still blocks; raw flame damage per Materials is
lower early. Check with the Blight sims (waves 1–10). Fallbacks if early waves get harder: Flamethrowers I at 30
Materials, or two troopers at level I.

## Release notes

### Gameplay
- Every production building now offers four upgrade lines for each unit it trains, three levels each. Every level
  changes how the unit fights (range, armour, new secondary weapons, smoke, camouflage and more) and shows on the unit.
- Rifle Squads trade their rocket upgrade for Flamethrowers I–III: one, two, then three men become flame troopers who
  burn packs and set the ground alight while the rest keep their rifles. Grenades I–III adds more and heavier throws.
- The Flame Squad is gone: train Rifle Squads with Flamethrowers instead. Saved games turn existing Flame Squads into
  Rifle Squads with flame troopers.
- Engineers now have four upgrade lines at the headquarters: Armoured Vests, Utility Car, Power Tools and Camouflage
  Smocks. Each level needs the base at that tier.

### Blight
- Flame troopers inside Rifle Squads now hold Blight packs at close range, and the fires they leave still keep the
  Blight back.

### AI
- AI opponents research the upgrade lines that counter what they see: anti-armour lines against tanks, anti-air
  against aircraft, flame and grenades against massed infantry.

### Visuals
- New upgrade kit on units: flame troopers with fuel tanks, spades on packs, slat cages, missile launchers, gunner
  sights, smoke dischargers, SAM canisters and missile rails on helicopters.

### Interface
- The selection panel shows each unit's four upgrade lines as tiles with level pips beside the unit, so a building
  reads as a 4×4 grid. On the wheel, a unit's upgrades open as one ring.
- The headquarters panel lists Militia, Scout Buggy, Engineers and the Centre Turret, each with its upgrades on the left.

## Decisions (2026-12-19)

The user's answers to four open questions, implemented on `fb/upgrades`.

### 1. The engineers' Utility Car: removed
- `server/sim/baseMenuDefs.js`: the `car` line (and `KIT.car`, bit 131072) is gone. Its slot (engineer line 1) is now
  **Field Fortification** (`works`, kit `KIT.dig`, the spade on the pack): I trenches x1.5; II trenches x2 and repairs
  keep full pace under fire (`underFire`); III trenches x2.5 and field defences / new bases build x1.4 (`fieldBuild`).
  Power Tools' text no longer mentions a trailer.
- `server/sim/actionEngineers.js` `work()`: the trench rate now reads `build` (Power Tools said "dig" but never applied
  it) and `trench`; repairs skip the under-fire x0.4 with `underFire`; build jobs read `fieldBuild`.
  `actionUnitUpgrades.js` MUL gains `trench`, `fieldBuild`; `speedMul` keeps `m.speed` (no line sets it now).
- Client: `UnitRenderer.UpgradeKit.cs` `KitBegin` only records the equipment and always returns false (the buggy with
  the amber beacon and the tool trailer are deleted, `KitUtilityCar` removed), so an engineer is never drawn as a car
  even if an old save or server sets bit 131072. `Hud.BaseMenu.cs` icon: `works` → cover; `FieldGuide.cs` text.
- Old saves: `persist.js` already restamps every engineer from its HQ's `b.ug.engineer` on load, so car levels become
  Field Fortification levels; nothing reads `speed` from a save.
- Docs: `docs/balance/UPGRADES.md` engineer table and AI order. Test: `base-menu-rework-2026-11-20.test.js`.

### 2. Old difficulty names: removed
- `server/matches.js`: `AI_DIFFICULTIES = ['adaptive']` and `checkDifficulty()`: match creation (every mode, the shared
  `difficulty` and each `rivals[i].difficulty`), Watch AI Match, `addAi` and `aiDifficulty` refuse any other value with
  `Unknown AI difficulty "<x>": every AI is the Adaptive AI (difficulty "adaptive")`. A blank value counts as absent.
  A parked match restored from storage stores its AI seats as `adaptive`.
- `server/sim/constants.js`: `DIFFICULTY_LEGACY` deleted; `aiProfile` never returns an advantage (`adv` is always
  `NO_ADVANTAGE`, `legacy` false). `persist.js`: a loaded AI civ is always `difficulty 'adaptive'`, `diffProfile 'v2'`
  (an old save no longer turns into a "legacy" AI with multipliers, and it cannot crash on an old key).
  `game.js` `makeCiv` always stores `'adaptive'` (internal callers, tools and old slot defs still pass old keys: they
  build the Adaptive AI).
- Old-key branches removed: `actionAIUpgrades.js` (Expert/Brutal's lower upgrade reserve), `missiles.js` (Brutal's
  nuclear strikes on human cities: now never). No edits to `actionAIAdaptive.js` / `actionAIOps.js`. The per-tier table
  keys (`AI_TIER_KEYS`, easy..brutal) stay: they index the Adaptive band's internal tables, not a player choice.
- Clients: Unity `GameBootstrap.cs` always sends `"adaptive"` (an older saved setup's names are ignored),
  `MainMenu.cs` Watch setup load and the lobby's "+ AI" (was `"normal"`). The legacy web client (`client/`) shows one
  Adaptive choice, drops the per-rival difficulty select, the tutorial sends `adaptive`.
- Tests: `lobby-controls` (old names refused in create, rivals, addAi, aiDifficulty), `observe-setup`, `overhaul`
  (old saves load as Adaptive with no multipliers), `missiles` (never a human city), `telemetry` fixture.

### 3. Fire: keep the 20 % floor, bite harder, a wall against the Mire
- `server/sim/wildfire.js` `FIRE`: troop damage in a burning hex 2.5 % → **3.5 % max HP/s**, the floor stays at 20 %
  (fire alone never kills); pace in a burning hex x0.6 → **x0.5**.
- `server/sim/mire.js`: burning ground (`game.fireMask` and the Blight's own blaze rows) is `OBS_FIRE` (9 layers: only a
  pile of 9 of the 10 layers can climb it; before it was `OBS_NEVER`, an absolute wall with no cost to the mass).
  `pushInto`: when the front (flow, its side lobes or pressure spill) presses into a burning hex, `MIRE.scorch` (35 %) of
  what pushes burns instead (kills credited to nobody, like fire). Mass inside a burning hex dies faster
  (`MIRE.fire` .3 → .45 a second, `fireFlat` 3 → 4). No new state, no allocation: one byte read per push. The wall lasts
  only while the hex burns (the wildfire burns out in ~40–60 s, a flamer's row in 6–9 s). A save's fire hexes (255)
  read back as `OBS_FIRE`.
- Probe (scratch, not committed): 6,000 creatures poured inside a ring of burning hexes on a lane map: none got past the
  ring in 30 s and the mass pressing on it burned down to 23; without the fire 5,557 were beyond the ring at 30 s.
- Client: `mireWire` meta bit 7 (128) marks tar beside a burning hex (6 byte reads per sent hex, 1.25 Hz). Unity
  `MireField.Scorched`, `MireBodies`: those bodies flinch back from the flames against the flow in jerks, writhe and glow
  hotter (ember 1.4). The slick shader reads only bit 3, so it is unaffected. No steam effect (it would need a new
  pooled emitter; skipped).

### 4. Burnt forest regrowth: 6 minutes faster (~30 min)
- `server/sim/wildfire.js` `FIRE.ash / scrub / young`: 60 / 150 / 270 → **50 / 125 / 225** s x `RECOVERY_SCALE` 8, so
  ash lasts 6:40, scrub until 16:40, young forest until **30:00**, when the dense canopy returns (was 8 / 20 / 36 min).
  Felled-but-unburnt timber (starts as scrub) shortens in step. A burning hex's record is kept as before.
- Client: no change needed. The terrain draws the stage the server sends (`bn` rows → `TerrainRenderer.SetGrowth`,
  `ChunkMeshJob` gStage 1–3); it keeps no stage timers of its own (`EffectsRenderer.RecoveryScale` covers craters,
  wrecks, rubble and tracks, not regrowth). `fire.md` (the fire lane's file) still quotes 36 min: superseded by this.

## Release notes

### Decisions (2026-12-19)
- Engineers no longer drive: the Utility Car upgrade is gone. Its slot is now Field Fortification: faster trench
  digging, repairs at full speed under fire, and quicker field defences and new bases at level III.
- Power Tools now also speed up trench digging, as their description always said.
- Every AI is the Adaptive AI. The old difficulty names (Relaxed, Standard, Hard, Expert, Brutal) are gone from the
  lobby and are refused when creating a match. Old saves load with Adaptive AIs and no bonuses.
- Fire bites harder: troops in burning forest lose 3.5% of their health a second (was 2.5%) and move at half speed.
  Fire on its own still never takes a unit below 20% health.
- Burning ground is now a real wall against the Mire: the tar recoils from a fire line, the front pressing into the
  flames burns away, and only a towering pile can climb over. The wall lasts as long as the fire.
- Burnt forest grows back 6 minutes sooner: ash, scrub, young trees and full forest again in about 30 minutes.
