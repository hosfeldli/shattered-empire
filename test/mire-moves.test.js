// The Mire's moves (miremoves lane, 2026-12-22, server/sim/mireMoves.js, docs/blight/DESIGN.md §11): the wave director gives
// a wave flank surges, breach piles, tendril lunges and tar volleys. Each one triggers on a real defence, is telegraphed
// (a tell event and a phase in which it does nothing) before it acts, names its counter the first time it comes, is
// deterministic, and saves and restores exactly in the middle of a move.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { hordeWire } = await import('../server/sim/horde.js');
const { stageMoves } = await import('../server/sim/devFeedbackScenario.js');
const M = await import('../server/sim/mireMoves.js');
const { movesFor } = await import('../server/sim/hordeDirector.js');
const { mireBlast, mirePour } = await import('../server/sim/mire.js');

const create = () => new ActionGame({ id: 'moves', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999 });
const notes = [];
/** A staged defence (devFeedbackScenario 'fbmoves': works, a line, an exposed gun, a tide) with no staging task. */
function staged() {
  const g = create();
  const r = stageMoves(g);
  assert.ok(!r.error, r.error);
  delete g.tick;   // no staging task (stageMoves installs it on the first tick): the tests force the moves themselves
  const h = g.horde;
  for (const gr of h.groups) gr.at = g.time + 1e6;   // no regular wave groups: only the staged tide
  const notify = g.notify.bind(g);
  g.notify = (c, text, extra) => { notes.push({ c, text, ...extra }); notify(c, text, extra); };
  return { g, h, fb: r.reply.scenario.fb };
}
const keep = (g) => { for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde) b.hp = Math.max(b.hp, b.maxHp * .5); };
const step = (g) => { g.tick(); g.outbox.length = 0; };
/** The move events since the last call (each stamped with the time it was seen). */
const moveEvents = (g, into) => {
  const last = into.seq ?? 0;
  for (const e of g.events) if (e.i > last && e.k === 'horde' && e.o === 'mmove') into.push({ ...e, at: g.time });
  into.seq = g.eventSeq;
};
/** Runs until movesForce(kind) finds a target (the tide reaches the line) or the time runs out. */
function force(g, kind, ticks = 1600) {
  for (let i = 0; i < ticks; i++) {
    if (i % 10 === 0) { const e = M.movesForce(g, g.horde, kind); if (e) return e; }
    keep(g); step(g);
  }
  return null;
}

test('the director gives a wave its moves on the tension curve; none early or on the breather; the tiers raise it', () => {
  assert.equal(movesFor(1, 'veteran', false, .5), 0);
  assert.equal(movesFor(2, 'veteran', false, .5), 0);
  assert.equal(movesFor(11, 'veteran', false, .1), 0, 'the breather wave after a surge');
  assert.ok(movesFor(11, 'veteran', true, .1) > 0, 'the finale always moves');
  assert.ok(movesFor(10, 'veteran', false, .5) > movesFor(12, 'veteran', false, .5), 'the surge brings the most');
  assert.ok(movesFor(12, 'nightmare', false, .99) >= movesFor(12, 'veteran', false, .99));
  assert.ok(movesFor(12, 'recruit', false, .99) <= movesFor(12, 'veteran', false, .99));
});

for (const kind of M.KINDS) {
  test(`${kind}: it triggers on a defence, tells before it acts, names its counter once, and resolves`, () => {
    notes.length = 0;
    const { g, h } = staged();
    const e = force(g, kind);
    assert.ok(e, `${kind} found a target`);
    assert.equal(e.ph, 0, 'it starts as a tell');
    const ev = [];
    moveEvents(g, ev);
    const tell = ev.find((x) => x.ty === kind && x.d === 0);
    assert.ok(tell && tell.gl === 1 && tell.f === e.tl, 'the tell event, seen by everyone, carries its length');
    const notice = notes.filter((n) => n.title && n.text.includes('Counter:'));
    assert.equal(notice.length, 1, 'one notice naming the counter');
    assert.ok(hordeWire(g, false)?.mv?.some((w) => w[0] === e.id && w[1] === M.KINDS.indexOf(kind) && w[2] === 0), 'on the wire as a tell');
    step(g);
    if (kind !== 'volley' && e.ph < 2) assert.ok(h.moves?.some((t) => t.x === e.x && t.z === e.z && t.n >= 60), 'the AI ally sees it (h.moves)');
    // nothing happens before the tell has run its course
    const t0 = e.t0;
    let actedAt = -1;
    for (let i = 0; i < 1200 && e.ph !== 3; i++) {
      keep(g); step(g); moveEvents(g, ev);
      if (actedAt < 0 && e.ph >= 1) actedAt = g.time;
    }
    assert.ok(actedAt < 0 || actedAt >= t0 + e.tl - 1e-6, `acted at ${actedAt}, the tell ran to ${t0 + e.tl}`);
    for (const x of ev) if (x.ty === kind && x.d > 0) assert.ok(x.at >= t0 + e.tl - 1e-6, `a ${kind} stage ${x.d} event at ${x.at}, before the tell ended`);
    assert.equal(e.ph, 3, 'it ran its course');
    const st = h.mv.st[kind];
    assert.equal(st[0], 1);
    assert.equal(st[1] + st[2], 1, 'landed or beaten');
    // a second one of the kind gives no second notice
    notes.length = 0;
    const e2 = force(g, kind);
    if (e2) assert.equal(notes.filter((n) => n.title && n.text.includes('Counter:')).length, 0);
  });
}

test('breach: shelling the pile before it crests collapses it', () => {
  const { g, h } = staged();
  const e = force(g, 'breach');
  assert.ok(e);
  const ev = [];
  for (let i = 0; i < 1200 && e.ph !== 3; i++) {
    keep(g); step(g); moveEvents(g, ev);
    if (e.ph === 1 && e.peak >= 1.5 && i % 10 === 0) mireBlast(g, { x: e.sx, z: e.sz }, 3, 4000, 0);
  }
  assert.equal(e.out, 2, 'beaten');
  assert.ok(ev.some((x) => x.ty === 'breach' && x.d === 2), 'the collapse event');
  assert.ok(!ev.some((x) => x.ty === 'breach' && x.d === 3), 'it never crested');
});

test('lunge: a bulge shot apart in its tell fizzles; a gun behind an infantry screen is not picked', () => {
  const { g, h, fb } = staged();
  const e = force(g, 'lunge');
  assert.ok(e);
  for (let i = 0; i < 60 && e.ph === 0; i++) { mireBlast(g, { x: e.sx, z: e.sz }, 5, 1e5, 0); step(g); }
  assert.equal(e.ph, 3);
  assert.equal(e.out, 2, 'fizzled');
  assert.equal(e.hit || 0, 0);
  // screen the target: rifles round it
  const gun = g.units.get(e.tid);
  if (gun) {
    for (let i = 0; i < 4; i++) g.spawn(g.civs[0], 'rifle_squad', { x: gun.x + Math.cos(i * 1.6) * .9, z: gun.z + Math.sin(i * 1.6) * .9 }, .3);
    for (let i = 0; i < 40; i++) step(g);
    for (let i = 0; i < 20; i++) { mirePour(g, h, fb.tide.x, fb.tide.z, 800, 2.2); const x = M.movesForce(g, h, 'lunge'); if (x) assert.notEqual(x.tid, gun.id, 'the screened gun is not the target'); step(g); }
  }
});

test('moves are deterministic and a match saved in the middle of one restores and continues identically', () => {
  const run = () => { const s = staged(); s.e = force(s.g, 'breach'); return s; };
  const a = run(), b = run();
  assert.ok(a.e && b.e);
  assert.deepEqual(a.h.mv, b.h.mv, 'the same move, the same record');
  assert.equal(stateHash(a.g), stateHash(b.g));
  // into the pile, then save
  for (let i = 0; i < 60; i++) { keep(a.g); step(a.g); }
  assert.ok(a.e.ph === 1 || a.e.ph === 2 || a.e.ph === 3);
  const c = restoreGame(JSON.parse(JSON.stringify(serializeGame(a.g))));
  assert.equal(stateHash(c), stateHash(a.g));
  assert.deepEqual(c.horde.mv, a.h.mv, 'the moves are saved');
  for (let i = 0; i < 200; i++) { keep(a.g); keep(c); step(a.g); step(c); }
  assert.equal(stateHash(c), stateHash(a.g), 'the restored match moves the same');
  assert.deepEqual(c.horde.mv, a.h.mv);
  // a lunge and a volley in their tells survive a save too
  for (const k of ['lunge', 'volley', 'flank']) {
    const s = staged();
    const e = force(s.g, k);
    if (!e) continue;
    const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(s.g))));
    for (let i = 0; i < 150; i++) { keep(s.g); keep(r); step(s.g); step(r); }
    assert.equal(stateHash(r), stateHash(s.g), `${k} restored`);
  }
});

test('a wave plays its planned moves on its own (no forcing) once the Mire presses the defence', () => {
  const { g, h } = staged();
  h.mv.left = 2; h.mv.wave = h.wave; h.mv.next = g.time + 5;
  const ev = [];
  for (let i = 0; i < 2400 && h.mv.left > 0; i++) { keep(g); step(g); moveEvents(g, ev); }
  assert.equal(h.mv.left, 0, 'both moves started');
  assert.ok(ev.filter((x) => x.d === 0).length >= 2);
});
