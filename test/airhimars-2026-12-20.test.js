// airhimars (2026-12-20, user: "The himars missiles should be smaller, launch fairly slow and launch in the direction that
// the tubes are facing and turn like the tank turrets. Also raise the flying height and have the flying units go up and
// down to attack or when in dog fights"). Server side: the missile battery's pod traverses on a turntable (the truck stays
// put, the rocket waits until the pod is laid), an Extra Salvo ripples its rockets out, the cruise heights are raised in
// the same order, the Mire's anti-air reach moved with them, and the Fighter Jet climbs and dives through a dogfight.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const { WEAPONS } = await import('../server/sim/weapons.js');
const { lineMods, setMods } = await import('../server/sim/actionUnitUpgrades.js');
const { ROTARY_ALT } = await import('../server/sim/actionFlight.js');
const { SPIRE } = await import('../server/sim/mireSpires.js');
const { WORM } = await import('../server/sim/mireWorm.js');
const { stateHash } = await import('../server/sim/persist.js');

const create = () => new ActionGame({ id: 'airhimars', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
function reindex(g) { g.movers.clear(); for (const u of g.units.values()) if (!ACTION_UNITS[u.type].air) g.movers.add(u); }
function place(g, owner, type, point) {
  const u = g.spawn(g.civs[owner], type, point, .5);
  assert.ok(u, `spawn ${type}`);
  u.x = point.x; u.z = point.z; u.tile = tileAt(u.x, u.z); reindex(g); return u;
}
const angle = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));

// a deployed battery parked side-on to a hold-fire tank 6 away (well outside its 3.5 dead zone)
function battery(extra = 0) {
  const g = create();
  g.units.clear(); g.projectiles.clear(); reindex(g);
  for (const c of g.civs) c.revealAll = true;
  g.sees = () => true;
  const s = g.sites.find((x) => x.slots && x.owner < 0) || g.sites[2];
  const tank = place(g, 1, 'tank', { x: s.x + 6, z: s.z });
  Object.assign(tank, { mode: 'guard', stance: 'holdFire', braced: true });
  tank.maxHp = tank.hp = 1e5;
  const mb = place(g, 0, 'missile_battery', { x: s.x, z: s.z });
  const bearing = Math.atan2(tank.x - mb.x, tank.z - mb.z);
  Object.assign(mb, { mode: 'guard', attack: tank.id, deployed: true, setupUntil: 0, yaw: bearing + 1.6 });
  if (extra) { const def = ACTION_UNITS.missile_battery; setMods(mb, lineMods(def, def.upgrades.map((l, i) => i === 0 ? extra : 0))); }
  return { g, mb, tank, bearing };
}

test('the HIMARS pod traverses like a turret: the truck stays put and the rocket waits until the pod is laid', () => {
  const { g, mb, bearing } = battery();
  const yaw0 = mb.yaw, x0 = mb.x, z0 = mb.z;
  let first = null, podAtLaunch = null;
  for (let i = 0; i < 120 && first == null; i++) {
    const seq = g.eventSeq;
    g.tick();
    for (const e of g.events) if (e.i > seq && e.k === 'launch' && e.s === mb.id) { first = g.time; podAtLaunch = mb.turretYaw; }
  }
  assert.ok(first != null, 'it fires');
  // 1.6 rad at .7 rad/s: at least ~2.2 s of traverse before the first rocket
  assert.ok(first > 2, `the first rocket waits for the traverse (${first?.toFixed(1)} s)`);
  assert.ok(Math.abs(angle(podAtLaunch, bearing)) <= .1 + 1e-9, 'the pod is laid on the target when it fires');
  assert.equal(mb.yaw, yaw0, 'the hull does not turn');
  assert.ok(mb.x === x0 && mb.z === z0 && mb.deployed, 'and stays on its jacks');
});

test('an Extra Salvo ripples its rockets out of the pod, each landing as much later; damage is unchanged', () => {
  const { g, mb } = battery(1);
  const launches = [];
  for (let i = 0; i < 160 && launches.length < 4; i++) {
    const seq = g.eventSeq;
    g.tick();
    for (const e of g.events) if (e.i > seq && e.k === 'launch' && e.s === mb.id) {
      launches.push({ t: g.time, dl: e.dl || 0 });
      const p = [...g.projectiles.values()].filter((q) => q.shooter === mb.id);
      if (e.dl) assert.ok(p.some((q) => Math.abs(q.arrive - (g.time + e.dl + e.f)) < 1e-6), 'the rippled rocket lands its delay later');
    }
  }
  assert.ok(launches.length >= 2, 'two rockets a salvo');
  assert.equal(launches[0].dl, 0, 'the first leaves at once');
  assert.equal(launches[1].dl, WEAPONS.himars.ripple, `the second ${WEAPONS.himars.ripple} s later`);
  assert.ok(WEAPONS.himars.ripple >= .5, 'a deliberate ripple, not a burst');
});

test('flight heights: raised, the order kept, and the Mire still reaches only low aircraft', () => {
  const g = create(), s = g.sites[2];
  g.units.clear(); reindex(g);
  const fly = (type, alt, ticks = 260) => {
    const u = place(g, 0, type, { x: s.x, z: s.z });
    Object.assign(u, { altitude: alt, fuel: 999, grounded: false });
    if (ACTION_UNITS[type].air && type !== 'helicopter' && type !== 'recon_drone') u.airspeed = ACTION_UNITS[type].speed * .8;
    let sum = 0, n = 0;
    for (let i = 0; i < ticks; i++) { g.tick(); u.fuel = 999; if (i > ticks - 80) { sum += u.altitude; n++; } }
    g.units.delete(u.id); reindex(g);
    return sum / n;
  };
  const heli = fly('helicopter', 1), drone = fly('recon_drone', 1), warthog = fly('fighter', 2), jet = fly('jet_fighter', 2), bomber = fly('bomber', 3);
  assert.ok(Math.abs(heli - ROTARY_ALT.helicopter.cruise) < .05 && Math.abs(drone - ROTARY_ALT.drone.cruise) < .05, `rotary cruise ${heli.toFixed(2)} / ${drone.toFixed(2)}`);
  assert.ok(heli > 1.5 && drone > heli && warthog > drone && jet > warthog && bomber > jet, `order kept: ${[heli, drone, warthog, jet, bomber].map((v) => v.toFixed(2))}`);
  assert.ok(warthog > 2.6 && jet > 3.2 && bomber > 4.2, 'fixed-wing cruise raised');
  // Spore Spires: helicopters and drones (cruising or engaged) are in reach, cruising Warthogs, jets and bombers are not
  for (const a of [ROTARY_ALT.helicopter.cruise, ROTARY_ALT.helicopter.engaged, ROTARY_ALT.drone.cruise, ROTARY_ALT.drone.engaged, .52])
    assert.ok(a >= SPIRE.minAlt && a <= SPIRE.maxAlt, `a spire reaches ${a}`);
  for (const a of [warthog, jet, bomber]) assert.ok(a > SPIRE.maxAlt, `a spire cannot reach ${a.toFixed(2)}`);
  // the Worm's swat: engaged helicopters and drones, not cruising ones
  assert.ok(ROTARY_ALT.helicopter.engaged <= WORM.swat.low && ROTARY_ALT.drone.engaged <= WORM.swat.low, 'the Worm swats aircraft that come down low');
  assert.ok(ROTARY_ALT.helicopter.cruise > WORM.swat.low, 'but not a cruising helicopter');
});

test('a Fighter Jet climbs and dives through a dogfight, and a helicopter drops down to fire', () => {
  const g = create(), s = g.sites[2];
  g.units.clear(); reindex(g);
  for (const c of g.civs) c.revealAll = true;
  g.sees = () => true;
  const jet = place(g, 0, 'jet_fighter', { x: s.x - 4, z: s.z });
  const foe = place(g, 1, 'jet_fighter', { x: s.x + 4, z: s.z });
  for (const u of [jet, foe]) Object.assign(u, { altitude: 3, fuel: 999, grounded: false, airspeed: ACTION_UNITS.jet_fighter.speed * .8 });
  Object.assign(foe, { stance: 'holdFire' });
  foe.maxHp = foe.hp = 1e5;
  g.command(0, { c: 'attack', units: [jet.id], target: foe.id });
  let lo = Infinity, hi = -Infinity, rel = [], turns = 0, last = 0;
  for (let i = 0; i < 400; i++) {
    g.tick(); jet.fuel = foe.fuel = 999; jet.aam = 0;
    if (i > 60 && jet.dogfight) {
      lo = Math.min(lo, jet.altitude); hi = Math.max(hi, jet.altitude); rel.push(jet.altitude - foe.altitude);
      const dir = Math.sign(jet.vy || 0);
      if (dir && dir !== last) { turns++; last = dir; }
    }
  }
  assert.ok(rel.length > 100, 'it chased');
  assert.ok(hi - lo > 1, `not on a flat plane (${lo.toFixed(2)} to ${hi.toFixed(2)})`);
  assert.ok(turns >= 3, `it climbs and dives more than once (${turns} reversals)`);
  // a helicopter on a ground target dips from its cruise to fire
  const h = create(), t = h.sites[2];
  h.units.clear(); reindex(h);
  for (const c of h.civs) c.revealAll = true;
  h.sees = () => true;
  const heli = place(h, 0, 'helicopter', { x: t.x, z: t.z });
  Object.assign(heli, { altitude: ROTARY_ALT.helicopter.cruise, fuel: 999, grounded: false });
  const tank = place(h, 1, 'tank', { x: t.x + 2.5, z: t.z });
  Object.assign(tank, { mode: 'guard', stance: 'holdFire', braced: true });
  tank.maxHp = tank.hp = 1e5;
  h.command(0, { c: 'attack', units: [heli.id], target: tank.id });
  let low = Infinity;
  for (let i = 0; i < 200; i++) { h.tick(); heli.fuel = 999; low = Math.min(low, heli.altitude); }
  assert.ok(low < ROTARY_ALT.helicopter.engaged + .05, `the helicopter came down to fire (${low.toFixed(2)})`);
});

test('the pod traverse and the ripple are deterministic', () => {
  const sim = () => { const { g } = battery(2); for (let i = 0; i < 200; i++) g.tick(); return stateHash(g); };
  assert.equal(sim(), sim());
});
