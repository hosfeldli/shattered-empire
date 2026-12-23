# Lane: shoreline, graphics step 2 (lighting and colour grading)

Worktree `D:\Projects\se_scratch\fb\shoreline`, branch `fb/shoreline` (fast-forwarded to feature/unity-client 24490b6 first).
Plan: "Shattered Empires: fun and visuals plan", graphics queue step 2.

**Before:** the light was even and flat, with weak shadows. Units barely touched the ground, and fire lit nothing around it.

**Target:** a deliberate look per biome and time of day, a stronger sun and shadow, grounded units, and fire that lights its surroundings.

## Approach

1. **Light from effects without URP's per-object limit (`EffectsRenderer.Lights.cs`, `SECommon.hlsl` `SE_FxLights`).**
   - **What it replaces:** two small pools of URP point lights, 8 for flashes and 4 for fires.
   - **Why they failed:** under the forward renderer, an instanced batch (every tree, every hull) is one draw. URP gives that draw only its 4 "most important" per-object lights, so most flashes lit only the ground. A forest fire left the trunks round it as black silhouettes.
   - **Why not Forward+:**
     - `SE_Shade` has no `InputData` for the clustered light loop;
     - `HordeLit.shader` (the user's uncommitted file) would have lost its lights without an edit;
     - Forward+ changes the whole render path.
   - **What it does now:** every effect light is a CPU candidate.
     - Flashes are a pool of 48: blasts, muzzle flashes, rocket launches, flamer splashes.
     - Fires carry 14 heat lights on the burning hexes nearest the view, chosen by distance each tick so they don't hop, and flickering on two beats.
     - Each frame the strongest candidates are kept. The score is brightness × reach², discounted by distance from the view focus.
     - Up to 32 survive on High/Ultra effects and 16 on Medium. Low has none, as before.
     - They are handed to the shaders as two small global arrays.
   - **Shading:** `SE_Shade` sums them with URP's attenuation and a wrapped diffuse (.7·N·L + .3). That covers ground, trees, units, buildings, decals and the Mire, HordeLit included, without editing it.
   - **Extra uses:** the same function lights the smoke from below (`Billboard.shader`), the water beside a fire (`WaterSurface.shader`) and canopies (next item).
   - **Cost:** one uniform loop, skipped entirely when no light is live. No allocation.
   - **Removed:** the old `Light` components.
2. **Fire light, canopy tint and glowing ground (`EffectsRenderer.Wildfire.cs`, new `SE/GroundGlow`).**
   - **Heat lights:** sit among the crowns, .5 above the ground.
   - **Canopy tint:** in `InstancedLit`, vegetation adds the effect light again through the leaves (albedo × light × 1.4). Crowns near a fire or a blast take an orange tint.
   - **Glowing ground:** every burning hex near the view gets an additive ground-glow decal. It is one instanced quad with a procedural R8 texture: a soft radial falloff broken into ember patches.
     - The shader flickers it per hex, seeded by the instance yaw.
     - It fades in fog and over unexplored ground.
     - It is off beyond zoom 90, where the terrain's ember cracks carry the fire.
3. **Contact shadows (`UnitRenderer.ContactShadows.cs`).** A soft dark blob is drawn under every ground unit. It is one `SE/GroundDecal` batch with a black tint and a radial alpha texture.
   - **Vehicles:** an oval along the hull, sized from the footprint table `RingSizeOf`.
   - **Squads of simple figures:** a broad faint patch.
   - **Men in full detail, close up:** one small blob each, except a man down in a trench.
   - **Strength:** follows the biome and the weather (`Atmosphere`), and fades out by strategic zoom.
   - **Cost:** about one instance per unit, with no per-frame allocation. `-perf-off contact` turns it off.
4. **Lighting presets per biome and time of day (`Atmosphere.cs`).** Time of day is new: dawn, day (the default), dusk and night.
   - **The data:** sun height and azimuth, sun colour and tint amount, sun (moon) strength, ambient colour, horizon and fog colour, fog range, exposure, saturation, white balance, shadow strength, valley mist, sun-shaft strength, lit windows (`_SE_CityPower`), unit lift and the sky photograph (SkyDawn, SkyDusk, SkyNight).
   - **Combined with the biome:** each preset is combined with the biome's existing table, so each biome gets its own dawn, dusk and night.
     - The low sun keeps part of the biome's sun colour and height.
     - Ambient, horizon and white balance multiply or add.
   - **Weather:** overcast greys the low sun's tint and flattens the shadows, as by day.
   - **Where the time comes from:** `defs.MAP_STYLE.timeOfDay` when a map names one (the server does not send it yet), or the `-tod` launch option. The captures switch it live.
   - **Globals for later steps:**
     - `_SE_TimeOfDay`: x = index, y = night, z = low sun;
     - `_SE_SkyReflect`: the horizon colour the water reflects, which nothing set before. A dusk sea now turns amber.
5. **Stronger sun and shadow by day.**
   - Clear-weather sun 1.38 → 1.58.
   - Shadow strength .85 → .95.
   - Clear-weather ambient 12% darker.
   - Overcast still flattens all of it back to the old soft light.
6. **Colour grading.**
   - ACES tonemapping replaces Neutral. The grade is retuned for ACES's toe and shoulder: +.55 EV post exposure, contrast −8, saturation −4, shadow lift .015 → .04.
   - Each biome gets a lift/gamma/gain grade, eased toward neutral under cloud:
     - warm lift and gain for desert and autumn;
     - cool for boreal and highland;
     - a neutral, slightly cool lift for temperate.
   - These sit on top of the existing per-biome white balance and saturation. One Volume profile carries them: values are set per biome rather than swapping profiles.
   - **Units stay brighter than the land:** troop and vehicle materials are multiplied by `_SE_UnitLift` (1.16 by day, 1.32 at night) before their rim light.
   - `-grade exposure,contrast,saturation` overrides the ACES offsets for look reviews.
7. **SSAO tuned for the top-down camera.**
   - The radius is now about a vehicle's size: .14 + .004 × zoom, clamped to .14–.45. It was .0055 × zoom, clamped to .03–.45, so .03 at battle zoom was a few pixels of edge darkening.
   - Strength is moderate: .68 → .5 with zoom (was .95 → .6).
   - It is still half resolution on High, off beyond zoom 95, and STP-safe: depth-only, with no full-resolution-only pass.

8. **"The game can look grainy up close" (user report, via the coordinator).** Each candidate was checked:
   - **Render scale and upscaling:** render scale defaults to 1, `m_UpscalingFilter` is 0, and there is no STP or TAA (the camera uses SMAA). Not the cause.
   - **Film grain:** the `FilmGrain` override is at intensity 0, and nothing raises it. Not the cause.
   - **SSAO: the cause.**
     - **Settings:** `SE_Renderer.asset` runs URP SSAO with the blue-noise method, 4 samples, half resolution and the medium (Gaussian) blur. URP re-seeds the blue noise every frame, so the AO shade crawls over the ground and units as a fine, moving grain. The feature is only active below zoom 95, which is why it shows "up close".
     - **Measured:** two frames of the same still view (`<biome>_coast_units` / `_coast_units_next`), differenced. On the probe build the mean frame-to-frame luminance change is **1.91** with the old SSAO noise, **0.65** with the fix and **0.65** with SSAO off entirely. On a land-only crop (no water or men moving) it is **1.79** old, **0.12** fixed, **0.31** SSAO off; the final build measures **0.22** there. The final build's whole-frame figure is 1.12–1.16 across temperate, autumn and boreal, and its difference map (`shoreline_logs/crops/diff_final.png`) holds only the water's motion, the moving men and their shadow bands, with no grain over the ground. The amplified difference maps show the old SSAO's speckle over the whole close view: `shoreline_logs/crops/diff_pair.png`.
     - **Fix:** interleaved-gradient noise (a fixed screen pattern) with the high-quality bilateral blur, set at runtime with the SSAO tier (`Atmosphere.UpdateAmbientOcclusion`). The renderer asset is unchanged.
     - **Result:** the AO look stays, the frame-to-frame grain goes. Step 2's wider, vehicle-sized radius would otherwise have made the grain more visible.
   - **Ground photo detail: secondary.** The close grass and earth photo layers, and their normal maps (scale ×7 / ×3.2, hex-tiled), carry detail near the pixel scale. Under the stronger sun this reads as static salt-and-pepper. Those reads (and the micro grain) now sample one notch softer (gradients ×1.6, global `_SE_DetailSoft`). The detail stays; the pixel-level sparkle goes.
   - **Remaining, pre-existing:** the sun shadows of animated infantry at the telephoto distances are a few shadow-map texels per man. Their soft-filtered patch shows horizontal texel bands that shift as the men move; this is visible in the SSAO-off difference too. That is a shadow-resolution matter for a later step (a tighter near cascade, or infantry shadow LOD). The contact blobs now carry most of the grounding.
   - **Other candidates:** foliage alpha-to-coverage needs MSAA (off by default, so it is a plain alpha clip), the shroud dither and the water noise are all outside the close-view differences above.
   - **Bisect switches** (kept): `-perf-off ssao | aofix | detailsoft | fxlights | fireglow`.
9. **Fire glow hard edges.** The first builds showed hard-edged orange squares over a burning wood: the R8 ember texture did not bound the additive quads. Bisected with `-perf-off fireglow` and `-perf-off fxlights`. `SE/GroundGlow` now computes its round falloff in the shader, and the texture only breaks the glow into ember patches.
   - A second cause showed at night: long, straight-edged glow shapes. Each flat glow quad sat at its hex-centre height, so where the faceted terrain rose above that plane the depth test hid it, and the many overlapping glows were clipped along the same facet lines. The quad now sits on the highest ground under its footprint (five samples), and the shader pushes it .3 further toward the camera (depth only, so it lands in the same place on screen).

**What was not changed:**
- The URP pipeline and renderer assets. The SSAO feature was already in `SE_Renderer.asset` and is tuned at runtime. The light limit no longer matters, since effect lights bypass it.
- The shadow distance and cascades per preset. These stay the quality setting's; the telephoto follow in `Atmosphere` still applies.
- `Water.shader`, `HordeLit.shader` and the user's other dirty files.

## Files

- **New:**
  - `unity/Assets/ShatteredEmpires/Runtime/Effects/EffectsRenderer.Lights.cs`
  - `unity/Assets/ShatteredEmpires/Runtime/Military/UnitRenderer.ContactShadows.cs`
  - `unity/Assets/ShatteredEmpires/Runtime/Resources/Shaders/GroundGlow.shader`
- **Changed:**
  - `Effects/Atmosphere.cs`, `EffectsRenderer.cs`, `EffectsRenderer.Combat.cs` (the old pool removed), `EffectsRenderer.Wildfire.cs`
  - `Military/UnitRenderer.cs`, `UnitRenderer.Readability.cs`
  - `Core/PerfFlags.cs` (`contact`, `fxlights`, `fireglow`, `ssao`, `aofix`, `detailsoft`)
  - `App/GameBootstrap.cs` (time of day), `App/GameBootstrap.FeedbackShots.cs` (time-of-day shots)
  - shaders `SECommon.hlsl`, `InstancedLit.shader`, `Billboard.shader`, `WaterSurface.shader`
  - `tools/fb-shots.mjs` (`--tod`, `--extra`)
  - `Terrain.shader` (`_SE_DetailSoft` for the close photo layers)

## Captures

All at 1920×1080, `-quality high`, seed 3, `--scenario=ref` plus `--only=wildfire`. Folders are under `D:\Projects\se_scratch\fb\`.
- **Before:** `lighting_shots/before`, from a player built at 24490b6 (`player_lighting_before`).
- **After:** `lighting_shots/after` (ref for temperate, autumn and boreal, with the new dawn, dusk and night views per biome) and `lighting_shots/after_fire2` (the wildfire set from the build with the glow-clipping fix). The arid biome was left out because the cleanup lane is removing it.
- **Post-merge check:** `lighting_shots/merge`, after merging `feature/unity-client` (Blight atmosphere d64c429, desert retired): wildfire plus the temperate ref. The land-crop grain metric is 0.11; contact sheet `shoreline_logs/crops/merge_check.png`. In `Atmosphere.cs` the time-of-day presets and the Blight night-wave and gloom terms now combine (sun, ambient, fog, grading and shafts).
- **Grain bisect:** `lighting_shots/grain/{fixed, off_ssao, off_aofix, off_detailsoft, off_aofix_detailsoft, fire_off_fireglow, fire_off_fxlights}`.
- **Side-by-sides and diff maps:** `shoreline_logs/crops`, including:
  - `cmp_last_temperate_coast_units.png`: shadow contrast and contact-grounded squads and tank;
  - `cmp_final_*.png`;
  - `diff_pair.png` (old SSAO grain) and `diff_final.png`;
  - `night_glow_cmp.png` (the glow clipping, before its fix).
- **Best pairs:**
  - `before|after/temperate_coast_units.png`: grounding and shade;
  - `before/wildfire_close_0.png` against `after_fire2/wildfire_close_0.png`: lit trunks, orange canopies and glowing ground;
  - `after_fire2/wildfire_battle_night.png`;
  - `after/<biome>_tactical_{dawn,dusk,night}.png`.

## Performance

The before and after players were run back to back, two rounds each, in the fb-shots perf views. Conditions: several other lanes' Unity builds were running on the machine, and the frame rate is mostly held at the ~144 fps display cap, which hides GPU headroom. No effect lights are live in the ref views.

| view | before (round 1 / 2) | after (round 1 / 2) |
|---|---|---|
| temperate tactical | 119.9 / 144.0 fps | 143.8 / 141.6 fps |
| temperate operational | 78.8 / 122.6 fps | 122.0 / 119.7 fps |
| terrain rebuild | ~235–278 ms | ~235–278 ms |

Boreal matched temperate. The differences are within noise under this load; an earlier single BEFORE run under heavier load gave 58–94 fps.

Cost by design:
- Effect lights are one loop of at most 32 (16 on Medium, 0 on Low) in `SE_Shade`, and skipped when the count is 0.
- Contact shadows are one instanced draw.
- The fire glow is one instanced draw of at most 160 quads, only within zoom 90.
- SSAO's high blur is a bilateral pass at half resolution.

## Tests

Run after development was finished:
- **Unity EditMode** (batch, under the editor lock): 13 cases, 12 passed, 0 failed, 1 skipped (ignored).
- **`npm test`** after the merge (the server is untouched): 779 tests, 778 passed, 0 failed, 1 skipped. An earlier run during several concurrent Unity builds timed out in some files; those files pass on their own and in this run.
- **Unity EditMode after the merge:** not run. It waited about 90 minutes for BUILD_LOCK behind other lanes and was cancelled. The merged tree compiles: the post-merge player build succeeded, and its captures are in `lighting_shots/merge`.

## Release notes

- Sharper daylight: a stronger sun, darker shade and filmic ACES colour grading give every biome its own look (warm autumn woods, cool boreal and highland air), with units kept a touch brighter than the ground.
- Units now sit on the ground: every vehicle and squad casts a soft contact shadow, and ambient occlusion is tuned to vehicle size, so tanks and soldiers no longer look like they float over the map.
- Explosions, muzzle flashes and fires now light everything around them (trees, units, buildings, smoke and water), with up to 32 effect lights chosen by size and distance from the camera.
- Forest fires glow: burning ground shines through the ash, the trunks and canopies round a fire catch its orange light, and smoke above a blaze is lit from below.
- Fixed a fine grain that crawled over the ground and units up close: ambient occlusion now uses a stable noise pattern with a high-quality blur, and close-up ground textures no longer sparkle at the pixel level.
- New time-of-day lighting presets (dawn, day, dusk and night) for every biome, each with its own sun, sky, fog and grading; maps and the -tod launch option can choose one. Lit windows glow at dusk and night.
