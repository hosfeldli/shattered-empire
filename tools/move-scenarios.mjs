// Movement scenarios (fb/jank, 2026-12-27, user: "Fix all the movement jank and pathing weirdness in game"). Reproducible
// headless stagings of the moves that looked wrong in the trailer takes, each measured the same way so a change to the
// motion or the router can be compared before / after on the same seed:
//   open      a mixed group (rifles, tanks, carriers) marched 13 across open ground
//   court     a mixed group sent across a developed base court (facilities in the way): the plaza zig-zag
//   breach    a big mixed group through a one-piece breach in a wall ring (a choke) to the court beyond
//   assault   the same breach as an attack-move into a hostile city (gate turrets removed: movement, not the fight)
//   river     a mixed group over a river by its bridge
//   rubble    a mixed group through a field of rubble heaps and wrecks
// Per scenario: time until 90% / all of the group has arrived (and the straight-line time at the group's pace), the
// distance driven against the straight line, heading reversals (a unit swinging back on itself between half-second
// samples while it has an order), stop-starts (moving -> held -> moving with an order), deep body overlap (pairs closer
// than .6 of their summed radii, unit-ticks: driving through each other), the planned path's turning (radians per unit of
// path: a zig-zag line), units still under orders at the end, stuck-ladder counters (push-past, ghost, gave up) and the
// motion pass's cost. Usage:
//   node tools/move-scenarios.mjs [scenarios=open,court,breach,assault,river,rubble] [--seed=1] [--sim=dir] [--json=file]
import { pathToFileURL } from 'node:url';
import fs from 'node:fs';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [listArg = 'open,angled,court,breach,assault,river,rubble'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const MAPS = String(flags.maps || 'hollow_vale,mill_crossing,citadel_hill,saltcliff').split(',');
let MAP = MAPS[0];
const SEEDS = String(flags.seeds || flags.seed || '1').split(',').map(Number);
let SEED = SEEDS[0];
const { MAP_CATALOG } = await import(SIM + 'mapCatalog.js');
globalThis.SE_MAP_SIZE = MAP_CATALOG.find((m) => m.id === MAP).size;
if (MAPS.some((m) => MAP_CATALOG.find((c) => c.id === m).size !== globalThis.SE_MAP_SIZE)) throw new Error('maps of one size only'); globalThis.SE_WRAP = false;
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS } = await import(SIM + 'actionDefinitions.js');
const { tileAt, wrapX, dxBetween } = await import(SIM + 'actionNavigation.js');
const { fortifyBase, addFacility, openSlots } = await import(SIM + 'actionBases.js');
const { addRubble, addWreck } = await import(SIM + 'battlefield.js');
const { T } = await import(SIM + 'constants.js');
const { stageRoads } = await import(SIM + 'devRoadScenario.js');

const WHY = !!flags.why, WHYS = {};
const ROSTER = ['rifle_squad', 'rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'rifle_squad', 'armored_car', 'anti_armor'];

function fresh() {
  const slots = [{ human: true, difficulty: 'adaptive', personality: 'builder' }, { human: true, difficulty: 'adaptive', personality: 'warlord' }];
  const g = new ActionGame({ id: 'moves-' + SEED, seed: SEED, map: MAP, slots, sandbox: true, teamOf: [0, 1], teamSize: 1 });
  for (const c of g.civs) { c.isAI = false; c.res = { materials: 99999, energy: 99999 }; c.age = 3; }
  g.units.clear(); g.movers.clear(); g.projectiles.clear();
  for (const c of g.civs) c.explored?.fill?.(1);
  g.civs[0].team = 0; g.civs[1].team = 1; g.nav.invalidate();
  if (!g.hostile(0, 1)) throw new Error('sides not hostile');
  return g;
}
const home = (g, id) => g.sites.find((s) => s.owner === id && s.hq);
const at = (o, dir, along, side = 0) => ({ x: wrapX(o.x + dir.x * along - dir.z * side), z: o.z + dir.z * along + dir.x * side });
const standable = (g, p, type = 'tank') => g.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
/** A direction out of point o along which every sample from r0 to r1 is standable for a tank (open ground). */
function openDir(g, o, r0, r1, a0 = SEED * 1.7) {
  for (let k = 0; k < 48; k++) {
    const a = a0 + (k >> 1) * .13 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    let ok = true;
    for (let r = r0; r <= r1 && ok; r += .5) for (const s of [-1.5, 0, 1.5]) if (!standable(g, at(o, d, r, s))) { ok = false; break; }
    if (ok) return d;
  }
  return null;
}
function spawnBlock(g, civ, centre, dir, n, roster = ROSTER) {
  const out = [], cols = Math.ceil(Math.sqrt(n * 1.2));
  for (let i = 0; i < n; i++) {
    const type = roster[i % roster.length], r = Math.floor(i / cols), c = i % cols;
    const p = at(centre, dir, -r * .55, (c - (cols - 1) / 2) * .55);
    const u = g.spawn(civ, type, p, .02) || g.spawn(civ, type, p, .3) || g.spawn(civ, type, p, .7);
    if (u) { u.yaw = Math.atan2(dir.x, dir.z); u.stance = 'holdFire'; out.push(u); }
  }
  return out;
}
function buildCourt(g, civ, site) {
  site.tier = 3;
  const types = ['barracks', 'motor_works', 'power_plant', 'depot', 'heavy_weapons', 'airfield', 'advanced_lab', 'barracks'];
  for (const tile of openSlots(g, site)) { const t = types.shift(); if (!t) break; addFacility(g, civ, site, t, tile, { instant: true }); }
  g.nav.invalidate();
}
function walls(g, civ, site, breachToward) {
  site.tier = 3;
  const hq = g.buildings.get(site.hq); if (hq) hq.project = null;
  fortifyBase(g, civ, site);
  for (const b of g.buildings.values()) if (b.site === site.id && (b.perimeterSlot || b.wr !== undefined)) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
  if (hq) hq.project = null;
  g.wallsVer = (g.wallsVer || 0) + 1;
  if (!breachToward) { g.nav.invalidate(); return null; }   // fb/polishmove: a shut ring (gatefall)
  // the wall piece (not a gate) facing breachToward is destroyed: the breach
  const pieces = [...g.buildings.values()].filter((b) => b.site === site.id && b.type === 'city_wall');
  let best = null, bd = Infinity;
  for (const b of pieces) { const d = Math.hypot(dxBetween(b.x, breachToward.x), b.z - breachToward.z); if (d < bd) { bd = d; best = b; } }
  if (best) { best.hp = 0; g.loseBuilding(best); }
  g.nav.invalidate();
  return best;
}

const wallR = (g, site) => { for (const b of g.buildings.values()) if (b.site === site.id && b.wr !== undefined) return b.wr; return 3; };
const SCEN = {
  open(g) {
    const h = home(g, 0), d = openDir(g, h, 5, 19);
    const units = spawnBlock(g, g.civs[0], at(h, d, 6), d, 24);
    return { units, goal: at(h, d, 19), cmd: {} };
  },
  // fb/polishmove: the same group standing as a skewed column (its block turned 65° off the line of travel) and sent at
  // an angle: the rank sort alone gave crossing slot lines here (the order-line tangle)
  angled(g) {
    const h = home(g, 0), d = openDir(g, h, 3, 19);
    if (!d) return null;
    const a = 1.13, k = { x: d.x * Math.cos(a) - d.z * Math.sin(a), z: d.x * Math.sin(a) + d.z * Math.cos(a) };
    const units = spawnBlock(g, g.civs[0], at(h, d, 6), k, 24);
    return { units, goal: at(h, d, 17, 3), cmd: {} };
  },
  court(g) {
    const h = home(g, 0); buildCourt(g, g.civs[0], h);
    const d = openDir(g, h, 4.2, 6.5) || { x: 1, z: 0 };
    const units = spawnBlock(g, g.civs[0], at(h, d, -5), d, 16);
    return { units, goal: at(h, d, 5.2), cmd: {} };
  },
  breach(g) {
    const h = home(g, 0); buildCourt(g, g.civs[0], h);
    const d = openDir(g, h, 4.4, 9) || { x: 1, z: 0 };
    walls(g, g.civs[0], h, at(h, d, 3.4));
    // own walls: the gates are open to us too, so the group starts square in front of the breach
    const units = spawnBlock(g, g.civs[0], at(h, d, 6.2), { x: -d.x, z: -d.z }, 30);
    return { units, goal: at(h, d, -1.2), cmd: {}, ring: { x: h.x, z: h.z, r: wallR(g, h) - .25 } };
  },
  assault(g) {
    const foe = g.civs[1], h = home(g, 1); buildCourt(g, foe, h);
    const d = openDir(g, h, 4.4, 9) || { x: 1, z: 0 };
    walls(g, foe, h, at(h, d, 3.4));
    for (const b of [...g.buildings.values()]) if (b.owner === foe.id && b.perimeterSlot) { b.hp = 0; g.loseBuilding(b); }
    for (const b of g.buildings.values()) if (b.owner === foe.id) b.hp = b.maxHp = 1e7;   // nothing falls: the walk in is measured
    g.nav.invalidate();
    const units = spawnBlock(g, g.civs[0], at(h, d, 6.6), { x: -d.x, z: -d.z }, 30);
    for (const u of units) u.stance = 'aggressive';
    return { units, goal: at(h, d, -.8), cmd: { attackMove: true }, ring: { x: h.x, z: h.z, r: wallR(g, h) - .25 } };
  },
  // fb/polishmove (user: tanks stopped short of the city when the gate fell on the tick they were ordered through it): a
  // shut hostile ring; a vehicle group is ordered to the court inside, and the gate nearest it falls in that same tick
  gatefall(g) {
    const foe = g.civs[1], h = home(g, 1); buildCourt(g, foe, h);
    const d = openDir(g, h, 4.4, 9) || { x: 1, z: 0 };
    walls(g, foe, h, null);
    for (const b of [...g.buildings.values()]) if (b.owner === foe.id && b.perimeterSlot) { b.hp = 0; g.loseBuilding(b); }
    for (const b of g.buildings.values()) if (b.owner === foe.id) b.hp = b.maxHp = 1e7;
    g.nav.invalidate();
    const front = at(h, d, wallR(g, h));
    const gates = [...g.buildings.values()].filter((b) => b.site === h.id && b.type === 'city_gate');
    gates.sort((p, q) => Math.hypot(dxBetween(p.x, front.x), p.z - front.z) - Math.hypot(dxBetween(q.x, front.x), q.z - front.z));
    if (!gates.length) return null;
    const gate = gates[0], gd = Math.hypot(dxBetween(h.x, gate.x), gate.z - h.z), gdir = { x: dxBetween(h.x, gate.x) / gd, z: (gate.z - h.z) / gd };
    const units = spawnBlock(g, g.civs[0], at(h, gdir, gd + 3.2), { x: -gdir.x, z: -gdir.z }, 12, ['tank', 'armored_car', 'mech_infantry', 'tank']);
    return { units, goal: at(h, gdir, -.8), cmd: {}, ring: { x: h.x, z: h.z, r: wallR(g, h) - .25 }, after(g) { gate.hp = 0; g.loseBuilding(gate); } };
  },
  river(g) {
    // a bridge (a road hex on a river hex) nearest our base, with dry standable ground 3.5 out on both banks
    const w = g.world, h = home(g, 0), { centerOf } = NAVX;
    stageRoads(g, h, [[2, 100], [2, 100]]);
    g.nav.invalidate();
    const cands = [];
    for (let t = 0; t < w.road.length; t++) if (w.road[t] && w.river[t]) cands.push(t);
    const dh = (t) => Math.hypot(dxBetween(h.x, centerOf(t).x), centerOf(t).z - h.z);
    cands.sort((p, q) => dh(p) - dh(q) || p - q);
    const dry = (p) => standable(g, p) && !w.river[tileAt(p.x, p.z)];
    for (const t of cands) {
      const b = centerOf(t);
      for (let k = 0; k < 24; k++) {
        const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
        if (!dry(at(b, d, 2.6)) || !dry(at(b, d, -2.6)) || !dry(at(b, d, 4.5)) || !dry(at(b, d, -4.5))) continue;
        if (![-1.5, -.75, 0, .75, 1.5].every((r) => standable(g, at(b, d, r)))) continue;
        const units = spawnBlock(g, g.civs[0], at(b, d, -4.2), d, 20);
        return { units, goal: at(b, d, 4.5), cmd: {} };
      }
    }
    return null;
  },
  rubble(g) {
    const h = home(g, 0), d = openDir(g, h, 5, 17);
    // a field of heaps and wrecks across the way (as a battle leaves it)
    for (let r = 9; r <= 13; r += .8) for (let s = -2.4; s <= 2.4; s += .8) {
      const p = at(h, d, r + ((s * 7) % .3), s), t = tileAt(p.x, p.z);
      if ((Math.round(r * 5 + s * 3)) % 3 === 0) addRubble(g, t, 1, p.x, p.z, .35, .8);
    }
    for (let k = 0; k < 9; k++) {
      const p = at(h, d, 10 + (k % 3) * 1.1, -2.2 + k * .55);
      addWreck(g, tileAt(p.x, p.z), k % 2 ? 'tank' : 'armored_car', 1, { x: p.x, z: p.z, yaw: k * .7 });
    }
    g.nav.invalidate();
    const units = spawnBlock(g, g.civs[0], at(h, d, 6), d, 24);
    return { units, goal: at(h, d, 16.5), cmd: {} };
  },
};
const NAVX = await import(SIM + 'actionNavigation.js');
const ORD = await import(SIM + 'actionOrders.js');
const HELD = {};
if (flags.held && ORD.PATH_DIAG) Object.assign(ORD.PATH_DIAG, { on: true, start() {}, stop() {}, gaveUp() {}, held(g, u, b, ground) {
  const cls = (x) => ACTION_UNITS[x.type].move === 'infantry' ? 'inf' : 'veh';
  const k = cls(u) + '<' + (b ? cls(b) + (b.goal ? (Math.abs(b.vx) + Math.abs(b.vz) > 1e-4 ? ' moving' : ' held') : ' idle') + (b.target ? ' firing' : '') : ground ? 'none?' : 'ground');
  HELD[k] = (HELD[k] || 0) + 1;
  if (flags.held === 't') { const sec = 'T' + String(Math.floor(g.tickN / 50) * 5).padStart(3, '0'); HELD[sec] = (HELD[sec] || 0) + 1; }
  if (flags.who && u.id === +flags.who) console.error('t', g.tickN, 'held by', b ? b.id + ' ' + b.type + ' goal ' + !!b.goal + ' v ' + Math.hypot(b.vx, b.vz).toFixed(3) + ' d ' + Math.hypot(b.x - u.x, b.z - u.z).toFixed(3) : 'ground', 'my spd', u.speed.toFixed(3), 'toGoal', u.goal ? Math.hypot(u.goal.x - u.x, u.goal.z - u.z).toFixed(2) : '-');
  if (flags.held === 'v' && !b && ground && (HELD.__n = (HELD.__n || 0) + 1) < 25) console.error(g.tickN, u.id, u.type, 'spd', u.speed.toFixed(3), 'path', u.path.length, 'blk', u.blocked, 'yawErr', (Math.atan2(Math.sin(Math.atan2(u.path[0].x-u.x,u.path[0].z-u.z)-u.yaw),Math.cos(Math.atan2(u.path[0].x-u.x,u.path[0].z-u.z)-u.yaw))).toFixed(2), 'd', Math.hypot(u.path[0].x-u.x,u.path[0].z-u.z).toFixed(3), 'gh', u.ghostUntil > g.time);
} });

function measure(name) {
  for (const k in WHYS) delete WHYS[k];
  for (const k in HELD) delete HELD[k];
  const g = fresh();
  const s = SCEN[name](g);
  if (!s || !s.units.length) return { name, error: 'staging failed' };
  // wrecks: let the dead die (the combat pass turns them into wrecks)
  if (s.kill) for (let i = 0; i < 3; i++) g.tick();
  const units = s.units.filter((u) => g.units.has(u.id));
  const ids = units.map((u) => u.id);
  const reply = g.command(0, { c: 'move', units: ids, point: s.goal, ...s.cmd });
  if (s.after) s.after(g);
  const goals = new Map(), start = new Map(), planned = new Map();
  for (const u of units) { goals.set(u.id, u.goal ? { x: u.goal.x, z: u.goal.z } : null); start.set(u.id, { x: u.x, z: u.z }); }
  if (flags.dbg) console.error(name, 'convoy', units.map((u) => u.convoy + ':' + (u.convoySpeed || 0).toFixed(2) + ':' + u.mode).slice(0, 6).join(' '), 'goal', JSON.stringify(s.goal), 'reply', JSON.stringify(reply));
  const pace = Math.min(...units.map((u) => ACTION_UNITS[u.type].speed)) * .7;
  const straight = Math.hypot(dxBetween(start.get(ids[0]).x, s.goal.x), s.goal.z - start.get(ids[0]).z);
  const maxT = Math.max(90, straight / pace * 4 + 30), ticks = Math.round(maxT * 10);
  const trav = new Map(ids.map((id) => [id, 0])), last = new Map(ids.map((id) => [id, { ...start.get(id) }]));
  const samp = new Map(ids.map((id) => [id, { x: start.get(id).x, z: start.get(id).z, dx: 0, dz: 0 }]));
  const heldT = new Map();
  const arrived = new Map(), osc = new Map(ids.map((id) => [id, 0])), stopStart = new Map(ids.map((id) => [id, 0])), wasHeld = new Map();
  let tIn90 = null;
  let overlap = 0, msMotion = 0, t90 = null, tAll = null, maxOverlapTick = 0;
  const radius = (u) => ACTION_UNITS[u.type].radius;
  for (let k = 1; k <= ticks; k++) {
    const t0 = process.hrtime.bigint();
    g.tick(); g.outbox.length = 0;
    msMotion += Number(process.hrtime.bigint() - t0) / 1e6;
    if (k === 2) for (const u of units) if (u.path?.length) planned.set(u.id, [{ x: u.x, z: u.z }, ...u.path.map((p) => ({ x: p.x, z: p.z }))]);
    let tickOverlap = 0;
    if (flags.watch && k % 10 === 0) { const w = g.units.get(+flags.watch); if (w) { const gl = goals.get(w.id); console.error('t', k / 10, 'toGoal', gl ? Math.hypot(dxBetween(w.x, gl.x), w.z - gl.z).toFixed(2) : '-', 'spd', w.speed.toFixed(3), 'v', Math.hypot(w.vx, w.vz).toFixed(3), 'blk', w.blocked, 'goal', !!w.goal, 'path', w.path.length, 'pos', w.x.toFixed(2), w.z.toFixed(2), 'paceMul', w.paceMul, 'conv', w.convoy); } }
    const live = units.filter((u) => g.units.has(u.id) && u.hp > 0);
    for (let i = 0; i < live.length; i++) {
      const u = live[i], l = last.get(u.id);
      trav.set(u.id, trav.get(u.id) + Math.hypot(dxBetween(l.x, u.x), u.z - l.z)); l.x = u.x; l.z = u.z;
      for (let j = i + 1; j < live.length; j++) {
        const v = live[j], dd = Math.hypot(dxBetween(u.x, v.x), v.z - u.z);
        if (dd < (radius(u) + radius(v)) * .6) {
          tickOverlap++;
          if (WHY) {
            const cls = (x) => ACTION_UNITS[x.type].move === 'infantry' ? 'inf' : 'veh', gh = u.ghostUntil > g.time || v.ghostUntil > g.time;
            const own = g.world.owner?.[u.tile] ?? -1, hm = own >= 0 && g.allied(u.owner, own);
            const key = [cls(u), cls(v)].sort().join('-') + (gh ? ' ghost' : '') + (hm ? ' home' : '') + (u.goal || v.goal ? '' : ' idle') + (!u.goal !== !v.goal ? ' oneIdle' : '');
            WHYS[key] = (WHYS[key] || 0) + 1;
          }
        }
      }
      // stop-starts: held (no step) with an order, after moving
      const moving = Math.abs(u.vx) + Math.abs(u.vz) > 1e-4;
      if (u.goal && !moving) heldT.set(u.id, (heldT.get(u.id) || 0) + 1);
      if (u.goal) { if (!moving) wasHeld.set(u.id, (wasHeld.get(u.id) || 0) + 1); else { if ((wasHeld.get(u.id) || 0) >= 3) stopStart.set(u.id, stopStart.get(u.id) + 1); wasHeld.set(u.id, 0); } }
      if (k % 5 === 0) {
        const sp = samp.get(u.id), dx = dxBetween(sp.x, u.x), dz = u.z - sp.z, len = Math.hypot(dx, dz), plen = Math.hypot(sp.dx, sp.dz);
        if (u.goal && len > .03 && plen > .03 && (dx * sp.dx + dz * sp.dz) / (len * plen) < -.17) osc.set(u.id, osc.get(u.id) + 1);
        if (len > .03) { sp.dx = dx; sp.dz = dz; }
        sp.x = u.x; sp.z = u.z;
      }
      const gl = goals.get(u.id);
      if (!arrived.has(u.id) && !u.goal && !u.groupJob && gl && Math.hypot(dxBetween(u.x, gl.x), u.z - gl.z) <= 1 + 2 * radius(u)) arrived.set(u.id, k / 10);
      if (!arrived.has(u.id) && !gl && u.goal) goals.set(u.id, { x: u.goal.x, z: u.goal.z });
    }
    overlap += tickOverlap; maxOverlapTick = Math.max(maxOverlapTick, tickOverlap);
    if (t90 == null && arrived.size >= Math.ceil(ids.length * .9)) t90 = k / 10;
    if (s.ring && tIn90 == null && live.filter((u) => Math.hypot(dxBetween(u.x, s.ring.x), u.z - s.ring.z) < s.ring.r).length >= Math.ceil(ids.length * .9)) tIn90 = k / 10;
    if (s.ring && tIn90 != null && (name === 'assault' || name === 'gatefall') && k / 10 > tIn90 + 10) break;
    if (tAll == null && arrived.size >= ids.length) { tAll = k / 10; break; }
  }
  // planned path turning: radians of heading change per unit of path length
  let turn = 0, plen = 0;
  for (const p of planned.values()) for (let i = 1; i < p.length; i++) {
    const ax = dxBetween(p[i - 1].x, p[i].x), az = p[i].z - p[i - 1].z, l = Math.hypot(ax, az); plen += l;
    if (i >= 2) { const bx = dxBetween(p[i - 2].x, p[i - 1].x), bz = p[i - 1].z - p[i - 2].z; turn += Math.abs(Math.atan2(ax * bz - az * bx, ax * bx + az * bz)); }
  }
  const ratios = [];
  for (const id of ids) { const st = start.get(id), gl = goals.get(id); if (!gl || !arrived.has(id)) continue; const sl = Math.hypot(dxBetween(st.x, gl.x), gl.z - st.z); if (sl > 1) ratios.push(trav.get(id) / sl); }
  ratios.sort((a, b) => a - b);
  if (flags.slots) for (const id of ids) { const a = start.get(id), b = goals.get(id); const u0 = units.find((u) => u.id === id); console.error(id, u0.type.padEnd(13), 'start', a.x.toFixed(2), a.z.toFixed(2), 'slot', b ? b.x.toFixed(2) + ' ' + b.z.toFixed(2) : '-'); }
  if (flags.dump) fs.writeFileSync(String(flags.dump).replace("%", name + "_" + MAP), JSON.stringify({ units: ids.map((id) => ({ id, type: units.find((u) => u.id === id).type, start: start.get(id), goal: goals.get(id), path: planned.get(id) || null })) }));
  // slot crossings: member pairs whose straight lines from start to their own slot cross (a poor slot assignment)
  let slotCross = 0;
  const segs = ids.map((id) => [start.get(id), goals.get(id)]).filter((s) => s[1]);
  const ang = (s, t) => { const ax = dxBetween(s[0].x, s[1].x), az = s[1].z - s[0].z, bx = dxBetween(t[0].x, t[1].x), bz = t[1].z - t[0].z; return Math.abs(Math.atan2(ax * bz - az * bx, ax * bx + az * bz)); };
  const cr = (a, b, c, d) => { const o = (p, q, r) => Math.sign(dxBetween(p.x, q.x) * (r.z - p.z) - (q.z - p.z) * dxBetween(p.x, r.x)); return o(a, b, c) * o(a, b, d) < 0 && o(c, d, a) * o(c, d, b) < 0; };
  for (let i = 0; i < segs.length; i++) for (let j = i + 1; j < segs.length; j++) if (cr(segs[i][0], segs[i][1], segs[j][0], segs[j][1]) && ang(segs[i], segs[j]) > .35) slotCross++;
  // fb/polishmove: every crossing pair of slot lines (any angle), and planned routes that cross each other (pairs of
  // members whose drawn order lines, the first 18 route points, properly intersect: the ribbon tangle)
  let slotCrossAll = 0, pathCross = 0, pathCrossSharp = 0;
  for (let i = 0; i < segs.length; i++) for (let j = i + 1; j < segs.length; j++) if (cr(segs[i][0], segs[i][1], segs[j][0], segs[j][1])) slotCrossAll++;
  const routes = [...planned.values()].map((p) => p.slice(0, 19));
  for (let i = 0; i < routes.length; i++) for (let j = i + 1; j < routes.length; j++) {
    const A = routes[i], B = routes[j];
    let hit = false, sharp = false;
    for (let x = 1; x < A.length && !sharp; x++) for (let y = 1; y < B.length; y++) if (cr(A[x - 1], A[x], B[y - 1], B[y])) { hit = true; if (ang([A[x - 1], A[x]], [B[y - 1], B[y]]) > .35) { sharp = true; break; } }
    if (hit) pathCross++;
    if (sharp) pathCrossSharp++;
  }
  const st = g.navStats?.stuck || {}, sum = (m) => [...m.values()].reduce((a, b) => a + b, 0);
  if (flags.trace && s.ring) for (const u of units) { const t = u.target && (g.units.get(u.target) || g.buildings.get(u.target)); console.error(u.id, u.type.padEnd(13), 'ring', (Math.hypot(dxBetween(u.x, s.ring.x), u.z - s.ring.z) - s.ring.r).toFixed(2), 'mode', u.mode, 'tgt', t ? t.type : '-', 'att', u.attack || '-', 'goal', !!u.goal, 'resume', !!u.tacticalResume, 'press', u.pressedUntil ?? '-', 'v', Math.hypot(u.vx, u.vz).toFixed(2), 'blk', u.blocked); }
  if (flags.trace && !s.ring) for (const u of units) {
    const gl = goals.get(u.id), sl = Math.hypot(dxBetween(start.get(u.id).x, gl?.x ?? u.x), (gl?.z ?? u.z) - start.get(u.id).z);
    console.error(u.id, u.type.padEnd(14), 'arr', String(arrived.get(u.id) ?? '-').padStart(5), 'straight', (sl / (ACTION_UNITS[u.type].speed * .7)).toFixed(1).padStart(5), 'trav', trav.get(u.id).toFixed(2), 'held', heldT.get(u.id) || 0, 'left', gl ? Math.hypot(dxBetween(u.x, gl.x), u.z - gl.z).toFixed(2) : '?', 'goal', !!u.goal, 'blk', u.blocked, 'stall', u.stall);
  }
  return {
    name, units: ids.length, placed: reply?.placed ?? 0, straightT: +(straight / pace).toFixed(1),
    tIn90, t90, tAll, open: ids.length - arrived.size,
    pathRatio: ratios.length ? +ratios[Math.floor(ratios.length / 2)].toFixed(3) : null,
    pathRatioP90: ratios.length ? +ratios[Math.floor(ratios.length * .9)].toFixed(3) : null,
    osc: sum(osc), stopStart: sum(stopStart), overlap, maxOverlapTick,
    slotCross, slotCrossAll, pathCross, pathCrossSharp,
    planTurn: plen ? +(turn / plen).toFixed(3) : 0, planPoints: [...planned.values()].reduce((a, p) => a + p.length, 0),
    pushPast: st.pushPast || 0, ghost: st.ghost || 0, gaveUp: st.gaveUp || 0, wreckPass: st.wreckPass || 0,
    ...(WHY && { why: { ...WHYS } }),
    ...(flags.held && { held: { ...HELD } }),
    msTick: +(msMotion / Math.max(1, (tAll ?? maxT) * 10)).toFixed(3),
  };
}

const out = [], KEYS = ['tIn90', 't90', 'tAll', 'open', 'pathRatio', 'pathRatioP90', 'osc', 'stopStart', 'overlap', 'maxOverlapTick', 'slotCross', 'slotCrossAll', 'pathCross', 'pathCrossSharp', 'planTurn', 'pushPast', 'ghost', 'gaveUp', 'msTick'];
for (const name of listArg.split(',')) {
  const runs = [];
  for (const mp of MAPS) for (const sd of SEEDS) {
    SEED = sd; MAP = mp;
    let r;
    try { r = measure(name); } catch (e) { r = { name, error: String(e.stack || e).split('\n').slice(0, 3).join(' | ') }; }
    r.seed = mp + ':' + sd; runs.push(r);
    if (flags.v) console.log(JSON.stringify(r));
  }
  const ok = runs.filter((r) => !r.error), agg = { name, seeds: ok.length, units: ok.reduce((a, r) => a + r.units, 0), straightT: +(ok.reduce((a, r) => a + r.straightT, 0) / Math.max(1, ok.length)).toFixed(1) };
  for (const k of KEYS) {
    const v = ok.map((r) => r[k]);
    if (k === 't90' || k === 'tAll' || k === 'tIn90') { agg[k] = +(v.reduce((a, x) => a + (x ?? 999), 0) / Math.max(1, v.length)).toFixed(1); agg[k + 'Miss'] = v.filter((x) => x == null).length; }
    else if (['pathRatio', 'pathRatioP90', 'planTurn', 'msTick'].includes(k)) agg[k] = +(v.reduce((a, x) => a + (x ?? 0), 0) / Math.max(1, v.length)).toFixed(3);
    else agg[k] = v.reduce((a, x) => a + (x ?? 0), 0);
  }
  if (runs.some((r) => r.error)) agg.errors = runs.filter((r) => r.error).map((r) => r.seed + ': ' + r.error);
  out.push(agg);
  console.log(JSON.stringify(agg));
}
if (flags.json) fs.writeFileSync(String(flags.json), JSON.stringify(out, null, 1));
