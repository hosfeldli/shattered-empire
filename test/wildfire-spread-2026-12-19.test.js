// Wildfire pace and firebreaks (visfix lane, 2026-12-19; server/sim/wildfire.js). A forest fire used to cross a whole
// forest in about 40 s (a hex every ~4 s); it now creeps over minutes, runs with the wind, stalls against it, and stops
// at roads, rivers and open ground.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { T, W } = await import('../server/sim/constants.js');
const { disk } = await import('../server/sim/hex.js');
const { TILE_X, TILE_Z } = await import('../server/sim/actionNavigation.js');
const { wildfireStep, igniteTile } = await import('../server/sim/wildfire.js');

function forest(windS, paint) {
  const g = new ActionGame({ id: 'wf', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const w = g.world, c = (W / 2 | 0) * W + (W / 2 | 0);
  for (const t of disk(c, 22)) { w.terr[t] = T.FOREST; w.moist[t] = .5; if (w.dense) w.dense[t] = 0; w.river[t] = 0; w.road[t] = 0; }
  if (paint) paint(g, c);
  g.weather.windA = 0; g.weather.windS = windS; g.weather.rain.fill(0);
  g.time = g.time || 0;
  assert.ok(igniteTile(g, c), 'the centre catches');
  return { g, c, x: TILE_X[c], z: TILE_Z[c] };
}
function run(g, seconds) { for (let s = 0; s < seconds; s++) { g.time += 1; g.tickN = (g.tickN | 0) + 10; wildfireStep(g, 1); } }
/** The farthest reach of fire (burning or burnt) east (downwind) and west (upwind) of the start, in hexes. */
function reach({ g, x, z }) {
  let east = 0, west = 0;
  for (const t of [...g.wildfire.burn.keys(), ...g.wildfire.burnt.keys()]) {
    if (Math.abs(TILE_Z[t] - z) > 1) continue;
    east = Math.max(east, (TILE_X[t] - x) / Math.sqrt(3)); west = Math.max(west, (x - TILE_X[t]) / Math.sqrt(3));
  }
  return { east: Math.round(east), west: Math.round(west), all: g.wildfire.burn.size + g.wildfire.burnt.size };
}

test('a forest fire creeps over minutes and runs with the wind', () => {
  const f = forest(.45);
  run(f.g, 40);
  let r = reach(f);
  assert.ok(r.east <= 2, `after 40 s it has gained at most two hexes downwind (${r.east})`);
  run(f.g, 260);
  r = reach(f);
  assert.ok(r.east >= 8 && r.east <= 18, `after 5 min it has run 8-18 hexes downwind (${r.east})`);
  assert.ok(r.west <= 1, `and stalled upwind (${r.west})`);
});

test('in a calm a fire still spreads every way, slowly', () => {
  const f = forest(.05);
  run(f.g, 300);
  const r = reach(f);
  assert.ok(r.east >= 3 && r.west >= 3, `it creeps both ways (${r.east} / ${r.west})`);
  assert.ok(r.east <= 14, `but slowly (${r.east})`);
});

test('roads and rivers through the woods are firebreaks', () => {
  for (const key of ['road', 'river']) {
    const f = forest(1, (g, c) => { for (const t of disk(c, 22)) if (TILE_X[t] - TILE_X[c] > 5 && TILE_X[t] - TILE_X[c] < 7.5) g.world[key][t] = 1; });
    run(f.g, 600);
    let beyond = 0;
    for (const t of [...f.g.wildfire.burn.keys(), ...f.g.wildfire.burnt.keys()]) if (TILE_X[t] - f.x > 7.5) beyond++;
    assert.equal(beyond, 0, `nothing burns beyond the ${key}`);
    assert.ok(reach(f).east >= 2, `the fire did reach the ${key} (${JSON.stringify(reach(f))})`);
  }
});
