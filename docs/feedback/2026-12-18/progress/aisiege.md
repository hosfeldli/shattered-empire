# AI against walled cities and assault-column jams (fb/aisiege, 2026-12-24)

Tree: feature/unity-client b164bf53 (citywalls2-4 in). Nothing pushed. Walls, gates, breaches and rocks belong to the citywalls lanes; this lane is the AI side. No wall cost, health or mend values were changed.

## Measurements

The sets are 48 two-player matches: twin_rivers, fortress_pass, serpentine and mirefen_gap, seeds 1-12, with a 40-minute cap. The tools are citywalls4_shots/ops (runops.sh, stats.mjs). Unfinished matches count at 40 min in "mean all".

| Set | Ended | Mean ended | Mean all | twin / fortress / serpentine / mirefen |
|---|---|---|---|---|
| citywalls4 pre-walls | 35 | - | - | - |
| b0: b164bf53 | 28 | 33.5 | 36.2 | 7 / 8 / 5 / 8 |
| a1: leading body | 28 | - | 36.0 | - |
| a2: a1 + SIEGE.idle | 29 | - | 35.8 | - |
| a3: a2 + siege guns + blind bombard | 33 | 33.8 | 35.8 | 8 / 9 / 7 / 9 |
| a4: a3 + walled bypass (final) | 33 | 33.9 | 35.8 | 8 / 9 / 7 / 9 |

Kill conversion is the time a force spends arrived at an objective per headquarters taken:

| Set | Walled, min per kill | Walled kills | Unwalled, min per kill | Unwalled kills |
|---|---|---|---|---|
| b0 | 4.3 | 27 | - | - |
| a3 | 4.9 | 27 | 2.8 | 29 |
| a4 | 4.5 | 29 | 2.6 | 31 |

Arrival is not the gap. About 78-82 % of assault-minutes are spent away from the objective in every set, pre-walls included.

What still separates the final set from pre-walls is the endgame. In the 15 open a4 matches the leader often has 100-145 units against a rival with one or two bases. It takes them one at a time. Each base costs about 3 minutes of march and muster from 40-80 tiles out, then falls in 1-2 minutes. Traced on serpentine s3, civ 0, 31-40 min: Coiltail fell at about 35 min, Upper Bend at 38, and a Final Assault on Wrenby was still mustering 76-94 out at 40.

## What was wrong (siege side)

- **The approach body anchored at home.** A Final Assault takes in every new unit. With 100+ streaming up from the factories, the nearest 70 % reached back to home. The bound was placed ahead of that, went stale and restarted from further back. Meanwhile the front waited 50-75 off the objective.
- **The headquarters was unseen from outside the walls.** engage returned without orders, and a force held clear of a strategic strike, or one that had arrived at 11-16, stood idle. Only the troops within 10 were sent at a seen headquarters.
- **The army mix ignored walls.** Direct fire does not cross walls, but defenders shoot out from behind them. The AI built the same mix it builds against an open town.

## Changes

- **Leading body (actionAIOps.leadingBody, APPROACH.depth 18).** The approach body is the nearest APPROACH.body share of the force, but only the members within 18 of the leading fifth.
- **The whole force at the walls engages (SIEGE.idle 16).** Every idle armed ground unit within 16 of the objective attacks a seen headquarters, checked every 8 s; before, only those within 10 did.
- **Unseen headquarters.** If the force sees any enemy but not the headquarters, its bombard-capable units within 16 shell the objective's site every 8 s, so the barrage does not wait for a spotter.
- **Siege guns (actionAI.siegeWeights, SIEGE_GUNS 1.8).** If the AI knows of a hostile walled base with a headquarters, the build weights of mortar teams, SP artillery and missile batteries are multiplied by 1.8.
- **Walled bypass (actionAI.wallBypass, SIEGE_BYPASS 14).** When closing in, a walled base that is not its owner's last ranks 14 further. An open base on the way is taken first. A rival's last base is never bypassed.

The existing contested-mend rule (MEND_CLEAR, from wallpace) already stops the AI mending under fire, so mending was left alone.

Engineers were not brought to sieges. They only repair (ability 'repair', defensive only) and have no breaching tool. Adding one would be a design change for the citywalls lanes.

## Task 1: assault-column jams (traced, not fixed here)

path-probe --trace on 2p seeds 1-2 at b164bf53 found 61 stuck episodes of 8 s or more. By place: open 32, base court 21, river or ford 5, forest 1, gate 1, wall 1.

The open-ground episodes are mostly narrow terrain necks where only infantry fits, and units pressed against impassable hex edges. Example: serpentine s1 at about (100.4, 45.4), a road with a gap one cell wide for a tank.

"Near barricade@10-15" in the trace means the nearest building is 10-15 away, not adjacent. The field works are not what blocks the columns.

The group-order side was fixed in fb/aimarch: snapped standing points, re-planned bounds, and APPROACH.stall. These jams are now nav and terrain width. I suggest the citywalls/nav lane:
- widens or flags one-cell necks for tracked and wheeled units in the nav grid;
- has the router price them for vehicles.

## Tests

test/ai-siege-2026-12-24.test.js:
- the leading body;
- siege weights with known, unknown, unwalled and own bases;
- the bypass rule, including the last-base exemption.

## Release notes

- AI armies on the march no longer wait for reinforcements still leaving home: the approach follows the leading group, so Final Assaults reach the enemy city sooner.
- AI forces stopped outside a walled city now attack the headquarters together, and their artillery shells the city even when no one can see the headquarters over the walls.
- The AI builds more mortars, SP artillery and missile batteries once it has seen a walled enemy city.
- Late in the match, the AI takes an open enemy base on its way before a walled one, unless the walled base is its owner's last.
