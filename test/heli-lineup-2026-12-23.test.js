// fb/heli (2026-12-23): attack helicopters stop circling a ground target, hover at standoff, turn the nose onto it
// and fire only inside a small nose cone; the hold state lives in u.heliHold (a UNIT_KEYS field).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt, dxBetween, distance } = await import('../server/sim/actionNavigation.js');
const { WEAPON_KEYS } = await import('../server/sim/weapons.js');
const { UNIT_KEYS } = await import('../server/sim/unitShape.js');
const { LINE_UP } = await import('../server/sim/actionAir.js');
const ROCKETS = WEAPON_KEYS.indexOf('rockets');

function reindex(g) { g.movers.clear(); for (const u of g.units.values()) if (!ACTION_UNITS[u.type].air) g.movers.add(u); }
function place(g, owner, type, p) { const u = g.spawn(g.civs[owner], type, p, .5); u.x = p.x; u.z = p.z; u.tile = tileAt(u.x, u.z); reindex(g); return u; }
function duel(seed) {
  const g = new ActionGame({ id: 'heli-lineup', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  g.units.clear(); g.projectiles.clear(); reindex(g);
  for (const c of g.civs) c.revealAll = true;
  g.sees = () => true;
  const s = g.sites.find((x) => x.slots && x.owner < 0) || g.sites[2];
  const tank = place(g, 1, 'tank', { x: s.x, z: s.z });
  Object.assign(tank, { mode: 'guard', stance: 'holdFire', braced: true });
  tank.maxHp = tank.hp = 1e5;
  const h = place(g, 0, 'helicopter', { x: s.x - 5, z: s.z + .4 });
  Object.assign(h, { altitude: 1.65, fuel: 999, grounded: false });
  g.command(0, { c: 'airMission', mission: 'attack', units: [h.id], target: tank.id });
  return { g, h, tank };
}
const ang = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));

test('heliHold is a declared unit field', () => assert.ok(UNIT_KEYS.includes('heliHold')));

test('an attacking helicopter hovers at standoff and launches only with its nose on the target', () => {
  for (const seed of [41, 7]) {
    const { g, h, tank } = duel(seed);
    const errs = [], dist = [];
    let held = 0;
    for (let i = 0; i < 400; i++) {
      g.tick(); h.fuel = 999;
      if (h.heliHold) held++;
      for (const e of g.events.splice(0)) if (e.k === 'launch' && e.s === h.id && e.w === ROCKETS) {
        errs.push(Math.abs(ang(h.yaw, Math.atan2(dxBetween(h.x, tank.x), tank.z - h.z))));
        dist.push(distance(h, tank));
      }
    }
    assert.ok(errs.length >= 8, `seed ${seed}: ${errs.length} launches`);
    assert.ok(Math.max(...errs) <= LINE_UP.cone + 1e-6, `seed ${seed}: nose error ${Math.max(...errs)}`);
    const range = ACTION_UNITS.helicopter.range;
    for (const d of dist) assert.ok(d <= range + .05, `seed ${seed}: fired from ${d}`);
    assert.ok(held > 200, `seed ${seed}: held for ${held} ticks`);
    assert.ok(tank.hp < 1e5, 'tank took damage');
  }
});

test('the hold is released once the target is gone', () => {
  const { g, h, tank } = duel(41);
  for (let i = 0; i < 120; i++) { g.tick(); h.fuel = 999; g.events.length = 0; }
  assert.ok(h.heliHold, 'holding during the attack');
  tank.hp = 0; g.units.delete(tank.id);
  for (let i = 0; i < 60; i++) { g.tick(); h.fuel = 999; g.events.length = 0; }
  assert.equal(h.heliHold, undefined);
});
