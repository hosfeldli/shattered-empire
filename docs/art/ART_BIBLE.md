# Shattered Empires art bible

- **Owner:** art direction (artaudit lane). **Written:** 2026-12-23.
- **Why it exists:** the user said some assets "don't match the rest of the game". Plan visual area 7, "One art direction", names the cause: bought packs, Blender models and code-built geometry each bring their own detail level, palette and scale. The target is that everything looks made by one team for one game.
- **What it binds:** every new or reworked asset, whoever makes it and however it is made. [ASSET_AUDIT.md](ASSET_AUDIT.md) scores the current assets against it.
- **Builds on:**
  - [VISUAL_DIRECTION.md](VISUAL_DIRECTION.md), the style, silhouettes and surface kinds;
  - [CATALOG.md](CATALOG.md);
  - the lane reports of 2026-12-18 to 2026-12-22 (`docs/feedback/2026-12-18/progress/`): vehicles, ruins, foliage, shoreline, shoreline-lighting, cleanup and blightfx.
- **If they conflict:** this document wins, and the older one should be fixed.

## 1. The look in one paragraph

**Stylised realism**, in the manner of Company of Heroes 3, Iron Harvest and Northgard:
- real proportions and real materials;
- shapes exaggerated only where the top-down camera needs them;
- quiet, weathered colour under an ACES filmic grade.

A grounded modern war fought over a damaged countryside. Nothing is a toy: no saturated panels, no glowing strips, no candy cyan, no clean plastic.

The map reads in three layers of value: the land, then the units, then the threats and effects. Every asset has to sit in its layer (§3).

## 2. Palette

### 2.1 Biome palettes

The terrain is the canvas, and everything else is judged against it.
- **Values:** sRGB albedo before the grade. Base colours are `ChunkMeshJob.BiomeColor`, and the photo layers sit on top of them.
- **Grade:** the per-biome grade is `Atmosphere` BLift / BGain / BWarmth / BSaturation.

| Biome | Ground (mid tones) | Accents | Grade | Structures should lean |
|---|---|---|---|---|
| **Temperate** (default) | Grass .46/.50/.37, forest floor .36/.42/.31, dry meadow .51/.51/.40 | Field browns .44/.38/.30, chalk tracks .62/.60/.54 | Neutral, slightly cool lift, warmth 0, saturation 0 | Neutral greys, red-brown brick, slate and terracotta roofs |
| **Autumn** | Grass shifted toward olive-ochre, groves russet .55/.36/.22 | Leaf litter, wet bark .30/.24/.18 | Warm lift and gain, warmth +6, saturation +5 | Warm greys, brick, weathered timber. No orange paint: the trees carry the orange. |
| **Boreal** | Tundra .55/.57/.52, spruce .20/.27/.22, birch bark .78/.76/.70 | Lichen grey-green, snow .86/.88/.90 | Cool lift and gain, warmth −8, saturation −5 | Cool greys, dark timber, corrugated sheet. Avoid warm cream walls. |
| **Wetland** | Marsh .39/.45/.36, reed .52/.50/.36 | Peat .26/.22/.18, standing water | Slightly cool, warmth −2, saturation −2 | Timber on piles, tarred boards, dark sheet |
| **Highland** | Downs .47/.51/.37, bare rock .47/.46/.44 | Heather .42/.33/.38, scree | Cool, warmth −3 | Stone, slate, rendered walls |
| **Coast** (all biomes) | Beach sand from the coast shader, wet band | Foam, kelp | Sky reflection follows time of day | Weathered paint, concrete quays |
| **The Mire** (Blight) | Sick olive, bruised purple, bone; wet surfaces darker | Bioluminescent sacs ≤1.2 HDR | Greener, darker sky and gloom term | Never in team hues. No structure takes Mire colours except where corrupted. |

**Desert is retired** (cleanup lane). Don't author sand-coloured structures as a biome look.

### 2.2 Faction and team colour

The vehicles lane set this; it now applies to everything.

- **Team colour is a marking, not a panel.**
  - **Vehicles:** small tactical plates, an air-recognition square on the roof and thin stripes.
  - **Infantry:** helmet cover and shoulder patches.
  - **Aircraft:** a fin flash and small wing-top roundels.
  - **Buildings:** a roof band or emblem plate and a door panel.
- **How much, of the visible top-down area:** at most 8–12% for units and 3–6% for buildings.
- **How it is painted:** field paint, not toy colour. `UnitRenderer.TeamMarking` uses 68% saturation and x.82 brightness of the session colour. Structures use `TeamPalette` through their trim, which re-encodes linear to sRGB. No team hue is ever baked into a vertex colour or atlas: it is a mask that the instance colour multiplies.
- **Faction body paint:** muted camouflage (`se_atlas.CAMO`): olive, field grey and sand drab, with darker lower-hull dust. Body paint never carries the team hue at full strength.
- **No glow for identity.** Emissive markings are limited to small marker lights, tail lamps and lit windows at night, at most 1.2 HDR (bloom threshold 1.35).
- **Optics and lenses** are dark coated glass with a teal sheen (`glow` .30/.50/.52), never toy cyan.
- **Hazard and signal paint** (stripes, warning boards): 70% chroma at painted-metal value (`MasterMaterials.Painted`). Yellow is ochre .62/.50/.18, not lemon.

### 2.3 Forbidden

- Saturation above about 0.55 (HSV) on any surface larger than a marking.
- Pure white or pure black albedo: stay inside .05–.75 sRGB.
- Uniform flat colour over a large surface with no wear.
- Mixing photographic texture density on one asset with flat vertex colour on its neighbour at the same zoom (§6).

## 3. Brightness hierarchy

**Rule:** terrain mid tones < structures ≈ terrain highs < units < threats and effects.

The lighting lane's grading enforces it, as reported in `progress/shoreline-lighting.md`:
- ACES tonemapping, +.55 EV post exposure, contrast −8, saturation −4, shadow lift .04;
- a per-biome lift/gamma/gain.

The layers:

| Layer | What | Albedo luminance (sRGB) | Lit result |
|---|---|---|---|
| 1. Land | Terrain, roads, yards, ruins, rocks, trees | .18–.45 mid tones; highs to .55 (chalk, sand, snow excepted) | As lit |
| 2. Structures | Buildings, walls, bridges, props, objectives | .25–.60. The master library holds the ceiling (§5) | As lit |
| 3. Units | Infantry, vehicles, aircraft | Paint .45–.70 | x `_SE_UnitLift`: 1.18 at dawn, 1.16 by day, 1.2 at dusk, 1.32 at night. Plus a cool rim (`SE_UnitRim`) at operational zoom, a soft sky fill and contact shadows that ground them. |
| 4. Threats and effects | Muzzle flashes, explosions, fire, tracers, the Mire's glow, the Worm's core, selection | Emissive. Effect lights reach up to 32 (`SE_FxLights`) | The only things that go past white into bloom |

Consequences for authoring:
- A structure must never out-shine the units beside it. Concrete is .58, not .74. A white-painted wall is .62 at most.
- Effects own the top of the range. No prop, roof or sign goes emissive in daylight.
- The Mire is darker than the land. Only its sacs, its hits and the Worm's core rise into layer 4.
- **Selection rings and team rings are UI.** They are exempt from the material rules and hidden in captures (`UnitRenderer.CaptureHideRings`).

## 4. Scale

### 4.1 The two scales

- **Map scale:** 1 map unit is 25 m (`WorldScale.MetresPerUnit`). A hex has radius 1 unit, so it is 43.3 m across the flats and 50 m across the corners.
- **Object scale:** every object is drawn at true size (game-to-real 1.0), with these exceptions:
  - tanks 1.1x;
  - the autonomous tank 1.12x on its build;
  - soldiers' heads, hands and kit about 1.1x.
- **What is compressed is distance, not objects.** Weapon ranges, base rings and roads are laid out on the hex grid, so a 43 m hex holds a house plot or two, not a street block. A weapon's reach of a few hexes is a few hundred metres, which is shorter than real, as in every RTS.
- **Silhouette exaggeration:** 10–20% only on the features the camera reads: barrel length, turret size, track width and wingspan (5–10%).

### 4.2 Scale table

| Thing | Real size | Map units | On screen at 1080p |
|---|---|---|---|
| Soldier | 1.75 m tall (`WorldScale.Soldier` .07) | .07 | Close: 20–45 px. Operational: 4–8 px. |
| Door | 2.25 m x .95 m | .09 | |
| Storey | 3 m (`WorldScale.Storey`) | .12 | |
| Main battle tank | 7.7 m long, 4 m wide, 2.4 m tall; drawn 1.1x | .34 long | Close: about 130 px |
| IFV / SP howitzer | 6.8–7.5 m | .28–.30 | |
| Truck / armoured car | 6–8 m | .25–.32 | |
| Buggy / field gun | Drawn .84x | | |
| Helicopter | 15–18 m rotor | about .65 | |
| Fighter | 15–20 m span | about .7 | |
| Bomber | 40 m span | about 1.6 | |
| House (ruins kit, town) | 10 m frontage; at least 9.5 m drawn | .38–.42 | |
| Mid-rise block | 16 m frontage, 3–4 storeys (at least 11.5 m drawn) | .46–.64 | |
| Downtown block | 6–10 storeys, up to about 30 m | ≤1.2 tall | No pencil towers (ruins lane) |
| Base facility (ring parcel) | About 25 x 22 m | Parcel about 1.0 x .9 | |
| Field structure | Barricade 12 m; bunker 8 m; outpost 22 m | .26–.45 radius | |
| Broadleaf tree | 14–20 m tall, 9–12 m crown | .55–.8 tall | |
| Spruce | 18–25 m | | |
| Birch | 12–16 m | | |
| Forest edge trees | Up to 30% smaller (`EdgeOpen`) | | |
| Boulder | 1.5–4 m | | |
| Outcrop | 8–20 m | | |
| Hex | 43.3 m across the flats | Radius 1 | |

**How to check an asset's scale:** beside a 1.75 m soldier and the tank. `tools/blender/preview_ruins.py` and the `fbart` captures (`art_inf_row`, `art_fac_*_low`) both give a scale line-up.

**Hard rules:**
- A door must admit a soldier: at least 2.1 m.
- A window sill is 0.9–1.1 m.
- A storey is 3 m.
- A vehicle bay is at least 4.5 m.
- A wall or barricade is 1.1–1.4 m tall for infantry cover and 2.4–3 m for a base wall.

## 5. Materials: the master-material library

Every world asset draws through `SE/InstancedLit`. The surface kind, in uv1.x, picks the material response. The master library (`Runtime/Rendering/MasterMaterials.cs`, shader `SEMaterials.hlsl`, Blender mirror `se_meshkit.MASTER`) gives each class one canonical albedo, one roughness range, one brightness band and one wear recipe. It applies whatever made the mesh: a pack photo, a Blender bake or code-built boxes. That is what makes them converge.

- **Smoothness** is 1 minus roughness.
- **Albedo** is sRGB, before the instance tint.
- **Units are outside the table:** ARMOR (6) and FABRIC (8) on units keep the photographic unit materials (UnitArmor and UnitFabric, smoothness .025–.24), under the unit lift.

| Master | Kind | Albedo (canonical / spread) | Roughness | Smoothness | Luminance band | Grime | Top dust | Stains |
|---|---|---|---|---|---|---|---|---|
| Painted metal | SHEET 3 | .50/.53/.48 ±.08 | .55–.78 | .22–.45 | .07–.60 | .40 | .14 | .10 |
| Concrete | CONCRETE 1 | .58/.57/.53 ±.07 | .85–.96 | .04–.15 | .10–.62 | .45 | .10 | .16 |
| Brick | BRICK 2 | .55/.40/.32 ±.07 | .88–.97 | .03–.12 | .08–.55 | .40 | .08 | .12 |
| Wood | WOOD 15 (new) | .45/.36/.26 ±.08 | .76–.92 | .08–.24 | .07–.50 | .45 | .12 | .12 |
| Rubber | RUBBER 7 | .15/.15/.14 ±.03 | .84–.95 | .05–.16 | .09–.24 | .25 | .12 | .04 |
| Canvas | FABRIC 8 (structures) | .56/.54/.43 ±.08 | .90–.98 | .02–.10 | .08–.58 | .35 | .10 | .10 |
| Glass | GLASS 9 | .24/.30/.33 ±.04 | .10–.30 | .70–.90 | .10–.40 | .20 | 0 | .06 |
| Asphalt | ASPHALT 5 | .33/.33/.32 | .84–.95 | .05–.16 | .09–.42 | 0 | .06 | .14 |
| Roof tile | ROOFTILE 4 | .50/.34/.28 | .75–.92 | .08–.25 | .08–.52 | .20 | .06 | .14 |
| Soil / rock | 10 / 11 | .44/.38/.30 and .50/.49/.46 | .82–.98 | .02–.18 | to .50–.55 | 0–.10 | 0–.06 | .12 |
| Plain | PLAIN 0 | Free | Material `_Gloss` | | Not clamped | | | |

PLAIN also carries rings, markers, decals and emissive parts, so the library leaves it alone. New world assets should use a master kind, not PLAIN.

**How the shader applies it** (`SE_MasterMaterial`, after the surface map and before weather):
1. Smoothness is clamped into the class's range, so a bought pack's glossy concrete and a code box's matte concrete catch the sun the same way. Rain still raises gloss on top.
2. Albedo luminance passes a soft ceiling: a knee at 80% of the ceiling, with the hue kept. Over-bright pack textures and near-white generated walls are pulled into layer 2 (§3). A floor lifts crushed blacks.
3. **Grime:** walls darken toward the soil colour (x .62/.56/.48) over the lowest 1.6 m, fading out by 3 m. The edge is broken by noise so it is never a ruled line. Flat surfaces take no grime.
4. **Top dust:** up-facing faces pale slightly toward dry dust .58/.54/.47.
5. **Stains:** broad world-space value stains, about 6 m and 1.5 m, so no two walls are the same flat value.
6. **Wood** gets procedural grain along the board.

**Cost:** a few ALU and two uniform arrays. Nothing per instance, no texture fetch and no new pass. `-perf-off master` turns it off for A/B captures.

### 5.1 Wear and grime, authoring side

These apply on top of the shader, through Blender bakes into vertex colour or the atlas.
- **Ambient occlusion:** baked per vertex (`se_skin`, `se_atlas`) at .35–.62; `ground_ao` on anything that stands on the ground.
- **Wear is earned:**
  - edges and corners of painted metal lighten toward bare steel .46/.48/.47 in a narrow band (`se_atlas` edge wear);
  - handles, steps, track guards and door edges wear most;
  - flat panels stay painted.
- **Grime gradient:** the lower 20–30% of vehicles and buildings dirties, as baked. The shader's grime band adds to it for code-built geometry, which has no bake.
- **Soot and scorch** only where something burned: ruins, damage stages s1–s3, wrecks. Wrecks are burnt dark, desaturated and warm-rusted, never near-white.
- **Damage stages** keep the material classes: exposed rebar is painted metal at dark value; broken timber is wood.

### 5.2 Edge treatment

- **Every hard edge is chamfered or bevelled.** About 2–4% of the part's size, at least 5 cm at true scale, so it catches a highlight.
- **Normals:** weighted normals on bevelled parts. Split normals at 30–40° on rock and rubble (rocks use 38°).
- **No knife-edge, zero-thickness parts** on structures: walls, parapets and fences have real depth.
- **Code-built boxes** (MeshKit) have no bevels. They are allowed only below the detail LOD, or as filler hidden by authored parts. A box that is a primary read at close zoom fails the audit.
- **Silhouette edges** should be broken where real things are broken: parapets, roof clutter, sandbag tops and ragged ruin tops (ruins `organic_profile`). Not stepped bricks and not ruled lines.

## 6. Detail density per zoom

The camera distance is `rts.Distance`, in map units. The pixel figure is the smallest feature worth modelling at that zoom: anything smaller is cut from that LOD, not left to shimmer.

| Zoom | Distance | What the player sees | Smallest feature | Geometry | Textures and surface |
|---|---|---|---|---|---|
| Close / low | Under 3 | A squad, a building's front | About 10 cm | LOD0. Bevels, bolts, door frames, sandbag courses, track links (40 a side), soldier variants. | Atlas or photo detail, relief normals, procedural grain |
| Tactical | 3–8 | A base, a battle line | About 30 cm | LOD0/LOD1. Roof clutter, wheels, gun barrels and windows as dark recesses (not frames). | Surface maps soften one mip notch (`_SE_DetailSoft`). No pixel-level sparkle. |
| Operational | 8–26 (to 52 for units) | Several bases, an army | About 1 m | LOD1/LOD2. Masses and roofs only. Infantry as simple figures carrying 45% of the team colour. Trees as impostors. | Value and hue only; stains and grime read as tone |
| Strategic | Over 26–60 | The map | About 4 m | Merged LODs (≤ about 500 triangles a vehicle), badges, territory | Flat colour; the land carries the read |

Rules:
- **One detail level per zoom across all sources.** A bought-pack photo prop with 2 cm texture detail beside a flat code box at the same zoom is the mismatch the user saw. Either the photo is softened (master stains, one mip notch) or the box gets authored detail.
- **Budget:** a close tank is about 21k triangles; vehicles' far tiers about 500.
  - Buildings: about 2–7k at s0, about 1–2.5k at `_lo`, about 250–550 at `_lod2` (`BuildingStats.txt`).
  - Trees: 550–900 at LOD0 and 8 for the impostor.
  - A new asset that is more than 1.5x its class's budget needs a reason.
- **Instancing is non-negotiable:**
  - no per-object GameObjects, materials or lights;
  - everything goes through `InstanceBatch` / `GpuCulling` with authored LODs;
  - the target is 8,000 units, 4,000 buildings and 8 players at 30 FPS or better.

## 7. Checklist for a new or reworked asset

1. Is it modelled at true scale against a 1.75 m soldier and the tank (§4)?
2. Is every surface on a master kind (§5), with the albedo inside its band?
3. Is team colour a marking within the area limits (§2.2)?
4. Does it sit in the right brightness layer (§3)?
5. Are edges bevelled and wear baked where it is earned (§5.1–5.2)?
6. Is each LOD's detail matched to its zoom (§6), and within the triangle budget, instanced?
7. Has it been captured in game at close, tactical and operational zoom (`node tools/fb-shots.mjs --scenario=art`) and looked at beside its neighbours, not alone?
