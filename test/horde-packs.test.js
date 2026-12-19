// Blight packs (2026-12-14 horde rework: docs/balance/BLIGHT_HORDE.md "Tests", docs/blight/HORDE_PACKS.md):
//  - bodies are conserved: every merge, split, climb and broodsac burst keeps the total count;
//  - damage is conserved: bodies killed match the damage dealt and the weapons' kill limits; the kill bounty is paid;
//  - save and restore keep every pack's kind, count and health (and the horde state's v / civ: the old save bug);
//  - trample, burning ground and wire; no army limit against the Blight (Outbreak keeps it).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { spawnBlight } = await import('../server/sim/horde.js');
const P = await import('../server/sim/hordePacks.js');
const H = await import('../server/sim/hordeDefs.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { armyCapacity } = await import('../server/sim/actionProduction.js');
const { addFacility } = await import('../server/sim/actionBases.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { WEAPONS } = await import('../server/sim/weapons.js');
const { lineMods, setMods } = await import('../server/sim/actionUnitUpgrades.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const { ignite } = await import('../server/sim/flames.js');

const create = (extra = {}) => new ActionGame({ id: 'packs', seed: 7, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999, ...extra });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const packs = (g) => [...g.units.values()].filter((u) => u.owner === g.horde.civ && H.CREATURES[u.type]?.pack && u.hp > 0);
const bodies = (g) => packs(g).reduce((s, u) => s + u.n, 0);
const hq = (g) => [...g.buildings.values()].find((b) => b.type === 'town' && b.owner === 0);
// a spot far from the players' base (packs placed there take a while to reach anything)
const far = (g, d = 22) => {
  const b = hq(g), def = { move: 'infantry', radius: .9 };
  for (let r = d; r < d + 20; r += 2) for (let a = 0; a < 24; a++) {
    const x = b.x + Math.cos(a / 24 * 2 * Math.PI) * r, z = b.z + Math.sin(a / 24 * 2 * Math.PI) * r;
    if (z > 2 && z < 100 && g.nav.canStand(x, z, def) && g.nav.canStand(x + 1.5, z, def)) return { x, z };
  }
  throw new Error('no open ground');
};
// pin a pack where it stands (a surge hold at its own position: it neither moves nor fights)
const pin = (u) => { u.holdUntil = 1e9; u.rallyX = u.x; u.rallyZ = u.z; };
const consistent = (u) => {
  assert.equal(u.n, P.bodiesOf(u), `pack ${u.id}: n ${u.n} matches its health ${u.hp} / ${u.bh}`);
  assert.ok(u.hp <= u.n * u.bh + 1e-6 && u.hp > (u.n - 1) * u.bh - 1e-6, `pack ${u.id}: health ${u.hp} within its ${u.n} bodies`);
  assert.equal(u.radius, H.packRadius(u.type, u.n), 'footprint follows the bodies');
};

test('a pack: n bodies of one kind, its health their sum, its footprint growing with the square root of n; the wire carries n', () => {
  const g = create();
  const p = far(g), u = spawnBlight(g, 'blight_crawler', 30, p.x, p.z);
  assert.equal(u.n, 30);
  assert.equal(u.bh, H.CREATURES.blight_crawler.hp * H.hordeScale(0).hp);
  assert.equal(u.hp, 30 * u.bh);
  consistent(u);
  assert.equal(H.packRadius('blight_crawler', 1), .1);
  assert.ok(H.packRadius('blight_crawler', 40) > .7 && H.packRadius('blight_crawler', 40) < .8);
  assert.ok(ACTION_UNITS.blight_crawler.pack && !ACTION_UNITS.blight_leaper.pack);
  // the unit record's men field (extra[8]) is the body count
  const rec = g.unitRecord(u, false, true);
  assert.equal(rec[20][8], 30);
  run(g, 2);
  assert.equal(g.horde.count, bodies(g));
  assert.equal(g.horde.packs, packs(g).length);
});

test('bodies are conserved: merges, splits, climbs and broodsac bursts keep the total', () => {
  const g = create();
  const h = g.horde, p = far(g);
  // merge: two crawler packs on one spot become one
  const a = spawnBlight(g, 'blight_crawler', 12, p.x, p.z), b = spawnBlight(g, 'blight_crawler', 9, p.x + .2, p.z);
  a.hp -= 3;   // a wounded body in each
  b.hp -= 5;
  const total = 21;
  let merged = 0;
  run(g, 12, () => { for (const e of g.events) if (e.k === 'horde' && e.o === 'merge') merged++; });
  assert.ok(merged >= 1, 'a merge event');
  assert.equal(bodies(g), total, 'merge keeps every body');
  assert.equal(packs(g).length, 1);
  consistent(packs(g)[0]);
  // split: a pack over its kind's size splits in two
  const big = packs(g)[0];
  big.hp += 40 * big.bh; big.n += 40; big.maxHp = big.hp; big.radius = H.packRadius(big.type, big.n);
  pin(big);
  run(g, 12);
  assert.equal(bodies(g), total + 40, 'split keeps every body');
  assert.ok(packs(g).length >= 2 && packs(g).every((u) => u.n <= H.CREATURES.blight_crawler.pack.max), 'no pack over its size');
  for (const u of packs(g)) consistent(u);
  // climb: a pile of crawlers at a sandbag wall goes over it into a pack on the far side
  for (const u of packs(g)) { u.hp = 0; g.units.delete(u.id); }
  run(g, 1);
  const killed0 = h.stats.killed;
  const c = spawnBlight(g, 'blight_crawler', 30, p.x, p.z);
  pin(c);
  const wallTile = tileAt(c.x + 1, c.z);
  const wall = addFacility(g, g.civs[0], null, 'barricade', wallTile, { instant: true, point: { x: c.x + .7, z: c.z, yaw: Math.PI / 2 } });
  let climbed = 0, piles = 0;
  for (let i = 0; i < 120; i++) {
    const u = g.units.get(c.id);
    if (u && u.hp > 0) P.pileStep(g, h, u, H.CREATURES.blight_crawler, wall, c.x + 1.4, c.z, 1, g.time);
    run(g, 1);
    for (const e of g.events) if (e.k === 'horde' && e.i > (g.seen || 0)) { if (e.o === 'climb') climbed += e.d; if (e.o === 'pile') piles++; }
    g.seen = g.eventSeq;
    for (const v of packs(g)) if (v.id !== c.id) pin(v);
  }
  assert.ok(piles >= 2, 'the pile grows (events)');
  assert.ok(climbed >= 12, `bodies climbed over (${climbed})`);
  assert.equal(bodies(g) + (h.stats.killed - killed0), 30, 'every body climbed or stayed');
  // broodsac: each body that dies bursts into crawlers (6 each) that join a crawler pack nearby
  for (const u of packs(g)) { u.hp = 0; g.units.delete(u.id); }
  run(g, 1);
  const sac = spawnBlight(g, 'blight_broodsac', 4, p.x, p.z), host = spawnBlight(g, 'blight_crawler', 5, p.x + .4, p.z);
  pin(sac); pin(host);
  const before = bodies(g), killedBefore = h.stats.killed;
  const shooter = [...g.units.values()].find((u) => u.owner === 0 && u.type === 'rifle_squad');
  for (let k = 0; k < 2; k++) damageActionTarget(g, sac, shooter, sac.bh * 1.01, 'rifle');
  const dead = h.stats.killed - killedBefore;
  assert.ok(dead >= 1);
  run(g, 1);
  assert.equal(bodies(g), before - dead + dead * H.CREATURES.blight_broodsac.brood, 'each dead broodsac adds its brood');
});

test('damage is conserved: bodies killed match the damage dealt and the weapon limits; the bounty is paid per body', () => {
  // packHit on its own: a volley goes body by body, capped by the burst
  const u = { type: 'blight_crawler', n: 20, bh: 8, hp: 160, radius: H.packRadius('blight_crawler', 20) };
  assert.equal(P.packHit(u, 'rifle', 100, 0), 24, 'rifles kill at most 3 bodies a burst');
  assert.equal(P.packHit(u, 'mg', 100, 0), 48, 'a machine gun at most 6');
  assert.equal(P.packHit(u, 'coax', 100, 0), 32, 'a coax at most 4');
  assert.equal(P.packHit(u, 'mg', 20, 0), 20, 'below the cap: two bodies and a wound');
  assert.equal(P.packHit(u, 'rifle', 5, 0), 5, 'a wound');
  // a blast kills the share of the pack inside it
  const capSmall = P.packKillCap(u, 'cannon', .46), capBig = P.packKillCap(u, 'howitzer', .92);
  assert.ok(capSmall >= 1 && capSmall < u.n && capBig >= capSmall, `blast caps ${capSmall} / ${capBig}`);
  assert.equal(P.packHit(u, 'howitzer', 50, .92), capBig * 8);
  assert.equal(P.packHit(u, 'howitzer', 5, .92), 5, 'a blast that kills no body wounds one');
  // through the combat path in a match: body by body, scored and paid
  const g = create();
  const h = g.horde, p = far(g), pack = spawnBlight(g, 'blight_crawler', 20, p.x, p.z);
  pin(pack);
  const shooter = [...g.units.values()].find((v) => v.owner === 0 && v.type === 'rifle_squad');
  const civ = g.civs[0], mats = civ.res.materials, kills = civ.kills || 0;
  let dealt = 0;
  for (let i = 0; i < 6; i++) {
    const hp0 = pack.hp, n0 = pack.n;
    damageActionTarget(g, pack, shooter, 40, 'rifle');
    dealt += hp0 - pack.hp;
    assert.ok(n0 - pack.n <= WEAPONS.rifle.burst, 'never more than the burst');
    consistent(pack);
  }
  const lost = 20 - pack.n;
  assert.ok(lost >= 10, `bodies killed ${lost}`);
  assert.ok(Math.abs(dealt - (20 * pack.bh - pack.hp)) < 1e-6, 'health lost = damage dealt');
  assert.ok(dealt >= lost * pack.bh - 1e-6 && dealt < (lost + 1) * pack.bh, 'bodies killed match the damage');
  assert.equal(h.stats.killed, lost);
  assert.ok(Math.abs(civ.res.materials - mats - lost * H.HORDE.bounty.body) < 1e-6, 'the bounty: a quarter material a body');
  assert.equal((civ.kills || 0) - kills, lost, 'every body is a kill');
  // the last bodies: the pack dies through the normal death path, counted once
  for (let i = 0; i < 20 && pack.hp > 0; i++) damageActionTarget(g, pack, shooter, 40, 'rifle');
  assert.equal(pack.hp, 0);
  run(g, 2);
  assert.equal(h.stats.killed, 20, 'twenty bodies, twenty kills');
  assert.ok(!g.units.has(pack.id));
});

// the legacy creature roster (rules.blightRoster 'legacy'): packs of kinds; the Mire's field is saved in its own test
test('save and restore keep every pack (kind, count, health) and the horde state (v, civ); a lost v / civ is recovered', () => {
  const g = create({ hordePrep: 15, rules: { blightRoster: 'legacy' } });
  run(g, 260);
  const h = g.horde;
  assert.equal(h.phase, 'wave');
  const p = far(g);
  spawnBlight(g, 'blight_spitter', 7, p.x, p.z).hp -= 4;
  spawnBlight(g, 'blight_mauler', 3, p.x + 1, p.z);
  run(g, 3);
  const before = packs(g).map((u) => [u.id, u.type, u.n, u.hp, u.bh]).sort((a, b) => a[0] - b[0]);
  assert.ok(before.length >= 3);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  assert.equal(data.action.horde.v, 5);
  assert.equal(data.action.horde.civ, h.civ);
  const r = restoreGame(data);
  assert.equal(stateHash(r), stateHash(g));
  assert.equal(r.horde.v, 5);
  assert.equal(r.horde.civ, h.civ);
  assert.deepEqual(packs(r).map((u) => [u.id, u.type, u.n, u.hp, u.bh]).sort((a, b) => a[0] - b[0]), before);
  assert.equal(r.horde.count, h.count);
  assert.equal(r.horde.packs, h.packs);
  run(g, 120); run(r, 120);
  assert.equal(stateHash(r), stateHash(g), 'the restored match continues identically');
  // a save that lost the version and the civ index (the bug carried over from 0.8): both come back
  const broken = JSON.parse(JSON.stringify(serializeGame(g)));
  delete broken.action.horde.v; delete broken.action.horde.civ;
  const r2 = restoreGame(broken);
  assert.equal(r2.horde.v, 5);
  assert.equal(r2.horde.civ, g.horde.civ);
  assert.equal(r2.horde.count, g.horde.count);
});

test('the Mire: save and restore keep the field (every hex and its mass), its knots and the horde state (v, civ)', () => {
  const g = create({ hordePrep: 15 });
  const h = g.horde;
  assert.ok(!h.legacy, 'the Mire is the default roster');
  run(g, 330);
  assert.equal(h.phase, 'wave');
  assert.ok(h.m.total > 50 && h.m.nAct > 0, `the field holds ${h.m.total} creatures`);
  const cells = (x) => Array.from(x.horde.m.ACT.subarray(0, x.horde.m.nAct)).sort((a, b) => a - b).map((t) => [t, x.horde.m.D[t]]);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  assert.equal(data.action.horde.v, 5);
  const r = restoreGame(data);
  assert.equal(stateHash(r), stateHash(g));
  assert.deepEqual(cells(r), cells(g));
  assert.equal(r.horde.m.total, h.m.total);
  assert.deepEqual([...r.horde.m.knots].map(([k, u]) => [k, u.id]), [...h.m.knots].map(([k, u]) => [k, u.id]));
  assert.equal(r.horde.count, h.count);
  run(g, 150); run(r, 150);
  assert.equal(stateHash(r), stateHash(g), 'the restored match continues identically');
  const broken = JSON.parse(JSON.stringify(serializeGame(g)));
  delete broken.action.horde.v; delete broken.action.horde.civ;
  const r2 = restoreGame(broken);
  assert.equal(r2.horde.v, 5);
  assert.equal(r2.horde.civ, g.horde.civ);
  assert.equal(r2.horde.m.total, g.horde.m.total);
});

test('tank trample: a moving tracked hull crushes the bodies under it (at most 8 a second); a thick pack slows it', () => {
  const g = create();
  const h = g.horde, p = far(g, 14);
  const tank = g.spawn(g.civs[0], 'tank', p, .1);
  const pack = spawnBlight(g, 'blight_crawler', 40, tank.x + .6, tank.z);
  pin(pack);
  assert.ok(!g.command(0, { c: 'move', units: [tank.id], point: { x: tank.x + 4, z: tank.z } }).error);
  let crushed = 0, slowed = false, worst = 0;
  const window = [];
  for (let i = 0; i < 80; i++) {
    run(g, 1);
    let k = 0;
    for (const e of g.events) if (e.k === 'horde' && e.o === 'trample' && e.i > (g.seen || 0)) k += e.d;
    g.seen = g.eventSeq;
    crushed += k; window.push(k); if (window.length > 10) window.shift();
    worst = Math.max(worst, window.reduce((x, y) => x + y, 0));
    if (tank.paceMul === .6) slowed = true;
  }
  assert.ok(crushed > 0, 'the tank crushed bodies');
  assert.ok(worst <= 8, `at most 8 a second (${worst})`);
  assert.ok(h.stats.killed >= crushed, 'crushed bodies count as kills');
  assert.ok(slowed, 'a thick pack slows the hull');
});

test('burning ground: packs will not step into it and lose bodies standing in it; the Flame Squad sets it alight', () => {
  const g = create();
  const h = g.horde, p = far(g);
  const pack = spawnBlight(g, 'blight_crawler', 20, p.x, p.z);
  pin(pack);
  ignite(g, 0, pack.x, pack.z, 6);
  assert.equal(h.blaze.length, 1);
  run(g, 10);
  assert.ok(pack.n < 20 && pack.n >= 20 - 7, `burned: ${20 - pack.n} bodies in a second`);
  assert.ok(P.burning(h, pack.tile));
  run(g, 60);
  assert.equal(h.blaze.length, 0, 'the fire burns out');
  // R47: a rifle squad with Flamethrowers III: its flame troopers' volleys burn the target and set the ground alight
  const fs = g.spawn(g.civs[0], 'rifle_squad', hq(g), 1.5);
  setMods(fs, lineMods(ACTION_UNITS.rifle_squad, [3, 0, 0, 0]));
  assert.ok(fs && fs.mods.flame.men === 3 && WEAPONS.flamer.cone > 0);
  const q = spawnBlight(g, 'blight_crawler', 30, fs.x + 1.2, fs.z);
  pin(q);
  q.hTarget = 0;
  let blazes = 0;
  run(g, 40, () => { for (const e of g.events) if (e.k === 'blaze' && e.i > (g.seen || 0)) blazes++; g.seen = g.eventSeq; });
  assert.ok(blazes >= 1, 'the flamers lit the ground');
  assert.ok(q.n < 30, `the pack burned (${q.n} left)`);
});

test('wire: blocks nothing, but Blight packs cross it at half speed and wear it down', () => {
  const g = create();
  const h = g.horde, p = far(g, 12);
  const t = tileAt(p.x, p.z);
  const w = addFacility(g, g.civs[0], null, 'wire', t, { instant: true, point: { x: p.x, z: p.z, yaw: 0 } });
  assert.ok(g.nav.canStand(p.x, p.z, { move: 'infantry', radius: .14 }), 'troops stand on the wire hex');
  assert.equal(g.obstaclesAtTile(t).includes(w), false, 'not an obstacle');
  run(g, 1);
  assert.equal(P.wirePace(h, t), .5);
  const pack = spawnBlight(g, 'blight_crawler', 10, p.x, p.z);
  pin(pack);
  const hp0 = w.hp;
  run(g, 20);
  assert.ok(w.hp < hp0, 'the swarm wears the wire down');
});

test('no army limit against the Blight; an Outbreak keeps the normal limits', () => {
  const g = create();
  const cap = armyCapacity(g, g.civs[0]);
  assert.equal(cap.unlimited, true);
  assert.ok(cap.limit >= 99999 && Number.isFinite(cap.limit));
  const ob = new ActionGame({ id: 'ob', seed: 7, style: 'pangaea', objective: 'domination', slots: [{ human: true }, { human: false }], rules: { blightOutbreak: 'low' } });
  const c2 = armyCapacity(ob, ob.civs[0]);
  assert.ok(!c2.unlimited && c2.limit <= 300);
});

test('packs grow when the horde is huge: x2 near the pack budget, x3 at it', () => {
  const h = { packs: 10 };
  assert.equal(P.packScale(h), 1);
  h.packs = Math.ceil(H.HORDE.packCap * H.HORDE.packGrow);
  assert.equal(P.packScale(h), 2);
  h.packs = H.HORDE.packCap;
  assert.equal(P.packScale(h), 3);
  assert.equal(P.packMaxOf(h, 'blight_crawler'), 120);
});

test('flow fields build in the background over several ticks; a save taken mid-build continues identically', async () => {
  const { FIELD } = await import('../server/sim/hordeCreatures.js');
  const keep = FIELD.budget;
  FIELD.budget = 60;   // a small budget, so every build spans ticks on this small map
  try {
    const g = new ActionGame({ id: 'fields', seed: 7, style: 'pangaea', objective: 'horde', slots: [{ human: true }, { human: false, difficulty: 'brutal' }], teamSize: 2, hordePrep: 15 });
    let spans = 0, i = 0;
    for (; i < 3000; i++) { g.tick(); g.outbox.length = 0; if (g.horde.fields.jKind) spans++; if (g.horde.fields.jSettled > 0 && g.horde.phase === 'wave' && i > 400) break; }
    assert.ok(spans > 20, `builds spanned ticks (${spans})`);
    assert.ok(g.horde.fields.jKind, 'saved mid-build');
    const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
    assert.equal(stateHash(r), stateHash(g));
    for (let k = 0; k < 300; k++) { g.tick(); g.outbox.length = 0; r.tick(); r.outbox.length = 0; }
    assert.equal(stateHash(r), stateHash(g), 'the restored match continues identically');
    assert.ok(g.horde.fields.softAt > i, 'fields keep being rebuilt');
  } finally { FIELD.budget = keep; }
});
