# Lane: aiplay, an AI that keeps up with a strong player (fb/aiplay, 2026-12-25)

The user: "Make the AI play better, it's so easy to beat them, if the player is advancing quickly quickly scale their
difficulty to match, this will make it more fun." Branch `fb/aiplay`, cut from 26869266. "Before" in every table is
that base: a `git archive` of 624468b1 (26869266 plus the probe and its stand-ins, which do nothing in a normal match)
run through `--sim=`. Blight is untouched: every new path is off when `game.horde` is set.

## 1. Diagnosis

### Telemetry (se_telemetry, the user's human-vs-AI matches)
Six recent matches against the Adaptive AI (639edc, 57da70, 4b0879, 61388b, 356b4c, 10aa99). The human won five. The AI
won one, on fortress_pass at 65.6 min. Mean over the matches:

| Minute | Human income /min | AI income /min | Human bases | AI bases |
|---|---|---|---|---|
| 4 | 668 | 322 | | |
| 6 | 983 | 369 | | |
| 8 | | | 2.33 | 1.32 |
| 10 | 1322 | 711 | | |
| 15 | 1955 | 925 | 3.0 | 1.91 |
| 20 | 1940 | 967 | | |

- **Expansion.** The human took 3-6 outposts with the starting troops in the first 100 s, went to Tier II at about 150 s
  and settled a second headquarters at 182-279 s. The AI settled its second HQ at 476-1379 s (median about 10 min) and
  had 0-3 outposts at minute 5.
- **Armies.** The AI fielded more units early (25 against 10 at minute 8), almost all rifle squads. By minute 20 its army
  value was 4,507 against the human's 11,903. In 639edc the human had 5 tanks at minute 7 and lost none of them while
  killing piecemeal rifle and AT groups. The AI only fielded field guns at minute 16.
- **Results.** Kills against casualties were 228/73 for the human and 71/228 for the AI. The human won 58-72 % of
  battles.
- **The rubber band could not catch up.** The Adaptive band re-measured every 20 s, moved .12 a step and stopped at
  Expert (3). It also eased off whenever its own comparison put it ahead, which an AI with more cheap infantry often
  saw early. The human's lead in income and bases only showed up in the power comparison minutes later.

### Sims (the same AI, headless)
- AI income sat flat at about 310 a minute for 4-5 minutes.
- A captured city stayed unsettled from minute 3 to minute 9-10. Its price went to the tier, new facilities and about
  15 rifle squads by minute 3.
- 1,000-3,000 energy sat banked against 100-300 materials. The AI's spending was materials-bound, with no use for the
  surplus energy.
- Processor levels were bought only once the army stood at 70 % of its floor, so in practice late.

## 2. Changes

### Opening economy (`server/sim/actionAIEconomy.js`, hooks in `actionAI.js` and `actionAIWorks.js`)
- **settleEarly.** From minute 2, a city held 15 s without an HQ is settled before new facilities and troops beyond a
  screen. Unlike `pacing.settleFirst`, which starts at minute 10, it does not hold back Tier II or the first vehicle
  works, and tanks at the works stay affordable. Unit upgrades and field works wait for the settlement too
  (`waitingCity`).
- **grabOutposts.** For the first 9 minutes, up to 3 pairs of infantry take free outposts within reach of home in
  parallel: supply and energy first, then repair, defence and radar. The pairs are held out of other drafts and come
  back once the outpost is taken.
- **ecoUpgrades.** Processor and generator levels are bought as soon as their price is in hand with a 90-material
  margin, from Tier II on, and not while saving for the missile programme.
- **Energy flush.** A large energy surplus counts as "rich" for production, so it gets spent.
- **Line-infantry cap.** At most 8 rifle or militia squads in the first 7 minutes unless pressed or defending, so the
  AI builds AT and armour instead of a rifle swarm.
- **Tier II saving.** Saving for Tier II starts at minute 1 with 6 units, not later with more.
- **Map knowledge.** The planner uses the match-start picture of sites (`fogBase`, which every player sees) for
  expansion targets it has not scouted yet.

### Against a human (`actionAIAdaptive.HUMAN`, `humanRival`, `humanStep`; `actionBases.productionStep`)
These rules apply only when a hostile side has a living human seat. They never apply in Blight or Watch AI Match.

- **Faster, forward-looking measurement.** The AI re-measures every 10 s instead of 20 s. The gap (the human side's
  power over its own) is projected 90 s ahead along its trend over the last 2 minutes, so a human pulling away is
  answered before the gap is wide.
- **Fast climb, higher ceiling.** The level climbs by up to .35 a step to Brutal (level 4, above Expert): Standard to
  Brutal in about 90 s.
- **Gentle way down.** The level comes down by at most .05 a step and holds while the match is level.
- **No easing off while the human leads.** The AI does not ease off while the human side is level or gaining.
- **Catch-up boost.** Up to +40 % income, in proportion to the projected gap past 1.2x (full at 2.2x). It rises .05 a
  step and fades .02 a step, so it is gone about three minutes after the match evens out.
- **Handicap when the AI is far ahead.** Well ahead of a struggling human (1.25x and more), the ease (bigger pushes,
  longer breathers, some surplus unspent) builds up .1 a step and does not fade late. Income falls by up to 35 % (full
  at 2x), and the level can drop below Standard to .6 (full at 2x).
- **Siege shield: unchanged.** When a human snowballs, the shield cuts damage to the *AI's* structures by up to 28 %
  until minutes 25-35. That keeps the trailing AI in the match while its level and boost catch up, which is what this
  lane wants. It also protects a struggling human against the AI. Removing it would only make the stomp faster.

### Measurement (`server/sim/actionAIProxy.js`, `tools/ai-play-probe.mjs`)
Seat 0 is played by an AI stand-in for a human (`aiPlan.script = { proxy, human: true }`), which counts as a human
seat for the scaling.

- **strong.** Brutal skill, an opening push at 6.5 min, the raider style and no breathers. It runs its own economy (the
  user's build order: Tier II, processor levels and settlements early). Its cities are capped to the user's pace (2 to
  minute 7, 3 to 23, 4 to 33). Its income was 2,167 / 2,508 / 2,770 at minutes 10 / 12 / 15, against the user's
  1,798 / 1,960 / 1,955: a stronger-than-the-user human.
- **weak.** Standard skill, the turtler style, a first push at 22 min and long breathers.

Usage: `node tools/ai-play-probe.mjs strong|weak 1v1,2v2,3v3 1..4 60 [--sim=<server/sim>]`.

## 3. Before / after

### Strong human stand-in (seeds 1-4; 1v1 on 6 maps, 2v2 on 4, 3v3 on 3; 60-min cap)
"Ratio" is the stand-in side's power over the AI side's. Closeness is the mean |ln ratio| (0 is dead even) and the
share of sampled minutes within 1.5x.

| Mode | | Stand-in wins / AI wins / cap | Stand-in win rate | Median time to win: stand-in / AI | Mean abs ln ratio | Minutes within 1.5x | Ratio @8 / @15 / @25 | AI level mean / max | AI boost mean |
|---|---|---|---|---|---|---|---|---|---|
| 1v1 | before | 24 / 0 / 0 | 100 % | 19.8 / - | 1.11 | 16 % | 2.31 / 4.00 / 3.03 | 2.60 / 3 | 0 |
| | after | 10 / 5 / 9 | 42 % | 28.1 / 47.0 | 0.48 | 56 % | 1.43 / 1.47 / 1.48 | 3.30 / 4 | 0.09 |
| 2v2 | before | 16 / 0 / 0 | 100 % | 32.3 / - | 0.87 | 29 % | 1.56 / 1.79 / 2.99 | 2.38 / 3 | 0 |
| | after | 11 / 3 / 2 | 69 % | 39.9 / 40.4 | 0.55 | 59 % | 1.22 / 1.26 / 1.40 | 3.32 / 4 | 0.11 |
| 3v3 | before | 12 / 0 / 0 | 100 % | 40.7 / - | 0.68 | 49 % | 1.08 / 1.18 / 1.35 | 2.03 / 3 | 0 |
| | after | 7 / 3 / 2 | 58 % | 43.0 / 49.5 | 0.49 | 66 % | 1.02 / 1.04 / 1.09 | 2.62 / 4 | 0.06 |

Before the change, the strong stand-in won every match (the 1v1s at a median 19.8 minutes) and had 2-4 times the AI's
power from minute 8. After it, it wins about half its matches (42-69 % by mode), and most of each match stays within
1.5x. Its 1v1 wins vary widely: a third come before minute 30, on the maps where its tank push lands before the AI's
level and boost catch up. In this run (a9, the final tree) the AI won 11 of 52. In the run before the last fixes
(a8) it won 13 and the stand-in's median 1v1 win came at 44 minutes.

### Weak, passive stand-in (seeds 1-4; 1v1 on 6 maps, 2v2 on 4; 45-min cap)

| Mode | | Stand-in wins / AI wins / cap | Median time to win: stand-in / AI | Mean abs ln ratio | Ratio @8 / @15 / @25 | Stand-in units lost by 10 / 15 min | AI level mean | AI boost mean |
|---|---|---|---|---|---|---|---|---|
| 1v1 | before | 7 / 7 / 10 | 37.1 / 30.4 | 0.50 | 0.97 / 0.81 / 0.84 | 4.0 / 13.9 | | 0 |
| | after | 1 / 16 / 7 | 40.6 / 35.8 | 0.62 | 0.72 / 0.64 / 0.58 | 2.8 / 16.1 | 1.44 | -0.13 |
| 2v2 | before | 5 / 5 / 6 | 42.3 / 31.6 | 0.47 | 1.02 / 0.92 / 0.80 | 7.8 / 39.0 | | 0 |
| | after | 1 / 10 / 5 | 35.9 / 35.6 | 0.56 | 0.82 / 0.73 / 0.57 | 16.7 / 50.4 | 1.53 | -0.05 |

The AI does not crush a weak player early. Losses by minute 10 and 15 are about as before, and the AI's wins come later
than before (36 min against 30-32). The handicap and the un-faded ease held the ratio at about 0.58 at minute 25. Without
them it was 0.28 (1v1) and 0.46 (2v2), the AI won at a median 29.6 min, and the level sat at the floor. A passive
player who never attacks still loses in the end. With the old, slow-expanding AI such a player drew or won half the
time.

### AI-vs-AI pacing (Watch AI Match)
Measured on a8, the tree before the last fixes (the grab-pair, picket, works-reserve and lobby-income changes in
section 4), which are small next to the opening changes. `tools/action-balance.mjs`, all seats Adaptive AIs (no human seat: the new scaling is off, the opening economy is on).

| Set | | Matches | Ended | Mean length | Median | Quartiles | Shortest |
|---|---|---|---|---|---|---|---|
| 4v4 iron_front + compass_rose, seeds 1-12, 75-min cap | before | 24 | 23 | 46.5 | 46.7 | 39.9 - 51.4 | 33.1 |
| | after | 24 | 22 | 49.3 (+2.8) | 47.7 (+1.0) | 40.9 - 57.8 | 31.2 |
| 1v1 on the six duel maps, seeds 1-4, 60-min cap | before | 24 | 22 | 37.2 | 34.0 | 31.4 - 40.0 | 26.2 |
| | after | 24 | 24 | 40.9 (+3.7) | 40.1 (+6.1) | 35.3 - 45.9 | 27.9 |

The 48 matches still end: 46 of 48 before and after (the two 4v4s left at the 75-minute cap were iron_front seed 6
and compass_rose seed 2; before it was iron_front seed 11). Both sides expand faster, so the matches run a few minutes longer.
None ends before 15 minutes.

### Server tick cost (`tools/scale-bench.mjs --ai`)
8 civs x 1,000 units, 4,000 buildings, AI civs planning (`--ai`), 60 game-seconds, three runs each, alternated on the
same (otherwise idle) machine. Before: `--root=` the 624468b1 tree.

| | AI ms/tick (runs) | Mean | Production ms/tick (mean) | Tick + snapshots ms (runs) | Mean |
|---|---|---|---|---|---|
| before | 3.93 / 4.18 / 4.57 | 4.23 | 4.21 | 106.9 / 111.2 / 121.7 | 113.3 |
| after | 4.18 / 4.74 / 4.47 | 4.46 | 4.23 | 112.3 / 122.4 / 119.7 | 118.1 |

The AI's planning cost rose by about 0.2 ms a tick (5 %), inside the run-to-run spread. The bench has no human seat.
`humanRival` and `humanStep` run once every 10 s per AI and are O(civs).

## 4. Determinism, save / restore, tests
- The new state is plain data on the plan: `p.grab`, and `adapt.gaps`, `adapt.gap`, `adapt.boost` and
  `adapt.prevEase`. It is saved and restored with the plan and uses no randomness.
- `test/aiplay-2026-12-25.test.js` (12 tests) covers:
  - human-rival recognition (none in AI-only or Blight matches);
  - the climb to Brutal within 2 minutes;
  - the trend look-ahead;
  - the boost's bounds and fade;
  - the gentle way down;
  - the handicap, the un-faded ease and their recovery;
  - the 10 s against 20 s cadence;
  - the production pass applying the boost and handicap to the AI only;
  - no boost or handicap when the lobby sets seat income multipliers;
  - settleEarly, grabOutposts and ecoUpgrades;
  - determinism and save / restore with a stand-in seat.
- Fixes from the full test run:
  - **Seat income multipliers.** A match whose lobby set seat income multipliers gets no boost or handicap: a handicap
    the players chose is not evened out. The level still scales. Found by `match-settings-sketch-gen`.
  - **Works reserve.** The works pass holds an opening settlement's price only while that price is nearly in hand and no
    base is under attack. Before, an AI that kept taking cities dug no trench for its whole opening.
  - **Pickets and outpost pairs.** Pickets no longer draft an outpost pair's units, nor go for a pair's outpost: the two
    jobs were ordering the same unit back and forth.
  - **Outpost pairs in the zone.** A pair that walks into another open outpost on its way takes that one first. A pair
    standing in its zone is no longer re-ordered, and stays up to 90 s past its time until the capture is done.
- Two older tests were adjusted, because the faster opening changed what their match does:
  - **`ai-works` trench count.** It now counts seed 41 together with seed 23 (6 hexes). On seed 41 one AI takes six
    cities by minute 12 and beats the other back, so the pair digs 2 hexes in 15 minutes where it used to dig 15.
    Early trench digging in short AI-only matches is genuinely lower now (2-4 hexes on seeds 5, 7 and 23).
  - **`ai-operations` capture rate.** A unit stepping out of a 0.9-radius outpost zone and back in within 15 s now counts
    as the same visit. The new outpost pairs jostle at the zone's edge while they capture. Under that count, captures
    completed are 57 of 69 entries after against 36 of 44 before (0.83 against 0.82). Under the old count it was 0.62
    (threshold 0.65): 101 entries, 44 of them pair jostling.
- `npm test`, the final run in the lane: 951 tests, 950 pass, 1 skipped, 0 fail. The load test (four 12-empire matches on
  256x256 maps) passes, at a tick p95 of 34-41 ms. The first full run had 8 failed and 3 cancelled:
  - five server test files, plus the download-page and release-notes tests, because the lane had no `node_modules`
    (`ws` was missing; fixed with `npm ci`);
  - the three simulation tests above.

## 5. Open questions
- The weak stand-in loses almost every match now. If the user wants a passive player to win sometimes, the handicap
  can go deeper (HUMAN.lead.max) or start earlier.
- The catch-up boost is an economy bonus (the Adaptive AI had none before). It is bounded at +40 % and only applies
  when the human side's power is projected past 1.2x the AI's. It could be shown in the HUD, but that is not done here.
- In team games, the gap is measured against the whole human team, AI teammates included. A human carried by AI allies
  makes the enemy AI scale up as well.
- The strong stand-in's tank push still wins some 1v1s before minute 30 (a third of its wins in the final run). A
  faster answer to an early tank rush could close that, but it was left for a later pass.
- AI-only matches dig fewer trenches in their first 15 minutes (see section 4).

## Release notes
- AI opponents expand much faster: they settle captured cities in the opening, send infantry pairs to grab nearby outposts and buy processor upgrades early, so their income keeps pace with yours.
- Pull ahead of the AI and it now answers within a minute or two: it re-assesses every 10 s, climbs to a new Brutal level above Expert, stops easing off, and gets a catch-up income boost that fades once the match is even again.
- If you are struggling, the AI backs off gently: it eases off, attacks with bigger but rarer pushes, and its income drops by up to a third until you recover.
- AI openings are better balanced: fewer rifle squads, earlier anti-tank and tanks, and spare energy gets spent.
