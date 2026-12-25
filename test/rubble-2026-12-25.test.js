// fb/rubble (2026-12-25; user: "improve the destruction visuals and make it more playable and ease pathing while keeping
// battlefields evolving"). Rubble is slow ground, never a wall; a cold wreck never closes a crossing, a pass or a gap;
// heavy hulls crush the wrecks they press on; heaps are cleared by building on them and by engineers; and the whole
// destruction state (heaps, their index, the scrap counts, a wreck's smoulder and kill flag) survives save and restore.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { centerOf, tileAt, distance } = await import('../server/sim/actionNavigation.js');
const { NB } = await import('../server/sim/hex.js');
const { isWater, N } = await import('../server/sim/constants.js');
const BF = await import('../server/sim/battlefield.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');

const create = () => new ActionGame({ id: 'rubble-' + Math.random(), seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const tank = ACTION_UNITS.tank;
function run(g, ticks, each) { for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; if (each && each(i) === false) break; } }
/** An open land hex with open neighbours, part way between the two headquarters. */
function openHex(g, f = .5) {
  const a = hqOf(g, 0), b = hqOf(g, 1);
  for (let k = 0; k < 40; k++) {
    const t = tileAt(a.x + (b.x - a.x) * (f + k * .01), a.z + (b.z - a.z) * (f + k * .01) + (k % 3) * .4);
    if (t < 0 || isWater(g.world.terr[t]) || g.world.road[t] || g.tileB?.[t] >= 0) continue;
    if (!Number.isFinite(g.nav.centreCost(t, tank))) continue;
    let ok = true;
    for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n < 0 || !Number.isFinite(g.nav.centreCost(n, tank))) ok = false; }
    if (ok) return t;
  }
  throw new Error('no open hex');
}
const allSeen = (g) => { const v = new Uint8Array(N).fill(1); return BF.battlefieldSnapshot(g, v, v, null, true); };

test('rubble is slow going, never a wall: a buried hex stays passable for every class and only costs more', () => {
  const g = create(), t = openHex(g), c = centerOf(t), from = NB[t * 6];
  const clear = { step: g.nav.stepCost(from, t, tank), centre: g.nav.centreCost(t, tank) };
  for (let k = 0; k < BF.RUBBLE.perTile + 3; k++) BF.addRubble(g, t, k % 4, c.x + (k % 3 - 1) * .2, c.z + (k % 2) * .2 - .1, .3, 1);
  assert.ok(g.rubble.get(t).length <= BF.RUBBLE.perTile, 'a hex holds at most perTile heaps');
  assert.equal(g.rubbleMask[t], 3, 'fully buried');
  for (const type of ['tank', 'rifle_squad', 'scout_buggy', 'colonist']) {
    const def = ACTION_UNITS[type];
    if (!def) continue;
    assert.ok(Number.isFinite(g.nav.centreCost(t, def)), type + ' can still enter');
    assert.ok(!g.nav.obstacleAt(t, c.x, c.z, def.radius), type + ': a heap is not an obstacle');
    const pace = BF.rubblePace(g, t, c.x, c.z, def.move, def.radius);
    // vehicles pick their way through; infantry climb it at a walk (RUBBLE.pace: 1, cover is their gain)
    assert.ok((def.move === 'infantry' ? pace <= 1 : pace < 1) && pace >= (BF.RUBBLE.pace[def.move] ?? 1) - 1e-9, `${type} slowed, not stopped (${pace})`);
  }
  assert.ok(g.nav.stepCost(from, t, tank) > clear.step, 'a route pays for it');
  assert.ok(g.nav.stepCost(from, t, tank) < clear.step * 1.5, 'but not much: it never turns a column away from the only way');
  assert.ok(BF.rubbleCover(g, t, c.x, c.z) > 0, 'infantry in it fight from cover');
});

test('a tank ordered across a rubble field arrives', () => {
  const g = create(), t = openHex(g, .45), c = centerOf(t);
  for (const n of [t, ...Array.from({ length: 6 }, (_, d) => NB[t * 6 + d])]) if (n >= 0) { const p = centerOf(n); BF.addRubble(g, n, 0, p.x, p.z, .45, 1); }
  const u = g.spawn(g.civs[0], 'tank', hqOf(g, 0), 1.3);
  assert.ok(u);
  const goal = centerOf(NB[t * 6 + 3] >= 0 ? NB[NB[t * 6 + 3] * 6 + 3] : t);
  const r = g.command(0, { c: 'move', units: [u.id], point: goal });
  assert.ok(!r?.error, r?.error);
  let arrived = false;
  run(g, 3000, () => { if (distance(u, goal) < .4 && !u.path.length) { arrived = true; return false; } });
  assert.ok(arrived, `the tank got there (${distance(u, goal).toFixed(2)} short)`);
  void c;
});

test('a cold wreck never holds a choke: on a road-only deck or beside a bridge it is shoved aside', () => {
  const g = create();
  let choke = -1, bridge = true;
  for (let t = 0; t < N && choke < 0; t++) if (g.world.road[t] && (g.nav.roadOnly(t, tank) || g.nav.nearLane(t, tank))) choke = t;
  if (choke < 0) { // no bridge on this world: a road hex with a pile on it is the choke
    bridge = false;
    for (let t = 0; t < N && choke < 0; t++) if (g.world.road[t] && !isWater(g.world.terr[t]) && Number.isFinite(g.nav.centreCost(t, tank))) choke = t;
  }
  assert.ok(choke >= 0, 'a road to test on');
  const c = centerOf(choke);
  g.time = 100;
  BF.addWreck(g, choke, 'tank', 1, { x: c.x, z: c.z, yaw: 0 });
  BF.addWreck(g, choke, 'scout_buggy', 1, { x: c.x + .15, z: c.z, yaw: 1 });
  for (const wr of g.wrecks.get(choke)) { wr.burn = 0; wr.out = -1; }
  for (let s = 1; s <= BF.WRECK.choke + 50; s++) { g.time = 100 + s; BF.battlefieldStep(g, 1, { fieldPositions: false }); }
  // a deck or a lane is cleared of every cold hull; on an open road only the pile is broken up (one hull beside the
  // carriageway leaves the way open, so it stays)
  const left = g.wrecks.get(choke)?.length || 0, S = g.rubbleStats;
  assert.ok(bridge ? left === 0 : left <= 1, `the choke is open again (${left} left)`);
  assert.ok((S.choke || 0) + (S.deck || 0) >= 2 - left, 'counted as shoved aside');
  assert.ok(Number.isFinite(g.nav.centreCost(choke, tank)), 'and passable');
});

test('heavy hulls crush wrecks into scrap; a full hex scraps its oldest hull; scrap is rubble, not a wall', () => {
  const g = create(), t = openHex(g), c = centerOf(t);
  g.time = 10;
  BF.addWreck(g, t, 'scout_buggy', 1, { x: c.x, z: c.z, yaw: 0 });
  const wr = g.wrecks.get(t)[0];
  assert.ok(BF.crushWreck(g, t, wr), 'crushed');
  assert.ok(!g.wrecks.has(t), 'the hull is gone');
  assert.equal(g.rubble.get(t)?.[0]?.k, BF.RUBBLE_KIND.scrap, 'a scrap heap lies where it was');
  assert.equal(g.rubble.get(t)[0].w, 'scout_buggy', 'drawn from its own wreck');
  assert.equal(g.rubbleStats.crush, 1);
  assert.ok(!g.nav.obstacleAt(t, c.x, c.z, tank.radius), 'scrap does not block');
  for (let k = 0; k <= BF.WRECK.perTile; k++) BF.addWreck(g, t, 'tank', 1, { x: c.x + k * .1, z: c.z, yaw: 0 });
  assert.equal(g.wrecks.get(t).length, BF.WRECK.perTile, 'at most perTile hulls');
  assert.equal(g.rubbleStats.pile, 1, 'the oldest pushed into scrap');
});

test('building on a plot clears its rubble, and engineers clear heaps', () => {
  const g = create(), t = openHex(g), c = centerOf(t);
  BF.addRubble(g, t, 1, c.x, c.z, .25, 1);
  BF.addRubble(g, t, 0, c.x + .4, c.z, .2, .5);
  assert.ok(BF.clearRubble(g, t, c.x, c.z, .2), 'the plot is cleared');
  assert.equal(g.rubble.get(t).length, 1, 'only the heap under it');
  assert.ok(BF.clearRubble(g, t, c.x, c.z, 1.1), 'an engineer clears round itself');
  assert.ok(!g.rubble.has(t));
  assert.equal(g.rubbleMask[t], 0);
  assert.equal(BF.rubbleAt(g, t, c.x + .4, c.z), 0, 'and the index forgets it');
});

test('a structure lost leaves a heap of its material that slows and never blocks', () => {
  const g = create(), me = g.civs[0];
  const home = g.sites.find((s) => s.owner === me.id && s.hq) || g.sites.find((s) => s.slots);
  const b = addFacility(g, me, home, 'barracks', openSlots(g, home)[0], { instant: true });
  assert.ok(b?.id && Number.isFinite(b.x), 'a barracks stands in the base');
  const t = b.tile;
  g.loseBuilding(b);
  assert.ok(!g.buildings.has(b.id), 'and is lost');
  const heaps = g.rubble.get(t) || [];
  assert.ok(heaps.length >= 1, 'rubble where it stood');
  assert.ok(BF.rubblePace(g, t, b.x, b.z, 'tracked', tank.radius) < 1, 'slow going');
  assert.ok(!g.nav.obstacleAt(t, b.x, b.z, ACTION_UNITS.rifle_squad.radius), 'not a wall');
});

test('destruction state survives save and restore exactly (heaps, index, scrap counts, smoulder and kill flags)', () => {
  const g = create(), t = openHex(g), c = centerOf(t), t2 = openHex(g, .3), c2 = centerOf(t2);
  g.time = 200;
  BF.addRubble(g, t, 1, c.x, c.z, .3, .8, { yaw: 1.2 });
  BF.addRubble(g, t, 2, c.x + .2, c.z, .2, .6);
  BF.addWreck(g, t2, 'tank', 1, { x: c2.x, z: c2.z, yaw: .5, cat: 1 });
  BF.addWreck(g, t2, 'scout_buggy', 1, { x: c2.x + .2, z: c2.z, yaw: .1 });
  g.wrecks.get(t2)[1].burn = 0; g.wrecks.get(t2)[1].out = 190;   // smouldering
  BF.crushWreck(g, t2, g.wrecks.get(t2)[1]);
  BF.addWreck(g, t2, 'scout_buggy', 1, { x: c2.x - .2, z: c2.z, yaw: .1 });
  g.wrecks.get(t2)[1].burn = 0; g.wrecks.get(t2)[1].out = 195;
  const before = allSeen(g);
  assert.ok(before.rb.length >= 3, 'heaps on the wire');
  assert.equal(before.rb[0].length, 9, '[tile, kind, x, z, r, m, at, yaw, type]');
  const copy = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(allSeen(copy).rb, before.rb, 'same heaps');
  assert.deepEqual(allSeen(copy).w, before.w, 'same wrecks, burn state and flags');
  assert.equal(copy.rubbleCount, g.rubbleCount);
  assert.deepEqual(copy.rubbleStats, g.rubbleStats);
  assert.deepEqual([...copy.rubbleMask], [...g.rubbleMask], 'the hex levels are rebuilt');
  assert.equal(BF.rubbleAt(copy, t, c.x, c.z), BF.rubbleAt(g, t, c.x, c.z), 'and the body index');
  const rows = before.w.filter((r) => r[0] === t2);
  assert.ok(rows.some((r) => r[2] === 2), 'a smouldering wreck is burn state 2');
  assert.ok(rows.some((r) => r[7] === 1), 'a catastrophic kill carries flag 1');
});

test('fogged rubble is remembered as last seen', () => {
  const g = create(), civ = g.civs[0], t = openHex(g), c = centerOf(t);
  civ.visible.fill(0); civ.explored.fill(0); civ.visible[t] = 1; civ.explored[t] = 1;
  BF.addRubble(g, t, 0, c.x, c.z, .3, 1);
  BF.rememberBattlefield(g, civ);
  civ.visible[t] = 0;
  BF.addRubble(g, t, 1, c.x + .2, c.z, .2, .5);   // unseen
  const rb = BF.battlefieldSnapshot(g, civ.visible, civ.explored, civ.battlefieldMemory).rb;
  assert.equal(rb.length, 1, 'only what was seen');
  assert.equal(rb[0][0], t);
});
