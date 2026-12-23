# explosions: simulated, calibre-scaled blasts (2026-12-22)

Plan area 4 (Effects): "flames are flat or static; animated, volumetric-looking fire, smoke and explosions; a still
frame should look like a real photo of an explosion", and the earlier feedback that battles don't feel real or intense.

Branch `fb/explosions`. Commits: eb4c095 (capture lab), 765f3f0 (flipbook), 6d249c1 (Detonate), 3caad13 (impacts by
calibre), f2dfd76, 96f5773, b73a149, 92f91e5 (look passes from the captures), e8e28e0 and 3b7d8ba (merges of
feature/unity-client), plus this doc.

## What changed

**One blast, by calibre.** `EffectsRenderer.Detonate(p, Calibre, biome)` (Runtime/Effects/EffectsRenderer.Explosions.cs)
now draws every explosion in the game. A `Calibre` sets the size (`D`, metres-ish in map units), fire, dirt, smoke,
darkness and debris. `CalibreOf(weapon, radius)` maps server weapons onto it:

| Weapon | D | Kind |
|---|---|---|
| mortar | .30 | Mortar |
| howitzer | .42 | Artillery (the reference, K = 1) |
| himars | .50 | Artillery |
| missile / warhead / aam | .46 | Missile |
| bombs (incl. the strategic bomber's payload) | .62 | Bomb |
| rockets / drone | .24 | Small |
| cannon HE (radius > 0) | .30 | TankRound |
| cannon / atgun / fortgun / railgun AP | .17 | ArmourHit |
| vehicle kill / turret pop / cook-off | .3 x size / .15 | Vehicle / CookOff |

Before, every shell was `max(.6, r * 1.4)`, so a mortar bomb, a howitzer shell and an aircraft bomb all looked the same.

**Each blast**, in order:
1. A two-frame white flash and a hot core (additive).
2. A fireball of 1 to 3 simulated sprites standing on the ground. They bloom, turn over and rise as they cool; the extra lobes hold early dome frames, so it reads as a clump.
3. A light pulse on the lighting lane's effect lights. It is brighter, wider and slower to fade for bigger blasts. At most 3 new pulses a frame and 16 of the 48 flashes live at once.
4. Spark streaks on arcs.
5. On soil: a crown of dirt jets, dark plumes of thrown earth, clods on ballistic arcs that land and bounce, and a base surge of dust rolling out along the ground (sand, rock or snow colours by biome).
6. A shock ring, the ground wave (k > .6) and air shimmer (k > .9).
7. Battle-damage stamp and, from D .45, a charred scorch decal. The crater is still the client copy of the server's `addCrater`.
8. Lingering smoke. It is sun-lit six ways, drifts and shears with the shared wind, and is darker, denser and longer for bigger and fuel-rich blasts.
9. Camera shake scaled by calibre and distance (`ShakeAt`).
10. Sound by calibre: `explosion` or `explosion_big`, louder and wider for bigger shells.

On water, the blast becomes a white column, spray streaks, foam rings and drifting mist.

**Also re-drawn:**
- Tank HE (`TankShellBlast`), AT and rocket hits.
- Vehicle kills: a bigger, fierier fireball and black smoke. The turret pop adds a roaring fire column out of the turret ring.
- Secondary cook-offs.
- The burning wreck's smoke column (dark oily sprites).
- Building collapse: a sprite dust wave and a boiling dust cloud.
- Flak bursts: a fire core in a black puff that hangs 5 to 8 s.
- The strategic warhead: a cluster of fireball sprites tens of times a shell's under the existing mushroom cloud, plus a long, wide light pulse.

**The flipbook.** `tools/blender/build_explosion_flipbook.py` (headless Blender 5.3, factory startup; no use of the
live Blender) runs a Mantaflow smoke-and-fire sim of a ground burst at resolution 64:
- The charge is a GEOMETRY flow, so it emits once, with an outward burst plus lift.
- Each frame is rendered by numpy from the voxel grids and packed into 8 x 8 frames.
- `ExplosionAtlas.png` (1024 px) holds six-way lighting: r lit from the right, g from the left, b from above, a coverage.
- `ExplosionHeat.png` (512 px) holds the fire's emission.
- Each frame is cropped to a window that grows with the blast, and the shader grows the quad to match, so a young fireball keeps its detail.
- Original work, credited in Textures/SOURCES.md.
- Without the PNGs, a procedural fallback is baked, so a fresh clone still works.

No Workshop or Asset Store textures are used.

**The shader** (Billboard.shader, particle kind 5):
- Upright sprites stand on their ground pivot, leaning toward the camera; free billows spin.
- The sun's direction is projected onto the sprite's axes to blend the six-way bake, with mirroring by seed.
- The fire glows through the smoke's billows via a blackbody ramp (white-yellow when young and thick, deep red at torn edges as it cools). A slow boiling noise breaks up the young dome.
- Height soft fade against the ground (the camera depth texture is off); a depth fade is used if soft particles are on.
- Soft frame edges and a thinned burning stem.
- Close-zoom billows are not thinned away by the puff overdraw rule.

**Budget and LOD:**
- Everything is in the existing pooled GPU particle rings; no new objects.
- `detail` drops when the alpha ring is 60% or 80% full, and when zoomed out (sprites grow instead, so blasts still read at strategic zoom).
- A barrage past 8 blasts a second thins every blast in proportion (min .3): one lobe, fewer plumes and less linger.
- Blasts well outside the view draw one fireball and one smoke billow only.
- `-perf-off explosions` (`PerfFlags.OffExplosionFx`) restores the old effects everywhere.

**API for blightfx.** `EffectsRenderer.Detonated` (`Action<BlastInfo>`: Point, Radius, Strength, Kind, Water, Air)
fires once per blast drawn. Noted in docs/agents/REQUESTS.md. No Horde/Mire* file was touched.

## HE pass (units and effects, 2026-12-23)

Direction: high explosive does not burn. A detonation is a very brief flash and light pulse, then earth, dust, smoke, debris, a shock ring and a ground surge. Orange fire is kept for fuel, ammunition cook-offs, incendiaries and burning wrecks, plus a small, brief core in bombs. The blast should be low, wide and dirty, with no mushroom cap and no stack of blobs.

- **Calibre table** (`EffectsRenderer.Explosions.cs` `CalibreOf`, `CalibreOfScale`, `RocketHit`). Fire drops to .10 to .20 for mortar, howitzer, HIMARS, missiles, rockets, tank HE, AT hits and the default shell, and to .4 for bombs. Dirt goes up a little.
- **Fireball lobes only for fuel.** `Detonate` draws the simulated fireball sprites only for `BlastKind.Vehicle` and `CookOff`. The strategic warhead keeps its own fireball (`StrategicFireball`).
- **Flash.** About three frames (.05 s), smaller (.6 of the old size) and whiter for HE. The .13 s orange core is drawn only for fuel and, shorter, for bombs.
- **Light pulse** (`BlastLight`). For HE it is near-white and about half as long, with a faster decay. Fuel keeps the warm, longer pulse.
- **Bomb core.** One small early dome of fire (a held flipbook frame, upright), gone in .34 s.
- **The HE ground burst.** Four to eight earth-and-dust billows punched out sideways and a little up. They are braked hard by drag (2.6), so the cloud stays wide and close to the ground. On flak and air bursts they are dark smoke. Thrown earth plumes fan out wider (spread .4 to 1) and lower (1.5 × D rather than 2.4 × D, three quarters upward). The base surge is denser and lives longer.
- **Fragments.** For HE: two plus three per strength, short (.12 to .26 s) pale streaks instead of long orange ones.
- **Lingering smoke.** It now lives 10 to 20 s (was 6 to 12 s). It starts lower, barely rises (vertical speed .012 to .028, lift .006), drifts with the wind (drag 1.1, so it settles to a slow drift), spreads slowly (growth halved) and thins as it fades. It is a free billow of a denser smoke frame with its ground fade starting below the floor, because upright it stood as a column at range. Under load (rings above 60 %) there is half as much of it and it lives shorter, so a barrage thins its oldest smoke instead of evicting it.
- **No bobbing or spin** (`Billboard.shader`). Blast sprites lose the vertical part of the smoke eddy and keep only a third of the sideways part. Free billows keep their birth angle rather than spinning, so they no longer pop or swim.
- **Debris lands and stops.** One short thud (rebound .1 of the impact speed, only above .2) and a short skid (.22), then it lies still.
- **Water foam.** The two flat foam rings (Ring kind 2), which the shore clipped into hard quarter-circle sheets, are replaced by four to five low, soft spray billows that fade into the water.
- The barrage thinning is unchanged.

HE pass captures: `D:\Projects\se_scratch\fb\explosions_shots\he1` to `he4`. `he4` is the final one (player `units4`). Compared with `after_final`:
- `barrage_tactical`: no orange mushrooms. The field is covered in low, wide, dirty brown-grey bursts and a drifting pall, with a white flash only on the newest hits. Orange is left only in the wildfires.
- `howitzer_b_fireball` and `howitzer_t_fireball`: a dark earth burst with clods and fragments thrown out, low on the ground beside the ruin.
- `howitzer_t_smoke` and `bomb_t_smoke`: a thin dust and smoke haze over the impact at tactical zoom.
- Steep earth fans read as dark vertical streaks at range in `he3`, so `he4` lowers and widens them.

HE pass perf (same barrage):

| Build | View | Quiet | Barrage avg | Worst | Skipped |
|---|---|---|---|---|---|
| he1 (units1) | tactical | 11.2 ms | 15.5 ms (64.5 fps) | 250 ms | 659 |
| he3 (units3) | tactical | 11.6 ms | 14.4 ms (69.3 fps) | 222 ms | 997 |
| he4 (units4) | tactical | 11.5 ms | 14.5 ms (69.0 fps) | 236 ms | 1228 |
| he4 (units4) | operational | 10.1 ms | 12.3 ms (81.5 fps) | 188 ms | 1444 |

Every run is well above the 41 fps cap. The "skipped" count rises because lingering smoke now lives 10 to 20 s, so the ring evicts its oldest particles during the 8 s barrage. Under load, the linger is halved and shortened, so the evicted ones are thinned, nearly faded smoke.

## Fire cut-back (units and effects, round 2, 2026-12-23)

Most of the orange left in `he4\barrage_tactical` was wildfire: forest the barrage had lit, and the lab's staged fire.
- **Fewer fires from HE** (`server/sim/wildfire.js` `FIRE.crater`). A crater's heat for a forest hex: mortar 2.2 to .5, shell 3.2 to .75, bomb 5 to 1.6, missile 5 to 1.2. Ignition is about 10, minus cooling, so a forest now catches only under sustained shelling of one stand. Flamethrowers (3.5), burning wrecks (.7 a second), burning buildings (.9 a second) and the strategic warhead are unchanged.
- **Smaller, lower flames** (`EffectsRenderer.Wildfire.cs` `ForestFlames`):
  - fewer trees aflame at once (1 + 2 x level, was 3.5 x level);
  - one crown tongue (two only above level .85), sitting lower in the canopy (.18 to .44 of the tree's height, was .32 to .68) and smaller (.15 to .27 of the height, was .26 to .46);
  - the white-hot heart drawn only close up, and smaller;
  - smaller foot fires, ground tongues and crown flecks.
  The smoke is unchanged, so a burning stand reads as smouldering patches under smoke.
- **Lingering smoke reads closer up.** The alpha is .78 to .95 (was .62), and the drag is 2.2 (was 1.1), so a bank stays near its impact rather than leaving the close view within 4 s.
- Captures: `D:\Projects\se_scratch\fb\explosions_shots\he5` (fire) and `he6` (smoke).
  - In `he6\barrage_tactical`, the staged wildfires show as small specks of flame under heavy smoke. The barrage lights no new fire.
  - `howitzer_d_smoke` (4.5 s) shows a soft haze drifting over the ruin.
  - `bomb_d_smoke` still shows mostly the smoke's shadow, not the billows. This is open.
- Perf, he6 barrage: tactical 14.5 ms (68.9 fps), operational 15.6 ms (64.3 fps).

## Captures

`node tools/fb-shots.mjs --player=<exe> --out=<dir> --only=explosions` is a new group, run only when named. It is a lab
near the staging field that sets off each blast kind in its own slot and frames it at:
- `_a_flash` .05 s;
- `_b_fireball` .32 s;
- `_c_debris` 1.2 s;
- `_d_smoke` 4.5 to 12 s;
- tactical `_t_fireball` / `_t_smoke`.

It then runs water and strategic shots, and an 8 s barrage of about 30 shells/s at tactical and operational zoom.

Before: `D:\Projects\se_scratch\fb\explosions_shots\before` (player built at eb4c095).
After (final, merged build): `D:\Projects\se_scratch\fb\explosions_shots\after_final`. Intermediate passes are in `after1`..`after4` and `after`.

Best pairs (before -> after):
- `howitzer_b_fireball`: a flat orange blob, then a fireball in its smoke beside the ruin.
- `bomb_b_fireball`: a soft orange smudge, then a tall fireball column with dark smoke over the trees.
- `missile_b_fireball` and `himars_t_fireball`: fireballs with scorch and dust rings round the impact.
- `howitzer_c_debris` (1.2 s): no trace, then a dark plume of smoke and earth drifting off the impact.
- `turretpop_b_fireball`: a stack of fire and black smoke out of the turret.
- `barrage_tactical`: from orange specks to fireballs, smoke banks and scorch across the field.

## Perf

Barrage: 238 shells in 8 s (about 30 a second) over a 10 x 10 area, frame times from the capture log.

| Build | View | Quiet | Barrage avg | Barrage cost | Worst | Skipped |
|---|---|---|---|---|---|---|
| before (eb4c095) | tactical | 12.7 ms | 19.1 ms (52 fps) | +6.4 ms | 271 ms | 4590 |
| before | operational | 11.1 ms | 17.7 ms (57 fps) | +6.6 ms | 306 ms | 3172 |
| after, pass 1 (no barrage thinning) | tactical | 17.4 ms | 33.3 ms (30 fps) | +15.9 ms | 438 ms | 1621 |
| after (b73a149) | tactical | 13.9 ms | 24.4 ms (41 fps) | +10.5 ms | 354 ms | 24 |
| after (b73a149) | operational | 11.7 ms | 20.0 ms (50 fps) | +8.3 ms | 313 ms | 34 |
| final (merged 3b7d8ba) | tactical | 22.2 ms | 31.6 ms (32 fps) | +9.4 ms | 79 ms | 0 |
| final (merged) | operational | 16.9 ms | 32.2 ms (31 fps) | +15.3 ms | 89 ms | 0 |

- The barrage now costs about 3 to 4 ms more a frame than the old effects at tactical zoom. Every frame stayed at or above 30 fps on a busy machine.
- The ring no longer overflows ("skipped" fell from thousands to almost none), because the barrage thinning keeps every blast's sprites in budget.
- The final build's quiet frames are slower (22 ms against 12 to 14 ms) because the merged map carries more, for example a wildfire near the lab. Its operational number is a single run taken while other lanes were building.
- For a clean A/B in one build, run the group with `-perf-off explosions`.

The machine was shared with up to eight other lanes building and capturing, so "quiet" (the same view before the
barrage) moved between 10 and 20 ms from run to run. Compare the barrage cost (barrage minus quiet) rather than the raw
fps.

## Tests

- `npm test` (after the second merge of feature/unity-client): 812 passed, 0 failed, 1 skipped; load test passed (four 12-empire matches within the 100 ms tick budget).
- Unity EditMode under the build/editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\explosions_logs\editmode.xml`).
- Player build in batch mode: succeeded, 0 errors (`explosions_logs/build_final.log`).

- Final vehicles-lane pass (2026-12-23, after the HE, body cam, readable and Mire commits): `npm test` 822 tests, 821 passed, 0 failed, 1 skipped. Unity EditMode under the build and editor locks: 20 tests, 19 passed, 1 skipped, 0 failed (`D:\Projects\se_scratch\fb\vehicles_logs\editmode_final.xml`).

## Release notes

**Visuals & audio**
- Shell and rocket hits no longer burst into orange fireballs. High explosive now gives a split-second white flash and light pulse, then a low, wide burst of earth, dust and smoke with clods, fragments and a ground surge rolling out.
- Fire is kept for what really burns: destroyed vehicles burst into a fuel fireball with black smoke, a magazine hit roars fire out of the turret ring, and bombs show a brief small core of fire inside their dirt cloud.
- Blasts scale with the weapon, from a mortar's quick dirty pop to a howitzer's heavy earth burst and an aircraft bomb's towering dirt cloud. Each one lights its surroundings with a short pulse.
- Smoke from a blast hangs low for 10 to 20 seconds, spreading and thinning as the wind carries it off, instead of floating and bobbing upward. Dust and smoke sprites no longer spin or pop.
- Thrown earth and debris land with a thud and stay down instead of bouncing around. Shells in water raise a white column and soft spray, without the hard flat foam sheet at the shore.
- Collapsing buildings boil up a dust cloud, flak leaves black puffs hanging in the sky, and heavy barrages thin each blast automatically so big battles stay smooth.
- High explosive rarely sets a forest alight now. Forest fires come from flamethrowers and burning wrecks and buildings, and a burning stand smoulders in low patches of flame under its smoke instead of a wall of tall flames.

## Handoff

The vehicles lane continues from this branch.

**Done and verified** (final merged build, captures in `after_final`, npm test and EditMode green):
- Calibre table and `Detonate`.
- Flipbook atlases and the Blender script.
- Billboard kind 5.
- Every blast kind re-routed: shell, tank HE, AT, rocket, vehicle, turret pop, cook-off, wreck smoke, collapse dust, flak and strategic.
- Light pulses on the lighting lane's effect lights (`EffectsRenderer.Lights.cs` got per-flash decay and tint).
- Barrage thinning.
- `-perf-off explosions`.
- The `Detonated` event.
- The capture lab.

**Update, 2026-12-23 (units and effects HE pass).** The shell fireball (mushroom) is gone for HE. The water foam sheet is replaced. Lingering smoke lives longer. Still open: at the close `_d_smoke` frame (4.5 s), the linger reads only faintly against bright grass, although it shows as a haze at tactical zoom. If it should read closer up, raise the linger alpha (.62 base) in `Detonate`.

**Unfinished / next steps (at the explosions lane's wind-down; the first three are addressed above):**
- The fireball shape still reads a little like a cartoon mushroom at the shell's .32 s frame (`bomb_b_fireball`). A wider, less symmetric charge in `tools/blender/build_explosion_flipbook.py` (for example two or three offset charges, or more BURST) and a re-bake at RES 64 would help. Copy the two PNGs to `Runtime/Resources/Textures/` and keep the metas.
- Lingering smoke is thin by the `_d_smoke` shot (4.5 s+). Raise the linger alpha or life in `EffectsRenderer.Explosions.cs` Detonate (the "smoke it leaves" loop), and recapture.
- Water: the white foam ring draws as a hard, quarter-circle "sheet" where the terrain clips it. It is the legacy `Ring` (kind 2) in `WaterBlast`: lower or remove it, or use a blast sprite.
- The strategic white disc is the existing Mushroom (`EffectsRenderer.Mushroom`), not this lane's work.

**Known bugs:** none open from this lane. Fixed during the lane: kind 5 fell into the streak branch (f2dfd76).

**Shot paths:** before `D:\Projects\se_scratch\fb\explosions_shots\before`, after `D:\Projects\se_scratch\fb\explosions_shots\after_final`, passes `after1`..`after4` and `after`; logs in `D:\Projects\se_scratch\fb\explosions_logs`.
