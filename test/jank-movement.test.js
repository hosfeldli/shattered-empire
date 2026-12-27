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

test('a chase the coarse router cannot reach is not retried from every stand-off spot, nor every few seconds', async () => {
  // telemetry, match 96d292: 2,552 of 4,321 combat routes failed in one 10-minute block, almost all 'coarse'
  const { chase } = await import('../server/sim/actionOrders.js');
  const g = fresh();
  const me = g.civs[0], foe = g.civs[1];
  const home = g.sites.find((s) => s.owner === me.id && s.hq);
  g.units.clear(); g.movers.clear();
  const u = g.spawn(me, 'rifle_squad', home, 2.4), t = g.spawn(foe, 'rifle_squad', home, 6);
  assert.ok(u && t, 'two squads');
  let calls = 0;
  g.nav.route = () => { calls++; g.nav.lastFail = 'coarse'; return null; };
  g.nav.mayRoute = () => true;
  const tx = t.x, range = ACTION_UNITS.rifle_squad.range || 3;
  for (let i = 0; i < 240; i++) {
    g.tickN++;
    t.x = tx + (i % 2 ? .8 : -.8);   // the target shuffles about inside its pocket
    chase(g, u, t, range);
  }
  assert.ok(calls >= 1 && calls <= 4, `${calls} routes in 24 s of chasing an unreachable target`);
});
