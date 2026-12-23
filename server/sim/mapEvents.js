// Map events (Round 4 "Map events that change plans", 2026-12-22; docs/feedback/2026-12-18/progress/mapevents.md).
// The middle of a long match drags; now and then the map itself forces a change of plan. A small set of occasional,
// telegraphed, deterministic events, one at a time, never in the first ten minutes:
//   storm   a storm front closes over a region (or, now and then, the whole map): 45 s of warning while the clouds
//           build, then about two minutes in which aircraft under it cannot take off and those flying in it turn for
//           home and land. Drawn through the regional weather: the event stamps its cloud, rain and (sub-threshold)
//           storm into the weather fields (weather.js stamp hook), so the client darkens it, rains under it and shows
//           it on the minimap's weather layer with no new presentation of its own.
//   flood   heavy rain upstream floods a stretch of a fordable river near the front for a few minutes: no ground unit
//           can enter its hexes (bridges stay open). The navigation treats them as impassable (nav.setFlood: the same
//           local invalidation as a terrain change), units standing in the water when it rises are moved to the nearest
//           dry bank, and units whose route crossed it re-plan.
//   drop    a supply crate parachutes onto contested ground between two hostile sides: 30 s of warning with its landing
//           point marked for everyone, then a crate of Materials (or Energy) that a side claims by standing on it alone
//           (game.materialCaches entry with `drop`: actionEconomy collects it; two sides on it stall it). Unclaimed, it
//           is lost after two and a half minutes.
// Events scale with the map (bigger maps: more often, bigger storms and floods) and with the match (later: more often,
// richer drops). Lobby rule mapEvents 'off' turns them off (matchRules.js RULE_CHOICES); never in a Blight match, the
// sandbox (except forced dev staging) or the tutorial. All draws come from the events' own seeded generator, the state
// is saved with the match (persist.js) and the econ snapshot carries a compact list for the client ('mev', mevWire).
import { N, W, isWater } from './constants.js';
import { dist as hexDist, disk } from './hex.js';
import { mulberry32 } from './rng.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, LIGHT_GROUND, tileAt, TILE_X, TILE_Z, wrapX } from './actionNavigation.js';
import { CELL } from './weather.js';

export const MEV_KIND = { STORM: 0, FLOOD: 1, DROP: 2 };
const NAMES = ['storm', 'flood', 'drop'];
export const MAP_EVENTS = {
  first: 600, firstSpan: 150,   // the first warning: 10-12.5 min in
  gap: 330, gapSpan: .45,       // quiet time after an event, on a 128 map (shorter on bigger maps: / sqrt(size / 128))
  lateFloor: .7, lateOver: 3000, // the gap shrinks with the match: to 70 % over the 50 minutes after the first event
  retry: 75,                    // an event that found no place waits this long for another try
  storm: { warn: 45, live: 120, radius: 16, radiusPerSize: 6, whole: .25, cloud: .97, rain: .75, storm: .46 },
  flood: { warn: 40, live: 150, liveSpan: 60, reach: 3 },
  drop: { warn: 30, live: 150, reach: .9, crew: 5, materials: [240, 60, 840], energyShare: .3, energyRatio: .4 },
};
const STAMP_FADE = 15;   // a storm's last seconds thin out

const sizeScale = () => W / 128;
const stormDef = MAP_EVENTS.storm, floodDef = MAP_EVENTS.flood, dropDef = MAP_EVENTS.drop;

/** The match's events state, or null when events are off (lobby rule, Blight, tutorial). Called once at match creation. */
export function setupMapEvents(game) {
  game.mapEvents = null;
  if (game.rules?.mapEvents === 'off' || game.horde || game.tutorial || game.civs.length < 2) return null;
  const rng = mulberry32(((game.seed | 0) ^ 0x3ea7e5) >>> 0);
  const M = { on: true, rng: 0, nextAt: MAP_EVENTS.first + rng() * MAP_EVENTS.firstSpan, seq: 1, last: -1, list: [], log: [], forced: false };
  M.rng = rng.getState();
  game.mapEvents = M;
  hookWeather(game);
  return M;
}

/** The weather stamp: a storm event's cloud, rain and storm drawn into the regional weather (weather.js step). */
export function hookWeather(game) {
  if (game.weather) game.weather.stamp = (sc, sr, ss, wx) => stampStorms(game, sc, sr, ss, wx);
}

/** Saved form (persist.js). */
export function serializeMapEvents(game) {
  const M = game.mapEvents;
  if (!M) return null;
  return { on: M.on, rng: M.rng, nextAt: M.nextAt, seq: M.seq, last: M.last, list: M.list.map((e) => ({ ...e, tiles: e.tiles ? e.tiles.slice() : undefined })), log: M.log.slice(), forced: M.forced, airNote: M.airNote ? { ...M.airNote } : undefined };
}
export function restoreMapEvents(game, o) {
  if (!o) { game.mapEvents = null; return; }
  game.mapEvents = { on: !!o.on, rng: o.rng >>> 0, nextAt: +o.nextAt, seq: o.seq | 0, last: o.last ?? -1, list: (o.list || []).map((e) => ({ ...e })), log: o.log || [], forced: !!o.forced, airNote: o.airNote ? { ...o.airNote } : undefined };
  hookWeather(game);
  // a live flood's water: straight into the fresh navigation (nothing is cached yet; no terrain version step, so the
  // restored match runs exactly as the uninterrupted one)
  for (const e of game.mapEvents.list) if (e.k === MEV_KIND.FLOOD && e.ph === 1 && game.nav) {
    const f = game.nav.flood ??= new Uint8Array(N);
    for (const t of e.tiles) f[t] = 1;
  }
}

const draw = (M, fn) => { const r = mulberry32(M.rng); const v = fn(r); M.rng = r.getState(); return v; };
const nearestSite = (game, p) => game.sites.reduce((a, b) => (distance(p, a) <= distance(p, b) ? a : b), game.sites[0]);
const placeName = (game, p) => nearestSite(game, p)?.name || 'the front';
const hqSites = (game) => game.sites.filter((s) => s.slots && s.hq && s.owner >= 0);
function nearHQ(game, p, r) { for (const s of game.sites) if (s.slots && s.hq && distance(p, s) < r) return true; return false; }

/** Where two hostile sides meet: between their armies (or their headquarters), on walkable ground both can reach. */
export function contestedPoint(game, r) {
  const alive = game.civs.filter((c) => c.alive && !c.horde && game.sites[c.id]);
  if (alive.length < 2) return null;
  const hqs = hqSites(game);
  const homeOf = (c) => hqs.filter((s) => s.owner === c.id).sort((a, b) => a.id - b.id)[0] || game.sites[c.id];
  // each side's weight: its field army's centre (units away from home), else its headquarters
  const centreOf = (c) => {
    const home = homeOf(c);
    let sx = 0, sz = 0, n = 0;
    for (const u of game.units.values()) {
      if (u.owner !== c.id || u.auto || u.hp <= 0 || ACTION_UNITS[u.type].air || distance(u, home) < 6) continue;
      sx += dxBetween(home.x, u.x); sz += u.z - home.z; n++;
    }
    return n >= 4 ? { x: wrapX(home.x + sx / n), z: home.z + sz / n } : { x: home.x, z: home.z };
  };
  for (let attempt = 0; attempt < 8; attempt++) {
    const a = alive[Math.floor(r() * alive.length)];
    const foes = alive.filter((c) => game.hostile(a.id, c.id));
    if (!foes.length) return null;
    const ha = homeOf(a);
    const b = foes.slice().sort((x, y) => distance(ha, homeOf(x)) - distance(ha, homeOf(y)) || x.id - y.id)[Math.floor(r() * Math.min(2, foes.length))];
    const A = centreOf(a), B = centreOf(b);
    const dx = dxBetween(A.x, B.x), dz = B.z - A.z, sep = Math.hypot(dx, dz);
    if (sep < 6) continue;
    const t = .5 + (r() - .5) * .24, side = (r() - .5) * .3;
    const p = { x: wrapX(A.x + dx * t - dz / sep * side * sep), z: A.z + dz * t + dx / sep * side * sep };
    const spot = game.nav.nearest(p, LIGHT_GROUND, 3);
    if (!spot || nearHQ(game, spot, 8)) continue;
    const tile = tileAt(spot.x, spot.z);
    if (tile < 0) continue;
    const comp = game.nav.componentOf(tile, LIGHT_GROUND);
    if (comp < 0 || game.nav.componentOf(homeOf(a).tile, LIGHT_GROUND) !== comp || game.nav.componentOf(homeOf(b).tile, LIGHT_GROUND) !== comp) continue;
    return { x: spot.x, z: spot.z, tile, a: a.id, b: b.id };
  }
  return null;
}

/** A fordable river stretch near p: narrow river hexes without a bridge, away from headquarters, lowest first. */
export function floodTiles(game, p) {
  const w = game.world, reach = floodDef.reach + (sizeScale() > 1 ? 1 : 0);
  let best = -1, score = Infinity;
  for (let t = 0; t < N; t++) {
    if (!w.river[t] || w.flow[t] >= 94 || w.lake[t] || w.road[t] || isWater(w.terr[t])) continue;
    const c = centerOf(t), d = distance(p, c);
    if (d > 40 || nearHQ(game, c, 9)) continue;
    const s = d + w.elev[t] * 12;
    if (s < score) { score = s; best = t; }
  }
  if (best < 0) return null;
  const tiles = [];
  for (const t of disk(best, reach)) {
    if (!w.river[t] || w.lake[t] || w.road[t] || isWater(w.terr[t]) || game.tileB[t] >= 0) continue;
    if (hexDist(best, t) > reach || nearHQ(game, centerOf(t), 7)) continue;
    tiles.push(t);
  }
  return tiles.length >= 3 ? { centre: best, tiles: tiles.sort((a, b) => a - b) } : null;
}

// ------------------------------------------------------------------ scheduling
function planNext(game, M) {
  const s = sizeScale();
  const late = Math.max(MAP_EVENTS.lateFloor, 1 - Math.max(0, game.time - MAP_EVENTS.first) / MAP_EVENTS.lateOver * (1 - MAP_EVENTS.lateFloor));
  const base = MAP_EVENTS.gap / Math.sqrt(s) * late;
  M.nextAt = game.time + draw(M, (r) => base * (1 - MAP_EVENTS.gapSpan / 2 + r() * MAP_EVENTS.gapSpan));
}

/** Start a new event now (its warning phase). kind -1: chosen at random (never the same kind twice running). */
export function launchEvent(game, kind = -1, opts = {}) {
  const M = game.mapEvents;
  if (!M) return null;
  return draw(M, (r) => {
    const kinds = [MEV_KIND.STORM, MEV_KIND.FLOOD, MEV_KIND.DROP].filter((k) => k !== M.last || kind >= 0);
    const weight = [1, 1, 1.4];
    const order = kind >= 0 ? [kind] : [];
    if (kind < 0) {
      // a weighted draw, then the others as fallbacks (a map without fords cannot flood)
      let total = 0; for (const k of kinds) total += weight[k];
      let x = r() * total, first = kinds[kinds.length - 1];
      for (const k of kinds) { x -= weight[k]; if (x < 0) { first = k; break; } }
      order.push(first, ...kinds.filter((k) => k !== first));
    }
    for (const k of order) {
      const e = makeEvent(game, M, k, r, opts);
      if (e) { M.list.push(e); M.last = k; announce(game, e, 'warn'); return e; }
    }
    return null;
  });
}

function makeEvent(game, M, k, r, opts) {
  const at = opts.at ?? contestedPoint(game, r);
  if (!at) return null;
  const t = game.time, s = sizeScale();
  if (k === MEV_KIND.STORM) {
    const whole = opts.whole ?? r() < stormDef.whole / Math.sqrt(s);
    const radius = whole ? 0 : Math.round((stormDef.radius + stormDef.radiusPerSize * s) * (.9 + r() * .3) * 10) / 10;
    return { id: M.seq++, k, ph: 0, warnAt: t, at: t + stormDef.warn, end: t + stormDef.warn + stormDef.live, x: at.x, z: at.z, r: opts.radius ?? radius };
  }
  if (k === MEV_KIND.FLOOD) {
    const f = floodTiles(game, at);
    if (!f) return null;
    const c = centerOf(f.centre);
    const live = floodDef.live + Math.round(r() * floodDef.liveSpan);
    return { id: M.seq++, k, ph: 0, warnAt: t, at: t + floodDef.warn, end: t + floodDef.warn + live, x: c.x, z: c.z, tiles: f.tiles };
  }
  // supply drop: richer as the match goes on; now and then Energy instead of Materials
  const [m0, perMin, cap] = dropDef.materials;
  const minutes = Math.max(0, (t - MAP_EVENTS.first) / 60);
  const energy = opts.res ? opts.res === 'energy' : r() < dropDef.energyShare;
  let amount = Math.min(cap, m0 + perMin * minutes);
  if (energy) amount *= dropDef.energyRatio;
  amount = Math.max(50, Math.round(amount / 10) * 10);
  return { id: M.seq++, k, ph: 0, warnAt: t, at: t + dropDef.warn, end: t + dropDef.warn + dropDef.live, x: at.x, z: at.z,
    res: energy ? 'energy' : 'materials', amount: opts.amount ?? amount, cache: -1, contest: 0, teams: 0, fight: 0 };
}

// ------------------------------------------------------------------ the step (once a second)
export function mapEventsStep(game) {
  const M = game.mapEvents;
  if (!M || !M.on || game.over || game.sandbox && !M.forced) return;
  const t = game.time;
  for (const e of M.list) {
    if (e.ph === 0 && t >= e.at) begin(game, e);
    if (e.ph === 1) {
      if (e.k === MEV_KIND.DROP) dropStep(game, M, e);
      if (e.k !== MEV_KIND.STORM) fightNear(game, e);
      if (e.ph === 1 && t >= e.end) finish(game, M, e, 'end');
    }
  }
  if (M.list.some((e) => e.ph === 2)) M.list = M.list.filter((e) => e.ph !== 2);
  if (!M.list.length && !M.forced && t >= M.nextAt) {
    // the next warning comes once this event is over, after the quiet gap (finish: planNext)
    if (launchEvent(game)) M.nextAt = NEVER; else M.nextAt = t + MAP_EVENTS.retry;
  }
}
const NEVER = 1e9;   // (not Infinity: the state is saved as JSON)

function begin(game, e) {
  e.ph = 1;
  if (e.k === MEV_KIND.FLOOD) {
    game.nav.setFlood(e.tiles, true);
    floodUnits(game, e);
  } else if (e.k === MEV_KIND.DROP) {
    const spot = game.nav.nearest(e, LIGHT_GROUND, 2) || { x: e.x, z: e.z };
    const id = game.id_();
    game.materialCaches.set(id, { id, x: spot.x, z: spot.z, tile: tileAt(spot.x, spot.z), resource: e.res, amount: e.amount, max: e.amount, active: true,
      replenishes: false, respawnAt: 0, collectedBy: -1, drop: true, reach: dropDef.reach, crew: dropDef.crew, contested: false });
    e.cache = id; e.x = spot.x; e.z = spot.z;
  }
  announce(game, e, 'live');
}

function finish(game, M, e, why) {
  if (e.ph === 2) return;
  e.ph = 2;
  let taker = -1, what = 'end';
  if (e.k === MEV_KIND.FLOOD) game.nav.setFlood(e.tiles, false);
  else if (e.k === MEV_KIND.DROP) {
    const c = game.materialCaches.get(e.cache);
    if (c) {
      if (!c.active) { taker = c.collectedBy; what = 'taken'; } else if (c.amount < c.max) what = 'rest';
      game.materialCaches.delete(e.cache); for (const civ of game.civs) civ.cacheIntel?.delete(e.cache);
    }
  }
  void why;
  announce(game, e, what, taker);
  M.log.push({ id: e.id, k: NAMES[e.k], at: Math.round(e.at), end: Math.round(game.time), x: Math.round(e.x), z: Math.round(e.z),
    ...(e.k === MEV_KIND.STORM ? { r: e.r } : {}), ...(e.k === MEV_KIND.FLOOD ? { tiles: e.tiles.length } : {}),
    ...(e.k === MEV_KIND.DROP ? { res: e.res, amount: e.amount, taker, contest: e.contest, teams: e.teams } : {}), fight: Math.round(e.fight || 0) });
  if (M.log.length > 40) M.log.shift();
  planNext(game, M);
}

function dropStep(game, M, e) {
  const c = game.materialCaches.get(e.cache);
  if (!c || !c.active) { finish(game, M, e, 'taken'); return; }
  // who reached it: teams seen at the crate (bitmask), seconds it was contested
  for (const u of game.movers.query(c.x, c.z, 2.5, [])) {
    if (u.hp <= 0 || ACTION_UNITS[u.type].air || !game.civs[u.owner]?.alive) continue;
    e.teams |= 1 << (game.civs[u.owner].team & 15);
  }
  if (c.contested) e.contest++;
}

// combat near a flood or a drop while it lasts (sim reports: did the event make a fight?): the damage of the engagements
// recorded within 9 units, counted once per engagement at its latest total
function fightNear(game, e) {
  const seen = e.seen ??= {};
  for (const [key, b] of game.engagements) {
    const p = centerOf(b.tile);
    if (distance(p, e) > 9) continue;
    const before = seen[key] || 0;
    if (b.damage > before) { e.fight = (e.fight || 0) + b.damage - before; seen[key] = b.damage; }
  }
}

// units standing in the rising water step out to the nearest dry ground; routes through it, or ending in it, re-plan
function floodUnits(game, e) {
  const mask = game.nav.flood;
  for (const u of game.units.values()) {
    const d = ACTION_UNITS[u.type];
    if (d.air || u.hp <= 0 || u.inside) continue;
    if (mask[u.tile]) {
      const spot = game.nav.nearest(u, d, 3);
      if (spot) { const ox = u.x, oz = u.z; u.x = spot.x; u.z = spot.z; u.tile = tileAt(u.x, u.z); game.movers.moved(u, ox, oz); }
    }
    if (!u.goal) continue;
    const gt = tileAt(u.goal.x, u.goal.z);
    let hit = gt >= 0 && mask[gt];
    if (hit) { const g = game.nav.nearest(u.goal, d, 3); if (g) u.goal = g; }
    for (let i = 0; !hit && i < u.path.length; i++) { const t = tileAt(u.path[i].x, u.path[i].z); if (t >= 0 && mask[t]) hit = true; }
    if (hit) u.replanWant = 2;
  }
}

function announce(game, e, what, taker = -1) {
  const place = placeName(game, e), tile = tileAt(e.x, e.z);
  const extra = { kind: 'warning', level: what === 'warn' || what === 'live' ? 'major' : 'minor', tile, mapEvent: NAMES[e.k] };
  let text;
  if (e.k === MEV_KIND.STORM) {
    const where = e.r ? `over ${place}` : 'over the whole map';
    text = what === 'warn' ? `Storm warning: a storm front closes in ${where} in ${Math.round(e.at - game.time)} s. Aircraft under it will be grounded for about two minutes.`
      : what === 'live' ? `The storm has broken ${where}: aircraft under it cannot fly.`
      : 'The storm has passed: aircraft can fly again.';
  } else if (e.k === MEV_KIND.FLOOD) {
    text = what === 'warn' ? `Flood warning: heavy rain upstream will flood the river crossing near ${place} in ${Math.round(e.at - game.time)} s.`
      : what === 'live' ? `The crossing near ${place} is flooded: ground units must go around it.`
      : `The floodwater near ${place} has gone down: the crossing is open again.`;
  } else {
    const res = e.res === 'energy' ? 'Energy' : 'Materials';
    text = what === 'warn' ? `Supply drop: a crate of ${e.amount} ${res} lands near ${place} in ${Math.round(e.at - game.time)} s. Hold it alone to claim it.`
      : what === 'live' ? `The supply crate has landed near ${place}. Stand on it to claim it: a contested crate cannot be taken.`
      : what === 'taken' ? `${game.civs[taker]?.name || 'A rival'} emptied the supply drop near ${place}.`
      : what === 'rest' ? `What was left of the supply drop near ${place} is lost.`
      : `Nobody claimed the supply drop near ${place}: it is lost.`;
  }
  game.notify(-1, text, extra);
}

// ------------------------------------------------------------------ queries
/** True while a storm event's grounding covers hex t (aircraft there cannot take off and turn for home). O(1). */
export function stormGrounds(game, t) {
  const M = game.mapEvents;
  if (!M || !M.list.length || t < 0) return false;
  for (let i = 0; i < M.list.length; i++) {
    const e = M.list[i];
    if (e.k !== MEV_KIND.STORM || e.ph !== 1) continue;
    if (!e.r) return true;
    const dx = dxBetween(e.x, TILE_X[t]), dz = TILE_Z[t] - e.z;
    if (dx * dx + dz * dz <= e.r * e.r) return true;
  }
  return false;
}
/** At most one "turns back" notice per player every 15 s (actionAir: a squadron turning home is one message). */
export function stormNoteDue(game, owner) {
  const M = game.mapEvents;
  if (!M) return false;
  const at = (M.airNote ??= {})[owner] ?? -1e9;
  if (game.time - at < 15) return false;
  M.airNote[owner] = game.time;
  return true;
}
/** A storm event (live, or due within `lead` seconds) covering point p; null when none. */
export function stormOver(game, p, lead = 0) {
  const M = game.mapEvents;
  if (!M) return null;
  for (const e of M.list) {
    if (e.k !== MEV_KIND.STORM || e.ph === 2 || e.ph === 0 && e.at - game.time > lead) continue;
    if (!e.r || distance(p, e) <= e.r + 1) return e;
  }
  return null;
}
const SQ3 = Math.sqrt(3);

// the weather stamp (weather.js step, every 5 s): each warned or live storm's cloud, rain and storm in its cells
function stampStorms(game, sc, sr, ss, wx) {
  const M = game.mapEvents;
  if (!M || !M.list.length) return;
  const t = game.time, cw = wx.cw, n = wx.n;
  for (const e of M.list) {
    if (e.k !== MEV_KIND.STORM || e.ph === 2) continue;
    // the clouds gather through the warning (a quarter to most of the storm), hold, and thin out over the last seconds
    const f = e.ph === 0 ? .25 + .6 * Math.min(1, Math.max(0, (t - e.warnAt) / Math.max(1, e.at - e.warnAt)))
      : Math.min(1, Math.max(.4, (e.end - t) / STAMP_FADE));
    for (let c = 0; c < n; c++) {
      let k = 1;
      if (e.r) {
        const x = ((c % cw) + .5) * CELL * SQ3, z = (((c / cw) | 0) + .5) * CELL * 1.5;
        const dx = dxBetween(e.x, x), dz = z - e.z, d = Math.sqrt(dx * dx + dz * dz);
        if (d > e.r + CELL) continue;
        k = d <= e.r * .7 ? 1 : Math.max(0, 1 - (d - e.r * .7) / (e.r * .3 + CELL));
      }
      if (k <= 0) continue;
      const v = k * f;
      if (sc[c] < stormDef.cloud * v) sc[c] = stormDef.cloud * v;
      if (sr[c] < stormDef.rain * v) sr[c] = stormDef.rain * v;
      if (ss[c] < stormDef.storm * v) ss[c] = stormDef.storm * v;
    }
  }
}

/**
 * The econ snapshot's 'mev' (everyone sees every event: they are telegraphed): per event
 *   [id, kind (0 storm, 1 flood, 2 drop), phase (0 warning, 1 live), seconds to the next phase, x, z, ...]
 *   storm: r (0: the whole map) | flood: hex ids | drop: amount, resource (0 Materials, 1 Energy), contested (0/1), cache id.
 * Absent when no event is running.
 */
export function mevWire(game) {
  const M = game.mapEvents;
  if (!M || !M.list.length) return undefined;
  const t = game.time, out = [];
  for (const e of M.list) {
    if (e.ph === 2) continue;
    const left = Math.max(0, Math.round(((e.ph === 0 ? e.at : e.end) - t) * 10) / 10);
    const head = [e.id, e.k, e.ph, left, Math.round(e.x * 100) / 100, Math.round(e.z * 100) / 100];
    if (e.k === MEV_KIND.STORM) head.push(e.r);
    else if (e.k === MEV_KIND.FLOOD) head.push(e.tiles);
    else { const c = game.materialCaches.get(e.cache); head.push(c ? c.amount : e.amount, e.res === 'energy' ? 1 : 0, c?.contested ? 1 : 0, e.cache); }
    out.push(head);
  }
  return out.length ? out : undefined;
}

/**
 * Dev staging (captures, tests): turn events on in this match (sandbox included) and start one of `kind` now at `at`
 * (default: a contested point). warn: seconds of warning (default the kind's). Returns the event or null.
 */
export function forceMapEvent(game, kind, opts = {}) {
  if (!game.mapEvents) {
    const rng = mulberry32(((game.seed | 0) ^ 0x3ea7e5) >>> 0);
    game.mapEvents = { on: true, rng: rng.getState(), nextAt: NEVER, seq: 1, last: -1, list: [], log: [], forced: true };
    hookWeather(game);
  }
  const M = game.mapEvents;
  M.forced = true; M.on = true;
  const e = launchEvent(game, kind, opts);
  if (e && opts.warn != null) { const d = e.at - e.warnAt - opts.warn; e.at -= d; e.end -= d; }
  if (e && opts.live != null) e.end = e.at + opts.live;
  return e;
}
export { NAMES as MEV_NAMES };
