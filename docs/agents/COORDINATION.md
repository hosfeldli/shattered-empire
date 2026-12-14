# Multi-agent coordination (started 2026-12-12)

Several long-running agents work in this one working tree at the same time. Every agent and subagent must follow this file.

## Goal
Shattered Empires should look, feel, play and run like a AAA RTS:
- an 8-player free-for-all with 8,000 units and 4,000 buildings at 30 FPS or more on the client, with the server keeping its tick rate;
- epic battles, and troops that look real and behave well at small scale;
- fun balance, a perfect UI, strong zombie (Blight) modes and great maps.

Keep improving. You are not done after one pass. Work in rounds, as follows:
1. Catalog everything in your area in your progress file.
2. Plan a prioritised backlog.
3. Implement it yourself, one item at a time. Each item must land complete and consistent before you start the next.
4. Review the result against the AAA bar.
5. Grow the backlog and repeat.

Only stop when a fresh review of your entire area finds nothing significant left to improve, or your context is nearly used up. In that case, leave your progress file complete enough that a successor can continue.

## Hard rules
- **Agent cap (user rule, 2026-12-12): at most 10 agents in total across the whole project.** Lead agents do not launch subagents. Work inline, one item at a time. The main session decides any exception.
- **Release-notes limits:** every bullet in `docs/releases/0.9.0/notes.json` is at most 260 characters, with at most 14 bullets per block. Check with `node tools/release-notes.mjs validate 0.9.0 --allow-draft`; the checkpoint run on 2026-12-12 found about 40 violations. Merge or shorten bullets rather than adding more.
- **Testing (updated 2026-12-12):** the user approved a checkpoint, and the server, combat and blight agents may now run their benchmarks, sims and tests to measure their work. Don't overlap two heavy runs. Other agents still don't compile, test or enter Play Mode; the lead runs Unity compiles. The default rule is still no tests until development is done. The lead (main session) runs one final compile, test, benchmark and screenshot pass. Making assets is not testing: Blender headless preview renders of a model you are authoring are allowed.
- **Visual iteration (user rule, 2026-12-12):** the user judged the visuals low quality. Visual and motion agents now MUST look at their work: compile, enter Play Mode, and capture screenshots or short frame sequences after each change, then iterate. Judge against the AAA references (style: **stylized realism**, Iron Harvest or Northgard), never against the old version. **Editor lock (atomic, from 2026-12-13):** only one agent drives the Unity editor at a time.
  - Before ANY editor action (asset refresh, recompile, Play Mode, capture, script eval), run `node tools/agents/editor-lock.mjs acquire <your-agent-name> 600`. It waits up to 600 s; exit 0 means you hold the lock, exit 1 means it is busy, so keep working on code and try again later.
  - Hold it for whole sessions, never more than about 20 minutes, then run `node tools/agents/editor-lock.mjs release <your-agent-name>`.
  - Never touch the editor while someone else holds the lock, and never edit the lock file by hand. The old `docs/agents/EDITOR_LOCK` text file is retired. Use the `unity` CLI with `--project-path D:/Projects/shattered_empires/unity` (skill: unity-pipeline). The lead may build a player for wide captures. Save captures to `D:/Projects/se_scratch/shots/<agent>/`.
- **Server object shapes (server agent, 2026-12-12):** every new unit or building field must be added to `UNIT_KEYS` / `BUILDING_KEYS` in `server/sim/unitShape.js`. Never `delete` such a field; assign `undefined` instead. Mixed object shapes made the tick twice as slow. New long-lived game, navigation or civ fields likewise go in `GAME_LATE` / `NAV_LATE` / `CIV_LATE` in `server/sim/lateFields.js`. Don't add properties to typed arrays, and keep a numeric field's type stable (integer stays integer). After any snapshot change, run `node tools/scale-bench.mjs ... --verify`.
- No commits and no deploys. Drive the editor only under the editor lock above. Never commit anything from `unity/Assets/ShatteredEmpires/Runtime/Resources/Workshop/`, because Asset Store media is git-ignored and the repo is public.
- **Past games don't matter.** Saved matches, replays, persisted match data and stats from games that have already run may be discarded. You may change data formats freely, as long as you bump versions where the code checks them.
- **Performance budget for every change:**
  - Client: no per-unit GameObjects, materials, lights, allocations or UI elements; instance or batch everything; put costly effects behind the graphics quality tiers.
  - Server: no per-tick allocations in hot paths, and no added per-unit snapshot traffic unless the server agent agrees in REQUESTS.md.
- Add player-facing changes to `docs/releases/0.9.0/notes.json` (the running release notes). Log technical work in your area's log.

## Ownership
You may edit files you own freely. To edit a file you don't own:
1. Check the claims list below for an existing claim on it.
2. Add a line `path | agent | what | date` under Claims.
3. Make a minimal edit.
4. Remove your claim line when you're done.

If the Edit tool says a file changed since you read it, re-read it and merge your change in. Never overwrite another agent's work. Never revert uncommitted changes you didn't make: other agents' work is uncommitted.

| Agent | Owns |
|---|---|
| **server** (server engine) | `server/` core: `game.js`, `world.js`, `actionGame.js`, `actionNavigation.js`, `path.js`, `tacticalOccupancy.js`, `targetIndex.js`, `scheduler.js`, `hex.js`, `delta.js`, `snapBinary.js`, `protocol.js`, `worker.js`, `matches.js`, `index.js`, `persist.js`, `perfStats.js`, `cpuCores.js`, `telemetry/`, `docs/performance/PROTOCOL.md`. Movement execution, pathfinding, tick, networking, server behaviour and reliability. Optimises any server hot path on request (claim the file). |
| **client-perf** | `Core/`, `Net/`, `Runtime/Rendering/InstanceBatch.cs`, `ViewLod.cs`, `RenderResources.cs`, `WorldScale.cs`, the batching and LOD code in `Runtime/Military/` and `Runtime/Cities/` renderers, snapshot decoding in `Runtime/Session/`, `Core/Stress/`, PerfFlags, `tools/scale-bench.mjs`, `docs/performance/`. |
| **art** (models and animation) | `tools/blender/`, `Runtime/Resources/Models/`, `Rendering/ModelLibrary.cs`, `MilitaryMeshes.cs`, `WorldMeshes*.cs`, `VegetationMeshes.cs`, `SoldierRig.cs`, `MeshKit.cs`, `SurfaceTextures.cs`, GPU animation data and its shader code, `docs/art/` (VISUAL_DIRECTION.md, CATALOG.md). |
| **world** (environment, FX, weather, destruction, audio) | `Runtime/Effects/`, `Runtime/Terrain/`, `Runtime/Landscape/`, `Runtime/Battlefields/`, `Runtime/Audio/`, `Runtime/Camera/` (feel), `Settings/*.asset`, shared shaders in `Runtime/Resources/Shaders/` (except GPU animation), `server/sim/weather.js`, `docs/WORLD_VISUAL_PASS.md`. |
| **combat** (combat feel, micro behaviour, balance, AI) | `server/sim/`: `actionDefinitions.js`, `constants.js`, `weapons.js`, `combat.js`, `actionCombat.js` (logic; the server agent optimises it via claims), `military.js`, `missiles.js`, `shockwave.js`, `formations.js`, `fieldworks.js`, `battles.js`, `battlefield.js`, `actionAir.js`, `airOperations.js`, `airPlanner.js`, `actionFlight.js`, `actionUnitUpgrades.js`, `actionUpgrades.js`, `actionEngineers.js`, `actionGarrison.js`, the AI (`ai.js`, `ai2/`, `actionAI*.js`, `governor.js`, `planner.js`, `autonomy.js`); `docs/balance/`. |
| **blight** (zombie modes) | `server/sim/horde.js`, `hordeDefs.js`, `rebels.js`; `Runtime/Horde/`; `docs/blight/`. |
| **maps** (map generation and design) | `server/sim/`: `actionMap.js`, `mapCatalog.js`, `mapPreviews.js`, `authoredMaps.js`, `sketchMaps.js`, `terrainGeo.js`, `geology.js`, `roads.js`, `bridges.js`, `resources.js`, `deploy.js`; the map builder (via claims on UI files); `docs/maps/`. |
| **ui** (UI and UX) | `Runtime/UI/`, `Runtime/Input/`, `Runtime/Social/`, the input side of `Runtime/Session/Commander*.cs`, `Runtime/Resources/UI/`, `FieldGuide`, `docs/ui/`. |

Unowned or shared files (such as `GameBootstrap.cs`, `GameSettings.cs`, `SettingsView.cs`, `matchRules.js`, `economy.js` and `notes.json`) always go through claims, with minimal edits.

## Cross-agent requests
If you need something in another agent's area, append it to `docs/agents/REQUESTS.md` as `- [ ] to:<agent> from:<agent> â€” request â€” why`. Check that file at the start of every round, and tick and answer the items addressed to you. The lead relays anything urgent.

## Claims
<!-- path | agent | what | date -->

## Round 0.9.0 (from 2026-12-14)
0.8.1 was committed (03bd8a5) but never deployed. It ships inside 0.9.0; the notes now live in `docs/releases/0.9.0/notes.json` (draft).
User's order: Blight horde rework first, then the gameplay changes, then release, then a cinematic trailer.
- **blight-server**: the horde rework in `docs/balance/BLIGHT_HORDE.md`, server side (packs, scaling, reserve, no army limit in horde matches, kill bounty, save bug, pack weapons rules, trample, Flame Squad, wire). Owns `horde*.js`, `hordeDefs.js`; claims for `actionCombat.js`, `weapons.js`, `actionDefinitions.js`, `actionProduction.js`.
- **blight-client**: drawing packs as bodies in Unity (`Runtime/Horde/`, HordeBatch, GPU vertex animation, LODs, deaths, piles, climbing), plus the HUD unit count with no max.
- **fieldcraft**: trench protection (server), the drag preview showing which way a line of troops will face, and which way a trench will run (client Commander and overlay).
- **base**: troop production buildings flipped so their exits face outwards from the base centre, and units leave heading outwards (no remodelling); a building level mark on building icons and in the world.
- **ui**: Halo Wars-style build panel (upgrades on the left, units on the right, aligned rows), maxed upgrades disappear, and Settings toggles for friendly and enemy unit rings.
Each agent may run the tests, benches and Play Mode checks for its own work (editor lock rules apply). No commits, no deploys.