import { LEGACY_RULESET, actionRules, nativeRules, normalizeNativeCiv } from './rulesets.js';
// Full match serialization: everything needed to resume a match bit-for-bit (including the RNG),
// so live games survive deploys, restarts and crashes, and replays can be verified.
import { Game } from './game.js';
import { ActionGame } from './actionGame.js';
import { migrateProduction, orderOf } from './actionProduction.js';
import { setLevel } from './actionBases.js';
import { markDenseForest } from './actionMap.js';
import { ACTION_BUILDINGS, ACTION_UNITS, ACTION_UPGRADES, REMOVED_BUILDINGS, REMOVED_PERIMETER_LEVELS, REMOVED_UPGRADES } from './actionDefinitions.js';
import { WRAP } from './hex.js';
import { BUILDINGS, TECHS, POLICIES, T } from './constants.js';
import { AI } from './ai.js';
import { RebelAI } from './rebels.js';
import { getNextArmyId, setNextArmyId } from './armies.js';
import { serializeBattlefield, restoreBattlefield } from './battlefield.js';
import { serializeFieldworks, restoreFieldworks } from './fieldworks.js';
import { battleBacklog } from './battles.js';
import { restoreHorde, serializeHorde } from './horde.js';
import { restoreMapEvents, serializeMapEvents } from './mapEvents.js';   // Round 4 map events
import { restoreBuilding, restoreUnit } from './unitShape.js';
import { migrateSupplyTrucks } from './repairDrones.js';
import { placeRocks } from './staticObstacles.js';   // fb/citywalls
import { setMods, stampEngineer, stampUnit, ugLevel, upgradeMods } from './actionUnitUpgrades.js';   // fb/upgrade1 save migration

const WORLD_ARRAYS = ['elev', 'stab', 'moist', 'temp', 'rate', 'stress', 'plate', 'terr', 'res', 'river', 'lake', 'flowDir', 'flow', 'road', 'soil', 'lava', 'ash', 'drought', 'owner', 'ver'];
const CIV_ARRAYS = ['explored', 'lastOwner', 'visible', 'detect', 'supply', 'airSupply'];
const TRANSIENT = new Set(['ai', 'knownStab', 'visKey', 'connected', 'token', 'evSeq', 'readinessCache', 'importUsedNext']);

const b64 = (ta) => Buffer.from(ta.buffer, ta.byteOffset, ta.byteLength).toString('base64');
function fromB64(str, Ctor) { const buf = Buffer.from(str, 'base64'); const out = new Ctor(buf.byteLength / Ctor.BYTES_PER_ELEMENT); new Uint8Array(out.buffer).set(buf); return out; }
const mapOut = (m) => (m ? [...m.entries()] : []);

export function serializeGame(g) {
  const w = g.world;
  const world = { arrays: {}, wiped: [...w.wiped], dirty: w.dirty.size > 0 ? 1 : 0, volcanoes: w.volcanoes, riftTiles: w.riftTiles, faultTiles: w.faultTiles, starts: w.starts, stab0: w.stab0 ? b64(w.stab0) : null };
  for (const k of WORLD_ARRAYS) world.arrays[k] = b64(w[k]);
  if (w.dense) world.arrays.dense = b64(w.dense);   // §30 dense forest (action ruleset)
  const civs = g.civs.map((c) => {
    const o = {};
    for (const [k, v] of Object.entries(c)) {
      if (v instanceof Uint8Array || v instanceof Int8Array || v instanceof Uint16Array || TRANSIENT.has(k)) continue;
      if (v instanceof Set) o[k] = { $set: [...v] };
      else if (v instanceof Map) o[k] = { $map: [...v.entries()] };
      else o[k] = v;
    }
    o.$arrays = {}; for (const k of CIV_ARRAYS) o.$arrays[k] = b64(c[k]);
    if (c.ai) {
      const a = c.ai;
      o.$ai = c.isRebel ? { kind: 'rebel', nextCamp: a.nextCamp, nextSpawn: a.nextSpawn, raid: a.raid } : { kind: 'ai', campaign: a.campaign, lastTrade: a.lastTrade, colonists: mapOut(a.colonists), mil: a.mil.serialize(), econ: a.econ ? a.econ.serialize() : null, brain: a.brain ? a.brain.serialize() : null };
    }
    o.$token = c.token;
    o.armies = { $map: [...(c.armies || new Map()).entries()] };
    if (c.colonistGoals) o.colonistGoals = { $map: [...c.colonistGoals.entries()] };
    return o;
  });
  const diplo = [];
  for (let a = 0; a < g.civs.length; a++) for (let b = a + 1; b < g.civs.length; b++) diplo.push([a, b, g.diplomacy.m[a][b]]);
  return {
    v: actionRules(g) ? 5 : 3, ruleset: g.ruleset, id: g.id, seed: g.seed, size: w.elev.length, time: g.time, tickN: g.tickN, nextId: g.nextId, rng: g.rng.getState(), cityNameIdx: g.cityNameIdx,
    ...(actionRules(g) ? { action: { sites: g.sites, objective: g.scenario, teamSize: g.teamSize, map: g.mapId, tutorial: g.tutorial,
      tutorialSite: g.tutorialSite, teamHold: g.teamHold, engagements: mapOut(g.engagements), reports: g.reports,
      // ffapace (2026-12-23, lateFronts.js): the coalition against a runaway leader
      coalition: g.coalition || null, coalitionEnded: g.coalitionEnded ?? null,
      materialCaches: mapOut(g.materialCaches), energyCacheAt: g.energyCacheAt ?? null,
      // Ticket 4: the match rules and a custom map's generation options (matchRules.js, sketchMaps.js)
      ...(g.rules && { rules: g.rules }), ...(g.mapGen && { mapGen: g.mapGen }), ...(g.look && { look: g.look }), roadProjects: g.roadProjects, armyLimit: g.armyLimit,
      territoryDirty: !!g.territoryDirty, groupJobs: g.groupJobs || [], nextGroupJob: g.nextGroupJob || 0,
      // Round 6 (adaptive tick rate, stepRate.js): the 2-tick steps taken so far (absent while every step was one tick)
      stepLog: g.stepLog?.length ? g.stepLog : undefined,
      burns: g.burns?.length ? g.burns : undefined,   // fb/turrets: burning infantry (flames.setAlight)
      starShells: g.starShells?.length ? g.starShells : undefined,   // fb/upgrade1: star shells still alight (actionUnitUpgrades.shellBurst)
      // Pass 3: convoy pace (actionOrders.unitMotion) reads last tick's lead distance; unsaved, a restored match drove
      // its convoys at a different speed on the first tick and diverged from the uninterrupted one (Infinity -> null)
      convoys: [...(g.convoys || new Map())].map(([id, c]) => [id, Number.isFinite(c.lead) ? c.lead : null, Number.isFinite(c.next) ? c.next : null, c.tick]),
      // Pass 3: units compare a path's u.navVer with the navigation's terrain version (stuck ladder: replan a path planned
      // before a terrain change); the counter restarted on restore, so every moving unit replanned at its first stall check
      navTerrainVersion: g.nav?.terrainVersion ?? 0, nextConvoy: g.nextConvoy || 0,
      rocks: g.rocks || [],   // fb/citywalls: the large rocks (staticObstacles.js)
      // Scale Phase 3: the recent terrain changes (nav.pathTouched decides stuck-ladder replans from them)
      navChanges: g.nav?.changeLog || [],
      // BLIGHT survival mode (horde.js): waves, pending spawns, risings, hives, statistics and the shared flow fields
      ...(g.horde ? { horde: serializeHorde(g) } : {}),
      // Round 4 (2026-12-22): map events (schedule, generator, running events; a live flood's hexes)
      mapEvents: serializeMapEvents(g),
      // fb/matchreport (2026-12-22): the end-of-match report's record (matchReport.js; never read by the simulation)
      ...(g.matchReport ? { matchReport: g.matchReport } : {}) } } : {}),
    over: g.over, winner: g.winner, log: g.log.slice(-60), navVersion: g.navVersion, nextArmyId: getNextArmyId(),
    // v2: wrapped topology and world style
    wrap: WRAP, worldStyle: g.worldStyle, style: g.world.style,
    slots: g.slotsDef, world, roads: { ...g.roads.serialize(), traffic: mapOut(g.roads.traffic) },
    fieldworks: serializeFieldworks(g), logistics: { caches: [...(g.caches || new Map())], seq: g.convoySeq || 0 },
    formations: { list: [...(g.formations || new Map()).values()], nextId: g.nextFormationId || 0 },
    weather: g.weather ? g.weather.serialize() : null,
    combat: { projectiles: [...g.projectiles.values()], pending: [...g.pending.entries()], eventSeq: g.eventSeq, battlefield: serializeBattlefield(g), missiles: g.missiles || [], fallout: [...(g.fallout || new Map())], missileSeq: g.missileSeq || 1, battles: g.battles || [], nextBattle: g.nextBattle || 1, battleSeq: g.battleSeq || 0, battleBacklog: battleBacklog(g),
      // fb/matchreport: the counter markers' limits (matchReport.counterMark), so a restored match emits the same events
      ...(g.cxSeen ? { cx: [g.cxSec ?? null, g.cxLeft ?? null, [...g.cxSeen]] } : {}) },
    units: [...g.units.values()], buildings: [...g.buildings.values()], cities: [...g.cities.values()], ruins: mapOut(g.ruins),
    civs, diplomacy: { pairs: diplo, nextProposal: g.diplomacy.nextProposal },
  };
}

const revive = (v) => (v && typeof v === 'object' && !Array.isArray(v) ? (v.$set ? new Set(v.$set) : v.$map ? new Map(v.$map) : v) : v);

export function restoreGame(data) {
  const savedWrap = data.wrap === undefined ? false : !!data.wrap;
  if (savedWrap !== WRAP) throw new Error(`snapshot topology (${savedWrap ? 'wrapped' : 'bounded'}) does not match this worker`);
  const action = actionRules(data);
  if (data.ruleset === 'action-v1') throw new Error('This save uses the earlier action-v1 economy. Ring cities require a new action-v2 match; the save has not been converted.');
  if (action && (data.v !== 5 || !Array.isArray(data.action?.sites) || data.action.sites.some((s) => s.slots && (s.ringVersion !== 1 || s.slots.length !== 8))))
    throw new Error('Unsupported ring-city RTS save format.');
  const Simulation = action ? ActionGame : Game;
  const g = new Simulation({ ...data.action, id: data.id, seed: data.seed, slots: data.slots, ruleset: data.ruleset || LEGACY_RULESET,
    restore: true, rebels: data.civs.some((c) => c.isRebel), style: data.style || data.worldStyle || null });
  g.worldStyle = data.worldStyle ?? null;
  const w = g.world;
  if (w.elev.length !== data.size) throw new Error(`snapshot map size ${data.size} does not match this worker (${w.elev.length})`);
  for (const k of WORLD_ARRAYS) w[k] = fromB64(data.world.arrays[k], w[k].constructor);
  // fb/cleanup (2026-12-22): desert terrain is retired (world.classify makes none); an older save's desert is dry plains now
  for (let i = 0; i < w.terr.length; i++) if (w.terr[i] === T.DESERT) w.terr[i] = T.PLAINS;
  Object.assign(w, { volcanoes: data.world.volcanoes, riftTiles: data.world.riftTiles, faultTiles: data.world.faultTiles, starts: data.world.starts });
  if (data.world.stab0) w.stab0 = fromB64(data.world.stab0, Float32Array);
  w.dirty.clear(); w.wiped.clear(); if (data.world.dirty) w.dirty.add(-1); for (const t of data.world.wiped || []) w.wiped.add(t);
  Object.assign(g, { time: data.time, tickN: data.tickN, nextId: data.nextId, cityNameIdx: data.cityNameIdx, over: data.over, winner: data.winner, log: data.log, navVersion: data.navVersion });
  g.rng.setState(data.rng);
  setNextArmyId(Math.max(getNextArmyId(), data.nextArmyId || 1));
  g.roads.load(data.roads); g.roads.traffic = new Map(data.roads.traffic || []);
  // Scale Phase 3: units made by makeUnit go back onto the shared hidden class, in the same key order (unitShape.js)
  // unit types that have left the game are dropped (the old Blight roster, 2026-12-19: restoreHorde pours them into the Mire)
  // 2026-12-23: a Support Truck is kept here and becomes a Repair Drone Team below (repairDrones.migrateSupplyTrucks)
  g.units = new Map(data.units.filter((u) => !action || ACTION_UNITS[u.type] || u.type === 'supply_truck').map((u) => [u.id, restoreUnit(u)]));
  // buildings whose type has since left the game (seismic stations, stabilizers) are dropped; an action-mode one listed
  // in REMOVED_BUILDINGS (the Armory, 2026-11-20) is refunded below, once the civs are restored
  const retired = action ? data.buildings.filter((b) => Object.hasOwn(REMOVED_BUILDINGS, b.type)) : [];
  g.buildings = new Map(data.buildings.filter((b) => (action ? ACTION_BUILDINGS : BUILDINGS)[b.type]).map((b) => [b.id, restoreBuilding(b)]));
  if (action) migrateSupplyTrucks(g);   // 2026-12-23: Support Trucks (units, upgrade levels, queues) -> Repair Drone Teams
  g.cities = new Map(data.cities.map((c) => [c.id, { ...c, freight: c.capital ? Infinity : c.freight ?? 0 }]));
  // players' cities run themselves by default now: an older save's untouched advisor becomes autonomous
  for (const c of g.cities.values()) { const gv = c.governor, civ = data.civs[c.owner]; if (gv && civ && civ.human && !gv.chosen && (gv.level === 'advisor' || !gv.level)) { gv.level = 'autonomous'; gv.enabled = true; } }
  g.ruins = new Map(data.ruins);
  const cb = data.combat || {};
  g.projectiles = new Map((cb.projectiles || []).map((p) => [p.id, p])); g.pending = new Map(cb.pending || []);
  g.eventSeq = cb.eventSeq || 0; g.events = [];
  restoreBattlefield(g, cb.battlefield);
  if (g.weather) { g.weather.climate(); if (data.weather) g.weather.load(data.weather); }
  g.missiles = cb.missiles || []; g.fallout = new Map(cb.fallout || []); g.missileSeq = cb.missileSeq || 1;
  g.battles = cb.battles || []; g.nextBattle = cb.nextBattle || 1; g.battleSeq = cb.battleSeq ?? g.eventSeq; g.battleBacklog = cb.battleBacklog || [];
  if (cb.cx) { g.cxSec = cb.cx[0] ?? undefined; g.cxLeft = cb.cx[1] ?? undefined; g.cxSeen = new Map(cb.cx[2] || []); }   // fb/matchreport
  restoreFieldworks(g, data.fieldworks);
  g.caches = new Map(data.logistics?.caches || []); g.convoySeq = data.logistics?.seq || 0;
  g.formations = new Map((data.formations?.list || []).map((f) => [f.id, f])); g.nextFormationId = data.formations?.nextId || 0;
  g.tileB.fill(-1); for (const b of g.buildings.values()) g.tileB[b.tile] = b.id;
  data.civs.forEach((o, i) => {
    const c = g.civs[i];
    for (const [k, v] of Object.entries(o)) { if (k.startsWith('$')) continue; c[k] = revive(v); }
    for (const k of CIV_ARRAYS) c[k] = fromB64(o.$arrays[k], c[k].constructor);
    // 2026-12-19 (the user's decision): every AI is the Adaptive AI. A save's old difficulty (easy .. brutal) or legacy
    // profile loads as Adaptive, with no economic multipliers (constants.aiProfile)
    if (c.isAI && !c.isRebel) { c.difficulty = 'adaptive'; c.diffProfile = 'v2'; }
    // technologies and policies that have since left the game are forgotten; a removed upgrade the save owned (the
    // troop upgrades 2026-11-19, the Armory's Improved Logistics and Networked Command 2026-11-20) is refunded in full
    if (action && c.techs instanceof Set) for (const t of c.techs) if (Object.hasOwn(REMOVED_UPGRADES, t)) refundUpgrade(c, t);
    if (c.techs instanceof Set) for (const t of [...c.techs]) if (!(action ? ACTION_UPGRADES : TECHS)[t]) c.techs.delete(t);
    if (c.policies instanceof Set) for (const t of [...c.policies]) if (!POLICIES[t]) c.policies.delete(t);
    if (Array.isArray(c.queue)) c.queue = c.queue.filter((t) => TECHS[t]);
    if (c.researching && !TECHS[c.researching]) c.researching = null;
    // saves from before per-technology progress: keep the active project's progress
    if (!c.techProgress) c.techProgress = {};
    if (c.researching && c.progress > 0 && c.techProgress[c.researching] == null) c.techProgress[c.researching] = c.progress;
    c.ruleset = g.ruleset; if (nativeRules(g)) normalizeNativeCiv(c);
    c.knownVer.fill(0); c.knownOwner.fill(-2); c.visKey = ''; c.knownStab = false; c.connected = false; c.token = o.$token || null;
    if (o.$ai) {
      if (o.$ai.kind === 'rebel') { c.ai = new RebelAI(g, c); Object.assign(c.ai, { nextCamp: o.$ai.nextCamp, nextSpawn: o.$ai.nextSpawn, raid: o.$ai.raid }); }
      else { c.ai = new AI(g, c); Object.assign(c.ai, { campaign: o.$ai.campaign, lastTrade: o.$ai.lastTrade, colonists: new Map(o.$ai.colonists) }); c.ai.mil.load(o.$ai.mil); if (o.$ai.brain) c.ai.brain.load(o.$ai.brain); if (c.ai.econ && o.$ai.econ) c.ai.econ.load(o.$ai.econ); }
    }
  });
  for (const [a, b, r] of data.diplomacy.pairs) { g.diplomacy.m[a][b] = r; g.diplomacy.m[b][a] = r; }
  g.diplomacy.nextProposal = data.diplomacy.nextProposal;
  if (action) {
    g.setSites(data.action.sites);
    // §30 dense forest: saved since 2026-11-18; an older save derives it from its (possibly cleared) terrain
    if (data.world.arrays.dense) { w.dense = fromB64(data.world.arrays.dense, Uint8Array); g.nav.invalidate(); } else markDenseForest(g);
    g.rebuildBuildingIndex();
    // fb/citywalls: the large rocks as placed at the match's start (an older save places them on its terrain now); the
    // wall index and the static obstacles are rebuilt from the restored buildings and sites
    g.burns = data.action.burns?.length ? data.action.burns : undefined;   // fb/turrets
    g.starShells = data.action.starShells?.length ? data.action.starShells : undefined;   // fb/upgrade1
    g.rocks = data.action.rocks || placeRocks(g); g.staticObs = null; g.wallIx = null; g.wallsVer = (g.wallsVer || 0) + 1; g.nav.invalidate();
    migrateProduction(g);   // W1: pre-scheduler saves carry one FIFO `queue` per building
    // 2026-11-19: a removed troop upgrade in progress is abandoned and its cost (paid up front) refunded
    for (const b of g.buildings.values())
      if (b.project?.kind === 'upgrade' && Object.hasOwn(REMOVED_UPGRADES, b.project.key)) {
        if (g.civs[b.owner]) refundUpgrade(g.civs[b.owner], b.project.key);
        b.project = null;
      }
    retireBuildings(g, retired);
    migrateBaseMenu(g);   // 2026-11-20 base menu rework (BASE_MENU_REWORK.md §9)
    g.materialCaches = new Map(data.action.materialCaches || []);
    // energy caches (2026-11-19): the spawn schedule; a save from before them starts it at its first step
    if (data.action.energyCacheAt != null) g.energyCacheAt = data.action.energyCacheAt;
    g.roadProjects = data.action.roadProjects || [];
    for (const civ of g.civs) civ.cacheIntel ??= new Map();
    g.tutorialSite = data.action.tutorialSite || 0;
    g.teamHold = data.action.teamHold;
    g.coalition = data.action.coalition || null; if (data.action.coalitionEnded != null) g.coalitionEnded = data.action.coalitionEnded;   // ffapace
    g.engagements = new Map(data.action.engagements || []);
    g.reports = data.action.reports || [];
    // (0.8.1: the decisive-domination countdown is gone; an older save's is ignored)
    g.territoryDirty = !!data.action.territoryDirty;
    g.groupJobs = data.action.groupJobs || []; g.nextGroupJob = data.action.nextGroupJob || 0;
    g.stepLog = data.action.stepLog ? data.action.stepLog.map((r) => [r[0], r[1]]) : undefined;   // Round 6 (stepRate.js)   // Pass 3 (actionOrders.groupRouteStep)
    g.nextConvoy = data.action.nextConvoy || 0;   // Pass 3: convoy ids continue (moveGroup), as in the uninterrupted match
    if (data.action.convoys) g.convoys = new Map(data.action.convoys.map(([id, lead, next, tick]) => [id, { lead: lead ?? Infinity, next: next ?? Infinity, tick }]));
    // fb/upgrade1 (2026-12-28): one upgrade per unit. An older save's levels (R49: b.ug[unit] = [four lines], or a single
    // number) become the one upgrade when any level was bought (ugLevel); the Flame Squad (deleted by R47) becomes a rifle
    // squad with Flamethrowers; every unit is restamped from its building (older mods no longer match the upgrades)
    for (const b of g.buildings.values()) if (b.ug) for (const k of Object.keys(b.ug)) b.ug[k] = ugLevel(b, k);
    for (const b of g.buildings.values()) if (b.upg) { b.upg.level = b.upg.kind === 'unit' || b.upg.kind === 'engineer' ? 1 : b.upg.level; b.upg.line = undefined; }
    for (const u of g.units.values()) {
      if (u.type === 'flame_squad') { u.type = 'rifle_squad'; setMods(u, upgradeMods(ACTION_UNITS.rifle_squad)); continue; }
      const src = u.src ? g.buildings.get(u.src) : null;
      if (u.auto && u.type === 'engineer') stampEngineer(g, u, g.siteById?.get(u.home));
      else if (src && src.owner === u.owner) stampUnit(g, u, src);   // fb/readable: a unit that changed hands keeps its kit
      else if (u.mods?.mech) setMods(u, null);
    }
    // 2026-11-18 unit rebalance: a unit whose type changed its health (infantry squads lost HP per man; exo_infantry
    // became an Infantry Fighting Vehicle) keeps its health fraction at the new maximum. The former exo squad also takes
    // the vehicle's footprint, drops its squad-only state (suppression, armour plates) and leaves any garrison.
    for (const u of g.units.values()) {
      const d = ACTION_UNITS[u.type];
      // Ticket 4: the match's unit health multiplier is part of every unit's maximum (actionGame.spawn)
      const health = g.rules?.unitHealth ?? 1, base = d ? (health === 1 ? d.hp : Math.max(1, Math.round(d.hp * health))) : 0;
      const max = d ? base * (u.mods?.hp || 1) : 0;   // an upgraded unit's own maximum (actionUnitUpgrades.setMods)
      // (Blight creatures carry their own wave-scaled health and packs their bodies' sum: never rescaled, 2026-12-14)
      if (!d || d.air || d.cat === 'horde' || !(u.maxHp > 0) || Math.abs(u.maxHp - max) < 1e-6) continue;
      u.hp = u.hp > 0 ? Math.max(1, Math.round(u.hp / u.maxHp * max * 1000) / 1000) : 0;
      u.maxHp = max;
      if (!d.men) {
        u.radius = d.radius; u.supp = undefined; u.suppAt = undefined; if (u.plates !== undefined) delete u.plates;   // undefined: keeps the shared class
        if (u.inside) {
          const b = g.buildings.get(u.inside);
          if (b?.garrison) b.garrison = b.garrison.filter((id) => id !== u.id);
          u.inside = 0;
        }
      }
    }
    for (const u of g.units.values()) {
      if (u.inside) continue;   // W4: garrisoned squads stay out of the movement and target indexes
      if (!ACTION_UNITS[u.type].air) g.movers.add(u);
      g.targets.add(u);
    }
    for (const b of g.buildings.values()) g.targets.add(b);
    if (data.action.navTerrainVersion != null) g.nav.terrainVersion = data.action.navTerrainVersion;
    if (Array.isArray(data.action.navChanges)) g.nav.changeLog = data.action.navChanges;
    if (data.action.horde) restoreHorde(g, data.action.horde, data.units);
    restoreMapEvents(g, data.action.mapEvents);
    migrateRazedBases(g);
    if (data.action.matchReport) g.matchReport = data.action.matchReport;   // fb/matchreport (matchReport.js)
  } else g.rebuildTileUnits();
  return g;
}

/**
 * 2026-12-23 destroyed bases, for a save from before them: a ring base that once had a headquarters (everEstablished)
 * and has none now (no 'town' building on the site) fell in the war, so it is marked razed and the ruin on its centre
 * tile becomes the wrecked headquarters ('base') in place of the generated city ruin. Neutral cities never settled
 * keep their ruins. Deterministic: site order.
 */
function migrateRazedBases(g) {
  if (!Array.isArray(g.sites)) return;
  const held = new Set();
  for (const b of g.buildings.values()) if (b.type === 'town') held.add(b.site);
  for (const s of g.sites) {
    if (!s.slots || !s.everEstablished || s.razedAt != null || held.has(s.id)) continue;
    s.razedAt = g.time || 0;
    s.razedTier = Math.max(1, Math.min(3, s.visualTier || 1));
    const r = g.ruins.get(s.tile);
    if (r && r.type === s.ruin) r.type = 'base';
  }
}

/**
 * 2026-11-20: a building whose type has left the game (actionDefinitions REMOVED_BUILDINGS: the Armory) was dropped
 * from the save above; its owner gets its full cost back (construction is paid when ordered, so a site still under
 * construction too), plus any removed upgrade it was researching. Ruins, lot history and fog-of-war memory of the
 * type are forgotten so no client is sent a building type it no longer knows. Deterministic: save order.
 */
function retireBuildings(g, retired) {
  for (const b of retired) {
    const civ = g.civs[b.owner];
    if (!civ?.res) continue;
    const gone = REMOVED_BUILDINGS[b.type];
    // fb/turrets: a perimeter sandbag position was part of the City perimeter purchase: its share of that price
    for (const [k, v] of Object.entries(b.perimeterSlot && gone.perimeter || gone.cost)) civ.res[k] = (civ.res[k] || 0) + v;
    // fb/nooutpost: the tiers it had been raised to (and one being raised) are refunded with it
    for (let i = 0; i < (gone.levels?.length || 0); i++) if ((b.level || 1) > i + 1 || i + 1 === (b.level || 1) && b.project?.kind === 'level')
      for (const [k, v] of Object.entries(gone.levels[i])) civ.res[k] = (civ.res[k] || 0) + v;
    if (b.project?.kind === 'upgrade' && Object.hasOwn(REMOVED_UPGRADES, b.project.key)) refundUpgrade(civ, b.project.key);
  }
  // (a type whose ruin art other things share, keepRuins: the Outposts' 'fort', keeps its ruins and memories)
  const gone = (type) => Object.hasOwn(REMOVED_BUILDINGS, type) && !REMOVED_BUILDINGS[type].keepRuins;
  for (const [tile, r] of [...g.ruins]) if (gone(r.type)) g.ruins.delete(tile);
  for (const s of g.sites) if (s.history) for (const [slot, h] of Object.entries(s.history)) if (gone(h?.type)) delete s.history[slot];
  for (const civ of g.civs) {
    if (civ.ruinIntel instanceof Map) for (const [tile, type] of [...civ.ruinIntel]) if (gone(type)) civ.ruinIntel.delete(tile);
    if (civ.siteIntel instanceof Map) for (const wire of civ.siteIntel.values()) for (const v of wire?.parcels || []) if (gone(v[8])) v[8] = null;
  }
}

/**
 * 2026-11-20 base menu rework (BASE_MENU_REWORK.md §9), for a save from before it:
 *  - a queue of a unit its building no longer trains (militia and scout buggies left the Barracks, the Support Truck
 *    the Vehicle Works, the Missile Battery Heavy Weapons) is dropped and what it had consumed refunded;
 *  - the old perimeter levels (site.defenseLevel 2-3, and one under way) are refunded and the pieces return to level 1
 *    (each perimeter turret now chooses a path);
 *  - every producing building gets its production order (b.order) from its queues.
 * The New Base under construction is refunded by retireBuildings (REMOVED_BUILDINGS). Deterministic: save order.
 */
function migrateBaseMenu(g) {
  const give = (owner, cost) => { const civ = g.civs[owner]; if (civ?.res) for (const [k, v] of Object.entries(cost || {})) civ.res[k] = (civ.res[k] || 0) + v; };
  for (const b of g.buildings.values()) {
    const trains = ACTION_BUILDINGS[b.type]?.trains || [];
    if (b.queues?.length) {
      for (const q of b.queues) if (!trains.includes(q.unit)) { give(b.owner, q.paid); q.count = 0; if (b.repeat === q.unit) b.repeat = null; }
      b.queues = b.queues.filter((q) => q.count > 0);
      b.order = null;
    }
    if (b.queues?.length) orderOf(b);
    if (b.project?.kind === 'defenses') { give(b.owner, REMOVED_PERIMETER_LEVELS[(b.project.level || 2) - 2]); b.project = null; }
    // 2026-12-19 (airwing): a unit type that has left the game (the Strike Drone Swarm) leaves no upgrade levels and no
    // research behind (its queues were refunded above: no building trains it)
    if (b.ug) for (const k of Object.keys(b.ug)) if (k !== 'engineer' && !ACTION_UNITS[k]) delete b.ug[k];
    if (b.upg?.kind === 'unit' && !ACTION_UNITS[b.upg.key]?.upgrade) b.upg = null;
  }
  for (const s of g.sites) {
    const level = s.defenseLevel || 1;
    if (level <= 1) continue;
    for (let l = 2; l <= level; l++) give(s.owner, REMOVED_PERIMETER_LEVELS[l - 2]);
    s.defenseLevel = 1;
    for (const b of g.buildings.values()) if (b.site === s.id && b.perimeterSlot && (b.level || 1) > 1 && !b.path) setLevel(b, 1);
  }
}

/** Gives a civ back what a removed upgrade cost (actionDefinitions REMOVED_UPGRADES). */
function refundUpgrade(civ, key) {
  if (!civ.res) return;
  for (const [k, v] of Object.entries(REMOVED_UPGRADES[key].cost)) civ.res[k] = (civ.res[k] || 0) + v;
}

// A compact fingerprint of the full state, for determinism tests.
export function stateHash(g) {
  const snap = serializeGame(g); delete snap.id; for (const c of snap.civs) delete c.$token;
  const s = JSON.stringify(snap, (k, v) => (typeof v === 'number' && !Number.isInteger(v) ? Math.round(v * 1000) / 1000 : v));
  let h = 2166136261;
  for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619); }
  return (h >>> 0).toString(16);
}
