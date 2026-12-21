# Claimunseen lane (2026-12-20): capture orders on unseen sites, and bridge pathing

Branch `fb/claimunseen`, worktree `D:/Projects/se_scratch/fb/claimunseen`, from `feature/unity-client` 7353abf.

## Part 1: send troops to claim a city you have not seen

User: "You still can't send troops to cities you haven't seen yet to claim, you should be able to."

### Root cause

Since 0.8.1 (the Halo Wars fog, `server/sim/fogBase.js`), every site is on every player's map from the first sync. A
never-seen site comes as a neutral match-start record (`memory: true`, `owner: -1`, `hq: 0`; `fogBase.js:44-46`,
served by `actionGame.viewerSnapshot`). The client therefore treated it as claimable, and only the server refused.

| Layer | File:line (7353abf) | Verdict |
| --- | --- | --- |
| Server order validation | `server/sim/actionGame.js:963-966` (`case 'capture'`) | **The block.** `if (!site \|\| !civ.siteIntel.has(site.id) && !civ.visible[site.tile]) return { error: 'Scout that objective first.', code: 'hidden' }`. A site that was never in sight has no `siteIntel` entry, so the order was refused. The fog rework (`docs/WORLD_VISUAL_PASS.md`, "every order or placement check on explored ground is unchanged") left this check in place. That is why the earlier report was not fixed. |
| Client right-click | `Commander.Action.cs:251` (`ActionContextOrder`) | Not blocking. `SiteAt` finds the memory record, and `Headquarters == 0 && Owner != CivId` holds for a start record, so it sends `{c:'capture'}`. The refusal came back as the toast "That target is hidden in the fog · scout it first" (`Commander.Markers.cs:200`). |
| Cursor | `Commander.Cursor.cs:127` | Not blocking. It shows the Capture cursor (the site test runs before the impassable test). |
| Hover / pickable filters | `Commander.Action.cs:61` (`SiteAt`) | Not blocking. No fog filter on sites. |
| Minimap | `Commander.Action.cs:101` (`MinimapOrder`) | A minimap right-click was always a plain move, never a claim. Not a refusal, but the minimap shows sites, so it now claims too (below). |
| Protocol | `ProtocolDecoder` / `ClientSession` | Not blocking. Memory sites are decoded into `session.Objectives` like any other. |
| AI | `actionAI*.js` | Not affected. The AI never sends `c:'capture'`; it moves its squads into zones (`moveGroup`, mission orders), and its target choice reads its own `siteIntel`. There is no shared validation. |

### Fix

- `server/sim/actionGame.js` `case 'capture'`:
  - Any existing site id is accepted. The only refusal left is `no_site` for an id that is no site; site ids are public
    because every site is on the map.
  - The site is named by `cmd.site` only. It used to accept a building id as well (`cmd.id` → its site), which could
    probe for structures out of sight.
  - Out of sight (`!civ.visible[site.tile]`), the order is a move-and-claim: `moveGroup(..., { unknown: true })`, the
    same rule as a move into undiscovered ground (VISION 2026-11-20). Members with no route to the zone head for the
    nearest reachable ground toward it, and the answer is `{placed, blocked}` with no note and no refusal.
  - On arrival the normal rules apply. `u.captureSite` is set; a free zone is captured by `captureStep`. The units march
    in `assault` mode, so an enemy-held site is fought for. A site with a headquarters cannot be captured (as before),
    and the squads engage what they find.
- Client `Commander.Action.cs`:
  - A minimap right-click inside a claimable site's zone (no headquarters, not ours, seen or not) now sends a capture
    order, as the world view does (`MinimapSite`).
  - `DevRightClick` is a capture-run helper. It selects units and runs the real right-click path at the site's screen
    point.
- Dev staging:
  - `fbclaim` sandbox scenario (`devFeedbackScenario.js` `stageClaim`, routed in `actionGame.stageScenario`). The
    sandbox reveals the map to humans, so this turns that off and forgets what you have seen. It puts two rifle squads
    at your HQ and names the nearest neutral site out of sight.
  - `claim` capture group (`GameBootstrap.FeedbackShots.cs`) and `node tools/fb-shots.mjs --scenario=claim`.

### Information leaks

- The order's answer no longer reads anything live about an unseen site:
  - acceptance depends only on the id existing;
  - routing failures (a zone walled in by enemy structures, cut off by water) are hidden by `unknown`;
  - the `crossing` bridge note is not sent for an unseen target.
- Test `the answer to a capture order on an unseen site does not depend on who holds it` covers this. It gives the same
  order on a neutral site, an enemy-held one and one an enemy is capturing. All three answers are identical (`deepEqual`)
  and contain no owner, hq, by, capture, contested, note or crossing field.
- Units, ownership and buildings at the site are revealed only when the squads see them, through the ordinary vision
  rules. Nothing about the site changes on the client when the order is sent.
- A site in sight answers as before: route failures and bridge notes are given, because the player can see the ground.
- Residual: once the squads are on their way, the player learns what any scouting unit would learn.

### Tests

`test/claim-unseen-2026-12-20.test.js` (4 tests; all 4 fail on 7353abf and pass now):

1. a capture order on a never-seen site is accepted (it was refused with "Scout that objective first"), and an unknown
   id is still `no_site`;
2. the squad walks to the never-seen neutral town and captures it;
3. the answer does not depend on who holds the site (neutral, enemy-held, enemy capturing);
4. an unseen site whose zone the routing cannot reach still answers as placed, with no "blocked" refusal.

### Client verification

- Unity 6000.3.28f1 batch compile on the worktree: 0 errors (warnings only, all pre-existing).
- Windows player build: `D:/Projects/se_scratch/fb/player_claimunseen/ShatteredEmpires.exe`. Build succeeded.
- Capture run: `node tools/fb-shots.mjs --player=... --out=D:/Projects/se_scratch/shots/claimunseen --scenario=claim
  --only=claim`. The log reads:

  ```
  FB-SHOTS claim site 6 'Pylon Ridge' memory=True owner=-1 hq=0 seen=True
  FB-SHOTS claim order kind=capture state=accepted reason=
  FB-SHOTS claim captured=True after 45 s
  ```

  - The right-click resolved to a capture order on the memory record, the server accepted it, and the squads took the
    town. Shots: `claim_0_unseen.png`, `claim_1_ordered.png` (the greyed, remembered town with the capture lines) and
    `claim_2_captured.png`.
  - `seen=True` is the client's explored mask. It still holds the sandbox's full reveal from before the staging turned
    fog on. On the server the site was out of sight and had no intel, which is the case that used to be refused.

## Part 2: "There were also some pathing issues around a bridge in a recent match"

### Reproduction

- Matches start without bridges (NAV_BRIDGES.md). The authored maps that say "bridged" have none at start: their
  rivers are forded. Bridges come from the Bridge tool, engineer roads and claim roads.
- New tool `tools/bridge-probe.mjs` (library `tools/bridge-probe-lib.mjs`).
  - **`ai <map> <seed> <minutes>`** runs an AI-only match and samples every ground unit within 3 hexes of a bridge.
    It records:
    - stuck episodes, counting units held at a crossing (`ai-stuck-trace.mjs` skips those);
    - the longest crossing wait and the largest queue;
    - units on the water off the deck;
    - BACK three-point turns on a deck;
    - goal reversals.
  - **`orders <map> <seed> --bridge=k`** stages a bridge and runs player-style orders across it:
    - The staging lays roads between the main sites (bridges laid by the planner). Where those all ford, it lays
      Reinforced Road Bridges by hand over the vehicle-stopping river nearest the first start.
    - Each trial is a mixed group of 18: 8 rifle squads, 4 tanks, 2 armoured cars, 2 technicals and 2 scout buggies.
    - The four trials: blob across, blob back, column across (one order per unit, a second apart), and both ways (a
      second group from the far bank at the same time).
- Runs: 9 maps with rivers or straits (twin_rivers, mirefen_gap, highland_fork, three_crowns, iron_front, fjordmark,
  stepping_stones, saltmarsh_estuary, compass_rose), seeds 1–2 and bridges 0–2. That is 54 runs of 4 trials.
  - Authored terrain ignores the seed, so most seed pairs repeat. Twin Rivers and Saltmarsh differ.
  - The "before" runs used a snapshot of 7353abf's `server/sim` (`--sim=`).

### Causes found

1. **Vehicles stranded in a lane pocket (main cause).**
   - Standing is tested on a sampled body: the centre and four rim points. Where two road lanes meet at an angle (a
     bridge end, the outer side of a bend in the deck lane), there are pockets of standable ground. The way out of a
     pocket crosses a band 0.07–0.16 wide that the samples call unstandable, while the planned line goes through.
   - A tank or wheeled vehicle that sidestepped out of the crowd into such a pocket could not step on. The existing
     sliver hop is only 0.07, and a vehicle cannot sidestep, only turn. It stood blocked until the stuck ladder gave its
     order up.
   - Probe cases: a tank on the deck at Mirefen Gap, a technical and a scout buggy at the bank, and an armoured car at
     Fjordmark.
2. **BACK on the deck.** The aifollow lane's BACK three-point turn for wedged wheeled vehicles also started on bridge
   decks. A deck is one lane, served one way at a time (`nav.trafficAllows`). A vehicle backing there backs into the
   column behind it, or against the traffic rule. Probe: 49 deck back-outs over the 216 trials before.

Not found:

- Deadlock at the traffic rule. Opposing traffic always completed, because the `crossPass` after `PUSH.cross` breaks
  every hold.
- Units on the water beside the deck (`wet` 0 everywhere).
- Order reversals near bridges (0).
- Formation slots off the deck. The slots are at the destination, and units file over the lane.
- The Mire on bridges and wrecks on decks were not reproduced. The wreck pass (`PUSH.wreck`) already covers wrecks.

### Fix (`server/sim/actionOrders.js`, `server/sim/actionNavigation.js`)

- **Wider hop.** If the 0.07 sliver hop fails, a unit on a road or river hex that has been held for
  `LANE_HOP_HELD` (4) ticks by the ground (not by other units) hops up to `LANE_HOP_WIDE` (0.16) toward its waypoint,
  where it can stand.
  - This can never pass through a structure or a cliff. Around any solid wall (0.12 or more thick), the ground that no
    body (radius 0.14 or more) can stand on is over 0.4 wide.
- **Back to the centre line.** If the hop is also refused (the unit is at the outer edge of a bend), it steps back
  toward the road's centre line (`nav.laneCentre`, the nearest point on the hex's road half-edges).
- **No BACK on a deck.** BACK never starts on a deck tile or backing onto one, and a back-out stops on reaching a deck.
- **Counter.** New stuck counter: `laneHop`.

### Results (`tools/bridge-probe.mjs orders`, 54 runs × 4 trials, 18 or 36 units each)

| Trial | Missed units before → after | Orders given up | Stuck episodes (30 s) | Deck back-outs | Median / max all-in (s) before → after |
| --- | --- | --- | --- | --- | --- |
| blob across | 0 → 0 | 0 → 0 | 0 → 0 | 8 → 0 | 41 / 65 → 41 / 78 |
| blob back | 2 → 0 | 4 → 0 | 4 → 0 | 10 → 0 | 46 / 94 → 46 / 59 |
| column across | 2 → 0 | 2 → 0 | 4 → 0 | 0 → 0 | 54 / 61 → 53 / 60 |
| both ways | 2 → 0 | 2 → 0 | 2 → 0 | 31 → 0 | 54 / 69 → 53 / 68 |

- Crossing waits are unchanged: the longest is 79 ticks before the pass, and queues are at most 6.
- The one slower run (Mirefen Gap bridge 2, blob across: 65 → 78 s) has no stuck unit. Its last vehicle takes another
  way round the crowd.
- AI-only matches (`ai`, 25 min): Iron Front seeds 1–3 (4v4), Three Crowns seeds 1–3 (FFA) and Compass Rose seed 1
  (FFA 8).
  - The AIs built no bridge on Iron Front or Three Crowns, and one on Compass Rose. No stuck episode near it before or
    after.
  - Player bridges are where the reported problem lives.
  - `laneHop` fires 47–67 times a match on Three Crowns, on roads off any bridge. The AI matches showed no new stuck
    episodes.
- **Iron Front reshape (fb/ironfront, 152).**
  - No bridges at start, before or after: no map lays any.
  - The Ashwater ford moved with the spine to (.43, .27). The fordable river hexes remain (vehicles can stand on them).
  - All 56 start pairs are joined for tanks.
  - The map description still says "bridged toward the coast", as every authored map with rivers does. That text
    predates bridge-less starts.

### Tests

- `test/bridge-traffic-2026-12-20.test.js` (Mirefen Gap):
  - a mixed group crosses as a column and as a blob both ways, all in within 120 s, with no order given up, no unit
    stuck for 30 s, nobody on the water and no deck back-out;
  - opposing traffic on two bridges completes within 150 s, with the same checks.
- `test/bridge-traffic-deck-2026-12-20.test.js` (Twin Rivers seed 2): opposing traffic on a bent deck. This covers the
  centre-line step and no BACK on the deck.
- With 7353abf's `actionOrders.js` and `actionNavigation.js`, all three tests fail: a tank, a technical and a buggy are
  left behind, and back-outs happen on the deck.

## Test run

- `npm test` after all development (claim and bridges): the main suite had 718 tests: 717 passed, 0 failed, 1 skipped.
  `test:load` had 1 test, which passed.
- Unity batch compile: 0 errors. The client changes are all in part 1; part 2 is server-only.

## Release notes

**Gameplay**
- You can now send troops to claim a town, city or outpost you have never scouted. Right-click it on the map or the minimap. They march there and take it if it is free, or fight for it if someone holds it. The order tells you nothing about who is there.

**Fixes**
- Tanks and wheeled vehicles no longer get stranded at a bridge end or on the deck after stepping aside in a crowd. They step back onto the road and cross.
- Wheeled vehicles no longer try a three-point turn on a bridge deck, which used to block the column behind them.
