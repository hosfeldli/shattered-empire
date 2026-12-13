# Server handoff: Scale Phase 2 (2026-12-12)

From the first performance agent, which owned server and client until the scope split, to the dedicated server
agent. Everything below is **written and unverified**: per the user's rule nothing was run. No tests, no
`node --check`, no scale-bench. Plan for the Phase 1 work: `SCALE_PHASE1_PROFILE.md` §4.

## Changed in server/ (all edits complete; no half-written functions)

### 1. Visibility: counted, incremental stamping (§4.4). Intended hash-neutral.
- `server/sim/actionGame.js`
  - `refreshVisibility` now keeps per-team state in `this.visState`: team → `{ v, d: Uint32Array counts; vb, db:
    Uint8Array buffers; on: [tiles that turned visible this pass]; gen; b64, b64Gen }`. It also keeps per-source
    records in `this.visSources` (Map from source object to `{ gen, st, vt, dt, tile }`).
  - A source is re-stamped only when its fogTiles arrays (same cache key → same array), tile or team changed. Gone
    sources are swept with `visTake`. Each living civ then does `visible.set(st.vb)` / `detect.set(st.db)`.
  - The module functions are `visPut` and `visTake`. `revealSource(source, teams, recs, gen)` is split into
    `sourceVision()` (the radius, same arithmetic as before) and `visStamp()`. Without `recs` it stamps directly
    into the lead's buffers, which is the legacy behaviour.
  - `this.visViewOf` maps civId → team state. A civ is listed only when `civ.visible` equals the team buffer, so not
    for sandbox reveal and not for the tutorial reveal.
  - These are game properties that persist.js does not save. A restored match rebuilds them on its first pass,
    starting from zero counts.
- `fogTiles` miss path: it walks the cached disk offsets (`diskOffsets`, new export in `server/sim/hex.js`) in disk()
  order, with no tile-list allocation and a reusable `FOG_SCRATCH`. The distance test uses squared distance and asks
  `Math.hypot` only within a relative 1e-9 of the limit, so the decisions should match hypot exactly.
- Verify with `test/visibility-equivalence`, the stateHash suites, and a scale-bench `visibility` row (the
  expectation is 35 → a few ms per tick at 8k; moving units still miss the fog cache).

### 2. Snapshot tile scan without the N loop (§4.1 "no per-viewer world scan"). Intended stream-identical except for tile order within a message.
- `server/sim/world.js`: `TOUCH_RING` (65,536) and `world.touchRing`. `touch()` records the tile at
  `touchRing[touches & mask]`.
- `server/sim/game.js` `viewerSnapshot`:
  - A viewer (WeakMap `this.tileScans` keyed by its `known` object) scans only the tiles touched since its last scan,
    plus the team's `st.on` list when exactly one visibility pass happened in between.
  - It falls back to the full N scan on: a full sync, the stability flag turning on, a skipped round, a ring overflow,
    a sandbox or tutorial override, or the legacy ruleset (no `visViewOf`).
  - This relies on every ver and owner change going through `world.touch()` in the action ruleset. That holds today:
    `refreshTerritory` touches, and `economy.js` owner writes are legacy only.
- Vis bitmap base64: packed once per team per visibility pass (`st.b64`) instead of once per viewer per round.

### 3. Shared unit records per round. Intended stream-identical.
- `Game.snapshots()` wraps `snapshotsInner()` and sets `this.snapShare = { recs, wp }` for the duration of the call.
- `ActionGame.unitSnapshot` builds each record variant (public / own / own-with-target-shown) once per round through
  `unitRecord(u, own, shown)`. The route preview comes from the module `unitRoute(u)`, cached per round. Records are
  shared arrays and must never be mutated after build.
- `server/delta.js` caches each record's and route's JSON by identity (`keyOf`, WeakMap), so the per-viewer
  `JSON.stringify` compare runs once per record.

### 4. New capability `snap-compact-v1`. A protocol addition: only clients that ask get it.
- `server/protocol.js`: added to `CAPABILITIES`.
- `server/delta.js` (header comment documents it). With `opts.compact`:
  - `um`: a flat `[id, tile, x, z, yaw, vx, vz, ...]` for units whose record changed only in tile + extra[0..4].
  - `wpt`: `{ id: k }` trims of the route preview. A route is resent only when it is not a continuation of the
    client's copy, or when fewer than WP_KEEP=10 points would remain.
  - Interest: `encode.view({x, z, hw, hh})`. Motion-only changes outside the rect + 6 go out every 5th round (1 Hz).
    The rect expires after 5 s.
  - The full unit refresh drops to every 300 rounds.
- `server/worker.js`:
  - `newEncoder` passes `compact` and `dx` (dxBetween) for action matches.
  - `{c:'view'}` from a player is handled before `game.command`: no log, no ack, no rid.
  - The spectator encoder re-creation keeps `compact`. Spectators get no interest (they share a channel).
- Client side, already written (`Core/Protocol/Messages.cs`, `ProtocolDecoder.cs`, `Core/Units/UnitStore.cs`,
  `Net/GameConnection.cs`): the client asks for the cap, decodes `um` / `wpt` and applies them in `UnitStore.Apply`.
  `GameConnection.SendView(x, z, hw, hh)` exists. The per-frame caller that sends the camera rect is being added on
  the client side. If you redesign this (binary frames, different field names), put it in PROTOCOL.md and the client
  will follow.

## Unfinished / not started (planned next, in this order)
1. Verify 1–4: the equivalence and stateHash tests, `test/econ-delta-*`, and a delta round-trip test for `um` / `wpt`
   (extend `keyedReceiver` in delta.js with the compact fields). Then scale-bench 8 × 250 / 500 / 1,000.
2. Combat (§4.3): a per-civ list of refuelling structures for `nearestRefuel` (`actionAir.js`; every aircraft scans
   every building today). An incremental `TargetIndex` (buildings inserted once). Hostile-presence grid gating.
3. Unit motion (§4.2), the largest cost (152 ms): closures per unit per tick in `unitMotion` (`unitsOk`, `allowed`),
   a clearance pre-filter for `canStand` / `obstacleAt`, and activity time-slicing.
4. Visibility leftovers: the per-civ N loop for explored / lastOwner every pass could use `st.on`, plus spreading the
   per-civ intel over ticks.
5. Autosave (143 ms of serialize + stringify on the tick thread at 8k) and snapshot encoding off the tick thread
   (§4.8).
6. The binary encoding of unit tables (§4.1) if JSON `um` is not enough. Per-player bandwidth target: 20–40 KB/s.

## Risks to check
- Visibility counts assume fogTiles arrays are never mutated and that a source's `tile` / `x` / `z` / `owner` are only
  read in the pass. Units removed and re-added under the same object are handled (they are keyed by object).
- Tile scan: any future code that writes `world.ver` / `world.owner` without `touch()` in the action ruleset would
  leave a viewer stale until its next full sync (the full refresh is the encoder's, not the tile scan's; tiles have no
  periodic full rescan). Consider a periodic full scan every ~50 rounds as a safety net.
- `um` throttling outside the camera rect makes off-screen units jump at 1 Hz on the client (minimap, overlays).
