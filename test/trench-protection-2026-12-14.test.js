// Trench protection (fieldcraft, 2026-12-14; user: "give trenches better protection", trench cover was weak against
// artillery). A squad holding a finished trench takes far less from small arms and machine guns from the front, much
// less from arcing blasts unless a shell drops straight into its bay, somewhat less from tank HE; grenades and flame
// stay the counters. Balance runs: tools/trench-sim.mjs (docs/balance/LOG.md).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { coverAt, TRENCH } = await import('../server/sim/actionCombat.js');
const { trenchLine } = await import('../server/sim/actionBases.js');
const { tileAt, trenchPosition } = await import('../server/sim/actionNavigation.js');

// a rifle squad of side 1 in a finished trench whose front faces -x (towards side 0), and a spot on open ground
function setup() {
  const g = new ActionGame({ id: 'g-trench-cover', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  g.units.clear(); g.projectiles.clear();
  for (const c of g.civs) c.visible.fill(1);
  for (let t = 0; t < g.world.owner.length; t++) g.world.owner[t] = -1;
  const s = g.sites[0];
  let at = null;
  for (let k = 0; k < 30 && !at; k++) {
    const x = s.x + 4 + k * .5, z = s.z;
    if (g.nav.canStand(x, z - 1.2, { move: 'infantry', radius: .2 }) && g.nav.canStand(x, z + 1.2, { move: 'infantry', radius: .2 })) at = { x, z };
  }
  // drawn towards +z: the front is the stroke normal (-dz, dx) = (-1, 0) after normalising, i.e. towards -x
  const r = trenchLine(g, g.civs[1], [{ x: at.x, z: at.z - 1.2 }, { x: at.x, z: at.z + 1.2 }], false, false, { anywhere: true });
  assert.ok(!r.error, r.error);
  for (const f of g.fieldworks.values()) { f.progress = 1; f.state = 'built'; }
  const u = g.spawn(g.civs[1], 'rifle_squad', at, .05);
  const p = trenchPosition(g, at, 1, 1.2);
  u.x = p.x; u.z = p.z; u.tile = tileAt(u.x, u.z);
  return { g, u, front: { x: u.x - 3, z: u.z, owner: 0, tile: u.tile }, rear: { x: u.x + 3, z: u.z, owner: 0, tile: u.tile } };
}

test('trench cover by what hits the squad: small arms strongest from the front, blasts well covered, the counters not', () => {
  const { g, u, front, rear } = setup();
  assert.ok(trenchPosition(g, u, 1, .13), 'the squad holds the trench');
  assert.equal(coverAt(g, u, front, false, 'rifle'), TRENCH.small[0]);
  assert.equal(coverAt(g, u, front, false, 'mg'), TRENCH.small[0]);
  assert.equal(coverAt(g, u, rear, false, 'rifle'), TRENCH.small[1]);
  assert.equal(coverAt(g, u, front, false, 'cannon'), TRENCH.heavy[0]);
  assert.equal(coverAt(g, u, front, true, 'howitzer'), TRENCH.blast);
  // the trench adds nothing against grenades beyond the ground's own cover (here a little), as before
  assert.ok(coverAt(g, u, { ...front, kit: 'grenade' }, true, 'mortar') < .25);
  assert.equal(coverAt(g, u, front, true, 'warhead'), TRENCH.strategic);
  // was .43 / .21: clearly better now, and never close to immunity
  assert.ok(TRENCH.small[0] > .6 && TRENCH.blast > .6 && TRENCH.small[0] < .8 && TRENCH.blast < .8);
  assert.ok(TRENCH.flame < TRENCH.grenade && TRENCH.grenade < .2 && TRENCH.hit < .2, 'flame, grenades and direct hits stay the counters');
  assert.ok(TRENCH.heavy[0] < TRENCH.small[0] && TRENCH.heavy[0] > .3, 'tank HE is reduced, but less than rifle fire');
  // behaviour queries (no weapon) read the small-arms band
  assert.equal(coverAt(g, u, front, false), TRENCH.small[0]);
});

test('a squad in a trench is not immune: rifle fire from the front still hurts it', async () => {
  const { g, u, front } = setup();
  const { damageActionTarget } = await import('../server/sim/actionCombat.js');
  const before = u.hp;
  damageActionTarget(g, u, { ...front, id: 0 }, 30, 'rifle');
  assert.ok(u.hp < before);
});
