// City walls, large rocks and settlement centres (fb/citywalls, 2026-12-23; the user: "Have the walls around the cities be
// tied to building up the city perimeter and actually have it block hostiles from entering and damaging the city with direct
// fire, indirect and air can still damage. Have collisions on large rocks and the center area of the settlements").
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const { productionStep } = await import('../server/sim/actionBases.js');
const { WALLS } = await import('../server/sim/actionDefinitions.js');
const W = await import('../server/sim/cityWalls.js');
const { staticObstacles, CENTRE_BLOCK } = await import('../server/sim/staticObstacles.js');
const { dxBetween, wrapX } = await import('../server/sim/actionNavigation.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = (seed = 41) => new ActionGame({ id: 'walls-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const walled = () => {
  const g = create();
  for (const c of g.civs) { c.res = { materials: 1e5, energy: 1e5 }; c.age = 2; }
  const site = g.sites[0];
  const r = g.command(0, { c: 'baseDefenses', site: site.id });
  assert.ok(!r.error, r.error);
  productionStep(g, 30);
  return { g, site };
};
const pieces = (g, site) => [...g.buildings.values()].filter((b) => b.site === site.id && b.wr !== undefined);
const rd = (site, p) => Math.hypot(dxBetween(site.x, p.x), p.z - site.z);
const onRing = (b, d) => ({ x: wrapX(b.wcx + Math.sin(b.wa) * (b.wr + d)), z: b.wcz + Math.cos(b.wa) * (b.wr + d) });

test('no perimeter, no wall; the perimeter lays a closed ring of wall pieces with gates at the roads', () => {
  const g = create();
  assert.equal(pieces(g, g.sites[0]).length, 0);
  assert.ok(!g.sites[0].wall);
  const { g: h, site } = walled();
  const ring = pieces(h, site);
  assert.ok(ring.length >= 6, 'wall pieces');
  assert.ok(ring.some((b) => b.type === 'city_gate'), 'gates');
  assert.ok(ring.every((b) => b.done && b.level === 1));
  assert.equal(site.wall, 1);
  assert.equal(W.wallBreaches(h, site), 0);
  // the pieces cover the whole ring (touching spans)
  const spans = ring.reduce((s, b) => s + 2 * b.wh, 0);
  assert.ok(spans > Math.PI * 2 - .05, `ring covered (${spans.toFixed(3)} rad)`);
});

test('hostile ground units are turned back at a gate and attack it; friendly units pass', () => {
  const { g, site } = walled();
  const gate = pieces(g, site).find((b) => b.type === 'city_gate');
  const goal = { x: wrapX(site.x + Math.sin(gate.wa) * 1.3), z: site.z + Math.cos(gate.wa) * 1.3 };
  const run = (civ, type) => {
    const u = g.spawn(g.civs[civ], type, onRing(gate, 1.2), .15);
    assert.ok(u);
    assert.ok(!g.command(civ, { c: 'move', units: [u.id], point: goal }).error);
    let minR = Infinity;
    for (let i = 0; i < 300; i++) { g.tick(); if (u.hp > 0) minR = Math.min(minR, rd(site, u)); }
    return { u, minR };
  };
  const friend = run(0, 'rifle_squad');
  assert.ok(friend.minR < gate.wr - .5, `the friendly squad entered (${friend.minR.toFixed(2)})`);
  const foe = run(1, 'tank');
  assert.ok(foe.minR > gate.wr - .1, `the hostile tank stayed outside (${foe.minR.toFixed(2)})`);
  assert.equal(foe.u.attack, gate.id, 'it attacks the gate');
});

test('direct fire across a standing wall is blocked; the owner shoots out; a breach opens the line', () => {
  const { g, site } = walled();
  const wall = pieces(g, site).find((b) => b.type === 'city_wall');
  const outside = { ...onRing(wall, 1), owner: 1 }, inside = { x: wrapX(site.x + Math.sin(wall.wa) * 1.6), z: site.z + Math.cos(wall.wa) * 1.6, owner: 0 };
  assert.equal(W.wallBlocksShot(g, outside, inside), true, 'hostile fire in');
  assert.equal(g.nav.clearShot(outside, inside), false);
  assert.equal(W.wallBlocksShot(g, inside, outside), false, 'the defenders fire out over their wall');
  wall.hp = 0; g.loseBuilding(wall);
  assert.equal(W.wallBlocksShot(g, outside, inside), false, 'through the breach');
  assert.ok(W.wallBreaches(g, site) > 0);
});

test('indirect fire and aircraft are not stopped by walls (hitChance skips the line-of-fire test for them)', async () => {
  const { WEAPONS } = await import('../server/sim/weapons.js');
  const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
  const arcs = Object.keys(ACTION_UNITS).filter((k) => WEAPONS[ACTION_UNITS[k].weapon]?.arc);
  assert.ok(arcs.length > 0, 'artillery, mortars and missiles are arc weapons');
  const src = (await import('node:fs')).readFileSync(new URL('../server/sim/actionCombat.js', import.meta.url), 'utf8');
  // the walls live in nav.clearShot; arc weapons and aircraft (shooter or target) never reach it
  assert.match(src, /return WEAPONS\[profile\]\.arc \|\| unitOf\(shooter\)\?\.air \|\| d\?\.air \|\| game\.nav\.clearShot/);
});

test('raising the walls: sandbags at Tier II, concrete at Tier III; every piece gains health', () => {
  const { g, site } = walled();
  site.tier = 1;
  assert.equal(g.command(0, { c: 'raiseWalls', site: site.id }).code, 'tier');
  site.tier = 3;
  assert.ok(!g.command(0, { c: 'raiseWalls', site: site.id }).error);
  productionStep(g, WALLS.levels[1].time + 2);
  assert.equal(site.wall, 2);
  assert.ok(pieces(g, site).every((b) => b.level === 2 && b.maxHp === WALLS.levels[1].hp));
  assert.ok(!g.command(0, { c: 'raiseWalls', site: site.id }).error);
  productionStep(g, WALLS.levels[2].time + 2);
  assert.equal(site.wall, 3);
  assert.equal(g.command(0, { c: 'raiseWalls', site: site.id }).code, 'max');
});

test('a breach is mended by the perimeter rebuild; the walls fall with the headquarters', () => {
  const { g, site } = walled();
  const wall = pieces(g, site).find((b) => b.type === 'city_wall');
  wall.hp = 0; g.loseBuilding(wall);
  const n = W.wallBreaches(g, site);
  assert.ok(n > 0);
  assert.ok(!g.command(0, { c: 'baseDefenses', site: site.id }).error);
  productionStep(g, 30);
  assert.equal(W.wallBreaches(g, site), 0);
  const hq = g.buildings.get(site.hq);
  hq.hp = 0; g.loseBuilding(hq);
  assert.equal(pieces(g, site).length, 0);
  assert.equal(site.wall, 0);
});

test('large rocks and settlement centres block ground movement; small ground does not', () => {
  const g = create();
  assert.ok(g.rocks.length >= 6, 'rocks placed');
  const def = { radius: .14, move: 'infantry' };
  // a site centre: the headquarters' own walls while it stands, the centre disc once it is destroyed (or never built)
  const s = g.sites.find((x) => x.slots && x.hq);
  assert.equal(g.nav.obstacleAt(s.tile, s.x, s.z, .14, 0, 0, false), true, 'the centre of a live base');
  const hq = g.buildings.get(s.hq); hq.hp = 0; g.loseBuilding(hq);
  assert.equal(g.nav.obstacleAt(s.tile, s.x, s.z, .14, 0, 0, false), true, 'the centre of a destroyed base');
  assert.equal(g.nav.canStand(s.x, s.z, { radius: .14, move: 'infantry' }), false);
  const empty = g.sites.find((x) => x.slots && !x.hq);
  if (empty) assert.equal(g.nav.obstacleAt(empty.tile, empty.x, empty.z, .14, 0, 0, false), true, 'an empty base site');
  // a rock not on a road
  const R = g.rocks;
  let checked = 0;
  for (let k = 0; k < R.length && checked < 5; k += 6) {
    const t = R[k];
    if (g.world.road[t]) continue;
    assert.equal(g.nav.obstacleAt(t, R[k + 1], R[k + 2], .14, 0, 0, false), true, 'a large rock');
    assert.equal(g.nav.obstacleAt(t, R[k + 1], R[k + 2], .14, 0, 0, true), false, 'rocks never block sight');
    checked++;
  }
  assert.ok(checked > 0);
  assert.ok(CENTRE_BLOCK.base > 0 && staticObstacles(g).data.length > 0);
  void def;
});

test('rocks and walls survive a save and restore', () => {
  const { g, site } = walled();
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(back.rocks, g.rocks);
  assert.equal(pieces(back, site).length, pieces(g, site).length);
  const wall = pieces(back, site).find((b) => b.type === 'city_wall');
  const outside = { ...onRing(wall, 1), owner: 1 }, inside = { x: wrapX(site.x + Math.sin(wall.wa) * 1.6), z: site.z + Math.cos(wall.wa) * 1.6, owner: 0 };
  assert.equal(back.nav.clearShot(outside, inside), false, 'still blocks fire after the restore');
});

// combined-check2 (2026-12-23): AI-only matches showed sieges stalling. Troops assault-moving into a breached city kept
// shooting the standing pieces round the gap, and a breach the owner was mending (its new piece still a construction
// site, which does not block) counted as closed, so the attackers went back to the gate while the gap stood open.
test('a breached ring: its pieces are no target of opportunity, and a mending piece still leaves a gap to storm', () => {
  const { g, site } = walled();
  const ring = pieces(g, site);
  const wallPiece = ring.find((b) => b.type === 'city_wall');
  assert.equal(W.wallOpen(g, site.id), false, 'closed ring');
  const foe = g.civs[1];
  const from = onRing(wallPiece, 1.5);
  assert.ok(W.breachTarget(g, foe, site, from), 'a closed ring is breached first');
  // a tank beside the closed wall takes a piece as its target of opportunity
  const tank = g.spawn(foe, 'tank', onRing(wallPiece, .9), .15);
  assert.ok(tank);
  for (let i = 0; i < 40; i++) g.tick();
  const t0 = g.buildings.get(tank.target);
  assert.ok(t0 && t0.site === site.id, 'it shoots the wall while the ring is closed');
  // breach the ring elsewhere; the owner lays the missing piece again (a construction site)
  // (the piece furthest from the tank: a breach with hostile troops beside it is not mended, wallpace)
  const other = ring.filter((b) => b !== wallPiece && b !== t0 && b.type === 'city_wall').sort((p, q) => rd(tank, q) - rd(tank, p))[0];
  g.loseBuilding ? g.loseBuilding(other) : g.removeBuilding(other);
  assert.equal(W.wallOpen(g, site.id), true, 'breached');
  W.wallWork(g, g.civs[site.owner], site);
  assert.equal(W.wallBreaches(g, site), 0, 'the layout is covered again, by a construction site');
  assert.equal(W.wallOpen(g, site.id), true, 'but the gap is open until the piece is finished');
  assert.equal(W.breachTarget(g, foe, site, from), null, 'nothing to breach: storm the gap');
  tank.target = 0;
  for (let i = 0; i < 40; i++) g.tick();
  const t1 = g.buildings.get(tank.target);
  assert.ok(!(t1 && t1.site === site.id && t1.wr !== undefined), 'no wall piece as a target of opportunity');
});

test('wallpace: a hostile bound inside a breached ring walks round through the breach instead of battering the gate', () => {
  const { g, site } = walled();
  const ring = pieces(g, site);
  const gate = ring.find((b) => b.type === 'city_gate');
  const off = (b) => Math.abs(Math.atan2(Math.sin(b.wa - gate.wa), Math.cos(b.wa - gate.wa)));
  const near = ring.filter((b) => b.type === 'city_wall').sort((p, q) => off(p) - off(q))[0];
  g.removeBuilding(near);
  assert.equal(W.wallOpen(g, site.id), true, 'breached');
  const mouth = W.breachMouth(g, site.id, onRing(gate, 1.2), { radius: .2, move: 'tracked' });
  assert.ok(mouth && rd(site, mouth) < gate.wr, 'the breach mouth lies inside the ring');
  const goal = { x: wrapX(site.x + Math.sin(gate.wa) * 1.3), z: site.z + Math.cos(gate.wa) * 1.3 };
  const tank = g.spawn(g.civs[1], 'tank', onRing(gate, 1.2), .15);
  assert.ok(tank);
  assert.ok(!g.command(1, { c: 'move', units: [tank.id], point: goal }).error);
  let minR = Infinity, gateAttacked = false;
  for (let i = 0; i < 900; i++) { g.tick(); if (tank.attack === gate.id) gateAttacked = true; minR = Math.min(minR, rd(site, tank)); }
  assert.ok(!gateAttacked, 'it did not stop to attack the gate');
  assert.ok(minR < gate.wr - .5, `it got inside through the breach (${minR.toFixed(2)})`);
  // a closed ring still turns it back to the gate (the old rule)
  const { g: h, site: s2 } = walled();
  const gate2 = pieces(h, s2).find((b) => b.type === 'city_gate');
  assert.equal(W.breachMouth(h, s2.id, onRing(gate2, 1.2), { radius: .2 }), null, 'no mouth in a closed ring');
});

test('wallpace: a breach with hostile troops in it is not mended; once they are gone it is', () => {
  const { g, site } = walled();
  const piece = pieces(g, site).find((b) => b.type === 'city_wall');
  const spot = onRing(piece, 0);
  g.removeBuilding(piece);
  assert.equal(W.wallBreaches(g, site), 1);
  const tank = g.spawn(g.civs[1], 'tank', onRing(piece, 1.2), .15);
  assert.ok(tank);
  g.tick();
  assert.equal(W.wallWork(g, g.civs[0], site, { preview: true }).pieces, 0, 'contested: nothing to lay');
  const r = g.command(0, { c: 'baseDefenses', site: site.id });
  assert.equal(r.code, 'contested', r.error);
  g.removeUnit ? g.removeUnit(tank) : g.units.delete(tank.id);
  g.tick();
  assert.equal(W.wallWork(g, g.civs[0], site, { preview: true }).pieces, 1, 'clear again: the breach is mended');
  assert.ok(rd(site, spot) > 0);
});
