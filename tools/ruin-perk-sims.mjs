// Ruin perk balance sims (fb/ruinperks, 2026-12-22): AI-only matches (Adaptive AIs, the regular difficulty, rotating
// personalities as tools/action-balance.mjs) that record, per side, how long it held each ruin kind with an operational
// headquarters (its own starting base excluded: every start is an industrial ruin), and how the match went for it.
// The check: no single perk should dominate the win rates.
// Usage: node tools/ruin-perk-sims.mjs [maps=id,id] [seeds=1,2,3] [minutes=40] [--workers=N] [--sim=path/to/server/sim/] [--out=file.json]
//   --sim runs another copy of the simulation (the "before" baseline: a checkout of the commit before the change).
// A side counts as a holder of a kind when it held one for at least HOLD minutes. Its result: 1 for a win (the match's
// winning team), or, in a match still running at the limit, 1 for the side leading on standing (bases x 600 + army
// value + 60 x income/min, alive), 0 otherwise. Per kind: holders, their win rate, their mean standing share, and the
// same for sides that never held that kind, so a kind whose holders win far above the rest stands out.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { Worker } from 'node:worker_threads';
import { pathToFileURL } from 'node:url';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const DEFAULT_MAPS = 'twin_rivers,saltmarsh_estuary,highland_fork,crossroads,quarry_highlands,serpentine,fjordmark,king_of_the_hill,three_crowns,ring_of_fire';
const [mapsArg = DEFAULT_MAPS, seedsArg = '1,2,3,4,5,6', minutesArg = '40'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.split(',').map(Number), minutes = Number(minutesArg);
const SIM = flags.sim ? pathToFileURL(path.resolve(String(flags.sim)) + path.sep).href : new URL('../server/sim/', import.meta.url).href;
const poolSize = Math.max(1, Number(flags.workers) || Math.max(1, os.cpus().length - 1));
const KINDS = ['town', 'industrial', 'metro', 'military', 'coastal', 'research'];
const HOLD = 5;   // minutes held to count as a holder

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(job.sim + 'actionDefinitions.js');
const P = ['warlord', 'merchant', 'builder'];
const slots = Array.from({ length: job.players }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const g = new ActionGame({ id: 'perk-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots });
const held = g.civs.map(() => ({}));
// air answers: who downs the helicopters (killer type), and the MANPADS levels the AIs bought
const air = { heliBuilt: 0, heliKills: {}, heliDamage: {}, manpads: 0, seen: new Set() };
const record = g.recordEngagement.bind(g);
g.recordEngagement = (source, target, weapon, damage) => {
  if (target?.isUnit && target.type === 'helicopter') {
    const k = g.units.get(source?.id)?.type || 'other';
    air.heliDamage[k] = (air.heliDamage[k] || 0) + damage;
  }
  if (target?.isUnit && target.type === 'helicopter' && target.hp <= 0) {
    const k = g.units.get(source?.id)?.type || 'other';
    air.heliKills[k] = (air.heliKills[k] || 0) + 1;
  }
  return record(source, target, weapon, damage);
};
const value = (t) => { const c = ACTION_UNITS[t]?.cost || {}; return (c.materials || 0) + (c.energy || 0); };
let error = null;
const ticks = job.minutes * 600;
try {
  for (let i = 1; i <= ticks && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 50 === 0) for (const u of g.units.values()) if (u.type === 'helicopter' && !air.seen.has(u.id)) { air.seen.add(u.id); air.heliBuilt++; }
    if (i % 300 === 0) for (const s of g.sites) {
      if (!s.slots || s.owner < 0 || s.start === s.owner) continue;
      const hq = s.hq && g.buildings.get(s.hq);
      if (hq?.done) held[s.owner][s.kind] = (held[s.owner][s.kind] || 0) + .5;
    }
  }
} catch (e) { error = String(e.stack || e); }
for (const b of g.buildings.values()) { const v = b.ug?.rifle_squad; if (Array.isArray(v)) air.manpads += v[3] | 0; }
const army = g.civs.map(() => 0);
for (const u of g.units.values()) if (army[u.owner] != null) army[u.owner] += value(u.type);
const standing = g.civs.map((c, i) => !c.alive ? 0 : g.sites.filter((s) => s.slots && s.owner === i && s.hq && g.buildings.get(s.hq)?.done).length * 600 + army[i] + 60 * (c.rates?.materials || 0));
parentPort.postMessage({ map: job.id, seed: job.seed, error, length: Math.round(g.time), over: !!g.over,
  winnerTeam: g.winner ? g.civs[g.winner.civ]?.team : null, teams: g.civs.map((c) => c.team), alive: g.civs.map((c) => c.alive), held, standing, air: { heliBuilt: air.heliBuilt, heliKills: air.heliKills, heliDamage: air.heliDamage, manpads: air.manpads } });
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
const results = [];
let next = 0;
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    if (flags.out) fs.writeFileSync(flags.out, JSON.stringify(results));
    console.error(`${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n')[0] : `${Math.round(r.length / 60)} min${r.over ? ' (over: team ' + r.winnerTeam + ')' : ''}, held ${JSON.stringify(r.held)}`}`);
  }
}));

// per side: did it win, and its share of the match's standing
const sides = [];
for (const r of results) {
  if (r.error) continue;
  const total = r.standing.reduce((a, b) => a + b, 0) || 1;
  const lead = r.standing.indexOf(Math.max(...r.standing));
  r.held.forEach((h, i) => {
    const win = r.over ? (r.winnerTeam === r.teams[i] ? 1 : 0) : (r.teams[i] === r.teams[lead] ? 1 : 0);
    sides.push({ h, win, share: r.standing[i] / total * r.teams.length, players: r.teams.length });
  });
}
const pct = (x) => (Number.isFinite(x) ? Math.round(x * 100) + '%' : '-');
const mean = (a) => (a.length ? a.reduce((s, x) => s + x, 0) / a.length : NaN);
const lines = [];
const ok = results.filter((r) => !r.error);
lines.push(`Matches: ${ok.length} (${ok.filter((r) => r.over).length} decided), sides: ${sides.length}, base win rate ${pct(mean(sides.map((s) => s.win)))}`);
lines.push('');
lines.push(`| Ruin kind | Sides holding it ${HOLD}+ min | Mean minutes held | Holders' win rate | Others' win rate | Holders' standing (1 = par) | Others' standing |`);
lines.push('|---|---|---|---|---|---|---|');
for (const k of KINDS) {
  const yes = sides.filter((s) => (s.h[k] || 0) >= HOLD), no = sides.filter((s) => (s.h[k] || 0) < HOLD);
  lines.push(`| ${k} | ${yes.length} | ${yes.length ? mean(yes.map((s) => s.h[k])).toFixed(1) : '-'} | ${pct(mean(yes.map((s) => s.win)))} | ${pct(mean(no.map((s) => s.win)))} | ${mean(yes.map((s) => s.share)).toFixed(2)} | ${mean(no.map((s) => s.share)).toFixed(2)} |`);
}
const any = sides.filter((s) => KINDS.some((k) => (s.h[k] || 0) >= HOLD));
lines.push(`| any captured city | ${any.length} | - | ${pct(mean(any.map((s) => s.win)))} | ${pct(mean(sides.filter((s) => !any.includes(s)).map((s) => s.win)))} | - | - |`);
{
  let built = 0, manpads = 0; const kills = {}, dmg = {};
  for (const r of ok) { if (!r.air) continue; built += r.air.heliBuilt; manpads += r.air.manpads; for (const [k, v] of Object.entries(r.air.heliKills)) kills[k] = (kills[k] || 0) + v; for (const [k, v] of Object.entries(r.air.heliDamage || {})) dmg[k] = (dmg[k] || 0) + v; }
  const total = Object.values(kills).reduce((a, b) => a + b, 0) || 1, dtotal = Object.values(dmg).reduce((a, b) => a + b, 0) || 1;
  lines.push('');
  lines.push(`Helicopters built: ${built}; shot down: ${Object.values(kills).reduce((a, b) => a + b, 0)}; rifle squad line-4 levels bought (MANPADS after the change): ${manpads}`);
  lines.push('');
  lines.push('| Helicopters hit by | Kills (last hit) | Kill share | Damage share |');
  lines.push('|---|---|---|---|');
  for (const k of [...new Set([...Object.keys(kills), ...Object.keys(dmg)])].sort((a, b) => (dmg[b] || 0) - (dmg[a] || 0))) lines.push(`| ${k} | ${kills[k] || 0} | ${pct((kills[k] || 0) / total)} | ${pct((dmg[k] || 0) / dtotal)} |`);
}
console.log(lines.join('\n'));
if (flags.out) fs.writeFileSync(flags.out, JSON.stringify(results));
