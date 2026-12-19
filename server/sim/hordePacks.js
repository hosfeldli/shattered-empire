// BLIGHT packs (2026-12-14 horde rework: docs/balance/BLIGHT_HORDE.md, contract docs/blight/HORDE_PACKS.md).
//
// A swarm creature unit (CREATURES[type].pack) stands for n bodies of one kind: u.n bodies of u.bh health each, the
// one taking hits wounded: u.hp = (n - 1) x bh + front, so n = ceil(hp / bh). The server moves, targets and damages
// the pack; each client draws its bodies (the wire's men field carries n). This module holds the pack rules:
//   - taking damage: bodies die one at a time, overkill carries over, a hit kills at most its weapon's limit (packHit);
//     an area blast kills the share of the pack inside it; every body killed pays the kill bounty and scores (hordeHit);
//   - contact damage: only the bodies that fit round the target strike (packStrikers);
//   - merge (same kind within half a hex, total within the pack size), split (over the size, or blocked on one side);
//   - wall piles and climbing (crawlers at a sandbag wall), broodsac bursts, tank trample, burning ground, wire.
// Body conservation: merges, splits, climbs and bursts move whole bodies between packs (the tests count them).
// Determinism: no randomness at all (ids, ticks and positions only); fixed iteration orders (h.live insertion order).
// Cost: runs inside the creatures' loop on per-pack cadences (merge / split every 10 ticks, trample and fire every 5,
// staggered by id); scratch arrays reused; the deferred operations (new packs) are rare events.

import { DT, N } from './constants.js';
import { NB } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { emit } from './combat.js';
import { WEAPONS } from './weapons.js';
import { CREATURES, HORDE, killScore, packRadius, scoreMultiplier } from './hordeDefs.js';

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const EPS = 1e-6;
const MERGE_DIST = .87;          // half a hex (world units): packs this close (plus their spread) may merge
const SPLIT_BLOCKED = 12;        // ticks blocked before a big pack splits a half off sideways
const SPLIT_MIN = 16;            // bodies a pack needs before it splits when blocked
const TRAMPLE_PER = 4;           // bodies a moving tracked hull crushes per half second (8 a second)
const TRAMPLE_SLOW = 20;         // a pack of this many bodies or more slows the hull that drives into it
const TRAMPLE_PACE = .6;
const FIRE_KILLS = 3;            // bodies burning ground kills per half second in a pack standing in it
const WIRE_PACE = .5;            // packs cross wire at half speed
const WIRE_WEAR = 1;             // damage a pack does to the wire it crosses, per half second
// bodies that reach one target: around an infantry squad, a vehicle, a structure's edge; a spitter pack all spit
const SLOTS = { infantry: 6, vehicle: 10, building: 12, ranged: 12 };

/** Bodies left in a pack (its hp over the body health, rounded up). */
export const bodiesOf = (u) => (u.hp > 0 ? Math.max(1, Math.ceil(u.hp / u.bh - EPS)) : 0);
/** The wounded body's health. */
const frontOf = (u, n) => u.hp - (n - 1) * u.bh;

/** The largest pack size now: x2 when the live packs near the entity budget, x3 at it. */
export function packScale(h) {
  return h.packs >= HORDE.packCap ? 3 : h.packs >= HORDE.packCap * HORDE.packGrow ? 2 : 1;
}
export const packMaxOf = (h, type) => CREATURES[type].pack.max * packScale(h);

/** Sets a pack's bodies to n (its health and footprint follow). hp must already be consistent with n. */
function resize(u, n) {
  u.n = n;
  u.maxHp = r2(Math.max(u.hp, n * u.bh));
  u.radius = packRadius(u.type, n);
}

/** Bodies of the pack that strike its target at once (the rest of the pack is round the others). */
export function packStrikers(u, target, ranged) {
  const n = u.n;
  if (ranged) return Math.min(n, SLOTS.ranged);
  if (!target.isUnit) return Math.min(n, SLOTS.building);
  const mv = ACTION_UNITS[target.type]?.move;
  return Math.min(n, mv === 'tracked' || mv === 'wheeled' ? SLOTS.vehicle : SLOTS.infantry);
}

// ------------------------------------------------------------------ taking damage

/**
 * Most bodies one hit may kill. A blast kills every body in its lethal core (60 % of the radius) and half of those in
 * its outer ring, as shares of the pack's footprint; a hitscan burst its rounds (rifles 3, machine guns 6, the coax 4);
 * a direct-fire round without a blast a couple; flames 5.
 */
export function packKillCap(u, weapon, blast) {
  const n = u.n;
  if (blast > 0) {
    const R = Math.max(u.radius, .05), core = Math.min(1, (blast * .6 / R) ** 2), outer = Math.min(1, (blast / R) ** 2) - core;
    return Math.max(1, Math.min(n, Math.ceil(n * (core + outer * .5) - 1e-9)));
  }
  const w = WEAPONS[weapon];
  if (!w) return n;
  // a Mire knot (mire.js): the thicker the mass, the more one burst kills (no round misses a body in a packed slick)
  const thick = u.thick > 1 ? u.thick : 1;
  if (w.packKills) return Math.ceil(w.packKills * thick);
  if (w.mode === 'hitscan') return Math.ceil(Math.max(1, w.burst || 1) * thick);
  return Math.ceil(Math.max(1, Math.round((w.he || 0) * 5)) * thick);
}

/**
 * The health a hit of `damage` takes off a pack (actionCombat.damageActionTarget, before it lowers hp): a volley's
 * damage goes body by body (the wounded one first), at most the kill cap of bodies; past the cap the rest is wasted.
 * A blast hits every body in it with the full damage: the capped share die if the damage kills a body, else the
 * wounded body takes it. Never more than the pack's health.
 */
export function packHit(u, weapon, damage, blast) {
  const n = u.n > 0 ? u.n : bodiesOf(u);
  if (n <= 0 || damage <= 0) return 0;
  const cap = packKillCap(u, weapon, blast), front = frontOf(u, n), bh = u.bh;
  if (blast > 0) {
    if (damage < front - .01) return damage;
    if (damage < bh - .01) return front;   // it kills the wounded body only
    const k = Math.min(n, cap);
    return k >= n ? u.hp : front + (k - 1) * bh;
  }
  let left = damage, kills = 0, next = front, loss = 0;
  while (kills < n && left >= next - .01) {
    if (kills >= cap) { left = 0; break; }
    left -= next; loss += next; kills++; next = bh;
  }
  if (kills >= cap) left = 0;
  if (kills >= n) return u.hp;
  return Math.min(u.hp - .01, loss + Math.max(0, left));
}

/**
 * After a creature lost health (actionCombat.damageActionTarget, any weapon): the bodies it lost are counted, scored and
 * paid for (the kill bounty to whoever made the kill), broodsac bodies burst, and the pack's footprint shrinks.
 * `died`: the caller handles the unit's own death (it counts one kill for the source's civ already).
 */
export function hordeHit(game, u, source) {
  const h = game.horde;
  if (!h || u.owner !== h.civ) return;
  const c = CREATURES[u.type];
  if (!c || !u.n) return;
  const left = c.pack ? bodiesOf(u) : u.hp > 0 ? 1 : 0;
  const k = u.n - left;
  if (k <= 0) { if (c.pack) u.hp = r3(u.hp); return; }
  if (c.pack) { u.hp = left ? r3(u.hp) : 0; u.n = left; if (left && u.type !== 'blight_mire') u.radius = packRadius(u.type, left); }   // a Mire knot keeps its block's footprint
  else u.n = 0;
  credit(game, h, u, k, source ? source.owner : -1, u.hp <= 0);
  if (u.type === 'blight_broodsac') h.broods.push([r3(u.x), r3(u.z), k * c.brood, u.id, u.wave || 0]);
}

const MIRE_KILL = { type: 'blight_mire' };
/** k Mire creatures killed in the field (mire.js: fire, blasts, trample) by owner (-1: nobody): score, stats, bounty. */
export function creditKills(game, h, k, owner) { credit(game, h, MIRE_KILL, k, owner, false); }

const WORM_KILL = { type: 'blight_worm' };
/** The Worm (mireWorm.js) killed under the ground by `owner` (-1: nobody): one boss kill. */
export function creditWorm(game, h, owner) { credit(game, h, WORM_KILL, 1, owner, false); }

/** A unit wading through the Mire or swallowed by it moves at the trample pace until it is clear (slowedStep). */
export function slowUnit(h, v) {
  if (v.paceMul !== TRAMPLE_PACE) v.paceMul = TRAMPLE_PACE;
  if (!h.slowNow.includes(v.id)) h.slowNow.push(v.id);
}

/** Kills k bodies of a pack outright (trample, burning ground): its health falls by whole bodies (the wounded one first). */
export function killBodies(game, h, u, k, owner) {
  const n = u.n;
  k = Math.min(k, n);
  if (k <= 0 || u.hp <= 0) return 0;
  u.hp = k >= n ? 0 : r3(u.hp - frontOf(u, n) - (k - 1) * u.bh);
  u.n = n - k;
  if (u.n) u.radius = packRadius(u.type, u.n);
  u.lastCombat = game.time;
  credit(game, h, u, k, owner, false);
  if (u.type === 'blight_broodsac') h.broods.push([r3(u.x), r3(u.z), k * CREATURES[u.type].brood, u.id, u.wave || 0]);
  return k;
}

/** Score, statistics and the kill bounty for k bodies (or one special) of u killed by `owner` (-1: nobody). */
function credit(game, h, u, k, owner, died) {
  h.stats.killed += k;
  h.stats.kills[u.type] = (h.stats.kills[u.type] || 0) + k;
  h.stats.score += Math.round(killScore(u.type) * k * scoreMultiplier(h.diff));
  if (u.type === 'blight_colossus' || u.type === 'blight_worm') h.stats.bosses++;
  const civ = owner >= 0 ? game.civs[owner] : null;
  if (!civ || civ.horde) return;
  const B = HORDE.bounty, c = CREATURES[u.type];
  const pay = c.pack ? (c.bounty ?? B.body) * k : c.role === 'boss' ? B.boss : B.special;   // the Mire: c.bounty a creature
  civ.res.materials = r2(civ.res.materials + pay);
  h.stats.bounty = r2((h.stats.bounty || 0) + pay);
  // a kill is a body (Versus spite, end-of-match stats); the caller counts one for a unit that died
  civ.kills = (civ.kills || 0) + k - (died ? 1 : 0);
}

// ------------------------------------------------------------------ spawning packs

/** Sets the pack fields of a new creature (horde.js spawnCreature): n bodies of bh health. */
export function formPack(u, n, bh) {
  u.bh = bh;
  u.hp = r2(n * bh);
  resize(u, n);
}

/**
 * Pending pack operations of this tick (new packs from splits, climbs and bursts; merges), applied after the creatures'
 * loop (horde.js packOps) so the loop never adds to h.live while it walks it. Plain records [op, ...]; rare events.
 */
const OPS = [];
export const pendingOps = OPS;

// ------------------------------------------------------------------ merge and split (per pack, every 10 ticks)

const NEAR = [];

/** Merge with a pack of the same kind nearby, or split when over the size or blocked on one side. */
export function packShape(game, h, u, time) {
  if ((game.tickN + u.id) % 10 !== 0 || u.abKind || u.hp <= 0) return;
  const max = packMaxOf(h, u.type);
  if (u.n > max) { split(game, h, u, u.n - Math.floor(u.n / 2), 0); return; }
  if (u.blocked >= SPLIT_BLOCKED && u.n >= SPLIT_MIN && !u.pile) { split(game, h, u, Math.floor(u.n / 2), 1); u.blocked = 0; return; }
  if (u.n >= max || u.pile) return;
  const near = game.movers.query(u.x, u.z, MERGE_DIST + u.radius, NEAR);
  let best = null;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v === u || v.owner !== u.owner || v.type !== u.type || v.hp <= 0 || v.abKind || v.pile || v.bh !== u.bh || !v.n) continue;
    if (u.n + v.n > max) continue;
    const dx = dxBetween(u.x, v.x), dz = v.z - u.z;
    if (dx * dx + dz * dz > (MERGE_DIST + (u.radius + v.radius) * .5) ** 2) continue;
    if (!best || v.n > best.n || v.n === best.n && v.id < best.id) best = v;
  }
  if (!best) return;
  // the bigger pack (ties: the older) takes the other in
  const keep = best.n > u.n || best.n === u.n && best.id < u.id ? best : u, gone = keep === u ? best : u;
  mergeInto(game, h, keep, gone);
  void time;
}

/** Whole bodies of `gone` join `keep`: the bodies add up; the two wounded bodies become the weaker one (no body lost). */
export function mergeInto(game, h, keep, gone) {
  const n = keep.n + gone.n, f1 = frontOf(keep, keep.n), f2 = frontOf(gone, gone.n);
  keep.hp = r3((n - 1) * keep.bh + Math.min(f1, f2));
  resize(keep, n);
  if (gone.frenzyUntil > keep.frenzyUntil) keep.frenzyUntil = gone.frenzyUntil;
  emit(game, { k: 'horde', o: 'merge', a: gone.tile, b: keep.tile, s: gone.id, t: keep.id, d: gone.n, ax: r3(gone.x), az: r3(gone.z), bx: r3(keep.x), bz: r3(keep.z) });
  removePack(gone);
}

/** Takes a pack out of play without a kill (merged, climbed over, split away): horde.js noteDeaths drops it. */
export function removePack(u) {
  u.hp = 0; u.n = 0; u.burst = 1;
  u.vx = u.vz = u.speed = 0;
}

/** Splits k bodies off u into a new pack beside it (side: 0 behind, 1 sideways round an obstacle). */
function split(game, h, u, k, side) {
  if (k <= 0 || k >= u.n) return;
  const n = u.n - k, front = frontOf(u, u.n);
  // the wounded body stays; k full bodies leave
  u.hp = r3((n - 1) * u.bh + front);
  resize(u, n);
  const hl = Math.hypot(u.vx, u.vz), hx = hl > .01 ? u.vx / hl : Math.sin(u.yaw), hz = hl > .01 ? u.vz / hl : Math.cos(u.yaw);
  const s = (u.id & 1) ? 1 : -1, off = u.radius + packRadius(u.type, k);
  const x = side ? u.x + hz * s * off : u.x - hx * off * .8, z = side ? u.z - hx * s * off : u.z - hz * off * .8;
  OPS.push(['split', u.id, k, wrapX(x), z]);
}

// ------------------------------------------------------------------ wall piles and climbing

/**
 * A crawler pack blocked against a sandbag wall: its bodies pile up against it (6 a second) and once the pile is
 * `climb.pile` high they go over at `climb.rate` a second into a pack on the far side (the landing point lx, lz).
 * Returns true while the pack is piling or climbing.
 */
export function pileStep(game, h, u, c, wall, lx, lz, mul, time) {
  const cl = c.climb;
  if (!cl) return false;
  if (u.pileWall !== wall.id) { u.pileWall = wall.id; u.pile = 0; u.climbCarry = 0; u.climbTo = 0; u.pileSent = 0; }
  const dt = DT * mul;
  u.pile = Math.min(u.n, r3(u.pile + 6 * dt));
  if (Math.abs(u.pile - u.pileSent) >= 2 || u.pile >= u.n && u.pileSent !== u.pile) {
    u.pileSent = Math.floor(u.pile);
    emit(game, { k: 'horde', o: 'pile', a: u.tile, b: wall.tile, s: u.id, t: wall.id, d: Math.floor(u.pile), bx: r3(u.x), bz: r3(u.z), ty: u.type });
  }
  if (u.pile < cl.pile) return true;
  u.climbCarry = r3(u.climbCarry + cl.rate * dt);
  const k = Math.min(u.n, Math.floor(u.climbCarry + EPS));
  // batch: at most two climb events a second per pile (a whole body at least)
  if (k < 1 || k < u.n && k < 2 && (game.tickN + u.id) % 5) return true;
  u.climbCarry = r3(u.climbCarry - k);
  OPS.push(['climb', u.id, k, lx, lz]);
  u.lastCombat = time;
  return true;
}

/** The pile falls when the pack moves off the wall. */
export function pileDrop(game, u) {
  if (!u.pileWall) return;
  if (u.pileSent) emit(game, { k: 'horde', o: 'pile', a: u.tile, b: u.tile, s: u.id, t: u.pileWall, d: 0, bx: r3(u.x), bz: r3(u.z), ty: u.type });
  u.pileWall = 0; u.pile = 0; u.climbCarry = 0; u.pileSent = 0;
}

// ------------------------------------------------------------------ tanks, fire and wire (per pack, every 5 ticks)

/**
 * Tracked hulls driving through a pack crush the bodies under them (TRAMPLE_PER each half second, so 8 a second); a
 * thick pack slows the hull (its paceMul, cleared when it drives clear: h.slowed). Burning ground kills FIRE_KILLS
 * bodies a half second in a pack standing in it. A pack on wire wears it down.
 */
export function packContact(game, h, u, time) {
  if ((game.tickN + u.id) % 5 !== 0 || u.hp <= 0) return;
  if (h.fireN && h.fireT[u.tile]) {
    const owner = fireOwner(h, u.tile);
    const k = killBodies(game, h, u, FIRE_KILLS, owner);
    if (k && u.hp <= 0) return;
  }
  if (h.wireT && h.wireT[u.tile]) {
    const b = game.buildings.get(h.wireAt.get(u.tile));
    if (b && b.hp > 0) { b.hp = r2(Math.max(0, b.hp - WIRE_WEAR)); b.hitAt = time; if (b.hp <= 0) game.loseBuilding(b); }
  }
  const near = game.movers.query(u.x, u.z, u.radius + .3, NEAR);
  for (let i = 0; i < near.length && u.hp > 0; i++) {
    const v = near[i];
    if (v.owner === u.owner || v.hp <= 0 || v.inside || (v.speed || 0) < .15 || !game.hostile(u.owner, v.owner)) continue;
    const d = ACTION_UNITS[v.type];
    if (!d || d.move !== 'tracked' || d.air) continue;
    const dx = dxBetween(u.x, v.x), dz = v.z - u.z;
    if (dx * dx + dz * dz > (u.radius + (v.radius || .23)) ** 2) continue;
    const thick = u.n >= TRAMPLE_SLOW;
    const k = killBodies(game, h, u, TRAMPLE_PER, v.owner);
    if (k) emit(game, { k: 'horde', o: 'trample', a: v.tile, b: u.tile, s: v.id, t: u.id, d: k, bx: r3(v.x), bz: r3(v.z) });
    if (thick) { v.paceMul = TRAMPLE_PACE; h.slowNow.push(v.id); }
  }
}

/** Once a tick after the creatures: hulls slowed last round that are clear now drive at full pace again. */
export function slowedStep(game, h) {
  if (game.tickN % 5 !== 4) return;
  for (const id of h.slowed) {
    if (h.slowNow.includes(id)) continue;
    const v = game.units.get(id);
    if (v && v.paceMul === TRAMPLE_PACE) v.paceMul = undefined;
  }
  h.slowed.length = 0;
  for (const id of h.slowNow) if (!h.slowed.includes(id)) h.slowed.push(id);
  h.slowNow.length = 0;
}

/** Packs never step onto burning ground (unless they stand in it already) and cross wire at half speed. */
export const burning = (h, t) => h.fireN > 0 && t >= 0 && h.fireT[t] === 1;
export const wirePace = (h, t) => (h.wireT && t >= 0 && h.wireT[t] ? WIRE_PACE : 1);

function fireOwner(h, t) {
  for (const f of h.blaze) if (f[0] === t) return f[2];
  return -1;
}

/**
 * Burning ground (flames.js adds it): h.blaze rows [tile, until, owner, x, z, r]; h.fireT marks the burning hexes
 * (transient, rebuilt when the list changes). Called every tick from horde.js.
 */
export function blazeStep(game, h, time) {
  let changed = false;
  for (let i = 0; i < h.blaze.length; i++) if (time >= h.blaze[i][1]) { h.blaze.splice(i, 1); i--; changed = true; }
  if (!changed && h.fireN === h.blaze.length && h.fireKey === h.blazeVer) return;
  rebuildFire(h);
}

export function rebuildFire(h) {
  h.fireT ??= new Uint8Array(N);
  h.fireT.fill(0);
  for (const f of h.blaze) {
    h.fireT[f[0]] = 1;
    if (f[5] > .9) for (let d = 0; d < 6; d++) { const m = NB[f[0] * 6 + d]; if (m >= 0) h.fireT[m] = 1; }
  }
  h.fireN = h.blaze.length;
  h.fireKey = h.blazeVer;
}

/** Wire (the field defence): hexes with standing wire, rebuilt when the buildings change. */
export function wireStep(game, h) {
  const ver = game.buildingsVer || 0;
  if (h.wireVer === ver && h.wireSize === game.buildings.size) return;
  h.wireVer = ver; h.wireSize = game.buildings.size;
  let any = false;
  for (const b of game.buildings.values()) if (ACTION_BUILDINGS[b.type]?.passable && b.hp > 0) { any = true; break; }
  if (!any) { h.wireT = null; return; }
  h.wireT ??= new Uint8Array(N);
  h.wireT.fill(0);
  h.wireAt ??= new Map();
  h.wireAt.clear();
  for (const b of game.buildings.values()) {
    if (!ACTION_BUILDINGS[b.type]?.passable || b.hp <= 0 || b.tile < 0 || game.civs[b.owner]?.horde) continue;
    h.wireT[b.tile] = 1; h.wireAt.set(b.tile, b.id);
  }
}

/** Live bodies and packs (recounted every tick: merges, splits, climbs and kills all move bodies). */
export function recount(h) {
  let bodies = 0, packs = 0;
  for (const u of h.live.values()) {
    if (u.hp <= 0 || !u.n) continue;
    bodies += u.n;
    if (CREATURES[u.type]?.pack) packs++;
  }
  // the Mire (mire.js): the field's creatures, and its knots as the live packs
  if (h.m) { bodies += Math.round(h.m.total); packs += h.m.knots.size; }
  if (h.worms) for (const w of h.worms) bodies += Math.round(w.mass);   // the Worm's fused mass (mireWorm.js)
  h.count = bodies; h.packs = packs;
}

void tileAt;
