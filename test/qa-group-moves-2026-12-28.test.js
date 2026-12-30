// fb/qamove (2026-12-28, user: "Moving large groups of units will often result in them not moving or only a few moving,
// especially with objective moves"). The group-move cases of the behavioural round (tools/qa-group-moves.mjs) with
// thresholds: a large mixed group answers an order at once (moves, or pivots toward its way) and gets there.
//   - 200 units, plain move across open ground: >= 98 % respond within 2 s, >= 95 % arrive, none left without an order
//   - 200 units, attack order on an enemy 20+ away (the client's right-click on an enemy): the same (it marched as one
//     group, attackOrder; it used to leave each member to chase on its own: 33 of 200 never moved in the round)
//   - an attacked structure out of sight a moment is still driven to (it stood still for as long as it was unseen)
//   - an order onto undiscovered sea sends the members to the shore that way (they stood still)
//   - slot exchange keeps the ranks' order along the line of travel (no overtaking: river and rubble overlap)
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 112; globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { dxBetween, wrapX, tileAt } = await import('../server/sim/actionNavigation.js');
const { uncrossSlots } = await import('../server/sim/actionOrders.js');

const ROSTER = ['rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'anti_armor', 'armored_car', 'rifle_squad', 'tank', 'mortar_team', 'rifle_squad', 'exo_infantry', 'scout_buggy', 'rifle_squad', 'tank', 'field_gun', 'rifle_squad', 'mech_infantry', 'rifle_squad', 'anti_armor', 'helicopter'];
const D = (a, b) => Math.hypot(dxBetween(a.x, b.x), b.z - a.z);
const at = (o, d, along, side = 0) => ({ x: wrapX(o.x + d.x * along - d.z * side), z: o.z + d.z * along + d.x * side });

function fresh(seed = 1) {
  const g = new ActionGame({ id: 'qagm', seed, map: 'mill_crossing', slots: [0, 1, 2, 3].map(() => ({ human: true })), sandbox: true });
  g.civs[0].team = 0; g.civs[2].team = 0; g.civs[1].team = 1; g.civs[3].team = 1;
  for (const c of g.civs) c.isAI = false;
  g.units.clear(); g.movers.clear(); g.projectiles.clear();
  g.nav.invalidate();
  return g;
}
function openDir(g, o) {
  for (let k = 0; k < 72; k++) {
    const a = 1.7 + (k >> 1) * .09 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    let ok = true;
    for (let r = 5; r <= 30 && ok; r += .5) for (const s of [-3, 0, 3]) if (!g.nav.canStand(at(o, d, r, s).x, at(o, d, r, s).z, ACTION_UNITS.tank)) { ok = false; break; }
    if (ok) return d;
  }
  return null;
}
function block(g, centre, d, n) {
  const out = [], cols = Math.ceil(Math.sqrt(n * 1.4));
  for (let k = 0; out.length < n && k < n * 3; k++) {
    const p = at(centre, d, -Math.floor(k / cols) * .6, (k % cols - (cols - 1) / 2) * .6);
    const u = g.spawn(g.civs[0], ROSTER[out.length % ROSTER.length], p, .02) || g.spawn(g.civs[0], ROSTER[out.length % ROSTER.length], p, .35);
    if (u) { u.yaw = Math.atan2(d.x, d.z); u.stance = 'holdFire'; out.push(u); }
  }
  return out;
}
/** Runs the order and measures the ground members: responded within 2 s (moved off its spot or turned on it), in the area at the end. */
function measure(g, units, cmd, target, seconds) {
  const ground = units.filter((u) => !ACTION_UNITS[u.type].air);
  const start = new Map(ground.map((u) => [u.id, { x: u.x, z: u.z, yaw: u.yaw }]));
  const r = g.command(0, cmd);
  assert.ok(!r.error, r.error);
  const noOrder = ground.filter((u) => !(u.goal || u.groupJob || u.attack)).length;
  const responded = new Set(), areaR = Math.sqrt(units.length * 1.5) * .6 * .75 + 2;
  for (let k = 1; k <= seconds * 10; k++) {
    g.tick(); g.outbox.length = 0;
    if (k <= 20) for (const u of ground) {
      const s = start.get(u.id), turn = Math.abs(Math.atan2(Math.sin(u.yaw - s.yaw), Math.cos(u.yaw - s.yaw)));
      if (D(s, u) > .12 || turn > .3) responded.add(u.id);
    }
  }
  const arrived = ground.filter((u) => u.hp > 0 && D(u, target) <= areaR).length;
  return { n: ground.length, noOrder, start2s: responded.size / ground.length, arrive: arrived / ground.length };
}

test('200 mixed units on a plain move: 98 % respond within 2 s, 95 % arrive', () => {
  const g = fresh(), h = g.sites.find((s) => s.owner === 0 && s.hq), d = openDir(g, h);
  assert.ok(d, 'open ground');
  const units = block(g, at(h, d, 8), d, 200);
  assert.ok(units.length >= 190, `spawned ${units.length}`);
  g.tick();
  const goal = at(h, d, 26), m = measure(g, units, { c: 'move', units: units.map((u) => u.id), point: goal }, goal, 75);
  assert.equal(m.noOrder, 0, 'every member has an order (or is queued for one)');
  assert.ok(m.start2s >= .98, `responded within 2 s: ${(m.start2s * 100).toFixed(1)} %`);
  assert.ok(m.arrive >= .95, `arrived: ${(m.arrive * 100).toFixed(1)} %`);
});

test('200 mixed units on an attack order march there as a group: 98 % respond within 2 s, 95 % arrive', () => {
  const g = fresh(), h = g.sites.find((s) => s.owner === 0 && s.hq), d = openDir(g, h);
  const units = block(g, at(h, d, 8), d, 200);
  const foe = g.spawn(g.civs[1], 'rifle_squad', at(h, d, 26), .02), spot = g.spawn(g.civs[0], 'rifle_squad', foe, 1.2);
  for (const o of [foe, spot]) { o.hp = o.maxHp = 1e7; o.stance = 'holdFire'; }
  for (let i = 0; i < 12; i++) g.tick();   // the spotter's sight reaches the target
  // fb/forestdrive (2026-12-29): 90 s, was 75: the march crosses woods, where the heavy hulls now shove through at .5-.6 of
  // their open pace (user: large vehicles slow in forest), so the group arrives later; the respond and arrive shares stand
  const m = measure(g, units, { c: 'attack', units: units.map((u) => u.id), target: foe.id }, foe, 90);
  assert.equal(m.noOrder, 0);
  assert.ok(m.start2s >= .98, `responded within 2 s: ${(m.start2s * 100).toFixed(1)} %`);
  assert.ok(m.arrive >= .95, `arrived: ${(m.arrive * 100).toFixed(1)} %`);
  const queued = units.filter((u) => u.attack === foe.id).length;
  assert.ok(queued >= units.length * .9, `the attack is kept on the way: ${queued}`);
});

test('a structure ordered attacked is still driven to while it is out of sight', () => {
  const g = fresh(), h = g.sites.find((s) => s.owner === 0 && s.hq), d = openDir(g, h);
  const units = block(g, at(h, d, 8), d, 30);
  const foeBase = g.sites.find((s) => s.owner === 1 && s.hq), hq = g.buildings.get(foeBase.hq);
  hq.hp = hq.maxHp = 1e7;
  const civ = g.civs[0], sees = g.sees.bind(g);
  g.sees = (c, e) => e === hq ? c === civ : sees(c, e);   // seen at the order only
  const r = g.command(0, { c: 'attack', units: units.map((u) => u.id), target: hq.id });
  assert.ok(!r.error, r.error);
  g.sees = (c, e) => e === hq ? false : sees(c, e);   // then out of sight
  const d0 = units.reduce((a, u) => a + D(u, hq), 0) / units.length;
  for (let k = 0; k < 150; k++) { g.tick(); g.outbox.length = 0; }
  const d1 = units.reduce((a, u) => a + D(u, hq), 0) / units.length;
  assert.ok(d1 < d0 - 5, `closed in while unseen: ${d0.toFixed(1)} -> ${d1.toFixed(1)}`);
  assert.ok(units.every((u) => u.attack === hq.id), 'the attack is kept');
});

test('an order onto undiscovered sea sends the members to the shore that way', () => {
  const g = fresh(), h = g.sites.find((s) => s.owner === 0 && s.hq), inf = ACTION_UNITS.rifle_squad;
  // the nearest point on the map that is water for everyone, along a ray from the base, well past the shore
  let sea = null;
  for (let k = 0; k < 64 && !sea; k++) {
    const d = { x: Math.cos(k * .1), z: Math.sin(k * .1) };
    let wet = 0;
    for (let r = 4; r < 90; r += .5) {
      const p = at(h, d, r);
      if (tileAt(p.x, p.z) < 0) break;
      wet = g.nav.canStand(p.x, p.z, inf) || g.nav.componentOf(tileAt(p.x, p.z), inf) >= 0 ? 0 : wet + 1;
      if (wet >= 36) { sea = p; break; }
    }
  }
  assert.ok(sea, 'open water near the base');
  for (const c of g.civs) c.explored?.fill?.(0);
  const units = [];
  for (let i = 0; i < 10; i++) units.push(g.spawn(g.civs[0], 'rifle_squad', h, 1.5 + i * .8));   // spread: one failed-route memo cell each
  const start = units.map((u) => ({ x: u.x, z: u.z }));
  // no member pays a failed route to the water itself first (telemetry counted one per member as a failed player route)
  const nav = g.nav, real = nav.route.bind(nav);
  let wet = 0;
  nav.route = (a, b, d, ...x) => { const p = real(a, b, d, ...x); if (!p && nav.lastFail === 'goal') wet++; return p; };
  const r = g.command(0, { c: 'move', units: units.map((u) => u.id), point: sea });
  nav.route = real;
  assert.ok(!r.error, r.error);
  assert.ok(wet <= 1, `${wet} routes to the water failed`);
  for (let k = 0; k < 100; k++) { g.tick(); g.outbox.length = 0; }
  const moved = units.filter((u, i) => D(u, start[i]) > 1).length;
  assert.ok(moved >= 8, `${moved} of 10 headed for the shore`);
});

test('slot exchange keeps the ranks in order along the line of travel', () => {
  // two members, the one behind (along -1) holding the front slot's straight-line shortcut: with ranks it is not swapped
  const back = { id: 1, x: 2, z: -1 }, front = { id: 2, x: -2, z: 0 };
  const units = [front, back], pts = [{ x: 2, z: 5 }, { x: -2, z: 4 }];   // slot 0 in rank 0 (front), slot 1 in rank 1
  const along = (u) => u.z;
  assert.equal(uncrossSlots(units.slice(), pts, [0, 1], along), 0, 'no overtaking swap across ranks');
  assert.equal(uncrossSlots(units.slice(), pts), 1, 'without ranks it swaps (as before)');
  assert.equal(uncrossSlots(units.slice(), pts, [0, 0], along), 1, 'within one rank it swaps');
});

// fb/qamove, second batch (user: "the shift click objective captures still don't work"; "all infantry like units should be
// able to capture an objective"). The client sends a Shift + right-click on a site as {c:'capture', queue: true}.
function captureField(n) {
  const g = new ActionGame({ id: 'qacap', seed: 1, map: 'mill_crossing', slots: [0, 1].map(() => ({ human: true })), sandbox: true });
  for (const c of g.civs) c.isAI = false;
  g.units.clear(); g.movers.clear();
  const hq = g.sites.find((s) => s.owner === 0 && s.hq);
  const [A, B] = g.sites.filter((s) => !s.hq && s.owner < 0).sort((a, b) => D(a, hq) - D(b, hq));
  const kinds = ['rifle_squad', 'tank', 'militia', 'armored_car', 'anti_armor'], units = [];
  for (let i = 0; i < n; i++) { const u = g.spawn(g.civs[0], kinds[i % 5], { x: hq.x + 4 + (i % 8) * .6, z: hq.z + 4 + (i >> 3) * .6 }, .3); if (u) units.push(u); }
  return { g, hq, A, B, ids: units.map((u) => u.id) };
}
function untilTaken(g, A, B, seconds) {
  const at = {};
  for (let k = 0; k < seconds * 10 && !(at.A && at.B); k++) {
    g.tick(); g.outbox.length = 0;
    if (!at.A && A.owner === 0) at.A = g.time;
    if (!at.B && B.owner === 0) at.B = g.time;
  }
  return at;
}

test('a quick Shift-click pair of captures on a large group takes both sites, in order', () => {
  // 60 units: past GROUP_ROUTE.now, so most members wait a few ticks for their route. The queued order used to clear that
  // wait (the first capture was lost for them), and busy members took the second order only when its own deferred job
  // reached them, after the third: the first site was skipped (60 units) or taken last (150 units, move + 2 captures).
  const { g, A, B, ids } = captureField(60);
  assert.ok(!g.command(0, { c: 'capture', units: ids, site: A.id, queue: true }).error);
  assert.ok(!g.command(0, { c: 'capture', units: ids, site: B.id, queue: true }).error);
  const at = untilTaken(g, A, B, 200);
  assert.ok(at.A, 'the first site was taken');
  assert.ok(at.B, 'the second site was taken');
  assert.ok(at.A < at.B, `first site at ${at.A?.toFixed(0)} s, second at ${at.B?.toFixed(0)} s`);
});

test('a move then two Shift-queued captures run in that order for a 150-unit group', () => {
  const { g, hq, A, B, ids } = captureField(150);
  const away = { x: hq.x + 7, z: hq.z };
  assert.ok(!g.command(0, { c: 'move', units: ids, point: away }).error);
  for (let k = 0; k < 3; k++) { g.tick(); g.outbox.length = 0; }
  assert.ok(!g.command(0, { c: 'capture', units: ids, site: A.id, queue: true }).error);
  for (let k = 0; k < 3; k++) { g.tick(); g.outbox.length = 0; }
  assert.ok(!g.command(0, { c: 'capture', units: ids, site: B.id, queue: true }).error);
  const queued = ids.map((id) => g.units.get(id)).filter((u) => u.orders.length >= 2 || u.groupJob).length;
  assert.ok(queued >= 140, `${queued} of 150 hold both captures behind the move`);
  const at = untilTaken(g, A, B, 240);
  assert.ok(at.A && at.B && at.A < at.B, `first site at ${at.A?.toFixed(0)} s, second at ${at.B?.toFixed(0)} s`);
});

test('every infantry squad can capture; mortar crews and drone teams still cannot garrison', async () => {
  const { canGarrison } = await import('../server/sim/actionGarrison.js');
  for (const [key, d] of Object.entries(ACTION_UNITS)) {
    if (d.move !== 'infantry' || d.drone || !d.facility) continue;   // the players' squads (not the Mire's creatures)
    assert.equal(d.capture, true, `${key} captures`);
  }
  assert.equal(canGarrison({ type: 'mortar_team', hp: 1 }), false);
  assert.equal(canGarrison({ type: 'repair_drone_team', hp: 1 }), false);
  assert.equal(canGarrison({ type: 'rifle_squad', hp: 1 }), true);
  // a mortar crew alone takes a free site
  const { g, hq, A } = captureField(0);
  const crew = g.spawn(g.civs[0], 'mortar_team', { x: hq.x + 4, z: hq.z + 4 }, .3);
  assert.ok(!g.command(0, { c: 'capture', units: [crew.id], site: A.id }).error);
  for (let k = 0; k < 1500 && A.owner !== 0; k++) { g.tick(); g.outbox.length = 0; }
  assert.equal(A.owner, 0, 'the mortar crew captured the site');
});
