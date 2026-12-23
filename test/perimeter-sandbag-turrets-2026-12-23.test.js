// Turret choice pass (2026-12-23; the user: "There are sandbag placements that never become turrets but are clickable,
// which is confusing"). The four perimeter sandbag positions (slots 1-4) now take a perimeter turret once their base is
// Tier II (command perimeterTurret); the new turret chooses its path like the two built-in turrets (slots 5-6).
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, PERIMETER_COST, PERIMETER_POST, PERIMETER_PATHS, actionDefinitions } = await import('../server/sim/actionDefinitions.js');
const { productionStep, sandbagTurretBlock, sandbagTurretSpot, onRoad } = await import('../server/sim/actionBases.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = (seed = 41) => new ActionGame({ id: 'sbt-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const rich = (g, age = 2) => { for (const c of g.civs) { c.res = { materials: 1e5, energy: 1e5 }; c.age = age; } };
const perimeter = (g, site) => [...g.buildings.values()].filter((b) => b.site === site.id && b.owner === site.owner && b.perimeterSlot)
  .sort((a, b) => a.perimeterSlot - b.perimeterSlot);
const fortified = () => {
  const g = create(); rich(g);
  const site = g.sites[0];
  assert.ok(!g.command(0, { c: 'baseDefenses', site: site.id }).error);
  productionStep(g, 30);
  return { g, site };
};

test('the perimeter is four sandbag positions (slots 1-4) and two turrets (slots 5-6)', () => {
  const { g, site } = fortified();
  const pieces = perimeter(g, site);
  assert.equal(pieces.length, 6);
  for (const b of pieces) assert.equal(b.type, b.perimeterSlot <= 4 ? 'barricade' : 'city_turret', `slot ${b.perimeterSlot}`);
  assert.ok(pieces.every((b) => b.done));
});

test('a sandbag position needs a Tier II base: the refusal says so, and the rule is in the ruleset', () => {
  const { g, site } = fortified();
  site.tier = 1;
  const bag = perimeter(g, site)[0];
  const r = g.command(0, { c: 'perimeterTurret', id: bag.id });
  assert.equal(r.code, 'tier');
  assert.match(r.error, /Tier II/);
  assert.equal(sandbagTurretBlock(g, g.civs[0], bag).code, 'tier');
  // the client reads the requirement, cost and time from the ruleset (the turret menu's tooltip)
  const rs = actionDefinitions({}).RULESET;
  assert.deepEqual(rs.perimeterPost, PERIMETER_POST);
  for (const p of Object.values(rs.perimeterPaths)) assert.ok(p.role && p.counters, 'every path names its role and what it counters');
  assert.ok(rs.perimeterGain.hp > 0 && rs.perimeterGain.attack > 0 && rs.perimeterGain.range > 0);
});

test('every sandbag position becomes a turret at Tier II, which keeps the slot and then chooses a path', () => {
  const { g, site } = fortified();
  site.tier = 2;
  const civ = g.civs[0];
  for (const bag of perimeter(g, site).filter((b) => b.type === 'barricade')) {
    assert.equal(sandbagTurretBlock(g, civ, bag), null, `slot ${bag.perimeterSlot} is usable`);
    const spot = sandbagTurretSpot(g, bag);
    assert.ok(spot && !onRoad(g, spot.x, spot.z, ACTION_BUILDINGS.city_turret.radius), 'a turret never stands on a road');
    const before = { ...civ.res }, slot = bag.perimeterSlot;
    const r = g.command(0, { c: 'perimeterTurret', id: bag.id });
    assert.ok(!r.error, r.error);
    assert.equal(before.materials - civ.res.materials, PERIMETER_POST.cost.materials);
    assert.equal(before.energy - civ.res.energy, PERIMETER_POST.cost.energy);
    assert.ok(!g.buildings.has(bag.id), 'the sandbags make way');
    const t = g.buildings.get(r.id);
    assert.equal(t.type, 'city_turret');
    assert.equal(t.perimeterSlot, slot);
    assert.equal(t.done, false);
  }
  productionStep(g, PERIMETER_POST.time + 2);
  const turrets = perimeter(g, site);
  assert.equal(turrets.length, 6, 'still six positions');
  assert.ok(turrets.every((b) => b.type === 'city_turret' && b.done));
  // the new turrets take a path and deepen it like the built-in ones
  const t = turrets[0];
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t.id, path: 'ai' }).error);
  productionStep(g, 25);
  assert.equal(t.path, 'ai');
  const res = { ...civ.res };
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t.id }).error);
  assert.equal(res.materials - civ.res.materials, PERIMETER_COST[1].materials);
  assert.ok(PERIMETER_PATHS.ai.levels.length === 3);
});

test('refusals: not yours, not a sandbag, busy, unaffordable; a sandbag without room is reported, never silently clickable', () => {
  const { g, site } = fortified();
  site.tier = 2;
  const [bag, bag2] = perimeter(g, site);
  assert.match(g.command(1, { c: 'perimeterTurret', id: bag.id }).error, /your perimeter sandbag/);
  const turret = perimeter(g, site).find((b) => b.type === 'city_turret');
  assert.match(g.command(0, { c: 'perimeterTurret', id: turret.id }).error, /sandbag/);
  bag.project = { kind: 'repair', left: 5, total: 5 };
  assert.equal(g.command(0, { c: 'perimeterTurret', id: bag.id }).code, 'busy');
  bag.project = null;
  g.civs[0].res = { materials: 10, energy: 0 };
  assert.equal(g.command(0, { c: 'perimeterTurret', id: bag2.id }).code, 'funds');
  assert.ok(g.buildings.has(bag2.id), 'nothing changes when refused');
  // the old era-upgrade refusal points at the new path
  assert.match(g.command(0, { c: 'upgradeBuilding', id: bag2.id }).error, /building a turret on it/);
});

test('a converted position survives save and restore', () => {
  const { g, site } = fortified();
  site.tier = 2;
  const bag = perimeter(g, site)[1];
  const { id } = g.command(0, { c: 'perimeterTurret', id: bag.id });
  productionStep(g, PERIMETER_POST.time + 2);
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  const t = back.buildings.get(id);
  assert.equal(t.type, 'city_turret');
  assert.equal(t.perimeterSlot, bag.perimeterSlot);
  assert.ok(t.done);
});

test('no perimeter sandbag position is unusable: on several maps every one finds room for a turret', () => {
  for (const seed of [3, 7, 19, 41, 58]) {
    const g = create(seed); rich(g);
    for (const site of g.sites.filter((s) => s.hq && s.owner >= 0)) {
      if (g.command(site.owner, { c: 'baseDefenses', site: site.id }).error) continue;
      productionStep(g, 30);
      site.tier = 2;
      for (const bag of perimeter(g, site).filter((b) => b.type === 'barricade'))
        assert.equal(sandbagTurretBlock(g, g.civs[site.owner], bag), null, `seed ${seed} site ${site.id} slot ${bag.perimeterSlot}`);
    }
  }
});

test('the AI rebuilds sandbags as turrets once its perimeter turrets have paths, two per base at most', async () => {
  const { aiUpgrades } = await import('../server/sim/actionAIUpgrades.js');
  const { g, site } = fortified();
  site.tier = 2;
  const civ = g.civs[0], turrets = () => perimeter(g, site).filter((b) => b.type === 'city_turret');
  let firstConversion = null;
  for (let i = 0; i < 80; i++) {
    aiUpgrades(g, civ, [site], [], [], {});
    if (firstConversion === null && turrets().length > 2) {
      firstConversion = i;
      assert.ok(turrets().filter((t) => t.perimeterSlot > 4).every((t) => t.path), 'the built-in turrets chose paths first');
    }
    productionStep(g, 30);
  }
  assert.ok(firstConversion !== null, 'a sandbag position became a turret');
  assert.equal(turrets().length, 4, 'two sandbag positions became turrets, no more');
  assert.equal(perimeter(g, site).length, 6);
  assert.ok(turrets().every((t) => t.path), 'the new turrets chose paths too');
});
