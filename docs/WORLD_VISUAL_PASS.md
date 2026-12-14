# Clean world presentation pass

- **Type:** Historical implementation report
- **Scope:** Only the build, ruleset and captures recorded below; not current acceptance.

Use [Current status](UNITY_PROGRESS.md) and the [documentation index](README.md) for later work.

Status: visually incomplete until the new Unity captures are reviewed. No art or performance approval is implied.

The pass replaces the noisy ground treatment with a photographic grass, compacted earth, limestone and aggregate atlas. Biome colours use a restrained temperate palette; slow material variation replaces high-contrast blotches and repeating cliff stripes. Material colour is converted to linear reflectance once, and neutral daylight, stronger ambient fill and restrained grading retain readable shadows.

Water triangles are clipped against the shared terrain surface before upload. This avoids relying on a depth prepass to include procedural terrain. Banks have a locally smoothed profile, bounded deterministic relief and finer geometry; water is clipped against the matching subdivisions. Dry land cannot receive the old foam overlay. Continuous Hermite channel curves share their end tangents and width, and insignificant headwater threads no longer appear as bright blue lines. Sources taper instead of ending in a rectangle, with wet earthen margins grounded along the channel. Channels stop where standing water covers them. Lake beds derive from immutable source geometry on every update, avoiding cumulative lowering during exploration and reconnects. Discovery refreshes previously rendered banks when a connected basin's common level changes. Distant ocean continues beyond the playable perimeter so strategic zoom does not expose the sea mesh's cut edge.

Roads, shoulders and sidewalks are continuous terrain-following ribbons cached with their city render cell. Two-ended streets share a continuous tangent. Streets route around occupied historical parcels; their frontage does not move when reconstruction begins. Minor construction access becomes an understated gravel lane; paved through routes remain continuous. Entrance paths start at the actual facility doorway. Material and width stay consistent across cell boundaries. Bridge decks derive from the water surface rather than the highest adjacent land sample; piers and parapets occur over the crossing. Damaged road spans remain visibly interrupted. Traffic uses the same curves and height function.

Ruins use supported concrete cores, partial masonry, roofless shells and collapsed floor slabs contained within the former building footprint. Random sideways intact skyscrapers and scattered decorative towers are removed from action maps. Discovered sites expose their historical parcel geometry without exposing enemy building occupancy. Their surviving foundations remain at stable positions as the site is captured and rebuilt.

The starting Barracks and Supply Center have new asymmetric architectural recipes, recognisable entrances, restrained faction markings, loading areas and roof details. Individual building foundations reach the actual terrain. Yard surfaces follow the ground instead of floating at the building's floor height. Glazing and trim share the main building datum. Duplicate infill over historical ruins, bright rectangular civic lawns and repeated formal plazas are removed from action bases. Small landscaping uses branched tree geometry. Selection stays clear while unselected close-range ownership rings no longer overwhelm the models. Operational headquarters do not show an irrelevant capture boundary.

Battlefield decoration follows material history: forest damage can leave short snapped trunks, and developed land can leave masonry fragments. Impacts on open grass no longer invent tall tree spikes or decorative barbed-wire defenses. Authoritative trenches, defenses, craters and typed wrecks retain their own presentation.

## Generated material asset

- Source/output: `unity/Assets/ShatteredEmpires/Runtime/Resources/Textures/TerrainAtlas.png`.
- Generated using the built-in imagegen tool, without an external asset library.
- Texture import uses sRGB albedo, mipmaps, trilinear filtering and anisotropic sampling. The shader samples each atlas region independently with explicit gradients and an edge inset.
- The atlas stores albedo. Shader surface gradients provide restrained relief; it is not a scanned PBR material set.

Final generation prompt:

> Use case: photorealistic-natural. Asset type: production terrain ALBEDO material atlas for a grounded modern military RTS Unity landscape. Create one square high resolution texture atlas with precisely four equally sized square quadrants, edge to edge with no gaps or labels. TOP LEFT: closely cropped natural temperate short meadow grass, muted sage and olive blades with a little dry thatch, dense fine consistent coverage, not overgrown. TOP RIGHT: dry compacted brown gray earth and fine grit, no large stones. BOTTOM LEFT: weathered gray limestone rock surface with fine irregular mineral grain, restrained broad natural fissures, no banding. BOTTOM RIGHT: fine gray gravel and aged concrete aggregate suitable for courtyards. True orthographic top down flat material photography, even diffuse neutral illumination. Each quadrant is a separately seamless repeating square material, independently tileable on all four edges. All details at realistic small surface scale. Desaturated natural midtones, consistent uniform brightness, no dramatic lighting, no shadows, no perspective, no objects, no plants above the ground, no puddles, no white edges, no text, no vignette, no painted or illustrative appearance. Fine authentic photographic detail without large conspicuous spots or obvious repeated shapes.

## Verification

Major graphics development preceded review. The first capture round exposed excessive exposure and an unreliable procedural-depth shoreline; subsequent captures guided the explicit ambient lighting, geometry clipping, parcel routing and ruin revisions. After the user's instruction to perform only visual testing, work is restricted to building and inspecting the actual Unity scenes. No further functional, AI soak or load tests are scheduled in this pass.

Camera coverage includes the complete base, close headquarters architecture, ruins at two scales, a lake bank, a river crossing, infantry, armor, a battle and strategic view. The captures are from the actual runtime world at 1920×1080, High quality; they are scene-only and do not include the screen-space HUD.

Pending visual concerns: distant vegetation still uses simplified representations; roads can reveal the coarse authoritative network over long distances; bespoke authored building assets and animation clips remain unfinished. These changes improve the procedural library but do not constitute human art approval. Performance, balance, platform acceptance and extended-session testing are not performed in this visual-only iteration.

## Architecture material asset

Source/output: `unity/Assets/ShatteredEmpires/Runtime/Resources/Textures/ArchitectureAtlas.png`, generated using the built-in imagegen tool. Concrete, masonry, painted roof metal and asphalt use photographic albedo variation and surface-gradient relief with consistent physical sampling. Existing palette, faction markings, material roughness and model silhouettes remain responsible for identity.

Final generation prompt:

> Use case: photorealistic-natural. Asset type: seamless ALBEDO material atlas for a realistic modern military RTS in Unity. Create a square atlas divided into exactly four equal squares, no gutters, no labels, no borders. TOP LEFT: aged structural gray concrete wall, fine pores and subtle fine aggregate, very restrained light weathering, no large cracks or stains. TOP RIGHT: brown gray fired masonry brick wall, tightly staggered rectangular bricks with thin gray mortar joints, consistent dimensions and restrained natural color variation, believable modern industrial building. BOTTOM LEFT: faded slate gray galvanized standing seam metal roofing, narrow straight vertical seams with subtle fine material grain, matte metallic finish, no dramatic rust. BOTTOM RIGHT: medium dark weathered gray asphalt with fine aggregate, no paint or road markings, no large cracks. All four are flat orthographic front-on surface photography, each individual square seamless and tileable horizontally and vertically, uniform neutral diffuse lighting, flat albedo without baked shadows or reflections, fine realistic high resolution detail, carefully restrained contrast, no objects, no perspective, no text, no embellishments, no cinematic grading, no high contrast spots or large conspicuous features, no illustration or stylization.

## Fog of war and the cloud bank

### 0.8.1: Halo Wars fog (fog agent, 2026-12-13): the bank below is retired

User request: "Remove total fog of war and just leave the map greyed out with the most recent map available under the unknown area, like Halo Wars."
- **Server** (`server/sim/fogBase.js`, new): at the end of the ActionGame constructor the match-start map is captured once: per hex the geo bytes (ruin, drought, ash and live lava bits cleared), the tile records of road hexes (no owner), the developed-district bits, and a neutral "memory" record per site with its historical parcels (an intact town). An action match's first sync (`geoMessage` full, `viewerSnapshot` full, `urban`) now carries every never-explored hex from that capture; explored hexes come as before (last seen). Afterwards everything is re-sent only in sight, as before, so nothing that changes out of sight leaks. A never-seen site's snapshot entry is the shared start record (`actionGame.viewerSnapshot`). Units, live buildings, remembered buildings (`seenB`), ruins (`ruinIntel`), sites (`siteIntel`) and battlefield memory are unchanged. Vision, `civ.explored` and every order or placement check on explored ground are unchanged. The legacy ruleset keeps the explored-only sync (`fogBase` is declared only on ActionGame, GAME_LATE). A restored save captures lazily from the restored world. Join cost: about 135 KB of geo JSON (was a few KB at a fogged start), about 4 KB of road tile records, and 22 site records. Tests: `test/fog-base-2026-12-13.test.js`.
- **Client:** `WorldModel.Seen` (new packed bits, OR of every visibility update) tells seen-before from never-seen ground. `FogField`: R visible, G seen, B only for the optional bank (`BankHeights`). The per-update full-map blur is gone: one N loop per visibility change. `SE_ApplyFog` greys everything out of sight: about 80 % desaturated, a cool slate tint, and 45 % (seen before) or 34 % (never seen) of the lit brightness. The vision edge has a soft rim (smoothstep .2 to .8 through the noise warp) and a faint seam (12 %). `Shroud.UnexploredBank` is false, so the volumetric bank no longer draws. The pass, with its half-resolution path, still draws the low cumulus for a low perspective camera, and is skipped (with its depth copy) for the orthographic or telephoto match camera. Minimap: the same grade baked at 2 Hz; nothing is black any more.
- Not changed: wreck scorch and track decals (`GroundDecal`) still fade outside sight; the wreck models stay.


Status: written without an editor or player run; needs captures in both before it counts as done.

- **What is covered:** Only never-explored ground gets volumetric cloud. Explored hexes that border unknown ground are covered too, so the cut edge of known terrain never shows. Explored ground that is out of sight gets no cloud: world shaders desaturate and darken it (`SE_ApplyFog`), as before. The old thin mist over explored-but-unseen land is gone.
- **Data:** `FogField` packs one RGBA32 texel per hex:
  - R: visible.
  - G: explored. Interior hexes are 255, explored hexes on the boundary are 120, and unknown hexes are 0.
  - B: the ground height the bank must bury, smoothed over six passes so the crown rolls instead of stepping in hexagons.
  - R is rewritten whenever visibility changes. G and B, the expensive part, are rebuilt only when known ground grows, plus every 24th visibility update to pick up height changes.
- **Rendering:** `SE/Shroud` is one full-screen triangle drawn by `Shroud.cs` in the transparent queue, with premultiplied blending. It ray-marches a slab from y −0.4 to 6.5:
  - Coverage is `1 − smoothstep(.55, .85, G)`, read through a noise warp so no hexagon outlines show. Everything outside a bounded map counts as unexplored, so the world edge is never visible.
  - Density is shaped by a rolling crown 0.6 units above the burial height plus 3D billow noise drifting on the wind. Light runs from a shadowed belly to sunlit crowns, tinted by the haze colour.
  - Crown detail flattens with distance, so grazing views read as a calm sea rather than streaks.
  - Under the bank, a floor fill makes unexplored ground opaque, so no gaps show.
- **Rays:** Each frame, and again in `beginCameraRendering`, `Shroud.cs` passes the world-space ray origin and direction at the four screen corners, using `Camera.ViewportToWorldPoint`. The shader interpolates them across the screen. Scene distance is linear eye depth multiplied by the ray length.
  - This is exact for the perspective camera and for the orthographic action-RTS camera, and does not depend on reversed-Z or on projection flips.
  - The earlier near-plane reconstruction gave orthographic cameras sideways rays. Only rays near the screen centre pointed forward, which produced the "cloud bubble" at the focus.
- **Sky cumulus:** This optional layer sits 13–21 units up. It is drawn only for a low perspective camera (it fades out above 11 units), only in the top part of the image, and only for rays climbing toward the horizon. It is off for the orthographic camera.
- **Cost:** The step count follows the slab crossing length (6–44 steps). Steps well inside explored ground, or above the highest crown possible there, cost one texture fetch and no noise. The march stops once the bank is opaque. The pass is skipped, along with its depth copy, when there is nothing to draw. A follow-up option if the pass is still GPU-heavy: render it at half resolution with a bilateral upsample (this needs a renderer feature).
- **Build:** The shader loads through `Resources.Load` and has no keywords. It needs the URP depth copy after opaques (`SE_Renderer` `m_CopyDepthMode: 0`), and `Atmosphere` requests depth while the pass is active. Graphics settings now use custom fog stripping that keeps the linear fog variants. With automatic stripping, the build dropped `FOG_LINEAR` everywhere, because `Main.unity` has fog off, so the player rendered without distance fog.


## Troops, destruction and aircraft pass (military renderer)

**Soldiers as individuals** (`Military/UnitRenderer.cs`, `AddSquad`/`AddRigged`). Every behaviour is seeded by unit id and figure index and uses preallocated per-slot arrays (no per-frame allocation).
- **Calm idle:** the old head-scan yaw swings (+-0.45 rad) and the random "watch a sector" rifle raising are gone. At ease a man only drifts +-0.07 rad slowly; the baked idle clip's head yaw was cut from 0.32 to 0.07 rad.
- **Engaged:** about a third of the men (deterministic) kneel to fire instead of standing.
- **Under fire** (`NoteShot` now also records the last shot *at* each unit and who fired it): the squad halts, then each man in turn (his own reaction trait) dashes, crouch-running, to cover and kneels facing the shooter. Cover is the far side of a friendly armoured vehicle within 0.45 units if one stands still nearby (men spread along the hull away from the threat; matches the server's 0.5-hex cover rule), otherwise the lowest of four spots ~1.6 m around his place (shell holes and ditches win), chosen once when the squad reacts.
- **Trenches:** men drop into the cut one after another with a short hop (`hop` clip plus a small arc), and climb out the same way.
- **Mortar teams:** set up when they halt and fire, or from the server flags (512 deployed, 1024 setting up; `UnitRenderer.DeployedFlag/SettingUpFlag`). The crew moves to stations round the tube (loader, gunner, ammunition bearer, kneeling flankers). The tube is laid on the ground, raised onto baseplate and bipod over ~3 s, and kicks down on each round. When packed, the tube rides on the loader's back. Field-gun crews kneel and work the breech.
- **New baked clips** (`tools/blender/build_soldiers.py`, rebaked, 310 frames): `kneel` 203-242, `hop` 244-259, `deploy` 261-308. `SoldierRig.Has()` falls back for an old bake. The leg IK pole angle was corrected (-90 to +90 degrees): the old setting bent knees slightly backward in walk and run, and fully backward when kneeling. Verified by solving the rig headless.

**Destruction** (`Effects/EffectsRenderer.Destruction.cs`, all fixed pools: 96 timed stages, 48 long-lived emitters, a 2400-piece rubble ring buffer, plus the shared 16k particle budget).
- `fx.BuildingCollapse(point, footprintRadius)`: dust wave out from the base, then 3-7 collapse stages that drop masonry and timber on ballistic arcs. Debris particles now land on the ground, bounce and rest. A persistent rubble spill, a scorch mark, 1-3 fires dying down over 20-45 s and a smoke column (60-100 s). **Wire to the server's `demolish` event and to destroyed `bhit` (GameBootstrap, not yet wired).**
- `fx.VehicleDestroyed(point, yaw, sizeClass)`: catastrophic blast, hull pieces and the turret thrown, a scorched patch with fragments, a burning wreck pouring oily smoke, and 1-3 timed cook-offs. **Wire to vehicle `kill` events in place of the plain `Explosion(p, .9)`.**
- `fx.SecondaryExplosion`, `fx.Scorch`. The existing small wreck fires (`Fire(p, <.2)`) also cook off now and then.
- **Craters** (`Terrain/ChunkMeshJob.cs`, `CraterRelief`): render relief on top of the shared `DamageHeight` bowl. A jagged two-octave floor, a raised lip broken into lobes and gaps, and noise-placed clod bumps beyond it. The floor is scorched black and the thrown subsoil is paler. Normals follow the relief, and crater hexes are tessellated 4x4 per sector triangle (1728 vertices) instead of 3x3. The relief is a few decimetres at most, so actors still stand true. `WarzoneRenderer` adds half-buried clods and turf lumps around every crater lip, placed on the drawn surface.
- **Wrecks** (`Battlefields/WarzoneRenderer.cs`): sized per vehicle type (no more 0.38 aircraft or tank-sized buggies). Pitch and roll follow the terrain under the hull, they are bedded at the mean footprint height, burnt colours replace the near-white tint, and each has a scorched patch and tumbled fragments around it.

**Aircraft** (`FlySnapshot`): with continuous server motion, aircraft dead-reckon along the server velocity and bleed their error toward the interpolated track. This removes the kinks at every snapshot and the freeze-then-jump when playback reaches the newest one. Heading follows the smoothed velocity at a turn-rate limit, bank is the coordinated-turn angle for speed and turn rate, and altitude is eased. Path-driven aircraft (`Fly`) measure the server's speed and chase at least that fast (turn rate, lead and the snap distance scale with it), so faster planes no longer lag or teleport.
## Visual fidelity pass (0.8.0)

Status: written from the code without an editor or player run (the user's rule: development first). Needs the capture pass before it counts as done. No new server data: everything is derived from what the client already draws.

| Change | Where | Cost | Tier |
|---|---|---|---|
| SSAO renderer feature, *After Opaque*, depth source (no depth-normals prepass), blue noise, Gaussian blur. Radius follows the zoom (`Distance × .0055`, .03–.45), falloff follows the telephoto eye; off beyond zoom 95 (half-precision depth cannot resolve it there, and it saves the pass). Settings are internal to URP, so `Atmosphere` reaches them once by reflection and writes only on a zoom bucket change. | `Settings/SE_Renderer.asset`, `Effects/Atmosphere.cs` | One depth copy (shared with the shroud and soft particles) plus a screen pass; independent of unit and building count. | Off on Low/Medium; half res, 4 samples on High; full res, 8 samples on Ultra (`GameSettings.AmbientOcclusion`). |
| Per-pixel additional lights enabled (limit 4 per object): the four pooled impact lights now light terrain, units and buildings. | `Settings/SE_URP.asset` | A 4-iteration light loop only while a flash is live (0.12 s); no point-light shadows. | Lights are only spawned at Effects ≥ 70 % (Medium and up). |
| Energy-normalised Blinn-Phong sun highlight with Schlick Fresnel and a sky reflection at grazing angles; a cool sky rim on troop and vehicle materials (surfaces 6 and 8) fading out below zoom 6. | `SECommon.hlsl` (`SE_Specular`, `SE_UnitRim`), `InstancedLit.shader` (fragment only) | ALU only. | All. |
| Aerial perspective: fog and haze glow warm toward the sun (`SE_SunScatter`, `SE_MixFog`), matching the sky shader's sun glow; particles use the same fog. | `SECommon.hlsl`, `Billboard.shader` | ALU only. | All. |
| Film grade: split toning (cool shadows, warm highlights), a slight lift in the deepest shadows; bloom .065 → .1 with wider scatter; vignette .15 close to .05 at strategic zoom. | `Atmosphere.cs` | Baked into the grading LUT; bloom unchanged in passes. | Post-processing on. |
| Gaussian depth of field (half resolution, far blur only) fading in below zoom 7, full in the low battlefield view. | `Atmosphere.cs` | One half-res blur, only while zoomed in that close. | High/Ultra (`GameSettings.DepthOfField`, needs post-processing). |
| Tracer and rain streaks never thinner than ~1.5 px; opacity scales down instead (no shimmer). | `Billboard.shader` | Vertex ALU. | All. |
| Heavy-gun muzzle fireball (one additive particle, 60 ms). | `EffectsRenderer.cs` | One pooled particle per heavy shot. | Scales with the Effects setting like all particles. |
| Camera: zoom tilt (52° at strategic → 45° by zoom 5, then the existing low battlefield view); rotational shake on noise tracks; blasts shake by proximity to the view focus (`EffectsRenderer.ShakeAt`) instead of everywhere at once. | `Camera/RtsCamera.cs`, `Effects/EffectsRenderer*.cs` | None. | All; Reduced motion / Screen shake still zero it. |
| The High shadow setting also selects the sun's High soft-shadow filter (per-light quality). | `Atmosphere.ApplyQuality` | Wider PCF kernel on the sun shadow lookups. | Shadows: High (Ultra preset). |

## World agent: catalog, grades and rounds (started 2026-12-12)

Status: written without an editor or player run (development first; the lead runs the one compile, test and capture pass). Grades are against the AAA RTS bar (A = shippable AAA, B = good, C = serviceable, D = placeholder or broken). Each workstream fills its own subsection below; costs name the tier that pays them (Low / Medium / High / Ultra presets, `GameSettings.EffectsQuality`, `BattleDetail`, `WeatherIntensity`, `PostProcessing`, `AmbientOcclusion`, `DepthOfField`, `CloudDeck`).

### Shared contracts between workstreams
- `_SE_Wind` (existing global float4, set by `Atmosphere`): xy = wind vector in Unity world x/z (includes storm-system wind), z = strength (its length), w = gust 0..1 (new: slow eased noise; weather workstream sets it). Consumed by vegetation sway (InstancedLit), water, particles (Billboard), precipitation, fog banks and cloud drift. `_SE_Rain` and `_SE_Wetness` (camera-local floats) stay.
- `SE_WeatherAt(xz)` (SECommon): r cloud, g rain, b storm, a wetness (unchanged). `SE_WeatherAt2(xz)` (new, SECommon): r fog, g cold (precipitation falls as snow above .5), b lying snow cover, a unused. Server snapshot fields `snow` (cold) and `snowc` (cover) are one byte per cell; `WeatherState.Snow/SnowCover`; `WeatherField.Channel.Fog/Snow/SnowCover`; `WeatherField.Current`.
- `_SE_FogBank` (Atmosphere): x fog ceiling (world y, eased ground height at the view), y layer thickness, z strength. `Atmosphere.Cold/SnowCover/Gust` are public eased values at the view.
- `_SE_Wetness` is declared in SECommon (removed from Terrain.shader).
- `SEWeatherSurface.hlsl` (new include, pulled in by SECommon): `SE_SurfaceWeather(...)` darkens and glosses wet surfaces, pools puddles in hollows, whitens snow-covered up-facing surfaces and ripples puddles under rain. Terrain, InstancedLit, HordeLit and Water call it.
- `EffectsRenderer.Emit(...)` keeps its signature; the particle core may change how particles are simulated and drawn behind it.

### Catalog and changes: weather, clouds, sky, lighting and post
Catalog (grade): server weather.js cells with cyclones and scheduled storm systems (B+: deterministic, cheap, 5 s steps; now allocation-free per step); WeatherField two-snapshot advection (A-); StormClouds cell masses, rain curtains and strikes (B); StormSky deck for storm systems (B); Sky.shader and photographed skies (B); Atmosphere light, fog, grading, bloom, SSAO, DoF, shadows (B+). Missing before this round: fog and snow never reached the GPU, no gusts, the wind and lightning snapped.

| Change | Files | Cost | Tier |
|---|---|---|---|
| Snow as bytes (cold, plus lying snow cover that builds under snowfall and melts); per-step scratch arrays instead of 7 allocations every 5 s | weather.js, WorldRecords.cs | -3 bytes per cell per snapshot | server |
| Second weather texture pair (fog, cold, snow cover) with the same advection; `SE_WeatherAt2` | WeatherField.cs, SECommon.hlsl | 2 tiny textures, uploaded per snapshot | all |
| Ground fog banks: fog pools under a ceiling that follows the ground at the view, broken into drifting lobes, thinner at strategic zoom | SECommon `SE_FogBank`, Atmosphere | 2 fetches + 2 noise per pixel, only where fog > 0 | all; scales with Weather intensity |
| Lightning as a leader plus 2-4 return strokes with per-strike timing | SECommon `SE_StrikeLight` | ALU | all |
| Eased wind direction and gusts (`_SE_Wind.w`) | Atmosphere | none | all |
| Sun shafts (round 3): single scattering in the low haze, marched along each pixel ray (12 jittered steps up to a reach of 9× the zoom, 18–90 units) through the main-light shadow map and the drifting cloud shadows, height-thinned haze and a forward HG phase; additive full-screen triangle before transparents. Skipped for steep cameras (forward.y < -.72, i.e. the action camera) and below 2° sun; strength .28 × clear-sky share × Dim | SunShafts.cs, SunShafts.shader, Atmosphere (`shaftsAllowed` from the preset in ApplyQuality) | 12 hard shadow taps + 12 cloud-noise evaluations per pixel, low views only | Ultra only (needs the depth copy SSAO keeps) |
| Cloud lighting (round 3): the cloud deck gets a silver lining (a sharp forward-scatter lobe on thin edges when looking toward the sun, damped in storms) and powder darkening of thin sunlit fringes seen with the sun behind; the low cumulus in the shroud march gets a two-lobe Henyey-Greenstein phase (capped at 3×) | StormSky.shader frag, Shroud.shader `Clouds` | ALU only | all (deck: Cloud deck setting) |

### Catalog and changes: precipitation and surface weather
Catalog (grade): CPU rain streaks and rings from the shared pool, up to 40 particles a frame, only at the camera's own rain (C); wetness was a flat 18 % darkening and a weak sheen on terrain only (C-); vegetation sway with a per-tree gust (B-).

| Change | Files | Cost | Tier |
|---|---|---|---|
| GPU precipitation: up to 24k hashed drops in a world-anchored box around the view, falling only under regional rain cells, wind-slanted, at least 1.4 px wide, snowflakes where cold, lit by storm shade and lightning; the pool keeps only splash rings close in | Precipitation.cs, Precipitation.shader, Atmosphere, EffectsRenderer.Rain | one procedural draw, no buffers or uploads | drop count × Effects quality; Weather intensity |
| Surface weather: wet darkening and gloss by porosity, puddles in level hollows with rain rings, lying snow on up-facing surfaces; puddles mirror the sky | SEWeatherSurface.hlsl, Terrain.shader, InstancedLit.shader | about 2 fetches + 4 noise per pixel; models only where regional weather is live | all |
| Gust fronts rolling downwind through vegetation | InstancedLit.shader | vertex ALU | all |

### Catalog and changes: particle core
Catalog (grade) before round 3: a 16k CPU particle pool simulated per particle per frame, the whole live set re-uploaded every frame into triple-buffered structured buffers (C: the CPU loop and the upload scaled with every particle alive); lit puffs with wrapped diffuse and forward scatter (B); no overdraw control (D: a smoke column filled the screen when zoomed into it).

| Change | Files | Cost | Tier |
|---|---|---|---|
| GPU particle rings: each particle is written once at birth into a persistent ring (alpha 12,288, additive 4,096 = the old 16k budget); only the slots written since the last frame are uploaded (one range, two on wrap); the tail retires finished particles; one instanced draw per ring covers the live window, dead slots degenerate | EffectsRenderer.cs (`ParticleRing`, `EmitCore`, `EmitDebris`), Billboard.shader | CPU: no per-particle work; upload: 128 B per newborn particle; GPU: closed-form motion per vertex | all |
| Closed-form motion in the vertex shader: exact drag with constant acceleration, fading buoyancy and wind shear for smoke (`_SE_FxWind`), analytic eddies, puff growth `1.7t - .7t²/T`, spin, colour and fade; debris solves its landing time, makes one skidding bounce and rests on its floor; wrap to the nearest image with `_SE_FxWrap` | Billboard.shader `SE_DragMotion`, `SE_ParticleState` | vertex ALU | all |
| Overdraw limits: a smoke puff may cover at most 16 % (Low effects) to 50 % (Ultra) of the screen height, and fades as the perspective camera moves into it | Billboard.shader vert, `_SE_FxLimits.x` | saves fill | by Effects quality |
| Lit smoke: self-shadowing from the billow density one step toward the sun, so plumes read as rounded volumes with a sunlit flank | Billboard.shader frag, `_SE_FxLimits.y` | one extra fbm per smoke pixel | Effects quality ≥ 0.9 (High, Ultra) |
| Mushroom condensation collar emitted once and carried outward by the GPU (was 72 blobs rewritten every frame) | EffectsRenderer.Mushroom.cs | 72 particles once | all |

Notes: `Emit`'s signature is unchanged; `EmitDebris` passes floor and bounce through `EmitCore`. `Live` is now the rings' live windows (an upper bound), `Skipped` counts particles that made an older one give way. The particle clock rebases every 8,192 s (one full ring re-upload). Wind changes now swing existing smoke a little (the shader reads the current wind), which reads as natural.

### Catalog and changes: combat effects and battle feel
Catalog (grade):
- Muzzle flashes: a directional streak, plus a fireball and a smoke puff on heavy guns (B).
- Tracers: hot streaks at 9 or 14 u/s (B-).
- Explosions: a layered fireball, embers, smoke, clods, a column and dust skirt, a ground shock and distortion (B+).
- Weapon-specific effects: tank gun, tank HE ring sized to the blast radius, artillery, ATGM backblast, flak and airburst, missiles, gun runs, marksman (B).
- Body-armour save (B).
- Overall: no battle-scale build-up, no armour-result language, and far blasts cost as much as near ones (C).

| Change | Files | Cost | Tier |
|---|---|---|---|
| Armour results: ricochet fan (no damage burst), frontal penetration jet, flank penetration with spall and a smoke puff | EffectsRenderer.Armour.cs, GameBootstrap hit case, CombatEvent.ArmourResult | 8-16 pooled particles a hit | Effects quality |
| Suppression dust kicks around pinned squads (flags bits 20-21) | Armour.cs `SuppressionKicks`, GameBootstrap unit loop | at most 12 squads every 0.15 s, close zoom only | all |
| Battle heat (32 merged hot spots) and battlefield haze: a low, wind-drifting pall that thickens with sustained fighting, thinned close in; `BattleIntensityNear` for audio | EffectsRenderer.Battle.cs, Explosion/Muzzle hooks | 32-entry scans; at most ~6 big faint puffs a second per hot spot | Effects quality (emission rate) |
| Explosions read at every zoom: the fireball and flash grow when zoomed out; blasts well outside the view keep only the fireball, smoke and heat | EffectsRenderer.Explosion | saves the pool in big battles | all |
| Blight event effects (blight request, round 3): Bloater `blast` (flash, caustic cloud to the radius, acid arcs, distortion, splat, a 6 s acid-pool emitter `EmitterAcid`; dud = pop), Screamer `shriek` (distortion ring, spores lifted as it passes), Leaper `pounce` (take-off kick, landing burst 0.32 s later), Colossus `charge` (trampled-dust trail born along the run), `breach` (masonry, timber, dust, a rubble block), Crawler `climb` (grit off the wall top), `surge` (haze sized by count), `recede` (flaking crusts over 5 s) | EffectsRenderer.Blight.cs, Destruction.cs (`EmitterAcid`), GameBootstrap.Horde.cs (claimed) | pooled particles; 6–40 per event, scaled by Effects quality; one emitter per blast | Effects quality |
| Hull-down main-gun blast (combat request): posture 6 (flags bits 17-19) lifts dust only off the crest under the barrel at turret height, no ground ring | EffectsRenderer.Tanks.cs `hullDown`, GameBootstrap shot case (claimed) | fewer particles | all |
| Tread scrolling hook (art request): instances with colour alpha ≤ -1 carry track travel `-(a+1)`; surface 14 (tread band, uv.y = model units along the run) scrolls a procedural link pattern (grousers, pins, worn tops, relief, mip-safe fade). Contract in REQUESTS.md (art wires the model and the instance alpha) | InstancedLit.shader (vert after SE_InstanceTransform, frag branch) | ALU on tread faces only | all |
| Delayed particle births (`emitDelay`): one event lays out a timed sequence (landing after a leap, dust along a charge, a ring passing) with no timers; the shader skips particles not yet born | EffectsRenderer.cs `EmitCore` | none | all |

### Catalog and changes: destruction and terrain damage
Catalog (grade):
- Building collapse: staged dust wave, ballistic debris that lands, rubble ring, fires and smoke column (B+), but sized by a constant (C).
- Stage dust from CityRenderer stage swaps (B).
- Vehicle destruction: blast, thrown hull pieces and turret, scorch, burning wreck with cook-offs (B).
- Craters: server DamageHeight, CraterRelief geometry and clods (B+).
- Scorch decals and fading marks: budgeted, fade out (B).
- Terrain shock and mushroom cloud (A-).
- Typed wrecks (WarzoneRenderer) (B).
- Trenches (B+).

| Change | Files | Cost | Tier |
|---|---|---|---|
| Death variants: dv 2 burns 90-120 s with a bigger plume; dv 4 magazine fire column, turret thrown high, 3-5 cook-offs | EffectsRenderer.Destruction.cs, GameBootstrap kill case, CombatEvent.DeathVariant | pooled | all |
| Collapses sized to the building's real footprint (recorded walls, cached per type) for destroyed `bhit` and `demolish` | Destruction.cs `BuildingRadius`, GameBootstrap | one dictionary lookup | all |
| Vehicle tracks and wheel ruts behind moving ground vehicles near the view (procedural tread texture), darker on wet ground, held 60 s then faded over 60 s | EffectsRenderer.Tracks.cs, GameBootstrap engine-trail loop | ring of 1,400 decal quads, one draw | close zoom (< 32) only |
| Battle-damage mask (round 3): a map-wide RG16 render texture (about 6 texels per map unit, at most 2048²), R churned earth and G scorch. `Crater`, `Explosion`, `Scorch` (so collapses and vehicle deaths too) and `TrackMark` queue stamps; one procedural draw a frame adds them with lobed, torn edges, so overlapping damage merges into continuous churned, scorched ground in Terrain.shader (feeds `scar`, which also drives the churned relief). It heals by one 8-bit step every 1.5 s of game time (full churn in ~6 min). Crater decals are lighter now (.5 opacity) since the mask carries the churn | EffectsRenderer.Damage.cs, GroundDamage.shader, Terrain.shader, hooks in EffectsRenderer.cs, Destruction.cs, Tracks.cs | ≤512 stamps a frame in one draw; one full-target heal draw every 1.5 s; one bilinear fetch per terrain pixel; ~8 MB at 2048² | all |
| Wreck and ruin smoke plumes billow larger when zoomed out, so destruction reads at strategic zoom | Destruction.cs emitters | same particle count | all |

### Catalog and changes: terrain, water and landscape
Catalog (grade):
- Terrain: photographic atlas, multi-scale ground noise, relief, crater and scar tinting, territory lines (B+).
- Water: clipped lakes and rivers, bank shaping, fresnel sky reflection, wind ripples (B).
- Shroud cloud bank: ray-marched (B+, a GPU cost at full res).
- Wildlife (B).
- Camera feel (B+, after the 0.8.0 pass).

| Change | Files | Cost | Tier |
|---|---|---|---|
| Water under weather: gusts and storms roughen it with cat's-paws, whitecaps on open water in strong wind and storms, rain rings where it rains | Water.shader | 1 weather fetch + 2 noise per pixel | all |
| Terrain wetness, puddles and snow | see precipitation and surface weather | | |
| Biome materials (maps request, round 3): DESERT sand with dune swells, reddish streaks, wind ripples (shaded and lit) close in, gravel pans and stones; TUNDRA moss, lichen crusts, frost-heaved stones and old snow lingering in hollows, cold cast; MARSH peat, reed beds and standing water in low ground (fed to the surface weather as wetness, so hollows hold sky-mirroring pools). Weights come per vertex (new `TerrainVertex.Biome`, UNorm8×4 in TEXCOORD0) and blend across hex edges like the colour | ChunkMeshJob.cs (`HexBiome`, biome flag on Mean/Sector/GroundColor), Terrain.shader | +4 bytes per terrain vertex; fragment ALU only where a weight is non-zero (branch) | all |
| Shroud at half resolution (round 3): below Ultra, `Shroud.cs` enqueues a render-graph pass on the camera's URP renderer (no renderer-feature asset edit): SE/Shroud pass 1 marches into a half-size RGBA16F colour + R32F eye-depth MRT, pass 2 composites it over the camera colour with a 4-tap bilateral upsample against the full-res depth, before transparents. Ultra, or a camera without a URP renderer, keeps the full-res draw (pass 0). The shader's code moved into an HLSLINCLUDE shared by the three passes (`ShroudAt`, `SceneEye`) | Shroud.cs (`ShroudHalfPass`), Shroud.shader | about ¼ of the march; +1 composite pass (4 loads per pixel) and two transient half-res targets | Low–High half res; Ultra full res |
| (Removed 2026-12-13 with the cover features, user request; CoverFeatures.cs deleted) Map cover features (maps request): hedgerow and dry-stone wall runs linking same-feature neighbours, boulder fields, ruin rubble, orchard rows, scrub; explored land only, rebuilt on geometry change (at most every 2 s) | Landscape/CoverFeatures.cs, GameBootstrap wiring | 6 GPU-culled instanced batches; a few instances per feature hex | all |

### Catalog and changes: audio
Catalog (grade):
- One-shots: recorded clips with near and far takes, echo tails (valley or street), casings and a big-blast rumble; 3D voices with a distance low-pass; rate-limited; voices stolen by priority (B+).
- Thunder with travel delay (B).
- Beds: wind, rain, heavy rain, storm, nature, river, coast, industry, construction and fire (B).
- Music: calm and combat follow battle heat (B).
- Gaps: no distant-battle bed (the synth battle loop existed but was never used), no ducking, small arms chattering at strategic zoom (C).

| Change | Files | Cost | Tier |
|---|---|---|---|
| Distant-battle bed driven by the battle heat around the view, louder when zoomed out | AudioDirector, AudioSynth `BattleLoop` (synthesized once), GameBootstrap | one bed source | all |
| Sidechain ducking: a big blast near the listener briefly ducks small arms and the beds | AudioDirector | none | all |
| Zoom-aware mix: rifle, MG and pistol shots fade toward the bed at strategic zoom | AudioDirector | none | all |
| Snow is quiet (no rain bed under snow); gusts lift the wind bed | GameBootstrap audio update | none | all |
| Supersonic crack (round 3): rounds snapping overhead around pinned squads (suppression 2-3), close zoom only, 30–55 % of the kick beats, never steals a voice | AudioDirector `SuppressionCrack`, AudioSynth.World `Crack` (N-wave + whip), GameBootstrap unit loop (claimed edit) | ≤12 squads per 0.15 s, rate-limited voices | all |
| Staged building collapse: structural crack and groan, the collapse rumble 0.35–0.7 s later (bigger buildings later), then debris and glass trickling and settling 1.6–2.8 s in | AudioDirector `Collapse`, AudioSynth.World `StructuralCrack`/`Settle`, GameBootstrap destroyed `bhit` and `demolish` (claimed edit) | 3 voices per collapse | all |
| Fire crackle: the fire bed also follows effect fires (burning wrecks, collapse fires) via `EffectsRenderer.NearestFire` (48-emitter scan every 0.35 s); a synthesized crackle loop (roar, pops, hiss) when no recording exists | AudioDirector `NearestEffectFire`, EffectsRenderer.Destruction.cs, AudioSynth.World `FireCrackle` | none per frame | all |
| Synth fallbacks registered only where no recorded take exists (`FillWorldCues`): crack, collapse_crack, collapse_settle, collapse, fire | AudioSynth.World.cs, AudioDirector constructor | ~0.1 s of synthesis at start-up | all |

### Progress log (world lead)
- Round 1 launch (2026-12-12): seven workstreams were started (weather/sky/post, precipitation/surfaces, particle core, combat effects, destruction/terrain damage, terrain/water/landscape, audio). They ended before writing anything: no new files, no edits beyond the earlier uncommitted 0.8.0 visual fidelity pass (SSAO, impact lights, specular and rim, sun scatter, grading, DoF, proximity shake), no claims left in COORDINATION.md, no subsections filled. Status of every item: missing.
- Round 1 relaunch (2026-12-12): the same seven workstreams with the same file split. A usage limit stopped them partway; on inspection only the weather data step had landed (weather.js snow bytes and scratch arrays, WorldRecords Snow/SnowCover, WeatherField second texture pair), complete and consistent. The ChunkMeshJob and AudioSynth edits in the tree are other agents' (maps flow mask, audio partial) and consistent. No stale world claims.
- Round 2 (inline; user rule: at most 10 agents, no subagents): the lead works the backlog one feature at a time. Done: SE_WeatherAt2, fog banks, lightning strokes, eased wind and gusts, GPU precipitation, surface weather (wet, puddles, ripples, snow), vegetation gust fronts. Then: armour results, death variants, suppression kicks (combat request), footprint-sized collapses, battle heat and haze, explosion zoom LOD, distant-battle audio bed, ducking, zoom-aware mix.
- Open REQUESTS.md items addressed to world: combat (hit `ar`, kill `dv`, suppression dust and cracks, hull-down dust, wrecks kept while the server keeps them) → combat effects and destruction; maps (cover features from geo byte 5, new biomes) → terrain and landscape.

- Round 2, later: vehicle tracks, plumes that grow at strategic zoom, water weather (cat's-paws, whitecaps, rain rings), map cover features, release notes ("Weather, destruction and the sound of battle" in docs/releases/0.8.0/notes.json), REQUESTS answered (art, combat, maps ×2).

- Round 3 (2026-12-12, inline, one item at a time): GPU particle core (rings, closed-form motion, overdraw caps, lit smoke), Blight event effects (moved ahead at the lead's request), DESERT/TUNDRA/MARSH biome materials, half-resolution shroud (render-graph pass), cloud silver lining and HG phase, battle-damage mask, audio (supersonic crack, staged collapse, fire crackle and synth fallbacks), sun shafts at Ultra, tread scrolling hook, hull-down crest dust. REQUESTS answered: blight (effects), maps (biomes), art (tread hook contract), combat (crack, hull-down). Release notes added (claims taken and released each time). GameBootstrap.cs and GameBootstrap.Horde.cs were edited under claims, all released; one GameBootstrap edit (staged collapse audio, suppression crack, effect-fire hook) was applied while the claim line failed to write because COORDINATION.md had just changed. No other claim was on the file, and the edit is three small call-site changes.
- Art wiring (2026-12-12, integration agent acting for world; untested): **tree species**: ChunkMeshJob picks a species per tree, hashed by hex and slot (`BroadleafSpecies`, `LinedHex`): poplars on or beside rivers and blocked hexes (roads, towns) and in marsh, oaks in meadow and as stands in woods, broadleaf in woods and all dense forest, firs unchanged. New per-chunk TreesC (TreeOak) / TreesD (TreePoplar) batches use the same bands (null / Lo / _lod2 / DeciduousSpeck); Lo + _lod2 are near-band GPU LODs on all four species. **Typed wrecks**: WarzoneRenderer parts WreckTank / WreckTurret / WreckApc / WreckTruck / WreckLight / WreckGun / WreckHeli / WreckJet from `Wreck_*` (+ `_lod1` GPU LOD from 28), by the dead unit's type, generic hulls as fallback, burnt tint at 40 % on typed models; a hashed quarter of tank wrecks throw the turret clear (the client has no `dv` for wrecks). Compile risks: ChunkMeshJob's new `TreesC/TreesD/Species` fields (always allocated; Counts is now 6), WarzoneRenderer's `Part` enum grew (Assemble's stackalloc and Cell.Start follow `Part.Count`), C# 9 `or` patterns in `TypedWreck`.

### Handoff: next backlog (prioritised, after round 3)
1. **Capture-pass fixes** first: whatever the lead's compile and shots turn up in the round 3 items (compile risks below).
2. **Art wiring of the tread hook** (art/client-perf): surface 14 tread bands on the tank models, the instance alpha, then drop the 52 link-plate instances per tank.
3. **Damage mask → vegetation**: grass and understory still clear only on server wasteland (GroundField.IsWasteland); let heavy churn in the mask also thin ground cover (needs a CPU-side coarse copy or a shader-side grass fade in the vegetation path).
4. **Cloud deck shadows** matching the StormSky masses exactly on the ground (SE_CloudShadow reads the regional cover field; the deck's system shapes, eyewall and squall lines, cast no matching shadow yet).
5. **Particle sorting** for alpha smoke (rings are drawn in birth order; a cheap per-frame bucket by distance would fix the few bad overlaps on big plumes), and a soft-particle fade for debris near the camera.
6. (done in round 3) The shroud's half-resolution switch follows the preset through `Atmosphere.UltraPreset`, set in ApplyQuality.
7. **Audio**: distance-delayed crack-then-report for long-range fire (the crack arrives before the muzzle report), a wind-in-wires layer in storms, and recorded takes for the synthesized world cues (Workshop ingest).
8. **Biome dressing**: cacti and scrub for DESERT, dwarf birch and rocks for TUNDRA, reeds as instanced cards for MARSH (CoverFeatures-style batches).

### Open items and shots for the lead's capture pass
Compile risks to check first (written without a compile):
- the `SEWeatherSurface.hlsl` include from SECommon, and the `_SE_Wetness` move from Terrain.shader to SECommon;
- `Precipitation.shader`: vertex-only weather sampling, procedural draw through `Graphics.RenderPrimitives`;
- the GameBootstrap "hit" case is now a braced block;
- new partials: EffectsRenderer.Armour.cs, Battle.cs and Tracks.cs;
- Landscape/CoverFeatures.cs;
- `AudioSynth.BattleLoop`;
- Unity creates .meta files for the new assets on import.

Round 3 compile risks (written without a compile):
- Billboard.shader: new `SEParticle` layout (8 float4, must match `ParticleGpu`, 128 B), `SEDrawParticle`, `SE_DragMotion`/`SE_ParticleState`, the uint ring index, and the variable `rec` (renamed so the local `float2 q` doesn't shadow it). Check `fmod` on the flags and the ternary `vel = cond ? float3 : 0`.
- EffectsRenderer.cs: nested `ParticleRing` (uses the outer static ids, `MeshKit.Quad`, `RenderParams`), `EmitCore`, `emitDelay`, `Budget` is now a property; Mushroom.cs no longer has `WriteBlob` and emits the collar once (`t - dt <= .6f`).
- EffectsRenderer.Damage.cs + GroundDamage.shader: `RenderTextureFormat.RG16` blending, `CommandBuffer.DrawProcedural` with instancing, the clip-space y flip under `UNITY_UV_STARTS_AT_TOP` (if the mask shows upside down, remove the flip), the `static const float2 Corners[6]` initializer.
- Shroud.cs `ShroudHalfPass` (URP 17.3 render graph): `RecordRenderGraph`, `TextureDesc(w, h)`, MRT `SetRenderAttachment(depth, 1)`, `SetGlobalTextureAfterPass`, `AccessFlags.ReadWrite` on `activeColorTexture`, `RasterCommandBuffer.DrawMesh(mesh, matrix, material, 0, pass)`; enqueued from `beginCameraRendering` via `GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass`. Shroud.shader is now one HLSLINCLUDE plus three passes; pass indices 0/1/2 are referenced from C#. If the half pass misbehaves, setting `HalfResolution` false restores the old draw.
- Terrain.shader: new `TEXCOORD0` biome attribute and `TEXCOORD4` varying; `TerrainVertex` grew to 32 bytes (Layout adds TexCoord0 UNorm8×4); `_SE_DamageTex` declared next to the territory textures.
- ChunkMeshJob: `HexBiome`, `HexAttr`, optional `bool biome` on Mean/Sector/GroundColor, `PackBiome` (Burst).
- SunShafts.shader: `MainLightRealtimeShadow(TransformWorldToShadowCoord(p))` with only the `_MAIN_LIGHT_SHADOWS(_CASCADE)` variants; SunShafts.cs; Atmosphere `shafts`, `shaftsAllowed`, `UltraPreset`.
- StormSky.shader: `i.world` used as the world position for the view vector.
- InstancedLit.shader: `treadTravel` in vert, the surface 14 branch with `fwidth`.
- Audio: AudioSynth.World.cs (`FillWorldCues`, uses the partial's `Variants`, `Clip`, `Seam`, `Fade`, `NoiseBed`, `R`); AudioDirector `SuppressionCrack`, `Collapse`, `NearestEffectFire` (`Func<float3, float3?>`); GameBootstrap lambda `focus => fx?.NearestFire(focus, 6f)`.
- GameBootstrap.Horde.cs: new `recede` case, `world.GroundHeight` in the climb branch.

Round 3 shots (add to the list above):
10. A long barrage on one field at zoom 15 and 60: craters merging into one churned, scorched stretch (damage mask), crater decals no longer stacking into black; the same field 5 minutes later, healing.
11. Particle counts and frame time in that barrage versus 0.7.0 (fx.Live, Skipped, CPU frame time: the particle loop should be gone from the profile); smoke column close-up at High (self-shadowed, sunlit flank) and Low (overdraw cap, fade when the camera enters smoke).
12. An arid, a boreal and a wetland map at zoom 10 and 40: sand ripples and gravel pans; moss, lichen and lingering snow; peat, reeds and sky-mirroring pools; borders blending across hexes.
13. Fog of war at High (half resolution) and Ultra (full): edge quality against hills, buildings and units should match; GPU time of the shroud pass.
14. Low battlefield camera toward the sun on Ultra with broken cloud: sun shafts, cloud silver linings on the deck and the low cumulus.
15. A Blight Holdout wave: Bloater blast and acid pool, a Screamer shriek ring, a Leaper pounce, a Colossus charge trail, a wall breach, crawlers climbing, a surge haze, and rot receding after a hive burns.
16. Audio: a pinned squad close in (cracks), a building destroyed (crack, fall, settle), a burning wreck close in (crackle) on a clone without the Workshop recordings and with them.
17. A hull-down tank firing (crest dust only); a tank model once art wires the tread hook (links scrolling with speed).

Shots:
1. A storm front at operational zoom: lightning strokes lighting the ground, rain curtains under the cells, puddles and wet roofs after it.
2. A cold map: falling snow close up, then snow cover on the ground, roofs and vehicles.
3. A calm humid morning: fog banks in valleys and along a river, hills clear; at strategic zoom, fog thinned.
4. A windy forest and lake: gust waves through the trees, cat's-paws and whitecaps.
5. A big battle at zoom 15, 60 and 150: haze building up, fireballs reading far out, the distant rumble (audio), particle Live/Skipped counts and frame time.
6. A tank duel close up: ricochet sparks against penetration jets and flank spall.
7. A vehicle death of each kind (dv 2 long burn, dv 4 turret pop, after the server sends dv); a large building destroyed (collapse width), then the same scene at strategic zoom (plumes).
8. Tanks driving across a field (tracks), wet and dry.
9. (Removed 2026-12-13: cover features no longer exist.)

## Battle feel agent: intensity and declutter (started 2026-12-12)

Scope: battles that look and feel intense at mid zoom (stylized realism, Iron Harvest / Northgard / CoH3), with less clutter. Every change below was compiled, played and captured in the showcase battle (docs/agents/SHOWCASE.md). Captures: `D:/Projects/se_scratch/shots/battle/` (before: `first_mid_*` (Game view), `base_mid_*`, `base_close_*`, `r1_*`; after: `after_b5_*`, `after_mid_*`, `after_close_*`, `r5_close_*`, `r6_*`; the lead's `shots/scale/` set shows the old rings and badges).

| Change | Files | Cost | Tier |
|---|---|---|---|
| **Showcase harness**: `SE.Runtime.App.Showcase` (Start / Status / Camera presets close 3, battle 8, operational 20, strategic 60 / Weather / Ui / Capture bursts at 1920x1080 offscreen). Starts `node server/index.js` on :8091 and stages the server's new `showcase` sandbox scenario (36 a side, combined arms, at the map's town); the camera follows a low-passed line of contact | GameBootstrap.Showcase.cs (new), GameBootstrap.cs (one call), server actionGame.js `stageScenario` (claim, released) | none outside the harness | dev only |
| Infantry volleys: a rifle squad's shot event is drawn as 2-7 rounds spread over its frontage and 0.6 s (delayed births): pin-prick flashes, tracers on ~70 %, dust where misses land; MG and autocannon shots are 3-5 round bursts | EffectsRenderer.Combat.cs `Volley`, `Burst`; GameBootstrap fire case | 3-5 pooled particles a round | all |
| Tracers readable at battle zoom: ~2 px wide and longer streaks, growing gently with distance, faster rounds | EffectsRenderer `Tracer`, Combat.cs `TracerWidth/Length` | none | all |
| Explosion weight: a two-frame white-hot pop, a dust ring tearing out along the ground, ground shock now from mortar/artillery size up; shell impacts a little bigger; 8 pooled impact lights (was 4), slightly wider | EffectsRenderer.cs `Explosion`, Combat.cs `FlashLight`, `Impact` | +2 particles a blast; 4 more pooled lights (no shadows) | lights: Effects ≥ .7 |
| Fires: two hot glow puffs plus one or two flame tongues per beat (were three upright flame cards that read as orange cones); flame card fuller (.72 x 1.7) with a root glow | EffectsRenderer `Fire`, Billboard.shader flame branch | same particle count | all |
| Smoke: wreck plumes rise higher and grey as they thin (were low black blobs); ruin smoke ash grey-brown, less dense | EffectsRenderer.Destruction.cs emitters | fewer wreck puffs (50 % of beats) | all |
| AT rocket bodies at true size (.04, were .085: a tank-barrel-sized white cone) | Combat.cs `UpdateFlights` | none | all |
| Camera shake: 11 / 9 Hz offset and 6-8 Hz turn (were 21-23 and 13-17 Hz), turn amplitude 1.1° max (was 2.7°): a thump, not a buzz; focus height eased by time (was 0.2 per frame) | RtsCamera.cs | none | all |
| Declutter: ground rings only on the selection and the hovered unit (with stance style and combat-state halos); unselected team rings fade back in from zoom 30, plain and faint; enemy role glyphs on hover or from zoom 38; strategic badges lose the extra team circle and glyph (hover only) | UnitRenderer.cs, UnitRenderer.Readability.cs (`HoverId`, `TeamRingDistance`, `GlyphDistance`), Hud.HoverCard.cs | fewer instances | all |
| Health bars only for the selection, the hovered unit and damaged units being hit close in (were every unit in contact); no pulsing on-screen under-fire rings on units (buildings keep theirs; off-screen arrows stay) | Hud.Overlay.cs | fewer overlay elements | all |

Measured in the showcase (seed 11): ~15 small-arms shots presented per second at the start of contact, rising to ~25 with volleys and bursts; particle windows reach 12-13k of the 16k rings late in the fight (wreck plumes and battle haze), so the alpha ring is close to full in a long battle.

Still below the bar (filed in REQUESTS.md unless noted):
- Town ruins are flat grey slabs and box walls; the town reads pale and unfinished up close (maps / art).
- Vehicles are painted almost entirely in a saturated team colour, which looks toy-like next to realistic smoke and terrain; with rings gone, team colour should move to markings / panels with a military base paint (art / client-perf).
- Scale: aircraft look oversized flying low over the fight (a fighter is twice a tank), tanks drawn 1.25x dwarf infantry and ruins, infantry read as dots at battle zoom (art / client-perf / motion).
- Turrets swing tens of degrees between frames when targets change (motion).
- ~~Forced storm rain draws thick white streaks over the whole screen at battle zoom (world).~~ Fixed by the weather fix below (2026-12-13).
- Flat midday light: no battle mood (haze tint, contrast) when a fight heats up (world: Atmosphere could read `BattleIntensityNear`).
- Audio was not judged (no listening in captures); the volley and burst changes keep one sound per server shot.

## Nuke pass (nuke agent, 2026-12-13; balance in docs/balance/NUKE.md)
Captures: `D:/Projects/se_scratch/shots/nuke/` (`launch_close_*`, `r2_silo_armed_0`, `r2_launch_close_*`, `launch_battle_*`, `flight_strategic_*`, `r2_flight_op_*`, `warning_marker_ui_0` (HUD on), `r2_det_battle_*` / `r3_det_battle_*` (marker and re-entry), `det_battle_*` (detonation, battle zoom), `det_strategic_*`, `r2_det_strategic_*`, `r3_det_strategic_*`, `after_close_*`, `r3_after_close_0`, `r3_aftermath_battle_0`). Harness: `Showcase.Start(11, "nuke", port)`, `Showcase.Nuke()`, `Showcase.Look("silo"|"target"|"x,z", distance, yaw)`.

| Change | Where | Cost | Tier |
|---|---|---|---|
| Silo remodel: the missile lives in the shaft (the white missile on an erector stayed standing after launch); battered collar round the blast doors, sooty seam, two vent stacks, service gantry, four red beacons | tools/blender/build_buildings.py `missile_silo` (Bld_missile_silo_s0-s3, atlas) | s0 2,352 tris (was 1,860) | all |
| Launch prep and launch: an armed silo breathes steam from its vents; at launch the doors blow a ring of steam and dust off the pad, a hot plume roars out of the shaft and a smoke column stands for ~25 s; the missile climbs slowly out of the shaft for ~1.6 s before boosting; camera shake by distance | EffectsRenderer.Nuke.cs `SiloVent`, `SiloLaunchPrep`; Missiles.cs `FlightPosition`; GameBootstrap launch case (a strategic launch is always presented, its arc crosses the map) | ~50 pooled particles + 1 emitter | Effects quality scales counts |
| Contrail hangs along the whole arc (20-29 s puffs, thicker) | Missiles.cs `MissileTravel` | same puff spacing | all |
| Inbound warning: ground marker (pulsing red core, amber blast edge, closing countdown arc, crosshairs), countdown banner (reuses the dominance banner), air-raid siren at launch / 10 s / last 4 s | Commander.Action.cs, Hud.Shell.cs, GameBootstrap.Nuke.cs; econ `ms` decoded (ProtocolDecoder, ClientSession) | ~500 overlay line instances while a strike is live | all |
| Detonation: flash held longer (lights the scene ~1.2 s); shake by distance at the flash and a stronger one when the shock arrives; burnt and churned core in the damage mask, 7 scorch marks, a firestorm (10 fire emitters, 45-85 s) and smouldering smoke (6), 36 debris chunks and burning fragments | EffectsRenderer.Nuke.cs `NukeAftermath`, `UpdateNuke`; EffectsRenderer.cs `Strategic` | ~60 particles + 16 emitters, once | counts by Effects quality |
| Rumble with the delay of distance: crack, double rumble, rolling thunder and a long roll, arriving at ~35 map units/s from the view focus (≤ 3.5 s); full duck | AudioDirector `Nuke`, `Siren`; RecordedAudio committed `rumble` fallback | 5 voices | all |
| Mushroom: the base surge is a rolling ring with a clear middle (its inner lid read as a brown glass dome over the blast); the inner fire cools in ~6 s (was 9: the cloud read as a tan sponge); the plume fades within ~6 units of the camera so a close view looks through the stem; softer bump (1.6 → 1.0) | EffectsRenderer.Mushroom.cs, Shaders/NukePlume.shader | none | all |
| Fallout: a muted dashed ring over the zone (econ `fz`) and a thin low haze with glowing embers while it lasts | Commander.Action.cs, EffectsRenderer.Nuke.cs `FalloutHaze` | 1-2 puffs per 0.5 s per zone near the view | all |

Still below the bar:
- The silo's pink accent band and roof arrow are still loud (art's open item).
- Audio was not listened to.

### Nuke VFX pass v2 (nuke-vfx agent, 2026-12-13)
User: the cloud was a lumpy, brown, plastic-looking mass with a crinkled texture and a plastic stem. Captures in `D:/Projects/se_scratch/shots/nuke/`: `v2_det_side_*` (low side view, the full life), `v2_det_battle_*` (real strike, side-on battle zoom), `v2_det_strategic_*`, `v2_det_op_*` (first iteration, top-down), `v2_silo_armed_0`, `v2_launch_close_*`, `v2_silo_close_*`, `v2_silo_after_0`, `v2_flight_strategic_*`; contact sheets `sheet_v2_*.jpg`. Iteration harness: client-only clouds spawned by reflection (`fx.Strategic` + `NukeAftermath` at the camera focus) and `RtsCamera.PitchOverride` for side views.

| Change | Where | Cost | Tier |
|---|---|---|---|
| Mushroom cloud is a ray-marched volume (was a noise-displaced lathe mesh): analytic toroidal cap with a dome and concave underside, stem with a flared foot leaning downwind, rolling base surge, Wilson shell, condensation skirt and pileus; billowed by a baked tiling 3D noise (Perlin-Worley + Worley) whose cap domain turns round the torus tube (the roll), stem domain rises, surge domain rolls outward; sun lighting with a short self-shadow march, two-lobe phase (silver lining), multiple-scattering term, ambient darkening into the underside and creases; blackbody fireball glowing through a cracking soot skin, cooling to grey-brown in ~10 s; erodes to wisps from 20 s | Shaders/NukePlume.shader, EffectsRenderer.Mushroom.cs, Textures/CloudNoise3D.bytes (tools/fx/bake-cloud-noise.mjs, 64^3 RGBA8, 1 MB) | one box draw per live cloud and wrap image; empty space skipped by the shape's distance bound, early out when opaque or at scene depth; nothing when no cloud | Effects quality: 36-96 steps of .2-.1 cloud units, 2-4 light steps, detail erosion off on Low |
| The particle condensation collar is gone (the volume draws the skirt) | EffectsRenderer.Mushroom.cs | -72 particles | all |
| Silo blast doors open and close: the model has an open shaft (steel lip, black well, rails) and the client draws the two leaves, sliding .18 apart under the collar in .7 s at the launch event and shutting 7-10 s later; heavily damaged silos lose a leaf. The missile now starts down in the shaft and clears the door line at ~.8 s. Emblem moved off the old doors onto the hardstand | tools/blender/build_buildings.py missile_silo (rebuilt: s0 2,188 tris), Cities/CityRenderer.SiloDoors.cs, GameBootstrap launch case, EffectsRenderer.Missiles.cs FlightPosition | ~14 box instances per silo, silo list rescanned once a second | all |
| Contrail: the boost column stays thick (16-21 s), the arc trail is a thin white line (puff .1 growing .16, 9-13 s, .34 opacity, spacing .12): no grey band over the map at strategic zoom (v2_flight_strategic) | EffectsRenderer.Missiles.cs | fewer, smaller puffs | all |

Notes and still open:
- In the editor the first cloud of a session can draw one or two frames of Unity's cyan async-shader placeholder while SE/NukePlume compiles its variant; later clouds are clean. A built player precompiles shaders, so this is editor-only (a warm-up draw at launch would hide it).
- The plume material re-binds its 3D noise every frame: a shader reload drops runtime-only properties.
- Plume draws after other transparents (queue Transparent+50), so ground fire and smoke particles under the cloud no longer show through it as dark blobs; particles in front of the cloud are covered by it.
- The surge does not follow terrain (it is clipped by the scene depth); on hills it reads as a flat ring.
- The muted fallout ring and lighter contrail from the previous pass were compiled and are in these captures (green dashes in v2_det_battle; thin trail in v2_flight_strategic); the fallout ring was not captured in isolation.

## Weather fix: rain at every zoom, visible clouds (2026-12-13)

User report: "the rain looks too crazy when zooming in/out and when close in it covers the screen, there's also no indication of clouds." Compiled, played and captured in the showcase (port 8119) under the editor lock. Captures: `D:/Projects/se_scratch/shots/weather/` (before: `before_storm_battle8_*` (the battle agent's r6 storm frames, old code); after: `a2_storm_z{3,8,20,60}`, `a3_rain_z{8,30,60}`, `a4_snow_z{3,8,20,60}`, `a4_overcast_z{20,60}`, `a2_clear_z30`, `a6_partly_z{8,20,60}` (cloud 0.27-0.42), and a 16-step zoom sweep 3 to 50 in a storm, `sweep_storm_NN` with the crop sheet `sweep_storm_crops.png`). The `a1_*` set is the first pass of the new code.

Causes: the drop box scaled continuously with the zoom (6 to 70 units), so every drop's hashed column slid while zooming; 19k drops in a 6-unit box close in, with 0.3-unit world-sized streaks (150 px at zoom 3) and nothing keeping drops off the lens; the storm wind (14) slanted rain ~65 degrees. Clouds: the deck appeared only from zoom 28 at half strength, and its focus "hole" (radius 0.5 D + 12, full until zoom 85) cleared the whole view, so no cloud ever showed over the map; ground cloud shadows used an unrelated value noise, only on terrain, and needed cloud above ~0.5.

| Change | Files | Cost | Tier |
|---|---|---|---|
| Precipitation in two nested world-anchored zoom levels (tile 3 x 2^L, slab 0.6 x 2^L), cross-faded by the fractional level: the streak count on screen is about constant at every zoom and no drop slides or pops (a level keeps its seeds and tile as it moves from the outer slot to the inner). PCG integer hash (the sin hash lost precision on large seeds) | Precipitation.cs, Precipitation.shader | 2 x 7000 drops at Effects 1 (was up to 19.2k), 6 verts each, one draw | drop count x Effects quality; Weather intensity thins |
| Never on the lens: drops nearer the eye than 0.3-0.6 D fade, nothing drawn above 0.3-0.5 D over the ground, far fade 1.8-2.6 D, soft tile edge; streaks 1.1 px wide, 3 px to 2 % of screen height long (the top end is placed in screen space), alpha 0.3; flakes 1.8-3.6 px; wind slant capped near 35 degrees | Precipitation.shader | vertex ALU | all |
| Strategic zoom: rain streaks gone by zoom 50 (snow by 75; no draw past 75); rain curtains now fade in from 24-50 (was 40-80), a darker grey veil at lower alpha (were pale sheets that read as light shafts); splash rings only below zoom 22, in a smaller radius | Precipitation.shader, StormClouds.cs/.shader, Atmosphere.cs | fewer rings | all |
| Cloud shadows are the cloud deck's own field: SE_CloudShadow reads the deck noise texture at the deck point along the sun ray (same scale, warp, drift, coverage), so clouds sit over their shadows; it now dims the sun inside SE_Shade (terrain, decals, overlays, units, buildings, Blight) instead of darkening terrain colour only; weaker under storms (SE_StormShade already darkens); scattered clouds from cloud ~0.15 (coverage saturate((c - .05) x 1.6) x .82 in both) | SECommon.hlsl, Terrain.shader, StormSky.shader, SunShafts.shader (saturated) | +3 noise fetches per lit pixel, only under cloud (was 8 hash value-noise evaluations on terrain) | all |
| Cloud deck shown from zoom 24 (24-55 fade, .5-.85 opacity); the focus hole is a thinning that relaxes with the zoom (strength 1 to .5 over 30-90, radius .34 D + 6) instead of a clearing the size of the view; fair and overcast coverage constant (.82) at every zoom | StormSky.cs | same one draw | Cloud deck setting |
| Water: storm whitecaps (a fraction-of-a-unit noise) fade by view distance 30-70 into an even foam tint; they aliased into white blocks far out | Water.shader | none | all |

Still open (seen in the captures, not weather): the open sea shows a blocky white texel pattern at operational and strategic zoom in every weather (also in clear, so not whitecaps; likely the ocean or shroud edge texture), and forced storms are very dark overall at battle zoom (storm shade plus overcast sun); the deck's fair-weather clouds are clearest over the sea and map edges because the focus thinning still covers the middle third at zoom 60.
