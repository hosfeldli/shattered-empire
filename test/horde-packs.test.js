// Blight knots and the Mire's contact rules (the 2026-12-14 pack rules as the Mire uses them; 2026-12-19: the old
// creature roster's pack tests went with it):
//  - damage is conserved on a knot: bodies killed match the damage dealt and the weapons' kill limits; the bounty is paid;
//  - save and restore keep the Mire's field and the horde state's v / civ (the old save bug); an old-roster save loads;
//  - trample and burning ground act on the field; the Blight army limit (Outbreak keeps the normal one).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
globalThis.SE_RELIEF = 0;   // fb/infra: seed-tuned Mire scenarios (hive spots, open ground by the map edge) keep the ground without the relief pass
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { mirePour } = await import('../server/sim/mire.js');
const P = await import('../server/sim/hordePacks.js');
const H = await import('../server/sim/hordeDefs.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { armyCapacity } = await import('../server/sim/actionProduction.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { WEAPONS } = await import('../server/sim/weapons.js');
const { setMods, upgradeMods } = await import('../server/sim/actionUnitUpgrades.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const { ignite } = await import('../server/sim/flames.js');

// (blightmaps 2026-12-29: the map these were measured on, the 'open' layout seed 7 drew before the Blight world generator)
const create = (extra = {}) => new ActionGame({ id: 'packs', seed: 7, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999, mapGen: { layout: 'open' }, ...extra });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const hq = (g) => [...g.buildings.values()].find((b) => b.type === 'town' && b.owner === 0);
const knots = (g) => [...g.units.values()].filter((u) => u.owner === g.horde.civ && u.type === 'blight_mire' && u.hp > 0);
// a spot far from the players' base
const far = (g, d = 22) => {
  const b = hq(g), def = { move: 'infantry', radius: .9 };
  for (let r = d; r < d + 20; r += 2) for (let a = 0; a < 24; a++) {
    const x = b.x + Math.cos(a / 24 * 2 * Math.PI) * r, z = b.z + Math.sin(a / 24 * 2 * Math.PI) * r;
    if (z > 2 && z < 100 && g.nav.canStand(x, z, def) && g.nav.canStand(x + 1.5, z, def)) return { x, z };
  }
  throw new Error('no open ground');
};

test('damage is conserved on a knot: bodies killed match the damage dealt and the weapon limits; the bounty is paid per body', () => {
  // packHit on its own: a volley goes body by body, capped by the burst (x the mass's thickness)
  const u = { type: 'blight_mire', n: 20, bh: 8, hp: 160, radius: 1, thick: 1 };
  assert.equal(P.packHit(u, 'rifle', 100, 0), 24, 'rifles kill at most 3 bodies a burst');
  assert.equal(P.packHit(u, 'mg', 100, 0), 48, 'a machine gun at most 6');
  assert.equal(P.packHit(u, 'mg', 20, 0), 20, 'below the cap: two bodies and a wound');
  assert.equal(P.packHit(u, 'rifle', 5, 0), 5, 'a wound');
  assert.equal(P.packHit({ ...u, thick: 2 }, 'rifle', 100, 0), 48, 'a thick mass: twice the bodies a burst');
  const capSmall = P.packKillCap(u, 'cannon', .46), capBig = P.packKillCap(u, 'howitzer', .92);
  assert.ok(capSmall >= 1 && capSmall < u.n && capBig >= capSmall, `blast caps ${capSmall} / ${capBig}`);
  assert.equal(P.packHit(u, 'howitzer', 5, .92), 5, 'a blast that kills no body wounds one');
  // through the combat path in a match: a knot of the field near the base, body by body, scored and paid
  const g = create();
  const h = g.horde, b = hq(g);
  mirePour(g, h, b.x + 4, b.z, 400, 1);
  run(g, 1);
  const knot = knots(g).sort((x, y) => y.n - x.n)[0];
  assert.ok(knot && knot.n > 20, 'the field near the players has knots');
  assert.equal(g.unitRecord(knot, false, true)[20][8], knot.n, 'the wire carries its bodies');
  const shooter = [...g.units.values()].find((v) => v.owner === 0 && v.type === 'rifle_squad');
  const civ = g.civs[0], mats = civ.res.materials, kills = civ.kills || 0, killed = h.stats.killed, n0 = knot.n;
  let dealt = 0;
  for (let i = 0; i < 6; i++) {
    const hp0 = knot.hp, k0 = knot.n;
    damageActionTarget(g, knot, shooter, 40, 'rifle');
    dealt += hp0 - knot.hp;
    assert.ok(k0 - knot.n <= Math.ceil(WEAPONS.rifle.burst * knot.thick), 'never more than the burst');
    assert.equal(knot.n, P.bodiesOf(knot));
  }
  const lost = n0 - knot.n;
  assert.ok(lost >= 6, `bodies killed ${lost}`);
  assert.ok(dealt >= lost * knot.bh - 1e-3 && dealt < (lost + 1) * knot.bh, 'bodies killed match the damage');
  assert.equal(h.stats.killed - killed, lost);
  assert.ok(Math.abs(civ.res.materials - mats - lost * H.CREATURES.blight_mire.bounty) < .02, 'the bounty per creature');
  assert.equal((civ.kills || 0) - kills, lost, 'every body is a kill');
});

test('the Mire: save and restore keep the field (every hex and its mass), its knots and the horde state (v, civ)', () => {
  const g = create({ hordePrep: 15 });
  const h = g.horde;
  // fb/tidemass: the wave now rises as one surge (beatOf) and meets the defence sooner: stop while its mass is out
  run(g, 330, (i) => !(i > 200 && h.phase === 'wave' && h.m.total > 50));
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

test('an old-roster save (2026-12-18 and earlier) loads: its creatures pour into the Mire, its groups become Mire groups', () => {
  const g = create({ hordePrep: 15 });
  run(g, 200);
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  const hd = data.action.horde, b = hq(g);
  // what such a save held: the legacy flag, no field, packs of creatures, a Colossus group, broodsac bursts, a flank field
  delete hd.mire; hd.legacy = true; hd.broods = [];
  hd.fields.flank = null; hd.fields.flankAt = -1; hd.fields.jDanger = null;
  hd.groups.push({ at: 999, kind: 'edge', hive: 0, x: b.x + 20, z: b.z, boss: 1, lane: 0, ln: -1, team: -1, units: [['blight_colossus', 1], ['blight_crawler', 30]] });
  const base = data.units.find((u) => u.owner === hd.civ);
  data.units.push({ ...base, id: 999001, type: 'blight_crawler', x: b.x + 6, z: b.z, tile: tileAt(b.x + 6, b.z), hp: 80, maxHp: 80, n: 10, bh: 8 });
  const r = restoreGame(data);
  const h = r.horde;
  assert.ok(!r.units.has(999001), 'the old creature left the match');
  assert.ok(h.legacy === undefined && h.broods === undefined, 'the old keys are gone');
  assert.ok(h.m.total >= 40 - 1e-3, `its bodies poured into the Mire (${h.m.total})`);
  const grp = h.groups.find((x) => x.at === 999);
  assert.ok(grp && !grp.boss && grp.units.every(([t]) => t === 'blight_mire'), 'the group in Mire creatures');
  assert.equal(grp.units.reduce((n, [, k]) => n + k, 0), 31 * 4);
  run(r, 50);
  assert.ok(r.horde.m.total > 0);
});

test('tank trample: a moving tracked hull crushes the thin mass under it (at most 8 a second); a thick mass swallows it', () => {
  const g = create();
  const h = g.horde, p = far(g, 14);
  const tank = g.spawn(g.civs[0], 'tank', p, .1);
  mirePour(g, h, tank.x + 2, tank.z, 300, .3);
  assert.ok(!g.command(0, { c: 'move', units: [tank.id], point: { x: tank.x + 5, z: tank.z } }).error);
  let crushed = 0, worst = 0;
  const window = [];
  for (let i = 0; i < 80; i++) {
    run(g, 1);
    let k = 0;
    for (const e of g.events) if (e.k === 'horde' && e.o === 'trample' && e.i > (g.seen || 0)) k += e.d;
    g.seen = g.eventSeq;
    crushed += k; window.push(k); if (window.length > 10) window.shift();
    worst = Math.max(worst, window.reduce((x, y) => x + y, 0));
  }
  assert.ok(crushed > 0, 'the tank crushed bodies');
  assert.ok(worst <= 8, `at most 8 a second (${worst})`);
  assert.ok(h.stats.killed >= crushed, 'crushed bodies count as kills');
  // a thick mass swallows a vehicle: pinned and slowed
  const t2 = g.spawn(g.civs[0], 'tank', far(g, 18), .1);
  mirePour(g, h, t2.x, t2.z, 2000, 3);
  run(g, 6);
  assert.equal(t2.paceMul, .6, 'the swallowed hull is slowed');
  assert.ok(t2.pinnedUntil > g.time - 1, 'and pinned');
});

test('burning ground: the Mire dies in it; the flamers set it alight', () => {
  const g = create();
  const h = g.horde, p = far(g);
  const t = tileAt(p.x, p.z);
  mirePour(g, h, p.x, p.z, 200, 1);
  const d0 = h.m.D[t];
  ignite(g, 0, p.x, p.z, 6);
  assert.equal(h.blaze.length, 1);
  run(g, 12);
  assert.ok(h.m.D[t] < d0 * .85, `burned: ${d0.toFixed(0)} -> ${h.m.D[t].toFixed(0)}`);
  assert.ok(P.burning(h, t));
  run(g, 60);
  assert.equal(h.blaze.length, 0, 'the fire burns out');
  // R47: a rifle squad with Flamethrowers (fb/upgrade1: three troopers): their volleys burn the target and set the ground alight
  const fs = g.spawn(g.civs[0], 'rifle_squad', hq(g), 1.5);
  setMods(fs, upgradeMods(ACTION_UNITS.rifle_squad));
  assert.ok(fs && fs.mods.flame.men === 3 && WEAPONS.flamer.cone > 0);
  mirePour(g, h, fs.x + 1.2, fs.z, 300, 1);
  let blazes = 0;
  run(g, 60, () => { for (const e of g.events) if (e.k === 'blaze' && e.i > (g.seen || 0)) blazes++; g.seen = g.eventSeq; });
  assert.ok(blazes >= 1, 'the flamers lit the ground');
});

test('the Blight army limit against the Blight (blightcore: was no limit); an Outbreak keeps the normal limits', () => {
  const g = create();
  const cap = armyCapacity(g, g.civs[0]);
  assert.ok(!cap.unlimited && cap.blight, 'a Blight limit, flagged for the HUD');
  assert.equal(cap.limit, H.blightArmyLimit(g.civs[0].age, 'veteran', 1));
  const ob = new ActionGame({ id: 'ob', seed: 7, style: 'pangaea', objective: 'domination', slots: [{ human: true }, { human: false }], rules: { blightOutbreak: 'low' } });
  const c2 = armyCapacity(ob, ob.civs[0]);
  assert.ok(!c2.unlimited && c2.limit <= 300);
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
