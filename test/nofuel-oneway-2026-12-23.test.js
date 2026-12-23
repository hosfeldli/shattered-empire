// 2026-12-23 (the user: "remove the fuel system from the suicide drones"): one-way strike drones never burn fuel,
// never turn for home or limp dry, show no fuel row, and their 4th upgrade line is Reinforced Airframe (was Fuel Cells).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const menu = await import('../server/sim/baseMenuDefs.js');

const create = () => new ActionGame({ id: 'nofuel', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const airOf = (g, civ, u) => g.unitSnapshot(g.civs[civ], { god: false }).units.find((x) => x[0] === u.id)?.[18];

test('a one-way drone loitering for far longer than its old endurance keeps flying and never heads home', () => {
  const g = create(), hq = hqOf(g, 0);
  const d = g.spawn(g.civs[0], 'oneway_drone', hq, 1.2);
  d.altitude = .5; d.grounded = false;
  const full = d.fuel;
  for (let i = 0; i < 1200; i++) { g.tick(); g.outbox.length = 0; }   // 120 s (old endurance: 30 s)
  assert.ok(g.units.has(d.id), 'still alive');
  assert.notEqual(d.airOrder?.kind, 'return', 'not turned for home');
  assert.ok(!(d.fuel <= 0), 'never ran dry');
  if (full != null) assert.equal(d.fuel, full);
  const air = airOf(g, 0, d);
  if (air) assert.equal(air[1], -1, 'no fuel shown for a one-way drone: ' + JSON.stringify(air));
});

test('other aircraft still burn fuel', () => {
  const g = create(), hq = hqOf(g, 0);
  const h = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  h.altitude = .75; h.grounded = false;
  for (let i = 0; i < 50; i++) { g.tick(); g.outbox.length = 0; }
  assert.ok(h.fuel < 102);
});

test('the one-way drone has 4 upgrade lines and none of them is fuel', () => {
  const src = JSON.stringify(Object.values(menu).find((v) => v && typeof v === 'object' && v.oneway_drone)?.oneway_drone ?? null);
  assert.ok(src && src !== 'null', 'found the one-way drone lines');
  const lines = JSON.parse(src);
  assert.equal(lines.length, 4);
  assert.ok(!src.includes('"fuel"'), 'no fuel upgrade');
  assert.ok(src.includes('Reinforced Airframe'));
});

// 2026-12-23: actionAir checked d.oneWay, which no action unit sets (they carry kamikaze); both orders below were dead
test('an attack order turns a one-way drone into a strike on the target, and area patrols leave one-way drones out', () => {
  const g = create(), hq = hqOf(g, 0), foe = hqOf(g, 1);
  g.sees = () => true;
  const d = g.spawn(g.civs[0], 'oneway_drone', hq, 1.2), h = g.spawn(g.civs[0], 'helicopter', hq, 1.4);
  for (const u of [d, h]) { u.altitude = .6; u.grounded = false; }
  const r = g.command(0, { c: 'airMission', mission: 'attack', units: [d.id], target: foe.id });
  assert.ok(!r.error, r.error);
  assert.equal(d.airOrder?.kind, 'strike', 'dives in as a strike');
  assert.equal(d.attack, null);
  assert.ok(Math.hypot(d.airOrder.point.x - foe.x, d.airOrder.point.z - foe.z) < 1e-6);
  d.airOrder = null;
  const p = g.command(0, { c: 'airMission', mission: 'patrol', units: [d.id, h.id], point: { x: hq.x + 3, z: hq.z + 3 }, radius: 2 });
  assert.ok(!p.error, p.error);
  assert.notEqual(d.airOrder?.kind, 'patrol', 'the one-way drone is not sent on the patrol');
  assert.equal(h.airOrder?.kind, 'patrol');
  assert.equal(g.command(0, { c: 'airMission', mission: 'patrol', units: [d.id], point: { x: hq.x + 3, z: hq.z + 3 }, radius: 2 }).code, 'no_aircraft');
});
