#!/usr/bin/env node
// The Blight's swarm sound (2026-12-20, docs/feedback/2026-12-18/progress/blightaudio.md): a heaving mass of chitinous
// bodies climbing over each other. Built from dry click and scrabble "grains" cut out of four CC0 freesound recordings
// (insects, a crab, nails on rock), scattered and layered by this script with synthesized chitin clicks, rasps and a
// churning rumble. No wet or liquid layer: grains whose decay is long or whose energy sits low are rejected.
//
//   node tools/blight-swarm-audio.mjs <download-dir> [ffmpeg] [out-dir]
//
// <download-dir> holds one folder per source (names below) with the freesound HQ preview inside; every file is checked
// against its SHA-256. Writes Ogg Vorbis to unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded by default,
// with blight-edits.json beside it. Deterministic: fixed seeds reproduce the same files.
//
// Outputs (mono, 44.1 kHz):
//   blight_swarm_far     16 s seamless loop: the tide heard from afar, a rolling roar of skitter over a low churn
//   blight_swarm_near    12 s seamless loop: close up, single scrabbling legs, clicks and carapace rasps
//   blight_chitter_0..3  chitters and stridulating shrieks (positional one-shots)
//   blight_crunch_0..3   a carapace cracking (replaces the old wet squelch on hits and deaths)
//   blight_worm_leap_0/1, blight_worm_dive_0/1, blight_worm_erupt_0/1   the Worm's grinding mass
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync, spawnSync } from 'node:child_process';

const R = 44100;
const DL = process.argv[2];
const FF = process.argv[3] || 'ffmpeg';
const OUT = path.resolve(process.argv[4] || 'unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded');
if (!DL) { console.error('usage: node tools/blight-swarm-audio.mjs <download-dir> [ffmpeg] [out-dir]'); process.exit(1); }

const SOURCES = [
  { dir: 'crab_walking', file: '761559_16036556-hq.ogg', sha: '6c2b15222a463db79ab0cb691b41ff825be15084956ffe7ad516a63f53ae36d0',
    title: 'crab walking', author: 'stuniverso', url: 'https://freesound.org/people/stuniverso/sounds/761559/' },
  { dir: 'swarm_of_roaches', file: '380769_1732954-hq.ogg', sha: '1b4e08dd7828367656dd608678083a4759d125d104ded3548fc3351a1a1d9548',
    title: 'BS _Swarm of roaches.wav', author: 'szczur_banshee', url: 'https://freesound.org/people/szczur_banshee/sounds/380769/' },
  { dir: 'bug_legs_tapping', file: '828623_7834773-hq.ogg', sha: '575437b92e92fa5b74295082bd09b93a7772829144e422a873c3f09422927e1e',
    title: 'bug legs tapping', author: 'c64cosmin', url: 'https://freesound.org/people/c64cosmin/sounds/828623/' },
  { dir: 'claws_rock', file: '506687_10949426-hq.ogg', sha: '0cebde38dcdab2a9f0b27add31ce1a056e8079abf89081801456a08aab2765b5',
    title: 'Claws on smooth rock.wav', author: 'magzlurban', url: 'https://freesound.org/people/magzlurban/sounds/506687/' },
];

// ------------------------------------------------------------------ primitives
function rng(seed) { let s = seed >>> 0 || 1; return () => { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; return s / 4294967296; }; }
const N = (sec) => Math.round(sec * R);
function biquad(x, type, f, q = 0.707) {
  const o = new Float32Array(x.length); let x1 = 0, x2 = 0, y1 = 0, y2 = 0, b0, b1, b2, a1, a2, lastF = -1;
  const design = (fc) => {
    const w = 2 * Math.PI * Math.min(fc, R * 0.45) / R, c = Math.cos(w), s = Math.sin(w), al = s / (2 * q);
    let B0, B1, B2; const A0 = 1 + al, A1 = -2 * c, A2 = 1 - al;
    if (type === 'lp') { B0 = (1 - c) / 2; B1 = 1 - c; B2 = (1 - c) / 2; }
    else if (type === 'hp') { B0 = (1 + c) / 2; B1 = -(1 + c); B2 = (1 + c) / 2; }
    else { B0 = al; B1 = 0; B2 = -al; }   // band-pass (0 dB peak)
    b0 = B0 / A0; b1 = B1 / A0; b2 = B2 / A0; a1 = A1 / A0; a2 = A2 / A0;
  };
  for (let i = 0; i < x.length; i++) {
    const fc = typeof f === 'function' ? f(i) : f;
    if (lastF < 0 || (typeof f === 'function' && (i & 31) === 0 && fc !== lastF)) { design(fc); lastF = fc; }
    const y = b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
    x2 = x1; x1 = x[i]; y2 = y1; y1 = y; o[i] = y;
  }
  return o;
}
const lp = (x, f, q) => biquad(x, 'lp', f, q), hp = (x, f, q) => biquad(x, 'hp', f, q), bp = (x, f, q) => biquad(x, 'bp', f, q);
// a filter chain run over a loop seamlessly: process two copies back to back and keep the second
function loopFilter(x, fn) { const d = new Float32Array(x.length * 2); d.set(x); d.set(x, x.length); return fn(d).slice(x.length); }
function peak(x) { let m = 1e-9; for (const v of x) m = Math.max(m, Math.abs(v)); return m; }
function scale(x, k) { for (let i = 0; i < x.length; i++) x[i] *= k; return x; }
function normPeak(x, p = 1) { return scale(x, p / peak(x)); }
function rms(x) { let s = 0; for (const v of x) s += v * v; return Math.sqrt(s / x.length) + 1e-12; }
/** Scaled to an RMS level, so layers are balanced by their energy rather than their peaks. */
function normRms(x, level = 1) { return scale(x, level / rms(x)); }
function add(into, src, at, gain = 1, circular = false) {
  const n = into.length;
  for (let i = 0; i < src.length; i++) { let j = at + i; if (circular) j = ((j % n) + n) % n; else if (j < 0 || j >= n) continue; into[j] += src[i] * gain; }
  return into;
}
// linear-interpolated resample: rate > 1 raises the pitch and shortens
function resample(g, rate) {
  const n = Math.max(2, Math.floor(g.length / rate)), o = new Float32Array(n);
  for (let i = 0; i < n; i++) { const p = i * rate, a = Math.floor(p), t = p - a; o[i] = (g[a] ?? 0) * (1 - t) + (g[a + 1] ?? 0) * t; }
  return o;
}
// a smooth periodic random control (cosine-interpolated points every `step` s), lo..hi, periodic over n samples
function lfo(n, step, r, lo, hi) {
  const k = Math.max(2, Math.round(n / (step * R))), pts = Array.from({ length: k }, () => lo + (hi - lo) * r()), o = new Float32Array(n);
  for (let i = 0; i < n; i++) { const p = i / n * k, a = Math.floor(p), t = p - a, u = (1 - Math.cos(t * Math.PI)) / 2; o[i] = pts[a % k] * (1 - u) + pts[(a + 1) % k] * u; }
  return o;
}
function brown(n, r) { const o = new Float32Array(n); let v = 0; for (let i = 0; i < n; i++) { v = (v + 0.02 * (r() * 2 - 1)) / 1.02; o[i] = v * 3.5; } return o; }
function fadeEdges(x, inMs, outMs) {
  const a = N(inMs / 1000), b = N(outMs / 1000);
  for (let i = 0; i < a && i < x.length; i++) x[i] *= i / a;
  for (let i = 0; i < b && i < x.length; i++) x[x.length - 1 - i] *= i / b;
  return x;
}

// ------------------------------------------------------------------ source grains
function decode(file) {
  const buf = execFileSync(FF, ['-v', 'error', '-i', file, '-ac', '1', '-ar', String(R), '-f', 'f32le', '-'], { maxBuffer: 1 << 30 });
  return new Float32Array(buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.length));
}

/**
 * Dry transients out of a recording: onsets 10 dB over the preceding 20 ms, cut from 1 ms before to where the level has
 * fallen 30 dB (at most 45 ms). Kept only if it falls 12 dB within 22 ms (a click or a tap, not a squelch or a slide)
 * and its zero-crossing rate puts its energy above 1.6 kHz (no low, liquid body).
 */
function grains(x, max) {
  const h = hp(hp(x, 500), 500), W = N(.002), env = [];
  for (let i = 0; i + W <= h.length; i += W) { let s = 0; for (let j = 0; j < W; j++) s += h[i + j] * h[i + j]; env.push(10 * Math.log10(s / W + 1e-14)); }
  const out = [];
  for (let i = 10; i < env.length - 25; i++) {
    let floor = 0; for (let j = i - 10; j < i; j++) floor += env[j]; floor /= 10;
    if (!(env[i] - floor > 10 && env[i] >= env[i - 1] && env[i] >= env[i + 1] && env[i] > -60)) continue;
    let k = i; while (k < env.length - 1 && env[k] > env[i] - 12) k++;
    const decayMs = (k - i) * 2;
    let e = i; while (e < env.length - 1 && env[e] > env[i] - 30 && (e - i) * 2 < 45) e++;
    const a = Math.max(0, (i - 1) * W - N(.001)), b = Math.min(h.length, (e + 1) * W);
    const g = h.slice(a, b);
    let zc = 0; for (let j = 1; j < g.length; j++) if ((g[j] >= 0) !== (g[j - 1] >= 0)) zc++;
    const zcHz = zc / 2 / (g.length / R);
    i += 6;
    if (decayMs > 22 || zcHz < 1600 || g.length < N(.004)) continue;
    fadeEdges(g, .4, Math.min(8, g.length / R * 1000 * .4));
    out.push({ g: normPeak(g), level: env[i - 6], decayMs, zcHz });
  }
  out.sort((p, q) => q.level - p.level);
  return out.slice(0, max).map(o => o.g);
}

/** A synthesized chitin click: a noise tick through two resonances of a hard shell, a few ms long. */
function chitinClick(r, fLo = 2200, fHi = 5200) {
  const n = N(.022), tick = new Float32Array(n);
  for (let i = 0; i < 24; i++) tick[i] = (r() * 2 - 1) * (1 - i / 24);
  const f1 = fLo + (fHi - fLo) * r(), f2 = f1 * (1.55 + r() * .8), tau = .0015 + r() * .003;
  const a = bp(tick, f1, 9 + r() * 8), b = bp(tick, f2, 7 + r() * 6), o = new Float32Array(n);
  for (let i = 0; i < n; i++) o[i] = (a[i] + b[i] * .6) * Math.exp(-i / R / tau) + tick[i] * .15;
  return normPeak(o);
}

// ------------------------------------------------------------------ building blocks
let G = [], S = [];
const pick = (r, list) => list[Math.floor(r() * list.length)];
/** A leg scrabble: 3-7 taps of one grain, 14-38 ms apart, a little pitch and level wander; added at `at` (samples). */
function scrabble(buf, at, gain, r, opt = {}) {
  const legs = 3 + Math.floor(r() * 5), base = r() < (opt.synth ?? .3) ? pick(r, S) : pick(r, G);
  const rate0 = (opt.rate ?? 1) * (.85 + r() * .35);
  let t = at;
  for (let k = 0; k < legs; k++) {
    const g = resample(base, rate0 * (.94 + r() * .12));
    add(buf, g, t, gain * (.55 + r() * .45) * (k === 0 ? 1 : .85), opt.circular);
    t += N((14 + r() * 24) / 1000);
  }
}
/** A carapace rasp: plates dragged over each other, 180-420 micro-clicks a second through a shell resonance. */
function rasp(seconds, r, f = 2600) {
  const n = N(seconds), o = new Float32Array(n), rate = 180 + r() * 240;
  for (let t = 0; t < seconds; t += 1 / rate * (.7 + r() * .6)) {
    const u = t / seconds, env = Math.sin(Math.PI * Math.min(1, u * 1.15)) ** .7;
    add(o, pick(r, S), N(t), env * (.4 + r() * .6));
  }
  return normPeak(bp(o, f * (.8 + r() * .5), 1.4));
}
/** The mass grinding: dense pitched-down grains (a crunching, knocking churn, all dry), low-passed. */
function grind(seconds, perSec, r, cutoff = 900, circular = false) {
  const n = N(seconds), o = new Float32Array(n);
  const count = Math.round(seconds * perSec);
  for (let k = 0; k < count; k++) {
    const g = resample(pick(r, r() < .7 ? G : S), .18 + r() * .25);
    add(o, g, Math.floor(r() * n), .3 + r() * .7, circular);
  }
  const f = (x) => hp(lp(lp(x, cutoff), cutoff), 55);
  return normPeak(circular ? loopFilter(o, f) : f(o));
}
function rumble(seconds, r, cutoff = 150) { return normPeak(loopFilter(brown(N(seconds), r), x => hp(hp(lp(lp(x, cutoff), cutoff), 42), 42))); }

// ------------------------------------------------------------------ the sounds
/** The tide from afar: thousands of scrabbles a second swelling and sinking with the heave of the mass, air-softened. */
function swarmFar() {
  const r = rng(101), sec = 16, n = N(sec);
  const heave = lfo(n, 1.7, r, .45, 1), roll = lfo(n, .55, r, .7, 1);
  const sk = new Float32Array(n);
  const count = Math.round(sec * 950);
  for (let k = 0; k < count; k++) {
    const at = Math.floor(r() * n), h = heave[at] * roll[at];
    scrabble(sk, at, (.15 + r() * r() * .85) * h * h, r, { circular: true, synth: .35 });
  }
  const skitter = normRms(loopFilter(sk, x => hp(lp(lp(x, 4200), 5200), 280)));
  const gr = normRms(grind(sec, 260, r, 850, true)), rb = normRms(rumble(sec, r, 140));
  const o = new Float32Array(n);
  for (let i = 0; i < n; i++) o[i] = skitter[i] + gr[i] * .5 * heave[i] + rb[i] * .32 * (.6 + .4 * heave[i]);
  return o;
}
/** Close up: single scrabbling legs and clicks, short rasps, over a thin bed of the mass a little further off. */
function swarmNear() {
  const r = rng(202), sec = 12, n = N(sec);
  const fg = new Float32Array(n), bed = new Float32Array(n);
  for (let t = 0; t < sec; t += -Math.log(1 - r()) / 8.5) scrabble(fg, N(t), .35 + r() ** 1.5 * .65, r, { circular: true, synth: .25, rate: .95 });
  for (let t = 0; t < sec; t += -Math.log(1 - r()) / 2.2) { const one = pick(r, r() < .5 ? G : S); add(fg, resample(one, .8 + r() * .5), N(t), .5 + r() * .5, true); }
  for (let t = 0; t < sec; t += .7 + r() * 1.6) add(fg, rasp(.08 + r() * .2, r), N(t), .22 + r() * .2, true);
  for (let k = 0; k < sec * 140; k++) scrabble(bed, Math.floor(r() * n), .2 + r() * .8, r, { circular: true });
  const front = normRms(loopFilter(fg, x => hp(x, 380)));
  const back = normRms(loopFilter(bed, x => hp(lp(lp(x, 5500), 6500), 300)));
  const rb = normRms(rumble(sec, r, 120));
  const o = new Float32Array(n);
  for (let i = 0; i < n; i++) o[i] = front[i] + back[i] * .4 + rb[i] * .12;
  return o;
}
/** A chitter (v 0, 1): a stridulating click-train; a shriek (v 2, 3): the train speeds into a rasping buzz and rises. */
function chitter(v) {
  const r = rng(300 + v), shriek = v >= 2, sec = shriek ? .75 + r() * .35 : .32 + r() * .25, n = N(sec);
  const o = new Float32Array(n);
  const f0 = 2600 + r() * 900;
  for (let t = 0; t < sec;) {
    const u = t / sec, pulseHz = shriek ? 28 + 95 * u * u : 24 + r() * 10;
    const env = Math.min(1, u * (shriek ? 5 : 14)) * (shriek ? (u < .8 ? 1 : (1 - u) / .2) : Math.max(0, 1 - u * .7));
    const teeth = 3 + Math.floor(r() * 4);
    for (let k = 0; k < teeth; k++) add(o, chitinClick(r, f0 * (1 + (shriek ? u * .7 : 0)) * .85, f0 * (1 + (shriek ? u * .7 : 0)) * 1.25), N(t + k * .0016), env * (.6 + r() * .4));
    t += 1 / pulseHz;
  }
  const out = hp(o, 900);
  if (shriek) { const rs = rasp(sec * .8, r, 3400); add(out, rs, N(sec * .15), .35); }
  return fadeEdges(normPeak(out), 1, 30);
}
/** A carapace cracking: a cluster of dry taps, a lower crack for the shell and a short, dry knock. */
function crunch(v) {
  const r = rng(400 + v), n = N(.34), o = new Float32Array(n);
  const k = 4 + Math.floor(r() * 6);
  for (let i = 0; i < k; i++) add(o, resample(pick(r, G), .7 + r() * .45), N(r() * .028), 1 - i / k * .6);
  for (let i = 0; i < 2; i++) add(o, resample(pick(r, G), .3 + r() * .12), N(.002 + r() * .01), .8);
  for (let i = 0; i < N(.05); i++) { const t = i / R; o[i] += Math.sin(2 * Math.PI * (115 - 500 * t) * t) * Math.exp(-t / .012) * .35; }
  return fadeEdges(normPeak(hp(o, 70)), .3, 60);
}
const env3 = (t, a, h, d) => t < a ? t / a : t < a + h ? 1 : Math.max(0, 1 - (t - a - h) / d);
function sub(n, f0, f1, envFn) { const o = new Float32Array(n); let ph = 0; for (let i = 0; i < n; i++) { const t = i / R, u = i / n; ph += 2 * Math.PI * (f0 + (f1 - f0) * u) / R; o[i] = Math.sin(ph) * envFn(t); } return o; }
/** Bodies spilling and scrambling away: scrabbles thinning out over the length (no hard end). */
function cascade(seconds, perSec, r) {
  const n = N(seconds), o = new Float32Array(n);
  for (let k = 0; k < seconds * perSec; k++) { const u = r() ** 1.6; scrabble(o, Math.floor(u * n), (.2 + r() * .8) * (1 - u * .8), r); }
  return fadeEdges(normPeak(hp(lp(lp(o, 5000), 6000), 300)), 2, seconds * 400);
}
function bigCrunch(r, count, spreadSec) { const o = new Float32Array(N(spreadSec + .12)); for (let i = 0; i < count; i++) add(o, resample(pick(r, G), .22 + r() * .45), N(r() * spreadSec), .4 + r() * .6); return normPeak(hp(o, 45)); }
/** The Worm leaps: the whole mass heaves up grinding, a sub swell under it, bodies skittering off the rising flank. */
function wormLeap(v) {
  const r = rng(500 + v), sec = 2.6, n = N(sec);
  const raw = new Float32Array(n);
  for (let k = 0; k < sec * 900; k++) add(raw, resample(pick(r, r() < .7 ? G : S), .16 + r() * .22), Math.floor(r() * n), .3 + r() * .7);
  const grd = normPeak(hp(lp(raw, i => 400 + 2200 * Math.min(1, i / N(1.3))), 50));
  const sb = sub(n, 34 + v * 3, 52 + v * 4, t => env3(t, 1.2, .3, 1.0));
  const cas = cascade(sec, 160, r), tear = rasp(.45, r, 1900);
  const o = new Float32Array(n);
  for (let i = 0; i < n; i++) { const t = i / R; o[i] = grd[i] * env3(t, 1.15, .35, 1.1) + sb[i] * .55 + cas[i] * .4 * env3(t, 1.4, .2, 1.0); }
  add(o, tear, N(1.05), .5);
  return fadeEdges(normPeak(o), 5, 120);
}
/** The Worm strikes and dives: a crushing impact, a sub thump, and the grind sinking away under the ground. */
function wormDive(v) {
  const r = rng(600 + v), sec = 2.4, n = N(sec), o = new Float32Array(n);
  add(o, bigCrunch(r, 45, .07), N(.01), 1);
  add(o, sub(N(.9), 58 + v * 4, 26, t => Math.exp(-t / .22)), 0, .9);
  const raw = new Float32Array(n);
  for (let k = 0; k < sec * 700; k++) add(raw, resample(pick(r, r() < .7 ? G : S), .15 + r() * .22), Math.floor(r() * n), .3 + r() * .7);
  const grd = normPeak(hp(lp(raw, i => 2400 * Math.exp(-i / N(.6)) + 220), 45));
  const cas = cascade(.8, 220, r);
  for (let i = 0; i < n; i++) { const t = i / R; o[i] += grd[i] * .7 * env3(t, .06, .5, 1.7); }
  add(o, cas, N(.05), .35);
  return fadeEdges(normPeak(o), 1, 200);
}
/** The Worm erupts: the grind rising muffled under the ground, a burst of cracking earth and shell, bodies spilling. */
function wormErupt(v) {
  const r = rng(700 + v), sec = 2.8, n = N(sec), burst = .55, o = new Float32Array(n);
  const raw = new Float32Array(n);
  for (let k = 0; k < sec * 850; k++) add(raw, resample(pick(r, r() < .7 ? G : S), .15 + r() * .25), Math.floor(r() * n), .3 + r() * .7);
  const bi = N(burst);
  const grd = normPeak(hp(lp(raw, i => i < bi ? 260 + 400 * i / bi : 3200 * Math.exp(-(i - bi) / N(.9)) + 300), 45));
  for (let i = 0; i < n; i++) { const t = i / R; o[i] = grd[i] * (t < burst ? .25 + .5 * t / burst : .9 * env3(t - burst, .01, .3, 1.8)); }
  add(o, bigCrunch(r, 55, .09), N(burst), 1);
  add(o, sub(N(1.1), 62 + v * 4, 30, t => Math.exp(-t / .3)), N(burst - .01), .85);
  add(o, sub(N(burst), 26, 40, t => t / burst), 0, .35);
  add(o, cascade(1.8, 240, r), N(burst + .08), .4);
  return fadeEdges(normPeak(o), 30, 200);
}

// ------------------------------------------------------------------ main
const sourcesUsed = [];
for (const s of SOURCES) {
  const f = path.join(DL, s.dir, s.file);
  const sha = crypto.createHash('sha256').update(fs.readFileSync(f)).digest('hex');
  if (sha !== s.sha) throw new Error(`${f}: sha256 ${sha} != ${s.sha}`);
  const gs = grains(decode(f), 160);
  console.log(`${s.dir}: ${gs.length} dry grains`);
  G.push(...gs); sourcesUsed.push({ ...s, grains: gs.length });
}
if (G.length < 40) throw new Error('too few grains');
{ const r = rng(7); for (let i = 0; i < 64; i++) S.push(chitinClick(r)); }

// level targets (EBU R128 integrated for loops, peak for one-shots); the importer does not normalize these clips
const jobs = [
  ['blight_swarm_far', swarmFar, { lufs: -20, ceiling: -3, loop: true }],
  ['blight_swarm_near', swarmNear, { lufs: -24, ceiling: -3, loop: true }],
  ...[0, 1, 2, 3].map(v => ['blight_chitter_' + v, () => chitter(v), { ceiling: -3 }]),
  ...[0, 1, 2, 3].map(v => ['blight_crunch_' + v, () => crunch(v), { ceiling: -1.5 }]),
  ...[0, 1].flatMap(v => [['blight_worm_leap_' + v, () => wormLeap(v), { ceiling: -1 }], ['blight_worm_dive_' + v, () => wormDive(v), { ceiling: -1 }], ['blight_worm_erupt_' + v, () => wormErupt(v), { ceiling: -1 }]]),
];
function wav(file, d) {
  const b = Buffer.alloc(44 + d.length * 4);
  b.write('RIFF', 0); b.writeUInt32LE(36 + d.length * 4, 4); b.write('WAVEfmt ', 8); b.writeUInt32LE(16, 16); b.writeUInt16LE(3, 20); b.writeUInt16LE(1, 22);
  b.writeUInt32LE(R, 24); b.writeUInt32LE(R * 4, 28); b.writeUInt16LE(4, 32); b.writeUInt16LE(32, 34); b.write('data', 36); b.writeUInt32LE(d.length * 4, 40);
  for (let i = 0; i < d.length; i++) b.writeFloatLE(d[i], 44 + i * 4);
  fs.writeFileSync(file, b);
}
/** EBU R128 integrated loudness and true peak, from ffmpeg's ebur128 summary. */
function measure(file) {
  const t = spawnSync(FF, ['-hide_banner', '-nostats', '-i', file, '-af', 'ebur128=peak=true', '-f', 'null', '-'], { encoding: 'utf8' }).stderr.split('Summary:').pop();
  return { I: +(/I:\s+(-?[\d.]+) LUFS/.exec(t) || [])[1], P: +(/Peak:\s+(-?[\d.]+) dBFS/.exec(t) || [])[1] };
}

const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'blight-swarm-'));
fs.mkdirSync(OUT, { recursive: true });
const edits = [];
for (const [name, make, t] of jobs) {
  const t0 = Date.now();
  const d = make();
  const t1 = Date.now();
  const w = path.join(tmp, name + '.wav');
  wav(w, d);
  const m = measure(w);
  let gain = 0;
  if (t.lufs !== undefined) gain = t.lufs - m.I;
  gain = Math.min(gain, t.ceiling - m.P);
  const af = `volume=${gain.toFixed(2)}dB`;
  const o = path.join(OUT, name + '.ogg');
  execFileSync(FF, ['-y', '-loglevel', 'error', '-i', w, '-af', af, '-ac', '1', '-ar', String(R), '-c:a', 'libvorbis', '-q:a', t.loop ? '5' : '6', o]);
  const after = measure(o);
  console.log(`${name} (${t1 - t0} ms synth): ${(d.length / R).toFixed(2)} s, I ${after.I} LUFS, peak ${after.P} dBFS`);
  edits.push({ file: name + '.ogg', seconds: +(d.length / R).toFixed(3), loop: !!t.loop, processing: `tools/blight-swarm-audio.mjs ${name}, ${af}`, integratedLufs: after.I, truePeakDbfs: after.P });
}
fs.writeFileSync(path.join(OUT, 'blight-edits.json'), JSON.stringify({
  generator: 'tools/blight-swarm-audio.mjs', licence: 'CC0 1.0 sources; the edits are released CC0 with the project',
  sources: sourcesUsed.map(s => ({ title: s.title, author: s.author, url: s.url, licence: 'CC0 1.0', file: s.file, sha256: s.sha, dryGrainsUsed: s.grains })),
  outputs: edits,
}, null, 2) + '\n');
fs.rmSync(tmp, { recursive: true, force: true });
