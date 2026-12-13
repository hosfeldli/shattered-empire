// Scale Phase 2 (2026-12-12): binary snapshot frames (capability 'snap-bin-v1'). Outside the deterministic simulation.
// The exact wire layout is specified in docs/performance/PROTOCOL.md; keep the two in step.
//
// A 5 Hz / 1 Hz snapshot for a viewer that negotiated 'snap-bin-v1' goes out as ONE binary WebSocket frame:
//   header (8 bytes) | JSON part (the message without its unit and route fields, keyed / gated exactly as for
//   'econ-delta-v1') | varint unit section (string table additions, full unit records, motion records, gone ids,
//   route previews, routes gone).
// Unit records are the same values as the JSON record (ActionGame.unitRecord), quantised exactly as the JSON numbers are
// rounded there, so a binary client reconstructs bit-identical records. Per viewer the encoder holds what the client
// holds (per unit the quantised fields; per own unit the quantised route preview) and sends only what changed:
//   - a unit whose non-motion fields changed (or that is new to the client) as a full record;
//   - a unit whose only changes are motion (tile, x, z, yaw, vx, vz, ability cooldown, altitude) as a masked record of
//     integer deltas against the client's copy. Outside the viewer's camera rect (+INTEREST_MARGIN; {c:'view'}) such
//     changes go out once a second (every INTEREST_SLOW-th round) instead of every round, as with 'snap-compact-v1';
//   - route previews as a trim of the client's copy plus appended points when the route continues it, else whole.
// A full unit set (FULL flag: the client clears units and routes first) goes out on the encoder's first frame and every
// UNITS_FULL_EVERY rounds as a safety refresh.
import { deltaEncoder } from './delta.js';

export const BIN_CAP = 'snap-bin-v1';
export const BIN_MAGIC = 0x53, BIN_VERSION = 1;
export const BIN_FULL = 1, BIN_DICT_RESET = 2;
const UNITS_FULL_EVERY = 300, INTEREST_MARGIN = 6, INTEREST_TTL_MS = 5000, INTEREST_SLOW = 5;
// held / current unit fields (indices into the per-unit Int32Array)
const F_OWNER = 0, F_TYPE = 1, F_TILE = 2, F_HP = 3, F_FLAGS = 4, F_MODE = 5, F_STANCE = 6, F_TARGET = 7, F_VET = 8, F_AIR = 9,
  F_AIR0 = 10, F_X = 17, F_Z = 18, F_YAW = 19, F_VX = 20, F_VZ = 21, F_ABIL = 22, F_ALT = 23, F_KIT = 24, F_MEN = 25, NF = 26;
// the motion mask's fields, in bit order (bit 0 = tile ... bit 7 = altitude)
const MOTION = Int32Array.of(F_TILE, F_X, F_Z, F_YAW, F_VX, F_VZ, F_ABIL, F_ALT);
const IS_MOTION = new Uint8Array(NF); for (const f of MOTION) IS_MOTION[f] = 1;
const TEXT = new TextEncoder();

/** A growable byte buffer with LEB128 varints (reused across frames; take() copies the bytes out). */
class ByteWriter {
  constructor(n = 1 << 16) { this.buf = new Uint8Array(n); this.n = 0; }
  reset() { this.n = 0; }
  need(k) {
    if (this.n + k <= this.buf.length) return;
    let size = this.buf.length * 2; while (size < this.n + k) size *= 2;
    const b = new Uint8Array(size); b.set(this.buf.subarray(0, this.n)); this.buf = b;
  }
  u8(v) { this.need(1); this.buf[this.n++] = v; }
  /** unsigned LEB128 of a non-negative integer < 2^53 */
  uv(v) {
    this.need(8);
    const b = this.buf;
    while (v >= 128) { b[this.n++] = (v % 128) | 128; v = Math.floor(v / 128); }
    b[this.n++] = v;
  }
  /** zigzag + LEB128 of a signed integer (|v| < 2^52) */
  sv(v) { this.uv(v < 0 ? -2 * v - 1 : 2 * v); }
  bytes(u8) { this.need(u8.length); this.buf.set(u8, this.n); this.n += u8.length; }
  u32at(pos, v) { const b = this.buf; b[pos] = v & 255; b[pos + 1] = (v >>> 8) & 255; b[pos + 2] = (v >>> 16) & 255; b[pos + 3] = (v >>> 24) & 255; }
  take() { return this.buf.slice(0, this.n); }
}
// one writer per worker (encoders run one at a time on the worker thread)
const W = new ByteWriter();
const CUR = new Int32Array(NF);
const q = (v, s) => Math.round(v * s);

/**
 * The binary encoder for one viewer. Same interface as delta.js deltaEncoder (encode(msg), .view, .resyncEcon, .keyed,
 * .compact, .binary); encode returns a Uint8Array frame for snapshot messages ('s') and the message unchanged otherwise.
 * opts: { dx(a, b): the world's signed wrapping x offset (interest) }.
 */
export function binaryEncoder(opts = {}) {
  // the JSON part: sites / buildings / bf / ruins / cities / fw as keyed / gated fields (econ-delta-v1), unit fields stripped
  const inner = deltaEncoder(50, 10, { keyed: true });
  const dx = opts.dx || ((a, b) => b - a);
  let round = 0, first = true;
  let held = new Map();        // unit id -> Int32Array(NF): the client's copy
  let routes = new Map();      // unit id -> Int32Array: the client's route preview, quantised [x0, z0, x1, z1, ...] (x100)
  let dict = new Map([[null, 0]]), dictNew = [];
  let rect = null, rectAt = 0;
  const strIdx = (s) => {
    if (s === undefined) s = null;
    let i = dict.get(s);
    if (i === undefined) { i = dict.size; dict.set(s, i); dictNew.push(s); }
    return i;
  };
  const inView = (c) => {
    if (!rect) return true;
    return Math.abs(dx(rect.x, c[F_X] / 1000)) <= rect.hw + INTEREST_MARGIN && Math.abs(c[F_Z] / 1000 - rect.z) <= rect.hh + INTEREST_MARGIN;
  };
  // a JSON unit record (ActionGame.unitRecord) as quantised fields
  const fields = (r, c) => {
    const e = r[20];
    c[F_OWNER] = r[1]; c[F_TYPE] = strIdx(r[2]); c[F_TILE] = r[3]; c[F_HP] = r[6]; c[F_FLAGS] = r[8];
    c[F_MODE] = strIdx(r[9]); c[F_STANCE] = r[10]; c[F_TARGET] = r[11] || 0; c[F_VET] = r[14];
    const a = r[18];
    if (Array.isArray(a)) { c[F_AIR] = 1; for (let j = 0; j < 7; j++) c[F_AIR0 + j] = a[j] | 0; }
    else { c[F_AIR] = 0; for (let j = 0; j < 7; j++) c[F_AIR0 + j] = 0; }
    c[F_X] = q(e[0], 1000); c[F_Z] = q(e[1], 1000); c[F_YAW] = q(e[2], 1000); c[F_VX] = q(e[3], 100); c[F_VZ] = q(e[4], 100);
    c[F_ABIL] = q(e[5], 2); c[F_ALT] = q(e[6], 1000); c[F_KIT] = e[7] | 0; c[F_MEN] = e[8] | 0;
  };
  const writeFull = (c, idDelta) => {
    W.sv(idDelta); W.sv(c[F_OWNER]); W.uv(c[F_TYPE]); W.sv(c[F_TILE]); W.sv(c[F_HP]); W.sv(c[F_FLAGS]); W.uv(c[F_MODE]);
    W.sv(c[F_STANCE]); W.sv(c[F_TARGET]); W.sv(c[F_VET]);
    W.uv(c[F_AIR]); if (c[F_AIR]) for (let j = 0; j < 7; j++) W.sv(c[F_AIR0 + j]);
    W.sv(c[F_X]); W.sv(c[F_Z]); W.sv(c[F_YAW]); W.sv(c[F_VX]); W.sv(c[F_VZ]); W.sv(c[F_ABIL]); W.sv(c[F_ALT]); W.sv(c[F_KIT]); W.sv(c[F_MEN]);
  };
  // routes: flat quantised previews (ActionGame.unitSnapshot 'wpq' for binary viewers; 'wp' arrays converted otherwise)
  const routeOf = (msg, id) => {
    const f = msg.wpq?.[id];
    if (f) return f;
    const r = msg.wp?.[id];
    if (!r) return null;
    const a = new Int32Array(r.length * 2);
    for (let j = 0; j < r.length; j++) { a[2 * j] = q(r[j][0], 100); a[2 * j + 1] = q(r[j][1], 100); }
    return a;
  };
  const writePoints = (a, from, px, pz) => {
    for (let j = from; j < a.length; j += 2) { W.sv(a[j] - px); W.sv(a[j + 1] - pz); px = a[j]; pz = a[j + 1]; }
  };
  const sameInts = (a, b) => { if (a.length !== b.length) return false; for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false; return true; };

  // now: the round's wall clock (the camera rect's expiry); the snapshot thread passes the match thread's (snapPipeline.js)
  const encode = (msg, now = Date.now()) => {
    if (msg.t !== 's' || !Array.isArray(msg.units)) return msg;
    const r0 = round++;
    const full = first || r0 % UNITS_FULL_EVERY === 0;
    const dictReset = first;
    first = false;
    if (rect && now - rectAt > INTEREST_TTL_MS) rect = null;
    const slowRound = r0 % INTEREST_SLOW === 0;
    // the JSON part (the inner encoder sees no units or routes)
    const { units: _u, paths: _p, wp: _w, wpq: _q, ...rest } = msg;
    const json = inner({ ...rest, units: [], paths: {} });
    delete json.units; delete json.paths; delete json.ug; delete json.pg; delete json.um; delete json.wp; delete json.wpt; delete json.wpg;
    if (full) delete json.d; else json.d = 1;
    // ---- unit section (written after the JSON part; the string table first, so it is filled while writing records)
    if (full) held = new Map();
    const fullRecs = [], moveRecs = [];
    let moveN = 0;
    // first pass: classify (records are written below, after the string table they may extend)
    for (const r of msg.units) {
      const id = r[0];
      fields(r, CUR);
      let h = held.get(id);
      if (!h) { h = new Int32Array(NF + 1); h.set(CUR); h[NF] = r0; held.set(id, h); fullRecs.push(id, h); continue; }
      h[NF] = r0;   // seen this round (gone = held but not seen)
      let restSame = true;
      for (let f = 0; f < NF; f++) if (!IS_MOTION[f] && h[f] !== CUR[f]) { restSame = false; break; }
      if (!restSame) { h.set(CUR); h[NF] = r0; fullRecs.push(id, h); continue; }
      let mask = 0;
      for (let b = 0; b < MOTION.length; b++) { const f = MOTION[b]; if (h[f] !== CUR[f]) mask |= 1 << b; }
      if (!mask) continue;
      if (!slowRound && !inView(CUR)) continue;   // the client keeps the last motion it got
      // flat: id, mask, then one delta per set bit in bit order (no per-record allocation)
      moveRecs.push(id, mask); moveN++;
      for (let b = 0; b < MOTION.length; b++) if (mask & (1 << b)) { const f = MOTION[b]; moveRecs.push(CUR[f] - h[f]); h[f] = CUR[f]; }
    }
    const gone = [];
    if (!full) for (const [id, h] of held) if (h[NF] !== r0) gone.push(id);
    for (const id of gone) held.delete(id);
    // routes
    if (full) routes = new Map();
    const routeRecs = [], routeIds = new Set();
    const ids = msg.wpq ? Object.keys(msg.wpq) : msg.wp ? Object.keys(msg.wp) : [];
    for (const key of ids) {
      const id = +key, cur = routeOf(msg, key);
      if (!cur || !cur.length) continue;
      routeIds.add(id);
      const h = routes.get(id);
      if (h && (h === cur || sameInts(h, cur))) continue;   // round 4: previews are cached across rounds (routeFlatCached)
      let k = -1;
      if (h) {
        // the smallest k such that the client's copy without its first k points is a non-empty prefix of cur
        for (let s = 0; s < h.length; s += 2) {
          const remain = h.length - s;
          if (remain > cur.length) continue;
          let ok = true;
          for (let j = 0; j < remain; j++) if (h[s + j] !== cur[j]) { ok = false; break; }
          if (ok) { k = s >> 1; break; }
        }
      }
      routeRecs.push(id, k, h ? h.length : 0, cur);
      routes.set(id, cur);
    }
    const routesGone = [];
    if (!full) for (const id of routes.keys()) if (!routeIds.has(id)) routesGone.push(id);
    for (const id of routesGone) routes.delete(id);

    // ---- write the frame
    W.reset();
    W.u8(BIN_MAGIC); W.u8(BIN_VERSION); W.u8((full ? BIN_FULL : 0) | (dictReset ? BIN_DICT_RESET : 0)); W.u8(0);
    const lenAt = W.n; W.need(4); W.n += 4;
    const jb = TEXT.encode(JSON.stringify(json));
    W.bytes(jb); W.u32at(lenAt, jb.length);
    // string table additions (appended in order to the client's table; index 0 is null)
    W.uv(dictNew.length);
    for (const s of dictNew) { const b = TEXT.encode(String(s)); W.uv(b.length); W.bytes(b); }
    dictNew = [];
    let prev = 0;
    W.uv(fullRecs.length / 2);
    for (let i = 0; i < fullRecs.length; i += 2) { const id = fullRecs[i]; writeFull(fullRecs[i + 1], id - prev); prev = id; }
    prev = 0;
    W.uv(moveN);
    for (let i = 0; i < moveRecs.length;) {
      const id = moveRecs[i++], mask = moveRecs[i++];
      W.sv(id - prev); prev = id; W.uv(mask);
      for (let b = 0; b < 8; b++) if (mask & (1 << b)) W.sv(moveRecs[i++]);
    }
    prev = 0;
    W.uv(gone.length);
    for (const id of gone) { W.sv(id - prev); prev = id; }
    prev = 0;
    W.uv(routeRecs.length / 4);
    for (let i = 0; i < routeRecs.length; i += 4) {
      const id = routeRecs[i], k = routeRecs[i + 1], heldLen = routeRecs[i + 2], cur = routeRecs[i + 3];
      W.sv(id - prev); prev = id;
      const remain = k >= 0 ? heldLen - 2 * k : 0;
      if (k >= 0 && remain > 0) {
        // continue: drop k points, append the rest (deltas from the last point the client keeps)
        W.uv(1); W.uv(k); W.uv((cur.length - remain) / 2);
        writePoints(cur, remain, cur[remain - 2], cur[remain - 1]);
      } else {
        W.uv(0); W.uv(cur.length / 2);
        writePoints(cur, 0, 0, 0);
      }
    }
    prev = 0;
    W.uv(routesGone.length);
    for (const id of routesGone) { W.sv(id - prev); prev = id; }
    return W.take();
  };
  encode.resyncEcon = () => inner.resyncEcon();
  encode.view = (r, at = Date.now()) => { rect = viewRect(r); rectAt = at; };
  encode.keyed = true;
  encode.compact = false;
  encode.binary = true;
  return encode;
}

/** A camera rect message ({c:'view'}) as the encoders hold it, or null. */
export function viewRect(r) {
  const ok = r && [r.x, r.z, r.hw, r.hh].every((v) => typeof v === 'number' && Number.isFinite(v)) && r.hw >= 0 && r.hh >= 0;
  return ok ? { x: r.x, z: r.z, hw: Math.min(r.hw, 1e4), hh: Math.min(r.hh, 1e4) } : null;
}

// ------------------------------------------------------------------------------------------------ snapshot thread
// Scale Phase 2, round 5 (2026-12-12): binaryEncoder split in two halves so the unit section can be encoded on a helper
// thread (server/snapPipeline.js, server/snapHelper.js) with byte-identical frames:
//   binaryJsonPart (match thread): the round counter (full / dict-reset flags) and the keyed JSON part, as bytes;
//   binaryUnitEncoder (helper thread): what the client holds (units, routes, string table, camera rect) and the unit
//     section, read from a per-round unit table (struct of arrays, ActionGame.snapTable) instead of JSON records.
// The table holds every unit's record fields already quantised exactly as fields() quantises the JSON record; each
// viewer's list says which units it is shown, in what variant (rival / own / own with its target shown) and whether its
// route preview goes with it. tools/scale-bench.mjs --verify compares every frame against binaryEncoder's.
export const SOA_K = 35;   // Int32 fields per unit in the round's table
export const SOA = Object.freeze({ ID: 0, OWNER: 1, TYPE: 2, TILE: 3, HP: 4, FLAGS: 5, STANCE: 6, VET: 7, X: 8, Z: 9, YAW: 10, VX: 11, VZ: 12,
  ALT: 13, KIT: 14, MEN: 15, MODE: 16, ABIL: 17, TARGET: 18, AIR: 19, AIR_OWN: 27 });
/** A viewer list entry: table slot, variant (0 rival, 1 own, 2 own with its target shown), route preview flag. */
export const soaEntry = (slot, variant, route) => slot * 8 + variant + (route ? 4 : 0);

/** The match thread's half of binaryEncoder: frame flags and the JSON part's bytes. */
export function binaryJsonPart() {
  const inner = deltaEncoder(50, 10, { keyed: true });
  let round = 0, first = true;
  const encode = (msg) => {
    const r0 = round++;
    const full = first || r0 % UNITS_FULL_EVERY === 0;
    const dictReset = first;
    first = false;
    const { units: _u, paths: _p, wp: _w, wpq: _q, ulist: _l, usoa: _s, ...rest } = msg;
    const json = inner({ ...rest, units: [], paths: {} });
    delete json.units; delete json.paths; delete json.ug; delete json.pg; delete json.um; delete json.wp; delete json.wpt; delete json.wpg;
    if (full) delete json.d; else json.d = 1;
    return { jb: TEXT.encode(JSON.stringify(json)), full, dictReset };
  };
  encode.resyncEcon = () => inner.resyncEcon();
  return encode;
}

/**
 * The helper thread's half of binaryEncoder for one viewer. encode(job) returns the whole frame:
 * job = { full, dictReset, jb (JSON part bytes), ents (Int32Array viewer list), soa (Int32Array table), strings (global
 * string table: gid -> string, gid 0 = null), routes (Map unit id -> Int32Array preview), now (the round's wall clock) }.
 */
export function binaryUnitEncoder(opts = {}) {
  const dx = opts.dx || ((a, b) => b - a);
  let held = new Map(), routes = new Map(), rect = null, rectAt = 0;
  const dict = new Map([[null, 0]]);
  let dictNew = [], gidIdx = new Int32Array(64).fill(-1);
  const strIdx = (gid, strings) => {
    if (gid >= gidIdx.length) { const g = new Int32Array(Math.max(gid + 1, gidIdx.length * 2)).fill(-1); g.set(gidIdx); gidIdx = g; }
    let i = gidIdx[gid];
    if (i >= 0) return i;
    let s = strings[gid]; if (s === undefined) s = null;
    i = dict.get(s);
    if (i === undefined) { i = dict.size; dict.set(s, i); dictNew.push(s); }
    gidIdx[gid] = i;
    return i;
  };
  const inView = (c) => {
    if (!rect) return true;
    return Math.abs(dx(rect.x, c[F_X] / 1000)) <= rect.hw + INTEREST_MARGIN && Math.abs(c[F_Z] / 1000 - rect.z) <= rect.hh + INTEREST_MARGIN;
  };
  // fields(r, c) of the JSON record this entry stands for (same values, same string-table order: type, then mode)
  const fill = (soa, e, c, strings) => {
    const b = (e >> 3) * SOA_K, v = e & 3, own = v > 0;
    c[F_OWNER] = soa[b + 1]; c[F_TYPE] = strIdx(soa[b + 2], strings); c[F_TILE] = soa[b + 3]; c[F_HP] = soa[b + 4]; c[F_FLAGS] = soa[b + 5];
    c[F_MODE] = strIdx(own ? soa[b + 16] : 0, strings); c[F_STANCE] = soa[b + 6]; c[F_TARGET] = v === 2 ? soa[b + 18] : 0; c[F_VET] = soa[b + 7];
    const a = b + (own ? 27 : 19);
    c[F_AIR] = soa[a]; for (let j = 0; j < 7; j++) c[F_AIR0 + j] = soa[a + 1 + j];
    c[F_X] = soa[b + 8]; c[F_Z] = soa[b + 9]; c[F_YAW] = soa[b + 10]; c[F_VX] = soa[b + 11]; c[F_VZ] = soa[b + 12];
    c[F_ABIL] = own ? soa[b + 17] : 0; c[F_ALT] = soa[b + 13]; c[F_KIT] = soa[b + 14]; c[F_MEN] = soa[b + 15];
    return soa[b];
  };
  const writeFull = (c, idDelta) => {
    W.sv(idDelta); W.sv(c[F_OWNER]); W.uv(c[F_TYPE]); W.sv(c[F_TILE]); W.sv(c[F_HP]); W.sv(c[F_FLAGS]); W.uv(c[F_MODE]);
    W.sv(c[F_STANCE]); W.sv(c[F_TARGET]); W.sv(c[F_VET]);
    W.uv(c[F_AIR]); if (c[F_AIR]) for (let j = 0; j < 7; j++) W.sv(c[F_AIR0 + j]);
    W.sv(c[F_X]); W.sv(c[F_Z]); W.sv(c[F_YAW]); W.sv(c[F_VX]); W.sv(c[F_VZ]); W.sv(c[F_ABIL]); W.sv(c[F_ALT]); W.sv(c[F_KIT]); W.sv(c[F_MEN]);
  };
  const writePoints = (a, from, px, pz) => {
    for (let j = from; j < a.length; j += 2) { W.sv(a[j] - px); W.sv(a[j + 1] - pz); px = a[j]; pz = a[j + 1]; }
  };
  const sameInts = (a, b) => { if (a.length !== b.length) return false; for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false; return true; };
  const fullRecs = [], moveRecs = [], gone = [], routeIds = [], routeRecs = [], routesGone = [];
  const seenRoute = new Set();
  let r0 = 0;

  const encode = (job) => {
    const { full, dictReset, jb, ents, soa, strings, now } = job;
    r0++;
    if (rect && now - rectAt > INTEREST_TTL_MS) rect = null;
    // the slow-round cadence counts this encoder's rounds exactly as binaryEncoder's (r0 starts at 0 there)
    const slowRound = (r0 - 1) % INTEREST_SLOW === 0;
    const seen = r0;
    if (full) held = new Map();
    fullRecs.length = moveRecs.length = 0;
    let moveN = 0;
    routeIds.length = 0;
    for (let k = 0; k < ents.length; k++) {
      const e = ents[k], id = fill(soa, e, CUR, strings);
      if (e & 4) routeIds.push(id);
      let h = held.get(id);
      if (!h) { h = new Int32Array(NF + 1); h.set(CUR); h[NF] = seen; held.set(id, h); fullRecs.push(id, h); continue; }
      h[NF] = seen;
      let restSame = true;
      for (let f = 0; f < NF; f++) if (!IS_MOTION[f] && h[f] !== CUR[f]) { restSame = false; break; }
      if (!restSame) { h.set(CUR); h[NF] = seen; fullRecs.push(id, h); continue; }
      let mask = 0;
      for (let b = 0; b < MOTION.length; b++) { const f = MOTION[b]; if (h[f] !== CUR[f]) mask |= 1 << b; }
      if (!mask) continue;
      if (!slowRound && !inView(CUR)) continue;
      moveRecs.push(id, mask); moveN++;
      for (let b = 0; b < MOTION.length; b++) if (mask & (1 << b)) { const f = MOTION[b]; moveRecs.push(CUR[f] - h[f]); h[f] = CUR[f]; }
    }
    gone.length = 0;
    if (!full) for (const [id, h] of held) if (h[NF] !== seen) gone.push(id);
    for (const id of gone) held.delete(id);
    // routes, in ascending unit id (the order of Object.keys over the JSON message's wpq)
    if (full) routes = new Map();
    routeRecs.length = 0; seenRoute.clear();
    routeIds.sort((a, b) => a - b);
    for (const id of routeIds) {
      const cur = job.routes.get(id);
      if (!cur || !cur.length) continue;
      seenRoute.add(id);
      const h = routes.get(id);
      if (h && (h === cur || sameInts(h, cur))) continue;
      let k = -1;
      if (h) {
        for (let s = 0; s < h.length; s += 2) {
          const remain = h.length - s;
          if (remain > cur.length) continue;
          let ok = true;
          for (let j = 0; j < remain; j++) if (h[s + j] !== cur[j]) { ok = false; break; }
          if (ok) { k = s >> 1; break; }
        }
      }
      routeRecs.push(id, k, h ? h.length : 0, cur);
      routes.set(id, cur);
    }
    routesGone.length = 0;
    if (!full) for (const id of routes.keys()) if (!seenRoute.has(id)) routesGone.push(id);
    for (const id of routesGone) routes.delete(id);

    W.reset();
    W.u8(BIN_MAGIC); W.u8(BIN_VERSION); W.u8((full ? BIN_FULL : 0) | (dictReset ? BIN_DICT_RESET : 0)); W.u8(0);
    const lenAt = W.n; W.need(4); W.n += 4;
    W.bytes(jb); W.u32at(lenAt, jb.length);
    W.uv(dictNew.length);
    for (const s of dictNew) { const b = TEXT.encode(String(s)); W.uv(b.length); W.bytes(b); }
    dictNew = [];
    let prev = 0;
    W.uv(fullRecs.length / 2);
    for (let i = 0; i < fullRecs.length; i += 2) { const id = fullRecs[i]; writeFull(fullRecs[i + 1], id - prev); prev = id; }
    prev = 0;
    W.uv(moveN);
    for (let i = 0; i < moveRecs.length;) {
      const id = moveRecs[i++], mask = moveRecs[i++];
      W.sv(id - prev); prev = id; W.uv(mask);
      for (let b = 0; b < 8; b++) if (mask & (1 << b)) W.sv(moveRecs[i++]);
    }
    prev = 0;
    W.uv(gone.length);
    for (const id of gone) { W.sv(id - prev); prev = id; }
    prev = 0;
    W.uv(routeRecs.length / 4);
    for (let i = 0; i < routeRecs.length; i += 4) {
      const id = routeRecs[i], k = routeRecs[i + 1], heldLen = routeRecs[i + 2], cur = routeRecs[i + 3];
      W.sv(id - prev); prev = id;
      const remain = k >= 0 ? heldLen - 2 * k : 0;
      if (k >= 0 && remain > 0) {
        W.uv(1); W.uv(k); W.uv((cur.length - remain) / 2);
        writePoints(cur, remain, cur[remain - 2], cur[remain - 1]);
      } else {
        W.uv(0); W.uv(cur.length / 2);
        writePoints(cur, 0, 0, 0);
      }
    }
    prev = 0;
    W.uv(routesGone.length);
    for (const id of routesGone) { W.sv(id - prev); prev = id; }
    return W.take();
  };
  encode.view = (r, at) => { rect = viewRect(r); rectAt = at; };
  return encode;
}

/**
 * Reference decoder (tests, tools): applies a frame to a client state { units: Map(id -> JSON-layout record),
 * routes: Map(id -> [[x, z], ...]), dict: [null, ...] } and returns the JSON part. Mirrors docs/performance/PROTOCOL.md.
 */
export function binaryApply(state, frame) {
  const b = frame instanceof Uint8Array ? frame : new Uint8Array(frame);
  if (b[0] !== BIN_MAGIC || b[1] !== BIN_VERSION) throw new Error('not a snap-bin-v1 frame');
  const flags = b[2];
  const jsonLen = b[4] | (b[5] << 8) | (b[6] << 16) | (b[7] * 16777216);
  const json = JSON.parse(new TextDecoder().decode(b.subarray(8, 8 + jsonLen)));
  let p = 8 + jsonLen;
  const uv = () => { let v = 0, m = 1, c; do { c = b[p++]; v += (c & 127) * m; m *= 128; } while (c & 128); return v; };
  const sv = () => { const v = uv(); return v % 2 ? -(v + 1) / 2 : v / 2; };
  if (flags & BIN_DICT_RESET || !state.dict) state.dict = [null];
  if (!state.units) state.units = new Map();
  if (!state.routes) state.routes = new Map();
  if (flags & BIN_FULL) { state.units.clear(); state.routes.clear(); }
  const dec = new TextDecoder();
  for (let n = uv(); n > 0; n--) { const len = uv(); state.dict.push(dec.decode(b.subarray(p, p + len))); p += len; }
  let id = 0;
  for (let n = uv(); n > 0; n--) {
    id += sv();
    const owner = sv(), type = state.dict[uv()], tile = sv(), hp = sv(), fl = sv(), mode = state.dict[uv()], stance = sv(), target = sv(), vet = sv();
    let air = null;
    if (uv()) { air = []; for (let j = 0; j < 7; j++) air.push(sv()); }
    const x = sv(), z = sv(), yaw = sv(), vx = sv(), vz = sv(), ab = sv(), alt = sv(), kit = sv(), men = sv();
    state.units.set(id, [id, owner, type, tile, -1, 0, hp, 100, fl, mode, stance, target, 0, 100, vet, 0, 0, 0, air, -1,
      [x / 1000, z / 1000, yaw / 1000, vx / 100, vz / 100, ab / 2, alt / 1000, kit, men]]);
  }
  id = 0;
  for (let n = uv(); n > 0; n--) {
    id += sv();
    const mask = uv(), r = state.units.get(id), e = r?.[20];
    for (let bit = 0; bit < 8; bit++) {
      if (!(mask & (1 << bit))) continue;
      const d = sv();
      if (!r) continue;
      if (bit === 0) r[3] += d;
      else { const [i, s] = [[0, 1000], [1, 1000], [2, 1000], [3, 100], [4, 100], [5, 2], [6, 1000]][bit - 1]; e[i] = (Math.round(e[i] * s) + d) / s; }
    }
  }
  id = 0;
  for (let n = uv(); n > 0; n--) { id += sv(); state.units.delete(id); }
  id = 0;
  for (let n = uv(); n > 0; n--) {
    id += sv();
    const kind = uv();
    let pts, px = 0, pz = 0, m;
    if (kind === 1) {
      const k = uv(); m = uv();
      pts = (state.routes.get(id) || []).slice(k);
      const last = pts[pts.length - 1];
      px = Math.round(last[0] * 100); pz = Math.round(last[1] * 100);
    } else { pts = []; m = uv(); }
    for (let j = 0; j < m; j++) { px += sv(); pz += sv(); pts.push([px / 100, pz / 100]); }
    state.routes.set(id, pts);
  }
  id = 0;
  for (let n = uv(); n > 0; n--) { id += sv(); state.routes.delete(id); }
  return json;
}
