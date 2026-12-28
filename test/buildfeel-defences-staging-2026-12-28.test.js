// fb/buildfeel (2026-12-28): the defence-visuals captures stage every defence on one field (devDefencesScenario, reached
// through 'fbconstruct' with SE_FB_DEFENCES=1): slot turrets on each path, field defences intact and damaged in three
// bands, some under construction, a slot turret about to complete, and a trench line. Dev staging only.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { stageDefences } = await import('../server/sim/devDefencesScenario.js');

test('fbconstruct (defences variant) stages every defence, its damage bands and a finishing turret', () => {
  const g = new ActionGame({ id: 'bfeel', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const r = stageDefences(g);
  assert.ok(!r.error, r.error);
  const fb = r.reply.scenario.fb;
  assert.equal(r.reply.scenario.name, 'fbconstruct', 'the construct capture group frames it');
  const label = (t) => fb.defences.find((d) => d.type === t);
  for (const t of ['city_turret_mg', 'city_turret_aa', 'city_turret_flame', 'city_turret_av', 'guard_post', 'bunker', 'turret', 'aa_battery', 'artillery_post'])
    assert.ok(label(t), `${t} staged`);
  const hp = (t) => { const b = g.buildings.get(label(t).id); return b.hp / b.maxHp; };
  assert.ok(hp('bunker_chipped') >= .6 && hp('bunker_chipped') < .85, 'chipped band');
  assert.ok(hp('turret_breached') >= .35 && hp('turret_breached') < .6, 'breached band');
  assert.ok(hp('guard_post_wrecked') < .35, 'wrecked band');
  assert.equal(g.buildings.get(label('city_turret_aa').id).path, 'aa');
  assert.ok(fb.defences.some((d) => d.progress < 100), 'some under construction');
  assert.ok(fb.defences.some((d) => d.type === 'trench_line'), 'a trench line');
  const finish = fb.sites.find((s) => s.finisher);
  assert.ok(finish, 'a slot turret finishing');
  for (let i = 0; i < 400 && !g.buildings.get(finish.id).done; i++) g.tick();
  assert.ok(g.buildings.get(finish.id).done, 'it completes during the capture');
});
