// fb/firelook step-3 A/B: raw sequence (ffmpeg -f rawvideo) -> FireCards atlas. Run: node tools/fire/cc0_card_atlas.js <raw> <w> <h> <ch> <start> <step> <out.raw> <t|c> [cropLeft cropTop cropWidth]; then ffmpeg -f rawvideo -pix_fmt rgba -s 1024x2048 -i out.raw Atlas.png
// atlas.js <raw in> <w> <h> <ch 1|3> <start> <step> <out raw> <mode t|c>
// builds an 8 x 8 loop atlas of 128 x 256 cells (frame k at column k % 8, row k / 8 from the BOTTOM of the image, as
// FlameAtlas) from a raw sequence (frame 0 = source frame 0 of the raw): atlas frame k = source(start + step k); the last 8
// frames cross-fade into the frames just before start, so frame 63 runs into frame 0. r heat, g heat (unused), b 0, a cover.
const fs = require('fs');
const [inp, w, h, ch, start, step, out, mode] = [process.argv[2], +process.argv[3], +process.argv[4], +process.argv[5], +process.argv[6], +process.argv[7], process.argv[8], process.argv[9]];
const [kx0, ky0, kw] = [+(process.argv[10]||0), +(process.argv[11]||0), +(process.argv[12]||w)]; // crop: left, top, width (height 2 width, ending at the source bottom)
const src = fs.readFileSync(inp); const fsz = w * h * ch; const nsrc = Math.floor(src.length / fsz);
const CW = 128, CH = 256, AW = CW * 8, AH = CH * 8; const atlas = Buffer.alloc(AW * AH * 4);
function val(f, x, y) { // 0..1 heat at source pixel (top-down rows)
  const o = f * fsz + (y * w + x) * ch;
  if (ch === 1) return src[o] / 255;
  const r = src[o] / 255, g = src[o + 1] / 255, b = src[o + 2] / 255; return Math.min(1, .45 * r + .45 * g + .1 * b);
}
function samp(f, u, v) { // bilinear, u,v in source pixels
  const x0 = Math.max(0, Math.min(w - 2, Math.floor(u))), y0 = Math.max(0, Math.min(h - 2, Math.floor(v))); const fx = Math.min(1, Math.max(0, u - x0)), fy = Math.min(1, Math.max(0, v - y0));
  return val(f, x0, y0) * (1 - fx) * (1 - fy) + val(f, x0 + 1, y0) * fx * (1 - fy) + val(f, x0, y0 + 1) * (1 - fx) * fy + val(f, x0 + 1, y0 + 1) * fx * fy;
}
const scale = kw / CW; const ph = Math.min(CH, (h - ky0) / scale); // crop height in cell pixels
const sm = (a, b, x) => { const t = Math.min(1, Math.max(0, (x - a) / (b - a))); return t * t * (3 - 2 * t); };
for (let k = 0; k < 64; k++) {
  const fa = start + step * k; let fb = -1, wb = 0;
  if (k >= 56) { wb = (k - 55) / 9; fb = fa - 64 * step; }
  if (fa >= nsrc || fb >= nsrc) throw new Error('source too short');
  const cx = (k % 8) * CW, cyTop = (7 - Math.floor(k / 8)) * CH; // image rows are top-down; row k/8 from the bottom
  for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) {
    const sy = (y - (CH - ph)) * scale; // bottom-aligned: the root on the cell's bottom edge
    let t = 0;
    if (sy >= 0) { const su = kx0 + (x + .5) * scale - .5, sv = ky0 + (h - ky0 - ph * scale) + sy + .5 * scale - .5; t = samp(fa, su, sv); if (fb >= 0) t = t * (1 - wb) + samp(fb, su, sv) * wb; }
    const heat = mode === 't' ? t : Math.pow(t, .8);
    const cover = mode === 't' ? sm(.3, .65, t) : sm(.03, .35, t);
    const o = ((cyTop + y) * AW + cx + x) * 4;
    atlas[o] = Math.round(heat * 255); atlas[o + 1] = Math.round(heat * 255); atlas[o + 2] = 0; atlas[o + 3] = Math.round(cover * 255);
  }
}
fs.writeFileSync(out, atlas); console.log('atlas', AW, AH, 'from', nsrc, 'frames');
