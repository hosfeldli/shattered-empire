// AI behaviour pass (2026-12-19, user: "Do a full other pass on AI behavior and focus on fun and balanced with no weird
// behavior"). tools/ai-behaviour-probe.mjs measured what looks broken when you watch the AI; these lock in the fixes:
//  - one squad, one job: a picket (or a guard, a probe, the wounded) is never drafted as the scout, so it no longer swings
//    between its site and a frontier point every few seconds;
//  - idle units left alone in the middle of the map (released by an expansion, a guard or a probe) rejoin a base;
//  - helicopters do not hunt armour that two autocannon carriers escort (they died over mech infantry columns);
//  - the recon drone watches an enemy base from outside its guns instead of circling over them.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { distance, tileAt } = await import('../server/sim/actionNavigation.js');
const { planActionAI, _behaviour } = await import('../server/sim/actionAI.js');
const { airWing, AIR_WING } = await import('../server/sim/actionAIAir.js');
const { TICK_HZ } = await import('../server/sim/constants.js');

const create = (seed = 7, slots = [{ human: false, personality: 'warlord' }, { human: true }]) =>
  new ActionGame({ id: 'behaviour-' + seed, seed, style: 'pangaea', slots });
const run = (g, seconds) => { for (let i = 0; i < seconds * TICK_HZ; i++) { g.tick(); g.outbox.length = 0; } };
const homeOf = (g, civ) => g.sites.find((s) => s.owner === civ.id && s.hq);
// an aircraft put in the air at (x, z)
function place(g, u, x, z, altitude) {
  u.x = x; u.z = z; u.tile = tileAt(x, z);
  u.altitude = altitude; u.airspeed = ACTION_UNITS[u.type].speed * .8;
}

test('a picket is never drafted as the scout (it swung between its site and the frontier)', () => {
  const g = create();
  run(g, 30);
  const ai = g.civs[0], p = ai.aiPlan, home = homeOf(g, ai);
  for (const u of [...g.units.values()]) if (u.owner === ai.id && (u.type === 'scout_buggy' || u.type === 'recon_drone')) g.units.delete(u.id);
  const site = g.sites.find((s) => !s.hq && s.owner < 0);
  const pickets = [0, 1, 2, 3].map(() => g.spawn(ai, 'rifle_squad', home, 1.4));
  p.pickets = pickets.map((u) => ({ unit: u.id, site: site.id, since: g.time }));
  p.troops = []; p.scoutId = undefined; p.scoutAt = 0; p.next = 0;
  planActionAI(g, ai);
  const held = new Set(pickets.map((u) => u.id));
  assert.ok(!held.has(p.scoutId), `picket #${p.scoutId} was made the scout`);
  // a free squad is still taken
  const free = g.spawn(ai, 'rifle_squad', home, 1.4);
  p.scoutId = undefined; p.scoutAt = 0; p.next = 0;
  planActionAI(g, ai);
  assert.ok(p.scoutId === free.id || !held.has(p.scoutId), 'the free squad (or another free unit) scouts');
});

test('reservedIds: pickets, probes, a guard on duty, the wounded and the scout', () => {
  const g = create();
  const p = { pickets: [{ unit: 1, site: 0 }], probe: { ids: [2] }, guard: { ids: [3], until: g.time + 10 }, wounded: [4], scoutId: 5, hiveStrike: { ids: [6] } };
  assert.deepEqual([..._behaviour.reservedIds(g, p)].sort(), [1, 2, 3, 4, 5, 6]);
  p.guard.until = g.time - 1;
  assert.ok(!_behaviour.reservedIds(g, p).has(3), 'an expired guard is free again');
});

test('a lone idle unit in the middle of the map rejoins the nearest base', () => {
  const g = create(11);
  run(g, 20);
  const ai = g.civs[0], p = ai.aiPlan, home = homeOf(g, ai);
  const u = g.spawn(ai, 'mortar_team', home, 1.4);
  // the far side of the map from every structure and unit of the AI
  let spot = null, best = 0;
  for (let x = 4; x < 60; x += 2) for (let z = 4; z < 60; z += 2) {
    if (!g.nav.canStand(x, z, ACTION_UNITS.mortar_team)) continue;
    let d = Infinity;
    for (const b of g.buildings.values()) d = Math.min(d, distance(b, { x, z }));
    for (const v of g.units.values()) if (v !== u) d = Math.min(d, distance(v, { x, z }));
    if (d > best) { best = d; spot = { x, z }; }
  }
  assert.ok(best > _behaviour.STRAGGLE.base, `an empty spot (${best.toFixed(1)} from anything)`);
  const ox = u.x, oz = u.z;
  u.x = spot.x; u.z = spot.z; u.tile = tileAt(spot.x, spot.z); g.movers.moved(u, ox, oz);
  u.goal = null; u.path = []; u.lastCombat = -999;
  p.troops = []; p.regroupAt = 0;
  _behaviour.regroupStragglers(g, ai, p, [...g.units.values()].filter((v) => v.owner === ai.id && !v.auto), [home]);
  run(g, 3);
  assert.ok(u.goal || u.groupJob, 'the straggler was given an order');
  const before = distance(u, home);
  run(g, 25);
  assert.ok(distance(u, home) < before - 2, `it walks home (${before.toFixed(1)} -> ${distance(u, home).toFixed(1)})`);
});

function airScene(escorts) {
  const g = create(5, [{ human: false, personality: 'warlord' }, { human: true }]);
  const ai = g.civs[0], foe = g.civs[1], home = homeOf(g, ai), p = ai.aiPlan;
  for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); }
  // an enemy tank column within reach of the AI's base (the wing's front), with or without two IFVs beside it
  const tank = g.spawn(foe, 'tank', home, 5);
  const guards = [];
  for (let i = 0; i < escorts; i++) { const v = g.spawn(foe, 'mech_infantry', tank, .6); guards.push(v); }
  const heli = g.spawn(ai, 'helicopter', home, 1.2);
  place(g, heli, home.x + .5, home.z + .5, 1.2);
  const owned = [...g.units.values()].filter((u) => u.owner === ai.id && !u.auto);
  const enemy = [...g.units.values()].filter((u) => u.owner === foe.id);
  airWing(g, ai, p, owned, enemy, [home], home);
  return { task: p.airTask?.[heli.id], tank, guards };
}

test('helicopters hunt armour in the open, not armour two autocannon carriers escort', () => {
  const open = airScene(0);
  assert.equal(open.task?.k, 'attack', 'an unescorted tank is hunted');
  assert.equal(open.task.ref, open.tank.id);
  const escorted = airScene(2);
  assert.ok(!(escorted.task?.k === 'attack' && escorted.task.ref === escorted.tank.id), 'the escorted tank is left alone');
});

test('the recon drone watches an enemy base from outside its guns', () => {
  const g = create(9, [{ human: false, personality: 'merchant' }, { human: true }]);
  const ai = g.civs[0], foe = g.civs[1], home = homeOf(g, ai), p = ai.aiPlan;
  const target = homeOf(g, foe);
  ai.siteIntel.set(target.id, g.siteWire(target, ai, true));
  const drone = g.spawn(ai, 'recon_drone', home, 1.2);
  place(g, drone, home.x + .5, home.z + .5, 1.2);
  p.scoutId = undefined;
  airWing(g, ai, p, [drone], [], [home], home);
  const task = p.airTask?.[drone.id];
  assert.equal(task?.k, 'scout');
  const d = distance(task.point, target);
  assert.ok(Math.abs(d - AIR_WING.standoff) < .6, `watches from ${d.toFixed(1)} (standoff ${AIR_WING.standoff})`);
  assert.ok(distance(task.point, home) < distance(target, home), 'on the side facing home');
});

// the missile battery's `pack` (its stow time, a number) read as a Blight pack in combat: direct fire could never kill
// one (packHit kept it at a sliver of health) and a shell's blast set its health to NaN (found by the probe's artillery count)
test('a missile battery takes damage like any vehicle and can be destroyed', async () => {
  const { damageActionTarget } = await import('../server/sim/actionCombat.js');
  const g = create();
  const ai = g.civs[0], foe = g.civs[1], home = homeOf(g, ai);
  const mb = g.spawn(ai, 'missile_battery', home, 2);
  const gun = g.spawn(foe, 'sp_artillery', homeOf(g, foe), 2);
  damageActionTarget(g, mb, gun, 40, 'howitzer', true, 1);
  assert.ok(Number.isFinite(mb.hp) && mb.hp < mb.maxHp, 'a shell blast hurts it: ' + mb.hp);
  for (let i = 0; i < 60 && mb.hp > 0; i++) damageActionTarget(g, mb, gun, 80, 'cannon');
  assert.equal(mb.hp, 0, 'direct fire destroys it');
});
