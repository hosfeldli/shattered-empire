// Production scheduler (gameplay overhaul W1, rules R1/R2; docs/gameplay-overhaul/PRODUCTION_SCHEDULER.md).
//
// Every producing building has ONE production-capacity budget, in work units per simulation second
// (productionCapacity). Its independent per-unit-type queues share that budget:
//   - b.queues: ordered list of { unit, count, priority (0 low / 1 normal / 2 high), work, paid, reserved,
//     ready, paused, repeat, state }. `count` includes the item in progress; `work` is the progress on it
//     (0 .. ACTION_UNITS[unit].time work units); `paid` is what that item has consumed so far.
//   - runProduction (inside actionBases.productionStep, every 3 ticks) hands the budget out by priority tier,
//     in equal shares within a tier, and re-shares whatever a blocked or saturated queue cannot use. Summed work
//     per interval never exceeds capacity × dt; more queues never mean more throughput.
//   - Cost is consumed in proportion to work (cost × work / total, settled exactly at completion). A queue the
//     stockpile cannot fund advances only as far as it can pay and shows 'resources'.
//   - An item starts only when its command capacity can be reserved (q.reserved, counted by armyCapacity);
//     a finished item waiting for its exit keeps its reservation and is never charged twice.
//   - Losing the building never refunds what was consumed; nothing else was charged. R53 (2026-12-18, user: right-click
//     on the wheel cancels production): a player's own cancel (cancelTrain, clearQueue) refunds what the abandoned item
//     had consumed, so a cancel is a true undo.
import { ACTION_BUILDINGS, ACTION_RESOURCES, ACTION_UNITS, PRODUCTION, trainsAt } from './actionDefinitions.js';
import { stampUnit } from './actionUnitUpgrades.js';
import { itemCapacity } from './droneSwarm.js';
import { blightArmyLimit } from './hordeDefs.js';
import { factoryFactor, portSupply } from './ruinPerks.js';   // fb/ruinperks
//
// 2026-11-20 (Ticket 1 "still missing" / Ticket 3, BASE_MENU_REWORK.md §2): items are produced in the order they were
// queued. b.order lists every queued item's unit type in queue order (the per-type queues keep their counts, payment
// and progress); the scheduler gives the whole budget to the first eligible queue by priority (high, normal, low), then
// by the position of its next item in b.order, and passes what it cannot use to the next. One item at a time: a second
// unit type waits its turn instead of sharing the capacity.

const EPS = 1e-9;
/** Queue states, as sent on the wire (qs[i][4]). 'waiting': eligible, but a higher priority used the whole budget. */
export const QUEUE_STATES = ['producing', 'resources', 'capacity', 'prerequisites', 'exit', 'paused', 'idle', 'waiting'];

/** Work units per simulation second: def.production × site bonus (12% faster) × era level (-15% time per level). */
export function productionCapacity(game, b) {
  const def = ACTION_BUILDINGS[b.type];
  if (!def?.trains || !b.done) return 0;
  const site = game.siteById.get(b.site);
  // ruin perks (fb/ruinperks): industrial works and heavy weapons .85, military barracks .88, coastal airfield .88
  return (def.production ?? 1) / (factoryFactor(site, b.type) * (1 - .15 * ((b.level || 1) - 1)));
}

const zero = () => { const o = {}; for (const k of ACTION_RESOURCES) o[k] = 0; return o; };
const newQueue = (unit, priority = 1) => ({ unit, count: 0, priority, work: 0, paid: zero(), reserved: 0, ready: false, paused: false, repeat: false, state: 'idle' });

/**
 * The building's queues, migrating a pre-overhaul `queue` array (one FIFO of { unit, left, total }, each item paid
 * in full up front) on first access: items group by unit type in first-seen order; the first item of each type keeps
 * its progress and its full payment (it holds its reservation); later items were prepaid but not started, so their
 * cost is returned to the owner (they will now be paid progressively).
 */
export function productionQueues(b, game) {
  if (b.queues) return b.queues;
  b.queues = [];
  if (Array.isArray(b.queue)) {
    const civ = game?.civs?.[b.owner];
    for (const item of b.queue) {
      const def = ACTION_UNITS[item.unit];
      if (!def) continue;
      let q = b.queues.find((x) => x.unit === item.unit);
      if (!q) {
        q = newQueue(item.unit);
        b.queues.push(q);
        q.work = Math.max(0, Math.min(def.time, def.time * (1 - (item.left || 0) / (item.total || def.time))));
        for (const k of ACTION_RESOURCES) q.paid[k] = def.cost[k] || 0;
        q.reserved = itemCapacity(def);
        q.ready = q.work >= def.time;
        q.state = 'producing';
      } else if (civ) for (const k of ACTION_RESOURCES) civ.res[k] += def.cost[k] || 0;
      q.count++;
    }
    if (b.repeat) for (const q of b.queues) q.repeat = q.unit === b.repeat;
  }
  delete b.queue;
  orderOf(b);
  return b.queues;
}

/** The building's production order (unit types, one per queued item), rebuilt from the queues when missing or stale. */
export function orderOf(b) {
  const qs = b.queues || [];
  let total = 0;
  for (const q of qs) total += Math.max(0, q.count);
  if (Array.isArray(b.order) && b.order.length === total) return b.order;
  const order = [];
  for (const q of qs) for (let i = 0; i < q.count; i++) order.push(q.unit);
  b.order = order;
  return order;
}
function dropFromOrder(b, unit, n, fromEnd) {
  const order = orderOf(b);
  for (let k = 0; k < n; k++) {
    const i = fromEnd ? order.lastIndexOf(unit) : order.indexOf(unit);
    if (i < 0) break;
    order.splice(i, 1);
  }
}

/** Migrates every building of a restored save (persist.restoreGame). Idempotent. */
export function migrateProduction(game) {
  for (const b of game.buildings.values()) productionQueues(b, game);
}

export const queuedCount = (b) => { let n = 0; for (const q of b.queues || []) n += q.count; return n; };
const started = (q) => q.ready || q.work > 0 || q.reserved > 0;

/** Seconds of queued work left at the building's current capacity (for spreading batch orders). */
function backlog(game, b) {
  let work = 0;
  for (const q of productionQueues(b, game)) work += q.count * ACTION_UNITS[q.unit].time - q.work;
  return work / Math.max(EPS, productionCapacity(game, b));
}

export const NO_ARMY_LIMIT = 99999;
const ERA_ARMY_LIMIT = [140, 220, 300];
/**
 * Late-game supply growth (2026-12-19, user: "over time the troop caps should increase past 300 to speed up the late
 * game"). From SUPPLY_GROWTH.start every civ's army limit rises by `step` every `every` s, up to +`bonus`: Tier III
 * goes 300 -> 330 at minute 20 ... 480 at minute 35 and 540 at minute 41 (earlier tiers rise by the same amount). The
 * whole match's limit is held to `budget` capacity units over all players (8 players: at most 500 each), which keeps a
 * full 4v4 at ~1,700-2,300 units in the field (worst case all one-capacity drones: 4,000), inside the 8,000-unit scale
 * target. The bonus is the same for everyone at a given time, so it never favours a side; it only lets the late
 * armies grow so pushes can break bases.
 */
export const SUPPLY_GROWTH = { start: 1200, every: 180, step: 30, bonus: 240, budget: 4000, income: .08 };
/**
 * War production: each supply raise also adds SUPPLY_GROWTH.income to every civ's income (materials and energy), so the
 * bigger late armies can be paid for and lost armies are rebuilt sooner (AI matches showed armies of 30-60 units, far
 * below the old 300 limit: income, not the limit, held the late game back). Same for everyone at a given time.
 */
export const warProduction = (game) => 1 + SUPPLY_GROWTH.income * Math.round(supplyBonus(game) / SUPPLY_GROWTH.step);
const playersOf = (game) => { let n = 0; for (const c of game.civs) if (!c.horde) n++; return Math.max(1, n); };
/** The supply bonus at a game time (0 before SUPPLY_GROWTH.start), and the most a civ's limit may reach in this match. */
export function supplyBonus(game, time = game.time) {
  const g = SUPPLY_GROWTH;
  return time < g.start ? 0 : Math.min(g.bonus, g.step * (1 + Math.floor((time - g.start) / g.every)));
}
function supplyMax(game) { return Math.min(ERA_ARMY_LIMIT[2] + SUPPLY_GROWTH.bonus, Math.floor(SUPPLY_GROWTH.budget / playersOf(game) / 10) * 10); }
/** A civ's army limit at a game time (era limit + the supply bonus, within the match's maximum and the lobby limit). */
export function eraLimit(game, civ, time = game.time) {
  const base = ERA_ARMY_LIMIT[Math.max(0, Math.min(2, civ.age))];
  // fb/ruinperks: + the coastal cities' port supply (ruinPerks.portSupply; still within the lobby limit)
  return Math.min(game.armyLimit, Math.max(base, Math.min(supplyMax(game), base + supplyBonus(game, time))) + portSupply(game, civ));
}
/** The next supply raise for a civ: { at (game s), limit }, or null when the limit no longer grows. */
export function nextSupply(game, civ) {
  const g = SUPPLY_GROWTH, now = eraLimit(game, civ);
  const at = game.time < g.start ? g.start : g.start + g.every * (1 + Math.floor((game.time - g.start) / g.every));
  const limit = eraLimit(game, civ, at);
  return limit > now ? { at, limit } : null;
}
/**
 * Every 10 ticks (ActionGame's victory step): when the supply bonus has stepped up, each living player is told its new
 * limit ("Supply limit raised to N."). game.supplyStage remembers the step announced (a restored save re-reads it
 * silently).
 */
export function supplyStep(game) {
  if (game.scenario === 'horde' && game.horde) return;
  const stage = supplyBonus(game);
  if (game.supplyStage === undefined) { game.supplyStage = stage; return; }
  if (stage <= game.supplyStage) return;
  game.supplyStage = stage;
  for (const c of game.civs) {
    if (!c.alive || c.horde || !c.human) continue;
    const next = nextSupply(game, c);
    const war = Math.round((warProduction(game) - 1) * 100);
    game.notify(c.id, `Supply limit raised to ${eraLimit(game, c)}${war > 0 ? `, war production +${war}%` : ''}.${next ? ` Next raise to ${next.limit} at minute ${Math.round(next.at / 60)}.` : ''}`, { kind: 'supply', level: 'minor' });
  }
}
// 2026-12-14 (blight round 2): the AI's own army size in a no-limit Blight match. Players stay unlimited; an AI that kept
// training without end grew armies that drove the long sims' tick p99 to 30-67 ms (docs/blight/HORDE_PACKS.md §4).
const AI_HORDE_ARMY = [170, 260, 360];
/** The army size an AI plans to (capacity units): its era's Blight size in a no-limit match, else the normal limit. */
export function aiArmyLimit(game, civ, cap = armyCapacity(game, civ)) {
  return cap.unlimited ? AI_HORDE_ARMY[Math.max(0, Math.min(2, civ.age))] : cap.limit;   // (Blight matches have a limit again: blightcore)
}

export function armyCapacity(game, civ) {
  let used = 0, reserved = 0, pending = 0;
  // base engineers are free (R46: by type as well, so an engineer that lost its auto flag never counts either)
  for (const u of game.units.values()) if (u.owner === civ.id && !u.auto && !ACTION_UNITS[u.type].auto) used += ACTION_UNITS[u.type].capacity;
  for (const b of game.buildings.values()) {
    if (b.owner !== civ.id || !b.done) continue;
    for (const q of productionQueues(b, game)) {
      reserved += q.reserved;
      pending += (q.count - (q.reserved ? 1 : 0)) * itemCapacity(ACTION_UNITS[q.unit]);   // R31: a flight of drones
    }
  }
  // Era capacities sized for large combined-arms battles.
  // Against the Blight (objective 'horde'): the Blight army limit (blightcore 2026-12-22, hordeDefs.blightArmyLimit: by era,
  // tier and players; 2026-12-14 to 0.12.0 there was none and mass alone won). It does not grow late (the Blight's own
  // pressure does). An Outbreak (the Blight as a third party in a normal match) keeps the normal limits.
  if (game.scenario === 'horde' && game.horde) {
    const h = game.horde;
    // blightally (2026-12-22): a fallen teammate's army share passes to its heirs (hordeAllies.hordeHandover: h.bequest.cap)
    const share = 1 + (h.bequest?.[civ.id]?.cap || 0), base = blightArmyLimit(civ.age, h.diff, h.squad || playersOf(game));
    const limit = share > 1 ? Math.round(base * share / 10) * 10 : base;
    return { used, queued: reserved + pending, reserved, pending, limit, blight: true, ...(limit > base && { inherited: limit - base }) };
  }
  // 2026-12-19: the limit grows late in the match (SUPPLY_GROWTH); next: the coming raise, for the HUD's breakdown
  const next = nextSupply(game, civ);
  // queued: everything in the pipeline (reserved + not yet started), for the HUD; only `reserved` is held.
  return { used, queued: reserved + pending, reserved, pending, limit: eraLimit(game, civ), ...(next && { nextAt: next.at, nextLimit: next.limit }) };
}

const validPriority = (p) => Number.isInteger(p) && p >= 0 && p <= 2;

/**
 * Command train / batchTrain: add `count` of `type` to the type's queue at each building (perBuilding) or spread
 * over the buildings by earliest finish. Never refused for resources or command capacity: those only hold the
 * queue (states 'resources' / 'capacity'). Each building holds at most PRODUCTION.maxQueued items.
 */
export function train(game, civ, ids, type, count, perBuilding = false, priority) {
  const def = Object.hasOwn(ACTION_UNITS, type) ? ACTION_UNITS[type] : null;
  if (!def || def.auto || !Array.isArray(ids) || !Number.isInteger(count) || count < 1 || count > 40) return { error: 'Choose a unit and training quantity.' };
  if (priority != null && !validPriority(priority)) return { error: 'Choose a priority: 0 low, 1 normal or 2 high.' };
  const buildings = [...new Set(ids.slice(0, 40))].map((id) => game.buildings.get(id)).filter((b) =>
    b?.owner === civ.id && b.done && trainsAt(b, type) && civ.age + 1 >= def.tier);
  if (!buildings.length) return { error: 'Select an operational facility at the required tier.' };
  const max = PRODUCTION.maxQueued, ready = new Map(buildings.map((b) => [b.id, backlog(game, b)]));
  let queued = 0, reason = '';
  for (let i = 0; i < (perBuilding ? count * buildings.length : count); i++) {
    const b = perBuilding ? buildings[i % buildings.length] :
      buildings.filter((b) => queuedCount(b) < max).sort((a, b) => ready.get(a.id) - ready.get(b.id) || a.id - b.id)[0];
    if (!b || queuedCount(b) >= max) { reason = 'Production queue full.'; if (perBuilding) continue; break; }
    const qs = productionQueues(b, game), order = orderOf(b);
    let q = qs.find((x) => x.unit === type);
    if (!q) qs.push(q = newQueue(type, priority ?? 1));
    else if (priority != null) q.priority = priority;
    q.count++;
    order.push(type);
    if (q.state === 'idle') q.state = 'waiting';
    ready.set(b.id, ready.get(b.id) + def.time / Math.max(EPS, productionCapacity(game, b)));
    queued++;
  }
  if (!queued) return { error: reason || 'Nothing was queued.' };
  // advisory only: the queue waits for these instead of refusing
  const cap = armyCapacity(game, civ), short = [];
  if (!ACTION_RESOURCES.every((k) => civ.res[k] > 0 || !(def.cost[k] > 0))) short.push('resources');
  if (cap.limit - cap.used - cap.reserved < itemCapacity(def)) short.push('capacity');
  return { reply: { t: 'ack', training: { queued, reason, ...(short.length && { waiting: short }) } } };
}

/** Abandons the item in progress: what it consumed is lost (never refunded); its reservation is released. */
function abandon(q, lost) {
  for (const k of ACTION_RESOURCES) { lost[k] += q.paid[k]; q.paid[k] = 0; }
  q.work = 0; q.reserved = 0; q.ready = false;
}

function removeEmpty(b) {
  const qs = b.queues;
  let n = 0;
  for (const q of qs) if (q.count > 0) qs[n++] = q; else if (b.repeat === q.unit) b.repeat = null;
  qs.length = n;
  if (b.order) b.order = b.order.filter((u) => qs.some((q) => q.unit === u));
  orderOf(b);
}

/** R53: gives a player-cancelled item's consumed resources back to its owner; returns them (the reply's `refunded`). */
function refund(civ, spent) {
  for (const k of ACTION_RESOURCES) if (spent[k] > 0) civ.res[k] = (civ.res[k] || 0) + spent[k];
  return spent;
}

/**
 * Command cancelTrain { id, type, count | all }: removes not-yet-started items first (never charged), then the
 * item in progress (R53: what it consumed is refunded). Replies with the count cancelled, what was refunded and
 * `lost` (now always zero, kept for older clients).
 */
export function cancelProduction(game, civ, id, type, count = 1) {
  const b = game.buildings.get(id);
  const q = b?.owner === civ.id ? productionQueues(b, game).find((x) => x.unit === type) : null;
  if (!q) return { error: 'That unit is not queued at this facility.' };
  let n = count === 'all' ? q.count : count;
  if (!Number.isInteger(n) || n < 1) return { error: 'Choose how many to cancel.' };
  n = Math.min(n, q.count);
  const lost = zero(), idle = q.count - (started(q) ? 1 : 0), take = Math.min(n, idle);
  dropFromOrder(b, type, take, true);   // the latest queued go first (before the count changes: orderOf checks it)
  q.count -= take;
  if (n > take) { abandon(q, lost); dropFromOrder(b, type, 1, false); q.count--; }
  if (q.count <= 0) removeEmpty(b);
  return { reply: { t: 'ack', cancelled: { count: n, refunded: refund(civ, lost), lost: zero() } } };
}

/** Legacy cancelTrain { id, index }: the index into the flattened legacy `q` list picks the unit type; one is cancelled. */
export function cancelTraining(game, civ, id, index) {
  const b = game.buildings.get(id);
  if (b?.owner !== civ.id || !Number.isInteger(index) || index < 0) return { error: 'That queue entry is no longer available.' };
  for (const q of productionQueues(b, game)) {
    if (index < q.count) return cancelProduction(game, civ, id, q.unit, 1);
    index -= q.count;
  }
  return { error: 'That queue entry is no longer available.' };
}

/** Drops every queue of a building (clearQueue, or a building lost / captured): consumed resources are lost. */
export function dropProduction(b) {
  const lost = zero();
  for (const q of b.queues || []) abandon(q, lost);
  if (b.queues) b.queues.length = 0;
  b.order = [];
  b.repeat = null;
  return lost;
}

export function clearQueue(game, civ, id) {
  const b = game.buildings.get(id);
  if (b?.owner !== civ.id || !b.done) return { error: 'Select one of your production facilities.' };
  productionQueues(b, game);
  return { reply: { t: 'ack', cancelled: { refunded: refund(civ, dropProduction(b)), lost: zero() } } };   // R53: refunded
}

function findQueue(game, civ, id, type) {
  const b = game.buildings.get(id);
  return b?.owner === civ.id ? productionQueues(b, game).find((x) => x.unit === type) : null;
}

/** Command setPriority { id, type, priority }: 0 low, 1 normal, 2 high. */
export function setPriority(game, civ, id, type, priority) {
  if (!validPriority(priority)) return { error: 'Choose a priority: 0 low, 1 normal or 2 high.' };
  const q = findQueue(game, civ, id, type);
  if (!q) return { error: 'That unit is not queued at this facility.' };
  q.priority = priority;
  return {};
}

/** Command pauseTrain { id, type, on }: a paused queue gets no capacity; an unstarted item gives its reservation back. */
export function pauseProduction(game, civ, id, type, on) {
  const q = findQueue(game, civ, id, type);
  if (!q) return { error: 'That unit is not queued at this facility.' };
  q.paused = !!on;
  if (q.paused && !q.ready && q.work === 0) q.reserved = 0;
  return {};
}

/** Command repeat { id, unit|null }: that type's queue keeps one item queued forever (created when missing). */
export function setRepeat(game, civ, id, unit) {
  const b = game.buildings.get(id), def = unit != null ? ACTION_UNITS[unit] : null;
  if (b?.owner !== civ.id || !b.done || unit != null && (!def || def.auto || !trainsAt(b, unit)))
    return { error: 'Select a valid production facility and unit.' };
  const qs = productionQueues(b, game);
  b.repeat = unit || null;
  for (const q of qs) q.repeat = q.unit === b.repeat;
  if (b.repeat && !qs.some((q) => q.unit === b.repeat)) {
    if (queuedCount(b) >= PRODUCTION.maxQueued) return { error: 'Production queue full.' };
    const q = newQueue(b.repeat); q.count = 1; q.repeat = true; q.state = 'waiting'; qs.push(q);
    orderOf(b).push(b.repeat);
  }
  return {};
}

// ---- scheduler -------------------------------------------------------------------------------------------

// Command capacity still free per civ during one productionStep, computed on first need and decremented as
// reservations are made, so two buildings can never claim the same capacity. Cleared by beginProduction.
const freeCapacity = new Map();
const active = [];   // scratch list of a tier's eligible queues (no per-step allocation)
let delivered = false;   // set by advance when the item it finished left the building
export function beginProduction() { freeCapacity.clear(); }

function reserve(game, civ, need) {
  let free = freeCapacity.get(civ.id);
  if (free === undefined) { const c = armyCapacity(game, civ); free = c.limit - c.used - c.reserved; }
  if (free < need) { freeCapacity.set(civ.id, free); return false; }
  freeCapacity.set(civ.id, free - need);
  return true;
}

/** Hands a finished item to the battlefield. False (exit blocked) keeps it, paid and reserved, for a retry. */
function deliver(game, civ, b, q) {
  const u = game.spawn(civ, q.unit, b, 1.2, true);   // at the facility's door (actionGame.spawn)
  if (!u) { q.state = 'exit'; b.state = 'exit blocked'; return false; }
  b.state = 'operational';
  q.ready = false; q.work = 0; q.reserved = 0;
  for (const k of ACTION_RESOURCES) q.paid[k] = 0;
  dropFromOrder(b, q.unit, 1, false);
  if (!(q.repeat && q.count === 1)) q.count--;
  else orderOf(b).push(q.unit);   // repeat: the item queues again at the back
  stampUnit(game, u, b);   // its building's upgrades and veterancy (BASE_MENU_REWORK.md)
  q.state = q.count > 0 ? 'waiting' : 'idle';
  game.reinforce(b, u);
  game.emerge(b, u);
  // R31: a flight of one-way drones leaves together (def.batch; the item paid and reserved for the whole flight)
  for (let k = (ACTION_UNITS[q.unit].batch || 1) - 1; k > 0; k--) {
    const v = game.spawn(civ, q.unit, b, 1.2, true);
    if (!v) break;
    stampUnit(game, v, b); game.reinforce(b, v); game.emerge(b, v);
  }
  return true;
}

/** Classifies a queue: true when it may receive capacity this interval (state 'waiting' until it does). */
function eligible(civ, b, q) {
  const def = ACTION_UNITS[q.unit];
  let blocked = q.count <= 0 ? 'idle' : q.ready ? 'exit' : q.paused ? 'paused' :
    !def || !trainsAt(b, q.unit) || civ.age + 1 < def.tier ? 'prerequisites' : null;
  if (!blocked) { q.state = 'waiting'; return true; }
  if (blocked !== 'exit' && q.work === 0) q.reserved = 0;   // an unstarted item holds no capacity while blocked
  q.state = blocked;
  return false;
}

/** Advances one queue by up to `share` work units; returns the work done (paid for in proportion). */
function advance(game, civ, b, q, share) {
  if (q.ready || q.count <= 0) return 0;
  const def = ACTION_UNITS[q.unit], total = def.time, cost = def.cost;
  // the work the stockpile can still fund (what this item already paid counts towards it)
  let w = Math.min(share, total - q.work);
  const want = w;
  for (const k of ACTION_RESOURCES) {
    const c = cost[k] || 0;
    if (c > 0) w = Math.min(w, total * Math.min(1, (q.paid[k] + Math.max(0, civ.res[k])) / c) - q.work);
  }
  if (w <= EPS) { q.state = 'resources'; return 0; }
  if (!q.reserved) {
    if (!reserve(game, civ, itemCapacity(def))) { q.state = 'capacity'; return 0; }
    q.reserved = itemCapacity(def);
  }
  q.work += w;
  const done = q.work >= total - 1e-7;
  if (done) q.work = total;
  for (const k of ACTION_RESOURCES) {
    const c = cost[k] || 0, target = done ? c : c * q.work / total, charge = target - q.paid[k];
    if (charge > 0) { civ.res[k] -= charge; q.paid[k] = target; if (civ.res[k] < 0) civ.res[k] = 0; }   // float dust only
  }
  q.state = w < want - EPS ? 'resources' : 'producing';
  if (done) { q.ready = true; delivered = deliver(game, civ, b, q); if (delivered && q.count > 0) q.state = 'producing'; }
  return w;
}

/**
 * One scheduler interval for a producing building: retries blocked exits, then shares capacity × dt over the
 * eligible queues by priority tier (2, 1, 0), equal shares within a tier, re-sharing what a queue cannot use.
 * O(queues²) in the worst case with at most one queue per trainable unit type; no allocation. Returns the work done.
 */
export function runProduction(game, civ, b, dt) {
  const qs = b.queues || productionQueues(b, game);
  if (!qs.length) return 0;
  for (const q of qs) if (q.ready && q.count > 0) deliver(game, civ, b, q);
  let budget = productionCapacity(game, b) * dt, spent = 0;
  // 2026-11-20: in the order queued. The eligible queues, by priority (high first), then by where their next item stands
  // in b.order; the head takes the whole budget, and a queue that cannot use it (short of resources or capacity, an
  // exit blocked) drops out and the next one in order gets the rest. One that finished an item is placed again by its
  // next item's position (another unit type queued in between now goes first).
  const order = orderOf(b);
  active.length = 0;
  for (const q of qs) if (eligible(civ, b, q)) active.push(q);
  for (let round = 0; round < 64 && budget > EPS && active.length; round++) {
    let best = -1, bestKey = Infinity;
    for (let i = 0; i < active.length; i++) {
      const q = active[i], at = order.indexOf(q.unit), key = (2 - q.priority) * 1e6 + (at < 0 ? 9e5 : at);
      if (key < bestKey) { bestKey = key; best = i; }
    }
    const q = active[best];
    delivered = false;
    const w = advance(game, civ, b, q, budget);
    budget -= w; spent += w;
    if (!((w >= budget + w - EPS || delivered) && !q.ready && q.count > 0)) active.splice(best, 1);
    else if (!delivered) break;   // it used the whole budget
  }
  // queues still waiting their turn read 'waiting' (eligible set it); the head reads its own state
  active.length = 0;
  if (qs.some((q) => q.count <= 0)) removeEmpty(b);
  return spent;
}

/**
 * Wire fields of a producing building (econSnapshot, own buildings only):
 *   qs:  [[unit, count, priority, progressPct, state, repeat 0|1], ...] in queue order
 *   cap: production capacity, work units per second
 *   q / tr: the legacy flattened list [[unit, secondsLeft], ...] and the first queue's progress %, for older clients
 */
export function productionWire(game, b) {
  const qs = productionQueues(b, game), cap = productionCapacity(game, b), rate = Math.max(EPS, cap);
  const r1 = (n) => Math.round(n * 10) / 10;
  const legacy = [];
  for (const q of qs) {
    const time = ACTION_UNITS[q.unit].time;
    for (let i = 0; i < q.count; i++) legacy.push([q.unit, Math.ceil((i ? time : time - q.work) / rate)]);
  }
  const first = qs[0];
  return {
    q: legacy, tr: first ? r1(first.work / ACTION_UNITS[first.unit].time * 100) : 0,
    qs: qs.map((q) => [q.unit, q.count, q.priority, r1(q.work / ACTION_UNITS[q.unit].time * 100), q.state, q.repeat ? 1 : 0]),
    cap: Math.round(cap * 1000) / 1000,
  };
}

/** Resources a civ's queued items will still consume ({ materials, energy }): count × cost − what is already paid. */
export function productionCommitment(game, civ) {
  const owed = zero();
  for (const b of game.buildings.values()) {
    if (b.owner !== civ.id || !b.queues?.length) continue;
    for (const q of b.queues) {
      const cost = ACTION_UNITS[q.unit].cost;
      for (const k of ACTION_RESOURCES) owed[k] += q.count * (cost[k] || 0) - q.paid[k];
    }
  }
  return owed;
}
