# airflight (2026-12-29)

Lane `fb/airflight`, worktree `D:/Projects/se_scratch/fb/construct`, from 7dc2cb8a.

User: "improve the flying paths of jets, they don't look like they are flying the way a plane does when they turn, their nose
doesn't lead and dog fight or jets doing anti-air don't look correct ... Also the warthog doesn't shoot out of its nose like it
should", "air units that are at base shouldn't use fuel to fly", and (added mid-lane) "I also don't see any explosions for the
sam site missiles".

## Items

| # | Item | Status | Files |
|---|------|--------|-------|
| 1 | Fixed-wing flight model (client): nose leads, banks into turns, pitch, turn limits, no sliding | done | `unity/.../Military/UnitRenderer.cs` (FlySnapshot), `UnitRenderer.Flight.cs` (WingTrack, NoseAim, TryLastAirPose, TryAirGun), `Core/PerfFlags.cs` |
| 2 | Dogfights: lag/lead pursuit, overshoot → extend, break turns, slashing passes; missiles only in the nose cone | done | `server/sim/actionFlight.js` (dogfightMove), `airSuperiority.js` (cone 1.05 → .6), `unitShape.js` (dfPhase, dfUntil) |
| 3 | Jets on helicopters / drones: diving slashing passes, extend and re-attack, missiles along the nose, flares from the target | done | as 2 (flares existing, countermeasures.js) |
| 4 | Warthog gun run: dive, long burst from the nose muzzle along the nose axis, impacts walking up to the target | done | `actionFlight.js` (run phases, entry point, rounded dive, GUN_OPEN/CLOSE), `App/GameBootstrap.GunRun.cs` |
| 5 | Server authority, turn-rate limits, tests | done | `test/airflight-2026-12-29.test.js` |
| 6 | No fuel burnt over your own base | done | `server/sim/actionAir.js` (AIR.baseRadius 3.5, overOwnBase, u.atBase) |
| 7 | SAM missiles end in a visible detonation; shoot-downs explode and fall burning | done | `Effects/EffectsRenderer.AirBlast.cs` (new), `EffectsRenderer.AAMissiles.cs`, `EffectsRenderer.Combat.cs`, `App/GameBootstrap.cs`, `App/GameBootstrap.Air.cs` |
| 8 | Captures and videos: 'fbairflight' staging, 'airflight' group | done | `server/sim/devAirFlightScenario.js`, `actionGame.js`, `tools/fb-shots.mjs`, `App/GameBootstrap.AirFlightShots.cs`, `App/GameBootstrap.FeedbackShots.cs` |

### Root causes
- Nose outside the turn: the server's yaw was already smooth (probe: max yaw change .23 rad a tick, zero slip). The client
  pulled a jet's drawn position sideways onto the track while its heading chased the velocity with lag, so the nose sat 20-30°
  outside every turn. Now the drawn jet flies a pursuit of a point .35 s ahead on the interpolated track (feed-forward turn rate,
  a per-type turn limit), banks from its own turn rate, and the position follows the nose.
- Warthog firing backwards: the burst opened 2.5 → .6 out for 1 s, carrying the jet past its own impacts; the client muzzle was a
  horizontal offset shifted into the run plane, nose level. Now the burst opens 4.8 → 3.0 out in a dive, impacts walk up to .7
  past the target, the tracers leave the GAU-8 muzzle in the nose and the drawn nose pitches onto the impacts.
- No SAM explosions: aircombat turned the AA Battery's 'airburst' into guided 'SAM missiles' with airburst off (no 'flak'
  event), and the client only drew `AAMissileBurst`, a .09 s pop a few pixels wide; aircraft 'kill' events drew nothing.

### Off switches
`-perf-off airflight` (all), `jetflight` (old flight drawing), `gunnose` (old muzzle), `airblast` (old pop, no shoot-down).

## Merge notes
- `server/sim/unitShape.js`: three keys appended to UNIT_KEYS (`dfPhase`, `dfUntil`, `atBase`) — conflicts with any lane
  appending keys; keep all.
- `Core/PerfFlags.cs`: `OffJetFlight, OffGunNose, OffAirBlast` at the end of the Off block; ParseOff / DescribeOff appended.
- `GameBootstrap.FeedbackShots.cs` line 77 (battleKey whitelist) and the dispatch line after `fbforest` — one-line conflicts.
- `server/sim/actionGame.js`: one import and one stageScenario line after aircombat's.
- `GameBootstrap.cs` kill case: one `else if (IsAircraftType(t)) PresentShotDown(...)` before the infantry branch.
- No protocol change, no notifications added.

## Verification
- Server: air-area tests (warthog-flight, air, action-air, airhimars, aircombat, airctl, airwing, aiair, mire-air, airflight) 62/62 pass;
  full `npm test` 1073 pass / 0 fail / 1 skipped; `npm run test:load` pass (tick p95 25.7-30.1 ms, p99 34-48.7 ms, budget 100 ms).
  The new test file fails 3/4 on the base server (burst opens too close, no extend, fuel burnt over base) and passes 4/4 here.
- Duel probe (8 seeds, jet fighter vs target): helicopter killed in 15.8 s (base 14.3), recon drone 3.2 s (2.6), Warthog 12.2 s
  (10.3), jet vs jet 6/8 decided in 45.5 s with 0 attackers lost (base 3/8, 30.6 s, 3 lost): dogfights last a little longer.
- Unity: player build (Mono2x) 0 errors.
- Captures: `node tools/fb-shots.mjs --scenario=airflight` (day, night), before = base server + `--perf-off=airflight`.
  Shots and recorded tours in `D:/Projects/se_scratch/fb/airflight_shots/{after,before,night}`
  (`after/airflight_tour_after.mp4`, `before/airflight_tour_before.mp4`: dogfight, jet on helicopters, Warthog gun runs, SAM range).
- FPS (uncapped, 1920x1080 high, close/middle/far): very noisy on the shared PC (other lanes' builds and games); five interleaved
  new/old pairs split both ways (e.g. new4 vs off4: dog mid 145 vs 59, gun mid 94 vs 60, SAM far 100 vs 55; new3 vs off3 the
  reverse). No consistent regression; far zoom stays above 50 in every run.

## Open
- Bomb-run line as Black Tide chevrons (asked late): tried (HordeTelegraphs lane texture on the run) but it rendered as a solid
  orange band with stepped edges; reverted, left open.

## Release notes
### Gameplay
- Warthog gun runs: the Warthog lines up from well out, dives on the target and fires one long burst with the target ahead, the shells walking up to it, then pulls out and comes round again.
- Dogfights: fighter jets fly lag pursuit, overshoot and extend away, break hard when a foe sits on their tail and make diving slashing passes on helicopters and drones; they fire missiles only with the foe in front of the nose.
- Aircraft circling over your own airfield or headquarters no longer burn fuel.
### Visuals
- Jets fly like planes: the nose leads through every turn, they bank into turns and pitch into climbs and dives, with no sliding sideways.
- The Warthog's cannon fires from its nose, along the nose, with the nose pitched down onto the target.
- Every SAM and AA missile that reaches an aircraft bursts in a bright airburst with a fireball, fragments and a drifting smoke puff; misses and decoyed missiles self-destruct in a smaller puff.
- Aircraft shot down explode and fall burning, trailing smoke, and burst where they hit the ground (before they simply vanished).
