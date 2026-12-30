// THE MIRE'S MOVES (miremoves lane, Round 2 of the fun-and-visuals plan, 2026-12-22; docs/blight/DESIGN.md §11).
//
// The Mire is one density field (mire.js) that flows at the nearest target, so on its own every wave plays the same. The
// wave director (hordeDirector.movesFor) now gives each wave a number of moves on its tension curve (none on the breather
// wave, one on the build-up waves, two or three on the surge; the tiers raise it), and this module plays them out. Every
// move is telegraphed (DESIGN.md §1: about 1.5-4 s with a marker before it hurts) and has a specific counter:
//
//   flank   FLANK SURGE. The defenders' strength is measured per approach (eight sectors round their structures: army,
//           defences and works at health); the mass splits and the half on the weak side swings round the perimeter at
//           a run to the weakest approach near the front, then attacks there. Tell: 4 s of the slick rippling and leaning
//           that way, with an arrow on the ground. Counter: a mobile reserve, defences on every approach.
//   breach  BREACH PILE. The Mire picks the stretch of the line it presses hardest (a structure with the most mass in
//           front of it), stops there and piles: the mass round it streams in and barely spreads, so the mound rises
//           layer by layer. When it stands `crest` layers tall and has stood 9 s it overtops: most of it is thrown over the line into the
//           ground behind, and the structure takes the weight. Tell: 3 s of the mound rising and writhing with a ring
//           marker, then the pile itself (the marker fills toward the crest). Counter: artillery or a fire line on the
//           mound (blasts and fire kill shares of each hex: a pile loses most); a pile cut under 45 % of its peak collapses.
//   lunge   TENDRIL LUNGE. An exposed target (artillery, a support or air-defence vehicle, an engineer, or any isolated
//           unit, with no infantry screen within 1.6) 2.5-8 units from dense slick: the slick bulges toward it for 1.5 s,
//           then a fast arm of creatures shoots out, strikes everything round the aim point and stays there as a pool.
//           Counter: keep the guns behind an infantry screen (a screened target is never picked), fire at the bulge (a
//           bulge shot under 60 creatures fizzles), or move the target (the arm lands where it aimed).
//   volley  TAR VOLLEY (from wave 12). A pile at least 2 layers tall coils for 2.5 s and flings three globs of tar at
//           a structure 4-13 units off that the slick has not reached (behind the walls); they burst on it and the tar
//           in them lands alive. Counter: artillery on the piles (a pile cut under half fizzles).
//
// The burrowing ambush the brief lists already exists (horde.js 'burrow' groups with their tremor warning) and the Worm
// leaps lines (mireWorm.js); spore fog is left for later (it needs the fog lane's vision model).
//
// How it acts on the field: no per-creature work. A live move is a zone (a circle or a band round the defence) that
// mire.js advect asks per moving hex (the MV hook: a flow direction override, run faster, pile up). Zones are a pure
// function of the saved move records and the time (rebuilt at the start of each mire step), so a restored match moves
// exactly like the live one. The one-off transfers (a crest, an arm, a glob) take mass out of hexes and pour it in
// elsewhere (mire.js mireTake / mirePour). A move's search runs once per attempt (every few seconds while the wave wants
// one): one pass over the field's active hexes, the player structures and units.
//
// State: h.mv (plain, saved with the horde state): the wave's plan, the live moves, the kinds announced so far and the
// per-kind record (fired, landed, beaten, value cost the defenders). Wire: 'mv' (movesWire). Determinism: no randomness
// but hashes of the game seed, the wave and the move sequence.

import { NB, disk } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { hash2 } from './rng.js';
import { MIRE, mireMoveHooks, mirePour, mireTake, mireThreats } from './mire.js';
import { directed, movesFor } from './hordeDirector.js';
import { ENEMY_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names
import { tideNotify } from './tideNotices.js';   // fb/tidemass: the Tide's alerts are silent

export const KINDS = ['flank', 'breach', 'lunge', 'volley'];

/** Tuning (veteran; the tiers scale the count and the gap, h.mDmg the blows). Distances in world units (a hex is 1.73). */
export const MOVES = {
  unlock: { flank: 3, lunge: 4, breach: 7, volley: 12 },   // the first wave each kind may come on
  first: 12,           // seconds into a wave before its first move (+ up to 6, hashed)
  gap: { recruit: 24, veteran: 16, nightmare: 12, apocalypse: 10 },   // seconds between the starts of a wave's moves
  retry: 3,            // seconds before the next attempt when no move found a target
  patience: 4,         // attempts a flank waits for another kind while flanks outnumber the rest (tryStart)
  live: 2,             // moves at once at most
  watch: 10,           // seconds after a move ends that the defenders' losses round it still count against it
  flank: { tell: 4, act: 22, actPerWave: .4, actMax: 36, minMass: 350, near: 20, band: [1, 26], swing: .61, stop: .42, fast: 1.35, reach: 9 },
  breach: { tell: 3, build: 9, pile: 24, r: 6, near: 4, minMass: 420, crestMin: 3, crestOver: 1.6, crestMax: 7, share: .65, behind: 3.6, hit: .55, collapse: .45, after: 6, reach: 7 },
  lunge: { tell: 1.5, min: 2.5, max: 8, r: 2, dense: 1.2, share: .45, fizzle: 60, base: 120, perWave: 10, cap: 600, dmg: .3, aim: 1, track: 2, screen: 1.6, alone: 2.5, arm: 1, reach: 2.5 },
  volley: { tell: 2.5, layers: 2, min: 4, max: 13, globs: 3, flight: 1.8, dmg: 70, perWave: .05, mass: 35, massPerWave: 1, r: .9, fizzle: .5, reach: 2 },
};

/** The units a tendril goes for first (guns, support vehicles, engineers). */
const PRIZE = new Set(['mortar_team', 'field_gun', 'sp_artillery', 'missile_battery', 'air_defense', 'repair_drone_team', 'engineer', 'anti_armor']);
const NOTICE = {
  flank: ['Flank surge', `${ENEMY_NAME} is splitting to swing round to your weakest side. Counter: hold a mobile reserve and defend every approach, not only the front.`],
  breach: ['Breach pile', `${ENEMY_NAME} is piling up against one stretch of your line to climb over it. Counter: shell or burn the mound before it crests.`],
  lunge: ['Tendril lunge', 'The slick is bulging toward an exposed gun or support unit to lash out at it. Counter: keep guns behind an infantry screen and fire at the bulge.'],
  volley: ['Tar volley', 'A tall pile of the tide is coiling to fling tar over your walls. Counter: put artillery on the piles.'],
};
const PH_TELL = 0, PH_ACT = 1, PH_AFTER = 2, PH_DONE = 3;
const HEX = 1.73;
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const val = (cost) => (cost?.materials || 0) + (cost?.energy || 0);

let WOUND = null;
/** Installs the strike (hordeCreatures.wound; horde.js, avoiding an import cycle). */
export function movesHooks(wound) { WOUND = wound; }

// ------------------------------------------------------------------ state and the plan

/** The moves' saved state (h.mv). */
export function movesState(h) {
  return h.mv ??= { seq: 0, wave: 0, left: 0, next: 0, used: 0, seen: 0, miss: 0, list: [], st: {} };
}

/** Per-kind record: [fired, landed, beaten, value the defenders lost to it]. */
function statOf(mv, k) { return mv.st[k] ??= [0, 0, 0, 0]; }

const seedOf = (game) => (game.seed ?? 1) | 0;
const hashOf = (game, h, a, b) => hash2(h.wave * 131 + a, b, seedOf(game) ^ 0x5bd1e995);

/** Wave start (horde.js startWave, co-op modes): the director's count of moves for this wave and when the first comes. */
export function movesPlan(game, h, time, finale = false) {
  const mv = movesState(h);
  mv.wave = h.wave; mv.used = 0;
  mv.left = directed(h) ? movesFor(h.wave, h.diff, finale, hashOf(game, h, 1, 7)) : 0;
  mv.next = r2(time + MOVES.first + 6 * hashOf(game, h, 2, 11));
}

// ------------------------------------------------------------------ the step

/** Every tick after the Mire's step (horde.js hordeStep): the live moves advance; a wave that wants one tries to start it. */
export function movesStep(game, h) {
  const mv = h.mv;
  if (!mv || !h.m) return;
  const time = game.time;
  for (let i = 0; i < mv.list.length; i++) {
    const e = mv.list[i];
    if (e.ph === PH_DONE) {
      if (time >= e.end + MOVES.watch) { fold(mv, e); mv.list.splice(i--, 1); }
      continue;
    }
    if (e.k === 'flank') stepFlank(game, h, e, time);
    else if (e.k === 'breach') stepBreach(game, h, e, time);
    else if (e.k === 'lunge') stepLunge(game, h, e, time);
    else stepVolley(game, h, e, time);
  }
  threatList(h, mv);
  if (mv.left <= 0 || h.phase !== 'wave' || mv.wave !== h.wave || time < mv.next || game.tickN % 5 !== 1) return;
  let live = 0;
  for (const e of mv.list) if (e.ph < PH_DONE) live++;
  if (live >= MOVES.live || h.m.total < 60) { mv.next = r2(time + MOVES.retry); return; }
  const e = tryStart(game, h, mv, time);
  if (!e) { mv.next = r2(time + MOVES.retry); return; }
  mv.left--; mv.used++;
  mv.next = r2(time + (MOVES.gap[h.diff] ?? MOVES.gap.veteran));
}

/**
 * h.moves (transient, rebuilt every step): the live flank surges, breach piles and tendril lunges where they will strike,
 * [{ x, z, n }] with n the creatures behind them, for the AI ally's lane threat (actionAIBlight.blightThreat, blightally).
 */
function threatList(h, mv) {
  const out = h.moves ??= [];
  out.length = 0;
  for (const e of mv.list) {
    if (e.ph > PH_ACT || e.k === 'volley') continue;
    out.push({ x: e.x, z: e.z, n: Math.max(60, Math.round(e.k === 'flank' ? (e.n || 0) * .5 : e.n || 0)) });
  }
}

/** A finished move's record folded into the per-kind stats (the move leaves the list). */
function fold(mv, e) {
  const s = statOf(mv, e.k);
  s[3] = Math.round(s[3] + (e.cost || 0));
}

function done(mv, e, time, outcome) {
  e.ph = PH_DONE; e.end = r2(time); e.out = outcome;
  const s = statOf(mv, e.k);
  if (outcome === 1) s[1]++; else if (outcome === 2) s[2]++;
}

/**
 * Starts a move of `kind` now if it finds a target (tests, the capture staging devFeedbackScenario 'fbmoves'): no plan, no
 * unlock, no gap. Returns the move record or null.
 */
export function movesForce(game, h, kind) {
  if (!h?.m || !KINDS.includes(kind)) return null;
  return tryStart(game, h, movesState(h), game.time, [kind]);
}

/**
 * The order the kinds are tried in: those not yet announced first (in unlock order), then the least used so far (a hashed
 * tie-break). A flank finds a target almost whenever the mass is near, the others need the right ground: so while the
 * flank surges outnumber the rest, a flank waits up to MOVES.patience attempts for one of the others to find its target.
 */
function tryStart(game, h, mv, time, only = null) {
  const open = only || KINDS.filter((k) => h.wave >= MOVES.unlock[k]);
  if (!open.length) return null;
  const fresh = open.filter((k) => !(mv.seen & (1 << KINDS.indexOf(k))));
  const rest = open.filter((k) => !fresh.includes(k));
  for (let i = rest.length - 1; i > 0; i--) { const j = Math.floor(hashOf(game, h, 3 + mv.seq, i) * (i + 1)); const t = rest[i]; rest[i] = rest[j]; rest[j] = t; }
  const used = (k) => statOf(mv, k)[0];
  rest.sort((a, b) => used(a) - used(b));   // stable: the shuffle breaks the ties
  const ctx = context(game, h);
  if (!ctx) return null;
  let others = 0;
  for (const k of KINDS) if (k !== 'flank') others += used(k);
  const wait = !only && open.length > 1 && used('flank') > others + 1 && (mv.miss || 0) < MOVES.patience;
  for (const k of [...fresh, ...rest]) {
    if (k === 'flank' && wait) continue;
    const e = k === 'flank' ? findFlank(game, h, ctx) : k === 'breach' ? findBreach(game, h, ctx) : k === 'lunge' ? findLunge(game, h, ctx) : findVolley(game, h, ctx);
    if (!e) continue;
    e.id = ++mv.seq; e.k = k; e.ph = PH_TELL; e.t0 = r2(time); e.cost = 0;
    mv.list.push(e);
    statOf(mv, k)[0]++;
    mv.miss = 0;
    announce(game, h, mv, e);
    return e;
  }
  if (wait) mv.miss = (mv.miss || 0) + 1;
  return null;
}

/** The tell: an event for the client (sound, ping) and, the first time a kind comes, a notice naming its counter. */
function announce(game, h, mv, e) {
  const tile = tileAt(e.x, e.z);
  emit(game, { k: 'horde', o: 'mmove', ty: e.k, a: tileAt(e.sx, e.sz), b: tile, ax: r3(e.sx), az: r3(e.sz), bx: r3(e.x), bz: r3(e.z), d: 0, f: e.tl, gl: 1 });
  const bit = 1 << KINDS.indexOf(e.k);
  if (mv.seen & bit) return;
  mv.seen |= bit;
  const [title, text] = NOTICE[e.k];
  for (const c of game.civs) if (!c.horde && c.alive) tideNotify(game, c.id, text, { kind: 'warning', level: 'critical', title, ...(tile >= 0 && { tile }) });
}

// ------------------------------------------------------------------ what the defence looks like (once per attempt)

const isPlayer = (game, o) => { const c = game.civs[o]; return !!c && !c.horde && !c.isRebel && c.alive; };

/**
 * The defence as a move reads it: the base the Mire is pressing (the headquarters with the most of its heavy masses round it) and
 * the player structures within CONTEXT_R of it, their centre and perimeter radius, the strength per approach (eight
 * sectors), the ground units, and the mass (total and its centroid) near that defence.
 */
const CONTEXT_R = 18, THREATS = [];
function context(game, h) {
  const m = h.m;
  const all = [], towns = [];
  for (const b of game.buildings.values()) {
    if (!(b.hp > 0) || b.tile < 0 || !isPlayer(game, b.owner) || !ACTION_BUILDINGS[b.type]) continue;
    all.push(b);
    if (b.type === 'town') towns.push(b);
  }
  if (!all.length) return null;
  // the base under pressure: the headquarters with the most of the heavy masses round it (nearer counts more)
  const threats = mireThreats(h, THREATS);
  let anchor = towns[0] || all[0], ap = 0;
  for (const b of towns.length ? towns : all) {
    let p = 0;
    for (const [x, z, n] of threats) {
      if (n < 150) continue;
      const d = Math.hypot(dxBetween(x, b.x), b.z - z);
      if (d < CONTEXT_R) p += n / (1 + d / 6);
    }
    if (p > ap + 1e-9) { ap = p; anchor = b; }
  }
  let sx = 0, sz = 0, sw = 0;
  const builds = [];
  for (const b of all) {
    if (Math.hypot(dxBetween(anchor.x, b.x), b.z - anchor.z) > CONTEXT_R) continue;
    builds.push(b);
    const w = Math.max(20, val(ACTION_BUILDINGS[b.type].cost));
    sx += dxBetween(anchor.x, b.x) * w; sz += b.z * w; sw += w;
  }
  const cx = r2(wrapX(anchor.x + sx / sw)), cz = r2(sz / sw);
  const ds = builds.map((b) => Math.hypot(dxBetween(cx, b.x), b.z - cz)).sort((a, b) => a - b);
  const rp = Math.min(25, Math.max(4, ds[Math.min(ds.length - 1, Math.floor(ds.length * .85))] + 1));
  // strength per approach: defences and works in full, other structures a fifth, armed ground units in full (at health)
  const sec = new Float64Array(8);
  const add = (x, z, v) => {
    const dx = dxBetween(cx, x), dz = z - cz;
    if (dx * dx + dz * dz > (rp + 8) ** 2) return;
    const a = ((Math.atan2(dz, dx) / (Math.PI * 2)) * 8 + 8.5) % 8, i = Math.floor(a);
    sec[i % 8] += v; sec[(i + 1) % 8] += v * .35; sec[(i + 7) % 8] += v * .35;
  };
  for (const b of builds) {
    const def = ACTION_BUILDINGS[b.type];
    const k = def.attack || def.field || def.passable ? 1 : .2;
    add(b.x, b.z, val(def.cost) * k * Math.min(1, b.hp / (b.maxHp || def.hp || 1)));
  }
  const units = [];
  for (const u of game.units.values()) {
    if (!(u.hp > 0) || u.inside || u.tile < 0 || u.owner === h.civ || !isPlayer(game, u.owner)) continue;
    const def = ACTION_UNITS[u.type];
    if (!def || def.air && (u.altitude || 0) > .02) continue;
    units.push(u);
    if (def.atk > 0 && !def.auto) add(u.x, u.z, val(def.cost) * Math.min(1, u.hp / (u.maxHp || def.hp || 1)));
  }
  // the mass near the defence (within the perimeter + 20) and its centroid
  let mx = 0, mz = 0, mn = 0;
  const lim = (rp + MOVES.flank.near) ** 2;
  for (let i = 0; i < m.nAct; i++) {
    const t = m.ACT[i], d = m.D[t];
    const dx = dxBetween(cx, TILE_X[t]), dz = TILE_Z[t] - cz;
    if (dx * dx + dz * dz > lim) continue;
    mx += dx * d; mz += dz * d; mn += d;
  }
  return { cx, cz, rp, sec, builds, units, mass: mn, mx: mn ? mx / mn : 0, mz: mn ? mz / mn : 0 };
}

// ------------------------------------------------------------------ flank surge

function findFlank(game, h, ctx) {
  const F = MOVES.flank;
  if (ctx.mass < F.minMass) return null;
  const ml = Math.hypot(ctx.mx, ctx.mz);
  if (ml < 1) return null;
  const ux = ctx.mx / ml, uz = ctx.mz / ml;
  const main = ((Math.atan2(uz, ux) / (Math.PI * 2)) * 8 + 8.5) % 8 | 0;
  // the weakest approach 90-135 degrees off the main one on either side (two or three sectors round); ties: the nearer
  let best = -1, bs = Infinity;
  for (const off of [2, -2, 3, -3]) {
    const i = (main + off + 8) % 8, s = ctx.sec[i] * (Math.abs(off) === 3 ? 1.15 : 1);
    if (s < bs - 1e-6) { bs = s; best = i; }
  }
  if (best < 0) return null;
  const aw = (best / 8) * Math.PI * 2, wx = Math.cos(aw), wz = Math.sin(aw);
  const side = ux * wz - uz * wx >= 0 ? 1 : -1;
  const rx = ctx.rp + 3;
  return { tl: F.tell, ta: Math.min(F.actMax, F.act + F.actPerWave * h.wave), cx: ctx.cx, cz: ctx.cz, rp: r2(ctx.rp),
    ux: r3(ux), uz: r3(uz), wx: r3(wx), wz: r3(wz), s: side,
    sx: r2(wrapX(ctx.cx + ctx.mx)), sz: r2(ctx.cz + ctx.mz), x: r2(wrapX(ctx.cx + wx * rx)), z: r2(ctx.cz + wz * rx), n: Math.round(ctx.mass), w: Math.round(bs), wm: Math.round(ctx.sec[main]) };
}

function stepFlank(game, h, e, time) {
  if (e.ph === PH_TELL && time >= e.t0 + e.tl) { e.ph = PH_ACT; e.t1 = r2(time); emit(game, { k: 'horde', o: 'mmove', ty: 'flank', a: tileAt(e.sx, e.sz), b: tileAt(e.x, e.z), ax: e.sx, az: e.sz, bx: e.x, bz: e.z, d: 1, f: e.ta, gl: 1 }); }
  else if (e.ph === PH_ACT && time >= e.t1 + e.ta) done(h.mv, e, time, e.cost > 0 ? 1 : 2);
}

// ------------------------------------------------------------------ breach pile

function findBreach(game, h, ctx) {
  const B = MOVES.breach, m = h.m;
  let best = null, bs = 0;
  for (const b of ctx.builds) {
    const dc = Math.hypot(dxBetween(ctx.cx, b.x), b.z - ctx.cz);
    if (dc < ctx.rp * .45) continue;   // the line, not the heart of the base
    // the mass pressing against it from outside (a quick ring first)
    let near = 0;
    for (let e = 0; e < 6; e++) { const n = NB[b.tile * 6 + e]; if (n >= 0) near += m.D[n]; }
    if (near < MIRE.fuse) continue;
    let mass = 0;
    for (const t of disk(b.tile, B.near)) if (m.D[t] > 0 && Math.hypot(dxBetween(ctx.cx, TILE_X[t]), TILE_Z[t] - ctx.cz) > dc - .5) mass += m.D[t];
    const def = ACTION_BUILDINGS[b.type];
    const score = mass * (def.field || def.attack ? 1.3 : 1) + (b.id % 97) * 1e-6;
    if (mass >= B.minMass && score > bs) { bs = score; best = b; }
  }
  if (!best) return null;
  // the pile stands in the hex in front of it with the most mass (outside the line)
  const dc = Math.hypot(dxBetween(ctx.cx, best.x), best.z - ctx.cz);
  let pt = -1, pd = -1;
  for (let e = 0; e < 6; e++) {
    const n = NB[best.tile * 6 + e];
    if (n < 0 || m.BLOCK[n] || m.OBS[n] >= 30) continue;
    if (Math.hypot(dxBetween(ctx.cx, TILE_X[n]), TILE_Z[n] - ctx.cz) < dc) continue;
    if (m.D[n] > pd) { pd = m.D[n]; pt = n; }
  }
  if (pt < 0) return null;
  const crest = r2(Math.min(B.crestMax, Math.max(B.crestMin, m.OBS[best.tile] / 10 + B.crestOver)));
  return { tl: B.tell, ta: B.pile, cx: ctx.cx, cz: ctx.cz, sx: r2(TILE_X[pt]), sz: r2(TILE_Z[pt]), pt, x: r2(best.x), z: r2(best.z), bt: best.tile, bid: best.id,
    crest, peak: 0, pile: 0, n: Math.round(bs) };
}

/** Layers the pile stands at its hex. */
const pileOf = (m, t) => m.D[t] / (MIRE.cap * Math.max(.2, m.ROOM[t]));

function stepBreach(game, h, e, time) {
  const B = MOVES.breach, m = h.m;
  if (e.ph === PH_AFTER) { if (time >= e.t2 + B.after) done(h.mv, e, time, 1); return; }
  const pile = pileOf(m, e.pt);
  e.pile = r2(pile);
  if (pile > e.peak) e.peak = r2(pile);
  if (e.ph === PH_TELL && time >= e.t0 + e.tl) { e.ph = PH_ACT; e.t1 = r2(time); }
  if (e.ph !== PH_ACT) return;
  const b = game.buildings.get(e.bid);
  // the target fell first: the way is open, the pile pours through on its own
  if (!b || !(b.hp > 0)) { e.ph = PH_AFTER; e.t2 = r2(time); e.lx = e.x; e.lz = e.z; return; }
  // it crests once it stands tall enough and has stood there `build` seconds (the window the counter has)
  if (pile >= e.crest && time >= e.t1 + B.build) { crest(game, h, e, b, time); return; }
  // shelled or burned down: a pile cut under 45 % of its peak (once it stood 1.5 layers) collapses
  if (e.peak >= 1.5 && pile < e.peak * B.collapse) { emitMove(game, e, 'breach', 2); done(h.mv, e, time, 2); return; }
  if (time >= e.t1 + e.ta) { emitMove(game, e, 'breach', 2); done(h.mv, e, time, 2); }
}

/** The pile overtops the line: most of it (the hex and the ring round it) is thrown over into the ground behind. */
function crest(game, h, e, b, time) {
  const B = MOVES.breach, m = h.m;
  let taken = mireTake(h, e.pt, m.D[e.pt] * B.share);
  for (let k = 0; k < 6; k++) { const n = NB[e.pt * 6 + k]; if (n >= 0 && n !== e.bt) taken += mireTake(h, n, m.D[n] * B.share * .6); }
  const dx = dxBetween(e.sx, b.x), dz = b.z - e.sz, l = Math.hypot(dx, dz) || 1;
  const lx = r3(wrapX(b.x + dx / l * B.behind)), lz = r3(b.z + dz / l * B.behind);
  const left = taken - mirePour(game, h, lx, lz, taken, 2.2);
  if (left > .5) mirePour(game, h, e.sx, e.sz, left, 10);   // no room behind: it stays in the pile
  e.ph = PH_AFTER; e.t2 = r2(time); e.lx = lx; e.lz = lz;
  if (WOUND) {
    const src = m.src;
    src.owner = h.civ; src.tile = e.pt; src.x = e.sx; src.z = e.sz;
    WOUND(game, h, src, b, Math.min(taken, 900) * B.hit * (h.mDmg || 1));
  }
  emit(game, { k: 'horde', o: 'mmove', ty: 'breach', a: e.pt, b: tileAt(lx, lz), ax: e.sx, az: e.sz, bx: lx, bz: lz, d: 3, r: r2(e.crest), f: 1.2, gl: 1 });
}

function emitMove(game, e, ty, stage) {
  emit(game, { k: 'horde', o: 'mmove', ty, a: tileAt(e.sx, e.sz), b: tileAt(e.x, e.z), ax: e.sx, az: e.sz, bx: e.x, bz: e.z, d: stage, gl: 1 });
}

// ------------------------------------------------------------------ tendril lunge

function findLunge(game, h, ctx) {
  const L = MOVES.lunge, m = h.m, dense = MIRE.cap * L.dense, R = Math.ceil(L.max / HEX);
  let best = null, bs = 0;
  let looked = 0;
  // the ground units on a coarse grid (cells of L.alone): the screen and the isolation are read from the 3x3 cells round
  const G = L.alone, grid = new Map(), key = (x, z) => Math.floor(x / G) * 65536 + Math.floor(z / G);
  for (const o of ctx.units) { const k = key(o.x, o.z); const c = grid.get(k); if (c) c.push(o); else grid.set(k, [o]); }
  for (const u of ctx.units) {
    if (looked > 2000) break;
    const def = ACTION_UNITS[u.type];
    if (m.D[u.tile] >= MIRE.fuse) continue;   // already in the mass
    const prize = PRIZE.has(u.type) || def.cat === 'artillery';
    looked++;
    // a dense hex within reach
    let st = -1, sv = 0;
    for (const t of disk(u.tile, R)) {
      const d = m.D[t];
      if (d < dense) continue;
      const dist = Math.hypot(dxBetween(u.x, TILE_X[t]), TILE_Z[t] - u.z);
      if (dist < L.min || dist > L.max) continue;
      const v = d / dist;
      if (v > sv) { sv = v; st = t; }
    }
    if (st < 0) continue;
    // exposed: no infantry screen round it; isolated: no friend at all near it
    let screened = false, alone = true;
    const gq = Math.floor(u.x / G), gr = Math.floor(u.z / G);
    for (let dq = -1; dq <= 1 && !screened; dq++) for (let dr = -1; dr <= 1 && !screened; dr++) for (const o of grid.get((gq + dq) * 65536 + gr + dr) || []) {
      if (o === u || !(o.hp > 0)) continue;
      const dd = Math.hypot(dxBetween(u.x, o.x), o.z - u.z);
      if (dd > L.alone) continue;
      alone = false;
      const od = ACTION_UNITS[o.type];
      if (dd <= L.screen && od.move === 'infantry' && od.cat !== 'artillery' && od.atk > 0 && !od.auto && !PRIZE.has(o.type)) { screened = true; break; }
    }
    if (screened || !prize && !alone) continue;
    const score = (prize ? 3 : 1.5) * Math.max(40, val(def.cost)) * sv + (u.id % 89) * 1e-6;
    if (score > bs) { bs = score; best = { u, st }; }
  }
  if (!best) return null;
  const { u, st } = best;
  return { tl: L.tell, sx: r2(TILE_X[st]), sz: r2(TILE_Z[st]), st, x: r2(u.x), z: r2(u.z), tid: u.id, n: Math.round(massRound(m, st, L.r)) };
}

/** Creatures within r hexes of t. */
function massRound(m, t, r) { let s = 0; for (const n of disk(t, r)) s += m.D[n]; return s; }

function stepLunge(game, h, e, time) {
  const L = MOVES.lunge, m = h.m;
  if (e.ph === PH_ACT) { if (time >= e.t1 + L.arm) done(h.mv, e, time, e.hit ? 1 : 2); return; }
  if (e.ph !== PH_TELL || time < e.t0 + e.tl) return;
  e.ph = PH_ACT; e.t1 = r2(time);
  const m0 = massRound(m, e.st, L.r);
  if (m0 < L.fizzle) { emitMove(game, e, 'lunge', 2); done(h.mv, e, time, 2); return; }   // the bulge was shot apart
  // the arm tracks its target a little (within L.track of the aim), else it lands where it aimed
  const u = game.units.get(e.tid);
  if (u && u.hp > 0 && Math.hypot(dxBetween(e.x, u.x), u.z - e.z) <= L.track) { e.x = r2(u.x); e.z = r2(u.z); }
  const want = Math.min(L.cap, L.base + L.perWave * h.wave, m0 * L.share);
  const k = want / m0;
  let taken = 0;
  for (const n of disk(e.st, L.r)) if (m.D[n] > 0) taken += mireTake(h, n, m.D[n] * k);
  // a quarter strung along the arm, the rest a pool where it lands
  const dx = dxBetween(e.sx, e.x), dz = e.z - e.sz;
  let left = taken;
  for (let i = 1; i <= 3; i++) left -= mirePour(game, h, wrapX(e.sx + dx * i / 4), e.sz + dz * i / 4, taken * .25 / 3, 1);
  left -= mirePour(game, h, e.x, e.z, left, 1.6);
  if (left > .5) mirePour(game, h, e.sx, e.sz, left, 10);
  // the blow: everything on the ground round the aim point
  let hit = 0;
  if (WOUND) {
    const src = m.src;
    src.owner = h.civ; src.tile = tileAt(e.x, e.z); src.x = e.x; src.z = e.z;
    const dmg = taken * L.dmg * (h.mDmg || 1);
    for (const v of game.units.values()) {
      if (!(v.hp > 0) || v.inside || v.owner === h.civ || !isPlayer(game, v.owner)) continue;
      const def = ACTION_UNITS[v.type];
      if (!def || def.air && (v.altitude || 0) > .02) continue;
      if (Math.abs(v.z - e.z) > L.aim || Math.hypot(dxBetween(e.x, v.x), v.z - e.z) > L.aim) continue;
      WOUND(game, h, src, v, dmg);
      hit++;
    }
  }
  e.hit = hit; e.n = Math.round(taken);
  emit(game, { k: 'horde', o: 'mmove', ty: 'lunge', a: e.st, b: tileAt(e.x, e.z), ax: e.sx, az: e.sz, bx: e.x, bz: e.z, d: 1, r: L.aim, f: .45, gl: 1 });
}

// ------------------------------------------------------------------ tar volley

function findVolley(game, h, ctx) {
  const V = MOVES.volley, m = h.m;
  // the tallest piles near the defence
  const piles = [];
  const lim = (ctx.rp + V.max) ** 2;
  for (let i = 0; i < m.nAct; i++) {
    const t = m.ACT[i];
    if (m.FIRE[t] || pileOf(m, t) < V.layers) continue;
    const dx = dxBetween(ctx.cx, TILE_X[t]), dz = TILE_Z[t] - ctx.cz;
    if (dx * dx + dz * dz > lim) continue;
    piles.push(t);
  }
  if (!piles.length) return null;
  piles.sort((a, b) => m.D[b] - m.D[a] || a - b);
  for (const st of piles.slice(0, 6)) {
    let best = null, bv = 0;
    for (const b of ctx.builds) {
      if (m.D[b.tile] >= MIRE.fuse) continue;   // reached already: the slick is on it
      const d = Math.hypot(dxBetween(TILE_X[st], b.x), b.z - TILE_Z[st]);
      if (d < V.min || d > V.max) continue;
      const v = val(ACTION_BUILDINGS[b.type].cost) / (1 + d * .05) + (b.id % 83) * 1e-6;
      if (v > bv) { bv = v; best = b; }
    }
    if (best) return { tl: V.tell, sx: r2(TILE_X[st]), sz: r2(TILE_Z[st]), st, x: r2(best.x), z: r2(best.z), bid: best.id, n: Math.round(m.D[st]) };
  }
  return null;
}

function stepVolley(game, h, e, time) {
  const V = MOVES.volley, m = h.m;
  if (e.ph === PH_ACT) {
    if (time < e.t1 + V.flight) return;
    // the globs burst: structures (and troops) round each point are hurt, the tar in them lands alive
    let hit = 0;
    const src = m.src;
    src.owner = h.civ;
    const dmg = V.dmg * (1 + V.perWave * h.wave) * (h.mDmg || 1);
    for (const [gx, gz] of e.g) {
      mirePour(game, h, gx, gz, e.gm, 1);
      if (!WOUND) continue;
      src.tile = tileAt(gx, gz); src.x = gx; src.z = gz;
      for (const b of game.buildings.values()) {
        if (!(b.hp > 0) || !isPlayer(game, b.owner) || Math.abs(b.z - gz) > V.r + .5) continue;
        if (Math.hypot(dxBetween(gx, b.x), b.z - gz) > V.r + (ACTION_BUILDINGS[b.type]?.radius || .3)) continue;
        WOUND(game, h, src, b, dmg); hit++;
      }
      for (const u of game.units.values()) {
        if (!(u.hp > 0) || u.inside || u.owner === h.civ || !isPlayer(game, u.owner) || Math.abs(u.z - gz) > V.r) continue;
        if (Math.hypot(dxBetween(gx, u.x), u.z - gz) > V.r) continue;
        WOUND(game, h, src, u, dmg * .4); hit++;
      }
    }
    e.hit = hit;
    emit(game, { k: 'horde', o: 'mmove', ty: 'volley', a: tileAt(e.x, e.z), b: tileAt(e.x, e.z), bx: e.x, bz: e.z, d: 3, r: V.r, gl: 1 });
    done(h.mv, e, time, hit ? 1 : 2);
    return;
  }
  if (time < e.t0 + e.tl) return;
  // shelled while it coiled: a pile cut under half of itself fizzles
  if (m.D[e.st] < e.n * V.fizzle) { emitMove(game, e, 'volley', 2); done(h.mv, e, time, 2); return; }
  const gm = V.mass + V.massPerWave * h.wave;
  const taken = mireTake(h, e.st, Math.min(m.D[e.st] * .5, gm * V.globs));
  e.gm = r2(taken / V.globs);
  // where the globs land: on the target and either side of it (hashed, the same in a restored match)
  e.g = [];
  for (let i = 0; i < V.globs; i++) {
    const a = hash2(e.id, i, 77) * Math.PI * 2, r = i === 0 ? .15 : .55 + .45 * hash2(e.id, i, 78);
    e.g.push([r3(wrapX(e.x + Math.cos(a) * r)), r3(e.z + Math.sin(a) * r)]);
  }
  e.ph = PH_ACT; e.t1 = r2(time);
  emit(game, { k: 'horde', o: 'mmove', ty: 'volley', a: e.st, b: tileAt(e.x, e.z), ax: e.sx, az: e.sz, bx: e.x, bz: e.z, d: 1, f: V.flight, r: V.r, gl: 1 });
}

// ------------------------------------------------------------------ the field hooks (mire.js advect)

/**
 * The live zones (h.m.mvZ, transient) from the move records, at the start of every mire step: a pure function of the
 * saved records and the time, so a restored match moves the field identically.
 */
function prep(game, h) {
  const m = h.m, mv = h.mv;
  m.mvN = 0;
  if (!mv || !mv.list.length) return;
  m.mvZ ??= [];
  const Z = m.mvZ;
  for (const e of mv.list) {
    if (e.ph === PH_DONE) continue;
    let q;
    if (e.k === 'flank') {
      if (e.ph !== PH_ACT) continue;
      const F = MOVES.flank;
      const dw = Math.acos(Math.max(-1, Math.min(1, e.ux * e.wx + e.uz * e.wz)));
      q = { z: 0, cx: e.cx, cz: e.cz, rin2: (e.rp + F.band[0]) ** 2, rout2: (e.rp + F.band[1]) ** 2, ux: e.ux, uz: e.uz, wx: e.wx, wz: e.wz, s: e.s,
        aMin: -.17, aMax: dw, cosStop: Math.cos(F.stop), c: Math.cos(F.swing), sn: Math.sin(F.swing) * e.s, rf: e.rp + 4 };
    } else if (e.k === 'breach') {
      if (e.ph === PH_AFTER) continue;
      const R = MOVES.breach.r * HEX;
      q = { z: 1, px: e.sx, pz: e.sz, pt: e.pt, r2: R * R, cx: e.cx, cz: e.cz, cd: Math.hypot(dxBetween(e.cx, e.sx), e.sz - e.cz) - 1.5 };
    } else {
      if (e.ph !== PH_TELL) continue;
      const R = (e.k === 'lunge' ? MOVES.lunge.r + .5 : 1.5) * HEX;
      q = { z: 2, px: e.sx, pz: e.sz, pt: e.st, r2: R * R };
    }
    if (m.mvN < Z.length) Z[m.mvN] = q; else Z.push(q);
    m.mvN++;
  }
}

/** The neighbour of t nearest (px, pz) (6: t itself is nearest). */
function toward(m, t, px, pz) {
  let best = 6, bd = (dxBetween(px, TILE_X[t])) ** 2 + (TILE_Z[t] - pz) ** 2;
  for (let e = 0; e < 6; e++) {
    const n = NB[t * 6 + e];
    if (n < 0 || m.BLOCK[n] && !m.OBS[n]) continue;
    const d = (dxBetween(px, TILE_X[n])) ** 2 + (TILE_Z[n] - pz) ** 2;
    if (d < bd - 1e-9) { bd = d; best = e; }
  }
  return best;
}

/**
 * Per moving hex (mire.js advect, only while a zone is live): bits 0-2 the flow direction (0-5, 6 hold, 7 keep the
 * field's own), bit 3 run (x MOVES.flank.fast), bit 4 pile (the hex barely spreads: a mound rises).
 */
function flow(h, t) {
  const m = h.m, Z = m.mvZ, x = TILE_X[t], z = TILE_Z[t];
  for (let i = 0; i < m.mvN; i++) {
    const q = Z[i];
    if (q.z === 0) {
      const dx = dxBetween(q.cx, x), dz = z - q.cz, d2 = dx * dx + dz * dz;
      if (d2 < q.rin2 || d2 > q.rout2) continue;
      const d = Math.sqrt(d2), px = dx / d, pz = dz / d;
      if (px * q.wx + pz * q.wz > q.cosStop) return 7 | 8;   // round on the weak side: at it, at a run
      const a = Math.atan2((q.ux * pz - q.uz * px) * q.s, q.ux * px + q.uz * pz);
      if (a < q.aMin || a > q.aMax) continue;
      // swing: toward the point a little further round, just outside the perimeter
      const wpx = px * q.c - pz * q.sn, wpz = px * q.sn + pz * q.c;
      return toward(m, t, q.cx + wpx * q.rf, q.cz + wpz * q.rf) | 8;
    }
    const dx = dxBetween(q.px, x), dz = z - q.pz;
    if (dx * dx + dz * dz > q.r2) continue;
    if (t === q.pt) return 6 | 16;
    if (q.z === 1 && Math.hypot(dxBetween(q.cx, x), z - q.cz) < q.cd) continue;   // breach: only the outside of the line
    return toward(m, t, q.px, q.pz) | 16;
  }
  return 7;
}

mireMoveHooks(prep, flow);

// ------------------------------------------------------------------ what the moves cost the defence

/** hordeCreatures.wound: a defender hurt or destroyed near a live (or just finished) move counts against that move. */
export function movesLoss(h, target, before, after) {
  const mv = h.mv;
  if (!mv || !mv.list.length || !(before > after)) return;
  const def = target.isUnit ? ACTION_UNITS[target.type] : ACTION_BUILDINGS[target.type];
  if (!def || def.auto || target.auto) return;
  const v = val(def.cost), share = Math.min(1, (before - Math.max(0, after)) / (target.maxHp || def.hp || 1));
  const cost = after <= 0 ? v : v * .5 * share;   // destroyed: its whole value; hurt: half the value of the health lost
  for (const e of mv.list) {
    if (e.ph === PH_TELL) continue;
    const reach = MOVES[e.k].reach;
    const x = e.k === 'breach' && e.lx !== undefined ? e.lx : e.x, z = e.k === 'breach' && e.lz !== undefined ? e.lz : e.z;
    if (Math.abs(target.z - z) > reach || Math.hypot(dxBetween(x, target.x), target.z - z) > reach) continue;
    e.cost = r2((e.cost || 0) + cost);
    return;
  }
}

// ------------------------------------------------------------------ the wire and the AI's read

/**
 * Live moves for the clients (horde wire 'mv'): [id, kind (KINDS index), phase (0 tell, 1 acting, 2 after), seconds
 * into the phase x10, the phase's length x10, source x, z, target x, z, defence centre x, z, progress %] (a breach pile's
 * height toward its crest; 0 otherwise). Absent when there are none.
 */
export function movesWire(game, h) {
  const mv = h.mv;
  if (!mv || !mv.list.length) return undefined;
  const out = [];
  const time = game.time;
  for (const e of mv.list) {
    if (e.ph === PH_DONE) continue;
    const at = e.ph === PH_TELL ? e.t0 : e.ph === PH_ACT ? e.t1 : e.t2;
    const len = e.ph === PH_TELL ? e.tl : e.k === 'flank' ? e.ta : e.k === 'breach' ? (e.ph === PH_ACT ? e.ta : MOVES.breach.after) : e.k === 'lunge' ? MOVES.lunge.arm : MOVES.volley.flight;
    const prog = e.k !== 'breach' ? 0 : e.ph === PH_TELL ? Math.round(Math.min(1, (e.pile || 0) / e.crest) * 30)
      : e.ph === PH_ACT ? Math.round(Math.min(1, (e.pile || 0) / e.crest, (time - e.t1) / MOVES.breach.build) * 100) : 100;
    const tx = e.k === 'breach' && e.ph === PH_AFTER ? e.lx : e.x, tz = e.k === 'breach' && e.ph === PH_AFTER ? e.lz : e.z;
    out.push([e.id, KINDS.indexOf(e.k), e.ph, Math.round((time - at) * 10), Math.round(len * 10), e.sx, e.sz, tx, tz, e.cx ?? e.sx, e.cz ?? e.sz, prog]);
  }
  return out.length ? out : undefined;
}

/** The live tells and moves for the AI (actionAIMireMoves.js): the records themselves (read only). */
export function liveMoves(h) {
  return h?.mv?.list?.filter((e) => e.ph < PH_DONE) || [];
}

/** Clears every move (tests and tools: mireClear). */
export function movesClear(h) {
  if (h?.mv) { h.mv.list.length = 0; h.mv.left = 0; }
  if (h?.moves) h.moves.length = 0;
  if (h?.m) h.m.mvN = 0;
}

