# shorestuck: AI armies idling on the shore (Stepping Stones)

Lane `fb/shorestuck`. The user's report from a 0.11.0 match (`61388b`, Stepping Stones, 2v2, seed 660660955): "the AI
grouped all of their troops on the shore and they appeared to be stuck". The stuck troops belonged to the enemy AIs
(seats 2 and 3, Shellhaven and Saltpool on the east side).

## Evidence

- Telemetry (`ai_decisions` for match 61388b): seat 2 launched Final Assault after Final Assault (Seawall Isle, Causeway
  Isle, Midsea Isle; 38 to 133 units). Every one ended "Operation ended after bounded recovery" / `withdrew` with
  `launched: false`. Meanwhile seat 2 dug trenches and turrets beside its own base ("Digging in on a stalled front").
- Headless repro (`tools/ai-shore-stuck.mjs`, AI-only, same map and seed): in 8 of 8 matches the late operations stopped.
  Up to 149 of 149 troops stood still for 20+ minutes with **no order at all**, most of them within 2 hexes of water.
  Tracing seat 2 at 1700 s showed the main force with `wpDist` 73.8 and no waypoint. The flank was the same.

## Root cause

A late operation (a Final Assault, or any attack after minute 25) crosses the map in bounds (`approachMarch`,
actionAIOps.js). Each bound's waypoint was placed **on the straight line** from the army to the objective, at
`median - 14` from the objective, and snapped to land within 3.

On an archipelago that line runs over the sea, so no land was found and the force kept no waypoint. Without a waypoint it
gave no order. The body never closed in, and a new waypoint was only computed after the body closed in by 3. That
deadlock lasted until the operation timed out. The AI then picked the next target, the deadlock repeated, and the army sat
by its home shore launch after launch.

Two more straight-line points made it worse:
- The follow-up waves' staging point (`lerp(home, target, .38)`).
- The factories' rally while attacking.

Both landed in the sea. They snapped to the nearest shore, which was often a one-hex bridge exit. In the ally's end save,
held reinforcements were parked exactly on the south bridge exit at (74, 119.5) and blocked the crossing.

## Fix (deterministic, cheap)

`actionAIOps.js`:
- **`routeAlong(game, from, to, defs)`**: one cached coarse A* (`nav.strategic`) for the most restrictive ground class
  the group has (wheeled, then tracked, then infantry), with the route's running length. It returns null when no class
  can make the trip.
- **`pointAlong(game, R, at)`**: the point that far along the route. It moves up to 4 hexes forward (or back) to **open
  ground**, meaning no river, ford or bridge hex and all six neighbours passable, so a crowd never stands in a crossing.
- **`approachMarch`**: each bound is 14 along the ground route from the body's median member (never closer than
  `APPROACH.near - 4` to the objective). It retries every 6 s, so it can never deadlock. It moves only forward, unless
  the body has gained no route ground for `APPROACH.stale` (45 s), for example after a bridge fell; then the bound
  restarts from where the body stands. Route length still to go also counts as progress. A beaten force falls back one
  bound along the route home. With no ground route for any class, it uses the old line, then the normal rally march
  (bridging engineers, routing).
- **`routeStaging`**: the waves' staging point, 38 % along the route, cached per home and target for 60 s.

`actionAI.js`: two small edits outside the production code:
- The factory rally uses `routeStaging`.
- Expansion marches (`marchTogether`) take the base's edge on the route to the site, not on the line.

Cost: one cached A* per force per 6 s, plus one per staging point per minute. Probe wall times are unchanged
(stepping_stones seed 660660955: 111 s before, 107 s after for 60 game minutes).

Human players' group orders were not affected. The cause is in the AI's waypoint placement, not in group routing.

## Numbers (tools/ai-shore-stuck.mjs, AI-only, adaptive, 60 min cap, merged with feature/unity-client bf6ca52)

Stalled means operation troops that moved under 1.5 in 60 s, out of combat, more than 12 from the target. An episode is
at least 8 stalled troops making up 40 % or more of the troops, for 90 s or longer.

| Maps (seeds) | Stalled troop time | Shore share | Stuck episodes | Timeouts | Median length |
|---|---|---|---|---|---|
| stepping_stones (660660955, 1-9), before | 46.2 % | 21853 unit-min | 78 (30589 s) | 8 / 10 | 60 min |
| stepping_stones, after | **0.8 %** | 257 unit-min | **0** | 8 / 10 | 60 min |
| saltmarsh_estuary + twin_continents (1-5), before | 30.7 % | 17653 unit-min | 61 (20210 s) | 5 / 10 | 60 min |
| saltmarsh_estuary + twin_continents, after | **1.3 %** | 123 unit-min | 3 (335 s) | **0 / 10** | 42.9 min |

Stepping Stones still often runs past 60 minutes, as it did before. After the fix the armies do reach each other: bases
change hands, armies trade and "Stalemate (forces at parity)" follows. That is a pacing and balance question for the long
three-lane map, not a stuck army.

## Not done here (for the coordinator)

- Seat 2's "Cleared a ring site at Shellhaven for the strategic programme" every ~29 s is a separate loop. In
  `siloStep`, when the host has no lab it needs 2 free ring sites. It demolishes one spare facility per pass, and the
  freed site is refilled before a second one frees. That code borders the production code the aicomp lane owns.

## Tests

- `test/ai-shore-stuck-2026-12-21.test.js`: Shellhaven's 24-unit Final Assault on Causeway Isle with the planner
  switched off. The straight-line staging point lies in the sea, and the route staging point is reachable. Every
  waypoint is on the army's land region, and the median member has marched 48 in 120 s. Against the pre-fix sim
  (`SE_SIM=dir`) it fails: the troops walk about 18 to the shore and stop.

## Release notes

- Fixed AI armies on island maps (Stepping Stones, Twin Continents, Saltmarsh Estuary) massing on their own shore and standing idle for many minutes. Late assaults now advance along the real land route across causeways and bridges.
- AI reinforcement waves and factory rally points now gather on reachable open ground along the route instead of the shore nearest a point at sea, so they no longer park on bridge exits and block the crossing.
