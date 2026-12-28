# fb/polishfx — visual polish after 0.18.0

Branch `fb/polishfx` (from main 9eb12bf5). Every change has a `-perf-off` kill switch (`-perf-off polishfx` turns them all off);
the shader-side switches reach the GPU through `_SE_PolishOff` (Atmosphere: x mirelight, y foam, z wintertone, w flamecards).
Shots: `D:/Projects/se_scratch/fb/polishfx_shots/` (`<item>_before.png` / `<item>_after.png`, best pairs in `picks/`).

| # | item | status | switch | files |
|---|---|---|---|---|
| 1 | Mire: small white glowing discs on the tar | done | `mirelight` | SECommon.hlsl (soft FX-light core on Mire surfaces), MireCreature.shader, MireHeap.hlsl (hit flash) |
| 2 | Rubble: smooth cones and flat wall slabs at a breach | done | `rubble2` | tools/blender/build_town.py (`broken_heap`, RubbleMound2_A/B/C), Models/RubbleMound2_*.bytes, CityRenderer.cs, CityRenderer.Walls.cs (WallRubble, BreachSpill), WarzoneRenderer.Rubble.cs |
| 3 | Artillery flash over-lights the close scene for a frame | done | `artyflash` | EffectsRenderer.Shells.cs (HowitzerLaunch) |
| 4 | Shell trails inconsistent across zooms | done | `shelltrail2` | EffectsRenderer.Shells.cs (ShellTrail2), GameBootstrap.cs (eye and pixel angle) |
| 5 | Flame cards on collapsing buildings flat at ruin angles | done | `flamecards` | Billboard.shader (flipbook tongue roll, ragged foot, soft sides, size-scaled soft depth) |
| 6 | Flame jet longer than its reach when the target backs away | real (0.1–0.25 overshoot), fixed | `flamereach` | EffectsRenderer.Flames.cs (FlamerJet) |
| 7 | Spring afternoons hazy / overcast in clear weather | done | `springclear` | Atmosphere.cs (Season, clear-spring weight), GameBootstrap.cs (`-season`) |
| 8 | Winter units and siege ground pale under a bright sky | done | `wintertone` | Atmosphere.cs (winter grade), InstancedLit.shader (snow on models and units) |
| 9 | No shoreline foam | done | `foam` | WaterSurface.shader |
| 10 | Fern clumps inside a turret construction site | done | `siteferns` | ChunkMeshJob.cs, TerrainRenderer.cs, CityRenderer.DefenceSlots.cs |

Capture tooling: `-season summer|autumn|winter|spring` (visual only) and `-fb-weather <mode>` (Showcase.Weather for the run;
new `snowclear` mode: lying snow under a clear sky).

## Notes per item

1. FX lights (muzzle flashes, blasts) on the Mire used a 1/d² falloff with a .012 core, so each light hit the glossy tar as a
   small white disc. Mire surfaces now take a soft .25 core at half strength; the hit flash is a tighter, dimmer core with no
   broad glow.
2. New mound models: a faceted, jittered core under tumbled blocks, broken slab pieces and rebar; the concrete mound's floor
   slabs are snapped into tilted pieces. LOD0/1/2 ≈ 2.3–2.8k / 0.7–0.9k / 270–330 tris (old 1.7k / 0.5–0.7k / 160–210).
   Breach panels split into three or four narrower propped pieces; WallRubble's tilted slab per heap is two or three small
   pieces and its heap is taller; a wall piece's rubble apron (WarzoneRenderer) uses the broken-concrete field model
   instead of RubbleField_Wall's big panels. The first captures showed those, not the mounds, made the breach slabs.
3. The launch light was intensity 4 with a 2.3 reach, gone in a frame or two. It is now 1.8 (2.1 for the emplacement) with
   a 1.0 (1.2) reach, lifted slightly above the muzzle, fading over about a third of a second. The bore streak is a little
   shorter and thinner. Smoke ring, gas cloud, dust kick, shake and recoil are unchanged.
4. Trail width follows the screen: about two pixels wide at any zoom, clamped to the shell's size up close; the fuze glow
   and a thicker smoke thread only appear once the shell is far enough away to need them.
5. Tongues lean ±9° each their own way, fade over a ragged foot and soft sides, and blend into rubble over a depth range
   that grows with their size.
6. The jet was already clamped to the weapon's reach; the last ribbon segment's overlap stretch, fireball drift and the
   landing fire, smoke and splatter reached past it. All now stay inside the end.
7. Clear spring days (no cloud, fog, rain, Blight air or night): half the standing haze, 60% less valley mist, 55% less
   fair-weather cloud floor, fog 25% further out, a bluer horizon, +4 contrast and +5 saturation.
8. Winter (map season or lying snow): exposure −.22, contrast +6, saturation +6, haze −20%; snow on models a cooler
   white, units hold half as much.
9. The foam band's alpha was multiplied by the water body's coverage, which is near zero at the waterline. It now has its
   own coverage, a slightly wider band and a gentler threshold, at a subtle .55 strength (toned down after the first captures).
10. Woodland-floor grass patches (ferns) skipped the clearing check trees and shrubs used, and a turret going up in a
   base slot had no clearing at all once its site replaced the empty slot (only field sites had one). Every site
   being built now keeps a disc reaching its corners (CityRenderer.DefenceSlots.cs).

## Release notes

- The Mire's tar no longer shows small white glowing discs where muzzle flashes and blasts light it.
- Rubble heaps read as broken masonry, slabs and twisted rebar instead of smooth cones, and a breached wall's panels lie broken in pieces rather than as big flat slabs.
- Artillery launches no longer light up the whole close scene for a frame: the flash is smaller and fades smoothly, and the fireball and smoke keep their punch.
- Shell trails are consistent: a faint thread up close, a visible glow and smoke trail at tactical and operational zoom.
- Fires on burning and collapsing buildings no longer show flat card edges at low angles.
- A flamethrower's jet no longer looks longer than its reach when the target backs away.
- Clear spring afternoons are clear: less standing haze and low cloud, a bluer distance.
- Winter looks less washed out under a bright sky: a firmer grade, cooler snow, and units carry less snow.
- Coasts have a subtle line of foam at the waterline.
- Ferns no longer grow inside turret construction sites.
