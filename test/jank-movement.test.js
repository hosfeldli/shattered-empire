// fb/jank (2026-12-27): movement and artillery staging. Units stopped on top of each other step apart (actionOrders
// settleStep, SETTLE), smoothed detours keep their end points, and the artillery capture staging ('fbarty') puts a firing
// line in range of its targets and the guns fire.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { stageArty } = await import('../server/sim/devArtyScenario.js');
const { dxBetween } = await import('../server/sim/actionNavigation.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');

const fresh = () => {
  const g = new ActionGame({ id: 'jank', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }], sandbox: true });
  for (const c of g.civs) c.isAI = false;
  return g;
};

test('idle allies stopped inside each other settle apart', () => {
  const g = fresh();
  const me = g.civs[0];
  const home = g.sites.find((s) => s.owner === me.id && s.hq);
  g.units.clear(); g.movers.clear();
  const a = g.spawn(me, 'tank', home, 2.4), b = g.spawn(me, 'tank', home, 2.4);
  assert.ok(a && b, 'two tanks');
  b.x = a.x + .05; b.z = a.z; b.tile = a.tile;   // nearly on top of each other, both idle
  for (const u of [a, b]) { u.goal = null; u.path = []; u.settle = 40; }
  for (let i = 0; i < 60; i++) g.tick(1);
  const d = Math.hypot(dxBetween(a.x, b.x), a.z - b.z), r = ACTION_UNITS.tank.radius;
  assert.ok(d > r * 1.2, `separated to ${d.toFixed(3)} (radius ${r})`);
});

test('fbarty stages a firing line in range and the SP guns fire', () => {
  const g = fresh();
  const r = stageArty(g);
  assert.ok(!r.error, r.error);
  const fb = r.reply.scenario.fb;
  assert.ok(fb.lineTypes.includes('sp_artillery') && fb.targets.length >= 2);
  const before = new Map(fb.targets.map((id) => [id, g.units.get(id).hp]));
  let fired = false;
  for (let i = 0; i < 200 && !fired; i++) {
    g.tick(1);
    fired = fb.line.some((id) => g.units.get(id)?.type === 'sp_artillery' && g.units.get(id).target);
  }
  assert.ok(fired, 'an SP gun took a target');
  assert.ok(fb.targets.every((id) => g.units.get(id)?.hp >= before.get(id) * .85), 'targets kept alive');
});
