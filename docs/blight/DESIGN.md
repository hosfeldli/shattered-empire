# Blight design (zombie modes)

> **2026-12-19: the Mire has replaced the creature roster** (user sign-off; the roster, its packs, husks and the Colossus are gone from the code, and old saves pour their creatures into the Mire). Earlier note: **2026-12-18: being replaced by the Mire redesign.** One fluid enemy: distinct tar creatures over a tar underlay that merges into one horde mass and splits apart, built for 100,000 at once on a server density field. See [docs/feedback/2026-12-18/PLAN.md](../feedback/2026-12-18/PLAN.md), Workstream K, and the mockups in [blight-mockups/mire/](../feedback/2026-12-18/blight-mockups/mire/). The modes, waves and difficulties below stay; the creature roster and per-creature steering go.

2026-12-12, blight agent. User: "Balance out and improve the zombie modes." Inventory in [CATALOG.md](CATALOG.md),
numbers in [BALANCE.md](BALANCE.md). This file is also the **contract** between the blight subagents (§7).

## 1. Pillars

1. **Dread, then release.** Every mode runs on a tension curve: a quiet build-up you can see coming (tremors, the
   rot creeping toward you, a horn), a surge that breaks on your lines, a frantic hold, and a breather with a reward.
2. **Readable threats.** Every dangerous move is telegraphed for ~1 s with a sound, a pose and a ground marker:
   the Colossus raises its clubs before a slam and lowers its head before a charge, a Bloater swells, a Leaper coils,
   a Screamer rears its split throat. Good players react; bad positions are punished, not random luck.
3. **Counters, not stat checks.** Each creature asks a different answer (§3). Walls stop the swarm but not Leapers;
   Bloaters punish clumped walls; Screamers punish ignoring the backline; the infection punishes feeding infantry.
4. **Huge, cheap hordes.** Hundreds of bodies on screen; the server tick stays cheap (shared flow fields, time-sliced
   steering, no per-creature searches) and the client draws them all instanced.
5. **Clear endings.** Every mode except Survival has a win state; every mode has a loss state; the end screen says why.

## 2. Modes

Chosen with Victory = **Blight** (`objective: 'horde'`) and the rule `blightMode`; the difficulty with `blightDifficulty`.
**Outbreak** is a rule (`blightOutbreak: low | high`) on the other objectives.

| Mode | Fantasy | Win | Loss | Escalation | Comeback |
|---|---|---|---|---|---|
| **Survival** (default) | the endless firefight | none: score and best runs | every player fallen | waves + time pressure without end; elites past the cap | adaptive breather (§4); fallen ally's supply share goes to the survivors |
| **Holdout** | hold until relief comes | clear the final wave (*The Tide*: every hive surges, 2+ Colossi, no time limit) | every player fallen | fixed count per difficulty: 12 / 15 / 20 / 25 waves; wave N/total always shown | as Survival; the last 3 waves are announced |
| **Purge** | take the fight to the rot | burn every hive, then the **Heart of the Blight** (shielded to 25 % damage while any hive lives) | every player fallen | pressure grows 1.6× faster with time; hives regrow every 2nd breather while any live; each burned hive triggers a retaliation surge from the others | each burn pays out and pushes the rot back |
| **Versus** | who breaks first | the last team with a living player | your whole team fallen | normal waves split between the teams' bases; **spite**: a team's kill score adds up to +60 % budget to the rivals' share of the next wave ("sent by Red"); sudden death ×1.5 from wave 20 | the losing side kills less and therefore receives less spite; their risen dead still count against the leader |
| **Outbreak** (low / high) | a third party in a normal war | the normal objective | the normal objective | hives erupt in neutral land from minute 7 / 5, slow waves (every 150 / 110 s) at whoever is nearest; budget 45 % / 75 % | the hive's burner (most damage) takes the payout: a reason to fight over hives |

### Difficulty tiers (`BLIGHT_DIFFICULTY`)

| Tier | For | Budget | hp | dmg | time pressure | prep / breather | husks | supply | cap |
|---|---|---|---|---|---|---|---|---|---|
| Recruit | learning, casual co-op | .7 | .85 | .8 | .75 | 1.4 / 1.3 | .6 | 1.25 | .85 |
| Veteran | standard | 1 | 1 | 1 | 1 | 1 / 1 | 1 | 1 | 1 |
| Nightmare | experienced squads | 1.35 | 1.15 | 1.15 | 1.3 | .8 / .8 | 1.3 | .9 | 1.15 |
| Apocalypse | score chasing | 1.8 | 1.3 | 1.3 | 1.6 | .65 / .65 | 1.6 | .8 | 1.3 |

First-pass values; BALANCE.md holds the tuned ones (difficulty pass 2026-12-13: BALANCE.md §8). Score multiplier per tier: .6 / 1 / 1.5 / 2.2 (best-run tables are per mode and tier).

### Player count

Budget grows `1 + .55 (players − 1)`; the live cap 180 + 60 per extra player (max 600) × tier; hives 2 + 1 per extra
player. More players: more simultaneous fronts (spawn groups are spread over all hives and each player's base gets
its share of burrows), not just thicker waves.

## 3. Creature roles and counters

> **Historical (2026-12-19):** the creature roster described in this section (crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers, the Colossus), its packs, husk infection and per-creature steering were removed when the Mire replaced it. The Blight is now only the Mire (`server/sim/mire.js`) plus the nests (hives, the Heart). Kept for the record.

| Creature | Role | Behaviour | Telegraph | Counter |
|---|---|---|---|---|
| Crawler | swarm | fastest, hunts troops; **piles against walls and climbs over** once 3 are stuck there (1.4 s climb) | chittering pile at the wall | machine guns, mortars, tank coax; walls only delay |
| Husk | swarm | your risen dead | rising from the corpse (3.5 s) | do not feed infantry; vehicles and walls |
| Spitter | ranged | lobs acid over the swarm, splash | sac swells | outrange it: field guns, tanks, artillery |
| Mauler | brute | goes for walls and guns (hard field), batters through | raised forearms | AT, tanks, focused fire |
| Broodsac | carrier | bursts into crawlers on death | translucent, wriggling | kill it away from your lines (artillery) |
| **Leaper** | flanker | follows the **flank field** (around your guns), coils and pounces 1.2-3.2 onto infantry, over walls; pins the target | 0.8 s coil + ground marker on the landing point | interior guard troops, vehicles (cannot be pinned), move the target |
| **Bloater** | breacher | waddles to walls / defenses and bursts (structure damage ×3.5); killed early it pops short (35 %) | 1.4 s swell, ring marker of the blast | kill at range: artillery, tanks, mortars |
| **Screamer** | support | stays ~3.4 behind the swarm; shriek frenzies creatures within 3.2 for 6 s (speed ×1.3, damage ×1.3) | 1.2 s rearing, expanding ring | snipe the backline: marksmen, artillery, aircraft |
| Colossus | boss | slam (0.9 s wind-up, ring marker) and **charge** (1.3 s, line marker, tramples through) at a defense | raised clubs / lowered head | spread out, side-step the line, AT and air |
| Hive | nest | spawns, corrupts ground | – | burn it for supplies |
| **Heart** | Purge objective | shielded while hives live; spawns Colossi at low health | – | burn the hives first |

## 4. Behaviour (hordeCreatures.js)

> **Historical (2026-12-19):** the creature roster described in this section (per-creature steering; the flow fields remain, now feeding the Mire) (crawlers, husks, spitters, maulers, broodsacs, leapers, bloaters, screamers, the Colossus), its packs, husk infection and per-creature steering were removed when the Mire replaced it. The Blight is now only the Mire (`server/sim/mire.js`) plus the nests (hives, the Heart). Kept for the record.

- **Surge**: groups gather near their spawn for a moment then move as one body; each wave picks 1-3 approach lanes so
  it hits as a wall of flesh rather than a trickle. A creature near the front stops walking in a line: it fans out.
- **Flank**: a third field (`flank`) costs hexes inside your guns' reach higher, so Leapers (and a share of each surge)
  go around. Built only while flankers live.
- **Swarm buildings / break walls**: blocked creatures attack the obstacle; crawlers climb; maulers and bloaters breach.
  A destroyed wall emits `breach` and the fields rebuild early so the swarm pours through the gap.
- **Frenzy**: from Screamers; also the last 10 % of a wave's time limit (a final rush).
- **Time slicing**: creatures with no target in reach steer every 2nd tick (staggered by id, moving 2 DT); engaged
  ones every tick. Target picks every 5 ticks. Separation queries only while moving. Target: horde step ≤ 3 ms at 600 creatures.

## 5. The rot on the ground

Corrupted ground is a deterministic **organic** shape, computed the same way on the server (horde.js `rotJitter`, `paint`)
and the client (HordeRenderer `RotJitter`, `RebuildGround`) from the nest list (no per-tile traffic): tile `t` is rot of
nest `v` when `hexDist(t, v.tile) <= v.r + jitter(t)` with `jitter(t) = ((imul(t, 0x9E3779B1) >>> 0) / 2^32) * 2 - 1`
(±1 hex). The Heart's rot starts a hex wider and grows 2 hexes further. When a nest burns its rot **recedes**: it stays
on the wire (`hv` row flag 2) and shrinks a hex a second until gone (at most 20 s); the client draws it dried and grey.
The client draws the outermost ring as a wet, glowing bile front and the Heart's rot redder. (Tendrils along the flow
field were considered and dropped: the client has no flow field, and the organic edge reads well enough.)

## 6. Presentation

- A wave announces itself: tremor + horn + sky darkening + the threat arrows; the surge is audible before it is visible.
- At scale: a chorus audio layer driven by the live count (louder the nearer the biggest mass), elites smouldering,
  frenzied creatures redder and twitchier. Telegraph markers: instanced ground rings / reticles / lanes (HordeTelegraphs).
- HUD: per-mode objective line (Holdout: wave N / total; Purge: hives left, Heart shield; Versus: both teams'
  kills and spite; Outbreak: a compact badge with the hive count), mode and tier, the end screen (victory or defeat).

## 7. Contract (as built, 2026-12-12)

**Rules** (matchRules.js `RULE_CHOICES`): `game.rules.blightMode`, `blightDifficulty`, `blightOutbreak` (absent = default).

**Data** (hordeDefs.js): `CREATURES` (`blight_leaper` {pounce}, `blight_bloater` {blast}, `blight_screamer` {shriek},
`blight_heart` {shield}; crawler {climb}; colossus {slamWindup, charge}), `BLIGHT_DIFFICULTY`, `difficultyOf`,
`BLIGHT_MODES`, `capFor`, `scoreMultiplier`, `planRoster(L, players, rand, cap, budgetMul)`, `HORDE`.

**State** (horde.js, `game.horde`, v 3): `mode`, `diff`, `outbreak`, `clockAt`, `waveLimit`, `squad`, `teams`, `spite`,
`killsAt`, `lostAt`, `regrow`, `heart`, `heartStage`, `heartPrev`, `final`, `receding` [{tile, r, until, born}], `outcome`,
`erupted`, `fieldsDirty`, lane maps (§8, v 3): `lanes` [{key, name, opens, width, x, z, gx, gz, ax, az, path [[x, z, nx, nz]]}],
`next` / `cur` (lane indices of the next and the current wave), `cx`, `cz` (the starts' middle); fields `soft`, `hard`, `flank` (saved). Transient: `live` (id → unit), `count`, `blight`, `wire`.
Spawn groups carry `lane`, `team` and `ln` (lane index, -1 off lane maps); hives carry `lane`. Creatures carry `lane`, `holdUntil`, `rallyX`, `rallyZ` (surge), `abKind`, `abReady`,
`abUntil`, `abX`, `abZ` (abilities), `frenzyUntil`, `climbAt`, `burst` (a bloater that burst), `lw` (lane waypoint, 1-based; 0 off the lane). Player units may carry
`pinnedUntil` (a Leaper's pin; honoured by movement once the server agent adds it) and `trampledBy`.

**Events** `{k:'horde', o}` (keys reuse the Unity decoder's fields): `windup` {s, ty: slam | charge | pounce | swell |
shriek | climb, ax, az (creature), bx, bz (aim or landing), r (radius or lane width), f (seconds)}; `slam` (now after its
wind-up); `charge` {s, ax, az, bx, bz (end of the run)}; `pounce` {s, ax, az, bx, bz}; `blast` {s, bx, bz, r, h: 1 = dud};
`shriek` {s, bx, bz, r, f}; `breach` {a: tile, bx, bz, ty: structure type}; `surge` {bx, bz (rally point), d: count,
f: hold seconds}; `recede` {a, bx, bz, r}; `burn` gains ty `blight_heart` for the Heart.

**Wire** (`hordeWire`, built once per tick, shared by every viewer): `md` mode (0 survival, 1 holdout, 2 purge, 3 versus,
4 outbreak), `df` tier (0 recruit, 1 veteran, 2 nightmare, 3 apocalypse), `wv` Holdout's last wave, `hl` hives left,
`hs` Heart shield % (0 exposed, -1 none), `hh` Heart health %, `vs` [[team, kills, spite %, players alive]], `won` and
`how` once over; econ only, lane maps: `ln` [[gate x, z, approach x, z, state, opens]] (state 0 shut, 1 open, 2 next, 3 now), `lnn` names; `hv` rows [id, x, z, r, hp %, flag] with flag 1 = Heart, 2 = receding rot (id 0). `summary()` adds
mode, diff, final, won, how.

## 8. Lane maps: predefined approaches (2026-12-13)

User: "make some custom blight maps where they come from predefined directions and they don't spawn behind the player,
for the wave and unlimited defense modes" (Holdout and Survival; Purge works on them too, Versus on Last Bastion).

**Maps** (docs/maps/CATALOG.md §7): Hollow Vale, Mill Crossing, Citadel Hill and Saltcliff (`hordeOnly`, drawn once with
`symmetry: 1`, 1-4 co-op players, size 112), plus Last Bastion's four gates (half-turn map, also playable as a 2v2).

**Authoring** (mapCatalog `lanes`): `{ key, name, spawn, path, opens, width? }`: the spawn is where the lane's waves and
hives come up, `path` the waypoints in to the gate (its last point), `opens` the first wave that uses it, `width` the
half-width of its last stretch in hexes (default 5). `actionMap.blightLanes` resolves them to tiles (`game.mapHints.lanes`)
and refuses a lane whose spawn is not beyond its gate (`LANE_RULE`: 15 farther from the starts' middle than the gate,
within 60° of its bearing, 8 more ground steps, 40 from every start).

**The guarantee, in code** (horde.js):
1. On a lane map every source of a wave is a lane: its hive (hives grow only within 9 of the spawn of a lane open or opening within two waves, the Heart at the
   last lane's) or its spawn point. Nothing spawns elsewhere; tunnellers surface on the lane's path outside its gate.
2. On every map a group comes up only where no player building or ground unit stands within `SPAWN_CLEAR` (14). A held
   lane spawn falls back to points 6 and 11 further out round it (never nearer the players), then to the wave's other
   lanes; with all of them held the group waits and tries again every 2 s.
3. Creatures follow their lane's waypoints to the gate (`u.lw`, spread across the lane), then hunt on the flow fields.
4. Tests: test/blight-lanes.test.js (spawns against players and gates, held spawns, escalation, wire, saves) and the
   seal check in test/action-maps.test.js (with each gate's last stretch blocked, no spawn reaches a start on foot).
   The husks of your own fallen and a burst Broodsac's crawlers still rise where they died: they are not spawns.

**Escalation**: lanes open by wave; a wave uses every lane opened that wave, plus one lane for waves 1-5, two for 6-10,
and so on; The Tide uses all of them. The next wave's lanes are chosen when the breather starts.

**Telegraph**: the breather's notice and the 10-second warning name the gate (with its tile, so the alert jumps there), a
lane used for the first time gets its own critical alert; wire `ln` / `lnn` (econ, 1 Hz: gate, approach, state 0-3,
opens; names). Client: the banner's amber "Next wave through …" / red "Coming through …" line, edge arrows to the next
gate, minimap pings in the last 15 s of a breather, amber chevrons on the approach and a ring on the gate (red during the
wave; HordeTelegraphs), and the wave announcement names the gate. Lobby: a "Blight" tag, "Blight co-op · 1-4", lanes in
red on the preview.

**AI allies** (actionAI.blightStep): hold just inside the gate in use (from the last 15 s of the breather), fortify it
between waves (`fortifyGate`: bunker, sandbags, turrets, then heavier works; lost slots rebuilt), treat everything inside
the gates as held ground for expansion; actionAIWorks.threatAxes takes the gates as its threat axes.
