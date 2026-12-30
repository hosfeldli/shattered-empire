// The Blight world generator (lane blightmaps, 2026-12-29; server/sim/blightMaps.js, blightMapCheck.js): a Blight match on
// a random map is generated around a walled co-op heartland with gates and the Tide's lanes, and every seed passes the
// validator (lanes, reachability from every spawn, fairness, the sealed wall, gate widths, no ground the Tide cannot
// reach, buildable starts, expansions behind the wall). The map size is fixed per process: one size here (152);
// tools/blight-maps.mjs sweeps every size and player count.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 152;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { checkBlightMap } = await import('../server/sim/blightMapCheck.js');
const { blightGates, blightWilds, laneOpens } = await import('../server/sim/blightMaps.js');
const { parseGen } = await import('../server/sim/sketchMaps.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const { W, H, N } = await import('../server/sim/constants.js');

const slots = (n) => Array.from({ length: n }, () => ({ human: false, difficulty: 'adaptive' }));
const make = (seed, players, extra = {}) => new ActionGame({ id: `bm-${seed}-${players}`, seed, map: 'random', objective: 'horde',
  rules: { blightMode: 'survival', blightDifficulty: 'veteran' }, slots: slots(players), ...extra });

test('a Blight match on a random map uses the Blight world generator; other matches read it as Any', () => {
  const g = make(11, 3);
  assert.equal(g.world.layoutName, 'blight');
  assert.equal(g.mapGen.layout, 'blight');
  assert.ok(g.world.layout.blight);
  const d = new ActionGame({ id: 'bm-dom', seed: 11, map: 'random', objective: 'domination', mapGen: { layout: 'blight' }, slots: slots(3) });
  assert.notEqual(d.world.layoutName, 'blight');
  assert.equal(d.defs.BLIGHT_WILDS, undefined);
  // the host's own layout choice stands in Blight
  const r = make(11, 3, { mapGen: { layout: 'rivers' } });
  assert.equal(r.world.layoutName, 'rivers');
  assert.equal(parseGen({ layout: 'blight' }).layout, 'blight');
});

test('gates and lane openings', () => {
  assert.deepEqual([1, 2, 3, 4, 6, 8].map(blightGates), [3, 3, 3, 4, 6, 8]);
  for (const G of [3, 4, 6, 8]) {
    const opens = Array.from({ length: G }, (_, j) => laneOpens(j, G));
    assert.equal(opens[0], 1); assert.equal(opens[G - 1], 12);
    for (let j = 1; j < G; j++) assert.ok(opens[j] > opens[j - 1]);
  }
});

for (const players of [1, 2, 3, 4]) {
  test(`every seed passes the validator (${players} player${players > 1 ? 's' : ''}, 152)`, () => {
    for (const seed of [101, 202, 303]) {
      const g = make(seed, players);
      const r = checkBlightMap(g);
      assert.ok(r.ok, `seed ${seed}: ${r.errors.join('; ')}`);
      assert.equal(r.metrics.lanes, blightGates(players));
      // horde.js plays it as a lane map: one lane state per gate, the hives at the lanes' spawns
      const h = g.horde;
      assert.equal(h.lanes.length, blightGates(players));
      assert.ok(h.lanes.some((L) => L.opens === 1));
      for (const v of h.hives) assert.ok(v.lane >= 0, 'a hive grew off the lanes');
    }
  });
}

test('the wilds: corrupted beyond the wall, clean in the heartland; the same after a save and restore', () => {
  const g = make(404, 4);
  const lv = blightWilds(g.horde, W, H, g.world.elev);
  assert.equal(lv.length, N);
  const h = g.horde;
  for (const s of g.sites.filter((x) => x.start !== undefined)) assert.equal(lv[s.tile], 0, 'a start stands in the wilds');
  for (const L of h.lanes) {
    let near = 0;
    for (let t = 0; t < N; t++) { const x = Math.sqrt(3) * (t % W + .5 * (((t / W) | 0) & 1)), z = 1.5 * ((t / W) | 0); if (Math.hypot(x - L.x, z - L.z) < 5) near = Math.max(near, lv[t]); }
    assert.ok(near >= 8, `the ${L.name} spawn is not in the wilds`);
  }
  const wire = g.defs.BLIGHT_WILDS;
  assert.equal(typeof wire, 'string');
  assert.equal(Buffer.from(wire, 'base64').length, (N + 1) >> 1);
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(back.defs.BLIGHT_WILDS, wire);
});

test('a short Blight match on a generated map: waves rise at the lanes, beyond the gates, clear of the players', () => {
  const g = make(505, 2, { hordePrep: 12 });
  const h = g.horde, centre = { x: h.cx, z: h.cz };
  const gateR = Math.min(...h.lanes.map((L) => Math.hypot(L.gx - centre.x, L.gz - centre.z)));
  let seq = g.eventSeq, spawns = 0;
  for (let i = 0; i < 900 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > seq; k--) {
      const e = g.events[k];
      if (e.k !== 'horde' || e.o !== 'spawn') continue;
      spawns++;
      assert.ok(Math.hypot(e.bx - centre.x, e.bz - centre.z) > gateR, 'a wave rose inside the wall');
    }
    seq = g.eventSeq;
  }
  assert.ok(h.wave >= 1 && spawns > 0, `no wave came (wave ${h.wave})`);
});
