# Visual showcase battle (capture harness)

One combined-arms battle that every visual agent can start, frame and capture from the CLI, so looks are judged on the same
scene each time. Code: `unity/Assets/ShatteredEmpires/Runtime/App/GameBootstrap.Showcase.cs` (static class
`SE.Runtime.App.Showcase`). Owner: battle agent (ask in REQUESTS.md for changes, or claim the file).

## What it is

A real sandbox match on a local server, staged by the server's `showcase` scenario (`server/sim/actionGame.js`
`stageScenario`): 36 units a side (rifle squads, tanks, IFVs, mortars, anti-armour teams, self-propelled guns, armoured
cars, helicopters and fighters) facing each other across the sandbox continent's town. Six seconds in, two thirds of your
side attack-move into the town; the enemy side guards. Every tracer, blast, wreck and sound comes from the authoritative
combat events, exactly as in a match. Fog of war is on (as in play).

## Use

Take the editor lock first (`docs/agents/EDITOR_LOCK`, see COORDINATION.md). All paths below assume
`--project-path D:/Projects/shattered_empires/unity`.

```bash
unity command editor.playmode start
unity command script eval "return SE.Runtime.App.Showcase.Start();"          # seed 11; Start(7) for another continent
unity command script eval "return SE.Runtime.App.Showcase.Status();"         # repeat until "battle: N vs M units ..."
unity command script eval "return SE.Runtime.App.Showcase.Camera(\"battle\");" # close 3 | battle 8 | operational 20 | strategic 60 | "12"
unity command script eval "return SE.Runtime.App.Showcase.Ui(false);"        # clean frames (Ui(true) to judge HUD clutter)
unity command script eval "return SE.Runtime.App.Showcase.Capture(\"battle_mid\");"
unity command script eval "return SE.Runtime.App.Showcase.Capturing;"        # false when the PNGs are written
unity command editor.playmode stop
```

- `Start(seed = 11, key = "showcase", port = 8091)` starts `node server/index.js` on port 8091 (HOST 127.0.0.1) unless
  something already listens there, then opens the sandbox match and stages the scenario. Other scenario keys work too
  (`tanks`, `mixed`, `artillery`, `air`, `stronghold`, `massive`). The player's saved server is restored afterwards.
- `Camera(preset, yaw = 0, follow = true)`: the camera follows the line of contact (the weighted midpoint of the
  closest hostile pairs of ground units), easing as the fight moves. `follow: false` holds the current spot. Panning with
  the keys stops the follow.
- `Weather(mode)`: `server` (live field), `clear`, `overcast`, `rain`, `storm`, `fog`, `snow`. A forced mode is held over
  the server's weather snapshots until `Weather("server")`.
- `Capture(name, frames = 6, gap = 0.15, folder = "showcase")` writes `D:/Projects/se_scratch/shots/<folder>/<name>_<k>.png`.
  Frames are grabbed at the end of the frame, kept in memory and encoded after the burst, so the spacing is real time.
  Pass your agent name as `folder` (for example `"battle"`). Six frames 0.15 s apart show jitter, muzzle flicker and
  blast growth; a single frame is `Capture("x", 1)`.
- With the HUD hidden (`Ui(false)`) frames are the game camera rendered offscreen at 1920x1080 whatever the Game view size; with the HUD shown they are the Game view at its own size (use that only to judge HUD clutter).
- `Status()` also reports live particles and the small-arms shots presented so far (`shots N at t S`), a rough intensity meter.
- `StopServer()` stops a server the harness started; otherwise it keeps running for the next Play Mode session. A
  recompile can kill it while the port still reads as open; if `Status()` stays at "waiting for server (Connecting)", call
  `Start` again.
- **Per-unit follow (motion agent):** `Follow(what, distance = 3, yaw = NaN)` follows one unit; `what` is a unit id, a server
  type (`tank`, `armored_car`, `helicopter`, `fighter`, `rifle_squad`, ...) or a renderer kind (`Tank`, `Heli`, `Ifv`, ...).
  It prefers your own moving units near the camera, picks the next of that kind when it dies, leads the unit by its velocity
  so it stays mid-frame, and aims at the ground point behind an aircraft so the aircraft is centred. `FollowInfo()` reads the
  unit's speed, drawn speed, yaw rate, body pitch and roll, smoothed acceleration, turret offset and slew rate, or altitude,
  pitch, bank and turn rate for aircraft. `Log(name, seconds = 6, gap = .1, folder = "motion")` writes that line every `gap`
  seconds to `shots/<folder>/<name>.txt` (poll `Logging`). `Drive("6,0;6,4")` sends your followed unit through legs
  (forward, right in map units, relative to its pose now; the first replaces its orders, the rest queue). `Census()` lists
  the unit types in the match (yours / theirs).

## Good shots

| Shot | Calls |
|---|---|
| Firefight, mid zoom | wait ~20 s after `Status` reports the battle, `Camera("battle")`, `Capture("mid")` |
| Close detail | `Camera("close", 30)`, `Capture("close")` |
| Operational read | `Camera("operational")`, `Capture("op")` |
| Strategic read (badges, clutter) | `Camera("strategic")`, `Ui(true)`, `Capture("strat", 1)` |
| Weather | `Weather("storm")`, wait 3 s, `Capture("storm")`, then `Weather("server")` |

Timing: the attack starts 6 s after staging; contact is usually 10-20 s later; the fight lasts a minute or two. Start again
for a fresh battle.

## Polish staging (polish-2, 2026-12-13)

Dev-only sandbox scenarios in `server/sim/devPolishScenario.js` (hooked from `actionGame.js` `stageScenario`). They stage the
moments the visual checks need instead of waiting for them in the battle: `polish` stages all five stations (at least 18
map units apart), `polish_<station>` one of them. Stations: `barrage` (four of your squads, two on a slope and two on flat
ground, under one enemy SP gun with a spotter), `pinned` (one squad pinned on a hillside by riflemen upslope), `crest`
(a pinned squad on a crest's reverse slope, riflemen and a mortar beyond), `defences` (MG tower, two AT guns, AA battery,
bunker, perimeter turret, artillery behind, assaulted by infantry, tanks, armoured cars, helicopters and fighters),
`trench` (a finished trench held by three squads, shelled by an SP gun). Your squads hold fire. Re-staging clears the
previous polish units, buildings and trenches and uses the same spots, so `UnitRenderer.LegacyPosture` A/B fits in one match.

```bash
script eval "return SE.Runtime.App.Showcase.Start(11, \"polish\", 8161);"
script eval "return SE.Runtime.App.Showcase.Stage(\"polish\");"           # (re)stage; stores the reply
script eval "return SE.Runtime.App.Showcase.PolishInfo();"               # stations: x, z, enemy dir dx/dz, ids A/B
script eval "return SE.Runtime.App.Showcase.Go(\"crest\", 2.5f, 90f, 18f);" # distance, turn (0 faces the enemy, 90 side-on), pitch
script eval "return SE.Runtime.App.Showcase.Move(\"pinned\");"            # the pinned squad crawls back down the slope
```

Headless check of the same staging (no editor): `D:/Projects/se_scratch/shots/polish2/stage.mjs` (posture, suppression,
men per station every 5 s) and `rise.mjs` / `rise2.mjs` (a pinned or prone squad's response to a move order).
Bridge debugging: `CityRenderer.DebugHideBridge` (bits: 1 bays, 2 rails, 4 piers, 8 caps, 16 abutments, 32 fallen spans,
64 deck strip, 128 verge band, 256 the old bay split) then `DirtyAll()` on the city renderer.
