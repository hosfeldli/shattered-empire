// mapbiome (2026-12-23): any map's biome and season can be overridden for the match (sketchMaps parseLook / applyLook).
// The override is the look only: every catalog map loads with every biome, its MAP_STYLE follows the choice, and the
// ground, water, sites and roads are identical to the map's own. A save and restore keeps the look.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Worker } from 'node:worker_threads';
import { MAP_CATALOG } from '../server/sim/mapCatalog.js';
import { LOOK_CHOICES, applyLook, parseLook } from '../server/sim/sketchMaps.js';

test('parseLook keeps only real overrides and rejects unknown ids', () => {
  assert.equal(parseLook(null), null);
  assert.equal(parseLook({ biome: 'default', season: 'default' }), null);
  assert.deepEqual(parseLook({ biome: 'boreal', season: 'default' }), { biome: 'boreal' });
  assert.deepEqual(parseLook({ season: 'spring' }), { season: 'spring' });
  assert.throws(() => parseLook({ biome: 'desert' }), /unknown biome/);
  assert.throws(() => parseLook({ season: 'monsoon' }), /unknown season/);
  assert.throws(() => parseLook('boreal'), /expected/);
});

test('applyLook: a biome brings its own season unless the map or the host chose one', () => {
  const own = { season: 'winter', treeHeight: 1, biome: 'boreal' };
  assert.deepEqual(applyLook(own, null), own);
  assert.deepEqual(applyLook(own, { biome: 'temperate' }, { biome: 'boreal' }), { season: 'summer', treeHeight: 1, biome: 'temperate' });
  assert.deepEqual(applyLook({ season: 'summer', treeHeight: 1, biome: 'temperate' }, { biome: 'boreal' }), { season: 'winter', treeHeight: 1, biome: 'boreal' });
  assert.deepEqual(applyLook(own, { biome: 'autumn', season: 'spring' }), { season: 'spring', treeHeight: 1, biome: 'autumn' });
  assert.deepEqual(applyLook({ season: 'autumn', treeHeight: 1.2, biome: 'temperate' }, { biome: 'highland' }, { season: 'autumn' }).season, 'autumn');
  assert.deepEqual(applyLook(own, { season: 'summer' }), { season: 'summer', treeHeight: 1, biome: 'boreal' });
});

// the map size is fixed per process, so each map is built in its own worker (as in action-maps.test.js)
const SIM = new URL('../server/sim/', import.meta.url).href;
const probe = `
const { parentPort, workerData } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = workerData.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(workerData.sim + 'actionGame.js');
const { serializeGame, restoreGame } = await import(workerData.sim + 'persist.js');
const slots = Array.from({ length: workerData.players }, () => ({ human: false, difficulty: 'normal' }));
const sig = (g) => {
  const w = g.world; let h = 0;
  for (let i = 0; i < w.elev.length; i++) h = (h * 31 + Math.round(w.elev[i] * 1e5) + w.terr[i] * 7 + (w.river[i] ? 13 : 0)) | 0;
  return h + ':' + g.sites.map((s) => s.tile + s.name).join(',') + ':' + g.roads.edges.size + ':' + g.scenario;
};
const out = { error: null, own: null, looks: [] };
try {
  const own = new ActionGame({ id: 'own', seed: 7, map: workerData.id, slots });
  out.own = { style: own.defs.MAP_STYLE, sig: sig(own) };
  for (const look of workerData.looks) {
    const g = new ActionGame({ id: 'look', seed: 7, map: workerData.id, slots, look });
    out.looks.push({ look, style: g.defs.MAP_STYLE, sig: sig(g) });
  }
  const g = new ActionGame({ id: 'save', seed: 7, map: workerData.id, slots, look: { biome: 'autumn', season: 'winter' } });
  out.restored = restoreGame(JSON.parse(JSON.stringify(serializeGame(g)))).defs.MAP_STYLE;
} catch (e) { out.error = e.stack || String(e); }
parentPort.postMessage(out);`;
const looks = [...LOOK_CHOICES.biome.map((biome) => ({ biome })), { season: 'spring' }];
const build = (def) => new Promise((resolve, reject) => {
  const w = new Worker(probe, { eval: true, workerData: { sim: SIM, id: def.id, size: def.size, players: def.players, looks } });
  w.once('message', resolve); w.once('error', reject);
});

for (const def of MAP_CATALOG) {
  test(`${def.name}: loads with every biome, the look only`, async () => {
    const r = await build(def);
    assert.equal(r.error, null, r.error);
    if (def.biome) assert.equal(r.own.style.biome, def.biome, 'without an override the map keeps its own biome');
    for (const l of r.looks) {
      assert.equal(l.sig, r.own.sig, `${JSON.stringify(l.look)}: the ground, water, sites and roads are the map's own`);
      if (l.look.biome) {
        assert.equal(l.style.biome, l.look.biome);
        assert.equal(l.style.season, l.look.biome === 'boreal' ? 'winter' : 'summer');
      } else {
        assert.equal(l.style.biome, r.own.style.biome);
        assert.equal(l.style.season, l.look.season);
      }
    }
    assert.deepEqual({ biome: r.restored.biome, season: r.restored.season }, { biome: 'autumn', season: 'winter' }, 'a restored save keeps the look');
  });
}
