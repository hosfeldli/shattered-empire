// Ticket 3 (2026-11-20, docs/gameplay-overhaul/BASE_MENU_REWORK.md): militia and scout buggies at the headquarters,
// four units per production building, per-building unit upgrades with mechanics and kit, building levels with veterancy,
// engineers (3 / 5 / 8, upgrades, automatic repairs ranked by jobScore), perimeter turret paths, the centre turret,
// outposts as tiny bases, production in the order queued, old saves, determinism.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, ACTION_UNITS, KIT, PERIMETER_COST, REMOVED_PERIMETER_LEVELS, trainsAt } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots, productionStep } = await import('../server/sim/actionBases.js');
const { beginProduction, runProduction } = await import('../server/sim/actionProduction.js');
const { jobScore } = await import('../server/sim/actionEngineers.js');
const { incoming, stampUnit, structureDef } = await import('../server/sim/actionUnitUpgrades.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');

const create = (seed = 41) => new ActionGame({ id: 'bmr-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const rich = (g, age = 2) => { for (const c of g.civs) { c.res = { materials: 1e5, energy: 1e5 }; c.age = age; } };
const hqOf = (g, civ = 0) => g.buildings.get(g.sites.find((s) => s.owner === civ && s.hq).hq);
const engineers = (g, civ = 0) => [...g.units.values()].filter((u) => u.auto && u.owner === civ && u.hp > 0);
const run = (g, seconds) => { for (let i = 0; i < seconds * 10; i++) g.tick(); };

test('four units per production building, militia and scout buggies at the headquarters; no unit type deleted', () => {
  const B = ACTION_BUILDINGS;
  // R47 (2026-12-18): the standalone Flame Squad was deleted on purpose (flame troopers join the rifle squad through
  // its Flamethrowers upgrade line), so the barracks is back to four; "no unit type deleted" now means every remaining
  // unit still has a building (below)
  assert.ok(!ACTION_UNITS.flame_squad, 'the Flame Squad is gone (R47)');
  assert.deepEqual(B.town.trains, ['militia', 'scout_buggy']);   // 2026-12-30: the technical is retired (three HQ rows with the engineers)
  assert.deepEqual(B.barracks.trains, ['rifle_squad', 'anti_armor', 'mortar_team', 'special_forces']);   // R47: no Flame Squad
  // R49: four units per production building
  for (const k of ['barracks', 'motor_works', 'heavy_weapons', 'airfield', 'advanced_lab']) assert.equal(B[k].trains.length, 4, k);
  assert.ok(B.heavy_weapons.trains.includes('repair_drone_team') && B.advanced_lab.trains.includes('missile_battery'));
  const homed = new Set(Object.values(B).flatMap((d) => d.trains || []));
  for (const [key, d] of Object.entries(ACTION_UNITS)) if (!d.auto) assert.equal(homed.has(key), !d.retired, `${key} has a building unless it is retired`);
  // fb/upgrade1 (2026-12-28): every trainable unit (and the engineers) has exactly one upgrade with one level: a name, a
  // short description, a price above the unit's own, a research time and at least one mechanic
  for (const key of [...homed, 'engineer']) {
    const d = ACTION_UNITS[key], u = d.upgrade;
    assert.ok(u && !d.upgrades, key);
    assert.ok(u.name && u.desc && u.desc.length <= 140 && u.time > 0 && Object.keys(u.mech).length > 0, key);
    assert.ok(u.cost.materials >= d.cost.materials, key + ' costs more than the unit');
  }
  const g = create(); rich(g, 0);
  const hq = hqOf(g), barracks = addFacility(g, g.civs[0], g.sites[0], 'barracks', openSlots(g, g.sites[0])[0], { instant: true });
  assert.ok(!g.command(0, { c: 'train', id: hq.id, type: 'militia' }).error);
  assert.ok(g.command(0, { c: 'train', id: hq.id, type: 'technical' }).error, 'the technical is retired');
  assert.ok(g.command(0, { c: 'train', id: barracks.id, type: 'militia' }).error, 'militia left the barracks');
});

test('production runs in the order queued, one item at a time; each type keeps its own count and cancel', () => {
  const g = create(); rich(g);
  const b = addFacility(g, g.civs[0], g.sites[0], 'barracks', openSlots(g, g.sites[0])[0], { instant: true });
  for (const [type, n] of [['rifle_squad', 1], ['anti_armor', 1], ['rifle_squad', 1]]) g.command(0, { c: 'train', id: b.id, type, count: n });
  assert.deepEqual(b.order, ['rifle_squad', 'anti_armor', 'rifle_squad']);
  assert.deepEqual(b.queues.map((q) => [q.unit, q.count]), [['rifle_squad', 2], ['anti_armor', 1]]);
  const out = [];
  const spawn = g.spawn.bind(g);
  g.spawn = (civ, type, ...rest) => { const u = spawn(civ, type, ...rest); if (u && !u.auto && type !== 'engineer') out.push(type); return u; };
  for (let i = 0; i < 400 && b.queues.length; i++) { beginProduction(); runProduction(g, g.civs[0], b, .3); g.movers.clear(); }
  assert.deepEqual(out, ['rifle_squad', 'anti_armor', 'rifle_squad'], 'delivered in the order queued');
  // cancel takes the latest queued of that type
  g.command(0, { c: 'train', id: b.id, type: 'rifle_squad', count: 2 });
  g.command(0, { c: 'train', id: b.id, type: 'mortar_team', count: 1 });
  assert.ok(!g.command(0, { c: 'cancelTrain', id: b.id, type: 'rifle_squad', count: 1 }).error);
  assert.deepEqual(b.order, ['rifle_squad', 'mortar_team']);
  assert.deepEqual(g.econSnapshot(g.civs[0], { vis: g.civs[0].visible, god: false }).buildings.find((x) => x.id === b.id).qo, ['rifle_squad', 'mortar_team']);
});

test('unit upgrades are per building, change how the unit plays and show on it', () => {
  const g = create(); rich(g);
  const civ = g.civs[0], site = g.sites[0], [s0, s1] = openSlots(g, site);
  const a = addFacility(g, civ, site, 'motor_works', s0, { instant: true }), b = addFacility(g, civ, site, 'motor_works', s1, { instant: true });
  const res = { ...civ.res };
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank' }).error);
  assert.equal(res.materials - civ.res.materials, ACTION_UNITS.tank.upgrade.cost.materials);
  assert.equal(g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'armored_car' }).code, 'busy', 'one upgrade at a time per building');
  assert.equal(g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'rifle_squad' }).code, 'unit');
  productionStep(g, ACTION_UNITS.tank.upgrade.time + 1);
  assert.equal(a.ug.tank, 1);
  assert.equal(g.command(0, { c: 'unitUpgrade', id: a.id, unit: 'tank' }).code, 'max', 'one level: nothing more to buy');
  const t1 = g.spawn(civ, 'tank', a, 1.5), t2 = g.spawn(civ, 'tank', b, 1.5);
  stampUnit(g, t1, a); stampUnit(g, t2, b);
  assert.ok(t1.mods.reactive);
  assert.ok(!t2.mods, 'the other Vehicle Works did not buy it');
  // reactive armour: the first anti-armour hit loses 70% of its damage, the next within the cooldown does not
  assert.ok(Math.abs(incoming(g, t1, { id: 0, tile: t1.tile }, 'cannon') - .3) < 1e-9);
  assert.equal(incoming(g, t1, { id: 0, tile: t1.tile }, 'cannon'), 1);
  // the kit bit (and the tier) reach the client on the unit record (extra[7])
  const rec = g.unitSnapshot(civ, { vis: civ.visible, god: true }).units.find((r) => r[0] === t1.id);
  assert.equal(rec[20][7] & KIT.reactive, KIT.reactive);
  assert.equal(rec[20][7] >> 24 & 3, 3, 'the full kit look');
  // a unit's upgrade needs its own era (a tier-II unit: era II)
  civ.age = 0;
  assert.equal(g.command(0, { c: 'unitUpgrade', id: b.id, unit: 'tank' }).code, 'era');
});

test('a production building level is expensive and gives the units it trains veterancy', () => {
  const g = create(); rich(g, 1);
  const civ = g.civs[0], b = addFacility(g, civ, g.sites[0], 'barracks', openSlots(g, g.sites[0])[0], { instant: true });
  const old = g.spawn(civ, 'rifle_squad', b, 1.2); stampUnit(g, old, b);
  assert.equal(old.kills || 0, 0);
  assert.deepEqual(ACTION_BUILDINGS.barracks.levels.cost[0], ACTION_BUILDINGS.barracks.cost, 'level 2 costs the building again');
  assert.ok(!g.command(0, { c: 'upgradeBuilding', id: b.id }).error);
  productionStep(g, 30);
  assert.equal(b.level, 2);
  assert.equal(Math.floor(old.kills / 4), 1, 'units it already made are promoted');
  const fresh = g.spawn(civ, 'rifle_squad', b, 1.2); stampUnit(g, fresh, b);
  assert.equal(Math.floor(fresh.kills / 4), 1);
});

test('engineers: 3 / 5 / 8 by tier, upgrades in order, no repair button, repairs ranked by damage and danger', () => {
  const g = create(); rich(g);
  const site = g.sites[0], hq = hqOf(g);
  assert.equal(engineers(g).length, 3);
  site.tier = 2;
  run(g, 60);
  assert.equal(engineers(g).filter((u) => u.home === site.id).length, 5, 'the tier-II quota requeues itself');
  assert.equal(g.command(0, { c: 'repair', id: hq.id }).code, 'repair_removed');
  // fb/upgrade1: the engineers' one upgrade (Power Tools) at the headquarters, for every engineer of that base
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: hq.id, unit: 'engineer' }).error);
  productionStep(g, ACTION_UNITS.engineer.upgrade.time + 1);
  assert.equal(site.engLevel, 1);
  for (const u of engineers(g).filter((u) => u.home === site.id)) assert.ok(u.mods.kit & KIT.tools && u.mods.build === 2 && !u.mods.speed, 'power tools on every engineer');
  assert.equal(g.command(0, { c: 'engineerUpgrade', site: site.id }).code, 'max', 'one level');
  assert.ok(!('car' in KIT));
  const wire = g.siteWire(site, g.civs[0], true);
  assert.equal(wire.engLevel, 1); assert.equal(wire.engQuota, 5);
  // ranking: the more damaged structure first; a job close to enemy reach is penalised
  const u = { x: 0, z: 0 }, near = { x: 2, z: 0 };
  const light = { kind: 'repair', x: 2, z: 0, target: { hp: 90, maxHp: 100, type: 'depot' } };
  const heavy = { kind: 'repair', x: 3, z: 0, target: { hp: 20, maxHp: 100, type: 'depot' } };
  assert.ok(jobScore(u, heavy, 0, 0) < jobScore(u, light, 0, 0));
  assert.ok(jobScore(u, { ...heavy, near: true }, 0, 0) > jobScore(u, heavy, 0, 0));
  assert.ok(jobScore(u, { kind: 'repair', ...near, target: { hp: 50, maxHp: 100, type: 'town' } }, 0, 0) < jobScore(u, { kind: 'repair', ...near, target: { hp: 50, maxHp: 100, type: 'depot' } }, 0, 0));
});

test('perimeter turrets choose a path and deepen it; the centre turret; the old perimeter upgrade is gone', () => {
  const g = create(); rich(g);
  const site = g.sites[0], hq = hqOf(g);
  assert.equal(g.command(0, { c: 'upgradeDefenses', site: site.id }).code, 'perimeter_paths');
  assert.ok(!g.command(0, { c: 'baseDefenses', site: site.id }).error);
  productionStep(g, 30);
  const [t1, t2] = [...g.buildings.values()].filter((b) => b.site === site.id && b.type === 'city_turret');
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t1.id, path: 'av' }).error);
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t2.id, path: 'aa' }).error);
  productionStep(g, 25);
  assert.equal(structureDef(t1).weapon, 'cannon');
  assert.equal(structureDef(t2).weapon, 'flak');
  assert.ok(structureDef(t1).range >= ACTION_BUILDINGS.city_turret.range, 'a path never shortens the turret');
  assert.equal(g.command(0, { c: 'perimeterUpgrade', id: t1.id, path: 'aa' }).code, 'path', 'the path is permanent');
  const res = { ...g.civs[0].res };
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t1.id }).error);
  assert.equal(res.materials - g.civs[0].res.materials, PERIMETER_COST[1].materials);
  productionStep(g, 30);
  assert.equal(t1.level, 2);
  const wire = g.econSnapshot(g.civs[1], { vis: new Uint8Array(g.world.owner.length).fill(1), god: false }).buildings.find((b) => b.id === t1.id);
  assert.equal(wire.pa, 'av', 'the path is public: rivals see the turret head');
  // the centre turret
  assert.ok(!g.command(0, { c: 'centreTurret', site: site.id }).error);
  productionStep(g, 25);
  assert.equal(hq.gun, 1);
  site.tier = 2;
  assert.ok(!g.command(0, { c: 'centreTurret', site: site.id }).error);
  productionStep(g, 35);
  assert.equal(g.siteWire(site, g.civs[0], true).aa, 1, 'the airburst fuze gives the base its AA');
});

test('no New Base (the Outpost has left the game too: fb/nooutpost)', () => {
  assert.equal(ACTION_BUILDINGS.base_site, undefined);
  assert.equal(ACTION_BUILDINGS.fort, undefined);
});

test('an older save: moved units refunded, New Base and perimeter levels refunded, health and production intact', () => {
  const g = create(); rich(g, 1);
  const civ = g.civs[0], site = g.sites[0];
  const barracks = addFacility(g, civ, site, 'barracks', openSlots(g, site)[0], { instant: true });
  g.command(0, { c: 'baseDefenses', site: site.id });
  productionStep(g, 30);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  const wb = data.buildings.find((b) => b.id === barracks.id);
  wb.queues = [{ unit: 'militia', count: 2, priority: 1, work: 2, paid: { materials: 11, energy: 0 }, reserved: 2, ready: false, paused: false, repeat: false, state: 'producing' },
    { unit: 'rifle_squad', count: 1, priority: 1, work: 0, paid: { materials: 0, energy: 0 }, reserved: 0, ready: false, paused: false, repeat: false, state: 'waiting' }];
  delete wb.order;
  const ds = data.action.sites.find((s) => s.id === site.id);
  ds.defenseLevel = 3;
  for (const b of data.buildings) if (b.site === site.id && b.perimeterSlot) { b.level = 3; b.maxHp *= 1.6; b.hp = b.maxHp; }
  data.buildings.push({ ...data.buildings.find((b) => b.type === 'city_turret'), id: 99999, type: 'base_site', perimeterSlot: undefined, site: 0 });
  const before = { ...civ.res };
  const r = restoreGame(JSON.parse(JSON.stringify(data))), rc = r.civs[0];
  const lv = REMOVED_PERIMETER_LEVELS;
  assert.equal(rc.res.materials, before.materials + 11 + lv[0].materials + lv[1].materials + 1000);
  const rb = r.buildings.get(barracks.id);
  assert.deepEqual(rb.queues.map((q) => q.unit), ['rifle_squad']);
  assert.deepEqual(rb.order, ['rifle_squad']);
  assert.equal(r.siteById.get(site.id).defenseLevel, 1);
  assert.ok([...r.buildings.values()].filter((b) => b.site === site.id && b.perimeterSlot).every((b) => b.level === 1));
  assert.ok(!r.buildings.has(99999));
  // and it runs on deterministically
  const again = restoreGame(JSON.parse(JSON.stringify(serializeGame(r))));
  run(r, 20); run(again, 20);
  assert.equal(stateHash(r), stateHash(again));
});

test('deterministic with AI players buying upgrades; a save restores the exact state', () => {
  const make = () => new ActionGame({ id: 'bmr-ai', seed: 23, style: 'pangaea', slots: [{ ai: true, difficulty: 'brutal' }, { ai: true, difficulty: 'hard' }] });
  const a = make(), b = make();
  for (const g of [a, b]) for (const c of g.civs) { c.res.materials += 6000; c.res.energy += 3000; }
  run(a, 300); run(b, 300);
  assert.equal(stateHash(a), stateHash(b));
  // a save restores the exact state (the per-building upgrades, unit mods, research and production order included)
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.equal(stateHash(a), stateHash(r));
  const bought = [...a.buildings.values()].some((x) => x.ug || x.upg) || a.sites.some((s) => s.engLevel);
  assert.ok(bought, 'the AI bought per-building upgrades');
});
