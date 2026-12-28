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

## A2 — Teammates build defences in each other's territory — DONE

**Rules (server/sim/allyBuild.js has the full comment):**
- Who: a **human** player, in a teammate's (same team, `game.allied`) territory or at a teammate's defence slots.
  AI players never build in an ally's land or slots, so an AI can never take a slot its human teammate wants (R54,
  "allied AIs don't target sites their human teammate owns", untouched).
- What: every build-wheel defence (`def.defense`) and neutral infrastructure, trenches, turrets on the ally's empty
  defence slots, and paying for the ally's city wall (City perimeter entry on the ally's base).
- Ownership/cost: the **builder owns, pays (own resources, list price — a teammate's land counts as inside the ring
  of influence, no ×3 surcharge) and its engineers build** field structures/trenches. Slot turrets are the builder's
  (it picks the upgrade path). Exception: an ally-funded **city wall belongs to the base owner** (the ring is one
  structure bound to the owner's HQ, gates open for the owner); it uses no HQ project, so the ally's own projects
  are never held up. A teammate's gate turret counts for the owner's perimeter (they don't pay for it again).
- Limits: building never claims or steals the ally's hexes; structures keep clear of the ally's pads and command
  zone (existing rules), its built roads (existing), its **pending road projects, its wall line (band around the
  wall radius) and its empty defence slots** (new refusal code `ally`, snapped like the other ground refusals).
  Rivals are refused as before.
- Both players are notified (slot turret, wall work).

**Snapshot/UI:** the ally's base now sends `dslots` (team slot mask) and `wallBreaches` to its teammates (existing
fields, more viewers; no protocol bump). Client: selecting an ally's operational base opens a small separate wheel
"Ally's base · name" (`Hud.AllyBase.cs`) with "Your ally's city wall" (cost shown) and a turret for each empty
slot; clicking an ally's defence slot ring opens that slot's turret; placement ghost/snap/errors treat teammate land
as buildable for defences (no surcharge highlight there), and the new `ally` refusal text.

**Not done (proposals):** territory owner dismantling a teammate's structure on its land; teammates' AA counting
for base air cover (`baseAirCover` still owner-only); AI helping a human ally's defences; the influence-ring edge
drawn on the client still ignores teammate land (cosmetic).

## Files
New: `server/sim/allyBuild.js`, `server/sim/devAllyScenario.js` (dev staging `fbally`),
`test/ally-build-2026-12-28.test.js`, `unity/Assets/ShatteredEmpires/Runtime/UI/Hud.AllyBase.cs` (+ .meta).
Edited (shared marked *): `server/sim/actionBases.js`, `server/sim/defenceSlots.js`, `server/sim/actionGame.js`*,
`server/sim/fieldworks.js`, `Hud.Base.cs`*, `Hud.BaseMenu.cs`*, `Hud.TurretChoice.cs`*, `Commander.Rings.cs`,
`Commander.Markers.cs`, `GameBootstrap.FeedbackShots.cs`*, `tools/fb-shots.mjs`.

## Merge notes
- **upgrade1** (owns the base perimeter bar/upgrades layout): expect conflicts in `Hud.BaseMenu.cs` (one line in
  `BaseLayout`: `PerimeterWorkDue(site) ? PerimeterItem(site) : null` — keep the condition wherever the perimeter
  entry ends up; one line at the top of `PerimeterItems` routing an ally's base to `AllyBaseItems`), `Hud.Base.cs`
  (`PerimeterItem` cost adds `WallWorkCost`; `ComputeSubjectKey`/AutoOpen `ally:` subject), `Hud.TurretChoice.cs`
  (`GateTurretsMissing` counts teammates' turrets). If upgrade1 rewrites the perimeter bar, the A1 rule is: the
  wall-building entry must show whenever the wall is missing or breached, regardless of how many turrets stand.
- `actionGame.js`: `siteWire` (ally dslots/wallBreaches) and one line in `stageScenario` (`fbally`).
- `GameBootstrap.FeedbackShots.cs`: one `Want("allybuild")` block, `RunOf` prefix, `fbally` in the stage list.

## Play Mode checks
1. Fill all six defence slots of a Tier II/III base with turrets one by one, no perimeter: the base wheel still shows
   City perimeter with the wall's price; buying it lays the wall.
2. 2v2 or horde co-op with a human teammate: build a bunker/turret/trench in the teammate's territory (list price,
   yours); try the teammate's wall line or an empty slot spot (refused/snapped "In your ally's way").
3. Select the teammate's base: "Ally's base" wheel; build a turret on its empty slot; pay for its wall. The teammate
   sees the turret on its slot and the wall as its own.
4. A rival's territory is still refused.

## Release notes
### Gameplay
- Teammates can now build defences in each other's territory: bunkers, turrets, trenches and other defences, turrets on an ally's empty defence slots, and the ally's city wall. You pay and own what you build; a wall you fund is your ally's.
- Defences you build on a teammate's land keep clear of its wall line, empty defence slots and the roads it is building, and never take its territory.
### Interface
- Select a teammate's base to open the Ally's base wheel: build turrets on its empty defence slots or pay for its city wall.
### Fixes
- Fixed bases with all six defence slots filled by turrets (e.g. at Tier III) offering no way to build their city wall. City perimeter now shows whenever the wall is missing or breached.
- City perimeter now shows the wall's price when only the wall is left to build (it read 0).
