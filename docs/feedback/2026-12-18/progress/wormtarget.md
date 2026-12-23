# wormtarget: the Worm as a boss you can fight, not a headquarters sniper

Lane `fb/wormtarget`, worktree `D:/Projects/se_scratch/fb/wormtarget`, from `feature/unity-client` 24490b6. Design:
`docs/blight/DESIGN.md` §12. Numbers: `docs/blight/BALANCE.md` §11 (closes §10.3).

## The problem

In Blight co-op the first Worm (wave 5) killed the AI ally's headquarters:
- It leapt from its pool toward the **nearest player structure** (`targetOf`), over the line.
- It landed on the headquarters, then splashed, burrowed and erupted on the same spot until it fell.
- Under the ground it drank the slick back to full health, so the damage done to it between blows was undone.
- It was a target only for the 3-5 s of each arc. Every other moment it was gathering (no unit) or under the ground.

## Reproduction (tools/blight-sim.mjs)

`blight-sim` now reports:
- every headquarters that falls: when, the seat, and whether the Worm led it (one of its blows reached it in the 30 s
  before; its splash leaves a pool of the Mire on the headquarters, which often lands the last blow);
- per worm: its wave, leaps, blows within 4 of a headquarters, `mark` telegraphs, life, and the health it drank back.

Command: `node tools/blight-sim.mjs --map last_bastion --mode survival --minutes 110 --seeds 3,4,5,6,7 --tier
veteran|nightmare [--turtle 1] --json out.json`. Before = 24490b6 plus the instrumentation; after = this lane.

On turtle + AI Veteran, before, the wave-5 Worm made 12-34 leaps with 8-22 blows on a headquarters in 4 of 5 seeds. In
seeds 3 and 5 the AI ally fell on wave 6 and wave 5, and those runs were lost on waves 25 and 12. On turtle + AI
Nightmare, the ally lost its headquarters on wave 5 in 4 of 5 seeds; it survived only through an emergency headquarters.

## Approach (server/sim/mireWorm.js; nothing in horde.js or hordePacks.js)

- **The line first.** Each leap and burrow goes for the cheapest target by distance + cost. Field works cost 0 and ground
  units -1. Other structures cost +6 before wave 15 and +1 after it. A headquarters costs +2, and only from wave 15.
- **The headquarters gate** (`WORM.hqWave` 15, `wormHunts`). The Worms of waves 5 and 10 never aim at a headquarters
  (unless nothing else of the team stands). They land and erupt at least 2.6 from one (`hqClear`), and any blow that
  still reaches one does × .35 damage (`hqWard`).
- **The rear: the telegraph and the punish window** (`wormRear`). Before every leap, the first included, the Worm rears up
  where it stands, as a unit every gun can hit: 3.2 s on wave 5, falling to 1.6 s from wave 20. A new `mark` event names
  the landing spot. The client (`GameBootstrap.Horde.cs`) makes that spot tremble (spores, dust, `blight_tremor`) and
  pings it on the minimap. The wire sends the rear as phase 0, so the client draws its rearing coil with no protocol
  change.
- **Lasting wounds** (`w.wd`). Damage from weapons, burning ground and mound shells persists. Under the ground it drinks
  back only the tar it splashed and spilled, up to its full health minus its wounds. Each burrow mends 15 % of them.
- **Unchanged.** Swats, mound shells (× 2), burning ground, the death latch (wormdeath `w.dead`; a death while rearing is
  one `die`), save and restore, and `game.horde.moves` (`actionAIBlight.blightThreat`), which this lane does not touch.

## Results: before and after

| Run | Config | Tier | Runs | Won | Mean wave | AI seats fallen by wave 10 | AI seats standing at the end | Worm-led HQ falls before wave 15 | Worm-led HQ falls, all | Worms killed | Mean worm life (min) | Worm HQ blows, waves 15+ (per run) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| after | AI + AI | nightmare | 5 | 2/5 | 34.6 | 0/10 | 3/10 | 0 | 9 | 62/67 | 1.44 | 28 |
| after | AI + AI | veteran | 5 | 5/5 | 30 | 0/10 | 10/10 | 0 | 5 | 54/55 | 1.33 | 14.2 |
| after | turtle + AI | nightmare | 5 | 0/5 | 31.4 | 0/5 | 0/5 | 0 | 6 | 47/51 | 1.63 | 21.4 |
| after | turtle + AI | veteran | 5 | 4/5 | 29.2 | 0/5 | 3/5 | 0 | 3 | 52/52 | 1.38 | 21.4 |
| before | AI + AI | nightmare | 5 | 0/5 | 29.4 | 0/10 | 0/10 | 2 | 15 | 49/52 | 1.28 | 33 |
| before | AI + AI | veteran | 5 | 5/5 | 30 | 0/10 | 10/10 | 0 | 4 | 54/55 | 1.04 | 21 |
| before | turtle + AI | nightmare | 5 | 0/5 | 27 | 0/5 | 0/5 | 5 | 14 | 43/43 | 1.25 | 20 |
| before | turtle + AI | veteran | 5 | 3/5 | 25.4 | 2/5 | 3/5 | 3 | 12 | 43/43 | 1.39 | 34.2 |

Per seed:

| Config | Tier | Seed | Before: result | Before: AI seats fell | Before: wave-5 Worm leaps / HQ blows / life (min) | Before: worm-led HQ falls < w15 | After: result | After: AI seats fell | After: wave-5 Worm | After: worm-led HQ falls < w15 |
|---|---|---|---|---|---|---|---|---|---|---|
| AI + AI | veteran | 3 | won | up, up | 6 / 0 / 0.71 | 0 | won | up, up | 5 / 0 / 1.02 | 0 |
| AI + AI | veteran | 4 | won | up, up | 6 / 0 / 0.81 | 0 | won | up, up | 6 / 0 / 1.07 | 0 |
| AI + AI | veteran | 5 | won | up, up | 7 / 0 / 0.9 | 0 | won | up, up | 7 / 0 / 1.24 | 0 |
| AI + AI | veteran | 6 | won | up, up | 7 / 0 / 0.94 | 0 | won | up, up | 7 / 0 / 1.21 | 0 |
| AI + AI | veteran | 7 | won | up, up | 11 / 3 / 1.3 | 0 | won | up, up | 8 / 0 / 1.44 | 0 |
| turtle + AI | veteran | 3 | lost w25 | w6 | 27 / 12 / 3.23 | 1 | won | up | 6 / 0 / 1.16 | 0 |
| turtle + AI | veteran | 4 | won | up | 12 / 8 / 1.41 | 0 | won | up | 9 / 0 / 1.62 | 0 |
| turtle + AI | veteran | 5 | lost w12 | w5 | 34 / 22 / 4.01 | 2 | lost w26 | w24 | 8 / 0 / 1.4 | 0 |
| turtle + AI | veteran | 6 | won | up | 13 / 15 / 1.46 | 0 | won | up | 7 / 0 / 1.25 | 0 |
| turtle + AI | veteran | 7 | won | up | 7 / 0 / 0.91 | 0 | won | w30 | 6 / 0 / 1.05 | 0 |
| AI + AI | nightmare | 3 | lost w35 | w35, w35 | 7 / 0 / 0.92 | 0 | lost w35 | w35, w32 | 8 / 0 / 1.41 | 0 |
| AI + AI | nightmare | 4 | lost w22 | w16, w22 | 12 / 8 / 1.41 | 2 | lost w35 | w30, w35 | 7 / 0 / 1.26 | 0 |
| AI + AI | nightmare | 5 | lost w25 | w25, w25 | 5 / 0 / 0.72 | 0 | won | w34, up | 5 / 0 / 1.04 | 0 |
| AI + AI | nightmare | 6 | lost w30 | w20, w30 | 7 / 0 / 0.94 | 0 | lost w33 | w33, w31 | 6 / 0 / 1.1 | 0 |
| AI + AI | nightmare | 7 | lost w35 | w27, w35 | 5 / 0 / 0.68 | 0 | won | up, up | 5 / 0 / 0.92 | 0 |
| turtle + AI | nightmare | 3 | lost w32 | w21 | 23 / 8 / 2.59 | 1 | lost w28 | w23 | 6 / 0 / 1.13 | 0 |
| turtle + AI | nightmare | 4 | lost w14 | w14 | 17 / 13 / 1.97 | 2 | lost w35 | w26 | 9 / 0 / 1.61 | 0 |
| turtle + AI | nightmare | 5 | lost w25 | w22 | 17 / 17 / 1.9 | 1 | lost w35 | w35 | 8 / 0 / 1.41 | 0 |
| turtle + AI | nightmare | 6 | lost w33 | w26 | 8 / 0 / 1.04 | 0 | lost w29 | w24 | 6 / 0 / 1.03 | 0 |
| turtle + AI | nightmare | 7 | lost w31 | w20 | 16 / 12 / 1.82 | 1 | lost w30 | w21 | 7 / 0 / 1.31 | 0 |

What it shows:
- **No worm-led headquarters fall before wave 15** in any of the 20 runs (10 before). No AI seat fell by wave 10 (2 before).
- **The wave-5 Worm is fought and killed at the line.** After, it makes 5-9 leaps, has no blows on a headquarters, lives
  0.9-1.6 minutes and is killed in every run.
- **Turtle + AI Veteran: 4/5 won (3/5 before).** The remaining loss, seed 5, now falls on wave 26 instead of 12.
- **It is still a threat later.** From wave 15 it strikes headquarters 14-28 times a run, and it led 3-9 headquarters
  falls per configuration.
- **Nightmare got easier.** The AI pair won 2/5 (0/5 before), and each configuration lasted 4-5 waves longer on average.
  Apocalypse was not run. I made no further retune: the director scales waves with the measured strength.

## Tests

`test/mire-worm-targeting.test.js`:
- the gate and the rear curve;
- the rear stands as a live unit at its spot, the wire sends it as phase 0, and every impact lands on the spot marked a
  rear and an arc earlier;
- on wave 5 no landing or eruption comes within `hqClear` of a headquarters, even when the headquarters is all that is
  left;
- on wave 5 it leaps for a squad rather than a nearer headquarters;
- from wave 15 it strikes a headquarters;
- the wave-5 ward on a headquarters;
- wounds persist through a burrow;
- one death when it is shot while rearing;
- save and restore while it rears.

`test/mire-worm-death.test.js` (wormClear) now counts the events before the clear, since the rise is now followed by the rear's `mark`.

Results after merging `feature/unity-client`: the three Worm test files pass (18 tests). `npm test` passes: 776 tests, 1 skipped, 0 failures, plus a separate file run with 1 test passing.

## Release notes

- Blight: the Worm no longer goes straight for your headquarters in the early waves. Until wave 15 it attacks your lines, field works and army, and stays clear of headquarters. From wave 15 your base is fair game again.
- Blight: before every leap the Worm now rears up where it stands for a few seconds, open to every gun. The ground where it will land trembles and is pinged on the minimap: clear out, or hit it before it jumps.
- Blight: damage you do to the Worm now sticks. Under the ground it only drinks back the tar it splashed, not its wounds, so steady fire and shells on its mound wear it down.
