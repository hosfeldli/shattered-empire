// AI march points on standing ground (fb/aimarch, 2026-12-23). The AI ops probe on the 2-player maps found a fifth of the
// approach-march waypoints, every capture, picket and withdrawal point and a fifth of the factories' rally points on
// ground no tank could stand on (large rocks, settlement centre discs, the headquarters itself). A Final Assault on
// mirefen_gap waited six minutes, 26 off its objective, for a body that could not gather on an unreachable bound.
// Now: group orders snap their point to standing ground (actionOrders.standPoint), the AI's waypoints, rallies and staging
// do so themselves (actionAIOps.groundSpot, pointAlong), and a bound the body does not close on is given up (APPROACH.stall).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Worker } from 'node:worker_threads';

const SIM = new URL('../server/sim/', import.meta.url).href;
const probe = `
const { parentPort, workerData } = await import('node:worker_threads');
const { MAP_CATALOG } = await import(workerData.sim + 'mapCatalog.js');
const def = MAP_CATALOG.find((m) => m.id === 'mirefen_gap');
globalThis.SE_MAP_SIZE = def.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(workerData.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(workerData.sim + 'actionDefinitions.js');
const { tileAt, distance } = await import(workerData.sim + 'actionNavigation.js');
const ops = await import(workerData.sim + 'actionAIOps.js');
const orders = await import(workerData.sim + 'actionOrders.js');
const g = new ActionGame({ id: 'aimarch', seed: 1, map: 'mirefen_gap', slots: [{ human: false, difficulty: 'adaptive' }, { human: false, difficulty: 'adaptive' }] });
g.tick();
const tank = ACTION_UNITS.tank, nav = g.nav, out = { rocks: 0, rockSnapped: 0, rockFar: 0, rockRegion: 0, centres: 0, centreSnapped: 0, along: 0, alongBad: 0 };
// 1. rock centres on passable hexes: groundSpot and standPoint give standing ground for a tank, near the rock, in its land region
for (let i = 0; i < g.rocks.length && out.rocks < 40; i += 6) {
  const p = { x: g.rocks[i + 1], z: g.rocks[i + 2] };
  // (rocks on ground no tank crosses anyway, a mountain hex, are not march points)
  if (nav.canStand(p.x, p.z, tank) || !Number.isFinite(nav.centreCost(tileAt(p.x, p.z), tank))) continue;
  out.rocks++;
  const s = ops.groundSpot(g, p, [tank], 2.5);
  if (s && nav.canStand(s.x, s.z, tank)) out.rockSnapped++;
  if (s && distance(s, p) > 2.6) out.rockFar++;
  const t = tileAt(p.x, p.z), c = nav.componentOf(t, tank);
  if (s && c > 0 && nav.componentOf(tileAt(s.x, s.z), tank) !== c) out.rockRegion++;
}
// 2. settlement centres (outposts block their compound): a group order to one is moved onto standing ground
const unit = [...g.units.values()].find((u) => u.owner === 0 && u.type === 'tank') || g.spawn(g.civs[0], 'tank', g.sites[0], .5);
for (const s of g.sites) {
  if (nav.canStand(s.x, s.z, tank)) continue;
  out.centres++;
  const q = orders.standPoint(g, { x: s.x, z: s.z }, [unit]);
  if (nav.canStand(q.x, q.z, tank) && distance(q, s) <= orders.GOAL_SNAP + .05) out.centreSnapped++;
}
// 3. points along the ground route between the two capitals stand on ground a tank (or infantry) can stand on
const R = ops.routeAlong(g, g.sites[0], g.sites[1]);
if (R) for (let at = 0; at <= R.total; at += 1.5) {
  const p = ops.pointAlong(g, R, at); out.along++;
  if (!nav.canStand(p.x, p.z, tank) && !nav.canStand(p.x, p.z, ACTION_UNITS.rifle_squad)) out.alongBad++;
}
out.stall = ops.APPROACH.stall;
parentPort.postMessage(out);
`;
const run = () => new Promise((resolve, reject) => {
  const w = new Worker(probe, { eval: true, type: 'module', workerData: { sim: SIM } });
  w.once('message', (m) => { resolve(m); w.terminate(); }); w.once('error', reject);
});

test('aimarch: AI march points, rallies and group orders land on ground the group can stand on', async () => {
  const r = await run();
  assert.ok(r.rocks >= 5, `blocking rocks found (${r.rocks})`);
  assert.equal(r.rockSnapped, r.rocks, 'every rock centre snaps to standing ground for a tank');
  assert.equal(r.rockFar, 0, 'within the snap distance');
  assert.equal(r.rockRegion, 0, 'in the same land region');
  assert.ok(r.centres >= 1, `blocked settlement centres found (${r.centres})`);
  assert.equal(r.centreSnapped, r.centres, 'a group order to a settlement centre goes to standing ground beside it');
  assert.ok(r.along > 10, 'route sampled');
  assert.equal(r.alongBad, 0, `route points on standing ground (${r.alongBad} of ${r.along} not)`);
  assert.ok(r.stall > 0 && r.stall <= 90, 'a stalled bound is given up within 90 s');
});
