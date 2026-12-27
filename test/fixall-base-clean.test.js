// fixall (2026-12-27): a base founded or re-founded clears its compound of rubble, craters, scorch and wrecks
// (battlefield.clearBaseGround, called when its headquarters goes up), deterministically, and leaves ground outside alone.
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { addCrater, addRubble, clearBaseGround, RUBBLE_KIND } = await import('../server/sim/battlefield.js');
const { disk } = await import('../server/sim/hex.js');
const { centerOf } = await import('../server/sim/actionNavigation.js');

function scarred() {
  const g = new ActionGame({ id: 'clean', seed: 5, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const site = g.sites.find((s) => s.owner >= 0) || g.sites[0];
  const near = disk(site.tile, 1), far = disk(site.tile, 5).filter((t) => !disk(site.tile, 2).includes(t))[0];
  for (const t of near) { const c = centerOf(t); addCrater(g, t, 1); addRubble(g, t, RUBBLE_KIND.scrap, c.x, c.z, .3, .4); }
  const fc = centerOf(far); addCrater(g, far, 1); addRubble(g, far, RUBBLE_KIND.scrap, fc.x, fc.z, .3, .4);
  return { g, site, near, far };
}

test('clearBaseGround clears the compound and keeps the ground beyond it', () => {
  const { g, site, near, far } = scarred();
  const n = clearBaseGround(g, site.tile, site.x, site.z);
  assert.ok(n > 0, 'tiles changed');
  for (const t of near) { assert.ok(!g.craters.has(t), `crater cleared at ${t}`); assert.ok(!g.rubble.has(t), `rubble cleared at ${t}`); }
  assert.ok(g.craters.has(far) && g.rubble.has(far), 'ground outside the compound is untouched');
});

test('clearBaseGround is deterministic', () => {
  const a = scarred(), b = scarred();
  clearBaseGround(a.g, a.site.tile, a.site.x, a.site.z); clearBaseGround(b.g, b.site.tile, b.site.x, b.site.z);
  assert.deepEqual([...a.g.craters.keys()], [...b.g.craters.keys()]);
  assert.deepEqual([...a.g.rubble.keys()], [...b.g.rubble.keys()]);
  assert.equal(a.g.rubbleCount, b.g.rubbleCount);
});

test('clearPadRuins takes the wrecked facilities off the empty plots of a re-founded base', async () => {
  const { clearPadRuins } = await import('../server/sim/actionBases.js');
  const g = new ActionGame({ id: 'pads', seed: 5, style: 'pangaea', slots: [{ human: true }, { human: false }] });
  const site = g.sites.find((s) => s.parcels && s.owner < 0) || g.sites.find((s) => s.parcels);
  const plots = site.parcels.filter((p) => p.id);
  for (const p of plots) g.addRuin(p.tile, 'barracks', 1, site.name);
  const before = new Set(plots.filter((p) => g.ruins.has(p.tile)).map((p) => p.tile)).size;
  assert.ok(before > 0, 'ruins staged');
  assert.equal(clearPadRuins(g, site), before);
  for (const p of plots) assert.ok(!g.ruins.has(p.tile), `plot ${p.id} cleared`);
  assert.equal(clearPadRuins(g, site), 0, 'nothing left to clear');
});
