// THE MIRE (2026-12-18 feedback pass, R7 R8 R21 R56; docs/feedback/2026-12-18/PLAN.md Workstream K).
//
// The Blight's horde is no longer a set of creatures the server steps one by one. It is a density field over the hex
// grid: D[t] is how many Mire creatures stand in hex t (a float: a hex of ~1,600 m² holds MIRE.cap of them in one
// layer). The field moves along the shared flow fields (hordeCreatures.buildField: 'soft' toward troops and
// structures) as a continuum: every update a share of each hex's mass (its speed over the hex width) moves into the
// hex its flow points at. The cost of a step is fixed by the occupied hexes, never by the creature count, so 100,000
// creatures cost what 10,000 dense ones do.
//
//   Hot and cold:  hexes within MIRE.hotBlocks coarse blocks of any player unit or structure update every tick; the rest
//                  every MIRE.coldEvery ticks with a matching time step (staggered by hex), so a far horde costs a tenth.
//   Piling:        a hex holds MIRE.layers layers at most. Mass that cannot move (blocked, or its target full) stays, so
//                  the hex grows taller (layers = D / cap); a hex over one layer pushes into lower neighbours (pressure),
//                  so a blocked front spreads sideways into a ridge and lobes peel off round a wall end. Height is how the
//                  mass climbs: an obstacle of h layers is crossed once the pile in front of it stands h layers tall.
//   The world:     OBS[t] is a hex's obstacle height in tenths of a layer: structures (a storey of height, climbed and
//                  then eaten), sandbags and hedgehogs (low), wire (one layer, and it slows the crossing), burning ground
//                  (OBS_FIRE: a wall but for the tallest pile, and the front that presses against it burns: MIRE.scorch;
//                  2026-12-19, the user's decision: a fire line holds the tar back while it burns). A finished trench is a sink: it fills to SINK[t]
//                  before anything flows on (a flooded section hurts and slows the troops in it). Forest halves a hex's
//                  room and slows the mass (it thins into streams), shallow water and marsh slow it (it floats), deep water
//                  and mountains are never entered (bridges become the choke points: the flow fields cross only there).
//   Fighting:      the field strikes what stands in its hexes (and structures it is piled against), MIRE.slots
//                  creatures at most per target; vehicles in a thick hex are swallowed (pinned) until the mass round them
//                  is thinned. Players fight it through knots: one ordinary Blight unit per occupied 2x2 block near the
//                  players (type blight_mire, a pack of n bodies: hordePacks), re-placed at the block's centre of mass every
//                  hot tick, so targeting, fog, attack orders, the AI and every weapon work unchanged. What combat takes
//                  off a knot comes off its block's hexes. Artillery and bombs act on the field itself (mireBlast): they
//                  kill a share of every hex in the blast, throw survivors clear of the core and leave a hole, so a mass
//                  splits under shellfire. Fire (burning ground) kills a share a second and stops the mass from fusing.
//   Wire:          a quantised, delta-coded cell list (mireWire: ~4 bytes a changed hex, 2.5 Hz, a keyframe every 4 s).
//   Moves:         (miremoves, 2026-12-22; mireMoves.js) the wave director's flank surges, breach piles, tendril lunges and
//                  tar volleys act on the field through zones: advect asks the MV hook per moving hex for a flow override,
//                  a run and a pile flag (MOVE_RUN, MOVE_PILE); the one-off transfers use mireTake and mirePour.
//
// Determinism: no randomness (fixed iteration orders, hashes of tiles and ticks). Saved with the match (mireSave /
// mireLoad: the occupied hexes and their mass). Cost: typed arrays sized once per process (N is fixed), no per-tick
// allocation in steady state.

import { DT, N, T, W } from './constants.js';
import { NB, disk } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';

export const MIRE_TYPE = 'blight_mire';

/**
 * Tuning (veteran, wave 1; hordeScale / the difficulty multiply hp and dmg). A hex is about 43 m across (a world unit is
 * 25 m, hexes are 1.73 units apart) and a Mire creature about 1.4 m long, so a hex holds a few hundred in one layer.
 */
export const MIRE = {
  // modes rebalance (2026-12-19): per wave point the Mire was 4 x 5 hp / 1.25 dps against a Crawler's 8 hp / 1.67 dps,
  // 2.5x the health of the roster it replaces; now 4 x 3.5 hp = 14 (1.75x: blasts and fire kill shares of the mass, which
  // outpaces small arms against a crowd) and 4 x 1 dps, of which only the slots reach any one target
  hp: 3.5,            // health of one creature
  dps: 1,             // damage a second of one creature striking
  vsB: .55,           // against structures
  speed: 1.05,        // world units a second over open ground
  cap: 240,           // creatures in one layer of a hex
  fuse: 40,           // creatures in a hex at which the bodies fuse into the slick (the client draws the underlay above it)
  layers: 10,         // most layers a hex piles to (each about a metre)
  swallow: 120,       // creatures in a hex that swallow a vehicle (it is pinned while they stay)
  slots: { infantry: 14, vehicle: 20, building: 32 },   // creatures that reach one target at once
  press: .55,         // pressure: share of a layer difference a second that flows into a lower neighbour
  hotBlocks: 1,       // hot area: coarse blocks (8x8 hexes) round any player unit or structure
  coldEvery: 10,      // ticks between updates of a cold hex
  knotCap: 900,       // live knots at most (2x2 blocks near the players)
  perPoint: 4,        // creatures per wave point (hordeDefs.wavePoints)
  bounty: .06,        // materials per creature killed (x perPoint = .24 a wave point; a Crawler paid .25)
  points: .25,        // a creature's worth in wave points (score: killScore)
  // 2026-12-19 (the user: fire should make a wall against the Blight): .3 + 3 -> .45 + 4, and the scorch below
  fire: .45,          // share of a burning hex's mass killed a second (+ fireFlat)
  fireFlat: 4,
  scorch: .35,        // share of the mass pressing into a burning hex that burns instead (a front held at a fire line loses
                      // ~20 % a second: the line grinds the tar while it burns)
  trench: .8,         // layers a finished trench holds before the mass flows on
  flood: .5,          // share of that at which the trench counts as flooded (troops in it hurt and slow)
  blastCore: .7,      // share of a hex's mass a blast kills at its centre (falls off to the edge; x radius)
  throwMax: 60,       // creatures one blast throws clear of its core
  trample: 4,         // creatures a moving tracked hull crushes a half second
  catchUp: .7,        // fb/tidemass: how much faster an empty-ish hex's stragglers run to rejoin the body (advect)
  rot: 1.25,          // fb/mire (2026-12-28): pace on a hive's rot (horde.js blight map; the strains too: mireStrains.js)
};

// obstacle heights (tenths of a layer)
// OBS_FIRE (2026-12-19): burning ground, climbable only by a pile of 9 layers (OBS_NEVER, its value before, was never
// crossed; a saved 255 still reads as fire, mireLoad)
const OBS_NEVER = 255, OBS_WIRE = 10, OBS_LOW = 14, OBS_STOREY = 30, OBS_FIRE = 90;
// terrain: pace (x1) and room (share of cap) per terrain class
const PACE_OF = { [T.SHALLOW]: .45, [T.FOREST]: .6, [T.MARSH]: .62, [T.HILLS]: .8, [T.DESERT]: .95, [T.TUNDRA]: .9, [T.ASH]: .95 };
const ROOM_OF = { [T.FOREST]: .5, [T.MARSH]: .85, [T.HILLS]: .85 };
const HEX = 1.73;
const MOVE = { move: 'infantry', radius: .12 };   // the navigation profile (as the flow fields use)
const BW = 8;   // coarse block (hot map) edge in hexes
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;

// ------------------------------------------------------------------ state

/** The field's runtime state (h.m; transient: rebuilt from the saved list by mireLoad). */
function makeState() {
  const KW = Math.max(1, W >> 1), KH = Math.max(1, Math.ceil(N / W) >> 1) + 1, HB = Math.ceil(W / BW) * (Math.ceil(N / W / BW) + 1);
  return {
    D: new Float32Array(N), IN: new Float32Array(N), F: new Uint8Array(N), HIT: new Float32Array(N),
    ACT: new Int32Array(N), INACT: new Uint8Array(N), nAct: 0,
    TOUCH: new Int32Array(N), TMARK: new Uint8Array(N), nTouch: 0,
    PACE: new Float32Array(N), ROOM: new Float32Array(N), BLOCK: new Uint8Array(N), OBS: new Uint8Array(N), SINK: new Float32Array(N),
    FIRE: new Uint8Array(N), terrAt: -1, blockSlice: 0, obsVer: -1, obsFw: -1, obsTick: -99,
    HOTB: new Uint8Array(HB), hotTick: -99,
    mvZ: [], mvN: 0,   // the Mire's moves: this step's zones (mireMoves.js prep)
    // knots: per 2x2 block sums (mass, weighted offsets, cells), touched-block list
    KW, KS: new Float32Array(KW * KH), KX: new Float32Array(KW * KH), KZ: new Float32Array(KW * KH), KC: new Uint8Array(KW * KH),
    KL: new Int32Array(KW * KH), KM: new Uint8Array(KW * KH), nK: 0,
    knots: new Map(),   // block -> knot unit
    total: 0, killAcc: new Map(), lostAcc: 0,
    // wire: what the clients hold (quantised), sequence, cadence
    SQ: new Uint8Array(N), SM: new Uint8Array(N), SH: new Uint8Array(N), HELD: new Int32Array(N), nHeld: 0, odd: false,
    seq: 0, sends: 0, wireStr: '', wireTick: -1, keyStr: '', keyTick: -1,
    buf: new Uint8Array(1 << 16), src: { id: -1, owner: 0, tile: 0, x: 0, z: 0, isUnit: true, type: MIRE_TYPE, kit: undefined },
  };
}

/** Whether a match has the Mire (every Blight match since the old roster's removal, 2026-12-19). */
export const isMire = (h) => !!h;

/** Ensures the runtime state (h.m) exists. */
export function mireState(h) { return h.m ??= makeState(); }

/** Creatures alive in the field. */
export const mireTotal = (h) => (h?.m ? h.m.total : 0);

// ------------------------------------------------------------------ save / restore

/** The saved field: occupied hexes and their mass (base64 Int32 tiles, Float32 mass). */
export function mireSave(h, game) {
  const m = h.m;
  if (!m) return { t: '', d: '', acc: 0 };
  const n = m.nAct, tiles = new Int32Array(n), mass = new Float32Array(n);
  let k = 0;
  for (let i = 0; i < n; i++) { const t = m.ACT[i]; if (m.D[t] > 0) { tiles[k] = t; mass[k] = m.D[t]; k++; } }
  const b = (a, len) => Buffer.from(a.buffer, a.byteOffset, len * a.BYTES_PER_ELEMENT).toString('base64');
  // acc / tot / ka exact, so a restored match continues identically: the dust dropped, the running total (contact kills
  // land in it a tick late), the fractional kills not yet credited
  const kn = [];
  for (const [kb, u] of m.knots) kn.push(kb, u.id);
  const out = { t: b(tiles, k), d: b(mass, k), acc: m.lostAcc, tot: m.total, ka: [...m.killAcc], kn };
  // the world as the field last read it (refreshed on their own cadences: a restored match must see what the live one
  // sees until the next refresh): the hot map, the obstacle heights and trench sinks, the impassable hexes, and any
  // hex whose terrain changed since its pace and room were read
  if (game && m.terrAt >= 0) {
    const ot = [], ov = [], st = [], pt = [];
    for (let t = 0; t < N; t++) {
      if (m.OBS[t]) { ot.push(t); ov.push(m.OBS[t]); }
      if (m.SINK[t]) st.push(t);
      const tt = game.world.terr[t];
      if (m.PACE[t] !== Math.fround(PACE_OF[tt] ?? 1) || m.ROOM[t] !== Math.fround(ROOM_OF[tt] ?? 1)) pt.push(t, m.PACE[t], m.ROOM[t]);
    }
    const bits = new Uint8Array((N + 7) >> 3);
    for (let t = 0; t < N; t++) if (m.BLOCK[t]) bits[t >> 3] |= 1 << (t & 7);
    out.w = { bs: m.blockSlice, bl: b(bits, bits.length), pr: pt, ot: b(Int32Array.from(ot), ot.length), ov: b(Uint8Array.from(ov), ov.length),
      st: b(Int32Array.from(st), st.length), obs: m.obsTick, hot: m.hotTick, hb: b(m.HOTB, m.HOTB.length) };
  }
  return out;
}

const fromB64 = (s, Type) => { const buf = Buffer.from(s || '', 'base64'); return new Type(buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength)); };

/** Restores the world as the field last read it (mireSave 'w'); the version counters are adopted at the next refresh. */
function worldLoad(game, m, w) {
  terrainRefresh(game, m, true);
  m.blockSlice = w.bs || 0;
  const bits = fromB64(w.bl, Uint8Array);
  for (let t = 0; t < N; t++) m.BLOCK[t] = (bits[t >> 3] >> (t & 7)) & 1;
  const pr = w.pr || [];
  for (let i = 0; i + 2 < pr.length; i += 3) { m.PACE[pr[i]] = pr[i + 1]; m.ROOM[pr[i]] = pr[i + 2]; }
  m.OBS.fill(0); m.SINK.fill(0); m.FIRE.fill(0);
  const ot = fromB64(w.ot, Int32Array), ov = fromB64(w.ov, Uint8Array), st = fromB64(w.st, Int32Array);
  for (let i = 0; i < ot.length; i++) { const fire = ov[i] >= OBS_FIRE; m.OBS[ot[i]] = fire ? OBS_FIRE : ov[i]; if (fire) m.FIRE[ot[i]] = 1; }
  for (let i = 0; i < st.length; i++) m.SINK[st[i]] = MIRE.cap * MIRE.trench;
  m.obsTick = w.obs ?? -99; m.obsVer = -2; m.obsFw = -2;   // -2: adopt the restored match's counters (obstacleRefresh)
  m.hotTick = w.hot ?? -99;
  const hb = fromB64(w.hb, Uint8Array);
  if (hb.length === m.HOTB.length) m.HOTB.set(hb); else m.hotTick = -99;
}

/** Rebuilds the field from a save (and re-binds the knots the unit list restored). */
export function mireLoad(game, h, saved) {
  const m = mireState(h);
  m.D.fill(0); m.INACT.fill(0); m.nAct = 0; m.knots.clear();
  if (saved && saved.t) {
    const tb = Buffer.from(saved.t, 'base64'), db = Buffer.from(saved.d, 'base64');
    const tiles = new Int32Array(tb.buffer.slice(tb.byteOffset, tb.byteOffset + tb.byteLength));
    const mass = new Float32Array(db.buffer.slice(db.byteOffset, db.byteOffset + db.byteLength));
    for (let i = 0; i < tiles.length; i++) { const t = tiles[i]; if (t >= 0 && t < N && !m.INACT[t]) { m.D[t] = mass[i]; m.INACT[t] = 1; m.ACT[m.nAct++] = t; } }
  }
  m.lostAcc = saved?.acc || 0;
  m.killAcc.clear();
  if (Array.isArray(saved?.ka)) for (const [o, k] of saved.ka) m.killAcc.set(o, k);
  if (saved?.w) worldLoad(game, m, saved.w);
  // knots: the saved block -> unit list, in its order (a knot's tile is its block's centre of mass, which may lie in
  // a neighbouring block, so it cannot be derived); an older save binds by tile
  if (Array.isArray(saved?.kn)) {
    for (let i = 0; i + 1 < saved.kn.length; i += 2) { const u = game.units.get(saved.kn[i + 1]); if (u && u.type === MIRE_TYPE) m.knots.set(saved.kn[i], u); }
    const bound = new Set();
    for (const u of m.knots.values()) bound.add(u.id);
    for (const u of game.units.values()) if (u.type === MIRE_TYPE && u.owner === h.civ && !bound.has(u.id)) game.units.delete(u.id);
  } else for (const u of game.units.values()) if (u.type === MIRE_TYPE && u.owner === h.civ) {
    const kb = blockOf(m, u.tile);
    if (kb >= 0 && u.hp > 0 && !m.knots.has(kb)) m.knots.set(kb, u); else game.units.delete(u.id);
  }
  let total = 0;
  for (let i = 0; i < m.nAct; i++) total += m.D[m.ACT[i]];
  m.total = typeof saved?.tot === 'number' ? saved.tot : total;
  m.SQ.fill(0); m.SM.fill(0); m.SH.fill(0); m.nHeld = 0; m.seq = 0; m.sends = 0; m.wireTick = -1; m.keyTick = -1;
}

/** Empties the field and removes its knots (tests and tools: "the wave is cleared by hand"). No kills are credited. */
export function mireClear(game, h) {
  const m = h?.m;
  if (!m) return;
  for (let i = 0; i < m.nAct; i++) { const t = m.ACT[i]; m.D[t] = 0; m.INACT[t] = 0; m.F[t] = 6; }
  m.nAct = 0; m.total = 0;
  for (const u of m.knots.values()) if (game.units.get(u.id) === u) game.units.delete(u.id);
  m.knots.clear();
  if (h.mv?.list) h.mv.list.length = 0;   // the moves in progress go with it (mireMoves.js)
  if (h.moves) h.moves.length = 0;
  m.mvN = 0;
  // fb/mire: the strains (mireStrains.js) walk with the wave and go with it
  if (h.st) { for (const s of h.st.list) { const u = game.units.get(s.uid); if (u) game.units.delete(u.id); } h.st.list.length = 0; h.st.sg.length = 0; }
}

// ------------------------------------------------------------------ adding mass

function activate(m, t) { if (!m.INACT[t]) { m.INACT[t] = 1; m.ACT[m.nAct++] = t; } }

/**
 * Pours n creatures into the field round (x, z): the centre hex first, then outward ring by ring, each hex to `fill`
 * layers at most (a wave rising out of the ground spreads into a pool). Returns the creatures placed.
 */
export function mirePour(game, h, x, z, n, fill = 1.5) {
  const m = mireState(h);
  if (m.terrAt < 0) terrainRefresh(game, m, true);
  const c = tileAt(wrapX(x), z);
  if (c < 0 || n <= 0) return 0;
  let left = n;
  for (let r = 0; r <= 8 && left > .01; r++) {
    for (const t of r === 0 ? [c] : ring(c, r)) {
      if (m.BLOCK[t] || m.OBS[t] >= OBS_STOREY) continue;
      const room = Math.max(0, MIRE.cap * m.ROOM[t] * fill - m.D[t]);
      const put = Math.min(room, left);
      if (put <= 0) continue;
      m.D[t] += put; left -= put; activate(m, t);
      if (left <= .01) break;
    }
  }
  const placed = n - Math.max(0, left);
  m.total += placed;
  return placed;
}

function ring(c, r) {
  const out = [];
  for (const t of disk(c, r)) if (hexDist(c, t) === r) out.push(t);
  return out;
}
function hexDist(a, b) {
  const q1 = a % W, r1 = (a / W) | 0, q2 = b % W, r2_ = (b / W) | 0;
  const x1 = q1 - ((r1 - (r1 & 1)) >> 1), x2 = q2 - ((r2_ - (r2_ & 1)) >> 1);
  let dx = x2 - x1; if (dx > W / 2) dx -= W; else if (dx < -W / 2) dx += W;
  const dz = r2_ - r1;
  return Math.max(Math.abs(dx), Math.abs(dz), Math.abs(dx + dz));
}

// ------------------------------------------------------------------ the world: terrain, obstacles, fire, hot map

/** Terrain pace, room and impassable hexes, refreshed a slice a tick (bridges built later open the river). */
function terrainRefresh(game, m, all = false) {
  const terr = game.world.terr, nav = game.nav;
  const slice = all ? N : Math.ceil(N / 200);
  if (m.terrAt < 0) { all = true; m.terrAt = 0; }
  const n = all ? N : slice;
  for (let i = 0; i < n; i++) {
    const t = all ? i : (m.blockSlice + i) % N;
    const tt = terr[t];
    m.PACE[t] = PACE_OF[tt] ?? 1;
    m.ROOM[t] = ROOM_OF[tt] ?? 1;
    const c = nav && typeof nav.centreCost === 'function' ? nav.centreCost(t, MOVE) : 1;
    // impassable for the navigation (deep water without a bridge, mountains, cliffs); a structure's own hex is not
    // blocked here (pushInto lets a pile tall enough onto it whatever the navigation says)
    m.BLOCK[t] = Number.isFinite(c) && tt !== T.LAVA ? 0 : 1;
  }
  if (!all) m.blockSlice = (m.blockSlice + slice) % N;
}

const isPlayerCiv = (game, o) => { const c = game.civs[o]; return !!c && !c.horde && !c.isRebel; };

/** Obstacle heights, trench sinks and burning ground (on a building / fieldworks change, and every second for fire). */
function obstacleRefresh(game, h, m) {
  const ver = game.buildingsVer || 0, fw = game.fwVer || 0;
  if (m.obsVer === -2) { m.obsVer = ver; m.obsFw = fw; }   // restored (worldLoad): the counters are not saved
  if (m.obsVer === ver && m.obsFw === fw && game.tickN - m.obsTick < 10) return;
  m.obsVer = ver; m.obsFw = fw; m.obsTick = game.tickN;
  m.OBS.fill(0); m.SINK.fill(0); m.FIRE.fill(0);
  for (const b of game.buildings.values()) {
    if (b.hp <= 0 || b.tile < 0 || game.civs[b.owner]?.horde) continue;
    const def = ACTION_BUILDINGS[b.type];
    if (!def) continue;
    const o = def.passable ? OBS_WIRE : def.lowCover || def.field ? OBS_LOW : /hedgehog/.test(b.type) ? OBS_LOW : OBS_STOREY + Math.min(40, (def.storeys || 0) * 10);
    if (o > m.OBS[b.tile]) m.OBS[b.tile] = o;
  }
  // fieldworks: a finished trench is a sink; wire / hedgehog lines (the rules lane's R22 types) raise the crossing
  if (game.fieldworks) for (const f of game.fieldworks.values()) {
    if (f.tile < 0 || !(f.progress >= 1)) continue;
    if (f.type === 'wire') { if (m.OBS[f.tile] < OBS_WIRE) m.OBS[f.tile] = OBS_WIRE; }
    else if (f.type === 'hedgehog' || f.type === 'sandbag') { if (m.OBS[f.tile] < OBS_LOW) m.OBS[f.tile] = OBS_LOW; }
    else m.SINK[f.tile] = MIRE.cap * MIRE.trench;
  }
  // burning ground: the Blight's own blaze rows (flamers) and the world's wildfire (the fire lane's g.fireMask, a
  // Uint8Array(N), 1 while a hex burns: wildfire.js isBurning; absent until that lane merges)
  if (h.fireN && h.fireT) for (let t = 0; t < N; t++) if (h.fireT[t]) m.FIRE[t] = 1;
  const mask = game.fireMask;
  if (mask && mask.length >= N) for (let t = 0; t < N; t++) if (mask[t]) m.FIRE[t] = 1;
  for (let t = 0; t < N; t++) if (m.FIRE[t]) m.OBS[t] = OBS_FIRE;
}

/** The hot map: coarse blocks within MIRE.hotBlocks of a player unit or structure (once a second). */
function hotRefresh(game, h, m) {
  if (game.tickN - m.hotTick < 10) return;
  m.hotTick = game.tickN;
  const HB = m.HOTB, bw = Math.ceil(W / BW), bh = Math.ceil(N / W / BW), R = MIRE.hotBlocks;
  HB.fill(0);
  const mark = (t) => {
    if (t < 0) return;
    const bq = ((t % W) / BW) | 0, br = (((t / W) | 0) / BW) | 0;
    for (let dr = -R; dr <= R; dr++) {
      const r = br + dr; if (r < 0 || r >= bh) continue;
      for (let dq = -R; dq <= R; dq++) HB[r * bw + (((bq + dq) % bw) + bw) % bw] = 1;
    }
  };
  for (const u of game.units.values()) if (u.hp > 0 && !u.inside && u.owner !== h.civ && isPlayerCiv(game, u.owner)) mark(u.tile);
  for (const b of game.buildings.values()) if (b.hp > 0 && isPlayerCiv(game, b.owner)) mark(b.tile);
}
const hotAt = (m, t) => m.HOTB[(((t / W) | 0) / BW | 0) * Math.ceil(W / BW) + ((t % W) / BW | 0)] === 1;

// ------------------------------------------------------------------ the step

/**
 * One tick of the field (horde.js hordeStep, after the flow fields are current): combat losses read back from the knots,
 * fire, the advection with piling and pressure, contact with the players' units and structures, then the knots re-placed.
 */
export function mireStep(game, h) {
  const m = mireState(h);
  if (MVPREP) MVPREP(game, h);   // the Mire's moves: this tick's zones (mireMoves.js)
  terrainRefresh(game, m);
  obstacleRefresh(game, h, m);
  hotRefresh(game, h, m);
  knotLosses(game, h, m);
  advect(game, h, m);
  contact(game, h, m);
  knotsRebuild(game, h, m);
  creditFlush(game, h, m);
}

/** The flow direction at t (0-5), or 6 to hold: the soft field, else the hard one. */
function flowAt(h, t) {
  const s = h.fields.soft, d = s ? s[t] : 7;
  if (d < 6) return d;
  if (d === 6) return 6;
  const hd = h.fields.hard ? h.fields.hard[t] : 7;
  return hd < 6 ? hd : 6;
}

/** Moves up to `amt` creatures from t into m (layers L at t); returns what moved. Records strikes on a blocked obstacle. */
function pushInto(m, t, n, amt, L) {
  if (n < 0) return 0;
  const o = m.OBS[n];
  if (m.FIRE[n]) {
    // burning ground (2026-12-19): the share of the front that presses into the flames burns; only a pile tall enough to
    // climb the fire (OBS_FIRE) gets the rest in, and it keeps burning there (advect). The fire burns out: no lasting wall.
    const k = Math.min(m.D[t], amt * MIRE.scorch);
    if (k > 0) { m.D[t] -= k; killed(m, -1, k); amt -= k; }
    if (m.BLOCK[n] || L * 10 < o || amt <= 0) return 0;
  } else if (o === OBS_NEVER || m.BLOCK[n] && !o) return 0;
  if (o > 0 && L * 10 < o) {
    // too low to climb it yet: the front strikes the obstacle (structures and wire take the damage in contact())
    const s = Math.min(m.D[t], MIRE.slots.building);
    if (s > m.HIT[n]) m.HIT[n] = s;
    return 0;
  }
  const room = MIRE.cap * m.ROOM[n] * MIRE.layers - m.D[n] - m.IN[n];
  const x = Math.min(amt, room);
  if (x <= 0) return 0;
  m.IN[n] += x; m.D[t] -= x;
  if (!m.TMARK[n]) { m.TMARK[n] = 1; m.TOUCH[m.nTouch++] = n; }
  return x;
}

function advect(game, h, m) {
  const D = m.D, ACT = m.ACT, tick = game.tickN, every = MIRE.coldEvery;
  const lvl = h.mSpeed || 1;
  const blight = h.blight || null;
  const n0 = m.nAct;
  for (let i = 0; i < n0; i++) {
    const t = ACT[i];
    let d = D[t];
    if (d <= 0) continue;
    const hot = hotAt(m, t);
    if (!hot && (t + tick) % every !== 0) continue;
    const dt = hot ? DT : DT * every;
    // burning ground: a share dies every second, and nothing fuses here
    if (m.FIRE[t]) {
      const k = Math.min(d, (d * MIRE.fire + MIRE.fireFlat) * dt);
      D[t] = d -= k; killed(m, -1, k);
      if (d <= 0) continue;
    }
    const capT = MIRE.cap * m.ROOM[t], L = d / capT;
    const avail = d - m.SINK[t];   // a trench fills before anything flows on
    if (avail <= 0) { m.F[t] = 6; continue; }
    let dir = flowAt(h, t), mv = 7;
    // the Mire's moves (mireMoves.js): a live zone may turn the flow, make the mass run, or make it pile up
    if (m.mvN > 0) { mv = MV(h, t); if ((mv & 7) !== 7) dir = mv & 7; }
    m.F[t] = dir;
    let budget = avail;
    if (dir < 6) {
      // fb/mire (2026-12-28): the hives' rot is the Mire's own ground: it runs faster there (MIRE.rot; troops push the rot back)
      const pace = m.PACE[t] * (m.OBS[t] === OBS_WIRE ? .5 : 1) * (L > 1.5 ? .75 : 1) * lvl * (mv & 8 ? MOVE_RUN : 1) * (blight !== null && blight[t] ? MIRE.rot : 1);
      // fb/tidemass (2026-12-29; "they seem to hang back and not horde-crowd-surge up"): a thin hex (under a layer: the
      // stragglers behind the body) runs up to MIRE.catchUp faster, so the rear closes on the front and the mass arrives
      // as one surge instead of smearing out along its path into a long thin tail
      const frac = Math.min(.8, MIRE.speed * pace * dt / HEX * (L < 1 ? 1 + MIRE.catchUp * (1 - L) : 1));
      const want = avail * frac;
      const n = NB[t * 6 + dir];
      let moved = pushInto(m, t, n, want, L);
      if (moved < want * .5) {
        // blocked: lobes peel off round it (both sides, the left first on even hexes)
        const rest = (want - moved) * .5, a = (t & 1) ? 1 : 5, b = 6 - a;
        moved += pushInto(m, t, NB[t * 6 + (dir + a) % 6], rest, L);
        moved += pushInto(m, t, NB[t * 6 + (dir + b) % 6], rest, L);
      }
      budget -= moved;
    }
    // pressure: a pile over one layer spills into lower neighbours (ridges spread along a wall, the mass envelops)
    if (L > 1.02 && budget > 0) {
      const k = Math.min(.9, MIRE.press * dt) * (mv & 16 ? MOVE_PILE : 1);
      let spill = 0;
      const lim = budget * .5;
      for (let e = 0; e < 6 && spill < lim; e++) {
        const n = NB[t * 6 + e];
        if (n < 0 || m.BLOCK[n] && !m.OBS[n]) continue;
        const ln = (D[n] + m.IN[n]) / (MIRE.cap * m.ROOM[n]);
        const diff = L - ln;
        if (diff <= .25) continue;
        spill += pushInto(m, t, n, Math.min(lim - spill, diff * capT * k / 2), L);
      }
    }
  }
  // land what moved; drop emptied hexes; total
  for (let i = 0; i < m.nTouch; i++) {
    const n = m.TOUCH[i];
    D[n] += m.IN[n]; m.IN[n] = 0; m.TMARK[n] = 0;
    activate(m, n);
  }
  m.nTouch = 0;
  let w = 0, total = 0;
  for (let i = 0; i < m.nAct; i++) {
    const t = ACT[i];
    if (D[t] < .02) { m.lostAcc += D[t]; D[t] = 0; m.INACT[t] = 0; m.F[t] = 6; continue; }
    ACT[w++] = t; total += D[t];
  }
  m.nAct = w;
  m.total = total;
}

// ------------------------------------------------------------------ the Mire's moves (miremoves, 2026-12-22; mireMoves.js)

let MVPREP = null, MV = null;
const MOVE_RUN = 1.35, MOVE_PILE = .15;   // a flank surge runs this much faster; a piling hex spreads this share of the usual
/** Installs the moves' hooks (mireMoves.js: the zones per step, the flow override per moving hex); avoids an import cycle. */
export function mireMoveHooks(prep, flow) { MVPREP = prep; MV = flow; }

/** Takes up to k creatures out of hex t (a move throws them elsewhere: mirePour puts them back); returns what was taken. */
export function mireTake(h, t, k) {
  const m = h.m;
  if (!m || t < 0 || !(k > 0)) return 0;
  const x = Math.min(m.D[t], k);
  m.D[t] -= x; m.total = Math.max(0, m.total - x);
  return x;
}

// ------------------------------------------------------------------ contact: the field strikes, swallows and floods

let WOUND = null;
/** Installs the strike function (hordeCreatures.wound: damage, breaches, the infected rising); avoids an import cycle. */
export function mireHooks(wound, slow, credit) { WOUND = wound; SLOW = slow; CREDIT = credit; }
let SLOW = null, CREDIT = null;

function contact(game, h, m) {
  const D = m.D, tick = game.tickN, time = game.time;
  const half = tick % 5 === 0;     // structures, trample, swallow and floods: every half second
  const src = m.src;
  src.owner = h.civ;
  const dps = MIRE.dps * (h.mDmg || 1);
  // units standing in the mass (every other tick per unit, staggered by id: two ticks of damage)
  for (const u of game.units.values()) {
    if (u.hp <= 0 || u.inside || u.tile < 0 || u.owner === h.civ) continue;
    const t = u.tile;
    let d = D[t];
    if (d < .5) continue;
    const def = ACTION_UNITS[u.type];
    if (!def || def.air && (u.altitude || 0) > .02 || !isPlayerCiv(game, u.owner)) continue;
    const vehicle = def.move === 'tracked' || def.move === 'wheeled';
    if (half && vehicle) {
      // a moving tracked hull crushes the thin mass; a thick one swallows the vehicle (pinned until the mass round it thins)
      if (def.move === 'tracked' && (u.speed || 0) > .15 && d < MIRE.swallow) {
        const k = Math.min(d, MIRE.trample);
        D[t] = d -= k; killed(m, u.owner, k);
        if (k >= 1) emit(game, { k: 'horde', o: 'trample', a: t, b: t, s: u.id, t: 0, d: Math.round(k), bx: r3(u.x), bz: r3(u.z) });
      }
      if (d >= MIRE.swallow) { u.pinnedUntil = time + .6; if (SLOW) SLOW(h, u); }
    } else if (half && d >= MIRE.fuse && SLOW) SLOW(h, u);   // wading through the slick
    if ((tick + u.id) % 2 !== 0 || !WOUND) continue;
    const slots = vehicle ? MIRE.slots.vehicle : MIRE.slots.infantry;
    src.tile = t; src.x = u.x; src.z = u.z;
    WOUND(game, h, src, u, Math.min(d, slots) * dps * DT * 2);
  }
  if (!half || !WOUND) return;
  // structures under the mass or with a pile against them; a trench section that floods
  for (const b of game.buildings.values()) {
    const t = b.tile;
    if (b.hp <= 0 || t < 0 || !isPlayerCiv(game, b.owner)) continue;
    const s = Math.min(MIRE.slots.building, D[t] + m.HIT[t]);
    if (s < .5) continue;
    src.tile = t; src.x = b.x; src.z = b.z;
    WOUND(game, h, src, b, s * dps * MIRE.vsB * .5);
  }
  m.HIT.fill(0);
}

/** Records k creatures killed by owner (-1: nobody) for scoring and the bounty (whole kills, flushed every tick). */
function killed(m, owner, k) {
  if (k <= 0) return;
  m.killAcc.set(owner, (m.killAcc.get(owner) || 0) + k);
}

function creditFlush(game, h, m) {
  if (!m.killAcc.size || !CREDIT) return;
  for (const [owner, k] of m.killAcc) {
    const whole = Math.floor(k + 1e-6);
    if (whole > 0) CREDIT(game, h, whole, owner);
    if (k - whole > 1e-6) m.killAcc.set(owner, k - whole); else m.killAcc.delete(owner);
  }
}

// ------------------------------------------------------------------ blasts (artillery, bombs, rockets, grenades)

/**
 * A blast of `radius` (world units) and `damage` at `aim` on the field (actionCombat.resolveProjectiles): every hex
 * within reach loses a share of its mass (MIRE.blastCore at the centre, falling off to the edge, more for bigger blasts
 * and harder hits), the survivors in the core are thrown clear into the ring round it (a hole opens, bodies fly), and
 * the kills go to the shooter. Emits {k:'horde', o:'throw', bx, bz, r, d: killed, f: thrown} for the client.
 */
export function mireBlast(game, aim, radius, damage, owner) {
  const h = game.horde;
  if (!isMire(h) || !h.m || h.m.total <= 0 || radius <= 0) return;
  const m = h.m, c = tileAt(aim.x, aim.z);
  if (c < 0) return;
  const reach = radius + .9, hp = MIRE.hp * (h.mHp || 1);
  const power = Math.min(1, Math.max(.15, damage / (hp * 6)));
  let kills = 0, thrown = 0;
  const near = disk(c, Math.max(1, Math.ceil(reach / HEX)));
  for (const t of near) {
    const d = m.D[t];
    if (d <= 0) continue;
    const dist = Math.hypot(dxBetween(aim.x, TILE_X[t]), TILE_Z[t] - aim.z);
    if (dist > reach) continue;
    const fall = 1 - dist / reach;
    const share = Math.min(.95, MIRE.blastCore * fall * Math.min(1.6, .5 + radius) * power);
    const k = d * share;
    m.D[t] = d - k; kills += k;
    // throw: survivors of the hex at the centre fly into the neighbours away from the aim
    if (t === c && m.D[t] > 1) {
      const x = Math.min(m.D[t] * .6, MIRE.throwMax * (.5 + radius));
      let put = 0;
      for (let e = 0; e < 6; e++) {
        const n = NB[t * 6 + e];
        if (n < 0 || m.BLOCK[n] || m.OBS[n] >= OBS_STOREY) continue;
        m.D[n] += x / 6; put += x / 6; activate(m, n);
      }
      m.D[t] -= put; thrown += put;
    }
  }
  if (kills <= 0) return;
  m.total = Math.max(0, m.total - kills);
  killed(m, owner, kills);
  emit(game, { k: 'horde', o: 'throw', a: c, b: c, bx: r3(aim.x), bz: r3(aim.z), r: r2(radius), d: Math.round(kills), f: Math.round(thrown) });
}

// ------------------------------------------------------------------ knots: how the players fight the field

let SPAWN = null;
/** Installs the knot factory (horde.js spawnCreature: one Blight unit, every field in order). */
export function mireSpawner(fn) { SPAWN = fn; }

const blockOf = (m, t) => (t < 0 ? -1 : (((t / W) | 0) >> 1) * m.KW + ((t % W) >> 1));

/** Bodies combat took off each knot since the last tick come off its block's hexes (in proportion to their mass). */
function knotLosses(game, h, m) {
  if (!m.knots.size) return;
  for (const [kb, u] of m.knots) {
    const alive = u.hp > 0 && game.units.get(u.id) === u;
    const lost = u.sync - (alive ? u.n : 0);
    if (lost > 0) takeFromBlock(m, kb, lost);
    if (!alive) { m.knots.delete(kb); if (game.units.get(u.id) === u) game.units.delete(u.id); }
  }
}

function takeFromBlock(m, kb, k) {
  const bq = (kb % m.KW) << 1, br = ((kb / m.KW) | 0) << 1;
  let sum = 0;
  for (let dr = 0; dr < 2; dr++) for (let dq = 0; dq < 2; dq++) { const t = (br + dr) * W + bq + dq; if (t < N && bq + dq < W) sum += m.D[t]; }
  if (sum <= 0) return;
  const f = Math.min(1, k / sum);
  for (let dr = 0; dr < 2; dr++) for (let dq = 0; dq < 2; dq++) { const t = (br + dr) * W + bq + dq; if (t < N && bq + dq < W) m.D[t] *= 1 - f; }
  m.total = Math.max(0, m.total - Math.min(k, sum));
}

/** Knots for the occupied blocks in the hot area (created, re-placed and resized), removed where the mass left. */
function knotsRebuild(game, h, m) {
  const D = m.D, KS = m.KS, KX = m.KX, KZ = m.KZ, KC = m.KC, KL = m.KL, KM = m.KM;
  m.nK = 0;
  for (let i = 0; i < m.nAct; i++) {
    const t = m.ACT[i];
    if (!hotAt(m, t)) continue;
    const kb = blockOf(m, t), d = D[t];
    if (!KM[kb]) { KM[kb] = 1; KL[m.nK++] = kb; KS[kb] = 0; KX[kb] = 0; KZ[kb] = 0; KC[kb] = 0; }
    const bq = (kb % m.KW) << 1, br = ((kb / m.KW) | 0) << 1, a = br * W + bq;
    KS[kb] += d; KX[kb] += dxBetween(TILE_X[a], TILE_X[t]) * d; KZ[kb] += (TILE_Z[t] - TILE_Z[a]) * d; KC[kb]++;
  }
  const bh = MIRE.hp * (h.mHp || 1);
  for (let i = 0; i < m.nK; i++) {
    const kb = KL[i];
    const s = KS[kb];
    let u = m.knots.get(kb);
    if (s < .5) { if (u) { m.knots.delete(kb); game.units.delete(u.id); } continue; }
    const bq = (kb % m.KW) << 1, br = ((kb / m.KW) | 0) << 1, a = br * W + bq;
    const x = r3(wrapX(TILE_X[a] + KX[kb] / s)), z = r3(TILE_Z[a] + KZ[kb] / s), n = Math.max(1, Math.round(s));
    const tile = tileAt(x, z);
    if (!u) {
      if (m.knots.size >= MIRE.knotCap || !SPAWN) continue;
      u = SPAWN(game, h, MIRE_TYPE, n, x, z, bh);
      if (!u) continue;
      m.knots.set(kb, u);
    }
    u.x = x; u.z = z; u.tile = tile >= 0 ? tile : a;
    u.bh = bh; u.n = n; u.hp = r2(n * bh); u.maxHp = u.hp; u.sync = n;
    u.radius = r3(.55 + .18 * Math.min(4, KC[kb]));
    u.thick = r2(1 + Math.min(5, s / KC[kb] / MIRE.fuse));
    u.wave = h.wave;
  }
  // knots of blocks that went cold or empty (KM still marks this tick's blocks)
  for (const [kb, u] of m.knots) if (!KM[kb]) { m.knots.delete(kb); game.units.delete(u.id); }
  for (let i = 0; i < m.nK; i++) KM[KL[i]] = 0;
}

// ------------------------------------------------------------------ threats for the HUD and the minimap

/** The ten heaviest occupied 7x7-unit cells: [x, z, creatures, heavy] (heavy 2: a pile over two layers, 1: fused). */
export function mireThreats(h, out) {
  const m = h.m;
  out.length = 0;
  if (!m || !m.nAct) return out;
  const cells = new Map();
  for (let i = 0; i < m.nAct; i++) {
    const t = m.ACT[i], d = m.D[t];
    const x = TILE_X[t], z = TILE_Z[t], key = Math.floor(x / 7) * 4096 + Math.floor(z / 7);
    const heavy = d > MIRE.cap * 2 ? 2 : d >= MIRE.fuse ? 1 : 0;
    const c = cells.get(key);
    if (c) { c[0] += x * d; c[1] += z * d; c[2] += d; if (heavy > c[3]) c[3] = heavy; } else cells.set(key, [x * d, z * d, d, heavy]);
  }
  const list = [...cells.values()].sort((a, b) => b[2] - a[2] || a[0] - b[0]).slice(0, 10);
  for (const c of list) out.push([r2(c[0] / c[2]), r2(c[1] / c[2]), Math.round(c[2]), c[3]]);
  return out;
}

// ------------------------------------------------------------------ the wire

const WIRE_VERSION = 1, KEY_EVERY = 10;
/** Quantised mass: 0 empty, 1..255 = sqrt(D / (cap x layers)) (fine at the thin end, where bodies are counted). */
const qMass = (d) => (d < .25 ? 0 : Math.max(1, Math.min(255, Math.round(255 * Math.sqrt(d / (MIRE.cap * MIRE.layers))))));

/**
 * The field for the clients (horde wire 'mf'): base64 of
 *   u8 version, u8 flags (1 keyframe), u16 seq, u16 map width, varint count, then per hex: varint (tile - previous tile)
 *   (the first: tile + 0), u8 mass (qMass), u8 meta (bits 0-2 flow 0-5 / 6 holding; 3 burning: no fusing; 4 on a
 *   structure (climbing it); 5 a flooding trench; 6 knot target: thick mass with a vehicle swallowed; 7 at a fire line:
 *   a burning neighbour, 2026-12-19), u8 pile height
 *   (metres above the ground x 10: the layers over the first, plus the structure it stands on).
 * Deltas list the hexes whose quantised values changed since the last send (a hex that emptied: mass 0) and go out
 * every second snapshot (2.5 Hz); every KEY_EVERY-th send is a keyframe (the whole field; the client replaces its copy).
 * A client applies a delta only on top of the previous seq; otherwise it waits for the next keyframe (at most 4 s).
 * keyframe(): the whole field as last sent, for a viewer that joins (ActionGame passes `full`).
 */
export function mireWire(game, h) {
  const m = h.m;
  if (!m) return undefined;
  if (m.wireTick === game.tickN) return m.wireStr || undefined;
  m.wireTick = game.tickN;
  m.wireStr = '';
  m.odd = !m.odd;
  if (m.odd) return undefined;   // every second snapshot
  const key = m.sends % KEY_EVERY === 0;
  m.sends++;
  m.seq = (m.seq + 1) & 0xffff;
  const out = writer(m);
  let prev = -1, count = 0;
  const D = m.D;
  // the hexes to look at: every occupied hex, and every hex the clients still hold mass for (it may have emptied)
  const list = m.TOUCH, n = m.nAct;
  let nl = 0;
  for (let i = 0; i < n; i++) { const t = m.ACT[i]; m.TMARK[t] = 1; list[nl++] = t; }
  for (let i = 0; i < m.nHeld; i++) { const t = m.HELD[i]; if (!m.TMARK[t]) { m.TMARK[t] = 1; list[nl++] = t; } }
  for (let i = 0; i < nl; i++) m.TMARK[list[i]] = 0;
  sortInt(list, nl);
  m.nHeld = 0;
  for (let i = 0; i < nl; i++) {
    const t = list[i], d = D[t];
    const q = qMass(d);
    let meta = 0, hq = 0;
    if (q) {
      meta = m.F[t] & 7;
      if (m.FIRE[t]) meta |= 8;
      if (m.OBS[t] >= OBS_STOREY && !m.FIRE[t]) meta |= 16;
      if (m.SINK[t] > 0) meta |= 32;
      const layers = d / (MIRE.cap * m.ROOM[t]);
      // 2026-12-19: bit 7, tar at a fire line (a burning neighbour): the client draws the front recoiling
      if (!m.FIRE[t] && (m.FIRE[NB[t * 6]] || m.FIRE[NB[t * 6 + 1]] || m.FIRE[NB[t * 6 + 2]] || m.FIRE[NB[t * 6 + 3]] || m.FIRE[NB[t * 6 + 4]] || m.FIRE[NB[t * 6 + 5]])) meta |= 128;
      const metres = Math.max(0, layers - 1) + (m.FIRE[t] ? 0 : m.OBS[t] / 10) - (m.SINK[t] > 0 ? 1.5 : 0);
      hq = Math.max(0, Math.min(255, Math.round(metres * 10)));
    }
    const old = m.SQ[t];
    const change = key || (q !== old && (Math.abs(q - old) >= (old > 40 ? 3 : 1) || q === 0 || old === 0)) || (q > 0 && (meta !== m.SM[t] || Math.abs(hq - m.SH[t]) >= 3));
    if (change) { m.SQ[t] = q; m.SM[t] = meta; m.SH[t] = hq; }
    if (m.SQ[t]) m.HELD[m.nHeld++] = t;
    if (!change || key && !q) continue;
    out.varint(prev < 0 ? t : t - prev - 1); prev = t;
    out.u8(q); out.u8(meta); out.u8(hq);
    count++;
  }
  m.wireStr = out.finish(key ? 1 : 0, m.seq, count);
  return m.wireStr;
}

/** The whole field as the clients hold it after the last send (for a viewer that joins: ActionGame passes `full`). */
export function mireKeyframe(game, h) {
  const m = h.m;
  if (!m) return undefined;
  if (m.keyTick === game.tickN) return m.keyStr;
  const out = writer(m);
  let prev = -1, count = 0;
  for (let i = 0; i < m.nHeld; i++) {   // HELD is in tile order
    const t = m.HELD[i];
    out.varint(prev < 0 ? t : t - prev - 1); prev = t;
    out.u8(m.SQ[t]); out.u8(m.SM[t]); out.u8(m.SH[t]);
    count++;
  }
  m.keyTick = game.tickN;
  m.keyStr = out.finish(1, m.seq, count);
  return m.keyStr;
}

function sortInt(a, n) {
  if (n < 32) { for (let i = 1; i < n; i++) { const v = a[i]; let j = i - 1; while (j >= 0 && a[j] > v) { a[j + 1] = a[j]; j--; } a[j + 1] = v; } return; }
  a.subarray(0, n).sort();
}

const HDR = 9;
/** A byte writer over the state's reused buffer: header (9 bytes: version, flags, seq u16, width u16, count u24), records. */
function writer(m) {
  let p = HDR;
  const grow = (k) => { if (p + k > m.buf.length) { const b = new Uint8Array(m.buf.length * 2); b.set(m.buf); m.buf = b; } };
  return {
    u8(v) { grow(1); m.buf[p++] = v; },
    varint(v) { grow(5); while (v >= 128) { m.buf[p++] = (v & 127) | 128; v >>>= 7; } m.buf[p++] = v; },
    finish(flags, seq, count) {
      const b = m.buf;
      b[0] = WIRE_VERSION; b[1] = flags; b[2] = seq & 255; b[3] = (seq >> 8) & 255; b[4] = W & 255; b[5] = (W >> 8) & 255;
      b[6] = count & 255; b[7] = (count >> 8) & 255; b[8] = (count >> 16) & 255;
      return Buffer.from(b.buffer, b.byteOffset, p).toString('base64');
    },
  };
}

/** Constants the client needs to draw the field (horde wire 'mfc', once a second with the econ block). */
export const mireConstants = () => [MIRE.fuse, MIRE.cap, MIRE.layers, MIRE.swallow, WIRE_VERSION];
