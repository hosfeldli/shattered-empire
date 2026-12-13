// Atomic Unity-editor lock for agents sharing one editor.
//   node tools/agents/editor-lock.mjs acquire <agent> [waitSeconds]   exit 0 = you hold it, 1 = busy
//   node tools/agents/editor-lock.mjs release <agent>                 releases only your own lock
//   node tools/agents/editor-lock.mjs status
// A lock older than 25 minutes counts as stale and may be taken over.
import fs from 'node:fs';
import path from 'node:path';

const LOCK = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../../docs/agents/EDITOR_LOCK.json');
const STALE_MS = 25 * 60 * 1000;
const [cmd, agent, waitArg] = process.argv.slice(2);

const read = () => { try { return JSON.parse(fs.readFileSync(LOCK, 'utf8')); } catch { return null; } };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function acquire() {
  if (!agent) { console.error('agent name required'); process.exit(2); }
  const deadline = Date.now() + Number(waitArg || 0) * 1000;
  for (;;) {
    const cur = read();
    if (cur && cur.agent === agent) {   // re-acquiring renews your lease
      fs.writeFileSync(LOCK, JSON.stringify({ agent, since: new Date().toISOString() }));
      console.log('renewed'); process.exit(0);
    }
    if (cur && Date.now() - Date.parse(cur.since) > STALE_MS) { try { fs.unlinkSync(LOCK); } catch {} }
    try {
      fs.writeFileSync(LOCK, JSON.stringify({ agent, since: new Date().toISOString() }), { flag: 'wx' });
      console.log('acquired'); process.exit(0);
    } catch {
      const held = read();
      if (Date.now() >= deadline) { console.log(`busy: held by ${held?.agent} since ${held?.since}`); process.exit(1); }
      await sleep(15000);
    }
  }
}

if (cmd === 'acquire') await acquire();
else if (cmd === 'release') {
  const cur = read();
  if (cur && cur.agent === agent) { fs.unlinkSync(LOCK); console.log('released'); }
  else console.log(cur ? `not yours (held by ${cur.agent})` : 'not held');
} else if (cmd === 'status') console.log(JSON.stringify(read()));
else { console.error('usage: acquire <agent> [waitSeconds] | release <agent> | status'); process.exit(2); }
