// A dominant AI finishes the match (fb/endgame, 2026-12-24): forward staging, onward to the nearest base, parallel fronts
// in a decided duel. Only when the match is decided (endgame.js decided); close matches play as before.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { ENDGAME, decided, nearestOnward, stagingHome } from '../server/sim/endgame.js';

import { ruinMoveOn, RUIN_MOVE_ON } from '../server/sim/pacing.js';

const late = ENDGAME.real + 60;
const bases = (owner, n) => Array.from({ length: n }, (_, i) => ({ id: 10 + i, owner, hq: { id: i }, x: 20 * i, z: 0 }));

test('endgame: only a decided match counts (Final Assault, crushing odds, a clear lead, a rival on its last bases)', () => {
  const game = { time: late };
  const target = { id: 10, owner: 1, hq: {} };
  const p = { state: 'Final Assault', crush: true, adapt: { ratio: ENDGAME.lead + .5 } };
  assert.equal(decided(game, p, target, bases(1, 2)), true);
  assert.equal(decided(game, { ...p, crush: false }, target, bases(1, 2)), false, 'a strong garrison at the objective: no');
  assert.equal(decided(game, { ...p, adapt: { ratio: 1.6 } }, target, bases(1, 2)), false, 'a close match: no');
  assert.equal(decided(game, { ...p, state: 'Attacking' }, target, bases(1, 2)), false);
  assert.equal(decided(game, p, target, bases(1, ENDGAME.left + 1)), false, 'a rival with many bases: no');
  assert.equal(decided({ time: ENDGAME.real - 1 }, p, target, bases(1, 2)), false, 'never before minute 25');
  assert.equal(decided({ time: late, horde: {} }, p, target, bases(1, 2)), false, 'not against the Blight');
});

test('endgame: staging from the own base nearest the objective, and onward to the base nearest the fallen one', () => {
  const home = { id: 1, x: 0, z: 0 }, captured = { id: 2, x: 60, z: 0 }, target = { id: 9, x: 80, z: 0 };
  assert.equal(stagingHome(home, [home, captured], target), captured);
  assert.equal(stagingHome(home, [home, { id: 3, x: -20, z: 0 }], target), home);
  const fallen = { id: 10, owner: 1, x: 100, z: 0 };
  const left = [{ id: 11, owner: 1, hq: {}, x: 0, z: 0 }, { id: 12, owner: 1, hq: {}, x: 120, z: 0 }, { id: 13, owner: 2, hq: {}, x: 101, z: 0 }];
  assert.equal(nearestOnward(fallen, left).id, 12, 'the same rival first, nearest the army');
  assert.equal(nearestOnward(fallen, [left[2]]).id, 13);
  assert.equal(nearestOnward(fallen, []), null);
});

test('endgame: the ruin hold can be shortened for a decided match', () => {
  const game = { time: 100, siteById: new Map([[5, { id: 5, slots: [1], owner: -1 }]]) };
  const p = {}, target = { id: 5 }, next = [{ id: 6, hq: {} }];
  assert.equal(ruinMoveOn(game, {}, p, target, next, ENDGAME.hold), null);
  game.time = 100 + ENDGAME.hold;
  assert.equal(ruinMoveOn(game, {}, p, target, next, ENDGAME.hold)?.id, 6);
  const q = {};
  game.time = 200; ruinMoveOn(game, {}, q, target, next);
  game.time = 200 + ENDGAME.hold;
  assert.equal(ruinMoveOn(game, {}, q, target, next), null, 'the default hold is unchanged');
  assert.ok(RUIN_MOVE_ON.hold > ENDGAME.hold);
});
