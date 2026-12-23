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
