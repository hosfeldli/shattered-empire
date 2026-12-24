// bodycam2 (2026-12-23): body cam driving. The client's WASD goes out as short 'move' orders with drive: true through the
// normal command path; the server holds them to what a held key could ask for (own ground unit, one at a time, a short
// step, rate-limited) and stops the unit on release.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { unitMotion } = await import('../server/sim/actionOrders.js');
const { distance, tileAt } = await import('../server/sim/actionNavigation.js');

const create = () => new ActionGame({ id: 'bodycam-drive', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
function reindex(g) { g.movers.clear(); for (const u of g.units.values()) if (!ACTION_UNITS[u.type].air) g.movers.add(u); }
function place(g, owner, type, point) {
  const u = g.spawn(g.civs[owner], type, point, .5);
  assert.ok(u, `spawn ${type}`);
  u.x = point.x; u.z = point.z; u.tile = tileAt(u.x, u.z); reindex(g); return u;
}

test('a drive order moves your own unit a short step and stop halts it where it is', () => {
  const g = create(), s = g.sites.find((x) => x.slots && x.owner < 0); g.units.clear(); reindex(g);
  // fb/citywalls: beside the site's centre (an empty base site's centre blocks ground units now)
  const u = place(g, 0, 'rifle_squad', g.nav.nearest({ x: s.x + 1, z: s.z }, ACTION_UNITS.rifle_squad, 1)), origin = { x: u.x, z: u.z };
  const ahead = g.nav.nearest({ x: u.x + .3, z: u.z }, ACTION_UNITS[u.type], 1);
  assert.ok(ahead);
  const r = g.command(0, { c: 'move', units: [u.id], drive: true, point: ahead });
  assert.ok(!r.error, r.error);
  for (let i = 0; i < 12; i++) { g.tickN++; unitMotion(g); }
  assert.ok(distance(u, origin) > .02, 'the unit walks toward the drive point');
  assert.ok(!g.command(0, { c: 'move', units: [u.id], drive: true, stop: true }).error);
  const at = { x: u.x, z: u.z };
  for (let i = 0; i < 12; i++) { g.tickN++; unitMotion(g); }
  assert.ok(distance(u, at) < .01, 'released keys stop the unit');
});

test('drive orders are held to one own ground unit, a short step and a rate', () => {
  const g = create(), s = g.sites.find((x) => x.slots && x.owner < 0); g.units.clear(); reindex(g);
  const mine = place(g, 0, 'rifle_squad', s);
  const theirs = place(g, 1, 'rifle_squad', { x: s.x + .5, z: s.z });
  const near = { x: mine.x + .2, z: mine.z };
  // someone else's unit: ownedUnits drops it, so nothing is driven
  assert.equal(g.command(0, { c: 'move', units: [theirs.id], drive: true, point: { x: theirs.x + .2, z: theirs.z } }).code, 'drive_one');
  assert.ok(!theirs.goal, 'an enemy unit is never moved');
  // a far point is refused: one step is all a held key asks for
  assert.equal(g.command(0, { c: 'move', units: [mine.id], drive: true, point: { x: mine.x + 3, z: mine.z } }).code, 'drive_far');
  // two units at once are refused
  const second = place(g, 0, 'rifle_squad', { x: s.x - .5, z: s.z });
  assert.equal(g.command(0, { c: 'move', units: [mine.id, second.id], drive: true, point: near }).code, 'drive_one');
  // rate: a second order in the same instant is dropped
  assert.ok(!g.command(0, { c: 'move', units: [mine.id], drive: true, point: near }).error);
  assert.equal(g.command(0, { c: 'move', units: [mine.id], drive: true, point: { x: mine.x, z: mine.z + .2 } }).code, 'drive_rate');
});
