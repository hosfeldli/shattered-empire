# Blight catalog (blight agent's progress file)

Started 2026-12-12. Owner: the **blight** agent (docs/agents/COORDINATION.md). Files: `server/sim/horde.js`,
`hordeCreatures.js` (split out of horde.js on 2026-12-12), `hordeDefs.js`, `rebels.js`; `unity/.../Runtime/Horde/`;
`docs/blight/`. The design is in [DESIGN.md](DESIGN.md); balance tables in [BALANCE.md](BALANCE.md); the history of the
first version is [../gameplay-overhaul/HORDE_MODE.md](../gameplay-overhaul/HORDE_MODE.md).

## 1. Where the user asked for what

| Date | Request | Where |
|---|---|---|
| 2026-11-19 | "add a flood-like zombies mode like firefight from halo wars, it should be scary and intense and scale indefinitely" | HORDE_MODE.md (0.7.0) |
| 0.7.0 review | creatures "coloured like an infection, not a toy"; wave counter under Observing | 0.7.0 notes |
| 2026-12-12 | "Balance out and improve the zombie modes"; hordes can be huge (cheap server tick, fully instanced client) | this pass |

## 2. Modes and rule sets (state before 2026-12-12)

| Mode | How chosen | Teams | Win | Loss | Notes |
|---|---|---|---|---|---|
| **Blight survival** | Victory = `horde` (New Skirmish, lobby, Watch AI) | every seat on team 0, The Blight team 11; non-pvp seats cut to the format's squad (1-4, `matches.js hordeSeats`) | none (endless; score) | every player fallen (normal HQ-loss rules) → `Overrun on wave N` | the only Blight mode |
| Free Companies (rebels.js) | legacy strategic ruleset only (`game.js`, `isRebel`) | rebel civ | – | – | not a Blight mode: human raiders of the old ruleset; the action RTS never creates it. Left untouched. |

Rules that existed: `options.hordeCap` (40-400) and `options.hordePrep` (tests only). No difficulty, no mode choice.

**Added in round 1 (2026-12-12; see DESIGN.md):** match rules `blightMode` (survival / holdout / purge / versus),
`blightDifficulty` (veteran / recruit / nightmare / apocalypse), `blightOutbreak` (off / low / high: The Blight as a
third party in domination / control / operation). Parsed by `matchRules.js` (`RULE_CHOICES`), plumbed in
`actionGame.js` (setup for outbreak, versus keeps teams, `checkVictory` ignores The Blight and asks `hordeOutcome`
first) and `matches.js` (versus keeps the lobby's seats).

## 3. Creatures (wave-1 values, hordeDefs.js)

> **Historical (2026-12-19):** the creature roster described in this section (crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers, the Colossus), its packs, husk infection and per-creature steering were removed when the Mire replaced it. The Blight is now only the Mire (`server/sim/mire.js`) plus the nests (hives, the Heart). Kept for the record.

| Type | Role | hp | dmg | cd s | speed | reach | vsB | points | aggro | Special |
|---|---|---|---|---|---|---|---|---|---|---|
| Crawler | swarm | 30 | 3 | .9 | 1.18 | .16 | .35 | 3 | 3.4 | troops first |
| Husk | swarm | 48 | 3.5 | 1.0 | .95 | .16 | .4 | 4 | 3.2 | risen infantry, outside the budget |
| Spitter | ranged | 52 | 6 | 2.3 | .82 | 2.4 | .7 | 7 | 3.9 | splash .5 at 45 % |
| Mauler | brute | 260 | 20 | 1.8 | .74 | .2 | 4 | 16 | 2.6 | hard field, defenses first |
| Broodsac | carrier | 120 | 3 | 1.1 | .66 | .18 | .3 | 12 | 2.4 | bursts into 4 (+2/elite) crawlers |
| Colossus | boss | 2400 | 45 | 2.4 | .6 | .3 | 5 | 120 | 3 | slam .85; every 5th wave (+1 per 15) |
| Hive | nest | 900 (+15 %/level) | – | – | 0 | – | – | – | – | spawns waves, corrupts ground, regenerates 1 %/s out of combat |

Round 1 adds (first-pass numbers, the balance pass owns them): **Leaper** (flanker, pounce with a .8 s crouch telegraph),
**Bloater** (walks into walls and bursts; 1.4 s swell telegraph), **Screamer** (support; 1.2 s shriek telegraph, frenzy
nearby creatures), **Heart of the Blight** (Purge's final objective, shielded while any hive lives); Crawler **climb**
over walls; Colossus **slam wind-up** and **charge**.

## 4. Waves, spawns, scaling (survival as shipped in 0.7.0)

- Prep 75 s; breathers 40 s − 1.3 s/wave, floor 14 s; wave ends when cleared or after 80 s + 2.5 s/wave.
- Pressure `L = (wave − 1) + seconds / 240`; budget `30 (1+L)^1.3 × (1 + .55 (players − 1))`; hp × `1 + .07L + .0012L²`,
  dmg × `1 + .045L`, speed × up to 1.35.
- Live cap 160 (hives excluded); a wave fields ≤ `min(.85 cap, 14 + 5L)`; excess merges into elite levels
  (hp × 1.7^e, dmg × 1.32^e, size × (1 + .12e), points × 2^e). Round 1: cap 180 + 60 per extra player, max 600, × difficulty (`capFor`).
- Spawn groups of 8 from hives (or far ground), staggered over `6 + min(24, .6 wave)` s; bosses at half the window.
- Burrowing ambush from wave 8 (40 % + 3 %/wave, max 85 %): a quarter of the wave tunnels up 3.6-6.2 from a random player
  structure, tremor warning 4 s before.
- Supply drop each breather: 140 + 32 w materials, 35 + 10 w energy (half if not cleared). Hive burn: 260 m + 90 e (× 1 + .08 w), 600 score.
- Infection: a squad the Blight wipes out rises as husks (0.17 per man, ≥ 1) 3.5 s later; budget 40 % of the wave size per wave.
- Hives: 2 + 1 per extra player at the start; +1 per breather while below 2 + extra players + wave / 3 (max 9), not within 45 s of a burn.
- Corrupted ground: disk radius 2 → +1 per 30 s → 7 + wave / 6 (max 10); creatures on it regenerate 2 %/s and move 15 % faster.

## 5. Creature AI (hordeCreatures.js)

> **Historical (2026-12-19):** the creature roster described in this section (creature steering, specials and strikes; hordeCreatures.js now builds the flow fields and the infantry wound only) (crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers, the Colossus), its packs, husk infection and per-creature steering were removed when the Mire replaced it. The Blight is now only the Mire (`server/sim/mire.js`) plus the nests (hives, the Heart). Kept for the record.

- Two shared flow fields (multi-source Dijkstra over hexes from nav costs): `soft` (player structures + ground units),
  `hard` (structures, defenses at cost 0, others at 4). Rebuilt every 25 / 50 ticks; the search stops once every
  creature hex is settled.
- Target re-pick every 5 ticks (staggered by id) from `game.targets` within aggro, by role; steer straight within 4.5.
- Steering: jitter, separation (movers query), terrain pace, blight +15 %, 5 deflection tries on `nav.canStand`;
  blocked → attack the obstacle; nudge after 3 s.
- Strikes through `actionCombat.damageActionTarget` (weapon key `claws`).
- **Gaps (2026-12-12):** no flanking, no climbing, no surge, no telegraphs, every creature steps every tick (cost
  linear in creatures), AI allies are not Blight-aware (combat agent's AI; request filed).

## 6. Players and the AI

- Players: every civ is a normal action-RTS civ; supply drops to every living player; burned-hive payout to every living player.
- AI allies: the standard action AI (`planActionAI`); treats The Blight as an enemy civ but has no horde logic
  (it feeds the infection, does not burn hives deliberately, does not wall up before waves).
- Victory: `ActionGame.checkVictory` → `hordeOutcome`.

## 7. Wire and events

Snapshot `horde` block (hordeWire): `w ph t left live cap total lvl sc st boss hv th bw`, plus `el stats` at 1 Hz.
Creatures are ordinary unit records (compact `um` motion deltas; `snap-bin-v1` binary is coming from the server agent).
Events `{k:'horde', o}`: strike, spit, slam, infect, rise, burrow, tremor, spawn, roar, burst, hive, burn.

## 8. Client (unity/Assets/ShatteredEmpires)

| File | Owner | What |
|---|---|---|
| Runtime/Horde/HordeState.cs | blight | parses the `horde` block; `Pressure` |
| Runtime/Horde/HordeRenderer.cs, HordeBatch.cs | blight | GPU-instanced creatures (kind × 3 LODs), frustum culling, hive roots, corrupted-ground decals |
| Runtime/Horde/HordeMeshes.cs | blight | loads Horde_<Kind><lod>.bytes, code-built fallbacks |
| Runtime/Horde/HordeHud.cs | blight | wave banner, countdown, edge arrows, defeat screen, best runs |
| Runtime/Horde/HordeAudio.cs | blight | synthesized creature sounds, horn, tension bed |
| Runtime/App/GameBootstrap.Horde.cs | shared (claims) | wiring, horn, shake, minimap pings, sick light |
| Runtime/Effects/EffectsRenderer.Blight.cs | world | ichor, acid arcs, spores, eruptions, slam rings, hive fires |
| Resources/Shaders/HordeLit.shader | art (GPU animation) / world | creature pose on the GPU |
| tools/blender/build_horde.py | art | creature models |

## 9. Round log

- **Round 1 (2026-12-12):** split creature behaviour into `hordeCreatures.js`; mode / difficulty / outbreak rules
  plumbed; roster and tier skeletons in hordeDefs.js; DESIGN.md written. Four subagents were launched and then stopped
  by a usage limit before writing anything (git diff confirmed no partial edits); the agent cap (10 in total) then
  ruled out subagents, so everything below was done inline.
- **Round 1, inline:**
  - Server `horde.js` rewritten: modes (survival with regroup / fallen-ally comeback, holdout with The Tide, purge with
    the Heart, shield, regrowth and retaliation, versus with per-team fronts and spite, outbreak), difficulty tiers
    everywhere, `capFor` cap, time-pressure clock from wave 1, surges (rally points), lanes, organic rot + recession,
    `h.live` (no scans of game.units), wire built once per tick, v2 saves.
  - Server `hordeCreatures.js`: telegraphed specials (Colossus slam wind-up and charge, Leaper pounce and pin, Bloater
    swell / burst / dud, Screamer shriek and frenzy, Crawler climb over barricades), flank field, fan-out around
    structures, breach events with early field rebuilds, final-rush frenzy, time-sliced steering, no per-tick allocation.
  - `hordeDefs.js`: gentler-then-steeper `wavePoints`, new creatures' composition weights, `SCORE_MULT`, `planRoster` budget multiplier.
  - Client: 4 new kinds with code-built fallbacks, telegraph decals (`HordeTelegraphs.cs`), wind-up / frenzy poses in
    `HordeLit.shader`, leap arcs, organic rot with a glowing front and dried receding rot, chorus layer and 6 new sounds,
    HUD objective lines per mode, victory screen, best runs per map + mode + tier, `Rising` leak fixed.
  - Tests (`test/horde-mode.test.js`): rules, tiers, holdout win, purge shield and win, versus, outbreak, telegraphs, rot.
  - `tools/blight-sim.mjs`: headless runs of every mode × tier.

- **Blight maps (2026-12-13, blight maps agent; user: "custom blight maps where they come from predefined directions and
  they don't spawn behind the player, for the wave and unlimited defense modes"):** lane maps (DESIGN.md §8): four new
  co-op maps (Hollow Vale, Mill Crossing, Citadel Hill, Saltcliff) and lanes on Last Bastion; horde.js lanes (saved
  state v 3), SPAWN_CLEAR on every map, hives at lane spawns, waypoint following with a stall fallback, tunnellers in the
  lane, lane escalation, lane telegraphs (notices, wire `ln`/`lnn`, HUD line, edge arrows, minimap pings, ground
  chevrons); lane tuning (BALANCE.md §7); AI allies hold and fortify the gate in use; tools/blight-sim.mjs `--map`,
  `--human` and spawn checks; tests: test/blight-lanes.test.js and the seal check in test/action-maps.test.js.

- **Difficulty pass (2026-12-13; user: "the blight difficulty is way too high"):** every mode: wave budget 26 (1 + .6 L)^1.4,
  time pressure a level per 6 min, slower hp / damage growth, strains a level or two later and rarer, longer breathers,
  bigger drops, 25 % husks; tiers re-spread (Recruit eased, Nightmare / Apocalypse budgets raised to stay the challenge);
  Purge clock × 1.3, Versus spite cap 50 %, Outbreak budgets .4 / .65; The Tide counts as held when only wedged
  stragglers remain. Before / after tables: BALANCE.md §8.

## 10. Open items (2026-12-12)

- Server agent: honour `pinnedUntil` in movement (REQUESTS.md); a creature-lean snapshot record for `blight_` units.
- Combat agent: Blight-aware AI allies (wall up before waves, keep infantry back, burn hives, ignore The Blight's civ as a rival).
- UI agent: Mode / Difficulty / Outbreak pickers in New Skirmish, lobby and Watch AI; Field Guide entries.
- Art agent: Blender models for Leaper, Bloater, Screamer and the Heart (fallbacks are code-built today).
- World agent: effects for blast, shriek, pounce, charge, breach, climb, surge, recede (placeholders reuse the existing Blight effects).
- Next round ideas: Heart-specific attacks (spore barrage), a Versus "send" button that spends kill score on a targeted
  surge, hives that burrow tendrils toward the nearest base, a per-mode tutorial hint.
