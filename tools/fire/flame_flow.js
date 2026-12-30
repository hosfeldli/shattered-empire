// flow.js <atlas rgba raw, 1024x2048 top-down> <out raw rgba 512x1024 top-down>
// A line-for-line port of tools/blender/build_flame_flow.py (pyramidal Lucas-Kanade on heat + coverage, the vectors spread
// from inside each tongue into the air round it, smoothed) for when no Blender can be started: the same output format
// (8 x 8 frames of 64 x 128; r, g the flow from frame k to k + 1 in frame uv, .5 + d / (2 RANGE); b trust; a 1).
const fs = require('fs');
const [SRC, OUT] = [process.argv[2], process.argv[3]];
const COLS = 8, FRAMES = 64, RANGE = .16, OW = 64, OH = 128, W = 1024, H = 2048;
const raw = fs.readFileSync(SRC);
const FW = W / COLS, FH = H / (FRAMES / COLS);
// bottom-up rows, as Blender's pixels
const px = (x, y, ch) => raw[((H - 1 - y) * W + x) * 4 + ch] / 255;
function A(w, h, v) { const a = new Float32Array(w * h); if (v) a.fill(v); a.w = w; a.h = h; return a; }
function frame(k) {
  const r = Math.floor(k / COLS), c = k % COLS; const I = A(FW, FH), C = A(FW, FH);
  for (let y = 0; y < FH; y++) for (let x = 0; x < FW; x++) { const X = c * FW + x, Y = r * FH + y; const R = px(X, Y, 0), G = px(X, Y, 1), Al = px(X, Y, 3); I[y * FW + x] = R * .5 + Al * .7 + G * .15; C[y * FW + x] = Al; }
  return [I, C];
}
function box(a, r) {
  const w = a.w, h = a.h, n = 2 * r + 1, pw = w + 2 * r, ph = h + 2 * r;
  const cs = new Float64Array((pw + 1) * (ph + 1));
  for (let y = 0; y < ph; y++) { let row = 0; const sy = Math.min(h - 1, Math.max(0, y - r));
    for (let x = 0; x < pw; x++) { const sx = Math.min(w - 1, Math.max(0, x - r)); row += a[sy * w + sx]; cs[(y + 1) * (pw + 1) + x + 1] = cs[y * (pw + 1) + x + 1] + row; } }
  const o = A(w, h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const y1 = y + n, x1 = x + n; o[y * w + x] = (cs[y1 * (pw + 1) + x1] - cs[y * (pw + 1) + x1] - cs[y1 * (pw + 1) + x] + cs[y * (pw + 1) + x]) / (n * n); }
  return o;
}
function blur(a, r, passes = 2) { for (let i = 0; i < passes; i++) a = box(a, r); return a; }
function sample(a, x, y) {
  const w = a.w, h = a.h; x = Math.min(w - 1.001, Math.max(0, x)); y = Math.min(h - 1.001, Math.max(0, y));
  const x0 = Math.floor(x), y0 = Math.floor(y), fx = x - x0, fy = y - y0;
  return a[y0 * w + x0] * (1 - fx) * (1 - fy) + a[y0 * w + x0 + 1] * fx * (1 - fy) + a[(y0 + 1) * w + x0] * (1 - fx) * fy + a[(y0 + 1) * w + x0 + 1] * fx * fy;
}
function down(a) { const w = a.w >> 1, h = a.h >> 1, o = A(w, h); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) o[y * w + x] = (a[2 * y * a.w + 2 * x] + a[2 * y * a.w + 2 * x + 1] + a[(2 * y + 1) * a.w + 2 * x] + a[(2 * y + 1) * a.w + 2 * x + 1]) * .25; return o; }
function up(a, w, h) { const o = A(w, h); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) o[y * w + x] = sample(a, (x + .5) / 2 - .5, (y + .5) / 2 - .5); return o; }
function grad(a, axis) { // numpy.gradient: central inside, one-sided at the edges
  const w = a.w, h = a.h, o = A(w, h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    if (axis === 1) o[y * w + x] = x === 0 ? a[y * w + 1] - a[y * w] : x === w - 1 ? a[y * w + x] - a[y * w + x - 1] : (a[y * w + x + 1] - a[y * w + x - 1]) * .5;
    else o[y * w + x] = y === 0 ? a[w + x] - a[x] : y === h - 1 ? a[y * w + x] - a[(y - 1) * w + x] : (a[(y + 1) * w + x] - a[(y - 1) * w + x]) * .5;
  }
  return o;
}
const mul = (a, b) => { const o = A(a.w, a.h); for (let i = 0; i < a.length; i++) o[i] = a[i] * b[i]; return o; };
function lk(i0, i1, levels = 4, iters = 5, win = 4) {
  const p0 = [i0], p1 = [i1];
  for (let l = 0; l < levels - 1; l++) { p0.push(down(p0[p0.length - 1])); p1.push(down(p1[p1.length - 1])); }
  let u = A(p0[levels - 1].w, p0[levels - 1].h), v = A(u.w, u.h);
  for (let lv = levels - 1; lv >= 0; lv--) {
    const a = p0[lv], b = p1[lv], w = a.w, h = a.h;
    if (u.w !== w) { u = up(u, w, h); v = up(v, w, h); for (let i = 0; i < u.length; i++) { u[i] *= 2; v[i] *= 2; } }
    for (let it = 0; it < iters; it++) {
      const bw = A(w, h); for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) bw[y * w + x] = sample(b, x + u[y * w + x], y + v[y * w + x]);
      const ga = grad(a, 1), gb = grad(bw, 1), ha = grad(a, 0), hb = grad(bw, 0);
      const gx = A(w, h), gy = A(w, h), itd = A(w, h);
      for (let i = 0; i < gx.length; i++) { gx[i] = (ga[i] + gb[i]) * .5; gy[i] = (ha[i] + hb[i]) * .5; itd[i] = bw[i] - a[i]; }
      const sxx = blur(mul(gx, gx), win, 1), syy = blur(mul(gy, gy), win, 1), sxy = blur(mul(gx, gy), win, 1), sxt = blur(mul(gx, itd), win, 1), syt = blur(mul(gy, itd), win, 1);
      for (let i = 0; i < u.length; i++) {
        const xx = sxx[i] + 1e-4, yy = syy[i] + 1e-4, xy = sxy[i]; const det = xx * yy - xy * xy;
        const du = (-yy * sxt[i] + xy * syt[i]) / det, dv = (xy * sxt[i] - xx * syt[i]) / det;
        const conf = Math.min(1, Math.max(0, det / (det + 2e-5)));
        u[i] += Math.min(2, Math.max(-2, du * conf)); v[i] += Math.min(2, Math.max(-2, dv * conf));
      }
      u = blur(u, 1, 1); v = blur(v, 1, 1);
    }
  }
  return [u, v];
}
const out = new Float32Array(OW * COLS * OH * (FRAMES / COLS) * 4); const OWT = OW * COLS; const mags = [];
for (let k = 0; k < FRAMES; k++) {
  const [i0, c0] = frame(k), [i1, c1] = frame((k + 1) % FRAMES);
  let [u, v] = lk(i0, i1);
  const wgt = A(FW, FH); for (let i = 0; i < wgt.length; i++) wgt[i] = Math.pow(Math.min(1, Math.max(0, Math.max(c0[i], c1[i]) * 2.5)), 1.5);
  const big = 12, bw = blur(wgt, big), su = blur(mul(u, wgt), big), sv = blur(mul(v, wgt), big);
  for (let i = 0; i < u.length; i++) { const d = Math.max(bw[i], 1e-3); u[i] = u[i] * wgt[i] + su[i] / d * (1 - wgt[i]); v[i] = v[i] * wgt[i] + sv[i] / d * (1 - wgt[i]); }
  u = blur(u, 2); v = blur(v, 2);
  const cb = blur(wgt, 4);
  const r = Math.floor(k / COLS), c = k % COLS; const mk = [];
  for (let y = 0; y < OH; y++) for (let x = 0; x < OW; x++) {
    let du = 0, dv = 0, cf = 0;
    for (let yy = 0; yy < 2; yy++) for (let xx = 0; xx < 2; xx++) { const i = (2 * y + yy) * FW + 2 * x + xx; du += u[i] / FW; dv += v[i] / FH; cf += Math.min(1, Math.max(0, cb[i] * 1.6)); }
    du *= .25; dv *= .25; cf *= .25; mk.push(Math.hypot(du, dv));
    const o = (((r * OH + y) * OWT) + c * OW + x) * 4;
    out[o] = Math.min(1, Math.max(0, .5 + du / (2 * RANGE))); out[o + 1] = Math.min(1, Math.max(0, .5 + dv / (2 * RANGE))); out[o + 2] = cf; out[o + 3] = 1;
  }
  mk.sort((p, q) => p - q); mags.push(mk[Math.floor(mk.length * .99)]);
}
mags.sort((p, q) => p - q);
console.log('[se] flow 99th percentile per frame (frame uv): min', mags[0].toFixed(4), 'median', mags[32].toFixed(4), 'max', mags[63].toFixed(4), 'range', RANGE);
// out is bottom-up: write top-down bytes for ffmpeg
const OHT = OH * (FRAMES / COLS), buf = Buffer.alloc(OWT * OHT * 4);
for (let y = 0; y < OHT; y++) for (let x = 0; x < OWT * 4; x++) buf[(OHT - 1 - y) * OWT * 4 + x] = Math.round(out[y * OWT * 4 + x] * 255);
fs.writeFileSync(OUT, buf); console.log('[se] wrote', OUT, OWT, OHT);
