// The Blight (zombie modes; docs/blight/DESIGN.md, CATALOG.md; first version docs/gameplay-overhaul/HORDE_MODE.md).
//
// The Blight is an extra, non-playing civ that owns the creatures, their hives and (in Purge) the Heart. It runs in
// every match with the objective 'horde' and, as a third party, in the other objectives when rules.blightOutbreak is set.
// Modes (rules.blightMode under 'horde'):
//   survival  endless waves, score;                           holdout  survive a set number of waves, the last is The Tide;
//   purge     burn every hive, then the shielded Heart;        versus   teams hold out against one Blight, kills send spite;
//   outbreak  (rule) slow waves from hives in neutral land at whoever is nearest; the normal objective decides the match.
// Difficulty (rules.blightDifficulty) scales budgets, creatures, pressure, breathers, the infection and payouts.
//
// Waves are planned from a points budget that grows with the wave number and the elapsed time (hordeDefs.js). The live
// creature count is capped for the server's sake (capFor: grows with the players); strength beyond the cap becomes
// elite levels, never more bodies. Creature behaviour, the flow fields and the infection live in hordeCreatures.js.
//
// Cost: the Blight's units are kept in h.live (id -> unit), so no step scans game.units; nothing here allocates per tick
// in steady state (the wire is built once per tick and shared by every viewer).
//
// Lane maps (2026-12-13, docs/blight/DESIGN.md §8): a Blight map with predefined approaches (mapCatalog `lanes`,
// game.mapHints.lanes) sends every wave down its lanes only: the next wave's lanes are chosen and announced at the start
// of the breather (HUD, minimap, ground chevrons), its hives grow at the lane spawns, its creatures follow the lane's
// waypoints to the gate before they hunt, and later waves open more lanes. On every map a wave spawns only where no
// player building or ground unit stands within SPAWN_CLEAR; on a lane map also only beyond the gate (actionMap checks
// the authored spawns; tunnellers surface in the lane outside the gate, never in a base).
//
// Determinism: game.rng only, fixed iteration orders (Map insertion order), fields rebuilt on tick cadences and saved
// with the match (serializeHorde / restoreHorde). Derived state (rot map, live list) is rebuilt on restore.

import { N, T } from './constants.js';
import { NB, disk, dist } from './hex.js';
import { centerOf, distance, dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { UNIT_KEYS, makeUnit } from './unitShape.js';
import { Diplomacy } from './diplomacy.js';
import {
  BLIGHT_MODES, CREATURES, HORDE, HORDE_COLOR, HORDE_NAME, HORDE_OBJECTIVE, bossCount, breatherSeconds, capFor, difficultyOf,
  hordeLevel, hordeScale, isHordeType, planRoster, rosterBodies, scoreMultiplier, wavePoints,
} from './hordeDefs.js';
import { MOVE, PROFILE, creaturesTick, deathBurst, defOf, isNest, r2, r3 } from './hordeCreatures.js';
import { blazeStep, creditKills, creditWorm, formPack, mergeInto, packMaxOf, packScale, pendingOps, rebuildFire, recount, slowUnit, slowedStep, wireStep } from './hordePacks.js';
import { wound } from './hordeCreatures.js';
// the Mire (2026-12-18, R7 R8 R21 R56): the horde as a density field (mire.js); the creature roster above stays behind
// rules.blightRoster 'legacy' (or SE_BLIGHT_LEGACY=1) until the Mire is signed off
import { MIRE, MIRE_TYPE, isMire, mireConstants, mireHooks, mireKeyframe, mireLoad, mirePour, mireSave, mireSpawner, mireState, mireStep, mireThreats, mireTotal, mireWire } from './mire.js';

export { HORDE_OBJECTIVE, isHordeType, PROFILE };
const HORDE_TEAM = 11;
const PHASES = ['prep', 'breather', 'wave', 'over'];
const MODE_INDEX = { survival: 0, holdout: 1, purge: 2, versus: 3, outbreak: 4 };
const DIFF_INDEX = { recruit: 0, veteran: 1, nightmare: 2, apocalypse: 3 };
const NO_LIMIT = 1e9;               // a wave without a time limit (Holdout's Tide)
const RECEDE_SECONDS = 20;          // a burned hive's rot dries up over this long (1 hex a second, at most this)
const REGROUP_LOSSES = 8;           // units lost in one wave that earn the squad a longer breather and a bigger drop
// the Mire's field strikes through hordeCreatures.wound, slows through hordePacks.slowUnit, scores through creditKills, and
// its knots are ordinary Blight units built here (spawnCreature, outside h.live)
mireHooks(wound, slowUnit, creditKills);
mireSpawner((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, null, bh, true));
// the Worm (2026-12-19, mireWorm.js): on a boss wave part of the Mire fuses into a tar worm that leaps, splashes and burrows
import { WORM_TYPE, wormAt, wormHooks, wormMass, wormPlan, wormStep, wormWire, wormsLeft } from './mireWorm.js';
wormHooks((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, null, bh, true), wound, (game, h, owner) => creditWorm(game, h, owner));
// Spore Spires (2026-12-19, mireSpires.js): the Mire's anti-air, grown out of thick slick under the players' aircraft
import { SPIRE_TYPE, spireHooks, spireStep, spireWire } from './mireSpires.js';
spireHooks((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, null, bh, true), wound);
const MIRE_CHUNK = 250;              // a Mire wave's roster entries (creatures each): groups and the burrowing share split on them
export const SPAWN_CLEAR = 14;      // world units: no wave spawns this close to a player building or ground unit
const LANE_HIVE_R = 9;              // lane maps: a lane's hives grow within this of its spawn
const LANE_RING = [6, 11];          // lane maps: a held spawn falls back to points this far out round it

// ------------------------------------------------------------------ setup

/** A new Blight match: adds The Blight as the last civ and grows its first hives. Called by ActionGame (not on restore). */
export function setupHorde(game, options = {}) {
  const id = game.civs.length;
  const slot = { human: false, name: HORDE_NAME };
  game.slotsDef.push({ ...slot });
  // Keys are added in the order a restored save rebuilds them (Game: makeCiv, ruleset; ActionGame.initCiv; then the
  // saved extras), so the state hash of a live match equals that of its restored save.
  const civ = game.makeCiv(id, slot);
  civ.ruleset = game.ruleset;
  Object.assign(civ, { isAI: false, color: HORDE_COLOR, leader: HORDE_NAME });
  game.initCiv(civ, { materials: 0, energy: 0 });
  civ.team = HORDE_TEAM;
  civ.horde = true;
  game.civs.push(civ);
  game.diplomacy = new Diplomacy(game);   // the action ruleset never reads it; sized for every civ so saves stay regular
  const rules = game.rules || {};
  const outbreak = game.scenario !== HORDE_OBJECTIVE ? (BLIGHT_MODES.outbreak[rules.blightOutbreak] ? rules.blightOutbreak : 'low') : null;
  const mode = outbreak ? 'outbreak' : MODE_INDEX[rules.blightMode] != null && rules.blightMode !== 'outbreak' ? rules.blightMode : 'survival';
  const diffKey = DIFF_INDEX[rules.blightDifficulty] != null ? rules.blightDifficulty : 'veteran';
  const diff = difficultyOf(diffKey);
  const squad = livePlayers(game);
  const ob = outbreak ? BLIGHT_MODES.outbreak[outbreak] : null;
  const legacy = legacyRoster(rules);
  // the Mire's field costs the same at any count: its live budget is ten times the creature roster's (HordeBench: up to 200,000)
  const cap = Number.isInteger(options.hordeCap) ? Math.max(40, Math.min(legacy ? HORDE.capMax : 200000, options.hordeCap))
    : legacy ? capFor(squad.length, diff, ob ? ob.cap : 1) : Math.min(150000, Math.round(capFor(squad.length, diff, ob ? ob.cap : 1) * 10));
  const prep = Number.isFinite(options.hordePrep) ? Math.max(5, options.hordePrep) : ob ? ob.firstAt : HORDE.prep * diff.prep;
  const teams = [...new Set(squad.map((c) => c.team))].sort((a, b) => a - b);
  game.horde = {
    v: 5, civ: id, mode, diff: diffKey, outbreak, cap, wave: 0, phase: 'prep', phaseEnd: r2(game.time + prep),
    startedAt: game.time, waveStart: 0, waveLimit: 0, waveTotal: 0, riseBudget: 6, warned: 0, groups: [], risings: [], hives: [], hiveLostAt: -999, carry: 0,
    clockAt: 0, squad: squad.length, teams, spite: {}, killsAt: {}, lostAt: 0, regrow: 0, heart: 0, heartStage: 0, heartPrev: 0, final: 0, receding: [], outcome: null,
    lanes: laneState(game), next: [], cur: [], cx: 0, cz: 0,
    // packs (2026-12-14, hordePacks.js): burning ground rows, pending broodsac bursts, tracked hulls a thick pack slows
    blaze: [], blazeVer: 0, broods: [], slowed: [],
    stats: { score: 0, kills: {}, killed: 0, hivesBurned: 0, risen: 0, lost: 0, peak: 0, cleared: 0, bosses: 0, supplies: 0, bounty: 0, endedAt: null },
    fields: { soft: null, hard: null, softAt: -1, hardAt: -1, flank: null, flankAt: -1, q: [], jKind: '', jN: 0, jWant: 0, jSettled: 0, jDir: null, jFW: null, jWANT: null, jDanger: null, jHT: null, jHK: null },
    // the Mire (mire.js): legacy = the old creature roster; the wave's health, damage and pace multipliers for the field
    legacy, mHp: 1, mDmg: 1, mSpeed: 1,
    worms: [], wormSeq: 0,   // the Worm (mireWorm.js)
  };
  const h = game.horde;
  defendedCentre(game, h);
  rebuildTransient(game);
  if (mode === 'holdout') h.final = BLIGHT_MODES.holdout.waves[diffKey] || BLIGHT_MODES.holdout.waves.veteran;
  if (h.lanes.length) h.next = pickLanes(game, h, 1);
  for (const c of squad) h.killsAt[c.id] = c.kills || 0;
  if (mode === 'outbreak') return;   // the first hives erupt when the outbreak begins (phaseStep)
  const extra = Math.max(0, squad.length - 1);
  const first = mode === 'purge' ? BLIGHT_MODES.purge.hives + BLIGHT_MODES.purge.hivesPerPlayer * extra : Math.min(HORDE.hiveMax, HORDE.hiveFirst + extra);
  if (mode === 'purge') growHeart(game, h);
  for (let i = 0; i < first; i++) growHive(game, h, true);
}

/** The legacy creature roster instead of the Mire: rules.blightRoster 'legacy', or SE_BLIGHT_LEGACY=1 on the server. */
function legacyRoster(rules) {
  return rules.blightRoster === 'legacy' || (typeof process !== 'undefined' && process.env?.SE_BLIGHT_LEGACY === '1');
}

/** The players' civs (everyone but The Blight). */
export function players(game) { return game.civs.filter((c) => !c.horde); }
function livePlayers(game) { return game.civs.filter((c) => !c.horde && c.alive); }

// ------------------------------------------------------------------ lanes (Blight lane maps) and safe spawns

/**
 * The lanes of a Blight lane map (game.mapHints.lanes, actionMap.blightLanes), as saved state: name, the wave it opens,
 * its half-width (world units), the spawn point (x, z), the gate (gx, gz), the point before the gate (ax, az: the
 * direction the horde comes in, for the telegraph) and the waypoints [x, z, px, pz] from the spawn to the gate, each
 * with the unit normal of the stretch that ends there (creatures spread across the lane along it). [] elsewhere.
 */
function laneState(game) {
  const lanes = game.mapHints?.lanes;
  if (!lanes?.length || game.scenario !== HORDE_OBJECTIVE) return [];
  return lanes.map((l) => {
    const s = centerOf(l.spawn), pts = l.path.map((t) => centerOf(t));
    let px = s.x, pz = s.z;
    const path = pts.map((p) => {
      const dx = dxBetween(px, p.x), dz = p.z - pz, len = Math.hypot(dx, dz) || 1;
      px = p.x; pz = p.z;
      return [r2(p.x), r2(p.z), r3(-dz / len), r3(dx / len)];
    });
    const g = pts[pts.length - 1], a = pts.length > 1 ? pts[pts.length - 2] : s;
    return { key: l.key, name: l.name, opens: l.opens, width: r2((l.width || 5) * 1.73), x: r2(s.x), z: r2(s.z), gx: r2(g.x), gz: r2(g.z), ax: r2(a.x), az: r2(a.z), path };
  });
}

/** The middle of the players' starts: "behind the players" is measured from here (lane maps). */
function defendedCentre(game, h) {
  let x = 0, z = 0, n = 0;
  for (const c of players(game)) { const s = game.sites[c.id]; if (s) { x += s.x; z += s.z; n++; } }
  if (n) { h.cx = r2(x / n); h.cz = r2(z / n); }
}

/**
 * The lanes a wave comes down: every lane open by then (lane.opens <= wave), a newly opened one always, one lane for
 * waves 1-5, two for 6-10 and so on; The Tide uses them all. Indices, ascending.
 */
function pickLanes(game, h, wave) {
  const open = [];
  for (let i = 0; i < h.lanes.length; i++) if (h.lanes[i].opens <= wave) open.push(i);
  if (!open.length) return h.lanes.length ? [0] : [];
  const tide = h.final > 0 && wave >= h.final;
  const want = tide ? open.length : Math.min(open.length, Math.max(h.mode === 'versus' ? h.teams.length : 1, 1 + Math.floor((wave - 1) / 5)));
  const fresh = open.filter((i) => h.lanes[i].opens === wave && wave > 1);
  const rest = open.filter((i) => !fresh.includes(i));
  for (let i = rest.length - 1; i > 0; i--) { const j = Math.floor(game.rng() * (i + 1)); const t = rest[i]; rest[i] = rest[j]; rest[j] = t; }
  return [...fresh, ...rest].slice(0, Math.max(want, fresh.length)).sort((a, b) => a - b);
}

/** "the North Pass and the Mill Bridge" */
function laneNames(h, list) {
  const names = list.map((i) => h.lanes[i]?.name).filter(Boolean);
  return names.length <= 1 ? names[0] || '' : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
}

/** Whether (x, z) is at least `r` from every player building and ground unit (a wave may spawn there). */
export function clearOfPlayers(game, h, x, z, r = SPAWN_CLEAR) {
  const r2s = r * r;
  for (const b of game.buildings.values()) {
    const c = game.civs[b.owner];
    if (!c || c.horde || b.hp <= 0) continue;
    const dx = dxBetween(x, b.x), dz = b.z - z;
    if (dx * dx + dz * dz < r2s) return false;
  }
  for (const u of game.units.values()) {
    if (u.owner === h.civ || u.hp <= 0 || u.inside || u.altitude > 0) continue;
    const c = game.civs[u.owner];
    if (!c || c.horde) continue;
    const dx = dxBetween(x, u.x), dz = u.z - z;
    if (dx * dx + dz * dz < r2s) return false;
  }
  return true;
}

/**
 * Where a group may come up: its own point if no player is near; else (lane maps) its lane's spawn and points further
 * out round it, then the spawns of the wave's other lanes; else (other maps) the other sources. Null: every candidate
 * is held by the players (the group waits).
 */
function safeSpot(game, h, g) {
  if (clearOfPlayers(game, h, g.x, g.z)) return g;
  if (h.lanes.length) {
    const order = g.ln >= 0 ? [g.ln, ...h.cur.filter((i) => i !== g.ln)] : h.cur;
    for (const i of order) {
      const L = h.lanes[i];
      if (!L) continue;
      const out = Math.hypot(dxBetween(h.cx, L.x), L.z - h.cz) - 2;   // never nearer the players than the spawn
      if (clearOfPlayers(game, h, L.x, L.z)) return { x: L.x, z: L.z, ln: i };
      for (const rr of LANE_RING) for (let k = 0; k < 8; k++) {
        const a = k * Math.PI / 4, x = L.x + Math.sin(a) * rr, z = L.z + Math.cos(a) * rr;
        if (Math.hypot(dxBetween(h.cx, x), z - h.cz) < out || tileAt(x, z) < 0 || !clearOfPlayers(game, h, x, z)) continue;
        const p = standNear(game, { x, z }, .3, 1.2);
        if (p) return { x: r3(p.x), z: r3(p.z), ln: i };
      }
    }
    return null;
  }
  for (const s of spawnSources(game, h)) if (clearOfPlayers(game, h, s.x, s.z)) return s;
  return null;
}

/**
 * Lane maps (the Blight-aware AI, actionAI.blightStep): where a defender should hold for the current (or, between
 * waves, the next) wave: a few units inside the gate nearest `home` of the lanes in use, with (ox, oz) the unit
 * direction out through the gate. Null elsewhere.
 */
export function laneHold(game, home) {
  const h = game.horde;
  if (!h?.lanes?.length || !home) return null;
  const list = h.phase === 'wave' ? h.cur : h.next;
  let best = null, bd = 50;
  for (const i of list) {
    const L = h.lanes[i];
    if (!L) continue;
    const d = Math.hypot(dxBetween(home.x, L.gx), L.gz - home.z);
    if (d < bd) { bd = d; best = L; }
  }
  if (!best) return null;
  const dx = dxBetween(best.gx, home.x), dz = home.z - best.gz, len = Math.hypot(dx, dz) || 1, k = Math.min(len, 6) / len;
  return { x: r2(wrapX(best.gx + dx * k)), z: r2(best.gz + dz * k), ox: r3(-dx / len), oz: r3(-dz / len) };
}

/**
 * Maps without lanes (blight round 2, 2026-12-14; the Blight-aware AI): the front toward the nearest live hive within 60
 * of `home` (waves come from the hives), in laneHold's shape: a point 6 out from home (at most 40 % of the way), with
 * (ox, oz) the unit direction toward the hive. Null on lane maps (laneHold) and with no hive near.
 */
export function blightFront(game, home) {
  const h = game.horde;
  if (!h || h.lanes?.length || !home) return null;
  let best = null, bd = 60;
  for (const v of h.hives) {
    const u = game.units.get(v.id);
    if (!u || u.hp <= 0) continue;
    const d = Math.hypot(dxBetween(home.x, u.x), u.z - home.z);
    if (d < bd || d === bd && best && u.id < best.id) { bd = d; best = u; }
  }
  if (!best) return null;
  const ox = dxBetween(home.x, best.x) / (bd || 1), oz = (best.z - home.z) / (bd || 1), k = Math.min(6, bd * .4);
  return { x: r2(wrapX(home.x + ox * k)), z: r2(home.z + oz * k), ox: r3(ox), oz: r3(oz) };
}

// ------------------------------------------------------------------ persistence

const b64 = (a) => Buffer.from(a.buffer, a.byteOffset, a.byteLength).toString('base64');
const fromB64 = (s) => { const buf = Buffer.from(s, 'base64'); const out = new Uint8Array(buf.byteLength); out.set(buf); return out; };
const TRANSIENT = new Set(['blight', 'blightKey', 'live', 'count', 'wire', 'wireTick', 'wireEcon', 'cells', 'packs', 'fireT', 'fireN', 'fireKey', 'wireT', 'wireAt',
  'wireVer', 'wireSize', 'fb', 'm']);   // slowNow is saved: it gathers over a half second (slowedStep)

export function serializeHorde(game) {
  const h = game.horde;
  if (!h) return null;
  const saved = {};
  for (const [k, v] of Object.entries(h)) if (!TRANSIENT.has(k)) saved[k] = v;
  const fields = {};
  for (const [k, v] of Object.entries(h.fields)) fields[k] = v instanceof Uint8Array ? b64(v) : Array.isArray(v) ? [...v] : v;
  const out = { ...JSON.parse(JSON.stringify({ ...saved, fields: null })), fields };
  if (isMire(h)) out.mire = mireSave(h, game);   // the Mire's field: occupied hexes and their mass
  return out;
}

export function restoreHorde(game, data) {
  if (!data) return;
  const fields = {};
  for (const [k, v] of Object.entries(data.fields || {})) fields[k] = typeof v === 'string' && k !== 'jKind' ? fromB64(v) : v;   // jKind: the kind being built
  fields.soft ??= null; fields.hard ??= null; fields.softAt ??= -1; fields.hardAt ??= -1;
  // background field builds (hordeCreatures.fieldWork, 2026-12-14): a build in progress restores exactly
  for (const [k, v] of Object.entries({ flank: null, flankAt: -1, q: [], jKind: '', jN: 0, jWant: 0, jSettled: 0, jDir: null, jFW: null, jWANT: null, jDanger: null, jHT: null, jHK: null })) if (!(k in fields)) fields[k] = v;
  // keys in the saved order (the state hash of a restored match must equal the live one's)
  const { mire: mireSaved, ...rest } = data;
  const h = game.horde = { ...rest, fields };
  // a version-1 save (0.7.0): survival on veteran (missing keys are appended)
  const defaults = { mode: 'survival', diff: 'veteran', outbreak: null, waveLimit: 0, clockAt: 0, squad: 1, teams: [0], spite: {}, killsAt: {}, lostAt: 0,
    regrow: 0, heart: 0, heartStage: 0, heartPrev: 0, final: 0, receding: [], outcome: null, lanes: [], next: [], cur: [], cx: 0, cz: 0,
    blaze: [], blazeVer: 0, broods: [], slowed: [], legacy: false, mHp: 1, mDmg: 1, mSpeed: 1, worms: [], wormSeq: 0 };
  for (const [k, v] of Object.entries(defaults)) if (!(k in h)) h[k] = v;
  // the save bug (REQUESTS.md, 2026-12-12): the version and The Blight's civ index must survive any save, also one that
  // lost them (written by an older build, or by a tool that copied the state without them): the civ is the one flagged
  // horde. Keys stay in the saved order (the state hash of a restored match equals the live one's).
  h.v = 5;
  if (!Number.isInteger(h.civ) || !game.civs[h.civ]?.horde) h.civ = game.civs.findIndex((c) => c.horde);
  if (!h.stats.bounty) h.stats.bounty = h.stats.bounty || 0;
  rebuildTransient(game);
  if (isMire(h)) { mireLoad(game, h, mireSaved); recount(h); }   // the live count includes the field
}

/** Derived state (not saved): the corrupted-ground map, the Blight's live units, the shared wire. */
function rebuildTransient(game) {
  const h = game.horde;
  h.blight = new Uint8Array(N);
  h.blightKey = '';
  h.live = new Map();
  h.count = 0;
  h.cells = new Map();
  h.wire = null; h.wireTick = -1; h.wireEcon = false;
  h.packs = 0; if (!Array.isArray(h.slowNow)) h.slowNow = []; h.fb = null;
  h.fireT = null; h.fireN = 0; h.fireKey = -1; h.wireT = null; h.wireAt = null; h.wireVer = -1; h.wireSize = -1;
  for (const u of game.units.values()) if (u.owner === h.civ && u.hp > 0 && u.type !== MIRE_TYPE && u.type !== WORM_TYPE && u.type !== SPIRE_TYPE) h.live.set(u.id, u);   // knots: mire.js; worms: mireWorm.js; spires: mireSpires.js
  h.m = null;
  if (isMire(h)) mireState(h);
  recount(h);
  rebuildFire(h);
  refreshBlight(game, h);
}

// ------------------------------------------------------------------ the step

/** One simulation tick of The Blight (scheduled last in ActionGame.tick). */
export function hordeStep(game) {
  const h = game.horde;
  if (!h || game.over || h.phase === 'over') return;
  const time = game.time;
  noteDeaths(game, h, time);
  broodStep(game, h);
  recount(h);
  phaseStep(game, h, time);
  spawnGroups(game, h, time);
  risingStep(game, h, time);
  hiveStep(game, h, time);
  heartStep(game, h);
  blazeStep(game, h, time);
  wireStep(game, h);
  creaturesTick(game, h, time);   // flow fields and every creature (hordeCreatures.js)
  if (isMire(h)) mireStep(game, h);   // the Mire: the density field moves, piles, strikes; its knots follow (mire.js)
  if (isMire(h)) wormStep(game, h);   // the Worm: gathers, leaps, splashes, burrows (mireWorm.js)
  if (isMire(h)) spireStep(game, h);  // Spore Spires: grow under aircraft, lob globs at them (mireSpires.js)
  packOps(game, h);               // splits, climbs (hordePacks.js), after the loop over the creatures
  slowedStep(game, h);
  recount(h);
  if (h.count > h.stats.peak) h.stats.peak = h.count;
}

/**
 * Units of the Blight that died or left play since the last tick: burned hives, the Heart, a bloater shot before it
 * swelled (it pops short). Bodies are counted, scored and paid for as they die (hordePacks.hordeHit / killBodies); a
 * unit that died some other way still has its bodies in u.n and they count here (no bounty). A pack that merged,
 * climbed or a bloater that burst on its own (u.burst) leaves without a kill.
 */
function noteDeaths(game, h, time) {
  for (const [id, u] of h.live) {
    if (u.hp > 0 && game.units.get(id) === u) continue;
    h.live.delete(id);
    if (game.units.get(id) === u) game.units.delete(id);
    if (u.type === 'blight_hive') { hiveBurned(game, h, u, time); continue; }
    if (u.type === 'blight_heart') { heartBurned(game, h, u, time); continue; }
    if (u.burst) continue;
    if (u.n > 0) {
      h.stats.killed += u.n;
      h.stats.kills[u.type] = (h.stats.kills[u.type] || 0) + u.n;
      if (u.type === 'blight_broodsac') h.broods.push([r3(u.x), r3(u.z), u.n * CREATURES.blight_broodsac.brood, u.id, u.wave || 0]);
      u.n = 0;
    }
    if (u.type === 'blight_bloater') deathBurst(game, h, u);   // shot before it could swell: it pops short
  }
}

/**
 * Broodsac bursts (hordePacks: every broodsac body that dies): its crawlers join the nearest crawler pack within a hex
 * that has room, or come up as a new pack where it fell.
 */
function broodStep(game, h) {
  if (!h.broods.length) return;
  for (const [x, z, n, from, wave] of h.broods) {
    const tile = tileAt(x, z);
    let best = null, bd = 1.73;
    const max = packMaxOf(h, 'blight_crawler');
    for (const v of h.live.values()) {
      if (v.type !== 'blight_crawler' || v.hp <= 0 || !v.n || v.abKind || v.n + n > max) continue;
      const d = Math.hypot(dxBetween(x, v.x), v.z - z);
      if (d < bd) { bd = d; best = v; }
    }
    let to = best;
    if (best) {
      best.hp = r3(best.hp + n * best.bh);
      best.n += n; best.maxHp = r2(Math.max(best.hp, best.n * best.bh)); best.radius = packRadiusOf(best);
    } else {
      const p = standNear(game, { x, z }, CREATURES.blight_crawler.radius, 1.2);
      to = p ? spawnCreature(game, h, 'blight_crawler', n, p.x, p.z, wave) : null;
    }
    emit(game, { k: 'horde', o: 'burst', a: tile, b: tile, s: from, t: to ? to.id : 0, bx: r3(x), bz: r3(z), d: n, ty: 'blight_broodsac' });
  }
  h.broods.length = 0;
}

/** Splits and climbs queued during the creatures' loop (hordePacks.pendingOps): the new packs come up now. */
function packOps(game, h) {
  if (!pendingOps.length) return;
  for (const [op, id, k, x, z] of pendingOps) {
    const u = game.units.get(id);
    if (!u || u.hp <= 0 || !u.n) continue;
    if (op === 'split') {
      const p = standNear(game, { x, z }, CREATURES[u.type].radius, 1.2) || u;
      const v = spawnCreature(game, h, u.type, k, p.x, p.z, u.wave, null, u.bh);
      copyCourse(u, v);
      emit(game, { k: 'horde', o: 'split', a: u.tile, b: v.tile, s: u.id, t: v.id, d: k, ax: r3(u.x), az: r3(u.z), bx: r3(v.x), bz: r3(v.z) });
    } else if (op === 'climb') {
      const land = game.nav.nearest({ x: wrapX(x), z }, defOf(CREATURES[u.type].radius), .8);
      if (!land || tileAt(land.x, land.z) < 0) continue;
      const all = k >= u.n;
      // the far-side pack this pile climbs into (alive and still by the landing point), else a new one
      let far = u.climbTo ? game.units.get(u.climbTo) : null;
      if (far && (far.hp <= 0 || !far.n || far.bh !== u.bh || far.n + k > packMaxOf(h, u.type) || Math.hypot(dxBetween(far.x, land.x), far.z - land.z) > 1.6)) far = null;
      let moved = k;
      if (all) {
        moved = u.n;
        if (far) mergeQuiet(far, u);
        else {
          // the whole pack goes over: it lands as itself
          const ox = u.x, oz = u.z;
          u.x = r3(land.x); u.z = r3(land.z); u.tile = tileAt(u.x, u.z);
          game.movers.moved(u, ox, oz);
          u.pileWall = 0; u.pile = 0; u.climbCarry = 0; u.pileSent = 0; u.blocked = 0; u.climbTo = 0;
          emit(game, { k: 'horde', o: 'climb', a: tileAt(ox, oz), b: u.tile, s: u.id, t: u.id, d: moved, ax: r3(ox), az: r3(oz), bx: u.x, bz: u.z });
          continue;
        }
      } else {
        u.hp = r3(u.hp - k * u.bh); u.n -= k; u.radius = packRadiusOf(u);
        if (far) { far.hp = r3(far.hp + k * far.bh); far.n += k; far.maxHp = r2(Math.max(far.hp, far.n * far.bh)); far.radius = packRadiusOf(far); }
        else { far = spawnCreature(game, h, u.type, k, land.x, land.z, u.wave, null, u.bh); copyCourse(u, far); far.lw = 0; u.climbTo = far.id; }
      }
      emit(game, { k: 'horde', o: 'climb', a: u.tile, b: far.tile, s: u.id, t: far.id, d: moved, ax: r3(u.x), az: r3(u.z), bx: r3(far.x), bz: r3(far.z) });
    }
  }
  pendingOps.length = 0;
}

/** A whole pack joins another without an event of its own (the climb event names both). */
function mergeQuiet(keep, gone) {
  const n = keep.n + gone.n, f1 = keep.hp - (keep.n - 1) * keep.bh, f2 = gone.hp - (gone.n - 1) * gone.bh;
  keep.hp = r3((n - 1) * keep.bh + Math.min(f1, f2));
  keep.n = n; keep.maxHp = r2(Math.max(keep.hp, n * keep.bh)); keep.radius = packRadiusOf(keep);
  gone.hp = 0; gone.n = 0; gone.burst = 1;
}
const packRadiusOf = (u) => { const r = CREATURES[u.type].radius; return Math.round(r * (1 + 1.2 * (Math.sqrt(Math.max(1, u.n)) - 1)) * 1000) / 1000; };

/** A new pack split off (or climbed over) keeps its parent's course: lane, rally, frenzy. */
function copyCourse(u, v) {
  v.lane = u.lane; v.lw = u.lw; v.lwAt = u.lwAt; v.frenzyUntil = u.frenzyUntil; v.readyAt = u.readyAt; v.hTarget = u.hTarget;
}

void mergeInto;

// ------------------------------------------------------------------ waves

/** The wave level (0 at wave 1): health and speed scale with it. 2026-12-14: no time pressure any more. */
function level(game, h) {
  return hordeLevel(h.wave);
}

/** Players a wave is planned for: the squad's living players (an Outbreak is a side show: about half a player each). */
function planPlayers(game, h) {
  const n = livePlayers(game).length;
  return h.mode === 'outbreak' ? Math.max(1, Math.round(n * .5)) : Math.max(1, n);
}

function phaseStep(game, h, time) {
  if (h.phase === 'prep' || h.phase === 'breather') {
    if (h.mode !== 'outbreak' && time >= h.phaseEnd - 10 && h.warned !== h.wave + 1) {
      h.warned = h.wave + 1;
      const next = h.wave + 1, fin = h.final && next === h.final;
      const via = h.next.length ? ` It comes through ${laneNames(h, h.next)}.` : '';
      const text = fin ? `The Tide comes in 10 seconds. Hold this last wave and the line is yours.${via}` : `Wave ${next}${h.final ? ` of ${h.final}` : ''} in 10 seconds.${via}`;
      const gate = h.next.length ? h.lanes[h.next[0]] : null, tile = gate ? tileAt(gate.gx, gate.gz) : undefined;
      for (const c of livePlayers(game)) game.notify(c.id, text, { kind: 'warning', level: 'major', title: fin ? 'The Tide' : 'The Blight stirs', ...(tile >= 0 && { tile }) });
    }
    if (time >= h.phaseEnd) {
      // Outbreak: the hives erupt first, and their first creatures come 40 s later
      if (h.mode === 'outbreak' && h.wave === 0 && !h.hives.length && !h.erupted) { h.erupted = 1; eruptOutbreak(game, h); h.phaseEnd = r2(time + 40); return; }
      startWave(game, h, time);
    }
    return;
  }
  // a wave: over when everything it brought is dead, or after its time limit (stragglers stay on the field)
  let left = 0;
  for (const g of h.groups) left += rosterBodies(g.units);
  for (const u of h.live.values()) if (u.hp > 0 && u.wave === h.wave && !isNest(u.type)) left += u.n;
  if (isMire(h)) left += Math.round(mireTotal(h)) + wormsLeft(h);   // the Mire: everything alive in the field belongs to this wave (and its worms)
  // The Tide has no time limit, but a straggler wedged somewhere (a Colossus against a cliff) must not hold the win
  // hostage: past 1.5 normal limits with at most a handful left (3, or 3 % of the wave), it counts as held
  const tideHeld = h.waveLimit >= NO_LIMIT && left > 0 && left <= Math.max(3, Math.ceil(h.waveTotal * .03))
    && time - h.waveStart > (HORDE.maxWaveSeconds + 2.5 * h.wave) * 1.5;
  if (left > 0 && !tideHeld && time - h.waveStart < h.waveLimit) return;
  endWave(game, h, time, left === 0 || tideHeld);
}

/** The time a wave may take before the next breather starts anyway (stragglers then join the next wave). */
export function waveLimit(h) { return h.waveLimit || HORDE.maxWaveSeconds + 2.5 * h.wave; }

function startWave(game, h, time) {
  h.wave++;
  h.phase = 'wave';
  h.waveStart = time;
  if (!h.clockAt) h.clockAt = time;
  const diff = difficultyOf(h.diff), L = level(game, h), live = livePlayers(game);
  const tide = h.final > 0 && h.wave >= h.final;
  const mire = isMire(h);
  if (mire) { const sc = hordeScale(L); h.mHp = r3(sc.hp * diff.hp); h.mDmg = r3(sc.dmg * diff.dmg); h.mSpeed = r3(sc.speed); }
  const suddenDeath = h.mode === 'versus' && h.wave >= BLIGHT_MODES.versus.suddenDeathWave;
  let budgetMul = diff.budget * (tide ? BLIGHT_MODES.holdout.tideBudget : 1) * (suddenDeath ? BLIGHT_MODES.versus.suddenDeath : 1);
  if (h.mode === 'outbreak') budgetMul *= BLIGHT_MODES.outbreak[h.outbreak].budget;
  h.waveLimit = tide ? NO_LIMIT : h.mode === 'outbreak' ? Math.round(BLIGHT_MODES.outbreak[h.outbreak].cycle * .8) : HORDE.maxWaveSeconds + 2.5 * h.wave;
  h.lostAt = h.stats.lost;
  // lane maps: this wave comes down the lanes announced at the start of the breather
  if (h.lanes.length) { h.cur = h.next.length ? h.next : pickLanes(game, h, h.wave); h.next = []; }
  const sources = spawnSources(game, h);
  // Versus: each team gets its own share of the wave, from the source nearest its bases, grown by its rivals' spite
  const fronts = h.mode === 'versus' && h.teams.length > 1 ? versusFronts(game, h, sources) : [{ team: -1, share: 1, sources }];
  // lane maps: a fortified chokepoint every wave (HORDE.lanes): a little more strength, more of it siege strains
  const laneTune = h.lanes.length && h.mode !== 'versus' && h.wave >= HORDE.lanes.from ? HORDE.lanes : null;
  if (laneTune) budgetMul *= laneTune.budget;
  const window = 6 + Math.min(24, .6 * h.wave);
  const groups = [];
  let total = 0;
  for (const front of fronts) {
    // the swarm in packs and the wave's specials (hordeDefs.planRoster: [[type, bodies], ...])
    const roster = mire ? mireRoster(h, front.players ?? planPlayers(game, h), budgetMul * (front.spite ?? 1))
      : planRoster(h.wave, front.players ?? planPlayers(game, h), budgetMul * (front.spite ?? 1), laneTune ? laneTune.siege : 1, h.mode !== 'outbreak' || h.wave >= 4);
    for (let i = roster.length - 1; i > 0; i--) { const j = Math.floor(game.rng() * (i + 1)); const t = roster[i]; roster[i] = roster[j]; roster[j] = t; }
    // burrowing ambush: from wave HORDE.burrowFrom a share of the wave tunnels up close to a base of this front
    let burrow = [];
    if (h.mode !== 'outbreak' && h.wave >= HORDE.burrowFrom && game.rng() < Math.min(.85, .4 + .03 * (h.wave - HORDE.burrowFrom))) burrow = roster.splice(0, Math.max(3, Math.floor(roster.length * .25)));
    const src = front.sources;
    // surge: a wave comes as 1-3 bodies (lanes), each gathering at its rally point before it moves as one
    const lanes = Math.max(1, Math.min(3, src.length, 1 + Math.floor(roster.length / 12)));
    const size = Math.max(4, Math.ceil(roster.length / Math.max(lanes, Math.ceil(roster.length / 10))));
    const count = Math.max(1, Math.ceil(roster.length / size));
    const start = Math.floor(game.rng() * Math.max(1, src.length));
    for (let g = 0; g < count; g++) {
      const s = src[(start + (g % lanes)) % src.length];
      groups.push({ at: r2(time + window * g / count), kind: s.hive ? 'hive' : 'edge', hive: s.hive || 0, x: s.x, z: s.z, lane: g % lanes, ln: s.ln ?? -1, team: front.team, units: roster.slice(g * size, (g + 1) * size) });
    }
    const bosses = Math.round((bossCount(h.wave) + (tide ? BLIGHT_MODES.holdout.tideBosses : 0)) * (front.share < 1 ? Math.max(.5, front.share) : 1));
    for (let b = 0; b < bosses; b++) {
      const s = src[(start + b + 1) % src.length];
      const at = r2(time + window * .5 + b * 3);
      // the Mire: a worm instead of a Colossus; its mass pours out with the wave and it gathers there (mireWorm.js)
      const n0 = mire ? h.worms.length : 0;
      if (mire) { wormPlan(game, h, [{ x: s.x, z: s.z, team: front.team }], at); if (h.worms.length === n0) continue; }
      groups.push({ at, kind: s.hive ? 'hive' : 'edge', hive: s.hive || 0, x: s.x, z: s.z, boss: 1, lane: b % lanes, ln: s.ln ?? -1, team: front.team,
        units: mire ? [[MIRE_TYPE, wormMass()]] : [['blight_colossus', 1]], ...(mire && { worm: h.worms[n0].id }) });
    }
    if (burrow.length) {
      const p = burrowPoint(game, h, front.team);
      if (p) { const at = r2(time + Math.min(window, 8) + 4); groups.push({ at, kind: 'burrow', hive: 0, x: p.x, z: p.z, warn: r2(at - 4), ln: p.ln ?? -1, team: front.team, units: burrow }); }
      else groups.push({ at: r2(time + window), kind: src[0].hive ? 'hive' : 'edge', hive: src[0].hive || 0, x: src[0].x, z: src[0].z, ln: src[0].ln ?? -1, team: front.team, units: burrow });
    }
  }
  groups.sort((a, b) => a.at - b.at);
  for (const g of groups) { total += rosterBodies(g.units); h.groups.push(g); }
  h.waveTotal = total;
  // stragglers of earlier waves join this one (they count toward it), and the dead it may raise are bounded
  for (const u of h.live.values()) if (!isNest(u.type) && u.hp > 0) u.wave = h.wave;
  // the dead a wave may raise: 30 % of its size (was 40 %: sims 2026-12-12 saw 63 husks from 140 losses by wave 6)
  // 2026-12-14: bodies now; husks are 1 point like a crawler, so the share of the wave they may add stays about the same
  h.riseBudget = Math.max(6, Math.ceil(Math.min(400, h.waveTotal * .08) * diff.rise));
  const where = h.lanes.length ? laneNames(h, h.cur) : direction(game, sources);
  const bosses = groups.filter((g) => g.boss).length;
  const head = tide ? 'The Tide' : h.final ? `Wave ${h.wave} of ${h.final}` : `Wave ${h.wave}`;
  const boss = mire ? (bosses === 1 ? 'The Worm' : `${bosses} Worms`) : bosses === 1 ? 'a Colossus' : `${bosses} Colossi`;
  const text = `${head}: ${h.waveTotal.toLocaleString('en-US')} creatures${bosses ? `, ${boss}` : ''}${where ? h.lanes.length ? ` through ${where}` : ` from the ${where}` : ''}.`;
  if (h.mode === 'outbreak') {
    for (const c of live) game.notify(c.id, `The Blight is on the move${where ? ` from the ${where}` : ''}.`, { kind: 'warning', level: 'major', title: 'Blight outbreak' });
  } else {
    const gate = h.lanes.length && h.cur.length ? h.lanes[h.cur[0]] : null, tile = gate ? tileAt(gate.gx, gate.gz) : -1;
    for (const c of live) game.notify(c.id, text, { kind: 'war', level: 'critical', title: head, ...(tile >= 0 && { tile }) });
  }
  if (h.final && !tide && h.final - h.wave <= 3) for (const c of live) game.notify(c.id, `${h.final - h.wave} wave${h.final - h.wave === 1 ? '' : 's'} until The Tide.`, { kind: 'info', level: 'minor' });
}

/** Versus: one front per team, its sources the ones nearest the team's bases and its budget grown by the rivals' spite. */
function versusFronts(game, h, sources) {
  const V = BLIGHT_MODES.versus, out = [];
  const alive = h.teams.filter((t) => livePlayers(game).some((c) => c.team === t));
  // spite earned since the last wave: each team's kills since then (creatures and rivals alike)
  const earned = {};
  for (const c of players(game)) {
    const k = (c.kills || 0) - (h.killsAt[c.id] ?? 0);
    h.killsAt[c.id] = c.kills || 0;
    earned[c.team] = (earned[c.team] || 0) + Math.max(0, k);
  }
  for (const t of alive) {
    let spite = 0;
    for (const r of alive) if (r !== t) spite += (earned[r] || 0) * V.spitePerScore;
    spite = Math.min(V.spiteMax, spite);
    h.spite[t] = r2(spite);
    const anchor = teamAnchor(game, t);
    const near = anchor ? [...sources].sort((a, b) => distance(a, anchor) - distance(b, anchor) || a.x - b.x) : sources;
    const members = livePlayers(game).filter((c) => c.team === t).length;
    out.push({ team: t, share: 1 / alive.length, players: Math.max(1, members), spite: 1 + spite, sources: near.slice(0, Math.max(1, Math.ceil(near.length / alive.length))) });
  }
  return out.length ? out : [{ team: -1, share: 1, sources }];
}

function teamAnchor(game, team) {
  let x = 0, z = 0, n = 0;
  for (const b of game.buildings.values()) {
    const c = game.civs[b.owner];
    if (b.type !== 'town' || !c || c.horde || !c.alive || c.team !== team) continue;
    x += b.x; z += b.z; n++;
  }
  return n ? { x: x / n, z: z / n } : null;
}

function endWave(game, h, time, cleared) {
  const diff = difficultyOf(h.diff), live = livePlayers(game);
  const lost = h.stats.lost - h.lostAt;
  if (cleared) { h.stats.cleared++; h.stats.score += Math.round(100 * h.wave * scoreMultiplier(h.diff)); }
  // Holdout: clearing The Tide wins
  if (h.final && h.wave >= h.final && cleared) { finish(game, h, true, `Held the line through The Tide (${h.final} waves)`); return; }
  h.phase = 'breather';
  // comeback: a squad that bled last wave gets a longer breather and a bigger drop
  const regroup = h.mode !== 'outbreak' && lost >= REGROUP_LOSSES * Math.max(1, live.length * .75);
  const breather = h.mode === 'outbreak' ? BLIGHT_MODES.outbreak[h.outbreak].cycle * .2 : breatherSeconds(h.wave) * diff.breather + (regroup ? 15 : 0);
  h.phaseEnd = r2(time + breather);
  if (h.mode !== 'outbreak' && live.length) {
    const s = HORDE.supply, share = (cleared ? 1 : .5) * diff.supply * (regroup ? 1.3 : 1) * Math.sqrt(Math.max(1, h.squad) / live.length);
    const mats = Math.round((s.materials + s.perWaveMaterials * h.wave) * share), energy = Math.round((s.energy + s.perWaveEnergy * h.wave) * share);
    h.stats.supplies += (mats + energy) * live.length;
    // lane maps: the next wave's lanes are chosen now, so the squad has the whole breather to shift its guns
    if (h.lanes.length) h.next = pickLanes(game, h, h.wave + 1);
    const via = h.next.length ? ` It will come through ${laneNames(h, h.next)}.` : '';
    for (const c of live) {
      c.res.materials += mats; c.res.energy += energy;
      game.notify(c.id, `${cleared ? `Wave ${h.wave} cleared.` : `Wave ${h.wave} is thinning out.`}${regroup ? ' Regroup: a heavier drop and more time.' : ''} Supply drop: +${mats} materials, +${energy} energy. Next wave in ${Math.round(breather)} s.${via}`,
        { kind: 'info', level: 'major', title: cleared ? 'Wave cleared' : 'Breather' });
    }
    // a lane the Blight uses for the first time: a separate, located warning
    for (const i of h.next) {
      const L = h.lanes[i];
      if (L.opens !== h.wave + 1 || h.wave + 1 <= 1) continue;
      const tile = tileAt(L.gx, L.gz);
      for (const c of live) game.notify(c.id, `The Blight has found ${L.name}. Fortify it: the next wave comes through it.`, { kind: 'warning', level: 'critical', title: 'A new way in', ...(tile >= 0 && { tile }) });
    }
  } else if (h.lanes.length) h.next = pickLanes(game, h, h.wave + 1);
  // the Blight grows back
  if (h.mode === 'purge') {
    h.regrow++;
    if (h.hives.length && h.regrow % BLIGHT_MODES.purge.regrowEvery === 0 && time - h.hiveLostAt > 45) growHive(game, h, false);
    return;
  }
  const extra = Math.max(0, live.length - 1);
  const target = h.mode === 'outbreak' ? Math.min(BLIGHT_MODES.outbreak[h.outbreak].hivesMax, BLIGHT_MODES.outbreak[h.outbreak].hives + Math.floor(h.wave / HORDE.hiveEvery))
    : Math.min(HORDE.hiveMax, HORDE.hiveFirst + extra + Math.floor(h.wave / HORDE.hiveEvery));
  if (h.hives.length < target && time - h.hiveLostAt > 45) growHive(game, h, false);
}

/** Where a wave comes from: the hives, or (with every hive burned) the far ground they would grow on. */
function spawnSources(game, h) {
  const out = [];
  if (h.lanes.length) {
    // lane maps: one source per lane in use (the lane's hive while it lives, else its spawn point), never anywhere else
    for (const i of h.cur.length ? h.cur : h.next.length ? h.next : [0]) {
      const L = h.lanes[i];
      let src = null;
      for (const v of h.hives) {
        if (v.lane !== i) continue;
        const u = game.units.get(v.id);
        if (u && u.hp > 0) { src = { hive: v.id, x: v.x, z: v.z, ln: i }; break; }
      }
      out.push(src || { hive: 0, x: L.x, z: L.z, ln: i });
    }
    return out;
  }
  for (const v of h.hives) { const u = game.units.get(v.id); if (u && u.hp > 0) out.push({ hive: v.id, x: v.x, z: v.z }); }
  if (out.length) return out;
  if (h.heart) { const u = game.units.get(h.heart); if (u && u.hp > 0) return [{ hive: u.id, x: u.x, z: u.z }]; }
  const spots = hiveSpots(game, h, 2);
  if (spots.length) return spots.slice(0, 3).map((t) => ({ hive: 0, ...centerOf(t) }));
  let any = null;
  for (const b of game.buildings.values()) if (!game.civs[b.owner]?.horde) { any = b; break; }
  any ||= game.sites[0];
  return [{ hive: 0, x: any.x, z: any.z + 8 }];
}

function direction(game, sources) {
  let bx = 0, bz = 0, n = 0;
  for (const b of game.buildings.values()) if (b.type === 'town' && !game.civs[b.owner]?.horde) { bx += b.x; bz += b.z; n++; }
  if (!n || !sources.length) return '';
  bx /= n; bz /= n;
  let sx = 0, sz = 0;
  for (const s of sources) { sx += dxBetween(bx, s.x); sz += s.z - bz; }
  // world +z is south on the map (rows grow downward); the compass reads it as the client draws it
  const a = Math.atan2(sx, -sz), names = ['north', 'north-east', 'east', 'south-east', 'south', 'south-west', 'west', 'north-west'];
  return names[((Math.round(a / (Math.PI / 4)) % 8) + 8) % 8];
}

function spawnGroups(game, h, time) {
  if (!h.groups.length) return;
  const L = level(game, h);
  for (let i = 0; i < h.groups.length; i++) {
    const g = h.groups[i];
    if (g.kind === 'burrow' && g.warn != null && time >= g.warn && !g.warned) {
      g.warned = 1;
      const tile = tileAt(g.x, g.z);
      emit(game, { k: 'horde', o: 'tremor', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: g.units.length });
      for (const c of livePlayers(game)) if (g.team < 0 || c.team === g.team)
        game.notify(c.id, 'The ground is moving near your lines. Something is tunnelling up.', { kind: 'warning', level: 'major', tile, title: 'Tremors' });
    }
    if (time < g.at) continue;
    // never on top of the players: a group whose point is held moves to a clear one (lane maps: further out in its
    // lane, or another lane of this wave) or waits
    if (g.kind !== 'burrow' || h.lanes.length) {
      const p = safeSpot(game, h, g);
      if (!p) { g.at = r2(time + 2); continue; }
      if (p !== g) { g.x = p.x; g.z = p.z; if (p.ln != null) g.ln = p.ln; g.hive = p.hive || 0; g.kind = g.hive ? 'hive' : 'edge'; }
    }
    let spawned = 0;
    if (isMire(h)) {
      spawned = pourGroup(game, h, g);
      if (g.worm && spawned) wormAt(h, g.worm, g.x, g.z);   // the Worm gathers where its mass rose
      if (spawned && !g.poured) { g.poured = 1; const tile = tileAt(g.x, g.z); emit(game, { k: 'horde', o: g.kind === 'burrow' ? 'burrow' : 'spawn', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: rosterBodies(g.units) + spawned }); }
      if (!g.units.length) { h.groups.splice(i, 1); i--; }
      continue;
    }
    const lane = g.ln >= 0 ? h.lanes[g.ln] : null;
    // a surge gathers at a rally point a little toward the players, then moves as one body
    const rally = g.kind !== 'burrow' && !g.boss ? (lane ? laneRally(game, lane, g) : rallyPoint(game, h, g)) : null;
    const hold = rally ? r2(time + Math.min(8, 3 + g.units.length * .12)) : 0;
    // the live body budget and the pack budget bound what comes up; the rest waits at the spawn (the reserve)
    const scale = packScale(h);
    while (g.units.length && h.count < h.cap && h.packs < HORDE.packCap) {
      const e = g.units[0], type = e[0], c = CREATURES[type];
      let n = e[1];
      if (c.pack) {
        // a huge horde (packScale): consecutive packs of a kind come up as one bigger pack
        while (scale > 1 && g.units.length > 1 && g.units[1][0] === type && n + g.units[1][1] <= c.pack.max * scale) { n += g.units[1][1]; g.units.splice(1, 1); }
        const room = h.cap - h.count;
        if (n > room) { e[1] = n - room; n = room; } else g.units.shift();
      } else g.units.shift();
      const a = (g.units.length * 2.39996 + h.wave * 1.3) % (Math.PI * 2), rr = .6 + (g.units.length % 4) * .32;
      const p = standNear(game, { x: g.x + Math.sin(a) * rr, z: g.z + Math.cos(a) * rr }, c.radius, 1.6);
      if (!p) continue;
      const u = spawnCreature(game, h, type, n, p.x, p.z, h.wave, L);
      u.lane = lane ? g.ln : g.lane || 0;
      if (lane) { u.lw = laneStart(lane, p.x, p.z); u.lwAt = time; }   // follow the lane's waypoints to its gate, then hunt
      if (g.kind === 'burrow') u.readyAt = time + 1.2;   // a moment to claw out of the ground
      if (rally) { u.holdUntil = hold; u.rallyX = rally.x; u.rallyZ = rally.z; }
      spawned += u.n;
    }
    if (spawned) {
      const tile = tileAt(g.x, g.z);
      emit(game, { k: 'horde', o: g.kind === 'burrow' ? 'burrow' : g.boss ? 'roar' : 'spawn', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: spawned });
      if (rally) {
        const rt = tileAt(rally.x, rally.z);
        emit(game, { k: 'horde', o: 'surge', a: rt, b: rt, bx: r3(rally.x), bz: r3(rally.z), d: spawned, f: r2(hold - time) });
      }
    }
    if (!g.units.length) { h.groups.splice(i, 1); i--; }
    else g.at = r2(time + 1);   // the live budget is full: the rest wait their turn (the reserve)
  }
}

/**
 * A Mire wave (R7): the swarm budget (hordeDefs.wavePoints x the multipliers) in creatures, MIRE.perPoint a point (the
 * boss waves bring worms on top: startWave, mireWorm.js); split into entries of MIRE_CHUNK so the groups, the lanes and
 * the burrowing share divide it as they divided packs.
 */
function mireRoster(h, players, budgetMul) {
  const n = Math.max(20, Math.round(wavePoints(h.wave, players) * budgetMul * MIRE.perPoint));
  const out = [];
  for (let left = n; left > 0; left -= MIRE_CHUNK) out.push([MIRE_TYPE, Math.min(MIRE_CHUNK, left)]);
  return out;
}

/** A Mire group rises out of the ground at its point over about 2.5 s (within the live budget). Returns creatures placed. */
function pourGroup(game, h, g) {
  let want = Math.min(Math.max(60, Math.ceil(rosterBodies(g.units) / 25)), h.cap - h.count), placed = 0;
  while (want > 0 && g.units.length) {
    const e = g.units[0], k = Math.min(e[1], want);
    const got = mirePour(game, h, g.x, g.z, k, 1.6);
    if (got <= 0) break;
    placed += got; want -= k;
    if (k >= e[1]) g.units.shift(); else e[1] -= k;
  }
  h.count += Math.round(placed);
  return Math.round(placed);
}

/** Lane maps: the gathering point 3.5 units from the group's source toward the lane's first waypoint. */
function laneRally(game, L, g) {
  const w = L.path[laneStart(L, g.x, g.z) - 1], dx = dxBetween(g.x, w[0]), dz = w[1] - g.z, len = Math.hypot(dx, dz) || 1, k = Math.min(len, 3.5) / len;
  const p = standNear(game, { x: g.x + dx * k, z: g.z + dz * k }, .2, 1.2);
  return p ? { x: r3(p.x), z: r3(p.z) } : null;
}

/** The first waypoint (1-based) a creature at (x, z) in lane L heads for: the nearest one not behind it. */
function laneStart(L, x, z) {
  let best = 1, bd = Infinity;
  for (let i = 0; i < L.path.length; i++) {
    const w = L.path[i], d = Math.hypot(dxBetween(x, w[0]), w[1] - z);
    if (d < bd) { bd = d; best = i + 1; }
  }
  // past the nearest one already (it lies behind, toward the spawn): head for the one after it
  const w = L.path[best - 1], along = dxBetween(w[0], x) * w[3] - (z - w[1]) * w[2];
  return along > -1 && best < L.path.length ? best + 1 : best;
}

/** A gathering point 2-3 hexes from a group's source, along the soft flow field toward the players. */
function rallyPoint(game, h, g) {
  const f = h.fields.soft;
  let t = tileAt(g.x, g.z);
  if (!f || t < 0) return null;
  for (let k = 0; k < 3; k++) {
    const d = f[t];
    if (d >= 6) break;
    const m = NB[t * 6 + d];
    if (m < 0) break;
    t = m;
  }
  const p = standNear(game, { x: TILE_X[t], z: TILE_Z[t] }, .2, 1.2);
  return p ? { x: r3(p.x), z: r3(p.z) } : null;
}

/**
 * A new Blight unit: a pack of `n` bodies (a swarm kind: hordePacks), a single creature or a nest. Every creature has the
 * same fields in the same order (one hidden class): n bodies (1 for a single creature, 0 for a nest), bh body health,
 * the wall pile (pile, pileWall, pileSent, climbCarry, climbTo) and burst (left play without a kill). `bh`: a split or
 * climbed pack keeps its parent's body health (packs only merge with equal body health).
 */
let CREATURE_EXTRA = null;
function spawnCreature(game, h, type, n, x, z, wave, L = level(game, h), bh = 0, knot = false) {
  if (L == null) L = level(game, h);
  const c = CREATURES[type], sc = hordeScale(L), nest = isNest(type), diff = difficultyOf(h.diff);
  const body = bh || r2(c.hp * (nest ? 1 + .15 * L : sc.hp * diff.hp));
  const bodies = nest ? 0 : c.pack ? Math.max(1, n) : 1;
  const hp = nest ? Math.round(body) : r2(body * bodies);
  const tile = tileAt(x, z);
  const f = { id: game.id_(), owner: h.civ, type, isUnit: true, x, z, tile, yaw: r3((x * 7.31 + z * 3.17) % (Math.PI * 2)), vx: 0, vz: 0, speed: 0,
    hp, maxHp: hp, radius: c.radius, mode: 'assault', goal: null, path: [], orders: [], lastCombat: -999,
    readyAt: game.time + .5, abilityReady: 0, abilityUntil: 0, blocked: 0, target: 0, kills: 0, altitude: 0, airBase: 0, grounded: false, formation: 0,
    stance: 'aggressive', elite: 0, wave, dmg: r2(c.dmg * sc.dmg * diff.dmg), spd: r3(c.speed * (nest ? 0 : sc.speed)), hNext: 0, hTarget: 0,
    lane: 0, holdUntil: 0, rallyX: 0, rallyZ: 0, abKind: 0, abReady: 0, abUntil: 0, abX: 0, abZ: 0, frenzyUntil: 0, lw: 0, lwAt: 0,
    n: bodies, bh: nest ? 0 : body, pile: 0, pileWall: 0, pileSent: 0, climbCarry: 0, climbTo: 0, burst: 0,
    sync: 0, thick: 0 };   // a Mire knot (mire.js): bodies at the last sync, thickness (kill-cap multiplier: hordePacks.packKillCap)
  // blight round 2 (2026-12-14): every UNIT_KEYS field in order (makeUnit), then the Blight's own fields in a fixed order.
  // A creature built as a bare literal gained engine fields (waitingCrossing) at its end while a restored one had them in
  // place (restoreUnit reshapes it), so a restored match's state hash drifted (test: horde-packs, background fields).
  const u = makeUnit(f);
  for (const k of CREATURE_EXTRA ??= Object.keys(f).filter((k) => !UNIT_KEYS.includes(k))) u[k] = f[k];
  if (c.pack) formPack(u, bodies, body);
  game.units.set(u.id, u);
  if (knot) return u;   // a Mire knot is a target for combat only: not a mover, not one of h.live (mire.js keeps it)
  game.movers.add(u);
  h.live.set(u.id, u);
  h.count += bodies;
  if (c.pack) h.packs++;
  return u;
}

/**
 * A Blight unit for tests and tools: a pack of n bodies of a swarm kind (n ignored for a single creature) at the
 * nearest standing spot to (x, z), of the current wave. Returns the unit (or null when nothing stands near).
 */
export function spawnBlight(game, type, n, x, z, wave = game.horde.wave) {
  const p = standNear(game, { x, z }, CREATURES[type].radius, 1.5);
  return p ? spawnCreature(game, game.horde, type, n, p.x, p.z, wave) : null;
}

function standNear(game, p, radius, max) {
  const q = game.nav.nearest({ x: wrapX(p.x), z: p.z }, defOf(radius), max);
  return q && tileAt(q.x, q.z) >= 0 ? q : null;
}

// ------------------------------------------------------------------ infection

function risingStep(game, h, time) {
  if (!h.risings.length) return;
  for (let i = 0; i < h.risings.length; i++) {
    const r = h.risings[i];
    if (time < r.at) continue;
    h.risings.splice(i, 1); i--;
    if (isMire(h)) {
      // the Mire: the fallen sink into the slick and come back as part of it
      const n = mirePour(game, h, r.x, r.z, Math.min(h.cap - h.count, r.n * MIRE.perPoint), 1);
      if (n > 0) { const tile = tileAt(r.x, r.z); emit(game, { k: 'horde', o: 'rise', a: tile, b: tile, s: 0, bx: r3(r.x), bz: r3(r.z), d: Math.round(n), ty: r.from }); h.stats.risen += r.n; h.count += Math.round(n); }
      continue;
    }
    // the fallen rise as one husk pack where they fell (it merges with other husk packs nearby)
    const p = h.count < h.cap ? standNear(game, { x: r.x, z: r.z }, CREATURES.blight_husk.radius, .8) : null;
    if (!p) continue;
    const u = spawnCreature(game, h, 'blight_husk', r.n, p.x, p.z, h.phase === 'wave' ? h.wave : 0);
    u.readyAt = time + 1;
    const tile = tileAt(p.x, p.z);
    emit(game, { k: 'horde', o: 'rise', a: tile, b: tile, s: u.id, bx: r3(p.x), bz: r3(p.z), d: r.n, ty: r.from });
    h.stats.risen += r.n;
  }
}

// ------------------------------------------------------------------ hives, the Heart and corrupted ground

/** Candidate nest tiles: passable ground far from every player base, joined to them by land. */
function hiveSpots(game, h, want, minNear = 17, area = null) {
  const anchors = [];
  for (const s of game.sites) if (s.owner >= 0 && !game.civs[s.owner]?.horde) anchors.push(s);
  for (const b of game.buildings.values()) if (b.type === 'town' && !game.civs[b.owner]?.horde) anchors.push(b);
  if (!anchors.length) for (const c of players(game)) { const s = game.sites[c.id]; if (s) anchors.push(s); }
  const nav = game.nav, comp = typeof nav.componentOf === 'function' && anchors.length ? nav.componentOf(tileAt(anchors[0].x, anchors[0].z), MOVE) : null;
  const others = h.hives.map((v) => ({ x: v.x, z: v.z }));
  if (h.heart) { const u = game.units.get(h.heart); if (u) others.push({ x: u.x, z: u.z }); }
  const scored = [];
  const stride = N > 20000 ? 3 : 2;
  for (let t = (game.tickN + h.wave) % stride; t < N; t += stride) {
    const w = game.world.terr[t];
    if (w === T.DEEP || w === T.SHALLOW || w === T.MOUNTAIN || w === T.PEAK || w === T.LAVA) continue;
    if (game.world.river?.[t] || game.world.lake?.[t]) continue;
    const p = centerOf(t);
    let near = Infinity;
    for (const a of anchors) { const d = distance(p, a); if (d < near) near = d; }
    if (near < minNear) continue;
    // lane maps: only round the lane's spawn (beyond its gate), packed a little closer
    if (area && distance(p, area) > LANE_HIVE_R) continue;
    let crowd = Infinity;
    for (const o of others) { const d = distance(p, o); if (d < crowd) crowd = d; }
    if (crowd < (area ? 6 : 11)) continue;
    if (game.buildingAtTile(t) || game.sites.some((s) => s.tile === t)) continue;
    scored.push([t, near]);
  }
  scored.sort((a, b) => b[1] - a[1] || a[0] - b[0]);
  const out = [];
  for (const [t] of scored) {
    if (out.length >= Math.max(want, 1) * 6) break;
    if (comp != null && nav.componentOf(t, MOVE) !== comp) continue;
    if (!nav.canStand(TILE_X[t], TILE_Z[t], defOf(CREATURES.blight_hive.radius))) continue;
    out.push(t);
  }
  // small maps with many players: accept nearer ground before giving up
  if (!out.length && minNear > 10) return hiveSpots(game, h, want, minNear - 4, area);
  if (area) out.sort((a, b) => distance(centerOf(a), area) - distance(centerOf(b), area) || a - b);   // nearest the spawn first
  return out;
}

/** Lane maps: the lane a new nest grows on: one open or opening within two waves (any in Purge) with the fewest nests. */
function nestLane(game, h) {
  const wave = Math.max(1, h.wave + 1);
  let best = -1, bn = Infinity;
  for (let i = 0; i < h.lanes.length; i++) {
    if (h.mode !== 'purge' && h.lanes[i].opens > wave + 2) continue;   // also lanes about to open: their hives foreshadow them
    let n = 0;
    for (const v of h.hives) if (v.lane === i) n++;
    if (n < bn) { bn = n; best = i; }
  }
  return best;
}

function growHive(game, h, initial) {
  const ln = h.lanes.length ? nestLane(game, h) : -1;
  const spots = hiveSpots(game, h, 1, 17, ln >= 0 ? { x: h.lanes[ln].x, z: h.lanes[ln].z } : null);
  if (!spots.length) return null;
  // the far half of the candidates, picked with game.rng (lane maps: the nearest few to the spawn)
  const t = spots[Math.floor(game.rng() * Math.min(spots.length, ln >= 0 ? 3 : 6))];
  const p = centerOf(t);
  const u = spawnCreature(game, h, 'blight_hive', 0, p.x, p.z, 0);
  h.hives.push({ id: u.id, x: r3(p.x), z: r3(p.z), tile: t, r: HORDE.blightRadius.start, born: r2(game.time), lane: ln });
  emit(game, { k: 'horde', o: 'hive', a: t, b: t, s: u.id, bx: r3(p.x), bz: r3(p.z) });
  if (!initial) for (const c of livePlayers(game)) game.notify(c.id, 'A new Blight hive has erupted. Burn it before the rot spreads.', { kind: 'warning', level: 'major', tile: t, title: 'New hive' });
  refreshBlight(game, h);
  return u;
}

/** Purge: the Heart of the Blight, on the farthest good ground. */
function growHeart(game, h) {
  // lane maps: at the far end of the last lane to open
  const ln = h.lanes.length ? h.lanes.length - 1 : -1;
  const spots = hiveSpots(game, h, 1, 17, ln >= 0 ? { x: h.lanes[ln].x, z: h.lanes[ln].z } : null);
  if (!spots.length) return;
  const t = spots[0], p = centerOf(t);
  const u = spawnCreature(game, h, 'blight_heart', 0, p.x, p.z, 0);
  h.heart = u.id; h.heartPrev = u.hp; h.heartStage = 0;
  h.hives.push({ id: u.id, x: r3(p.x), z: r3(p.z), tile: t, r: HORDE.blightRadius.start + 1, born: r2(game.time), heart: 1, lane: ln });
  emit(game, { k: 'horde', o: 'hive', a: t, b: t, s: u.id, bx: r3(p.x), bz: r3(p.z), ty: 'blight_heart' });
}

/** Outbreak: the first hives erupt in neutral land. */
function eruptOutbreak(game, h) {
  const n = BLIGHT_MODES.outbreak[h.outbreak].hives;
  for (let i = 0; i < n; i++) growHive(game, h, true);
  for (const c of livePlayers(game)) game.notify(c.id, 'The Blight has broken out of the ground. Its hives will send creatures at whoever is nearest. Burn them for a payout.',
    { kind: 'warning', level: 'critical', title: 'Blight outbreak' });
}

/** Live hives (the Heart is not one). */
const hiveCount = (h) => h.hives.reduce((n, v) => n + (v.heart ? 0 : 1), 0);

function removeNest(game, h, u, time) {
  const i = h.hives.findIndex((v) => v.id === u.id);
  if (i < 0) return null;
  const v = h.hives[i];
  h.hives.splice(i, 1);
  h.hiveLostAt = r2(time);
  // the rot dries up over RECEDE_SECONDS instead of vanishing
  h.receding.push({ tile: v.tile, r: v.r, until: r2(time + Math.min(RECEDE_SECONDS, v.r + 1)), born: v.born });
  emit(game, { k: 'horde', o: 'recede', a: v.tile, b: v.tile, bx: r3(v.x), bz: r3(v.z), r: v.r });
  refreshBlight(game, h);
  return v;
}

function hiveBurned(game, h, u, time) {
  const v = removeNest(game, h, u, time);
  if (!v) return;
  h.stats.hivesBurned++;
  const diff = difficultyOf(h.diff);
  const R = HORDE.hiveReward, scale = (1 + .08 * h.wave) * diff.hiveReward;
  const mats = Math.round(R.materials * scale), energy = Math.round(R.energy * scale);
  h.stats.score += Math.round(R.score * scale * scoreMultiplier(h.diff));
  emit(game, { k: 'horde', o: 'burn', a: v.tile, b: v.tile, bx: r3(u.x), bz: r3(u.z), amount: mats });
  if (h.mode === 'outbreak') {
    // the burner takes the payout: the civ with the most troops around the hive
    const civ = burner(game, h, u);
    if (civ) {
      civ.res.materials += mats; civ.res.energy += energy;
      h.stats.supplies += mats + energy;
      game.notify(civ.id, `Hive burned! +${mats} materials, +${energy} energy.`, { kind: 'result', level: 'major', tile: v.tile, title: 'Hive destroyed' });
    }
    return;
  }
  const live = livePlayers(game);
  for (const c of live) {
    c.res.materials += mats; c.res.energy += energy;
    h.stats.supplies += mats + energy;
    game.notify(c.id, `Hive burned! The rot recedes. +${mats} materials, +${energy} energy.`, { kind: 'result', level: 'major', tile: v.tile, title: 'Hive destroyed' });
  }
  if (h.mode === 'purge') {
    const left = hiveCount(h);
    if (left) retaliate(game, h, time);
    else if (h.heart) for (const c of live) game.notify(c.id, 'The last hive is ash. The Heart of the Blight lies open: burn it.', { kind: 'war', level: 'critical', title: 'The Heart is exposed' });
  }
}

/** Purge: a burned hive makes the others lash out at once (a retaliation surge on top of the wave cycle). */
function retaliate(game, h, time) {
  const budget = BLIGHT_MODES.purge.retaliation;
  const roster = planRoster(Math.max(1, h.wave), planPlayers(game, h), difficultyOf(h.diff).budget * budget, 1, false);
  const src = spawnSources(game, h);
  const size = 4;
  for (let g = 0; g * size < roster.length; g++) {
    const s = src[g % src.length];
    h.groups.push({ at: r2(time + 2 + g * 1.5), kind: 'hive', hive: s.hive || 0, x: s.x, z: s.z, lane: g % 3, ln: s.ln ?? -1, team: -1, units: roster.slice(g * size, (g + 1) * size) });
  }
  for (const c of livePlayers(game)) game.notify(c.id, 'The other hives shriek. Retaliation is coming.', { kind: 'warning', level: 'major', title: 'Retaliation' });
}

function burner(game, h, u) {
  const counts = new Map();
  for (const v of game.units.values()) {
    if (v.owner === h.civ || v.hp <= 0 || v.inside) continue;
    if (distance(v, u) > 4.5) continue;
    counts.set(v.owner, (counts.get(v.owner) || 0) + 1);
  }
  let best = null, n = 0;
  for (const [id, k] of counts) if (k > n || k === n && best && id < best.id) { n = k; best = game.civs[id]; }
  return best && !best.horde && best.alive ? best : null;
}

function heartBurned(game, h, u, time) {
  removeNest(game, h, u, time);
  h.heart = 0;
  h.stats.score += Math.round(5000 * scoreMultiplier(h.diff));
  emit(game, { k: 'horde', o: 'burn', a: tileAt(u.x, u.z), b: tileAt(u.x, u.z), bx: r3(u.x), bz: r3(u.z), ty: 'blight_heart' });
}

/** Purge: the Heart's shield (it takes only `shield` of the damage while any hive lives) and its last defenders. */
function heartStep(game, h) {
  if (!h.heart) return;
  const u = game.units.get(h.heart);
  if (!u || u.hp <= 0) return;
  if (u.hp < h.heartPrev && hiveCount(h) > 0) u.hp = r2(h.heartPrev - (h.heartPrev - u.hp) * (CREATURES.blight_heart.shield ?? BLIGHT_MODES.purge.heartShield));
  h.heartPrev = u.hp;
  // at half and a quarter health the Heart births a Colossus
  const stage = u.hp < u.maxHp * .25 ? 2 : u.hp < u.maxHp * .5 ? 1 : 0;
  if (stage > h.heartStage) {
    h.heartStage = stage;
    const ln = h.hives.find((v) => v.id === u.id)?.lane ?? -1;
    const at = r2(game.time + 1), n0 = isMire(h) ? h.worms.length : 0;
    if (isMire(h)) wormPlan(game, h, [{ x: u.x, z: u.z, team: -1 }], at);
    if (!isMire(h) || h.worms.length > n0) h.groups.push({ at, kind: 'hive', hive: u.id, x: u.x, z: u.z, boss: 1, lane: 0, ln, team: -1,
      units: isMire(h) ? [[MIRE_TYPE, wormMass()]] : [['blight_colossus', 1]], ...(isMire(h) && { worm: h.worms[n0].id }) });
    for (const c of livePlayers(game)) game.notify(c.id, isMire(h) ? 'The Heart convulses and spews out a worm of tar.' : 'The Heart convulses and tears a Colossus out of itself.', { kind: 'war', level: 'critical', title: 'The Heart bleeds' });
  }
}

function hiveStep(game, h, time) {
  if (game.tickN % 10 !== 6) return;   // once a second
  const maxR = Math.min(10, HORDE.blightRadius.max + Math.floor(h.wave / 6));
  let changed = false;
  for (const v of h.hives) {
    const u = game.units.get(v.id);
    if (!u) continue;
    if (u.hp < u.maxHp && time - u.lastCombat > 4) { u.hp = Math.min(u.maxHp, u.hp + u.maxHp * .01); if (v.heart) h.heartPrev = u.hp; }
    const r = Math.min(maxR + (v.heart ? 2 : 0), HORDE.blightRadius.start + (v.heart ? 1 : 0) + Math.floor((time - v.born) / HORDE.blightRadius.grow));
    if (r !== v.r) { v.r = r; changed = true; }
  }
  // burned nests: the rot shrinks a hex a second until it is gone
  for (let i = 0; i < h.receding.length; i++) {
    const g = h.receding[i];
    const r = Math.max(-1, g.r - 1);
    if (r < 0 || time >= g.until) { h.receding.splice(i, 1); i--; changed = true; continue; }
    g.r = r; changed = true;
  }
  if (changed) refreshBlight(game, h);
  // corrupted ground: creatures on it regenerate (2 % a second)
  // (a pack heals its wounded body only, never a dead one back: at most n whole bodies)
  for (const u of h.live.values()) if (u.hp > 0 && u.hp < u.maxHp && !isNest(u.type) && h.blight[u.tile])
    u.hp = CREATURES[u.type].pack ? Math.min(u.n * u.bh, r3(u.hp + u.bh * u.n * .02)) : Math.min(u.maxHp, r2(u.hp + u.maxHp * .02));
}

/** ±1 hex of deterministic jitter per tile (the same rule on the client: docs/blight/DESIGN.md §5). */
export const rotJitter = (t) => ((Math.imul(t, 0x9E3779B1) >>> 0) / 4294967296) * 2 - 1;

function paint(h, tile, r) {
  if (r < 0) return;
  for (const t of disk(tile, r + 1)) if (dist(t, tile) <= r + rotJitter(t)) h.blight[t] = 1;
}

function refreshBlight(game, h) {
  if (!h.blight) return;
  let key = '';
  for (const v of h.hives) key += `${v.tile}:${v.r},`;
  for (const g of h.receding) key += `~${g.tile}:${g.r},`;
  if (key === h.blightKey) return;
  h.blightKey = key;
  h.blight.fill(0);
  for (const v of h.hives) paint(h, v.tile, v.r);
  for (const g of h.receding) paint(h, g.tile, g.r);
}

/** Whether a tile is corrupted ground (blight). */
export function blighted(game, tile) { return !!game.horde?.blight?.[tile]; }

function burrowPoint(game, h, team = -1) {
  if (h.lanes.length) {
    // lane maps: tunnellers surface in a lane of this wave, outside its gate and clear of the players (never in a base)
    const list = h.cur.length ? h.cur : [0];
    const i = list[Math.floor(game.rng() * list.length)], L = h.lanes[i];
    const gateOut = Math.hypot(dxBetween(h.cx, L.gx), L.gz - h.cz) + 4;
    for (let k = L.path.length - 2; k >= 0; k--) {
      const w = L.path[k];
      if (Math.hypot(dxBetween(h.cx, w[0]), w[1] - h.cz) < gateOut || !clearOfPlayers(game, h, w[0], w[1])) continue;
      const p = standNear(game, { x: w[0], z: w[1] }, .2, 1.2);
      if (p) return { x: r3(p.x), z: r3(p.z), ln: i };
    }
    return null;
  }
  const targets = [];
  for (const b of game.buildings.values()) {
    const c = game.civs[b.owner];
    if (!c || c.horde || !c.alive || (team >= 0 && c.team !== team)) continue;
    targets.push(b);
  }
  if (!targets.length) return null;
  const b = targets[Math.floor(game.rng() * targets.length)];
  for (let k = 0; k < 6; k++) {
    const a = game.rng() * Math.PI * 2, r = 3.6 + game.rng() * 2.6;
    const p = standNear(game, { x: b.x + Math.sin(a) * r, z: b.z + Math.cos(a) * r }, .2, 1.2);
    if (p) return { x: r3(p.x), z: r3(p.z) };
  }
  return null;
}

// ------------------------------------------------------------------ outcome

/** Ends a Blight match: the players' side won (Holdout, Purge) or every one of them has fallen. */
function finish(game, h, won, how, winnerCiv = null) {
  h.phase = 'over';
  h.stats.endedAt = r2(game.time);
  h.outcome = { won, how };
  if (won) {
    const civ = winnerCiv || livePlayers(game)[0] || players(game)[0];
    game.endGame(civ, how);
  } else game.endGame(game.civs[h.civ], how);
  if (game.winner) game.winner.horde = summary(game);
}

/**
 * Called from ActionGame.checkVictory whenever The Blight is in the match. Returns true when the Blight mode decides
 * the outcome (every 'horde' objective match), false for an Outbreak (the normal rules then run without The Blight).
 */
export function hordeOutcome(game) {
  const h = game.horde;
  if (!h) return false;
  if (game.scenario !== HORDE_OBJECTIVE) return false;
  if (game.over) return true;
  const live = livePlayers(game);
  if (h.mode === 'versus' && h.teams.length > 1) {
    const teams = [...new Set(live.map((c) => c.team))];
    if (teams.length === 1) { finish(game, h, true, `Last team standing on wave ${h.wave}`, live[0]); return true; }
    if (!teams.length) { finish(game, h, false, `Every team overrun on wave ${h.wave}`); return true; }
    return true;
  }
  if (!live.length) { finish(game, h, false, `Overrun on wave ${h.wave}${h.final ? ` of ${h.final}` : ''}`); return true; }
  if (h.mode === 'purge' && !h.heart && !hiveCount(h) && h.wave > 0) { finish(game, h, true, `The Blight purged on wave ${h.wave}`); return true; }
  return true;
}

/** The run's result for the end screen and best-score tables. */
export function summary(game) {
  const h = game.horde;
  return { wave: h.wave, score: h.stats.score, seconds: Math.round((h.stats.endedAt ?? game.time) - h.startedAt), killed: h.stats.killed, kills: { ...h.stats.kills },
    hives: h.stats.hivesBurned, risen: h.stats.risen, lost: h.stats.lost, peak: h.stats.peak, cleared: h.stats.cleared, bosses: h.stats.bosses, supplies: h.stats.supplies,
    map: game.mapId, players: players(game).length, mode: h.mode, diff: h.diff, final: h.final || 0, won: !!h.outcome?.won, how: h.outcome?.how || '' };
}

// ------------------------------------------------------------------ wire

/**
 * The horde block of a viewer snapshot ('horde'): wave counter and phase, countdown, creatures left, score, mode and
 * tier, hives with their corrupted-ground radius, threat clusters (where the creatures are massing: the HUD's edge
 * arrows and minimap pings), tunnelling warnings, per-mode objectives, and once a second (econ) the elite levels and
 * the run's statistics. Built once per tick and shared by every viewer (it does not depend on the viewer).
 */
export function hordeWire(game, econ, full = false) {
  const h = game.horde;
  if (!h) return undefined;
  const base = wireOf(game, h, econ, full);
  // the Mire: a viewer that joins gets the whole field as the others hold it (mire.js mireKeyframe)
  return full && isMire(h) ? { ...base, mk: mireKeyframe(game, h) } : base;
}

function wireOf(game, h, econ, full) {
  if (h.wireTick === game.tickN && h.wire && (h.wireEcon || !econ)) return econ || !h.wireEcon ? h.wire : stripEcon(h);
  const time = game.time;
  // bodies: still to come in the wave's groups, waiting in the reserve (due but held by the live budget), on the field
  let left = 0, reserve = 0;
  for (const g of h.groups) { const n = rosterBodies(g.units); left += n; if (g.at <= time + 1.01) reserve += n; }
  const cells = h.cells;
  cells.clear();
  for (const u of h.live.values()) {
    if (u.hp <= 0 || isNest(u.type) || !u.n) continue;
    if (u.wave === h.wave) left += u.n;
    const key = Math.floor(u.x / 7) * 4096 + Math.floor(u.z / 7);
    const heavy = u.type === 'blight_colossus' ? 2 : CREATURES[u.type].pack ? 0 : 1;
    const cell = cells.get(key);
    // threat clusters weigh bodies (a cell's centre is the body-weighted mean)
    if (cell) { cell[0] += u.x * u.n; cell[1] += u.z * u.n; cell[2] += u.n; if (heavy > cell[3]) cell[3] = heavy; }
    else cells.set(key, [u.x * u.n, u.z * u.n, u.n, heavy]);
  }
  const mire = isMire(h);
  if (mire) left += Math.round(mireTotal(h)) + wormsLeft(h);
  const threats = mire ? mireThreats(h, []) : [...cells.values()].sort((a, b) => b[2] - a[2] || a[0] - b[0]).slice(0, 10).map((c) => [r2(c[0] / c[2]), r2(c[1] / c[2]), c[2], c[3]]);
  const hives = h.hives.map((v) => { const u = game.units.get(v.id); return [v.id, v.x, v.z, v.r, u ? Math.round(u.hp / u.maxHp * 100) : 0, v.heart ? 1 : 0]; });
  for (const g of h.receding) hives.push([0, r2(TILE_X[g.tile]), r2(TILE_Z[g.tile]), g.r, 0, 2]);
  const warn = h.groups.filter((g) => g.kind === 'burrow' && g.warned).map((g) => [g.x, g.z]);
  const next = h.phase === 'wave' ? h.wave : h.wave + 1;
  const out = { w: h.wave, ph: PHASES.indexOf(h.phase), t: h.phase === 'wave' ? Math.round(time - h.waveStart) : Math.max(0, Math.ceil(h.phaseEnd - time)),
    left, live: h.count, pk: h.packs, rs: reserve, cap: h.cap, total: h.waveTotal, lvl: r2(level(game, h)), sc: h.stats.score, st: Math.round((h.stats.endedAt ?? time) - h.startedAt),
    boss: bossCount(next) || (h.final && next >= h.final) ? 1 : 0, hv: hives, th: threats, bw: warn.length ? warn : undefined,
    md: MODE_INDEX[h.mode] ?? 0, df: DIFF_INDEX[h.diff] ?? 1 };
  if (h.final) out.wv = h.final;
  // the Mire's field (mire.js mireWire: a delta every second round, a keyframe every 4 s; never built for a joining
  // viewer's own snapshot, which would advance the sequence past the other viewers)
  if (mire && !full) { const mf = mireWire(game, h); if (mf) out.mf = mf; }
  if (mire && econ) out.mfc = mireConstants();
  if (mire) { const wm = wormWire(game, h); if (wm) out.wm = wm; }   // the worms (mireWorm.js wormWire)
  if (mire) { const sp = spireWire(game, h); if (sp) out.sp = sp; }   // Spore Spires (mireSpires.js spireWire)
  if (h.mode === 'purge') {
    out.hl = hiveCount(h);
    const u = h.heart ? game.units.get(h.heart) : null;
    out.hs = u ? (hiveCount(h) ? Math.round((1 - (CREATURES.blight_heart.shield ?? .25)) * 100) : 0) : -1;
    out.hh = u ? Math.round(u.hp / u.maxHp * 100) : 0;
  }
  if (h.mode === 'versus') out.vs = h.teams.map((t) => {
    let kills = 0, alive = 0;
    for (const c of players(game)) if (c.team === t) { kills += c.kills || 0; if (c.alive) alive++; }
    return [t, kills, Math.round((h.spite[t] || 0) * 100), alive];
  });
  if (econ) {
    out.el = NO_ELITES;   // elites are gone (2026-12-14); kept empty for older clients
    out.stats = { killed: h.stats.killed, hives: h.stats.hivesBurned, risen: h.stats.risen, lost: h.stats.lost, peak: h.stats.peak, cleared: h.stats.cleared, bosses: h.stats.bosses,
      bounty: Math.round(h.stats.bounty || 0) };
    // lane maps: every lane [gate x, z, approach x, z, state, opens] (state 0 not yet open, 1 open, 2 the next wave
    // comes here, 3 this wave is coming here) and their names (the HUD, the minimap pings and the ground chevrons)
    if (h.lanes.length) {
      const wave = h.phase === 'wave';
      out.ln = h.lanes.map((L, i) => [L.gx, L.gz, L.ax, L.az, (wave ? h.cur : h.next).includes(i) ? (wave ? 3 : 2) : L.opens <= Math.max(1, h.wave + (wave ? 0 : 1)) ? 1 : 0, L.opens]);
      out.lnn = h.lanes.map((L) => L.name);
    }
  }
  if (h.outcome) { out.won = h.outcome.won ? 1 : 0; out.how = h.outcome.how; }
  // a joining viewer's snapshot carries no field delta: never cached, so the others still get this tick's delta
  if (!full) { h.wire = out; h.wireTick = game.tickN; h.wireEcon = !!econ; }
  return out;
}

const NO_ELITES = Object.freeze({});
function stripEcon(h) {
  const { el, stats, ln, lnn, ...rest } = h.wire;
  void el; void stats; void ln; void lnn;
  return rest;
}
