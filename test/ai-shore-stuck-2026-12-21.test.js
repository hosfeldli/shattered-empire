// Shore-stuck regression (2026-12-21, lane shorestuck). The user's 0.11.0 match on Stepping Stones: "the AI grouped all
// of their troops on the shore and they appeared to be stuck". The enemy AI at Shellhaven launched Final Assault after
// Final Assault (telemetry: every operation ended "withdrew", launched: false) while its army stood by its home shore.
// Cause: the late approach march (actionAIOps.approachMarch) put each bound's waypoint on the straight line from the army
// to the objective. Over the sea that point had no land within 3, the force kept no waypoint, gave no order, the body
// never closed in and so never asked for a new waypoint. The bounds now follow the ground route (routeAlong/pointAlong).
// SE_SIM=dir runs the checks against another copy of server/sim (a before snapshot fails the march check).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';

const SIM = process.env.SE_SIM ? pathToFileURL(process.env.SE_SIM.replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const probe = `
const { parentPort, workerData } = await import('node:worker_threads');
globalThis.SE_MAP_SIZE = 104; globalThis.SE_WRAP = false;
const { ActionGame } = await import(workerData.sim + 'actionGame.js');
const { ACTION_UNITS } = await import(workerData.sim + 'actionDefinitions.js');
const { tileAt, distance } = await import(workerData.sim + 'actionNavigation.js');
const ops = await import(workerData.sim + 'actionAIOps.js');
const g = new ActionGame({ id: 'shore', seed: 660660955, map: 'stepping_stones',
  slots: Array.from({ length: 4 }, () => ({ human: false, difficulty: 'adaptive', personality: 'builder' })) });
g.tick();
const site = (name) => g.sites.find((s) => s.name === name);
const home = site('Shellhaven'), cause = site('Causeway Isle');
const out = {};
// 1. the helpers: a staging point 38 % of the way to Causeway Isle stands on ground the army can reach; the old
//    straight-line point lies in the sea
if (ops.routeStaging) {
  const st = ops.routeStaging(g, {}, home, cause, .38), tank = ACTION_UNITS.tank;
  const t = tileAt(st.x, st.z);
  out.stagingSame = g.nav.componentOf(t, tank) === g.nav.componentOf(tileAt(home.x, home.z), tank);
}
const line = g.lerpPoint(home, cause, .38);
out.lineLand = !!g.nav.nearest(line, ACTION_UNITS.rifle_squad, 1);
// 2. the march: civ 2 (Shellhaven) on a Final Assault against Causeway Isle with 24 troops standing at home. The planner
//    is switched off (runAI), so only runOperation gives orders; 120 s later the body must be well on its way.
g.runAI = () => {};
const civ = g.civs[2], p = civ.aiPlan;
for (const u of [...g.units.values()]) if (u.owner === 2) g.units.delete(u.id);
const types = ['rifle_squad', 'rifle_squad', 'rifle_squad', 'tank', 'armored_car', 'anti_armor'];
const owned = [];
for (let i = 0; i < 24; i++) { const u = g.spawn(civ, types[i % types.length], home, 3.2); if (u) owned.push(u); }
Object.assign(p, { state: 'Final Assault', target: cause.id, since: g.time, op: null, lastOp: null, progressAt: g.time });
const target = { ...cause, hq: 1 };
// how far the members have come (the vehicles' way from Shellhaven first runs north along its island, nearly square to
// the line to the objective, so the straight-line distance says little about the march)
const from = new Map(owned.map((u) => [u.id, { x: u.x, z: u.z }]));
const median = () => { const d = owned.filter((u) => u.hp > 0).map((u) => distance(u, from.get(u.id))).sort((a, b) => a - b); return d[d.length >> 1]; };
out.start = median();
let idleMax = 0;
for (let s = 0; s < 120; s++) {
  ops.runOperation(g, civ, p, owned.filter((u) => u.hp > 0), [], home, target);
  for (let k = 0; k < 10; k++) { g.tick(); g.outbox.length = 0; }
  if (s > 20) idleMax = Math.max(idleMax, owned.filter((u) => u.hp > 0 && !u.goal).length);
}
out.end = median();
out.wps = (p.op?.forces || []).filter((f) => f.wp).map((f) => g.nav.componentOf(tileAt(f.wp.x, f.wp.z), ACTION_UNITS.tank) === g.nav.componentOf(tileAt(home.x, home.z), ACTION_UNITS.tank));
out.idle = idleMax; out.n = owned.length; out.time = g.time; out.moved = owned.map((u) => Math.round(distance(u, from.get(u.id)))).join(" ");
parentPort.postMessage(out);
`;
const run = () => new Promise((resolve, reject) => {
  const worker = new Worker(probe, { eval: true, type: 'module', workerData: { sim: SIM } });
  worker.once('message', (m) => { resolve(m); worker.terminate(); });
  worker.once('error', reject);
});

test('a late operation across the Stepping Stones sea marches along its ground route instead of idling on the shore', async () => {
  const r = await run();
  assert.equal(r.lineLand, false, 'the straight-line staging point lies in the sea (the condition the fix is about)');
  assert.equal(r.stagingSame, true, 'the route staging point stands on ground the army can reach');
  assert.ok(r.wps.length >= 1 && r.wps.every(Boolean), `the march has waypoints, all reachable by its vehicles (${r.wps})`);
  assert.ok(r.end > 25, `the body marched off along its route (median member moved ${r.end.toFixed(1)} by ${r.time} s: ${r.moved})`);
  assert.ok(r.idle < r.n * .5, `most of the force keeps orders (${r.idle} of ${r.n} idle at worst)`);
});
