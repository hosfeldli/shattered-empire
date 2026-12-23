// R55 (H4, 2026-12-18): the AI's air arm. The AI builds aircraft for about a sixth of its army's value from Tier II and
// flies them as a wing with roles, instead of folding them into the ground operations:
//   Warthogs ('fighter')   patrol the front (they engage ground forces entering the area) and turn on armour columns
//   helicopters            hunt enemy armour that no observed air defence covers
//   bombers                strike the static defences the AI knows of nearest its front (else a massed enemy force)
//   one-way drones         gather, then launch together at one armour or troop cluster
//   recon drones           scout the objective or the least recently seen enemy base
//   fighter jets           hunt enemy aircraft, escort strikes, cover the front (actionAIFighters.js)
// Badly damaged or spent aircraft go home to repair and rearm; aircraft refuel on their own and resume their order.
// Air defence vehicles answer enemy air (buildArmy) and stay with the ground army.
//
// The orders go through `send`, a small adapter: with the air lane's orders (R14: `airMission` 'attack' and area
// 'patrol' with a radius, `AIR_RUNS`) present it uses them; without them it falls back on the older 'strike'
// mission (one pass, then home) for attacks, and the patrol radius is ignored. It detects them at load time, so the
// merge needs no switch-over.
import * as airApi from './actionAir.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { weaponVs } from './weapons.js';
import { enemyGrid, knownDefences } from './actionAIOps.js';
import { fighterContext, fighterTask } from './actionAIFighters.js';

export const AIR_WING = {
  share: [0, 0, .16, .18],   // air's share of the army's value by tier (none before Tier II)
  min: 2, mix: { helicopter: 2, fighter: 1.5, bomber: 1, jet_fighter: .5 },   // (more jets against enemy air: actionAIFighters)
  recheck: 8,         // s: a live task is kept at least this long
  orders: 6,          // aircraft (re)tasked per plan at most
  front: 4,           // patrol circle radius over the front
  hunt: 13,           // armour hunted within this of the front or the aircraft
  covered: 4.5,       // a target within this of an observed air-defence vehicle is covered
  swarm: 3,           // one-way drones launch together once this many are ready
  // 2026-12-19: the lab's one-way drones are held to this share of the army's value (not the air share). fb/aiair: .12 ->
  // .025 with the price of a drone now its share of the flight's (value below): the same drone budget as before
  drones: .025,
  scout: 40,          // s between recon re-tasks
  standoff: 7,        // behaviour pass (2026-12-19): a recon drone watches a base from this far out (sight 10.5), short of its guns
  recon: 180,         // s before a lost recon drone is replaced (71 % of them were shot down, each replaced at once)
  low: .32,           // hp share that sends an aircraft home
  short: .8,          // fb/aiair: under this share of its budget the wing's next airframe is saved for (wingShort)
};

/** Probe hook (tools/ai-air-probe.mjs; off in play): why airPick / the airfield bought nothing, counted by reason. */
export const AIR_DIAG = { on: false, counts: {} };
const why = (r) => { if (AIR_DIAG.on) AIR_DIAG.counts[r] = (AIR_DIAG.counts[r] || 0) + 1; return null; };

const LANE = Array.isArray(airApi.AIR_MISSIONS) && airApi.AIR_MISSIONS.includes('attack');
const RUNS = airApi.AIR_RUNS || null;
const DRONES = new Set(['oneway_drone']);   // (2026-12-19: the strike swarm is gone)
// fb/aiair (2026-12-23): a unit's price is its share of the item's (a one-way drone is one of a flight of five for one price);
// counted at the whole flight's price, each drone weighed five times what it cost, and the lab's drones filled the air share
const value = (t) => ((ACTION_UNITS[t].cost.materials || 0) + (ACTION_UNITS[t].cost.energy || 0)) / (ACTION_UNITS[t].batch || 1);
// fb/aiair: the airfield's share counts the airfield's airframes only; the lab's drones have their own budget (AIR_WING.drones)
const AIRFRAMES = new Set(ACTION_BUILDINGS.airfield.trains.filter((t) => ACTION_UNITS[t]?.air));
const airframe = (t) => AIRFRAMES.has(t);
const isArmour = (v) => ['tracked', 'wheeled'].includes(ACTION_UNITS[v.type]?.move) && ACTION_UNITS[v.type].atk >= 10 && !ACTION_UNITS[v.type].air;

/** The adapter: one air order for a group of the AI's aircraft. kind: patrol | attack | strike | scout | return. */
export function send(game, civ, units, kind, { point = null, radius = AIR_WING.front, target = null } = {}) {
  const ids = units.map((u) => u.id);
  if (!ids.length) return { error: 'none' };
  const at = point || target && { x: target.x, z: target.z };
  if (kind === 'return') return game.command(civ.id, { c: 'airMission', mission: 'return', units: ids });
  if (kind === 'patrol') return game.command(civ.id, { c: 'airMission', mission: 'patrol', units: ids, point: at, radius });
  if (kind === 'attack' && LANE && target?.id != null) return game.command(civ.id, { c: 'airMission', mission: 'attack', units: ids, target: target.id });
  // the older orders: an attack is a strike on the target's position (Warthogs turn it into a gun run)
  return game.command(civ.id, { c: 'airMission', mission: kind === 'scout' ? 'scout' : 'strike', units: ids, point: { x: at.x, z: at.z } });
}

/**
 * What an airfield (or, for drones, the advanced lab: one-way drones and, 2026-12-19, the recon drone) should train
 * next, or null. Air is held to AIR_WING.share of the
 * army's value (at least AIR_WING.min airframes once the army is 10 strong), less while the enemy fields many air
 * defence vehicles. Replaces the count-based cap (18 % of the units) of W2.
 * aicomp (2026-12-21): `mult` (actionAIComposition.weights, per type, from the enemy mix the AI has seen) weights the
 * airframe mix and `lean` (actionAIComposition.airTilt) scales the air share: fewer helicopters against massed AA and
 * autocannons, more against armour; fighter jets against enemy air.
 */
export function airPick(own, count, highest, facility = 'airfield', enemyAA = 0, reconOk = true, mult = null, lean = 1) {
  const tier = Math.min(3, highest);
  let share = (AIR_WING.share[tier] || 0) * lean;
  if (!share) return facility === 'airfield' ? why('tier') : null;
  if (enemyAA >= 4) share *= .6;
  let total = 0, air = 0, frames = 0;
  for (const u of own) {
    const d = ACTION_UNITS[u.type];
    if (!d) continue;
    total += value(u.type);
    if (airframe(u.type)) { air += value(u.type); frames++; }
  }
  // 2026-12-19: the lab (one-way drones, one recon drone) has its own budget: with the strike swarm gone and the fighter
  // jet in the wing, the airframes filled the air share and the lab idled
  if (facility === 'advanced_lab') {
    if (highest < 3) return null;
    if (!count('recon_drone') && own.length >= 20 && reconOk) return 'recon_drone';
    const drones = count('oneway_drone');
    if ((mult?.oneway_drone ?? 1) < .5) return null;   // aicomp: not into a mix that shoots drones down (AA, rifles, autocannons)
    if (drones >= 8 || drones * value('oneway_drone') >= total * AIR_WING.drones * (enemyAA >= 4 ? .6 : 1)) return null;
    return 'oneway_drone';
  }
  if (air >= total * share && !(frames < AIR_WING.min && own.length >= 10))
    return facility === 'airfield' ? why(enemyAA >= 4 && air < total * share / .6 ? 'share:aa' : lean < 1 && air < total * share / lean ? 'share:lean' : 'share') : null;
  if (facility !== 'airfield') return null;
  const mix = Object.entries(AIR_WING.mix).filter(([t]) => ACTION_UNITS[t].tier <= highest).map(([t, x]) => [t, x * (mult?.[t] ?? 1)]);
  const size = mix.reduce((n, [t]) => n + count(t), 0) + 1, w = mix.reduce((n, [, x]) => n + x, 0);
  return mix.map(([t, x]) => ({ t, gap: x / w * size - count(t) })).sort((a, b) => b.gap - a.gap)[0].t;
}

/**
 * fb/aiair (2026-12-23): the wing is well short of its share (under AIR_WING.short of it) in an army of ten or more, so
 * the other facilities leave the next airframe's price in the stock (actionAI.buildArmy). Without it the vehicle works
 * and barracks spent each plan's stock first and the airfield, its pick unaffordable, bought nothing in 85 % of its
 * free plans (tools/ai-air-probe.mjs).
 */
export function wingShort(own, highest, enemyAA = 0, lean = 1) {
  let share = (AIR_WING.share[Math.min(3, highest)] || 0) * lean;
  if (!share || own.length < 10) return false;
  if (enemyAA >= 4) share *= .6;
  let total = 0, air = 0;
  for (const u of own) { const d = ACTION_UNITS[u.type]; if (!d) continue; total += value(u.type); if (airframe(u.type)) air += value(u.type); }
  return air < total * share * AIR_WING.short;
}

/** Where the wing works: the AI's base under attack, else its objective, else forward of home toward the enemy. */
function frontOf(game, civ, p, bases, home, enemy) {
  for (const s of bases) {
    const foe = enemy.find((e) => !ACTION_UNITS[e.type].air && ACTION_UNITS[e.type].atk > 0 && distance(e, s) < 9);
    if (foe) return { point: { x: foe.x, z: foe.z }, defend: true };
  }
  const target = p.target != null && game.siteById.get(p.target);
  if (target && ['Attacking', 'Final Assault', 'Preparing'].includes(p.state)) return { point: game.lerpPoint(home, target, p.state === 'Preparing' ? .6 : .9) };
  const rival = [...civ.siteIntel.values()].filter((s) => s.hq && game.hostile(civ.id, s.owner)).sort((a, b) => distance(a, home) - distance(b, home) || a.id - b.id)[0];
  return { point: rival ? game.lerpPoint(home, rival, .45) : { x: home.x, z: home.z } };
}

const spent = (u) => !!RUNS?.[u.type] && (u.airRuns || 0) >= RUNS[u.type];

/** One planning pass of the wing (planActionAI, every plan). */
export function airWing(game, civ, p, owned, enemy, bases, home) {
  const wing = owned.filter((u) => ACTION_UNITS[u.type].air && u.hp > 0 && u.id !== p.scoutId);
  const tasks = p.airTask ??= {};
  for (const id of Object.keys(tasks)) if (!game.units.has(+id)) delete tasks[id];
  if (!wing.length || !home) return;
  const grid = enemyGrid(enemy), aa = enemy.filter((e) => e.type === 'air_defense' || e.type === 'blight_spire' || e.type === 'jet_fighter');   // 2026-12-19: the Mire's Spore Spires (mireSpires.js) are air defence too, and so are enemy fighter jets
  // behaviour pass (2026-12-19, tools/ai-behaviour-probe.mjs): IFVs' and exo-suits' autocannons and SAM pods shoot low
  // aircraft too; ignoring them, two thirds of the AI's helicopters and 40 % of its one-way drones died over armour columns
  // escorted by mech infantry. Two such guns (or one dedicated AA unit) near a target cover it.
  const lowAA = enemy.filter((e) => !ACTION_UNITS[e.type].air && (weaponVs(ACTION_UNITS[e.type].weapon, ACTION_UNITS.helicopter) > 0 || e.mods?.sam) && !aa.includes(e));
  const covered = (v) => {
    if (aa.some((a) => distance(a, v) < AIR_WING.covered)) return true;
    let n = 0;
    for (const a of lowAA) if (distance(a, v) < AIR_WING.covered - 1 && ++n >= 2) return true;
    return false;
  };
  const front = frontOf(game, civ, p, bases, home, enemy);
  const claimed = new Map();
  const claim = (id) => claimed.set(id, (claimed.get(id) || 0) + 1);
  for (const t of Object.values(tasks)) if (t.k === 'attack') claim(t.ref);
  const live = (t) => {
    if (!t || game.time - t.at > 90) return false;
    if (t.k === 'attack') { const v = game.units.get(t.ref) || game.buildings.get(t.ref); return !!v && v.hp > 0; }
    if (t.k === 'patrol') return distance(t.point, front.point) < 5;
    return game.time - t.at < (t.k === 'scout' ? AIR_WING.scout : 30);
  };
  let orders = 0;
  const assign = (u, k, opts, ref = null) => {
    const r = send(game, civ, [u], k, opts);
    if (r?.error) return false;
    tasks[u.id] = { k, at: game.time, ref, point: opts.point || (opts.target && { x: opts.target.x, z: opts.target.z }) };
    if (k === 'attack') claim(ref);
    orders++;
    return true;
  };
  const hunt = (u, near, cap = 2) => grid.near(near, AIR_WING.hunt).filter((v) => isArmour(v) && !covered(v) && (claimed.get(v.id) || 0) < cap)
    .sort((a, b) => distance(a, near) - distance(b, near) || a.id - b.id)[0];
  const drones = [];
  const jets = wing.some((u) => u.type === 'jet_fighter') ? fighterContext(enemy, wing, tasks, owned, game.time) : null;
  for (const u of wing.sort((a, b) => a.id - b.id)) {
    if (orders >= AIR_WING.orders) break;
    if (u.grounded || u.airOrder?.kind === 'return') continue;
    // damaged or out of passes: home to repair and rearm (the air lane's jets also land on their own after their runs)
    if (u.hp < u.maxHp * AIR_WING.low || spent(u)) { if (assign(u, 'return', {})) continue; }
    if (DRONES.has(u.type)) { drones.push(u); continue; }
    const t = tasks[u.id];
    if (t && game.time - t.at < AIR_WING.recheck) continue;
    const keep = live(t) && u.airOrder && u.airOrder.kind !== 'orbit';
    if (u.type === 'jet_fighter') { fighterTask(game, u, jets, { front, bases, wing, tasks, claimed, keep, t, assign }); continue; }
    if (u.type === 'recon_drone') {
      if (keep) continue;
      const target = p.target != null && game.siteById.get(p.target);
      const sites = [...civ.siteIntel.values()].filter((s) => s.hq && game.hostile(civ.id, s.owner))
        .sort((a, b) => (p.checked?.[a.id] || 0) - (p.checked?.[b.id] || 0) || a.id - b.id);
      const spot = target && p.state !== 'Expanding' ? target : sites[0];
      // behaviour pass: it watches from short of the base, on the side facing home, instead of circling over its guns
      const watch = spot && distance(spot, home) > AIR_WING.standoff ? game.lerpPoint(spot, home, AIR_WING.standoff / distance(spot, home)) : spot;
      if (spot) assign(u, 'scout', { point: { x: watch.x, z: watch.z } });
      continue;
    }
    if (u.type === 'bomber') {
      if (keep && t.k === 'attack') continue;
      // the known static defences nearest the front; an unseen one is struck where it was last seen
      const defs = knownDefences(game, civ, p) && Object.entries(p.seenDefences || {}).map(([id, s]) => ({ id: +id, x: s.x, z: s.z }))
        .filter((s) => distance(s, front.point) < 16 && (claimed.get(s.id) || 0) < 1).sort((a, b) => distance(a, front.point) - distance(b, front.point) || a.id - b.id);
      const def = defs?.[0];
      if (def) { const seen = game.buildings.get(def.id); if (assign(u, seen && civ.visible[seen.tile] ? 'attack' : 'strike', { target: seen && civ.visible[seen.tile] ? seen : def }, def.id)) continue; }
      // else a massed force near the front (four or more within 1.5 of one another)
      const mass = grid.near(front.point, AIR_WING.hunt).filter((v) => !ACTION_UNITS[v.type].air).find((v) => grid.near(v, 1.5).length >= 4);
      if (mass) assign(u, 'strike', { point: { x: mass.x, z: mass.z } });
      continue;
    }
    // helicopters hunt armour; Warthogs hold the front and turn on armour that reaches it
    const prey = u.type === 'helicopter' ? hunt(u, front.point) || hunt(u, u) : hunt(u, front.point, 1);
    if (prey && !(keep && t.k === 'attack')) { if (assign(u, 'attack', { target: prey }, prey.id)) continue; }
    if (keep) continue;
    assign(u, 'patrol', { point: front.point, radius: front.defend ? 5 : AIR_WING.front });
  }
  // the drone swarm: launch together at one cluster once enough are ready
  const ready = drones.filter((u) => !(tasks[u.id] && game.time - tasks[u.id].at < 30));
  const weight = ready.length;
  if (weight >= AIR_WING.swarm || front.defend && weight) {
    const near = grid.near(front.point, AIR_WING.hunt + 4).filter((v) => !ACTION_UNITS[v.type].air);
    // behaviour pass: not into a cluster under air defence (a flight of drones died to the flak before it dived), unless
    // the swarm is big enough to saturate it
    const best = near.filter((v) => weight >= 6 || !covered(v)).map((v) => ({ v, n: grid.near(v, 1.4).length + (isArmour(v) ? 2 : 0) })).sort((a, b) => b.n - a.n || a.v.id - b.v.id)[0];
    if (best && best.n >= 3) {
      // R31/R55 verify (2026-12-19): an Attack on the cluster's unit, so the drones follow it and dive on it
      // (droneSwarm.kamikazeDive); a Strike went to where it stood at launch and mostly blew up on empty ground
      // (30 drones did 467 damage in ten 4v4s)
      const r = send(game, civ, ready, 'attack', { target: best.v });
      if (!r?.error) for (const u of ready) tasks[u.id] = { k: 'strike', at: game.time, ref: best.v.id };
    }
  }
}
