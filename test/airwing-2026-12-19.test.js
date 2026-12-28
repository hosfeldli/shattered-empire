// 2026-12-19 (user: "Move the drones to the advanced unit building and add an actual fighter jet. Let's replace the strike
// drone in the advanced with the swarm one-way drones to keep 4 in every building."):
//  - the Strike Drone Swarm is gone (an older save holding one loads without it, its queue refunded);
//  - the recon drone trains at the Advanced Systems Lab; the airfield trains the new Fighter Jet (jet_fighter);
//  - the fighter jet hunts aircraft with air-to-air missiles (airSuperiority.js), is weak against the ground, and the
//    AI builds and flies it against enemy air (actionAIFighters.js);
//  - one-way drones still die to a single anti-aircraft hit (exempt from the AA damage cut).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { WEAPONS, UNIT_WEAPON, WEAPON_KEYS } = await import('../server/sim/weapons.js');
const { missilesOf } = await import('../server/sim/airSuperiority.js');
const { fightersWanted } = await import('../server/sim/actionAIFighters.js');
const { planActionAI } = await import('../server/sim/actionAI.js');
const { TICK_HZ } = await import('../server/sim/constants.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');

const create = (slots = [{ human: true }, { human: true }]) => new ActionGame({ id: 'airwing', seed: 41, style: 'pangaea', slots });
const home = (g, civ) => g.sites.find((s) => s.owner === civ.id && s.hq);
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
function run(g, ticks, each) {
  for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; if (each && each(i) === false) return i; }
  return ticks;
}
// two aircraft over open ground between the headquarters, airborne
function duel(attacker, defender, gap = 4) {
  const g = create(), a = hqOf(g, 0), b = hqOf(g, 1);
  const mid = { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 };
  const u = g.spawn(g.civs[0], attacker, a, 1.2), v = g.spawn(g.civs[1], defender, b, 1.2);
  for (const [w, dx] of [[u, -gap / 2], [v, gap / 2]]) {
    Object.assign(w, { x: mid.x + dx, z: mid.z, altitude: 1.4, airspeed: ACTION_UNITS[w.type].speed * .8, yaw: dx < 0 ? Math.PI / 2 : -Math.PI / 2 });
    w.tile = tileAt(w.x, w.z);
  }
  for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); }
  return { g, u, v };
}

test('rosters: four units at the airfield and at the lab; the strike swarm is gone', () => {
  assert.deepEqual(ACTION_BUILDINGS.airfield.trains, ['helicopter', 'fighter', 'jet_fighter', 'bomber']);
  assert.deepEqual(ACTION_BUILDINGS.advanced_lab.trains, ['oneway_drone', 'recon_drone', 'autonomous_tank', 'missile_battery']);
  for (const [k, b] of Object.entries(ACTION_BUILDINGS)) for (const t of b.trains || []) assert.ok(ACTION_UNITS[t], `${k} trains ${t}`);
  assert.equal(ACTION_UNITS.strike_swarm, undefined);
  assert.equal(UNIT_WEAPON.strike_swarm, undefined);
  assert.ok(WEAPONS.drone_strike && WEAPON_KEYS.indexOf('drone_strike') >= 0, 'the weapon profile stays: event weapon indices are stable');
  assert.equal(ACTION_UNITS.recon_drone.facility, 'advanced_lab');
  assert.equal(ACTION_UNITS.recon_drone.tier, 3);
  assert.equal(ACTION_UNITS.recon_drone.upgrade.key, 'thermal');   // fb/upgrade1: one upgrade per unit
  const j = ACTION_UNITS.jet_fighter;
  assert.equal(j.name, 'Fighter Jet');
  assert.equal(ACTION_UNITS.fighter.name, 'Warthog', 'the Warthog keeps the id fighter');
  assert.equal(j.weapon, 'aam');
  assert.equal(j.ability, 'patrol');
  assert.equal(j.upgrade.key, 'flares');   // fb/upgrade1: flares (was Missile Racks, a plain stat)
  assert.equal(j.upgrade.mech.flares.cooldown, 2.5, 'aircombat: a decoy salvo every 2.5 s (8 charges)');
  assert.ok(j.speed > Math.max(...['fighter', 'bomber', 'helicopter', 'oneway_drone'].map((t) => ACTION_UNITS[t].speed)), 'the fastest aircraft');
  assert.ok(!j.capture, 'aircraft do not capture');
});

test('the recon drone trains at the lab, not the airfield; the fighter jet at the airfield', () => {
  const g = create(), civ = g.civs[0], site = home(g, civ);
  civ.age = 2; civ.res = { materials: 1e5, energy: 1e5 };
  const [s0, s1] = openSlots(g, site);
  const af = addFacility(g, civ, site, 'airfield', s0, { instant: true });
  const lab = addFacility(g, civ, site, 'advanced_lab', s1, { instant: true });
  assert.ok(af && lab);
  assert.ok(g.command(0, { c: 'train', id: af.id, type: 'recon_drone' }).error, 'the airfield no longer trains recon drones');
  assert.ok(!g.command(0, { c: 'train', id: lab.id, type: 'recon_drone' }).error, 'the lab does');
  assert.ok(!g.command(0, { c: 'train', id: af.id, type: 'jet_fighter' }).error);
  assert.ok(g.command(0, { c: 'train', id: lab.id, type: 'strike_swarm' }).error, 'no strike swarm');
  let drone = null, jet = null;
  run(g, 60 * TICK_HZ, () => {
    for (const u of g.units.values()) if (u.owner === 0 && u.type === 'recon_drone') drone = u; else if (u.owner === 0 && u.type === 'jet_fighter') jet = u;
    return !(drone && jet);
  });
  assert.ok(drone, 'a recon drone came out'); assert.equal(drone.src, lab.id);
  assert.ok(jet, 'a fighter jet came out'); assert.equal(jet.src, af.id);
  // a lab line upgrade for the recon drone
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: lab.id, unit: 'recon_drone', line: 0 }).error);
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: af.id, unit: 'jet_fighter', line: 1 }).error);
});

test('an older save holding a strike swarm loads: unit dropped, queue refunded, upgrades and research cleared', () => {
  const g = create(), civ = g.civs[0], site = home(g, civ);
  civ.age = 2; civ.res = { materials: 5000, energy: 5000 };
  const [s0] = openSlots(g, site);
  const lab = addFacility(g, civ, site, 'advanced_lab', s0, { instant: true });
  assert.ok(!g.command(0, { c: 'train', id: lab.id, type: 'oneway_drone' }).error);
  const keep = g.spawn(civ, 'tank', hqOf(g, 0), 1.2);
  const swarm = g.spawn(civ, 'helicopter', hqOf(g, 0), 1.2);
  run(g, 30);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  // stand-ins for what an older save holds: a strike swarm in the air, one queued at the lab (part paid), its
  // upgrade levels and a research under way
  data.units.find((u) => u.id === swarm.id).type = 'strike_swarm';
  const wl = data.buildings.find((b) => b.id === lab.id);
  const paid = { materials: 120, energy: 80 };
  wl.queues = [...(wl.queues || []), { unit: 'strike_swarm', count: 1, paid, work: 3, reserved: 0 }];
  wl.ug = { ...(wl.ug || {}), strike_swarm: [2, 1, 0, 0] };
  wl.upg = { kind: 'unit', key: 'strike_swarm', level: 1, left: 10, total: 30, line: 2 };
  const res = { ...data.civs[0].res };
  const copy = restoreGame(JSON.parse(JSON.stringify(data)));
  assert.ok(!copy.units.has(swarm.id), 'the swarm is gone');
  assert.ok(copy.units.has(keep.id));
  const b = copy.buildings.get(lab.id);
  assert.ok(!b.queues.some((q) => q.unit === 'strike_swarm'), 'its queue is dropped');
  assert.ok(b.queues.some((q) => q.unit === 'oneway_drone'), 'other queues stay');
  assert.equal(b.ug?.strike_swarm, undefined);
  assert.equal(b.upg, null);
  assert.equal(copy.civs[0].res.materials, res.materials + paid.materials, 'what the queue had consumed is refunded');
  const again = restoreGame(JSON.parse(JSON.stringify(data)));
  assert.equal(stateHash(copy), stateHash(again));
  for (let i = 0; i < 80; i++) { copy.tick(); again.tick(); copy.outbox.length = 0; again.outbox.length = 0; }
  assert.equal(stateHash(copy), stateHash(again), 'it runs on deterministically');
});

test('the fighter jet shoots down a helicopter in two or three missiles (x1.6 against helicopters, fb/ruinperks)', () => {
  const { g, u, v } = duel('jet_fighter', 'helicopter');
  assert.ok(!g.command(0, { c: 'airMission', mission: 'attack', units: [u.id], target: v.id }).error, 'jets may attack aircraft');
  const ticks = run(g, 30 * TICK_HZ, () => v.hp > 0 && g.units.has(v.id));
  const t = ticks / TICK_HZ;
  assert.ok(!(v.hp > 0) || !g.units.has(v.id), 'the helicopter is down');
  assert.ok(t > 2 && t < 20, `in reasonable time (${t.toFixed(1)} s)`);
  assert.ok(u.aam >= 2 && u.aam <= 3, `not a one-shot, but quick: ${u.aam} missiles`);
});

test('fighter jet against fighter jet takes several seconds', () => {
  const { g, u, v } = duel('jet_fighter', 'jet_fighter', 6);
  g.command(0, { c: 'airMission', mission: 'attack', units: [u.id], target: v.id });
  g.command(1, { c: 'airMission', mission: 'attack', units: [v.id], target: u.id });
  const ticks = run(g, 45 * TICK_HZ, () => u.hp > 0 && v.hp > 0 && g.units.has(u.id) && g.units.has(v.id));
  const t = ticks / TICK_HZ;
  assert.ok(t >= 4, `not over at once (${t.toFixed(1)} s)`);
  assert.ok(t < 45, 'one of them goes down');
});

test('the fighter jet hunts aircraft on patrol without an order to attack them', () => {
  const { g, u, v } = duel('jet_fighter', 'bomber', 5);
  const p = { x: (u.x + v.x) / 2, z: u.z };
  assert.ok(!g.command(0, { c: 'airMission', mission: 'patrol', units: [u.id], point: p, radius: 5 }).error);
  run(g, 40 * TICK_HZ, () => v.hp > 0 && g.units.has(v.id));
  assert.ok(!(v.hp > 0) || !g.units.has(v.id), 'the bomber is shot down');
});

test('air-to-air missiles: strong against aircraft, weak against the ground; a drone needs one', () => {
  const { g, u } = duel('jet_fighter', 'helicopter');
  const shot = ACTION_UNITS.jet_fighter.atk * 1.65;
  const hit = (type) => {
    const t = g.spawn(g.civs[1], type, hqOf(g, 1), 1.2);
    if (ACTION_UNITS[type].air) t.altitude = 1;
    const before = t.hp;
    damageActionTarget(g, t, u, shot, 'aam');
    return before - t.hp;
  };
  const heli = hit('helicopter'), tank = hit('tank'), rifles = hit('rifle_squad'), warthog = hit('fighter'), jet = hit('jet_fighter');
  assert.ok(heli >= 45 && heli < ACTION_UNITS.helicopter.hp / 2, `helicopter ${heli}`);
  assert.ok(tank <= 15, `tank ${tank}`);
  assert.ok(rifles <= 20, `rifles ${rifles}`);
  assert.ok(warthog > heli, 'the fragile Warthog takes more');
  assert.ok(jet < ACTION_UNITS.jet_fighter.hp / 3, 'another jet takes four');
  for (const type of ['oneway_drone', 'recon_drone']) {
    const d = g.spawn(g.civs[1], type, hqOf(g, 1), 1.2); d.altitude = 1;
    damageActionTarget(g, d, u, shot, 'aam');
    assert.equal(d.hp, 0, `${type} dies to one missile`);
  }
  assert.equal(missilesOf(u), 6);
});

test('one-way drones still die to one anti-aircraft hit (exempt from the AA cut); a helicopter does not', () => {
  const g = create();
  const aa = g.spawn(g.civs[0], 'air_defense', hqOf(g, 0), 1.2);
  const flak = ACTION_UNITS.air_defense.atk * 1.65;
  for (let i = 0; i < 3; i++) {
    const d = g.spawn(g.civs[1], 'oneway_drone', hqOf(g, 1), 1.2); d.altitude = .8;
    damageActionTarget(g, d, aa, flak, 'flak');
    assert.equal(d.hp, 0, 'one flak hit downs a one-way drone');
  }
  const city = { id: hqOf(g, 0).id, owner: 0, isUnit: false };
  const d = g.spawn(g.civs[1], 'oneway_drone', hqOf(g, 1), 1.2); d.altitude = .8;
  damageActionTarget(g, d, city, 15 * 1.65 * .55, 'airburst');
  assert.equal(d.hp, 0, 'and one city airburst');
  const h = g.spawn(g.civs[1], 'helicopter', hqOf(g, 1), 1.2); h.altitude = 1;
  damageActionTarget(g, h, aa, flak, 'flak');
  // counters pass 2026-12-20 (intended, docs/feedback/2026-12-18/progress/counters.md): the cut still applies, but a helicopter
  // takes double from flak (groundFireVulnerable 2: the AA vehicle lost to helicopters 10/12 at equal cost); one hit ~16 %
  assert.ok(h.hp > h.maxHp * .8, 'the cut still applies to other aircraft');
});

test('fighter jets intercept missiles', async () => {
  const { MISSILE_DEFENSE } = await import('../server/sim/actionCombat.js');
  assert.ok(MISSILE_DEFENSE.interceptors.jet_fighter.range > 0);
});

test('the AI wants fighter jets against enemy air, trains them and sends them after enemy aircraft', () => {
  assert.equal(fightersWanted(0, 3), 0);
  assert.equal(fightersWanted(3, 1), 0, 'not before Tier II');
  assert.ok(fightersWanted(1, 2) >= 1);
  assert.ok(fightersWanted(8, 3) > fightersWanted(2, 3));
  const g = create([{ human: false, difficulty: 'brutal' }, { human: true }]);
  const civ = g.civs[0], site = home(g, civ), hq = hqOf(g, 0);
  civ.age = 2; civ.res = { materials: 2e4, energy: 2e4 };
  const [s0] = openSlots(g, site);
  const af = addFacility(g, civ, site, 'airfield', s0, { instant: true });
  const raiders = [0, 1, 2].map(() => { const h = g.spawn(g.civs[1], 'helicopter', hq, 2); h.altitude = 1; return h; });
  civ.visible.fill(1);
  planActionAI(g, civ);
  assert.ok(af.queues?.some((q) => q.unit === 'jet_fighter'), `the airfield trains a fighter jet (${JSON.stringify(af.queues?.map((q) => q.unit))})`);
  // an airborne jet of the AI is sent after the raiders
  const jet = g.spawn(civ, 'jet_fighter', hq, 2); jet.altitude = 2; jet.airspeed = 4;
  civ.aiPlan.next = 0;
  planActionAI(g, civ);
  assert.equal(jet.airOrder?.kind, 'attack', 'hunting');
  assert.ok(raiders.some((r) => r.id === jet.airOrder.target));
});
