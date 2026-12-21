// AI shore-stuck probe (2026-12-21, lane shorestuck): the user's report from a 0.11.0 match on Stepping Stones: "the AI
// grouped all of their troops on the shore and they appeared to be stuck". AI-only matches, headless in worker threads,
// measuring operation troops that stand still far from their objective:
//  - every 5 s, each AI civ's operation troops (aiPlan.troops, ground units) are sampled; a member is "stalled" when it
//    moved under 1.5 in the last 60 s, has not fought for 10 s and stands over 12 from the operation's target;
//  - "shore": the stalled member stands within 2 hexes of water;
//  - an episode: at least 8 members and 40 % of the troops stalled at once, for 90 s or more (reported with where the
//    stalled members stand, their goals and the plan state);
//  - stalled unit-minutes per civ, stalled-on-shore unit-minutes, match length, winner.
// Usage: node tools/ai-shore-stuck.mjs [maps=stepping_stones] [seeds=1,2] [minutes=45] [--sim=dir] [--verbose]
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'stepping_stones', seedsArg = '1,2', minutesArg = '45'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.includes('-') ? (([a, b]) => Array.from({ length: b - a + 1 }, (_, i) => a + i))(seedsArg.split('-').map(Number)) : seedsArg.split(',').map(Number);
const poolSize = Math.max(1, Number(flags.workers) || Math.max(1, os.cpus().length - 2));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(job.sim + 'actionDefinitions.js');
const { isWater } = await import(job.sim + 'constants.js');
const { tileAt } = await import(job.sim + 'actionNavigation.js');
const { NB } = await import(job.sim + 'hex.js');
const slots = Array.from({ length: job.players }, () => ({ human: false, difficulty: 'adaptive', personality: job.personality || 'builder' }));
const g = new ActionGame({ id: 'shore-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots });
const D = (a, b) => Math.hypot(g.dx(a.x, b.x), a.z - b.z);
const N = g.world.terr.length;
// hexes within 2 of water
const shore = new Uint8Array(N);
for (let t = 0; t < N; t++) if (isWater(g.world.terr[t])) { shore[t] = 1; for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) { shore[n] = 1; for (let e = 0; e < 6; e++) { const m = NB[n * 6 + e]; if (m >= 0) shore[m] = 1; } } } }
const trail = new Map();   // unit id -> [x, z] samples every 5 s (13 kept: 60 s)
const civs = g.civs.map((c) => ({ id: c.id, stalled: 0, shore: 0, troops: 0, episodes: [], open: null }));
let error = null;
const t0 = performance.now();
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 50) continue;
    const seen = new Set();
    for (const c of g.civs) {
      if (!c.alive || !c.aiPlan) continue;
      const p = c.aiPlan, m = civs[c.id];
      const target = p.target != null ? g.siteById.get(p.target) : null;
      const troops = (p.troops || []).map((id) => g.units.get(id)).filter((u) => u && u.hp > 0 && !ACTION_UNITS[u.type].air);
      let stalled = [], onShore = 0;
      for (const u of troops) {
        seen.add(u.id);
        let tr = trail.get(u.id); if (!tr) trail.set(u.id, tr = []);
        tr.push(u.x, u.z); if (tr.length > 26) tr.splice(0, 2);
        if (tr.length < 26 || !target) continue;
        if (Math.hypot(g.dx(tr[0], u.x), tr[1] - u.z) >= 1.5 || g.time - (u.lastCombat ?? -99) < 10 || D(u, target) < 12) continue;
        stalled.push(u);
        const t = tileAt(u.x, u.z); if (t >= 0 && shore[t]) onShore++;
      }
      m.troops += troops.length * 5 / 60; m.stalled += stalled.length * 5 / 60; m.shore += onShore * 5 / 60;
      const bad = stalled.length >= 8 && stalled.length >= troops.length * .4;
      if (bad) {
        if (!m.open) m.open = { from: Math.round(g.time), state: p.state, target: p.target, peak: 0 };
        if (stalled.length > m.open.peak) {
          const cx = stalled.reduce((n, u) => n + u.x, 0) / stalled.length, cz = stalled.reduce((n, u) => n + u.z, 0) / stalled.length;
          const goals = new Map();
          for (const u of stalled) { const k = u.goal ? Math.round(u.goal.x) + ',' + Math.round(u.goal.z) : 'none'; goals.set(k, (goals.get(k) || 0) + 1); }
          Object.assign(m.open, { peak: stalled.length, of: troops.length, shore: onShore, at: [+cx.toFixed(1), +cz.toFixed(1)], state: p.state, target: p.target,
            goals: [...goals.entries()].sort((a, b) => b[1] - a[1]).slice(0, 4).map(([k, n]) => k + 'x' + n).join(' '),
            wp: (p.op?.forces || []).filter((f) => f.wp).map((f) => Math.round(f.wp.x) + ',' + Math.round(f.wp.z) + '@' + Math.round(f.wpDist)).join(' '),
            note: p.notes?.[0]?.text });
        }
      } else if (m.open) { m.open.to = Math.round(g.time); if (m.open.to - m.open.from >= 90) m.episodes.push(m.open); m.open = null; }
    }
    if (i % 3000 === 0) for (const id of trail.keys()) if (!seen.has(id)) trail.delete(id);
  }
} catch (e) { error = String(e.stack || e); }
for (const m of civs) if (m.open) { m.open.to = Math.round(g.time); if (m.open.to - m.open.from >= 90) m.episodes.push(m.open); m.open = null; }
parentPort.postMessage({ map: job.id, seed: job.seed, error, length: Math.round(g.time), over: !!g.over, winner: g.winner?.team ?? g.winner?.civ ?? null,
  wall: Math.round((performance.now() - t0) / 1000), civs: civs.map((m) => ({ ...m, stalled: +m.stalled.toFixed(1), shore: +m.shore.toFixed(1), troops: +m.troops.toFixed(1) })) });
`;

function run(job) {
  return new Promise((resolve) => {
    const worker = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 3072 } });
    worker.once('message', (m) => { resolve(m); worker.terminate(); });
    worker.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}
const jobs = [];
for (const def of maps) for (const seed of seeds) jobs.push({ id: def.id, size: def.size, players: def.players, seed, minutes: +minutesArg, sim: SIM, personality: flags.personality });
const results = [];
let next = 0;
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    if (r.error) { console.log(`${r.map} ${r.seed}: ERROR ${r.error.split('\n').slice(0, 4).join(' | ')}`); continue; }
    const sum = (f) => r.civs.reduce((n, c) => n + c[f], 0);
    const eps = r.civs.flatMap((c) => c.episodes.map((e) => ({ civ: c.id, ...e })));
    const epTime = eps.reduce((n, e) => n + e.to - e.from, 0);
    console.log(`${r.map} seed ${r.seed}: ${(r.length / 60).toFixed(1)} min${r.over ? ' over (winner ' + r.winner + ')' : ' TIMEOUT'} | stalled ${sum('stalled').toFixed(0)} of ${sum('troops').toFixed(0)} unit-min ` +
      `(shore ${sum('shore').toFixed(0)}) | episodes ${eps.length} (${epTime} s) | ${r.wall}s`);
    if (flags.verbose) for (const e of eps) console.log(`   civ${e.civ} ${e.from}-${e.to}s ${e.state} target ${e.target}: ${e.peak}/${e.of} stalled (${e.shore} shore) at ${e.at} goals ${e.goals} wp ${e.wp || '-'} | ${e.note}`);
  }
}));
const ok = results.filter((r) => !r.error);
const tot = (f) => ok.reduce((n, r) => n + r.civs.reduce((m, c) => m + c[f], 0), 0);
const lens = ok.map((r) => r.length / 60).sort((a, b) => a - b);
const eps = ok.flatMap((r) => r.civs.flatMap((c) => c.episodes));
console.log(`TOTAL ${ok.length} matches: stalled ${tot('stalled').toFixed(0)} of ${tot('troops').toFixed(0)} troop unit-min (${(100 * tot('stalled') / Math.max(1, tot('troops'))).toFixed(1)} %), on shore ${tot('shore').toFixed(0)}; ` +
  `episodes ${eps.length} totalling ${eps.reduce((n, e) => n + e.to - e.from, 0)} s; median length ${lens.length ? lens[lens.length >> 1].toFixed(1) : '-'} min; timeouts ${ok.filter((r) => !r.over).length}; errors ${results.length - ok.length}`);
