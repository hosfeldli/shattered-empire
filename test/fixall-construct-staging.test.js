// fixall (2026-12-26): the construction captures stage turrets with their guns being craned on (80-94 %): a field turret at
// 87 % and perimeter turrets on the base's defence slots at 55 % and 86 %. Dev staging only (devFeedbackScenario 'fbconstruct').
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { stageConstruct } = await import('../server/sim/devFeedbackScenario.js');

test('fbconstruct stages turrets mid-crane: a field turret at 87 % and slot turrets at 55 % and 86 %', () => {
  const g = new ActionGame({ id: 'cons', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const r = stageConstruct(g);
  assert.ok(!r.error, r.error);
  const defs = r.reply.scenario.fb.defences;
  const at = (type, progress) => defs.find((d) => d.type === type && d.progress === progress);
  assert.ok(at('turret', 87), 'a field turret at 87 %');
  for (const p of [55, 86]) {
    const d = at('city_turret', p);
    assert.ok(d, `a slot turret at ${p} %`);
    const b = g.buildings.get(d.id);
    assert.ok(b && Number.isFinite(b.x) && Number.isFinite(b.z), 'placed on its slot');
  }
});
