// aicomp (2026-12-21, user: "Have the AI dynamically respond to your army composition"): the AI keeps a fog-respecting,
// decaying picture of each enemy's army mix (actionAIComposition.updatePicture), reads the counter table
// (counterTable.js, the cost-equal duel matrix) for what beats it, and leans its production that way in both directions
// (weights -> compositionPick, answers -> the build list), keeps combined arms, reacts with a lag that shortens with
// skill, and feeds the same picture to the air arm and the upgrades.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { COUNTER_UNITS, COUNTER_WIN } = await import('../server/sim/counterTable.js');
const C = await import('../server/sim/actionAIComposition.js');
const { compositionPick, planActionAI } = await import('../server/sim/actionAI.js');
const { airPick } = await import('../server/sim/actionAIAir.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const fakeGame = () => ({ time: 0, civs: [{ alive: true }, { alive: true }, { alive: true }] });
const squad = (type, n, owner = 1) => Array.from({ length: n }, (_, i) => ({ id: i, type, owner, hp: 1 }));
/** Feed the same sighting for `seconds` (every COMP.every s) into a fresh plan; returns the plan. */
function watch(units, seconds, k = .5, p = {}, g = fakeGame()) {
  const end = g.time + seconds;
  for (let t = g.time; t <= end; t += C.COMP.every) { g.time = t; C.updatePicture(g, p, units, [], k); }
  return p;
}
const army = (types) => types.map((type, id) => ({ id, type }));
const counter = (own) => (type) => own.filter((u) => u.type === type).length;

test('the counter table is square over the main units and its edges are antisymmetric', () => {
  assert.equal(COUNTER_WIN.length, COUNTER_UNITS.length);
  for (const row of COUNTER_WIN) assert.equal(row.length, COUNTER_UNITS.length);
  for (const t of COUNTER_UNITS) assert.ok(ACTION_UNITS[t], t);
  assert.equal(C.edge('anti_armor', 'tank'), 1, 'AT squads crush tanks');
  assert.equal(C.edge('tank', 'anti_armor'), -1);
  assert.ok(C.edge('air_defense', 'helicopter') > .9);
  assert.ok(C.edge('mortar_team', DEF()) > .5 && C.edge('rifle_squad', DEF()) < 0, 'indirect fire cracks defences');
  function DEF() { return C.DEFENCE; }
});

test('the picture holds only what was seen, remembers it with decay, and the belief lags behind', () => {
  const p = watch(squad('tank', 8), 0);
  assert.ok(p.comp.mix.tank > 0 && p.comp.mix.tank < .5, 'one look is not taken at face value');
  watch(squad('tank', 8), 240, .5, p, Object.assign(fakeGame(), { time: 4 }));
  assert.ok(p.comp.mix.tank > .9, 'after a few minutes the AI believes the enemy is tank-heavy');
  const remembered = p.comp.foes[1].tank;
  const g = Object.assign(fakeGame(), { time: 1000 });
  C.updatePicture(g, p, [], [], .5);   // nothing in sight for a while
  assert.ok(p.comp.foes[1].tank < remembered && p.comp.foes[1].tank > 0, 'the memory decays, it is not wiped');
  // nothing that was never seen enters the picture (no map hack): only the types passed in
  assert.deepEqual(Object.keys(p.comp.foes[1]), ['tank']);
});

test('a behind (higher-skill) AI catches on faster than a comfortable one', () => {
  const slow = watch(squad('anti_armor', 10), 60, .35), fast = watch(squad('anti_armor', 10), 60, .85);
  assert.ok(fast.comp.mix.anti_armor > slow.comp.mix.anti_armor + .1, `${fast.comp.mix.anti_armor} vs ${slow.comp.mix.anti_armor}`);
  const ws = C.weights(slow, .35, 2), wf = C.weights(fast, .85, 2);
  assert.ok(wf.rifle_squad > ws.rifle_squad && wf.tank < ws.tank, 'and answers harder');
});

test('weights lean toward what beats the mix and away from what the mix beats', () => {
  const tanks = C.weights(watch(squad('tank', 10), 300), .6, 2);
  assert.ok(tanks.anti_armor > 1.5 && tanks.field_gun > 1.5, 'more AT against massed tanks');
  assert.ok(tanks.rifle_squad < 1 && tanks.exo_infantry < 1, 'fewer rifles and IFVs');
  const at = C.weights(watch(squad('anti_armor', 14), 300), .6, 2);
  assert.ok(at.rifle_squad > 1.5 && at.mortar_team > 1.5, 'rifles and mortars against massed AT squads');
  assert.ok(at.tank < .6 && at.armored_car < .6, 'fewer tanks and cars into massed launchers');
  const heli = C.weights(watch(squad('helicopter', 6), 300), .6, 2);
  assert.ok(heli.air_defense > 1.5 && heli.jet_fighter > 1.5 && heli.mech_infantry > 1, 'AA, jets and autocannons against helicopters');
  const aa = C.weights(watch(squad('air_defense', 8), 300), .6, 2);
  assert.ok(aa.helicopter < .7, 'fewer helicopters against heavy AA');
  assert.ok(C.airTilt(aa, 2) < 1 && C.airTilt(tanks, 2) > 1, 'the air share shrinks against AA and grows against armour');
  // an ordinary combined-arms enemy changes little
  const mixed = [...squad('rifle_squad', 10), ...squad('anti_armor', 4), ...squad('tank', 3), ...squad('mech_infantry', 3), ...squad('mortar_team', 2)];
  const w = C.weights(watch(mixed, 300), .6, 2);
  for (const t of ['rifle_squad', 'anti_armor', 'tank', 'mortar_team']) assert.ok(w[t] > .55 && w[t] < 1.8, `${t} ${w[t]}`);
  assert.equal(C.weights({}, .6, 2), null, 'no picture, no change');
});

test('the composition keeps combined arms and capture infantry while it answers', () => {
  const w = C.weights(watch(squad('tank', 12), 300), .85, 2);
  let own = army(['rifle_squad', 'rifle_squad']);
  for (let i = 0; i < 60; i++) {
    const pick = compositionPick(own, counter(own), 2, null, null, w);
    const t = ['barracks', 'motor_works', 'heavy_weapons'].map((f) => pick(f, false)[0]).find(Boolean) || pick('barracks', true)[0];
    own = [...own, { id: own.length, type: t }];
  }
  const share = (types) => own.filter((u) => types.includes(u.type)).length / own.length;
  assert.ok(share(['rifle_squad', 'special_forces']) >= .14, 'line infantry stays (captures)');
  assert.ok(share(['anti_armor', 'field_gun']) > .2, 'more anti-tank than the baseline');
  const types = new Set(own.map((u) => u.type));
  assert.ok(types.size >= 4, [...types].join());
  for (const t of types) assert.ok(share([t]) < .5, `not mono: ${t} ${share([t])}`);
  // against massed AT squads the armour role shrinks to its floor
  const at = C.weights(watch(squad('anti_armor', 14), 300), .85, 2);
  own = army(['rifle_squad', 'rifle_squad']);
  for (let i = 0; i < 60; i++) {
    const pick = compositionPick(own, counter(own), 2, null, null, at);
    const t = ['barracks', 'motor_works', 'heavy_weapons'].map((f) => pick(f, false)[0]).find(Boolean) || pick('barracks', true)[0];
    own = [...own, { id: own.length, type: t }];
  }
  assert.ok(share(['armored_car', 'tank', 'mech_infantry', 'exo_infantry', 'field_gun']) < .3, 'armour well under its 44 % baseline');
  assert.ok(share(['rifle_squad', 'mortar_team', 'sp_artillery']) > .5, 'rifles and HE instead');
  // a type an ordinary AI army hard-counters drops out of its role (round 3's "no armoured cars", generalised)
  const usual = C.weights({ comp: { at: 1, seen: 5000, mix: { ...C.FIELDED }, foes: {} } }, .5, 2);
  const order = compositionPick(army(['rifle_squad']), counter(army(['rifle_squad'])), 2, null, null, usual)('motor_works', true);
  assert.ok(!order.includes('armored_car') && order.includes('tank') && order.includes('mech_infantry'), order.join());
});

test('answers: short of value against a threat, the best trainable answers come first, capped per type', () => {
  const p = watch(squad('tank', 10), 300);
  const a = C.answers(p, .6, army(['rifle_squad', 'rifle_squad']), () => true);
  assert.equal(a[0].threat, 'armour');
  assert.ok(['anti_armor', 'field_gun'].includes(a[0].types[0]), a[0].types.join());
  assert.ok(!C.answers(p, .6, army(['rifle_squad']), (t) => t !== 'anti_armor' && t !== 'field_gun').some((x) => x.types.includes('anti_armor')), 'only what it can train');
  const covered = army([...Array(14).fill('anti_armor'), ...Array(6).fill('field_gun'), ...Array(10).fill('rifle_squad')]);
  assert.equal(C.answers(p, .6, covered, () => true).filter((x) => x.threat === 'armour').length, 0, 'enough answers: nothing urgent');
  const capped = army([...Array(9).fill('anti_armor'), 'rifle_squad']);
  assert.ok(!C.answers(p, .6, capped, (t) => t === 'anti_armor').length, 'not past COMP.cap of the army');
});

test('the air arm reads the picture: jets against helicopters, fewer helicopters into AA', () => {
  const ground = army(Array(30).fill('tank'));
  const heli = C.weights(watch(squad('helicopter', 8), 300), .7, 2);
  assert.equal(airPick(ground, counter(ground), 2, 'airfield', 0, true, heli, C.airTilt(heli, 2)), 'jet_fighter');
  const t = C.airThreat(watch(squad('helicopter', 4), 60));
  assert.ok(t.all > 3 && t.jets > 3);
  const aa = C.weights(watch(squad('air_defense', 8), 300), .7, 2);
  assert.ok(aa.helicopter < .5 && C.airTilt(aa, 2) <= .6);
  const some = army([...Array(30).fill('tank'), 'helicopter', 'helicopter', 'fighter']);
  assert.ok(airPick(some, counter(some), 2, 'airfield'), 'an ordinary enemy: the wing grows');
  assert.equal(airPick(some, counter(some), 2, 'airfield', 0, true, aa, C.airTilt(aa, 2)), null, 'into heavy AA it does not');
});

test('the picture is plain data saved with the plan, and an AI game stays deterministic', () => {
  const p = watch(squad('tank', 6), 120);
  const copy = JSON.parse(JSON.stringify(p));
  assert.deepEqual(C.weights(copy, .5, 2), C.weights(p, .5, 2));
  const run = () => {
    const g = new ActionGame({ id: 'aicomp', seed: 7, style: 'pangaea', slots: [{ human: false, difficulty: 'adaptive' }, { human: false, difficulty: 'adaptive' }] });
    for (let i = 0; i < 600 * 6; i++) { g.tick(); g.outbox.length = 0; }
    return g;
  };
  const a = run(), b = run();
  assert.deepEqual(a.civs[1].aiPlan.comp, b.civs[1].aiPlan.comp);
  assert.ok(a.civs[1].aiPlan.comp && typeof a.civs[1].aiPlan.comp.at === 'number');
  const back = restoreGame(serializeGame(a));
  assert.deepEqual(back.civs[1].aiPlan.comp, a.civs[1].aiPlan.comp, 'saved and restored with the plan');
});

test('a human side fielding the threat is told once in a while, through the existing notices', () => {
  const told = [];
  const game = { time: 300, civs: [{ alive: true, human: true }, { alive: true, human: true }], notify: (to, text) => told.push([to, text]) };
  const p = watch(squad('tank', 10), 300);
  p.comp.foes = { 1: { tank: 5000 } };
  const top = C.answers(p, .6, army(['rifle_squad']), () => true)[0];
  const notes = [];
  C.announce(game, { name: 'Northmarch' }, p, top, (t) => notes.push(t));
  C.announce(game, { name: 'Northmarch' }, p, top, (t) => notes.push(t));
  assert.equal(notes.length, 1, 'a new main threat is noted once');
  assert.match(notes[0], /armour/);
  assert.equal(told.length, 1);
  assert.equal(told[0][0], 1);
  assert.match(told[0][1], /Northmarch has scouted your armour/);
});

void planActionAI;
