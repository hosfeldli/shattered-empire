# The AI fights from trenches (fb/aitrench, 2026-12-24)

Tree: fb/nooutpost tip 0aa765a8. Nothing pushed.

User: "the AI still doesn't know how to use trenches, they never put troops in trenches".

## Trace: why the AI never occupied trenches

- **It does dig.** actionAIWorks digs threat-axis lines at its bases, front lines, consolidation lines and forward-post lines. In the baseline probe, 18 of 24 AIs over 12 matches had 13–64 sections.
- **Only one path filled them.** actionAIWorks.manLines sent idle base infantry into its own lines, but skipped anything in an operation, a picket or a guard. Those cover almost every squad near a fight.
- **Defence walked past them.** When a base was attacked, the Defending branch (actionAI `approach`) and the guard against smaller raids ordered every defender to a point 72 % of the way toward the attackers. They were re-ordered every pass, through the trenches and out the far side.
- **Attack-move chases.** Even a squad that reached a section was pulled off it. Its assault-mode order made it chase foes near its path (actionCombat stanceStep).
- **Captured, neutral or old lines were never used.** Nothing looked for them.

Baseline, 12 AI-vs-AI matches (4 maps, seeds 1–3, 40 min, D:/se_ffapace/tr/p0):

| | infantry-minutes | in a trench | while defending |
|---|---|---|---|
| before | 11,691 | 544 (4.7 %) | 2.1 of 606 (0.3 %) |

## Changes

### New: server/sim/aiTrenches.js
- **`manDefence`**, called from the Defending branch and the guard branch:
  - fills the completed sections within 8 of the defended base that face the attackers, one squad a section;
  - takes the nearest free rifle or militia squad within 9, ordered in move mode so it does not chase on the way;
  - switches each squad to guard on arrival, where the existing actionCombat.manTrenches puts it on the fire step;
  - leaves the holders out of the defence's other orders and refills empty sections every pass.
- **`holdGround`**, every 4 s from the works pass: idle infantry step into a free completed section within 5 of them. This covers own, captured, neutral or abandoned lines, if the AI can see them.
  - Squads with a job are left alone: an operation's troops while it attacks or expands, pickets, the scout, the wounded and probes.
- **Leaving.** A holder gives up its post in any of these cases:
  - it is drafted for an attack;
  - the enemy within 4.5 is behind the line (flanked);
  - the attackers there outweigh all the AI's ground troops there 2.2 to 1 (lost);
  - no enemy has been seen near it for 45 s.

  A released squad then waits 20 s before it takes a post again, so posts don't churn.
- **Beaten side.** Once the match is decided against a side, it stops holding trenches. This uses fb/endgame's thresholds: minute 25 or later, with the strongest rival at 2.5 times its power.
- **Player rules unchanged.** Usable sections follow the player's rule: completed, and your own or visible to you (actionNavigation.trenchPosition). Capacity is still one squad a bay, through manTrenches. A section a hostile squad holds is skipped.

### Other files
- **actionAIWorks.emergencyTrench:** after the emergency structure is placed (the line took its spot when dug first), an attacked base (works level 1+) with fewer than 3 own sections facing the attack digs a 4-hex zig-zag line 2.6 toward it. It runs at most every 75 s and is paid from the works wallet, or from stock above 250. Notes "Digging in at the attacked base."
- **unitShape.js:** `trenchPost` is a unit field, so posts survive save and restore.
- **devFeedbackScenario.stageArt and FeedbackShots.cs:** a new capture, art_aitrench_*. The other side's rifle squads are posted by `manDefence` into a five-section line facing three of your squads, who hold fire.
- **Field Repair text:** the repeated neutral-ground sentence was already removed in e484d0ff and is on this branch. The description ends "…3.5 health a second each."

## Results

### Occupancy
Same 12 matches, D:/se_ffapace/tr/p5:

| | infantry-minutes | in a trench | in another side's trench | while defending |
|---|---|---|---|---|
| before | 11,691 | 544 (4.7 %) | 16 | 2.1 of 606 (0.3 %) |
| after | 12,890 | 971 (7.5 %) | 65 | 16.2 of 575 (2.8 %) |

In-trench time is 1.8 times the baseline. Time in a trench while defending is about 8 times the baseline, but still small. Most attacked bases have few sections facing the attack, and the emergency line takes time to dig. The defence now uses the sections that exist.

### Does it help the defence?
Controlled trial, D:/se_ffapace/tr/hold.mjs: 6 rifle squads defend a 5-section line against 6 attacking rifle squads. The same troops then meet them in the open in front of the line. Figures are the health left at the end of a 1,200-tick fight.

| map | open: defenders / attackers | trench: defenders / attackers |
|---|---|---|
| twin_rivers | 0.00 / 0.54 (lost) | 0.46 / 0.00 (held) |
| fortress_pass | 0.00 / 0.41 (lost) | 0.59 / 0.00 (held) |
| serpentine | 0.13–0.33 / 0.00 | 0.42–0.53 / 0.00 |

The test file has the same check: test/ai-trench-2026-12-24.test.js, "an equal infantry attack on a manned line is held".

### Pacing: 48 matches, PAR 3, 40-minute cap

| set | ended | mean ended | mean all | under 25 |
|---|---|---|---|---|
| control: trench AI off (at_z) | 35 | 32.8 | 34.7 | 1 |
| **this lane, final code (at_F)** | **30** | 33.4 | **35.9** | **0** |

The control is identical to the nooutpost baseline at_b, including its walls.

The mean of all matches (34–36) and "none under 25" are met. "35 or more ended" is not met. The defending side now holds better, so matches that ended at 30–35 min run to the cap. That is mostly mirefen_gap, which went from 11 to 6 ended.

Ablations, each a full 48-match set:

| variant | ended |
|---|---|
| no emergency dig (at_a) | 30 |
| release when outnumbered 1.3 to 1 (at_l) | 30 |
| no holdGround (at_c) | 31 |
| no manDefence (at_d) | 32 |
| beaten-side rule, emergency line dug before the structure (at_g) | 29 |
| fb/endgame lead 2.0 (at_h) | 34 |
| fb/endgame lead 1.8 (at_j) | 29 |
| fb/endgame lead 2.0, left 4 (at_k) | 34 |

No single part explains the cost: it is spread over every way the AI now defends. The endgame-threshold results swing 29–34 with no clear trend, so I did not ship an endgame change fitted to noise. If the coordinator wants the ended count back, ENDGAME.lead 2.0 is the candidate: 34/48, mean 35.8, none under 25. It should be re-checked on more seeds first.

## Captures
D:/se_ffapace/at/final; the player build is D:/Projects/se_scratch/fb/player_aitrench.
- **art_aitrench_squad:** the AI's rifle squads on the fire step behind sandbags and wire, facing the camera.
- **art_aitrench_close / art_aitrench_tactical:** the manned line from farther out. Trees partly hide the close one.
- **art_aitrench_low:** blocked by a tree and not used.

## Tests
test/ai-trench-2026-12-24.test.js:
- posts go into sections facing the attack, not rear ones, and not to engineers or vehicles; they stay with no churn;
- flanked, outmatched or drafted holders are released, and rest before taking a post again;
- idle squads take another side's visible section;
- an equal attack is held from the trench and lost in the open;
- posts survive save and restore;
- the beaten-side rule.

## Release notes

- The AI now fights from its trenches. When a base is attacked, its infantry man the trench sections facing the attackers, and idle squads step into nearby trenches, including captured or abandoned ones.
- AI squads leave a trench when they are sent to attack, flanked from behind, or clearly outnumbered. Once a match is decided against an AI, it stops holding its lines.
- An AI base attacked without trenches facing the attack now digs a short line toward the attackers.
