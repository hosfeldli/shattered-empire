// aabal (2026-12-28). User: "Should anti-air counter bombers harder, for example with more range against them? Yes, AA
// should still win 50%". AA missile launchers can reach bomberReach further against a bomber (weapons.js BOMBER_REACH, 0 for
// now), and only against a bomber: helicopters, jets and the Warthog are engaged at the normal range. Equal-value numbers: tools/counter-matrix.mjs
// (docs/feedback/2026-12-28b/progress/aabal.md).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { WEAPONS, BOMBER_REACH } = await import('../server/sim/weapons.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');

const create = (seed = 43) => new ActionGame({ id: 'aabal' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');

// launches by a lone mobile AA at an aircraft held (each tick) at `dist` from it, over `ticks`
function launchesAt(type, dist, ticks = 80) {
  const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
  for (const b of [...g.buildings.values()]) if (b.type !== 'town') g.removeBuilding?.(b);
  const aa = g.spawn(g.civs[1], 'air_defense', enemy, 1.5);
  aa.hp = aa.maxHp = 50000; aa.goal = null; aa.path = [];
  const plane = g.spawn(g.civs[0], type, hq, 1.2);
  plane.hp = plane.maxHp = 50000; plane.stance = 'holdFire';
  let dx = hq.x - aa.x, dz = hq.z - aa.z; const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
  const px = aa.x + dx * dist, pz = aa.z + dz * dist;
  assert.ok(tileAt(px, pz) >= 0, 'the aircraft is over the map');
  let n = 0;
  for (let i = 0; i < ticks; i++) {
    plane.x = px; plane.z = pz; plane.tile = tileAt(px, pz); plane.grounded = false; plane.altitude = 1.4; plane.goal = null; plane.path = [];
    plane.fuel = ACTION_UNITS[type].fuel || plane.fuel;
    g.tick();
    for (const e of g.events.splice(0)) if (e.k === 'launch' && e.s === aa.id && e.t === plane.id) n++;
    g.outbox.length = 0;
  }
  return n;
}

test('the bomber reach is carried by the AA missile launchers only (0 for now: AA already wins at equal value)', () => {
  assert.equal(BOMBER_REACH, 0, 'off (see weapons.js: equal-value AA already beats bombers in tools/counter-matrix.mjs)');
  assert.equal(WEAPONS.flak.bomberReach, BOMBER_REACH);
  assert.equal(WEAPONS.airburst.bomberReach, BOMBER_REACH);
  for (const k of Object.keys(WEAPONS)) if (k !== 'flak' && k !== 'airburst') assert.ok(!WEAPONS[k].bomberReach, `${k}: no bomber reach`);
});

test('with a bomber reach, a mobile AA engages a bomber beyond its normal range, but not a jet or a helicopter there', () => {
  const REACH = 1.6, keep = WEAPONS.flak.bomberReach;
  WEAPONS.flak.bomberReach = REACH;
  try {
    const base = ACTION_UNITS.air_defense.range;
    const d = base + .45 + REACH * .6;   // past the normal reach (and its .45 acquisition margin), inside the bomber reach
    assert.ok(launchesAt('bomber', d) >= 1, 'the bomber is engaged at ' + d.toFixed(2));
    assert.equal(launchesAt('jet_fighter', d), 0, 'a jet at the same distance is not');
    assert.equal(launchesAt('helicopter', d), 0, 'nor a helicopter');
    assert.ok(launchesAt('jet_fighter', base - .5) >= 1, 'a jet inside the normal range still is');
  } finally { WEAPONS.flak.bomberReach = keep; }
  assert.equal(launchesAt('bomber', ACTION_UNITS.air_defense.range + .45 + REACH * .6), 0, 'without it, the bomber at that distance is not engaged');
});
