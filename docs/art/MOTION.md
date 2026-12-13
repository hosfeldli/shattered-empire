# Motion log (motion agent)

- **Owner:** motion agent. **Started:** 2026-12-12.
- **Goal:** every unit moves believably, in the style of stylized realism (Iron Harvest, Company of Heroes 3). The user's verdict was that units look "shaky", vehicles and aircraft don't move realistically, and troops look attached to formations.
- **Captures:** `D:/Projects/se_scratch/shots/motion/` (`before_*` and `after_*` frame sequences from the offline stress scene).
- **Probe:** `unity/AgentScripts/MotionProbe.cs`, a `unity command script run` helper, not project source. Its entries are:
  - `MotionProbe.Start(civs, perCiv, buildings)`: starts the stress scene.
  - `MotionProbe.Follow(kind, zoom)`: makes the camera follow a moving unit of a renderer `Kind` (Tank, Infantry, Heli, Fighter, ...). It uses the `GameBootstrap.StressFocus` hook.
  - `MotionProbe.Record(frames, dir, every)`: records drawn positions every frame and saves PNGs. It reports these metrics:
    - **speed jitter:** mean |Δspeed| / speed per frame;
    - **yaw-rate jitter;**
    - **clock-rate error:** |ΔRenderTime/Δt − 1|;
    - **followed unit's speed:** the frame-by-frame series.
  - `MotionAB.Legacy(bool)`: switches `UnitStore.LegacyMotion`, which restores the old clock and linear blends, for A/B tests.
  - Helper scripts: `D:/Projects/se_scratch/motion_recompile.sh` and `motion_play.sh`.

## 1. Shaking: the cause and the fix

**Cause 1, the main one: a sawtooth playback clock.**
- `UnitStore.AdvanceClock` chased `newest snapshot time − 0.25 s` with a gain of 2.5/s.
- The newest stamp is a 5 Hz staircase, so the error swung by about ±0.1 s every 0.2 s.
- Playback therefore ran about 20–25% fast, then slow, five times a second. Every unit surged and checked in step with the snapshots.
- Measured on a tank cruising at a constant 0.75 u/s in the stress scene, legacy mode: drawn speed per frame was 0.57 to 0.88. Clock-rate error was 0.09–0.10.

**Cause 2: linear blends between snapshots.**
- Velocity and turn rate changed in a step at every snapshot seam.
- Corners were drawn as kinks.
- Hulls (`Facing`) ticked round in 0.2 s steps.

**Cause 3: no buffer to absorb late snapshots.**
- 0.25 s of delay is only 1.25 snapshot periods at 5 Hz. Any late snapshot ran playback into the newest frame, so the unit held and then jumped.

**Fix (`Core/Units/UnitStore.cs`, `Runtime/Military/UnitRenderer.Jobs.cs`):**
- **Clock:** a continuous server-clock estimate, `localClock + clockOffset`, where the offset is an EMA (0.08 per snapshot, about 2.5 s) of `stamp − localClock`.
  - Playback trails that estimate by `InterpDelay = 0.32 s`, with a gentle 1.2/s correction and a snap if it is more than 1.5 s off.
  - The rate is now even: clock-rate error is 0.001–0.003.
- **Ground position:** a cubic Hermite curve between the bracketing snapshots, using the server velocities as tangents (`UnitStore.Hermite`).
  - Tangents are capped at 1.25× the chord, so a stop, sidestep, nudge or teleport never overshoots.
  - It is used by both the managed `BasePosition` and the Burst `Pass1Job`, which share the same static function.
- **Heading:** a monotone cubic (Fritsch–Carlson clamp) through the neighbouring snapshots' yaws, which gives a continuous turn rate.
- **Result** (same scene, A/B in one session):

  | | Legacy | New |
  |---|---|---|
  | Speed jitter | 0.11–0.12 | 0.015–0.027 |
  | Followed tank's speed | 0.57–0.88 | 0.75–0.76 every frame |

  Infantry, aircraft and the Blight (`HordeRenderer` uses `store.Position`) all inherit this.

## 2. Infantry: loose squads (`UnitRenderer.Formation.cs`)

- **Shape:** `SquadSlot` replaces the stamped double file and the even double line.
  - **File:** each man has his own side offset, depth and gap.
  - **Firing line:** ragged intervals and depth.
  - **At ease** (still for more than 0.6–2.5 s and not fighting): an irregular knot.
  - **Wander:** every man drifts slowly about his place, on two sines with periods of his own. The drift is smaller in a firing line.
  - **Facing at ease:** men face their own ways.
- **Heading trail:** each squad keeps eight heading samples, one every 0.25 s.
  - A man behind the centre takes the squad's heading from `distance behind / squad speed` seconds ago, so the file bends round corners behind its lead instead of pivoting like a tray.
  - The trail is not used in a firing line.
- **Paths:** shared by the managed `AddSquad` and the Burst `SquadJob`, which use the same static functions. Cost is a few sines per man and nine floats per squad.
- **Unchanged and kept:**
  - per-man follow springs with their own stiffness and reaction lag (`FollowFigure`);
  - cover picking (`chooseCover`);
  - staggered posture reactions (`order`);
  - the trench, mortar crew and ring-reach clamps.

## 3. Vehicles (`UnitRenderer.Vehicles.cs`)

- **`HullAttitude`:** one attitude for every LOD.
  - The merged LOD beyond the detail distance used to be drawn flat and level. It now tilts with the ground under its footprint, the same as the close-up model.
  - Weight transfer from the smoothed acceleration: squat when pulling away (about 3°), a harder nose dive when braking (up to about 4°), and a lean out of turns (up to about 4.5°).
  - Recoil kick as before.
  - A new **heave** spring: the body rides bumps, between −10 cm and +20 cm off the ground. The wheels' existing per-wheel response keeps them on the ground.
  - Integrated once per slot per frame. A vehicle that has not been drawn for a while starts settled.
- **Tracked pivot:** the tracks and road wheels on each side run at ±(turn rate × half the track base), so a tank turning on the spot runs its tracks against each other.
- **Sources:** speed and turn rate now come from the smooth interpolation, so these springs no longer pick up 5 Hz noise.
- **Server request** (REQUESTS.md, to:server): wheeled vehicles should steer in arcs by capping yaw rate by speed and keeping a creeping floor in hard corners. Today they slow to 0.08 and spin on the spot like a tank. This is server movement code, which the server agent is optimising.

## 4. Aircraft

- **Scale:** aircraft were about 1.3–1.4× true size beside the ground units; a fighter spanned two tank lengths. The draw scale is now trimmed by kind (fighter 0.74, bomber 0.8, helicopter 0.88), applied through `s`, so the kit and rotors follow.
- **Turns:** `FlySnapshot`'s heading turns with an eased turn rate of its own (`flTurn`) instead of a fixed-rate approach, so roll-in and roll-out take time. The bomber rolls slowest. The bank is the coordinated-turn angle for that rate and speed.
- **Already in place, kept:**
  - Hermite track following with dead reckoning;
  - helicopter nose-down when accelerating and flare when braking;
  - jet pitch with climb and dive;
  - hover bob.
- **Check against the real server:** dive and pull-out and takeoff and landing come from server altitude (`actionFlight.js`). The stress scene's aircraft orbit at a fixed 1.4, so judge these against a real match.

## Still off / next

- **Stress-scene limits:** the stress scene's synthetic server has no acceleration, turn limits or collision. Units change direction instantly and vehicles overlap, so vehicle weight and turning arcs need a real-server capture. The showcase harness, `docs/agents/SHOWCASE.md`, does not exist yet.
- **Merged tank LOD turret:** the turret is baked into the merged mesh, so beyond the detail distance it cannot slew independently of the hull.
- **Wheeled steering:** waiting on the server request above.
- **Infantry obstacle flow:** men still only slide out of building footprints (`FigureBlocked`). There is no per-man avoidance of trees or vehicles, and men walk through other squads.
- **Squad stops and starts:** there is no explicit stagger. The rear men trail by spring lag only.
- **Engagement spread:** when a squad engages, it switches to the firing line through `spread`. There is no extra fan-out toward cover when in contact beyond the existing cover dash.
- **Bank on the operational-zoom aircraft stand-ins:** not verified up close.

## Round 2 (2026-12-12, lead's follow-ups)

- **Console errors:**
  - **Compute buffer SRV/UAV E_INVALIDARG (fixed).** The GPU-cull args buffer was created as `IndirectArguments | Raw`, and on this D3D that combination fails to create its views. I reproduced it in isolation: the same 2 errors per buffer. Without views, culled lists could draw with unwritten args. `InstanceBatch` now creates it as `IndirectArguments` only, and `SECull.compute` writes it through `RWBuffer<uint>` (typed, with `InterlockedAdd` on `[list*5+1]`). With the showcase plus GPU culling the console went from 12 errors to 0.
  - **`ArgumentNullException: mesh` from `CityRenderer.Draw`:** I couldn't reproduce it this round. `InstanceBatch.Draw` now returns early when its mesh (or override) is null, so a batch whose model failed to load draws nothing instead of throwing every frame. The likely sources are the activity batches (`satelliteDish` / `MilitaryMeshes.Rotor`) or a turret head type with a missing model.
- **Wheeled arc steering (server, `actionOrders.unitMotion`):** for `def.move === 'wheeled'`:
  - `turnRate = min(1.65, .35 + speed/.22)`;
  - `corner` floored at .25;
  - the step's heading factor floored at .3 instead of .08.

  Wheeled vehicles now roll through a turn instead of spinning on the spot. Tracked units and infantry are unchanged. There is no new unit field, and the change is deterministic. Full suite: 615/616. The one failure, `stuck-recovery` "a unit with no way forward gives up…", fails identically with the change reverted, so it is not caused by this; I reported it to the server agent in REQUESTS.md.
- **Infantry, round 2 (managed `AddSquad` and Burst `SquadJob` alike):**
  - **Local avoidance:** a spatial hash of every ground unit's drawn point, rebuilt once a frame (`BuildAvoidance`, 0.5-unit cells, 4,096 buckets). Each squad gathers up to 8 obstacle discs once: vehicle hulls 0.08–0.15, other squads' cores 0.075. Each man is pushed round the side he is on.
  - **Staggered starts and stops:** the per-man follow spring ranges 3.2–7.8 (was 4.5–7.5), and the velocity lag is 0.04–0.20 s (was 0.05–0.14). The file now stretches and closes up man by man.
- **Showcase:** `Showcase.Start(11, "mixed", 8093)` starts its own server with the current code. The shared server on :8091 was started at 19:00, before this change, so it runs old code; I wasn't permitted to stop it. Captures are `after_battle_*` and `after_close_*` (6 frames, 0.15 s apart).

### Handoff: what is still open
1. **Trees are not in the avoidance hash.** Tree positions only exist inside the terrain chunk jobs (`TerrainRenderer`). The fix is a per-chunk tree point list exposed for queries.
2. **Spread in contact:** still only the existing firing line plus the cover dash. The team ring (`RingReach`) caps how far men can fan out.
3. **Vehicle and aircraft tuning against the showcase:** this needs per-unit follow in the showcase. `Showcase.Camera` follows the contact line, not one unit. Things to check:
   - weight transfer amplitudes (`UnitRenderer.Vehicles.cs`);
   - wheeled arcs (on a server running the new code);
   - helicopter flare and jet dives (from server altitude; `actionFlight.js`);
   - bank rates (`FlySnapshot`).

   A `Showcase.Follow(unitKind)`, or reusing `GameBootstrap.StressFocus` for the showcase, would make that possible.
4. **Merged-LOD tank turret:** it is baked into the merged mesh, so it cannot slew at mid zoom.

## Round 3 (2026-12-12, second motion agent)

Captures: `D:/Projects/se_scratch/shots/motion/` — before: `before_tank_*`, `before_car_turn_*` (+ `sheet_before_car_turn.png`),
`before_heli_*`, `before_fighter_*` (+ sheet); after: `after_tank_*` (+ sheet), `after_tank_lod_*` (+ `crop_tank_lod.png`, the
split-turret LOD at mid zoom), `after_inf_trees_*`, `after_inf_contact_*`. Time series (`Showcase.Log`): `tank_a.txt`,
`car_hf.txt`, `car_turn.txt`, `heli_run.txt`, `heli_after.txt`, `fighter_run.txt`, `tank_after.txt`; per-snapshot server data:
`snapprobe.txt` (`unity/AgentScripts/SnapProbe.cs`).

- **Per-unit follow (`GameBootstrap.Showcase.cs`, `UnitRenderer.Probe.cs`):** `Showcase.Follow/FollowInfo/Log/Drive/Census`
  (docs/agents/SHOWCASE.md). The follow point leads the unit by its smoothed velocity × 0.25 s, cancelling RtsCamera's
  first-order glide (4/s) so a cruising unit stays mid-frame; an aircraft is framed by the ground point behind it on the
  line of sight (`alt / tan(pitch)`). `GameBootstrap.StressFocus` was not reused: it only serves the offline stress scene.
- **Turret traverse (`UnitRenderer.Vehicles.cs TurretSlew`, called from PassTwo):** a second-order system — angular velocity
  ramps at the motor's acceleration, is capped at the traverse rate and limited by the stopping distance, so it settles
  without overshoot. Tank .75 rad/s (43°/s) at 2.2 rad/s², SP gun .4 / 1.1, IFV 1.15 / 4, AA 1.4 / 5, gun truck 2.2 / 9.
  A turret not updated for > .5 s (culled) catches up by what it would have traversed. Logged: slew -6, -19, -31, -43°/s,
  then -32, -19, 0 as it lands (it used to start and stop at full rate; IFVs swung 14° between frames .15 s apart).
- **Far turrets (item 4): not acceptable as baked, so split.** At battle zoom every vehicle more than camDist+3 from the
  focus, and every vehicle at operational zoom, is the merged LOD; a tank firing sideways with its gun baked forward read
  wrong at both. `tools/blender/se_lod.py split_turret` now also writes `<Name>Base_lodN` (hull, tracks, road wheels, in the
  hull's proportioned space) and `<Name>Top_lodN` (turret and gun in true proportions about the hull origin) for Tank,
  Autonomous, Howitzer and Ifv, and `TankTrim/AutoTrim{Base,Top}_lodN` (24 models, 12-1,620 tris; the existing `_lodN`
  are unchanged). `UnitRenderer.MergedLods.cs MergedVehicle` draws base + top (top on `rot * RotateY(yaw - turret)`, as the
  detailed turret) when all parts exist, else the merged mesh. +1 instance per tracked hull (+2 for tanks with trim),
  through the same Burst emitter and GPU LOD. Atlas: each part checks `ModelLibrary.UsesAtlas` itself.
- **Aircraft speed noise (`UnitRenderer.cs Pass1Slot`):** an aircraft on server motion had its `speed` measured as the
  difference between where it was drawn (FlySnapshot's dead-reckoned track) and the raw interpolated point — noise of 1-3 u/s
  at a steady 2 u/s, feeding hover bob and fallback pitch. Server data is clean (`snapprobe.txt`: chord speed = reported
  speed within 2%). That pass now skips aircraft with server motion; FlySnapshot sets their speed. After: 2.02-2.06 steady.
- **Helicopter attitude (`UnitRenderer.Flight.cs`):** cruise nose-down `v*.065` (max .19), acceleration term .09, clamp
  -.26..+.36: ~8° nose-down at 2 u/s, -1° flare when it slows, 12° when it accelerates (`heli_after.txt`). Bank max .32 → .42.
- **Jet attitude:** nose-up limited by airspeed (`-.42 * clamp01(.25 + v/2)`), so a jet the server lifts while still rolling
  no longer stands on its tail. Dive and pull-out come from server altitude (fighter cruise 1.25, run altitude .52); this
  window's fighter only loitered (`fighter_run.txt`): 3.8 u/s, up to 140°/s of turn, bank 57°, S-turns — a server matter.
- **Vehicle weight:** acceleration filter 7/s → 4/s (the server's speed wobbles: a car's nose rocked ±6° every second);
  transfer wheeled .055 / .08 (brake), tracked .04 / .06, clamp -.065..+.05; lean .16 / .1, clamp .07.
- **Infantry, trees (item 3):** `TerrainRenderer.TreeVersion` + `TreePoints(x, z, r, dst)` (claimed, read-only) return the
  built chunks' trunks (base-image map x, z, radius .03 × crown width) by scanning their tree batches. `UnitRenderer`
  re-reads them only when the terrain rebuilt trees or the focus moved > 3 units (radius clamp(camDist × .9, 5, 16), cap
  3,072, none at strategic zoom) and puts them into the avoidance hash before the units (so squads and vehicles come first
  in each bucket). `MaxObstacles` 8 → 12. The avoidance arrays are `slots + TreeCap` long; tree entries sit at the end.
  Cost: one scan of the nearby chunks' tree data on refresh, ~50-3,000 inserts a frame. `GameBootstrap.cs` sets
  `units.Trees = terrain`. Seen working (53 trunks round the focus in the showcase; men stand round poplar trunks).
- **Infantry, spread under fire:** `SquadReach(ringReach, spread, cover)` (`UnitRenderer.Formation.cs`, used by AddSquad and
  the Burst SquadJob): a full squad's reach opens from the ring's .244 toward .40 with `max(spread × .55, cover)` (both
  eased, so the clamp never jumps); SquadSlot gets that reach (firing-line gap cap .087 → .11, depth scaled by reach), the
  cover dash is .085 (was .065). One-man units keep their reach. Men in contact may now stand past the selection ring.
- **`CityRenderer.Draw` null mesh (item 5): found.** `CityRenderer.Animate` builds `activityDishes` on the static
  `satelliteDish`, which only `CreateCell` initialises; Animate runs from the first frame, before any structure has made a
  cell, so the dish batch was built on a null mesh for good and threw `ArgumentNullException: mesh` once a dish came into
  view. `CityRenderer.Activity.cs` now builds the dish mesh itself first. The InstanceBatch guard stays as a backstop.

### Server-side findings (REQUESTS.md, to:server and to:combat)
The client draws the server track exactly, so these are now the main movement-realism gaps:
1. Vehicles weave among allies (binary `avoidSide` swerve: yaw rate ±90°/s every .5 s).
2. Tracked hulls stop and pivot at 70°/s at every corner; wheeled vehicles turn on the spot at 20°/s from rest.
3. Waypoint kinks (steering at `path[0]`; pure pursuit suggested).
4. Fighters loiter in tight S-turns (140°/s); jets climb before they have airspeed; landing is a drop.

### Handoff: still open
1. The server items above; re-capture with `Showcase.Follow("armored_car"); Showcase.Drive("3,0;3,3"); Showcase.Log(...)`
   once they land, and retune `HullAttitude` (lean / transfer) against the smoother tracks.
2. Jet attack runs were not captured (no gun run in the logging windows); follow a fighter in a longer fight and check dive
   pitch (~12° nose-down at run descent) and pull-out.
3. Tree avoidance only knows built chunks (near the camera, which is where men are drawn); dense-forest interiors are
   impassable to infantry anyway.
4. Selected squads in contact can stand past their ring (by design now); if the ui agent wants, the ring could follow
   `SquadReach` for squads in contact.
5. Art: if the merged vehicle LODs are re-exported with the atlas, the split parts (`se_lod.py split_turret`) should be too.

## Air movement (2026-12-12, air-movement agent): the server flight model

The client draws the server's flight path as sent, so this pass rewrote the flight model in `server/sim/actionFlight.js`
(racetrack geometry in `actionAir.js`). It is deterministic and allocation-light, with no new wire fields. The bank
relation is documented in docs/performance/PROTOCOL.md §6.

**Fixed wing (Warthog `fighter`, bomber):**
- **Banked turns:** the turn rate is `AIR_G·tan(bank)/airspeed` (AIR_G 4). The bank is limited to 55° for the Warthog and
  46° for the bomber, and the wing has less lift below the corner speed (0.75 × top speed). The turn rate builds up at
  the roll rate (1.5 / 0.9 rad/s²). The heading controller is time-optimal (`approachRate`), so it rolls out early and
  never overshoots.
- **Energy:** `dv = -2.5·climbRate/v`. A dive gains speed and a climb-out bleeds it. The throttle pulls back toward the
  wanted speed only slowly (gain 0.8, ±0.45 / 0.3 × top speed per second).
- **Climb and descent:** limited by the flight-path angle (climb 17°, also by 60% of spare thrust; dive 23°). The climb
  rate changes at a pitch rate, so the nose comes up and over.
- **Takeoff:** a ground roll at altitude 0.045 with nose-wheel steering (0.5 rad/s) to the rotation speed (0.5 × top
  speed, about 1.1 s and 1 unit), then a wings-level climb-out (turns at 40% below altitude 0.35).
- **Landing:** on 'return' finals the aircraft follows a glide slope (gradient 0.17) toward the spot, with sink fed
  forward from the closing speed. Speed brakes slow it to approach speed (0.6 × top speed), it flares below altitude 0.2,
  and the landing spot only counts as reached when it is low (passing over high is a go-around). Once `grounded`, it makes
  a braking roll (0.65 × top speed per second) instead of stopping dead in the air.
- **Station:** the jet flies the station racetrack itself by guidance (`stationOval` / `ovalHeading`): a vector field
  tangent to the oval, with the arc curvature fed forward and read a roll-time ahead. The waypoints are kept only for the
  route preview. The oval's turns are the loiter radius (3.0 for the Warthog, 3.8 for the bomber) at 0.85 × top speed.
  Other paths are flown by: the turn onto the next leg starts r·tan(Δ/2) early.
- **Attack loop:** run in (the dive waits until it is lined up), dive along a line onto the run altitude at the gun
  window, burst, pull-out once the burst ends, extend 4.5 (climbing), then a hard banked turn back (alternating sides)
  until the nose is on the target. The new attack line is laid from where it rolls out. Passes come about every 5.9 s
  (6 s before), and the bomber's every ~7.5 s.

**Helicopters and drones:** along-track acceleration (0.7 × top speed per second) and braking (0.75) are separate from
sideways acceleration (0.55, a ~25° bank). The craft slows for hard turns, flies its circuit points by, and from a hover
turns its nose before it gets going. The yaw rate builds up (2.4 rad/s², max 1.3). It lifts off vertically to 0.25
before moving off, and on landing it comes to a hover, then lets down at 0.45 u/s, easing to 0.22 near the ground.

**Unit fields:** `airspeed`, `turnRate`, `vy`, `run` and `anchor` were added to `UNIT_KEYS` (the first two, `run` and
`anchor` were already in use but missing from the list). Rotary craft reuse `turnRate` for their yaw rate.

**Client (UnitRenderer.cs, three lines):** the bank is `atan(rate·v/4)` (it was `·0.8`, which pinned every jet turn at the
57° clamp), and the clamps are fighter 0.96, bomber 0.8 and heli 0.45.

**Measured.** Headless traces are in `D:/Projects/se_scratch/shots/air/{before,after}_*.txt`, from
`se_scratch/air_trace.mjs`. Showcase follow logs and frames come from the seed 11 `showcase`, with the before code on
:8098 and the after code on :8097. The files are `{before,after}_fighter|helicopter.txt/_N.png`, `sheet_*.png`,
`after_fighter_long.txt` and `after_fighter_close_*`.

| | Before | After |
|---|---|---|
| Warthog loiter turn | 150°/s; 7 reversals in 30 s | 64°/s arcs on straight-legged racetracks (42° bank) |
| Takeoff | climbs from the first tick at 0.27 u/s | 1.1 s roll, lift-off at 1.9 u/s, 14° climb |
| Landing | stops dead at altitude 0.8, drops at 0.75 u/s | slope from 7 units out, touchdown ~2.4 u/s, 1 unit braking roll |
| Showcase Warthog | yaw up to 124°/s, bank pinned at the limit in 63/141 frames | up to 103°/s, 0/141 at the limit |
| Showcase helicopter | yaw up to 121°/s, drawn turn 185°/s, 4 reversals | 76°/s, 104°/s, 0 reversals |
| Helicopter from hover | flies sideways while the nose swings at 92°/s | nose comes round, then it accelerates |

**Still open:**
- The client's jet pitch in a dive reads ~7° while the server's dive is ~20°. `FlightAttitude` damps it, so it could follow
  `atan(climb/v)` more closely.
- Landings have no runway direction. A jet lands on whatever heading it arrives on, at a spot beside the airfield.
- The art agent's aircraft perspective scaling landed between the before and after captures, so sizes differ between them.

## Prone motion, blast reactions, lying on slopes (prone-fix agent, 2026-12-13)
User reports: prone men "sliding around at full speed"; "whenever an explosion goes off everyone just lays down"; prone men
clip under the ground and stick straight out on hills. Test: `test/prone-motion-2026-12-13.test.js` (4 tests).
- **Sliding, server cause:** a posture's hold (PRONE 1.5 s, 2.5 s after a dive) blocked STAND/RUSH when a move order came,
  so squads lay PRONE at full pace (`paceMul` undefined); postures set between two thinks did the same; braking scaled with
  the new crawl pace, so a squad dropping flat slid on for 1-3 s. Fix (`infantryBehaviour.js`): a moving, unpinned prone or
  diving squad rises (RUSH, pace .2 for one think, then normal); pinned forces PRONE and crawl (.35 -> .25). `unitMotion`
  caps posture 2 at crawl and 5 at .1 every tick and clamps the speed at once.
- **Sliding, client cause:** posture 2 + moving always drew `crawl`, at any speed, on a cadence of 1.6x the walk lock (.035
  map units a cycle; the clip covers .0196), and `dash` ran on a fixed 1.45 cycles/s whatever the speed. Fix
  (`UnitRenderer.Posture.cs PostureReaction`, shared by AddSquad and the Burst SquadJob): a prone squad drawn faster than
  `CrawlMaxSpeed` .28 u/s is drawn up and dashing (from_prone plays on the stance change); the crawl is locked at
  `CrawlLock` (.056/.0196) and a moving dash at `DashLock` (.056/.0945) to the ground each man covers.
- **Everyone lying down:** the server dove every squad within blast radius + .57 (1.5 map units for artillery), then held
  PRONE 2.5 s; one shell also made halted squads "shelled" prone. Now only a squad whose centre is within radius x .45 + .12
  dives; after a dive a halted squad is PRONE only if suppressed (else COVER); shelled-prone needs 2 blasts in 8 s
  (docs/balance/LOG.md). On the client a dive is per man, staggered by his reaction trait: ~40% dive, ~35% duck to a knee
  (a crouching run on the move), the rest tuck (cower) or flinch and carry on.
- **Lying on slopes:** `LieOnGround` / `LieDead` tilt a lying man (prone, crawl, dive, to/from_prone blended, casualties as
  they fall) onto the ground plane under his body (7 samples, tilt capped at .62 rad), at the plane's height, lifted where
  the ground under his head or feet bulges above it. Close-zoom rigged men only; far simple figures never lie down.
- **A/B:** `UnitRenderer.LegacyPosture = true` restores the old managed mapping and clocks; a pre-fix server copy is in
  `D:/Projects/se_scratch/prone_before/` (run with PORT=8109). `FollowInfo()` on infantry now prints posture, suppression
  and how many men lie, crawl, dash and dive.
- **Captures (2026-12-13, current server, shots/prone/):** after_pinned_* (+ sheet, sheetcrop, zoom; log after_pinned.txt):
  a pinned squad lying along a mound (tilted with the slope), then rising and dashing at .38 u/s with no lying men; the
  log shows posture 2 only at v 0-.14 and posture 3 as soon as it moves. after_move_* / after_move.txt: posture 2 only at
  v 0 through a halt under fire. before_barrage_* (pre-fix server copy, LegacyPosture): no shell landed in the window.
  Not yet captured: a barrage before/after, a hillside crawl, casualties on a slope, and a LegacyPosture A/B of the same
  moment. The pre-fix server copy proved unreliable (squads would not move), so the before side has to come from
  LegacyPosture on the current server.
- **Open:** the run clip is locked at .056 a cycle but the baked run covers ~.097, so feet still slip at a run (art).
