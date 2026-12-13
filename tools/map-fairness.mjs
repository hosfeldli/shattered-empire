// Map generation sweep (maps agent, final phase): builds many random maps and every catalog map, each in its own
// worker thread (the map size is fixed per process), and reports validity, fairness and generation time.
// Usage: node tools/map-fairness.mjs [--seeds=12] [--players=2,3,4,6,8] [--sizes=small,medium,large,huge]
//        [--layouts=auto,open,...] [--catalog-only] [--random-only] [--json=out.json]
// Reads game.mapReport (actionMap.js, docs/maps/PROGRESS.md contract 4) when present and measures the rest itself.
import { Worker } from 'node:worker_threads';
import fs from 'node:fs';
import os from 'node:os';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const arg = (k, d) => { const a = process.argv.find((x) => x.startsWith(`--${k}=`)); return a ? a.slice(k.length + 3) : d; };
const flag = (k) => process.argv.includes(`--${k}`);
const SIZES = { small: 104, medium: 152, large: 208, huge: 232 };
const seeds = +arg('seeds', 12);
const players = arg('players', '2,3,4,6,8').split(',').map(Number);
const sizes = arg('sizes', 'auto').split(',');
const layouts = arg('layouts', 'auto').split(',');
const SIM = new URL('../server/sim/', import.meta.url).href;

const probe = `
const { parentPort, workerData: d } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = d.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(d.sim + 'actionGame.js');
const nav = await import(d.sim + 'actionNavigation.js');
const { NB } = await import(d.sim + 'hex.js');
const out = { ...d.label, ok: true, errors: [] };
try {
  const slots = Array.from({ length: d.players }, () => ({ human: false, difficulty: 'normal' }));
  const t0 = performance.now();
  const g = new ActionGame({ id: 'sweep', seed: d.seed, map: d.map, slots, objective: d.objective, ...(d.mapGen && { mapGen: d.mapGen }) });
  out.genMs = Math.round(performance.now() - t0);
  const w = g.world, N = w.elev.length;
  const starts = g.sites.filter((s) => s.start !== undefined).sort((a, b) => a.start - b.start);
  out.sites = g.sites.filter((s) => s.slots).length; out.outposts = g.sites.filter((s) => !s.slots).length;
  out.starts = starts.length;
  if (starts.length < d.players) out.errors.push('missing starts');
  // reachability on foot from seat 0 to every site; road-plannable to every site
  for (const s of g.sites) {
    if (!g.nav.strategic(starts[0].tile, s.tile, nav.LIGHT_GROUND, false, true, 1e9)) out.errors.push('unreachable ' + s.name);
  }
  // ground steps between starts (BFS over land and fordable/bridgeable river)
  const steps = starts.map((s) => {
    const dd = new Int32Array(N).fill(-1), q = new Int32Array(N); let h = 0, t = 0; dd[s.tile] = 0; q[t++] = s.tile;
    while (h < t) { const c = q[h++]; for (let k = 0; k < 6; k++) { const n = NB[c * 6 + k]; if (n < 0 || dd[n] >= 0) continue;
      const tr = w.terr[n]; if (tr <= 1 || tr === 9 || tr === 10 || (w.lake[n])) continue; dd[n] = dd[c] + 1; q[t++] = n; } }
    return starts.map((o) => dd[o.tile]);
  });
  const near = steps.map((row, i) => Math.min(...row.filter((v, j) => j !== i && v >= 0)));
  out.nearest = near; out.nearSpread = +((Math.max(...near) - Math.min(...near)) / Math.max(1, Math.min(...near))).toFixed(3);
  if (steps.some((row) => row.some((v) => v < 0))) out.errors.push('a start cannot reach another on the ground');
  let land = 0, forest = 0, hills = 0, river = 0;
  for (let i = 0; i < N; i++) { const tr = w.terr[i]; if (tr > 1) land++; if (tr === 4) forest++; if (tr === 8) hills++; if (w.river[i]) river++; }
  Object.assign(out, { land, forest: +(forest / land).toFixed(3), hills: +(hills / land).toFixed(3), river });
  // the fairness report again now that the supply caches are on the map (game.mapReport was taken before them)
  const { fairnessReport } = await import(d.sim + 'actionMap.js');
  const rep = fairnessReport(g);
  out.report = { ok: rep.ok, warnings: rep.warnings, spread: rep.spread };
  // the march distances the report measures (travelField: straight-line-like, not hex steps) replace the step counts
  out.stepNearest = out.nearest; out.stepSpread = out.nearSpread;
  out.nearest = rep.seats.map((s) => Math.round(s.nearestRival)); out.nearSpread = rep.spread.nearestRival;
  out.layout = w.layoutName || null;
  if (g.mapHints) out.hiveZones = g.mapHints.hiveZones?.length ?? 0;
  for (let i = 0; i < 60; i++) g.tick();
} catch (e) { out.ok = false; out.errors.push(String(e.stack || e).split('\\n').slice(0, 4).join(' | ')); }
out.ok = out.ok && out.errors.length === 0;
parentPort.postMessage(out);
`;

const run = (job) => new Promise((resolve) => {
  const wk = new Worker(probe, { eval: true, type: 'module', workerData: { ...job, sim: SIM } });
  wk.once('message', (m) => { resolve(m); wk.terminate(); });
  wk.once('error', (e) => resolve({ ...job.label, ok: false, errors: [String(e)] }));
});

const jobs = [];
if (!flag('catalog-only')) for (const p of players) for (const sz of sizes) for (const layout of layouts) for (let s = 0; s < seeds; s++) {
  const size = sz === 'auto' ? (p <= 2 ? SIZES.small : p <= 4 ? SIZES.medium : SIZES.large) : SIZES[sz];
  const seed = 1000 + s * 7919 + p * 31;
  jobs.push({ size, players: p, seed, map: 'random', mapGen: layout === 'auto' ? null : { layout }, label: { kind: 'random', players: p, size, layout, seed } });
}
if (!flag('random-only')) for (const def of MAP_CATALOG) {
  jobs.push({ size: def.size, players: def.players, seed: 11, map: def.id, label: { kind: 'catalog', map: def.id, players: def.players, size: def.size } });
  if (def.horde) jobs.push({ size: def.size, players: Math.min(4, def.players), seed: 11, map: def.id, objective: 'horde', label: { kind: 'catalog-horde', map: def.id, size: def.size } });
}

const results = [];
const par = Math.max(1, Math.min(6, os.cpus().length - 1));
let next = 0;
await Promise.all(Array.from({ length: par }, async () => { while (next < jobs.length) { const j = jobs[next++]; results.push(await run(j)); } }));

const bad = results.filter((r) => !r.ok);
const unfair = results.filter((r) => r.ok && r.kind === 'random' && r.nearSpread > .15);
const slow = results.filter((r) => r.genMs > 3000);
const warned = results.filter((r) => r.report && !r.report.ok);
const why = new Map();
for (const r of warned) for (const x of r.report.warnings) { const k = x.replace(/\d+/g, '#'); why.set(k, (why.get(k) || 0) + 1); }
console.log(`fairness-report warnings: ${warned.length} maps`);
for (const [k, n] of why) console.log(`  ${n} x ${k}`);
console.log(`maps built: ${results.length}, invalid: ${bad.length}, near-rival spread > 15%: ${unfair.length}, slower than 3 s: ${slow.length}`);
const group = new Map();
for (const r of results.filter((x) => x.kind === 'random' && x.ok)) {
  const k = `${r.players}p ${r.size} ${r.layout}`; const a = group.get(k) || []; a.push(r); group.set(k, a);
}
for (const [k, a] of group) {
  const avg = (f) => (a.reduce((s, r) => s + f(r), 0) / a.length).toFixed(3);
  console.log(`${k.padEnd(22)} n=${a.length} gen ${avg((r) => r.genMs)} ms, spread ${avg((r) => r.nearSpread)} (max ${Math.max(...a.map((r) => r.nearSpread)).toFixed(3)}), forest ${avg((r) => r.forest)}, hills ${avg((r) => r.hills)}, sites ${avg((r) => r.sites)}, outposts ${avg((r) => r.outposts)}`);
}
for (const r of results.filter((x) => x.kind !== 'random')) console.log(`${r.kind} ${r.map}: ${r.ok ? 'ok' : 'FAIL'} gen ${r.genMs} ms, spread ${r.nearSpread}${r.hiveZones != null ? `, hive zones ${r.hiveZones}` : ''}${r.errors.length ? ' ' + r.errors.join('; ') : ''}`);
for (const r of bad.slice(0, 20)) console.log('INVALID', JSON.stringify(r.label ?? { kind: r.kind, players: r.players, size: r.size, layout: r.layout, seed: r.seed }), r.errors.join('; '));
const json = arg('json', null);
if (json) fs.writeFileSync(json, JSON.stringify(results, null, 1));
