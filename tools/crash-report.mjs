#!/usr/bin/env node
// Recent client crash reports (BigQuery se_telemetry.client_crashes, schema v4; docs/TELEMETRY.md), grouped by faulting
// module and stack hash, newest groups first.
//
//   node tools/crash-report.mjs [--days 7] [--version 0.19.0] [--install a0f942cf] [--env prod] [--limit 20] [--show ID]
//   node tools/crash-report.mjs --file server-telemetry.jsonl     (a local server's TELEMETRY_LOCAL_FILE, no BigQuery)
//
// --show REPORT_ID prints one report in full (frames, samples, recent errors, the log tail).
// Token: TELEMETRY_ACCESS_TOKEN, else `gcloud auth print-access-token`; project: --project, TELEMETRY_PROJECT or gcloud's.
// Read-only: one jobs.query per run.
import fs from 'node:fs';
import { execSync } from 'node:child_process';
import { DATASET } from '../server/telemetry/schema.js';
import { rest } from '../server/telemetry/bigquery.js';

const args = process.argv.slice(2);
const arg = (k, d) => { const i = args.indexOf(k); return i >= 0 ? args[i + 1] : d; };
const DAYS = Math.max(1, +arg('--days', 7) || 7), LIMIT = Math.max(1, +arg('--limit', 20) || 20);
const VERSION = arg('--version'), INSTALL = arg('--install'), ENV = arg('--env', 'prod'), SHOW = arg('--show'), FILE = arg('--file');

async function fromBigQuery() {
  const gcloud = process.platform === 'win32' ? 'gcloud.cmd' : 'gcloud';
  const run = (a) => execSync([gcloud, ...a].join(' '), { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
  const project = arg('--project', process.env.TELEMETRY_PROJECT || run(['config', 'get-value', 'project']));
  const token = process.env.TELEMETRY_ACCESS_TOKEN || run(['auth', 'print-access-token']);
  const params = [{ name: 'days', parameterType: { type: 'INT64' }, parameterValue: { value: String(DAYS) } }];
  const where = ['event_time >= TIMESTAMP_SUB(CURRENT_TIMESTAMP(), INTERVAL @days DAY)'];
  const p = (name, value) => { params.push({ name, parameterType: { type: 'STRING' }, parameterValue: { value } }); };
  if (ENV !== 'any') { where.push('env = @env'); p('env', ENV); }
  if (VERSION) { where.push('client_version = @version'); p('version', VERSION); }
  if (INSTALL) { where.push('STARTS_WITH(install_id, @install)'); p('install', INSTALL); }
  if (SHOW) { where.push('report_id = @show'); p('show', SHOW); }
  const cols = SHOW ? '*' : `report_id, kind, crash_time, session_s, in_match, match_mode, match_id, client_version, client_build, install_id, exception_code,
    exception_type, fault_module, stack_hash, top_frame, frames, oom, oom_signs, gpu_model, gpu_driver, graphics_api, quality, last_working_set_mb, memory_in_use_pct`;
  const query = `SELECT ${cols} FROM \`${project}.${DATASET}.client_crashes\` WHERE ${where.join(' AND ')} ORDER BY crash_time DESC LIMIT 2000`;
  const r = await rest('POST', `/projects/${project}/queries`, token, { query, useLegacySql: false, parameterMode: 'NAMED', queryParameters: params, timeoutMs: 30000 });
  if (r.status >= 400) throw new Error(`query: ${r.status} ${r.body?.error?.message || ''}`);
  return rowsOf(r.body);
}

// BigQuery's {schema, rows:[{f:[{v}]}]} into plain objects
function rowsOf(body) {
  const conv = (fields, f) => Object.fromEntries(fields.map((fd, i) => [fd.name, val(fd, f[i]?.v)]));
  const val = (fd, v) => {
    if (v == null) return null;
    if (fd.mode === 'REPEATED') return v.map((x) => val({ ...fd, mode: 'NULLABLE' }, x.v));
    if (fd.type === 'RECORD') return conv(fd.fields, v.f);
    if (fd.type === 'INT64' || fd.type === 'FLOAT64') return +v;
    if (fd.type === 'BOOL' || fd.type === 'BOOLEAN') return v === 'true';
    if (fd.type === 'TIMESTAMP') return new Date(+v * 1000).toISOString();
    return v;
  };
  return (body.rows || []).map((r) => conv(body.schema.fields, r.f));
}

function fromFile(file) {
  const since = Date.now() - DAYS * 86400_000;
  return fs.readFileSync(file, 'utf8').split('\n').filter(Boolean).map((l) => { try { return JSON.parse(l); } catch { return null; } })
    .filter((x) => x?.table === 'client_crashes').map((x) => x.json)
    .filter((r) => Date.parse(r.event_time) >= since && (!VERSION || r.client_version === VERSION) && (!INSTALL || String(r.install_id).startsWith(INSTALL)) && (!SHOW || r.report_id === SHOW))
    .sort((a, b) => String(b.crash_time).localeCompare(String(a.crash_time)));
}

const rows = FILE ? fromFile(FILE) : await fromBigQuery();
if (SHOW) {
  if (!rows.length) { console.log(`no report ${SHOW}`); process.exit(1); }
  const { log_tail: tail, ...rest } = rows[0];
  console.log(JSON.stringify(rest, null, 2));
  if (tail) console.log(`\n---- log tail (${rest.log_source}) ----\n${tail}`);
  process.exit(0);
}
if (!rows.length) { console.log(`no crash reports in the last ${DAYS} days${VERSION ? ` for ${VERSION}` : ''}`); process.exit(0); }

const groups = new Map();
for (const r of rows) {
  const key = `${r.fault_module || (r.kind === 'unclean_exit' ? '(unclean exit)' : '(unknown module)')}  ${r.stack_hash || '-'}`;
  const g = groups.get(key) || groups.set(key, { key, rows: [] }).get(key);
  g.rows.push(r);
}
const list = [...groups.values()].sort((a, b) => b.rows.length - a.rows.length || String(b.rows[0].crash_time).localeCompare(String(a.rows[0].crash_time)));
const uniq = (xs) => [...new Set(xs.filter((x) => x != null && x !== ''))];
const min = (s) => (s == null ? '?' : `${(s / 60).toFixed(1)} min`);
console.log(`${rows.length} crash report(s), ${list.length} group(s), last ${DAYS} days${VERSION ? `, version ${VERSION}` : ''}${FILE ? ` (${FILE})` : ''}\n`);
for (const g of list.slice(0, LIMIT)) {
  const r0 = g.rows[0];
  const installs = uniq(g.rows.map((r) => r.install_id)).length;
  console.log(`== ${g.key}   ${g.rows.length} crash(es), ${installs} install(s), ${g.rows.filter((r) => r.in_match).length} in a match, ${g.rows.filter((r) => r.oom).length} with OOM signs`);
  console.log(`   ${r0.kind}${r0.exception_code ? `  ${r0.exception_type || ''} (${r0.exception_code})` : ''}   versions ${uniq(g.rows.map((r) => r.client_version)).join(', ')}`);
  console.log(`   GPUs ${uniq(g.rows.map((r) => `${r.gpu_model} [${r.graphics_api}${r.gpu_driver ? ` ${r.gpu_driver}` : ''}]`)).slice(0, 4).join('; ')}`);
  for (const f of (r0.frames || []).slice(0, 6)) console.log(`     ${f}`);
  for (const r of g.rows.slice(0, 5)) {
    console.log(`   - ${r.crash_time}  ${r.report_id}  install ${String(r.install_id || '').slice(0, 8)}  after ${min(r.session_s)}` +
      `${r.in_match ? `  match ${r.match_id || '?'} (${r.match_mode || '?'})` : '  menu'}  ${r.quality || ''}` +
      `${r.last_working_set_mb ? `  ws ${Math.round(r.last_working_set_mb)} MB` : ''}${r.memory_in_use_pct ? `  RAM ${r.memory_in_use_pct}%` : ''}${r.oom ? `  OOM: ${(r.oom_signs || []).slice(0, 2).join(' | ')}` : ''}`);
  }
  console.log('');
}
console.log('details of one report: node tools/crash-report.mjs --show <report_id>' + (FILE ? ` --file ${FILE}` : ''));
