# Flares you can see (fb/flares, 2026-12-21)

User: "Also make flares visually appear when used." (They did not see flares in play.)

## What was wrong
- **The server was fine.** The Flares line (helicopter, Warthog, fighter jet, bomber and the drones' late levels) already
  decoyed the next anti-aircraft hit each cooldown (`actionUnitUpgrades.incoming`) and emitted a `flare` event. A probe
  confirmed it fires against every anti-aircraft path that goes through `damageActionTarget`: flak (mobile air defense),
  the airburst guns (AA battery, a base's anti-air umbrella), the IFV/carrier autocannon, the fighter jet's missiles and the
  SAM launcher. The event passes the fog filter like any other (it carries `bx/bz` and the aircraft's tile), and the client
  decodes and presents it (`PresentFlares` → `EffectsRenderer.Flares`).
- **The salvo was nearly invisible.** Eight stars of 0.03 map units (about one pixel at play zoom), scaled only up to 2.6x,
  fading from 40% of a 1.5–2.2 s life, thrown less than a unit, with 0.02 smoke puffs that were gone in two seconds. One salvo
  every 10–20 s in the middle of flak bursts read as nothing.
- **Against guided missiles it fired at the wrong moment.** The flare was spent when the missile *arrived*: the missile
  flew straight into the aircraft and burst on it, and the flares popped at the same instant, so the decoy never read as a
  decoy.
- Not covered (unchanged on purpose): Spore Spires lob unguided tar globs (`hordeCreatures.wound`, weapon 'claws'), which
  the Flares line never decoyed. Small arms against low aircraft are not anti-aircraft fire either.

## What changed
### Server (deterministic, balance unchanged in charges and cooldowns)
- `actionUnitUpgrades.launchDecoy` (new): when a **guided anti-aircraft missile** (weapon `aam`: the fighter jet's
  missiles, the SAM launcher) is launched at an aircraft whose flares are ready, the flares fire **at launch** (the same
  charge is spent, the same cooldown starts) and the projectile is flagged `decoy`. It is aimed 0.55 behind the aircraft
  (`FLARE_DECOY.back`), and at its arrival bursts there among the flares (`impact` with `o: 'decoy'`) and deals nothing.
  Called from `actionCombat.projectile` (jet missiles) and `actionUnitUpgrades.lob` (SAM). The launch event carries `dc: 1`.
- Gameplay note: the only rule difference is *when* a charge is spent against a missile: at its launch instead of its
  arrival, 0.3–1 s earlier. Shells and flak are still decoyed on the hit, as before. Charges per minute are unchanged.
- The `flare` event now carries the aircraft's altitude (`y`), heading (`h`), the shooter it answers (`s`) and why
  (`o: 'hit' | 'launch'`), so the client can draw it even where the aircraft itself is not drawn.
- Dev: the `fbshots` staging's enemy helicopter over the two SPAAGs carries Flares III; a new `flares` capture group.

### Client
- `EffectsRenderer.Flares` rewritten: eight magnesium stars fanned out behind and below the aircraft in a quick ripple of
  pairs, each a white-hot core plus a soft halo moved on the GPU under drag and gentle gravity, re-lit at half-life so it
  burns at full brightness ~1.6 s and gutters orange over another second; a white-grey smoke trail laid along each star's
  exact path (the shader's drag formula, born in sequence) that lingers 3–4 s and drifts with the wind; a dispenser pop
  (flash, ejection puff) and a brief pooled light. Stars burn out above the ground.
- Scale grows with camera distance so a salvo keeps about the same size on screen: distance/7, 1x close in up to 6x at
  the default zoom (40) and beyond (was distance/18 capped at 2.6x: at the default zoom the stars were ~2 px). The
  ejection light's reach is capped so a far salvo does not wash the ground orange.
- Bounded: ~34 additive + up to ~200 smoke particles a salvo, at most 6 salvos drawn in any 3 s (`FlareCap`); past 3 the
  trails are halved. Diagnostics `FlaresPresented` / `FlaresCapped`.
- A decoyed missile (`dc`) flies a curve that heads for the aircraft and swings off onto the flares behind it
  (`EffectsRenderer.DecoyedMissile`, a quadratic flight through the aircraft's drawn position), then bursts there.
- `PresentFlares` falls back to the server's altitude and heading when the aircraft is not drawn. Sound: the existing
  "launch" whoosh, a little louder (no better dispenser sound exists in the bank).

## Files
- server/sim/actionUnitUpgrades.js (launchDecoy, flareEvent, FLARE_DECOY; lob), server/sim/actionCombat.js (projectile,
  resolveProjectiles), server/sim/devFeedbackScenario.js (Flares III on the SPAAGs' target)
- unity/.../Core/Protocol/Messages.cs, ProtocolDecoder.cs (Decoy `dc`, Heading `h`)
- unity/.../Runtime/Effects/EffectsRenderer.Air.cs (Flares), EffectsRenderer.Combat.cs (Flight.Decoy/Bend, DecoyedMissile),
  EffectsRenderer.Missiles.cs (FlightPosition curve)
- unity/.../Runtime/App/GameBootstrap.Air.cs (PresentFlares, FlareScale), GameBootstrap.cs (decoyed launch),
  GameBootstrap.FeedbackShots.cs ('flares' group); tools/fb-shots.mjs (group list)
- test/flares-2026-12-21.test.js (new)

## Verification
See the lane report (test counts, Unity compile and EditMode results, screenshots).

## Release notes

**Visuals & audio**
- Decoy flares are now clearly visible: a fan of bright burning magnesium stars ejected behind the aircraft, falling slowly with lingering smoke trails, a flash and a pop. They stay readable when zoomed out.
- When a fighter jet or SAM fires a missile at an aircraft with Flares, you now see the flares go out as the missile launches and the missile swerve away onto them and burst harmlessly behind the aircraft.

**Gameplay**
- Flares now fire the moment a guided missile (fighter jet or SAM) is launched at the aircraft, instead of when it arrives. Same charges and cooldowns; flak and gun hits are still decoyed on the hit.
