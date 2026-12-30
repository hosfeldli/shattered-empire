// ffapace (2026-12-23): the last stretch of 4-player matches (server/sim/lateFronts.js; numbers in
// docs/feedback/2026-12-18/progress/ffapace.md).
//  1. A leader with crushing odds opens a second front on another rival's base, run as an operation of its own.
//  2. Closing in, objectives are ranked by the ground route, not the straight line.
//  3. In a free-for-all, the AI rivals of a runaway leader ally against it (a pact: they stop fighting each other).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { TICK_HZ } = await import('../server/sim/constants.js');
const { probeIds } = await import('../server/sim/actionAIAdaptive.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js').catch(() => ({}));
const fronts = await import('../server/sim/lateFronts.js');
const { SECOND_FRONT, COALITION, openFront, runFront, frontIds, rankDistance, routeDistance, coalitionStep, inPact } = fronts;

const create = (slots, seed = 23) => new ActionGame({ id: 'ffapace-' + seed, seed, style: 'pangaea', slots });
const at = (g, seconds) => { g.tickN = Math.round(seconds * TICK_HZ); g.time = g.tickN / TICK_HZ; };
const ai = { human: false, difficulty: 'adaptive' };

/** A leader (seat 0) in a Final Assault on seat 1's capital with a 60-strong army; seat 2 holds one base. */
function leaderScene(seats = 3) {
  const g = create(Array.from({ length: seats }, () => ai));
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  at(g, 1600);
  for (let i = 0; i < 60; i++) g.spawn(civ, i % 3 ? 'rifle_squad' : 'tank', home, 1.4 + (i % 8) * .35);
  const owned = [...g.units.values()].filter((u) => u.owner === civ.id && !u.auto);
  p.state = 'Final Assault'; p.target = g.sites[1].id; p.troops = owned.map((u) => u.id);
  p.adapt = { ...(p.adapt || {}), ratio: 2.4 };
  const base = (s) => ({ id: s.id, x: s.x, z: s.z, radius: s.radius, owner: s.owner, hq: 1, tier: 1 });
  const target = base(g.sites[1]);
  const enemyBases = g.civs.slice(1).map((c) => base(g.sites[c.id]));
  return { g, civ, p, owned, target, enemyBases };
}
// the strike force's odds on a site with `share` of it: crushing on the main objective, 10:1 on the others
const oddsOf = (target, main = 6, other = 10) => (s, share) => (s.id === target.id ? main : other) * share;
const left = () => 1;

// ---------------------------------------------------------------- 1. the second front
test('second front: only late, only with a clear lead and crushing odds on the main objective', () => {
  const late = leaderScene(), { g, civ, p, owned, target, enemyBases } = late;
  at(g, SECOND_FRONT.real - 30);
  assert.equal(openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left), null, 'not before minute 18');
  at(g, 1600); p.frontAt = 0;
  p.adapt.ratio = 1.5;
  assert.equal(openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left), null, 'not without a clear lead in the match');
  p.adapt.ratio = 2.4; p.frontAt = 0;
  assert.equal(openFront(g, civ, p, owned, target, enemyBases, oddsOf(target, 2.5), left), null, 'not when the main thrust is not crushing');
  p.frontAt = 0; p.state = 'Attacking';
  assert.equal(openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left), null, 'only from a Final Assault');
  p.state = 'Final Assault'; p.frontAt = 0;
  assert.equal(openFront(g, civ, p, owned.slice(0, SECOND_FRONT.army - 1), target, enemyBases, oddsOf(target), left), null, 'not with a small army');
  p.frontAt = 0;
  assert.equal(openFront({ ...g, time: 1600, horde: { mode: 'survival' } }, civ, p, owned, target, enemyBases, oddsOf(target), left), null, 'not in the Blight modes');
});

test('second front: detaches enough troops for the other rival\'s base and leaves the main thrust its odds', () => {
  const { g, civ, p, owned, target, enemyBases } = leaderScene();
  const front = openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left);
  assert.ok(front, 'a second front opens');
  assert.equal(front.site, g.sites[2].id, 'against the other rival, not the main objective');
  assert.ok(front.ids.length >= SECOND_FRONT.min && front.ids.length <= SECOND_FRONT.max, `${front.ids.length} units`);
  assert.ok(front.ids.filter((id) => g.units.get(id).type === 'rifle_squad').length >= 3, 'with squads that can take the ruin');
  const ids = new Set(front.ids);
  assert.ok(!p.troops.some((id) => ids.has(id)), 'its troops leave the main operation');
  assert.deepEqual(frontIds(p), front.ids);
  assert.ok(front.ids.every((id) => probeIds(p).includes(id)), 'and are held from the other drafts');
  // the main thrust may not drop under SECOND_FRONT.keep on its own objective: 2.2:1 cannot spare 1.6 / 10
  const tight = leaderScene();
  assert.equal(openFront(tight.g, tight.civ, tight.p, tight.owned, tight.target, tight.enemyBases, oddsOf(tight.target, 3.1, 4), left), null,
    'a second objective needing more than the main thrust can spare is not taken on');
});

test('second front: a 2-player match never splits against the one rival', () => {
  const { g, civ, p, owned, target } = leaderScene(2);
  const second = { ...target, id: g.sites.find((s) => s.slots && s.id !== target.id && s.id !== g.sites[0].id).id, x: target.x + 30, z: target.z };
  assert.equal(openFront(g, civ, p, owned, target, [target, second], oddsOf(target), left), null);
});

test('second front: ends when its base is taken, and when it is beaten off', () => {
  const { g, civ, p, owned, target, enemyBases } = leaderScene();
  const front = openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left);
  const site = g.siteById.get(front.site);
  site.owner = civ.id;
  runFront(g, civ, p, owned, [], g.sites[0]);
  assert.equal(p.front, null, 'taken: the front closes');
  assert.equal(p.frontsWon, 1);
  site.owner = 2; p.frontAt = 0;
  const again = openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left);
  assert.ok(again);
  for (const id of again.ids.slice(3)) g.units.delete(id);
  runFront(g, civ, p, [...g.units.values()].filter((u) => u.owner === civ.id), [], g.sites[0]);
  assert.equal(p.front, null, 'beaten: the front closes');
  assert.equal(p.frontAvoid.site, again.site, 'and its objective is avoided for a while');
});

test('second front: its operation keeps its own state and leaves the main operation alone', () => {
  const { g, civ, p, owned, target, enemyBases } = leaderScene();
  p.op = { target: target.id, started: 1500, forces: [], launched: true, marker: 'main' };
  const front = openFront(g, civ, p, owned, target, enemyBases, oddsOf(target), left);
  runFront(g, civ, p, owned, [], g.sites[0]);
  assert.equal(p.op.marker, 'main', 'the main operation is untouched');
  assert.ok(p.front, 'the front is still running');
  assert.equal(p.front.plan.op?.target, front.site, 'its own operation, against its own objective');
  assert.doesNotThrow(() => JSON.stringify(p.front), 'plain data (saved with the plan)');
});

// ---------------------------------------------------------------- 2. objectives by the ground route
test('route ranking: closing from minute 15, the ground route; otherwise the straight line', () => {
  const g = create([ai, ai]);
  const home = g.sites[0], s = g.sites[1];
  const line = Math.hypot(home.x - s.x, home.z - s.z);
  at(g, 600);
  assert.equal(rankDistance(g, home, s, true), line, 'the early game is untouched');
  at(g, 1000);
  assert.equal(rankDistance(g, home, s, false), line, 'not closing: as before');
  const d = rankDistance(g, home, s, true);
  assert.ok(d >= line, `the route (${d.toFixed(1)}) is never shorter than the line (${line.toFixed(1)})`);
  assert.equal(routeDistance(g, home, s), d, 'cached');
});

// ---------------------------------------------------------------- 3. rivals ally against a runaway leader
function ffa(slots) {
  const g = create(slots);
  at(g, COALITION.from + 60);
  return g;
}
const power = (values) => () => Float64Array.from(values);

test('coalition: the AI rivals of a runaway human leader ally against it, from minute 20', () => {
  const aiLed = ffa([ai, ai, ai, ai]);
  assert.equal(coalitionStep(aiLed, power([9000, 4000, 3000, 2000])), null, 'an AI leader: no alliance (it made AI-only matches longer)');
  const g = ffa([{ human: true }, ai, ai, ai]);
  at(g, COALITION.from - 30);
  assert.equal(coalitionStep(g, power([9000, 4000, 3000, 2000])), null, 'not before minute 20');
  at(g, COALITION.from + 60);
  assert.equal(coalitionStep(g, power([6000, 4000, 3000, 2000])), null, 'a 1.5x lead is no runaway');
  at(g, COALITION.from + 80);
  const k = coalitionStep(g, power([9000, 4000, 3000, 2000]));
  assert.ok(k, 'a 2.25x lead: the rivals ally');
  assert.equal(k.leader, 0);
  assert.deepEqual(k.members, [1, 2, 3]);
  assert.equal(g.hostile(1, 2), false, 'the allies stop fighting each other');
  assert.equal(inPact(g, 2, 3), true);
  assert.equal(g.hostile(1, 0), true, 'and keep fighting the leader');
  assert.equal(g.hostile(0, 3), true);
  assert.ok(!g.outbox.some(([to, m]) => to === -1 && /Rivals are allying against/.test(m.text)), 'no notice (quiet alerts, 2026-12-29)');
  at(g, COALITION.from + 100);
  assert.ok(coalitionStep(g, power([7000, 4000, 3000, 2000])), 'kept while the leader is well ahead');
  at(g, COALITION.from + 120);
  assert.equal(coalitionStep(g, power([5000, 4000, 3000, 2000])), null, 'under 1.3x: the alliance breaks up');
  assert.equal(g.hostile(1, 2), true);
  at(g, COALITION.from + 140);
  assert.equal(coalitionStep(g, power([9000, 4000, 3000, 2000])), null, 'not again straight away');
});

test('coalition: only AIs, never binding a human, never in team matches, ends with a fallen rival', () => {
  const withHuman = ffa([{ human: true }, ai, { human: true }, ai]);
  assert.equal(coalitionStep(withHuman, power([9000, 4000, 3000, 2000])), null, 'a human among the rivals: no pact');
  const humanLeader = ffa([{ human: true }, ai, ai, ai]);
  assert.ok(coalitionStep(humanLeader, power([9000, 4000, 3000, 2000])), 'a runaway human leader: the AIs gang up');
  humanLeader.civs[2].alive = false;
  at(humanLeader, COALITION.from + 90);
  assert.equal(coalitionStep(humanLeader, power([9000, 4000, 0, 2000])), null, 'a member fell: the alliance is over');
  const teams = new ActionGame({ id: 'ffapace-teams', seed: 5, style: 'pangaea', slots: [{ human: true }, ai, ai, ai], teamSize: 2 });
  at(teams, COALITION.from + 60);
  assert.equal(coalitionStep(teams, power([9000, 4000, 3000, 2000])), null, 'team matches keep their teams');
  const duel = ffa([{ human: true }, ai, ai]);
  duel.civs[2].alive = false;
  assert.equal(coalitionStep(duel, power([9000, 1000, 0])), null, 'two sides left: no alliance');
});

test('coalition: saved with the match', { skip: !serializeGame || !restoreGame }, () => {
  const g = ffa([{ human: true }, ai, ai, ai]);
  coalitionStep(g, power([9000, 4000, 3000, 2000]));
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(back.coalition, g.coalition);
  assert.equal(back.hostile(1, 2), false);
});
