// AI style and pacing probe (aimatch, 2026-12-22, fun and visuals plan round 4): AI-only matches on authored maps, run
// headless in worker threads, measuring whether the Adaptive AI's match styles (combined arms / raider / turtler) play
// measurably differently, whether the results stay fair between them, and how long the matches run. Per AI:
//   raids (raid parties launched between pushes, actionAIStyles) and raid targets, raiders sent inside operations,
//   armed field works built (bunkers, Anti-Armor Emplacements, watchtowers, forts, AA), trench strokes dug,
//   counter-attacks, pushes, early armoured-push alerts (actionAIRush) and the scout's watches, and how it ended.
// Usage: node tools/ai-style-probe.mjs [maps=id,id|all] [seeds=1,2] [minutes=60] [--teams=0,1] [--sim=dir]
//   [--out=file.json] [--from=file.json] [--workers=N]
import fs from 'node:fs';
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'twin_rivers,fortress_pass,crossroads,stepping_stones', seedsArg = '1,2', minutesArg = '60'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = mapsArg === 'all' ? MAP_CATALOG : MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const teamOf = flags.teams ? String(flags.teams).split(',').map(Number) : null;
const poolSize = Math.max(1, Number(flags.workers) || Math.min(8, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_BUILDINGS } = await import(job.sim + 'actionDefinitions.js');
const P = ['warlord', 'merchant', 'builder'];
const n = job.teamOf ? job.teamOf.length : job.players;
const slots = Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'style-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots, ...(job.teamOf ? { teamOf: job.teamOf, teamSize: Math.max(...job.teamOf.map((t) => job.teamOf.filter((x) => x === t).length)) } : {}) });
const ARMED = new Set(['bunker', 'turret', 'guard_post', 'fort', 'aa_battery', 'artillery_post', 'city_turret']);
const works = g.civs.map(() => new Set()), raiders = g.civs.map(() => new Set()), firstPush = g.civs.map(() => null), contact = { t: null };
let error = null;
try {
  for (let i = 1; i <= job.minutes * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 50) continue;
    for (const b of g.buildings.values()) if (b.owner >= 0 && b.owner < works.length && ARMED.has(b.type) && !b.perimeterSlot && ACTION_BUILDINGS[b.type]?.field) works[b.owner].add(b.id);
    for (const c of g.civs) {
      const p = c.aiPlan;
      if (!p) continue;
      if (firstPush[c.id] == null && (p.state === 'Attacking' || p.state === 'Final Assault')) firstPush[c.id] = Math.round(g.time);
      for (const x of p.notes || []) if (/^Raiders sent to/.test(x.text)) raiders[c.id].add(x.time + x.text);
    }
  }
} catch (e) { error = String(e.stack || e); }
const civs = g.civs.map((c) => {
  const p = c.aiPlan || {}, a = p.adapt || {};
  return { id: c.id, team: c.team, personality: c.personality, style: a.style || null, alive: c.alive, raids: a.raids || 0, raidTargets: a.raidTargets || 0,
    sent: raiders[c.id].size, counters: a.counters || 0, pushes: a.pushes || 0, won: a.won || 0, lost: a.lost || 0, works: works[c.id].size, dug: p.works?.dug || 0,
    rushes: p.rushes || 0, repelled: p.rushRepelled || 0, watches: p.watches || 0, firstPush: firstPush[c.id], kills: c.kills || 0,
    bases: g.sites.filter((s) => s.owner === c.id && s.slots).length };
});
parentPort.postMessage({ map: job.id, seed: job.seed, error, length: Math.round(g.time), over: !!g.over, winnerTeam: g.winner ? g.civs[g.winner.civ]?.team : null, how: g.winner?.how || null, civs });
`;

function run(job) {
  return new Promise((resolve) => {
    const w = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    w.once('message', (m) => { resolve(m); w.terminate(); });
    w.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}
const results = flags.from ? JSON.parse(fs.readFileSync(String(flags.from), 'utf8')) : [];
const jobs = [];
if (!flags.from) for (const def of maps) for (const seed of seeds) jobs.push({ id: def.id, size: def.size, players: def.players, teamOf, seed, minutes, sim: SIM });
let next = 0;
const t0 = Date.now();
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    if (flags.out) fs.writeFileSync(String(flags.out), JSON.stringify(results));
    console.error(`${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${(r.length / 60).toFixed(1)} min${r.over ? ' won by team ' + r.winnerTeam : ' (cap)'}, styles ${r.civs.map((c) => c.style?.[0] + (c.alive ? '' : '+')).join('/')}, raids ${r.civs.map((c) => c.raids).join('/')}, works ${r.civs.map((c) => c.works).join('/')}, rushes ${r.civs.map((c) => c.rushes).join('/')}`}`);
  }
}));

const ok = results.filter((r) => !r.error);
const mean = (a) => (a.length ? a.reduce((s, x) => s + x, 0) / a.length : NaN);
const f1 = (x) => (Number.isFinite(x) ? x.toFixed(1) : '-');
const lines = [`AI style probe: ${ok.length} matches (${[...new Set(ok.map((r) => r.map))].join(', ')}), ${minutes}-min cap, sim ${SIM}${flags.from ? '' : `, ${Math.round((Date.now() - t0) / 1000)} s wall`}`, '',
  '| Style | AIs | Raid parties | Raid targets | Raiders sent (parties + operations) | Armed works | Trench strokes | Counter-attacks | Pushes | First push (min) | Rush alerts | Win share (wins / seats in decided matches) | Survived |',
  '|---|---|---|---|---|---|---|---|---|---|---|---|---|'];
for (const style of ['combined', 'raider', 'turtler']) {
  const cs = ok.flatMap((r) => r.civs.filter((c) => c.style === style).map((c) => ({ ...c, r })));
  if (!cs.length) continue;
  const decided = cs.filter((c) => c.r.over && c.r.winnerTeam != null);
  // a seat's share of a win: its team won, split by the team's size
  const share = decided.reduce((n, c) => n + (c.team === c.r.winnerTeam ? 1 / c.r.civs.filter((x) => x.team === c.team).length : 0), 0);
  const fair = decided.reduce((n, c) => n + 1 / c.r.civs.length, 0);
  lines.push(`| ${style} | ${cs.length} | ${f1(mean(cs.map((c) => c.raids)))} | ${f1(mean(cs.map((c) => c.raidTargets)))} | ${f1(mean(cs.map((c) => c.sent || 0)))} | ${f1(mean(cs.map((c) => c.works)))} | ${f1(mean(cs.map((c) => c.dug)))} | ${f1(mean(cs.map((c) => c.counters)))} | ${f1(mean(cs.map((c) => c.pushes)))} | ${f1(mean(cs.filter((c) => c.firstPush != null).map((c) => c.firstPush / 60)))} | ${f1(mean(cs.map((c) => c.rushes)))} | ${decided.length ? (share / fair).toFixed(2) + ' (' + share.toFixed(1) + ' / ' + fair.toFixed(1) + ')' : '-'} | ${cs.filter((c) => c.alive).length}/${cs.length} |`);
}
lines.push('', 'Win share: 1.00 is a fair share (the seat won as often as one seat in N would by chance).', '');
lines.push('| Map | Matches | Median length (min) | Mean | Over (decided) | Rush alerts per AI |', '|---|---|---|---|---|---|');
for (const m of [...new Set(ok.map((r) => r.map))]) {
  const rs = ok.filter((r) => r.map === m), len = rs.map((r) => r.length / 60).sort((a, b) => a - b);
  lines.push(`| ${m} | ${rs.length} | ${f1(len[Math.floor((len.length - 1) / 2)])} | ${f1(mean(len))} | ${rs.filter((r) => r.over).length}/${rs.length} | ${(mean(rs.flatMap((r) => r.civs.map((c) => c.rushes)))).toFixed(2)} |`);
}
console.log(lines.join('\n'));
