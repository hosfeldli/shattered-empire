// fb/bombchevron (2026-12-29): the bomb-run captures stage two of the player's bombers on Strike orders beside the Black
// Tide's first gate lane on a Blight lane map (devBombRunScenario, dev battle 'fbbombrun'): one run over flat ground, one
// over the steepest slope near the gate. They must keep circling with their runs planned and never drop a bomb, and the
// Tide must stay in its preparation phase, for the whole capture. Dev staging only.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');

test('fbbombrun stages a flat and a hilly bomb run by the gate lane that never release', () => {
  const slots = [{ human: true, name: 'P' }, { human: false, difficulty: 'normal' }];
  const g = new ActionGame({ id: 'bombrun', seed: 3, style: 'pangaea', objective: 'horde', teamSize: 2, slots, map: 'hollow_vale', sandbox: true });
  g.sandbox = true;
  const r = g.stageScenario('fbbombrun');
  assert.ok(!r.error, r.error);
  const fb = r.reply.scenario.fb;
  assert.ok(fb.gate && Number.isFinite(fb.gate.x) && Number.isFinite(fb.gate.z), 'the gate lane is reported');
  assert.deepEqual(fb.runs.map((x) => x.kind), ['flat', 'hill']);
  const [flat, hill] = fb.runs;
  assert.ok(hill.range > flat.range, `the hill run crosses more relief (${hill.range} vs ${flat.range})`);
  let drops = 0;
  for (let i = 0; i < 20 * 40; i++) {
    g.tick(0.05);
    for (const run of fb.runs) {
      const u = g.units.get(run.id);
      assert.ok(u, 'the bomber stays alive');
      drops = Math.max(drops, u.run?.drop || 0);
    }
  }
  for (const run of fb.runs) {
    const u = g.units.get(run.id);
    assert.equal(u.airOrder?.kind, 'strike', 'still on its strike order');
    assert.ok(u.run, 'its run is planned (the client draws it)');
    assert.ok(Math.abs(u.run.h - run.h) < 1e-6, 'along the staged heading');
  }
  assert.equal(drops, 0, 'no bombs released');
  assert.ok(g.horde.phaseEnd > g.time + 600, 'the Tide is held in its preparation');
});
