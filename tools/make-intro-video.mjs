#!/usr/bin/env node
// Re-encodes the trailer master into the boot intro the Unity client plays before the title screen.
//
//   node tools/make-intro-video.mjs [master.mp4] [--out path] [--ffmpeg path] [--fps 60|30] [--kbps 7000]
//
// Output: unity/Assets/StreamingAssets/Intro/intro.mp4 (git-ignored: the trailer music is
// licensed for builds shared among friends, not for the public repository). The player build
// copies StreamingAssets verbatim, so the file ships in ShatteredEmpires_Data/StreamingAssets/Intro/.
// Settings: H.264 High 4.2, yuv420p, 1080p, two-pass VBR, keyframe every 2 s, AAC-LC 48 kHz
// stereo 192 kbit/s, faststart. These play smoothly through Unity's VideoPlayer (Media Foundation)
// on Windows with audio in sync.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tmpdir } from 'node:os';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const opt = (name, def) => {
  const i = args.indexOf(`--${name}`);
  if (i < 0) return def;
  const v = args[i + 1];
  args.splice(i, 2);
  return v;
};
const ffmpeg = opt('ffmpeg', process.env.FFMPEG || (existsSync('D:/Tools/ffmpeg/ffmpeg.exe') ? 'D:/Tools/ffmpeg/ffmpeg.exe' : 'ffmpeg'));
const out = resolve(opt('out', join(root, 'unity/Assets/StreamingAssets/Intro/intro.mp4')));
const fps = Number(opt('fps', '60'));
const kbps = Number(opt('kbps', fps >= 60 ? '7000' : '5500'));
const master = resolve(args[0] || 'D:/Projects/se_scratch/trailer/final/ShatteredEmpires_trailer_0.14.mp4');

if (!existsSync(master)) {
  console.error(`master not found: ${master}`);
  process.exit(1);
}
mkdirSync(dirname(out), { recursive: true });
const passlog = join(tmpdir(), `se-intro-pass-${process.pid}`);
const common = [
  '-hide_banner', '-y', '-i', master,
  '-map', '0:v:0', '-map', '0:a:0?',
  '-vf', `scale=1920:1080:force_original_aspect_ratio=decrease:flags=lanczos,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,fps=${fps},format=yuv420p`,
  '-c:v', 'libx264', '-preset', 'slow', '-profile:v', 'high', '-level:v', '4.2', '-pix_fmt', 'yuv420p',
  '-b:v', `${kbps}k`, '-maxrate', `${Math.round(kbps * 1.6)}k`, '-bufsize', `${kbps * 2}k`,
  '-g', String(fps * 2), '-keyint_min', String(fps), '-sc_threshold', '0', '-bf', '2',
  '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709',
  '-passlogfile', passlog,
];
const run = (extra) => {
  const r = spawnSync(ffmpeg, [...common, ...extra], { stdio: 'inherit' });
  if (r.status !== 0) {
    console.error(`ffmpeg failed (${r.status})`);
    process.exit(r.status || 1);
  }
};
console.log(`intro: ${master} -> ${out} (${fps} fps, ${kbps} kbit/s)`);
run(['-pass', '1', '-an', '-f', 'mp4', process.platform === 'win32' ? 'NUL' : '/dev/null']);
run(['-pass', '2', '-c:a', 'aac', '-b:a', '192k', '-ar', '48000', '-ac', '2', '-movflags', '+faststart', out]);
for (const suffix of ['-0.log', '-0.log.mbtree']) rmSync(passlog + suffix, { force: true });
console.log(`intro: wrote ${(statSync(out).size / 1048576).toFixed(1)} MB`);
