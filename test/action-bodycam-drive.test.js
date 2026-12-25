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

// trailer pass 3 (2026-12-24): the client aims each drive step from where it draws the vehicle, which trails the
// simulation (snapshot interpolation; 0.6 s in a capture). Steps aimed from there ended at or behind the vehicle, so it
// braked, stopped and pulled away again on every step. A step sent with its direction is laid out from the simulated
// position and the vehicle does not brake between steps.
function driveRun(type, withDir, lagTicks = 6, ticks = 36) {
  const g = create(), s = g.sites.find((x) => x.slots && x.owner < 0); g.units.clear(); reindex(g);
  const u = place(g, 0, type, g.nav.nearest({ x: s.x + 3, z: s.z + 3 }, ACTION_UNITS[type], 2));
  u.yaw = Math.PI / 2;
  const seen = [], steps = [];
  for (let i = 0; i < ticks; i++) {
    g.time = i * .1; seen.push({ x: u.x, z: u.z });
    const from = seen[Math.max(0, seen.length - 1 - lagTicks)];
    if (i % 3 === 0) {
      const cmd = { c: 'move', units: [u.id], drive: true, point: { x: from.x + .5, z: from.z } };
      if (withDir) cmd.dir = { x: 1, z: 0 };
      const r = g.command(0, cmd); assert.ok(!r.error, r.error);
    }
    const ox = u.x, oz = u.z; g.tickN++; unitMotion(g); steps.push(Math.hypot(u.x - ox, u.z - oz));
  }
  return { g, u, steps };
}

test('a driven vehicle rolls on between drive steps aimed from a lagging view (no stop-and-go)', () => {
  for (const type of ['scout_buggy', 'technical', 'armored_car', 'tank']) {
    const old = driveRun(type, false).steps.slice(10), now = driveRun(type, true).steps.slice(10);
    const top = Math.max(...now);
    assert.ok(Math.min(...old) < top * .5, `${type}: the lagging point-only steps surge and stall (the fault this guards)`);
    assert.ok(Math.min(...now) > top * .95, `${type}: steps with a direction keep a steady speed (${Math.min(...now).toFixed(3)} of ${top.toFixed(3)})`);
  }
});

test('a vehicle whose drive steps stop coming brakes to a halt, and a stop order still halts it', () => {
  const { g, u } = driveRun('scout_buggy', true, 6, 20);
  for (let i = 0; i < 30; i++) { g.time += .1; g.tickN++; unitMotion(g); }
  assert.ok(!u.speed && !u.path.length, 'it rolls out its last step and stops');
  const run = driveRun('scout_buggy', true, 6, 20);
  assert.ok(!run.g.command(0, { c: 'move', units: [run.u.id], drive: true, stop: true }).error);
  const at = { x: run.u.x, z: run.u.z };
  for (let i = 0; i < 6; i++) { run.g.time += .1; run.g.tickN++; unitMotion(run.g); }
  assert.ok(distance(run.u, at) < .01 && !run.u.driveUntil, 'the stop order halts it where it is');
});
