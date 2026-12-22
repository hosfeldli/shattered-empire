// BLIGHT flow fields and strikes (split out of horde.js, 2026-12-12; docs/blight/DESIGN.md §3-4).
//
// Shared flow fields (multi-source Dijkstra over the hex grid: 'soft' toward troops and structures, 'hard' toward
// defenses first) that the Mire's density field moves along (mire.js flowAt), built in the background a slice a tick.
// wound(): the damage the Mire's field deals (mire.js contact): a structure it destroys opens a breach (the fields are
// rebuilt at once, so the mass pours through the gap); infantry it kills are queued to sink into the Mire and come back
// as part of it (h.risings; horde.js risingStep pours them into the field).
// 2026-12-19 (decision): the old creature roster's steering, targeting, specials (Colossus slam and charge, Leaper
// pounce, Bloater swell, Screamer shriek, climbing), strikes and the flank field are removed with the roster.
//
// Cost: no scan of game.units per tick; scratch arrays are reused (no per-tick allocation). Deterministic: no randomness.

import { N } from './constants.js';
import { NB } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { damageActionTarget } from './actionCombat.js';
import { emit } from './combat.js';
import { HORDE, difficultyOf } from './hordeDefs.js';
import { directorLoss } from './hordeDirector.js';
import { movesLoss } from './mireMoves.js';

/** Immobile Blight structures (hives and the Heart): not counted as creatures. */
export const isNest = (type) => type === 'blight_hive' || type === 'blight_heart';
export const FIELD_NONE = 7, FIELD_GOAL = 6;
export const MOVE = { move: 'infantry', radius: .12 };
const DEFS = new Map();   // radius -> { move, radius } for standing tests
export const defOf = (r) => { const k = Math.round(r * 1000); let d = DEFS.get(k); if (!d) DEFS.set(k, d = { move: 'infantry', radius: k / 1000 }); return d; };
export const r2 = (n) => Math.round(n * 100) / 100;
export const r3 = (n) => Math.round(n * 1000) / 1000;
// the fallen per man of an infantry squad the Mire wipes out (a 12-man rifle squad: ~2 wave points), x the tier's rise
const RISE_SHARE = .17;

/** Optional timing of the two heavy parts (tests / perf probes; never read by the simulation): the fields, the Mire. */
export const PROFILE = { on: false, field: [], creatures: [], settled: [], sync: [], start: [] };

/** The flow fields' share of a Blight tick, on their cadence (the Mire's field moves along them: mire.js). */
export function fieldsTick(game, h) {
  const p0 = PROFILE.on ? performance.now() : 0;
  const dirty = h.fieldsDirty === 1;   // a wall fell: let the mass pour through the gap now
  if (dirty) h.fieldsDirty = 0;
  // 2026-12-14 (round 2): the fields are rebuilt in the background, FIELD.budget hexes a tick (fieldWork), so a rebuild
  // no longer lands on one tick (the horde step's p95/p99 spikes). Only a missing soft/hard field, or a breach (the soft
  // field: the mass pours through the gap now), is built at once.
  const f = h.fields;
  if (dirty && f.jKind === 'soft') cancelJob(h);
  if (dirty || !f.soft) buildField(game, h, 'soft');
  if (!f.hard) buildField(game, h, 'hard');
  if (dirty) wantField(h, 'hard');
  if (game.tickN % 25 === 3) wantField(h, 'soft');
  if (game.tickN % 50 === 16) wantField(h, 'hard');
  fieldWork(game, h);
  if (PROFILE.on) PROFILE.field.push(performance.now() - p0);
}

// ------------------------------------------------------------------ the field's strikes and the fallen

/**
 * Damage dealt by the Blight (the Mire's field striking: mire.js contact, with a stand-in source). Infantry it kills
 * sink into the Mire and come back as part of it; a structure it destroys opens a breach.
 */
export function wound(game, h, u, target, amount) {
  if (!target || target.hp <= 0) return;
  const d = target.isUnit ? ACTION_UNITS[target.type] : null;
  const infantry = d && d.move === 'infantry' && !d.horde && !d.air;
  const before = target.hp;
  damageActionTarget(game, target, u, amount, 'claws');
  directorLoss(h, target, before, target.hp);   // what the strike cost the defence (the wave director, hordeDirector.js)
  movesLoss(h, target, before, target.hp);      // and which of the Mire's moves it counts against (mireMoves.js)
  if (!d) {
    if (target.hp <= 0) {
      emit(game, { k: 'horde', o: 'breach', a: target.tile, b: target.tile, bx: r3(target.x), bz: r3(target.z), ty: target.type });
      h.fieldsDirty = 1;
    }
    return;
  }
  if (target.hp <= 0) h.stats.lost++;
  if (!infantry) return;
  // a squad the Mire wipes out comes back as part of it: ~0.17 wave points a man (a 12-man rifle squad: 2), at least one
  if (target.hp > 0 || (h.riseBudget ?? 6) <= 0) return;
  h.carry += Math.max(1, (d.men || 1) * RISE_SHARE * difficultyOf(h.diff).rise);
  const n = Math.floor(h.carry + 1e-9);
  if (n <= 0) return;
  h.carry = r3(h.carry - n);
  h.riseBudget = (h.riseBudget ?? 6) - n;
  h.risings.push({ at: r2(game.time + HORDE.riseDelay), x: r3(target.x), z: r3(target.z), n, from: target.type });
  emit(game, { k: 'horde', o: 'infect', a: target.tile, b: target.tile, bx: r3(target.x), bz: r3(target.z), d: n, ty: target.type });
}

// ------------------------------------------------------------------ flow fields

// Scratch for the field search (N is fixed per process).
let FW = null, HEAP_T = null, HEAP_K = null, WANT = null;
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

/**
 * One shared flow field: for every hex, the neighbour direction (0-5) that leads toward the nearest source (6 at a
 * source, 7 unreached). Sources: 'soft' = player structures and ground troops; 'hard' = player structures, defenses
 * first. Built from the navigation's public coarse costs, so it honours rivers, cliffs, mountains, bridges and crowded
 * compounds.
 *
 * buildField builds one at once (module scratch: nothing spans ticks). The background build (fieldWork) runs one
 * queued kind at a time on the match's own scratch, FIELD.budget settled hexes a tick, into a spare buffer that is
 * swapped in when done. Its state lives in h.fields (jKind, jN, jWant, jSettled and, while a build runs, the byte
 * views jDir, jFW, jWANT, jHT, jHK), so a save taken mid-build restores it exactly.
 */
export function buildField(game, h, kind) {
  const t0 = PROFILE.on ? performance.now() : 0;
  SYNC ??= scratchSet();
  bind(SYNC);
  const dir = h.fields[kind] || new Uint8Array(N);
  const st = SYNC_JOB;
  if (!startSearch(game, h, kind, dir, st)) return;
  search(game, h, dir, st, Infinity);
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

function scratchSet(fw, want, ht, hk) {
  const s = { FW: fw ? new Float64Array(fw.buffer, fw.byteOffset, fw.byteLength / 8) : new Float64Array(N), WANT: want || new Uint8Array(N),
    HT: ht ? new Int32Array(ht.buffer, ht.byteOffset, ht.byteLength / 4) : new Int32Array(N * 2),
    HK: hk ? new Float64Array(hk.buffer, hk.byteOffset, hk.byteLength / 8) : new Float64Array(N * 2), fwB: null, htB: null, hkB: null, dir: null };
  views(s);
  return s;
}
function views(s) {
  s.fwB = new Uint8Array(s.FW.buffer, s.FW.byteOffset, s.FW.byteLength);
  s.htB = new Uint8Array(s.HT.buffer, s.HT.byteOffset, s.HT.byteLength);
  s.hkB = new Uint8Array(s.HK.buffer, s.HK.byteOffset, s.HK.byteLength);
}
function bind(s) { FW = s.FW; WANT = s.WANT; HEAP_T = s.HT; HEAP_K = s.HK; }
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
  h.fb = f.jKind ? scratchSet(f.jFW, f.jWANT, f.jHT, f.jHK) : scratchSet();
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
    // a fresh build starts from a clean scratch (the heap's stale tail is saved with a build in progress: a restored
    // match, whose scratch starts clean, must hold the same bytes)
    if (f.q.length) {
      if (s.HT.length !== N * 2) { s.HT = new Int32Array(N * 2); s.HK = new Float64Array(N * 2); views(s); bind(s); }
      else { s.HT.fill(0); s.HK.fill(0); }
    }
    while (f.q.length) {
      const kind = f.q.shift();
      s.dir ??= new Uint8Array(N);
      const t0 = PROFILE.on ? performance.now() : 0;
      const ok = startSearch(game, h, kind, s.dir, st);
      if (PROFILE.on) PROFILE.start.push(performance.now() - t0);
      if (!ok) continue;
      f.jKind = kind;
      f.jDir = s.dir; f.jFW = s.fwB; f.jWANT = s.WANT;
      break;
    }
    if (!f.jKind) { unbind(s); return; }
  } else { st.n = f.jN; st.want = f.jWant; st.settled = f.jSettled; }
  const done = search(game, h, s.dir, st, FIELD.budget);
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

/** Drops the background build in progress (horde.js restoreHorde: an old save's flank build). */
export function cancelJob(h) {
  const f = h.fields;
  f.jKind = ''; f.jN = 0; f.jWant = 0; f.jSettled = 0;
  f.jDir = null; f.jFW = null; f.jWANT = null; f.jHT = null; f.jHK = null;
}

/** Seeds a search into dir (the bound scratch). False when nothing moves and the field exists (keep the old one). */
function startSearch(game, h, kind, dir, st) {
  const f = h.fields;
  // nothing to steer (the Mire's field is empty): keep the old field (saves the work during the build-up)
  if (!(h.m && h.m.nAct > 0) && f[kind]) return false;
  dir.fill(FIELD_NONE);
  FW.fill(Infinity);
  // the search stops once every occupied hex is settled (with a floor, so fresh pours nearby are covered too): hexes
  // beyond them keep 'unreached' (the mass holds there until the next build reaches it)
  WANT.fill(0);
  let want = 0;
  for (const v of h.hives) if (!WANT[v.tile]) { WANT[v.tile] = 1; want++; }
  if (h.m) for (let i = 0; i < h.m.nAct; i++) { const t = h.m.ACT[i]; if (!WANT[t]) { WANT[t] = 1; want++; } }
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
function search(game, h, dir, st, budget) {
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
        }
        c = enter;
      } else c = nav.stepCost(m, t, MOVE);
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
