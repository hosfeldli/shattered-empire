# Blight lane progress (2026-12-18 feedback pass): the Mire

Items: R7, R8, R21, R56 (PLAN.md Workstream K, including "Decision 2026-12-18: the Mire"). Branch `fb/blight`.

## Step 1: server density field and snapshot (R7, R8, R21, R56; server side) - done

**What changed**
- `server/sim/mire.js` (new): the horde as a density field over the hex grid (`h.m`): mass per hex (D), moved by the
  existing flow fields (`h.fields.soft`, falling back to `hard`) as an upwind advection; hot hexes (within one 8x8-hex
  block of any player unit or structure) every tick, cold ones every 10 ticks with a 1 s step (staggered by hex).
  Piling = height: a hex holds `MIRE.layers` layers of `MIRE.cap` creatures; a pile over one layer spills into lower
  neighbours (pressure), so a blocked front spreads into ridges and lobes peel round wall ends (blocked flow also
  side-steps to dir +/- 1). Obstacle heights (`OBS`, tenths of a layer): structures 3 layers (+ storeys), sandbags /
  barricades / hedgehogs 1.4, wire 1 (and half pace across it), burning ground never. A pile at least as tall as the
  obstacle pours onto it (structures are then eaten from on top). Finished trenches are sinks (`MIRE.trench` layers fill
  before anything flows on). Terrain: forest halves the room and slows (streams), marsh / shallow water slow (floats),
  impassable hexes (navigation) are never entered, so bridges are the only way over rivers.
- Knots: one ordinary Blight unit (`blight_mire`, a pack: `hordeDefs.CREATURES.blight_mire`) per occupied 2x2 block in
  the hot area, re-placed at the block's centre of mass every tick (<= `MIRE.knotCap` = 900). Combat, fog, attack
  orders and the AI target knots unchanged; what combat takes off a knot comes off its block's hexes next tick. A
  knot's kill cap per burst grows with the mass's thickness (`u.thick`, `hordePacks.packKillCap`).
- Blasts act on the field directly (`mireBlast`, one call in `actionCombat.resolveProjectiles`; knots are skipped in
  the blast's target loop): a share of every hex in reach dies, survivors at the core are thrown into the ring (a hole,
  event `{k:'horde', o:'throw', r, d: killed, n: thrown}`).
- Contact: units standing in mass take `min(D, slots) x dps`; a moving tracked hull crushes thin mass; a hex over
  `MIRE.swallow` pins a vehicle (`pinnedUntil`) and slows (`paceMul`) whoever wades; structures take damage from mass on
  them and from the pile striking them (`HIT`). Infantry killed still raise "risings", which pour into the field.
- Fire: burning ground (the Blight blaze rows `h.fireT`, plus `game.burningTiles()` when the fire lane provides it)
  kills `MIRE.fire` of a hex a second and is never entered (the mass parts round a fire line).
- Waves: `horde.js` keeps the modes, waves, difficulties, lanes and payouts; with the Mire a wave is
  `wavePoints x multipliers x MIRE.perPoint` creatures (x1.35 on the old boss waves: "a surge"), poured out of the
  ground at the group points over ~2.5 s (`pourGroup`). The live budget is 10x the old body cap (max 150,000).
- Legacy roster: `rules.blightRoster: 'legacy'` (or `SE_BLIGHT_LEGACY=1`) keeps the old creatures and packs exactly
  as before (`h.legacy`); the Mire is the default.
- Save: `serializeHorde` appends `mire` (occupied hexes + mass); horde state version 5.
- Wire: the horde block gets `mf` (base64; layout in `mire.js mireWire`: 9-byte header, then per changed hex varint
  tile delta + u8 mass + u8 meta + u8 pile height), every second snapshot (2.5 Hz), a keyframe every 10th send
  (4 s); `mk` (keyframe) for a viewer's own full snapshot (`ActionGame.viewerSnapshot` passes `full` to `hordeWire`);
  `mfc` (constants) with the econ block. Fog does not hide the field.

**Shared-file edits (minimal):** `actionCombat.js` (import + 2 lines in the blast branch), `actionGame.js`
(`hordeWire(this, econ, full)`), `hordeDefs.js` (the knot type), `hordePacks.js`, `hordeCreatures.js` (flow fields
are built while the field has mass and cover its hexes).

**Verify:** `node tools/mire-bench.mjs` (added in a later step) at 10k / 50k / 100k: horde step <= 4 ms p95, `mf`
<= 32 KB/s; `test/horde-mode.test.js`, `test/horde-packs.test.js` with `SE_BLIGHT_LEGACY=1` should pass unchanged (they
test the creature roster); without it they will need Mire versions (not written: no tests this pass).
