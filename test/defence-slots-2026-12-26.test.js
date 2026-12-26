// Defence slots and the flamethrower turret (fb/turrets 2026-12-26; user: "Remove the sandbag defenses. Have a better way
// to upgrade defenses like turrets where there's clear blue outlines with a defense symbol on the ground of where to
// build ... The anti-infantry upgrades should give it a flamethrower"). Replaces the 2026-12-23 sandbag-turret tests.
//  - every base has six fixed defence slots outside its wall ring (defenceSlots.js): deterministic, off the roads, apart;
//  - command perimeterTurret { site, slot } is validated on the server (owner, slot, tier, taken, room, hostiles, funds);
//  - the Sandbag Barricade has left the game: an older save's barricades are refunded and dropped;
//  - the flamethrower path burns infantry (flames.setAlight / burnStep), saved with the match, deterministic.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, PERIMETER_POST, PERIMETER_PATHS, CITY_DEFENSES, REMOVED_BUILDINGS, actionDefinitions } = await import('../server/sim/actionDefinitions.js');
const { productionStep, slotTurretBlock, baseSlots, gateTurretsMissing, onRoad } = await import('../server/sim/actionBases.js');
const { DEFENCE_SLOTS, GATE_SLOTS, slotTier, slotWire } = await import('../server/sim/defenceSlots.js');
const { setAlight, burnStep } = await import('../server/sim/flames.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { wallRadius } = await import('../server/sim/cityWalls.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');

const create = (seed = 41) => new ActionGame({ id: 'dslot-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const rich = (g, age = 2) => { for (const c of g.civs) { c.res = { materials: 1e5, energy: 1e5 }; c.age = age; } };
const perimeter = (g, site) => [...g.buildings.values()].filter((b) => b.site === site.id && b.owner === site.owner && b.perimeterSlot)
  .sort((a, b) => a.perimeterSlot - b.perimeterSlot);
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; each?.(i); } };
const fortified = (seed) => {
  const g = create(seed); rich(g);
  const site = g.sites[0];
  assert.ok(!g.command(0, { c: 'baseDefenses', site: site.id }).error);
  productionStep(g, 30);
  return { g, site };
};
const listed = (w) => { const out = []; for (let i = 0; i < (w?.length || 0); i += 5) out.push(w[i]); return out; };
const occupied = (g, s) => perimeter(g, s).reduce((m, b) => m | (1 << b.perimeterSlot), 0);

test('the City perimeter lays the wall and the two gate turrets only: no sandbags, no barricade in the game', () => {
  const { g, site } = fortified();
  const pieces = perimeter(g, site);
  assert.deepEqual(pieces.map((b) => b.perimeterSlot), GATE_SLOTS);
  assert.ok(pieces.every((b) => b.type === 'city_turret' && b.done));
  assert.equal(gateTurretsMissing(g, site), 0);
  assert.equal(CITY_DEFENSES.pieces, GATE_SLOTS.length);
  assert.ok(!ACTION_BUILDINGS.barricade, 'the Sandbag Barricade has left the game');
  assert.ok(REMOVED_BUILDINGS.barricade);
  assert.ok(![...g.buildings.values()].some((b) => b.type === 'barricade'));
});

test('defence slots: six per base, outside the wall ring, off the roads, apart, and the same every time', () => {
  for (const seed of [3, 7, 19, 41, 58]) {
    const a = create(seed), b = create(seed);
    for (let i = 0; i < a.sites.length; i++) {
      const s = a.sites[i];
      if (!s.hq || s.owner < 0) continue;
      const p = baseSlots(a, s);
      if (!p) continue;
      assert.equal(p.length, DEFENCE_SLOTS);
      assert.deepEqual(p, baseSlots(b, b.sites[i]), `seed ${seed} site ${s.id}: deterministic`);
      const R = wallRadius(s), r = ACTION_BUILDINGS.city_turret.radius;
      const placed = p.filter(Boolean);
      assert.ok(placed.length >= 4, `seed ${seed} site ${s.id}: most slots fit (${placed.length})`);
      for (const q of placed) {
        assert.ok(!onRoad(a, q[0], q[1], r), `seed ${seed} site ${s.id}: a slot never stands on a road`);
        assert.ok(distance({ x: q[0], z: q[1] }, s) > R + .3, 'a slot stands outside the wall ring (clear of the building plots)');
        for (const o of placed) if (o !== q) assert.ok(distance({ x: q[0], z: q[1] }, { x: o[0], z: o[1] }) >= .5, 'slots keep apart');
      }
    }
  }
});

test('perimeterTurret is validated on the server: owner, slot number, tier, taken, hostiles, funds, an old client', () => {
  const { g, site } = fortified();
  const civ = g.civs[0];
  site.tier = 1;
  assert.equal(slotTier(1), PERIMETER_POST.tier);
  let r = g.command(0, { c: 'perimeterTurret', site: site.id, slot: 1 });
  assert.equal(r.code, 'tier'); assert.match(r.error, /Tier II/);
  site.tier = 2;
  assert.match(g.command(1, { c: 'perimeterTurret', site: site.id, slot: 1 }).error, /your bases/);
  for (const slot of [0, 7, 1.5, '2']) assert.equal(g.command(0, { c: 'perimeterTurret', site: site.id, slot }).code, 'slot', `slot ${slot}`);
  assert.equal(g.command(0, { c: 'perimeterTurret', site: site.id, slot: 5 }).code, 'taken');
  // an older client's { id } of a sandbag position gets the reason, never a silent no-op
  assert.match(g.command(0, { c: 'perimeterTurret', id: 1 }).error, /defence slot/);
  // hostile troops on the slot
  const p = baseSlots(g, site)[0];
  const foe = g.spawn(g.civs[1], 'rifle_squad', { x: p[0], z: p[1] }, .05);
  assert.ok(foe);
  assert.equal(slotTurretBlock(g, civ, site, 1)?.code, 'contested');
  foe.hp = 0;
  assert.notEqual(slotTurretBlock(g, civ, site, 1)?.code, 'contested');
  // funds: nothing changes when refused
  civ.res = { materials: 10, energy: 0 };
  const n = g.buildings.size;
  r = g.command(0, { c: 'perimeterTurret', site: site.id, slot: 2 });
  assert.ok(r.error);
  assert.equal(g.buildings.size, n);
  // the ruleset carries the requirement, cost and time (the slot wheel's tooltip)
  assert.deepEqual(actionDefinitions({}).RULESET.perimeterPost, PERIMETER_POST);
});

test('a turret goes up on a slot: paid, on the slot, then chooses a path; the slot leaves the owner\'s wire', () => {
  const { g, site } = fortified();
  site.tier = 2;
  const civ = g.civs[0], slots = baseSlots(g, site);
  const wire0 = slotWire(g, site, occupied(g, site), onRoad);
  assert.ok(listed(wire0).includes(3) && !listed(wire0).includes(5), 'empty slots are on the wire, the gate turrets\' are not');
  for (let i = 0; i < (wire0?.length || 0); i += 5) assert.equal(wire0[i + 4], 0, 'a Tier II base: every empty slot ready');
  const before = { ...civ.res };
  const r = g.command(0, { c: 'perimeterTurret', site: site.id, slot: 3 });
  assert.ok(!r.error, r.error);
  assert.equal(before.materials - civ.res.materials, PERIMETER_POST.cost.materials);
  assert.equal(before.energy - civ.res.energy, PERIMETER_POST.cost.energy);
  const t = g.buildings.get(r.id);
  assert.equal(t.type, 'city_turret'); assert.equal(t.perimeterSlot, 3); assert.equal(t.done, false);
  assert.ok(Math.abs(t.x - slots[2][0]) < 1e-6 && Math.abs(t.z - slots[2][1]) < 1e-6, 'it stands on the slot');
  assert.equal(g.command(0, { c: 'perimeterTurret', site: site.id, slot: 3 }).code, 'taken');
  assert.ok(!listed(slotWire(g, site, occupied(g, site), onRoad)).includes(3));
  productionStep(g, PERIMETER_POST.time + 2);
  assert.ok(t.done);
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t.id, path: 'ai' }).error);
  productionStep(g, 25);
  assert.equal(t.path, 'ai');
  // tier-locked slots read state 1 on a Tier I base
  site.tier = 1;
  const w1 = slotWire(g, site, occupied(g, site), onRoad);
  for (let i = 0; i < (w1?.length || 0); i += 5) assert.equal(w1[i + 4], GATE_SLOTS.includes(w1[i]) ? 0 : 1);
});

test('an older save\'s barricades are refunded and dropped: field ones at their price, perimeter ones at their share', () => {
  const { g, site } = fortified();
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  const proto = data.buildings.find((b) => b.type === 'city_turret');
  const field = { ...proto, id: 90001, type: 'barricade', level: 2 };
  delete field.perimeterSlot; delete field.site;
  const bag = { ...proto, id: 90002, type: 'barricade', perimeterSlot: 2, level: 1 };
  data.buildings.push(field, bag);
  const back = restoreGame(data);
  assert.ok(![...back.buildings.values()].some((b) => b.type === 'barricade'), 'no barricade survives a load');
  const gone = REMOVED_BUILDINGS.barricade, had = g.civs[0].res, civ = back.civs[0];
  const want = (k) => (gone.cost[k] || 0) + (gone.levels[0][k] || 0) + (gone.perimeter[k] || 0);
  assert.equal(civ.res.materials - had.materials, want('materials'), 'refund materials');
  assert.equal(civ.res.energy - had.energy, want('energy'), 'refund energy');
  // the gate turrets and the slots come through unchanged
  assert.equal(perimeter(back, back.siteById.get(site.id)).length, 2);
  assert.deepEqual(back.siteById.get(site.id).defSlots, site.defSlots);
});

test('the flamethrower: a burst and a burn on infantry, damage over time once a second, none on vehicles', () => {
  const { g, site } = fortified();
  const t = perimeter(g, site)[0];
  const foe = g.spawn(g.civs[1], 'rifle_squad', t, 1);
  const car = g.spawn(g.civs[1], 'armored_car', t, 1.3);
  const f = PERIMETER_PATHS.ai.flame[0];
  setAlight(g, foe, t, f.burn.dps, f.burn.s);
  if (car) setAlight(g, car, t, f.burn.dps, f.burn.s);
  assert.equal(g.burns.length, 1, 'infantry burns, vehicles do not');
  const hp0 = foe.hp;
  burnStep(g, 1, damageActionTarget);
  assert.ok(foe.hp < hp0, 'the burn hurts');
  assert.ok(hp0 - foe.hp <= f.burn.dps * 1.5 + 1e-6, `about dps a second (${(hp0 - foe.hp).toFixed(2)})`);
  // a new hit renews the burn with the longer time and the hotter flame, never a second row
  setAlight(g, foe, t, f.burn.dps + 2, f.burn.s + 3);
  assert.equal(g.burns.length, 1);
  assert.equal(g.burns[0][2], f.burn.dps + 2);
  // it burns out
  g.time += f.burn.s + 4;
  burnStep(g, 1, damageActionTarget);
  assert.equal(g.burns.length, 0);
  // levels: reach and heat grow, napalm (burning ground) from level 2
  const L = PERIMETER_PATHS.ai.flame;
  assert.equal(L.length, 3);
  assert.ok(L[1].reach > L[0].reach && L[1].burn.dps > L[0].burn.dps && L[0].scorch === 0 && L[1].scorch > 0);
  assert.ok(L.every((l) => l.reach < PERIMETER_PATHS.ai.range), 'the flame is the short-range weapon; the coaxial MG holds the range');
});

test('a flamethrower turret fires its flame at infantry in reach and sets it alight (live ticks)', () => {
  const { g, site } = fortified();
  const t = perimeter(g, site)[0];
  assert.ok(!g.command(0, { c: 'perimeterUpgrade', id: t.id, path: 'ai' }).error);
  productionStep(g, 25);
  assert.equal(t.path, 'ai');
  const foe = g.spawn(g.civs[1], 'rifle_squad', t, 1.1);
  assert.ok(foe && distance(foe, t) < PERIMETER_PATHS.ai.flame[0].reach);
  foe.mode = 'guard';
  let flames = 0, burning = false, seen = g.eventSeq;
  run(g, 200, () => {
    for (const e of g.events) if (e.i > seen && e.k === 'fire' && e.s === t.id && e.fl === 1) flames++;
    seen = g.eventSeq;
    if (g.burns?.some((r) => r[0] === foe.id)) burning = true;
  });
  assert.ok(flames >= 1, 'the turret fired its flame');
  assert.ok(burning || foe.hp <= 0, 'the infantry caught fire');
});

test('burning infantry and the defence slots survive save and restore; the match stays deterministic', () => {
  const play = () => {
    const { g, site } = fortified(19);
    site.tier = 2;
    g.command(0, { c: 'perimeterTurret', site: site.id, slot: 1 });
    const t = perimeter(g, site).find((b) => b.perimeterSlot === 5);
    g.command(0, { c: 'perimeterUpgrade', id: t.id, path: 'ai' });
    productionStep(g, 25);
    const foe = g.spawn(g.civs[1], 'rifle_squad', t, 1.1);
    setAlight(g, foe, t, 3, 30);
    run(g, 40);
    return { g, site, foe };
  };
  const a = play(), b = play();
  assert.equal(stateHash(a.g), stateHash(b.g), 'the same commands give the same match');
  if (a.foe.hp > 0) assert.ok(a.g.burns?.some((r) => r[0] === a.foe.id), 'still burning');
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(a.g))));
  assert.deepEqual(back.burns || [], a.g.burns || []);
  assert.deepEqual(back.siteById.get(a.site.id).defSlots, a.site.defSlots);
});

test('the AI builds turrets on its slots once its gate turrets have paths, four per base at most, off the roads', async () => {
  const { aiUpgrades } = await import('../server/sim/actionAIUpgrades.js');
  const { g, site } = fortified();
  site.tier = 2;
  const civ = g.civs[0], turrets = () => perimeter(g, site);
  let firstSlot = null;
  for (let i = 0; i < 80; i++) {
    aiUpgrades(g, civ, [site], [], [], {});
    if (firstSlot === null && turrets().length > 2) {
      firstSlot = i;
      assert.ok(turrets().filter((t) => GATE_SLOTS.includes(t.perimeterSlot)).every((t) => t.path), 'the gate turrets chose paths first');
    }
    productionStep(g, 30);
  }
  assert.ok(firstSlot !== null, 'the AI built on a defence slot');
  assert.equal(turrets().length, 4, 'four turrets a base, no more');
  for (const t of turrets()) assert.ok(!onRoad(g, t.x, t.z, ACTION_BUILDINGS.city_turret.radius), 'never on a road');
  assert.ok(turrets().every((t) => t.path), 'the new turrets chose paths too');
});
