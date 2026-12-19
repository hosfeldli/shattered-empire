# Blight lane progress (2026-12-18 feedback pass): the Mire

Items: R7, R8, R21, R56 (PLAN.md Workstream K, including "Decision 2026-12-18: the Mire"). Branch `fb/blight`.

Status: R7, R8, R21, R56 done (server field, client slick and creatures, interactions, modes pass); verification by
the lead pending (no tests, sims, Unity compiles or Play Mode were run in this lane, as the brief says).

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
  event `{k:'horde', o:'throw', r, d: killed, f: thrown}`).
- Contact: units standing in mass take `min(D, slots) x dps`; a moving tracked hull crushes thin mass; a hex over
  `MIRE.swallow` pins a vehicle (`pinnedUntil`) and slows (`paceMul`) whoever wades; structures take damage from mass on
  them and from the pile striking them (`HIT`). Infantry killed still raise "risings", which pour into the field.
- Fire: burning ground (the Blight blaze rows `h.fireT`, plus the fire lane's `game.fireMask` when present)
  kills `MIRE.fire` of a hex a second and is never entered (the mass parts round a fire line).
- Waves: `horde.js` keeps the modes, waves, difficulties, lanes and payouts; with the Mire a wave is
  `wavePoints x multipliers x MIRE.perPoint` creatures (x1.35 on the old boss waves: "a surge"), poured out of the
  ground at the group points over ~2.5 s (`pourGroup`). The live budget is 10x the old body cap (max 150,000).
- Legacy roster: `rules.blightRoster: 'legacy'` (or `SE_BLIGHT_LEGACY=1`) kept the old creatures and packs exactly
  as before (`h.legacy`); the Mire is the default. **Removed 2026-12-19** (see Decisions below).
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

- Per-unit snapshot traffic (noted as the brief asks): the knots are ordinary units in the snapshot, at most 900 (only
  in the hot area round the players, one per 2x2 block). That is what lets combat, fog, attack orders and the AI work
  unchanged; the bodies themselves never go on the wire.
- Fix (step 2 commit): a joining viewer's horde block is no longer cached for the tick (the other viewers would have
  lost that tick's field delta).

## Step 2: client slick and creatures (R7, R8, R56; client side) - done

- `Runtime/Horde/MireField.cs`: decodes `mf` / `mk` (sequence-checked; a gap waits for the next keyframe), keeps the
  previous and current target and blends them over the send interval (CPU arrays for the bodies, two RGBA32 textures
  for the slick); `mfc` constants. Parsed in `HordeState.Apply` (`HordeState.Mire`, `IsMire`).
- `Runtime/Horde/MireSurface.cs` + `Resources/Shaders/MireSlick.shader`: one tar underlay where a hex's mass is over
  the fuse threshold: 8x8-hex chunks of a terrain-hugging grid (built lazily, 2 a frame), lifted by the field in the
  vertex shader (thickness, piles, climbing structures, heave), noisy merging edge, glossy black with ember seams;
  frustum culled, wrap-aware, shadows off on Low.
- `tools/blender/build_mire.py` -> `Resources/Models/Mire0.bytes` (~1,900 tris), `Mire1.bytes` (~300), and vertex
  animation textures `MireVat0/1.bytes` (clips run, wade, climb, rise, slump, thrown; 16 frames each). The creature:
  ~1 m at the shoulder, 1.4 m long, hunched tar body, four clawed limbs, seven back spines, ember cracks and eye slits,
  four belly drips (headless preview renders checked against the 1_creature mockup).
- `Runtime/Horde/MireBodies.cs` + `Resources/Shaders/MireCreature.shader`: bodies invented from the field with stable
  hash IDs (hex x 64 + slot): thin hexes run free over the ground, thick ones wade half submerged (diving under and
  resurfacing as they stream along the flow), piles / structures are climbed, burning ground scatters them; new bodies
  rise out of the slick and lost ones slump into it when a hex's count changes; shells throw bodies through the air
  ('throw' events). Three levels by on-screen size (model, low model, impostor quad with an analytic silhouette), each
  one procedural instanced draw (HordeBatch), budgets per level (Low 600 / 8k, Medium 1.2k / 14k, High 2k / 20k,
  impostors 60k), the per-hex work a Burst job; no per-frame allocation, no per-creature objects.
- `GameBootstrap.Horde.cs`: create / update / draw / dispose, 'throw' events, the wave cues. `HordeRenderer.cs`: one
  line, the knots (type `blight_mire`) are skipped (the field draws them).
- Bench: `HordeBench.Mire(10000|50000|100000, "flow"|"pile"|"blast")` in the client (synthetic field at 2.5 Hz through
  the real MireField / MireSurface / MireBodies; `Measure` / `Result` report frame time, GPU, mire CPU, bodies per
  level, slick chunks, GC) and `node tools/mire-bench.mjs --bodies 100000` on the server (horde step, tick, field bytes
  a second, keyframe size, snapshot sizes, knots).

## Step 3: world interactions (R21) - done (server in step 1, visuals in step 2), with two partials

- Done: obstacles flowed round; wire / hedgehogs / sandbags raise the crossing cost (heights; wire also halves pace);
  trenches flood (sinks, troops in a flooded trench hurt and slowed); structures climbed and eaten from on top;
  vehicles swallowed (pinned) and tracked hulls trample thin mass; artillery blows holes and throws bodies; fire kills
  and stops fusion (the mass parts round it; the client never fuses burning hexes); rivers impassable except bridges
  (chokepoints), marsh / shallows / forest slow.
- Partial: "troops in a flooded trench fall back along it" is not implemented: they are hurt and slowed instead.
- Partial: lane waypoints are not followed by the field (the flow fields lead through the gates, so it arrives where the
  lanes do, but not along the exact waypoint path).

## Step 4: modes rebalance (R56) - done as a reasoned first cut, needs the sims

- All modes (Survival, Holdout, Purge, Versus, Outbreak), waves, difficulties, HUD and minimap kept; hives and the Heart
  are still units; Versus spite and Outbreak hives pour Mire through the same groups.
- Per wave point the Mire had 2.5x the health of the roster it replaces; now 1.75x (`MIRE.hp` 3.5, `dps` 1, bounty .06
  a creature = .24 a point vs a Crawler's .25), since blasts and fire kill shares of the mass. Every fifth wave is a
  surge (x1.35) instead of a Colossus; the HUD, the countdown kicker, the objective line and the wave announcement say so.
- Verify: `node tools/blight-sim.mjs --mode all --tier all` (Mire is the default) against the BALANCE.md targets; tune
  `MIRE` in `server/sim/mire.js` (hp, dps, perPoint, slots, blastCore, fire) from what it shows.

## Merge / verify notes for the lead

- Run: `node tools/mire-bench.mjs --bodies 10000|50000|100000` (targets: horde step p95 <= 4 ms, field <= 32 KB/s);
  `node tools/blight-sim.mjs --mode all`; in Unity: compile, then `HordeBench.Mire(100000, "flow")`, `Measure(10)`
  (>= 30 FPS) and the "pile" / "blast" scenes for the look; a real Survival match on a lane map.
- Tests: `test/horde-*.test.js` run on the Mire only since the old roster's removal (2026-12-19).
- Cross-lane: the fire lane's wildfire is read from `game.fireMask` (its `isBurning` query, by the byte; polled every
  10 ticks); nothing to do at merge. The fieldworks lane's R22 wire
  (posts are ordinary passable `wire` buildings with hedgehogs) is read as a wire obstacle with no change; finished
  `game.fieldworks` entries count as trenches unless typed 'wire' / 'hedgehog' / 'sandbag'.
- Shared files touched: `actionCombat.js`, `actionGame.js` (one argument), `hordeDefs.js`, `hordePacks.js`,
  `hordeCreatures.js`, `HordeState.cs`, `HordeHud.cs` (texts), `HordeRenderer.cs` (one line),
  `GameBootstrap.Horde.cs`, `GameBootstrap.HordeBench.cs`. No protocol version bump: the new horde fields are optional
  and old clients ignore them.
- Old roster: removed 2026-12-19 after sign-off (see Decisions below).

## Release notes

### Blight
- The Blight is now the Mire: a tide of tar creatures that flows over the map like a liquid, piles against what blocks it, climbs walls and buildings, floods trenches and swallows vehicles. Tens of thousands at once.
- Where enough of them gather they fuse into one heaving black slick with ember cracks; at the edges and in thin streams you see each creature: hunched, four clawed limbs, spines along its back.
- Artillery and bombs blow holes in the Mire and throw bodies through the air; fire burns it back and it will not cross burning ground. Wire, hedgehogs and sandbags slow it; bridges become chokepoints.
- Every fifth wave is now a surge that brings The Worm instead of a Colossus. All Blight modes, difficulties and waves remain.

### Visuals
- New Mire creature model with run, wade, climb, rise, slump and thrown animations; creatures rise out of the slick as it grows and melt back into it as it shrinks.

## Decisions (2026-12-19)

- The old Blight creatures are gone for good: crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers and the Colossus no longer appear in any match. Every Blight match is the Mire. Old saves still load: their creatures pour into the Mire.

## Verification (2026-12-19)

- Tests (`test/horde-mode.test.js`, `test/horde-packs.test.js`, `test/blight-lanes.test.js`): 40 / 40 pass without
  `SE_BLIGHT_LEGACY`. Roster-specific tests (husks, the pack save) pin `rules.blightRoster: 'legacy'` themselves (it is
  now a real rule choice: `normalizeRules` used to drop it); the wave, Holdout, lane and save tests run on the Mire (a
  Mire save test was added; the lane test also keeps a legacy variant).
- Save / restore fixes: the field's running total, dust, uncredited kills, knot list and the world it last read (hot
  map, obstacles, sinks, impassable hexes) are saved; `h.slowNow` is saved; background flow-field builds start from a
  clean scratch (hordeCreatures.js); the live count is recounted after the field loads.
- `node tools/mire-bench.mjs` (hollow_vale, 2 AI players, 60 s): horde step p95 1.42 / 1.78 / 1.56 ms and field
  1.0 / 2.35 / 3.28 KB/s at 10k / 50k / 100k (targets 4 ms, 32 KB/s); 100k for 150 s with `--army 20`: p95 1.87 ms,
  1.93 KB/s.

## Legacy roster removal (2026-12-19, user sign-off)

- Server: the creature kinds (only `blight_mire`, `blight_hive`, `blight_heart` remain), packs (merge / split / pile /
  climb / broodsac / pack growth / wire slow-down), husk infection, the Colossus, per-creature steering, specials and
  strikes, the flank flow field, `planRoster` and friends, `rules.blightRoster` and `SE_BLIGHT_LEGACY` are removed.
  Kept: waves, lanes, gates, groups, risings (now Mire-only), hives, the Heart (it now spews out The Worm), the
  soft / hard flow fields, burning ground, trample, kill caps and the bounty. `bossEvery` -> `surgeEvery` / `isSurge`; `bossCount` -> `wormCount`, `holdout.tideBosses` -> `tideWorms`.
- The flank field was built whenever more than 12 knots were live and nothing read it: Mire matches now skip it.
- Old saves: `persist.js` drops units of types that left the game; `restoreHorde` pours each saved legacy creature
  into the Mire (`n x MIRE.perPoint`, within the live cap), turns pending legacy groups into Mire chunks
  (`rosterBodies x perPoint`), drops boss flags, the broods list and the flank field.
- `mire.js`: one edit, lines 112-113 (`isMire` no longer reads `h.legacy`).
- Client: surge texts only in `GameBootstrap.Horde.cs` and `HordeHud.cs`; the Field Guide's creature entry is now "The
  Blight: the Mire". Not touched: `HordeRenderer.cs`, `HordeRenderer.Packs.cs`, `HordeLit.shader` (trailer edits),
  the `CreatureKind` enum and the legacy event cases in `GameBootstrap.Horde.cs` / `HordeBench` scenes (dead but
  harmless; remove with the renderer once the trailer work lands). Not compiled.
- Tests: legacy-only tests deleted (pack conservation, pack save, wire pace, pack growth, rosters, specials
  telegraph); damage conservation, trample, burning ground and infection ported to the Mire; an old-roster save load
  test added. 33 / 33 in the three horde files; full suite 667 pass, 0 fail, 1 skipped.
- `node tools/mire-bench.mjs --bodies 100000`: horde step p95 1.36 ms (median 0.17), tick p95 1.96 ms, field
  3.28 KB/s (was 1.56 ms / 3.28 KB/s). `tools/horde-pack-bench.mjs` deleted.
- Merged feature/unity-client (the Worm lane, 2026-12-19): the Worm replaces the surge's extra third. A surge wave
  brings `wormCount(wave)` worms (The Tide two more), the Heart spews one out at half and a quarter health, and the HUD
  says "The Worm". Saved worms (`h.worms`) restore as they were; a pre-Worm save gets an empty list.
