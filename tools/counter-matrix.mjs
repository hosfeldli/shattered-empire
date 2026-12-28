// Cost-equal counter matrix (counters pass, 2026-12-20): every pair of the main units fights on open ground at equal value
// (materials + 2 x energy), with no AI, no economy and no structures, both sides attack-moving at each other, over many
// seeds (sides swap on odd seeds so neither start position is favoured). The duel itself is tools/combat-sim.mjs's.
// Usage: node tools/counter-matrix.mjs [seeds=6] [--budget=1500] [--seconds=180] [--units=a,b,...] [--jobs=6] [--out=file.json]
//   [--module=server/sim/counterTable.js] (aicomp: rewrites the AI's counter table from this run; all of MATRIX_UNITS only)
// A row's cell is the row unit's score against the column unit at equal value: wins + half the draws, over the seeds,
// and in brackets the row unit's mean value kept (share of its starting value still alive and healthy).
// Mortars, SP guns, missile batteries and field guns hold their ground against anything that is not one of them (the
// indirect ones from .75 of their reach): the job they are bought for. A duel that reaches the time limit is decided on value kept (a lead of 15 points or more), else a draw.
import fs from 'node:fs';
import os from 'node:os';
import { fork } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const args = process.argv.slice(2);
const flags = Object.fromEntries(args.filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const seeds = Number(args.find((a) => !a.startsWith('--')) || 6);
const budget = Number(flags.budget || 1500), seconds = Number(flags.seconds || 180);
export const MATRIX_UNITS = ['rifle_squad', 'anti_armor', 'mortar_team', 'special_forces', 'militia', 'technical', 'scout_buggy',
  'armored_car', 'exo_infantry', 'mech_infantry', 'tank', 'autonomous_tank', 'field_gun', 'sp_artillery', 'air_defense',
  'missile_battery', 'helicopter', 'fighter', 'jet_fighter', 'bomber', 'oneway_drone'];
const units = flags.units ? String(flags.units).split(',') : MATRIX_UNITS;
const SHORT = { rifle_squad: 'rifle', anti_armor: 'AT', mortar_team: 'mortar', special_forces: 'SF', militia: 'militia', technical: 'tech',
  scout_buggy: 'buggy', armored_car: 'a.car', exo_infantry: 'IFV', mech_infantry: 'carrier', tank: 'MBT', autonomous_tank: 'auto',
  field_gun: 'fgun', sp_artillery: 'SPG', air_defense: 'AA', missile_battery: 'HIMARS', helicopter: 'heli', fighter: 'hog',
  jet_fighter: 'jet', bomber: 'bomber', oneway_drone: 'drone' };

async function worker(jobs) {
  globalThis.SE_MAP_SIZE = 64; globalThis.SE_WRAP = false;
  const { ActionGame } = await import('../server/sim/actionGame.js');
  const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
  const { tileAt } = await import('../server/sim/actionNavigation.js');
  const value = (t) => { const c = ACTION_UNITS[t].cost; return ((c.materials || 0) + 2 * (c.energy || 0)) / (ACTION_UNITS[t].batch || 1) * (ACTION_UNITS[t].batch || 1); };
  // indirect fire and the field gun are bought to hold ground and shell what comes at them: against anything else they
  // hold their position (no attack-move), and an indirect-fire side starts at .75 of its reach instead of 5
  const HOLDS = new Set(['mortar_team', 'sp_artillery', 'missile_battery', 'field_gun']);
  const INDIRECT = new Set(['mortar_team', 'sp_artillery', 'missile_battery']);
  const standable = (g, def, x, z) => tileAt(x, z) >= 0 && (def.air || g.nav.canStand(x, z, def));
  function place(g, civ, type, n, cx, cz, dirx, dirz, hq) {
    const def = ACTION_UNITS[type], out = [], side = { x: -dirz, z: dirx };
    for (let i = 0; i < n; i++) {
      const u = g.spawn(g.civs[civ], type, hq, 1.2);
      if (!u) continue;
      const row = Math.floor(i / 4), col = (i % 4) - 1.5;
      for (let k = 0; k < 12; k++) {
        const x = cx + side.x * col * .45 - dirx * (row * .45 + k * .07), z = cz + side.z * col * .45 - dirz * (row * .45 + k * .07);
        if (standable(g, def, x, z)) { u.x = x; u.z = z; break; }
      }
      u.tile = tileAt(u.x, u.z); u.goal = null; u.path = []; u.yaw = Math.atan2(dirx, dirz);
      out.push(u);
    }
    return out;
  }
  function duel(a, b, seed) {
    const holdA = HOLDS.has(a) && !HOLDS.has(b), holdB = HOLDS.has(b) && !HOLDS.has(a), holder = holdA ? a : holdB ? b : null;
    const GAP = holder && INDIRECT.has(holder) ? Math.max(5, ACTION_UNITS[holder].range * .75) : 5, H = GAP / 2;
    const g = new ActionGame({ id: `cm-${a}-${b}-${seed}`, seed: 100 + seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
    for (const c of g.civs) { c.res.materials = 1e6; c.res.energy = 1e6; }
    const hqs = [0, 1].map((o) => [...g.buildings.values()].find((x) => x.owner === o && x.type === 'town'));
    for (const x of [...g.buildings.values()]) g.removeBuilding?.(x);
    const mx = (hqs[0].x + hqs[1].x) / 2, mz = (hqs[0].z + hqs[1].z) / 2;
    let dx = hqs[1].x - hqs[0].x, dz = hqs[1].z - hqs[0].z; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
    let cx = mx, cz = mz;
    for (let k = 0; k < 40; k++) {
      const t = (k % 2 ? 1 : -1) * Math.ceil(k / 2) * .5, x = mx + dx * t, z = mz + dz * t;
      if (standable(g, ACTION_UNITS.tank, x - dx * H, z - dz * H) && standable(g, ACTION_UNITS.tank, x + dx * H, z + dz * H)) { cx = x; cz = z; break; }
    }
    // equal value, the cheaper side rounding to the nearest whole unit; the drone is a flight of five (cost per flight)
    const per = (t) => value(t) / (ACTION_UNITS[t].batch || 1);
    const nA = Math.max(1, Math.round(budget / per(a))), nB = Math.max(1, Math.round(budget / per(b)));
    const A = place(g, 0, a, nA, cx - dx * H, cz - dz * H, dx, dz, hqs[0]);
    const B = place(g, 1, b, nB, cx + dx * H, cz + dz * H, -dx, -dz, hqs[1]);
    const hp = (list) => list.reduce((s, u) => s + (g.units.has(u.id) ? Math.max(0, u.hp) / u.maxHp : 0), 0) / list.length;
    const centre = (list) => { const live = list.filter((u) => g.units.has(u.id)); const n = live.length || 1; return { x: live.reduce((s, u) => s + u.x, 0) / n, z: live.reduce((s, u) => s + u.z, 0) / n }; };
    const order = () => {
      const ca = centre(A), cb = centre(B);
      const la = A.filter((u) => g.units.has(u.id) && !u.goal).map((u) => u.id), lb = B.filter((u) => g.units.has(u.id) && !u.goal).map((u) => u.id);
      if (la.length && !holdA) g.command(0, { c: 'move', units: la, point: cb, attackMove: true });
      if (lb.length && !holdB) g.command(1, { c: 'move', units: lb, point: ca, attackMove: true });
    };
    let end = 'time', t = 0;
    for (let i = 1; i <= seconds * 10; i++) {
      if (i % 30 === 1) order();
      // aircraft never run dry or out of rounds in a duel (no airfield to return to): the matchup, not the sortie length, is measured (this flatters aircraft a little)
      if (i % 10 === 0) for (const u of g.units.values()) if (ACTION_UNITS[u.type].fuel) { u.fuel = ACTION_UNITS[u.type].fuel; u.airRuns = 0; u.aam = 0; }
      g.tick();
      g.outbox.length = 0;
      if (g.events.length > 4000) g.events.length = 0;
      const la = A.some((u) => g.units.has(u.id)), lb = B.some((u) => g.units.has(u.id));
      t = g.time;
      if (!la || !lb) { end = !la && !lb ? 'both' : !la ? 'B' : 'A'; break; }
    }
    const kA = Math.round(hp(A) * 100), kB = Math.round(hp(B) * 100);
    if (end === 'time') end = kA - kB >= 15 ? 'A' : kB - kA >= 15 ? 'B' : 'draw';
    return { a, b, seed, nA, nB, winner: end, time: Math.round(t), keptA: kA, keptB: kB };
  }
  const out = [];
  for (const [a, b, s] of jobs) {
    // odd seeds swap the start positions (b on side 0)
    try {
      const r = s % 2 ? duel(b, a, s) : duel(a, b, s);
      if (s % 2) out.push({ a, b, seed: s, winner: r.winner === 'A' ? 'B' : r.winner === 'B' ? 'A' : r.winner, keptA: r.keptB, keptB: r.keptA, nA: r.nB, nB: r.nA, time: r.time });
      else out.push(r);
    } catch (e) { out.push({ a, b, seed: s, error: String(e.stack || e).split('\n').slice(0, 2).join(' | ') }); }
  }
  return out;
}

if (process.env.CM_WORKER) {
  process.on('message', async (jobs) => { process.send(await worker(jobs)); process.exit(0); });
} else {
  const pairs = [];
  for (let i = 0; i < units.length; i++) for (let j = i + (flags.mirror ? 0 : 1); j < units.length; j++) for (let s = 1; s <= seeds; s++) pairs.push([units[i], units[j], s]);
  if (flags.mirror) for (const u of units) for (let s = 1; s <= seeds; s++) if (!pairs.some(([a, b, k]) => a === u && b === u && k === s)) pairs.push([u, u, s]);
  const nJobs = Math.min(Number(flags.jobs || Math.max(1, os.cpus().length)), pairs.length);
  const shards = Array.from({ length: nJobs }, (_, k) => pairs.filter((_, i) => i % nJobs === k));
  const t0 = Date.now();
  const results = (await Promise.all(shards.map((jobs) => new Promise((res, rej) => {
    // aabal: the workers get the same arguments (--budget and --seconds were ignored by them: every run used 1500 and 180)
    const p = fork(fileURLToPath(import.meta.url), args, { env: { ...process.env, CM_WORKER: '1' } });
    p.on('message', res); p.on('error', rej); p.send(jobs);
  })))).flat();
  const errs = results.filter((r) => r.error);
  if (errs.length) console.error('errors:', errs.length, errs[0]);
  const cell = {};
  for (const r of results.filter((x) => !x.error)) {
    for (const [me, foe, w, kept] of [[r.a, r.b, r.winner === 'A' ? 1 : r.winner === 'B' ? 0 : .5, r.keptA], [r.b, r.a, r.winner === 'B' ? 1 : r.winner === 'A' ? 0 : .5, r.keptB]]) {
      if (me === foe && w !== .5) { /* a mirror counts once per side */ }
      const c = cell[me + '|' + foe] ||= { score: 0, n: 0, kept: 0 };
      c.score += w; c.n++; c.kept += kept;
    }
  }
  const head = '| vs → | ' + units.map((u) => SHORT[u] || u).join(' | ') + ' |';
  const lines = [head, '|' + '---|'.repeat(units.length + 1)];
  for (const a of units) lines.push(`| **${SHORT[a] || a}** | ` + units.map((b) => {
    const c = cell[a + '|' + b];
    return a === b && !c ? '—' : c ? `${Math.round(c.score / c.n * 100)} (${Math.round(c.kept / c.n)})` : '';
  }).join(' | ') + ' |');
  console.log(`Cost-equal counter matrix: row unit's win % against the column unit (row unit's mean value kept %), ${seeds} seeds, budget ${budget}, ${seconds} s, ${((Date.now() - t0) / 1000).toFixed(0)} s wall\n`);
  console.log(lines.join('\n'));
  if (flags.out) fs.writeFileSync(flags.out, JSON.stringify({ units, seeds, budget, seconds, results }, null, 0));
  // aicomp (2026-12-21): the AI's counter table (server/sim/counterTable.js, read by actionAIComposition.js) is this
  // matrix; --module rewrites its rows in place (a full run of MATRIX_UNITS only)
  if (flags.module && units.join() === MATRIX_UNITS.join()) {
    const file = String(flags.module), src = fs.readFileSync(file, 'utf8');
    const rows = units.map((a) => '  [' + units.map((b) => {
      const c = cell[a + '|' + b];
      return String(a === b || !c ? 50 : Math.round(c.score / c.n * 100)).padStart(3);
    }).join(',') + '],   // ' + a).join('\n');
    fs.writeFileSync(file, src.replace(/export const COUNTER_SEEDS = \d+;/, `export const COUNTER_SEEDS = ${seeds};`)
      .replace(/export const COUNTER_WIN = \[[\s\S]*?\n\];/, () => `export const COUNTER_WIN = [\n${rows}\n];`));
    console.log('wrote', file);
  }
}
