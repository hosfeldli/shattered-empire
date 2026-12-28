#!/usr/bin/env node
// Freesound candidate fetcher (fb/music, 2026-12-28). Searches freesound.org (public HTML search, no API key) for each
// query in a plan file, keeps sounds whose licence is CC0, CC BY or CC BY-NC (the game is non-commercial: played by the
// owner and friends), and downloads each candidate's HQ preview with its metadata (title, author, licence, duration,
// downloads, page URL) into <out-dir>/<key>/. tools/prepare-world-audio.mjs then measures, ranks and edits them.
//
//   node tools/freesound-fetch.mjs <plan.json> <out-dir> [perQuery=6]
//
// plan.json: [{ "key": "rocket_launch", "queries": ["rocket launch", "missile launch"], "maxDur": 8 }, ...]
// Downloads are polite: one request at a time with a pause between them. Files are cached; reruns skip what exists.
import fs from 'node:fs';
import path from 'node:path';

const [planPath, outDir, perQueryArg] = process.argv.slice(2);
if (!planPath || !outDir) { console.error('usage: node tools/freesound-fetch.mjs <plan.json> <out-dir> [perQuery]'); process.exit(1); }
const perQuery = Number(perQueryArg || 6);
const plan = JSON.parse(fs.readFileSync(planPath, 'utf8'));
const UA = { 'User-Agent': 'Mozilla/5.0 (game-audio-research)' };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const LICENCES = ['Creative Commons 0', 'Attribution', 'Attribution NonCommercial'];

async function get(url, binary = false) {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const res = await fetch(url, { headers: UA });
      if (res.ok) return binary ? Buffer.from(await res.arrayBuffer()) : await res.text();
      if (res.status === 404) return null;
    } catch { /* retry */ }
    await sleep(1500 * (attempt + 1));
  }
  return null;
}

function licenceOf(html) {
  const m = html.match(/creativecommons\.org\/(publicdomain\/zero|licenses\/by-nc|licenses\/by)\/([0-9.]+)/);
  if (!m) return null;
  return { kind: m[1] === 'publicdomain/zero' ? 'CC0' : m[1] === 'licenses/by-nc' ? 'CC BY-NC' : 'CC BY', version: m[2],
    url: `https://creativecommons.org/${m[1]}/${m[2]}/` };
}

const filter = encodeURIComponent(`license:(${LICENCES.map((l) => `"${l}"`).join(' OR ')})`);
for (const item of plan) {
  const dir = path.join(outDir, item.key);
  fs.mkdirSync(dir, { recursive: true });
  const metaPath = path.join(dir, 'candidates.json');
  const meta = fs.existsSync(metaPath) ? JSON.parse(fs.readFileSync(metaPath, 'utf8')) : [];
  const seen = new Set(meta.map((m) => m.id));
  for (const q of item.queries) {
    const dur = `duration:[${item.minDur ?? 0} TO ${item.maxDur ?? 30}]`;
    const url = `https://freesound.org/search/?q=${encodeURIComponent(q)}&s=Downloads+desc&f=${filter}+${encodeURIComponent(dur)}`;
    const html = await get(url);
    await sleep(700);
    if (!html) { console.log(`[${item.key}] search failed: ${q}`); continue; }
    const links = [...new Set([...html.matchAll(/href="(\/people\/[^"/]+\/sounds\/(\d+)\/)"/g)].map((m) => m[1]))];
    let taken = 0;
    for (const link of links) {
      if (taken >= perQuery) break;
      const id = Number(link.match(/sounds\/(\d+)/)[1]);
      if (seen.has(id)) { taken++; continue; }
      const page = await get('https://freesound.org' + link);
      await sleep(600);
      if (!page) continue;
      const licence = licenceOf(page);
      if (!licence) continue;
      const preview = (page.match(/https:\/\/cdn\.freesound\.org\/previews\/[^"]*-hq\.mp3/) || [])[0];
      if (!preview) continue;
      const title = ((page.match(/<title>Freesound - ([^<]*)<\/title>/) || [])[1] || '').replace(/ by [^ ]+$/, '').replace(/&amp;/g, '&').replace(/&#39;/g, "'").replace(/&quot;/g, '"');
      const author = link.split('/')[2];
      const downloads = Number(((page.match(/([0-9,]+) downloads/) || [])[1] || '0').replace(/,/g, ''));
      const durM = page.match(/Duration[\s\S]{0,200}?(\d+):(\d+\.\d+)/);
      const duration = durM ? Number(durM[1]) * 60 + Number(durM[2]) : null;
      const file = `${id}-hq.mp3`;
      if (!fs.existsSync(path.join(dir, file))) {
        const buf = await get(preview, true);
        await sleep(500);
        if (!buf) continue;
        fs.writeFileSync(path.join(dir, file), buf);
      }
      meta.push({ id, file, title, author, url: 'https://freesound.org' + link, licence, downloads, duration, query: q });
      seen.add(id); taken++;
      console.log(`[${item.key}] ${id} ${licence.kind} ${downloads}dl ${duration ?? '?'}s  ${title} — ${author}`);
    }
    fs.writeFileSync(metaPath, JSON.stringify(meta, null, 1));
  }
}
