// R54 (feedback 2026-12-18): "AI still tries to capture your already captured areas." In a team game the allied AI
// sent troops to sites its human teammate already held (they can never capture an ally's site, so the squads stood in
// the zone for good). allyClaim (actionAIOps) now keeps every site an ally holds or is capturing out of the AI's
// objectives, pickets and raids, reading the live site rather than the civ's remembered (possibly stale) intel.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { distance } = await import('../server/sim/actionNavigation.js');
const { TICK_HZ } = await import('../server/sim/constants.js');
const ops = await import('../server/sim/actionAIOps.js');

// 2v2: seat 0 (human) and seat 1 (AI) are one team, seats 2 and 3 (AI) the other
const create = (seed = 23) => new ActionGame({ id: 'ally-sites-' + seed, seed, style: 'pangaea', teamSize: 2,
  slots: [{ human: true }, { human: false, personality: 'warlord' }, { human: false }, { human: false }] });

function giveToHuman(g, site, human) {
  site.owner = human.id; site.progress = 0; site.by = -1; site.reclaimed = true; site.claimedAt = g.time;
  g.refreshTerritory();
}

test('2v2: the allied AI never targets a site its human teammate holds or is capturing', () => {
  const g = create();
  const human = g.civs[0], ally = g.civs[1];
  assert.ok(g.allied(human.id, ally.id) && !g.allied(ally.id, g.civs[2].id), 'teams are 0+1 against 2+3');
  const home = g.sites[ally.id];
  const free = g.sites.filter((s) => !s.hq && s.owner < 0).sort((a, b) => distance(a, home) - distance(b, home) || a.id - b.id);
  assert.ok(free.length >= 3, 'free sites to expand to');
  // the ally remembers the two nearest as free (scouted earlier), then the human takes them: a stale belief
  for (const s of free.slice(0, 2)) ally.siteIntel.set(s.id, g.siteWire(s, ally, true));
  const held = free.slice(0, 2);
  for (const s of held) giveToHuman(g, s, human);
  // and the human is part-way through capturing the third
  const taking = free[2];
  taking.by = human.id; taking.progress = taking.captureTime * .4;
  const banned = new Set(held.map((s) => s.id));
  const p = ally.aiPlan;
  const bad = [], from = new Map(held.map((s) => [s.id, s.owner]));
  // R10 verify (2026-12-19): a held site the enemy takes from the human is fair game again (retaking it for the team)
  const isBanned = (id) => banned.has(id) && g.siteById.get(id)?.owner === human.id;
  for (let i = 0; i < 360 * TICK_HZ; i++) {
    // keep the third site "being captured by the human" for the first two minutes (as if the squad stood there)
    if (g.time < 120 && taking.owner < 0) { taking.by = human.id; taking.progress = Math.max(taking.progress, taking.captureTime * .4); }
    g.tick(); g.outbox.length = 0;
    for (const s of held) { if (from.get(s.id) === human.id && s.owner === ally.id) bad.push(`${g.time.toFixed(0)} s: took ${s.name} from the human`); from.set(s.id, s.owner); }
    if (i % 15) continue;
    const targetBanned = isBanned(p.target) || g.time < 118 && p.target === taking.id;
    if (targetBanned && p.state !== 'Defending') bad.push(`${g.time.toFixed(0)} s: ${p.state} -> ${g.siteById.get(p.target)?.name}`);
    for (const k of p.pickets || []) if (isBanned(k.site)) bad.push(`${g.time.toFixed(0)} s: picket on ${g.siteById.get(k.site)?.name}`);
    for (const f of p.op?.forces || []) if (f.raid && isBanned(f.raid.site)) bad.push(`${g.time.toFixed(0)} s: raid on ${g.siteById.get(f.raid.site)?.name}`);
  }
  assert.deepEqual(bad.slice(0, 5), [], 'the allied AI targeted its teammate\'s sites');
});

test('an objective the human teammate takes meanwhile is dropped at the next plan', () => {
  const g = create(31);
  const human = g.civs[0], ally = g.civs[1], p = ally.aiPlan;
  const home = g.sites[ally.id];
  // let the AI pick its first expansion
  for (let i = 0; i < 200 * TICK_HZ && !(p.state === 'Expanding' && p.target); i++) { g.tick(); g.outbox.length = 0; }
  assert.equal(p.state, 'Expanding', `the AI expands (state ${p.state})`);
  const site = g.siteById.get(p.target);
  assert.ok(site && site.owner < 0 && distance(site, home) > 0);
  giveToHuman(g, site, human);
  assert.ok(ops.allyClaim(g, ally, site.id), 'allyClaim sees the human\'s site');
  const until = g.time + 12;
  while (g.time < until) { g.tick(); g.outbox.length = 0; }
  assert.notEqual(p.target, site.id, 'the objective was dropped');
  assert.ok(p.notes.some((n) => /held by an ally|Helping an ally/.test(n.text)), 'the plan says why');
  // and it is not picked again while the human holds it
  const later = g.time + 90;
  while (g.time < later) { g.tick(); g.outbox.length = 0; assert.ok(p.target !== site.id || p.state === 'Defending', 'not targeted again'); }
});
