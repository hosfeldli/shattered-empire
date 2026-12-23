// artaudit 2026-12-23 (user: "Remove the barbed wire line"): the Barbed Wire field structure (2026-12-14) and its R22
// line tool are gone. It cannot be built, an older client's wire line is refused, nothing in the AI or the horde rewards
// asks for it, and an older save that holds wire loads with it removed and its price refunded.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_BUILDINGS, REMOVED_BUILDINGS } = await import('../server/sim/actionDefinitions.js');
const { addFacility } = await import('../server/sim/actionBases.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { centerOf } = await import('../server/sim/actionNavigation.js');

const create = () => new ActionGame({ id: 'wire-1223', seed: 43, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const home = (g, civ) => g.sites.find((s) => s.owner === civ.id && s.hq);

test('barbed wire cannot be built, and a wire line is refused', () => {
  assert.equal(ACTION_BUILDINGS.wire, undefined);
  assert.ok(REMOVED_BUILDINGS.wire, 'listed for refunds');
  const g = create(), civ = g.civs[0], site = home(g, civ);
  civ.res = { materials: 1e5, energy: 1e5 };
  assert.ok(!g.defs.BUILDINGS.wire, 'not offered to the client');
  const res = { ...civ.res };
  const a = { x: site.x + 2, z: site.z }, b = { x: site.x + 4, z: site.z };
  const line = g.command(0, { c: 'wireLine', points: [a, b] });
  assert.ok(line.error, 'an older client\'s wire line is refused');
  const one = g.command(0, { c: 'fieldBuild', type: 'wire', x: a.x, z: a.z });
  assert.ok(one.error, 'a single wire post is refused');
  assert.ok(![...g.buildings.values()].some((x) => x.type === 'wire'));
  assert.deepEqual(civ.res, res, 'nothing paid');
});

test('an older save with barbed wire loads with it removed and refunded, deterministically', () => {
  const g = create(), civ = g.civs[0], site = home(g, civ);
  civ.res = { materials: 500, energy: 500 };
  // stand-ins for an older save's wire: two field barricades beside the base, renamed to wire in the saved data
  const spots = [];
  for (const t of site.claims || []) { if (spots.length >= 2) break; if (!g.tileB || g.tileB[t] < 0) spots.push(t); }
  const placed = [];
  for (const t of spots.length ? spots : [site.tile + 3, site.tile + 6]) {
    const p = centerOf(t);
    const w = addFacility(g, civ, null, 'barricade', t, { instant: true, point: { x: p.x, z: p.z, yaw: 0 } });
    if (w?.id) placed.push(w.id);
  }
  assert.ok(placed.length >= 1, 'stand-ins placed');
  const data = JSON.parse(JSON.stringify(serializeGame(g)));
  for (const w of data.buildings) if (placed.includes(w.id)) w.type = 'wire';
  const res = { ...civ.res };

  const copy = restoreGame(JSON.parse(JSON.stringify(data)));
  assert.ok(![...copy.buildings.values()].some((x) => x.type === 'wire'), 'the wire is gone');
  for (const id of placed) assert.ok(!copy.buildings.has(id));
  const cost = REMOVED_BUILDINGS.wire.cost;
  assert.equal(copy.civs[0].res.materials, res.materials + placed.length * cost.materials);
  assert.equal(copy.civs[0].res.energy, res.energy + placed.length * (cost.energy || 0));

  const again = restoreGame(JSON.parse(JSON.stringify(data)));
  assert.equal(stateHash(copy), stateHash(again));
  for (let i = 0; i < 60; i++) { copy.tick(); again.tick(); }
  assert.equal(stateHash(copy), stateHash(again));
});
