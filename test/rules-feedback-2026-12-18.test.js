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

// R19 (user: "buff the electric production ... balance this out by making building new cities x2 expensive")
test('R19: more energy; each city held makes the next one 50% dearer', async () => {
  const { ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
  const { settlementCost, citiesHeld, CITY_PRICE_STEP } = await import('../server/sim/actionBases.js');
  assert.ok(Math.abs(ACTION_BUILDINGS.power_plant.energy * 60 - 110) < 1e-9);
  assert.ok(Math.abs(ACTION_BUILDINGS.town.energy * 60 - 20) < 1e-9);
  const g = game(), civ = g.civs[0], town = ACTION_BUILDINGS.town.cost;
  assert.equal(citiesHeld(g, civ), 1);
  assert.equal(settlementCost(g, civ, null).materials, Math.round(town.materials * (1 + CITY_PRICE_STEP) / 10) * 10);
  assert.equal(settlementCost(g, civ, null).energy, Math.round(town.energy * (1 + CITY_PRICE_STEP) / 10) * 10);
  const s = g.sites.find((v) => v.slots && v.owner < 0);
  s.owner = 0; civ.res = { materials: 9000, energy: 9000 };
  assert.ok(!g.command(0, { c: 'establish', site: s.id }).error);
  assert.equal(citiesHeld(g, civ), 2);
  assert.equal(settlementCost(g, civ, null).materials, town.materials * 2);
});
