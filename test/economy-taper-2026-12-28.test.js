// baseui (2026-12-28b, server/sim/economyTaper.js; the user: "Have additional resource buildings' effectiveness and
// production taper down as you build more"): per player and kind, the i-th processor or generator yields 0.85^i of a
// full one (floor 40 %); the AI stops building a kind once the next would yield under half.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots, productionStep } = await import('../server/sim/actionBases.js');
const { taperAt, taperAverage, taperInfo, taperSum } = await import('../server/sim/economyTaper.js');
const { TAPER_FLOOR, worthBuilding } = await import('../server/sim/actionAIEconomy.js');

const create = () => new ActionGame({ id: 'taper', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const DEPOT = ACTION_BUILDINGS.depot.materials, PLANT = ACTION_BUILDINGS.power_plant.energy;
function add(g, owner, type) {
  const s = g.sites[owner];
  s.tier = 3;
  const slot = openSlots(g, s)[0];
  assert.ok(slot != null, 'a free ring site');
  return addFacility(g, g.civs[owner], s, type, slot, { instant: true });
}
const rate = (g, owner, res) => { productionStep(g, .1); return g.civs[owner].rates[res]; };

test('the curve: 100 %, 85 %, 72 %, ... never under the floor', () => {
  assert.equal(taperAt('depot', 0), 1);
  assert.ok(Math.abs(taperAt('depot', 1) - .85) < 1e-9);
  assert.ok(Math.abs(taperAt('depot', 2) - .7225) < 1e-9);
  for (let i = 1; i < 30; i++) assert.ok(taperAt('depot', i) <= taperAt('depot', i - 1) && taperAt('depot', i) >= ACTION_BUILDINGS.depot.taper.floor - 1e-9);
  assert.equal(taperAt('depot', 25), ACTION_BUILDINGS.depot.taper.floor);
  assert.equal(taperAt('barracks', 5), 1, 'untapered kinds yield in full');
  assert.equal(taperAverage('depot', 1), 1);
  assert.ok(Math.abs(taperAverage('depot', 3) - taperSum('depot', 3) / 3) < 1e-9);
});

test('each further processor adds less income, and the player rate matches the curve', () => {
  const g = create();
  const r0 = rate(g, 0, 'materials');
  let prev = r0;
  for (let n = 0; n < 6; n++) {
    add(g, 0, 'depot');
    const r = rate(g, 0, 'materials');
    assert.ok(Math.abs(r - prev - DEPOT * taperAt('depot', n)) < 1e-6, `processor ${n + 1} adds ${taperAt('depot', n)}`);
    prev = r;
  }
  assert.ok(Math.abs(prev - r0 - DEPOT * taperSum('depot', 6)) < 1e-6);
  const info = taperInfo(g, 0, 'depot');
  assert.equal(info.count, 6);
  assert.ok(Math.abs(info.each - taperAverage('depot', 6)) < 1e-9 && Math.abs(info.next - taperAt('depot', 6)) < 1e-9);
  assert.ok(Math.abs(info.rate - DEPOT * taperSum('depot', 6)) < 1e-6);
});

test('levels still add +40 %, before the taper', () => {
  const g = create();
  const r0 = rate(g, 0, 'materials');
  const a = add(g, 0, 'depot'); add(g, 0, 'depot');
  a.level = 2;
  const r = rate(g, 0, 'materials');
  assert.ok(Math.abs(r - r0 - DEPOT * 2.4 * taperAverage('depot', 2)) < 1e-6);
});

test('the taper is per player and per kind', () => {
  const g = create();
  const m1 = rate(g, 1, 'materials'), e0 = rate(g, 0, 'energy');
  for (let i = 0; i < 4; i++) add(g, 0, 'depot');
  add(g, 1, 'depot');
  assert.ok(Math.abs(rate(g, 1, 'materials') - m1 - DEPOT) < 1e-6, "another player's processors do not lower yours");
  add(g, 0, 'power_plant');
  assert.ok(Math.abs(rate(g, 0, 'energy') - e0 - PLANT) < 1e-6, 'the first generator yields in full beside four processors');
});

test('buildings under construction do not count', () => {
  const g = create(), s = g.sites[0];
  s.tier = 3;
  addFacility(g, g.civs[0], s, 'depot', openSlots(g, s)[0], { instant: true });
  const r = rate(g, 0, 'materials');
  addFacility(g, g.civs[0], s, 'depot', openSlots(g, s)[0]);
  assert.ok(Math.abs(rate(g, 0, 'materials') - r) < 1e-6);
  assert.equal(taperInfo(g, 0, 'depot').count, 1);
});

test('the AI stops building a kind past the useful point', () => {
  const g = create(), civ = g.civs[0];
  let n = 0;
  while (worthBuilding(g, civ, 'depot')) { add(g, 0, 'depot'); n++; assert.ok(n < 10); }
  assert.ok(taperAt('depot', n) < TAPER_FLOOR && taperAt('depot', n - 1) >= TAPER_FLOOR);
  assert.equal(n, 5, 'five processors at the 0.85 decay');
  assert.ok(worthBuilding(g, civ, 'power_plant'), 'generators are counted on their own');
  assert.ok(worthBuilding(g, civ, 'barracks'));
});

test('the client gets the taper with the definitions', () => {
  const g = create();
  assert.deepEqual(g.defs.BUILDINGS.depot.taper, ACTION_BUILDINGS.depot.taper);
  assert.ok(g.defs.BUILDINGS.power_plant.taper);
  assert.equal(g.defs.BUILDINGS.town.taper, undefined, "the headquarters' own income does not taper");
});
