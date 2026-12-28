// BLIGHT knots taking damage, kills and the bounty (the 2026-12-14 pack rules as the Mire still uses them).
//
// A Mire knot (mire.js: one Blight unit per occupied 2x2 block near the players, type blight_mire) stands for n bodies:
// u.n bodies of u.bh health each, the one taking hits wounded: u.hp = (n - 1) x bh + front, so n = ceil(hp / bh). This
// module holds the rules the knots and the field share:
//   - taking damage: bodies die one at a time, overkill carries over, a hit kills at most its weapon's limit (packHit;
//     the thicker the mass, the more one burst kills); every body killed pays the kill bounty and scores (hordeHit);
//   - kills in the field itself (fire, blasts, trample: creditKills), units wading in or swallowed by the mass (slowUnit);
//   - burning ground (flames.js adds it: h.blaze, h.fireT, read by mire.js);
//   - the live count (recount).
// 2026-12-19 (decision): the old creature roster's packs (merge, split, wall piles and climbing, broodsac bursts, pack
// trample, fire and wire) are removed with the roster.
// Determinism: no randomness at all; fixed iteration orders.

import { N } from './constants.js';
import { NB } from './hex.js';
import { WEAPONS } from './weapons.js';
import { CREATURES, killScore, scoreMultiplier } from './hordeDefs.js';

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const EPS = 1e-6;
const SLOW_PACE = .6;            // a unit wading through the slick or swallowed by it moves at this pace

/** Bodies left in a pack (its hp over the body health, rounded up). */
export const bodiesOf = (u) => (u.hp > 0 ? Math.max(1, Math.ceil(u.hp / u.bh - EPS)) : 0);
/** The wounded body's health. */
const frontOf = (u, n) => u.hp - (n - 1) * u.bh;

// ------------------------------------------------------------------ taking damage

/**
 * Most bodies one hit may kill. A blast kills every body in its lethal core (60 % of the radius) and half of those in
 * its outer ring, as shares of the knot's footprint; a hitscan burst its rounds (rifles 3, machine guns 6, the coax 4);
 * a direct-fire round without a blast a couple; flames 5. The thicker the mass (u.thick, mire.js), the more one burst
 * kills (no round misses a body in a packed slick).
 */
export function packKillCap(u, weapon, blast) {
  const n = u.n;
  if (blast > 0) {
    const R = Math.max(u.radius, .05), core = Math.min(1, (blast * .6 / R) ** 2), outer = Math.min(1, (blast / R) ** 2) - core;
    return Math.max(1, Math.min(n, Math.ceil(n * (core + outer * .5) - 1e-9)));
  }
  const w = WEAPONS[weapon];
  if (!w) return n;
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
 * mire2 (2026-12-28; mireStrains.js): the share of a hit a Mire knot takes: WARD_MUL within WARD_R of a living Mire
 * Bulwark (h.ward: their positions this tick), else 1. actionCombat.damageActionTarget scales a pack's hit by it. O(bulwarks).
 */
const WARD_R = 2.6, WARD_MUL = .4;
export function hordeWard(game, u) {
  const w = game.horde?.ward;
  if (!w || !w.length) return 1;
  for (let i = 0; i + 1 < w.length; i += 2) {
    const dx = Math.abs(u.x - w[i]), dz = u.z - w[i + 1];
    if (dx < WARD_R && dz < WARD_R && dz > -WARD_R && dx * dx + dz * dz < WARD_R * WARD_R) return WARD_MUL;
  }
  return 1;
}

/**
 * After a Blight unit lost health (actionCombat.damageActionTarget, any weapon): a knot's bodies it lost are counted,
 * scored and paid for (the kill bounty to whoever made the kill). A knot keeps its block's footprint. Nests have no
 * bodies (noteDeaths handles a burned one). The caller handles the unit's own death (it counts one kill already).
 */
export function hordeHit(game, u, source) {
  const h = game.horde;
  if (!h || u.owner !== h.civ) return;
  const c = CREATURES[u.type];
  // wormdeath (2026-12-22): the Worm shot down above ground scores its boss kill here, like one killed under the ground
  // (mireWorm.js creditWorm); its unit is no pack, so before this only the mound and fire deaths counted
  if (u.type === 'blight_worm') { if (u.hp <= 0) credit(game, h, u, 1, source ? source.owner : -1, true); return; }
  // fb/mire (2026-12-28): a strain (mireStrains.js: Brute, Spitter) is one creature: its death scores and pays its bounty
  if (c?.role === 'strain') { if (u.hp <= 0) credit(game, h, u, 1, source ? source.owner : -1, true); return; }
  if (!c?.pack || !u.n) return;
  const left = bodiesOf(u);
  const k = u.n - left;
  if (k <= 0) { u.hp = r3(u.hp); return; }
  u.hp = left ? r3(u.hp) : 0; u.n = left;
  credit(game, h, u, k, source ? source.owner : -1, u.hp <= 0);
}

const MIRE_KILL = { type: 'blight_mire' };
/** k Mire creatures killed in the field (mire.js: fire, blasts, trample) by owner (-1: nobody): score, stats, bounty. */
export function creditKills(game, h, k, owner) { credit(game, h, MIRE_KILL, k, owner, false); }

const WORM_KILL = { type: 'blight_worm' };
/** The Worm (mireWorm.js) killed under the ground by `owner` (-1: nobody): one boss kill. */
export function creditWorm(game, h, owner) { credit(game, h, WORM_KILL, 1, owner, false); }

/** A unit wading through the Mire or swallowed by it moves at SLOW_PACE until it is clear (slowedStep). */
export function slowUnit(h, v) {
  if (v.paceMul !== SLOW_PACE) v.paceMul = SLOW_PACE;
  if (!h.slowNow.includes(v.id)) h.slowNow.push(v.id);
}

/** Score, statistics and the kill bounty for k creatures of u killed by `owner` (-1: nobody). */
function credit(game, h, u, k, owner, died) {
  h.stats.killed += k;
  h.stats.kills[u.type] = (h.stats.kills[u.type] || 0) + k;
  h.stats.score += Math.round(killScore(u.type) * k * scoreMultiplier(h.diff));
  if (u.type === 'blight_worm') h.stats.bosses++;
  const civ = owner >= 0 ? game.civs[owner] : null;
  if (!civ || civ.horde) return;
  const pay = (CREATURES[u.type]?.bounty ?? 0) * k * (h.bm ?? 1);   // h.bm: the wave director's bounty scale (horde.js startWave)
  civ.res.materials = r2(civ.res.materials + pay);
  h.stats.bounty = r2((h.stats.bounty || 0) + pay);
  // a kill is a creature (Versus spite, end-of-match stats); the caller counts one for a unit that died
  civ.kills = (civ.kills || 0) + k - (died ? 1 : 0);
}

/** Once a tick after the field: units slowed last round that are clear now move at full pace again. */
export function slowedStep(game, h) {
  if (game.tickN % 5 !== 4) return;
  for (const id of h.slowed) {
    if (h.slowNow.includes(id)) continue;
    const v = game.units.get(id);
    if (v && v.paceMul === SLOW_PACE) v.paceMul = undefined;
  }
  h.slowed.length = 0;
  for (const id of h.slowNow) if (!h.slowed.includes(id)) h.slowed.push(id);
  h.slowNow.length = 0;
}

// ------------------------------------------------------------------ burning ground

/**
 * Burning ground (flames.js adds it): h.blaze rows [tile, until, owner, x, z, r]; h.fireT marks the burning hexes
 * (transient, rebuilt when the list changes; mire.js reads it). Called every tick from horde.js.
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

/** Whether a hex is burning ground (the Blight's blaze rows). */
export const burning = (h, t) => h.fireN > 0 && t >= 0 && h.fireT[t] === 1;

/** The live count: the Mire's creatures (h.count) and its knots (h.packs, the server's entity count). */
export function recount(h) {
  let bodies = h.m ? Math.round(h.m.total) : 0;
  if (h.worms) for (const w of h.worms) bodies += Math.round(w.mass);   // the Worm's fused mass (mireWorm.js)
  h.count = bodies;
  h.packs = h.m ? h.m.knots.size : 0;
}
