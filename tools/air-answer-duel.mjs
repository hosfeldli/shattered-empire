// fb/ruinperks (2026-12-22): the infantry and jet answers to helicopters, measured head to head.
//   node tools/air-answer-duel.mjs [seeds=8] [--no-jet-bonus]
// Scenarios (open ground between two headquarters, everything visible, 120 s):
//   rifles(L) vs heli:  N rifle squads with MANPADS level L (0 = none) against one helicopter attacking them
//   rifles(L) vs jets:  the same squads under a Warthog's gun runs (the "weak against jets" check)
//   jet vs heli:        one fighter jet on patrol over a helicopter attacking a rifle squad
// Prints: aircraft killed % (mean time), its lowest health (it flies home to refuel and repair at 0 fuel), squads lost.
globalThis.SE_MAP_SIZE = 64; globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { setMods, lineMods } = await import('../server/sim/actionUnitUpgrades.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const flags = process.argv.slice(2);
const seeds = Number(flags.find((a) => !a.startsWith('--')) || 8);
if (process.env.SAMX) for (const t of ACTION_UNITS.rifle_squad.upgrades.find((l) => l.key === 'manpads').tiers) t.sam.damage *= +process.env.SAMX;
if (flags.includes('--no-jet-bonus')) ACTION_UNITS.jet_fighter.vsHelicopter = undefined;
const hqOf = (g, o) => [...g.buildings.values()].find((b) => b.owner === o && b.type === 'town');
const MANPADS = ACTION_UNITS.rifle_squad.upgrades.findIndex((l) => l.key === 'manpads');

function scene(seed, squads, level, attacker, jet = false, flares = 0) {
  const g = new ActionGame({ id: 'aad-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const a = hqOf(g, 0), b = hqOf(g, 1), mid = { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 };
  for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); c.res = { materials: 1e6, energy: 1e6 }; }
  const own = [];
  for (let i = 0; i < squads; i++) {
    const u = g.spawn(g.civs[0], 'rifle_squad', a, 1.2);
    Object.assign(u, { x: mid.x - .5 + (i % 4) * .45, z: mid.z - .5 + Math.floor(i / 4) * .45 + (seed % 3) * .1 }); u.tile = tileAt(u.x, u.z);
    if (level > 0 && MANPADS >= 0) { const lv = [0, 0, 0, 0]; lv[MANPADS] = level; setMods(u, lineMods(ACTION_UNITS.rifle_squad, lv)); }
    own.push(u);
  }
  const h = g.spawn(g.civs[1], attacker, b, 1.2);
  Object.assign(h, { x: mid.x + 4, z: mid.z, altitude: 1.2 }); h.tile = tileAt(h.x, h.z);
  if (flares) { const lv = [flares, 0, 0, 0]; setMods(h, lineMods(ACTION_UNITS[attacker], lv)); }
  let j = null;
  if (jet) { j = g.spawn(g.civs[0], 'jet_fighter', a, 1.2); Object.assign(j, { x: mid.x - 3, z: mid.z, altitude: 2.6 }); j.tile = tileAt(j.x, j.z);
    g.command(0, { c: 'airMission', mission: 'patrol', units: [j.id], x: mid.x, z: mid.z }); }
  const target = () => own.find((u) => u.hp > 0 && g.units.has(u.id));
  let aimed = 0, low = 1;
  for (let i = 0; i < 1200 && h.hp > 0 && g.units.has(h.id); i++) {
    const t = target();
    if (!t) break;
    if (t.id !== aimed) { aimed = t.id; g.command(1, { c: 'airMission', mission: 'attack', units: [h.id], target: t.id }); }
    g.tick(); g.outbox.length = 0; low = Math.min(low, h.hp / h.maxHp);
  }
  const dead = !(h.hp > 0) || !g.units.has(h.id);
  return { dead, t: g.time, hp: dead ? 0 : low, lost: own.filter((u) => !(u.hp > 0) || !g.units.has(u.id)).length };
}
function row(name, f) {
  const r = Array.from({ length: seeds }, (_, s) => f(s + 1));
  const m = (k) => r.reduce((n, x) => n + x[k], 0) / r.length;
  console.log(`| ${name} | ${Math.round(m('dead') * 100)}% (${Math.round(m('t'))} s) | ${Math.round(m('hp') * 100)}% | ${m('lost').toFixed(1)} |`);
}
console.log('| Scenario | Aircraft killed | Its lowest health | Squads lost |');
console.log('|---|---|---|---|');
for (const L of [1, 3]) row(`4 rifle squads, MANPADS ${L} vs helicopter`, (s) => scene(s, 4, L, 'helicopter'));
for (const L of [0, 1, 2, 3]) row(`8 rifle squads, MANPADS ${L || 'none'} vs helicopter`, (s) => scene(s, 8, L, 'helicopter'));
row('8 rifle squads, MANPADS III vs helicopter with Flares II', (s) => scene(s, 8, 3, 'helicopter', false, 2));
for (const L of [0, 3]) row(`8 rifle squads, MANPADS ${L || 'none'} vs Warthog`, (s) => scene(s, 8, L, 'fighter'));
row('fighter jet on patrol vs helicopter (over 1 squad)', (s) => scene(s, 1, 0, 'helicopter', true));
row('fighter jet on patrol vs helicopter with Flares II', (s) => scene(s, 1, 0, 'helicopter', true, 2));
