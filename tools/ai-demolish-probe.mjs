// aimatch (2026-12-22): the demolish / rebuild probe. AI-only matches on authored maps in worker threads; logs every
// structure an AI pulls down itself (demolish events) and every facility it then puts up on the same ring site, plus the
// strategic programme's progress (lab, silo, missiles). Usage:
//   node tools/ai-demolish-probe.mjs [maps=id,id] [seeds=1,2] [minutes=45] [--teams=0,1] [--sim=dir] [--verbose]
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'twin_rivers,iron_front', seedsArg = '1,2', minutesArg = '45'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const teamOf = flags.teams ? String(flags.teams).split(',').map(Number) : null;
const poolSize = Math.max(1, Number(flags.workers) || Math.min(6, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const P = ['warlord', 'merchant', 'builder'];
const n = job.teamOf ? job.teamOf.length : job.players;
const slots = Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'demo-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots, ...(job.teamOf ? { teamOf: job.teamOf, teamSize: Math.max(...job.teamOf.map((t) => job.teamOf.filter((x) => x === t).length)) } : {}) });
const demolished = [], rebuilt = [], events = [];
const known = new Map();
let seq = 0;
let error = null;
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick();
    g.outbox.length = 0;
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > seq; k--) {
      const ev = g.events[k];
      if (ev.k === 'demolish') { const b = known.get(ev.t); demolished.push({ t: Math.round(g.time), civ: ev.ow, type: ev.ty, site: b?.site, slot: b?.slot }); }
    }
    seq = g.eventSeq;
    if (i % 10) continue;
    const now = new Map();
    for (const b of g.buildings.values()) if (b.slot && b.owner >= 0) now.set(b.id, b);
    for (const [id, b] of now) if (!known.has(id)) {
      const d = demolished.findLast((x) => x.site === b.site && x.slot === b.slot && x.civ === b.owner && g.time - x.t < 300);
      if (d) rebuilt.push({ t: Math.round(g.time), civ: b.owner, type: b.type, was: d.type, after: Math.round(g.time - d.t) });
    }
    known.clear(); for (const [id, b] of now) known.set(id, { type: b.type, site: b.site, slot: b.slot, owner: b.owner, hp: b.hp });
  }
} catch (e) { error = String(e.stack || e); }
const civs = g.civs.map((c) => ({ id: c.id, style: c.aiPlan?.adapt?.style, nuke: c.aiPlan?.nuke ? { launches: c.aiPlan.nuke.launches, stalemate: c.aiPlan.nuke.stalemate } : null,
  silos: [...g.buildings.values()].filter((b) => b.owner === c.id && b.type === 'missile_silo').length,
  labs: [...g.buildings.values()].filter((b) => b.owner === c.id && b.type === 'advanced_lab').length,
  notes: (c.aiPlan?.notes || []).filter((x) => /ring site|Converting|Strategic|Advanced Systems|Stalemate/.test(x.text)).map((x) => x.time + ' ' + x.text) }));
parentPort.postMessage({ map: job.id, seed: job.seed, length: Math.round(g.time), over: !!g.over, error, demolished, rebuilt, civs });
`;
function run(job) {
  return new Promise((resolve) => {
    const w = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    w.once('message', (m) => { resolve(m); w.terminate(); });
    w.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}
const jobs = [];
for (const def of maps) for (const seed of seeds) jobs.push({ id: def.id, size: def.size, players: def.players, teamOf, seed, minutes, sim: SIM });
const results = [];
const churn = (x) => x.type !== 'advanced_lab' && x.type !== 'missile_silo';
let next = 0;
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    if (r.error) { console.log(r.map, r.seed, 'ERROR', r.error.split('\n').slice(0, 3).join(' | ')); continue; }
    const rb = r.rebuilt.filter(churn).length, dm = r.demolished.length;
    console.log(`${r.map} seed ${r.seed}: ${Math.round(r.length / 60)} min${r.over ? ' (over)' : ''}, self-demolished ${dm}, refilled with an ordinary facility ${rb}, programme builds on a cleared site ${r.rebuilt.length - rb}, silos ${r.civs.reduce((n, c) => n + c.silos, 0)}`);
    if (flags.verbose) {
      for (const d of r.demolished) console.log('   demolish', d.t, 'civ', d.civ, d.type);
      for (const d of r.rebuilt) console.log('   rebuild ', d.t, 'civ', d.civ, d.type, '(was', d.was + ', after', d.after + ' s)');
      for (const c of r.civs) console.log('   civ', c.id, c.style, 'silos', c.silos, 'labs', c.labs, JSON.stringify(c.nuke), c.notes.slice(0, 6).join(' / '));
    }
  }
}));
const sum = (k, f = () => true) => results.reduce((n, r) => n + (r[k]?.filter(f).length || 0), 0);
console.log(`TOTAL ${results.length} matches: self-demolished ${sum('demolished')}, refilled with an ordinary facility ${sum('rebuilt', churn)}, lab/silo on a cleared site ${sum('rebuilt') - sum('rebuilt', churn)}, silos ${results.reduce((n, r) => n + (r.civs || []).reduce((m, c) => m + c.silos, 0), 0)}, launches ${results.reduce((n, r) => n + (r.civs || []).reduce((m, c) => m + (c.nuke?.launches || 0), 0), 0)}, demolitions per match ${(sum('demolished') / Math.max(1, results.length)).toFixed(1)}`);
