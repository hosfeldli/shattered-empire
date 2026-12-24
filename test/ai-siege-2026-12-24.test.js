// AI against walled cities (fb/aisiege, 2026-12-24). After citywalls2-4, 28 of 48 two-player matches ended in 40 minutes
// (35 before walls). The AI arrived as often as before; it converted sieges slowly and took the last bases one by one.
// Now: the approach body is the leading cluster (a stream of reinforcements does not anchor it at home), more indirect
// fire against a known walled foe (SIEGE_GUNS), and closing in, an open base before a walled one that is not its owner's
// last (SIEGE_BYPASS). In the engage step the whole force within SIEGE.idle attacks a seen headquarters, and its guns
// bombard an unseen one.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { leadingBody, APPROACH, SIEGE } from '../server/sim/actionAIOps.js';
import { siegeWeights, SIEGE_GUNS, wallBypass, SIEGE_BYPASS } from '../server/sim/actionAI.js';

test('aisiege: the approach body is the leading cluster, not reinforcements streaming up from home', () => {
  // 30 at the front (40-50 off), 70 strung out from 60 to 200
  const ds = [...Array.from({ length: 30 }, (_, i) => 40 + i / 3), ...Array.from({ length: 70 }, (_, i) => 60 + i * 2)].sort((a, b) => a - b);
  const body = leadingBody(ds);
  const lead = ds[Math.floor((ds.length - 1) * .2)];
  assert.ok(body.length >= 1 && body.length <= Math.ceil(ds.length * APPROACH.body));
  assert.ok(body.at(-1) <= lead + APPROACH.depth, 'no member beyond the leading fifth plus APPROACH.depth');
  assert.ok(body[Math.floor(body.length / 2)] < 55, 'the median stays with the front');
  // a compact force keeps the usual nearest share
  const tight = Array.from({ length: 20 }, (_, i) => 30 + i / 2);
  assert.equal(leadingBody(tight).length, Math.ceil(20 * APPROACH.body));
  assert.equal(leadingBody([12]).length, 1);
  assert.ok(SIEGE.idle > 10);
});

test('aisiege: more indirect fire once a hostile walled base is known', () => {
  const site = { id: 7, wall: { ring: [] }, hq: { id: 1 }, owner: 1 };
  const game = { wallsVer: 1, sites: [site], hostile: (a, b) => a !== b };
  const civ = { id: 0, siteIntel: new Map([[7, {}]]) };
  const base = { mortar_team: 1.2, tank: 1 };
  const out = siegeWeights(game, civ, base);
  assert.equal(out.mortar_team, 1.2 * SIEGE_GUNS);
  assert.equal(out.sp_artillery, SIEGE_GUNS);
  assert.equal(out.missile_battery, SIEGE_GUNS);
  assert.equal(out.tank, 1);
  assert.equal(base.mortar_team, 1.2, 'the profile weights are not changed in place');
  // unknown, unwalled, own or no walls at all: unchanged
  assert.equal(siegeWeights(game, { id: 0, siteIntel: new Map() }, base), base);
  assert.equal(siegeWeights({ ...game, wallsVer: 0 }, civ, base), base);
  assert.equal(siegeWeights({ ...game, sites: [{ ...site, wall: undefined }] }, civ, base), base);
  assert.equal(siegeWeights({ ...game, sites: [{ ...site, owner: 0 }] }, civ, base), base);
});

test('aisiege: closing in, a walled base ranks further unless it is its owner\'s last', () => {
  const game = { wallsVer: 1 }, walled = { wall: {} }, open = {};
  assert.equal(wallBypass(game, walled, true, 2), SIEGE_BYPASS);
  assert.equal(wallBypass(game, walled, true, 1), 0, 'the last base finishes the rival: no bypass');
  assert.equal(wallBypass(game, walled, false, 3), 0, 'not before the AI is closing in');
  assert.equal(wallBypass(game, open, true, 3), 0);
  assert.equal(wallBypass({}, walled, true, 3), 0);
});
