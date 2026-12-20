// AI behaviour probe (2026-12-19, feedback pass "fun and balanced, no weird behaviour"): AI-only matches on authored
// maps, run headless in worker threads, measuring what LOOKS broken when you watch the AI rather than who wins.
// Sampled once a second for every AI-owned unit (Blight creatures and base engineers excluded):
//  - churn: destination changes (a new goal over 3 tiles from the last) per unit-minute; pingpong: a new goal back within
//    3 tiles of the goal two changes ago (A -> B -> A) inside 90 s, B over 6 tiles from A;
//  - stuck: a unit with a destination that moved under .4 tiles in 15 s while out of combat (unit-seconds, episodes > 30 s);
//  - idleFire: hit in the last 2 s, no destination, no target, not garrisoned (a squad standing in the open being shot);
//  - passFire: on a plain 'move' order (does not shoot) while hit in the last 2 s with a hostile inside its weapon range;
//  - isolated: a ground combat unit over 8 tiles from any friendly unit and 12 from any own building, for over 60 s;
//  - aaAlone: an air-defence vehicle over 8 tiles from any other friendly ground unit or own building;
//  - engWander: a player engineer (not a base one) idle and over 14 tiles from any own building;
//  - air: aircraft lost per sortie type, one-way drones spent without damage, jets' dogfight seconds and kills;
//  - artillery: rounds fired with damage dealt vs. artillery seconds alive (damage per gun-minute);
//  - economy: the bank (materials + energy) per civ over time, the share of minutes after 6 over 3000 and over 6000;
//  - building mix at the end (field works per base), R49 unit upgrade levels bought, structures rebuilt.
// Usage: node tools/ai-behaviour-probe.mjs [maps=all|id,id] [seeds=1,2] [minutes=25] [--teams=0,1] [--out=file.json]
//   [--sim=dir] runs another copy of server/sim (a before snapshot) [--workers=N] [--blight=survival|versus]
//   [--humanlike=seat] that seat plans every ~8 s (a stand-in human) [--from=file.json] re-summarises a saved run
import fs from 'node:fs';
import os from 'node:os';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mapsArg = 'all', seedsArg = '1,2', minutesArg = '25'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const maps = mapsArg === 'all' ? MAP_CATALOG : MAP_CATALOG.filter((m) => mapsArg.split(',').includes(m.id));
const seeds = seedsArg.split(',').map(Number);
const minutes = Number(minutesArg);
const teamOf = flags.teams ? String(flags.teams).split(',').map(Number) : null;
const blight = flags.blight ? String(flags.blight) : null;
const poolSize = Math.max(1, Number(flags.workers) || Math.max(1, os.cpus().length - 1));

const RUN = `
const { parentPort, workerData: job } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = job.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(job.sim + 'actionGame.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import(job.sim + 'actionDefinitions.js');
const P = ['warlord', 'merchant', 'builder'];
const n = job.teamOf ? job.teamOf.length : job.players;
const slots = Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: P[(i + job.seed) % 3] }));
const opts = { id: 'beh-' + job.id + '-' + job.seed, seed: job.seed, map: job.id, slots,
  ...(job.teamOf ? { teamOf: job.teamOf, teamSize: Math.max(...job.teamOf.map((t) => job.teamOf.filter((x) => x === t).length)) } : {}),
  ...(job.blight ? { objective: 'horde', teamSize: job.blight === 'versus' ? Math.max(1, n / 2) : n, rules: { blightMode: job.blight, blightDifficulty: 'veteran' } } : {}) };
const g = new ActionGame(opts);
// --humanlike=seat: that seat stands in for a human player: the same AI, deciding every ~8 s instead of every ~2-3 s
const hl = job.humanlike != null ? { civ: g.civs[job.humanlike], last: null } : null;
const dist = (a, b) => Math.hypot(g.dx(b.x, a.x), a.z - b.z);
const aiCiv = (o) => { const c = g.civs[o]; return c && c.isAI && !c.horde; };
const M = { unitSec: 0, churn: 0, pingpong: 0, stuckSec: 0, stuckEp: 0, idleFire: 0, passFire: 0, isolatedSec: 0, isolatedEp: 0, aaSec: 0, aaAlone: 0,
  engSec: 0, engWander: 0, artSec: 0, artDamage: 0, artShots: 0, artWasted: 0, droneSpent: 0, droneHit: 0, jetSec: 0, jetChase: 0, jetKills: 0, airLost: {}, airBuilt: {},
  retreats: 0, cmds: {}, upgrades: 0, rebuilt: 0, lostBuildings: 0, by: {} };
// attribution: by unit type and by the AI role the unit had (operation troops, guard, wounded, picket, probe, scout, other)
const bump = (metric, k) => { const o = (M.by[metric] ??= {}); o[k] = (o[k] || 0) + 1; };
function roleOf(u) {
  const p = g.civs[u.owner].aiPlan; if (!p) return 'none';
  if (p.scoutId === u.id) return 'scout';
  if ((p.wounded || []).includes(u.id)) return 'wounded';
  if (p.guard && p.guard.until > g.time && p.guard.ids.includes(u.id)) return 'guard';
  if ((p.pickets || []).some((k) => k.unit === u.id)) return 'picket';
  if (p.probe?.ids?.includes(u.id)) return 'probe';
  if (p.hiveStrike?.ids?.includes(u.id)) return 'hive';
  if ((p.troops || []).includes(u.id)) return 'troops:' + (p.state || '');
  return 'free';
}
const per = new Map();   // unit id -> tracking
const hist = [];   // per civ per minute bank
const droneDamage = new Set(), seenUnits = new Set();
const record = g.recordEngagement.bind(g);
g.recordEngagement = (source, target, weapon, damage) => {
  if (source && aiCiv(source.owner)) {
    const su = g.units.get(source.id);
    const type = su?.type || per.get(source.id)?.type || source.type;
    if (type === 'oneway_drone') droneDamage.add(source.id);
    if (ACTION_UNITS[type]?.cat === 'artillery') M.artDamage += damage;
    if (type === 'jet_fighter' && target?.isUnit && target.hp <= 0) { M.jetKills++; bump('jetKill', target.type); }
  }
  // what brings the AI's aircraft down
  if (target?.isUnit && aiCiv(target.owner) && target.hp <= 0 && ACTION_UNITS[target.type]?.air) {
    const st = g.units.get(source?.id)?.type || g.buildings.get(source?.id)?.type || per.get(source?.id)?.type || source?.type || '?';
    const o = (M.by['airKiller:' + target.type] ??= {}); o[st] = (o[st] || 0) + 1;
  }
  return record(source, target, weapon, damage);
};
const command = g.command.bind(g);
g.command = (civId, cmd) => {
  const r = command(civId, cmd);
  if (!r?.error && aiCiv(civId)) { const ck = cmd.c === 'ability' ? 'ability:' + cmd.ability : cmd.c === 'airMission' ? 'air:' + cmd.mission : cmd.c; M.cmds[ck] = (M.cmds[ck] || 0) + 1; if (cmd.c === 'unitUpgrade') M.upgrades++; }
  return r;
};
// building lost / rebuilt: a structure type at a site slot that died, then the same slot built again
const lostSlots = new Map();
const builds = {};
let error = null;
const t0 = performance.now();
const ticks = job.minutes * 600;
const grid = new Map(), CELL = 6;
const key = (x, z) => Math.floor(x / CELL) * 4096 + Math.floor(z / CELL);
function nearestFriend(u, r, pred) {
  const cx = Math.floor(u.x / CELL), cz = Math.floor(u.z / CELL), k = Math.ceil(r / CELL);
  for (let i = -k; i <= k; i++) for (let j = -k; j <= k; j++) {
    const list = grid.get((cx + i) * 4096 + cz + j); if (!list) continue;
    for (const v of list) if (v !== u && pred(v) && dist(u, v) <= r) return true;
  }
  return false;
}
const ownB = new Map();   // owner -> buildings
function nearBuilding(u, r) { for (const b of ownB.get(u.owner) || []) if (dist(u, b) <= r) return true; return false; }
let prevBuildings = new Map();
try {
  for (let i = 1; i <= ticks && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (hl?.civ.aiPlan && hl.civ.aiPlan.next !== hl.last) { hl.civ.aiPlan.next += 5; hl.last = hl.civ.aiPlan.next; }
    if (i % 10) continue;
    const t = g.time;
    grid.clear(); ownB.clear();
    for (const u of g.units.values()) { if (u.inside || ACTION_UNITS[u.type]?.air) continue; const k = key(u.x, u.z); let l = grid.get(k); if (!l) grid.set(k, l = []); l.push(u); }
    const nowB = new Map();
    for (const b of g.buildings.values()) { if (!ownB.has(b.owner)) ownB.set(b.owner, []); ownB.get(b.owner).push(b); if (aiCiv(b.owner) && b.site != null && b.slot != null) nowB.set(b.site + ':' + b.slot + ':' + b.owner, b.type); }
    if (i % 100 === 0) {
      for (const [k, type] of prevBuildings) if (!nowB.has(k)) { lostSlots.set(k, type); M.lostBuildings++; }
      for (const [k, type] of nowB) if (!prevBuildings.has(k) && lostSlots.has(k)) { M.rebuilt++; lostSlots.delete(k); }
      prevBuildings = nowB;
    }
    for (const u of g.units.values()) {
      if (!aiCiv(u.owner) || u.auto) continue;
      const d = ACTION_UNITS[u.type]; if (!d) continue;
      let s = per.get(u.id);
      if (!s) { s = { goals: [], trail: [], iso: 0, still: 0, type: u.type, sorties: 0, lastRetreat: 0 }; per.set(u.id, s); if (d.air) M.airBuilt[u.type] = (M.airBuilt[u.type] || 0) + 1; }
      s.seen = t;
      M.unitSec++;
      if (u.retreatUntil && u.retreatUntil !== s.lastRetreat) { s.lastRetreat = u.retreatUntil; M.retreats++; }
      if (u.brokeAt && u.brokeAt !== s.lastBroke) { s.lastBroke = u.brokeAt; M.retreats++; }
      if (d.air) {
        if (u.type === 'jet_fighter') { M.jetSec++; if (u.dogfight) M.jetChase++; }
        continue;
      }
      // destination churn and ping-pong
      const goal = u.tacticalResume?.goal || u.goal;
      if (goal) {
        const last = s.goals[s.goals.length - 1];
        if (!last || Math.hypot(g.dx(goal.x, last.x), goal.z - last.z) > 3) {
          if (last) { M.churn++; bump('churnRole', roleOf(u)); }
          const prev = s.goals[s.goals.length - 2];
          if (prev && last && t - prev.t < 90 && Math.hypot(g.dx(goal.x, prev.x), goal.z - prev.z) < 3 && Math.hypot(g.dx(last.x, prev.x), last.z - prev.z) > 6) { M.pingpong++; s.pp = (s.pp || 0) + 1; bump('ppType', u.type); bump('ppRole', roleOf(u)); }
          s.goals.push({ x: goal.x, z: goal.z, t }); if (s.goals.length > 3) s.goals.shift();
        }
      }
      // stuck
      s.trail.push(u.x, u.z); if (s.trail.length > 32) s.trail.splice(0, 2);
      if (u.goal && s.trail.length >= 32 && t - (u.lastCombat ?? -99) > 5 && !u.setupUntil && !u.braced && !u.waitingCrossing) {
        const moved = Math.hypot(g.dx(u.x, s.trail[0]), u.z - s.trail[1]);
        if (moved < .4) { M.stuckSec++; bump('stuckType', u.type); s.still++; if (s.still === 30) { M.stuckEp++; bump('stuckRole', roleOf(u)); } } else s.still = 0;
      } else s.still = 0;
      const hit = t - (u.hitAt ?? -99) < 2;
      if (hit && !u.goal && !u.target && !u.inside && d.weapon) { M.idleFire++; bump('idleFireType', u.type); }
      if (hit && u.goal && u.mode === 'move' && d.weapon && nearestFriend(u, d.range, (v) => g.hostile(u.owner, v.owner))) { M.passFire++; bump('passFireType', u.type); bump('passFireRole', roleOf(u)); }
      if (d.cat === 'artillery') M.artSec++;
      const pl = g.civs[u.owner].aiPlan;
      if (d.cat !== 'support' && d.weapon && u.type !== 'scout_buggy' && pl?.scoutId !== u.id && !(pl?.pickets || []).some((k) => k.unit === u.id)) {
        const alone = !nearestFriend(u, 8, (v) => g.allied(u.owner, v.owner) && !v.auto) && !nearBuilding(u, 12);
        if (alone) { s.iso++; if (s.iso > 60) { M.isolatedSec++; bump('isoType', u.type); } if (s.iso === 61) { M.isolatedEp++; bump('isoRole', roleOf(u)); } } else s.iso = 0;
      }
      if (u.type === 'air_defense') { M.aaSec++; if (!nearestFriend(u, 8, (v) => v.owner === u.owner) && !nearBuilding(u, 8)) { M.aaAlone++; bump('aaAloneRole', roleOf(u)); } }
      if (u.type === 'engineer') { M.engSec++; if (!u.goal && !u.job && !nearBuilding(u, 14)) M.engWander++; }
    }
    // gone units
    if (i % 100 === 0) for (const [id, s] of per) if (!g.units.has(id) && !s.dead) {
      s.dead = true;
      if (ACTION_UNITS[s.type]?.air) M.airLost[s.type] = (M.airLost[s.type] || 0) + 1;
      if (s.type === 'oneway_drone') { M.droneSpent++; if (droneDamage.has(id)) M.droneHit++; }
    }
    if (i % 600 === 0) hist.push({ t: Math.round(t / 60), civs: g.civs.filter((c) => c.isAI && !c.horde).map((c) => ({ id: c.id, alive: c.alive, bank: Math.round(c.res.materials + c.res.energy), m: Math.round(c.res.materials), e: Math.round(c.res.energy),
      units: [...g.units.values()].filter((u) => u.owner === c.id).length, level: c.aiPlan?.adapt?.level })) });
  }
} catch (e) { error = String(e.stack || e); }
const mix = {};
for (const c of g.civs) if (c.isAI && !c.horde) {
  const m = {}; let sites = 0;
  for (const b of g.buildings.values()) if (b.owner === c.id && b.done !== false) m[b.type] = (m[b.type] || 0) + 1;
  for (const s of g.sites) if (s.owner === c.id && s.slots) sites++;
  let ug = 0; for (const b of g.buildings.values()) if (b.owner === c.id && b.ug) for (const v of Object.values(b.ug)) ug += Array.isArray(v) ? v.reduce((a, x) => a + (x | 0), 0) : v | 0;
  mix[c.id] = { m, sites, ug, alive: c.alive };
}
const seats = g.civs.filter((c) => !c.horde && !c.isRebel).map((c) => ({ id: c.id, team: c.team, alive: c.alive, units: [...g.units.values()].filter((u) => u.owner === c.id).length,
  sites: g.sites.filter((s) => s.owner === c.id && s.slots).length, kills: c.kills || 0, casualties: c.casualties || 0 }));
parentPort.postMessage({ map: job.id, seed: job.seed, players: n, error, seats, humanlike: job.humanlike ?? null, length: Math.round(g.time), over: !!g.over, winner: g.winner?.civ ?? null, wall: Math.round((performance.now() - t0) / 1000), M, hist, mix });
`;

function run(job) {
  return new Promise((resolve) => {
    const worker = new Worker(RUN, { eval: true, type: 'module', workerData: job, resourceLimits: { maxOldGenerationSizeMb: 2048 } });
    worker.once('message', (m) => { resolve(m); worker.terminate(); });
    worker.once('error', (e) => resolve({ map: job.id, seed: job.seed, error: String(e.stack || e) }));
  });
}

const jobs = [];
for (const def of maps) for (const seed of seeds) jobs.push({ id: def.id, size: def.size, players: teamOf ? teamOf.length : def.players, teamOf, seed, minutes, sim: SIM, blight,
  humanlike: flags.humanlike != null ? Number(flags.humanlike) : null });
// --from=file.json: summarise a saved run again (no simulation)
const results = flags.from ? JSON.parse(fs.readFileSync(String(flags.from), 'utf8')) : [];
let next = flags.from ? jobs.length : 0;
await Promise.all(Array.from({ length: Math.min(poolSize, jobs.length) }, async () => {
  while (next < jobs.length) {
    const r = await run(jobs[next++]);
    results.push(r);
    console.error(`${r.map} seed ${r.seed}: ${r.error ? 'ERROR ' + r.error.split('\n').slice(0, 3).join(' | ') : `${Math.round(r.length / 60)} min, ${r.wall}s wall`}`);
  }
}));

const ok = results.filter((r) => !r.error);
const sum = {};
for (const r of ok) for (const [k, v] of Object.entries(r.M)) {
  if (v == null || typeof v === 'number') sum[k] = (sum[k] || 0) + (Number.isFinite(v) ? v : 0);   // a NaN saved as null counts as 0
  else if (k === 'by') { const o = (sum.by ??= {}); for (const [m, t] of Object.entries(v)) { const q = (o[m] ??= {}); for (const [kk, vv] of Object.entries(t)) q[kk] = (q[kk] || 0) + vv; } }
  else { const o = (sum[k] ??= {}); for (const [kk, vv] of Object.entries(v)) o[kk] = (o[kk] || 0) + vv; }
}
const um = (sum.unitSec || 1) / 60;
const pct = (a, b) => (b ? (100 * a / b).toFixed(1) + '%' : '-');
const lines = [];
lines.push(`Matches ${ok.length}/${results.length}, unit-minutes ${Math.round(um)}`);
lines.push('| Metric | Value |');
lines.push('|---|---|');
lines.push(`| Goal changes per unit-minute | ${(sum.churn / um).toFixed(3)} |`);
lines.push(`| Ping-pong reversals per 100 unit-min | ${(100 * sum.pingpong / um).toFixed(2)} |`);
lines.push(`| Stuck (with order, no motion 15 s+) share of unit time | ${pct(sum.stuckSec, sum.unitSec)} (episodes >30 s: ${sum.stuckEp}, per 100 unit-min ${(100 * sum.stuckEp / um).toFixed(2)}) |`);
lines.push(`| Idle under fire share | ${pct(sum.idleFire, sum.unitSec)} |`);
lines.push(`| Moving past enemies under fire share | ${pct(sum.passFire, sum.unitSec)} |`);
lines.push(`| Isolated >60 s share | ${pct(sum.isolatedSec, sum.unitSec)} (episodes ${sum.isolatedEp}, per 100 unit-min ${(100 * sum.isolatedEp / um).toFixed(2)}) |`);
lines.push(`| AA alone share of AA time | ${pct(sum.aaAlone, sum.aaSec)} |`);
lines.push(`| Engineers idle far from base share | ${pct(sum.engWander, sum.engSec)} |`);
lines.push(`| Artillery damage per gun-minute | ${(sum.artDamage / Math.max(1, sum.artSec / 60)).toFixed(1)} |`);
lines.push(`| One-way drones spent / with damage | ${sum.droneSpent} / ${sum.droneHit} |`);
lines.push(`| Jet fighter chasing share / kills per jet-hour | ${pct(sum.jetChase, sum.jetSec)} / ${(sum.jetKills / Math.max(1e-9, sum.jetSec / 3600)).toFixed(1)} |`);
lines.push(`| Aircraft built / lost | ${Object.entries(sum.airBuilt || {}).map(([k, v]) => `${k} ${v}/${sum.airLost?.[k] || 0}`).join(', ')} |`);
lines.push(`| Retreat/break episodes per 100 unit-min | ${(100 * sum.retreats / um).toFixed(2)} |`);
lines.push(`| Structures lost / slots rebuilt | ${sum.lostBuildings} / ${sum.rebuilt} |`);
lines.push(`| R49 unit upgrades bought per AI | ${(sum.upgrades / Math.max(1, ok.reduce((a, r) => a + Object.keys(r.mix).length, 0))).toFixed(1)} |`);
// bank
let over3 = 0, over6 = 0, nb = 0, peak = 0; const banks = [];
for (const r of ok) for (const h of r.hist) if (h.t >= 6) for (const c of h.civs) if (c.alive) { nb++; banks.push(c.bank); if (c.bank > 3000) over3++; if (c.bank > 6000) over6++; peak = Math.max(peak, c.bank); }
banks.sort((a, b) => a - b);
lines.push(`| Bank after min 6: median / p90 / peak | ${banks[Math.floor(banks.length / 2)] ?? '-'} / ${banks[Math.floor(banks.length * .9)] ?? '-'} / ${peak} |`);
lines.push(`| Bank > 3000 / > 6000 share of civ-minutes | ${pct(over3, nb)} / ${pct(over6, nb)} |`);
// building mix
const mixSum = {}; let civsN = 0, sitesN = 0;
for (const r of ok) for (const c of Object.values(r.mix)) { if (!c.alive) continue; civsN++; sitesN += c.sites; for (const [k, v] of Object.entries(c.m)) mixSum[k] = (mixSum[k] || 0) + v; }
lines.push(`| Buildings per living AI at the end (per base) | ${Object.entries(mixSum).sort((a, b) => b[1] - a[1]).map(([k, v]) => `${k} ${(v / Math.max(1, civsN)).toFixed(1)} (${(v / Math.max(1, sitesN)).toFixed(1)})`).join(', ')} |`);
lines.push(`| AI commands | ${Object.entries(sum.cmds || {}).sort((a, b) => b[1] - a[1]).map(([k, v]) => `${k} ${v}`).join(', ')} |`);
if (flags.humanlike != null) {
  // the stand-in human's results: wins, losses, unfinished, its share of the army and bases at the end
  let win = 0, loss = 0, open = 0, armyShare = 0, siteShare = 0, len = 0;
  for (const r of ok) {
    const me = r.seats.find((c) => c.id === r.humanlike), team = me.team;
    if (r.over) { if (r.seats.find((c) => c.id === r.winner)?.team === team) win++; else loss++; } else open++;
    const tot = (k) => r.seats.reduce((n, c) => n + c[k], 0) || 1;
    armyShare += me.units / tot('units'); siteShare += me.sites / tot('sites'); len += r.length / 60;
  }
  lines.push(`| Stand-in human (seat ${flags.humanlike}, plans every ~8 s) | won ${win}, lost ${loss}, undecided ${open}; mean share of units at the end ${(100 * armyShare / ok.length).toFixed(0)}%, of bases ${(100 * siteShare / ok.length).toFixed(0)}%, mean length ${(len / ok.length).toFixed(1)} min |`);
}
lines.push('');
for (const [m, t] of Object.entries(sum.by || {})) lines.push(`${m}: ${Object.entries(t).sort((a, b) => b[1] - a[1]).slice(0, 10).map(([k, v]) => `${k} ${v}`).join(', ')}`);
console.log(lines.join('\n'));
if (flags.out) fs.writeFileSync(String(flags.out), JSON.stringify(results));
