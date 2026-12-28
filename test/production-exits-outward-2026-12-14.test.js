// 0.9.0 (user): troop production facilities on a base's ring face outwards, away from the headquarters, so a new unit
// comes out of the door on the outer side and heads out of the base, not into its core. Other facilities (and the
// headquarters) keep facing the hub; the outpost plots already faced outwards.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame, FACILITY_DOORS } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { addFacility, exitsOutward, openSlots } = await import('../server/sim/actionBases.js');

const create = (seed = 41) => new ActionGame({ id: 'out-1214', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const home = (g, civ = 0) => g.sites.find((s) => s.owner === civ && s.hq);
function reindex(g) { g.movers.clear(); for (const u of g.units.values()) if (!ACTION_UNITS[u.type].air && !u.inside) g.movers.add(u); }

test('only troop producers (not the HQ, outposts or economy) face outwards', () => {
  assert.deepEqual(Object.keys(ACTION_BUILDINGS).filter(exitsOutward).sort(), ['advanced_lab', 'airfield', 'barracks', 'heavy_weapons', 'motor_works']);
});

test('a ring production facility faces away from the hub and its units come out on the outer side', () => {
  for (const type of Object.keys(ACTION_BUILDINGS).filter(exitsOutward)) {
    const g = create(), civ = g.civs[0], s = home(g);
    civ.res = { materials: 1e6, energy: 1e6 };
    const slot = openSlots(g, s)[0], parcel = s.parcels.find((p) => p.id === slot);
    const b = addFacility(g, civ, s, type, slot, { instant: true });
    // the front (sin yaw, cos yaw) points away from the headquarters
    const fx = Math.sin(b.yaw), fz = Math.cos(b.yaw), ox = b.x - s.x, oz = b.z - s.z;
    assert.ok(fx * ox + fz * oz > 0, `${type}: front faces outwards`);
    assert.ok(Math.abs(Math.cos(b.yaw - parcel.yaw) + 1) < 1e-3, `${type}: turned half round from the parcel`);
    for (const v of [...g.units.values()]) if (distance(v, b) < 2.5 && v.owner === 0) g.units.delete(v.id);
    reindex(g);
    const def = ACTION_BUILDINGS[type], unit = def.trains.find((k) => ACTION_UNITS[k] && !ACTION_UNITS[k].air);
    if (!unit) continue;
    const u = g.spawn(civ, unit, b, 1.2, true);
    assert.ok(u, `${type}: spawned`);
    // fb/unitexit (2026-12-28): the Barracks door sits where the model has it, on the block set back behind the centre
    // (lz -.016, was .02), so its first standing point is .16 further out than the centre, not .2
    assert.ok(distance(u, s) > distance(b, s) + .12, `${type}/${unit}: appears on the outer side (${distance(u, s).toFixed(2)} vs ${distance(b, s).toFixed(2)})`);
    const doors = FACILITY_DOORS[type].map(([x, z]) => g.buildingPoint(b, x, z));
    assert.ok(Math.min(...doors.map((d) => distance(d, u))) < b.radius + .45 + ACTION_UNITS[unit].radius, `${type}: at a door`);
    g.emerge(b, u);
    assert.ok(u.goal && distance(u.goal, s) > distance(u, s), `${type}: walks on outwards to its assembly point`);
  }
});

test('economy facilities still face the hub', () => {
  const g = create(), civ = g.civs[0], s = home(g);
  civ.res = { materials: 1e6, energy: 1e6 };
  const b = addFacility(g, civ, s, 'depot', openSlots(g, s)[0], { instant: true });
  assert.ok(Math.sin(b.yaw) * (b.x - s.x) + Math.cos(b.yaw) * (b.z - s.z) < 0);
});
