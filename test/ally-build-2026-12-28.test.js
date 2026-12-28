// fb/allybuild (2026-12-28). Two items from the user:
//  A1 "Another player reported and showed me a scenario where they had a tier 3 base that has no option for them to build
//     walls on." The wall comes only with the City perimeter purchase (command baseDefenses). The client hid that entry
//     once six perimeter pieces stood (DefenseCount < 6): a player who filled the six defence slots one by one (perimeterTurret,
//     all six open from a Tier II base) never got a wall and had no way to buy one. Telemetry match 2c5273 (0.18.0, human
//     seat 1): four Tier III bases, six city_turret each, no city_wall ever built. The server was always willing; these
//     tests pin that it lays the wall at a full Tier III base in every situation the slots and the ring can be in.
//  A2 "friendly members should be able to build in eachother's territory defenses", then "Don't let friends build in
//     your base, it should count towards your cover" (server/sim/allyBuild.js).
import { test } from 'node:test';
import assert from 'node:assert/strict';

const { ActionGame } = await import('../server/sim/actionGame.js');
const B = await import('../server/sim/actionBases.js');
const W = await import('../server/sim/cityWalls.js');
const { ACTION_BUILDINGS, DEFENSE_INFLUENCE, PERIMETER_POST, WALLS } = await import('../server/sim/actionDefinitions.js');
const { DEFENCE_SLOTS, GATE_SLOTS } = await import('../server/sim/defenceSlots.js');
const { centerOf, distance, tileAt, wrapX } = await import('../server/sim/actionNavigation.js');
const { NB } = await import('../server/sim/hex.js');
const { trenchCover } = await import('../server/sim/fieldworks.js');
const { addRubble, rubbleAt } = await import('../server/sim/battlefield.js');

const create = (seed = 41, n = 2) => new ActionGame({ id: 'ally-' + seed, seed, style: 'pangaea', slots: Array.from({ length: n }, () => ({ human: true })) });
const rich = (g) => { for (const c of g.civs) { c.res = { materials: 1e6, energy: 1e6 }; c.age = 2; } };
const pieces = (g, site) => [...g.buildings.values()].filter((b) => b.site === site.id && b.wr !== undefined);
const turrets = (g, site) => [...g.buildings.values()].filter((b) => b.site === site.id && b.perimeterSlot);
const finish = (g) => B.productionStep(g, 400);

/** A Tier III base with every pad built and a turret on every defence slot, and no wall (the reported state). */
function fullTierThree(seed = 41) {
  const g = create(seed); rich(g);
  const site = g.sites.find((s) => s.owner === 0 && s.hq), civ = g.civs[0];
  for (let k = 0; k < 2; k++) { assert.ok(!B.advanceBase(g, civ, site).error); B.productionStep(g, 200); }
  assert.equal(site.tier, 3);
  for (const t of ['depot', 'power_plant', 'barracks', 'motor_works', 'depot', 'power_plant', 'barracks']) B.construct(g, civ, site, t);
  finish(g);
  for (let slot = 1; slot <= DEFENCE_SLOTS; slot++) g.command(0, { c: 'perimeterTurret', site: site.id, slot });
  finish(g);
  return { g, site, civ };
}

// ---------------------------------------------------------------------------------------------------- A1
test('A1: a Tier III base whose six defence slots all hold turrets, and no wall, can still build its wall', () => {
  const { g, site, civ } = fullTierThree();
  assert.ok(turrets(g, site).length >= 5, 'the slots hold turrets');
  assert.equal(B.gateTurretsMissing(g, site), 0, 'nothing left for the gate-turret share');
  assert.ok(!site.wall && pieces(g, site).length === 0, 'no wall yet');
  // what the client reads to show the perimeter entry (Hud PerimeterWorkDue: a gate turret missing, no wall, or a breach)
  const wire = g.siteWire(site, civ, true);
  assert.ok(wire.defenseCount >= 5 && !wire.wall, 'the site record: the slots full, no wall: the entry must show (it was hidden at 6)');
  const before = civ.res.materials;
  const r = g.command(0, { c: 'baseDefenses', site: site.id });
  assert.ok(!r.error, r.error);
  assert.ok(r.walls >= 6, `the ring is laid (${r.walls} pieces)`);
  assert.equal(before - civ.res.materials, WALLS.ring.materials, 'the wall alone is paid: no gate turret left to buy');
  finish(g);
  assert.equal(site.wall, 1);
  assert.equal(W.wallBreaches(g, site), 0);
  // and then raised to Fortress Walls at Tier III
  assert.ok(!g.command(0, { c: 'raiseWalls', site: site.id }).error); finish(g);
  assert.ok(!g.command(0, { c: 'raiseWalls', site: site.id }).error); finish(g);
  assert.equal(site.wall, 3);
});

test('A1: across maps, every full Tier III start base lays a closed wall (buildings, slot turrets and roads on the ring)', () => {
  for (const seed of [3, 7, 19, 58]) {
    const g = create(seed, 4); rich(g);
    for (const site of g.sites.filter((s) => s.owner >= 0 && s.hq)) {
      const civ = g.civs[site.owner];
      for (let k = 0; k < 2; k++) { B.advanceBase(g, civ, site); B.productionStep(g, 200); }
      for (const t of ['depot', 'power_plant', 'barracks', 'motor_works', 'depot', 'power_plant', 'barracks']) B.construct(g, civ, site, t);
      finish(g);
      for (let slot = 1; slot <= DEFENCE_SLOTS; slot++) g.command(site.owner, { c: 'perimeterTurret', site: site.id, slot });
      finish(g);
      const r = g.command(site.owner, { c: 'baseDefenses', site: site.id });
      assert.ok(!r.error, `seed ${seed} site ${site.id}: ${r.error}`);
      finish(g);
      const cover = pieces(g, site).reduce((s, b) => s + 2 * b.wh, 0) / (Math.PI * 2);
      assert.ok(cover > .7, `seed ${seed} site ${site.id}: the ring covers ${cover.toFixed(2)} of the circle (water and cliffs stay open)`);
      assert.ok(pieces(g, site).some((b) => b.type === 'city_gate'), 'with gates');
    }
  }
});

test('A1: a wall laid at Tier I still stands and mends after the base grows to Tier III; trenches and rubble on the line do not stop it', () => {
  const g = create(); rich(g);
  const site = g.sites.find((s) => s.owner === 0 && s.hq), civ = g.civs[0];
  // a trench dug across the wall line first (own territory)
  const R = W.wallRadius(site), a = .7;
  const p = (r) => ({ x: wrapX(site.x + Math.sin(a) * r), z: site.z + Math.cos(a) * r });
  civ.visible.fill(1);
  assert.ok(!g.command(0, { c: 'trenchWorld', points: [p(R - .9), p(R + .9)] }).error, 'a trench across the wall line');
  const q = p(R + .1);
  addRubble(g, tileAt(q.x, q.z), 'b', q.x, q.z, .4, .8);
  assert.ok(rubbleAt(g, tileAt(q.x, q.z), q.x, q.z), 'rubble on the wall line');
  assert.ok(!g.command(0, { c: 'baseDefenses', site: site.id }).error);
  finish(g);
  const laid = pieces(g, site).length;
  assert.ok(laid >= 6);
  for (let k = 0; k < 2; k++) { assert.ok(!B.advanceBase(g, civ, site).error); B.productionStep(g, 200); }
  assert.equal(site.tier, 3);
  assert.equal(pieces(g, site).length, laid, 'the tier upgrades never re-lay or drop the ring');
  // a breach is mended at Tier III
  const one = pieces(g, site).find((b) => b.type === 'city_wall');
  g.removeBuilding(one); g.wallsVer++;
  assert.equal(W.wallBreaches(g, site), 1);
  const r = g.command(0, { c: 'baseDefenses', site: site.id });
  assert.ok(!r.error && r.walls === 1, r.error);
});

// ---------------------------------------------------------------------------------------------------- A2
/** Two humans on one team (civ 0's base is the host), or rivals when `team` is false. */
function pair({ team = true, aiBuilder = false, seed = 41 } = {}) {
  const g = create(seed); rich(g);
  if (team) g.civs[1].team = g.civs[0].team;
  if (aiBuilder) g.civs[1].human = false;
  const host = g.sites.find((s) => s.owner === 0 && s.hq);
  B.productionStep(g, 1);   // the defence slots are worked out
  B.baseSlots(g, host);
  return { g, host, me: g.civs[1], ally: g.civs[0] };
}

/** A spot of civ 0's land outside its base (beyond the wall line), clear of its slots, pads and roads, where `type` previews at the cursor for civ 0. */
function allyGround(g, host, type = 'bunker', far = 4) {
  const R = W.wallRadius(host);
  for (let t = 0; t < g.world.owner.length; t++) {
    if (g.world.owner[t] !== 0) continue;
    const c = centerOf(t), d = distance(c, host);
    if (d < R + 1.4 || d > R + far) continue;
    const r = g.command(0, { c: 'fieldPreview', type, point: c, yaw: 0 }).reply?.placement;
    if (r && !r.snapped && !B.allyClear(g, 0, c, ACTION_BUILDINGS[type].radius)) return c;
  }
  return null;
}

test('A2: a teammate builds a defence in your territory: allowed, the builder owns it and pays the list price', () => {
  const { g, host, me } = pair();
  const at = allyGround(g, host);
  assert.ok(at, 'a clear spot of the ally\'s land');
  const before = { ...me.res };
  const r = g.command(1, { c: 'fieldBuild', type: 'bunker', point: at, yaw: 0 });
  assert.ok(!r.error, r.error);
  const b = g.buildings.get(r.building);
  assert.equal(b.owner, 1, 'the builder owns it');
  assert.equal(before.materials - me.res.materials, ACTION_BUILDINGS.bunker.cost.materials, 'no x3 surcharge on a teammate\'s land');
  assert.equal(g.world.owner[b.tile], 0, 'it stands on the ally\'s land');
  // finished, it claims no ally hex: territory is unchanged round it
  const was = Array.from(g.world.owner);
  b.done = true; b.progress = 1; b.state = 'operational';
  g.refreshTerritory();
  for (let t = 0; t < was.length; t++) if (was[t] === 0) assert.equal(g.world.owner[t], 0, `ally hex ${t} kept`);
});

test('A2: rivals, and AI teammates, still cannot build in your territory', () => {
  for (const opts of [{ team: false }, { aiBuilder: true }]) {
    const { g, host } = pair(opts);
    const at = allyGround(g, host);
    assert.ok(at);
    g.civs[1].visible.fill(1);
    const r = g.command(1, { c: 'fieldPreview', type: 'bunker', point: at, yaw: 0 });
    assert.equal(r.code, 'territory', JSON.stringify(opts));
  }
});

test('A2: nothing of a teammate\'s goes up inside your base: not between the headquarters and the wall, not on the wall line or a slot', () => {
  const { g, host } = pair();
  const R = W.wallRadius(host), r = ACTION_BUILDINGS.bunker.radius;
  const at = (k, a) => ({ x: wrapX(host.x + Math.sin(a) * k), z: host.z + Math.cos(a) * k });
  const spots = [at(R - .8, 1.1), at(R - .3, 2.3), at(R, 1.1), at(R + .5, 4), ...host.defSlots.p.filter(Boolean).map((q) => ({ x: q[0], z: q[1] }))];
  let tried = 0;
  for (const spot of spots) {
    if (g.world.owner[tileAt(spot.x, spot.z)] !== 0) continue;
    tried++;
    assert.ok(B.allyClear(g, 0, spot, r), 'inside the ally\'s base');
    const res = g.command(1, { c: 'fieldPreview', type: 'bunker', point: spot, yaw: 0 });
    const p = res.reply?.placement;
    if (p) {
      assert.ok(p.snapped, 'never where it was asked');
      assert.ok(distance(p, host) >= R + r + .5 - 1e-6, `moved outside the wall line (${distance(p, host).toFixed(2)} from the centre)`);
    } else assert.ok(res.error, 'refused');
    const built = g.command(1, { c: 'fieldBuild', type: 'bunker', point: spot, yaw: 0 });
    if (!built.error) assert.ok(distance(g.buildings.get(built.building), host) >= R + r + .5 - 1e-6, 'built outside the base only');
  }
  assert.ok(tried >= 4, 'spots inside the base were tried');
  // a road the ally is building, outside the base
  const out = allyGround(g, host);
  const t = tileAt(out.x, out.z), n = NB[t * 6];
  g.roadProjects.push({ owner: 0, edges: [{ a: t, b: n }], left: 30 });
  assert.ok(B.allyClear(g, 0, out, .2), 'a pending road of the ally');
  // the base's owner builds inside its own base as before
  assert.notEqual(B.siteRefusal(g, g.civs[0], ACTION_BUILDINGS.bunker, 'bunker', at(R + .5, 4), 0, [])?.code, 'ally', 'the owner is never kept out of its own base');
});

test('A2: a teammate digs a trench in your territory outside your base, never inside it; your troops in it get its front cover', () => {
  const { g, host, me } = pair();
  me.visible.fill(1);
  // inside the base: refused
  const R = W.wallRadius(host);
  const p = (k, a) => ({ x: wrapX(host.x + Math.sin(a) * k), z: host.z + Math.cos(a) * k });
  const inside = g.command(1, { c: 'trenchWorld', points: [p(R - 1.2, .4), p(R - 1.2, 1.4)] });
  assert.ok(inside.error, 'no trench inside the ally\'s base');
  assert.ok(![...g.fieldworks.values()].some((f) => f.owner === 1), 'nothing dug');
  // outside it: dug
  const at = allyGround(g, host);
  const t = tileAt(at.x, at.z), n = [0, 1, 2, 3, 4, 5].map((d) => NB[t * 6 + d]).find((k) => k >= 0 && g.world.owner[k] === 0);
  me.visible.fill(1);
  const r = g.command(1, { c: 'trenchWorld', points: [at, centerOf(n)] });
  assert.ok(!r.error, r.error);
  const f = g.fieldworks.get(t);
  assert.ok(f && f.owner === 1, 'the digger owns it');
  f.progress = 1; f.hp = 100;
  const u = g.spawn(g.civs[0], 'rifle_squad', f, .01);
  assert.ok(u && u.tile === t);
  // a shot from the trench's front: an ally's trench faces the same way for both teammates
  const own = { ...u, owner: 1 };
  let front = -1;
  for (let d = 0; d < 6; d++) { const k = NB[t * 6 + d]; if (k >= 0 && trenchCover(g, own, k, false) > front) front = trenchCover(g, own, k, false); }
  let ally = -1;
  for (let d = 0; d < 6; d++) { const k = NB[t * 6 + d]; if (k >= 0 && trenchCover(g, u, k, false) > ally) ally = trenchCover(g, u, k, false); }
  assert.equal(ally, front, 'the teammate gets the digger\'s best (front) cover');
});

test('A2: a teammate cannot build at your base: no turret on your defence slots, no paying for your wall, no slots on its wire', () => {
  for (const aiBuilder of [false, true]) {
    const { g, host, me, ally } = pair({ aiBuilder });
    host.tier = 2;
    for (let slot = 1; slot <= DEFENCE_SLOTS; slot++) assert.ok(g.command(1, { c: 'perimeterTurret', site: host.id, slot }).error, `slot ${slot}`);
    assert.ok(g.command(1, { c: 'baseDefenses', site: host.id }).error, 'the wall is the owner\'s to buy');
    assert.equal(turrets(g, host).length, 0);
    assert.equal(pieces(g, host).length, 0);
    const wire = g.siteWire(host, me, true);
    assert.equal(wire.dslots, undefined, 'the teammate sees no slots');
    assert.equal(wire.wallBreaches, undefined);
    // the owner still can, and pays the full perimeter itself
    assert.ok(!g.command(0, { c: 'baseDefenses', site: host.id }).error);
    finish(g);
    assert.equal(host.wall, 1);
    assert.ok(pieces(g, host).every((b) => b.owner === 0) && turrets(g, host).every((b) => b.owner === 0));
    void ally;
  }
});

test('A2: a teammate\'s AA Battery beside your base gives it its anti-aircraft cover (a rival\'s does not)', async () => {
  const { baseAirCover, BASE_AA_REACH } = await import('../server/sim/actionUnitUpgrades.js');
  const { cityHasAA } = await import('../server/sim/actionAir.js');
  for (const team of [true, false]) {
    const { g, host, me } = pair({ team });
    const at = allyGround(g, host, 'aa_battery', BASE_AA_REACH - .4 - W.wallRadius(host));
    assert.ok(at && distance(at, host) < BASE_AA_REACH, 'a spot beside the base');
    assert.equal(baseAirCover(g, host), false, 'no cover yet');
    // placed directly (a rival may not build there; the cover rule is what is tested)
    const b = B.addFacility(g, me, null, 'aa_battery', tileAt(at.x, at.z), { point: at });
    assert.equal(baseAirCover(g, host), false, 'not while it is being built');
    b.done = true; b.progress = 1; b.state = 'operational';
    assert.equal(baseAirCover(g, host), team, team ? 'a teammate\'s finished battery covers it' : 'a rival\'s never');
    assert.equal(cityHasAA(g, g.buildings.get(host.hq)), team, 'the headquarters fires flak');
    // the snapshot's batch index agrees
    g.wireIndex = null;
    assert.equal(!!g.siteWire(host, g.civs[0], true).aa, team);
    g.wireIndex = undefined;
    // far away it covers nothing
    b.x = wrapX(host.x + BASE_AA_REACH + 2); b.z = host.z;
    assert.equal(baseAirCover(g, host), false);
  }
});

test('A2: an AI counts its human teammate\'s defences round its base as its own (it does not double them up)', async () => {
  const { fieldNear } = await import('../server/sim/actionAIWorks.js');
  const { g, host } = pair();
  g.civs[0].human = false;   // the base's owner is the AI, civ 1 its human teammate
  const at = allyGround(g, host);
  const r = g.command(1, { c: 'fieldBuild', type: 'bunker', point: at, yaw: 0 });
  assert.ok(!r.error, r.error);
  assert.deepEqual(fieldNear(g, g.civs[0], host, 11).map((b) => b.id), [r.building], 'the teammate\'s bunker counts');
  // a rival's does not
  const g2 = pair({ team: false });
  g2.g.civs[0].human = false;
  const at2 = allyGround(g2.g, g2.host);
  B.addFacility(g2.g, g2.me, null, 'bunker', tileAt(at2.x, at2.z), { point: at2 });
  assert.equal(fieldNear(g2.g, g2.g.civs[0], g2.host, 11).length, 0);
});
