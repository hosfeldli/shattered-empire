// Infrastructure (fb/infra 2026-12-28, user: "change [the terrain modifier] to infrastructure to allow to build bridges and
// roads ... allow different quality and bridge types"). One table for the road qualities and bridge types the
// Infrastructure tool builds, read by the road command (actionEconomy.roadBuild), the navigation (actionNavigation roadAt /
// edgeOk), the road network (roads.js damage) and the client (RULESET.infrastructure).
//
// Road quality is the road edge's `type` (roads.js): 1 dirt track, 5 gravel road, 2 paved road (every automatic road, base
// street and claim road is paved, as before). Type 5 is new and keeps the legacy ids (3 highway, 4 rail) free; the
// navigation reads a speed level from it, never the raw id.
// Bridge type is the edge's `bridge` (0 the automatic roads' bridge = girder, 1 footbridge, 2 timber trestle, 3 girder),
// only meaningful on a bridge segment (an end on a river hex that is not a lake, actionMap.isBridgeSegment).
//
// Rivers (item 2): a river hex is a SHALLOW river (flow < RIVER_CLASS.deepFlow, a ford every unit can cross) or a DEEP river
// (vehicles need a bridge that carries them; infantry swim it slowly). The navigation and the client draw the same line.

export const ROAD_QUALITY = Object.freeze({
  dirt: Object.freeze({ key: 'dirt', type: 1, level: 1, name: 'Dirt track', cost: 6, time: .7, desc: 'Cheap and quick to lay; vehicles gain a little speed on it.' }),
  gravel: Object.freeze({ key: 'gravel', type: 5, level: 2, name: 'Gravel road', cost: 10, time: 1, desc: 'A graded, metalled road: a good pace for every unit.' }),
  paved: Object.freeze({ key: 'paved', type: 2, level: 3, name: 'Paved road', cost: 15, time: 1.3, desc: 'The fastest road, slower and dearer to build.' }),
});
export const BRIDGE_KINDS = Object.freeze({
  foot: Object.freeze({ key: 'foot', id: 1, level: 1, name: 'Pontoon footbridge', cost: 14, time: 1.6, hp: 45, carries: Object.freeze(['infantry']), desc: 'Infantry only. Cheap, quick, fragile.' }),
  trestle: Object.freeze({ key: 'trestle', id: 2, level: 2, name: 'Timber trestle', cost: 26, time: 2.6, hp: 70, carries: Object.freeze(['infantry', 'wheeled']), desc: 'Infantry and wheeled vehicles. Tanks and tracked guns are too heavy.' }),
  girder: Object.freeze({ key: 'girder', id: 3, level: 3, name: 'Steel girder bridge', cost: 40, time: 4, hp: 160, carries: Object.freeze(['infantry', 'wheeled', 'tracked']), desc: 'Every unit, tanks included. Costly and slow to build, hard to destroy.' }),
});
export const BRIDGE_BY_ID = [BRIDGE_KINDS.girder, BRIDGE_KINDS.foot, BRIDGE_KINDS.trestle, BRIDGE_KINDS.girder];
/** Movement cost factor on a road by speed level (1 dirt or a damaged edge, 2 gravel, 3 paved); off-road open ground is 1. */
export const ROAD_LEVEL_COST = Object.freeze([1, .84, .75, .66]);
/** Rivers: flow at or above deepFlow is a deep river; cost factors off a road while crossing (speed follows the cost). */
export const RIVER_CLASS = Object.freeze({ deepFlow: 94, ford: Object.freeze({ infantry: 1.12, wheeled: 1.6, tracked: 1.5 }), swim: 1.85 });

export const DEFAULT_QUALITY = 'paved', DEFAULT_BRIDGE = 'girder';
export const qualityOf = (key) => ROAD_QUALITY[key] || ROAD_QUALITY[DEFAULT_QUALITY];
export const bridgeOf = (key) => BRIDGE_KINDS[key] || BRIDGE_KINDS[DEFAULT_BRIDGE];

/** Speed level of a road edge type (0: not a road this ruleset drives on). */
export const roadLevel = (type) => (type === 1 ? 1 : type === 5 ? 2 : type === 2 || type === 3 ? 3 : 0);
/** A bridge segment: either end on a river hex that is not a lake (the same rule as actionMap.isBridgeSegment). */
export const bridgeSegment = (w, a, b) => !!(w.river[a] && !w.lake[a] || w.river[b] && !w.lake[b]);
/** May a unit of this movement class cross a bridge of this kind id (0 = the automatic roads' girder)? */
export const bridgeCarries = (id, move) => id === 1 ? move === 'infantry' : id === 2 ? move !== 'tracked' : true;
/** Damage taken by a bridge of this kind for each point dealt to a girder (roads.js damage). */
export const bridgeDamageScale = (id) => BRIDGE_KINDS.girder.hp / BRIDGE_BY_ID[id & 3].hp;
export const deepRiver = (w, t) => !!w.river[t] && w.flow[t] >= RIVER_CLASS.deepFlow;

/** The speed level a unit of class `move` gets on this usable edge (0: it may not use it). */
export function edgeLevel(w, a, b, edge, move) {
  if (!edge || edge.cond <= 0 || edge.type === 4) return 0;
  if (bridgeSegment(w, a, b)) {
    const id = edge.bridge | 0;
    if (!bridgeCarries(id, move)) return 0;
    return edge.cond < 50 ? 1 : Math.min(BRIDGE_BY_ID[id].level, Math.max(1, roadLevel(edge.type)));
  }
  return edge.cond < 50 ? 1 : roadLevel(edge.type);
}

/** Materials and build seconds of one new edge of the given quality and bridge type. */
export function edgePrice(w, a, b, quality, bridge) {
  if (bridgeSegment(w, a, b)) return { cost: bridge.cost, time: bridge.time, bridge: true };
  return { cost: quality.cost, time: quality.time, bridge: false };
}

/** Is the existing edge at least as good as the one asked for (so the stroke skips it)? */
export function edgeServes(w, a, b, edge, quality, bridge) {
  if (!edge || edge.cond < 95 || edge.type === 4) return false;
  if (roadLevel(edge.type) < quality.level) return false;
  if (bridgeSegment(w, a, b)) return BRIDGE_BY_ID[edge.bridge | 0].level >= bridge.level;
  return true;
}

/** What the client reads (RULESET.infrastructure). */
export const INFRASTRUCTURE = Object.freeze({
  qualities: Object.values(ROAD_QUALITY).map(({ key, type, level, name, cost, time, desc }) => ({ key, type, level, name, cost, time, speed: Math.round(100 / ROAD_LEVEL_COST[level]) / 100, desc })),
  bridges: Object.values(BRIDGE_KINDS).map(({ key, id, level, name, cost, time, hp, carries, desc }) => ({ key, id, level, name, cost, time, hp, carries: [...carries], desc })),
  river: { deepFlow: RIVER_CLASS.deepFlow, ford: { ...RIVER_CLASS.ford }, swim: RIVER_CLASS.swim },
});

/**
 * The best crossing of the river nearest point p (a one-click bridge, the Infrastructure tool's bridge mode): from the
 * river hex under or nearest p, walk across the flow both ways to the first dry, buildable land hex on each bank; the
 * shortest such crossing (at most `maxSpan` river hexes) wins. Returns [bankA, ...river hexes, bankB] or null.
 */
export function crossingAt(w, NB, tileAt, centerOf, p, maxSpan = 4) {
  let start = tileAt(p.x, p.z);
  if (start < 0) return null;
  if (!w.river[start] || w.lake[start]) {
    // the nearest river hex within one ring of the click
    let best = -1, bd = Infinity;
    for (let d = 0; d < 6; d++) {
      const n = NB[start * 6 + d];
      if (n < 0 || !w.river[n] || w.lake[n]) continue;
      const c = centerOf(n), dd = (c.x - p.x) ** 2 + (c.z - p.z) ** 2;
      if (dd < bd) { bd = dd; best = n; }
    }
    if (best < 0) return null;
    start = best;
  }
  const dry = (t) => t >= 0 && !w.river[t] && !w.lake[t] && w.terr[t] > 1 && w.terr[t] < 9;
  const walk = (from, d) => {
    const out = [];
    let t = from;
    for (let k = 0; k <= maxSpan; k++) {
      const n = NB[t * 6 + d];
      if (n < 0 || w.lake[n] || w.terr[n] <= 1) return null;
      if (dry(n)) return { bank: n, river: out };
      out.push(n); t = n;
    }
    return null;
  };
  const flow = w.flowDir[start];
  let best = null;
  for (let d = 0; d < 3; d++) {
    // never along the flow (that runs down the river, not across it)
    if (flow >= 0 && (d === flow % 3)) continue;
    const a = walk(start, d), b = walk(start, d + 3);
    if (!a || !b) continue;
    const span = a.river.length + b.river.length + 1;
    if (span > maxSpan || best && span >= best.length - 2) continue;
    best = [a.bank, ...a.river.reverse(), start, ...b.river, b.bank];
  }
  return best;
}
