import { DT, N } from './constants.js';
import { NB } from './hex.js';
import { hash2 } from './rng.js';
import { ACTION_UNITS, ACTION_BUILDINGS } from './actionDefinitions.js';
import { centerOf, distance, HEAVY_GROUND, LIGHT_GROUND, structureOnSegment, tileAt } from './actionNavigation.js';
import { moveGroup, stopUnit } from './actionOrders.js';
import { emit } from './combat.js';
import { applyTerrain, engineerStep as baseEngineers } from './actionEngineers.js';
import { BRIDGE_BY_ID, bridgeOf, bridgeSegment, crossingAt, edgePrice, edgeServes, qualityOf, roadLevel } from './infrastructure.js';   // fb/infra

// Supply caches on the map (game.materialCaches: the name predates energy caches, which share the map since
// 2026-11-19). A record: { id, x, z, tile, resource: 'materials' | 'energy', amount (left), max, active, replenishes,
// respawnAt, collectedBy, spawned, work: { [owner]: progress } }.
// 2026-11-19 (user: "Picking up supplies on the map takes 1 second per 5 supplies per unit. The same goes for power
// supplies"): collection is gradual. Every living ground unit within reach of an active cache adds CACHE_COLLECT.rate
// supplies a second to its owner's progress there; each whole CACHE_COLLECT.chunk is moved from the cache to the
// owner's stockpile (a 50 cache: one unit 10 s, two units 5 s). An owner with no unit at the cache in a tick loses its
// unfinished chunk (stepping away stops collection); what is left stays on the map for anyone to finish.
export const CACHE_COLLECT = { rate: 5, chunk: 5, reach: .5 };
// 2026-11-19 (user: "The game needs power supplies to generate on the map"): energy caches appear over time on neutral,
// walkable ground away from bases, at most `cap(players)` at once. Placement draws from game.rng (deterministic, saved);
// the schedule (game.energyCacheAt) is saved with the match (persist.js).
export const ENERGY_CACHES = {
  first: 60, every: 70, jitter: 20,          // first spawn at 60 s, then every 70-90 s
  amounts: [30, 35, 40, 45, 50],             // energy per cache (a generator makes 65 a minute)
  cap: (players) => Math.min(6, players + 1),
  baseGap: 7, outpostGap: 3, cacheGap: 3,    // clearance from base sites, other sites and other caches (world units)
  tries: 24,
  placed: 60,                                // a map-builder power supply (sketch poi 'power'), restocking
};

export function seedMaterialCaches(game) {
  const add = (site, index, amount, radius, replenishes = false) => {
    const angle = hash2(site.tile, index, game.seed + 1783) * Math.PI * 2;
    const point = game.nav.nearest({ x: site.x + Math.sin(angle) * radius, z: site.z + Math.cos(angle) * radius }, LIGHT_GROUND, 1.1);
    if (!point || [...game.materialCaches.values()].some((c) => distance(c, point) < .8)) return;
    const id = game.id_();
    game.materialCaches.set(id, { id, ...point, tile: tileAt(point.x, point.z), resource: 'materials', amount, max: amount, active: true, replenishes, respawnAt: 0, collectedBy: -1 });
  };
  // Ticket 4: a custom map may turn the generated supply caches off (sketchMaps gen.caches) and place its own
  if (game.mapGen?.caches !== false) for (const site of game.sites.filter((s) => s.slots)) {
    if (site.start !== undefined) { add(site, 0, 55, 3.2); add(site, 1, 55, 4.4); add(site, 2, 110, 6.1); }
    // a farmstead (a custom map's farm ruins) keeps a restocking cache like the industrial and military ruins
    else { add(site, 3, 110, 2.9); if (site.kind === 'industrial' || site.kind === 'military' || site.kind === 'farm') add(site, 4, 55, 3.6, true); }
  }
  // the caches the map builder placed (sketch pois 'cache' / 'power'): fixed, restocking 3 minutes after they empty
  for (const p of game.manualCaches || []) {
    const point = game.nav.nearest(p, LIGHT_GROUND, 1.6);
    if (!point || [...game.materialCaches.values()].some((c) => distance(c, point) < .8)) continue;
    const id = game.id_(), energy = p.kind === 'power', amount = energy ? ENERGY_CACHES.placed : 110;
    game.materialCaches.set(id, { id, ...point, tile: tileAt(point.x, point.z), resource: energy ? 'energy' : 'materials', amount, max: amount, active: true, replenishes: true, respawnAt: 0, collectedBy: -1 });
  }
  game.energyCacheAt = game.time + ENERGY_CACHES.first;
}

const resourceOf = (c) => c.resource || 'materials';
const maxOf = (c) => c.max || c.amount;

export function visibleCaches(game, civ, god = false) {
  const result = [];
  for (const c of game.materialCaches.values()) {
    if (god || civ.visible[c.tile]) {
      if (!c.active) { civ.cacheIntel.delete(c.id); continue; }
      const record = { id: c.id, tile: c.tile, x: c.x, z: c.z, resource: resourceOf(c), amount: c.amount, max: maxOf(c), memory: false, replenishes: c.replenishes };
      civ.cacheIntel.set(c.id, record);
      // units collecting there now (live only, never remembered)
      result.push(c.collectors ? { ...record, collecting: c.collectors } : record);
    } else if (civ.cacheIntel.has(c.id)) result.push({ ...civ.cacheIntel.get(c.id), memory: true });
  }
  return result;
}

export function collectOrder(game, civ, ids, cache, queue) {
  const c = game.materialCaches.get(cache);
  const name = resourceOf(c || {}) === 'energy' ? 'Energy' : 'Materials';
  if (!c?.active || !civ.visible[c.tile]) return { error: `Choose a currently visible ${name} cache.` };
  const group = ids.filter((u) => !ACTION_UNITS[u.type].air);
  if (!group.length) return { error: `Mobile ground units collect ${name}. Aircraft cannot collect ground caches.` };
  return moveGroup(game, group, c, { mode: 'move', exact: true, queue });
}

/** Ground units of living civs close enough to collect from cache c, in a fixed order. */
function collectorsAt(game, c) {
  const reach = CACHE_COLLECT.reach;
  const near = game.movers.query(c.x, c.z, reach + .3, []).filter((u) => u.hp > 0 && !u.inside && !ACTION_UNITS[u.type].air &&
    game.civs[u.owner]?.alive && distance(c, u) <= reach + u.radius);
  return near.sort((a, b) => a.id - b.id);
}

function cacheStep(game, dt) {
  for (const c of [...game.materialCaches.values()]) {
    if (!c.active) {
      if (!c.replenishes || game.time < c.respawnAt) continue;
      // Supply drops never appear beneath a waiting army.
      if (game.movers.query(c.x, c.z, 1.5, []).some((u) => u.hp > 0)) { c.respawnAt = game.time + 12; continue; }
      c.active = true; c.amount = maxOf(c); continue;
    }
    const near = collectorsAt(game, c);
    c.collectors = near.length;
    if (!near.length) { if (c.work) c.work = null; continue; }
    // progress per owner present; an owner who left loses its unfinished chunk
    const count = new Map();
    for (const u of near) count.set(u.owner, (count.get(u.owner) || 0) + 1);
    const work = {};
    for (const [owner, n] of [...count].sort((a, b) => a[0] - b[0])) work[owner] = (c.work?.[owner] || 0) + CACHE_COLLECT.rate * n * dt;
    c.work = work;
    for (const owner of Object.keys(work).map(Number).sort((a, b) => a - b)) {
      while (c.amount > 0 && work[owner] >= Math.min(CACHE_COLLECT.chunk, c.amount) - 1e-9) {
        const take = Math.min(CACHE_COLLECT.chunk, c.amount);
        work[owner] -= take; c.amount -= take;
        const civ = game.civs[owner], res = resourceOf(c);
        civ.res[res] = (civ.res[res] || 0) + take * (civ.income ?? 1);   // Ticket 4: the player's resource multiplier
        const unit = near.find((u) => u.owner === owner);
        emit(game, { k: 'pickup', a: c.tile, ax: c.x, az: c.z, ow: owner, s: unit.id, cache: c.id, amount: take, resource: res,
          ...(c.amount <= 0 && { o: 'empty' }) });
      }
    }
    if (c.amount > 0) continue;
    // emptied: a replenishing site restocks later; a spawned energy cache leaves the map
    const last = near[near.length - 1];
    c.active = false; c.collectedBy = last.owner; c.respawnAt = c.replenishes ? game.time + 180 : 0; c.work = null; c.collectors = 0;
    for (const civ of game.civs) civ.cacheIntel?.delete(c.id);
    if (c.spawned) game.materialCaches.delete(c.id);
  }
  energyCacheSpawn(game);
}

/** A neutral, walkable spot away from bases, reachable on foot from a living player's start, or null. */
function energyCacheSpot(game) {
  const E = ENERGY_CACHES, w = game.world;
  const starts = game.civs.filter((civ) => civ.alive && game.sites[civ.id]).map((civ) => game.nav.componentOf(game.sites[civ.id].tile, LIGHT_GROUND));
  for (let k = 0; k < E.tries; k++) {
    const t = Math.floor(game.rng() * N), jx = game.rng() - .5, jz = game.rng() - .5;
    if (w.owner[t] >= 0) continue;
    const centre = centerOf(t);
    const point = game.nav.nearest({ x: centre.x + jx * .6, z: centre.z + jz * .6 }, LIGHT_GROUND, .5);
    if (!point) continue;
    const tile = tileAt(point.x, point.z);
    if (tile < 0 || w.owner[tile] >= 0) continue;
    if (game.sites.some((s) => distance(s, point) < (s.slots ? E.baseGap : E.outpostGap))) continue;
    if ([...game.materialCaches.values()].some((c) => distance(c, point) < E.cacheGap)) continue;
    const comp = game.nav.componentOf(tile, LIGHT_GROUND);
    if (comp >= 0 && starts.length && !starts.includes(comp)) continue;
    return { x: point.x, z: point.z, tile };
  }
  return null;
}

function energyCacheSpawn(game) {
  const E = ENERGY_CACHES;
  game.energyCacheAt ??= game.time + E.first;   // a save from before energy caches starts its schedule now
  if (game.time < game.energyCacheAt) return;
  // Ticket 4: a custom map's power supply setting (sketchMaps gen.power: 0 none, 0.5 few, 1 standard, 2 many) scales
  // how often they appear and how many may lie on the map at once
  const scale = game.mapGen?.power ?? 1;
  if (!(scale > 0)) { game.energyCacheAt = game.time + E.every; return; }
  game.energyCacheAt = game.time + (E.every + game.rng() * E.jitter) / scale;
  const players = game.civs.filter((civ) => civ.alive && !civ.isRebel).length;
  let active = 0;
  for (const c of game.materialCaches.values()) if (c.spawned && c.active) active++;
  if (active >= Math.max(1, Math.round(E.cap(players) * scale))) return;
  const spot = energyCacheSpot(game);
  if (!spot) return;
  const amount = E.amounts[Math.floor(game.rng() * E.amounts.length)];
  const id = game.id_();
  game.materialCaches.set(id, { id, ...spot, resource: 'energy', amount, max: amount, active: true, replenishes: false, respawnAt: 0, collectedBy: -1, spawned: true });
}

// Player-controlled engineers from older saves keep their former support behaviour; base engineers
// (u.auto) are driven by actionEngineers.js.
function engineerStep(game, dt) {
  for (const u of game.units.values()) {
    if (u.type !== 'engineer' || u.auto) continue;
    u.assisting = false;
    if (game.time - u.lastCombat < 4 || u.attack || u.orders.length || u.mode === 'assault') {
      if (u.supportTask && u.goal && !u.attack && !u.orders.length) { stopUnit(game, u); u.mode = 'guard'; }
      u.supportTask = null; continue;
    }
    let target = u.supportTask ? game.units.get(u.supportTask) || game.buildings.get(u.supportTask) : null;
    const eligible = (v) => v.id !== u.id && v.hp > 0 && game.allied(u.owner, v.owner) &&
      (v.isUnit ? ['tracked', 'wheeled'].includes(ACTION_UNITS[v.type].move) && game.time - v.lastCombat > 4 && v.hp < v.maxHp : !v.done || v.hp < v.maxHp);
    if (!target || !eligible(target) || distance(u, target) > 7) { target = null; u.supportTask = null; }
    if (!target && !u.goal && game.time >= (u.supportBlockedUntil || 0) && ['guard', 'hold', 'defend', 'move'].includes(u.mode)) {
      const options = game.targets.query(u.x, u.z, 5.5, []).filter((v) => eligible(v) && game.sees(game.civs[u.owner], v) && (u.mode !== 'hold' || distance(u, v) <= v.radius + .70));
      options.sort((a, b) => distance(u, a) - distance(u, b) + (a.done === false ? -.6 : 0) - (b.done === false ? -.6 : 0) || a.id - b.id);
      target = options[0]; if (target) { u.supportTask = target.id; u.supportAt = game.time; }
    }
    if (!target) continue;
    const reach = target.radius + .70;
    if (distance(u, target) <= reach) {
      if (u.goal) { stopUnit(game, u); u.mode = 'guard'; }
      u.assisting = true;
      if (target.done !== false) target.hp = Math.min(target.maxHp, target.hp + dt * (target.isUnit ? 4.5 : 13));
      continue;
    }
    if (game.time - u.supportAt > 18) {
      stopUnit(game, u); u.mode = 'guard'; u.supportTask = null; u.supportBlockedUntil = game.time + 5; continue;
    }
    if (u.mode === 'hold' || u.goal) continue;
    const angle = Math.atan2(u.x - target.x, u.z - target.z);
    const point = game.nav.nearest({ x: target.x + Math.sin(angle) * reach * .85, z: target.z + Math.cos(angle) * reach * .85 }, ACTION_UNITS.engineer, .5);
    if (point) moveGroup(game, [u], point, { mode: 'move' });
  }
}

// W2: player roads stay out of base foundations. An edge whose segment passes within ROAD_FOUNDATION of any base
// site's centre would cross the building ring's pads; the automatic hub spokes (connectSiteRoads) already run
// straight to the centre, and the client hides street geometry within 3.6 of a base.
export const ROAD_FOUNDATION = 2.7;
function crossesFoundation(game, a, b) {
  const p = centerOf(a), q = centerOf(b);
  return game.sites.find((s) => s.slots && [0, .25, .5, .75, 1].some((t) =>
    distance(s, { x: p.x + (q.x - p.x) * t, z: p.z + (q.z - p.z) * t }) < ROAD_FOUNDATION)) || null;
}

// Why a road edge was skipped (2026-11-17: a stroke builds every edge it can and skips the rest, like the
// terrain brush; the order is refused only when no edge remains). Codes match the earlier whole-stroke refusals.
const ROAD_SKIP = {
  route: 'No suitable road or bridge route connects those locations.',
  hidden: 'Scout the road route so its construction sites are currently visible.',
  territory: "Roads go on your own territory or neutral ground, never through another player's territory.",
  hostile: 'Road construction cannot enter an active hostile headquarters compound.',
  foundation: 'Roads cannot be built through a base foundation; the base links its own roads to the hub.',
  blocked: 'The road route runs through a structure: draw it around the structure.',
};

/**
 * Command `roadBuild`: lay a paved road along a drawn stroke. Every edge of the route that can be built is
 * kept; edges that cannot (not visible, outside your territory, in a base foundation, through a building, a
 * hostile compound) are skipped and listed in `skipped` ({ from, to, why }). Refused only when nothing remains.
 */
export function roadBuild(game, civ, points, preview = false, opts = {}) {
  // fb/infra: the Infrastructure tool's road quality and bridge type (defaults: paved road, girder bridge, as before)
  const quality = qualityOf(opts.quality), bridgeKind = bridgeOf(opts.bridge);
  const w = game.world;
  // a one-click crossing (bridge mode): the shortest way across the river nearest the point, bank to bank
  if (opts.crossing && points.length >= 1) {
    const across = crossingAt(w, NB, tileAt, centerOf, points[points.length - 1], 5);
    if (!across) return { error: 'No river crossing there: click on a river, or draw the bridge from bank to bank.', code: 'crossing' };
    points = across.map(centerOf);
  }
  if (points.length < 2) return { error: 'Draw a road between two known locations.' };
  // snapping: an end within one hex of an existing road joins it (the stroke starts or ends on the road hex)
  // (a one-click crossing's ends are its banks already: never snapped, or a bank beside a bridge would move onto it)
  if (opts.snap !== false && !opts.crossing) {
    for (const k of [0, points.length - 1]) {
      const t = tileAt(points[k].x, points[k].z);
      if (t < 0 || w.road[t]) continue;
      let best = -1, bd = Infinity;
      for (let d = 0; d < 6; d++) {
        const n = NB[t * 6 + d];
        if (n < 0 || !w.road[n] || w.river[n]) continue;   // never onto a bridge's river hex
        const c = centerOf(n), dd = distance(c, points[k]);
        if (dd < bd && dd < 1.25) { bd = dd; best = n; }
      }
      if (best >= 0) points[k] = centerOf(best);
    }
  }
  // rcpolish 2026-12-28: a click on one spot (every point in the same hex) is no route, not an existing road
  if (!opts.crossing && points.every((p) => tileAt(p.x, p.z) === tileAt(points[0].x, points[0].z))) {
    return { error: 'Pick a second point for the road: click where it should end, or drag along its route.', code: 'single' };
  }
  const edges = new Map(), skipped = [], why = {}, labels = {};
  let seenTiles = 0;
  const skip = (from, to, code, label) => {
    skipped.push({ a: from, b: to, from: centerOf(from), to: centerOf(to), why: code });
    why[code] = (why[code] || 0) + 1;
    if (label) labels[code] ??= label;
  };
  for (let i = 1; i < points.length; i++) {
    const a = tileAt(points[i - 1].x, points[i - 1].z), b = tileAt(points[i].x, points[i].z);
    if (a < 0 || b < 0 || distance(points[i - 1], points[i]) > 42) return { error: 'Choose a shorter road route on the map.' };
    // a crossing's hexes are neighbours in a line across the river: laid as they are, never routed round by the bank
    const route = opts.crossing && a !== b ? [a, b] : game.nav.strategic(a, b, HEAVY_GROUND, true);
    if (!route) { why.route = (why.route || 0) + 1; continue; }
    for (let k = 1; k < route.length; k++) {
      const from = route[k - 1], to = route[k];
      const key = Math.min(from, to) + ':' + Math.max(from, to);
      if (edges.has(key)) continue;
      if (!civ.visible[from] || !civ.visible[to]) { skip(from, to, 'hidden'); continue; }
      // 2026-11-17: roads may cross your own or neutral ground, never another player's territory
      const foreign = (t) => game.world.owner[t] >= 0 && game.world.owner[t] !== civ.id;
      if (foreign(from) || foreign(to)) { skip(from, to, 'territory'); continue; }
      if (game.sites.some((s) => s.hq && game.hostile(civ.id, s.owner) && (distance(s, centerOf(from)) < 2.7 || distance(s, centerOf(to)) < 2.7))) { skip(from, to, 'hostile'); continue; }
      const existing = game.roads.usable(from, to); if (edgeServes(w, from, to, existing, quality, bridgeKind)) continue;
      const foundation = crossesFoundation(game, from, to);
      if (foundation) {
        if (existing) continue;   // a hub spoke already serves the base: the route joins it, nothing is laid inside
        skip(from, to, 'foundation', `Roads cannot be built through the ${foundation.name || 'base'} foundation; the base links its own roads to the hub.`);
        continue;
      }
      // nor through a building's walls (any owner, ruins too)
      const wall = structureOnSegment(game, centerOf(from), centerOf(to), .16, { outposts: false });
      if (wall) { skip(from, to, 'blocked', `The road route runs through ${wall.label}: draw it around the structure.`); continue; }
      if (game.roadProjects.some((p) => p.edges?.some((e) => e.a === from && e.b === to || e.a === to && e.b === from))) continue;
      edges.set(key, { a: from, b: to, type: quality.type, bridge: bridgeSegment(w, from, to) ? bridgeKind.id : 0 });
      if (++seenTiles > 120) return { error: 'Draw the road in shorter sections.' };
    }
  }
  if (!edges.size && (skipped.length || why.route)) {
    // nothing buildable: refuse with the reason that covers most of the stroke
    const code = Object.entries(why).sort((x, y) => y[1] - x[1])[0][0];
    const refusal = { error: labels[code] || ROAD_SKIP[code], ...(['territory', 'foundation', 'blocked'].includes(code) && { code }) };
    // a preview still carries the skipped edges so the client can draw them red under the refusal
    return preview ? { ...refusal, reply: { t: 'ack', ...refusal, road: { positions: [], skipped, cost: { materials: 0 }, seconds: 0 } } } : refusal;
  }
  // NAV_BRIDGES.md / fb/infra: each edge is priced by its road quality, a bridge segment (an end on a river hex) by its
  // bridge type (paved + girder: ROAD_EDGE_COST 15 and ROAD_BRIDGE_COST 40, as before)
  let cost = 0, work = 0, bridges = 0;
  for (const e of edges.values()) { const pr = edgePrice(w, e.a, e.b, quality, bridgeKind); cost += pr.cost; work += pr.time; if (pr.bridge) bridges++; }
  const positions = [...edges.values()].map((e) => ({ ...e, from: centerOf(e.a), to: centerOf(e.b), ...(e.bridge && { bridge: e.bridge }) }));
  const seconds = Math.max(3, Math.min(20, work * 1.1));
  // the reply also says where the stroke snapped and how steep it runs (the client's ghost and chip)
  const grade = positions.length ? Math.max(...positions.map((e) => Math.abs(game.nav.gradeBetween?.(e.a, e.b) ?? 0))) : 0;
  const info = { quality: quality.key, bridgeKind: bridgeKind.key, bridges, grade: Math.round(grade * 100) / 100, ends: [points[0], points[points.length - 1]] };
  if (preview) return { reply: { t: 'ack', road: { positions, skipped, cost: { materials: cost }, seconds, ...info } } };
  if (!edges.size) return { error: 'That route already has an operational paved road or construction in progress.' };
  if (civ.res.materials < cost) return { error: `Road construction requires ${cost} Materials.` };
  // review S: the project limit is per player, not shared by every player
  if (game.roadProjects.filter((p) => !p.auto && p.owner === civ.id && p.kind !== 'terrain').length >= 24) return { error: 'Finish an existing road project first.' };
  civ.res.materials -= cost;
  // built by the base engineers, edge by edge (actionEngineers.js)
  game.roadProjects.push({ id: game.id_(), owner: civ.id, edges: [...edges.values()], left: seconds, total: seconds, quality: quality.key, bridgeKind: bridges ? bridgeKind.key : undefined });
  return { edges: edges.size, skipped: skipped.length, cost: { materials: cost }, bridges, quality: quality.key, bridgeKind: bridgeKind.key };
}

export function fieldEconomyStep(game, dt) {
  cacheStep(game, dt); engineerStep(game, dt); baseEngineers(game, dt);
  for (let i = game.roadProjects.length - 1; i >= 0; i--) {
    // automatic links lay themselves; player roads and terrain works advance only while engineers work them
    const p = game.roadProjects[i]; if (p.auto) p.left -= dt;
    if (p.left > 0) continue;
    if (p.kind === 'terrain') {
      applyTerrain(game, p); game.roadProjects.splice(i, 1);
      game.notify(p.owner, p.label || 'Terrain works complete.', { kind: 'build', tile: p.tile });
      continue;
    }
    // fb/infra: a player's edge carries its road quality and bridge type; automatic links (no type) stay paved girders.
    // An edge already better than the new one keeps its quality (a dirt track drawn over a paved road changes nothing).
    for (const e of p.edges) {
      if (!e.type) { game.roads.set(e.a, e.b, 2); continue; }
      const old = game.roads.get(e.a, e.b), bridge = bridgeSegment(game.world, e.a, e.b);
      const type = old && old.cond > 0 && roadLevel(old.type) > roadLevel(e.type) ? old.type : e.type;
      const kind = bridge ? (old && old.cond > 0 && BRIDGE_BY_ID[old.bridge | 0].level > BRIDGE_BY_ID[e.bridge | 0].level ? old.bridge | 0 : e.bridge | 0) : 0;
      game.roads.put(e.a, e.b, type, 100, kind);
    }
    // a finished road crossing a trench keeps it (2026-11-18): the trench hex becomes a covered crossing (plates
    // carry the road over the slot, TRENCHES.md); trenches never affect movement. The trench records' road masks
    // change with the road, so the works are re-sent.
    if (game.fieldworks?.size) game.fwVer++;
    game.nav.invalidate(); game.roadProjects.splice(i, 1);
    game.notify(p.owner, p.label || 'Road connection complete.', { kind: 'build', tile: p.edges[0].a });
  }
}
