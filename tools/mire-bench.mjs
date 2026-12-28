// The Mire bench (2026-12-18, R7 R8 R21 R56; server/sim/mire.js): a Blight lane map with AI defenders and a Mire of
// N creatures poured at the gates, measuring the design's budgets (target: 100,000 alive, the horde step <= 4 ms a tick,
// the field on the wire <= 32 KB/s a viewer):
//   * the horde step (hordeStep as scheduled: flow fields, the field, knots, contact) per tick: median / p95 / max
//   * the whole server tick: median / p95 / p99
//   * the field on the wire ('mf' deltas, base64 as sent in the JSON part) per viewer and second, and its keyframe size
//   * snapshots as the worker sends them (binary frames for every player and the spectator; raw and deflated)
//   * creatures in the field, hexes holding them, knots (proxy units for combat) over the window
//
//   node tools/mire-bench.mjs [--map hollow_vale] [--bodies 100000] [--players 2] [--seconds 60] [--warm 20] [--seed 3]
//        [--army 0] [--worms 1] [--json out.json]
// --strains N (fb/mire 2026-12-28): N strains (mireStrains.js; Brutes and Spitters alternately) born at the sources at the start
// --worms: worms (mireWorm.js, the boss waves' Worm) gathering at the first sources from the start (0: none)
// Run it at 10000, 50000 and 100000 (the HordeBench scenes; the client side is HordeBench.Mire in the Unity client).
import { performance } from 'node:perf_hooks';
import zlib from 'node:zlib';

const arg = (k, d) => { const i = process.argv.indexOf('--' + k); return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : d; };
const MAP = arg('map', 'hollow_vale'), BODIES = +arg('bodies', 100000), PLAYERS = +arg('players', 2);
const SECONDS = +arg('seconds', 60), WARM = +arg('warm', 20), SEED = +arg('seed', 3), ARMY = +arg('army', 0), WORMS = +arg('worms', 1), JSON_OUT = arg('json', ''), STRAINS = +arg('strains', 0);
const { MAPS_BY_ID } = await import('../server/sim/mapCatalog.js');
globalThis.SE_MAP_SIZE = MAPS_BY_ID[MAP].size; globalThis.SE_WRAP = false;
const SIM = '../server/sim/';
const { ActionGame } = await import(SIM + 'actionGame.js');
const { mirePour, mireState, mireTotal, mireKeyframe } = await import(SIM + 'mire.js');
const { wormPlan, wormMass } = await import(SIM + 'mireWorm.js');
const { binaryEncoder } = await import('../server/snapBinary.js');
const { dxBetween } = await import(SIM + 'actionNavigation.js');

const q = (a, p) => { if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(s.length * p))]; };
const r2 = (n) => Math.round(n * 100) / 100;
const stat = (a) => ({ median: r2(q(a, .5)), p95: r2(q(a, .95)), p99: r2(q(a, .99)), max: r2(a.length ? Math.max(...a) : 0) });

const slots = Array.from({ length: PLAYERS }, (_, i) => ({ human: false, difficulty: 'brutal', personality: ['builder', 'warlord', 'merchant'][(i + SEED) % 3] }));
const g = new ActionGame({ id: 'mire-bench', seed: SEED, objective: 'horde', teamSize: PLAYERS, slots, map: MAP, hordePrep: 9999, hordeCap: Math.max(BODIES + 1000, 1000), rules: { blightMode: 'survival', blightDifficulty: 'veteran' } });
const h = g.horde;
h.cap = Math.max(h.cap, BODIES + 1000);

const hordeMs = [];
const wrapHorde = () => { for (const t of g.sched.tasks) if (t.name === 'horde') { const fn = t.fn; t.fn = (ctx, n) => { const a = performance.now(); try { return fn(ctx, n); } finally { hordeMs.push(performance.now() - a); } }; } };

for (const c of g.civs) if (!c.horde) c.connected = true;
g.setObserver({ connected: true });
const enc = new Map();
for (const c of g.civs) if (!c.horde) enc.set(c.id, binaryEncoder({ dx: dxBetween }));
enc.set(-2, binaryEncoder({ dx: dxBetween }));
g.flatViewers = new Set(enc.keys());
const nearestGate = (s) => (h.lanes.length ? h.lanes.reduce((a, b) => (Math.hypot(b.gx - s.x, b.gz - s.z) < Math.hypot(a.gx - s.x, a.gz - s.z) ? b : a)) : s);
const setViews = () => {
  for (const c of g.civs) {
    if (c.horde) continue;
    const L = nearestGate(g.sites[c.id]);
    enc.get(c.id).view({ x: L.gx ?? L.x, z: L.gz ?? L.z, hw: 24, hh: 14 }, Date.now());
  }
};

for (let i = 0; i < WARM * 10; i++) { g.tick(); g.outbox.length = 0; }
wrapHorde();
if (ARMY) {
  for (const c of g.civs) {
    if (c.horde) continue;
    const s = g.sites[c.id], L = h.lanes.length ? nearestGate(s) : null;
    const at = L ? { x: (L.gx * 2 + s.x) / 3, z: (L.gz * 2 + s.z) / 3 } : s;
    for (let k = 0; k < ARMY; k++) g.spawn(c, k % 4 === 3 ? 'armored_car' : 'rifle_squad', at, 1 + (k % 8) * .25);
  }
}

// the Mire: poured at every lane spawn, all at once (the field holds any number; the live cap is raised above)
mireState(h);
const srcs = h.lanes.length ? h.lanes.map((L) => ({ x: L.x, z: L.z })) : [{ x: g.sites[0].x + 20, z: g.sites[0].z }];
const per = Math.ceil(BODIES / srcs.length);
for (const s of srcs) for (let left = per; left > 0; left -= 2000) mirePour(g, h, s.x, s.z, Math.min(2000, left), 2);
// the Worm: its mass pours with the rest and it gathers there
if (STRAINS > 0) {
  const { strainsSpawn } = await import(SIM + 'mireStrains.js');
  for (let k = 0; k < STRAINS; k++) { const s = srcs[k % srcs.length]; strainsSpawn(g, h, { x: s.x, z: s.z, st: k % 2 ? [0, 1] : [1, 0] }); }
}
for (let k = 0; k < WORMS; k++) { const s = srcs[k % srcs.length]; mirePour(g, h, s.x, s.z, wormMass(), 2); wormPlan(g, h, [{ x: s.x, z: s.z }], g.time); }
h.wave = 1; h.phase = 'wave'; h.waveStart = g.time; h.waveLimit = 1e9; h.waveTotal = Math.round(mireTotal(h)); h.clockAt = g.time;

const ticks = [], alive = [], hexes = [], knots = [], mf = [], bytes = { player: 0, spec: 0, playerZ: 0, specZ: 0 };
const N = SECONDS * 10;
let snapRound = 0;
for (let i = 0; i < N && !g.over; i++) {
  const t0 = performance.now();
  g.tick();
  ticks.push(performance.now() - t0);
  g.outbox.length = 0;
  alive.push(mireTotal(h)); hexes.push(h.m?.nAct ?? 0); knots.push(h.m?.knots?.size ?? 0);
  if (i % 20 === 0) setViews();
  if (i % 2 === 0) {
    const econ = snapRound++ % 5 === 0;
    let sent = false;
    for (const [id, msg] of g.snapshots(null, econ, null)) {
      const e = enc.get(id);
      if (!e) continue;
      if (!sent && msg.horde?.mf) { mf.push(msg.horde.mf.length); sent = true; }
      const frame = e(msg, Date.now());
      const raw = frame instanceof Uint8Array ? frame.length : JSON.stringify(frame).length;
      const z = frame instanceof Uint8Array && frame.length > 1024 ? zlib.deflateRawSync(frame).length : raw;
      const who = id === -2 ? 'spec' : 'player';
      bytes[who] += raw; bytes[who + 'Z'] += z;
    }
  }
}
const players = g.civs.filter((c) => !c.horde).length, secs = SECONDS;
const mean = (a) => Math.round(a.reduce((x, y) => x + y, 0) / Math.max(1, a.length));
const out = {
  map: MAP, poured: BODIES, players, seconds: secs, army: ARMY,
  alive: { start: Math.round(alive[0] ?? 0), mean: mean(alive), end: Math.round(mireTotal(h)) }, hexes: { mean: mean(hexes), max: Math.max(0, ...hexes) },
  knots: { mean: mean(knots), max: Math.max(0, ...knots) },
  killed: h.stats.killed, lost: h.stats.lost, worms: { planned: WORMS, alive: h.worms?.length ?? 0, events: g.events.filter((e) => e.k === 'horde' && e.o === 'worm').map((e) => e.ty).join(' ') },
  hordeStepMs: stat(hordeMs), tickMs: stat(ticks), units: g.units.size,
  field: { deltaBytes: stat(mf), deltaKBs: r2(mf.reduce((a, b) => a + b, 0) / secs / 1024), keyframeBytes: (mireKeyframe(g, h) || '').length },
  wire: {
    playerKBs: r2(bytes.player / players / secs / 1024), playerDeflatedKBs: r2(bytes.playerZ / players / secs / 1024),
    spectatorKBs: r2(bytes.spec / secs / 1024), spectatorDeflatedKBs: r2(bytes.specZ / secs / 1024),
  },
};
console.log(JSON.stringify(out, null, 1));
if (JSON_OUT) (await import('node:fs')).writeFileSync(JSON_OUT, JSON.stringify(out, null, 2));
