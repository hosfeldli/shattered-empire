// polishai (2026-12-28): AI and match pacing after 0.18.0 (jank list 34 and 35, the compass_rose 4v4 endgames).
//  1. The catch-up boost fades late (HUMAN.late), so a match a human leads 1.3-1.7x can be closed out.
//  2. A beaten all-AI side concedes (endgame.concedeStep, actionGame.checkVictory 'Surrender'); a side with a human never.
//  3. Against a passive human side the handicap and the ease start sooner and go deeper (HUMAN.passive, passiveOf).
//  4. An AI on a human's team does not ease off for its human teammate's lead (carried).
//  5. The human side is told when the boost or the handicap starts and ends (scaleNotice) and the HUD gets the figure
//     (scaleWire, snapshot econ.aiScale).
//  6. The early tank rush: an alert ends as repelled only once the column is out of sight; the counter-attack needs the odds.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { TICK_HZ, ADAPTIVE } = await import('../server/sim/constants.js');
const A = await import('../server/sim/actionAIAdaptive.js');
const { CONCEDE, ENDGAME, concedeStep, decided } = await import('../server/sim/endgame.js');
const R = await import('../server/sim/actionAIRush.js');

const create = (slots, seed = 41) => new ActionGame({ id: 'polishai-' + seed, seed, style: 'pangaea', slots });
const at = (g, seconds) => { g.tickN = Math.round(seconds * TICK_HZ); g.time = g.tickN / TICK_HZ; };
const ai = { human: false, difficulty: 'adaptive' };

test('the catch-up boost fades out late in the match; the handicap does not', () => {
  const g = create([ai, { human: true }]);
  const run = (t) => { at(g, t); const a = { level: ADAPTIVE.start }; for (let i = 0; i < 20; i++) { at(g, g.time + A.HUMAN.every); A.humanStep(g, a, 1000, 2500, 1); } return a.boost; };
  assert.equal(run(900), A.HUMAN.boost.max, 'full boost mid-match');
  const mid = run(A.HUMAN.late[0] + (A.HUMAN.late[1] - A.HUMAN.late[0]) / 2 - 100);
  assert.ok(mid > 0 && mid < A.HUMAN.boost.max, `partly faded half way through the window (${mid})`);
  assert.equal(run(A.HUMAN.late[1] + 60), 0, 'no boost after the window');
  at(g, A.HUMAN.late[1] + 60);
  const b = { level: ADAPTIVE.start };
  for (let i = 0; i < 30; i++) { at(g, g.time + A.HUMAN.every); A.humanStep(g, b, 3000, 1000, 1); }
  assert.equal(b.boost, -A.HUMAN.lead.max, 'the handicap against a struggling player still applies late');
});

test('against a passive human side the handicap starts sooner and goes deeper', () => {
  const g = create([ai, { human: true }]);
  at(g, 600);   // before HUMAN.late: the passive easing fades out with the boost
  const plain = { level: ADAPTIVE.start }, quiet = { level: ADAPTIVE.start };
  for (let i = 0; i < 40; i++) { at(g, g.time + A.HUMAN.every); A.humanStep(g, plain, 1150, 1000, 1, 0); A.humanStep(g, quiet, 1150, 1000, 1, 1); }
  assert.equal(plain.boost, 0, '1.15x ahead of an active player: no handicap');
  assert.ok(quiet.boost < -.05, `1.15x ahead of a passive player: a handicap (${quiet.boost})`);
  const deep = { level: ADAPTIVE.start };
  for (let i = 0; i < 40; i++) { at(g, g.time + A.HUMAN.every); A.humanStep(g, deep, 3000, 1000, 1, 1); }
  assert.ok(Math.abs(deep.boost + A.HUMAN.lead.max + A.HUMAN.passive.max) < 1e-9, `deeper at the bottom (${deep.boost})`);
  assert.ok(quiet.ease > 0, `and the ease starts sooner (${quiet.ease})`);
  // late (past HUMAN.late) a passive side gets nothing extra: a beaten turtle is still finished
  at(g, A.HUMAN.late[1] + 60);
  const latePlain = { level: ADAPTIVE.start }, lateQuiet = { level: ADAPTIVE.start };
  for (let i = 0; i < 40; i++) { at(g, g.time + A.HUMAN.every); A.humanStep(g, latePlain, 3000, 1000, 1, 0); A.humanStep(g, lateQuiet, 3000, 1000, 1, 1); }
  assert.equal(lateQuiet.boost, latePlain.boost);
  assert.equal(lateQuiet.ease, latePlain.ease);
});

test('passiveOf: quiet builds it up a step at a time, a strike on the AI side ends it at once', () => {
  const g = create([ai, { human: true }]);
  const civ = g.civs[0], a = { passive: 0 };
  at(g, 1200); civ.underAttackAt = 1200 - A.HUMAN.passive.quiet[1] - 60;
  const first = A.passiveOf(g, civ, a);
  assert.equal(first, A.HUMAN.passive.up, 'rises by HUMAN.passive.up a measurement');
  a.passive = 1; civ.underAttackAt = 1190;
  assert.equal(A.passiveOf(g, civ, a), 0, 'a strike ends it');
  a.passive = 0; civ.underAttackAt = 1200 - A.HUMAN.passive.quiet[0] + 10;
  assert.equal(A.passiveOf(g, civ, a), 0, 'a few quiet minutes are not passive yet');
});

test("an AI on a human's team never eases off for its teammate's lead", () => {
  const g = create([{ human: true }, ai, ai, ai]);
  g.civs.forEach((c, i) => { c.team = i < 2 ? 0 : 1; });
  assert.ok(A.carried(g, g.civs[1]), 'the human teammate is seen');
  assert.ok(!A.carried(g, g.civs[2]), 'the other side has no human');
  const p = g.civs[1].aiPlan;
  p.adapt = { level: ADAPTIVE.start, style: 'combined', beat: 'build', beatAt: 0, until: 0, evalAt: 0, ratio: 1, ease: 0, pushes: 0, won: 0, lost: 0, probes: 0, endSeen: -1, hold: 0, gatherAt: 0, log: [] };
  // a human economy that dwarfs everyone's: the ally's side is far ahead (power counts three minutes of income)
  g.civs[0].rates = { materials: 400, energy: 0 };
  at(g, 900);
  for (let i = 0; i < 30; i++) { at(g, g.time + 21); p.adapt.evalAt = 0; A.adaptStep(g, g.civs[1], p, [], 20); }
  assert.ok(p.adapt.ratio >= A.ADAPT.lead[1], `the side is far ahead (${p.adapt.ratio})`);
  assert.equal(p.adapt.ease, 0, 'no ease');
  assert.ok(p.adapt.level >= ADAPTIVE.start, `the level stays at the start of the band or above (${p.adapt.level})`);
});

test('a beaten all-AI side concedes after CONCEDE.hold s; a side with a human seat never does', () => {
  const mk = (humanLoser) => {
    const notes = [];
    const civs = [{ id: 0, team: 0, alive: true, aiPlan: {}, name: 'Red' }, { id: 1, team: 1, alive: true, aiPlan: {}, name: 'Blue', human: humanLoser }];
    const g = { time: CONCEDE.real + 10, civs, sites: [{ slots: 1, hq: 1, owner: 0 }, { slots: 1, hq: 2, owner: 0 }, { slots: 1, hq: 3, owner: 0 }, { slots: 1, hq: 4, owner: 1 }],
      hostile: (a, b) => civs[a].team !== civs[b].team, notify: (to, text) => notes.push(text) };
    return { g, notes };
  };
  const tp = new Map([[0, 10000], [1, 10000 * CONCEDE.ratio - 1]]);
  const { g, notes } = mk(false);
  assert.equal(concedeStep(g, null, tp, A.humanSide), 0, 'not at once');
  g.time += CONCEDE.hold - 10;
  assert.equal(concedeStep(g, null, tp, A.humanSide), 0, 'not before CONCEDE.hold');
  g.time += 20;
  assert.equal(concedeStep(g, null, tp, A.humanSide), 1, 'then the beaten side concedes');
  assert.equal(g.civs[1].concede, true);
  assert.ok(!g.civs[0].concede, 'the leader does not');
  assert.ok(/concedes/.test(notes[0]), notes[0]);
  const h = mk(true);
  h.g.time += CONCEDE.hold + 30;
  concedeStep(h.g, null, tp, A.humanSide); h.g.time += CONCEDE.hold + 30;
  assert.equal(concedeStep(h.g, null, tp, A.humanSide), 0, 'a human side never concedes');
  const even = mk(false);
  const close = new Map([[0, 10000], [1, 10000 * CONCEDE.ratio + 500]]);
  concedeStep(even.g, null, close, A.humanSide); even.g.time += CONCEDE.hold + 30;
  assert.equal(concedeStep(even.g, null, close, A.humanSide), 0, 'a side with a fair share of the power fights on');
  const early = mk(false);
  early.g.time = CONCEDE.real - 1;
  assert.equal(concedeStep(early.g, null, tp, A.humanSide), 0, 'never before minute 25');
  const bases = mk(false);
  bases.g.sites.push({ slots: 1, hq: 5, owner: 1 }, { slots: 1, hq: 6, owner: 1 });
  concedeStep(bases.g, null, tp, A.humanSide); bases.g.time += CONCEDE.hold + 30;
  assert.equal(concedeStep(bases.g, null, tp, A.humanSide), 0, 'a side still holding many bases fights on');
});

test('a conceded civ falls at the next victory check and the match ends as a Surrender', () => {
  const g = create([ai, ai]);
  g.civs[1].concede = true;
  g.checkVictory();
  assert.equal(g.civs[1].alive, false);
  assert.equal(g.over, true);
  assert.equal(g.winner.how, 'Surrender');
  assert.equal(g.winner.civ, 0);
});

test('decided: a crushing lead finishes a rival on up to ENDGAME.most bases', () => {
  const target = { id: 9, owner: 1, hq: 1 };
  const bases = (n) => Array.from({ length: n }, (_, i) => ({ id: 10 + i, owner: 1, hq: 1 }));
  const p = { state: 'Final Assault', crush: true, adapt: { ratio: ENDGAME.crushing } };
  assert.equal(decided({ time: ENDGAME.real + 1 }, p, target, bases(ENDGAME.most)), true);
  assert.equal(decided({ time: ENDGAME.real + 1 }, p, target, bases(ENDGAME.most + 1)), false);
  assert.equal(decided({ time: ENDGAME.real + 1 }, { ...p, adapt: { ratio: ENDGAME.lead } }, target, bases(ENDGAME.left + 1)), false);
});

test('scaleNotice tells the human side when the boost starts, grows and ends; scaleWire gives the HUD figure', () => {
  const g = create([ai, { human: true }]);
  const sent = [];
  const notify = g.notify.bind(g);
  g.notify = (to, text, o) => { sent.push([to, text]); return notify(to, text, o); };
  const civ = g.civs[0], a = civ.aiPlan.adapt = { boost: .15 };
  at(g, 600);
  A._test.scaleNotice(g, civ, a);
  assert.equal(sent.length, 1); assert.equal(sent[0][0], 1); assert.ok(/\+15% income/.test(sent[0][1]), sent[0][1]);
  a.boost = .22; A._test.scaleNotice(g, civ, a);
  assert.equal(sent.length, 1, 'a small rise is not told again');
  at(g, 600 + A.SCALE_TELL.every + 1); a.boost = .38; A._test.scaleNotice(g, civ, a);
  assert.equal(sent.length, 2, 'a rise of 20 points later on is');
  a.boost = 0; A._test.scaleNotice(g, civ, a);
  assert.ok(/normal income/.test(sent[2][1]), 'and the end');
  a.boost = -.2; A._test.scaleNotice(g, civ, a);
  assert.ok(/less income/.test(sent[3][1]), sent[3][1]);
  assert.deepEqual(A.scaleWire(g, g.civs[1]), { b: -20, n: civ.name });
  a.boost = .02;
  assert.equal(A.scaleWire(g, g.civs[1]), undefined, 'nothing under 5 %');
  assert.equal(A.scaleWire(g, g.civs[0]), undefined, 'not about your own side');
});

test('rush: the counter-attack needs the odds while a column is massed; a repelled alert needs the column out of sight', () => {
  const massed = { comp: { foes: { 1: { tank: R.RUSH.value * 2, rifle_squad: 100 } } } };
  assert.equal(R.counterBar({ time: 600 }, massed), R.RUSH.counterOdds);
  assert.equal(R.counterBar({ time: 600 }, { comp: { foes: { 1: { rifle_squad: 2000 } } } }), .9);
  assert.equal(R.counterBar({ time: R.RUSH.window[1] + 1 }, massed), .9, 'only in the early window');
  // the alert: two dead column tanks near a base, six more still in sight
  const g = { time: 600, horde: null, units: new Map(), sites: [], siteById: new Map(), lerpPoint: (a) => a };
  const p = { comp: massed.comp, rush: { at: 500, until: 700, peak: 2000, owner: 1, repelled: false, fought: true, ids: [101, 102] } };
  const column = Array.from({ length: 6 }, (_, i) => ({ id: 200 + i, owner: 1, type: 'tank', x: 50, z: 50 }));
  R.rushStep(g, { id: 0 }, p, [], [], column, () => {}, () => {});
  assert.ok(!p.rush.repelled, 'not repelled while the column is still in sight');
  R.rushStep(g, { id: 0 }, p, [], [], column.slice(0, R.RUSH.spent), () => {}, () => {});
  assert.ok(p.rush.repelled, 'repelled once it is spent');
});
