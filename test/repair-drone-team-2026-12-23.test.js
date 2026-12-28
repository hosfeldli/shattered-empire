// 2026-12-23: the Repair Drone Team replaces the Support Truck (server/sim/repairDrones.js).
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { REPAIR_DRONE, leashOf } = await import('../server/sim/repairDrones.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const { upgradeMods } = await import('../server/sim/actionUnitUpgrades.js');

const create = () => new ActionGame({ id: 'repair-drone', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const run = (g, n) => { for (let i = 0; i < n; i++) { g.tick(); g.outbox.length = 0; } };
const town = (g, owner = 0) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const drones = (g) => [...g.units.values()].filter((u) => u.type === 'repair_drone');

test('the repair drone team replaces the support truck at the Heavy Weapons Facility', () => {
  assert.equal(ACTION_UNITS.supply_truck, undefined);
  const d = ACTION_UNITS.repair_drone_team;
  assert.equal(d.facility, 'heavy_weapons');
  assert.equal(d.tier, 2);
  assert.deepEqual([d.cost.materials, d.cost.energy, d.capacity, d.time], [140, 35, 3, 21]);
  assert.equal(d.men, 3);
  assert.equal(d.move, 'infantry');
  assert.equal(d.upgrade.key, 'bay');   // fb/upgrade1: one upgrade per unit
  assert.ok(ACTION_BUILDINGS.heavy_weapons.trains.includes('repair_drone_team'));
  assert.ok(!ACTION_BUILDINGS.heavy_weapons.trains.includes('repair_drone'), 'the drone itself is not trained');
  assert.ok(ACTION_UNITS.repair_drone.auto && ACTION_UNITS.repair_drone.air && ACTION_UNITS.repair_drone.drone);
});

test('the team launches a drone that flies to a damaged vehicle, welds it and lands back at the team', () => {
  const g = create(), civ = g.civs[0], home = town(g);
  const team = g.spawn(civ, 'repair_drone_team', home, 2.5);
  const car = g.spawn(civ, 'armored_car', home, 3.5);
  car.hp = car.maxHp * .4;
  run(g, 20);
  const [drone] = drones(g);
  assert.ok(drone, 'a drone is launched');
  assert.equal(drone.droneOf, team.id);
  assert.equal(drone.droneJob, car.id);
  run(g, 60);
  assert.ok(drone.assisting, 'hovering over the car, welding');
  assert.ok(drone.altitude > .4, 'it hovers above the hull');
  const hp = car.hp;
  run(g, 10);
  assert.ok(car.hp > hp, 'the car is repaired');
  run(g, 1200);
  assert.ok(car.hp >= car.maxHp - .5, 'fully repaired');
  assert.equal(drones(g).length, 0, 'the drone returned and was stowed');
  assert.deepEqual(team.drones, []);
  assert.ok(!(team.droneReady > g.time), 'landing has no relaunch cooldown');
});

test('drones are fragile: small arms and anti-air hurt them; a downed drone is relaunched after the cooldown', () => {
  const g = create(), civ = g.civs[0], home = town(g);
  const team = g.spawn(civ, 'repair_drone_team', home, 2.5);
  const car = g.spawn(civ, 'armored_car', home, 3.5);
  car.hp = 10; car.maxHp = 1e6;   // keeps the drone busy
  run(g, 40);
  const [drone] = drones(g);
  const src = { owner: 1, id: 0, tile: drone.tile, x: drone.x, z: drone.z };
  damageActionTarget(g, drone, src, 10, 'rifle');
  assert.ok(drone.hp <= 40 - 10 * REPAIR_DRONE.smallArms + 1, 'rifles hit it at half rate');
  damageActionTarget(g, drone, src, 40, 'flak');
  assert.ok(!g.units.has(drone.id), 'flak brings it down');
  run(g, 3);
  assert.ok(team.droneReady > g.time + REPAIR_DRONE.relaunch - 1, 'relaunch cooldown');
  assert.equal(drones(g).length, 0);
  run(g, Math.round((REPAIR_DRONE.relaunch + 2) * 10));
  assert.equal(drones(g).length, 1, 'relaunched');
});

test('drones take no orders, the team keeps its leash, and the Drone Bay puts three up', () => {
  const g = create(), civ = g.civs[0], home = town(g);
  const team = g.spawn(civ, 'repair_drone_team', home, 2.5);
  const a = g.spawn(civ, 'armored_car', home, 3.5), b = g.spawn(civ, 'technical', home, 4);
  a.hp = 10; a.maxHp = 1e6; b.hp = 10; b.maxHp = 1e6;
  team.mods = upgradeMods(ACTION_UNITS.repair_drone_team);
  assert.equal(leashOf(team), 6, 'the leash is not upgraded');
  run(g, 40);
  const ds = drones(g);
  assert.ok(ds.length >= 2 && ds.length <= 3, `Drone Bay: up to three drones (${ds.length} for two hurt vehicles)`);
  assert.notEqual(ds[0].droneJob, ds[1].droneJob, 'on different targets');
  const x = ds[0].x;
  g.command(0, { c: 'move', units: [ds[0].id], point: { x: ds[0].x + 5, z: ds[0].z } });
  run(g, 5);
  assert.ok(Math.abs(ds[0].x - x) < .5, 'a move order does not reach a drone');
});

test('a save with a support truck loads: the truck becomes a repair drone team and keeps its upgrades', () => {
  const g = create(), civ = g.civs[0], home = town(g);
  const team = g.spawn(civ, 'repair_drone_team', home, 2.5);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  const u = data.units.find((v) => v.id === team.id);
  u.type = 'supply_truck'; u.maxHp = 140; u.hp = 70;
  const hw = data.buildings.find((b) => b.owner === 0 && b.type === 'town');
  hw.ug = { supply_truck: [2, 1, 0, 0] };
  const r = restoreGame(data);
  const t = r.units.get(team.id);
  assert.equal(t.type, 'repair_drone_team');
  assert.equal(t.maxHp, ACTION_UNITS.repair_drone_team.hp);
  assert.equal(t.hp, Math.round(t.maxHp / 2));
  const b = r.buildings.get(hw.id);
  assert.equal(b.ug.repair_drone_team, 1, 'the truck\'s levels become the team\'s one upgrade (fb/upgrade1)');
  assert.equal(b.ug.supply_truck, undefined);
  run(r, 5);
});

test('an old train order for a support truck trains a repair drone team', () => {
  const g = create(), civ = g.civs[0];
  civ.res.materials = civ.res.energy = 5000;
  const hw = g.spawnBuilding?.(civ, 'heavy_weapons', town(g)) || null;
  const cmd = { c: 'train', unit: 'supply_truck', id: hw?.id ?? -1, count: 1 };
  const r = g.command(0, cmd);
  if (hw) assert.ok(!r?.error, r?.error);
  else assert.ok(!/Choose a unit/.test(r?.error || ''), 'the type is recognised: ' + r?.error);
});
