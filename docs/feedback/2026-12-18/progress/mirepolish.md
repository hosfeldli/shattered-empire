# mirepolish: the Mire as a living horde, not a black hole (Round 3 "Blight look", part B)

Lane `fb/mirepolish`. It follows blightfx, which made the Mire react to damage and fixed where it is drawn. The coordinator's review of blightfx's final captures (`blightfx_shots/after3/blightfx/blightfx_close_1.png`, `blightfx_crater_1_1.png`) found five problems. This lane fixes them.

The user's complaints behind this work:
- "the position of the horde doesn't match where it's actually located"
- "every enemy doesn't feel like a real enemy"
- "the Blight aren't very fun to play against", and not visually exciting.

Every change is client-side: shaders plus one particle colour. The server, the protocol and the PerfFlags are untouched. `-perf-off blightfx` and `-perf-off mirealign` behave as before.

## What changed

### 1. The slick has value structure (`MireSlick.shader`, `MireHeap.hlsl`)
Before, most of the slick was close to pure black. Its material colours were `Color` properties (`_Base` .06 and `_Crevice` .012). Unity converts those from sRGB, so the shader received about .005 linear: a black hole in the map.

Now:
- **Colour.** The chitin is a dark, oily brown-green (linear constants in the fragment, never black). Some clumps are redder and some greener, so the mass looks like bodies of a few kinds packed together. The crevices between the shells are darker.
- **Body forms that hold at every zoom.** Clumps of bodies a few metres across bend the normal, so the mass looks lumpy even where the carpet's single shells have faded to their average. There are two octaves of value noise with analytic gradients (`MireNoiseD`, no extra taps). The clumps drift and swell as bodies shove, and they are stronger where the mass is dense.
- **Occlusion.** The gaps between clumps are shaded, and so are the valleys between the mounds where the heap is tall. The vertex now passes the drawn heap height to the fragment for this.
- **Lighter where thin.** Near the edge of the mass, and where it is sparse, the film lightens to a thin wet brown skin.
- **Wet sheen.** The ichor between the bodies and the thin film catch the sun: a broad sheen on the clumps' sunward faces, sharp glints, brightest at the wet edge. The charred slick gets none. The shells keep their dull chitin highlight. mirevol's "too liquidy" was kept in mind: the sheen is on the ichor between the bodies, not a glossy pool.

### 2. Ember veins no longer draw a contour map (`MireHeap.hlsl MireWoundShade`)
The veins were a single iso-line of one smooth noise, which drew long closed loops over a wide scorch. Now:
- the cracks are domain-warped, so they are crooked and crackled;
- they are broken into short dashes and kept only in scattered patches;
- they are about a third as bright, and deep red where they cool.

A scorch now reads as charred ground with embers in it.

### 3. A burning front stays orange-red (`MireCreature.shader`, `EffectsRenderer.BlightFx.cs`)
- Burning bodies were wrapped in flame up to about 5.5x over the whole body. Tonemapped, a crowd of them washed out to pale cream.
- Now the flame is tongues over the back and upper flanks, in deep orange-red. The underside stays a charred silhouette.
- The body's emission (flame plus ember eyes and cracks) is held under a ceiling with its hue kept: red at most 1.6, green at most .36 of red, blue at most .08 of red.
- The Mire's fire-column flames start hot orange instead of the pale flame core, with less alpha and heat, so many overlapping tongues no longer add up to white.

### 4. Creatures read as creatures (`MireCreature.shader`)
- **Chitin colour.** The model's vertex colour is near-black (about .04, about .003 linear) and carries its baked occlusion. It is now read as that shade over a dark red-brown chitin, a value lighter and a little redder than the slick's olive. The impostors use the same chitin.
- **Sun catch.** A stronger broad highlight catches the sun on the back and shoulders.
- **Rim.** A sky-and-sun rim, stronger when backlit, outlines each body against the slick and against its neighbours.
- **Back cracks.** The ember cracks on the back are dimmer (1.8x, was 2.4x), so a body reads as a dark shape with ember eyes and seams, not an orange blotch.
- **Motion is unchanged:** blightfx's presses and bite lunges, hit flinches and VAT gaits, now visible because the body is.

### 5. Hits read as fire landing on bodies (`MireHeap.hlsl`)
The slick's hit flash was a soft disc about 6 m wide that read as a spotlight. It is now a small hot splash, broken by noise into spatter, with a faint glow round it. It still lands on blightfx's impact point (`MireImpact`), the same point the tracer ends at and the wet puffs and sparks start from. The bodies there still flinch and flash.

## Captures
`D:\Projects\se_scratch\fb\mirepolish_shots\`:
- `before\{blightfx,mire}`: the blightfx final player (`player_blightfx`, build 5017e05).
- `after1\...`: this lane's first-pass player.

- `after1\{blightfx,mire}`: player `player_mirepolish_a1` (commit e713852, the first pass).

The second-pass values (commit 88275e1) were never built or captured; see the Handoff below.

Best before/after pairs (`before\...` against `after1\...`):
1. `blightfx\blightfx_close_0`:
   - Before: the burning bodies were pale cream and the scorch had orange contour loops.
   - After: the burning bodies are orange-red with dark shapes, the contours are gone, and the slick shows lumpy brown-green clumps with a wet sheen.
2. `blightfx\blightfx_close_1`:
   - Before: wide orange iso-line veins on the scorched heap, and a broad pale "spotlight" hit disc.
   - After: neither. The heap reads as heaps of bodies.
3. `blightfx\blightfx_front_1` (operational zoom): the pale cream crowd of burning bodies is gone. The mass is still too dark here (unfinished, see Handoff).
4. `mire\mire_creatures_0` (close, under the Blight sky): little change. The creatures are still hard to separate from the slick (unfinished).

### Alignment (truth overlay, `_truth.png`)
Summed over all shots:

| run | knots inside the mass | shots on it |
|---|---|---|
| before blightfx | 321/335 | 130/148 |
| after1 blightfx | 318/326 | 79/80 |
| before mire | 311/311 | 59/61 |
| after1 mire | 314/315 | 58/58 |

The overlay still passes. This lane did not touch the alignment code.

## Performance
Mean FPS over the capture waits. The machine was shared with other lanes' builds, so single readings are noisy.

| run | before | after1 |
|---|---|---|
| blightfx (26 shots, tide of ~5,500) | 46.4 | 44.2 |
| mire (14 shots) | 33.4 | 48.1 |

There is no measurable cost. The slick adds about four value-noise evaluations and two specular terms per fragment, and the creatures add a few ALU ops. Nothing new is allocated or drawn.

## Tests
- `npm test` (after merging feature/unity-client at 1fa4ceb): 810 tests, 809 passed, 0 failed, 1 skipped. The load test passed.
- **Unity EditMode: not run.** The run was queued with the a2 build under the build lock, but the lane was wound down before it got the lock. The a1 player build compiled all shaders and scripts without errors (`mirepolish_logs/build_a1.log`, "Build Finished, Result: Success").

- Final vehicles-lane pass (2026-12-23, after the HE, body cam, readable and Mire commits): `npm test` 822 tests, 821 passed, 0 failed, 1 skipped. Unity EditMode under the build and editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\vehicles_logs\editmode_final.xml`).

## Release notes
- The Mire no longer looks like a black hole. Its mass shows lumpy heaps of bodies in oily brown-green, lighter wet edges where it thins, and a wet sheen that catches the sun.
- Mire creatures stand out from the mass they crawl over: a lighter chitin, a sun-catching back and a rim of light, so you can see each one press in and bite.
- Burning Mire stays a fierce orange-red with dark bodies in the flames, instead of washing out to a pale glow when many burn together.
- Scorched Mire shows scattered glowing cracks instead of orange contour lines.
- Hits on the Mire are a tight hot splash of spatter where each round lands, instead of a broad soft glow.

## Slick lift and verification (vehicles agent, 2026-12-23)

- 88275e1 was built and captured with the merged branch (`mirepolish_shots\after2`). At operational zoom the slick was still close to black.
- `MireSlick.shader` now lifts it further:
  - shell (.084, .073, .039), crevice (.021, .018, .010) and thin film (.12, .10, .058), all linear;
  - at range, the clump occlusion is held at .82 or above (`ao = lerp(max(ao, .82), ao, c.w)`), so the lumps keep their relief where the shells have averaged out.
- `after3\blightfx` (player `units2`) shows lumpy brown-green relief across the mass in `blightfx_op_0` and `blightfx_front_1`, still darker than the ground. The darkest patches left are smoke from the fight over the slick and the Blight grade, not the slick itself.
- Creature readability (Unfinished item 2) was not re-tuned.

## Handoff (wind-down, 2026-12-23)
Branch `fb/mirepolish`. Commits:
- e713852: first pass, built and captured;
- 88275e1: value lift, **WIP: committed but not yet built or captured**;
- 1fa4ceb: merge of feature/unity-client (clean; it touched no Mire file).

### Done and verified (a1 player and captures)
- **Ember contours (item 2).** Fixed in `MireHeap.hlsl MireWoundShade`: warped, dashed, patchy and dim. No iso-lines remain in `after1` close shots.
- **Fire washout (item 3).** Fixed:
  - `MireCreature.shader` frag: flame tongues on the upper body, and the emission ceiling with its hue kept;
  - `EffectsRenderer.BlightFx.cs MireFireColumn`: FlameHot instead of FlameCore, alpha .7, heat .35.
  - Burning bodies stay orange-red in `after1`.
- **Hit flashes (item 5).** Tight splash in `MireHeap.hlsl`. It is shown in the captures, but no shot isolates it well.

### Unfinished
**1. Slick values** (`MireSlick.shader` frag: `shellC` / `creviceC` / `thinC`, the far-average lerp, the wet `SE_Specular` terms).
- a1 gave lumpy brown-green with a sheen at close zoom, but it is still near-black at operational zoom (`after1/blightfx/blightfx_front_1`, `blightfx_op_*`).
- 88275e1 raises the shell to (.056, .049, .026) linear and weights the far average 80 % toward the shell. Unverified.
- Next: build, capture `--scenario=blightfx` and `--scenario=mire --only=mire,mirecreatures`, and compare `blightfx_front_1` and `blightfx_op_0`. If the slick is still dark at range, raise `shellC` again, or raise `lumpK`'s floor (.35) so the clumps' shading carries at distance. Keep it darker than the ground.

**2. Creature readability** (`MireCreature.shader`: the chitin constant `float3(.085, .058, .042)` in `MC_Vertex` (model and impostor), and `rimC` in the frag).
- In a1 (chitin .05, rim weak) the bodies on the slick barely separate under the Blight sky (`after1/mire/mire_creatures_0`).
- 88275e1 raises the chitin to .085 and doubles the rim. Unverified.
- If still weak: add a slight value lift for LOD1 and impostors only, or raise the `_Gloss` term (.85x).

**3. EditMode tests.** Not run; run them under the build lock (`mirepolish_logs/build3.sh <tag> tests` does the build and EditMode together, and honours BUILD_NEXT).

### Known issues
- Under the Blight atmosphere grading (`mire_creatures_*`) everything is very dark; that is the grade, not the Mire shaders.
- A few pale bodies still show near shell blasts in `after1/blightfx_front_1` (thrown or lit by explosion fx lights). Not investigated.
- The red smoulder speckle in the slick's crevices (`smoulder` in the `MireSlick` frag) shows as a red tint in places. Unchanged from before.

### Paths
- Before: `D:\Projects\se_scratch\fb\mirepolish_shots\before\{blightfx,mire}` (player_blightfx, 5017e05)
- After: `D:\Projects\se_scratch\fb\mirepolish_shots\after1\{blightfx,mire}` (player_mirepolish_a1, e713852)
- Logs and build script: `D:\Projects\se_scratch\fb\mirepolish_logs\` (build_a1.log, npmtest1.log, build3.sh)
