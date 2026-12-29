// Shared helpers for the fb/music audio tools: ffmpeg decode/encode, EBU R128 measurement, band energy, seam search.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

export const FF = process.env.FFMPEG || 'D:/Tools/ffmpeg/ffmpeg.exe';

function run(args, opts = {}) {
  const r = spawnSync(FF, ['-hide_banner', '-nostdin', ...args], { maxBuffer: 1 << 30, ...opts });
  if (r.status !== 0 && !opts.allowFail) throw new Error(`ffmpeg failed: ${args.join(' ')}\n${r.stderr?.toString().slice(-2000)}`);
  return r;
}

/** Decode to interleaved float32 at `rate` with `channels`. Returns { data: Float32Array[], rate } (one array per channel). */
export function decode(file, rate = 44100, channels = 2) {
  const r = run(['-i', file, '-f', 'f32le', '-acodec', 'pcm_f32le', '-ac', String(channels), '-ar', String(rate), 'pipe:1']);
  const buf = r.stdout;
  const all = new Float32Array(buf.buffer, buf.byteOffset, Math.floor(buf.length / 4));
  const n = Math.floor(all.length / channels);
  const data = Array.from({ length: channels }, () => new Float32Array(n));
  for (let i = 0; i < n; i++) for (let c = 0; c < channels; c++) data[c][i] = all[i * channels + c];
  return { data, rate };
}

/** Write channels as a temporary float WAV-free raw and encode with ffmpeg (extra filters optional). */
export function encode(data, rate, out, { filters = '', codec = 'ogg', quality = 4 } = {}) {
  const ch = data.length, n = data[0].length;
  const inter = new Float32Array(n * ch);
  for (let i = 0; i < n; i++) for (let c = 0; c < ch; c++) inter[i * ch + c] = data[c][i];
  const tmp = path.join(os.tmpdir(), `se_audio_${process.pid}_${Math.random().toString(36).slice(2)}.f32`);
  fs.writeFileSync(tmp, Buffer.from(inter.buffer));
  const args = ['-y', '-f', 'f32le', '-ar', String(rate), '-ac', String(ch), '-i', tmp];
  if (filters) args.push('-af', filters);
  if (codec === 'ogg') args.push('-c:a', 'libvorbis', '-q:a', String(quality), '-ar', '44100');
  else args.push('-c:a', 'pcm_s16le', '-ar', '44100');
  args.push(out);
  try { run(args); } finally { fs.rmSync(tmp, { force: true }); }
}

/** EBU R128: integrated loudness (LUFS), loudness range (LU), true peak (dBTP). */
export function loudness(file, extraFilter = '') {
  const r = run(['-nostats', '-i', file, '-af', (extraFilter ? extraFilter + ',' : '') + 'ebur128=peak=true', '-f', 'null', '-'], { allowFail: true });
  const s = r.stderr.toString();
  const sum = s.slice(s.lastIndexOf('Summary:'));
  const num = (re) => { const m = sum.match(re); return m ? Number(m[1]) : NaN; };
  return { I: num(/I:\s+(-?[\d.]+|-inf) LUFS/), LRA: num(/LRA:\s+(-?[\d.]+) LU/), TP: num(/Peak:\s+(-?[\d.]+|-inf) dBFS/) };
}

/** Peak, clipped-sample count (|x| >= .999) and RMS per channel-summed signal. */
export function stats(data) {
  let peak = 0, clip = 0, sum = 0, n = 0;
  for (const ch of data) for (let i = 0; i < ch.length; i++) { const a = Math.abs(ch[i]); if (a > peak) peak = a; if (a >= 0.999) clip++; sum += ch[i] * ch[i]; n++; }
  return { peak, clip, rms: Math.sqrt(sum / Math.max(1, n)) };
}

export function mono(data) {
  const n = data[0].length, m = new Float32Array(n);
  for (const ch of data) for (let i = 0; i < n; i++) m[i] += ch[i] / data.length;
  return m;
}

/** One-pole band split envelope: per hop (s), the RMS of low (<200 Hz), mid (200-2.5k) and high (>2.5k). */
export function bandEnvelope(x, rate, hop = 0.05) {
  const a = (f) => Math.exp(-2 * Math.PI * f / rate);
  const aL = a(200), aH = a(2500);
  let l = 0, h = 0;
  const H = Math.round(hop * rate), frames = Math.floor(x.length / H);
  const out = { low: new Float32Array(frames), mid: new Float32Array(frames), high: new Float32Array(frames) };
  for (let f = 0; f < frames; f++) {
    let sl = 0, sm = 0, sh = 0;
    for (let i = f * H; i < (f + 1) * H; i++) {
      l = aL * l + (1 - aL) * x[i];
      h = aH * h + (1 - aH) * x[i];
      const low = l, mid = h - l, high = x[i] - h;
      sl += low * low; sm += mid * mid; sh += high * high;
    }
    out.low[f] = Math.sqrt(sl / H); out.mid[f] = Math.sqrt(sm / H); out.high[f] = Math.sqrt(sh / H);
  }
  return out;
}

/** Spectral sanity: share of energy in low / mid / high bands and the longest near-silent stretch (s). */
export function spectralSanity(x, rate) {
  const env = bandEnvelope(x, rate, 0.05);
  let L = 0, M = 0, Hh = 0, longest = 0, run = 0;
  for (let i = 0; i < env.low.length; i++) {
    L += env.low[i] ** 2; M += env.mid[i] ** 2; Hh += env.high[i] ** 2;
    const tot = Math.sqrt(env.low[i] ** 2 + env.mid[i] ** 2 + env.high[i] ** 2);
    if (tot < 0.003) { run++; if (run > longest) longest = run; } else run = 0;
  }
  const T = L + M + Hh || 1;
  return { low: L / T, mid: M / T, high: Hh / T, longestSilence: longest * 0.05 };
}

/** Feature distance between the windows starting at frames a and b (log band energies), length w frames. */
export function windowDistance(env, a, b, w) {
  let d = 0;
  for (let i = 0; i < w; i++) for (const k of ['low', 'mid', 'high']) {
    const x = Math.log(env[k][a + i] + 1e-4), y = Math.log(env[k][b + i] + 1e-4);
    d += (x - y) ** 2;
  }
  return Math.sqrt(d / (w * 3));
}

/**
 * Build a seamless loop: out = seg[S, E) with its first X seconds equal-power crossfaded with seg[E, E+X) (so the end
 * runs on into the blended start). S and E sit on bar lines; E is chosen to make the material around the seam match.
 */
export function makeLoop(data, rate, { bpm, beatsPerBar = 4, minLoop = 40, tailGuard = 7, xfadeBars = 1 }) {
  const n = data[0].length, dur = n / rate;
  const bar = 60 / bpm * beatsPerBar;
  const X = Math.max(1.5, bar * xfadeBars);
  const env = bandEnvelope(mono(data), rate, 0.05);
  const fr = (s) => Math.round(s / 0.05);
  const w = fr(Math.min(4, X * 1.5));
  let best = null;
  for (let sb = 0; sb * bar < Math.min(12, dur / 4); sb++) {
    const S = sb * bar;
    for (let eb = sb + 1; ; eb++) {
      const E = eb * bar;
      if (E + X > dur - tailGuard) break;
      if (E - S < minLoop) continue;
      if (fr(E) + w >= env.low.length) break;
      const dist = windowDistance(env, fr(S), fr(E), w);
      const score = dist - (E - S) / dur * 0.15;   // a slight preference for long loops
      if (!best || score < best.score) best = { S, E, dist, score };
    }
  }
  if (!best) throw new Error('track too short to loop');
  const s0 = Math.round(best.S * rate), e0 = Math.round(best.E * rate), xn = Math.round(X * rate);
  const out = data.map((ch) => {
    const o = ch.slice(s0, e0);
    for (let i = 0; i < xn; i++) {
      const t = i / xn, gin = Math.sin(t * Math.PI / 2), gout = Math.cos(t * Math.PI / 2);
      o[i] = ch[s0 + i] * gin + ch[e0 + i] * gout;
    }
    return o;
  });
  return { data: out, S: best.S, E: best.E, seamDistance: best.dist, crossfade: X };
}

/** Seam check on a finished loop: the jump in level across the wrap point (dB), from the last and first 100 ms and 1 s. */
export function seamJump(data, rate) {
  const m = mono(data), k = Math.round(0.1 * rate);
  const rms = (a, b) => { let s = 0; for (let i = a; i < b; i++) s += m[i] * m[i]; return Math.sqrt(s / (b - a)) + 1e-6; };
  const end = rms(m.length - k, m.length), start = rms(0, k);
  const sampleJump = Math.abs(m[m.length - 1] - m[0]);
  // the same over the last and first second: a whole bar dropping out (or swelling) across the wrap
  const K = Math.min(rate, m.length >> 2), end1 = rms(m.length - K, m.length), start1 = rms(0, K);
  return { db: Math.abs(20 * Math.log10(end / start)), db1s: Math.abs(20 * Math.log10(end1 / start1)), sampleJump };
}

export function gainDb(data, db) { const g = 10 ** (db / 20); for (const ch of data) for (let i = 0; i < ch.length; i++) ch[i] *= g; }
export function fade(data, rate, inS, outS) {
  const n = data[0].length, a = Math.round(inS * rate), b = Math.round(outS * rate);
  for (const ch of data) {
    for (let i = 0; i < a && i < n; i++) ch[i] *= i / a;
    for (let i = 0; i < b && i < n; i++) ch[n - 1 - i] *= i / b;
  }
}
/** Trim leading/trailing near-silence (threshold in linear amplitude), keeping `pad` seconds. */
export function trimSilence(data, rate, thr = 0.003, pad = 0.02) {
  const m = mono(data); let a = 0, b = m.length - 1;
  while (a < b && Math.abs(m[a]) < thr) a++;
  while (b > a && Math.abs(m[b]) < thr) b--;
  a = Math.max(0, a - Math.round(pad * rate)); b = Math.min(m.length, b + Math.round(pad * rate));
  return data.map((ch) => ch.slice(a, b));
}
