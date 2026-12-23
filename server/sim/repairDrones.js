// 2026-12-23 (user: "Remove supply trucks from the game, replace them with something else" -> a Repair Drone Team).
//
// The Repair Drone Team (ACTION_UNITS.repair_drone_team) is a three-man infantry team from the Heavy Weapons Facility: a
// controller with a tablet and two men with the launch case. It launches a quadcopter (ACTION_UNITS.repair_drone, one per
// team; two or three with the Drone Bay line) onto a damaged friendly vehicle, grounded aircraft or structure within its
// leash, flies there, hovers over it welding (REPAIR_DRONE.rate HP/s, the Fast Welder line x1.35 / x1.7) and flies on to
// the next hurt target or back to the team, where it lands and is stowed.
//
// The drone is an ordinary unit on the wire (an aircraft of type 'repair_drone', so the client draws it in the air with
// no protocol change) but flies its own simple kinematic model here (droneFly, called by actionOrders.unitMotion every
// tick instead of actionFlight) and has no air mission, fuel or weapon (actionCombat skips def.drone). Its definition is
// auto (def.auto, like the base engineers'): no player or AI order reaches it (actionGame.command, actionAI), it is not
// counted against the troop limit and the AI never drafts it. (It is not u.auto: that marks a base engineer.) It is fragile:
// small arms hit it at REPAIR_DRONE.smallArms (actionCombat.weaponVs; other aircraft take 4-30 %), anti-aircraft fire at
// def.aaVulnerable; shot down, the team relaunches after REPAIR_DRONE.relaunch s (the Drone Bay line: 15 s).
//
// Per-unit state (unitShape.js): the team's u.drones (ids of its drones aloft) and u.droneReady (relaunch time); the
// drone's u.droneOf (its team), u.droneJob (the target it works on) and u.assisting (welding: wire flag 256, the spark FX).
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { makeUnit } from './unitShape.js';
import { DT } from './constants.js';
import { unitHp } from './matchRules.js';

//  leash      reach from the team within which targets are taken (map units; the Long-Range Link line: 8 / 10 / 12)
//  rate       HP per second welded onto one target (the support truck: 39 HP every 28 s to up to 4 targets near it)
//  relaunch   seconds before a team launches again after its drone was shot down (also the first launch after a reload)
//  speed      cruise speed (map units / s); climb: altitude change per second
//  cruise     flight altitude; hoverUnit / hoverBuilding: over a vehicle / a structure while welding
//  reach      horizontal distance from the target at which it welds
//  smallArms  effectiveness of rifles, carbines and machine guns against it (actionCombat.weaponVs)
//  scan       the team looks for work every `scan` ticks
export const REPAIR_DRONE = { leash: 6, rate: 5, relaunch: 25, speed: 2.6, climb: .9, cruise: 1.05, hoverUnit: .62, hoverBuilding: 1.0,
  reach: .32, smallArms: .5, scan: 9 };

const SCAN = [];
/** Drones a team may have aloft (the Drone Bay line). */
const bay = (team) => team.mods?.bay?.drones || 1;
/** The team's leash (the Long-Range Link line). */
export const leashOf = (team) => team.mods?.leash || REPAIR_DRONE.leash;
const weldOf = (team) => team.mods?.weld || null;

/** True when v is something a drone of `team` can repair: a hurt allied vehicle, grounded aircraft or finished structure. */
function repairable(game, team, v, medic) {
  if (!v || v.hp <= 0 || v.hp >= v.maxHp - .5 || !game.allied(team.owner, v.owner)) return false;
  if (!v.isUnit) return !!v.done;
  const d = ACTION_UNITS[v.type];
  if (!d || d.drone || v.inside) return false;
  if (d.air) return !!v.grounded || (v.altitude || 0) < .12;
  return d.move !== 'infantry' || !!medic && !d.auto && d.cat !== 'horde';
}

/** The most hurt repairable target within the team's leash that no other drone of the team is working on, or null. */
function pickTarget(game, team) {
  const leash = leashOf(team), medic = weldOf(team)?.men;
  let best = null, frac = Infinity;
  for (const v of game.targets.query(team.x, team.z, leash, SCAN)) {
    if (!repairable(game, team, v, medic) || distance(team, v) > leash) continue;
    if (team.drones?.some((id) => game.units.get(id)?.droneJob === v.id)) continue;
    const f = v.hp / v.maxHp;
    if (f < frac || f === frac && v.id < best.id) { frac = f; best = v; }
  }
  return best;
}

/**
 * The team's side (actionUnitUpgrades.upgradeStep, every 3 ticks): forget drones that are gone (shot down: the relaunch
 * cooldown starts) and launch one when there is work within the leash and a drone free.
 */
export function droneTeamStep(game, team) {
  const list = team.drones || (team.drones = []);
  let lost = false;
  for (let i = list.length - 1; i >= 0; i--) {
    const v = game.units.get(list[i]);
    if (!v || v.hp <= 0 || v.droneOf !== team.id) { list.splice(i, 1); lost = true; }
  }
  if (lost) team.droneReady = game.time + (team.mods?.bay?.relaunch || REPAIR_DRONE.relaunch);
  team.abilityReady = Math.max(team.droneReady || 0, 0);   // the HUD's cooldown (extra[5])
  if (team.inside || list.length >= bay(team) || (team.droneReady || 0) > game.time || (game.tickN + team.id) % REPAIR_DRONE.scan >= 3) return;
  const t = pickTarget(game, team);
  if (t) launch(game, team, t);
}

function launch(game, team, target) {
  const d = ACTION_UNITS.repair_drone, rotors = team.mods?.rotors;
  const hp = Math.max(1, Math.round(unitHp(d) * (rotors?.hp || 1)));
  const u = makeUnit({ id: game.id_(), owner: team.owner, type: 'repair_drone', isUnit: true, x: team.x, z: team.z, tile: team.tile,
    yaw: Math.atan2(dxBetween(team.x, target.x), target.z - team.z), vx: 0, vz: 0, speed: 0, hp, maxHp: hp, radius: d.radius,
    mode: 'guard', goal: null, path: [], orders: [], lastCombat: -999, readyAt: 0, abilityReady: 0, abilityUntil: 0, blocked: 0,
    target: 0, kills: 0, altitude: .05, airBase: 0, grounded: false, formation: 0, droneOf: team.id, droneJob: target.id });
  if (rotors?.res) u.mods = { kit: 0, tier: 0, res: { ...rotors.res } };
  game.units.set(u.id, u);
  team.drones.push(u.id);
  if (game.time > 0) team.lastLaunch = game.time;
}

/**
 * One tick of a drone's flight (actionOrders.unitMotion, in place of actionFlight): to its target, hover and weld, on to
 * the next one, or home to the team and stowed. A drone whose team is gone falls out of the sky.
 */
export function droneFly(game, u) {
  const team = game.units.get(u.droneOf);
  if (!team || team.hp <= 0) { u.hp = 0; game.units.delete(u.id); return; }
  let t = u.droneJob ? game.units.get(u.droneJob) || game.buildings.get(u.droneJob) : null;
  const weld = weldOf(team), leash = leashOf(team) + 1;
  if (t && (!repairable(game, team, t, weld?.men) || distance(team, t) > leash)) t = null;
  if (!t && (game.tickN + u.id) % 6 === 0) t = pickTarget(game, team);
  u.droneJob = t ? t.id : 0;
  const goal = t || team;
  const dx = dxBetween(u.x, goal.x), dz = goal.z - u.z, dist = Math.hypot(dx, dz);
  const reach = t ? REPAIR_DRONE.reach + (t.isUnit ? 0 : Math.min(.4, (t.radius || .4) * .3)) : .12;
  const welding = !!t && dist <= reach + .05;
  // altitude: cruise on the way, down to the hover height over the target, down onto the team to land
  const want = welding ? t.isUnit ? REPAIR_DRONE.hoverUnit : REPAIR_DRONE.hoverBuilding : !t && dist < .6 ? .05 : REPAIR_DRONE.cruise;
  const step = REPAIR_DRONE.climb * DT;
  u.altitude = (u.altitude || 0) + Math.max(-step, Math.min(step, want - (u.altitude || 0)));
  if (dist > reach) {
    const sp = Math.min(REPAIR_DRONE.speed, (dist - reach) / DT + .2) * Math.min(1, .35 + (u.altitude || 0));
    u.vx = dx / dist * sp; u.vz = dz / dist * sp; u.speed = sp;
    u.x = wrapX(u.x + u.vx * DT); u.z += u.vz * DT; u.tile = tileAt(u.x, u.z);
    u.yaw = Math.atan2(dx, dz);
  } else { u.vx = u.vz = u.speed = 0; if (t) u.yaw = Math.atan2(dxBetween(u.x, t.x) || 1e-6, t.z - u.z); }
  u.assisting = welding;
  u.target = welding ? t.id : 0;
  if (welding) {
    t.hp = Math.min(t.maxHp, t.hp + REPAIR_DRONE.rate * (weld?.rate || 1) * DT);
    u.abilityUntil = game.time + .3;
  } else if (!t && dist <= .15 && u.altitude <= .1) {
    // home: landed and stowed (no cooldown)
    game.units.delete(u.id);
    const i = team.drones?.indexOf(u.id) ?? -1;
    if (i >= 0) team.drones.splice(i, 1);
  }
}

/**
 * Saves and replays from before the Repair Drone Team (persist.restoreGame): a Support Truck becomes a Repair Drone Team
 * at the same place with the same health fraction. What was bought for the truck carries over line for line (the team's
 * lines are in the truck's order: Mobile Workshop -> Fast Welder, Ammunition Resupply -> Drone Bay, Smoke Generator ->
 * Hardened Rotors, Armoured Cab -> Long-Range Link), research under way and queues too. Returns the trucks converted.
 */
export function migrateSupplyTrucks(g) {
  let n = 0;
  for (const u of g.units.values()) {
    if (u.type !== 'supply_truck') continue;
    const d = ACTION_UNITS.repair_drone_team, frac = u.maxHp > 0 ? u.hp / u.maxHp : 1;
    u.type = 'repair_drone_team';
    u.mods = undefined;
    u.maxHp = unitHp(d);
    u.hp = Math.max(1, Math.round(u.maxHp * frac));
    u.radius = d.radius;
    u.drones = []; u.droneReady = 0; u.abilityReady = 0;
    n++;
  }
  for (const b of g.buildings.values()) {
    if (b.ug?.supply_truck) { b.ug.repair_drone_team ??= b.ug.supply_truck; delete b.ug.supply_truck; }
    if (b.upg?.kind === 'unit' && b.upg.key === 'supply_truck') b.upg.key = 'repair_drone_team';
    for (const q of b.queues || []) if (q.unit === 'supply_truck') q.unit = 'repair_drone_team';
    if (b.repeat === 'supply_truck') b.repeat = 'repair_drone_team';
    if (b.order) b.order = b.order.map?.((k) => k === 'supply_truck' ? 'repair_drone_team' : k) ?? b.order;
  }
  return n;
}
