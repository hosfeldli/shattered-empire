// wormdeath (2026-12-22, the user on 0.12.0: "There is a worm bug where it continuously explodes after it's killed").
// A worm that burnt to death as it landed stayed in h.worms in its arc phase: every tick it struck the ground again
// (an 'impact' and its damage), splashed and "died" again (another 'die' and another boss kill). Every way the Worm
// dies must now give exactly one 'die', one boss kill, and nothing after it: no impact, eruption or swat (the only
// events its blows and swats come with), no record, no unit, also across a save and restore.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { MISSILE_PROJECT } = await import('../server/sim/actionDefinitions.js');
const { WORM_TYPE, wormBlast, wormClear } = await import('../server/sim/mireWorm.js');

const create = () => new ActionGame({ id: 'wormdeath', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 15 });
const keepBase = (g) => { for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde) b.hp = b.maxHp; };
function bossWave() {
  const g = create(), h = g.horde;
  h.wave = 4; h.phaseEnd = g.time + .1;
  for (let i = 0; i < 3; i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(h.worms.length, 1, 'one worm on wave 5');
  return { g, h, w: h.worms[0] };
}
// the worm's events, each once (g.events keeps a tick's worth)
function watcher(id) {
  const seen = new WeakSet(), log = [];
  return { log, grab(g) { for (const e of g.events) if (!seen.has(e)) { seen.add(e); if (e.k === 'horde' && e.o === 'worm' && e.s === id) log.push(e.ty); } } };
}
function until(g, wt, pred, max = 1500, each) {
  for (let i = 0; i < max; i++) { keepBase(g); each?.(); if (pred()) return; g.tick(); wt.grab(g); g.outbox.length = 0; }
  assert.fail('the worm never got there');
}
const run = (g, wt, ticks) => { for (let i = 0; i < ticks && !g.over; i++) { keepBase(g); g.tick(); wt?.grab(g); g.outbox.length = 0; } };
const at = (w, g) => { const k = Math.min(1, Math.max(0, (g.time - w.t0) / (w.t1 - w.t0))); return { x: w.x0 + (w.x1 - w.x0) * k, z: w.z0 + (w.z1 - w.z0) * k }; };

const PATHS = {
  'shot down in the air': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 1 && w.uid && g.units.get(w.uid));
    const u = g.units.get(w.uid);
    damageActionTarget(g, u, { id: -1, owner: 0, tile: u.tile, x: u.x, z: u.z }, 1e6, 'cannon');
  },
  'shelled on its mound': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 2);
    wormBlast(g, at(w, g), .5, 1e6, 0);
  },
  'a warhead on its mound': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 2);
    wormBlast(g, at(w, g), MISSILE_PROJECT.radius, MISSILE_PROJECT.damage, 0);
  },
  'burnt as it lands': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 1 && w.uid && g.time >= w.t1 - .3);
    w.hp = 1; g.units.get(w.uid).hp = 1;
    until(g, wt, () => w.ph !== 1 || !h.worms.includes(w), 30, () => h.m.FIRE.fill(1));
  },
  'burnt under the ground': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 2 && g.time - w.t0 > .6 && g.time < w.t1 - .5);
    w.hp = 1;
    until(g, wt, () => !h.worms.includes(w), 30, () => h.m.FIRE.fill(1));
  },
  'burnt as it surfaces': (g, h, w, wt) => {
    until(g, wt, () => w.ph === 2 && g.time >= w.t1 - .2);
    w.hp = 1; w.t0 = g.time - .3;   // too soon under for the mound's own burn: the eruption's
    until(g, wt, () => !h.worms.includes(w), 30, () => h.m.FIRE.fill(1));
  },
};

for (const [name, kill] of Object.entries(PATHS)) {
  test(`the Worm ${name}: one death, then nothing`, () => {
    const { g, h, w } = bossWave();
    const wt = watcher(w.id);
    kill(g, h, w, wt);
    wt.grab(g);
    run(g, wt, 400);
    const deaths = wt.log.filter((t) => t === 'die').length;
    assert.equal(deaths, 1, `one death (events: ${wt.log.join(' ')})`);
    const after = wt.log.slice(wt.log.indexOf('die') + 1);
    assert.deepEqual(after, [], 'no blow, eruption or swat after its death');
    assert.ok(!h.worms.includes(w), 'its record is gone');
    assert.ok(![...g.units.values()].some((u) => u.type === WORM_TYPE), 'its unit is gone');
    assert.equal(h.stats.bosses, 1, 'one boss kill');
    assert.equal(h.stats.kills[WORM_TYPE], 1, 'scored once');
  });
}

test('a killed Worm stays dead across a save and restore', () => {
  const { g, h, w } = bossWave();
  const wt = watcher(w.id);
  PATHS['shelled on its mound'](g, h, w, wt);
  wt.grab(g);
  const b = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(stateHash(b), stateHash(g));
  const wb = watcher(w.id);
  run(b, wb, 300);
  assert.deepEqual(wb.log, [], 'nothing of it after the restore');
  assert.equal(b.horde.worms.length, 0);
  assert.equal(b.horde.stats.bosses, 1);
});

test('a save holding a worm killed by the old bug (hp 0, no unit) drops it without another death', () => {
  const { g, h, w } = bossWave();
  const wt = watcher(w.id);
  until(g, wt, () => w.ph === 1 && w.uid);
  // the 0.12.0 state: burnt to death on landing, the record left behind in its arc with no unit
  g.units.delete(w.uid); w.uid = 0; w.hp = 0; w.mass = 0; w.t1 = g.time;
  const b = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  const wb = watcher(w.id);
  run(b, wb, 200);
  assert.deepEqual(wb.log, [], 'no blow and no second death');
  assert.equal(b.horde.worms.length, 0, 'the dead record is dropped');
});

test('a worm cleared by hand (wormClear) leaves nothing behind', () => {
  const { g, h, w } = bossWave();
  const wt = watcher(w.id);
  until(g, wt, () => w.ph === 1 && w.uid);
  const n = wt.log.length;   // wormtarget: the rise and the mark of its rear come before the arc
  wormClear(g, h);
  run(g, wt, 200);
  assert.equal(wt.log.length, n, 'no event after the clear');
  assert.ok(![...g.units.values()].some((u) => u.type === WORM_TYPE));
});
