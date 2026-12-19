// BLIGHT creature behaviour (split out of horde.js, 2026-12-12; docs/blight/DESIGN.md §3-4).
//
// Shared flow fields (multi-source Dijkstra over the hex grid: 'soft' toward troops and structures, 'hard' toward
// defenses first, 'flank' around the players' guns, built only while flankers live), then one step per creature:
// target choice by role, telegraphed specials (Colossus slam and charge, Leaper pounce, Bloater swell and burst,
// Screamer shriek, Crawler climbing over barricades), surges that gather before they move, fan-out around targets,
// separation and wall-breaking. Infantry the Blight kills are queued to rise as husks (wound -> h.risings; horde.js
// raises them).
//
// Cost: creatures come from h.live (no scan of game.units); a creature with nothing to fight steers every other tick
// (staggered by id, moving twice as far), engaged ones every tick; target picks every 5 ticks; scratch arrays are
// reused (no per-tick allocation). Deterministic: game.rng is not even needed here (hashes of ids and ticks).

import { DT, N, T } from './constants.js';
import { NB, disk } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { damageActionTarget } from './actionCombat.js';
import { emit } from './combat.js';
import { CREATURES, HORDE, difficultyOf } from './hordeDefs.js';
import { burning, packContact, packShape, packStrikers, pileDrop, pileStep, wirePace } from './hordePacks.js';

/** Immobile Blight structures (hives and the Heart): no steering, not counted as creatures. */
export const isNest = (type) => type === 'blight_hive' || type === 'blight_heart';
export const FIELD_NONE = 7, FIELD_GOAL = 6;
export const MOVE = { move: 'infantry', radius: .12 };
const DEFS = new Map();   // radius -> { move, radius } for standing tests
export const defOf = (r) => { const k = Math.round(r * 1000); let d = DEFS.get(k); if (!d) DEFS.set(k, d = { move: 'infantry', radius: k / 1000 }); return d; };
export const r2 = (n) => Math.round(n * 100) / 100;
export const r3 = (n) => Math.round(n * 1000) / 1000;
// husks per man of an infantry squad the Blight wipes out (a 12-man rifle squad: ~2, an engineer: 1), × the tier's rise
const RISE_SHARE = .17;
// abilities in progress (u.abKind)
const AB = { none: 0, slam: 1, chargeWindup: 2, charging: 3, pounce: 4, swell: 5, shriek: 6, climb: 7 };
const AB_NAME = ['', 'slam', 'charge', 'charge', 'pounce', 'swell', 'shriek', 'climb'];
const STEER_NEAR = 4.5;       // within this of its target a creature steers straight at it (fans out around structures)
const FINAL_RUSH = .9;        // share of a wave's time limit after which every creature of that wave is frenzied
const FLANK_SHARE = 5;        // in a big wave one swarm creature in this many takes the flank field
const FLANK_COST = 3.2;       // the flank field's price of a hex inside the players' guns

/** Optional timing of the two heavy parts (tests / perf probes; never read by the simulation). */
export const PROFILE = { on: false, field: [], creatures: [], settled: [], sync: [], start: [] };

/** The creatures' share of a Blight tick: the shared flow fields on their cadence, then every creature. */
export function creaturesTick(game, h, time) {
  const p0 = PROFILE.on ? performance.now() : 0;
  const dirty = h.fieldsDirty === 1;   // a wall fell: let the swarm pour through the gap now
  if (dirty) h.fieldsDirty = 0;
  // 2026-12-14 (round 2): the fields are rebuilt in the background, FIELD.budget hexes a tick (fieldWork), so a rebuild
  // no longer lands on one tick (the horde step's p95/p99 spikes). Only a missing soft/hard field, or a breach (the soft
  // field: the swarm pours through the gap now), is built at once.
  const f = h.fields;
  if (dirty && f.jKind === 'soft') cancelJob(h);
  if (dirty || !f.soft) buildField(game, h, 'soft');
  if (!f.hard) buildField(game, h, 'hard');
  if (dirty) { wantField(h, 'hard'); if (flankersLive(h)) wantField(h, 'flank'); }
  if (game.tickN % 25 === 3) wantField(h, 'soft');
  if (game.tickN % 50 === 16) wantField(h, 'hard');
  if ((game.tickN % 50 === 41 || !f.flank && game.tickN % 10 === 3) && flankersLive(h)) wantField(h, 'flank');
  fieldWork(game, h);
  const p1 = PROFILE.on ? performance.now() : 0;
  creatureStep(game, h, time);
  if (PROFILE.on) { PROFILE.field.push(p1 - p0); PROFILE.creatures.push(performance.now() - p1); }
}

function flankersLive(h) {
  if (h.packs > 12) return true;   // big waves send a share of the swarm round the side
  for (const u of h.live.values()) if (u.hp > 0 && u.type === 'blight_leaper') return true;
  return false;
}

// ------------------------------------------------------------------ infection and damage

/** Damage dealt by a creature (strike, acid, slam, blast). Infantry it kills rise again; a structure it destroys opens a breach. */
export function wound(game, h, u, target, amount) {
  if (!target || target.hp <= 0) return;
  const d = target.isUnit ? ACTION_UNITS[target.type] : null;
  const infantry = d && d.move === 'infantry' && !d.horde && !d.air;
  damageActionTarget(game, target, u, amount, 'claws');
  if (!d) {
    if (target.hp <= 0) {
      emit(game, { k: 'horde', o: 'breach', a: target.tile, b: target.tile, bx: r3(target.x), bz: r3(target.z), ty: target.type });
      h.fieldsDirty = 1;
    }
    return;
  }
  if (target.hp <= 0) h.stats.lost++;
  if (!infantry) return;
  // a squad the Blight wipes out rises again: a husk for every ~7 men (a 12-man rifle squad: 2), at least one
  if (target.hp > 0 || (h.riseBudget ?? 6) <= 0) return;
  h.carry += Math.max(1, (d.men || 1) * RISE_SHARE * difficultyOf(h.diff).rise);
  const n = Math.floor(h.carry + 1e-9);
  if (n <= 0) return;
  h.carry = r3(h.carry - n);
  h.riseBudget = (h.riseBudget ?? 6) - n;
  h.risings.push({ at: r2(game.time + HORDE.riseDelay), x: r3(target.x), z: r3(target.z), n, from: target.type });
  emit(game, { k: 'horde', o: 'infect', a: target.tile, b: target.tile, bx: r3(target.x), bz: r3(target.z), d: n, ty: target.type });
}

/** Wounds every hostile ground target within `radius` of (x, z): units take `unitAmt`, structures `buildAmt`. */
function area(game, h, u, x, z, radius, unitAmt, buildAmt, skip = null) {
  const near = game.targets.query(x, z, radius + .6, NEAR);
  AREA.length = 0;
  for (let i = 0; i < near.length; i++) AREA.push(near[i]);   // wound() may query again: work on a copy (reused)
  for (let i = 0; i < AREA.length; i++) {
    const v = AREA[i];
    if (v === skip || v.hp <= 0 || v.inside || !game.hostile(u.owner, v.owner)) continue;
    if (v.isUnit && ACTION_UNITS[v.type]?.air && (v.altitude || 0) > .05) continue;
    const dx = dxBetween(x, v.x), dz = v.z - z;
    if (Math.hypot(dx, dz) > radius + (v.radius || 0)) continue;
    const amt = v.isUnit ? unitAmt : buildAmt;
    if (amt > 0) wound(game, h, u, v, amt);
  }
  AREA.length = 0;
}

/** A bloater that died before it could swell: it pops short (horde.js noteDeaths calls this for blight_bloater). */
export function deathBurst(game, h, u) {
  const c = CREATURES.blight_bloater, b = c.blast;
  blast(game, h, u, b.dud ?? .35, 1);
}

function blast(game, h, u, strength, dud) {
  const c = CREATURES[u.type], b = c.blast, scale = u.dmg / (c.dmg || 1);
  const r = b.radius * (dud ? .7 : 1) * (1 + .1 * (u.elite || 0));
  const tile = tileAt(u.x, u.z);
  emit(game, { k: 'horde', o: 'blast', a: tile, b: tile, s: u.id, bx: r3(u.x), bz: r3(u.z), r: r2(r), h: dud ? 1 : 0, ty: u.type });
  area(game, h, u, u.x, u.z, r, b.dmg * scale * strength, b.dmg * scale * strength * b.vsB);
}

// ------------------------------------------------------------------ flow fields

// Scratch for the field search (N is fixed per process).
let FW = null, HEAP_T = null, HEAP_K = null, WANT = null, DANGER = null;
function heapPush(n, t, k) {
  if (n >= HEAP_T.length) { const t2 = new Int32Array(HEAP_T.length * 2); t2.set(HEAP_T); HEAP_T = t2; const k2 = new Float64Array(HEAP_K.length * 2); k2.set(HEAP_K); HEAP_K = k2; }
  let i = n;
  while (i > 0) { const p = (i - 1) >> 1; if (HEAP_K[p] < k || HEAP_K[p] === k && HEAP_T[p] <= t) break; HEAP_T[i] = HEAP_T[p]; HEAP_K[i] = HEAP_K[p]; i = p; }
  HEAP_T[i] = t; HEAP_K[i] = k;
  return n + 1;
}
function heapPop(n) {
  const t = HEAP_T[0], k = HEAP_K[0];
  n--;
  if (n > 0) {
    const lt = HEAP_T[n], lk = HEAP_K[n];
    let i = 0;
    for (;;) {
      let c = 2 * i + 1;
      if (c >= n) break;
      if (c + 1 < n && (HEAP_K[c + 1] < HEAP_K[c] || HEAP_K[c + 1] === HEAP_K[c] && HEAP_T[c + 1] < HEAP_T[c])) c++;
      if (lk < HEAP_K[c] || lk === HEAP_K[c] && lt <= HEAP_T[c]) break;
      HEAP_T[i] = HEAP_T[c]; HEAP_K[i] = HEAP_K[c]; i = c;
    }
    HEAP_T[i] = lt; HEAP_K[i] = lk;
  }
  POP.t = t; POP.k = k;
  return n;
}
const POP = { t: 0, k: 0 };

const isDefense = (b) => { const def = ACTION_BUILDINGS[b.type]; return !!(def?.attack || def?.armor === 'fortified' || b.type === 'barricade'); };

/** Hexes inside the players' guns (armed structures and ground units), for the flank field. */
function markDanger(game, h) {
  DANGER.fill(0);
  for (const b of game.buildings.values()) {
    const owner = game.civs[b.owner];
    if (!owner || owner.horde || !owner.alive || b.hp <= 0) continue;
    const def = ACTION_BUILDINGS[b.type];
    if (!def?.attack || !def.range) continue;
    for (const t of disk(b.tile, Math.min(5, Math.ceil(def.range / 1.73)))) DANGER[t] = 1;
  }
  for (const u of game.units.values()) {
    if (u.owner === h.civ || u.hp <= 0 || u.inside || u.tile < 0) continue;
    const d = ACTION_UNITS[u.type];
    if (!d || d.air || !d.weapon || !game.civs[u.owner] || game.civs[u.owner].horde) continue;
    const r = Math.min(3, Math.round((d.range || 2) / 1.73));
    DANGER[u.tile] = 1;
    for (let k = 0; k < 6 && r > 0; k++) { const m = NB[u.tile * 6 + k]; if (m >= 0) DANGER[m] = 1; }
  }
}

/**
 * One shared flow field: for every hex, the neighbour direction (0-5) that leads toward the nearest source (6 at a
 * source, 7 unreached). Sources: 'soft' = player structures and ground troops; 'hard' = player structures, defenses
 * first; 'flank' = as soft, with hexes inside the players' guns FLANK_COST times dearer (the long way round). Built
 * from the navigation's public coarse costs, so it honours rivers, cliffs, mountains, bridges and crowded compounds.
 *
 * buildField builds one at once (module scratch: nothing spans ticks). The background build (fieldWork) runs one
 * queued kind at a time on the match's own scratch, FIELD.budget settled hexes a tick, into a spare buffer that is
 * swapped in when done. Its state lives in h.fields (jKind, jN, jWant, jSettled and, while a build runs, the byte
 * views jDir, jFW, jWANT, jDanger, jHT, jHK), so a save taken mid-build restores it exactly.
 */
export function buildField(game, h, kind) {
  const t0 = PROFILE.on ? performance.now() : 0;
  SYNC ??= scratchSet();
  bind(SYNC);
  const dir = h.fields[kind] || new Uint8Array(N);
  const st = SYNC_JOB;
  if (!startSearch(game, h, kind, dir, st)) return;
  search(game, h, kind, dir, st, Infinity);
  unbind(SYNC);
  if (PROFILE.on) PROFILE.settled.push(st.settled);
  h.fields[kind] = dir;
  h.fields[kind + 'At'] = game.tickN;
  if (PROFILE.on) PROFILE.sync.push(performance.now() - t0);
}

/** Hexes a background field build settles per tick (~1 ms on the reference PC); tests lower it to make builds span ticks. */
export const FIELD = { budget: 1500 };
let SYNC = null;
const SYNC_JOB = { n: 0, want: 0, settled: 0 };

function scratchSet(fw, want, danger, ht, hk) {
  const s = { FW: fw ? new Float64Array(fw.buffer, fw.byteOffset, fw.byteLength / 8) : new Float64Array(N), WANT: want || new Uint8Array(N),
    DANGER: danger || new Uint8Array(N), HT: ht ? new Int32Array(ht.buffer, ht.byteOffset, ht.byteLength / 4) : new Int32Array(N * 2),
    HK: hk ? new Float64Array(hk.buffer, hk.byteOffset, hk.byteLength / 8) : new Float64Array(N * 2), fwB: null, htB: null, hkB: null, dir: null };
  views(s);
  return s;
}
function views(s) {
  s.fwB = new Uint8Array(s.FW.buffer, s.FW.byteOffset, s.FW.byteLength);
  s.htB = new Uint8Array(s.HT.buffer, s.HT.byteOffset, s.HT.byteLength);
  s.hkB = new Uint8Array(s.HK.buffer, s.HK.byteOffset, s.HK.byteLength);
}
function bind(s) { FW = s.FW; WANT = s.WANT; DANGER = s.DANGER; HEAP_T = s.HT; HEAP_K = s.HK; }
/** The heap may have grown while bound: keep the larger arrays (and their byte views). */
function unbind(s) { if (HEAP_T !== s.HT || HEAP_K !== s.HK) { s.HT = HEAP_T; s.HK = HEAP_K; views(s); } }

/** Queue a background rebuild of a field kind (no-op while it is queued or being built). */
function wantField(h, kind) {
  const f = h.fields;
  if (f.jKind !== kind && !f.q.includes(kind)) f.q.push(kind);
}

/** The match's background-build scratch (transient h.fb), rebuilt from the saved byte views after a restore. */
function jobScratch(h) {
  if (h.fb) return h.fb;
  const f = h.fields;
  h.fb = f.jKind ? scratchSet(f.jFW, f.jWANT, f.jDanger, f.jHT, f.jHK) : scratchSet();
  h.fb.dir = f.jKind ? f.jDir : null;
  return h.fb;
}

/** One tick of background field building: continue the build in progress, else start the next queued kind. */
function fieldWork(game, h) {
  const f = h.fields;
  if (!f.jKind && !f.q.length) return;
  const s = jobScratch(h);
  bind(s);
  const st = JOB;
  if (!f.jKind) {
    // a fresh build starts from a clean scratch (the heap's stale tail and an old flank's danger map are saved with a
    // build in progress: a restored match, whose scratch starts clean, must hold the same bytes)
    if (f.q.length) {
      if (s.HT.length !== N * 2) { s.HT = new Int32Array(N * 2); s.HK = new Float64Array(N * 2); views(s); bind(s); }
      else { s.HT.fill(0); s.HK.fill(0); }
      s.DANGER.fill(0);
    }
    while (f.q.length) {
      const kind = f.q.shift();
      s.dir ??= new Uint8Array(N);
      const t0 = PROFILE.on ? performance.now() : 0;
      const ok = startSearch(game, h, kind, s.dir, st);
      if (PROFILE.on) PROFILE.start.push(performance.now() - t0);
      if (!ok) continue;
      f.jKind = kind;
      f.jDir = s.dir; f.jFW = s.fwB; f.jWANT = s.WANT; f.jDanger = s.DANGER;
      break;
    }
    if (!f.jKind) { unbind(s); return; }
  } else { st.n = f.jN; st.want = f.jWant; st.settled = f.jSettled; }
  const done = search(game, h, f.jKind, s.dir, st, FIELD.budget);
  unbind(s);
  if (!done) {
    f.jN = st.n; f.jWant = st.want; f.jSettled = st.settled; f.jHT = s.htB; f.jHK = s.hkB;
    return;
  }
  if (PROFILE.on) PROFILE.settled.push(st.settled);
  const kind = f.jKind, old = f[kind];
  f[kind] = s.dir;
  f[kind + 'At'] = game.tickN;
  s.dir = old || null;
  cancelJob(h);
}
const JOB = { n: 0, want: 0, settled: 0 };

function cancelJob(h) {
  const f = h.fields;
  f.jKind = ''; f.jN = 0; f.jWant = 0; f.jSettled = 0;
  f.jDir = null; f.jFW = null; f.jWANT = null; f.jDanger = null; f.jHT = null; f.jHK = null;
}

/** Seeds a search into dir (the bound scratch). False when nothing moves and the field exists (keep the old one). */
function startSearch(game, h, kind, dir, st) {
  const f = h.fields;
  // nothing to steer: keep the old field (saves the work during the build-up)
  let movers = !!(h.m && h.m.nAct > 0);   // the Mire's field (mire.js) steers by these fields too
  if (!movers) for (const u of h.live.values()) if (u.hp > 0 && u.spd > 0) { movers = true; break; }
  if (!movers && f[kind]) return false;
  dir.fill(FIELD_NONE);
  FW.fill(Infinity);
  // the search stops once every creature's hex is settled (with a floor, so fresh spawns nearby are covered too):
  // hexes beyond them keep 'unreached' and a creature that wanders there steers at the nearest structure
  WANT.fill(0);
  let want = 0;
  for (const u of h.live.values()) if (u.hp > 0 && u.spd > 0 && u.tile >= 0 && !WANT[u.tile]) { WANT[u.tile] = 1; want++; }
  for (const v of h.hives) if (!WANT[v.tile]) { WANT[v.tile] = 1; want++; }
  if (h.m) for (let i = 0; i < h.m.nAct; i++) { const t = h.m.ACT[i]; if (!WANT[t]) { WANT[t] = 1; want++; } }
  if (kind === 'flank') markDanger(game, h);
  let n = 0;
  for (const b of game.buildings.values()) {
    const owner = game.civs[b.owner];
    if (!owner || owner.horde || !owner.alive || b.tile < 0 || ACTION_BUILDINGS[b.type]?.passable) continue;   // wire is crossed, not hunted
    const w = kind === 'hard' ? (isDefense(b) ? 0 : 4) : 0;
    if (w < FW[b.tile]) { FW[b.tile] = w; dir[b.tile] = FIELD_GOAL; n = heapPush(n, b.tile, w); }
  }
  if (kind !== 'hard') for (const u of game.units.values()) {
    if (u.inside || u.hp <= 0 || u.owner === h.civ || u.tile < 0) continue;
    const owner = game.civs[u.owner];
    if (!owner || owner.horde || ACTION_UNITS[u.type]?.air) continue;
    if (.5 < FW[u.tile]) { FW[u.tile] = .5; dir[u.tile] = FIELD_GOAL; n = heapPush(n, u.tile, .5); }
  }
  st.n = n; st.want = want; st.settled = 0;
  return true;
}

/** Runs the bound search for up to `budget` settled hexes. True when it is finished. */
function search(game, h, kind, dir, st, budget) {
  const flank = kind === 'flank';
  let n = st.n, want = st.want, settled = st.settled;
  const stop = settled + budget;
  const nav = game.nav;
  const fast = typeof nav.centreCost === 'function' && typeof nav.crowding === 'function' && typeof nav.edgeOk === 'function';
  let done = true;
  while (n > 0) {
    if (settled >= stop) { done = false; break; }
    n = heapPop(n);
    const t = POP.t, wt = POP.k;
    if (wt > FW[t]) continue;
    settled++;
    if (WANT[t]) { WANT[t] = 0; if (--want <= 0 && settled > 600) break; }
    // the price of entering t (same for every neighbour stepping into it)
    let enter = NaN;
    for (let d = 0; d < 6; d++) {
      const m = NB[t * 6 + d];
      if (m < 0) continue;
      let c;
      if (fast) {
        if (!Number.isFinite(nav.centreCost(m, MOVE)) || !nav.edgeOk(m, t, MOVE)) continue;
        if (enter !== enter) {
          enter = nav.centreCost(t, MOVE);
          if (Number.isFinite(enter)) { const crowd = nav.crowding(t, MOVE); if (crowd >= 1) enter *= 4; else if (crowd > 0) enter *= 1 + crowd * 1.6; }
          if (flank && DANGER[t]) enter *= FLANK_COST;
        }
        c = enter;
      } else { c = nav.stepCost(m, t, MOVE); if (flank && DANGER[t]) c *= FLANK_COST; }
      if (!Number.isFinite(c)) continue;
      const w = wt + c;
      if (w >= FW[m]) continue;
      FW[m] = w;
      // direction from m to t
      let back = 0;
      for (let e = 0; e < 6; e++) if (NB[m * 6 + e] === t) { back = e; break; }
      dir[m] = back;
      n = heapPush(n, m, w);
    }
  }
  st.n = n; st.want = want; st.settled = settled;
  return done;
}

// ------------------------------------------------------------------ creatures

const NEAR = [], AREA = [], ANCHORS = [];
let anchorsTick = -1;

export function creatureStep(game, h, time) {
  const limit = h.phase === 'wave' ? (h.waveLimit || HORDE.maxWaveSeconds + 2.5 * h.wave) : 0;
  const rush = limit > 0 && limit < 1e8 && time - h.waveStart > limit * FINAL_RUSH;
  for (const u of h.live.values()) {
    if (u.hp <= 0 || isNest(u.type) || game.units.get(u.id) !== u) continue;
    const c = CREATURES[u.type];
    if (!c) continue;
    if (rush && u.wave === h.wave && u.frenzyUntil < time + .2) u.frenzyUntil = r2(time + 1);
    // an ability in progress: hold the pose until it resolves
    if (u.abKind) { abilityStep(game, h, u, c, time); continue; }
    // packs (hordePacks.js): merge / split, then trample, burning ground and wire, each on its own cadence
    if (c.pack) {
      packShape(game, h, u, time);
      if (u.hp <= 0) continue;
      packContact(game, h, u, time);
      if (u.hp <= 0) continue;
    }
    // targets: re-chosen twice a second (staggered by id), kept while valid
    const pick = (game.tickN + u.id) % 5 === 0;
    let target = u.hTarget ? game.units.get(u.hTarget) || game.buildings.get(u.hTarget) : null;
    if (target && (target.hp <= 0 || target.inside || !game.hostile(u.owner, target.owner) || distance(u, target) > c.aggro + 2.5)) { target = null; u.hTarget = 0; }
    if (pick) { target = pickTarget(game, h, u, c, target); u.hTarget = target ? target.id : 0; }
    u.target = target ? target.id : 0;
    let reach = Infinity;
    if (target) reach = distance(u, target) - (target.isUnit ? target.radius || .12 : target.radius || .3) - u.radius;
    // the specials: begin a telegraphed move when its moment comes
    if (pick && time >= (u.abReady || 0) && special(game, h, u, c, target, reach, time)) continue;
    if (target && reach <= c.reach) {
      u.vx = u.vz = u.speed = 0;
      u.yaw = r3(Math.atan2(dxBetween(u.x, target.x), target.z - u.z));
      if (c.role === 'boss') { if (time >= u.readyAt) beginSlam(game, h, u, c, target, time); }
      else if (c.role === 'bomber' && !target.isUnit) { /* against a structure it only swells (special) */ }
      else if (time >= u.readyAt) strike(game, h, u, c, target, time);
      continue;
    }
    // a surge: gather at the rally point until the group's hold ends (a fight close by breaks it)
    if (u.holdUntil && time < u.holdUntil && !(target && reach < 1.5)) {
      const dx = dxBetween(u.x, u.rallyX), dz = u.rallyZ - u.z;
      if (dx * dx + dz * dz > .36) step(game, h, u, c, u.rallyX, u.rallyZ, null, time, 1);
      else { u.vx = u.vz = u.speed = 0; }
      continue;
    }
    if (u.holdUntil) u.holdUntil = 0;
    // a creature with nothing close steers on alternate ticks (staggered by id), moving twice as far
    const engaged = target && reach < STEER_NEAR + 1;
    if (!engaged && (game.tickN + u.id) % 2 === 1) continue;
    const mul = engaged ? 1 : 2;
    let tx, tz;
    if (c.role === 'support' && target && reach < (c.shriek?.keep ?? 3.4)) {
      // a screamer keeps behind the swarm: back off from what it has found
      tx = u.x - dxBetween(u.x, target.x); tz = u.z - (target.z - u.z);
    } else if (target && reach < STEER_NEAR) {
      // fan out: structures are surrounded (each creature its own side), troops are rushed straight
      if (!target.isUnit) {
        const a = (u.id * 2.39996) % (Math.PI * 2), rr = (target.radius || .3) + u.radius + .05;
        tx = target.x + Math.sin(a) * rr; tz = target.z + Math.cos(a) * rr;
      } else { tx = target.x; tz = target.z; }
    } else if (u.lw > 0 && laneTarget(h, u, time)) {
      // lane maps (horde.js): down the lane's waypoints to its gate, spread across the lane, then the flow fields
      tx = LT.x; tz = LT.z;
    } else {
      const field = fieldFor(h, u, c);
      const d = field ? field[u.tile] : FIELD_NONE;
      if (d < 6) {
        const m = NB[u.tile * 6 + d];
        // aim past the next hex centre with a per-creature (and per-lane) offset, so a swarm spreads over the corridor
        const off = ((u.id * .618034) % 1 - .5) * .7 + ((u.lane || 0) - 1) * .35;
        const ax = dxBetween(u.x, TILE_X[m]), az = TILE_Z[m] - u.z, al = Math.hypot(ax, az) || 1;
        tx = TILE_X[m] - az / al * off; tz = TILE_Z[m] + ax / al * off;
      } else {
        const best = nearestAnchor(game, h, u);
        if (!best) { u.vx = u.vz = u.speed = 0; continue; }
        tx = best.x; tz = best.z;
      }
    }
    step(game, h, u, c, tx, tz, target, time, mul);
  }
}

const LT = { x: 0, z: 0 };
/**
 * The lane waypoint a creature heads for (into LT), each creature on its own line across the lane (an offset along the
 * stretch's normal, up to a quarter of the lane's half-width). A waypoint is passed once the creature is level with it;
 * past the gate (the last one), or LANE_STALL s without reaching the next waypoint (pushed off the lane, a wreck or a
 * wall in the way), u.lw is 0 and the creature hunts on the flow fields. False: no lane to follow.
 */
const LANE_STALL = 25;
function laneTarget(h, u, time) {
  const L = h.lanes?.[u.lane];
  if (!L) { u.lw = 0; return false; }
  if (time - (u.lwAt || 0) > LANE_STALL) { u.lw = 0; return false; }
  for (;;) {
    const w = L.path[u.lw - 1];
    if (!w) { u.lw = 0; return false; }
    // level with it (along the stretch's direction), or close: on to the next
    const along = dxBetween(w[0], u.x) * w[3] - (u.z - w[1]) * w[2];
    const off = ((u.id * .618034) % 1 - .5) * .5 * L.width;
    const x = w[0] + w[2] * off, z = w[1] + w[3] * off;
    const dx = dxBetween(u.x, x), dz = z - u.z;
    if (along > -.8 || dx * dx + dz * dz < 2.25) { u.lw = u.lw < L.path.length ? u.lw + 1 : 0; u.lwAt = time; if (!u.lw) return false; continue; }
    LT.x = x; LT.z = z;
    return true;
  }
}

function fieldFor(h, u, c) {
  const f = h.fields;
  if (c.role === 'brute' || c.role === 'boss' || c.role === 'bomber') return f.hard || f.soft;
  if (c.role === 'leaper') return f.flank || f.soft;
  if (c.role === 'swarm' && f.flank && h.packs > 12 && u.id % FLANK_SHARE === 0) return f.flank;
  return f.soft;
}

function nearestAnchor(game, h, u) {
  if (anchorsTick !== game.tickN) {
    anchorsTick = game.tickN;
    ANCHORS.length = 0;
    for (const b of game.buildings.values()) if (!game.civs[b.owner]?.horde && game.civs[b.owner]?.alive && !ACTION_BUILDINGS[b.type]?.passable) ANCHORS.push(b);
    if (!ANCHORS.length) for (const v of game.units.values()) if (v.owner !== h.civ && v.hp > 0 && !v.inside) ANCHORS.push(v);
  }
  let best = null, bd = Infinity;
  for (let i = 0; i < ANCHORS.length; i++) { const a = ANCHORS[i], d = distance(u, a); if (d < bd) { bd = d; best = a; } }
  return best;
}

/** The best target in reach of the creature's senses for its role, or the current one. */
function pickTarget(game, h, u, c, current) {
  const near = game.targets.query(u.x, u.z, c.aggro, NEAR);
  let best = null, bestScore = Infinity;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v.hp <= 0 || v.inside || v.owner === h.civ || !game.hostile(u.owner, v.owner)) continue;
    if (!v.isUnit && ACTION_BUILDINGS[v.type]?.passable) continue;   // wire: crossed, never hunted
    const vd = v.isUnit ? ACTION_UNITS[v.type] : null;
    if (vd?.air && (v.altitude || 0) > .05) continue;
    const d = distance(u, v);
    if (d > c.aggro) continue;
    let score = d;
    if (c.role === 'brute' || c.role === 'boss' || c.role === 'bomber') {
      if (v.isUnit) score += c.role === 'boss' ? 1 : c.role === 'bomber' ? 3 : 2.2;
      else if (isDefense(v)) score -= 1.2;
    } else if (c.role === 'leaper') {
      if (!v.isUnit) score += 4;   // a leaper hunts men
      else if (vd?.move === 'infantry') score -= 1;
    } else {
      if (!v.isUnit) score += 1.6;   // swarms and spitters want soft targets: troops first
      else if (vd?.move === 'infantry') score -= .5;
    }
    if (current && v.id === current.id) score -= .6;   // stickiness
    if (score < bestScore || score === bestScore && best && v.id < best.id) { bestScore = score; best = v; }
  }
  return best || current;
}

// ------------------------------------------------------------------ telegraphed specials

// Event fields reuse the decoder's existing keys (Unity CombatEvent): ty = the ability, f = seconds, r = radius / width, h = a dud.
function windup(game, u, kind, x, z, r, d) {
  u.abKind = kind; u.abUntil = r2(game.time + d); u.abX = r3(x); u.abZ = r3(z);
  u.vx = u.vz = u.speed = 0;
  const a = tileAt(u.x, u.z), b = tileAt(x, z);
  emit(game, { k: 'horde', o: 'windup', a, b: b >= 0 ? b : a, s: u.id, ty: AB_NAME[kind], ax: r3(u.x), az: r3(u.z), bx: r3(x), bz: r3(z), r: r2(r), f: r2(d) });
}

/** Starts a creature's special move when its moment has come. Returns true when it did (the creature waits this tick). */
function special(game, h, u, c, target, reach, time) {
  switch (c.role) {
    case 'boss': {
      const ch = c.charge;
      if (!ch || !target || target.isUnit && !isDefenseNear(game, target)) return false;
      const d = distance(u, target);
      if (d < ch.min || d > ch.range) return false;
      windup(game, u, AB.chargeWindup, target.x, target.z, ch.width, ch.windup);
      u.yaw = r3(Math.atan2(dxBetween(u.x, target.x), target.z - u.z));
      return true;
    }
    case 'leaper': {
      const p = c.pounce;
      if (!target || !target.isUnit) return false;
      const d = distance(u, target);
      if (d < p.min || d > p.range) return false;
      windup(game, u, AB.pounce, target.x, target.z, .45, p.windup);
      u.yaw = r3(Math.atan2(dxBetween(u.x, target.x), target.z - u.z));
      return true;
    }
    case 'bomber': {
      const b = c.blast;
      if (!target) return false;
      if (!target.isUnit ? reach > c.reach + .3 : crowdAround(game, u, b.radius) < 3) return false;
      windup(game, u, AB.swell, u.x, u.z, b.radius * (1 + .1 * (u.elite || 0)), b.windup);
      return true;
    }
    case 'support': {
      const s = c.shriek;
      if (!target && h.phase !== 'wave') return false;
      let kin = 0;
      for (const v of h.live.values()) {
        if (v === u || v.hp <= 0 || isNest(v.type)) continue;
        const dx = dxBetween(u.x, v.x), dz = v.z - u.z;
        if (dx * dx + dz * dz <= s.radius * s.radius && (kin += Math.max(1, v.n || 1)) >= 4) break;
      }
      if (kin < 4) return false;
      windup(game, u, AB.shriek, u.x, u.z, s.radius, s.windup);
      return true;
    }
  }
  return false;
}

function isDefenseNear(game, v) {
  const t = v.tile;
  if (t < 0) return false;
  for (const b of game.obstaclesAtTile(t)) if (b.hp > 0 && isDefense(b)) return true;
  return false;
}

function crowdAround(game, u, radius) {
  const near = game.targets.query(u.x, u.z, radius, NEAR);
  let n = 0;
  for (let i = 0; i < near.length; i++) { const v = near[i]; if (v.isUnit && v.hp > 0 && !v.inside && game.hostile(u.owner, v.owner)) n++; }
  return n;
}

function beginSlam(game, h, u, c, target, time) {
  u.readyAt = r2(time + c.cd);
  windup(game, u, AB.slam, u.x, u.z, c.slam, c.slamWindup ?? .9);
}

/** An ability in progress: wait out its wind-up, then resolve it (a charge then runs until it ends). */
function abilityStep(game, h, u, c, time) {
  const kind = u.abKind;
  if (kind === AB.charging) { chargeStep(game, h, u, c, time); return; }
  u.vx = u.vz = u.speed = 0;
  if (time < u.abUntil) return;
  u.abKind = AB.none;
  u.lastCombat = time;
  switch (kind) {
    case AB.slam: {
      // the slam lands on whatever is still inside the ring (side-step it)
      const tile = tileAt(u.x, u.z);
      emit(game, { k: 'horde', o: 'slam', a: tile, b: tile, s: u.id, t: u.target || 0, ax: r3(u.x), az: r3(u.z), bx: r3(u.x), bz: r3(u.z), r: c.slam, ty: u.type });
      area(game, h, u, u.x, u.z, c.slam, u.dmg, u.dmg * c.vsB);
      break;
    }
    case AB.chargeWindup: {
      const ch = c.charge, dx = dxBetween(u.x, u.abX), dz = u.abZ - u.z, l = Math.hypot(dx, dz) || 1;
      // run on past the target point: the charge goes until its range is spent or something solid stops it
      u.abX = r3(dx / l); u.abZ = r3(dz / l);
      u.abKind = AB.charging; u.abUntil = r2(time + ch.range / ch.speed);
      const tile = tileAt(u.x, u.z);
      emit(game, { k: 'horde', o: 'charge', a: tile, b: tileAt(wrapX(u.x + u.abX * ch.range), u.z + u.abZ * ch.range), s: u.id, ax: r3(u.x), az: r3(u.z),
        bx: r3(wrapX(u.x + u.abX * ch.range)), bz: r3(u.z + u.abZ * ch.range) });
      u.abReady = r2(time + ch.cd);
      break;
    }
    case AB.pounce: {
      const p = c.pounce;
      const land = game.nav.nearest({ x: wrapX(u.abX), z: u.abZ }, defOf(u.radius), 1);
      if (land && tileAt(land.x, land.z) >= 0) {
        const ox = u.x, oz = u.z, tile = tileAt(ox, oz);
        u.x = r3(land.x); u.z = r3(land.z); u.tile = tileAt(u.x, u.z);
        game.movers.moved(u, ox, oz);
        emit(game, { k: 'horde', o: 'pounce', a: tile, b: u.tile, s: u.id, ax: r3(ox), az: r3(oz), bx: u.x, bz: u.z });
        const target = u.hTarget ? game.units.get(u.hTarget) : null;
        if (target && target.hp > 0 && distance(u, target) < .7) {
          wound(game, h, u, target, u.dmg * p.dmg);
          if (target.hp > 0) target.pinnedUntil = r2(time + p.pin);
        }
      }
      u.abReady = r2(time + p.cd);
      u.readyAt = r2(time + .6);
      break;
    }
    case AB.swell: {
      blast(game, h, u, 1, 0);
      u.burst = 1;
      u.hp = 0;   // spent: horde.js noteDeaths removes it without a kill
      break;
    }
    case AB.shriek: {
      const s = c.shriek, until = r2(time + s.duration);
      const tile = tileAt(u.x, u.z);
      emit(game, { k: 'horde', o: 'shriek', a: tile, b: tile, s: u.id, bx: r3(u.x), bz: r3(u.z), r: s.radius, f: s.duration });
      for (const v of h.live.values()) {
        if (v.hp <= 0 || isNest(v.type)) continue;
        const dx = dxBetween(u.x, v.x), dz = v.z - u.z;
        if (dx * dx + dz * dz <= s.radius * s.radius && v.frenzyUntil < until) v.frenzyUntil = until;
      }
      u.abReady = r2(time + s.cd);
      break;
    }
    case AB.climb: {
      const land = game.nav.nearest({ x: wrapX(u.abX), z: u.abZ }, defOf(u.radius), .8);
      if (land && tileAt(land.x, land.z) >= 0) {
        const ox = u.x, oz = u.z;
        u.x = r3(land.x); u.z = r3(land.z); u.tile = tileAt(u.x, u.z);
        game.movers.moved(u, ox, oz);
      }
      u.blocked = 0;
      u.abReady = r2(time + 2);
      break;
    }
  }
}

/** A Colossus charging: straight and fast, trampling what it runs through, stopped by the first structure (which it rams). */
function chargeStep(game, h, u, c, time) {
  const ch = c.charge, sp = u.spd / Math.max(.01, c.speed) * ch.speed;
  const ox = u.x, oz = u.z;
  const nx = wrapX(u.x + u.abX * sp * DT), nz = u.z + u.abZ * sp * DT;
  const stop = time >= u.abUntil;
  if (!stop && game.nav.canStand(nx, nz, defOf(u.radius))) {
    u.x = r3(nx); u.z = r3(nz); u.vx = r3(u.abX * sp); u.vz = r3(u.abZ * sp); u.speed = r3(sp);
    u.yaw = r3(Math.atan2(u.abX, u.abZ));
    const tile = tileAt(u.x, u.z);
    if (tile >= 0) u.tile = tile;
    game.movers.moved(u, ox, oz);
    // trample: each unit in the path is hit once per charge
    const near = game.targets.query(u.x, u.z, ch.width + u.radius, NEAR);
    AREA.length = 0;
    for (let i = 0; i < near.length; i++) { const v = near[i]; if (v.isUnit && v.hp > 0 && !v.inside && v.trampledBy !== u.id + u.abUntil && game.hostile(u.owner, v.owner)) AREA.push(v); }
    for (let i = 0; i < AREA.length; i++) {
      const v = AREA[i];
      if (ACTION_UNITS[v.type]?.air && (v.altitude || 0) > .05) continue;
      v.trampledBy = u.id + u.abUntil;
      wound(game, h, u, v, u.dmg * ch.dmg * .6);
    }
    AREA.length = 0;
    return;
  }
  // stopped: by the end of its run, or by something solid (ram it)
  u.abKind = AB.none; u.vx = u.vz = u.speed = 0;
  if (!stop) {
    const t = tileAt(nx, nz);
    const list = t >= 0 ? game.obstaclesAtTile(t) : null;
    if (list) for (const b of list) if (b.hp > 0 && game.hostile(u.owner, b.owner)) { wound(game, h, u, b, u.dmg * ch.dmg * c.vsB); u.hTarget = b.id; break; }
  }
  u.readyAt = r2(time + 1);
}

// ------------------------------------------------------------------ strikes and steering

function strike(game, h, u, c, target, time) {
  const frenzy = u.frenzyUntil > time, s = CREATURES.blight_screamer.shriek;
  u.readyAt = r2(time + c.cd * (.9 + ((u.id * 7 + game.tickN) % 5) * .05) / (frenzy ? s.speed : 1));
  u.lastCombat = time;
  // a pack strikes with the bodies that fit round its target (hordePacks.packStrikers)
  const dmg = u.dmg * (frenzy ? s.dmg : 1) * (c.pack ? packStrikers(u, target, c.role === 'ranged') : 1);
  const tile = target.tile;
  if (c.role === 'ranged') {
    emit(game, { k: 'horde', o: 'spit', a: u.tile, b: tile, s: u.id, t: target.id, ax: r3(u.x), az: r3(u.z), bx: r3(target.x), bz: r3(target.z), ty: u.type });
    wound(game, h, u, target, dmg * (target.isUnit ? 1 : c.vsB));
    // acid splash on whatever else stands close to the target
    area(game, h, u, target.x, target.z, c.splash, dmg * .45, 0, target);
    return;
  }
  emit(game, { k: 'horde', o: 'strike', a: u.tile, b: tile, s: u.id, t: target.id, ax: r3(u.x), az: r3(u.z), bx: r3(target.x), bz: r3(target.z), ty: u.type });
  wound(game, h, u, target, dmg * (target.isUnit ? 1 : c.vsB));
}

const PACE = { [T.FOREST]: .8, [T.HILLS]: .82, [T.MARSH]: .72, [T.DESERT]: .95, [T.TUNDRA]: .92 };
const TURNS = [0, .55, -.55, 1.2, -1.2];
const TURN_C = TURNS.map(Math.cos), TURN_S = TURNS.map(Math.sin);
function step(game, h, u, c, tx, tz, target, time, mul) {
  let dx = dxBetween(u.x, tx), dz = tz - u.z;
  const len = Math.hypot(dx, dz);
  if (len < 1e-4) { u.vx = u.vz = u.speed = 0; return; }
  dx /= len; dz /= len;
  // twitch: the heading jitters a little, differently per creature (the swarm never marches in step)
  const jitter = Math.sin(time * (2.3 + (u.id % 7) * .37) + u.id) * (c.role === 'swarm' ? .32 : .14);
  const js = Math.sin(jitter), jc = Math.cos(jitter);
  let vx = dx * jc + dz * js, vz = -dx * js + dz * jc;
  // separation from nearby creatures (and a softer push off anything else)
  // packs: their spread overlaps (a mob, and packs of a kind must close to half a hex to merge): half the footprints
  const pk = c.pack ? .5 : 1;
  const near = game.movers.query(u.x, u.z, u.radius * pk + .35, NEAR);
  let sx = 0, sz = 0;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v === u || v.hp <= 0) continue;
    const ox = dxBetween(v.x, u.x), oz = u.z - v.z, d = Math.hypot(ox, oz), want = (u.radius + (v.radius || .12)) * (v.owner === u.owner ? pk : 1) + .02;
    if (d >= want || d < 1e-5) continue;
    const push = (want - d) / want * (v.owner === u.owner ? 1 : .5);
    sx += ox / d * push; sz += oz / d * push;
  }
  vx += sx * 1.6; vz += sz * 1.6;
  const vl = Math.hypot(vx, vz) || 1;
  const frenzy = u.frenzyUntil > time ? CREATURES.blight_screamer.shriek.speed : 1;
  const pace = (PACE[game.world.terr[u.tile]] || 1) * (h.blight[u.tile] ? 1.15 : 1) * frenzy * wirePace(h, u.tile);
  const sp = u.spd * pace;
  vx = vx / vl * sp; vz = vz / vl * sp;
  // a pack moves like one of its bodies (its spread is drawn round it): it fits every gap a body fits
  const def = defOf(c.pack ? c.radius : u.radius);
  const ox = u.x, oz = u.z, dt = DT * mul;
  // burning ground: never step into it (unless already standing in it); a fire across a gap holds the swarm
  const avoidFire = h.fireN > 0 && !burning(h, u.tile);
  let moved = false;
  for (let k = 0; k < TURNS.length; k++) {
    const cs = TURN_C[k], sn = TURN_S[k];
    const mx = vx * cs + vz * sn, mz = -vx * sn + vz * cs;
    const nx = wrapX(u.x + mx * dt), nz = u.z + mz * dt;
    if (avoidFire && burning(h, tileAt(nx, nz))) continue;
    if (game.nav.canStand(nx, nz, def)) { u.x = r3(nx); u.z = r3(nz); u.vx = r3(mx); u.vz = r3(mz); moved = true; break; }
  }
  if (!moved) {
    u.vx = u.vz = u.speed = 0;
    u.blocked = (u.blocked || 0) + mul;
    // walled in by a player structure: climb it (crawlers, over barricades) or tear into it
    if (!target || target.isUnit) {
      const t = tileAt(wrapX(u.x + vx * .4), u.z + vz * .4);
      let wall = null;
      if (t >= 0) for (const b of game.obstaclesAtTile(t)) if (b.hp > 0 && game.hostile(u.owner, b.owner)) { wall = b; break; }
      if (wall) {
        // a crawler pack against a sandbag wall piles its bodies up it and climbs over (hordePacks.pileStep); a pack too
        // small to pile (or any other kind, or any other wall) tears into it
        let piling = false;
        if (c.pack && c.climb && wall.type === 'barricade' && u.blocked >= 4 && (u.n >= c.climb.pile || u.pileWall === wall.id)) {
          const l = Math.hypot(vx, vz) || sp || 1, over = (wall.radius || .26) * 2 + c.radius * 2 + .15;
          piling = pileStep(game, h, u, c, wall, wrapX(u.x + vx / l * over), u.z + vz / l * over, mul, time);
        }
        if (!piling) u.hTarget = wall.id;
      }
    }
    // stuck for a few seconds: step to the nearest open spot
    if (u.blocked > 30 && !u.abKind && !u.pileWall) {
      const p = game.nav.nearest(u, def, .9);
      if (p) { u.x = r3(p.x); u.z = r3(p.z); }
      u.blocked = 0;
    }
  } else {
    u.blocked = 0;
    if (u.pileWall) pileDrop(game, u);   // moved off its wall: the pile falls
    u.speed = r3(sp);
    u.yaw = r3(Math.atan2(u.vx, u.vz));
  }
  const tile = tileAt(u.x, u.z);
  if (tile >= 0) u.tile = tile;
  if (u.x !== ox || u.z !== oz) game.movers.moved(u, ox, oz);
}

/** Whether at least `pile` creatures (this one included) are stuck against the same stretch of wall. */
function pileAt(h, u, pile) {
  const near = NEAR;   // movers query result of this creature's step is still in NEAR
  let n = 1;
  for (let i = 0; i < near.length && n < pile; i++) { const v = near[i]; if (v !== u && v.owner === u.owner && v.hp > 0 && (v.blocked || 0) >= 2) n++; }
  return n >= pile;
}

function beginClimb(game, u, c, wall, vx, vz, sp) {
  const l = Math.hypot(vx, vz) || sp || 1, reachOver = (wall.radius || .26) * 2 + u.radius * 2 + .15;
  const x = wrapX(u.x + vx / l * reachOver), z = u.z + vz / l * reachOver;
  windup(game, u, AB.climb, x, z, u.radius, c.climb.time);
  u.climbAt = r2(game.time);
}
