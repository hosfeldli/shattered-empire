// airflight (2026-12-29). User: "improve the flying paths of jets, they don't look like they are flying the way a plane does
// when they turn, their nose doesn't lead and dog fight or jets doing anti-air don't look correct ... Also the warthog doesn't
// shoot out of its nose like it should" and "air units that are at base shouldn't use fuel to fly".
//  - the Warthog's gun run: the burst opens with the target ahead, in a dive, and every impact of the burst is ahead of the
//    aircraft's nose (it no longer flies past its own impacts and fires backwards);
//  - dogfights: fighter jets turn within their limits (no heading snaps, no sideslip), extend and break, and fire their
//    missiles only with the foe in the nose cone;
//  - fuel: aircraft over their own base (an airfield or headquarters' service radius) burn none; away from it they do.
// Deterministic.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt, distance } = await import('../server/sim/actionNavigation.js');
const { overOwnBase, AIR } = await import('../server/sim/actionAir.js');
const { DOGFIGHT } = await import('../server/sim/airSuperiority.js');
const { stateHash } = await import('../server/sim/persist.js');

const create = () => new ActionGame({ id: 'airflight', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, o) => [...g.buildings.values()].find((b) => b.owner === o && b.type === 'town') || g.sites.find((s) => s.owner === o && s.hq);
const angle = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
function put(g, o, type, x, z, alt) {
  const u = g.spawn(g.civs[o], type, o ? hqOf(g, 1) : hqOf(g, 0), 1.2);
  assert.ok(u, 'spawn ' + type);
  Object.assign(u, { x, z, altitude: alt, grounded: false, fuel: 999 }); u.tile = tileAt(x, z);
  return u;
}
function arena() {
  const g = create();
  for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); }
  g.sees = () => true;
  const a = hqOf(g, 0), b = hqOf(g, 1);
  return { g, a, b, mid: { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 } };
}
function events(g, seq) { return g.events.filter((e) => e.i > seq); }

test('the Warthog gun run: a diving burst opened with the target ahead, every impact ahead of the nose', () => {
  const { g, mid } = arena();
  const hog = put(g, 0, 'fighter', mid.x - 8, mid.z, 2.8);
  const tank = g.spawn(g.civs[1], 'tank', mid, .5); tank.stance = 'holdFire';
  g.command(0, { c: 'airMission', mission: 'attack', units: [hog.id], target: tank.id });
  let bursts = 0, behind = 0, ticks = 0, burst = null, lastAlt = 0, climbing = 0;
  for (let i = 0; i < 900 && g.units.has(tank.id); i++) {
    const seq = g.eventSeq;
    g.tick(); g.outbox.length = 0;
    tank.hp = tank.maxHp;
    for (const e of events(g, seq)) if (e.k === 'strafe' && e.s === hog.id) {
      bursts++; burst = { e, k: 0 };
      // opened ahead: the target in front of the nose, 3-5 out
      const d = distance(hog, tank), off = Math.abs(angle(hog.yaw, Math.atan2(tank.x - hog.x, tank.z - hog.z)));
      assert.ok(d > 2.4 && d < 5.6, 'burst opens 2.4-5.6 out, was ' + d.toFixed(2));
      assert.ok(off < .5, 'target ahead at the burst, off ' + off.toFixed(2));
      lastAlt = hog.altitude;
    }
    if (burst && hog.run?.burst) {
      const b = hog.run.burst, f = Math.min(1, b.k / 11);
      const ix = b.x0 + (b.x1 - b.x0) * f, iz = b.z0 + (b.z1 - b.z0) * f;
      const along = Math.sin(hog.yaw) * (ix - hog.x) + Math.cos(hog.yaw) * (iz - hog.z);
      ticks++; if (along < .3) behind++;
      if (hog.altitude > lastAlt + .02) climbing++;
      lastAlt = hog.altitude;
    } else burst = null;
  }
  assert.ok(bursts >= 3, 'three or more gun runs in 90 s, got ' + bursts);
  assert.equal(behind, 0, `no impact at or behind the nose (${behind} of ${ticks} burst ticks)`);
  assert.ok(climbing <= ticks * .15, `diving or level through the burst (${climbing} of ${ticks} ticks climbing)`);
});

test('dogfights: smooth banked turns, extends and breaks, missiles only in the nose cone', () => {
  const { g, mid } = arena();
  const A = put(g, 0, 'jet_fighter', mid.x - 5, mid.z, 3), B = put(g, 1, 'jet_fighter', mid.x + 5, mid.z + 1, 3);
  for (const [o, u] of [[0, A], [1, B]]) g.command(o, { c: 'airMission', mission: 'patrol', units: [u.id], point: mid, radius: 3 });
  const phases = new Set();
  let maxDy = 0, slip = 0, shots = 0, wide = 0;
  for (let i = 0; i < 600; i++) {
    const y0 = A.yaw, seq = g.eventSeq;
    for (const u of [A, B]) { u.hp = u.maxHp; u.fuel = 999; }
    g.tick(); g.outbox.length = 0;
    if (!g.units.has(A.id) || !g.units.has(B.id)) break;
    maxDy = Math.max(maxDy, Math.abs(angle(y0, A.yaw)));
    if ((A.airspeed || A.speed) > .3 && (A.vx || A.vz)) slip = Math.max(slip, Math.abs(angle(A.yaw, Math.atan2(A.vx || 0, A.vz || 0))));
    for (const u of [A, B]) phases.add(u.dfPhase || 0);
    for (const e of events(g, seq)) if (e.k === 'launch' && (e.s === A.id || e.s === B.id)) {
      const s = e.s === A.id ? A : B, t = s === A ? B : A;
      shots++;
      if (Math.abs(angle(s.yaw, Math.atan2(t.x - s.x, t.z - s.z))) > DOGFIGHT.cone + .25) wide++;
    }
  }
  assert.ok(maxDy < .35, 'no heading snap, max yaw change a tick ' + maxDy.toFixed(3));
  assert.ok(slip < .2, 'no sideslip, max ' + slip.toFixed(3));
  assert.ok(phases.has(1), 'an extend was flown');
  assert.ok(phases.has(2) || phases.has(3), 'a break turn was flown');
  assert.ok(shots > 0, 'missiles fired');
  assert.equal(wide, 0, `every missile fired within the nose cone (${wide} of ${shots} wide)`);
});

test('fuel: none burnt over your own base, burnt away from it', () => {
  const { g, a, mid } = arena();
  const home = put(g, 0, 'helicopter', a.x + 1, a.z, 1.2);
  const away = put(g, 0, 'helicopter', mid.x, mid.z, 1.2);
  for (const u of [home, away]) u.fuel = 40;
  g.command(0, { c: 'airMission', mission: 'patrol', units: [home.id], point: { x: a.x + 1, z: a.z }, radius: 1 });
  g.command(0, { c: 'airMission', mission: 'patrol', units: [away.id], point: mid, radius: 1.5 });
  assert.ok(overOwnBase(g, home), 'the base helicopter is over its base');
  assert.ok(!overOwnBase(g, away), 'the other is away');
  // (the over-the-base check runs every fifth tick: a few ticks in, both are known)
  for (let i = 0; i < 6; i++) { g.tick(); g.outbox.length = 0; }
  const f0 = home.fuel, f1 = away.fuel;
  for (let i = 0; i < 200; i++) { g.tick(); g.outbox.length = 0; }
  assert.ok(distance(home, a) <= AIR.baseRadius, 'stayed over the base');
  assert.ok(home.fuel >= f0 - 1e-9, 'no fuel burnt over the base, now ' + home.fuel.toFixed(2));
  assert.ok(away.fuel < f1 - 1, 'fuel burnt away from the base, now ' + away.fuel.toFixed(2));
  assert.equal(home.atBase, 1);
  assert.equal(typeof away.atBase, 'number');
});

test('airflight is deterministic', () => {
  const run = () => {
    const { g, mid } = arena();
    const A = put(g, 0, 'jet_fighter', mid.x - 5, mid.z, 3), B = put(g, 1, 'helicopter', mid.x + 2, mid.z, 1.6);
    const C = put(g, 0, 'fighter', mid.x - 8, mid.z + 2, 2.8), T = g.spawn(g.civs[1], 'tank', { x: mid.x, z: mid.z + 2 }, .5);
    g.command(0, { c: 'airMission', mission: 'patrol', units: [A.id], point: mid, radius: 2 });
    g.command(1, { c: 'airMission', mission: 'patrol', units: [B.id], point: mid, radius: 2 });
    g.command(0, { c: 'airMission', mission: 'attack', units: [C.id], target: T.id });
    for (let i = 0; i < 300; i++) { g.tick(); g.outbox.length = 0; }
    return stateHash(g);
  };
  assert.equal(run(), run());
});

