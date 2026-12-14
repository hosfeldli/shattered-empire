// Trench assault harness (fieldcraft agent, 2026-12-14): how hard is a held trench to take?
// A line of defending squads holds a finished trench (or the same open ground, for comparison) while an equal-value
// attacker of one type attack-moves on them. Reports the defenders' value kept after --seconds, the attackers' value
// kept, and who was wiped out first. No AI, no economy (like combat-sim.mjs).
// Usage: node tools/trench-sim.mjs [seeds=3] [--budget=900] [--seconds=90] [--defender=rifle_squad] [--only=tank,mortar_team]
globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt, trenchPosition } = await import('../server/sim/actionNavigation.js');
const { trenchLine } = await import('../server/sim/actionBases.js');
const { setMods } = await import('../server/sim/actionUnitUpgrades.js');

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const seeds = Number(process.argv.slice(2).find((a) => !a.startsWith('--')) || 3);
const budget = Number(flags.budget || 900), seconds = Number(flags.seconds || 90), DEF = String(flags.defender || 'rifle_squad');
const value = (t) => { const c = ACTION_UNITS[t].cost; return (c.materials || 0) + 2 * (c.energy || 0); };
// attacker type, gap (start distance), extra setup
const ATTACKERS = [
  ['rifle_squad', 5], ['armored_car', 5], ['tank', 5.5], ['mortar_team', 7], ['sp_artillery', 9],
  ['militia+grenades', 5], ...(ACTION_UNITS.flame_squad ? [['flame_squad', 4]] : []),
];
const only = flags.only ? String(flags.only).split(',') : null;

function run(attacker, gap, trench, seed) {
  const type = attacker.split('+')[0], grenades = attacker.endsWith('+grenades');
  const g = new ActionGame({ id: `trench-${attacker}-${seed}`, seed: 300 + seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const hqs = [0, 1].map((o) => [...g.buildings.values()].find((x) => x.owner === o && x.type === 'town'));
  for (const x of [...g.buildings.values()]) g.removeBuilding?.(x);
  g.checkVictory = () => {};   // no headquarters here: without this both sides are eliminated at 58 s
  for (const s of g.sites) s.owner = -1;   // no outpost cover or territory in the way
  for (let t = 0; t < g.world.owner.length; t++) g.world.owner[t] = -1;
  const mx = (hqs[0].x + hqs[1].x) / 2, mz = (hqs[0].z + hqs[1].z) / 2;
  let dx = hqs[1].x - hqs[0].x, dz = hqs[1].z - hqs[0].z; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
  const ok = (x, z) => tileAt(x, z) >= 0 && g.nav.canStand(x, z, ACTION_UNITS.tank);
  let cx = mx, cz = mz;
  for (let k = 0; k < 40; k++) {
    const t = (k % 2 ? 1 : -1) * Math.ceil(k / 2) * .5, x = mx + dx * t, z = mz + dz * t;
    if (ok(x - dx * gap, z - dz * gap) && ok(x, z)) { cx = x; cz = z; break; }
  }
  // defenders (side 1) at (cx, cz) facing -d; attackers (side 0) gap behind, facing +d
  const nD = Math.max(1, Math.round(budget / value(DEF))), nA = Math.max(1, Math.round(budget / value(type)));
  for (const c of g.civs) c.visible?.fill?.(1);
  if (trench) {
    // the line runs along s = (-dz, dx); its front is the left normal (-s.z, s.x) = (-dx, -dz): towards the attackers
    const half = nD * .35 + .6, a = { x: cx + dz * half, z: cz - dx * half }, b = { x: cx - dz * half, z: cz + dx * half };
    const r = trenchLine(g, g.civs[1], [a, b], false, false, { anywhere: true });
    if (r.error) throw new Error('trench: ' + r.error);
    for (const f of g.fieldworks.values()) {
      f.progress = 1; f.state = 'built';
      if (Math.sin(f.facing) * -dx + Math.cos(f.facing) * -dz < .5) throw new Error('trench faces the wrong way');
    }
  }
  const D = [], A = [];
  for (let i = 0; i < nD; i++) {
    const u = g.spawn(g.civs[1], DEF, hqs[1], 1.2); if (!u) continue;
    const off = (i - (nD - 1) / 2) * .7;
    let p = { x: cx - dz * off, z: cz + dx * off };
    if (trench) p = trenchPosition(g, p, 1, 1.2) || p;
    u.x = p.x; u.z = p.z; u.tile = tileAt(u.x, u.z); u.goal = null; u.path = []; u.yaw = Math.atan2(-dx, -dz); u.mode = 'guard';
    D.push(u);
  }
  for (let i = 0; i < nA; i++) {
    const u = g.spawn(g.civs[0], type, hqs[0], 1.2); if (!u) continue;
    if (grenades) setMods(u, { mech: 'grenade', tier: 2, kit: 0, damage: 24, cooldown: 6, radius: .55 });
    const row = Math.floor(i / 4), col = (i % 4) - 1.5;
    for (let k = 0; k < 12; k++) {
      const x = cx - dx * (gap + row * .5 + k * .07) - dz * col * .5, z = cz - dz * (gap + row * .5 + k * .07) + dx * col * .5;
      if (tileAt(x, z) >= 0 && g.nav.canStand(x, z, ACTION_UNITS[type])) { u.x = x; u.z = z; break; }
    }
    u.tile = tileAt(u.x, u.z); u.goal = null; u.path = []; u.yaw = Math.atan2(dx, dz);
    A.push(u);
  }
  const v0 = (list) => list.reduce((s, u) => s + value(u.type), 0);
  const kept = (list) => list.reduce((s, u) => s + (g.units.has(u.id) ? Math.max(0, u.hp) / u.maxHp * value(u.type) : 0), 0) / (v0(list) || 1);
  let end = 'time', t = 0, damageIn = 0, hitsIn = 0;
  const rec = g.recordEngagement.bind(g);
  const diag = {};   // --diag: hits and damage on the defenders by weapon (and kit), in or out of a trench position
  g.recordEngagement = (source, target, weapon, damage) => {
    if (target.owner === 1) {
      damageIn += damage; hitsIn++;
      if (flags.diag) { const k = `${weapon}${source.kit ? '/' + source.kit : ''}:${trenchPosition(g, target, 1, .13) ? 'in' : 'out'}`; const e = diag[k] ||= [0, 0]; e[0]++; e[1] += damage; }
    }
    return rec(source, target, weapon, damage);
  };
  for (let i = 1; i <= seconds * 10; i++) {
    if (i % 30 === 1) {
      const live = D.filter((u) => g.units.has(u.id)), n = live.length || 1;
      const c = { x: live.reduce((s, u) => s + u.x, 0) / n, z: live.reduce((s, u) => s + u.z, 0) / n };
      const idle = A.filter((u) => g.units.has(u.id) && !u.goal).map((u) => u.id);
      if (idle.length && live.length) g.command(0, { c: 'move', units: idle, point: c, attackMove: true });
    }
    g.tick();
    g.outbox.length = 0;
    t = g.time;
    const la = A.some((u) => g.units.has(u.id)), ld = D.some((u) => g.units.has(u.id));
    if (flags.trace && i % 50 === 0) console.error(i / 10, A.filter((u) => g.units.has(u.id)).length, D.filter((u) => g.units.has(u.id)).length, Math.round(damageIn));
    if (!la || !ld) { end = !ld ? 'attacker' : 'defender'; break; }
  }
  if (flags.diag) console.error(attacker, trench ? 'trench' : 'open', JSON.stringify(diag));
  return { end, t, keptD: kept(D), keptA: kept(A), nA, nD, dps: damageIn / Math.max(1, t), perHit: damageIn / Math.max(1, hitsIn) };
}

const pct = (v) => `${Math.round(v * 100)}%`;
const lines = ['| Attacker (equal value) | Ground | Attacker wins / defender wins / undecided | Mean time s | Defender value kept | Attacker value kept | Damage to defenders / s | Damage per hit |', '|---|---|---|---|---|---|---|---|'];
for (const [attacker, gap] of ATTACKERS) {
  if (only && !only.includes(attacker)) continue;
  for (const trench of [false, true]) {
    const runs = [];
    // a run with no contact at all (the attackers found no way to the line on that seed) is left out
    for (let s = 1; s <= seeds; s++) { const r = run(attacker, gap, trench, s); if (r.dps > 0 || r.keptA < 1) runs.push(r); }
    if (!runs.length) { lines.push(`| ${attacker} | ${trench ? 'trench' : 'open'} | no contact | | | | |`); continue; }
    const mean = (f) => runs.reduce((s, r) => s + f(r), 0) / runs.length;
    const w = (e) => runs.filter((r) => r.end === e).length;
    lines.push(`| ${attacker} ×${runs[0].nA} vs ${DEF} ×${runs[0].nD} | ${trench ? 'trench' : 'open'} (${runs.length} runs) | ${w('attacker')}/${w('defender')}/${w('time')} | ${Math.round(mean((r) => r.t))} | ${pct(mean((r) => r.keptD))} | ${pct(mean((r) => r.keptA))} | ${mean((r) => r.dps).toFixed(1)} | ${mean((r) => r.perHit).toFixed(1)} |`);
    console.error(lines.at(-1));
  }
}
console.log(lines.join('\n'));
