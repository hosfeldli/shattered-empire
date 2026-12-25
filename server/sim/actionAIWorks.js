// AI works (2026-11-18, docs/gameplay-overhaul/AI_WORKS.md): field defenses, trench lines and perimeter upgrades for
// the action-mode AI. Called from actionAI.planActionAI every plan tick (aiWorks) and from its Defending branch
// (aiEmergencyWorks). Every structure goes through the player commands (constructDefense, with a dry run first, and
// trenchLine), so the server's placement rules apply unchanged: own or neutral ground, the road offset (only sandbag
// barricades on roads), the 2-hex snap, the x3 ring-of-influence surcharge.
//
// Plan, per AI base:
//  * Threat axes, cached per base (recomputed every AI_WORKS.recompute s, or when an attack comes from a new
//    direction): bearings to known (or presumed) enemy bases, recorded attack directions, roads leaving the base and
//    hostile territory nearby, clustered into 1-4 axes by difficulty. Along each axis the first chokepoint (a bridge,
//    or a narrow neck of passable ground between water and mountains) within reach moves the anchor forward.
//  * Defenses: a quota per axis (difficulty, phase, recent attacks) filled with a mix by era and by what the enemy
//    fields (watchtowers and bunkers early, anti-armour emplacements against armour, an AA battery against air, a
//    sandbag barricade on a road crossing the axis). Lost structures fall under quota and are rebuilt.
//  * Trenches: a short connected line across the main axis in front of each base, lines at forward outposts, and
//    lines just behind a front that has stopped moving (sooner in the late game).
//  * Upgrades: era levels of the AI's own field defenses, the base perimeter bought, rebuilt and upgraded.
// Budget: a wallet that accrues a share of materials income (difficulty x phase x threat; more when the army is at
// its capacity, when production has nowhere to go). Spending also keeps the stock left after production commitments
// above the reserves buildArmy saves for (a new base, the next era), and stops while the army is below 60% of its floor.
// Deterministic: no randomness, ordered scans only; cost bounded (a works pass every few seconds, a few dry runs).
import { T, W, H, isWater, aiLevel } from './constants.js';
import { NB, disk, dist as hexDist, idx } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS, CITY_DEFENSES, TIERS } from './actionDefinitions.js';
import { armyCapacity, constructDefense, fieldCost, fortifyBase, headquarters, openSlots, settlementCost, trenchLine, upgradeBuilding, raiseBaseWalls } from './actionBases.js';
import { wallBreaches, wallWork } from './cityWalls.js';   // fb/citywalls: the AI mends and raises its walls
import { WALLS } from './baseMenuDefs.js';
import { aiArmyLimit } from './actionProduction.js';
import { productionCommitment } from './actionProduction.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { enemyGrid, moveGroup, picketIds, UnitGrid } from './actionAIOps.js';
import { probeIds, styleOf } from './actionAIAdaptive.js';
import { beaten, holdGround } from './aiTrenches.js';   // fb/aitrench: idle infantry hold the trenches near them
import { settleFirst } from './pacing.js';   // pacing (2026-12-22): a city waiting for its headquarters
import { waitingCity } from './actionAIEconomy.js';   // fb/aiplay: or an opening settlement   // R20: a turtler fortifies more, a raider less

// Perf (2026-11-19): a works pass asked "which of my structures / trench hexes are near here" dozens of times, each a
// scan of every building (or fieldwork) in the game. The civ's own lists are gathered once per tick and refreshed
// whenever the game's building (fieldwork) count changes, so a structure placed earlier in the same pass is seen, in
// the same order as before. Not saved: rebuilt from the game on demand.
let OWN = null, DUG = null;
function ownStructures(game, civ) {
  if (OWN && OWN.game === game && OWN.tick === game.tickN && OWN.civ === civ.id && OWN.size === game.buildings.size) return OWN.list;
  const list = [];
  for (const b of game.buildings.values()) if (b.owner === civ.id) list.push(b);
  OWN = { game, tick: game.tickN, civ: civ.id, size: game.buildings.size, list };
  return list;
}
function ownWorks(game, civ) {
  if (DUG && DUG.game === game && DUG.tick === game.tickN && DUG.civ === civ.id && DUG.size === game.fieldworks.size) return DUG.list;
  const list = [];
  for (const f of game.fieldworks.values()) if (f.owner === civ.id) list.push(f);
  DUG = { game, tick: game.tickN, civ: civ.id, size: game.fieldworks.size, list };
  return list;
}

const LEVEL = { easy: 0, normal: 1, hard: 2, expert: 3, brutal: 4 };
export const AI_WORKS = {
  enabled: true,
  share: [.025, .055, .055, .08, .085],        // wallet: share of materials income, by difficulty level (0.8.1: Hard .075 -> .055:
                                            // its heavier works budget cost it the army, and it drew even with Standard)
  wallet: [220, 420, 440, 680, 800],        // wallet cap (+120 per base)
  axes: [1, 2, 3, 3, 4],                    // threat axes kept per base
  perAxis: [1, 2, 3, 4, 5],                 // armed structures on the main axis (others one fewer, at least one)
  baseCap: [2, 4, 7, 9, 11],                // armed structures per base, all axes
  trench: [0, 4, 5, 5, 6],                  // hexes in a trench line
  frontStall: [150, 75, 55, 45, 35],        // s a front holds still before it digs in (x .65 from minute 15)
  period: [10, 6, 5, 4, 4],                 // s between works passes
  emergency: [50, 35, 28, 24, 20],          // s between emergency builds when a base is attacked
  emergencyMax: [1, 2, 3, 3, 4],            // armed structures near an attacked base before emergency builds stop
  start: [420, 300, 300, 210, 180],         // s before planned (non-emergency) works begin
  recompute: 120,                           // s between threat-axis recomputations per base
  starve: [.6, .6, .6, .6, .85],            // no planned works below this share of the army floor (balance pass 2026-11-18:
                                            // brutal fortifies on top of a full army, not instead of one)
  keep: [[0, 0], [0, 0], [0, 0], [0, 0], [300, 350]],   // materials / energy left in stock for production (balance pass:
                                            // brutal's works spend from times of plenty, never the stock its facilities draw on)
  tries: 8, builds: 2,                      // dry runs and real orders per works pass
};
// R9: the Adaptive AI's tables row is the tier nearest its current level (LEVEL kept for reference: the old keys)
const levelOf = (civ) => Math.max(0, Math.min(4, Math.round(aiLevel(civ))));
void LEVEL;
const armyFloor = (game) => Math.min(40, 8 + Math.floor(game.time / 60));   // as actionAI.armyFloor
const TWO_PI = Math.PI * 2;
const angDiff = (a, b) => { const d = Math.abs(((a - b) % TWO_PI + TWO_PI) % TWO_PI); return Math.min(d, TWO_PI - d); };
const bearing = (from, to) => Math.atan2(dxBetween(from.x, to.x), to.z - from.z);
const along = (o, a, d, side = 0) => ({ x: wrapX(o.x + Math.sin(a) * d + Math.cos(a) * side), z: o.z + Math.cos(a) * d - Math.sin(a) * side });
const isVehicle = (u) => ['wheeled', 'tracked'].includes(ACTION_UNITS[u.type]?.move) && !ACTION_UNITS[u.type]?.air;
const armed = (b) => { const d = ACTION_BUILDINGS[b.type]; return !!d?.field && !!d.attack && !b.perimeterSlot; };
const round2 = (v) => Math.round(v * 100) / 100;
const isBarricade = (o) => o.type === 'barricade' && !o.perimeterSlot;
const VEHICLES = [ACTION_UNITS.armored_car, ACTION_UNITS.tank];
const onMountain = (game, p) => { const t = tileAt(p.x, p.z), terr = t < 0 ? -1 : game.world.terr[t]; return t < 0 || terr === T.MOUNTAIN || terr === T.PEAK || terr === T.LAVA; };
/** A road hex that wheeled or tracked hulls can use only along the road (a bridge deck, a causeway, a cutting or a
 *  steep-bank crossing: actionNavigation.roadOnly). */
const vehicleRoadOnly = (game, t) => t >= 0 && !!game.world.road[t] && !!game.nav?.roadOnly && VEHICLES.some((d) => game.nav.roadOnly(t, d));
/**
 * 2026-11-19 (routing review: one AI barricade on a bridge deck failed 451 wheeled routes in 6 minutes): the AI never
 * puts a field structure on a road hex its vehicles can only cross along the road, and never a barricade on any road
 * hex or beside such a road-only hex. Barricades go beside the road (the player rules still allow them on roads).
 */
export function blocksVehicleRoad(game, type, point) {
  const t = tileAt(point.x, point.z);
  if (t < 0) return true;
  if (vehicleRoadOnly(game, t)) return true;
  if (type !== 'barricade') return false;
  if (game.world.road[t]) return true;
  for (let d = 0; d < 6; d++) if (vehicleRoadOnly(game, NB[t * 6 + d])) return true;
  return false;
}

function state(game, civ, p) {
  const w = p.works ??= { at: game.time, next: 0, wallet: 0, spent: 0, built: 0, dug: 0, armor: 0, attacks: [], bases: {}, front: null, frontAt: 0 };
  return w;
}

/** The enemy bases this civ knows of (or presumes: unscouted rival capitals), as points. */
function enemyBases(game, civ) {
  const out = [];
  for (const s of civ.siteIntel.values()) if (s.hq && s.owner >= 0 && game.hostile(civ.id, s.owner) && game.civs[s.owner]?.alive) out.push(s);
  for (const c of game.civs) {
    const cap = game.sites[c.id];
    if (c.alive && game.hostile(civ.id, c.id) && cap && !civ.siteIntel.has(cap.id)) out.push(cap);
  }
  return out;
}

const passable = (w, t) => t >= 0 && !isWater(w.terr[t]) && !w.lake[t] && w.terr[t] < T.MOUNTAIN && (!w.river[t] || !!w.road[t]);

/** The first chokepoint along a bearing from a base: a bridge, or a hex whose 2-hex neighbourhood is mostly impassable. */
function chokeAlong(game, civ, s, a) {
  const w = game.world;
  for (let d = 4.4; d <= 11; d += 1.1) {
    const p = along(s, a, d), t = tileAt(p.x, p.z);
    if (t < 0) return null;
    if (w.owner[t] >= 0 && w.owner[t] !== civ.id) return null;
    if (w.river[t] && w.road[t]) return { d, t, kind: 'bridge' };
    if (!passable(w, t)) continue;
    let open = 0;
    const around = disk(t, 2);
    for (const n of around) if (passable(w, n)) open++;
    if (open <= around.length * .6) return { d, t, kind: 'pass' };
  }
  return null;
}

/** Threat axes of a base: bearings clustered and weighted (see the header). JSON-friendly (saved with the plan). */
export function threatAxes(game, civ, s, w = civ.aiPlan?.works || { attacks: [] }, level = levelOf(civ)) {
  const cands = [];
  for (const e of enemyBases(game, civ)) {
    const d = distance(s, e);
    if (d > 1) cands.push({ a: bearing(s, e), w: 2.2 * Math.min(1, 24 / Math.max(8, d)), kind: 'enemy' });
  }
  for (const r of w.attacks) if (r.site === s.id) cands.push({ a: r.a, w: 1.7 * Math.exp(-(game.time - r.t) / 300), kind: 'attack' });
  const world = game.world, sectors = new Array(6).fill(0);
  for (const t of disk(s.tile, 8)) {
    const o = world.owner[t], ring = hexDist(s.tile, t);
    if (ring === 4 && world.road[t]) cands.push({ a: bearing(s, centerOf(t)), w: .6, kind: 'road', road: t });
    if (o >= 0 && o !== civ.id && game.hostile(civ.id, o)) sectors[Math.floor(((bearing(s, centerOf(t)) + TWO_PI) % TWO_PI) / (Math.PI / 3)) % 6]++;
  }
  sectors.forEach((n, i) => { if (n) cands.push({ a: (i + .5) * Math.PI / 3, w: Math.min(1.5, n * .12), kind: 'border' }); });
  // Blight lane maps (2026-12-13, blight maps): the gates the hordes must come through are the axes that matter
  for (const L of game.horde?.lanes || []) {
    const g = { x: L.gx, z: L.gz }, d = distance(s, g);
    if (d < 30) cands.push({ a: bearing(s, g), w: 3, kind: 'lane', gate: round2(d) });
  }
  if (!cands.length) cands.push({ a: bearing(s, centerOf(idx(W >> 1, H >> 1))), w: .5, kind: 'centre' });
  cands.sort((x, y) => y.w - x.w || x.a - y.a);
  const axes = [];
  for (const c of cands) {
    const near = axes.find((x) => angDiff(x.a, c.a) < .62);
    if (near) { near.w += c.w; if (!near.kinds.includes(c.kind)) near.kinds.push(c.kind); if (c.road != null && near.road == null) near.road = c.road; if (c.gate && !near.gate) near.gate = c.gate; }
    else axes.push({ a: c.a, w: c.w, kinds: [c.kind], road: c.road ?? null, ...(c.gate && { gate: c.gate }) });
  }
  axes.sort((x, y) => y.w - x.w || x.a - y.a);
  // a road-only axis is worth defending only when nothing threatens from elsewhere (or for the stronger AIs)
  const kept = axes.filter((x, i) => i === 0 || x.kinds.some((k) => k !== 'road') || level >= 2).slice(0, AI_WORKS.axes[level]);
  const ring = 4.4 + .45 * ((s.tier || 1) - 1);
  for (const x of kept) {
    const choke = chokeAlong(game, civ, s, x.a);
    x.choke = choke ? { d: round2(choke.d), kind: choke.kind } : null;
    x.d = round2(choke && choke.d <= 8.8 ? Math.max(ring, choke.d - .9) : ring);
    if (x.gate) x.d = round2(Math.max(ring, x.gate - 2.5));   // a Blight gate: hold it just inside
    x.a = round2(x.a); x.w = round2(x.w);
  }
  return kept;
}

/** Records where attacks on this civ's bases and outposts came from (bearing from the site). */
function recordAttacks(game, civ, w, sites, enemy) {
  for (const s of sites) {
    const near = enemyGrid(enemy).near(s, 7).filter((u) => !ACTION_UNITS[u.type].air);
    if (near.length < (s.slots ? 1 : 2)) continue;
    const c = { x: s.x + near.reduce((n, u) => n + dxBetween(s.x, u.x), 0) / near.length, z: near.reduce((n, u) => n + u.z, 0) / near.length };
    const a = round2(bearing(s, c));
    const last = w.attacks.find((r) => r.site === s.id && angDiff(r.a, a) < .5);
    if (last) { last.t = game.time; continue; }
    w.attacks.unshift({ site: s.id, a, t: game.time });
    const plan = w.bases[s.id];
    if (plan && !plan.axes.some((x) => angDiff(x.a, a) < .62)) plan.at = -1e9;   // a new direction: recompute the axes
  }
  w.attacks = w.attacks.filter((r) => game.time - r.t < 600).slice(0, 16);
}

// ---- budget ------------------------------------------------------------------------------------------------------

function budget(game, civ, p, w, bases, own) {
  const level = levelOf(civ), dt = Math.max(0, Math.min(30, game.time - w.at));
  w.at = game.time;
  const minute = game.time / 60;
  const phase = minute < 5 ? .3 : minute < 10 ? .6 : minute < 15 ? 1 : minute < 20 ? 1.15 : 1.2;
  const threatened = w.attacks.some((r) => game.time - r.t < 150);
  const cap = armyCapacity(game, civ), full = aiArmyLimit(game, civ, cap) <= cap.used + cap.queued + 6;   // blight round 2: the AI's size in no-limit matches
  // stalemate pass (2026-11-19): from minute 20 an unthreatened AI puts 40 % less into works (fortifying every base
  // while the army sat at its cap was what turned the 4v4 into a stalemate); attacked, it fortifies as before
  const late = minute >= 20 && !threatened;
  const share = AI_WORKS.share[level] * phase * (threatened ? 1.3 : 1) * (full ? 2.5 : 1) * (late ? .6 : 1) * styleOf(civ).works;
  const limit = (AI_WORKS.wallet[level] + 120 * bases.length) * (full ? 1.6 : 1);
  w.wallet = Math.min(limit, w.wallet + (civ.rates?.materials || 0) * dt * share);
  // The wallet is income set aside, so it is spent from the stockpile itself: production is paid progressively and
  // loses at most the wallet's share of income. Only the banked surplus is judged after production commitments.
  const owed = productionCommitment(game, civ);
  const stock = { materials: civ.res.materials, energy: civ.res.energy };
  // the reserves buildArmy saves for: works never delay a headquarters at a captured ruin (income is what wins), nor the
  // next era once the army is near its floor (buildArmy itself saves for it from the floor)
  let reserve = 0;
  const target = game.siteById.get(p.target), nearFloor = own.length >= armyFloor(game) * .8;
  if (p.state === 'Expanding' && target?.owner === civ.id && !target.hq) reserve = Math.max(reserve, settlementCost(game, civ, target.claimRoad).materials);
  // pacing (2026-12-22): from minute 10 any city held a minute without a headquarters (settleFirst), not only the target
  // fb/aiplay: and an opening settlement (actionAIEconomy.settleEarly), but only while its price is nearly in hand and
  // no base is under attack: an AI that keeps taking cities would otherwise dig no trench for the whole opening
  const settle = settleFirst(game, civ, bases), early = !settle && !threatened ? waitingCity(game, civ, bases, p) : null;
  if (settle) reserve = Math.max(reserve, settlementCost(game, civ, settle.claimRoad).materials);
  else if (early) {
    const price = settlementCost(game, civ, early.claimRoad).materials;
    if (civ.res.materials >= price * .5) reserve = Math.max(reserve, price);
  }
  if (nearFloor && civ.age === 0 && game.time > 135 && bases[0] && !headquarters(game, bases[0])?.project && own.length >= 7) reserve = Math.max(reserve, TIERS[1].cost.materials);
  // the economy build-out comes first: while the main base has an open ring site, keep the price of a facility in hand
  if (bases[0] && openSlots(game, bases[0]).length) reserve = Math.max(reserve, 200);
  // the strategic programme's bank (AI_OPERATIONS.md): the step being saved for is kept in materials and energy, so
  // works never spend the missile's energy down to 0 in a stalemate (balance pass 2026-11-18)
  const nuke = p.nuke?.saving && p.nuke.reserve;
  if (nuke) reserve = Math.max(reserve, nuke.materials || 0);
  const [keepM, keepE] = AI_WORKS.keep[level];
  reserve = Math.max(reserve, keepM);
  const energyReserve = Math.max(keepE, nuke ? nuke.energy || 0 : 0);
  // a stock banked beyond the new-base threshold (developBases: 1350) is idle money: part of it may go to works
  const surplus = Math.max(0, civ.res.materials - owed.materials - 1500) * (late ? .25 : .5);
  const starving = own.length < armyFloor(game) * AI_WORKS.starve[level] && !full;
  return { stock, reserve, energyReserve, surplus, starving, full, threatened, level };
}

function affordable(b, w, cost, forward = false) {
  const m = cost.materials || 0, e = cost.energy || 0;
  if (b.starving) return false;
  const funded = m <= w.wallet + b.surplus && (!forward || m <= (w.wallet + b.surplus) * .6);
  if (b.stock.materials - m < b.reserve || b.stock.energy - e < (b.energyReserve || 0)) {
    // funded but the stockpile is drawn down by production right now: retry on the next plan tick it can pay
    if (funded) b.want = Math.min(b.want || Infinity, m + b.reserve);
    return false;
  }
  return funded;
}

function spend(b, w, cost) {
  const m = cost.materials || 0;
  w.wallet = Math.max(0, w.wallet - m);
  w.spent += m;
  b.stock.materials -= m; b.stock.energy -= cost.energy || 0;
}

// ---- structures --------------------------------------------------------------------------------------------------

/** Dry-runs then places a field structure near `point` (the server snaps it within 2 hexes). Returns the building id. */
function place(game, civ, w, b, ctx, type, point, yaw, { forward = false } = {}) {
  if (ctx.tries <= 0 || ctx.builds <= 0) return 0;
  const def = ACTION_BUILDINGS[type];
  if (!def || def.tier > civ.age + 1) return 0;
  ctx.tries--;
  const dry = constructDefense(game, civ, type, point, true, yaw);
  const at = dry.reply?.placement;
  if (dry.error || !at) return 0;
  const surcharged = (at.surcharge || 1) > 1;
  if (surcharged && !forward) return 0;
  if (blocksVehicleRoad(game, type, at)) return 0;
  // never on mountains (impassable to every ground unit since 2026-11-19): nobody can reach or man it there
  if (onMountain(game, at)) return 0;
  // never stack on another structure the snap moved it next to
  for (const o of ownStructures(game, civ)) if (ACTION_BUILDINGS[o.type]?.field && distance(o, at) < def.radius + ACTION_BUILDINGS[o.type].radius + .45) return 0;
  if (!affordable(b, w, at.cost, surcharged)) return 0;
  const done = constructDefense(game, civ, type, { x: at.x, z: at.z }, false, yaw);
  if (done.error || !done.building) return 0;
  ctx.builds--;
  spend(b, w, at.cost);
  w.built++;
  game.tm?.aiBuild(civ, type, at, forward);   // telemetry (read-only, docs/TELEMETRY.md)
  return done.building;
}

/** The armed structures an axis wants, in build order, by era and by what the enemy fields. */
function axisMix(civ, w, p, quota, era, level) {
  const armor = w.armor >= 2, list = [];
  for (let i = 0; i < quota; i++) {
    if (i === 0) list.push(era && level >= 2 ? 'bunker' : 'guard_post');
    else if (era && armor && i % 2 === 1) list.push('turret');
    else list.push(i === 3 && !era ? 'guard_post' : 'bunker');
  }
  if (era && armor && quota >= 2 && !list.includes('turret')) list[quota - 1] = 'turret';
  return list;
}

/** First wanted type not yet covered by the structures present (a turret also covers a missing bunker). */
function shortage(list, present) {
  const have = {};
  for (const b of present) have[b.type] = (have[b.type] || 0) + 1;
  for (const type of list) {
    if (have[type] > 0) { have[type]--; continue; }
    if (type === 'bunker' && have.turret > 0) { have.turret--; continue; }
    return type;
  }
  return null;
}

/** Field structures of this civ within r of a point (done or under construction). */
const fieldNear = (game, civ, point, r, test = armed) => {
  const out = [];
  for (const b of ownStructures(game, civ)) if (b.hp > 0 && test(b) && distance(b, point) < r) out.push(b);
  return out;
};
// 0.8.1: a trench entry has a tile, not x / z (the old distance(f, point) was NaN, so every line counted as clear ground and
// the AI re-dug beside its own lines)
const trenchNear = (game, civ, point, r) => { let n = 0; for (const f of ownWorks(game, civ)) if (distance(centerOf(f.tile), point) < r) n++; return n; };

/** A base's defenses along its axes. Returns true when something was wanted but not affordable (save for it). */
function defendBase(game, civ, p, w, b, ctx, s, plan, main) {
  const level = b.level, era = civ.age >= 1 ? 1 : 0, minute = game.time / 60;
  const attacked = w.attacks.some((r) => r.site === s.id && game.time - r.t < 180), recent = attacked || w.attacks.some((r) => r.site === s.id && game.time - r.t < 300);
  // aimatch (2026-12-22): the style's own lean (a turtler +2 armed works per base, a raider -1)
  let cap = Math.max(1, AI_WORKS.baseCap[level] + (minute >= 18 && level >= 1 ? 2 : 0) + (attacked ? 1 : 0) + (styleOf(civ).fort || 0));
  if (!main && !attacked) cap = Math.max(1, Math.ceil(cap * .6));
  let total = fieldNear(game, civ, s, 11).length, waiting = false;
  for (let i = 0; i < plan.axes.length && total < cap; i++) {
    const x = plan.axes[i];
    let quota = Math.max(level >= 1 ? 1 : 0, AI_WORKS.perAxis[level] - (i ? 1 : 0));
    if (minute < 10) quota = Math.min(quota, 1 + (level >= 3 ? 1 : 0));
    else if (minute < 15) quota = Math.max(1, quota - 1);
    if (minute >= 18 && level >= 2) quota++;
    if (attacked && w.attacks.some((r) => r.site === s.id && angDiff(r.a, x.a) < .62)) quota++;
    if (!quota) continue;
    const anchor = along(s, x.a, x.d), present = fieldNear(game, civ, anchor, 3.2);
    const type = shortage(axisMix(civ, w, p, quota, era, level), present);
    if (type) {
      const before = ctx.builds;
      for (const side of [0, 1.25, -1.25, 2.5, -2.5]) {
        if (ctx.tries <= 0) break;
        const spot = along(s, x.a, x.d, side);
        if (present.some((o) => distance(o, spot) < 1)) continue;
        if (place(game, civ, w, b, ctx, type, spot, x.a, { forward: !!x.gate })) { total++; break; }
      }
      if (ctx.builds === before && !affordable(b, w, ACTION_BUILDINGS[type].cost)) waiting = true;
    }
    // a forward chokepoint beyond the ring of influence: one strong point at x3, only for a real threat and a rich wallet
    if (x.choke && x.choke.d > x.d + .5 && level >= 2 && x.kinds.some((k) => k === 'enemy' || k === 'attack') && i === 0) {
      const spot = along(s, x.a, x.choke.d - .6);
      if (!fieldNear(game, civ, spot, 2.4).length) place(game, civ, w, b, ctx, era && w.armor >= 2 ? 'turret' : 'bunker', spot, x.a, { forward: true });
    }
    // a sandbag barricade where a road crosses the axis (barricades may stand on roads)
    // Stalemate pass (2026-11-19, TELEMETRY_ANALYSIS B6: barricades were the most-built structure, 358 in two matches):
    // the count is taken over the 2-hex snap radius (the second one was snapped beyond the old 1.6 and never counted,
    // so a new one went up every pass), a base keeps at most one per two armed structures standing there, and from
    // minute 20 only the main base or a base attacked in the last 5 minutes adds any.
    if (x.road != null && level >= 1 && minute >= 6 && (minute < 20 || main || recent)) {
      const road = centerOf(x.road), bars = fieldNear(game, civ, road, 3.6, isBarricade);
      const allowed = Math.max(1, Math.floor(total / 2)) + (attacked ? 1 : 0);
      if (bars.length < (level >= 2 ? 2 : 1) && fieldNear(game, civ, s, 11, isBarricade).length < allowed)
        for (const side of bars.length ? [-1.05, 1.05] : [1.05, -1.05]) if (place(game, civ, w, b, ctx, 'barricade', along(road, x.a, 0, side), x.a)) break;
    }
  }
  // one AA battery per base against enemy air, from era II
  if (era && (p.enemyAir || 0) >= 1.5 && (main || attacked) && !fieldNear(game, civ, s, 9, (o) => o.type === 'aa_battery').length && plan.axes[0])
    place(game, civ, w, b, ctx, 'aa_battery', along(s, plan.axes[0].a, plan.axes[0].d - 1.1, 1.2), plan.axes[0].a);
  // the stronger AIs add an artillery emplacement behind the main axis late in the match
  if (era && level >= 3 && main && minute >= 15 && plan.axes[0] && !fieldNear(game, civ, s, 9, (o) => o.type === 'artillery_post').length)
    place(game, civ, w, b, ctx, 'artillery_post', along(s, plan.axes[0].a, Math.max(3.4, plan.axes[0].d - 1.4), -1.4), plan.axes[0].a);
  return waiting;
}

// ---- trenches ----------------------------------------------------------------------------------------------------

/** Digs a straight line of `hexes` across bearing `a` with the player's trench command, centred on the first of
 *  `centres` (a point or a list of fallbacks: rough ground, structures) where most of the line can be dug. */
function dig(game, civ, w, b, ctx, centres, a, hexes, { label } = {}) {
  if (ctx.strokes <= 0 || hexes < 2) return 0;
  ctx.strokes--;
  // the full line, or (when the stockpile is short) a 3-hex stub the next pass extends: trenchRoutes joins a stroke
  // drawn up to an existing trench into one work. At most four dry runs.
  let runs = 4;
  for (const c of Array.isArray(centres) ? centres : [centres]) for (const length of hexes > 3 ? [hexes, 3] : [hexes]) {
    if (runs-- <= 0) return 0;
    const half = (length - 1) * 1.73 / 2;
    // 0.8.1 (user: AI trench networks that look deliberate): lines of four hexes or more are drawn as a zig-zag of fire
    // bays, every other bend stepped .8 toward the threat, instead of a straight scrape
    const points = length >= 4 ? [-1, -.5, 0, .5, 1].map((k, i) => along(c, a, i % 2 ? .8 : 0, k * half)) :
      [along(c, a, 0, -half), { x: wrapX(c.x), z: c.z }, along(c, a, 0, half)];
    const dry = trenchLine(game, civ, points, false, true);
    const n = dry.reply?.trench?.positions?.length || 0, dug = (dry.reply?.trench?.skipped || []).filter((k) => k.why === 'dug').length;
    // most of the line must be diggable, counting the stretch an earlier stroke already dug (this one extends it)
    if (dry.error || !n || n + dug < Math.max(2, Math.ceil(length * .5))) break;   // next centre
    if (!affordable(b, w, { materials: n * 35 })) { ctx.short = true; continue; }
    const done = trenchLine(game, civ, points, false, false);
    if (done.error || !done.hexes) return 0;
    spend(b, w, { materials: done.hexes * 35 });
    w.dug += done.hexes;
    game.tm?.aiDig(civ, done.hexes, label);   // telemetry (read-only)
    if (label) note(game, civ.aiPlan, label);
    return done.hexes;
  }
  return 0;
}

/** A short communication trench from a fire line back toward its strongpoint (one stroke, list price, from the wallet). */
function commTrench(game, civ, w, b, from, to) {
  if (distance(from, to) < 1.2) return 0;
  const dry = trenchLine(game, civ, [from, to], false, true);
  const n = dry.reply?.trench?.positions?.length || 0;
  if (dry.error || !n || !affordable(b, w, { materials: n * 35 })) return 0;
  const done = trenchLine(game, civ, [from, to], false, false);
  if (done.error || !done.hexes) return 0;
  spend(b, w, { materials: done.hexes * 35 });
  w.dug += done.hexes;
  return done.hexes;
}

/**
 * 0.8.1 (user: "garrison infantry in them"): idle infantry at a base that are not part of an operation, a picket or the
 * scout walk into the finished trench hexes around it (actionCombat.manTrenches then sets them on the fire step), about
 * one squad for every two hexes, militia first. At most four orders a works pass.
 */
function manLines(game, civ, p, bases, own) {
  const works = ownWorks(game, civ).filter((f) => f.progress >= 1);
  if (!works.length) return;
  const busy = new Set([...(p.troops || []), ...picketIds(p), p.scoutId, ...(p.wounded || [])]);
  let orders = 4;
  for (const s of bases) {
    if (orders <= 0) break;
    const lines = works.map((f) => centerOf(f.tile)).filter((c) => distance(c, s) < 7.5);
    if (lines.length < 2) continue;
    const inf = own.filter((u) => ACTION_UNITS[u.type].move === 'infantry' && ACTION_UNITS[u.type].atk > 0 && ACTION_UNITS[u.type].cat !== 'artillery' && !busy.has(u.id) && distance(u, s) < 10);
    const free = lines.filter((c) => !inf.some((u) => distance(u, c) < 1));
    const want = Math.ceil(lines.length / 2) - (lines.length - free.length);
    if (want <= 0 || !free.length) continue;
    const idle = inf.filter((u) => !u.goal && !u.attack && !u.manned && !u.groupJob && !(u.brokenUntil > game.time) && game.time - (u.lastCombat ?? -99) > 5)
      .sort((x, y) => Number(y.type === 'militia') - Number(x.type === 'militia') || x.id - y.id);
    for (let i = 0; i < Math.min(want, idle.length, free.length) && orders > 0; i++, orders--) moveGroup(game, [idle[i]], free[i], { mode: 'assault' });
  }
}

function note(game, p, text) {
  if (!p?.notes) return;
  p.notes.unshift({ time: Math.round(game.time), text });
  if (p.notes.length > 18) p.notes.pop();
}

/** Where our troops are in contact away from home: their centroid and the bearing to the enemy, or null. */
function frontOf(game, civ, p, own, enemy, sites) {
  const ground = enemy.filter((u) => !ACTION_UNITS[u.type].air), grid = new UnitGrid(ground);
  const engaged = own.filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 &&
    grid.any(u, 6.5) && !sites.some((s) => distance(s, u) < 6));
  let group = engaged;
  if (group.length < 3) {
    // a stalled operation: the committed troops have made no progress for a while
    if (!['Attacking', 'Final Assault', 'Expanding'].includes(p.state) || game.time - (p.progressAt ?? game.time) < 30) return null;
    const ids = new Set(p.troops || []);
    group = own.filter((u) => ids.has(u.id) && !ACTION_UNITS[u.type].air && !sites.some((s) => distance(s, u) < 6));
    if (group.length < 3) return null;
  }
  const o = group[0];
  const c = { x: wrapX(o.x + group.reduce((n, u) => n + dxBetween(o.x, u.x), 0) / group.length), z: group.reduce((n, u) => n + u.z, 0) / group.length };
  const foes = grid.near(c, 9);
  let toward = null;
  if (foes.length) toward = { x: wrapX(c.x + foes.reduce((n, e) => n + dxBetween(c.x, e.x), 0) / foes.length), z: foes.reduce((n, e) => n + e.z, 0) / foes.length };
  else { const t = game.siteById.get(p.target); if (t) toward = t; }
  if (!toward || distance(c, toward) < .3) return null;
  return { x: round2(c.x), z: round2(c.z), a: round2(bearing(c, toward)) };
}

function digFront(game, civ, p, w, b, ctx, own, enemy, sites) {
  const level = b.level, f = frontOf(game, civ, p, own, enemy, sites);
  if (!f) { if (w.front && game.time - w.front.seen > 40) w.front = null; return; }
  if (!w.front || distance(w.front, f) > 3) w.front = { ...f, since: game.time, seen: game.time };
  else { w.front.seen = game.time; w.front.a = f.a; }
  const stall = AI_WORKS.frontStall[level] * (game.time >= 900 ? .65 : 1);
  if (game.time - w.front.since < stall || game.time < (w.frontAt || 0) || level === 0 && game.time < 900) return;
  // just behind the troops (toward home), across the line of contact; a front inside enemy territory (a siege) digs in
  // on the nearest own or neutral ground behind it (trenches never go on another player's land)
  const hexes = AI_WORKS.trench[Math.max(1, level)] + (game.time >= 900 ? 1 : 0);
  const centres = [1.1, 2.6, 4.1].map((back) => along(w.front, w.front.a + Math.PI, back));
  if (trenchNear(game, civ, centres[0], 2.6) >= 3) { w.frontAt = game.time + 30; return; }
  if (dig(game, civ, w, b, ctx, centres, w.front.a, hexes, { label: 'Digging in on a stalled front.' })) {
    w.frontAt = game.time + 45; w.frontLines = (w.frontLines || 0) + 1; return;
  }
  w.frontAt = game.time + 12;
}

// wallpace (2026-12-23): the AI's wall spending. mend: s between two mends of one base's breaches; army: the share of the
// army floor (actionAI.armyFloor) the AI fields before it raises a wall a level
export const WALL_PACE = { mend: 60, army: 1 };
const armyFloorOf = (game) => Math.min(40, 8 + Math.floor(game.time / 60));   // = actionAI.armyFloor (not exported there)

// ---- upgrades ----------------------------------------------------------------------------------------------------

function wantsAdvance(game, civ, s, main) {
  return s.tier < 3 && game.time >= (s.tier === 1 ? 110 : 420) && (main || !openSlots(game, s).length && civ.res.materials > 780);
}

function upgrade(game, civ, w, b, bases, own = []) {
  if (b.level < 1) return;
  // era levels of the AI's own field defenses: the most exposed (fewest levels) first
  const target = ownStructures(game, civ).filter((o) => o.done && !o.project && !o.perimeterSlot &&
    ACTION_BUILDINGS[o.type].field && ACTION_BUILDINGS[o.type].levels && (o.level || 1) < Math.min(3, civ.age + 1))
    .sort((x, y) => (x.level || 1) - (y.level || 1) || Number(!!ACTION_BUILDINGS[y.type].attack) - Number(!!ACTION_BUILDINGS[x.type].attack) || x.id - y.id)[0];
  if (target) {
    const cost = ACTION_BUILDINGS[target.type].levels.cost[(target.level || 1) - 1];
    if (affordable(b, w, cost) && !upgradeBuilding(game, civ, target.id).error) { spend(b, w, cost); return; }
  }
  // base perimeters: bought (or rebuilt) and upgraded, when the headquarters has no other project to run
  if (game.time < AI_WORKS.start[b.level] + 120) return;
  for (const s of bases) {
    const hq = headquarters(game, s);
    if (!hq?.done || hq.project || wantsAdvance(game, civ, s, s === bases[0])) continue;
    const pieces = ownStructures(game, civ).filter((o) => o.site === s.id && o.perimeterSlot).length;
    // fb/citywalls: a breached wall is mended by the same perimeter rebuild (fortifyBase lays the missing pieces)
    // wallpace: a breach is mended at most once a minute per base (WALL_PACE.mend; under the enemy's feet it is not mended
    // at all: cityWalls.MEND_CLEAR)
    w.mendAt ??= {};
    const breaches = s.wall && game.time - (w.mendAt[s.id] ?? -1e9) >= WALL_PACE.mend ? wallBreaches(game, s) : 0;
    if ((pieces < 6 || breaches > 0) && (b.level >= 2 || !pieces || breaches > 0 || w.attacks.some((r) => r.site === s.id && game.time - r.t < 300))) {
      const wall = wallWork(game, civ, s, { preview: true }).cost;
      const cost = { materials: Math.ceil(CITY_DEFENSES.cost.materials * (6 - pieces) / 6) + (wall.materials || 0), energy: Math.ceil(CITY_DEFENSES.cost.energy * (6 - pieces) / 6) };
      if (affordable(b, w, cost) && !fortifyBase(game, civ, s).error) { spend(b, w, cost); if (breaches) w.mendAt[s.id] = game.time; return; }
      continue;
    }
    // fb/citywalls: the walls raised a level (sandbags at Tier II, concrete at Tier III) once the perimeter stands
    // wallpace: not before the AI has a real army (WALL_PACE.army x the army floor): walls bought ahead of the army
    // left it too small to finish a rival
    const next = s.wall ? WALLS.levels[s.wall] : null;
    if (next && (s.tier || 1) >= next.tier && b.level >= 2 && own.length >= armyFloorOf(game) * WALL_PACE.army && affordable(b, w, next.cost) && !raiseBaseWalls(game, civ, s).error) { spend(b, w, next.cost); return; }
    // (perimeter turrets choose and deepen their paths in actionAIUpgrades, 2026-11-20)
  }
}

// ---- entry points ------------------------------------------------------------------------------------------------

/**
 * One works pass for an AI civ (called every plan tick; does its real work every AI_WORKS.period s).
 * @param bases the civ's bases (sites with slots), main base first
 * @param own the civ's units, base engineers excluded
 * @param enemy hostile units the civ sees
 */
export function aiWorks(game, civ, bases, own, enemy, p) {
  if (!AI_WORKS.enabled || !p) return;
  const w = state(game, civ, p), level = levelOf(civ);
  const sites = game.sites.filter((s) => s.owner === civ.id && (s.slots ? !!headquarters(game, s)?.done : true));
  w.armor = Math.max(enemy.filter(isVehicle).length, w.armor * Math.pow(.996, Math.max(0, game.time - (w.seenAt ?? game.time))));
  w.seenAt = game.time;
  recordAttacks(game, civ, w, sites, enemy);
  // a funded purchase the stockpile could not cover waits for the next plan tick on which it can (the stockpile peaks
  // briefly between production payments); otherwise one pass every AI_WORKS.period s
  if (game.time < w.next && !(w.want && civ.res.materials >= w.want && game.time >= (w.wantAt || 0))) return;
  if (game.time >= w.next) w.next = game.time + AI_WORKS.period[level];
  w.wantAt = game.time + 1.5;
  const b = budget(game, civ, p, w, bases, own);
  manLines(game, civ, p, bases, own);
  // fb/aitrench (aiTrenches.holdGround): idle infantry anywhere step into a free completed section beside them; an
  // operation's troops (while it attacks), pickets, the scout, the wounded and a guard on duty keep their jobs
  const attacking = ['Attacking', 'Final Assault', 'Expanding'].includes(p.state);
  holdGround(game, civ, p, own, enemy, new Set([...(attacking ? p.troops || [] : []), ...picketIds(p), p.scoutId, ...(p.wounded || []), ...probeIds(p)]), moveGroup);
  if (game.time < AI_WORKS.start[level] + (styleOf(civ).worksStart || 0) && !b.threatened) return;   // aimatch: a turtler digs in sooner
  const ctx = { tries: AI_WORKS.tries, builds: AI_WORKS.builds + (level >= 3 ? 1 : 0), strokes: 1 };
  // engineers can only build so much at once: no new orders while several are still unbuilt
  let pending = 0;
  for (const o of ownStructures(game, civ)) if (!o.done && ACTION_BUILDINGS[o.type]?.field && !o.perimeterSlot && !ACTION_BUILDINGS[o.type].newBase) pending++;
  let undug = 0;
  for (const f of ownWorks(game, civ)) if (f.progress < 1) undug++;
  if (pending >= 2 + bases.length) ctx.builds = 0;
  const digging = undug < 8 + 2 * level;
  if (!digging) ctx.strokes = 0;
  // threat axes per base, cached
  const live = new Set(bases.map((s) => s.id));
  for (const id of Object.keys(w.bases)) if (!live.has(Number(id))) delete w.bases[id];
  let refreshed = 0;
  for (const s of bases) {
    const plan = w.bases[s.id];
    if (plan && game.time - plan.at < AI_WORKS.recompute) continue;
    if (refreshed++ >= 2 && plan) continue;            // at most two recomputations per pass (a new base always gets its axes)
    w.bases[s.id] = { at: game.time, axes: threatAxes(game, civ, s, w, level) };
  }
  // under attack first, then the main base, then the rest
  const order = bases.slice().sort((x, y) => Number(w.attacks.some((r) => r.site === y.id && game.time - r.t < 180)) - Number(w.attacks.some((r) => r.site === x.id && game.time - r.t < 180)) ||
    bases.indexOf(x) - bases.indexOf(y));
  // trenches across the main axes come first once the first defense there is up (or the base was attacked, or late
  // in the match): a line costs about one bunker and would otherwise wait behind every further structure
  if (b.level >= 1) {
    for (const s of order) {
      if (ctx.strokes <= 0) break;
      const plan = w.bases[s.id], attacked = w.attacks.some((r) => r.site === s.id && game.time - r.t < 300);
      const lines = 1 + (b.level >= 3 || game.time >= 900 && b.level >= 2 ? 1 : 0);
      for (const x of plan.axes.slice(0, lines)) {
        const anchor = along(s, x.a, x.d);
        if (!attacked && !fieldNear(game, civ, anchor, 3.2).some((o) => o.done) && game.time < 900) continue;
        const c = along(s, x.a, x.d + 1.3);
        if (trenchNear(game, civ, c, 3) >= 3) continue;
        ctx.short = false;
        const dug = dig(game, civ, w, b, ctx, [c, along(s, x.a, x.d + .5), along(s, x.a, x.d + 2.2)], x.a, AI_WORKS.trench[b.level] + (game.time >= 900 ? 1 : 0));
        // 0.8.1: Hard+ (Standard from minute 12) links the fire line back to the strongpoint behind it with a short
        // communication trench, so the works read as one network
        if (dug && (b.level >= 2 || game.time >= 720)) commTrench(game, civ, w, b, along(s, x.a, x.d + 1.3), along(s, x.a, Math.max(1.2, x.d - .6)));
        if (ctx.short && !attacked) ctx.hold = true;   // save for the line: no further planned structures this pass
        if (ctx.strokes <= 0) break;
      }
    }
  }
  // a front that has stopped moving digs in (its own stroke: base lines never crowd it out)
  if (digging) { const base = ctx.strokes; ctx.strokes = 1; digFront(game, civ, p, w, b, ctx, own, enemy, sites); ctx.strokes = Math.min(base, ctx.strokes); }
  let saving = false;
  for (const s of order) {
    if (ctx.builds <= 0 || ctx.tries <= 0) break;
    if (ctx.hold && !w.attacks.some((r) => r.site === s.id && game.time - r.t < 180)) { saving = true; continue; }
    if (defendBase(game, civ, p, w, b, ctx, s, w.bases[s.id], s === bases[0])) saving = true;
  }
  if (b.level >= 1) {
    // forward positions: outposts nearest the enemy get a short line (and, for the stronger AIs, a bunker)
    const foes = enemyBases(game, civ);
    if (foes.length && ctx.strokes + ctx.builds > 0) {
      const nearest = (s) => Math.min(...foes.map((e) => distance(s, e)));
      const forward = sites.filter((s) => !s.slots && nearest(s) < 34).sort((x, y) => nearest(x) - nearest(y) || x.id - y.id).slice(0, b.level >= 3 ? 3 : 2);
      for (const s of forward) {
        const e = foes.slice().sort((x, y) => distance(s, x) - distance(s, y) || x.id - y.id)[0], a = bearing(s, e);
        if (b.level >= 2 && ctx.builds > 0 && !fieldNear(game, civ, s, 3).length) place(game, civ, w, b, ctx, civ.age >= 1 && w.armor >= 2 ? 'turret' : 'bunker', along(s, a, 1.5), a);
        const c = along(s, a, 2.2);
        if (ctx.strokes > 0 && trenchNear(game, civ, c, 2.6) < 2) dig(game, civ, w, b, ctx, c, a, Math.max(3, AI_WORKS.trench[b.level] - 1));
      }
    }
  }
  // upgrades last, and only when no wanted defense is waiting for the wallet
  if (!saving) upgrade(game, civ, w, b, bases, own);
  w.want = Number.isFinite(b.want) ? Math.round(b.want) : 0;
  w.wallet = round2(w.wallet);
}

/**
 * Emergency defense of an attacked base (actionAI Defending branch): an armed structure toward the attackers at list
 * price (never with the ring-of-influence surcharge), up to AI_WORKS.emergencyMax[level] near the base, every
 * AI_WORKS.emergency[level] s. The type answers the attackers: AA against air, anti-armour against vehicles.
 */
export function aiEmergencyWorks(game, civ, defended, vanguard, enemiesNearHome, p) {
  const level = levelOf(civ);
  p.defenseAt = game.time + AI_WORKS.emergency[level];
  if (!defended || !vanguard) return;
  const w = state(game, civ, p);
  const a = bearing(defended, vanguard);
  if (!w.attacks.some((r) => r.site === defended.id && angDiff(r.a, a) < .5)) w.attacks.unshift({ site: defended.id, a: round2(a), t: game.time });
  emergencyStructure(game, civ, w, defended, vanguard, a, level, enemiesNearHome);
  // fb/aitrench: then a trench line, round the structure (dug first, the line took the structure's spot on the axis)
  emergencyTrench(game, civ, w, defended, vanguard, a, p);
}

function emergencyStructure(game, civ, w, defended, vanguard, a, level, enemiesNearHome) {
  const standing = fieldNear(game, civ, defended, 4).length;
  if (standing >= AI_WORKS.emergencyMax[level]) return;
  const air = enemiesNearHome.filter((u) => ACTION_UNITS[u.type].air).length;
  const tracked = enemiesNearHome.some((u) => ACTION_UNITS[u.type].move === 'tracked');
  // the first one is the cheap watchtower of old (unless the attackers call for AA or anti-armour); bunkers come as
  // wallet-funded reinforcements for hard and above
  const types = [];
  if (civ.age > 0 && air >= 2 && !fieldNear(game, civ, defended, 6, (o) => o.type === 'aa_battery').length) types.push('aa_battery');
  if (civ.age > 0 && tracked) types.push('turret');
  if (level >= 2 && standing) types.push('bunker');
  types.push('guard_post');
  const length = Math.max(.1, distance(defended, vanguard));
  const forward = game.lerpPoint(defended, vanguard, Math.min(.85, 3.2 / length));
  for (const type of types) {
    if (ACTION_BUILDINGS[type].tier > civ.age + 1) continue;
    // the first structure by an attacked base comes regardless of the wallet (as before AI works); more need its funds
    if (standing && (ACTION_BUILDINGS[type].cost.materials || 0) > w.wallet) continue;
    for (const side of [0, .9, -.9]) {
      const spot = along(forward, a, 0, side), dry = constructDefense(game, civ, type, spot, true, a), at = dry.reply?.placement;
      if (dry.error || !at || (at.surcharge || 1) > 1) continue;   // never pay the ring-of-influence surcharge in an emergency
      if (blocksVehicleRoad(game, type, at) || onMountain(game, at)) continue;
      if (constructDefense(game, civ, type, { x: at.x, z: at.z }, false, a).error) continue;
      w.wallet = Math.max(0, w.wallet - (at.cost.materials || 0));
      w.spent += at.cost.materials || 0; w.built++;
      w.emergency = (w.emergency || 0) + (at.cost.materials || 0);
      return;
    }
  }
}

/**
 * fb/aitrench (2026-12-24): an attacked base with no trench facing the attack digs a 4-hex fire line across the way in,
 * AI_TRENCH_DIG.out toward the attackers (the defenders man it as it is finished: aiTrenches.manDefence). At most one
 * every AI_TRENCH_DIG.every s per AI, from the works wallet or, when that is empty, the stock above AI_TRENCH_DIG.keep.
 */
export const AI_TRENCH_DIG = { out: 2.6, hexes: 4, every: 75, keep: 250, facing: 3 };
function emergencyTrench(game, civ, w, defended, vanguard, a, p) {
  if (game.time < (p.trenchDigAt || 0) || levelOf(civ) < 1 || beaten(game, p)) return;
  // the sections already there (dug or being dug) within 6 that face the attackers
  let facing = 0;
  for (const f of game.fieldworks.values()) {
    if (f.owner !== civ.id) continue;
    const c = centerOf(f.tile);
    if (distance(c, defended) > 6) continue;
    const dx = dxBetween(c.x, vanguard.x), dz = vanguard.z - c.z;
    if (dx * Math.sin(f.facing) + dz * Math.cos(f.facing) > 0) facing++;
  }
  if (facing >= AI_TRENCH_DIG.facing) return;
  p.trenchDigAt = game.time + AI_TRENCH_DIG.every;
  const length = Math.max(.1, distance(defended, vanguard));
  const c = game.lerpPoint(defended, vanguard, Math.min(.7, AI_TRENCH_DIG.out / length));
  const half = (AI_TRENCH_DIG.hexes - 1) * 1.73 / 2;
  const points = [-1, -.5, 0, .5, 1].map((k, i) => along(c, a, i % 2 ? .5 : 0, k * half));
  const dry = trenchLine(game, civ, points, false, true);
  const n = dry.reply?.trench?.positions?.length || 0;
  if (dry.error || n < 2) return;
  const cost = n * 35;
  if (w.wallet < cost && civ.res.materials - cost < AI_TRENCH_DIG.keep) return;
  const done = trenchLine(game, civ, points, false, false);
  if (done.error || !done.hexes) return;
  const paid = done.hexes * 35;
  w.wallet = Math.max(0, w.wallet - paid); w.spent += paid; w.dug += done.hexes;
  note(game, p, 'Digging in at the attacked base.');
}

/**
 * R20 consolidation (actionAI.consolidate): after a push took its objective, dig a fire line at `at` across the bearing
 * to `toward` (the enemy), and put one armed structure behind it when the wallet allows (anti-armour against armour,
 * else a bunker). Paid from the works wallet like any planned work; one attempt every 12 s, a line every 40 s at most.
 */
export function digConsolidation(game, civ, p, bases, own, at, toward) {
  if (!AI_WORKS.enabled || !p) return 0;
  const w = state(game, civ, p);
  if (game.time < (w.consolidateAt || 0)) return 0;
  w.consolidateAt = game.time + 12;
  const b = budget(game, civ, p, w, bases, own), a = bearing(at, toward);
  const ctx = { tries: 4, builds: 1, strokes: 1 };
  let dug = 0;
  if (trenchNear(game, civ, at, 2.6) < 3) {
    dug = dig(game, civ, w, b, ctx, [at, along(at, a, -1.2), along(at, a, -2.4)], a, Math.max(4, AI_WORKS.trench[Math.max(1, b.level)]), { label: 'Digging a line on the captured ground.' });
    if (dug) w.consolidateAt = game.time + 40;
  }
  if (!fieldNear(game, civ, at, 3.2).length) place(game, civ, w, b, ctx, civ.age >= 1 && w.armor >= 2 ? 'turret' : 'bunker', along(at, a, -1.1), a);
  return dug;
}

/**
 * aimatch (2026-12-22): brace a base for an armoured push seen coming (actionAIRush). The approach counts as an attack axis
 * (the works budget runs as threatened, the axes are recomputed toward it) and as armour (axisMix puts Anti-Armor
 * Emplacements on it); the next works pass runs at once. Paid from the works wallet like any planned work.
 */
export function braceAxis(game, civ, p, site, toward) {
  if (!AI_WORKS.enabled || !site || !toward) return;
  const w = state(game, civ, p), a = round2(bearing(site, toward));
  w.armor = Math.max(w.armor || 0, 3);
  const last = w.attacks.find((r) => r.site === site.id && angDiff(r.a, a) < .5);
  if (last) last.t = game.time;
  else {
    w.attacks.unshift({ site: site.id, a, t: game.time });
    const plan = w.bases[site.id];
    if (plan && !plan.axes.some((x) => angDiff(x.a, a) < .62)) plan.at = -1e9;
  }
  w.next = Math.min(w.next, game.time);
}

export const _test = { angDiff, bearing, along, chokeAlong, frontOf, state };
