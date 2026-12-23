// fb/aiair (2026-12-23, user: "The AI also has an aversion to using air vehicles"; tools/ai-air-probe.mjs):
//  - a one-way drone is priced at its share of the flight (one item, five drones): at the whole flight's price each drone
//    weighed five times what it cost
//  - the airfield's air share counts the airfield's airframes only (the lab's drones have their own budget)
//  - wingShort: the wing well short of its share in an army of ten or more (the other facilities then save for it)
//  - the main base's airfield takes the fifth slot, the last of a Tier II base (unless enemy air brings guns first)
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { airPick, wingShort, AIR_WING } = await import('../server/sim/actionAIAir.js');
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');

const army = (types) => types.map((type, i) => ({ id: i + 1, type }));
const counter = (own) => (t) => own.filter((u) => u.type === t).length;
const ground = [...Array(8).fill('rifle_squad'), ...Array(4).fill('tank'), ...Array(3).fill('mech_infantry')];

test('lab drones do not fill the airfield\'s air share', () => {
  // ten one-way drones (two flights) used to count as 3500 of air value against an army of about 7500
  const own = army([...ground, ...Array(10).fill('oneway_drone')]);
  assert.equal(airPick(own, counter(own), 3), 'helicopter', 'the wing still grows beside the drones');
});

test('the lab\'s drone budget is unchanged by the per-drone price', () => {
  const own = army([...ground, 'recon_drone']);
  assert.equal(airPick(own, counter(own), 3, 'advanced_lab'), 'oneway_drone');
  const full = army([...ground, 'recon_drone', ...Array(5).fill('oneway_drone')]);
  assert.equal(airPick(full, counter(full), 3, 'advanced_lab'), null, 'one flight is the budget of this army (as before)');
  assert.ok(AIR_WING.drones < .05);
});

test('wingShort: well short of the share in an army of ten or more', () => {
  assert.equal(wingShort(army(ground), 2), true);
  assert.equal(wingShort(army(ground.slice(0, 8)), 2), false, 'a small army does not save for aircraft');
  assert.equal(wingShort(army(ground), 1), false, 'no air before Tier II');
  assert.equal(wingShort(army([...ground, 'helicopter', 'helicopter', 'fighter']), 2), false, 'near its share');
});

test('the main base puts up its airfield in the last Tier II slot', () => {
  const g = new ActionGame({ id: 'aiair', seed: 41, style: 'pangaea', slots: [{ human: false, personality: 'warlord' }, { human: true }] });
  const civ = g.civs[0], s = g.sites.find((x) => x.owner === 0 && x.hq);
  civ.res.materials = 20000; civ.res.energy = 8000;
  s.tier = 2; civ.age = Math.max(civ.age, 1);
  for (const type of ['depot', 'barracks', 'power_plant', 'motor_works']) addFacility(g, civ, s, type, openSlots(g, s)[0], { instant: true });
  assert.equal(openSlots(g, s).length, 1, 'one Tier II slot left');
  for (let i = 0; i < 600 && ![...g.buildings.values()].some((b) => b.site === s.id && ACTION_BUILDINGS[b.type] && b.type !== 'town' && !['depot', 'barracks', 'power_plant', 'motor_works'].includes(b.type) && !ACTION_BUILDINGS[b.type].field); i++) { g.tick(); g.outbox.length = 0; }
  const fifth = [...g.buildings.values()].find((b) => b.site === s.id && b.slot && !['depot', 'barracks', 'power_plant', 'motor_works', 'town'].includes(b.type));
  assert.equal(fifth?.type, 'airfield');
});
