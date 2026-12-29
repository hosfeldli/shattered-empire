// fb/infra (2026-12-28): the Infrastructure tool's road qualities and bridge types (server/sim/infrastructure.js), the
// river classes (shallow fords every unit crosses, deep rivers vehicles need a bridge over), and what the navigation,
// the snapshot and the AI make of them. The relief of the default generator is checked by tools/infra-terrain-metrics.mjs
// (before/after numbers) and here by the invariants it must keep.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 96;
globalThis.SE_WRAP = false;
const S = await import('./action-pathing-scenarios.mjs');
const sim = await S.loadSim();
const I = await import('../server/sim/infrastructure.js');
const { actionDefinitions } = await import('../server/sim/actionDefinitions.js');
const { geoBytes } = await import('../server/sim/terrainGeo.js');
const { ACTION_UNITS, NB, centerOf, tileAt } = sim;

const INF = ACTION_UNITS.rifle_squad, CAR = ACTION_UNITS.armored_car, TANK = ACTION_UNITS.tank;

/** A flat painted area with a north-south river (flow given) and banks either side; returns tiles across it. */
function riverPatch(g, flow) {
  const area = S.paintArea(sim, g, 60, 20, 18, 22);
  const col = 11, river = [];
  for (let r = 0; r < 18; r++) river.push(area.at(r, col));
  S.paintRiver(sim, g, river, flow);
  return { area, col, west: area.at(9, col - 6), east: area.at(9, col + 6), row: 9 };
}

/** Lay a straight road across the patch's river on row `row`, the river segments of the given bridge kind id. */
function layCrossing(g, patch, type, bridge) {
  const tiles = [];
  for (let c = patch.col - 6; c <= patch.col + 6; c++) tiles.push(patch.area.at(patch.row, c));
  for (let i = 1; i < tiles.length; i++) {
    const a = tiles[i - 1], b = tiles[i];
    g.roads.put(a, b, type, 100, I.bridgeSegment(g.world, a, b) ? bridge : 0);
  }
  g.nav.invalidate();
  return tiles;
}

test('the qualities and bridge types: prices, speeds and who crosses', () => {
  const q = I.ROAD_QUALITY, b = I.BRIDGE_KINDS;
  assert.ok(q.dirt.cost < q.gravel.cost && q.gravel.cost < q.paved.cost, 'dirt cheapest, paved dearest');
  assert.ok(I.ROAD_LEVEL_COST[q.dirt.level] > I.ROAD_LEVEL_COST[q.paved.level], 'paved is the fastest');
  assert.ok(b.foot.cost < b.trestle.cost && b.trestle.cost < b.girder.cost);
  assert.ok(b.foot.hp < b.trestle.hp && b.trestle.hp < b.girder.hp);
  assert.equal(I.bridgeCarries(1, 'infantry'), true);
  assert.equal(I.bridgeCarries(1, 'wheeled'), false);
  assert.equal(I.bridgeCarries(2, 'wheeled'), true);
  assert.equal(I.bridgeCarries(2, 'tracked'), false);
  assert.equal(I.bridgeCarries(3, 'tracked'), true);
  assert.equal(I.bridgeCarries(0, 'tracked'), true, 'the automatic roads lay girder bridges');
  assert.ok(I.bridgeDamageScale(1) > I.bridgeDamageScale(2) && I.bridgeDamageScale(2) > I.bridgeDamageScale(3));
  assert.equal(I.qualityOf('nonsense').key, 'paved');
  assert.equal(I.bridgeOf(undefined).key, 'girder');
  // the client table
  const RULESET = actionDefinitions({}).RULESET;
  assert.deepEqual(RULESET.infrastructure.qualities.map((e) => e.key), ['dirt', 'gravel', 'paved']);
  assert.deepEqual(RULESET.infrastructure.bridges.map((e) => e.key), ['foot', 'trestle', 'girder']);
  assert.ok(RULESET.infrastructure.qualities.every((e) => e.name && e.cost > 0 && e.speed >= 1));
});

test('a deep river: only a bridge that carries the class joins the banks', () => {
  const g = S.makeGame(sim, 9);
  const p = riverPatch(g, 130);
  const comps = () => [INF, CAR, TANK].map((d) => g.nav.componentOf(p.west, d) === g.nav.componentOf(p.east, d));
  assert.deepEqual(comps().slice(1), [false, false], 'no bridge: vehicles are cut off');
  assert.equal(comps()[0], true, 'infantry swim a deep river');
  layCrossing(g, p, 2, 1);
  assert.deepEqual(comps(), [true, false, false], 'a footbridge carries infantry only');
  layCrossing(g, p, 2, 2);
  assert.deepEqual(comps(), [true, true, false], 'a trestle carries wheeled vehicles, not tanks');
  layCrossing(g, p, 2, 3);
  assert.deepEqual(comps(), [true, true, true], 'a girder bridge carries every unit');
  assert.ok(g.nav.strategic(p.west, p.east, TANK), 'and a tank route is planned over it');
});

test('a shallow river is a ford: every class crosses, vehicles slowly, and swimming a deep one is slower', () => {
  const g = S.makeGame(sim, 9);
  const p = riverPatch(g, 60);
  for (const d of [INF, CAR, TANK]) assert.equal(g.nav.componentOf(p.west, d), g.nav.componentOf(p.east, d), d.move + ' fords it');
  const t = p.area.at(4, p.col), c = centerOf(t);
  const ford = (d) => g.nav.cost(t, c.x, c.z, d);
  assert.ok(ford(CAR) > ford(INF), 'vehicles ford slower than infantry');
  const shallowInf = ford(INF);
  S.paintRiver(sim, g, Array.from({ length: 18 }, (_, r) => p.area.at(r, p.col)), 130);
  assert.ok(g.nav.cost(t, c.x, c.z, INF) > shallowInf, 'swimming a deep river is slower than fording');
  assert.ok(!Number.isFinite(g.nav.cost(t, c.x, c.z, TANK)) || g.nav.roadOnly(t, TANK), 'tanks may not drive a deep river off a road');
});

test('road qualities set the road speed level', () => {
  const g = S.makeGame(sim, 9);
  const area = S.paintArea(sim, g, 60, 20, 6, 10);
  const a = area.at(2, 2), b = area.at(2, 3);
  for (const [type, level] of [[1, 1], [5, 2], [2, 3]]) {
    g.roads.put(a, b, type, 100, 0);
    assert.equal(I.edgeLevel(g.world, a, b, g.roads.edges.get(a < b ? a * sim.N + b : b * sim.N + a), 'wheeled'), level);
  }
  g.roads.put(a, b, 2, 30, 0);
  assert.equal(I.edgeLevel(g.world, a, b, g.roads.edges.get(a < b ? a * sim.N + b : b * sim.N + a), 'wheeled'), 1, 'a damaged road is slow');
});

test('crossingAt finds a short bank-to-bank crossing across the flow', () => {
  const g = S.makeGame(sim, 9);
  const p = riverPatch(g, 130);
  const click = centerOf(p.area.at(p.row, p.col));
  const span = I.crossingAt(g.world, NB, tileAt, centerOf, click, 5);
  assert.ok(span && span.length >= 3, 'a crossing');
  assert.ok(!g.world.river[span[0]] && !g.world.river[span[span.length - 1]], 'it ends on dry banks');
  assert.ok(span.slice(1, -1).every((t) => g.world.river[t]), 'its middle is river');
  // a click on a bank beside the river also finds it
  const bank = centerOf(p.area.at(p.row, p.col - 1));
  assert.ok(I.crossingAt(g.world, NB, tileAt, centerOf, bank, 5));
});

test('roadBuild: quality and bridge type in the preview, the build and the snapshot bits', () => {
  const g = S.makeGame(sim, 9);
  const civ = g.civs[0];
  civ.res = { materials: 50000, energy: 50000 }; civ.visible.fill(1);
  const p = riverPatch(g, 130);
  for (const t of p.area.tiles) g.world.owner[t] = 0;
  const from = centerOf(p.area.at(p.row, p.col - 4)), to = centerOf(p.area.at(p.row, p.col + 4));
  const prices = {};
  for (const [quality, bridge] of [['dirt', 'foot'], ['paved', 'girder']]) {
    const r = g.command(0, { c: 'roadBuild', points: [from, to], preview: true, quality, bridge });
    assert.ok(!r.error, r.error);
    const plan = r.reply.road;
    assert.equal(plan.quality, quality);
    assert.equal(plan.bridgeKind, bridge);
    assert.ok(plan.bridges > 0, 'the route spans the river');
    assert.ok(plan.positions.some((e) => e.bridge === I.BRIDGE_KINDS[bridge].id));
    prices[quality] = plan.cost.materials;
  }
  assert.ok(prices.dirt < prices.paved, 'a dirt road with a footbridge is cheaper');
  // a one-click crossing
  const cross = g.command(0, { c: 'roadBuild', points: [centerOf(p.area.at(p.row, p.col))], crossing: true, preview: true, bridge: 'trestle', quality: 'gravel' });
  assert.ok(!cross.error, cross.error);
  assert.ok(cross.reply.road.bridges > 0);
  // laid straight across, bank to bank: every link joins neighbours and no end is moved onto another road
  const links = cross.reply.road.positions;
  assert.ok(links.every((e) => NB.slice(e.a * 6, e.a * 6 + 6).includes(e.b)), 'neighbouring hexes only');
  assert.equal(links.filter((e) => !g.world.river[e.a] && !g.world.river[e.b]).length, 0, 'no dry-land detour');
  // a click away from any river is refused with its reason
  const dry = g.command(0, { c: 'roadBuild', points: [centerOf(p.area.at(2, 2))], crossing: true, preview: true });
  assert.equal(dry.code, 'crossing');
  // rcpolish: a zero-length road (both clicks on one spot) asks for a second point, never 'already has a road'
  for (const preview of [true, false]) {
    const once = g.command(0, { c: 'roadBuild', points: [from, { ...from }], preview });
    assert.equal(once.code, 'single');
    assert.match(once.error, /second point/);
  }
  // build a trestle crossing and finish it
  const built = g.command(0, { c: 'roadBuild', points: [from, to], quality: 'gravel', bridge: 'trestle' });
  assert.ok(!built.error, built.error);
  // player roads advance while engineers work them: finish this one outright
  for (const pr of g.roadProjects) pr.left = 0;
  for (let i = 0; i < 10 && g.roadProjects.length; i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(g.roadProjects.length, 0, 'the project finished');
  g.nav.invalidate();
  const spanEdges = [...g.roads.edges.values()].filter((e) => I.bridgeSegment(g.world, e.a, e.b));
  assert.ok(spanEdges.length > 0 && spanEdges.every((e) => e.bridge === 2 && e.type === 5), 'gravel road, trestle spans');
  const riverTile = spanEdges[0].a !== undefined && g.world.river[spanEdges[0].a] ? spanEdges[0].a : spanEdges[0].b;
  assert.equal((g.roads.packTile(riverTile) >> 24) & 3, 2, 'the tile record carries the bridge kind');
  assert.equal(g.nav.componentOf(p.west, CAR), g.nav.componentOf(p.east, CAR), 'wheeled vehicles cross the trestle');
  assert.notEqual(g.nav.componentOf(p.west, TANK), g.nav.componentOf(p.east, TANK), 'tanks do not');
  // the save keeps the bridge kind
  const saved = JSON.parse(JSON.stringify(g.roads.serialize()));
  const copy = new g.roads.constructor(g.world);
  copy.load(saved);
  assert.ok([...copy.edges.values()].some((e) => e.bridge === 2));
});

test('the geo record marks deep rivers (bit 3 of byte 5) and keeps the flow direction', () => {
  const g = S.makeGame(sim, 9);
  const p = riverPatch(g, 130);
  const t = p.area.at(5, p.col), out = new Uint8Array(6);
  geoBytes(g, t, out, 0);
  assert.equal(out[5] & 8, 8);
  assert.equal((out[5] & 7) - 1, g.world.flowDir[t]);
  g.world.flow[t] = 60;
  geoBytes(g, t, out, 0);
  assert.equal(out[5] & 8, 0, 'a shallow river is not deep');
});

test('the AI bridges with the type its cut-off vehicles need', async () => {
  const { aiBridgeKind } = await import('../server/sim/actionAIOps.js');
  assert.equal(aiBridgeKind([{ type: 'armored_car' }, { type: 'rifle_squad' }]), 'trestle');
  assert.equal(aiBridgeKind([{ type: 'armored_car' }, { type: 'tank' }]), 'girder');
  assert.equal(aiBridgeKind(null), 'girder');
});
