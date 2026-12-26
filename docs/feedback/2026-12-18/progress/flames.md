# flames: one layered, billowing fire look for every flame

Lane `fb/flames`, cut from 2b8794e8. The user asked: "Fix the flames all around to look even better." Earlier they had judged the flamethrower turret's jet a thin, laser-like beam. Every fire in the game now shares one layered look: a solid flame body, a hot core, licks, embers, smoke from the flame tips and heat on the ground. Every source was moved onto it, and `-perf-off flames` brings back the old look.

Commits: 79aeefc6 (the shared look, every source, kill switch, capture staging), 5a2e6c57 (fatter level-scaled jets, bigger fires, softer soot, lighter glow), 797dfb5b (performance trims after the stress A/B).

## What changed

### The shared look (`Runtime/Effects/EffectsRenderer.Flames.cs`, new)
- `FlameVolume` builds one fire from several layers:
  - an alpha-blended flipbook body (`EmitFlipbookBody`), orange to deep red, which stays solid over bright daylight ground;
  - an additive white-yellow core, lower and narrower, that blooms in HDR;
  - a faster lick tearing off the side;
  - embers when the camera is close.
- The body is skipped below the Medium effects tier (Intensity < .7).
- `FlameSoot`: dark smoke rolls off the flame tips and greys as it climbs.
  - On Medium and higher it uses the simulated blast-sprite billows (six-way lit, so the fire lights them from below).
  - On lower tiers it is a plain puff.
- `FlameSpot`: each fire leaves a flickering heat glow on the ground and a heat light.
  - The glow goes into the wildfire's SE/GroundGlow batch, and the light into the effects light budget.
  - Nearby fires merge into one spot.
  - There are at most 128 spots, and only the 8 nearest the view are lit.
  - There are no spots past zoom 60 and no spot lights past zoom 45.
- `Billboard.shader` (`_SE_FlameLook`):
  - Flipbook flames get a noise bend and cool from hot at the root to dimmer at the tips.
  - The alpha body's tips darken a little toward soot.
  - Ribbons, which are the jet stream, have lobed, rolling, torn edges and a sooty alpha fringe.
- Budgets:
  - 22 detailed fires per 0.15 s and 10 detailed jets per 0.25 s, both scaled by the effects tier.
  - Fires past the budget, or past zoom 45, draw as one volume with a plain puff.
  - Everything uses fixed arrays: no per-unit GameObjects, materials, lights or allocations.

### Per fire source
- **Flamethrower turret (fl1-3) and flame troopers (`FlamerJet`):**
  - The stream is a tight rod at the nozzle that widens with distance. It snakes on two beats, heaves and rides a slight ballistic arc.
  - Past about two thirds of its length it breaks up into rolling fireballs that the air brakes hard. They swell and climb off the stream.
  - An additive halo blooms the lead jet's outer half, and a white-hot core runs its first half.
  - Where it lands:
    - flame volumes lick up the target;
    - fireballs roll off it;
    - smoke, sparks, drips, side splatter and burning splashes;
    - a heat light holds through the volley;
    - a ground glow spot and a scorch mark are left behind.
  - Reach: the jet ends at the weapon's reach (turret 2.45, or 2.85 from level II; troopers 2.55), so it never stretches past a target backing away.
  - Body size: a turret's jet is heavier at each level (bulk 1.25, 1.4, 1.55). A trooper's lead wand uses .85 and the others .7.
  - The squad's extra wands skip the halo and the landing fire.
- **Burning ground (turret napalm at levels II and III, the Blight's Flame Squad):**
  - Layered low volumes are spread over the patch, with embers, heat shimmer, smoke and a ground glow spot.
  - `Ignite` is a burst of four volumes and a fireball.
- **Burning buildings, breaches, wrecks and spilt fuel (`Fire`):**
  - One to three layered volumes, sometimes with a tall tongue, plus embers, tip smoke and a heat spot that lights walls and hulls.
  - Wrecks still cook off now and then.
- **Wildfire and burning trees (`ForestFlamesLayered`):**
  - Each burning tree has a crown volume and a foot volume, with ground tongues between trees, sparks, tip smoke and heat shimmer.
  - The flame budget is 190 per pass (130 before).
- **Other fire:** the Mire's fire line uses the same volumes. Explosion fireballs already used the simulated blast sprites and are unchanged.

### Kill switch and capture staging
- `-perf-off flames` (`PerfFlags.OffFlames`) restores the old look: the `*Legacy` methods and `_SE_FlameLook` 0.
- Dev capture staging only:
  - `sandbox scenario fbflames` (`server/sim/devFeedbackScenario.js` `stageFlames`) stages:
    - flame turrets at levels I, II and III facing tough foes;
    - two Flamethrowers III rifle squads;
    - three burning tank wrecks;
    - two burning facilities;
    - forest fire near home.
  - The client capture group is `flames` (`GameBootstrap.FeedbackShots.cs`), run with `node tools/fb-shots.mjs --scenario=flames`.
- No gameplay, server-rule or wire changes.

## Checks

### Screenshots
`D:/Projects/se_scratch/fb/flames_shots/`, all from the final build (`player_flames_a6`) and the same cameras:
- `before/`: the same build with `-perf-off flames`.
- `after/`: the new look.
- `sheets/`: before | after side by side, for all 20 shots.
- `picks/`: 8 picks, 1920 px wide, under 300 KB each:
  - turret jet at levels I and III;
  - troopers;
  - burning building;
  - burning wreck;
  - wildfire;
  - base at operational zoom;
  - turret at night.

What the shots show:
- **Turret jet:** it now reads as a wide, billowing stream breaking into fireballs, where it used to be a thin yellow rod with a black smoke blot.
- **Burning building:** a clear blaze with a heat glow on the walls and yard, where the old look showed barely visible flames.
- **Wreck:** visible flames, where the old look was a glow blob.
- **Troopers:** the streams billow, and a heat glow on the ground replaces the old black smoke sheet.

Capture figures, base at operational zoom with many fires:

| | fps | live particles | lights |
| --- | --- | --- | --- |
| before | 68.6 | 16,458 | 15 |
| after | 67.4 | 17,420 | 26 |

### FPS (stress A/B)
Settings: `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90` at 1920x1080 windowed. Before is the same build with `-perf-off flames`. Final build a6 had 10 runs: 2 pairs with after first, then 3 pairs with before first. Values are fps, median (mean) [range].

| zoom | before | after |
| --- | --- | --- |
| far | 41.3 (41.48) [40.9-42.3] | 41.7 (41.70) [41.4-41.9] |
| middle | 37.0 (36.96) [35.5-38.3] | 36.5 (36.42) [35.1-37.9] |
| close | 37.0 (38.24) [35.9-42.2] | 37.1 (37.10) [35.7-38.5] |
| warmup | 39.0 (39.24) [38.8-39.9] | 39.5 (39.44) [39.0-39.8] |

- Notes on the final build:
  - Far, close and warmup are level or better.
  - Middle is 0.5 fps lower by median, inside the 3 fps run-to-run spread: the stress scene's content varies between runs, with close triangle counts of 26-36 M.
  - The close mean of the before runs is lifted by one light run (42.2 fps at 26.7 M triangles).
- Earlier builds and the fixes:
  - Build a3 lost about 1.6 fps at middle and close, and build a5 still lost 1.5 fps at far.
  - The fixes were in 797dfb5b:
    - only the 8 nearest flame spots are lit, and none past zoom 45;
    - the squad's extra wands are leaner;
    - the fire detail budget dropped from 28 to 22;
    - far fires are plain.

### Tests
`npm test`: 952 pass, 0 fail, 1 skipped; the load test passes.

## Open issues
- The landing fireballs of the turret jet (upright blast sprites) can show a straight bottom edge where they meet a slope.
- The particle rings are close to full in big fire scenes. The capture skipped 882 particles over the whole run (122 with the old look), so the oldest particles get recycled early. Not seen in the stress scene.
- The wildfire gain is modest: taller crowns and smoke, but it is still per-tree flames.
- The stress scene has few fires, so the A/B mostly guards the cost of the always-on paths. The capture's operational shot (many fires) is 1.2 fps lower at about 67 fps.

## Release notes
- Every fire in the game has a new layered look: a solid flame body with a white-hot core, licks of flame, embers, smoke rolling off the tips and a flickering heat glow on the ground and nearby walls.
- The flamethrower turret's jet is no longer a thin beam. It widens and billows along its arc, breaks into rolling fireballs, lands in a lick of flame and stops at the turret's true reach. It is heavier at each level.
- Flame troopers' streams billow the same way, and burning buildings, wrecks, napalm ground, forest fires and the Mire's fire line all share the new fire look.
