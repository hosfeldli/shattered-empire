// fb/forestdrive (2026-12-29, user: "large vehicles should push trees and slow as they drive through forests to make dirt
// roads as traffic goes"; "trees should fall over if they are directly in front of a large vehicle, this should create
// paths for infantry and other vehicles").
//
// Who: the heavy hulls (def.heavyHull, actionDefinitions): tank, autonomous tank, SP artillery, mech infantry (the IFV),
// mobile AA, missile battery and the towed field gun. Light vehicles (scout buggy, technical, armoured car) slip between
// the trees as before (their forest pace stays at the 0.8 floor of actionOrders TERRAIN_PACE) and wear the ground a third
// as much; infantry wear nothing. exo_infantry (a walker in the tracked class) is not a hull: it keeps its old pace.
//
// Forest pace: a heavy hull pushing through standing forest moves at FOREST_DRIVE.pace (0.6), a dense core included (dense only bars infantry).
// The navigation prices forest for every vehicle class at the same ratio (cost = open cost / pace), so routes and the
// AI go through a wood only where that is worth it. A heavy hull's pace is read from that cost without the 0.8 floor.
//
// Ruts (traffic wear per hex EDGE, server-authoritative): a vehicle crossing from hex a into neighbour b adds RUTS.weight
// to edge (a, b) (not along a usable road edge, not over water). Edge levels by the weight (passes of a heavy hull):
//   1 trail (RUTS.levels[0], or at once where a heavy hull drove through forest: it fells the trees in its way, a lane),
//   2 track, 3 dirt road. A level drops only below RUTS.keep of its threshold (no flicker), and wear decays slowly once
//   an edge is unused for RUTS.idle seconds (RUTS.decay a second; a dirt road takes about 40 minutes to fall back).
// A hex's track level is the best level of its six edges (game.trackLvl, game.trackMask holds 2 bits per direction).
// Effects of a hex's level (ground cost, actionNavigation costRaw; rough ground only, over 1.1x the class's open cost: on
// open grass a track is only drawn, so a big army crossing a field does not churn routes): rough ground is smoothed toward the class's open cost
// by TRACK.rough[level] (forest, desert, hills ...; every class), and vehicles get TRACK.cost[level] on top (at most +11%
// speed, below a built dirt road's +19%). A felled lane in a dense core opens it (world.dense cleared: infantry and every
// vehicle may follow it); a hex whose edges add up to RUTS.clearSum levels is driven bare (battlefield.clearForest: grass).
// Navigation sees level changes through game.forestNavDirty (battlefield forestStep, batched, a terrain-diff invalidate).
// Snapshot: the battlefield block's 'tk' rows [tile, mask] for hexes with any worn edge (1 Hz, keyed delta: changed hexes
// only); live where seen, remembered elsewhere. Saved with the battlefield (serializeBattlefield 'ruts').
import { N, T, isWater } from './constants.js';
import { disk, NB } from './hex.js';
import { clearForest } from './battlefield.js';

export const HEAVY_HULLS = Object.freeze(['tank', 'autonomous_tank', 'sp_artillery', 'mech_infantry', 'air_defense', 'missile_battery', 'field_gun']);
export const FOREST_DRIVE = Object.freeze({ pace: .6, minPace: .4, dense: .85 });
// 2026-12-29 (user: "It should be harder for vehicles to push trees over and it should only be in their immediate path"):
// how readily each hull shoves trees over (1 the heaviest). A lighter hull pushes slower in standing forest (pushMul) and
// takes longer before its lane counts (RUTS.settle / strength). Light vehicles fell nothing (they slip between the trees).
export const FELL_STRENGTH = Object.freeze({ tank: 1, autonomous_tank: 1, sp_artillery: .85, missile_battery: .8, air_defense: .75, mech_infantry: .7, field_gun: .6 });
export const RUTS = Object.freeze({
  weight: Object.freeze({ heavy: 1, light: .35 }),
  levels: Object.freeze([3, 12, 30]),   // trail, track, dirt road (heavy-hull passes)
  keep: .7,                             // hysteresis: a level holds down to keep x its threshold
  cap: 60, idle: 120, decay: .004,      // weight cap; seconds unused before decay; weight lost a second after that
  settle: 6,                            // seconds before a freshly felled lane counts (the hull pushing it is slowed by it)
  clearSum: 9,                          // a forest hex whose edge levels add up to this is driven bare (grass)
  maxEdges: 16000,                      // bound on worn edges kept (new edges are refused past it)
});
/** Per hex track level 0..3: rough ground smoothed toward open ground (all classes); vehicles' extra cost factor. */
export const TRACK = Object.freeze({ rough: Object.freeze([1, .7, .4, .1]), cost: Object.freeze([1, .97, .94, .9]), roughAbove: 1.1 });

const key = (a, b) => (a < b ? a * N + b : b * N + a);
const dirTo = (a, b) => { const o = a * 6; for (let d = 0; d < 6; d++) if (NB[o + d] === b) return d; return -1; };

export function rutsInit(g) {
  g.ruts = new Map();                  // edge key -> { v: weight, at: last use (s), l: level, f: felled (0 no, 2 settling, 1 open), fa: felled at }
  g.rutsSettle = new Set();            // edge keys felled less than RUTS.settle seconds ago
  g.trackLvl = new Uint8Array(N);
  g.trackNav = new Uint8Array(N);      // the level as navigation sees it: rough ground only (open grass: drawn, no route change)
  g.trackMask = new Uint16Array(N);
  g.trackTiles = new Set();
  g.trackVer = 0;
  g.trackPending = new Set();          // hexes whose level changed: forest effects applied at the next 1 Hz step
  g.trackPaved = new Uint8Array(N);    // city and base ground (paved aprons): no wear there (a function of the sites: rebuilt when they change)
  g.trackPavedSig = -1;
}

/** Rebuild the paved mask when a site appears, goes or changes tier (1 Hz, and on first use after a load). */
function pavedCheck(g) {
  let sig = 0;
  for (const s of g.sites || []) sig = (sig * 31 + (s.tile | 0) * 8 + (s.tier | 0) + 1) % 2147483647;
  if (sig !== g.trackPavedSig) { markPaved(g); g.trackPavedSig = sig; }
}
/** Mark the ground of every city and base (2 + tier hexes round its centre): traffic wears no tracks across pavement. */
function markPaved(g) {
  g.trackPaved.fill(0);
  for (const s of g.sites || []) {
    if (!(s.tile >= 0)) continue;
    for (const t of disk(s.tile, Math.min(5, 2 + (s.tier | 0)))) if (t >= 0) g.trackPaved[t] = 1;
  }
}

/** The level edge record r is at now (with hysteresis on the way down). */
function levelOf(r) {
  const L = RUTS.levels;
  let l = 0;
  for (let k = 0; k < 3; k++) if (r.v >= L[k] || (r.l > k && r.v >= L[k] * RUTS.keep)) l = k + 1;
  if (r.f === 1 && l < 1) l = 1;
  return l;
}

/** Recompute hex t's mask and level from its edges (its forest effects follow at the next 1 Hz step). */
function refreshHex(g, t) {
  if (t < 0) return;
  let mask = 0, best = 0;
  for (let d = 0; d < 6; d++) {
    const n = NB[t * 6 + d]; if (n < 0) continue;
    const r = g.ruts.get(key(t, n)); if (!r || !r.l) continue;
    mask |= r.l << (d * 2); if (r.l > best) best = r.l;
  }
  if (g.trackMask[t] === mask) return;
  g.trackMask[t] = mask;
  if (mask) g.trackTiles.add(t); else g.trackTiles.delete(t);
  g.trackVer++;
  if (g.trackLvl[t] !== best) g.trackLvl[t] = best;
  const k = g.world.terr[t], nav = k !== T.GRASS && k !== T.PLAINS ? best : 0;
  if (g.trackNav[t] !== nav) { g.trackNav[t] = nav; g.forestNavDirty = true; }
  if (g.world.terr[t] === T.FOREST) g.trackPending.add(t);
}

/** The forest effects of hex t's edges (1 Hz, never inside the unit step): a felled lane opens a dense core, traffic
 *  every way drives the hex bare. */
function applyForest(g, t) {
  const w = g.world;
  if (w.terr[t] !== T.FOREST) return;
  let best = 0, sum = 0;
  for (let d = 0; d < 6; d++) { const l = (g.trackMask[t] >> (d * 2)) & 3; sum += l; if (l > best) best = l; }
  // a felled lane through a dense core opens it (infantry and every vehicle follow the lane)
  if (best >= 1 && w.dense?.[t]) { w.dense[t] = 0; w.touch(t); g.forestNavDirty = true; }
  // traffic every way: the hex is driven bare
  if (sum >= RUTS.clearSum) clearForest(g, t);
}

// dev: SE_FOREST_DRIVE=0 records no wear (the before captures; tools/fb-shots.mjs --scenario=forest)
const WEAR_OFF = process.env.SE_FOREST_DRIVE === '0';
/** A unit of definition def moved from hex a into hex b (actionOrders.unitMotion). Vehicles only. */
export function notePassage(g, a, b, def) {
  if (WEAR_OFF || !g.ruts || def.air || def.move === 'infantry' || a < 0 || b < 0 || a === b) return;
  const w = g.world;
  if (isWater(w.terr[a]) || isWater(w.terr[b]) || w.lake[a] || w.lake[b]) return;
  if (g.trackPaved) {   // across city and base ground no tracks (they run up to its edge; a wood there still takes a lane)
    if (g.trackPavedSig < 0) pavedCheck(g);
    if (g.trackPaved[a] && g.trackPaved[b] && w.terr[a] !== T.FOREST && w.terr[b] !== T.FOREST) return;
  }
  if (w.road[a] && w.road[b] && g.roads?.usable(a, b)) return;   // along a road: the road takes the traffic
  if (dirTo(a, b) < 0) return;
  const k = key(a, b);
  let r = g.ruts.get(k);
  if (!r) { if (g.ruts.size >= RUTS.maxEdges) return; r = { v: 0, at: 0, l: 0, f: 0, fa: 0 }; g.ruts.set(k, r); }
  const heavy = !!def.heavyHull;
  const wood = w.terr[a] === T.FOREST || w.terr[b] === T.FOREST;
  if (!heavy && wood && !r.f) { if (!r.v) g.ruts.delete(k); return; }   // a light vehicle wears no track into standing forest
  r.v = Math.min(RUTS.cap, r.v + (heavy ? RUTS.weight.heavy : RUTS.weight.light)); r.at = g.time;
  // a heavy hull fells the trees in its way: the lane it drove through a wood is open at once
  // (it counts after RUTS.settle seconds: the hull that fells it pushes through at the forest pace)
  if (heavy && !r.f && wood) { r.f = 2; r.fa = g.time + RUTS.settle * (1 / (def.fellStrength || 1) - 1); g.rutsSettle.add(k); }
  const l = levelOf(r);
  if (l !== r.l) { r.l = l; refreshHex(g, a); refreshHex(g, b); }
}

/** 1 Hz (battlefieldStep): unused edges wear back; dropped at zero (a felled lane grows back over then). */
export function rutsStep(g, dt) {
  if (g.trackPaved) pavedCheck(g);
  if (g.trackPending?.size) { for (const t of g.trackPending) applyForest(g, t); g.trackPending.clear(); }
  if (g.rutsSettle?.size) for (const k of g.rutsSettle) {
    const r = g.ruts.get(k);
    if (!r || r.f !== 2) { g.rutsSettle.delete(k); continue; }
    if (g.time - r.fa < RUTS.settle) continue;
    r.f = 1; g.rutsSettle.delete(k);
    const l = levelOf(r);
    if (l !== r.l) { r.l = l; refreshHex(g, Math.floor(k / N)); refreshHex(g, k % N); }
  }
  if (!g.ruts?.size) return;
  const idle = RUTS.idle, loss = RUTS.decay * dt;
  for (const [k, r] of g.ruts) {
    if (g.time - r.at <= idle) continue;
    r.v -= loss;
    if (r.v <= 0) { r.v = 0; r.f = 0; g.rutsSettle.delete(k); }
    const l = levelOf(r);
    if (r.v <= 0) g.ruts.delete(k);
    if (l !== r.l) { r.l = l; const a = Math.floor(k / N), b = k % N; refreshHex(g, a); refreshHex(g, b); }
  }
}

/**
 * Ground cost of hex t with track level lvl: `base` (the class's terrain cost there, forest already priced for
 * vehicles) smoothed toward `open` (the class's open-ground cost), and for vehicles the track's own bonus.
 */
export function trackCost(base, open, lvl, vehicle) {
  if (!lvl || base <= open * TRACK.roughAbove) return base;   // open ground: a worn track is only drawn (no route churn)
  const b = base > open ? open + (base - open) * TRACK.rough[lvl] : base;
  return vehicle ? b * TRACK.cost[lvl] : b;
}

/** A vehicle class's forest cost (actionNavigation costRaw): its open cost over the heavy hulls' forest pace. */
export const forestCost = (open) => open / FOREST_DRIVE.pace;   // a dense core costs vehicles the same (dense only bars infantry)

/** The pace a heavy hull gets from cost ratio c (cost / open cost): no 0.8 floor (actionOrders TERRAIN_PACE has one). */
/**
 * A heavy hull shoving through standing forest at hex t (no lane yet): its pace on top of the forest cost, lower for a
 * lighter hull and in a dense core (tank .6 of open pace, .51 dense; mech infantry .56, .48 dense). 1 on a lane.
 */
export function pushMul(g, t, def) {
  if (t < 0 || g.world.terr[t] !== T.FOREST || g.trackLvl?.[t]) return 1;
  const s = def.fellStrength || 1;
  return (.8 + .2 * s) * (g.world.dense?.[t] ? FOREST_DRIVE.dense : 1);
}

export const heavyPace = (c) => !Number.isFinite(c) || c >= 1 && c <= 1.1 ? 1 : 1 / Math.min(1 / FOREST_DRIVE.minPace, Math.max(.83, c));

// ---------------------------------------------------------------- wire, memory, save
/** Snapshot rows: [tile, mask] live where seen; explored tiles from memory (known.tk); everything for god / no memory. */
export function tracksWire(g, vis, explored, memory, god) {
  const out = [];
  if (!g.trackTiles?.size && !memory?.size) return out;
  if (god || !memory) { for (const t of g.trackTiles) if (vis[t] || explored[t]) out.push([t, g.trackMask[t]]); return out; }
  for (const [t, known] of memory) {
    if (vis[t]) { if (g.trackMask[t]) out.push([t, g.trackMask[t]]); }
    else if (explored[t] && known.tk) out.push([t, known.tk]);
  }
  for (const t of g.trackTiles) if (vis[t] && !memory.has(t)) out.push([t, g.trackMask[t]]);
  return out;
}

export const serializeRuts = (g) => (g.ruts?.size ? [...g.ruts.entries()].map(([k, r]) => [k, +r.v.toFixed(3), r.at, r.l, r.f, r.fa]) : undefined);
export function restoreRuts(g, rows) {
  rutsInit(g);
  if (!Array.isArray(rows)) return;
  const touched = new Set();
  for (const [k, v, at, l, f, fa] of rows) { g.ruts.set(k, { v, at, l, f, fa: fa || 0 }); if (f === 2) g.rutsSettle.add(k); touched.add(Math.floor(k / N)); touched.add(k % N); }
  for (const t of touched) {
    let mask = 0, best = 0;
    for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n < 0) continue; const r = g.ruts.get(key(t, n)); if (r?.l) { mask |= r.l << (d * 2); if (r.l > best) best = r.l; } }
    g.trackMask[t] = mask; g.trackLvl[t] = best; g.trackNav[t] = g.world.terr[t] !== T.GRASS && g.world.terr[t] !== T.PLAINS ? best : 0; if (mask) g.trackTiles.add(t);
  }
}
