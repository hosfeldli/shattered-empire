// The Worm (2026-12-19, server/sim/mireWorm.js): on a boss wave part of the Mire fuses into a tar worm that leaps over
// the lines, splashes back into the field, burrows under the ground and erupts again. Its mass trades with the field,
// it is a target only above ground, a blast on its mound reaches it, and it saves and restores exactly.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { hordeWire } = await import('../server/sim/horde.js');
const { WORM, WORM_TYPE, wormBlast } = await import('../server/sim/mireWorm.js');

const create = () => new ActionGame({ id: 'worm', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 15 });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const keepBase = (g) => { for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde) b.hp = b.maxHp; };
const bossWave = (g) => { const h = g.horde; h.wave = 4; h.phaseEnd = g.time + .1; run(g, 3); return h; };

test('a boss wave of the Mire brings the Worm instead of a surge; it gathers, rises and leaps', () => {
  const g = create();
  const h = bossWave(g);
  assert.equal(h.wave, 5);
  assert.equal(h.worms.length, 1, 'one worm on wave 5');
  assert.ok(h.groups.some((gr) => gr.worm === h.worms[0].id), 'its mass pours with the wave');
  const events = [];
  let unitSeen = false, wired = null;
  run(g, 600, () => {
    keepBase(g);
    for (const e of g.events) if (e.k === 'horde' && e.o === 'worm' && !events.some((x) => x.i === e.i)) events.push(e);
    const w = h.worms[0];
    if (w?.uid && g.units.get(w.uid)?.type === WORM_TYPE) unitSeen = true;
    const out = hordeWire(g, false);
    if (out?.wm) wired = out.wm;
    return !(events.some((e) => e.ty === 'impact') && events.some((e) => e.ty === 'erupt'));
  });
  assert.ok(events.some((e) => e.ty === 'rise'), 'it rose');
  assert.ok(events.some((e) => e.ty === 'impact'), 'it struck the ground');
  assert.ok(events.some((e) => e.ty === 'erupt'), 'it erupted from under the ground');
  assert.ok(unitSeen, 'a targetable unit stands for it above ground');
  assert.ok(Array.isArray(wired) && wired[0].length === 11, 'the horde block carries it (wm)');
});

test('the Worm splashes into the field on impact and is out of reach under the ground, except for a shell on its mound', () => {
  const g = create();
  const h = bossWave(g);
  let before = 0;
  run(g, 900, () => {
    keepBase(g);
    const w = h.worms[0];
    if (w && w.ph === 1) before = h.m.total;
    return !(w && w.ph === 2);
  });
  const w = h.worms[0];
  assert.ok(w && w.ph === 2, 'burrowing');
  assert.equal(w.uid, 0, 'no unit while under the ground');
  assert.ok(h.m.total > before, 'the splash poured tar into the field');
  const hp = w.hp, k = Math.min(1, (g.time - w.t0) / (w.t1 - w.t0));
  const at = { x: w.x0 + (w.x1 - w.x0) * k, z: w.z0 + (w.z1 - w.z0) * k };
  wormBlast(g, at, .5, 100, 0);
  assert.ok(h.worms.length === 0 || h.worms[0].hp < hp, 'a blast on the mound hurts it');
  assert.ok(hp <= WORM.hp * (h.mHp || 1) + 1e-6);
});

test('the Worm saves and restores exactly', () => {
  const a = create();
  bossWave(a);
  run(a, 80, () => keepBase(a));
  const b = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.equal(stateHash(b), stateHash(a));
  run(a, 120); run(b, 120);
  assert.equal(stateHash(b), stateHash(a), 'restored match diverged');
  assert.deepEqual(b.horde.worms, a.horde.worms);
});
