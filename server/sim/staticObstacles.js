// Static ground obstacles (fb/citywalls, 2026-12-23, user: "Have collisions on large rocks and the center area of the
// settlements, destroyed or not destroyed").
//
// Rules:
//  - Large rocks (the bedrock outcrops and the big boulders) block ground movement. The server places them
//    (placeRocks, deterministic from the seed and the terrain), saves them (persist: action.rocks) and sends them in the
//    welcome message (rocksWire); the client draws its outcrops and big boulders from this list, so every rock a unit
//    walks round is one the player sees. Small boulders and scree stay client-only decoration and never block.
//  - A rock on a hex a road was later built through no longer blocks (the road crew cleared it; the client hides it).
//  - The centre of every settlement blocks ground movement whatever its state: a base or city ruin (sites with ring
//    parcels) CENTRE_BLOCK.base round its centre (the headquarters podium, standing, razed or never built), an outpost
//    CENTRE_BLOCK.outpost (its compound). Keyed on the site's centre, never on the ruin art, so a change of ruin visual
//    does not move it. Capture still works: the capture zone (site.radius 1.35 / .91) reaches well past the block.
//  - Neither blocks sight or fire (rocks are low; a standing headquarters is a building and blocks as before).
// Cost: obstacleAt reads one short list per hex (most hexes: none); nothing per tick.
import { N, T, isWater } from './constants.js';
import { NB, disk } from './hex.js';
import { MinHeap } from './world.js';
import { TILE_X, TILE_Z, distance } from './actionNavigation.js';

export const CENTRE_BLOCK = Object.freeze({ base: .55, outpost: .42 });
// per terrain: [chance of a bedrock outcrop, chance of a big boulder] per hex (rocky ground above all)
const ROCK_CHANCE = { [T.HILLS]: [.2, .32], [T.MOUNTAIN]: [.4, .4], [T.DESERT]: [.07, .18], [T.TUNDRA]: [.07, .14], [T.ASH]: [.05, .1],
  [T.GRASS]: [0, .03], [T.PLAINS]: [0, .03], [T.FOREST]: [0, .03] };
const ROCK_FIELDS = 6;   // tile, x, z, radius (the drawn size), kind (1 outcrop, 2 big boulder), seed (0..255)
export const ROCK_BLOCK = .85;   // a rock blocks within this share of its drawn radius (its weathered skirt is walkable)

function hash(a, b, c) {
  let h = Math.imul(a ^ 0x9e3779b9, 0x85ebca6b) ^ Math.imul(b + 0x632be5ab, 0xc2b2ae35) ^ Math.imul(c + 0x27d4eb2f, 0x165667b1);
  h ^= h >>> 15; h = Math.imul(h, 0x2c1b3c6d); h ^= h >>> 12; h = Math.imul(h, 0x297a2d39); h ^= h >>> 15;
  return (h >>> 0) / 4294967296;
}

const impassable = (w, t) => t < 0 || isWater(w.terr[t]) || !!w.lake[t] || w.terr[t] === T.MOUNTAIN || w.terr[t] === T.PEAK || w.terr[t] === T.LAVA;

/**
 * The large rocks of a new match: a flat array of ROCK_FIELDS numbers per rock. Never on a road, river, lake or
 * reserved hex, nowhere near a settlement, and not in a pass (a hex with two or more impassable neighbours) unless the
 * hex is itself a mountain (nothing walks there anyway).
 * fb/citywalls2 (pacing: AI matches stopped ending with the rocks on, user: "Make pathing a priority"): also never on the
 * ways armies take (laneMask: the cheapest tank routes from every start to every site and the map's centre, a hex either
 * side), nor beside a river (bridge and ford mouths), nor in a narrow place (ROCK_NARROW or more impassable hexes within
 * two), and spaced: two rocks always leave ROCK_GAP of open ground between their blocking discs (a tank and a margin),
 * so rocks never seal a gap.
 */
export const ROCK_GAP = .8, ROCK_NARROW = 5;
export function placeRocks(game) {
  const w = game.world, out = [], seed = (game.seed | 0) || 1;
  const sites = game.sites || [];
  const lanes = laneMask(game);
  const placed = new Map();   // hex -> [x, z, blocking radius] of rocks placed there
  const spaced = (t, x, z, r) => {
    for (let d = -1; d < 6; d++) {
      const n = d < 0 ? t : NB[t * 6 + d], list = n >= 0 && placed.get(n);
      if (list) for (let i = 0; i < list.length; i += 3) if (Math.hypot(list[i] - x, list[i + 1] - z) < list[i + 2] + r + ROCK_GAP) return false;
    }
    return true;
  };
  const keep = (t, x, z, size) => { const list = placed.get(t) || []; list.push(x, z, size * ROCK_BLOCK); placed.set(t, list); };
  for (let t = 0; t < N; t++) {
    const terr = w.terr[t], chance = ROCK_CHANCE[terr];
    if (!chance || w.road[t] || w.river[t] || w.lake[t] || game.reservedTiles?.has(t)) continue;
    let walls = 0;
    for (let d = 0; d < 6; d++) if (impassable(w, NB[t * 6 + d])) walls++;
    if (walls >= 2 && terr !== T.MOUNTAIN) continue;
    if (terr !== T.MOUNTAIN) {
      if (lanes[t]) continue;
      let river = false, narrow = 0;
      for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0 && w.river[n]) river = true; }
      if (river) continue;
      for (const n of disk(t, 2)) if (impassable(w, n)) narrow++;
      if (narrow >= ROCK_NARROW) continue;
    }
    const c = { x: TILE_X[t], z: TILE_Z[t] };
    if (sites.some((s) => distance(s, c) < (s.slots ? 4.9 : 2.1))) continue;
    const h1 = hash(t, seed, 11), h2 = hash(t, seed, 12);
    let ox = null, oz = null;
    if (h1 < chance[0]) {
      const a = hash(t, seed, 13) * Math.PI * 2, r = .15 + hash(t, seed, 14) * .35, h = hash(t, seed, 15);
      ox = c.x + Math.sin(a) * r; oz = c.z + Math.cos(a) * r;
      const size = (.10 + h * .08) * (terr === T.MOUNTAIN ? 1.5 : terr === T.HILLS ? 1.2 : 1);
      if (terr === T.MOUNTAIN || spaced(t, ox, oz, size * ROCK_BLOCK)) {
        keep(t, ox, oz, size);
        out.push(t, +ox.toFixed(3), +oz.toFixed(3), +size.toFixed(3), 1, Math.floor(hash(t, seed, 16) * 256));
      } else ox = null;
    }
    if (h2 < chance[1]) {
      for (let k = 0; k < 3; k++) {
        const a = hash(t, seed, 20 + k) * Math.PI * 2, r = .1 + hash(t, seed, 23 + k) * .45;
        const x = c.x + Math.sin(a) * r, z = c.z + Math.cos(a) * r;
        if (ox != null && Math.hypot(x - ox, z - oz) < .55) continue;
        const h = hash(t, seed, 26);
        const size = (.05 + h * .09) * 2.2 * (terr === T.MOUNTAIN || terr === T.HILLS ? 1.25 : 1);
        if (terr !== T.MOUNTAIN && !spaced(t, x, z, size * ROCK_BLOCK)) continue;
        keep(t, x, z, size);
        out.push(t, +x.toFixed(3), +z.toFixed(3), +size.toFixed(3), 2, Math.floor(hash(t, seed, 27) * 256));
        break;
      }
    }
  }
  return out;
}

/**
 * fb/citywalls2: the hexes armies travel (1) at match start: from every start site, the cheapest tank-class way (coarse
 * centre costs, as the router weighs them) to every other site and to the map's centre, widened by a hex either side.
 * One Dijkstra over the map per start (a few tens of ms on the largest map), at match creation only.
 */
function laneMask(game) {
  const mask = new Uint8Array(N), nav = game.nav, def = game.defs?.UNITS?.tank;
  if (!nav || !def) return mask;
  const sites = (game.sites || []).filter((s) => s.tile >= 0), starts = sites.filter((s) => s.start !== undefined);
  const goals = sites.map((s) => s.tile);
  let ct = -1, best = Infinity;
  const cx = (Math.min(...TILE_X) + Math.max(...TILE_X)) / 2, cz = (Math.min(...TILE_Z) + Math.max(...TILE_Z)) / 2;
  for (let t = 0; t < N; t++) { const d = (TILE_X[t] - cx) ** 2 + (TILE_Z[t] - cz) ** 2; if (d < best && Number.isFinite(nav.centreCost(t, def))) { best = d; ct = t; } }
  if (ct >= 0) goals.push(ct);
  const cost = new Float64Array(N), parent = new Int32Array(N), shut = new Uint8Array(N);
  for (const s of starts) {
    cost.fill(Infinity); parent.fill(-1); shut.fill(0);
    const heap = new MinHeap();
    cost[s.tile] = 0; heap.push(s.tile, 0);
    while (heap.size) {
      const t = heap.pop(), c = cost[t];
      if (shut[t]) continue;
      shut[t] = 1;
      for (let d = 0; d < 6; d++) {
        const n = NB[t * 6 + d];
        if (n < 0 || !nav.edgeOk(t, n, def)) continue;
        const step = nav.centreCost(n, def);
        if (!Number.isFinite(step) || c + step >= cost[n]) continue;
        cost[n] = c + step; parent[n] = t; heap.push(n, c + step);
      }
    }
    for (const g of goals) for (let t = g, k = 0; t >= 0 && k < N; t = parent[t], k++) {
      mask[t] = 1;
      for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) mask[n] = 1; }
      if (t === s.tile) break;
    }
  }
  return mask;
}

/** The rocks for the welcome message: [tile, x*1000, z*1000, size*1000, kind*256 + seed] per rock, as plain numbers. */
export function rocksWire(game) {
  const r = game.rocks;
  if (!r?.length) return [];
  const out = new Array((r.length / ROCK_FIELDS) * 5);
  for (let i = 0, k = 0; i < r.length; i += ROCK_FIELDS) {
    out[k++] = r[i]; out[k++] = Math.round(r[i + 1] * 1000); out[k++] = Math.round(r[i + 2] * 1000);
    out[k++] = Math.round(r[i + 3] * 1000); out[k++] = r[i + 4] * 256 + r[i + 5];
  }
  return out;
}

/**
 * The per-hex static obstacle lists (rebuilt when the sites or the rocks change identity): start[t]..start[t+1] index
 * entries of data, four numbers each (x, z, blocking radius, and the rock's own hex; for a settlement centre -2 - its index
 * in game.sites; the disc always blocks, fb/citywalls3).
 * Test an entry with staticBlocks.
 */
export function staticObstacles(game) {
  let S = game.staticObs;
  if (S && S.sites === game.sites && S.rocks === game.rocks) return S;
  const entries = [];
  // five numbers an entry while building: x, z, radius, the hex it is registered round, the hex whose road clears it
  const sites = game.sites || [];
  for (let i = 0; i < sites.length; i++) { const s = sites[i]; if (s.tile >= 0) entries.push(s.x, s.z, s.slots ? CENTRE_BLOCK.base : CENTRE_BLOCK.outpost, s.tile, -2 - i); }
  const r = game.rocks || [];
  for (let i = 0; i < r.length; i += ROCK_FIELDS) entries.push(r[i + 1], r[i + 2], r[i + 3] * ROCK_BLOCK, r[i], r[i]);
  const count = new Int32Array(N + 1);
  const tilesOf = (t) => { const list = [t]; for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) list.push(n); } return list; };
  for (let e = 0; e < entries.length; e += 5) for (const t of tilesOf(entries[e + 3])) count[t + 1]++;
  for (let t = 0; t < N; t++) count[t + 1] += count[t];
  const data = new Float64Array(count[N] * 4), fill = count.slice(0, N);
  for (let e = 0; e < entries.length; e += 5) for (const t of tilesOf(entries[e + 3])) {
    const k = fill[t]++ * 4;
    data[k] = entries[e]; data[k + 1] = entries[e + 1]; data[k + 2] = entries[e + 2]; data[k + 3] = entries[e + 4];
  }
  S = game.staticObs = { sites: game.sites, rocks: game.rocks, start: count, data };
  return S;
}

/**
 * Whether static entry `own` (data[k + 3]) blocks now: a rock unless a road was built through its hex since; a settlement
 * centre always (fb/citywalls3: before, the disc stood aside while the headquarters stood, and its footprint blocked).
 */
export function staticBlocks(game, road, own) {
  // fb/citywalls3: a settlement centre's disc blocks while its headquarters stands too. The headquarters' footprint
  // has gaps between its wall blocks: routes threaded vehicles into the courtyard, guard squads stood in it, and the
  // way out was narrower than the way in for a hull (the largest share of base-court stuck episodes in the path probe).
  return own >= 0 ? !road[own] : true;
}
