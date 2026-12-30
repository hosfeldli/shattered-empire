// AI operations layer (2026-11-18, docs/gameplay-overhaul/AI_OPERATIONS.md). planActionAI (actionAI.js) still picks
// the objective (expand, attack, final assault, defend); this module carries it out:
//  - secureSite: a capture that sticks. Capture-capable infantry inside the zone are put on hold (braced: no
//    attack-move chase, no cover shuffling), more are brought in with an exact plain move, escorts screen the zone
//    and clear contesters. Before this the capture squad arrived on an attack-move, chased the first enemy it saw
//    out of the 1.35-radius zone, and the progress decayed (R7) — 56 % of all zone entries were abandoned.
//  - managePickets: troops passing a free or hostile outpost/ruin detach one squad to take it; a captured site keeps
//    a picket until it is settled. Bounded per difficulty.
//  - runOperation: an attack runs as 1–3 assault task forces on separate approach corridors (lateral rally points,
//    reachable for infantry, penalised for defences and for repeating earlier axes), plus raiders and a home
//    reserve. Forces muster at their rally points, then step off with staggered timing so the axes hit together.
//    Reinforcements join the nearest force at its rally point instead of streaming down the old route.
//  - strategicProgram: stalemate detection (front unchanged for N minutes, repeated failed assaults, late-game
//    parity) → Advanced Systems Lab, Strategic Missile Facility and missile through the player commands
//    (construct, missileBuild, missileLaunch), launched at the defended headquarters blocking the operation or at a
//    massed army, never with own troops in the blast; the operation's assault is timed to the impact.
// Determinism: no randomness at all (ties break on ids). Cost: per planning tick O(own units + seen enemies + sites);
// corridors are cached per operation (7 nav.nearest probes), region checks use the nav's cached components.
import { ACTION_BUILDINGS, ACTION_UNITS, MISSILE_PROJECT, nukeFlight, TIERS } from './actionDefinitions.js';
import { W, aiTier, isWater } from './constants.js';
import { NB, WRAP } from './hex.js';
import * as basesApi from './actionBases.js';
import * as engineersApi from './actionEngineers.js';
import { centerOf, distance, tileAt, wrapX } from './actionNavigation.js';
import { GROUND_PACE, moveGroup as orderGroup } from './actionOrders.js';
import { battleForce } from './actionAITactics.js';   // round 3: strength with armour and posture (used at run time only)
import { ADAPT, styleOf } from './actionAIAdaptive.js';
import { cancelProduction, productionQueues } from './actionProduction.js';   // aimatch: a training spare is stopped before it is cleared
import { CHURN_EVERYWHERE, CRUSH } from './pacing.js';   // pacing (2026-12-22): an overwhelming Final Assault does not walk in step
import { lateClock, paceOf } from './mapPace.js';   // aimatch (2026-12-22): per-map pacing (the late-game clock)
import { breachTarget, walledAt } from './cityWalls.js';   // fb/citywalls: a walled city is breached before its headquarters is stormed
import { followUps, logWave } from './actionAIWaves.js';   // 2026-12-19: late-game waves   // R20: the match style (raiders, artillery preparation)

const { advanceBase, construct, demolish, facilitiesAt, headquarters, openSlots } = basesApi;

// ---------------------------------------------------------------- perception index (perf, 2026-11-19)
// TELEMETRY_ANALYSIS_2026-11-19 B1: a plan call filtered the whole seen-enemy list once per site, unit and candidate
// (O(sites x units), inside sort comparators too). UnitGrid buckets a list once per call; near() returns exactly what
// `list.filter((u) => distance(u, p) < r)` returns, in the same order (indices are sorted), so sums and tie-breaks are
// unchanged. Built from the list it is given, never persisted (rebuilt on demand: save compatible, deterministic).
const PERIOD = W * Math.sqrt(3), CELLS_X = Math.max(1, Math.floor(PERIOD / 3.5)), CELL = PERIOD / CELLS_X;
export class UnitGrid {
  constructor(list) {
    this.list = list;
    this.n = list.length;
    this.cells = new Map();
    for (let i = 0; i < list.length; i++) {
      const k = this.key(this.col(list[i].x), Math.floor(list[i].z / CELL));
      const cell = this.cells.get(k);
      if (cell) cell.push(i); else this.cells.set(k, [i]);
    }
  }
  col(x) { const c = Math.floor((WRAP ? ((x % PERIOD) + PERIOD) % PERIOD : x) / CELL); return WRAP ? ((c % CELLS_X) + CELLS_X) % CELLS_X : c; }
  key(cx, cz) { return cx * 4096 + cz; }
  /** Members with distance(u, p) < r (or <= r with `inclusive`), in list order. */
  near(p, r, inclusive = false) {
    const out = [];
    if (!this.list.length) return out;
    if (WRAP && 2 * r + 2 * CELL >= PERIOD) return this.list.filter((u) => inclusive ? distance(u, p) <= r : distance(u, p) < r);
    const x0 = Math.floor((p.x - r) / CELL), x1 = Math.floor((p.x + r) / CELL), z0 = Math.floor((p.z - r) / CELL), z1 = Math.floor((p.z + r) / CELL);
    const idx = [];
    for (let cx = x0; cx <= x1; cx++) {
      const c = WRAP ? ((cx % CELLS_X) + CELLS_X) % CELLS_X : cx;
      for (let cz = z0; cz <= z1; cz++) {
        const cell = this.cells.get(this.key(c, cz));
        if (!cell) continue;
        for (const i of cell) { const d = distance(this.list[i], p); if (inclusive ? d <= r : d < r) idx.push(i); }
      }
    }
    if (idx.length > 1) idx.sort((a, b) => a - b);
    for (const i of idx) out.push(this.list[i]);
    return out;
  }
  any(p, r, test) {
    if (!this.list.length) return false;
    for (const u of this.near(p, r)) if (!test || test(u)) return true;
    return false;
  }
}
/** The grid over a plan's seen enemies, built once per list. */
export function enemyGrid(enemy) {
  if (!enemy) return new UnitGrid([]);
  if (enemy._grid?.list === enemy && enemy._grid.n === enemy.length) return enemy._grid;
  const g = new UnitGrid(enemy);
  Object.defineProperty(enemy, '_grid', { value: g, enumerable: false, configurable: true, writable: true });
  return g;
}

// Per difficulty. axes: assault task forces at most; raid: 0 never, 1 once the enemy turtles, 2 whenever the army
// is large enough; reserve: share of the ground army kept home; pickets: squads left on captured/passed sites;
// nukeAfter: earliest second a stalemate can start the strategic programme; frontStall: seconds without any base
// changing hands that count as a stalemate; failures: failed assaults on one target that count as a stalemate;
// cooldown: seconds between strategic launches; armyGate: the programme takes its next step (and banks for it) only
// with the army at this share of its floor (balance pass 2026-11-18: brutal's missile comes on top of a full army).
// R10 (2026-12-18, 4v4s over in 15 minutes): strategic missiles from minute 26-30 (nukeAfter was 17-22 minutes); R10 verify (2026-12-19): 23-25
export const PROFILES = {
  easy: { axes: 1, raid: 0, reserve: 0, pickets: 1, nukeAfter: 2400, frontStall: 600, failures: 3, cooldown: 480 },
  normal: { axes: 2, raid: 1, reserve: .1, pickets: 3, nukeAfter: 1500, frontStall: 420, failures: 2, cooldown: 300 },
  hard: { axes: 3, raid: 2, reserve: .1, pickets: 4, nukeAfter: 1440, frontStall: 330, failures: 2, cooldown: 240 },
  expert: { axes: 3, raid: 2, reserve: .12, pickets: 5, nukeAfter: 1380, frontStall: 270, failures: 2, cooldown: 180 },
  brutal: { axes: 3, raid: 2, reserve: .12, pickets: 5, nukeAfter: 1380, frontStall: 240, failures: 2, cooldown: 150, armyGate: .9 },
};
// R9: the Adaptive AI reads the row of the tier nearest its current level (constants.aiTier)
export const profileOf = (civ) => PROFILES[aiTier(civ)] || PROFILES.normal;

const INFANTRY = ACTION_UNITS.rifle_squad, TRACKED = ACTION_UNITS.tank, WHEELED = ACTION_UNITS.armored_car;
const strength = (u) => ACTION_UNITS[u.type].atk * Math.max(.25, u.hp / u.maxHp);
const sumStrength = (list) => list.reduce((n, u) => n + strength(u), 0);
const value = (type) => (ACTION_UNITS[type]?.cost.materials || 0) + (ACTION_UNITS[type]?.cost.energy || 0);
const isAir = (u) => !!ACTION_UNITS[u.type].air;
export const capturer = (u) => !!ACTION_UNITS[u.type].capture && u.type !== 'engineer';
const artillery = (u) => ACTION_UNITS[u.type].cat === 'artillery';
const angleGap = (a, b) => Math.abs(Math.atan2(Math.sin(a - b), Math.cos(a - b)));
const bearing = (game, from, to) => Math.atan2(game.dx(from.x, to.x), to.z - from.z);
const toward = (p, angle, r) => ({ x: p.x + Math.sin(angle) * r, z: p.z + Math.cos(angle) * r });
const lerp = (game, a, b, f) => game.lerpPoint(a, b, f);
const SHARES = [[1], [.6, .4], [.48, .3, .22]];

function note(game, p, text) {
  game.tm?.aiNote(p, text);   // telemetry (read-only, docs/TELEMETRY.md): operation, raid and missile reasons
  p.notes.unshift({ time: Math.round(game.time), text });
  if (p.notes.length > 18) p.notes.pop();
}

/**
 * Perf (2026-11-19, TELEMETRY_ANALYSIS B1): two thirds of a late plan call was spent routing re-issued orders. A unit
 * needs a fresh order toward `point` only when it is not already on its way there (a goal near it, or a group route
 * still queued: re-ordering those re-queued them every pass), not standing there, not executing an attack order and
 * not in a firefight right now.
 */
export function needsOrder(game, u, point, near = 3.5) {
  if (u.groupJob) return false;
  // 2026-12-19 (behaviour probe: combat-driven reversals in Ops): a unit in a tactical move (cover, a pull-back:
  // u.tacticalResume) resumes its own goal afterwards; re-ordering it now cancelled the move and the resume, and it swung
  // between the two
  if (u.tacticalResume?.goal) return distance(u.tacticalResume.goal, point) > near;
  if (u.goal) return distance(u.goal, point) > near;
  if (u.attack) { const t = game.units.get(u.attack) || game.buildings.get(u.attack); if (t && t.hp > 0) return false; }
  if (u.target && game.time - (u.lastCombat ?? -99) < 3) return false;
  return distance(u, point) > near + 1.5;
}

/** The members of `list` within r of any of `units` (as list.filter(... units.some ...)), in list order. */
export function nearAny(list, units, r) {
  if (!list.length || !units.length) return [];
  const grid = enemyGrid(list), hit = new Set();
  for (const u of units) for (const e of grid.near(u, r)) hit.add(e);
  return hit.size ? list.filter((e) => hit.has(e)) : [];
}
const closest = (units, p) => { let best = Infinity; for (const u of units) { const d = distance(u, p); if (d < best) best = d; } return best; };

/**
 * Perf (2026-11-19): every group order of 4+ ground units builds a shared flow field over the map (nav.primeGroup) in
 * the call that gives it, even when all its routes are queued. A plan call gives at most `aiOrders.left` such orders
 * (planActionAI sets AI_GROUP_ORDERS per call and lifts the limit afterwards); the rest wait for the next plan call
 * (each caller retries on its own timer). Withdrawals and blast clearances are `urgent` and always go out.
 */
export const aiOrders = { left: Infinity };
export function moveGroup(game, group, point, opts = {}) {
  let ground = 0;
  for (const u of group) if (!ACTION_UNITS[u.type].air) ground++;
  if (ground >= 4 && !opts.urgent) {
    if (aiOrders.left <= 0) return { error: 'Order deferred to the next plan.', code: 'deferred', deferred: true };
    aiOrders.left--;
  }
  return orderGroup(game, group, point, opts);
}

/**
 * R54 (2026-12-18): a site an ally (a human teammate or an allied AI) holds, or is capturing right now, is never a
 * capture objective: allied units cannot take it (actionCapture), and squads sent there stood in the zone for good.
 * Teams share vision and ownership, so this reads the live site, never the civ's remembered siteIntel (which only
 * refreshes while the tile is in view, and kept a stale "free" owner for a site the teammate took out of sight).
 */
export function allyClaim(game, civ, id) {
  const s = game.siteById.get(id);
  if (!s) return false;
  if (s.owner >= 0 && s.owner !== civ.id && game.allied(civ.id, s.owner)) return true;
  return s.by >= 0 && s.by !== civ.id && s.progress > 0 && game.allied(civ.id, s.by);
}

/** Connected land region of a point for a movement class (cached by the navigation), -1 when unknown. */
function region(game, point, def) {
  const t = tileAt(point.x, point.z);
  return t < 0 ? -1 : game.nav.componentOf(t, def);
}
/** Can this unit's movement class reach the point at all (rivers without bridges, sea)? Unknown counts as yes. */
export function canReach(game, u, point) {
  const def = ACTION_UNITS[u.type];
  if (def.air) return true;
  const a = region(game, u, def), b = region(game, point, def);
  return a < 0 || b < 0 || a === b;
}

// ---------------------------------------------------------------- ground-route waypoints (shorestuck, 2026-12-21)
/**
 * The user's report (0.11.0, Stepping Stones): "the AI grouped all of their troops on the shore and they appeared to be
 * stuck". The late approach march and the follow-up staging placed their points on the straight line between the army
 * (or home) and the objective. On an archipelago that line crosses the sea: the bound's point had no land within 3, the
 * march kept no waypoint and gave no order, the body never closed in, so it never got a new waypoint either (a 100+ unit
 * army idle by its home shore for 25 minutes, launch after launch); the staging point snapped to the nearest shore, often
 * a bridge exit, where the held reinforcements jammed the crossing. These points now lie ON the ground route the troops
 * will walk (the navigation's cached coarse route for the force's most restrictive movement class), on open ground (not a
 * bridge, ford or a one-hex neck), so a bound always moves the body along a way it can take.
 *
 * routeAlong: the coarse tile route from `from` to `to` for the first class in `defs` that can make it (same land region
 * at both ends), with its running length (world units). Null when none can. Deterministic; one cached A* per call.
 */
export function routeAlong(game, from, to, defs = [WHEELED, TRACKED, INFANTRY]) {
  const nav = game.nav;
  for (const def of defs) {
    const a = nav.nearest(from, def, 2.5), b = nav.nearest(to, def, 3);
    if (!a || !b) continue;
    const ta = tileAt(a.x, a.z), tb = tileAt(b.x, b.z);
    if (ta < 0 || tb < 0) continue;
    const ca = nav.componentOf(ta, def);
    if (ca < 0 || ca !== nav.componentOf(tb, def)) continue;
    const tiles = nav.strategic(ta, tb, def, false, true, Math.max(4300, game.world.terr.length >> 2));
    if (!tiles?.length) continue;
    const cum = new Float64Array(tiles.length);
    for (let i = 1; i < tiles.length; i++) cum[i] = cum[i - 1] + distance(centerOf(tiles[i - 1]), centerOf(tiles[i]));
    return { tiles, cum, total: cum[tiles.length - 1], def };
  }
  return null;
}
/** An open hex: every neighbour is ground this class can stand on, and it is no river, ford or bridge hex. */
function openGround(game, t, def) {
  const w = game.world;
  if (w.river[t] || isWater(w.terr[t])) return false;
  for (let d = 0; d < 6; d++) {
    const n = NB[t * 6 + d];
    if (n < 0 || w.river[n] || !Number.isFinite(game.nav.centreCost(n, def))) return false;
  }
  return true;
}
/**
 * The point `at` world units along a routeAlong route (clamped to it), moved a few hexes forward (else back) to open
 * ground so a crowd standing there does not plug a crossing. Returns { x, z, left } (left: route length still to go).
 */
export function pointAlong(game, R, at) {
  const n = R.tiles.length;
  let i = 0;
  while (i < n - 1 && R.cum[i] < at) i++;
  let k = i;
  if (!openGround(game, R.tiles[k], R.def)) {
    k = -1;
    for (let s = 1; s <= 4 && k < 0; s++) {
      if (i + s < n && openGround(game, R.tiles[i + s], R.def)) k = i + s;
      else if (i - s >= 0 && openGround(game, R.tiles[i - s], R.def)) k = i - s;
    }
    if (k < 0) k = i;
  }
  // aimarch: off a rock or a settlement centre on that hex (a hex centre is no standing point by itself)
  const c = groundSpot(game, centerOf(R.tiles[k]), [TRACKED, R.def, INFANTRY], 1.6) || centerOf(R.tiles[k]);
  return { x: c.x, z: c.z, left: R.total - R.cum[k] };
}
/**
 * aimarch (2026-12-23): the nearest point to `p` (within `max`) the first class of `defs` that can stand near it can
 * stand on, in that class's land region at `p` when `p` lies in one (never across a river or on another island); null when
 * none of the classes can stand within `max`. Rocks, settlement centres, walls and water all fail canStand.
 */
export function groundSpot(game, p, defs = [TRACKED, INFANTRY], max = 2.5) {
  const nav = game.nav, t = tileAt(p.x, p.z);
  for (const def of defs) {
    if (nav.canStand(p.x, p.z, def)) return { x: p.x, z: p.z };
    const comp = t >= 0 ? nav.componentOf(t, def) : -1;
    const s = nav.nearest(p, def, max, comp > 0 ? (x, z) => nav.componentOf(tileAt(x, z), def) === comp : null);
    if (s) return s;
  }
  return null;
}
/** The ground classes a group needs routes for, most restrictive first (wheeled, tracked, infantry). */
export function routeClasses(units) {
  let wheeled = false, tracked = false;
  for (const u of units) { const m = ACTION_UNITS[u.type].move; if (m === 'wheeled') wheeled = true; else if (m === 'tracked') tracked = true; }
  return [...(wheeled ? [WHEELED] : []), ...(tracked ? [TRACKED] : []), INFANTRY];
}
/**
 * A staging point `frac` of the way from `home` to `target` along the ground route (the follow-up waves' gathering
 * point and the factories' rally while an operation runs). Cached in `holder` per home/target; falls back to the old
 * straight-line point when no ground route exists (a target over water: infantry wade nowhere, aircraft fly).
 */
export function routeStaging(game, holder, home, target, frac) {
  const key = `${Math.round(home.x * 4)}:${Math.round(home.z * 4)}:${target.id ?? Math.round(target.x * 4) + ',' + Math.round(target.z * 4)}:${frac}`;
  const memo = holder.stagingMemo;
  if (memo?.key === key && game.time - memo.at < 60) return { x: memo.x, z: memo.z };
  const R = routeAlong(game, home, target);
  const p = R ? pointAlong(game, R, R.total * frac) : (({ x, z }) => groundSpot(game, { x, z }) || { x, z })(lerp(game, home, target, frac));
  holder.stagingMemo = { key, at: game.time, x: p.x, z: p.z };
  return { x: p.x, z: p.z };
}

// ---------------------------------------------------------------- known defences
/** Hostile armed field works this civ has seen (remembered until seen gone). Refreshed at most every 10 s. */
export function knownDefences(game, civ, p) {
  if (p.defenceMemo && game.time - p.defenceMemo.at < 10) return p.defenceMemo.list;
  const seen = p.seenDefences ??= {};
  for (const id of Object.keys(seen)) {
    const b = game.buildings.get(+id);
    if (!b || b.hp <= 0) { if (!b && civ.visible[seen[id].tile]) delete seen[id]; else if (b) delete seen[id]; }
  }
  for (const b of game.buildings.values()) {
    const def = ACTION_BUILDINGS[b.type];
    if (!def?.field || !def.attack || b.done === false || !game.hostile(civ.id, b.owner) || !civ.visible[b.tile]) continue;
    seen[b.id] = { x: b.x, z: b.z, tile: b.tile, owner: b.owner, atk: def.attack };
  }
  const list = Object.values(seen);
  p.defenceMemo = { at: game.time, list };
  return list;
}

// ---------------------------------------------------------------- capture that sticks
/**
 * Take a capture zone and hold it until it flips. `holder` keeps the per-site order timers (the plan for the main
 * operation, a raid force for raids). Returns { holders, contested, captured }.
 */
export function secureSite(game, civ, holder, group, site, enemy) {
  const live = game.siteById.get(site.id) || site;
  let st = holder.capture;
  if (!st || st.site !== live.id) st = holder.capture = { site: live.id, ordered: {}, escortAt: -99, best: 1e6, progressAt: game.time, issued: 0 };
  const capturers = group.filter(capturer).sort((a, b) => distance(a, live) - distance(b, live) || a.id - b.id);
  const inner = live.radius * .78;
  const holders = capturers.filter((u) => distance(u, live) <= inner);
  const want = Math.min(capturers.length, live.slots ? 3 : 2);
  // braced units neither chase on an attack-move nor shuffle for cover; any later order clears the brace
  const brace = holders.filter((u) => !u.braced || u.goal);
  if (brace.length) game.command(civ.id, { c: 'hold', units: brace.map((u) => u.id) });
  const bring = holders.length < want ? capturers.filter((u) => !holders.includes(u)).slice(0, want - holders.length) : [];
  // the last few metres on a plain move straight to the centre: an attack-move here is what pulled squads out
  const near = bring.filter((u) => distance(u, live) < 3.4 && game.time - (st.ordered[u.id] ?? -99) > 6);
  if (near.length) {
    moveGroup(game, near, live, { mode: 'move', exact: true });
    for (const u of near) st.ordered[u.id] = game.time;
  }
  const far = bring.filter((u) => distance(u, live) >= 3.4);
  if (far.length) advance(game, st, far, live, 'assault');
  // escorts: clear contesters first, otherwise screen the zone on the side the enemy comes from
  const busy = new Set([...holders, ...bring].map((u) => u.id));
  const escorts = group.filter((u) => !busy.has(u.id) && !isAir(u) && canReach(game, u, live));
  const threats = enemyGrid(enemy).near(live, live.radius + 2.4).filter((e) => !isAir(e));
  if (escorts.length && threats.length && game.time - st.escortAt > 6) {
    const front = threats.sort((a, b) => distance(a, live) - distance(b, live) || a.id - b.id)[0];
    const near = escorts.filter((u) => distance(u, live) < 10 && needsOrder(game, u, front, 2.5));
    if (near.length) moveGroup(game, near, front, { mode: 'assault' });
    st.escortAt = game.time;
  } else if (escorts.length && game.time - st.escortAt > 12) {
    const foe = enemyGrid(enemy).near(live, 12).filter((e) => !isAir(e)).sort((a, b) => distance(a, live) - distance(b, live) || a.id - b.id)[0];
    const centre = escorts.reduce((c, u) => ({ x: c.x + game.dx(live.x, u.x) / escorts.length, z: c.z + (u.z - live.z) / escorts.length }), { x: live.x, z: live.z });
    const guard = foe ? lerp(game, live, foe, Math.min(.6, 2.3 / Math.max(.1, distance(live, foe)))) : lerp(game, live, centre, Math.min(.8, 2.3 / Math.max(.1, distance(live, centre))));
    const idle = escorts.filter((u) => !u.goal && !u.attack && distance(u, guard) > 2.6);
    if (idle.length) moveGroup(game, idle, guard, { mode: 'assault' });
    st.escortAt = game.time;
  }
  return { holders: holders.length, contested: !!live.contested, captured: live.owner === civ.id, coming: bring.length };
}

/** Order a group toward a point, re-issuing only when it stalls (shared by captures, raids and task forces). */
function advance(game, holder, group, point, mode) {
  if (!group.length) return false;
  if (group.filter((u) => distance(u, point) < 2.8).length >= Math.max(1, Math.ceil(group.length * .7))) { holder.progressAt = game.time; return true; }
  const nearest = Math.min(...group.map((u) => distance(u, point)));
  if ((holder.best ?? 1e6) > nearest + .65) { holder.best = nearest; holder.progressAt = game.time; }
  // moving toward *this* point: members still walking to a rally or stage need the order (counting any goal left
  // the front of a launched force parked at its rally while the rest marched in)
  const moving = group.some((u) => u.goal && distance(u.goal, point) < 4);
  if (holder.issued && (moving && game.time - holder.progressAt < 19 || game.time - holder.issued < 8)) return true;
  // 0.8.1 (difficulty separation: the faster an AI planned, the worse it fought): members in a firefight right now, or
  // falling back broken, are not re-ordered; a fresh attack-move every 8 s reset their aim and their set-up
  const fresh = group.filter((u) => !(u.target && game.time - (u.lastCombat ?? -99) < 3) && !(u.brokenUntil > game.time) && !u.groupJob);
  if (!fresh.length) return true;
  const result = moveGroup(game, fresh, point, { mode, exact: mode === 'assault' && fresh.length <= 12 });
  if (result.deferred) return true;
  holder.issued = game.time;
  // a 'bridge' refusal (vehicles only, the river unbridged) is not a stall: the road is being built (bridgeToward)
  if (result.error && result.code === 'bridge') { holder.progressAt = game.time; return false; }
  if (result.error || holder.progressAt + 24 < game.time) {
    holder.failures = (holder.failures || 0) + 1;
    holder.progressAt = game.time;
  }
  return !result.error;
}

// ---------------------------------------------------------------- pickets
/** Units held by pickets (and the capture holders of the current operation) are not drafted elsewhere. */
export const picketIds = (p) => new Set((p.pickets || []).map((k) => k.unit));

/** Leave one of the squads that just took `site` there as a picket until the site is settled. */
export function leavePicket(game, civ, p, owned, site) {
  p.pickets ??= [];
  if (p.pickets.some((k) => k.site === site.id)) return;
  const taken = picketIds(p);
  const u = owned.filter((v) => capturer(v) && !taken.has(v.id) && distance(v, site) <= site.radius + .4)
    .sort((a, b) => ACTION_UNITS[a.type].atk - ACTION_UNITS[b.type].atk || a.id - b.id)[0];
  if (!u) return;
  p.pickets.push({ unit: u.id, site: site.id, since: game.time, securedAt: game.time });
  p.troops = p.troops.filter((id) => id !== u.id);
}

export function managePickets(game, civ, p, owned, enemy) {
  const prof = profileOf(civ);
  p.pickets = (p.pickets || []).filter((k) => {
    const u = game.units.get(k.unit), s = game.siteById.get(k.site);
    if (!u || u.hp <= 0 || u.owner !== civ.id || !s) return false;
    if (s.owner !== civ.id && allyClaim(game, civ, s.id)) return false;   // R54: an ally took it (or is taking it)
    if (s.owner === civ.id) {
      k.securedAt ??= game.time;
      // an outpost is safe after 45 s; a city ruin once its headquarters stands (or after 100 s)
      if (game.time - k.securedAt > (s.slots ? (s.hq ? 0 : 100) : 45)) return false;
    } else {
      if (game.time - k.since > 120 && !(s.by === civ.id && s.progress > 0)) return false;   // bounded attempt
      if (sumStrength(enemyGrid(enemy).near(s, 3.5).filter((e) => !isAir(e))) > strength(u) * 3) return false;   // overrun: let it go
    }
    return true;
  });
  for (const k of p.pickets) {
    const u = game.units.get(k.unit), s = game.siteById.get(k.site);
    if (distance(u, s) > s.radius * .78) {
      if (game.time - (k.order ?? -99) > 8) { moveGroup(game, [u], s, { mode: 'move', exact: true }); k.order = game.time; }
    } else if (!u.braced || u.goal) game.command(civ.id, { c: 'hold', units: [u.id] });
  }
  if (game.time < (p.picketAt || 0)) return;
  p.picketAt = game.time + 6;
  // 0.8.1 (difficulty separation): one picket in the first ten minutes at every level; early pickets thinned the army that
  // fights over the expansions (a Standard AI met a Relaxed one piecemeal and lost the early skirmishes)
  const limit = Math.min(game.time < 600 ? 1 : prof.pickets, 1 + Math.floor(owned.length / 12));
  if (p.pickets.length >= limit) return;
  const taken = picketIds(p), wounded = new Set(p.wounded || []);
  // behaviour pass (2026-12-19): a base guard on duty, a probe or a Blight hive strike is not left as a picket (the two jobs ordered it back and forth)
  if (p.guard && p.guard.until > game.time) for (const id of p.guard.ids) wounded.add(id);
  for (const id of p.probe?.ids || []) wounded.add(id);
  for (const id of p.hiveStrike?.ids || []) wounded.add(id);
  // fb/aiplay: nor an opening outpost pair (actionAIEconomy.grabOutposts), whose outpost is not picketed either
  for (const e of p.grab || []) for (const id of e.ids) wounded.add(id);
  for (const s of game.sites) {
    if (s.hq || s.owner === civ.id || allyClaim(game, civ, s.id)) continue;   // R54: allies' sites and captures
    if ((p.grab || []).some((e) => e.site === s.id)) continue;
    // the operation's own objective is taken by the operation; raid targets by the raiders
    if (s.id === p.target || p.pickets.some((k) => k.site === s.id) || (p.op?.forces || []).some((f) => f.raid?.site === s.id)) continue;
    const mine = game.movers.query(s.x, s.z, 3.2, []).filter((u) => u.owner === civ.id && u.hp > 0 && !u.auto && capturer(u) &&
      !taken.has(u.id) && !wounded.has(u.id) && u.id !== p.scoutId);
    if (!mine.length) continue;
    const danger = enemyGrid(enemy).near(s, 4.5).filter((e) => !isAir(e));
    if (sumStrength(danger) > sumStrength(mine) * .8) continue;
    const u = mine.sort((a, b) => ACTION_UNITS[a.type].atk - ACTION_UNITS[b.type].atk || distance(a, s) - distance(b, s) || a.id - b.id)[0];
    p.pickets.push({ unit: u.id, site: s.id, since: game.time });
    taken.add(u.id);
    p.troops = p.troops.filter((id) => id !== u.id);
    moveGroup(game, [u], s, { mode: 'move', exact: true });
    if (p.pickets.length >= limit) break;
  }
}

// ---------------------------------------------------------------- approach corridors
/**
 * Up to `count` rally points around the target on genuinely different bearings (>= 55° apart), each reachable by
 * infantry from home. Scored by detour length, known defences near the rally, roads (a bonus), and the axes used in
 * the last 15 minutes against this target or near this rally (a penalty that fades with time). Cached 2 minutes.
 */
export function corridors(game, civ, p, home, target, count) {
  const key = `${home.id ?? home.x}:${target.id}:${count}`;
  if (p.corridorCache?.key === key && game.time - p.corridorCache.at < 120) return p.corridorCache.list;
  const length = distance(home, target), R = Math.max(5.5, Math.min(8.5, length * .32));
  const direct = bearing(game, target, home);
  const homeRegion = region(game, home, INFANTRY);
  const memory = (p.axisLog || []).filter((a) => game.time - a.time < 900);
  const defences = knownDefences(game, civ, p).filter((d) => distance(d, target) < R + 6);
  const candidates = [];
  for (const delta of [0, .7, -.7, 1.3, -1.3, 1.9, -1.9]) {
    const angle = direct + delta;
    const spot = game.nav.nearest(toward(target, angle, R), INFANTRY, 2.2);
    if (!spot) continue;
    const r = region(game, spot, INFANTRY);
    if (homeRegion > 0 && r > 0 && r !== homeRegion) continue;
    const t = tileAt(spot.x, spot.z);
    let score = distance(home, spot) + distance(spot, target) * .5 + defences.filter((d) => distance(d, spot) < 4.5).length * 3;
    for (const m of memory) if ((m.target === target.id || distance(m.point, spot) < 6) && angleGap(m.angle, angle) < .6)
      score += 2 + 7 * (1 - (game.time - m.time) / 900);
    if (t >= 0 && game.world.road[t]) score -= 1.5;
    const vehicles = { tracked: region(game, home, TRACKED) === region(game, spot, TRACKED), wheeled: region(game, home, WHEELED) === region(game, spot, WHEELED) };
    // a wide flank goes round through a stage point first, so it does not walk the main axis and turn at the end
    const stage = Math.abs(delta) >= 1.25 ? game.nav.nearest(toward(target, direct + delta * .55, R * 1.7), INFANTRY, 2.2) : null;
    candidates.push({ angle, delta, rally: spot, stage: stage && region(game, stage, INFANTRY) === r ? stage : null, score, vehicles });
  }
  candidates.sort((a, b) => a.score - b.score || Math.abs(a.delta) - Math.abs(b.delta) || a.delta - b.delta);
  const list = [];
  for (const c of candidates) {
    if (list.length >= count) break;
    if (list.every((q) => angleGap(q.angle, c.angle) >= .95)) list.push(c);
  }
  p.corridorCache = { key, at: game.time, list };
  return list;
}

// ---------------------------------------------------------------- roads and bridges
/**
 * Order an engineer road (with bridges) from `from` toward `to` through NAVIGATION's roadRouteBetween, under player
 * rules. Deduped per key (an operation or expansion target): a preview first, checked against the bank (the
 * strategic reserve plus 120), then the order; a refusal backs off 90 s, 180 s, ... up to 8 min; an ordered road is
 * not re-planned for 10 minutes. One map-wide search per call, so this runs only when a crossing is needed.
 */
/** fb/infra: the bridge type cut-off vehicles need: a girder bridge for tanks and other tracked hulls (or when unknown),
 * otherwise the cheaper timber trestle (wheeled vehicles). Infantry swim, so the AI never needs a footbridge. */
export const aiBridgeKind = (units) => (!units || !units.length || units.some((u) => ACTION_UNITS[u.type]?.move === 'tracked') ? 'girder' : 'trestle');

export function bridgeToward(game, civ, p, from, to, key, units = null) {
  // the road itself is paved (the AI's links carry its whole army)
  const bridge = aiBridgeKind(units);
  const route = engineersApi.roadRouteBetween || basesApi.roadRouteBetween;
  if (typeof route !== 'function') return null;
  const roads = p.roads ??= {};
  const r = roads[key] ??= { tries: 0, next: 0 };
  if (r.ok && game.time - r.at < 600 || game.time < r.next) return r;
  const backoff = (code) => { r.ok = false; r.error = code; r.tries++; r.next = game.time + Math.min(480, 45 * 2 ** r.tries); return r; };
  let plan = route(game, civ, from, to, { preview: true, bridge });
  // the far end may lie in hostile, unseen or other players' ground: then bridge as far as the rules allow (60 %, 35 %)
  const far = to;
  for (const f of [.6, .35]) {
    if (!plan?.error || !['territory', 'hostile', 'hidden', 'length', 'foundation', 'blocked'].includes(plan.code)) break;
    to = game.lerpPoint(from, far, f);
    plan = route(game, civ, from, to, { preview: true, bridge });
  }
  if (plan?.error) return backoff(plan.code);
  const reserve = (p.nuke?.saving && p.nuke.reserve?.materials) || 0;
  if (civ.res.materials - (plan.cost?.materials || 0) < reserve + 120) { r.error = 'funds'; r.next = game.time + 30; return r; }
  const done = route(game, civ, from, to, { bridge });
  if (done?.error) return backoff(done.code);
  r.ok = true; r.at = game.time; r.tries = 0; r.error = null;
  if (done.bridges) note(game, p, `Engineers ordered to bridge the river (${done.bridges} bridge segment${done.bridges > 1 ? 's' : ''}).`);
  return r;
}
/** Ground vehicles in `units` that cannot reach `point` without a bridge (infantry wade, aircraft fly). */
export const cutOff = (game, units, point) => units.filter((u) => !isAir(u) && ACTION_UNITS[u.type].move !== 'infantry' && !canReach(game, u, point));

// ---------------------------------------------------------------- task forces
function poolOf(game, civ, p, owned) {
  const wounded = new Set([...(p.wounded || []), ...(p.probe?.ids || [])]), pickets = picketIds(p);   // R20: + a probe
  const guard = p.guard && p.guard.until > game.time ? new Set(p.guard.ids) : null;
  // R55: aircraft fly with the air wing (actionAIAir.airWing), not in the ground operations
  return owned.filter((u) => !isAir(u) && !wounded.has(u.id) && u.id !== p.scoutId && !pickets.has(u.id) &&
    !guard?.has(u.id) && ACTION_UNITS[u.type].ability !== 'repair' && u.type !== 'engineer' && ACTION_UNITS[u.type].atk > 0 &&
    u.type !== 'scout_buggy' && u.type !== 'recon_drone' &&
    // round 3 (militia traded at 0.27x their value in assaults): militia are the home guard, the pickets and the cheap
    // capture squads of expansions (planActionAI), never assault troops
    u.type !== 'militia');
}

const ROLE_ORDER = (u) => artillery(u) ? 3 : ACTION_UNITS[u.type].move === 'infantry' ? 2 : isAir(u) ? 4 : 1;

/** Split the army into the operation's forces (first call) and file new units into the nearest one (later calls). */
function assignForces(game, civ, p, op, pool, home, target) {
  const prof = profileOf(civ);
  const inForce = new Map(), present = new Set(pool.map((u) => u.id));
  for (const f of op.forces) {
    f.ids = f.ids.filter((id) => present.has(id));
    for (const id of f.ids) inForce.set(id, f);
    // forget members that left (dead, wounded, detached): the per-unit memories stay as small as the force
    for (const memo of [f.joined, f.reached]) if (memo) for (const id of Object.keys(memo)) if (!inForce.has(+id)) delete memo[id];
  }
  const ground = pool.filter((u) => !isAir(u));
  const fresh = pool.filter((u) => !inForce.has(u.id)).sort((a, b) => ROLE_ORDER(a) - ROLE_ORDER(b) || strength(b) - strength(a) || a.id - b.id);
  const final = p.state === 'Final Assault';
  if (!op.forces.length) {
    // Stalemate pass (2026-11-19): a Final Assault is one concentrated blow: a main thrust and at most one flank, no
    // raiders, a smaller home reserve
    const axes = Math.min(final ? 2 : prof.axes, ground.length >= 30 ? 3 : ground.length >= 14 ? 2 : 1);
    let lanes = corridors(game, civ, p, home, target, axes);
    if (!lanes.length) {
      // no rally point reachable from home: take the straight line (a target over water fails and is avoided)
      const R = Math.max(5.5, Math.min(8.5, distance(home, target) * .32));
      lanes = [{ angle: bearing(game, target, home), delta: 0, rally: lerp(game, target, home, Math.min(.5, R / Math.max(.1, distance(home, target)))), stage: null, vehicles: { tracked: true, wheeled: true } }];
      op.unreachable = true;
    }
    const shares = final && lanes.length === 2 ? [.72, .28] : SHARES[lanes.length - 1];
    lanes.forEach((lane, i) => op.forces.push({ role: i ? 'flank' : 'main', share: shares[i], ids: [], ...lane, failures: 0, progressAt: game.time, best: 1e6, issued: 0 }));
    const turtled = isTurtled(game, civ, p, target), raidLevel = Math.max(0, Math.min(2, prof.raid + styleOf(civ).raid));   // R20: raiders raid more
    // a raiding AI with armoured cars sends them raiding from a smaller army (they are bought for it, actionAI.js raidCars)
    const raiders = raidLevel >= 1 && ground.length >= 10 && ground.filter((u) => u.type === 'armored_car').length >= 2;
    if (!final && (raidLevel === 2 && ground.length >= 18 || raidLevel >= 1 && turtled && ground.length >= 14 || raiders))
      op.forces.push({ role: 'raid', share: 0, ids: [], failures: 0, progressAt: game.time, best: 1e6, issued: 0 });
    if (prof.reserve && ground.length >= 16) op.forces.push({ role: 'reserve', share: 0, ids: [], post: lerp(game, home, target, .1) });
  }
  const assault = op.forces.filter((f) => f.role === 'main' || f.role === 'flank');
  const raid = op.forces.find((f) => f.role === 'raid' && !f.closed), reserve = op.forces.find((f) => f.role === 'reserve' && !f.closed);
  const total = () => op.forces.reduce((n, f) => n + f.ids.length, 0) || 1;
  for (const u of fresh) {
    const air = isAir(u);
    // the home reserve fills first from what stands near home; raiders take fast vehicles and a few capture squads
    if (reserve && !air && reserve.ids.length < Math.round(ground.length * prof.reserve) && distance(u, home) < 9 && ROLE_ORDER(u) <= 2) { reserve.ids.push(u.id); continue; }
    if (raid && !air && raid.ids.length < Math.max(3, Math.min(6, Math.round(ground.length * .12))) &&
      (capturer(u) && raid.ids.filter((id) => game.units.get(id) && capturer(game.units.get(id))).length < 2 || ACTION_UNITS[u.type].speed >= 1.2 && ROLE_ORDER(u) === 1)) { raid.ids.push(u.id); continue; }
    const options = assault.filter((f) => air || canReach(game, u, f.rally));
    if (!options.length) { (reserve || assault[0]).ids.push(u.id); continue; }   // a river cuts this unit off: home duty
    let best = null, score = Infinity;
    for (const f of options) {
      const over = f.ids.length / total() / f.share;
      const s = (op.launched ? distance(u, f.rally) : 0) + over * 12;
      if (s < score) { score = s; best = f; }
    }
    best.ids.push(u.id);
  }
  for (const f of op.forces) { f.joined ??= {}; for (const id of f.ids) f.joined[id] ??= game.time; }
}

function isTurtled(game, civ, p, target) {
  const failed = Object.values(p.failedAt || {}).reduce((n, v) => n + v, 0);
  return failed >= 1 || knownDefences(game, civ, p).filter((d) => distance(d, target) < 7).length >= 4;
}

/**
 * Waypoint a force member heads for next: the stage (wide flanks), then the rally, then the objective. Each member's
 * progress is remembered (f.reached: 1 = stage passed, 2 = rally reached), so a squad that cut a corner near the
 * objective still forms up at its own rally instead of joining whichever axis it happened to walk along.
 */
function nextLeg(f, u) {
  const reached = (f.reached ??= {});
  let leg = reached[u.id] || (f.stage ? 0 : 1);
  if (leg === 0 && (distance(u, f.stage) < 3 || distance(u, f.rally) < 3.5)) leg = 1;
  if (leg === 1 && distance(u, f.rally) < 3.5) leg = 2;
  reached[u.id] = leg;
  return leg === 0 ? f.stage : leg === 1 ? f.rally : null;
}

/**
 * March members toward their next waypoint; returns the members already at or past the rally (with `ordered`: true when
 * an order went out). `now`: skip the force's 11 s march timer (engage's reinforcements, which keep their own timer).
 */
function march(game, f, units, target, now = false) {
  const ahead = [], legs = new Map();
  // round 3 (AI-vs-AI trace, Compass Rose: an 8-minute Final Assault never scratched the headquarters): once a force has
  // stepped off, members already at the objective fight there. They used to be sent back to their rally, and a flank's
  // rally leg is a plain move, so a dozen troops stood next to the enemy headquarters without firing a shot.
  const stepped = f.goAt != null && game.time >= f.goAt;
  for (const u of units) {
    const leg = isAir(u) || stepped && distance(u, target) < 7 ? null : nextLeg(f, u);
    if (!leg) ahead.push(u); else { const list = legs.get(leg) || []; list.push(u); legs.set(leg, list); }
  }
  let ordered = false;
  if (now || game.time - (f.marchAt ?? -99) > 11) {
    for (const [leg, list] of legs) {
      const idle = list.filter((u) => needsOrder(game, u, leg));
      if (!idle.length) continue;
      // the march fights its way (attack-move). Only a wide flank's leg from its stage round the objective to its rally
      // is a plain move, or that column is drawn into the defences it is meant to bypass. (Plain moves on every axis
      // cost fights: 7 of 15 test matches ended in 30 min against 10 of 15 with attack-moves.)
      const close = f.stage && leg === f.rally ? idle.filter((u) => distance(u, target) < distance(f.rally, target) + 5) : [];
      const a = close.length ? moveGroup(game, close, leg, { mode: 'move' }) : null;
      const b = close.length < idle.length ? moveGroup(game, idle.filter((u) => !close.includes(u)), leg, { mode: 'assault' }) : null;
      if (!a?.deferred && !b?.deferred) ordered = true;
    }
    if (ordered) f.marchAt = game.time;
  }
  ahead.ordered = ordered;
  return ahead;
}

/** aisiege (2026-12-24): siege tuning. idle: troops of an assault force this near the objective with no order attack it. */
export const SIEGE = { idle: 16 };
// aisiege: the approach body from the members' sorted distances to the objective: the nearest APPROACH.body of them, and
// only those within APPROACH.depth of the leading fifth (exported for the tests)
export function leadingBody(ds) {
  const lead = ds[Math.floor((ds.length - 1) * .2)];
  let cut = Math.max(1, Math.ceil(ds.length * APPROACH.body));
  while (cut > 1 && ds[cut - 1] > lead + APPROACH.depth) cut--;
  return ds.slice(0, cut);
}

function positionArtillery(game, f, guns, target, home) {
  if (!guns.length || game.time < (f.artilleryAt || 0)) return;
  f.artilleryAt = game.time + 10;
  const idle = guns.filter((u) => !u.goal && !u.attack && distance(u, target) > ACTION_UNITS[u.type].range * .95);
  if (!idle.length) return;
  const from = f.rally || home, length = Math.max(.1, distance(from, target)), reach = Math.min(...idle.map((u) => ACTION_UNITS[u.type].range)) * .8;
  moveGroup(game, idle, lerp(game, target, from, Math.min(.9, reach / length)), { mode: 'assault' });
}

/** The siege at a headquarters for one force; true when the force is fighting there (no approach order needed). */
function engage(game, civ, p, f, units, target, enemy) {
  const visible = game.buildings.get(target.hq);
  if (!visible || !game.sees(civ, visible)) {
    // aisiege: a headquarters out of sight (behind its walls, in the fog) is still shelled where it was last seen: the guns
    // of the force within SIEGE.idle bombard its site, so the barrage does not wait for a spotter
    if (visible && game.time - (f.blindAt ?? -30) > 8) {
      f.blindAt = game.time;
      for (const u of units) if (ACTION_UNITS[u.type].ability === 'bombard' && (u.abilityReady || 0) <= game.time && !u.bombardAt && distance(u, target) < SIEGE.idle)
        game.command(civ.id, { c: 'ability', ability: 'bombard', units: [u.id], point: { x: target.x, z: target.z } });
    }
    return false;
  }
  const local = units.filter((u) => distance(u, target) < 10);
  if (!local.length) return false;
  const progress = () => { f.progressAt = game.time; p.progressAt = game.time; };
  const pressure = [...game.buildings.values()].filter((b) => game.hostile(civ.id, b.owner) && distance(b, target) < 5 && game.sees(civ, b))
    .reduce((sum, b) => sum + b.hp, 0);
  if (f.pressure != null && pressure < f.pressure - 2) progress();
  f.pressure = pressure;
  // wallpace: the objective's walls stand unbroken (the piece to breach, else null). Its defenders and emplacements inside
  // them are not fought first: direct fire cannot reach them, and every order at one sent the troops to the gate, where
  // the refusal set them on the gate, and the next order (7-8 s later) took them off it again; the gate never fell
  const closed = game.wallsVer && local.length >= 3 ? breachTarget(game, civ, target, local[0]) : null;
  const shut = (e) => !!closed && walledAt(game, e)?.site === target.id;
  // Fight the defenders first: troops locked onto the headquarters would ignore the units and emplacements shooting them.
  const threats = enemyGrid(enemy).near(target, 7).filter((e) => !isAir(e) && local.some((u) => distance(u, e) < 4.5) && !shut(e));
  const emplacements = [...game.buildings.values()].filter((b) => game.hostile(civ.id, b.owner) && b.done !== false && b.hp > 0 &&
    ACTION_BUILDINGS[b.type]?.field && ACTION_BUILDINGS[b.type].attack && distance(b, target) < 6 && game.sees(civ, b) && !shut(b));
  if (threats.length && local.length >= 3) {
    if (game.time - (f.threatAt ?? -30) > 7) {
      const gap = new Map(threats.map((e) => [e, closest(local, e)]));
      const front = threats.sort((a, b) => gap.get(a) - gap.get(b) || a.id - b.id)[0];
      const assault = local.filter((u) => !artillery(u) && needsOrder(game, u, front, 2.5));
      if (assault.length) moveGroup(game, assault, front, { mode: 'assault' });
      for (const u of local) if (artillery(u) && ACTION_UNITS[u.type].ability === 'bombard' && (u.abilityReady || 0) <= game.time)
        game.command(civ.id, { c: 'ability', ability: 'bombard', units: [u.id], point: { x: front.x, z: front.z } });
      f.threatAt = game.time; progress();
    }
  } else if (emplacements.length && local.length >= 3 && game.time - (f.attackAt ?? -30) > 8) {
    const gap = new Map(emplacements.map((b) => [b, closest(local, b)]));
    const nearest = emplacements.sort((a, b) => gap.get(a) - gap.get(b) || a.id - b.id)[0];
    const fresh = local.filter((u) => u.attack !== nearest.id);
    if (fresh.length) game.command(civ.id, { c: 'attack', target: nearest.id, units: fresh.map((u) => u.id) });
    f.attackAt = game.time;
    if (nearest.hp < (f.lastEmplacementHp ?? Infinity)) progress();
    f.lastEmplacementHp = nearest.hp;
  } else if (local.length >= 3 && game.time - (f.attackAt ?? -30) > 8 && closed) {
    // fb/citywalls: the walls stand unbroken. Direct-fire troops breach the nearest gate (or wall piece); artillery and
    // other arc weapons, which fire over walls, shell the headquarters meanwhile. Once a gap is open the branch below storms in.
    const breach = closed, direct = local.filter((u) => !artillery(u) && u.attack !== breach.id && ACTION_UNITS[u.type].weapon);
    if (direct.length) game.command(civ.id, { c: 'attack', target: breach.id, units: direct.map((u) => u.id) });
    const guns = local.filter((u) => artillery(u) && u.attack !== visible.id);
    if (guns.length) game.command(civ.id, { c: 'attack', target: visible.id, units: guns.map((u) => u.id) });
    for (const u of local) if (ACTION_UNITS[u.type].ability === 'bombard' && (u.abilityReady || 0) <= game.time) game.command(civ.id, { c: 'ability', ability: 'bombard', units: [u.id], point: target });
    f.attackAt = game.time;
    if (breach.hp < (f.lastBreachHp ?? Infinity)) progress();
    f.lastBreachHp = breach.hp;
  } else if (local.length >= 3 && game.time - (f.attackAt ?? -30) > 8) {
    const fresh = local.filter((u) => u.attack !== visible.id);
    if (fresh.length) game.command(civ.id, { c: 'attack', target: visible.id, units: fresh.map((u) => u.id) });
    for (const u of local) if (ACTION_UNITS[u.type].ability === 'bombard') game.command(civ.id, { c: 'ability', ability: 'bombard', units: [u.id], point: target });
    f.attackAt = game.time;
    if (visible.hp < (f.lastHp ?? Infinity)) progress();
    f.lastHp = visible.hp;
  }
  // wallpace: troops at the objective with nothing to do (no order, no target: the guns while the line fights the
  // defenders, troops whose defender stands behind a wall) shell or storm the headquarters. Traced at a walled base:
  // 15-26 of the assault force stood idle within 9 of the headquarters for five minutes while it held
  if (game.time - (f.idleAt ?? -30) > 8) {
    // aisiege: the whole force within SIEGE.idle of the objective, not only the troops within 10 (a force held clear of a
    // strategic strike, or stopped at the wall, stood 11-13 off a walled headquarters with no order for minutes)
    const idle = units.filter((u) => !isAir(u) && distance(u, target) < SIEGE.idle && !u.goal && !u.attack && !u.target && ACTION_UNITS[u.type].weapon && !ACTION_UNITS[u.type].defensiveOnly);
    if (idle.length) game.command(civ.id, { c: 'attack', target: visible.id, units: idle.map((u) => u.id) });
    f.idleAt = game.time;
  }
  if (local.length < Math.min(5, units.length)) return false;
  const late = units.filter((u) => !u.goal && !u.attack && distance(u, target) >= 10);
  // round 3 (no trickle attacks): reinforcements go in as a group of three or more (four on Relaxed), or after
  // waiting 30 s; single units walking into the siege one by one were fed to the defence
  if (!late.length) f.lateSince = null; else f.lateSince ??= game.time;
  const batch = late.length >= 3 || game.time - (f.lateSince ?? game.time) > 30;
  if (late.length && batch && game.time > (f.reinforceAt || 0)) {
    f.lateSince = null;
    // reinforcements come in along this force's own axis (via its rally), not down the shortest route from home.
    // 2026-11-20: the march goes out now (not on the force's march timer: the muster's last march order a few seconds
    // earlier held it back while reinforceAt still moved on 14 s, so fresh units stood idle at home for up to 25 s), and
    // the 14 s wait starts only once an order actually went out (not when it was deferred to the next plan)
    const ahead = march(game, f, late, target, true);
    let sent = ahead.ordered;
    if (ahead.length && !moveGroup(game, ahead, lerp(game, target, f.rally, Math.min(.5, 3.5 / Math.max(.1, distance(f.rally, target)))), { mode: 'assault' }).deferred) sent = true;
    if (sent) f.reinforceAt = game.time + 14;
  }
  return true;
}

export function runRaid(game, civ, p, op, f, units, home, target, enemy) {
  if (!units.length) return;
  const centre = { x: units[0].x, z: units[0].z };
  let raid = f.raid && game.siteById.get(f.raid.site);
  if (raid && (f.raid.kind === 'capture' ? raid.owner === civ.id || allyClaim(game, civ, raid.id) : !raid.hq || raid.owner < 0) || raid && game.time > f.raid.until) { f.raid = null; raid = null; }
  if (!raid && game.time >= (f.raidAt || 0)) {
    f.raidAt = game.time + 15;
    p.raidAvoid ??= {};
    const defences = knownDefences(game, civ, p);
    const options = [];
    for (const s of game.sites) {
      if (!civ.siteIntel.has(s.id) || s.id === target.id || (p.raidAvoid[s.id] || 0) > game.time || distance(s, target) < 7 || allyClaim(game, civ, s.id)) continue;
      if (!units.some((u) => canReach(game, u, s))) continue;
      const hostile = s.owner >= 0 && game.hostile(civ.id, s.owner);
      const danger = sumStrength(enemyGrid(enemy).near(s, 6)) + defences.filter((d) => distance(d, s) < 5).length * 25;
      if (danger > sumStrength(units) * 1.1) continue;
      if (!s.slots && !s.hq && (hostile || s.owner < 0 && distance(s, home) > 9)) options.push({ s, kind: 'capture', score: distance(centre, s) + danger * .2 - (hostile ? 6 : 0) });
      else if (s.hq && hostile) options.push({ s, kind: 'strike', score: distance(centre, s) + danger * .2 + 4 });
    }
    options.sort((a, b) => a.score - b.score || a.s.id - b.s.id);
    if (options[0]) {
      raid = options[0].s;
      f.raid = { site: raid.id, kind: options[0].kind, until: game.time + 180 };
      note(game, p, `Raiders sent to ${raid.name}.`);
    }
  }
  if (!raid) {
    // nothing to raid: shadow the main force's rally as its extra flank
    const main = op.forces.find((x) => x.role === 'main');
    if (main && game.time - (f.marchAt ?? -99) > 15) { const idle = units.filter((u) => !u.goal && distance(u, main.rally) > 4); if (idle.length) moveGroup(game, idle, main.rally, { mode: 'assault' }); f.marchAt = game.time; }
    return;
  }
  const opposed = nearAny(enemy, units, 5);
  if (opposed.length && battleForce(game, opposed, units) > battleForce(game, units, opposed) * 1.3) {
    p.raidAvoid[raid.id] = game.time + 180;
    f.raid = null;
    moveGroup(game, units, lerp(game, home, target, .2), { mode: 'move', urgent: true });
    note(game, p, `Raiders pulled back from ${raid.name}.`);
    return;
  }
  if (f.raid.kind === 'capture') { secureSite(game, civ, f, units, raid, enemy); return; }
  // strike: the economy (Materials Processors, Energy Generators) of a lightly held base
  const economy = [...game.buildings.values()].filter((b) => b.site === raid.id && game.hostile(civ.id, b.owner) && (b.type === 'depot' || b.type === 'power_plant') &&
    b.hp > 0 && game.sees(civ, b)).sort((a, b) => distance(a, centre) - distance(b, centre) || a.id - b.id)[0];
  if (economy) {
    if (game.time - (f.attackAt ?? -30) > 12) { game.command(civ.id, { c: 'attack', target: economy.id, units: units.map((u) => u.id) }); f.attackAt = game.time; }
  } else advance(game, f, units, lerp(game, raid, centre, Math.min(.6, 3 / Math.max(.1, distance(raid, centre)))), 'assault');
}

/** A force holds clear of a strategic blast being readied on its objective: members inside it fall back along the
 * force's own axis to a hold point outside it; the rest keep to the march when the rally itself lies outside. */
function keepClear(game, f, units, target) {
  const danger = MISSILE_PROJECT.radius + 2.5;
  const close = units.filter((u) => distance(u, target) < danger);
  if (close.length && game.time - (f.clearAt ?? -99) > 6) {
    const hold = game.nav.nearest(toward(target, bearing(game, target, f.rally), danger + .6), INFANTRY, 2.2) || f.rally;
    moveGroup(game, close, hold, { mode: 'move', urgent: true }); f.clearAt = game.time;
  }
  if (distance(f.rally, target) >= danger) march(game, f, units.filter((u) => !close.includes(u)), target);
}

/**
 * The attack on `target` (an enemy headquarters site, or the ruin left after it fell) by task forces. Keeps
 * p.troops = the assault forces' units (the withdrawal check and the scout read it) and p.progressAt / p.failures
 * for planActionAI's bounded-operation rule.
 */
export function runOperation(game, civ, p, owned, enemy, home, target) {
  if (!p.op || p.op.target !== target.id) {
    // an operation interrupted by a defence or a short recovery resumes with its forces and corridors
    p.op = p.lastOp?.target === target.id && game.time - p.lastOp.endedAt < 120 ? p.lastOp : { target: target.id, started: game.time, forces: [], launched: false };
    p.lastOp = null;
    if (p.op.musterLimit) p.op.musterLimit = Math.max(p.op.musterLimit, game.time + 45);
  }
  const op = p.op;
  const pool = poolOf(game, civ, p, owned);
  assignForces(game, civ, p, op, pool, home, target);
  if (op.unreachable && !op.noted) {
    op.noted = true;
    note(game, p, 'No ground route to the objective.');
  }
  const byId = new Map(pool.map((u) => [u.id, u]));
  // 2026-12-19 (actionAIWaves.followUps): reinforcements of a late operation still gathering for the next wave are held
  let held = null;
  const unitsOf = (f) => { const list = f.ids.map((id) => byId.get(id)).filter(Boolean); return held?.size ? list.filter((u) => !held.has(u.id)) : list; };
  const assault = op.forces.filter((f) => f.role === 'main' || f.role === 'flank');
  // a Final Assault (clear superiority, finishing a rival) throws everything in: the home reserve and the raiders join the
  // main thrust, and new units are no longer held back for them
  if (p.state === 'Final Assault' && assault[0]) {
    for (const f of op.forces) if ((f.role === 'reserve' || f.role === 'raid') && f.ids.length) {
      assault[0].ids.push(...f.ids); f.ids = []; f.closed = true;
    }
    // an operation that escalated keeps one flank at most: the third axis folds into the main thrust
    while (assault.length > 2) {
      const f = assault.pop();
      assault[0].ids.push(...f.ids); f.ids = []; f.role = 'merged';
      note(game, p, 'Final assault: forces concentrated on the main thrust.');
    }
  }
  p.troops = assault.flatMap((f) => f.ids);
  // RIVERS (NAV_BRIDGES, 2026-11-18): no bridges exist at match start, so vehicles may be cut off from the axis by a
  // river or marsh (infantry wade). Infantry (and whatever can reach) attack; cut-off vehicles stay on home duty while
  // the engineers build a road with bridges (bridgeToward), and rejoin the main thrust once it is open.
  const rally = assault[0]?.rally || target;
  const cut = pool.filter((u) => !isAir(u) && ACTION_UNITS[u.type].move !== 'infantry' && !canReach(game, u, rally));
  if (cut.length) {
    const road = bridgeToward(game, civ, p, home, rally, 'op:' + target.id, cut);
    if (!op.riverNoted) { op.riverNoted = true; note(game, p, `${cut.length} vehicles cannot cross the river; infantry lead the attack.`); }
    op.cutOff = road?.ok ? 'road' : 'waiting';
  } else if (op.cutOff) {
    // the crossing is open: vehicles parked on home duty beyond the reserve's quota join the main thrust
    op.cutOff = null;
    const reserve = op.forces.find((x) => x.role === 'reserve'), main = assault[0];
    if (reserve && main) {
      const keep = Math.round(pool.filter((u) => !isAir(u)).length * profileOf(civ).reserve);
      const movers = reserve.ids.filter((id) => { const u = byId.get(id); return u && ACTION_UNITS[u.type].move !== 'infantry'; }).slice(0, Math.max(0, reserve.ids.length - keep));
      reserve.ids = reserve.ids.filter((id) => !movers.includes(id)); main.ids.push(...movers);
      if (movers.length) note(game, p, 'Bridge open: the armour joins the attack.');
    }
  }
  const strike = p.nuke?.aim && p.nuke.aim.site === target.id && game.time < p.nuke.aim.until ? p.nuke.aim : null;
  // ---- the objective has fallen (headquarters destroyed): take the ruin with everyone at hand
  if (!target.hq) {
    const all = assault.flatMap(unitsOf);
    const result = secureSite(game, civ, p, all, target, enemy);
    if (result.holders && !result.contested) p.progressAt = game.time;
    else if ((p.capture?.progressAt ?? 0) > p.progressAt) p.progressAt = p.capture.progressAt;
    p.failures = p.capture?.failures || 0;
    return;
  }
  // ---- R10: a late operation crosses the map as one body and fights its way through (approachMarch)
  // ---- 2026-12-19: waves. The operation's first wave is logged; late, its reinforcements go forward in packets
  if (!op.logged) { op.logged = true; logWave(game, p, assault.reduce((n, f) => n + f.ids.length, 0), p.state === 'Final Assault' ? 'final' : 'main'); }
  if (!strike && lateOperation(game, p)) held = followUps(game, civ, p, op, assault, unitsOf, target, routeStaging(game, op, home, target, .38), moveGroup);
  // fb/endgame (endgame.js, p.finish): a decided match goes straight for the rally, without the bounds
  if (!strike && lateOperation(game, p) && !p.finish && approachMarch(game, civ, p, assault, unitsOf, enemy, home, target)) return;
  // ---- muster: every assault force gathers at its own rally point
  if (!op.launched) {
    let ready = true, maxEta = 0;
    for (const f of assault) {
      const units = unitsOf(f), ground = units.filter((u) => !isAir(u));
      if (!ground.length) continue;
      // verify (R26): a strike is being readied: keep clear of the blast (radius 9 now reaches past the rallies), or the
      // mustering troops stand in it, the strike waits for them to clear and the launch never comes
      if (strike) { keepClear(game, f, units, target); continue; }
      march(game, f, units, target);
      // readiness counts the force as formed at the start; reinforcements that joined later catch up on their own
      const core = ground.filter((u) => (f.joined?.[u.id] ?? 0) <= op.started + 3), counted = core.length ? core : ground;
      const there = counted.filter((u) => distance(u, f.rally) < 4.2).length;
      f.ready = there >= Math.ceil(counted.length * .65);
      if (!f.ready) ready = false;
      const nearest = Math.min(...ground.map((u) => distance(u, f.rally)));
      if ((f.best ?? 1e6) > nearest + .65) { f.best = nearest; f.progressAt = game.time; p.progressAt = game.time; }
      maxEta = Math.max(maxEta, distance(home, f.rally) / pace(ground));
    }
    // a Final Assault (clear superiority) waits at most a minute for stragglers: pressure matters more than form
    op.musterLimit ??= game.time + Math.min(p.state === 'Final Assault' ? (p.crush ? CRUSH.muster : 60) : 220, 30 + maxEta * 1.15);
    if (ready) p.progressAt = game.time;
    if (strike || !ready && game.time < op.musterLimit) return;
    // R20: a telegraphed push. Before the forces step off, the guns shell the objective for the style's preparation time
    // and its owner is told an attack is coming (a human reads the barrage and gets ready, as against a human enemy)
    // R10 verify (2026-12-19): late in a match (ADAPT.free) a Final Assault goes in without the preparation (up to 80 s)
    if (p.state === 'Final Assault' && lateClock(game) > ADAPT.free) op.prepDone = true;
    if (!op.prepDone && prepare(game, civ, p, op, pool, target, home)) return;
    // step off: the force with the longest way in leaves first, so all axes reach the objective together
    const etas = assault.map((f) => { const g = unitsOf(f).filter((u) => !isAir(u)); return g.length ? distance(f.rally, target) / pace(g) : 0; });
    const longest = Math.max(0, ...etas);
    const impact = op.impact && op.impact > game.time ? op.impact : 0;
    assault.forEach((f, i) => { f.goAt = impact ? Math.max(game.time, impact - etas[i] * .6) : game.time + (longest - etas[i]); f.best = 1e6; f.issued = 0; f.progressAt = game.time; });
    op.launched = true;
    p.axisLog = [...(p.axisLog || []), ...assault.map((f) => ({ target: target.id, angle: f.angle, point: f.rally, time: game.time }))].slice(-12);
    if (assault.length > 1) note(game, p, `${assault.length}-axis assault on ${game.siteById.get(target.id)?.name || 'the objective'}.`);
  }
  // ---- assault
  let failures = 0, latest = 0;
  for (const f of assault) {
    const units = unitsOf(f);
    if (!units.length) continue;
    if (strike) {
      // a strategic strike is coming: hold at the rally and keep clear of the blast
      // 2026-11-19 (NUKES.md): the blast now reaches 7.5, past the rally points (5.5-8.5 out), so the force falls
      // back along its own axis to a hold point outside the blast and waits there instead of at the rally
      keepClear(game, f, units, target);
      p.progressAt = game.time;
      continue;
    }
    if (game.time < (f.goAt || 0)) { march(game, f, units, target); p.progressAt = Math.max(p.progressAt, game.time - 1); continue; }
    // a force beaten back regroups at its rally (the others carry on); after two setbacks it folds into the main force
    const opposed = nearAny(enemy, units, 5.5);
    // 2026-12-19 (behaviour probe: Final Assault order reversals): beaten at two checks in a row (8-20 s apart), not on one
    // reading: a single bad exchange sent the force back to its rally and 25 s later forward again (assault -> move ->
    // assault). The regroup then lasts 40 s.
    const beaten = units.length >= 3 && opposed.length >= 3 && battleForce(game, opposed, units) > battleForce(game, units, opposed) * 1.85 && game.time > (f.regroupUntil || 0);
    if (beaten && !(game.time - (f.beatenAt ?? -1e9) <= 20)) f.beatenAt = game.time;
    else if (!beaten) f.beatenAt = null;
    if (beaten && game.time - f.beatenAt >= 5) {
      f.regroupUntil = game.time + 40; f.setbacks = (f.setbacks || 0) + 1; f.beatenAt = null;
      moveGroup(game, units.filter((u) => !isAir(u)), f.rally, { mode: 'move', urgent: true });
      if (f.role === 'flank' && f.setbacks >= 2) {
        const main = assault.find((x) => x.role === 'main');
        if (main && main !== f) { main.ids.push(...f.ids); f.ids = []; note(game, p, 'Flank force merged into the main thrust.'); }
      }
      continue;
    }
    if (game.time < (f.regroupUntil || 0)) continue;
    if (engage(game, civ, p, f, units, target, enemy)) { latest = Math.max(latest, f.progressAt); continue; }
    const ahead = march(game, f, units, target);
    // the long march in (stage, rally) is progress too: the nearest member or the force's mean distance closing in
    const ground = units.filter((u) => !isAir(u));
    if (ground.length) {
      const nearest = Math.min(...ground.map((u) => distance(u, target))), mean = ground.reduce((n, u) => n + distance(u, target), 0) / ground.length;
      if ((f.closest ?? 1e6) > nearest + .65 || (f.meanBest ?? 1e6) > mean + .65) { f.progressAt = game.time; }
      f.closest = Math.min(f.closest ?? 1e6, nearest); f.meanBest = Math.min(f.meanBest ?? 1e6, mean);
    }
    const guns = ahead.filter(artillery), line = ahead.filter((u) => !artillery(u));
    if (line.length >= 3) positionArtillery(game, f, guns, target, home);
    advance(game, f, line.length >= 3 ? line : ahead, target, 'assault');
    failures = Math.max(failures, f.failures || 0);
    latest = Math.max(latest, f.progressAt || 0);
  }
  if (latest > p.progressAt) p.progressAt = latest;
  p.failures = failures;
  for (const f of op.forces) {
    if (f.role === 'raid') runRaid(game, civ, p, op, f, unitsOf(f), home, target, enemy);
    else if (f.role === 'reserve' && game.time - (f.postAt ?? -99) > 20) {
      const idle = unitsOf(f).filter((u) => !u.goal && !u.attack && distance(u, f.post) > 3.5);
      if (idle.length) moveGroup(game, idle, f.post, { mode: 'assault' });
      f.postAt = game.time;
    }
  }
}

// ---------------------------------------------------------------- the approach march (R10, 2026-12-19)
/**
 * The user's rule for late operations: an army that wins a field battle on its way carries on to its objective; it does
 * not restart the attack. Traced in the 4v4 sims: a Final Assault on a base 150-240 away "launched" after its minute of
 * muster with the force strung out from home to the enemy, the head reached the enemy alone and died, reinforcements
 * trickled in behind it, the median member stayed 110-180 away for minutes and the bounded-operation timeout ended it
 * (then a new target, a new march). Now, while the body of a late operation (a Final Assault, or any attack after
 * ADAPT.free) is more than APPROACH.near from its objective, each assault force advances in bounds: a waypoint
 * APPROACH.bound ahead of the body's median member on the line to the objective; members ahead wait there, stragglers
 * catch up, and the waypoint only moves forward (back only after a lost fight). A fight on the way is not a stall: while
 * the body holds its own the operation's clock waits (up to APPROACH.fight s of continuous fighting); when the local
 * enemy is beaten the bounds resume. A body clearly beaten (APPROACH.beaten x its strength) falls back one bound and
 * regroups; the planner's whole-army withdrawal (actionAI, 2.4x for a Final Assault) still applies. Progress is
 * distance the body closes (here) and damage to the objective (engage, once there). Early raids, probes and pushes keep
 * the muster-at-the-rally march.
 */
export const APPROACH = { near: 24, bound: 14, body: .7, fight: 150, beaten: 1.85, regroup: 35, stale: 45, stall: 60, depth: 18 }   // aimarch: stall (s);   2026-12-19: regroup 20 -> 35 (order reversals);
const lateOperation = (game, p) => p.state === 'Final Assault' || lateClock(game) > ADAPT.free;

function approachMarch(game, civ, p, assault, unitsOf, enemy, home, target) {
  let far = false;
  const bound = APPROACH.bound * (p.crush ? CRUSH.bound : 1);   // pacing: longer bounds for an overwhelming Final Assault
  for (const f of assault) {
    const ground = unitsOf(f).filter((u) => !isAir(u));
    if (!ground.length) { f.fieldSince = null; continue; }
    if (f.noApproach) continue;   // aimarch: a bound it could not close on: the rally muster instead (below)
    // the body: the nearest APPROACH.body of the members (fresh reinforcements far behind do not anchor it at home)
    const ds = ground.map((u) => distance(u, target)).sort((a, b) => a - b);
    // aisiege (2026-12-24): and only the members within APPROACH.depth of the leading fifth. A Final Assault takes in every
    // new unit; with 100+ streaming up from home the nearest 70 % reached back to the factories, the bound was placed
    // ahead of that, went stale, restarted from further back, and the front waited 50-75 off the objective for minutes
    const body = leadingBody(ds);
    const median = body[Math.floor(body.length / 2)];
    if (median <= APPROACH.near && f.wpDist == null) continue;   // already close: the normal muster and assault
    if (median <= APPROACH.near) { f.wpDist = null; f.wp = null; continue; }
    far = true;
    const near = ground.filter((u) => distance(u, target) <= body[body.length - 1] + .01);
    // a field battle on the way
    const opposed = nearAny(enemy, near, 5.5).filter((e) => !isAir(e));
    const fighting = near.filter((u) => u.target && game.time - (u.lastCombat ?? -99) < 3).length;
    const inFight = opposed.length >= 2 && fighting >= Math.min(3, near.length);
    const beaten = inFight && near.length >= 3 && game.time > (f.regroupUntil || 0) && battleForce(game, opposed, near) > battleForce(game, near, opposed) * APPROACH.beaten;
    // 2026-12-19: as for the assault forces, beaten at two checks in a row before a bound back (order reversals)
    if (beaten && !(game.time - (f.beatenAt ?? -1e9) <= 20)) f.beatenAt = game.time;
    else if (!beaten) f.beatenAt = null;
    if (beaten && game.time - f.beatenAt >= 5) {
      f.beatenAt = null;
      // beaten: one bound back (along the ground route home: shorestuck, 2026-12-21), regroup there
      f.regroupUntil = game.time + APPROACH.regroup;
      const back = routeAlong(game, bodyAnchor(near, target, median), home, routeClasses(near));
      if (back) { const wp = pointAlong(game, back, APPROACH.bound); f.wp = { x: wp.x, z: wp.z }; f.wpDist = distance(f.wp, target); }
      else { f.wpDist = Math.min(distance(home, target), median + APPROACH.bound); f.wp = wayPoint(game, near, target, f.wpDist); }
      f.wpLeft = null;
      if (f.wp) moveGroup(game, near, f.wp, { mode: 'move', urgent: true });
      f.fieldSince = null;
      continue;
    }
    if (inFight) {
      f.fieldSince ??= game.time;
      if (game.time - f.fieldSince < APPROACH.fight) { p.progressAt = game.time; f.progressAt = game.time; }
    } else f.fieldSince = null;
    // progress: the distance the body closes
    if ((f.bodyBest ?? 1e6) > median + .65) { f.bodyBest = median; f.progressAt = game.time; p.progressAt = Math.max(p.progressAt, game.time); }
    if (game.time < (f.regroupUntil || 0)) continue;
    if (game.time - (f.boundAt ?? -99) < 6) continue;
    // the next bound (forward only; not while the body is fighting). shorestuck (2026-12-21): a bound APPROACH.bound
    // along the ground route from the body to the objective (routeAlong), not on the straight line: on an archipelago
    // that line ran over the sea, the bound found no land, no order went out and the army stood by its shore for good.
    // Progress is also the route still to go (the way round an island first leads away from the objective).
    if (!f.wp || !inFight) {
      const R = routeAlong(game, bodyAnchor(near, target, median), target, routeClasses(near));
      if (R) {
        if ((f.routeBest ?? 1e6) > R.total + .65) { f.routeBest = R.total; f.routeAt = game.time; f.progressAt = game.time; p.progressAt = Math.max(p.progressAt, game.time); }
        const wp = pointAlong(game, R, Math.min(bound, Math.max(0, R.total - (APPROACH.near - 4))));
        // forward only, unless the body has not gained ground on the route for APPROACH.stale s (the way changed: a bridge
        // fell, a crossing jammed): then the bound restarts from where the body stands
        const stale = game.time - (f.routeAt ?? game.time) > APPROACH.stale;
        if (!f.wp || f.wpLeft == null || wp.left < f.wpLeft - 3 || stale) {
          f.wp = { x: wp.x, z: wp.z }; f.wpLeft = wp.left; f.wpDist = distance(f.wp, target);
          if (stale) { f.routeBest = R.total; f.routeAt = game.time; }
        }
      } else {
        // no ground route for any of the force's classes (a river without a bridge, the sea): the old line, then the
        // rally march (its own routing and the bridging engineers handle the crossing)
        const want = Math.max(APPROACH.near - 4, median - bound);
        if (f.wpDist == null || want < f.wpDist - 3) { f.wpDist = f.wpDist == null ? want : Math.min(f.wpDist, want); f.wp = wayPoint(game, near, target, f.wpDist) || f.wp; }
      }
    }
    f.boundAt = game.time;
    if (!f.wp) { f.wpDist = null; march(game, f, ground, target, true); continue; }
    // aimarch (2026-12-23): a bound the body does not close on (APPROACH.stall s without the body's median gaining on the
    // waypoint, out of a fight) is given up: the force musters at its rally and goes in from there. Traced on mirefen_gap:
    // 100+ troops of a Final Assault stood 11-25 off an unreachable bound for six minutes, 26 off the objective.
    const wpKey = Math.round(f.wp.x * 4) + ':' + Math.round(f.wp.z * 4);
    const toWp = ground.map((u) => distance(u, f.wp)).sort((a, b) => a - b), mid = toWp[Math.floor(toWp.length * APPROACH.body / 2)];
    if (f.wpKey !== wpKey) { f.wpKey = wpKey; f.wpBest = mid; f.wpGainAt = game.time; }
    else if (f.wpBest > mid + .65 || inFight) { f.wpBest = Math.min(f.wpBest, mid); f.wpGainAt = game.time; }
    if (game.time - f.wpGainAt > APPROACH.stall) {
      f.noApproach = true; f.wp = null; f.wpDist = null;
      note(game, p, 'The march is held up: the force gathers at its rally instead.');
      march(game, f, ground, target, true);
      continue;
    }
    // everyone not fighting heads for the waypoint (members ahead wait there, stragglers catch up), fighting their way
    const idle = ground.filter((u) => needsOrder(game, u, f.wp, 3));
    if (idle.length) {
      const r = moveGroup(game, idle, f.wp, { mode: 'assault' });
      if (r?.error && r.code !== 'bridge') { f.wp = null; f.wpDist = null; march(game, f, ground, target, true); }
    }
  }
  if (far) p.failures = 0;
  return far;
}

/** The body member standing nearest the body's median distance from the objective (first in list order on a tie). */
function bodyAnchor(near, target, median) {
  let best = near[0], gap = Infinity;
  for (const u of near) { const g = Math.abs(distance(u, target) - median); if (g < gap) { gap = g; best = u; } }
  return best;
}

/** A reachable point `dist` from the objective on the line from it to the centre of `units`. */
function wayPoint(game, units, target, dist) {
  const cx = units.reduce((n, u) => n + game.dx(target.x, u.x), 0) / units.length, cz = units.reduce((n, u) => n + u.z - target.z, 0) / units.length;
  const len = Math.hypot(cx, cz) || 1, k = Math.min(1, dist / len);
  const point = { x: wrapX(target.x + cx * k), z: target.z + cz * k };
  return groundSpot(game, point, [TRACKED, INFANTRY], 3);   // aimarch: ground a tank can stand on first
}

/**
 * R20: the artillery preparation that opens a push. The operation's guns (mortars, SP guns, missile trucks: the bombard
 * ability) drive into range of the objective and shell it (its headquarters, then the known defences round it) for the
 * style's preparation time, counted from the first gun in range; the objective's owner is warned once. True while it
 * runs (the forces hold at their rallies). Without guns there is no preparation; it never lasts beyond PREP_MAX s.
 */
const PREP_MAX = 80;
function prepare(game, civ, p, op, pool, target, home) {
  const guns = pool.filter((u) => ACTION_UNITS[u.type].ability === 'bombard' && !isAir(u));
  if (!guns.length) { op.prepDone = true; return false; }
  const name = game.siteById.get(target.id)?.name || 'the objective';
  if (op.prepAt == null) {
    op.prepAt = game.time;
    if (target.owner >= 0 && game.civs[target.owner]) {} /* quiet alerts (2026-12-29, user: "remove the alerts and information on what the AI is doing and what's being attacked"): no message */
    note(game, p, `Artillery preparation on ${name}.`);
  }
  const reach = (u) => { const d = ACTION_UNITS[u.type], r = distance(u, target); return r <= d.range * 1.3 && r >= (d.minRange || 0); };
  const ready = guns.filter(reach);
  if (ready.length && op.prepUntil == null) op.prepUntil = game.time + styleOf(civ).prep;
  positionArtillery(game, op.prepHolder ??= { rally: op.forces.find((f) => f.role === 'main')?.rally || null }, guns.filter((u) => !ready.includes(u)), target, home);
  const aims = [{ x: target.x, z: target.z }, ...knownDefences(game, civ, p).filter((d) => distance(d, target) < 6).slice(0, 4)];
  for (const u of ready) if ((u.abilityReady || 0) <= game.time && !u.bombardAt) {
    const at = aims[(u.id + (op.salvo = (op.salvo || 0) + 1)) % aims.length];
    game.command(civ.id, { c: 'ability', ability: 'bombard', units: [u.id], point: { x: at.x, z: at.z } });
  }
  p.progressAt = game.time;
  if (game.time - op.prepAt > PREP_MAX || op.prepUntil != null && game.time >= op.prepUntil) { op.prepDone = true; note(game, p, `Barrage lifting: the assault on ${name} goes in.`); return false; }
  return true;
}

/** Ground pace of a group (its slowest member), in world units per second. */
function pace(ground) {
  return Math.max(.2, Math.min(...ground.map((u) => ACTION_UNITS[u.type].speed)) * GROUND_PACE);
}

// ---------------------------------------------------------------- strategic missiles
/**
 * Stalemate detection and the strategic missile programme. Uses only the player commands: construct (Advanced
 * Systems Lab, Strategic Missile Facility), demolish (a redundant facility when no ring site is free),
 * missileBuild and missileLaunch. Sets p.nuke.saving (buildArmy keeps the missile's price in reserve) and
 * p.nuke.aim (runOperation holds the assault clear of the blast, then times it to the impact).
 */
export function strategicProgram(game, civ, p, owned, enemy, bases) {
  const prof = profileOf(civ);
  const n = p.nuke ??= { frontKey: '', frontAt: game.time, launches: 0, next: 0, stalemate: false, saving: false };
  if (game.time >= (n.checkAt || 0)) {
    n.checkAt = game.time + 15;
    // aimatch (2026-12-22, mapPace churn): on a map whose pace says so, a site that keeps changing hands (3+ times in 10
    // minutes: Fortress Pass's Keep, fought over for 50 minutes) is a tug of war, not a moving front, and stays out of the
    // key; before, every flip reset the stalemate clock and the strategic programme never started
    let churned = null;
    // pacing (2026-12-22, pacing.js item 6): on every map unless its pace says churn: false
    if (paceOf(game)?.churn ?? CHURN_EVERYWHERE) {
      const flips = n.flips ??= {};
      for (const s of game.sites) if (s.slots) {
        const f = flips[s.id] ??= { owner: s.owner, at: [] };
        if (f.owner !== s.owner) { f.owner = s.owner; f.at.push(Math.round(game.time)); }
        f.at = f.at.filter((t) => game.time - t < 600);
      }
      churned = new Set(Object.keys(flips).filter((id) => flips[id].at.length >= 3).map(Number));
    }
    const key = game.sites.filter((s) => s.slots && s.owner >= 0 && !churned?.has(s.id)).map((s) => s.id + ':' + s.owner).join(',');
    if (key !== n.frontKey) { n.frontKey = key; n.frontAt = game.time; }
  }
  // blightally (2026-12-22): The Blight is no rival for the strategic programme (in e61a5e the AI ally declared a
  // stalemate against it, banked for a silo and starved its army); only rival players are
  const rivals = game.civs.some((c) => c.alive && !c.horde && c.id !== civ.id && game.hostile(civ.id, c.id));
  const failures = Math.max(0, ...Object.values(p.failedAt || {}));
  const ratio = sumStrength(owned) / Math.max(1, p.enemyPeak || 0);
  const clock = lateClock(game);   // aimatch: the map's late-game clock (mapPace)
  const late = clock >= prof.nukeAfter && rivals;
  const reasons = [];
  if (late && game.time - n.frontAt >= prof.frontStall) reasons.push(`front unchanged for ${Math.round((game.time - n.frontAt) / 60)} min`);
  if (late && failures >= prof.failures) reasons.push(`${failures} failed assaults`);
  if (late && clock >= prof.nukeAfter + 240 && ratio > .7 && ratio < 1.45 && game.time - n.frontAt >= prof.frontStall / 2) reasons.push('forces at parity');
  const was = n.stalemate;
  // hysteresis: a declared stalemate holds for 3 minutes, so the programme does not flicker on and off
  if (reasons.length) n.stalemateAt = game.time;
  n.stalemate = reasons.length > 0 || was && game.time - (n.stalemateAt ?? -1e9) < 180;
  if (n.stalemate && !was) note(game, p, `Stalemate (${reasons.join(', ')}): strategic strike programme.`);
  const silos = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.type === 'missile_silo');
  const silo = silos.find((b) => b.done) || silos[0];
  // n.reserve: the price of the programme's next step, which buildArmy keeps in the bank (above the army floor)
  n.saving = false; n.reserve = null;
  // preparation: a front quiet for half the stalemate time, or one failed assault, already buys Tier III and the lab
  // (the silo and the missile wait for the stalemate itself), so the strike is not 15 minutes behind the stalemate.
  // Preparation buys only from surplus: it banks nothing, so the army is not starved before a stalemate is certain.
  const preparing = late && !n.stalemate && (game.time - n.frontAt >= prof.frontStall / 2 || failures >= 1);
  const funded = !prof.armyGate || owned.length >= Math.min(40, 8 + Math.floor(game.time / 60)) * prof.armyGate;
  if (!funded) {
    // the army is below the gate: no step and no bank until it has recovered (a missile already built still flies)
  } else if ((n.stalemate || preparing) && civ.age < 2) {
    // Tier III first (global Advanced Warfare: the silo is a tier-3 facility), on the main base
    const main = bases[0], hq = headquarters(game, main);
    if (main && hq?.done && main.tier < 3) {
      if (n.stalemate) { n.saving = true; n.reserve = TIERS[2].cost; }
      if (!hq.project && !advanceBase(game, civ, main).error) note(game, p, `Advancing ${main.name} to Tier III for the strategic programme.`);
    }
  } else if (preparing && !silo) {
    buildSilo(game, civ, p, n, bases, true);
  } else if (n.stalemate) {
    if (!silo) { n.reserve = buildSilo(game, civ, p, n, bases); n.saving = !!n.reserve; }
    else if (!silo.done) { n.saving = true; n.reserve = MISSILE_PROJECT.cost; }   // bank the missile while the silo goes up
    else if (!silo.project && !silo.missiles) {
      if (game.time >= n.next - MISSILE_PROJECT.time) {
        if (!game.command(civ.id, { c: 'missileBuild', id: silo.id }).error) note(game, p, 'Strategic missile under construction.');
        else { n.saving = true; n.reserve = MISSILE_PROJECT.cost; }
      }
    }
  } else if (silo?.done && !silo.project && !silo.missiles && civ.res.materials > MISSILE_PROJECT.cost.materials + 720 && civ.res.energy > MISSILE_PROJECT.cost.energy + 270)
    game.command(civ.id, { c: 'missileBuild', id: silo.id });   // the old opportunistic rule: a silo with spare funds
  if (!silo?.done) { n.aim = null; return; }
  const ready = silo.missiles > 0, soon = silo.project?.kind === 'missile' && silo.project.left < 25;
  if (!ready && !soon || game.time < n.next) { if (!soon) n.aim = null; return; }
  const strike = pickStrike(game, civ, p, silo, enemy, n.stalemate);
  if (!strike) { n.aim = null; return; }
  // the operation holds its forces clear while the missile is readied and the blast area empties
  n.aim = strike.site ? { site: strike.site, until: game.time + 60 } : null;
  if (!ready || strike.clear) return;
  const result = game.command(civ.id, { c: 'missileLaunch', id: silo.id, point: { x: strike.x, z: strike.z } });
  if (result.error) return;
  n.launches++;
  n.next = game.time + prof.cooldown;
  n.aim = null;
  const flight = nukeFlight(distance(silo, strike));   // 2026-12-13: the nuke pass's longer flight
  if (p.op && strike.site === p.op.target) {
    // follow-up: the assault steps off so that it arrives just after the impact
    p.op.impact = game.time + flight;
    p.op.launched = false;
    p.op.musterLimit = game.time;
  }
  note(game, p, `Strategic strike on ${strike.label}.`);
}

function buildSilo(game, civ, p, n, bases, labOnly = false) {
  if (game.time < (n.buildAt || 0)) return n.siloReserve;
  n.buildAt = game.time + 10;
  return (n.siloReserve = siloStep(game, civ, p, n, bases, labOnly));
}

// aimatch (2026-12-22): the strategic programme's hold on its host base. While the programme works toward its lab and
// silo, buildArmy keeps `keep` free ring sites at the host (programmeHold). Before, the reservation applied only while
// the programme banked (n.saving), which the preparation phase never does: the AI pulled down a "redundant" Barracks
// to clear a ring site, buildArmy put a new Barracks on the empty site the same second, and 10-30 s later the programme
// pulled that one down again (up to 17 demolitions a match in tools/ai-demolish-probe.mjs, a base that never settled).
const HOLD = { span: 90, clearEvery: 45 };
const DEMOLISH_ORDER = ['barracks', 'heavy_weapons', 'airfield', 'motor_works'];
/** Free ring sites at `site` that the strategic programme holds for its lab and silo (0: none). */
export function programmeHold(game, p, site) {
  const h = p?.nuke?.hold;
  if (!h || h.site !== site.id || game.time >= h.until) return 0;
  return h.keep;
}

function siloStep(game, civ, p, n, bases, labOnly) {
  const silo = ACTION_BUILDINGS.missile_silo.cost, labCost = ACTION_BUILDINGS.advanced_lab.cost;
  // only bases with a known enemy headquarters within missile range can host the programme (when any can)
  const enemies = [...civ.siteIntel.values()].filter((s) => s.hq && game.hostile(civ.id, s.owner));
  const inRange = (s) => enemies.some((e) => distance(e, s) < MISSILE_PROJECT.range - 4);
  const operational = bases.filter((s) => headquarters(game, s)?.done);
  const ready = operational.some(inRange) ? operational.filter(inRange) : operational;
  const lab = (s) => facilitiesAt(game, s).find((b) => b.type === 'advanced_lab');
  // the free ring sites the host still needs: one for the silo, one more while it has no lab
  const hold = (s) => { n.host = s.id; n.hold = { site: s.id, until: game.time + HOLD.span, keep: lab(s) ? 1 : 2 }; };
  for (const s of ready) if (lab(s)?.done && openSlots(game, s).length) {
    hold(s);
    if (labOnly) return null;   // preparation: the lab stands, the silo waits for the stalemate (its site stays held)
    if (!construct(game, civ, s, 'missile_silo').error) { n.hold = null; note(game, p, `Strategic Missile Facility under construction at ${s.name}.`); return null; }
    return silo;
  }
  const building = ready.find((s) => lab(s) && !lab(s).done);
  if (building) { hold(building); return labOnly ? null : silo; }   // a lab is being built: wait for it, saving for the silo
  // the host: the one already chosen while it is still fit (a host that changed with every free site cleared a site at
  // one base, then another), else a tier-2 base with a lab, else the research city or the base with the most free sites
  const fit = ready.filter((s) => s.tier >= 2);
  const host = fit.find((s) => s.id === n.host) || fit.find((s) => lab(s)) || fit.sort((a, b) => Number(b.kind === 'research') - Number(a.kind === 'research') ||
    openSlots(game, b).length - openSlots(game, a).length || a.id - b.id)[0];
  if (!host) return null;
  hold(host);   // buildArmy leaves this base's free ring sites to the programme
  if (labOnly && lab(host)) return null;
  const free = openSlots(game, host).length;
  if (!lab(host) && free >= 2) {
    if (!construct(game, civ, host, 'advanced_lab').error) { note(game, p, `Advanced Systems Lab under construction at ${host.name}.`); return labOnly ? null : silo; }
    return labCost;
  }
  // no ring site free (a lab with no site for the silo, or no room for both): demolish one redundant facility (a type
  // the AI holds two of), as a player would, at most one every HOLD.clearEvery s; the freed site stays held
  if (game.time >= (n.clearAt ?? -1e9)) {
    const all = bases.flatMap((s) => facilitiesAt(game, s)).filter((b) => b.done);
    const count = (type) => all.filter((b) => b.type === type).length;
    // an idle spare first; when every spare is training (the AI keeps both its works busy, so the demolition was refused
    // for good and the lab never got its second site), its queue is cancelled (refunded) first, as a player would
    const busy = (b) => productionQueues(b, game).length > 0;
    const spare = facilitiesAt(game, host).filter((b) => b.done && !b.project && !b.upg && DEMOLISH_ORDER.includes(b.type) && count(b.type) >= 2)
      .sort((a, b) => Number(busy(a)) - Number(busy(b)) || DEMOLISH_ORDER.indexOf(a.type) - DEMOLISH_ORDER.indexOf(b.type) || a.id - b.id)[0];
    if (spare) for (const q of [...productionQueues(spare, game)]) cancelProduction(game, civ, spare.id, q.unit, 'all');
    if (spare && !demolish(game, civ, spare.id).error) {
      n.clearAt = game.time + HOLD.clearEvery;
      n.cleared = (n.cleared || 0) + 1;
      note(game, p, `Cleared a ring site at ${host.name} for the strategic programme.`);
    }
  }
  return lab(host) ? silo : labCost;
}

/**
 * The best strike in range: an enemy headquarters (worth more when defended, when it is the operation's target or
 * has beaten assaults back) or a massed army in view. Never a point with own or allied units/buildings in the blast
 * (+1 safety margin); when the operation's own troops stand there the strike is returned with `clear` set so the
 * operation pulls them back first.
 */
// off-centre aim points tried for a headquarters strike whose centre is unsafe (inside MISSILE_PROJECT.core = 3.2)
const STRIKE_OFFSETS = [1.2, 2.4];
function pickStrike(game, civ, p, silo, enemy, stalemate) {
  const R = MISSILE_PROJECT.radius, safe = R + 1;
  const friendly = [...game.units.values()].filter((u) => !game.hostile(civ.id, u.owner) && !isAir(u));
  const friendlyBuildings = [...game.buildings.values()].filter((b) => !game.hostile(civ.id, b.owner));
  const hostileBuildings = [...game.buildings.values()].filter((b) => game.hostile(civ.id, b.owner) && b.hp > 0);
  const options = [];
  const consider = (point, worth, extra) => {
    if (distance(silo, point) > MISSILE_PROJECT.range - .5) return;
    const t = tileAt(point.x, point.z);
    if (t < 0 || !civ.explored[t]) return;
    if (friendlyBuildings.some((b) => distance(b, point) < safe)) return;
    const near = friendly.filter((u) => distance(u, point) < safe);
    // only the operation's own troops may be standing there, and only at its own objective: they are pulled back first
    const ours = new Set(p.troops), clearable = extra.site && extra.site === p.op?.target;
    if (near.some((u) => u.owner !== civ.id || !ours.has(u.id) || !clearable)) return;
    const units = enemy.filter((e) => !isAir(e) && distance(e, point) < R);
    const structures = hostileBuildings.filter((b) => distance(b, point) < R);
    const score = worth + units.reduce((s, u) => s + value(u.type), 0) + structures.reduce((s, b) => s + (ACTION_BUILDINGS[b.type]?.field ? 260 : 120), 0);
    options.push({ x: point.x, z: point.z, score, clear: near.length > 0, ...extra });
  };
  for (const s of civ.siteIntel.values()) {
    if (!s.hq || !game.hostile(civ.id, s.owner) || !game.civs[s.owner]?.alive) continue;
    const blocked = (p.failedAt?.[s.id] || 0) * 500 + (p.op?.target === s.id && stalemate ? 1200 : 0);
    const before = options.length;
    consider(s, 700 + (s.tier || 1) * 250 + blocked, { site: s.id, label: s.name });
    // 2026-11-20: a headquarters with own or allied structures or troops just inside the safety ring (a captured
    // neighbouring city's emplacement ~8 out) is aimed off-centre, at the first point whose blast clears them, with the
    // headquarters still in the blast core (full damage); before, one such turret kept the programme from ever launching
    if (options.length === before) for (const r of STRIKE_OFFSETS) for (let k = 0; k < 8 && options.length === before; k++) {
      const a = k * Math.PI / 4;
      consider({ x: wrapX(s.x + Math.sin(a) * r), z: s.z + Math.cos(a) * r }, 700 + (s.tier || 1) * 250 + blocked, { site: s.id, label: s.name });
    }
  }
  const ground = enemy.filter((e) => !isAir(e)).sort((a, b) => a.id - b.id).slice(0, 60);
  for (const u of ground) {
    const cluster = ground.filter((v) => distance(v, u) < R * .8);
    if (cluster.length < 6) continue;
    const c = { x: cluster.reduce((n, v) => n + v.x, 0) / cluster.length, z: cluster.reduce((n, v) => n + v.z, 0) / cluster.length };
    consider(c, 0, { site: 0, label: 'a massed army' });
  }
  options.sort((a, b) => b.score - a.score || a.x - b.x || a.z - b.z);
  const best = options[0];
  return best && best.score >= (stalemate ? 1400 : 2400) ? best : null;
}
