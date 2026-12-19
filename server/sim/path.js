// Server-side navigation: per-movement-class step costs, A*, shared flow fields for
// large groups, and road routing. Clients never path-find.
import { knownSets } from './tacticalOccupancy.js';
import { N, W, H, T, MOVE, UNITS, TERRAIN, isWater } from './constants.js';
import { NB, dist, dqWrap, inBounds, idx, hexLine } from './hex.js';
import { MinHeap } from './world.js';
import { riverSize } from './roads.js';
import { scarCost } from './battlefield.js';

const gScore = new Float32Array(N);
const came = new Int32Array(N);
const stamp = new Int32Array(N);
const closed = new Int32Array(N);
let gen = 0;

// Cost of stepping a -> b for a unit type of a civ (Infinity if not allowed).
export function stepCost(game, civ, a, b, unitType, avoid) {
  const w = game.world;
  const def = UNITS[unitType] || UNITS.militia;
  const mc = MOVE[def.move];
  const own = w.owner[b];
  if (own >= 0 && own !== civ.id && w.owner[a] !== own && !game.canEnter(civ.id, own)) return Infinity;
  if (mc.air) return w.terr[b] === T.LAVA ? 1.5 : 1;
  const tb = w.terr[b], ta = w.terr[a];
  // a bridge over shallow water carries the units its class allows (checked before the sea rules)
  if (isWater(tb) || isWater(ta)) {
    const be = game.roads.usable(a, b);
    if (be) {
      if (mc.heavy && be.type < 2) return Infinity;
      return mc.road[be.type] * (be.cond < 50 ? 1.6 : 1) + (avoid && avoid.has(b) ? 6 : 0);
    }
  }
  if (isWater(tb)) {
    if (!civ.techs.has('seafaring')) return Infinity;
    if (!isWater(ta)) {
      // embark only at own ports: a shore port (older rules) or a port on the water hex entered
      const usable = (pb) => pb && pb.type === 'port' && pb.owner === civ.id && (pb.state === 'operational' || pb.state === 'damaged');
      if (!usable(game.buildingAtTile(a)) && !usable(game.buildingAtTile(b))) return Infinity;
    }
    return tb === T.DEEP ? 0.6 : 0.7;
  }
  const base = mc.terrain[tb];
  if (!Number.isFinite(base)) return Infinity;
  let c;
  // a road edge needs a road on both hexes (w.road is the best road class at each hex)
  const edge = w.road[a] && w.road[b] ? game.roads.usable(a, b) : null;
  const riverHere = w.river[b] || (w.river[a] && !isWater(ta));
  if (edge && !(mc.heavy && riverHere && edge.type < 2)) {
    c = mc.road[edge.type] * (edge.cond < 50 ? 1.6 : 1);
    if (game.craters && (game.craters.size || game.wrecks.size)) c += scarCost(game, b, def.move);
  } else {
    c = offRoad(game, b, def.move, base);
    if (w.river[b]) {
      const major = riverSize(w, b) >= 2;
      const f = w.river[a] ? (major ? mc.majorFord : mc.ford) * 0.4 : (major ? mc.majorFord : mc.ford);
      if (!Number.isFinite(f)) return Infinity;
      c += f;
    }
  }
  if (avoid && avoid.has(b)) c += 6;
  return c;
}

// Off-road cost of entering a hex (terrain x weather + battlefield scars), memoised per movement
// class for the current tick (and weather/navigation state). It derives only from the game's
// state and the order of work within the tick, which a restored game repeats exactly.
const MOVE_CLASSES = Object.keys(MOVE);
const offMemo = MOVE_CLASSES.map(() => ({ val: new Float32Array(N), stamp: new Int32Array(N) }));
let memoGame = null, memoKey = '', memoEpoch = 1;
function offRoad(game, b, moveClass, base) {
  const key = `${game.tickN}:${game.weather ? game.weather.ver : 0}:${game.navVersion}`;
  if (memoGame !== game || memoKey !== key) { memoGame = game; memoKey = key; memoEpoch++; }
  const m = offMemo[MOVE_CLASSES.indexOf(moveClass)];
  if (m.stamp[b] === memoEpoch) return m.val[b];
  let c = base * (game.weather ? game.weather.moveMul(b) : 1);   // rain and snow slow off-road ground (capped)
  if (game.craters && (game.craters.size || game.wrecks.size)) c += scarCost(game, b, moveClass);
  if (game.fireMask?.[b]) c *= moveClass === 'infantry' ? 4 : 2;   // R5: keep out of a burning forest (wildfire.js)
  m.stamp[b] = memoEpoch; m.val[b] = c;
  return c;
}

// Per-tick search budget shared by every unit (large battles: hundreds of units re-path at once).
// Each search may expand at most what is left this tick (never fewer than a short local search),
// and identical searches in the same tick share one result.
export const PATH_BUDGET = 15000;
const pathCache = new Map();
let cacheTick = -1;
export function findPath(game, civ, start, goal, unitType, maxNodes = 24000, avoid = null) {
  if (start === goal) return [];
  const tick = game?.tickN ?? 0;
  if (tick !== cacheTick) { cacheTick = tick; pathCache.clear(); if (game) game.pathBudget = PATH_BUDGET; }
  const cls = (UNITS[unitType] || UNITS.militia).move;
  // sharing results is only safe while the world cannot change between searches: the unit step
  const key = avoid || !game?.pathCacheOn ? null : `${civ ? civ.id : -1}:${cls}:${start}:${goal}:${maxNodes}`;
  if (key && pathCache.has(key)) { const hit = pathCache.get(key); return hit ? Object.assign(hit.slice(), { partial: hit.partial }) : null; }
  // inside the unit step, a search over this tick's budget is deferred: the unit stands this tick
  // and retries first thing next tick (never a truncated route that would stop it short)
  if (game?.pathCacheOn && game.pathBudget <= 0) return Object.assign([], { deferred: true, goal, max: maxNodes });
  if (game && game.pathBudget != null) maxNodes = Math.min(maxNodes, Math.max(200, game.pathBudget));
  const result = search(game, civ, start, goal, unitType, maxNodes, avoid);
  if (key) pathCache.set(key, result ? Object.assign(result.slice(), { partial: result.partial }) : null);
  return result;
}

function search(game, civ, start, goal, unitType, maxNodes, avoid) {
  gen++;
  const heap = new MinHeap();
  stamp[start] = gen; gScore[start] = 0; came[start] = -1;
  heap.push(start, 0);
  let expanded = 0, best = start, bestH = dist(start, goal);
  const air = MOVE[(UNITS[unitType] || UNITS.militia).move].air;
  const hw = air ? 1 : 0.9;            // a firm bias toward the goal keeps searches narrow (near-optimal routes)
  // what this empire can see of enemy lines: held hexes are closed (except an attack's goal),
  // controlled ground costs more, so routes go around a front instead of into it
  const known = air || !civ || !civ.visible ? null : knownSets(game, civ);
  const mask = known && known.occ.size ? known.mask : null;
  while (heap.size) {
    const cur = heap.pop();
    if (closed[cur] === gen) continue;
    closed[cur] = gen;
    if (cur === goal) { best = cur; break; }
    const h = dist(cur, goal);
    if (h < bestH) { bestH = h; best = cur; }
    if (++expanded > maxNodes) break;
    if (game && game.pathBudget != null) game.pathBudget--;
    for (let d = 0; d < 6; d++) {
      const n = NB[cur * 6 + d]; if (n < 0 || closed[n] === gen) continue;
      let c = stepCost(game, civ, cur, n, unitType, avoid);
      if (!Number.isFinite(c)) continue;
      if (mask) {
        const m = mask[n];
        if (m) {
          if ((m & 1) && n !== goal) continue;
          if (m & 2) c += (mask[cur] & 2) ? 6 : 1.5;
        }
      }
      const ng = gScore[cur] + c;
      if (stamp[n] !== gen || ng < gScore[n]) {
        stamp[n] = gen; gScore[n] = ng; came[n] = cur;
        heap.push(n, ng + dist(n, goal) * hw);
      }
    }
  }
  const path = [];
  let c = best;
  if (stamp[c] !== gen) return null;
  while (c !== start && c >= 0) { path.push(c); c = came[c]; }
  path.reverse();
  if (!path.length) return null;
  if (best !== goal) path.partial = true; // goal unreachable: this only gets as close as possible
  return path;
}

// ---------------------------------------------------------------- flow fields
// One Dijkstra from the goal serves every unit of the same movement class heading there. It is
// incremental: it settles hexes outward from the goal only until the hex asked about is settled,
// and resumes from there when a farther unit asks, so a field costs what the group needs rather
// than the whole map (and a navigation change rebuilds only that much).
const fieldCache = new Map();
export function flowField(game, civ, goal, unitType, need = -1) {
  const cls = (UNITS[unitType] || UNITS.militia).move;
  const k = `${game.id}:${civ.id}:${cls}:${goal}:${game.navVersion}`;
  let e = fieldCache.get(k);
  if (!e) {
    e = { field: new Float32Array(N).fill(Infinity), done: new Uint8Array(N), order: new Int32Array(N), count: 0, heap: new MinHeap(), used: game.time };
    e.field[goal] = 0; e.heap.push(goal, 0); e.field.done = e.done;
    fieldCache.set(k, e);
    if (fieldCache.size > 48) {
      const old = [...fieldCache.entries()].sort((a, b) => a[1].used - b[1].used).slice(0, 16);
      for (const [kk] of old) fieldCache.delete(kk);
    }
  }
  e.used = game.time;
  const { field, done, heap } = e;
  // Settle until `need` (and its neighbours closer to the goal) are final; -1 settles everything.
  // Hexes always settle in the same order however the work is split, so values and the settle
  // index are exact whatever was settled before (a restored game behaves identically). A hex
  // that does not settle within a bound set by its distance from the goal is treated as not
  // reachable through the field (the unit routes itself): an unreachable unit never floods the map.
  const limit = need < 0 ? Infinity : Math.min(N, Math.max(2500, 10 * dist(goal, need) ** 2));
  while (heap.size && (need < 0 || !done[need]) && e.count < limit) {
    const cur = heap.pop();
    if (done[cur]) continue; done[cur] = 1; e.order[cur] = ++e.count;
    for (let d = 0; d < 6; d++) {
      const n = NB[cur * 6 + d]; if (n < 0 || done[n]) continue;
      const c = stepCost(game, civ, n, cur, unitType);    // reversed: cost to move n -> cur
      if (!Number.isFinite(c)) continue;
      const nv = field[cur] + c;
      if (nv < field[n]) { field[n] = nv; heap.push(n, nv); }
    }
  }
  field.reach = (t) => done[t] === 1 && e.order[t] <= Math.min(N, Math.max(2500, 10 * dist(goal, t) ** 2));
  return field;
}

// Formation slots around a goal: front rank melee/armor, then ranged, then artillery, then support.
export function formationSlots(game, civ, units, goal, shape = 'line', line = null) {
  const w = game.world;
  const role = (u) => { const d = UNITS[u.type]; if (d.civilian || d.cat === 'support') return 3; if (d.cat === 'artillery') return 2; if (d.range >= 2 && d.cat === 'infantry') return 1; return 0; };
  const sorted = units.slice().sort((a, b) => role(a) - role(b) || a.id - b.id);
  // facing: from the group's centre toward the goal
  let cx = 0, cy = 0;
  // positions are unwrapped around the goal so a formation straddling the seam stays whole
  const gq = goal % W;
  const pos = (t) => { const q = gq + dqWrap(gq, t % W); return [Math.sqrt(3) * (q + 0.5 * (((t / W) | 0) & 1)), 1.5 * ((t / W) | 0)]; };
  for (const u of units) { const [x, y] = pos(u.tile); cx += x; cy += y; }
  cx /= units.length; cy /= units.length;
  let [gx, gy] = pos(goal);
  let fx = gx - cx, fy = gy - cy; const fl = Math.hypot(fx, fy) || 1; fx /= fl; fy /= fl;
  let rx = -fy, ry = fx;
  let width = shape === 'column' ? 1 : Math.max(2, Math.ceil(Math.sqrt(units.length * 2)));
  let spacing = 1.75;
  if (line) {
    // a dragged battle line: its length sets the frontage, its direction the facing
    const [ax, ay] = pos(line[0]), [bx, by] = pos(line[1]);
    const lx = bx - ax, ly = by - ay, ll = Math.hypot(lx, ly) || 1;
    rx = lx / ll; ry = ly / ll; fx = ry; fy = -rx;              // facing: the drag direction turned left
    gx = (ax + bx) / 2; gy = (ay + by) / 2;
    width = Math.max(1, Math.min(units.length, Math.round(ll / 1.75) + 1));
    spacing = width > 1 ? Math.max(1.75, ll / (width - 1)) : 1.75;
  }
  const taken = new Set();
  const slots = new Map();
  const near = (x, y) => {
    let best = -1, bd = Infinity;
    const r0 = Math.round(y / 1.5);
    for (let r = r0 - 2; r <= r0 + 2; r++) {
      if (r < 0 || r >= H) continue;
      const q0 = Math.round(x / Math.sqrt(3) - 0.5 * (r & 1));
      for (let q = q0 - 2; q <= q0 + 2; q++) {
        if (!inBounds(q, r)) continue;
        const t = idx(q, r); if (taken.has(t)) continue;
        const ter = w.terr[t]; if (isWater(ter) || !Number.isFinite(TERRAIN[ter].move)) continue;
        const [px, py] = pos(t); const d = (px - x) ** 2 + (py - y) ** 2;
        if (d < bd) { bd = d; best = t; }
      }
    }
    return best;
  };
  sorted.forEach((u, i) => {
    const rank = Math.floor(i / width), file = i % width;
    const off = (file - (width - 1) / 2) * spacing;
    const x = gx + rx * off - fx * rank * 1.6, y = gy + ry * off - fy * rank * 1.6;
    let t = UNITS[u.type].air ? goal : near(x, y);
    if (t < 0) t = goal;
    taken.add(t); slots.set(u.id, t);
  });
  return slots;
}

// Auto road routing for a road class: prefers existing roads, gentle terrain, avoids rivers unless bridgeable.
// A drawn road follows the player's stroke: the hexes drawn (gaps filled, jitter loops removed);
// only a blocked step (water, peaks, foreign land) is replaced by a short local detour that
// rejoins the stroke a few hexes later. Steps that cannot be repaired stay in the plan, so the
// preview shows exactly where and why.
export function followStroke(game, civ, points, type = 1) {
  const raw = [];
  for (const t of points) {
    if (!(t >= 0 && t < game.world.terr.length)) continue;
    if (raw.length && raw[raw.length - 1] === t) continue;
    if (raw.length) {
      const line = hexLine(raw[raw.length - 1], t);
      for (let i = 1; i < line.length; i++) raw.push(line[i]);
    } else raw.push(t);
  }
  // remove loops: a hex visited twice cuts the wiggle between the two visits
  const path = [];
  const at = new Map();
  for (const t of raw) {
    if (at.has(t)) { const i = at.get(t); for (const x of path.splice(i + 1)) at.delete(x); continue; }
    at.set(t, path.length); path.push(t);
  }
  if (path.length < 2) return path;
  const out = [path[0]];
  let i = 0;
  while (i < path.length - 1) {
    const a = out[out.length - 1], b = path[i + 1];
    const why = game.roads.validateSegment(game, civ, a, b, type);
    if (!why || why === 'already built') { out.push(b); i++; continue; }
    let repaired = false;
    for (let j = i + 2; j < Math.min(path.length, i + 7) && !repaired; j++) {
      const detour = findRoadRoute(game, civ, a, path[j], type, 500);
      if (detour && detour.length <= (j - i) * 2 + 3) { out.push(...detour.slice(1)); i = j; repaired = true; }
    }
    if (!repaired) { out.push(b); i++; }
  }
  return out;
}

export function findRoadRoute(game, civ, a, b, type = 1, maxNodes = 20000) {
  gen++;
  const w = game.world, roads = game.roads;
  const heap = new MinHeap();
  stamp[a] = gen; gScore[a] = 0; came[a] = -1; heap.push(a, 0);
  let found = false, expanded = 0;
  while (heap.size) {
    const cur = heap.pop();
    if (closed[cur] === gen) continue;
    closed[cur] = gen;
    if (cur === b) { found = true; break; }
    if (++expanded > maxNodes) break;
    for (let d = 0; d < 6; d++) {
      const n = NB[cur * 6 + d]; if (n < 0 || closed[n] === gen) continue;
      const why = roads.validateSegment(game, civ, cur, n, type);
      if (why && why !== 'already built') continue;
      const t = w.terr[n];
      let c = why === 'already built' ? 0.2 : TERRAIN[t].move + (w.river[n] ? 3 : 0);
      if (roads.usable(cur, n)) c = Math.min(c, 0.3);
      const ng = gScore[cur] + c;
      if (stamp[n] !== gen || ng < gScore[n]) { stamp[n] = gen; gScore[n] = ng; came[n] = cur; heap.push(n, ng + dist(n, b) * 0.3); }
    }
  }
  if (!found) return null;
  const out = []; let c = b;
  while (c >= 0) { out.push(c); c = came[c]; }
  return out.reverse();
}

// Standardized movement failure reasons: every order that cannot be carried out says why, the same
// way for players, the AI and diagnostics. Index = wire code.
export const PATH_FAIL_CODES = ['no_route', 'partial', 'terrain', 'border', 'contact', 'congestion', 'deadlock'];
export const PATH_FAIL = {
  no_route: 'no passable route to the destination',
  partial: 'the destination cannot be reached: stopping at the closest reachable point',
  terrain: 'the route became impassable (terrain, a destroyed bridge or a closed pass)',
  border: 'the route crosses borders that are closed to us',
  contact: 'enemy troops block the way',
  congestion: 'the route is jammed with traffic',
  deadlock: 'units were blocking each other (cleared by letting them pass)',
};
export function pathFail(g, u, code) { u.pathFail = { code, at: g.time }; if (g.stats) g.stats.pathFail = (g.stats.pathFail || 0) + 1; }

