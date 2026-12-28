// fb/flares (2026-12-21, user: "make flares visually appear when used"); aircombat (2026-12-28): every anti-aircraft weapon
// is a guided missile answered at its LAUNCH by the aircraft's countermeasures (countermeasures.js): the aircraft's
// dispenser fires (flares against an infrared seeker, chaff against radar), a 'flare' event the client draws, and the
// missile is fooled with the dispenser's chance: flagged as decoyed, it flies onto the decoys behind the aircraft and
// bursts there without harm. Gun rounds (the IFV's autocannon) are never decoyed.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { FLARE_DECOY, incoming, launchDecoy } = await import('../server/sim/actionUnitUpgrades.js');

const create = () => new ActionGame({ id: 'flares', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');

/** A flare-equipped helicopter of player 0 sent over an anti-aircraft source of player 1; the events about it. */
function engage(source, ticks = 1500, mods = { flares: { cooldown: 10 } }) {
  const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
  let aa;
  if (source === 'base') { enemy.gun = 2; aa = enemy; }   // the centre turret's Airburst Fuze: the base's AA umbrella
  else if (source === 'sam') { aa = g.spawn(g.civs[1], 'mech_infantry', enemy, 1.5); aa.mods = { sam: { damage: 18, cooldown: 3, range: 5 } }; }
  else aa = g.spawn(g.civs[1], source, enemy, 1.5);
  if (aa.type === 'mech_infantry') aa.hp = aa.maxHp = 1e5;
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  heli.hp = heli.maxHp = 50000;
  heli.mods = mods;
  g.command(0, { c: 'patrol', units: [heli.id], points: [{ x: aa.x, z: aa.z }] });
  const events = [];
  for (let i = 0; i < ticks; i++) {
    const hp0 = heli.hp;
    g.tick();
    for (const e of g.events.splice(0)) if (e.t === heli.id) events.push({ ...e, hp0, hp: heli.hp, time: g.time });
  }
  return { g, heli, aa, events };
}

test('every AA missile is answered at launch: decoys fire, fooled launches are flagged and burst harmlessly among them', () => {
  for (const [source, chaff] of [['air_defense', false], ['base', true], ['sam', true], ['jet_fighter', false]]) {
    const { events } = engage(source);
    const flares = events.filter((e) => e.k === 'flare');
    assert.ok(flares.length >= 2, `${source}: decoys fired (${flares.length})`);
    for (const f of flares) {
      assert.equal(f.o, 'launch', `${source}: at a launch`);
      assert.equal(f.ch === 1, chaff, `${source}: ${chaff ? 'chaff against radar' : 'flares against infrared'}`);
      assert.ok(Number.isFinite(f.bx) && Number.isFinite(f.bz) && f.a >= 0 && f.a === f.b, `${source}: the aircraft's point and tile`);
      assert.ok(f.y > 0 && Number.isFinite(f.h), `${source}: at altitude, with a heading`);
    }
    for (let i = 1; i < flares.length; i++) assert.ok(flares[i].time - flares[i - 1].time >= 10 - 1e-6, `${source}: cooldown respected`);
    const decoyed = events.filter((e) => e.k === 'launch' && e.dc === 1);
    assert.equal(decoyed.length, flares.filter((f) => f.sp === 1).length, `${source}: every fooled launch is flagged decoyed`);
    for (const l of decoyed) {
      const f = flares.find((x) => x.n === l.n && x.sp === 1);
      assert.ok(f && f.i < l.i, `${source}: the decoys in the launch tick`);
      assert.ok(Math.abs(Math.hypot(l.bx - f.bx, l.bz - f.bz) - FLARE_DECOY.back) < .01, `${source}: aimed at the decoys behind it`);
    }
    const bursts = events.filter((e) => e.k === 'impact' && e.o === 'decoy');
    const end = events.at(-1).time, landed = decoyed.filter((l) => l.time < end - 1).length;   // (one may still be in the air)
    assert.ok(bursts.length >= landed && bursts.length <= decoyed.length, `${source}: each fooled missile bursts among the decoys (${bursts.length}/${decoyed.length})`);
    if (source === 'jet_fighter') for (const b of bursts) assert.equal(b.hp, b.hp0, 'the decoyed missile did no damage');
  }
});

test('the autocannon (a gun) is never decoyed', () => {
  const { events } = engage('mech_infantry', 900);
  assert.equal(events.filter((e) => e.k === 'flare').length, 0);
});

test('launchDecoy spends a charge; unguided, ground and gun weapons never trigger it; incoming no longer decoys hits', () => {
  const g = create(), hq = hqOf(g, 0);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  heli.mods = { flares: { cooldown: 12, spoof: 1 } };
  heli.altitude = 1.2; heli.yaw = 0; heli.grounded = false;
  const src = { id: 0, tile: heli.tile };
  assert.equal(launchDecoy(g, heli, 'rockets', src), null, 'a rocket is not a guided AA missile');
  assert.equal(launchDecoy(g, heli, 'missile', src), null, 'a ground-attack missile is not anti-aircraft');
  const p = launchDecoy(g, heli, 'aam', src);
  assert.ok(p, 'a guided anti-aircraft missile is decoyed');
  assert.ok(Math.abs(p.z - (heli.z - FLARE_DECOY.back)) < 1e-3 && Math.abs(p.x - heli.x) < 1e-3, 'behind the aircraft (yaw 0: +z forward)');
  assert.equal(launchDecoy(g, heli, 'aam', src), null, 'the salvo is spent (cooldown)');
  assert.equal(incoming(g, heli, src, 'flak'), 1, 'a hit is never decoyed');
  const flares = g.events.filter((e) => e.k === 'flare');
  assert.equal(flares.length, 1);
  assert.equal(flares[0].o, 'launch');
  // a drone carries no dispenser
  const drone = g.spawn(g.civs[0], 'recon_drone', hq, 1.4);
  drone.grounded = false; drone.altitude = 1;
  assert.equal(launchDecoy(g, drone, 'aam', src), null);
});

test('flare decoys are deterministic', () => {
  const a = engage('jet_fighter', 600).events.filter((e) => e.k === 'flare' || e.dc).map((e) => [e.k, e.n, e.bx, e.bz, e.sp]);
  const b = engage('jet_fighter', 600).events.filter((e) => e.k === 'flare' || e.dc).map((e) => [e.k, e.n, e.bx, e.bz, e.sp]);
  assert.deepEqual(a, b);
});
