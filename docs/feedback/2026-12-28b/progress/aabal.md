# Lane aabal: progress (2026-12-28b)

Branch `fb/aabal` (from 0e3471be). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

## Item 1: anti-air vs bombers (done; the reach is in, set to 0, decision for the user)

The user (2026-12-28): "Should anti-air counter bombers harder, for example with more range against them? Yes, AA should
still win 50%". The request rested on aircombat's counter matrix: "bomber vs AA 67%" (6 seeds, budget 1500).

**That 67% does not reproduce.**
- `tools/counter-matrix.mjs 6 --units=air_defense,bomber` gives 50 / 50, both at this base and at the fb/aircombat tip
  (d3767fa3).
- With 24 seeds, AA wins 67% at both. The seed-by-seed results are identical at the two commits.
- The 67% for the bomber in aircombat.md probably came from an earlier state of that lane.

**A bench bug.** The tool's workers never received `--budget` or `--seconds`. They are forked with no arguments, so every
run used 1500 and 180 whatever was asked. Fixed: the workers get the same arguments.

**Numbers.** 60 seeds each. Cells are AA's win % against bombers, with AA's mean value kept in brackets. 'n' is the
number of units on each side.

| budget | n (AA v bombers) | value AA / bombers | BOMBER_REACH 0 (shipped) | BOMBER_REACH 1.6 |
|---|---|---|---|---|
| 1000 | 3 v 1 | 1110 / 970 | 100 (55) | - |
| 1500 (the default) | 4 v 2 | 1480 / 1940 | 75 (13) | 83 (20) |
| 2000 | 5 v 2 | 1850 / 1940 | 97 (24) | - |
| 3000 | 8 v 3 | 2960 / 2910 | 52 (9) | 63 (10) |
| 4000 | 11 v 4 | 4070 / 3880 | 46 (9) | 55 (11) |
| 6000 | 16 v 6 | 5920 / 5820 | 71 (11) | 72 (14) |

At near-equal value (3000, 4000, 6000; 180 duels) mobile AA already wins 56% on average. At the default budget it wins
75%, even though the bombers there are worth 31% more. The duel also refuels and rearms the aircraft every second, which
flatters them: in a real match a bomber flies home to rearm.

**What changed**
- **The extra reach.** Every AA missile launcher can reach further against a bomber:
  - which launchers: the mobile air defense and the perimeter AA turret (`flak`), the AA Battery and headquarters AA
    (`airburst`);
  - how: `WEAPONS.flak/airburst.bomberReach`, read by `actionCombat.attackRange` and by `acquire`'s query radius;
  - only bombers: helicopters, jets, the Warthog and drones are always engaged at the normal range.
- **It is set to 0** (`weapons.js BOMBER_REACH`). Every number above 0 moves AA further from 50%. At 0 the sim is
  unchanged: the 24-seed outcomes are identical to the fb/aircombat tip. AA against helicopters, jets and the ground is
  untouched.
- **Turning it on** is one constant. 1.6 gives the right-hand column above.
- **No client change.** Range rings and tooltips do not show it while it is 0.

**Files:** `server/sim/weapons.js`, `server/sim/actionCombat.js`, `tools/counter-matrix.mjs`, new `test/aabal-2026-12-28.test.js`.

**Tests:** aabal, aircombat, flares, action-air: 21/21 pass.

## Item 2: host your own server from Settings

See below; filled in with its commit.

## Release notes

(Item 1 has no player-facing change while BOMBER_REACH is 0.)
