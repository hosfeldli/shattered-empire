// wormtarget (2026-12-22): the first Worm killed the AI ally's headquarters on wave 5-6. It leapt the lines for the
// nearest structure, landed on the headquarters and drank its health back under the ground between blows. Now
// (server/sim/mireWorm.js): before WORM.hqWave it fights the line (field works and the army first) and keeps clear of
// every headquarters; it rears up and marks its landing spot before each leap (a window in which it is a target); the
// damage it takes persists (it drinks back only what it splashed); and from WORM.hqWave the base is fair game again.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { hordeWire } = await import('../server/sim/horde.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { WORM, WORM_TYPE, wormHunts, wormRear } = await import('../server/sim/mireWorm.js');

const create = () => new ActionGame({ id: 'wormtarget', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 15 });
const towns = (g) => [...g.buildings.values()].filter((b) => b.type === 'town' && !g.civs[b.owner]?.horde && b.hp > 0);
const keepBase = (g) => { for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde) b.hp = b.maxHp; };
const keepHq = (g) => { for (const b of towns(g)) b.hp = b.maxHp; };
const dist = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);
/** A boss wave (wave = the surge wave: 5, 10, 15 ...): its first worm. */
function bossWave(wave = 5) {
  const g = create(), h = g.horde;
  h.wave = wave - 1; h.phaseEnd = g.time + .1;
  for (let i = 0; i < 3; i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(h.wave, wave);
  assert.ok(h.worms.length >= 1, 'a worm on the boss wave');
  return { g, h, w: h.worms[0] };
}
/** Steps, collecting the worm's events once each; each() runs before every tick (false stops). */
function run(g, w, ticks, each) {
  const seen = new WeakSet(), log = [];
  for (let i = 0; i < ticks && !g.over; i++) {
    if (each?.(i) === false) break;
    g.tick();
    for (const e of g.events) if (!seen.has(e)) { seen.add(e); if (e.k === 'horde' && e.o === 'worm' && e.s === w.id) log.push({ ...e, at: g.time }); }
    g.outbox.length = 0;
  }
  return log;
}
/** Clears the board round it: every player unit and structure but the headquarters (and `keep`) leaves play. */
function clearBoard(g, keep) {
  for (const b of [...g.buildings.values()]) if (!g.civs[b.owner]?.horde && b.type !== 'town') g.removeBuilding(b);
  for (const u of [...g.units.values()]) if (!g.civs[u.owner]?.horde && u !== keep) g.units.delete(u.id);
}
/** Waits for the worm's first rear and puts it (and the spot it marked) beside the player's headquarters. */
function besideHq(g, h, w, off = 4) {
  run(g, w, 1500, () => { keepBase(g); return w.ph !== 3; });
  assert.equal(w.ph, 3, 'it reared up');
  const hq = towns(g)[0];
  w.x0 = w.x1 = hq.x + off; w.z0 = w.z1 = hq.z;
  const u = g.units.get(w.uid);
  u.x = w.x0; u.z = w.z0;
  return hq;
}

test('the gate: the Worm hunts headquarters only from WORM.hqWave, and rears for less as the waves go on', () => {
  assert.equal(wormHunts(5), false);
  assert.equal(wormHunts(10), false);
  assert.equal(wormHunts(WORM.hqWave), true);
  assert.equal(wormHunts(30), true);
  assert.ok(wormRear(5) > wormRear(15) && wormRear(15) > wormRear(WORM.rearLate) - 1e-9);
  assert.equal(wormRear(40), WORM.rear[1]);
});

test('before each leap it rears up as a target, marks the spot, and lands on that spot', () => {
  const { g, h, w } = bossWave(5);
  let rearSeen = 0, wired = null, hits = 0;
  const log = run(g, w, 1500, () => {
    keepBase(g);
    if (w.ph === 3) {
      const u = g.units.get(w.uid);
      assert.ok(u && u.type === WORM_TYPE && u.hp > 0, 'a live unit stands for it while it rears');
      assert.ok(Math.abs(u.x - w.x0) < 1e-6 && Math.abs(u.z - w.z0) < 1e-6, 'standing where it rose');
      rearSeen++;
      wired ??= hordeWire(g, false)?.wm?.find((r) => r[0] === w.id);
    }
    if (w.ph === 2 && w.cyc > hits) hits = w.cyc;
    return h.worms.includes(w) && hits < 3;
  }).filter((e) => e.ty !== 'swat');
  assert.ok(rearSeen >= wormRear(5) * 10 - 2, 'it reared for about wormRear seconds before the first leap');
  assert.ok(wired && wired[1] === 0, 'the wire sends the rear as phase 0 (the client\'s rearing coil)');
  const marks = log.filter((e) => e.ty === 'mark'), impacts = log.filter((e) => e.ty === 'impact');
  assert.ok(impacts.length >= 2, 'it leapt more than once');
  for (const im of impacts) {
    const mk = marks.filter((m) => m.at < im.at).pop();
    assert.ok(mk, 'every impact was marked first');
    assert.ok(Math.abs(mk.bx - im.bx) < 1e-6 && Math.abs(mk.bz - im.bz) < 1e-6, 'it lands on the spot it marked');
    assert.ok(im.at - mk.at >= wormRear(5) + WORM.arcTime[0] - .2, 'the mark comes a rear and an arc before the blow');
    assert.equal(mk.d, Math.round(wormRear(5) * 10), 'the mark carries the rear (tenths of a second)');
  }
});

test('on wave 5 it never lands within WORM.hqClear of a headquarters, even when one is all that is left near it', () => {
  const { g, h, w } = bossWave(5);
  const hq = besideHq(g, h, w, WORM.hqClear + .5);
  clearBoard(g);
  const log = run(g, w, 1200, () => { keepHq(g); return h.worms.includes(w); });
  const blows = log.filter((e) => e.ty === 'mark' || e.ty === 'impact' || e.ty === 'erupt');
  assert.ok(blows.length >= 3, 'it went on fighting');
  for (const e of blows) assert.ok(dist({ x: e.bx, z: e.bz }, hq) >= WORM.hqClear - 1e-3, `${e.ty} at ${dist({ x: e.bx, z: e.bz }, hq).toFixed(2)} from the headquarters`);
});

test('on wave 5 it leaps for the line (works and units) before a nearer headquarters', () => {
  const { g, h, w } = bossWave(5);
  const hq = besideHq(g, h, w, 3.5);
  // one squad 9.5 out: from the worm (3.5 out) the headquarters is nearer, the squad is what it goes for
  const squad = [...g.units.values()].find((u) => u.owner === hq.owner && !u.inside && !(u.altitude > 0));
  assert.ok(squad, 'a player unit');
  clearBoard(g, squad);
  const sx = hq.x + 9.5, sz = hq.z;
  const log = run(g, w, 400, () => {
    keepBase(g);
    squad.x = sx; squad.z = sz; squad.hp = squad.maxHp;
    return !log0(w);
  });
  const mk = log.filter((e) => e.ty === 'mark');
  assert.ok(mk.length >= 1);
  const last = mk[mk.length - 1];
  assert.ok(dist({ x: last.bx, z: last.bz }, { x: sx, z: sz }) < 1.5, 'it marked the squad\'s spot, not the headquarters');
});
const log0 = (w) => w.ph === 3 && w.cyc >= 1;   // its second rear (after one impact and a burrow)

test('from WORM.hqWave a headquarters is fair game: it lands on one beside it', () => {
  const { g, h, w } = bossWave(WORM.hqWave);
  assert.ok(wormHunts(w.wave));
  const hq = besideHq(g, h, w, WORM.hqClear + .5);
  clearBoard(g);
  const log = run(g, w, 900, () => { keepHq(g); return h.worms.includes(w); });
  const near = log.filter((e) => (e.ty === 'impact' || e.ty === 'erupt') && dist({ x: e.bx, z: e.bz }, hq) < WORM.hqClear);
  assert.ok(near.length >= 1, 'it struck at the headquarters');
});

test('on wave 5 its blows reach a headquarters at WORM.hqWard only', () => {
  const { g, h, w } = bossWave(5);
  const hq = besideHq(g, h, w, 0);
  // stand it on the headquarters and let the eruption land there (as if it had been pushed onto it)
  let before = 0, after = 0;
  run(g, w, 400, () => {
    if (w.ph === 2 && !before) { w.x1 = hq.x; w.z1 = hq.z; w.t1 = g.time + .1; hq.hp = hq.maxHp; before = hq.hp; }
    if (before && w.ph === 3) { after = hq.hp; return false; }
    return h.worms.includes(w);
  });
  assert.ok(before > 0 && after > 0, 'it erupted on the headquarters');
  const full = WORM.erupt.building * (h.mDmg || 1);
  assert.ok(before - after <= full * WORM.hqWard + 1, `it took ${before - after}, at most ${full * WORM.hqWard}`);
});

test('its wounds persist: under the ground it drinks back the splash, not the damage the guns did', () => {
  const { g, h, w } = bossWave(5);
  run(g, w, 1500, () => { keepBase(g); return w.ph !== 3; });
  const u = g.units.get(w.uid);
  const hp0 = u.hp;
  damageActionTarget(g, u, { id: -1, owner: 0, tile: u.tile, x: u.x, z: u.z }, w.maxHp * .4, 'cannon');
  const hit = hp0 - u.hp;
  assert.ok(hit > w.maxHp * .1, 'the shot told');
  let wd = 0, peakUnder = 0;
  run(g, w, 300, () => {
    keepBase(g);
    if (w.ph === 2) { wd = Math.max(wd, w.wd); peakUnder = Math.max(peakUnder, w.hp); }
    return !(w.ph === 3 && w.cyc >= 1) && h.worms.includes(w);
  });
  assert.ok(wd >= hit * (1 - WORM.mend) - 1, `the wound stays (${wd})`);
  assert.ok(peakUnder <= w.maxHp - hit * (1 - WORM.mend) + 1, `it never drank past its wounds (${peakUnder} of ${w.maxHp})`);
});

test('shot dead while it rears: one death and nothing after it', () => {
  const { g, h, w } = bossWave(5);
  run(g, w, 1500, () => { keepBase(g); return w.ph !== 3; });
  const u = g.units.get(w.uid);
  const seq = g.eventSeq;   // g.events still holds the rise and the mark of the tick it reared on
  damageActionTarget(g, u, { id: -1, owner: 0, tile: u.tile, x: u.x, z: u.z }, 1e6, 'cannon');
  const log = run(g, w, 120, () => keepBase(g)).filter((e) => e.i > seq);
  assert.deepEqual(log.map((e) => e.ty), ['die']);
  assert.ok(!h.worms.includes(w));
  assert.equal(h.stats.bosses, 1);
});

test('a rearing worm saves and restores exactly', () => {
  const { g: a, h, w } = bossWave(5);
  run(a, w, 1500, () => { keepBase(a); return w.ph !== 3; });
  const b = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.equal(stateHash(b), stateHash(a));
  for (let i = 0; i < 150; i++) { a.tick(); b.tick(); a.outbox.length = 0; b.outbox.length = 0; }
  assert.equal(stateHash(b), stateHash(a), 'restored match diverged');
  assert.deepEqual(b.horde.worms, a.horde.worms);
});
