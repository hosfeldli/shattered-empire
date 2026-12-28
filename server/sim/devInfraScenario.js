// fb/infra (2026-12-28): the 'fbinfra' capture staging (sandbox only, dev): the Infrastructure tool's results near your
// headquarters for the client's 'infra' group (GameBootstrap.FeedbackShots.cs). Real gameplay data (RoadNet.put):
//  - the river crossing nearest home (paved road, steel girder bridge) and three more along the river: a dirt track over a
//    pontoon footbridge, a gravel road over a timber trestle, a paved road over a steel girder bridge;
//  - one point on each road quality on dry land (roads), the deep river hex and the shallow ford hex nearest home with no
//    road (deep, ford) and a dry start point and an unbridged far bank for the tool's road preview (preview).
import { N, W, isWater } from './constants.js';
import { NB } from './hex.js';
import { centerOf, distance } from './actionNavigation.js';
import { stageRoads } from './devRoadScenario.js';
import { BRIDGE_KINDS, RIVER_CLASS, bridgeSegment } from './infrastructure.js';

export function stageInfra(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const kinds = [['dirt', 1, 'foot'], ['gravel', 5, 'trestle'], ['paved', 2, 'girder']];
  const deepOnly = (t) => w.flow[t] >= RIVER_CLASS.deepFlow;
  let r = stageRoads(game, home, kinds.map(([, type]) => [type, 100]), deepOnly);
  if (!r || r.error || r.crossings.length < kinds.length) r = stageRoads(game, home, kinds.map(([, type]) => [type, 100]));
  if (!r || r.error) return { error: r?.error || 'no river crossing' };
  // the bridge kind of every river edge of a crossing (flood over the river hexes its road edges reach)
  const setKind = (start, id) => {
    const seen = new Set([start]), todo = [start];
    while (todo.length) {
      const t = todo.pop();
      for (const e of game.roads.edgesOf(t)) {
        if (!bridgeSegment(w, e.a, e.b)) continue;
        game.roads.put(e.a, e.b, e.type, 100, id);
        const o = e.a === t ? e.b : e.a;
        if (w.river[o] && !seen.has(o)) { seen.add(o); todo.push(o); }
      }
    }
  };
  const at = (t, extra) => { const c = centerOf(t); return { x: c.x, z: c.z, ...extra }; };
  const bridges = [at(r.bridge, { kind: 'girder', q: 'paved', main: true })];
  r.crossings.forEach((c, i) => { setKind(c.tile, BRIDGE_KINDS[kinds[i][2]].id); bridges.push(at(c.tile, { kind: kinds[i][2], q: kinds[i][0] })); });
  // a dry hex on each road quality, nearest home
  const roads = [];
  for (const [q, type] of kinds) {
    let best = -1, bd = Infinity;
    for (const e of game.roads.edges.values()) {
      if (e.type !== type) continue;
      for (const t of [e.a, e.b]) {
        if (w.river[t] || isWater(w.terr[t])) continue;
        // two hexes off the river, so the frame shows the road and not the bridge
        let wet = false;
        for (let d = 0; d < 6 && !wet; d++) { const n = NB[t * 6 + d]; wet = n >= 0 && !!w.river[n]; }
        const dd = distance(centerOf(t), home);
        if (!wet && dd < bd && dd > 3) { bd = dd; best = t; }
      }
    }
    if (best >= 0) roads.push(at(best, { q }));
  }
  // the nearest unroaded deep river and shallow ford hexes
  let deep = -1, ford = -1, dd = Infinity, fd = Infinity;
  for (let t = 0; t < N; t++) {
    if (!w.river[t] || w.lake[t] || isWater(w.terr[t]) || w.road[t]) continue;
    const d = distance(centerOf(t), home);
    if (w.flow[t] >= RIVER_CLASS.deepFlow) { if (d < dd) { dd = d; deep = t; } } else if (d < fd) { fd = d; ford = t; }
  }
  // the relief frames: land 21 hexes from home, past the levelled base apron (the same hex with the relief off: chosen by
  // distance alone, so before / after frames show the same ground)
  const mid = centerOf((N >> 1) + (W >> 1)), dx = mid.x - home.x, dz = mid.z - home.z, dl = Math.hypot(dx, dz) || 1;
  // (turned 50 degrees off the centre line: the natural expansion and the centre's aprons sit on it)
  const ca = Math.cos(.87), sa = Math.sin(.87), ux = (dx * ca - dz * sa) / dl, uz = (dx * sa + dz * ca) / dl;
  const aim = { x: home.x + ux * 21, z: home.z + uz * 21 };
  let relief = -1, rd = Infinity;
  for (let t = 0; t < N; t++) {
    if (w.terr[t] <= 1 || isWater(w.terr[t])) continue;   // (land only; rivers and slopes may differ with the relief off)
    const c = centerOf(t), d = distance(c, aim);
    if (d < rd) { rd = d; relief = t; }
  }
  // the road preview: from a dry hex on home's side to the far bank of the deep river (or 8 hexes out)
  const preview = deep >= 0 ? { from: at(home.tile), to: at(deep) } : null;
  game.refreshVisibility();
  game.nav.invalidate();
  return { reply: { t: 'ack', scenario: { name: 'fbinfra', arena: home.tile, A: [], B: [], fb: {
    home: { id: home.id, x: home.x, z: home.z }, field: { x: home.x, z: home.z }, bridges, roads,
    deep: deep >= 0 ? at(deep) : null, ford: ford >= 0 ? at(ford) : null, preview,
    relief: relief >= 0 ? at(relief) : null,
  } } } };
}
