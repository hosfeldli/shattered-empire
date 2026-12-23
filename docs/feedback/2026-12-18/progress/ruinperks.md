# Lane: ruinperks — progress

Branch `fb/ruinperks`, cut from `feature/unity-client` (8a23816), with `feature/unity-client` merged back in (3221864)
before the final test run. Two Round 4 items from the approved fun-and-visuals plan, for normal matches at the regular
difficulty (Adaptive AIs):

- **7. Ruins worth fighting over.** "The six ruin types differ only a little. Give each one clear perk ... Expansion
  choices feel interchangeable."
- **8. Air balance follow-ups.** "An infantry anti-air option (a weak MANPADS upgrade) and a jet bonus against
  helicopters. Infantry armies cannot answer helicopters; jets lost their anti-helicopter role."

Gameplay only. The ruins lane owns the ruin meshes and art; no rendering or model file was touched. The aimatch lane is
in `actionAI*.js`, so the AI edits are three small, separate hunks: the expansion score (`actionAI.chooseExpansion`, one
line), and the upgrade needs and line score (`actionAIUpgrades`, four lines).

## 1. Ruin perks

### What the ruins did before

| Ruin | Before (`RUIN_TYPES.bonus`) | Actually applied |
|---|---|---|
| Provincial Town | Quick headquarters construction | HQ build time x0.8 |
| Industrial City | Vehicle production is 12% faster | Vehicle Works x0.88 time |
| Metropolitan Ruins | Headquarters has 15% more health | HQ HP x1.15 |
| Military Installation | Infantry training is 12% faster | Barracks x0.88 time |
| Coastal City | Aircraft production is 12% faster | Airfield x0.88 time |
| Research Complex | Military upgrades finish 12% faster | **nothing** (no code read it; the AI only built a lab there first) |

The text was shown only in the Establish wheel after capture, so the kind of a ruin was invisible while choosing where to
expand.

### After: one clear perk each (`server/sim/ruinPerks.js`)

A perk works while the ruin is held **with an operational headquarters** (an established base, not just a captured
hub), so a perk is something to defend.

| Ruin | Perk | Mechanic |
|---|---|---|
| Provincial Town | **Tax base:** +40 Materials/min per town (stacks); HQ still 20% faster to build | `townIncome` in `actionBases.productionStep` |
| Industrial City | **Vehicle plant:** its Vehicle Works and Heavy Weapons Facility build 15% faster | `factoryFactor` (was .88 for the works only) |
| Metropolitan Ruins | **Metro tunnels:** your infantry move 20% faster on your own territory; HQ +15% HP | `transitPace` in `actionOrders` (infantry only, own ground) |
| Military Installation | **Armoury:** two free rifle squads the first time a side establishes it; its barracks 12% faster | `onEstablished` (once per side per site: `site.armoury` bitmask) |
| Coastal City | **Port supply:** +20 army limit per port, at most two count; its airfield 12% faster | `portSupply` in `actionProduction.eraLimit` (still under the lobby limit) |
| Research Complex | **Laboratories:** all your unit lines, perimeter paths and centre-turret levels research 35% faster (does not stack) | `researchFactor` in `actionUnitUpgrades` |

Every starting base is an industrial ruin (`actionMap`), so the industrial perk is everyone's at home; it was raised only
from 12% to 15% (and extended to the Heavy Weapons Facility) to keep the aimatch lane's tank-rush tuning intact.

**Cost:** `perkCount` scans `game.sites` once per tick and caches the counts in a module `WeakMap` keyed by the game
(no new game, civ, unit or building fields; `site.armoury` is a plain saved site field). The metro check per infantry
step is a territory read and two map lookups.

### Readable in the UI

- **Ruin card** (`Hud.Action.cs` `SiteCard`, 7 lines): every city ruin's card, neutral, enemy or own, gets a line
  "Research Complex · Laboratories: all your unit and turret upgrades research 35% faster while held (does not stack)",
  and the portrait tooltip repeats it. The Establish wheel already showed `bonus`, now the perk text.
- **Capture notice** (`actionCapture`): "Ashford secured. Establish a headquarters for its perk: +20 army limit."
- **Headquarters operational** (`ruinPerks.onEstablished`): "Military Installation perk active: its barracks train 12%
  faster. 2 rifle squads muster from the armoury."

Not compiled in Unity (RAM; the change uses only `UiKit.Text`, `ProtocolDecoder.Str` and fields already used in the
same method). The lead's next compile covers it.

### The AI

`actionAI.chooseExpansion` scores a ruin by distance; a city ruin's score now subtracts `perkValue` (in hexes): town 2.5,
military 2.5, coastal 2.5 (0.5 once two are held), research 3 (0.5 once one is held), metro 2 (0.5 once held), industrial
1.5. Perks that do not stack are worth little twice, so the AI spreads its expansions over different kinds.

### Balance check: AI-only sims

`tools/ruin-perk-sims.mjs`: 10 maps (twin_rivers, saltmarsh_estuary, highland_fork, crossroads, quarry_highlands,
serpentine, fjordmark, king_of_the_hill, three_crowns, ring_of_fire), seeds 1-6, 40 minutes, Adaptive AIs with rotating
personalities: 60 matches, 204 sides each run. "Before" runs the same tool on a checkout of 8a23816 (`--sim=`). A side
"holds" a kind after 5+ minutes with an operational HQ there (its own start excluded). Win = its team won, or (in a match
still running at 40 min) its team leads on standing (bases x 600 + army value + 60 x income/min).

**Before (8a23816)**

| Ruin kind | Sides holding 5+ min | Mean min held | Holders' win rate | Others' win rate | Holders' standing (1 = par) | Others' standing |
|---|---|---|---|---|---|---|
| town | 143 | 23.8 | 42% | 30% | 1.13 | 0.70 |
| industrial | 25 | 10.4 | 48% | 37% | 1.67 | 0.91 |
| metro | 26 | 10.2 | 62% | 35% | 1.31 | 0.95 |
| military | 72 | 21.2 | 44% | 35% | 1.26 | 0.86 |
| coastal | 49 | 20.1 | 47% | 35% | 1.05 | 0.98 |
| research | 49 | 19.5 | 55% | 33% | 1.27 | 0.92 |
| any captured city | 189 | - | 41% | 7% | - | - |

**After, first pass (metro tunnels x1.25, AI metro value 3)**

| Ruin kind | Sides holding 5+ min | Mean min held | Holders' win rate | Others' win rate | Holders' standing | Others' standing |
|---|---|---|---|---|---|---|
| town | 132 | 25.6 | 41% | 33% | 1.15 | 0.73 |
| industrial | 22 | 11.8 | 68% | 35% | 1.84 | 0.90 |
| metro | 27 | 9.9 | **74%** | 33% | 1.84 | 0.87 |
| military | 81 | 20.9 | 47% | 33% | 1.32 | 0.79 |
| coastal | 46 | 22.5 | 48% | 35% | 1.07 | 0.98 |
| research | 44 | 19.0 | 59% | 33% | 1.49 | 0.86 |
| any captured city | 183 | - | 42% | 5% | - | - |

Metro holders pulled ahead (62% -> 74%), so the tunnels went to x1.2 and the AI's metro value to 2.

**After, final (as committed)**

| Ruin kind | Sides holding 5+ min | Mean min held | Holders' win rate | Others' win rate | Holders' standing | Others' standing |
|---|---|---|---|---|---|---|
| town | 130 | 26.0 | 42% | 31% | 1.17 | 0.71 |
| industrial | 23 | 12.4 | 65% | 35% | 1.82 | 0.90 |
| metro | 27 | 9.4 | 67% | 34% | 1.68 | 0.90 |
| military | 80 | 21.0 | 45% | 34% | 1.26 | 0.83 |
| coastal | 46 | 22.0 | 52% | 34% | 1.10 | 0.97 |
| research | 46 | 18.4 | 61% | 32% | 1.49 | 0.86 |
| any captured city | 182 | - | 42% | 5% | - | - |

Reading:
- Holding any captured city goes with winning (42% against 5%), before and after: expansion is winning, and the table
  cannot separate a perk's effect from that. What it can show is whether one kind stands out against the others.
- **No perk dominates.** Town, military and coastal holders win 42-52%, within a few points of "any captured city"
  (42%) and of their own before values. Research 55% -> 61% and metro 62% -> 67% moved by about one standard error
  (n of 26-49 sides: ±7-10 points).
- Metro and industrial top the table before and after for reasons outside the perk: the metropolis is the map's centre
  (only the side that already controls the middle holds it), and an "industrial" city other than your own start is a
  rival's capital you have taken. Industrial's perk barely changed (12% -> 15%), yet its holders' rate moved most, which
  is that confound plus small samples (22-25 sides).
- Every kind is now held by 23-130 sides for 9-26 minutes: all six are contested and kept.
- The AI spreads its cities: military holders 72 -> 80 (the armoury), town and research slightly fewer.

## 2. Air balance follow-ups

### MANPADS: a rifle squad upgrade, not a new squad

Every production building trains four units and every unit has four upgrade lines (R49, `docs/balance/UPGRADES.md`), so a
dedicated squad would have broken the barracks' four-unit grid. **MANPADS replaces the rifle squad's Marksman line**
(`baseMenuDefs.js`): special forces are already the marksmen, and the aimed-shot mechanic (`snipe`) stays in the code
for a later line. It reuses the SAM secondary (`actionUnitUpgrades.sam`, the mobile air defence's missile pod) with a
new `jets` factor:

| Level | Effect | Price (materials) |
|---|---|---|
| I | A missile at helicopters and drones within 3.6, 3 damage, every 16 s; x0.35 against jets | 50 |
| II | 4 damage, every 14 s | 85 |
| III | Two gunners: 5 damage, reach 3.8, every 12 s | 125 |

- It picks a helicopter or drone in reach before any fast jet (Warthog, fighter jet, bomber); a jet alone is engaged
  at x0.35. Missiles are the `aam` weapon (x1.4 against aircraft), and flares decoy them as any guided missile.
- The men carry the anti-armour kit's rocket tube on their packs (`KIT.rockets`), already drawn by `UnitRenderer`: no
  client change.
- The numbers are small on purpose: armour subtracts from every hit (def x .2), so 4-6 damage is real damage, and the
  sims below set them.

### Fighter jets hunt helicopters again

- `jet_fighter.vsHelicopter: 1.6` (`actionCombat.fire`): its missile does 81 instead of 51 to a helicopter, two hits
  instead of three.
- Target priority (`airSuperiority.PRIORITY`): helicopter 1 -> 1.5, level with the Warthog (bombers 1.8 and jets 1.6 still
  first).
- The counter table (`counterTable.js`) already had the jet beating the helicopter 100%; the duel matrix fights without
  upgrades, so neither change moves it and it was not regenerated.

### The AI

- `actionAIUpgrades.needs` gains `heli` (helicopters and one-way drones in its picture of the enemy mix; 0.75 + their
  share once two are seen) and `lineScore` adds it to any line whose SAM has a `jets` factor. The AI's rifle squads take
  MANPADS once it has seen two helicopters, and other lines otherwise (test).
- The composition response (0.12.0, `actionAIComposition`) is unchanged: it still answers helicopters with AA vehicles,
  carriers and IFVs from the counter table; MANPADS is the infantry army's own answer on top.

### Measurements

`tools/air-answer-duel.mjs` (open ground, everything visible, 120 s, 8 seeds). A helicopter attacks one squad after
another; at 0 fuel it flies home and is repaired, so "lowest health" is how close it came.

| Scenario | Aircraft killed (mean time) | Its lowest health | Squads lost |
|---|---|---|---|
| 8 rifle squads, no MANPADS (before) vs helicopter | 0% (120 s) | 100% | 2.1 |
| 4 rifle squads, MANPADS I vs helicopter | 0% (116 s) | 63% | 2.5 |
| 4 rifle squads, MANPADS III vs helicopter | 100% (85 s) | 0% | 2.1 |
| 8 rifle squads, MANPADS I vs helicopter | 0% (120 s) | 15% | 2.1 |
| 8 rifle squads, MANPADS II vs helicopter | 100% (63 s) | 0% | 1.3 |
| 8 rifle squads, MANPADS III vs helicopter | 100% (37 s) | 0% | 1.0 |
| 8 rifle squads, MANPADS III vs helicopter with Flares II | 100% (37 s) | 0% | 1.0 |
| 8 rifle squads, no MANPADS vs Warthog | 0% (119 s) | 100% | 3.6 |
| 8 rifle squads, MANPADS III vs Warthog | 0% (120 s) | 48% | 4.1 |

| Scenario | Before (no x1.6, priority 1) | After |
|---|---|---|
| Fighter jet on patrol vs a helicopter | killed in 11 s | killed in 6 s |
| Fighter jet on patrol vs a helicopter with Flares II | killed in 16 s | killed in 11 s |

Eight squads cost 520 materials against the helicopter's 280/130 (800 in the counter table's terms): MANPADS I drives a
helicopter home nearly dead, III shoots it down before it has killed two squads; a Warthog loses half its health and
kills four. In AI matches (same 60 matches as the ruin tables):

| Helicopters hit by | Before: kill share | Before: damage share | After: kill share | After: damage share |
|---|---|---|---|---|
| Mobile air defence | 41% | 34% | 37% | 31% |
| Fighter jet | 24% | 17% | **29%** | **22%** |
| Infantry carrier | 20% | 21% | 16% | 18% |
| IFV | 8% | 11% | 11% | 12% |
| Armoured car | 5% | 10% | 4% | 10% |
| Rifle squad (MANPADS) | - | - | 0% | 1% |
| Others | 3% | 7% | 3% | 6% |

Helicopters built 490 -> 510, shot down 452 -> 482. The AIs bought 220 MANPADS levels (they bought 441 Marksman levels
before). Jets now take the larger share of helicopter kills; MANPADS does 1% of the damage, because in these matches the
AIs field helicopters from the mid game, when their armies are mostly vehicles and their AA vehicles are already out. It
is the weak, cheap answer the plan asked for, and it matters where infantry stands alone against helicopters.

## Tests

- New `test/ruinperks-2026-12-22.test.js` (14 tests): six distinct perks with text; a perk needs an operational HQ; town
  income; factory factors (industrial works and heavy weapons, military barracks, coastal airfield); coastal +20 / +40
  limit; research 35% faster upgrades; metro pace on own ground only and infantry only; the military armoury's two squads
  once per side and its notice; the capture notice names the perk; the AI's perk values; MANPADS line shape, target choice
  (helicopter before a nearer jet) and jet damage; MANPADS III rifles down a helicopter that plain rifles cannot; the
  jet's x1.6; the AI buys MANPADS after seeing helicopters and not otherwise.
- `test/airwing-2026-12-19.test.js`: the jet now downs a helicopter in 2-3 missiles (was 3-4).
- `npm test` after merging `feature/unity-client`: see "Test run" below.

## Files

- `server/sim/ruinPerks.js` (new): the perk table and hooks, `perkValue` for the AI.
- `server/sim/actionDefinitions.js`: `RUIN_TYPES` bonus / perk text; `jet_fighter.vsHelicopter`.
- `server/sim/actionProduction.js` (factory factor, port supply), `actionBases.js` (town tax, onEstablished),
  `actionCapture.js` (notice), `actionUnitUpgrades.js` (research factor, MANPADS targeting), `actionOrders.js` (metro pace),
  `actionCombat.js` (jet x1.6), `airSuperiority.js` (priority), `baseMenuDefs.js` (MANPADS line).
- AI: `actionAI.js` (expansion score), `actionAIUpgrades.js` (heli need).
- Client: `unity/Assets/ShatteredEmpires/Runtime/UI/Hud.Action.cs` (ruin card line and tooltip).
- Tools: `tools/ruin-perk-sims.mjs`, `tools/air-answer-duel.mjs`.
- Docs: `docs/GAME_DESIGN.md` (ruin perk table), `docs/balance/UPGRADES.md` (MANPADS row), this file.

## Release notes

- Each city ruin has its own perk while you hold it with a headquarters: towns +40 materials a minute, faster vehicles at industrial cities, faster infantry from the metropolis, free squads at military bases, +20 army limit at ports, faster upgrades from labs.
- A ruin's card shows its type and perk before you capture it, the capture notice names the perk, and a notice confirms it when the headquarters is up. The AI now weighs these perks when it chooses where to expand.
- Rifle squads have a new MANPADS upgrade in place of Marksman: shoulder-launched missiles that wear down and shoot down helicopters and drones, but barely scratch jets. The AI buys it once it has seen your helicopters.
- Fighter jets are helicopter hunters again: their missiles hit helicopters 60% harder, so two bring one down, and they go after helicopters sooner.

## Test run

After `git merge feature/unity-client` (3221864), `npm test` once: 805 tests, 803 passed, 1 skipped, 1 failed: my own
MANPADS targeting test, which placed the aircraft by hand without telling the target index (`targetIndex.moved`), so the
squad saw nothing to shoot at. Fixed in the test (the game code was right); `test/ruinperks-2026-12-22.test.js` then
passed 14/14 and `test/airwing-2026-12-19.test.js` 10/10. `npm run test:load` (skipped by the failing `&&`) ran on its
own and passed 1/1. `spectator-delta` passed in the full run.
