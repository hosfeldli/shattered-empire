# Destroyed bases stay destroyed bases (fb/destroyedbase, 2026-12-23)

The user: "Don't have ruins appear when you destroy a player's base, just leave it as a destroyed base."

## What happened before

When a headquarters fell, `actionGame.loseBuilding` put the site's generated ruin type (`site.ruin`: suburb, plant, city, fort, port, academy, farmstead) back on the HQ tile. Every facility on the ring became a facility ruin. The client then drew the site exactly like a neutral city from map generation:
- the ruined city's shells in the middle (`ActionRuin`);
- old town blocks on every parcel that never held a facility (`HistoricalBlock`);
- the dressed town square (`RuinPlaza`);
- weathered, abandoned streets.

A base that had stood for twenty minutes turned back into a pre-war town the moment it fell.

## Change

**Server.**
- A fallen HQ now leaves a ruin of kind `'base'` (the wrecked HQ) instead of `site.ruin`.
- The site records `razedAt` and `razedTier`, the tier of the HQ that fell.
- `siteWire` sends `razed: <tier>` until a headquarters stands there again.
- Nothing in the action rules reads the ruin type:
  - infantry cover checks `ruins.has`;
  - perks, the site card and capture all read `site.kind`;
  - `governor.js` and `resources.js` compare ruin types, but they belong to the legacy ruleset only.
- Capture, restoring the base and its perk work exactly as before.
- Ruined cities from map generation are untouched: they are never razed and keep their generated ruin.

**Saves.**
- `persist.migrateRazedBases` updates older saves on load. A ring base that once had a headquarters (`everEstablished`) and now has no `town` building is marked razed, and the city ruin on its centre tile becomes `'base'`.
- Neutral cities that were never settled stay ruins.

**Client** (`CityRenderer.DestroyedBase.cs`):
- `ObjectiveSite.RazedTier` is decoded from the server's `razed`.
- **The HQ.** The wrecked headquarters stands on its pad. It uses the HQ model's destroyed stage s3 at the tier that fell (`town`, `town_t2` or `town_t3`), with scorch round it and a burnt-out vehicle. A captured base without a new HQ flies its new owner's flag.
- **The compound.** It keeps its slab, ring road, spokes and pads:
  - the roads keep their paved look, not an abandoned town's wear;
  - `TerritoryField` keeps the paved base ground.
- **Battle damage:**
  - broken soot arcs round the HQ pad;
  - fire-blackened patches and shell craters across the slab;
  - every socket a bare dark pad with a broken kerb.
- **The ring and perimeter:**
  - each lost facility is its burnt-out shell on its parcel (`HistoricalFacility`, the staged s3 models), the same ruins a held base shows;
  - parcels that never held a facility stay empty pads, with no old houses;
  - the perimeter line is broken rubble with toppled barrier blocks and gaps.
- **Calm.** Everything is instanced kit parts and ground sectors in the compound's cached record: no fires, no smoke, no small debris speckle.
- **Re-composing.** The site's change test and base-cache key include `RazedTier`, so the compound is composed again when the base falls and when it is restored.
- Once a headquarters stands again, the site is a held base and draws as one. Facility ruins on the ring stay until something is built on them.

## Captures

New staging `fbrazed` (`devFeedbackScenario.stageRazed`):
- the neutral ring city nearest your base becomes a Tier II rival base with four facilities;
- its HQ is destroyed through `loseBuilding`, as in a match;
- `fbrazedold` then puts back what the old rule left, for the before frames;
- mid-run, the capture sends `fbrazedfix`: you take the site and stand a new HQ and a barracks on it.

Command: `node tools/fb-shots.mjs --scenario=razed` (or `razedold`). Group `razed`, about a minute. Shots are in `D:/se_ffapace/razed/before` and `D:/se_ffapace/razed/after2` (`after` is the first pass, before the scorch was made readable):
- `razed_destroyed_{close,low,tactical}`;
- `razed_restored_{close,low,tactical}`.

| View | Before | After |
|---|---|---|
| Destroyed, close | Two-storey ruined town houses on a cobbled square with a fountain, burnt cars on the ring street | The wrecked HQ on its octagonal pad, soot arcs, paved compound |
| Destroyed, tactical | Ruined houses on every empty parcel, the facility ruins among them, grass between | Paved compound with dark empty pads, four facility shells, scorch patches, rubble on the perimeter |
| Restored | New HQ and barracks, old town houses still standing round them | New HQ and barracks, open socket, the remaining facility ruins, sandbag perimeter |

## Tests

- New test `test/destroyedbase-2026-12-23.test.js` checks four things:
  - a destroyed HQ leaves a `'base'` ruin and a razed flag, and the site keeps its kind;
  - the site can be captured by troops, is still razed until an HQ stands, and is restored by a new HQ, which clears the wreck and brings back its perk;
  - generated ruins are unchanged;
  - an old save is migrated, while held bases and never-settled ruins are left alone.
- `npm test` (run once, with fb/aiair in the same tree): 849 tests, 846 passed, 1 skipped. The 2 failures were fb/aiair's and are fixed there; none came from this lane.
- The Windows player build compiled with 0 CS errors.

## Release notes

Visuals
- A base whose headquarters is destroyed now stays a destroyed base instead of turning back into a ruined town: the wrecked headquarters on its pad, the compound's roads and pads scorched and cratered, burnt-out facilities on the ring and broken walls at the perimeter.
- A destroyed base you capture and restore keeps the ruins of its lost facilities until you build on those pads again.
