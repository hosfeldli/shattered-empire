// Blight lane maps (2026-12-13, docs/blight/DESIGN.md §8): waves come only down the authored lanes, from beyond their
// gates, never behind the players or in or near their bases. The four co-op lane maps share one size (112), so they
// are all built in this process (the map size is fixed per process: constants.js).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 112;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { MAP_CATALOG, MAPS_BY_ID, mapList } = await import('../server/sim/mapCatalog.js');
const { LANE_RULE } = await import('../server/sim/actionMap.js');
const { SPAWN_CLEAR, laneHold } = await import('../server/sim/horde.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { TILE_X, TILE_Z } = await import('../server/sim/actionNavigation.js');

const LANE_MAPS = MAP_CATALOG.filter((m) => m.hordeOnly && m.size === 112).map((m) => m.id);
const make = (map, extra = {}) => new ActionGame({ id: `lanes-${map}`, seed: 5, map, objective: 'horde', hordePrep: 12,
  slots: Array.from({ length: extra.players ?? 2 }, () => ({ human: false, difficulty: 'normal' })), ...extra });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const hyp = (a, b) => Math.hypot(a.x - b.x, a.z - b.z);

/**
 * Every wave spawn ('spawn', 'roar', 'burrow' events) since the last call, checked against the players at that moment:
 * at least SPAWN_CLEAR from every player building and ground unit, and farther from the players' middle than the
 * nearest gate.
 */
function spawnWatch(g) {
  const h = g.horde, centre = { x: h.cx, z: h.cz };
  const gateR = Math.min(...h.lanes.map((L) => hyp({ x: L.gx, z: L.gz }, centre)));
  let seq = g.eventSeq;
  const seen = [];
  return {
    seen,
    check() {
      for (let k = g.events.length - 1; k >= 0 && g.events[k].i > seq; k--) {
        const e = g.events[k];
        if (e.k !== 'horde' || (e.o !== 'spawn' && e.o !== 'roar' && e.o !== 'burrow')) continue;
        const p = { x: e.bx, z: e.bz };
        let near = Infinity;
        for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde && b.hp > 0) near = Math.min(near, hyp(b, p));
        for (const u of g.units.values()) if (!g.civs[u.owner]?.horde && u.hp > 0 && !u.inside && !(u.altitude > 0)) near = Math.min(near, hyp(u, p));
        seen.push({ o: e.o, near, out: hyp(p, centre), gateR, wave: h.wave, p });
      }
      seq = g.eventSeq;
    },
  };
}

test('the lane maps: listed as Blight co-op maps, drawn once, with lanes and hive zones at their spawns', () => {
  assert.ok(LANE_MAPS.length >= 4, 'at least four Blight lane maps');
  const list = mapList();
  for (const id of LANE_MAPS) {
    const m = MAPS_BY_ID[id], entry = list.find((x) => x.id === id);
    assert.equal(m.symmetry, 1);
    assert.ok(entry.horde && entry.hordeOnly && entry.lanes === m.lanes.length, `${id} is flagged for the lobby`);
    assert.ok(m.lanes.length >= 2 && m.lanes.length <= 4, `${id}: two to four lanes`);
    assert.ok(m.lanes.some((l) => (l.opens || 1) === 1) && m.lanes.some((l) => l.opens > 1), `${id}: one lane from wave 1, more open later`);
    assert.deepEqual(m.hiveZones, m.lanes.map((l) => l.spawn));
    assert.ok(entry.preview?.lanes?.length === m.lanes.length, `${id}: the lobby preview draws the lanes`);
  }
});

for (const id of LANE_MAPS) {
  test(`${id}: every spawn is beyond its gate, far from the starts; hives grow only at the lane spawns`, () => {
    const g = make(id, { players: 4 });
    assert.equal(g.scenario, 'horde');
    const h = g.horde, centre = { x: h.cx, z: h.cz };
    assert.equal(h.lanes.length, MAPS_BY_ID[id].lanes.length);
    const starts = g.sites.filter((s) => s.start !== undefined);
    for (const L of h.lanes) {
      const spawn = { x: L.x, z: L.z }, gate = { x: L.gx, z: L.gz };
      assert.ok(hyp(spawn, centre) >= hyp(gate, centre) + LANE_RULE.beyondGate, `${L.key}: the spawn lies beyond the gate`);
      const cos = ((gate.x - centre.x) * (spawn.x - centre.x) + (gate.z - centre.z) * (spawn.z - centre.z)) / (hyp(gate, centre) * hyp(spawn, centre));
      assert.ok(cos >= Math.cos(LANE_RULE.maxAngle), `${L.key}: the spawn is on the gate's side of the map`);
      for (const s of starts) assert.ok(hyp(spawn, s) >= LANE_RULE.minFromStart, `${L.key}: the spawn is ${hyp(spawn, s).toFixed(1)} from ${s.name}`);
    }
    assert.ok(h.hives.length >= 2);
    for (const v of h.hives) {
      const L = h.lanes[v.lane];
      assert.ok(L && L.opens <= 3, 'the first hives grow at lanes open by wave 3');
      assert.ok(hyp(v, { x: L.x, z: L.z }) <= 9.5, `hive ${v.id} grows at its lane's spawn`);
    }
    assert.ok(h.next.length >= 1 && h.next.every((i) => h.lanes[i].opens <= 1), 'wave 1 is announced on an open lane');
  });
}

// the Mire (the default since 2026-12-18) and the legacy creature roster (rules.blightRoster 'legacy', until sign-off)
for (const roster of ['mire', 'legacy']) {
  test(`waves spawn only down the lanes: clear of every player, beyond the gates, following the lane to its gate (${roster})`, () => {
    const g = make('hollow_vale', roster === 'legacy' ? { rules: { blightRoster: 'legacy' } } : {});
    const h = g.horde, watch = spawnWatch(g);
    assert.equal(!!h.legacy, roster === 'legacy');
    const lanesUsed = new Map(), use = (wave, lane) => lanesUsed.set(wave, (lanesUsed.get(wave) || new Set()).add(lane));
    let followed = 0, creatures = 0, seen = 0;
    const seenIds = new Set();
    run(g, 4200, (i) => {
      watch.check();
      if (roster === 'legacy') {
        for (const u of h.live.values()) {
          if (seenIds.has(u.id) || u.type === 'blight_hive' || u.type === 'blight_husk') continue;
          seenIds.add(u.id);
          creatures++;
          if (u.lw > 0) followed++;
          use(u.wave, u.lane);
        }
      } else {
        // the Mire's field: a group rises at its lane's spawn (the nearest one), and the wave's mass then comes
        // down that lane: it is seen at the lane's gate
        for (; seen < watch.seen.length; seen++) {
          const s = watch.seen[seen];
          let best = -1, bd = Infinity;
          h.lanes.forEach((L, j) => { const d = hyp(L, s.p); if (d < bd) { bd = d; best = j; } });
          assert.ok(bd < 10, `a ${s.o} on wave ${s.wave} rose ${bd.toFixed(1)} from its lane's spawn`);
          use(s.wave, best);
        }
        if (i % 20 === 0 && h.phase === 'wave') h.lanes.forEach((L, j) => {
          let mass = 0;
          for (let a = 0; a < h.m.nAct; a++) { const t = h.m.ACT[a]; if (Math.hypot(TILE_X[t] - L.gx, TILE_Z[t] - L.gz) < 5) mass += h.m.D[t]; }
          if (mass >= 5) { creatures++; if (lanesUsed.get(h.wave)?.has(j)) followed++; }
        });
      }
      if (h.wave >= 4 && h.phase === 'breather') return false;
    });
    assert.ok(h.wave >= 3, `reached wave ${h.wave}`);
    assert.ok(watch.seen.length >= 3, 'groups came up');
    for (const s of watch.seen) {
      assert.ok(s.near >= SPAWN_CLEAR - .01, `a ${s.o} on wave ${s.wave} came up ${s.near.toFixed(1)} from a player (minimum ${SPAWN_CLEAR})`);
      assert.ok(s.out > s.gateR, `a ${s.o} on wave ${s.wave} came up ${s.out.toFixed(1)} from the players' middle, inside the gates (${s.gateR.toFixed(1)})`);
    }
    // legacy: the brood of a burst sac follows no lane; every creature a wave brought did. The Mire: the mass seen at a
    // gate during a wave is at the gate of a lane that wave rose in
    assert.ok(creatures > 0 && followed >= creatures * .9, `${followed} of ${creatures} followed their lane`);
    // escalation: the South Pass opens on wave 3 and that wave comes through it
    const south = h.lanes.findIndex((L) => L.key === 'south');
    assert.ok(![...(lanesUsed.get(1) || [])].includes(south) && ![...(lanesUsed.get(2) || [])].includes(south), 'the South Pass is shut for waves 1 and 2');
    assert.ok([...(lanesUsed.get(3) || [])].includes(south), 'wave 3 comes through the newly opened South Pass');
  });
}

test('a held spawn: with player troops on a lane\'s spawn, its wave comes up further out or waits, never on them', () => {
  const g = new ActionGame({ id: 'held', seed: 5, map: 'saltcliff', objective: 'horde', hordePrep: 12, slots: [{ human: true }] });
  const h = g.horde, watch = spawnWatch(g), lane = h.lanes[h.next[0]], civ = g.civs[0];
  const squads = [];
  for (let k = 0; k < 4; k++) { const u = g.spawn(civ, 'rifle_squad', { x: lane.x + (k - 1.5) * 2.2, z: lane.z }, .4); if (u) squads.push(u); }
  assert.ok(squads.length >= 3, 'troops stand on the spawn');
  run(g, 1200, () => watch.check());
  assert.ok(h.wave >= 1);
  for (const s of watch.seen) assert.ok(s.near >= SPAWN_CLEAR - .01 && s.out > s.gateR, `a ${s.o} came up ${s.near.toFixed(1)} from the troops`);
});

test('the wire names the lanes and marks the next wave\'s gate; the AI holds inside that gate', () => {
  const g = make('citadel_hill');
  const h = g.horde;
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.equal(msg.horde.ln.length, h.lanes.length);
  assert.deepEqual(msg.horde.lnn, h.lanes.map((L) => L.name));
  const next = msg.horde.ln.map((row, i) => [row[4], i]).filter(([state]) => state === 2).map(([, i]) => i);
  assert.deepEqual(next, h.next, 'state 2 marks the lanes of the next wave');
  assert.ok(msg.horde.ln.every((row) => row[4] !== 2 || row[5] <= 1));
  const hold = laneHold(g, g.sites[0]);
  assert.ok(hold, 'a defender has a hold point');
  const gate = h.lanes[h.next[0]];
  assert.ok(hyp(hold, { x: gate.gx, z: gate.gz }) <= 6.01, 'just inside the announced gate');
  assert.ok(hyp(hold, { x: h.cx, z: h.cz }) < hyp({ x: gate.gx, z: gate.gz }, { x: h.cx, z: h.cz }), 'on the players\' side of it');
});

test('a lane map is only ever a Blight match (server and match manager)', async () => {
  const g = new ActionGame({ id: 'dom', seed: 2, map: 'mill_crossing', objective: 'domination', slots: [{ human: false }, { human: false }] });
  assert.equal(g.scenario, 'horde');
  assert.ok(g.horde && g.horde.lanes.length === 3);
  const { MatchManager } = await import('../server/matches.js');
  const mm = new MatchManager({ info() {}, warn() {}, error() {} });
  try {
    const m = mm.create({ ruleset: 'action-v2', mode: 'ai', map: 'hollow_vale', name: 'P', objective: 'domination', format: '1v1' });
    assert.equal(m.objective, 'horde');
    assert.equal(m.slots.length, 1, 'the 1v1 format is a solo Blight run');
  } finally { clearInterval(mm.janitor); }
});

test('save and restore on a lane map continue identically (lanes, announced gates, waypoints)', () => {
  const a = make('mill_crossing');
  run(a, 1100);
  const saved = serializeGame(a);
  const b = restoreGame(JSON.parse(JSON.stringify(saved)));
  assert.equal(stateHash(b), stateHash(a));
  run(a, 300); run(b, 300);
  assert.equal(stateHash(b), stateHash(a));
  assert.deepEqual(b.horde.lanes, a.horde.lanes);
});
