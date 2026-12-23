// Wildfire (feedback pass 2026-12-18, R1 / R4 / R5 / R15; docs/feedback/2026-12-18/PLAN.md Workstream A).
//
// Fuel and heat: a FOREST hex holds fuel (seconds of burning at full blaze: more in dense forest, less in damp ground or
// in young regrowth). Combat in a forest hex adds heat to it (explosions through battlefield.addCrater, flamethrower
// volleys, burning wrecks and buildings, a strategic burst); heat cools a little every second. A hex whose heat passes
// its ignition point (FIRE.ignite, varied per hex by a hash so the front is ragged) catches. A burning hex grows to a
// full blaze over a few seconds, burns its fuel down and heats its forest neighbours, much more downwind than upwind
// (weather.js prevailing wind), so a fire rolls across the land with the wind. Rain douses it: under heavy rain it stops
// spreading and burns out fast. When its fuel is gone the hex burns out: its trees are gone (battlefield.clearForest:
// GRASS, open to infantry, re-navigated) and it is left as burnt ground that recovers through four stages
//   ash (1) -> scrub (2) -> young forest (3, FOREST again, open) -> forest (record dropped, dense restored)
// over FIRE.ash / scrub / young seconds times battlefield.RECOVERY_SCALE (R52: 8x). Only hexes that were forest grow
// back into forest; a hex someone has built on meanwhile keeps its grass.
//
// Fire and troops (R5): a ground unit in a burning hex takes FIRE.dps of its max HP a second but fire alone never takes
// it below FIRE.hpFloor of its max HP; it moves at FIRE.pace (actionOrders.unitMotion), and route searches weigh a
// burning hex FIRE.avoid times (actionNavigation, infantry; FIRE.avoidVehicle for vehicles).
//
// Cheap queries for other systems: `isBurning(g, t)` (one byte read: g.fireMask, a Uint8Array(N), 1 while hex t burns;
// the Blight's fusion test reads it) and `burntStage(g, t)`.
//
// Strategic bursts (R4 / R15): shockwave.blastForest no longer clears the forest at once. It hands the hexes its
// height-aware front reaches to startShockFront; the front then rolls outward (radius = far * sqrt(age / dur), the same
// law the client's EffectsRenderer.TerrainShock draws) and, as it passes each hex: inside SHOCK.core the ground is burnt
// (ash, any land) and its forest flattened; beyond, forest it knocks down is flattened and its fallen timber may catch,
// and standing forest is heated by the energy the front carries (so the blast starts fires out to its reach). Fallen
// timber records the direction away from ground zero, so the client lays the logs pointing outward.
//
// Bounded, deterministic work: no full-map scans. The step visits the burning frontier (g.wildfire.burn, at most
// FIRE.maxBurning), the heated hexes (at most FIRE.maxHeat) and, every FIRE.recoverEvery calls, the burnt records.
// No randomness (hashes of the hex only), no allocation in steady state (reused scratch arrays).
import { N, T, UNITS, isWater } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { NB } from './hex.js';
import { TILE_X, TILE_Z, dxBetween } from './actionNavigation.js';
import { addScorch, addSmoke, clearForest, RECOVERY_SCALE } from './battlefield.js';

export const FIRE = Object.freeze({
  ignite: 10,             // heat at which a forest hex catches (x .75 .. 1.25 per hex)
  // 2026-12-19 (visfix: 10 lit hexes crossed a whole forest in ~40 s, ~4 s a hex). A forest fire now creeps: in a
  // moderate wind (.45) the front gains a hex downwind every ~20 s, ~35-40 s across the wind, and stalls upwind; in a
  // calm it creeps every way at ~30 s a hex (a lone burning hex takes about a minute to light a neighbour) and the
  // ignition spread leaves the front ragged; a gale (1) drives it at ~12 s a hex. A hex heated by several burning
  // neighbours gains less than their sum (spreadCrowd), so a wide front does not race ahead of a lone flame.
  // Each hex burns longer (~1-2.5 min), so the burning band stays 3-5 hexes deep: still a wall against the Mire.
  // Slower cooling keeps a slow front alive (heat builds over tens of seconds).
  cool: .02, coolFlat: .01, // share of stored heat lost per second, and a flat loss
  fuelForest: 80, fuelDense: 120, fuelYoung: .5, fuelFallen: .75,   // seconds at full blaze; young regrowth and fallen timber burn shorter
  ramp: .12,              // blaze growth per second (a fresh fire takes ~7 s to reach full)
  spread: .36,            // heat a second a full blaze gives each forest neighbour (was 1.7)
  spreadCrowd: .5,        // k burning neighbours give a hex their heat / (1 + spreadCrowd * (k - 1))
  wind: 1.5,              // downwind bias: x (1 + wind * strength * cos(angle to the wind)), never below windFloor
  windFloor: .12,
  rainSlow: .15, rainStop: .5,   // regional rain where spread starts to slow / stops
  rainDouse: 3,           // extra fuel burnt a second per unit of rain (heavy rain puts a fire out)
  maxBurning: 1800, maxHeat: 4000,
  // combat heat (added to a forest hex): per crater depth by class, a flamethrower volley, a burning wreck / building per second
  // units and effects 2026-12-23 ("not so much fire, that's not how explosives work"): high explosive rarely lights a
  // forest (was 2.2 / 3.2 / 5 / 5, so a barrage set every stand it touched alight); flamers, burning wrecks and buildings
  // and the strategic warhead keep theirs
  crater: { mortar: .5, shell: .75, bomb: 1.6, missile: 1.2, strategic: 30 }, flamer: 3.5, wreck: .7, building: .9,
  // R5: troops in fire (2026-12-19, the user's decision: keep the 20 % floor, bite a little harder: dps .025 -> .035,
  // pace .6 -> .5; the Mire treats burning ground as a near-wall that burns the front pressing into it, mire.js)
  dps: .035, hpFloor: .2, pace: .5, avoid: 4, avoidVehicle: 2,
  // burnt ground stages (seconds before RECOVERY_SCALE): ash until `ash`, scrub until `scrub`, young forest until `young`.
  // 2026-12-19 (the user's decision: "6 minutes faster"): 60 / 150 / 270 (8 / 20 / 36 game minutes at x8) ->
  // 50 / 125 / 225 (6:40 / 16:40 / 30:00), every stage shortened in proportion
  ash: 50, scrub: 125, young: 225, recoverEvery: 5,
  // R15: strategic shock front
  coreBurn: true, frontIgnite: [.06, .45], frontHeat: 14,
});

/** One wildfire state per game (battlefield.bfInit). */
export function wildfireInit() {
  return { burn: new Map(), heat: new Map(), burnt: new Map(), fronts: [], ver: 0, rc: 0 };
}

/** Is hex t burning right now? One byte read (safe to call per unit per tick). */
export const isBurning = (g, t) => !!(g.fireMask && t >= 0 && g.fireMask[t]);

/** The burnt-ground stage of hex t: 0 none, 1 ash, 2 scrub, 3 young forest. */
export function burntStage(g, t) {
  const r = g.wildfire?.burnt.get(t);
  return r ? stageOf(g, r) : 0;
}

function stageOf(g, r) {
  const k = RECOVERY_SCALE, age = (g.time - r.at) + (r.sc ? 0 : FIRE.ash * k);   // felled but unburnt timber starts as scrub
  return age < FIRE.ash * k ? 1 : age < FIRE.scrub * k ? 2 : age < FIRE.young * k ? 3 : 4;
}

/** Deterministic per-hex value in [0, 1) (shockwave.treeRoll's mix; never the game RNG). */
function roll(t, salt) {
  let h = Math.imul(t ^ 0x9e3779b9, 0x85ebca6b) ^ Math.imul(salt | 0, 0xc2b2ae35);
  h ^= h >>> 13; h = Math.imul(h, 0x27d4eb2f); h ^= h >>> 16;
  return (h >>> 0) / 4294967296;
}
const igniteAt = (t) => FIRE.ignite * (.75 + .5 * roll(t, 7));
const mask = (g) => g.fireMask ??= new Uint8Array(N);

/** Seconds of fuel hex t holds now (0: nothing to burn). */
export function fuelOf(g, t) {
  const w = g.world;
  if (t < 0 || w.terr[t] !== T.FOREST) return 0;
  let f = w.dense?.[t] ? FIRE.fuelDense : FIRE.fuelForest;
  const r = g.wildfire?.burnt.get(t);
  if (r) f *= FIRE.fuelYoung;                                         // regrowth burns lighter
  return f * (1.25 - Math.min(1, Math.max(0, w.moist[t])) * .5);     // damp forest holds less that will burn
}

/** Add combat heat to hex t (forest only; ignites it past its ignition point). Cheap for any other hex. */
export function addFireHeat(g, t, v) {
  const wf = g.wildfire;
  if (!wf || !(v > 0) || t < 0 || g.world.terr[t] !== T.FOREST || wf.burn.has(t)) return;
  let h = wf.heat.get(t);
  if (h === undefined) { if (wf.heat.size >= FIRE.maxHeat) return; h = 0; }
  h += v;
  if (h >= igniteAt(t)) { wf.heat.delete(t); igniteTile(g, t); return; }
  wf.heat.set(t, h);
}

/** Heat from a crater of class cls and depth on hex t (battlefield.addCrater). */
export function craterHeat(g, t, depth, cls) {
  if (g.world.terr[t] !== T.FOREST) return;
  addFireHeat(g, t, (FIRE.crater[cls] ?? 3) * depth);
}

/**
 * Set hex t alight. fuel: seconds to burn (default: its forest fuel). Fallen timber (a knocked-down hex, terr no longer
 * FOREST) passes its own fuel and the forest it was (wasForest, moist, dense) so it can regrow. Returns whether it caught.
 */
export function igniteTile(g, t, fuel = -1, was = null) {
  const wf = g.wildfire;
  if (!wf || t < 0 || wf.burn.has(t) || wf.burn.size >= FIRE.maxBurning) return false;
  const w = g.world;
  if (isWater(w.terr[t])) return false;
  const old = wf.burnt.get(t);
  if (old && !was && stageOf(g, old) < 3) return false;              // ash and scrub hold nothing to burn
  const f = fuel >= 0 ? fuel : fuelOf(g, t);
  if (!(f > 1)) return false;
  wf.burn.set(t, { f, f0: f, h: .15, at: g.time, m: was ? was.m : old ? old.m : w.moist[t], d: was ? was.d : old ? old.d : (w.dense?.[t] ? 1 : 0),
    wf: was ? was.wf : 1, dir: was ? was.dir : -1 });
  wf.heat.delete(t);
  mask(g)[t] = 1;
  wf.ver++; g.bfVer++;
  addSmoke(g, t, .5, 10);
  return true;
}

// a burning hex burns out: its forest is gone, the ground is left burnt
function burnOut(g, t) {
  const wf = g.wildfire, b = wf.burn.get(t);
  wf.burn.delete(t);
  mask(g)[t] = 0;
  clearForest(g, t);   // no-op unless still FOREST (fallen timber was cleared when the front passed)
  setBurnt(g, t, b.m, b.d, b.wf, b.dir, 1);
  addScorch(g, t, .6);
  wf.ver++; g.bfVer++;
}

/** Record hex t as burnt (sc 1) or felled (sc 0) ground, recovering from now; dir: fall direction 0..35 (10 deg steps) or -1. */
export function setBurnt(g, t, moist, dense, wasForest, dir = -1, sc = 1) {
  const wf = g.wildfire;
  const old = wf.burnt.get(t);
  // an older record keeps the forest it remembers (a regrowing hex burnt again still regrows to dense forest)
  const r = { st: 0, at: g.time, m: old ? old.m : moist, d: old ? old.d : dense, wf: old ? old.wf || wasForest : wasForest, dir: dir >= 0 ? dir : old?.dir ?? -1, sc: sc || old?.sc ? 1 : 0 };
  wf.burnt.set(t, r);
  wf.ver++; g.bfVer++;
}

const DONE = [], IGN = [], NEAR = [];

/** Called once a second from battlefieldStep. */
export function wildfireStep(g, dt) {
  const wf = g.wildfire;
  if (!wf) return;
  if (wf.fronts.length) frontsStep(g);
  // heat cools; small amounts are forgotten
  if (wf.heat.size) for (const [t, h] of wf.heat) {
    const v = h - (h * FIRE.cool + FIRE.coolFlat) * dt;
    if (v <= .05 || g.world.terr[t] !== T.FOREST) wf.heat.delete(t); else wf.heat.set(t, v);
  }
  if (wf.burn.size) burnStep(g, dt);
  if (++wf.rc >= FIRE.recoverEvery) { wf.rc = 0; if (wf.burnt.size) recoverStep(g); }
}

function burnStep(g, dt) {
  const wf = g.wildfire, w = g.world, wx = g.weather;
  const wa = wx ? wx.windA : 0, ws = wx ? Math.min(1, Math.max(0, wx.windS)) : 0;
  const wcx = Math.cos(wa), wcz = Math.sin(wa);
  DONE.length = 0; IGN.length = 0;
  const smokeTick = (g.tickN | 0) % 3 === 0, fm = mask(g);
  for (const [t, b] of wf.burn) {
    const rain = wx ? wx.rain[wx.cellOf(t)] : 0;
    b.f -= dt * (1 + rain * FIRE.rainDouse);
    if (b.f <= 0) { DONE.push(t); continue; }
    // grows to a full blaze, sinks as the last quarter of its fuel goes
    const left = b.f / b.f0, cap = left > .25 ? 1 : left / .25;
    b.h = Math.min(cap, b.h + FIRE.ramp * dt);
    addScorch(g, t, .015 * dt);
    if (smokeTick) addSmoke(g, t, .45 + .35 * b.h, 9);
    fireHurts(g, t, dt);
    const damp = 1 - Math.min(1, Math.max(0, (rain - FIRE.rainSlow) / (FIRE.rainStop - FIRE.rainSlow)));
    if (damp <= 0 || b.h < .3) continue;
    const x0 = TILE_X[t], z0 = TILE_Z[t];
    for (let d = 0; d < 6; d++) {
      const n = NB[t * 6 + d];
      // firebreaks: only forest burns (grass, fields, burnt and cleared ground stop it), and a road or a river through
      // the woods stops it too
      if (n < 0 || w.terr[n] !== T.FOREST || wf.burn.has(n) || w.road[n] || w.river[n]) continue;
      const dx = dxBetween(x0, TILE_X[n]), dz = TILE_Z[n] - z0, len = Math.sqrt(dx * dx + dz * dz) || 1;
      const wind = Math.max(FIRE.windFloor, 1 + FIRE.wind * ws * (dx * wcx + dz * wcz) / len);
      const moist = 1.3 - Math.min(1, Math.max(0, w.moist[n])) * .6;
      let k = 0;
      for (let e = 0; e < 6; e++) { const m = NB[n * 6 + e]; if (m >= 0 && fm[m]) k++; }
      const add = FIRE.spread * b.h * wind * damp * moist * dt / (1 + FIRE.spreadCrowd * Math.max(0, k - 1));
      let h = wf.heat.get(n);
      if (h === undefined) { if (wf.heat.size >= FIRE.maxHeat) continue; h = 0; }
      h += add;
      if (h >= igniteAt(n)) { wf.heat.delete(n); IGN.push(n); } else wf.heat.set(n, h);
    }
  }
  for (let i = 0; i < DONE.length; i++) burnOut(g, DONE[i]);
  for (let i = 0; i < IGN.length; i++) igniteTile(g, IGN[i]);
  DONE.length = 0; IGN.length = 0;
}

// R5: ground troops in a burning hex are hurt, never killed by the fire alone
function fireHurts(g, t, dt) {
  if (g.targets?.query) {
    const near = g.targets.query(TILE_X[t], TILE_Z[t], 1.0, NEAR);
    for (let i = 0; i < near.length; i++) { const v = near[i]; if (v.isUnit && v.tile === t) burnUnit(g, v, dt); }
    NEAR.length = 0;
  } else {
    const ids = g.tileUnits?.get(t);
    if (ids) for (const id of ids) { const u = g.units.get(id); if (u) burnUnit(g, u, dt); }
  }
}
function burnUnit(g, u, dt) {
  const d = (g.targets ? ACTION_UNITS : UNITS)[u.type];
  if (u.inside || u.hp <= 0 || d?.air || d?.cat === 'horde' || d?.pack === true || !(u.maxHp > 0)) return;
  const floor = u.maxHp * FIRE.hpFloor;
  if (u.hp <= floor) return;
  u.hp = Math.max(floor, u.hp - u.maxHp * FIRE.dps * dt);
}

function recoverStep(g) {
  const wf = g.wildfire, w = g.world;
  for (const [t, r] of wf.burnt) {
    const st = stageOf(g, r);
    const prev = r.st | 0;
    if (st === prev) continue;
    r.st = st;
    wf.ver++; g.bfVer++;
    if (st < 3) continue;
    if (wf.burn.has(t)) continue;   // burning again: its burn-out writes a fresh record
    if (!r.wf) { wf.burnt.delete(t); continue; }   // burnt grassland: the ground has recovered
    if (st === 3) {
      // young forest: FOREST again (open: not dense), unless someone has built here or the ground changed meanwhile
      if (w.terr[t] !== T.GRASS || g.buildingAtTile?.(t) || g.world.road?.[t]) { wf.burnt.delete(t); continue; }
      w.terr[t] = T.FOREST; w.moist[t] = Math.max(w.moist[t], r.m, .62);
      w.touch(t); g.forestNavDirty = true;
      continue;
    }
    // grown back: the dense canopy (and its closure to infantry) returns
    if (w.terr[t] === T.FOREST && r.d && w.dense) { w.dense[t] = 1; w.touch(t); g.forestNavDirty = true; }
    wf.burnt.delete(t);
  }
}

// ---------------------------------------------------------------- strategic shock fronts (R4, R15)

/**
 * Start a rolling shock front at (x, z). tiles / dist / fall / energy: the hexes the front reaches, their distance from
 * ground zero, whether its forest falls (1/0) and the front's energy there, sorted by distance. far: the farthest reach,
 * dur: seconds the front takes to get there (client EffectsRenderer.TerrainShock: 4.5 + 2 * scale), core: burnt radius.
 */
export function startShockFront(g, x, z, far, dur, core, tiles, dist, fall, energy) {
  const wf = g.wildfire;
  if (!wf || !tiles.length) return;
  wf.fronts.push({ x, z, at: g.time, far, dur, core, k: 0, tiles, dist, fall, energy });
  // the core burns at once (the fireball): no waiting for the next step
  frontsStep(g);
}

function frontsStep(g) {
  const wf = g.wildfire;
  for (let i = wf.fronts.length - 1; i >= 0; i--) {
    const f = wf.fronts[i];
    const radius = f.far * Math.sqrt(Math.min(1, Math.max(0, (g.time - f.at) / f.dur))) + (g.time - f.at >= f.dur ? 1e9 : 0);
    while (f.k < f.tiles.length && (f.dist[f.k] <= radius || f.dist[f.k] <= f.core)) { frontHits(g, f, f.k); f.k++; }
    if (f.k >= f.tiles.length) wf.fronts.splice(i, 1);
  }
}

function frontHits(g, f, k) {
  const t = f.tiles[k], w = g.world, d = f.dist[k];
  if (t < 0 || isWater(w.terr[t])) return;
  const forest = w.terr[t] === T.FOREST;
  const dir = Math.round(((Math.atan2(TILE_Z[t] - f.z, dxBetween(f.x, TILE_X[t])) / (2 * Math.PI) + 1) % 1) * 36) % 36;
  const was = forest ? { m: w.moist[t], d: w.dense?.[t] ? 1 : 0, wf: 1, dir } : null;
  if (d <= f.core) {
    // ground zero: everything in the core is scorched bare; its forest falls and burns where it lies
    if (forest) { const fuel = fuelOf(g, t) * FIRE.fuelFallen; clearForest(g, t); if (!igniteTile(g, t, fuel, was)) setBurnt(g, t, was.m, was.d, 1, dir, 1); }
    else if (!g.wildfire.burn.has(t)) setBurnt(g, t, w.moist[t], 0, 0, -1, 1);
    addScorch(g, t, .9);
    return;
  }
  if (!forest) return;
  const e = f.energy[k];
  const lo = FIRE.frontIgnite[0], hi = FIRE.frontIgnite[1];
  const chance = Math.min(1, Math.max(0, (e - lo) / (hi - lo)));
  if (f.fall[k]) {
    // knocked down: the trees lie pointing away from ground zero; the fallen timber may catch
    const fuel = fuelOf(g, t) * FIRE.fuelFallen;
    clearForest(g, t);
    if (!(roll(t, 31) < chance && igniteTile(g, t, fuel, was))) setBurnt(g, t, was.m, was.d, 1, dir, 0);
    return;
  }
  // standing forest: the heat of the passing front, more where it is strong
  if (roll(t, 37) < chance) addFireHeat(g, t, FIRE.frontHeat * (.5 + e));
}

// ---------------------------------------------------------------- snapshot, saves

/**
 * Battlefield snapshot rows: fb [tile, blaze 1..3] for burning hexes, bn [tile, stage 1..3, fall dir -1|0..35, burnt 0|1]
 * for burnt / felled ground. Burning hexes show where seen or explored (a forest fire is a landmark, like the weather);
 * burnt ground where explored (it is terrain).
 */
export function wildfireSnapshot(g, vis, explored) {
  const wf = g.wildfire, fb = [], bn = [];
  if (!wf) return { fb, bn };
  for (const [t, b] of wf.burn) if (vis[t] || explored[t]) fb.push([t, b.h > .7 ? 3 : b.h > .35 ? 2 : 1]);
  for (const [t, r] of wf.burnt) {
    if (!vis[t] && !explored[t]) continue;
    const st = Math.min(3, stageOf(g, r));
    if (st >= 1 && st <= 3) bn.push([t, st, r.dir ?? -1, r.sc ? 1 : 0]);
  }
  return { fb, bn };
}

export function serializeWildfire(g) {
  const wf = g.wildfire;
  if (!wf) return null;
  return { burn: [...wf.burn.entries()], heat: [...wf.heat.entries()], burnt: [...wf.burnt.entries()], rc: wf.rc,
    fronts: wf.fronts.map((f) => ({ ...f, tiles: [...f.tiles], dist: [...f.dist], fall: [...f.fall], energy: [...f.energy] })) };
}

export function restoreWildfire(g, d) {
  g.wildfire = wildfireInit();
  g.fireMask = new Uint8Array(N);
  if (!d) return;
  const wf = g.wildfire;
  wf.burn = new Map(d.burn || []); wf.heat = new Map(d.heat || []); wf.burnt = new Map(d.burnt || []); wf.rc = d.rc | 0;
  wf.fronts = (d.fronts || []).map((f) => ({ ...f }));
  for (const t of wf.burn.keys()) if (t >= 0 && t < N) g.fireMask[t] = 1;
}
