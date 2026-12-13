// Scale Phase 2, round 5 (2026-12-12): the snapshot thread's match-thread side (docs/performance/PROTOCOL.md §2 is
// unchanged: the frames are byte-identical to binaryEncoder's).
//
// Per snapshot round the match thread writes every unit's record fields once into a table (ActionGame.snapTable) and, per
// binary viewer, a list of (slot, variant, route) entries (ActionGame.unitSnapshot with view.soa). This module keeps, per
// viewer, the JSON half of the encoder (binaryJsonPart: frame flags and the keyed JSON part) and hands the unit section to
// the helper thread (snapHelper.js), which holds what each client holds and writes the whole frame. The table's buffer is
// transferred, not copied, and comes back for reuse.
//
// Ordering: encode(msg) returns a Pending placeholder; the caller keeps it in its outgoing queue in place of the frame and
// sends nothing queued after an unresolved placeholder (worker.js flush), so every connection gets its messages in the
// order they were made. commit() posts the round's job; the frames arrive as a message and onReady() is called.
// If the helper fails, failed is set, open placeholders resolve to null (not sent) and onFail() lets the owner fall back
// to binaryEncoder on its own thread (a new encoder: the client gets a full unit set first).
import { Worker } from 'node:worker_threads';
import { binaryJsonPart, viewRect } from './snapBinary.js';

export const SNAP_THREAD = process.env.SE_SNAP_THREAD !== '0';

/** A frame being encoded on the snapshot thread: frame is set (a Uint8Array, or null if the helper failed) once done. */
export class Pending {
  constructor() { this.done = false; this.frame = null; }
}

export class SnapPipeline {
  /** opts: { mapSize, wrap, onReady(), onFail(error) } */
  constructor(opts) {
    this.opts = opts;
    this.failed = false;
    this.seq = 0;
    this.nextKey = 1;
    this.queue = [];               // [{ key, full, dictReset, jb, ents, table, pending }] waiting for commit()
    this.inflight = new Map();     // seq -> [Pending]
    this.pool = [];                // table buffers back from the helper (Int32Array)
    this.sentStrings = 1;          // entries of the match's string table the helper has (index 0: null)
    this.posted = new Map();       // unit id -> route preview (identity) the helper holds
    this.commits = 0;
    this.helperMs = 0; this.helperJobs = 0; this.helperMax = 0;   // the helper's own encode time (bench / perf readout)
    this.worker = new Worker(new URL('./snapHelper.js', import.meta.url), { workerData: { mapSize: opts.mapSize, wrap: opts.wrap }, resourceLimits: { maxOldGenerationSizeMb: 256, maxYoungGenerationSizeMb: 32 } });
    this.worker.on('message', (m) => this.onMessage(m));
    this.worker.on('error', (e) => this.fail(e));
    this.worker.on('exit', (code) => { if (!this.closed) this.fail(new Error('snapshot thread exited ' + code)); });
    this.worker.unref?.();
  }

  /** Allocation for ActionGame.snapTable (game.snapPool): a buffer of at least n Int32s, reused when the helper is done. */
  take(n) {
    while (this.pool.length) { const b = this.pool.pop(); if (b.length >= n) return b.length === n ? b : b.subarray(0, n); }
    return new Int32Array(new ArrayBuffer(Math.ceil(n * 1.25) * 4), 0, n);
  }

  /** A new viewer encoder: same interface as binaryEncoder (encode(msg), view, resyncEcon, keyed, binary); soa marks it. */
  encoder() {
    const key = this.nextKey++, json = binaryJsonPart();
    if (!this.failed) this.worker.postMessage({ t: 'new', key });
    const encode = (msg) => {
      if (msg.t !== 's' || !msg.ulist) return msg;
      const { jb, full, dictReset } = json(msg);
      const pending = new Pending();
      if (this.failed) { pending.done = true; return pending; }
      this.queue.push({ key, full, dictReset, jb, ents: msg.ulist, table: msg.usoa, pending });
      return pending;
    };
    encode.view = (r, at = Date.now()) => { if (!this.failed) this.worker.postMessage({ t: 'view', key, rect: viewRect(r), at }); };
    encode.resyncEcon = () => json.resyncEcon();
    encode.dispose = () => { if (!this.failed) this.worker.postMessage({ t: 'drop', key }); };
    encode.keyed = true; encode.compact = false; encode.binary = true; encode.soa = true;
    return encode;
  }

  /** Post the queued frames (one job per unit table, in queue order). now: the round's wall clock (camera rect expiry). */
  commit(now = Date.now()) {
    if (!this.queue.length || this.failed) return;
    const items = this.queue.splice(0);
    for (let s = 0; s < items.length;) {
      const table = items[s].table;
      let e = s;
      while (e < items.length && items[e].table === table) e++;
      this.post(table, items.slice(s, e), now);
      s = e;
    }
  }

  post(table, items, now) {
    const seq = ++this.seq;
    // strings the helper has not seen; route previews that changed since it last got them (identity: cached per path)
    const strings = table.strings.slice(this.sentStrings);
    this.sentStrings = table.strings.length;
    let size = 0;
    for (const [id, a] of table.routes) if (this.posted.get(id) !== a) size += 2 + a.length;
    const routes = new Int32Array(size);
    let k = 0;
    for (const [id, a] of table.routes) {
      if (this.posted.get(id) === a) continue;
      routes[k++] = id; routes[k++] = a.length; routes.set(a, k); k += a.length;
      this.posted.set(id, a);
    }
    // previews of units no viewer was shown with a route this round are dropped on both sides now and then
    const drop = [];
    if (++this.commits % 50 === 0) for (const id of this.posted.keys()) if (!table.routes.has(id)) drop.push(id);
    for (const id of drop) this.posted.delete(id);
    // the table's buffer goes over once; a later job of the same round (items committed apart) refers to it, and the
    // helper keeps the latest table until the next one arrives (it then returns the old one for reuse)
    const first = table.seq === undefined;
    if (first) table.seq = seq;
    const msgItems = [], transfer = first ? [table.buf.buffer, routes.buffer] : [routes.buffer];
    for (const it of items) {
      // TextEncoder output can be a view into a shared pool: such bytes are copied (a transfer needs a buffer of its own)
      const jb = it.jb.byteOffset === 0 && it.jb.byteLength === it.jb.buffer.byteLength ? it.jb : it.jb.slice();
      msgItems.push({ key: it.key, full: it.full, dictReset: it.dictReset, jb, ents: it.ents }); transfer.push(jb.buffer, it.ents.buffer);
    }
    this.inflight.set(seq, items.map((it) => it.pending));
    this.worker.postMessage({ t: 'job', seq, now, strings, routes, drop, buf: first ? table.buf : null, table: table.seq, items: msgItems }, transfer);
  }

  onMessage(m) {
    if (m.t !== 'frames') return;
    const list = this.inflight.get(m.seq);
    this.inflight.delete(m.seq);
    if (m.buf) this.pool.push(new Int32Array(m.buf.buffer));
    if (this.pool.length > 4) this.pool.shift();
    this.helperMs += m.ms; this.helperJobs++; if (m.ms > this.helperMax) this.helperMax = m.ms;
    if (list) for (let i = 0; i < list.length; i++) { list[i].frame = m.frames[i]; list[i].done = true; }
    this.opts.onReady?.();
  }

  fail(e) {
    if (this.failed) return;
    this.failed = true;
    for (const list of this.inflight.values()) for (const p of list) { p.frame = null; p.done = true; }
    this.inflight.clear();
    for (const it of this.queue.splice(0)) { it.pending.frame = null; it.pending.done = true; }
    this.opts.onFail?.(e);
    this.opts.onReady?.();
  }

  /** True while frames are still being encoded. */
  busy() { return this.inflight.size > 0 || this.queue.length > 0; }

  close() { this.closed = true; this.worker.terminate(); }
}
