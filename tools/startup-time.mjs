// Times a Windows player's startup from the process launch (IL2CPP step, 2026-12-23): it starts the player, watches its
// log for the "SE startup:" lines (GameBootstrap.LogStartup: the first frame, then the first frame with a world on
// screen) and reports the wall-clock seconds from the launch to each, then closes the player. Several runs give a
// median, so Mono and IL2CPP players can be compared on the same machine.
// Usage: node tools/startup-time.mjs --player=PATH\ShatteredEmpires.exe [--runs=3] [--server=ws://127.0.0.1:8141/ws]
//            [--timeout=180] [--out=DIR] [--extra="-quality high"]
// The player runs windowed at 1920x1080; --server points it at a local server (the world needs a welcome).
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const args = Object.fromEntries(process.argv.slice(2).map((a) => { const m = a.match(/^--([^=]+)=?(.*)$/); return m ? [m[1], m[2]] : [a, '']; }));
const player = args.player;
if (!player || !fs.existsSync(player)) { console.error('startup-time: --player=PATH to ShatteredEmpires.exe is required'); process.exit(2); }
const runs = Number(args.runs || 3), timeout = Number(args.timeout || 180) * 1000;
const outDir = args.out || fs.mkdtempSync(path.join(os.tmpdir(), 'se-startup-'));
fs.mkdirSync(outDir, { recursive: true });
const extra = (args.extra || '').split(' ').filter(Boolean);

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const median = (xs) => { const s = [...xs].sort((a, b) => a - b); return s.length ? s[Math.floor((s.length - 1) / 2)] : NaN; };

async function once(i) {
  const log = path.join(outDir, `startup-${i}.log`);
  if (fs.existsSync(log)) fs.rmSync(log);
  const pargs = ['-logFile', log, '-screen-fullscreen', '0', '-screen-width', '1920', '-screen-height', '1080', ...extra];
  if (args.server) pargs.push('-server', args.server);
  const t0 = performance.now();
  const child = spawn(player, pargs, { stdio: 'ignore', windowsHide: false });
  const r = { run: i, first: NaN, world: NaN, firstEngine: NaN, worldEngine: NaN, phase: '' };
  try {
    while (performance.now() - t0 < timeout) {
      await sleep(100);
      if (!fs.existsSync(log)) continue;
      const text = fs.readFileSync(log, 'utf8');
      const now = (performance.now() - t0) / 1000;
      const f = text.match(/SE startup: first frame at ([\d.]+) s/);
      if (f && Number.isNaN(r.first)) { r.first = now; r.firstEngine = Number(f[1]); }
      const w = text.match(/SE startup: world ready \((\w+)\) at ([\d.]+) s/);
      if (w) { r.world = now; r.worldEngine = Number(w[2]); r.phase = w[1]; break; }
    }
  } finally {
    child.kill();
    await sleep(1500);
  }
  return r;
}

const results = [];
for (let i = 1; i <= runs; i++) {
  const r = await once(i);
  results.push(r);
  console.log(`run ${i}: first frame ${r.first.toFixed(2)} s (engine ${r.firstEngine}), world ready ${r.world.toFixed(2)} s (engine ${r.worldEngine}, ${r.phase || 'not reached'})`);
}
console.log(`median: first frame ${median(results.map((r) => r.first)).toFixed(2)} s, world ready ${median(results.map((r) => r.world)).toFixed(2)} s (${runs} runs, logs in ${outDir})`);
