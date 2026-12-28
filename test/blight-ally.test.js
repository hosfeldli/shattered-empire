// blightally (2026-12-22, docs/blight/DESIGN.md §10): the AI as a Blight defender and ally, the fallen ally's handover and
// the breather rewards.
//  - handover: a fallen seat's surviving units and field works pass to its living teammates, with a share of its
//    stockpile, a stipend from its income and a share of its army limit; the director stops counting it;
//  - rewards: every breather offers each seat three options drawn deterministically (the seed, the wave, the seat);
//    the pick is validated on the server, saved with the match and a restored match continues identically; an AI seat
//    picks at once, an unpicked human's offer is settled when the wave comes;
//  - sectors: on last_bastion every lane has an owner (the far East Gate too), two AIs split the lanes, and a lane a
//    human visibly holds is left to the human.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;   // last_bastion
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { armyCapacity } = await import('../server/sim/actionProduction.js');
const { constructDefense } = await import('../server/sim/actionBases.js');
const A = await import('../server/sim/hordeAllies.js');
const R = await import('../server/sim/hordeRewards.js');
const S = await import('../server/sim/actionAIBlight.js');

const make = (slots, extra = {}) => new ActionGame({ id: 'ally', seed: 7, map: 'last_bastion', objective: 'horde', teamSize: slots.length,
  hordePrep: 9999, slots, ...extra });
const ais = (n = 2) => Array.from({ length: n }, () => ({ human: false, difficulty: 'normal' }));
const run = (g, ticks) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; } };
const army = (g, id) => [...g.units.values()].filter((u) => u.owner === id && u.hp > 0 && !u.auto && !ACTION_UNITS[u.type]?.auto);

/** Takes seat `id` out the way a lost match does: its headquarters fall and the recovery window runs out. */
function eliminate(g, id) {
  for (const b of [...g.buildings.values()]) if (b.owner === id && b.type === 'town') g.loseBuilding(b);
  g.checkVictory();
  g.civs[id].recoveryUntil = g.time - 1;
  g.checkVictory();
}

test('handover: a fallen ally\'s units, field works, stockpile, income share and army share pass to the teammate', () => {
  const g = make(ais());
  run(g, 120);
  const h = g.horde, [heir, fallen] = g.civs;
  assert.equal(heir.team, fallen.team, 'co-op seats share a team');
  // a field work of the fallen seat's, near its base
  fallen.res.materials += 2000; fallen.res.energy += 500;   // fb/turrets: a watchtower (the retired barricade's stand-in) costs energy
  const home = g.sites.find((s) => s.owner === fallen.id && s.hq);
  let work = null;
  for (let r = 4; r < 12 && !work; r += 1) for (let a = 0; a < 12 && !work; a++) {
    const res = constructDefense(g, fallen, 'guard_post', { x: home.x + Math.cos(a) * r, z: home.z + Math.sin(a) * r });
    if (!res.error) work = [...g.buildings.values()].find((b) => b.owner === fallen.id && b.type === 'guard_post');
  }
  assert.ok(work, 'a watchtower was placed');
  h.allyInc[fallen.id] = [10, 4];   // its income average (materials, energy a second)
  h.dir.inc = 30;
  fallen.res.materials = 1000; fallen.res.energy = 500;
  const units = army(g, fallen.id).map((u) => u.id);
  assert.ok(units.length > 0, 'the fallen seat has an army');
  const mats0 = heir.res.materials, limit0 = armyCapacity(g, heir).limit;
  eliminate(g, fallen.id);
  assert.equal(fallen.alive, false);
  const rec = h.handovers.at(-1);
  assert.ok(rec && rec.civ === fallen.id && rec.to[0] === heir.id, 'a handover was recorded');
  for (const id of units) assert.equal(g.units.get(id)?.owner, heir.id, `unit ${id} passed to the heir`);
  assert.equal(g.buildings.get(work.id)?.owner, heir.id, 'the field work passed to the heir');
  assert.equal(heir.res.materials - mats0, Math.floor(1000 * A.HANDOVER.stock), 'the stockpile share');
  const b = h.bequest[heir.id];
  assert.ok(Math.abs(b.materials - 10 * A.HANDOVER.income) < 1e-6 && Math.abs(b.energy - 4 * A.HANDOVER.income) < 1e-6, 'the stipend');
  const cap = armyCapacity(g, heir);
  assert.ok(cap.limit > limit0 && cap.inherited > 0, `the army limit rose (${limit0} -> ${cap.limit})`);
  assert.ok(Math.abs(h.dir.inc - (30 - 14 * (1 - A.HANDOVER.income))) < 1e-6, 'the director drops the fallen seat\'s income');
  // the rates pass keeps paying the stipend
  run(g, 20);
  assert.ok(heir.rates.materials >= b.materials - 1e-6, 'the stipend is part of the income');
  // saved and restored, the bequest stays
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(r.horde.bequest, h.bequest);
  assert.equal(r.horde.handovers.length, h.handovers.length);
});

test('handover: none without a living teammate, and none outside the Blight modes', () => {
  const g = make(ais(1));
  run(g, 20);
  assert.equal(A.hordeHandover(g, g.civs[0]), null, 'no heir');
  const v = new ActionGame({ id: 'ally-dom', seed: 7, style: 'pangaea', slots: ais(2) });
  assert.equal(A.hordeHandover(v, v.civs[0]), null, 'not a Blight match');
});

test('rewards: always the same three (troops, vehicles, supplies), deterministic, scaling with the wave', () => {
  // fb/mire (2026-12-28): the turret section, the artillery barrage and the weapon upgrade are gone
  const g1 = make(ais()), g2 = make(ais());
  for (const g of [g1, g2]) { g.horde.wave = 6; }
  const a = R.drawOffer(g1, g1.horde, g1.civs[0]), b = R.drawOffer(g2, g2.horde, g2.civs[0]);
  assert.deepEqual(a, b, 'same seed, wave and seat: the same three');
  assert.deepEqual(R.REWARD_KINDS, ['squad', 'armour', 'cache']);
  for (let w = 0; w < 40; w += 3) {
    g1.horde.wave = w;
    for (const c of g1.civs.filter((x) => !x.horde)) assert.deepEqual(R.drawOffer(g1, g1.horde, c).map((o) => o.k), ['squad', 'armour', 'cache'], `wave ${w}: the fixed three`);
  }
  assert.ok(R.rewardValue(20, 'veteran') > R.rewardValue(2, 'veteran'), 'later waves pay more');
  assert.ok(R.rewardValue(10, 'recruit') > R.rewardValue(10, 'apocalypse'), 'easier tiers pay more');
  g1.horde.wave = 12;
  const late = R.drawOffer(g1, g1.horde, g1.civs[0]);
  g1.horde.wave = 1;
  const early = R.drawOffer(g1, g1.horde, g1.civs[0]);
  assert.ok(late[2].n > early[2].n, 'a later cache pays more');
  assert.ok(late[0].n >= early[0].n, 'later reinforcements are no smaller');
});

test('rewards: blightPick is validated, applied once, closes with the wave and an open offer is settled for the player', () => {
  const g = make([{ human: true }, { human: false, difficulty: 'normal' }]);
  run(g, 60);
  const h = g.horde, human = g.civs[0], ai = g.civs[1];
  assert.equal(R.blightPick(g, human, 0).code, 'none', 'nothing on offer yet');
  h.wave = 5; h.phase = 'breather';
  R.offerRewards(g, h);
  assert.ok(h.offers[ai.id].p >= 0, 'the AI picks at once');
  assert.equal(h.offers[human.id].p, -1, 'the human chooses');
  assert.equal(R.blightPick(g, human, 3).code, 'invalid');
  assert.equal(R.blightPick(g, human, 'x').code, 'invalid');
  const cacheAt = h.offers[human.id].o.findIndex((o) => o.k === 'cache');
  const pick = cacheAt >= 0 ? cacheAt : 0, kind = h.offers[human.id].o[pick].k;
  const m0 = human.res.materials, picks0 = h.picks.length;
  const ok = R.blightPick(g, human, pick);
  assert.ok(!ok.error && ok.reply.reward === kind, 'the pick is applied');
  assert.equal(h.picks.length, picks0 + 1);
  assert.deepEqual(h.picks.at(-1), [5, human.id, kind]);
  if (kind === 'cache') assert.ok(human.res.materials > m0, 'the cache pays');
  assert.equal(R.blightPick(g, human, pick).code, 'picked', 'once a breather');
  // the next breather: an open offer closes with the wave, settled with the AI's choice
  h.wave = 6; R.offerRewards(g, h);
  h.phase = 'wave';
  assert.equal(R.blightPick(g, human, 0).code, 'closed');
  const before = h.picks.length;
  R.settleRewards(g, h);
  assert.equal(h.picks.length, before + 1, 'the open offer was settled');
  assert.deepEqual(h.offers, {}, 'the offers close');
  assert.equal(R.blightPick(g, human, 0).code, 'none');
});

test('rewards: an open offer and a pick are saved, and a restored match continues identically', () => {
  const g = make([{ human: true }, { human: false, difficulty: 'normal' }]);
  run(g, 40);
  const h = g.horde;
  h.wave = 8; h.phase = 'breather';
  R.offerRewards(g, h);
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(r.horde.offers, h.offers, 'the open offer is saved');
  assert.deepEqual(r.horde.picks, h.picks);
  assert.equal(stateHash(r), stateHash(g));
  for (const x of [g, r]) R.blightPick(x, x.civs[0], 1);
  run(g, 50); run(r, 50);
  assert.equal(stateHash(r), stateHash(g), 'the same pick, the same match');
  assert.deepEqual(r.horde.picks, g.horde.picks);
  // the wire shows the offer between waves only
  assert.ok(Array.isArray(R.rewardsWire(h)) && R.rewardsWire(h).length >= 1);
});

test('rewards: the AI picks sensibly (reinforcements when short of its limit, the cache at its limit)', () => {
  const g = make(ais());
  run(g, 20);
  const h = g.horde, c = g.civs[0];
  const offer = { w: 4, p: -1, o: [{ k: 'squad', n: 3 }, { k: 'armour', n: 1 }, { k: 'cache', n: 300 }] };
  assert.equal(R.aiRewardPick(g, h, c, offer), 0, 'an army well short of its limit takes the reinforcements');
  // an army at its limit: new troops would not fit, so the supplies
  const cap = armyCapacity(g, c);
  let filler = 0;
  while (armyCapacity(g, c).used < cap.limit && filler++ < 400) g.spawn(c, 'rifle_squad', [...g.buildings.values()].find((b) => b.owner === c.id && b.type === 'town'), 3);
  assert.equal(R.aiRewardPick(g, h, c, offer), 2, 'at the limit it takes the cache');
});

test('sectors: on last_bastion every lane has an owner, two AIs split them, a human\'s lane is left to the human', () => {
  const g = make(ais());
  run(g, 10);
  const h = g.horde;
  assert.ok(h.lanes.length >= 4, 'the four gates');
  const own = S.blightSectors(g);
  assert.equal(own.length, h.lanes.length);
  assert.ok(own.every((id) => id === 0 || id === 1), `every lane has an owner (${own})`);
  const east = h.lanes.findIndex((L) => /east/i.test(L.name || ''));
  assert.ok(east >= 0 && own[east] >= 0, 'the far East Gate is held');
  for (const id of [0, 1]) assert.ok(own.filter((o) => o === id).length >= 1, `seat ${id} holds a lane`);
  assert.ok(Math.abs(own.filter((o) => o === 0).length - own.filter((o) => o === 1).length) <= 1, 'the lanes are split evenly');

  // a human seat and an AI: the lane the human holds in force is the human's; the AI takes the others
  const m = make([{ human: true }, { human: false, difficulty: 'normal' }]);
  run(m, 10);
  const L = m.horde.lanes[east];
  const hu = m.civs[0];
  for (let k = 0; k < 8; k++) m.spawn(hu, 'rifle_squad', { x: L.gx + (k % 3) - 1, z: L.gz + Math.floor(k / 3) - 1, owner: hu.id }, 0);
  for (const u of m.units.values()) if (u.owner === hu.id && !u.auto && Math.hypot(u.x - L.gx, u.z - L.gz) > S.SECTOR.near) { u.x = L.gx + 30; u.z = L.gz + 30; }
  m.tickN++;   // a fresh pass
  const o2 = S.blightSectors(m);
  assert.equal(o2[east], hu.id, 'the human\'s lane');
  for (let l = 0; l < o2.length; l++) if (l !== east) assert.equal(o2[l], 1, `lane ${l} is the AI's`);
});

test('ally AI: through the first waves on last_bastion both AI seats deploy to their lanes and fortify them', () => {
  const g = make(ais(), { hordePrep: 40, difficulty: 'normal' });
  run(g, 10 * 60 * 5);
  const h = g.horde, own = S.blightSectors(g);
  assert.ok(h.wave >= 1, 'the waves came');
  for (const id of [0, 1]) {
    const lanes = h.lanes.filter((_, l) => own[l] === id);
    const works = [...g.buildings.values()].filter((b) => b.owner === id && ACTION_BUILDINGS[b.type]?.field
      && lanes.some((L) => Math.hypot(b.x - L.gx, b.z - L.gz) < 16));
    assert.ok(works.length > 0, `seat ${id} has works at its lanes (${lanes.map((L) => L.name)})`);
  }
});
