// pacing (2026-12-22): a global pacing and economy pass toward normal matches of 25-40 minutes without a faster early
// game (docs/balance/ECONOMY_PACING.md; numbers in docs/feedback/2026-12-18/progress/pacing.md).
//  1. From minute 10 the AI settles a captured city before it spends the price on more troops, facilities or works.
//  2. An AI banking energy it cannot spend builds Materials Processors instead of outer-base Energy Generators.
//  3. A Final Assault whose objective's headquarters has fallen moves on to the rival's next base.
//  4. The strategic missile's price leans toward energy (the same total).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { addFacility, openSlots, settlementCost } = await import('../server/sim/actionBases.js');
const { productionCommitment } = await import('../server/sim/actionProduction.js');
const { TICK_HZ } = await import('../server/sim/constants.js');
const { ACTION_BUILDINGS, MISSILE_PROJECT } = await import('../server/sim/actionDefinitions.js');
const { planActionAI } = await import('../server/sim/actionAI.js');
const pacing = await import('../server/sim/pacing.js');

const create = (slots, seed = 41) => new ActionGame({ id: 'pacing-' + seed, seed, style: 'pangaea', slots });
const at = (g, seconds) => { g.tickN = Math.round(seconds * TICK_HZ); g.time = g.tickN / TICK_HZ; };
const twoAI = () => create([{ human: false, difficulty: 'adaptive' }, { human: true }]);
/** Hand civ a city ruin captured `ago` seconds before `now` (no headquarters yet). */
function capture(g, civ, now, ago) {
  const site = g.sites.find((s) => s.slots && s.owner < 0 && !s.hq);
  site.owner = civ.id; site.claimedAt = now - ago; site.contested = false;
  return site;
}

// ---------------------------------------------------------------- 1. settle captured cities
test('settle first: only from minute 10, only a city held a minute without a headquarters', () => {
  const g = twoAI(), civ = g.civs[0];
  const bases = () => g.sites.filter((s) => s.owner === civ.id && s.slots);
  at(g, 500);
  const site = capture(g, civ, 500, 200);
  assert.equal(pacing.settleFirst(g, civ, bases()), null, 'the early game (before minute 10) is untouched');
  at(g, 700); site.claimedAt = 700 - 30;
  assert.equal(pacing.settleFirst(g, civ, bases()), null, 'a city taken half a minute ago is not yet waiting');
  site.claimedAt = 700 - pacing.SETTLE_FIRST.wait;
  assert.equal(pacing.settleFirst(g, civ, bases()), site, 'held a minute without a headquarters: settle it first');
  site.contested = true;
  assert.equal(pacing.settleFirst(g, civ, bases()), null, 'not while it is contested');
  site.contested = false;
  const older = capture(g, civ, 700, 300);
  assert.equal(pacing.settleFirst(g, civ, bases()), older, 'the city held longest comes first');
  assert.equal(pacing.settleFirst({ ...g, time: 700, horde: { mode: 'survival' } }, civ, bases()), null, 'not in the Blight modes');
});

test('settle first: a captured city keeps its price in the bank instead of buying troops while the army is short', () => {
  const run = (waiting) => {
    const g = twoAI(), civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
    at(g, 900); civ.age = 1; home.tier = 2;   // at Tier II by minute 15, as every AI is (the Tier II advance never waits for a city)
    for (const type of ['depot', 'barracks', 'power_plant']) { const slot = openSlots(g, home)[0]; if (slot != null) addFacility(g, civ, home, type, slot, { instant: true }); }
    const site = capture(g, civ, 900, waiting ? 120 : 5);
    // an army a little under 70 % of its floor (8 + 15 = 23 at minute 15): "pressed" by the old rule
    for (let i = 0; i < 13; i++) g.spawn(civ, 'rifle_squad', home, 1.4 + (i % 4) * .3);
    const price = settlementCost(g, civ, site.claimRoad).materials;
    civ.res = { materials: price - 60, energy: 900 };
    p.next = 0;
    planActionAI(g, civ);
    return { left: civ.res.materials - productionCommitment(g, civ).materials, price };
  };
  const fresh = run(false), waiting = run(true);
  assert.ok(fresh.left < fresh.price - 120, `a city just taken: the short army is fed first (${fresh.left} of ${fresh.price} left)`);
  // economy buildings and their upgrades still go ahead (a Materials Processor level is 150 here); troops do not
  assert.ok(waiting.left >= waiting.price - 60 - 150 - 1, `a city waiting a minute: its price is kept (${waiting.left} of ${waiting.price} left)`);
  assert.ok(waiting.left > fresh.left + 100, `more is kept for a waiting city (${waiting.left}) than for a fresh one (${fresh.left})`);
});

test('settle first: facilities and the unit lines wait for the headquarters, economy buildings do not', () => {
  const civ = { res: { materials: 900 } };
  assert.equal(pacing.keepsReserve(civ, 'barracks', 0), true, 'no city waiting: build');
  assert.equal(pacing.keepsReserve(civ, 'barracks', 800), false, 'a Barracks would eat into an 800 settlement');
  assert.equal(pacing.keepsReserve(civ, 'barracks', 700), true, '900 - 170 still keeps 700');
  assert.equal(pacing.keepsReserve(civ, 'depot', 5000), true, 'a Materials Processor always goes ahead');
  assert.equal(pacing.keepsReserve(civ, 'power_plant', 5000), true, 'so does an Energy Generator');
});

// ---------------------------------------------------------------- 2. energy-rich build lists
test('energy-rich: banked energy turns an outer base\'s generator into a processor, down to one generator per two bases', () => {
  const g = twoAI(), civ = g.civs[0];
  at(g, 900); civ.age = 1;
  civ.res = { materials: 300, energy: 1500 };
  assert.equal(pacing.energyRich(g, civ), true);
  civ.res = { materials: 700, energy: 1500 };
  assert.equal(pacing.energyRich(g, civ), false, 'not when materials are banked too');
  civ.res = { materials: 100, energy: 900 };
  assert.equal(pacing.energyRich(g, civ), false, 'not below the stock threshold');
  civ.res = { materials: 100, energy: 3000 };
  at(g, 500);
  assert.equal(pacing.energyRich(g, civ), false, 'never in the early game');
  at(g, 900); civ.age = 0;
  assert.equal(pacing.energyRich(g, civ), false, 'never at Tier I');
  assert.deepEqual(pacing.materialsList(['depot', 'power_plant', 'barracks']), ['depot', 'depot', 'barracks']);
  // one generator per two bases is kept
  civ.age = 1;
  const home = g.sites[0];
  const bases = [home, { hq: 1 }, { hq: 2 }];
  assert.equal(pacing.keepsGenerators(g, civ, bases), false, 'no generator yet: the next outer base builds one');
  addFacility(g, civ, home, 'power_plant', openSlots(g, home)[0], { instant: true });
  assert.equal(pacing.keepsGenerators(g, civ, bases), false, 'three bases need two');
  addFacility(g, civ, home, 'power_plant', openSlots(g, home)[0], { instant: true });
  assert.equal(pacing.keepsGenerators(g, civ, bases), true);
});

// ---------------------------------------------------------------- 3. a Final Assault on a ruin
test('ruin move-on: a fallen headquarters is given a minute, then the assault turns to the rival\'s next base', () => {
  const site = { id: 7, slots: [1], hq: 0, owner: -1, by: -1, progress: 0, contested: false };
  const next = { id: 9, hq: 55 }, ruin = { id: 7, hq: 0 };
  const g = { time: 1000, siteById: new Map([[7, site]]) }, civ = { id: 0 }, p = {};
  assert.equal(pacing.ruinMoveOn(g, civ, p, ruin, [ruin, next]), null, 'the first minute: take the ruin');
  g.time = 1000 + pacing.RUIN_MOVE_ON.hold - 1;
  assert.equal(pacing.ruinMoveOn(g, civ, p, ruin, [ruin, next]), null);
  g.time = 1000 + pacing.RUIN_MOVE_ON.hold;
  site.by = 0; site.progress = 3;
  assert.equal(pacing.ruinMoveOn(g, civ, p, ruin, [ruin, next]), null, 'its own capture under way: finish it');
  g.time = 1000 + pacing.RUIN_MOVE_ON.most;
  assert.equal(pacing.ruinMoveOn(g, civ, p, ruin, [ruin, next]), next, 'never longer than the cap');
  site.by = -1; site.progress = 0;
  g.time = 1000 + pacing.RUIN_MOVE_ON.hold + 5;
  assert.equal(pacing.ruinMoveOn(g, civ, { ruinAt: { site: 7, at: 1000 } }, ruin, [ruin]), null, 'the rival has no other base: stay');
  assert.equal(pacing.ruinMoveOn(g, civ, { ruinAt: { site: 7, at: 1000 } }, ruin, [ruin, { id: 11, hq: 0 }, next]), next, 'the next base with a headquarters');
  site.hq = 12;
  const q = { ruinAt: { site: 7, at: 1 } };
  assert.equal(pacing.ruinMoveOn(g, civ, q, ruin, [ruin, next]), null, 'a living headquarters is no ruin');
  assert.equal(q.ruinAt, null, 'and the ruin clock is cleared');
});

// ---------------------------------------------------------------- 4. the strategic missile's price
test('strategic missile: the same total price, leaning toward energy (R26 kept it 1.5x the 0.11 price)', () => {
  const { materials, energy } = MISSILE_PROJECT.cost;
  assert.equal(materials + energy, 2160 + 1710, 'the R26 total is unchanged');
  assert.ok(energy > materials, 'energy, the late game\'s spare resource, carries most of it');
  assert.ok(materials < 2160, 'fewer materials than before');
  const silo = ACTION_BUILDINGS.missile_silo.cost;
  assert.equal(silo.materials + silo.energy, 750 + 500, 'the silo keeps its total too');
  assert.ok(silo.materials < 750);
});

// ---------------------------------------------------------------- 5. an overwhelming Final Assault
const ops = await import('../server/sim/actionAIOps.js');
test('crush: an overwhelming Final Assault musters briefly; an even one waits for its stragglers', () => {
  const muster = (crush) => {
    const g = twoAI(), civ = g.civs[0], p = civ.aiPlan, home = g.sites[0], target = g.sites[1];
    at(g, 2000);
    civ.siteIntel.set(target.id, g.siteWire(target, civ, true)); civ.explored.fill(1);
    const near = g.lerpPoint(target, home, Math.min(.9, 16 / Math.hypot(target.x - home.x, target.z - home.z)));
    const owned = Array.from({ length: 24 }, (_, i) => g.spawn(civ, i % 2 ? 'tank' : 'rifle_squad', near, 1 + (i % 6) * .3)).filter(Boolean);
    p.state = 'Final Assault'; p.target = target.id; p.crush = crush; p.troops = owned.map((u) => u.id);
    ops.runOperation(g, civ, p, owned, [], home, civ.siteIntel.get(target.id));
    return p.op.musterLimit - g.time;
  };
  assert.ok(muster(true) <= pacing.CRUSH.muster + .01, `crushing odds: at most ${pacing.CRUSH.muster} s of muster (${muster(true)})`);
  assert.ok(muster(false) > pacing.CRUSH.muster, `even odds: the longer muster (${muster(false)})`);
});

// ---------------------------------------------------------------- 6. the anti-snowball windows
const adaptive = await import('../server/sim/actionAIAdaptive.js');
test('anti-snowball windows: five minutes earlier, none before minute 20', () => {
  const { ADAPT, SHIELD } = adaptive;
  assert.deepEqual(ADAPT.fade, [1200, 1800], 'the leader eases off until minutes 20-30');
  assert.deepEqual(ADAPT.band, [1800, 2400], 'the trailing side\'s skill band fades over minutes 30-40');
  assert.deepEqual(SHIELD.fade, [1500, 2100], 'the defender\'s shield fades over minutes 25-35');
  assert.deepEqual(SHIELD.late.slice(0, 2), [1800, 2400], 'late wear over minutes 30-40');
  for (const t of [ADAPT.fade[0], ADAPT.band[0], SHIELD.fade[0], SHIELD.late[0]]) assert.ok(t >= 1200, 'the early game keeps every protection');
  // a far-behind side keeps its shield at minute 24, has lost it by minute 36
  const g = create([{ human: false, difficulty: 'adaptive' }, { human: false, difficulty: 'adaptive' }]);
  const strong = g.sites[1];
  for (let i = 0; i < 30; i++) g.spawn(g.civs[1], 'tank', strong, 1.2 + (i % 6) * .3);
  at(g, 1440); adaptive.updateStanding(g);
  assert.ok(g.civs[0].siegeShield < 1, `minute 24: shielded (${g.civs[0].siegeShield})`);
  at(g, 2160); adaptive.updateStanding(g);
  assert.ok(g.civs[0].siegeShield >= 1, `minute 36: no shield left (${g.civs[0].siegeShield})`);
  assert.equal(pacing.CHURN_EVERYWHERE, true);
});
