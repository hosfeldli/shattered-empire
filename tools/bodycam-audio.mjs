#!/usr/bin/env node
// Body cam sounds (trailer lane 2026-12-24, docs/feedback/2026-12-18/progress/trailer.md): what the helmet microphone
// hears of the man wearing it. Fully synthesized here (no recordings, so no licence beyond the repo's own), deterministic
// (fixed seeds reproduce the same files).
//
//   node tools/bodycam-audio.mjs [ffmpeg] [out-dir]
//
// Writes Ogg Vorbis (mono, 44.1 kHz) to unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded by default:
//   bc_breath_calm      7.2 s seamless loop: slow breathing through the nose and mouth, at rest or walking
//   bc_breath_hard      4.5 s seamless loop: hard breathing after a run or under fire, a little voiced
//   bc_step_soil_0..3   a boot on earth and grass, with the kit on the body rattling after it
//   bc_step_snow_0..3   a boot crunching into snow
//   bc_step_hard_0..3   a boot on gravel, rubble and concrete
//   bc_radio_0..3       a squad radio call: squelch open, garbled band-limited chatter, squelch tail (no words)
//   bc_static_0..1      a burst of radio static (the camera's signal opening and dropping)
//   bc_rifle_mech_0..2  the rifle's own action cycling right by the ear, and the spent case bouncing away
//   bc_cloth_0..1       webbing and sleeve rustle as the rifle comes up
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync } from 'node:child_process';

const R = 44100;
const FF = process.argv[2] || 'ffmpeg';
const OUT = path.resolve(process.argv[3] || 'unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded');

// ---- deterministic noise and small DSP helpers
function rng(seed) { let s = (Math.imul(seed + 1, 2654435761) ^ 0x9e3779b9) >>> 0 || 1; for (let k = 0; k < 12; k++) { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; } return () => { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; return s / 4294967296; }; }
const buf = (sec) => new Float32Array(Math.round(sec * R));
function biquad(x, type, f, q = .707) {
  const w = 2 * Math.PI * f / R, cs = Math.cos(w), al = Math.sin(w) / (2 * q);
  let b0, b1, b2, a0 = 1 + al, a1 = -2 * cs, a2 = 1 - al;
  if (type === 'lp') { b0 = (1 - cs) / 2; b1 = 1 - cs; b2 = b0; }
  else if (type === 'hp') { b0 = (1 + cs) / 2; b1 = -(1 + cs); b2 = b0; }
  else { b0 = al; b1 = 0; b2 = -al; }   // band-pass (constant peak gain)
  const y = new Float32Array(x.length); let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  for (let i = 0; i < x.length; i++) { const v = (b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0; x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = v; }
  return y;
}
const chain = (x, ...st) => st.reduce((a, [t, f, q]) => biquad(a, t, f, q), x);
function noise(n, r) { const y = new Float32Array(n); for (let i = 0; i < n; i++) y[i] = r() * 2 - 1; return y; }
function add(dst, src, at = 0, g = 1) { const o = Math.round(at * R); for (let i = 0; i < src.length && o + i < dst.length; i++) if (o + i >= 0) dst[o + i] += src[i] * g; return dst; }
function peak(x, db) { let m = 0; for (const v of x) m = Math.max(m, Math.abs(v)); const g = m > 0 ? Math.pow(10, db / 20) / m : 0; for (let i = 0; i < x.length; i++) x[i] *= g; return x; }
function fadeEdges(x, a = .004, b = .02) { const na = Math.round(a * R), nb = Math.round(b * R); for (let i = 0; i < na && i < x.length; i++) x[i] *= i / na; for (let i = 0; i < nb && i < x.length; i++) x[x.length - 1 - i] *= i / nb; return x; }
// a damped sine (metal ring, a case's tink)
function ring(sec, f, decay, r, jitter = 0) { const y = buf(sec); let ph = r() * 6.28; for (let i = 0; i < y.length; i++) { const t = i / R; ph += 2 * Math.PI * f * (1 + jitter * Math.sin(t * 40)) / R; y[i] = Math.sin(ph) * Math.exp(-t / decay); } return y; }
function env(x, fn) { for (let i = 0; i < x.length; i++) x[i] *= fn(i / R, i / x.length); return x; }

// ---- breathing: band-passed breath noise under a smooth envelope, inhale brighter, exhale fuller; loops by construction
function breath(seed, cycle, inhale, exhale, cycles, voiced, gain) {
  const r = rng(seed), out = buf(cycle * cycles);
  for (let c = 0; c < cycles; c++) {
    const t0 = c * cycle, jit = (r() - .5) * .06;
    for (const [len, at, f1, f2, g, vo] of [[inhale, t0 + .05 + jit, 1900, 3800, .55, voiced * .3], [exhale, t0 + .08 + inhale + .12 + jit, 900, 1700, 1, voiced]]) {
      const n = noise(Math.round(len * R), r);
      const a = biquad(n, 'bp', f1 * (1 + (r() - .5) * .1), 1.6), b = biquad(n, 'bp', f2 * (1 + (r() - .5) * .1), 2.2), lo = biquad(n, 'lp', 600);
      const s = new Float32Array(n.length);
      let ph = 0;
      for (let i = 0; i < n.length; i++) {
        const u = i / n.length, e = Math.pow(Math.sin(Math.PI * Math.pow(u, .7)), 1.6);
        ph += 2 * Math.PI * (105 + 10 * Math.sin(u * 3)) / R;
        const buzz = vo > 0 ? (Math.sin(ph) + .5 * Math.sin(2 * ph) + .25 * Math.sin(3 * ph)) * .05 * vo * e : 0;
        s[i] = (a[i] * .8 + b[i] * .45 + lo[i] * .5) * e * g + buzz;
      }
      add(out, biquad(s, 'hp', 140), at);
    }
  }
  return peak(out, gain);
}

// ---- footsteps
function grains(sec, rate, lo, hi, r, decay = .0025) {
  const y = buf(sec);
  for (let i = 0; i < y.length; i++) if (r() < rate / R) { const g = (r() * .7 + .3) * Math.exp(-(i / y.length) * 2.2); const n = Math.round(decay * R * (.5 + r())); for (let k = 0; k < n && i + k < y.length; k++) y[i + k] += (r() * 2 - 1) * g * Math.exp(-k / (n * .3)); }
  return chain(y, ['hp', lo], ['lp', hi]);
}
function thud(sec, f, decay, r) { const y = ring(sec, f, decay, r); const n = env(noise(y.length, r), (t) => Math.exp(-t / .012)); return add(y, chain(n, ['lp', 500]), 0, 1.2); }
function kit(r) {   // the webbing, magazines and canteen jolting just after the foot lands
  const y = buf(.35);
  add(y, env(chain(noise(Math.round(.2 * R), r), ['bp', 1400, .9]), (t) => Math.exp(-t / .05)), .02 + r() * .03, .35);
  for (let k = 0; k < 3; k++) add(y, ring(.08, 2400 + r() * 2600, .006 + r() * .01, r), .04 + r() * .1, .12 + r() * .1);
  return y;
}
function step(kind, seed) {
  const r = rng(seed), y = buf(.5);
  if (kind === 'soil') {
    add(y, thud(.2, 62 + r() * 18, .045, r), 0, 1);
    add(y, grains(.16, 900, 900, 5000, r), .005, .9);
    add(y, env(chain(noise(Math.round(.12 * R), r), ['bp', 700, .8]), (t) => Math.exp(-t / .03)), 0, .5);
  } else if (kind === 'snow') {
    add(y, thud(.2, 55 + r() * 15, .04, r), 0, .55);
    const c = grains(.22, 5200, 1200, 7000, r, .0012);
    env(c, (t) => t < .015 ? t / .015 : Math.exp(-(t - .015) / .07));
    add(y, c, .004, 1.6);
    add(y, env(chain(noise(Math.round(.16 * R), r), ['bp', 2600, 1.2]), (t) => Math.sin(Math.PI * Math.min(1, t / .16)) * .6), .01, .35);
  } else {
    add(y, thud(.15, 85 + r() * 25, .025, r), 0, .8);
    add(y, env(chain(noise(Math.round(.03 * R), r), ['hp', 1800]), (t) => Math.exp(-t / .006)), 0, .7);   // the heel's click
    add(y, grains(.2, 1600, 1500, 7500, r, .0018), .006, 1.1);
  }
  add(y, kit(r), 0, kind === 'snow' ? .6 : .75);
  return fadeEdges(peak(y, -5));
}

// ---- radio: squelch, a garbled voice-like chatter (glottal pulses through moving vowel formants), squelch tail
const VOWELS = [[730, 1090, 2440], [530, 1840, 2480], [270, 2290, 3010], [570, 840, 2410], [440, 1020, 2240], [660, 1720, 2410], [300, 870, 2240]];
function radio(seed) {
  const r = rng(seed), len = 1.3 + r() * .9, y = buf(len + .55);
  const sq = (at, l, g) => add(y, env(chain(noise(Math.round(l * R), r), ['bp', 1800, .6]), (t) => Math.exp(-t / (l * .5))), at, g);
  sq(0, .05, .9); sq(.03, .02, .5);
  // the voice
  const v = buf(len), syl = 4.2 + r() * 1.6;
  let ph = 0, f0 = 110 + r() * 40, vi = 0, vj = 1, nextSyl = 0, vt = 0;
  const src = new Float32Array(v.length);
  for (let i = 0; i < v.length; i++) {
    const t = i / R;
    if (t >= nextSyl) { vi = vj; vj = Math.floor(r() * VOWELS.length); nextSyl = t + (.8 + r() * .6) / syl; vt = t; }
    ph += (f0 * (1 + .12 * Math.sin(t * 2.1) + .05 * Math.sin(t * 13)) ) / R;
    const p = ph % 1; src[i] = (p < .08 ? 1 - p / .08 : 0) + (r() - .5) * .25;   // a pulse train with breath
  }
  // formants sweep between the syllables' vowels (block-wise filtering)
  const blk = 512;
  for (let b0 = 0; b0 < v.length; b0 += blk) {
    const t = b0 / R; let k = 0, acc = 0;
    // which syllable: recompute deterministic per block from a slow pattern
    const a = VOWELS[Math.floor((Math.sin(t * syl * 2.3 + seed) * .5 + .5) * VOWELS.length) % VOWELS.length];
    const seg = src.subarray(Math.max(0, b0 - 256), Math.min(v.length, b0 + blk));
    const f = [biquad(seg, 'bp', a[0], 5), biquad(seg, 'bp', a[1], 6), biquad(seg, 'bp', a[2], 7)];
    for (let i = 0; i < blk && b0 + i < v.length; i++) { const j = i + (b0 - Math.max(0, b0 - 256)); v[b0 + i] = f[0][j] + f[1][j] * .6 + f[2][j] * .3; }
    k = acc;
  }
  // syllable and phrase envelope (words, a pause or two)
  const pauses = [r() * .5 + .35, r() * .4 + .85];
  env(v, (t, u) => {
    const s = Math.pow(Math.max(0, Math.sin(Math.PI * ((t * syl) % 1))), .6);
    const pa = pauses.some((p) => Math.abs(u - p) < .04) ? .05 : 1;
    return (.35 + .65 * s) * pa * Math.min(1, t / .03, (len - t) / .05);
  });
  let vr = chain(v, ['hp', 420], ['hp', 420], ['lp', 2700], ['lp', 2700]);
  peak(vr, -4); for (let i = 0; i < vr.length; i++) vr[i] = Math.tanh(vr[i] * 2.6) * .7;   // the overdriven little speaker
  const hiss = chain(noise(vr.length, r), ['bp', 2200, .5]);
  for (let i = 0; i < vr.length; i++) vr[i] += hiss[i] * .06 * (1 + .5 * Math.sin(i / R * 37));
  add(y, vr, .07, 1);
  sq(len + .08, .16, .8); add(y, env(noise(Math.round(.006 * R), r), (t) => 1 - t / .006), len + .24, .5);
  return fadeEdges(peak(biquad(y, 'hp', 300), -6));
}
function staticBurst(seed, len) {
  const r = rng(seed), y = chain(noise(Math.round(len * R), r), ['bp', 2000, .4]);
  let gate = 1;
  env(y, (t, u) => { if (r() < .004) gate = r() < .3 ? .1 : 1; return gate * (.6 + .4 * Math.sin(t * 90 + r())) * Math.min(1, t / .01, (1 - u) * 6); });
  for (let i = 0; i < y.length; i++) if (r() < .002) y[i] += (r() - .5) * 3;   // crackles
  return fadeEdges(peak(y, -8));
}

// ---- the rifle's action by the ear and the spent case
function rifleMech(seed) {
  const r = rng(seed), y = buf(.9);
  add(y, env(chain(noise(Math.round(.02 * R), r), ['hp', 2500]), (t) => Math.exp(-t / .003)), 0, .8);   // bolt back
  add(y, ring(.08, 3100 + r() * 400, .008, r), 0, .6); add(y, ring(.08, 5200 + r() * 600, .005, r), .001, .35);
  add(y, env(chain(noise(Math.round(.02 * R), r), ['hp', 2000]), (t) => Math.exp(-t / .004)), .038 + r() * .01, 1);   // and home
  add(y, ring(.1, 2600 + r() * 300, .012, r), .04, .7);
  // the case: a bright tink and two smaller bounces, off to the right and away
  let at = .26 + r() * .08, g = .45;
  for (let k = 0; k < 3; k++) { add(y, ring(.12, 6200 + r() * 2600, .018 - k * .004, r, .002), at, g); add(y, ring(.1, 9400 + r() * 1500, .009, r), at + .001, g * .4); at += .07 + r() * .05; g *= .5; }
  return fadeEdges(peak(y, -6));
}
function cloth(seed) {
  const r = rng(seed), len = .45 + r() * .2, y = chain(noise(Math.round(len * R), r), ['lp', 3200], ['hp', 350]);
  let a = 0; env(y, (t, u) => { a += (r() - .5) * .3; a *= .995; return Math.sin(Math.PI * u) * (.6 + .4 * Math.abs(Math.sin(t * 23 + a))); });
  return fadeEdges(peak(y, -12));
}

// ---- write
function writeOgg(name, x) {
  const tmp = path.join(os.tmpdir(), 'se_bc_' + name + '.wav');
  const data = Buffer.alloc(44 + x.length * 2);
  data.write('RIFF', 0); data.writeUInt32LE(36 + x.length * 2, 4); data.write('WAVEfmt ', 8); data.writeUInt32LE(16, 16); data.writeUInt16LE(1, 20); data.writeUInt16LE(1, 22);
  data.writeUInt32LE(R, 24); data.writeUInt32LE(R * 2, 28); data.writeUInt16LE(2, 32); data.writeUInt16LE(16, 34); data.write('data', 36); data.writeUInt32LE(x.length * 2, 40);
  for (let i = 0; i < x.length; i++) data.writeInt16LE(Math.max(-32767, Math.min(32767, Math.round(x[i] * 32767))), 44 + i * 2);
  fs.writeFileSync(tmp, data);
  execFileSync(FF, ['-hide_banner', '-loglevel', 'error', '-y', '-i', tmp, '-c:a', 'libvorbis', '-q:a', '6', path.join(OUT, name + '.ogg')]);
  fs.unlinkSync(tmp);
  console.log(name, (x.length / R).toFixed(2) + ' s');
}

fs.mkdirSync(OUT, { recursive: true });
writeOgg('bc_breath_calm', breath(11, 3.6, 1.05, 1.5, 2, 0, -14));
writeOgg('bc_breath_hard', breath(12, 1.5, .5, .68, 3, 1, -10));
for (let k = 0; k < 4; k++) { writeOgg('bc_step_soil_' + k, step('soil', 100 + k)); writeOgg('bc_step_snow_' + k, step('snow', 200 + k)); writeOgg('bc_step_hard_' + k, step('hard', 300 + k)); }
for (let k = 0; k < 4; k++) writeOgg('bc_radio_' + k, radio(400 + k));
writeOgg('bc_static_0', staticBurst(500, .45)); writeOgg('bc_static_1', staticBurst(501, .9));
for (let k = 0; k < 3; k++) writeOgg('bc_rifle_mech_' + k, rifleMech(600 + k));
writeOgg('bc_cloth_0', cloth(700)); writeOgg('bc_cloth_1', cloth(701));
