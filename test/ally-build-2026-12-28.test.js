// fb/allybuild (2026-12-28). Two items from the user:
//  A1 "Another player reported and showed me a scenario where they had a tier 3 base that has no option for them to build
//     walls on." The wall comes only with the City perimeter purchase (command baseDefenses). The client hid that entry
//     once six perimeter pieces stood (DefenseCount < 6): a player who filled the six defence slots one by one (perimeterTurret,
//     all six open from a Tier II base) never got a wall and had no way to buy one. Telemetry match 2c5273 (0.18.0, human
//     seat 1): four Tier III bases, six city_turret each, no city_wall ever built. The server was always willing; these
//     tests pin that it lays the wall at a full Tier III base in every situation the slots and the ring can be in.
//  A2 "friendly members should be able to build in eachother's territory defenses" (server/sim/allyBuild.js).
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

/** A spot of civ 0's land, clear of its wall line, slots, pads and roads, where `type` previews at the cursor for civ 0. */
function allyGround(g, host, type = 'bunker') {
  const R = W.wallRadius(host);
  for (let t = 0; t < g.world.owner.length; t++) {
    if (g.world.owner[t] !== 0) continue;
    const c = centerOf(t), d = distance(c, host);
    if (d < R + 1.4 || d > R + 4) continue;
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

test('A2: on a teammate\'s land a defence keeps clear of its wall line, its empty defence slots and the roads it is building', () => {
  const { g, host } = pair();
  const R = W.wallRadius(host), slot = host.defSlots.p.find(Boolean);
  const onWall = { x: wrapX(host.x + Math.sin(1.1) * R), z: host.z + Math.cos(1.1) * R };
  const onSlot = { x: slot[0], z: slot[1] };
  for (const spot of [onWall, onSlot]) {
    if (g.world.owner[tileAt(spot.x, spot.z)] !== 0) continue;
    assert.ok(B.allyClear(g, 0, spot, ACTION_BUILDINGS.guard_post.radius), 'in the ally\'s way');
    const r = g.command(1, { c: 'fieldPreview', type: 'guard_post', point: spot, yaw: 0 });
    const p = r.reply?.placement;
    if (p) {
      assert.ok(p.snapped, 'moved out of the way');
      assert.ok(!B.allyClear(g, 0, p, ACTION_BUILDINGS.guard_post.radius), 'to a spot clear of the ally');
    } else assert.ok(r.error);
  }
  // a road the ally is building
  const at = allyGround(g, host);
  const t = tileAt(at.x, at.z), n = NB[t * 6];
  g.roadProjects.push({ owner: 0, edges: [{ a: t, b: n }], left: 30 });
  assert.ok(B.allyClear(g, 0, at, .2), 'a pending road of the ally');
  // the owner's own placement rules are unchanged
  assert.ok(!B.allyClear(g, 1, at, .2) || g.world.owner[t] !== 1);
});

test('A2: a teammate digs a trench in your territory; your troops in it get its front cover', () => {
  const { g, host, me } = pair();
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

test('A2: a teammate builds a turret on your empty defence slot; it is theirs, the slot is taken for both, and shows on both wires', () => {
  const { g, host, me, ally } = pair();
  host.tier = 2;
  const empty = [1, 2, 3, 4].filter((s) => !B.slotTurretBlock(g, ally, host, s));
  assert.ok(empty.length, 'an empty slot');
  const slot = empty[0];
  const mineWire = g.siteWire(host, me, true), list = (w) => { const o = []; for (let i = 0; i < (w?.length || 0); i += 5) o.push(w[i]); return o; };
  assert.ok(list(mineWire.dslots).includes(slot), 'the teammate sees the ally\'s empty slots');
  const before = me.res.materials;
  const r = g.command(1, { c: 'perimeterTurret', site: host.id, slot });
  assert.ok(!r.error, r.error);
  const t = g.buildings.get(r.id);
  assert.equal(t.owner, 1); assert.equal(t.site, host.id); assert.equal(t.perimeterSlot, slot);
  assert.equal(before - me.res.materials, PERIMETER_POST.cost.materials, 'the builder pays');
  assert.equal(g.command(0, { c: 'perimeterTurret', site: host.id, slot }).code, 'taken', 'the owner cannot build over it');
  assert.ok(!list(g.siteWire(host, ally, true).dslots).includes(slot), 'gone from the owner\'s wire');
  assert.ok(!list(g.siteWire(host, me, true).dslots).includes(slot), 'and from the builder\'s');
  finish(g);
  assert.ok(t.done);
  assert.ok(!g.command(1, { c: 'perimeterUpgrade', id: t.id, path: 'av' }).error, 'the builder chooses its path');
  assert.ok(g.command(0, { c: 'perimeterUpgrade', id: t.id, path: 'av' }).error, 'the owner does not');
  // a rival sees none of the slots
  const g2 = pair({ team: false });
  assert.equal(g2.g.siteWire(g2.host, g2.me, true).dslots, undefined);
  assert.ok(g2.g.command(1, { c: 'perimeterTurret', site: g2.host.id, slot: 5 }).error);
});

test('A2: a teammate\'s gate turret counts for the owner\'s City perimeter (it buys the wall and the missing turret only)', () => {
  const { g, host, ally } = pair();
  const r = g.command(1, { c: 'perimeterTurret', site: host.id, slot: 5 });
  assert.ok(!r.error, r.error);
  assert.equal(B.gateTurretsMissing(g, host), 1);
  const f = g.command(0, { c: 'baseDefenses', site: host.id });
  assert.ok(!f.error, f.error);
  finish(g);
  const gate = turrets(g, host).filter((b) => GATE_SLOTS.includes(b.perimeterSlot));
  assert.deepEqual(gate.map((b) => b.owner).sort(), [0, 1], 'one gate turret each');
  assert.equal(host.wall, 1);
  void ally;
});

test('A2: a teammate pays for your city wall; the pieces are yours and your headquarters stays free', () => {
  const { g, host, me } = pair();
  const hq = g.buildings.get(host.hq);
  hq.project = { kind: 'tier', tier: 2, left: 50, total: 50 };   // the owner is busy: the ally's help never waits on it
  const before = me.res.materials;
  const r = g.command(1, { c: 'baseDefenses', site: host.id });
  assert.ok(!r.error, r.error);
  assert.ok(r.walls >= 6);
  assert.equal(before - me.res.materials, WALLS.ring.materials);
  assert.ok(pieces(g, host).every((b) => b.owner === 0), 'the ring is the base owner\'s');
  assert.equal(hq.project.kind, 'tier', 'the owner\'s project is untouched');
  assert.ok(!turrets(g, host).length, 'no turret bought with it (the gate slots are a separate order)');
  finish(g);
  assert.equal(host.wall, 1);
  // nothing left to do: refused with the reason; a breach is mended at the proportional price
  assert.equal(g.command(1, { c: 'baseDefenses', site: host.id }).code, 'complete');
  const one = pieces(g, host).find((b) => b.type === 'city_wall');
  g.removeBuilding(one); g.wallsVer++;
  const m = g.command(1, { c: 'baseDefenses', site: host.id });
  assert.ok(!m.error && m.walls === 1, m.error);
  assert.equal(g.siteWire(host, me, true).wallBreaches, 0, 'the teammate sees the breach count');
  // a rival cannot
  const g2 = pair({ team: false });
  assert.ok(g2.g.command(1, { c: 'baseDefenses', site: g2.host.id }).error);
});

test('A2: an AI never builds at a human teammate\'s base (its slots, its wall) or on its land', () => {
  const { g, host } = pair({ aiBuilder: true });
  assert.ok(g.command(1, { c: 'perimeterTurret', site: host.id, slot: 5 }).error);
  assert.ok(g.command(1, { c: 'baseDefenses', site: host.id }).error);
  assert.equal(turrets(g, host).length, 0);
  assert.equal(pieces(g, host).length, 0);
  void DEFENSE_INFLUENCE;
});
