// daynight (2026-12-23): the day-night cycle rides the server's match clock (defs.DAY_CYCLE), is absent in Blight
// matches and tutorials, starts in the morning and survives a save and restore (the clock is game.time).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const { DAY_CYCLE, dayCycleOf, timeOfDayAt } = await import('../server/sim/dayCycle.js');

test('a normal match sends the 20-minute cycle; night is a quarter of the daytime', () => {
  const g = new ActionGame({ id: 'dn', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const wire = JSON.parse(JSON.stringify(g.defs));
  assert.deepEqual(wire.DAY_CYCLE, { period: 1200, day: 960, start: 90 });
  assert.equal((DAY_CYCLE.period - DAY_CYCLE.day) / DAY_CYCLE.day, .25);
});

test('Blight matches and tutorials keep no cycle (the Blight has its own scripted nights)', () => {
  const b = new ActionGame({ id: 'dnb', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999 });
  assert.equal(JSON.parse(JSON.stringify(b.defs)).DAY_CYCLE, null);
  assert.equal(dayCycleOf({ scenario: 'domination', tutorial: true }), null);
});

test('a match starts in the morning, and the phases come round in order', () => {
  assert.equal(timeOfDayAt(0).phase, 'day');
  assert.ok(timeOfDayAt(0).seconds < 120, 'the first minutes are the morning, just after dawn');
  const seen = [];
  for (let t = 0; t < 1200; t += 10) { const p = timeOfDayAt(t).phase; if (seen.at(-1) !== p) seen.push(p); }
  assert.deepEqual(seen, ['day', 'dusk', 'night', 'dawn', 'day']);
  assert.equal(timeOfDayAt(1200).seconds, timeOfDayAt(0).seconds);
});

test('the hour survives a save and restore (it is the saved match clock)', () => {
  const g = new ActionGame({ id: 'dnr', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  g.time = 1000;
  const restored = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(restored.time, 1000);
  assert.deepEqual(timeOfDayAt(restored.time), timeOfDayAt(1000));
  assert.deepEqual(JSON.parse(JSON.stringify(restored.defs)).DAY_CYCLE, DAY_CYCLE);
});
