// R31 (feedback 2026-12-18, user: "have the drones be cheaper units that can be used for swarm combat where you produce
// a ton and then they go and explode themselves, but make them very weak to anti-air"). The one-way drone becomes a
// cheap swarm munition:
//  - production (actionProduction): one queue item is a flight of `def.batch` (5) drones, paid and reserved together
//    (def.cost and def.time are per flight; def.capacity per drone, so a flight holds batch x capacity);
//  - combat (actionCombat.fire): a drone with def.kamikaze fires its shaped charge (weapon 'drone_charge', a near-instant
//    blast of def.blast) at whatever it reaches and is gone; it never fires twice;
//  - flight (actionAir.strafePath, actionFlight.rotary): it flies straight at its target instead of circling it, and
//    dives from cruise height over the last DRONE_SWARM.dive map units (kamikazeDive), so the swarm visibly drops on it;
//  - anti-air: def.aaVulnerable 3 (actionCombat: AA weapons do 3x), 30 HP: one flak or AA hit downs a drone.
// The swarm is many cheap units, not one server group: each drone is an ordinary aircraft (no new per-unit fields).
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';

export const DRONE_SWARM = { batch: 5, dive: 2.4, floor: .1, cruise: 1.95, sink: .16 };   // airhimars: cruise 1.5 -> 1.95 (actionFlight ROTARY_ALT)

/** The capacity one production item of this unit type reserves (a flight of drones holds the whole flight's). */
export const itemCapacity = (def) => def.capacity * (def.batch || 1);

/** The drone's current target (an attack order, else what its weapon is on), or null. */
function diveTarget(game, u) {
  const id = u.attack || u.target;
  if (!id) return null;
  const t = game.units.get(id) || game.buildings.get(id);
  return t && t.hp > 0 && !ACTION_UNITS[t.type]?.air ? t : null;
}

/**
 * Called by actionFlight.rotary after the cruise climb: a kamikaze drone near its target trades height for the strike,
 * from cruise down to `floor` over the last `dive` map units. Only ever lowers the altitude; no allocation.
 */
export function kamikazeDive(game, u) {
  if (!ACTION_UNITS[u.type]?.kamikaze || u.grounded) return;
  const t = diveTarget(game, u);
  if (!t) return;
  const d = distance(u, t);
  if (d >= DRONE_SWARM.dive) return;
  const want = DRONE_SWARM.floor + (DRONE_SWARM.cruise - DRONE_SWARM.floor) * Math.max(0, (d - .2) / DRONE_SWARM.dive);
  if (want < u.altitude) u.altitude = Math.max(want, u.altitude - DRONE_SWARM.sink);
}
