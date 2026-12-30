// fb/bombchevron (2026-12-29): the bomb-run captures stage two of the player's bombers on Strike orders beside the Black
// Tide's first gate lane on a Blight lane map (devBombRunScenario, dev battle 'fbbombrun'): one run over flat ground, one
// over the steepest slope on the lane's other side. They must keep circling with their runs planned and never drop a bomb, and the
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
  // both beside the drawn lane (its last 10 units into the gate, 3.2 wide), clear of it, on opposite sides
  const beside = fb.runs.map((x) => {
    const dx = x.x - fb.gate.x, dz = x.z - fb.gate.z;
    return { along: dx * fb.gate.ux + dz * fb.gate.uz, across: dx * fb.gate.uz - dz * fb.gate.ux };
  });
  for (const b of beside) {
    assert.ok(b.along <= 0 && b.along >= -10.5, `beside the drawn lane (along ${b.along.toFixed(2)})`);
    assert.ok(Math.abs(b.across) >= 2.9 && Math.abs(b.across) <= 6.6, `clear of the lane (across ${b.across.toFixed(2)})`);
  }
  assert.ok(Math.sign(beside[0].across) !== Math.sign(beside[1].across), 'one run each side of the lane');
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
