# Iron Front: shorter approaches (2026-12-20)

Branch `fb/ironfront`, from feature/unity-client 782e722. Only the map changed. AI, combat and economy code are untouched.

## Why

Late-game lane, section 4 (`lategame.md`): Iron Front 4v4 AI matches ran a median of 60.6 min, and 3 of 10 hit the
75-min cap. The traces showed both teams in Final Assault for 20–30 min while 85–145-unit armies marched 60–250 tiles to
one base. On this branch the baseline is the same (seeds 1–20: median 60.3, see below).

## What changed (`server/sim/mapCatalog.js`, `iron_front`)

- **Size:** 184 → 152.
- **Features pulled toward the centre:** every authored feature moved toward the Ironworks, by about 0.8 across and 0.85
  along the front. The feature list stayed the same.
- **Starts:** a side's four starts sit closer together (y .23/.42/.58/.77, was .16/.39/.61/.84) and further forward
  (x .19–.20, was .11–.13).
- **Kept the same:**
  - Midmarch, its repair yard and the radar stay on the centre line.
  - The forward works (North Redoubt / South Works), the supply and energy outposts and the uplands behind the line moved
    with the starts.
  - The open fields around each start follow it.
- **Spines:** now y .29–.43 (was .27–.41) and still at x .5. They stay about 21 tiles long, so the three lanes keep their
  shape on the smaller map.
- **Ashwater:**
  - It still runs from the spine's shoulder to the north coast. The path is extended to the edge, so it reaches the coast.
  - Its ford is at (.43, .27), about 11 tiles from the spine's northern end.
  - The flank defense outpost stays about 8 tiles east of the river. The cross-front road waypoint moved from (.5, .2)
    to (.5, .24).
- **Description:** "along a broad front" became "along a tight front". It adds that the Ironworks is "a short march
  from both lines".
- **Lobby preview:** `server/sim/mapPreviews.js` was regenerated with `node tools/map-previews.mjs iron_front`.
- **Test:** `test/action-maps.test.js`. The 4v4 size band is now 150–200 (was 176–200); Iron Front is the only 4v4 map.
  Compass Rose (ffa8) keeps 176–200.
- **Unity:** it has no reference to iron_front or its size.

## Start distances (lobby preview `startSteps`, path steps)

| | before | after |
|---|---|---|
| Same-side neighbours | 41–42 | 25–29 |
| Same side, end to end | 125 | 82 |
| Nearest rival | 141 | 95 |
| Rival range | 141–207 | 95–136 |
| `startReach` (inner / outer seats) | 52 / 71 | 35 / 45 |

The after matrix (seats 0–3 west, 4–7 east):
```
[0,28,53,82,135,119,107,95] [28,0,25,54,119,103,95,107] [53,25,0,29,107,95,104,120] [82,54,29,0,95,107,120,136]
(seats 4-7 mirror these)
```
For reference, Compass Rose has neighbours at 39–41 and rivals at 39–106.

## Match length

Command: `node tools/action-balance.mjs iron_front <seeds> 75 --teams=0,0,0,0,1,1,1,1 --workers=5`. It ran 20 seeds
(1–20) on each map, 4v4 Adaptive AIs, with a 75-min cap. "Median (tool)" is the tool's own figure, the upper middle
value of 20.

| Seed | before (184) | after (152) |
|---|---|---|
| 1 | 58.9 | 37.7 |
| 2 | 55.5 | 70.2 |
| 3 | 48.8 | 59.8 |
| 4 | 69.2 | 38.6 |
| 5 | 63.3 | 34.9 |
| 6 | 63.7 | 58.4 |
| 7 | 60.3 | 40.5 |
| 8 | 62.1 | 53.4 |
| 9 | 46.3 | 49.0 |
| 10 | 47.3 | 44.9 |
| 11 | 72.8 | 41.4 |
| 12 | 72.3 | 37.3 |
| 13 | 64.4 | 39.7 |
| 14 | 73.2 | 64.3 |
| 15 | 49.8 | 45.4 |
| 16 | 61.0 | 38.5 |
| 17 | 41.6 | 58.4 |
| 18 | 44.8 | 39.9 |
| 19 | 47.7 | 46.6 |
| 20 | 50.6 | 40.1 |
| **Median (tool)** | **60.3** | **44.9** |
| Median (mean of the middle two) | 59.6 | 43.2 |
| Quartiles, seeds 1–10 / 11–20 | 48.8–63.3 / 47.7–72.3 | – (20 seeds: 39.7–53.4) |
| Unfinished at 75 min | 0 | 0 |
| Earliest decision | 41.6 min | 34.9 min |
| Decided by minute 15 | 0 | 0 |
| West team wins | 8/20 | 9/20 |

Results by group of seeds (after):
- seeds 1–10: median 47.0;
- seeds 11–20: median 40.8;
- 13 of 20 matches end in 35–47 min.

The long tail is still there: five matches run 58–70 min, against ten over 60 before.

Note on the baseline: it was rerun on this branch and had no unfinished matches. The lategame run had 3; it was a
different build with the same seeds 1–10.

### Iterations

| Version | Size | Starts x | Starts y | Nearest / farthest rival | Seeds | Median | Unfinished |
|---|---|---|---|---|---|---|---|
| v1 | 160 | .19–.20 | .21–.79 | 99 / 146 | 1–20 | 45.3 / 50.8 | 1 (seed 15) |
| v2 (v1, starts .02 further forward) | 160 | .21–.22 | .21–.79 | 93 / 140 | 1–10 | 50.2 | 0 |
| **v3 (final)** | 152 | .19–.20 | .23–.77 | 95 / 136 | 1–20 | 44.9 | 0 |

v1's medians are for seeds 1–10 and 11–20.

The per-seed variance (±15 min for one seed between builds) is larger than the gap between v1 and v2. 20 seeds were
needed before a version could be trusted.

## Verification

- **Map test:** `node --test test/action-maps.test.js` passes. Iron Front stays deterministic, point-symmetric and reachable. Every outpost can be reached and has a road route, and the preview is current.
- **Full `npm test`:** 706 tests, 701 pass, 4 fail, 1 skipped. The 4 failures are timing failures under machine load:
  - Citadel Hill map generation took 8.2 s against an 8 s limit;
  - three spectator / worker message timeouts.

  Rerun on their own, all 4 files pass (34/34). `npm run test:load` passes (1/1).

## Open

- **Median at the top of the band:** 44.9 is at the top of the 30–45 target. The tail (58–70 min, 5 of 20) is still
  there; those are matches where one team holds a single base for a long time.
- **Further levers:** the map is close to its geometric limit. Starts 25 tiles apart on a side is already tight. More
  would need the late-game levers in `lategame.md` §4 (HQ durability per tier, the one-base elimination rule).
- **Not rerun:** Compass Rose was not rerun; the map is unchanged.

## Release notes

**Gameplay**
- Iron Front is smaller (152, was 184) and its two lines of bases face each other across a much shorter no-man's-land, so 4 v 4 armies reach the enemy sooner and big matches finish in about 45 minutes instead of an hour.
- On Iron Front a side's four bases now sit closer together, so allies can reinforce each other faster. The three lanes, the two mountain spines, the flank rivers and the Ironworks in the centre are all still there.
