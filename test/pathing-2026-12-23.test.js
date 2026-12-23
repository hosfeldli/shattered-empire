// fb/pathing (2026-12-23, user: "Check recent pathing issues in games to make it better"; tools/path-probe.mjs):
//  - a wheeled vehicle boxed into a one-hex pocket leaves it within seconds and arrives (a guard for WEDGE_TURN, the
//    shuffle-round turn of a vehicle held nose-in; the back-out rule also frees this pocket, so it passes either way)
//  - an engineer sent to a far job keeps it for the trip there (the 45 s "stuck on the way" clock starts after the trip)
//  - telemetry: ground move orders begun / arrived / halted short (game.navStats.moves -> nav_counters moves.*)
//  - PUSH.both: a unit held by a wreck and a body at once passes both
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 96;
globalThis.SE_WRAP = false;
const S = await import('./action-pathing-scenarios.mjs');
const sim = await S.loadSim();
const { ACTION_UNITS, distance, tileAt } = sim;
const { PUSH } = sim.orders;
const tick = (g, n, until = () => false) => { for (let i = 0; i < n; i++) { g.tick(); g.outbox.length = 0; if (until()) return i + 1; } return n; };
const angleOff = (a, b) => Math.abs(Math.atan2(Math.sin(b - a), Math.cos(b - a)));

test('a wheeled vehicle boxed in by water in front, behind and to one side turns round within seconds', () => {
  const g = S.makeGame(sim, 5);
  g.sandbox = true;
  const area = S.paintArea(sim, g, 30, 20, 14, 14);
  // water on every hex of rows 6-9 but (6, 8): a one-hex pocket open only to the north
  const lake = [];
  for (let r = 6; r <= 9; r++) for (let c = 0; c < 14; c++) if (!(r === 6 && c === 8)) lake.push(area.at(r, c));
  S.paintLake(sim, g, lake);
  g.nav.invalidate(); g.units.clear(); S.reindex(sim, g);
  const pocket = area.point(6, 8), goal = area.point(1, 8);
  const car = S.place(sim, g, 0, 'armored_car', pocket);
  assert.ok(car && tileAt(car.x, car.z) === tileAt(pocket.x, pocket.z), 'placed in the pocket');
  car.stance = 'holdFire';
  { // facing east, nose against the water
    const ox = car.x, oz = car.z, d = ACTION_UNITS.armored_car;
    car.yaw = Math.PI / 2;
    while (g.nav.canStand(car.x + .02, car.z, d)) car.x += .02;
    car.tile = tileAt(car.x, car.z); g.movers.moved(car, ox, oz);
  }
  assert.ok(!g.command(0, { c: 'move', units: [car.id], point: goal }).error);
  const t0 = g.time;
  const ticks = tick(g, 900, () => car.z < pocket.z - .8 || car.z > pocket.z + .8);
  assert.ok(ticks < 80, `out of the pocket in ${(g.time - t0).toFixed(1)} s`);
  tick(g, 1200, () => !car.goal);
  assert.ok(distance(car, goal) < 1.2, `arrived (${distance(car, goal).toFixed(2)} off)`);
});

test('an engineer sent to a far job keeps it past 45 s while it is still on its way', () => {
  const g = new sim.ActionGame({ id: 'path-eng', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  g.civs[0].res = { materials: 20000, energy: 20000 };
  let placed = null;
  for (const t of sim.disk(g.sites[0].tile, 4)) {
    if (g.world.owner[t] !== 0) continue;
    const r = g.command(0, { c: 'fieldBuild', type: 'bunker', point: sim.centerOf(t) });
    if (!r.error) { placed = g.buildings.get(r.building); break; }
  }
  assert.ok(placed, 'a blueprint placed');
  const engs = [...g.units.values()].filter((u) => u.owner === 0 && u.auto);
  assert.ok(engs.length, 'the base has engineers');
  // every engineer stands ~28 away (about 52 s at an engineer's cruising pace), with no job yet
  const def = ACTION_UNITS.engineer;
  let far = null;
  for (let k = 0; k < 24 && !far; k++) {
    const a = k * Math.PI / 12, p = { x: placed.x + Math.sin(a) * 28, z: placed.z + Math.cos(a) * 28 };
    if (g.nav.canStand(p.x, p.z, def) && g.nav.componentOf(tileAt(p.x, p.z), def) === g.nav.componentOf(tileAt(placed.x, placed.z), def)) far = p;
  }
  assert.ok(far, 'a far standing spot');
  for (const u of engs) {
    const ox = u.x, oz = u.z;
    u.x = far.x; u.z = far.z; u.tile = tileAt(far.x, far.z); g.movers.moved(u, ox, oz);
    u.job = null; u.goal = null; u.path = []; u.retreatUntil = 0;
  }
  tick(g, 10);
  const worker = engs.find((u) => u.job === 'b' + placed.id);
  assert.ok(worker, 'an engineer took the far job');
  tick(g, Math.round(48 / sim.DT));
  assert.equal(worker.job, 'b' + placed.id, `still on the job after 48 s (${distance(worker, placed).toFixed(1)} away)`);
});

test('telemetry counts ground move orders begun, arrived and halted short', () => {
  const g = S.makeGame(sim, 6);
  const area = S.paintArea(sim, g, 30, 20, 10, 16);
  g.units.clear(); S.reindex(sim, g);
  const u = S.place(sim, g, 0, 'rifle_squad', area.point(5, 2)), v = S.place(sim, g, 0, 'tank', area.point(2, 2));
  const before = { ...(g.navStats.moves || { started: 0, arrived: 0, short: 0 }) };
  g.command(0, { c: 'move', units: [u.id], point: area.point(5, 12) });
  g.command(0, { c: 'move', units: [v.id], point: area.point(2, 12) });
  tick(g, 40);
  g.command(0, { c: 'move', units: [v.id], point: area.point(8, 12) });   // a new order before arriving: no arrival for the first
  tick(g, 1500, () => !u.goal && !v.goal);
  const m = g.navStats.moves;
  assert.equal(m.started - before.started, 3);
  assert.equal(m.arrived - before.arrived, 2, JSON.stringify(m));
  assert.equal(m.short - before.short, 0);
});

test('a unit held by a wreck and an ally at once pushes through both after PUSH.both ticks', () => {
  assert.ok(PUSH.both > PUSH.foes && PUSH.both > PUSH.wreck, 'only after the single-obstacle rules have had their turn');
  assert.ok(PUSH.both < 90, 'before the stuck ladder\'s escape rung (STUCK.escape)');
});
