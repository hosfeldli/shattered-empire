import { DT, H, T, W } from './constants.js';
import { droneFly } from './repairDrones.js';
import { mutableCounters } from './lateFields.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, hyp, HILL_PACE, OPEN_COST, SpatialIndex, tileAt, wrapX, trenchPosition } from './actionNavigation.js';
import { addWear, crushWreck, rubblePace } from './battlefield.js';
import { heavyPace, notePassage, pushMul } from './forestDrive.js';   // fb/forestdrive: hulls push through forest, traffic wears tracks
import { touchesWreck } from './actionNavigation.js';   // fb/rubble: which hull a vehicle is pressed against
import { flyAircraft } from './actionFlight.js';
import { slotIn } from './stepRate.js';
import { dist } from './hex.js';
import { INFANTRY } from './infantryBehaviour.js';   // posture paces (unitMotion); a circular import, read at run time only
import { FIRE } from './wildfire.js';   // R5 fire pace (read at run time only)
import { speedMul } from './actionUnitUpgrades.js';   // R49: terrain lines, sprint (read at run time)
import { transitPace } from './ruinPerks.js';   // fb/ruinperks: the metropolis's tunnels (infantry on own territory)
import { gateRefusal, nearestOpening, walledAt, wallIndex } from './cityWalls.js';   // fb/citywalls: gates are closed to hostiles

const SIDESTEPS = [.34, -.34, .66, -.66, 1.04, -1.04, 1.48, -1.48];
// fb/necks: the angles off its way at which a vehicle held by an impassable edge slides along it (unitMotion), nearest first
const SLIDES = [.5, .85, 1.2, 1.45];
const YIELD_NEAR = [];   // unitMotion: scratch for an idle ally's yield-step clearance test
// unitMotion: the longest step over a sliver of unstandable ground on a lane (matches actionNavigation LANE_STRIDE)
const LANE_HOP = .07;
const LANE_HOP_WIDE = .16, LANE_HOP_HELD = 4;   // 0.10.1: the wider hop out of a pocket at a bridge end (see unitMotion)
// Pass 5 (vehicles never block pathing). Other units and wrecks are soft obstacles for a unit with an order: they are
// avoided while a way round exists, but they never hold it. A unit whose step is refused only by a wreck hull for
// PUSH.wreck ticks drives through the wreck (wreck pass, PUSH.pass seconds, renewed while it is still inside one).
// A unit whose step is refused only by other units' bodies for PUSH.units ticks (allies) or PUSH.foes ticks (hostile
// units) passes through them (ghost) for PUSH.pass seconds. Not within PUSH.goal of its own goal, where the crowd is
// the destination and the near-arrival rules apply. A unit kept off a single-lane crossing by oncoming traffic for
// PUSH.cross ticks enters anyway (the traffic it waits for may itself be stuck).
// A wreck is pushed through after PUSH.wreckEarly ticks held by it alone when the unit's path was planned through wrecks
// (route() found no wreck-free way and tagged the path `soft`), else after PUSH.wreck ticks in a row (time for sidesteps
// and a collision re-route to find the way round first).
// fb/pathing (2026-12-23): a unit held by a wreck AND other units' bodies at once (a wreck pile at a bridge end with the
// column queued through it) never pushed through: wreckHeld counts only ticks held by a wreck alone, and the bodies
// alone never cleared, so it waited 6-12 s for the stuck ladder's escape rung (prod save 8c65de: whole columns at a
// bridge end). Held PUSH.both ticks by both, it passes both.
// fb/rubble: a tracked hull held by a wreck alone for PUSH.crush ticks crushes it flat (it becomes a scrap heap: slow ground,
// never a wall); a wheeled one shoves a light wreck (not a tank's hull) aside after PUSH.shove ticks; infantry climb over a
// wreck after PUSH.climb ticks (a wreck pass), instead of PUSH.wreck.
export const PUSH = Object.freeze({ wreck: 25, wreckEarly: 3, units: 12, foes: 25, both: 40, pass: 1.5, goal: .9, cross: 80, crossPass: 3, crush: 3, shove: 8, climb: 6 });
const HEAVY_HULL = (type) => { const t = String(type || ''); return t.includes('tank') || t === 'sp_artillery'; };
/** fb/rubble: crush (tracked) or shove (wheeled, light hulls only) the wrecks a body of radius r at (x, z) touches. */
function crushAt(game, x, z, r, tracked) {
  const t = tileAt(x, z), near = game.nav.wrecksNear(t);
  if (!near) return false;
  let any = false;
  for (const w of [...near]) {
    if (!touchesWreck(w, x, z, r + .01) || !tracked && HEAVY_HULL(w.type)) continue;
    const home = tileAt(w.x, w.z);
    let done = crushWreck(game, home, w);
    // (a wreck is listed under the hex its unit died on: its own centre's hex nearly always; else search the lists)
    if (!done) for (const [k, list] of game.wrecks) if (list.includes(w)) { done = crushWreck(game, k, w); break; }
    any ||= done;
  }
  return any;
}
// 2026-11-16: every ground unit moves ~30% slower than its definition speed (Rowen: 20-50% slower),
// and terrain only nudges pace (roads +20%, rough ground at most -20%) so a unit type keeps a consistent speed.
export const GROUND_PACE = .7;
// open ground (grass and plains, within 10% of the class's best) is one cruising speed
const TERRAIN_PACE = (c) => !Number.isFinite(c) || c >= 1 && c <= 1.1 ? 1 : 1 / Math.min(1.25, Math.max(.83, c));
export const STANCES = ['aggressive', 'defensive', 'holdFire'];
export const stanceOf = (u) => STANCES.includes(u.stance) ? u.stance : 'defensive';
// fb/jank: a structure that shoots back (an attack-move halts for it; see unitMotion)
const armedStructure = (b) => { const d = ACTION_BUILDINGS[b.type]; return !!d && (!!d.weapon || d.atk > 0 || d.range > 0); };
const angleDelta = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
const turn = (from, to, max) => {
  const d = angleDelta(from, to), value = from + Math.max(-max, Math.min(max, d));
  return Math.atan2(Math.sin(value), Math.cos(value));
};

// Scale Phase 2 (perf, exact): unitMotion's step tests for the unit being moved, as module functions over STEER (set
// once per unit before its first test) instead of closures created per unit per tick. Nothing they call re-enters
// unitMotion, and every test of a unit runs before the next unit's STEER is set. Each function is the old closure's
// body with the same tests in the same order and the same arithmetic.
//  hard / soft: the unit's own standing test at (ox, oz) with wrecks solid / soft, once worked out by canMoveXZ for
//  this unit this tick (1 stands, 2 not; 0 unknown). The unit does not move, and no building, wreck or nav mode
//  changes, between its tests, so the answer is the same each time canMove would ask it.
const STEER = { game: null, nav: null, u: null, def: null, near: null, ghost: false, home: false, ox: 0, oz: 0, hard: 0, soft: 0, r2: Infinity, gates: false, gate: null, blocker: null, last: 0, dt: 0 };

/** Old unitsOk(x, z): no other unit's body is entered (or the step leaves it no deeper). */
function steerUnits(x, z) {
  const S = STEER, def = S.def;
  if (def.air || S.ghost) return true;
  const game = S.game, u = S.u, near = S.near, home = S.home, ox = S.ox, oz = S.oz, r2 = S.r2;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v === u || v.hp <= 0) continue;
    // Scale Phase 3: `near` may be a wider query (the vehicle's look-ahead); only the step query's units are tested
    if (dxBetween(ox, v.x) ** 2 + (v.z - oz) ** 2 > r2) continue;
    // allied() is a pure lookup, asked only where its answer is used
    const r = (def.radius + ACTION_UNITS[v.type].radius) * (home && game.allied(u.owner, v.owner) ? .5 : 1) + .016;
    // fb/jank: a unit still to move in this pass is tested where its own step will take it (its last velocity over this
    // unit's step), so a follower is no longer refused by the man ahead only because it is moved first (unit order): the
    // stop-start of a marching block (every other tick refused, then a catch-up step)
    let vx = v.x, vz = v.z;
    if (v.motionTo < S.last && v.goal && (v.vx !== 0 || v.vz !== 0)) { vx = wrapX(v.x + v.vx * S.dt); vz = v.z + v.vz * S.dt; }
    const after = dxBetween(x, vx) ** 2 + (vz - z) ** 2;
    if (!(after >= r * r || after > dxBetween(ox, vx) ** 2 + (vz - oz) ** 2 + .000001)) { S.blocker = v; return false; }
  }
  return true;
}

/** Old groundOk(x, z, soft): nav.canMove(u, x, z, def), with wrecks soft when `soft`. */
function steerGround(x, z, soft) {
  const ok = steerGround0(x, z, soft), S = STEER;
  // fb/citywalls2: a gate is solid for a hostile in the navigation itself (nav.side, set per unit in unitMotion); a step
  // it refused is told apart here (the gate the unit is pressing into), for gateRefused
  if (!ok && S.gates && !S.gate) S.gate = gateRefusal(S.game, S.u, S.u.x, S.u.z, x, z, S.def.radius);
  return ok;
}
function steerGround0(x, z, soft) {
  const S = STEER, nav = S.nav, u = S.u, def = S.def;
  if (!soft || def.air) {
    nav.fromStand = 0;
    const ok = nav.canMoveXZ(u.x, u.z, x, z, def, S.hard);
    if (nav.fromStand) S.hard = nav.fromStand;
    return ok;
  }
  nav.softWrecks = true;
  try {
    nav.fromStand = 0;
    const ok = nav.canMoveXZ(u.x, u.z, x, z, def, S.soft);
    if (nav.fromStand) S.soft = nav.fromStand;
    return ok;
  } finally { nav.softWrecks = false; }
}

/**
 * fb/citywalls: unit u is pressing into a gate of a hostile walled city (closed to it in the navigation: fb/citywalls2,
 * nav.side). The router knows the gates are shut, so a fresh route (once the ring is open somewhere, through the gap;
 * bound past the city, round it) is tried first, at most every 4 s. No way in and the goal inside this ring: a unit that
 * can damage buildings attacks the gate and goes on to its goal once the gate falls (u.tacticalResume); one that cannot
 * halts. No way at all otherwise: it halts. Handled at most once a second (u.wallAt), so never a route a tick.
 */
function gateRefused(game, u, def, g) {
  if (u.attack === g.id || !u.goal) return;
  const since = game.time - (u.wallAt || -Infinity);
  if (since < 1) return;
  u.wallAt = game.time;
  const goal = u.goal, inside = walledAt(game, goal);
  const path = since > 4 ? game.nav.route(u, goal, def) : null;
  // (route() only answers a real way: through a gate closed to u it finds none)
  if (path?.length) { u.path = path; u.blocked = 0; u.navVer = game.nav.terrainVersion; return; }
  // fb/jank: refused again within 4 s of a re-route that found a way (the unit only brushed the gate on its way round to
  // a breach): it keeps to that way; it batters the gate only when a route attempt found none (a storm group's flank
  // stopped to shoot at the gate beside the breach it was walking to)
  if (since <= 4) return;
  if (inside && inside.site === g.site) {
    stopUnit(game, u);
    if (def.weapon && !def.defensiveOnly) { u.attack = g.id; u.mode = 'assault'; u.tacticalResume = { goal }; u.tacticalUntil = game.time + 120; }
    return;
  }
  if (since > 4) stopUnit(game, u, true);
}

/** Old allowed(x, z). */
/** A tile of a bridge deck (a crossing of nav's traffic control), read after nav.beginTraffic built them this tick. */
function onDeck(nav, t) { return !!nav.crossings?.size && nav.crossings.has(t); }

function steerAllowed(x, z, wreckPass) { return steerGround(x, z, wreckPass) && steerUnits(x, z); }

/** Old near.some(...) of the push-through: a living hostile unit among `near` within the step query (r2 from u). */
function foeNear(game, u, near, r2) {
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v !== u && v.hp > 0 && dxBetween(u.x, v.x) ** 2 + (v.z - u.z) ** 2 <= r2 && !game.allied(u.owner, v.owner)) return true;
  }
  return false;
}

export function ownedUnits(game, civ, ids) {
  if (!Array.isArray(ids)) return [];
  const group = [];
  for (const id of new Set(ids.slice(0, 1024))) {
    const u = game.units.get(id);
    if (u?.owner === civ.id) group.push(u);
  }
  return group;
}

function assign(game, u, goal, opts, path) {
  // Pass 3: a new order replaces a queued group route (groupRouteStep); fb/qamove: a queued one waits behind it
  const behind = !!(opts.queue && u.groupJob);
  if (u.groupJob && !behind) u.groupJob = 0;
  const order = { goal, mode: opts.mode, facing: opts.facing ?? null, path, convoy: opts.convoy || 0, convoySpeed: opts.convoySpeed || 0, ...(opts.capture && { capture: opts.capture }) };
  if (opts.queue && (u.goal || u.airOrder || u.attack || u.captureWait != null || behind)) {
    if (u.orders.length >= 8) return false;
    u.orders.push(order); return true;
  }
  if (!opts.queue && !opts.job) u.orders.length = 0;   // fb/qamove: a group route's own turn keeps what was queued after it
  u.airOrder = null;
  u.attack = opts.attack || null;   // fb/qamove: a group approach to an attack target keeps it (attackOrder)
  u.formation = opts.formation || 0;
  u.braced = opts.facing != null;
  u.coverAnchor = null;
  u.manned = false;
  u.tacticalResume = null;
  u.tacticalUntil = 0;
  u.alignFacing = null;
  u.pursuit = null;
  if (u.grounded) u.grounded = false;
  startOrder(game, u, order);
  orderBegun(game, u, opts.mode);
  return true;
}

/**
 * fb/pathing (2026-12-23), telemetry: ground move orders begun and how they ended (game.navStats.moves, sent per minute in
 * server_match_minute.nav_counters as moves.started / moves.arrived / moves.short). A halt at the end of the order
 * (stopUnit with advance) within 1 + 2r of its goal is an arrival, further off a short halt (the near / close rules, a
 * path that ran out); give-ups are stuck.gaveUp. The order's goal is remembered by identity (nav.orderGoals), so a
 * chase's stand-off spot never counts. A few operations per order.
 */
function orderBegun(game, u, mode) {
  if (PATH_DIAG.on) PATH_DIAG.start(game, u, mode || 'move');
  if (!u.goal || ACTION_UNITS[u.type].air) return;
  if (!game.nav?.orderGoals) return;
  game.nav.orderGoals.add(u.goal);
  moveStats(game).started++;
}
const moveStats = (game) => (game.navStats ??= {}).moves ??= { started: 0, arrived: 0, short: 0 };

/**
 * Pathing probe hook (fb/pathing, tools/path-probe.mjs): off in play. When on, start(game, u, mode) is told of every new
 * move order a unit begins (assign, a queued order taken up), gaveUp(game, u) of every stuck-ladder give-up and
 * stop(game, u, advance) of every halt of a unit with a goal (stopUnit).
 */
export const PATH_DIAG = { on: false, start: null, gaveUp: null, stop: null, held: null };

function startOrder(game, u, order) {
  // 2026-11-20: a capture order (order.capture: the site id) holds the queue at the site until the capture is decided
  u.captureSite = order.capture || 0; u.captureWait = null;
  if (order.kind === 'attack') {
    const target = game.units.get(order.target) || game.buildings.get(order.target);
    u.goal = null; u.path = []; u.target = 0;
    u.mode = 'assault'; u.attack = target?.hp > 0 ? target.id : null;
    if (!u.attack && u.orders.length) startOrder(game, u, u.orders.shift());
    return;
  }
  u.goal = order.goal;
  u.path = order.path || game.nav.route(u, order.goal, ACTION_UNITS[u.type]);
  // NAV_REDESIGN (no silent failure): a goal with no route is not a reason to stand still. The best way that exists
  // (nav.fallback: the nearest standable spot, the coarse corridor, or the nearest reachable ground in the unit's own
  // region) is taken instead; the reason is counted in game.navStats (fallbackGoal / fallbackFine / fallbackCut).
  let shut = 0;
  if (!u.path) { const fb = game.nav.fallback(u, order.goal, ACTION_UNITS[u.type]); u.path = fb.path || []; shut = fb.reason === 'walls' ? fb.gate : 0; }
  u.mode = order.mode;
  // fb/citywalls2: the goal is inside a hostile ring with no gap: the way leads to its nearest gate, which a unit that can
  // damage buildings batters (going on to the goal once it falls, u.tacticalResume); one that cannot waits before it
  const sdef = ACTION_UNITS[u.type];
  if (shut && sdef.weapon && !sdef.defensiveOnly) { u.attack = shut; u.mode = 'assault'; u.tacticalResume = { goal: order.goal }; u.tacticalUntil = game.time + 120; }
  u.destinationFacing = order.facing;
  u.blocked = 0;
  u.convoy = order.convoy || 0; u.convoySpeed = order.convoySpeed || 0;
  // stuck recovery (stallCheck): a fresh order starts a fresh ladder
  u.stall = 0; u.stallAx = u.x; u.stallAz = u.z; u.stallWx = u.stallWz = null; u.stallBest = Infinity;
  u.stuckReplans = 0; u.blockedReplans = 0; u.stuckEpisodes = 0; u.navVer = game.nav.terrainVersion; u.goalBest = Infinity; u.goalStall = 0;
  settleRoute(game, u);   // Pass 6: a deferred route of the old order is not wanted any more
}

// Pass 6 (routing budget): deferrable routes ask nav.mayRoute first. DEFERRED is what budgetRoute returns when the tick's
// budget is spent: the caller keeps the unit doing what it was doing and asks again later (actionNavigation.ROUTE_BUDGET).
export const DEFERRED = false;
// a goal this close in a straight, clear line is walked to without a search, budget or not (route() would return the same)
const DIRECT = 2.5;

/** A deferrable route for unit u: a path, null (no way there) or DEFERRED. */
export function budgetRoute(game, u, from, to, def, strict = false) {
  const nav = game.nav;
  if (def.air || nav.mayRoute(u)) return strict ? strictRoute(game, from, to, def) : nav.route(from, to, def);
  if (distance(from, to) < DIRECT && nav.canStand(to.x, to.z, def) && nav.line(from, to, def)) return [to];
  return DEFERRED;
}

/** Forget a unit's pending deferred route (a new order, a halt). */
function settleRoute(game, u) {
  if (u.replanWant) u.replanWant = 0;
  if (u.routeWait != null) game.nav.unqueue(u);
}

// fb/polishmove (gate fell on the order's tick): a resumed goal with no route (a formation slot inside a court, on a
// building) halted the unit where it stood, so a group battering a gate stopped short of the city when it fell. It
// takes the best way that exists instead, as startOrder does (nav.fallback); a ring still shut to it: the gate in the way.
function resumeFallback(game, u, goal) {
  const def = ACTION_UNITS[u.type], fb = game.nav.fallback(u, goal, def);
  if (fb.reason === 'walls' && fb.gate && def.weapon && !def.defensiveOnly && game.buildings.get(fb.gate)?.hp > 0) {
    u.goal = null; u.attack = fb.gate; u.mode = 'assault'; u.tacticalResume = { goal }; u.tacticalUntil = game.time + 120;
    return [];
  }
  return fb.path || [];
}

export function stopUnit(game, u, advance = false) {
  if (PATH_DIAG.on && u.goal) PATH_DIAG.stop?.(game, u, advance);
  if (u.goal && game.nav?.orderGoals?.delete(u.goal) && advance) {
    const r = ACTION_UNITS[u.type].radius, d = distance(u, u.goal);
    moveStats(game)[d <= 1 + 2 * r ? 'arrived' : 'short']++;
  }
  u.goal = null;
  settleRoute(game, u);
  u.convoy = 0;
  u.path = [];
  u.vx = u.vz = u.speed = 0;
  u.settle = SETTLE.ticks;   // fb/jank: ease out of any body it stopped in (settleStep)
  if (advance && u.destinationFacing != null) {
    if (ACTION_UNITS[u.type].move === 'infantry') u.yaw = u.destinationFacing;
    else u.alignFacing = u.destinationFacing;
  }
  u.destinationFacing = null;
  u.mode = u.mode === 'move' ? 'guard' : u.mode;
  if (!advance) { u.tacticalResume = null; u.tacticalUntil = 0; u.alignFacing = null; }
  if (advance && u.tacticalResume) {
    const resume = u.tacticalResume;
    u.tacticalResume = null; u.tacticalUntil = 0;
    if (resume.goal) {
      u.goal = resume.goal;
      const path = budgetRoute(game, u, u, resume.goal, ACTION_UNITS[u.type]);
      // Pass 6: deferred, the unit heads straight for its goal until the route comes (stallCheck, u.replanWant)
      if (path === DEFERRED) { u.path = [resume.goal]; u.replanWant = 1; } else u.path = path || resumeFallback(game, u, resume.goal);
    }
    return;
  }
  // 2026-11-20 (queued capture): arrived at a site it was sent to capture, with more orders queued: it stays until the
  // capture is decided (captureWaitStep), then goes on
  if (advance && u.captureSite && u.orders.length && capturePending(game, u, game.time)) { u.captureWait = game.time; return; }
  if (advance && u.orders.length) {
    const next = u.orders.shift();
    next.path = null;
    startOrder(game, u, next);
    orderBegun(game, u, next.mode);
  }
}

// N5 (perf): an order onto ground cut off from the unit (another island, across an unbridged river) made
// every unit exhaust a full A* search, twice. Once one route of a group order has failed, the connected
// land regions (nav.componentOf, built lazily) are consulted: when the unit and its slot lie in different
// regions the coarse search cannot succeed, so route() would only fall back to a straight line; that line
// test is all that is run. The result is identical to route()'s, without the search.
function groupRoute(game, from, to, d, ctx) {
  if (ctx) ctx.far = false;
  if (ctx && !d.air && (ctx.failed || game.nav.components?.[d.move])) {
    const ca = game.nav.componentOf(tileAt(from.x, from.z), d), cb = game.nav.componentOf(tileAt(to.x, to.z), d);
    if (ca >= 0 && cb >= 0 && ca !== cb) {
      const stats = game.navStats ??= {};
      stats.cutOff = (stats.cutOff || 0) + 1;
      return game.nav.canStand(to.x, to.z, d) && game.nav.line(from, to, d) ? [to] : null;
    }
  }
  // Pass 5: within one group order, a slot hex no corridor could thread from a start hex (the fine stage failed: a
  // pocket, a crowded court) is not searched again for the other members starting in the same hex. Late in a match
  // these repeated slot failures were all of the remaining failed routes (~190 a game minute, ~1 s of route time).
  const cls = d.move === 'infantry' ? 0 : d.move === 'wheeled' ? 1 : 2;
  const pair = ctx && !d.air ? tileAt(from.x, from.z) * 4194304 + tileAt(to.x, to.z) * 4 + cls : -1;
  if (pair >= 0 && ctx.fine?.has(pair)) { const stats = game.navStats ??= {}; stats.slotMemo = (stats.slotMemo || 0) + 1; return null; }
  // Pass 6: this class already failed from this start hex on the way (not at its slot), in this order: so would any slot
  const start = ctx && !d.air ? tileAt(from.x, from.z) * 4 + cls : -1;
  if (start >= 0 && ctx.away?.has(start)) { const stats = game.navStats ??= {}; stats.awayMemo = (stats.awayMemo || 0) + 1; ctx.far = true; return null; }
  if (ctx && !d.air) { const shared = shareRoute(game, from, to, d, ctx); if (shared) { shareLead(ctx, from, shared); return shared; } }
  const path = game.nav.route(from, to, d);
  if (path && ctx && !d.air) shareLead(ctx, from, path);
  if (!path && ctx && !d.air) {
    ctx.failed = true;
    if (game.nav.lastFail === 'fine') {
      (ctx.fine ??= new Set()).add(pair);
      // Pass 6: where the fine stage failed: more than SLOT_NEAR hexes from the slot (a lane on the way, a blocked
      // bridge deck), another slot nearby fails at the same step. Late in a match each such member cost six failed
      // routes (three slots, then three more in the wider ring), the largest share of all route time.
      const slot = tileAt(to.x, to.z), ft = game.nav.failTiles || [];
      ctx.far = ft.length > 0 && ft.every((t) => dist(t, slot) > SLOT_NEAR);
      if (ctx.far) (ctx.away ??= new Set()).add(start);
    }
  }
  return path;
}

// Scale Phase 2, round 4 (shared group routes): members of one group order start side by side and end in neighbouring
// formation slots, so a full route each (coarse search, corridor, fine stage) mostly repeated the first member's work
// (~20 ms a tick at 8k units: queued group-order members were half of all routes). A member whose start lies within
// SHARE.start of a routed member of the same order (a leader: same movement class) and whose slot lies within SHARE.goal
// of that member's goal joins the leader's current path: a straight line test from its own start to the furthest of the
// leader's first SHARE.join waypoints it can reach, the leader's waypoints, then a line test from one of the last
// SHARE.join waypoints that sees its own slot (a leader with a smaller body: every leg in between is line-tested for this
// body too). Any failed test falls back to the member's own route. Leaders are kept as unit ids (ctx.leads, the last
// SHARE.leads), read from live units (position, goal, path), and a queued job saves them (job.leads), so a restored match
// routes its queue exactly as the original did. Deterministic: member order, saved state only.
const SHARE = Object.freeze({ leads: 12, start: 4, goal: 3, join: 4 });
/** Remember the member routing from `from` (its own position) as a leader of this order. */
function shareLead(ctx, from, path) {
  if (path.length < 2 || !Number.isInteger(from.id) || !ctx.leads) return;
  const leads = ctx.leads;
  const at = leads.indexOf(from.id);
  if (at >= 0) leads.splice(at, 1);
  else if (leads.length >= SHARE.leads) leads.shift();
  leads.push(from.id);
}
// fb/polishmove (2026-12-28, the order-line tangle): a member joining a leader's route converged onto the leader's own
// line and fanned out to its slot at the end, so the group's routes crossed one another (move-scenarios pathCross). It
// now first tries a lane beside the leader: each of the leader's waypoints shifted by the member's offset from the
// leader, eased from its offset at the start to its slot's offset from the leader's slot along the way (slots assigned
// without crossings: uncrossSlots), every leg line-tested for this body. A lane that does not fit (a gate, a breach, a
// bridge) falls back to the join below, where converging is right. Short leader routes only (SHARE_LANE waypoints).
const SHARE_LANE = 24;
function laneRoute(nav, L, P, from, to, d) {
  const last = P.length - 1;
  if (last < 1 || last > SHARE_LANE) return null;
  let total = 0, px = L.x, pz = L.z;
  for (let k = 0; k <= last; k++) { total += hyp(dxBetween(px, P[k].x), P[k].z - pz); px = P[k].x; pz = P[k].z; }
  if (total < .05) return null;
  const end = P[last], o0x = dxBetween(L.x, from.x), o0z = from.z - L.z, o1x = dxBetween(end.x, to.x), o1z = to.z - end.z;
  if (!nav.canStand(to.x, to.z, d)) return null;
  const path = [];
  let run = 0, prev = from;
  px = L.x; pz = L.z;
  for (let k = 0; k < last; k++) {
    run += hyp(dxBetween(px, P[k].x), P[k].z - pz); px = P[k].x; pz = P[k].z;
    const t = run / total, ox = o0x + (o1x - o0x) * t, oz = o0z + (o1z - o0z) * t;
    let q = { x: wrapX(P[k].x + ox), z: P[k].z + oz };
    if (!nav.canStand(q.x, q.z, d) || !nav.line(prev, q, d)) return null;
    path.push(q); prev = q;
  }
  if (!nav.line(prev, to, d)) return null;
  path.push(to);
  if (P.soft) path.soft = true;
  return path;
}
function shareRoute(game, from, to, d, ctx) {
  const leads = ctx.leads;
  if (!leads?.length) return null;
  const nav = game.nav, st = game.navStats ??= {};
  for (let li = leads.length - 1; li >= 0; li--) {
    const L = game.units.get(leads[li]);
    if (!L || L === from || L.hp <= 0 || !L.goal) continue;
    const LD = ACTION_UNITS[L.type], P = L.path, last = P.length - 1;   // P[last] is the leader's goal (its slot)
    if (LD.air || LD.move !== d.move || last < 1) continue;
    const sx = dxBetween(L.x, from.x), sz = from.z - L.z, gx = dxBetween(L.goal.x, to.x), gz = to.z - L.goal.z;
    if (sx * sx + sz * sz > SHARE.start * SHARE.start || gx * gx + gz * gz > SHARE.goal * SHARE.goal) continue;
    const lane = laneRoute(nav, L, P, from, to, d);
    if (lane) { st.routeLane = (st.routeLane || 0) + 1; return lane; }
    let j = -1;
    for (let k = Math.min(SHARE.join, last) - 1; k >= 0; k--) if (nav.line(from, P[k], d)) { j = k; break; }
    if (j < 0) continue;
    if (!nav.canStand(to.x, to.z, d)) return null;
    let e = -1;
    for (let k = last - 1; k >= j && k >= last - SHARE.join; k--) if (nav.line(P[k], to, d)) { e = k; break; }
    if (e < 0) continue;
    // a leader with a smaller body: its legs between the join and the end are checked for this body too
    if (LD.radius < d.radius) {
      let ok = true;
      for (let k = j; k < e && ok; k++) ok = nav.line(P[k], P[k + 1], d);
      if (!ok) continue;
    }
    const path = P.slice(j, e + 1);
    path.push(to);
    if (P.soft) path.soft = true;
    st.routeShared = (st.routeShared || 0) + 1;
    return path;
  }
  return null;
}

function candidate(game, u, point, reserved, max, start = u, preview = false, ctx = null) {
  const d = ACTION_UNITS[u.type], near = [];
  if (d.move === 'infantry') point = trenchPosition(game, point, u.owner, .55) || point;
  // 2026-11-18: in a crowded court (a developed base) the nearest free spot can be a pocket between
  // structures that this hull cannot drive into. Try a few other spots (each failed one excluded) before
  // leaving the unit behind; bounded, so an unreachable order still costs at most `tries` searches.
  const failed = [], tries = d.air ? 1 : 3;
  for (let k = 0; k < tries; k++) {
    const slot = game.nav.nearest(point, d, max, (x, z) => {
      if (d.air) return true;
      if (failed.some((f) => (x - f.x) ** 2 + (z - f.z) ** 2 < .36)) return false;
      // Scale Phase 2 (perf, exact): distance(o, {x, z}) written out (the same hypot), no point object per slot
      return reserved.query(x, z, .65, near).every((o) => hyp(dxBetween(o.x, x), z - o.z) >= o.radius + d.radius + .06);
    });
    if (!slot) { if (ctx && k === 0) ctx.noRoom = true; return null; }
    const path = groupRoute(game, start, slot, d, ctx);
    if (!path) { failed.push(slot); if (ctx?.far) break; continue; }   // Pass 6: failed on the way: no other slot helps
    if (!d.air && !preview) reserved.add({ ...slot, radius: d.radius });
    return { slot, path };
  }
  return null;
}

// 2026-11-20: an exact order whose formation slot has no free ground for this hull within EXACT_SLOT (the slot lands on
// the objective's headquarters, or the members placed before took the room) widens to EXACT_ROOM instead of leaving the
// unit behind with no order (a tank's slot on an HQ: a 68-unit assault left it standing at home). Only when there was
// no room at all: a slot that was found but could not be reached is not retried further out.
const EXACT_SLOT = .45, EXACT_ROOM = 1.55;
function routeSlot(game, u, p, reserved, opts, routing) {
  if (routing) { routing.far = false; routing.noRoom = false; }
  // fb/citywalls2: a slot inside a hostile ring with no gap (its gates closed to this side in the navigation): the slot is
  // the front of its nearest gate, and the member batters that gate (assignPick) instead of taking ground beside the wall
  if (game.wallsVer && !ACTION_UNITS[u.type].air) {
    const ring = walledAt(game, p);
    if (ring && game.hostile(ring.owner, u.owner)) {
      const o = nearestOpening(game, ring.site, u.owner, u, ACTION_UNITS[u.type]);
      if (o?.kind === 'shut') {
        // fb/polishmove: a crowd at the gate widens the search (members left with no order stood at home), and the goal
        // kept to resume is standing ground near the slot (a raw slot on a court building had no route once the gate fell)
        const pick = candidate(game, u, o.outer, reserved, 1.55, u, false, routing) || candidate(game, u, o.outer, reserved, 3.1, u, false, routing);
        if (pick) { pick.gate = o.gate.id; pick.goal = game.nav.nearest(p, ACTION_UNITS[u.type], 1.55) || { x: p.x, z: p.z }; return pick; }
        // no way to the gate's front either: the member still takes the order (startOrder: the best way there, or the
        // gate in the way) instead of standing at home with none, so it goes on in when the ring opens (wallOpenedStep)
        return { slot: game.nav.nearest(p, ACTION_UNITS[u.type], 1.55) || { x: p.x, z: p.z }, path: null };
      }
    }
  }
  if (opts.exact) return candidate(game, u, p, reserved, EXACT_SLOT, u, false, routing) || (!!routing?.noRoom && candidate(game, u, p, reserved, EXACT_ROOM, u, false, routing));
  return candidate(game, u, p, reserved, 1.55, u, false, routing) || (!routing?.far && candidate(game, u, p, reserved, 3.1, u, false, routing));
}
// Pass 6: a group route that failed farther than this (hexes) from its slot failed on the way there (groupRoute)
const SLOT_NEAR = 2;

// Pass 3 (perf, late game): an AI final assault or a large player selection used to route every member in the tick the
// order was given (40-80 fine routes: 400-900 ms ticks). The first `now` members are routed at once; the rest follow
// `perTick` a tick, oldest order first. Deterministic: the queue is part of the saved state (persist.js) and is worked
// at a fixed point of the tick (the start of unitMotion).
// `aiTick`: an AI plan that has already routed this many members in the tick (several group orders in one plan: an
// expansion sends many small groups) queues the members of its further orders whole, placed or not.
// Pass 6: `min`: queued members routed each tick even when the tick's routing budget (actionNavigation.ROUTE_BUDGET) is
// spent; past that they wait for a tick with budget left.
export const GROUP_ROUTE = Object.freeze({ now: 24, perTick: 16, aiTick: 48, min: 4 });

/** Routes queued members of earlier group orders, at most GROUP_ROUTE.perTick a tick (`span` ticks: a step's motion pass). */
export function groupRouteStep(game, span = 1) {
  const jobs = game.groupJobs;
  if (!jobs?.length) return;
  let budget = GROUP_ROUTE.perTick * span, routed = 0;
  while (budget > 0 && jobs.length) {
    if (routed >= GROUP_ROUTE.min && game.nav.budgetLeft() <= 0) break;   // Pass 6
    const job = jobs[0];
    // members still waiting for this job (alive, not given another order since); a member given a new move/deploy
    // order (assign) or a field order (ActionGame.command) has its groupJob cleared
    const live = job.rest.filter(([id]) => game.units.get(id)?.groupJob === job.id && game.units.get(id).hp > 0);
    if (!live.length) { jobs.shift(); continue; }
    const take = live.slice(0, budget);
    job.rest = live.slice(take.length);
    budget -= take.length;
    const members = take.map(([id]) => game.units.get(id));
    const reserved = new SpatialIndex(.70);
    for (const [x, z, radius] of job.slots) reserved.add({ x, z, radius });
    game.nav.beginBatch();
    try {
      // the flow field is primed for every member still to come, as the original order primed it for the whole group
      game.nav.primeGroup([...members, ...job.rest.map(([id]) => game.units.get(id)).filter(Boolean)], job);
      const routing = { failed: job.failed, leads: job.leads ??= [] };   // round 4: shared routes (shareRoute)
      for (let i = 0; i < take.length; i++) {
        // Pass 6: the tick's routing budget is spent: the rest of this chunk goes back to the front of the job
        if (routed >= GROUP_ROUTE.min && game.nav.budgetLeft() <= 0) { job.rest = take.slice(i).concat(job.rest); budget = 0; break; }
        routed++;
        const u = members[i]; u.groupJob = 0;
        const pick = routeSlot(game, u, { x: take[i][1], z: take[i][2] }, reserved, job.opts, routing);
        if (!pick && job.opts.unknown) { unknownGoal(game, u, { x: job.x, z: job.z }, job.opts); continue; }   // VISION
        if (!pick) { leftBehind(game, u, { x: job.x, z: job.z }, job.opts); continue; }   // fb/qamove
        if (!ACTION_UNITS[u.type].air) job.slots.push([pick.slot.x, pick.slot.z, ACTION_UNITS[u.type].radius]);
        assignPick(game, u, pick, job.opts);
      }
      job.failed = routing.failed;
      game.nav.activeFlows.clear();
    } finally { game.nav.endBatch(); }
    if (!job.rest.length) jobs.shift();
  }
}

// fb/polishmove (2026-12-28, user: tanks stopped short of the city when the gate fell on the tick they were ordered
// through it): an order planned while a ring was shut keeps the plan it got: members battering another gate of the
// ring (routeSlot, gateRefused) went on battering it, and members whose route stopped short of a goal inside the ring
// (nav.fallback) halted at the wall. When a wall piece or gate is removed (ActionGame.removeBuilding sets
// game.wallOpened) the next motion pass re-plans the orders it concerns: a member battering a piece of that ring with a
// goal to resume takes the new way in at once when there is one (at most WALL_REPLAN routes; the rest keep battering
// and resume as before when their gate falls), and a member whose goal or route end lies within the ring's reach asks
// for a whole new route through the routing budget (u.replanWant 3, stallCheck; its old route kept if none is found).
// One scan of the units per opening, a rare event.
const WALL_REPLAN = 48;
export function wallOpenedStep(game) {
  const o = game.wallOpened;
  game.wallOpened = undefined;
  const reach = o.r + 3, reach2 = reach * reach;
  let routes = 0;
  for (const u of game.units.values()) {
    if (u.hp <= 0 || u.inside) continue;
    const def = ACTION_UNITS[u.type];
    if (def.air) continue;
    if (u.attack && u.tacticalResume?.goal && !u.goal) {
      const b = game.buildings.get(u.attack);
      if (!b || b.wr === undefined || b.id === o.piece || hyp(dxBetween(b.wcx, o.x), b.wcz - o.z) > .5) continue;
      if (routes >= WALL_REPLAN) continue;
      routes++;
      const goal = u.tacticalResume.goal, path = game.nav.route(u, goal, def);
      if (!path?.length) continue;
      u.attack = null; u.tacticalResume = null; u.tacticalUntil = 0;
      u.goal = goal; u.path = path; u.blocked = 0; u.navVer = game.nav.terrainVersion; u.wallAt = 0;
      continue;
    }
    if (!u.goal || u.replanWant) continue;
    const end = u.path.length ? u.path[u.path.length - 1] : u;
    const gx = dxBetween(o.x, u.goal.x), gz = u.goal.z - o.z, ex = dxBetween(o.x, end.x), ez = end.z - o.z;
    if (gx * gx + gz * gz > reach2 && ex * ex + ez * ez > reach2) continue;
    // a route that already ends at its goal inside the ring's reach was planned with the way open: kept
    if (u.path.length && distance(end, u.goal) < .5 && gx * gx + gz * gz > o.r * o.r) continue;
    u.replanWant = 3;
  }
}

/** assign() for a routed slot; fb/citywalls2: a slot at a shut gate (routeSlot) attacks that gate, the order's own point kept to resume. */
function assignPick(game, u, pick, opts) {
  if (!assign(game, u, pick.slot, opts, pick.path)) return false;
  const d = ACTION_UNITS[u.type];
  if (pick.gate && !opts.queue && d.weapon && !d.defensiveOnly) { u.goal = null; u.path = []; u.attack = pick.gate; u.mode = 'assault'; u.tacticalResume = { goal: pick.goal }; u.tacticalUntil = game.time + 120; }
  return true;
}

/**
 * fb/qamove (2026-12-28): a member whose slot search found no way there (a slot in a pocket of a crowded court, a corridor
 * the fine stage could not thread past the members placed before it) was left standing with its old order: in the
 * harness's capture of an enemy base, 1 to 5 of 20 to 50 members never moved. In the order's own land region it now takes
 * the best way that exists toward the order's point (nav.routeOrNearest: the point, the nearest standable spot, the
 * coarse corridor), as startOrder does for a single unit. Another region (a river with no bridge) is still refused with
 * its reason. At most LEFT_MAX such routes an order (a chunk of a queued one).
 */
const LEFT_MAX = 24;
function leftBehind(game, u, point, opts) {
  const d = ACTION_UNITS[u.type], nav = game.nav;
  if (d.air) return false;
  const ca = nav.componentOf(tileAt(u.x, u.z), d);
  if (ca < 0 || ca !== nav.componentOf(tileAt(point.x, point.z), d)) return false;
  const r = bestWay(nav, u, point, d);
  if (!r.path?.length) return false;
  (game.navStats ??= {}).leftBehind = (game.navStats.leftBehind || 0) + 1;
  return assign(game, u, r.goal || { x: point.x, z: point.z }, opts, r.path);
}

/** VISION: a member of an order into undiscovered ground with no route there: the nearest reachable ground toward it. */
function unknownGoal(game, u, point, opts) {
  const d = ACTION_UNITS[u.type], nav = game.nav;
  // fb/qamove: a point this body cannot stand on (water) failed one route per member before the fallback (telemetry
  // counted those as failed player routes); the fallback is asked at once, as route() would have failed ('goal')
  let r = bestWay(nav, u, point, d);
  // fb/qamove (2026-12-28): a point far out over water or on another island, beyond the rings nav.fallback searches,
  // gave no way at all: the member took the point as its goal with an empty path and never moved (24 of 25 units in
  // the harness's clicks on undiscovered sea). It now heads for the furthest ground of its own region on the straight
  // line toward the point (the shore that way), as a player expects
  if (!r.path?.length && !d.air) { const s = shoreToward(game, u, point, d); if (s) r = s; }
  return assign(game, u, r.goal || { x: point.x, z: point.z }, opts, r.path || []);
}
/** nav.routeOrNearest, without first routing to a point this body cannot stand on (route() fails it at once: 'goal'). */
function bestWay(nav, u, point, d) {
  if (!d.air && !nav.canStand(point.x, point.z, d)) { nav.lastFail = 'goal'; return nav.fallback(u, point, d); }
  return nav.routeOrNearest(u, point, d);
}
const SHORE_STEP = .75, SHORE_SAMPLES = 160;
function shoreToward(game, u, point, d) {
  const nav = game.nav, ca = nav.componentOf(tileAt(u.x, u.z), d);
  if (ca < 0) return null;
  const dx = dxBetween(u.x, point.x), dz = point.z - u.z, len = hyp(dx, dz);
  if (len < 1) return null;
  const n = Math.min(SHORE_SAMPLES, Math.ceil(len / SHORE_STEP));
  let best = null;
  for (let i = 1; i <= n; i++) {
    const t = i / n, x = wrapX(u.x + dx * t), z = u.z + dz * t, tile = tileAt(x, z);
    if (tile >= 0 && nav.componentOf(tile, d) === ca && nav.canStand(x, z, d)) best = { x, z };
  }
  if (!best || distance(u, best) < 1) return null;
  const path = nav.route(u, best, d);
  return path?.length ? { path, goal: best } : null;
}

/**
 * True while unit u should stay at the site of its capture order (u.captureSite) before its next queued order: the site
 * exists, has no headquarters, is not yet held by u's side, u can capture (def.capture) and stands in the zone, and it
 * has waited less than twice the capture time plus 30 s (a zone contested for ever does not hold the queue for ever).
 */
export function capturePending(game, u, since) {
  const site = game.siteById?.get(u.captureSite), def = ACTION_UNITS[u.type];
  if (!site || site.hq || !def.capture) return false;
  if (site.owner >= 0 && (site.owner === u.owner || game.allied(site.owner, u.owner))) return false;
  if (distance(u, site) > site.radius) return false;
  return game.time - since <= (site.captureTime || 20) * 2 + 30;
}

/** A unit waiting at a site it was capturing: once the capture is decided (taken, lost, left), its next order starts. */
function captureWaitStep(game, u) {
  if (u.orders.length && capturePending(game, u, u.captureWait)) return;
  u.captureWait = null; u.captureSite = 0;
  if (!u.orders.length) return;
  const next = u.orders.shift();
  next.path = null;
  startOrder(game, u, next);
  orderBegun(game, u, next.mode);
}

/**
 * aimarch (2026-12-23): the point of a ground group order, moved off ground its bulkiest member cannot stand on (a large
 * rock, a settlement centre disc, a wall, water) to the nearest point it can, within GOAL_SNAP, in the same land region
 * for that member's movement class when there is one. Traced in the AI ops probe: a fifth of the AI's march waypoints,
 * every capture and picket order (a site's centre disc), every withdrawal (the headquarters itself) and a fifth of the
 * factories' rally points lay on such ground; a group sent there stood strung out round a point none of it could reach,
 * and an approach march waiting for its body to gather there waited for minutes. The point unchanged when it is standable
 * or nothing standable is near (the slots then find their own ground, as before), and for exact orders (a capture: the
 * slots are placed round the point itself).
 */
export const GOAL_SNAP = 2.5;
export function standPoint(game, point, ground) {
  let big = ACTION_UNITS[ground[0].type];
  for (let i = 1; i < ground.length; i++) { const d = ACTION_UNITS[ground[i].type]; if (d.radius > big.radius) big = d; }
  const nav = game.nav;
  if (nav.canStand(point.x, point.z, big)) return point;
  const t = tileAt(point.x, point.z), comp = t >= 0 ? nav.componentOf(t, big) : -1;
  const same = comp > 0 ? (x, z) => nav.componentOf(tileAt(x, z), big) === comp : null;
  return nav.nearest(point, big, GOAL_SNAP, same) || (same && nav.nearest(point, big, GOAL_SNAP)) || point;
}

// fb/polishmove (2026-12-28, trailer s10_storm3: group order lines crossed in a tangle): the rank sort above keeps a
// block's arrangement only while the group stands as a block; a column, a blob or a line at an angle to the move left
// members heading for slots across each other. Pairwise exchange (2-opt) on the straight-line distances from member to
// slot: two members whose lines to their slots cross always swap for a shorter total (triangle inequality), so passes
// until nothing improves leave no crossing pair. Bounded passes, deterministic, O(n^2) a pass, no allocation. The slot
// order (front row first, routed first) is kept: only which member takes which slot changes.
// fb/qamove (2026-12-28, move-scenarios overlap: river 33 -> 158, rubble 234 -> 405 once the exchange came in): a swap
// between two ranks gave a member further back the slot in the rank ahead, so it had to overtake the other on the way,
// and where the group funnels (a bridge, a gap in rubble, a breach) the two drove through each other. Members of one rank
// still swap freely (the sideways crossings are the tangle); across ranks a swap is taken only when the member given the
// forward slot is not more than UNCROSS_BEHIND behind the other along the line of travel (rows[i]: the rank of slot i,
// front first; along(u): u's position along the line of travel). Without rows: every swap, as before.
const UNCROSS_PASSES = 6, UNCROSS_BEHIND = .3;
export function uncrossSlots(units, pts, rows = null, along = null) {
  const n = units.length;
  if (n < 2) return 0;
  const d = (u, p) => hyp(dxBetween(u.x, p.x), p.z - u.z);
  let swaps = 0;
  for (let pass = 0; pass < UNCROSS_PASSES; pass++) {
    let changed = false;
    for (let i = 0; i < n - 1; i++) {
      for (let j = i + 1; j < n; j++) {
        const a = units[i], b = units[j], pa = pts[i], pb = pts[j];
        // slot i is in the rank ahead of slot j's (i < j, ranks front first): b would take the forward slot
        if (rows && rows[i] !== rows[j] && along(b) < along(a) - UNCROSS_BEHIND) continue;
        if (d(a, pb) + d(b, pa) < d(a, pa) + d(b, pb) - 1e-6) { units[i] = b; units[j] = a; changed = true; swaps++; }
      }
    }
    if (!changed) break;
  }
  return swaps;
}

export function moveGroup(game, group, point, opts = {}) {
  if (!group.length) return { error: 'Select units to give an order.' };
  game.nav.beginBatch();
  try { return moveGroupBatched(game, group, point, opts); } finally { game.nav.endBatch(); }
}

function moveGroupBatched(game, group, point, opts) {
  const ground = group.filter((u) => !ACTION_UNITS[u.type].air), air = group.filter((u) => ACTION_UNITS[u.type].air);
  if (ground.length && !opts.exact) point = standPoint(game, point, ground);   // aimarch (exact orders place their own slots round the point)
  game.nav.primeGroup(group, point);
  // The formation faces from the group's centre to the destination (not from whichever unit was listed first).
  const base = ground[0] || air[0], members = ground.length ? ground : air;
  let cx = 0, cz = 0;
  for (const u of members) { cx += dxBetween(base.x, u.x); cz += u.z - base.z; }
  const centre = { x: base.x + cx / members.length, z: base.z + cz / members.length };
  const a = Math.atan2(dxBetween(centre.x, point.x), point.z - centre.z);
  const sideX = Math.cos(a), sideZ = -Math.sin(a), fx = Math.sin(a), fz = Math.cos(a);
  const cols = Math.max(1, Math.ceil(Math.sqrt(ground.length * 1.5)));
  const rows = Math.ceil(ground.length / cols);
  const spacing = Math.max(.43, ...ground.map((u) => ACTION_UNITS[u.type].radius * 2 + .11));
  const reserved = new SpatialIndex(.70);
  let placed = 0;
  // Slots keep the group's arrangement: the units furthest along the line of travel take the front row,
  // left-to-right order is preserved, so paths do not cross and early arrivals never wall in later ones.
  const along = (u) => dxBetween(centre.x, u.x) * fx + (u.z - centre.z) * fz;
  const across = (u) => dxBetween(centre.x, u.x) * sideX + (u.z - centre.z) * sideZ;
  ground.sort((p, q) => along(q) - along(p) || p.id - q.id);
  for (let r = 0; r < rows; r++) {
    const row = ground.slice(r * cols, (r + 1) * cols).sort((p, q) => across(p) - across(q) || p.id - q.id);
    ground.splice(r * cols, row.length, ...row);
  }
  // A group moves at its slowest member's pace (lagging members may catch up; see unitMotion).
  const convoy = ground.length > 1 && !opts.formation ? (game.nextConvoy = (game.nextConvoy || 0) + 1) : 0;
  const convoySpeed = convoy ? Math.min(...ground.map((u) => ACTION_UNITS[u.type].speed)) * GROUND_PACE : 0;
  const orderOpts = convoy ? { ...opts, convoy, convoySpeed } : opts;
  const routing = { failed: false, leads: [] }, left = [];
  // Pass 3 (perf, late game): a large group is routed GROUP_ROUTE.now units at a time. Once a member is placed, the
  // rest are queued in game.groupJobs and routed GROUP_ROUTE.perTick a tick (groupRouteStep), in the same order and
  // against the same reserved slots. Waiting members keep their current order until their turn.
  const ai = !!game.civs[ground[0]?.owner]?.isAI, spent = game.groupSpent ??= { tick: -1, n: 0 };
  if (spent.tick !== game.tickN) { spent.tick = game.tickN; spent.n = 0; }
  const defer = Array.isArray(game.groupJobs) && (ground.length > GROUP_ROUTE.now || ai) ? [] : null, slots = defer ? [] : null;
  if (slots) { const add = reserved.add.bind(reserved); reserved.add = (o) => { slots.push([o.x, o.z, o.radius]); add(o); }; }
  const pts = new Array(ground.length);
  for (let i = 0; i < ground.length; i++) {
    const row = Math.floor(i / cols), width = Math.min(cols, ground.length - row * cols);
    const side = (i % cols - (width - 1) * .5) * spacing, forward = ((rows - 1) * .5 - row) * spacing;
    pts[i] = { x: point.x + sideX * side + fx * forward, z: point.z + sideZ * side + fz * forward };
  }
  const ranks = new Array(ground.length);
  for (let i = 0; i < ground.length; i++) ranks[i] = Math.floor(i / cols);
  uncrossSlots(ground, pts, ranks, along);   // fb/polishmove; fb/qamove: no overtaking across ranks
  for (let i = 0; i < ground.length; i++) {
    const u = ground[i], p = pts[i];
    // Pass 6: an AI's order also queues its further members once the tick's routing budget is spent (one placed first)
    // fb/qamove: a busy member of a large queued order (on its way, or still waiting on an earlier group route) takes the
    // order into its queue at once, with no route now (it is routed when taken up: startOrder). Deferred into a job, it
    // took it only when the job reached it, after any order queued in the meantime: a Shift-click pair of captures ran
    // in the wrong order for most of the group, and a member waiting on an earlier route lost that route's order.
    if (defer && opts.queue && (u.groupJob || u.goal || u.airOrder || u.attack || u.captureWait != null)) { if (assign(game, u, p, orderOpts, null)) placed++; continue; }
    if (defer && (placed && i >= GROUP_ROUTE.now || ai && spent.n >= GROUP_ROUTE.aiTick || ai && placed && game.nav.budgetLeft() <= 0)) { defer.push([u.id, p.x, p.z]); continue; }
    spent.n++;
    // a crowded destination (a base court, a bridgehead) widens the slot search instead of leaving the unit behind
    const pick = routeSlot(game, u, p, reserved, opts, routing);
    if (!pick) { left.push(u); continue; }
    if (assignPick(game, u, pick, orderOpts)) placed++;
  }
  if (defer?.length) {
    const id = game.nextGroupJob = (game.nextGroupJob || 0) + 1;
    // fb/qamove: what a deferred member had queued belongs to the order this one replaces (a queued job keeps it)
    for (const [uid] of defer) { const m = game.units.get(uid); m.groupJob = id; if (!opts.queue) m.orders.length = 0; }
    game.groupJobs.push({ id, x: point.x, z: point.z, opts: { ...orderOpts, job: 1 }, rest: defer, slots, failed: routing.failed, leads: routing.leads.slice() });
    placed += defer.length;   // reported as placed: each is routed within a few ticks (or left where it is)
  }
  for (let i = 0; i < air.length; i++) {
    const u = air[i], offset = (i - (air.length - 1) / 2) * Math.min(.32, 4 / air.length);
    const goal = game.nav.nearest({ x: point.x + sideX * offset, z: point.z + sideZ * offset }, ACTION_UNITS[u.type], .67);
    if (!goal) continue;
    if (assign(game, u, goal, opts, [goal])) placed++;
  }
  game.nav.activeFlows.clear();
  // VISION (2026-11-20): an order into ground the player has never discovered must not reveal whether that ground can
  // be reached (water, cliffs, a cut-off island). Members with no route there head for the best way that exists
  // (nav.routeOrNearest: the nearest reachable ground toward it) and the order is answered as placed, with no note.
  if (opts.unknown) {
    for (const u of left) if (unknownGoal(game, u, point, orderOpts)) placed++;
    return { placed, blocked: group.length - placed };
  }
  // fb/qamove: members with no slot route take the best way toward the point in its region (leftBehind)
  if (left.length) {
    let tries = 0, k = 0;
    for (const u of left) { if (tries++ < LEFT_MAX && leftBehind(game, u, point, orderOpts)) placed++; else left[k++] = u; }
    left.length = k;
  }
  // NAV_BRIDGES (2026-11-18): say why vehicles stayed behind when only a road (a bridge) would let them through
  let crossing = 0;
  if (left.length) {
    const goalTile = tileAt(point.x, point.z);
    for (const u of left) if (game.nav.needsCrossing(u.tile, goalTile, ACTION_UNITS[u.type])) crossing++;
  }
  const why = crossing ? `${crossing === 1 ? 'A vehicle' : crossing + ' vehicles'} cannot cross there without a bridge: build a road across the river (or marsh) first.` : null;
  if (!placed) return { error: why || 'No selected unit can reach that ground: the way is blocked (water, cliffs, structures or wrecks).', ...(crossing && { code: 'bridge' }) };
  return { placed, blocked: group.length - placed, ...(crossing && { crossing, note: why }) };
}

/**
 * {c:'reach', units, point} -> { t:'ack', reach: { ok, all, reachable, units, reason } }.
 * Cheap (connected-region lookup, no route search). Without units it answers for `move`
 * ('infantry' | 'wheeled' | 'tracked', default infantry).
 */
export function reachQuery(game, group, point, move = 'infantry') {
  const ground = group.filter((u) => !ACTION_UNITS[u.type].air);
  const air = group.length - ground.length;
  const probes = ground.length ? ground : group.length ? [] : [{ x: point.x, z: point.z, probe: { move: ['infantry', 'wheeled', 'tracked'].includes(move) ? move : 'infantry', radius: .14 } }];
  let reachable = air, blocked = 0, crossing = 0;
  const goalTile = tileAt(point.x, point.z);
  for (const u of probes) {
    const def = u.probe || ACTION_UNITS[u.type];
    const r = game.nav.reachability(u.probe ? { x: u.x, z: u.z, unknown: true } : u, point, def);
    if (r === 'ok') reachable++; else if (r === 'blocked') blocked++;
    else if (!u.probe && game.nav.needsCrossing(tileAt(u.x, u.z), goalTile, def)) crossing++;
  }
  const total = probes.length + air;
  // 'bridge' (NAV_BRIDGES.md): every unit that cannot reach is a vehicle a road across a river or marsh would let through
  const reason = reachable === total ? null : blocked ? 'impassable' : crossing === total - reachable ? 'bridge' : 'unreachable';
  return { reply: { t: 'ack', reach: { ok: reachable > 0, all: reachable === total, reachable, units: total, reason, ...(crossing && { crossing }) } } };
}

function polyline(points) {
  const segments = [];
  let length = 0;
  for (let i = 1; i < points.length; i++) {
    const a = points[i - 1], b = points[i];
    const dx = dxBetween(a.x, b.x), dz = b.z - a.z, len = hyp(dx, dz);
    if (len < .015) continue;
    segments.push({ a, dx, dz, len, at: length });
    length += len;
  }
  return { segments, length };
}

function frontPoint(front, t, rear, reverse) {
  const seg = front.segments.find((s) => t <= s.at + s.len) || front.segments.at(-1);
  const u = Math.max(0, Math.min(1, (t - seg.at) / seg.len));
  const normal = reverse ? -1 : 1;
  const fx = -seg.dz / seg.len * normal, fz = seg.dx / seg.len * normal;
  return { x: wrapX(seg.a.x + seg.dx * u - fx * rear), z: seg.a.z + seg.dz * u - fz * rear, facing: Math.atan2(fx, fz) };
}

export function deployLine(game, group, points, opts) {
  game.nav.beginBatch();
  try { return deployLineBatched(game, group, points, opts); } finally { game.nav.endBatch(); }
}

function deployLineBatched(game, group, points, opts) {
  const line = polyline(points);
  if (line.length < .12 || line.length > 145) return { error: 'Draw a battle line across valid ground.' };
  game.nav.primeGroup(group, points[Math.floor(points.length / 2)]);
  const rows = [[], [], []];
  for (const u of group) {
    const d = ACTION_UNITS[u.type];
    if (!d.air) rows[d.cat === 'artillery' || d.cat === 'support' && !d.capture ? 2 : d.move === 'infantry' ? 0 : 1].push(u);
  }
  const reserved = new SpatialIndex(.7), placements = [], overflow = [], routing = { failed: false, leads: [] };
  let unreachable = 0, placed = 0;
  for (let row = 0; row < rows.length; row++) {
    const list = rows[row];
    if (!list.length) continue;
    const first = line.segments[0], last = frontPoint(line, line.length, 0, opts.reverse);
    const dx = dxBetween(first.a.x, last.x), dz = last.z - first.a.z;
    list.sort((a, b) => (dxBetween(b.x, a.x) * dx + (a.z - b.z) * dz) || a.id - b.id);
    const space = row === 0 ? .40 : .60, fit = Math.min(list.length, Math.floor(line.length / space) + 1);
    const width = Math.min(line.length, Math.max((fit - 1) * space, line.length * .82));
    for (let i = 0; i < list.length; i++) {
      const u = list[i];
      if (i >= fit) { overflow.push(u.id); continue; }
      const at = fit === 1 ? line.length * .5 : (line.length - width) * .5 + i * width / (fit - 1);
      const p = frontPoint(line, at, row === 0 ? 0 : row === 1 ? .64 : 1.3, opts.reverse);
      const start = opts.queue && u.goal ? u.goal : u;
      const pick = candidate(game, u, p, reserved, .52, start, false, routing);
      // VISION (2026-11-20): a line slot on undiscovered ground is shown as placed (its reachability is unseen terrain)
      if (!pick && opts.unknown?.(p)) {
        placements.push([u.id, p.x, p.z, p.facing, 1]); placed++;
        if (!opts.preview) unknownGoal(game, u, p, { ...opts, facing: p.facing, unknown: undefined });
        continue;
      }
      if (!pick) { placements.push([u.id, p.x, p.z, p.facing, 0]); unreachable++; continue; }
      placements.push([u.id, pick.slot.x, pick.slot.z, p.facing, distance(p, pick.slot) > .15 ? 2 : 1]);
      placed++;
      if (!opts.preview) assign(game, u, pick.slot, { ...opts, facing: p.facing }, pick.path);
    }
  }
  game.nav.activeFlows.clear();
  if (!opts.preview && !placed) return { error: 'No ground units fit that battle line.' };
  return { reply: { t: 'ack', deploy: { label: 'frontage', placed, unreachable, overflow, positions: placements } } };
}

// NAV_BRIDGES (2026-11-18, late game): a chase that found no firing spot (the target across a river, inside a compound,
// on a cliff) is not tried again for the same target position for CHASE_BACKOFF ticks. Attack orders and attack-moves
// re-chase every 9 ticks per unit, and each attempt is up to five route searches: with many units facing an
// unreachable target this was a standing repath storm that grew with the armies.
const CHASE_BACKOFF = 40;
// fb/jank (telemetry, match 96d292: 2,552 of 4,321 combat routes failed in one 10-minute block, almost all 'coarse'): a
// target the coarse router cannot reach (behind walls, in a pocket, past the search bound) is not reached from any of
// the stand-off spots round it either, and a target shuffling about by a metre reset the back-off. A hard failure
// stops the spot loop, and backs off longer for a target that stays near where it failed.
const CHASE_HARD_BACKOFF = 120, CHASE_HARD_NEAR2 = 9, CHASE_HARD_UNIT2 = 2.25;
const HARD_FAILS = new Set(['coarse', 'cut', 'memo']);
export function chase(game, u, target, range) {
  const d = ACTION_UNITS[u.type], len = distance(u, target);
  // inside a minimum range (def.minRange) the unit backs off: the stand-off spots below lie at range * .72 from the target
  if (len <= range * .90 && len >= (d.minRange || 0) && game.nav.clearShot(u, target)) return;
  const f = u.chaseFail;
  if (f && game.tickN - f.tick < CHASE_BACKOFF && (f.x - target.x) ** 2 + (f.z - target.z) ** 2 < 1 && (f.ux - u.x) ** 2 + (f.uz - u.z) ** 2 < 1) return;
  if (f && f.hard && game.tickN - f.tick < CHASE_HARD_BACKOFF && (f.x - target.x) ** 2 + (f.z - target.z) ** 2 < CHASE_HARD_NEAR2 && (f.ux - u.x) ** 2 + (f.uz - u.z) ** 2 < CHASE_HARD_UNIT2) return;
  u.chaseFail = null;
  // fb/qamove: members chasing one target from the same side spread over a band of stand-off spots (by id) instead of
  // all taking the same five and shoving for them
  const a = Math.atan2(dxBetween(target.x, u.x), u.z - target.z) + ((u.id % 7) - 3) * .07, k = range * (.64 + (u.id % 5) * .04);
  const angles = [0, .55, -.55, 1.08, -1.08];
  let hard = false;
  for (const delta of angles) {
    const p = { x: wrapX(target.x + Math.sin(a + delta) * k), z: target.z + Math.cos(a + delta) * k };
    const spot = game.nav.nearest(p, d, .50);
    if (!spot || !d.air && !game.nav.clearShot(spot, target)) continue;
    const path = budgetRoute(game, u, u, spot, d);
    if (path === DEFERRED) return DEFERRED;   // Pass 6: asked again on the unit's next chase turn
    if (!path) { if (!d.air && HARD_FAILS.has(game.nav.lastFail)) { hard = true; break; } continue; }
    startOrder(game, u, { goal: spot, mode: 'assault', path });
    return;
  }
  u.chaseFail = { tick: game.tickN, x: target.x, z: target.z, ux: u.x, uz: u.z, hard };
}

/**
 * fb/qamove (2026-12-28, user: "Moving large groups of units will often result in them not moving or only a few moving,
 * especially with objective moves"). A player's right-click on an enemy unit or structure ({c:'attack'}) used to leave
 * every member to find its own way: each chased the target on its own combat turn (one in nine ticks), only while the
 * target was in sight that tick, through the routing budget, to the same five stand-off spots. In a 30-minute match
 * replay, 186 units ordered onto a guard post 18 away: 17 % moved in the first 2 s; the post dropped out of sight for 2 s
 * after the order and nobody moved at all in that time. Members further than ATTACK_GROUP from the target now march
 * there as one group order (moveGroup: shared, queued routes and formation slots round the target, mode assault) with
 * the attack kept: on the way each stops where it can hit (actionCombat), and closes in itself once at its slot. A
 * member's u.chase marks the approach ({x, z, approach}): it does not chase on its own while marching, and goes on into
 * the target's ground if the target falls first. Returns the members that got the approach.
 */
export const ATTACK_GROUP = Object.freeze({ far: 6, min: 2 });
export function attackOrder(game, group, target) {
  const far = group.filter((u) => !ACTION_UNITS[u.type].air && distance(u, target) > ATTACK_GROUP.far);
  for (const u of group) u.chase = { x: target.x, z: target.z };   // what it saw: where to look if it is lost (attackLost)
  if (far.length < ATTACK_GROUP.min) return 0;
  const r = moveGroup(game, far, { x: target.x, z: target.z }, { mode: 'assault', attack: target.id });
  if (r.error) return 0;
  for (const u of far) if (u.attack === target.id && (u.goal || u.groupJob)) u.chase = { x: target.x, z: target.z, approach: 1 };
  return r.placed || 0;
}

/**
 * fb/qamove: a unit whose attack target is an enemy unit out of sight (actionCombat, on its combat turn) goes to where it
 * last chased it (u.chase); there, the target still unseen, the attack is dropped and it holds there. A unit with no
 * such spot (an attack set without a chase) waits for the target to show, as before.
 */
export function attackLost(game, u, def) {
  const c = u.chase;
  if (!c || def.air || u.groupJob || u.goal) return;
  if (distance(u, c) > 1.2 + def.radius) {
    const spot = game.nav.nearest(c, def, .9);
    const path = spot && budgetRoute(game, u, u, spot, def);
    if (path === DEFERRED) return;
    if (path?.length) { startOrder(game, u, { goal: spot, mode: 'assault', path }); return; }
  }
  u.attack = null; u.chase = null;
}

// Scale Phase 2, round 2: activity tiers. A ground unit cruising along its route in quiet country (no other side's unit
// or structure in the 5 x 5 presence cells around it, i.e. none within ~16-24 units; not blocked, not within 3 of its
// goal, not on a single-lane crossing, not in a convoy, not chasing a target, not reversing, ghosting or pushing past a
// wreck) runs its motion every second tick with a doubled time step, on ticks of its own parity ((tick + id) % 2).
// Everything near the enemy, in a crowd or arriving keeps the full rate. Positions still change every 0.2 s (the
// snapshot rate), so clients see the same motion. Deterministic (tick, id and simulation state only); it changes exact
// positions, so the stateHash differs from the full-rate integration (a deliberate, documented change).
const PRESENCE_CELL = 8;
const PRESENCE = { mask: null, nx: 0, nz: 0, teamBit: [] };
function presenceMark(o) {
  const P = PRESENCE, bits = P.teamBit;
  const bit = o.owner >= 0 && o.owner < bits.length ? bits[o.owner] : 1 << 31;
  const ix = Math.floor(o.x / PRESENCE_CELL), iz = Math.floor(o.z / PRESENCE_CELL);
  if (ix >= 0 && ix < P.nx && iz >= 0 && iz < P.nz) P.mask[ix * P.nz + iz] |= bit;
}
function buildPresence(game) {
  const P = PRESENCE;
  if (!P.mask) { P.nx = Math.ceil(W * Math.sqrt(3) / PRESENCE_CELL) + 2; P.nz = Math.ceil(H * 1.5 / PRESENCE_CELL) + 2; P.mask = new Uint32Array(P.nx * P.nz); }
  P.mask.fill(0);
  const bits = P.teamBit, civs = game.civs;
  bits.length = civs.length;
  for (let i = 0; i < civs.length; i++) { const t = civs[i]?.team; bits[i] = Number.isInteger(t) && t >= 0 && t < 31 ? 1 << t : 1 << 31; }
  // Scale Phase 3: units only. With 4,000 structures spread over the map every 40 x 40 block held some other side's
  // building, so no unit ever cruised (measured: 0 of ~6,000 moving units a tick); structures do not move into a
  // unit's way, and turrets engage through the combat step whatever the motion rate.
  for (const u of game.units.values()) if (u.hp > 0 && !u.inside) presenceMark(u);
}
/** True when any side other than `bit` has a unit in the presence cell holding (x, z) (round 4: own cell only). */
function hostileHere(x, z, bit) {
  const P = PRESENCE, ix = Math.floor(x / PRESENCE_CELL), iz = Math.floor(z / PRESENCE_CELL);
  return ix >= 0 && ix < P.nx && iz >= 0 && iz < P.nz && (P.mask[ix * P.nz + iz] & ~bit) !== 0;
}
// Scale Phase 2, round 4: the tier no longer asks for empty country, only for "not in contact": no target, no shot fired
// or taken in the last CONTACT_S seconds, not suppressed / pinned by behaviour (paceMul), no hostile unit in the unit's own
// presence cell; as before not blocked, ghosting or passing a wreck (the stuck ladder counts those units' ticks). Measured
// before: ~550 moving units a tick were held at full rate only because another side's unit stood 8-16 away (marching
// past each other's bases, armies crossing), with no target and no combat.
const CONTACT_S = 2.5;
const CRUISE_SLOW = 1;   // Round 6: u/s; faster cruisers move every 2-tick step (see the activity tier in unitMotion)
const ARC_ERR = 1.1;   // unitMotion: a tracked hull rolls round a corner below this heading error (rad), pivots above it
// AI follow-up pass (2026-12-19, "vehicles wedged at their factory exit or base centre for 30-40 s"): a wheeled vehicle
// turns from rest at only .1 rad/s (it rolls round, it does not turn on the spot), so one parked nose-in against a wall
// (the headquarters' court, a facility front, a bunker) whose next waypoint lay behind or beside it pressed into the wall
// while it crept round, and every stuck-ladder waypoint that flipped the side it turned to started the turn again: 30-40 s
// wedged, about 6 a match. Held BACK.held ticks with BACK.err of heading error and open ground behind, it now backs out
// (a three-point turn): up to BACK.time at BACK.pace of its pace, nose swinging toward the way it wants to go, until it
// faces within BACK.done of it. Not again within BACK.cooldown of the last back-out's end.
const BACK = Object.freeze({ held: 6, err: .6, time: 1.8, pace: .5, done: .3, cooldown: 1.5, probe: .12 });
// fb/jank: the lane look-ahead past touching (vehicle / on foot), the gap under which a follower eases off, the share of
// its own pace an ally ahead must make to be followed (slower ones are passed), the swerve of a man on foot (rad)
const FOLLOW = Object.freeze({ lookVehicle: .23, lookFoot: .16, tight: .10, useful: .7, swerveFoot: .5 });
// fb/jank: an ally ahead moving on at least QUEUE.along (u/s) along the way is queued behind: steps of these fractions
const QUEUE = Object.freeze({ along: .02, creep: [.5, .2] });
const WEDGE_TURN = .6;   // rad/s: a wedged wheeled vehicle's shuffle-round turn (see unitMotion)
function cruising(game, u) {
  // Scale Phase 3: convoy members cruise too (the convoy pace reads distances to the goal, not the tick rate)
  if (u.blocked || u.reverse === true || u.backUntil > game.time || u.path.length < 2 || u.ghostUntil > game.time || u.wreckPassUntil > game.time || u.crossPassUntil > game.time) return false;
  if (u.target || game.time - u.lastCombat < CONTACT_S || u.paceMul > 0 && u.paceMul !== 1) return false;
  const g = u.goal, gx = dxBetween(u.x, g.x), gz = g.z - u.z;
  if (gx * gx + gz * gz < 9) return false;
  const nav = game.nav;
  if (nav.crossings.size && (!nav.crossTile || nav.crossOdd || nav.crossTile[u.tile] === 1)) return false;
  const bit = u.owner >= 0 && u.owner < PRESENCE.teamBit.length ? PRESENCE.teamBit[u.owner] : 1 << 31;
  return !hostileHere(u.x, u.z, bit);
}

/** The convoy's pace record, rolled over to this tick (lead: last tick's nearest member distance to its slot). */
function convoyOf(game, id, phase) {
  const convoys = game.convoys ??= new Map();
  let cv = convoys.get(id);
  if (!cv) { cv = { lead: Infinity, next: Infinity, tick: phase }; convoys.set(id, cv); }
  if (cv.tick !== phase) { cv.lead = cv.next; cv.next = Infinity; cv.tick = phase; }
  return cv;
}

/**
 * Unit motion for one step (Round 6, adaptive tick rate, sim/stepRate.js). span 1: the classic tick. span 2: the first
 * tick of a 2-tick step; ground units integrate through both ticks (the step's window phase .. phase + 1). span 0: the
 * second tick of such a step; ground units have moved through it already, aircraft fly (they fly every tick).
 */
export function unitMotion(game, span = 1) {
  try { unitMotion0(game, span); } finally { game.nav.side = -1; }   // fb/citywalls2: the side set per unit (STEER) ends with the pass
}

function unitMotion0(game, span) {
  const near = [], index = game.movers;
  // span 0: the mover index is the one the step's first tick built, kept current by its moves (index.moved)
  if (span === 0) {
    for (const u of game.units.values()) {
      if (u.inside) continue;
      const def = ACTION_UNITS[u.type];
      if (!def.air) continue;
      if (def.drone) { droneFly(game, u); continue; }   // 2026-12-23: a repair drone flies itself (repairDrones.js)
      if (u.tacticalResume && game.time >= u.tacticalUntil) stopUnit(game, u, true);
      flyAircraft(game, u, def, stopUnit);
    }
    return;
  }
  index.clear();
  for (const u of game.units.values()) if (!ACTION_UNITS[u.type].air && !u.inside) index.add(u);
  buildPresence(game);
  const phase = game.tickN, last = phase + span - 1;   // the ticks this pass moves ground units through
  let convoySwept = false;
  game.nav.beginTraffic(game.units);
  groupRouteStep(game, span);   // Pass 3: queued members of large group orders
  if (game.wallOpened) wallOpenedStep(game);   // fb/polishmove
  // Scale Phase 3: per-tick motion counters (navStats: motionIdle / Skip / Steps / Side / Blocked), for the scale bench
  let nIdle = 0, nSkip = 0, nSteps = 0, nSide = 0, nBlocked = 0;
  const wix0 = game.wallsVer ? wallIndex(game) : null, wix = wix0?.any ? wix0 : null;   // fb/citywalls: gates (steerGround)
  for (const u of game.units.values()) {
    if (u.inside) continue;   // W4: garrisoned squads do not move (actionGarrison.js)
    u.waitingCrossing = false;
    const def = ACTION_UNITS[u.type];
    if (u.tacticalResume && game.time >= u.tacticalUntil) stopUnit(game, u, true);
    // aircraft fly their own flight model: banked turns and attack runs, smooth rotor flight (actionFlight.js)
    if (def.air) { if (def.drone) droneFly(game, u); else flyAircraft(game, u, def, stopUnit); continue; }   // repair drones: repairDrones.js
    if (!u.goal) {
      if (u.settle > 0) settleStep(game, u, def, index, near, span);
      if (u.captureWait != null) captureWaitStep(game, u);
      if (u.alignFacing != null) { u.yaw = turn(u.yaw, u.alignFacing, DT * span * 1.25); if (Math.abs(angleDelta(u.yaw,u.alignFacing)) < .015) u.alignFacing = null; }
      u.vx = u.vz = u.speed = 0; nIdle++; continue;
    }
    // W2: crew-served guns (def.setup) halt for their target even while an attack-move has turned them aside
    // (tacticalResume), at the full range they acquire at (+.45), stay set up while the target is only hidden
    // by battlefield smoke. Direct-fire guns (def.setupHold) also keep their position for a moment after a shot, so
    // they retarget once the target dies instead of packing up and walking into the enemy (mortars still re-lay).
    if (!def.air && (!u.tacticalResume || def.setup) && u.mode === 'assault') {
      const target = u.target && (game.units.get(u.target) || game.buildings.get(u.target));
      // fb/jank (2026-12-27, "storm group slow to reach a breach, sometimes never"): an attack-moving unit halted for
      // every target in range, buildings included, so the first men through a breach stopped in its mouth to shoot the
      // depot beyond and the whole storm group piled up behind them, pushing through each other (probe: 0 of 4 assaults
      // got 90% of the group inside the walls). It now halts only for what fights back (units, armed structures) and for
      // a crew-served gun; an unarmed building is fired on while it walks on (the assault pace). A unit an ally behind it
      // is pressing against (u.pressedUntil: queued behind it, held) walks on too instead of holding the gap.
      if (target && (game.time - u.lastCombat < 2.1 || def.setup && (u.setupUntil || u.deployed)) &&
        distance(u, target) < def.range + (def.setup ? .45 : 0) && (game.sees(game.civs[u.owner], target) || def.setup && u.deployed) &&
        (def.setup || !(u.pressedUntil > game.time) && (target.isUnit || armedStructure(target)))) { u.vx = u.vz = u.speed = 0; continue; }
      if (def.setupHold && u.deployed && game.time - u.lastCombat < def.setupHold) { u.vx = u.vz = u.speed = 0; continue; }
    }
    // R30: a deployed launcher (def.pack, the missile battery) stows its pod and raises its jacks before it drives off
    // (u.packUntil, game time); one caught part-way through its set-up packs for the time it had spent deploying
    if (def.pack && (u.deployed || u.setupUntil || u.packUntil > game.time)) {
      if (u.deployed || u.setupUntil) {
        const spent = u.deployed ? def.pack : Math.min(def.pack, Math.max(0, def.setup - (u.setupUntil - game.time)));
        u.deployed = false; u.setupUntil = 0; u.packUntil = game.time + spent;
      }
      if (u.packUntil > game.time) { u.vx = u.vz = u.speed = 0; continue; }
    }
    // Blight (REQUESTS.md): a ground unit pinned by a Leaper's pounce (u.pinnedUntil, game time) does not move; it may fire
    if (u.pinnedUntil > game.time) { u.vx = u.vz = u.speed = 0; continue; }
    // Scale Phase 2, round 2: activity tier (see cruising): on its parity step a cruiser moves through this step and the
    // next (2 x the step's dt), on the other step it rests. Round 6 (adaptive tick rate): u.motionTo is the last tick a
    // unit's motion has been integrated through, so every step moves a unit through exactly the ticks it has not moved
    // through yet: a cruiser's parity step runs one step ahead, a 2-tick step (span 2) moves the others through both of
    // its ticks, and a unit changing tier or rate neither loses nor repeats a tick. dt = DT x those ticks (1-4).
    // Parity is by step: (tick + id) at 1-tick steps, (tick / 2 + id) at 2-tick steps. At 2-tick steps only cruisers up to
    // CRUISE_SLOW rest (their 0.4 s step stays under ~0.4 units, what a 0.2 s cruiser step was at 10 Hz).
    const prev = u.motionTo >= phase - 1 ? u.motionTo : phase - 1;
    const odd = (span === 1 ? phase + u.id : (phase >> 1) + u.id) & 1;
    let cover = last;
    if (!odd && (span === 1 || u.speed <= CRUISE_SLOW) && cruising(game, u)) cover = last + span;
    const ticks = cover - prev;
    if (ticks <= 0) {
      // a resting convoy member still counts toward its convoy's lead distance (as when every member moved each tick)
      if (u.convoy && u.convoySpeed) { const cv = convoyOf(game, u.convoy, phase); cv.next = Math.min(cv.next, distance(u, u.goal)); }
      nSkip++; continue;
    }
    u.motionTo = cover;
    const dt = DT * ticks;
    // Scale Phase 3 (activity tier, blocked units): a unit held 4+ ticks in a row (a jam, a queue at a bridge) tries to
    // move on ticks of its own parity only (5 Hz); between them it stays blocked: its counters and its stuck ladder run as
    // before, so push-through and replans come at the same tick counts. In a jam each try was up to a dozen standing and
    // body tests (step, lane hop, eight sidesteps, push-through) per unit per tick.
    // Round 6: by step parity, so at 2-tick steps a held unit tries every other step (2.5 Hz), counting the ticks it waits
    if (u.blocked >= 4 && odd && !(u.ghostUntil > game.time)) {
      u.blocked += ticks; nBlocked++; nSkip++;
      stallCheck(game, u, def);
      continue;
    }
    let p = u.path[0];
    if (!p) { stopUnit(game, u, true); continue; }
    const vehicle = !def.air && def.move !== 'infantry';
    // Vehicle motion (REQUESTS.md, motion agent, round 4): pure-pursuit look-ahead. A vehicle aims at the point LOOK
    // along its path (clamp(speed * .6, .25, .6)) instead of at the next waypoint, so it rounds each corner in an arc
    // instead of kinking at the waypoint; a waypoint it has passed on the inside of the corner (beyond it along the next
    // leg, within LOOK) counts as reached. Only when the chord's midpoint is standing ground for its body (else it aims
    // at the waypoint as before); the step tests below still guard every step. Deterministic, no allocation.
    const look = vehicle && u.path.length > 1 && !(u.reverse === true) ? Math.min(.6, Math.max(.25, u.speed * .6)) : 0;
    if (look > 0) {
      while (u.path.length > 1) {
        const q = u.path[1], ex = dxBetween(p.x, u.x), ez = u.z - p.z;
        if (ex * ex + ez * ez < look * look && ex * dxBetween(p.x, q.x) + ez * (q.z - p.z) > 0) { u.path.shift(); p = u.path[0]; } else break;
      }
    }
    if (distance(u, p) <= (u.path.length > 1 ? Math.max(.045, Math.min(.12, u.speed * .36)) : .045)) {
      u.path.shift();
      p = u.path[0];
      if (!p) { stopUnit(game, u, true); continue; }
    }
    let ax = p.x, az = p.z;
    if (look > 0 && u.path.length > 1) {
      const d0 = hyp(dxBetween(u.x, p.x), p.z - u.z);
      if (d0 < look) {
        const q = u.path[1], sx = dxBetween(p.x, q.x), sz = q.z - p.z, sl = hyp(sx, sz);
        if (sl > 1e-6) {
          const t = Math.min(look - d0, sl) / sl, tx = wrapX(p.x + sx * t), tz = p.z + sz * t;
          const mx = wrapX(u.x + dxBetween(u.x, tx) * .5), mz = (u.z + tz) * .5;
          if (game.nav.canStand(mx, mz, def)) { ax = tx; az = tz; }
        }
      }
    }
    const dx = dxBetween(u.x, ax), dz = az - u.z;
    let desired = Math.atan2(dx, dz);
    const length = hyp(dx, dz);
    let followingSpeed = Infinity;
    let laneFront = null, laneGap = 0, laneLat = 0, laneAlong = 0, laneLook = 0;   // fb/jank: the nearest body in the lane (below)
    const ghost = u.ghostUntil > game.time;
    let nearR = -1;   // Scale Phase 3: the radius of the query `near` holds (around the unit's start point), or -1
    // fb/jank (2026-12-27, follow and give way): every ground mover, infantry too, looks along its way for the nearest
    // body in its lane (FOLLOW.look past touching). An ally ahead going the same way at a useful pace is followed (its speed
    // along the lane, eased off when closer than FOLLOW.tight), so a column or a block marching together no longer runs
    // into its own front rank, is refused, sidesteps and stops (measured: ~4 stop-starts a unit on a 13-hex march in open
    // ground, and push-pasts through allies); anything else in the lane (an idle or held unit, one crossing or coming the
    // other way, a hostile, a slow ally) is passed on the side away from it, starting before contact. Vehicles kept their
    // swerve and their follow of vehicles; they now also follow infantry going their way at a useful pace instead of
    // weaving round it. The side is chosen by where the body lies and kept while the avoid window lasts (it always started
    // to the same side).
    if (!ghost) {
      const look = vehicle ? FOLLOW.lookVehicle : FOLLOW.lookFoot;
      index.query(u.x,u.z,def.radius + look + .62,near); nearR = def.radius + look + .62;
      const sn = Math.sin(desired), cs = Math.cos(desired);
      // Scale Phase 2 (perf, exact): near.find written as a loop, no closure per unit; fb/jank: the nearest in the lane
      let front = null, fGap = Infinity, fLat = 0;
      for (let i = 0; i < near.length; i++) {
        const v = near[i];
        if (v === u || v.hp <= 0) continue;
        const rs = def.radius+ACTION_UNITS[v.type].radius, x = dxBetween(u.x,v.x), z = v.z-u.z, gap = x*sn+z*cs, lat = x*cs-z*sn;
        if (gap > 0 && gap < rs+look && Math.abs(lat) < rs+.03 && gap - rs < fGap) { front = v; fGap = gap - rs; fLat = lat; }
      }
      if (front) { laneFront = front; laneGap = fGap; laneLat = fLat; laneAlong = front.vx*sn+front.vz*cs; laneLook = look; }
    }
    const c = game.nav.cost(u.tile, u.x, u.z, def);
    // HILLS_MOUNTAINS (2026-11-19): infantry climb hills at HILL_PACE off a road (a road keeps its own, faster pace)
    const hillPace = !def.air && HILL_PACE[def.move] && game.world.terr[u.tile] === T.HILLS && c >= (OPEN_COST[def.move] || 1) ? HILL_PACE[def.move] : Infinity;
    // fb/forestdrive: a heavy hull's pace follows its cost without the 0.8 floor (pushing through forest at .6, .5 dense)
    const terrainPace = def.air ? 1 : Math.min(hillPace, (def.heavyHull ? heavyPace : TERRAIN_PACE)(c / (OPEN_COST[def.move] || 1)));
    let pace = def.air ? def.speed : def.speed * GROUND_PACE * terrainPace;
    if (def.heavyHull) pace *= pushMul(game, u.tile, def);   // fb/forestdrive: shoving trees over (slower for lighter hulls, dense cores)
    // 2026-11-20 upgrades (actionUnitUpgrades.speedMul): the infantry carrier's sprint (the engineers' car went 2026-12-19)
    if (u.mods) pace *= speedMul(game, u);   // R49: + the terrain lines (forest, hills, marsh)   // aircraft_systems is drop tanks now (actionAir)
    if (def.move === 'infantry') { const tp = transitPace(game, u, def); if (tp !== 1) pace *= tp; }   // fb/ruinperks: metro tunnels
    // combat behaviour (server/sim/behaviour.js, REQUESTS.md): posture pace (prone crawl .35, rush 1.25, broken retreat
    // 1.15, suppressed .7) and, for vehicles, a short reversing leg at half pace (hull faces away from the way it moves)
    // 2026-12-13 (prone fix): a prone squad never moves faster than a crawl, a diving one barely (posture 2 / 5; a posture
    // set between two behaviour thinks used to leave it lying flat at full pace: "sliding")
    let mul = u.paceMul > 0 ? u.paceMul : 1;
    if (u.posture === 2 && mul > INFANTRY.pace.crawl) mul = INFANTRY.pace.crawl;
    else if (u.posture === 5 && mul > INFANTRY.pace.dive) mul = INFANTRY.pace.dive;
    if (mul !== 1) pace *= mul;
    if (!def.air && game.fireMask?.[u.tile]) pace *= FIRE.pace;   // R5: wading through a burning forest (wildfire.js FIRE.pace)
    if (!def.air && game.rubbleCells?.[u.tile]) pace *= rubblePace(game, u.tile, u.x, u.z, def.move, def.radius);   // fb/rubble: picking through a heap
    const reversing = vehicle && u.reverse === true;
    if (reversing) pace *= .5;
    const backing = vehicle && !reversing && u.backUntil > game.time && !onDeck(game.nav, u.tile);   // a three-point turn out of a wedge (BACK); never on a bridge deck
    if (backing) pace *= BACK.pace;
    if (u.convoy && u.convoySpeed && !def.air) {
      // Convoy pace: the group's leader (the member nearest its slot) holds the slowest member's speed;
      // members lagging well behind drive at their own speed until they close up.
      const cv = convoyOf(game, u.convoy, phase), convoys = game.convoys;
      const remaining = distance(u, u.goal);
      cv.next = Math.min(cv.next, remaining);
      // Movement quality (2026-12-12): a member lagging behind closes up at a pace blended from the convoy's to its own
      // over 1.3-3.0 units of lag, instead of full speed and a snap back to convoy pace (the accordion)
      const lag = remaining - cv.lead, convoyPace = u.convoySpeed * terrainPace;
      if (!(lag > 1.3)) pace = Math.min(pace, convoyPace);
      else if (lag < 3 && convoyPace < pace) pace = convoyPace + (pace - convoyPace) * (lag - 1.3) / 1.7;
      // Scale Phase 2 (perf, exact): the sweep runs for the first convoy member of the tick only. After it no convoy is
      // older than 50 ticks, and a convoy's tick only ever moves to `phase`, so the same sweep for every later member
      // (O(members x convoys) on these ticks) deleted nothing more.
      if (slotIn(phase, 200, span) && !convoySwept) { convoySwept = true; for (const [id, other] of convoys) if (phase - other.tick > 50) convoys.delete(id); }
    }
    // fb/jank: follow or pass the body in the lane (found above), now the unit's own pace (terrain, convoy) is known: an
    // ally going this way at FOLLOW.useful of that pace or better is followed, a slower one passed (a straggler closing up
    // at its own speed no longer crawls behind the block's slowest)
    if (laneFront) {
      const fd = ACTION_UNITS[laneFront.type], rs = def.radius+fd.radius;
      // infantry close to its own slot: the crowd there is the destination (the near-arrival rules), no swerve
      const nearGoal = !vehicle && length < rs + .35;
      if (game.allied(u.owner,laneFront.owner) && laneAlong > .035 && (vehicle && fd.move !== 'infantry' || laneAlong > FOLLOW.useful * pace)) {
        // match the unit ahead; only ease off when closer than a comfortable gap (no compounding slow-down down a column)
        followingSpeed = Math.max(.015, laneAlong * (laneGap < FOLLOW.tight ? .8 : 1));
      }
      // Vehicle motion (round 4): the swerve scales with how close and how central the blocker is (.2-1 of .70 rad)
      // instead of all or nothing: an armoured car among allies weaved at +-90 deg/s on the full swerve
      else if (!nearGoal) {
        const close = 1 - (laneGap + rs)/(rs+laneLook), central = 1 - Math.abs(laneLat)/(rs+.03);
        const k = Math.min(1, Math.max(.2, close * .5 + central * .5));
        if (!(u.avoidUntil > game.time)) u.avoidSide = laneLat > 1e-4 ? -1 : laneLat < -1e-4 ? 1 : (u.avoidSide || (u.id & 1 ? 1 : -1));
        u.avoidUntil = game.time+.60; desired += (vehicle ? .70 : FOLLOW.swerveFoot)*k*u.avoidSide;
      }
    } else if (!ghost && u.avoidUntil > game.time) desired += (vehicle ? .30 : FOLLOW.swerveFoot * .4)*u.avoidSide*(u.avoidUntil-game.time)/.60;
    // Motion pass (docs/art/MOTION.md, 2026-12-12): wheeled vehicles steer in arcs. Their yaw rate is capped by their speed
    // (no turning on the spot: ~5.5 m radius at speed) and they keep rolling through a hard corner (a creeping floor below);
    // tracked hulls keep pivoting
    const wheeled = vehicle && def.move === 'wheeled';
    // Vehicle motion (round 4, REQUESTS.md): from rest a wheeled vehicle's yaw floor is .1 rad/s (it rolls round on the
    // creeping floor instead of turning on the spot); tracked hulls turn at .9 rad/s and, under ARC_ERR of heading error,
    // keep a .2 speed floor and a .15 step floor (a tight rolling arc instead of stopping dead and pivoting at every
    // corner); larger errors still pivot
    // reversing: the hull turns toward the opposite of the way it moves (rear first)
    const hullWant = reversing ? desired + Math.PI : desired;
    const headingError = Math.abs(angleDelta(u.yaw, hullWant));
    // fb/pathing (2026-12-23): a wheeled vehicle held nose-in (BACK.held ticks blocked, BACK.err off its heading) where it
    // cannot back out either (a gap between two facilities, a crowd behind) crept round at the .1 rad/s rest floor: 20-40 s
    // wedged, and longer when a replan flipped the side it turned to (probe: technicals between a barracks and an
    // airfield). It shuffles round at WEDGE_TURN instead (a many-point turn; bodies are circles, so turning never collides).
    const wedged = wheeled && !backing && u.blocked >= BACK.held && headingError > BACK.err;
    const turnRate = def.air ? 3 : !vehicle ? 7 : wheeled ? Math.min(1.65, Math.max(wedged ? WEDGE_TURN : 0, .1 + u.speed / .22)) : .9;
    const corner = backing ? 1 : vehicle ? Math.max(wheeled ? .25 : headingError < ARC_ERR ? .2 : 0, Math.cos(headingError) ** 2 * (Math.cos(headingError) > 0 ? 1 : 0)) : 1;
    // trailer pass 3: a vehicle being driven (body cam drive steps still coming, u.driveUntil) brakes as if its step ran on
    // for the rest of the hold, so it rolls on between steps instead of easing off for each step's end
    const runOn = u.driveUntil > game.time ? (u.driveUntil - game.time) * pace : 0;
    const braking = vehicle && u.path.length === 1 && !backing ? Math.min(1, Math.sqrt(Math.max(.015, length + runOn) / .35)) : 1;
    const targetSpeed = Math.min(followingSpeed,(u.target && u.mode === 'assault' && !def.air ? pace * .45 : pace) * corner * braking);
    u.speed += Math.max(-pace * dt * 3.0, Math.min(pace * dt * 1.7, targetSpeed - u.speed));
    // a man who drops flat stops at once (the braking above scales with the new, crawling pace: it slid on for seconds)
    if ((u.posture === 2 || u.posture === 5) && u.speed > targetSpeed) u.speed = targetSpeed;
    const yaw = turn(u.yaw, hullWant, dt * turnRate);
    const diff = Math.abs(angleDelta(yaw, hullWant));
    if (backing && diff < BACK.done) u.backUntil = game.time;   // turned far enough: drive on forward from the next tick
    const step = backing ? u.speed * dt : Math.min(length, u.speed * dt * (def.move === 'infantry' || def.air ? 1 : Math.max(wheeled ? .3 : diff < ARC_ERR ? .15 : .08, Math.cos(diff))));
    const ox = u.x, oz = u.z;
    u.yaw = yaw;
    // Scale Phase 3 (perf, exact): a vehicle's look-ahead query above already holds every unit of this one (same point,
    // nothing moved since, a larger radius) in the same relative order; the users below skip the extra ones (STEER.r2)
    const stepR = def.radius + .56 + step;
    if (!def.air && !(nearR >= stepR)) index.query(ox, oz, stepR, near);
    // Friendly ground: inside our own team's territory allied units may brush past each other (half
    // the clearance), and a unit that has made no progress for a while briefly ghosts through allies.
    const owner = game.world.owner?.[u.tile] ?? -1;
    const homeGround = owner >= 0 && game.allied(u.owner, owner);
    const nav = game.nav;
    // Pass 5: a ghosting unit passes through every unit's body (allies and hostiles); a unit with a wreck pass ignores
    // wreck hulls (nav.softWrecks)
    // Scale Phase 2 (perf, exact): the step tests (unitsOk, groundOk, allowed) are module functions reading this unit's
    // state from STEER, set here, instead of three closures per unit per tick (see steerUnits)
    const wreckPass = !def.air && u.wreckPassUntil > game.time;
    STEER.game = game; STEER.nav = nav; STEER.u = u; STEER.def = def; STEER.near = near; STEER.ghost = ghost;
    STEER.home = homeGround; STEER.ox = ox; STEER.oz = oz; STEER.hard = 0; STEER.soft = 0; STEER.r2 = stepR * stepR;
    STEER.gate = null; STEER.blocker = null; STEER.last = last; STEER.dt = dt; STEER.gates = wix !== null && !def.air && wix.zoneA[u.tile] > 0;   // fb/citywalls
    game.nav.side = u.owner;   // fb/citywalls2: the step tests see the gates as this unit's side does
    const dir = vehicle ? (reversing || backing ? yaw + Math.PI : yaw) : desired;
    let nx = wrapX(ox + Math.sin(dir) * step), nz = oz + Math.cos(dir) * step;
    const px = nx, pz = nz;
    if (!(u.crossPassUntil > game.time) && !nav.trafficAllows(u, nx, nz, def)) {
      // Movement quality (2026-12-12): which crossing and direction holds the unit (±(key + 1), nav.trafficWait), so the
      // next tick's beginTraffic can switch a busy deck to the side that has waited TRAFFIC_SWITCH ticks
      u.waitingCrossing = nav.trafficWait || true; u.vx = u.vz = 0;
      if ((u.crossWait = (u.crossWait || 0) + ticks) >= PUSH.cross) { u.crossWait = 0; u.crossPassUntil = game.time + PUSH.crossPass; stuckStats(game).crossPass++; }
      continue;
    }
    u.crossWait = 0;
    // Scale Phase 2 (perf, exact): allowed(nx, nz) written out so its two parts are kept for the push-through test
    // below, which asks the same pure questions at the same point (px, pz) when nothing has moved in between
    const ground0 = steerGround(nx, nz, wreckPass), bodies0 = ground0 ? steerUnits(nx, nz) : false;
    let ok = ground0 && bodies0;
    // NAV_BRIDGES (2026-11-18): standing is tested on a sampled body (centre and four rim points), so along a narrow
    // lane (a bridge end, a gap between facilities) the standable ground has slivers a few hundredths wide where a
    // short step fails although the planned line (sampled at LANE_HOP) is clear. A unit facing its waypoint steps
    // over such a sliver instead of waiting for a stuck ladder that replans the same line.
    if (!ok && !def.air && step > .0001 && step < LANE_HOP && Math.abs(angleDelta(yaw, hullWant)) < .35) {
      const hx = wrapX(ox + Math.sin(desired) * Math.min(LANE_HOP, length)), hz = oz + Math.cos(desired) * Math.min(LANE_HOP, length);
      if (steerAllowed(hx, hz, wreckPass)) { nx = hx; nz = hz; ok = true; }
      // 0.10.1 (user: "pathing issues around a bridge"): where two road lanes meet at a bridge end, or a lane runs past a
      // wide-river hex, a vehicle that sidestepped out of the crowd can stop in a pocket of standable ground whose
      // way on is a band of LANE_HOP to LANE_HOP_WIDE the body samples miss; it then stood blocked until the stuck
      // ladder gave its order up (bridge probe: tanks and wheeled vehicles left on a deck or at a bank). Held a few
      // ticks on lane ground (a road or river hex), it hops that band toward its waypoint. Never through a structure or a
      // cliff: around any solid wall (0.12 or more thick) the ground no body (radius .14 or more) can stand on is over .4 wide.
      else if (!ground0 && u.blocked >= LANE_HOP_HELD && length > LANE_HOP && (game.world.road[u.tile] || game.world.river[u.tile])) {
        const hop = Math.min(LANE_HOP_WIDE, length);
        const wx = wrapX(ox + Math.sin(desired) * hop), wz = oz + Math.cos(desired) * hop;
        if (steerAllowed(wx, wz, wreckPass)) { nx = wx; nz = wz; ok = true; stuckStats(game).laneHop++; }
        else {
          // pushed to the outer edge of a lane where it bends (a vehicle cannot sidestep, it can only turn), every step
          // toward the waypoint leaves the lane: it steps back toward the road's centre line instead
          const c = nav.laneCentre(u.tile, ox, oz), off = c ? hyp(dxBetween(ox, c.x), c.z - oz) : 0;
          if (off > .03) {
            const k = Math.min(1, LANE_HOP_WIDE / off), cx = wrapX(ox + dxBetween(ox, c.x) * k), cz = oz + (c.z - oz) * k;
            if (steerAllowed(cx, cz, wreckPass)) { nx = cx; nz = cz; ok = true; stuckStats(game).laneHop++; }
          }
        }
      }
    }
    nSteps++;
    // fb/jank (queue, don't weave): held only by an ally ahead that is itself moving on along this unit's way (a column or
    // a block slowing at its slots), the unit creeps on behind it at a fraction of its step, or waits, keeping its line:
    // no sidestep out of the queue into its neighbours (the weave and facing flicks of a block at its slots), and no
    // count toward push-past (it never ghosts through a moving ally)
    let queued = false;
    if (!ok && !def.air && ground0 && STEER.blocker && step > .0001) {
      const bl = STEER.blocker, sd = Math.sin(dir), cd = Math.cos(dir);
      if (bl.goal && game.allied(u.owner, bl.owner) && bl.vx * sd + bl.vz * cd > QUEUE.along && dxBetween(ox, bl.x) * sd + (bl.z - oz) * cd > 0) {
        queued = true;
        for (let k = 0; k < QUEUE.creep.length && !ok; k++) {
          const cx = wrapX(ox + sd * step * QUEUE.creep[k]), cz = oz + cd * step * QUEUE.creep[k];
          if (steerAllowed(cx, cz, wreckPass)) { nx = cx; nz = cz; ok = true; u.speed *= QUEUE.creep[k]; }
        }
      }
    }
    if (!ok && !def.air && !queued) {
      nSide++;
      const bias = u.id % 2 ? 1 : -1, back = reversing || backing ? Math.PI : 0;
      // Movement quality (2026-12-12): the sidestep that worked last tick is tried first (u.sideStep = its index + 1),
      // so a unit in a crowd keeps one way round instead of flicking between sides (and its facing with it)
      const first = u.sideStep > 0 && u.sideStep <= SIDESTEPS.length ? u.sideStep - 1 : -1;
      for (let k = first >= 0 ? -1 : 0; k < SIDESTEPS.length; k++) {
        const s = k < 0 ? first : k;
        if (k >= 0 && s === first) continue;
        const a = SIDESTEPS[s];
        const angle = vehicle ? yaw + back + Math.sign(a) * turnRate * dt * bias : desired + a * bias;
        nx = wrapX(ox + Math.sin(angle) * step * .83);
        nz = oz + Math.cos(angle) * step * .83;
        if (steerAllowed(nx, nz, wreckPass)) { ok = true; u.yaw = vehicle ? angle - back : turn(yaw, angle, dt * 3.7); u.sideStep = s + 1; break; }
      }
    } else if (u.sideStep) u.sideStep = 0;
    // fb/necks: a vehicle pressed against ground it cannot stand on (a cliff or a wide river's bank, a facility's or a
    // barricade's side, a rock, a wreck: ground0, the step's ground test, refused) slides along it instead of jamming.
    // A vehicle cannot sidestep (it only turns), so it moves at up to SLIDES either side of its way, the side its hull
    // already leans to first, and turns toward that line. Only ever onto standing ground clear of bodies (steerAllowed).
    // A vehicle held by other units alone does not slide (the push-past rungs below handle a crowd).
    if (!ok && vehicle && !reversing && !backing && step > .0001 && !ground0) {
      const lean = angleDelta(desired, yaw) >= 0 ? 1 : -1;
      slide: for (let k = 0; k < SLIDES.length; k++) for (let j = 0; j < 2; j++) {
        const angle = desired + SLIDES[k] * (j ? -lean : lean);
        const sx = wrapX(ox + Math.sin(angle) * step * .75), sz = oz + Math.cos(angle) * step * .75;
        if (steerAllowed(sx, sz, wreckPass)) { nx = sx; nz = sz; ok = true; u.yaw = turn(yaw, angle, dt * turnRate); stuckStats(game).slide++; break slide; }
      }
    }
    // Pass 5: no way round. Push through what holds the unit, if it is only wrecks and/or other units (never terrain or
    // structures), once it has been held long enough to have tried going round.
    if (!ok && !def.air && !queued && step > .0001 && distance(u, u.goal) > PUSH.goal) {
      const held = u.blocked + ticks;
      // Scale Phase 2 (perf, exact): (px, pz) was the first point tested; its ground verdict under the unit's own wreck
      // rule (ground0) and its bodies verdict (bodies0, worked out when ground0 held) are reused, the rest asked as before
      let wreckFree = wreckPass ? steerGround(px, pz, false) : ground0;
      const softFree = wreckFree || (wreckPass ? ground0 : steerGround(px, pz, true));
      const bodies = softFree && (ground0 ? bodies0 : steerUnits(px, pz));
      // ticks in a row held by a wreck alone (not by the crowd queueing beside one)
      u.wreckHeld = softFree && !wreckFree && bodies ? (u.wreckHeld || 0) + ticks : 0;
      // fb/rubble: a tracked hull crushes the wreck it is pressed against; a wheeled one shoves a light wreck aside
      if (!wreckFree && softFree && vehicle && (def.move === 'tracked' ? u.wreckHeld >= PUSH.crush : u.wreckHeld >= PUSH.shove) &&
        crushAt(game, px, pz, def.radius, def.move === 'tracked')) { wreckFree = true; u.wreckHeld = 0; stuckStats(game).crush++; }
      if (softFree) {
        const passUnits = !bodies && held >= (foeNear(game, u, near, stepR * stepR) ? PUSH.foes : PUSH.units);
        const passWreck = !wreckFree && (u.wreckHeld >= PUSH.wreck || u.wreckHeld >= PUSH.wreckEarly && !!u.path?.soft || !vehicle && u.wreckHeld >= PUSH.climb || passUnits && held >= PUSH.both);
        if ((wreckFree || passWreck) && (bodies || passUnits)) {
          const S = stuckStats(game);
          if (passWreck) { u.wreckPassUntil = game.time + PUSH.pass; S.wreckPass++; }
          if (passUnits) { u.ghostUntil = game.time + PUSH.pass; S.pushPast++; }
          nx = px; nz = pz; ok = true;
        }
      }
    }
    if (ok && step > .0001) {
      u.x = nx; u.z = nz;
      u.vx = dxBetween(ox, nx) / dt; u.vz = (nz - oz) / dt;
      const nextTile = tileAt(nx, nz);
      if (nextTile !== u.tile && !def.air) { addWear(game, nextTile, def.move, def); if (def.move !== 'infantry') notePassage(game, u.tile, nextTile, def); }
      u.tile = nextTile;
      if (!def.air) index.moved(u, ox, oz);
      u.blocked = 0; if (u.wreckHeld) u.wreckHeld = 0;
    } else {
      u.vx = u.vz = 0;
      if (vehicle) u.speed = Math.max(0, u.speed - pace * dt * 3);
      if (PATH_DIAG.on && PATH_DIAG.held) PATH_DIAG.held(game, u, STEER.blocker, ground0);
      // fb/jank: an attack-moving ally standing to fire in this unit's way (a breach mouth, a street) is pressed on: it
      // walks on (unitMotion's assault halt) for a moment instead of holding the gap for the whole group
      const bl = STEER.blocker;
      if (bl && !queued && bl.goal && bl.mode === 'assault' && bl.vx === 0 && bl.vz === 0 && game.allied(u.owner, bl.owner)) bl.pressedUntil = game.time + 1.5;
      if (!queued) u.blocked += ticks;
      nBlocked++;   // ticks held (Round 6: tick-slot tests below over the ticks this step covers)
      // Movement quality (2026-12-12): a blocked vehicle keeps its avoid side for 3 s (it reversed every 0.9 s and wove)
      if (vehicle && u.blocked % 30 < ticks) { u.avoidSide = -(u.avoidSide || 1); u.avoidUntil = game.time + .8; }
      // BACK: a back-out that hits something ends; a wheeled vehicle nosed into a wall with open ground behind starts one
      if (backing) u.backUntil = game.time;
      // 0.10.1: never on a bridge deck, nor backing onto one: a deck is one lane, served one way at a time
      // (nav.trafficAllows), so a vehicle backing there backs into the column behind it or out against the traffic
      // rule; it waits for the crowd to clear and the push-through instead
      else if (wheeled && u.blocked >= BACK.held && headingError > BACK.err && !(game.time < (u.backUntil ?? -Infinity) + BACK.cooldown) &&
        steerAllowed(wrapX(ox - Math.sin(yaw) * BACK.probe), oz - Math.cos(yaw) * BACK.probe, wreckPass) &&
        !onDeck(nav, u.tile) && !onDeck(nav, tileAt(wrapX(ox - Math.sin(yaw) * BACK.probe), oz - Math.cos(yaw) * BACK.probe))) u.backUntil = game.time + BACK.time;
      // Movement quality (2026-12-12): an idle allied squad in the way steps aside off the mover's line (the side it is
      // already on), a steady .08 every 0.7 s, instead of .06 to whichever side the pair's id parity picked
      if (!def.air && u.blocked > 8 && slotIn(prev + 1 + u.id, 7, ticks)) {
        const perpX = Math.cos(desired), perpZ = -Math.sin(desired);
        for (const v of near) {
          if (v === u || v.goal || v.formation || v.braced || !game.allied(u.owner, v.owner) || distance(u, v) > .8) continue;
          if (dxBetween(ox, v.x) ** 2 + (v.z - oz) ** 2 > stepR * stepR) continue;   // Scale Phase 3: outside the step query
          const vd = ACTION_UNITS[v.type];
          if (vd.move !== 'infantry') continue;
          const off = dxBetween(u.x, v.x) * perpX + (v.z - u.z) * perpZ;
          const side = off > 1e-6 ? 1 : off < -1e-6 ? -1 : (u.id + v.id) % 2 ? 1 : -1;
          for (let k = 0; k < 2; k++) {
            const sign = k ? -side : side, vx = wrapX(v.x + perpX * .08 * sign), vz = v.z + perpZ * .08 * sign;
            if (!game.nav.canMove(v, vx, vz, vd)) continue;
            let clear = true;
            for (const q of index.query(vx, vz, .65, YIELD_NEAR)) if (q !== v && q !== u && distance(q, { x: vx, z: vz }) < q.radius + vd.radius + .015) { clear = false; break; }
            if (!clear) continue;
            const oldX = v.x, oldZ = v.z;
            v.x = vx; v.z = vz; v.tile = tileAt(vx, vz); index.moved(v, oldX, oldZ);
            break;
          }
          break;
        }
      }
      if (u.blocked >= 7 && distance(u, u.goal) < .25) stopUnit(game, u, true);
      // Movement quality (2026-12-12): no collision re-route when the way ahead is clear ground held only by other units'
      // bodies: route() ignores units, so it returned the same path (a large share of routing at 8k units). Such a unit
      // waits, sidesteps, makes idle allies yield, or pushes past (PUSH.units / PUSH.foes) instead.
      else if (u.blocked > 12 && slotIn(prev + 1 + u.id, 13, ticks) && !(ground0 && !bodies0)) {
        // capped between progress (stallCheck resets the count): past the cap the stuck ladder takes over
        u.blockedReplans = (u.blockedReplans || 0) + 1;
        if (u.blockedReplans > STUCK.blockedReplans) { if (u.blockedReplans === STUCK.blockedReplans + 1) stuckStats(game).blockedCapped++; }
        // Scale Phase 2, round 4: with the next legs of its path still clear (strict line tests) a re-route would plan the
        // same way out; the attempt is counted (the cap still advances to the stuck ladder) without the search
        else if (aheadClear(game, u, def)) { const st = stuckStats(game); st.blockedClear = (st.blockedClear || 0) + 1; }
        else {
          // Pass 5: a failed collision re-route no longer halts the unit (it did once blocked 6 s, often only behind a
          // wreck or another unit); the push-through above and the stuck ladder (stallCheck) handle it
          // Scale Phase 2, round 4: the stretch ahead first (localSplice), the whole way only when that fails
          const local = game.nav.mayRoute(u) ? localSplice(game, u, def) : null;
          const route = local || budgetRoute(game, u, u, u.goal, def, true);
          if (route === DEFERRED) u.blockedReplans--;   // Pass 6: not counted; asked again 13 ticks on
          else if (local) u.path = local;
          else if (route) { u.path = route; u.navVer = game.nav.terrainVersion; }
        }
      }
    }
    if (!ok && STEER.gate) gateRefused(game, u, def, STEER.gate);   // fb/citywalls
    // the stuck watchdog counts ticks (STUCK): once per tick this step moved the unit through
    for (let k = 0; k < ticks && u.goal && !def.air; k++) stallCheck(game, u, def);
  }
  STEER.game = STEER.nav = STEER.u = STEER.def = STEER.near = STEER.blocker = null;   // no reference kept past the tick
  const S = game.navStats ??= {};
  S.motionIdle = (S.motionIdle || 0) + nIdle; S.motionSkip = (S.motionSkip || 0) + nSkip; S.motionSteps = (S.motionSteps || 0) + nSteps;
  S.motionSide = (S.motionSide || 0) + nSide; S.motionBlocked = (S.motionBlocked || 0) + nBlocked;
}

/**
 * fb/jank (2026-12-27, "units drive through each other"): a unit that has just halted eases out of any other body it
 * stands in, for up to SETTLE.ticks: it ended its move half-way through an ally (a push-past, the half clearance allowed
 * on home ground, a slot it shared) and stood there for good, so a squad stood inside a tank, two tanks in one. Each tick
 * it moves along the summed overlap (depth past SETTLE.gap of the two radii; its share by body size when the other one
 * is moving or settling too, all of it against one that is not), at most SETTLE.rate a second, onto ground it can stand
 * on. Stops at once when it touches nobody. One query a tick for a recently halted unit only; no allocation.
 */
export const SETTLE = Object.freeze({ ticks: 40, gap: .9, rate: .35, reach: .3 });
function settleStep(game, u, def, index, near, span) {
  u.settle -= span;
  if (u.inside || u.deployed || u.setupUntil || def.air) { u.settle = 0; return; }
  index.query(u.x, u.z, def.radius + SETTLE.reach, near);
  let px = 0, pz = 0, any = false;
  const mu = def.radius * def.radius;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v === u || v.hp <= 0) continue;
    const rv = ACTION_UNITS[v.type].radius, rs = (def.radius + rv) * SETTLE.gap;
    const dx = dxBetween(v.x, u.x), dz = u.z - v.z, d2 = dx * dx + dz * dz;
    if (d2 >= rs * rs) continue;
    const d = Math.sqrt(d2), depth = rs - d, share = v.goal || v.settle > 0 ? rv * rv / (mu + rv * rv) : 1;
    if (d > 1e-5) { px += dx / d * depth * share; pz += dz / d * depth * share; }
    else { const a = (u.id * 2.39996) % (Math.PI * 2); px += Math.sin(a) * depth * share; pz += Math.cos(a) * depth * share; }
    any = true;
  }
  if (!any) { u.settle = 0; return; }
  const len = hyp(px, pz);
  if (len < 1e-5) return;
  const step = Math.min(len, SETTLE.rate * DT * span), nx = wrapX(u.x + px / len * step), nz = u.z + pz / len * step;
  if (!game.nav.canMove(u, nx, nz, def)) return;
  const ox = u.x, oz = u.z;
  u.x = nx; u.z = nz; u.tile = tileAt(nx, nz); index.moved(u, ox, oz);
}

// Stuck recovery (directive §24/§25/§30, 2026-11-18). The old watchdog measured progress against the current
// waypoint and reset whenever the path changed length. A blocked unit re-routes every 1.3 s, and each re-route
// returns a slightly different path, so the counter kept resetting: a jammed unit never ghosted, never stepped out
// of a wedge and never gave up. It just re-planned forever, and N1's backoff could not help because the resets were
// what kept it in that loop. Progress is now displacement: the unit has moved STUCK.move from its anchor, or has
// closed in on the same waypoint. A path change alone is not progress. With no progress the unit climbs a bounded
// ladder, one rung at a time, all O(1) per unit per tick apart from the rung's own (rate-limited) route call:
//   near     close to the goal: the slot is taken, halt there (as before)
//   ghost    ghost through allies for 2.5 s (mutual blocking, congested formations); step out of a wedge (a wreck or
//            structure placed on it); replan at once if the path predates a terrain change (path invalidation)
//   replan   one controlled replan; if the goal itself is now unreachable or occupied, an alternate goal nearby
//   escape   a local escape waypoint to the side (narrow passages, dynamic obstacles), then on to the goal
//   unstick  vehicles pinned by terrain or structures: move to the nearest free standing spot within
//            unstickRadius. At most once per unstickCooldown ticks, never in combat, never across a region boundary.
//   every    after that, ghost + replan every `every` ticks, at most `replans` per order
//   giveUp   no progress at all for a minute: halt and tell the owner (quiet notice, rate-limited)
//   close    (independent of the ladder) within closeRadius of the goal with no closeGain net approach for closeTicks:
//            arrived. A unit wandering in a crowded court keeps resetting the displacement watchdog, so this catches it.
// Collision re-routes (unitMotion, blocked > 12) are kept, because N1 showed they nudge jams apart. They are
// capped at blockedReplans between progress, so a wedged unit never asks for paths without end. Counters are in
// game.navStats.stuck; the last give-ups are in game.navStats.stuckLog.
export const STUCK = Object.freeze({ move: .5, slot: 12, near: 25, ghost: 30, replan: 55, escape: 90, unstick: 130, every: 60, replans: 6,
  giveUp: 600, blockedReplans: 10, unstickRadius: .9, unstickCooldown: 300, closeRadius: 1.5, closeGain: .15, closeTicks: 60 });
const stuckStats = (game) => (game.navStats ??= {}).stuck ??= mutableCounters({ ghost: 0, wedge: 0, invalidated: 0, replan: 0, replanFail: 0, altGoal: 0,
  escape: 0, unstick: 0, gaveUp: 0, arrivedNear: 0, repeat: 0, blockedCapped: 0, wreckPass: 0, pushPast: 0, crossPass: 0, coarse: 0, aheadClear: 0, blockedClear: 0,
  localReplan: 0, slotSwap: 0, laneHop: 0, slide: 0, crush: 0 });   // round 5: every counter in the literal, mutable from the start (one hidden class)

/**
 * NAV_BRIDGES (2026-11-18): a blocked unit's re-route checks its lines finely beside structures and wrecks too
 * (nav.strict, actionNavigation.tight). The ordinary planner samples lines .28 apart; a line grazing a facility's
 * corner passed those samples while the unit's own steps hit the corner, so it stood blocked and every re-route
 * returned the same path until it gave up. Only blocked and stuck units pay for the fine check.
 */
export function strictRoute(game, from, to, def) {
  const nav = game.nav, was = nav.strict;
  nav.strict = true;
  try { return nav.route(from, to, def); } finally { nav.strict = was; }
}

function relocate(game, u, spot) {
  const ox = u.x, oz = u.z;
  u.x = spot.x; u.z = spot.z; u.tile = tileAt(u.x, u.z); game.movers.moved(u, ox, oz);
}

// Scale Phase 2, round 4 (local replans): a stuck or blocked unit far from its goal re-plans only the stretch ahead: a
// strict route to the first waypoint of its path at least SPLICE.ahead away (and not the last), then the rest of its
// path as it was. Every full replan was a strict route across the map (~3 ms each at 8k units; ~45 % of all route time),
// though what held the unit lay within a few hexes. navVer is not advanced (the old tail was not re-checked), so a later
// stall near a change on the tail is checked again. A failed local route falls back to the full replan.
const SPLICE = Object.freeze({ ahead: 5, max: 9, minLegs: 3 });
function localSplice(game, u, def) {
  const path = u.path;
  if (path.length < SPLICE.minLegs) return null;
  let ax = u.x, az = u.z, run = 0, k = -1;
  for (let i = 0; i < path.length - 1; i++) {
    const p = path[i], dx = dxBetween(ax, p.x), dz = p.z - az;
    run += Math.sqrt(dx * dx + dz * dz);
    if (run >= SPLICE.ahead) { k = i; break; }
    ax = p.x; az = p.z;
  }
  if (k < 0 || run > SPLICE.max + SPLICE.ahead) return null;
  // the waypoint lies in another region for this class (the unit's ground cut off): only the full replan can tell more
  const nav = game.nav, ca = nav.componentOf(tileAt(u.x, u.z), def);
  if (ca >= 0 && nav.componentOf(tileAt(path[k].x, path[k].z), def) !== ca) return null;
  const head = strictRoute(game, u, path[k], def);
  if (!head) return null;
  return head.concat(path.slice(k + 1));
}

function replan(game, u, def, S, gate = true) {
  // Pass 6: with the tick's routing budget spent the replan waits (u.replanWant, asked again each tick by stallCheck);
  // the unit keeps its current path meanwhile
  if (gate && !game.nav.mayRoute(u)) { u.replanWant = 2; return true; }
  if (u.replanWant) u.replanWant = 0;
  u.stuckReplans = (u.stuckReplans || 0) + 1;
  S.replan++;
  const local = localSplice(game, u, def);
  if (local) { u.path = local; S.localReplan = (S.localReplan || 0) + 1; return true; }
  const route = strictRoute(game, u, u.goal, def);
  u.navVer = game.nav.terrainVersion;
  if (route) { u.path = route; return true; }
  S.replanFail++;
  const alt = alternateGoal(game, u, def);
  if (!alt) {
    // Pass 5: last resort, the coarse corridor's hex centres as waypoints (same region only): the unit keeps working
    // its way along with local avoidance instead of standing still until it gives up
    const hubs = game.nav.coarsePath(u, u.goal, def);
    if (!hubs) return false;
    S.coarse++;
    u.path = hubs;
    return true;
  }
  S.altGoal++;
  u.goal = alt.goal; u.path = alt.path; u.goalBest = Infinity; u.goalStall = 0;
  return true;
}

/** A standable goal within 1.35 of the current one, reachable in the unit's region: at most two route searches. */
function alternateGoal(game, u, def) {
  const nav = game.nav, home = nav.componentOf(tileAt(u.x, u.z), def);
  let tries = 0;
  for (const r of [.45, .9, 1.35]) for (let k = 0; k < 8; k++) {
    const a = k * Math.PI / 4 + (r === .9 ? Math.PI / 8 : 0);
    const p = { x: wrapX(u.goal.x + Math.sin(a) * r), z: u.goal.z + Math.cos(a) * r };
    if (!nav.canStand(p.x, p.z, def)) continue;
    const c = nav.componentOf(tileAt(p.x, p.z), def);
    if (home >= 0 && c >= 0 && c !== home) continue;
    if (++tries > 2) return null;
    const path = nav.route(u, p, def);
    if (path) return { goal: p, path };
  }
  return null;
}

/** A free spot .6 or 1.0 to the side of (or behind) the unit's heading, in a straight line from it. */
function escapePoint(game, u, def) {
  const wp = u.path[0] || u.goal, heading = Math.atan2(dxBetween(u.x, wp.x), wp.z - u.z), side = u.id % 2 ? 1 : -1, near = [];
  for (const off of [Math.PI / 2, -Math.PI / 2, 2.3, -2.3, Math.PI]) for (const r of [.6, 1.0]) {
    const a = heading + off * side, p = { x: wrapX(u.x + Math.sin(a) * r), z: u.z + Math.cos(a) * r };
    if (!game.nav.canStand(p.x, p.z, def) || !game.nav.line(u, p, def)) continue;
    game.movers.query(p.x, p.z, def.radius + .3, near);
    if (near.some((v) => v !== u && v.hp > 0 && distance(v, p) < def.radius + ACTION_UNITS[v.type].radius + .02)) continue;
    return p;
  }
  return null;
}

/**
 * Movement quality (2026-12-12): when the unit's goal point is held by an idle allied unit, the nearest free standing point
 * around the goal (rings .3 / .6 / .9, eight directions, starting on the side facing the unit) that no body overlaps and
 * that the unit can reach in a straight line; else null (also when the goal itself is free).
 */
const SLOT_NEAR_SCRATCH = [];
function freeSlotNear(game, u, def) {
  const g = u.goal, nav = game.nav;
  let held = false;
  for (const v of game.movers.query(g.x, g.z, def.radius + .35, SLOT_NEAR_SCRATCH)) {
    if (v === u || v.hp <= 0 || v.goal || !game.allied(u.owner, v.owner)) continue;
    if (distance(v, g) < def.radius + ACTION_UNITS[v.type].radius) { held = true; break; }
  }
  if (!held) return null;
  const base = Math.atan2(dxBetween(g.x, u.x), u.z - g.z);
  for (const r of [.3, .6, .9]) for (let k = 0; k < 8; k++) {
    const a = base + (k % 2 ? 1 : -1) * Math.ceil(k / 2) * Math.PI / 4;
    const p = { x: wrapX(g.x + Math.sin(a) * r), z: g.z + Math.cos(a) * r };
    if (!nav.canStand(p.x, p.z, def)) continue;
    let free = true;
    for (const v of game.movers.query(p.x, p.z, def.radius + .35, SLOT_NEAR_SCRATCH)) if (v !== u && v.hp > 0 && distance(v, p) < def.radius + ACTION_UNITS[v.type].radius + .02) { free = false; break; }
    if (free && nav.line(u, p, def)) return p;
  }
  return null;
}

/** Scale Phase 2, round 4: the unit's next AHEAD_SEGS path legs (from where it stands) pass the strict line test. */
const AHEAD_SEGS = 3;
function aheadClear(game, u, def) {
  const nav = game.nav, path = u.path;
  if (!path.length) return false;
  const was = nav.strict;
  nav.strict = true;
  try {
    if (!nav.line(u, path[0], def)) return false;
    for (let i = 0; i + 1 < path.length && i + 1 < AHEAD_SEGS; i++) if (!nav.line(path[i], path[i + 1], def)) return false;
    return true;
  } finally { nav.strict = was; }
}

/** Pinned by terrain or structures (not by units): it cannot stand where it is, or no short step is open. */
function pinned(game, u, def) {
  if (!game.nav.canStand(u.x, u.z, def)) return true;
  for (let k = 0; k < 8; k++) {
    const a = k * Math.PI / 4, x = wrapX(u.x + Math.sin(a) * .2), z = u.z + Math.cos(a) * .2;
    if (game.nav.canMove(u, x, z, def)) return false;
  }
  return true;
}

function stallCheck(game, u, def) {
  // Pass 6: a route deferred by the routing budget (1: the way back after a chase, 2: a stuck-ladder replan)
  if (u.replanWant && game.nav.mayRoute(u)) {
    if (u.replanWant === 2) replan(game, u, def, stuckStats(game), false);
    else if (u.replanWant === 3) {
      // fb/polishmove: a wall or gate near its goal opened (wallOpenedStep): the whole way again, kept only if found
      u.replanWant = 0;
      const route = game.nav.route(u, u.goal, def);
      if (route?.length) { u.path = route; u.navVer = game.nav.terrainVersion; u.blocked = 0; u.wallAt = 0; }
    }
    else {
      u.replanWant = 0;
      u.path = game.nav.route(u, u.goal, def) || []; u.navVer = game.nav.terrainVersion;
      if (!u.path.length) return;   // no way back: unitMotion halts it next tick, as an empty resume route always did
    }
  }
  const wp = u.path[0] || u.goal, d = distance(u, wp);
  // Close to the goal but circling it (a crowded court, the slot taken, paths that keep wandering): moving resets
  // the displacement watchdog, so net progress toward the goal itself is tracked as well. Within STUCK.closeRadius
  // and no STUCK.closeGain closer for STUCK.closeTicks, the unit has arrived (as near as the crowd allows).
  const toGoalNow = distance(u, u.goal);
  if (u.goalBx !== u.goal.x || u.goalBz !== u.goal.z) { u.goalBx = u.goal.x; u.goalBz = u.goal.z; u.goalBest = Infinity; }   // any new goal (order, resume, chase)
  if (!(toGoalNow > (u.goalBest ?? Infinity) - STUCK.closeGain)) { u.goalBest = toGoalNow; u.goalStall = 0; }
  else if ((u.goalStall = (u.goalStall || 0) + 1) >= STUCK.closeTicks && toGoalNow < STUCK.closeRadius + def.radius * 2) {
    stuckStats(game).arrivedNear++; stopUnit(game, u, true); return;
  }
  let progress = u.stallAx == null || dxBetween(u.stallAx, u.x) ** 2 + (u.z - u.stallAz) ** 2 > STUCK.move * STUCK.move;
  if (u.stallWx !== wp.x || u.stallWz !== wp.z) { u.stallWx = wp.x; u.stallWz = wp.z; u.stallBest = d; }   // a new waypoint is not progress by itself
  else if (d < (u.stallBest ?? Infinity) - .04) { u.stallBest = d; progress = true; }
  if (progress) {
    u.stallAx = u.x; u.stallAz = u.z; u.stall = 0; u.blockedReplans = 0;
    return;
  }
  const S = stuckStats(game), n = u.stall = (u.stall || 0) + 1;
  // Scale Phase 2 (perf, exact): neither the unit nor its goal has changed since toGoalNow was measured
  const toGoal = toGoalNow;
  // Movement quality (2026-12-12): a unit that has reached its group's formation but finds its own slot taken by an idle
  // ally (members arrive out of order and halt near, not on, their slots) takes the nearest free standing point around
  // that slot and stops there cleanly, instead of circling until the `near` / `close` rules halt it wherever it is.
  if (n === STUCK.slot && toGoal < 1.2 + def.radius * 2 && !u.captureSite && !u.attack) {
    const spot = freeSlotNear(game, u, def);
    if (spot) { S.slotSwap = (S.slotSwap || 0) + 1; u.goal = spot; u.path = [spot]; u.goalBest = Infinity; u.goalStall = 0; u.stall = 0; return; }
  }
  if (n >= STUCK.near && toGoal < .9 + def.radius * 2) { S.arrivedNear++; stopUnit(game, u, true); return; }
  if (n === STUCK.ghost) {
    S.ghost++;
    // Movement quality (round 2): 1.5 s of ghosting is enough to slip past the allies holding the unit; 2.5 s let it drift
    // visibly through a whole crowd
    u.ghostUntil = game.time + 1.5;
    u.stuckEpisodes = (u.stuckEpisodes || 0) + 1;
    if (u.stuckEpisodes === 3) S.repeat++;   // the same order got stuck three times: repeated movement failure
    // wedged against a structure (a new wreck or building placed on top of it): step to the nearest free spot
    if (!game.nav.canStand(u.x, u.z, def)) {
      const spot = game.nav.nearest(u, def, .7);
      if (spot) { S.wedge++; relocate(game, u, spot); }
    }
    // the path was planned before a terrain change (forest cleared, crater, trench, building): plan it again
    // Scale Phase 3: only when a change since then lies on or near its remaining path (nav.pathTouched); a building lost
    // across the map is not a reason to replan (at 8k units this was ~5 strict routes a tick)
    // Scale Phase 2, round 4: and only when the change actually closed the stretch ahead (aheadClear: the next
    // AHEAD_SEGS legs, tested finely). A stuck unit is mostly held by a crowd; with the way ahead still open the ghost
    // window above is what frees it, and a later rung (STUCK.replan) still replans if it does not. navVer is left as it
    // was, so a change further along the path is checked again when the unit next stalls. Measured before: these ghost-
    // rung replans were ~40 % of all route time at 8k units (~1,270 strict routes in a 40 s window).
    if (u.navVer !== game.nav.terrainVersion) {
      if (!game.nav.pathTouched(u, u.navVer)) u.navVer = game.nav.terrainVersion;
      else if (aheadClear(game, u, def)) S.aheadClear = (S.aheadClear || 0) + 1;
      else { S.invalidated++; replan(game, u, def, S); }
    }
    return;
  }
  if (n === STUCK.replan) { replan(game, u, def, S); return; }
  if (n === STUCK.escape) {
    const p = escapePoint(game, u, def);
    if (p) {
      S.escape++;
      const onward = budgetRoute(game, u, p, u.goal, def, true);
      u.path = onward ? [p, ...onward] : [p, ...u.path];   // deferred (Pass 6): on along the old path
      u.ghostUntil = u.wreckPassUntil = game.time + 3;
    }
    return;
  }
  if (n === STUCK.unstick && def.move !== 'infantry' && game.tickN - (u.unstuckAt ?? -Infinity) >= STUCK.unstickCooldown &&
    !(game.time - (u.lastCombat ?? -Infinity) < 3) && pinned(game, u, def)) {
    const home = game.nav.componentOf(tileAt(u.goal.x, u.goal.z), def);
    const spot = game.nav.nearest(u, def, STUCK.unstickRadius, (x, z) => {
      const c = game.nav.componentOf(tileAt(x, z), def);
      return (home < 0 || c < 0 || c === home) && !pinned(game, { ...u, x, z }, def);
    });
    if (spot) { S.unstick++; u.unstuckAt = game.tickN; relocate(game, u, spot); replan(game, u, def, S); }
    return;
  }
  if (n > STUCK.unstick && (n - STUCK.unstick) % STUCK.every === 0 && (u.stuckReplans || 0) < STUCK.replans) {
    u.ghostUntil = u.wreckPassUntil = game.time + 2.5;
    replan(game, u, def, S);
    return;
  }
  // Pass 5: the escape rung moves the unit .6 to the side, which counts as displacement progress and restarted the
  // ladder: a unit on ground it could not leave (a flooded hex, a pocket) climbed ghost/replan/escape for ever and never
  // gave up. Net progress toward the goal is the backstop: stuck three times or more and not STUCK.closeGain closer to
  // the goal for STUCK.giveUp ticks (a long detour away from the goal is not stuck episodes), it gives up all the same.
  if (n > STUCK.giveUp || (u.goalStall || 0) >= STUCK.giveUp && (u.stuckEpisodes || 0) >= 3 && n >= STUCK.ghost) {
    S.gaveUp++;
    if (PATH_DIAG.on) PATH_DIAG.gaveUp(game, u);
    const log = game.navStats.stuckLog ??= [];
    log.push({ t: Math.round(game.time), id: u.id, type: u.type, tile: u.tile, goal: tileAt(u.goal.x, u.goal.z), replans: u.stuckReplans || 0 });
    if (log.length > 32) log.shift();
    const civ = game.civs[u.owner];
    // VISION: no note about a destination on undiscovered ground
    if (civ?.human && civ.explored?.[tileAt(u.goal.x, u.goal.z)] && game.time - (civ.stuckNoteAt ?? -Infinity) >= 10) {
      civ.stuckNoteAt = game.time;
      game.notify(u.owner, `${ACTION_UNITS[u.type].name} could not reach its destination and halted.`, { kind: 'unit', quiet: true, tile: u.tile, unit: u.id });
    }
    stopUnit(game, u, true);
  }
}
