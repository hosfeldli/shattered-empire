// fb/nooutpost (2026-12-24, user: "remove the outpost from the game and replace its spot with field repair"). The Outpost
// (`fort`) left the game: nobody can build it, the AI no longer founds them, an older save's are dropped and refunded
// (cost and the tiers raised) while Military Installation ruins (ruin art 'fort') stay. Field Repair (`repair_point`)
// takes its build-wheel segment and mends friendly units and structures nearby.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, REMOVED_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const ai = await import('../server/sim/actionAIUpgrades.js');

const create = (seed = 41) => new ActionGame({ id: 'noop-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const rich = (g, age = 2) => { for (const c of g.civs) { c.res = { materials: 1e5, energy: 1e5 }; c.age = age; } };

test('nooutpost: the Outpost cannot be built or used; Field Repair is in the build wheel', () => {
  assert.equal(ACTION_BUILDINGS.fort, undefined);
  assert.equal(ai.aiOutpost, undefined, 'the AI has no outpost founding');
  const fr = ACTION_BUILDINGS.repair_point;
  assert.equal(fr.name, 'Field Repair');
  assert.ok(fr.field && fr.repair > 0 && fr.neutral);
  const g = create(); rich(g);
  const home = g.sites[0];
  let fort = null, repair = null;
  for (let r = 3; r <= 5 && !repair; r += .5) for (let k = 0; k < 12 && !repair; k++) {
    const p = { x: home.x + Math.sin(k * Math.PI / 6) * r, z: home.z + Math.cos(k * Math.PI / 6) * r };
    fort ??= g.command(0, { c: 'fieldBuild', type: 'fort', point: p }).building ?? null;
    const res = g.command(0, { c: 'fieldBuild', type: 'repair_point', point: p });
    if (!res.error) repair = g.buildings.get(res.building);
  }
  assert.equal(fort, null, 'no outpost can be ordered');
  assert.ok(repair, 'a Field Repair can be placed');
  assert.equal(g.command(0, { c: 'outpostBuild', id: repair.id, type: 'depot' }).code, 'removed');
  // the definitions the client reads have no outpost ruleset
  assert.equal(g.defs.BUILDINGS.fort, undefined);
  assert.equal(g.defs.RULESET.outpost, undefined);
  assert.equal(g.defs.BUILDINGS.repair_point.name, 'Field Repair');
});

test('nooutpost: a finished Field Repair mends a damaged friendly unit beside it', () => {
  const g = create(); rich(g);
  const home = g.sites[0], civ = g.civs[0];
  let repair = null;
  for (let r = 3; r <= 5 && !repair; r += .5) for (let k = 0; k < 12 && !repair; k++) {
    const res = g.command(0, { c: 'fieldBuild', type: 'repair_point', point: { x: home.x + Math.sin(k * Math.PI / 6) * r, z: home.z + Math.cos(k * Math.PI / 6) * r } });
    if (!res.error) repair = g.buildings.get(res.building);
  }
  Object.assign(repair, { done: true, progress: 1, hp: repair.maxHp, state: 'operational' });
  const u = g.spawn(civ, 'tank', repair, repair.radius + .5);
  u.hp = u.maxHp * .5; const before = u.hp;
  for (let i = 0; i < 50; i++) g.tick();
  assert.ok(u.hp > before, 'mended');
});

test('nooutpost: an older save with an outpost: dropped, cost and tiers refunded, Military Installation ruins kept', () => {
  const g = create(); rich(g, 1);
  const civ = g.civs[0];
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  const proto = data.buildings.find((b) => b.owner === 0);
  data.buildings.push({ ...proto, id: 99998, type: 'fort', level: 2, site: -1, perimeterSlot: undefined, project: null });
  const ruinTile = [...g.ruins.keys()][0];
  if (ruinTile != null) data.ruins = data.ruins.map(([t, r]) => t === ruinTile ? [t, { ...r, type: 'fort' }] : [t, r]);
  const before = { ...civ.res };
  const r = restoreGame(JSON.parse(JSON.stringify(data))), rc = r.civs[0];
  assert.ok(![...r.buildings.values()].some((b) => b.type === 'fort'));
  const gone = REMOVED_BUILDINGS.fort;
  assert.equal(rc.res.materials, before.materials + gone.cost.materials + gone.levels[0].materials);
  assert.equal(rc.res.energy, before.energy + gone.cost.energy + gone.levels[0].energy);
  if (ruinTile != null) assert.equal(r.ruins.get(ruinTile)?.type, 'fort', 'a fort ruin (Military Installation art) is kept');
});
