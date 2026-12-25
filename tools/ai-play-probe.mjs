// AI play probe (fb/aiplay, 2026-12-25): how the Adaptive AI holds up against a human stand-in (server/sim/actionAIProxy.js).
// Seat 0 is the proxy (a strong player who opens on economy and pushes early, or a weak, passive one); in the team modes its
// teammates and all its rivals are ordinary Adaptive AIs. Reported per mode:
//   - proxy side wins / AI side wins / undecided at the cap (and who leads there)
//   - time to win (the proxy's wins, the AI's wins)
//   - closeness: the power ratio (actionAIAdaptive.powers, summed per team: army at its health + 3 min of income + bases)
//     of the proxy's side over the AI side, sampled every minute from minute 3: the mean |ln ratio| and the share of
//     minutes within 1.5x either way; also the ratio at minutes 8, 15, 25
//   - the AI's mean level and, where present, its catch-up boost (civ.aiBoost)
//   - early safety (the weak proxy): units and value lost by minute 10 and 15, and bases lost by minute 15
// Usage: node tools/ai-play-probe.mjs [proxy=strong|weak] [modes=1v1,2v2,3v3] [seeds=1..4] [minutes=60]
//   [--maps=twin_rivers,...] [--sim=path/to/server/sim/] [--out=file.json] [--from=file.json] [--workers=N] [--label=x]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const [proxyArg = 'strong', modesArg = '1v1,2v2,3v3', seedsArg = '1..4', minutesArg = '60'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const range = (s) => s.includes('..') ? (([a, b]) => Array.from({ length: b - a + 1 }, (_, i) => a + i))(s.split('..').map(Number)) : s.split(',').map(Number);
const seeds = range(seedsArg), minutes = Number(minutesArg), modes = modesArg.split(',');
const sim = flags.sim ? pathToFileURL(path.resolve(String(flags.sim)) + path.sep).href : new URL('../server/sim/', import.meta.url).href;
const poolSize = Math.max(1, Number(flags.workers) || Math.max(1, os.cpus().length - 1));
// maps per mode (start positions for the seat count; --maps overrides)
const MAPS = {
  '1v1': ['twin_rivers', 'fortress_pass', 'serpentine', 'mirefen_gap', 'crossroads', 'highland_fork'],
  '2v2': ['crossroads', 'highland_fork', 'stepping_stones', 'quarry_highlands'],
  '3v3': ['continental_divide', 'twin_continents', 'iron_basin'],
};
const TEAMS = { '1v1': [0, 1], '2v2': [0, 0, 1, 1], '3v3': [0, 0, 0, 1, 1, 1] };

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(job.sim + 'actionDefinitions.js');
const { powers } = await import(job.sim + 'actionAIAdaptive.js');
const P = ['warlord', 'merchant', 'builder'];
const slots = job.teams.map((t, i) => ({ human: false, difficulty: 'adaptive', personality: i === 0 ? 'warlord' : P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'play-' + job.map + '-' + job.seed, seed: job.seed, map: job.map, slots, teamOf: job.teams, teamSize: Math.max(...job.teams.map((t) => job.teams.filter((x) => x === t).length)) });
g.civs[0].aiPlan.script = { proxy: job.proxy, human: true };
const value = (t) => { const c = ACTION_UNITS[t]?.cost || {}; return (c.materials || 0) + 1.5 * (c.energy || 0); };
const lost = [0, 0], lostValue = [0, 0], early = {};
const record = g.recordEngagement.bind(g);
g.recordEngagement = (source, target, weapon, damage) => {
  const r = record(source, target, weapon, damage);
  if (target?.isUnit && target.hp <= 0 && g.civs[target.owner]) { const side = g.civs[target.owner].team === g.civs[0].team ? 0 : 1; lost[side]++; lostValue[side] += value(target.type); }
  return r;
};
const samples = [];
let error = null;
const t0 = performance.now();
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 600 === 0) {
      const pw = powers(g); let mine = 0, theirs = 0;
      for (const c of g.civs) if (c.alive && !c.horde) { if (c.team === g.civs[0].team) mine += pw[c.id]; else theirs += pw[c.id]; }
      const ai = g.civs.filter((c) => c.team !== g.civs[0].team && c.alive);
      const bases = (team) => g.sites.filter((s) => s.slots && s.hq && s.owner >= 0 && g.civs[s.owner].team === team).length;
      samples.push({ m: i / 600, ratio: theirs > 0 ? mine / theirs : 99, mine: Math.round(mine), theirs: Math.round(theirs), bases: [bases(g.civs[0].team), g.sites.filter((s) => s.slots && s.hq && s.owner >= 0 && g.civs[s.owner].team !== g.civs[0].team).length],
        level: ai.length ? ai.reduce((n, c) => n + (c.aiPlan?.adapt?.level ?? 1.5), 0) / ai.length : null, boost: ai.length ? ai.reduce((n, c) => n + (c.aiPlan?.adapt?.boost || 0), 0) / ai.length : 0,
        income: [Math.round((g.civs[0].rates?.materials || 0) * 60), ai.length ? Math.round(ai.reduce((n, c) => n + (c.rates?.materials || 0), 0) / ai.length * 60) : 0], lost: [...lost], lostValue: [...lostValue] });
    }
  }
} catch (e) { error = String(e.stack || e); }
const winTeam = g.winner ? g.civs[g.winner.civ]?.team : null;
parentPort.postMessage({ mode: job.mode, map: job.map, seed: job.seed, proxy: job.proxy, error, time: Math.round(g.time), over: !!g.over, proxyWon: g.over ? winTeam === g.civs[0].team : null,
  samples, wall: Math.round((performance.now() - t0) / 1000), proxyAlive: g.civs[0].alive });
`;

function run(job) {
  return new Promise((resolve) => {
    const w = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 3072 } });
    w.once('message', (m) => { resolve(m); w.terminate(); });
    w.once('error', (e) => resolve({ mode: job.mode, map: job.map, seed: job.seed, error: String(e.stack || e) }));
  });
}

const jobs = [];
for (const mode of modes) for (const map of (flags.maps ? String(flags.maps).split(',') : MAPS[mode])) for (const seed of seeds) {
  const def = MAP_CATALOG.find((m) => m.id === map);
  jobs.push({ mode, map, size: def.size, seed, minutes, proxy: proxyArg, teams: TEAMS[mode], sim });
}
const results = flags.from ? JSON.parse(fs.readFileSync(String(flags.from), 'utf8')) : [];
if (flags.from) jobs.length = 0;
let next = 0;
const t0 = Date.now();
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    if (flags.out) fs.writeFileSync(String(flags.out), JSON.stringify(results));
    const s = r.samples?.at(-1);
    console.error(`${r.mode} ${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${(r.time / 60).toFixed(1)} min, ${r.over ? (r.proxyWon ? 'PROXY won' : 'AI won') : 'cap'}, ratio ${s?.ratio?.toFixed(2)}, level ${s?.level?.toFixed(2)}, boost ${s?.boost?.toFixed(2)}, ${r.wall}s`}`);
  }
}));

// ---- report
const mean = (a) => (a.length ? a.reduce((s, x) => s + x, 0) / a.length : NaN);
const median = (a) => { const s = [...a].sort((x, y) => x - y); return s.length ? s[Math.floor((s.length - 1) / 2)] : NaN; };
const f1 = (x) => (Number.isFinite(x) ? x.toFixed(1) : '-'), f2 = (x) => (Number.isFinite(x) ? x.toFixed(2) : '-');
const lines = [`AI play probe (${flags.label || sim}): ${proxyArg} proxy in seat 0, seeds ${seeds.join(',')}, ${minutes}-min cap, ${Math.round((Date.now() - t0) / 1000)} s wall`, '',
  '| Mode | Matches | Proxy wins / AI wins / cap (proxy ahead) | Proxy win rate | Time to win: proxy / AI (median min) | Mean abs ln ratio | Minutes within 1.5x | Ratio @8 / @15 / @25 | AI level mean / max | AI boost mean / max | Proxy side lost by 10 / 15 min (units) | Proxy bases @15 |',
  '|---|---|---|---|---|---|---|---|---|---|---|---|'];
for (const mode of modes) {
  const rs = results.filter((r) => r.mode === mode && !r.error);
  if (!rs.length) continue;
  const pw = rs.filter((r) => r.over && r.proxyWon), aw = rs.filter((r) => r.over && !r.proxyWon), cap = rs.filter((r) => !r.over);
  const capAhead = cap.filter((r) => (r.samples.at(-1)?.ratio || 0) > 1).length;
  const gaps = [], within = [];
  for (const r of rs) for (const s of r.samples) if (s.m >= 3) { const l = Math.abs(Math.log(Math.max(.01, Math.min(99, s.ratio)))); gaps.push(l); within.push(l <= Math.log(1.5) ? 1 : 0); }
  const at = (m) => median(rs.map((r) => r.samples.find((s) => s.m === m)?.ratio).filter((x) => x != null && x < 99));
  const lv = rs.flatMap((r) => r.samples.map((s) => s.level).filter((x) => x != null)), bo = rs.flatMap((r) => r.samples.map((s) => s.boost || 0));
  const lostBy = (m) => mean(rs.map((r) => r.samples.find((s) => s.m === m)?.lost[0]).filter((x) => x != null));
  const bases15 = mean(rs.map((r) => r.samples.find((s) => s.m === 15)?.bases[0]).filter((x) => x != null));
  lines.push(`| ${mode} | ${rs.length} | ${pw.length} / ${aw.length} / ${cap.length} (${capAhead}) | ${Math.round(pw.length / rs.length * 100)}% | ${f1(median(pw.map((r) => r.time / 60)))} / ${f1(median(aw.map((r) => r.time / 60)))} | ${f2(mean(gaps))} | ${Math.round(mean(within) * 100)}% | ${f2(at(8))} / ${f2(at(15))} / ${f2(at(25))} | ${f2(mean(lv))} / ${f2(Math.max(...lv))} | ${f2(mean(bo))} / ${f2(Math.max(0, ...bo))} | ${f1(lostBy(10))} / ${f1(lostBy(15))} | ${f1(bases15)} |`);
}
const errs = results.filter((r) => r.error);
if (errs.length) lines.push('', `Errors: ${errs.length} (${errs.map((r) => `${r.mode} ${r.map} ${r.seed}`).join(', ')})`);
console.log(lines.join('\n'));
