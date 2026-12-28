# fb/polishmove: movement and units polish (2026-12-28)

Lane: orders, movement, cameras, unit animation and capture feedback, after the 0.18.0 release. Branch `fb/polishmove`
from 9eb12bf5. Evidence (shots, clips, move-scenarios numbers) in `D:/Projects/se_scratch/fb/polishmove_shots/`.

## 1. Order lines cross in a tangle: done
**Cause** (three parts, found with route plots of move-scenarios `--dump`, `polishmove_shots/routes/cmp_*.png`):
- follow-allies routing (`shareRoute`): a member joining a leader's route went to the leader's own line and fanned out
  to its slot at the end, so every group route became a starburst converging on one point and fanning out (the
  trailer's s10_storm3 tangle; the plot of the open-ground march shows it plainly);
- slot assignment: the rank sort (front row = furthest along) keeps the arrangement only for a block; a column or a
  group turned to the move crossed (slot lines crossing at any angle: 62 / 153 / 30 / 116 pairs in open / angled /
  court / breach);
- the ribbons: thick slabs per member, segments shared by followers drawn on top of one another, and a dashed spoke
  from every member's slot to the clicked point.
**Changed**
- `server/sim/actionOrders.js`: `uncrossSlots` (pairwise 2-opt exchange on member-to-slot distances after the rank sort;
  bounded passes, deterministic) and `laneRoute` (a follower first tries a lane beside its leader: the leader's
  waypoints offset by the member's start offset easing into its slot offset, every leg line-tested; falls back to the
  old join at chokes). Counter `navStats.routeLane`.
- `Commander.Waypoints.cs`: ribbons thinner and fainter with group size, shared route segments drawn once, no dashed
  spoke from a routed member's own slot to the clicked point.
- `tools/move-scenarios.mjs`: new `angled` scenario (a column sent at an angle), metrics `slotCrossAll`, `pathCross`,
  `pathCrossSharp`, and `--dump=file_%.json` for route plots (`polishmove_shots/plot-routes.mjs` draws them).
**Verify**: select a 12+ unit mixed group, order a move across open ground and an attack-move into a city: lanes run
side by side; no starburst at the destination.

## 2. Same-tick order and gate fall: done
**Cause** (reproduced with the new move-scenarios `gatefall` scenario: 12 vehicles ordered into a shut hostile ring, the
gate nearest them falls in that same tick; before: 0 of 4 seeds got 90% of the group inside, ever):
- members sent to batter the gate resumed their goal when it fell, but that goal was the raw formation slot inside the
  court (often on a building): no route, so they halted where they stood;
- members whose way to the gate front failed (a crowd there) got no order at all and stayed at home;
- an order planned while the ring was shut was never re-planned when another piece or gate of it opened.
**Changed** (`server/sim/actionOrders.js`, `server/sim/actionGame.js`):
- `routeSlot`: the gate-front search widens to 3.1 when crowded, the goal kept to resume is standing ground near the
  slot, and a member with no way to the gate front still takes the order (startOrder: fallback or batter the gate);
- `stopUnit` resume: no route → `resumeFallback` (nav.fallback, or the gate still in the way) instead of halting;
- `ActionGame.removeBuilding` sets `game.wallOpened` for a wall piece or gate (new `GAME_LATE` field); the next motion
  pass runs `wallOpenedStep`: members battering another piece of that ring switch to the new way in at once (at most
  48 routes), and members whose goal or route end lies within the ring's reach ask for a whole new route through the
  routing budget (`u.replanWant = 3`, handled in `stallCheck`, old route kept when none is found).
**Evidence**: gatefall tIn90 (90% inside the ring) 999 (never, 4 of 4 seeds) → 25.0 s (4 of 4).
**Verify**: storm a walled AI city, order tanks to its court just as artillery drops the gate: they drive in.

## 3. One-click turret delay: done (client prediction)
**Cause**: the server applies perimeterTurret synchronously, but only when the command is worked at its next tick; the
site then reaches the client with the next snapshot (a tick, the network and the decode: about 15 frames). The slot also
left the empty-slot list a moment before its site arrived, so nothing showed in between.
**Changed**: `CityRenderer.DefenceSlots.cs` (`PredictTurret` / `CancelTurretPrediction` / `DrawTurretGhost`) and
`Hud.TurretChoice.cs` (the slot item's click). The slot is drawn as a site going up from the next frame (a warm stamp
ring closing onto the pad and a lit symbol) until the turret's own record arrives at that spot, the server refuses, or
4 s pass. Two instances in the existing slot batches; no allocation.
**Verify**: click an empty defence slot's turret item: the warm ring stamps down at once and hands over to the
construction site; a refused order (hostile troops near) drops the ghost with the toast.

## 4. Aircraft and helicopter follow camera (jank 15): done
**Cause**: the follow eased the focus toward the followed point with a first-order lag (k = 1 - e^(-4 dt)): at steady
speed the view sat speed/4 behind (a jet well off centre), every uneven frame showed as a lurch, and the followed point
was the ground under the aircraft (y = 0), so a helicopter at altitude sat high in the frame.
**Changed**: `RtsCamera.cs` (`FollowStep`: the target's velocity, estimated from the followed point and smoothed, is fed
forward and only the remaining error is eased out; `followLift` raises the focus to the followed height) and
`Commander.cs` (`FollowPoint`: the drawn point of each selected unit, `UnitRenderer.TryGetDrawnPoint`, with y the mean
drawn height when the whole selection is airborne). Jumps and manual panning unchanged.
**Verify**: select a gunship or a fighter, press the follow key: it stays centred while it flies and circles, the view
orbits the aircraft itself, and panning still breaks the follow.

## 5. Tank suspension bounce and road-wheel spin (jank 27): done
**Cause**: both existed in code (`HullAttitude` springs, `wheelPhase` spin in `AddVehicle`) but never showed: the height
field is smooth at a hull's length, so on the move nothing excited the springs (only acceleration and turns, and the
heave clamp was -.004 .. .008); and the road wheel is a round dished disc with a ring of tiny bolts, so its spin
reads as still.
**Changed**: `UnitRenderer.Vehicles.cs` (`RideBump`: three fixed Perlin fields over the map push the pitch, roll and
heave spring targets, scaled with speed, bumps passing at about the springs' own frequency at road pace; heave clamp
widened to -.008 .. .012; applies to the close model and the merged LOD, which share `HullAttitude`), `UnitRenderer.cs`
(`WheelBump`: each close-model road wheel rides its own bumps within the existing ±.027 travel; a dark hub bar on each
outer wheel face, one `Model.Plate` instance a wheel, turns with the wheel). No GameObjects, three noise samples a
vehicle and one per close wheel.
**Verify**: drive a tank column cross-country at tactical and close zoom: hulls ride and rock gently, road wheels bob
and visibly turn (and counter-turn on a pivot).

## 6. Mire creature movement (jank 28): done (within the instanced job)
**Cause**: on open ground the bodies glided along the flow at one steady speed on one steady gait (a conveyor), the
VAT's `wade` clip was never used, and in the heap the "shoving" quarter just ran in place.
**Changed** (`Runtime/Horde/MireBodies.cs`, the Burst body job only; same instance format and shader):
- surge: each flowing body lunges and checks in its own rhythm (speed swings between ~0.2x and ~1.8x its mean, the
  distance covered unchanged), its gait rate following the speed, the nose dipping and a small hop off the ground in
  each lunge;
- crawl: a third of the thin-ground bodies crawl low and slower on the climbing clip;
- swim / splash: over half the heap's shovers swim on the `wade` clip, diving into the tar and breaking the surface in
  arcs (nose up coming out, nose down going in, hidden under the slick between arcs). No particle splash was added:
  the break-out arcs carry it; a droplet burst would need a hook into EffectsRenderer per body and was left out.
**Verify**: a Blight match at close and battle zoom: thin streams surge in waves rather than glide, crawlers mixed
in, and dense heaps churn with bodies porpoising through the slick.

## 7. Capture cheer (jank 29): done (synthesized)
**Changed**: new `Runtime/Audio/AudioSynth.Cheer.cs` (a squad's "hur-RAH!": 13-15 formant-synthesized voices entering
raggedly, pitch thrown up on the shout, a couple whooping on, a breath/scuffle bed and a short open-ground echo; ~2.8 s,
two variants, built at start-up), `RecordedAudio.cs` (cue `cheer`: a `cheer_01`/`cheer_02` recording when one is added,
else the synth), `GameBootstrap.cs` (the capture event plays it 0.3 s after the capture chord, positional, so the flag
rising and the men's cheer animation are heard too), `Resources/Audio/SOURCES.md` (provenance: original, no licence).
A preview port renders the same signal to WAV: `polishmove_shots/audio/cheer-preview.mjs` (`cheer0.wav`, `cheer1.wav`).
**Verify**: capture a site with infantry near it at battle zoom: the chord, then the cheer from the site. Listen for
whether the synth reads as men cheering; if not, drop a CC0 crowd recording in as `cheer_01.ogg`.

## 8. Towed field guns and mortars: barrel lay and bore-true launch

**Cause.** Only the SP gun and the tanks drew a laid barrel and recorded a muzzle (fb/jank). The towed field gun is one baked
mesh with its tube at a fixed ~6 deg, and its round left a generic point .12 ahead of the unit; the mortar bomb left
the squad's centre .04 up and climbed at its parabola's angle, not along the tube.

**Changed.**
- `ModelLibrary.GetSplit`: splits an authored model by connected pieces (vertices welded by position) with a vertex test.
  The field gun's tube, breech, recuperators and muzzle brake (every piece within .13 of the bore line, |x| < .05) become
  `MilitaryMeshes.FieldGunTube`; the rest (`FieldGunCarriage`: trails, wheels, shield, elevating gear) stays. Checked on
  FieldGun.bytes offline: 7 whole pieces, 652 triangles; the shield and the elevating arc are not cut.
- `UnitRenderer.FieldGunLay`: the tube elevates about the trunnion (0, .30, -.05) to the flat round's launch angle
  (height difference + its .03 apex over the range), ~17 deg/s, back to the travel lay with nothing to aim at; drawn as
  two parts (`Detail.FieldGunCarriage/FieldGunTube`, no new materials); muzzle tip and bore recorded for `TryGunMuzzle`.
- `TryMortarMuzzle`: the set-up tube's muzzle (from the model: tip (0, .581, .207) x .09, bore 62 deg up the facing).
  The mortar tube is .09 scale and its tube is welded to the bipod in the model, so it keeps its fixed lay (it already
  raises before firing); only the launch is bore-true.
- `WeaponMuzzle` uses them for `field_gun` and `mortar_team`; `Projectile` lays mortar bombs (and, with a flat-bore
  allowance, field-gun rounds) along the bore (`LayAlongBore`), still landing where the server says.
- `-perf-off gunlay` restores everything (whole mesh, old offsets).

**Files.** ModelLibrary.cs, MilitaryMeshes.cs, UnitRenderer.cs, UnitRenderer.GunLay.cs, GameBootstrap.cs,
GameBootstrap.Presentation.cs, EffectsRenderer.Combat.cs, EffectsRenderer.Shells.cs.

## 9. Editor only: re-importing a shader during Play broke the soldiers' materials

**Cause (by reading; see Verify).** Each soldier role's material is a runtime copy of `RenderResources.Instanced` with
`_Skinned = 1`, the bone texture `_SE_AnimTex` (not in the shader's Properties block) and `_SE_UpperMask`. Re-importing
InstancedLit.shader rebuilds the material's values from the Properties block, which drops the undeclared texture and
resets the two floats. With no bone texture the skinning reads nothing, so the soldiers stay broken until Play restarts.

**Changed.** `SoldierRig.EditorReassert()` (inside `#if UNITY_EDITOR`), called once a frame from `UnitRenderer.Draw`:
when the material has lost the bone texture or `_Skinned`, it sets all three again. Three property reads per role
a frame in the editor; compiled out of players. The shared shader file is not touched.

**Files.** SoldierRig.cs, UnitRenderer.cs.

## 10. Flaky test: spectator-delta-2026-11-19.test.js:207

**Cause.** After `msgs.length = 0` the test sends a second `obsWelcome` and takes the first snapshot it sees as the
reconnect's full set (`again.d === undefined`). The worker keeps ticking: a delta its old encoder posted before it read
the welcome is already queued on the main thread's port, is delivered after the synchronous clear, and is then taken
as "the reconnect's snapshot" (`d: 1`). The old-spectator check below it had the same race (a queued delta counted as
"a delta for an old client").

**Changed.** Both checks now anchor on the worker's own ordering: it sends the welcome and then the new encoder's full set
in one flush, so the test waits for the welcome and takes the snapshots after it. The assertions are unchanged (still
`d === undefined`, units present, no `d/sv/sd` for the old client, at least 3 snapshots).

The old-client check also waited a fixed 800 ms for at least 3 snapshots, which a loaded machine can miss; it now waits
for the first three after the welcome (same assertion, no wall-clock window).

**Verify.** The :207 race is from reading the worker (it was not reproduced here: 13 runs of the old file under load
failed only on the pace check). 10 runs of the new file under a full Unity build: 9 passed; 1 failed on the 8x speed
ack. Two checks in this test stay wall-clock by design and fail when the machine is saturated: the effective pace at
4x (old line 196, `pace > 1.5`) and the 8x acceptance (the worker refuses a speed its measured tick cost cannot keep).
Making those deterministic needs an injected tick cost in the worker; not done.

**Files.** test/spectator-delta-2026-11-19.test.js.

## Verification pass (end of lane)

**Unity.** Windows player built from this worktree (`D:/Projects/se_scratch/fb/polishmove_player/`, log
`polishmove_shots/build1.log`): exit 0, no C# errors, no shader errors. Fresh Library (cache server on); Workshop
content copied in from another lane (git-ignored, not committed).

**npm test** (`polishmove_shots/npmtest.log`): 956 tests, 947 pass, 5 fail, 3 cancelled, 1 skipped. Every failure is
`Cannot find package 'ws'`: this worktree's `node_modules` junction points at the main checkout's `node_modules`,
which was empty during the run. With the junction pointed at a copy that has `ws` (and put back afterwards) the 8
affected files pass: 19/19 (`npmtest-rerun.log`). `test:load` failed twice on the average tick (64.8 ms, then 50.4 ms
against the 40 ms bound). Both runs shared the machine with this lane's Unity build, then with three other lanes'
players and two editors. The test runs the classic `Game` (`server/sim/game.js`), which this lane does not change.
It needs a rerun on a quiet machine.

**move-scenarios** (default seeds, 4 maps; before = 9eb12bf5's server/sim via `--sim`; `polishmove_shots/move-*.txt`,
table in `move-compare.md`):

| scenario | t90 s | tAll s (misses) | stop-starts | overlap | slot crossings | path ratio |
|---|---|---|---|---|---|---|
| open | 54.8 → 41.9 | 59.3 → 44.3 | 215 → 47 | 212 → 207 | 62 → 11 | 1.05 → 1.03 |
| angled | 43.5 → 37.5 | 759 (3) → 41.5 (0) | 61 → 72 | 370 → 239 | 153 → 4 | 1.02 → 1.03 |
| court | 39.9 → 39.6 | 44.7 → 40.7 | 29 → 4 | 1191 → 505 | 30 → 4 | 1.17 → 1.34 |
| breach | 278 (1 miss) → 36.5 | 999 (4) → 758 (3) | 162 → 123 | 5372 → 5071 | 116 → 79 | 1.20 → 1.15 |
| assault (tIn90) | 38.8 → 37.7 | — | 1000 → 954 | 6349 → 5945 | 132 → 92 | 1.18 → 1.15 |
| river | 28.5 → 28.3 | 30.8 → 32.1 | 22 → 35 | 33 → 158 | 20 → 0 | 1.00 → 1.03 |
| rubble | 47.5 → 45.4 | 52.9 → 50.1 | 173 → 165 | 234 → 405 | 60 → 9 | 1.14 → 1.23 |
| gatefall (tIn90) | 999 (4 misses) → 25.0 (0) | — | 56 → 225 | 650 → 1124 | 16 → 25 | — |

Worse: river and rubble overlap (lanes put neighbours side by side through the narrow parts), court and rubble path
ratio (a lane beside the leader is a little longer than the leader's own line), and gatefall stop-starts and overlap,
because those units now move into the opened ring at all. With 16 runs (4 seeds x 4 maps) gatefall goes from
16/16 failing to 0/16, tIn90 25.6 s (`move-after-16runs.txt`, `move-before-gatefall-16runs.txt`). msTick is
lower or equal everywhere, but the machine load changed between runs, so it shows no measurable cost and no saving.

**Captures** (`polishmove_shots/`, picks in `picks/`): route plots before|after (item 1), trailer frames of the tangle
(before), the cheer's spectrogram (item 7), the field gun split at travel, level and raised lay (offline render of
the shipped model with the shipped split rule, item 8), and a mortar launch with and without `-perf-off gunlay`
(`fb-shots --scenario=arty --seed=7`). The arty staging hid the field gun in brush on seed 7, and on seed 3 the gun
was gone before its frames, so there is no in-game field-gun close-up. Items 3, 4, 5, 6 and 9 have no captures; they
are listed under each item's Verify.

## Release notes
### Interface
- Group order lines no longer cross in a tangle: units take the slots that keep their paths apart, march in lanes side by side instead of all funnelling onto one leader's line, and big selections draw thinner, cleaner route lines.
- Ordering a turret on a defence slot now marks the site the instant you click, instead of a moment later when the server's reply arrives.
- Following an aircraft or helicopter is now smooth: the camera keeps it centred without lagging behind or juddering, and frames the aircraft itself rather than the ground beneath it.

### Fixes
- Units ordered through a city gate as it falls now drive on into the city instead of stopping short at the wall, and orders re-plan through any wall or gate that opens on their way.
### Visuals
- Tanks and other vehicles now ride their suspension over rough ground, rocking and bouncing as they drive, and tank road wheels visibly turn as the tracks run.
- Towed field guns now lay their barrel onto the target before firing and the round leaves along it; mortar bombs leave the tube's muzzle along the tube instead of from the middle of the crew.

### Blight
- Mire creatures move with more life: they surge forward in lunges instead of gliding, some crawl low along the ground, and bodies in the dense tar dive under and burst back out of the surface.
### Gameplay
- Taking a site now sounds like a victory: the troops there raise a cheer as their flag goes up.
