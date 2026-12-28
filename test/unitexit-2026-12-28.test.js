// fb/unitexit (2026-12-28, user: "make it so vehicles and troops actually come out of their buildings with animations"):
// the 'emerge' event a trained unit sends the client reaches the players who can see it (it had no `b`, so eventsFor
// sent it to god views only), names the facility, the unit's type and speed, and starts in the facility's doorway.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame, FACILITY_DOORS } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');
const { eventsFor } = await import('../server/sim/combat.js');
const { N } = await import('../server/sim/constants.js');

const create = (seed = 41) => new ActionGame({ id: 'unitexit', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });

test('a trained unit\'s emerge event reaches the players who see its door, with the facility, type and speed', () => {
  const g = create(), civ = g.civs[0], site = g.sites[0];
  civ.res = { materials: 20000, energy: 20000 };
  const b = addFacility(g, civ, site, 'motor_works', openSlots(g, site)[0], { instant: true });
  const u = g.spawn(civ, 'tank', b, 1.2, true);
  assert.ok(u, 'a tank fits at the works');
  g.emerge(b, u);
  const ev = g.events.findLast((e) => e.k === 'emerge' && e.s === u.id);
  assert.ok(ev);
  assert.equal(ev.a, b.tile);
  assert.equal(ev.b, u.tile, 'the hex the unit stands on');
  assert.equal(ev.t, b.id, 'the facility');
  assert.equal(ev.ty, 'tank');
  assert.ok(Math.abs(ev.f - ACTION_UNITS.tank.speed) < .01, 'its speed');
  const doors = FACILITY_DOORS.motor_works.map(([x, z]) => g.buildingPoint(b, x, z));
  assert.ok(Math.min(...doors.map((d) => distance(d, { x: ev.ax, z: ev.az }))) < 1e-6, 'from the doorway itself');
  assert.deepEqual([ev.bx, ev.bz], [u.x, u.z]);
  // a player who sees the unit's hex gets it; one who sees neither end does not
  const seen = new Uint8Array(N); seen[ev.b] = 1;
  assert.ok(eventsFor(g, ev.i - 1, seen, false).some((e) => e.k === 'emerge' && e.s === u.id), 'shown to a player who sees it');
  assert.ok(!eventsFor(g, ev.i - 1, new Uint8Array(N), false).some((e) => e.k === 'emerge'), 'hidden in the fog');
});

test('the door table holds the current facility models\' doors, each on the facility\'s front half', () => {
  for (const [type, doors] of Object.entries(FACILITY_DOORS)) {
    assert.ok(ACTION_BUILDINGS[type]?.trains, `${type} trains units`);
    for (const [x, z] of doors) assert.ok(Math.abs(x) < .5 && z > -.2 && z < .2, `${type} door [${x}, ${z}] on the facility`);
  }
  assert.equal(FACILITY_DOORS.motor_works.length, 2, 'the motor works has two bays');
  assert.equal(FACILITY_DOORS.airfield.length, 1, 'the airfield has one hangar');
});
