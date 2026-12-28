// QA group-move harness (fb/qamove, 2026-12-28, user: "Moving large groups of units will often result in them not moving
// or only a few moving, especially with objective moves"). Drives the real server game (ActionGame.command, the same
// path a player's order takes) with large mixed groups and measures behaviour, not just "no crash":
//   sizes  20 / 50 / 100 / 200 mixed units (rifles, anti-armour, mortars, tanks, carriers, cars, a few helicopters)
//   orders move (plain), amove (attack-move), capture (objective move onto a site: the 'capture' command)
//   ground open (open country), town (through / onto a neutral town), river (over a bridge), rubble (a battle's heaps
//          and wrecks), gate (into our own walled base through its gates), ally (into a teammate's base court),
//          enemy (onto an enemy base: its defences removed, everything invulnerable: the walk in is measured)
// Per case: share of ground units that start moving within 2 s, share with no order at all after the order (left
// behind), share that arrive (at their slot, and anywhere in the destination area), time to 90 % / 95 %, stragglers
// (with an order and still out at the end), never-moved, route() calls and failures (by reason) caused by the order,
// fallback paths, and the server ms per tick while the group moved.
// Usage: node tools/qa-group-moves.mjs [--sizes=20,50,100,200] [--orders=move,amove,capture] [--ground=open,town,...]
//          [--maps=mill_crossing,hollow_vale] [--seeds=1] [--json=file] [--v] [--sim=dir] [--trace]
import { pathToFileURL } from 'node:url';
import fs from 'node:fs';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const SIZES = String(flags.sizes || '20,50,100,200').split(',').map(Number);
const ORDERS = String(flags.orders || 'move,amove,capture').split(',');
const GROUNDS = String(flags.ground || 'open,town,river,rubble,gate,ally,enemy').split(',');
const MAPS = String(flags.maps || 'mill_crossing,hollow_vale').split(',');
const SEEDS = String(flags.seeds || '1').split(',').map(Number);
const { MAP_CATALOG } = await import(SIM + 'mapCatalog.js');
globalThis.SE_MAP_SIZE = MAP_CATALOG.find((m) => m.id === MAPS[0]).size; globalThis.SE_WRAP = false;
if (MAPS.some((m) => MAP_CATALOG.find((c) => c.id === m).size !== globalThis.SE_MAP_SIZE)) throw new Error('maps of one size only');
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS } = await import(SIM + 'actionDefinitions.js');
const NAV = await import(SIM + 'actionNavigation.js');
const { tileAt, wrapX, dxBetween, centerOf } = NAV;
const { fortifyBase, addFacility, openSlots } = await import(SIM + 'actionBases.js');
const { addRubble, addWreck } = await import(SIM + 'battlefield.js');
const { stageRoads } = await import(SIM + 'devRoadScenario.js');

const ROSTER = ['rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'anti_armor', 'armored_car', 'rifle_squad', 'tank', 'mortar_team', 'rifle_squad', 'exo_infantry', 'scout_buggy', 'rifle_squad', 'tank', 'field_gun', 'rifle_squad', 'mech_infantry', 'rifle_squad', 'anti_armor', 'helicopter'];
let MAP = MAPS[0], SEED = SEEDS[0];

function fresh() {
  const slots = [0, 1, 2, 3].map(() => ({ human: true, difficulty: 'adaptive', personality: 'builder' }));
  const g = new ActionGame({ id: 'qa-' + SEED, seed: SEED, map: MAP, slots, sandbox: true });
  g.civs[0].team = 0; g.civs[2].team = 0; g.civs[1].team = 1; g.civs[3].team = 1;
  for (const c of g.civs) { c.isAI = false; c.res = { materials: 99999, energy: 99999 }; c.age = 3; c.explored?.fill?.(1); }
  g.units.clear(); g.movers.clear(); g.projectiles.clear();
  g.nav.invalidate();
  if (!g.hostile(0, 1) || !g.allied(0, 2)) throw new Error('teams');
  return g;
}
const home = (g, id) => g.sites.find((s) => s.owner === id && s.hq);
const at = (o, dir, along, side = 0) => ({ x: wrapX(o.x + dir.x * along - dir.z * side), z: o.z + dir.z * along + dir.x * side });
const D = (a, b) => Math.hypot(dxBetween(a.x, b.x), b.z - a.z);
const unitDir = (a, b) => { const d = D(a, b) || 1; return { x: dxBetween(a.x, b.x) / d, z: (b.z - a.z) / d }; };
const standable = (g, p, type = 'tank') => g.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
function openDir(g, o, r0, r1, a0 = SEED * 1.7, width = 2) {
  for (let k = 0; k < 72; k++) {
    const a = a0 + (k >> 1) * .09 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    let ok = true;
    for (let r = r0; r <= r1 && ok; r += .5) for (const s of [-width, 0, width]) if (!standable(g, at(o, d, r, s))) { ok = false; break; }
    if (ok) return d;
  }
  return null;
}
/** n units in a block behind `centre` (facing dir), as a player's army stands before an order. */
function spawnBlock(g, civ, centre, dir, n) {
  const out = [], cols = Math.ceil(Math.sqrt(n * 1.4));
  for (let i = 0, k = 0; out.length < n && k < n * 3; k++) {
    const type = ROSTER[i % ROSTER.length], r = Math.floor(k / cols), c = k % cols;
    const p = at(centre, dir, -r * .6, (c - (cols - 1) / 2) * .6);
    const u = g.spawn(civ, type, p, .02) || g.spawn(civ, type, p, .35);
    if (u) { u.yaw = Math.atan2(dir.x, dir.z); u.stance = 'holdFire'; out.push(u); i++; }
  }
  return out;
}
function buildCourt(g, civ, site) {
  site.tier = 3;
  const types = ['barracks', 'motor_works', 'power_plant', 'depot', 'heavy_weapons', 'airfield', 'advanced_lab', 'barracks'];
  for (const tile of openSlots(g, site)) { const t = types.shift(); if (!t) break; addFacility(g, civ, site, t, tile, { instant: true }); }
}
function raiseWalls(g, civ, site) {
  site.tier = 3;
  const hq = g.buildings.get(site.hq); if (hq) hq.project = null;
  fortifyBase(g, civ, site);
  for (const b of g.buildings.values()) if (b.site === site.id && (b.perimeterSlot || b.wr !== undefined)) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
  if (hq) hq.project = null;
  g.wallsVer = (g.wallsVer || 0) + 1;
}
const wallR = (g, site) => { for (const b of g.buildings.values()) if (b.site === site.id && b.wr !== undefined) return b.wr; return 3; };
/** Removes a site's turrets (perimeter slots) and makes its owner's buildings invulnerable: movement is measured, not the fight. */
function defang(g, owner, site) {
  for (const b of [...g.buildings.values()]) if (b.owner === owner && b.perimeterSlot && (!site || b.site === site.id)) { b.hp = 0; g.loseBuilding(b); }
  for (const b of g.buildings.values()) if (b.owner === owner) b.hp = b.maxHp = 1e7;
}

// Each ground returns { from, dir, goal, site? }: the block stands at `from` facing `dir`; move orders go to `goal`,
// capture orders to `site` (null: capture is not offered on that ground).
const GROUND = {
  open(g) {
    const h = home(g, 0), d = openDir(g, h, 5, 30, SEED * 1.7, 3) || openDir(g, h, 5, 24, SEED * 1.7, 1.5);
    if (!d) return null;
    // a capture on open ground: the nearest neutral site
    return { from: at(h, d, 8), dir: d, goal: at(h, d, 26), site: nearestSite(g, h, (s) => s.owner < 0 && !s.hq) };
  },
  town(g) {
    const h = home(g, 0), town = nearestSite(g, h, (s) => s.owner < 0 && (s.kind === 'town' || s.kind === 'industrial')) || nearestSite(g, h, (s) => s.owner < 0);
    if (!town) return null;
    const d = unitDir(town, h);
    // the block stands 12 out on our side; the move goes through the settlement to 7 beyond it
    let from = at(town, d, 12);
    for (let k = 0; k < 10 && !standable(g, from); k++) from = at(town, d, 12 + k * .6);
    for (const b of g.buildings.values()) if (b.site === town.id) b.hp = b.maxHp = 1e7;
    return { from, dir: { x: -d.x, z: -d.z }, goal: g.nav.nearest(at(town, d, -7), ACTION_UNITS.tank, 3) || at(town, d, -7), site: town };
  },
  river(g) {
    const w = g.world, h = home(g, 0);
    stageRoads(g, h, [[2, 100], [2, 100]]);
    g.nav.invalidate();
    const cands = [];
    for (let t = 0; t < w.road.length; t++) if (w.road[t] && w.river[t]) cands.push(t);
    cands.sort((p, q) => D(h, centerOf(p)) - D(h, centerOf(q)) || p - q);
    const dry = (p) => standable(g, p) && !w.river[tileAt(p.x, p.z)];
    for (const t of cands) {
      const b = centerOf(t);
      for (let k = 0; k < 24; k++) {
        const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
        if (!dry(at(b, d, 3)) || !dry(at(b, d, -3)) || !dry(at(b, d, 8)) || !dry(at(b, d, -8))) continue;
        if (![-1.5, -.75, 0, .75, 1.5].every((r) => standable(g, at(b, d, r)))) continue;
        return { from: at(b, d, -5), dir: d, goal: at(b, d, 9), site: null, bridge: b };
      }
    }
    return null;
  },
  rubble(g) {
    const h = home(g, 0), d = openDir(g, h, 5, 26, SEED * 1.7, 3) || openDir(g, h, 5, 24, SEED * 1.7, 1.5);
    if (!d) return null;
    for (let r = 13; r <= 18; r += .8) for (let s = -4; s <= 4; s += .8) {
      const p = at(h, d, r + ((s * 7) % .3), s), t = tileAt(p.x, p.z);
      if ((Math.round(r * 5 + s * 3)) % 3 === 0) addRubble(g, t, 1, p.x, p.z, .35, .8);
    }
    for (let k = 0; k < 14; k++) {
      const p = at(h, d, 14 + (k % 3) * 1.1, -3.6 + k * .55);
      addWreck(g, tileAt(p.x, p.z), k % 2 ? 'tank' : 'armored_car', 1, { x: p.x, z: p.z, yaw: k * .7 });
    }
    g.nav.invalidate();
    return { from: at(h, d, 8), dir: d, goal: at(h, d, 24), site: null };
  },
  gate(g) {
    const h = home(g, 0), civ = g.civs[0];
    buildCourt(g, civ, h); raiseWalls(g, civ, h); g.nav.invalidate();
    const gates = [...g.buildings.values()].filter((b) => b.site === h.id && b.type === 'city_gate');
    if (!gates.length) return null;
    const gate = gates[SEED % gates.length], d = unitDir(h, gate), r = wallR(g, h);
    return { from: at(h, d, r + 6), dir: { x: -d.x, z: -d.z }, goal: g.nav.nearest(at(h, d, -1), ACTION_UNITS.tank, 2) || h, site: h };
  },
  ally(g) {
    const h = home(g, 2), mine = home(g, 0), civ = g.civs[2];
    buildCourt(g, civ, h); g.nav.invalidate();
    const d = unitDir(h, mine);
    let from = at(h, d, 13);
    for (let k = 0; k < 12 && !standable(g, from); k++) from = at(h, d, 13 + k * .7);
    return { from, dir: { x: -d.x, z: -d.z }, goal: g.nav.nearest(at(h, d, 1.2), ACTION_UNITS.tank, 2) || h, site: null };
  },
  enemy(g) {
    const h = home(g, 1), mine = home(g, 0), civ = g.civs[1];
    buildCourt(g, civ, h); defang(g, 1, h); g.nav.invalidate();
    const d = unitDir(h, mine);
    let from = at(h, d, 14);
    for (let k = 0; k < 12 && !standable(g, from); k++) from = at(h, d, 14 + k * .7);
    return { from, dir: { x: -d.x, z: -d.z }, goal: g.nav.nearest(at(h, d, 1.2), ACTION_UNITS.tank, 2) || h, site: h };
  },
};
function nearestSite(g, from, pred) {
  let best = null, bd = Infinity;
  for (const s of g.sites) { if (!pred(s)) continue; const d = D(from, s); if (d < bd && d > 6) { bd = d; best = s; } }
  return best;
}

function run(ground, size, order) {
  const g = fresh();
  const s = GROUND[ground](g);
  if (!s) return { error: 'staging failed' };
  if (order === 'capture' && !s.site) return null;
  const units = spawnBlock(g, g.civs[0], s.from, s.dir, size);
  if (units.length < size * .9) return { error: `spawned ${units.length}/${size}` };
  // attack: the client's right-click on a visible enemy (a squad at the goal; on enemy ground its headquarters), kept in
  // sight by a spotter of ours beside it; both invulnerable and holding fire (the walk there is measured, not the fight)
  let foe = null;
  if (order === 'attack') {
    const hq = ground === 'enemy' && g.buildings.get(home(g, 1).hq);
    foe = hq || g.spawn(g.civs[1], 'rifle_squad', s.goal, .02) || g.spawn(g.civs[1], 'rifle_squad', s.goal, .5);
    const spot = g.spawn(g.civs[0], 'rifle_squad', foe, 1.2) || g.spawn(g.civs[0], 'rifle_squad', foe, 2);
    if (!foe || !spot) return { error: 'attack staging failed' };
    for (const o of [foe, spot]) { o.hp = o.maxHp = 1e7; o.stance = 'holdFire'; }
    spot.mode = 'guard';
  }
  for (let i = 0; i < 12; i++) g.tick();   // the fog catches up with the spotter
  // route() calls and failures from here on (the order and everything it causes)
  const nav = g.nav, real = nav.route.bind(nav), fails = {};
  let routes = 0, failed = 0;
  nav.route = (a, b, d, ...rest) => { routes++; nav.lastFail = null; const p = real(a, b, d, ...rest); if (!p && !d?.air) { failed++; const k = nav.lastFail || 'other'; fails[k] = (fails[k] || 0) + 1; } return p; };
  const statsBefore = JSON.parse(JSON.stringify(g.navStats || {}));
  const ids = units.map((u) => u.id), ground0 = units.filter((u) => !ACTION_UNITS[u.type].air);
  const cmd = order === 'capture' ? { c: 'capture', units: ids, site: s.site.id } : order === 'attack' ? { c: 'attack', units: ids, target: foe.id } : { c: 'move', units: ids, point: s.goal, ...(order === 'amove' && { attackMove: true }) };
  const t0 = process.hrtime.bigint();
  const reply = g.command(0, cmd);
  const orderMs = Number(process.hrtime.bigint() - t0) / 1e6;
  const start = new Map(units.map((u) => [u.id, { x: u.x, z: u.z, yaw: u.yaw }]));
  const target = order === 'capture' ? s.site : order === 'attack' ? foe : s.goal;
  // the destination area: the formation's extent round the point (and the site zone for a capture)
  const spacing = .6, areaR = Math.max(order === 'capture' ? s.site.radius : 0, Math.sqrt(size * 1.5) * spacing * .75 + 2);
  const straight = D(s.from, target), pace = Math.min(...ground0.map((u) => ACTION_UNITS[u.type].speed)) * .7;
  const maxT = Math.min(240, Math.max(60, straight / pace * 3 + 40)), ticks = Math.round(maxT * 10);
  const slot = new Map(), moved2 = new Set(), everMoved = new Set(), arrivedSlot = new Map(), arrivedArea = new Map();
  let noOrder0 = 0, msTicks = 0, t90 = null, t95 = null;
  const hasOrder = (u) => !!(u.goal || u.groupJob || u.attack || u.orders?.length || u.captureWait != null);
  for (const u of ground0) if (!hasOrder(u)) noOrder0++;
  for (let k = 1; k <= ticks; k++) {
    const a = process.hrtime.bigint();
    g.tick(); g.outbox.length = 0;
    msTicks += Number(process.hrtime.bigint() - a) / 1e6;
    const t = k / 10;
    let inArea = 0;
    for (const u of ground0) {
      if (u.hp <= 0 || !g.units.has(u.id)) continue;
      if (!slot.has(u.id) && u.goal && !u.groupJob) slot.set(u.id, { x: u.goal.x, z: u.goal.z });
      const dd = D(start.get(u.id), u), turn = Math.abs(Math.atan2(Math.sin(u.yaw - start.get(u.id).yaw), Math.cos(u.yaw - start.get(u.id).yaw)));
      // responding: driven off its spot, or turning on it toward the way (a tracked hull pivots before it drives)
      if (dd > .12 || turn > .3) { everMoved.add(u.id); if (t <= 2.05) moved2.add(u.id); }
      const sl = slot.get(u.id), r = ACTION_UNITS[u.type].radius;
      if (!arrivedSlot.has(u.id) && sl && !u.goal && !u.groupJob && D(u, sl) <= 1 + 2 * r) arrivedSlot.set(u.id, t);
      if (D(u, target) <= areaR) { inArea++; if (!arrivedArea.has(u.id)) arrivedArea.set(u.id, t); } else arrivedArea.delete(u.id);
    }
    if (flags.late && k === 21) for (const u of ground0) if (!moved2.has(u.id)) console.error('not moving at 2 s:', u.id, u.type.padEnd(13), 'goal', !!u.goal, 'job', u.groupJob, 'path', u.path?.length, 'v', Math.hypot(u.vx, u.vz).toFixed(3), 'yaw err', u.goal ? (Math.atan2(Math.sin(Math.atan2(dxBetween(u.x, (u.path[0] || u.goal).x), (u.path[0] || u.goal).z - u.z) - u.yaw), Math.cos(Math.atan2(dxBetween(u.x, (u.path[0] || u.goal).x), (u.path[0] || u.goal).z - u.z) - u.yaw))).toFixed(2) : '-', 'convoy', u.convoy, 'blk', u.blocked, 'wait', u.routeWait, 'replan', u.replanWant, 'cw', u.crossWait, 'wc', u.waitingCrossing, 'press', u.pressedUntil, 'tgt', u.target, 'halt', u.haltAt, 'setup', u.setupUntil, 'mode', u.mode, 'paceMul', u.paceMul, 'skip', u.skipUntil, 'speed', u.speed, 'posture', u.posture);
    if (t90 == null && inArea >= ground0.length * .9) t90 = t;
    if (t95 == null && inArea >= ground0.length * .95) t95 = t;
    if (inArea >= ground0.length && ground0.every((u) => !u.goal)) break;
    if (t > straight / pace + 30 && t95 != null && t > t95 + 15) break;
  }
  nav.route = real;
  const n = ground0.length, live = ground0.filter((u) => u.hp > 0);
  const stragglers = live.filter((u) => D(u, target) > areaR);
  const stuck = {}, sb = statsBefore.stuck || {}, sa = g.navStats?.stuck || {};
  for (const k in sa) if ((sa[k] || 0) - (sb[k] || 0)) stuck[k] = sa[k] - (sb[k] || 0);
  const delta = (k) => (g.navStats?.[k] || 0) - (statsBefore[k] || 0);
  const why = {};
  for (const u of stragglers) {
    const k = !everMoved.has(u.id) ? (u.goal ? 'neverMoved:order' : 'neverMoved:noOrder') : u.goal ? 'outWithOrder' : 'stoppedShort';
    why[k] = (why[k] || 0) + 1;
  }
  if (flags.trace) for (const u of stragglers.slice(0, 30)) console.error(ground, size, order, u.id, u.type.padEnd(13), 'moved', everMoved.has(u.id), 'goal', !!u.goal, 'left', D(u, target).toFixed(1), 'slot', slot.get(u.id) ? D(slot.get(u.id), target).toFixed(1) : '-', 'path', u.path?.length, 'blk', u.blocked, 'stall', u.stall, 'attack', u.attack || 0, 'mode', u.mode);
  return {
    ground, size, order, map: MAP, seed: SEED, n, reply: reply?.error ? 'ERR: ' + reply.error : (reply?.placed ?? '-'),
    start2s: +(moved2.size / n).toFixed(3), noOrder: noOrder0, arrive: +((n - stragglers.length) / n).toFixed(3),
    arriveSlot: +(arrivedSlot.size / n).toFixed(3), t90, t95, straightT: +(straight / pace).toFixed(1),
    neverMoved: n - everMoved.size, stragglers: stragglers.length, why,
    routes, routeFail: failed, failRate: routes ? +(failed / routes).toFixed(3) : 0, fails,
    fallback: delta('fallbackGoal') + delta('fallbackFine') + delta('fallbackCut') + delta('fallbackWalls'), cutOff: delta('cutOff'),
    gaveUp: stuck.gaveUp || 0, stuck, orderMs: +orderMs.toFixed(1), msTick: +(msTicks / Math.max(1, ticks)).toFixed(2),
  };
}

const out = [];
for (const mp of MAPS) for (const sd of SEEDS) {
  MAP = mp; SEED = sd;
  for (const ground of GROUNDS) for (const size of SIZES) for (const order of ORDERS) {
    let r;
    try { r = run(ground, size, order); } catch (e) { r = { error: String(e.stack || e).split('\n').slice(0, 3).join(' | ') }; }
    if (r === null) continue;
    r = { ground, size, order, map: mp, seed: sd, ...r };
    out.push(r);
    console.log(flags.v ? JSON.stringify(r) : [r.map, r.ground.padEnd(6), String(r.size).padStart(3), r.order.padEnd(7),
      r.error ? 'ERROR ' + r.error : `start2s ${r.start2s} noOrder ${r.noOrder} arrive ${r.arrive} slot ${r.arriveSlot} t90 ${r.t90} t95 ${r.t95} (straight ${r.straightT}) never ${r.neverMoved} strag ${r.stragglers} ${JSON.stringify(r.why)} routes ${r.routes} fail ${r.routeFail} ${JSON.stringify(r.fails)} fb ${r.fallback} cut ${r.cutOff} gaveUp ${r.gaveUp} order ${r.orderMs}ms tick ${r.msTick}ms`].join(' '));
  }
}
// summary: per order and size, the worst start / arrive share across grounds
const sum = {};
for (const r of out) { if (r.error) continue; const k = r.order + ' ' + r.size; const s = sum[k] ??= { cases: 0, start2sMin: 1, arriveMin: 1, arriveMean: 0, noOrder: 0, never: 0, routes: 0, fails: 0 };
  s.cases++; s.start2sMin = Math.min(s.start2sMin, r.start2s); s.arriveMin = Math.min(s.arriveMin, r.arrive); s.arriveMean += r.arrive; s.noOrder += r.noOrder; s.never += r.neverMoved; s.routes += r.routes; s.fails += r.routeFail; }
for (const k in sum) { sum[k].arriveMean = +(sum[k].arriveMean / sum[k].cases).toFixed(3); console.log('SUMMARY', k.padEnd(12), JSON.stringify(sum[k])); }
if (flags.json) fs.writeFileSync(String(flags.json), JSON.stringify({ cases: out, summary: sum }, null, 1));
