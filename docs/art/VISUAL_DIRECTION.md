# Visual direction: models and animation

- **Owner:** art agent (models and animation). **Started:** 2026-12-12.
- **Builds on:** [WORLD_VISUAL_PASS.md](../WORLD_VISUAL_PASS.md) (lighting, grade, terrain and architecture atlases), [HANDOFF_UI.md](../HANDOFF_UI.md) (mood, palette, glow limits), [gameplay-overhaul/VISUAL_DESIGN.md](../gameplay-overhaul/VISUAL_DESIGN.md) (rings, accents, silhouettes) and [gameplay-overhaul/BASE_VISUALS.md](../gameplay-overhaul/BASE_VISUALS.md).
- **Companion docs:** [CATALOG.md](CATALOG.md) (every asset, its grade and the progress log) and [ANIMATION.md](ANIMATION.md) (the clip contract and GPU animation format).

## 1. The bar

**Style (user decision, 2026-12-12): stylised realism**, in the manner of Iron Harvest, Northgard and Company of Heroes 3: believable proportions and materials, shapes only slightly exaggerated for readability, strong silhouettes from the top-down camera. Not toy-like. Models are built as real parts in Blender (continuous skinned bodies, bevels, weighted normals), looked at in the viewport and in game after each step, and judged against those references, never against the previous version. No bought asset packs; Poly Haven (CC0) textures and HDRIs are allowed.

Reference points: Company of Heroes 3 (grounded troops that react, cover, crawl and die believably; vehicles with weight), Iron Harvest (chunky, readable silhouettes and painterly wear), Total War (thousands of individuals, none in lockstep). The game is a grounded modern military RTS, viewed from above under an overcast-temperate daylight grade.

What "AAA" means here, in order of importance:
1. **Readable first.** Every unit type is identifiable by silhouette alone at the operational zoom (camera distance 26 to 52) and by role at the close zoom (under 26). A player never has to hover to tell a tank from an IFV, or an anti-armour team from riflemen.
2. **Weight and intent in motion.** Nothing slides, pops or moves in lockstep. Men brace, flinch, take cover and fall; vehicles pitch when they brake, rock when they fire and squat when they accelerate.
3. **Material honesty.** Painted steel looks like painted steel (edges worn to dark metal, dust on lower hulls), fabric is matte, glass and optics catch the sky. Wear is earned, not uniform noise.
4. **Cheap at scale.** Everything above must survive 8,000 units and 4,000 buildings at 30 FPS. Detail goes into silhouette and vertex colour first, triangles second, and never into per-unit objects.

## 2. Scale and proportions

- **World scale:** 1 map unit is 25 m (`WorldScale.MetresPerUnit`). A soldier is 1.75 m (0.07 units). Vehicles are modelled in shared local units and drawn at `WorldScale.Vehicle` (0.235).
- **On screen:** at the close zoom a man is roughly 20 to 45 px tall at 1080p; at the operational zoom he is a handful of pixels. Design for those sizes, not for the Blender viewport.
- **Infantry proportions (stylised realism, revised 2026-12-12):** real anthropometry first (shoulder joint at ~0.78 of the height, a short neck, arms that reach the handguard with a bent elbow), then a light stylisation: head ~1.1x, hands and boots ~1.1x, weapons and kit one size up. The 2026-11 figure (head 1.22x on a low-shouldered, long-necked box body) read as a toy; do not go back to it.
  - one continuous clothed body shell smooth-skinned to the rig (two bones per vertex), never limb segments with joint caps; the torso carries the kit (plate carrier, pouches, pack) as large, simple masses fitted to the body;
  - role props are oversized and placed on the silhouette edge, where they read from above: the AT launcher tube over the shoulder, the mortar tube on the loader's back, the engineer's tool and hard hat, the Exo's back pack and helmet visor.
- **Vehicles:** true-to-type proportions, with the features that read from above exaggerated by 10 to 20 %: gun barrel length, turret size relative to hull, track width, wheel count and spacing, engine deck grilles, roof hatches. A tank's gun must overhang the hull nose; an IFV's turret must be clearly smaller than a tank's.
- **Aircraft:** top-down plan shape is everything: wing sweep, twin tails, engine pods, rotor discs. Exaggerate wingspan slightly (5 to 10 %) and keep fuselages slim.
- **Buildings:** storey height 3 m (`WorldScale.Storey`), doors 2.25 m. Roofs are the primary read: each facility type gets a unique roof shape and roof clutter (vents, AC units, tanks, antennas) because the camera mostly sees roofs.

## 3. Silhouette rules

1. **Top-down first.** Judge every model from the game camera's pitch (45 to 52 degrees) and from straight above. The plan outline must be unique per type.
2. **Three masses.** Every unit reads as at most three primary masses (tank: hull, turret, gun; soldier: legs, torso with kit, head with helmet). Secondary detail must not break the primary outline.
3. **Negative space.** Keep gaps where the eye uses them: between a soldier's arms and torso when aiming, between road wheels, under a truck bed, between rotor blades.
4. **Role tells sit on the outline:** weapon length and angle, launcher tubes, antennas, dozer blades, missile boxes, radar dishes.
5. **No noise at distance.** Details smaller than about 2 px at the zoom where the LOD is used are removed in that LOD, not left to shimmer.

## 4. Palette

The image grade is cool in the shadows, warm in the highlights and desaturated (-5 to -15). Models must sit inside it.

| Use | Values | Notes |
|---|---|---|
| Faction uniform and paint | Instance tint over near-white palette entries (`paint`, `cloth`, `uniform`) | The palette entry is a multiplier: keep it at 0.85 to 0.95 so the tint controls the colour. |
| Secondary plates and kit | 0.58 to 0.75 of the paint value | Two-tone break-up on hulls and webbing without a second colour. |
| Dark fittings, guns | 0.20 to 0.32 neutral | Never pure black: albedo below about 0.12 crushes under the grade. |
| Bare and worn steel | 0.45 to 0.55, slightly cool | Edges, tools, track pins, barrel muzzles. |
| Rubber, boots | 0.13 to 0.17 | |
| Wood | (0.42, 0.31, 0.20) | Stocks, crates, ammo boxes. |
| Skin | (0.80, 0.62, 0.48), surface SKIN (never tinted) | Vary per soldier at runtime if possible; never let the faction tint reach skin. |
| Glass and optics | Cool cyan-blue (0.20 to 0.36, 0.48 to 0.69, 0.58 to 0.76), surface GLASS | Carries the sky Fresnel; reads as "alive" equipment. |
| Emissive accents | At most 1.2 HDR unless a glow is wanted (bloom threshold 1.35) | Autonomous units' lenses, beacons. |
| Blight | Desaturated sick olive, bruised purple, bone; wet surfaces darker | Never in the faction team hues. Bioluminescent sacs may glow (≤1.2). |

## 5. Team colour placement

- **Where:** a small number of large, top-facing areas, consistent per class, so ownership reads at every zoom without turning units into toys.
  - Infantry: helmet or cap, and shoulder pads (the `SoldierTeam<r>` overlay). Nothing else.
  - Tanks and tracked vehicles: a turret roof band or panel and the hull's upper glacis or side-skirt stripe (the `*Trim` overlays). The gun stays neutral.
  - Wheeled vehicles: roof panel and door or cab panels.
  - Aircraft: wing-top roundel panels and the tail fin.
  - Buildings: a roof band and a door panel (existing recipe convention), the roof emblem plate on authored buildings.
- **How much:** 8 to 15 % of the visible top-down area for units, 3 to 6 % for buildings.
- **Implementation:** team areas are separate overlay meshes, or palette keys that the renderer multiplies by the team colour (`team`, `trim`). The body takes the faction uniform or paint tint. Never bake a team hue into vertex colour.
- **Far zoom:** below the detail LOD, the simple figure or low LOD carries a 45 % blend of the team colour on the whole body (existing `AddSimpleFigure` behaviour). Low LODs must keep a team-coloured region if they are drawn with a trim overlay.

## 6. Materials (surface kinds)

`SurfaceKind` (uv1.x) selects the material response in `SE/InstancedLit`: PLAIN 0, CONCRETE 1, BRICK 2, SHEET 3, ROOFTILE 4, ASPHALT 5, ARMOR 6, RUBBER 7, FABRIC 8, GLASS 9, SOIL 10, ROCK 11, FOLIAGE 12, SKIN 13.
- Units use ARMOR (6) and FABRIC (8): these get the photographic unit materials (`UnitArmor`, `UnitFabric` with roughness), the relief and the cool rim. Use them for every painted or cloth surface so units share one material language.
- GLASS (9) for windows, optics and lenses (sky Fresnel). SKIN (13) is exempt from the instance tint: use it for skin and for anything that must keep its own colour (lenses with `glow`, hazard paint).
- Do not invent new surface kinds without a request to the world agent (the shader owner).

## 7. Wear and storytelling

All wear is baked into vertex colour, so it costs nothing at runtime. For modelled assets (se_skin.py) a Cycles bake writes palette colour x ambient occlusion (seeing every other part, e.g. under the helmet and the carrier) x a grime gradient (dust mixed in toward the ground) into a per-vertex colour; each material's `se_ao` and `se_grime` set the strength:
- **Ambient occlusion:** already ray-traced per vertex. Keep `ao_strength` 0.35 to 0.62; vehicles use `ground_ao` so lower hulls darken.
- **Edge wear:** on convex edges of painted armour, lighten toward bare steel (a narrow band). Add as an exporter option driven by edge convexity, not by hand-placed geometry.
- **Grime gradient:** lower 20 to 30 % of vehicles and buildings darken and shift toward the soil colour (dust, mud); infantry boots and trouser cuffs likewise.
- **Damage states** (buildings already have s0 to s3 stages): scorched vertex colour around breaches, exposed rebar and timber in a darker palette, missing roof panels. Wrecks are burnt (dark, desaturated, warm-tinted rust), never the near-white tint.
- **Geometry, not texture:** with no per-asset textures, story details are small modelled parts that change the silhouette: stowage (jerry cans, crates, tarps, spare track links) on vehicles, sandbags on positions, antennas.

## 8. Readability by zoom

| Zoom (logical camera distance) | What the player must read | Asset expectations |
|---|---|---|
| Close (< 10) | Individual actions: aiming, reloading, kneeling, prone, dying; vehicle details | LOD0. Full clip set, hands on weapons, wear and stowage visible. |
| Battle (10 to 26) | Squad posture (moving, firing, in cover, pinned), vehicle type and facing | LOD0 inside the quality tier's full-detail distance, LOD1 beyond. Pose silhouettes must differ clearly (standing, kneeling, prone). |
| Operational (26 to 52) | Unit class, owner, formation and facing | LOD1 or LOD2. Simple figures (2 to 4 per squad) with gait bob; whole-vehicle low LODs; buildings `_lo`. |
| Strategic (> 52) | Ownership and army mass | Icons and glyphs (UI), lowest LODs or impostor marks. |

## 9. Level-of-detail budgets

Triangle budgets per LOD (guidance; justify exceptions in CATALOG.md):

| Class | LOD0 | LOD1 | LOD2 |
|---|---|---|---|
| Soldier body incl. weapon (+ team overlay) | 3,200 to 4,500, at most ~2,600 vertices (+ 150 to 400) | 1,100 to 1,500 (+ 50 to 130) | 400 to 550 (+ 20 to 50) |
| Blight creature, small to large | 1,500 to 9,000 | 30 % of LOD0 | 8 to 10 % of LOD0 |
| Tank hull, turret and gun (total) | 4,000 to 7,000 | 1,200 to 1,800 (one mesh) | 250 to 400 (one mesh) |
| Wheeled vehicle | 3,000 to 5,500 | 900 to 1,400 (one mesh) | 200 to 350 |
| Aircraft | 3,000 to 6,000 | 900 to 1,500 | 200 to 350 |
| Building stage | 4,000 to 20,000 | 20 to 30 % | 5 to 8 % (roof and walls box) |
| Tree | 600 to 1,800 | 150 to 400 | cross-card 8 to 16 |
| Prop or wreck | 200 to 1,500 | 30 % | — |

- **Why the soldier budget rose (2026-12-12):** the rigged LOD0 is only drawn inside the quality tier's full-detail distance, its cost there is per vertex (two-bone skinning), and a continuous shell with fitted kit needs the triangles to hold its silhouette. LOD1 and LOD2 are decimated from LOD0 with weights and colours carried, so far squads cost about what the old figure did.
- **Naming:** `<Name>.bytes` is LOD0, `<Name>_lod1.bytes` and `<Name>_lod2.bytes` the lower levels. Existing names stay valid (`ArmoredCarLo`, `TreeFirLo`, `Bld_*_sN_lo`, `Horde_<X>0/1/2`); `ModelLibrary.GetLod(name, level)` resolves new and legacy names and falls back to the next higher level.
- Low LODs of articulated vehicles are a single merged mesh in the default pose (turret forward, gun level, wheels baked in), so the far draw is one instance per vehicle.
- Every LOD keeps the same origin, facing and footprint, and keeps the team-colour overlay region where one is used.

## 10. Animation direction

The full contract is in [ANIMATION.md](ANIMATION.md). Principles:
- **No lockstep:** every man has his own cadence, reaction delay, idle variant and height (already seeded per figure); clips start at per-man offsets.
- **Anticipation and follow-through:** kneeling drops the hips before the knee lands; a death has a hit frame, a buckle and a settle; a tank gun recoils fast and returns slowly while the hull rocks back and settles over about a second.
- **Contact:** feet plant (gait phase follows distance covered), hands stay on the weapon (IK in the bake), knees and elbows touch the ground in prone and kneel.
- **Amplitude for the zoom:** motions must be visible at 20 to 45 px. Recoil, flinches and hit reactions are larger than real (about 1.5x); idle motion stays small and slow so a resting squad reads as calm, not twitchy.
- **Variety where it shows most:** deaths (4 or more variants), idles (3 variants), firing stances (standing, kneeling, prone), cover behaviour.
- **Everything on the GPU:** baked bone matrices sampled per instance; transitions by a short per-instance crossfade; no per-unit Animators, GameObjects or materials.

## 11. Review procedure

Each round, for every changed asset:
1. Render Blender previews (tools/blender/preview_models.py style): game pitch (about 48 degrees) at three distances matching close, battle and operational zoom; straight top-down; a three-quarter close-up. For animated assets, a contact sheet of key frames for each clip.
2. Check the outline against sections 2 and 3, the palette against section 4, team colour against section 5 and triangle counts against section 9.
3. Record the grade and the notes in CATALOG.md. Grades: **A** (meets the AAA bar), **B** (good, minor issues), **C** (functional, clearly below the bar), **D** (placeholder or broken).
