// Blight world generator sweep (lane blightmaps, 2026-12-29; server/sim/blightMaps.js, blightMapCheck.js). Builds many
// seeded Blight matches on random maps (each in its own worker: the map size is fixed per process), checks every one
// (checkBlightMap: lanes, reachability, fairness, the sealed wall, gate widths, no unreachable ground, buildable starts,
// sites) and prints one row per map and a summary. --png <dir> also writes an overview picture of each map.
//
//   node tools/blight-maps.mjs [--seeds 12] [--players 1,2,3,4,6,8] [--size auto|104|152|208] [--layout blight|<other>]
//        [--png dir] [--json out.json]
// --layout <other> builds the Blight match on another random layout (the generator Blight used before: no plan, so only
// the generic numbers and the picture).
import { Worker } from 'node:worker_threads';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const arg = (k, d) => { const i = process.argv.indexOf('--' + k); return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : d; };
const SEEDS = +arg('seeds', 12), PLAYERS = arg('players', '1,2,3,4,6,8').split(',').map(Number);
const SIZE = arg('size', 'auto'), LAYOUT = arg('layout', 'blight'), PNG = arg('png', ''), JSON_OUT = arg('json', '');
const SIM = new URL('../server/sim/', import.meta.url).href;
const autoSize = (p) => (p <= 2 ? 104 : p <= 4 ? 152 : 208);   // matches.js resize: small, medium, large

const probe = `
const { parentPort, workerData: d } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = d.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(d.sim + 'actionGame.js');
const { checkBlightMap } = await import(d.sim + 'blightMapCheck.js');
const { blightWilds } = await import(d.sim + 'blightMaps.js');
const { centerOf, tileAt } = await import(d.sim + 'actionNavigation.js');
const { TERRAIN, W, H } = await import(d.sim + 'constants.js');
const zlib = await import('node:zlib');
const fs = await import('node:fs');
const out = { ...d.label, ok: true, errors: [], warnings: [] };
try {
  const slots = Array.from({ length: d.players }, () => ({ human: false, difficulty: 'adaptive' }));
  const t0 = performance.now();
  const g = new ActionGame({ id: 'blightmaps', seed: d.seed, map: 'random', objective: 'horde', slots, rules: { blightMode: 'survival', blightDifficulty: 'veteran' }, ...(d.layout !== 'blight' && { mapGen: { layout: d.layout } }) });
  out.genMs = Math.round(performance.now() - t0);
  if (d.layout === 'blight') { const r = checkBlightMap(g); out.ok = r.ok; out.errors = r.errors; out.warnings = r.warnings; out.m = r.metrics; }
  else out.m = { layout: g.world.layoutName, hiveZones: g.mapHints?.hiveZones?.length || 0, lanes: g.mapHints?.lanes?.length || 0 };
  if (d.png) {
    // the overview: terrain colours shaded by height, rivers, the corruption of the wilds, lanes, gates, spawns, sites
    const S = 5, IW = Math.ceil(Math.sqrt(3) * (W + .5) * S), IH = Math.ceil(1.5 * H * S);
    const px = Buffer.alloc(IW * IH * 3);
    const w = g.world, wild = blightWilds(g.horde, W, H, g.world.elev);
    for (let y = 0; y < IH; y++) for (let x = 0; x < IW; x++) {
      const t = tileAt(x / S, y / S); let c = [10, 20, 40];
      if (t >= 0) {
        const tr = w.terr[t]; c = (TERRAIN[tr]?.color || [255, 0, 255]).slice();
        if (w.river[t] && !w.lake[t]) c = [60, 120, 190];
        const sh = tr <= 1 ? 1 : .78 + Math.min(.5, Math.max(0, w.elev[t])) * .7; c = c.map((v) => v * sh);
        if (wild) { const k = wild[t] / 15 * .7; const grey = (c[0] + c[1] + c[2]) / 3 * .8; c = c.map((v) => v + (grey - v) * k); }
      }
      const o = (y * IW + x) * 3; px[o] = Math.min(255, c[0]); px[o + 1] = Math.min(255, c[1]); px[o + 2] = Math.min(255, c[2]);
    }
    const dot = (p, r, col) => { for (let y = -r; y <= r; y++) for (let x = -r; x <= r; x++) { if (x * x + y * y > r * r) continue; const X = Math.round(p.x * S) + x, Y = Math.round(p.z * S) + y; if (X < 0 || Y < 0 || X >= IW || Y >= IH) continue; const o = (Y * IW + X) * 3; px[o] = col[0]; px[o + 1] = col[1]; px[o + 2] = col[2]; } };
    const line = (a, b, col) => { const n = Math.ceil(Math.hypot(b.x - a.x, b.z - a.z) * S); for (let i = 0; i <= n; i++) dot({ x: a.x + (b.x - a.x) * i / n, z: a.z + (b.z - a.z) * i / n }, 1, col); };
    for (const l of g.mapHints?.lanes || []) { const pts = [l.spawn, ...l.path].map(centerOf); for (let i = 1; i < pts.length; i++) line(pts[i - 1], pts[i], [235, 70, 40]); dot(pts[0], 7, [200, 20, 20]); dot(pts[pts.length - 1], 4, [255, 220, 40]); }
    for (const t of g.mapHints?.lanes ? [] : g.mapHints?.hiveZones || []) dot(centerOf(t), 6, [200, 20, 20]);
    for (const v of g.horde?.hives || []) dot(v, 3, [120, 0, 0]);
    for (const s of g.sites) dot(s, s.start != null ? 6 : s.slots ? 4 : 2, s.start != null ? [255, 255, 255] : s.slots ? [80, 230, 255] : [190, 190, 190]);
    const crcT = new Int32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c; });
    const crc = (b) => { let c = -1; for (const v of b) c = crcT[(c ^ v) & 255] ^ (c >>> 8); return (c ^ -1) >>> 0; };
    const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const cr = Buffer.alloc(4); cr.writeUInt32BE(crc(td)); return Buffer.concat([len, td, cr]); };
    const raw = Buffer.alloc((IW * 3 + 1) * IH); for (let y = 0; y < IH; y++) px.copy(raw, y * (IW * 3 + 1) + 1, y * IW * 3, (y + 1) * IW * 3);
    const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(IW, 0); ihdr.writeUInt32BE(IH, 4); ihdr[8] = 8; ihdr[9] = 2;
    fs.writeFileSync(d.png, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
  }
  for (let i = 0; i < 40; i++) { g.tick(); g.outbox && (g.outbox.length = 0); }
} catch (e) { out.ok = false; out.errors.push(String(e.stack || e).split('\\n').slice(0, 4).join(' | ')); }
parentPort.postMessage(out);
`;

const run = (job) => new Promise((resolve) => {
  const wk = new Worker(probe, { eval: true, type: 'module', workerData: { ...job, sim: SIM } });
  wk.once('message', (m) => { resolve(m); wk.terminate(); });
  wk.once('error', (e) => resolve({ ...job.label, ok: false, errors: [String(e)] }));
});

if (PNG) fs.mkdirSync(PNG, { recursive: true });
const jobs = [];
for (const p of PLAYERS) for (let s = 0; s < SEEDS; s++) {
  const size = SIZE === 'auto' ? autoSize(p) : +SIZE, seed = 1000 + s * 7919 + p * 31;
  jobs.push({ size, players: p, seed, layout: LAYOUT, png: PNG ? path.join(PNG, `blight_${LAYOUT}_${p}p_${size}_${seed}.png`) : '', label: { players: p, size, seed, layout: LAYOUT } });
}
const results = [];
let next = 0;
await Promise.all(Array.from({ length: Math.max(1, Math.min(6, os.cpus().length - 2)) }, async () => { while (next < jobs.length) results.push(await run(jobs[next++])); }));
results.sort((a, b) => a.players - b.players || a.seed - b.seed);
for (const r of results) {
  const m = r.m || {};
  console.log(`${r.ok ? 'ok  ' : 'FAIL'} ${r.players}p ${r.size} seed ${r.seed} ${r.genMs ?? '-'} ms`
    + (LAYOUT === 'blight' ? ` gates ${m.gates} lanes ${m.lanes} spawn ${JSON.stringify(m.spawnMarch)} (${m.spawnSpread}) seat ${JSON.stringify(m.gateMarch)} (${m.seatSpread}) width ${JSON.stringify(m.gateWidth)} sealed ${m.sealed} cut ${m.unreachableInside} build ${JSON.stringify(m.startBuild)} sites ${m.innerSites}/${m.outerSites} posts ${m.outposts} vgates ${m.vehicleGates} rivers ${m.riverHexes} gateRivers ${m.gateRivers}` : ` ${JSON.stringify(m)}`)
    + (r.errors?.length ? `\n     errors: ${r.errors.join('; ')}` : '') + (r.warnings?.length ? `\n     warnings: ${r.warnings.join('; ')}` : ''));
}
const bad = results.filter((r) => !r.ok);
const ms = results.map((r) => r.genMs || 0);
console.log(`\n${results.length} maps, ${bad.length} failed; generation ${Math.min(...ms)}-${Math.max(...ms)} ms`);
if (JSON_OUT) fs.writeFileSync(JSON_OUT, JSON.stringify(results, null, 1));
process.exitCode = bad.length ? 1 : 0;
