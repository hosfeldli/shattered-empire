# Fire lane (2026-12-18 feedback pass): progress

Lane: fire, nuclear aftermath and lasting battlefield damage (PLAN Workstream A, plus R28 from J).
Branch `fb/fire`. Nothing was compiled, run or tested (lane rule); every item below needs the lead's verification pass.

## Query for the Blight lane
`isBurning(g, t)` in `server/sim/wildfire.js`: one byte read of `g.fireMask` (a `Uint8Array(N)`, 1 while hex `t` burns),
safe per unit per tick. `g.fireMask` exists on every game from `bfInit` (also after a save restore). Also exported:
`burntStage(g, t)` (0 none, 1 ash, 2 scrub, 3 young forest), `igniteTile(g, t)` and `addFireHeat(g, t, v)` if the Blight
wants its own fire sources (e.g. burning tar) to feed the wildfire. Flamethrower volleys (`flames.js flameCone`) already
add heat to forest hexes in every match, so the R47 rifle-squad flamethrowers start forest fires with no extra work as
long as they keep using `flameCone`.

## R1 (A1) Wildfire simulation: done (server + client)
- Server `server/sim/wildfire.js` (new). State `g.wildfire = { burn, heat, burnt, fronts }` + `g.fireMask`, created in
  `battlefield.bfInit`, stepped from `battlefieldStep` (1 Hz, both rulesets), saved in `serializeBattlefield` (`wildfire`).
  - Fuel is per hex, derived on demand from the terrain (forest / dense forest / young regrowth, less when damp): no
    full-map fuel array to keep in sync. Heat is a sparse map (cap 4000), cooling each second.
  - Heat sources: every crater (`addCrater` → `craterHeat`, by class and depth), flamethrower volleys, burning wrecks
    and burning buildings standing in forest, strategic bursts (R4/R15). Ignition point 10 heat ± 25 % per hex (hash).
  - Spread: a burning hex grows to full blaze in ~3 s, burns its fuel (42 s forest, 64 s dense), heats its forest
    neighbours with a downwind bias (`weather.windA/windS`), slowed by damp ground; regional rain slows (0.15) and stops
    (0.5) spread and douses fuel. Frontier list only (max 1800 burning); ignitions are applied after the pass.
  - Burn-out: `battlefield.clearForest` (GRASS, re-navigated in a batch) and a burnt record; recovery ash → scrub →
    young forest (FOREST again, open to infantry) → forest (dense restored) at 60 / 150 / 270 s × `RECOVERY_SCALE` (8) =
    8 / 20 / 36 game minutes. A hex built on meanwhile keeps its grass.
  - Deterministic: no RNG, hashes of the hex; Map insertion order; scratch arrays reused.
- Snapshot: two new battlefield sub-lists at the end of `bf` (`delta.js BF_SUBS` gets `'fb', 'bn'`), so the keyed
  per-tile delta sends only hexes that changed: `fb [tile, blaze 1..3]` (seen or explored), `bn [tile, stage 1..3,
  fall dir -1|0..35, burnt 0|1]` (explored). Additive and optional: no protocol version bump needed (older clients ignore
  them). Size: a large forest fire is ~1–2k rows (≈12 bytes each) in a full `bf`; deltas carry only the changing front.
  Plan asked for a bitfield/RLE: the keyed per-tile delta already sends only the moving front, and per-tile rows keep
  fog-of-war filtering, so a separate RLE channel would have cost more code for no wire gain.
- Client: `WorldRecords.cs` (BurntRecord, Burning/Burnt in state, delta and store), `GroundField.cs` (second per-hex
  texture `_SE_FireTex`: r ash, g blaze, b felled litter), `SECommon.hlsl` (`SE_Fire`), `Terrain.shader` (charcoal ash
  with pale drifts, forest litter, ember glow under burning hexes), `TerrainRenderer.cs` + `ChunkMeshJob.cs` (per-tile
  `Growth`: charred snags on ash, felled trunks lying away from the blast, scrub shrubs, small young trees; regrowth
  clears the sticky tree scars), `EffectsRenderer.Wildfire.cs` (new: flame tongues, glowing bed, embers, heat shimmer,
  4 pooled fire lights at High/Ultra, round-robin smoke columns; per-tick budgets), `GameBootstrap.cs` (two calls).
- Verify: start a skirmish with forest near a front, shell a forest hex 4–5 times (or a bomb) → it catches and rolls
  downwind; rain stops it; burnt hexes show ash and snags, later scrub, young trees. Check `node --check` passes,
  `test/` suites touching battlefield/delta, and `tools/scale-bench.mjs --verify` (snapshot change).

## R5 Fire hurts and slows troops: done (server)
- `wildfire.js burnUnit`: ground units in a burning hex lose 2.5 % max HP/s, never below 20 % of max HP from fire (my
  reading of "clamps at 15–20 %": fire alone is never lethal). Air, garrisoned and Blight packs are skipped (the Blight
  lane owns fire vs horde).
- Speed ×0.6 in a burning hex (`actionOrders.unitMotion`). Route search weighs a burning hex ×4 for infantry, ×2 for
  vehicles (`actionNavigation stepCost` and the flow-field `enter`; legacy `path.js offRoad`). Kept out of the cached
  `centreCost` so fire changes never invalidate navigation caches.

## R4 Nuke burn: done (server; client via R1 drawing)
- `shockwave.blastForest` (action ruleset) and `missiles.detonateMissile` (legacy) now start a rolling shock front
  (`wildfire.startShockFront`): every land hex in `SHOCK.core` (4.5) is burnt bare at once and its forest falls and burns;
  beyond, forest the front knocks down falls (dir away from ground zero) and its timber may burn; standing forest gets
  heat from the front's energy, so fires start out to the front's reach.

## R15 Rolling shockwave front: done (server + client)
- Server: the front rolls out over `SHOCK.dur + SHOCK.durScale * scale` s (radius `far * sqrt(age / dur)`, the client's
  own law) and does its work as it passes (wildfire.js `frontsStep`, 1 Hz): trees fall pointing away from ground zero
  (`bn` dir), fires start along it (R4). Previously all forest was cleared at the instant of impact.
- Client: `EffectsRenderer.FallingTrees.cs` (new): when a warhead bursts, `GameBootstrap.Shock.cs KnockTrees` hides the
  trees as before and stands proxy trees (`FallProxies`) that stay upright until the client front reaches them
  (`ShockArrival`), then tip over away from ground zero with a bounce, throw a dust puff, lie ~9 s and sink out while the
  terrain chunk job's lying trunks (server `bn` rows) take over. Max 3000 proxies, two instanced batches, no shadows.
- `EffectsRenderer.TerrainShock.cs`: a thick rolling dust torus behind the front, lit orange by the fireball early on
  (on top of the existing dust wall, ground band and condensation ring).
- Verify: launch a nuke at a forested area; watch the wave of falling trees and the dust torus; check the forest
  afterwards shows trunks lying outward and fires burning; check particle counts in the FX stats overlay stay sane.

## R52 Battlefield damage lasts 8x longer: done (server + client)
- Server `battlefield.js RECOVERY_SCALE = 8` (landed with the R1 commit): impact bowls hold 8 min and fill over 32 min,
  crater depth softens a level every 24 min (12 on roads), wrecks last 80 min, no-man's land holds 8 min then recovers
  8x slower, scorch / track wear / old scars fade 8x slower, burnt forest recovers over 36 min (R1). Smoke is unchanged.
  Budgets: `IMPACT.total` 3000 → 4500, `WRECK.total` 400 → 900. Felled trees: `blastTrees` chance .1/.3 → .18/.45 and
  every hex a shell or bomb fells now keeps lying trunks (`bn` felled row, direction away from the blast) and grows back
  through scrub and young forest instead of turning to grass for good (tank-cleared forest stays cleared, as before).
- Client: `EffectsRenderer.RecoveryScale = 8`: craters 4000 marks / 8 + 16 min, wreck marks 600 / 24 + 8 min, rubble
  5000 / 6 + 10 min and ~1.8x more rubble per collapsed building, tracks 3000 / 8 + 8 min, battle-damage mask heals 8x
  slower. Blood decals unchanged.
- Snapshot size (estimate, not measured): a full `bf` in a long, heavy match can now reach ~200 KB of impact rows
  (4500 × ~45 B) + ~30 KB wrecks (was ~135 KB + ~14 KB); the keyed per-tile deltas keep the steady per-second traffic to
  the changed hexes, so only joins / resyncs pay the full size. **Lead: run `tools/scale-bench.mjs --verify` and check
  the bf size after a 45-minute match**; if too large, lower `IMPACT.total` first.
- Tests touched: `test/shockwave-forest-2026-11-18.test.js` now lets the rolling front run (R15) before counting felled
  hexes. `test/destruction-healing.test.js` reads the constants, so it should pass unchanged.
- Verify: shell an area, leave, come back ~10 min later: craters, scorch, wrecks and rubble still there; rubble piles
  at destroyed buildings; fallen trunks where shells hit forest.

## R6 Better flames and smoke: done (client), partial against the plan's art route
- `EffectsRenderer.FlameAtlas.cs` (new): an 8 x 8 looping flame flipbook (48 px frames, 5-octave 4D simplex noise looped
  in time), baked once in C# on the first fire and bound as `_SE_FlameAtlas`. **Not** the plan's Blender smoke-sim
  render: a procedural bake needs no asset step; a rendered atlas can replace it later with the same layout (r heat,
  a alpha). Flame particles opt in with `EmitFlipbook` (particle flag 8).
- `Billboard.shader`: flipbook flame branch (two frames blended, per-particle rate/phase, same heat colour ramp, root
  glow, soft-particle depth fade); the smoke flag test now ignores flag 8.
- Used by: forest fires (`EffectsRenderer.Wildfire.cs`), burning ground (`BurningGround`), and the flamethrower jet
  (`FlamerJet`: flipbook licks where the stream lands, ember sparks thrown off it, a heat-shimmer distortion over it).
  The R47 rifle-squad flamethrowers go through the same `FlamerJet` / flame events, so they get this automatically.
- Smoke: wildfire columns rise tall and lean downwind with a warm, fire-lit foot cooling to grey.
- Verify: flamethrower squad firing (Play Mode close-up), burning ground, a forest fire at near and far zoom;
  check no square frame edges in the flipbook and that flames sit softly on the ground (soft particles on).

## R28 Muddy rain, not shiny: done (client shaders + one server constant)
- `SEWeatherSurface.hlsl`: wet ground darkens and takes a brown mud tint on porous surfaces; gloss cut from .25–.5 to
  .05–.08 (puddles .22, was .9); `SE_WetSheen` is a broad weak highlight with almost no sky reflection. Puddles are
  muddy brown water with a silty rim, rain rings only inside them, and spread from the lowest noise hollows as the
  slow wetness rises. New `SE_SurfaceWeatherPool(..., pool)`; the old `SE_SurfaceWeather` wraps it (InstancedLit
  unchanged). `Terrain.shader` feeds `pool` from the server's slow ground wetness (`gf.b`) and marsh water, and its
  extra wet sheen is reduced to a trace.
- `weather.js`: ground wetness decays slower (×0.988 per 5 s, drying term halved), so puddles linger for minutes after
  rain. (Puddle placement is noise-shaped and limited to level ground; the terrain has no cheap local-height-average to
  sample, so "low spots" are approximated by the hollow noise plus flatness.)
- Verify: a match with a squall line (or force rain), look at the ground at a low angle in sun: dark muddy soil, brown
  puddles, no mirror-like sky reflections; after the rain, puddles shrink over a few minutes. Marsh pools are now brown.

## Commits / merge notes
- Shared files touched (small, localised edits): `server/delta.js` (BF_SUBS + 'fb', 'bn'), `actionNavigation.js`
  (fire weight in stepCost and the flow-field enter cost), `actionOrders.js` (fire pace), `battlefield.js`, `shockwave.js`,
  `flames.js`, `missiles.js`, `path.js`, `weather.js` (one constant), `GameBootstrap.cs` (3 lines), `WorldRecords.cs`,
  `EffectsRenderer.cs` (hooks + R52 constants + flipbook flag), `Billboard.shader`, `Terrain.shader`, `SECommon.hlsl`,
  `SEWeatherSurface.hlsl`, `TerrainRenderer.cs`, `ChunkMeshJob.cs`.
- Expected overlaps: the upgrades lane (R47 flamethrowers) if it changes `flames.js flameCone` (keep the `addFireHeat` line);
  the Blight lane (reads `isBurning`); any lane editing `battlefield.js` constants or `Terrain.shader`'s scorch block.
- No protocol version bump: the new bf sub-lists are optional and additive.

## Release notes (draft bullets)
### Gameplay
- Forest fires: heavy shelling, flamethrowers and burning wrecks can set a forest alight. Fire rolls downwind, rain puts it out, and it leaves burnt, open ground that slowly grows back into forest over about half an hour.
- Troops caught in a forest fire are hurt and slowed, but fire alone never kills them; units route around burning woods.
- Nuclear strikes scorch ground zero bare and set the surrounding forests ablaze as the shockwave rolls out.
- Battlefield damage lasts eight times longer: craters, scorched earth, wrecks, rubble and felled trees stay for much of the match, and shelled woods lie flattened before slowly growing back.
### Visuals
- Burning forests: flames climbing the trees, glowing embers, sparks, heat shimmer and tall smoke columns; burnt land turns to ash and charred snags, then scrub and young trees.
- Nuclear shockwave: a rolling, fireball-lit dust cloud sweeps across the ground and knocks the trees over in a wave, all falling away from ground zero.
- New flipbook flames with sparks and heat haze for flamethrowers and burning ground.
- Rain now turns the ground dark and muddy with brown puddles that dry slowly, instead of a shiny, mirror-like surface.
