// airctl lane (2026-12-28). The user: "There needs to be a better way to select air troops and control them" and "Also
// remove the flooding and airdrop events".
//  - Escort ({c:'airMission', mission:'escort'}): aircraft cover a friendly ground unit wherever it goes and engage enemies
//    near it; the unit lost, they orbit where it was. The snapshot's air array names the escorted unit and the radius.
//  - Map events: the flood and the supply drop are gone; the storm is the one event left.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { AIR, AIR_MISSIONS } = await import('../server/sim/actionAir.js');
const mapEvents = await import('../server/sim/mapEvents.js');
const { mevWire, forceMapEvent, launchEvent, MEV_KIND, setupMapEvents, mapEventsStep } = mapEvents;

const create = (seed = 41) => new ActionGame({ id: 'airctl', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const airOf = (g, civ, u) => g.unitSnapshot(g.civs[civ], { god: false }).units.find((x) => x[0] === u.id)?.[18];
function run(g, ticks, each) {
  for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; if (each && each(i) === false) break; }
}
function setup() {
  const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
  const mid = { x: hq.x + (enemy.x - hq.x) * .3, z: hq.z + (enemy.z - hq.z) * .3 };
  const spot = g.nav.nearest(mid, ACTION_UNITS.tank, 3) || mid;
  const far = g.nav.nearest({ x: hq.x + (enemy.x - hq.x) * .55, z: hq.z + (enemy.z - hq.z) * .55 }, ACTION_UNITS.tank, 4);
  return { g, hq, enemy, spot, far };
}

test('escort: aircraft follow a friendly ground unit as it moves, and the snapshot names it', () => {
  const { g, hq, spot, far } = setup();
  const tank = g.spawn(g.civs[0], 'tank', spot, 1.2);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2), jet = g.spawn(g.civs[0], 'fighter', hq, 1.2);
  const r = g.command(0, { c: 'airMission', mission: 'escort', units: [heli.id, jet.id], target: tank.id });
  assert.equal(r.error, undefined, r.error);
  assert.equal(r.escorting, 2);
  assert.equal(r.target, tank.id);
  for (const u of [heli, jet]) assert.equal(u.airOrder?.kind, 'escort');
  const air = airOf(g, 0, heli);
  assert.equal(air[3], AIR_MISSIONS.indexOf('escort'), 'mission code');
  assert.equal(air[5], tank.id, 'the escorted unit');
  assert.equal(air[2], Math.round(AIR.escortRadius * 10), 'the escort radius x 10');
  // the tank drives off; the escort comes with it
  run(g, 120);
  const away = far;
  assert.ok(away, 'somewhere to drive');
  const start = { x: tank.x, z: tank.z };
  g.command(0, { c: 'move', units: [tank.id], point: away });
  let near = 0, samples = 0;
  run(g, 500, (i) => {
    if (i > 250 && i % 10 === 0) { samples++; if (distance(heli, tank) < 4.5) near++; }
    assert.ok(distance(heli.airOrder.point, tank) < 1.5 || heli.airOrder.kind !== 'escort' || heli.grounded || heli.airOrder.kind === 'return');
  });
  assert.equal(heli.airOrder?.kind === 'escort' || heli.airOrder?.kind === 'return' || heli.grounded, true, `still escorting (${heli.airOrder?.kind})`);
  assert.ok(distance(start, tank) > 4, `the tank drove off (${distance(start, tank).toFixed(1)})`);
  assert.ok(near >= samples * .6, `the helicopter stays over the tank (${near}/${samples} samples within 4.5)`);
  assert.ok(distance(jet.airOrder?.point || jet, tank) < 1.5 || jet.airOrder?.kind === 'return', 'the jet orbits round the tank');
});

test('escort: picks the friendly ground unit under the click, refuses without one, and one-way drones cannot escort', () => {
  const { g, hq, spot, far } = setup();
  const squad = g.spawn(g.civs[0], 'rifle_squad', spot, 1.2);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  const r = g.command(0, { c: 'airMission', mission: 'escort', units: [heli.id], point: { x: squad.x + .3, z: squad.z } });
  assert.equal(r.target, squad.id, 'the nearest friendly ground unit to the point');
  const empty = far;
  const none = g.command(0, { c: 'airMission', mission: 'escort', units: [heli.id], point: empty });
  assert.equal(none.code, 'no_target');
  const foe = g.spawn(g.civs[1], 'rifle_squad', empty, 1.2);
  assert.equal(g.command(0, { c: 'airMission', mission: 'escort', units: [heli.id], target: foe.id, point: empty }).code, 'no_target', 'an enemy cannot be escorted');
  const drone = g.spawn(g.civs[0], 'oneway_drone', hq, 1.2);
  assert.equal(g.command(0, { c: 'airMission', mission: 'escort', units: [drone.id], target: squad.id }).code, 'cannot_engage');
});

test('escort: engages enemies near the escorted unit, and orbits where it was once the unit is lost', () => {
  const { g, hq, spot } = setup();
  const tank = g.spawn(g.civs[0], 'tank', spot, 1.2);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  g.command(0, { c: 'airMission', mission: 'escort', units: [heli.id], target: tank.id });
  run(g, 150);
  const foe = g.spawn(g.civs[1], 'armored_car', { x: tank.x + 2, z: tank.z + .5 }, 1.2);
  g.refreshVisibility();
  let engaged = false;
  run(g, 120, () => { if (heli.attack === foe.id || heli.target === foe.id) { engaged = true; return false; } });
  assert.ok(engaged, 'the helicopter attacks the enemy beside the escorted tank');
  // the tank is destroyed: the escort orbits its last position
  const last = { x: tank.x, z: tank.z };
  tank.hp = 0;
  run(g, 20);
  assert.equal(heli.airOrder?.kind, 'orbit', `orbits (${heli.airOrder?.kind})`);
  assert.ok(distance(heli.airOrder.point, last) < 1.5, 'where the tank was');
});

test('map events: the flood and the supply drop are gone; only the storm can run', () => {
  assert.deepEqual(Object.keys(MEV_KIND), ['STORM']);
  const { g } = setup();
  assert.equal(typeof g.nav.setFlood, 'undefined', 'the navigation has no flood any more');
  assert.equal(forceMapEvent(g, 1), null, 'kind 1 (flood) cannot start');
  assert.equal(forceMapEvent(g, 2), null, 'kind 2 (supply drop) cannot start');
  const caches = g.materialCaches.size;
  const e = forceMapEvent(g, MEV_KIND.STORM, { at: { x: hqOf(g, 0).x, z: hqOf(g, 0).z }, radius: 10, whole: false, warn: 2, live: 5 });
  assert.ok(e && e.k === MEV_KIND.STORM, 'a storm still starts');
  const wire = mevWire(g);
  assert.equal(wire.length, 1);
  assert.equal(wire[0].length, 7, '[id, kind, phase, left, x, z, r]');
  assert.equal(wire[0][1], 0);
  assert.equal(g.materialCaches.size, caches, 'no crate appears');
  // a long run of scheduled events on a fresh match: storms only, never a crate or flood
  const h = create(77);
  const M = setupMapEvents(h);
  assert.ok(M, 'map events on by default');
  for (let t = 0; t < 4000; t += 1) {
    h.time = t; mapEventsStep(h);
    for (const ev of M.list) assert.equal(ev.k, MEV_KIND.STORM);
  }
  assert.ok(M.log.length > 0 && M.log.every((x) => x.k === 'storm'), `storms ran (${M.log.length})`);
  assert.equal(launchEvent(h, 2), null);
});
