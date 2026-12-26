# Construction graphics: buildings going up (fb/construct, 2026-12-26)

The user: "work on the construction graphics and visuals, they should be improved". Scope chosen: buildings going up, turrets and defences included.

Cut from 8f2cb951. Client visuals only. The server change is limited to capture staging (`stageConstruct`, dev scenario `fbconstruct`), which no game, rule, wire format, save or tick path touches. Day-night is untouched.

## Before

- **Buildings under construction:** `ComposeBuilding` drew one generic five-step site (`ComposeSite`). It was always the same 0.95 x 0.75 plot whatever the building's size: an orange-fenced brown pad, a cone of spoil, a slab, six posts and a crane mast. It rose in 20 % steps and never resembled the building it would become.
- **Defences:** `DefenseSite` (in `CityRenderer.Defenses.cs`) showed a squashed copy of the body with a few posts.
- **Upgrades:** `UpgradeScaffold` drew a few poles round the HQ and the defences only.
- **Completion:** the finished model swapped in with no transition.

## Change: one generic staged building site (`Cities/CityRenderer.Construction.cs`, new)

Every structure under construction is drawn by the same site, scaled to the structure's own measured bulk: every facility, house, HQ, defence, turret and any future model. So is every level, tier, perimeter or wall upgrade in progress (`bu`, seen by everyone). There is no per-type work, so the turret lane's new models get it automatically.

### Finished look, captured
- The structure's finished look is composed once with the ordinary recipe. This is a detached `ComposeBuilding`, exactly like a building patch, with the compose state saved and restored. Its instances are kept.
- **Bulk measured from the meshes:**
  - `ModelLibrary.TryProfile` is a new 16x16 sampled height profile per model, recorded at decode.
  - Each item splats its profile into a 48x48 grid in the site's frame. Heights are taken above the floor, so paving and aprons drop out.
  - The footprint is the height-weighted 4–96 % span of the cells standing clear of the ground. Lamp posts, crates and yard props do not stretch the site.
  - A 12x12 height map drives the scaffold, shutters and footings. It is capped at 1.5x its 75th percentile, so a mast does not raise the scaffold.
- **Side effects undone:** nothing of an unfinished structure acts finished. Its turret mount, embrasure, smoke stacks, badge anchor and destruction stage are removed. The turret head is kept for the site to lower on at the end.

### Stages, tied to the record's progress (eased between snapshots)

| Progress | What shows |
|---|---|
| 0–12 % | Plot graded to bare earth. Survey stakes with orange tape mark the footprint. A mesh fence goes up with a gate. An excavator digs (it swings, with dust puffs) and throws spoil heaps. |
| 10–30 % | A rebar mat in the pit inside timber formwork. The slab is poured across it from one side while a mixer truck stands by. |
| 24–52 % | The frame rises: columns (steel in primer from era 2, concrete before) with ring beams and slab edges at each storey, and rebar standing out of the column heads. Welders on the top floor throw sparks. Scaffolding wraps the bounds bay by bay and lift by lift, with braces and green debris netting. |
| 36–92 % | The structure itself rises from the ground up (reveal clip, below): raw concrete, timber shutter boards at the working edge, a dark wet pour line and dim insides. Workers stand on the scaffold deck at the working edge. A lorry with materials comes on big sites. The roof is the last thing to close. Turret heads are lowered onto their ring from 80 % on a crane line. |
| 88–100 % | The raw tint gives way to the paint. The scaffold is struck from the top (95 %). |
| Done | The rest of the scaffold drops over 1.2 s, dust rolls off the site and a flash rings out in the owner's colour (`StageDust` + `UpgradeFlash`). The pad and fence go. The finished building is already drawn under the site (no frame without one). |

- **Field defences** (turret, bunker, AA battery, guard post, AT emplacement and the like): no frame, crane, lorries or hut. They go up in formwork lifts: timber shutters follow the outline of the part still rising, footings are poured under the structure only, and the earth is stripped where the position stands. Scaffolding goes up only on a tall one (guard post, AA mast).
- **Upgrades:** the finished building stands in scaffolding that rises by quarters with `bu`. It has its workers, materials and, on big buildings, the crane.
- **Big sites** (bulk half-width ≥ 0.26) get a tower crane. It slews and lifts loads near the camera, and its hook works to the reveal height.
- **Materials:** stacks (bricks on pallets, rebar bundles, timber, pipes) by the gate and a site cabin. Workers in hard hats and hi-vis vests are posed hammering, carrying or welding. A paused or waiting site stands still: no workers or sparks, and the crane is parked.
- **Progress without a bar:** the stage, the reveal height and the scaffold height are readable at every zoom. The existing progress UI is unchanged.

### Reveal clip (`SE/InstancedLit`, `_SE_Build`)
- The site draws the captured instances through copies of their own materials with culling off and `_SE_Build` on.
- The instance colour's alpha carries `1000 + raw * 128 + (clip + 2)`.
- The vertex stage decodes it. The forward, shadow and depth passes clip above the reveal height, so shadows rise with the building too.
- The forward pass then adds:
  - raw concrete over the paint;
  - timber shutter boards with plank seams in the top 0.022 on wall faces;
  - a darker wet top on flat faces;
  - a dark pour line;
  - unfinished insides at 40 % brightness, with flipped normals.
- Materials without `_SE_Build` skip all of it with one branch.

### Kit models (`tools/blender/build_construction.py`, new, own work)
- The models are `Cn_bay`, `Cn_bay_brace`, `Cn_net`, `Cn_fence`, `Cn_mast`, `Cn_slew`, `Cn_hook`, `Cn_dig_base`, `Cn_dig_top`, `Cn_mixer`, `Cn_hut`, `Cn_stack_a/b/c` and `Cn_worker_a/b/c/d`.
- They are SEM1 on the vertex-colour path, 84–1,500 tris each.
- They reuse `Fw_spoil` and `CargoTruck`.
- They are procedural Blender work with no external assets.

### Cost and level of detail
- Sites follow `StructureStore.Revision`, scanned at most four times a second.
- **Captures:** 0.8 ms a frame, nearest first, for sites within the middle LOD only.
- **Level of detail:**
  - Near: full detail and animation.
  - Middle: scaffold as ledgers, decks and standards per lift, perimeter columns only, a static crane, no fence, plant or workers.
  - Far: a handful of boxes. Sites never captured get a raw block.
- Site geometry is regenerated only when a site's shown progress or LOD moves past a step (at most about 7 times a second). It is gathered into a few instanced batches per kit piece, part or model slot.
- Animated pieces (workers, crane top and hook, excavator house, sparks) are rebuilt per frame for near sites only.

### Hooks
- `CityRenderer.ComposeBuilding`: `if (ConstructionOn) return;` for unfinished buildings, and the capture records the site's position.
- `Animate`, `Draw` and `Dispose` call `UpdateConstruction`, `DrawConstruction` and `DisposeConstruction`. The old crane activity runs only with `-perf-off construct`.
- `UpgradeScaffold` returns early, which covers its call in `Defenses.cs` without editing that file.
- **`Defenses.cs` is not edited.** `DefenseSite` is simply no longer reached while the new site is on.
- `GameBootstrap` drains `CityRenderer.ConstructionFx`. Weld sparks and digging dust play near the camera only. Completion plays dust and a flash.
- `ModelLibrary`: the sampled height profile.
- `-perf-off construct` restores the old sites, the old upgrade scaffold and the old crane activity.

## Captures

- **Shots:** `D:/Projects/se_scratch/fb/construct_shots/{before,after}/cons_*.png`, from scenario `fbconstruct` (`node tools/fb-shots.mjs --scenario=construct`).
  - The scenario stages a Tier III home base with a depot at 10 %, a power plant at 35 %, barracks at 60 %, motor works at 85 %, and an airfield at 97 % that finishes on camera.
  - It also stages a heavy weapons level upgrade (`bu` 2) and a field line on the shore: a turret at 45 %, a bunker at 70 %, an AA battery at 20 %, a guard post at 90 % and a finished turret.
  - Each is shot at combat and tactical zoom, with close shots of the defences and operational overviews.
- **Sheets:** `construct_shots/sheets/`.
  - `pair_*.jpg` sets each before beside its after.
  - `sheet_stages.jpg` shows 10/35/60/85 %, before row over after row.
  - `sheet_defences.jpg` does the same for the defences.
  - `sheet_finish_after.jpg` shows the completion sequence.
- **Release-note picks:** `construct_shots/picks/construct_{1_stages_before_after,2_frame_and_walls,3_finishing,4_turret_formwork}.jpg`.

## Performance

- **Setup:** stress scene at 1920x1080: `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90`.
  - Before (8f2cb951) and after were run alternately, three times each, plus `-perf-off construct`. Logs are in `construct_shots/v_*`.
  - The stress scene rebuilds destroyed buildings as constructions, so it carries hundreds of live sites.
- **Result:** no regression.

| Segment | Before (fps, mean of 3) | After | -perf-off construct |
|---|---|---|---|
| warmup | 40.3 | 40.2 | 40.9 |
| far | 42.8 | 42.6 | 42.5 |
| middle | 38.4 | 38.9 | 37.5 |
| close | 37.6 | 39.1 | 36.3 |

- **p95:** within ±2 ms per segment.
- **Main thread:** `city.Animate`, which includes the sites, is unchanged at about 1.06–1.08 ms.
- **Two fixes from the first A/B rounds:**
  - Completion bursts are capped (one per 0.3 s, none from the operational view). A battle completes dozens of buildings at once.
  - Far sites draw a raw block instead of the whole structure's instances. Before that fix, the far segment showed about 2 ms more GPU time.

## Open issues

- **Formwork shapes:** field shutters follow a 12x12 height map. Round positions get octagonal or stepped shutters, and an odd cross where a gun ring meets its pit.
- **Bunker berms:** a few back panels can stand a little proud of the berm.
- **Square footprints:** non-field sites use a square footprint. An L-shaped or very sparse facility gets a full rectangle of scaffolding round its bulk.
- **Hidden base:** the graded pad (0.013 over the floor, so it shows over a paved plot) hides the lowest 0.3 m of a rising structure until completion.
- **Unpositioned buildings:** city buildings without `x/z` take their exact parcel position only once captured (middle zoom or nearer). Far away they use the record's tile centre.
- **Turret head:** lowered on a line from 80–94 %. No staged turret sits in that window, so the shots don't show it.
- **Sound:** construction has no audio of its own; the existing audio is unchanged.

## Release notes

- Buildings now go up in visible stages: the plot is graded and fenced, foundations are poured, a frame and scaffolding rise, then walls and roof fill in from the ground up, raw concrete first and paint last.
- Construction sites fit the building being built, at every size, with workers, welding sparks, an excavator, a mixer truck, material stacks and a tower crane on big buildings.
- Turrets and other field defences go up in timber formwork lifts, and a turret's gun is craned onto its ring near the end.
- Upgrades stand the building in scaffolding that rises with the upgrade.
- When a building finishes, its scaffold comes down, dust rolls off the site and a flash in the owner's colour marks the moment.
