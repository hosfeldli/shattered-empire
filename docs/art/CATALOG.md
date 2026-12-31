# Visual asset catalog

- **Owner:** art agent. **Started:** 2026-12-12. Since the 10-agent cap, the art lead works inline (no subagents).
- **Bar and grades:** [VISUAL_DIRECTION.md](VISUAL_DIRECTION.md). **A** meets the AAA bar, **B** good with minor issues, **C** functional but clearly below the bar, **D** placeholder or broken. Animation contract: [ANIMATION.md](ANIMATION.md).
- **Paths:** models are `unity/Assets/ShatteredEmpires/Runtime/Resources/Models/<name>.bytes` (SEM1 meshes; SEA1/SEA2 bone animation). "Procedural" means built in C# at startup (`MilitaryMeshes.cs`, `WorldMeshes*.cs`, `VegetationMeshes.cs`, `HordeMeshes.cs`, city recipes). Asset Store ("Workshop") media is git-ignored and is not used for models.
- **Triangle counts** come from the SEM1 headers (2026-12-12). LOD column: `—` means only LOD0 exists; `lo` is the legacy level 1.
- **Review renders:** `tools/blender/preview_models.py` (contact sheet, Workbench, vertex colour) and `preview_buildings.py`.

## Summary (2026-12-12, first catalog round)

| Domain | Assets | Typical grade | Biggest gaps |
|---|---|---|---|
| Infantry | 7 rigged roles (+ team overlays), simple figures, procedural fallback | B+ (2026-12-13: atlas kit, faces, hands, per-man variety) | Remodelled as continuous smooth-skinned soldiers with real kit (see Infantry). 2026-12-13 final: LOD0 under 4,500, camouflage helmet covers with a team band, gaits locked without skating. |
| Ground vehicles | 20 authored hulls/parts (all types since round 2), merged `_lod1/_lod2` for every type | B | Little stowage or wear on the older hulls; LODs authored but not yet drawn (client-perf request). |
| Aircraft | Warthog, Bomber, Helicopter, Rotor, ReconDrone, StrikeDrone, all with LODs (all on the atlas since 2026-12-13) | B | No team panels on aircraft (no trim overlay path). |
| Buildings | 21 building keys × 4 destruction stages, 5 base pieces, 23 defense parts | B | `_lod2` on every stage, `_lo` over 1,400 tris; base/defence `_lod1/_lod2` (round 2). |
| Blight | 10 creatures and the hive (Leaper, Bloater, Screamer, Heart added in round 2), 3 LODs each, GPU motion in HordeLit | B | Motion reviewed by reading only (no Play Mode); see the progress log. |
| Props and vegetation | 4 tree species (+ Lo, cross-card `_lod2`), 3 bird poses, 8 typed wrecks (+ `_lod1`); ruins, debris, projectiles procedural | B- | Oak/poplar and the wrecks await world wiring; ruins and defence props still code-built. |

Priority order for remodelling: (1) infantry motion and model, (2) Bomber and the procedural-only vehicles, (3) trees and wrecks, (4) LOD coverage everywhere, (5) building `_lod2`.

## Handoff: outposts as mini-bases (outpost agent, 0.8.1, 2026-12-13; read first for outposts)

User: "improve the outpost designs since they are supposed to be mini-bases". Before captures in `D:/Projects/se_scratch/shots/outposts/before_*.png` (fresh, tier 2 and 3 with plots, hp 40 / 20, RTS beside the main base). **Not yet seen in game**: the editor was held for the trailer, so the new models, yard, mast array and ruin are unverified and uncompiled by me (the lead runs the compile); Blender `D:/Projects/se_scratch/outpost/bl_*.png`. Old models are backed up in `D:/Projects/se_scratch/outpost/backup/`.
- **What an outpost is** (server/sim/actionOutposts.js, unchanged): the `fort` field structure, radius .45, levels 1-3 are its tiers (one build plot per tier; militia, scout buggies from tier 2, an engineer and radar at tier 3). Plot facilities are ordinary depot / power_plant / barracks buildings (`b.outpost`, client `OutpostId`) at map bearings 0 / 120 / 240 from the fort's yaw, about 1.3 out.
- **Models** (`build_defense_bodies.py d_fort(tier)`, makers in build_buildings.py run tiers 1-3): `Bld_fort` (tier 1), `Bld_fort_t2`, `Bld_fort_t3`, all four stages plus `_lo` / `_lod2`. Every tier keeps the tier-1 contract (five rampart walls, the command post's two walls, mount .19, plate, roof mark); only the flag moved, to (-.114, -.245) off the gate track. Gate face at Blender bearing 240 opens toward the second plot; the faces at 60, 180 and 300 look onto the free ground between plots.
  - Tier 1, forward outpost: earth banks with sod, low HESCO cells (earth-capped), sandbagged MG pits with tripod MGs at the corners, a half-buried command post with a bagged blast wall, bell tents, a jeep, crates and drums, a whip antenna with guys and a field radio, a raised boom gate with a bagged sentry post, concertina wire on the three free faces.
  - Tier 2, fortified: taller HESCO, concrete drum bastions with hooded slits, a buttressed command post with a battered footing and a blast porch, a Nissen billet, a timber gate tower with a searchlight, a lattice comms mast, a supply dump under a net, outside a bagged vehicle bay with a scout buggy and a supply stack.
  - Tier 3, stronghold: concrete-capped HESCO, bastions roofed as casemates with cupolas, a radio annex with whips, the radar mast (Blender FORT_MAST (.14, .2425), 0.50 tall), a generator, floodlights, concrete gate pillars with open steel leaves and a T-wall chicane, a netted vehicle bay and a fuel tank.
  - Damage: hand-placed blasts (command post and a bastion at s1; the post caves in, two bastions, the supply corner and the mast at s2); s3 is a rubble mound over the post, spilled HESCO, a knocked-out gun, scorch and (tier 2+) the fallen mast.
  - Triangles (full/_lo/_lod2), s0: 6,796/2,334/542, 7,836/3,728/626, 9,096/4,428/796; s3 7,880 / 9,278 / 9,564 (old fort: s0 5,792, s3 8,804). `Def_fort` (+`_lod1/_lod2`, construction sites) are re-copied from the new `Bld_fort_s0`.
- **Client:**
  - `StagedModels`: keys `fort_t2`, `fort_t3` appended; `StagedKey("fort", tier)` picks the tier model, falling back to tier 1. `AuthoredDefense` passes the outpost's level and records where it drew it (`outpostSpots`).
  - `UpgradeKit` MountMast: the radar array, rotator and red beacon now sit on the modelled tier-3 mast (placed like a layout record from the fort's centre), and are dropped from damage stage 2 (the mast falls). The old code mast (a box post and a plank dish) is gone.
  - New `CityRenderer.Outposts.cs` (called from `BasePresentation.FieldStructurePad`): the compound ground in the base yard language (SEBaseYard flag bits): trodden gravel to r 1.08 (tier 1) or 1.9 (tier 2+, the plot ring) with a ragged edge, weathered concrete under the walls breaking up at .44-.70, and a ring track at r .76 (gravel at tier 1, a concrete lane from tier 2). Plot facilities take a lane from the ring track with a gravel forecourt instead of a path to the nearest base, and skip the town parking lots (`ParcelExtras`). The outpost's own supply track to the nearest base starts at its ring.
  - Destroyed outposts: the action RTS drew no ruins at all; `ComposeOldWorld` now draws a "fort" ruin record as the tier's s3 at the last drawn spot (tile centre after a reconnect) on a scorched yard.
- No footprint, collision, server or gameplay change.

Still short / next:
0. Verify in game (stronghold showcase on a free port; fieldBuild `fort`, `upgradeBuilding`, `outpostBuild`; scripts in `D:/Projects/se_scratch/outpost/`): the radar array must sit on the mast top (MountMast mirrors x like a layout record), and the yard / ring / lanes lifts must not fight the base ground. Take the `after_*` captures.
1. Plot facilities are full base buildings on their base plinths and can overlap the fort's outer bank when the plot sits on the inner ring (seen on a tier-2 outpost: the power plant's cooling towers by a bastion). That is placement (actionOutposts.plotSpot) and collision, not art; compact plot variants would need their own footprints.
2. The fort head (casemate cupola) still floats over the caved-in command post at s2 (the defences' known issue: heads have no damage stages).
3. Tier 3 at 9.4 k is the heaviest building s0; its `_lo` (4.4 k) is drawn beyond ModelLoDistance.

## Handoff: unit-art final polish (2026-12-13, unit art lead; read this first for infantry, aircraft and wheeled vehicles)

Nothing is half-written. No claims are held, the editor lock is released, and my showcase server (port 8111) is stopped. Scratch: D:/Projects/se_scratch/art3/ (helpers cap/fresh/start/recompile.sh on port 8111; `measure_gait.py` measures planted-foot travel per gait clip; `tris.py` counts triangles per soldier part). Backups of every model and atlas layer replaced this round: `art3/backup_soldiers/`, `art3/backup_models/`, `art3/backup_atlas/`. Captures in D:/Projects/se_scratch/shots/art/ (`u3_*`).

**Done (all checked in game):**
- **Helmets (user decision): muted gear, team on a band.** Combat and SF helmets wear a camouflage cloth cover (new palette keys `cover`/`cover2` on the Infantry atlas camo, soft folds, a tied-off tail at the back, an inward lip instead of the inner shell). The team overlay (`SoldierTeam<r>`) is now only a narrow elastic band above the brow plus a recognition patch on the crown (`se_soldier.shell_band`, `crown_patch`; team palette .85). Militia cap: camouflage cloth with a team cap band. Engineer hard hat: olive drab (`hardhat` key) with team reflective tape round the crown and along the ridge. Exo: armour-paint helmet with a team band and a fore-aft crown stripe. Team LODs use gentler ratios (`TEAM_LOD_RATIO` 1/.6/.35) and the simple figure keeps them (`SIMPLE_TEAM_RATIO` .3). Before: `u3_before_inf_battle_0.png` (blue balls), after: `u3_after_inf_close_crop.png`, `u3_after_red_crop.png`, `u3_after_rifles3_crop.png` (two teams; red and blue read as small crown/band marks, the rings carry the rest), Blender `u3_helmet_a.png`, `u3_helmet_b.png`.
- **Run skating fixed, every gait locked by its own travel.** Measured: the run's planted foot swept +-.29 out of the leg's reach (IK miss .094) and the clip covered 1.38 rig units per loop against the shared .056 map-unit lock (walk ran 32 % fast, walk_aim 60 %). Now (build_soldiers.py): all gaits keyed every frame (constant planted-foot speed, verified per frame), hips vault over the stance leg by what the straight leg needs (`LEG` .398; IK miss 0 for every gait), run is a 22 % contact with a flight phase (+-.15 sweep), retreat likewise. `SoldierRig.Travel(clip)` holds each clip's ground per loop (walk .607, walk_aim .5, run 1.364, dash 1.35, retreat 2.727, crawl .28); `UnitRenderer.AddRigged` plays each clip one loop per travel x the man's build (`RigCycleUnit` .8; replaces the per-man cadence factor, DashLock and CrawlLock in that path); `figRig` wraps after 256 turns so the scaled phase never jumps. Documented in ANIMATION.md (gait lock note). Not verifiable in stills; checked by measurement in Blender.
- **Soldier LOD0 budget met:** body + team triangles per role: rifleman 4,434+50, engineer 4,010+44, militia 3,338+28, SF 4,170+50, exo 3,992+44, AT 4,170+50, mortar 4,362+50 (was up to 5,958+384). Cuts: head decimate .13, body shell collapse .6 after the kit is fitted, 4x4 fingers, 8x6 palms, 10-sided boots without bevel, vest and belt outer face + rim only, single-sided glasses and scarf, smaller eyes/ears/knee pads, helmet without inner shell.
- **Helicopter:** stepped tandem canopy as a faceted bubble with frame hoops and spines in dark tinted glass; rotor blades are lofted aerofoils (taper, wash-out twist, droop, swept light-painted tips) on a hub with grips, pitch links and a swashplate (Rotor 844 tris, SEM1). Re-baked. `u3_after_heli_crop.png` (before: last round's `v_heli_a_crop.png`, Blender `u3_heli_a.png`, `u3_heli_b.png`).
- **Glass and tyres:** se_atlas SPEC `glass` is dark tinted (.07, .095, .11; the shader adds the Fresnel sky), `rubber` dusty dark grey. The LOD0 `Wheel` (SEM1) is shaded radially by `build_military.tyre_colour`: dusty tread and lug faces, a dusty shoulder, a dark sidewall with a lighter lettering band. Before `u3_before_truck_crop.png`, after `u3_after_truck_crop.png`.
- **Re-baked on the atlas** (new glass/rubber): Carrier, ArmoredCar, CargoTruck, RocketTruck, AirDefense, Scout, FieldGun, Warthog, Bomber, Helicopter.
- **Drones on the atlas:** ReconDrone and StrikeDrone are SEM2 (grey air camouflage, a team deck panel / wing roundels; new layers in layers.txt), listed in ATLAS_MODELS.txt; `AtlasAir(Kind.Drone)` gives them the team marking colour. Before `u3_before_Drone_0.png` (all red), after `u3_after_drone_crop.png`.
- **Bomber LODs:** 634 / 260 / 110 (were 634 / 586 / 340), via a per-vehicle `lod` budget in build_atlas_vehicles.py. Drones 1,260/420/110 and 798/300/110.
- **Review in game** (`review` roster added to server stageScenario, dev-only): SP gun, IFV, launcher, AA truck, cargo truck, field gun (`u3_after_SpGun_0.png`, `u3_after_FieldGun_0.png`, `u3_after_Launcher_0.png`, `u3_after_AirDefense_0.png`, `u3_after_ArmoredCar_0.png`). All read as B: camouflage, wear, markings, tinted glass.

**Still open:**
1. Team readability now rests on the band/patch plus the rings; at operational zoom men read as dark figures with a small team dot. If players miss the old helmets, raise the patch size (`crown_patch` bounds) or the team palette, not the whole helmet.
2. Showcase `Follow(<server type>)` picks the wrong kind after a re-stage (`Follow("helicopter")` followed a truck); use renderer kinds (`Heli`, `Drone`). `Camera("battle")` with the contact-line follow stays at the operational distance. Both are showcase tooling, not game code.
3. A supply truck in the review drove into a ruined house (pathing/footprints, not art).
4. Walk cadence: with the true lock the walk plays faster (up to ~1.9 loops/s at the walk/run switch, `stride > .72`); a longer walk stride or a lower switch speed would calm it.
5. Blight on the atlas and shape polish of the older wheeled hulls remain (see the previous handoff).

## Handoff: unit-art round (2026-12-13, unit art lead; earlier round)

Nothing is half-written. No claims are held, and the editor lock is released. Blender live is on port 9876, with scratch helpers in D:/Projects/se_scratch/art2/: shot.sh (viewport), run_game.py (build soldiers into Models), cap.sh / fresh.sh / start.sh / recompile.sh (showcase on port 8103). Captures are in D:/Projects/se_scratch/shots/art/ (`u_*` from Blender, `v_*` and `rv_*` in game). Before/after pairs: infantry `r4_inf_crop.png` → `v_inf_b_crop.png`, `v_inf_d_crop.png`, `v_inf_e_mid.png`; kit `v_kit_b_crop.png` → `v_kit_d_crop.png`; operational figures `v_mid_before_crop.png` → `v_mid_after_crop.png`, `v_mid_after_crop2.png`; Warthog `v_jet_a_crop.png`; helicopter `v_heli_a_crop.png`; carrier `v_apc_a_crop.png`; aircraft scale `v_scale_a_0.png`, `v_scale_b_0.png`.

**Done (all checked in game):**
- **Infantry on the atlas.** Every body face now samples the Infantry layer (se_skin.export, the 'quad' layout), so the faction tint no longer reaches the kit.
  - Kit colours: coyote carrier, ranger-green pouches, olive webbing, near-black guns, dark brown boots. The bake adds pointiness edge wear (material `se_wear`).
  - Layer layout (build_infantry_camo.py): left half four-colour woodland; right half a fabric mottle (v 0–.5), scuffed paint with A = 1 for the team headgear (u .5–.75, v .66–1), the simple-figure team patches (A = 1 and A = .3) and white.
  - The team overlay is SEM2 too, so helmets show scuffed paint under the team colour. The helmet palette is darker (.7).
  - Faces are sculpted (brow, sockets with eyes, nose, cheekbones, lips, chin, hair, stubble region). The sphere is sampled at 48×32 and then decimated.
  - Gloved hands have four curled fingers, a thumb and a gauntlet cuff.
  - Boots are narrower and darker; they read as clown shoes before.
- **Per-man variety** (ANIMATION.md §4b): seeded by the snapped height-to-build ratio, with no instance data. Variant parts sit in the vertex alpha: glasses, goggles, rolled sleeves (skin forearms with a cuff), grenade pouches, bedroll, stubble, scarf, knee pads and pouch colour. There are also 6 skin tones, uniform fade and camouflage placement. Code: InstancedLit (`SE_Variant`, `SE_ManSeed`; shadow and depth passes too), UnitRenderer.AddRigged, and Casualties (seeded ratio).
- **Operational simple figure:** `SoldierSimple0` (287 tris) and `SoldierSimple4` (exo, 168) are the LOD2 posed in a walk stride, on the atlas (build_soldiers export_simple). MeshKit.Soldier and MeshKit.Mech load them. `UnitRenderer.SimpleFigureColor` passes the team colour (the headgear takes all of it, the uniform 30 %). The Emit job uses it too.
- **Barracks kit** (UnitRenderer.AddRigged / UpgradeKit):
  - armour is a heavier chest plate plus deltoid guards, all sitting on the carrier;
  - grenades sit proud of the belt;
  - the rocket is strapped behind the pack;
  - the floating marksman scope is dropped on the rig;
  - ghillie flakes are smaller and duller, and kept off the helmet top.
  - Review aid: `UnitRenderer.DebugKit = 32|64|128|1024` from an eval (0 in play).
- **Aircraft:**
  - se_atlas.bake `panels=` adds panel lines (Warthog, helicopter, bomber). The helicopter has team panels on its stub-wing tops.
  - Scale checked at battle zoom: the jet is about 1.7 tank lengths and the helicopter body about one, which is plausible.
- **Carrier (8×8 APC)** stowage: roof bins with lids, a tarp roll and kit bags, jerry cans at the ramp, a shovel and axe, tow cables, a commander's hatch with periscopes and a second antenna. Re-baked with LODs.

**Still short / next:**
1. **Soldier LOD0 is 4,450–5,960 triangles**, above the 4,500 budget (head 48×32 decimated, fingers). Trim it if profiling shows skinning cost: cut the head decimate to .14 and give the fingers 4 sides.
2. **Helmets still read as saturated team-colour balls** at battle zoom. A deeper fix is a cloth cover with a team band, which costs readability. Discuss with ui/lead.
3. **Helicopter canopy** is a pale flat glass block. Darken the se_atlas 'glass' spec (.18, .27, .32) and add frame bars, then re-bake every atlas vehicle (about 3 min each). The rotor blades look plank-like up close.
4. **Not reviewed in game this round** (Follow shots blocked by trees or missed): SP gun, IFV, trucks, field gun, drones. Bomber LODs are weak (lod1 586 against LOD0 634).
5. **Blight on the atlas was not attempted.** HordeLit is blight's shader, and the procedural motion data lives in the vertex streams.
6. **Wheeled vehicles' tyres** read as pure black blocks; lighter rubber with dust would help. Drones are still SEM1 and team-tinted.

## Handoff: texture-atlas round (2026-12-12, art lead 2; read this first for vehicles and the atlas)

**New: a texture-atlas material path.** Vertex colour can't carry camouflage, wear or stencils, so models may now sample a shared texture array:
- **Format SEM2** (`ModelLibrary.DecodeSem2`): SEM1 plus a 36-byte layer name in the header and a float2 atlas UV per vertex (u < -0.5 keeps that vertex on the vertex-colour path). SEM1 models are unchanged.
- **Layers:** `Runtime/Resources/Textures/UnitAtlas/<layer>.png`, listed in `layers.txt`, all 1024², linear, BC7, mipmapped, clamped (`se_atlas.write_meta`). ModelLibrary copies them into one `Texture2DArray` (`Graphics.CopyTexture`, bound globally as `_SE_UnitAtlas`). A mismatched layer logs a warning and its models fall back to plain vertex colour (white, never black).
- **Shader (InstancedLit, atlas branch):** `uv1.y` = layer + 1. RGB = baked albedo in vertex-colour space; the vertex colour still multiplies it. A = team mask: the instance colour multiplies only there. Tiling mode for buildings: on unskinned vertices, `uv0.y = -(tile+1)` repeats a tile of a 4 x 4 grid of 256 px tiles (8 px gutters; `se_atlas.export(..., tiles={mat: tile})`). Cost: one fetch per pixel, on atlas faces only; instancing, batches and materials are unchanged.
- **Renderer:** `UnitRenderer.AtlasVehicle(kind)` / `AtlasAir(kind)` (MergedLods.cs) switch the instance colour to `TeamMarking(team)` (the team colour, slightly desaturated) and skip the TankTrim/TurretTrim overlays and glacis plates. The autonomous tank keeps its emissive light strips.
- **Tools:**
  - `tools/blender/se_atlas.py` provides: Asset → object, culling of hidden faces, smart-project and pack, a Cycles bake (three-tone camouflage in drawn space, AO across all parts plus a ground plane, bevel-node edge wear, a dust and mud gradient, cavity grime, side streaks, team-mask boxes and discs) to one RGBA PNG, the SEM2 writer (part space = (drawn − origin) / scale), and LOD (join, drop small and thin islands, collapse to a triangle target, UVs carried).
  - `build_tank_atlas.py` builds the new tank.
  - `build_atlas_vehicles.py` re-bakes the builders' geometry for the other vehicles and aircraft (a table of parts, renderer transforms, running gear, markings and camouflage palette).
  - `ATLAS_MODELS.txt` lists the names `build_military.py` (and therefore se_lod) must skip.
  - Live driving: `BLENDER_MCP_TIMEOUT=2500000 node tools/blender/live.mjs code "VEH=['Ifv']; exec(open(r'D:/Projects/shattered_empires/tools/blender/build_atlas_vehicles.py').read())"`. A bake takes about 2.5–3 min per vehicle. Old SEM1 models are backed up in D:/Projects/se_scratch/art/backup_sem1/ and art/tank/.

**Done this round (all checked in game in the showcase):**
- **Main battle tank (C+ → B), remodelled in drawn space.**
  - Hull: long shallow glacis, sharp nose, sponsons, six skirt panels (the heavy front ones bolted), sprocket and idler, return rollers, driver's hatch and periscopes, headlight guards, tow cables, shackles, spare track links, jerry cans, fender boxes, two louvred engine grilles and an exhaust grille.
  - Turret: a wide wedge with bolted cheek modules, a slim mantlet, a gunner's sight, a cupola with periscopes and an HMG, a loader's MG, smoke dischargers and flank boxes. The bustle rack carries a tarp roll, bags and an ammo box; there is an antenna.
  - Barrel: same length (.80) and trunnion, so the muzzle flash is untouched.
  - Captures: before `old_tank.png` / `new_barrel.png` and `D:/Projects/se_scratch/shots/battle/r5_close_2.png`; after `tank_tex2.png` (Blender) and `atlas_close_crop.png` (in game).
- **Re-baked on the atlas with LODs:** IFV, autonomous tank, SP gun, APC, armoured car, cargo/rocket/AA trucks, scout, field gun, Warthog (grey), helicopter (dark green) and bomber (grey). The tracked vehicles also have split `Base/Top_lod1/2` (motion's MergedVehicle). In game: `r2_battle_cropL.png`, `r2_battle_cropR.png`, `r2_mid_0.png`, `r3_battle_crop.png`.
- **Aircraft scale:** the draw scale was already near true size (the Warthog is drawn 10.8 m long against a real 16 m). The oversized look was perspective: a jet at altitude is much nearer the eye. `AddAircraft` now scales each aircraft by its eye distance over the ground point's (85 %, clamped .4–1). After: the Warthog is about 1.5 tank lengths at battle zoom (`r2_battle_cropL.png`).

- **SP gun (C+ → B):** remodelled in drawn space (`build_tank_atlas.spg_hull/spg_turret/spg_barrel`). It sits on the new MBT hull with a tall armoured cabin: overhanging bustle, roof plates, cupola with MG, flank boxes, vision blocks, rear ammo door, air-conditioning box, smoke dischargers. The tube is slim with recoil cylinders, a fume extractor and a slotted brake, same length .86 (the muzzle effects are unchanged). In game: `r4_spg_crop.png`; Blender: `spg_geo_34.png`, `spg_geo_side.png`.
- **Infantry camouflage:** `se_skin.export(..., atlas=(layer, keys, scale))` writes SEM2 where faces of the listed palette keys (`uniform`, `uniform2`) sample layer `Infantry` (a generated 1024² woodland pattern, `tools/blender/build_infantry_camo.py`) by box projection of the rest pose. Everything else, including the team overlay, keeps the vertex-colour path, and the vertex colour (AO, grime) still multiplies. The uniform no longer takes the faction tint; the helmet overlay carries the team. In game: `r4_inf_crop.png`.

**Still short / next, in order:**
1. **Per-man variety** (kit and skin tone; needs an instance channel or mesh variants), real hands, the barracks upgrade plates, and the operational simple figure: all untouched. The camouflage pattern is only legible at the closest zoom; the tone carries it beyond that.
2. **Polish the IFV, wheeled vehicles and aircraft shapes.** They are re-baked builder geometry.
3. **Shape polish** on the re-baked builder geometry (IFV, the wheeled vehicles, the aircraft are B-/B shapes with B+ texture), plus real hands, the barracks upgrade plates and the operational simple figure (all untouched this round).
4. **Optional per-faction paint:** all factions now share one camouflage, so ownership is the markings only. A second layer per vehicle, picked per owner, would need an instance channel.
5. **UV packing** leaves about 30 % of each layer empty, and tank LOD2 tears a little at the turret (fine at operational size).

## Handoff: trenches and fieldworks (trenches agent, 2026-12-13; read first for trenches)

Goal: engineer-dug trench lines that read as dug-in WWI/WWII earthworks (CoH3, Iron Harvest) at close and battle zoom. Server data, protocol and gameplay are unchanged; all presentation. Captures: `D:/Projects/se_scratch/shots/trenches/` — Blender kit `bl_kit_v1.png`; in game (synthetic finished network laid client-side through the showcase, harness `D:/Projects/se_scratch/trenches/fake.cs` + `cam.cs`, hp via `hp.txt`): `r1_close_0.png`, `r1_battle_0.png`, `r1_detail_0.png`, `r1_men_0.png` (low angle), `r1_men3_*.png`, and under artillery fire with mixed damage `r2_battle_fire_*.png`, `r2_close_*.png`. No true before exists (the old look was swept bands plus box sandbags/posts and the code coil; see `D:/Projects/se_scratch/verify1117/v1117_trench_*.png`).
- **Kit** (`tools/blender/build_fieldworks.py`, headless: `run-headless.ps1 tools/blender/build_fieldworks.py <Models>`; live preview with `SE_PREVIEW=True`): `Fw_bags` (pillow bags, running bond), `Fw_planks` (board revetment on round posts), `Fw_sheet` (corrugated/rusty sheet on pickets), `Fw_duck` (duckboard), `Fw_wire` (concertina on screw pickets), `Fw_dugout` (timber-framed doorway, gas curtain, sheeted and bagged roof), `Fw_mgnest` (bagged horseshoe, MG on tripod, casings), `Fw_foxhole` (spoil ring, bags, dark pit), `Fw_spoil`, `Fw_debris` (split boards, snapped post, burst bags). SEM2 on the shared Base atlas (burlap 6, planks 7, corrugated 3, rust 9, earth 10), modelled at 10x map scale and drawn at .1; `_lod1/_lod2` from se_lod. 84-1408 tris LOD0.
- **Renderer** (`Runtime/Battlefields/TrenchRenderer.cs`): the swept cut keeps one mesh per 8x8-hex group; detail batches went from 3 to 11 (GPU-culled, LOD 12/26, max draw distance per kind: duckboards 32, revetment 45, wire 70; no shadows past 20 for thin pieces). Walls behind the revetment are dark wet earth so the line reads as a dark slot between lighter spoil banks; crest lumpy.
- **Traverses:** links zig-zag round fire bays (`TrenchNetwork.Zig`, softened square wave, .03 amplitude, zero at nodes). `TerrainView.NearestOnRun` applies the same offset, so troops stand in the bays drawn and the ground scar follows.
- **Set pieces per node (hash):** dugout in the rear wall (45 %), MG nest cut into the front parapet (35 %), listening-post foxhole beyond the wire (20 %); spoil heaps behind the parados; single wire belt (double on reinforced works). Reinforced works use sheet revetment and greyer bags.
- **Shellfire:** node hp (already sent) now keys the geometry in steps of 8. Damage lowers the parapet, knocks off bags, tilts and strips revetment, breaks duckboards and wire, and adds up to three cave-ins per arm (bank slumps into the cut, mud floor, `Fw_debris`).

Still short / next:
1. Infantry in a trench were not caught in a capture (the showcase squads kept moving); depth logic is unchanged (feet at ground + .004, duckboard tops ~+.0043), so check a held trench in a real match.
2. Banks stay brown under snow; the outer toe can show a sawtooth edge on lumpy slumps; planned-tape stays straight while the dug line zig-zags.
3. The defences' `Def_trench_post` is unused by the renderer; trench-to-defence joins are unchanged.

## Handoff: defences (defences agent, round 1, 2026-12-13; read first for defences, walls and turret heads)

Goal: field defences as stylised-realism fortification (CoH3 / Iron Harvest / Steel Division) that read their role at RTS zoom. Befores: `D:/Projects/se_scratch/shots/defences/before_*.png` (plain domes on blue-ringed pads, pale walls). Blender: `bl_v2_*.png`, `bl_heads_*.png`. In game: `def_*.png` (see the list at the end of this entry).
- **Where things are built now:**
  - Bodies, all 4 stages: `tools/blender/build_defense_bodies.py`. `build_buildings.py` execs it where `d_barricade` used to be, so `SE_ONLY` and partial builds work as before: `run-headless.ps1 tools/blender/build_buildings.py <Models> barricade guard_post bunker turret aa_battery city_turret fort sensor_post artillery_post repair_point`.
  - Heads, T-wall and trench post: `build_defenses.py`, Base atlas tiles, LODs through se_lod. The old Def_* bodies are no longer written there (`SE_BODIES=True` brings them back).
  - Construction sites and fallbacks: the `Def_<body>` meshes (and their `_lod1`/`_lod2`) are copies of the new `Bld_<key>_s0` (`_lo`, `_lod2`). Re-copy them after a body rebuild; the mapping is in the `dshot` notes below.
  - Old models are backed up in `D:/Projects/se_scratch/defences/backup/`.
- **Kit (build_defense_bodies.py, prefix `dk_`):**
  - `dk_bag` / `dk_bag_run`: pillow sandbags in running bond, jittered, with a firing gap option.
  - `dk_berm`: lumpy earth bank on an arc, open where needed, with sod tufts. It uses the new `se_buildkit.berm_band` / `Rec.berm`.
  - Obstacles and props: `dk_wire` (concertina coil on pickets), `dk_hedgehog`, `dk_tooth` (dragon's tooth), `dk_stakes`, `dk_ammo`, `dk_shells`, `dk_casings`, `dk_drum`, `dk_jerry`, `dk_net`, `dk_plate` (the rank-bar plate on a stake).
  - Ruin helpers: `dk_spill` (burst bags), `dk_gun_wreck` (slewed, drooping barrel and a torn shield), `dk_scorch`.
  - The `_Raw` adapter lets the kit draw inside `ruin_extra`.
  - `Rec.keep_detail_bevels` (opt-in, se_buildkit) keeps small parts bevelled in the damage stages, so bags don't turn into bricks at 60 % health.
- **Every body** keeps its walls, mount, mark, plate and flag records. Each has a hand-placed s1/s2 blast and a hand-made s3 wreck:
  - barricade: a bagged arc with a firing gap and revetment stakes, concertina wire and two hedgehogs in front, ammo boxes and a jerrycan behind.
  - guard_post: a braced timber tower with a ladder, a sandbagged cabin under a pitched tin roof, an MG and a searchlight. s3: the tower lies where it fell.
  - bunker: an earth-banked octagonal casemate; the bank covers the flanks and rear, the front is open. Three hooded front embrasures with splayed cheeks, pistol ports, an earth-covered roof with a periscope and vent, a rear trench with a steel door. The old code dome is gone. s3: the roof slab has cracked and dropped in.
  - turret (AT): a sandbagged pit in an earth bank open at the rear, a timber gun platform, five dragon's teeth, shell crates and spent casings. s3: a knocked-out gun.
  - aa_battery: an octagonal pad with a bagged parapet, racks of upright shells, a lattice fire-control mast with a dish (now modelled), a rangefinder.
  - city_turret: a battered concrete gun tower (mount .08 unchanged) with firing ports, a rear door, a blast collar and a searchlight mast.
  - fort: earth ramparts faced with gabions, concrete bastions with slits and bagged tops, a timber gate with a chicane, the blockhouse, a supply tent, crates and drums.
  - sensor_post: a guyed lattice mast with a slatted radar array and a dish, a shelter, a generator, a cable reel.
  - artillery_post: a wide bermed pit, an ammo bunker under a net on poles (was code), shell stacks and casings.
  - repair_point: a portal gantry with a hoist (hazard only on the hook), an inspection pit, a tool shed, a bench, tyres and drums.
- **Heads** (same pivots and muzzle points as TryMuzzle; olive drab, bare gun steel):
  - MG 1–3: a faceted armoured turret with a mantlet and ribbed MG jackets. Twin MGs from level 2; a shield and a searchlight at level 3. This was a dome.
  - AT 1–2: a split angled shield, a long tube with a double-baffle brake, recoil cylinder and breech; level 2 adds sloped side wings. AT 3: a low wedge turret with a coax MG and a sight head.
  - AA 1–3: twin or quad autocannons at 52° with clip magazines, two gunner seats with sights, a splinter shield from level 2, a radar at level 3.
  - Fort: a faceted casemate cupola with a ball mantlet. Artillery: a howitzer with recoil cylinders, equilibrators, a split shield, trails with spades and an ammo tray.
- **Client** (claims released; CityRenderer.Defenses.cs and Facilities.cs):
  - Head paint is 10 % team (was 55 %), and rank bars are barely lit.
  - Level-3 blast rings take a concrete coping instead of a lit team band; the blast blocks are .54 grey.
  - DefenseSignature only keeps small team markers (barricade stakes, the sensor lamp, the repair sign).
  - DefenseRim is a thin .012 ring, 45 % grey.

Still short / next:
1. The perimeter T-wall (`Def_wall`) has the atlas but the same shape; gates are base-art's SocketWall/BasePresentation. Tank traps and wire elsewhere are code meshes (`MeshKit.TankObstacle`, `WireBelt`), drawn by the world agent's WarzoneRenderer. They want Blender versions (the kit has `dk_hedgehog` / `dk_wire`) wired through `ModelLibrary.Or`.
2. Heads have no damage stages. A heavily damaged emplacement still shows a clean head.
3. Fort s3 is heavy (8.8 k tris; drawn only for old ruins).
4. No mines exist in the game, so no mine models were made.
5. **Not yet verified in game** (the editor lock was held by others for 2+ hours): the last fixes (smaller howitzer/AT muzzle brakes, a flatter darker artillery net, the AT and artillery rank plates raised onto their berms, the barricade stakes and steel hedgehogs, the barricade tag replacing the hazard posts), the s1/s2/s3 stages in game, and the heads firing in combat. Stage the field with D:/Projects/se_scratch/defences/_place.cs (fieldBuild of every type west of perimeter turret 116 in the stronghold showcase on port 8105) and capture with dshot.ps1 (-Type, -Dist 1.3, -Yaw 270 avoids the trees; -Hp 40 / 20 forces s1 / s2).
6. Seen in game and still weak: the bunker sod tufts are bright green squares; the field-pad ring (base-art FieldStructurePad) still reads blue at close range; the rank-bar plates are fine but the bunker roof mark is a bright blue square.

In-game captures (D:/Projects/se_scratch/shots/defences/): def_cityturret_vclose_0, def_barricade_vclose_0 (before the stake/hedgehog fix), def_bunker_close_0, def_aa_battery_close_0, def_artillery_post_close_0 (before the brake/net fix), def_field_rts_0 (all types at RTS distance), def_base_rts_0.

## Handoff: roads and bridges (roads agent, round 1, 2026-12-13; read first for roads and bridges)

Captures in `D:/Projects/se_scratch/shots/roads/`. Befores (old renderer): `before_bridge_battle_0.png`, `before_op_0.png`, `before_damaged_0.png`, `before_destroyed_0.png`, `before_rail_0.png`, `before_cluster_op_0.png`. Afters: `after_bridge_battle_0.png`, `after_bridge_close_0.png`, `after_crossroads_0.png` (shelled), `after_damaged_0.png`, `after_destroyed_0.png`, `after_rail_0.png`, `after_op_0.png`. Blender: `bl_asm1.png`, `bl_asm_close.png`, `bl_asm_close2.png`, `bl_damaged.png`. Town ring roads and streets (env-art, base-art) are unchanged.
- **Country roads** (CityRenderer.Streets `StreetRibbon` / `JunctionPatch`; new `Resources/Shaders/SERoads.hlsl`, routed from SE/GroundOverlay): outside urban hexes a road is two flagged bands. Surface bits: 128 road band (uv0.x across), 256 verge band (2× the carriageway), 512 ruined, 1024 junction disc, 2048 bridge deck; the low 4 bits stay the kind (10 dirt, 5 asphalt, 0 paint).
  - Dirt tracks: two ruts with puddles, a grassy crown (the terrain shown through clipped tufts), loose stones, a trampled edge.
  - Paved: oxidised, cracked (alligator cracking in the wheel paths) and patched asphalt, potholes, crumbling edges, worn centre dashes (no edge lines), gravel shoulder, grass verge (terrain), damp earthy ditch.
  - Wear: the battle-damage mask (`_SE_DamageTex`: churn breaks asphalt into slabs and mud, scorch blackens) and `_SE_GroundTex` (shelled ground, wetness). A destroyed (cond 0) country road segment is now cratered and holed (ruined bit) instead of cut out; town streets and bridges keep the gap. Kerbs remain in town only.
- **Bridge kit** (`tools/blender/build_bridges.py`, live on port 9882, 24 models each with `_lod1/_lod2` in Resources/Models; ~1,000-1,450 tris per bay at LOD0): stone arch (segmental arches, voussoirs, string course, cutwater piers, coursed parapets), steel girder (concrete slab on three plate girders, cross-frames, round-column piers under a real-size `BridgeSteel_Cap`, railings), timber (plank deck, log stringers, trestle bents, post-and-rail fence, log-crib abutments), rail through-truss. `_D` damaged bays and rails; `<Style>Fallen` collapsed spans. Bays and rails are scaled to width and bay length; piers are unit-tall and scaled to the ground; abutments are real height.
- **Placement** (`CityRenderer.Bridges.cs`, new Parts `Br*` after the town kit; merged region batches give the GPU LODs): per run of span steps, bays of ~.11-.26 on chords, pitched to the deck slope; piers at bay joints (piece-shared piers drawn once); abutments where the run meets the bank. Type: dirt → timber, rail → truss, paved → stone or steel (stable per crossing from its deck level). A step is a span when it is over water **or** the deck stands more than .08 above the ground (valley crossings become viaducts instead of floating ribbons).
- **Condition:** destroyed = the tile's broken bit (middle bays gone, Fallen heap in the river or on the ground, neighbours `_D`). Damaged (cond 1-49) is new client data: ProtocolDecoder reads the econ snapshot's existing `bridges` list → `Snapshot.DamagedBridges` → `WorldModel.ApplyBridges` / `BridgeDamaged(a, b)` (bumps RoadRevision, dirties cells). Damaged decks show shot-through planks or holed asphalt. No server or gameplay data changed.
- **Deck height (client only, RoadCurve):** `DeckClearance` .055 → .07 above the water, and `SpanLevel` now takes the bank ground where the road meets it (the shared edge midpoint) instead of the far bank hex's centre, so a crossing below a hill is no longer lifted to the hill's height. Units and traffic follow the same function.
- **Dev scenario:** `server/sim/devRoadScenario.js` + a hook in `stageScenario('roads')` (sandbox only): a paved trunk road over the river nearest the centre, a dirt crossroads, a damaged timber crossing (cond 30), a destroyed paved one (cond 0) and a rail crossing. `Showcase.Start(11, "roads", 8121)`; on seed 11 the bridges are at map (60.6, 51.0), (46.8, 57.0), (43.3, 57.0), (44.2, 70.5); `Showcase.Look("x,z", d, yaw)` takes map z (positive). Eval snippets in `D:/Projects/se_scratch/roads/cs/` (`bridges.cs` lists them, `shell.cs` stamps craters on the crossroads), `shots.sh` batches captures.

Still short / next:
1. On the steep viaduct (seed 11, lower end) two light rectangles still show beside the deck where it curves down the approach; not identified (likely a cap or bay slab on the curved ramp).
2. Rails break at bay joints on curves (chord segments); a short end post or overlap would hide it.
3. Flat river hexes give long low trestles: the deck is held at bank-edge level across the whole river hex's dip. Approach embankments (earth fill) would look more natural than trestle over dry ground.
4. Bridges over lake shores (the destroyed test crossing) run along the shore as a chain of short spans.
5. The stone arch, steel and timber parapets were checked in Blender and from above in game; a low close-up of the stone arch in game was not captured (no stone crossing on seed 11; the style is hashed from the deck level).

## Handoff: base art round 2 (base-art, 2026-12-13; read first for bases)

Captures in `D:/Projects/se_scratch/shots/base/`. Befores: `after_overview_0.png` and `hq_close_s0_0.png` (round 1). Afters: `r3_hq_0.png` and `r3_close_0.png` (ground only); `r4_overview_0.png` (tier 3, everything); `r4_hq_0.png` (tier 1 with yard clutter); `r5_close_0.png` (final ground, comms post and motor pool). Blender: `bl_barracks_s0.png`, `bl_barracks_all.png`, `bl_motor.png`, `bl_depot_air.png`, `bl_yard.png`. Defences and walls now belong to the **defences** agent (shared look posted in REQUESTS.md).
- **Base ground** (new `Runtime/Resources/Shaders/SEBaseYard.hlsl`, used by SE/GroundOverlay).
  - A held base's draped quads carry flag bits on their surface kind (uv1.x): 16 yard, 32 lane (uv0.x runs across the band), 64 edge (uv0.x is a radial ramp). The low 4 bits stay the SurfaceKind. C# helper `Yard(kind, extra)` and `GroundBand` (one radial ring) are in CityRenderer.BasePresentation.cs.
  - Concrete: 5 m slabs (.26 units) with faint sealed joints, per-slab tone, joint dirt, tar patches, hairline cracks, oil stains and drips, and tyre smears in three headings.
  - Asphalt: oxidised mottling, sealed cracks, darker patches, and wheel paths and a centre oil line on lanes.
  - Lanes: causeways get kerb stones and a gutter. Paint (kind 0) is faded and chipped. Broad grime is laid over everything.
  - Foundation rim: the disc ends .14 inside, and a .56-wide edge band clips into a ragged gravel and dirt break (clip in the colour pass only). The kerb and skirt rings are gone.
  - All of it is ALU only, with fine detail faded by pixel footprint.
  - Terrain.shader held apron: the gravel is darker and trodden, and the tier-3 concrete paving (the pale ring) is gone.
  - Held-base verges and kerbs (Slicing) are darker and use yard kinds.
- **Markings:** pad accent rims are a thin chipped line 72 % toward grey. The team corner arcs on the pads are gone. Hazard thresholds are worn. The HQ team line is mostly grey. The SocketWall team band is one panel by the tower. The field-pad team ring is thin and half grey. StagedModels: accents are 72 % toward dirt and unlit, team bands 45 % toward grey; marks, flags and beacons keep the team colour. In the building palette, emblem plates are 70 % toward grey, the ink is .70, the glass is dark and grimy, and hazard, crane, airfield roof and lab roof are muted.
- **Production buildings** (build_buildings.py; collision walls unchanged, all 4 stages plus `_lo`/`_lod2`, rebuilt headless together with the HQ tiers):
  - barracks: two Nissen billets, a brick orderly room (emblem), a Nissen mess hall, a drill yard (earth, gravel square, faded lines, hurdles, range targets), a jeep, drums and a netted store;
  - motor_works: twin gabled corrugated sheds with rust panels and ridge lights, one bay open with a tank rolling out, an overhead gantry crane with a power pack on the hook, oil stains, a track rack, tyres and drums (emblem on the office roof);
  - airfield: tar repair patches, touchdown rubber and oil, slimmer dashes, earth revetment berms with sandbags round the jet, a netted store;
  - depot: a bermed ammunition bunker (replaces the hopper bin; same wall) and a bunded fuel farm with two horizontal tanks and a fill stand (replaces two ore heaps);
  - power_plant, heavy_weapons, lab, silo: palette only.
  - New kit helpers: `nissen`, `jeep`, `drums`, `oil`, `camo_net`, `cargo_truck`, `pallet_stack`, `light_mast`.
- **Yard clutter:** three new staged models (`Bld_yard_motorpool`, `Bld_yard_supply`, `Bld_yard_comms`, keys in StagedKeys) are placed by `YardClutter` (BasePresentation, called from ComposeBasePresentationSteps), one per gap between sockets. Each faces the hub and slides along the ring off lanes and pads. No collision.

Still short / next:
1. Power plant, heavy weapons, lab and silo keep their 2026-11 shapes (palette only). Their candidates: a coal-fired plant with a bunkered coal yard; a test range with a berm; a sandbagged radar and signals site.
2. Hand-placed blasts (`rec.blast_override`) exist for the HQ only. The new buildings use the automatic blasts.
3. Slab joints follow the world grid, not the base orientation. Tyre smears are straight streaks, not curves.
4. The open-socket affordance is still bright by design (a user request), and so is the influence line.
5. Emblem plates are faded but still tinted. The pink silo, yellow power and teal lab signs read at RTS zoom; a stencil on a dark plate would read more military.
6. The yard vignettes sit on a visible ground mat. The rim gravel band is a uniform darker ring in places.
7. Captures were taken in the stronghold showcase; on a re-stage the server kept a tier-1 base. Damaged stages of the new buildings were checked in Blender only (`bl_barracks_all.png`, `bl_motor.png`), not in game.

## Handoff: base art (base-art, round 1, 2026-12-12; read with env-art's below)

Goal: make player bases a grounded stylised-realism military base (CoH3 / Iron Harvest / Steel Division), not clean sci-fi toys. Captures are in `D:/Projects/se_scratch/shots/base/`: the befores (`before_*.png`) are env-art's, `bl_*` are Blender, and `hq_*` are in game from the stronghold showcase on port 8101. Nothing is half-written.
- **Replaced on 2026-12-30 by the forward base** (user's pick from three mock-ups): `tools/blender/build_headquarters.py`, run by build_buildings.py. The bunker below is history.
  - Rules for it (user): no parked vehicles, since none match the game's own; every tier grows upwards; it fills its plot; and it must be at least as good as the other buildings (the first version, a small grey box in a black yard with pieces 1.4 times everybody else's size, was not).
  - What makes it hold up beside the barracks: the shared storey of .12 and the yard kit at its normal size, brick, pale concrete and ribbed green roofs instead of grey on grey, windows with frames, mullions and sills, and one large complex instead of a hut in a yard.
  - Parts: the core (brick between concrete piers), the brick quarters under a green gable (west), the buttressed signals wing (east), the plant room, mast and fuel tanks (rear), the porch and the painted star (front), a hut, stores or the magazine, the wall with four gates.
  - Tier I: HESCO wall, core of two storeys, two timber towers, a dish, a .62 mast. Tier II: three storeys under a glazed command cab, quarters with a second storey and dormers, the radar dome, four towers, .90 mast. Tier III: concrete T-walls and towers, five storeys with a terrace under the cab, 1.18 mast.
  - Size: written as drawn. Yard wall at .679, apron .854 (`CityRenderer.HqScale` 1.4 is the yard over the old plot; radii on the client use it).
  - The solid outline on the server (actionFootprints.json `town`, radius .68) is an octagon of .63 made of four crossed bars. Two crossed squares make a star whose tips close the ring road. Up to .66 every hull still gets round with all plots built; measure again before making it larger.
  - The headquarters' gun stands in a sandbagged pit on the highest roof (layout `mount`); keep roof kit low or outside .24 of it.
  - Damage is hand placed (`blast_override`, `damage_extra`, `ruin_extra`): s1 a roof corner, the quarters' roof, the wall; s2 half the core and the quarters down, breaches, a tower, the dome and the mast gone; s3 a ruin with one burnt corner standing.
  - Fire, soot and the collapse follow the buildings in the yard, not the whole octagon: `yardWalls` in CityRenderer.BurnOpenings.cs. Change it together with the recipe. Captures: `hqlook` in GameBootstrap.FeedbackShots.cs.
- **All other base buildings and the wall rebuilt to the same design system** (2026-12-30, user: "all the other buildings in the base need to be this quality level as well and the wall as well"). The rules, measures, roof colours and shared parts are in `docs/art/BASE_KIT.md`; parts in `tools/blender/build_base_kit.py`, one recipe per building in `build_fac_<type>.py`, the wall in `build_base_wall.py`. Each recipe's header lists its masses and the numbers the client and server hold for it.
  - Barracks: brick block with dormers and a bay, Nissen mess hall, water tower, drill square, assault course. Vehicle works: sawtooth hall, two numbered doors, three-storey offices, pit ramp. Heavy weapons: tall foundry hall with a glazed monitor, the crane out over the yard, one fat brick chimney. Lab: white institute with glass bands, test hall, glazed bridge, the big dish. Processor: hopper, belt, crusher tower, gallery, three silos under a head house. Generator: turbine hall with arched windows, two banded chimneys, three coolers, switchyard. Airfield: ribbed arched hangar, tall control tower, lit runway. Silo: stepped launch block, sliding blast doors, red service tower, sod banks.
  - No parked vehicles or aircraft in any of them. The solid outlines on the server (`a.wall` records) are unchanged; every facility has a hand-placed s1 and s2 and its own ruin (s3).
  - Light: the first headquarters came out nearly black on its shaded sides. Now `hq_wall`, `hq_trim`, `hq_deck` and `hq_yard` are paler, baked corner shading is `AO_BASE` .44, and standing stages get a self-light of .09 (`StagedLift` in CityRenderer.StagedModels.cs; the wall's `Lift` is .1). Ruins get none.
  - Captures (staging `--scenario=art`): `faclook` (GameBootstrap.FacilityShots.cs: the whole base, then each facility front, back, damaged, wrecked), `silolaunch` (GameBootstrap.SiloShots.cs), `walllook`.
  - Triangles per stage: `tools/blender/BuildingStats.txt`.
- **HQ redesigned** (2026-12-12, no longer in the game; build_buildings.py `headquarters`, all three tiers). It is an octagonal reinforced-concrete command bunker with an inradius of .49, so the gates still dock at .505; collision walls are unchanged.
  - Bunker: battered footing, buttresses, hooded firing slits and a parapet.
  - Command block: offset, two storeys, with observation windows and a sandbagged blast porch.
  - Roof deck: MG nests, a camouflage net, a generator, drums, crates, a guyed lattice mast, whip antennas and a dish.
  - Tiers: tier 2 adds an observation tower; tier 3 a taller tower, a flak pit and a second antenna array.
  - Apron: hesco and floodlights.
  - Team colour is two insignia plates, the flags and the mast beacon. The team bands and bastion beacons are gone.
  - Damage is hand placed (`rec.blast_override`). s1 holes the tower, the command-block corner and the parapet. s2 caves in half the block, breaches the bunker wall, guts the tower and drops the mast. s3 has a hand-made ruin (`rec.ruin_extra`): a slab mound, a breach spill, rebar stubs and the mast across the apron.
  - Triangles, tier 3 by stage: 6,776 / 8,308 / 13,758 / 3,640 (old: 5,860 / 7,264 / 11,594 / 3,108). Every stage has `_lod2`. The tier 1 and 2 s1 stages have no `_lo`, because the cheap build saved less than 15 %.
  - Shots: in game `hq_intact_0.png`, `hq_close_s0_0.png`, `hq_close_s1_0.png`, `hq_close_s2_0.png`; Blender `bl_hq_v2.png`, `bl_hq_s0.png`.
- **Every Bld_* stage now samples the "Base" tiling atlas layer** (tools/blender/build_base_atlas.py → `Textures/UnitAtlas/Base.png`, registered in layers.txt).
  - It holds 16 tileable 240 px tiles: cast concrete with pour joints and rain streaks, slab, tar roofing, corrugated sheet with rust runs, brick, painted panels, burlap, planks, camo net, rust, gravel, cinder block, asphalt, roof sheet, plaster and grime.
  - The tiles are near-neutral (mean about .86), so the vertex colour (palette × AO × scorch) still multiplies them.
  - `se_meshkit.Asset.export(atlas=(layer, rule))` writes SEM2 with box-projected model-unit UVs, offset by +64 (u < -.5 means untextured).
  - `se_buildkit.BASE_ATLAS` maps palette keys and surface kinds to tiles. Flat paint, emblems and glass stay on vertex colour. A = 1, so the fog-memory tint still applies.
  - The roof sampler in CityRenderer.FacilityIdentity reads SEM2.
- **Palette:** concrete .74 → .70 and concrete3 .82 → .76; roofl → .50 tar. Hazard, white, stripe and five roof families are desaturated. Emblem accents are pulled 40 % toward grey and the sign ink is .80. Damage interiors .42 → .27, so holes read as voids.
- **Ground and markings** (claims released: Slicing hub lines, BasePresentation, StagedModels colours):
  - The HQ team ring is now a thin .022 painted line, and the plaza lamps are warm floodlights.
  - Foundation, causeway, pad and kerb concrete are darker (foundation .64 → .50, kerb .73 → .60).
  - Accent rims are a thin worn line, and the corner arcs are muted.
  - Chevrons are worn white paint, with a faint team light only while the socket works.
  - Gates are a blast door under a lintel with a thin team stripe.
  - T-wall bands are unlit and muted.
  - StagedBuilding: accents are 40 % toward grey with a quarter of their glow; team bands are unlit and 25 % toward grey. Insignia, flags and beacons keep the full team colour.

Still short (next round):
1. **Production buildings** have the atlas and quieter colours but keep their 2026-11 shapes. They want Nissen huts, revetments, oil-stained vehicle sheds, a fuel farm and bermed ammunition bunkers, plus hand-placed blasts like the HQ's.
2. **Defences and walls** (build_defenses / Def_*, d_*): only the atlas and palette changed.
3. **Base clutter:** parked vehicles, crate stacks, light masts and antenna farms between sockets. There is none yet; the foundation between lots is empty.
4. **Ground decals:** the foundation is one flat colour. Oil stains, cracks and tyre marks need a CityRenderer decal pass (instanced quads on Base tiles 1/12) or the Terrain.shader held-base branch (ask world).
5. **Saturated leftovers, found in the final capture** (`after_overview_0.png` vs `before_base_intact_0.png`):
   - The foundation still reads pale. The darker BasePresentation constants barely show, so the visible slab is probably the Terrain.shader held-base branch (world's); check it and darken it.
   - The perimeter T-walls along the compound edge keep bright blue tops. They come from the defence walls (CityRenderer.Defenses.cs / Def_wall), not SocketWall, which was muted.
   - The cooling-tower yellow rings and the silo's pink band are still strong. Find whether they are layout accent bands or model palette, and mute them.
   - Also left as they are: the open-socket outline (a gameplay affordance) and the influence-edge line (world's terrain shader).
6. **HQ s1 from the default yaw:** the command-block corner blast faces +x +y, so it could read stronger.

Tooling (`D:/Projects/se_scratch/base/`):
- `prev.py` previews in live Blender on port 9877. build_buildings honours `SE_ONLY` / `SE_NOBUILD`, and a partial build merges its keys into BuildingLayout.txt.
- `shot.ps1` frames the n-th HQ, forces building Hp and captures; it uses `force_hp.cs.txt` and `cam_hq.cs.txt`.

## Handoff: environment art (env-art, round 2, 2026-12-12)

Round 1 (previous agent): town ruin kit, yards, street wear, s3 ruins, wreck burn gradients, T-wall (shots/env/before_*.png → after_*.png). Round 2 (this file's state; all captured in the showcase, D:/Projects/se_scratch/shots/env/; round 1 after_* are the befores):
- **Town ground** (Terrain.shader `SE_TownGround`): an unclaimed compound (`bg.a < .6`) and every urban hex get packed grey-brown earth with gravel drifts, darker trodden earth along the ring road, broken flagstone paving in running bond on the square and in patches near the lots (stones missing at patch edges, turf in the joints, antialiased and faded out under ~3 px), and worn turf creeping in from a wide ragged edge. Only the paving stays flat and scar-free; earth and turf take battle damage. Shots: r2_*/r3_battle_0.png, r3_close_0.png. Held bases keep the old gravel/concrete branch.
- **Lot aprons** (CityRenderer.Slicing `LotApron`; causeways now carry `CompoundRoute.Lot`): unheld compounds draw a hashed broken-flag forecourt, a rutted earth track, a garden footpath or a rubble-strewn plot instead of the concrete slab (r2_wrecks_0.png shows a forecourt).
- **Variety** (build_town.py): RuinHouse_D (timber-framed upper storey, plaster), RuinHouse_E (dark brick, slate roof mostly intact, breaks on the other side), RubbleMound_C (burnt timber house, charred posts, chimney stack); every house, mound A/C and the hall also exported mirrored (`<name>_M`, every LOD; `TownAsset.write(mirror=True)` flips x and the winding). CityRenderer.RuinKit picks 5 styles × 2 orientations, 3 mounds, mirrored halls, plus a per-instance tone and warm/cool drift. Blender check: shots/env/bl_var1.png, bl_var2.png. **Removed 2026-12-23 (allruins): the ruined houses, hall, frames, yard and every _M mirror are gone; every ruin draws as a destroyed base.**
- **Wrecks** (build_props.py): `torn_plate`, `open_hatch`, `debris_skirt` helpers; tank gets skirt panels (one gone, one torn out), a peeled glacis corner, open driver/commander/loader hatches, a bustle rack; new **Wreck_TankHull** (turret gone: open burnt-out ring with flared torn rim, dropped breech) which WarzoneRenderer now draws whenever it throws the turret (it used to draw a hull that still had its turret); APC side plate torn open; debris skirts on tank, hull, APC, truck. Char tint on typed wrecks 40 % → 22 %; loose box fragments cut to 2 small dark ones for typed wrecks. Shots: bl_wr1/2.png, r2_wrecks_0.png, r4_battle_0.png.
- **Player bases** (stronghold scenario, damage forced client-side for the capture): base_intact_0.png, base_damaged_0.png, base_damaged_b_0.png, base_damaged_c_0.png. Stages read on the lab, barracks, hangar and power plant; the flat dark damage discs (hard octagons on the base concrete, CityRenderer.Damage) are now small overlapping dust spills.

Tooling: Blender 9877 (start9877.py); D:/Projects/se_scratch/env/run_var.py (preview new variants), export_town.py (install kit), load_wr.py (load built wrecks into the live scene), look.sh. Wrecks build headless: `tools/blender/run-headless.ps1 tools/blender/build_props.py <Models dir>`. Damage-stage capture trick (no code left in the game): scratchpad eval that sets Hp on the client's building records and adds their chunks to CityRenderer.dirty for ~4 s (the cell keeps the forced stage until it next recomposes). No claims held.

Still short of the bar, in order:
1. **Atlas path for the town kit** (art posted SEM2 in REQUESTS.md): tiling materials need a frac-in-tile mode in InstancedLit (art offered); then a 1024² town layer with 7 tiles (brick, plaster, roof tile, slate, corrugated sheet, concrete, timber) and box-projected model-unit UVs (before the height normalisation) in TownAsset.write; vertex colour keeps AO/soot. Bld_* stages too.
2. **Player base look** (art's Base_*/Bld_*): bases read clean and toy-like (saturated team-colour strips, pale concrete, sci-fi stacked HQ). The HQ (town_t3) shows almost no change at 20 % hp: it needs a real heavy stage. Weathering, panel lines, sandbags and stains would move them toward stylised realism.
3. **Town ground** is still a little beige between the lots at close zoom (the aggregate photo's pale speckle); paving could also follow the lot fronts exactly if TerritoryField encoded distance to the ring road / lots instead of only the site ramp.
4. **Wrecks** read at close zoom but are still blocky at battle zoom; a burnt-out interior visible through open hatches and more silhouette (thrown track run, bent gun) would help. Aircraft wrecks untouched this round.
5. Entrance trunk roads in unheld compounds keep pale concrete verges.

## Handoff: stylised-realism round (2026-12-12, infantry; previous art lead)

State: nothing half-written, no claims held, editor lock released. The infantry pipeline is the template for every remodel: model real parts in Blender (live: `node tools/blender/live.mjs info|exec|code|shot`, look after every step), tag materials through a palette with `se_key/se_col/se_surf/se_ao/se_grime` (se_soldier.mat), then `se_skin.prepare` → `bake_colours` (Cycles AO + grime into a per-vertex colour) → `lod` → `export` (rigid meshes simply have no vertex groups: bone 0, uv0.y 0). Dev scratch scripts (viewport helper vp.py, shot.sh, lineup.py that re-skins exported files on the CPU) are in D:/Projects/se_scratch/art/.

Next, in order:
1. **Tank hull and turret** (build_tanks.py → move to the se_skin path): keep the contract in build_tanks' header (hull .64 x 1.12 drawn scale, renderer's track links at x ±.434 and road wheels, turret pivot at the origin drawn .8, trunnion (0, .17, .42), trims as team overlays a few mm proud). Wanted: a real glacis and hull belly, side skirts in panels with wear, engine deck grilles and exhaust, stowage (boxes, jerry cans, tow cables, spare track links), a turret with composite cheek wedges, bustle rack with tarp and bags, cupola with periscopes, smoke grenade launchers, a slimmer mantlet; vertex-colour edge wear and grime. Then regenerate `Tank_lod1/2` (`run-headless.ps1 tools/blender/build_military.py <Models> Tank_lod1 Tank_lod2`). The muzzle flash assumes barrel length .80 (GameBootstrap.Presentation.cs, not art's); ask world/lead before lengthening the gun.
2. **IFV, autonomous tank, SP gun**, then wheeled vehicles (ArmoredCar, CargoTruck, RocketTruck, AirDefense, Carrier, Scout), same approach.
3. **Aircraft scale (found in game, `D:/Projects/se_scratch/shots/art/inf_close_0.png`):** the Warthog is drawn roughly as long as a four-storey building and about 15 soldiers wide; a real A-10 is 16 m, about 9 men lying head to toe. Check the aircraft draw scale in UnitRenderer.Flight / WorldScale with client-perf before remodelling the airframes.
4. Buildings and props (old style, B-/C+ against the new bar).
5. Infantry polish: per-man kit and skin variation (needs an instance channel or mesh variants), faces with more structure, simple fingers for the close-up, uniform camouflage (needs a texture or atlas path: propose a shared UV atlas in SEM2 + a sampler in InstancedLit through world/client-perf), re-check the barracks upgrade plates (UnitRenderer.UpgradeKit / AddRigged kit offsets were tuned for the old torso; with the new carrier they may float or sink), re-review every clip on the new body at close zoom (contact sheet: `build_soldiers.py <out> --roles 0 --sheet <png>`), and the procedural simple figure (operational zoom) still looks like the old body: replace it with the new LOD2 through client-perf.

## Handoff: state and next backlog (2026-12-12, round 2, historical)

Done (round 1): infantry clips, models, LODs and runtime; bomber. Done (round 2): **procedural-only vehicles authored** (build_support.py, mapped in `MilitaryMeshes.UseAuthoredModels`) and **merged vehicle and aircraft LODs** (se_lod.py; wiring requested from client-perf in REQUESTS.md). Nothing is half-written; no claims are held.

Tooling added in round 2: `se_meshkit.DETAIL` (cheap-part build mode), `Asset.merge/drop_small/decimate`, `se_lod.py` (assemble a vehicle's parts through the renderer's pivots and simplify), `preview_views.py` (true-scale assemblies in 48° / top / side views: `"Ifv*.64,1.12,1+IfvTurret@0,.02,0*.86,1,1"`). build_military's MANIFEST now merges rows on a name-filtered build.

Next, in order:
1. (done) Procedural-only vehicles. 2. (done) Vehicle LODs. 2b. (done) Blight newcomers Leaper / Bloater / Screamer / Heart. 7. (done) Base, defence and building LODs (client-perf's request). 3. (done) Trees: lobed crossed-card crowns, oak and poplar species (wiring requested from world), cross-card `_lod2` wired as the far band. Review trees with `preview_views.py --atlas <FoliageAtlas.png>` (EEVEE, alpha clip).
4. (done) Typed wrecks in build_props.py (world wiring requested). Next for props: authored ruins/rubble kit and defence props (sandbag, hedgehog, wire) to replace WorldMeshes code-built ones.
5. **Infantry follow-ups:** done: `die_kneel`/`die_prone` by the squad majority stance (UnitRenderer.Casualties.cs). Open: a rounder torso and real hands (build_soldiers.py); map grenade events to `throw` (needs a grenade event on the wire, ask combat/server); yaw blast deaths away from the blast (needs a source point in the kill event, ask server).
6. **Vehicle motion audit** (done, round 2): suspension spring-damper with accel squat/brake dip/turn lean and gun rock (already in AddVehicle), wheels and track links roll backwards when reversing (Jobs.cs, posture 7), track links are modelled segments moving with distance (no shader hook needed). Added: hull-down (posture 6) nose-up .045 and settled .022 lower. Open: rotor blur discs for the quadcopter (its blades are static in the model).
7. (done, see above).
8. **Review the Blight motion** in Play Mode (HordeLit per-kind tables in HordeRenderer, owned by blight): check the Leaper coil squashes its folded legs without the knees sinking into the body, the Bloater swell does not push boils through each other, the Screamer jaw opens wide enough on the rear. Then: ruins/rubble and defence-prop kit (build_props.py), team panels for aircraft, more stowage and edge wear on the older hulls (exporter edge-wear option, VISUAL_DIRECTION §7).

## Infantry (models)

<!-- section: infantry -->
**Stylised-realism remodel (2026-12-12, art lead, live Blender).** The box-built figure is replaced. Source: `tools/blender/se_soldier.py` (modelled parts, role kits), `se_skin.py` (rest-pose join, Cycles bake of palette x AO x grime into vertex colour, decimated LODs, SEM1 with two bones per vertex in uv0.y), driven by `build_soldiers.py` (rig, clips, bind, SEA2 bake). Run: `run-headless.ps1 tools/blender/build_soldiers.py <Models dir> [--roles 0,5] [--sheet <png>]`, about 17 s per role.
- **Body:** one continuous clothed shell (skin modifier on a joint graph + one subdivision), bone-heat weights limited to two bones; the shader's skinning block blends the second bone (InstancedLit, claimed). No more joint caps or rigid limb segments.
- **Proportions:** shoulders raised to real height (.748; they were .06 low, giving a long neck), arms long enough to reach the handguard, head ~1.1x (was 1.22x), slimmer sleeves. Rifle raised (weapon bone .752) and the head pitched onto the stock in aim and kneel.
- **Kit per role:** rifleman: combat helmet with NVG mount and rails, plate carrier fitted by ray cast onto the body (armholes, shoulder straps, 3 mag pouches, admin, radio + antenna, IFAK), belt with pouches, assault pack with lid, pocket and roll, carbine with optic. Engineer: hard hat with ear defenders, light carrier, tool pack with spade and coil, pistol. Militia: soft cap, chest rig and scarf over the jacket, satchel and canteen, AK with wood furniture. Special forces: high-cut helmet with NVGs flipped up and counterweight, balaclava, 4-pouch carrier, hydration pack, suppressed carbine. Exo: full helmet with visor and jaw guard, cuirass, pauldrons, limb plates, power unit with glow strip and exhausts. Anti-armour: two rocket tubes on the back, launcher on the right shoulder (offset clear of the helmet). Mortar crew: mortar tube and baseplate on the back.
- **Team colour:** the headgear only (helmet / cap / hard hat), about 20 % of the top-down area; the dark helmet fittings stay in the body mesh.
- **Paint:** palette entries carry SurfaceKind, AO strength and grime (materials `se_*`); AO sees every part (under the helmet rim, behind pouches, inside the armholes); dust rises up boots and trouser cuffs.
- **Grade C+ → B.** In game (showcase, close zoom 3): `D:/Projects/se_scratch/shots/art/inf_close_0..2.png`, enlarged crop `inf_close_crop.png`; nothing black, exploded or popping; squads read as soldiers with helmet, carrier, pack and weapon. Knee pads and thigh cargo pockets added after the first review (`kneel_r0.png`). Before: `D:/Projects/se_scratch/shots/art/old_rifleman_close.png`; after: `aim2.png`, `aim3.png` (hands on the weapon), `bake1.png` / `bake2.png` (painted rest pose), `lineup_aim.png` (all seven roles, loaded back from the exported files and skinned with the baked animation), `lineup_rts.png` (50° RTS angle), `sheet_r0.png` (every clip).
- **Still short of A:** faces are plain shaped spheres with glasses (fine at 4 px, bland in the Blender close-up); hands are fists, not fingers; trousers have no cargo pockets or knee pads yet; uniform has no camouflage pattern (vertex colour can't carry it; the faction tint is flat); no per-man variation of kit or skin tone.

| Role (r) | Weapon | LOD0 body + team | LOD1 | LOD2 | Grade |
|---|---|---|---|---|---|
| Rifleman (0) | carbine with optic | 4,604 + 384 | 1,564 + 130 | 552 + 46 | B |
| Engineer (1) | pistol | 4,240 + 268 | 1,440 + 90 | 507 + 32 | B |
| Militia (2) | AK | 3,508 + 156 | 1,192 + 52 | 420 + 18 | B |
| Special forces (3) | suppressed carbine | 4,596 + 384 | 1,562 + 130 | 550 + 46 | B |
| Exo (4) | rifle | 4,024 + 384 | 1,368 + 130 | 482 + 46 | B- |
| Anti-armour (5) | launcher | 4,340 + 384 | 1,474 + 130 | 520 + 46 | B |
| Mortar crew (6) | carbine | 4,532 + 384 | 1,540 + 130 | 542 + 46 | B |
| Flame trooper (7, a rifle squad's Flamethrowers upgrade; the `flame_squad` unit is gone, 2026-12-14 blight-client) | flamethrower wand (heat shield, nozzle, igniter, hose stub); twin olive fuel tanks, pressure bottle and hose on the back (`se_soldier` pack `fuel`, weapon `flamer`) | 4,642 + 64 | 1,578 + 38 | 557 + 22 | B |

**Superseded (2026-11 / round 1):** Source: `tools/blender/build_soldiers.py` (rigged, 14 bones, every vertex rigid to one bone, GPU-skinned from `SoldierAnim<r>`). Team overlay `SoldierTeam<r>` = helmet/cap and shoulder pads in the team colour. Drawn at close zoom (`AddRigged`); beyond `FullDetailDistance` the procedural simple figure stands in.

**Round 1 (2026-12-12):** 8-sided limbs and joint caps with smooth shading (exporter `split_angle=62`, opt-in), rounder helmets (12-segment lathes); LOD1 and LOD2 on the same bones (`Soldier<r>_lod1/_lod2`, `SoldierTeam<r>_lod1/_lod2`): fewer segments, no bevels, no limb end caps on LOD2, small kit (pouch row, goggles, NVG, optic, engineer's tool) dropped. Grade C+ → B- (silhouette unchanged; shading no longer faceted). LOD meshes are exposed as `SoldierRig.Lods/TeamLods`; drawing them by distance is a client-perf request.

| Role (r) | Weapon | LOD0 body + team | LOD1 | LOD2 | Grade |
|---|---|---|---|---|---|
| Rifleman (0) | rifle | 1,308 + 296 | 534 + 126 | 320 + 78 | B- |
| Engineer (1) | pistol | 1,256 + 204 | 486 + 74 | 288 + 42 | B- |
| Militia (2) | AK | 1,256 + 168 | 494 + 72 | 314 + 44 | B- |
| Special forces (3) | suppressed carbine | 1,308 + 296 | 534 + 126 | 320 + 78 | B- |
| Exo (4) | rifle | 1,364 + 296 | 558 + 126 | 356 + 78 | B- |
| Anti-armour (5) | launcher | 1,340 + 296 | 534 + 126 | 316 + 78 | B- |
| Mortar crew (6) | carbine | 1,328 + 296 | 546 + 126 | 328 + 78 | B- |
| Procedural figure (`MilitaryMeshes` torsos, limbs, weapons) | — | small | — | — | C (fallback only) |
| Simple figure (`Model.Soldier`/`Model.Exo`) | — | — | — | — | C (operational zoom) |

Open: the torso is still box-built (plate carrier and pack read well, but the chest is square); hands are ellipsoids; no skin-tone variety (no per-vertex mechanism); LOD2 is above the original 80–140 guide because box parts cost 12 triangles each (budget revised in VISUAL_DIRECTION §9).
<!-- /section: infantry -->

## Infantry animation (clips and runtime)

<!-- section: animation -->
**Before:** SEA1, 310 frames, 9 clips (idle, walk, run, aim, fire, die, kneel, hop, deploy); one clip per man per frame with no crossfade (pops); one death; no prone, reload, suppression or posture use. Grade C.

**Round 1 (2026-12-12), clips:** SEA2, 1,473 frames, 36 clips per role, 30 fps, built from shared stance poses (stand, aim, kneel, prone) so every fire, reload and transition starts and ends exactly on its stance. Hands leave the weapon by animating the IK grip targets (reloads, throws, deaths). Upper-body mask = chest, head, arms, weapon. Reviewed on key-frame contact sheets (`build_soldiers.py --roles 0 --sheet <png>`).

| Clip | Start | Frames | | Clip | Start | Frames |
|---|---|---|---|---|---|---|
| idle | 0 | 60 loop | | to_kneel | 826 | 12 |
| idle_look | 61 | 120 loop | | from_kneel | 839 | 12 |
| idle_check | 182 | 120 loop | | to_prone | 852 | 20 |
| walk | 303 | 30 loop | | from_prone | 873 | 24 |
| walk_aim | 334 | 30 loop | | dive | 898 | 30 |
| run | 365 | 20 loop | | crawl | 929 | 40 loop |
| dash | 386 | 18 loop | | cower | 970 | 45 loop |
| retreat | 405 | 40 loop | | flinch | 1016 | 12 |
| aim | 446 | 40 loop | | throw | 1029 | 30 |
| fire | 487 | 8 | | work | 1060 | 48 loop |
| reload | 496 | 66 | | hop | 1109 | 16 |
| kneel | 563 | 40 loop | | deploy | 1126 | 48 loop |
| kneel_fire | 604 | 8 | | die | 1175 | 40 |
| kneel_reload | 613 | 66 | | die_fwd | 1216 | 40 |
| prone | 680 | 60 loop | | die_spin | 1257 | 40 |
| prone_fire | 741 | 8 | | die_blast | 1298 | 45 |
| prone_reload | 750 | 75 | | die_kneel | 1344 | 36 |
| | | | | die_prone | 1381 | 30 |
| | | | | die_burn | 1412 | 60 |

**Round 1, runtime** (`SoldierRig.cs`, `InstancedLit.shader` skinning block, `UnitRenderer.AddRigged/AddSquad`, `UnitRenderer.Infantry.cs`, `UnitRenderer.Casualties.cs`, `AddTeamGear`):
- SEA2 reader (SEA1 still read), the 36-clip enum with a fallback chain (`Resolve`), and `Blend()` for the two-pose instance encoding; the shader decodes it (full-body crossfade or upper-body layer by `_SE_UpperMask`). The legacy encoding is unchanged.
- Per-man state (preallocated, `slot × MaxFigures`): the clip showing, a 0.2 s crossfade from the frame shown at a change, the stance (stand, kneel, prone) and a transition clip on a stance change (`to_kneel`, `from_kneel`, `to_prone` or `dive`, `from_prone`).
- Server posture and suppression are read from unit flags bits 17–21 (not yet decoded into UnitStore): prone → `prone` or `crawl` when moving; cover → `kneel`; rush → `dash`; broken → `retreat`; dive → `dive` then `prone`; pinned → `cower`. Each man reacts after his own delay (0.15–0.6 s). A trench hop and a mortar crew at its tube keep priority.
- Stance-specific fire after each man's reaction delay, a reload in the stance after every 8th shot, `walk_aim` with `fire` layered on the upper body when advancing in contact, a `flinch` layer when the squad loses health (about two men in three), idle variants (idle 60 %, look 20 %, check 20 %) re-picked every 9–15 s per man, engineers `work` while building or repairing.
- Deaths by the kill event's `dv`: blast → `die_blast`, burning → `die_burn`, crushed → `die_fwd`, otherwise `die`, `die_fwd` or `die_spin` seeded per man.
- Kit plates (armour, grenades, rocket, scope) are hidden while prone and crawling, since they follow a standing torso.

Grade C → B (pending the in-game capture). Open: deaths cannot yet use the man's stance (casualties do not know it; `die_kneel`/`die_prone` are unused); blast deaths are not yawed away from the blast (the event has no source point); crossfades freeze the outgoing frame (fine at 0.2 s).
<!-- /section: animation -->

## Ground vehicles

<!-- section: vehicles -->
Source: `tools/blender/build_military.py` and `build_tanks.py` (authored), else `MilitaryMeshes.cs` (procedural). Turrets, barrels and wheels are separate instances with their own pivots.

LOD column = merged `_lod1` / `_lod2` triangles (se_lod.py, 2026-12-12): one mesh in the default pose, in the hull's space, drawn with the hull's transform including the tracked prop scale; wiring is a client-perf request. LOD2 of the tracked hulls (500–700) is above the 250–400 guide on purpose: a collapse decimation below ~80 % of the part-stripped mesh tears the hard-surface parts (tested), so the gap is closed by dropping parts, not by collapsing.

| Asset | Source | Tris | LODs | Grade | Notes |
|---|---|---|---|---|---|
| Tank (+ Turret, GunBarrel, RoadWheel) | build_tank_atlas (SEM2, atlas layer Tank) | 3,946 + 2,548 + 886 + 520/wheel | 1,799 / 520; Base/Top 1,100+700 / 340+180 | B | 2026-12-12 atlas round: remodelled in drawn space (see the atlas handoff); three-tone camouflage, AO, edge wear, dust and streaks baked; team colour only on the roof panel, turret band, glacis and front skirt plates and the rear stripe. TankTrim/TurretTrim no longer drawn. Short of A: no tactical numbers or stencils; road wheels are large (fixed by the track loop). |
| Autonomous (+ RemoteTurret, AutoBarrel, AutoTrim, RemoteTrim) | build_tanks | 1,700 + 1,184 + 714 + 344 | 1,674 / 504 (+ trim 292 / 36) | B- | Emissive lens. |
| Howitzer (+ HowitzerTurret, HowitzerBarrel) | build_tank_atlas spg_* via build_atlas_vehicles (SEM2) | 4,072 + 1,936 + 1,034 | 1,800 / 479; Base/Top 1,100+700 / 339+180 | B | 2026-12-12: remodelled (see the atlas handoff). |
| Carrier | build_military | 2,256 | 916 / 320 | B- | Eight-wheel APC. |
| ArmoredCar (+ ArmoredCarMount, Wheel) | build_military | 2,900 + 1,188 + 1,322/wheel | 1,400 / 592 (legacy ArmoredCarLo 1,152, no mount) | B- | |
| CargoTruck | build_military | 2,900 | 768 / 320 | B | Canvas tilt reads well. |
| RocketTruck (+ RocketPod) | build_military | 1,460 + 1,868 | 1,088 / 342 (pod lowered) | B- | |
| AirDefense | build_military | 2,208 | 892 / 320 | B- | |
| Rifle | build_military | 752 | — | B | Legacy prop. |
| Ifv / IfvTurret (unit `exo_infantry`) | build_support `ifv_hull/ifv_turret` | 3,340 + 2,674 | 1,800 / 632 | C → B | 2026-12-12: tall, slab-sided hull with a step down to a flat front engine deck (the renderer's team plates now sit on it, y .379), skirt with five bolt-on armour tiles, front sprocket, rear ramp with door, stowage baskets, roof hatches; a small faceted two-man turret (clearly smaller than the tank's) with the 30 mm autocannon, coax, twin-tube ATGM box on the left cheek, commander's mast sight. Reads "IFV, not tank" in plan and side view. |
| Scout (unit `scout_buggy`) | build_support `scout` | 3,876 | 1,430 / 384 | C → B | Open light-strike car: narrow tub between flared fenders, roll cage with a pintle MG, driver, passenger and standing gunner (faction cloth), spare wheel, jerry cans. Wheels still the renderer's. LOD2 drops the cage. |
| FieldGun | build_support `field_gun` | 2,252 | 656 / 332 | C → B- | Towed howitzer in battery: split trail on spades, sloped shield with wings, recuperators, double-baffle brake, wheels baked. LOD2 is rough (the shield wings tear a little); fine at operational size. |
| Mortar | build_support `mortar` | 1,524 | 416 / 64 | C → B | Ribbed baseplate, tube on a bipod with elevating screw and shock absorbers, sight, an open case of bombs. Drawn tiny (.09). |
| CivilianCar (traffic, tinted per car) | build_support `civilian_car` | 1,852 | 700 / 336 | C → B | Saloon with arches, tapered glasshouse, pillars, bumpers, lights, mirrors, hubcaps. (No LOD path in the traffic system yet.) |
| All other ground vehicles (Ifv, Autonomous, Howitzer, Carrier, ArmoredCar, CargoTruck, RocketTruck, AirDefense, Scout, FieldGun) | build_atlas_vehicles (SEM2, one layer each) | as above per row | re-made _lod1/_lod2 (+ Base/Top for tracked) | +½ grade each (texture) | 2026-12-12: builder geometry re-baked on the atlas: camouflage, wear, dust, markings (IFV roof panel, skirt bands, front plates; howitzer cab roof and band; APC roof and doors; trucks cab roof and doors; armoured car hood plates; scout hood roundel; field gun none). The Howitzer shape is still C+ (box cab). |
<!-- /section: vehicles -->

## Aircraft

<!-- section: aircraft -->
| Asset | Source | Tris | LODs | Grade | Notes |
|---|---|---|---|---|---|
| Warthog (unit `fighter`) | build_military | 3,952 | 756 / 320 | B | Strong plan shape (straight wing, twin engines and tails). Fighter.bytes (1,962) is unused. |
| Bomber | build_military `bomber()` | 636 (was 420) | Bomber_lod1 284, Bomber_lod2 64 | C → B- | 2026-12-12: same flying-wing plan, now with a raised centre body, nacelle humps with intake lips, exhaust troughs with heat-shield plates, split elevons and panels in a second tone, a faceted windscreen, wingtip lights and bomb-bay doors. No team panel yet (aircraft have no trim overlay path). |
| Helicopter (+ Rotor) | build_military | 2,748 + 312 | 576 / 258 (no rotors) | B- | |
| ReconDrone (unit `recon_drone`) | build_support `recon_drone` | 1,260 | 424 / 104 | C → B | Quadcopter: faceted body, X arms, motor pods with two-blade rotors (static), camera ball, skids. Clean X plan. Rotors could spin later (separate part). |
| StrikeDrone (unit `oneway_drone`) | build_support `strike_drone` | 798 | 280 / 154 | C → B | One-way attack drone: cropped delta, wingtip fins, cigar body with warhead band (the ammo kit fits over the nose), pusher prop. |
| Warthog, Helicopter, Bomber (atlas) | build_atlas_vehicles | as above | re-made _lod1/_lod2 | B / B / B | 2026-12-12: on the atlas: Warthog and bomber in two-tone grey with wing-top roundels (Warthog also team tail fins), helicopter in dark green with a team boom band and stabiliser. Drawn with the team marking colour (UnitRenderer.AtlasAir). Perspective-compensated draw scale (AddAircraft). |
<!-- /section: aircraft -->

## Vehicle and aircraft motion

<!-- section: vehicle-motion -->
Existing (UnitRenderer, UnitRenderer.Recoil/Launcher/Flight): turret yaw and barrel pitch, recoil, wheel spin, rocket pod raise, aircraft dead-reckoning with coordinated-turn bank. Not yet audited in detail: suspension response, reversing, hull-down. Grade B- (provisional).
Round 2 (2026-12-12): audited against ANIMATION.md §6 — spring-damper suspension, recoil rock, reversing wheels and links, modelled track links all present; hull-down pose added. Grade B.
<!-- /section: vehicle-motion -->

## Buildings, defenses and bases (with upgrade and destruction stages)

<!-- section: buildings -->
Source: `tools/blender/build_buildings.py` (+ `se_buildkit.py`), `build_bases.py`, `build_defenses.py`. Stages: s0 intact (≥60 % health), s1 damaged, s2 heavily damaged, s3 ruin. `_lo` exists only where a stage exceeds the LOD threshold. Grade B overall (recent authored pass with roof emblems and destruction stages).

| Key | s0 / s1 / s2 / s3 tris | `_lo` levels |
|---|---|---|
| town (HQ t1) | 3,848 / 5,038 / 7,502 / 3,104 | all |
| town_t2 | 5,040 / 6,756 / 10,906 / 3,054 | all |
| town_t3 | 5,860 / 7,132 / 11,370 / 2,732 | all |
| barracks | 3,472 / 4,030 / 4,850 / 2,728 | all |
| depot | 1,988 / 4,046 / 8,050 / 3,350 | s1–s3 |
| motor_works | 2,528 / 5,664 / 8,864 / 2,026 | s1, s2 |
| power_plant | 2,736 / 3,944 / 6,636 / 1,860 | s0–s2 |
| heavy_weapons | 1,768 / 3,198 / 6,112 / 1,708 | s1, s2 |
| advanced_lab | 2,480 / 4,980 / 6,626 / 2,342 | s1, s2 |
| airfield | 1,540 / 2,968 / 3,882 / 2,486 | s1, s2 |
| missile_silo | 2,352 / 3,344 / 4,600 / 3,538 (nuke pass 2026-12-13: the missile lives in the shaft; collar, closed blast doors, vent stacks, gantry, beacons; old files in se_scratch/art/nuke_silo_backup) | s0–s3 |
| artillery_post | 4,424 / 1,746 / 1,966 / 2,870 | s0, s3 |
| fort | 1,932 / 2,078 / 3,384 / 3,812 | s2, s3 |
| turret | 3,476 / 1,316 / 1,292 / 1,350 | s0 |
| aa_battery, barricade, bunker, city_turret, guard_post, repair_point, sensor_post | 176–2,368 each | — |

Bases (`Base_*`, 1,376–4,128) and defenses (`Def_*` bases and heads per level, 148–4,424) are B-. Note that s0 is often lighter than s1 (damage adds geometry), so level-1 LODs matter most for s1 and s2.

**Round 2 (2026-12-12), LOD coverage:** every building stage now has a `_lod2` (146 files) and every stage over 1,400 triangles a `_lo` (was 2,600; a `_lo` that saves under 15 % is not written). Per-stage counts full/`_lo`/`_lod2` are in `tools/blender/BuildingStats.txt`; `_lod2` lands at 3–20 % (the heavy damage stages keep their rubble silhouette, so s1/s2 sit at 15–20 %, above the 5–8 % guide). `build_buildings.py -- <dir> --lods-only` rewrites only the LODs. Bases and defenses: `Base_<t>_lod1/_lod2` and `Def_<part>_lod1/_lod2` for all 5 + 23 parts (LOD1 30–45 %, LOD2 5–25 %), same frames, footprints and mounts (build_bases/build_defenses → `se_lod.export_lods`). Known LOD2 compromise: thin legs can drop while what they carry stays (the barracks water tank floats at LOD2; ~3 px at that distance).

**Town ruin kit (env-art, 2026-12-12).** The towns of the action RTS are old-world ruins: every unclaimed ring lot (`CityRenderer.HistoricalBlock`), neutral ruin site (`ActionRuin`, `Ruin`) and the metropolis drew the code-built `Part.Shell` / `Part.Collapse` / `Part.Broken` (WorldMeshes.Shell / CollapsedBlock / RuinedFrame): thin wall frames, grey stepped slabs and a column cage. They are now authored in `tools/blender/build_town.py` (live: exec with `SE_PREVIEW`; headless: `build_town.py -- <models dir> [names]`), each with `_lod1` / `_lod2` (GPU LODs through `CityRenderer.AuthoredLods`), the code meshes as fallback:

| Model (part) | Tris LOD0 / 1 / 2 | Natural H | What it is |
|---|---|---|---|
| ~~RuinHouse_A (Shell, 40 %)~~ (removed 2026-12-23, allruins) | 4,632 / ~1,700 / ~550 | .66 | Two-storey red-brick terrace house: stepped broken brickwork (course-quantized break lines), stone quoins, string course, sills and lintels, window frames with shutters, a standing gable with chimney, a tiled roof remnant on exposed rafters, snapped floor joists, rubble of its own brick and tile inside and spilling out. |
| ~~RuinHouse_B (ShellB, 35 %)~~ (removed 2026-12-23, allruins) | 4,346 / ~1,650 / ~520 | .66 | Rendered plaster house, brick showing where the render fell, green shutters, slate roof remnant. |
| ~~RuinHouse_C (ShellC, 25 %)~~ (removed 2026-12-23, allruins) | 3,260 / 1,242 / 392 | .66 | Yellow-brick corner shop, shopfront with fascia and a fallen awning, heavier collapse, no roof. |
| RubbleMound_A (Collapse, 65 %) | 2,718 / 876 / 210 | .42 | Collapsed brick house: lumpy heightfield mound covered in brick, tile, plaster and timber chunks, beams, a wall stub with a window, a slid roof section, a fallen chimney. |
| RubbleMound_B (CollapseB, 35 %) | 1,392 / 390 / 160 | .42 | Collapsed concrete building: pancaked tilted slabs with rebar, column stubs. |
| ~~RuinFrame_A (Broken)~~ (removed 2026-12-23, allruins) | 7,686 / 2,919 / 1,112 | 2.4 | The metropolis block: rendered and concrete facades punched with window rows, storey bands, shopfront openings, blast holes, the +X+Y corner collapsed to the second floor with hanging slabs and rebar, dark burnt interiors, a rubble cone. |
| ~~RuinHall_A (ShellD: industrial, military and coastal lots)~~ (removed 2026-12-23, allruins) | 2,788 / 1,058 / 333 | .5 | Bombed-out brick factory hall: pilasters, tall windows with steel grids, gable ends, steel roof trusses with a few corrugated sheets, a loading door, a gantry beam, rubble and fallen sheets. |
| ~~TownYard_A (Yard)~~ (removed 2026-12-23, allruins) | 2,748 / 1,044 / 328 | .12 | Lot dressing round a ruined house: dry-stone garden walls with fallen gaps, a picket fence with a gate gap and a fallen section, flagstone path, vegetable beds gone to seed, shrubs, barrels, crates, a tipped handcart, a log pile. |
| StreetLamp_A (Lamp) | 270 / 102 / 32 | 1.0 | Cast-iron street lamp with a swan-neck arm; placed by StreetWear on abandoned streets (9 % of segments, a third knocked askew). Burnt-out cars at the kerb reuse Wreck_Light (Part.CarWreck, 3 %). |

Models are authored at real proportions (W = D = 1, height H) and normalized to the unit box at export; `CityRenderer.RuinKit` (in `Put`) pulls a recipe's height toward `size.xz × H` (0.8–1.25) and picks the variant from the instance position. Colour: palette × baked AO plus grime toward the ground, soot along every break line and a low-frequency hue/value drift (TownAsset.export), surface ids for the brick / concrete / roof-tile / sheet maps. Abandoned streets (unheld compounds and the old showcase streets, `CityRenderer.StreetWear`): dust drifted against one kerb, patched or broken asphalt, crack lines, rare fallen masonry, lamps and car wrecks, all hashed per segment (a few quads, at most two instances). Lot aprons of an unheld town are dustier. Perimeter T-walls (`Def_wall`, build_defenses.py): two slabs per section with a seam, chipped tops, lifting eyes, stencil plates and drainage slots (456 / 160 / 68 tris, same footprint). Ready for the atlas path (per-model UVs) when it lands: the parts are separate primitives with clean palette keys.

**Destroyed stage (s3) and rubble (env-art, 2026-12-12), se_buildkit:** wall shells of a destroyed building now stand as jagged walls to about a half (one in four to two thirds) of their height instead of uniform knee-high stubs; rubble heaps are lumpy heightfield mounds with chunks sitting on the surface and sized with the mound (were smooth grey ellipsoids); charring is soot at the broken tops and noise patches instead of every face burnt. All 21 keys × 4 stages and their LODs rebuilt (`BuildingStats.txt`).
<!-- /section: buildings -->

## Blight creatures and structures

<!-- section: blight -->
Source: `tools/blender/build_horde.py`; drawn by `HordeRenderer` with `SE/HordeLit` (procedural motion in the shader, data baked into the models).

| Creature | LOD0 / 1 / 2 tris | Grade | Notes |
|---|---|---|---|
| Crawler | 3,598 / 1,000 / 402 | B | |
| Husk | 3,200 / 950 / 474 | B | Hunched, reads well. |
| Spitter | 3,598 / 1,000 / 300 | B | |
| Mauler | 4,500 / 1,300 / 642 | B | Oversized arms. |
| Broodsac | 3,600 / 1,000 / 336 | B | |
| Colossus | 9,000 / 2,600 / 696 | B | |
| Hive | 9,999 / 2,800 / 606 | B | |
| Leaper (2026-12-12) | 3,600 / 1,050 / 426 | B | Lean low body, hind legs folded with knees above the back (the coil reads in silhouette), raking hooked forelimbs (arm pivot .12, .4, .22), pincer head opening sideways, quills, whip tail. |
| Bloater (2026-12-12) | 3,800 / 1,100 / 408 | B | Taut membrane sack lit green from within (glow), boils and veins in the SAC region so the whole thing swells, tiny head, stumpy legs, slime strands. |
| Screamer (2026-12-12) | 3,600 / 1,050 / 534 | B | Gaunt upright herald, ribbed chest, long clawed arms (pivot .12, .74, 0), glowing throat sac, four-way trumpet jaw (opens on the rear/shriek), quill crest. |
| Heart (2026-12-12) | 12,000 / 3,400 / 620 | B | Hive-like mound split open over a glowing beating core (SAC), caged by nine fused bone ribs (SPINE sway), pustules, veins, roots. |
<!-- /section: blight -->

## Props, vegetation, wildlife, wrecks, ruins and projectiles

<!-- section: props -->
| Asset | Source | Tris | LODs | Grade | Notes |
|---|---|---|---|---|---|
| TreeBroadleaf | build_trees.py + FoliageAtlas | 788 (was 448) | Lo 274, _lod2 6 (cross-card) | C → B- | 2026-12-12: crown of six lobes, each a shell of crossed two-card tufts; normals blend lobe and crown outward, so it lights as lumpy masses; no longer an umbrella from the side. Far band now the cross-card impostor (MeshKit.DeciduousFar). |
| TreeFir | build_trees.py | 546 (was 294) | Lo 110, _lod2 8 | C+ → B- | Each branch carries a second crossed sprig (depth from the side); denser painted impostor; far band = cross-cards + a flat sprig. |
| TreeOak, TreePoplar (new species) | build_trees.py | 876 / 600 | Lo 288 / 236, _lod2 6 / 6 | B- | Broad low crown / tall narrow column. Not drawn until the world agent mixes them into the scatter (REQUESTS.md). |
| FoliageAtlas.png | build_trees.py | 1024 × 1024 (was 1024 × 512) | — | B- | Top half: the twig cluster and fir sprig (unchanged art); bottom half: four whole-tree impostors (broadleaf, fir, poplar, oak) for the cross-card level. |
| Procedural trees, bushes | VegetationMeshes.cs | — | lo | C | Fallback. |
| BirdUp / BirdDown / BirdPerch | build_wildlife.py | 148–172 | — | B | Tiny on screen. |
| Wrecks (vehicle, air) | WarzoneRenderer / WorldMeshes.Battlefield | — | — | C | Generic hulls, burnt tint, sized per type. Being replaced by the typed wrecks below (world agent wiring, REQUESTS.md). |
| Wreck_Tank / _TankTurret / _Apc / _Truck / _Light / _Gun / _Heli / _Jet (2026-12-12) | build_props.py | 2,076 / 368 / 1,048 / 1,600 / 672 / 552 / 422 / 356 | _lod1 at ~30 % | B- | Burnt palette (burnt paint, rust, soot, ash on decks) by noise patches plus a crumple pass; tank turret knocked askew with the gun drooping and a track thrown, separate thrown turret for cook-offs; APC roof caved, wheels burnt to rims, ramp down; truck canopy bows bare, bed tipped; scout cage bent; gun tipped on a wheel; heli boom snapped, blades in the dirt; jet broken with scattered panels. env-art 2026-12-12: big panels split into cells and burnt PER VERTEX (se_meshkit Asset.colour_fn): smooth soot over the tops, rust blooms on the flanks, dirty paint surviving low on the hull, ash on decks, bare-steel scrapes (2,488 / 450 / 1,554 / 1,836 / 888 / 680 / 598 / 664 tris). Still box-built shapes: torn plates, open hatches and debris would lift them to B. |
| Rubble mounds RubbleMound_A/B/C (env-art 2026-12-12; the town ruin houses, hall, frames and yard removed 2026-12-23, allruins) | build_town.py | 1,392–7,686 | _lod1 / _lod2 | B- | The heaps of the destroyed-base look (Part.RubbleA / CollapseB / RubbleC); WorldMeshes.CollapsedBlock is the fallback. |
| Defense props, mechanical parts | WorldMeshes.Defenses / Mechanical | — | — | C+ | |
| Projectiles | Effects (billboards, tracers) | — | — | B- | Particles rather than meshes. |
<!-- /section: props -->

## Progress log

- 2026-12-13 roads agent: country road shading (SERoads.hlsl), Blender bridge kit with damaged and collapsed states (build_bridges.py, CityRenderer.Bridges.cs), damaged-bridge decode, deck height fixes, dev roads scenario. See the roads handoff at the top.

Newest first.

<!-- section: progress -->
- 2026-12-13 unit art: infantry fully on the atlas (kit colours, scuffed team helmets, faces, hands, boots), per-man variety (InstancedLit, claimed and released), SoldierSimple0/4 operational figures (MeshKit, UnitRenderer and Emit colour), barracks kit re-seated (UnitRenderer, UpgradeKit), aircraft panel lines and helicopter stub-wing panels, carrier stowage. See the handoff at the top.
- 2026-12-12 art lead 2 (atlas round): SEM2 + `_SE_UnitAtlas` texture array (ModelLibrary), atlas branch and tiling mode in InstancedLit (claimed, released), se_atlas.py, build_tank_atlas.py (tank remodel), build_atlas_vehicles.py (13 vehicles and aircraft re-baked with LODs and split LODs), ATLAS_MODELS.txt guard in build_military, UnitRenderer team-marking colour for atlas vehicles and aircraft and aircraft perspective compensation (claimed, released). All checked in the showcase (shots/art/atlas_*, r2_*, r3_*). Notices to env-art and base-art in REQUESTS.md.
- 2026-12-12 env-art (environment art agent, round 1): town ruin kit in live Blender (port 9877) — build_town.py with RuinHouse_A/B/C, RuinHall_A, RubbleMound_A/B, RuinFrame_A, TownYard_A and their _lod1/_lod2; CityRenderer parts ShellB/ShellC/ShellD/CollapseB/Yard with a per-instance variant pick and natural-height clamp (RuinKit in Put), HistoricalBlock lays a yard and an industrial hall; abandoned-street wear (StreetWear: dust drifts, patches, cracks, fallen masonry) on unheld compound roads; se_buildkit destroyed stage rebuilt (taller jagged walls, heightfield rubble, patchy soot), all Bld_* stages re-exported; wreck burn gradients (build_props + an opt-in colour hook in se_meshkit). Captures: D:/Projects/se_scratch/shots/env/ (before_*, after_*).
- 2026-12-12 art lead (stylised-realism round): infantry remodelled in live Blender (se_soldier.py, se_skin.py, build_soldiers.py rewired; old box-figure code removed), two-bone skinning in InstancedLit's skinning block (claimed and released), skeleton re-proportioned, aim poses with cheek weld, all 7 roles × 3 LODs + SEA2 installed and checked in game (showcase). Tank gun remodelled. Docs: VISUAL_DIRECTION (style, proportions, budgets, bake), ANIMATION (uv0.y contract, skeleton). Release note bullet in Troops, vehicles and creatures.
- 2026-12-12 art lead (round 2), items 5–6: casualties take the squad majority stance (figStance) → die_kneel / die_prone (UnitRenderer.Casualties.cs, claimed and released); hull-down pose in AddVehicle with the posture passed from the unit flags (UnitRenderer.cs, claimed and released). Release notes added (models, LODs, Blight newcomers, trees, stance deaths, hull-down). Round 2 ends here; the handoff list above is current.
- 2026-12-12 art lead (round 2), item 4 (wrecks): new build_props.py — eight typed wrecks with `_lod1` (via se_lod.export_lods), burnt palette entries, `weather()` (crumple + noise patches) and `rotated()` helpers. Request to world for WarzoneRenderer wiring.
- 2026-12-12 art lead (round 2), item 3 (trees): build_trees.py rewritten for lobed crowns with crossed tufts, crossed fir sprigs, TreeOak / TreePoplar, cross-card `_lod2` for all four; atlas 1024² with painted impostors. MeshKit far band uses the `_lod2`s. preview_views gained `--atlas` (EEVEE, textured, alpha-clipped).
- 2026-12-12 art lead (round 2), item 7 (static LODs): `se_lod.export_lods` (bases, defenses: re-run builders in DETAIL mode, export as `_lod1/_lod2`, area-guarded part dropping), `build_buildings --lods-only` (`_lod2` for all 84 stages, `_lo` threshold 1,400). Decimate now keeps the modifier's own face attributes (nearest-face transfer only as a fallback): fixed emblem plates turning dark. Requests: client-perf (draw building lod2); the base/defence request is ticked.
- 2026-12-12 art lead (round 2), item 2b (Blight newcomers, lead's request): Horde_Leaper/Bloater/Screamer/Heart 0–2 in build_horde.py on the stand-ins' layouts and pivots (3,600–12,000 / 1,050–3,400 / 408–620 tris). HORDE_MANIFEST merges rows on a filtered build.
- 2026-12-12 art lead (round 2), item 2 (vehicle LODs): se_lod.py builds `_lod1/_lod2` for 17 vehicles and aircraft + tank trims by re-running the builders in DETAIL mode, merging parts through UnitRenderer's pivots (tracked prop scale pre-divided), adding the track loop (open band / solid) and simple wheels, dropping parts by size and thinness (area/3L), then a gentle collapse (≥ 80 %). Reviewed in preview_views (scratch lods/lod2/lod3 sheets). Request filed to client-perf for drawing them.
- 2026-12-12 art lead (round 2), item 1 (procedural vehicles): Ifv, IfvTurret, Scout, FieldGun, Mortar, ReconDrone, StrikeDrone, CivilianCar authored (build_support.py) and mapped in MilitaryMeshes.UseAuthoredModels (MeshKit.Car follows CivilianCar). UnitRenderer (claimed, one line): IFV team plates at y .379 on the new front deck.
- 2026-12-12 lead, item 2 (bomber): remodelled with LOD1/LOD2 through `build_military.py` (new `bomber()`; the script now takes an optional list of model names to write). Installed Bomber, Bomber_lod1, Bomber_lod2.
- 2026-12-12 lead, item 1 (infantry): new clip set (36 clips, SEA2) and smoother models with LOD1/LOD2 baked for all 7 roles; SoldierRig SEA2 + fallbacks + blend encoding; shader two-pose blend; AddRigged state machine (posture, suppression, stance transitions, crossfades, stance fire and reloads, fire on the move, flinch, idle variants, work); deaths by `dv`. Shared edits: `se_meshkit.export(split_angle=)` (opt-in), GameBootstrap kill call passes `e.DeathVariant` (one line). Release notes: "Troops that move like soldiers".
- 2026-12-12 lead: catalog round 1 written from the SEM1 headers and a contact-sheet review (scratchpad `units.png`).
- 2026-12-12 lead: the domain subagents were stopped by the usage limit before editing anything (verified: no art files changed). Under the new 10-agent cap the art lead works inline, one item at a time.
- 2026-12-12 lead: VISUAL_DIRECTION.md and ANIMATION.md written; `ModelLibrary.GetLod`/`LodCount` added (LOD naming `<name>_lod<n>` plus legacy names).
<!-- /section: progress -->

## Shots for the final capture pass

<!-- section: shots -->
- Close zoom (camera distance ~6), a rifle squad halted, calm: men idle at different phases; within 30 s some look around or check weapons. No lockstep.
- Close zoom, a squad ordered to attack-move into contact: rifles shouldered while advancing (`walk_aim`), shots layered on the move; on halting, stance changes play `to_kneel` (no pop).
- Close zoom, a squad under heavy fire (suppression 2–3, posture prone): men drop one after another (`to_prone` or `dive`), fire prone, reload prone; pinned men cower.
- Close zoom, a squad bounding (posture 3) and a broken squad (posture 4): crouched sprint vs. a backward-glancing run.
- Close zoom, deaths: a mortar or artillery hit (blast throws), a flamethrower or burning kill, rifle kills (three different falls). Bodies must lie on the ground, not sink or float.
- Engineers building or repairing: kneeling at work.
- Check for any soldier rendering black, invisible or exploded (would mean the SEA2 reader or the shader blend failed).
- Round 2: an IFV (exo_infantry) next to a tank at battle zoom: taller slab hull, smaller turret with autocannon and missile box; the two team plates sit ON the flat front deck (not buried, not floating).
- Round 2: scout buggy, field gun with its crew, mortar team set up, recon and strike drones in flight, city traffic cars: authored models, nothing black, inside-out or offset from its wheels (scout wheels drawn by the renderer at x .239).
- Round 2: a Blight match with Leapers, Bloaters, Screamers and the Heart (Purge): sculpted models instead of the code stand-ins; telegraph poses (coil, swell, rear) still look right on them.
- Round 2: a forest at mid and far zoom: fuller broadleaf crowns from the side; the far band shows leafy cross-card silhouettes (check for shimmer or a visible card edge; revert MeshKit.DeciduousFar/ConiferFar to DistantCanopy if it shimmers).
- Round 2: a kneeling squad and a prone squad taking casualties: die_kneel / die_prone instead of standing falls.
- Round 2: a tank ordered hull-down (posture 6): sits slightly lower, nose up.
<!-- /section: shots -->
