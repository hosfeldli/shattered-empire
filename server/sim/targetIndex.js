// Pass 7 (perf): the combat target index (game.targets) with each cell's entries also kept per side, so target
// acquisition can skip the shooter's own side without visiting it. In a big battle most of what stands within a
// weapon's range is friendly: acquire() used to read every entry in range and reject the friendly ones one by one.
//
// hostileQuery() returns the same entries, in a different order, as query() minus the ones on the given side, plus each
// entry's rank: its position in the order query() would have returned it. Acquisition breaks a tie in score by rank,
// so it picks exactly the target it picked when it walked query()'s list and kept the first best (test: stateHash on
// fixed seeds, docs/performance/IMPLEMENTATION_LOG.md Pass 7).
//
// Scale Phase 2 (perf, exact): storage without per-tick allocation. actionCombat clears and refills the index every
// tick (12,000 entries at 8k units / 4k buildings); clear() used to drop every cell array and every per-side Map, so each
// tick allocated them all again. Now:
//  - cells live in a dense array for the map area and in a Map outside it, both addressed by the numeric cell key
//    (ix * 2048 + iz, exactly SpatialIndex.key): a key decodes to one (ix, iz) with 0 <= iz < 2048, so two positions
//    share storage exactly when they share a key, as with the old Map of keys;
//  - clear() bumps a generation; a cell of an older generation reads as empty and is reset on its first add;
//  - entries are written into kept arrays with an explicit count, and a cell's side lists are a small array searched
//    linearly, created in first-add order (the old per-cell Map's insertion order).
// Every query visits cells in the same (ix, iz) order, each cell's entries in insertion order, with the same position
// test, so query() returns the same list in the same order, and hostileQuery() the same entries with the same ranks.
// (A kept array may hold references past its count until the cell refills; they are never read.)
//
// Scale Phase 2 (exact): unindex(o) removes o from its plain cell AND from its side list (actionGarrison used to splice
// only the plain cell array, leaving the side list stale until the next rebuild). Before this pass the side lists were
// read only by acquire(), inside actionCombat after the rebuild and before any unindex (units enter structures in the
// garrison step and in commands, never inside actionCombat), so no earlier result changes; it keeps
// "hostileQuery = query minus one side" true at all times, which the new hostileQuery callers rely on.
import { SpatialIndex, TILE_X, TILE_Z } from './actionNavigation.js';
import { WRAP } from './hex.js';

// Scale Phase 2, round 2 (exact): hostile-presence gating. Each rebuild also marks, per PRES_CELL-unit cell, a bit per side
// (team t: 1 << t; every other side shares bit 31), and the marks are dilated by PRES_K cells (separable OR). quietAround(x,
// z, r, side) is true only when no entry of another side was added within r + PRES_SLACK of (x, z) in this tick's index:
// then hostileQuery(x, z, r, ..., side) would return nothing (it reads the same entries, at positions that moved less
// than PRES_SLACK since they were added: aircraft inside the combat step, garrison entry / exit beside a structure), so
// a search can return its empty result without running. Valid only for the tick the index was rebuilt in, and only
// while (r + PRES_SLACK) fits the dilation; otherwise it answers false (no gating).
const PRES_CELL = 4, PRES_K = 4, PRES_SLACK = 3, PRES_REACH = (PRES_K - 1) * PRES_CELL - PRES_SLACK - 1e-6;

const SEQ = 2 ** 26;   // rank = cell visit order * SEQ + insertion order (cells hold far fewer entries than this)
const KEY_Z = 2048;    // SpatialIndex.key: ix * 2048 + iz

const newCell = () => ({ gen: -1, n: 0, items: [], ns: 0, sides: [] });
const sameSide = (a, b) => a === b || (a !== a && b !== b);   // the old Map's key equality (SameValueZero) for numbers

export class TargetIndex extends SpatialIndex {
  constructor(size, game) {
    super(size);
    this.game = game;
    this.seq = 0; this.gen = 0;
    this.skipSide = undefined; this.ranks = []; this.visit = 0; this.mul = false;
    let mx = 0, mz = 0;
    for (let i = 0; i < TILE_X.length; i++) { if (TILE_X[i] > mx) mx = TILE_X[i]; if (TILE_Z[i] > mz) mz = TILE_Z[i]; }
    this.gx = Math.floor(mx / size) + 3;
    this.gz = Math.min(KEY_Z, Math.floor(mz / size) + 3);
    this.grid = new Array(this.gx * this.gz).fill(null);
    this.extra = new Map();   // cells outside the dense area, by key
    // presence (round 2): marks per cell, their dilation, and the tick they belong to
    this.pnx = Math.floor(mx / PRES_CELL) + 2; this.pnz = Math.floor(mz / PRES_CELL) + 2;
    this.pres = new Uint32Array(this.pnx * this.pnz); this.dil = new Uint32Array(this.pnx * this.pnz); this.tmp = new Uint32Array(this.pnx * this.pnz);
    this.presTick = -1; this.dilated = false; this.presAll = 0;
  }

  sideBit(side) { return Number.isInteger(side) && side >= 0 && side < 31 ? 1 << side : 0; }

  presMark(o) {
    const bit = this.sideBit(this.sideOf(o.owner)) || 1 << 31, ix = Math.floor(o.x / PRES_CELL), iz = Math.floor(o.z / PRES_CELL);
    this.presAll |= bit;
    if (!(ix >= 0 && ix < this.pnx && iz >= 0 && iz < this.pnz)) { this.presOff = true; return; }
    this.pres[ix * this.pnz + iz] |= bit;
    if (this.dilated) {   // an entry added after the dilation (garrison exit): spread its bit directly
      for (let a = Math.max(0, ix - PRES_K); a <= Math.min(this.pnx - 1, ix + PRES_K); a++)
        for (let b = Math.max(0, iz - PRES_K); b <= Math.min(this.pnz - 1, iz + PRES_K); b++) this.dil[a * this.pnz + b] |= bit;
    }
  }

  dilate() {
    const nx = this.pnx, nz = this.pnz, src = this.pres, tmp = this.tmp, dil = this.dil;
    for (let a = 0; a < nx; a++) for (let b = 0; b < nz; b++) {
      let m = 0; for (let c = Math.max(0, b - PRES_K); c <= Math.min(nz - 1, b + PRES_K); c++) m |= src[a * nz + c];
      tmp[a * nz + b] = m;
    }
    for (let a = 0; a < nx; a++) for (let b = 0; b < nz; b++) {
      let m = 0; for (let c = Math.max(0, a - PRES_K); c <= Math.min(nx - 1, a + PRES_K); c++) m |= tmp[c * nz + b];
      dil[a * nz + b] = m;
    }
    this.dilated = true;
  }

  /** True only when no other side's entry of this tick's index lies within r of (x, z) (see PRES_CELL). */
  quietAround(x, z, r, side) {
    if (WRAP || this.presTick !== this.game.tickN || this.presOff || !(r <= PRES_REACH)) return false;
    const others = ~this.sideBit(side);
    if (!(this.presAll & others)) return true;
    const ix = Math.floor(x / PRES_CELL), iz = Math.floor(z / PRES_CELL);
    if (!(ix >= 0 && ix < this.pnx && iz >= 0 && iz < this.pnz)) return false;
    if (!this.dilated) this.dilate();
    return !(this.dil[ix * this.pnz + iz] & others);
  }

  /** The storage of cell `key` (an integer, or NaN / ±Infinity for odd positions), created when `make`. */
  cellAt(key, make) {
    const ix = Math.floor(key / KEY_Z), iz = key - ix * KEY_Z;
    if (ix >= 0 && ix < this.gx && iz < this.gz) {
      const i = ix * this.gz + iz;
      let c = this.grid[i];
      if (!c && make) c = this.grid[i] = newCell();
      return c;
    }
    let c = this.extra.get(key);
    if (!c && make) this.extra.set(key, c = newCell());
    return c;
  }

  /** The cell for this key if it holds entries of the current generation, else null. */
  live(key) {
    const c = this.cellAt(key, false);
    return c && c.gen === this.gen ? c : null;
  }

  /** The side an owner fights on: its team (owners >= 0); every negative owner is its own side. */
  sideOf(owner) {
    if (owner >= 0) { const t = this.game.civs[owner]?.team; return t === undefined ? -1e6 - owner : t; }
    return -1000 + owner;
  }

  clear() { this.gen++; this.seq = 0; this.pres.fill(0); this.presTick = this.game.tickN; this.dilated = false; this.presAll = 0; this.presOff = false; }

  add(object) {
    const c = this.cellAt(this.key(object.x, object.z), true);
    if (c.gen !== this.gen) { c.gen = this.gen; c.n = 0; c.ns = 0; }
    c.items[c.n++] = object;
    const side = this.sideOf(object.owner), sides = c.sides;
    let list = null;
    for (let j = 0; j < c.ns; j++) if (sameSide(sides[j].side, side)) { list = sides[j]; break; }
    if (!list) {
      list = sides[c.ns] || (sides[c.ns] = { side, n: 0, items: [], seqs: [] });
      list.side = side; list.n = 0; c.ns++;
    }
    list.items[list.n] = object; list.seqs[list.n] = this.seq++; list.n++;
    this.presMark(object);
  }

  // as before: out of the old cell's side list and plain list (first occurrence), then added anew
  moved(object, oldX, oldZ) {
    const old = this.key(oldX, oldZ);
    if (old === this.key(object.x, object.z)) return;
    const c = this.live(old);
    if (c) {
      const side = this.sideOf(object.owner);
      for (let j = 0; j < c.ns; j++) if (sameSide(c.sides[j].side, side)) { removeAt(c.sides[j], indexIn(c.sides[j], object)); break; }
      removePlain(c, object);
    }
    this.add(object);
  }

  /** Removes o's first entry in the cell its current position keys to, from the plain list and from its side list. */
  unindex(o) {
    const c = this.live(this.key(o.x, o.z));
    if (!c || !removePlain(c, o)) return;
    // the plain list is in insertion order, so the entry removed is o's lowest insertion number in this cell
    let best = null, at = -1, seq = Infinity;
    for (let j = 0; j < c.ns; j++) {
      const l = c.sides[j], i = indexIn(l, o);
      if (i >= 0 && l.seqs[i] < seq) { seq = l.seqs[i]; best = l; at = i; }
    }
    if (best) removeAt(best, at);
  }

  /** query() without the entries of `side`; `this.ranks[i]` is out[i]'s position in query()'s order. `mul`: the position
   *  test in SpatialIndex.read's form (dx * dx <= r * r hoisted), for callers that used query(); without it acquire's
   *  Pass 7 form ((dx) ** 2). */
  hostileQuery(x, z, radius, out, side, mul = false) {
    this.skipSide = side; this.mul = mul; this.ranks.length = 0; this.visit = 0;
    try { return this.query(x, z, radius, out); } finally { this.skipSide = undefined; this.mul = false; }
  }

  read(x, z, r, out, minX, maxX) {
    const s = this.size, left = Math.floor((x - r) / s), right = Math.floor((x + r) / s);
    const top = Math.floor((z - r) / s), bottom = Math.floor((z + r) / s);
    const gen = this.gen;
    if (this.skipSide === undefined) {
      // SpatialIndex.read (NAV_REDESIGN L0 form): same cell order, entry order and test
      const rr = r * r;
      for (let ix = left; ix <= right; ix++) for (let iz = top; iz <= bottom; iz++) {
        const c = this.cellAt(ix * 2048 + iz, false);
        if (!c || c.gen !== gen) continue;
        const items = c.items, n = c.n;
        for (let i = 0; i < n; i++) {
          const item = items[i], ix2 = item.x, dx = ix2 - x, dz = item.z - z;
          if (ix2 >= minX && ix2 < maxX && dx * dx + dz * dz <= rr) out.push(item);
        }
      }
      return;
    }
    const skip = this.skipSide, ranks = this.ranks, mul = this.mul, rr = r * r;
    for (let ix = left; ix <= right; ix++) for (let iz = top; iz <= bottom; iz++) {
      const c = this.cellAt(ix * 2048 + iz, false);
      const v = this.visit++;
      if (!c || c.gen !== gen) continue;
      for (let j = 0; j < c.ns; j++) {
        const list = c.sides[j];
        if (list.side === skip) continue;
        const items = list.items, seqs = list.seqs, n = list.n;
        if (mul) {
          for (let i = 0; i < n; i++) {
            const item = items[i], ix2 = item.x, dx = ix2 - x, dz = item.z - z;
            if (ix2 >= minX && ix2 < maxX && dx * dx + dz * dz <= rr) { out.push(item); ranks.push(v * SEQ + seqs[i]); }
          }
        } else {
          for (let i = 0; i < n; i++) {
            const item = items[i];
            if (item.x >= minX && item.x < maxX && (item.x - x) ** 2 + (item.z - z) ** 2 <= r * r) { out.push(item); ranks.push(v * SEQ + seqs[i]); }
          }
        }
      }
    }
  }
}

function indexIn(list, o) { for (let i = 0; i < list.n; i++) if (list.items[i] === o) return i; return -1; }
function removeAt(list, i) {
  if (i < 0) return;
  const items = list.items, seqs = list.seqs, n = --list.n;
  for (let k = i; k < n; k++) { items[k] = items[k + 1]; seqs[k] = seqs[k + 1]; }
  items[n] = undefined;
}
function removePlain(c, o) {
  const items = c.items;
  let i = 0;
  while (i < c.n && items[i] !== o) i++;
  if (i >= c.n) return false;
  const n = --c.n;
  for (let k = i; k < n; k++) items[k] = items[k + 1];
  items[n] = undefined;
  return true;
}
