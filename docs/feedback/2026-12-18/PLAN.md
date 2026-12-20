# Feedback pass 2026-12-18: development plan

Source: [NOTES.md](NOTES.md) (copied from `Desktop\Screenshots`) and the seven screenshots in this folder.
Mapped against `feature/unity-client` at `5e57ceb` (2026-12-14). Every request in the notes appears below exactly once,
numbered `R1`–`R57` so that agents, commits and release notes can cite them.

**Where:** `server` = authoritative Node sim (`server/sim`), `unity` = client (`unity/Assets/ShatteredEmpires`),
`art` = Blender / mesh work (`tools/blender`, `Rendering/*Meshes*.cs`). **Size:** S < half a day, M 1–2 days, L 3–5 days, XL more than a week.

Every finished item also gets a line in the next version's release notes (running list).

---

## Status board (lead-maintained)

Development started 2026-12-19 06:00. Each lane works in its own worktree `D:/Projects/se_scratch/fb/<lane>` on
branch `fb/<lane>`, and the lead merges into `feature/unity-client`. Lane progress files:
`docs/feedback/2026-12-18/progress/<lane>.md`. Legend: `[ ]` queued, `[~]` in progress, `[x]` merged.

| Lane | Items |
|---|---|
| rules | [x] R17 · [x] R26 · [x] R45 · [x] R46 · [x] R19 · [x] R24 · [x] R31 · [x] R42 · [x] R30+R39 · [x] R29 |
| air | [x] R14 · [x] R33 · [x] R34 · [x] R35 · [x] R50 · [x] R18 · [x] R32+R38 |
| ai | [x] R54 · [x] R9+R20 · [x] R10 · [x] R55 |
| polish | [x] G1 · [x] G2 · [x] R36 · [x] R40 · [x] R27 · [x] R3 · [x] R53 · [x] R48 |
| fire | [x] R1 · [x] R5 · [x] R4 · [x] R15 · [x] R52 · [x] R6 · [x] R28 |
| blight | [x] R7+R8+R21+R56 (Mire) |
| upgrades | [x] R49 · [x] R47 |
| fieldworks | [x] R22 · [x] R51 · [x] R23 |
| pop-in | [x] R37+R41 |
| biomes | [x] R13 · [x] R12 · [x] R2 |
| art | [x] R44 · [x] R16+R43 |
| verification (last) | [x] compile, tests, benches, 8-AI spectate pop-in sweep, 20× 4v4 durations, 100k Blight bench, screenshots (round 5 reported 2026-12-19; open: match-length lever, wildfire spread, burning-ground wash, mid-zoom rivers, jet remodel, release-notes title and summary) |

---

## Screenshots: what each one shows

| File | Problem | Fixed by |
|---|---|---|
| `good-environment.jpg` | Reference for the target look: dense dark boreal/winter forest with a clearing around the base | R12, R13, R2 |
| `trench-previous.jpg` | A trench line drawn as a log/timber run in the ground. This is how barbed wire should read | R22 |
| `decorative-issues.jpg` | Base props don't match the art: flat grey crate boxes on a slab with blue rails, bare black poles, a toy-sized tree, oversized black hedgehogs next to tiny sandbags | R16, R43 |
| `level-labels.jpg` | The yellow building-level chevrons float off the roofs (on the parapet edge, on the ground next to the AFV shed) | G1 |
| `popin.jpg` | Trenches around a base show only their dark shadows/scars. The trench meshes haven't streamed in | R37, R41 |
| `dotted-river.jpg` | When zoomed out, rivers draw as a dashed white line, like road markings or broken foam strips | G2 |
| `little-car.jpg` | The "little cars": an orange civilian car from `Cities/TrafficSystem.cs` (presentation-only traffic, `MaxCars = 360`, no server meaning) | R3 |

---

## Workstream A: Fire, nukes and lasting battlefield damage (server + unity)

Several items depend on each other here. Build A1 first because A2–A5 reuse it.

| # | Request | Current state | Work | Where | Size |
|---|---|---|---|---|---|
| **R1** | Forest fires start from heavy forest combat, roll across the land, leave it barren and burnt, and recover slowly | `flames.js` handles flamethrowers. `battlefield.js` holds scorch/smoke. Nothing spreads | **A1. Wildfire simulation.** Add a per-tile `fuel` value (forest density) and a `heat` value. Combat in forest tiles (explosions, flame weapons, burning wrecks) adds heat. Past a threshold the tile ignites and spreads to forest neighbours, with wind from `weather.js` biasing the direction. Rain suppresses spread. A burnt tile becomes `burnt` (no tree cover, ash ground) and recovers through `ash → scrub → young → forest` over game minutes. Make it deterministic and time-sliced (a burning-frontier list, never a full-map scan). Send the fire front and burnt mask in the snapshot as a compact bitfield/RLE | server `battlefield.js`/new `wildfire.js`, `protocol` | L |
| **R5** | Fire damages and slows troops without killing them | – | Units in a burning tile take damage that clamps at 15–20% of max HP (never lethal from fire alone) and a ~40% speed penalty. Infantry avoid burning tiles in path costs | server `actionCombat`, `actionNavigation` | S |
| **R4** | Nukes leave the same burn and spark fires in nearby forests | `EffectsRenderer.Nuke.cs`, fallout in `MISSILE_PROJECT` | Ground zero sets `burnt` inside `core` and ignites forest tiles out to the shockwave radius (A1 handles the spread) | server `missiles.js` | S (after A1) |
| **R15** | Nuke: a rolling shockwave and a dust cloud across the ground that knocks down trees and starts fires | `shockwave.js`, `EffectsRenderer.Shockwaves/TerrainShock/Mushroom.cs` | The server shockwave front moves outward at a fixed speed. Trees it passes are flattened, pointing away from ground zero (a fallen-tree state for each vegetation instance), and A1 ignitions go off where the front passes. The client draws a ground-hugging dust torus (instanced billboards on a GPU ring, lit by the fireball), a condensation ring, and trees tipping over in a wave | server + unity | M |
| **R6** | Better flames for flame troopers (now the rifle squad's Flamethrowers upgrade, R47) and forest fires, and better smoke | `EffectsRenderer.Flame.cs` | Replace the flame with flipbook fire (Blender smoke-sim render → 8×8 atlas), soft particles, heat distortion (`EffectsRenderer.Distortion.cs` exists) and ember sparks. For forest fires, draw the burning front as a ribbon of instanced flame cards along the front edge plus a tall drifting smoke column (shared with `BattleSmoke`), lit from below at night | unity + art | M |
| **R52** | Battlefield damage takes 8× longer to recover: more rubble, fallen trees and burnt ground, a more war-torn feel | `recovery.js`, `FadingMarks.cs`, `WarzoneRenderer.cs` | Multiply every recovery and decay constant by 8 (craters, scorch, wrecks, rubble). Raise the decal and instance budgets so the extra marks are not culled early. Persistent fallen trees (from A1/R15 and shelling) and rubble piles at destroyed buildings. Check the snapshot size after a 45-minute match | server + unity | M |

## Workstream B: Nuke rules and flight (server + unity)

| # | Request | Current state | Work | Size |
|---|---|---|---|---|
| **R26** | Nuke costs 50% more and does 50% more damage. Two missiles wipe a base completely | cost 1440/1140, damage 1500, `structure .82`, `hq .72`, `hardened .7` | Cost goes to **2160 / 1710**. A flat ×1.5 on the fractions would one-shot the HQ (`.72×1.5 = 1.08`), which breaks "two to wipe". Tune the fractions instead: facility core `≈.6`, HQ `≈.55`, hardened `×.85`, edge raised, and `radius` widened so the whole ring of sites is covered. Then two hits leave 0 HP on every structure of a tier III base. Add a sim test: two missiles on a max-tier base → no structures left | S |
| **R45** | Nukes hurt friendly units too (except in Blight) | Damage applies to hostiles only (fallout explicitly "hostile ground troops") | Remove the owner/team filter for strategic warheads when `objective !== 'horde'`. The AI launch check already uses `radius` for own-forces safety: make it count allies too. Show a warning in the targeting circle UI when your own forces are inside | S |
| **R18** | Missiles sometimes come out of the ground | `EffectsRenderer.Missiles.cs`; silo doors in `CityRenderer.SiloDoors.cs` | Build the flight curve from the silo's mesh-top height (the terrain-sampled launch point), not y=0 or the hex centre. Vertical boost phase, then pitch over into a ballistic arc whose apex is never below the terrain plus a margin along the path. Clamp each frame to `max(curve, terrainHeight + 2)` | S |

## Workstream C: Air war (server + unity)

| # | Request | Work | Where | Size |
|---|---|---|---|---|
| **R14** | With air units selected, clicking your base sends them home. Air orders become **Strike / Attack / Patrol**. Patrol sets an area where they engage enemies | Right-click on an owned airfield/HQ with air selected → the `return` order (`actionFlight` already has a landing mode). Add an air-order mode strip to `Hud.Air.cs`: **Strike** = one pass on a point, then return. **Attack** = engage the target until it is dead or you are out of ammo. **Patrol** = drag a circle; loiter there and engage anything that enters | server `actionAir/actionFlight`, unity `Commander.Air.cs`, `Hud.Air.cs` | M |
| **R33** | Raise the cruise altitude and the AA engagement altitude; aircraft dip down only to attack | Raise cruise `alt` and the AA engagement envelope together, so AA still reaches them. Attack runs get a dive-in / climb-out profile in `actionFlight` | server + unity flight interpolation | S |
| **R34** | Strike bomber: a rolling bomb run in one direction, rearm after 3 runs, a long arc to line up again | Bomber state machine: `approach → run (straight line, bombs walk along the line at a fixed spacing) → egress → wide turn (radius ~3× current) → line up`. Count 3 runs, then RTB to rearm (`airfields.js`). The run direction is fixed at commit time | server `airOperations.js` | M |
| **R35** | Warthog strafe: fire should not change direction during the run | The `gun_run` aim point is re-targeted mid-run. Lock the run vector at the start; tracers walk along that fixed line (`EffectsRenderer.GunRun.cs`); no re-aim until the next pass | server + unity | S |
| **R50** | Flares should actually fire when an aircraft has them | `flares` exists only as a damage multiplier (`incoming`) | Emit a `flare` event when a missile/AA launch targets an aircraft with the flare mod. The client draws a burst of bright flare particles, falling and arcing, with a short smoke trail. The decoy chance comes from the upgrade tier | server `actionCombat` emit + unity `EffectsRenderer.Air.cs` | S |
| **R31** | Drones: cheap swarm units you build in large numbers, which explode on their targets. Very weak to AA | `oneway_drone` 125/80, tier 3, capacity 2 | Rework the cost to about 45/25, capacity 0.5 (or a separate drone cap), build time ~5 s, queue in batches of 5. Low HP, AA does ×3 to them. They fly as a swarm (boids on the client, one group on the server). Detonate on contact with an AoE. Merge the role with `strike_swarm`, or retune it as the "heavy swarm" | server defs/balance, unity swarm rendering | M |
| **R32 R38 R39** | Better AA visuals. AA vehicles are hard to recognise. AA and rocket trucks are the wrong size next to the other vehicles | – | AA: a clear twin-barrel or quad-launcher turret with a radar dish, plus tracer streams / missile trails reaching up with airbursts at altitude. Rebuild the AA vehicle and the rocket truck in Blender at the shared vehicle scale in `WorldScale.cs` (tank = reference). Run a size line-up shot of every vehicle side by side as an acceptance screenshot | art + unity `MilitaryMeshes.cs`, `EffectsRenderer.Air.cs` | M |
| **R55** | The AI almost never builds air units and can't use them when it does | → Workstream H (H4) | | |

## Workstream D: Unit roles and weapons (server + unity)

| # | Request | Work | Size |
|---|---|---|---|
| **R30** | Missile truck → a HIMARS-style launcher: drive into position, set up, launch; clear arcs, no leading the target; best against static targets; slow to set up and pack up; rebuild the model | `missile_battery`: new states `mobile → deploying (≈6 s) → deployed → packing (≈5 s)`. It can't move while deployed or fire while mobile. Missiles fly a high, clearly visible arc to the **aim point captured at launch** (no lead), so moving units dodge them and buildings don't. High building damage, low damage to vehicles in motion. Model: a 6×6 truck with a box launcher pod that elevates when deployed, outriggers/jacks that come down, and launch blast. Client animation for each state | L |
| **R29** | Better animations and projectile paths for the indirect-fire units | Mortar, field gun and SP artillery: recoil and crew loop (`UnitRenderer.Recoil.cs`), muzzle flash with a dust ring. Shells follow true ballistic arcs with a visible tracer/smoke trail at long zoom, an apex height that scales with range, and an incoming whistle | M |
| **R42** | Autonomous tank gets a railgun: a clear blue blast, slower fire, more damage | New weapon `railgun` in `weapons.js`: about 2× damage and 2× cooldown, armour-piercing. Client: a charge-up glow, then an instant bright blue beam with a lingering ion trail, a blue muzzle shock ring and a small screen-space distortion | M |
| **R24** | Bunkers spray a much more continuous MG stream; bunkers are the anti-infantry choice | `burst: { shots 6, gap .3, rest 2.7 }` | Long bursts (about 20 shots, gap .08, rest .6), lower damage per shot so DPS against infantry rises ~40%, a strong `vsInfantry` multiplier and a weak `vsArmor`. Client: a continuous tracer ribbon (every 3rd round a tracer) and a brass/dust kick | S |
| **R47** | Remove the rocket-launcher upgrade from riflemen; give them grenades. **(Follow-up 2026-12-18:)** a rifle upgrade adds flame troopers to the squad instead of rockets, and the flamethrower is no longer its own unit | Remove the rocket line from rifle_squad (`baseMenuDefs`/`actionUnitUpgrades` `MECH`). Add two rifle lines: **Flamethrowers I–III**, which converts 1/2/3 men of the squad into flame troopers (they fire the existing `flamer` weapon and `flames.js` cone, with ground burning against the Blight; the tiers add range and burn time), and **Grenades I–III** (a short-range thrown AoE against infantry and cover; the tiers add count, radius and cooldown). **Delete the standalone `flame_squad` unit** (`actionDefinitions.js:238–248`, `SQUAD_MEN`, `SQUAD_HP_PER_MAN`, `weapons.js`, its `Fireproof Suits` line, icons and the client roster) and migrate saved flame squads to rifle squads that have Flamethrowers II. The barracks drops back to 4 units (R49). A mixed squad needs per-man weapons on the server (the squad fires its rifles and its flamers on separate cooldowns) and per-man kit on the client (`UnitRenderer.UpgradeKit.cs`: fuel tanks and a pilot light). The anti-vehicle role stays with `anti_armor`. Check that Blight balance still holds with flamers behind an upgrade (`docs/balance/BLIGHT_HORDE.md`) | M |
| **R48** | Shrink the small munitions (rocket launcher, grenades). Gunfire should never make an explosion | Scale the RPG and grenade meshes and VFX down to the infantry scale. Audit `EffectsRenderer.Combat.cs`: small-arms hits get dust puffs and sparks only, with no explosion prefab. Explosions only for weapons with `blast > 0` | S |
| **R46** | Engineers don't count towards the troop limit | Engineers are auto/free but still have `capacity: 2` | Skip `def.auto` units in `armyCapacity()` and set engineer capacity to 0 | S |

## Workstream E: The upgrade system (server + unity UI)

**R49. Standardize upgrades: every building has 4 units × 4 upgrades, each upgrade has 3 levels, and every level makes a real difference in function.**

The roster already fits: barracks (rifle, AT, mortar, special forces), vehicle works (IFV, armoured car, mech inf, tank),
heavy weapons (support truck, field gun, SP artillery, AA), airfield (heli, fighter, recon drone, bomber), advanced lab
(drone, autonomous tank, strike swarm, missile truck). Today each unit has **one** 3-tier line (`d.upgrade.tiers`).

1. Data model: `d.upgrades = [line×4]`, each `{ key, name, tiers: [3 × { cost, time, effect }] }`. Change `b.ug[unit]`
   to `b.ug[unit][line]`. Keep one research project per building at a time (or allow two at tier III, as a balance call).
2. Design 80 lines (20 units × 4). **The user approved this design on 2026-12-18; build it without a further sign-off step.** Each tier must change **how the unit works**, not only add a percentage: a new
   ability, range band, ammunition type, armour against one weapon class, sight/camouflage, speed in a terrain type,
   rate of fire. Write them up in `docs/balance/UPGRADES.md` first. Example for the rifle squad: Flamethrowers (R47,
   flame troopers join the squad), Grenades (R47), Entrenching tools (faster dig-in, R51), Marksman (range +, a long-range shot).
   The barracks roster only has 4 units once `flame_squad` is folded into the rifle squad (R47).
3. Hook the effects into the existing seams (`afterFire`, `incoming`, `blastRadius`, `salvoExtra`, `rofMul`,
   `speedMul`, `sees`) and add new hooks only where needed.
4. UI: the building menu shows a 4×4 grid (unit rows × upgrade columns) with pips for levels. `UnitRenderer.UpgradeKit.cs`
   shows a visible kit change per line where it can be seen (grenades on belts, ERA blocks, rail barrel, and so on).
5. AI: `actionAIUpgrades.js` picks lines by the counter it needs.
6. Migrate saves: old `b.ug[unit] = n` maps to line 0 at level n.

Size: **XL** (most of the effort is design and balance). Agree it with the user before building (see questions).

## Workstream F: Defences, trenches, dig-in (server + unity)

| # | Request | Work | Size |
|---|---|---|---|
| **R17** | Trenches can't be destroyed | Remove trench HP/damage paths (`actionCombat`, `combat.js`, `actionEngineers` repair) and the client damage states. Blasts still hurt the troops inside (the trench protection rules stay) | S |
| **R22** | Draw barbed wire as a line in the ground, like a trench (see `trench-previous.jpg`), not as a defence building, and add tank spikes to it | Render the wire as a continuous run along its placed polyline: low pickets with sagging coils, built by the trench line-mesher (`TrenchRenderer`), not as a placed object. Put Czech hedgehogs at regular intervals along the run at the correct scale (≈1.2 m: the current ones are far too big, see `decorative-issues.jpg`). Placement becomes a drag-a-line tool like trenches. Server: wire slows infantry, spikes block vehicles | M |
| **R51** | Troops dig in by themselves: foxholes and small trenches, going prone or crouching to suit the expected fight | After N seconds idle in non-urban ground, an infantry squad gains `dug` levels 1→2 (foxholes → a shallow scrape line between them), with a cover bonus per level that is lost on moving. Posture comes from threat: prone when artillery or MG fire is expected, crouched when contact is near, standing/sitting when there's no threat (`UnitRenderer.Posture/Stance.cs`). Leave persistent foxhole decals (they decay with the 8× rule, R52) | M |
| **R23** | Base upgrades look bigger and clearer; base defence upgrades are easier to read | `CityRenderer.BaseDevelopment/UpgradeKit.cs`: each tier visibly grows the ring (a larger slab radius, taller HQ stage, a wall/perimeter step: sandbags → concrete → bastion walls). Defence upgrades: the turret model changes per level, a level badge, and a short upgrade "build-up" scaffold animation with a flash | M |
| **R53** | Right-clicking an item on the wheel cancels its production | `RadialMenu.cs` + `Commander.Rings.cs`: right-click on a queued item sends `dequeue` (it already exists server-side) and refunds | S |

## Workstream G: Graphics glitches and pop-in (unity)

| # | Request | Work | Size |
|---|---|---|---|
| **R37 R41** | Defences, roads, trenches and other map elements take a long time to appear. This must never happen (very visible spectating an 8-AI FFA) | Profile in the 8-AI spectate scenario. Likely causes: the per-frame build budget in `CityRenderer.BaseCache/StagedModels` and the trench mesh-job queue being too small, and building only after fog/visibility changes. Fix: (1) build all known static geometry of a region **before** it becomes visible (prefetch by camera frustum + margin), (2) give trenches/roads/defences a dedicated budget that never starves behind city buildings, (3) draw a cheap proxy (a merged LOD) immediately and swap in the detailed mesh later, never nothing. Acceptance: a scripted camera sweep over an 8-AI match at 30 minutes has zero frames where a known structure is missing | L |
| **G1** | Building level chevrons float off the buildings (`level-labels.jpg`) | Anchor the label to each facility's footprint roof height and centre (`CityRenderer.FacilityIdentity/LevelDressing.cs`), not to the slot centre with a fixed offset | S |
| **G2** | Rivers look dotted when zoomed out (`dotted-river.jpg`) | At the far LOD the river ribbon breaks into separate foam/highlight segments. Keep the ribbon continuous at every LOD and fade the foam out by distance (`Water.shader`, river mesh LOD) | S |
| **R36** | Reduce the pattern on the ocean | `Water.shader`: break up the tiling with two normal maps at incommensurate scales/directions, a large-scale noise to modulate them, and a distance fade of the normal strength | S |
| **R40** | Idle infantry drift across the ground. They may walk around while idle but must not slide | The root moves while the animation is in idle. Tie displacement to the walk cycle: idle wander = pick a point, play the walk at matched speed, stop. Zero velocity in idle. Check the server `infantryBehaviour.js` separation jitter as well (the client may be lerping toward a jittering target: add a dead-band) | S |
| **R3** | Look into the little cars (`little-car.jpg`) | They are `TrafficSystem` civilian cars (presentation only). **Decision 2026-12-18: remove them** from all matches (no `TrafficSystem` spawning outside menu/intro scenes) | S |

## Workstream H: AI (server)

| # | Request | Work | Size |
|---|---|---|---|
| **R9 R20** | One dynamic AI difficulty that plays like a fun human: pushes, defensive lines, good unit mixes | **Decision 2026-12-18: replace** Relaxed/Standard/Hard/Expert with a single **Adaptive** difficulty. Collapse `DIFFICULTY` to one entry and map old saves/lobby values to it. Remove the difficulty picker from the lobby (`MainMenu.Rules.cs`), but keep `blightDifficulty`, which is a separate setting. The Adaptive difficulty that runs `ai2/Director` with a rubber-banding "intent" layer: it measures relative strength against each opponent and shifts its `skill` values within a band (Standard ↔ Expert) so that it stays competitive without stomping. Behaviour beats: build-up → probe → a committed push with a combined-arms mix (template ratios infantry/armour/artillery/AA by era) → consolidate and dig a defensive line at the new front → a breather. Telegraph pushes (artillery prep first). Holds a front, retreats damaged units, counters what it sees. Varies its "personality" per match (turtler / raider / combined-arms) | XL |
| **R10** | 4v4 matches end within 15 minutes because one side plays better | Anti-snowball: the Adaptive AI band (above); team AIs coordinate (shared front assignment, they reinforce a losing ally); defender advantages scale with the attacker's lead (HQ armour, cheaper defences when under siege); a slower early tempo (first-push timing ~8–10 min). Target: the median 4v4 AI match lasts 30–45 min over 20 seeded runs with `tools` sim matches | L |
| **R54** | Allied AIs send troops to capture sites that their human teammate already owns (confirmed by the user 2026-12-18) | The capture-objective scoring in `actionAIOps`/`missions.js`/`actionCapture.js` excludes the AI's own sites but not sites held by **allies** (or it keeps a stale owner in `BeliefState`). Exclude every site whose owner is on the AI's team, refresh the belief on vision, and redirect those troops to defending the ally's site when it's threatened. Regression test: a 2v2 where the human holds a site and the allied AI never targets it | S |
| **H4 / R55** | The AI almost never builds air and can't use it | Add an air budget to production planning by era (≈15–20% of army value from tier II), and an AI air doctrine through the R14 orders: fighters on Patrol over its own front, helis/warthogs on Attack against armour, bombers striking static defences/bases, drones in swarms, recon on scouting. Retreat to rearm. Add AA when the enemy has air | M |

## Workstream I: Economy (server)

| # | Request | Work | Size |
|---|---|---|---|
| **R19** | Electricity is too low (always short of it, with plenty of materials). Raise it, and balance by making new cities 2× as expensive | Energy Generator `65 → ~110/min`, HQ energy `12 → 20/min`. Founding a new headquarters doubles (`400/120 → 800/240`), or scales with the number of cities owned (+50% per city: this curbs expansion more fairly). Sim-check the materials:energy ratio over 20 AI runs so that energy is not the binding constraint more than ~40% of the time | S |

## Workstream J: World, biomes and props (unity + art + server map gen)

| # | Request | Work | Size |
|---|---|---|---|
| **R12** | Denser trees; mixed and winter forests look great | Raise forest instance density 2–3× in forest tiles, cluster them (Poisson discs with gap noise) instead of scattering them, and thin them out sharply at the edges. Keep it within budget with the existing GPU culling and impostor LOD (`VegetationMeshes.cs`, `GpuCulling.cs`) | M |
| **R13** | New biomes: **rocky desert**, **boreal tundra** (large patches of trees and snow), **temperate with patches of autumn colour**. Each looks unique, is picked at random per map and fits into the existing map set | Add a biome profile (ground palette, tree species mix, rock density, snow coverage, fog/sky grade) selected per map from the seed. Authored maps can pin one. Desert: rock outcrop meshes, sparse scrub, sand/gravel ground, hot haze. Tundra: snow ground masks, dense spruce stands, frozen ponds. Temperate autumn: patches of orange/red deciduous trees. Server map gen (`procMaps.js`/`mapCatalog.js`) sends `biome`, and the tree/rock density fields follow it | XL |
| **R2** | Push the atmosphere and world generation further | Building on `good-environment.jpg`: height fog in valleys, low cloud shadows drifting across, tonal variation in the forest canopy, atmospheric perspective at a distance, sun-shaft grading by biome (`Atmosphere.cs`, `SunShafts.cs`, `StormSky.cs`) | M |
| **R28** | Rain makes the ground muddy with puddles, not shiny or reflective | Lower the ground smoothness while wet. Add darkened albedo, mud tint and puddle masks that fill in low spots (height-based noise), with ripple normals only in the puddles. Puddles dry slowly after the rain (`WeatherField.cs`, ground shader) | M |
| **R16 R43** | Ruined settlements and other accessory locations across the map are the wrong scale, and so are the decorative elements around bases, which also don't match the art (`decorative-issues.jpg`) | Audit every prop against `WorldScale.cs` (a person ≈ 1.8 m). Rebuild the base dressing set in the same art style as the facilities: proper generator/transformer units instead of grey boxes, utility poles with crossarms and wires, sandbags and hedgehogs at true scale, trees at forest scale. Rescale ruin footprints and outpost props (`WorldMeshes.Ruins.cs`, `CityRenderer.Outposts.cs`). Check with a scale line-up screenshot | M |
| **R44** | Redesign the base buildings, especially the resource and production buildings (they look strange and the scales are off). Compare with the base screenshots | Blender pass on the Materials Processor, Energy Generator, Barracks, Vehicle Works, Heavy Weapons and Airfield: consistent wall heights, roof details, readable function (conveyors/silos for materials, turbines/cooling for energy, vehicle bay doors for the works). Re-export through the `.bytes` model pipeline. Iterate with screenshots | L |
| **R27** | The minimap rotates with the camera | `Minimap.cs`: rotate the map texture/markers by the camera yaw, draw a fixed north indicator, and rotate click → world mapping by the inverse. Add a setting to turn rotation off | S |

## Workstream K: Blight redesign (server + unity), the biggest item

**R7 R8 R21 R56. Redesign the Blight entirely around horde mode: effectively unlimited on screen (100,000 at once,
performantly-ish), hordes that pile over each other with redesigned physics, and a single new enemy design.**

Today: 5+ creature types (Colossus, Leaper, Bloater, Screamer, Crawler), with per-creature server steering on shared
flow fields, packs (`hordePacks.js`), and a client `HordeBatch` drawing them instanced. That design does not reach 100k:
the server steps each creature, and the snapshot sends each creature.

**Architecture for 100k:**
1. **Server simulates density, not bodies.** The horde becomes a grid of cells (density, velocity, health pool),
   moved by the existing flow fields as a continuum (a cheap advection step). Combat removes density
   (kills = damage ÷ creature HP) and contact with defences applies damage. Fixed cost regardless of the count.
   Only the cells near players are "hot" (updated every tick). Cells far away tick at 1 Hz.
2. **Piling:** where the density at a cell exceeds its capacity (blocked by walls/wire), the excess becomes **height**:
   the horde stacks into a ramp that climbs walls once it is tall enough. This is the "piles over each other" behaviour.
   It is cheap (a height field) and it makes the threat visible. Wire and hedgehogs (R22) raise the cell capacity cost.
3. **Snapshot:** send per-cell density/height/velocity (quantized, delta-coded) instead of individual creatures. A few KB.
4. **Client generates bodies from the field.** A GPU compute pass spawns and moves individual instances inside each cell
   (stable IDs by hash so they don't flicker), stacked to match the height field, with GPU frustum culling and
   VAT (vertex animation texture) animation. Three LODs: a full mesh (≤ 2k nearest), a low mesh (≤ 20k), billboards/
   impostors (the rest). Death = a GPU ragdoll-lite tumble, then a decal.
5. **Targets:** 100k alive, server tick ≤ 4 ms for the horde, client ≥ 30 FPS at 1080p on the release-gate machine,
   snapshot ≤ 32 KB/s for the horde. Add a `HordeBench` scenario at 10k/50k/100k (`GameBootstrap.HordeBench.cs` exists).

**One enemy that flows (user direction 2026-12-18): "something that can be dynamically turned into a single horde
object then split ... dynamic and fluid."** The creature design and the 100k architecture become the same thing: the
server's density field *is* the horde object.

- **Rendering:** where the density is below a threshold, the client draws individual creatures (instanced, VAT-animated).
  Above it, it draws **one continuous surface** extracted from the density/height field (a GPU marching-squares
  heightfield or a screen-space metaball/fluid pass) with a flowing, animated material, and the individuals inside are not
  drawn at all. At the boundary, individuals swell and soften as they join the surface, and the surface pinches off into
  bodies at its thin edges, so the merge and the split are continuous. Cost scales with screen area, not count, so 100k is cheap.
- **Behaviour (server):** the mass is the density field from point 1, with piling = height (point 2). It **splits** where
  the flow fields diverge (a lobe peels off to flank round a wall end) and when it takes heavy damage (artillery
  blows it apart into individuals). It **merges** when streams meet. It climbs walls as one body once tall enough, and
  pours over the top as a tongue.
- **Gameplay:** fusing is a threat telegraph you can read: a growing mass is about to break a wall, so shell it apart
  before it gets there. Flame/fire stops fusion in the burning cells (ties into Workstream A). Hitting the mass costs it
  HP across the cell. Kill effects splash the surface.

**Simple designs (blockouts in `blight-mockups/blight_fluid_sheet.jpg`, made with `blight_fluid.py`; each row goes
scattered → streams fuse → one mass climbs the wall → split into flanking lobes plus a tongue over the top):**

| Option | Individual | Mass | Notes |
|---|---|---|---|
| **D. Mire** (recommended) | Glossy tar droplet with ember veins | A heaving black slick shot through with glowing cracks | Reads best at RTS zoom: the dark mass against any biome with ember highlights. The vein glow persists through the merge, so the mass and the bodies look like one material. Simplest to animate (blobby jiggle plus flow) |
| **E. Tendril** | Red worm-body | A ropey, braided writhing tide | The most organic motion. Bodies stay partly visible inside the mass. Red on brown loses contrast on some biomes |
| **F. Bloom** | Three-bulb fungal clump | A spongy growth that swells over walls | The most "living terrain". Needs its glow spots strengthened (they didn't show in the mockup). It reads like an infestation more than a horde |

**Decision 2026-12-18: the Mire.** Distinct creatures on top of the tar underlay (the user: "slightly more distinct
creatures that have this as an underlay"). There are no walls in the game, so it has to interact with the world that
exists, at the game's scale. Mockups: `blight-mockups/mire/` (`1_creature` … `5_base`, script `mire_world.py`).

- **Creature (art):** about 1 m at the shoulder and 1.4 m long (soldier 1.75 m, `WorldScale`). A hunched tar body on four
  limbs, clawed forelimbs, a spined back with ember cracks, ember eye slits, and belly drips that reach the ground. Glossy
  black with a noise-masked ember emission shared with the underlay, so body and slick read as one substance. LODs:
  ~1.9k-tri near, ~300-tri far, impostor beyond. Animations (VAT): run, wade (half submerged), climb, rise-from-tar,
  slump-into-tar (death), thrown (ragdoll-lite).
- **Underlay:** a surface built from the density/height field where density is above the fuse threshold. Creatures in
  thick cells are drawn wading, 25–65% submerged. In thin cells they run free and drip a trail. At the boundary, bodies
  rise out of the slick or slump back into it.
- **World interactions (server cost field + client response):**
  - Trees, buildings and wrecks are obstacles that the flow parts round and rejoins behind. Forest slows the mass and thins it into streams.
  - Barbed wire, hedgehogs and sandbags raise a cell's crossing cost: the mass piles into a ridge until its height beats the obstacle, then pours over (R22's wire line plugs straight in).
  - **Trenches flood:** a trench cell fills to the brim before the mass crosses. Troops in a flooded section take damage and slow down, or fall back along the trench.
  - Bunkers and base buildings get climbed when the heap reaches their height. A building under the mass takes damage, and the heap height on it shows the danger.
  - Vehicles get swallowed: damage over time, and immobilised until relieved, then they fight their way out.
  - **Artillery** blows holes in the mass, throws separate bodies clear (splash decals) and drops local density, so a mass splits into small groups.
  - **Fire** (R1/R6 and the flame troopers of R47) stops fusion in burning cells. The mass splits round a fire line, so fire can funnel it.
  - Rivers and water: the slick floats and slows down, and bridges become choke points.

Remove the old creature roster from the mode (keep the code behind a flag until the new mode is signed off). The
Blight UI, waves, difficulties and modes (Survival/Holdout/Purge/Versus/Outbreak) stay, rebalanced for the
density model. Size: **XL** (about 2–3 weeks of one-agent work; split it into server-field, snapshot, client-GPU, art).

---

## Dependencies and order

```
A1 wildfire ──► R4 nuke burn ─► R15 shockwave ─► R52 8× persistence
R22 wire-as-line ──► K piling capacity
R14 air orders ──► H4 AI air
R49 upgrade model ──► R47 grenades line, R51 entrenching line, AI upgrade picks
R13 biomes ──► R12 density per biome, R2 atmosphere per biome
R37 pop-in profiling ──► before any density increase (R12, R52) lands
```

**Suggested rounds** (≤ 10 agents total, leads working inline; one owner per file area):

| Round | Parallel lanes |
|---|---|
| 1. Quick wins and rules (S items) | R17, R26, R45, R18, R46, R47 (needs the per-man weapon work, M), R48, R24, R53, R19, R54, R35, R50, G1, G2, R36, R40, R27, R3 |
| 2. Systems | A1 + R5 (fire) · R14 + R33 + R34 (air) · R30 + R42 + R29 (unit roles) · R37/R41 (pop-in) · R22 + R51 (fieldworks) · K architecture spike (density field + 10k bench) |
| 3. Big features | K full (Blight) · R49 (upgrades, after design sign-off) · R13 + R12 + R2 (biomes) · R9/R10/R55 (Adaptive AI) |
| 4. Art and polish | R44 base buildings · R16/R43 props · R32/R38/R39 AA + rocket-truck models · R6 flames/smoke · R15 shockwave · R4 · R52 · R23 · R28 · R31 |
| 5. Verification | 8-AI FFA spectate pop-in sweep, 20× 4v4 duration runs, 100k Blight bench, screenshot review against this folder |

## Decisions (2026-12-18)

1. **Blight enemy: the Mire** (D). Distinct tar creatures over a fused tar underlay that merges and splits; world interactions in Workstream K. Mockups in `blight-mockups/mire/`.
2. **Adaptive AI** replaces all the existing difficulties (R9).
3. **R54:** allied AIs target sites their human teammate owns. Fix the team-ownership filter.
4. **R49:** the upgrade design is approved. Build it directly.
5. **R3:** civilian cars are removed from matches.
6. **R3 follow-up (2026-12-19):** the engineers' Utility Car upgrade is removed too (replaced by a non-vehicle engineer line).
7. **R9 follow-up (2026-12-19):** old difficulty names are removed outright: only Adaptive is accepted, no legacy advantages.
8. **R5 follow-up (2026-12-19):** keep fire's 20% HP floor, but fire bites a little harder and burning ground acts as a wall against the Mire while it burns.
9. **R1/R52 follow-up (2026-12-19):** burnt forest regrows in about 30 minutes (was ~36).
10. **HQ fourth unit (2026-12-19):** a cheap technical pickup with a heavy machine gun is added at the headquarters, fort and tier 2 outposts. Done on fb/technical, merged.
11. **Blight boss (2026-12-19):** every fifth wave forms The Worm from the swarm (gather, arc, dive, move underground, erupt) instead of a Colossus. Merged.
12. **Legacy Blight roster (2026-12-19):** removed; the Mire roster is the only one.
13. **Bush and density (2026-12-19):** replace the four-branch plant and make world-gen denser at no GPU cost.
14. **Mire anti-air (2026-12-19):** the user asked for a Mire counter to aircraft. Spore Spires grow under low aircraft and lob globs; the Worm swats low aircraft. Merged.
15. **R10 follow-up (2026-12-19):** the original problem (4v4 decided by minute 15) is fixed: 0/20 seeded matches end that early. The 30–45 min median target was not reached: median 55.8 min (quartiles 47.8–57.1). Late games stall because Final Assault forces keep fighting field armies, which resets their operation timer before they reach a base. Next lever (needs the user's call): operation design, map distance, or HQ durability.
16. **Air wing (2026-12-19):** the user asked for a real fighter jet and four units per building. Airfield: Helicopter, Warthog, Fighter Jet (new, `jet_fighter`), Bomber. Advanced Lab: One-way Drone, Recon Drone (moved), Autonomous Tank, Missile Battery. The Strike Drone Swarm is removed. One-way drones stay exempt from the AA cut (one hit kills). Merged.
17. **R10 operation fix (2026-12-19, user chose 'attacks push through'):** late operations march as one body in bounds and fight through field battles; home recall of far-out late armies tightened (80% of army, was 45%). 20 matches: median 56.1 (quartiles 48.5–62.4), 0/20 decided by minute 15. The 30–45 target is still not met; remaining levers are map distance, HQ durability or production rates.
18. **Late game (2026-12-19, user: supply past 300, more aggressive AI waves):** from minute 20 the supply limit rises +30 every 3 min (8 raises, Tier III up to 540; match total capped at 4,000 capacity) with +8% income per raise; AI waves, team offensives, a late siege factor, fewer Final Assault reversals. 20 matches: median 52.9 (Compass Rose 45.1, Iron Front 60.6 with 3 unfinished). Iron Front stalemates still open.
19. **Iron Front stalemates (2026-12-20, user chose option 3):** shorten the approach distances on Iron Front only (map size, start spread, routes); no change to AI, combat, economy or other maps. Lane fb/ironfront.
20. **Mire volume and swarm Worm (2026-12-20, user):** the Mire must be volumetric where dense (heaps growing vertically, creatures clambering over each other), frantic rather than relaxed, and not liquid-looking; the Worm must read as a flowing mass of creatures. Lane fb/mirevol.
21. **Flamethrowers additive + better fire (2026-12-20, user):** the rifle squad Flamethrowers upgrade must not replace rifles; the whole squad keeps shooting as usual and flame troopers add the flamer. Improve flamethrower, wildfire and burning-ground fire visuals; free assets allowed (licence fit for a public repo). Lane fb/flame2.
22. **HIMARS and air altitude (2026-12-20, user):** HIMARS rockets smaller, launched slowly along the tube axis, pod traversing like tank turrets, local launch light; aircraft fly higher and climb/dive to attack and in dogfights. Lane fb/airhimars.
23. **Mire contact (2026-12-20, user):** the Mire must pile up around trees, buildings and walls (heaps banking against them, creatures climbing them). Also finish the open Mire items: spire seams, white blotch check. Resume lane fb/mirevol.
