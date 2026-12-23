// Art audit (artaudit lane, 2026-12-23; docs/art/ART_BIBLE.md): measures every authored model in Resources/Models against
// the bible's palette and material rules from the vertex data alone (no Unity, no render). Per model, area-weighted:
// mean albedo luminance (sRGB vertex colour, AO included), the share of area above the structure ceiling (.62) and below
// the floor (.05), the share that is saturated (HSV S > .55, the "toy colour" test), the share on PLAIN (no master
// material), the share per surface kind, and the bounds in metres (1 unit = 25 m). Atlas (SEM2) models are listed with
// their vertex-colour figures only (their paint is the atlas bake).
//   node tools/art-audit-models.mjs [filter regex] [--csv out.csv]
import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const root = join(dirname(fileURLToPath(import.meta.url)), '..', 'unity/Assets/ShatteredEmpires/Runtime/Resources/Models');
const args = process.argv.slice(2), csvAt = args.indexOf('--csv'), csv = csvAt >= 0 ? args[csvAt + 1] : null;
const filter = new RegExp(args.find((a, i) => !a.startsWith('--') && (csvAt < 0 || i !== csvAt + 1)) || '.');
const KINDS = ['plain', 'concrete', 'brick', 'sheet', 'rooftile', 'asphalt', 'armor', 'rubber', 'fabric', 'glass', 'soil', 'rock', 'foliage', 'skin', 'tread', 'wood'];
function parse(buf) {
  const tag = buf.toString('ascii', 0, 4), v = buf.readInt32LE(4), n = buf.readInt32LE(8);
  const sem2 = tag === 'SEM2'; if (!sem2 && tag !== 'SEM1') return null;
  let o = sem2 ? 48 : 12;
  const P = new Float32Array(v * 3); for (let i = 0; i < v * 3; i++, o += 4) P[i] = buf.readFloatLE(o);
  o += v * 12;
  const C = buf.subarray(o, o + v * 4); o += v * 4;
  const S = new Float32Array(v); for (let i = 0; i < v; i++, o += 4) S[i] = buf.readFloatLE(o);
  o += v * 8; let A = null;
  if (sem2) { A = new Float32Array(v); for (let i = 0; i < v; i++, o += 8) A[i] = buf.readFloatLE(o); }
  const I = new Int32Array(n); for (let i = 0; i < n; i++, o += 4) I[i] = buf.readInt32LE(o);
  return { v, n, P, C, S, A, I, sem2 };
}
const rows = [];
for (const f of readdirSync(root).filter((f) => f.endsWith('.bytes')).sort()) {
  const name = f.slice(0, -6);
  if (!filter.test(name) || /_lod\d$|_lo$|Lo$|_s[123]$|_s[123]_lo/.test(name)) continue;
  const m = parse(readFileSync(join(root, f))); if (!m) continue;
  let area = 0, lum = 0, hi = 0, lo = 0, sat = 0, plain = 0, atlas = 0; const kind = new Array(16).fill(0);
  let x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = -1e9, z0 = 1e9, z1 = -1e9;
  for (let i = 0; i < m.v; i++) { const x = m.P[i * 3], y = m.P[i * 3 + 1], z = m.P[i * 3 + 2]; x0 = Math.min(x0, x); x1 = Math.max(x1, x); y0 = Math.min(y0, y); y1 = Math.max(y1, y); z0 = Math.min(z0, z); z1 = Math.max(z1, z); }
  for (let t = 0; t < m.n; t += 3) {
    const a = m.I[t], b = m.I[t + 1], c = m.I[t + 2];
    const ux = m.P[b * 3] - m.P[a * 3], uy = m.P[b * 3 + 1] - m.P[a * 3 + 1], uz = m.P[b * 3 + 2] - m.P[a * 3 + 2];
    const vx = m.P[c * 3] - m.P[a * 3], vy = m.P[c * 3 + 1] - m.P[a * 3 + 1], vz = m.P[c * 3 + 2] - m.P[a * 3 + 2];
    const ar = Math.hypot(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx) / 2; if (!(ar > 0)) continue;
    const r = (m.C[a * 4] + m.C[b * 4] + m.C[c * 4]) / 765, g = (m.C[a * 4 + 1] + m.C[b * 4 + 1] + m.C[c * 4 + 1]) / 765, bl = (m.C[a * 4 + 2] + m.C[b * 4 + 2] + m.C[c * 4 + 2]) / 765;
    const k = Math.round(m.S[a]) & 15, isAtlas = m.A && m.A[a] > -.5;
    area += ar; kind[k] += ar; if (isAtlas) { atlas += ar; continue; }
    const l = r * .299 + g * .587 + bl * .114, mx = Math.max(r, g, bl), mn = Math.min(r, g, bl), s = mx > 0 ? (mx - mn) / mx : 0;
    if (k === 12 || k === 13) continue;   // foliage and skin keep their own colour
    lum += l * ar; if (l > .62) hi += ar; if (l < .05) lo += ar; if (s > .55 && l > .12) sat += ar; if (k === 0) plain += ar;
  }
  const col = area - atlas - kind[12] - kind[13];
  rows.push({ name, tris: m.n / 3, sem2: m.sem2, atlas: atlas / area, lum: col > 0 ? lum / col : 0, hi: col > 0 ? hi / col : 0, lo: col > 0 ? lo / col : 0,
    sat: col > 0 ? sat / col : 0, plain: col > 0 ? plain / col : 0, w: (x1 - x0) * 25, h: (y1 - y0) * 25, d: (z1 - z0) * 25,
    kinds: kind.map((a2, i) => [KINDS[i], a2 / area]).filter((e) => e[1] > .04).sort((p, q) => q[1] - p[1]).map(([k2, a2]) => `${k2} ${(a2 * 100).toFixed(0)}%`).join(', ') });
}
const pct = (x) => (x * 100).toFixed(0).padStart(3) + '%';
console.log('model'.padEnd(30), 'tris'.padStart(6), 'atlas', ' lum', ' >.62', ' sat', 'plain', '  size m (w x h x d)', ' kinds');
for (const r of rows) console.log(r.name.padEnd(30), String(r.tris).padStart(6), pct(r.atlas), r.lum.toFixed(2), pct(r.hi), pct(r.sat), pct(r.plain), `${r.w.toFixed(1)} x ${r.h.toFixed(1)} x ${r.d.toFixed(1)}`.padStart(20), ' ' + r.kinds);
if (csv) writeFileSync(csv, 'model,tris,atlas,lum,hi,sat,plain,w,h,d,kinds\n' + rows.map((r) => [r.name, r.tris, r.atlas.toFixed(3), r.lum.toFixed(3), r.hi.toFixed(3), r.sat.toFixed(3), r.plain.toFixed(3), r.w.toFixed(2), r.h.toFixed(2), r.d.toFixed(2), '"' + r.kinds + '"'].join(',')).join('\n'));
