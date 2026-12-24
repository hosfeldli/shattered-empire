// fb/necks (2026-12-24): vehicles and narrow ground. A one-cell neck (a step whose two shared neighbours are ground the
// class cannot enter) costs a vehicle NECK_COST more in the coarse searches and flow fields; a vehicle pressed against
// ground it cannot stand on slides along it (actionOrders.js SLIDES) instead of jamming.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const S = await import('./action-pathing-scenarios.mjs');
const sim = await S.loadSim();
const run = (g, ticks, until = () => false) => { for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; if (until()) return i + 1; } return ticks; };

test('a step between two impassable hexes is a neck for vehicles, priced in stepCost; infantry and open steps are not', () => {
  const g = S.makeGame(sim), area = S.paintArea(sim, g, 40, 40, 10, 10);
  const t = area.at(5, 5), n = sim.NB[t * 6 + 0], a = sim.NB[t * 6 + 1], b = sim.NB[t * 6 + 5];
  const tank = sim.ACTION_UNITS.tank, rifle = sim.ACTION_UNITS.rifle_squad;
  const open = g.nav.stepCost(t, n, tank), openFoot = g.nav.stepCost(t, n, rifle);
  assert.equal(g.nav.neck(t, n, tank), false);
  S.paintTerrain(sim, g, [a, b], sim.T.MOUNTAIN);
  assert.equal(g.nav.neck(t, n, tank), true);
  assert.equal(g.nav.neck(n, t, tank), true, 'the same edge both ways');
  assert.ok(g.nav.stepCost(t, n, tank) >= open + 2.5, `neck priced (${g.nav.stepCost(t, n, tank)} vs ${open})`);
  assert.equal(g.nav.neck(t, n, rifle), true, 'the geometry is the same for infantry');
  assert.equal(g.nav.stepCost(t, n, rifle), openFoot, 'but infantry pay the open price');
  // one flank open: the way is wide again
  S.paintTerrain(sim, g, [b], sim.T.GRASS);
  assert.equal(g.nav.neck(t, n, tank), false);
});

test('a column of tanks routes round a one-cell neck when a short detour exists', () => {
  const g = S.makeGame(sim), area = S.paintArea(sim, g, 40, 40, 12, 16);
  // a mountain wall down column 8 with a one-cell gap at row 5; open ground from row 7 on
  const wall = [];
  for (let r = 0; r < 7; r++) if (r !== 5) wall.push(area.at(r, 8));
  S.paintTerrain(sim, g, wall, sim.T.MOUNTAIN);
  const tank = sim.ACTION_UNITS.tank, from = area.at(5, 3), to = area.at(5, 13);
  const coarse = g.nav.strategic(from, to, tank, false, true);
  assert.ok(coarse?.length, 'a coarse route');
  assert.ok(!coarse.includes(area.at(5, 8)), 'the coarse route goes round the gap');
  assert.ok(g.nav.strategic(from, to, sim.ACTION_UNITS.rifle_squad, false, true)?.includes(area.at(5, 8)), 'infantry take the gap');
});

test('a tank driving into a cliff at a shallow angle slides along it and arrives', () => {
  const g = S.makeGame(sim), area = S.paintArea(sim, g, 40, 40, 14, 18);
  const wall = [];
  for (let c = 0; c < 18; c++) wall.push(area.at(8, c));
  S.paintTerrain(sim, g, wall, sim.T.MOUNTAIN);
  S.reindex(sim, g);
  // a tank close under the cliff, its hull turned half a radian into it from its way along the foot
  const a = area.point(7, 3), b = sim.centerOf(area.at(8, 3));
  const tank = S.place(sim, g, 0, 'tank', { x: a.x + (b.x - a.x) * .55, z: a.z + (b.z - a.z) * .55 });
  assert.ok(tank);
  const to = area.point(7, 14);
  assert.ok(!g.command(0, { c: 'move', units: [tank.id], point: to }).error);
  const way = Math.atan2(to.x - tank.x, to.z - tank.z), into = Math.atan2(b.x - a.x, b.z - a.z);
  tank.yaw = way + .5 * Math.sign(Math.sin(into - way));
  const ticks = run(g, 900, () => !tank.goal);
  assert.ok((g.navStats?.stuck?.slide || 0) >= 1, 'it slid along the cliff');
  assert.ok(sim.distance(tank, to) < 1.2, `arrived (at ${sim.distance(tank, to).toFixed(2)} after ${ticks} ticks)`);
});
