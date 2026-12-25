// Pathing probe (fb/pathing, 2026-12-23, user: "Check recent pathing issues in games to make it better"): AI-only matches,
// headless in worker threads, following every ground move order (actionOrders.PATH_DIAG: an order assigned to a unit, or a
// queued one taken up) to its end. Per order:
//   - outcome: arrived (ended within 1 + 2r of its own goal), halted short (ended further off), gave up (stuck ladder),
//     superseded (a new order first), died, still open at the end
//   - time to arrive against the straight-line time at the unit's cruising pace (time ratio)
//   - distance driven against the straight line (detour ratio), for orders of 6+ units with no combat on the way
//   - stuck: 8+ seconds in a row with a goal, no combat for 3 s and under .15 moved a second (where: bridge, river or
//     ford hex, a base court, forest, open ground; how crowded)
// Plus tick cost (ms a tick, p99 tick, ms a tick per 1,000 units) and the stuck-ladder counters. Usage:
//   node tools/path-probe.mjs [maps=id,id[:horde]] [seeds=1,2] [minutes=30] [--workers=N] [--sim=dir] [--out=file.json] [--from=file.json]
import fs from 'node:fs';
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const DEFAULT_MAPS = 'hollow_vale:horde,saltcliff:horde,stepping_stones,saltmarsh_estuary,mill_crossing:horde,last_bastion:horde,fortress_pass,twin_rivers,iron_front';
const [mapsArg = DEFAULT_MAPS, seedsArg = '1,2', minutesArg = '30'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const poolSize = Math.max(1, Number(flags.workers) || Math.min(3, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import(job.sim + 'actionDefinitions.js');
const orders = await import(job.sim + 'actionOrders.js');
const { T } = await import(job.sim + 'constants.js');
const { tileAt } = await import(job.sim + 'actionNavigation.js');
const { NB } = await import(job.sim + 'hex.js');
const P = ['warlord', 'merchant', 'builder'];
const slots = Array.from({ length: job.players }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
let g;
if (job.save) {
  const zlib = await import('node:zlib'), fs = await import('node:fs');
  const { restoreGame } = await import(job.sim + 'persist.js');
  g = restoreGame(JSON.parse(zlib.gunzipSync(fs.readFileSync(job.save)).toString()).game);
} else g = new ActionGame({ id: 'path-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots,
  ...(job.horde ? { objective: 'horde', teamSize: job.players, rules: { blightMode: 'survival', blightDifficulty: 'veteran' } } : {}) });
const D = orders.PATH_DIAG;
const dist = (a, b) => Math.hypot(g.dx(b.x, a.x), a.z - b.z);
const open = new Map();   // unit id -> episode
const done = [];
const out = { arrived: 0, short: 0, gaveUp: 0, superseded: 0, died: 0, open: 0 };
const byMode = {};
const stuckWhere = {}, stuckSpots = new Map();
let stuckEpisodes = 0, stuckSec = 0, orderSec = 0;
const where = (u) => {
  const t = u.tile, w = g.world, def = ACTION_UNITS[u.type];
  if (g.nav.roadOnly?.(t, def)) return 'bridge';
  // combined-check2 (citywalls): pressed against a city wall piece or gate
  for (const b of g.buildings.values()) if (ACTION_BUILDINGS[b.type]?.wall && dist(u, b) < 1.0) return ACTION_BUILDINGS[b.type].passable ? 'gate' : 'wall';
  if (w.river[t]) return 'river/ford';
  for (const s of g.sites) if (s.slots && s.owner >= 0 && dist(u, s) < 4.5) return 'base court';
  if (w.terr[t] === T.FOREST) return 'forest';
  if (w.terr[t] === T.MARSH) return 'marsh';
  return 'open';
};
// fb/rubble: what destruction stands beside a stuck unit (first match wins): a wreck hull within .6 of its body, a rubble
// heap (g.rubble, when the sim has it), a ruin on its hex or beside it, wall-breach rubble, a crater on its hex; else none
const stuckDestr = {};
let destrSec = 0;
const destr = (u) => {
  const ud = ACTION_UNITS[u.type], rr = ud.radius + .6;
  const ring = (t) => { const out = [t]; for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) out.push(n); } return out; };
  const tiles = ring(u.tile);
  for (const t of tiles) for (const w of g.wrecks?.get(t) || []) if (w.x != null && !w.air && Math.hypot(g.dx(u.x, w.x), w.z - u.z) < rr) return 'wreck';
  if (g.rubble?.size) for (const t of tiles) for (const h of g.rubble.get(t) || []) if (Math.hypot(g.dx(u.x, h.x), h.z - u.z) < (h.r || .3) + rr) return 'rubble';
  for (const t of tiles) if (g.ruins?.has(t)) return 'ruin';
  for (const s of g.sites) if (s.wallRubble?.length && dist(u, s) < (s.wallR || 3) + 1) return 'breach';
  if (g.craters?.has(u.tile)) return 'crater';
  return 'none';
};
// citywalls3: what a unit stuck in a base court was doing (--trace lists them): whose base, inside or outside its wall,
// where its goal lies, its order mode, path and blocking state, and what stands next to it
const traces = [];
// fb/necks: body at (x, z) touches ground its class cannot enter (centre or a rim probe on another hex at infinite cost)
const TE = (x, z, ud) => {
  const t = tileAt(x, z);
  if (t < 0 || !Number.isFinite(g.nav.cost(t, x, z, ud))) return true;
  for (let d = 0; d < 4; d++) {
    const xx = x + (d < 2 ? (d === 0 ? 1 : -1) * ud.radius : 0), zz = z + (d >= 2 ? (d === 2 ? 1 : -1) * ud.radius : 0), n = tileAt(xx, zz);
    if (n !== t && (n < 0 || !Number.isFinite(g.nav.cost(n, xx, zz, ud)))) return true;
  }
  return false;
};
const trace = (u, ep) => {
  let site = null, best = Infinity;
  for (const s of g.sites) if (s.slots && s.owner >= 0) { const d = dist(u, s); if (d < best) { best = d; site = s; } }
  const piece = [...g.buildings.values()].find((b) => b.site === site?.id && b.wr !== undefined);
  const R = piece?.wr ?? 0, gd = site ? dist(ep.goal, site) : 0;
  let near = null, nd = Infinity;
  for (const b of g.buildings.values()) { const d = dist(u, b) - (ACTION_BUILDINGS[b.type]?.radius || 0); if (d < nd) { nd = d; near = b; } }
  let crowd = 0; for (const v of g.units.values()) if (v !== u && dist(u, v) < .8) crowd++;
  const rel = !site ? '-' : site.owner === u.owner ? 'own' : g.hostile(site.owner, u.owner) ? 'hostile' : 'ally';
  // fb/necks: the ground round it: hexes beside it its class cannot enter, its hex road-only for it, and its clearance
  // (the nearest point in 16 directions, out to .8, where its body cannot stand)
  const ud = ACTION_UNITS[u.type];
  let imp = 0;
  for (let d = 0; d < 6; d++) { const n = NB[u.tile * 6 + d]; if (n < 0 || !Number.isFinite(g.nav.centreCost(n, ud))) imp++; }
  let clr = .8;
  for (let k = 0; k < 16 && ud.move !== 'air'; k++) { const a = k * Math.PI / 8; for (let r = .05; r < clr; r += .05) if (!g.nav.canStand(u.x + Math.sin(a) * r, u.z + Math.cos(a) * r, ud)) { clr = r; break; } }
  const ro = !!g.nav.roadOnly?.(u.tile, ud), road = g.world.road[u.tile] | 0;
  // what holds it on the way to its next waypoint (.1 to .3 ahead): terrain its class cannot enter, a structure / rock /
  // wreck, or nothing (other units); and how far its hull faces off that way
  let ahead = '-', off = 0;
  const wp = u.path?.[0];
  if (wp && ud.move !== 'air') {
    const ax = g.dx(u.x, wp.x), az = wp.z - u.z, al = Math.hypot(ax, az) || 1;
    off = +Math.abs(Math.atan2(Math.sin(Math.atan2(ax, az) - (u.yaw || 0)), Math.cos(Math.atan2(ax, az) - (u.yaw || 0)))).toFixed(2);
    ahead = 'units';
    for (const r of [.1, .2, .3]) {
      const x = u.x + ax / al * r, z = u.z + az / al * r;
      if (!g.nav.canStand(x, z, ud)) { ahead = TE(x, z, ud) ? "terrain" : "struct"; break; }
    }
  }
  return { t: Math.round(g.time), type: u.type, mode: ep.mode, rel, imp, ro, road, ahead, off, clr: +clr.toFixed(2), r: +best.toFixed(2), R: +R.toFixed(2), goalR: +gd.toFixed(2), line: +ep.line.toFixed(1),
    path: u.path.length, blocked: u.blocked | 0, near: near ? near.type + (near.done ? '' : '*') + '@' + nd.toFixed(2) : '-', crowd, attack: u.attack || 0, x: +u.x.toFixed(1), z: +u.z.toFixed(1) };
};
const engOut = { arrived: 0, short: 0, gaveUp: 0, superseded: 0, died: 0, open: 0 }, stuckDur = [];
let wedgedSec = 0;
const end = (ep, kind) => {
  open.delete(ep.id);
  if (ep.still >= 8) stuckDur.push(ep.still);
  if (kind === 'stopped') {
    const u = g.units.get(ep.id), r = ACTION_UNITS[ep.type].radius;
    kind = u && dist(u, ep.goal) <= 1 + 2 * r ? 'arrived' : 'short';
  }
  // engineers (automatic base workers) are counted apart: their job logic ends most of their orders, not the pathing
  if (ep.eng) { engOut[kind]++; return; }
  out[kind]++;
  const m = byMode[ep.mode] ??= { n: 0, arrived: 0, short: 0, gaveUp: 0 };
  m.n++; if (m[kind] != null) m[kind]++;
  if (kind === 'arrived' && !ep.fought && ep.line >= 6) done.push([+(ep.drove / ep.line).toFixed(3), +((g.time - ep.t0) / (ep.line / ep.pace)).toFixed(3), ep.cls]);
  if (kind === 'short') { const u = g.units.get(ep.id); if (u) (out.shortFar ??= []).push(+dist(u, ep.goal).toFixed(2)); }
};
D.on = true;
D.start = (game, u, mode) => {
  const def = ACTION_UNITS[u.type];
  if (def.air || !u.goal) return;
  const prev = open.get(u.id);
  if (prev) end(prev, prev.goal === u.goal ? 'stopped' : 'superseded');
  const line = dist(u, u.goal);
  if (line < 1.5) return;
  open.set(u.id, { id: u.id, type: u.type, cls: def.move, mode, goal: u.goal, t0: g.time, line, drove: 0, px: u.x, pz: u.z,
    pace: def.speed * orders.GROUND_PACE, fought: false, still: 0, stuck: false, eng: !!u.auto });
};
D.gaveUp = (game, u) => { const ep = open.get(u.id); if (ep) end(ep, 'gaveUp'); };
const stops = {};
D.stop = (game, u, advance) => {
  const ep = open.get(u.id);
  if (!ep || u.goal !== ep.goal || ep.eng) return;
  const off = dist(u, ep.goal);
  if (off <= 1 + 2 * ACTION_UNITS[u.type].radius) return;
  const st = new Error().stack.split('\\n').slice(3, 5).map((l) => l.replace(/.*[\\/]([\\w.]+:\\d+):\\d+\\)?$/, '$1').trim()).join(' < ');
  const k = (advance ? 'adv ' : 'halt ') + (u.path.length ? 'path ' : 'nopath ') + st;
  const s = stops[k] ??= { n: 0, off: 0, far: 0 }; s.n++; s.off += off; if (off > 6) s.far++;
};
// city walls (combined-check2): pieces seen, sites walled, siege unit-seconds (a unit's target is a wall piece), and
// what became of each walled base (its HQ fell, or it changed hands)
const wallSeen = new Map(), walledSites = new Map();
let siegeSec = 0;
const wallSample = () => {
  for (const b of g.buildings.values()) if (ACTION_BUILDINGS[b.type]?.wall) {
    if (!wallSeen.has(b.id)) wallSeen.set(b.id, b.site);
    if (!walledSites.has(b.site)) { const st = g.sites.find((x) => x.id === b.site); walledSites.set(b.site, { at: g.time, owner: st?.owner, fell: null }); }
  }
  for (const [id, w] of walledSites) if (w.fell == null) { const st = g.sites.find((x) => x.id === id); if (st && (!st.hq || st.owner !== w.owner)) w.fell = Math.round(g.time - w.at); }
  for (const u of g.units.values()) if (u.target && ACTION_BUILDINGS[g.buildings.get(u.target)?.type]?.wall) siegeSec++;
};
let error = null, tickMs = 0, ticks = 0, unitTicks = 0;
const tickHist = [];
const t0 = performance.now();
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    const a = performance.now();
    g.tick(); g.outbox.length = 0;
    const ms = performance.now() - a;
    tickMs += ms; ticks++; unitTicks += g.units.size; tickHist.push(ms);
    if (i % 10) continue;
    wallSample();
    for (const ep of open.values()) {
      const u = g.units.get(ep.id);
      if (!u || u.hp <= 0) { end(ep, 'died'); continue; }
      const step = Math.hypot(g.dx(ep.px, u.x), u.z - ep.pz);
      ep.drove += step; ep.px = u.x; ep.pz = u.z;
      if (g.time - (u.lastCombat ?? -99) < 3 || u.target) { ep.fought = true; ep.still = 0; continue; }
      const resumed = u.tacticalResume?.goal === ep.goal;
      if (u.goal !== ep.goal && !resumed) { end(ep, 'stopped'); continue; }
      orderSec++;
      if (step < .15 && u.goal === ep.goal) {
        if (++ep.still === 8) {
          stuckEpisodes++; ep.stuck = true;
          const k = where(u); stuckWhere[k] = (stuckWhere[k] || 0) + 1;
          const dk = destr(u); stuckDestr[dk] = (stuckDestr[dk] || 0) + 1; ep.destr = dk;
          let crowd = 0; for (const v of g.units.values()) if (v !== u && v.owner === u.owner && Math.abs(v.x - u.x) < 1.5 && Math.abs(v.z - u.z) < 1.5) crowd++;
          if (traces.length < 150) traces.push({ where: k, destr: dk, ...trace(u, ep) });
          const key = u.tile; const s = stuckSpots.get(key) || { t: key, n: 0, crowd: 0, where: k, cls: {} }; s.n++; s.crowd += crowd; s.cls[ep.cls] = (s.cls[ep.cls] || 0) + 1; stuckSpots.set(key, s);
        }
        if (ep.still >= 8) { stuckSec++; if (ep.destr && ep.destr !== 'none') destrSec++; }
      } else { if (ep.still >= 8) stuckDur.push(ep.still); ep.still = 0; }
      if (ep.cls !== 'infantry' && u.blocked >= 30 && u.path[0]) {
        const want = Math.atan2(g.dx(u.x, u.path[0].x), u.path[0].z - u.z), e = Math.abs(Math.atan2(Math.sin(want - u.yaw), Math.cos(want - u.yaw)));
        if (e > .6) wedgedSec++;
      }
    }
  }
} catch (e) { error = String(e.stack || e); }
for (const ep of [...open.values()]) { open.delete(ep.id); out.open++; }
tickHist.sort((x, y) => x - y);
const spots = [...stuckSpots.values()].sort((x, y) => y.n - x.n).slice(0, 8).map((s) => ({ ...s, crowd: +(s.crowd / s.n).toFixed(1) }));
parentPort.postMessage({ map: job.id + (job.horde ? ':horde' : ''), seed: job.seed, players: job.players, error, length: Math.round(g.time), over: !!g.over,
  wall: Math.round((performance.now() - t0) / 1000), out, engOut, stuckDur, wedgedSec, byMode, done, stuckEpisodes, stuckSec, orderSec, stuckWhere, stuckDestr, destrSec, rubble: { stats: g.rubbleStats || null, heaps: g.rubbleCount || 0, wrecks: [...(g.wrecks?.values() || [])].reduce((n, l) => n + l.length, 0) }, spots,
  tick: { mean: tickMs / Math.max(1, ticks), p99: tickHist[Math.floor(tickHist.length * .99)] || 0, perK: tickMs / Math.max(1, unitTicks) * 1000, units: Math.round(unitTicks / Math.max(1, ticks)) },
  stuck: { ...(g.navStats?.stuck || {}) }, stops, traces,
  walls: { pieces: wallSeen.size, destroyed: [...wallSeen.keys()].filter((id) => !g.buildings.has(id)).length, sites: walledSites.size,
    fell: [...walledSites.values()].filter((w) => w.fell != null).length, fellAfter: [...walledSites.values()].filter((w) => w.fell != null).map((w) => w.fell), siegeSec },
  winner: g.winner ?? g.result?.winner ?? null, nav: { ...(g.navStats || {}), stuck: undefined, stuckLog: undefined }, log: (g.navStats?.stuckLog || []).slice(-12) });
`;

function run(job) {
  return new Promise((resolve) => {
    const worker = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 3072 } });
    worker.once('message', (m) => { resolve(m); worker.terminate(); });
    worker.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}

const jobs = [];
for (const spec of mapsArg.split(',')) {
  // save=<file.json.gz>[@size]: a match save (gs://stem-471602-se-snapshots/matches/), run on from where it was saved
  if (spec.startsWith('save=')) { const [file, size] = spec.slice(5).split('@'); jobs.push({ id: file.replace(/.*[\\/]/, '').replace(/\.json\.gz$/, ''), size: Number(size), players: 0, seed: 0, minutes, sim: SIM, save: file }); continue; }
  const [id, mode] = spec.split(':'), def = MAP_CATALOG.find((m) => m.id === id);
  if (!def) { console.error('unknown map ' + id); continue; }
  for (const seed of seeds) jobs.push({ id, size: def.size, players: def.players, seed, minutes, sim: SIM, horde: mode === 'horde' });
}
const results = flags.from ? JSON.parse(fs.readFileSync(String(flags.from), 'utf8')) : [];
let next = flags.from ? jobs.length : 0;
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    console.error(`${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${Math.round(r.length / 60)} min, ${r.wall}s wall`}`);
  }
}));
if (flags.out) fs.writeFileSync(String(flags.out), JSON.stringify(results));

// ---- summary
const ok = results.filter((r) => !r.error);
const pct = (a, b) => b ? (100 * a / b).toFixed(1) + ' %' : '-';
const med = (a) => { const v = a.filter((x) => x != null).sort((x, y) => x - y); return v.length ? v[Math.floor(v.length / 2)] : null; };
const q = (a, f) => { const v = a.slice().sort((x, y) => x - y); return v.length ? v[Math.floor((v.length - 1) * f)] : null; };
const f2 = (x) => x == null ? '-' : (+x).toFixed(2);
const sum = (k) => ok.reduce((n, r) => n + (r.out[k] || 0), 0);
const lines = [`# Pathing probe: ${ok.length} matches (${[...new Set(ok.map((r) => r.map))].join(', ')}; seeds ${seeds.join(',')}; ${minutes} min cap)`, ''];
const rowsFor = (set, label) => {
  const s = (k) => set.reduce((n, r) => n + (r.out[k] || 0), 0);
  const ended = s('arrived') + s('short') + s('gaveUp'), all = ended + s('superseded') + s('died') + s('open');
  const d = set.flatMap((r) => r.done), det = d.map((x) => x[0]), tr = d.map((x) => x[1]);
  const st = set.reduce((n, r) => n + r.stuckEpisodes, 0);
  const tick = set.map((r) => r.tick);
  return `| ${label} | ${all} | ${pct(s('arrived'), ended)} | ${pct(s('short'), ended)} | ${pct(s('gaveUp'), ended)} | ${pct(st, all)} | ${pct(set.reduce((n, r) => n + r.stuckSec, 0), set.reduce((n, r) => n + r.orderSec, 0))} | ${f2(med(det))} / ${f2(q(det, .9))} | ${f2(med(tr))} / ${f2(q(tr, .9))} | ${f2(tick.reduce((n, t) => n + t.mean, 0) / Math.max(1, tick.length))} | ${f2(Math.max(0, ...tick.map((t) => t.p99)))} |`;
};
lines.push('| Set | orders | arrived | halted short | gave up | orders stuck 8 s+ | order-time stuck | detour med / p90 | time ratio med / p90 | tick ms | p99 tick ms |', '|---|---|---|---|---|---|---|---|---|---|---|');
lines.push(rowsFor(ok, 'all'));
for (const m of [...new Set(ok.map((r) => r.map))]) lines.push(rowsFor(ok.filter((r) => r.map === m), m));
const eo = {}; for (const r of ok) for (const [k, n] of Object.entries(r.engOut || {})) eo[k] = (eo[k] || 0) + n;
const eEnded = (eo.arrived || 0) + (eo.short || 0) + (eo.gaveUp || 0);
lines.push('', `Engineers (apart): ${Object.values(eo).reduce((a, b) => a + b, 0)} orders, arrived ${pct(eo.arrived || 0, eEnded)}, halted short ${pct(eo.short || 0, eEnded)}, gave up ${eo.gaveUp || 0}`);
const dur = ok.flatMap((r) => r.stuckDur || []);
lines.push(`Stuck episodes (8 s+), seconds held: n ${dur.length}, median ${med(dur) ?? '-'}, p90 ${q(dur, .9) ?? '-'}, max ${dur.length ? Math.max(...dur) : '-'}, total ${dur.reduce((a, b) => a + b, 0)}`);
lines.push(`Vehicles held 3 s+ facing away from their way (wedged vehicle-seconds): ${ok.reduce((n, r) => n + (r.wedgedSec || 0), 0)}`);
const where = {}; for (const r of ok) for (const [k, n] of Object.entries(r.stuckWhere)) where[k] = (where[k] || 0) + n;
const RS = {}; let heaps = 0, wrecksLeft = 0; for (const r of ok) { heaps += r.rubble?.heaps || 0; wrecksLeft += r.rubble?.wrecks || 0; for (const [k, n] of Object.entries(r.rubble?.stats || {})) RS[k] = (RS[k] || 0) + n; }
lines.push('', `Rubble at the end (sum of matches): heaps ${heaps}, wrecks standing ${wrecksLeft}; wrecks turned to scrap: ${Object.entries(RS).map(([k, n]) => `${k} ${n}`).join(', ') || '-'}`);
const DS = {}; for (const r of ok) for (const [k, n] of Object.entries(r.stuckDestr || {})) DS[k] = (DS[k] || 0) + n;
lines.push('', `Stuck episodes by destruction beside them: ${Object.entries(DS).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}`).join(', ')}; seconds held beside destruction ${ok.reduce((n, r) => n + (r.destrSec || 0), 0)}`);
lines.push('', `Stuck episodes by place: ${Object.entries(where).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}`).join(', ')}`);
const S = {}; for (const r of ok) for (const [k, n] of Object.entries(r.stuck || {})) S[k] = (S[k] || 0) + n;
lines.push(`Stuck ladder: ${Object.entries(S).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${n}`).join(', ')}`);
const modes = {}; for (const r of ok) for (const [k, m] of Object.entries(r.byMode)) { const o = (modes[k] ??= { n: 0, arrived: 0, short: 0, gaveUp: 0 }); for (const f in m) o[f] += m[f]; }
lines.push(`By mode: ${Object.entries(modes).map(([k, m]) => `${k} ${m.n} (arrived ${m.arrived}, short ${m.short}, gave up ${m.gaveUp})`).join('; ')}`);
const short = ok.flatMap((r) => r.out.shortFar || []);
lines.push(`Halted short, distance off goal: median ${f2(med(short))}, p90 ${f2(q(short, .9))}`);
const cls = {}; for (const r of ok) for (const [dr, tr, c] of r.done) (cls[c] ??= []).push(dr);
lines.push(`Detour median by class: ${Object.entries(cls).map(([c, a]) => `${c} ${f2(med(a))} (n ${a.length})`).join(', ')}`);
lines.push(`Units (mean) / ms a tick per 1,000 units: ${Math.round(ok.reduce((n, r) => n + r.tick.units, 0) / Math.max(1, ok.length))} / ${f2(ok.reduce((n, r) => n + r.tick.perK, 0) / Math.max(1, ok.length))}`);
const ST = {}; for (const r of ok) for (const [k, s] of Object.entries(r.stops || {})) { const o = (ST[k] ??= { n: 0, off: 0, far: 0 }); o.n += s.n; o.off += s.off; o.far += s.far; }
lines.push('', 'Halts short of the goal, by caller (n, mean distance off, n over 6 off):');
for (const [k, s] of Object.entries(ST).sort((a, b) => b[1].n - a[1].n).slice(0, 14)) lines.push(`- ${k}: ${s.n}, ${f2(s.off / s.n)}, ${s.far}`);
// combined-check2: match outcomes and city walls
lines.push('', 'Matches (length min, ended, walled bases / fell, wall pieces / destroyed, siege unit-s):');
for (const r of ok) lines.push(`- ${r.map} s${r.seed} (${r.players}p): ${Math.round(r.length / 60)} min, ${r.over ? 'ended' : 'open at cap'}${r.walls ? `, walls ${r.walls.sites} / ${r.walls.fell}${r.walls.fellAfter?.length ? ' (after ' + r.walls.fellAfter.map((x) => Math.round(x / 60) + 'm').join(' ') + ')' : ''}, pieces ${r.walls.pieces} / ${r.walls.destroyed}, siege ${r.walls.siegeSec}` : ''}`);
lines.push(`Ended: ${ok.filter((r) => r.over).length} of ${ok.length}; mean length ${Math.round(ok.reduce((n, r) => n + r.length, 0) / Math.max(1, ok.length) / 60)} min`);
if (flags.trace) for (const r of ok) for (const t of r.traces || []) lines.push(`${r.map} s${r.seed} stuck ${JSON.stringify(t)}`);
if (flags.spots) for (const r of ok) lines.push(`${r.map} s${r.seed} spots: ${r.spots.map((s) => `t${s.t} ${s.where} x${s.n} crowd ${s.crowd} ${Object.keys(s.cls).join('/')}`).join('; ')}`);
console.log(lines.join('\n'));
