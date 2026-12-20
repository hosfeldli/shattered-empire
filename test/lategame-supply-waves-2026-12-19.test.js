// Late-game tempo (2026-12-19, user: "over time, the troop caps should increase past 300 to speed up the late game and
// the AI should become more aggressive and have better pushes and waves"): the supply limit's growth
// (actionProduction.SUPPLY_GROWTH), its notification and HUD fields, and the wave / team-offensive layer
// (actionAIWaves).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { armyCapacity } = await import('../server/sim/actionBases.js');
const { SUPPLY_GROWTH, eraLimit, nextSupply, supplyBonus, supplyStep } = await import('../server/sim/actionProduction.js');
const { WAVES, followUps, logWave, teamBias, tempo } = await import('../server/sim/actionAIWaves.js');

const create = (slots = [{ human: true }, { human: true }]) => new ActionGame({ id: 'lategame-check', seed: 41, style: 'pangaea', slots });

test('the supply limit grows from minute 20 in steps, up to its maximum', () => {
  const g = create(), c = g.civs[0];
  c.age = 2;
  g.time = SUPPLY_GROWTH.start - 1;
  assert.equal(supplyBonus(g), 0);
  assert.equal(armyCapacity(g, c).limit, 300);
  assert.deepEqual(nextSupply(g, c), { at: SUPPLY_GROWTH.start, limit: 330 });
  g.time = SUPPLY_GROWTH.start;
  assert.equal(armyCapacity(g, c).limit, 330);
  g.time = SUPPLY_GROWTH.start + 5 * SUPPLY_GROWTH.every;
  assert.equal(armyCapacity(g, c).limit, 480);
  g.time = 4 * 3600;
  assert.equal(armyCapacity(g, c).limit, 300 + SUPPLY_GROWTH.bonus);
  assert.equal(nextSupply(g, c), null);
  const cap = armyCapacity(g, c);
  assert.equal(cap.nextAt, undefined);
  // earlier tiers rise by the same amount
  c.age = 0;
  assert.equal(eraLimit(g, c), 140 + SUPPLY_GROWTH.bonus);
});

test('with eight players the limit stays inside the match budget (8,000-unit scale target)', () => {
  const g = create(Array.from({ length: 8 }, () => ({ human: false, difficulty: 'normal' })));
  g.time = 4 * 3600;
  for (const c of g.civs) {
    c.age = 2;
    const limit = eraLimit(g, c);
    assert.ok(limit > 300 && limit * 8 <= SUPPLY_GROWTH.budget, `limit ${limit}`);
  }
});

test('players are told when the supply limit rises, once per raise', () => {
  const g = create(), c = g.civs[0];
  c.age = 2;
  g.outbox.length = 0;
  g.time = SUPPLY_GROWTH.start - 10;
  supplyStep(g);
  supplyStep(g);
  assert.equal(g.outbox.length, 0);
  g.time = SUPPLY_GROWTH.start;
  supplyStep(g);
  supplyStep(g);
  const notes = g.outbox.filter(([, m]) => m.t === 'note' && m.kind === 'supply');
  assert.equal(notes.length, 2);   // both players, once
  assert.match(notes.find(([id]) => id === 0)[1].text, /^Supply limit raised to 330, war production \+8%\. Next raise to 360 at minute 23\./);
  const cap = armyCapacity(g, c);
  assert.equal(cap.nextLimit, 360);
  assert.equal(cap.nextAt, SUPPLY_GROWTH.start + SUPPLY_GROWTH.every);
});

test('the late-game tempo ramps from minute 20 to minute 30', () => {
  const g = create();
  g.time = WAVES.ramp[0] - 1; assert.equal(tempo(g), 0);
  g.time = (WAVES.ramp[0] + WAVES.ramp[1]) / 2; assert.equal(tempo(g), .5);
  g.time = WAVES.ramp[1] + 1; assert.equal(tempo(g), 1);
});

test('late in a match a team converges on its lead AI\'s objective, with one AI feinting elsewhere', () => {
  const slots = Array.from({ length: 6 }, () => ({ human: false, difficulty: 'normal' }));
  const g = new ActionGame({ id: 'lategame-team', seed: 7, style: 'pangaea', slots, teamOf: [0, 0, 0, 1, 1, 1], teamSize: 3 });
  const [a, b, c] = g.civs;
  a.aiPlan.state = 'Attacking'; a.aiPlan.target = 101;
  const allies = new Map([[101, 50]]);
  g.time = 600;   // early: spread out (an ally's objective ranks further)
  assert.equal(teamBias(g, b, 101, false, allies), 8);
  g.time = WAVES.ramp[1];   // late: converge, the last AI feints
  assert.ok(teamBias(g, b, 101, false, allies) <= -40);
  assert.ok(teamBias(g, c, 101, false, allies) >= 30);
  assert.equal(teamBias(g, b, 202, false, allies), 0);
});

test('reinforcements of a late operation gather and go forward as a wave', () => {
  const g = create();
  g.time = WAVES.ramp[1];
  const p = { waves: [] }, op = {}, target = { x: 100, z: 0 }, staging = { x: 20, z: 0 };
  const front = Array.from({ length: 10 }, (_, i) => ({ id: i + 1, type: 'rifle_squad', x: 90, z: i }));
  const back = Array.from({ length: 5 }, (_, i) => ({ id: 50 + i, type: 'tank', x: 20, z: i * .5 }));
  const f = { ids: [...front, ...back].map((u) => u.id) };
  const byId = new Map([...front, ...back].map((u) => [u.id, u]));
  const unitsOf = (x) => x.ids.map((id) => byId.get(id));
  const orders = [];
  const move = (game, group, point) => { orders.push(group.length); return {}; };
  let held = followUps(g, g.civs[0], p, op, [f], unitsOf, target, staging, move);
  assert.equal(held.size, 5);   // five of eight gathered: they wait
  for (let i = 0; i < 3; i++) back.push({ id: 60 + i, type: 'tank', x: 21, z: i }), f.ids.push(60 + i), byId.set(60 + i, back.at(-1));
  held = followUps(g, g.civs[0], p, op, [f], unitsOf, target, staging, move);
  assert.equal(held.size, 0);   // eight: the wave goes
  assert.equal(p.waves.at(-1).kind, 'follow-up');
  assert.equal(p.waves.at(-1).n, 8);
  logWave(g, p, 0, 'main');
  assert.equal(p.waves.length, 1);
});

test('late, a beaten rival whose bases are unknown is tracked down; with no enemy base known, the army hunts', async () => {
  const { presumeBases, huntFirst } = await import('../server/sim/actionAIWaves.js');
  const g = create(), civ = g.civs[0];
  const rival = (id) => id === 1;
  const p = {}, bases = [];
  g.time = 600;
  assert.equal(huntFirst(g, civ, bases, true, 40, rival), false);
  presumeBases(g, civ, p, [], bases, rival);
  assert.equal(bases.length, 0);   // early: nothing deduced
  g.time = WAVES.ramp[1];
  assert.equal(huntFirst(g, civ, bases, true, 40, rival), true);
  assert.equal(huntFirst(g, civ, bases, true, 12, rival), false);
  presumeBases(g, civ, p, [], bases, rival);
  const held = g.sites.filter((s) => s.slots && s.owner === 1 && s.hq).map((s) => s.id);
  assert.ok(held.length >= 1);
  assert.deepEqual(bases.map((s) => s.id), held);
  assert.ok(bases.every((s) => s.presumed && s.owner === 1));
});

test('late in a match structures take more damage, so long sieges end', async () => {
  const { SHIELD, updateStanding } = await import('../server/sim/actionAIAdaptive.js');
  const g = create();
  g.time = SHIELD.late[0] - 30; updateStanding(g);
  assert.equal(g.civs[0].siegeShield, 1);
  g.time = SHIELD.late[1] + 30; updateStanding(g);
  assert.equal(g.civs[0].siegeShield, SHIELD.late[2]);
});
