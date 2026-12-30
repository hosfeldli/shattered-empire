// Action-RTS air operations (workstream D, 2026-11-16):
//  - pseudo fuel: every aircraft type has an endurance in seconds of flight (ACTION_UNITS[type].fuel). Airborne
//    aircraft burn one second per second; at "bingo" (the fuel to fly home plus a reserve) they return to the
//    nearest friendly airfield or headquarters on their own, refuel there and resume the mission or patrol.
//    Never strict: nothing explodes. An aircraft that runs dry limps on at minimum speed and cannot attack,
//    still heading for a base.
//  - patrol routes: {c:'patrol', units, points:[{x,z},...]} flies a looping circuit through the waypoints;
//    waypoints beyond the fuel range of every base are clamped toward the nearest base, with feedback.
//  - flight paths: fixed-wing aircraft never hover. They fly wide racetrack orbits on station and strafing
//    passes over attack targets; helicopters and drones fly a loose circuit around their point.
//  - flak airbursts: AA rounds report the burst positions at altitude in a 'flak' event; upgraded city
//    defenses give a headquarters built-in AA fire.
import { DT } from './constants.js';
import { ACTION_UNITS, ACTION_BUILDINGS } from './actionDefinitions.js';
import { WEAPON_KEYS, WEAPONS } from './weapons.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { moveGroup } from './actionOrders.js';
import { cityAA } from './actionBases.js';
import { emit } from './combat.js';
import { rearmCountermeasures } from './countermeasures.js';
import { BOMB_MARKS, loiterRadius, racetrackSize } from './actionFlight.js';
import { stormGrounds, stormNoteDue } from './mapEvents.js';   // map events (2026-12-22): a storm event grounds aircraft under it

export const AIR = {
  reserve: 6,          // seconds of fuel kept in hand on the way home
  refuelTime: 10,      // seconds on the ground from empty to full
  dryPace: .35,        // share of top speed left once the tank is dry
  rangeShare: .32,     // a patrol waypoint must lie within speed x endurance x this of a refuelling base
  maxWaypoints: 8,
  rearm: 6,            // seconds on the ground to rearm after the attack passes ran out (R14/R34)
  patrolRadius: 3,     // default radius of an area patrol (R14)
  maxPatrolRadius: 8,
  escortRadius: 3.5,   // airctl 2026-12-28: an escort engages hostile ground forces this close to the escorted unit
  escortRepath: 4,     // a helicopter or drone circling an escorted unit re-centres its circuit once the unit is this far off it
  // airflight (2026-12-29, user: "air units that are at base shouldn't use fuel to fly"): an aircraft within this distance of
  // one of its own refuelling bases (an airfield, a headquarters, a drone lab for drones: refuels()) burns no fuel, whatever
  // it is doing there (circling after take-off, a patrol or station over its base, waiting for orders). Checked every 5th tick.
  baseRadius: 3.5,
};
/** airflight: whether aircraft u is over one of its own refuelling bases now (within AIR.baseRadius; one scan of the bases). */
export function overOwnBase(game, u) {
  const b = nearestRefuel(game, u);
  return !!b && distance(u, b) <= AIR.baseRadius;
}
// 2026-12-18 R14 (user: "send back to base when the base is clicked on, have their movements be either strike, attack,
// or patrol, with patrol set an area where they will engage enemies"): attack passes a jet flies before it must land
// and rearm (R34: the bomber rearms after 3 bombing runs). Helicopters and drones have no pass count (fuel only).
export const AIR_RUNS = { fighter: 6, bomber: 3 };
// (appended only: the index is the snapshot's mission code. 'attack': engage one target until it dies or the passes run out)
// airctl 2026-12-28: 'escort' (cover a friendly ground unit: fly over it as it moves and engage what comes near it)
export const AIR_MISSIONS = ['patrol', 'route', 'intercept', 'scout', 'support', 'strike', 'return', 'orbit', 'gun_run', 'attack', 'escort'];
// Weather and relief for aircraft (§31, W3 2026-11-17). All checks are O(1) per airborne aircraft per tick
// (one weather-cell lookup and one elevation read at its own hex):
//  - storm cells (weather.stormAt >= storm): aircraft do not take off from, or land at, a base under a storm
//    (they wait on the pad, or divert to another base); aircraft flying inside a storm are slowed (stormPace of
//    top speed) and burn fuel stormBurn times as fast.
//  - high relief: low-flying aircraft (helicopters, drones: alt !== 'high') crossing hexes above `ridge` elevation
//    climb over them, slowed to ridgePace and burning ridgeBurn fuel; they cannot hold a patrol or station
//    waypoint over such peaks (the command is refused with feedback).
export const AIR_WEATHER = { storm: .5, stormPace: .6, stormBurn: 1.6, ridge: .66, ridgePace: .7, ridgeBurn: 1.3 };
const stormAt = (game, t) => t >= 0 && game.weather ? game.weather.stormAt(t) : 0;
export const stormy = (game, t) => stormAt(game, t) >= AIR_WEATHER.storm;
const lowFlyer = (d) => d.air && d.alt !== 'high';
/** Whether a low-flying aircraft can hold station over this point (not above the ridge line). */
export function overRidge(game, d, p) {
  const t = tileAt(wrapX(p.x), p.z);
  return lowFlyer(d) && t >= 0 && game.world.elev[t] > AIR_WEATHER.ridge;
}
/**
 * Whether an air order to `p` is possible for this aircraft type, with a reason when it is not or a warning
 * when it is but the weather is bad. {ok, error?, note?}. Used by patrolCommand; other commands may call it too.
 */
export function airAccess(game, d, p) {
  if (overRidge(game, d, p)) return { ok: false, error: `${d.name} cannot hold station over high mountains.` };
  const t = tileAt(wrapX(p.x), p.z);
  if (stormGrounds(game, t)) return { ok: true, note: 'A storm grounds aircraft over that area: they will turn back until it passes.' };
  if (stormy(game, t)) return { ok: true, note: 'A storm covers that area: aircraft there fly slower and burn more fuel.' };
  return { ok: true };
}
// The state code in the unit snapshot's air array (own aircraft; other viewers see 0 grounded / 2 airborne).
export const AIR_STATE = { grounded: 0, refuelling: 1, airborne: 2, returning: 3, dry: 4 };
// Built-in AA of a headquarters whose city defenses were upgraded (the trigger is set by workstream B).
// aircombat (2026-12-28): it launches radar-guided AA missiles (weapons.js 'airburst') every 3 s (was a flak volley every 1.8 s)
export const CITY_AA = { weapon: 'airburst', range: 4.6, attack: 15, cooldown: 3 };

const TAU = Math.PI * 2;
const FIXED_WING = new Set(['fighter', 'bomber', 'jet_fighter']);
const hash = (a, b, c = 0) => {
  let h = (a * 374761393 + b * 668265263 + c * 2147483647) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
};

// (2026-11-19: the Aircraft Systems troop upgrade, drop tanks with +50% endurance and twice-as-fast refuelling, was removed.)
/** Full tank of this aircraft in seconds of flight. */
export const maxFuel = (game, u) => (ACTION_UNITS[u.type]?.fuel || 0) * (u.mods?.fuel || 1);   // R49: drop tanks, fuel cells
export const fuelOf = (u, game = null) => u.fuel ?? maxFuel(game, u);
export function airSpeed(game, u) { return ACTION_UNITS[u.type].speed; }
/** How far from a refuelling base this aircraft may patrol (map units). */
export function patrolRange(game, u) { return airSpeed(game, u) * maxFuel(game, u) * AIR.rangeShare; }

export function refuels(b, u) {
  if (b.owner !== u.owner || !b.done || b.hp <= 0) return false;
  return b.type === 'airfield' || b.type === 'town' || b.type === 'advanced_lab' && u.type.includes('drone');
}

// Scale Phase 2 (perf, exact): the buildings of a refuelling type (airfield, headquarters, drone lab), in game.buildings
// order, kept per buildings Map and rebuilt when a building may have been added or removed since. Every aircraft asked
// nearestRefuel every 5th tick and scanned all buildings (4,000 at scale: a quarter of combat time); now it scans these.
// refuels() still checks owner, completion and health live on each, and a building's type never changes in this
// ruleset, so the candidates that pass are exactly those the full scan passed, met in the same order (the pick also
// breaks ties by id, so it does not depend on order). Change signal: game.buildingsVer when the game keeps one (bumped
// by every registerBuilding / removeBuilding); otherwise the buildings Map's size plus the navigation's terrainVersion,
// which every building placement (actionBases.addFacility) and every removal (ActionGame.removeBuilding) bump through
// nav.invalidate(); a save restore builds a new Map. A spurious change only costs a rebuild.
const REFUEL_TYPES = new Set(['airfield', 'town', 'advanced_lab']);
const refuelCache = new WeakMap();   // game.buildings -> { ver, size, nav, nv, list }
function refuelCandidates(game) {
  const map = game.buildings, nav = game.nav, ver = game.buildingsVer;
  if (ver === undefined && !nav) return map.values();
  let c = refuelCache.get(map);
  const nv = nav ? nav.terrainVersion : 0;
  if (c && (ver !== undefined ? c.ver === ver : c.ver === undefined && c.size === map.size && c.nav === nav && c.nv === nv)) return c.list;
  const list = [];
  for (const b of map.values()) if (REFUEL_TYPES.has(b.type)) list.push(b);
  refuelCache.set(map, c = { ver, size: map.size, nav, nv, list });
  return list;
}

/** The nearest friendly airfield, drone lab or headquarters to `from` (airfields are preferred by 1.5 units). */
export function nearestRefuel(game, u, from = u) {
  let best = null, score = Infinity;
  for (const b of refuelCandidates(game)) {
    if (!refuels(b, u)) continue;
    // a base under a storm cannot take landings (§31): it is only the choice when every base is storm-bound
    const s = distance(from, b) + (b.type === 'airfield' ? 0 : 1.5) + (stormy(game, b.tile) ? 1e4 : 0);
    if (s < score || s === score && b.id < best.id) { score = s; best = b; }
  }
  return best;
}

function landingPoint(game, u, b) {
  const d = ACTION_UNITS[u.type], a = u.id * 2.39996;
  const r = b.type === 'airfield' ? .18 + (u.id % 3) * .09 : (b.radius || .5) + .45;
  const ox = b.type === 'airfield' ? .32 : 0, oz = b.type === 'airfield' ? .27 : 0;
  return game.nav.nearest({ x: wrapX(b.x + ox + Math.sin(a) * r), z: b.z + oz + Math.cos(a) * r }, d, 2);
}

/** What to resume after refuelling: the current mission, the attack target, or the station it was flying. */
export function resumeOf(game, u) {
  const o = u.airOrder;
  if (o?.kind === 'return') return o.resume || null;
  if (o?.once) return null;   // a one-pass strike (R14) is over once it has to land
  if (o) return { ...o, point: o.point && { ...o.point }, route: o.route?.map((p) => ({ ...p })), leg: 0, axis: undefined };
  const target = u.attack && (game.units.get(u.attack) || game.buildings.get(u.attack));
  if (target?.hp > 0) return { kind: 'attack', target: target.id, point: { x: target.x, z: target.z } };
  const goal = u.goal ? u.path?.[u.path.length - 1] || u.goal : null;
  return { kind: 'orbit', point: goal ? { x: goal.x, z: goal.z } : { x: u.x, z: u.z } };
}

/**
 * Send an aircraft to the nearest refuelling base. `resume` (optional) is relaunched once it is full again.
 * With no base at all it keeps orbiting where it is. Returns whether it is now heading home.
 */
export function returnToBase(game, u, resume = null, baseId = 0) {
  // R14: a base the player clicked (own airfield or headquarters) is used when it can take this aircraft
  const chosen = baseId ? game.buildings.get(baseId) : null;
  const b = chosen && refuels(chosen, u) ? chosen : nearestRefuel(game, u);
  if (!b) {
    if (!u.airOrder || u.airOrder.kind === 'return') u.airOrder = { kind: 'orbit', point: { x: u.x, z: u.z }, phase: 0 };
    return false;
  }
  const point = landingPoint(game, u, b);
  if (!point) return false;
  const result = moveGroup(game, [u], point, { mode: 'move' });
  if (result.error) return false;
  u.airOrder = { kind: 'return', point, base: b.id, resume };
  u.airBase = b.id;
  return true;
}

function relaunch(game, u, base) {
  const r = u.airResume;
  u.airResume = null;
  const target = r.kind === 'attack' ? game.units.get(r.target) || game.buildings.get(r.target) : null;
  const point = r.kind === 'route' ? r.route[0] : target?.hp > 0 ? target : r.point || base;
  if (!point) return;
  const result = moveGroup(game, [u], { x: point.x, z: point.z }, { mode: 'assault' });
  if (result.error) return;
  if (r.kind === 'attack') {
    if (target?.hp > 0) { u.attack = target.id; if (r.point) u.airOrder = { ...r, point: { x: target.x, z: target.z }, phase: 0 }; }
    else u.airOrder = { kind: 'orbit', point: { x: point.x, z: point.z }, phase: 0 };
  }
  else u.airOrder = { ...r, phase: 0, leg: 0 };
}

// ------------------------------------------------------------------ flight paths
function onMap(game, d, p) {
  if (tileAt(wrapX(p.x), p.z) >= 0) return { x: wrapX(p.x), z: p.z };
  return game.nav.nearest(p, d, 3);
}

/** Rotate a closed loop so the aircraft carries on from the point ahead of it instead of turning back. */
function fromNearest(u, loop) {
  if (!loop.length) return loop;
  const fx = Math.sin(u.yaw || 0), fz = Math.cos(u.yaw || 0);
  let best = 0, score = Infinity;
  for (let i = 0; i < loop.length; i++) {
    const dx = dxBetween(u.x, loop[i].x), dz = loop[i].z - u.z, l = Math.hypot(dx, dz);
    const s = l - (l > 1e-6 ? (dx * fx + dz * fz) / l : 0) * .9;
    if (s < score) { score = s; best = i; }
  }
  return [...loop.slice(best), ...loop.slice(0, best)];
}

/** A racetrack (stadium) orbit: two straight legs of 2*half joined by turns of `radius`. */
export function racetrack(center, axis, half, radius) {
  const ax = Math.sin(axis), az = Math.cos(axis), px = az, pz = -ax, pts = [];
  const leg = (s, sign) => { for (let k = 0; k <= 2; k++) { const t = (k / 2 * 2 - 1) * half * s; pts.push({ x: center.x + ax * t + px * radius * sign, z: center.z + az * t + pz * radius * sign }); } };
  // a half turn around the `end` (+1 / -1) of the track, from the +perp side (end +1) or the -perp side (end -1)
  const turn = (end) => {
    for (let k = 1; k <= 4; k++) {
      const a = k / 5 * Math.PI, along = end * (half + radius * Math.sin(a)), across = end * radius * Math.cos(a);
      pts.push({ x: center.x + ax * along + px * across, z: center.z + az * along + pz * across });
    }
  };
  leg(1, 1); turn(1); leg(-1, -1); turn(-1);
  return pts;
}

/** A loose circuit: a ring of points with some radial jitter, so helicopters and drones never hold one spot. */
export function circuit(center, radius, seed, n = 8) {
  const pts = [], start = hash(seed, 7) * TAU;
  for (let k = 0; k < n; k++) {
    const a = start + k / n * TAU, r = radius * (.82 + hash(seed, k, 3) * .36);
    pts.push({ x: center.x + Math.sin(a) * r, z: center.z + Math.cos(a) * r });
  }
  return pts;
}

const CIRCUIT_SCALE = { scout: 1.3, intercept: 1.15, support: .9, patrol: 1, orbit: 1, route: 1 };
const CIRCUIT = { helicopter: 2.2, recon_drone: 2.2, oneway_drone: 1.4 };

/** The station pattern flown around a point: a racetrack for jets, a loose circuit for everything else. */
export function stationPath(game, u, center, kind = 'orbit', order = null) {
  const d = ACTION_UNITS[u.type], scale = CIRCUIT_SCALE[kind] ?? 1;
  let loop;
  if (FIXED_WING.has(u.type)) {
    let axis = order?.axis;
    if (axis == null) {
      const dx = dxBetween(u.x, center.x), dz = center.z - u.z;
      axis = Math.hypot(dx, dz) > 1 ? Math.atan2(dx, dz) : u.yaw || 0;
      if (order) order.axis = axis;
    }
    // 2026-12-12 air-movement pass: the jet flies this oval by guidance (actionFlight.js racetrackSize / ovalHeading)
    const o = racetrackSize(u.type, kind);
    loop = racetrack(center, axis, o.half, o.radius);
  } else {
    const lap = order ? order.lap = (order.lap || 0) + 1 : 0;
    loop = circuit(center, (CIRCUIT[u.type] || 1.8) * scale, u.id * 31 + lap);
  }
  return fromNearest(u, loop.map((p) => onMap(game, d, p)).filter(Boolean));
}

/** A looping patrol through waypoints, corners eased so jets bank through them instead of reversing in place. */
export function routePath(game, u, route, order = null) {
  const d = ACTION_UNITS[u.type];
  if (route.length === 1) return stationPath(game, u, route[0], 'patrol', order);
  let loop;
  if (route.length === 2) {
    const [a, b] = route, dx = dxBetween(a.x, b.x), dz = b.z - a.z, half = Math.hypot(dx, dz) / 2;
    const center = { x: a.x + dx / 2, z: a.z + dz / 2 };
    loop = racetrack(center, Math.atan2(dx, dz), half, FIXED_WING.has(u.type) ? loiterRadius(u.type) * .85 : .8);
  } else {
    loop = [];
    for (let i = 0; i < route.length; i++) {
      const prev = route[(i + route.length - 1) % route.length], p = route[i], next = route[(i + 1) % route.length];
      const ix = dxBetween(prev.x, p.x), iz = p.z - prev.z, il = Math.hypot(ix, iz) || 1;
      const ox = dxBetween(p.x, next.x), oz = next.z - p.z, ol = Math.hypot(ox, oz) || 1;
      const fi = Math.min(1, il / 3), fo = Math.min(1, ol / 3);
      loop.push({ x: p.x - ix / il * fi, z: p.z - iz / il * fi }, { x: p.x + ox / ol * fo, z: p.z + oz / ol * fo });
    }
  }
  return fromNearest(u, loop.map((p) => onMap(game, d, p)).filter(Boolean));
}

/** Strafing pass: through the target and on past it, then a wide turn back for the next run. */
export function strafePath(game, u, target) {
  const d = ACTION_UNITS[u.type];
  if (d.kamikaze) return [onMap(game, d, { x: target.x, z: target.z })].filter(Boolean);   // R31: a one-way drone dives straight in
  if (!FIXED_WING.has(u.type)) {
    // gunships and drones circle the target inside their weapon range instead of hanging over it
    const ring = circuit(target, Math.max(.8, Math.min(1.7, d.range * .6)), u.id * 17 + Math.floor(game.time / 8), 6);
    return fromNearest(u, ring.map((p) => onMap(game, d, p)).filter(Boolean));
  }
  const dx = dxBetween(u.x, target.x), dz = target.z - u.z, l = Math.hypot(dx, dz) || 1;
  const fx = dx / l, fz = dz / l, side = u.id % 2 ? 1 : -1, run = u.type === 'bomber' ? 3.4 : 3;
  const pts = [
    { x: target.x, z: target.z },
    { x: target.x + fx * run, z: target.z + fz * run },
    { x: target.x + fx * (run + 1.4) + fz * side * 1.6, z: target.z + fz * (run + 1.4) - fx * side * 1.6 },
    { x: target.x + fx * run + fz * side * 3.2, z: target.z + fz * run - fx * side * 3.2 },
  ];
  return pts.map((p) => onMap(game, d, p)).filter(Boolean);
}

function fly(u, path) {
  if (!path.length) return;
  u.path = path;
  u.goal = path[path.length - 1];
  u.blocked = 0;
}

// ------------------------------------------------------------------ attack helicopters line up their shots
// fb/heli (2026-12-23, user: "The helicopter should launch the missiles straight in front of it, this will help with the
// body cam as well. It doesn't need to continuously fly, it can line up the shots"). An attack helicopter with a ground
// target (its ordered one, or one its gunner picked up in reach) stops circling: it flies to a firing spot at a standoff
// of LINE_UP.standoff x its weapon range on its own side of the target, comes to a hover there, turns its nose onto the
// target and fires only while the nose is within LINE_UP.cone of it (actionCombat: lineUpFire). Between salvos it stays
// put unless the target leaves the band around the standoff (it lines up again from where it is), and after `jink`
// launches from one spot it sidesteps round the target by `sidestep` rad (alternating sides) so it never sits still for
// long; it keeps its nose on the target while it sidesteps (actionFlight.rotary), so it can fire on the move too. Per
// tick: two map lookups and a distance; the firing spot (u.heliHold) is one small object per helicopter, reused.
export const LINE_UP = { cone: .16, standoff: .8, band: .55, jink: 3, sidestep: .5, faceNear: 1.4, grace: 4 };
const HOVER_ATTACK = new Set(['helicopter']);
/** Whether this aircraft lines up its shots (hovers, turns its nose onto the target and fires straight ahead). */
export const linesUp = (u) => HOVER_ATTACK.has(u.type);
const angleTo = (u, t) => { const b = Math.atan2(dxBetween(u.x, t.x), t.z - u.z) - (u.yaw || 0); return Math.atan2(Math.sin(b), Math.cos(b)); };
/** Whether target t lies within `cone` rad of the aircraft's nose. */
export const noseOn = (u, t, cone = LINE_UP.cone) => Math.abs(angleTo(u, t)) <= cone;
/** actionCombat, just before a line-up aircraft fires at target: false holds fire (nose not on it yet); true counts the launch. */
export function lineUpFire(u, target) {
  if (!noseOn(u, target)) return false;
  if (u.heliHold && u.heliHold.t === target.id) u.heliHold.shots++;
  return true;
}

function releaseHold(u) {
  const h = u.heliHold;
  // still flying to the firing spot: drop that leg, so the order's own pattern is flown again
  if (u.goal && Math.abs(u.goal.x - h.x) < 1e-6 && Math.abs(u.goal.z - h.z) < 1e-6) { u.path = []; u.goal = null; }
  u.heliHold = undefined;
}

/** One tick of a line-up aircraft's engagement (airStep). Returns true while it is engaging (its flight is handled). */
function lineUpStep(game, u, d, o) {
  const h = u.heliHold;
  let t = null;
  if (u.fuel > 0 && u.mode !== 'move' && !u.bingo && o?.kind !== 'return' && o?.kind !== 'strike') {
    const id = u.attack || u.target;
    t = id ? game.units.get(id) || game.buildings.get(id) : null;
    if (t && (!(t.hp > 0) || t.inside || t.isUnit && ACTION_UNITS[t.type]?.air || !game.hostile(u.owner, t.owner) || !game.sees(game.civs[u.owner], t))) t = null;
    // lost from sight for a moment (smoke, a flicker at the edge of vision): hold the spot for LINE_UP.grace seconds
    // without firing, instead of turning away into the order's circuit and back
    if (!t && h) {
      const v = game.units.get(h.t) || game.buildings.get(h.t);
      if (v?.hp > 0 && !v.inside && game.hostile(u.owner, v.owner) && !game.sees(game.civs[u.owner], v)) {
        if (h.lost < 0) h.lost = game.time;
        if (game.time - h.lost < LINE_UP.grace) return true;
      }
    }
  }
  if (!t) { if (h) releaseHold(u); return false; }
  if (h) h.lost = -1;
  const R = d.range * LINE_UP.standoff;
  let need = !h || h.t !== t.id, swing = 0;
  if (!need) {
    if (Math.abs(distance(h, t) - R) > LINE_UP.band) need = true;   // the target moved off: line up again
    else if (h.shots >= LINE_UP.jink && !u.goal) { need = true; swing = LINE_UP.sidestep * h.side; }   // a sidestep between salvos
  }
  if (!need) return true;
  // the firing spot: on the helicopter's own side of the target (swung round for a sidestep), at the standoff
  const a = Math.atan2(dxBetween(t.x, u.x), u.z - t.z) + swing;
  const p = onMap(game, d, { x: t.x + Math.sin(a) * R, z: t.z + Math.cos(a) * R });
  if (!p || overRidge(game, d, p)) { if (h) releaseHold(u); return false; }
  const side = h && h.t === t.id ? (swing ? -h.side : h.side) : u.id % 2 ? 1 : -1;
  if (h) { h.x = p.x; h.z = p.z; h.t = t.id; h.shots = 0; h.side = side; }
  else u.heliHold = { x: p.x, z: p.z, t: t.id, shots: 0, side, lost: -1 };
  fly(u, [p]);
  return true;
}

// ------------------------------------------------------------------ per-tick step
/**
 * One aircraft for one tick (called from actionCombat before its weapons). Returns true when the aircraft
 * is on the ground and must not engage this tick.
 */
export function airStep(game, u) {
  const d = ACTION_UNITS[u.type];
  const full = maxFuel(game, u);
  if (u.fuel == null) u.fuel = full;
  if (u.grounded) {
    u.onPad = true;   // the next airborne tick is the take-off (§31 storm hold)
    u.atBase = 1;   // airflight: on its pad, so the climb-out over its base burns nothing until the next check
    const base = game.buildings.get(u.airBase);
    if (!base?.done || base.owner !== u.owner) { u.grounded = false; u.airOrder = null; return true; }
    if (u.altitude < .16) {
      u.hp = Math.min(u.maxHp, u.hp + u.maxHp * .015);
      u.fuel = Math.min(full, u.fuel + full / AIR.refuelTime * DT);
    }
    if (u.fuel >= full) {
      u.bingo = false;
      if (stormy(game, base.tile) || stormGrounds(game, base.tile)) return true;   // storm-bound: no take-off until the storm passes (§31; map events)
      // AI aircraft go back up once serviced: the planner only commands airborne aircraft.
      if (!u.airResume && !game.civs[u.owner]?.human && u.hp >= u.maxHp * .9) u.airResume = { kind: 'orbit', point: { x: base.x, z: base.z } };
      if (u.airResume) relaunch(game, u, base);
    }
    return true;
  }
  if (u.airResume) u.airResume = null;   // ordered off the pad before it finished refuelling
  // §31 weather and relief: one storm-cell lookup and one elevation read at the aircraft's own hex
  const storm = stormy(game, u.tile);
  // map events (2026-12-22): a storm event grounds aircraft under it: none takes off, and those flying in it turn for
  // home (landing is allowed under it: the aircraft is grounded, which is the point) and stay down until it passes
  const grounds = (u.onPad || (game.tickN + u.id) % 5 === 3) && stormGrounds(game, u.tile);
  if (grounds && !u.onPad && u.airOrder?.kind !== 'return') {
    if (game.civs[u.owner]?.human && stormNoteDue(game, u.owner)) game.notify(u.owner, `${d.name} turns back: the storm grounds aircraft here.`, { kind: 'warning', tile: u.tile, level: 'minor' });
    returnToBase(game, u, null);
  }
  if (u.onPad && (storm || grounds)) {
    // ordered off the pad under a storm: hold on the ground, order kept, until it passes
    const x = wrapX(u.x - u.vx * DT), z = u.z - u.vz * DT, t = tileAt(x, z);
    if (t >= 0) { u.x = x; u.z = z; u.tile = t; }
    u.vx = u.vz = 0; u.altitude = .045;
    if (!u.stormHeld && game.civs[u.owner]?.human) game.notify(u.owner, `${d.name} is grounded by a storm and will take off when it passes.`, { kind: 'warning', tile: u.tile, level: 'minor' });
    u.stormHeld = true;
    return true;
  }
  u.stormHeld = false; u.onPad = false;
  const ridge = lowFlyer(d) && game.world.elev[u.tile] > AIR_WEATHER.ridge;
  const pace = (storm ? AIR_WEATHER.stormPace : 1) * (ridge ? AIR_WEATHER.ridgePace : 1);
  if (pace < 1 && (u.vx || u.vz)) {
    const k = 1 - pace;
    const x = wrapX(u.x - u.vx * DT * k), z = u.z - u.vz * DT * k, t = tileAt(x, z);
    if (t >= 0) { u.x = x; u.z = z; u.tile = t; u.vx *= pace; u.vz *= pace; }
  }
  // 2026-12-23 (the user: "remove the fuel system from the suicide drones"): one-way drones never burn fuel, never
  // turn for home on fuel and never limp dry; they fly until they strike or are shot down.
  if (d.kamikaze) u.fuel = full;
  // burn (airflight: none over its own base; the check is staggered, every 5th tick, and on the pad it is at base, so a take-off starts there)
  if ((game.tickN + u.id) % 5 === 1) u.atBase = overOwnBase(game, u) ? 1 : 0;
  const wasDry = u.fuel <= 0;
  if (!d.kamikaze && !u.atBase) u.fuel = Math.max(0, u.fuel - DT * (storm ? AIR_WEATHER.stormBurn : 1) * (ridge ? AIR_WEATHER.ridgeBurn : 1));
  const order = u.airOrder;
  if (u.fuel <= 0) {
    // limping: undo part of this tick's movement so the aircraft crawls at minimum speed
    const k = 1 - AIR.dryPace;
    const x = wrapX(u.x - u.vx * DT * k), z = u.z - u.vz * DT * k, t = tileAt(x, z);
    if (t >= 0) { u.x = x; u.z = z; u.tile = t; u.vx *= AIR.dryPace; u.vz *= AIR.dryPace; }
    if (!wasDry) {
      u.target = 0;
      if (game.civs[u.owner]?.human) game.notify(u.owner, `${d.name} is out of fuel and limping home.`, { kind: 'warning', tile: u.tile, level: 'minor' });
    }
    if (order?.kind !== 'return' && (game.tickN + u.id) % 10 === 0) returnToBase(game, u, resumeOf(game, u));
  } else if (!d.kamikaze && order?.kind !== 'return' && !u.bingo && (game.tickN + u.id) % 5 === 0) {
    const base = nearestRefuel(game, u);
    if (base && u.fuel <= distance(u, base) / airSpeed(game, u) + AIR.reserve) {
      u.bingo = true;
      returnToBase(game, u, resumeOf(game, u));
    }
  }
  if (u.airOrder && (game.tickN + u.id) % 5 === 2) missionScan(game, u, d, u.airOrder);
  const current = u.airOrder;
  if ((u.heliHold || u.attack || u.target) && linesUp(u) && lineUpStep(game, u, d, current)) return false;   // fb/heli: hovering to line up its shots
  if (u.goal) {
    // queue the next lap before the last point is reached, so the aircraft never pauses between laps
    if (u.path.length === 1 && current && (current.kind === 'route' || current.point && !['strike', 'return'].includes(current.kind))
      && distance(u, u.path[0]) < airSpeed(game, u) * .5) {
      const here = { ...u, ...u.path[0] };
      const lap = current.kind === 'route' ? routePath(game, here, current.route, current) : stationPath(game, here, current.point, current.kind, current);
      const next = lap.filter((p) => distance(p, here) > .3);
      if (next.length) { u.path.push(...next); u.goal = u.path[u.path.length - 1]; }
    }
    return false;
  }
  if (!current) {
    if (u.orders.length) return false;
    const target = u.attack && (game.units.get(u.attack) || game.buildings.get(u.attack));
    if (target?.hp > 0) { fly(u, strafePath(game, u, target)); return false; }
    // nothing to do: never hover in place, orbit the spot instead
    u.airOrder = { kind: 'orbit', point: { x: u.x, z: u.z }, phase: 0 };
    fly(u, stationPath(game, u, u.airOrder.point, 'orbit', u.airOrder));
    return false;
  }
  // the Warthog has no bombs: a strike order becomes a gun run (strafing passes, actionFlight.js) over the point
  // (R14: a Strike is one pass, then home: the gun run is flagged once)
  if (current.kind === 'strike' && d.strafe) { current.kind = 'gun_run'; current.once = true; }
  // R34: the bomber flies its strike as a rolling bomb run on a fixed line (actionFlight.attackRuns), not a drop on arrival
  if (current.kind === 'strike' && u.type === 'bomber') fly(u, stationPath(game, u, current.point, 'orbit', current));
  else if (current.kind === 'strike') {
    if (u.fuel <= 0) return false;
    game.bombard(u, current.point);
    u.airOrder = null;
    if (u.type === 'oneway_drone') { game.units.delete(u.id); return true; }
    returnToBase(game, u);
  } else if (current.kind === 'return') {
    const base = game.buildings.get(current.base);
    if (!base?.done || base.owner !== u.owner) returnToBase(game, u, current.resume);
    else if (stormy(game, base.tile) && u.fuel > AIR.reserve) {
      // §31: no landing under a storm. Divert to a clear base, or hold off in an orbit until it passes
      // (an aircraft down to its fuel reserve makes an emergency landing anyway).
      const other = nearestRefuel(game, u);
      if (other && other.id !== base.id && !stormy(game, other.tile)) returnToBase(game, u, current.resume);
      else { u.airOrder = { kind: 'orbit', point: { x: base.x, z: base.z }, phase: 0 }; u.bingo = false; }
    } else {
      u.grounded = true; u.airBase = base.id; u.airOrder = null; u.target = 0; u.attack = null;
      u.airResume = current.resume || null;
      rearmCountermeasures(u);   // aircombat 2026-12-28: a full flare and chaff dispenser again (countermeasures.js)
      // R14/R34: out of attack passes, it rearms on the ground: the service takes at least AIR.rearm seconds
      if (u.airRuns) { u.airRuns = 0; u.fuel = Math.min(u.fuel, full * (1 - AIR.rearm / AIR.refuelTime)); }
    }
  } else if (current.kind === 'route') fly(u, routePath(game, u, current.route, current));
  else if (current.point) fly(u, stationPath(game, u, current.point, current.kind, current));
  return false;
}

// R14: Attack and area-Patrol orders pick their targets here (every 5th tick per aircraft, one spatial query at most).
// Attack: hold the ordered target (u.attack) until it dies or is lost from sight, then orbit where it was. Patrol with a
// radius: engage hostile ground forces that enter the circle, and let go of any that leave it. Jets fly their passes on
// u.attack (actionFlight.attackRuns; the Warthog searches the circle itself), helicopters and drones chase it in range.
const scanNear = [];
function missionScan(game, u, d, o) {
  if (o.kind === 'attack') {
    const t = game.units.get(o.target) || game.buildings.get(o.target);
    if (!(t?.hp > 0) || !game.sees(game.civs[u.owner], t)) {
      if (u.attack === o.target) { u.attack = null; u.target = 0; }
      u.airOrder = { kind: 'orbit', point: { x: o.point.x, z: o.point.z }, phase: 0 };
      return;
    }
    o.point.x = t.x; o.point.z = t.z;
    if (u.fuel > 0) u.attack = t.id;
    return;
  }
  if (o.kind === 'escort' && !escortFollow(game, u, o)) return;
  if (o.kind !== 'patrol' && o.kind !== 'escort' || !o.radius || !o.point || !d.weapon || d.kamikaze || d.oneWay) return;   // the action defs carry kamikaze (oneWay was never set)
  let held = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
  if (held && (!(held.hp > 0) || distance(held, o.point) > o.radius + 1.5)) { u.attack = null; u.target = 0; held = null; }
  if (held || d.strafe || d.dogfight || u.fuel <= 0) return;   // the fighter jet hunts aircraft itself (airSuperiority.js)
  const civ = game.civs[u.owner];
  let best = null, score = Infinity;
  for (const v of game.targets.query(o.point.x, o.point.z, o.radius, scanNear)) {
    if (!(v.hp > 0) || v.inside || !game.hostile(u.owner, v.owner) || !game.sees(civ, v)) continue;
    if (v.isUnit && ACTION_UNITS[v.type]?.air) continue;
    if (!v.isUnit && u.type !== 'bomber' && !ACTION_BUILDINGS[v.type]?.attack) continue;   // gunships hit defenses, not sheds
    const sc = distance(u, v) - (u.type === 'bomber' && !v.isUnit ? 1.5 : 0);
    if (sc < score) { score = sc; best = v; }
  }
  if (best) u.attack = best.id;
}

// airctl 2026-12-28 (user: "There needs to be a better way to select air troops and control them"): an escort flies over
// a friendly ground unit wherever it goes. Every 5th tick (missionScan) its point follows the unit; jets fly their oval
// round that point by guidance (actionFlight reads the order's point live), helicopters and drones re-centre their
// circuit once the unit has moved off it. Hostile ground forces within the order's radius of the unit are engaged like an
// area patrol's. The unit lost (dead, or no longer friendly): the aircraft orbit where it was last. False ends the scan.
function escortFollow(game, u, o) {
  const v = game.units.get(o.unit);
  if (!(v?.hp > 0) || !game.allied(u.owner, v.owner)) {
    if (u.attack) { u.attack = null; u.target = 0; }
    u.airOrder = { kind: 'orbit', point: { x: o.point.x, z: o.point.z }, phase: 0 };
    return false;
  }
  o.point.x = v.x; o.point.z = v.z;
  if (!FIXED_WING.has(u.type) && u.goal && !u.heliHold && distance(u.goal, o.point) > AIR.escortRepath) { u.path = []; u.goal = null; }
  return true;
}

// ------------------------------------------------------------------ commands
/** Clamp a waypoint to the patrol range of the refuelling base nearest to it. */
function clampToRange(game, u, p) {
  const base = nearestRefuel(game, u, p);
  if (!base) return { point: p, clamped: false };
  const range = patrolRange(game, u), dx = dxBetween(base.x, p.x), dz = p.z - base.z, l = Math.hypot(dx, dz);
  if (l <= range) return { point: p, clamped: false };
  const k = range / l;
  const q = onMap(game, ACTION_UNITS[u.type], { x: base.x + dx * k, z: base.z + dz * k });
  return { point: q || p, clamped: true };
}

/**
 * {c:'patrol', units, points:[{x,z},...] (1-8)} - selected aircraft fly a looping patrol through the waypoints
 * (one waypoint: a station orbit around it), refuelling on their own and resuming. Waypoints beyond fuel range
 * are pulled in toward the nearest base. Reply: {patrol, waypoints, clamped, range, note?}.
 */
export function patrolCommand(game, civ, group, cmd) {
  const air = group.filter((u) => ACTION_UNITS[u.type].air && u.type !== 'oneway_drone');
  if (!air.length) return { error: group.some((u) => u.type === 'oneway_drone') ? 'One-way drones cannot patrol.' : 'Select aircraft to patrol.' };
  const raw = Array.isArray(cmd.points) ? cmd.points.slice(0, AIR.maxWaypoints) : [cmd.point || null];
  const asked = raw.map((p, i) => game.point(p, i === 0 && !Array.isArray(cmd.points) ? cmd.tile : undefined)).filter(Boolean);
  if (!asked.length) return { error: 'Choose patrol waypoints.' };
  // §31: low flyers cannot hold station over high mountains; storms are allowed, with a warning
  const low = air.some((u) => lowFlyer(ACTION_UNITS[u.type]));
  const points = asked.filter((p) => !air.some((u) => overRidge(game, ACTION_UNITS[u.type], p)));
  if (!points.length) return { error: low ? 'Helicopters and drones cannot patrol over high mountains: choose lower ground.' : 'Choose patrol waypoints.' };
  const dropped = asked.length - points.length;
  const stormNote = points.some((p) => stormy(game, tileAt(wrapX(p.x), p.z))) ? 'A storm covers part of that patrol: aircraft there fly slower and burn more fuel.' : null;
  let patrol = 0, clamped = 0, range = Infinity, shown = null;
  for (const u of air) {
    let n = 0;
    const route = points.map((p) => { const c = clampToRange(game, u, p); if (c.clamped) n++; return c.point; });
    const result = moveGroup(game, [u], route[0], { mode: 'assault' });
    if (result.error) continue;
    u.airOrder = { kind: 'route', route, leg: 0, phase: 0 };
    u.airResume = null; u.bingo = false;
    clamped = Math.max(clamped, n);
    const r = patrolRange(game, u);
    if (r < range) { range = r; shown = route; }
    patrol++;
  }
  if (!patrol) return { error: 'No selected aircraft can fly that patrol.' };
  const out = { patrol, waypoints: points.length, clamped, range: Math.round(range * 10) / 10,
    route: shown.map((p) => [Math.round(p.x * 100) / 100, Math.round(p.z * 100) / 100]),
    ...(dropped ? { dropped } : {}) };
  const notes = [clamped ? `${clamped} waypoint${clamped > 1 ? 's' : ''} pulled back within fuel range.` : null,
    dropped ? `${dropped} waypoint${dropped > 1 ? 's' : ''} over high mountains skipped.` : null, stormNote].filter(Boolean);
  if (notes.length) out.note = notes.join(' ');
  // the worker sends only `reply` back to the client
  return { ...out, reply: { t: 'ack', patrol: out } };
}

/**
 * R14 Attack: {c:'airMission', mission:'attack', units, target?, point?} - the aircraft engage one hostile ground target
 * (the given id, else the nearest visible one within 1.6 of the point) until it dies or their attack passes run out
 * (AIR_RUNS: then they land, rearm and come back to it). One-way drones dive into it. Reply: {attacking, target}.
 */
export function airAttack(game, civ, air, cmd, p) {
  let t = Number.isInteger(cmd.target) ? game.units.get(cmd.target) || game.buildings.get(cmd.target) : null;
  // 2026-12-19: fighter jets (def.dogfight) engage aircraft; with jets selected an aircraft near the click is preferred
  const jets = air.some((u) => ACTION_UNITS[u.type].dogfight);
  if (!t && p) {
    let best = Infinity;
    for (const v of game.targets.query(p.x, p.z, 1.6, scanNear)) {
      const flying = v.isUnit && ACTION_UNITS[v.type]?.air;
      if (!(v.hp > 0) || v.inside || !game.hostile(civ.id, v.owner) || !game.sees(civ, v) || flying && (!jets || v.grounded)) continue;
      const sc = distance(p, v) + (v.isUnit ? 0 : .6) - (flying ? 1 : 0);
      if (sc < best) { best = sc; t = v; }
    }
  }
  if (!(t?.hp > 0) || !game.hostile(civ.id, t.owner) || !game.sees(civ, t)) return { error: 'Click a visible enemy to attack.', code: 'no_target' };
  const aircraft = t.isUnit && ACTION_UNITS[t.type]?.air;
  if (aircraft && !jets) return { error: 'Only fighter jets can engage other aircraft: air defense answers them.', code: 'cannot_engage' };
  let attacking = 0;
  for (const u of air) {
    const d = ACTION_UNITS[u.type];
    if (!d.weapon || u.grounded && !game.buildings.get(u.airBase) || aircraft && !d.dogfight) continue;
    const result = moveGroup(game, [u], { x: t.x, z: t.z }, { mode: 'assault' });
    if (result.error) continue;
    u.run = null; u.airResume = null; u.bingo = false;
    if (d.kamikaze || d.oneWay) { u.airOrder = { kind: 'strike', point: { x: t.x, z: t.z }, phase: 0 }; u.attack = null; }
    else { u.airOrder = { kind: 'attack', target: t.id, point: { x: t.x, z: t.z }, phase: 0 }; u.attack = t.id; }
    attacking++;
  }
  return attacking ? { attacking, target: t.id } : { error: 'Selected aircraft cannot attack that.', code: 'cannot_engage' };
}

/**
 * airctl 2026-12-28 Escort: {c:'airMission', mission:'escort', units, target?, point?, radius?} - the aircraft cover one
 * friendly ground unit (the given id, else the nearest own or allied ground unit within 1.6 of the point): they fly over
 * it wherever it goes and engage hostile ground forces within the radius of it (AIR.escortRadius; fighter jets hunt
 * aircraft there), refuelling and rearming on their own and coming back to it. The unit lost, they orbit where it was.
 * One-way drones cannot escort. Reply: {escorting, target, radius}.
 */
export function airEscort(game, civ, air, cmd, p) {
  let t = Number.isInteger(cmd.target) ? game.units.get(cmd.target) : null;
  const ok = (v) => v?.hp > 0 && !v.inside && game.allied(civ.id, v.owner) && !ACTION_UNITS[v.type]?.air;
  if (!ok(t)) t = null;
  if (!t && p) {
    let best = Infinity;
    for (const v of game.movers.query(p.x, p.z, 1.6, scanNear)) {
      if (!ok(v)) continue;
      const sc = distance(p, v) + (v.owner === civ.id ? 0 : .3);
      if (sc < best) { best = sc; t = v; }
    }
  }
  if (!t) return { error: 'Click one of your ground units (or an ally\'s) to escort.', code: 'no_target' };
  const r = Math.max(1.5, Math.min(AIR.maxPatrolRadius, Number(cmd.radius) > 0 ? Number(cmd.radius) : AIR.escortRadius));
  let escorting = 0;
  for (const u of air) {
    const d = ACTION_UNITS[u.type];
    if (d.kamikaze || d.oneWay || u.grounded && !game.buildings.get(u.airBase)) continue;
    const result = moveGroup(game, [u], { x: t.x, z: t.z }, { mode: 'assault' });
    if (result.error) continue;
    u.airOrder = { kind: 'escort', unit: t.id, point: { x: t.x, z: t.z }, radius: r, phase: 0 };
    u.attack = null; u.run = null; u.airResume = null; u.bingo = false;
    escorting++;
  }
  if (!escorting) return { error: air.some((u) => ACTION_UNITS[u.type].kamikaze) ? 'One-way drones cannot escort.' : 'Selected aircraft cannot escort.', code: 'cannot_engage' };
  return { escorting, target: t.id, radius: Math.round(r * 10) / 10 };
}

/**
 * R14 Patrol (area): {c:'airMission', mission:'patrol', units, point, radius} - the aircraft hold station over the circle
 * and engage hostile ground forces that enter it (missionScan; the Warthog with acquireGround), refuelling and rearming
 * on their own and coming back. The centre is pulled within fuel range like a patrol waypoint. Reply: {patrol:{patrol,
 * radius, clamped, route:[[x,z]]}}.
 */
export function areaPatrol(game, civ, group, p, radius) {
  const air = group.filter((u) => ACTION_UNITS[u.type].air && !ACTION_UNITS[u.type].kamikaze && !ACTION_UNITS[u.type].oneWay);
  if (!air.length) return { error: 'Select aircraft to patrol.', code: 'no_aircraft' };
  if (air.some((u) => overRidge(game, ACTION_UNITS[u.type], p))) return { error: 'Helicopters and drones cannot patrol over high mountains: choose lower ground.', code: 'ridge' };
  const r = Math.max(1.5, Math.min(AIR.maxPatrolRadius, radius || AIR.patrolRadius));
  let patrol = 0, clamped = 0, shown = p;
  for (const u of air) {
    const c = clampToRange(game, u, p);
    const result = moveGroup(game, [u], c.point, { mode: 'assault' });
    if (result.error) continue;
    u.airOrder = { kind: 'patrol', point: { x: c.point.x, z: c.point.z }, radius: r, phase: 0 };
    u.attack = null; u.run = null; u.airResume = null; u.bingo = false;
    if (c.clamped) { clamped++; shown = c.point; }
    patrol++;
  }
  if (!patrol) return { error: 'No selected aircraft can fly that patrol.', code: 'cannot_engage' };
  const out = { patrol, radius: Math.round(r * 10) / 10, clamped, route: [[Math.round(shown.x * 100) / 100, Math.round(shown.z * 100) / 100]] };
  if (clamped) out.note = 'Patrol area pulled back within fuel range.';
  return { ...out, reply: { t: 'ack', patrol: out } };
}

/**
 * The snapshot's air array: [state, fuel 0-255, radius x 10, mission index, mission tile, mission unit, route length].
 * Fuel is owner-only (-1 otherwise). airctl 2026-12-28: slot 2 carries an area patrol's or escort's radius (x 10, 0 when
 * none) and slot 5 the escorted unit (escort) or the target (attack), -1 when none, so the client can draw the order.
 */
// aircombat (2026-12-28): a bomber's bombing run on the wire, in the air array's slots 2 and 5 (radius and unit are a
// patrol's and an escort's; a bomber flies neither while it bombs). Slot 2: -(1 + heading in mrad [0, 6283] + 10000 while
// the bay is open on the run); slot 5: -(2 + round(x * 10) * 8192 + round(z * 10)), the run's aim point. Others see slot 2
// only while the bay is open (the doors are visible), never the aim. 0 / -1: no run. The client draws the run line, the
// release point and the stick's footprint for its own bomber (Commander.AirWing.cs), and the open bay for all.
function bombRunSlots(u, own) {
  if (u.type !== 'bomber' || u.grounded) return null;
  const run = u.run, o = u.airOrder;
  const h = run ? run.h : o && (o.kind === 'strike' || o.kind === 'attack') ? o.h : null;
  if (h == null) return null;
  const open = !!run && run.phase === 'run' && run.drop < BOMB_MARKS.length;
  if (!own && !open) return null;
  const code = -(1 + Math.round(((h % TAU) + TAU) % TAU * 1000) % 6284 + (open ? 10000 : 0));
  const ax = run ? run.tx : o?.point?.x, az = run ? run.tz : o?.point?.z;
  return [code, own && ax != null ? -(2 + Math.max(0, Math.round(ax * 10)) * 8192 + Math.max(0, Math.min(8191, Math.round(az * 10)))) : -1];
}

export function airWire(u, own, game = null) {
  const bomb = u.type === 'bomber' ? bombRunSlots(u, own) : null;
  if (!own) return [u.grounded ? AIR_STATE.grounded : AIR_STATE.airborne, -1, bomb ? bomb[0] : 0, -1, -1, -1, 0];
  if (ACTION_UNITS[u.type]?.kamikaze) { const o = u.airOrder, p = o?.point; return [u.grounded ? AIR_STATE.grounded : AIR_STATE.airborne, -1, 0, o ? AIR_MISSIONS.indexOf(o.kind) : -1, p ? tileAt(p.x, p.z) : -1, -1, 0]; }   // no fuel on one-way drones (-1: no fuel row)
  const full = maxFuel(game, u) || 1;
  const fuel = Math.round(255 * Math.max(0, Math.min(1, fuelOf(u, game) / full)));
  const o = u.airOrder;
  const state = u.grounded ? fuel < 255 ? AIR_STATE.refuelling : AIR_STATE.grounded
    : fuel <= 0 ? AIR_STATE.dry : o?.kind === 'return' ? AIR_STATE.returning : AIR_STATE.airborne;
  const point = o?.kind === 'route' ? o.route[0] : o?.point;
  const radius = o?.radius && (o.kind === 'patrol' || o.kind === 'escort') ? Math.round(o.radius * 10) : 0;
  const unit = o?.kind === 'escort' ? o.unit : o?.kind === 'attack' ? o.target : -1;
  return [state, fuel, bomb ? bomb[0] : radius, o ? AIR_MISSIONS.indexOf(o.kind) : -1, point ? tileAt(point.x, point.z) : -1, bomb ? bomb[1] : unit ?? -1, o?.kind === 'route' ? o.route.length : 0];
}

// ------------------------------------------------------------------ flak
/**
 * A flak volley bursting at altitude around an aircraft. Event:
 * {k:'flak', a, b, s, t, w, bx, bz, y, p:[dx,dy,dz,...], o} - (bx, y, bz) is the burst centre in map units
 * (y = altitude above ground), p the puff offsets from it, o 'hit' or 'miss'.
 */
export function flakBurst(game, shooter, target, point, weapon, hit) {
  const y = target?.isUnit && ACTION_UNITS[target.type]?.air ? Math.max(.3, target.altitude || 1.2) : 1.6;
  // 2026-12-19 (user: "have it fire more airbursts to look cooler"): twice the shell bursts per volley (cosmetic only)
  const n = Math.max(6, Math.min(10, (WEAPONS[weapon]?.burst || 4) * 2)), p = [];
  for (let k = 0; k < n; k++) {
    const close = hit && k === 0, spread = close ? .1 : .6;
    const r = (x) => Math.round((hash(game.tickN, shooter.id * 7 + k, x) - .5) * 2 * spread * 100) / 100;
    p.push(r(1), Math.round(r(2) * 50) / 100, r(3));
  }
  emit(game, { k: 'flak', a: shooter.tile, b: tileAt(point.x, point.z), s: shooter.id, t: target?.id || 0,
    w: WEAPON_KEYS.indexOf(weapon), bx: Math.round(point.x * 1000) / 1000, bz: Math.round(point.z * 1000) / 1000, y: Math.round(y * 100) / 100, p, o: hit ? 'hit' : 'miss' });
}

/** Whether this headquarters has built-in AA: its city defenses were upgraded (B sets site.cityAA / b.cityAA, or a perimeter piece reaches level 2). */
export function cityHasAA(game, b) {
  if (b.type !== 'town' || !b.done) return false;
  if (b.cityAA) return true;
  const site = game.siteById?.get(b.site);
  // 2026-11-20 (BASE_MENU_REWORK.md §6): an anti-air perimeter turret at level 2+, or the centre turret's airburst fuze
  return site?.cityAA === true || cityAA(site, game);
}
