// Blight pack bench (2026-12-14, docs/blight/HORDE_PACKS.md §2): a Blight lane map with AI defenders and a forced
// horde of N swarm bodies in packs, measuring what the design's budgets name (docs/balance/BLIGHT_HORDE.md):
//   * the horde step (hordeStep as scheduled; and its creatures part, hordeCreatures PROFILE) per tick: median / p95 / max
//   * the whole server tick: median / p95 / p99
//   * snapshots as the worker sends them (5 Hz, econ every 5th): binary frames (snap-bin-v1, binaryEncoder) for every
//     player (fog of war, a camera rect over its gate) and the god-view spectator; raw and deflated bytes per second
//   * live bodies and packs over the window
//
//   node tools/horde-pack-bench.mjs [--map hollow_vale] [--bodies 5000] [--kind crawler|mixed] [--players 2] [--seconds 60]
//        [--warm 20] [--seed 3] [--army 0] [--pack 40] [--json out.json]   (--pack: bodies per pack at the start)
// --army N gives every defender N extra rifle squads at its gate (an army as a horde match would field without a limit).
import { performance } from 'node:perf_hooks';
import zlib from 'node:zlib';

const arg = (k, d) => { const i = process.argv.indexOf('--' + k); return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : d; };
const MAP = arg('map', 'hollow_vale'), BODIES = +arg('bodies', 5000), KIND = arg('kind', 'crawler'), PLAYERS = +arg('players', 2);
const SECONDS = +arg('seconds', 60), WARM = +arg('warm', 20), SEED = +arg('seed', 3), ARMY = +arg('army', 0), JSON_OUT = arg('json', '');
const { MAPS_BY_ID } = await import('../server/sim/mapCatalog.js');
globalThis.SE_MAP_SIZE = MAPS_BY_ID[MAP].size; globalThis.SE_WRAP = false;
const SIM = '../server/sim/';
const { ActionGame } = await import(SIM + 'actionGame.js');
const { PROFILE } = await import(SIM + 'horde.js');
const { CREATURES } = await import(SIM + 'hordeDefs.js');
const { FIELD } = await import(SIM + 'hordeCreatures.js');
if (arg('budget', '')) FIELD.budget = +arg('budget', '');   // background flow-field build budget (hexes a tick)
const { binaryEncoder } = await import('../server/snapBinary.js');
const { dxBetween } = await import(SIM + 'actionNavigation.js');

const q = (a, p) => { if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(s.length * p))]; };
const r2 = (n) => Math.round(n * 100) / 100;
const stat = (a) => ({ median: r2(q(a, .5)), p95: r2(q(a, .95)), p99: r2(q(a, .99)), max: r2(a.length ? Math.max(...a) : 0) });

const slots = Array.from({ length: PLAYERS }, (_, i) => ({ human: false, difficulty: 'brutal', personality: ['builder', 'warlord', 'merchant'][(i + SEED) % 3] }));
const g = new ActionGame({ id: 'pack-bench', seed: SEED, objective: 'horde', teamSize: PLAYERS, slots, map: MAP, hordePrep: 9999, rules: { blightMode: 'survival', blightDifficulty: 'veteran' } });
const h = g.horde;
h.cap = Math.max(h.cap, BODIES + 500);

// timing of the horde step as scheduled
const hordeMs = [];
const wrapHorde = () => { for (const t of g.sched.tasks) if (t.name === 'horde') { const fn = t.fn; t.fn = (ctx, n) => { const a = performance.now(); try { return fn(ctx, n); } finally { hordeMs.push(performance.now() - a); } }; } };

// viewers: every player (binary, a camera rect over its nearest gate) and the god-view spectator
for (const c of g.civs) if (!c.horde) c.connected = true;
g.setObserver({ connected: true });
const enc = new Map();
for (const c of g.civs) if (!c.horde) enc.set(c.id, binaryEncoder({ dx: dxBetween }));
enc.set(-2, binaryEncoder({ dx: dxBetween }));
g.flatViewers = new Set(enc.keys());
const setViews = () => {
  for (const c of g.civs) {
    if (c.horde) continue;
    const s = g.sites[c.id], L = h.lanes.length ? h.lanes.reduce((a, b) => (Math.hypot(b.gx - s.x, b.gz - s.z) < Math.hypot(a.gx - s.x, a.gz - s.z) ? b : a)) : s;
    enc.get(c.id).view({ x: L.gx ?? s.x, z: L.gz ?? s.z, hw: 24, hh: 14 }, Date.now());
  }
};

// warm-up: the AI builds its base and army
const warmTicks = WARM * 10;
for (let i = 0; i < warmTicks; i++) { g.tick(); g.outbox.length = 0; }
wrapHorde();
if (ARMY) {
  for (const c of g.civs) {
    if (c.horde) continue;
    const s = g.sites[c.id];
    const L = h.lanes.length ? h.lanes.reduce((a, b) => (Math.hypot(b.gx - s.x, b.gz - s.z) < Math.hypot(a.gx - s.x, a.gz - s.z) ? b : a)) : null;
    const at = L ? { x: (L.gx * 2 + s.x) / 3, z: (L.gz * 2 + s.z) / 3 } : s;
    for (let k = 0; k < ARMY; k++) g.spawn(c, k % 4 === 3 ? 'armored_car' : 'rifle_squad', at, 1 + (k % 8) * .25);
  }
}

// the horde: packs of the kind(s) at every lane spawn, all due now (the live budget lets them all in)
const kinds = KIND === 'mixed' ? [['blight_crawler', .78], ['blight_spitter', .1], ['blight_mauler', .06], ['blight_broodsac', .06]] : [['blight_' + KIND, 1]];
h.cur = h.lanes.map((_, i) => i);
const srcs = h.lanes.length ? h.lanes.map((L, i) => ({ x: L.x, z: L.z, ln: i })) : [{ x: g.sites[0].x + 20, z: g.sites[0].z, ln: -1 }];
let placed = 0, gi = 0;
for (const [k, share] of kinds) {
  let n = Math.round(BODIES * share);
  const max = Math.min(CREATURES[k].pack.max, +arg('pack', 999));
  while (n > 0) {
    const s = srcs[gi % srcs.length], take = Math.min(max, n);
    h.groups.push({ at: g.time + Math.floor(gi / srcs.length) * .4, kind: 'edge', hive: 0, x: s.x, z: s.z, lane: gi % 3, ln: s.ln, team: -1, units: [[k, take]] });
    n -= take; placed += take; gi++;
  }
}
h.wave = 1; h.phase = 'wave'; h.waveStart = g.time; h.waveLimit = 1e9; h.waveTotal = placed; h.clockAt = g.time;

// the measured window
PROFILE.on = true; PROFILE.field.length = 0; PROFILE.creatures.length = 0; PROFILE.settled.length = 0;
hordeMs.length = 0;
const ticks = [], live = [], packs = [], bytes = { player: 0, spec: 0, playerZ: 0, specZ: 0, frames: 0 }, sizes = { player: [], spec: [] };
const N = SECONDS * 10;
let snapRound = 0;
for (let i = 0; i < N && !g.over; i++) {
  const t0 = performance.now();
  g.tick();
  ticks.push(performance.now() - t0);
  g.outbox.length = 0;
  live.push(h.count); packs.push(h.packs);
  if (i % 20 === 0) setViews();
  if (i % 2 === 0) {
    const econ = snapRound++ % 5 === 0;
    for (const [id, msg] of g.snapshots(null, econ, null)) {
      const e = enc.get(id);
      if (!e) continue;
      const frame = e(msg, Date.now());
      const raw = frame instanceof Uint8Array ? frame.length : JSON.stringify(frame).length;
      const z = frame instanceof Uint8Array && frame.length > 1024 ? zlib.deflateRawSync(frame).length : raw;
      const who = id === -2 ? 'spec' : 'player';
      bytes[who] += raw; bytes[who + 'Z'] += z; sizes[who].push(raw);
      bytes.frames++;
    }
  }
}
PROFILE.on = false;
const secs = SECONDS, players = g.civs.filter((c) => !c.horde).length;
const out = {
  map: MAP, bodies: placed, kind: KIND, players, seconds: secs, army: ARMY,
  live: { mean: Math.round(live.reduce((a, b) => a + b, 0) / Math.max(1, live.length)), max: Math.max(...live), end: h.count },
  packs: { mean: Math.round(packs.reduce((a, b) => a + b, 0) / Math.max(1, packs.length)), max: Math.max(...packs) },
  killed: h.stats.killed, lost: h.stats.lost, bounty: h.stats.bounty,
  hordeStepMs: stat(hordeMs), creaturesMs: stat(PROFILE.creatures), fieldMs: stat(PROFILE.field), tickMs: stat(ticks),
  units: g.units.size,
  wire: {
    playerKBs: r2(bytes.player / players / secs / 1024), playerDeflatedKBs: r2(bytes.playerZ / players / secs / 1024),
    spectatorKBs: r2(bytes.spec / secs / 1024), spectatorDeflatedKBs: r2(bytes.specZ / secs / 1024),
    playerFrame: stat(sizes.player), spectatorFrame: stat(sizes.spec),
  },
};
console.log(JSON.stringify(out, null, 1));
if (JSON_OUT) (await import('node:fs')).writeFileSync(JSON_OUT, JSON.stringify(out, null, 2));
