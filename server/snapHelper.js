// Scale Phase 2, round 5 (2026-12-12): the snapshot thread. Owns every binary viewer's unit-section encoder
// (snapBinary.js binaryUnitEncoder) and turns each snapshot round's unit table plus the viewers' entry lists into whole
// snap-bin-v1 frames, byte-identical to binaryEncoder's. Fed by server/snapPipeline.js (one per match worker or bench);
// messages are handled strictly in order, so encoder creation, camera rects and jobs apply in the order they were sent.
import { parentPort, workerData } from 'node:worker_threads';
import { binaryUnitEncoder } from './snapBinary.js';

// the world's wrapping x offset (camera interest), exactly as the match thread computes it
globalThis.SE_MAP_SIZE = workerData.mapSize; globalThis.SE_WRAP = workerData.wrap;
const { dxBetween: dx } = await import('./sim/actionNavigation.js');
const encoders = new Map();      // key -> binaryUnitEncoder
const strings = [null];          // the match's string table (gid -> string)
const routes = new Map();        // unit id -> Int32Array: the latest route preview the match thread posted
let table = null, tableSeq = -1; // the latest round's unit table (kept for later jobs of the same round)

parentPort.on('message', (m) => {
  switch (m.t) {
    case 'new': encoders.set(m.key, binaryUnitEncoder({ dx })); break;
    case 'drop': encoders.delete(m.key); break;
    case 'view': encoders.get(m.key)?.view(m.rect, m.at); break;
    case 'job': {
      const t0 = performance.now();
      for (const s of m.strings) strings.push(s);
      for (const id of m.drop) routes.delete(id);
      const r = m.routes;
      for (let i = 0; i < r.length;) { const id = r[i], n = r[i + 1]; routes.set(id, r.slice(i + 2, i + 2 + n)); i += 2 + n; }
      let back = null;
      if (m.buf) { back = table; table = m.buf; tableSeq = m.seq; }
      const soa = tableSeq === m.table ? table : null;
      const frames = [], transfer = back ? [back.buffer] : [];
      for (const it of m.items) {
        const enc = encoders.get(it.key);
        const f = enc && soa ? enc({ full: it.full, dictReset: it.dictReset, jb: it.jb, ents: it.ents, soa, strings, routes, now: m.now }) : null;
        frames.push(f);
        if (f) transfer.push(f.buffer);
      }
      parentPort.postMessage({ t: 'frames', seq: m.seq, frames, buf: back, ms: performance.now() - t0 }, transfer);
      break;
    }
    default: break;
  }
});
parentPort.postMessage({ t: 'ready' });
