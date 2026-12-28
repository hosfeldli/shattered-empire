// POST /api/telemetry (docs/TELEMETRY.md, schema v4): the HTTP side of the telemetry ingestion path, used by the
// desktop client's crash reporter, which runs at start-up before any WebSocket is open. It takes the same message as
// the WebSocket ({t:'telemetry', kind:'crash', install, build, version, platform, crash:{...}}) and hands it to
// Telemetry.crash(), which validates, deduplicates and rate-limits it. Only crash reports are accepted here.
//
// Answers: 202 {ok:true} accepted; 202 {ok:false, reason} for a report that will never be accepted (telemetry off
// on this server, a duplicate), so the client stops resending it; 429 rate-limited (try a later launch); 413 too
// large; 400 invalid. The body is read up to LIMITS.crashBytes and never buffered beyond it.
import { LIMITS } from './index.js';

const FINAL = new Set(['off', 'duplicate']);

/** Handle one POST /api/telemetry. `telemetry` is the process Telemetry (or its no-op). */
export function handleTelemetryPost(req, res, telemetry, { timeoutMs = 10_000 } = {}) {
  const reply = (status, body) => {
    if (res.headersSent) return;
    res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' });
    res.end(JSON.stringify(body));
  };
  if (req.method !== 'POST') return reply(405, { ok: false, reason: 'method' });
  const declared = +(req.headers['content-length'] || 0);
  if (declared > LIMITS.crashBytes) { reply(413, { ok: false, reason: 'size' }); req.resume(); return; }
  const chunks = []; let bytes = 0, done = false;
  const timer = setTimeout(() => { if (!done) { done = true; reply(408, { ok: false, reason: 'timeout' }); req.destroy(); } }, timeoutMs);
  timer.unref?.();
  req.on('data', (c) => {
    if (done) return;
    bytes += c.length;
    if (bytes > LIMITS.crashBytes) { done = true; clearTimeout(timer); reply(413, { ok: false, reason: 'size' }); req.destroy(); return; }
    chunks.push(c);
  });
  req.on('error', () => { done = true; clearTimeout(timer); });
  req.on('end', () => {
    if (done) return;
    done = true; clearTimeout(timer);
    let msg;
    try { msg = JSON.parse(Buffer.concat(chunks).toString('utf8')); } catch { return reply(400, { ok: false, reason: 'json' }); }
    if (!msg || typeof msg !== 'object' || msg.kind !== 'crash') return reply(400, { ok: false, reason: 'kind' });
    let r;
    try { r = telemetry.crash(msg, bytes); } catch { return reply(500, { ok: false, reason: 'error' }); }
    if (r === 1) return reply(202, { ok: true });
    if (FINAL.has(r)) return reply(202, { ok: false, reason: r });
    if (r === 'rate' || r === 'busy') return reply(429, { ok: false, reason: r });
    if (r === 'size') return reply(413, { ok: false, reason: r });
    return reply(400, { ok: false, reason: r });
  });
}
