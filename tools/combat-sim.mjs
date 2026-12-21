// Combat duel harness (combat agent, 2026-12-12): equal-value unit-vs-unit fights on a headless action game, with no
// AI and no economy, to check the counter web, time to kill and the micro behaviour (postures, bounces, deaths).
// Usage: node tools/combat-sim.mjs [seeds=3] [--budget=1000] [--seconds=150] [--only=a_vs_b,...] [--out=file.json]
// Each side gets about `budget` worth of units (materials + 2 x energy), placed --gap (default 5: first contact at range) apart on open ground near the map's
// middle, both attack-moving at each other. "hold" leaves side A in place (a gun line receiving an attack). "flank" splits side A in two groups 75° either side of B's front.
import fs from 'node:fs';
globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const { POSTURE_NAMES } = await import('../server/sim/behaviour.js');
const { armourResult } = await import('../server/sim/vehicleBehaviour.js');

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const seeds = Number(process.argv.slice(2).find((a) => !a.startsWith('--')) || 3);
const budget = Number(flags.budget || 1000), seconds = Number(flags.seconds || 150);
const GAP = Number(flags.gap || 5), H = GAP / 2;   // 2026-12-12: was a fixed 3.2 (inside every direct-fire range, so range never mattered)
const value = (t) => { const c = ACTION_UNITS[t].cost; return (c.materials || 0) + 2 * (c.energy || 0); };

// [A, B, layout, expectation]
const MATCHUPS = [
  ['rifle_squad', 'rifle_squad', 'front', 'even'], ['rifle_squad', 'militia', 'front', 'A'],
  ['anti_armor', 'tank', 'front', 'A'], ['anti_armor', 'tank', 'flank', 'A+'], ['rifle_squad', 'tank', 'front', 'B'],
  ['tank', 'rifle_squad', 'front', 'A'], ['tank', 'tank', 'front', 'even'], ['tank', 'tank', 'flank', 'A+'],
  ['exo_infantry', 'mech_infantry', 'front', 'A'], ['exo_infantry', 'tank', 'front', 'B?'], ['field_gun', 'tank', 'front', 'A?'], ['field_gun', 'tank', 'hold', 'A'],
  ['armored_car', 'rifle_squad', 'front', 'A'], ['anti_armor', 'armored_car', 'front', 'A'], ['mortar_team', 'rifle_squad', 'front', 'B?'], ['mortar_team', 'rifle_squad', 'hold', '?'],
  ['special_forces', 'rifle_squad', 'front', 'A'], ['autonomous_tank', 'tank', 'front', 'even'], ['mech_infantry', 'rifle_squad', 'front', 'A'],
  ['field_gun', 'autonomous_tank', 'hold', 'A'], ['rifle_squad', 'anti_armor', 'front', 'A'], ['tank', 'anti_armor', 'front', 'B'], ['sp_artillery', 'rifle_squad', 'front', '?'],
];
const only = flags.only ? String(flags.only).split(',') : null;

function standable(g, def, x, z) { return tileAt(x, z) >= 0 && g.nav.canStand(x, z, def); }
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

function duel(a, b, layout, seed) {
  const g = new ActionGame({ id: `duel-${a}-${b}-${seed}`, seed: 100 + seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const hqs = [0, 1].map((o) => [...g.buildings.values()].find((x) => x.owner === o && x.type === 'town'));
  // remove every structure: no headquarters guns in the fight
  for (const x of [...g.buildings.values()]) g.removeBuilding?.(x);
  const mx = (hqs[0].x + hqs[1].x) / 2, mz = (hqs[0].z + hqs[1].z) / 2;
  let dx = hqs[1].x - hqs[0].x, dz = hqs[1].z - hqs[0].z; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
  // search the middle third for a spot where both sides stand on open ground
  let cx = mx, cz = mz;
  for (let k = 0; k < 40; k++) {
    const t = (k % 2 ? 1 : -1) * Math.ceil(k / 2) * .5, x = mx + dx * t, z = mz + dz * t;
    if (standable(g, ACTION_UNITS.tank, x - dx * H, z - dz * H) && standable(g, ACTION_UNITS.tank, x + dx * H, z + dz * H)) { cx = x; cz = z; break; }
  }
  const nA = Math.max(1, Math.round(budget / value(a))), nB = Math.max(1, Math.round(budget / value(b)));
  let A;
  if (layout === 'flank') {
    // a flank is a manoeuvre that has already succeeded: both groups start just inside their own range of B's flanks
    const half = Math.ceil(nA / 2), ang = 75 * Math.PI / 180, FL = Math.min(GAP, ACTION_UNITS[a].range * .9);
    A = [];
    for (const [s, n] of [[1, half], [-1, nA - half]]) {
      const ox = Math.cos(ang) * -dx - s * Math.sin(ang) * -dz, oz = Math.cos(ang) * -dz + s * Math.sin(ang) * -dx;   // from B's front, rotated
      A.push(...place(g, 0, a, n, cx + dx * H + ox * FL, cz + dz * H + oz * FL, -ox, -oz, hqs[0]));
    }
  } else A = place(g, 0, a, nA, cx - dx * H, cz - dz * H, dx, dz, hqs[0]);
  const B = place(g, 1, b, nB, cx + dx * H, cz + dz * H, -dx, -dz, hqs[1]);
  const vA0 = A.reduce((s, u) => s + value(u.type), 0), vB0 = B.reduce((s, u) => s + value(u.type), 0);
  const hp = (list) => list.reduce((s, u) => s + (g.units.has(u.id) ? Math.max(0, u.hp) / u.maxHp * value(u.type) : 0), 0);
  const centre = (list) => { const live = list.filter((u) => g.units.has(u.id)); const n = live.length || 1; return { x: live.reduce((s, u) => s + u.x, 0) / n, z: live.reduce((s, u) => s + u.z, 0) / n }; };
  const order = () => {
    const ca = centre(A), cb = centre(B);
    const la = A.filter((u) => g.units.has(u.id) && !u.goal).map((u) => u.id), lb = B.filter((u) => g.units.has(u.id) && !u.goal).map((u) => u.id);
    if (la.length && layout !== 'hold') g.command(0, { c: 'move', units: la, point: cb, attackMove: true });
    if (lb.length) g.command(1, { c: 'move', units: lb, point: ca, attackMove: true });
  };
  const postures = new Array(8).fill(0), ar = [0, 0, 0, 0], dv = [0, 0, 0, 0, 0];
  // --diag: damage and hit counts by shooter type -> target type (and weapon), first-hit time per side
  const diag = {}, first = [null, null];
  if (flags.diag) {
    const rec = g.recordEngagement.bind(g);
    g.recordEngagement = (source, target, weapon, damage) => {
      const st = g.units.get(source.id)?.type || source.type || '?', key = `${st}>${target.type}:${weapon}`;
      const e = diag[key] ||= { hits: 0, dmg: 0, ar: [0, 0, 0, 0] }; e.hits++; e.dmg += damage; e.ar[armourResult()]++;
      if (first[source.owner] == null) first[source.owner] = Math.round(g.time * 10) / 10;
      return rec(source, target, weapon, damage);
    };
  }
  let t = 0, end = 'time', seq = g.eventSeq || 0;
  for (let i = 1; i <= seconds * 10; i++) {
    if (i % 30 === 1) order();
    g.tick();
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > seq; k--) { const ev = g.events[k]; if (ev.k === 'hit' && ev.ar) ar[ev.ar]++; if (ev.k === 'kill' && ev.dv != null) dv[ev.dv]++; if (flags.diag && (ev.k === 'launch' || ev.k === 'fire')) { const st = g.units.get(ev.s)?.type || '?'; diag['shots:' + st] = (diag['shots:' + st] || 0) + 1; } }
    seq = g.eventSeq;
    g.outbox.length = 0;
    if (i % 10 === 0) for (const u of g.units.values()) { postures[u.posture || 0]++; if (flags.diag) { const k = 'alive_s:' + u.type; diag[k] = (diag[k] || 0) + 1; if (u.target) diag['targeting_s:' + u.type] = (diag['targeting_s:' + u.type] || 0) + 1; } }
    const la = A.some((u) => g.units.has(u.id)), lb = B.some((u) => g.units.has(u.id));
    t = g.time;
    if (!la || !lb) { end = !la && !lb ? 'both' : !la ? 'B' : 'A'; break; }
  }
  if (flags.diag) console.error(`  [${a} vs ${b} ${layout} s${seed}] winner ${end} t=${Math.round(t)} firstHit A ${first[0]} B ${first[1]}`, JSON.stringify(diag));
  return { a, b, layout, seed, nA, nB, winner: end, time: Math.round(t), keptA: Math.round(hp(A) / vA0 * 100), keptB: Math.round(hp(B) / vB0 * 100), postures, ar, dv };
}

const rows = [], all = [];
for (const [a, b, layout, expect] of MATCHUPS) {
  if (only && !only.includes(`${a}_vs_${b}`) && !only.includes(`${a}_vs_${b}_${layout}`)) continue;
  const runs = [];
  for (let s = 1; s <= seeds; s++) {
    try { runs.push(duel(a, b, layout, s)); } catch (e) { runs.push({ error: String(e.stack || e).split('\n').slice(0, 3).join(' | ') }); }
  }
  all.push(...runs);
  const ok = runs.filter((r) => !r.error);
  if (!ok.length) { rows.push(`| ${a} vs ${b} | ${layout} | ERROR ${runs[0].error} |`); console.error(a, b, runs[0].error); continue; }
  const wins = (w) => ok.filter((r) => r.winner === w).length;
  const mean = (f) => Math.round(ok.reduce((s, r) => s + f(r), 0) / ok.length);
  rows.push(`| ${a} ×${ok[0].nA} vs ${b} ×${ok[0].nB} | ${layout} | ${expect} | ${wins('A')}/${wins('B')}/${ok.length - wins('A') - wins('B')} | ${mean((r) => r.time)} | ${mean((r) => r.keptA)}% | ${mean((r) => r.keptB)}% |`);
  console.error(rows.at(-1));
}
const sum = (k, n) => Array.from({ length: n }, (_, i) => all.filter((r) => !r.error).reduce((s, r) => s + r[k][i], 0));
const P = sum('postures', 8), AR = sum('ar', 4), DV = sum('dv', 5);
console.log(['| Matchup (equal value) | Layout | Expected | A wins / B wins / undecided | Mean time s | A value kept | B value kept |', '|---|---|---|---|---|---|---|', ...rows].join('\n'));
console.log(`\nPosture samples (unit-seconds): ${POSTURE_NAMES.map((n, i) => `${n} ${P[i]}`).join(', ')}`);
console.log(`Armour results: bounced ${AR[1]}, frontal pen ${AR[2]}, flank pen ${AR[3]}`);
console.log(`Death variants: shot ${DV[0]}, blast ${DV[1]}, burning ${DV[2]}, crushed ${DV[3]}, catastrophic ${DV[4]}`);
if (flags.out) fs.writeFileSync(flags.out, JSON.stringify(all));
