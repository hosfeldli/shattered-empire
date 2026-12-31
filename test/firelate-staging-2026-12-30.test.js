// fb/firelook (2026-12-30): the 'fbfirelate' capture staging lights its forest fire late in the match (SE_FB_FIRELATE seconds) so the
// client can film a front in an old match; 'fbflames' still lights its fires at once. Dev staging only.
import { test } from 'node:test';
import assert from 'node:assert/strict';

process.env.SE_FB_FIRELATE = '3';
const { ActionGame } = await import('../server/sim/actionGame.js');
const { stageFlames } = await import('../server/sim/devFeedbackScenario.js');
const game = (id) => new ActionGame({ id, seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }] });

test('fbfirelate lights the forest only once the match is old enough', () => {
  const g = game('firelate'), r = stageFlames(g, 'fbfirelate');
  assert.ok(!r.error, r.error);
  assert.equal(r.reply.scenario.name, 'fbfirelate');
  assert.equal(r.reply.scenario.fb.fireLate, 3);
  assert.ok(r.reply.scenario.fb.fire2, 'a stand to light');
  const lit = () => g.wildfire?.burn.size ?? 0;
  while (g.time < 2) g.tick(.05);
  assert.equal(lit(), 0, 'nothing burns yet');
  while (g.time < 4.5) g.tick(.05);
  assert.ok(lit() > 0, 'the fire is lit');
});

test('fbflames lights its forest fires at once', () => {
  const g = game('flames'), r = stageFlames(g);
  assert.ok(!r.error, r.error);
  assert.equal(r.reply.scenario.name, 'fbflames');
  assert.ok(g.wildfire.burn.size > 2);
});
