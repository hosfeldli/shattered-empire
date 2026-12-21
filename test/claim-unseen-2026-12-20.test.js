// 0.10.1 user report: "You still can't send troops to cities you haven't seen yet to claim, you should be able to."
// Every site is on the map from the first sync (fogBase.js), so a capture order is accepted for a site never seen: a
// move-and-claim whose answer says nothing about the live site (owner, headquarters, structures, reachability).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { distance, tileAt } = await import('../server/sim/actionNavigation.js');
const { isWater } = await import('../server/sim/constants.js');

const create = () => new ActionGame({ id: 'claim-unseen', seed: 41, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const ticks = (g, n) => { for (let i = 0; i < n; i++) g.tick(); };
const home = (g, civ = 0) => g.sites.find((s) => s.owner === civ && s.hq);

/** The nearest neutral site civ 0 has never seen (not in sight, not in siteIntel), on land. */
function unseenSite(g) {
  const civ = g.civs[0], h = home(g);
  return g.sites.filter((s) => s.owner < 0 && !s.hq && !civ.visible[s.tile] && !civ.siteIntel.has(s.id) && !isWater(g.world.terr[s.tile]))
    .sort((a, b) => distance(a, h) - distance(b, h) || a.id - b.id)[0];
}

/** A rifle squad of civ 0 at its home site (fresh, so the test does not depend on the starting army). */
function squad(g) {
  const u = g.spawn(g.civs[0], 'rifle_squad', home(g), 1.5);
  g.movers.clear();
  for (const v of g.units.values()) if (!ACTION_UNITS[v.type].air && !v.inside) g.movers.add(v);
  return u;
}

test('a capture order on a never-seen site is accepted (it was refused: "Scout that objective first")', () => {
  const g = create();
  ticks(g, 5);
  const s = unseenSite(g);
  assert.ok(s, 'a never-seen neutral site');
  const u = squad(g);
  const r = g.command(0, { c: 'capture', units: [u.id], site: s.id });
  assert.ok(!r.error, 'accepted: ' + JSON.stringify(r));
  assert.notEqual(r.code, 'hidden');
  assert.equal(u.captureSite, s.id, 'the squad carries the capture order');
  assert.ok(u.goal && distance(u.goal, s) <= s.radius + .5, 'heading into the zone');
  // a capture order still needs a real site id
  assert.equal(g.command(0, { c: 'capture', units: [u.id], site: 99999 }).code, 'no_site');
});

test('the troops walk to the never-seen neutral site and capture it', () => {
  const g = create();
  ticks(g, 5);
  const s = unseenSite(g), civ = g.civs[0];
  for (const v of [...g.units.values()]) if (v.owner !== 0 && distance(v, s) < 8) g.units.delete(v.id);
  const u = squad(g);
  assert.ok(!g.command(0, { c: 'capture', units: [u.id], site: s.id }).error);
  let seen = false;
  for (let i = 0; i < 6000 && s.owner !== 0; i++) { g.tick(); if (civ.visible[s.tile]) seen = true; }
  assert.ok(seen, 'the site came into sight on the way');
  assert.equal(s.owner, 0, `captured (squad ${distance(u, s).toFixed(1)} from the site, hp ${u.hp})`);
});

test('the answer to a capture order on an unseen site does not depend on who holds it', () => {
  const answers = [];
  for (const variant of ['neutral', 'enemy', 'enemyCapturing']) {
    const g = create();
    ticks(g, 5);
    const s = unseenSite(g);
    if (variant === 'enemy') { s.owner = 1; s.claimedAt = g.time; }
    if (variant === 'enemyCapturing') { s.by = 1; s.progress = s.captureTime / 2; }
    const u = squad(g);
    const r = g.command(0, { c: 'capture', units: [u.id], site: s.id });
    answers.push(r);
    const text = JSON.stringify(r);
    for (const leak of ['owner', 'hq', 'by', 'capture', 'contested', 'note', 'crossing']) assert.ok(!text.includes(`"${leak}"`), `${variant}: no ${leak} in ${text}`);
    assert.ok(!r.error, variant + ': accepted');
    assert.equal(u.captureSite, s.id, variant + ': the same move-and-claim');
  }
  assert.deepEqual(answers[1], answers[0], 'an enemy-held site answers exactly like a neutral one');
  assert.deepEqual(answers[2], answers[0], 'a site an enemy is capturing answers exactly like a neutral one');
});

test('an unseen site whose zone is unreachable still answers as placed (no reachability leak)', () => {
  const g = create();
  ticks(g, 5);
  const s = unseenSite(g);
  const u = squad(g);
  // wall the whole zone off for this hull: the routing finds no slot inside it
  const canStand = g.nav.canStand.bind(g.nav);
  const blocked = (x, z) => Math.hypot(x - s.x, z - s.z) <= s.radius + 1.5;
  g.nav.canStand = (x, z, def) => !blocked(x, z) && canStand(x, z, def);
  const r = g.command(0, { c: 'capture', units: [u.id], site: s.id });
  g.nav.canStand = canStand;
  assert.ok(!r.error, 'no "blocked" refusal: ' + JSON.stringify(r));
  assert.equal(tileAt(s.x, s.z), s.tile);
});
