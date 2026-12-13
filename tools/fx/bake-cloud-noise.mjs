// Bakes the tileable 3D cloud noise the mushroom cloud's ray march samples (SE/NukePlume, EffectsRenderer.Mushroom.cs).
//   node tools/fx/bake-cloud-noise.mjs [out.bytes]
// Writes N^3 RGBA8, x fastest then y then z (Texture3D.SetPixelData order), every channel tiling with period N:
//   R  Perlin-Worley (fbm Perlin remapped by inverted Worley): the billowy, cauliflower base shape
//   G  inverted Worley fbm at 2x the base frequency: round puffs for the edge erosion
//   B  inverted Worley fbm at 4x: fine detail
//   A  Perlin fbm at 2x: soft variation (soot cover, colour)
// Deterministic (fixed seed). Nuke VFX pass, 2026-12-13.
import fs from 'node:fs';
import path from 'node:path';

const N = 64;
const out = process.argv[2] || path.join(path.dirname(new URL(import.meta.url).pathname.replace(/^\/(\w:)/, '$1')),
  '../../unity/Assets/ShatteredEmpires/Runtime/Resources/Textures/CloudNoise3D.bytes');

let seed = 1234567;
const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
const hashTable = new Uint32Array(4096);
for (let i = 0; i < hashTable.length; i++) hashTable[i] = (rnd() * 4294967296) >>> 0;
const mod = (a, p) => ((a % p) + p) % p;
function hash(x, y, z, p, salt) {
  x = mod(x, p); y = mod(y, p); z = mod(z, p);
  return hashTable[(x * 73856093 ^ y * 19349663 ^ z * 83492791 ^ salt * 2654435761) & 4095] ^ hashTable[(x + y * 31 + z * 977 + salt * 131) & 4095];
}
// gradient noise with lattice period p
const grads = [];
for (let i = 0; i < 64; i++) { const t = rnd() * Math.PI * 2, u = rnd() * 2 - 1, s = Math.sqrt(1 - u * u); grads.push([s * Math.cos(t), s * Math.sin(t), u]); }
const fade = t => t * t * t * (t * (t * 6 - 15) + 10);
function perlin(x, y, z, p, salt) {
  const xi = Math.floor(x), yi = Math.floor(y), zi = Math.floor(z);
  const xf = x - xi, yf = y - yi, zf = z - zi;
  const u = fade(xf), v = fade(yf), w = fade(zf);
  let acc = 0;
  for (let c = 0; c < 8; c++) {
    const dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1;
    const g = grads[hash(xi + dx, yi + dy, zi + dz, p, salt) & 63];
    const d = g[0] * (xf - dx) + g[1] * (yf - dy) + g[2] * (zf - dz);
    acc += d * (dx ? u : 1 - u) * (dy ? v : 1 - v) * (dz ? w : 1 - w);
  }
  return acc;   // about -0.9 .. 0.9
}
// Worley F1 with one feature point per cell, period p
function worley(x, y, z, p, salt) {
  const xi = Math.floor(x), yi = Math.floor(y), zi = Math.floor(z);
  let best = 9;
  for (let dz = -1; dz <= 1; dz++) for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
    const h = hash(xi + dx, yi + dy, zi + dz, p, salt);
    const fx = xi + dx + (h & 1023) / 1023, fy = yi + dy + ((h >>> 10) & 1023) / 1023, fz = zi + dz + ((h >>> 20) & 1023) / 1023;
    const d = (fx - x) ** 2 + (fy - y) ** 2 + (fz - z) ** 2;
    if (d < best) best = d;
  }
  return Math.min(1, Math.sqrt(best));
}
const sat = v => Math.max(0, Math.min(1, v));
const remap = (v, a, b, c, d) => c + (v - a) / (b - a) * (d - c);
function perlinFbm(x, y, z, f, salt) {
  let s = 0, amp = .5, tot = 0;
  for (let o = 0; o < 4; o++) { s += perlin(x * f, y * f, z * f, f, salt + o) * amp; tot += amp; amp *= .5; f *= 2; }
  return sat(s / tot * .85 + .5);
}
function worleyFbm(x, y, z, f, salt) {
  const a = 1 - worley(x * f, y * f, z * f, f, salt);
  const b = 1 - worley(x * f * 2, y * f * 2, z * f * 2, f * 2, salt + 7);
  const c = 1 - worley(x * f * 4, y * f * 4, z * f * 4, f * 4, salt + 13);
  return a * .625 + b * .25 + c * .125;
}

const buf = Buffer.alloc(N * N * N * 4);
const t0 = Date.now();
for (let z = 0; z < N; z++) {
  for (let y = 0; y < N; y++) for (let x = 0; x < N; x++) {
    const u = x / N, v = y / N, w = z / N;
    const pf = perlinFbm(u, v, w, 4, 1);
    const wf = worleyFbm(u, v, w, 4, 21);
    const pw = sat(remap(pf, wf - 1, 1, 0, 1));
    const g = worleyFbm(u, v, w, 8, 41);
    const b = worleyFbm(u, v, w, 16, 61);
    const a = perlinFbm(u, v, w, 8, 81);
    const i = ((z * N + y) * N + x) * 4;
    buf[i] = Math.round(sat(pw) * 255); buf[i + 1] = Math.round(sat(g) * 255);
    buf[i + 2] = Math.round(sat(b) * 255); buf[i + 3] = Math.round(sat(a) * 255);
  }
}
// stretch each channel to the full 0..1 range (2nd..98th percentile) so the shader's thresholds mean the same everywhere
for (let ch = 0; ch < 4; ch++) {
  const hist = new Uint32Array(256);
  for (let i = ch; i < buf.length; i += 4) hist[buf[i]]++;
  const total = N * N * N; let acc = 0, lo = 0, hi = 255;
  for (let k = 0; k < 256; k++) { acc += hist[k]; if (acc < total * .02) lo = k; if (acc < total * .98) hi = k + 1; }
  for (let i = ch; i < buf.length; i += 4) buf[i] = Math.round(sat((buf[i] - lo) / Math.max(1, hi - lo)) * 255);
  console.log(`channel ${'RGBA'[ch]}: stretched ${lo}..${hi}`);
}
fs.writeFileSync(out, buf);
console.log(`wrote ${out} (${N}^3 RGBA8, ${buf.length} bytes) in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
