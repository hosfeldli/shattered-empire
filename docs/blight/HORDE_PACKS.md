# Blight horde packs (server side)

> **Historical (2026-12-19):** the legacy creature roster and its packs were removed (user sign-off on the Mire). What survives here is how the Mire's knots (`blight_mire` units, one per 2x2 block near the players) use the pack record: `n` bodies of `bh` health, the kill caps (`packHit`, `packKillCap`), the kill bounty, trample, burning ground and the army limit. Merge, split, pile, climb, broodsacs, pack growth and the wire slow-down are gone (the Mire treats wire as an obstacle). The Flame Squad unit was folded into the rifle squad's Flamethrowers upgrade (R47); `tools/horde-pack-bench.mjs` was deleted (use `tools/mire-bench.mjs`).

Design: `docs/balance/BLIGHT_HORDE.md` (user-approved). This file is the server contract for packs, the measured
numbers and the build log. Owner: blight-server. Code: `server/sim/horde.js`, `hordeCreatures.js`, `hordePacks.js`,
`hordeDefs.js`, `flames.js`.

## 1. Protocol (stable from 2026-12-14)

Nothing new per unit goes on the wire. A pack is an ordinary unit record of a swarm creature type; the existing
fields carry everything the client needs.

### 1.1 Which units are packs

`ACTION_UNITS[type].pack === true` (also in the ruleset the client receives) for the five swarm kinds:

| type | body radius | pack max | notes |
|---|---|---|---|
| `blight_crawler` | 0.10 | 40 | most of every wave; builds wall piles and climbs |
| `blight_husk` | 0.12 | 40 | raised from dead infantry |
| `blight_spitter` | 0.13 | 20 | ranged acid |
| `blight_mauler` | 0.22 | 10 | wall-breaker |
| `blight_broodsac` | 0.20 | 8 | each body that dies bursts into 6 Crawlers |

Leaper, Bloater, Screamer, Colossus, hives and the Heart stay single units (`pack` absent): draw them as today.

When the horde is big (500 live packs) the pack max rises to x2 and then x3 (80 / 120 Crawlers). Never assume 40.

### 1.2 Unit record fields of a pack

| field | meaning for a pack |
|---|---|
| `extra[8]` (men; binary `F_MEN`) | **n, the bodies in the pack** (1 or more). Changes go out as a full record (like hp). |
| `[6]` hp % | health of the whole pack against its size when it was last formed; cosmetic only |
| position, yaw, vx, vz | the pack's centre and heading, as for any creature (motion records, ~6-10 B per update) |
| `[11]` target | what the pack is fighting (shown units only) |
| flags bit 0 | in combat in the last 1.5 s |

**Footprint.** The pack's ground radius is a pure function of its kind and n, the same on server and client:

    R(kind, n) = bodyRadius(kind) * (1 + 1.2 * (sqrt(n) - 1))

(Crawler: n 1 -> 0.10, 12 -> 0.40, 40 -> 0.74, 120 -> 1.39.) Lay the bodies out in a jittered disc of radius R,
seeded by unit id and body index (design §Drawing). The server hit-tests against R.

### 1.3 Events (`k: 'horde'`, existing keys only)

| `o` | fields | meaning |
|---|---|---|
| `split` | `s` source pack, `t` new pack, `d` bodies moved, `ax az` source, `bx bz` new pack | a pack split (over its max, or blocked on one side) |
| `merge` | `s` absorbed pack (gone), `t` surviving pack, `d` bodies moved, `ax az` absorbed, `bx bz` survivor | two packs became one |
| `pile` | `s` pack, `t` wall building id, `d` pile height in bodies (0 = pile gone), `bx bz` wall face point, `ty` kind | a wall pile grew or fell (sent when the height changes by 2+, or reaches 0) |
| `climb` | `s` source pack, `t` far-side pack, `d` bodies that went over, `ax az` wall face, `bx bz` landing point | bodies climbed the wall (batched, at most 2 events/s per pile) |
| `burst` | `s` broodsac pack, `t` pack the crawlers joined, `d` crawlers, `bx bz` | broodsac bodies burst (was: one creature) |
| `rise` | `s` husk pack, `d` husks, `bx bz`, `ty` the fallen unit type | husks rose (now one pack per rising) |
| `trample` | `s` vehicle, `t` pack, `d` bodies crushed, `bx bz` | a tracked vehicle drove through a pack |
| `spawn` / `surge` / `burrow` | `d` = **bodies** (was creatures) | unchanged otherwise |

Body deaths have no event: the client sees n fall in the record. Play the deaths on the bodies nearest the last
`fire` (`t` = pack id) or `impact` (`bx bz`) at that pack; a fall with no such event nearby is fire or a trample.

### 1.4 Flamethrowers and burning ground

* Flame troopers: a rifle squad with the Flamethrowers upgrade line (R47; the old `flame_squad` unit loads as one), weapon `flamer`, `WEAPON_KEYS` index 22. Its `fire` event
  (`k: 'fire'`, `w` = flamer) means a cone from `ax az` toward `bx bz`; the cone's half-angle is
  `WEAPONS.flamer.cone` (radians) and its length the unit's range.
* `{ k: 'blaze', a: tile, b: tile, bx, bz, r, f, ow }`: ground at (bx, bz), radius r, burns for f seconds (owner ow).
  Packs will not step into it and lose bodies while they stand in it. Only in matches with the Blight.

### 1.5 Wire

Building type `wire` (field defence, Tier I, rotatable like the barricade: `width`, `depth`). It does not block
movement. Blight packs cross it at half speed and wear it down. An ordinary building record.

### 1.6 Horde block (`msg.horde`)

| key | meaning |
|---|---|
| `live` | live **bodies** (was creatures) |
| `pk` | live packs (new) |
| `rs` | bodies waiting in the reserve at the spawns (new) |
| `cap` | live body budget (bodies past it wait in the reserve) |
| `total`, `left` | the wave's bodies, and those still to kill |
| `el` | elite levels: always empty now (elites are gone) |

### 1.7 Army limit

In an objective-horde match `capacity` (the civ wire) is `{ used, queued, reserved, pending, limit: 99999,
unlimited: true }`. Show the unit count with no maximum. Outbreak matches keep the normal limits.

## 2. Measurements (2026-12-14)

`tools/horde-pack-bench.mjs` (deleted 2026-12-19; `tools/mire-bench.mjs` measures the Mire): Hollow Vale, 2 Brutal AI defenders, forced horde groups at the lane spawns, every
viewer encoded with the binary encoder (each player's camera on its nearest gate, plus a spectator). Horde step = the
whole `hordeStep` (flow fields included); creatures = the creature loop only; tick = the whole game tick.

| Run | live bodies (mean / max) | packs max | horde step ms median / p95 / p99 | creatures p95 | tick ms median / p95 / p99 | player KB/s raw (deflated) | spectator KB/s |
|---|---|---|---|---|---|---|---|
| 5,000 crawlers, 40 s, no army | ~5,000 | 125 | 0.19 / 2.82 / 6.8 | 0.58 | 0.79 / – / 8.03 | 16.8 (5.4) | 32.3 (11.6) |
| 5,000 crawlers, 120 s, 24-unit army each | 4,067 / 5,000 | 125 | 0.47 / 3.66 / 8.73 | 1.22 | 1.19 / 5.5 / 10.9 | 18.6 (6.9) | 27.0 (11.0) |
| same, packs of 10 (merging collapses them) | – | 134 | 0.32 / 3.01 / 7.17 | – | – / – / 8.85 | 21.6 (7.8) | – |
| 20,000 bodies, 90 s, army 24 | 8,780 / 17,472 | 411 | 0.83 / 4.49 / 8.97 | 2.1 | 1.9 / 6.26 / 11.5 | 24.5 (9.3) | 40.8 (18.5) |

Budgets: horde step under 3 ms, whole tick within the 100 ms interval, no new per-unit bytes.
- The creature loop is well inside 3 ms at 5,000 bodies (p95 0.6-1.2 ms) and at 17,000 (p95 2.1 ms).
- The horde step's p95/p99 spikes are the **flow-field rebuilds** (soft every 25 ticks, hard/flank every 50; field p99
  7.5-7.8 ms on Hollow Vale's 12,544 tiles), which existed before packs. Open item: spread the rebuild over ticks.
- Network: a pack is one unit record (the body count rides the existing men field), so 5,000 bodies cost about what 125
  units did. The player stream stays under 25 KB/s raw, under 10 KB/s deflated, at 17,000 bodies.
- `node tools/scale-bench.mjs --seconds=20 --warm=5 --verify`: 1,134 frames, 0 mismatches.

## 3. Rules worth knowing (server)

- A pack's health is `(n - 1) * bh + front`; `n = ceil(hp / bh)`. `packHit` (hordePacks.js) caps the health a hit takes
  by the weapon's kill limit (rifle 3, MG 6, coax 4, flamer 6 bodies; a blast kills the share of the footprint inside
  60 % of its radius in full and the outer ring at half; a direct shell `he * 5`). Below the cap it is plain damage.
- `hordeHit` runs after every hit on a Blight unit: counts the bodies lost, credits kills, score and the bounty
  (0.25 materials a body, 3 a special, 60 a boss) and queues Broodsac bursts (6 crawlers a body).
- Merge / split run every 10 ticks per pack (`packShape`); splits and climbs are queued and applied after the creature
  loop (`packOps`), so the live list never changes mid-loop. Pack size grows x2 at 80 % of the pack budget (500 packs)
  and x3 at it.
- Live body budget `h.cap` (6,000 + 1,500 per extra player, max 16,000, x tier `cap`); groups past it wait in the
  reserve (`rs`) at their spawn.
- Burning ground: `h.blaze` rows `[tile, until, owner, x, z, r]` (saved); burning hexes kill 3 bodies per pack every
  half second; packs never step into them. Wire (passable building, not an obstacle): packs cross at half pace and
  wear 1 hp per pack per half second. Tracked hulls moving at speed ≥ 0.15 crush 4 bodies per half second; a pack of
  20+ slows them to 60 % pace.
- Saves: horde state `v: 4`; restore recovers a missing `v` / `civ`. Packs keep kind, count and health; the
  unit-health migration in persist.js skips Blight creatures.
- Tests: `test/horde-packs.test.js` (bodies conserved through merge, split, climb, Broodsac burst; damage conserved
  and kill caps; save/restore; trample; burning ground and flamers; wire; army limit; pack growth). Since 2026-12-19 the file tests knots, the old-save load, trample, burning ground, the army limit and the flow fields.

## 4. Balance sims (2026-12-14, after packs)

`tools/blight-sim.mjs`, random pangaea 152, Brutal AI defenders, seed 3, 45 game minutes (files in
D:/Projects/se_scratch/sim_matrix.json, sim_vet1.json). The wave the defenders were overrun on ("≥ N" = standing at the
time limit); "before" is the 2026-12-13 difficulty pass (BALANCE.md §8, 30-minute runs):

| Mode (2 AI) | Recruit | Veteran | Nightmare | Apocalypse |
|---|---|---|---|---|
| Survival | ≥ 12 → **≥ 17** | 12 → **≥ 18** (peak 3,328 live bodies, 30,837 killed) | 7 → **12** | 5 → **5** |
| Holdout | won → **won** (12/12) | 12/15 → **won** (15/15, 38 min) | 7/20 → **12/20** | 5/25 → **5/25** |
| Purge | ≥ 11 → **won** (wave 10) | 11 → **15** | 6 → **7** | 4 → **5** |
| Versus (1 v 1) | 5 → **6** | 4 → **6** | 3 → **5** | 3 → **4** |

Solo Veteran Survival (1 AI, seeds 3 / 4 / 5): overrun on waves **10 / 6 / 15**. The AI is a floor (it feeds infantry
to the packs, builds no wire or flamers, and rarely fortifies the gate); the design target (a person usually ends
between waves 18 and 25) needs a human play test. With two AI defenders Veteran now lasts past wave 18. Knobs if a
person finds it too easy or too hard: `wavePoints` (30 x wave^1.6), `hordeScale` hp growth (+1 % a wave, max 1.5),
the specials' `every`/`from`.

Cost in these runs: creature step p95 ≤ 1.2 ms; whole-tick median ≤ 7.4 ms; the tick p99 (30-67 ms in the long
Recruit/Veteran runs) comes from the AI defenders' armies, which grow large with no army limit.

## 5. Round 2 (2026-12-14)

**Background flow fields** (hordeCreatures.js `fieldWork`): the soft / hard / flank fields are rebuilt one at a time,
`FIELD.budget` = 1,500 settled hexes a tick, into a spare buffer swapped in when done (cadences staggered: soft every 25
ticks, hard at 16 of 50, flank at 41 of 50; the old schedule built soft and hard on the same tick). Only a missing field
or a breach (soft) is built at once. The build in progress lives in `h.fields` (`jKind`, `jN`, `jWant`, `jSettled`, byte
views `jDir`, `jFW`, `jWANT`, `jDanger`, `jHT`, `jHK` while one runs), so a save taken mid-build restores exactly
(test: horde-packs "flow fields build in the background"). Cost on Hollow Vale: 0.57 µs a settled hex (best of 40), so
a tick's share is at most ~0.9 ms plus seeding (median 0.06 ms), where one build was 2.4-7 ms and two could land
together. The machine was heavily loaded during the round-2 pack benches (other processes at 88 % CPU; the same
config's tick median doubled), so their absolute p95s are not comparable with §2; please re-measure on a quiet
machine. In the blight sims the field share's p95 is now 1.4-2.0 ms and the creature loop's p95 ≤ 1.2 ms.

**Blight AI** (actionAI.js): a Flame Squad per seven units in any Blight match (since R47, rifle squads that buy the Flamethrowers line); `GATE_WORKS` puts three wire lines in
front of the gate barricades; on maps without lanes the AI holds and fortifies the front toward the nearest hive
(`horde.blightFront`, laneHold's shape) instead of only the headquarters. **AI army size**: in a no-limit match the AI
plans to `aiArmyLimit` (actionProduction.js: 170 / 260 / 360 capacity by era); players stay unlimited.

**Wave curve**: `wavePoints` 30 w^1.6 → **20 w^1.75** (`WAVE_CURVE`): gentler waves 2-9, steeper from wave 15.

Sims (random pangaea 152, Brutal AI, seed 3 unless noted; files D:/Projects/se_scratch/sim_matrix_r2.json):

| | Recruit | Veteran | Nightmare | Apocalypse |
|---|---|---|---|---|
| Solo Survival, seeds 3 / 4 / 5 | | **17 / 12 / 16** (round 1: 10 / 6 / 15; AI changes alone: 22 / 7 / 15) | | |
| Survival (2 AI) | ≥ 17 | ≥ 18 | 15 | 7 |
| Holdout (2 AI) | won 12/12 | won 15/15 | 15/20 | 7/25 |
| Purge (2 AI) | won | 18 | 12 | 5 |
| Versus (1 v 1) | 6 | 5 | 6 | 4 |

Tick cost in these runs: median ≤ 3.5 ms, p99 7-24 ms (round 1: 30-67 ms in the long runs, from AI armies growing
without end).

**Creature shape fix**: creatures are now built with `makeUnit` (every UNIT_KEYS field in order) and then the Blight's
own fields. Built as a bare literal, a creature gained engine fields such as `waitingCrossing` at its end while a
restored one had them in place, so a restored match's state hash drifted once creatures waited at a crossing.
