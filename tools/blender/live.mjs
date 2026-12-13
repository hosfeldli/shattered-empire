// Drive a running Blender (with the BlenderMCP add-on, port 9876) from the command line.
//   node tools/blender/live.mjs info                       scene summary
//   node tools/blender/live.mjs exec <script.py>           run a Python file inside the live Blender
//   node tools/blender/live.mjs code "<python>"            run inline Python
//   node tools/blender/live.mjs shot <out.png> [maxSize]   viewport screenshot (default 1200 px)
//   node tools/blender/live.mjs raw <type> '<json params>' any add-on command
import net from 'node:net';
import fs from 'node:fs';
import path from 'node:path';

const HOST = process.env.BLENDER_MCP_HOST || '127.0.0.1';
const PORT = Number(process.env.BLENDER_MCP_PORT || 9876);

function send(type, params = {}, timeoutMs = Number(process.env.BLENDER_MCP_TIMEOUT || 180000)) {
  return new Promise((resolve, reject) => {
    const sock = net.createConnection({ host: HOST, port: PORT });
    let buf = '';
    const timer = setTimeout(() => { sock.destroy(); reject(new Error(`timeout after ${timeoutMs} ms`)); }, timeoutMs);
    sock.on('connect', () => sock.write(JSON.stringify({ type, params })));
    sock.on('data', (d) => {
      buf += d.toString('utf8');
      try { const msg = JSON.parse(buf); clearTimeout(timer); sock.end(); resolve(msg); } catch { /* wait for more */ }
    });
    sock.on('error', (e) => { clearTimeout(timer); reject(e); });
  });
}

const [cmd, a, b] = process.argv.slice(2);
let res;
try {
  if (cmd === 'info') res = await send('get_scene_info');
  else if (cmd === 'exec') res = await send('execute_code', { code: fs.readFileSync(a, 'utf8') });
  else if (cmd === 'code') res = await send('execute_code', { code: a });
  else if (cmd === 'shot') res = await send('get_viewport_screenshot', { filepath: path.resolve(a), max_size: Number(b || 1200), format: 'png' });
  else if (cmd === 'raw') res = await send(a, b ? JSON.parse(b) : {});
  else { console.error('usage: info | exec <file.py> | code "<python>" | shot <out.png> [maxSize] | raw <type> [json]'); process.exit(2); }
} catch (e) {
  console.error(`Blender not reachable on ${HOST}:${PORT} (${e.message}). Open Blender; the BlenderMCP add-on auto-starts its server.`);
  process.exit(6);
}
console.log(JSON.stringify(res, null, 2));
process.exit(res && res.status === 'error' ? 1 : 0);
