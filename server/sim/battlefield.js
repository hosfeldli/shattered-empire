// Battlefield aftermath that persists and matters: craters slow vehicles and give infantry cover,
// destroyed vehicles burn then remain as wrecks (obstacles and cover) until engineers clear them,
// and smoke from fires and shelling conceals what is inside it and spoils aim through it.
// Everything recovers with time: smoke clears, fires burn out, craters soften, wrecks rust away
// (destruction pass 2026-11-18: within minutes, not the whole match; see docs/gameplay-overhaul/DESTRUCTION.md).
import { book } from './ledger.js';
import { N, UNITS, T, isWater } from './constants.js';
import { disk, NB } from './hex.js';
import { addFireHeat, craterHeat, FIRE, restoreWildfire, serializeWildfire, wildfireInit, wildfireSnapshot, wildfireStep } from './wildfire.js';
import { restoreRuts, rutsInit, rutsStep, serializeRuts, tracksWire } from './forestDrive.js';   // fb/forestdrive: traffic ruts and felled lanes

// R52 (feedback 2026-12-18): battlefield damage takes RECOVERY_SCALE times longer to recover than in the destruction
// pass of 2026-11-18 (craters, impact bowls, scorch, track wear, no man's land, wrecks, burnt ground; not smoke).
export const RECOVERY_SCALE = 8;

export function bfInit(g) { g.craters = new Map(); g.wrecks = new Map(); g.smoke = new Map(); g.intensity = new Map(); g.fieldPos = new Map(); g.impacts = new Map(); g.scorch = new Map(); g.wear = new Map(); g.scars = new Map(); g.bfVer = 0; g.wildfire = wildfireInit(); g.fireMask = new Uint8Array(N);
  g.rubble = new Map(); g.rubbleMask = new Uint8Array(N); g.rubbleCells = new Array(N).fill(undefined); g.rubbleCount = 0; g.rubbleVer = 0;
  rutsInit(g); }

// ---------------------------------------------------------------- battlefield intensity
// Every shell, wreck and death adds intensity to the ground around it. Sustained fighting turns
// farmland into churned ground (stage 1), then cratered no man's land (2), then a devastated waste
// of wire and debris (3). It is slow to build, slower to heal, and matters: vehicles bog down,
// infantry find shell holes to hide in. Recovery is gradual once the fighting moves on.
export const INTENSITY_STAGES = [15, 40, 75];
export const intensityStage = (v) => (v >= INTENSITY_STAGES[2] ? 3 : v >= INTENSITY_STAGES[1] ? 2 : v >= INTENSITY_STAGES[0] ? 1 : 0);
export function addIntensity(g, t, v) {
  if (t < 0 || isWater(g.world.terr[t])) return;
  for (const n of disk(t, 1)) {
    if (isWater(g.world.terr[n])) continue;
    const add = n === t ? v : v * 0.35;
    const e = g.intensity.get(n) || { v: 0, at: 0, st: 0 };
    e.v = Math.min(100, e.v + add); e.at = g.time;
    const st = intensityStage(e.v); if (st !== e.st) { e.st = st; g.world.dirty.add(n); g.bfVer++; }
    g.intensity.set(n, e);
  }
}
export const intensityAt = (g, t) => g.intensity.get(t)?.v || 0;

// Temporary field positions: infantry holding ground under fire scrape out foxholes. A light, capped
// substitute for trenches: no construction, a little cover, gone soon after they are abandoned.
export const FIELD_POS = { perCiv: 24, total: 120, cover: 0.12, after: 15, abandon: 90 };

// Significant impacts (warzone brief §5, §15): each recorded crater keeps its weapon class, a
// stable position inside the hex, severity and seed, so clients rebuild the same overlapping
// depressions after save, reload or reconnect. Bounded per hex and in total; insignificant
// overlaps merge into the aggregate crater depth. Position comes from a hash, never the game RNG.
//
// Healing (destruction pass, 2026-11-18): impact records no longer last for the whole match. Each one holds
// its full depth for IMPACT.hold seconds, then fills in linearly over IMPACT.heal seconds and is removed.
// The heal level is derived from the record's own `at` and a heal clock that advances in IMPACT.tick steps
// for the whole map at once, so it needs nothing new in saves, is identical on every client, and changes
// (re-sending the bf block and re-meshing the cratered terrain chunks) at most once per tick instead of a
// trickle every second. Snapshots carry it as the 7th field of each 'm' row: percent of depth left (1..100).
// fb/rubble (user: "keeping battlefields evolving"): a crater no longer fills in completely. It heals down to `rest` of its
// depth (a shallow, weathered pock) and stays there, so a fought-over field keeps its shell holes all match; the records
// are still bounded (perTile, total: the oldest hex goes first) and engineers still fill them (engineerClear).
export const IMPACT = Object.freeze({ perTile: 6, total: 4500, hold: 60 * RECOVERY_SCALE, heal: 240 * RECOVERY_SCALE, tick: 30, rest: .3 });
export const IMPACT_CLASSES = ['mortar', 'shell', 'bomb', 'missile', 'strategic'];
/** The map-wide heal clock: game time rounded down to the heal tick. */
export const healClock = (g) => Math.floor((g.time || 0) / IMPACT.tick) * IMPACT.tick;
/** Fraction of an impact's depth left (1 fresh .. 0 healed) at a heal clock; records without a time count as healed. */
export function impactHeal(at, clock) {
  if (!Number.isFinite(at)) return 0;
  const age = clock - at;
  return age <= IMPACT.hold ? 1 : Math.max(IMPACT.rest, 1 - (age - IMPACT.hold) / IMPACT.heal);
}
export const healWire = (at, clock) => Math.round(impactHeal(at, clock) * 100);
// Wrecks rust away (or are towed off) after WRECK.life seconds; at most WRECK.total stand on the map.
// fb/rubble: smoulder, seconds of thin smoke after the fire; choke, seconds a cold hull may hold a crossing, a bridge end, a
// one-hex pass, a wall's gap or a pile on a road before the columns shove it aside (chokeStep)
export const WRECK = Object.freeze({ life: 600 * RECOVERY_SCALE, perTile: 3, total: 900, smoulder: 150, choke: 20 });
// Crater depth (the gameplay aggregate: cover and vehicle cost) softens one level every `every` seconds
// after the last hit (crews patch roads faster). Three levels: a fully churned hex is passable in ~9 min.
export const CRATER_HEAL = Object.freeze({ every: 180 * RECOVERY_SCALE, road: 90 * RECOVERY_SCALE });
function recordImpact(g, t, cls, severity, position) {
  const list = g.impacts.get(t) || [];
  const seed = ((t * 2654435761) ^ (g.eventSeq * 40503) ^ (g.tickN * 97)) >>> 0;
  const x = position?.x ?? ((seed % 1000) / 1000 - 0.5) * 0.44, z = position?.z ?? (((seed >>> 10) % 1000) / 1000 - 0.5) * 0.44;
  const oldCount = list.length;
  list.push({ c: cls, x: +x.toFixed(3), z: +z.toFixed(3), s: +Math.min(1, severity).toFixed(2), seed: seed % 100000, at: g.time });
  while (list.length > IMPACT.perTile) list.shift();
  g.impacts.set(t, list);
  g.impactCount = (g.impactCount || 0) + list.length - oldCount;
  if (g.impactCount > IMPACT.total && g.impacts.size > IMPACT.total / IMPACT.perTile) {
    let oldest = -1, at = Infinity;
    for (const [tile, l] of g.impacts) if (l[0].at < at) { at = l[0].at; oldest = tile; }
    if (oldest >= 0) { g.impactCount -= g.impacts.get(oldest).length; g.impacts.delete(oldest); }
  }
}
function forgetImpact(g, t, all = false) {
  const list = g.impacts.get(t); if (!list) return;
  if (all) { g.impactCount = Math.max(0, (g.impactCount || 0) - list.length); g.impacts.delete(t); return; }
  list.shift(); g.impactCount = Math.max(0, (g.impactCount || 0) - 1);
  if (!list.length) g.impacts.delete(t);
}

export function addCrater(g, t, depth, cls = 'shell', position = null) {
  if (isWater(g.world.terr[t]) || g.world.terr[t] === T.PEAK) return;
  const c = g.craters.get(t) || { d: 0, at: 0 };
  c.d = Math.min(3, c.d + depth); c.at = g.time;
  addIntensity(g, t, 2.5 * depth);
  recordImpact(g, t, cls, depth / 3, position);
  addScorch(g, t, cls === 'strategic' || cls === 'bomb' ? 0.45 : 0.2);
  craterHeat(g, t, depth, cls);   // R1: shelling in a forest heats it toward a wildfire
  g.craters.set(t, c); g.world.dirty.add(t); g.bfVer++;
}

// Material channels (§4): scorch from explosions, fires and burning wrecks; aggregated ground
// wear from vehicles (tracked > wheeled) and massed infantry off the roads (§10). Both fade slowly.
export function addScorch(g, t, v) {
  if (t < 0 || isWater(g.world.terr[t])) return;
  const e = g.scorch.get(t) || { v: 0, at: 0 };
  e.v = Math.min(1, e.v + v); e.at = g.time; g.scorch.set(t, e);
}
export const WEAR = Object.freeze({ tracked: 0.05, wheeled: 0.03, infantry: 0.006, cap: 8000 });
// Forest clearing (R5, W3 2026-11-17): heavy tracked hulls (def.clearsForest: tanks, autonomous tanks, SP guns;
// any tracked vehicle when the caller passes no unit def) flatten the forest they drive through. Each entry of
// such a hull into a FOREST hex counts one pass on the hex's wear record (r.h); at `passes` the hex is cleared:
// its moisture drops below the forest band and it becomes GRASS for good (moist and terr are saved world arrays,
// world.touch replicates the change, nothing in the action ruleset raises moisture again, so it never regrows).
// Work is bounded: candidates sit in g.forestPending (only forest hexes heavy hulls entered), checked at 1 Hz in
// battlefieldStep; navigation is invalidated at most once every `navEvery` seconds, batching every cleared hex.
export const FOREST_CLEAR = Object.freeze({ passes: 3, moist: 0.45, navEvery: 3, maxPerStep: 64, legacy: false });
export function addWear(g, t, move, def = null) {
  const w = g.world;
  if (t < 0 || isWater(w.terr[t]) || w.road[t] || !WEAR[move]) return;
  const e = g.wear.get(t);
  if (!e && g.wear.size >= WEAR.cap) return;
  const r = e || { v: 0, at: 0, k: move };
  r.v = Math.min(1, r.v + WEAR[move]); r.at = g.time;
  if (WEAR[move] > WEAR[r.k] || 0) r.k = move;
  // fb/forestdrive: forest is no longer cleared after FOREST_CLEAR.passes; heavy hulls fell lanes (forestDrive.notePassage)
  if (FOREST_CLEAR.legacy && move === 'tracked' && (def ? def.clearsForest : true) && w.terr[t] === T.FOREST) {
    r.h = (r.h || 0) + 1;
    if (r.h >= FOREST_CLEAR.passes) (g.forestPending ??= new Set()).add(t);
  }
  g.wear.set(t, r);
}

/** Clear the forest on hex t (idempotent). Returns whether it changed. */
export function clearForest(g, t) {
  const w = g.world;
  if (w.terr[t] !== T.FOREST) return false;
  w.moist[t] = Math.min(w.moist[t], FOREST_CLEAR.moist);
  w.terr[t] = T.GRASS;
  if (w.dense) w.dense[t] = 0;   // §30: a cleared dense-forest hex stays open to infantry (even if a brush re-forests it)
  w.touch(t);
  g.bfVer++;
  g.forestCleared = (g.forestCleared || 0) + 1;
  g.forestNavDirty = true;
  return true;
}

function forestStep(g) {
  const pending = g.forestPending;
  if (pending?.size) {
    let n = 0;
    for (const t of pending) {
      pending.delete(t);
      const r = g.wear.get(t);
      if (r && (r.h || 0) >= FOREST_CLEAR.passes) clearForest(g, t);
      if (++n >= FOREST_CLEAR.maxPerStep) break;
    }
  }
  if (g.forestNavDirty && g.time - (g.forestNavAt ?? -Infinity) >= FOREST_CLEAR.navEvery && typeof g.nav?.invalidate === 'function') {
    g.forestNavDirty = false; g.forestNavAt = g.time;
    g.nav.invalidate();
  }
}

export function addWreck(g, t, type, owner, position = null) {
  const def = UNITS[type];
  if (!def || def.civilian && def.move === 'infantry') return;
  if (def.move === 'infantry') return;
  const list = g.wrecks.get(t) || [];
  // fb/rubble: a hex's oldest hull pushed out by a new one is shoved into a scrap heap, not removed
  if (list.length >= WRECK.perTile) { const old = list[0]; if (Number.isFinite(old.x) && !old.air) scrapWreck(g, t, old, 'pile'); else list.shift(); }
  else if (countWrecks(g) >= WRECK.total) dropOldestWreck(g);
  list.push({ type, owner, burn: def.air ? 25 : 45, at: g.time, out: 0, cat: 0, ...(position || {}) });
  addIntensity(g, t, 4);
  g.wrecks.set(t, list); g.world.dirty.add(t); g.bfVer++;
  addSmoke(g, t, 0.55, 30);
  addScorch(g, t, 0.35);
}

function countWrecks(g) { let n = 0; for (const l of g.wrecks.values()) n += l.length; return n; }
function dropOldestWreck(g) {
  let oldest = -1, at = Infinity;
  for (const [tile, l] of g.wrecks) if (l.length && l[0].at < at) { at = l[0].at; oldest = tile; }
  if (oldest < 0) return;
  const l = g.wrecks.get(oldest); l.shift(); if (!l.length) g.wrecks.delete(oldest);
  g.world.dirty.add(oldest); g.bfVer++;
}

// ---------------------------------------------------------------- rubble (fb/rubble, 2026-12-25)
// User: "improve the destruction visuals and make it more playable and ease pathing while keeping battlefields evolving".
// Rubble is ground, never a wall: heaps left where a structure came down (a facility's apron round its shell, a city wall's
// breach) and where a vehicle wreck was crushed, shoved off a choke, pushed out of a pile or rusted down (scrap). Heaps stay
// all match (bounded: perTile per hex, total on the map, oldest first) and are saved with the battlefield.
//  - movement: a body inside a heap moves at RUBBLE.pace (by class, more for a heavier heap); routes pay RUBBLE.cost per
//    level of the hex's g.rubbleMask (0..3) on the coarse step, so they prefer the clear way, but a heap never closes one;
//  - cover: infantry in a heap fight from it (actionCombat.cover: RUBBLE.cover + coverMass x m);
//  - drawn by the client from the battlefield wire's 'rb' rows (static per heap: [tile, kind, x, z, r, m, at, yaw, type]).
// A heap: { k kind, x, z, r radius, m mass (0..1], at game time, yaw, w the wreck type for scrap }. Kinds (RUBBLE_KIND).
export const RUBBLE = Object.freeze({ perTile: 8, total: 2400, pace: { infantry: 1, tracked: .94, wheeled: .85 },
  cost: { infantry: 0, tracked: .03, wheeled: .1 }, cover: .12, coverMass: .06, reach: .06, clear: 6 });
export const RUBBLE_KIND = Object.freeze({ concrete: 0, brick: 1, wall: 2, steel: 3, scrap: 4, timber: 5 });

/** The level (0..3) a hex's own heaps give it: about one level per half of a heap's mass (a facility's apron is 2). */
const rubbleLevel = (list) => { let m = 0; if (list) for (const h of list) m += h.m; return Math.min(3, Math.round(m * 2)); };

/** Rebuild the heap lists round hex t (each list: the heaps on a hex and its six neighbours, for a body test there) and t's level. */
function rubbleIndex(g, t) {
  g.rubbleMask[t] = rubbleLevel(g.rubble.get(t));
  for (let d = -1; d < 6; d++) {
    const c = d < 0 ? t : NB[t * 6 + d];
    if (c < 0) continue;
    let cell;
    for (let e = -1; e < 6; e++) {
      const n = e < 0 ? c : NB[c * 6 + e];
      const list = n >= 0 ? g.rubble.get(n) : undefined;
      if (list) for (const h of list) (cell ??= []).push(h);
    }
    g.rubbleCells[c] = cell;
  }
}

/** Add a heap on hex t. Returns it (null on water or off the map). */
export function addRubble(g, t, k, x, z, r, m, extra = null) {
  if (!g.rubble || t < 0 || t >= N || isWater(g.world.terr[t]) || !Number.isFinite(x) || !Number.isFinite(z)) return null;
  const list = g.rubble.get(t) || [];
  const h = { k, x: +x.toFixed(3), z: +z.toFixed(3), r: +Math.max(.08, Math.min(.8, r)).toFixed(3), m: +Math.max(.05, Math.min(1, m)).toFixed(2),
    at: Math.round(g.time || 0), yaw: +(extra?.yaw || 0).toFixed(3), w: extra?.w || '' };
  if (list.length >= RUBBLE.perTile) { list.shift(); g.rubbleCount--; }
  list.push(h); g.rubble.set(t, list); g.rubbleCount++;
  if (g.rubbleCount > RUBBLE.total) dropOldestRubble(g, t);
  rubbleIndex(g, t);
  g.rubbleVer++; g.bfVer++; g.world.dirty?.add(t);
  return h;
}
function dropOldestRubble(g, keep) {
  let tile = -1, at = Infinity;
  for (const [t, l] of g.rubble) if (t !== keep && l.length && l[0].at < at) { at = l[0].at; tile = t; }
  if (tile < 0) return;
  const l = g.rubble.get(tile); l.shift(); g.rubbleCount--;
  if (!l.length) g.rubble.delete(tile);
  rubbleIndex(g, tile); g.world.dirty?.add(tile);
}

/** Clear the heaps whose centre lies within `reach` of (x, z) round hex t (a structure built on the plot: its crew clears it). */
export function clearRubble(g, t, x, z, reach) {
  if (!g.rubble?.size || t < 0) return false;
  let changed = false;
  for (let d = -1; d < 6; d++) {
    const n = d < 0 ? t : NB[t * 6 + d];
    const list = n >= 0 ? g.rubble.get(n) : undefined;
    if (!list) continue;
    const keep = list.filter((h) => Math.hypot(h.x - x, h.z - z) >= reach + h.r * .5);
    if (keep.length === list.length) continue;
    g.rubbleCount -= list.length - keep.length; changed = true;
    if (keep.length) g.rubble.set(n, keep); else g.rubble.delete(n);
    rubbleIndex(g, n); g.world.dirty?.add(n);
  }
  if (changed) { g.rubbleVer++; g.bfVer++; }
  return changed;
}

/** The heaviest heap a body of radius `radius` at (x, z) on hex t stands in: its mass (0 when none). */
export function rubbleAt(g, t, x, z, radius = 0) {
  const cell = t >= 0 ? g.rubbleCells?.[t] : undefined;
  if (!cell) return 0;
  let m = 0;
  for (let i = 0; i < cell.length; i++) {
    const h = cell[i], dx = x - h.x, dz = z - h.z, rr = h.r + radius;
    if (h.m > m && dx * dx + dz * dz < rr * rr) m = h.m;
  }
  return m;
}
/** Pace factor in rubble for a movement class (1 when clear). */
export function rubblePace(g, t, x, z, move, radius) {
  const m = rubbleAt(g, t, x, z, radius * .5);
  if (!m) return 1;
  const p = RUBBLE.pace[move] ?? 1;
  return 1 - (1 - p) * Math.min(1, .45 + m * .55);
}
/** Coarse route price factor for rubble on hex t (1 when clear). */
export const rubbleCost = (g, t, move) => { const l = g.rubbleMask?.[t]; return l ? 1 + (RUBBLE.cost[move] ?? 0) * l : 1; };
/** Infantry cover in rubble at (x, z) (0 when clear). */
export function rubbleCover(g, t, x, z) {
  const m = rubbleAt(g, t, x, z, RUBBLE.reach);
  return m ? RUBBLE.cover + RUBBLE.coverMass * m : 0;
}

/** A scrap heap's radius for a wreck of this type (about its hull's drawn half-length). */
const scrapRadius = (type) => { const t = String(type || ''); return t.includes('tank') || t === 'sp_artillery' ? .17 : t === 'scout_buggy' || t === 'technical' ? .11 : .14; };
/**
 * fb/rubble: a wreck becomes a scrap heap where it lay: crushed by a heavy hull ('crush'), shoved aside off a choke
 * ('choke'), pushed out of a full hex by a newer one ('pile') or rusted down ('rust'). On a deck (a bridge, a causeway: road-only
 * ground for a tank) it is tipped over the side ('deck': nothing is left). Removes it from g.wrecks (the caller drops an empty
 * list). Counted in g.rubbleStats.
 */
export function scrapWreck(g, t, wr, why) {
  const list = g.wrecks.get(t), i = list ? list.indexOf(wr) : -1;
  if (i < 0) return false;
  list.splice(i, 1);
  if (!list.length) g.wrecks.delete(t);
  g.world.dirty?.add(t); g.bfVer++;
  const S = g.rubbleStats ??= { crush: 0, choke: 0, pile: 0, rust: 0, deck: 0 };
  S[why] = (S[why] || 0) + 1;
  if (why !== 'deck' && Number.isFinite(wr.x) && !wr.air) addRubble(g, t, RUBBLE_KIND.scrap, wr.x, wr.z, scrapRadius(wr.type), why === 'rust' ? .35 : .45, { yaw: wr.yaw || 0, w: wr.type });
  return true;
}
/** fb/rubble: a heavy hull crushes the wreck it is pressed against (actionOrders.unitMotion). */
export function crushWreck(g, t, wr) { return scrapWreck(g, t, wr, 'crush'); }

/**
 * fb/rubble: a cold hull on a choke is shoved aside WRECK.choke seconds after its fire is out: on a deck or in a cutting
 * (road-only ground for a tank: tipped over the side when there is a road, else scrap), beside one (a bridge end), in a
 * one-hex pass (two or more neighbours a tank cannot enter), in a walled city's ring (a gate or a breach), or on a road
 * hex holding a pile (two or more hulls). Which choke a hull is on is found once (wr.ck); action rules only (nav.nearLane).
 */
function chokeStep(g, t, list) {
  const nav = g.nav, def = g.defs?.UNITS?.tank;
  if (!def) return;
  for (let k = list.length - 1; k >= 0; k--) {
    const wr = list[k];
    if (wr.burn > 0 || wr.air || !Number.isFinite(wr.x)) continue;
    const since = wr.out > 0 ? wr.out : wr.at + 45;
    if (g.time - since < WRECK.choke) continue;
    if (wr.ck === undefined) wr.ck = chokeKind(g, nav, def, t, list.length, wr);
    if (wr.ck) scrapWreck(g, t, wr, wr.ck === 2 ? 'deck' : 'choke');
  }
}
function chokeKind(g, nav, def, t, n, wr) {
  if (nav.roadOnly(t, def)) return g.world.road[t] ? 2 : 1;
  if (nav.nearLane(t, def)) return 1;
  let walls = 0;
  for (let d = 0; d < 6; d++) { const m = NB[t * 6 + d]; if (m < 0 || !Number.isFinite(nav.centreCost(m, def))) walls++; }
  if (walls >= 2) return 1;
  if (n >= 2 && g.world.road[t]) return 1;
  for (const s of g.sites || []) if (s.wallR && Math.abs(Math.hypot((g.dx ? g.dx(s.x, wr.x) : wr.x - s.x), wr.z - s.z) - s.wallR) < .7) return 1;
  return 0;
}

export function addSmoke(g, t, density, seconds) {
  const s = g.smoke.get(t);
  if (s) { s.d = Math.min(1, Math.max(s.d, density) + density * 0.2); s.until = Math.max(s.until, g.time + seconds); }
  else { g.smoke.set(t, { d: Math.min(1, density), until: g.time + seconds }); g.bfVer++; }
}

export const smokeAt = (g, t) => { const s = g.smoke.get(t); return s ? s.d : 0; };

// Cover from craters and wrecks on a hex (rubble from ruins is handled with buildings).
export function scarCover(g, t) {
  let c = 0;
  const cr = g.craters.get(t); if (cr) c = 0.15 + 0.08 * cr.d;
  const st = g.intensity.get(t)?.st || 0; if (st >= 2) c = Math.max(c, 0.1 + 0.05 * st);   // shell holes everywhere
  const wr = g.wrecks.get(t); if (wr) c = Math.max(c, 0.2 + 0.05 * wr.length);
  return Math.min(0.4, c);
}

// Extra movement cost: vehicles labour through craters and around wrecks; infantry barely notice.
export function scarCost(g, t, moveClass) {
  let c = 0;
  const cr = g.craters.get(t); if (cr) c += cr.d * (moveClass === 'wheeled' ? 0.6 : moveClass === 'tracked' ? 0.3 : moveClass === 'infantry' ? 0.12 : 0);
  const wr = g.wrecks.get(t); if (wr && moveClass !== 'aircraft') c += wr.length * (moveClass === 'infantry' ? 0.05 : 0.35);
  // no man's land: mud and shell holes bog vehicles down; wire slows everyone at the worst
  const st = g.intensity.get(t)?.st || 0;
  if (st >= 2 && moveClass !== 'aircraft') c += moveClass === 'wheeled' ? 0.25 * (st - 1) : moveClass === 'tracked' ? 0.12 * (st - 1) : st >= 3 ? 0.15 : 0;
  return c;
}

export function battlefieldStep(g, dt, { fieldPositions = true } = {}) {
  // smoke: burning wrecks and buildings keep it coming; otherwise it thins and clears
  for (const [t, list] of g.wrecks) {
    for (const wr of list) {
      if (wr.burn > 0) { wr.burn -= dt; addSmoke(g, t, 0.6, 6); addFireHeat(g, t, FIRE.wreck * dt); if (wr.burn <= 0) { wr.out = g.time; g.bfVer++; } }
      // fb/rubble: a burnt-out hull smoulders a while (the wire's burn state 2: the client draws a thin thread of smoke),
      // then goes cold. Drawn only: no smoke screen (a server smoke here built up into a dense screen that hid the fight)
      else if (wr.out > 0 && g.time - wr.out >= WRECK.smoulder) { wr.out = -1; g.bfVer++; }
    }
    // fb/rubble: an old hull rusts down into a scrap heap where it stood (it no longer vanishes: the ground keeps the story)
    if (list.length && g.time - list[0].at > WRECK.life) scrapWreck(g, t, list[0], 'rust');
    else if (list.length && typeof g.nav?.nearLane === 'function') chokeStep(g, t, list);
    if (!list.length) { g.wrecks.delete(t); g.bfVer++; }
  }
  for (const b of g.buildings.values()) if (b.fire > 0) { addSmoke(g, b.tile, 0.7, 6); addFireHeat(g, b.tile, FIRE.building * dt); }
  for (const [t, s] of g.smoke) {
    if (g.time >= s.until) { s.d -= 0.12 * dt; if (s.d <= 0.05) { g.smoke.delete(t); g.bfVer++; } }
  }
  // intensity recovers once the fighting has moved on: slowly, and slower the worse it got
  {
    const step = dt;                      // called once a second
    for (const [t, e] of g.intensity) {
      if (g.time - e.at < 60 * RECOVERY_SCALE) continue;
      // destruction pass: four times faster than before (a stage-3 waste recovers in ~8 min, not ~40)
      e.v -= step * (e.v > 40 ? 0.1 : 0.2) * (g.world.owner[t] >= 0 ? 1.3 : 1) / RECOVERY_SCALE;
      // historical scarring: the worst a hex has been is remembered long after it recovers
      const peak = Math.max(g.scars.get(t)?.v || 0, e.v / 100);
      if (peak >= 0.15) g.scars.set(t, { v: peak, at: g.time });
      if (e.v <= 0.5) { g.intensity.delete(t); if (e.st) { g.world.dirty.add(t); g.bfVer++; } continue; }
      const st = intensityStage(e.v); if (st !== e.st) { e.st = st; g.world.dirty.add(t); g.bfVer++; }
    }
    if (fieldPositions) fieldPositionsStep(g, step);
  }
  // craters soften over time (faster on roads, which crews patch). The drawn bowls (impact records) heal on
  // their own clock (impactStep) and are not dropped here: removing them with the aggregate made a half-healed
  // bowl vanish in one frame. Engineers filling a crater still clear its records (engineerClear).
  for (const [t, c] of g.craters) {
    const age = g.time - c.at;
    if (age > (g.world.road[t] ? CRATER_HEAL.road : CRATER_HEAL.every)) {
      c.d -= 1; c.at = g.time; g.world.dirty.add(t); g.bfVer++;
      if (c.d <= 0) g.craters.delete(t);
    }
  }
  impactStep(g);
  // scorch weathers away over many minutes; wear fades once traffic stops (historical traces last)
  for (const b of g.buildings.values()) if (b.fire > 0) addScorch(g, b.tile, 0.01 * dt);
  for (const [t, e] of g.scorch) if (g.time - e.at > 60) { e.v -= 0.004 * dt / RECOVERY_SCALE; if (e.v <= 0.03) g.scorch.delete(t); }
  for (const [t, e] of g.wear) if (g.time - e.at > 60) { e.v -= 0.001 * dt / RECOVERY_SCALE; if (e.v <= 0.05) g.wear.delete(t); }
  for (const [t, e] of g.scars) if (!g.intensity.has(t)) { e.v -= 0.001 * dt / RECOVERY_SCALE; if (e.v <= 0.05) { g.scars.delete(t); g.bfVer++; } }
  // R1: the wildfire (burning frontier, heat, burnt-ground recovery, strategic shock fronts)
  wildfireStep(g, dt);
  // forest clearing is an action-ruleset rule (its navigation has invalidate); the legacy ruleset keeps its forests
  if (typeof g.nav?.invalidate === 'function') { rutsStep(g, dt); forestStep(g); } else g.forestPending?.clear();
}

/** Removes healed impact records, once per heal tick (the map-wide batch the clients re-mesh on). */
export function impactStep(g) {
  const clock = healClock(g);
  if (g.impactHealAt === clock) return;
  g.impactHealAt = clock;
  let changed = false;
  for (const [t, list] of g.impacts) {
    let keep = 0;
    for (const m of list) if (impactHeal(m.at, clock) > 0) list[keep++] = m;
    // (a row still filling in changes on this tick; one at rest, or fresh, does not)
    if (keep === list.length) { if (!changed) changed = list.some((m) => { const age = clock - m.at; return age > IMPACT.hold && age < IMPACT.hold + IMPACT.heal * (1 - IMPACT.rest) + IMPACT.tick; }); continue; }
    g.impactCount = Math.max(0, (g.impactCount || 0) - (list.length - keep));
    list.length = keep; changed = true;
    if (!keep) g.impacts.delete(t);
  }
  if (changed) g.bfVer++;
}

function fieldPositionsStep(g, dt) {
  const perCiv = new Map(); for (const f of g.fieldPos.values()) perCiv.set(f.o, (perCiv.get(f.o) || 0) + 1);
  // occupied ones stay; abandoned ones collapse; an enemy on the hex takes it over (or fills it in)
  for (const [t, f] of g.fieldPos) {
    const ids = g.tileUnits.get(t) || [];
    const occ = ids.map((id) => g.units.get(id)).filter((u) => u && UNITS[u.type].move === 'infantry' && !UNITS[u.type].civilian);
    if (occ.some((u) => u.owner === f.o)) f.last = g.time;
    else if (occ.length) { g.fieldPos.delete(t); g.bfVer++; continue; }
    if (g.time - f.last > FIELD_POS.abandon || g.fieldworks?.has(t)) { g.fieldPos.delete(t); g.bfVer++; }
  }
  if (g.fieldPos.size >= FIELD_POS.total) return;
  for (const u of g.units.values()) {
    const d = UNITS[u.type];
    if (d.move !== 'infantry' || d.civilian || d.engineer) continue;
    const still = !u.path.length && !u.field && u.next < 0;
    if (!still) { u.stillSince = g.time; continue; }
    if (u.stillSince == null) u.stillSince = g.time;
    const t = u.tile;
    if (g.fieldPos.has(t) || g.fieldworks?.has(t) || g.tileB[t] >= 0 || g.urban?.[t] || isWater(g.world.terr[t])) continue;
    const pressed = g.time - (u.lastCombat ?? -99) < 12 || (g.intensity.get(t)?.st || 0) >= 1 || (u.supp || 0) > 20;
    if (!pressed || g.time - u.stillSince < FIELD_POS.after) continue;
    if ((perCiv.get(u.owner) || 0) >= FIELD_POS.perCiv) continue;
    g.fieldPos.set(t, { o: u.owner, at: g.time, last: g.time });
    perCiv.set(u.owner, (perCiv.get(u.owner) || 0) + 1); g.bfVer++;
    if (g.fieldPos.size >= FIELD_POS.total) break;
  }
  void dt;
}
export function fieldPosCover(g, u) {
  const f = g.fieldPos?.get(u.tile);
  return f && f.o === u.owner && UNITS[u.type].move === 'infantry' ? FIELD_POS.cover : 0;
}

// Engineers clear wrecks and fill craters next to them (called from their work loop).
export function engineerClear(g, u, dt) {
  const civ = g.civs[u.owner];
  for (const t of disk(u.tile, 1)) {
    const wr = g.wrecks.get(t);
    if (wr && wr.length && wr[0].burn <= 0) { wr[0].clear = (wr[0].clear || 0) + dt; if (wr[0].clear >= 8) { wr.shift(); if (!wr.length) g.wrecks.delete(t); g.world.dirty.add(t); g.bfVer++; } return true; }
    const cr = g.craters.get(t);
    if (cr && civ.res.materials >= 1 * dt && (g.world.owner[t] === u.owner || g.world.road[t])) { cr.fill = (cr.fill || 0) + dt; civ.res.materials -= dt; book(civ, 'maintenance', 'materials', -dt); if (cr.fill >= 5) { cr.d -= 1; cr.fill = 0; forgetImpact(g, t, cr.d <= 0); if (cr.d <= 0) g.craters.delete(t); g.world.dirty.add(t); g.bfVer++; } return true; }
    // fb/rubble: then the heaps on their own ground or a road, oldest first (a few seconds a heap, no cost: it is spoil)
    const rb = g.rubble?.get(t);
    if (rb?.length && (g.world.owner[t] === u.owner || g.world.road[t])) {
      const h = rb[0]; h.clr = (h.clr || 0) + dt;
      if (h.clr >= RUBBLE.clear) { rb.shift(); g.rubbleCount--; if (!rb.length) g.rubble.delete(t); rubbleIndex(g, t); g.rubbleVer++; g.bfVer++; g.world.dirty?.add(t); }
      return true;
    }
  }
  return false;
}

// Smoke conceals: a hex inside dense smoke is only seen by someone right next to it. In our own (or
// an ally's) territory the land itself stays in view — a nation never loses sight of its own ground,
// which otherwise showed as our colour under fog after a battle — but what stands in the smoke is
// hidden (civ.smokeHide; see Game.detects).
export function concealBySmoke(g, civ, vis, allies) {
  const hide = civ.smokeHide || (civ.smokeHide = new Uint8Array(vis.length)); hide.fill(0);
  for (const [t, s] of g.smoke) {
    if (s.d < 0.6 || !vis[t]) continue;
    let near = false;
    for (const n of disk(t, 1)) {
      const ids = g.tileUnits.get(n);
      if (ids) for (const id of ids) { const u = g.units.get(id); if (u && allies.includes(u.owner)) { near = true; break; } }
      if (near) break;
      const b = g.buildingAtTile(n); if (b && allies.includes(b.owner)) { near = true; break; }
    }
    if (near) continue;
    if (allies.includes(g.world.owner[t])) hide[t] = 1; else vis[t] = 0;
  }
}

// Freeze each civilization's last observed persistent battlefield state. Update during the
// authoritative visibility pass, not while serializing a snapshot, so reads cannot change saves.
// Old saves have no memory; they learn a tile again only when it is visible.
export function rememberBattlefield(g, civ) {
  const memory = civ.battlefieldMemory || (civ.battlefieldMemory = new Map());
  const candidates = new Set([...memory.keys(), ...g.craters.keys(), ...g.wrecks.keys(), ...g.intensity.keys(), ...(g.rubble?.keys() || [])]);
  for (const t of candidates) {
    if (!civ.visible[t]) continue;
    const cr = g.craters.get(t);
    const wrecks = g.wrecks.get(t);
    const stage = g.intensity.get(t)?.st || 0;
    const heaps = g.rubble?.get(t);
    if (!cr && !wrecks?.length && !stage && !g.scorch.has(t) && !g.wear.has(t) && !heaps?.length && !g.trackMask?.[t]) { memory.delete(t); continue; }
    memory.set(t, { crater: cr?.d || 0, intensity: stage,
      wrecks: (wrecks || []).map(wreckWire), rb: heaps?.length ? heaps.map(rubbleWire) : undefined,
      impacts: (g.impacts.get(t) || []).map((m) => [m.c, m.x, m.z, m.s, m.seed, m.at]),
      scorch: Math.round((g.scorch.get(t)?.v || 0) * 10), wear: Math.round((g.wear.get(t)?.v || 0) * 10), tk: g.trackMask?.[t] || 0 });
  }
  // remembered craters heal on the same public schedule as the real ones (derived from the impact time
  // that was seen, so nothing hidden leaks); healed ones are forgotten once per heal tick
  const clock = healClock(g);
  if (civ.bfHealAt !== clock) {
    civ.bfHealAt = clock;
    for (const known of memory.values()) if (known.impacts?.length) known.impacts = known.impacts.filter((x) => impactHeal(x[5], clock) > 0);
  }
  // scorch and track wear are remembered only where they were seen; refreshed every few seconds
  if (civ.human && (g.tickN % 30 === 0)) {
    for (const map of [g.scorch, g.wear, g.trackTiles || []]) for (const t of map.keys()) {
      if (!civ.visible[t]) continue;
      const known = memory.get(t) || { crater: 0, intensity: 0, wrecks: [], impacts: [] };
      known.scorch = Math.round((g.scorch.get(t)?.v || 0) * 10); known.wear = Math.round((g.wear.get(t)?.v || 0) * 10);
      known.wk = g.wear.get(t)?.k; known.tk = g.trackMask?.[t] || 0;
      memory.set(t, known);
    }
  }
}

function wreckWire(wr) {
  // burn state: 1 burning, 2 smouldering (fb/rubble: thin smoke for WRECK.smoulder seconds after the fire), 0 cold
  const row = [wr.type, wr.burn > 0 ? 1 : wr.out > 0 ? 2 : 0, wr.owner];
  // fb/rubble: 8th field, flags (1: a catastrophic kill, the turret thrown clear)
  if (Number.isFinite(wr.x) && Number.isFinite(wr.z)) { row.push(+wr.x.toFixed(3), +wr.z.toFixed(3), +(wr.yaw || 0).toFixed(3)); if (wr.cat) row.push(1); }
  return row;
}

/** fb/rubble: a heap on the wire, after its tile: [kind, x, z, r, m, at, yaw, wreck type]. */
function rubbleWire(h) { return [h.k, h.x, h.z, h.r, h.m, h.at, h.yaw, h.w]; }

export function battlefieldSnapshot(g, vis, explored, memory = null, god = false) {
  const c = [], w = [], s = [], rb = [];
  if (god || !memory) {
    for (const [t, cr] of g.craters) if (vis[t] || explored[t]) c.push([t, cr.d]);
    for (const [t, list] of g.wrecks) if (vis[t] || explored[t]) for (const wr of list) w.push([t, ...wreckWire(wr)]);
    if (g.rubble) for (const [t, list] of g.rubble) if (vis[t] || explored[t]) for (const h of list) rb.push([t, ...rubbleWire(h)]);
  } else {
    for (const [t, known] of memory) {
      if (!explored[t] && !vis[t]) continue;
      if (known.crater > 0) c.push([t, known.crater]);
      for (const wr of known.wrecks || []) w.push([t, ...wr]);
      for (const h of known.rb || []) rb.push([t, ...h]);
    }
  }
  // smoke is seen where we can see; a dense screen also at the edge of what we see (it hides what is in it)
  for (const [t, sm] of g.smoke) if (vis[t] || (sm.d >= 0.6 && disk(t, 1).some((n) => vis[n]))) s.push([t, Math.round(sm.d * 10)]);
  const i = [], fp = [];
  if (god || !memory) {
    for (const [t, e] of g.intensity) if (e.st && (vis[t] || explored[t])) i.push([t, e.st]);
  } else {
    for (const [t, known] of memory) if (known.intensity && (vis[t] || explored[t])) i.push([t, known.intensity]);
  }
  for (const [t, f] of g.fieldPos) if (vis[t]) fp.push([t, f.o]);
  // impacts, scorch and wear: live where seen now, remembered elsewhere (never hidden fresh activity)
  const m = [], sc = [], wr = [];
  const WK = { tracked: 2, wheeled: 1, infantry: 0 };
  // each impact row ends with its heal level (percent of depth left); fully healed rows are left out
  const clock = healClock(g);
  const live = (t, x) => { const f = healWire(x.at, clock); if (f > 0) m.push([t, x.c, x.x, x.z, x.s, x.seed, f]); };
  if (god || !memory) {
    for (const [t, list] of g.impacts) if (vis[t] || explored[t]) for (const x of list) live(t, x);
    for (const [t, e] of g.scorch) if (vis[t] || explored[t]) sc.push([t, Math.round(e.v * 10)]);
    for (const [t, e] of g.wear) if (vis[t] || explored[t]) wr.push([t, Math.round(e.v * 10), WK[e.k] ?? 0]);
  } else {
    for (const [t, known] of memory) {
      if (!explored[t] && !vis[t]) continue;
      if (vis[t]) {
        for (const x of g.impacts.get(t) || []) live(t, x);
        const se = g.scorch.get(t), we = g.wear.get(t);
        if (se) sc.push([t, Math.round(se.v * 10)]);
        if (we) wr.push([t, Math.round(we.v * 10), WK[we.k] ?? 0]);
        continue;
      }
      for (const x of known.impacts || []) { const f = healWire(x[5], clock); if (f > 0) m.push([t, x[0], x[1], x[2], x[3], x[4], f]); }
      if (known.scorch) sc.push([t, known.scorch]);
      if (known.wear) wr.push([t, known.wear, WK[known.wk] ?? 0]);
    }
    for (const [t, e] of g.scorch) if (vis[t] && !memory.has(t)) sc.push([t, Math.round(e.v * 10)]);
    for (const [t, e] of g.wear) if (vis[t] && !memory.has(t)) wr.push([t, Math.round(e.v * 10), WK[e.k] ?? 0]);
  }
  const hs = [];
  for (const [t, e] of g.scars) if (!g.intensity.has(t) && (vis[t] || (explored[t] && (god || !memory || memory.has(t))))) hs.push([t, Math.round(e.v * 10)]);
  const { fb, bn } = wildfireSnapshot(g, vis, explored);
  const tk = tracksWire(g, vis, explored, memory, god);   // fb/forestdrive: worn edges per hex [tile, 6 x 2-bit levels]
  return { c, w, s, i, fp, m, sc, wr, hs, fb, bn, rb, tk };
}

export function serializeBattlefield(g) {
  return { v: 2, craters: [...g.craters.entries()], wrecks: [...g.wrecks.entries()], smoke: [...g.smoke.entries()], intensity: [...g.intensity.entries()], fieldPos: [...g.fieldPos.entries()],
    impacts: [...g.impacts.entries()], impactCount: g.impactCount || 0, scorch: [...g.scorch.entries()], wear: [...g.wear.entries()], scars: [...g.scars.entries()], wildfire: serializeWildfire(g),
    rubble: [...(g.rubble || new Map()).entries()], rubbleStats: g.rubbleStats || undefined, ruts: serializeRuts(g) };   // fb/rubble   // fb/forestdrive: ruts
}
export function restoreBattlefield(g, d) {
  bfInit(g);
  if (!d) return;
  g.craters = new Map(d.craters); g.wrecks = new Map(d.wrecks); g.smoke = new Map(d.smoke);
  g.intensity = new Map(d.intensity || []); g.fieldPos = new Map(d.fieldPos || []);
  // warzone format v2: older saves have no impact records, scorch or wear; craters still show
  // through their aggregate depth and new impacts start recording from here on
  g.impacts = new Map(d.impacts || []); g.impactCount = 0; for (const l of g.impacts.values()) g.impactCount += l.length; g.scorch = new Map(d.scorch || []); g.wear = new Map(d.wear || []); g.scars = new Map(d.scars || []);
  restoreWildfire(g, d.wildfire);
  // fb/rubble: the heaps and their indexes (older saves have none)
  g.rubble = new Map(d.rubble || []); g.rubbleCount = 0; g.rubbleStats = d.rubbleStats || undefined;
  for (const [t, l] of g.rubble) { g.rubbleCount += l.length; rubbleIndex(g, t); }
  restoreRuts(g, d.ruts);   // fb/forestdrive
  // forest hexes that reached their clearing passes but were not processed before the save
  for (const [t, r] of g.wear) if ((r.h || 0) >= FOREST_CLEAR.passes && g.world?.terr[t] === T.FOREST) (g.forestPending ??= new Set()).add(t);
}

/**
 * fixall (2026-12-27, user: "when a base is built restore the ground and remove the rubble"): a base founded or re-founded
 * (its headquarters placed) clears its footprint: the rubble heaps, shell craters, scorch, scars, ground wear and wrecks
 * within `reach` of its centre, so its plots read clearly again. Tiles in hex order (disk), deterministic. Returns the
 * number of tiles changed (the client plays a clean-up sweep over the same circle).
 */
export function clearBaseGround(g, t, x, z, reach = 2.6) {
  if (t < 0 || !g.craters) return 0;
  let changed = 0;
  for (const n of disk(t, 2)) {   // the compound and its ring of plots (hexes ~1.7 across)
    if (n < 0) continue;
    let hit = false;
    const rb = g.rubble?.get(n);
    if (rb) {
      const keep = rb.filter((h) => Math.hypot(h.x - x, h.z - z) > reach);
      if (keep.length !== rb.length) { g.rubbleCount -= rb.length - keep.length; if (keep.length) g.rubble.set(n, keep); else g.rubble.delete(n); rubbleIndex(g, n); g.rubbleVer++; hit = true; }
    }
    const wr = g.wrecks.get(n);
    if (wr) {
      const keep = wr.filter((w) => w.x === undefined || Math.hypot(w.x - x, w.z - z) > reach);
      if (keep.length !== wr.length) { if (keep.length) g.wrecks.set(n, keep); else g.wrecks.delete(n); hit = true; }
    }
    for (const m of [g.craters, g.impacts, g.scorch, g.scars, g.wear]) if (m?.has(n)) { m.delete(n); hit = true; }
    if (hit) { changed++; g.world.dirty?.add(n); }
  }
  if (changed) g.bfVer++;
  return changed;
}

