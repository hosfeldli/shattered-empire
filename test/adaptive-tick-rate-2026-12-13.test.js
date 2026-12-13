// Round 6 (2026-12-13, server engine): adaptive tick rate (server/sim/stepRate.js, ActionGame.tick(span)).
// A step covers 1 or 2 ticks; every system runs once per tick as before except ground motion, which integrates once over a
// 2-tick step. These tests pin: the recorded spans replay to the identical game (and survive save -> restore), game time
// and the per-tick rules (economy, timers) do not depend on the spans, motion covers the same ground at 5 and 10 Hz,
// and the worker's StepClock keeps game time with real time under load.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { stateHash, serializeGame, restoreGame } = await import('../server/sim/persist.js');
const { recordStep, spanAt, slotIn, StepClock } = await import('../server/sim/stepRate.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');

const aiSlots = [{ human: false, difficulty: 'normal', personality: 'warlord' }, { human: false, difficulty: 'normal', personality: 'builder' }];
const make = (slots = aiSlots, seed = 4) => new ActionGame({ id: 'rate', seed, style: 'pangaea', teamSize: 1, slots });
// a fixed pseudo-random span sequence (stands in for the load-driven choice)
const spans = (seed) => { let s = seed >>> 0; return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s % 3 === 0 ? 2 : 1; }; };
const run = (g, ticks, next) => { while (g.tickN < ticks && !g.over) { g.tick(next(g)); g.outbox.length = 0; } };

test('step log: recorded spans read back exactly; tick-slot windows', () => {
  const g = { tickN: 0, stepLog: undefined }, next = spans(7), seq = [];
  while (g.tickN < 400) { const s = next(); seq.push([g.tickN, s]); recordStep(g, s); g.tickN += s; }
  for (const [t, s] of seq) assert.equal(spanAt(g.stepLog, t), s, 'span after tick ' + t);
  assert.ok(g.stepLog.length < seq.length, 'consecutive 2-tick steps share one run');
  assert.equal(spanAt(undefined, 5), 1);
  // slotIn(k, p, n): one of k .. k+n-1 is a multiple of p; n = 1 is the classic k % p === 0
  for (let k = 0; k < 40; k++) for (const p of [2, 3, 7, 13]) {
    assert.equal(slotIn(k, p, 1), k % p === 0);
    assert.equal(slotIn(k, p, 2), k % p === 0 || (k + 1) % p === 0);
  }
});

test('tick() is the classic one-tick step and records nothing', () => {
  const a = make(), b = make();
  for (let i = 0; i < 200; i++) { a.tick(); a.outbox.length = 0; b.tick(1); b.outbox.length = 0; }
  assert.equal(stateHash(a), stateHash(b));
  assert.equal(a.stepLog, undefined);
  assert.equal(a.tickN, 200);
});

test('mixed spans are deterministic, replay from the log and survive save -> restore', () => {
  const a = make(), b = make();
  run(a, 700, spans(11));
  assert.ok(a.stepLog?.length > 0);
  // a replay of the recorded spans gives the identical game
  run(b, 700, (g) => spanAt(a.stepLog, g.tickN));
  assert.equal(a.tickN, b.tickN);
  assert.equal(stateHash(a), stateHash(b), 'replayed from the step log');
  // save mid-match, restore, continue both with the same spans
  const copy = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.deepEqual(copy.stepLog, a.stepLog);
  const next = spans(23), seq = [];
  for (let i = 0; i < 150; i++) seq.push(next());
  for (const s of seq) { a.tick(s); a.outbox.length = 0; copy.tick(s); copy.outbox.length = 0; }
  assert.equal(stateHash(copy), stateHash(a), 'restored and uninterrupted games stay identical');
});

test('game time, economy and timers do not depend on the step spans', () => {
  // no AI and no orders: nothing moves, so every per-tick system sees the same world at 5 and 10 Hz motion
  const humans = [{ human: true }, { human: true }];
  const a = make(humans, 9), b = make(humans, 9), c = make(humans, 9);
  run(a, 600, () => 1); run(b, 600, () => 2); run(c, 600, spans(5));
  for (const g of [b, c]) {
    assert.equal(g.tickN, 600); assert.equal(g.time, a.time);
    for (let i = 0; i < a.civs.length; i++) assert.deepEqual(g.civs[i].res, a.civs[i].res, 'resources of civ ' + i);
    assert.equal(g.weather.time ?? 0, a.weather.time ?? 0);
  }
});

test('motion covers the same ground at 5 and 10 Hz, velocity in units per second', () => {
  const humans = [{ human: true }, { human: true }];
  const order = (g) => {
    const u = [...g.units.values()].find((x) => x.owner === 0 && !ACTION_UNITS[x.type].air && ACTION_UNITS[x.type].move === 'infantry');
    const goal = { x: u.x + 6, z: u.z + 2 };
    for (let k = 0; k < 20 && !g.nav.canStand(goal.x, goal.z, ACTION_UNITS[u.type]); k++) { goal.x -= .3; goal.z += .2; }
    const r = g.command(0, { c: 'move', units: [u.id], point: goal });
    assert.ok(!r?.error, r?.error);
    return u.id;
  };
  const a = make(humans, 12), b = make(humans, 12);
  const ia = order(a), ib = order(b);
  const ua = a.units.get(ia), ub = b.units.get(ib), x0 = ua.x, z0 = ua.z;
  const speed = [];
  for (let i = 0; i < 20; i++) { a.tick(2); a.outbox.length = 0; const v = Math.hypot(ua.vx, ua.vz); if (v > 0) speed.push(v); }
  run(b, a.tickN, () => 1);
  const da = Math.hypot(ua.x - x0, ua.z - z0), db = Math.hypot(ub.x - x0, ub.z - z0);
  assert.ok(db > .5, 'the unit moved (' + db + ')');
  assert.ok(Math.abs(da - db) < .2 + db * .05, `5 Hz ${da.toFixed(3)} vs 10 Hz ${db.toFixed(3)}`);
  assert.ok(Math.max(...speed) < ACTION_UNITS[ua.type].speed * 1.6, 'velocity is per second, not per step');
});

test('StepClock: 1-tick steps while the match keeps up, 2-tick steps under load, game time keeps real time', () => {
  const sim = (costMs, seconds = 30) => {
    // virtual worker: intervals every 100 ms, or back to back when one overruns; a 2-tick step costs 1.3x a 1-tick step
    const clock = new StepClock();
    let now = 0, ticks = 0, steps = 0, twos = 0;
    while (now < seconds * 1000) {
      clock.accrue(now, 1);
      let spent = 0, n = 0;
      for (let span; (span = clock.next(spent, n === 0));) {
        const ms = span === 2 ? costMs * 1.3 : costMs;
        clock.done(span, ms); spent += ms; ticks += span; steps++; n++; if (span === 2) twos++;
      }
      now += Math.max(100, spent);
    }
    return { speed: ticks / 10 / (now / 1000), hz: steps / (now / 1000), twos: twos / steps };
  };
  const light = sim(40), mid = sim(115), heavy = sim(150), over = sim(300);
  assert.equal(light.twos, 0); assert.ok(Math.abs(light.speed - 1) < .02, JSON.stringify(light));
  assert.ok(mid.twos > 0 && mid.twos < .5 && mid.speed > .97, JSON.stringify(mid));
  assert.ok(heavy.speed > .95 && heavy.hz >= 4.9 && heavy.hz < 8, JSON.stringify(heavy));
  // beyond what 2-tick steps absorb the match runs slower than real time (as before), at 5 Hz motion
  assert.ok(over.speed < .8 && over.twos > .9, JSON.stringify(over));
  const fixed = new StepClock({ adaptive: false }); fixed.accrue(0, 1); fixed.accrue(500, 1);
  assert.equal(fixed.next(0, true), 1, 'adaptive off: 1-tick steps only');
});
