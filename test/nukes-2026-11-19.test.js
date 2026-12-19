// 2026-11-19 (user: "nukes barely do any damage considering how expensive they are"): a strategic warhead nearly
// wipes out the city it hits and does wide damage that falls off with distance (docs/gameplay-overhaul/NUKES.md).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { MISSILE_PROJECT, nukeFalloff } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');
const { launchStrategic } = await import('../server/sim/actionCombat.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { stateHash } = await import('../server/sim/persist.js');

const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');

function strike(at, dx = 0) {
  const g = new ActionGame({ id: 'nukes', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const hq = hqOf(g, 0), silo = hqOf(g, 1), site = g.siteById.get(hq.site);
  const ring = ['barracks', 'motor_works', 'heavy_weapons'].map((type) => addFacility(g, g.civs[0], site, type, openSlots(g, site)[0], { instant: true }));
  g.units.clear();
  const units = {};
  for (const d of [1, 4, 8.6, 10.5]) units[d] = g.spawn(g.civs[0], 'tank', { x: hq.x + dx + d, z: hq.z + .3 }, .1);
  g.tick();
  g.events.length = 0;
  launchStrategic(g, silo, { x: hq.x + dx, z: hq.z });
  for (const p of g.projectiles.values()) if (p.strategic) p.mint = 0;   // not shot down
  for (let i = 0; i < 400 && [...g.projectiles.values()].some((p) => p.strategic); i++) { g.tick(); g.outbox.length = 0; }
  return { g, hq, ring, units, impact: g.events.find((e) => e.k === 'mimpact') };
}

test('strategic falloff: full blast in the core, smoothly less outward, edge share at the rim, nothing beyond', () => {
  const M = MISSILE_PROJECT;
  assert.equal(M.radius, 9);     // R26 (2026-12-18): was 7.5 / 3.2
  assert.equal(M.core, 4.2);
  assert.equal(nukeFalloff(0), 1);
  assert.equal(nukeFalloff(M.core), 1);
  assert.ok(Math.abs(nukeFalloff(M.radius) - M.edge) < 1e-9);
  assert.equal(nukeFalloff(M.radius + .01), 0);
  let last = 1;
  for (let d = M.core; d <= M.radius; d += .25) {
    const f = nukeFalloff(d);
    assert.ok(f <= last + 1e-12, `falls off monotonically (${d})`);
    last = f;
  }
  assert.ok(nukeFalloff(6) > .45 && nukeFalloff(6) < .6, 'about half at 6');
  assert.ok(nukeFalloff(7) > .25 && nukeFalloff(7) < .4, 'about a third at 7');
});

// 2026-12-13 (nuke pass, docs/balance/NUKE.md): devastating but not an erase from full health. The headquarters keeps
// ~28 %, ring facilities at full health ~18-30 % (a damaged one, or a second warhead, finishes them).
// R26 (2026-12-18): headquarters ~15 %, ring facilities ~5 % (test/nuke-two-strikes-2026-12-18.test.js: two wipe a base).
test('a direct hit devastates a city: ring facilities wrecked, headquarters on a sliver of its HP', () => {
  const { g, hq, ring, units, impact } = strike();
  assert.ok(impact, 'the warhead landed');
  assert.equal(impact.r, MISSILE_PROJECT.radius, 'the impact event carries the blast radius');
  assert.ok(g.buildings.has(hq.id), 'the headquarters stands (to be finished off or rebuilt)');
  assert.ok(hq.hp > hq.maxHp * .08 && hq.hp <= hq.maxHp * .25, `headquarters on ${hq.hp} / ${hq.maxHp}`);
  for (const b of ring) assert.ok(!g.buildings.has(b.id) || b.hp <= b.maxHp * .15, `${b.type} wrecked (${b.hp} / ${b.maxHp})`);
  assert.ok(ring.some((b) => g.buildings.has(b.id)), 'full-health facilities survive one warhead');
  assert.ok(!g.units.has(units[1].id) && !g.units.has(units[4].id), 'armour in the core and the inner ring is destroyed');
  assert.ok(g.units.has(units[8.6].id) && units[8.6].hp < units[8.6].maxHp, 'armour near the rim survives, damaged');
  assert.equal(units[10.5].hp, units[10.5].maxHp, 'nothing beyond the blast radius');
});

test('a city in the outer rings takes partial damage that shrinks with distance', () => {
  const near = strike(0, 6.2).hq, far = strike(0, 7.8).hq;   // R26: the core is 4.2 (was 4.8 / 6.5 for a 3.2 core)
  const lost = (hq) => 1 - hq.hp / hq.maxHp;
  assert.ok(lost(near) > .3 && lost(near) < .7, `6.2 out: ${lost(near).toFixed(2)}`);
  assert.ok(lost(far) > .08 && lost(far) < lost(near), `7.8 out: ${lost(far).toFixed(2)}`);
  assert.ok(distance(near, { x: near.x + 6.2, z: near.z }) > MISSILE_PROJECT.core);
});

test('the strategic blast is deterministic', () => {
  const a = strike(), b = strike();
  assert.equal(stateHash(a.g), stateHash(b.g));
});

// ---- 2026-12-13 nuke pass: warning, counterplay and aftermath (docs/balance/NUKE.md) ----
const { nukeFlight } = await import('../server/sim/actionDefinitions.js');
const { MISSILE_DEFENSE } = await import('../server/sim/actionCombat.js');

function setup(seed = 41) {
  const g = new ActionGame({ id: 'nukes2', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const hq = hqOf(g, 0), silo = hqOf(g, 1);
  g.units.clear(); g.tick(); g.events.length = 0; g.outbox.length = 0;
  return { g, hq, silo };
}
const run = (g, s) => { for (let i = 0; i < s * 10; i++) { g.tick(); g.outbox.length = 0; } };

test('a launch is a long, global, visible warning: the victim sees the target for the whole flight', () => {
  const { g, hq, silo } = setup();
  const d = distance(silo, hq), flight = nukeFlight(d);
  assert.ok(flight >= 18, `flight ${flight.toFixed(1)} s`);
  const notes = [];
  const notify = g.notify.bind(g);
  g.notify = (id, text, o) => { notes.push({ id, text }); return notify(id, text, o); };
  launchStrategic(g, silo, { x: hq.x, z: hq.z });
  assert.ok(notes.some((n) => n.id === 0 && /INBOUND/.test(n.text)), 'the victim is warned of the target');
  assert.ok(notes.some((n) => n.id === 1 && /launched/.test(n.text)), 'the launcher is told');
  const p = [...g.projectiles.values()].find((q) => q.strategic);
  assert.ok(p.warn.includes(0), 'the victim is on the warn list');
  assert.equal(p.mint, null, 'interception is not decided at launch');
  run(g, flight * .4);
  assert.ok(g.projectiles.has(p.id), 'still in flight at 40 %');
});

test('air defence moved under the path after launch still gets its shots', () => {
  let intercepted = 0;
  for (let seed = 0; seed < 6; seed++) {
    const { g, hq, silo } = setup(41 + seed);
    launchStrategic(g, silo, { x: hq.x, z: hq.z });
    const p = [...g.projectiles.values()].find((q) => q.strategic);
    run(g, 2);
    for (let k = 0; k < 4; k++) g.spawn(g.civs[0], 'air_defense', { x: hq.x + 1 + k * .4, z: hq.z + 1 }, .1);
    for (let i = 0; i < 400 && g.projectiles.has(p.id); i++) { g.tick(); g.outbox.length = 0; }
    if (g.events.some((e) => e.k === 'mintercept' && e.st === 1)) intercepted++;
  }
  assert.ok(intercepted >= 1, `late interceptors shot down ${intercepted} of 6`);
  assert.ok(MISSILE_DEFENSE.interceptors.air_defense.strategic > 0);
});

test('fallout lingers at ground zero, hurting infantry that walk in, and clears', () => {
  const { g, hq, silo } = setup();
  launchStrategic(g, silo, { x: hq.x, z: hq.z });
  for (const p of g.projectiles.values()) if (p.strategic) p.mint = 0;
  for (let i = 0; i < 400 && [...g.projectiles.values()].some((p) => p.strategic); i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(g.fallout.size, 1, 'a fallout zone');
  const squad = g.spawn(g.civs[0], 'rifle_squad', { x: hq.x + 1, z: hq.z + 1 }, .1), hp0 = squad.hp;
  run(g, 10);
  assert.ok(squad.hp < hp0, `the squad sickens (${hp0} -> ${squad.hp})`);
  run(g, MISSILE_PROJECT.fallout);
  assert.equal(g.fallout.size, 0, 'the zone clears');
});

test('fortified structures are hardened against the blast', () => {
  assert.ok(MISSILE_PROJECT.hardened < 1);
  assert.ok(MISSILE_PROJECT.structure < 1 && MISSILE_PROJECT.hq < 1, 'nothing at full health is erased by one warhead');
});

test('AI troops scatter out of an inbound strike', () => {
  const g = new ActionGame({ id: 'nukes3', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const target = hqOf(g, 1), silo = hqOf(g, 0);
  g.units.clear();
  const tanks = [0, 1, 2].map((k) => g.spawn(g.civs[1], 'tank', { x: target.x + 2 + k * .5, z: target.z + 1 }, .1));
  g.tick();
  launchStrategic(g, silo, { x: target.x, z: target.z });
  for (const p of g.projectiles.values()) if (p.strategic) p.mint = 0;
  run(g, 12);
  const out = tanks.filter((u) => g.units.has(u.id) && distance(u, target) > MISSILE_PROJECT.core + 1).length;
  assert.ok(out >= 2, `${out} of 3 tanks left the core`);
});
