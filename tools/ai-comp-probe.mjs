// AI composition-response probe (aicomp, 2026-12-21): does the Adaptive AI answer a player who commits to one unit type?
// A scripted side (seat 0: a normal AI whose production is held to one composition through the plan's probe hook,
// p.script.only, in actionAI.buildArmy) plays a 1v1 against an Adaptive AI (seat 1). Reported per composition:
//   - the AI's production (value) that counters the scripted mix (counter table edge >= .4), by phase
//   - how long after the scripted side fields its mono type the AI's production reaches COUNTER_SHARE of counters
//     (over a rolling 3-minute window)
//   - who won (or, at the time cap, who leads on bases + army value), and value killed per value lost by the AI
// Usage: node tools/ai-comp-probe.mjs [comps=tanks,at,heli,infantry,artillery] [seeds=1,2,3,4] [minutes=40]
//   [--map=twin_rivers] [--sim=path/to/server/sim/] [--out=file.json] [--from=file.json] [--workers=N]
//   --sim runs another build (e.g. a worktree of the commit before), which needs the p.script hook.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';
import { ACTION_UNITS } from '../server/sim/actionDefinitions.js';
import { COUNTER_UNITS, COUNTER_WIN } from '../server/sim/counterTable.js';

const COMPS = {
  tanks: ['tank'],
  at: ['anti_armor'],
  heli: ['helicopter'],
  infantry: ['rifle_squad'],
  artillery: ['sp_artillery', 'mortar_team'],
};
const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const [compsArg = Object.keys(COMPS).join(','), seedsArg = '1,2,3,4', minutesArg = '40'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const comps = compsArg.split(','), seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const mapId = flags.map || 'twin_rivers', def = MAP_CATALOG.find((m) => m.id === mapId);
const sim = flags.sim ? pathToFileURL(path.resolve(String(flags.sim)) + path.sep).href : new URL('../server/sim/', import.meta.url).href;
const poolSize = Math.max(1, Number(flags.workers) || Math.max(1, os.cpus().length - 1));
const COUNTER_SHARE = .4;

const IDX = Object.fromEntries(COUNTER_UNITS.map((t, i) => [t, i]));
const edge = (a, b) => IDX[a] == null || IDX[b] == null ? 0 : (COUNTER_WIN[IDX[a]][IDX[b]] - COUNTER_WIN[IDX[b]][IDX[a]]) / 100;
const value = (t) => { const c = ACTION_UNITS[t]?.cost || {}; return ((c.materials || 0) + 2 * (c.energy || 0)) / (ACTION_UNITS[t]?.batch || 1); };

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(job.sim + 'actionDefinitions.js');
const P = ['warlord', 'merchant', 'builder'];
const slots = [{ human: false, difficulty: 'adaptive', personality: 'warlord' }, { human: false, difficulty: 'adaptive', personality: P[job.seed % 3] }];
const g = new ActionGame({ id: 'comp-' + job.comp + '-' + job.seed, seed: job.seed, map: job.map, slots });
g.civs[0].aiPlan.script = { only: job.only };
const value = (t) => { const c = ACTION_UNITS[t]?.cost || {}; return ((c.materials || 0) + 2 * (c.energy || 0)) / (ACTION_UNITS[t]?.batch || 1); };
const built = [], seen = new Set(), lost = [0, 0], killed = [0, 0];
const record = g.recordEngagement.bind(g);
g.recordEngagement = (source, target, weapon, damage) => {
  const r = record(source, target, weapon, damage);
  if (target?.isUnit && target.hp <= 0 && (target.owner === 0 || target.owner === 1)) { lost[target.owner] += value(target.type); killed[1 - target.owner] += value(target.type); }
  return r;
};
let error = null;
const notes = [];
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick();
    for (const [to, m] of g.outbox) if (to === 0 && /scouted your/.test(m.text || '')) notes.push([Math.round(g.time), m.text]);
    g.outbox.length = 0;
    if (i % 20 === 0) for (const u of g.units.values()) if (!seen.has(u.id)) { seen.add(u.id); if (u.owner === 0 || u.owner === 1) built.push([u.owner, u.type, Math.round(g.time)]); }
  }
} catch (e) { error = String(e.stack || e); }
const end = g.civs.map((c) => {
  let army = 0; for (const u of g.units.values()) if (u.owner === c.id) army += value(u.type);
  return { alive: c.alive, sites: g.sites.filter((s) => s.owner === c.id && s.slots).length, army, level: c.aiPlan?.adapt?.level };
});
parentPort.postMessage({ comp: job.comp, seed: job.seed, error, time: Math.round(g.time), over: !!g.over, winner: g.winner ? g.winner.civ : null, built, lost, killed, end,
  aiNotes: (g.civs[1].aiPlan?.notes || []).filter((n) => /Massed/.test(n.text)).slice(0, 6), playerNotes: notes.slice(0, 4) });
`;

function run(job) {
  return new Promise((resolve) => {
    const w = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    w.once('message', (m) => { resolve(m); w.terminate(); });
    w.once('error', (e) => resolve({ comp: job.comp, seed: job.seed, error: String(e.stack || e) }));
  });
}

const jobs = [];
for (const comp of comps) for (const seed of seeds) jobs.push({ comp, only: COMPS[comp], seed, minutes, map: mapId, size: def.size, sim });
// --from=file.json: report on a saved run (--out) instead of playing
const results = flags.from ? JSON.parse(fs.readFileSync(String(flags.from), 'utf8')) : [];
if (flags.from) jobs.length = 0;
let next = 0;
const t0 = Date.now();
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    console.error(`${r.comp} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${Math.round(r.time / 60)} min, ${r.over ? 'won by seat ' + r.winner : 'cap'}, sites ${r.end.map((e) => e.sites).join('/')}, army ${r.end.map((e) => e.army).join('/')}`}`);
  }
}));
if (flags.out && !flags.from) fs.writeFileSync(String(flags.out), JSON.stringify(results));

// ---- report
const counters = (only) => new Set(COUNTER_UNITS.filter((t) => only.reduce((s, o) => s + edge(t, o), 0) / only.length >= .4));
const median = (a) => { const s = a.filter((x) => x != null).sort((x, y) => x - y); return s.length ? s[Math.floor((s.length - 1) / 2)] : null; };
const pct = (x) => x == null || !Number.isFinite(x) ? '-' : Math.round(x * 100) + '%';
const lines = [`AI composition probe: ${mapId} 1v1, scripted mono side (seat 0) vs Adaptive AI (seat 1), ${minutes}-min cap, seeds ${seeds.join(',')}, sim ${sim}, ${Math.round((Date.now() - t0) / 1000)} s wall`, '',
  '| Scripted mix | AI counter share of production: min 0-8 / 8-16 / 16-end | Delay to 40% counters (median) | AI wins / scripted wins / cap (AI ahead) | AI value killed per lost | AI note |',
  '|---|---|---|---|---|---|'];
for (const comp of comps) {
  const rs = results.filter((r) => r.comp === comp && !r.error), C = counters(COMPS[comp]);
  if (!rs.length) continue;
  const share = (a, b) => { let c = 0, t = 0; for (const r of rs) for (const [o, type, at] of r.built) if (o === 1 && at >= a * 60 && at < b * 60 && ACTION_UNITS[type]?.atk > 0) { t += value(type); if (C.has(type)) c += value(type); } return t ? c / t : null; };
  const delays = rs.map((r) => {
    const first = r.built.find(([o, type]) => o === 0 && COMPS[comp].includes(type))?.[2];
    if (first == null) return null;
    for (let t = first; t <= r.time; t += 15) {
      let c = 0, s = 0;
      for (const [o, type, at] of r.built) if (o === 1 && at > t - 180 && at <= t && ACTION_UNITS[type]?.atk > 0) { s += value(type); if (C.has(type)) c += value(type); }
      if (s >= 600 && c / s >= COUNTER_SHARE) return t - first;
    }
    return null;
  });
  let ai = 0, sc = 0, capAi = 0, cap = 0, k = 0, l = 0;
  for (const r of rs) {
    k += r.killed[1]; l += r.lost[1];
    if (r.over) { if (r.winner === 1) ai++; else sc++; continue; }
    cap++;
    const score = (e) => e.sites * 600 + e.army;
    if (score(r.end[1]) > score(r.end[0])) capAi++;
  }
  const d = median(delays);
  lines.push(`| ${comp} (${COMPS[comp].join(', ')}) | ${pct(share(0, 8))} / ${pct(share(8, 16))} / ${pct(share(16, 999))} | ${d == null ? 'never' : (d / 60).toFixed(1) + ' min'} (${delays.filter((x) => x != null).length}/${rs.length}) | ${ai} / ${sc} / ${cap} (${capAi}) | ${l ? (k / l).toFixed(2) : '-'} | ${rs.find((r) => r.aiNotes?.length)?.aiNotes[0]?.text || '-'} |`);
}
lines.push('', 'Counter types per mix (edge >= .4 in server/sim/counterTable.js): ' + comps.map((c) => `${c}: ${[...counters(COMPS[c])].join(', ')}`).join('; '));
console.log(lines.join('\n'));
