// fb/aiplay (2026-12-25): a stronger Adaptive AI that scales up quickly against a human who pulls ahead.
//  1. The opening economy (actionAIEconomy): captured cities settled early, outposts taken in parallel, processor levels.
//  2. Against a human side (actionAIAdaptive.HUMAN): fast measurement with a trend, a ceiling above Expert, no easing
//     off while the human leads, a bounded catch-up income boost that fades once the match is even, a gentle way down.
//  3. Determinism and save / restore of the new plan state.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { TICK_HZ, ADAPTIVE, aiLevel } = await import('../server/sim/constants.js');
const { addFacility, openSlots, productionStep } = await import('../server/sim/actionBases.js');
const A = await import('../server/sim/actionAIAdaptive.js');
const E = await import('../server/sim/actionAIEconomy.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = (slots, seed = 41) => new ActionGame({ id: 'aiplay-' + seed, seed, style: 'pangaea', slots });
const at = (g, seconds) => { g.tickN = Math.round(seconds * TICK_HZ); g.time = g.tickN / TICK_HZ; };
const ai = { human: false, difficulty: 'adaptive' };
const step = (g, a, mine, theirs, dt = A.HUMAN.every) => { at(g, g.time + dt); A.humanStep(g, a, mine, theirs, 1); };

test('a human rival is recognised; AI-only and Blight matches are not', () => {
  const g = create([ai, { human: true }]);
  const pw = A.powers(g);
  assert.ok(A.humanRival(g, g.civs[0], pw) > 0, 'a human seat across the table');
  const h = create([ai, ai]);
  assert.equal(A.humanRival(h, h.civs[0], A.powers(h)), 0, 'Watch AI Match: no human rival');
  h.civs[1].aiPlan.script = { proxy: 'strong', human: true };
  assert.ok(A.humanRival(h, h.civs[0], A.powers(h)) > 0, "a probe's stand-in counts as a human seat");
  assert.equal(A.humanRival(h, h.civs[1], A.powers(h)), 0, 'the stand-in itself does not scale');
  const blight = { ...g, horde: { mode: 'survival' }, civs: g.civs, hostile: g.hostile.bind(g) };
  assert.equal(A.humanRival(blight, g.civs[0], pw), 0, 'never in a Blight match');
});

test('behind a human pulling ahead, the level climbs to Brutal within two minutes and the boost follows', () => {
  const g = create([ai, { human: true }]);
  at(g, 300);
  const a = { level: ADAPTIVE.start, ease: .4 };
  let reached = null;
  for (let i = 0; i < 12; i++) {
    const before = a.level;
    step(g, a, 1000, 1000 * (1.4 + i * .05));
    assert.ok(a.level - before <= A.HUMAN.up + 1e-9, 'never more than HUMAN.up a step');
    assert.equal(a.ease, 0, 'no easing off while the human leads');
    if (reached == null && a.level >= A.HUMAN.max) reached = (i + 1) * A.HUMAN.every;
  }
  assert.ok(reached != null && reached <= 120, `Brutal (${A.HUMAN.max}) within two minutes (took ${reached} s)`);
  assert.ok(A.HUMAN.max > ADAPTIVE.max, 'the ceiling is above the AI-vs-AI band');
  assert.ok(a.boost > 0 && a.boost <= A.HUMAN.boost.max, `the catch-up boost is on and bounded (${a.boost})`);
  assert.ok(aiLevel({ aiPlan: { adapt: a } }) === A.HUMAN.max);
});

test('the trend counts: a gap that is still small but widening fast is answered early', () => {
  const g = create([ai, { human: true }]);
  at(g, 240);
  const flat = { level: ADAPTIVE.start }, rising = { level: ADAPTIVE.start };
  for (let i = 0; i < 6; i++) { step(g, flat, 1000, 1150); A.humanStep(g, rising, 1000, 1000 + i * 60, 1); }
  assert.ok(rising.gap > 1.25, `projected along its trend (${rising.gap})`);
  assert.ok(rising.level > flat.level, `the widening gap ranks higher (${rising.level} vs ${flat.level})`);
});

test('the boost is bounded, fades once the match evens out, and the level comes down gently', () => {
  const g = create([ai, { human: true }]);
  at(g, 600);
  const a = { level: ADAPTIVE.start };
  for (let i = 0; i < 20; i++) step(g, a, 1000, 3000);
  assert.equal(a.boost, A.HUMAN.boost.max, 'at most HUMAN.boost.max');
  assert.equal(a.level, A.HUMAN.max);
  let steps = 0;
  a.gaps = [];
  while (a.boost > 0 && steps < 100) { step(g, a, 1000, 950); steps++; }
  assert.ok(steps * A.HUMAN.every >= 150, `the boost fades over minutes, not at once (${steps * A.HUMAN.every} s)`);
  assert.ok(steps * A.HUMAN.every <= 260, `but it does fade (${steps * A.HUMAN.every} s)`);
  assert.ok(a.level >= A.HUMAN.max - steps * A.HUMAN.down - 1e-9, 'the level comes down by at most HUMAN.down a step');
  for (let i = 0; i < 80; i++) step(g, a, 1500, 1000);
  assert.ok(a.level <= ADAPTIVE.min && a.level >= A.HUMAN.lead.min, `well ahead of a struggling player it settles at the bottom of the band (${a.level})`);
  const L = A.HUMAN.lead;
  assert.ok(Math.abs(a.boost + L.max * (1.5 - L.from) / (L.full - L.from)) < 1e-3, `no catch-up boost, a partial handicap 1.5x ahead (${a.boost})`);
});

test('far ahead of a struggling player: the ease builds up without fading late, a bounded handicap, both undone when the player recovers', () => {
  const g = create([ai, { human: true }]);
  at(g, 2400);   // past the AI-vs-AI ease fade
  const a = { level: ADAPTIVE.start };
  step(g, a, 3000, 1000);
  assert.ok(a.ease > 0 && a.ease <= .1, `the ease builds up a step at a time (${a.ease})`);
  for (let i = 0; i < 60; i++) step(g, a, 3000, 1000);
  assert.equal(a.ease, 1, 'eased off fully, late in the match too');
  assert.equal(a.boost, -A.HUMAN.lead.max, 'the handicap is bounded');
  assert.equal(a.level, A.HUMAN.lead.min, 'below Standard far ahead');
  a.gaps = [];
  for (let i = 0; i < 12; i++) step(g, a, 1000, 1000);
  assert.equal(a.ease, 0, 'level again: no easing off');
  assert.ok(a.boost === 0, `the handicap is gone within two minutes (${a.boost})`);
  productionStep(g, .1);
  const plain = g.civs[0].rates.materials;
  g.civs[0].aiPlan.adapt = { level: 1, boost: -.25 };
  productionStep(g, .1);
  assert.ok(Math.abs(g.civs[0].rates.materials - plain * .75) < 1e-6, 'the production pass applies the handicap');
});

test('no boost or handicap when the lobby set seat income multipliers (the level still scales)', () => {
  const g = create([ai, { human: true }]);
  g.civs[1].income = 2;
  at(g, 600);
  const a = { level: ADAPTIVE.start };
  for (let i = 0; i < 12; i++) step(g, a, 1000, 3000);
  assert.equal(a.boost, 0);
  assert.equal(a.level, A.HUMAN.max);
});

test('adaptStep: every 10 s against a human, every 20 s against AIs; a boost left over fades against AIs', () => {
  const g = create([ai, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan;
  at(g, 200);
  A.adaptStep(g, civ, p, [], 10);
  assert.equal(p.adapt.evalAt, g.time + A.HUMAN.every);
  const h = create([ai, ai]);
  at(h, 200);
  A.adaptStep(h, h.civs[0], h.civs[0].aiPlan, [], 10);
  assert.equal(h.civs[0].aiPlan.adapt.evalAt, h.time + A.ADAPT.every);
  assert.ok(!h.civs[0].aiPlan.adapt.boost, 'no boost in an AI-only match');
  h.civs[0].aiPlan.adapt.boost = .1; h.civs[0].aiPlan.adapt.evalAt = 0;
  A.adaptStep(h, h.civs[0], h.civs[0].aiPlan, [], 10);
  assert.ok(Math.abs(h.civs[0].aiPlan.adapt.boost - (.1 - A.HUMAN.boost.down)) < 1e-9);
});

test('the boost raises the AI income in the production pass (and nobody else\'s)', () => {
  const g = create([ai, { human: true }]);
  productionStep(g, .1);
  const plain = [g.civs[0].rates.materials, g.civs[1].rates.materials];
  g.civs[0].aiPlan.adapt = { level: 3, boost: .25 };
  productionStep(g, .1);
  assert.ok(Math.abs(g.civs[0].rates.materials - plain[0] * 1.25) < 1e-6, `${g.civs[0].rates.materials} vs ${plain[0]} x 1.25`);
  assert.equal(g.civs[1].rates.materials, plain[1]);
});

test('settleEarly: a city held a few seconds is settled first from minute 2, not before, not contested, not in the Blight', () => {
  const g = create([ai, ai]);
  const civ = g.civs[0], site = g.sites.find((s) => s.slots && s.start === undefined);
  site.owner = civ.id; site.claimedAt = 100; site.hq = 0;
  const bases = [g.sites[0], site];
  at(g, 110);
  assert.equal(E.settleEarly(g, civ, bases, 600), null, 'not in the first two minutes');
  at(g, 130);
  assert.equal(E.settleEarly(g, civ, bases, 600), site);
  at(g, 112 + E.EARLY.from - 100); site.claimedAt = g.time - 2;
  assert.equal(E.settleEarly(g, civ, bases, 600), null, 'held only two seconds');
  site.claimedAt = 100; site.contested = true;
  assert.equal(E.settleEarly(g, civ, bases, 600), null, 'contested');
  site.contested = false;
  at(g, 700);
  assert.equal(E.settleEarly(g, civ, bases, 600), null, 'pacing.settleFirst takes over from minute 10');
  at(g, 300);
  assert.equal(E.settleEarly({ ...g, time: 300, horde: { mode: 'survival' } }, civ, bases, 600), null);
});

test('grabOutposts: pairs of infantry go for the free outposts near home, held out of other drafts, and come back', () => {
  const g = create([ai, ai]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  at(g, 60);
  const outposts = g.sites.filter((s) => !s.slots && s.owner < 0 && E.GRAB.kinds[s.kind] != null).sort((a, b) => Math.hypot(a.x - home.x, a.z - home.z) - Math.hypot(b.x - home.x, b.z - home.z));
  assert.ok(outposts.length, 'the test map has outposts');
  for (const s of outposts) { s.x = home.x + 6; s.z = home.z + 6 + outposts.indexOf(s); }
  const squads = Array.from({ length: 6 }, (_, i) => g.spawn(civ, 'rifle_squad', { x: home.x + 2, z: home.z + 2 }, 1 + i * .3)).filter(Boolean);
  const orders = [];
  E.grabOutposts(g, civ, p, squads, [], home, (game, c, holder, units) => orders.push(units.length), (game, units, point) => orders.push(['move', units.length]));
  assert.ok(p.grab && p.grab.length >= 1 && p.grab.length <= E.GRAB.most, 'detachments out');
  for (const gr of p.grab) assert.equal(gr.ids.length, E.GRAB.size, 'a pair each');
  const held = new Set(A.probeIds(p));
  for (const id of E.grabIds(p)) assert.ok(held.has(id), 'kept out of other drafts (probeIds)');
  const first = g.siteById.get(p.grab[0].site);
  first.owner = civ.id;
  at(g, 70);
  E.grabOutposts(g, civ, p, [], [], home, () => {}, () => {});
  assert.ok(!(p.grab || []).some((gr) => gr.site === first.id), 'a captured outpost releases its pair');
  at(g, E.GRAB.until + E.GRAB.hold + 5);
  E.grabOutposts(g, civ, p, [], [], home, () => {}, () => {});
  assert.equal(p.grab, null, 'the opening grabs end');
});

test('ecoUpgrades buys a processor level as soon as it pays, and not while the programme saves', () => {
  const g = create([ai, ai]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  at(g, 400);
  civ.age = 1;
  const slot = openSlots(g, home)[0];
  const depot = addFacility(g, civ, home, 'depot', slot, { instant: true });
  civ.res = { materials: 2000, energy: 2000 };
  p.nuke = { saving: true };
  assert.equal(E.ecoUpgrades(g, civ, p), false, 'the strategic bank comes first');
  p.nuke = null;
  assert.equal(E.ecoUpgrades(g, civ, p), true);
  assert.ok(depot.project || (depot.level || 1) > 1, 'the level is under way');
  civ.res = { materials: 50, energy: 2000 };
  assert.equal(E.ecoUpgrades(g, civ, p), false, 'not without the price in hand');
});

test('against a human stand-in the plan state is plain data: deterministic, saved and restored', () => {
  const run = () => {
    const g = new ActionGame({ id: 'aiplay-det', seed: 9, style: 'pangaea', slots: [ai, ai] });
    g.civs[1].aiPlan.script = { proxy: 'strong', human: true };
    for (let i = 0; i < 600 * 5; i++) { g.tick(); g.outbox.length = 0; }
    return g;
  };
  const a = run(), b = run();
  assert.deepEqual(a.civs[0].aiPlan.adapt, b.civs[0].aiPlan.adapt, 'the same match plays the same');
  assert.deepEqual(a.civs[0].res, b.civs[0].res);
  assert.ok(Array.isArray(a.civs[0].aiPlan.adapt.gaps) && a.civs[0].aiPlan.adapt.gaps.length, 'the trend samples are kept');
  const back = restoreGame(serializeGame(a));
  assert.deepEqual(back.civs[0].aiPlan.adapt, a.civs[0].aiPlan.adapt, 'saved and restored with the plan');
  assert.deepEqual(back.civs[0].aiPlan.grab ?? null, a.civs[0].aiPlan.grab ?? null);
  for (let i = 0; i < 300; i++) { a.tick(); a.outbox.length = 0; back.tick(); back.outbox.length = 0; }
  assert.deepEqual(back.civs[0].aiPlan.adapt, a.civs[0].aiPlan.adapt, 'and plays on the same after a restore');
});
