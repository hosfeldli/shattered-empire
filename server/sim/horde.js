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
// Waves are planned from a points budget that grows with the wave number (hordeDefs.js) and come as the Mire (mire.js):
// a tide of tar creatures simulated as a density field over the hex grid, which pours out of the ground at the wave's
// group points. The live creature count is capped for the server's sake (capFor: grows with the players); creatures past
// the cap wait at the spawns. The shared flow fields the Mire moves along and its strikes live in hordeCreatures.js.
// 2026-12-19 (decision): the old creature roster (packs of Crawlers, Husks, Spitters, Maulers, Broodsacs, the specials
// and the Colossus) is removed; a save made with it loads with its creatures poured into the Mire (restoreHorde).
//
// Cost: the Blight's nests are kept in h.live (id -> unit), so no step scans game.units for them; nothing here allocates
// per tick in steady state (the wire is built once per tick and shared by every viewer).
//
// Lane maps (2026-12-13, docs/blight/DESIGN.md §8): a Blight map with predefined approaches (mapCatalog `lanes`,
// game.mapHints.lanes) sends every wave down its lanes only: the next wave's lanes are chosen and announced at the start
// of the breather (HUD, minimap, ground chevrons), its hives grow at the lane spawns, the wave rises at the lane's spawn
// and flows down it to the gate, and later waves open more lanes. On every map a wave spawns only where no player
// building or ground unit stands within SPAWN_CLEAR; on a lane map also only beyond the gate (actionMap checks the
// authored spawns; tunnellers surface in the lane outside the gate, never in a base).
//
// Determinism: game.rng only, fixed iteration orders (Map insertion order), fields rebuilt on tick cadences and saved
// with the match (serializeHorde / restoreHorde). Derived state (rot map, live list) is rebuilt on restore.

import { N, T } from './constants.js';
import { disk, dist } from './hex.js';
import { centerOf, distance, dxBetween, tileAt, wrapX, TILE_X, TILE_Z } from './actionNavigation.js';
import { emit } from './combat.js';
import { UNIT_KEYS, makeUnit } from './unitShape.js';
import { Diplomacy } from './diplomacy.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import {
  BLIGHT_MODES, CREATURES, HORDE, HORDE_COLOR, HORDE_NAME, HORDE_OBJECTIVE, breatherSeconds, capFor, difficultyOf,
  hordeLevel, hordeScale, isHordeType, isSurge, rosterBodies, scoreMultiplier, wavePoints, wormCount,
} from './hordeDefs.js';
import { MOVE, PROFILE, cancelJob, defOf, fieldsTick, isNest, r2, r3, wound } from './hordeCreatures.js';
import { blazeStep, creditKills, creditWorm, rebuildFire, recount, slowUnit, slowedStep } from './hordePacks.js';
// the Mire (2026-12-18, R7 R8 R21 R56): the horde as a density field (mire.js)
import { MIRE, MIRE_TYPE, mireConstants, mireHooks, mireKeyframe, mireLoad, mirePour, mireSave, mireSpawner, mireState, mireStep, mireThreats, mireTotal, mireWire } from './mire.js';
// the wave director (blightcore, 2026-12-22): co-op waves sized from the defenders' measured strength (hordeDirector.js)
import { bountyScale, directed, directorSample, directorSize, directorState, nightFor } from './hordeDirector.js';
import { hash2 } from './rng.js';
// blightally (2026-12-22): a fallen ally hands over (hordeAllies.js); breather rewards, pick one of three (hordeRewards.js)
import { alliesSample } from './hordeAllies.js';
import { offerRewards, rewardsWire, settleRewards } from './hordeRewards.js';
// fb/mire (2026-12-28): the Mire's strains (mireStrains.js): Brutes and Spitters born at the hives, walking with the tide
import { STRAIN_KINDS, strainHooks, strainStep, strainsFor, strainsLeft, strainsSpawn, strainsWire, strainWorth } from './mireStrains.js';
// mire2 (2026-12-28): the waves' mutations (mireMutations.js), rolled at the breather and announced through it
import { EFFECT, MUT, MUTATIONS, mutCount, mutationStep, mutationsFor, mutNames, mutOn } from './mireMutations.js';
import { MODE_NAME, ENEMY_NAME, ENEMY_LOWER, HEART_NAME, HIVE_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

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
mireSpawner((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, bh, true));
// the Worm (2026-12-19, mireWorm.js): on a surge wave part of the Mire fuses into a tar worm that leaps, splashes and burrows
import { wormAt, wormHooks, wormMass, wormPlan, wormStep, wormWire, wormsLeft } from './mireWorm.js';
wormHooks((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, bh, true), wound, (game, h, owner) => creditWorm(game, h, owner));
// Spore Spires (2026-12-19, mireSpires.js): the Mire's anti-air, grown out of thick slick under the players' aircraft
import { spireHooks, spireStep, spireWire } from './mireSpires.js';
// the Mire's moves (miremoves, 2026-12-22, mireMoves.js): flank surges, breach piles, tendril lunges, tar volleys
import { movesHooks, movesPlan, movesStep, movesWire } from './mireMoves.js';
import { tideNotify } from './tideNotices.js';   // fb/tidemass: the Tide's alerts are silent
movesHooks(wound);
strainHooks((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, bh, true), wound);
spireHooks((game, h, type, n, x, z, bh) => spawnCreature(game, h, type, n, x, z, h.wave, bh, true), wound);
const TIER_RAMP = 15;                // co-op modes: a hard tier's wave budget reaches its full size at this wave (budgetOf)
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
  const endless = !outbreak && rules.blightMode === 'endless' ? 1 : 0;   // Survival past the relief wave (blightcore)
  const diffKey = DIFF_INDEX[rules.blightDifficulty] != null ? rules.blightDifficulty : 'veteran';
  const diff = difficultyOf(diffKey);
  const squad = livePlayers(game);
  const ob = outbreak ? BLIGHT_MODES.outbreak[outbreak] : null;
  // the Mire's field costs the same at any count (HordeBench: up to 200,000)
  const cap = Number.isInteger(options.hordeCap) ? Math.max(40, Math.min(200000, options.hordeCap)) : capFor(squad.length, diff, ob ? ob.cap : 1);
  const prep = Number.isFinite(options.hordePrep) ? Math.max(5, options.hordePrep) : ob ? ob.firstAt : HORDE.prep * diff.prep;
  const teams = [...new Set(squad.map((c) => c.team))].sort((a, b) => a - b);
  game.horde = {
    v: 5, civ: id, mode, diff: diffKey, outbreak, cap, wave: 0, phase: 'prep', phaseEnd: r2(game.time + prep),
    startedAt: game.time, waveStart: 0, waveLimit: 0, waveTotal: 0, riseBudget: 6, warned: 0, groups: [], risings: [], hives: [], hiveLostAt: -999, carry: 0,
    clockAt: 0, squad: squad.length, teams, spite: {}, killsAt: {}, lostAt: 0, regrow: 0, heart: 0, heartStage: 0, heartPrev: 0, final: 0, receding: [], outcome: null,
    lanes: laneState(game), next: [], cur: [], cx: 0, cz: 0,
    // burning ground rows (flames.js; hordePacks.js), units the Mire slows (wading, swallowed)
    blaze: [], blazeVer: 0, slowed: [],
    // (bosses: always 0 since the Colossus left, 2026-12-19; kept for the wire's stats block)
    stats: { score: 0, kills: {}, killed: 0, hivesBurned: 0, risen: 0, lost: 0, peak: 0, cleared: 0, bosses: 0, supplies: 0, bounty: 0, endedAt: null },
    fields: { soft: null, hard: null, softAt: -1, hardAt: -1, q: [], jKind: '', jN: 0, jWant: 0, jSettled: 0, jDir: null, jFW: null, jWANT: null, jHT: null, jHK: null },
    // the Mire (mire.js): the wave's health, damage and pace multipliers for the field
    mHp: 1, mDmg: 1, mSpeed: 1,
    worms: [], wormSeq: 0,   // the Worm (mireWorm.js)
    // blightcore (2026-12-22): the wave director (hordeDirector.js), the wave's kill-bounty scale, Survival's relief
    dir: null, bm: 1, endless, relieved: 0,
    mv: null,   // the Mire's moves (mireMoves.js): the wave's plan, the live moves, what was announced, the record
    // blightally (2026-12-22): fallen allies' estates (hordeAllies.js) and the breather rewards (hordeRewards.js)
    bequest: {}, allyInc: {}, handovers: [], offers: {}, picks: [],
    night: 0,   // blightatmo (2026-12-22): the next wave (the current one, during a wave) comes after dark (hordeDirector.nightFor)
    st: null,   // fb/mire (2026-12-28): the strains (mireStrains.js)
    beat: 0,    // fb/mire: the wave's beats announced so far (1 the main body, 2 the crest: spawnGroups)
    pushTold: 0,   // fb/mire: the rot pushback was explained (hiveStep)
    // mire2 (2026-12-28): the mutations (mireMutations.js): the next wave's (mu), the current wave's (mc), the lobby's
    // standing modifier (mod) and how they roll (mrule); the flank (horde.js startWave): its lane this wave (fk), told
    mu: 0, mc: 0, mod: MUT[rules.blightModifier] || 0, mrule: ['rolled', 'off', 'every'].includes(rules.blightMutations) ? rules.blightMutations : 'rolled', fk: -1, fkTold: 0, acidAt: 0,
  };
  const h = game.horde;
  directorState(h);
  defendedCentre(game, h);
  rebuildTransient(game);
  if (mode === 'holdout') h.final = BLIGHT_MODES.holdout.waves[diffKey] || BLIGHT_MODES.holdout.waves.veteran;
  if (mode === 'survival') h.final = BLIGHT_MODES.survival.relief[diffKey] || BLIGHT_MODES.survival.relief.veteran;
  if (h.lanes.length) h.next = pickLanes(game, h, 1);
  for (const c of squad) h.killsAt[c.id] = c.kills || 0;
  if (mode === 'outbreak') return;   // the first hives erupt when the outbreak begins (phaseStep)
  const extra = Math.max(0, squad.length - 1);
  const first = mode === 'purge' ? BLIGHT_MODES.purge.hives + BLIGHT_MODES.purge.hivesPerPlayer * extra : Math.min(HORDE.hiveMax, HORDE.hiveFirst + extra);
  if (mode === 'purge') growHeart(game, h);
  for (let i = 0; i < first; i++) growHive(game, h, true);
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
  // mire2: Swollen Hives (the next wave's mutation, or the standing modifier) comes down every open approach
  const tide = h.final > 0 && wave >= h.final || !!(((h.mu | 0) | (h.mod | 0)) & MUT.hives);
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
const TRANSIENT = new Set(['blight', 'blightKey', 'live', 'count', 'wire', 'wireTick', 'wireEcon', 'packs', 'fireT', 'fireN', 'fireKey', 'fb', 'm', 'moves', 'ward']);   // mire2: ward (the bulwarks' positions, mireStrains.js)   // slowNow is saved: it gathers over a half second (slowedStep)

export function serializeHorde(game) {
  const h = game.horde;
  if (!h) return null;
  const saved = {};
  for (const [k, v] of Object.entries(h)) if (!TRANSIENT.has(k)) saved[k] = v;
  const fields = {};
  for (const [k, v] of Object.entries(h.fields)) fields[k] = v instanceof Uint8Array ? b64(v) : Array.isArray(v) ? [...v] : v;
  const out = { ...JSON.parse(JSON.stringify({ ...saved, fields: null })), fields };
  out.mire = mireSave(h, game);   // the Mire's field: occupied hexes and their mass
  return out;
}

/**
 * `units`: the save's unit list (persist.js), for a save made with the old creature roster (2026-12-19: removed). Its
 * creatures were dropped from the match (their types are gone: persist.js keeps only known types) and pour into the Mire
 * where they stood, MIRE.perPoint creatures a body; its pending groups become Mire groups. Not faithful, just playable.
 */
export function restoreHorde(game, data, units = null) {
  if (!data) return;
  const fields = {};
  for (const [k, v] of Object.entries(data.fields || {})) fields[k] = typeof v === 'string' && k !== 'jKind' ? fromB64(v) : v;   // jKind: the kind being built
  fields.soft ??= null; fields.hard ??= null; fields.softAt ??= -1; fields.hardAt ??= -1;
  // background field builds (hordeCreatures.fieldWork, 2026-12-14): a build in progress restores exactly
  for (const [k, v] of Object.entries({ q: [], jKind: '', jN: 0, jWant: 0, jSettled: 0, jDir: null, jFW: null, jWANT: null, jHT: null, jHK: null })) if (!(k in fields)) fields[k] = v;
  // keys in the saved order (the state hash of a restored match must equal the live one's)
  const { mire: mireSaved, ...rest } = data;
  const legacy = !!rest.legacy || !mireSaved;   // the old roster: flagged (2026-12-18), or saved before the Mire existed
  const h = game.horde = { ...rest, fields };
  // a version-1 save (0.7.0): survival on veteran (missing keys are appended)
  const defaults = { mode: 'survival', diff: 'veteran', outbreak: null, waveLimit: 0, clockAt: 0, squad: 1, teams: [0], spite: {}, killsAt: {}, lostAt: 0,
    regrow: 0, heart: 0, heartStage: 0, heartPrev: 0, final: 0, receding: [], outcome: null, lanes: [], next: [], cur: [], cx: 0, cz: 0,
    blaze: [], blazeVer: 0, slowed: [], mHp: 1, mDmg: 1, mSpeed: 1, worms: [], wormSeq: 0, dir: null, bm: 1, endless: 0, relieved: 0,
    bequest: {}, allyInc: {}, handovers: [], offers: {}, picks: [], mv: null, night: 0, st: null, beat: 0, pushTold: 0 };
  for (const [k, v] of Object.entries(defaults)) if (!(k in h)) h[k] = v;
  // the save bug (REQUESTS.md, 2026-12-12): the version and The Blight's civ index must survive any save, also one that
  // lost them (written by an older build, or by a tool that copied the state without them): the civ is the one flagged
  // horde. Keys stay in the saved order (the state hash of a restored match equals the live one's).
  h.v = 5;
  if (!Number.isInteger(h.civ) || !game.civs[h.civ]?.horde) h.civ = game.civs.findIndex((c) => c.horde);
  if (!h.stats.bounty) h.stats.bounty = h.stats.bounty || 0;
  directorState(h);   // a save from before the director (blightcore) starts it fresh
  if (legacy) legacyState(h);
  rebuildTransient(game);
  mireLoad(game, h, mireSaved);
  if (legacy) legacyCreatures(game, h, units);
  recount(h);   // the live count is the field's
}

/** An old-roster save's horde state as the Mire's: its own keys dropped, its groups' creatures in Mire entries. */
function legacyState(h) {
  for (const k of ['legacy', 'broods']) if (k in h) h[k] = undefined;
  h.cap = Math.max(h.cap || 0, capFor(h.squad || 1, difficultyOf(h.diff)));
  for (const g of h.groups) {
    const n = Math.round(rosterBodies(g.units || []) * MIRE.perPoint);
    g.units = [];
    for (let left = n; left > 0; left -= MIRE_CHUNK) g.units.push([MIRE_TYPE, Math.min(MIRE_CHUNK, left)]);
    if (g.boss) g.boss = undefined;
  }
  h.groups = h.groups.filter((g) => g.units.length);
  for (const k of ['flank', 'flankAt', 'jDanger']) if (k in h.fields) h.fields[k] = undefined;
  if (h.fields.jKind === 'flank') cancelJob(h);
  h.fields.q = (h.fields.q || []).filter((k) => k === 'soft' || k === 'hard');
}

/** An old-roster save's creatures (gone from the match: persist.js) pour into the Mire where they stood. */
function legacyCreatures(game, h, units) {
  if (!Array.isArray(units)) return;
  for (const u of units) {
    if (u.owner !== h.civ || !(u.hp > 0) || CREATURES[u.type] || !isHordeType(u.type)) continue;
    const n = Math.min(h.cap - Math.round(mireTotal(h)), Math.max(1, u.n || 1) * MIRE.perPoint);
    if (n > 0 && Number.isFinite(u.x) && Number.isFinite(u.z)) mirePour(game, h, u.x, u.z, n, 1.5);
  }
}

/** Derived state (not saved): the corrupted-ground map, the Blight's live units, the shared wire. */
function rebuildTransient(game) {
  const h = game.horde;
  h.blight = new Uint8Array(N);
  h.blightKey = '';
  h.live = new Map();
  h.count = 0;
  h.wire = null; h.wireTick = -1; h.wireEcon = false;
  h.packs = 0; if (!Array.isArray(h.slowNow)) h.slowNow = []; h.fb = null;
  h.fireT = null; h.fireN = 0; h.fireKey = -1;
  for (const u of game.units.values()) if (u.owner === h.civ && u.hp > 0 && isNest(u.type)) h.live.set(u.id, u);   // knots: mire.js; worms: mireWorm.js
  h.m = null;
  mireState(h);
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
  recount(h);
  phaseStep(game, h, time);
  spawnGroups(game, h, time);
  risingStep(game, h, time);
  hiveStep(game, h, time);
  heartStep(game, h);
  // the director's income average, and between waves the next wave's preview (the HUD's "next wave" count)
  if (directorSample(game, h) && h.phase !== 'wave') h.dir.nx = previewNext(game, h, time);
  alliesSample(game, h);          // each seat's income average (a fallen ally's stipend: hordeAllies.js)
  blazeStep(game, h, time);
  fieldsTick(game, h);            // the shared flow fields on their cadence (hordeCreatures.js)
  const p0 = PROFILE.on ? performance.now() : 0;
  mireStep(game, h);              // the Mire: the density field moves, piles, strikes; its knots follow (mire.js)
  if (PROFILE.on) PROFILE.creatures.push(performance.now() - p0);
  movesStep(game, h);             // the Mire's moves: tells, flank surges, breach piles, lunges, volleys (mireMoves.js)
  wormStep(game, h);              // the Worm: gathers, leaps, splashes, burrows (mireWorm.js)
  spireStep(game, h);             // Spore Spires: grow under aircraft, lob globs at them (mireSpires.js)
  strainStep(game, h);            // the strains: Brutes smash the line, Spitters lob tar over it (mireStrains.js)
  mutationStep(game, h);          // mire2: the wave's mutations (acid rain: mireMutations.js)
  slowedStep(game, h);
  recount(h);
  if (h.count > h.stats.peak) h.stats.peak = h.count;
}

/** Nests of the Blight that died or left play since the last tick: burned hives, the Heart. */
function noteDeaths(game, h, time) {
  for (const [id, u] of h.live) {
    if (u.hp > 0 && game.units.get(id) === u) continue;
    h.live.delete(id);
    if (game.units.get(id) === u) game.units.delete(id);
    if (u.type === 'blight_hive') hiveBurned(game, h, u, time);
    else if (u.type === 'blight_heart') heartBurned(game, h, u, time);
  }
}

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
      const next = h.wave + 1, fin = h.final && next === h.final, relief = fin && h.mode === 'survival';
      const via = h.next.length ? ` It comes through ${laneNames(h, h.next)}.` : '';
      const text = relief ? `The last stand begins in 10 seconds. Hold for ${Math.round(BLIGHT_MODES.survival.reliefSeconds / 60)} minutes and the relief column reaches you.${via}`
        : fin ? `The Tide comes in 10 seconds. Hold this last wave and the line is yours.${via}` : `Wave ${next}${h.final ? ` of ${h.final}` : ''} in 10 seconds.${via}${h.night ? ' Night is falling.' : ''}${mutNames((h.mu | 0) | (h.mod | 0)).map((n) => ` ${n}.`).join('')}`;
      const gate = h.next.length ? h.lanes[h.next[0]] : null, tile = gate ? tileAt(gate.gx, gate.gz) : undefined;
      for (const c of livePlayers(game)) tideNotify(game, c.id, text, { kind: 'warning', level: 'major', title: relief ? 'The last stand' : fin ? 'The Tide' : `${ENEMY_NAME} stirs`, ...(tile >= 0 && { tile }) });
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
  left += Math.round(mireTotal(h)) + wormsLeft(h) + strainsLeft(h);   // everything alive in the Mire's field belongs to this wave (its worms, its strains)
  // The Tide has no time limit, but a straggler wedged somewhere (a pocket of the Mire in a dead end) must not hold the win
  // hostage: past 1.5 normal limits with at most a handful left (3, or 3 % of the wave), it counts as held
  const tideHeld = h.waveLimit >= NO_LIMIT && left > 0 && left <= Math.max(3, Math.ceil(h.waveTotal * .03))
    && time - h.waveStart > (HORDE.maxWaveSeconds + 2.5 * h.wave) * 1.5;
  if (left > 0 && !tideHeld && time - h.waveStart < h.waveLimit) return;
  endWave(game, h, time, left === 0 || tideHeld);
}

/** The time a wave may take before the next breather starts anyway (stragglers then join the next wave). */
export function waveLimit(h) { return h.waveLimit || HORDE.maxWaveSeconds + 2.5 * h.wave; }

/** The wave curve's budget multiplier for a wave: tier, The Tide or the relief wave, sudden death, an Outbreak, lane maps. */
function budgetOf(game, h, wave) {
  const diff = difficultyOf(h.diff), tide = h.final > 0 && wave >= h.final;
  const suddenDeath = h.mode === 'versus' && wave >= BLIGHT_MODES.versus.suddenDeathWave;
  const finale = !tide ? 1 : h.mode === 'survival' ? BLIGHT_MODES.survival.reliefBudget : BLIGHT_MODES.holdout.tideBudget;
  // blightcore: the co-op modes ease a hard tier's budget in over the first waves (Nightmare and Apocalypse AI defenders were
  // overrun on wave 5-6, before a defence could stand): x1 at wave 1, the tier's full budget from wave TIER_RAMP
  const budget = directed(h) && diff.budget > 1 ? 1 + (diff.budget - 1) * Math.min(1, wave / TIER_RAMP) : diff.budget;
  let mul = budget * finale * (suddenDeath ? BLIGHT_MODES.versus.suddenDeath : 1);
  if (h.mode === 'outbreak') mul *= BLIGHT_MODES.outbreak[h.outbreak].budget;
  // lane maps: a fortified chokepoint every wave (HORDE.lanes): a little more strength
  if (h.lanes.length && h.mode !== 'versus' && wave >= HORDE.lanes.from) mul *= HORDE.lanes.budget;
  return mul;
}

/** Minutes since the first wave (the director's time pressure; the build-up does not count). */
const runMinutes = (h, time) => (h.clockAt ? Math.max(0, time - h.clockAt) / 60 : 0);

/** The next wave's size as the director would set it now (the breather's preview; nothing is learned). 0 off the director. */
function previewNext(game, h, time) {
  if (!directed(h)) return 0;
  const wave = h.wave + 1, curve = mireCount(wave, planPlayers(game, h), budgetOf(game, h, wave));
  return directorSize(game, h, curve, wave, runMinutes(h, time), difficultyOf(h.diff), h.final > 0 && wave >= h.final, false);
}

function startWave(game, h, time) {
  h.wave++;
  h.phase = 'wave';
  h.waveStart = time;
  if (!h.clockAt) h.clockAt = time;
  const diff = difficultyOf(h.diff), L = level(game, h), live = livePlayers(game);
  const tide = h.final > 0 && h.wave >= h.final, relief = tide && h.mode === 'survival';
  const sc = hordeScale(L);
  // blightcore: in the co-op modes a hard tier's health and damage ease in with its budget (budgetOf: full from TIER_RAMP)
  const ease = (m) => (directed(h) && m > 1 ? 1 + (m - 1) * Math.min(1, h.wave / TIER_RAMP) : m);
  h.mHp = r3(sc.hp * ease(diff.hp)); h.mDmg = r3(sc.dmg * ease(diff.dmg)); h.mSpeed = r3(sc.speed);
  // mire2: the mutations rolled for this wave at the breather (and the lobby's standing modifier) act from now on
  h.mc = h.mu | 0; h.mu = 0; h.fk = -1; h.fkTold = 0;
  if (mutOn(h, MUT.fast)) h.mSpeed = r3(h.mSpeed * EFFECT.fast);
  if (mutOn(h, MUT.hides)) h.mHp = r3(h.mHp * EFFECT.hides);
  let budgetMul = budgetOf(game, h, h.wave);
  // blightcore: the co-op modes' waves run to a shorter limit (HORDE.directedWave: the director's waves are sized to the
  // defence, and the run to the relief wave should take about an hour)
  const limit = directed(h) ? HORDE.directedWave.base + HORDE.directedWave.perWave * h.wave : HORDE.maxWaveSeconds + 2.5 * h.wave;
  h.waveLimit = relief ? BLIGHT_MODES.survival.reliefSeconds : tide ? NO_LIMIT : h.mode === 'outbreak' ? Math.round(BLIGHT_MODES.outbreak[h.outbreak].cycle * .8) : limit;
  h.lostAt = h.stats.lost;
  // lane maps: this wave comes down the lanes announced at the start of the breather
  if (h.lanes.length) { h.cur = h.next.length ? h.next : pickLanes(game, h, h.wave); h.next = []; }
  settleRewards(game, h);   // blightally: an unpicked breather reward is chosen for its seat, the offers close
  const sources = spawnSources(game, h);
  // Versus: each team gets its own share of the wave, from the source nearest its bases, grown by its rivals' spite
  const fronts = h.mode === 'versus' && h.teams.length > 1 ? versusFronts(game, h, sources) : [{ team: -1, share: 1, sources }];
  // the wave director (co-op modes): the wave's size from the defenders' strength, held to the curve's floor and ceiling;
  // the kill bounty grows only as the root of what the director adds (a bigger wave must not pay for itself)
  h.bm = 1;
  let sized = 0;
  if (directed(h) && fronts.length === 1) {
    const curve = mireCount(h.wave, planPlayers(game, h), budgetMul);
    sized = directorSize(game, h, curve, h.wave, runMinutes(h, time), diff, tide);
    // mire2: a mutated wave trades some of its mass for the twist (the director learns from what was fielded)
    const nm = mutCount(h.mc);
    if (nm) { sized = Math.max(20, Math.round(sized * Math.pow(EFFECT.mass, nm))); h.dir.n0 = sized; }
    h.bm = bountyScale(curve, sized);
    h.dir.nx = 0;
  }
  // the director's moves for this wave (mireMoves.js: none on the breather wave, more on the surge and the hard tiers)
  movesPlan(game, h, time, tide);
  const window = 6 + Math.min(24, .6 * h.wave);
  const groups = [];
  let total = 0;
  for (const front of fronts) {
    // the wave's creatures in entries of MIRE_CHUNK ([[blight_mire, n], ...])
    let roster = sized ? chunks(sized) : mireRoster(h.wave, front.players ?? planPlayers(game, h), budgetMul * (front.spite ?? 1));
    for (let i = roster.length - 1; i > 0; i--) { const j = Math.floor(game.rng() * (i + 1)); const t = roster[i]; roster[i] = roster[j]; roster[j] = t; }
    // burrowing ambush: from wave HORDE.burrowFrom a share of the wave tunnels up close to a base of this front
    let burrow = [];
    if (h.mode !== 'outbreak' && h.wave >= HORDE.burrowFrom && game.rng() < Math.min(.85, .4 + .03 * (h.wave - HORDE.burrowFrom))) burrow = roster.splice(0, Math.max(3, Math.floor(roster.length * .25)));
    const src = front.sources;
    // a wave comes as 1-3 bodies (lanes), from as many sources
    const lanes = Math.max(1, Math.min(3, src.length, 1 + Math.floor(roster.length / 12)));
    let size = Math.max(4, Math.ceil(roster.length / Math.max(lanes, Math.ceil(roster.length / 10))));
    let count = Math.max(1, Math.ceil(roster.length / size));
    // fb/mire: from BEATS.from a wave comes in beats (a vanguard, the main body, the crest): at least four groups, the
    // roster split finer when it is a few big entries
    const beats = h.wave >= BEATS.from && count < 4 && rosterBodies(roster) >= 80;
    if (beats) {
      if (roster.length < 4) { const n = rosterBodies(roster); roster = [0, 1, 2, 3].map((i) => [MIRE_TYPE, Math.floor(n * (i + 1) / 4) - Math.floor(n * i / 4)]); }
      count = 4;
    }
    const start = Math.floor(game.rng() * Math.max(1, src.length));
    const g0 = groups.length;
    for (let g = 0; g < count; g++) {
      const s = src[(start + (g % lanes)) % src.length];
      const [beat, at] = beatOf(h.wave, g, count, window);
      groups.push({ at: r2(time + at), kind: s.hive ? 'hive' : 'edge', hive: s.hive || 0, x: s.x, z: s.z, lane: g % lanes, ln: s.ln ?? -1, team: front.team, units: beats ? roster.slice(Math.floor(g * roster.length / count), Math.floor((g + 1) * roster.length / count)) : roster.slice(g * size, (g + 1) * size), beat });
    }
    strainsPlan(h, groups, g0);
    if (fronts.length === 1) flankPlan(game, h, groups, g0, src);   // mire2: part of the main body comes round another way
    // a surge wave brings the Worm (wormCount; The Tide two more): its mass pours out with the wave and it gathers there (mireWorm.js)
    const worms = Math.round((wormCount(h.wave) + (relief ? BLIGHT_MODES.survival.reliefWorms : tide ? BLIGHT_MODES.holdout.tideWorms : 0)) * (front.share < 1 ? Math.max(.5, front.share) : 1));
    for (let b = 0; b < worms; b++) {
      const s = src[(start + b + 1) % src.length];
      const at = r2(time + window * .5 + b * 3);
      const n0 = h.worms.length;
      wormPlan(game, h, [{ x: s.x, z: s.z, team: front.team }], at);
      if (h.worms.length === n0) continue;
      groups.push({ at, kind: s.hive ? 'hive' : 'edge', hive: s.hive || 0, x: s.x, z: s.z, boss: 1, lane: b % lanes, ln: s.ln ?? -1, team: front.team,
        units: [[MIRE_TYPE, wormMass()]], worm: h.worms[n0].id });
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
  // the fallen a wave may raise (wave points that sink into the Mire): bounded by the wave's size (stragglers of earlier
  // waves are in the field and count toward this one)
  h.riseBudget = Math.max(6, Math.ceil(Math.min(400, h.waveTotal * .08) * diff.rise));
  const where = h.lanes.length ? laneNames(h, h.cur) : direction(game, sources);
  const head = relief ? 'The last stand' : tide ? 'The Tide' : h.final ? `Wave ${h.wave} of ${h.final}` : `Wave ${h.wave}`;
  const bosses = groups.filter((g) => g.boss).length;
  const boss = bosses ? `, ${bosses === 1 ? 'The Worm' : `${bosses} Worms`}` : '';
  // fb/mire: the strains the hives send with it (strainsPlan)
  const counts = STRAIN_KINDS.map(() => 0);
  for (const g of groups) if (g.st) for (let k = 0; k < counts.length; k++) counts[k] += g.st[k] || 0;
  const STRAIN_NAMES = ['Brute', 'Spitter', 'Bulwark', 'Delver', 'Swarm'];
  const strains = counts.map((n, k) => (n ? `, ${n} ${STRAIN_NAMES[k]}${n === 1 ? '' : k === 4 ? 's' : 's'}` : '')).join('');
  h.beat = 0;
  const muts = mutNames((h.mc | 0) | (h.mod | 0));
  const text = `${head}: ${h.waveTotal.toLocaleString('en-US')} creatures${boss}${strains}${where ? h.lanes.length ? ` through ${where}` : ` from the ${where}` : ''}.${muts.length ? ` Mutation: ${muts.join(', ')}.` : ''}`;
  if (h.mode === 'outbreak') {
    for (const c of live) tideNotify(game, c.id, `${ENEMY_NAME} is on the move${where ? ` from the ${where}` : ''}.`, { kind: 'warning', level: 'major', title: `${MODE_NAME} outbreak` });
  } else {
    const gate = h.lanes.length && h.cur.length ? h.lanes[h.cur[0]] : null, tile = gate ? tileAt(gate.gx, gate.gz) : -1;
    for (const c of live) tideNotify(game, c.id, relief ? `${text} Hold for ${Math.round(h.waveLimit / 60)} minutes: the relief column is on its way.` : text, { kind: 'war', level: 'critical', title: head, ...(tile >= 0 && { tile }) });
  }
  if (h.final && !tide && h.final - h.wave <= 3) for (const c of live) tideNotify(game, c.id, `${h.final - h.wave} wave${h.final - h.wave === 1 ? '' : 's'} until ${h.mode === 'survival' ? 'the last stand' : 'The Tide'}.`, { kind: 'info', level: 'minor' });
}

/**
 * Survival's relief wave is over (held to its end or wiped out): the relief column arrives. The run is won (end screen);
 * an endless run (rules.blightMode 'endless') banks the win and the bonus and goes on. True when the match ended.
 */
function relieve(game, h) {
  const S = BLIGHT_MODES.survival;
  h.stats.score += Math.round(S.reliefScore * scoreMultiplier(h.diff));
  if (!h.endless) { finish(game, h, true, `The relief column reached you on wave ${h.wave}`); return true; }
  h.relieved = h.wave; h.final = 0;
  for (const c of livePlayers(game)) game.notify(c.id, `The relief column has reached you on wave ${h.wave}: the run counts as won. ${ENEMY_NAME} keeps coming. Hold as long as you can for score.`,
    { kind: 'result', level: 'critical', title: 'Relief' });
  return false;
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
  // Holdout: clearing The Tide wins. Survival: holding the relief wave to its end (or wiping it out) wins; endless goes on
  if (h.final && h.wave >= h.final && h.mode === 'survival') { if (relieve(game, h)) return; }
  else if (h.final && h.wave >= h.final && cleared) { finish(game, h, true, `Held the line through The Tide (${h.final} waves)`); return; }
  h.phase = 'breather';
  planNight(game, h);   // blightatmo: whether the next wave comes after dark (decided now: the breather shows it coming)
  planMutations(game, h);   // mire2: the next wave's mutations (decided now: the breather announces them)
  // comeback: a squad that bled last wave gets a longer breather and a bigger drop
  const regroup = h.mode !== 'outbreak' && lost >= REGROUP_LOSSES * Math.max(1, live.length * .75);
  const breather = h.mode === 'outbreak' ? BLIGHT_MODES.outbreak[h.outbreak].cycle * .2 : breatherSeconds(h.wave) * diff.breather + (regroup ? 15 : 0);
  h.phaseEnd = r2(time + breather);
  if (h.mode !== 'outbreak' && live.length) {
    // blightally (2026-12-22, DESIGN.md: the fallen ally's supply share goes to the survivors): the squad's whole drop is
    // shared by the living (was the square root of it: two thirds of a fallen partner's share went missing)
    const s = HORDE.supply, share = (cleared ? 1 : .5) * diff.supply * (regroup ? 1.3 : 1) * (Math.max(1, h.squad) / live.length);
    const mats = Math.round((s.materials + s.perWaveMaterials * h.wave) * share), energy = Math.round((s.energy + s.perWaveEnergy * h.wave) * share);
    h.stats.supplies += (mats + energy) * live.length;
    // lane maps: the next wave's lanes are chosen now, so the squad has the whole breather to shift its guns
    if (h.lanes.length) h.next = pickLanes(game, h, h.wave + 1);
    const via = h.next.length ? ` It will come through ${laneNames(h, h.next)}.` : '';
    // the director's read of the next wave (its size with the defence as it stands now)
    const nx = directed(h) ? h.dir.nx = previewNext(game, h, time) : 0;
    const size = (nx ? ` Next wave: about ${nx.toLocaleString('en-US')} creatures in ${Math.round(breather)} s.` : ` Next wave in ${Math.round(breather)} s.`) + (h.night ? ' It comes after dark.' : '')
      + MUTATIONS.filter((m) => h.mu & MUT[m.key]).map((m) => ` Mutation: ${m.name}. ${m.text}`).join('');
    for (const c of live) {
      c.res.materials += mats; c.res.energy += energy;
      game.notify(c.id, `${cleared ? `Wave ${h.wave} cleared.` : `Wave ${h.wave} is thinning out.`}${regroup ? ' Regroup: a heavier drop and more time.' : ''} Supply drop: +${mats} materials, +${energy} energy.${size}${via}`,
        { kind: 'info', level: 'major', title: cleared ? 'Wave cleared' : 'Breather' });
    }
    // a lane the Blight uses for the first time: a separate, located warning
    for (const i of h.next) {
      const L = h.lanes[i];
      if (L.opens !== h.wave + 1 || h.wave + 1 <= 1) continue;
      const tile = tileAt(L.gx, L.gz);
      for (const c of live) tideNotify(game, c.id, `${ENEMY_NAME} has found ${L.name}. Fortify it: the next wave comes through it.`, { kind: 'warning', level: 'critical', title: 'A new way in', ...(tile >= 0 && { tile }) });
    }
    offerRewards(game, h);   // blightally: pick one of three (hordeRewards.js)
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

/**
 * blightatmo (2026-12-22): the next wave's night flag (hordeDirector.nightFor), from a hash of the seed and the wave: no
 * randomness drawn, saved with the horde state (h.night), on the wire as 'nt'. Co-op modes only (the director's modes).
 */
function planNight(game, h) {
  const next = h.wave + 1, frac = hash2(next * 197 + 5, 23, ((game.seed ?? 1) | 0) ^ 0x6e1a7c3b);
  h.night = directed(h) && nightFor(next, h.diff, h.final > 0 && next >= h.final, h.night === 1, frac) ? 1 : 0;
}

/**
 * mire2 (2026-12-28): the next wave's mutations (mireMutations.mutationsFor: a hash of the seed and the wave), co-op modes
 * only. Night of the Swarm brings the night with it.
 */
function planMutations(game, h) {
  const next = h.wave + 1;
  h.mu = directed(h) ? mutationsFor(next, h.diff, h.mrule || 'rolled', h.mod | 0, h.mc | 0, h.final > 0 && next >= h.final, game.seed ?? 1) : 0;
  if (directed(h) && ((h.mu | h.mod) & MUT.swarm)) h.night = 1;
}

/**
 * mire2 (2026-12-28; the user: "it's impossible to lose once you survive the 2nd round"): the flank. The squad fortifies
 * the approach a wave is announced on; from FLANK.from (not on the breather wave after a surge) part of the main body
 * comes round another way instead: on a lane map another open lane the wave was not announced on, elsewhere a point
 * swung 100-130 degrees round the defence from the main source at the same distance. It is told when it rises (the
 * 'flank' event, a notice with its place), so a mobile reserve has the time it takes to cross. The share grows with the
 * director's siege grade (a defence that loses nothing is flanked harder). Deterministic: hashes of the seed and the wave.
 */
export const FLANK = { from: 4, share: .22, perGrade: .03, max: .45 };
function flankPlan(game, h, groups, g0, src) {
  const wave = h.wave;
  if (wave < FLANK.from || wave % 5 === 1 || !directed(h)) return;
  const pick = hash2(wave * 53 + 11, 29, ((game.seed ?? 1) | 0) ^ 0x1f3a5c7e);
  let fx = 0, fz = 0, ln = -1;
  if (h.lanes.length) {
    const open = [];
    for (let i = 0; i < h.lanes.length; i++) if (h.lanes[i].opens <= wave && !h.cur.includes(i)) open.push(i);
    if (!open.length) return;
    ln = open[Math.floor(pick * open.length) % open.length];
    fx = h.lanes[ln].x; fz = h.lanes[ln].z;
  } else {
    const s0 = src[0];
    if (!s0) return;
    const dx = dxBetween(h.cx, s0.x), dz = s0.z - h.cz, R = Math.max(18, Math.min(34, Math.hypot(dx, dz)));
    const a = Math.atan2(dx, dz) + (pick < .5 ? -1 : 1) * (1.75 + .5 * pick);
    fx = r2(wrapX(h.cx + Math.sin(a) * R)); fz = r2(h.cz + Math.cos(a) * R);
    if (tileAt(fx, fz) < 0 || !clearOfPlayers(game, h, fx, fz)) return;
  }
  const share = Math.min(FLANK.max, FLANK.share + FLANK.perGrade * Math.max(0, h.dir?.sg || 0));
  let total = 0, moved = 0;
  for (let i = g0; i < groups.length; i++) total += rosterBodies(groups[i].units);
  for (let i = g0; i < groups.length && moved < total * share; i++) {
    const g = groups[i];
    if (g.beat !== 1 || g.st || g.boss) continue;
    g.x = fx; g.z = fz; g.kind = 'edge'; g.hive = 0; g.ln = ln; g.flank = 1;
    moved += rosterBodies(g.units);
  }
  if (moved > 0) h.fk = ln >= 0 ? ln : 99;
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
  for (let i = 0; i < h.groups.length; i++) {
    const g = h.groups[i];
    if (g.kind === 'burrow' && g.warn != null && time >= g.warn && !g.warned) {
      g.warned = 1;
      const tile = tileAt(g.x, g.z);
      emit(game, { k: 'horde', o: 'tremor', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: g.units.length });
      for (const c of livePlayers(game)) if (g.team < 0 || c.team === g.team)
        tideNotify(game, c.id, 'The ground is moving near your lines. Something is tunnelling up.', { kind: 'warning', level: 'major', tile, title: 'Tremors' });
    }
    if (time < g.at) continue;
    // never on top of the players: a group whose point is held moves to a clear one (lane maps: further out in its
    // lane, or another lane of this wave) or waits
    if (g.kind !== 'burrow' || h.lanes.length) {
      const p = safeSpot(game, h, g);
      if (!p) { g.at = r2(time + 2); continue; }
      if (p !== g) { g.x = p.x; g.z = p.z; if (p.ln != null) g.ln = p.ln; g.hive = p.hive || 0; g.kind = g.hive ? 'hive' : 'edge'; }
    }
    // the group rises out of the ground (within the live budget; the rest waits at its point and pours in later)
    const spawned = pourGroup(game, h, g);
    if (g.worm && spawned) wormAt(h, g.worm, g.x, g.z);   // the Worm gathers where its mass rose
    if (spawned && !g.poured) {
      g.poured = 1;
      const tile = tileAt(g.x, g.z);
      emit(game, { k: 'horde', o: g.kind === 'burrow' ? 'burrow' : 'spawn', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: rosterBodies(g.units) + spawned });
      // fb/mire: the wave's beats (beatOf): the main body and the crest announce themselves as they rise
      if (g.beat > h.beat && g.beat > 0) { h.beat = g.beat; emit(game, { k: 'horde', o: 'beat', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: g.beat }); }
      strainsSpawn(game, h, g);   // the strains it carries step out of the pool (mireStrains.js)
      // mire2: the flank is told as it rises (where; the minimap pings the spot)
      if (g.flank && !h.fkTold) {
        h.fkTold = 1;
        emit(game, { k: 'horde', o: 'flank', a: tile, b: tile, bx: r3(g.x), bz: r3(g.z), d: g.ln });
        const name = g.ln >= 0 ? h.lanes[g.ln]?.name : '';
        for (const c of livePlayers(game)) if (g.team < 0 || c.team === g.team)
          tideNotify(game, c.id, `Part of ${ENEMY_LOWER} is coming round${name ? ` through ${name}` : ' on your flank'}. Move a reserve to meet it.`, { kind: 'warning', level: 'critical', title: 'Flank', ...(tile >= 0 && { tile }) });
      }
    }
    if (!g.units.length) { h.groups.splice(i, 1); i--; }
  }
}

/**
 * A Mire wave (R7): the budget (hordeDefs.wavePoints x the multipliers) in creatures, MIRE.perPoint a point (a surge
 * wave brings the Worm on top: startWave, mireWorm.js); split into entries of MIRE_CHUNK so the groups, the lanes and
 * the burrowing share divide it.
 */
function mireRoster(wave, players, budgetMul) {
  return chunks(mireCount(wave, players, budgetMul));
}

/** The wave curve's size in creatures (hordeDefs.wavePoints x the multipliers x MIRE.perPoint). */
function mireCount(wave, players, budgetMul) {
  return Math.max(20, Math.round(wavePoints(wave, players) * budgetMul * MIRE.perPoint));
}

/**
 * fb/mire (2026-12-28): a wave builds in three beats instead of a flat stream. Of its `count` groups the first fifth is
 * the vanguard (thin streams that make first contact), the next half the main body (with the strains), the rest the
 * crest (the heaviest push, with the last brutes) that lands after the defence has spent itself on the main body.
 * Returns [beat 0-2, seconds after the wave's start]. Before wave 3 a wave comes as one body (beat 1).
 * fb/tidemass (2026-12-29; the user: "they should continue all surging together, non-stop, they seem to hang back"):
 * the beats no longer wait on each other (the crest came 1.7 windows after the start, the main body ~.4 after the
 * vanguard: a staged trickle). The whole wave now rises within ~.36 of its window, vanguard, main body and crest back
 * to back, so it lands as one surge with the rear pushing the front; and an early wave rises within half its window.
 */
export const BEATS = { from: 3, vanguard: .2, main: .72, span: 1, mainAt: .06, mainLen: .18, crestAt: .26, crestLen: .1, early: .5 };
export function beatOf(wave, g, count, window) {
  if (wave < BEATS.from || count < 3) return [1, window * BEATS.early * g / count];
  const f = g / count, W = window * BEATS.span, B = BEATS;
  if (f < B.vanguard) return [0, W * f * .2];
  if (f < B.main) return [1, W * (B.mainAt + (f - B.vanguard) / (B.main - B.vanguard) * B.mainLen)];
  return [2, W * (B.crestAt + (f - B.main) / (1 - B.main) * B.crestLen)];
}

/**
 * fb/mire: the strains of a front's groups (from index g0): every living hive (or the Heart) that feeds the wave sends
 * its share (mireStrains.strainsFor). Brutes go with the main body and the crest, spitters with the main body, each from
 * a group that rose at a hive; its worth in creatures comes off that group's mass. g.st = [brutes, spitters].
 */
function strainsPlan(h, groups, g0) {
  const nests = new Set();
  const hiveGroups = [];
  for (let i = g0; i < groups.length; i++) if (groups[i].hive > 0) { nests.add(groups[i].hive); hiveGroups.push(groups[i]); }
  if (!hiveGroups.length) return;
  const want = strainsFor(h, h.wave, nests.size);
  for (let ki = 0; ki < STRAIN_KINDS.length; ki++) {
    // breakers and shields (brutes, bulwarks) with the main body and the crest; the rest with the main body
    const pool = hiveGroups.filter((g) => (ki === 0 || ki === 2 ? g.beat >= 1 : g.beat === 1));
    const list = pool.length ? pool : hiveGroups;
    for (let k = 0; k < want[ki]; k++) {
      const g = list[k % list.length];
      (g.st ??= STRAIN_KINDS.map(() => 0))[ki]++;
      // its worth off the group's mass (never below a token stream)
      let worth = strainWorth(STRAIN_KINDS[ki]);
      for (const e of g.units) { const take = Math.min(worth, Math.max(0, e[1] - 20)); e[1] -= take; worth -= take; if (worth <= 0) break; }
    }
  }
}

/** n creatures as roster entries of MIRE_CHUNK. */
function chunks(n) {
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

/**
 * A new Blight unit: a nest (hive, Heart) or a Mire knot (`knot`: a pack of `n` bodies of `bh` health, mire.js). Every
 * one has the same fields in the same order (one hidden class): every UNIT_KEYS field (makeUnit), then the Blight's own:
 * wave, n bodies (0 for a nest), bh body health, and the knot's sync (bodies at the last sync) and thick (thickness: the
 * kill-cap multiplier, hordePacks.packKillCap).
 */
let CREATURE_EXTRA = null;
function spawnCreature(game, h, type, n, x, z, wave, bh = 0, knot = false) {
  const L = level(game, h), c = CREATURES[type], nest = isNest(type);
  const body = nest ? 0 : bh || r2(c.hp * hordeScale(L).hp * difficultyOf(h.diff).hp);
  const bodies = nest ? 0 : Math.max(1, n);
  const hp = nest ? Math.round(c.hp * (1 + .15 * L)) : r2(body * bodies);
  const tile = tileAt(x, z);
  const f = { id: game.id_(), owner: h.civ, type, isUnit: true, x, z, tile, yaw: r3((x * 7.31 + z * 3.17) % (Math.PI * 2)), vx: 0, vz: 0, speed: 0,
    hp, maxHp: hp, radius: c.radius, mode: 'assault', goal: null, path: [], orders: [], lastCombat: -999,
    readyAt: game.time + .5, abilityReady: 0, abilityUntil: 0, blocked: 0, target: 0, kills: 0, altitude: 0, airBase: 0, grounded: false, formation: 0,
    stance: 'aggressive', wave, n: bodies, bh: body, sync: 0, thick: 0 };
  // blight round 2 (2026-12-14): every UNIT_KEYS field in order (makeUnit), then the Blight's own fields in a fixed order.
  // A unit built as a bare literal gained engine fields (waitingCrossing) at its end while a restored one had them in
  // place (restoreUnit reshapes it), so a restored match's state hash drifted.
  const u = makeUnit(f);
  for (const k of CREATURE_EXTRA ??= Object.keys(f).filter((k) => !UNIT_KEYS.includes(k))) u[k] = f[k];
  game.units.set(u.id, u);
  if (knot) return u;   // a Mire knot is a target for combat only: not a mover, not one of h.live (mire.js keeps it)
  game.movers.add(u);
  h.live.set(u.id, u);
  return u;
}

function standNear(game, p, radius, max) {
  const q = game.nav.nearest({ x: wrapX(p.x), z: p.z }, defOf(radius), max);
  return q && tileAt(q.x, q.z) >= 0 ? q : null;
}

// ------------------------------------------------------------------ the fallen

/** Infantry the Mire killed (hordeCreatures.wound: h.risings) sink into the slick and come back as part of it. */
function risingStep(game, h, time) {
  if (!h.risings.length) return;
  for (let i = 0; i < h.risings.length; i++) {
    const r = h.risings[i];
    if (time < r.at) continue;
    h.risings.splice(i, 1); i--;
    const n = mirePour(game, h, r.x, r.z, Math.min(h.cap - h.count, r.n * MIRE.perPoint), 1);
    if (n > 0) { const tile = tileAt(r.x, r.z); emit(game, { k: 'horde', o: 'rise', a: tile, b: tile, s: 0, bx: r3(r.x), bz: r3(r.z), d: Math.round(n), ty: r.from }); h.stats.risen += r.n; h.count += Math.round(n); }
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
  if (!initial) for (const c of livePlayers(game)) tideNotify(game, c.id, `A new ${HIVE_NAME} has erupted. Burn it before the rot spreads.`, { kind: 'warning', level: 'major', tile: t, title: 'New hive' });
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
  for (const c of livePlayers(game)) tideNotify(game, c.id, `${ENEMY_NAME} has broken out of the ground. Its hives will send creatures at whoever is nearest. Burn them for a payout.`,
    { kind: 'warning', level: 'critical', title: `${MODE_NAME} outbreak` });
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
    else if (h.heart) for (const c of live) game.notify(c.id, `The last hive is ash. The ${HEART_NAME} lies open: burn it.`, { kind: 'war', level: 'critical', title: 'The Heart is exposed' });
  }
}

/** Purge: a burned hive makes the others lash out at once (a retaliation surge on top of the wave cycle). */
function retaliate(game, h, time) {
  // scaled like the last wave the director sized (its size over the curve's, within x.6-x3)
  const grown = h.dir?.last?.curve > 0 ? Math.max(.6, Math.min(3, h.dir.last.n / h.dir.last.curve)) : 1;
  const budget = BLIGHT_MODES.purge.retaliation * grown;
  const roster = mireRoster(Math.max(1, h.wave), planPlayers(game, h), difficultyOf(h.diff).budget * budget);
  const src = spawnSources(game, h);
  const size = 2;
  for (let g = 0; g * size < roster.length; g++) {
    const s = src[g % src.length];
    h.groups.push({ at: r2(time + 2 + g * 1.5), kind: 'hive', hive: s.hive || 0, x: s.x, z: s.z, lane: g % 3, ln: s.ln ?? -1, team: -1, units: roster.slice(g * size, (g + 1) * size) });
  }
  for (const c of livePlayers(game)) tideNotify(game, c.id, 'The other hives shriek. Retaliation is coming.', { kind: 'warning', level: 'major', title: 'Retaliation' });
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

/** Purge: the Heart's shield (it takes only `shield` of the damage while any hive lives) and its last surges. */
function heartStep(game, h) {
  if (!h.heart) return;
  const u = game.units.get(h.heart);
  if (!u || u.hp <= 0) return;
  if (u.hp < h.heartPrev && hiveCount(h) > 0) u.hp = r2(h.heartPrev - (h.heartPrev - u.hp) * (CREATURES.blight_heart.shield ?? BLIGHT_MODES.purge.heartShield));
  h.heartPrev = u.hp;
  // at half and a quarter health the Heart pours out a surge of the Mire (2026-12-19: was a Colossus)
  const stage = u.hp < u.maxHp * .25 ? 2 : u.hp < u.maxHp * .5 ? 1 : 0;
  if (stage > h.heartStage) {
    h.heartStage = stage;
    const ln = h.hives.find((v) => v.id === u.id)?.lane ?? -1;
    const at = r2(game.time + 1), n0 = h.worms.length;
    wormPlan(game, h, [{ x: u.x, z: u.z, team: -1 }], at);
    if (h.worms.length > n0) h.groups.push({ at, kind: 'hive', hive: u.id, x: u.x, z: u.z, boss: 1, lane: 0, ln, team: -1, units: [[MIRE_TYPE, wormMass()]], worm: h.worms[n0].id });
    for (const c of livePlayers(game)) tideNotify(game, c.id, 'The Heart convulses and spews out a worm of tar.', { kind: 'war', level: 'critical', title: 'The Heart bleeds' });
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
    // fb/mire (2026-12-28): pushback. Armed troops standing on a hive's rot hold it back: every ROT_PUSH.every seconds they
    // hold it the rot shrinks a hex (its growth clock is set back a step), and it grows back from there once they leave
    if (!v.heart && pushers(game, h, v) >= ROT_PUSH.units) {
      v.push = (v.push || 0) + 1;
      if (v.push >= ROT_PUSH.every && v.r > 0) {
        v.push = 0;
        v.born = r2(time - (v.r - 1 - HORDE.blightRadius.start) * HORDE.blightRadius.grow);   // the clock that reads one hex less now
        emit(game, { k: 'horde', o: 'recede', a: v.tile, b: v.tile, bx: r3(v.x), bz: r3(v.z), r: Math.max(0, v.r - 1), ty: 'push' });
        if (!h.pushTold) {
          h.pushTold = 1;
          for (const c of livePlayers(game)) tideNotify(game, c.id, 'Your troops are pushing back the rot round a hive. The tide runs faster on rot: hold the ground and it shrinks, leave and it grows back. Burn the hive to end it.', { kind: 'info', level: 'minor', title: 'Rot pushed back', tile: v.tile });
        }
      }
    } else v.push = 0;
    const r = Math.max(0, Math.min(maxR + (v.heart ? 2 : 0), HORDE.blightRadius.start + (v.heart ? 1 : 0) + Math.floor((time - v.born) / HORDE.blightRadius.grow)));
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
}

/** fb/mire: troops push a hive's rot back (hiveStep): this many armed ground units on it, for `every` seconds a hex. */
export const ROT_PUSH = { units: 2, every: 4 };
const PUSH_NEAR = [];
/** Armed player ground units standing on hive v's rot (within its radius, in world units, of the hive). */
function pushers(game, h, v) {
  const reach = (v.r + .5) * 1.73;
  const near = game.targets.query(v.x, v.z, reach, PUSH_NEAR);
  let n = 0;
  for (let i = 0; i < near.length; i++) {
    const u = near[i];
    if (!u.isUnit || u.hp <= 0 || u.inside || u.owner === h.civ) continue;
    const c = game.civs[u.owner], d = ACTION_UNITS[u.type];
    if (!c || c.horde || c.isRebel || !d || d.air || !d.weapon) continue;
    if (Math.hypot(dxBetween(v.x, u.x), u.z - v.z) <= reach) n++;
  }
  PUSH_NEAR.length = 0;
  return n;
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
  // an endless run that was relieved stays won when it falls at last
  if (!live.length && h.relieved) { finish(game, h, true, `Relieved on wave ${h.relieved}, overrun on wave ${h.wave}`); return true; }
  if (!live.length) { finish(game, h, false, `Overrun on wave ${h.wave}${h.final ? ` of ${h.final}` : ''}`); return true; }
  if (h.mode === 'purge' && !h.heart && !hiveCount(h) && h.wave > 0) { finish(game, h, true, `${ENEMY_NAME} purged on wave ${h.wave}`); return true; }
  return true;
}

/** The run's result for the end screen and best-score tables. */
export function summary(game) {
  const h = game.horde;
  return { wave: h.wave, score: h.stats.score, seconds: Math.round((h.stats.endedAt ?? game.time) - h.startedAt), killed: h.stats.killed, kills: { ...h.stats.kills },
    hives: h.stats.hivesBurned, risen: h.stats.risen, lost: h.stats.lost, peak: h.stats.peak, cleared: h.stats.cleared, bosses: h.stats.bosses, supplies: h.stats.supplies,
    map: game.mapId, players: players(game).length, mode: h.endless ? 'endless' : h.mode, diff: h.diff, final: h.final || 0, won: !!h.outcome?.won, how: h.outcome?.how || '',
    relieved: h.relieved || 0 };
}

// ------------------------------------------------------------------ wire

/**
 * The horde block of a viewer snapshot ('horde'): wave counter and phase, countdown, creatures left, score, mode and
 * tier, hives with their corrupted-ground radius, threat clusters (where the creatures are massing: the HUD's edge
 * arrows and minimap pings), tunnelling warnings, per-mode objectives, the Mire's field, and once a second (econ) the
 * run's statistics. Built once per tick and shared by every viewer (it does not depend on the viewer).
 */
export function hordeWire(game, econ, full = false) {
  const h = game.horde;
  if (!h) return undefined;
  const base = wireOf(game, h, econ, full);
  // the Mire: a viewer that joins gets the whole field as the others hold it (mire.js mireKeyframe)
  return full ? { ...base, mk: mireKeyframe(game, h) } : base;
}

function wireOf(game, h, econ, full) {
  if (h.wireTick === game.tickN && h.wire && (h.wireEcon || !econ)) return econ || !h.wireEcon ? h.wire : stripEcon(h);
  const time = game.time;
  // bodies: still to come in the wave's groups, waiting in the reserve (due but held by the live budget), on the field
  let left = 0, reserve = 0;
  for (const g of h.groups) { const n = rosterBodies(g.units); left += n; if (g.at <= time + 1.01) reserve += n; }
  left += Math.round(mireTotal(h)) + wormsLeft(h);
  const threats = mireThreats(h, []);
  const hives = h.hives.map((v) => { const u = game.units.get(v.id); return [v.id, v.x, v.z, v.r, u ? Math.round(u.hp / u.maxHp * 100) : 0, v.heart ? 1 : 0]; });
  for (const g of h.receding) hives.push([0, r2(TILE_X[g.tile]), r2(TILE_Z[g.tile]), g.r, 0, 2]);
  const warn = h.groups.filter((g) => g.kind === 'burrow' && g.warned).map((g) => [g.x, g.z]);
  const next = h.phase === 'wave' ? h.wave : h.wave + 1;
  const out = { w: h.wave, ph: PHASES.indexOf(h.phase), t: h.phase === 'wave' ? Math.round(time - h.waveStart) : Math.max(0, Math.ceil(h.phaseEnd - time)),
    left, live: h.count, pk: h.packs, rs: reserve, cap: h.cap, total: h.waveTotal, lvl: r2(level(game, h)), sc: h.stats.score, st: Math.round((h.stats.endedAt ?? time) - h.startedAt),
    boss: isSurge(next) || (h.final && next >= h.final) ? 1 : 0, hv: hives, th: threats, bw: warn.length ? warn : undefined,
    md: MODE_INDEX[h.mode] ?? 0, df: DIFF_INDEX[h.diff] ?? 1 };
  if (h.final) out.wv = h.final;
  // blightcore: the director's next wave (creatures, between waves), an endless run and the wave it was relieved on
  if (h.phase !== 'wave' && h.dir?.nx) out.nx = h.dir.nx;
  if (h.endless) out.en = 1;
  if (h.night) out.nt = 1;   // blightatmo: the next wave (between waves) or this one comes after dark
  // mire2: the mutations [this wave's, the next wave's, the standing modifier] (bits: mireMutations.MUTATIONS order),
  // the digging delvers (mireStrains.strainsWire) and the flank's lane this wave (99: off a lane)
  if (h.mc || h.mu || h.mod) out.mu = [h.mc | 0, h.mu | 0, h.mod | 0];
  { const sd = strainsWire(game, h); if (sd) out.sd = sd; }
  if (h.phase === 'wave' && h.fk >= 0 && h.fkTold) out.fk = h.fk;
  // blightally: the open breather rewards (every seat's; the client shows its own): hordeRewards.rewardsWire
  { const rw = rewardsWire(h); if (rw) out.rw = rw; }
  if (h.relieved) out.rv = h.relieved;
  // Survival's relief wave: seconds until the relief column arrives
  if (h.phase === 'wave' && h.mode === 'survival' && h.final && h.wave >= h.final) out.rl = Math.max(0, Math.ceil(h.waveStart + h.waveLimit - time));
  // the Mire's field (mire.js mireWire: a delta every second round, a keyframe every 4 s; never built for a joining
  // viewer's own snapshot, which would advance the sequence past the other viewers)
  if (!full) { const mf = mireWire(game, h); if (mf) out.mf = mf; }
  if (econ) out.mfc = mireConstants();
  { const wm = wormWire(game, h); if (wm) out.wm = wm; }   // the worms (mireWorm.js wormWire)
  { const sp = spireWire(game, h); if (sp) out.sp = sp; }   // Spore Spires (mireSpires.js spireWire)
  { const mv = movesWire(game, h); if (mv) out.mv = mv; }   // the Mire's moves (mireMoves.js movesWire)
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
