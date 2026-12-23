// fb/readable (2026-12-23, user: "The upgrade icons don't sync up" / "the upgrade icons on buildings need to be done
// correctly as well"): what the client draws for upgrades (the menu's line levels from b.ug, the research bar from rs,
// the kit on each unit from extra[7], a facility's level badge from lv) must follow the real upgrade state: for units
// built before, during and after a line's research, after a building level upgrade, after save and restore, and never
// for a unit that has changed hands.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots, productionStep } = await import('../server/sim/actionBases.js');
const { lineMods, stampUnit, ugOf, kitBits } = await import('../server/sim/actionUnitUpgrades.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = (seed = 41) => new ActionGame({ id: 'rus-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const rich = (g, age = 3) => { for (const c of g.civs) { c.res = { materials: 1e6, energy: 1e6 }; c.age = age; } };
const view = (g, civ = 0) => ({ vis: g.civs[civ].visible, god: true });
const wireBuilding = (g, id, civ = 0) => g.econSnapshot(g.civs[civ], view(g, civ)).buildings.find((x) => x.id === id);
const wireKit = (g, id, civ = 0) => g.unitSnapshot(g.civs[civ], view(g, civ)).units.find((r) => r[0] === id)?.[20]?.[7];
const finishResearch = (g, b) => { for (let i = 0; i < 400 && b.upg; i++) productionStep(g, 3); assert.equal(b.upg, null, 'the research finished'); };

function works(g) {
  const civ = g.civs[0], site = g.sites.find((s) => s.owner === 0 && s.hq);
  return addFacility(g, civ, site, 'motor_works', openSlots(g, site)[0], { instant: true });
}

test('unit kit, the wire levels and the research bar agree with the lines bought, for units built before and after', () => {
  const g = create(); rich(g);
  const civ = g.civs[0], a = works(g);
  const before = g.spawn(civ, 'tank', a, 1.5); stampUnit(g, before, a);
  assert.equal(kitBits(before), 0);
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank', line: 0 }).error);
  productionStep(g, 3);
  const mid = wireBuilding(g, a.id);
  assert.deepEqual(mid.rs.slice(0, 3), ['unit', 'tank', 1], 'the research bar names the line and level in progress');
  assert.equal(mid.rs[4], 0, 'line 0');
  assert.ok(!mid.ug?.tank?.[0], 'nothing owned until the research finishes');
  finishResearch(g, a);
  const after = g.spawn(civ, 'tank', a, 1.7); stampUnit(g, after, a);
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank', line: 2 }).error);
  finishResearch(g, a);
  const want = lineMods(ACTION_UNITS.tank, ugOf(a, 'tank')).kit;
  assert.ok(want > 0);
  const w = wireBuilding(g, a.id);
  assert.deepEqual(w.ug.tank, [1, 0, 1, 0], 'the menu levels (b.ug on the wire)');
  assert.equal(w.rs, undefined, 'no research bar once done');
  for (const u of [before, after]) {
    assert.equal(kitBits(u), want, 'restamped or stamped from the building');
    assert.equal(wireKit(g, u.id), want, 'the unit record carries the same kit');
  }
});

test('save and restore keeps the lines, the kit on living units and the building level', () => {
  const g = create(); rich(g);
  const civ = g.civs[0], a = works(g);
  const tank = g.spawn(civ, 'tank', a, 1.5); stampUnit(g, tank, a);
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank', line: 1 }).error);
  finishResearch(g, a);
  assert.ok(!g.command(0, { c: 'upgradeBuilding', id: a.id }).error);
  for (let i = 0; i < 4000 && a.project; i++) g.tick();
  assert.equal(a.level, 2, 'the level upgrade finished');
  assert.equal(wireBuilding(g, a.id).lv, 2, 'the badge level on the wire');
  // research in flight at the save
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank', line: 3 }).error);
  productionStep(g, 3);
  const kit = kitBits(tank), rs = wireBuilding(g, a.id).rs;
  const g2 = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  const b2 = g2.buildings.get(a.id);
  const w2 = wireBuilding(g2, a.id);
  assert.equal(w2.lv, 2);
  assert.deepEqual(w2.ug.tank, [0, 1, 0, 0]);
  assert.deepEqual(w2.rs.slice(0, 3), rs.slice(0, 3), 'the research in progress survives');
  assert.equal(kitBits(g2.units.get(tank.id)), kit);
  assert.equal(wireKit(g2, tank.id), kit);
  finishResearch(g2, b2);
  assert.equal(kitBits(g2.units.get(tank.id)), lineMods(ACTION_UNITS.tank, [0, 1, 0, 1]).kit, 'restamped after the restore');
});

test('a unit that changed hands keeps its kit when its former building finishes a line', () => {
  const g = create(); rich(g);
  const civ = g.civs[0], a = works(g);
  const tank = g.spawn(civ, 'tank', a, 1.5); stampUnit(g, tank, a);
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank', line: 0 }).error);
  tank.owner = 1;   // handed to an heir (hordeAllies) or otherwise taken over
  finishResearch(g, a);
  assert.equal(kitBits(tank), 0, 'not restamped by another civ\'s building');
  const g2 = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(kitBits(g2.units.get(tank.id)), 0, 'nor by the restore');
});
