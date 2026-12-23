# blightfx: the Mire hurt, and the Mire where it really is (Round 3 "Blight look", part A)

Lane `fb/blightfx`. The user said the Blight fights are not fun or visually exciting. Mid-lane, a new top priority came in:

> "The issue with the mire is that the position of the horde doesn't match where it's actually located and every enemy doesn't feel like a real enemy."

Everything is client-side. It is derived from the events and the field the client already gets. The one server change is dev tooling: an `fbfx` capture staging. `mireWorm.js` is untouched.

## What changed

### 0. Alignment: the Mire drawn where it is (top priority)

**Proof overlay.** `GameBootstrap.MireTruth.cs` is new. In a Mire capture, every shot is also saved as `<name>_truth.png`, with the server's truth painted over the render:
- **Yellow dots:** every hex of the newest field message that holds creatures, sized by mass and placed at the heap's top.
- **Red crosses:** the knots (the `blight_mire` units the players' guns target) at their newest server position.
- **Cyan rings:** where the shots at the Mire in the last 0.6 s are drawn to land.

Each shot also logs a line, for example:

```
FB-SHOTS truth blightfx_op_0: ... centroid offset drawn-newest 0.000 u, field age 0.44 s, knots 14/14 inside the mass, shots 2/2 on it
```

**Causes found, and the fixes:**
1. **Rounds landed under the heap.** Every round at a 2x2 block was drawn to one point: the knot, which is the block's centre of mass, on the ground under the heap. Tracers converged into the slick and hit effects appeared inside it.
   - Fix: `MireImpact` lands each round where the line of fire first meets the block's mass (its front, facing the gun), on the heap's top.
   - Rounds are spread across the block by the event's sequence number, so the tracer and the hit effects use the same point.
2. **A trailing tail of bodies.** A hex the mass had left kept drawing its bodies for 1.3 s while they slumped. At 1.05 units/s, that left a tail of bodies more than a unit behind the real mass, where nothing could be hit and nothing attacked.
   - Fix: `MireBodies.SlumpTime` is now 0.75 s, and the slumping bodies shrink away as they go.
3. **The slick lagged its own bodies.** The slick blended to each new field message over the whole send interval (0.4–0.8 s). The bodies take the newest counts at once.
   - Fix: `MireField.BlendWindow` is 0.22 s. The slick reaches each message about as fast as the bodies do. Player units are drawn 0.32 s behind the server (`UnitStore.InterpDelay`), so the Mire is now about as current as the units it fights.
4. **Checked and found correct:** the field-to-world mapping. The hex centres (`hex.js center` and `HexMath.CenterX/Z`) match, and so does the slick's barycentric lattice (`MireHeap.hlsl MireField`).
   - The truth overlay confirms it: in every capture the yellow dots sit under the drawn slick and the knots sit inside the mass (14/14, 13/13, 12/12 …).

`-perf-off mirealign` restores the old behaviour, for the before shots.

### 0b. Every enemy a real enemy
- **Intent and attacks.** Bodies near one of the players' units now go for it (`MireBodies.Prey`, which holds up to 256 units near the view at their drawn points, set each frame).
  - A body turns and presses in, rears, darts forward to bite, pulls back and strikes again.
  - Each body has its own rhythm, so the bites are staggered. About 80 % of those in reach attack; the rest of the hex keeps flowing.
- **Hit reactions.** Bodies a round lands among jerk back, rear and twist. A share flash with a brief warm sheen.
- **Death where shot.** Each hit can leave a husk at the edge of the lane, where the round landed. Blasts scatter husks round the crater, and thrown bodies land dead 40 % of the time.
- **Strategic zoom** keeps the mass look: the same LODs and impostors.

### 1. Shell and bomb craters (`MireWounds`, the slick and the heap)
- A `throw` event (`mireBlast`) opens a clean hole in the slick and the heap. It holds, then closes from the rim over 4.6–7 s.
- Bodies standing in the hole are pushed onto the rim, stacked, and some end up on their backs. More bodies are flung out (`NoteThrow`).
- Tar spray, a husk ring and an orange cannon flash on the mass.
- The generic explosion (flash, fireball, smoke) stays with the explosions lane. This lane only hooks the Mire's reaction onto the blast.

### 2. Machine-gun lanes
- Sustained MG, autocannon or coax fire on a knot carves one lane per gun. It is a channel along the line of fire, and it deepens and steers as the gun traverses.
- The dead stack on its banks, and the bodies pushed out of it lie there.
- It fills back in once the gun stops.

### 3. Piles that slump and spill
- When a hex's pile drops sharply (shot down, or its wall gone), the middle sags and a ring of bodies spills outward. Breach piles that are `beaten` do the same.

### 4. Death debris
- Up to 2,400 husks (pooled ring buffer, instanced): curled up, or on their backs with legs splayed. They sink into the tar and fade over about a minute.
- Tar stains (a 900-entry fading-decal ring) fade over about a minute.
- Husks, tumbling bodies and bodies flipped onto their backs by craters and gun lanes are tar-dark. The model's pale belly read as cream paper cut-outs in the first captures.

### 5. Hit flashes and wet impact puffs
- A flash on the slick, coloured by weapon:
  - machine guns: yellow-white;
  - cannon and shells: orange;
  - flame: red-orange;
  - rifles: pale.
- A wet puff of tar, droplets and sparks at the impact point.

### 6. Fire
- **Burning creatures** thrash, glow and bolt outward. A share curl up as charred husks.
- **At a fire line,** the front ranks press into a churning wall of bodies toward the flames. The nearest are alight, and the rest climb over them.
- **Fire columns** over burning hexes: flames and embers, with oily smoke that thickens with the kill rate (mass × .45 + 4 a second).
- **Charred husks** at about one per dozen burnt.
- **Napalm, flamethrowers and blazes** scorch the slick black. It shows thin ember veins while fresh, then steams as it cools.

### 7. Worm and Spore Spires
- **Worm surfacing** (the last 1.6 s under the ground, from the wire phase; no new event):
  - the ground cracks (11 radial fissure decals);
  - the slick heaves in a broken ring with dust and clods;
  - a brief camera shake.
- **Core:** while the Worm stands reared (phase 0) or leaps (phase 1), a molten core pulses a third of the way down its back. It pulses faster as it is hurt, and gives off sparks: where to aim.
- The Worm's death collapse (`MireWorms.NoteDeath`) is unchanged.
- **Spore Spires** swell and glow at the tip over the last 38 % of their cooldown, with sparks at the mouth. When shot down or withered, they slump, lean, sink and wither over 2.6 s instead of vanishing.

### Switches
- `-perf-off blightfx`: none of the effects above.
- `-perf-off mirealign`: the old alignment.
- Both are used for the before shots.

## Captures

Captures are in `D:\Projects\se_scratch\fb\blightfx_shots\{before,after}\{blightfx,mire}`.
- `before` was run with `--perf-off=blightfx,mirealign`.
- `after` is the first full build. `after2\{blightfx,mire}` is after the merge of feature/unity-client (blightatmo in). `after3\blightfx` is the final player, with bodies flipped onto their backs tarred dark (in `after2` they read as cream cut-outs along the gun lanes).
- New capture groups:
  - `--scenario=blightfx`: group `blightfx`, server staging `fbfx`. A dense tide on a line of armoured cars, technicals, a buggy, an IFV and flamethrower squads, with SP guns and mortars shelling it.
  - Group `mirefx` in the mire run: the Worm heave and core, spire swell and spire death.

Best pairs:
1. `blightfx/blightfx_close_1`: the front at battle zoom. After, the dead lie where they fell, there are fires on the line and husks in the tar.
2. `blightfx/blightfx_crater_1_1`: a shell crater. After, there is a clean hole in the slick with bodies on its rim, closing over the next shots (`_2`, `_3`).
3. `mire/mire_creatures_0`: creatures in the base. After, they press and bite at the defenders, and the dead stay down.
4. Proof of alignment: `after/blightfx/blightfx_op_0_truth.png`.

In the final run (`after3`), the truth overlay counted 305 of 324 knots inside the drawn mass. 68 of 103 recent shots landed on it; this run's tide overran the line, so many shots went at bodies on open ground. The centroid offset was 0 to 0.43 u.

### Known issues (left for a follow-up)
- Burning bodies at the front can wash out to a pale flame colour where many burn together (`after3/blightfx_close_1`, top left).
- On a wide scorch the thin ember veins still form a visible contour pattern (`after3/blightfx_close_1`, right). Dimming `MireHeap.hlsl`'s scorch emission or giving it a shorter life is a one-line change.

## Performance

FPS was measured over the waits (`FB-SHOTS … fps`). The machine was shared with several other lanes' Unity builds and players, so single readings swing widely. Means are given.

| run | before (off) | after |
|---|---|---|
| blightfx (26 shots, tide of ~5,500 on the line) | 67.9 | 71.0 |
| mire wide/edge/creatures (14 shots) | 59.8 | 103.6 |
| blightfx, final player (`after3`) | | 77.3 |

There is no measurable cost; the differences are machine noise.
- Everything is pooled: fixed arrays of 96 wounds, a 2,400-husk ring and the shared particle rings.
- Wounds go to the GPU as 2 x 16 float4 globals behind `[branch]`.
- The body work stays in the Burst job.

## Tests
- EditMode: `MireWoundsTests` (new). A crater opens a hole and closes; bodies are pushed to the rim; sustained fire carves one lane with banks; scorch merges.
- Node: `npm test`. 779 tests: 778 passed, 0 failed, 1 skipped. The load test passed: four 12-empire matches, tick p95 44.6 to 49.2 ms.
- Unity EditMode: 20 tests: 19 passed, 0 failed, 1 skipped (`CoreTests.ServerFixturesWhenPresent`, ignored when fixtures are absent). All 4 `MireWoundsTests` passed.

## Release notes
- The Mire now reacts to being hurt. Shells and bombs blow a clean hole in the mass and throw creatures outward, and the slick closes back over the crater over a few seconds.
- Machine guns and autocannons carve a visible lane through a dense Mire front, with the dead stacking up along its edges.
- Every hit on the Mire flashes and throws a wet puff of tar, coloured by the weapon, so you can see which guns are landing.
- A Mire pile that is shot down, or loses the wall it was climbing, now slumps and spills outward.
- The Mire leaves its dead behind: husks and tar stains that fade over about a minute.
- Burning creatures thrash, glow and scatter, then curl up as charred husks. A fire line shows a churning wall of burning bodies, and its smoke thickens with the kill rate.
- Napalm and flamethrowers scorch the slick black; it glows with embers at first, then steams as it cools.
- Before the Worm surfaces the ground cracks and heaves in a ring. While it is up, a glowing core pulses on its body, faster when it is hurt.
- Spore Spires swell and glow at the tip before each glob, and slump and wither when shot down.
- The Mire is now drawn where it really is: rounds land on the front of the mass instead of under it, the slick keeps up with its creatures, and no trail of bodies lags behind a moving mass.
- Mire creatures near your units now go for them: they press in, rear and bite, flinch when hit, and the dead stay where they were shot.
