// fb/infra 2026-12-28: ground relief and route metrics of the default map generator, before / after the relief pass.
// Each map is built in its own worker (the map size is fixed per process), once with SE_RELIEF=0 (the generator as it
// was) and once with the relief on, on the same seed and layout. Per map it reports:
//   relief   the spread of lowland heights (std, p10..p90 range), the mean step between lowland neighbours, the share of
//            lowland hexes with a readable slope (a step over .05), and the steepest lowland step
//   blocked  lowland hexes too steep for wheeled vehicles (a step over the wheeled climb limit)
//   routes   R random pairs of standable land points on the start's landmass, per class (infantry, wheeled, tracked):
//            failed = no route although both ends lie in one region of that class (a navigation failure);
//            cut = the ends lie in different regions (a choke or river; counted, not a failure);
//            length = route length over the straight distance (mean, routes that exist)
// Usage: node tools/infra-terrain-metrics.mjs [--seeds=3] [--layouts=auto,open,rivers,lanes] [--size=152] [--pairs=60]
//        [--json=out.json] [--relief=1] (the relief scale of the after run)
import { Worker } from 'node:worker_threads';
import fs from 'node:fs';

const arg = (k, d) => { const a = process.argv.find((x) => x.startsWith(`--${k}=`)); return a ? a.slice(k.length + 3) : d; };
const seeds = +arg('seeds', 3), size = +arg('size', 152), pairs = +arg('pairs', 60);
const layouts = arg('layouts', 'auto,open,rivers,lanes').split(',');
const AFTER = +arg('relief', 1);   // the relief scale of the after run (default 1)
const SIM = new URL('../server/sim/', import.meta.url).href;

const probe = `
const { parentPort, workerData: d } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = d.size; globalThis.SE_WRAP = false; globalThis.SE_RELIEF = d.relief;
const { ActionGame } = await import(d.sim + 'actionGame.js');
const { NB } = await import(d.sim + 'hex.js');
const nav = await import(d.sim + 'actionNavigation.js');
const { ACTION_UNITS } = await import(d.sim + 'actionDefinitions.js');
const out = { ...d.label, relief: d.relief };
try {
  const slots = Array.from({ length: d.players }, () => ({ human: false, difficulty: 'normal' }));
  const g = new ActionGame({ id: 'm', seed: d.seed, map: 'random', slots, ...(d.layout !== 'auto' && { mapGen: { layout: d.layout } }) });
  const w = g.world, N = w.elev.length, e = w.elev;
  out.layout = w.layoutName;
  const low = (i) => w.terr[i] > 1 && w.terr[i] < 8 && !w.lake[i] && e[i] > .02;
  const hs = []; let steps = 0, sum = 0, readable = 0, worst = 0, blocked = 0;
  const vh = (v) => Math.max(v, 0) * 3.2 + Math.max(v - .32, 0) ** 2 * 6;
  for (let i = 0; i < N; i++) {
    if (!low(i)) continue;
    hs.push(e[i]);
    let steep = 0;
    for (let k = 0; k < 6; k++) { const j = NB[i * 6 + k]; if (j < 0 || !low(j)) continue; const s = Math.abs(e[i] - e[j]); if (k < 3) { steps++; sum += s; } steep = Math.max(steep, s); }
    if (steep > .05) readable++;
    worst = Math.max(worst, steep);
    if (Math.abs(vh(e[i] + steep) - vh(e[i])) / Math.sqrt(3) > nav.MAX_GRADIENT.wheeled) blocked++;
  }
  hs.sort((a, b) => a - b);
  const mean = hs.reduce((a, b) => a + b, 0) / hs.length, std = Math.sqrt(hs.reduce((a, b) => a + (b - mean) ** 2, 0) / hs.length);
  out.reliefStd = +std.toFixed(4); out.range = +(hs[Math.floor(hs.length * .9)] - hs[Math.floor(hs.length * .1)]).toFixed(4);
  out.meanStep = +(sum / steps).toFixed(4); out.readable = +(readable / hs.length).toFixed(3); out.worstStep = +worst.toFixed(3);
  out.blockedWheeled = blocked; out.lowland = hs.length;
  let hills = 0, land = 0, lakes = 0; for (let i = 0; i < N; i++) { if (w.terr[i] > 1) land++; if (w.terr[i] === 8) hills++; if (w.lake[i]) lakes++; }
  out.hills = +(hills / land).toFixed(3); out.lakes = lakes;
  // route pairs on the start's landmass (deterministic per seed)
  let s = d.seed >>> 0; const rnd = () => ((s = (s * 1664525 + 1013904223) >>> 0) / 4294967296);
  const start = g.sites.find((x) => x.start === 0);
  const classes = { infantry: ACTION_UNITS.rifle_squad, wheeled: ACTION_UNITS.armored_car, tracked: ACTION_UNITS.tank };
  const base = g.nav.componentOf(start.tile, classes.infantry);
  const pool = []; for (let i = 0; i < N; i++) if (g.nav.componentOf(i, classes.infantry) === base && g.nav.canStand(...Object.values(nav.centerOf(i)), classes.infantry)) pool.push(i);
  out.routes = {};
  for (const [name, def] of Object.entries(classes)) {
    let failed = 0, cut = 0, ok = 0, ratio = 0, tried = 0;
    for (let k = 0; k < d.pairs; k++) {
      const a = pool[Math.floor(rnd() * pool.length)], b = pool[Math.floor(rnd() * pool.length)];
      const pa = nav.centerOf(a), pb = nav.centerOf(b);
      if (!g.nav.canStand(pa.x, pa.z, def) || !g.nav.canStand(pb.x, pb.z, def)) continue;
      const straight = nav.distance(pa, pb); if (straight < 6) continue;
      tried++;
      if (g.nav.componentOf(a, def) !== g.nav.componentOf(b, def)) { cut++; continue; }
      g.nav.work = 0;
      const r = g.nav.route(pa, pb, def);
      if (!r || !r.length) { failed++; continue; }
      let len = Math.hypot(r[0].x - pa.x, r[0].z - pa.z); for (let m = 1; m < r.length; m++) len += Math.hypot(r[m].x - r[m - 1].x, r[m].z - r[m - 1].z);
      ok++; ratio += len / straight;
    }
    out.routes[name] = { tried, ok, failed, cut, length: ok ? +(ratio / ok).toFixed(3) : null };
  }
} catch (err) { out.error = String(err.stack || err).split('\\n').slice(0, 4).join(' | '); }
parentPort.postMessage(out);
`;

const run = (job) => new Promise((resolve) => {
  const wk = new Worker(probe, { eval: true, type: 'module', workerData: { ...job, sim: SIM } });
  wk.once('message', (m) => { resolve(m); wk.terminate(); });
  wk.once('error', (e) => resolve({ ...job.label, error: String(e) }));
});

const rows = [];
for (const layout of layouts) for (let k = 0; k < seeds; k++) {
  const seed = 4100 + k * 7919;
  for (const relief of [0, AFTER]) {
    const r = await run({ size, players: 4, seed, layout, relief, pairs, label: { seed, layoutAsked: layout } });
    rows.push(r);
    const rt = r.routes ? Object.entries(r.routes).map(([n, v]) => `${n} ${v.ok}/${v.tried} fail ${v.failed} cut ${v.cut} len ${v.length}`).join(' · ') : r.error;
    console.log(`${layout.padEnd(9)} seed ${seed} ${relief ? 'AFTER ' : 'BEFORE'} ${r.layout || ''} std ${r.reliefStd} range ${r.range} step ${r.meanStep} readable ${r.readable} worst ${r.worstStep} wheeledBlocked ${r.blockedWheeled} hills ${r.hills} lakes ${r.lakes} | ${rt}`);
  }
}
const sumUp = (relief) => {
  const rs = rows.filter((r) => r.relief === relief && r.routes);
  const t = { tried: 0, ok: 0, failed: 0, cut: 0, len: 0, n: 0 };
  for (const r of rs) for (const v of Object.values(r.routes)) { t.tried += v.tried; t.ok += v.ok; t.failed += v.failed; t.cut += v.cut; if (v.length) { t.len += v.length; t.n++; } }
  const avg = (k) => +(rs.reduce((a, r) => a + r[k], 0) / rs.length).toFixed(4);
  return { maps: rs.length, std: avg('reliefStd'), range: avg('range'), step: avg('meanStep'), readable: avg('readable'), worst: avg('worstStep'), blocked: avg('blockedWheeled'), hills: avg('hills'),
    routes: t.tried, failRate: +(t.failed / Math.max(1, t.tried)).toFixed(4), cutRate: +(t.cut / Math.max(1, t.tried)).toFixed(4), length: +(t.len / Math.max(1, t.n)).toFixed(3) };
};
const summary = { before: sumUp(0), after: sumUp(AFTER) };
console.log('SUMMARY', JSON.stringify(summary));
const json = arg('json', null);
if (json) fs.writeFileSync(json, JSON.stringify({ summary, rows }, null, 1));
