// City walls (fb/citywalls, 2026-12-23, user: "Have the walls around the cities be tied to building up the city perimeter
// and actually have it block hostiles from entering and damaging the city with direct fire, indirect and air can still
// damage"). Rules (docs/feedback/2026-12-18/progress/citywalls.md):
//
//  Building up
//  - No perimeter, no wall. The City perimeter purchase (actionBases.fortifyBase) lays the wall ring at level 1, a barrier
//    line (fb/citywalls2: every level is concrete), with its gate turrets (they stand on the defence slots just outside the wall; fb/turrets: the sandbag positions are gone). Levels 2 (reinforced walls, a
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
import { clearRubble } from './battlefield.js';   // fb/rubble

export const WALL_MARGIN = .62, WALL_MIN_R = 3.0, WALL_MAX_R = 3.6;
const MAX_SPAN = 40 * Math.PI / 180, SAMPLES = 90, GATE_HALF = .28, ZONE = 1.8, GATE_MIN = .7;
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
  // fb/citywalls2 (user: "Have there be multiple gates that friendly units can leave from"): gates spread round the
  // whole ring, not only on the roads. While there are fewer than gateCount(R), one more goes into the widest stretch
  // between gates, at the clear bearing nearest its middle (ground to stand on at the wall line and a step either side
  // of it, no structure in the way), so troops leave and enter by whichever gate is nearest
  const clearAt = (a, r) => {
    const p = at(site, a, r), t = tileAt(p.x, p.z);
    return t >= 0 && Number.isFinite(nav.cost(t, p.x, p.z, LIGHT_GROUND)) && !game.obstaclesAtTile(t).some((b) => b.wr === undefined && touchesBuilding(game, b, p.x, p.z, .2));
  };
  const clear = (a) => standable(a) && clearAt(a, R - .5) && clearAt(a, R + .5);
  const tried = [];
  for (let want = gateCount(R), guard = 0; gates.length < want && guard < 3 * want; guard++) {
    let mid = 0, gap = 0;
    if (!gates.length) gap = Math.PI * 2;
    const order = gates.map((g) => norm(g.a)).sort((p, q) => p - q);
    for (let i = 0; i < order.length; i++) {
      const lo = order[i], w = order.length === 1 ? Math.PI * 2 : norm(order[(i + 1) % order.length] - lo), m = lo + w / 2;
      if (w > gap && !tried.some((v) => Math.abs(angleOff(v, m)) < STEP)) { gap = w; mid = m; }
    }
    if (gap < Math.PI * 2 / want * .8) break;   // spread enough (and every wider stretch tried)
    tried.push(mid);
    let a = null;
    for (let k = 0; k * STEP <= gap * .3 && a === null; k++) for (const sgn of k ? [1, -1] : [1]) if (a === null && clear(mid + sgn * k * STEP)) a = mid + sgn * k * STEP;
    if (a !== null) gates.push({ gate: true, a: norm(a), h: GATE_HALF * 1.6 / R + STEP / 2 });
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
  // fb/citywalls2: every gate at least GATE_MIN either side of its middle (a clear opening of 2 x GATE_MIN less the end
  // caps, ~1.24: two tanks abreast, a formation's column without squeezing); widening may make neighbours touch
  for (const g of gates) g.h = Math.max(g.h, GATE_MIN / R);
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

/** fb/citywalls2: how many gates a ring of radius R has at least (road gates come on top): four, one more per GATE_EVERY of circumference past that. */
export const GATE_EVERY = 4.8;
export const gateCount = (R) => Math.max(4, Math.round(Math.PI * 2 * R / GATE_EVERY));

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
  // fb/citywalls2: the mended piece clears the rubble in its gap
  const site = game.siteById.get(b.site);
  if (site?.wallRubble) { site.wallRubble = site.wallRubble.filter((r) => !onSpan(b, r[0])); if (!site.wallRubble.length) site.wallRubble = undefined; }
  clearRubble(game, b.tile, b.x, b.z, .3);   // fb/rubble: and the heap the broken piece left there
  // (a gate too: it is closed to hostiles in the navigation, fb/citywalls2)
  game.nav.invalidate(wallTiles(b), 'added');
  if (ACTION_BUILDINGS[b.type].passable) return;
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

/**
 * fb/citywalls2 (user: "when they're destroyed they should leave some rubble"): a finished piece destroyed leaves rubble
 * in its gap, site.wallRubble [[bearing, half-span]] (saved with the site, sent as the site wire's wallRubble). Only
 * drawn: the breach stays open ground. Cleared where a mended piece is finished (wallBuilt), and with the ring (razeWalls).
 */
export function wallRubble(game, site, b) {
  if (!site || !b.done || b.wr === undefined) return;
  const list = site.wallRubble ??= [];
  if (list.some((r) => Math.abs(angleOff(r[0], b.wa)) < 1e-3)) return;
  list.push([+b.wa.toFixed(4), +b.wh.toFixed(4)]);
}

/** The site wire's wallRubble: [bearing, half-span, ...] flat (undefined when there is none). */
export const rubbleWire = (site) => site.wallRubble?.length ? site.wallRubble.flat() : undefined;

/** The headquarters fell: its walls fall with it (the ruin is captured as before; a new owner builds its own). */
export function razeWalls(game, site) {
  for (const b of piecesOf(game, site)) game.removeBuilding(b);
  site.wall = 0; site.wallR = 0; site.wallRubble = undefined;   // (the destroyed base draws its own debris)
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
  // fb/citywalls2: a thin view of nearestOpening for a hostile side (the router itself now walks hostiles in through gaps)
  const e = wallIndex(game).sites.get(siteId);
  if (!e || !e.openFoe.length) return null;   // closed ring: no mouth
  const side = game.civs.find((c) => game.hostile(e.owner, c.id))?.id ?? -1;
  const o = nearestOpening(game, siteId, from.owner >= 0 && game.hostile(e.owner, from.owner) ? from.owner : side, from, def);
  return o && o.kind === 'gap' ? { x: o.inner.x, z: o.inner.z, a: o.a, outer: o.outer } : null;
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
  const edge = ix?.edge && ix.edge.length === N * 6 ? ix.edge : new Uint8Array(N * 6), edgeSite = ix?.edgeSite || new Int32Array(N * 6);
  if (ix?.any) edge.fill(0);
  ix = { ver, any: false, zoneA, zoneB, sites: new Map(), breaches: new Map(), gaps: new Map(), edge, edgeSite, owners: [], sideKeys: new Map() };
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
    // fb/citywalls2: where the ring is open, for the owner's side (a gate or a gap) and for hostiles (a gap only)
    e.openAlly = openSpans(e, false); e.openFoe = openSpans(e, true);
    if (!ix.owners.includes(e.owner)) ix.owners.push(e.owner);
  }
  game.wallIx = ix;
  return ix;
}

// ---- fb/citywalls2: the walls in the navigation graph -------------------------------------------------------------
// (user: "Make pathing a priority": walls must be in the server nav graph, gates passable for owners and allies only,
// breaches passable for all, not stop-and-retarget hacks.) The navigation asks with a side (nav.side: the mover's owner,
// -1 for a neutral test such as a placement, which sees every gate open):
//  - fine stage and motion (obstacleAt, the escape rule): a finished wall piece is solid for everyone; a finished gate is
//    solid for a side hostile to the wall's owner (gateBlocks), open to the owner and its allies;
//  - coarse hex graph (stepCost, flow fields): a hex edge whose centre line crosses a ring is closed for a side when no
//    stretch of the ring open to that side (OPEN_NEED wide or more) meets the edge's window (wallEdgeBlocked), cached per
//    edge and wall version;
//  - caches (corridors, flow fields, failed routes, bad steps) carry sideKey(side): '' when no wall owner is hostile to
//    the side (every gate open: the neutral answer, shared by all such sides), else a mask of the hostile wall owners, so
//    at most one variant per alliance pattern (FFA: per player with walls), and '' everywhere when no wall stands.
const SPAN_SAMPLES = 360, OPEN_NEED = .62, EDGE_SLACK = .35;

/** Open stretches of a ring ({ a, h } bearings): not under a finished piece (gates count as closed when `foe`). */
function openSpans(e, foe) {
  const shut = new Uint8Array(SPAN_SAMPLES), step = Math.PI * 2 / SPAN_SAMPLES, cap = WALL_HALF / e.r;
  for (const p of e.pieces) {
    if (!foe && ACTION_BUILDINGS[p.type].passable) continue;
    const lo = Math.floor((p.wa - p.wh - cap) / step), hi = Math.ceil((p.wa + p.wh + cap) / step);
    for (let k = lo; k <= hi; k++) shut[((k % SPAN_SAMPLES) + SPAN_SAMPLES) % SPAN_SAMPLES] = 1;
  }
  const out = [];
  let first = -1;
  for (let k = 0; k < SPAN_SAMPLES; k++) if (shut[k]) { first = k; break; }
  if (first < 0) return [{ a: 0, h: Math.PI }];
  for (let k = first + 1, seen = 0; seen < SPAN_SAMPLES; ) {
    const i = k % SPAN_SAMPLES;
    if (shut[i]) { k++; seen++; continue; }
    let n = 0;
    while (!shut[(i + n) % SPAN_SAMPLES] && n < SPAN_SAMPLES) n++;
    // samples i .. i + n - 1 are open: the stretch between the closed samples either side (less a sample's slack)
    const h = (n - 1) * step / 2;
    if (h * 2 * e.r >= OPEN_NEED) out.push({ a: norm((i + (n - 1) / 2) * step), h });
    k += n; seen += n;
  }
  return out;
}

/** The side's cache key for walls: '' when no wall owner is hostile to `side` (or no wall stands), else a mask. */
export function sideKey(game, side) {
  if (!game.wallsVer || side < 0) return '';
  const ix = wallIndex(game);
  if (!ix.any) return '';
  let k = ix.sideKeys.get(side);
  if (k === undefined) {
    let m = 0;
    for (let i = 0; i < ix.owners.length; i++) if (game.hostile(ix.owners[i], side)) m |= 1 << i;
    ix.sideKeys.set(side, k = m ? 'w' + m : '');
  }
  return k;
}

/** Whether a finished gate (wall piece b, passable) is closed to `side`. */
export const gateBlocks = (game, b, side) => side >= 0 && game.hostile(b.owner, side);

/**
 * Whether the coarse step t -> n (n = NB[t * 6 + d]) crosses a walled ring with no opening for `side` near the crossing.
 * Off the wall zones: one array read. Cached per edge: bit 1 worked out, 2 a ring is crossed, 4 closed to the owner's
 * side, 8 closed to hostiles.
 */
export function wallEdgeBlocked(game, t, n, d, side) {
  const ix = game.wallIx && game.wallIx.ver === (game.wallsVer || 0) ? game.wallIx : wallIndex(game);
  if (!ix.any || !ix.zoneA[t] && !ix.zoneA[n]) return false;
  const k = t * 6 + d;
  let f = ix.edge[k];
  if (!f) f = ix.edge[k] = edgeFlags(game, ix, t, n, k);
  if (!(f & 2)) return false;
  if (f & 4) return true;
  if (!(f & 8)) return false;
  const e = ix.sites.get(ix.edgeSite[k]);
  return !!e && side >= 0 && game.hostile(e.owner, side);
}

function edgeFlags(game, ix, t, n, k) {
  for (const id of [ix.zoneA[t], ix.zoneB[t], ix.zoneA[n], ix.zoneB[n]]) {
    const e = id && ix.sites.get(id);
    if (!e) continue;
    const ax = dxBetween(e.cx, TILE_X[t]), az = TILE_Z[t] - e.cz, bx = dxBetween(e.cx, TILE_X[n]), bz = TILE_Z[n] - e.cz;
    if ((ax * ax + az * az < e.r * e.r) === (bx * bx + bz * bz < e.r * e.r)) continue;
    // the window: the bearings of the hexes' shared edge (its two corners, side 1) from the ring's centre, with slack
    const mx = (ax + bx) / 2, mz = (az + bz) / 2, ex = bx - ax, ez = bz - az, el = Math.hypot(ex, ez) || 1;
    const px = -ez / el * .5, pz = ex / el * .5;
    const b1 = Math.atan2(mx + px, mz + pz), b2 = Math.atan2(mx - px, mz - pz);
    const c = b1 + angleOff(b1, b2) / 2, h = Math.abs(angleOff(b1, b2)) / 2 + EDGE_SLACK / e.r;
    const meets = (list) => list.some((o) => Math.abs(angleOff(o.a, c)) < o.h + h);
    ix.edgeSite[k] = e.site;
    return 1 | 2 | (meets(e.openAlly) ? 0 : 4) | (meets(e.openFoe) ? 0 : 8);
  }
  return 1;
}

/**
 * fb/citywalls2: where a unit of `side` at `from` gets into (or out of) walled site `siteId`: the stretch open to that
 * side nearest by bearing (a gap, or for the owner's side a gate too), as { a, inner, outer, kind: 'gap' | 'gate' } with
 * a point inside the ring (inner) and one outside (outer) a body of `def` stands on; for a hostile side with the ring
 * shut, the nearest gate to batter ({ kind: 'shut', gate, outer }). Null when the site has no standing wall. For the
 * AI's siege targeting (fb/wallpace) and the router's fallback for goals inside a hostile ring.
 */
export function nearestOpening(game, siteId, side, from, def) {
  const e = wallIndex(game).sites.get(siteId);
  if (!e) return null;
  const foe = side >= 0 && game.hostile(e.owner, side), bearing = Math.atan2(dxBetween(e.cx, from.x), from.z - e.cz);
  const pt = (a, r) => ({ x: wrapX(e.cx + Math.sin(a) * r), z: e.cz + Math.cos(a) * r });
  const list = (foe ? e.openFoe : e.openAlly).slice().sort((p, q) => Math.abs(angleOff(bearing, p.a)) - Math.abs(angleOff(bearing, q.a)));
  for (const o of list) for (const off of [0, .4, -.4]) {
    const a = o.a + off * o.h;
    const inner = game.nav.nearest(pt(a, e.r - .8), def, .5), outer = game.nav.nearest(pt(a, e.r + .9), def, .5);
    if (inner && outer) return { a, inner, outer, kind: e.gates.some((g) => onSpan(g, a)) ? 'gate' : 'gap' };
  }
  if (!foe || !e.gates.length) return null;
  let best = null, bd = Infinity;
  for (const g of e.gates) { const d = Math.abs(angleOff(bearing, g.wa)); if (d < bd) { bd = d; best = g; } }
  return { a: best.wa, gate: best, outer: game.nav.nearest(pt(best.wa, e.r + .7), def, .6) || pt(best.wa, e.r + .7), kind: 'shut' };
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
