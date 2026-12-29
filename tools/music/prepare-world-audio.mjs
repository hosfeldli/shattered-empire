#!/usr/bin/env node
// Edit the selected freesound recordings into game sounds (fb/music, 2026-12-28).
//
//   node tools/freesound-fetch.mjs tools/freesound-plan.json <dl-dir>      (downloads candidates + metadata)
//   node tools/music/prepare-world-audio.mjs <dl-dir> [out-dir]
//
// Every pick below names its freesound id (the HQ preview in <dl-dir>/<group>/<id>-hq.mp3), the output, and the edit:
// a start/length excerpt (one-shots start on their transient), a 35 Hz high-pass, an optional pitch for a variant, mono
// for positional playback (beds keep stereo), a gain to the loudness target (EBU R128 integrated) and a -1 dBTP peak
// limit, a short fade-out (loops get a crossfaded seam instead), Ogg Vorbis q4. Writes world-edits.json beside the
// outputs with each source's title, author, licence and URL and the exact settings. Licences: CC0, CC BY and CC BY-NC
// (the game is non-commercial, for the owner and friends; NC files may be redistributed non-commercially with credit).
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { decode, encode, loudness, mono, fade } from './audio-lib.mjs';

const DL = process.argv[2];
const OUT = path.resolve(process.argv[3] || 'unity/Assets/ShatteredEmpires/Runtime/Resources/Audio/Recorded');
if (!DL) { console.error('usage: node tools/music/prepare-world-audio.mjs <dl-dir> [out-dir]'); process.exit(1); }

// group, id, output, target LUFS, options: start (s, or 'onset'), len (s), pitch (ratio), loop (crossfade s), stereo
const PICKS = [
  ['rocket_launch', 854476, 'rocket_01', -20, { start: 'onset', len: 3.6 }],
  ['rocket_launch', 151858, 'rocket_02', -20, { start: 'onset', len: 3.4 }],
  ['rocket_launch', 190469, 'rocket_03', -20, { start: 'onset', len: 2.6 }],
  ['rocket_launch', 428360, 'rocket_04', -21, { start: 'onset', len: 3.2 }],
  ['flare', 423109, 'flare_01', -24, { start: 'onset', len: 2.6, pre: -4 }],
  ['flare', 423109, 'flare_02', -24, { start: 'onset', len: 2.6, pre: -4, pitch: 0.88 }],
  ['explosion_far', 879283, 'far_boom_01', -21, { start: 'onset', len: 7 }],
  ['explosion_far', 372086, 'far_boom_02', -21, { start: 'onset', len: 4.3 }],
  ['explosion_far', 147584, 'far_boom_03', -21, { start: 'onset', len: 3.3 }],
  ['explosion_far', 131967, 'far_boom_04', -21, { start: 'onset', len: 6 }],
  ['explosion_far', 396795, 'far_boom_05', -21, { start: 'onset', len: 6 }],
  ['artillery', 854478, 'artillery_01', -20, { start: 'onset', len: 1.8 }],
  ['artillery', 95749, 'artillery_02', -20, { start: 'onset', len: 1.5 }],
  ['artillery', 339976, 'artillery_03', -20, { start: 'onset', len: 3.4 }],
  ['shell_whistle', 241840, 'whistle_01', -22, { start: 0, len: 1.7 }],
  ['shell_whistle', 241839, 'whistle_02', -22, { start: 0, len: 1.7 }],
  ['shell_whistle', 241838, 'whistle_03', -22, { start: 0, len: 2.1 }],
  ['shell_whistle', 241837, 'whistle_04', -22, { start: 0, len: 1.6, pre: -3 }],
  ['creature_screech', 361051, 'mire_screech_01', -20, { start: 'onset', len: 3.4 }],
  ['creature_screech', 807383, 'mire_screech_02', -20, { start: 'onset', len: 3.5, pre: -3 }],
  ['creature_screech', 427412, 'mire_screech_03', -20, { start: 'onset', len: 2.0 }],
  ['creature_growl', 531500, 'mire_growl_01', -21, { start: 'onset', len: 5 }],
  ['creature_growl', 699932, 'mire_growl_02', -21, { start: 'onset', len: 1.5 }],
  ['creature_growl', 345732, 'mire_growl_03', -21, { start: 'onset', len: 2.4 }],
  ['creature_squelch', 803951, 'mire_growl_04', -21, { start: 'onset', len: 3.8 }],
  ['creature_squelch', 758900, 'mire_hiss_01', -24, { start: 'onset', len: 1.6 }],
  ['creature_squelch', 803035, 'mire_hiss_02', -23, { start: 'onset', len: 3.0 }],
  ['hammer', 540139, 'cn_hammer_01', -24, { start: 'onset', len: 3.6, pre: -4 }],
  ['hammer', 337816, 'cn_hammer_02', -24, { start: 'onset', len: 3.6 }],
  ['hammer', 106481, 'cn_hammer_03', -24, { start: 'onset', len: 1.7 }],
  ['drill', 179212, 'cn_hammer_04', -27, { start: 'onset', len: 3.0 }],
  ['drill', 118726, 'cn_hammer_05', -27, { start: 'onset', len: 3.0 }],
  ['weld', 62925, 'cn_weld_01', -26, { start: 'onset', len: 4.2 }],
  ['weld', 146231, 'cn_weld_02', -26, { start: 'onset', len: 3.6, pre: -3 }],
  ['weld', 554407, 'cn_weld_03', -26, { start: 'onset', len: 4.0 }],
  ['cheer', 274510, 'cheer_01', -21, { start: 'onset', len: 2.1 }],
  ['cheer', 274510, 'cheer_02', -21, { start: 'onset', len: 2.1, pitch: 0.93 }],
  ['jet_flyby', 805169, 'jet_pass_01', -20, { start: 0, len: 7.6 }],
  ['jet_flyby', 640505, 'jet_pass_02', -20, { start: 1.5, len: 8.5 }],
  ['heli_loop', 187681, 'engine_rotor_02', -21.5, { start: 0, len: 6.3, loop: 0.6 }],
  ['tank_tracks', 329800, 'tracks_01', -28, { start: 1.0, len: 12, loop: 1.0 }],
  ['battle_distant', 385895, 'amb_battle', -22, { start: 0, len: 58, loop: 3, stereo: true }],
  ['birds', 851196, 'amb_birds', -32, { start: 20, len: 64, loop: 4, stereo: true }],
];

const edits = [];
for (const [group, id, name, lufs, o] of PICKS) {
  const dir = path.join(DL, group);
  const meta = JSON.parse(fs.readFileSync(path.join(dir, 'candidates.json'), 'utf8')).find((c) => c.id === id);
  const file = path.join(dir, `${id}-hq.mp3`);
  const sha = crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
  const { data: raw, rate } = decode(file, 44100, 2);
  let data = o.stereo ? raw : [mono(raw)];
  // start: the transient (first 10 ms window within 12 dB of the peak), less 15 ms
  let start = o.start === 'onset' ? onset(data[0], rate) : o.start;
  const s0 = Math.max(0, Math.round(start * rate)), loopX = o.loop ? Math.round(o.loop * rate) : 0;
  const len = Math.min(Math.round(o.len * rate) + loopX, data[0].length - s0);
  data = data.map((ch) => ch.slice(s0, s0 + len));
  if (o.loop) data = loopify(data, loopX);
  else fade(data, rate, 0.002, Math.min(0.6, data[0].length / rate * 0.2));
  const tmp = path.join(os.tmpdir(), `se_world_${process.pid}.wav`);
  const pre = `highpass=f=35${o.pitch ? `,asetrate=${Math.round(44100 * o.pitch)},aresample=44100` : ''}${o.pre ? `,volume=${o.pre}dB` : ''}`;
  encode(data, rate, tmp, { codec: 'wav', filters: pre });
  const m = loudness(tmp);
  const gain = lufs - m.I;
  const out = path.join(OUT, name + '.ogg');
  encode(decode(tmp, 44100, data.length).data, 44100, out, { filters: `volume=${gain.toFixed(2)}dB,alimiter=limit=0.89:attack=1:release=40:level=false`, quality: 4 });
  fs.rmSync(tmp, { force: true });
  const fin = loudness(out);
  console.log(`${name.padEnd(16)} ${String(id).padEnd(7)} ${meta.licence.kind.padEnd(8)} ${(data[0].length / rate).toFixed(2)} s  I ${fin.I}  TP ${fin.TP}  ${meta.title} — ${meta.author}`);
  edits.push({ output: name + '.ogg', source: { id, title: meta.title, author: decodeURIComponent(meta.author), url: meta.url, licence: meta.licence, sha256: sha, file: `${id}-hq.mp3 (freesound HQ preview)` },
    edit: { start: +start.toFixed(3), seconds: +(data[0].length / rate).toFixed(3), channels: data.length, pitch: o.pitch ?? 1, preGainDb: o.pre ?? 0,
      highpassHz: 35, loopCrossfade: o.loop ?? 0, targetLufs: lufs, gainDb: +gain.toFixed(2), limiterDbtp: -1, codec: 'vorbis q4' },
    result: { I: fin.I, TP: fin.TP } });
}
fs.writeFileSync(path.join(OUT, 'world-edits.json'), JSON.stringify(edits, null, 1));

function onset(x, rate) {
  let pk = 0; for (const v of x) pk = Math.max(pk, Math.abs(v));
  const w = Math.round(0.01 * rate);
  for (let i = 0; i + w < x.length; i += w) { let p = 0; for (let j = i; j < i + w; j++) p = Math.max(p, Math.abs(x[j])); if (p > pk / 4) return Math.max(0, i / rate - 0.015); }
  return 0;
}
/** Seamless loop: the tail's last X samples are equal-power crossfaded into the head, and the tail is dropped. */
function loopify(data, X) {
  return data.map((ch) => {
    const n = ch.length - X, o = ch.slice(0, n);
    for (let i = 0; i < X; i++) { const t = i / X; o[i] = ch[i] * Math.sin(t * Math.PI / 2) + ch[n + i] * Math.cos(t * Math.PI / 2); }
    return o;
  });
}
