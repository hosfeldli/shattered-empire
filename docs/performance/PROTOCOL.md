# Snapshot protocol (server → client), Scale Phase 2

## Progress (server agent; newest first)

| date | item | status |
|---|---|---|
| 2026-12-13 | server engine round 6: adaptive tick rate (§7). Snapshots stay 5 Hz with exact game-time stamps (units ahead of game time sent at their position at the stamp); econ `perf.hz` (motion steps per second); `tick` advances 1-2 per step. Additive only | measured (server); Unity check pending (editor lock), Hermite proxy in IMPLEMENTATION_LOG round 6 |
| 2026-12-12 | server engine round 5: `snap-bin-v1` unit sections encoded on a snapshot helper thread (`server/snapPipeline.js`, `snapHelper.js`); frames are byte-identical (scale bench `--verify`), message order per connection unchanged. No wire change | measured |
| 2026-12-12 | server engine round 2 (activity tiers, presence gating, autosave helper thread): no protocol change | written, untested |
| 2026-12-12 | `snap-bin-v1` binary snapshot frames (§2) | server written, untested; client to implement |
| 2026-12-12 | team pings, refusal codes (§5) | server written, untested; client (ui) to use |
| 2026-12-12 | unit flag bits 17–21 (combat), geo byte 5 features (maps), lobby `ffa7`/`ffa8` + `mapGen` (§6) | ratified / server written |
| 2026-12-12 | `snap-compact-v1` (§1) | server + client written (previous agent) |

Status: 2026-12-12. Server side written (`server/delta.js`, `server/snapBinary.js`, `server/worker.js`,
`server/protocol.js`). This file is the contract for the client decoder. Everything here is negotiated per connection
in the `hello` handshake (`caps`); a client that does not ask for a capability keeps getting exactly what it got before.

| capability | what it changes | client status |
|---|---|---|
| `udelta` | per-viewer unit / path deltas (JSON) | implemented |
| `econ-delta-v1` | sites, buildings, battlefield as versioned keyed deltas; ruins / cities gated (header of `server/delta.js`) | implemented |
| `snap-compact-v1` | JSON `um` motion-only unit records, `wpt` route trims, `{c:'view'}` camera interest, unit full refresh every 300 rounds (§1) | implemented (baseline) |
| **`snap-bin-v1`** | **snapshots as one binary WebSocket frame: JSON part + varint unit / route section (§2)** | implemented (client-perf, Client Phase 3; untested) |

Precedence: a connection that negotiated `snap-bin-v1` **and** `udelta` **and** `econ-delta-v1` in an action match
gets binary snapshot frames; `snap-compact-v1` is then not used for snapshots (it stays valid for older builds). Without
all three, the server falls back to `snap-compact-v1` (if asked) or plain `udelta`. Ask for all of them:
`["geo","udelta","action-rts","ring-cities-v1","econ-delta-v1","snap-compact-v1","snap-bin-v1"]`.
Spectators share one channel: binary only when every connected spectator negotiated it (as for every capability).

Only snapshot messages (`t: 's'`, 5 Hz; the 1 Hz ones carry `econ`) change. Every other message (`welcome`, `ack`,
`note`, `geo`, `paused`, `over`, ...) is still a JSON text frame. Frames arrive in order on the one WebSocket, so a
binary snapshot sits exactly where the JSON snapshot used to.

## 1. `snap-compact-v1` (baseline, unchanged)

As in the header comment of `server/delta.js`:
- `um: [id, tile, x, z, yaw, vx, vz, id, tile, ...]` flat; a unit whose record changed only in tile and `extra[0..4]`.
- `wpt: { id: k }` drop the first k points of the held route preview (`wp`); `wpg: [ids]` route previews removed.
- Interest: client sends `{ c: 'view', x, z, hw, hh }` (camera centre and half extents in world units, ~2 Hz). Motion-
  only changes of units outside the rect (+6 units) go out every 5th round (1 Hz). A rect older than 5 s is ignored.
- Full unit refresh every 300 rounds (a message without `d`).

## 2. `snap-bin-v1`: binary snapshot frames

A snapshot is ONE binary WebSocket frame (opcode 2). Multi-byte fixed fields are little-endian.

### 2.1 Header (8 bytes)

| offset | type | value |
|---|---|---|
| 0 | u8 | magic `0x53` ('S') |
| 1 | u8 | format version `1` (a client must drop a frame with another version and ask for a resync, `{c:'resync'}`) |
| 2 | u8 | flags: bit 0 `FULL` (the unit section is the complete set: clear every unit and every route preview first), bit 1 `DICT_RESET` (reset the string table to `[null]` before reading this frame's strings). Other bits 0. |
| 3 | u8 | reserved (0) |
| 4 | u32 | `jsonLen`: byte length of the JSON part |
| 8 | jsonLen bytes | the JSON part, UTF-8 |
| 8 + jsonLen | ... | the unit section (2.3) to the end of the frame |

### 2.2 JSON part

A normal `t: 's'` snapshot object exactly as an `udelta` + `econ-delta-v1` client gets it today (`time`, `tick`, `vis`,
`tiles`, `ev`, `wx`, `res`, `pickups`, `obs`, `sites` / `sv` / `sd`, and on econ rounds `econ`, `buildings` / `bv` /
`bd`, `bf` / `bfv` / `bfd`, `ruins`, `cities`, `fw`, `trenchWorld`, `urban`, `pace`, `perf`, ...) **minus every unit
and route field**: `units`, `paths`, `ug`, `pg`, `um`, `wp`, `wpt`, `wpg` are never present. `d: 1` is present when the
unit section is a delta and absent when it is FULL (same meaning as before; the econ fields' keyed versions work as in
`econ-delta-v1` independently of it). `reset: 1` (spectator follow / fog change) still comes in the JSON part.

**Apply order:** decode and apply the JSON part first (as a snapshot with no unit fields: it must not clear units),
then the unit section.

### 2.3 Unit section

Two integer encodings:
- `uv`: unsigned LEB128 (7 bits per byte, low group first, high bit = more bytes follow). Values < 2^53.
- `sv`: zigzag then LEB128: `v >= 0 → 2v`, `v < 0 → -2v - 1`. Decode `u → (u & 1) ? -(u + 1) / 2 : u / 2` (use
  arithmetic, not 32-bit shifts: values can exceed 2^31 in theory; in practice they fit in int32).

Layout, in this order:

```
uv  nStrings                      string table additions
    nStrings × { uv byteLen; byteLen bytes UTF-8 }      appended in order: index = table length before appending
uv  nFull                         full unit records (2.4)
    nFull × FullRecord
uv  nMove                         motion records (2.5)
    nMove × MoveRecord
uv  nGone                         units that left this viewer's view (or died)
    nGone × { sv idDelta }
uv  nRoutes                       route previews (2.6)
    nRoutes × RouteRecord
uv  nRoutesGone                   route previews to drop
    nRoutesGone × { sv idDelta }
```

**String table.** Per connection: starts as `[null]` (index 0 = null) and is reset to `[null]` on a frame with
`DICT_RESET` (the first frame of every new encoder: welcome, rejoin, spectator reset). Strings are unit type keys and
unit modes; they are added the first time they are used and never removed until a reset. A record refers to a string
by index (`uv`).

**Ids** in every list are delta-coded within that list: the first `idDelta` is relative to 0, each next one to the
previous id of the same list (`id = prev + sv`). Lists are in the server's unit order (not necessarily sorted), so
deltas can be negative.

### 2.4 FullRecord

A unit new to the client, or one whose non-motion fields changed (it replaces the client's record whole). Fields:

| # | enc | field | JSON record index |
|---|---|---|---|
| 1 | sv | idDelta | `[0]` id |
| 2 | sv | owner | `[1]` |
| 3 | uv | type (string table index) | `[2]` |
| 4 | sv | tile | `[3]` |
| 5 | sv | hp % (0–100) | `[6]` |
| 6 | sv | flags | `[8]` |
| 7 | uv | mode (string table index; 0 = null, i.e. not own) | `[9]` |
| 8 | sv | stance index | `[10]` |
| 9 | sv | target id (0 = none / not shown) | `[11]` |
| 10 | sv | veterancy (0–3) | `[14]` |
| 11 | uv | air present (0 / 1); if 1, then 7 × sv: the `airWire` array | `[18]` (null when 0) |
| 12 | sv | x × 1000 | `[20][0]` = value / 1000 |
| 13 | sv | z × 1000 | `[20][1]` |
| 14 | sv | yaw × 1000 | `[20][2]` |
| 15 | sv | vx × 100 | `[20][3]` = value / 100 |
| 16 | sv | vz × 100 | `[20][4]` |
| 17 | sv | ability cooldown × 2 | `[20][5]` = value / 2 |
| 18 | sv | altitude × 1000 | `[20][6]` |
| 19 | sv | kit bits | `[20][7]` |
| 20 | sv | men | `[20][8]` |

The JSON record the client used to get is exactly
`[id, owner, type, tile, -1, 0, hp, 100, flags, mode, stance, target, 0, 100, vet, 0, 0, 0, air, -1, [x, z, yaw, vx, vz, ability, alt, kit, men]]`;
the constant fields are not sent. Dividing the integers as listed gives the same doubles as parsing the JSON numbers
(the server rounds with `Math.round(v * s) / s` and sends `Math.round(v * s)`).

### 2.5 MoveRecord

A unit the client holds whose only changes are motion fields. Deltas are against the value the client holds (the last
value it was sent for that unit), in the quantised integer units of 2.4:

```
sv idDelta
uv mask            bit 0 tile, 1 x(×1000), 2 z(×1000), 3 yaw(×1000), 4 vx(×100), 5 vz(×100), 6 ability(×2), 7 altitude(×1000)
for each set bit, in bit order: sv delta      new = held + delta
```

Keep the held quantised integers per unit (or recompute `Math.round(value × scale)` from the held double: exact for
these values). x wraps on wrapped worlds: a delta can be about a whole world width; apply it literally (the server's
next value is already wrapped).

**Interest:** the client should send its camera rect `{ c: 'view', x, z, hw, hh }` as for `snap-compact-v1` (~2 Hz).
Motion-only changes of units outside it (+6 units) are sent once a second instead of 5 times; every other change, a unit
appearing and a unit leaving still go out at once. Off-screen units therefore move at 1 Hz on the minimap.

### 2.6 RouteRecord (own units' route previews; every unit for a god-view spectator)

Points are quantised ×100 (`[x, z]` = integer / 100), up to 18 per route, the unit's next waypoints.

```
sv idDelta
uv kind
kind 0 (replace):  uv n; n points: the first as (sv x, sv z) absolute, each next one as (sv dx, sv dz) from the previous point
kind 1 (continue): uv k; uv m;  drop the first k points of the route the client holds, then append m points, the first
                   as (sv dx, sv dz) from the LAST point kept after the drop, each next one from the previous point
```

kind 1 is only sent when at least one held point remains after the drop. A unit with no route preview any more (arrived,
stopped, left view) is listed in `RoutesGone`. A FULL frame sends every route as kind 0 after clearing.

### 2.7 Errors and resync

- A MoveRecord or a kind 1 RouteRecord for a unit the client does not hold: skip it (read its fields) and send
  `{ c: 'resync' }` once; the server's next econ round carries the keyed fields whole, and the unit section becomes whole
  within 300 rounds at the latest (a dedicated unit resync is not needed: the FULL refresh covers it).
- The keyed econ fields (`sd`, `bd`, `bfd`) and their version checks work exactly as in `econ-delta-v1`.

### 2.8 Reference implementation

`binaryApply(state, frame)` in `server/snapBinary.js` decodes a frame into `{ units: Map(id → JSON-layout record),
routes: Map(id → [[x, z], ...]), dict }` and returns the JSON part. It is the executable form of this section; the C#
decoder should give the same records.

## 3. Sizes (expected; the final scale-bench numbers are in IMPLEMENTATION_LOG.md, Scale Phase 2)

A moving unit in view costs about 6–9 bytes per round (id delta 1, mask 1, x 2, z 2, sometimes yaw / velocity), against
~120 bytes of JSON per record (udelta) and ~40 in `um`. A route preview that advanced by one waypoint costs ~6 bytes
(kind 1, k = 1, m = 1). Frames are still permessage-deflated by the server (threshold 1 KB).

## 5. Other server messages added in Scale Phase 2

**Team pings** (client → server, JSON): `{ t: 'cmd', rid?, cmd: { c: 'ping', x, z } }` (world units). Server → every
connected member of the sender's team, the sender included, and the spectator channel when it follows that team:
`{ t: 'ping', from: civId, x, z, time }` (x, z to 0.01; time = match seconds, 0.1). Rate limit 4 per 2 s per player.
With a `rid`, the sender also gets `{ t: 'ack', rid }` or a refusal `{ t: 'ack', rid, error, code, reason }`
(`code`: `rate` or `no_point`). Nothing is stored in the match.

**Refusal codes.** Every refusal ack `{ t: 'ack', rid, error, code, reason }` now carries a machine code (`reason` = `code`).
Action command switch: `inactive`, `no_point`, `hidden`, `no_target`, `cannot_engage`, `queue_full`, `no_line`,
`bad_stance`, `no_units`, `bad_group`, `no_group`, `no_facility`, `no_aircraft`, `unavailable`. Worker acks: `speed`
(speed change refused; a more specific code when the speed rules give one), `not_allowed` (pause in multiplayer),
`spectator` (an order from a spectator). Build / production / placement refusals keep the codes they already had
(`territory`, `road`, `spacing`, `ring`, `era`, `foundation`, ...). An unknown code should fall back to showing `error`.

## 6. Field notes from other agents (ratified by the server agent)

- **Unit record flags `[8]`** (JSON and `snap-bin-v1` FullRecord field 6, a plain integer): bits 17–19 posture
  (0 stand, 1 cover / kneel, 2 prone, 3 rush / bound, 4 retreat / broken, 5 dive (~1.2 s transient), 6 hull-down,
  7 reversing), bits 20–21 suppression level (0 calm, 1 shaken ≥ 15, 2 suppressed ≥ 40, 3 pinned ≥ 75). Set by the combat
  agent (`server/sim/behaviour.js`, `behaviourBits` in `ActionGame.unitRecord`). A posture is held ≥ 0.5 s, so the
  extra full records are rare. In `snap-bin-v1` a flags change sends a FullRecord (flags are not a motion field).
  Decode: posture = `(flags >> 17) & 7`, suppression = `(flags >> 20) & 3`. **Hull-down** is posture 6 (`((flags >> 17) & 7) === 6`):
  the hull is masked by a rise or a wreck toward the threat and only the turret shows (draw turret-only dust); **reversing** is 7.
  These encodings are stable (the art agent's infantry runtime and the world agent's effects read them).
- **Combat event fields** (combat agent, `server/sim/actionCombat.js`): `hit.ar` armour result on vehicle hits (absent = 0,
  not a vehicle; 1 bounced / no penetration, emitted even under 6 damage; 2 frontal penetration; 3 side, rear or top
  penetration). `kill.dv` death variant on every unit kill (0 shot, 1 thrown by a blast, 2 burning, 3 crushed (reserved),
  4 catastrophic: turret pop / ammo cook-off); the wreck's burn time follows it (30 / 35 / 60 / 20 / 90 s). Stable.
- **Geo byte 5** (`geo` capability, `terrainGeo.js` GEO_VERSION 2, maps agent): bits 0–2 = flow direction + 1
  (`(b5 & 7) - 1`, as before), bits 3–7 = 0. They carried the map cover feature until the cover-feature layer was
  removed (2026-12-13); the layout is unchanged, so GEO_VERSION stays 2 and clients simply ignore the high bits.
- **Halo Wars fog** (0.8.1, fog agent, `server/sim/fogBase.js`; no new fields, no format change): in an action match the full
  `geo` sync (`full: 1`) carries **every** hex, never-explored ones as they were at match start; the full snapshot's
  `tiles` adds the match-start records of never-explored road hexes (owner -1); `urban` carries the start districts for
  never-explored hexes; `sites` lists every site, a never-seen one as a shared neutral start record (`memory: true`,
  `owner: -1`, `hq: 0`, historical parcels). Incremental geo and tile updates are unchanged (in sight only), so a client
  holds last-known state for seen ground and start state elsewhere. Join cost about +130 KB of geo JSON. The legacy
  ruleset is unchanged.
- **Lobby**: formats `ffa7` and `ffa8`; `mapGen` (random-map generation options, `sketchMaps.parseGen`,
  docs/maps/PROGRESS.md contract 2) accepted on create, on `{t:'map', map:'random', mapGen}` and on
  `{t:'options', mapGen}` (null clears), echoed in the room as `mapGen`, passed to the match worker.
- **Aircraft flight** (2026-12-12, air-movement agent, `server/sim/actionFlight.js`; no new fields, no extra traffic):
  x / z / yaw / vx / vz / altitude of an aircraft are its modelled flight path, so draw them as sent. Fixed-wing turns are
  coordinated banked turns with gravity `AIR_G = 4` map units/s²: bank = `atan(turnRate × airspeed / 4)` (turn rate from
  the heading change, airspeed from the track), at most 55° for the Warthog (`fighter`) and 46° for the bomber; the
  climb angle is `atan(dAltitude/dt / airspeed)` (a strafing dive is ~15-25° nose-down, a climb-out up to ~17°). A jet
  rolls on the ground (altitude 0.045) until lift-off speed, lands down a glide slope with a flare and rolls out on the
  ground after `grounded` is set. Helicopters and drones bank by the same relation (their sideways acceleration is limited
  to ~25° of bank) and let down vertically from a hover once `grounded` (air state 0/1) is set.
- **Game over** (2026-12-12, ui request): `{ t: 'over', winner, stats }`, `stats` one entry per player (civSummary):
  `id, name, team, alive, cities, age, kills, casualties, posture, score` and, new, `unitsBuilt` (units produced after the
  start), `buildingsBuilt` (structures completed), `buildingsLost` (structures destroyed while the player was alive),
  `resources` (income gathered, materials + energy, rounded). A draw (`winner.civ === -1`) carries `stats` too. The
  same summary is in the player's own civ entry of each econ snapshot (`summary`).

## 7. Adaptive tick rate (server engine, round 6, 2026-12-13; no capability, no layout change)

The server's step rate now adapts to load (`server/sim/stepRate.js`, IMPLEMENTATION_LOG.md round 6). Game time still
advances in 0.1 s ticks; a *step* covers 1 or 2 ticks. Every system runs once per tick as before, except ground unit
motion, which integrates once per step (10 Hz motion at 1-tick steps, 5 Hz at 2-tick steps, anything between when they
mix). Aircraft fly every tick. What a client sees:

- **Snapshot cadence:** one snapshot round per 0.2 s of game time, at most one per 150 ms of wall time (5 Hz at speed 1
  whatever the step rate; at 2x+ speeds still about 5 per wall second). A round always follows a whole step, so
  consecutive `time` stamps differ by 0.2 or 0.3 s (0.1 s steps make 0.2; a 2-tick step after a 1-tick one can make 0.3).
  Econ rides on every 5th round (about once a second). `tick` (`t: 's'`) advances by the ticks covered, not by 1.
- **Stamps:** `time` is game time (`tick / 10`, one decimal) and is exact for every unit in the round: a unit whose motion
  runs ahead of game time (the quiet-unit tier integrates a cruiser through the next step on its parity step) is sent at
  its position *at* `time`, i.e. moved back along its velocity (`ActionGame.ahead`; JSON records and `snap-bin-v1`
  identically). `vx`, `vz` are units per second at any step rate. Interpolate on `time` with the velocities as tangents
  (UnitStore Hermite) and the motion is the same at 5 and 10 Hz.
- **Wall-time gaps:** while the server keeps up, rounds are ~200 ms apart in wall time. Under load (2-tick steps of
  150-250 ms) a gap can be 150-400 ms; when even 2-tick steps cannot keep up, game time runs slower than real time
  (`pace` < 1, as before) and gaps grow. A client delay of ≥ 1.5 snapshot periods (0.32 s today) absorbs the normal case;
  `perf.hz` says when it should widen.
- **`perf` (econ, 1 Hz) gains `hz`:** steps per wall second over the last ~3 s (the unit motion rate: 10 when the server
  keeps up, 5 when it is fully degraded). `tps` stays ticks per wall second (game time rate × 10); `ms.*` are per tick.
- **Not on the wire:** the spans a match used are recorded in the save (`action.stepLog`, runs of 2-tick steps
  `[tickBefore, count]`); `spanAt(log, tick)` replays them. `SE_ADAPTIVE_RATE=0` turns the adaptation off (one tick per
  interval as before), `SE_STEP_SPAN=1|2` holds every step at one span (client checks).

## 4. Versioning rules

- A new field in the JSON part is additive (ignore unknown fields).
- Any change to the binary layout bumps the header version byte and adds a new capability (`snap-bin-v2`); the server
  keeps serving v1 to clients that only ask for v1.
