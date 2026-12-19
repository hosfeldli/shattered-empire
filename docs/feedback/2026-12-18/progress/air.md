# Air lane progress (feedback pass 2026-12-18)

Branch `fb/air`. Items in order: R14, R33, R34, R35, R50, R18, R32 + R38.

## R14: air orders (Strike / Attack / Patrol) and click-your-base to land — done

**Server** (`server/sim/actionAir.js`, `actionFlight.js`, `actionGame.js`, `unitShape.js`)
- The command is the existing `{c:'airMission', units, mission, ...}` (actionGame), extended:
  - `mission:'return', base?` lands at that own airfield / HQ / drone lab when it can take the aircraft, else the nearest
    (`returnToBase(game, u, resume, baseId)`).
  - `mission:'strike', point` = one pass, then home. Warthog: one gun run (`airOrder.once`), helicopter: one rocket
    salvo on arrival (unchanged), bomber: one rolling bomb run (R34), one-way drone: dives in (unchanged).
  - `mission:'attack', target? | point` (new, `airAttack`): engage one hostile ground target (the id, else the nearest
    visible within 1.6 of the point) until it dies; jets land to rearm when their passes run out and come back to it.
    Air targets are refused (no aircraft carries air-to-air weapons).
  - `mission:'patrol', point, radius` (new, `areaPatrol`): hold the circle (radius 1.5–8), engage hostile ground forces
    that enter it, drop any that leave it. Without `radius` it is the old one-point station patrol. `{c:'patrol', points}`
    (waypoint routes) is unchanged.
- Target picking for Attack and area Patrol: `missionScan` in `actionAir.airStep`, every 5th tick per aircraft (one
  `targets.query`, a module-level reused array; no per-tick allocation). The Warthog's own `acquireGround` now searches
  the patrol circle (`order.radius`).
- Passes before rearming: `AIR_RUNS = { fighter: 6, bomber: 3 }`, counted in the new unit field `airRuns`
  (UNIT_KEYS, appended at the end; merge note: other lanes append there too). Landing with passes used forces at least
  `AIR.rearm` = 6 s of service (by lowering the tank, which shares the service bar). Helicopters/drones: fuel only.
- `AIR_MISSIONS` gained `'attack'` at the END (index 9; the snapshot mission code, no client mapping by index).
- Fixed an old bug: a `gun_run` order turned into a patrol on its first tick (the "nothing in the area" test ran on
  ticks that had not searched). It now waits for a searching tick and for the jet to be over the area.

**Client** (`Session/Commander.Air.cs`, `Commander.Action.cs`, `UI/Hud.Air.cs`, `Hud.Selection.cs`, `FieldGuide.cs`, `InputFacade.cs` label)
- Selection strip (own aircraft in the selection): Strike, Attack, Patrol, Return to base buttons (Hud.Air.cs
  `AirOrderButtons`, hooked with one line in `UnitCommandStrip`); the armed one is lit. Unit abilities `strike`,
  `patrol`, `gun_run` no longer get their own duplicate ability buttons in the action RTS.
- Strike / Attack arm the generic target mode (`Mode.Target` with `{c:'airMission', mission}`), click on the map.
- Patrol (button or the patrol key P): drag a circle (centre at press, radius at release, live dotted ring), click for a
  default 3-radius area, Shift-click for the old waypoint route.
- Right-click an own airfield / HQ / drone lab with aircraft selected: they land there (`AirHomeOrder`); ground units in
  a mixed selection get the ordinary order.

**For the ai lane (R55/H4): what to call** — all through `game.command(civ.id, cmd)`:
- Patrol an area (fighters over its front, CAS cover): `{c:'airMission', mission:'patrol', units:[ids], point:{x,z}, radius:4}`
- Attack one target until dead (helis/Warthogs on armour, bombers on a defense): `{c:'airMission', mission:'attack', units:[ids], target:<unit or building id>}`
  (or `point:{x,z}` to take the nearest visible enemy within 1.6). Errors `no_target` / `cannot_engage`.
- One strike then home (bombers on static defenses/bases): `{c:'airMission', mission:'strike', units:[ids], point:{x,z}}`
- Recall / retreat to rearm: `{c:'airMission', mission:'return', units:[ids], base?:<own airfield id>}`
- Useful reads: `u.airOrder?.kind` ('patrol' | 'attack' | 'strike' | 'gun_run' | 'return' | 'orbit' | 'route'),
  `u.grounded`, `u.fuel`, `u.airRuns` vs `AIR_RUNS[type]` (exported from actionAir.js). Aircraft refuel/rearm and resume
  Attack/Patrol on their own, so the AI does not need to re-issue after a rearm. The existing `ability` path
  (`strike` / `gun_run`) still works.

**Verify:** select a Warthog, Strike a point → one gun run then it lands. Attack a tank → passes until dead, lands after
6 passes and comes back. Patrol: drag a circle over enemies → it engages them, and lets one that drives out go.
Right-click own airfield with mixed selection → aircraft land there, tanks move. FieldGuide "Aircraft and patrols".

## R33: higher cruise, dip only to attack — done
- `actionFlight.js FLIGHT`: Warthog cruise 1.25 → 2.1 (run altitude .52 unchanged, steeper dive `diveSlope` .5 from a
  longer run-in `runIn` 4.2); bomber cruise 2.6 → 3.4, run altitude 2.25 → 2.6. Helicopters cruise 1.25 (was .75),
  drones 1.5 (was 1.05), and drop to .8 / 1.0 only while engaging (`rotary`, `u.target` and fired within 2.5 s).
- AA: server AA range is horizontal (no altitude ceiling) and flak bursts at the target's altitude (`flakBurst`), so
  AA still reaches; the client draws AA tracers to the target's altitude. Nothing else needed server-side.
- Client fallback heights in `UnitRenderer.AddAircraft` match (only used without a server altitude).
- **Verify:** jets visibly high on station, diving for gun runs; helicopters drop when firing. Check the camera at
  max zoom-in still frames bombers at 3.4 and that clicking aircraft at that height still selects them.

## R34: bomber rolling runs in one direction, rearm after 3, long arc — done
- The real bomber code is `actionFlight.js` (the plan named `airOperations.js`, which is the legacy hex ruleset's air
  system, not used by the action RTS). New `bomberRuns`: on commit the run heading is fixed (kept on the order as
  `o.h`, so it survives rearming); each run drops a stick of 5 bombs walking along the line (`BOMB_MARKS` −.8…+.8,
  each `BOMB_SHARE` .42 of a full bombard blast); between runs it flies a wide racetrack whose run leg passes through
  the aim point on the same heading (`bombOval`, turn radius `bombTurn` ≈ 1.5× its tightest turn, ≥ 6), so it comes
  back round on the same line. After 3 runs (`AIR_RUNS.bomber`) it lands to rearm and returns to the order. Strike =
  one run then home.
- **Verify:** order a bomber to Attack a building: 3 runs on the same line, bombs walk across it, long loop between
  runs, then home, rearm (~6 s+), and back. Strike: one run, home.

## R35: Warthog fire must not change direction — done
- Server: once on its attack line (`run.phase === 'run'`) the aim point and heading are locked: a moving target no
  longer drags the line (it was updated every tick), and a newly acquired target does not restart the run until the
  pass is over. The burst impact line was already fixed.
- Client (`GameBootstrap.GunRun.cs`): the tracer stream is drawn in the run line's vertical plane (the drawn nose's
  sideways offset is removed), so it never sweeps sideways; impact jitter reduced.
- **Verify:** Warthog Attack on a moving tank: the tracers walk one straight line; the next pass re-aims.

## R50: flares actually fire — done
- The server already decoyed the first anti-aircraft hit in a while for aircraft with the Flares upgrade (helicopter,
  bomber; `actionUnitUpgrades.incoming`, cooldown 18/14/10 s and 20/16/12 s by level, i.e. the decoy rate comes from the
  tier) and emitted a `flare` event, but the client had no handler, so nothing was drawn. No server change.
- Client: `GameBootstrap.cs` routes `flare` to `PresentFlares` (GameBootstrap.Air.cs), which fires
  `EffectsRenderer.Flares` (EffectsRenderer.Air.cs) at the drawn aircraft: eight white-hot decoys thrown back and to both
  sides, arcing down, each with a self-drawing smoke trail (puffs born in sequence via `emitDelay`), plus a soft pop.
- Merge note: if the R49 upgrade lane rewrites `incoming()`, keep the `emit(game, {k:flare, ...})` when a decoy fires.
- **Verify:** a helicopter with Flares I under AA: a flare salvo bursts out at its first hit, then again after the cooldown.

## R18: strategic missiles coming out of the ground — done
Two causes found:
1. A launch from a silo the viewer could not see arrived without its origin (fog projection in `combat.eventsFor`),
   and the client's fallback point is `(focus.x, -100, focus.z)`: the missile rose from 100 units under the camera.
   Server: `launchStrategic` marks the event `gl: 1` and `eventsFor` sends such events whole to every viewer (every
   player is already notified of the launch and its site). Small edits in `actionCombat.js` and `combat.js`.
2. The flight started at the building centre on the terrain sample, but the shaft is off-centre (local −.10, −.17) on
   the building datum, so the missile emerged through the concrete collar. New `CityRenderer.TrySiloShaftTop`; the
   launch (GameBootstrap.cs `launch` case) starts from the shaft top, or from .45 above the ground at the launch point
   when the silo is unknown.
- Plus `EffectsRenderer.ClampStrategic` (called from the flight loop in EffectsRenderer.Combat.cs): after the boost, the
  missile is kept ≥ ~2 above the terrain under it along the arc (eased in over the boost, out over the last quarter so
  it still lands on the aim point). The boost (vertical) and pitch-over arc were already in `FlightPosition`.
- **Verify:** launch from your own silo (doors open, the missile rises out of the shaft); have an AI launch from a silo
  you cannot see: the missile appears in the sky over its site and arcs over, never under the terrain; a target behind
  mountains: the arc clears them.

## R32 + R38: AA visuals and a recognisable AA vehicle — done (R39 rocket truck not in this lane)
**R32 visuals** (client only)
- New `EffectsRenderer.AAStream` (EffectsRenderer.Air.cs): an AA volley is a twin tracer stream (barrels alternating,
  heavy tracers, short muzzle flashes, a little gun smoke), rounds born in sequence over .4–.5 s via `emitDelay`,
  scattered around the aim, climbing to the aircraft **as drawn** (`GameBootstrap.AirAim` uses `TryGetAirPose`, so the
  stream meets the plane and not the server track). The server's `flak` event still bursts the shells at altitude.
- Hooked in `GameBootstrap.cs`: the `fire` case for the mobile air defense (and aa_battery hitscan) at air targets, and
  the `launch` case for the AA battery's `airburst` projectile at air targets (`PresentAAVolley`, GameBootstrap.Air.cs).
  ~3 pooled particles per round; no allocations.
- `WeaponMuzzle` (GameBootstrap.Presentation.cs): the air defense fires from its raised gun muzzles (~.18 up).

**R38 model** (`tools/blender/build_military.py` cargo_truck `radar` variant, re-baked through the atlas)
- The bed now carries a self-propelled AA gun: a squat turret on a ring, twin long 35 mm cannons raised 42° either side
  (cradles, recoil sleeves, muzzle brakes), a round tracking radar on the turret face, a wide search-radar paddle on a
  mast behind, ammunition drums on the cheeks and a quad missile pack on the roof.
- Rebuilt with `run-headless.ps1 tools/blender/build_atlas_vehicles.py <Models> <Textures/UnitAtlas> AirDefense`:
  AirDefense.bytes (3392 tris), AirDefense_lod1 (1300), AirDefense_lod2 (340), Textures/UnitAtlas/AirDefense.png.
  Headless preview render checked (twin barrels, missiles and radar read clearly from an RTS angle).
- Scale: drawn 1.18× the shared truck chassis (`UnitRenderer.AirDefenseScale`, both the detail and merged-LOD paths) →
  ~7.3 m long, ~4 m to the radar, beside the tank at 1.25×. The rocket truck (R39, another lane) uses the same chassis
  and probably wants the same treatment.
- The turret is baked forward (as before: the merged-LOD split turret only exists for tracked hulls); raised guns read
  as AA at any heading. A rotating AA turret would need split AirDefenseBase/Top LODs (VLod) — not done.
- **Verify:** close and mid zoom: the AA carrier is clearly an AA gun with radar, sized sensibly next to tanks and trucks
  (do the line-up screenshot of all vehicles); AA firing at a helicopter: tracer streams climb to it and flak bursts
  around it; an AA battery likewise.

## Release notes (suggested)
### Air
- Aircraft now take three orders: Strike (one pass on a point, then home), Attack (pass after pass on one enemy until it is destroyed) and Patrol (drag a circle: they hold the area and attack anything that enters it).
- Right-click one of your airfields or headquarters with aircraft selected to send them there to land, refuel and rearm.
- Jets now rearm: the Warthog lands after 6 strafing passes and the bomber after 3 bomb runs, then return to their order on their own.
- Aircraft fly higher and only dive down to attack: jets cruise well above the battlefield, and helicopters drop low only while firing.
- The strike bomber flies rolling bomb runs: a stick of bombs walks along one fixed line, then a long loop brings it back onto the same line for the next run.
- The Warthog's strafing fire no longer swings during a run: each pass is locked onto one straight line.
- Flares now fire: helicopters and bombers with the Flares upgrade throw out a salvo of burning decoys that arc away trailing smoke when they dodge an anti-aircraft hit.
- Strategic missiles now rise out of the silo shaft and fly a clean arc over any terrain; they no longer appear to come out of the ground.

### Visuals
- Anti-aircraft fire now climbs into the sky as twin tracer streams that meet the aircraft, with flak bursting around it at altitude.
- The mobile air defense has a new model that reads as anti-aircraft at a glance: twin raised cannons, a missile pack and a search radar, sized to match the other vehicles.
