// Crash reports (fb/crashreport 2026-12-28; schema v4, table client_crashes): the 'crash' kind on the telemetry path
// (WebSocket and POST /api/telemetry), validation, size caps, deduplication, per-install and per-instance rate limits,
// scrubbing, the BigQuery table definition and the local development sink.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const { createTelemetry, LIMITS, Telemetry } = await import('../server/telemetry/index.js');
const { TABLES, CLIENT_TABLES, SCHEMA_VERSION, tableResource, fieldsOf, VIEWS } = await import('../server/telemetry/schema.js');
const { handleTelemetryPost } = await import('../server/telemetry/http.js');

const ENV = { TELEMETRY_DATASET: 'se_telemetry', TELEMETRY_PROJECT: 'p', TELEMETRY_ACCESS_TOKEN: 't', APP_VERSION: 'abc123', TELEMETRY_ENV: 'dev' };
const quiet = { info() {}, warn() {}, error() {} };
const okFetch = () => { const calls = []; const fn = async (url, init) => { calls.push({ url, body: JSON.parse(init.body) }); return { ok: true, status: 200, json: async () => ({}) }; }; fn.calls = calls; return fn; };
const install = 'a0f942cf'.padEnd(32, '0');
const hex = (n) => n.toString(16).padStart(32, '0');

function report(id = 1, extra = {}) {
  return {
    t: 'telemetry', kind: 'crash', install, build: '9eb12bf', version: '0.18.0', platform: 'Windows',
    crash: {
      report_id: hex(id), kind: 'native_crash', crash_time: new Date(Date.now() - 60_000).toISOString(), session_start: new Date(Date.now() - 600_000).toISOString(),
      session_s: 540.5, in_match: true, match_id: 'a1b2c3', match_mode: 'pvp', exception_code: '0xc0000005', exception_type: 'Access Violation',
      fault_module: 'nvwgf2umx.dll', fault_offset: '0033:2d5e1a2b', stack_hash: 'ffeeddccbbaa0099', top_frame: 'nvwgf2umx!?',
      frames: ['nvwgf2umx!?', 'UnityPlayer!GfxDeviceD3D11::Present', 'UnityPlayer!PlayerLoop'],
      quality: 'Ultra', graphics_api: 'Direct3D11', gpu_model: 'NVIDIA GeForce RTX 5070 Ti', gpu_vram_mb: 16000, ram_mb: 32000, cpu_model: 'AMD Ryzen 7 9800X3D',
      samples: [{ t_s: 530, fps: 61.2, working_set_mb: 5123.4, in_match: true }], recent_errors: [{ t_s: 520, type: 'error', message: 'oops', top_frame: '' }],
      oom: false, log_source: 'crash_folder', log_tail: 'line 1\nC:\\Users\\alice\\AppData\\LocalLow\\x\nmail bob@example.com from 10.1.2.3',
      details: JSON.stringify({ format: 1 }), install_id: 'ffff', server_version: 'spoofed', bogus: 1,
      ...extra,
    },
  };
}

test('schema v4: client_crashes is defined like the other tables but is not an ordinary client table', () => {
  assert.ok(SCHEMA_VERSION >= 4);
  assert.ok(TABLES.client_crashes);
  assert.equal(TABLES.client_crashes.source, 'crash');
  assert.ok(!CLIENT_TABLES.includes('client_crashes'), 'ordinary client rows cannot write crash rows');
  const r = tableResource('p', 'client_crashes');
  assert.equal(r.timePartitioning.field, 'event_time');
  assert.deepEqual(r.clustering.fields, ['client_version', 'match_id']);
  const names = fieldsOf('client_crashes').map((f) => f.name);
  for (const n of ['report_id', 'kind', 'crash_time', 'session_s', 'in_match', 'match_id', 'match_mode', 'fault_module', 'stack_hash', 'frames', 'log_tail', 'gpu_model', 'quality', 'samples', 'recent_errors', 'oom'])
    assert.ok(names.includes(n), n);
  assert.equal(TABLES.client_crashes.fields.find((f) => f.name === 'frames').mode, 'REPEATED');
  assert.ok(VIEWS.v_client_crashes_by_stack.includes('client_crashes'));
  assert.ok(TABLES.server_instance_minute.fields.some((f) => f.name === 'client_crashes'));
});

test('a crash report is shaped, scrubbed, keyed by its report id and flushed straight away', async () => {
  const fetch = okFetch();
  const t = new Telemetry({ env: ENV, log: quiet, fetchImpl: fetch });
  assert.equal(t.crash(report(1), 2000), 1);
  assert.equal(t.minute.crashes, 1);
  await t.flushing;
  assert.equal(fetch.calls.length, 1);
  assert.match(fetch.calls[0].url, /tables\/client_crashes\/insertAll$/);
  const sent = fetch.calls[0].body.rows[0];
  assert.equal(sent.insertId, `crash-${hex(1)}`);
  const row = sent.json;
  assert.equal(row.schema_version, SCHEMA_VERSION);
  assert.equal(row.install_id, install, 'the common columns come from the message, never from the report');
  assert.equal(row.server_version, 'abc123');
  assert.equal(row.client_version, '0.18.0');
  assert.equal(row.client_build, '9eb12bf');
  assert.equal(row.match_id, 'a1b2c3');
  assert.equal(row.bogus, undefined);
  assert.deepEqual(row.frames, ['nvwgf2umx!?', 'UnityPlayer!GfxDeviceD3D11::Present', 'UnityPlayer!PlayerLoop']);
  assert.equal(row.samples[0].working_set_mb, 5123.4);
  assert.equal(row.session_s, 540.5);
  assert.equal(row.event_time, row.crash_time, 'partitioned on the crash time');
  assert.ok(!row.log_tail.includes('alice') && row.log_tail.includes('C:\\Users\\<user>'), row.log_tail);
  assert.ok(!row.log_tail.includes('bob@example.com') && row.log_tail.includes('<email>'));
  assert.ok(!row.log_tail.includes('10.1.2.3') && row.log_tail.includes('<ip>'));
});

test('crash reports are validated: install, report id, kind, size; a bad match id is dropped, not the report', () => {
  const t = new Telemetry({ env: ENV, log: quiet, fetchImpl: okFetch() });
  t.flushing = Promise.resolve();   // hold flushes
  assert.equal(t.crash(null), 'invalid');
  assert.equal(t.crash({ ...report(2), install: 'nope' }), 'install');
  assert.equal(t.crash({ ...report(2), crash: 'x' }), 'invalid');
  assert.equal(t.crash(report(2, { report_id: '../../etc' })), 'report_id');
  assert.equal(t.crash(report(2, { kind: 'whatever' })), 'kind');
  assert.equal(t.crash(report(2), LIMITS.crashBytes + 1), 'size');
  assert.equal(t.minute.crashRefused, 6);
  assert.equal(t.crash(report(3, { match_id: 'x; DROP TABLE', crash_time: '1999-01-01T00:00:00Z', log_tail: 'y'.repeat(LIMITS.logTailChars + 500) })), 1);
  const row = t.buffer.at(-1).json;
  assert.equal(row.match_id, undefined);
  assert.ok(Date.parse(row.event_time) > Date.now() - 60_000, 'a crash time outside the last 30 days falls back to now');
  assert.equal(row.log_tail.length, LIMITS.logTailChars, 'log_tail is capped');
});

test('repeats are dropped, installs are rate-limited, the instance has a per-minute ceiling', () => {
  let now = 1_000_000_000;
  const t = new Telemetry({ env: ENV, log: quiet, fetchImpl: okFetch(), now: () => now });
  t.flushing = Promise.resolve();
  assert.equal(t.crash(report(10)), 1);
  assert.equal(t.crash(report(10)), 'duplicate', 'the same report id twice');
  assert.equal(t.crash(report(11)), 1);
  assert.equal(t.crash(report(12)), 1);
  assert.equal(t.crash(report(13)), 'rate', `a bucket of ${LIMITS.crashBurst} per install`);
  now += LIMITS.crashRefillMs;
  assert.equal(t.crash(report(13)), 1, 'refilled after the refill period');
  // other installs are not affected, until the instance ceiling
  let accepted = 0, busy = 0;
  for (let i = 0; i < LIMITS.crashesPerMinute + 5; i++) {
    const r = t.crash({ ...report(100 + i), install: hex(5000 + i) });
    if (r === 1) accepted++; else if (r === 'busy') busy++;
  }
  assert.equal(t.minute.crashes, LIMITS.crashesPerMinute);
  assert.ok(busy >= 5);
  t.sampleInstance();
  const inst = t.buffer.at(-1).json;
  assert.equal(inst.client_crashes, LIMITS.crashesPerMinute);
  assert.ok(inst.client_crashes_refused >= 7);
  assert.equal(t.minute.crashes, 0, 'a new minute');
});

test('the WebSocket telemetry message takes kind crash; ordinary rows cannot name client_crashes', () => {
  const t = new Telemetry({ env: ENV, log: quiet, fetchImpl: okFetch() });
  t.flushing = Promise.resolve();
  const ws = { ctx: { match: null, slot: null } };
  assert.equal(t.client(ws, report(20), 3000), 1);
  assert.equal(t.buffer.at(-1).table, 'client_crashes');
  const n = t.client({ ctx: {} }, { install, rows: [{ table: 'client_crashes', report_id: hex(21), kind: 'native_crash' }] });
  assert.equal(n, 0);
  assert.equal(t.buffer.filter((r) => r.table === 'client_crashes').length, 1);
  // off: the no-op telemetry refuses with 'off'
  assert.equal(createTelemetry({ env: {} }).crash(report(22)), 'off');
});

async function withServer(telemetry, fn) {
  const server = http.createServer((req, res) => {
    const url = new URL(req.url, 'http://x');
    if (url.pathname === '/api/telemetry') return handleTelemetryPost(req, res, telemetry);
    res.writeHead(404); res.end();
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  const base = `http://127.0.0.1:${server.address().port}`;
  try { await fn(base); } finally { await new Promise((r) => server.close(r)); }
}
const post = (base, body, headers = {}) => fetch(`${base}/api/telemetry`, { method: 'POST', headers: { 'content-type': 'application/json', ...headers }, body })
  .then(async (r) => ({ status: r.status, body: await r.json() }));

test('POST /api/telemetry: 202 accepted, 202 final refusals, 429 rate, 413 size, 400 invalid, 405 method', async () => {
  const t = new Telemetry({ env: ENV, log: quiet, fetchImpl: okFetch() });
  t.flushing = Promise.resolve();
  await withServer(t, async (base) => {
    assert.deepEqual(await post(base, JSON.stringify(report(30))), { status: 202, body: { ok: true } });
    assert.deepEqual(await post(base, JSON.stringify(report(30))), { status: 202, body: { ok: false, reason: 'duplicate' } });
    assert.equal((await post(base, JSON.stringify(report(31)))).status, 202);
    assert.equal((await post(base, JSON.stringify(report(32)))).status, 202);
    assert.deepEqual(await post(base, JSON.stringify(report(33))), { status: 429, body: { ok: false, reason: 'rate' } });
    assert.equal((await post(base, 'x'.repeat(LIMITS.crashBytes + 10))).status, 413);
    assert.deepEqual(await post(base, '{not json'), { status: 400, body: { ok: false, reason: 'json' } });
    assert.deepEqual(await post(base, JSON.stringify({ ...report(34), kind: 'minute' })), { status: 400, body: { ok: false, reason: 'kind' } });
    assert.equal((await fetch(`${base}/api/telemetry`)).status, 405);
  });
  assert.equal(t.buffer.filter((r) => r.table === 'client_crashes').length, 3);
  // telemetry off on the server: accepted as final, so the client stops resending
  await withServer(createTelemetry({ env: {} }), async (base) => {
    assert.deepEqual(await post(base, JSON.stringify(report(35))), { status: 202, body: { ok: false, reason: 'off' } });
  });
});

test('local development sink: TELEMETRY_LOCAL_FILE appends rows as JSON lines, never calls BigQuery', async () => {
  const file = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'se-crash-')), 'rows.jsonl');
  let called = 0;
  const t = createTelemetry({ env: { TELEMETRY_LOCAL_FILE: file, APP_VERSION: 'dev' }, log: quiet, fetchImpl: async () => { called++; throw new Error('no network'); } });
  assert.equal(t.enabled, true);
  assert.equal(t.crash(report(40)), 1);
  await t.flushing;
  const lines = fs.readFileSync(file, 'utf8').trim().split('\n').map((l) => JSON.parse(l));
  assert.equal(lines.length, 1);
  assert.equal(lines[0].table, 'client_crashes');
  assert.equal(lines[0].json.report_id, hex(40));
  assert.ok(lines[0].json.ingest_time);
  assert.equal(called, 0);
  // a dataset wins over the local file (production never writes locally)
  assert.equal(new Telemetry({ env: { ...ENV, TELEMETRY_LOCAL_FILE: file }, log: quiet }).localFile, null);
});
