// fb/destroyedbase (2026-12-23, user: "Don't have ruins appear when you destroy a player's base, just leave it as a
// destroyed base"): a fallen headquarters leaves a 'base' ruin (the wrecked HQ) and marks the site razed (wire
// `razed`: the tier of the HQ that fell) instead of turning it back into its generated city ruin. Capture, restore
// and perks are unchanged; generated ruins stay as they were; older saves are migrated on load.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { RUIN_TYPES } = await import('../server/sim/actionDefinitions.js');
const { addFacility } = await import('../server/sim/actionBases.js');
const { perkCount } = await import('../server/sim/ruinPerks.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = () => new ActionGame({ id: 'destroyedbase', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, s) => [...g.buildings.values()].find((b) => b.site === s.id && b.type === 'town');
const run = (g, ticks) => { for (let i = 0; i < ticks; i++) { g.tick(); g.outbox.length = 0; } };
const startOf = (g, owner) => g.sites.find((s) => s.slots && s.start !== undefined && s.owner === owner);

test('a destroyed headquarters leaves a destroyed base, not the generated city ruin', () => {
  const g = create(), s = startOf(g, 1);
  s.tier = 2;
  const hq = hqOf(g, s), ruinKind = s.ruin;
  assert.equal(g.siteWire(s, g.civs[0], true).razed, undefined, 'a held base is not razed');
  g.loseBuilding(hq);
  assert.equal(g.ruins.get(hq.tile).type, 'base', 'the wrecked headquarters');
  assert.notEqual(ruinKind, 'base');
  assert.equal(s.ruin, ruinKind, 'the site keeps its generated kind for its card and perks');
  assert.equal(s.razedTier, 2, 'the tier of the HQ that fell');
  assert.equal(g.siteWire(s, g.civs[0], true).razed, 2);
  assert.equal(g.siteWire(s, g.civs[1], false).razed, 2, 'remembered sites carry it too');
  assert.equal(s.owner, -1);
  assert.equal(s.hq, 0);
});

test('a destroyed base stays capturable and restorable, and its perk returns with a new headquarters', () => {
  const g = create(), s = startOf(g, 1);
  g.loseBuilding(hqOf(g, s));
  for (const u of [...g.units.values()]) if (u.owner === 1) u.hp = 0;
  run(g, 2);
  for (let i = 0; i < 4; i++) g.spawn(g.civs[0], 'rifle_squad', s, 1 + i * .3);
  for (let i = 0; i < 20 * 120 && s.owner !== 0; i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(s.owner, 0, 'captured');
  assert.equal(g.siteWire(s, g.civs[0], true).razed, s.razedTier, 'still a destroyed base until a headquarters stands');
  g.tickN++;
  const before = perkCount(g, 0, s.kind);
  addFacility(g, g.civs[0], s, 'town', s.tile, { instant: true });
  g.tickN++;
  assert.equal(g.siteWire(s, g.civs[0], true).razed, undefined, 'restored');
  assert.equal(g.ruins.has(s.tile), false, 'the wreck is cleared by the new headquarters');
  assert.equal(perkCount(g, 0, s.kind), before + 1, 'the site kind still grants its perk');
});

test('generated ruined cities are unchanged', () => {
  const g = create();
  const keys = new Set(RUIN_TYPES.map((r) => r.ruin));
  for (const s of g.sites) {
    if (!s.slots || s.start !== undefined) continue;
    assert.equal(g.siteWire(s, g.civs[0], true).razed, undefined);
    const r = g.ruins.get(s.tile);
    if (r) assert.ok(keys.has(r.type) && r.type !== 'base', `${s.name}: ${r.type}`);
  }
});

test('a save from before destroyed bases is migrated: an established base without a headquarters is razed', () => {
  const g = create(), s = startOf(g, 1);
  const hq = hqOf(g, s);
  g.loseBuilding(hq);
  // the old behaviour: the city ruin on the HQ tile, no razed record
  g.ruins.get(hq.tile).type = s.ruin;
  delete s.razedAt; delete s.razedTier;
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  const rs = r.sites.find((x) => x.id === s.id);
  assert.equal(r.ruins.get(hq.tile).type, 'base');
  assert.ok(r.siteWire(rs, r.civs[0], true).razed >= 1);
  const held = r.sites.find((x) => x.slots && x.owner === 0);
  assert.equal(r.siteWire(held, r.civs[0], true).razed, undefined, 'a held base is left alone');
  for (const x of r.sites) if (x.slots && !x.everEstablished) assert.equal(x.razedAt, undefined, 'never-settled ruins stay ruins');
});
