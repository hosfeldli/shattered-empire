// fb/flares (2026-12-21, user: "make flares visually appear when used"): every anti-aircraft source that the Flares line
// decoys sets off a 'flare' event the client draws (actionUnitUpgrades.incoming / launchDecoy): flak (the mobile air
// defense), the airburst guns (a base's anti-air umbrella), the IFV's autocannon, and the guided missiles (the fighter
// jet's air-to-air missiles and the SAM launcher), which are answered at launch: the flares fire, the missile is flagged
// as decoyed, flies onto the flares behind the aircraft and bursts there without harm.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { FLARE_DECOY, incoming, launchDecoy } = await import('../server/sim/actionUnitUpgrades.js');

const create = () => new ActionGame({ id: 'flares', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');

/** A flare-equipped helicopter of player 0 sent over an anti-aircraft source of player 1; the events about it. */
function engage(source, ticks = 1500) {
  const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
  let aa;
  if (source === 'base') { enemy.gun = 2; aa = enemy; }   // the centre turret's Airburst Fuze: the base's airburst AA
  else if (source === 'sam') { aa = g.spawn(g.civs[1], 'mech_infantry', enemy, 1.5); aa.mods = { sam: { damage: 18, cooldown: 3, range: 5 } }; }
  else aa = g.spawn(g.civs[1], source, enemy, 1.5);
  // the helicopter now lines up and hits from standoff (fb/heli): keep the IFV alive long enough to draw flares
  if (aa.type === 'mech_infantry') aa.hp = aa.maxHp = 1e5;
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  heli.hp = heli.maxHp = 50000;
  heli.mods = { flares: { cooldown: 10 } };
  g.command(0, { c: 'patrol', units: [heli.id], points: [{ x: aa.x, z: aa.z }] });
  const events = [];
  for (let i = 0; i < ticks; i++) {
    const hp0 = heli.hp;
    g.tick();
    for (const e of g.events.splice(0)) if (e.t === heli.id) events.push({ ...e, hp0, hp: heli.hp, time: g.time });
  }
  return { g, heli, aa, events };
}

test('flares fire against flak, airburst guns and the autocannon (the hit is decoyed: a flare event)', () => {
  for (const source of ['air_defense', 'base', 'mech_infantry']) {
    const { events } = engage(source);
    const flares = events.filter((e) => e.k === 'flare');
    assert.ok(flares.length >= 2, `${source}: flares fired (${flares.length})`);
    for (const f of flares) {
      assert.equal(f.o, 'hit', `${source}: decoyed on the hit`);
      assert.ok(Number.isFinite(f.bx) && Number.isFinite(f.bz) && f.a >= 0 && f.a === f.b, `${source}: the aircraft's point and tile`);
      assert.ok(f.y > 0, `${source}: at altitude (${f.y})`);
      assert.ok(Number.isFinite(f.h), `${source}: with a heading`);
    }
    // one salvo per cooldown at most
    for (let i = 1; i < flares.length; i++) assert.ok(flares[i].time - flares[i - 1].time >= 10 - 1e-6, `${source}: cooldown respected`);
  }
});

test('guided missiles (fighter jet, SAM) are answered at launch: flares, a decoyed launch, a harmless burst among the flares', () => {
  for (const source of ['jet_fighter', 'sam']) {
    const { events } = engage(source);
    const flares = events.filter((e) => e.k === 'flare' && e.o === 'launch');
    assert.ok(flares.length >= 1, `${source}: flares fired at a launch (${flares.length})`);
    const decoyed = events.filter((e) => e.k === 'launch' && e.dc === 1);
    assert.equal(decoyed.length, flares.length, `${source}: every launch answered by flares is flagged decoyed`);
    for (const l of decoyed) {
      // the flare event comes first, in the same tick, then the launch aimed behind the aircraft
      const f = flares.find((x) => x.n === l.n);
      assert.ok(f && f.i < l.i, `${source}: flares in the launch tick`);
      assert.ok(Math.abs(Math.hypot(l.bx - f.bx, l.bz - f.bz) - FLARE_DECOY.back) < .01, `${source}: aimed at the flares behind it`);
    }
    const bursts = events.filter((e) => e.k === 'impact' && e.o === 'decoy');
    assert.equal(bursts.length, decoyed.length, `${source}: each decoyed missile bursts among the flares`);
    // the jet fires nothing else, so the tick a decoyed missile bursts in leaves the helicopter untouched
    if (source === 'jet_fighter') for (const b of bursts) assert.equal(b.hp, b.hp0, 'the decoyed missile did no damage');
  }
});

test('launchDecoy spends the same charge as a decoyed hit; unguided and ground weapons never trigger it', () => {
  const g = create(), hq = hqOf(g, 0);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  heli.mods = { flares: { cooldown: 12 } };
  heli.altitude = 1.2; heli.yaw = 0;
  const src = { id: 0, tile: heli.tile };
  assert.equal(launchDecoy(g, heli, 'airburst', src), null, 'an airburst shell is not a guided missile');
  assert.equal(launchDecoy(g, heli, 'missile', src), null, 'a ground-attack missile is not anti-aircraft');
  const p = launchDecoy(g, heli, 'aam', src);
  assert.ok(p, 'a guided anti-aircraft missile is decoyed');
  assert.ok(Math.abs(p.z - (heli.z - FLARE_DECOY.back)) < 1e-3 && Math.abs(p.x - heli.x) < 1e-3, 'behind the aircraft (yaw 0: +z forward)');
  assert.equal(launchDecoy(g, heli, 'aam', src), null, 'the charge is spent');
  assert.equal(incoming(g, heli, src, 'flak'), 1, 'and a flak hit in the cooldown is not decoyed either');
  const flares = g.events.filter((e) => e.k === 'flare');
  assert.equal(flares.length, 1);
  assert.equal(flares[0].o, 'launch');
  // without the line, nothing
  const bare = g.spawn(g.civs[0], 'helicopter', hq, 1.4);
  assert.equal(launchDecoy(g, bare, 'aam', src), null);
});

test('flare decoys are deterministic', () => {
  const a = engage('jet_fighter', 600).events.filter((e) => e.k === 'flare' || e.dc).map((e) => [e.k, e.n, e.bx, e.bz]);
  const b = engage('jet_fighter', 600).events.filter((e) => e.k === 'flare' || e.dc).map((e) => [e.k, e.n, e.bx, e.bz]);
  assert.deepEqual(a, b);
});
