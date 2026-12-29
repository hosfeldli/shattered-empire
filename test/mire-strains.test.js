// The Mire overhaul (fb/mire, 2026-12-28; server/sim/mireStrains.js, horde.js, docs/blight/DESIGN.md §13):
//  - strains: Brutes (breakers: they telegraph a slam and smash structures; small arms barely hurt them) and Spitters
//    (artillery: a reticle, a glob over the slick that bursts and lands alive), born only at the hives, their worth taken
//    off the wave's mass, scored when they die, saved and restored exactly;
//  - beats: a wave comes as a vanguard, a main body and a crest instead of a flat stream;
//  - the rot: the Mire runs faster on a hive's rot, and armed troops standing on it push it back.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { beatOf, ROT_PUSH } = await import('../server/sim/horde.js');
const S = await import('../server/sim/mireStrains.js');
const { mireClear, mirePour, mireState } = await import('../server/sim/mire.js');
const { HORDE } = await import('../server/sim/hordeDefs.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { tileAt, TILE_X, TILE_Z } = await import('../server/sim/actionNavigation.js');

const create = (seed = 5) => new ActionGame({ id: 'strains', seed, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999 });
const step = (g, n = 1) => { for (let i = 0; i < n && !g.over; i++) { g.tick(); g.outbox.length = 0; } };
const events = (g, from, o) => g.events.filter((e) => e.i > from && e.k === 'horde' && (!o || e.o === o));
const town = (g) => [...g.buildings.values()].find((b) => b.owner === 0 && b.type === 'town');
/** A strain of kind k standing at (x, z) (as a wave group's pool would bring it). */
function strainAt(g, k, x, z) {
  const h = g.horde, n0 = S.strainState(h).list.length;
  S.strainsSpawn(g, h, { x, z, st: k === 'brute' ? [1, 0] : [0, 1] });
  const s = h.st.list[n0];
  assert.ok(s, `a ${k} was born`);
  const u = g.units.get(s.uid);
  u.x = x; u.z = z; u.tile = tileAt(x, z); s.tile = u.tile; s.ready = g.time;
  return { s, u };
}
/** A player unit of `type` standing at (x, z). */
function unitAt(g, type, x, z) {
  const u = g.spawn(g.civs[0], type, town(g), 2);
  assert.ok(u, `${type} spawned`);
  u.x = x; u.z = z; u.tile = tileAt(x, z); u.orders = []; u.goal = null; u.path = [];
  return u;
}
const quiet = (g) => { for (const gr of g.horde.groups) gr.at = g.time + 1e6; };

test('strainsFor: none before a strain\'s wave or without a nest; more with nests and waves; never past the cap', () => {
  const g = create(), h = g.horde;
  assert.deepEqual(S.strainsFor(h, 2, 3), [0, 0, 0, 0, 0], 'none before wave 3');
  assert.deepEqual(S.strainsFor(h, 9, 0), [0, 0, 0, 0, 0], 'no nest, no strains');
  const [b3, s3] = S.strainsFor(h, 3, 1);
  assert.equal(b3, 1); assert.equal(s3, 0, 'spitters from wave 5');
  assert.ok(S.strainsFor(h, 12, 3)[0] > S.strainsFor(h, 4, 3)[0], 'more brutes later');
  assert.ok(S.strainsFor(h, 6, 3)[1] > S.strainsFor(h, 6, 1)[1], 'more spitters from more nests');
  assert.ok(S.strainsFor(h, 80, 9)[0] <= S.STRAINS.brute.max && S.strainsFor(h, 80, 9)[1] <= S.STRAINS.spitter.max, 'capped');
});

test('strainsFor: every strain is introduced by wave 6, one specimen before it comes in numbers (fb/tidemass)', () => {
  const g = create(), h = g.horde;
  const K = { brute: 0, spitter: 1, bulwark: 2, delver: 3, swarm: 4 };
  const firstWave = (k) => { for (let w = 1; w <= 12; w++) if (S.strainsFor(h, w, 3)[K[k]] > 0) return w; return 99; };
  for (const k of Object.keys(K)) assert.ok(firstWave(k) <= 6, k + ' by wave 6 (first at ' + firstWave(k) + ')');
  assert.equal(S.strainsFor(h, 4, 3)[K.spitter], 1, 'a single spitter on its introduction, whatever the nests');
  assert.equal(S.strainsFor(h, 5, 3)[K.bulwark], 1, 'a single bulwark');
  assert.equal(S.strainsFor(h, 6, 3)[K.delver], 1, 'a single delver');
  assert.ok(S.strainsFor(h, 6, 3)[K.spitter] > 1, 'spitters in numbers from their full wave');
  assert.deepEqual(S.strainsFor(h, 5, 0), [0, 0, 0, 0, 0], 'still none without a nest');
});

test('beats: a wave builds from a vanguard through the main body to the crest; early waves come as one body', () => {
  const count = 10, window = 12;
  const beats = [], times = [];
  for (let g = 0; g < count; g++) { const [b, t] = beatOf(8, g, count, window); beats.push(b); times.push(t); }
  assert.deepEqual([...new Set(beats)], [0, 1, 2], 'three beats in order');
  for (let i = 1; i < count; i++) assert.ok(times[i] >= times[i - 1], 'in time order');
  const lastVan = times[beats.lastIndexOf(0)], firstMain = times[beats.indexOf(1)], lastMain = times[beats.lastIndexOf(1)], firstCrest = times[beats.indexOf(2)];
  assert.ok(firstMain - lastVan > 2 && firstCrest - lastMain > 2, 'a gap between the beats');
  for (let g = 0; g < count; g++) assert.equal(beatOf(2, g, count, window)[0], 1, 'wave 2: one body');
});

test('a wave brings strains from its hives only, says so, takes their worth off the mass, and announces its beats', () => {
  const g = create(), h = g.horde;
  const notes = [];
  const notify = g.notify.bind(g);
  g.notify = (c, text, extra) => { notes.push(text); notify(c, text, extra); };
  step(g, 5);
  assert.ok(h.hives.length > 0, 'hives at the start');
  h.wave = 6; h.phaseEnd = g.time;   // wave 7 starts on the next tick
  step(g);
  assert.equal(h.wave, 7);
  const carried = h.groups.filter((gr) => gr.st);
  assert.ok(carried.length > 0, 'some groups carry strains');
  assert.ok(carried.every((gr) => gr.hive > 0), 'only groups that rose at a hive');
  const carried0 = carried.map((gr) => gr.st.slice());
  const brutes = carried.reduce((n, gr) => n + gr.st[0], 0), spitters = carried.reduce((n, gr) => n + gr.st[1], 0);
  assert.ok(brutes > 0 && spitters > 0, 'brutes and spitters on wave 7');
  assert.ok(notes.some((t) => /Wave 7\b.*Brute/.test(t)), 'the wave notice names them');
  assert.ok(h.groups.some((gr) => gr.beat === 0) && h.groups.some((gr) => gr.beat === 2), 'vanguard and crest groups');
  // run until every group has risen: the strains step out of their pools, the first time with a counter notice
  const e0 = g.eventSeq;
  for (let i = 0; i < 900 && (h.groups.some((gr) => gr.st) || !events(g, e0, 'beat').some((e) => e.d === 2)); i++) step(g);
  assert.ok(!h.groups.some((gr) => gr.st), 'all strains born');
  // mire2: every strain that walks out is born ('born'); a delver digs in instead ('dig' or, with nothing to dig to, walks)
  const all = carried0.reduce((n, st) => n + st.reduce((a, b) => a + b, 0), 0), delvers = carried0.reduce((n, st) => n + (st[3] || 0), 0);
  const born = events(g, e0, 'strain').filter((e) => e.ty === 'born').length, dug = events(g, e0, 'strain').filter((e) => e.ty === 'dig').length;
  assert.ok(born >= all - delvers && born + dug <= all, `born ${born}, dug ${dug} of ${all}`);
  assert.ok(notes.some((t) => t.includes('anti-tank')) && notes.some((t) => t.includes('Outrange')), 'each strain names its counter');
  const beatsSeen = events(g, e0, 'beat').map((e) => e.d);
  assert.deepEqual(beatsSeen, [1, 2], 'the main body, then the crest');
  assert.ok(S.strainsLeft(h) > 0, 'strains count toward the wave');
  // with every hive burned the next wave brings none
  mireClear(g, h);
  assert.equal(S.strainsLeft(h), 0, 'cleared with the field');
  for (const v of h.hives) { const u = g.units.get(v.id); if (u) g.units.delete(u.id); }
  step(g, 2);
  h.phase = 'breather'; h.phaseEnd = g.time; h.groups.length = 0;
  step(g);
  assert.ok(!h.groups.some((gr) => gr.st), 'no hives, no strains');
});

test('a brute telegraphs its slam, then smashes the structure in front of it; small arms barely hurt it', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 4; h.mHp = 1; h.mDmg = 1;
  const b = town(g);
  const { u } = strainAt(g, 'brute', b.x + 1.2, b.z);
  const hp0 = b.hp, e0 = g.eventSeq;
  let slamAt = -1, windAt = -1;
  for (let i = 0; i < 60 && slamAt < 0; i++) {
    step(g);
    for (const e of events(g, e0)) {
      if (e.o === 'windup' && e.s === u.id && windAt < 0) { windAt = g.time; assert.equal(e.ty, 'slam'); assert.ok(e.f >= .8, 'a telegraph of most of a second'); }
      if (e.o === 'slam' && e.s === u.id) slamAt = g.time;
    }
  }
  assert.ok(windAt >= 0 && slamAt >= 0, 'it wound up and slammed');
  assert.ok(slamAt - windAt >= S.STRAINS.brute.windup - .15, 'the blow lands after the telegraph');
  assert.ok(b.hp < hp0 - S.STRAINS.brute.dmg * 2, 'the structure took the heavy blow');
  // its hide: a rifle does a fraction of what it does to a spitter, an anti-tank gun the same
  const { u: sp } = strainAt(g, 'spitter', b.x - 4, b.z + 4);
  const shooter = unitAt(g, 'rifle_squad', b.x - 2, b.z + 2);
  const hit = (target, weapon) => { const before = target.hp; damageActionTarget(g, target, shooter, 40, weapon); return before - target.hp; };
  const rb = hit(u, 'rifle'), rs = hit(sp, 'rifle');
  assert.ok(rb > 0 && rb < rs * .6, `small arms on the brute ${rb} vs the spitter ${rs}`);
  const ab = hit(u, 'atgun');
  assert.ok(ab > rb * 2, `anti-tank fire in full: ${ab} vs small arms ${rb}`);
});

test('a spitter marks its aim, lobs a glob over the slick, and the tar lands alive where it burst', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 6;
  const b = town(g);
  const troop = unitAt(g, 'rifle_squad', b.x + 3, b.z + 3);
  const { u } = strainAt(g, 'spitter', b.x + 3 + 4.5, b.z + 3);
  const hp0 = troop.hp, e0 = g.eventSeq, m = mireState(h);
  const mass = () => m.D.reduce((a, v) => a + v, 0), mass0 = mass();
  let land = null, wind = null, glob = null;
  for (let i = 0; i < 80 && !land; i++) {
    troop.x = b.x + 3; troop.z = b.z + 3; troop.tile = tileAt(troop.x, troop.z); troop.orders = []; troop.goal = null;
    step(g);
    for (const e of events(g, e0)) {
      if (e.s !== u.id) continue;
      if (e.o === 'windup' && !wind) wind = e;
      if (e.o === 'sglob' && !glob) glob = { ...e, at: g.time };
      if (e.o === 'sland' && !land) land = { ...e, at: g.time };
    }
  }
  assert.ok(wind && wind.ty === 'spit', 'a reticle first');
  assert.ok(Math.hypot(wind.bx - troop.x, wind.bz - troop.z) < .2, 'aimed at the troops');
  assert.ok(glob && land && land.at - glob.at >= S.STRAINS.spitter.flight - .15, 'the glob flies before it lands');
  assert.ok(troop.hp < hp0, 'the troops are hurt');
  assert.ok(land.f > 0 && mass() >= mass0 + land.f * .9, 'the tar landed alive');
});

test('a dead brute scores, pays, and bursts back into the slick; burning ground hurts strains', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 4;
  const b = town(g);
  const { u } = strainAt(g, 'brute', b.x + 6, b.z + 6);
  const shooter = unitAt(g, 'rifle_squad', b.x + 3, b.z + 3);
  const total0 = mireState(h).total, m0 = g.civs[0].res.materials, e0 = g.eventSeq;
  damageActionTarget(g, u, shooter, 1e5, 'atgun');
  assert.ok(!g.units.has(u.id), 'it died');
  assert.equal(h.stats.kills.blight_brute, 1, 'scored');
  assert.ok(g.civs[0].res.materials > m0, 'the bounty is paid');
  step(g);
  assert.equal(S.strainsLeft(h), 0);
  const die = events(g, e0, 'strain').find((e) => e.ty === 'die');
  assert.ok(die && die.f > 0 && mireState(h).total > total0, 'it spilled back into the field');
  // fire: a spitter on burning ground loses health
  const { u: sp } = strainAt(g, 'spitter', b.x + 7, b.z - 5);
  const m = mireState(h);
  const hp0 = sp.hp;
  for (let i = 0; i < 20; i++) { m.FIRE[sp.tile] = 1; S.strainStep(g, h); }
  assert.ok(sp.hp < hp0, 'it burns');
});

test('strains are saved: a restored match mid-slam continues identically', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 6;
  const b = town(g);
  strainAt(g, 'brute', b.x + 1.2, b.z);
  strainAt(g, 'spitter', b.x + 5, b.z + 2);
  mirePour(g, h, b.x + 3, b.z + 1, 300, 1.5);
  step(g, 9);
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(r.horde.st, h.st, 'the strains\' state is saved');
  assert.equal(stateHash(r), stateHash(g));
  step(g, 40); step(r, 40);
  assert.equal(stateHash(r), stateHash(g), 'the same match after the restore');
});

test('the rot: the Mire runs faster on it, and armed troops standing on a hive\'s rot push it back', () => {
  // pace: the same pool spreads further in the same time over corrupted ground
  const spread = (rot) => {
    const g = create(9), h = g.horde;
    step(g, 3); quiet(g);
    const b = town(g);
    mirePour(g, h, b.x + 14, b.z + 14, 400, 1.5);
    step(g, 2);
    if (rot) h.blight.fill(1); else h.blight.fill(0);
    h.blightKey = 'fixed';   // keep the painted map while no hive changes
    const m = mireState(h);
    const d0 = nearest(g, m, b);
    step(g, 30);
    return d0 - nearest(g, m, b);
  };
  const plain = spread(false), fast = spread(true);
  assert.ok(fast > plain * 1.1, `the front closes faster on rot (${fast.toFixed(2)} vs ${plain.toFixed(2)})`);
  // pushback
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  const v = h.hives[0];
  v.born = g.time - HORDE.blightRadius.grow * 3;   // a grown rot (start + 3 hexes)
  step(g, 11);
  const r0 = v.r;
  assert.ok(r0 >= HORDE.blightRadius.start + 2, `grown (${r0})`);
  const troops = [unitAt(g, 'rifle_squad', v.x + 1, v.z), unitAt(g, 'rifle_squad', v.x - 1, v.z + .5), unitAt(g, 'rifle_squad', v.x, v.z - 1)];
  const e0 = g.eventSeq;
  for (let i = 0; i < (ROT_PUSH.every * 2 + 1) * 10; i++) {
    for (const [k, u] of troops.entries()) { u.x = v.x + [1, -1, 0][k]; u.z = v.z + [0, .5, -1][k]; u.tile = tileAt(u.x, u.z); u.orders = []; u.goal = null; u.hp = u.maxHp; }
    const hive = g.units.get(v.id); if (hive) hive.hp = hive.maxHp;
    step(g);
  }
  assert.ok(v.r <= r0 - 2, `pushed back two hexes (${r0} -> ${v.r})`);
  assert.ok(events(g, e0, 'recede').some((e) => e.ty === 'push'), 'the client sees it recede');
  // the troops leave: it grows back a hex each `grow` seconds
  for (const u of troops) g.units.delete(u.id);
  const r1 = v.r;
  step(g, HORDE.blightRadius.grow * 10 + 15);
  assert.equal(v.r, r1 + 1, 'it grows back');
});

/** The nearest occupied hex of the field to b (world units). */
function nearest(g, m, b) {
  let best = 1e9;
  for (let i = 0; i < m.nAct; i++) {
    const t = m.ACT[i];
    if (m.D[t] >= 1) best = Math.min(best, Math.hypot(TILE_X[t] - b.x, TILE_Z[t] - b.z));
  }
  return best;
}
