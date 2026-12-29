#!/usr/bin/env node
// Append the fb/music credits (freesound recordings from world-edits.json, the ACE-Step score) to Audio/Credits.txt
// (shown in Settings and the Field Guide) and Audio/SOURCES.md, replacing any earlier fb/music block.
//   node tools/music/write-credits.mjs
import fs from 'node:fs';
import path from 'node:path';

const AUDIO = 'unity/Assets/ShatteredEmpires/Runtime/Resources/Audio';
const edits = JSON.parse(fs.readFileSync(path.join(AUDIO, 'Recorded/world-edits.json'), 'utf8'));
const report = fs.existsSync(path.join(AUDIO, 'Score/score-report.json')) ? JSON.parse(fs.readFileSync(path.join(AUDIO, 'Score/score-report.json'), 'utf8')) : null;
const BEGIN = '<!-- fb/music begin -->', END = '<!-- fb/music end -->';
const TBEGIN = '=== fb/music begin ===', TEND = '=== fb/music end ===';

// one row per source (several outputs may share a source)
const bySource = new Map();
for (const e of edits) {
  const k = e.source.id;
  if (!bySource.has(k)) bySource.set(k, { ...e.source, outputs: [] });
  bySource.get(k).outputs.push(e.output.replace(/\.ogg$/, ''));
}
const sources = [...bySource.values()];
const kept = report ? Object.entries(report.tracks).flatMap(([key, t]) => t.candidates.filter((c) => c.kept).map((c) => ({ key, ...c }))) : [];

let md = `${BEGIN}\n## Recorded effects from freesound.org — CC0 / CC BY / CC BY-NC (fb/music, 2026-12-28)\n\n`;
md += 'This game is non-commercial: it is played by its owner and friends. Non-commercial (NC) licences are therefore acceptable, and NC files\n';
md += 'may be redistributed non-commercially with credit, so they are committed. `Recorded/world-edits.json` lists each output\'s exact edit\n';
md += '(excerpt, pitch, gain, loop crossfade) and the SHA-256 of the HQ preview it was made from. Rebuild with\n';
md += '`node tools/freesound-fetch.mjs tools/freesound-plan.json <dl-dir>` and `node tools/music/prepare-world-audio.mjs <dl-dir>`.\n\n';
md += '| Outputs | Sound | Author | Licence |\n|---|---|---|---|\n';
for (const s of sources) md += `| ${s.outputs.join(', ')} | [${s.title.replace(/\|/g, '/')}](${s.url}) | ${s.author} | [${s.licence.kind} ${s.licence.version}](${s.licence.url}) |\n`;
md += '\nEdits: excerpted at the transient, 35 Hz high-pass, mono for positional playback (the battle and birdsong beds stay stereo),\n';
md += 'gain-matched to a loudness target, peak-limited to -1 dBTP, short fades (loops: an equal-power crossfaded seam), Ogg Vorbis.\n\n';
md += '## Score — generated with ACE-Step 1.5 (fb/music, 2026-12-28)\n\n';
md += 'The `Score/sc_*` tracks were generated on the owner\'s PC with [ACE-Step 1.5](https://github.com/ace-step/ACE-Step-1.5) (MIT licence;\n';
md += 'the 2B `acestep-v15-sft` DiT, DiT-only, 50 steps, guidance 6), from the captions in `tools/music/score-plan.json`, then\n';
md += 'ranked, looped on bar lines, loudness-matched and encoded by `tools/music/master-score.mjs`. `Score/score-report.json` holds every\n';
md += 'candidate\'s measurements (EBU R128 loudness, true peak, clipping, band balance, loop seam) and the seed of each keeper.\n\n';
if (kept.length) { md += '| Track | Layer | Seed | Loudness | True peak |\n|---|---|---|---|---|\n'; for (const k of kept) md += `| ${k.kept} | ${k.key} | ${k.seed} | ${k.final.I} LUFS | ${k.final.TP} dBTP |\n`; }
md += `\n${END}\n`;

let txt = `${TEND.replace('end', 'begin')}\n`;
txt = `${TBEGIN}\nGENERATED SCORE\n\nThe match, menu and recap score was generated with ACE-Step 1.5 (ACE Studio / StepFun, MIT licence).\nhttps://github.com/ace-step/ACE-Step-1.5\n\nRECORDED EFFECTS FROM FREESOUND.ORG\n\n`;
for (const s of sources) txt += `${s.title} — ${s.author}. ${s.licence.kind} ${s.licence.version}.\n${s.url}\n\n`;
txt += 'Creative Commons Attribution 4.0: https://creativecommons.org/licenses/by/4.0/\nCreative Commons Attribution-NonCommercial: https://creativecommons.org/licenses/by-nc/4.0/\n';
txt += 'Edited for the game: excerpts, filtering, pitch variants, mono conversion, gain matching, limiting and Vorbis encoding.\n' + TEND + '\n';

function splice(file, begin, end, block) {
  let s = fs.readFileSync(file, 'utf8');
  const a = s.indexOf(begin), b = s.indexOf(end);
  if (a >= 0 && b > a) s = s.slice(0, a) + block.trimEnd() + s.slice(b + end.length);
  else s = s.trimEnd() + '\n\n' + block;
  fs.writeFileSync(file, s.endsWith('\n') ? s : s + '\n');
}
splice(path.join(AUDIO, 'SOURCES.md'), BEGIN, END, md);
splice(path.join(AUDIO, 'Credits.txt'), TBEGIN, TEND, txt);
console.log(`credited ${sources.length} sources, ${kept.length} score tracks`);
