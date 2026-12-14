// 0.8.1 Halo Wars fog of war (fog agent): an action match's first sync carries the whole static map. Never-explored
// ground comes as it was at match start (fogBase.js), explored ground as last seen; after that only what is in sight
// changes, so nothing that happens out of sight leaks. Units and live structures stay vision-limited.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { ActionGame } from '../server/sim/actionGame.js';
import { N } from '../server/sim/constants.js';
import { geoViewer, geoMessage, geoBytes, decodeGeo, GEO_STRIDE } from '../server/sim/terrainGeo.js';

const create = () => new ActionGame({ id: 'fog-base-' + Math.random(), seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });

test('Halo Wars fog: the first geo sync carries every hex, never-seen ones at their match-start shape', () => {
  const g = create();
  for (let i = 0; i < 5; i++) { g.tick(); g.outbox.length = 0; }
  const civ = g.civs[0];
  // change a never-explored hex after the start: the first sync must still show it as it was
  let unknown = -1;
  for (let i = 0; i < N && unknown < 0; i++) if (!civ.explored[i] && !civ.visible[i] && g.world.terr[i] > 1) unknown = i;
  assert.ok(unknown >= 0);
  const start = [...g.fogBase.geo.subarray(unknown * GEO_STRIDE, unknown * GEO_STRIDE + GEO_STRIDE)];
  g.world.elev[unknown] += 0.25; g.world.touch(unknown);
  const v = geoViewer();
  const full = decodeGeo(geoMessage(g, v, civ.visible, civ.explored, true));
  assert.equal(full.size, N, 'every hex in the first sync');
  assert.deepEqual(full.get(unknown), start, 'a never-seen hex keeps its match-start shape');
  const tmp = new Uint8Array(GEO_STRIDE);
  for (let i = 0; i < N; i++) if (civ.explored[i]) { geoBytes(g, i, tmp, 0); assert.deepEqual(full.get(i), [...tmp], 'explored hexes are current'); break; }
  assert.equal(geoMessage(g, v, civ.visible, civ.explored, false), null, 'out of sight: no update leaks');
  civ.visible[unknown] = 1; civ.explored[unknown] = 1;
  const seen = decodeGeo(geoMessage(g, v, civ.visible, civ.explored, false));
  assert.deepEqual([...seen.keys()], [unknown], 'seen: the live shape follows');
});

test('Halo Wars fog: never-seen towns come neutral and intact, enemy units and buildings stay hidden', () => {
  const g = create();
  for (let i = 0; i < 5; i++) { g.tick(); g.outbox.length = 0; }
  const civ = g.civs[0], enemy = g.civs[1];
  civ.connected = true;
  const msg = g.snapshots(0)[0][1];
  assert.equal(msg.sites.length, g.sites.length, 'every site is listed');
  const enemyStart = g.sites[enemy.id];
  assert.ok(!civ.visible[enemyStart.tile], 'the enemy start is out of sight');
  const rec = msg.sites.find((s) => s.id === enemyStart.id);
  assert.equal(rec.memory, true); assert.equal(rec.owner, -1, 'no owner shown for a never-seen site'); assert.equal(rec.hq, 0);
  for (const b of msg.buildings || []) assert.ok(b.o === civ.id || civ.visible[b.t] || b.mem, 'no unseen live enemy building');
  const units = msg.units || [];
  for (const u of units) assert.ok(u[1] === civ.id || civ.visible[u[3]], 'no unseen enemy unit');
  // territory: never-seen tiles carry no owner
  for (const t of msg.tiles || []) if (!civ.explored[t[0]]) assert.equal(t[8], -1);
});

test('Halo Wars fog: vision rules are unchanged (explored only grows from sight)', () => {
  const g = create();
  for (let i = 0; i < 20; i++) { g.tick(); g.outbox.length = 0; }
  const civ = g.civs[0];
  const explored = civ.explored.reduce((s, x) => s + x, 0);
  assert.ok(explored > 50 && explored < N / 2, 'a fogged start: ' + explored);
  for (let i = 0; i < N; i++) if (civ.visible[i]) assert.equal(civ.explored[i], 1);
});
