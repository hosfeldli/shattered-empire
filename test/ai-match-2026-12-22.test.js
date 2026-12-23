// aimatch (2026-12-22, fun and visuals plan round 4): normal matches that are fun at the regular difficulty.
//  1. The strategic programme no longer pulls down and rebuilds a facility every half minute while it prepares.
//  2. The AI sees an early tank push coming and answers it in time (anti-tank, mines, falling back to its defences).
//  3. Each match style plays recognisably differently, and the player is told which one an AI favours.
//  4. Map pacing parameters for the maps that dragged.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { addFacility, openSlots, facilitiesAt } = await import('../server/sim/actionBases.js');
const { TICK_HZ } = await import('../server/sim/constants.js');
const ops = await import('../server/sim/actionAIOps.js');

const create = (slots, seed = 41) => new ActionGame({ id: 'aimatch-' + seed, seed, style: 'pangaea', slots });
const at = (g, seconds) => { g.tickN = Math.round(seconds * TICK_HZ); g.time = g.tickN / TICK_HZ; };
function army(g, civ, point, types, spread = 1.2) {
  const out = [];
  types.forEach((type, i) => { const u = g.spawn(civ, type, point, spread + (i % 5) * .35); if (u) out.push(u); });
  return out;
}
function know(g, civ, site) {
  civ.siteIntel.set(site.id, g.siteWire(site, civ, true));
  civ.explored.fill(1);
}

test('strategic programme: a cleared ring site is held for the lab, not refilled and cleared again', () => {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0], enemyHome = g.sites[1];
  at(g, 1700);
  civ.age = 2; home.tier = 3;
  civ.res = { materials: 6000, energy: 4000 };
  // a full Tier III main base with redundant facilities (two Barracks, two Heavy Weapons Works) and no lab yet
  for (const type of ['depot', 'barracks', 'barracks', 'power_plant', 'motor_works', 'heavy_weapons', 'heavy_weapons']) {
    const slot = openSlots(g, home)[0];
    if (slot != null) addFacility(g, civ, home, type, slot, { instant: true });
  }
  assert.equal(openSlots(g, home).length, 0, 'the main base starts full');
  know(g, civ, enemyHome);
  // one failed assault: the programme prepares (lab only) without a declared stalemate, so it banks nothing
  p.failedAt = { [enemyHome.id]: 1 };
  army(g, civ, home, Array.from({ length: 34 }, (_, i) => ['rifle_squad', 'anti_armor', 'tank'][i % 3]), 2.4);
  const demolished = [], refilled = [];
  let seq = g.eventSeq;
  const slotType = new Map(facilitiesAt(g, home).map((b) => [b.slot, b.type]));
  for (let i = 1; i <= 240 * TICK_HZ && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    civ.res.materials = Math.max(civ.res.materials, 3000); civ.res.energy = Math.max(civ.res.energy, 2000);
    for (const ev of g.events) if (ev.i > seq && ev.k === 'demolish' && ev.ow === civ.id) demolished.push({ t: g.time, type: ev.ty });
    seq = g.eventSeq;
    if (i % 10) continue;
    for (const b of facilitiesAt(g, home)) {
      if (slotType.get(b.slot) !== undefined && slotType.get(b.slot) !== null) continue;
      if (b.type !== 'advanced_lab' && b.type !== 'missile_silo') refilled.push({ t: g.time, type: b.type });
    }
    const now = new Map(facilitiesAt(g, home).map((b) => [b.slot, b.type]));
    for (const s of home.slots.slice(0, 7)) slotType.set(s, now.get(s) ?? null);
  }
  assert.ok(demolished.length >= 1, 'the programme cleared a ring site');
  assert.ok(demolished.length <= 2, `at most two sites cleared for a lab and a silo (${JSON.stringify(demolished)})`);
  assert.deepEqual(refilled, [], 'no ordinary facility was put on a site the programme cleared');
  assert.ok(facilitiesAt(g, home).some((b) => b.type === 'advanced_lab'), 'the lab went up on the cleared sites');
});

test('strategic programme: the hold names its host and the free sites it keeps', () => {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const p = g.civs[0].aiPlan, home = g.sites[0];
  at(g, 100);
  assert.equal(ops.programmeHold(g, p, home), 0, 'no programme, no hold');
  p.nuke = { hold: { site: home.id, until: 160, keep: 2 } };
  assert.equal(ops.programmeHold(g, p, home), 2);
  assert.equal(ops.programmeHold(g, p, g.sites[1]), 0, 'only at the host');
  at(g, 170);
  assert.equal(ops.programmeHold(g, p, home), 0, 'a lapsed hold frees the sites');
});

// ---------------------------------------------------------------- 2. the early armoured push
const rush = await import('../server/sim/actionAIRush.js');
const { STYLES, probeIds } = await import('../server/sim/actionAIAdaptive.js');
const styles = await import('../server/sim/actionAIStyles.js');
const { distance } = await import('../server/sim/actionNavigation.js');

function rushSetup(mix) {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  at(g, 600);
  p.comp = { at: 600, foes: { 1: mix }, mix: {}, seen: 0, lead: null, told: {} };
  return { g, civ, p, home };
}
const noop = () => {};

test('early armour: a massed tank column raises the alert; an ordinary combined-arms army does not', () => {
  const a = rushSetup({ tank: 2970, rifle_squad: 400 });
  const notes = [], braced = [];
  rush.rushStep(a.g, a.civ, a.p, [], [a.home], [], (s, t) => braced.push([s.id, t]), (t) => notes.push(t));
  assert.ok(a.p.rush && a.g.time < a.p.rush.until, 'the alert stands');
  assert.equal(a.p.rush.owner, 1);
  assert.match(notes[0], /armour massing/);
  assert.equal(braced.length, 1, 'the approach to the base is braced (works)');
  assert.ok(rush.rushHolds(a.g, a.p, []), 'no new push while the anti-tank answer is short');
  // a normal enemy: about a third armour
  const b = rushSetup({ tank: 900, mech_infantry: 300, rifle_squad: 1400, field_gun: 600, anti_armor: 500 });
  rush.rushStep(b.g, b.civ, b.p, [], [b.home], [], noop, noop);
  assert.equal(b.p.rush, undefined, 'no alert against a combined-arms army');
  // too early or too late in the match
  const c = rushSetup({ tank: 2970 });
  at(c.g, 1500);
  rush.rushStep(c.g, c.civ, c.p, [], [c.home], [], noop, noop);
  assert.equal(c.p.rush, undefined, 'outside the early window');
});

test('early armour: anti-tank first until the answer is met, then the push is no longer held', () => {
  const { g, civ, p, home } = rushSetup({ tank: 1980, rifle_squad: 200 });
  rush.rushStep(g, civ, p, [], [home], [], noop, noop);
  const can = (t) => t === 'anti_armor' || t === 'field_gun';
  assert.deepEqual(rush.rushAnswer(g, p, [], can), ['anti_armor', 'field_gun']);
  assert.deepEqual(rush.rushAnswer(g, p, [], (t) => t === 'anti_armor'), ['anti_armor'], 'only what it can train');
  const at10 = Array.from({ length: 10 }, (_, i) => ({ id: 900 + i, type: 'anti_armor' }));
  assert.ok(rush.antiTankValue(at10) >= p.rush.peak * rush.RUSH.need);
  assert.deepEqual(rush.rushAnswer(g, p, at10, can), [], 'answer met');
  assert.equal(rush.rushHolds(g, p, at10), false, 'pushes are free again');
  assert.equal(rush.rushGuns(g, p), true, 'the Heavy Weapons Works comes forward while the alert stands');
  at(g, 600 + rush.RUSH.hold + 1);
  assert.equal(rush.rushHolds(g, p, []), false, 'the alert lapses');
});

test('early armour: the army falls back in front of the threatened base, and counter-attacks once the column is spent', () => {
  const { g, civ, p, home } = rushSetup({ tank: 2970, rifle_squad: 300 });
  const foe = g.civs[1];
  const toward = g.lerpPoint(home, g.sites[1], 14 / distance(home, g.sites[1]));
  const tanks = army(g, foe, toward, ['tank', 'tank', 'tank', 'tank'], .6);
  const close = g.lerpPoint(home, g.sites[1], 9 / distance(home, g.sites[1]));
  for (const u of tanks) { u.x = close.x; u.z = close.z; }
  const notes = [];
  rush.rushStep(g, civ, p, [], [home], tanks, noop, (t) => notes.push(t));
  const line = rush.rushStage(g, p, []);
  assert.ok(line, 'a fall-back line while the column is near');
  assert.ok(distance(line, home) <= rush.RUSH.stage + .01 && distance(line, home) > 2, `the line stands just out from the base (${distance(line, home).toFixed(2)})`);
  assert.ok(p.rush.fought && p.rush.ids.length === 4, 'the armour near the base is tracked');
  for (const u of tanks.slice(0, 3)) g.units.delete(u.id);
  rush.rushStep(g, civ, p, [], [home], [tanks[3]], noop, (t) => notes.push(t));
  assert.ok(p.rush.repelled, 'repelled once most of it is dead');
  assert.ok(p.rushCounterUntil > g.time && p.repelledAt === g.time, 'the counter-attack window opens');
  assert.match(notes.at(-1), /counter-attacking/);
});

test('early armour: the scout watches the nearest enemy base every couple of minutes in the early game', () => {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  const buggy = g.spawn(civ, 'scout_buggy', home, 1);
  at(g, 200);
  assert.equal(rush.rushWatch(g, civ, p, buggy, home), null, 'not before the window');
  at(g, 400);
  const point = rush.rushWatch(g, civ, p, buggy, home);
  assert.ok(point, 'a watch is due');
  assert.ok(Math.abs(distance(point, g.sites[1]) - rush.WATCH.off) < .6, 'short of the enemy capital, not into it');
  assert.equal(rush.rushWatch(g, civ, p, buggy, home), null, 'then not again at once');
  at(g, 400 + rush.RUSH.watchEvery);
  assert.ok(rush.rushWatch(g, civ, p, buggy, home), 'and again after the interval');
  const squad = g.spawn(civ, 'rifle_squad', home, 1);
  at(g, 900);
  assert.equal(rush.rushWatch(g, civ, p, squad, home), null, 'only a scout buggy watches');
});

// ---------------------------------------------------------------- 3. recognisable styles
test('styles: each style leans its own way (raids, works, counter-attacks)', () => {
  assert.equal(STYLES.raider.raid, 1);
  assert.ok(STYLES.turtler.fort > STYLES.combined.fort && STYLES.combined.fort > STYLES.raider.fort, 'turtlers build the most works, raiders the fewest');
  assert.ok(STYLES.turtler.worksStart < 0, 'a turtler digs in sooner');
  assert.equal(STYLES.turtler.counter, true);
  assert.equal(STYLES.combined.counter, false);
  for (const k of Object.keys(STYLES)) assert.ok(styles.STYLE_TELL[k], `a first-contact line for ${k}`);
});

function partySetup(style) {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan, home = g.sites[0];
  at(g, 700);
  p.adapt = { style, beat: 'build', level: 1, pushes: 0 };
  p.state = 'Preparing';
  const own = army(g, civ, home, ['technical', 'technical', 'armored_car', 'rifle_squad', 'rifle_squad', 'rifle_squad', 'rifle_squad', 'rifle_squad', 'anti_armor', 'anti_armor', 'mortar_team', 'rifle_squad', 'rifle_squad', 'mortar_team'], 1.4);
  return { g, civ, p, home, own };
}

test('styles: a raider sends a raid party between pushes; the others do not', () => {
  const r = partySetup('raider');
  const moves = [];
  const out = styles.raidParty(r.g, r.civ, r.p, r.own, [], r.home, new Set(), () => {}, (game, units, point) => moves.push(units.length));
  assert.ok(out && r.p.party, 'a party is out');
  assert.ok(r.p.party.ids.length >= 3 && r.p.party.ids.length <= 6, `party size ${r.p.party.ids.length}`);
  const types = r.p.party.ids.map((id) => r.g.units.get(id).type);
  assert.ok(types.filter((t) => t === 'technical' || t === 'armored_car').length >= 2, 'fast units lead it');
  assert.ok(types.includes('rifle_squad'), 'with a squad to take an outpost');
  assert.equal(r.p.adapt.raids, 1);
  for (const id of r.p.party.ids) assert.ok(probeIds(r.p).includes(id), 'party units are kept out of other drafts');
  assert.doesNotThrow(() => JSON.parse(JSON.stringify(r.p.party)), 'plain data');
  // the party comes home when its time is up, and the next waits for the interval
  at(r.g, 700 + styles.STYLE_PLAY.raider.span + 1);
  styles.raidParty(r.g, r.civ, r.p, r.own, [], r.home, new Set(), () => {}, (game, units) => moves.push(-units.length));
  assert.equal(r.p.party, null);
  assert.ok(moves.at(-1) < 0, 'ordered home');
  assert.equal(styles.raidParty(r.g, r.civ, r.p, r.own, [], r.home, new Set(), () => {}, () => {}), false, 'not straight out again');
  // no raid party while its own assault is under way, nor for the other styles
  const push = partySetup('raider'); push.p.adapt.beat = 'push'; push.p.state = 'Attacking';
  assert.equal(styles.raidParty(push.g, push.civ, push.p, push.own, [], push.home, new Set(), () => {}, () => {}), false);
  for (const style of ['combined', 'turtler']) {
    const o = partySetup(style);
    assert.equal(styles.raidParty(o.g, o.civ, o.p, o.own, [], o.home, new Set(), () => {}, () => {}), false, style);
  }
});

test('styles: the player is told on first contact which way an AI commander leans, once', () => {
  const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
  const civ = g.civs[0], p = civ.aiPlan;
  p.adapt = { style: 'raider' };
  g.outbox.length = 0;
  const seen = [{ owner: 1, type: 'rifle_squad' }];
  styles.styleNotice(g, civ, p, []);
  assert.equal(g.outbox.length, 0, 'nothing before contact');
  styles.styleNotice(g, civ, p, seen);
  const notes = g.outbox.filter(([to, m]) => to === 1 && m.t === 'note');
  assert.equal(notes.length, 1);
  assert.match(notes[0][1].text, /favours raids/);
  assert.ok(notes[0][1].text.length <= 120, 'short');
  styles.styleNotice(g, civ, p, seen);
  assert.equal(g.outbox.filter(([to, m]) => to === 1 && m.t === 'note').length, 1, 'only once');
});

// ---------------------------------------------------------------- 4. map pacing
const { MAP_CATALOG } = await import('../server/sim/mapCatalog.js');
const pace = await import('../server/sim/mapPace.js');
const adaptive = await import('../server/sim/actionAIAdaptive.js');
const waves = await import('../server/sim/actionAIWaves.js');

test('map pacing: the maps that dragged carry a pace; the rest play as before', () => {
  const paced = MAP_CATALOG.filter((m) => m.pace).map((m) => m.id).sort();
  assert.deepEqual(paced, ['fortress_pass', 'saltmarsh_estuary', 'stepping_stones']);
  for (const m of MAP_CATALOG.filter((x) => x.pace)) {
    assert.ok(m.pace.late > 1 && m.pace.late <= 1.6, `${m.id}: late ${m.pace.late}`);
    assert.ok(m.pace.siege >= 1 && m.pace.siege <= 1.4, `${m.id}: siege ${m.pace.siege}`);
    assert.ok(m.pace.why, `${m.id}: the reason is noted`);
  }
  const plain = { time: 1200, world: { mapDef: { id: 'twin_rivers' } } };
  assert.equal(pace.lateClock(plain), 1200);
  assert.equal(pace.paceSiege(plain), 1);
  const fast = { time: 1200, world: { mapDef: { pace: { late: 1.4, siege: 1.25 } } } };
  assert.equal(pace.lateClock(fast), 1680);
  assert.equal(pace.paceSiege(fast), 1.25);
  // the late waves ramp from minute 20 of the late clock: on the paced map they start at about minute 14
  assert.equal(waves.tempo({ time: 1200, world: plain.world }), 0);
  assert.ok(waves.tempo(fast) > .4, 'the late-game ramp comes sooner');
});

test('map pacing: structures on a paced map take the map\'s siege factor while an AI plays', () => {
  const g = create([{ human: false, difficulty: 'normal' }, { human: false, difficulty: 'normal' }]);
  at(g, 300);
  adaptive.updateStanding(g);
  const plain = g.civs[0].siegeShield;
  g.world.mapDef = { ...(g.world.mapDef || {}), pace: { late: 1, siege: 1.2 } };
  at(g, 320);
  adaptive.updateStanding(g);
  assert.ok(Math.abs(g.civs[0].siegeShield - plain * 1.2) < .01, `${g.civs[0].siegeShield} vs ${plain} x 1.2`);
});

// pacing (2026-12-22): the churn rule is the default on every map now (pacing.CHURN_EVERYWHERE); a map opts out with churn: false
test('map pacing: a site that keeps changing hands does not reset the stalemate clock (unless the map opts out)', () => {
  for (const churn of [true, undefined, false]) {
    const g = create([{ human: false, difficulty: 'normal' }, { human: true }]);
    const civ = g.civs[0], p = civ.aiPlan;
    g.world.mapDef = { ...(g.world.mapDef || {}), pace: churn === undefined ? undefined : { churn } };
    const site = g.sites.find((s) => s.slots && s.owner < 0);
    const bases = g.sites.filter((s) => s.owner === civ.id && s.slots);
    let t = 1000;
    const step = () => { at(g, t); ops.strategicProgram(g, civ, p, [], [], bases); t += 16; };
    step();
    for (let i = 0; i < 4; i++) { site.owner = i % 2; step(); }
    const settled = p.nuke.frontAt;
    site.owner = 0; step(); site.owner = 1; step();
    if (churn !== false) assert.equal(p.nuke.frontAt, settled, `flips of a churned site leave the clock alone (pace churn ${churn})`);
    else assert.ok(p.nuke.frontAt > settled, 'a map that opts out: every flip still resets it');
  }
});
