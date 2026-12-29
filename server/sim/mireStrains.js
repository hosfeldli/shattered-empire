// THE MIRE'S STRAINS (fb/mire, 2026-12-28; the user: "Do a full overhaul on the mire visuals and gameplay";
// docs/blight/DESIGN.md §13, §14).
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
// mire2 (2026-12-28; the user: "additional enemies and modifiers that make it more difficult and fun ... it's impossible
// to lose once you survive the 2nd round"): three strains against the static defence that carried every run.
//   bulwark  THE SHIELD. A slow, plated mound that walks at the front of the main body. While it lives the mass round it
//            (within `ward`) takes x wardMul from every weapon: a turret wall grinds a warded tide slowly. Small arms
//            barely scratch it. Counter: anti-tank guns, artillery and tanks on the bulwark first; fire still burns the mass.
//   delver   THE TUNNELLER. Born at a hive, it digs at once and tunnels under the line (`dig` units a second, a moving
//            mound on the ground and the minimap) toward the defence's rear: the costliest structure behind the line
//            (production, artillery, supply). It surfaces beside it after a `rise` seconds tremor and erupts with a pool
//            of the Mire (`pool` + `poolPerWave` a wave), then smashes structures like a brute. Counter: a mobile reserve and
//            guns inside the walls; an infantry squad standing on the spot when it surfaces stuns it.
//   swarm    THE FLIERS. A cloud of winged tar that flies straight over walls (it never follows the flow field) at the
//            softest target in reach: guns, artillery, supply and production. It is a low-flying target (def.lowair): only
//            anti-aircraft guns, flak, autocannons and machine guns hit it well. It hangs over its target and eats it. Counter:
//            anti-aircraft guns and machine guns covering the rear.
//
// How many: at the start of a wave (horde.js startWave) every living hive or Heart that feeds it gives `perHive` of each
// strain from its wave (`from`), one more each `every` waves, at most `max` alive; their worth (`worth` creatures each)
// comes off the wave's mass so the director's sizing is not exceeded. The wave director's siege grade (hordeDirector.js
// d.sg, 0-10: it rises each wave the defence loses almost nothing and falls when it bleeds) adds `sg` x grade more of each
// and raises the cap by the grade: a turtle that cannot be hurt by mass meets more breakers, shields, tunnellers and
// fliers. Their health grows `hpWave` a wave past their first (at most hpMax): a late wall meets late strains. Brutes and
// bulwarks come with the main body and the crest, spitters, delvers and swarms with the main body (horde.js beats). The
// first time a strain comes, every defender is told its counter. The wave's mutations (mireMutations.js) can double them.
//
// Movement: no pathfinding and no per-creature steering of the old roster: a walking strain steps hex to hex along the
// shared flow fields (hordeCreatures.js: the 'hard' field for brutes and bulwarks, the 'soft' one for spitters and
// surfaced delvers) at its pace (the wave's h.mSpeed, slowed in forest and water like the mass); a swarm flies straight
// and a digging delver tunnels straight. Burning ground hurts what walks on it.
//
// State: h.st (saved with the horde): { seen (bitmask of the kinds announced), list [{ uid, k, tile, ph, at, ax, az, tgt,
// ready, hx, hz, half }], sg [[uid, x, z, at, dmg]] globs in flight }. A digging delver has uid 0 and its position in
// (ax, az), its goal in (hx, hz). Each strain above ground is an ordinary Blight unit (types blight_brute, ...) outside
// h.live (like a knot: never a mover), so targeting, fog, the AI and every weapon work unchanged; hordePacks.hordeHit
// scores its death. h.ward (transient) holds the living bulwarks' positions for hordePacks.hordeWard. Cost: at most
// 40 + 5 x grade strains; a target query each half second each; no per-tick allocation in steady state. Determinism: no
// randomness (hashes of the unit id and the tick).

import { NB } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { MIRE, isMire, mirePour, mireState } from './mire.js';
import { EFFECT, MUT, mutOn } from './mireMutations.js';
import { tideNotify } from './tideNotices.js';   // fb/tidemass: the Tide's alerts are silent

export const STRAIN_KINDS = ['brute', 'spitter', 'bulwark', 'delver', 'swarm'];
export const STRAIN_TYPES = { brute: 'blight_brute', spitter: 'blight_spitter', bulwark: 'blight_bulwark', delver: 'blight_delver', swarm: 'blight_swarm' };

/** Tuning (veteran, wave 1; h.mHp / h.mDmg scale health and damage like every Mire creature). Distances in world units. */
export const STRAINS = {
  brute: { from: 3, perHive: 1, every: 8, max: 10, sg: .8, hp: 420, speed: .78, worth: 60, reach: 1.1, reachB: 1.5, windup: .9, cd: 2.6, dmg: 40, vsB: 3.4,
    slamR: .9, spill: 30, burn: .06 },
  spitter: { from: 5, intro: 4, perHive: 1, every: 10, max: 8, sg: .5, hp: 150, speed: .9, worth: 30, range: 6.5, near: 1.2, windup: 1.1, cd: 5.2, flight: 1.5, dmg: 28, r: .85,
    pool: 14, burn: .12 },
  // mire2: the bulwark wards the mass round it (hordePacks.hordeWard); it has no blow of its own
  bulwark: { from: 6, intro: 5, perHive: 1, every: 9, max: 5, sg: .45, hp: 950, speed: .58, worth: 90, ward: 2.6, wardMul: .4, spill: 45, burn: .04 },
  // mire2: the delver tunnels to the rear (dig), surfaces after a tremor (rise) with a pool of the Mire, then breaks like a brute
  delver: { from: 7, intro: 6, perHive: 1, every: 8, max: 6, sg: .5, hp: 340, speed: .85, worth: 70, dig: 1.5, rise: 2.6, pool: 90, poolPerWave: 6, poolMax: 360, reach: 1.1, reachB: 1.5,
    windup: .8, cd: 2.4, dmg: 32, vsB: 3, slamR: .85, spill: 20, burn: .08, stun: 2.5 },
  // mire2: the swarm flies straight over walls at soft targets and eats them (dps a second within r); a low aircraft
  swarm: { from: 6, perHive: 1, every: 7, max: 10, sg: .6, hp: 150, speed: 1.7, worth: 40, r: .95, dps: 7, vsB: 1.5, reach: 14, alt: .55, spill: 0, burn: .2 },
  think: 5,           // ticks between target checks (a half second)
  hpWave: .035,       // health a wave past a strain's first wave (x h.mHp)
  hpMax: 2.2,
};
const BIT = { brute: 1, spitter: 2, bulwark: 4, delver: 8, swarm: 16 };
const NOTICE = {
  brute: ['Brute', 'A Brute walks with the tide and smashes your walls and guns. Small arms barely scratch it: bring anti-tank weapons and tanks, and kill it before it reaches the line.'],
  spitter: ['Spitter', 'Spitters hang back in the slick and lob tar over it at your troops and guns; the tar lands alive. Outrange them with artillery and mortars, or move off the marked ground.'],
  bulwark: ['Bulwark', 'A plated Bulwark leads the tide and shields the mass round it from your fire. Kill it first: anti-tank guns, artillery and tanks. Fire still burns what it shields.'],
  delver: ['Delver', 'A Delver is tunnelling under your line toward your rear. Watch the moving mound: it surfaces with a pool of tar beside your guns and factories. Keep a mobile reserve inside the walls.'],
  swarm: ['Swarm', 'A Swarm flies straight over your walls at your guns and factories. Only anti-aircraft guns, flak, autocannons and machine guns bring it down well.'],
};
const PH_WALK = 0, PH_WIND = 1, PH_DIG = 2, PH_RISE = 3;
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const NEAR = [];
// what a swarm or a delver goes for, by building type: a gun, a factory or the supply behind the line (more is better);
// never the line itself (walls, gates, the turrets and bunkers the tide already meets)
const FRONT = new Set(['city_turret', 'guard_post', 'bunker', 'turret']);
const REAR_OF = (type) => {
  const d = ACTION_BUILDINGS[type];
  if (!d || d.wall || d.passable || FRONT.has(type)) return 0;
  return (d.cost?.materials || 0) + (d.cost?.energy || 0) + (type === 'town' ? -400 : 0);
};

let SPAWN = null, WOUND = null;
/** Installs the unit factory (horde.js spawnCreature as a knot) and the strike (hordeCreatures.wound). */
export function strainHooks(spawn, wound) { SPAWN = spawn; WOUND = wound; }

const isPlayer = (game, o) => { const c = game.civs[o]; return !!c && !c.horde && !c.isRebel; };

/** The strains' saved state (h.st). */
export function strainState(h) { return h.st ??= { seen: 0, list: [], sg: [] }; }

/** Strains alive (they count toward the wave: horde.js phaseStep); a digging delver counts. */
export const strainsLeft = (h) => (h?.st ? h.st.list.length : 0);

/** Removes every strain and glob (tests and tools, like mireClear). No kills are credited. */
export function strainClear(game, h) {
  if (!h?.st) return;
  for (const s of h.st.list) { const u = s.uid ? game.units.get(s.uid) : null; if (u) game.units.delete(u.id); }
  h.st.list.length = 0; h.st.sg.length = 0;
  if (h.ward) h.ward.length = 0;
}

/** The director's siege grade (hordeDirector.js d.sg): 0 off the director. */
const gradeOf = (h) => Math.max(0, h?.dir?.sg || 0);

/**
 * How many of each strain a wave brings from `nests` living hives (and the Heart): one entry per STRAIN_KINDS. None
 * before a strain's wave; one more a nest each `every` waves and `sg` more per siege grade; never more than `max`
 * (+ the grade) alive with those already in the field. The wave's mutations: Swollen Hives doubles them, Night of the
 * Swarm brings three times the swarms (and from wave 4).
 */
export function strainsFor(h, wave, nests) {
  const st = strainState(h);
  const alive = { brute: 0, spitter: 0, bulwark: 0, delver: 0, swarm: 0 };
  for (const s of st.list) alive[s.k]++;
  const grade = gradeOf(h), doubled = mutOn(h, MUT.hives), swarmed = mutOn(h, MUT.swarm);
  return STRAIN_KINDS.map((k) => {
    const S = STRAINS[k];
    const from = k === 'swarm' && swarmed ? Math.min(S.from, 4) : S.from;
    if (nests <= 0) return 0;
    // fb/tidemass (2026-12-29; the user: "I haven't seen the new enemies"): a strain's introduction. From its `intro` wave
    // (before its full `from` one) a wave brings one specimen, whatever the nests, so every kind turns up by wave 6 and is
    // announced (a banner and a ping on the client) before it comes in numbers
    if (wave < from) return S.intro && wave >= S.intro ? Math.max(0, Math.min(1, S.max - alive[k])) : 0;
    let want = nests * (S.perHive + Math.floor((wave - from) / S.every)) + Math.floor(grade * S.sg);
    if (doubled) want = Math.ceil(want * EFFECT.hives);
    if (k === 'swarm' && swarmed) want *= 3;
    const cap = S.max + grade + (k === 'swarm' && swarmed ? S.max : 0);
    return Math.max(0, Math.min(want, cap - alive[k]));
  });
}

/** The creatures a strain is worth (its share of the wave's mass). */
export const strainWorth = (k) => STRAINS[k].worth;

/** A strain's health on a wave: its base x h.mHp, growing past its first wave. */
export function strainHp(h, k, wave) {
  const S = STRAINS[k];
  return r2(S.hp * (h.mHp || 1) * Math.min(STRAINS.hpMax, 1 + STRAINS.hpWave * Math.max(0, wave - S.from)));
}

/** A wave group rose (horde.js spawnGroups): the strains it carries (g.st, one count per kind) step out of its pool. */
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
      if (k === 'delver') { dig(game, h, st, x, z, t); continue; }
      const u = born(game, h, k, x, z, t);
      if (!u) continue;
      st.list.push({ uid: u.id, k, tile: t, ph: PH_WALK, at: 0, ax: 0, az: 0, tgt: 0, ready: r2(game.time + 1.5), hx: 0, hz: 0, half: 0 });
      emit(game, { k: 'horde', o: 'strain', a: t, b: t, s: u.id, bx: x, bz: z, ty: 'born', d: ki });
      announce(game, st, k, t);
    }
  }
  g.st = undefined;
}

/** A strain's unit at (x, z) with its wave's health (a swarm flies). */
function born(game, h, k, x, z, t, hpMul = 1) {
  const hp = r2(strainHp(h, k, h.wave) * hpMul);
  const u = SPAWN(game, h, STRAIN_TYPES[k], 1, x, z, hp);
  if (!u) return null;
  u.hp = hp; u.maxHp = hp; u.n = 1; u.wave = h.wave; u.tile = t;
  if (k === 'swarm') u.altitude = STRAINS.swarm.alt;
  return u;
}

function announce(game, st, k, t) {
  if (st.seen & BIT[k]) return;
  st.seen |= BIT[k];
  for (const c of game.civs) if (!c.horde && c.alive) tideNotify(game, c.id, NOTICE[k][1], { kind: 'warning', level: 'major', title: NOTICE[k][0], tile: t });
}

/** A delver digs in at (x, z): it tunnels to the defence's rear (rearTarget), with no unit until it surfaces. */
function dig(game, h, st, x, z, t) {
  const goal = rearTarget(game, h, x, z, 60);
  if (!goal) {   // nothing behind a line: it walks with the tide like a brute instead
    const u = born(game, h, 'delver', x, z, t);
    if (!u) return;
    st.list.push({ uid: u.id, k: 'delver', tile: t, ph: PH_WALK, at: 0, ax: 0, az: 0, tgt: 0, ready: r2(game.time + 1.5), hx: 0, hz: 0, half: 0 });
    emit(game, { k: 'horde', o: 'strain', a: t, b: t, s: u.id, bx: x, bz: z, ty: 'born', d: 3 });   // fb/tidemass: was silent
    announce(game, st, 'delver', t);
    return;
  }
  // it comes up beside its goal, on the side it came from (never inside the structure)
  const dx = dxBetween(goal.x, x), dz = z - goal.z, len = Math.hypot(dx, dz) || 1;
  const hx = r3(wrapX(goal.x + dx / len * 1.6)), hz = r3(goal.z + dz / len * 1.6);
  st.list.push({ uid: 0, k: 'delver', tile: t, ph: PH_DIG, at: 0, ax: x, az: z, tgt: goal.id, ready: 0, hx, hz, half: 0 });
  emit(game, { k: 'horde', o: 'strain', a: t, b: tileAt(hx, hz), s: 0, bx: x, bz: z, ax: hx, az: hz, ty: 'dig', d: 3 });
  announce(game, st, 'delver', t);
}

/**
 * The rear a swarm or a delver goes for: the player structure (not a field work, wall or wire) of the most value within
 * `reach` of (x, z), discounted by distance (a third of the value lost over the reach). One pass over the buildings.
 */
function rearTarget(game, h, x, z, reach) {
  let best = null, bs = 0;
  for (const b of game.buildings.values()) {
    if (!(b.hp > 0) || !isPlayer(game, b.owner)) continue;
    const v = REAR_OF(b.type);
    if (v <= 0) continue;
    const d = Math.hypot(dxBetween(x, b.x), b.z - z);
    if (d > reach) continue;
    const score = v * (1 - d / reach * .35);
    if (score > bs || score === bs && best && b.id < best.id) { bs = score; best = b; }
  }
  return best;
}

// ------------------------------------------------------------------ the step

/** One tick of the strains and their globs (horde.js hordeStep, after the Mire's step). */
export function strainStep(game, h) {
  if (!isMire(h) || !h.st) return;
  const st = h.st, time = game.time;
  if (st.sg.length) globsStep(game, h, st);
  const ward = h.ward ??= [];
  ward.length = 0;
  if (!st.list.length) return;
  const m = mireState(h);
  for (let i = 0; i < st.list.length; i++) {
    const s = st.list[i];
    if (s.ph === PH_DIG || s.ph === PH_RISE) { if (tunnel(game, h, st, s)) st.list.splice(i--, 1); continue; }
    const u = game.units.get(s.uid);
    if (!u || u.hp <= 0) { died(game, h, s, u); st.list.splice(i--, 1); continue; }
    const S = STRAINS[s.k];
    // burning ground: a share of its health a second (a swarm flies over it)
    if (s.k !== 'swarm' && u.tile >= 0 && m.FIRE[u.tile]) {
      u.hp = r2(Math.max(0, u.hp - u.maxHp * S.burn * .1));
      u.lastCombat = time;
      if (u.hp <= 0) { died(game, h, s, u); st.list.splice(i--, 1); continue; }
    }
    s.tile = u.tile;
    if (s.k === 'bulwark') { ward.push(u.x, u.z); walk(game, h, m, s, u, S); continue; }
    if (s.k === 'swarm') { fly(game, h, s, u, S); continue; }
    if (s.ph === PH_WIND) {
      if (time >= s.at) { if (s.k === 'spitter') spit(game, h, st, s, u); else slam(game, h, s, u); s.ph = PH_WALK; s.ready = r2(time + S.cd); }
      continue;
    }
    // a target in reach (every half second, staggered by id): wind up the blow
    if (time >= s.ready && (game.tickN + s.uid) % STRAINS.think === 0) {
      const v = s.k === 'spitter' ? spitTarget(game, h, m, u) : bruteTarget(game, h, u, S);
      if (v) { windup(game, h, s, u, v); continue; }
    }
    // hold while a target is in reach (a spitter stands and shoots); else walk the flow field
    if (s.tgt && s.k === 'spitter' && inRange(game, u, s.tgt, S.range)) { u.speed = 0; u.vx = 0; u.vz = 0; continue; }
    s.tgt = 0;
    walk(game, h, m, s, u, S);
  }
}

const inRange = (game, u, id, r) => { const v = game.units.get(id) || game.buildings.get(id); return !!v && v.hp > 0 && Math.hypot(dxBetween(u.x, v.x), v.z - u.z) <= r; };

/** One tick of walking: toward the centre of the next hex along the flow field (brutes and bulwarks the hard one). */
function walk(game, h, m, s, u, S) {
  const t = u.tile;
  if (t < 0) return;
  const hard = s.k === 'brute' || s.k === 'bulwark';
  const f = hard ? h.fields.hard || h.fields.soft : h.fields.soft || h.fields.hard;
  const d = f ? f[t] : 7;
  if (d >= 6) { u.speed = 0; u.vx = 0; u.vz = 0; return; }
  const n = NB[t * 6 + d];
  if (n < 0 || m.BLOCK[n] && !m.OBS[n]) { u.speed = 0; return; }
  const tx = TILE_X[n], tz = TILE_Z[n];
  const dx = dxBetween(u.x, tx), dz = tz - u.z, len = Math.hypot(dx, dz);
  if (len < 1e-4) return;
  // in forest, marsh and water the strains slow as the mass does; on the rot they hurry like it
  const pace = S.speed * (h.mSpeed || 1) * (m.PACE[t] || 1) * (h.blight?.[t] ? MIRE.rot : 1);
  move(u, dx / len, dz / len, Math.min(len, pace * .1), pace);
}

function move(u, ux, uz, step, pace) {
  u.x = r3(wrapX(u.x + ux * step)); u.z = r3(u.z + uz * step);
  u.vx = r3(ux * pace); u.vz = r3(uz * pace); u.speed = r2(pace);
  u.yaw = r3(Math.atan2(ux, uz));
  const nt = tileAt(u.x, u.z);
  if (nt >= 0) u.tile = nt;
}

/**
 * A swarm: re-picks the softest target in reach each half second (rearTarget: structures; else the nearest armed ground
 * unit), flies straight at it over everything and, over it, eats what stands within r (dps a second, structures x vsB),
 * in half-second bites.
 */
function fly(game, h, s, u, S) {
  const time = game.time;
  let v = s.tgt ? game.buildings.get(s.tgt) || game.units.get(s.tgt) : null;
  if (v && !(v.hp > 0)) v = null;
  if ((game.tickN + s.uid) % STRAINS.think === 0 && (!v || !v.isUnit)) {
    const b = rearTarget(game, h, u.x, u.z, S.reach);
    v = b || v || nearestUnit(game, u, S.reach);
    s.tgt = v ? v.id : 0;
  }
  if (!v) { s.tgt = 0; walk(game, h, mireState(h), s, u, S); return; }
  const dx = dxBetween(u.x, v.x), dz = v.z - u.z, len = Math.hypot(dx, dz);
  const pace = S.speed * (h.mSpeed || 1);
  if (len > .35) move(u, dx / len, dz / len, Math.min(len - .3, pace * .1), pace);
  else { u.speed = 0; u.vx = 0; u.vz = 0; }
  u.target = len < S.r + .6 ? v.id : 0;
  if (len > S.r + .6 || time < s.ready) return;
  s.ready = r2(time + .5);
  const dmg = S.dps * .5 * (h.mDmg || 1);
  const near = game.targets.query(u.x, u.z, S.r + 1, NEAR);
  let hit = 0;
  for (let i = 0; i < near.length; i++) {
    const w = near[i];
    if (w.hp <= 0 || w.inside || !isPlayer(game, w.owner) || !game.hostile(u.owner, w.owner)) continue;
    const d = Math.hypot(dxBetween(u.x, w.x), w.z - u.z);
    if (w.isUnit) {
      const def = ACTION_UNITS[w.type];
      if (!def || def.air && (w.altitude || 0) > .05 || d > S.r) continue;
      if (WOUND) WOUND(game, h, u, w, dmg); hit++;
    } else if (d < S.r + .5) { if (WOUND) WOUND(game, h, u, w, dmg * S.vsB); hit++; }
  }
  NEAR.length = 0;
  if (hit && (game.tickN + s.uid) % 20 === 0) emit(game, { k: 'horde', o: 'swarm', a: u.tile, b: u.tile, s: u.id, bx: u.x, bz: u.z, d: hit });
}

function nearestUnit(game, u, reach) {
  const near = game.targets.query(u.x, u.z, reach, NEAR);
  let best = null, bd = Infinity;
  for (let i = 0; i < near.length; i++) {
    const v = near[i];
    if (!v.isUnit || v.hp <= 0 || v.inside || !isPlayer(game, v.owner) || !game.hostile(u.owner, v.owner)) continue;
    const def = ACTION_UNITS[v.type];
    if (!def || def.air && (v.altitude || 0) > .05) continue;
    const d = Math.hypot(dxBetween(u.x, v.x), v.z - u.z);
    if (d < bd || d === bd && v.id < best.id) { bd = d; best = v; }
  }
  NEAR.length = 0;
  return best;
}

/**
 * A delver under the ground: it tunnels straight at its spot (dig units a second; its goal re-read once a second: a
 * goal that fell gives way to the next rear target); there it trembles for `rise` seconds (a ring on the spot: the
 * 'strain' event ty 'rise'), then erupts: its unit and a pool of the Mire. True when it is gone (nothing left to dig to).
 */
function tunnel(game, h, st, s) {
  const S = STRAINS.delver, time = game.time;
  if (s.ph === PH_DIG) {
    if (game.tickN % 10 === (s.tile & 7)) {
      const goal = game.buildings.get(s.tgt);
      if (!goal || !(goal.hp > 0)) {
        const next = rearTarget(game, h, s.ax, s.az, 40);
        if (!next) return surface(game, h, st, s, s.ax, s.az);
        const dx = dxBetween(next.x, s.ax), dz = s.az - next.z, len = Math.hypot(dx, dz) || 1;
        s.tgt = next.id; s.hx = r3(wrapX(next.x + dx / len * 1.6)); s.hz = r3(next.z + dz / len * 1.6);
      }
    }
    const dx = dxBetween(s.ax, s.hx), dz = s.hz - s.az, len = Math.hypot(dx, dz);
    const step = Math.min(len, S.dig * .1);
    if (len > 1e-3) { s.ax = r3(wrapX(s.ax + dx / len * step)); s.az = r3(s.az + dz / len * step); }
    const t = tileAt(s.ax, s.az);
    if (t >= 0) s.tile = t;
    if (len - step < .05) {
      s.ph = PH_RISE; s.at = r2(time + S.rise);
      emit(game, { k: 'horde', o: 'strain', a: s.tile, b: s.tile, s: 0, bx: s.ax, bz: s.az, ty: 'rise', d: 3, f: S.rise });
      const team = game.civs[game.buildings.get(s.tgt)?.owner]?.team;
      for (const c of game.civs) if (!c.horde && c.alive && (team == null || c.team === team))
        tideNotify(game, c.id, 'A Delver is breaking the surface inside your lines.', { kind: 'warning', level: 'major', title: 'Delver', tile: s.tile });
    }
    return false;
  }
  if (time < s.at) return false;
  return surface(game, h, st, s, s.ax, s.az);
}

/** The delver comes up at (x, z): its unit, a pool of the Mire round it; an infantry squad on the spot stuns it. */
function surface(game, h, st, s, x, z) {
  const S = STRAINS.delver, t = tileAt(x, z);
  if (t < 0) return true;
  const u = born(game, h, 'delver', x, z, t);
  if (!u) return true;
  const n = Math.min(S.poolMax, S.pool + S.poolPerWave * Math.max(0, h.wave - S.from));
  const placed = h.cap - h.count > 0 ? mirePour(game, h, x, z, Math.min(n, h.cap - h.count), 1.4) : 0;
  if (placed > 0) h.count += Math.round(placed);
  // troops waiting on the spot: it comes up into their bayonets and reels (no blow for `stun` seconds)
  let guard = 0;
  const near = game.targets.query(x, z, 1.6, NEAR);
  for (let i = 0; i < near.length; i++) { const v = near[i]; if (v.isUnit && v.hp > 0 && isPlayer(game, v.owner) && ACTION_UNITS[v.type]?.move === 'infantry' && ACTION_UNITS[v.type].weapon) guard++; }
  NEAR.length = 0;
  s.uid = u.id; s.tile = t; s.ph = PH_WALK; s.tgt = 0; s.ready = r2(game.time + (guard ? S.stun : .6));
  emit(game, { k: 'horde', o: 'strain', a: t, b: t, s: u.id, bx: x, bz: z, ty: 'erupt', d: 3, f: Math.round(placed) });
  return false;
}

/** A breaker's target (brute, surfaced delver): a player structure within reachB of it, else a ground unit in reach. */
function bruteTarget(game, h, u, S) {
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
  const S = STRAINS[s.k], time = game.time, spitter = s.k === 'spitter';
  s.ph = PH_WIND; s.at = r2(time + S.windup); s.tgt = v.id;
  // a breaker slams where the target stands (a ring round the blow); the spitter aims at the target's spot now: a unit
  // that moves off the reticle is missed
  const bx = !spitter ? r3(wrapX(u.x + dxBetween(u.x, v.x) * .6)) : r3(v.x), bz = !spitter ? r3(u.z + (v.z - u.z) * .6) : r3(v.z);
  s.ax = bx; s.az = bz;
  u.speed = 0; u.vx = 0; u.vz = 0; u.target = v.id;
  u.yaw = r3(Math.atan2(dxBetween(u.x, v.x), v.z - u.z));
  const b = tileAt(bx, bz);
  emit(game, { k: 'horde', o: 'windup', a: u.tile, b: b >= 0 ? b : u.tile, s: u.id, t: v.id, ty: spitter ? 'spit' : 'slam', ax: u.x, az: u.z, bx, bz,
    r: spitter ? S.r : S.slamR, f: S.windup });
}

/** A breaker's blow (brute, delver): everything of the players within slamR of its aim, the target structure x vsB. */
function slam(game, h, s, u) {
  const S = STRAINS[s.k];
  const dmg = S.dmg * (h.mDmg || 1) * (s.half ? .55 : 1);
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

/**
 * A strain is gone (shot down, burned): breakers and bulwarks burst back into the slick; the event for the client.
 * Splitting Dead (mireMutations.js): the tar spill is three times as big, and a whole brute splits into two half brutes.
 */
function died(game, h, s, u) {
  const S = STRAINS[s.k], split = mutOn(h, MUT.split);
  const x = u ? u.x : TILE_X[s.tile], z = u ? u.z : TILE_Z[s.tile];
  if (u && game.units.get(u.id) === u) game.units.delete(u.id);
  let spilled = 0;
  const spill = (S.spill || 0) * (split ? 3 : 1) + (split && s.k === 'spitter' ? 20 : 0);
  if (spill && h.cap - h.count > 0) { spilled = mirePour(game, h, x, z, Math.min(spill, h.cap - h.count), 1.2); h.count += Math.round(spilled); }
  emit(game, { k: 'horde', o: 'strain', a: s.tile, b: s.tile, s: s.uid, bx: r3(x), bz: r3(z), ty: 'die', d: STRAIN_KINDS.indexOf(s.k), f: Math.round(spilled) });
  if (split && s.k === 'brute' && !s.half && SPAWN) {
    const st = strainState(h);
    for (let i = 0; i < 2; i++) {
      const a = (s.uid * .7 + i * Math.PI) % (Math.PI * 2), px = r3(wrapX(x + Math.sin(a) * .5)), pz = r3(z + Math.cos(a) * .5), t = tileAt(px, pz);
      if (t < 0) continue;
      const v = born(game, h, 'brute', px, pz, t, .4);
      if (!v) continue;
      st.list.push({ uid: v.id, k: 'brute', tile: t, ph: PH_WALK, at: 0, ax: 0, az: 0, tgt: 0, ready: r2(game.time + 1), hx: 0, hz: 0, half: 1 });
      emit(game, { k: 'horde', o: 'strain', a: t, b: t, s: v.id, bx: px, bz: pz, ty: 'split', d: 0 });
    }
  }
}

/**
 * The digging delvers for the wire (horde.js wireOf 'sd'): [x, z, goal x, goal z, phase 0 digging / 1 rising, tenths of
 * a second left in the rise]. Undefined when none dig.
 */
export function strainsWire(game, h) {
  if (!h?.st?.list.length) return undefined;
  let out;
  for (const s of h.st.list) {
    if (s.ph !== PH_DIG && s.ph !== PH_RISE) continue;
    (out ??= []).push([s.ax, s.az, s.hx, s.hz, s.ph === PH_RISE ? 1 : 0, s.ph === PH_RISE ? Math.max(0, Math.round((s.at - game.time) * 10)) : 0]);
  }
  return out;
}
