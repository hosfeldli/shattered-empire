// A player whose game crashed (or who left) rejoins after the server restarted: the rejoin can reach a fresh
// instance before its start-up restore finishes, or find the match only in storage. Both must resume the match.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import WebSocket from 'ws';
import { CAPABILITIES, PROTOCOL_VERSION } from '../server/protocol.js';

function boot(port, dir) {
  const srv = spawn(process.execPath, ['server/index.js'], { env: { ...process.env, PORT: String(port), SNAPSHOT_DIR: dir, AUTOSAVE_SECONDS: '3', SNAPSHOT_BUCKET: '' }, stdio: ['ignore', 'pipe', 'inherit'] });
  return new Promise((resolve) => srv.stdout.on('data', (d) => { if (String(d).includes('listening')) resolve(srv); }));
}
function waitFor(ws, pred, ms = 60000) {
  return new Promise((resolve, reject) => {
    const to = setTimeout(() => { ws.off('message', on); reject(new Error('timeout')); }, ms);
    const on = (raw) => { let m; try { m = JSON.parse(raw); } catch { return; } if (m.t === 'error' || pred(m)) { clearTimeout(to); ws.off('message', on); resolve(m); } };
    ws.on('message', on);
  });
}
async function connect(port) {
  const ws = new WebSocket(`ws://127.0.0.1:${port}/ws`);
  await new Promise((r) => ws.on('open', r));
  ws.send(JSON.stringify({ t: 'hello', proto: PROTOCOL_VERSION, caps: CAPABILITIES }));
  await waitFor(ws, (m) => m.t === 'hello', 10000);
  return ws;
}
const stop = (srv) => new Promise((r) => { srv.on('exit', r); srv.kill('SIGTERM'); });

test('a rejoin right after a restart, and one for a match only in storage, both resume the match', { timeout: 240000 }, async () => {
  const port = 19000 + Math.floor(Math.random() * 900);
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'se-rejoin-'));
  let srv = await boot(port, dir), session;
  try {
    const ws = await connect(port);
    ws.send(JSON.stringify({ t: 'create', mode: 'ai', ais: 1, name: 'Tester', ruleset: 'action-v2' }));
    const joined = await waitFor(ws, (m) => m.t === 'joined');
    session = { match: joined.match, token: joined.token };
    assert.equal((await waitFor(ws, (m) => m.t === 'welcome')).t, 'welcome');
    await new Promise((r) => setTimeout(r, 4000));
    ws.terminate();   // like a crash: no clean close
  } finally { await stop(srv); }
  assert.ok(fs.existsSync(path.join(dir, session.match + '.json.gz')), 'saved on shutdown');

  // 1) the rejoin is sent the moment the new instance listens (the cold start it woke)
  srv = await boot(port, dir);
  try {
    const ws = await connect(port);
    ws.send(JSON.stringify({ t: 'rejoin', ...session }));
    const w = await waitFor(ws, (m) => m.t === 'welcome');
    assert.equal(w.t, 'welcome', 'rejoined: ' + (w.error || ''));
    ws.terminate();
  } finally { await stop(srv); }

  // 2) the save appears in storage only after the start-up restore ran (loaded on demand)
  const saved = path.join(dir, session.match + '.json.gz'), aside = saved + '.aside';
  fs.renameSync(saved, aside);
  srv = await boot(port, dir);
  try {
    await new Promise((r) => setTimeout(r, 1500));
    fs.renameSync(aside, saved);
    const ws = await connect(port);
    ws.send(JSON.stringify({ t: 'rejoin', ...session }));
    const w = await waitFor(ws, (m) => m.t === 'welcome');
    assert.equal(w.t, 'welcome', 'rejoined from storage: ' + (w.error || ''));
    ws.send(JSON.stringify({ t: 'rejoin', match: session.match, token: 'wrong' }));
    assert.equal((await waitFor(ws, () => false)).error, 'Invalid session');
    ws.terminate();
    // an unknown match still says so
    const ws2 = await connect(port);
    ws2.send(JSON.stringify({ t: 'rejoin', match: 'ffffff', token: 'x' }));
    assert.equal((await waitFor(ws2, () => false)).error, 'Match no longer exists');
    ws2.terminate();
  } finally { await stop(srv); }
});
