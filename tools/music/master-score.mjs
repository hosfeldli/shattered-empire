#!/usr/bin/env node
// Rank, loop and master the ACE-Step score candidates (fb/music, 2026-12-28).
//
//   node tools/music/master-score.mjs <candidates-dir> [dest-dir] [--plan tools/music/score-plan.json]
//
// For every plan track: measures each candidate (EBU R128 loudness and range, true peak, clipped samples, band balance,
// the longest near-silence), builds a bar-aligned seamless loop for looping layers (the seam is picked where the music
// on both sides matches best, then crossfaded over one bar) and scores the result; the best `keep` candidates are gain
// matched to the track's loudness target, peak limited to -1 dBTP and encoded as Ogg Vorbis (q4) into dest-dir as
// sc_<key>.ogg (sc_<key>_b.ogg for a second keeper). Stingers are trimmed and faded, not looped. Writes
// score-report.json beside them with every candidate's numbers and the reason it was kept or dropped.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { decode, encode, loudness, stats, mono, spectralSanity, makeLoop, seamJump, fade, trimSilence } from './audio-lib.mjs';

const args = process.argv.slice(2);
const src = args[0];
const dest = path.resolve(args[1] && !args[1].startsWith('--') ? args[1] : 'unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Score');
const planPath = args.includes('--plan') ? args[args.indexOf('--plan') + 1] : 'tools/music/score-plan.json';
const onlyArg = args.includes('--only') ? args[args.indexOf('--only') + 1].split(',') : null;
if (!src) { console.error('usage: node tools/music/master-score.mjs <candidates-dir> [dest-dir]'); process.exit(1); }
const plan = JSON.parse(fs.readFileSync(planPath, 'utf8'));
fs.mkdirSync(dest, { recursive: true });
const reportPath = path.join(dest, 'score-report.json');
const report = fs.existsSync(reportPath) ? JSON.parse(fs.readFileSync(reportPath, 'utf8')) : { generator: {}, tracks: {} };

const STINGER = (k) => k === 'victory' || k === 'defeat' || k.startsWith('sting_');
function target(k) {
  if (k.startsWith('calm_') || k === 'mire_calm') return -19;
  if (k === 'tension' || k === 'mire_tension') return -17.5;
  if (k === 'battle_low') return -16.5;
  if (k === 'battle_med') return -15.5;
  if (k === 'battle_high' || k === 'mire_battle') return -14.5;
  if (k === 'menu_theme') return -16;
  if (k === 'recap') return -16.5;
  return -15;   // stingers
}
const tmp = (ext) => path.join(os.tmpdir(), `se_master_${process.pid}_${Math.random().toString(36).slice(2)}.${ext}`);

for (const track of plan.tracks) {
  const key = track.key;
  if (onlyArg && !onlyArg.includes(key)) continue;
  const files = fs.readdirSync(src).filter((f) => f.startsWith(key + '__') && f.endsWith('.flac'));
  if (!files.length) { console.log(`${key}: no candidates`); continue; }
  const keep = track.keep ?? (key === 'battle_med' || key === 'calm_plains' || key === 'menu_theme' ? 2 : 1);
  const rows = [];
  for (const f of files) {
    const file = path.join(src, f);
    const meta = fs.existsSync(file.replace(/\.flac$/, '.json')) ? JSON.parse(fs.readFileSync(file.replace(/\.flac$/, '.json'), 'utf8')) : {};
    const { data, rate } = decode(file, 44100, 2);
    const st = stats(data), sp = spectralSanity(mono(data), rate), ld = loudness(file);
    let out = data, loop = null, penalty = 0;
    const why = [];
    if (st.clip > 0) { penalty += Math.min(3, st.clip / 500); why.push(`${st.clip} clipped samples`); }
    if (sp.low < 0.04) { penalty += 1; why.push('thin low end'); }
    if (sp.high > 0.40) { penalty += 1; why.push('harsh top'); }
    if (!STINGER(key)) {
      try {
        loop = makeLoop(data, rate, { bpm: track.bpm || 90, minLoop: Math.min(60, track.seconds * 0.55) });
        out = loop.data;
        penalty += loop.seamDistance * 3;
        // silence inside the loop (an intro or a fade-out outside it is cut away and does not count)
        const inLoop = spectralSanity(mono(out), rate).longestSilence;
        if (inLoop > 1.5) { penalty += 2; why.push(`${inLoop.toFixed(1)} s silence in the loop`); }
        const jump = seamJump(out, rate);
        loop.seamDb = jump.db; loop.seamDb1s = +jump.db1s.toFixed(1); loop.sampleJump = jump.sampleJump;
        if (jump.db > 3) { penalty += 0.5; why.push(`seam level jump ${jump.db.toFixed(1)} dB (100 ms)`); }
        if (jump.db1s > 4) { penalty += (jump.db1s - 4) * 0.3; why.push(`seam level jump ${jump.db1s.toFixed(1)} dB (1 s)`); }
      } catch (e) { penalty += 10; why.push(e.message); }
      if (key.startsWith('battle') && ld.LRA > 12) { penalty += 0.5; why.push('battle layer too dynamic'); }
      if ((key.startsWith('calm') || key.endsWith('_calm')) && ld.LRA > 15) { penalty += 0.5; why.push('calm layer too dynamic'); }
    } else {
      out = trimSilence(data, rate, 0.004, 0.01);
      if (out[0].length / rate < 3) { penalty += 2; why.push('stinger too short'); }
    }
    rows.push({ file: f, seed: meta.seed, took_s: meta.took_s, I: ld.I, LRA: ld.LRA, TP: ld.TP, clip: st.clip,
      bands: { low: +sp.low.toFixed(3), mid: +sp.mid.toFixed(3), high: +sp.high.toFixed(3) }, longestSilence: sp.longestSilence,
      loop: loop && { start: +loop.S.toFixed(3), end: +loop.E.toFixed(3), seconds: +(loop.E - loop.S).toFixed(2), crossfade: +loop.crossfade.toFixed(2),
        seamDistance: +loop.seamDistance.toFixed(3), seamDb: +loop.seamDb?.toFixed(2), sampleJump: +loop.sampleJump?.toFixed(4) },
      penalty: +penalty.toFixed(3), notes: why, _out: out, _rate: rate });
  }
  rows.sort((a, b) => a.penalty - b.penalty);
  const kept = rows.slice(0, keep).filter((r) => r.penalty < 8);
  kept.forEach((r, i) => {
    const name = `sc_${key}${i ? '_' + String.fromCharCode(97 + i) : ''}`;
    const data = r._out;
    if (STINGER(key)) fade(data, r._rate, 0.005, Math.min(2.5, data[0].length / r._rate * 0.25));
    // gain to the target from a measurement of the edited audio, then a -1 dBTP limiter
    const wav = tmp('wav');
    encode(data, r._rate, wav, { codec: 'wav' });
    const pre = loudness(wav);
    fs.rmSync(wav, { force: true });
    const g = target(key) - pre.I;
    const outFile = path.join(dest, name + '.ogg');
    encode(data, r._rate, outFile, { filters: `volume=${g.toFixed(2)}dB,alimiter=limit=0.89:attack=4:release=60:level=false`, quality: 4 });
    const post = loudness(outFile);
    r.kept = name; r.final = { I: post.I, LRA: post.LRA, TP: post.TP, bytes: fs.statSync(outFile).size, gainDb: +g.toFixed(2) };
    console.log(`${key}: kept ${r.file} as ${name}  I ${post.I} LUFS  TP ${post.TP}  LRA ${post.LRA}  ${(r.final.bytes / 1e6).toFixed(2)} MB  penalty ${r.penalty}`);
  });
  for (const r of rows) { delete r._out; delete r._rate; }
  report.tracks[key] = { caption: track.caption, bpm: track.bpm, key_scale: track.key_scale, target_lufs: target(key), candidates: rows };
}
report.generator = { model: 'ACE-Step 1.5 (acestep-v15-sft DiT, MIT licence), DiT-only (no planning LM)', tool: 'tools/music/acestep_generate.py' };
fs.writeFileSync(reportPath, JSON.stringify(report, null, 1));
