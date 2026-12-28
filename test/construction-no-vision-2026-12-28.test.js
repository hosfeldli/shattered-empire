// fb/defpass2 (user rule, 2026-12-28): a construction site grants no vision until the building is finished. The site
// is still its owner's (and allies') own structure, so they see it; it lifts no fog round it until it is done.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { centerOf } = await import('../server/sim/actionNavigation.js');
const { disk } = await import('../server/sim/hex.js');
const { isWater } = await import('../server/sim/constants.js');

test('an unfinished building reveals no fog; the same building finished does', () => {
  const g = new ActionGame({ id: 'cnv-1228', seed: 53, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const civ = g.civs[0];
  g.refreshVisibility();
  // dry ground far out in civ 0's fog: nothing it has sees within seven hexes of it
  let far = -1;
  for (let t = 0; t < g.world.terr.length && far < 0; t++) {
    if (isWater(g.world.terr[t]) || civ.visible[t]) continue;
    if (disk(t, 7).every((n) => !civ.visible[n])) far = t;
  }
  assert.ok(far >= 0, 'a fogged spot on the map');
  const b = [...g.buildings.values()].find((v) => v.owner === 0 && v.done && v.type !== 'hq');
  assert.ok(b, 'a finished building of civ 0');
  const p = centerOf(far);
  b.x = p.x; b.z = p.z; b.tile = far;
  b.done = false; b.progress = .4; b.state = 'construction';
  g.refreshVisibility();
  assert.equal(civ.visible[far], 0, 'the construction site lifts no fog, not even its own hex');
  assert.ok(disk(far, 3).every((n) => !civ.visible[n]), 'nor round it');
  assert.ok(g.sees(civ, b), 'its owner still sees the site itself');
  b.done = true; b.progress = 1; b.state = 'operational';
  g.refreshVisibility();
  assert.equal(civ.visible[far], 1, 'finished: it sees its hex');
  assert.ok(disk(far, 2).filter((n) => civ.visible[n]).length > 6, 'and round it');
  // and back under construction (say, rebuilt): its stamp is taken off again
  b.done = false; b.progress = .1;
  g.refreshVisibility();
  assert.equal(civ.visible[far], 0, 'the stamp is taken off when it is no longer finished');
});
