# Lane allybuild — progress (2026-12-28b)

Branch `fb/allybuild` (from feature/unity-client 0511a9a1).

## A1 — Tier III base with no option to build walls — DONE

**Report:** a player had a Tier III base and no way to build its walls.

**Evidence (telemetry, read-only):** match `2c5273` (server 9eb12bf = 0.18.0), human seat 1: four Tier III bases
(Greenhollow, Eastforge, Millbank, Westmead), each with 5–6 `city_turret` and zero `city_wall` / `city_gate`. Match
`8ee958` seat 1 the same pattern (11 turrets, 0 walls).

**Causes found and fixed**
1. *Client, the real cause:* the base wheel showed the **City perimeter** entry only while
   `DefenseCount < 6 || WallBreaches > 0`. `DefenseCount` counts the perimeter pieces *including* the six slot
   turrets, so a player who filled all six defence slots one at a time (possible from Tier II; perimeterTurret) and
   never bought the perimeter lost the only entry that lays the wall. The Walls entry (raise walls) only shows once a
   wall exists, and a slot turret's own wheel only offers that turret. Result: no wall option at all, at any tier.
   Fix: `Hud.BaseMenu.BaseLayout` uses `PerimeterWorkDue(site)` (wall missing, breached, or gate turrets missing).
2. *Client, secondary:* the City perimeter entry's price read 0 when only the wall was due (the gate turrets stand):
   the cost only summed the missing gate turrets. `Hud.Base.PerimeterItem` now adds the wall's own price
   (`WallWorkCost`: the full ring, or ring × level × breached share).
3. *Server — checked, not at fault:* a probe over 3 build styles × 6 seeds × 4 bases at Tier III with full pads and
   six slot turrets: `fortifyBase` always succeeds (10–13 pieces, closed cover .73–1.02). Trenches and rubble on the
   wall line, a wall laid at Tier I then tier-ups, and breach mending were also checked; tests now pin all of that.

**Test:** `test/ally-build-2026-12-28.test.js` (A1 tests: full Tier III with six slot turrets and no wall lays the
ring and pays the wall only, then raises to level 3; four seeds × four start bases at Tier III all lay closed walls
with gates; trench + rubble on the line, Tier I wall persisting through tier-ups and mending).

## A2 — Teammates build defences in each other's territory (outside their bases), and they count towards your cover — DONE

User follow-up (2026-12-28): "Don't let friends build in your base, it should count towards your cover."

**Rules (server/sim/allyBuild.js has the full comment):**
- Who: a **human** player, on a teammate's (same team, `game.allied`) territory. AI players never build on an ally's
  land (R54, allied AIs not targeting sites their human teammate owns, untouched).
- What: build-wheel defences (watchtowers, bunkers, anti-armour emplacements, AA batteries, artillery emplacements,
  …), neutral infrastructure (radar, field repair) and trench lines.
- Where: on the teammate's land **outside its bases**. Inside a base — the city ring out to the wall line plus a 0.5
  band beyond it — on its defence slots and on roads it is building, nothing goes up: refusal code `ally` (snapped
  outward like other ground refusals when a clear spot is near), trench hexes refused with code `ally`.
  A base's defence slots, its city wall and its projects are the owner's alone (perimeterTurret / baseDefenses are
  owner-only, as before this lane).
- Ownership/cost: the builder owns, pays (own resources, list price — a teammate's land counts as inside the ring of
  influence, no ×3 surcharge) and its engineers build. Building never claims or steals the ally's hexes.
- Cover — the teammate's defences count for the base owner (measures changed):
  1. **Base air cover** (`actionUnitUpgrades.baseAirCover` → `cityAA` → `actionAir.cityHasAA`, the headquarters'
     flak, and the site wire's `aa` flag via `airCoverWire`): a finished AA Battery of the base owner **or a teammate**
     within `BASE_AA_REACH` = 6 of the base centre (the wall line is 3–3.6 out) now gives the base its anti-aircraft
     umbrella, like an anti-air perimeter turret. Note: this also counts the owner's own AA Batteries beside the base
     (before, only an AA perimeter turret or the centre turret's fuze did).
  2. **AI defence quotas** (`actionAIWorks.fieldNear`, used by defendBase/axis spots/AA and artillery checks/threat
     spots): an AI counts its human teammates' field defences near its bases as its own, so it doesn't double them up.
  3. Already team-wide, unchanged: trench cover for a teammate's troops in your trench (fieldworks.trenchCover, earlier
     commit), field repair (`repairAround` is `allied`), missile interception (any non-hostile interceptor), wall gates
     (closed only to hostile units).
- Selecting a teammate's base opens nothing (as before this lane); the server sends teammates no `dslots`/`wallBreaches`.

## Files
New: `server/sim/allyBuild.js`, `server/sim/devAllyScenario.js` (dev staging `fbally`),
`test/ally-build-2026-12-28.test.js`.
Edited (shared marked *): `server/sim/actionBases.js`, `server/sim/actionGame.js`* (stageScenario line, airCoverWire
index), `server/sim/actionUnitUpgrades.js` (baseAirCover, coversBase), `server/sim/actionAIWorks.js` (fieldNear),
`server/sim/fieldworks.js`, `Hud.Base.cs`*, `Hud.BaseMenu.cs`*, `Commander.Rings.cs`, `Commander.Markers.cs`,
`InputFacade.cs`* (`FbMouse` capture override), `GameBootstrap.FeedbackShots.cs`*, `tools/fb-shots.mjs`.

## Merge notes
- **upgrade1** (base wheel rework): `Hud.BaseMenu.cs` one line in `BaseLayout`:
  `PerimeterWorkDue(site) ? PerimeterItem(site) : null` — keep that condition wherever the perimeter entry ends up (A1:
  the wall entry must show whenever the wall is missing or breached, however many turrets stand). `Hud.Base.cs`:
  `PerimeterItem` cost adds `WallWorkCost(site)` (defined just above `PerimeterProject`, with the `FbOpenBase` capture
  hook). No other Hud edits remain (the ally's-base wheel, Hud.AllyBase.cs, is gone).
- `actionUnitUpgrades.baseAirCover`: one extra line in its loop (`coversBase`); if upgrade1 changes the perimeter AA
  level rule, keep the `coversBase` check.
- `actionGame.js`: `wireIx` collects `aaField`, `airCoverWire` checks it; one `stageScenario` line (`fbally`).
- `InputFacade.cs`: `FbMouse` (null except in capture runs) prefixed to both `MousePosition` definitions.
- `GameBootstrap.FeedbackShots.cs`: one `Want("allybuild")` block, `RunOf` prefix, `fbally` in the stage list.

## Play Mode checks
1. Fill all six defence slots of a Tier II/III base with turrets one by one, no perimeter: the base wheel still shows
   City perimeter with the wall's price; buying it lays the wall.
2. 2v2 or horde co-op with a human teammate: build a bunker / AA Battery / trench on the teammate's land outside its
   wall (list price, yours). Try inside its wall or on its wall line: refused ("Inside your ally's base") or moved out.
3. Select the teammate's base: no wheel opens; its empty slots are not drawn for you.
4. Your AA Battery within ~6 of a teammate's base: its headquarters fires flak at aircraft (base shows AA cover).
5. A rival's territory is still refused.

## Release notes
### Gameplay
- Teammates can build defences in each other's territory outside their bases: bunkers, turrets, AA batteries, trenches and more. You pay the normal price and own what you build. Inside a teammate's walls, everything stays theirs.
- A finished AA Battery beside a base (yours or a teammate's) now gives that base its anti-aircraft cover: its headquarters fires flak at aircraft.
### AI
- AI teammates count the defences you build near their bases and build fewer duplicates there.
### Fixes
- Fixed bases with all six defence slots filled by turrets (e.g. at Tier III) offering no way to build their city wall. City perimeter now shows whenever the wall is missing or breached.
- City perimeter now shows the wall's price when only the wall is left to build (it read 0).
