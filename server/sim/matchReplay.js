// fb/cinecam (2026-12-28): the recap's real footage. The user: "The end of match summary should have the actual combat
// and troop movements."
//
// What it keeps. Every snapshot round (5 Hz) the match thread already writes every unit's record fields once into a table
// (ActionGame.snapTable, the snapshot thread's input). The recorder copies 14 of those already-quantised fields per unit
// (id, owner, type, hex, health, flags, x, z, yaw, velocity, altitude, kit and men, air state, target) into a short
// rolling pre-roll ring (REPLAY.preroll s; its buffers are reused round to round), with the round's combat events (the
// same objects the clients are sent). Nothing is computed for it in the simulation and nothing more is sent during the
// match.
//
// What it promotes. Once a second it looks for fighting (combat events per coarse cell, kills weighted) and for the
// report's new base captures and eliminations: each opens a window round that place, filled first from the pre-roll and
// then live, cropped to the units within REPLAY.radius of it, until the fighting there stops (at most REPLAY.maxLen s).
// A window's score is the fighting in it. Bounded: REPLAY.maxWindows windows and REPLAY.budget bytes at most; the weakest
// closed window goes first.
//
// At the end (ActionGame.overReport) the recap's beats (matchRecap.js) are matched to the windows by time and place; a
// beat with footage gets { rw: window index, rt: the match time playback starts at }, and the windows used are encoded
// once (positions as base64 of the Int32 frames, events as they were sent). The match manager keeps them after the match
// and serves them on request ('replay' command) to players and spectators alike. A beat without footage is filmed over
// the final map, as before.
//
// Why snapshots and not a re-simulation from orders: the simulation is deterministic only inside one server process (its
// AI, its timing and its saves); re-running 30 minutes of an 8-player match to reach each battle would cost the server
// minutes of CPU at the end of every match. Recording what the clients were shown costs a copy per round and plays back
// exactly.
import { centerOf } from './actionNavigation.js';
import { SOA_K } from '../snapBinary.js';

export const REPLAY = {
  preroll: 10,        // s of every unit kept before a window opens
  post: 7,            // s a window runs past the last fighting in it (or past a capture / fall)
  maxLen: 32,         // s at most per window
  radius: 11,         // map units round a window's centre
  cell: 8,            // map units: the coarse cells fighting is counted in
  heat: 10,           // combat weight in a cell within a second that opens a window (a kill counts 3)
  keep: 4,            // weight a second near a window that keeps it running
  maxWindows: 18,
  budget: 80 * 1048576,   // bytes of window footage at most
  F: 14,              // Int32 fields per unit per frame
};

const KINDS = new Set(['fire', 'launch', 'hit', 'bhit', 'impact', 'supp', 'kill', 'bkill', 'strafe', 'flak', 'flare', 'smoke', 'blaze',
  'charge', 'mlaunch', 'mimpact', 'mintercept', 'breach', 'star']);
const HEAT = { hit: 1, bhit: 1, impact: 1, kill: 3, bkill: 3, strafe: 2, mimpact: 20, breach: 6, flak: .5, launch: .5, fire: .25 };
const EVENT_BYTES = 160;   // a rough size of an event object held (the budget's estimate)

/** The recorder's state (game.replay, a late field; never saved: a restored match records from the restore on). */
export function replayState(g) {
  return g.replay ??= { ring: [], head: -1, count: 0, lastT: -1, evSeq: g.eventSeq || 0, windows: [], nextId: 1, heatAt: 0, cells: new Map(), bytes: 0, caps: 0, falls: 0, out: null };
}

/**
 * Once per snapshot round (Game.snapshots, after every viewer's encode, before the table goes to the snapshot thread).
 * `share` is the round's share (ActionGame.unitSnapshot): its unit list and table when a viewer built them.
 */
export function replayRound(g, share) {
  if (g.over || !g.units || typeof g.snapTable !== 'function') return;
  const rep = replayState(g);
  if (g.time === rep.lastT) return;   // a paused match re-sends the same moment
  rep.lastT = g.time;
  const L = share ? share.list ??= g.snapList() : g.snapList();
  const T = L.soa ?? g.snapTable(L);
  const n = T.n, K = SOA_K, F = REPLAY.F, src = T.buf;
  // the pre-roll ring: REPLAY.preroll s at 5 Hz, buffers reused (grown when the armies grow)
  const slots = Math.ceil(REPLAY.preroll * 5) + 2;
  rep.head = (rep.head + 1) % slots;
  let fr = rep.ring[rep.head];
  if (!fr) fr = rep.ring[rep.head] = { t: 0, n: 0, buf: new Int32Array(Math.max(1024, n) * F), ev: [] };
  if (fr.buf.length < n * F) fr.buf = new Int32Array(Math.ceil(n * 1.25) * F);
  rep.count = Math.min(slots, rep.count + 1);
  fr.t = g.time; fr.n = n;
  const d = fr.buf;
  for (let i = 0; i < n; i++) {
    const b = i * K, o = i * F;
    d[o] = src[b]; d[o + 1] = src[b + 1]; d[o + 2] = src[b + 2]; d[o + 3] = src[b + 3]; d[o + 4] = src[b + 4]; d[o + 5] = src[b + 5];
    d[o + 6] = src[b + 8]; d[o + 7] = src[b + 9]; d[o + 8] = src[b + 10];
    d[o + 9] = (src[b + 11] & 0xffff) | (src[b + 12] << 16);
    d[o + 10] = src[b + 13]; d[o + 11] = (src[b + 14] & 0xffff) | (src[b + 15] << 16);
    d[o + 12] = src[b + 19] ? src[b + 20] : -1; d[o + 13] = src[b + 18];
  }
  // the round's combat events (references to the objects the clients were sent)
  fr.ev.length = 0;
  const ev = g.events;
  if (ev?.length) {
    let lo = 0, hi = ev.length;
    while (lo < hi) { const m = (lo + hi) >> 1; if (ev[m].i <= rep.evSeq) lo = m + 1; else hi = m; }
    for (let k = lo; k < ev.length; k++) if (KINDS.has(ev[k].k)) fr.ev.push(ev[k]);
    rep.evSeq = ev[ev.length - 1].i;
  }
  heatRound(rep, fr);
  for (const w of rep.windows) if (!w.closed) addFrame(rep, w, fr);
  if (g.time >= rep.heatAt) promote(g, rep);
}

/** An event's ground point (its target end first), or null. */
function pointOf(e) {
  if (e.bx != null && e.bz != null) return { x: e.bx, z: e.bz };
  if (e.ax != null && e.az != null) return { x: e.ax, z: e.az };
  const t = e.b >= 0 ? e.b : e.a;
  return t >= 0 ? centerOf(t) : null;
}

function heatRound(rep, fr) {
  for (const e of fr.ev) {
    const h = HEAT[e.k];
    if (!h) continue;
    const p = pointOf(e);
    if (!p) continue;
    const key = Math.floor(p.x / REPLAY.cell) * 4096 + Math.floor(p.z / REPLAY.cell);
    let c = rep.cells.get(key);
    if (!c) { if (rep.cells.size >= 512) continue; c = { h: 0, x: 0, z: 0, n: 0, kills: 0 }; rep.cells.set(key, c); }
    c.h += h; c.x += p.x; c.z += p.z; c.n++;
    if (e.k === 'kill' || e.k === 'bkill') c.kills++;
  }
}

const near = (w, x, z, r) => { const dx = w.x - x, dz = w.z - z; return dx * dx + dz * dz <= r * r; };

/** Once a second: fighting opens or extends windows; the report's new base captures and falls open one each. */
function promote(g, rep) {
  rep.heatAt = g.time + 1;
  const now = g.time;
  for (const c of rep.cells.values()) {
    if (c.n === 0) continue;
    const x = c.x / c.n, z = c.z / c.n;
    const open = rep.windows.find((w) => !w.closed && near(w, x, z, REPLAY.radius * .8));
    if (open) {
      open.score += c.h + c.kills * 2;
      if (c.h >= REPLAY.keep) open.t1 = Math.min(open.t0 + REPLAY.maxLen, Math.max(open.t1, now + REPLAY.post));
    } else if (c.h >= REPLAY.heat) openWindow(g, rep, x, z, c.h + c.kills * 2, 'battle');
  }
  rep.cells.clear();
  // base captures and eliminations named by the report (matchReport.js): a short window on the place
  const mr = g.matchReport;
  if (mr) {
    for (; rep.caps < (mr.caps?.length || 0); rep.caps++) {
      const cp = mr.caps[rep.caps];
      if (cp.k >= 0 && cp.b) { const p = centerOf(cp.k); if (!rep.windows.some((w) => !w.closed && near(w, p.x, p.z, REPLAY.radius * .6))) openWindow(g, rep, p.x, p.z, 8, 'capture'); }
    }
    for (; rep.falls < (mr.falls?.length || 0); rep.falls++) {
      const f = mr.falls[rep.falls];
      if (f.k >= 0) { const p = centerOf(f.k); openWindow(g, rep, p.x, p.z, 30, 'fall'); }
    }
  }
  for (const w of rep.windows) if (!w.closed && now > w.t1) w.closed = true;
  trim(rep);
}

function openWindow(g, rep, x, z, score, kind) {
  const w = { id: rep.nextId++, kind, x, z, t0: Math.max(0, g.time - REPLAY.preroll), t1: g.time + REPLAY.post, score, frames: [], bytes: 0, closed: false, types: new Set() };
  rep.windows.push(w);
  // the pre-roll, oldest first
  const slots = rep.ring.length;
  for (let k = rep.count - 1; k >= 0; k--) {
    const fr = rep.ring[((rep.head - k) % slots + slots) % slots];
    if (fr && fr.t >= w.t0 && fr.t <= g.time) addFrame(rep, w, fr);
  }
}

/** One frame of a window: the units within its radius (their 14 fields), and the events near it. */
function addFrame(rep, w, fr) {
  const F = REPLAY.F, d = fr.buf, r2 = REPLAY.radius * REPLAY.radius;
  let m = 0;
  for (let i = 0; i < fr.n; i++) {
    const dx = d[i * F + 6] / 1000 - w.x, dz = d[i * F + 7] / 1000 - w.z;
    if (dx * dx + dz * dz <= r2) m++;
  }
  const buf = new Int32Array(m * F);
  let o = 0;
  for (let i = 0; i < fr.n; i++) {
    const dx = d[i * F + 6] / 1000 - w.x, dz = d[i * F + 7] / 1000 - w.z;
    if (dx * dx + dz * dz > r2) continue;
    buf.set(d.subarray(i * F, i * F + F), o); w.types.add(d[i * F + 2]); o += F;
  }
  const ev = [];
  const er = (REPLAY.radius + 4) * (REPLAY.radius + 4);
  for (const e of fr.ev) {
    const p = pointOf(e);
    if (p) { const dx = p.x - w.x, dz = p.z - w.z; if (dx * dx + dz * dz > er) continue; }
    ev.push(e);
  }
  w.frames.push({ t: fr.t, buf, ev });
  const b = buf.byteLength + ev.length * EVENT_BYTES;
  w.bytes += b; rep.bytes += b;
}

/** The budget: the weakest closed windows go first (and at most REPLAY.maxWindows). */
function trim(rep) {
  while (rep.bytes > REPLAY.budget || rep.windows.length > REPLAY.maxWindows) {
    let worst = -1;
    for (let i = 0; i < rep.windows.length; i++) {
      const w = rep.windows[i];
      if (!w.closed) continue;
      if (worst < 0 || w.score < rep.windows[worst].score) worst = i;
    }
    if (worst < 0) break;
    rep.bytes -= rep.windows[worst].bytes;
    rep.windows.splice(worst, 1);
  }
}

/** The recorder's footprint in bytes (the pre-roll ring and the windows): the tests and the scale bench read it. */
export function replayBytes(g) {
  const rep = g.replay;
  if (!rep) return 0;
  let b = rep.bytes;
  for (const f of rep.ring) if (f) b += f.buf.byteLength + f.ev.length * 8;
  return b;
}

/**
 * At the end of the match (ActionGame.overReport): the recap's beats get their footage, and the windows used are encoded
 * for the clients (g.replay.out, one JSON string each, index = beat.rw). Returns the number of windows used.
 */
export function attachReplay(g, wire) {
  const rep = g.replay, recap = wire?.recap;
  if (!rep || !recap?.chapters) return 0;
  for (const w of rep.windows) w.closed = true;
  const used = [], index = new Map();
  for (const ch of recap.chapters) for (const b of ch.beats) {
    if (!(b.k >= 0)) continue;
    const p = centerOf(b.k);
    let best = null, bestS = -Infinity;
    for (const w of rep.windows) {
      if (!w.frames.length || b.t < w.t0 - 20 || b.t > w.t1 + 4) continue;
      const dx = w.x - p.x, dz = w.z - p.z, dist = Math.sqrt(dx * dx + dz * dz);
      if (dist > REPLAY.radius + 6) continue;
      const s = w.score - dist * 2 - Math.max(0, w.t0 - b.t) * .5;
      if (s > bestS) { bestS = s; best = w; }
    }
    if (!best) continue;
    if (!index.has(best)) { index.set(best, used.length); used.push(best); }
    b.rw = index.get(best);
    // playback starts a little before the moment (never before the footage), long enough to fill the beat
    const first = best.frames[0].t, last = best.frames[best.frames.length - 1].t;
    b.rt = Math.round(Math.max(first, Math.min(b.t - 3, last - b.d)) * 10) / 10;
    b.rx = Math.round(best.x * 100) / 100; b.rz = Math.round(best.z * 100) / 100;
  }
  const strings = g.snapStrings?.list || [null];
  rep.out = used.map((w, i) => encodeWindow(w, i, strings));
  wire.replay = { n: rep.out.length, bytes: rep.out.reduce((s, x) => s + x.length, 0) };
  // the footage not used is dropped now; the encoded windows go to the match manager with the game-over message
  rep.windows = []; rep.ring = []; rep.bytes = 0; rep.count = 0;
  return used.length;
}

function encodeWindow(w, index, strings) {
  const types = {};
  for (const gid of w.types) types[gid] = strings[gid] ?? '';
  const frames = w.frames.map((f) => [Math.round(f.t * 100) / 100, Buffer.from(f.buf.buffer, f.buf.byteOffset, f.buf.byteLength).toString('base64'), f.ev]);
  return JSON.stringify({ v: 1, w: index, kind: w.kind, x: Math.round(w.x * 100) / 100, z: Math.round(w.z * 100) / 100, r: REPLAY.radius, F: REPLAY.F, types, frames });
}
