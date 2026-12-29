// THE WORM (2026-12-19 follow-up to the Mire, PLAN Workstream K; mockups docs/feedback/2026-12-18/blight-mockups/worm/).
//
// On a boss wave (every HORDE.surgeEvery-th: the slot the Colossus held, then the Mire's surge) part of the Mire fuses into
// one huge tar worm. It is the same tar as the field and trades mass with it all the time:
//
//   gather   the wave's worm share pours out at its source like any group; the worm drains the field round that point
//            (the mass streams in and fuses) until it holds its mass (or enough of it after a while), then rears up.
//   arc      it leaps: a ballistic arc (apex 30-60 m) from where it rose to a point toward the nearest player structure,
//            over wire, trenches and walls alike. It is a target (a Blight unit, type blight_worm) while above ground.
//   impact   it strikes the ground: everything round the point is hurt (structures harder), and a share of its mass
//            splashes into the field there as a thick pool (the slick the client draws; the pool merges with the rest).
//   under    it churns on under the ground as a mound toward the target, drinking the field it passes under (it grows
//            back); no gun can reach it there, but a shell on the mound hurts it double. Burning ground forces it up.
//   erupt    it bursts out (everything round the hole is hurt, a ring of tar spills) and leaps again: the next arc.
//   rear     (wormtarget, 2026-12-22) before every leap it rears up where it stands for a few seconds, a target for every
//            gun, and marks the spot it will land on ('mark'); it aims for the line, not the headquarters, until wave 15,
//            and its wounds persist (it drinks back only the tar it splashed).
//   swat     (2026-12-19, the Mire's anti-air) an aircraft its leaping body passes through or near, or one flying low over
//            the impact or the eruption, is struck out of the air for heavy damage, once a leap (WORM.swat).
//
// Its health is its mass: hp = mass x the health a creature of it is worth (the Colossus's health over the worm's mass),
// so splashing into the field weakens it and drinking the field heals it. Killing it pays like the Colossus (role boss).
// State: h.worms (plain records, saved with the horde); the unit exists only while the worm is above ground.
// Cost: a handful of records, a few hexes touched a tick; no per-tick allocation.
//
// Kept apart from mire.js (other lanes edit it): horde.js calls wormStep after mireStep, wormWire in its wire, wormPlan
// in startWave; actionCombat calls wormBlast next to mireBlast.

import { DT } from './constants.js';
import { disk } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { emit } from './combat.js';
import { isMire, mirePour } from './mire.js';
import { ENEMY_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names
import { tideNotify } from './tideNotices.js';   // fb/tidemass: the Tide's alerts are silent

export const WORM_TYPE = 'blight_worm';

/** Tuning (veteran, wave 5: x hordeScale / the difficulty through h.mHp and h.mDmg, like every Mire creature). */
export const WORM = {
  hp: 2400,           // health at full mass (the Colossus's)
  mass: 680,          // creatures fused into one worm at full size (its hp / MIRE.hp: worth as much tar as health)
  maxWorms: 3,        // at once (hordeDefs.wormCount grows by one every 15 waves)
  gatherR: 3,         // hexes round the gather point it drains
  gatherRate: .25,    // share of its mass a second it can draw in while gathering
  gatherMin: 6,       // seconds at least before it rises; it rises with .5 of its mass after gatherMax
  gatherMax: 14,
  giveUp: 30,         // seconds of gathering with too little: the mass stays in the field
  leap: 7,            // world units an arc covers at most (~175 m)
  apex: [1.3, 2.4],   // arc apex (world units: 30-60 m)
  arcTime: [3, 5],    // seconds in the air
  burrow: 1.3,        // world units a second under the ground
  burrowMax: 5,       // world units it travels under before erupting
  burrowMin: 2.5,     // seconds under at least
  drink: 70,          // creatures a second it drinks from the field while under
  splash: .35,        // share of its mass that splashes into the field on impact
  spill: .12,         // share it spills when it erupts
  keep: .35,          // it never splashes below this share of its full mass
  impact: { r: 1.7, unit: 70, building: 260 },
  erupt: { r: 1.3, unit: 50, building: 180 },
  moundHit: 2,        // a blast on the mound: damage x this
  fireHit: .12,       // share of its full health burning ground takes when it surfaces or lands on it
  // 2026-12-19 (the Mire's anti-air): an aircraft the leaping body passes through or near, or one flying low over the
  // impact or the eruption, is swatted out of the air (once a leap): r / alt the reach round the body (horizontal /
  // vertical, world units), low the altitude under which the impact and the eruption reach it
  // airhimars (2026-12-20): low 1.1 -> 1.4 and alt 1.1 -> 1.3 with the raised flight heights (helicopters fire at .95 and
  // cruise at 1.65, drones 1.2 / 1.95), so it still reaches aircraft that come down low and not those cruising
  swat: { dmg: 110, r: 1, alt: 1.3, low: 1.4 },
  // wormdeath (2026-12-22): the share of its full mass the client draws bursting out of it as it dies (the 'die' event's
  // d; drawn only: the mass was the health it lost, so none goes back into the field)
  deathSpill: .15,
  // wormtarget (2026-12-22, the AI ally's headquarters fell to the first Worm on wave 5-6: it leapt the lines, landed on
  // the headquarters and drank its health back under the ground between blows). A boss to fight, not a headquarters sniper:
  //   hqWave   before this wave it never aims at a headquarters ('town'), lands at least hqClear from one, and its blows
  //            reach one at hqWard (the first two Worms, waves 5 and 10, fight the lines); from it the base is fair game
  //   cost     how it picks its next leap (distance + this, lowest first): field works and ground units on the line
  //            first; other structures 'deep' further (early / late), a headquarters 'hq' (late only)
  //   wound    damage from weapons, fire and shells persists: drinking under the ground refills only the mass it splashed
  //            and spilled, up to (full health - its wounds); each burrow mends 'mend' of its wounds
  //   rear     the telegraph: before every leap it rears up where it stands (a target, in reach of the guns) for these
  //            seconds (early wave .. from rearLate on), and the 'mark' event names the spot it will land on
  hqWave: 15,
  hqClear: 2.6,
  hqWard: .35,
  cost: { works: 0, unit: -1, deep: [6, 1], hq: 2 },
  mend: .15,
  rear: [3.2, 1.6],
  rearLate: 20,
};

/** wormtarget: whether the Worm of this wave may strike headquarters (the gate opens on WORM.hqWave). */
export const wormHunts = (wave) => (wave || 0) >= WORM.hqWave;
/** wormtarget: how long it rears up before each leap on this wave (the punish window). */
export const wormRear = (wave) => WORM.rear[0] + (WORM.rear[1] - WORM.rear[0]) * Math.min(1, Math.max(0, ((wave || 0) - 5) / Math.max(1, WORM.rearLate - 5)));

// rear (wormtarget): it stands reared up before a leap; the wire sends it as 0 (the client's rearing coil of the gather)
const PH = { gather: 0, arc: 1, under: 2, rear: 3 };
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const NEAR = [];

let SPAWN = null, WOUND = null, CREDIT = null;
/** Installs the unit factory (horde.js spawnCreature as a knot), the strike (hordeCreatures.wound) and kill credit. */
export function wormHooks(spawn, wound, credit) { SPAWN = spawn; WOUND = wound; CREDIT = credit; }

/** Removes every worm and its unit (tests and tools: "the wave is cleared by hand", like mire.js mireClear). No kills credited. */
export function wormClear(game, h) {
  if (!h?.worms) return;
  for (const w of h.worms) if (w.uid) game.units.delete(w.uid);
  h.worms.length = 0;
}

/** Worms alive (for the wave's "left" count). */
export const wormsLeft = (h) => (h?.worms ? h.worms.length : 0);
/** The mass a worm will hold: the wave's extra pour for each worm (horde.js startWave adds it to the roster). */
export const wormMass = () => WORM.mass;

/**
 * A boss wave: k worms gather at the given points (the group sources) from `at` (s). The caller pours their mass with the
 * wave (one group each of wormMass() creatures at the same point), so the worm drains the tar of its own wave.
 */
export function wormPlan(game, h, points, at) {
  h.worms ??= [];
  for (const p of points) {
    if (h.worms.length >= WORM.maxWorms) break;
    h.wormSeq = (h.wormSeq || 0) + 1;
    h.worms.push({ id: h.wormSeq, ph: PH.gather, t0: r2(at), t1: r2(at + WORM.gatherMax), x0: r3(p.x), z0: r3(p.z), x1: r3(p.x), z1: r3(p.z),
      apex: 0, mass: 0, max: WORM.mass, uid: 0, hp: 0, maxHp: 0, team: p.team ?? -1, wave: h.wave, cyc: 0, sw: [] });
  }
}

/** The wave's worm group poured at (x, z) (it may have moved off a held point): the worm gathers there. */
export function wormAt(h, id, x, z) {
  const w = h.worms?.find((v) => v.id === id);
  if (w && w.ph === PH.gather) { w.x0 = w.x1 = x; w.z0 = w.z1 = z; }
}

// ------------------------------------------------------------------ the step

/** One tick of every worm (horde.js hordeStep, after mireStep). */
export function wormStep(game, h) {
  if (!h.worms || !h.worms.length || !isMire(h) || !h.m) return;
  const time = game.time;
  for (let i = 0; i < h.worms.length; i++) {
    const w = h.worms[i];
    if (!stepOne(game, h, w, time)) { h.worms.splice(i, 1); i--; }
  }
}

/**
 * Steps one worm; false when it is gone (killed, or it never gathered).
 * wormdeath (2026-12-22, the user: "the worm continuously explodes after it's killed"): a death is final. Every path that
 * kills it (shot down, shelled on the mound, burnt on landing, under the ground or as it surfaces) latches w.dead in
 * died(), and a dead worm leaves the list on the same tick: before, a worm that burnt to death as it landed stayed in
 * the list in its arc phase and struck, splashed and "died" again every tick. A record saved in that state (hp 0 after
 * it rose, no unit) is dropped on load without another death.
 */
function stepOne(game, h, w, time) {
  const m = h.m;
  if (w.dead || (w.maxHp > 0 && w.hp <= 0 && !w.uid)) return false;
  // health: while above ground the unit is the truth (combat lowers it); its mass follows its health
  if (w.uid) {
    const u = game.units.get(w.uid);
    if (!u || u.hp <= 0) { if (u && game.units.get(u.id) === u) game.units.delete(u.id); died(game, h, w, u); return false; }
    if (u.hp < w.hp) w.wd = r2(Math.min(w.maxHp, (w.wd || 0) + w.hp - u.hp));   // wormtarget: what the guns took stays taken
    w.hp = u.hp;
  }
  if (w.maxHp > 0) w.mass = r2(Math.max(0, w.hp / w.maxHp * w.max));
  if (w.ph === PH.gather) {
    if (time < w.t0) return true;
    const want = w.max - w.mass;
    if (want > .5) {
      const got = drain(m, tileAt(w.x0, w.z0), WORM.gatherR, Math.min(want, w.max * WORM.gatherRate * DT));
      w.mass = r2(w.mass + got);
    }
    const age = time - w.t0;
    const full = w.mass >= w.max - .5, enough = w.mass >= w.max * .5;
    if (age >= WORM.gatherMin && (full || enough && age >= WORM.gatherMax)) { rise(game, h, w, time); return true; }
    if (age >= WORM.giveUp && !enough) {
      // too little came to it: what it holds goes back to the field
      if (w.mass > 0) mirePour(game, h, w.x0, w.z0, w.mass, 2);
      return false;
    }
    return true;
  }
  if (w.ph === PH.rear) {
    // reared up where it stands (a target in reach of the guns) until it leaps for the spot it marked
    if (time >= w.t1) jump(game, h, w, time, w.x0, w.z0, { x: w.x1, z: w.z1 });
    return !w.dead;
  }
  if (w.ph === PH.arc) {
    const u = game.units.get(w.uid);
    if (u) place(u, w, time);
    if (game.tickN % 2 === 0) swatArc(game, h, w, time);   // aircraft in the body's way are swatted out of the air
    if (time >= w.t1) impact(game, h, w, time);
    return !w.dead;
  }
  // under: the mound moves toward the eruption point, drinking the field; burning ground forces it up
  const k = Math.min(1, Math.max(0, (time - w.t0) / Math.max(.1, w.t1 - w.t0)));
  const x = wrapX(w.x0 + dxBetween(w.x0, w.x1) * k), z = w.z0 + (w.z1 - w.z0) * k, t = tileAt(x, z);
  if (t >= 0 && m.FIRE[t] && time - w.t0 > .5) {
    hurt(game, h, w, w.maxHp * WORM.fireHit, -1);
    if (w.dead) return false;
    w.x1 = r3(x); w.z1 = r3(z); w.t1 = time;
  }
  // it drinks back what it splashed and spilled, never its wounds (wormtarget)
  const cap = w.maxHp > 0 ? Math.max(0, w.maxHp - (w.wd || 0)) / w.maxHp * w.max : w.max;
  if (t >= 0 && w.mass < cap - .5 && game.tickN % 5 === 0) {
    const got = drain(m, t, 1, Math.min(cap - w.mass, WORM.drink * DT * 5));
    if (got > 0) { w.mass = r2(w.mass + got); w.hp = r2(Math.min(w.maxHp - (w.wd || 0), w.mass / w.max * w.maxHp)); }
  }
  if (time >= w.t1) erupt(game, h, w, time);
  return !w.dead;
}

/** Draws up to `amt` creatures out of the hexes within r of c (in proportion to their mass). Returns what it took. */
function drain(m, c, r, amt) {
  if (c < 0 || amt <= 0) return 0;
  const near = disk(c, r);
  let sum = 0;
  for (const t of near) sum += m.D[t];
  if (sum <= .01) return 0;
  const f = Math.min(1, amt / sum);
  for (const t of near) m.D[t] *= 1 - f;
  const took = sum * f;
  m.total = Math.max(0, m.total - took);
  return took;
}

/**
 * The next thing it leaps for (wormtarget, 2026-12-22): the cheapest of its foes' live structures and ground units by
 * distance + WORM.cost: field works and the army on the line first, other structures further, and a headquarters only
 * from WORM.hqWave (before, one only when nothing else of theirs stands). Null when none. Was: the nearest structure,
 * which took the first Worm straight over the line to the AI ally's headquarters.
 */
function targetOf(game, h, w, x, z) {
  const C = WORM.cost, hunts = wormHunts(w.wave);
  let best = null, bd = Infinity, hq = null, hd = Infinity;
  for (const b of game.buildings.values()) {
    if (b.hp <= 0 || b.tile < 0 || !isFoe(game, h, w, b.owner)) continue;
    const d = Math.hypot(dxBetween(x, b.x), b.z - z);
    if (b.type === 'town' && !hunts) { if (d < hd) { hd = d; hq = b; } continue; }
    const c = d + (b.type === 'town' ? C.hq : ACTION_BUILDINGS[b.type]?.field ? C.works : C.deep[hunts ? 1 : 0]);
    if (c < bd) { bd = c; best = b; }
  }
  for (const u of game.units.values()) {
    if (u.hp <= 0 || u.inside || u.tile < 0 || (u.altitude || 0) > .05 || !isFoe(game, h, w, u.owner)) continue;
    const c = Math.hypot(dxBetween(x, u.x), u.z - z) + C.unit;
    if (c < bd) { bd = c; best = u; }
  }
  return best || hq;
}

/** Before WORM.hqWave a landing or an eruption keeps WORM.hqClear from every foe headquarters (pushed straight out). */
function clearOfHq(game, h, w, p) {
  if (wormHunts(w.wave)) return p;
  for (const b of game.buildings.values()) {
    if (b.type !== 'town' || b.hp <= 0 || !isFoe(game, h, w, b.owner)) continue;
    const dx = dxBetween(b.x, p.x), dz = p.z - b.z, d = Math.hypot(dx, dz);
    if (d >= WORM.hqClear) continue;
    const k = d > .01 ? WORM.hqClear / d : 0;
    const q = k ? { x: r3(wrapX(b.x + dx * k)), z: r3(b.z + dz * k) } : { x: r3(wrapX(b.x + WORM.hqClear)), z: r3(b.z) };
    const t = tileAt(q.x, q.z);
    if (t >= 0 && !h.m.BLOCK[t]) { p.x = q.x; p.z = q.z; }
  }
  return p;
}
function isFoe(game, h, w, o) {
  const c = game.civs[o];
  return !!c && !c.horde && !c.isRebel && c.alive !== false && (w.team < 0 || c.team === w.team);
}

/** A point `len` from (x, z) toward the target (on it when nearer), nudged onto ground the field can hold. */
function toward(game, h, x, z, tgt, len) {
  const dx = dxBetween(x, tgt.x), dz = tgt.z - z, d = Math.hypot(dx, dz) || 1, k = Math.min(1, len / d);
  let px = wrapX(x + dx * k), pz = z + dz * k;
  for (let s = 0; s < 6; s++) {
    const t = tileAt(px, pz);
    if (t >= 0 && !h.m.BLOCK[t]) break;
    px = wrapX(x + dx * k * (1 - (s + 1) / 7)); pz = z + dz * k * (1 - (s + 1) / 7);
  }
  return { x: r3(px), z: r3(pz) };
}
/** toward(), kept clear of a headquarters while the gate is shut (wormtarget). */
const aim = (game, h, w, x, z, tgt, len) => clearOfHq(game, h, w, toward(game, h, x, z, tgt, len));

/** It rears up out of the field: the unit appears and the first arc begins. */
function rise(game, h, w, time) {
  w.maxHp = r2(WORM.hp * (h.mHp || 1));
  w.hp = r2(w.maxHp * Math.min(1, w.mass / w.max));
  const u = SPAWN ? SPAWN(game, h, WORM_TYPE, 1, w.x0, w.z0, w.hp) : null;
  if (u) { u.hp = w.hp; u.maxHp = w.maxHp; u.n = 1; u.wave = h.wave; w.uid = u.id; }
  const tile = tileAt(w.x0, w.z0);
  emit(game, { k: 'horde', o: 'worm', a: tile, b: tile, s: w.id, bx: r3(w.x0), bz: r3(w.z0), d: Math.round(w.mass), ty: 'rise' });
  for (const c of game.civs) if (!c.horde && c.alive && isFoe(game, h, w, c.id))
    tideNotify(game, c.id, `${ENEMY_NAME} has fused into a worm. It leaps over your lines and burrows under them: shell the mound.`, { kind: 'war', level: 'critical', title: 'The Worm', ...(tile >= 0 && { tile }) });
  leap(game, h, w, time, w.x0, w.z0);
}

/**
 * The next leap from (x, z): it picks its target and rears up there first (wormtarget: the telegraph and the window in
 * which the guns reach it), marking the spot it will land on ('mark': a the tile it stands on; b, bx, bz the spot;
 * d tenths of a second until it leaps; r the blow's reach).
 */
function leap(game, h, w, time, x, z) {
  const tgt = targetOf(game, h, w, x, z) || { x, z };
  const p = aim(game, h, w, x, z, tgt, WORM.leap);
  const rear = wormRear(w.wave);
  w.ph = PH.rear; w.t0 = r2(time); w.t1 = r2(time + rear);
  w.x0 = r3(x); w.z0 = r3(z); w.x1 = p.x; w.z1 = p.z; w.apex = 0;
  const u = ensureUnit(game, h, w);
  if (u) { u.x = w.x0; u.z = w.z0; const t = tileAt(x, z); if (t >= 0) u.tile = t; }
  const t = tileAt(p.x, p.z);
  emit(game, { k: 'horde', o: 'worm', a: tileAt(x, z), b: t, s: w.id, bx: p.x, bz: p.z, d: Math.round(rear * 10), r: WORM.impact.r, ty: 'mark' });
}

/** The leap itself, from (x, z) to the marked spot p. */
function jump(game, h, w, time, x, z, p) {
  const d = Math.hypot(dxBetween(x, p.x), p.z - z);
  w.ph = PH.arc; w.t0 = r2(time); w.t1 = r2(time + WORM.arcTime[0] + (WORM.arcTime[1] - WORM.arcTime[0]) * Math.min(1, d / WORM.leap));
  w.x0 = r3(x); w.z0 = r3(z); w.x1 = p.x; w.z1 = p.z;
  w.apex = r2(WORM.apex[0] + (WORM.apex[1] - WORM.apex[0]) * Math.min(1, d / WORM.leap));
  if (w.sw) w.sw.length = 0; else w.sw = [];   // a new leap: every aircraft can be swatted again
  const u = ensureUnit(game, h, w);
  if (u) place(u, w, time);
}

/** The unit stands under the head while it is in the air (combat aims at it there). */
function place(u, w, time) {
  const k = Math.min(1, Math.max(0, (time - w.t0) / Math.max(.1, w.t1 - w.t0)));
  const x = r3(wrapX(w.x0 + dxBetween(w.x0, w.x1) * k)), z = r3(w.z0 + (w.z1 - w.z0) * k);
  const t = tileAt(x, z);
  u.x = x; u.z = z; if (t >= 0) u.tile = t;
}

function ensureUnit(game, h, w) {
  let u = w.uid ? game.units.get(w.uid) : null;
  if (u) return u;
  u = SPAWN ? SPAWN(game, h, WORM_TYPE, 1, w.x0, w.z0, w.hp) : null;
  if (u) { u.hp = w.hp; u.maxHp = w.maxHp; u.n = 1; u.wave = w.wave; w.uid = u.id; }
  return u;
}

/** It strikes the ground: the blow, the splash into the field, then it goes under toward the target. */
function impact(game, h, w, time) {
  const x = w.x1, z = w.z1, t = tileAt(x, z);
  strike(game, h, w, x, z, WORM.impact);
  let splashed = 0;
  const fire = t >= 0 && h.m.FIRE[t];
  if (!fire) {
    const give = Math.max(0, Math.min(w.mass * WORM.splash, w.mass - w.max * WORM.keep));
    if (give > 1) { splashed = mirePour(game, h, x, z, give, 2.5); w.mass = r2(w.mass - splashed); w.hp = r2(w.mass / w.max * w.maxHp); }
  }
  emit(game, { k: 'horde', o: 'worm', a: t, b: t, s: w.id, bx: r3(x), bz: r3(z), d: Math.round(splashed), r: WORM.impact.r, ty: 'impact' });
  if (fire) hurt(game, h, w, w.maxHp * WORM.fireHit, -1);   // landed in fire: no pool, it burns (its death, if so, after the blow)
  if (w.dead) return;
  // under the ground: the unit leaves play (no gun reaches it) and the mound heads on
  const u = w.uid ? game.units.get(w.uid) : null;
  if (u) { u.hp = w.hp; game.units.delete(u.id); }
  w.uid = 0;
  const tgt = targetOf(game, h, w, x, z) || { x, z };
  const p = aim(game, h, w, x, z, tgt, WORM.burrowMax);
  if (w.wd) w.wd = r2(w.wd * (1 - WORM.mend));   // a burrow mends a little of its wounds (wormtarget)
  const d = Math.hypot(dxBetween(x, p.x), p.z - z);
  w.ph = PH.under; w.t0 = r2(time); w.t1 = r2(time + Math.max(WORM.burrowMin, d / WORM.burrow));
  w.x0 = r3(x); w.z0 = r3(z); w.x1 = p.x; w.z1 = p.z; w.apex = 0;
  w.cyc++;
}

/** It bursts out of the ground at the end of the mound: the blow, a ring of tar, and the next leap. */
function erupt(game, h, w, time) {
  const x = w.x1, z = w.z1, t = tileAt(x, z);
  if (t >= 0 && h.m.FIRE[t]) { hurt(game, h, w, w.maxHp * WORM.fireHit, -1); if (w.dead) return; }
  const u = ensureUnit(game, h, w);
  if (u) { u.x = x; u.z = z; if (t >= 0) u.tile = t; }
  strike(game, h, w, x, z, WORM.erupt);
  const give = Math.max(0, Math.min(w.mass * WORM.spill, w.mass - w.max * WORM.keep));
  let spilled = 0;
  if (give > 1) { spilled = mirePour(game, h, x, z, give, 1.5); w.mass = r2(w.mass - spilled); w.hp = r2(w.mass / w.max * w.maxHp); if (u) u.hp = w.hp; }
  emit(game, { k: 'horde', o: 'worm', a: t, b: t, s: w.id, bx: r3(x), bz: r3(z), d: Math.round(spilled), r: WORM.erupt.r, ty: 'erupt' });
  leap(game, h, w, time, x, z);
}

/** Wounds every hostile ground target within the blow's radius (falling off to 40 % at the edge). */
function strike(game, h, w, x, z, b) {
  if (!WOUND) return;
  const src = { id: w.uid || -1, owner: h.civ, tile: tileAt(x, z), x, z, isUnit: true, type: WORM_TYPE, kit: undefined };
  const near = game.targets.query(x, z, b.r + .6, NEAR);
  const list = near.slice();   // wound() may query again
  const dmg = h.mDmg || 1;
  for (const v of list) {
    if (v.hp <= 0 || v.inside || v.owner === h.civ || !game.hostile(h.civ, v.owner)) continue;
    const air = v.isUnit && ACTION_UNITS[v.type]?.air && (v.altitude || 0) > .05;
    if (air && (v.altitude || 0) > WORM.swat.low) continue;   // the blow reaches low aircraft only (a swat)
    const d = Math.hypot(dxBetween(x, v.x), v.z - z) - (v.radius || 0);
    if (d > b.r) continue;
    const fall = 1 - .6 * Math.max(0, d) / b.r;
    if (air) { if (!w.sw?.includes(v.id)) swat(game, h, w, v, WORM.swat.dmg * dmg * fall); continue; }
    const ward = !v.isUnit && v.type === 'town' && !wormHunts(w.wave) ? WORM.hqWard : 1;   // wormtarget: the early gate
    WOUND(game, h, src, v, (v.isUnit ? b.unit : b.building * ward) * dmg * fall);
  }
}

const SW = [];
/**
 * The leaping body swats aircraft out of the air (2026-12-19, the Mire's anti-air): every aircraft within WORM.swat of
 * the head or the body trailing it along the arc (three points back from the head), once a leap.
 */
function swatArc(game, h, w, time) {
  const S = WORM.swat, span = Math.max(.1, w.t1 - w.t0), k = Math.min(1, Math.max(0, (time - w.t0) / span));
  const dx = dxBetween(w.x0, w.x1), dz = w.z1 - w.z0, len = Math.hypot(dx, dz);
  const step = .75 / Math.max(.5, Math.hypot(len, 2 * w.apex));   // the body's points along the arc (world units back)
  const hx = wrapX(w.x0 + dx * k), hz = w.z0 + dz * k;
  const near = game.targets.query(hx, hz, S.r + 2.4, NEAR);
  SW.length = 0;
  for (let i = 0; i < near.length; i++) { const v = near[i]; if (v.isUnit && ACTION_UNITS[v.type]?.air) SW.push(v); }
  for (let i = 0; i < SW.length; i++) {
    const v = SW[i], alt = v.altitude || 0;
    if (v.hp <= 0 || v.inside || alt < .1 || !isFoe(game, h, w, v.owner) || w.sw?.includes(v.id)) continue;
    for (let j = 0; j < 4; j++) {
      const s = k - j * step;
      if (s < 0) break;
      const y = 4 * w.apex * s * (1 - s);
      if (Math.abs(alt - y) > S.alt || Math.hypot(dxBetween(w.x0 + dx * s, v.x), v.z - (w.z0 + dz * s)) > S.r + (v.radius || 0)) continue;
      swat(game, h, w, v, S.dmg * (h.mDmg || 1));
      break;
    }
  }
  SW.length = 0;
}

/** One swat: the aircraft is struck (heavy damage) and the client sees the worm snap at it ('worm' ty 'swat'). */
function swat(game, h, w, v, amt) {
  (w.sw ??= []).push(v.id);
  const x = r3(v.x), z = r3(v.z), y = r2(v.altitude || 0), t = v.tile;
  if (WOUND) WOUND(game, h, { id: w.uid || -1, owner: h.civ, tile: t, x, z, isUnit: true, type: WORM_TYPE, kit: undefined }, v, amt);
  emit(game, { k: 'horde', o: 'worm', a: t, b: t, s: w.id, t: v.id, bx: x, bz: z, y, d: Math.round(amt), ty: 'swat' });
}

/** Damage to the worm while no unit stands for it (the mound, fire): its health, its death. */
function hurt(game, h, w, amt, owner) {
  if (w.dead) return;
  w.wd = r2(Math.min(w.maxHp, (w.wd || 0) + Math.min(w.hp, amt)));   // wormtarget: fire and shells wound it for good
  w.hp = r2(Math.max(0, w.hp - amt));
  const u = w.uid ? game.units.get(w.uid) : null;
  if (u) u.hp = w.hp;
  w.mass = r2(w.maxHp > 0 ? w.hp / w.maxHp * w.max : 0);
  if (w.hp <= 0) {
    if (u) game.units.delete(u.id);
    w.uid = 0;
    if (CREDIT) CREDIT(game, h, owner);
    died(game, h, w, null);
  }
}

/**
 * It died (shot down above ground, or killed under it): the one event for the client (d: the bodies its mass bursts
 * into, for the collapse and the spill it draws; r: their reach); the kill was credited already. Once only (w.dead).
 */
function died(game, h, w, u) {
  if (w.dead) return;
  w.dead = 1;
  const x = u ? u.x : w.ph === PH.under ? underX(w, game.time) : w.ph === PH.rear ? w.x0 : w.x1, z = u ? u.z : w.ph === PH.under ? underZ(w, game.time) : w.ph === PH.rear ? w.z0 : w.z1;
  const t = tileAt(x, z);
  w.hp = 0;
  emit(game, { k: 'horde', o: 'worm', a: t, b: t, s: w.id, bx: r3(x), bz: r3(z), d: Math.round(w.max * WORM.deathSpill), r: WORM.impact.r, ty: 'die' });
}
const underK = (w, time) => Math.min(1, Math.max(0, (time - w.t0) / Math.max(.1, w.t1 - w.t0)));
const underX = (w, time) => wrapX(w.x0 + dxBetween(w.x0, w.x1) * underK(w, time));
const underZ = (w, time) => w.z0 + (w.z1 - w.z0) * underK(w, time);

// ------------------------------------------------------------------ blasts on the mound

/**
 * A blast (actionCombat, next to mireBlast) near a burrowing worm's mound hurts it (x WORM.moundHit): the one way to
 * reach it under the ground. Above ground the unit takes blasts like any other target.
 */
export function wormBlast(game, aim, radius, damage, owner) {
  const h = game.horde;
  if (!h || !h.worms || !h.worms.length) return;
  const time = game.time;
  for (let i = 0; i < h.worms.length; i++) {
    const w = h.worms[i];
    if (w.ph !== PH.under || w.dead || w.hp <= 0) continue;
    const d = Math.hypot(dxBetween(aim.x, underX(w, time)), underZ(w, time) - aim.z);
    if (d > radius + .6) continue;
    hurt(game, h, w, damage * WORM.moundHit * (1 - .5 * Math.min(1, d / (radius + .6))), owner);
    if (w.dead) { h.worms.splice(i, 1); i--; }
  }
}

// ------------------------------------------------------------------ the wire

/**
 * The worms for the horde block ('wm', only while there are any): per worm
 *   [id, phase (0 gather, 1 arc, 2 under), seconds into the phase, phase length, x0, z0, x1, z1, apex (world units),
 *    mass share of its full size (0-100), health (0-100)]
 * The client draws the whole motion from these: the arc's parabola, the mound's line, the gathering vortex.
 */
export function wormWire(game, h) {
  if (!h.worms || !h.worms.length) return undefined;
  const time = game.time, out = [];
  for (const w of h.worms) {
    if (w.ph === PH.gather && time < w.t0) continue;
    // rear (wormtarget) goes out as 0: the client draws it as the coil rearing up at x0, z0 (x1, z1: the marked spot)
    out.push([w.id, w.ph === PH.rear ? PH.gather : w.ph, r2(Math.max(0, time - w.t0)), r2(Math.max(.1, w.t1 - w.t0)), w.x0, w.z0, w.x1, w.z1, w.apex,
      Math.round(Math.min(1, w.mass / w.max) * 100), w.maxHp > 0 ? Math.round(w.hp / w.maxHp * 100) : 100]);
  }
  return out.length ? out : undefined;
}

