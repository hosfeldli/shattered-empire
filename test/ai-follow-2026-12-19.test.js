// AI follow-up pass (2026-12-19, after the behaviour pass: "fun and balanced with no weird behavior"). Locks in:
//  - a wheeled vehicle parked nose-in against a wall (here the headquarters' court, where technicals and scout buggies
//    come out and where idle units gather) backs out and turns instead of pressing into the wall for 30 s or more;
//  - expansion troops muster and leave for the new site as one batch instead of walking there one at a time.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { distance, tileAt } = await import('../server/sim/actionNavigation.js');
const { moveGroup } = await import('../server/sim/actionOrders.js');
const { _behaviour } = await import('../server/sim/actionAI.js');
const { TICK_HZ } = await import('../server/sim/constants.js');

const create = (seed) => new ActionGame({ id: 'follow-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const run = (g, seconds) => { for (let i = 0; i < seconds * TICK_HZ; i++) { g.tick(); g.outbox.length = 0; } };
function put(g, u, q) {
  const ox = u.x, oz = u.z;
  u.x = q.x; u.z = q.z; u.tile = tileAt(q.x, q.z); g.movers.moved(u, ox, oz);
  u.goal = null; u.path = [];
}

for (const seed of [3, 7]) {
  test(`a technical nosed into the headquarters' back wall backs out and drives off (seed ${seed})`, () => {
    const g = create(seed);
    const civ = g.civs[0], hq = [...g.buildings.values()].find((b) => b.owner === civ.id && b.type === 'town');
    const u = g.spawn(civ, 'technical', hq, 1.4);
    // a hair in front of the headquarters, facing it; its order lies the other way, out of the court (fb/citywalls3:
    // the courtyard inside the headquarters is solid now, so it noses into the outline's edge instead; 2026-12-30: the first
    // place it can stand on that side, whatever the size of the headquarters)
    const reach = hq.radius + ACTION_UNITS.technical.radius;
    let out = .3; while (out < reach + .05 && !g.nav.canStand(g.buildingPoint(hq, 0, out).x, g.buildingPoint(hq, 0, out).z, ACTION_UNITS.technical)) out += .01;
    assert.ok(out > .5 && out < reach + .05, `it stands right at the wall (${out.toFixed(2)} from the centre)`);
    put(g, u, g.buildingPoint(hq, 0, out));
    u.yaw = (hq.yaw || 0) + Math.PI;
    assert.ok(g.nav.canStand(u.x, u.z, ACTION_UNITS.technical), 'it stands there');
    const to = g.nav.nearest(g.buildingPoint(hq, 0, 5), ACTION_UNITS.technical, 2);
    assert.ok(!moveGroup(g, [u], to, { mode: 'move' }).error, 'the order is given');
    const start = { x: u.x, z: u.z };
    let t = 0;
    while (t < 12 * TICK_HZ && distance(u, start) < 1.5) { g.tick(); g.outbox.length = 0; t++; }
    assert.ok(distance(u, start) >= 1.5, `it left the court (moved ${distance(u, start).toFixed(2)} in 12 s; it used to stay wedged for 30 s and more)`);
  });
}

test('expansion troops muster and leave for the new site together, not one at a time', () => {
  const g = create(5);
  const civ = g.civs[0], home = g.sites.find((s) => s.owner === civ.id && s.hq);
  const { marchTogether, MARCH } = _behaviour;
  const site = g.sites.filter((s) => !s.hq && s.owner < 0 && s.slots).sort((a, b) => distance(b, home) - distance(a, home))[0];
  assert.ok(distance(site, home) > MARCH.home, 'a site well away from home');
  // six squads spread over the base, as an expansion group drafted from the factories and the gates
  const group = [];
  for (let i = 0; i < 6; i++) {
    const u = g.spawn(civ, i % 2 ? 'anti_armor' : 'rifle_squad', home, 1.4 + (i % 3) * 1.3);
    u.lastCombat = -999; group.push(u);
  }
  const p = { since: g.time, progressAt: g.time, target: site.id, state: 'Expanding' };
  let there = marchTogether(g, civ, p, group, site, [home]);
  assert.equal(there.length, 0, 'nobody is handed to the capture while the group is still at home');
  const m = p.march;
  assert.ok(m && !m.off, 'a march is planned');
  const muster = { x: m.x, z: m.z };
  assert.ok(distance(muster, home) < MARCH.lead + 2.5, 'the muster point is at the edge of the base');
  assert.ok(distance(muster, site) < distance(home, site), 'on the side facing the site');
  // nobody sets off for the site on their own while the batch gathers
  let launched = null;
  for (let s = 0; s < 60 && !launched; s += 2) {
    run(g, 2);
    for (const u of group) if (!m.sent.includes(u.id) && u.goal) assert.ok(distance(u.goal, muster) < MARCH.muster + 1.5, `#${u.id} heads for the muster, not the site`);
    there = marchTogether(g, civ, p, group, site, [home]);
    if (m.sent.length) launched = m.sent.slice();
    assert.ok(progressKept(g, p), 'the expansion is not timed out while it musters');
  }
  assert.ok(launched, 'the batch left within a minute');
  assert.ok(launched.length >= Math.ceil(group.length * MARCH.ready), `most of the group left together (${launched.length} of ${group.length})`);
  // they travel as one: after a while on the road, the batch is still close together
  run(g, 20);
  const going = group.filter((u) => launched.includes(u.id));
  const spread = Math.max(...going.map((u) => Math.max(...going.map((v) => distance(u, v)))));
  assert.ok(going.every((u) => u.goal && distance(u.goal, site) < site.radius + 4), 'all of the batch is bound for the site');
  assert.ok(spread < 7, `the batch keeps together on the road (spread ${spread.toFixed(1)})`);
});

// the plan's progress clock was kept (planActionAI drops an objective after 85 s without progress)
function progressKept(g, p) { return g.time - p.progressAt < 60; }
