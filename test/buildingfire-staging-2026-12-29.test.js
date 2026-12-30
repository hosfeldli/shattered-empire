// fb/buildingfire (2026-12-29): the building fire captures stage facilities burning at every damage band, one cycling
// through all of them, one left to burn down, and vehicle fires. Dev staging only (devBuildingFireScenario 'fbbldfire').
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { stageBuildingFire } = await import('../server/sim/devBuildingFireScenario.js');

test('fbbldfire stages burning facilities held at their damage bands and burning vehicles', () => {
  const g = new ActionGame({ id: 'bldfire', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const r = stageBuildingFire(g);
  assert.ok(!r.error, r.error);
  const fb = r.reply.scenario.fb;
  for (const [role, frac] of [['band1', .7], ['band2', .45], ['band3', .2]]) {
    const spot = fb[role];
    assert.ok(spot, `a ${role} building`);
    const b = g.buildings.get(spot.id);
    assert.ok(b && b.fire > 0, `${role} is burning`);
    assert.ok(Math.abs(b.hp / b.maxHp - frac) < .02, `${role} held near ${frac}`);
  }
  assert.ok(fb.cycle?.id && fb.doomed?.id, 'the cycling and the doomed building (roles, not the period)');
  assert.ok(fb.cyclePeriod > 0);
  assert.ok(Number.isFinite(fb.doomAfter) && fb.doomAfter > 0);
  assert.ok(fb.vehicles && fb.vehicles.burning, 'a burning tank');
});
