// fb/forestdrive (2026-12-29): heavy hulls push through forest (slower), fell the trees in their way (a lane infantry and
// other vehicles follow), and traffic wears tracks that become dirt roads; all server-authoritative (server/sim/forestDrive.js).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { centerOf, distance, OPEN_COST } = await import('../server/sim/actionNavigation.js');
const { battlefieldStep, serializeBattlefield, restoreBattlefield } = await import('../server/sim/battlefield.js');
const { FELL_STRENGTH, FOREST_DRIVE, HEAVY_HULLS, notePassage, RUTS, TRACK, trackCost } = await import('../server/sim/forestDrive.js');
const { GROUND_PACE } = await import('../server/sim/actionOrders.js');
const { T, N } = await import('../server/sim/constants.js');
const { NB } = await import('../server/sim/hex.js');
const { deltaEncoder } = await import('../server/delta.js');

const create = (id) => new ActionGame({ id, seed: 7, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const run = (g, n) => { for (let i = 0; i < n; i++) { g.tick(); g.outbox.length = 0; } };
const nbOf = (t, d) => NB[t * 6 + d];

/** A straight line of hexes: one open land hex, then `len` forest hexes (no roads), then another open land hex. */
function forestRun(g, len = 4, wantDense = false) {
  const w = g.world;
  for (let t = 0; t < N; t++) for (let d = 0; d < 6; d++) {
    const seq = [t]; let c = t;
    for (let k = 0; k <= len; k++) { c = nbOf(c, d); if (c < 0) break; seq.push(c); }
    if (seq.length !== len + 2) continue;
    const inner = seq.slice(1, len + 1);
    if (!inner.every((x) => w.terr[x] === T.FOREST && !w.road[x])) continue;
    if (wantDense && !inner.some((x) => w.dense?.[x])) continue;
    const ends = [seq[0], seq[len + 1]];
    if (!ends.every((x) => [T.GRASS, T.PLAINS, T.DESERT, T.TUNDRA, T.ASH].includes(w.terr[x]) && !w.road[x])) continue;
    return seq;
  }
  return null;
}

/** Drive unit u to p; returns the mean step length (per tick) while inside forest hexes and outside them. */
function drive(g, u, p, max = 1500) {
  g.command(u.owner, { c: 'move', units: [u.id], point: p });
  const s = { forest: 0, nf: 0, open: 0, no: 0 };
  for (let i = 0; i < max && distance(u, p) > .25; i++) {
    const x = u.x, z = u.z, inForest = g.world.terr[u.tile] === T.FOREST;
    run(g, 1);
    const v = Math.hypot(u.x - x, u.z - z);
    if (v < 1e-4) continue;
    if (inForest) { s.forest += v; s.nf++; } else { s.open += v; s.no++; }
  }
  return { forest: s.nf ? s.forest / s.nf : 0, open: s.no ? s.open / s.no : 0, arrived: distance(u, p) <= .25 };
}

test('the large vehicles are heavy hulls; light vehicles and infantry are not', () => {
  for (const k of HEAVY_HULLS) assert.equal(ACTION_UNITS[k].heavyHull, true, k);
  for (const k of ['scout_buggy', 'technical', 'armored_car', 'exo_infantry', 'rifle_squad']) assert.ok(!ACTION_UNITS[k].heavyHull, k);
  assert.equal(FOREST_DRIVE.pace, .6);
  for (const k of HEAVY_HULLS) assert.equal(ACTION_UNITS[k].fellStrength, FELL_STRENGTH[k], k);
});

test('a tank pushes through standing forest at 0.6 of its open pace; a light vehicle keeps the old 0.8 floor', () => {
  const g = create('fd-pace');
  g.units.clear();
  const line = forestRun(g, 4);
  assert.ok(line, 'the map has a straight forest run');
  const tank = g.spawn(g.civs[0], 'tank', centerOf(line[0]), .05);
  const t = drive(g, tank, centerOf(line[line.length - 1]));
  assert.ok(t.arrived, 'the tank drove through');
  const cruise = ACTION_UNITS.tank.speed * GROUND_PACE / 10;   // world units a tick on open ground
  assert.ok(Math.abs(t.forest / cruise - FOREST_DRIVE.pace) < .06, `tank forest pace ${(t.forest / cruise).toFixed(3)} of open`);
  g.units.delete(tank.id);
  // a light vehicle on a fresh line (no lane): unchanged 0.8
  const g2 = create('fd-pace2'); g2.units.clear();
  const car = g2.spawn(g2.civs[0], 'armored_car', centerOf(line[0]), .05);
  const c = drive(g2, car, centerOf(line[line.length - 1]));
  const carCruise = ACTION_UNITS.armored_car.speed * GROUND_PACE / 10;
  assert.ok(c.arrived);
  assert.ok(Math.abs(c.forest / carCruise - .8) < .06, `armoured car forest pace ${(c.forest / carCruise).toFixed(3)}`);
  // the armoured car fells nothing and wears no track into the wood (light vehicles slip between the trees)
  assert.ok(line.slice(1, -1).every((t) => !g2.trackMask[t]), 'no lane from a light vehicle');
  // a lighter hull shoves slower than a tank (mech infantry: strength .7)
  const g3 = create('fd-pace3'); g3.units.clear();
  const ifv = g3.spawn(g3.civs[0], 'mech_infantry', centerOf(line[0]), .05);
  const m = drive(g3, ifv, centerOf(line[line.length - 1]));
  const ifvCruise = ACTION_UNITS.mech_infantry.speed * GROUND_PACE / 10;
  assert.ok(m.arrived && m.forest / ifvCruise < t.forest / cruise - .02, `mech infantry ${(m.forest / ifvCruise).toFixed(3)} below the tank ${(t.forest / cruise).toFixed(3)}`);
});

test('a heavy hull fells a lane: it counts after RUTS.settle s, opens a dense core to infantry, and others drive it faster', () => {
  const g = create('fd-lane');
  g.units.clear();
  const line = forestRun(g, 4, true);
  assert.ok(line);
  const inner = line.slice(1, -1);
  const wasDense = inner.filter((t) => g.world.dense?.[t]);
  const squad = ACTION_UNITS.rifle_squad;
  const intoDense = wasDense.map((t) => g.nav.stepCost(line[line.indexOf(t) - 1], t, squad));
  assert.ok(intoDense.every((c) => c === Infinity), 'infantry cannot step into the dense core before');
  const tank = g.spawn(g.civs[0], 'tank', centerOf(line[0]), .05);
  assert.ok(drive(g, tank, centerOf(line[line.length - 1])).arrived);
  run(g, Math.ceil(RUTS.settle * 10) + 25);   // settle, then the 1 Hz step applies the forest effects
  for (const t of inner) assert.ok(g.trackLvl[t] >= 1, `hex ${t} has a felled lane`);
  for (const t of wasDense) assert.equal(g.world.dense[t], 0, 'the felled lane opened the dense core');
  for (const t of inner) assert.equal(g.world.terr[t], T.FOREST, 'one lane does not clear the wood');
  // infantry may now stand in the formerly dense hexes
  for (const t of wasDense) assert.ok(Number.isFinite(g.nav.stepCost(line[line.indexOf(t) - 1], t, squad)), 'infantry route through the lane now');
  // a second tank follows the lane faster than the first pushed through
  const tank2 = g.spawn(g.civs[0], 'tank', centerOf(line[0]), .05);
  g.units.delete(tank.id);
  const t2 = drive(g, tank2, centerOf(line[line.length - 1]));
  const cruise = ACTION_UNITS.tank.speed * GROUND_PACE / 10;
  assert.ok(t2.forest / cruise > FOREST_DRIVE.pace + .05, `the lane is faster (${(t2.forest / cruise).toFixed(3)})`);
});

test('traffic wears an edge up to a dirt road (heavy 1, light .35, infantry 0); unused it decays back', () => {
  const g = create('fd-wear');
  g.units.clear();
  const line = forestRun(g, 2);
  const [a, b] = line;   // open -> forest
  const tank = ACTION_UNITS.tank, car = ACTION_UNITS.armored_car, squad = ACTION_UNITS.rifle_squad;
  for (let i = 0; i < 20; i++) notePassage(g, a, b, squad);
  assert.equal(g.ruts.size, 0, 'infantry wear nothing');
  for (let i = 0; i < 2; i++) notePassage(g, a, b, car);
  assert.equal(g.trackLvl[a], 0, 'two light passes: below a trail');
  const levels = [];
  for (let i = 0; i < RUTS.levels[2]; i++) { notePassage(g, a, b, tank); levels.push(g.trackLvl[a]); }
  assert.ok(levels.includes(1) && levels.includes(2) && levels.at(-1) === 3, 'trail, track, dirt road');
  assert.equal(g.trackLvl[b], 3, 'both ends of the edge');
  // the track helps vehicles below a built dirt road (+19 %), and smooths rough ground for everyone
  const dirtRoadCost = .84;
  const forest = 1 / FOREST_DRIVE.pace;
  assert.ok(trackCost(forest, 1, 3, true) > dirtRoadCost);
  assert.ok(trackCost(forest, 1, 3, true) < 1);
  assert.equal(trackCost(1, 1, 3, true), 1, 'on open ground a track is only drawn (no route change)');
  assert.equal(trackCost(1.13, 1, 3, false), 1 + .13 * TRACK.rough[3]);
  const c3 = g.nav.cost(b, centerOf(b).x, centerOf(b).z, tank) / OPEN_COST.tracked;
  assert.ok(c3 < 1, `a worn dirt road through forest is quicker than open ground for a hull (${c3.toFixed(3)})`);
  // no use: decays after RUTS.idle, a level at a time (hysteresis), and is dropped at zero
  const k = a < b ? a * N + b : b * N + a, r = g.ruts.get(k);
  g.time += RUTS.idle + 1;
  battlefieldStep(g, 1, { fieldPositions: false });
  assert.equal(g.trackLvl[a], 3, 'just below the threshold it holds (hysteresis)');
  const secsTo2 = (r.v - RUTS.levels[2] * RUTS.keep) / RUTS.decay;
  assert.ok(secsTo2 > 20 * 60, `a dirt road lasts over 20 minutes unused (${(secsTo2 / 60).toFixed(0)} min)`);
  for (let s = 0; s < 20000 && g.ruts.has(k); s += 50) { g.time += 50; battlefieldStep(g, 50, { fieldPositions: false }); }
  assert.ok(!g.ruts.has(k), 'worn away');
  assert.equal(g.trackLvl[a], 0);
});

test('traffic every way drives a forest hex bare; a single through-road keeps its wood', () => {
  const g = create('fd-clear');
  const w = g.world;
  let hub = -1;
  for (let t = 0; t < N && hub < 0; t++) if (w.terr[t] === T.FOREST && !w.road[t] && [0, 1, 2, 3, 4, 5].every((d) => nbOf(t, d) >= 0 && w.terr[nbOf(t, d)] > 1 && !w.road[nbOf(t, d)])) hub = t;
  assert.ok(hub >= 0);
  const tank = ACTION_UNITS.tank;
  for (let i = 0; i < RUTS.levels[2]; i++) { notePassage(g, nbOf(hub, 0), hub, tank); notePassage(g, hub, nbOf(hub, 3), tank); }
  battlefieldStep(g, 1, { fieldPositions: false });
  assert.equal(w.terr[hub], T.FOREST, 'a through-road: the trees beside it stand');
  for (let i = 0; i < RUTS.levels[2]; i++) notePassage(g, nbOf(hub, 1), hub, tank);
  battlefieldStep(g, 1, { fieldPositions: false });
  assert.equal(w.terr[hub], T.GRASS, 'three dirt roads meeting: the hex is driven bare');
});

test('routes go through a forest only when it is worth it, and prefer the felled lane', () => {
  const g = create('fd-route');
  const line = forestRun(g, 4);
  const def = ACTION_UNITS.tank;
  const step = (t, n) => g.nav.stepCost(t, n, def);
  const before = step(line[1], line[2]);
  for (let i = 0; i < RUTS.levels[2]; i++) for (let k = 0; k < line.length - 1; k++) notePassage(g, line[k], line[k + 1], def);
  run(g, 40);   // the batched navigation invalidation (FOREST_CLEAR.navEvery)
  const after = step(line[1], line[2]);
  assert.ok(after < before * .7, `the worn lane is cheaper to route through (${before.toFixed(2)} -> ${after.toFixed(2)})`);
});

test('the snapshot carries worn hexes as compact rows; the keyed delta sends changed hexes only', () => {
  const g = create('fd-snap');
  const line = forestRun(g, 4);
  const civ = g.civs[0];
  const tank = ACTION_UNITS.tank;
  for (let k = 0; k < line.length - 1; k++) for (let i = 0; i < RUTS.levels[1]; i++) notePassage(g, line[k], line[k + 1], tank);
  const vis = new Uint8Array(N).fill(1);
  const snap = g.econSnapshot(civ, { god: true, vis, explored: vis });
  const tk = snap.bf.tk;
  assert.equal(tk.length, line.length, 'one row per worn hex');
  for (const [t, mask] of tk) { assert.ok(line.includes(t)); assert.ok(mask > 0 && mask < 4096); }
  assert.ok(JSON.stringify(tk).length < 20 * tk.length, 'about a dozen bytes a hex');
  // keyed delta: an unchanged battlefield sends nothing; one more worn edge sends only its two hexes
  const enc = deltaEncoder(50, 10, { keyed: true });
  const msg = (bf) => ({ t: 's', units: [], econ: {}, bf });
  enc(msg(snap.bf));
  const same = enc(msg(g.econSnapshot(civ, { god: true, vis, explored: vis }).bf));
  assert.ok(!same.bfd?.u?.tk, 'nothing changed: no rows');
  const x = nbOf(line[2], (() => { for (let d = 0; d < 6; d++) { const n = nbOf(line[2], d); if (n >= 0 && !line.includes(n) && g.world.terr[n] > 1) return d; } return 0; })());
  for (let i = 0; i < RUTS.levels[1]; i++) notePassage(g, line[2], x, tank);
  const d = enc(msg(g.econSnapshot(civ, { god: true, vis, explored: vis }).bf));
  assert.equal(d.bfd.u.tk.length, 2, 'only the two hexes of the new edge');
});

test('ruts persist through a save', () => {
  const g = create('fd-save');
  const line = forestRun(g, 2);
  for (let i = 0; i < RUTS.levels[1]; i++) notePassage(g, line[0], line[1], ACTION_UNITS.tank);
  const data = JSON.parse(JSON.stringify(serializeBattlefield(g)));
  const lvl = g.trackLvl[line[0]], mask = g.trackMask[line[1]];
  restoreBattlefield(g, data);
  assert.equal(g.trackLvl[line[0]], lvl);
  assert.equal(g.trackMask[line[1]], mask);
});

test('traffic wears no tracks across a base or city: only up to its edge', () => {
  const g = create('fd-paved');
  battlefieldStep(g, 1, { fieldPositions: false });   // marks the paved ground
  const hq = g.sites.find((s) => s.hq), w = g.world;
  const a = hq.tile, b = [0, 1, 2, 3, 4, 5].map((d) => nbOf(a, d)).find((n) => n >= 0 && g.trackPaved[n]);
  assert.ok(g.trackPaved[a] && b >= 0, 'the HQ hex and a neighbour are base ground');
  for (let i = 0; i < RUTS.levels[2]; i++) notePassage(g, a, b, ACTION_UNITS.tank);
  assert.equal(g.trackMask[a], 0, 'no track across the pavement');
  // from the base's last hex out into open country: a track forms
  let edge = -1, out = -1;
  for (let t = 0; t < N && out < 0; t++) if (g.trackPaved[t]) for (let d = 0; d < 6; d++) { const n = nbOf(t, d); if (n >= 0 && !g.trackPaved[n] && w.terr[n] > 1 && w.terr[n] !== T.FOREST && !w.road[n] && !w.road[t] && !w.lake[n]) { edge = t; out = n; break; } }
  assert.ok(out >= 0);
  for (let i = 0; i < RUTS.levels[1]; i++) notePassage(g, edge, out, ACTION_UNITS.tank);
  assert.equal(g.trackLvl[out], 2);
});
