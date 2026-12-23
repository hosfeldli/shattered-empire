// AI air probe (fb/aiair, 2026-12-23, user: "The AI also has an aversion to using air vehicles"): AI-only matches on the
// authored maps, headless in worker threads, measuring how the Adaptive AI uses its air arm. Per AI seat:
//   - Tier II minute, first airfield (completed) minute, first airframe minute
//   - airframes alive at minutes 15, 25 and 35 (and by type), air's share of the army's value then
//   - airframes built by type, aircraft lost, sorties (take-offs) and air orders by kind
//   - why the airfield bought nothing (actionAIAir.AIR_DIAG): share cap (plain, cut by enemy AA, cut by the lean), no tier,
//     a preferred unit took the slot, the picked airframe was unaffordable, nothing picked
//   - kills: air's share of the AI's kills (count and value)
//   - parked: aircraft-seconds on the ground with no order while healthy (never tasked)
// Plus match length and who won. Usage:
//   node tools/ai-air-probe.mjs [maps=all|id,id] [seeds=1,2] [minutes=40] [--workers=N] [--sim=dir] [--out=file.json] [--from=file.json]
import fs from 'node:fs';
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'all', seedsArg = '1,2', minutesArg = '40'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = mapsArg === 'all' ? MAP_CATALOG : MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const poolSize = Math.max(1, Number(flags.workers) || Math.min(3, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(job.sim + 'actionDefinitions.js');
const airMod = await import(job.sim + 'actionAIAir.js');
if (airMod.AIR_DIAG) airMod.AIR_DIAG.on = true;
const P = ['warlord', 'merchant', 'builder'];
const slots = Array.from({ length: job.players }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'air-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots });
const value = (t) => { const c = ACTION_UNITS[t]?.cost || {}; return ((c.materials || 0) + (c.energy || 0)) / (ACTION_UNITS[t]?.batch || 1); };
const air = (t) => !!ACTION_UNITS[t]?.air && !ACTION_UNITS[t].drone;   // repair drones fly themselves (not the air arm)
const S = {};
for (const c of g.civs) if (c.isAI && !c.horde) S[c.id] = { tier2: null, tier3: null, airfield: null, firstAir: null, at: {}, built: {}, lost: {}, sorties: 0, orders: {},
  killers: {}, kills: 0, airKills: 0, killValue: 0, airKillValue: 0, parkedSec: 0, airSec: 0 };
const known = new Set(), wasGrounded = new Map();
const record = g.recordEngagement.bind(g);
g.recordEngagement = (source, target, weapon, damage) => {
  const r = record(source, target, weapon, damage);
  if (target?.isUnit && target.hp <= 0 && source && S[source.owner] && g.hostile(source.owner, target.owner)) {
    const st = g.units.get(source.id)?.type || source.type;
    const s = S[source.owner], v = value(target.type);
    s.kills++; s.killValue += v;
    if (air(st)) { s.airKills++; s.airKillValue += v; }
  }
  if (target?.isUnit && target.hp <= 0 && S[target.owner] && air(target.type)) {
    S[target.owner].lost[target.type] = (S[target.owner].lost[target.type] || 0) + 1;
    const kt = g.units.get(source?.id)?.type || g.buildings.get(source?.id)?.type || source?.type || '?';
    const o = (S[target.owner].killers[target.type] ??= {}); o[kt] = (o[kt] || 0) + 1;
  }
  return r;
};
const command = g.command.bind(g);
g.command = (civId, cmd) => {
  const r = command(civId, cmd);
  if (!r?.error && S[civId] && cmd.c === 'airMission') S[civId].orders[cmd.mission] = (S[civId].orders[cmd.mission] || 0) + (cmd.units?.length || 1);
  return r;
};
const marks = [15, 25, 35];
let error = null;
const t0 = performance.now();
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 10) continue;
    const t = g.time;
    for (const c of g.civs) {
      const s = S[c.id]; if (!s) continue;
      if (s.tier2 == null && c.age >= 1) s.tier2 = t;
      if (s.tier3 == null && c.age >= 2) s.tier3 = t;
    }
    for (const b of g.buildings.values()) { const s = S[b.owner]; if (s && b.type === 'airfield' && b.done && s.airfield == null) s.airfield = t; }
    for (const u of g.units.values()) {
      const s = S[u.owner]; if (!s || !air(u.type)) continue;
      if (!known.has(u.id)) { known.add(u.id); s.built[u.type] = (s.built[u.type] || 0) + 1; if (s.firstAir == null) s.firstAir = t; }
      s.airSec++;
      const prev = wasGrounded.get(u.id);
      if (prev === true && !u.grounded) s.sorties++;
      if (prev === undefined && !u.grounded) s.sorties++;
      wasGrounded.set(u.id, !!u.grounded);
      if (u.grounded && !u.airOrder && u.hp >= u.maxHp * .95 && (u.fuel == null || u.fuel > 0)) s.parkedSec++;
    }
    const m = Math.round(t / 60);
    if (marks.includes(m) && t % 60 < 1) for (const c of g.civs) {
      const s = S[c.id]; if (!s || s.at[m]) continue;
      let total = 0, av = 0, frames = 0; const by = {};
      for (const u of g.units.values()) if (u.owner === c.id && u.hp > 0 && ACTION_UNITS[u.type] && ACTION_UNITS[u.type].cat !== 'engineer') {
        total += value(u.type); if (air(u.type)) { av += value(u.type); frames++; by[u.type] = (by[u.type] || 0) + 1; }
      }
      s.at[m] = { frames, share: total ? Math.round(av / total * 1000) / 1000 : 0, by, alive: c.alive };
    }
  }
} catch (e) { error = String(e.stack || e); }
const seats = g.civs.filter((c) => S[c.id]).map((c) => ({ id: c.id, alive: c.alive, sites: g.sites.filter((s) => s.owner === c.id && s.slots).length, ...S[c.id] }));
parentPort.postMessage({ map: job.id, seed: job.seed, players: job.players, error, length: Math.round(g.time), over: !!g.over, winner: g.winner?.civ ?? null,
  wall: Math.round((performance.now() - t0) / 1000), diag: airMod.AIR_DIAG?.counts || {}, seats });
`;

function run(job) {
  return new Promise((resolve) => {
    const worker = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    worker.once('message', (m) => { resolve(m); worker.terminate(); });
    worker.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}

const jobs = [];
for (const def of maps) for (const seed of seeds) jobs.push({ id: def.id, size: def.size, players: def.players, seed, minutes, sim: SIM });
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
const ok = results.filter((r) => !r.error), seats = ok.flatMap((r) => r.seats);
const med = (a) => { const v = a.filter((x) => x != null).sort((x, y) => x - y); return v.length ? v[Math.floor(v.length / 2)] : null; };
const mean = (a) => { const v = a.filter((x) => x != null); return v.length ? v.reduce((s, x) => s + x, 0) / v.length : null; };
const f1 = (x, d = 1) => x == null ? '-' : (+x).toFixed(d);
const mins = (x) => x == null ? '-' : (x / 60).toFixed(1);
const lines = [`# AI air probe: ${ok.length} matches (${maps.map((m) => m.id).join(', ')}; seeds ${seeds.join(',')}; ${minutes} min cap), ${seats.length} AI seats`, ''];
lines.push('| Metric | Value |', '|---|---|');
const never = (k) => seats.filter((s) => s[k] == null).length;
lines.push(`| Tier II / Tier III minute (median) | ${mins(med(seats.map((s) => s.tier2)))} / ${mins(med(seats.map((s) => s.tier3)))} |`);
lines.push(`| First airfield minute (median of seats that built one) | ${mins(med(seats.map((s) => s.airfield)))} (${never('airfield')} of ${seats.length} seats never) |`);
lines.push(`| First airframe minute (median) | ${mins(med(seats.map((s) => s.firstAir)))} (${never('firstAir')} never) |`);
for (const m of [15, 25, 35]) {
  const at = seats.map((s) => s.at[m]).filter((a) => a && a.alive !== false);
  lines.push(`| Airframes at minute ${m} (mean, seats alive) | ${f1(mean(at.map((a) => a.frames)))} (share of army value ${f1(100 * (mean(at.map((a) => a.share)) || 0))} %, n ${at.length}) |`);
}
const sumObj = (k) => { const o = {}; for (const s of seats) for (const [t, n] of Object.entries(s[k] || {})) o[t] = (o[t] || 0) + n; return o; };
const fmt = (o) => Object.entries(o).sort((a, b) => b[1] - a[1]).map(([t, n]) => `${t} ${n}`).join(', ') || '-';
lines.push(`| Airframes built (all seats) | ${fmt(sumObj('built'))} |`);
lines.push(`| Aircraft lost | ${fmt(sumObj('lost'))} |`);
{ const k = {}; for (const s of seats) for (const [t, o] of Object.entries(s.killers || {})) for (const [by, n] of Object.entries(o)) { const m = (k[t] ??= {}); m[by] = (m[by] || 0) + n; }
  for (const [t, o] of Object.entries(k)) lines.push(`| ${t} shot down by | ${fmt(o)} |`); }
lines.push(`| Sorties (take-offs) per seat | ${f1(mean(seats.map((s) => s.sorties)))} |`);
lines.push(`| Air orders (aircraft x order) | ${fmt(sumObj('orders'))} |`);
const kills = seats.reduce((n, s) => n + s.kills, 0), ak = seats.reduce((n, s) => n + s.airKills, 0);
const kv = seats.reduce((n, s) => n + s.killValue, 0), akv = seats.reduce((n, s) => n + s.airKillValue, 0);
lines.push(`| Air's share of kills (count / value) | ${f1(100 * ak / Math.max(1, kills))} % / ${f1(100 * akv / Math.max(1, kv))} % |`);
const airSec = seats.reduce((n, s) => n + s.airSec, 0), parked = seats.reduce((n, s) => n + s.parkedSec, 0);
lines.push(`| Healthy aircraft parked with no order | ${f1(100 * parked / Math.max(1, airSec))} % of aircraft-seconds |`);
const diag = {}; for (const r of ok) for (const [k, n] of Object.entries(r.diag || {})) diag[k] = (diag[k] || 0) + n;
const dTotal = Object.entries(diag).filter(([k]) => !k.startsWith('share') && k !== 'tier').reduce((n, [, x]) => n + x, 0);
lines.push(`| Airfield decisions (free queue slot, per plan) | ${Object.entries(diag).filter(([k]) => !k.startsWith('share') && k !== 'tier').sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${f1(100 * n / Math.max(1, dTotal), 0)} %`).join(', ')} |`);
const nulls = Object.entries(diag).filter(([k]) => k.startsWith('share') || k === 'tier');
const nTotal = nulls.reduce((n, [, x]) => n + x, 0);
lines.push(`| airPick null at the airfield, by gate | ${nulls.sort((a, b) => b[1] - a[1]).map(([k, n]) => `${k} ${f1(100 * n / Math.max(1, nTotal), 0)} %`).join(', ')} |`);
lines.push(`| Match length (median min) / ended | ${mins(med(ok.map((r) => r.length)))} / ${ok.filter((r) => r.over).length} of ${ok.length} |`);
const wins = {}; for (const r of ok) if (r.winner != null) wins[r.winner] = (wins[r.winner] || 0) + 1;
lines.push(`| Wins by seat | ${fmt(wins)} |`);
console.log(lines.join('\n'));
