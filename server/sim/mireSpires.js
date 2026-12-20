// SPORE SPIRES (2026-12-19 feedback: "the mire need something to deal with air troops"; the Mire's anti-air).
//
// The Mire's creatures cannot reach an aircraft (mire.js contact, hordeCreatures and the Worm's ground blows all skip
// one above ~.05 of altitude), so air could farm the slick with no risk. Where aircraft work over the slick, the Mire
// now grows Spore Spires out of it: tall, rooted stalks of tar that lob burning globs at low aircraft.
//
//   grow     once a second, while the spires stand fewer than the players' aircraft allow (SPIRE.perAir a fielded
//            aircraft, at most SPIRE.max; no aircraft, no spires), a spire sprouts in the densest hex of slick under or
//            near an airborne aircraft (SPIRE.dense creatures at least, SPIRE.spacing from any other spire). Growing
//            drinks SPIRE.cost creatures out of the field round it. It takes SPIRE.grow seconds to stand (it cannot
//            fire while it grows, and it is a target from the start).
//   fire     a grown spire lobs a glob at the nearest aircraft within SPIRE.range (horizontal) flying between
//            SPIRE.minAlt and SPIRE.maxAlt (helicopters, drones, a Warthog diving on its run; bombers fly above it),
//            every SPIRE.cd seconds. The glob is aimed where the aircraft will be (its velocity over the flight time)
//            and flies 1-2 s: an aircraft that turns away in time is missed. Only aircraft: ground units and
//            structures are never shot at (they shoot it: it is an ordinary Blight unit, type blight_spire).
//   die      shot down (combat: hordePacks.hordeHit scores it), burned (burning ground under it: SPIRE.burn of its
//            health a second) or withered (the slick under it gone: SPIRE.wither a second).
//
// State: h.spires (plain records) and h.globs (globs in the air), saved with the horde; the spire's unit is a Blight
// unit outside h.live (like a Mire knot: never steered, never counted in the wave). The client draws the spires from the
// horde block ('sp', spireWire), the globs from the 'glob' events. Cost: one scan of the units a second for the
// aircraft count, a target query per spire when its gun is ready; no per-tick allocation in steady state.
//
// Kept apart from horde.js / mire.js (other lanes edit them): horde.js calls spireStep after wormStep and spireWire in its
// wire; the AI (actionAIAir) counts a spire as air defence.

import { disk } from './hex.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { isMire, mireState } from './mire.js';

export const SPIRE_TYPE = 'blight_spire';

/** Tuning (veteran; h.mHp / h.mDmg scale health and damage like every Mire creature). */
export const SPIRE = {
  hp: 200,            // health (a few seconds of a squad's fire; one or two shells)
  dmg: 22,            // a glob that hits (a helicopter 150, a drone 30-120, the Warthog 110)
  cd: 3.6,            // seconds between globs (~6 dps a spire: punishes loitering, never deletes an air force)
  range: 5,           // world units, horizontal (~3 hexes; an AA battery reaches 5.5)
  minAlt: .1,         // aircraft on the ground (altitude ~.045) are the slick's, not the spire's
  maxAlt: 2.2,        // helicopters (.95-1.65), drones (1.2-1.95), the Warthog on its run (.52), a jet chasing low aircraft or
                      // strafing; cruising Warthogs (2.8), jets (3.4) and bombers (3.3+) fly above (airhimars 2026-12-20: was 1.7)
  flight: 1,          // glob flight time: flight + distance x flightPerUnit seconds
  flightPerUnit: .13,
  hitR: .8,           // the aircraft must be within this of the glob's aim point when it arrives (horizontal)
  hitAlt: 1.2,        // and within this of its altitude (airhimars: was 1, scaled with the raised flight heights)
  perAir: .5,         // spires allowed per fielded aircraft (rounded up)
  max: 10,
  dense: 150,         // creatures a hex must hold to grow a spire (MIRE.fuse 40: the slick; cap 240 a layer)
  cost: 80,           // creatures the spire drinks from the field as it grows
  near: 2,            // hexes round an aircraft's ground point searched for a spot
  spacing: 3.5,       // world units between spires
  every: 5,           // seconds between new spires at least
  grow: 8,            // seconds to stand before it can fire
  burn: .4,           // share of its full health burning ground takes a second
  wither: .12,        // share a second while the slick under it is thin
  thin: 20,           // creatures in its hex and the ring round it below which it withers
};

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const NEAR = [];
const ST = { growing: 0, up: 1, burning: 2, withering: 3 };

let SPAWN = null, WOUND = null;
/** Installs the unit factory (horde.js spawnCreature as a knot) and the strike (hordeCreatures.wound). */
export function spireHooks(spawn, wound) { SPAWN = spawn; WOUND = wound; }

const isPlayer = (game, o) => { const c = game.civs[o]; return !!c && !c.horde && !c.isRebel; };
const airDef = (v) => (v && v.isUnit ? ACTION_UNITS[v.type] : null)?.air;

/** Spires standing (for tests and the AI). */
export const spiresOf = (h) => (h?.spires ? h.spires : []);

/** Removes every spire and glob (tests and tools, like mireClear). No kills are credited. */
export function spireClear(game, h) {
  if (!h?.spires) return;
  for (const s of h.spires) { const u = game.units.get(s.uid); if (u) game.units.delete(u.id); }
  h.spires.length = 0;
  if (h.globs) h.globs.length = 0;
}

// ------------------------------------------------------------------ the step

/** One tick of the spires and their globs (horde.js hordeStep, after wormStep). */
export function spireStep(game, h) {
  if (!isMire(h) || !h.m) return;
  h.spires ??= []; h.globs ??= []; h.spireNext ??= 0;
  if (h.globs.length) globsStep(game, h);
  if (game.tickN % 10 === 7) growStep(game, h);
  if (!h.spires.length) return;
  const m = h.m, time = game.time, half = game.tickN % 5 === 2;
  for (let i = 0; i < h.spires.length; i++) {
    const s = h.spires[i];
    const u = game.units.get(s.uid);
    if (!u || u.hp <= 0) { gone(game, h, s, u, 'die'); h.spires.splice(i--, 1); continue; }
    // the ground under it, twice a second: fire burns it, a thin slick starves it
    if (half) {
      const t = s.tile;
      let fed = m.D[t];
      if (fed < SPIRE.thin) for (const n of disk(t, 1)) fed += m.D[n];
      s.st = m.FIRE[t] ? ST.burning : fed < SPIRE.thin ? ST.withering : time < s.t0 + SPIRE.grow ? ST.growing : ST.up;
      if (s.st === ST.burning || s.st === ST.withering) {
        u.hp = r2(Math.max(0, u.hp - u.maxHp * (s.st === ST.burning ? SPIRE.burn : SPIRE.wither) * .5));
        if (u.hp <= 0) { game.units.delete(u.id); gone(game, h, s, null, s.st === ST.burning ? 'burn' : 'wither'); h.spires.splice(i--, 1); continue; }
      }
    }
    if (s.st !== ST.up || time < s.ready) continue;
    const v = targetOf(game, h, s, u);
    if (!v) { s.ready = r2(time + .5); s.tgt = 0; continue; }
    lob(game, h, s, u, v, time);
  }
}

/** The nearest aircraft in reach (the last one shot at first, while it stays in reach). */
function targetOf(game, h, s, u) {
  const near = game.targets.query(s.x, s.z, SPIRE.range + .5, NEAR);
  let best = null, bd = Infinity;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (!v.isUnit || v.hp <= 0 || v.inside || !airDef(v) || !isPlayer(game, v.owner) || !game.hostile(u.owner, v.owner)) continue;
    const alt = v.altitude || 0;
    if (alt < SPIRE.minAlt || alt > SPIRE.maxAlt) continue;
    const d = Math.hypot(dxBetween(s.x, v.x), v.z - s.z);
    if (d > SPIRE.range) continue;
    const k = v.id === s.tgt ? d - 1.5 : d;
    if (k < bd || k === bd && v.id < best.id) { bd = k; best = v; }
  }
  NEAR.length = 0;
  return best;
}

/** A glob at v, aimed where it will be when the glob arrives. */
function lob(game, h, s, u, v, time) {
  const d = Math.hypot(dxBetween(s.x, v.x), v.z - s.z);
  const f = r2(SPIRE.flight + d * SPIRE.flightPerUnit);
  const x = r3(wrapX(v.x + (v.vx || 0) * f)), z = r3(v.z + (v.vz || 0) * f), y = r2(v.altitude || 0);
  const dmg = r2(SPIRE.dmg * (h.mDmg || 1));
  s.ready = r2(time + SPIRE.cd * (.92 + (s.uid % 5) * .04)); s.tgt = v.id;
  h.globs.push([s.uid, v.id, x, z, y, r2(time + f), dmg]);
  const b = tileAt(x, z);
  emit(game, { k: 'horde', o: 'glob', a: s.tile, b: b >= 0 ? b : v.tile, s: s.uid, t: v.id, ax: s.x, az: s.z, bx: x, bz: z, y, f, d: Math.round(dmg) });
}

/** Globs that arrive this tick: the aircraft is hit if it is still where the glob was aimed. */
function globsStep(game, h) {
  const time = game.time;
  for (let i = 0; i < h.globs.length; i++) {
    const g = h.globs[i];
    if (g[5] > time + 1e-6) continue;
    h.globs.splice(i--, 1);
    const [sid, tid, x, z, y, , dmg] = g;
    const v = game.units.get(tid);
    let dealt = 0;
    if (v && v.hp > 0 && !v.inside && Math.hypot(dxBetween(x, v.x), v.z - z) <= SPIRE.hitR + (v.radius || 0) && Math.abs((v.altitude || 0) - y) <= SPIRE.hitAlt && WOUND) {
      const hp = v.hp;
      const src = { id: sid, owner: h.civ, tile: tileAt(x, z), x, z, isUnit: true, type: SPIRE_TYPE, kit: undefined };
      WOUND(game, h, src, v, dmg);
      dealt = Math.max(0, Math.round(hp - (v.hp || 0)));
    }
    const b = tileAt(x, z);
    emit(game, { k: 'horde', o: 'globhit', a: b, b, s: sid, t: tid, bx: x, bz: z, y, d: dealt });
  }
}

// ------------------------------------------------------------------ growth

/** The players' fielded aircraft, and a spot for a new spire under an airborne one (once a second). */
function growStep(game, h) {
  const time = game.time;
  if (time < h.spireNext) return;
  let fielded = 0;
  const m = mireState(h);
  let best = -1, bd = 0;
  for (const v of game.units.values()) {
    if (v.hp <= 0 || !airDef(v) || !isPlayer(game, v.owner)) continue;
    fielded++;
    const alt = v.altitude || 0;
    if (v.inside || alt < SPIRE.minAlt || v.tile < 0 || m.D[v.tile] < 1 && !nearSlick(m, v.tile)) continue;
    for (const t of disk(v.tile, SPIRE.near)) {
      const d = m.D[t];
      if (d < SPIRE.dense || m.FIRE[t] || m.BLOCK[t] || d < bd || d === bd && t > best) continue;
      if (!spaced(h, t)) continue;
      best = t; bd = d;
    }
  }
  const cap = Math.min(SPIRE.max, Math.ceil(fielded * SPIRE.perAir));
  if (best < 0 || h.spires.length >= cap || !SPAWN) return;
  sprout(game, h, best);
}

const nearSlick = (m, t) => { for (const n of disk(t, SPIRE.near)) if (m.D[n] >= SPIRE.dense) return true; return false; };

function spaced(h, t) {
  const x = TX(t), z = TZ(t);
  for (const s of h.spires) if (Math.hypot(dxBetween(s.x, x), s.z - z) < SPIRE.spacing) return false;
  return true;
}

const TX = (t) => TILE_X[t], TZ = (t) => TILE_Z[t];

/** A spire sprouts at hex t: it drinks its cost out of the field round it and its unit appears. */
function sprout(game, h, t) {
  const m = h.m, time = game.time;
  // drink: from the hex and the ring round it, in proportion to their mass
  const ring = disk(t, 1);
  let sum = 0;
  for (const n of ring) sum += m.D[n];
  const f = Math.min(1, SPIRE.cost / Math.max(1, sum));
  for (const n of ring) m.D[n] *= 1 - f;
  m.total = Math.max(0, m.total - sum * f);
  const x = r3(TX(t)), z = r3(TZ(t)), hp = r2(SPIRE.hp * (h.mHp || 1));
  const u = SPAWN(game, h, SPIRE_TYPE, 1, x, z, hp);
  if (!u) return;
  u.hp = hp; u.maxHp = hp; u.n = 1; u.wave = h.wave;
  h.spires.push({ uid: u.id, x, z, tile: t, t0: r2(time), ready: r2(time + SPIRE.grow), tgt: 0, st: ST.growing });
  h.spireNext = r2(time + SPIRE.every);
  emit(game, { k: 'horde', o: 'spire', a: t, b: t, s: u.id, bx: x, bz: z, ty: 'grow' });
}

/** A spire is gone (shot down, burned, withered): the event for the client. */
function gone(game, h, s, u, how) {
  if (u && game.units.get(u.id) === u) game.units.delete(u.id);
  emit(game, { k: 'horde', o: 'spire', a: s.tile, b: s.tile, s: s.uid, bx: s.x, bz: s.z, ty: how });
}

// ------------------------------------------------------------------ the wire

/**
 * The spires for the horde block ('sp', only while there are any): per spire
 *   [unit id, x, z, health (0-100), grown (0-100), state (0 growing, 1 standing, 2 burning, 3 withering)]
 */
export function spireWire(game, h) {
  if (!h.spires || !h.spires.length) return undefined;
  const out = [], time = game.time;
  for (const s of h.spires) {
    const u = game.units.get(s.uid);
    if (!u) continue;
    out.push([s.uid, s.x, s.z, u.maxHp > 0 ? Math.round(u.hp / u.maxHp * 100) : 100, Math.round(Math.min(1, (time - s.t0) / SPIRE.grow) * 100), s.st]);
  }
  return out.length ? out : undefined;
}

/** Whether a fielded unit counts as the Mire's air defence (the AI's air wing avoids its reach). */
export const isSpire = (v) => v?.type === SPIRE_TYPE;
export const spireReach = () => SPIRE.range;
