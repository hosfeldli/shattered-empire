// Walled-base pathing probe (fb/citywalls2, 2026-12-23, user: "Make pathing a priority for this scenario"). Per seed, one
// home base at Tier III with its perimeter and a finished wall ring (several gates), then waves of ordinary move orders:
//   leave    groups inside the compound (rifle squads x3, tanks x2, a convoy of 4 armoured cars) ordered out in 8 directions
//   enter    the same groups outside in 8 directions ordered to spots inside the compound
//   produce  barracks and motor works deliver 10 units each (as production does: spawn, emerge, rally) to rally points
//            outside the walls in 4 directions
//   pass     hostile groups outside ordered past the city to the far side (they must go round, not through a gate)
// Per order: arrived (within 1 + 2r of its goal), time, detour (distance driven / straight line), stuck episodes (8 s with
// a goal and under .15 moved a second; where: gate / wall / court / open), gate queue time (seconds within .5 of a gate's
// band moving under a quarter of its pace). Plus tick cost.
//   node tools/walls-path-probe.mjs [seeds=1,2,3,4] [--sim=dir] [--out=file.json] [--level=1]
import fs from 'node:fs';
import { pathToFileURL } from 'node:url';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [seedsArg = '1,2,3,4'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const seeds = seedsArg.split(',').map(Number);
globalThis.SE_MAP_SIZE = 80; globalThis.SE_WRAP = false;
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import(SIM + 'actionDefinitions.js');
const { addFacility, fortifyBase, openSlots } = await import(SIM + 'actionBases.js');
const { wallDepth } = await import(SIM + 'wallShape.js');
let wallsRaised = null;
try { ({ wallsRaised } = await import(SIM + 'cityWalls.js')); } catch { /* none */ }

const total = { orders: 0, arrived: 0, short: 0, died: 0, stuck: 0, stuckWhere: {}, gateQueue: 0, time: [], detour: [], ratio: [], tickMs: 0, ticks: 0 };
const byWave = {};
const perSeed = [];

for (const seed of seeds) {
  const g = new ActionGame({ id: 'wallprobe-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const me = g.civs[0], foe = g.civs[1];
  const home = g.sites.find((s) => s.owner === me.id && s.hq);
  me.age = 3; me.res = { materials: 1e6, energy: 1e6 }; foe.res = { materials: 1e6, energy: 1e6 };
  home.tier = 3;
  const hq = g.buildings.get(home.hq);
  const slots = openSlots(g, home);
  const fac = {};
  for (const type of ['barracks', 'motor_works']) { const s = slots.shift(); if (s != null) fac[type] = addFacility(g, me, home, type, s, { instant: true }); }
  if (hq) hq.project = null;
  fortifyBase(g, me, home);
  if (hq) hq.project = null;
  const finish = (b) => { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; };
  for (const b of [...g.buildings.values()]) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) finish(b);
  if (flags.level && wallsRaised) wallsRaised(g, home, Number(flags.level));
  g.wallsVer = (g.wallsVer || 0) + 1;
  g.nav.invalidate();
  for (const u of [...g.units.values()]) g.units.delete(u.id);
  g.movers.clear();
  const pieces = [...g.buildings.values()].filter((b) => b.wr !== undefined && b.site === home.id);
  const gates = pieces.filter((b) => ACTION_BUILDINGS[b.type].passable);
  const R = pieces[0]?.wr || 3.4;
  const dist = (a, b) => Math.hypot(g.dx(b.x, a.x), a.z - b.z);
  const pt = (a, r) => ({ x: home.x + Math.sin(a) * r, z: home.z + Math.cos(a) * r });
  const seedOut = { seed, gates: gates.length, pieces: pieces.length, R: +R.toFixed(2), waves: {} };

  // one wave: orders [{ units, goal }], run up to `seconds`
  const runWave = (name, orders, seconds = 100) => {
    const eps = [];
    for (const o of orders) {
      if (!o.units.length) continue;
      // a goal the class cannot reach at all (another region: water, a cliff) is no pathing case
      if (o.goal && g.nav.reachability(o.units[0], o.goal, ACTION_UNITS[o.units[0].type]) !== 'ok') { for (const u of o.units) g.units.delete(u.id); continue; }
      if (o.goal) g.command(o.units[0].owner, { c: 'move', units: o.units.map((u) => u.id), point: o.goal });
      for (const u of o.units) eps.push({ u, goal: o.goal || null, x0: u.x, z0: u.z, drove: 0, lx: u.x, lz: u.z, still: 0, stuck: 0, gateQ: 0, t0: g.time, done: -1, win: [] });
    }
    const w = byWave[name] ??= { orders: 0, arrived: 0, short: 0, stuck: 0, gateQueue: 0, time: [], detour: [] };
    for (let i = 0; i < seconds * 10; i++) {
      const t0 = performance.now();
      g.tick();
      total.tickMs += performance.now() - t0; total.ticks++;
      for (const e of eps) {
        const u = e.u;
        if (e.done >= 0 || !g.units.has(u.id) || u.hp <= 0) continue;
        if (!e.goal && u.goal) e.goal = { x: u.goal.x, z: u.goal.z };   // production: the rally point it was sent to
        const step = Math.hypot(g.dx(e.lx, u.x), u.z - e.lz);
        e.drove += step; e.lx = u.x; e.lz = u.z;
        const d = ACTION_UNITS[u.type], pace = d.speed;
        // within .5 of a gate's band, crawling
        if (step < pace * .1 * .25) for (const b of gates) if (wallDepth(b, u.x, u.z, d.radius + .5) > 0) { e.gateQ += .1; break; }
        e.win.push(step); if (e.win.length > 10) e.win.shift();
        if (i % 10 === 9) {
          const moved = e.win.reduce((s, v) => s + v, 0);
          if (u.goal && moved < .15) { e.still++; if (e.still === 8) { e.stuck++; const wh = where(u); total.stuckWhere[wh] = (total.stuckWhere[wh] || 0) + 1; } } else e.still = 0;
        }
        const r = d.radius;
        if (e.goal && !u.goal && !u.path?.length) {
          e.done = g.time;
          e.arrived = dist(u, e.goal) <= 1 + 2 * r;
        }
      }
      if (eps.every((e) => e.done >= 0 || !g.units.has(e.u.id))) break;
    }
    for (const e of eps) {
      total.orders++; w.orders++;
      const u = e.u, alive = g.units.has(u.id);
      if (!alive) { total.died++; continue; }
      const arrived = e.done >= 0 ? e.arrived : e.goal && dist(u, e.goal) <= 1 + 2 * ACTION_UNITS[u.type].radius;
      if (arrived) {
        total.arrived++; w.arrived++;
        const line = Math.hypot(g.dx(e.x0, e.goal.x), e.goal.z - e.z0), t = (e.done >= 0 ? e.done : g.time) - e.t0;
        total.time.push(t); w.time.push(t);
        if (line > 2) { total.detour.push(e.drove / line); w.detour.push(e.drove / line); total.ratio.push(t / (line / ACTION_UNITS[u.type].speed)); }
      } else { total.short++; w.short++; const wh = 'short:' + name + ':' + where(u) + ':' + u.type; if (flags.verbose) console.error(seed, name, u.type, u.id, 'at', u.x.toFixed(2), u.z.toFixed(2), 'goal', e.goal && e.goal.x.toFixed(2), e.goal && e.goal.z.toFixed(2), 'from', e.x0.toFixed(2), e.z0.toFixed(2), 'home', home.x.toFixed(2), home.z.toFixed(2), 'path', u.path?.length, 'ugoal', !!u.goal, 'blocked', u.blocked); total.stuckWhere[wh] = (total.stuckWhere[wh] || 0) + 1; }
      total.stuck += e.stuck; w.stuck += e.stuck; total.gateQueue += e.gateQ; w.gateQueue += e.gateQ;
    }
    seedOut.waves[name] = { orders: eps.length, arrived: eps.filter((e) => g.units.has(e.u.id) && (e.done >= 0 ? e.arrived : e.goal && dist(e.u, e.goal) <= 1 + 2 * ACTION_UNITS[e.u.type].radius)).length };
    for (const e of eps) if (g.units.has(e.u.id)) { g.units.delete(e.u.id); }
    g.movers.clear();
  };
  const where = (u) => {
    for (const b of pieces) if (g.buildings.has(b.id) && wallDepth(b, u.x, u.z, ACTION_UNITS[u.type].radius + .6) > 0) return ACTION_BUILDINGS[b.type].passable ? 'gate' : 'wall';
    if (dist(u, home) < R) return 'court';
    return 'open';
  };
  const spawnAt = (civ, type, p, n) => {
    const out = [];
    for (let k = 0; k < n; k++) { const q = g.nav.nearest({ x: p.x + (k % 3) * .35 - .35, z: p.z + Math.floor(k / 3) * .35 }, ACTION_UNITS[type], 1.2); const u = q && g.spawn(civ, type, q, .05); if (u) { if (civ !== me) { u.maxHp = u.hp = 1e7; } out.push(u); } }
    return out;
  };
  const kinds = [['rifle_squad', 3], ['tank', 2], ['armored_car', 4]];
  const dirs = Array.from({ length: 8 }, (_, k) => k * Math.PI / 4 + .2);
  // leave: from a spot inside on the far side of the court (so the trip crosses the compound) to R + 6 outward
  for (const [type, n] of kinds) runWave('leave', dirs.map((a) => ({ units: spawnAt(me, type, pt(a + Math.PI * .7, R * .55), n), goal: g.nav.nearest(pt(a, R + 6), ACTION_UNITS[type], 1.5) })));
  // enter: from R + 6 outside to a spot inside past the centre
  for (const [type, n] of kinds) runWave('enter', dirs.map((a) => ({ units: spawnAt(me, type, pt(a, R + 6), n), goal: g.nav.nearest(pt(a + Math.PI * .7, R * .55), ACTION_UNITS[type], 1.2) })));
  // produce: 10 each from the barracks and the motor works, a unit a second, rally points outside in 4 directions
  {
    const orders = [];
    const plan = [['barracks', 'rifle_squad'], ['motor_works', 'tank']];
    for (const [k, [ft]] of plan.entries()) { const b = fac[ft]; if (b) b.rally = g.nav.nearest(pt(k * Math.PI / 2 + .5, R + 5), ACTION_UNITS.tank, 1.5); }
    const eps = [];
    for (let i = 0; i < 10; i++) {
      for (const [ft, type] of plan) {
        const b = fac[ft];
        if (!b) continue;
        if (i === 5) b.rally = g.nav.nearest(pt((ft === 'barracks' ? 2 : 3) * Math.PI / 2 + .5, R + 5), ACTION_UNITS.tank, 1.5);
        const u = g.spawn(me, type, b, 1.2, true);
        if (u) { g.reinforce(b, u); g.emerge(b, u); eps.push(u); }
      }
      for (let t = 0; t < 10; t++) g.tick();
    }
    orders.push(...eps.map((u) => ({ units: [u], goal: null })));
    runWave('produce', orders, 120);
  }
  // pass: hostile groups from R + 5 to the far side R + 5 (round the city)
  for (const [type, n] of kinds) runWave('pass', dirs.slice(0, 4).map((a) => ({ units: spawnAt(foe, type, pt(a, R + 5), n), goal: g.nav.nearest(pt(a + Math.PI, R + 5), ACTION_UNITS[type], 1.5) })), 140);
  perSeed.push(seedOut);
}

const pct = (a, q) => { if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return +s[Math.min(s.length - 1, Math.floor(q * s.length))].toFixed(2); };
const mean = (a) => a.length ? +(a.reduce((s, v) => s + v, 0) / a.length).toFixed(2) : 0;
const summary = {
  orders: total.orders, arrivedPct: +(100 * total.arrived / Math.max(1, total.orders - total.died)).toFixed(1), short: total.short, died: total.died,
  timeMean: mean(total.time), timeP90: pct(total.time, .9), timeRatioMean: mean(total.ratio), detourMean: mean(total.detour), detourP90: pct(total.detour, .9),
  stuckEpisodes: total.stuck, stuckWhere: total.stuckWhere, gateQueueSec: +total.gateQueue.toFixed(1), gateQueuePerOrder: +(total.gateQueue / Math.max(1, total.orders)).toFixed(2),
  tickMs: +(total.tickMs / Math.max(1, total.ticks)).toFixed(3),
  waves: Object.fromEntries(Object.entries(byWave).map(([k, w]) => [k, { orders: w.orders, arrivedPct: +(100 * w.arrived / Math.max(1, w.orders)).toFixed(1), stuck: w.stuck, gateQueueSec: +w.gateQueue.toFixed(1), timeMean: mean(w.time), detourMean: mean(w.detour), detourP90: pct(w.detour, .9) }])),
  perSeed,
};
console.log(JSON.stringify(summary, null, 1));
if (flags.out) fs.writeFileSync(flags.out, JSON.stringify(summary, null, 1));
