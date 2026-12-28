# Lane aircombat: progress (2026-12-28b)

Branch `fb/aircombat` (from 14428e37). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

The user: "Improve the flight patterns and effectiveness of bombers to line up a bombing run. All AA should launch small
missiles that are fast, but easily avoided with flares or chaff and should do less damage and fire slower. Changes to
the models will also be needed. Also the helicopter model is way too skinny and small." Added mid-lane: "Improve the visuals of
AA rockets and heli and jet rockets so they are easier to track."

**Status:** items 1, 2, 3 and 4 done and committed. Verified by tests, a Unity build and captures (below).

## Item 1: bombing runs (done)

**What was there.** A bomber on a Strike or Attack flew a racetrack and dropped a few bombs when it passed close to the
aim point, on whatever heading the circuit happened to bring it in on. `actionGame.bombard` also dropped the bomb-share
argument, so each bomb did the full damage at radius 1.28. Lining up made no difference.

**What changed**
- **The run (server `actionFlight.bomberRuns`, `runHeading`).** The bomber picks a run heading. Against a group it uses
  the long axis of the hostile ground targets within 1.9 of the aim (a principal-axis fit; it counts only when clearly
  elongated, major > 2.2 x minor). Against a lone moving unit it uses that unit's road. Otherwise it uses the bearing it
  comes in on. Of the two ends of an axis it takes the one nearer its approach, and it shifts the aim along the line onto
  the cluster's middle. It flies a circuit that brings it onto that line 5.6 out (was 3.2) and holds the run height,
  level, until the stick is gone. It releases a stick of 10 bombs, 0.36 apart, each 0.78 in radius, timed so they walk
  across the aim. Each bomb leaves ahead of its mark by its forward throw over its fall (`releaseLead`) and lands on the
  bomber's own track. Then it pulls off and comes round. Between passes it re-reads the axis of a unit target, because a
  column turns.
- **Effectiveness.** Blast sums on a column of 7 vehicles 0.5 apart:

  | Run | Before | After |
  |---|---|---|
  | Along the column | 21 | 25 |
  | Across it | 17.8 | 10.5 |
  | One cell off the line | 11.7 | 2.7 |
  | A single point target | 4.26 | 4.16 |

  "Before" is the old stick with the bomb share applied, the way it was meant to work. A lined-up run is clearly the
  best. A bad line or a dodge (the column moving off the line) costs most of the damage, and that is the counterplay
  along with AA.
- **The wire (`actionAir.bombRunSlots`).** The air array's slots 2 and 5 carry the bomber's run:
  - slot 2 is -(1 + heading in mrad + 10000 while the bay is open);
  - slot 5 is the aim point.

  Other players see slot 2 only while the bay is open, and never the aim.
- **Client.**
  - The selected bomber's run is drawn on the ground (`Commander.AirWing.BombRunMark`): a dashed approach from where it
    lines up, a release bar with an arrowhead, the stick's footprint (a band a bomb's blast wide, a dot at each bomb) and
    a short egress.
  - Bomb-bay doors hang open under the bomber while it is on the run, and everyone can see them
    (`UnitRenderer.UpgradeKit.BasicAirKit`).
  - Bombs leave the bay as drawn, with no muzzle flash, and are drawn as dark finned bodies that fall nose-down
    (`EffectsRenderer` Flight.Bomb). Before, they were a glowing tracer.

## Item 2: AA missiles, flares and chaff (done)

**What changed**
- **Every AA weapon fires a small, fast guided missile and engages only aircraft (server `weapons.js`).** Before, these
  were flak hitscan or airburst shells.

  | Weapon | Used by | Seeker | Cooldown |
  |---|---|---|---|
  | `flak` | mobile air defense, perimeter AA turret | infrared | 1.8 s (was 1.2) |
  | `airburst` | AA Battery, headquarters AA umbrella | radar | 3 s (was 1.6) |
  | SAM Launcher kit | mech infantry | radar | 9 s (36 damage) |
  | MANPADS | anti-armour squads | infrared | unchanged |

  - City AA fires every 3 s (was 1.8).
  - AA damage to aircraft is x0.3 (was x1/3).
  - The mobile air defense no longer shoots at ground targets. It was weak there anyway (x0.35). The HUD weakness text
    says so.
- **Countermeasures for every crewed aircraft (new `server/sim/countermeasures.js`).** A basic dispenser:

  | Airframe | Salvos a sortie | Cooldown | Chance a salvo fools a missile |
  |---|---|---|---|
  | Helicopter | 4 | 4 s | 50% |
| Bomber | 3 | 4 s | 45% |
  | Fighter (Warthog) | 3 | 4 s | 45% |
  | Fighter jet | 3 | 4 s | 50% |

  - Landing at base rearms the dispenser.
  - Drones carry none.
  - A missile is answered when it is launched. If a salvo is ready the aircraft fires flares (against infrared) or chaff
    (against radar). A fooled missile flies onto the decoys behind the aircraft and bursts harmlessly.
  - The choice is deterministic: a hash of the tick and the two ids, no rng draw.
  - The jet's **Flares** upgrade gives 8 salvos, one every 2.5 s, fooling 85%.
  - Flares no longer cancel gun hits: all AA fires missiles now.
- **Counterplay.** One launcher is easily beaten by decoys. Several launchers firing together, or a long fight over a SAM
  belt, empty the dispenser, and then every missile hits. So massed AA still downs aircraft (tested: four mobile air
  defenses bring down a helicopter).
- **Client** (`EffectsRenderer.AAMissiles.cs`, `GameBootstrap.Air.PresentAAMissile`):
  - Each AA launch at an aircraft is a small missile from the tube: a launch pop and puff, a short boost along the tube,
    then pursuit of the aircraft as it is drawn.
  - The missile has a bright motor and a thin white smoke trail, laid by distance. The trail is sparser at medium
    quality and off at the lowest.
  - A fooled missile wobbles, veers off onto the decoys and pops pale. One that hits bursts with a small proximity flash,
    shrapnel and a dark puff.
  - Chaff is a new glittering foil cloud (`EffectsRenderer.Chaff`). Flares are the existing salvo.
  - At most 64 missiles are in flight at once, all from pooled particles, with no per-missile objects.
  - The old flak volleys are no longer used.
- **Models.**
  - The mobile air defense's twin guns are now two four-round launch boxes (`build_military.air_defense_guns`;
    AD_MUZZLE_Y .318, rest elevation 30 degrees).
  - The AA Battery heads (`Def_aa_head1..3`) and perimeter AA heads (`Def_pt_aa1..3`) carry missile tube packs (2x2, then
    two packs, then two of 3x2), with their mouths where the gun muzzles were.
  - Every aircraft shows a small basic dispenser at close zoom (`BasicAirKit`).

## Item 3: helicopter (done)

- **Model (`build_military.helicopter`, baked through `build_atlas_vehicles.py Helicopter`).**
  - The fuselage is about 1.6x wider and 1.35x deeper, slab-sided with chines.
  - Heavier nose turret and chin gun, deep sponsons, big engine nacelles, a thick mast fairing.
  - A tail boom twice as thick.
  - Stub wings of span 0.60 carrying a chunky rocket pod, a four-missile rack and wingtip dispensers.
  - A broad fin and tailplane with end plates, fat tyres.
  - A heavier rotor hub and broader blades (`rotor`).
  - The length is unchanged.
- **Scale.** It is drawn 1.55/0.88 = 1.76x larger: about 13 m long beside a tank, where before it was shorter than one.
- **Renderer offsets updated to the new model:** the rotor hub (0, .346, .08), the tail rotor, the weapon-rail mouths
  (`TryAirRail`), the body cam's nose sight, the Flares/ATGM kit positions and the basic dispenser.

## Item 4: rockets and missiles easy to track (done)

- New `EffectsRenderer.AAMissiles.TrackedExhaust`, used by the AA missiles and by every non-artillery rocket (helicopter
  rocket pods, drone and shoulder rockets, the jet's missiles: `EffectsRenderer.Combat` Rocket branch):
  - a white-hot exhaust core of at least 7 px (5 px for shoulder rockets), with an additive bloom;
  - a warm white trail of at least 3.5 px (missiles 4.5 px). It lasts about 1.3 s for rockets and 1.8 s for missiles,
    alpha .55/.6, and it fades and grows.
- The pixel floors use `PixelWorld(px)`, which converts screen pixels to world size at the view distance. Rocket and
  missile bodies are held to 3-5 px. Tactical missiles (`MissileTravel`: ATGMs and missile batteries) have floors on
  the body, the motor and the trail.
- Launch flashes are held to 8-10 px: `RailLaunch` and the AA pop. AA bursts are held to 9-22 px.
- Artillery keeps its thin grey thread and fuze glow. Rockets and missiles are a thicker, puffy warm-white line with a
  white-hot head, so the two read apart.
- Quality tiers: trail spacing is .9x / 1.4x / 2.4x of the width. On the lowest tier (Intensity < .3) the trail is short
  (life x.55) and sparse, but still drawn. Everything uses pooled particles and the instanced `missileBodies`.
- Not done: the jet's own missiles (`aam`) only fire at aircraft, and the capture scenario has no foe aircraft for it
  to fire at. They use the same code path, but I have no capture of them.

## Verification

- **Tests.**
  - Targeted suites pass: aircombat, flares, action-air, air, airwing, airctl, airhimars, aiair, defences,
    base-menu-rework, defence-slots, mire-air, readable-upgrade-sync, repair-drone-team, review-s, upgrade-picks,
    warthog-flight, buildfeel-defences-staging.
  - Full run: 1021 tests, 1020 pass, 0 fail, 1 skipped.
  - `npm run test:load`: the first run failed with an average tick of 59 ms (one worker had a 5.8 s stall). The 14428e37
    baseline passed at an average of 23-38 ms. A rerun of mine passed at 24.9-29.2 ms. This is machine noise; nothing in
    this lane touches the classic sim's hot path.
- **Counter matrix** (6 seeds, budget 1500). Cells are the row unit's win % (value kept %).

  | | heli vs AA | AA vs heli | bomber vs AA | AA vs bomber | jet vs AA | hog vs AA |
  |---|---|---|---|---|---|---|
  | before (14428e37) | 0 (0) | 100 (62) | 50 (10) | 50 (9) | 0 (0) | 0 (0) |
  | after, vehicle AA every 2.4 s | 67 (17) | 33 (16) | 75 (44) | 25 (8) | 0 (0) | 0 (5) |
  | after, vehicle AA every 1.8 s (shipped) | 17 (3) | 83 (23) | 67 (37) | 33 (7) | 0 (0) | 0 (0) |

  Every other cell (ground against ground, air against ground) is unchanged. The bomber result does not move with the
  AA fire rate (1.6, 1.8 and 2.4 s give the same result). It comes from the lined-up stick hitting the clustered AA.
- **Unity build:** `D:/Projects/se_scratch/fb/player_aircombat/`, 0 errors.
- **Captures** at 1920x1080 (`D:/Projects/se_scratch/shots/aircombat/`):
  - `after/aircombat_*`: the bomb run (plan, release, bay, fall, stick, after, close), flares, chaff, heli close and
    command, and rockets close and command;
  - `before_groups` and `after_groups`: the older aa, flares, helilaunch and jet groups;
  - `before_veh` and `after_veh`: `veh_air_helicopter_0/1` before and after.

## Files

- server: `weapons.js`, new `countermeasures.js`, `actionUnitUpgrades.js` (launchDecoy delegates; flares no longer
  decoy hits; SAM seekers), `actionFlight.js` (STICK, BOMB_MARKS, releaseLead, runHeading, bomberRuns), `actionAir.js`
  (bombRunSlots/airWire, rearm on landing, CITY_AA), `actionCombat.js` + `actionGame.js` (bombard bonus/size forwarded),
  `unitShape.js` (cmUsed), `baseMenuDefs.js` (Flares, SAM Launcher, perimeter AA texts), `constants.js` (AA Battery desc),
  new `devAirCombatScenario.js` ('fbaircombat').
- client: new `Runtime/Effects/EffectsRenderer.AAMissiles.cs` (+ .meta); `EffectsRenderer.Combat.cs`, `.Missiles.cs`, `.Rails.cs`, `.cs`;
  `App/GameBootstrap.cs` (launch/impact routing, bombs), `GameBootstrap.Air.cs`, `GameBootstrap.FeedbackShots.cs`
  (group 'aircombat'); `Session/Commander.AirWing.cs`; `Military/UnitRenderer.cs`, `.UpgradeKit.cs`, `.AirDefense.cs`,
  `.Flight.cs`, `.BodyCam.cs`; `Cities/CityRenderer.Defenses.cs` (AA launch jolt); `UI/Hud.CombatInfo.cs`;
  protocol: `Core/Protocol/Messages.cs`, `ProtocolDecoder.cs` (CombatEvent Chaff/Fooled/Sam, appended).
- art: `tools/blender/build_military.py`, `build_defenses.py`, `build_turrets.py`, `build_atlas_vehicles.py` (MK_HELI);
  regenerated models under `Runtime/Resources/Models` (Helicopter*, Rotor, AirDefense*, Def_aa_head1-3, Def_pt_aa1-3).
- tests: new `test/aircombat-2026-12-28.test.js`; `test/flares-2026-12-21.test.js`, `test/action-air.test.js` updated.
- tools: `tools/fb-shots.mjs --scenario=aircombat`.

## Merge notes

- Event fields: 'flare' events gain `ch` (chaff), `sp` (fooled) and `cm` (salvos left). The old `o: 'hit'` flare is gone.
  CombatEvent fields were appended at the end. These are JSON event keys, so the protocol version is not bumped.
- The air array's slots 2/5 are shared with airctl (radius x10 / unit). Bombers use negative codes there; airctl's
  positive meanings are untouched.
- Unit shape: `cmUsed` appended to UNIT_KEYS.
- Expected conflicts: `GameBootstrap.cs` launch/impact block, `GameBootstrap.FeedbackShots.cs` (RunOf / battleKey lists),
  `UnitRenderer.cs` AddAircraft (unitexit also touches UnitRenderer for vehicle tilt), `actionGame.js` stageScenario
  list, `tools/fb-shots.mjs` scenario list, `build_military.py` (if another lane rebuilds models).

## Release notes

### Gameplay
- Bombers now line up on their target: they turn onto a column's long axis (or a moving unit's road), fly a straight,
  level run and walk a stick of ten bombs along it. A lined-up run hits far harder; a run across or off the line mostly misses.
- All anti-aircraft weapons now launch small, fast guided missiles: the mobile air defense, AA Battery, perimeter and city
  AA, SAM Launcher and MANPADS. They fire slower, hit a little lighter and only engage aircraft.
- Every crewed aircraft carries flares and chaff: a few salvos a sortie, one every 4 s, each fooling about half the
  missiles it answers. Landing rearms them. Massed AA still exhausts them; drones carry none.
- The fighter jet's Flares upgrade now gives 8 salvos a sortie, one every 2.5 s, fooling 85% of missiles.

### Visuals
- AA missiles: a launch puff, a bright motor and a thin smoke trail as they chase the aircraft. Fooled missiles veer off
  onto the flares or a glittering chaff cloud and pop harmlessly.
- Bombers open their bay doors on the run; bombs fall as dark bodies, nose down, instead of glowing tracers.
- The helicopter is rebuilt with real bulk (wider, deeper fuselage, thick tail boom, long stub wings with a rocket pod and
  missile rack, big engines, fat tyres) and drawn larger, about 13 m long beside a tank.
- The mobile air defense carries two missile launch boxes instead of twin guns; AA Battery and perimeter AA turrets carry
  missile tube packs.

- Rockets and missiles are easier to track: a white-hot exhaust with a little bloom and a warm white smoke trail that hangs
  1-2 s, held to a minimum size on screen so they still show from the command view. Shell trails stay thin and grey.

### Interface
- A selected bomber shows its run on the ground: the approach line, a release bar where the first bomb leaves and the
  stick's footprint over the target.

### Fixes
- Bombers' bomb damage share was never applied (every bomb did full damage over a wide radius); bombs now use their stick's
  share and radius.
