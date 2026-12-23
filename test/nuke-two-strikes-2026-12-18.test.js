// R26 (feedback 2026-12-18, user: "make the nuclear missile 50% more expensive and 50% more damaging. Two missiles
// should wipe a base completely"): a tier III base (headquarters, all seven ring facilities, the six perimeter
// positions) survives one strategic warhead (the headquarters stands, badly hurt) and a second leaves nothing.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { MISSILE_PROJECT } = await import('../server/sim/actionDefinitions.js');
const { addFacility, fortifyBase, openSlots } = await import('../server/sim/actionBases.js');
const { launchStrategic } = await import('../server/sim/actionCombat.js');

const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');

function maxTierBase() {
  const g = new ActionGame({ id: 'nuke-two', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const civ = g.civs[0], hq = hqOf(g, 0), site = g.siteById.get(hq.site);
  civ.age = 2; site.tier = 3;
  civ.res = { materials: 20000, energy: 20000 };
  for (const type of ['depot', 'power_plant', 'barracks', 'motor_works', 'heavy_weapons', 'airfield', 'advanced_lab']) {
    const slot = openSlots(g, site)[0];
    if (slot) addFacility(g, civ, site, type, slot, { instant: true });
  }
  const r = fortifyBase(g, civ, site);
  assert.ok(!r.error, r.error);
  for (const b of g.buildings.values()) if (b.owner === 0 && b.perimeterSlot) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
  hq.project = null;
  g.units.clear();
  g.tick(); g.events.length = 0; g.outbox.length = 0;
  return { g, hq, site, silo: hqOf(g, 1) };
}

const baseOf = (g, site) => [...g.buildings.values()].filter((b) => b.owner === 0 && b.site === site.id && b.hp > 0);
function strike(g, silo, point) {
  launchStrategic(g, silo, point);
  for (const p of g.projectiles.values()) if (p.strategic) p.mint = 0;   // not shot down
  for (let i = 0; i < 600 && [...g.projectiles.values()].some((p) => p.strategic); i++) { g.tick(); g.outbox.length = 0; }
}

test('R26: the missile costs 50% more (3870 in all; 1800 / 2070 since the 2026-12-22 pacing pass)', () => {
  assert.equal(MISSILE_PROJECT.cost.materials + MISSILE_PROJECT.cost.energy, 3870);
  assert.equal(MISSILE_PROJECT.cost.materials, 1800);
  assert.equal(MISSILE_PROJECT.cost.energy, 2070);
});

test('R26: one warhead leaves a tier III headquarters standing; two leave nothing of the base', () => {
  const { g, hq, site, silo } = maxTierBase();
  const before = baseOf(g, site);
  assert.ok(before.length >= 1 + 7 + 6 - 1, `a full tier III base (${before.length} structures)`);
  assert.ok(before.some((b) => b.perimeterSlot), 'with its perimeter positions');
  strike(g, silo, { x: hq.x, z: hq.z });
  assert.ok(g.buildings.has(hq.id) && hq.hp > 0, 'the headquarters survives one warhead');
  assert.ok(hq.hp < hq.maxHp * .3, `and is badly hurt (${hq.hp} / ${hq.maxHp})`);
  strike(g, silo, { x: hq.x, z: hq.z });
  const left = baseOf(g, site);
  assert.equal(left.length, 0, `nothing left after the second: ${left.map((b) => `${b.type} ${b.hp}/${b.maxHp}`).join(', ')}`);
});

// R45 (2026-12-18, user: "in everything but the blight game-mode have nuclear missiles do friendly damage as well")
test('R45: a warhead hurts the launcher\'s own forces, except in a Blight match', () => {
  for (const blight of [false, true]) {
    const { g, silo } = maxTierBase();
    if (blight) g.scenario = 'horde';
    const point = { x: silo.x, z: silo.z - 11 };   // open ground north of the launcher's headquarters (water lies west, the map edge east)
    const own = g.spawn(g.civs[1], 'tank', { x: point.x + 1, z: point.z }, .1), hp0 = own.hp;
    g.tick();
    strike(g, silo, point);
    if (blight) assert.equal(own.hp, hp0, 'no friendly damage in Blight');
    else assert.ok(!g.units.has(own.id) || own.hp < hp0, 'the launcher\'s own tank is hit');
    assert.equal(g.defs.MISSILE_FRIENDLY_FIRE, !blight);
  }
});
