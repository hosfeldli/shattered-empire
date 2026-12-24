# Wall pacing and breach routing (fb/wallpace, 2026-12-23)

Tree: feature/unity-client b2904bae. Nothing pushed.

## Why attackers rarely took walled bases

A 2-player ops diagnostic (D:/se_ffapace/wp/ops.mjs) ran the probe's eight 2-player matches (twin_rivers, fortress_pass, serpentine and mirefen_gap; seeds 1 and 2; 40-minute cap). It logged each AI's posture, targets, army near the target, wall pieces laid and levels raised. Each line below switches off one factor.

| Sim | 2-player matches ended | mean length |
|---|---|---|
| pre-walls (bf5a9f2) | 7 of 8 | 34.7 min |
| walls (b2904bae) | 3 of 8 | 36.7 |
| walls (b2904bae), large rocks off | 6 of 8 | 35.6 |
| wallpace | 3 of 8 | 36.7 |
| wallpace, walls never built | 4 of 8 | 36.7 |
| wallpace, large rocks off | 7 of 8 | 34.5 |
| wallpace, settlement centres unblocked | 3 of 8 | 35.9 |
| no walls, no rocks, no centres | 6 of 8 | 33.4 |

**The main drag is the large rocks, not the walls.** Rocks were added in the same citywalls lane.
- With rocks on, building no walls at all gives back only one ending (4 of 8).
- With rocks off, the walls tree ends 6 of 8, and 7 of 8 with this lane's fixes. That is the pre-walls rate and length.
- A traced example: mirefen_gap s1, 31-37 min. A Final Assault's approach-march waypoint stood on ground a tank cannot stand on (nav.canStand false). The body never reached it, so the bound never advanced, and 100+ troops waited 26 tiles out for six minutes.
- Rock pathing in AI marches needs a lane of its own. It is not changed here.

**Smaller army from wall spending: not the cause.**
- A whole ring costs 120 materials. Mends are a share of that, and the two raises cost 200/40 and 320/120 per base.
- Armies at minutes 20-30 were the same size with and without walls.

**Mending speed: part of it.** Owners mended a breach the moment it opened, even with the attackers standing in it.

**AI caution: not the cause.** The attack odds do not count walls. The siege itself was what stalled:
- Defenders inside a closed ring counted as "threats", so the engage step ran its threats branch. Each order sent the troops at a defender behind the wall, the gate refused them, and they turned on the gate. The next order, 7-8 s later, took them off it again, so the gate never fell.
- Guns and troops with no target stood idle beside the walls. In one trace, 15-26 troops stood within 9 tiles of the headquarters for five minutes.

## Changes

1. **Breach routing (actionOrders.gateRefused, cityWalls.breachMouth):**
   - A hostile unit bound inside a walled base with an open breach is no longer set on the gate. It walks round outside the ring (nav.avoidRoute to a point 1.1 outside the gap), then in through the gap, and on to its goal (u.tacticalResume).
   - Steps refused while it turns away from the gate are tolerated for 8 s. After that, or with a closed ring, the old rule applies (attack the gate).
   - No navigation-graph change. The citywalls2 nav rework (walls in the graph, side-aware) can replace this detour at merge.
2. **Siege (actionAIOps.engage):**
   - When the ring is closed, defenders and emplacements inside it are not fought first, so the breach branch runs: direct fire on the gate, artillery on the headquarters.
   - Troops at the objective with no order and no target attack the headquarters, checked every 8 s.
3. **Mending (cityWalls.wallWork, MEND_CLEAR = 4):**
   - A breach with hostile ground troops within 4 of it is not mended, for anyone. The perimeter purchase then says why (code 'contested').
   - The AI mends a base's breaches at most once a minute (WALL_PACE.mend).
4. **AI wall raises (actionAIWorks.upgrade):** no Sandbag or Concrete raise until the AI fields its army floor (WALL_PACE.army).

Wall costs and HP are unchanged. The walls still stop a human's or an AI's army until a breach is made, and a breach still has to be held to stay open.

## Probe (tools/path-probe.mjs, 16 matches, seeds 1 and 2, 40-minute cap, 2- and 4-player)

| | combined-check2 fix (b2904bae) | wallpace |
|---|---|---|
| arrived / halted short / gave up | 95.2 / 4.8 / 0.0 % | 95.3 / 4.7 / 0.0 % |
| stuck episodes (8 s+), total s | 191, 1800 | 204, 1941 |
| stuck at a gate / at a wall | 27 / 8 | 15 / 7 |
| matches ended (2-player) | 4 of 16 (3 of 8) | 4 of 16 (3 of 8) |
| siege unit-seconds | 6,311 | 4,331 |
| walled bases fell (of walled) | 21 of 81 (26 %) | 24 of 74 (32 %) |
| tick ms mean / p99 | 2.20 / 29.9 | 2.02 / 22.0 |

The ending rate stays at 3 of 8 two-player matches while the large rocks block: see above. This is the baseline to re-run against once fb/citywalls2 (more gates, walls in the nav graph) is merged.

## Tests

- test/city-walls-2026-12-23.test.js:
  - a hostile bound inside a breached ring walks round through the breach, and a closed ring gives no mouth;
  - a breach with hostile troops in it is not mended until they leave.
- The older "breached ring" test now breaches the piece furthest from its tank.
- Full suite: npm test, 905 tests, 904 pass, 0 fail, 1 skipped.

## Release notes

Gameplay
- Troops ordered into a walled city that has a breach now walk round to the gap and go in, instead of stopping to batter the gate.
- A breach can't be rebuilt while enemy troops stand in it: drive them off first. The AI also mends a city's breaches at most once a minute.
- AI sieges of walled cities: the attackers breach the gate instead of chasing defenders behind the wall, and idle troops at the walls shell or storm the headquarters.
- AI players no longer raise their walls to sandbags or concrete before they have a real army.
