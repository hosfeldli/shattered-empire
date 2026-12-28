// THE MIRE'S STRAINS (fb/mire, 2026-12-28; the user: "Do a full overhaul on the mire visuals and gameplay";
// docs/blight/DESIGN.md §13).
//
// On its own the Mire is one tide: a mass that flows, piles and strikes whatever it reaches. The strains give the tide
// shapes the player can read and answer. They are born at the hives (and the Heart), so a hive that burns takes its
// strains with it: the nests are worth attacking for more than their payout.
//
//   brute    THE BREAKER. A hulking tar thing three times a creature's height that walks with the main body along the
//            hard flow field (toward the defences) and smashes what the tide piles against: it rears for STRAINS.brute.windup
//            seconds (a ring on the ground), then slams everything within its reach, structures for x vsB. Its hide shrugs
//            off small arms (x hide); anti-tank weapons and tank guns hit it in full. When it falls it bursts back into
//            the slick. Counter: anti-tank guns, tanks and focused fire, before it reaches the line.
//   spitter  THE ARTILLERY. A lean thing with a glowing sac that keeps to the mass and lobs tar over the slick at troops
//            and guns up to `range` away: a reticle marks the aim for `windup` seconds, the glob flies `flight` seconds,
//            bursts (damage in r) and the tar in it lands alive (`pool` creatures), so it seeds the slick behind the
//            line. Counter: outrange it (artillery, mortars), snipe it, or move off the reticle.
//
// How many: at the start of a wave (horde.js startWave) every living hive or Heart that feeds it gives `perHive` of each
// strain from its wave (`from`), one more each `every` waves, at most `max` alive; their worth (`worth` creatures each)
// comes off the wave's mass so the director's sizing is not exceeded. Brutes come with the main body and the crest,
// spitters with the main body (horde.js beats). The first time a strain comes, every defender is told its counter.
//
// Movement: no pathfinding and no per-creature steering of the old roster: a strain steps hex to hex along the shared
// flow fields (hordeCreatures.js: the 'hard' field for the brute, the 'soft' one for the spitter) at its pace (the
// wave's h.mSpeed, slowed in forest and water like the mass), stopping when it has a target. Burning ground hurts it.
//
// State: h.st (saved with the horde): { seen (bitmask of the kinds announced), list [{ uid, k, tile, ph, at, ax, az, tgt, ready }],
// sg [[uid, x, z, at, dmg]] globs in flight }. Each strain is an ordinary Blight unit (types blight_brute, blight_spitter)
// outside h.live (like a knot: never a mover), so targeting, fog, the AI and every weapon work unchanged; hordePacks.hordeHit
// scores its death. Cost: at most STRAINS.brute.max + STRAINS.spitter.max of them; a target query each half second each;
// no per-tick allocation in steady state. Determinism: no randomness (hashes of the unit id and the tick).

import { NB } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { MIRE, isMire, mirePour, mireState } from './mire.js';

export const STRAIN_KINDS = ['brute', 'spitter'];
export const STRAIN_TYPES = { brute: 'blight_brute', spitter: 'blight_spitter' };

/** Tuning (veteran, wave 1; h.mHp / h.mDmg scale health and damage like every Mire creature). Distances in world units. */
export const STRAINS = {
  brute: { from: 3, perHive: 1, every: 8, max: 10, hp: 420, speed: .78, worth: 60, reach: 1.1, reachB: 1.5, windup: .9, cd: 2.6, dmg: 40, vsB: 3.4,
    slamR: .9, spill: 30, burn: .06 },
  spitter: { from: 5, perHive: 1, every: 10, max: 8, hp: 150, speed: .9, worth: 30, range: 6.5, near: 1.2, windup: 1.1, cd: 5.2, flight: 1.5, dmg: 28, r: .85,
    pool: 14, burn: .12 },
  think: 5,           // ticks between target checks (a half second)
};
const BIT = { brute: 1, spitter: 2 };
const NOTICE = {
  brute: ['Mire Brute', 'A Brute walks with the tide and smashes your walls and guns. Small arms barely scratch it: bring anti-tank weapons and tanks, and kill it before it reaches the line.'],
  spitter: ['Mire Spitter', 'Spitters hang back in the slick and lob tar over it at your troops and guns; the tar lands alive. Outrange them with artillery and mortars, or move off the marked ground.'],
};
const PH_WALK = 0, PH_WIND = 1;
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const NEAR = [];

let SPAWN = null, WOUND = null;
/** Installs the unit factory (horde.js spawnCreature as a knot) and the strike (hordeCreatures.wound). */
export function strainHooks(spawn, wound) { SPAWN = spawn; WOUND = wound; }

const isPlayer = (game, o) => { const c = game.civs[o]; return !!c && !c.horde && !c.isRebel; };

/** The strains' saved state (h.st). */
export function strainState(h) { return h.st ??= { seen: 0, list: [], sg: [] }; }

/** Strains alive (they count toward the wave: horde.js phaseStep). */
export const strainsLeft = (h) => (h?.st ? h.st.list.length : 0);

/** Removes every strain and glob (tests and tools, like mireClear). No kills are credited. */
export function strainClear(game, h) {
  if (!h?.st) return;
  for (const s of h.st.list) { const u = game.units.get(s.uid); if (u) game.units.delete(u.id); }
  h.st.list.length = 0; h.st.sg.length = 0;
}

/**
 * How many of each strain a wave brings from `nests` living hives (and the Heart): [brutes, spitters]. None before a
 * strain's wave; one more a nest each `every` waves; never more than `max` alive with those already in the field.
 */
export function strainsFor(h, wave, nests) {
  const st = strainState(h);
  const alive = { brute: 0, spitter: 0 };
  for (const s of st.list) alive[s.k]++;
  return STRAIN_KINDS.map((k) => {
    const S = STRAINS[k];
    if (wave < S.from || nests <= 0) return 0;
    const want = nests * (S.perHive + Math.floor((wave - S.from) / S.every));
    return Math.max(0, Math.min(want, S.max - alive[k]));
  });
}

/** The creatures a strain is worth (its share of the wave's mass). */
export const strainWorth = (k) => STRAINS[k].worth;

/** A wave group rose (horde.js spawnGroups): the strains it carries (g.st [brutes, spitters]) step out of its pool. */
export function strainsSpawn(game, h, g) {
  if (!g.st || !SPAWN) return;
  const st = strainState(h);
  for (let ki = 0; ki < STRAIN_KINDS.length; ki++) {
    const k = STRAIN_KINDS[ki];
    for (let i = 0; i < (g.st[ki] || 0); i++) {
      // a little ring round the group's point (fixed angles: deterministic)
      const a = (st.list.length * 2.39996 + ki) % (Math.PI * 2), r = .5 + .35 * (i % 3);
      const x = r3(wrapX(g.x + Math.sin(a) * r)), z = r3(g.z + Math.cos(a) * r), t = tileAt(x, z);
      if (t < 0) continue;
      const hp = r2(STRAINS[k].hp * (h.mHp || 1));
      const u = SPAWN(game, h, STRAIN_TYPES[k], 1, x, z, hp);
      if (!u) continue;
      u.hp = hp; u.maxHp = hp; u.n = 1; u.wave = h.wave; u.tile = t;
      st.list.push({ uid: u.id, k, tile: t, ph: PH_WALK, at: 0, ax: 0, az: 0, tgt: 0, ready: r2(game.time + 1.5) });
      emit(game, { k: 'horde', o: 'strain', a: t, b: t, s: u.id, bx: x, bz: z, ty: 'born', d: ki });
      if (!(st.seen & BIT[k])) {
        st.seen |= BIT[k];
        for (const c of game.civs) if (!c.horde && c.alive) game.notify(c.id, NOTICE[k][1], { kind: 'warning', level: 'major', title: NOTICE[k][0], tile: t });
      }
    }
  }
  g.st = undefined;
}

// ------------------------------------------------------------------ the step

/** One tick of the strains and their globs (horde.js hordeStep, after the Mire's step). */
export function strainStep(game, h) {
  if (!isMire(h) || !h.st) return;
  const st = h.st, time = game.time;
  if (st.sg.length) globsStep(game, h, st);
  if (!st.list.length) return;
  const m = mireState(h);
  for (let i = 0; i < st.list.length; i++) {
    const s = st.list[i];
    const u = game.units.get(s.uid);
    if (!u || u.hp <= 0) { died(game, h, s, u); st.list.splice(i--, 1); continue; }
    const S = STRAINS[s.k];
    // burning ground: a share of its health a second
    if (u.tile >= 0 && m.FIRE[u.tile]) {
      u.hp = r2(Math.max(0, u.hp - u.maxHp * S.burn * .1));
      u.lastCombat = time;
      if (u.hp <= 0) { died(game, h, s, u); st.list.splice(i--, 1); continue; }
    }
    if (s.ph === PH_WIND) {
      if (time >= s.at) { if (s.k === 'brute') slam(game, h, s, u); else spit(game, h, st, s, u); s.ph = PH_WALK; s.ready = r2(time + S.cd); }
      continue;
    }
    // a target in reach (every half second, staggered by id): wind up the blow
    if (time >= s.ready && (game.tickN + s.uid) % STRAINS.think === 0) {
      const v = s.k === 'brute' ? bruteTarget(game, h, u) : spitTarget(game, h, m, u);
      if (v) { windup(game, h, s, u, v); continue; }
    }
    // hold while a target is in reach (a spitter stands and shoots); else walk the flow field
    if (s.tgt && s.k === 'spitter' && inRange(game, u, s.tgt, S.range)) { u.speed = 0; u.vx = 0; u.vz = 0; continue; }
    s.tgt = 0;
    walk(game, h, m, s, u, S);
  }
}

const inRange = (game, u, id, r) => { const v = game.units.get(id) || game.buildings.get(id); return !!v && v.hp > 0 && Math.hypot(dxBetween(u.x, v.x), v.z - u.z) <= r; };

/** One tick of walking: toward the centre of the next hex along the flow field (the brute the hard one, the spitter soft). */
function walk(game, h, m, s, u, S) {
  const t = u.tile;
  if (t < 0) return;
  const f = s.k === 'brute' ? h.fields.hard || h.fields.soft : h.fields.soft || h.fields.hard;
  const d = f ? f[t] : 7;
  if (d >= 6) { u.speed = 0; u.vx = 0; u.vz = 0; return; }
  const n = NB[t * 6 + d];
  if (n < 0 || m.BLOCK[n] && !m.OBS[n]) { u.speed = 0; return; }
  const tx = TILE_X[n], tz = TILE_Z[n];
  const dx = dxBetween(u.x, tx), dz = tz - u.z, len = Math.hypot(dx, dz);
  if (len < 1e-4) return;
  // in forest, marsh and water the strains slow as the mass does; on the rot they hurry like it
  const pace = S.speed * (h.mSpeed || 1) * (m.PACE[t] || 1) * (h.blight?.[t] ? MIRE.rot : 1);
  const step = Math.min(len, pace * .1);
  const vx = dx / len * pace, vz = dz / len * pace;
  u.x = r3(wrapX(u.x + dx / len * step)); u.z = r3(u.z + dz / len * step);
  u.vx = r3(vx); u.vz = r3(vz); u.speed = r2(pace);
  u.yaw = r3(Math.atan2(dx, dz));
  const nt = tileAt(u.x, u.z);
  if (nt >= 0) { u.tile = nt; s.tile = nt; }
}

/** The brute's target: a player structure within reachB of it, else a ground unit within reach (vehicles first). */
function bruteTarget(game, h, u) {
  const S = STRAINS.brute;
  const near = game.targets.query(u.x, u.z, S.reachB + .6, NEAR);
  let best = null, bs = Infinity;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v.hp <= 0 || v.inside || !isPlayer(game, v.owner) || !game.hostile(u.owner, v.owner)) continue;
    const d = Math.hypot(dxBetween(u.x, v.x), v.z - u.z);
    let score;
    if (v.isUnit) {
      const def = ACTION_UNITS[v.type];
      if (!def || def.air || d > S.reach) continue;
      score = d - (def.move === 'tracked' || def.move === 'wheeled' ? .5 : 0);
    } else {
      if (!ACTION_BUILDINGS[v.type] || d > S.reachB) continue;
      score = d - .8;   // structures first: it is the breaker
    }
    if (score < bs || score === bs && v.id < best.id) { bs = score; best = v; }
  }
  NEAR.length = 0;
  return best;
}

/** The spitter's target: troops and guns in range that the slick has not reached (else any), structures last. */
function spitTarget(game, h, m, u) {
  const S = STRAINS.spitter;
  const near = game.targets.query(u.x, u.z, S.range + .5, NEAR);
  let best = null, bs = Infinity;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v.hp <= 0 || v.inside || !isPlayer(game, v.owner) || !game.hostile(u.owner, v.owner)) continue;
    const d = Math.hypot(dxBetween(u.x, v.x), v.z - u.z);
    if (d > S.range || d < S.near) continue;
    let score = d;
    if (v.isUnit) {
      const def = ACTION_UNITS[v.type];
      if (!def || def.air && (v.altitude || 0) > .05) continue;
      // troops already wading in the slick are the tide's: the spitter aims behind it
      if (v.tile >= 0 && m.D[v.tile] >= 20) score += 4;
    } else {
      if (!ACTION_BUILDINGS[v.type]) continue;
      score += 3;
    }
    if (score < bs || score === bs && v.id < best.id) { bs = score; best = v; }
  }
  NEAR.length = 0;
  return best;
}

function windup(game, h, s, u, v) {
  const S = STRAINS[s.k], time = game.time;
  s.ph = PH_WIND; s.at = r2(time + S.windup); s.tgt = v.id;
  // the brute slams where the target stands (a ring round the blow); the spitter aims at the target's spot now: a unit that
  // moves off the reticle is missed
  const bx = s.k === 'brute' ? r3(wrapX(u.x + dxBetween(u.x, v.x) * .6)) : r3(v.x), bz = s.k === 'brute' ? r3(u.z + (v.z - u.z) * .6) : r3(v.z);
  s.ax = bx; s.az = bz;
  u.speed = 0; u.vx = 0; u.vz = 0; u.target = v.id;
  u.yaw = r3(Math.atan2(dxBetween(u.x, v.x), v.z - u.z));
  const b = tileAt(bx, bz);
  emit(game, { k: 'horde', o: 'windup', a: u.tile, b: b >= 0 ? b : u.tile, s: u.id, t: v.id, ty: s.k === 'brute' ? 'slam' : 'spit', ax: u.x, az: u.z, bx, bz,
    r: s.k === 'brute' ? S.slamR : S.r, f: S.windup });
}

/** The brute's blow: everything of the players within slamR of its aim, the target structure x vsB. */
function slam(game, h, s, u) {
  const S = STRAINS.brute;
  const dmg = S.dmg * (h.mDmg || 1);
  const near = game.targets.query(s.ax, s.az, S.slamR + 1.2, NEAR);
  let hit = 0;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (v.hp <= 0 || v.inside || !isPlayer(game, v.owner) || !game.hostile(u.owner, v.owner)) continue;
    const d = Math.hypot(dxBetween(s.ax, v.x), v.z - s.az);
    if (v.isUnit) {
      const def = ACTION_UNITS[v.type];
      if (!def || def.air && (v.altitude || 0) > .05 || d > S.slamR) continue;
      if (WOUND) WOUND(game, h, u, v, dmg); hit++;
    } else if (v.id === s.tgt || d < S.slamR + .3) {
      if (WOUND) WOUND(game, h, u, v, dmg * S.vsB); hit++;
    }
  }
  NEAR.length = 0;
  u.target = 0;
  emit(game, { k: 'horde', o: 'slam', a: u.tile, b: tileAt(s.ax, s.az), s: u.id, ax: u.x, az: u.z, bx: s.ax, bz: s.az, r: S.slamR, d: hit });
}

/** The spitter's glob leaves: it lands `flight` seconds later where the reticle was. */
function spit(game, h, st, s, u) {
  const S = STRAINS.spitter;
  const d = Math.hypot(dxBetween(u.x, s.ax), s.az - u.z);
  const f = r2(S.flight + d * .05);
  st.sg.push([u.id, s.ax, s.az, r2(game.time + f), r2(S.dmg * (h.mDmg || 1))]);
  u.target = 0;
  const b = tileAt(s.ax, s.az);
  emit(game, { k: 'horde', o: 'sglob', a: u.tile, b: b >= 0 ? b : u.tile, s: u.id, ax: u.x, az: u.z, bx: s.ax, bz: s.az, f });
}

/** Globs that land this tick: they burst on what stands within r and the tar in them pours into the field. */
function globsStep(game, h, st) {
  const S = STRAINS.spitter, time = game.time;
  for (let i = 0; i < st.sg.length; i++) {
    const g = st.sg[i];
    if (g[3] > time + 1e-6) continue;
    st.sg.splice(i--, 1);
    const [sid, x, z, , dmg] = g;
    const src = game.units.get(sid) || { id: sid, owner: h.civ, tile: tileAt(x, z), x, z, isUnit: true, type: STRAIN_TYPES.spitter, kit: undefined };
    const near = game.targets.query(x, z, S.r + 1.2, NEAR);
    let hit = 0;
    for (let k = 0; k < near.length; k++) {
      const v = near[k];
      if (v.hp <= 0 || v.inside || !isPlayer(game, v.owner) || !game.hostile(h.civ, v.owner)) continue;
      const d = Math.hypot(dxBetween(x, v.x), v.z - z);
      if (v.isUnit) {
        const def = ACTION_UNITS[v.type];
        if (!def || def.air && (v.altitude || 0) > .05 || d > S.r) continue;
        if (WOUND) WOUND(game, h, src, v, dmg * (1 - .4 * d / S.r)); hit++;
      } else if (d < S.r + .4) { if (WOUND) WOUND(game, h, src, v, dmg * .6); hit++; }
    }
    NEAR.length = 0;
    const t = tileAt(x, z);
    const placed = t >= 0 && h.cap - h.count > 0 ? mirePour(game, h, x, z, Math.min(S.pool, h.cap - h.count), 1) : 0;
    if (placed > 0) h.count += Math.round(placed);
    emit(game, { k: 'horde', o: 'sland', a: t, b: t, s: sid, bx: x, bz: z, r: S.r, d: hit, f: Math.round(placed) });
  }
}

/** A strain is gone (shot down, burned): the brute bursts back into the slick; the event for the client. */
function died(game, h, s, u) {
  const S = STRAINS[s.k];
  const x = u ? u.x : TILE_X[s.tile], z = u ? u.z : TILE_Z[s.tile];
  if (u && game.units.get(u.id) === u) game.units.delete(u.id);
  let spilled = 0;
  if (S.spill && h.cap - h.count > 0) { spilled = mirePour(game, h, x, z, Math.min(S.spill, h.cap - h.count), 1.2); h.count += Math.round(spilled); }
  emit(game, { k: 'horde', o: 'strain', a: s.tile, b: s.tile, s: s.uid, bx: r3(x), bz: r3(z), ty: 'die', d: STRAIN_KINDS.indexOf(s.k), f: Math.round(spilled) });
}
