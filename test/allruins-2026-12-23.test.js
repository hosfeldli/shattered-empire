// fb/allruins (2026-12-23, user: "Replace all ruins with the destroyed base visual and remove the old ruins"): every ruin
// draws as a destroyed base (CityRenderer.DestroyedBase.cs) and the old town ruin kit is gone from the client: its
// models (RuinHouse_*, RuinHall_*, RuinFrame_*, TownYard_A, the _M mirrors), its instanced parts and code-built meshes,
// and its Blender builders. The rules are untouched: ruined cities keep their kinds, parcels and ruin records.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { join } from 'node:path';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');

const root = new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const runtime = join(root, 'unity/Assets/ShatteredEmpires/Runtime');
const models = join(runtime, 'Resources/Models');
const read = (p) => readFileSync(join(runtime, p), 'utf8').replace(/\r\n/g, '\n');
const code = (s) => s.replace(/\/\/[^\n]*/g, '');   // comments may name what was removed

function walk(dir, out = []) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    if (e.isDirectory()) { if (e.name !== 'Workshop') walk(join(dir, e.name), out); }
    else if (e.name.endsWith('.cs')) out.push(join(dir, e.name));
  }
  return out;
}

const OLD_MODELS = /^(RuinHouse_|RuinHall_|RuinFrame_|TownYard_|RubbleMound_[AC]_M)/;
const OLD_PARTS = ['Broken', 'Shell', 'Collapse', 'ShellB', 'ShellC', 'Yard', 'ShellD', 'ShellE', 'ShellF', 'CollapseC', 'ShellM',
  'ShellBM', 'ShellCM', 'ShellEM', 'ShellFM', 'CollapseM', 'CollapseCM', 'ShellDM', 'BrokenB', 'BrokenM', 'BrokenBM'];

test('the old town ruin models are gone; the rubble mounds and the wrecks stay', () => {
  const files = readdirSync(models);
  assert.deepEqual(files.filter((f) => OLD_MODELS.test(f)), [], 'no ruined house, hall, frame, yard or mirror model');
  for (const keep of ['RubbleMound_A', 'RubbleMound_B', 'RubbleMound_C', 'StreetLamp_A', 'Wreck_Light'])
    assert.ok(files.includes(keep + '.bytes'), keep);
  assert.ok(!existsSync(join(root, 'tools/blender/preview_ruins.py')));
  assert.ok(!existsSync(join(runtime, 'Rendering/WorldMeshes.Ruins.cs')));
  const kit = readFileSync(join(root, 'tools/blender/build_town.py'), 'utf8');
  for (const gone of ['def ruin_house', 'def concrete_frame', 'def ruin_warehouse', 'def town_yard', "('RuinHouse_"]) assert.ok(!kit.includes(gone), gone);
});

test('no client code draws the old ruin kit', () => {
  const removed = new RegExp(`\\bPart\\.(${OLD_PARTS.join('|')})\\b|RuinHouse|RuinHall|RuinFrame|TownYard|RubbleMound_[AC]_M|BrokenTower|RuinShell|RuinedFrame|\\bRuinKit\\b|\\bHistoricalBlock\\b|\\bActionRuin\\b|\\bRuinPlaza\\b`);
  const hits = walk(runtime).filter((f) => removed.test(code(readFileSync(f, 'utf8'))));
  assert.deepEqual(hits, []);
});

test('the instanced part table still lines up with its meshes', () => {
  const src = code(read('Cities/CityRenderer.cs'));
  const parts = src.match(/enum Part \{([^}]*)\}/)[1].split(',').map((s) => s.trim()).filter(Boolean);
  for (const p of OLD_PARTS) assert.ok(!parts.includes(p), 'Part.' + p);
  for (const p of ['RubbleA', 'CollapseB', 'RubbleC', 'Lamp', 'CarWreck']) assert.ok(parts.includes(p), 'Part.' + p);
  // the literal table covers every part up to the bridge kit (appended after it, then the shrub)
  const body = src.slice(src.indexOf('Mesh[] meshes ={') + 'Mesh[] meshes ={'.length);
  let depth = 0, count = 1, i = 0;
  for (; i < body.length; i++) {
    const ch = body[i];
    if (ch === '(') depth++; else if (ch === ')') depth--;
    else if (ch === ',' && depth === 0) count++;
    else if (ch === '}' && depth === 0) break;
  }
  assert.equal(count, parts.indexOf('BrStoneBay'), 'one mesh per part before the bridge kit');
  assert.equal(parts[parts.length - 1], 'Count');
  // after the bridge kit: the shrub, then the defence dressing's crewman and camo net (buildfeel 2026-12-28)
  assert.deepEqual(parts.slice(parts.indexOf('Shrub')), ['Shrub', 'Crew', 'Net', 'Count']);
});

test('every wreck the destroyed-base look picks has a destroyed stage', () => {
  const src = read('Cities/CityRenderer.DestroyedBase.cs');
  const types = new Set();
  for (const m of src.matchAll(/Wrecks = \{([^}]*)\}/g)) for (const t of m[1].matchAll(/"(\w+)"/g)) types.add(t[1]);
  for (const m of src.matchAll(/=> "(\w+)"/g)) types.add(m[1]);
  assert.ok(types.size >= 10);
  for (const t of types) assert.ok(existsSync(join(models, `Bld_${t}_s3.bytes`)), t);
  for (const t of ['town', 'town_t2', 'town_t3']) assert.ok(existsSync(join(models, `Bld_${t}_s3.bytes`)), t);
  // every ruin path reaches it: base sites without a headquarters, small sites, legacy ruin records
  const world = code(read('Cities/CityRenderer.cs'));
  assert.match(world, /site\.Headquarters == 0 && site\.IsBase\) DestroyedHeadquarters\(site\)/);
  assert.match(world, /DestroyedSmallSite\(site\)/);
  assert.match(world, /RuinTile\(t, cx, cz, ruin\.Type\)/);
  const slicing = code(read('Cities/CityRenderer.Slicing.cs'));
  assert.match(slicing, /DestroyedBaseParcel\(parcel, site\)/);
  assert.match(slicing, /!held && DestroyedLook\(site\)\) \{ var razed = DestroyedBaseGroundSteps\(/);
});

test('the rules still see ruined cities as before (kinds, parcels, no razed flag)', () => {
  const g = new ActionGame({ id: 'allruins', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  const ruined = g.sites.filter((s) => s.slots && s.owner < 0 && !s.hq);
  assert.ok(ruined.length > 0);
  for (const s of ruined) {
    assert.ok(typeof s.kind === 'string' && s.kind.length > 0);
    assert.ok((s.parcels || []).length >= 4);
    assert.equal(g.siteWire(s, g.civs[0], true).razed, undefined, 'a never-settled city is not a razed base on the wire');
  }
});
