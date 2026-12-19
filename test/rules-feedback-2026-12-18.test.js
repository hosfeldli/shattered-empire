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

// R31 (user: "drones ... cheaper units ... produce a ton and then they go and explode themselves ... very weak to anti-air")
test('R31: one-way drones come in flights of five, cheap, fragile to AA, and blow themselves up on their target', async () => {
  const { addFacility, openSlots } = await import('../server/sim/actionBases.js');
  const d = ACTION_UNITS.oneway_drone;
  assert.equal(d.batch, 5);
  assert.ok(d.kamikaze && d.aaVulnerable >= 3);
  assert.ok(d.cost.materials / d.batch <= 50 && d.cost.energy / d.batch <= 30, 'about 45 / 25 a drone');
  const g = game(), civ = g.civs[0], hq = hqOf(g, 0), site = g.siteById.get(hq.site);
  civ.age = 2; site.tier = 3; civ.res = { materials: 5000, energy: 5000 };
  const lab = addFacility(g, civ, site, 'advanced_lab', openSlots(g, site)[0], { instant: true });
  g.units.clear();
  const before = armyCapacity(g, civ).used;
  assert.ok(!g.command(0, { c: 'train', id: lab.id, type: 'oneway_drone', count: 1 }).error);
  for (let i = 0; i < 400 && ![...g.units.values()].some((u) => u.type === 'oneway_drone'); i++) { g.tick(); g.outbox.length = 0; }
  const flight = [...g.units.values()].filter((u) => u.type === 'oneway_drone');
  assert.equal(flight.length, 5, 'one item delivers a flight of five');
  assert.equal(armyCapacity(g, civ).used - before, 5 * d.capacity);
  // a drone next to an enemy tank dives in: the drone is gone and the tank is hurt
  const tank = g.spawn(g.civs[1], 'tank', { x: hq.x + 6, z: hq.z }, .1), hp0 = tank.hp;
  for (const c of g.civs) c.visible?.fill(1);
  const drone = flight[0];
  drone.x = tank.x - .2; drone.z = tank.z; drone.attack = tank.id;
  for (let i = 0; i < 40 && g.units.has(drone.id); i++) { g.tick(); g.outbox.length = 0; }
  for (let i = 0; i < 5; i++) { g.tick(); g.outbox.length = 0; }
  assert.ok(!g.units.has(drone.id), 'the drone is spent');
  assert.ok(!g.units.has(tank.id) || tank.hp < hp0, 'its charge hit the tank');
});

// R30 (user: missile truck -> "a HIMARS-style launcher"): its rockets fly to where the target stood at launch (no lead),
// so a vehicle driving on escapes the blast, and a moving unit caught by it takes far less than a building would.
test('R30: HIMARS rockets aim at the launch-time point, hurt buildings hard and moving units little', async () => {
  const { WEAPONS } = await import('../server/sim/weapons.js');
  const { bombard } = await import('../server/sim/actionCombat.js');
  const w = WEAPONS.himars, def = ACTION_UNITS.missile_battery;
  assert.ok(w.arc && !w.guided, 'unguided, high arc');
  assert.ok(w.moving < .6 && def.antiBuilding > 1);
  const g = game(), hq = hqOf(g, 1);
  g.units.clear();
  const mb = g.spawn(g.civs[0], 'missile_battery', { x: hq.x - 2, z: hq.z - 8 }, .05);   // open ground north of the HQ (water lies west)
  const tank = g.spawn(g.civs[1], 'tank', { x: hq.x + 2, z: hq.z - 3 }, .05);
  tank.vx = .8; tank.vz = 0;
  bombard(g, mb, { x: tank.x, z: tank.z });
  const round = [...g.projectiles.values()].find((p) => p.shooter === mb.id);
  assert.ok(round, 'launched');
  assert.equal(round.weapon, 'himars');
  assert.ok(Math.abs(round.x - tank.x) < 1e-9 && Math.abs(round.z - tank.z) < 1e-9, 'no lead on the moving tank');
  assert.ok(round.arrive - g.time >= 2.2, 'a long, visible flight');
});
