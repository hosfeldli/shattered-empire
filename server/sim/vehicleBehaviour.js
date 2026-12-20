// Vehicle micro behaviour (combat agent, 2026-12-12): armour facing and penetration, independent turret traverse,
// angled hulls, hull-down positions, reversing away from a threat. docs/balance/DESIGN.md §Armour and §Behaviour.
//
// API (behaviour.js and actionCombat.js):
//   vehicleThink(game, u, def)                                time-sliced decision (every behaviour.THINK_EVERY ticks)
//   armourFacing(game, target, def, source, weapon, indirect) damage multiplier from where a round strikes the hull; sets
//                                                             the armour result read by armourResult() for the `hit` event
//   faceTarget(game, u, def, target)                          a halted vehicle about to fire: hull angled, turret traverses;
//                                                             false while the gun is not yet laid (the shot waits)
//   armourVs(def, weapon, facing, indirect, cosO, hullDown)   pure expected multiplier, for tools/balance-catalog.mjs
// Cost: armourFacing is O(1) (one Map lookup for the shooter); vehicleThink queries nothing unless the vehicle is in
// combat, then samples a handful of elevations every 10-14 s at most. No allocation per tick (module scratch objects).
import { WEAPONS } from './weapons.js';
import { ANGLE, ARMOUR, FACING, penChance } from './armour.js';
export { ARMOUR, FACING, armourVs } from './armour.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { budgetRoute, DEFERRED, stanceOf } from './actionOrders.js';
import { POSTURE, setPosture } from './behaviour.js';

// Turret traverse (rad/s), matching the client's turret animation (UnitRenderer: .8 MBT, .45 SP gun, 1.6 light turrets).
// Non-turreted vehicles turn bodily at their movement turn rate and fire only inside BODY_ARC of the bore.
const TURRET = { tank: .8, autonomous_tank: 1.05, sp_artillery: .45, armored_car: 1.6, air_defense: 1.6, exo_infantry: 1.6, technical: 2.2 };   // technical: a pintle gun swung by hand
// airhimars (2026-12-20, user: the HIMARS should "turn like the tank turrets"): the missile battery's launch pod traverses
// (rad/s, ~40 deg/s; the client's UnitRenderer.TurretSlew Kind.Launcher matches) instead of the whole truck turning
const POD = { missile_battery: .7 };
const HULL_TURN = { tracked: 1.25, wheeled: 1.65 };
const BODY_ARC = { field_gun: .44 };   // field gun 25° of traverse; others 15°
const ARC = .26;
const LAY = .1;      // the gun fires once the turret is within ~6° of the target

let LAST_AR = 0;
/** Armour result of the last armourFacing call: 0 none, 1 bounced, 2 frontal penetration, 3 side / rear / top. */
export const armourResult = () => LAST_AR;

const angleDelta = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
const turn = (from, to, max) => { const d = angleDelta(from, to); return Math.abs(d) <= max ? to : from + Math.sign(d) * max; };
const bearing = (u, x, z) => Math.atan2(dxBetween(u.x, x), z - u.z);

/** Damage multiplier for a round from `source` striking vehicle `target` (definition `def`). */
export function armourFacing(game, target, def, source, weapon, indirect) {
  LAST_AR = 0;
  const A = ARMOUR[target.type], pen = WEAPONS[weapon]?.pen;
  if (!A || pen == null) return 1;
  const shooter = source.id ? game.units.get(source.id) : null;
  const fromAbove = indirect || !!(shooter && ACTION_UNITS[shooter.type]?.air);
  // remember where direct fire came from (vehicleThink's threat when the shooter is not targeted)
  if (!fromAbove) { target.hitFromX = source.x; target.hitFromZ = source.z; target.hitFromAt = game.time; target.hitFromId = source.id || 0; }
  let face = 'top', armour = A.top, hullDown = false;
  if (!fromAbove) {
    const rel = Math.abs(angleDelta(target.yaw || 0, bearing(target, source.x, source.z)));
    if (rel <= FACING.frontArc) {
      face = 'front';
      armour = A.front / Math.max(Math.cos(rel), 1 / FACING.obliquityCap);
      hullDown = target.posture === POSTURE.HULL_DOWN;
      if (hullDown) armour += FACING.hullDownArmour;
    } else if (rel >= FACING.rearArc) { face = 'rear'; armour = A.rear; }
    else { face = 'side'; armour = A.side; }
  }
  const p = penChance(pen, armour);
  const penetrated = p >= 1 || (p > 0 && game.rng() < p);
  LAST_AR = penetrated ? (face === 'front' ? 2 : 3) : 1;
  return (penetrated ? FACING.mult[face] : FACING.bounce) * (hullDown ? FACING.hullDown : 1);
}

/** A halted vehicle about to fire at `target`: angle the hull, traverse the turret. False: not laid yet, hold the shot. */
export function faceTarget(game, u, def, target) {
  const want = bearing(u, target.x, target.z);
  // the turret slews between calls too (reloading), so the step is the time since the last call, up to 4 s
  const dt = Math.min(4, Math.max(.1, game.time - (u.faceAt ?? game.time - .3)));
  u.faceAt = game.time;
  const hullRate = HULL_TURN[def.move] || 1.5, rate = TURRET[u.type];
  const pod = POD[u.type];
  if (pod) {
    // airhimars: the launch pod traverses on its turntable and the truck stays parked on its jacks. Stowed (not set up
    // and not setting up) it faces ahead along the hull; it swings round while the battery sets up (the set-up does not
    // wait for it), and once set up the rocket waits until the pod is laid, as a tank's gun does
    if (u.turretYaw == null || !u.deployed && !u.setupUntil) u.turretYaw = u.yaw;
    u.turretYaw = turn(u.turretYaw, want, pod * dt);
    return !u.deployed || Math.abs(angleDelta(u.turretYaw, want)) <= LAY;
  }
  if (rate) {
    if (u.turretYaw == null) u.turretYaw = u.yaw;
    // hull: nose on the threat but sidescraped by ANGLE (the side alternates by id); it re-angles only once the threat
    // leaves the frontal sector of the angled hull, so it does not creep with every shot
    const hullWant = want + (u.id % 2 ? ANGLE : -ANGLE);
    if (Math.abs(angleDelta(u.yaw, want)) > ANGLE + .25) u.hullSet = false;
    if (!u.hullSet) { u.yaw = turn(u.yaw, hullWant, hullRate * dt); u.hullSet = Math.abs(angleDelta(u.yaw, hullWant)) < .05; }
    u.turretYaw = turn(u.turretYaw, want, rate * dt);
    return Math.abs(angleDelta(u.turretYaw, want)) <= LAY;
  }
  u.yaw = turn(u.yaw, want, hullRate * dt);
  u.turretYaw = u.yaw;
  return Math.abs(angleDelta(u.yaw, want)) <= (BODY_ARC[u.type] || ARC);
}

// ---- Thinking (every 5 ticks per vehicle) ----
const CANDS = Array.from({ length: 8 }, () => ({ x: 0, z: 0, tile: -1, id: 0 }));
const THREAT = { x: 0, z: 0, id: 0 };
function threatOf(game, u) {
  const t = u.target ? game.units.get(u.target) || game.buildings.get(u.target) : null;
  if (t && t.hp > 0) { THREAT.x = t.x; THREAT.z = t.z; THREAT.id = t.id; return THREAT; }
  if (u.hitFromAt != null && game.time - u.hitFromAt < 5) { THREAT.x = u.hitFromX; THREAT.z = u.hitFromZ; THREAT.id = 0; return THREAT; }
  return null;
}
const elevAt = (game, x, z) => { const t = tileAt(x, z); return t >= 0 ? game.world.elev[t] : 0; };
/** True when the ground (or a wreck) .6 toward the threat rises enough to mask a hull standing at (x, z). The rise stays
 *  under nav.clearShot's .18 tolerance, so the turret still sees over it. */
function masked(game, x, z, th) {
  const dx = dxBetween(x, th.x), dz = th.z - z, l = Math.hypot(dx, dz) || 1;
  const own = tileAt(x, z), probe = tileAt(wrapX(x + dx / l * .6), z + dz / l * .6);
  if (probe < 0 || own < 0 || probe === own) return false;
  if (game.wrecks?.has(probe)) return true;
  const rise = game.world.elev[probe] - game.world.elev[own];
  return rise > .025 && rise < .17;
}

/**
 * Taking direct fire from a shooter it cannot see or reach (terrain, smoke, the far side of a rise) while idle: move up to
 * ~1.2 toward where the fire came from to find a line of sight, then resume (round 2, 2026-12-12: an IFV sat out a whole
 * fight being shot by carriers it could not see). Not on hold position or hold fire, not for set-up guns or artillery.
 * Shared by vehicles and squads. At most once per 6 s per unit; one route request.
 */
export function seekShooter(game, u, def) {
  const t = game.time;
  if (u.goal || u.target || u.attack || u.braced || u.inside || def.setup || def.cat === 'artillery' || u.tacticalResume || u.brokenUntil) return false;
  if (u.hitFromAt == null || t - u.hitFromAt > 2.5 || (u.seekReady || 0) > t || stanceOf(u) === 'holdFire') return false;
  // only a shooter it cannot see: one it sees but cannot reach (a tank out-ranging a squad) is no reason to walk into it
  const shooter = u.hitFromId ? game.units.get(u.hitFromId) : null;
  if (shooter && game.sees(game.civs[u.owner], shooter)) return false;
  u.seekReady = t + 6;
  const dx = dxBetween(u.x, u.hitFromX), dz = u.hitFromZ - u.z, l = Math.hypot(dx, dz);
  if (l < .3) return false;
  const step = Math.min(1.2, Math.max(.5, l - def.range * .7));
  for (const k of SEEK_STEPS) {
    const x = wrapX(u.x + dx / l * step * k), z = u.z + dz / l * step * k;
    if (tileAt(x, z) < 0 || !game.nav.canStand(x, z, def)) continue;
    const goal = { x, z }, path = budgetRoute(game, u, u, goal, def);
    if (path === DEFERRED) { u.seekReady = t + 1; return false; }
    if (!path) continue;
    u.tacticalResume = { goal: null }; u.tacticalUntil = t + 6;
    u.goal = goal; u.path = path; u.blocked = 0;
    return true;
  }
  return false;
}
const SEEK_STEPS = [1, .6];

export function vehicleThink(game, u, def) {
  const fighting = game.time - (u.lastCombat ?? -99) < 4 || game.time - (u.hitFromAt ?? -99) < 4;
  const th = fighting ? threatOf(game, u) : null;
  // reverse: a short leg back while the threat stays in front (unitMotion honours u.reverse; requested from the server)
  if (u.goal && th && u.path?.length && def.cat !== 'artillery') {
    const p = u.path[0], travel = bearing(u, p.x, p.z), toThreat = bearing(u, th.x, th.z), left = distance(u, u.goal);
    const back = Math.abs(angleDelta(u.yaw, travel)) > 1.9 && Math.abs(angleDelta(u.yaw, toThreat)) < 1.2 && left < 3;
    if (back || (u.reverse && left > .15)) { u.reverse = true; setPosture(game, u, POSTURE.REVERSE, .8); return; }
  }
  if (u.reverse) u.reverse = false;
  if (!th) { if (u.posture && u.postureUntil <= game.time) setPosture(game, u, POSTURE.STAND, 0); return; }
  if (u.goal) { if (u.posture === POSTURE.HULL_DOWN || u.posture === POSTURE.REVERSE) setPosture(game, u, POSTURE.STAND, 0); return; }
  if (seekShooter(game, u, def)) { if (u.posture) setPosture(game, u, POSTURE.STAND, 0); return; }
  if (masked(game, u.x, u.z, th)) { setPosture(game, u, POSTURE.HULL_DOWN, 1.5); return; }
  if (u.posture === POSTURE.HULL_DOWN && u.postureUntil <= game.time) setPosture(game, u, POSTURE.STAND, 0);
  // look for a hull-down spot within a hex: not on hold position, for set-up guns, artillery or mid-manoeuvre
  if (u.braced || def.setup || def.cat === 'artillery' || u.formation || u.tacticalResume || (u.hullReady || 0) > game.time) return;
  u.hullReady = game.time + 10 + u.id % 5;
  const foe = th.id ? game.units.get(th.id) || game.buildings.get(th.id) : null;
  const dTh = Math.hypot(dxBetween(u.x, th.x), th.z - u.z);
  let best = null, bestScore = -Infinity;
  for (let k = 0; k < 8; k++) {
    const a = k * Math.PI / 4, c = CANDS[k];
    c.x = wrapX(u.x + Math.sin(a) * .8); c.z = u.z + Math.cos(a) * .8; c.tile = tileAt(c.x, c.z); c.id = u.id;
    const r = Math.hypot(dxBetween(c.x, th.x), th.z - c.z);
    // round 2: never more than .25 closer (a tank crept 0.7 toward a squad for a crest and brought it into coax range)
    if (r > def.range || r < dTh - .25 || !masked(game, c.x, c.z, th)) continue;
    if (!game.nav.canStand(c.x, c.z, def) || foe && !game.nav.clearShot(c, foe)) continue;
    const score = -Math.abs(r - def.range * .85) - distance(u, c) * .3;
    if (score > bestScore) { bestScore = score; best = c; }
  }
  if (!best) return;
  const goal = { x: best.x, z: best.z };
  const path = budgetRoute(game, u, u, goal, def);
  if (path === DEFERRED) { u.hullReady = game.time + 1; return; }
  if (!path) return;
  u.coverReady = game.time + 10;   // actionCombat.seekCover: no second manoeuvre on top of this one
  u.tacticalResume = { goal: u.goal }; u.tacticalUntil = game.time + 9;
  u.goal = goal; u.path = path; u.blocked = 0;
}
