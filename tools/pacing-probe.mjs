// Pacing and economy probe (pacing lane, 2026-12-22): AI-only matches on authored maps, run headless in worker threads,
// measuring where the time goes in a normal match. Per match and per seat:
//   income curves (materials and energy rates, sampled every minute), stockpiles, what materials and energy were spent
//   on (units, facilities, field works, era advances, the strategic programme, the rest), the time each seat reached
//   Tier II and Tier III, the first major battle (the first minute in which 1,500+ resource value of units died), the
//   AI postures over time, strategic missiles launched, when each seat fell, and how the match ended.
// Usage: node tools/pacing-probe.mjs [maps=id,id|all|eight] [seeds=1,2] [minutes=100] [--sim=dir] [--out=file.json]
//   [--from=file.json] [--workers=N]
// --from re-prints the tables from saved results; two --from files (--from=a.json,b.json) print before / after.
import fs from 'node:fs';
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

export const EIGHT_MAPS = ['twin_rivers', 'mirefen_gap', 'serpentine', 'crossroads', 'highland_fork', 'fortress_pass', 'stepping_stones', 'saltmarsh_estuary'];
const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'eight', seedsArg = '1,2', minutesArg = '100'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const mapIds = mapsArg === 'all' ? MAP_CATALOG.map((m) => m.id) : mapsArg === 'eight' ? EIGHT_MAPS : mapsArg.split(',');
const maps = MAP_CATALOG.filter((m) => mapIds.includes(m.id));
const seeds = seedsArg.includes('..') ? (([a, b]) => Array.from({ length: b - a + 1 }, (_, i) => a + i))(seedsArg.split('..').map(Number)) : seedsArg.split(',').map(Number);
const minutes = Number(minutesArg);
const poolSize = Math.max(1, Number(flags.workers) || Math.min(8, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_BUILDINGS, ACTION_UNITS, MISSILE_PROJECT, TIERS } = await import(job.sim + 'actionDefinitions.js');
const P = ['warlord', 'merchant', 'builder'];
const slots = Array.from({ length: job.players }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'pace-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots });
const n = g.civs.length;
const value = (c) => (c?.materials || 0) + (c?.energy || 0);
const seen = new Map(), seenB = new Set(), launched = new Set();
const seats = g.civs.map((c) => ({ id: c.id, mat: [], en: [], rm: [], re: [], army: [], units: [], states: [], bases: [], unsettled: [], settled: [], ruinFA: 0, tier2: null, tier3: null, fell: null,
  spend: { units: [0, 0], facilities: [0, 0], works: [0, 0], tiers: [0, 0], strategic: [0, 0] }, gathered: [0, 0], missiles: 0 }));
const lost = [];   // resource value of units killed, per minute
let error = null, lastMat = g.civs.map((c) => c.res.materials), lastEn = g.civs.map((c) => c.res.energy);
const add = (s, k, cost, f = 1) => { s.spend[k][0] += (cost?.materials || 0) * f; s.spend[k][1] += (cost?.energy || 0) * f; };
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    // income gathered this tick (rates are per second, the tick is .1 s)
    for (const c of g.civs) if (c.alive && c.rates) { seats[c.id].gathered[0] += Math.max(0, c.rates.materials || 0) * .1; seats[c.id].gathered[1] += Math.max(0, c.rates.energy || 0) * .1; }
    if (i % 25) continue;
    const minute = Math.floor(g.time / 60);
    const live = new Set();
    for (const u of g.units.values()) {
      if (u.owner < 0 || u.owner >= n || u.auto) continue;
      live.add(u.id);
      if (!seen.has(u.id)) { const d = ACTION_UNITS[u.type]; seen.set(u.id, { owner: u.owner, v: value(d?.cost) }); add(seats[u.owner], 'units', d?.cost); }
    }
    for (const [id, r] of seen) if (!live.has(id)) { lost[minute] = (lost[minute] || 0) + r.v; seen.delete(id); }
    for (const b of g.buildings.values()) {
      if (b.owner < 0 || b.owner >= n || seenB.has(b.id)) continue;
      seenB.add(b.id);
      const d = ACTION_BUILDINGS[b.type];
      if (b.type === 'town' && g.time > 5) seats[b.owner].settled.push(Math.round(g.time));
      if (b.type === 'town' || b.perimeterSlot || b.centre) continue;   // headquarters (establishing) and perimeter fall to 'other'
      add(seats[b.owner], d?.field ? 'works' : 'facilities', d?.cost);
    }
    for (const p of g.projectiles.values()) if (p.strategic && !launched.has(p.id)) { launched.add(p.id); if (seats[p.owner]) seats[p.owner].missiles++; }
    for (const c of g.civs) {
      const s = seats[c.id];
      if (c.age >= 1 && s.tier2 == null) { s.tier2 = g.time; add(s, 'tiers', TIERS[1].cost); }
      if (c.age >= 2 && s.tier3 == null) { s.tier3 = g.time; add(s, 'tiers', TIERS[2].cost); }
      if (!c.alive && s.fell == null) s.fell = g.time;
    }
    for (const b of g.buildings.values()) if (b.project?.kind === 'missile' && !b.project.probed && seats[b.owner]) { b.project.probed = 1; add(seats[b.owner], 'strategic', MISSILE_PROJECT.cost); }
    if (i % 600) continue;
    for (const c of g.civs) {
      const s = seats[c.id];
      s.mat.push(Math.round(c.res.materials)); s.en.push(Math.round(c.res.energy));
      s.rm.push(Math.round((c.rates?.materials || 0) * 60)); s.re.push(Math.round((c.rates?.energy || 0) * 60));
      let army = 0, count = 0;
      for (const u of g.units.values()) if (u.owner === c.id && !u.auto) { army += value(ACTION_UNITS[u.type]?.cost); count++; }
      let hqs = 0, bare = 0;
      for (const site of g.sites) if (site.slots && site.owner === c.id) { if (site.hq) hqs++; else bare++; }
      s.bases.push(hqs); s.unsettled.push(bare);
      // a Final Assault whose objective is a ruin (its headquarters already destroyed), not a living base
      const tgt = g.siteById.get(c.aiPlan?.target);
      if (c.alive && c.aiPlan?.state === 'Final Assault' && tgt && !tgt.hq) s.ruinFA++;
      s.army.push(army); s.units.push(count); s.states.push(c.alive ? (c.aiPlan?.state || '-') : 'dead');
    }
  }
} catch (e) { error = String(e.stack || e); }
for (const c of g.civs) { const s = seats[c.id]; s.alive = c.alive; s.endMat = Math.round(c.res.materials); s.endEn = Math.round(c.res.energy); s.gathered = s.gathered.map(Math.round);
  for (const k in s.spend) s.spend[k] = s.spend[k].map(Math.round); }
parentPort.postMessage({ map: job.id, seed: job.seed, players: n, error, length: Math.round(g.time), over: !!g.over, how: g.winner?.how || null, winner: g.winner?.civ ?? null,
  lost: Array.from({ length: Math.ceil(g.time / 60) + 1 }, (_, m) => Math.round(lost[m] || 0)), seats });
`;

function run(job) {
  return new Promise((resolve) => {
    const w = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    w.once('message', (m) => { resolve(m); w.terminate(); });
    w.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}

const fromFiles = flags.from ? String(flags.from).split(',') : [];
const sets = fromFiles.map((f) => JSON.parse(fs.readFileSync(f, 'utf8')));
if (!fromFiles.length) {
  const results = [], jobs = [];
  for (const seed of seeds) for (const def of maps) jobs.push({ id: def.id, size: def.size, players: def.players, seed, minutes, sim: SIM });
  let next = 0;
  await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
    while (next < jobs.length) {
      const r = await run(jobs[next++]);
      results.push(r);
      if (flags.out) fs.writeFileSync(String(flags.out), JSON.stringify(results));
      console.error(`${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${(r.length / 60).toFixed(1)} min, ${r.over ? r.how : 'cap'}`}`);
    }
  }));
  sets.push(results);
}

// ---- report ----
const mean = (a) => (a.length ? a.reduce((s, x) => s + x, 0) / a.length : NaN);
const q = (a, p) => { const s = [...a].sort((x, y) => x - y); if (!s.length) return NaN; const k = (s.length - 1) * p, lo = Math.floor(k); return s[lo] + (s[Math.min(s.length - 1, lo + 1)] - s[lo]) * (k - lo); };
const f1 = (x) => (Number.isFinite(x) ? x.toFixed(1) : '-');
const f0 = (x) => (Number.isFinite(x) ? Math.round(x).toString() : '-');
const firstBattle = (r, at = 1500) => { const m = r.lost.findIndex((v) => v >= at); return m < 0 ? null : m; };
const label = (i) => (sets.length > 1 ? (i ? 'After' : 'Before') : '');
const out = [];
for (const [i, rs0] of sets.entries()) {
  const rs = rs0.filter((r) => !r.error);
  out.push(`## ${label(i)} ${rs.length} matches (${rs0.length - rs.length} errors)`, '');
  out.push('| Map | Matches | Median (min) | p90 | Mean | Decided | Tier II (median min) | Tier III | First battle (min) | Missiles / match |', '|---|---|---|---|---|---|---|---|---|---|');
  const row = (name, xs) => {
    const len = xs.map((r) => r.length / 60), seats = xs.flatMap((r) => r.seats);
    out.push(`| ${name} | ${xs.length} | ${f1(q(len, .5))} | ${f1(q(len, .9))} | ${f1(mean(len))} | ${xs.filter((r) => r.over).length}/${xs.length} | ${f1(q(seats.filter((s) => s.tier2 != null).map((s) => s.tier2 / 60), .5))} | ${f1(q(seats.filter((s) => s.tier3 != null).map((s) => s.tier3 / 60), .5))} | ${f1(q(xs.map((r) => firstBattle(r)).filter((m) => m != null), .5))} | ${f1(mean(xs.map((r) => r.seats.reduce((a, s) => a + s.missiles, 0))))} |`);
  };
  for (const m of [...new Set(rs.map((r) => r.map))]) row(m, rs.filter((r) => r.map === m));
  row('**all**', rs);
  out.push('', '| Ended by | Matches |', '|---|---|');
  const how = {};
  for (const r of rs) how[r.over ? r.how : 'cap'] = (how[r.over ? r.how : 'cap'] || 0) + 1;
  for (const [k, v] of Object.entries(how)) out.push(`| ${k} | ${v} |`);
  // economy over time (all seats alive at that minute)
  out.push('', '| Minute | Seats alive | Materials income /min | Energy income /min | Materials stock | Energy stock | Army value | Units | Headquarters (mean) | Held without HQ (mean) |', '|---|---|---|---|---|---|---|---|---|---|');
  for (const m of [4, 9, 14, 19, 24, 29, 34, 39, 49, 59]) {
    const ss = rs.flatMap((r) => r.seats.filter((s) => s.states[m] && s.states[m] !== 'dead'));
    if (!ss.length) continue;
    const at = (k) => f0(q(ss.map((s) => s[k][m]), .5));
    const avg = (k) => (ss.some((s) => s[k]?.length) ? f1(mean(ss.map((s) => s[k]?.[m] || 0))) : '-');
    out.push(`| ${m + 1} | ${ss.length} | ${at('rm')} | ${at('re')} | ${at('mat')} | ${at('en')} | ${at('army')} | ${at('units')} | ${avg('bases')} | ${avg('unsettled')} |`);
  }
  // spending shares
  const seats = rs.flatMap((r) => r.seats);
  const tot = seats.reduce((a, s) => [a[0] + s.gathered[0], a[1] + s.gathered[1]], [0, 0]);
  out.push('', '| Spent on | Materials (share of gathered) | Energy |', '|---|---|---|');
  for (const k of ['units', 'facilities', 'works', 'tiers', 'strategic']) {
    const v = seats.reduce((a, s) => [a[0] + s.spend[k][0], a[1] + s.spend[k][1]], [0, 0]);
    out.push(`| ${k} | ${(100 * v[0] / tot[0]).toFixed(1)} % | ${(100 * v[1] / tot[1]).toFixed(1)} % |`);
  }
  const endM = seats.filter((s) => s.alive).map((s) => s.endMat), endE = seats.filter((s) => s.alive).map((s) => s.endEn);
  out.push(`| (stock left, surviving seats, median) | ${f0(q(endM, .5))} | ${f0(q(endE, .5))} |`, '');
  // postures
  const post = {};
  for (const s of seats) for (const st of s.states) if (st !== 'dead') post[st] = (post[st] || 0) + 1;
  const pt = Object.values(post).reduce((a, b) => a + b, 0);
  out.push(`Final Assault minutes on a ruin (no headquarters) per seat: ${f1(mean(seats.map((s) => s.ruinFA || 0)))}`, '');
  out.push('Posture minutes: ' + Object.entries(post).sort((a, b) => b[1] - a[1]).map(([k, v]) => `${k} ${(100 * v / pt).toFixed(0)} %`).join(', '), '');
}
console.log(out.join('\n'));
