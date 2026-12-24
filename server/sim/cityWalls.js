// City walls (fb/citywalls, 2026-12-23, user: "Have the walls around the cities be tied to building up the city perimeter
// and actually have it block hostiles from entering and damaging the city with direct fire, indirect and air can still
// damage"). Rules (docs/feedback/2026-12-18/progress/citywalls.md):
//
//  Building up
//  - No perimeter, no wall. The City perimeter purchase (actionBases.fortifyBase) lays the wall ring at level 1, a barrier
//    line, with its sandbag positions and turrets (those now stand just outside the wall). Levels 2 (sandbag walls, a
//    Tier II base) and 3 (concrete walls with gatehouses, a Tier III base) are headquarters projects (command
//    raiseWalls). The level is site.wall (0 none); every piece carries it as b.level and its health from WALLS.levels.
//  - The ring stands WALL_MARGIN outside the building ring (wallRadius) and is cut into pieces of at most MAX_SPAN:
//    city_wall pieces, and city_gate pieces wherever a road crosses the ring (at least two gates: across the hub when no
//    road leaves yet). Ground nobody can stand on (water, cliffs) is left open: it is a wall already.
//  - Pieces are buildings: they are targeted, damaged, repaired by the base engineers and drawn by the client from the
//    building records (wl: the arc), so what blocks is exactly what is drawn.
//
//  What a wall does
//  - Every ground unit, of any side, is stopped by a wall piece (a solid arc in the navigation: obstacleAt, the escape
//    rule). Gates are open in the navigation; a hostile ground unit can never step into a gate from outside
//    (gateRefusal, applied in unitMotion's step tests), while the owner's and allied units pass freely.
//  - A hostile unit refused at a gate: with its goal inside the walls it stops there and, if it can damage structures,
//    opens fire on the gate (an explicit attack that resumes its order once the gate falls); with its goal beyond the
//    city it is re-routed round the walls (nav.avoidRoute); refused again within 20 s, it stops.
//  - Direct fire cannot cross a standing piece (wallBlocksShot, in nav.clearShot), either way, except the wall owner's own
//    side shooting out over its walls. Indirect fire (weapons with an arc: mortars, howitzers, rocket artillery, missiles,
//    grenades) and aircraft are not checked and strike inside as before.
//  - Every piece can be destroyed (WALLS.levels hp). A destroyed piece is a breach: open to everyone, drawn as rubble.
//    The perimeter rebuild (fortifyBase on a base with missing pieces) rebuilds the breaches at the wall's level.
//  - Capture: a headquarters site is never captured while its headquarters stands (actionCapture). When the
//    headquarters falls its walls fall with it (razeWalls), so the city ruin is captured as before.
// Cost: the wall index is rebuilt only when a piece is placed, finished or lost (game.wallsVer); a unit off the zone
// marks pays one array read per step test, a shot off the zones one per end.
import { ACTION_BUILDINGS, ACTION_UNITS, WALLS } from './actionDefinitions.js';
import { N } from './constants.js';
import { NB, disk } from './hex.js';
import { LIGHT_GROUND, TILE_X, TILE_Z, distance, dxBetween, tileAt, touchesBuilding, wrapX } from './actionNavigation.js';
import { WALL_HALF, angleOff, onSpan, ringDistance, wallDepth } from './wallShape.js';
import { makeBuilding } from './unitShape.js';

export const WALL_MARGIN = .62, WALL_MIN_R = 3.0, WALL_MAX_R = 3.6;
const MAX_SPAN = 40 * Math.PI / 180, SAMPLES = 90, GATE_HALF = .28, ZONE = 1.8;
const STEP = Math.PI * 2 / SAMPLES;
export const MEND_CLEAR = 4;   // wallpace: hostile ground troops this near a breach keep it from being mended (wallWork)

export const isWall = (type) => !!ACTION_BUILDINGS[type]?.wall;
const piecesOf = (game, site) => { const out = []; for (const b of game.buildings.values()) if (b.site === site.id && ACTION_BUILDINGS[b.type]?.wall) out.push(b); return out; };

/** The ring's radius for a base: past its building ring's outer corners (the client's foundation) by WALL_MARGIN. */
export function wallRadius(site) {
  if (site.wallR) return site.wallR;
  let reach = 1.9;
  for (const lot of site.parcels || []) {
    if (!lot.id) continue;
    const w = lot.width > .1 ? lot.width : .95, d = lot.depth > .1 ? lot.depth : .88;
    const along = distance(site, lot) + d * .5 + .07;
    reach = Math.max(reach, Math.sqrt(along * along + (w * .5 + .07) ** 2) + .06);
  }
  return Math.min(WALL_MAX_R, Math.max(WALL_MIN_R, Math.min(reach, 3.0) + WALL_MARGIN));
}

const at = (site, a, r) => ({ x: wrapX(site.x + Math.sin(a) * r), z: site.z + Math.cos(a) * r });

/**
 * The ring's pieces for a base as it stands now: [{ gate, a, h }] (bearing of the middle, half-span). Gates where a
 * road's centre line crosses the ring (at least two); walls between them, split into pieces of at most MAX_SPAN; open
 * where no infantry could stand anyway.
 */
export function wallLayout(game, site, R = wallRadius(site)) {
  const nav = game.nav, ground = new Uint8Array(SAMPLES), road = new Uint8Array(SAMPLES);
  for (let k = 0; k < SAMPLES; k++) {
    const p = at(site, k * STEP, R), t = tileAt(p.x, p.z);
    if (t < 0) continue;
    // (a structure already standing on the line closes it there: the wall meets it)
    ground[k] = Number.isFinite(nav.cost(t, p.x, p.z, LIGHT_GROUND)) && !game.obstaclesAtTile(t).some((b) => b.wr === undefined && touchesBuilding(game, b, p.x, p.z, .04)) ? 1 : 0;
    const c = nav.laneCentre(t, p.x, p.z);
    road[k] = c && Math.hypot(dxBetween(p.x, c.x), c.z - p.z) < .3 ? 1 : 0;
  }
  // gates: the middle of each run of road samples (a run may wrap past sample 0)
  const gates = [];
  // maximal runs [start, length] of set samples round the circle (one run of SAMPLES when every sample is set)
  const runs = (flag) => {
    let first = -1;
    for (let k = 0; k < SAMPLES; k++) if (!flag[k]) { first = k; break; }
    if (first < 0) return [[0, SAMPLES]];
    const out = [];
    for (let k = (first + 1) % SAMPLES, seen = 0; seen < SAMPLES;) {
      if (!flag[k]) { k = (k + 1) % SAMPLES; seen++; continue; }
      let n = 0;
      while (flag[(k + n) % SAMPLES]) n++;
      out.push([k, n]); k = (k + n) % SAMPLES; seen += n;
    }
    return out;
  };
  for (const [k, n] of runs(road)) {
    if (n === SAMPLES) break;
    gates.push({ gate: true, a: (k + (n - 1) / 2) * STEP, h: (n * STEP) / 2 + GATE_HALF / R });
  }
  const standable = (a) => ground[Math.round(a / STEP + SAMPLES * 4) % SAMPLES] === 1;
  if (gates.length < 2) {
    // across the hub: the hex directions of the centre tile (where roads will come), the first standable pair
    const dirs = [];
    for (let d = 0; d < 6; d++) { const n = NB[site.tile * 6 + d]; if (n >= 0) dirs.push(Math.atan2(dxBetween(site.x, TILE_X[n]), TILE_Z[n] - site.z)); }
    const want = gates.length ? [gates[0].a + Math.PI] : [];
    if (!gates.length) for (let i = 0; i < dirs.length && !want.length; i++) {
      const j = dirs.findIndex((b) => Math.abs(Math.abs(angleOff(dirs[i], b)) - Math.PI) < .2);
      if (j >= 0 && standable(dirs[i]) && standable(dirs[j])) want.push(dirs[i], dirs[j]);
    }
    for (const a of want) if (standable(a)) gates.push({ gate: true, a, h: GATE_HALF * 1.6 / R + STEP / 2 });
    // never a closed ring: the first standable sample (and the one across from it) when no hex direction served
    for (let k = 0; k < SAMPLES && !gates.length; k++) if (ground[k]) {
      gates.push({ gate: true, a: k * STEP, h: GATE_HALF * 1.6 / R + STEP / 2 });
      const o = (k + SAMPLES / 2) % SAMPLES;
      if (ground[o]) gates.push({ gate: true, a: o * STEP, h: GATE_HALF * 1.6 / R + STEP / 2 });
    }
  }
  // merge gates that touch
  gates.sort((p, q) => norm(p.a) - norm(q.a));
  for (let i = 0; i < gates.length && gates.length > 1; i++) {
    const p = gates[i], q = gates[(i + 1) % gates.length];
    if (p === q || Math.abs(angleOff(p.a, q.a)) > p.h + q.h) continue;
    const lo = p.a - p.h, hi = p.a + angleOff(p.a, q.a) + q.h;
    p.a = (lo + hi) / 2; p.h = (hi - lo) / 2;
    gates.splice((i + 1) % gates.length, 1); i--;
  }
  // walls: the standable samples no gate covers, in runs, each split into pieces of at most MAX_SPAN
  const wallable = new Uint8Array(SAMPLES);
  for (let k = 0; k < SAMPLES; k++) wallable[k] = ground[k] && !gates.some((g) => Math.abs(angleOff(g.a, k * STEP)) <= g.h) ? 1 : 0;
  const pieces = gates.map((g) => ({ gate: true, a: norm(g.a), h: g.h }));
  for (const [k, n] of runs(wallable)) {
    const span = n * STEP, count = Math.max(1, Math.ceil(span / MAX_SPAN - 1e-6)), start = (k - .5) * STEP;
    for (let i = 0; i < count; i++) pieces.push({ gate: false, a: norm(start + (i + .5) * span / count), h: span / count / 2 });
  }
  return pieces.sort((p, q) => p.a - q.a);
}
const norm = (a) => { const t = Math.PI * 2; return ((a % t) + t) % t; };

/** The hexes a piece touches (its arc sampled every .3, each sample's hex and its six neighbours). */
export function wallTiles(b) {
  const out = new Set(), steps = Math.max(2, Math.ceil(2 * b.wh * b.wr / .3));
  for (let i = 0; i <= steps; i++) {
    const a = b.wa - b.wh + 2 * b.wh * i / steps, t = tileAt(wrapX(b.wcx + Math.sin(a) * b.wr), b.wcz + Math.cos(a) * b.wr);
    if (t < 0) continue;
    out.add(t);
    for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) out.add(n); }
  }
  return [...out];
}

/** Place one piece at `level` (under construction unless `instant`). Not through addFacility: its arc must exist before it is registered. */
function addPiece(game, owner, site, piece, R, level, { instant = false, duration = 25, era = 1 } = {}) {
  const type = piece.gate ? 'city_gate' : 'city_wall', def = ACTION_BUILDINGS[type], p = at(site, piece.a, R);
  const hp = WALLS.levels[level - 1].hp;
  const b = makeBuilding({ id: game.id_(), owner, site: site.id, slot: 0, type, tile: tileAt(p.x, p.z), x: p.x, z: p.z, radius: def.radius,
    hp: instant ? hp : hp * .34, maxHp: hp, done: instant, progress: instant ? 1 : 0, buildTime: duration, yaw: +piece.a.toFixed(4),
    queues: [], rally: null, readyAt: 0, level, era, fire: 0, lastCombat: -999, missiles: 0, project: null, state: instant ? 'operational' : 'construction',
    wcx: site.x, wcz: site.z, wr: R, wa: +piece.a.toFixed(4), wh: +piece.h.toFixed(4) });
  game.buildings.set(b.id, b);
  game.registerBuilding(b);
  game.world.touch(b.tile);
  if (instant) wallBuilt(game, b);
  return b;
}

/** A piece finished (or placed finished): no unit stays inside its band, and the routes round it are planned again. */
export function wallBuilt(game, b) {
  game.wallsVer = (game.wallsVer || 0) + 1;
  if (ACTION_BUILDINGS[b.type].passable) return;
  game.nav.invalidate(wallTiles(b), 'added');
  const near = game.movers.query(b.wcx, b.wcz, b.wr + 1, []);
  for (const u of near) {
    const d = ACTION_UNITS[u.type];
    if (!d || d.air || u.hp <= 0 || u.inside || wallDepth(b, u.x, u.z, d.radius) <= 0) continue;
    // to whichever side of the band the unit is on
    const inside = ringDistance(b, u.x, u.z) < b.wr;
    const spot = game.nav.nearest(u, d, 1.6, (x, z) => (ringDistance(b, x, z) < b.wr) === inside) || game.nav.nearest(u, d, 2.6);
    if (!spot) continue;
    const x = u.x, z = u.z;
    u.x = spot.x; u.z = spot.z; u.tile = tileAt(u.x, u.z);
    game.movers.moved(u, x, z);
    if (u.goal) u.path = game.nav.route(u, u.goal, d) || [];
  }
}

/**
 * Lay or mend a base's wall: the whole ring at level 1 when it has none (`site.wall` 0), else the pieces of the
 * current layout that no standing piece covers (breaches), at the wall's level. Returns the plan without placing it
 * when `preview`: { pieces, cost }.
 */
export function wallWork(game, civ, site, { preview = false, duration = 25 } = {}) {
  const level = site.wall || 1, R = wallRadius(site), layout = wallLayout(game, site, R);
  const standing = piecesOf(game, site);
  // wallpace: a breach with hostile troops within MEND_CLEAR of it is not mended (no rebuilding under the enemy's feet:
  // an AI mending every breach at once kept a besieged ring shut); the rest of the ring is
  const missing = site.wall ? layout.filter((p) => !standing.some((b) => onSpan(b, p.a)) && !game.hasEnemyAt({ ...at(site, p.a, R), radius: MEND_CLEAR }, civ.id)) : layout;
  const share = layout.length ? missing.length / layout.length : 0;
  const cost = { materials: Math.ceil(WALLS.ring.materials * level * share) };
  if (preview || !missing.length) return { pieces: missing.length, cost };
  site.wallR = R;
  site.wall = level;
  for (const p of missing) addPiece(game, civ.id, site, p, R, level, { duration, era: standing[0]?.era || 1 });
  game.wallsVer = (game.wallsVer || 0) + 1;
  return { pieces: missing.length, cost };
}

/** Command raiseWalls { site }: the headquarters raises the wall one level (WALLS.levels; the base tier it needs). */
export function raiseWalls(game, civ, site, headquarters, affordable, pay) {
  const hq = headquarters(game, site);
  if (!site?.slots || site.owner !== civ.id || !hq?.done) return { error: 'Select an operational headquarters.' };
  if (!site.wall) return { error: 'Build the city perimeter first: it lays the wall.', code: 'perimeter' };
  if (site.wall >= WALLS.levels.length) return { error: 'The walls are at their highest level.', code: 'max' };
  if (hq.project) return { error: 'Finish the current headquarters project first.', code: 'busy' };
  const next = WALLS.levels[site.wall];
  if ((site.tier || 1) < next.tier) return { error: `${next.name} need a Tier ${['I', 'II', 'III'][next.tier - 1]} base.`, code: 'tier' };
  const error = affordable(civ, next.cost);
  if (error) return error;
  pay(civ, next.cost);
  hq.project = { kind: 'walls', level: next.level, total: next.time, left: next.time };
  return { level: next.level };
}

/** The walls project finished: every piece of the ring rises to `level` (health scaled to the new maximum). */
export function wallsRaised(game, site, level) {
  site.wall = level;
  const hp = WALLS.levels[level - 1].hp;
  for (const b of piecesOf(game, site)) {
    const share = b.maxHp > 0 ? b.hp / b.maxHp : 1;
    b.level = level; b.maxHp = hp; b.hp = Math.max(1, share * hp);
  }
  game.wallsVer = (game.wallsVer || 0) + 1;
}

/** The headquarters fell: its walls fall with it (the ruin is captured as before; a new owner builds its own). */
export function razeWalls(game, site) {
  for (const b of piecesOf(game, site)) game.removeBuilding(b);
  site.wall = 0; site.wallR = 0;
  game.wallsVer = (game.wallsVer || 0) + 1;
}

/** combined-check2: whether a walled site's ring is open somewhere (a breach, mended or not): its pieces are then no
 * target of opportunity for hostiles (actionCombat.acquire), who storm the gap instead. */
export function wallOpen(game, siteId) {
  const site = game.siteById.get(siteId), e = site && wallIndex(game).sites.get(siteId);
  return !!e && openGaps(game, site, e) > 0;
}

/** How many stretches of a walled base's layout no finished, standing piece covers (breaches, mended or not). */
function openGaps(game, site, e) { return gapList(game, site, e).length; }
/** Those stretches ({ a, h } of the layout), cached per wall version. */
function gapList(game, site, e) {
  if (!site.wall) return [];
  const ix = wallIndex(game), known = ix.gaps.get(site.id);
  if (known !== undefined) return known;
  const list = wallLayout(game, site).filter((p) => !e.pieces.some((b) => onSpan(b, p.a)));
  ix.gaps.set(site.id, list);
  return list;
}

/**
 * wallpace: where a hostile unit at `from` walks into a walled base whose ring is open: the open stretch nearest it (by
 * bearing from the centre), as a point just inside the ring (R - 1) and one just outside it (outer, R + 1.1) that a
 * body of the unit type `def` can stand on; null when the ring is closed or no mouth fits. A gate refusal routes the unit there (actionOrders.gateRefused), not to the gate.
 */
export function breachMouth(game, siteId, from, def) {
  const site = game.siteById.get(siteId), e = site && wallIndex(game).sites.get(siteId);
  if (!e) return null;
  const gaps = gapList(game, site, e);
  if (!gaps.length) return null;
  const bearing = Math.atan2(dxBetween(e.cx, from.x), from.z - e.cz);
  const order = gaps.slice().sort((p, q) => Math.abs(angleOff(bearing, p.a)) - Math.abs(angleOff(bearing, q.a)));
  const pt = (a, r) => ({ x: wrapX(e.cx + Math.sin(a) * r), z: e.cz + Math.cos(a) * r });
  for (const p of order) for (const inset of [1, .7, 1.4]) {
    const q = pt(p.a, e.r - inset), o = pt(p.a, e.r + 1.1);
    if (game.nav.canStand(q.x, q.z, def) && game.nav.canStand(o.x, o.z, def)) return { x: q.x, z: q.z, a: p.a, outer: o };
  }
  return null;
}

/** How many pieces of a walled base's current layout are missing (0 without a wall). */
export function wallBreaches(game, site) {
  if (!site.wall) return 0;
  // cached per wall version (the snapshot asks every send): the layout is a ring of samples
  const ix = wallIndex(game), known = ix.breaches.get(site.id);
  if (known !== undefined) return known;
  const standing = piecesOf(game, site);
  const n = wallLayout(game, site).filter((p) => !standing.some((b) => onSpan(b, p.a))).length;
  ix.breaches.set(site.id, n);
  return n;
}

// ---- the wall index ----------------------------------------------------------------------------------------------
// game.wallIx: per walled site { site, owner, cx, cz, r, pieces (standing and finished, by bearing), gates, inner (hexes
// well inside the ring, for re-routes) }; zoneA / zoneB: per hex the (up to two) walled sites within r + ZONE (id, 0 none).

export function wallIndex(game) {
  const ver = game.wallsVer || 0;
  let ix = game.wallIx;
  if (ix && ix.ver === ver) return ix;
  const zoneA = ix?.zoneA || new Int32Array(N), zoneB = ix?.zoneB || new Int32Array(N);
  if (ix?.any) { zoneA.fill(0); zoneB.fill(0); }
  ix = { ver, any: false, zoneA, zoneB, sites: new Map(), breaches: new Map(), gaps: new Map() };
  for (const b of game.buildings.values()) {
    if (!ACTION_BUILDINGS[b.type]?.wall || !b.done || !(b.hp > 0)) continue;
    let e = ix.sites.get(b.site);
    if (!e) ix.sites.set(b.site, e = { site: b.site, owner: b.owner, cx: b.wcx, cz: b.wcz, r: b.wr, pieces: [], gates: [], inner: null });
    e.pieces.push(b);
    if (ACTION_BUILDINGS[b.type].passable) e.gates.push(b);
  }
  for (const e of ix.sites.values()) {
    e.pieces.sort((p, q) => norm(p.wa) - norm(q.wa));
    const s = game.siteById.get(e.site), inner = [];
    if (!s) continue;
    for (const t of disk(s.tile, Math.ceil((e.r + ZONE) / 1.5) + 1)) {
      const d = Math.hypot(dxBetween(e.cx, TILE_X[t]), TILE_Z[t] - e.cz);
      if (d <= e.r + ZONE + 1) { if (!zoneA[t]) zoneA[t] = e.site; else if (zoneA[t] !== e.site && !zoneB[t]) zoneB[t] = e.site; ix.any = true; }
      if (d < e.r - .5) inner.push(t);
    }
    e.inner = new Set(inner);
  }
  game.wallIx = ix;
  return ix;
}

/** The walled site entry whose ring holds point p (inside the band's inner edge), or null. */
export function walledAt(game, p) {
  const t = tileAt(p.x, p.z);
  if (t < 0) return null;
  const ix = wallIndex(game);
  if (!ix.any) return null;
  for (const id of [ix.zoneA[t], ix.zoneB[t]]) {
    const e = id && ix.sites.get(id);
    if (e && Math.hypot(dxBetween(e.cx, p.x), p.z - e.cz) < e.r - WALL_HALF) return e;
  }
  return null;
}

/**
 * The gate that refuses unit u (owner, body radius r) the step (ox, oz) -> (x, z), or null: a hostile ground unit never
 * steps into a standing gate's band moving inwards. Leaving (outwards) is always allowed, so a unit caught inside gets out.
 */
export function gateRefusal(game, u, ox, oz, x, z, r) {
  const ix = game.wallIx && game.wallIx.ver === (game.wallsVer || 0) ? game.wallIx : wallIndex(game);
  if (!ix.any) return null;
  const t = u.tile;
  if (t < 0) return null;
  const a = ix.zoneA[t];
  if (!a) return null;
  for (let k = 0; k < 2; k++) {
    const id = k ? ix.zoneB[t] : a;
    if (!id) continue;
    const e = ix.sites.get(id);
    if (!e || !e.gates.length || !game.hostile(e.owner, u.owner)) continue;
    for (let i = 0; i < e.gates.length; i++) {
      const g = e.gates[i];
      if (wallDepth(g, x, z, r) <= 0) continue;
      if (ringDistance(g, x, z) < ringDistance(g, ox, oz) - 1e-7) return g;
    }
  }
  return null;
}

/**
 * Whether a standing wall piece stops a direct-fire shot from a to b (a shooter, b its target): the segment crosses the
 * ring of a walled site where a piece stands that is not b itself and not of the shooter's own side.
 */
export function wallBlocksShot(game, a, b) {
  const ix = game.wallIx && game.wallIx.ver === (game.wallsVer || 0) ? game.wallIx : wallIndex(game);
  if (!ix.any) return false;
  const ta = tileAt(a.x, a.z), tb = tileAt(b.x, b.z);
  if (ta < 0 || tb < 0) return false;
  const owner = a.owner ?? -1, i0 = ix.zoneA[ta], i1 = ix.zoneB[ta], i2 = ix.zoneA[tb], i3 = ix.zoneB[tb];
  if (!(i0 | i1 | i2 | i3)) return false;
  return blocksVia(game, ix, i0, owner, a, b) || i1 !== i0 && blocksVia(game, ix, i1, owner, a, b) ||
    i2 !== i0 && i2 !== i1 && blocksVia(game, ix, i2, owner, a, b) || i3 !== i0 && i3 !== i1 && i3 !== i2 && blocksVia(game, ix, i3, owner, a, b);
}

function blocksVia(game, ix, id, owner, a, b) {
  const e = id && ix.sites.get(id);
  if (!e || owner >= 0 && game.allied(e.owner, owner)) return false;
  return crossesStanding(e, a, b);
}

function crossesStanding(e, a, b) {
  // segment a + t (b - a), in the ring's frame
  const ax = dxBetween(e.cx, a.x), az = a.z - e.cz, dx = dxBetween(a.x, b.x), dz = b.z - a.z;
  const A = dx * dx + dz * dz;
  if (A < 1e-9) return false;
  const B = 2 * (ax * dx + az * dz), C = ax * ax + az * az - e.r * e.r, disc = B * B - 4 * A * C;
  if (disc <= 0) return false;
  const s = Math.sqrt(disc);
  for (let k = 0; k < 2; k++) {
    const t = (-B + (k ? s : -s)) / (2 * A);
    if (t <= 0 || t >= 1) continue;
    const bearing = Math.atan2(ax + dx * t, az + dz * t);
    for (let i = 0; i < e.pieces.length; i++) {
      const p = e.pieces[i];
      if (p.id === b.id || !onSpan(p, bearing)) continue;
      return true;
    }
  }
  return false;
}

/** The piece of a hostile wall an attacker at `from` should breach: the nearest gate, else the nearest piece; null when the ring is already open. */
export function breachTarget(game, civ, site, from) {
  const e = wallIndex(game).sites.get(site.id);
  if (!e || !game.hostile(civ.id, e.owner)) return null;
  // an open stretch of ground the hostile could walk through (a breach) needs no breaching. combined-check2: that
  // includes a breach the owner is mending, whose new piece is still a construction site (it does not block until
  // finished); counting it as closed sent the attackers back to the gate while the gap stood open, and an AI that
  // mends every breach at once was never stormed
  if (openGaps(game, site, e) > 0) return null;
  const list = e.gates.length ? e.gates : e.pieces;
  let best = null, bd = Infinity;
  for (const p of list) { const d = distance(p, from) + p.hp / 900; if (d < bd) { bd = d; best = p; } }
  return best;
}
