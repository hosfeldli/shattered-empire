// Feedback pass 2026-12-18, rules lane (docs/feedback/2026-12-18/PLAN.md): R46 engineers and the troop limit, and the
// later rules items appended below.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { armyCapacity } = await import('../server/sim/actionBases.js');

const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const game = (seed = 41) => new ActionGame({ id: 'rules-fb', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });

test('R46: engineers do not count towards the troop limit', () => {
  assert.equal(ACTION_UNITS.engineer.capacity, 0);
  const g = game(), civ = g.civs[0], hq = hqOf(g, 0);
  g.units.clear();
  const before = armyCapacity(g, civ).used;
  for (let i = 0; i < 6; i++) g.spawn(civ, 'engineer', hq, hq.radius + .4);   // even without the auto flag
  assert.equal(armyCapacity(g, civ).used, before);
  g.spawn(civ, 'rifle_squad', hq, hq.radius + .4);
  assert.ok(armyCapacity(g, civ).used > before, 'other troops still count');
});
