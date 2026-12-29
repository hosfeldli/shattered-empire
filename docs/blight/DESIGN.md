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
5. **Clear endings.** Every mode has a win state (Survival since 2026-12-22: the relief wave; only the Endless variant
   goes on without end); every mode has a loss state; the end screen says why.

## 2. Modes

Chosen with Victory = **Blight** (`objective: 'horde'`) and the rule `blightMode`; the difficulty with `blightDifficulty`.
**Outbreak** is a rule (`blightOutbreak: low | high`) on the other objectives.

| Mode | Fantasy | Win | Loss | Escalation | Comeback |
|---|---|---|---|---|---|
| **Survival** (default) | hold until the relief column comes | hold **the last stand** (the relief wave: Recruit 20, Veteran 30, Nightmare 35, Apocalypse 40) for 3 minutes, or wipe it out (§9) | every player fallen | the wave director (§9): waves sized to your defence, a target loss that rises with waves and minutes | the director shrinks the waves of a squad that bleeds (down to the curve's floor); fallen ally's supply share goes to the survivors |
| **Endless** (`blightMode: 'endless'`) | the firefight for score | Survival's relief wave is banked as a win; the run goes on until overrun and stays won | – | as Survival, without end | as Survival |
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

## 9. The wave director, the army limit and the finish line (2026-12-22, blightcore)

**Why.** The user's 0.12.0 Survival run (match e61a5e: Last Bastion, Veteran, one human and one AI ally) could not be
lost. With no army limit the human grew to 4,235 units; by minute 130 they had killed about 844,000 creatures for 292
units lost, on 2,000-7,000 materials a minute, and quit on wave 70 after 236 minutes with nothing left to decide. Waves
were sized by the wave number alone, so a defence that outgrew the curve stayed ahead of it for ever.

**The director** (`server/sim/hordeDirector.js`; Survival, Endless, Holdout and Purge; Versus and an Outbreak keep the
plain curve):
- **Strength.** At each wave start: the defenders' army at health (cost × health share), their field works at health,
  their other structures × .3, and two minutes of their income (a three-minute average, sampled every 10 s).
- **Size.** `creatures = c × strength × phase`, held between the wave curve's floor (× .3 at wave 1 closing to × .55 by
  wave 12, × the time pressure) and its ceiling (× 1 at wave 1 opening by .12 a wave to × 4; at most 150,000). `c` is
  learned.
- **Target pressure.** Each wave aims to destroy a share of the defenders' value: 2 % + 0.25 % a wave + 0.05 % a minute
  (at most 20 %) × the tier's `press` (.6 / 1 / 1.3 / 1.6), × phase^1.5.
- **Learning.** The director measures what each cycle (wave start to the next wave start) cost the defence: the value of
  every unit and structure the Mire, the Worm or a Spire destroyed, plus half the value of damage that did not kill
  (`hordeCreatures.wound`). `c` becomes the coefficient the wave really fielded × (target / measured)^.4, at most ×1.15
  and at least ×.8 a wave. A defence that loses nothing meets waves ~15 % bigger each time until it does: a strong
  defence buys several waves of margin before the director catches up with it.
- **Tension curve.** Over each five waves: the breather wave after a surge (× .65), two build-up waves (× .85, × 1),
  a heavier one (× 1.12) and the surge with the Worm (× 1.35); the swing grows in over the first 15 waves. The floor
  takes the phase only downward, so a weak defence is not hit by a surge it cannot meet. The Tide and the relief wave
  add × 1.35 on top of the surge.
- **Time pressure.** The target rises with the minutes as well as the wave, and the floor grows 1.2 % a minute from
  minute 8: strong play buys time, not safety.
- **Hard tiers ease in.** In the co-op modes Nightmare's and Apocalypse's wave budget, creature health and damage grow
  from × 1 at wave 1 to the tier's full values at wave 15 (AI defenders on both were overrun on wave 5-6, before a
  defence could stand; the breathers, prep and payouts keep their tier values from the start).
- **Pace.** Co-op waves run to a limit of 70 s + 2 s a wave (was 80 + 2.5: the run to the relief wave takes about an
  hour; stragglers join the next wave as before).
- **Bounty.** A wave the director grows past the curve pays its kill bounty at √(curve / size) per creature, so the
  bounty of a wave grows only as the root of its size (bigger waves must not pay for themselves).
- **Readable.** Between waves the wire carries `nx`, the next wave's size as the director would set it now; the HUD shows
  it as NEXT WAVE ~12.4k, and the breather notice names it ("Next wave: about 12,400 creatures in 31 s").
- **Cost and determinism.** One pass over the units and buildings per wave and per 10 s sample; no randomness; the state
  is `h.dir` (`c`, the income average, the cycle's measured loss, a 12-wave log), saved with the horde state.
  Purge's retaliation surges scale with the last wave's size over the curve (× .6 to × 3).

**The army limit** (`hordeDefs.blightArmyLimit`, `actionProduction.armyCapacity`; `capacity.blight` on the wire): Tier I
160, Tier II 260, Tier III 360 capacity on Veteran, × 1.15 Recruit, × .92 Nightmare, × .85 Apocalypse, × a share that
shrinks 3.5 % a player past the second (at most 20 %). It does not grow late in the match (the Blight's own pressure
does). Field works need no capacity, so strength comes from positions (fire lines, trenches, wire, turrets) and
upgrades. A limit rather than upkeep: it is readable (the HUD's unit counter and its breakdown, "Blight army limit 360
at Tier III"), production already waits on it, and it bounds the server's work at 8 players.

**The finish line** (`BLIGHT_MODES.survival`): Survival's last wave, the relief wave, is **the last stand**: every lane,
the director's finale (× 1.35 on the surge), the curve × 1.3 and one more Worm. It has a timer: hold for 3 minutes (or
wipe it out) and the relief column arrives: the run is won (+5,000 × the tier's score multiplier, the end screen).
Holdout stays distinct: a shorter count (12 / 15 / 20 / 25), and The Tide has no timer: it must be cleared. **Endless**
(`blightMode: 'endless'`, a fifth mode in the setup) banks the relief as a won run and goes on; when it finally falls the
end screen reads "Relieved on wave 30, overrun on wave 41". Wire: `wv` (the relief wave, as Holdout's last wave), `rl`
(seconds until the relief arrives during the last stand), `en` (endless), `rv` (the wave it was relieved on).

## 10. The AI ally, the fallen ally's handover and the breather rewards (2026-12-22, blightally)

**Why.** In the user's 0.12.0 run (match e61a5e: Last Bastion, Veteran, one human and an AI ally) the AI ally was a poor
teammate. Its income fell from about 1,750 to 460 a minute while it kept 1,000-1,700 materials in the bank; its army fell
from 70 units to 13. From minute 31 it saved for a strategic missile against the Blight (the "stalemate" strike
programme), and it struck hives far from the gates mid-wave. Nobody held the far East Gate: the old gate hold only took
gates within 50 of home. When it died at minute 65 its units and income vanished with it.

**The AI as a defender** (`server/sim/actionAIBlight.js`, called from `actionAI.blightStep` on lane maps in co-op):
- **Sectors** (`blightSectors`, one pass a tick). A lane that a human visibly holds is theirs. A lane counts as held when
  the human has units or field works worth at least 250, and a quarter of their own total, within 14 of its gate. The AIs
  share the rest: lanes are handed out nearest first, with a load penalty (15 a lane already taken) so two AIs split them.
  A seat stood in by the AI for a disconnected player counts as human. Every lane has an owner, so the far East Gate is
  held, and a lane that opens later (the North and South Gates from wave 4) is garrisoned from the start of the breather
  before it opens.
- **Deployment** (`blightDefend`; from 25 s before a wave, and during the wave):
  - the infantry screen stands just ahead of each held gate;
  - the guns (artillery) stand 2.6 behind the screen;
  - the vehicles form a mobile reserve behind the lane under the most pressure.
  - An AI whose own lanes are quiet sends its army to the teammate's most pressed lane.
  - **Breaking.** A line that has lost 65 % of its peak strength in a wave (and the peak was worth it) falls back to the
    teammate's line (a human's first), else to the teammate's HQ, else home. The order is urgent, so it bypasses the
    plan's order budget.
- **Field works** (`fortifyLanes`, between waves). At each held gate that is open or opens within two waves: a bunker,
  wire, barricades, city turrets, a turret, more bunkers and an artillery post (one structure for each slot, remembered),
  and a trench across the gate every 150 s. The lane the coming wave uses comes first. A bare gate there (fewer than four
  works) is built on a low reserve, cheap works first. Otherwise the AI keeps a reserve of 150 materials (280 when its army
  is under 60 % of the limit).
- **Rebuilding.** A lost work leaves its slot empty and the next pass rebuilds it. A lost army is retrained by the normal
  production plan, toward the Blight army limit.
- **No strategic programme against the Blight.** Its rivals exclude the Blight. Hive strikes are only allowed in co-op
  when:
  - the army is at 70 % of the limit or more;
  - no wave is running;
  - more than 35 s of the breather are left.
  A strike in progress is recalled when the wave starts.
- **Hook for the Mire's moves** (miremoves lane): `blightThreat` reads `game.horde.moves`, a list of `{ x, z, n }`
  (where, and how many creatures). Each entry near a gate adds n (or 60) to the threat on that lane. When the director
  publishes its scheduled moves there, the AI reinforces the lanes they head for, with no change on the AI side.

**The handover** (`server/sim/hordeAllies.js`, from `ActionGame.checkVictory` just before a seat is eliminated; Blight
co-op modes, not Outbreak). When a seat falls and a teammate still lives:
- **Units and works.** Its surviving units (but not the free base engineers) and its field works go to the nearest
  living teammate. Unit jobs are cleared and the units keep their place.
- **Stockpile.** 60 % of its materials and energy are split evenly among the teammates.
- **Stipend.** Half its own income average (a three-minute EMA of materials and energy per second, sampled every 10 s,
  which leaves out what it had itself inherited) is paid to the heirs for the rest of the match. The heirs split it evenly
  and it is added to their rates (`h.bequest[id]`).
- **Army limit.** The heirs share +50 % of the army limit (`capacity.inherited` on the wire; the HUD's supply tooltip
  shows "+N from a fallen ally").
- What a fallen seat had itself inherited passes on in full.
- **The director.** It stops counting the dead seat: its strength is already skipped (`strengthOf`), and its share of the
  squad income average is removed at once. The players count (`h.squad`) is unchanged, so the army limit does not jump.
  The supply payout at a breather is now shared per living seat (`h.squad / live`) rather than by the square root.
- `h.handovers` records each handover.

**Breather rewards** (`server/sim/hordeRewards.js`; Survival, Endless, Holdout, Purge; not Versus or an Outbreak):
- **The offer.** At each breather every living seat gets the same three options (fb/mire 2026-12-28; the user: "remove
  the rewards like turrets and artillery barrages that aren't very good": the turret section, the weapon upgrade and the
  artillery barrage are gone; old saves' pending barrages are dropped). The value is 220 + 42 a wave in materials at list
  price × the tier (1.15 / 1 / .9 / .85):
  - **Reinforcements**: infantry of the seat's era, at its headquarters;
  - **Armoured group** (a vehicle group in Tier I), at its headquarters;
  - **Supply cache**: materials and energy.
- **The pick.** The command is `blightPick { i }`. It is validated:
  - `unavailable`: no reward in this mode;
  - `none`: no offer is open;
  - `picked`: the seat has already chosen;
  - `closed`: the wave has begun;
  - `invalid`: a bad index.
  The server applies the pick. An AI seat picks at once: reinforcements when short of its limit (vehicles later in the
  match), a cache when poor or at its limit. An offer still open when the wave starts is settled with the
  AI's choice ("Reward chosen for you").
- **Saving.** Offers and picks are saved with the horde state. Rewards need no
  director rule: the units and works they bring count in its strength, and their losses in its measure.
- **The wire.** `rw: [[civ, wave, picked, [kind, n, title, detail] × 3], …]` between waves.
- **The client** (`HordeHud.Rewards.cs`). Three compact cards under the Blight panel during the breather. Choose with a
  click or 1 / 2 / 3; the group-select digits are suppressed while the picker is open. The chosen card stays lit for a
  moment.

## 11. The Mire's moves (2026-12-22, miremoves)

On its own the Mire is one field that flows at the nearest target, so every wave plays the same. The wave director now
gives each co-op wave a number of **moves** (`hordeDirector.movesFor`: none before wave 3, none on the breather wave, one
on the build-up waves, two on the surge, one more every 15 waves and on the finale; ×0.55 Recruit, ×1 Veteran, ×1.2
Nightmare, ×1.5 Apocalypse). `server/sim/mireMoves.js` plays them out: the first comes 12-18 s into the wave, the next
16 s later on Veteran (24 / 12 / 10 on the other tiers), at most two at once. Every move is telegraphed (a tell event,
a marker on the ground, a minimap ping, a deformation of the slick) and does nothing until the tell has run; the first
time each kind comes, every defender gets a notice naming its counter.

| Move | From wave | Tell | What it does | Counter |
|---|---|---|---|---|
| Flank surge | 3 | 4 s: the slick ripples and leans, chevrons sweep round the perimeter | The defence's strength is read per approach (8 sectors: works and defences in full, other structures a fifth, armed troops; all at health). Half the mass swings round the perimeter at a run to the weakest approach 90-135° off the main push and attacks there (22 s + 0.4 s a wave, up to 36 s). | A mobile reserve; defend every approach. |
| Breach pile | 7 | 3 s: a rising, writhing mound with a ring marker that fills toward the crest | The structure on the line with the most mass in front of it: the mass round it streams in and barely spreads, so the pile rises. Once it stands at its crest (the work's height + 1.6 layers, 3-7) and has stood 9 s, 65 % of it is thrown over the line 3.6 units behind, and the structure takes the weight. | Artillery or a fire line on the mound: a pile cut under 45 % of its peak collapses. |
| Tendril lunge | 4 | 1.5 s: the slick bulges and stretches toward the target, a reticle on it | An exposed target (artillery, support or air-defence vehicles, engineers, or an isolated unit, with no infantry within 1.6) 2.5-8 units from dense slick: an arm of 120 + 10/wave creatures (up to 600) shoots out, strikes everything within 1 of the aim and pools there. | An infantry screen (a screened target is never picked); fire at the bulge (under 60 creatures it fizzles); move the target. |
| Tar volley | 12 | 2.5 s: a 2-layer pile coils, a reticle on the target | Three globs (35 + 1/wave creatures each) fly 1.8 s at a structure 4-13 units off that the slick has not reached, burst on it (70 × (1 + 0.05/wave)) and land alive behind the walls. | Artillery on the piles: a pile cut under half fizzles. |

The burrowing ambush already exists (horde.js `burrow` groups) and the Worm leaps lines (§ mireWorm.js), so they were not
duplicated; spore fog waits for the fog lane.

**How it acts on the field.** There is no per-creature work. A live move is a zone (a band round the defence, or a circle)
that mire.js `advect` asks per moving hex (`mireMoveHooks`: a flow direction override, a run ×1.35, a pile flag that cuts
the pressure spill to 0.15). The zones are rebuilt each step from the saved move records and the time, so a restored
match moves exactly like the live one. The one-off transfers (a crest, an arm, a glob) use `mireTake` / `mirePour`. A
move's search runs once per attempt: one pass over the active hexes, the player structures and the ground units.

**State and wire.** `h.mv` is saved with the horde state: the plan (left, next), the live records, the kinds announced
(a bitmask) and the per-kind record [fired, landed, beaten, value lost]. A defender hurt or destroyed within a move's
reach while it acts (and for 10 s after) counts against it (`movesLoss`, from `hordeCreatures.wound`). Wire `mv`: per
live move `[id, kind, phase, s×10 into it, its length ×10, source x z, target x z, defence centre x z, progress %]`;
event `horde`/`mmove` with `ty` the kind and `d` the stage (0 tell, 1 strike, 2 beaten, 3 landed: a crest or a burst).

**Client.** `HordeTelegraphs` draws the markers (amber in the tell, red when it acts), `HordeMinimap` an arrow and a pulsing
ring, `MireHeap.hlsl` / `MireHeap.cs` (`_MireMoveA/B/N`, `MireMoveSet`) lift the slick and its creatures (a lean and
ripples for the flank, the mound for the breach, the bulge and the arm for the lunge, the coil for the volley), and
`GameBootstrap.HordeMove` plays the sounds, the banners and the first-time counter notice.

**AI.** `actionAIMireMoves.js`: a flank sends up to six mobile armed vehicles to the weak side; ready guns bombard a
breach pile (every pass), a lunge's bulge and a volley's pile; a lunge's target steps away from the bulge. The AI ally's
lane threat (§10, `actionAIBlight.blightThreat`) also reads `h.moves` (transient, rebuilt each step): the live flank
surges, breach piles and tendril lunges as `{ x, z, n }` (where they strike, the creatures behind them).

## 12. The Worm as a boss: the line first, the rear and lasting wounds (2026-12-22, wormtarget)

**Why.** The first Worm (wave 5) killed the AI ally's headquarters. It leapt from its pool toward the nearest player
structure, over the line, landed on the headquarters and struck it, splashed, burrowed and erupted on the same spot until
it fell, and it drank its health back under the ground between blows. In the blight-sim runs (last_bastion, Veteran) the
ally fell on wave 5-6 in 2 of 5 turtle + AI runs, and both of those runs were lost (BALANCE §11). Players had no answer:
the Worm was only a target for the 3-5 s of each arc.

**What it does now** (`server/sim/mireWorm.js`, knobs in `WORM`):
- **The line first.** Each leap and burrow goes for the cheapest target by distance + cost. Field works cost 0 and ground
  units on the line -1. Other structures cost +6 before wave 15 and +1 after it. A headquarters costs +2, and only from
  wave 15.
- **The headquarters gate** (`wormHunts`, `WORM.hqWave` 15). Before wave 15 (the Worms of waves 5 and 10) it never aims at a
  headquarters. Each landing and eruption is pushed out to at least 2.6 from one (`hqClear`). If a blow still reaches a
  headquarters, it does × .35 damage (`hqWard`). A headquarters is the target only when nothing else of that team stands.
  From wave 15 the base is fair game.
- **The rear: the telegraph and the punish window** (`wormRear`). Before every leap, its first one included, it rears up
  where it stands as a target for every gun: 3.2 s on wave 5, falling to 1.6 s from wave 20. The new `mark` event names the
  spot it will land on (a: its tile; b, bx, bz: the spot; d: tenths of a second until it goes). The client makes that spot
  tremble and pings it on the minimap. The wire sends the rear as phase 0, the rearing coil of the gather.
- **Lasting wounds** (`w.wd`). Damage from weapons, burning ground and shells on the mound persists. Under the ground it
  drinks back only the mass it splashed and spilled, up to its full health minus its wounds. Each burrow mends 15 % of its
  wounds (`mend`). Killing it takes the sum of all the damage done to it, not one burst.
- **Unchanged.** It still swats aircraft, a shell on the mound still does double damage, and burning ground still forces it
  up. The death rules (wormdeath, `w.dead`) are unchanged: a death while it rears is one `die` like any other. The
  `h.moves` hook (`actionAIBlight.blightThreat`) is not touched.
- **Cost.** One pass over the buildings and units per leap and per burrow (as before), and one pass over the buildings for
  the headquarters clearance before wave 15.

## 13. Strains, beats and the rot's pushback (2026-12-28, fb/mire)

The user: "Do a full overhaul on the mire visuals and gameplay". The Mire stays one density field; three things give it
readable threats, counters and a reason to go for the nests (`server/sim/mireStrains.js`, `horde.js`).

- **Strains.** Discrete Blight units (`blight_brute`, `blight_spitter`; `role: 'strain'`), born at the hives with the
  wave's beats and walking with the tide along the Mire's flow fields. Per wave: hives × (1 + one per `every` waves past
  `from`), capped alive (STRAINS). Their worth is taken from the hive groups' creatures (never below 20).
  - **Brute** (from wave 3): 420 hp, slow, `hide` .4 (small arms do 40 %; AT weapons in full). Rears (`windup` ty
    `slam`, .9 s, a ring on the aim point), then smashes everything in .9 for 40 (× 3.4 against structures). On death it
    bursts back into 30 creatures.
  - **Spitter** (from wave 5): 150 hp, holds in the slick 6.5 out and lobs a glob (`windup` ty `spit` 1.1 s, a reticle;
    `sglob` in flight 1.5 s; `sland`): 28 in .85 and 14 creatures of live tar where it lands; the ground burns a while.
  - Both pace faster over their hive's rot like the mass. Kills score as Blight kills (`hordePacks.credit`), with bounty.
- **Beats.** From wave 3 each wave's groups come as a vanguard (20 %), the main body (72 % of the wave's window in, Brutes
  leading) and the crest (`BEATS`); `beat` events mark the main body and the crest (the client's horn and banner).
- **Pushback.** Two or more armed ground units inside a hive's rot for 4 s shrink it one ring (`ROT_PUSH`; `recede` ty
  `push`); it regrows a ring per `blightRadius.grow` seconds as before. The Mire moves 1.25× faster over rot
  (`MIRE.rot`), so pushing the rot back slows the tide, and burning the hive ends it.
- **The client.** `MireStrains.cs` draws them as forms of the mass (since 2026-12-29, fb/tidemass: `MireForms.cs`,
  fused lobes of the Worm's hide with creatures clambering over them; the earlier Blender models are gone), never under
  40 px tall; the slick (SE/MireSlick) shows the advancing front as a
  molten lip, ground being lost as a dry crust, and flow streaks along the Mire's direction.
- **Cost.** Strains are at most 18 alive; their step is O(strains) plus a half-second staggered target query each.

## 14. The siege grade, the flank, three strains against a static wall, and mutations (2026-12-28, mire2)

The user: "look at the current strategy it's impossible to lose once you survive the 2nd round." Telemetry agreed: match
2c5273 (0.18.0, hollow_vale, two humans, Veteran) was relieved on wave 30 after 67 minutes with almost no losses, 550k
kills and 112k materials banked. A turret wall killed the mass for free: the director learned at x1.15 a wave and capped
at its ceiling, and mass alone cannot hurt a wall it never reaches.

- **Siege grade** (hordeDirector.js `sg`, 0 to 10): +1 after a committed wave whose losses were under a third of the
  target pressure, -1 (faster) after a bloody one. The ceiling grows 12 % a grade; a wave that cost under a quarter of the
  target grows the next by x1.3 (upFast) instead of x1.15. The grade adds strains (`sg` extras per kind) and widens the flank.
- **Flank** (horde.js `flankPlan`, from wave 4): a share of the main body (22 %, +3 % a grade, at most 45 %) comes down
  another open lane, or on an open map 100 to 130 degrees round the base; announced as it rises ('flank' event, a notice,
  the minimap ping), so a mobile reserve has time to meet it.
- **Bulwark** (from wave 6): a broad plated mound; knots of the Mire within 2.6 of it take 40 % of every hit
  (hordePacks.hordeWard). Kill it first: anti-tank, tanks, artillery.
- **Delver** (from wave 7): tunnels (no unit, the wire's `sd` and a tremor trail) toward the most valuable structure behind
  the line, trembles for 2.6 s ('rise': a ring where it will break out), erupts with a pool of the Mire and breaks like a
  Brute. Infantry waiting on the spot stun it for 2.5 s.
- **Swarm** (from wave 6): a low flier over walls straight at gun crews and soft buildings; small arms barely hurt it
  (the low-air rules: AA, autocannons, heavy machine guns do).
- **Mutations** (mireMutations.js): one wave's twist, rolled at the breather (a hash of the seed and the wave), announced
  through it (HUD, notice, wire `mu`): Fast Tide (x1.2 speed), Armoured Hides (x1.35 health), Night of the Swarm (night,
  x3 swarms), Acid Rain (structures lose .22 % of their health a second, never below a quarter; engineers repair it),
  Splitting Dead (x3 spill, Brutes split into two half Brutes), Swollen Hives (x1.25 strains, every open lane). Rules:
  `blightMutations` rolled / off / every, `blightModifier` one held every wave.
- Squads go up to eight seats (matches.js hordeSeats); the AI ally's gate works include an AA battery.
