// Validator of a generated Blight world (lane blightmaps, 2026-12-29; blightMaps.js). Not used in a match: tests and
// tools/blight-maps.mjs build many seeds and check each with checkBlightMap. Every distance is measured on the ground the
// Tide itself walks (hordeCreatures.MOVE through the navigation's cost: rivers wadeable, mountains walls).
import { N, T, isWater } from './constants.js';
import { NB, disk } from './hex.js';
import { centerOf, distance, HEAVY_GROUND, tileAt } from './actionNavigation.js';
import { MOVE } from './hordeCreatures.js';

/** What a Blight map must meet (checkBlightMap's errors; spreads above `warn` are warnings). */
export const BLIGHT_MAP_RULES = Object.freeze({
  spawnFair: .15,        // spawn -> nearest start march (creature steps) within 15 % across the lanes
  seatFair: .15,         // start -> nearest gate march within 15 % across the seats
  gateMin: 4, gateMax: 8, // passable hexes across a gate (the chokepoint's width)
  startBuild: .8,        // share of buildable ground within 6 hexes of every start
  spawnFromStart: 40,    // world units: no spawn this close to a start
  innerSites: 1,         // expansions inside the wall per seat (at least)
});

/** Tide-walkable: the creatures' flow fields cross this hex. */
function walkable(game, t) {
  if (t < 0) return false;
  const c = centerOf(t);
  return Number.isFinite(game.nav.cost(t, c.x, c.z, MOVE));
}

/**
 * March from `from` (tiles) over tide-walkable ground, with `blocked` hexes closed, in hex steps to a tenth (-1:
 * unreachable). A 12-neighbour chamfer (actionMap.travelField's): a neighbour costs 10, a 'diagonal' hex at sqrt(3) 17,
 * so a march reads within ~3 % of the straight line whatever its bearing (plain hex steps overstate some by 15 %).
 */
function steps(game, from, blocked = null) {
  const d = new Int32Array(N).fill(-1), best = new Int32Array(N).fill(0x7fffffff), ok = new Int8Array(N);
  const can = (n) => { if (n < 0 || blocked?.[n]) return false; if (!ok[n]) ok[n] = walkable(game, n) ? 1 : -1; return ok[n] > 0; };
  const B = 18, buckets = Array.from({ length: B }, () => []);
  let pending = 0;
  const relax = (n, v) => { if (d[n] < 0 && v < best[n]) { best[n] = v; buckets[v % B].push(n); pending++; } };
  for (const f of from) if (f >= 0) relax(f, 0);
  for (let cur = 0; pending > 0; cur++) {
    const bucket = buckets[cur % B];
    while (bucket.length) {
      const t = bucket.pop(); pending--;
      if (d[t] >= 0 || best[t] !== cur) continue;
      d[t] = cur;
      for (let k = 0; k < 6; k++) {
        const a = NB[t * 6 + k];
        if (!can(a)) continue;
        relax(a, cur + 10);
        const k1 = (k + 1) % 6, b = NB[t * 6 + k1];
        if (!can(b)) continue;
        const c = NB[a * 6 + k1];
        if (can(c)) relax(c, cur + 17);
      }
    }
  }
  for (let t = 0; t < N; t++) if (d[t] > 0) d[t] = Math.round(d[t] / 10);
  return d;
}

const spread = (v) => (v.length ? (Math.max(...v) - Math.min(...v)) / Math.max(1, Math.max(...v)) : 0);

/**
 * Checks a built Blight match (ActionGame with objective 'horde' on a random map with the 'blight' layout).
 * Returns { ok, errors, warnings, metrics }.
 */
export function checkBlightMap(game) {
  const w = game.world, plan = w.layout?.blight, errors = [], warnings = [];
  const m = { layout: w.layoutName, gates: plan?.gates || 0 };
  if (!plan) return { ok: false, errors: ['not a walled lane world (no layout.blight)'], warnings, metrics: m };
  const lanes = game.mapHints?.lanes || [];
  m.lanes = lanes.length;
  if (lanes.length !== plan.gates) errors.push(`${lanes.length} of ${plan.gates} lanes resolved`);
  const seats = game.sites.filter((s) => s.start !== undefined && s.start !== null).sort((a, b) => a.start - b.start);
  const centre = w.layout.center;
  const starts = seats.map((s) => s.tile);
  // ---- reachability: every spawn reaches every start; march lengths per lane and per seat
  const fromStarts = starts.map((t) => steps(game, [t]));
  // (each lane's march to the defended centre: every gate sector is the same, whichever seat stands in front of it)
  let mid = -1;
  for (const t of disk(tileAt(centre.x, centre.z), 4)) if (walkable(game, t) && (mid < 0 || distance(centerOf(t), centre) < distance(centerOf(mid), centre))) mid = t;
  const fromMid = steps(game, [mid]);
  const spawnMarch = lanes.map((l) => fromMid[l.spawn]);
  for (const [i, l] of lanes.entries()) {
    for (const [j, f] of fromStarts.entries()) if (f[l.spawn] < 0) errors.push(`${l.name}: its spawn cannot reach start ${j}`);
    const near = Math.min(...seats.map((s) => distance(s, centerOf(l.spawn))));
    if (near < BLIGHT_MAP_RULES.spawnFromStart) errors.push(`${l.name}: spawn only ${near.toFixed(1)} from a start`);
    if (spawnMarch[i] < 0) spawnMarch[i] = 1e6;
  }
  m.spawnMarch = spawnMarch;
  m.spawnSpread = +spread(spawnMarch).toFixed(3);
  if (m.spawnSpread > BLIGHT_MAP_RULES.spawnFair) errors.push(`spawn marches differ by ${Math.round(m.spawnSpread * 100)}%`);
  const gateMarch = fromStarts.map((f) => Math.min(...lanes.map((l) => (f[l.gate] < 0 ? 1e6 : f[l.gate]))));
  m.gateMarch = gateMarch;
  m.seatSpread = +spread(gateMarch).toFixed(3);
  if (seats.length > 1 && m.seatSpread > BLIGHT_MAP_RULES.seatFair) errors.push(`seat-to-gate marches differ by ${Math.round(m.seatSpread * 100)}%`);
  // ---- the wall is sealed except at the gates: close each gate's corridor and no spawn may reach a start
  const gateHex = new Uint8Array(N), gateTiles = lanes.map(() => []);
  const Rw = plan.wall;
  for (let t = 0; t < N; t++) {
    const c = centerOf(t), rr = distance(c, centre);
    if (Math.abs(rr - Rw) > 18) continue;
    for (const [i, l] of lanes.entries()) {
      const g = centerOf(l.gate), gr = distance(g, centre);
      // (lateral distance from the gate's axis, the line from the centre out through the gate)
      const ux = (g.x - centre.x) / gr, uz = (g.z - centre.z) / gr, along = (c.x - centre.x) * ux + (c.z - centre.z) * uz;
      const lat = Math.abs((c.x - centre.x) * uz - (c.z - centre.z) * ux);
      if (along > 0 && lat < 9 && Math.abs(rr - Rw) < 17) { gateHex[t] = 1; gateTiles[i].push(t); }
    }
  }
  const sealed = steps(game, lanes.map((l) => l.spawn), gateHex);
  const leaks = starts.filter((t) => sealed[t] >= 0).length;
  m.sealed = !leaks;
  if (leaks) errors.push(`the wall leaks: ${leaks} start(s) reachable from a spawn with every gate closed`);
  // ---- each gate's width: the narrowest ring of passable hexes across it (the chokepoint a line must hold)
  m.gateWidth = gateTiles.map((list) => {
    const rings = new Map();
    for (const t of list) {
      if (!walkable(game, t)) continue;
      const k = Math.round(distance(centerOf(t), centre) / 1.5);
      rings.set(k, (rings.get(k) || 0) + 1);
    }
    const near = [...rings.entries()].filter(([k]) => Math.abs(k * 1.5 - Rw) < 5).map(([, v]) => v);
    return near.length ? Math.min(...near) : 0;
  });
  for (const [i, v] of m.gateWidth.entries()) if (v < BLIGHT_MAP_RULES.gateMin || v > BLIGHT_MAP_RULES.gateMax) errors.push(`${lanes[i]?.name}: gate ${v} hexes wide`);
  // ---- no cheese: every buildable hex inside the wall can be reached by the Tide
  const fromSpawns = steps(game, lanes.map((l) => l.spawn));
  let inside = 0, cut = 0;
  for (let t = 0; t < N; t++) {
    const tr = w.terr[t];
    if (isWater(tr) || w.lake[t] || tr >= T.MOUNTAIN && tr <= T.PEAK || !walkable(game, t)) continue;
    if (distance(centerOf(t), centre) > Rw - 6) continue;
    inside++;
    if (fromSpawns[t] < 0) cut++;
  }
  m.insideHexes = inside; m.unreachableInside = cut;
  if (cut > 0) errors.push(`${cut} hexes inside the wall the Tide cannot reach`);
  // ---- the starts' buildable ground, the sites behind the wall and beyond it, the vehicles' way to every gate
  m.startBuild = seats.map((s) => {
    const ring = disk(s.tile, 6);
    let ok = 0;
    for (const t of ring) if (!isWater(w.terr[t]) && !w.lake[t] && !w.river[t] && w.terr[t] < T.HILLS && w.terr[t] !== T.MARSH) ok++;
    return +(ok / ring.length).toFixed(2);
  });
  if (m.startBuild.some((v) => v < BLIGHT_MAP_RULES.startBuild)) errors.push(`a start has too little buildable ground (${m.startBuild.join(', ')})`);
  const mains = game.sites.filter((s) => s.slots && (s.start === undefined || s.start === null));
  m.innerSites = mains.filter((s) => distance(s, centre) < Rw - 6).length;
  m.outerSites = mains.filter((s) => distance(s, centre) > Rw + 6).length;
  m.outposts = game.sites.filter((s) => !s.slots).length;
  if (m.innerSites < seats.length * BLIGHT_MAP_RULES.innerSites) errors.push(`only ${m.innerSites} expansions inside the wall`);
  // vehicles (heavy ground, roads not yet built): which gates a tank reaches from the starts without a bridge
  m.vehicleGates = lanes.filter((l) => game.nav.strategic(starts[0], l.gate, HEAVY_GROUND, false, false, 1e9)).length;
  m.riverHexes = 0; for (let t = 0; t < N; t++) if (w.river[t]) m.riverHexes++;
  m.gateRivers = gateTiles.map((list) => list.some((t) => w.river[t]) ? 1 : 0).reduce((a, b) => a + b, 0);
  if (m.vehicleGates < lanes.length) warnings.push(`vehicles reach ${m.vehicleGates} of ${lanes.length} gates without a bridge`);
  return { ok: !errors.length, errors, warnings, metrics: m };
}
