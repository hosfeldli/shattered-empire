// fb/ruinperks (2026-12-22, plan Round 4 items 7 and 8):
//  - "Ruins worth fighting over": each of the six city ruin kinds grants one clear perk while held with an operational
//    headquarters (ruinPerks.js), told on the ruin's card, on capture and when its headquarters is up; the AI values the
//    perks in its expansion choice (perkValue).
//  - "Air balance follow-ups": the rifle squad's MANPADS line (helicopters and drones; weak against jets), the fighter
//    jet's x1.6 against helicopters, and the AI's MANPADS choice when it has seen helicopters.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS, RUIN_TYPES } = await import('../server/sim/actionDefinitions.js');
const { addFacility, openSlots } = await import('../server/sim/actionBases.js');
const { productionCapacity, eraLimit } = await import('../server/sim/actionProduction.js');
const { RUIN_PERKS, perkCount, perkValue, transitPace, onEstablished } = await import('../server/sim/ruinPerks.js');
const { lineMods, setMods, upgradeStep } = await import('../server/sim/actionUnitUpgrades.js');
const { aiUpgrades } = await import('../server/sim/actionAIUpgrades.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const { TICK_HZ } = await import('../server/sim/constants.js');

const create = () => new ActionGame({ id: 'ruinperks', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const neutral = (g) => g.sites.find((s) => s.slots && s.owner < 0 && s.start === undefined);
/** Give civ 0 a neutral city of `kind`, with an operational headquarters unless bare. */
function hold(g, kind, bare = false) {
  const s = neutral(g);
  s.kind = kind; s.owner = 0;
  if (!bare) addFacility(g, g.civs[0], s, 'town', s.tile, { instant: true });
  g.tickN++;   // a new tick: perkCount's cache refreshes
  return s;
}
const run = (g, ticks) => { for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; } };

test('six ruin kinds, six distinct perks, each with player-facing text', () => {
  const six = RUIN_TYPES.filter((r) => r.key !== 'farm');
  assert.equal(six.length, 6);
  assert.deepEqual(six.map((r) => r.key).sort(), Object.keys(RUIN_PERKS).sort());
  for (const r of six) {
    assert.ok(r.bonus.length > 20 && r.bonus.length <= 140, `${r.key} card text`);
    assert.ok(r.perk.length > 5, `${r.key} notice text`);
  }
  assert.equal(new Set(six.map((r) => r.bonus.split(':')[0])).size, 6, 'six different perk names');
});

test('a perk needs the ruin held with an operational headquarters', () => {
  const g = create();
  const s = hold(g, 'research', true);
  assert.equal(perkCount(g, 0, 'research'), 0, 'captured but not established');
  addFacility(g, g.civs[0], s, 'town', s.tile, { instant: true });
  g.tickN++;
  assert.equal(perkCount(g, 0, 'research'), 1);
  assert.equal(perkCount(g, 1, 'research'), 0, 'not the other side');
});

test('town: +40 materials a minute', () => {
  const g = create();
  run(g, 6);
  const before = g.civs[0].rates.materials;
  hold(g, 'town');
  run(g, 6);
  const gained = g.civs[0].rates.materials - before;
  // the new headquarters' own income comes too; the tax base is the rest
  const hq = 140 / 60;
  assert.ok(Math.abs(gained - hq - 40 / 60) < .05, `gained ${(gained * 60).toFixed(1)}/min`);
});

test('industrial: its Vehicle Works and Heavy Weapons build 15% faster; military barracks and coastal airfield 12%', () => {
  const g = create(), civ = g.civs[0], s = neutral(g);
  s.owner = 0;
  for (const [kind, type, f] of [['industrial', 'motor_works', .85], ['industrial', 'heavy_weapons', .85], ['military', 'barracks', .88], ['coastal', 'airfield', .88], ['town', 'motor_works', 1]]) {
    s.kind = kind;
    const b = addFacility(g, civ, s, type, openSlots(g, s)[0], { instant: true });
    assert.ok(Math.abs(productionCapacity(g, b) * f - 1) < 1e-9, `${kind} ${type}`);
    g.buildings.delete(b.id);
  }
});

test('coastal: +20 army limit per port, at most two', () => {
  const g = create(), c = g.civs[0], base = eraLimit(g, c);
  const a = hold(g, 'coastal');
  assert.equal(eraLimit(g, c), base + 20);
  const sites = g.sites.filter((s) => s.slots && s.owner < 0 && s.start === undefined).slice(0, 2);
  for (const s of sites) { s.kind = 'coastal'; s.owner = 0; addFacility(g, c, s, 'town', s.tile, { instant: true }); }
  g.tickN++;
  assert.equal(perkCount(g, 0, 'coastal'), 1 + sites.length);
  assert.equal(eraLimit(g, c), base + 40, 'two ports count');
  assert.ok(a);
});

test('research: unit upgrades research 35% faster everywhere while held', () => {
  const g = create(), civ = g.civs[0];
  civ.res = { materials: 1e5, energy: 1e5 };
  const home = g.sites.find((s) => s.owner === 0 && s.hq);
  const b = addFacility(g, civ, home, 'barracks', openSlots(g, home)[0], { instant: true });
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: b.id, unit: 'rifle_squad', line: 1 }).error);
  const plain = b.upg.total;
  b.upg = null;
  hold(g, 'research');
  assert.ok(!g.command(0, { c: 'unitUpgrade', id: b.id, unit: 'rifle_squad', line: 2 }).error);
  assert.ok(Math.abs(b.upg.total - plain * .65) < 1e-9, `${b.upg.total} vs ${plain}`);
});

test('metro: infantry move 20% faster on own territory; vehicles and other ground unchanged', () => {
  const g = create(), civ = g.civs[0], hq = hqOf(g, 0);
  const rifles = g.spawn(civ, 'rifle_squad', hq, 1.2), car = g.spawn(civ, 'armored_car', hq, 1.4);
  assert.equal(g.world.owner[rifles.tile], 0, 'standing on its own territory');
  assert.equal(transitPace(g, rifles, ACTION_UNITS.rifle_squad), 1, 'no metro held');
  hold(g, 'metro');
  assert.equal(transitPace(g, rifles, ACTION_UNITS.rifle_squad), 1.2);
  assert.equal(transitPace(g, car, ACTION_UNITS.armored_car), 1);
  rifles.tile = hqOf(g, 1).tile;
  assert.equal(transitPace(g, rifles, ACTION_UNITS.rifle_squad), 1, 'not on enemy ground');
});

test('military: two free rifle squads when established, once per side; the notice names the perk', () => {
  const g = create(), civ = g.civs[0];
  const s = hold(g, 'military');
  const count = () => [...g.units.values()].filter((u) => u.owner === 0 && u.type === 'rifle_squad').length;
  const notes = [];
  const notify = g.notify.bind(g);
  g.notify = (id, text, extra) => { notes.push(text); return notify(id, text, extra); };
  const n0 = count();
  onEstablished(g, civ, s);
  assert.equal(count(), n0 + 2);
  assert.ok(notes.some((t) => /Military Installation perk active: its barracks train 12% faster\. 2 rifle squads muster/.test(t)), notes.join(' | '));
  onEstablished(g, civ, s);
  assert.equal(count(), n0 + 2, 'the armoury gives its squads once');
});

test('the capture notice names the perk the headquarters will bring', () => {
  const g = create(), civ = g.civs[0];
  const s = neutral(g);
  s.kind = 'coastal';
  const notes = [];
  g.notify = (id, text) => { if (id === 0) notes.push(text); };
  const u = g.spawn(civ, 'rifle_squad', s, .3);
  Object.assign(u, { x: s.x, z: s.z }); u.tile = tileAt(u.x, u.z);
  for (let i = 0; i < 30 * TICK_HZ && s.owner !== 0; i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(s.owner, 0, 'captured');
  assert.ok(notes.some((t) => t.includes('Establish a headquarters for its perk: +20 army limit')), notes.join(' | '));
});

test('the AI values perks in its expansion choice; non-stacking ones less once held', () => {
  const g = create(), civ = g.civs[0];
  for (const k of Object.keys(RUIN_PERKS)) assert.ok(perkValue(g, civ, k) > 0, k);
  assert.equal(perkValue(g, civ, 'farm'), 0);
  const fresh = perkValue(g, civ, 'research');
  hold(g, 'research');
  assert.ok(perkValue(g, civ, 'research') < fresh / 2);
  assert.equal(perkValue(g, civ, 'town'), 2.5, 'towns stack');
});

// ---- air balance follow-ups ----

const MANPADS = ACTION_UNITS.rifle_squad.upgrades.findIndex((l) => l.key === 'manpads');
function airScene(level, types) {
  const g = create(), a = hqOf(g, 0), b = hqOf(g, 1), mid = { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 };
  for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); }
  // placed by hand: the target index is told of the move (targetIndex.moved), as unit motion does
  const place = (o, x, z, extra = {}) => { const ox = o.x, oz = o.z; Object.assign(o, { x, z, ...extra }); o.tile = tileAt(x, z); g.targets.moved(o, ox, oz); };
  const u = g.spawn(g.civs[0], 'rifle_squad', a, 1.2);
  place(u, mid.x, mid.z);
  const lv = [0, 0, 0, 0]; lv[MANPADS] = level;
  setMods(u, lineMods(ACTION_UNITS.rifle_squad, lv));
  const air = types.map((t, i) => { const v = g.spawn(g.civs[1], t, b, 1.2); place(v, mid.x + .8 + i * .6, mid.z, { altitude: 1.2 }); return v; });
  return { g, u, air };
}

test('MANPADS: the rifle squad\'s fourth line; a missile at the helicopter before the jet, jets x0.35', () => {
  assert.ok(MANPADS >= 0, 'the rifle squad has a MANPADS line');
  assert.equal(ACTION_UNITS.rifle_squad.upgrades.length, 4, 'still four lines');
  const tiers = ACTION_UNITS.rifle_squad.upgrades[MANPADS].tiers;
  assert.ok(tiers.every((t, i) => t.sam?.jets === .35 && (!i || t.sam.damage / t.sam.cooldown > tiers[i - 1].sam.damage / tiers[i - 1].sam.cooldown)), 'each level stronger');
  const { g, u, air: [jet, heli] } = airScene(3, ['jet_fighter', 'helicopter']);
  for (let i = 0; i < 6 && !(u.samReady > 0); i++) { g.tickN++; upgradeStep(g, .1); }
  const shot = [...g.projectiles.values()].find((p) => p.shooter === u.id);
  assert.ok(shot, 'a missile is launched');
  assert.equal(shot.target, heli.id, 'at the helicopter, not the nearer jet');
  assert.equal(shot.damage, tiers[2].sam.damage);
  const lone = airScene(3, ['jet_fighter']);
  for (let i = 0; i < 6 && !(lone.u.samReady > 0); i++) { lone.g.tickN++; upgradeStep(lone.g, .1); }
  const j = [...lone.g.projectiles.values()].find((p) => p.shooter === lone.u.id);
  assert.ok(j && Math.abs(j.damage - tiers[2].sam.damage * .35) < 1e-9, 'a jet alone is engaged, weakly');
  assert.ok(jet);
});

test('MANPADS rifle squads bring a helicopter down; without it they cannot', () => {
  const fight = (level) => {
    const g = create(), a = hqOf(g, 0), b = hqOf(g, 1), mid = { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 };
    for (const c of g.civs) { c.visible.fill(1); c.explored.fill(1); }
    const own = [];
    for (let i = 0; i < 8; i++) {
      const u = g.spawn(g.civs[0], 'rifle_squad', a, 1.2);
      Object.assign(u, { x: mid.x - .5 + (i % 4) * .45, z: mid.z - .5 + Math.floor(i / 4) * .45 }); u.tile = tileAt(u.x, u.z);
      const lv = [0, 0, 0, 0]; lv[MANPADS] = level; if (level) setMods(u, lineMods(ACTION_UNITS.rifle_squad, lv));
      own.push(u);
    }
    const h = g.spawn(g.civs[1], 'helicopter', b, 1.2);
    Object.assign(h, { x: mid.x + 4, z: mid.z, altitude: 1.2 }); h.tile = tileAt(h.x, h.z);
    let aimed = 0;
    for (let i = 0; i < 90 * TICK_HZ && h.hp > 0 && g.units.has(h.id); i++) {
      const t = own.find((u) => u.hp > 0 && g.units.has(u.id));
      if (!t) break;
      if (t.id !== aimed) { aimed = t.id; g.command(1, { c: 'airMission', mission: 'attack', units: [h.id], target: t.id }); }
      g.tick(); g.outbox.length = 0;
    }
    return !(h.hp > 0) || !g.units.has(h.id);
  };
  assert.equal(fight(0), false, 'plain rifles cannot touch it');
  assert.equal(fight(3), true, 'MANPADS III shoot it down');
});

test('the fighter jet hits helicopters x1.6 (two missiles down one: airwing test)', () => {
  assert.equal(ACTION_UNITS.jet_fighter.vsHelicopter, 1.6);
  assert.ok(ACTION_UNITS.jet_fighter.desc.includes('helicopters'));
});

test('the AI buys MANPADS for its rifle squads once it has seen helicopters', () => {
  const g = create(), civ = g.civs[1];
  g.time = 900;
  civ.res = { materials: 5000, energy: 5000 };
  const home = g.sites.find((s) => s.owner === 1 && s.hq);
  const hq = hqOf(g, 1);
  hq.upg = { kind: 'gun', key: 'gun', level: 1, left: 999, total: 999, line: 0 };   // the headquarters busy: no engineer lines
  const b = addFacility(g, civ, home, 'barracks', openSlots(g, home)[0], { instant: true });
  const own = Array.from({ length: 4 }, () => { const u = g.spawn(civ, 'rifle_squad', b, 1.2); u.src = b.id; return u; });
  const heli = Array.from({ length: 3 }, () => ({ type: 'helicopter', owner: 0, hp: 150 }));
  for (let i = 0; i < 6 && !b.upg; i++) aiUpgrades(g, civ, [home], own, heli, {});   // (a perimeter turret may come first)
  assert.equal(b.upg?.key, 'rifle_squad');
  assert.equal(b.upg.line, MANPADS, 'the MANPADS line');
  // without helicopters seen it picks something else
  const g2 = create(), c2 = g2.civs[1];
  g2.time = 900; c2.res = { materials: 5000, energy: 5000 };
  const home2 = g2.sites.find((s) => s.owner === 1 && s.hq);
  hqOf(g2, 1).upg = { kind: 'gun', key: 'gun', level: 1, left: 999, total: 999, line: 0 };
  const b2 = addFacility(g2, c2, home2, 'barracks', openSlots(g2, home2)[0], { instant: true });
  const own2 = Array.from({ length: 4 }, () => { const u = g2.spawn(c2, 'rifle_squad', b2, 1.2); u.src = b2.id; return u; });
  const rifles = Array.from({ length: 3 }, () => ({ type: 'rifle_squad', owner: 0, hp: 108 }));
  for (let i = 0; i < 6 && !b2.upg; i++) aiUpgrades(g2, c2, [home2], own2, rifles, {});
  assert.ok(b2.upg, 'it buys a line');
  assert.notEqual(b2.upg.line, MANPADS);
});
