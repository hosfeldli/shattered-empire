// Prone motion (2026-12-13, user: "The prone movement looks very silly right now, they are just sliding around at full
// speed"). Posture and pace must always agree: a squad lying prone never moves faster than a crawl; a prone squad given a
// move order (and not pinned) gets up and rushes; a pinned squad on the move stays down and crawls.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { POSTURE } = await import('../server/sim/behaviour.js');
const { INFANTRY } = await import('../server/sim/infantryBehaviour.js');
const { suppress } = await import('../server/sim/actionUpgrades.js');

const create = (id) => new ActionGame({ id, seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const clean = (g) => { g.units.clear(); g.projectiles.clear(); for (const c of g.civs) { c.visible.fill(1); c.detect?.fill(1); } };
const tick = (g) => { g.tick(); g.outbox.length = 0; };

// a lone rifle squad on open ground, and its full (calm) walking speed along the same order
function setup(id) {
  const g = create(id), s = g.sites[0];
  clean(g);
  // fb/citywalls: a little off the east axis, where a point site's centre (it blocks ground units now) lies on the line
  const u = g.spawn(g.civs[0], 'rifle_squad', { x: s.x + 3, z: s.z - 1.2 }, .05);
  assert.ok(u, 'spawned');
  return { g, u, dest: { x: u.x + 4, z: u.z } };
}
function calmSpeed() {
  const { g, u, dest } = setup('g-prone-ref');
  g.command(0, { c: 'move', units: [u.id], point: dest });
  let top = 0;
  for (let i = 0; i < 30; i++) { tick(g); top = Math.max(top, u.speed); }
  assert.ok(top > 0, 'the calm squad moved');
  return top;
}

test('a prone squad ordered to move gets up and rushes; it never lies flat faster than a crawl', () => {
  const full = calmSpeed();
  const { g, u, dest } = setup('g-prone-rise');
  // in contact and suppressed (not pinned), lying prone with the posture's hold still running
  u.lastCombat = g.time; suppress(u, g.time, 50);
  u.posture = POSTURE.PRONE; u.postureUntil = g.time + 1.5;
  g.command(0, { c: 'move', units: [u.id], point: dest });
  let rose = -1;
  for (let i = 0; i < 40; i++) {
    tick(g);
    if (u.posture === POSTURE.PRONE) assert.ok(u.speed <= full * INFANTRY.pace.crawl * 1.05, `prone at ${(u.speed / full).toFixed(2)} of full pace (tick ${i})`);
    if (u.posture === POSTURE.RUSH && rose < 0) rose = i;
  }
  assert.ok(rose >= 0 && rose <= 6, `got up and rushed within a behaviour think (tick ${rose})`);
});

test('a pinned squad on the move stays down and crawls at the crawl pace', () => {
  const full = calmSpeed();
  const { g, u, dest } = setup('g-prone-crawl');
  u.lastCombat = g.time;
  g.command(0, { c: 'move', units: [u.id], point: dest });
  let prone = 0, top = 0;
  for (let i = 0; i < 40; i++) {
    suppress(u, g.time, 100); u.lastCombat = g.time;
    tick(g);
    if (i < 6) continue;   // the first think puts it down
    if (u.posture === POSTURE.PRONE) { prone++; top = Math.max(top, u.speed); }
  }
  assert.ok(prone >= 30, `stayed prone (${prone} ticks)`);
  assert.ok(top > 0, 'it still crawls forward');
  assert.ok(top <= full * INFANTRY.pace.crawl * 1.05, `crawl at ${(top / full).toFixed(2)} of full pace`);
});

test('a squad that dives from a blast while moving gets up when the dive ends instead of lying prone at full pace', () => {
  const full = calmSpeed();
  const { g, u, dest } = setup('g-prone-dive');
  g.command(0, { c: 'move', units: [u.id], point: dest });
  for (let i = 0; i < 5; i++) tick(g);
  u.lastCombat = g.time; suppress(u, g.time, 20);
  u.posture = POSTURE.DIVE; u.postureUntil = g.time + INFANTRY.diveHold;
  let up = false;
  for (let i = 0; i < 40; i++) {
    tick(g);
    if (u.posture === POSTURE.DIVE) assert.ok(u.speed <= full * INFANTRY.pace.dive * 1.05, `diving at ${(u.speed / full).toFixed(2)}`);
    if (u.posture === POSTURE.PRONE) assert.ok(u.speed <= full * INFANTRY.pace.crawl * 1.05, `prone at ${(u.speed / full).toFixed(2)}`);
    if (u.posture === POSTURE.RUSH || u.posture === POSTURE.STAND) up = true;
  }
  assert.ok(up, 'up again and moving');
});

test('a blast dives only the squad it lands among; squads further off are shaken but stay up', async () => {
  const { onBlastNear } = await import('../server/sim/infantryBehaviour.js');
  const g = create('g-blast-reach'), s = g.sites[0];
  clean(g);
  const near = g.spawn(g.civs[0], 'rifle_squad', { x: s.x + 3, z: s.z }, .05);
  const off = g.spawn(g.civs[0], 'rifle_squad', { x: s.x + 3, z: s.z + 1.2 }, .05);
  assert.ok(near && off);
  const radius = .92, aim = { x: near.x + .3, z: near.z };   // a howitzer round (blast 1 x .92) .3 from the near squad
  for (const u of [near, off]) onBlastNear(g, u, aim, radius, null);
  assert.equal(near.posture, POSTURE.DIVE, 'the squad it landed among hits the dirt');
  assert.notEqual(off.posture, POSTURE.DIVE, 'a squad ~1.2 away does not');
  assert.ok(off.supp > 0, 'but it is suppressed');
  // one stray round does not lay a halted squad flat; a sustained barrage does
  off.lastCombat = g.time;
  for (let i = 0; i < 6; i++) tick(g);
  assert.notEqual(off.posture, POSTURE.PRONE, 'one round: still up');
});
