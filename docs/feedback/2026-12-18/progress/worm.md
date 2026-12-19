# Worm lane progress (2026-12-19 follow-up to Workstream K): the Worm, plus the Mire look fixes

Branch `fb/worm` (from feature/unity-client 71ce1c7). The user's request: "a special form that combines and morphs into a
large worm that when it hits the ground morphs and then when it comes out takes the shape of a worm, it should still
merge with everything else but be visually distinct". It replaces the Mire's surge on boss waves (every fifth).

## Step 1: mockups - done

`docs/feedback/2026-12-18/blight-mockups/worm/` (also `D:/Projects/se_scratch/shots/worm/`), script `worm_world.py`
(reuses `../mire/mire_world.py`; `blender -b --factory-startup -P worm_world.py -- <out> gather arc impact mound erupt`;
always name the scenes, or mire_world renders its own too):
`a_gather.jpg` (streams fuse into a heap that rears up), `b_arc.jpg` (arcing over a base with tanks and a rifle line),
`c_impact.jpg` (crown splash, the body melting into a pool, creatures flung), `d_mound.jpg` (the churning mound under the
ground, glowing cracks, tar welling up), `e_erupt.jpg` (bursting out among the defences, maw open).
The look: ~6 m thick, ~55 m long, ridged segments of the Mire's glossy tar, molten bands between the segments (its
own glow pattern, unlike the creatures' scattered cracks), spines, a ringed maw of teeth round a molten throat.

## Step 2: implementation - done (server tested and benched; C# not compiled, as the brief says)

**Server** (`server/sim/mireWorm.js`, new; kept out of `mire.js`, which the fire lane edits):
- `h.worms`: plain records (saved with the horde). Phases: gather (drains the field round its point until it holds
  its mass, 6-14 s; gives up after 30 s with under half: the mass goes back), arc (a parabola to a point up to 7 units
  toward the nearest player structure, apex 1.3-2.4 units), impact (hurts everything within 1.7: units 70, structures
  260, falling off to 40 %; 35 % of its mass splashes into the field as a thick pool), under (a mound toward the target,
  up to 5 units at 1.3/s, drinking the field it passes under), erupt (units 50, structures 180 within 1.3; spills 12 %),
  then the next arc. Damage x h.mDmg (the wave's difficulty and level).
- Health is mass: full mass 680 creatures (= the Colossus's 2,400 hp / MIRE.hp), hp x h.mHp; splashing weakens it,
  drinking heals it. It never splashes below 35 % of its full mass. Pays and scores as a boss (role boss, 120 points,
  `stats.bosses`).
- A unit (`blight_worm`, a knot-like Blight unit: not a mover, not in `h.live`) stands under its head while it is above
  ground, so every weapon, attack order and the AI target it; under the ground it has no unit (no gun reaches it). A
  blast near the mound hurts it double (`wormBlast`, called next to `mireBlast`). Burning ground (the fire wall, wildfire,
  Blight blaze: the field's `FIRE` map) forces the mound up early and hurts it (12 % of its health); landing in fire
  burns it and leaves no pool.
- Waves: `startWave` plans one worm per boss (bossCount: 1, +1 every 15 waves; at most 3 at once) instead of the
  x1.35 surge; its mass pours with the wave at the boss group's source (`worm` id on the group; `wormAt` follows a
  moved spawn point). Purge: the bleeding Heart spews a worm instead of a Colossus. Wave texts: "..., The Worm".
- Counts: the worm's mass is in `h.count` (recount) so the live cap holds; `wormsLeft` keeps the wave open while it lives.
- Wire: horde block `wm` (optional, only while worms exist): per worm
  `[id, phase, seconds into it, its length, x0, z0, x1, z1, apex, mass %, health %]` (~60 bytes); events
  `{k:'horde', o:'worm', ty: rise|impact|erupt|die, s: id, bx, bz, r, d}`. No protocol bump (optional fields).
- Shared-file edits (minimal): `horde.js` (import + hooks, init / restore defaults, live filter, step call, left
  count, boss groups, wave text, pour hook, wire, Heart), `hordePacks.js` (bosses stat, `creditWorm`, recount line),
  `hordeDefs.js` (the `blight_worm` entry), `actionCombat.js` (import + `wormBlast` next to `mireBlast`).
- Tools / tests: `tools/mire-bench.mjs --worms N` (default 1); `test/mire-worm.test.js` (new: a boss wave brings the
  worm, it rises, strikes, erupts; it splashes into the field and is out of reach under the ground except for a shell
  on its mound; save / restore exact); `test/horde-mode.test.js` Holdout test also clears worms (`wormClear`).

**Client:**
- `Horde/MireWorms.cs` (new) + `Resources/Shaders/MireWorm.shader` (new): the whole motion is drawn from the `wm`
  records: gather = a coiled column rising out of the slick, as tall as its mass; arc = segments trailing the head along
  the same parabola, the tail still coming out of the hole (the emergence); after impact the body follows the head down
  into the splash, melting (sag, wobble) near the ground; under = heaving tar humps ploughing under the ground with
  spores every 0.35 s (`fx.BlightSpores`). 22 segments of one procedural ridged segment mesh (collar, molten band in
  the groove, a spine) and a maw (lip, 14 teeth, molten throat), two instanced HordeBatch draws; a pulse runs along
  the bands from tail to maw; glow dims with health. Fixed arrays, no per-frame allocation (the fx delegate is cached).
- The impact splash merges into `MireSurface` through the server (the pool is real field mass); the client adds the
  eruption fx, a body throw (`MireBodies.NoteThrow`), shake and audio on impact / erupt; rise and death announcements.
- `HordeState.Worms` (parsed from `wm`), `GameBootstrap.Horde.cs` (create / sync / update / draw / dispose, the 'worm'
  events), HUD: the boss wave says "THE WORM" (announcement kicker, countdown "THE WORM IN", objective line); the
  kills list names it "Worm". The worm unit is skipped by HordeRenderer and UnitRenderer as it is (unknown Blight kind).

**Verify (lead):** compile; a Survival match to wave 5 (or HordeBench with a forced worm): the gather column, the arc
over the lines, the splash becoming slick, the mound's humps and spores, the eruption; artillery on the mound; a fire
wall in its path. Check segment winding / lighting of the procedural meshes (the shader draws both faces with explicit
outward normals, so a reversed winding should still look right).

## Mire look fixes (lead's note: verification shots vs the approved mockups) - done, needs a screenshot pass

- Slick colour: the ember web came from a contour of one fbm at 0.5 everywhere. Now cracks open only in scattered
  patches (a low-frequency mask), are thinner, pools only where the mass is compressed, a few glints; ember strength
  2.2 -> 1.35; a cold sky sheen for the glossy-tar read (`MireSlick.shader`).
- Tearing: unfused vertices were sunk 0.05 units (1.25 m) under the ground, dragging whole fused triangles under the
  terrain (the tan angular shards, worst on slopes). The surface now never goes below the ground (rides ~0.5 m up where
  fused), gets a view-ray depth bias (`SlickPull`, ~1 m at operational zoom, less closer in, same pixel), the chunk grid
  is 65x65 (was 33x33, a vertex every ~5 m), and chunks re-sample the ground when `GeometryRevision` changes.
- Creatures: they rendered but as 1-8 px dark specks on black. Now a body is drawn at least ~14 px long (up to 3.5x,
  a legibility exaggeration like RTS unit scaling), wading bodies sit higher in the slick and above its depth bias,
  impostor quads lean toward the camera (a steep camera saw them half edge-on) and glow between their spines; the
  cached ground under bodies follows terrain changes (`MireBodies.cs`, `MireCreature.shader`).

## Results

- Tests: `node --test test/horde-mode.test.js test/horde-packs.test.js test/blight-lanes.test.js test/mire-worm.test.js`:
  43 / 43 pass.
- `node tools/mire-bench.mjs --bodies 100000` (hollow_vale, 1 worm cycling the whole run): horde step median 0.22 ms,
  p95 1.59 ms (target 4); field 3.3 KB/s. Without worms p95 1.87 ms (noise); 3 worms + `--army 20`: p95 2.23 ms.

## Release notes

### Blight
- Every fifth wave the Mire brings the Worm: part of the tide fuses into one huge ridged worm of tar that leaps over your lines, splashes into a pool where it lands and burrows under the ground to burst out again, closer each time.
- The Worm is made of the Mire itself: it drinks the tar it burrows under and loses itself into the pool where it lands. No gun reaches it underground, but shelling the mound does double damage. Fire forces it up.
- The Worm replaces the surge on boss waves; the HUD, the countdown and the wave announcement name it.

### Visuals
- The Mire's slick now looks like the approved art: dark glossy tar with sparse ember cracks instead of a web of glowing veins, and the ground no longer tears through it on slopes.
- Mire creatures stay readable when zoomed out: they are drawn a little larger at a distance and ride higher in the slick.
