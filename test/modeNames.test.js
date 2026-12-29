// baseui (2026-12-28b): the wave mode is "Black Tide" (the user's pick). Every player-facing server string reads its
// names from server/sim/modeNames.js, so no string literal on the server may still say "Mire" or "Blight" (capitalised,
// as a word: ids such as blight_mire, horde, mireSlick and map names such as Mirefen do not count). Comments are skipped.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { ENEMY_LOWER, ENEMY_NAME, MODE_NAME } from '../server/sim/modeNames.js';
import { HORDE_NAME, CREATURES } from '../server/sim/hordeDefs.js';
import { RULE_CHOICES, describeRules } from '../server/sim/matchRules.js';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'server');
const STRAY = /\b(Mire|Blight|MIRE|BLIGHT)\b/;

/** The string literals of a JS source (quotes and template text; comments and regex literals skipped). */
function literals(src) {
  const out = [];
  let i = 0, prev = '';   // prev: the last significant character outside strings and comments (regex-literal detection)
  while (i < src.length) {
    const c = src[i], d = src[i + 1];
    if (c === '/' && d === '/') { while (i < src.length && src[i] !== '\n') i++; continue; }
    if (c === '/' && d === '*') { const e = src.indexOf('*/', i + 2); i = e < 0 ? src.length : e + 2; continue; }
    if (c === '/' && (prev === '' || '(,=:[!&|?{};+-*%<>~^'.includes(prev))) {   // a regex literal
      i++;
      let cls = false;
      while (i < src.length && (src[i] !== '/' || cls)) { if (src[i] === '\\') i++; else if (src[i] === '[') cls = true; else if (src[i] === ']') cls = false; else if (src[i] === '\n') break; i++; }
      i++; prev = ')'; continue;
    }
    if (c === '\'' || c === '"' || c === '`') {
      let j = i + 1, s = '', depth = 0;
      while (j < src.length) {
        const k = src[j];
        if (k === '\\') { s += src[j + 1]; j += 2; continue; }
        if (c === '`' && k === '$' && src[j + 1] === '{') { depth++; s += '\u0000'; j += 2; continue; }
        if (depth > 0) { if (k === '{') depth++; else if (k === '}') depth--; j++; continue; }   // code inside ${...}: not text
        if (k === c) break;
        if (k === '\n' && c !== '`') break;
        s += k; j++;
      }
      out.push({ s, at: src.slice(0, i).split('\n').length });
      i = j + 1; prev = ')'; continue;
    }
    if (!/\s/.test(c)) prev = c;
    i++;
  }
  return out;
}

function serverFiles(dir) {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) return e.name === 'node_modules' ? [] : serverFiles(p);
    return e.name.endsWith('.js') ? [p] : [];
  });
}

test('no server string literal says "Mire" or "Blight": the names come from modeNames.js', () => {
  const stray = [];
  for (const f of serverFiles(root)) {
    for (const { s, at } of literals(fs.readFileSync(f, 'utf8'))) if (STRAY.test(s)) stray.push(`${path.relative(root, f)}:${at}: ${s.slice(0, 90)}`);
  }
  assert.deepEqual(stray, [], `stray mode names:\n${stray.join('\n')}`);
});

test('the scanner finds names in quotes and templates but not in comments or ids', () => {
  const found = literals("// the Mire\nconst a = 'The Mire', b = `x ${'y'} Blight`, c = 'blight_mire', r = /Mire/; /* Blight */")
    .filter(({ s }) => STRAY.test(s)).map(({ s }) => s.replace('\u0000', '$'));
  assert.deepEqual(found, ['The Mire', 'x $ Blight']);
});

test('the enemy, its units and the match rules carry the Black Tide names', () => {
  assert.equal(MODE_NAME, 'Black Tide');
  assert.equal(ENEMY_NAME, 'The Black Tide');
  assert.equal(ENEMY_LOWER, 'the Black Tide');
  assert.equal(HORDE_NAME, ENEMY_NAME);
  assert.equal(CREATURES.blight_brute.name, 'Brute', 'strain names stay, without the old prefix');
  assert.equal(CREATURES.blight_heart.name, 'Heart of the Black Tide');
  assert.equal(RULE_CHOICES.blightMode.name, 'Black Tide mode');
  assert.match(describeRules({ blightMode: 'purge' }), /Black Tide: mode purge/);
});
