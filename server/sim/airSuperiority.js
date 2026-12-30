// The fighter jet's air-to-air combat (2026-12-19, user: "add an actual fighter jet"). Called from
// actionFlight.attackRuns for a unit whose definition has `dogfight` (jet_fighter); its flight (lead pursuit of
// u.dogfight) is actionFlight.fixedWing.
//
//  - Target: an explicit attack order (u.attack: an aircraft, or a ground target, which its missiles hit weakly), else
//    the hostile aircraft it is already chasing while that stays within the leash of its station, else (a staggered scan,
//    every third tick) the best hostile aircraft it can see around its station or, with no station, around itself.
//    Bombers, Warthogs and other fighters come first, then helicopters, then drones; nearer is better.
//  - Fire: one air-to-air missile (weapon 'aam', a guided projectile) when the launcher is ready, the target is in reach
//    (def.range + the Long-Range Missiles line) and inside the nose cone. Ground targets only by explicit order.
//  - Missiles: def.aam a sortie plus the Missile Racks line (u.mods.racks), counted in u.aam. Out of missiles it flies
//    home, rearms on the ground (AIR.rearm, as the Warthog after its passes: u.airRuns) and resumes its order.
// Returns true: the jet's weapons are handled here (never the ordinary acquire-and-fire path).
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween } from './actionNavigation.js';
import { resumeOf, returnToBase } from './actionAir.js';   // (circular through actionFlight, used at run time only)
import { rangeBonus } from './actionUnitUpgrades.js';

export const DOGFIGHT = {
  // airflight (2026-12-29, user: "jets doing anti-air don't look correct"): 1.05 -> .6 (about 34 degrees): a missile leaves
  // along the nose at a quarry the jet is pointing at, never at one sixty degrees off to the side
  cone: .6,       // half-angle (rad) of the nose cone a missile can be launched in
  scan: 6,        // search radius around itself (no station)
  leash: 6.5,     // how far from its station centre it will chase (an area patrol: its radius + 1.5)
  drop: 9,        // a chase further than this from its station is broken off
};
// target preference: threats to its own air force and ground forces first
// fb/ruinperks (2026-12-22): helicopter 1 -> 1.5, its natural prey (x1.6 missiles, def.vsHelicopter), level with the Warthog
const PRIORITY = { jet_fighter: 1.6, bomber: 1.8, fighter: 1.4, helicopter: 1.5, recon_drone: .6, oneway_drone: .4 };
const NEAR = [];

/** Missiles a sortie for this jet (its definition plus the Missile Racks line). */
export const missilesOf = (u, def = ACTION_UNITS[u.type]) => (def.aam || 0) + (u.mods?.racks || 0);
/** Missiles left this sortie. */
export const missilesLeft = (u) => Math.max(0, missilesOf(u) - (u.aam || 0));

const angleDelta = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
const airborne = (v) => v?.isUnit && v.hp > 0 && ACTION_UNITS[v.type]?.air && !v.grounded && !v.inside;

// the centre and reach of the airspace it guards: its order's point (station, patrol, area patrol), else itself
function guardOf(u) {
  const o = u.airOrder;
  const p = o && o.kind !== 'return' ? o.point || o.route?.[0] : null;
  if (!p) return null;
  return p;
}

function pick(game, u, civ, centre, reach) {
  let best = null, score = Infinity;
  for (const v of game.targets.query(centre.x, centre.z, reach, NEAR)) {
    if (!airborne(v) || !game.hostile(u.owner, v.owner) || !game.sees(civ, v)) continue;
    const s = distance(u, v) / (PRIORITY[v.type] || 1) - (v.id === u.dogfight ? .8 : 0);
    if (s < score || s === score && v.id < best.id) { score = s; best = v; }
  }
  return best;
}

export function dogfightStep(game, u, def, hooks) {
  if (u.grounded) { if (u.aam) u.aam = 0; u.dogfight = undefined; return true; }   // rearmed on the pad
  const o = u.airOrder;
  if (u.fuel <= 0 || o?.kind === 'return' || u.mode === 'move' && !u.attack) {
    if (u.dogfight) { u.dogfight = undefined; u.target = 0; }
    return true;
  }
  const civ = game.civs[u.owner];
  let target = null;
  const explicit = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
  if (explicit) {
    if (explicit.hp > 0 && game.sees(civ, explicit) && (!explicit.isUnit || !explicit.inside && !explicit.grounded)) target = explicit;
    else if (!(explicit.hp > 0)) u.attack = null;
  }
  const guard = guardOf(u);
  if (!target && u.dogfight) {
    const held = game.units.get(u.dogfight);
    if (airborne(held) && game.hostile(u.owner, held.owner) && game.sees(civ, held) && (!guard || distance(held, guard) < DOGFIGHT.drop)) target = held;
  }
  if (!target && (game.tickN + u.id) % 3 === 0) {
    const near = guard && distance(u, guard) < DOGFIGHT.drop;
    const reach = guard ? (o.radius ? o.radius + 1.5 : DOGFIGHT.leash) : DOGFIGHT.scan;
    target = pick(game, u, civ, near ? guard : u, near ? reach : DOGFIGHT.scan);
  }
  if (!target) {
    if (u.dogfight) { u.dogfight = undefined; u.target = 0; }
    return true;
  }
  u.dogfight = target.id;
  u.target = target.id;
  if ((u.readyAt || 0) > game.time) return true;
  const dx = dxBetween(u.x, target.x), dz = target.z - u.z, d = Math.hypot(dx, dz);
  if (d > def.range + rangeBonus(u) || Math.abs(angleDelta(u.yaw, Math.atan2(dx, dz))) > DOGFIGHT.cone) return true;
  if (!airborne(target) && !(explicit && target === explicit)) return true;   // ground targets by order only
  hooks.fire(game, u, def, target);
  u.aam = (u.aam || 0) + 1;
  if (u.aam >= missilesOf(u, def)) {
    // Winchester: home to rearm (the landing applies the rearm time: u.airRuns), then back to the order
    const resume = resumeOf(game, u);
    u.airRuns = 1; u.dogfight = undefined; u.target = 0; u.attack = null;
    returnToBase(game, u, resume);
  }
  return true;
}
