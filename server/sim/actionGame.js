import { Game } from './game.js';
import { DT, N, T, W, H } from './constants.js';
import { ACTION_RULESET } from './rulesets.js';
import { disk, diskOffsets, idx, inBounds, NB, qOf, rOf } from './hex.js';
import { Scheduler } from './scheduler.js';
import { addCrater, addRubble, addSmoke, battlefieldSnapshot, battlefieldStep, clearRubble, rememberBattlefield, RUBBLE_KIND, smokeAt } from './battlefield.js';
import { bridgesFor } from './bridges.js';
import { stageRoads } from './devRoadScenario.js';   // roads art 2026-12-13: dev 'roads' sandbox scenario (captures)
import { stagePolish } from './devPolishScenario.js';   // polish-2 2026-12-13: dev 'polish' / 'polish_<station>' sandbox scenarios (captures)
import { stageInfra } from './devInfraScenario.js';   // fb/infra: the 'fbinfra' capture staging
import { stageFeedback, stageMire, stageFx, stageMoves, stageClaim, stageReward, stageRef, stageRidge, stageVehicles, stageRuins, stageRazed, stageMapEvents, stageTurrets, stageArt, stageConstruct, stageCountryRoads, stageBridges, stageFlames } from './devFeedbackScenario.js';   // 2026-12-19 perf lane: dev 'fbshots' sandbox scenario (captures)
import { stageDefences } from './devDefencesScenario.js';   // fb/buildfeel 2026-12-28: every defence for the defence captures (SE_FB_DEFENCES=1)
import { stageRecap, stageReport } from './devReportScenario.js';   // fb/matchreport 2026-12-22: counter markers and the end-of-match report (captures)
import { stageReadable } from './devReadableScenario.js';   // fb/readable 2026-12-23: a big mixed fight for the unit icon captures   // fb/matchreport 2026-12-22: counter markers and the end-of-match report (captures)
import { actionDefinitions, ACTION_BUILDINGS, ACTION_UNITS, OUTPOST_TYPES } from './actionDefinitions.js';
import { ActionNavigation, centerOf, distance, dxBetween, footprintReach, MoverIndex, SpatialIndex, tileAt, TILE_X, TILE_Z, wrapX } from './actionNavigation.js';
import { TargetIndex } from './targetIndex.js';
import { baseStreets, buildActionMap, denseWire, markDenseForest } from './actionMap.js';
import { blightWildsWire } from './blightMaps.js';   // blightmaps (2026-12-29)
import { attackOrder, deployLine, moveGroup, ownedUnits, reachQuery, STANCES, stanceOf, stopUnit, unitMotion } from './actionOrders.js';
import { actionCombat, bombard, canEngage, damageActionTarget } from './actionCombat.js';
import { burnStep } from './flames.js';   // fb/turrets: burning infantry
import { slotWire } from './defenceSlots.js';   // fb/turrets: the empty defence slots in the site record
import { airWire, patrolCommand, returnToBase, airAttack, areaPatrol, airEscort } from './actionAir.js';
import {
  addFacility, advanceBase, armyCapacity, cancelTraining, connectSiteRoads, construct, constructDefense, cancelConstruction, cancelProject, demolish, establish, fortifyBase, headquarters, onRoad, slotTurret,
  missileCommand, openSlots, productionStep, repairFacility, startUpgrade, cancelUpgrade, train, trenchLine, trenchRoadMask, useAbility,
  cityAA, incomeStep, upgradeBuilding, upgradeDefenses, settlementCost,
  cancelProduction, clearQueue, pauseProduction, productionWire, setPriority, setRepeat, raiseBaseWalls,
} from './actionBases.js';
import { planActionAI } from './actionAI.js';
import { scaleWire } from './actionAIAdaptive.js';   // polishai (2026-12-28): the rival AI's catch-up boost for the HUD
import { collectOrder, fieldEconomyStep, roadBuild, seedMaterialCaches, visibleCaches } from './actionEconomy.js';
import { staffBase, terrainOrder } from './actionEngineers.js';
import { menOf } from './actionUpgrades.js';
// 2026-11-20 base menu rework (BASE_MENU_REWORK.md): per-building upgrades, their sight mechanics, outpost plots
import { behaviourBits } from './behaviour.js';
import { centreTurret, concealed, detectRadius, engineerUpgrade, kitBits, perimeterUpgrade, unitUpgrade, visionBonus, coversBase } from './actionUnitUpgrades.js';
import { engineerWire } from './actionEngineers.js';
import { emit } from './combat.js';
import { captureStep } from './actionCapture.js';
import { ejectAll, garrisonCommand, garrisonRally, garrisonStep, garrisonWire, leaveBuilding, ungarrisonCommand } from './actionGarrison.js';
import { voteWire } from './speedVote.js';
import { HORDE_OBJECTIVE, hordeOutcome, hordeStep, hordeWire, setupHorde } from './horde.js';   // BLIGHT survival mode (HORDE_MODE.md)
import { hordeHandover } from './hordeAllies.js';   // blightally: a fallen Blight teammate hands over
import { blightPick } from './hordeRewards.js';     // blightally: breather rewards (pick one of three)
import { applyUnitRules, normalizeRules, startResources } from './matchRules.js';   // Ticket 4: game creation settings
import { applyLook, forestLevelOf, mapStyleOf, parseLook, sketchGen } from './sketchMaps.js';
import { dayCycleOf } from './dayCycle.js';
import { makeUnit } from './unitShape.js';   // Scale Phase 3: one hidden class for every unit
import { razeWalls, rubbleWire, wallBreaches, wallRubble, wallTiles } from './cityWalls.js';   // fb/citywalls
import { placeRocks, rocksWire } from './staticObstacles.js';   // fb/citywalls: large rocks block the ground
import { stageWalls } from './devWallsScenario.js';   // fb/citywalls: the walls capture staging
import { stageRcPolish } from './devRcPolishScenario.js';   // rcpolish: the pre-release check's stagings (HQ roof SAM, the tide on the walls, site fog)
import { stageExit } from './devExitScenario.js';   // fb/unitexit: the unit exit, gate and tilt capture staging
import { stageAlly } from './devAllyScenario.js';   // fb/allybuild: the allies-building capture staging
import { stageBaseGround } from './devBaseGroundScenario.js';   // fb/baseground: the base ground capture staging
import { stageRubble } from './devRubbleScenario.js';   // fb/rubble: the destruction captures staging
import { stageBuildingFire } from './devBuildingFireScenario.js';   // fb/buildingfire: building and vehicle fire captures staging
import { stageBattleFx } from './devBattleFxScenario.js';   // fb/battlefx: the destruction and battle captures staging
import { stageArty } from './devArtyScenario.js';   // fb/jank: the artillery captures staging
import { stageUpgrades } from './devUpgradeScenario.js';   // fb/upgrade1: the upgrade captures staging
import { stageQa } from './devQaScenario.js';   // fb/qamove: the behavioural UI round staging
import { stageAir } from './devAirScenario.js';   // airctl: the air control capture staging
import { stageAirCombat } from './devAirCombatScenario.js';   // aircombat: the bombing run and AA missile captures
import { stageAirFlight } from './devAirFlightScenario.js';   // airflight: the dogfight, anti-air, gun-run and SAM captures
import { stageBombRun } from './devBombRunScenario.js';   // fb/bombchevron: a bomber's planned run beside a Tide gate lane
import { stageForestDrive } from './devForestDriveScenario.js';   // fb/forestdrive: heavy hulls in forest (captures)
import { stageInfantry } from './devInfantryScenario.js';   // fb/infantryanim: flinches, stances, foxholes and foot marks (captures)
import { stageCrater } from './devGroundFixScenario.js';   // fb/groundfix: tanks in craters by the base walls (captures)
import { SOA_K } from '../snapBinary.js';
import { recordStep } from './stepRate.js';   // Round 6: adaptive tick rate
import { captureFogBase, fogBaseOf } from './fogBase.js';   // 0.8.1 Halo Wars fog: the match-start map for never-seen ground
import { lateFields, mutableCounters } from './lateFields.js';   // round 5: one hidden class for the game, nav, civs   // Scale Phase 2, round 5: the snapshot thread's unit table layout
import { supplyStep } from './actionProduction.js';   // 2026-12-19: late-game supply growth (SUPPLY_GROWTH)
import { mapEventsStep, mevWire, setupMapEvents } from './mapEvents.js';   // Round 4 (2026-12-22): storms (floods and supply drops removed 2026-12-28)
import { mapEventsAI } from './actionAIEvents.js';   // ... and the AI's answers to them
import { counterLine, noteBattle, noteFall, reportStep, reportWire, tallyKill } from './matchReport.js';
import { attachReplay, replayRound } from './matchReplay.js';   // fb/cinecam: the recap's real footage   // fb/matchreport: counters you can see, the match report

const round = (n, f = 100) => Math.round(n * f) / f;
// Scale Phase 2, round 5: the game object's late fields (declared in the constructor: one hidden class all match)
const GAME_LATE = Object.freeze(['convoys', 'groupSpent', 'garrisonQueue', 'energyCacheAt', 'forestPending', 'forestCleared', 'forestNavDirty',
  'forestNavAt', 'impactHealAt', 'impactCount', 'territoryDirty', 'dominance', 'fogOld', 'fogRadii', 'visViewOf', 'visTeams', 'visState',
  'visSources', 'visPasses', 'obstacleLists', 'snapShare', 'tileScans', 'wpqCache', 'wireIndex', 'allSeen', 'snapStrings', 'snapPool',
  'snapVerify', 'soaViewers', 'flatViewers', 'observer', 'horde', 'speedVote', 'pendingSpeed', 'resumeSpeed', 'sandbox', 'sandboxReveal', 'adaptive',
  'navSpan', 'stepLog', 'fogBase', 'supplyStage', 'mapEvents', 'cxSeen', 'cxSec', 'cxLeft', 'matchReport', 'reportStaged',
  'rocks', 'staticObs', 'wallIx', 'wallsVer', 'rubbleStats', 'burns', 'wallOpened', 'starShells', 'replay']);   // fb/cinecam: matchReplay.js   // fb/citywalls; fb/rubble; fb/turrets (flames.setAlight)
// fb/rubble: what a structure leaves when it comes down (battlefield.js RUBBLE): kind by what it was built of
const RUBBLE_OF = { town: RUBBLE_KIND.concrete, barracks: RUBBLE_KIND.brick, depot: RUBBLE_KIND.concrete, motor_works: RUBBLE_KIND.steel,
  power_plant: RUBBLE_KIND.steel, heavy_weapons: RUBBLE_KIND.steel, missile_silo: RUBBLE_KIND.steel, aa_battery: RUBBLE_KIND.steel,
  barricade: RUBBLE_KIND.timber, sandbags: RUBBLE_KIND.timber, guard_post: RUBBLE_KIND.timber, city_turret: RUBBLE_KIND.timber, watchtower: RUBBLE_KIND.timber };
/** fb/rubble: the rubble apron a destroyed structure leaves round its plot (a wall piece: a heap in its gap). */
export function structureRubble(game, b) {
  const def = ACTION_BUILDINGS[b.type];
  if (!def || b.done === false && !(b.progress > .5)) return;
  if (b.wr !== undefined) { addRubble(game, b.tile, RUBBLE_KIND.wall, b.x, b.z, .24 + (b.wh || .2) * (b.wr || 3) * .35, .35, { yaw: b.wa || 0 }); return; }
  const r = b.radius || def.radius || .3, small = def.field && r < .3;
  addRubble(game, b.tile, RUBBLE_OF[b.type] ?? RUBBLE_KIND.concrete, b.x, b.z, small ? r * 1.1 + .04 : r * 1.05 + .06, small ? .4 : def.field ? .7 : 1, { yaw: b.yaw || 0 });
}
/** navStats with every counter the navigation and motion code keep (round 5: one hidden class; 0 reads as the old absent). */
export function newNavStats() {
  return mutableCounters({ fullInvalidate: 0, localInvalidate: 0, roadInvalidate: 0, terrainInvalidate: 0, corridorKept: 0, corridorDropped: 0,
    motionIdle: 0, motionSkip: 0, motionSteps: 0, motionSide: 0, motionBlocked: 0, flowBuilds: 0, flowNodes: 0, routeShared: 0,
    routeRetry: 0, cutOff: 0, routeDeferred: 0, routeRefused: 0, routeWaitTicks: 0, routeWaitMax: 0, routeAdmitted: 0, memoKept: 0,
    memoDropped: 0, routeSoft: 0, routeBadStep: 0, routeMemo: 0, slotMemo: 0, stuck: undefined, stuckLog: undefined });
}
const VALID_SCENARIOS = new Set(['domination', 'control', 'operation', HORDE_OBJECTIVE]);
// Starting resources (lobby / New Skirmish option startRes); 'standard' is the classic opening.
export const START_RES = { low: { materials: 300, energy: 50 }, standard: { materials: 500, energy: 100 }, high: { materials: 1500, energy: 500 }, max: { materials: 5000, energy: 2000 } };
const MAX_TEAMS = 12;
const QUEUES_AFTER_JOB = new Set(['move', 'capture', 'attack', 'deploy', 'collect']);   // fb/qamove: field orders a Shift-queue puts behind a waiting group route
const FOG_GENERATION = 8000;   // fogTiles cache: entries per generation (two generations kept)
let FOG_SCRATCH = new Int32Array(1024);   // fogTiles: one reusable buffer for a miss (copied out with slice)

// Scale Phase 2: a source's stamp on / off its team's tile counts (refreshVisibility). vt / dt: fogTiles arrays (dt null:
// a site without radar reveals but does not detect); tile: the source's own tile, which reveal() always sets.
function visPut(st, vt, tile, dt) {
  const v = st.v, vb = st.vb, on = st.on;
  for (let i = 0; i < vt.length; i++) { const t = vt[i]; if (v[t]++ === 0) { vb[t] = 1; on.push(t); } }
  const own = tile >= 0 && tile < N;
  if (own && v[tile]++ === 0) { vb[tile] = 1; on.push(tile); }
  if (!dt) return;
  const d = st.d, db = st.db;
  for (let i = 0; i < dt.length; i++) { const t = dt[i]; if (d[t]++ === 0) db[t] = 1; }
  if (own && d[tile]++ === 0) db[tile] = 1;
}
// Scale Phase 2, round 5 (snapshot thread): a viewer's entry list scratch (unitSnapshot soa) and an air record's fields in
// the round's unit table (as snapBinary.js fields() reads the JSON record's [18]: flag, then seven integers)
let SOA_ENTS = new Int32Array(4096);
const grow = (a) => { const g = new Int32Array(a.length * 2); g.set(a); return g; };
function soaAir(buf, at, a) {
  if (Array.isArray(a)) { buf[at] = 1; for (let j = 0; j < 7; j++) buf[at + 1 + j] = a[j] | 0; }
  else for (let j = 0; j < 8; j++) buf[at + j] = 0;
}
// an own unit's route preview for the wire ('wp'): its next 18 waypoints, centi-unit precision
const unitRoute = (u) => u.path.slice(0, 18).map((p) => [round(p.x, 100), round(p.z, 100)]);
// the same preview as flat integers [x0, z0, x1, z1, ...] (x100) for binary viewers (snapBinary.js)
function unitRouteFlat(u) {
  const n = Math.min(18, u.path.length), a = new Int32Array(n * 2);
  for (let i = 0; i < n; i++) { const p = u.path[i]; a[2 * i] = Math.round(p.x * 100); a[2 * i + 1] = Math.round(p.z * 100); }
  return a;
}

function visTake(r) {
  const st = r.st, v = st.v, vb = st.vb, vt = r.vt, tile = r.tile;
  for (let i = 0; i < vt.length; i++) { const t = vt[i]; if (--v[t] === 0) vb[t] = 0; }
  const own = tile >= 0 && tile < N;
  if (own && --v[tile] === 0) vb[tile] = 0;
  const dt = r.dt;
  if (!dt) return;
  const d = st.d, db = st.db;
  for (let i = 0; i < dt.length; i++) { const t = dt[i]; if (--d[t] === 0) db[t] = 0; }
  if (own && --d[tile] === 0) db[tile] = 0;
}
const VEHICLE_SPAWN_GAP = .035;
// A new unit's place along its facility's front (spawn / doorPoint): the door, then alternately right and left of it,
// in steps of the unit's width.
const DOOR_SIDES = [0, 1, -1, 2, -2, 3, -3];
// 2026-11-20 ("units produced by a building should come directly out of it"): the doors and bays of the Blender
// facility models (tools/blender/build_buildings.py), [x, z] in the building frame of actionFootprints.json (+z is the
// front; x is mirrored from Blender's). A new unit appears on the ground just outside the door it comes out of
// (the walls, or the obstacle circle of a type without recorded walls, decide how far out), main door first.
// fb/unitexit (2026-12-28): re-measured on the current models (the 2026-12-23 resize moved the motor works bays and gave
// the airfield one hangar; the lab gained a vehicle door); the client's door animation keeps the same table
// (CityRenderer.FacilityDoors.cs DoorOf).
export const FACILITY_DOORS = Object.freeze({
  barracks: [[.17, -.016]],
  motor_works: [[-.10, .09], [.30, .09]],
  heavy_weapons: [[-.12, .05]],
  airfield: [[-.10, -.12]],
  advanced_lab: [[-.22, .005]],
});
const DOOR_STEP = .05;
// Without a rally point a new unit walks this far out from the facility's edge (world units, ~1.5 hexes from the
// centre of a barracks), spread up to `spread` either side so a queue does not stack on one spot.
const ASSEMBLY = { distance: .95, spread: .55 };
const NO_OBSTACLES = Object.freeze([]);

// bodycam2 (2026-12-23): body cam driving (the client's WASD while one of your own units' views is open). A short move
// order through the normal command path: the group is ownedUnits' (your own, no engineers or drones), and it is held to
// what a held key could ask for: one ground unit, a point within DRIVE_REACH of it, no faster than DRIVE_INTERVAL per
// unit (faster ones are dropped, not queued). The client refreshes it while a key is held and sends stop on release.
const DRIVE_REACH = .6, DRIVE_INTERVAL = .12;
const DRIVE_AT = new WeakMap();   // unit -> game time of its last drive order (kept off the unit record)
// trailer pass 3 (2026-12-24): a drive step laid out from where the simulation has the vehicle. The client aims each step
// from where it draws the vehicle, which trails the simulation by the snapshot interpolation delay (and by more at a
// slow frame rate or a capture's slowed clock: 0.6 s, ~0.7 units for a scout buggy). A step aimed from there ended at or
// behind the real vehicle, so it braked for the step's end, stopped and pulled away again on the next order: a buggy
// drove in stop-and-go surges. A step not cut short by a wall (dir sent) is laid DRIVE_STEP along dir from the unit's
// simulated position instead, and while drive orders keep coming (u.driveUntil, DRIVE_HOLD after the last) the vehicle
// does not brake for the step's end (unitMotion). A step cut short by a wall keeps its exact point and brakes for it.
const DRIVE_STEP = .5, DRIVE_HOLD = .35;
export { DRIVE_STEP, DRIVE_HOLD };
function driveOrder(game, group, p, stop, dir) {
  if (group.length !== 1) return { error: 'Drive one unit at a time.', code: 'drive_one' };
  const u = group[0];
  if (ACTION_UNITS[u.type].air || u.inside || u.hp <= 0) return { error: 'This unit cannot be driven.', code: 'drive_unit' };
  if (stop) { u.orders.length = 0; u.driveUntil = 0; stopUnit(game, u); return {}; }
  const dx = Number(dir?.x), dz = Number(dir?.z), dl = Math.hypot(dx, dz);
  const lead = Number.isFinite(dl) && dl > 1e-6;
  if (lead) p = { x: wrapX(u.x + dx / dl * DRIVE_STEP), z: u.z + dz / dl * DRIVE_STEP };
  if (!p) return { error: 'Choose a destination.', code: 'no_point' };
  if (distance(u, p) > DRIVE_REACH) return { error: 'Too far to drive in one step.', code: 'drive_far' };
  const last = DRIVE_AT.get(u);
  if (last != null && game.time - last < DRIVE_INTERVAL && game.time >= last) return { code: 'drive_rate' };
  DRIVE_AT.set(u, game.time);
  u.orders.length = 0; u.attack = null; u.pursuit = null;
  u.driveUntil = lead ? game.time + DRIVE_HOLD : 0;
  return moveGroup(game, group, p, { mode: 'move' });
}

// refreshTerritory scratch (N is fixed per process; the result is copied into world.owner)
const TERRITORY_NEXT = new Int8Array(N), TERRITORY_PRUNED = new Uint8Array(N), TERRITORY_REACHED = new Uint8Array(N), TERRITORY_QUEUE = new Int32Array(N);

/**
 * blightmaps (2026-12-29): a Blight match on a random map is generated by the Blight world generator (procMaps layout
 * 'blight', blightMaps.js) unless the host picked another layout; any other match reads 'blight' as 'auto'.
 */
export function blightLayoutOptions(options) {
  const random = !options.map || options.map === 'random';
  const layout = options.mapGen?.layout;
  if (options.objective === 'horde' && random && !options.sketch && (!layout || layout === 'auto')) return { ...options, mapGen: { ...(options.mapGen || {}), layout: 'blight' } };
  if (options.objective !== 'horde' && layout === 'blight') { const gen = { ...options.mapGen }; delete gen.layout; return { ...options, mapGen: Object.keys(gen).length ? gen : null }; }
  return options;
}

const WILDS = new WeakMap();   // blightmaps: the wilds' wire per game (computed once, at the first welcome)
const wildsOf = (g) => { let s = WILDS.get(g); if (s === undefined) { s = blightWildsWire(g.horde, W, H, g.world.elev) || ''; WILDS.set(g, s); } return s || undefined; };

export class ActionGame extends Game {
  constructor(options) {
    options = blightLayoutOptions(options);
    super({ ...options, ruleset: ACTION_RULESET, restore: true });
    this.defs = actionDefinitions(this.defs);
    // Ticket 4 (2026-11-20): the host's match rules (matchRules.js: starting stockpile, unit speed / range / health)
    // and a custom map's generation options (sketchMaps.js gen: forests, caches, outposts ...), both saved (persist.js)
    this.rules = normalizeRules(options.rules);
    applyUnitRules(this.rules);
    this.mapGen = options.mapGen || (this.world.sketch ? sketchGen(this.world.sketch) : null);
    if (this.mapGen) this.world.forestLevel = forestLevelOf(this.mapGen);
    // the client's match info (welcome defs): the rules and every player's resource multiplier, read when sent
    // (a getter: a restored save fills the civs' multipliers in after this constructor)
    Object.defineProperty(this.defs, 'MATCH_RULES', { enumerable: true, configurable: true,
      get: () => ({ ...this.rules, income: this.civs.map((c) => c.income ?? 1) }) });
    // R13: the biome (an authored map may pin one; 'auto' resolves from the seed exactly as procMaps / sketches did)
    const ownLook = this.mapGen || (this.world.mapDef?.biome ? { biome: this.world.mapDef.biome } : null);
    // mapbiome (2026-12-23): the host's biome / season override, the look only (sketchMaps.applyLook); saved (persist.js)
    this.look = parseLook(options.look);
    this.defs.MAP_STYLE = applyLook(mapStyleOf(ownLook, this.world.seed), this.look, ownLook);
    // a Blight lane map (mapCatalog hordeOnly: no symmetry, lanes) is only ever played against the Blight
    this.scenario = this.world.mapDef?.hordeOnly ? 'horde' : VALID_SCENARIOS.has(options.objective) ? options.objective : 'domination';
    // R45 (2026-12-18): strategic missiles hurt own and allied forces outside Blight; the client's targeting circle warns
    Object.defineProperty(this.defs, 'MISSILE_FRIENDLY_FIRE', { enumerable: true, configurable: true, get: () => this.scenario !== 'horde' });
    this.tutorial = !!options.tutorial;
    // daynight (2026-12-23): the day-night cycle on the match clock (this.time, saved with the match), so every client sees
    // the same hour: { period, day, start } seconds (DAY_CYCLE in dayCycle.js). Visual only. None in Blight matches, which
    // keep their own scripted wave nights, or in tutorials (a getter: the scenario and the Blight are known when it is sent).
    Object.defineProperty(this.defs, 'DAY_CYCLE', { enumerable: true, configurable: true, get: () => dayCycleOf(this) });
    this.tutorialSite = 0;
    // a hand-authored map fixes the teams it was drawn for (mapCatalog.js); 'random' is procedural
    this.mapId = this.world.mapDef?.id || (this.world.sketch ? 'custom' : 'random');
    // A catalog map played as drawn keeps its team size; with fewer players (or explicit teams) the lobby's
    // team size applies, and actionMap.assignStarts picks which authored starts the civs take.
    const def = this.world.mapDef, asDrawn = def && this.civs.length === def.players && !Array.isArray(options.teamOf);
    this.teamSize = asDrawn ? def.teamSize : Number.isInteger(options.teamSize) ? Math.min(4, Math.max(1, options.teamSize)) : 1;
    this.nav = new ActionNavigation(this);
    this.movers = new MoverIndex(.76);   // Scale Phase 2: flat-grid mover index, same query order (actionNavigation.js)
    this.targets = new TargetIndex(3.2, this);   // Pass 7: per-side cells for target acquisition (targetIndex.js)
    this.buildingCells = new Map();
    this.materialCaches = new Map();
    this.roadProjects = [];
    this.armyLimit = Math.max(80, Math.min(1600, Number(options.armyLimit) || 600));   // 2026-12-19: 600 (was 400), above the late supply growth (actionProduction.SUPPLY_GROWTH)
    this.search = [];
    this.fogCache = new Map();
    this.teamHold = new Array(MAX_TEAMS).fill(0);
    this.engagements = new Map();
    this.reports = [];
    this.groupJobs = [];   // Pass 3: members of large group orders still to be routed (actionOrders.groupRouteStep)
    // Scale Phase 2, round 5 (perf): every field the match sets on the game object later (lazily, `??=` or on first use) is
    // declared here, so the object keeps one hidden class all match. Each late field was a map transition of a "stable"
    // map that nearly all optimised code depends on: V8 deoptimised dozens of hot functions each time (--trace-deopt:
    // "dependent prototype chain changed", ~400 per 80 ticks at scale; tools/scale-bench.mjs --keywatch finds new ones).
    // undefined reads exactly as an absent field (no `in` / hasOwn / Object.keys use on the game).
    this.navStats ??= newNavStats();
    lateFields(this, GAME_LATE);
    const startRes = startResources(START_RES[options.startRes] || START_RES.standard, this.rules);
    // explicit teams (a lobby with closed seats: uneven sides); otherwise team = seat / team size
    const teamOf = Array.isArray(options.teamOf) && options.teamOf.length === this.civs.length && options.teamOf.every((t) => Number.isInteger(t) && t >= 0 && t < MAX_TEAMS) ? options.teamOf : null;
    for (const civ of this.civs) this.initCiv(civ, startRes, teamOf);
    // blightmaps (2026-12-29): a Blight world's wilds for the client's corrupted-land look (blightMaps.blightWilds; from the
    // saved lane state, so a restored match sends the same). Omitted (undefined) in every other match.
    Object.defineProperty(this.defs, 'BLIGHT_WILDS', { enumerable: true, configurable: true,
      get: () => (this.mapGen?.layout === 'blight' && this.horde?.lanes?.length ? wildsOf(this) : undefined) });
    if (options.restore) return;
    this.setSites(buildActionMap(this));
    // 2026-11-18 (ROADS_AND_CLAIMS.md): the starting bases get their own compound streets; no road leaves them
    // (Ticket 4: a custom map may turn them off, sketchMaps gen.streets)
    if (this.mapGen?.streets !== false) for (const civ of this.civs) for (const e of baseStreets(this, this.sites[civ.id])) this.roads.set(e.a, e.b, 2);
    this.nav.invalidate();
    if (this.mapGen?.dense !== 'off') markDenseForest(this, this.mapGen?.dense === 'thick' ? { lane: 8 } : {});   // §30: infantry-proof forest cores, with an infantry connectivity guarantee (actionMap.js)
    this.rocks = placeRocks(this); this.nav.invalidate();   // fb/citywalls: the large rocks (staticObstacles.js)
    // buildActionMap reshapes terrain after Game built the weather's static climate (sea, relief,
    // rivers per cell); recompute it so a live match and a restored save (which calls climate()
    // on the saved terrain) evolve identical weather. This was the save-determinism divergence.
    this.weather?.climate();
    for (const civ of this.civs) this.begin(civ, this.sites[civ.id]);
    seedMaterialCaches(this);
    if (this.tutorial && this.civs.length > 1) {
      const start = this.sites[0];
      const site = this.sites.filter((s) => s.slots && s.owner < 0).sort((a, b) => distance(start, a) - distance(start, b))[0];
      if (site) {
        this.tutorialSite = site.id;
        this.spawn(this.civs[1], 'militia', site, .75);
        this.spawn(this.civs[1], 'militia', site, 1.3);
      }
    }
    // the Blight (horde.js): every 'horde' match, and Outbreak (rules.blightOutbreak) as a third party in the other objectives
    if (this.scenario === HORDE_OBJECTIVE || this.rules?.blightOutbreak) setupHorde(this, options);
    setupMapEvents(this);   // Round 4: map events (off in the Blight modes, the tutorial and by lobby rule; mapEvents.js)
    this.refreshTerritory();
    this.refreshVisibility();
    this.fogBase = captureFogBase(this);   // 0.8.1 Halo Wars fog: the match-start map shown under never-seen ground
  }

  /** The action ruleset's per-civ state (also used for The Blight's civ in horde mode: horde.setupHorde). */
  initCiv(civ, startRes, teamOf = null) {
    // horde mode: every player on one side against The Blight (its own civ, added last by setupHorde)
    // (Blight Versus, rules.blightMode 'versus', keeps the format's teams: each side holds out against the same Blight)
    civ.team = this.scenario === HORDE_OBJECTIVE && this.rules?.blightMode !== 'versus' ? (civ.horde ? 11 : 0) : teamOf ? teamOf[civ.id] : Math.floor(civ.id / this.teamSize);
    civ.res = { ...startRes };
    // Ticket 4: this player's resource multiplier (lobby seat income; 1 = standard), on income and cache pickups
    const income = this.slotsDef?.[civ.id]?.income;
    civ.income = typeof income === 'number' && Number.isFinite(income) && income > 0 ? income : 1;
    civ.rates = { materials: 0, energy: 0 };
    civ.siteIntel = new Map();
    civ.ruinIntel = new Map();
    civ.cacheIntel = new Map();
    civ.recoveryUntil = null;
    civ.emergencyUsed = false;
    civ.groups = new Map();
    civ.fairPlay = true;
    civ.aiPlan = civ.isAI ? { state: 'Opening', since: 0, next: 3, target: 0, troops: [], notes: [] } : null;
  }

  /** fb/citywalls: the large rocks for the welcome message (staticObstacles.rocksWire). */
  rocksWire() { return rocksWire(this); }
  /** §30 dense-forest bitset for the welcome message (actionMap.denseWire). */
  denseWire() { return denseWire(this.world); }

  setSites(sites) {
    this.sites = sites;
    this.siteById = new Map(sites.map((s) => [s.id, s]));
    this.siteByTile = new Map(sites.map((s) => [s.tile, s]));
    this.reservedTiles = new Set(sites.flatMap((s) => [s.tile, ...(s.parcels || []).map((p) => p.tile)]));
    this.ringRoads = new Map();
    for (const site of sites) {
      if (!site.slots) continue;
      const nodes = site.parcels.filter((p) => p.id).map((p) => ({ x: site.x + (p.x - site.x) * .57, z: site.z + (p.z - site.z) * .57 }));
      for (let i = 0; i < 8; i++) {
        const p0 = nodes[(i + 7) % 8], p1 = nodes[i], p2 = nodes[(i + 1) % 8], p3 = nodes[(i + 2) % 8];
        let a = p1;
        for (let k = 1; k <= 8; k++) {
          const t = k / 8, t2 = t * t, t3 = t2 * t;
          const value = (key) => .5 * (2 * p1[key] + (-p0[key] + p2[key]) * t +
            (2 * p0[key] - 5 * p1[key] + 4 * p2[key] - p3[key]) * t2 + (-p0[key] + 3 * p1[key] - 3 * p2[key] + p3[key]) * t3);
          const b = { x: value('x'), z: value('z') }, tile = tileAt((a.x + b.x) * .5, (a.z + b.z) * .5);
          for (const n of [tile, ...Array.from({ length: 6 }, (_, d) => NB[tile * 6 + d])]) {
            if (n < 0) continue;
            if (!this.ringRoads.has(n)) this.ringRoads.set(n, []);
            this.ringRoads.get(n).push({ a, b });
          }
          a = b;
        }
      }
    }
  }

  begin(civ, site) {
    site.owner = civ.id;
    site.claimedAt = 0;
    site.reclaimed = true;
    site.everEstablished = true;
    site.developedAt = this.time;
    addFacility(this, civ, site, 'town', site.tile, { instant: true });
    for (const [i, type] of ['rifle_squad', 'rifle_squad', 'rifle_squad', 'scout_buggy'].entries())
      this.spawn(civ, type, site, 1.15 + i * .11);
    staffBase(this, site);   // the base's automatic engineers (B)
  }

  registerBuilding(b) {
    this.buildingsVer = (this.buildingsVer || 0) + 1;   // Scale Phase 2: building-set version (actionAir refuel cache; not saved)
    if (ACTION_BUILDINGS[b.type]?.passable) return;   // 2026-12-14: wire blocks nothing (no obstacle cells; hordePacks finds it)
    // fb/citywalls: a wall piece is listed on every hex its arc touches
    for (const tile of b.wr !== undefined ? wallTiles(b) : [b.tile, ...Array.from({ length: 6 }, (_, d) => NB[b.tile * 6 + d])]) {
      if (tile < 0) continue;
      if (!this.buildingCells.has(tile)) this.buildingCells.set(tile, new Set());
      this.buildingCells.get(tile).add(b.id);
      if (this.obstacleLists) this.obstacleLists[tile] = undefined;
    }
    this.tileB[b.tile] = b.id;
  }

  // NAV_BRIDGES (2026-11-18, perf): the buildings near a hex, a cached array per hex (dropped when a building is
  // registered or removed there). Navigation asks this on every standing test; it was three fresh arrays each time.
  // Callers must not mutate the result.
  obstaclesAtTile(tile) {
    // Scale Phase 2 (perf): an array indexed by tile instead of a Map (one lookup per standing test)
    const lists = this.obstacleLists ??= new Array(N);
    let list = lists[tile];
    if (!list) {
      const cell = this.buildingCells.get(tile);
      list = cell ? [...cell].map((id) => this.buildings.get(id)).filter(Boolean) : NO_OBSTACLES;
      lists[tile] = list;
    }
    return list;
  }
  buildingAtTile(tile) { return this.obstaclesAtTile(tile).find((b) => b.tile === tile) || null; }
  rebuildBuildingIndex() {
    this.buildingCells.clear(); this.tileB.fill(-1); this.obstacleLists = null;
    for (const b of this.buildings.values()) this.registerBuilding(b);
  }
  removeBuilding(b) {
    this.buildingsVer = (this.buildingsVer || 0) + 1;
    this.buildings.delete(b.id);
    if (b.done && ACTION_BUILDINGS[b.type]?.claims) this.territoryDirty = true;   // its claim goes at the next step
    const wall = b.wr !== undefined;   // fb/citywalls: a wall piece's hexes (cityWalls.wallTiles)
    if (wall) this.wallsVer = (this.wallsVer || 0) + 1;
    if (wall) this.wallOpened = { x: b.wcx, z: b.wcz, r: b.wr, piece: b.id };   // fb/polishmove: orders re-plan (actionOrders.wallOpenedStep)
    for (const tile of wall ? wallTiles(b) : [b.tile, ...Array.from({ length: 6 }, (_, d) => NB[b.tile * 6 + d])]) {
      if (this.obstacleLists) this.obstacleLists[tile] = undefined;
      const set = this.buildingCells.get(tile); if (!set) continue;
      set.delete(b.id); if (!set.size) this.buildingCells.delete(tile);
    }
    this.tileB[b.tile] = this.buildingAtTile(b.tile)?.id ?? -1;
    this.world.touch(b.tile);
    this.nav.invalidate(wall ? wallTiles(b) : [b.tile], 'removed');   // Pass 6: only the caches around the building (actionNavigation.invalidateNear)
    if (b.garrison?.length) ejectAll(this, b);   // W4: occupants step out (hurt when it was destroyed)
  }

  dx(a, b) { return dxBetween(a, b); }
  lerpPoint(a, b, t) { return { x: wrapX(a.x + dxBetween(a.x, b.x) * t), z: a.z + (b.z - a.z) * t }; }
  allied(a, b) { return a === b || a >= 0 && b >= 0 && this.civs[a]?.team === this.civs[b]?.team; }
  // ffapace (2026-12-23, lateFronts.js COALITION): rivals allied against a runaway leader do not fight each other
  hostile(a, b) { return a !== b && !this.allied(a, b) && !(this.coalition && this.coalition.members.includes(a) && this.coalition.members.includes(b)); }
  detects(id, u) { return this.sees(this.civs[id], u); }

  /**
   * Places a new unit near `from`. With `door` (a producing facility, 2026-11-19 user: "Units produced by buildings
   * should directly come out of them") it stands at the facility's front, the face towards the hub that the client
   * draws the doors and bays on (yaw: front = (sin yaw, cos yaw)), just clear of the walls: straight out of the door,
   * then beside it along the front, a step further out if that is crowded. The old ring around the facility remains the
   * fallback (and the placement for every other spawn).
   */
  spawn(civ, type, from, outer = 1.2, door = false) {
    const d = ACTION_UNITS[type], near = this.search;
    const occupied = (x, z) => this.movers.query(x, z, .73, near).some((u) =>
      u.hp > 0 && distance({ x, z }, u) < d.radius + ACTION_UNITS[u.type].radius + VEHICLE_SPAWN_GAP);
    let point = door && from.radius ? this.doorPoint(from, d, occupied) : null;
    const start = this.nextId * 2.39996;
    for (let ring = 0; ring < 3 && !point; ring++) for (let n = 0; n < 8 && !point; n++) {
      const a = start + n * Math.PI / 4, r = outer + ring * .46;
      const x = wrapX(from.x + Math.sin(a) * r), z = from.z + Math.cos(a) * r;
      if (this.nav.canStand(x, z, d) && (d.air || !occupied(x, z))) { point = { x, z }; break; }
    }
    if (!point) return null;
    // Ticket 4: the match's unit health multiplier scales each new unit (the definitions keep their armour classes)
    const health = this.rules?.unitHealth ?? 1, hp = health === 1 ? d.hp : Math.max(1, Math.round(d.hp * health));
    // Scale Phase 3: every unit on one hidden class (unitShape.js); the literal below gives the spawn values
    const u = makeUnit({ id: this.id_(), owner: civ.id, type, isUnit: true, ...point, tile: tileAt(point.x, point.z),
      yaw: Math.atan2(dxBetween(from.x, point.x), point.z - from.z), vx: 0, vz: 0, speed: 0,
      hp, maxHp: hp, radius: d.radius, mode: 'guard', goal: null, path: [], orders: [], lastCombat: -999,
      readyAt: 0, abilityReady: 0, abilityUntil: 0, blocked: 0, target: 0, kills: 0,
      altitude: d.air ? from.type === 'airfield' || from.type === 'advanced_lab' ? .06 : d.alt === 'high' ? 2.6 : 1.05 : 0,   // airhimars: aloft spawns 2 / .8 -> 2.6 / 1.05
      airBase: d.air && from.type ? from.id : 0, grounded: false, formation: 0 });
    this.units.set(u.id, u);
    if (!d.air) this.movers.add(u);
    if (this.time > 0) civ.unitsBuilt = (civ.unitsBuilt || 0) + 1;   // game-over stats (civSummary); not the starting army
    return u;
  }

  /** World position of a point [x, z] in building b's frame (+z the front, (sin yaw, cos yaw)). */
  buildingPoint(b, lx, lz) {
    const sn = Math.sin(b.yaw || 0), cs = Math.cos(b.yaw || 0);
    return { x: wrapX(b.x + lx * cs + lz * sn), z: b.z - lx * sn + lz * cs };
  }

  /**
   * A free standing point at a facility's door for a new unit of def d (see spawn), or null. A modelled door
   * (FACILITY_DOORS): straight out from it in DOOR_STEP steps until the body is clear of the walls, then beside it;
   * otherwise (or when every door is blocked) the middle of the front face, then along it.
   */
  doorPoint(b, d, occupied) {
    const fx = Math.sin(b.yaw || 0), fz = Math.cos(b.yaw || 0), step = 2 * d.radius + VEHICLE_SPAWN_GAP;
    const reach = b.radius + d.radius + .40;
    for (const [lx, lz] of FACILITY_DOORS[b.type] || []) {
      for (let k = 0; lz + k * DOOR_STEP <= reach; k++) {
        for (const side of [0, 1, -1]) {
          const q = this.buildingPoint(b, lx + side * step, lz + d.radius + VEHICLE_SPAWN_GAP + k * DOOR_STEP);
          if (this.nav.canStand(q.x, q.z, d) && (d.air || !occupied(q.x, q.z))) return q;
        }
      }
    }
    for (let out = 0; out < 3; out++) {
      const r = b.radius + d.radius + .06 + out * .14;
      for (const side of DOOR_SIDES) {
        const x = wrapX(b.x + fx * r + fz * side * step), z = b.z + fz * r - fx * side * step;
        if (this.nav.canStand(x, z, d) && (d.air || !occupied(x, z))) return { x, z };
      }
    }
    return null;
  }

  /** Where a unit that came out of facility b without a rally point walks to: a few steps out in front of the door. */
  assemblyPoint(b, u) {
    const d = ACTION_UNITS[u.type], fx = Math.sin(b.yaw || 0), fz = Math.cos(b.yaw || 0);
    // (the headquarters' troops gather where they did before its yard grew: farther out stand the base's facilities)
    const r = (b.type === 'town' ? .51 : b.radius) + ASSEMBLY.distance, side = ((u.id * 0.618034) % 1 - .5) * 2 * ASSEMBLY.spread;
    return this.nav.nearest({ x: wrapX(b.x + fx * r + fz * side), z: b.z + fz * r - fx * side }, d, .6);
  }

  /**
   * Units standing where structure b now stands step out to the nearest free standable spot. Called when b is placed
   * and again when it is finished (2026-11-20, "units stuck inside a base"): a finished building's solid walls
   * (actionFootprints.json) reach past the circle of its construction site, so units that stood on the site inside
   * those walls were trapped. A unit is moved when it overlaps b's circle or b's walls are what keep it from standing
   * (canStand fails with b, succeeds without it). Units are taken in id order and the search widens up to 4 (hexes are
   * ~1.7 across), so a large compound still frees everyone; deterministic.
   */
  clearFootprint(b) {
    clearRubble(this, b.tile, b.x, b.z, Math.max(b.radius || .2, .2));   // fb/rubble: the plot is cleared of its rubble
    const reach = Math.max(b.radius, footprintReach(b.type)) + .30;
    const near = this.movers.query(b.x, b.z, reach + .30, []).filter((u) => u.hp > 0 && !u.inside && !ACTION_UNITS[u.type].air).sort((p, q) => p.id - q.id);
    for (const u of near) {
      const d = ACTION_UNITS[u.type];
      const under = distance(u, b) < b.radius + d.radius || !this.nav.canStand(u.x, u.z, d) && this.nav.canStand(u.x, u.z, d, b.id);
      if (!under) continue;
      const free = (x, z) => this.movers.query(x, z, .65, this.search).every((v) => v === u || v.hp <= 0 || distance(v, { x, z }) > d.radius + v.radius);
      let spot = null;
      for (const max of [1.6, 2.6, 4]) if ((spot = this.nav.nearest(u, d, max, free))) break;
      if (!spot) continue;
      const x = u.x, z = u.z;
      Object.assign(u, spot);
      u.tile = tileAt(u.x, u.z);
      this.movers.moved(u, x, z);
      if (u.goal) u.path = this.nav.route(u, u.goal, d) || [];
    }
  }

  loseBuilding(b) {
    if (!this.buildings.has(b.id)) return;
    const loser = this.civs[b.owner];
    if (loser?.alive) loser.buildingsLost = (loser.buildingsLost || 0) + 1;   // game-over stats (civSummary)
    const site = this.siteById.get(b.site);
    if (b.slot && site) (site.history ??= {})[b.slot] = { type: b.type, owner: b.owner, at: this.time };
    this.removeBuilding(b);
    structureRubble(this, b);   // fb/rubble: the heap it leaves (slow ground and cover, never a wall)
    // fb/citywalls: a destroyed wall piece is a breach (no ruin of its own: the client draws the rubble in the gap)
    if (b.wr !== undefined) {
      wallRubble(this, site, b);   // fb/citywalls2: a heap of concrete in the gap (drawn only)
      if (site && (site.breachNotice ?? -30) + 20 < this.time) { site.breachNotice = this.time; /* quiet alerts (2026-12-29, user): no message */ }
      emit(this, { k: 'breach', b: b.tile, bx: b.x, bz: b.z, ow: b.owner });
      return;
    }
    // removeBuilding has already invalidated the nav caches; addRuin touches no navigation state
    // 2026-12-23 (user: "Don't have ruins appear when you destroy a player's base, just leave it as a destroyed base"):
    // a fallen headquarters leaves a 'base' ruin (the wrecked HQ), not the site's generated city ruin (site.ruin), and
    // the site remembers it was razed (razedAt, razedTier: the HQ tier that fell) so the client draws a destroyed base.
    // Nothing in the action rules keys off the ruin type (cover reads ruins.has; perks and capture read the site).
    this.addRuin(b.tile, b.type === 'town' ? 'base' : b.type, b.owner, site?.name || 'Field position');
    if (b.type !== 'town') return;
    site.razedAt = this.time;
    site.razedTier = Math.max(1, Math.min(3, site.tier || 1));
    this.notify(b.owner, `${site.name} headquarters lost.`, { kind: 'loss', level: 'critical', tile: site.tile });
    for (const other of [...this.buildings.values()]) if (other.site === site.id && !ACTION_BUILDINGS[other.type].field) {
      if (other.slot) (site.history ??= {})[other.slot] = { type: other.type, owner: other.owner, at: this.time };
      this.removeBuilding(other);
      structureRubble(this, other);   // fb/rubble
      this.addRuin(other.tile, other.type, other.owner, site.name);
    }
    razeWalls(this, site);   // fb/citywalls: the walls fall with the headquarters
    site.hq = 0;
    site.maturityElapsed = Math.min(35, Math.max(0, this.time - site.developedAt));
    site.owner = -1;
    site.progress = 0;
    site.by = -1;
    site.tier = 1;
    site.defenseLevel = 1;   // review S: a captured ruin must not inherit the old owner's perimeter level / city AA
    site.contested = false;
    site.claimedAt = -1;
    site.visualTier = Math.max(site.visualTier || 1, site.tier);
    addCrater(this, b.tile, .65, 'shell', { x: 0, z: 0 });
    addSmoke(this, b.tile, .73, 28);
    this.refreshTerritory();
  }

  hasEnemyAt(site, owner) {
    return this.movers.query(site.x, site.z, site.radius, this.search).some((u) => u.hp > 0 && this.hostile(owner, u.owner));
  }

  hasEngineer(civ, p, range) {
    return this.movers.query(p.x, p.z, range, this.search).some((u) => u.hp > 0 && u.owner === civ.id && u.type === 'engineer');
  }

  repairAround(civ, p, range, amount, includeBuildings = false) {
    const budget = amount;
    const options = this.targets.query(p.x, p.z, range, this.search).filter((v) =>
      v.id !== p.id && v.hp > 0 && this.allied(civ.id, v.owner) && v.hp < v.maxHp && (v.isUnit || includeBuildings && v.done));
    options.sort((a, b) => a.hp / a.maxHp - b.hp / b.maxHp || a.id - b.id);
    for (const v of options.slice(0, 4)) v.hp = Math.min(v.maxHp, v.hp + budget);
  }

  bombard(u, point, bonus = 1, size = 0) { bombard(this, u, point, bonus, size); }   // aircombat: a bomber's stick passes its share and radius

  // Nearest friendly airfield (or drone lab / headquarters) to land, refuel and repair at (actionAir.js).
  returnAircraft(u) { return returnToBase(this, u); }

  reinforce(b, u) {
    const civ = this.civs[b.owner];
    const group = b.rallyGroup ? civ.groups.get(b.rallyGroup) : null;
    const members = group ? group.units.map((id) => this.units.get(id)).filter((v) => v?.owner === b.owner) : [];
    if (members.length) {
      const first = members[0], d = ACTION_UNITS[u.type];
      const compatible = members.filter((v) => ACTION_UNITS[v.type].air === d.air);
      const target = compatible[0] || first;
      const position = target.goal || target;
      const radius = .4 + Math.sqrt(compatible.length) * .11;
      const a = u.id * 2.39996;
      const point = this.nav.nearest({ x: wrapX(position.x + Math.sin(a) * radius), z: position.z + Math.cos(a) * radius }, d);
      if (point) moveGroup(this, [u], point, { mode: 'assault' });
      group.units.push(u.id);
      u.formation = b.rallyGroup;
      return;
    }
    if (b.rally) moveGroup(this, [u], b.rally, { mode: b.rallyMode === 'move' ? 'move' : 'assault' });   // rally action: move or attack-move
  }

  /**
   * A unit just produced at facility b comes out of its door: the client opens the door and rolls the unit out from
   * inside it ('emerge' event: a = facility hex, b = the hex the unit stands on, t = the facility, ax/az the doorway on
   * the wall face, bx/bz where the unit stands, ty its type, f its speed) and, with no rally point or rally group to go
   * to, it walks on to the assembly point in front of the facility (aircraft stay at their field).
   * fb/unitexit (2026-12-28): the event had no `b`, and eventsFor shows an event with points by its b end, so only god
   * views ever received it: players never saw a unit come out. The origin is now the doorway itself (the client starts
   * the unit as deep inside as its own length); t, ty and f let the client open the right door at the unit's pace.
   */
  emerge(b, u) {
    const fx = Math.sin(b.yaw || 0), fz = Math.cos(b.yaw || 0), inside = b.radius * .45;
    // a type without modelled doors: a step inside the middle of its front
    let from = { x: wrapX(b.x + fx * inside), z: b.z + fz * inside }, best = Infinity;
    for (const [lx, lz] of FACILITY_DOORS[b.type] || []) {
      const q = this.buildingPoint(b, lx, lz), dd = distance(q, u);
      if (dd < best) { best = dd; from = q; }
    }
    emit(this, { k: 'emerge', a: b.tile, b: u.tile, t: b.id, s: u.id, ow: u.owner, ty: u.type, f: +(ACTION_UNITS[u.type].speed || 0).toFixed(3),
      ax: from.x, az: from.z, bx: u.x, bz: u.z });
    if (u.goal || ACTION_UNITS[u.type].air) return;
    const point = this.assemblyPoint(b, u);
    if (point) moveGroup(this, [u], point, { mode: 'move' });
  }

  recordEngagement(source, target, weapon, damage) {
    const owners = [source.owner, target.owner].sort((a, b) => a - b);
    const key = `${owners[0]}:${owners[1]}:${Math.floor(target.x / 10)}:${Math.floor(target.z / 10)}`;
    let battle = this.engagements.get(key);
    if (!battle) {
      if (this.engagements.size >= 96) return;
      const site = this.sites.reduce((a, b) => distance(target, a) < distance(target, b) ? a : b);
      battle = { key, owners, tile: target.tile, name: site.name, from: this.time, last: this.time, losses: {}, weapons: {}, cover: {}, damage: 0 };
      this.engagements.set(key, battle);
    }
    battle.last = this.time;
    battle.damage += damage;
    const side = String(target.owner);
    const attacker = this.units.get(source.id);
    if (attacker && ACTION_UNITS[attacker.type].move === 'infantry' && this.world.terr[source.tile] === T.FOREST && this.civs[target.owner]?.visible[source.tile])
      battle.cover[target.owner] = 'Attackers fired from forest cover.';
    (battle.weapons[side] ??= {})[weapon] = ((battle.weapons[side] || {})[weapon] || 0) + damage;
    if (target.hp <= 0) { battle.losses[side] = (battle.losses[side] || 0) + 1; tallyKill(this, battle, target, source); }   // fb/matchreport: kills by type (counterLine)
    if (!target.isUnit && this.time - (this.civs[target.owner].underAttackAt || -30) > 25) {
      this.civs[target.owner].underAttackAt = this.time;
      /* quiet alerts (2026-12-29, user; underAttackAt is still kept for the AI): no message */
    }
  }

  engagementReports() {
    for (const [key, battle] of this.engagements) {
      if (this.time - battle.last < 16) continue;
      this.engagements.delete(key);
      if (battle.damage < 110) continue;
      this.reports.push(battle);
      if (this.reports.length > 30) this.reports.shift();
      noteBattle(this, battle);   // fb/matchreport: the key battles of the end-of-match report
      // quiet alerts (2026-12-29, user: "remove the alerts and information on what the AI is doing and what's being attacked"):
      // no per-battle message; the battle still feeds the end-of-match report (noteBattle above)
    }
  }

  // W2 (R7, 2026-11-17): capture rules live in actionCapture.js (20 s / 12 s, gradual decay, rival claims drain first).
  captureStep(dt) { captureStep(this, dt); }

  // TERRITORY_BORDERS.md (2026-11-19): territory is recomputed from its sources (sites, claiming defenses, dug
  // trenches), then every hex that is not connected through its owner's own contiguous territory to a site that
  // owner holds (a city, base or captured outpost) is released to neutral. A defense or trench left behind when its
  // base falls, or built far beyond the border, therefore claims nothing and draws no border. Freed hexes may then
  // be claimed by another civ's structures that do connect to that civ's territory.
  refreshTerritory() {
    const next = TERRITORY_NEXT; next.fill(-1);
    for (const s of this.sites) if (s.owner >= 0) {
      // Territory: an operational headquarters claims 3 hexes (4 from Tier II), a secured ruin 2, an outpost 1.
      const rad = s.slots ? headquarters(this, s)?.done ? (s.tier >= 2 ? 4 : 3) : 2 : 1;
      for (const t of disk(s.tile, rad)) if (next[t] < 0 || t === s.tile) next[t] = s.owner;
    }
    this.claimStructures(next, null);
    const pruned = TERRITORY_PRUNED; pruned.fill(0);
    if (this.pruneTerritory(next, pruned)) { this.claimStructures(next, pruned); this.pruneTerritory(next, null); }
    for (let t = 0; t < N; t++) if (this.world.owner[t] !== next[t]) {
      this.world.owner[t] = next[t];
      this.world.touch(t);
    }
  }

  // B: finished defenses (watchtowers, bunkers, emplacements: 1 hex; outposts: 2) claim nearby unclaimed hexes;
  // they never take land another base or outpost holds. `skip` (second pass) marks hexes just released from a civ,
  // which that civ's structures may not take back.
  // 2026-11-20 (user: "trenches and roads should not expand influence"): dug trench sections no longer claim (roads
  // never did). Territory is rebuilt from the standing claimants on every refresh, so it shrinks when the defenses that
  // extended it are destroyed (removeBuilding marks it dirty); structures left outside keep their owner and keep working.
  claimStructures(next, skip) {
    const free = (t, o) => next[t] < 0 && (!skip || skip[t] !== o + 1);
    for (const b of this.buildings.values()) {
      const r = b.done && this.civs[b.owner]?.alive ? ACTION_BUILDINGS[b.type].claims : 0;
      if (r) for (const t of disk(b.tile, r)) if (free(t, b.owner)) next[t] = b.owner;
    }
  }

  // Release every owned hex not reachable from a site its owner holds through that owner's hexes (6-neighbour
  // flood from the site hexes). Records released hexes in `pruned` (owner + 1); returns how many were released.
  pruneTerritory(next, pruned) {
    const reached = TERRITORY_REACHED, queue = TERRITORY_QUEUE;
    reached.fill(0);
    let tail = 0;
    for (const s of this.sites) if (s.owner >= 0 && next[s.tile] === s.owner && !reached[s.tile]) { reached[s.tile] = 1; queue[tail++] = s.tile; }
    for (let head = 0; head < tail; head++) {
      const t = queue[head], o = next[t];
      for (let k = t * 6; k < t * 6 + 6; k++) { const n = NB[k]; if (n >= 0 && !reached[n] && next[n] === o) { reached[n] = 1; queue[tail++] = n; } }
    }
    let released = 0;
    for (let t = 0; t < N; t++) if (next[t] >= 0 && !reached[t]) {
      if (pruned) pruned[t] = next[t] + 1;
      next[t] = -1;
      released++;
    }
    return released;
  }

  sees(civ, entity) {
    if (!civ || entity.hp <= 0) return false;
    if (this.allied(civ.id, entity.owner) || this.sandboxReveal && civ.human) return true;
    if (entity.inside) return false;   // W4: squads inside a structure are hidden from rivals (the structure is the target)
    if (!civ.visible[entity.tile]) return false;
    const stealth = entity.type === 'special_forces' && entity.abilityUntil > this.time || !!entity.mods && concealed(this, entity);   // + camouflage upgrades
    return !entity.isUnit || (!stealth && smokeAt(this, entity.tile) < .55) || !!civ.detect[entity.tile];
  }

  // The tiles a source at this position reveals within radius (cached: the disk around the source's tile,
  // filtered against its position quantised to half a unit). The cache key carries every input of that
  // computation, so a hit is exactly the tiles a fresh computation would give.
  fogTiles(source, radius) {
    const quantX = Math.round(source.x * 2), quantZ = Math.round(source.z * 2), tile = source.tile;
    const radii = this.fogRadii ??= new Map();
    let ri = radii.get(radius);
    if (ri === undefined && radii.size < 256) radii.set(radius, ri = radii.size);
    const key = ri !== undefined && tile >= 0 && quantX >= 0 && quantX < 4096 && quantZ >= 0 && quantZ < 4096
      ? ((ri * N + tile) * 4096 + quantX) * 4096 + quantZ : `${tile}:${quantX}:${quantZ}:${radius}`;
    // Pass 7 (perf): two generations instead of first-in-first-out eviction (an iterator, a delete and a set per miss
    // once full, 1.3 s of a 20-minute 4v4): a full young map becomes the old one, an old hit moves back to the young one
    let tiles = this.fogCache.get(key);
    if (!tiles && this.fogOld) { tiles = this.fogOld.get(key); if (tiles) this.fogKeep(key, tiles); }
    if (!tiles) {
      // Scale Phase 2 (perf): a miss walks disk()'s cached offsets in disk()'s order (no tile list allocated) and
      // settles each tile on the squared distance; only a tile within a relative 1e-9 of the limit asks Math.hypot,
      // so every decision is the hypot one, as before (same tiles, same order)
      const offs = diskOffsets(tile, Math.ceil(radius / 1.49) + 1), q0 = qOf(tile), r0 = rOf(tile);
      const cx = quantX * .5, cz = quantZ * .5, limit = radius + .38;
      const lo2 = (limit * (1 - 1e-9)) ** 2, hi2 = (limit * (1 + 1e-9)) ** 2;
      if (FOG_SCRATCH.length < offs.length) FOG_SCRATCH = new Int32Array(offs.length * 2);
      const keep = FOG_SCRATCH;
      let n = 0;
      // same arithmetic as distance({ x: cx, z: cz }, centerOf(t)) <= limit
      for (let i = 0; i < offs.length; i++) {
        const o = offs[i], q = q0 + o[0], r = r0 + o[1];
        if (!inBounds(q, r)) continue;
        const t = idx(q, r), dx = dxBetween(cx, TILE_X[t]), dz = TILE_Z[t] - cz, s = dx * dx + dz * dz;
        if (s <= lo2 || s < hi2 && Math.hypot(dx, dz) <= limit) keep[n++] = t;
      }
      tiles = keep.slice(0, n);
      this.fogKeep(key, tiles);
    }
    return tiles;
  }
  fogKeep(key, tiles) {
    if (this.fogCache.size >= FOG_GENERATION) { this.fogOld = this.fogCache; this.fogCache = new Map(); }
    this.fogCache.set(key, tiles);
  }

  reveal(source, radius, buffer) {
    const tiles = this.fogTiles(source, radius);
    for (let i = 0; i < tiles.length; i++) buffer[tiles[i]] = 1;
    buffer[source.tile] = 1;
  }

  // S2 (perf): every source used to be stamped into each living member of its team. Each team's vision
  // is now stamped once (into its first living member's arrays) and copied to the other members; civs
  // with no living team member see nothing, as before. The result is byte-identical (test/visibility-equivalence).
  //
  // Scale Phase 2 (perf): counted, incremental stamping. Each team keeps a count per tile of the sources whose reveal
  // covers it (visible and detect apart) and the 0/1 buffers derived from them (count > 0). A source remembers what it
  // stamped (the fogTiles arrays, its tile, its team); a pass re-stamps only a source whose stamp changed (moved half
  // a unit, changed tile, radius or team): it takes its old tiles off and puts the new ones on. Idle units and all
  // buildings cost a key computation and nothing else; sources that are gone are taken off at the end of the pass.
  // The buffers are the union of the stamps, exactly what fill(0) + stamping every source gave, and each living civ
  // copies its team's buffers as the non-lead members used to copy the lead's (S2).
  // Each pass also lists the tiles that turned visible (st.on) for the snapshot tile scan (game.js viewerSnapshot).
  refreshVisibility() {
    const teams = this.visTeams ??= new Map();
    teams.clear();
    for (const civ of this.civs) {
      if (!civ.alive) { civ.visible.fill(0); civ.detect.fill(0); continue; }
      if (!teams.has(civ.team)) teams.set(civ.team, civ);
    }
    const gen = this.visGen = (this.visGen || 0) + 1;
    const states = this.visState ??= new Map(), recs = this.visSources ??= new Map();
    for (const team of teams.keys()) {
      let st = states.get(team);
      if (!st) states.set(team, st = { v: new Uint32Array(N), d: new Uint32Array(N), vb: new Uint8Array(N), db: new Uint8Array(N), on: [], gen: 0, b64: null, b64Gen: -1 });
      st.on.length = 0; st.gen = gen;
    }
    // Pass 7 diagnostics: telemetry sub-timings (game.tm is the probe's read-only sink; absent in tests and benches)
    const tm = this.tm, t0 = tm ? performance.now() : 0;
    for (const source of this.units.values()) this.revealSource(source, teams, recs, gen);
    // fb/defpass2 (user rule): a construction site grants no vision until it is finished (a stamp it had is taken off
    // below with the other stale sources); its owner and allies still see it as their own structure (sees)
    for (const source of this.buildings.values()) if (source.done) this.revealSource(source, teams, recs, gen);
    for (const s of this.sites) if (s.owner >= 0) {
      const team = this.civs[s.owner]?.team;
      if (!teams.get(team)) continue;
      const radar = !s.slots && OUTPOST_TYPES[s.kind].vision;
      this.visStamp(s, states.get(team), this.fogTiles(s, radar || (s.slots ? 3.8 : 2.5)), radar ? this.fogTiles(s, radar) : null, recs, gen);
    }
    // fb/upgrade1: a star shell's light (actionUnitUpgrades.shellBurst) sees and detects round its point for its team
    if (this.starShells?.length) for (const f of this.starShells) {
      const team = this.civs[f.owner]?.team;
      if (!teams.get(team)) continue;
      const tiles = this.fogTiles(f, f.r);
      this.visStamp(f, states.get(team), tiles, tiles, recs, gen);
    }
    for (const [source, r] of recs) if (r.gen !== gen) { visTake(r); recs.delete(source); }
    // what each living civ sees; the snapshot scan may use a team's turned-on list only where nothing below overrides it
    const viewOf = this.visViewOf ??= new Map();
    viewOf.clear();
    for (const civ of this.civs) if (civ.alive) {
      const st = states.get(civ.team);
      civ.visible.set(st.vb); civ.detect.set(st.db);
      if (!(this.sandboxReveal && civ.human) && !(this.tutorial && civ.human && this.tutorialSite)) viewOf.set(civ.id, st);
    }
    const t1 = tm ? performance.now() : 0;
    this.wireIndex = null;   // Pass 7: one siteCount index for every civ's site intel below (nothing here adds or moves units)
    for (const civ of this.civs) {
      if (!civ.alive) continue;
      if (this.sandboxReveal && civ.human) { civ.visible.fill(1); civ.detect.fill(1); }
      if (this.tutorial && civ.human && this.tutorialSite) this.reveal(this.siteById.get(this.tutorialSite), 2.2, civ.visible);
      // Scale Phase 2 (perf, exact): explored / lastOwner change only on a tile that turned visible this pass (st.on) or
      // whose owner moved (every owner write goes through world.touch, recorded in touchRing). While this civ's previous
      // pass was the one before this, its buffers are its team's (viewOf) and the ring holds every touch since, only
      // those tiles are visited; anything else walks all N, as before.
      // (kept on the game, not the civ: civ objects are serialized whole into saves and stateHash)
      const passes = this.visPasses ??= new Map();
      let pv = passes.get(civ);
      if (!pv) passes.set(civ, pv = { gen: -1, touches: -1, st: null });
      const w = this.world, ring = w.touchRing, st = viewOf.get(civ.id);
      if (st && pv.st === st && pv.gen === gen - 1 && ring && pv.touches >= 0 && w.touches - pv.touches <= ring.length) {
        const on = st.on, vis = civ.visible, mask = ring.length - 1;
        for (let j = 0; j < on.length; j++) { const t = on[j]; if (vis[t]) { civ.explored[t] = 1; civ.lastOwner[t] = w.owner[t]; } }
        for (let n = pv.touches; n < w.touches; n++) { const t = ring[n & mask]; if (vis[t]) { civ.explored[t] = 1; civ.lastOwner[t] = w.owner[t]; } }
      } else for (let t = 0; t < N; t++) if (civ.visible[t]) {
        civ.explored[t] = 1;
        civ.lastOwner[t] = this.world.owner[t];
      }
      pv.gen = gen; pv.st = st || null; pv.touches = w.touches;
      for (const s of this.sites) if (civ.visible[s.tile]) civ.siteIntel.set(s.id, this.siteWire(s, civ, true));
      for (const [tile] of civ.ruinIntel) if (civ.visible[tile] && !this.ruins.has(tile)) civ.ruinIntel.delete(tile);
      for (const [tile, r] of this.ruins) if (civ.visible[tile]) civ.ruinIntel.set(tile, r.type);
      if (civ.human || this.observer?.follow === civ.id) { rememberBattlefield(this, civ); this.rememberStructures(civ); }
    }
    this.wireIndex = undefined;
    if (tm) { const t2 = performance.now(); tm.span('visibility.stamp', t1 - t0); tm.span('visibility.civs', t2 - t1); }
  }

  revealSource(source, teams, recs = null, gen = 0) {
    const own = this.civs[source.owner], lead = teams.get(own.team);
    if (!lead) return;
    const vision = this.sourceVision(source);
    const d = source.isUnit ? ACTION_UNITS[source.type] : ACTION_BUILDINGS[source.type];
    const scan = d.ability === 'scan' && source.abilityUntil > this.time;
    const detR = scan ? vision : Math.max(1.52, detectRadius(source));
    if (recs) {
      // Scale Phase 2 (perf, exact): fogTiles is a pure function of (tile, position quantised to half a unit, radius). A
      // source whose inputs are all the same as at its last stamp (most units and every building between passes) keeps
      // its stamp without the two cache lookups; the arrays it holds have exactly the tiles a lookup would return.
      const st = this.visState.get(own.team), r = recs.get(source);
      const qx = Math.round(source.x * 2), qz = Math.round(source.z * 2);
      if (r && r.st === st && r.tile === source.tile && r.qx === qx && r.qz === qz && r.rv === vision && r.rd === detR) { r.gen = gen; return; }
      this.visStamp(source, st, this.fogTiles(source, vision), this.fogTiles(source, detR), recs, gen);
      const nr = recs.get(source); nr.qx = qx; nr.qz = qz; nr.rv = vision; nr.rd = detR;
      return;
    }
    const vt = this.fogTiles(source, vision), dt = this.fogTiles(source, detR);
    // (no records: stamp straight into the lead's buffers, as before)
    for (let i = 0; i < vt.length; i++) lead.visible[vt[i]] = 1;
    lead.visible[source.tile] = 1;
    for (let i = 0; i < dt.length; i++) lead.detect[dt[i]] = 1;
    lead.detect[source.tile] = 1;
  }

  // Scale Phase 2: put a source's stamp on its team's counts (taking its previous one off when it changed)
  visStamp(source, st, vt, dt, recs, gen) {
    const tile = source.tile;
    let r = recs.get(source);
    if (r) {
      r.gen = gen;
      if (r.st === st && r.vt === vt && r.dt === dt && r.tile === tile) return;
      visTake(r);
    } else recs.set(source, r = { gen, st, vt, dt, tile, qx: NaN, qz: NaN, rv: NaN, rd: NaN });   // q*/r*: revealSource's input key
    r.st = st; r.vt = vt; r.dt = dt; r.tile = tile;
    visPut(st, vt, tile, dt);
  }

  // a source's vision radius this pass (as revealSource has always computed it)
  sourceVision(source) {
    const d = source.isUnit ? ACTION_UNITS[source.type] : ACTION_BUILDINGS[source.type];
    let vision = d.vision || 5.1;
    if (!d.air && this.world.terr[source.tile] === T.HILLS) vision += 1.05;
    if (this.weather.fogAt(source.tile) > .55) vision -= .9;
    const scan = d.ability === 'scan' && source.abilityUntil > this.time;
    if (scan) vision += 3.5;
    vision += visionBonus(source);   // detection upgrades (BASE_MENU_REWORK.md)
    // (the Networked Command vision net, +1.5 vision and 2.5-hex detection, went with the Armory, 2026-11-20)
    return vision;
  }

  /**
   * One step of `span` ticks (Round 6, adaptive tick rate: sim/stepRate.js). Every system runs once per tick exactly as
   * before, except unit motion: in a 2-tick step ground units integrate once over both ticks (navSpan 2 on the first
   * tick) and the second tick only flies the aircraft (navSpan 0). The span is recorded in game.stepLog (saved), so a
   * replay of the same commands and spans gives the identical game. tick() alone is the classic 0.1 s tick.
   */
  tick(span = 1) {
    if (this.over) return;
    span = span === 2 ? 2 : 1;
    applyUnitRules(this.rules);   // Ticket 4: another game in this process may have scaled the shared unit table
    recordStep(this, span);
    for (let k = 0; k < span && !this.over; k++) {
      this.navSpan = k ? 0 : span;
      this.nav.budgetScale = k ? 1 : span;   // the motion pass routes for the whole step (actionNavigation budgetCap)
      this.tickOnce();
    }
    this.navSpan = 1; this.nav.budgetScale = 1;
  }

  tickOnce() {
    this.tickN++;
    this.time = this.tickN * DT;
    if (!this.sched) this.sched = new Scheduler([
      { name: 'navigation', fn: () => unitMotion(this, this.navSpan ?? 1), budget: 15 },
      // fb/turrets: burning infantry (flames.burnStep) takes its burn once a second, after the shots
      { name: 'combat', fn: () => { actionCombat(this); if (this.burns?.length && this.tickN % 10 === 4) burnStep(this, 1, damageActionTarget); }, budget: 15 },
      { name: 'capture', every: 2, fn: () => this.captureStep(DT * 2), budget: 4 },
      { name: 'garrison', every: 2, phase: 1, fn: () => garrisonStep(this), budget: 1 },
      { name: 'income', fn: () => incomeStep(this, DT), budget: 1 },
      { name: 'field economy', every: 2, fn: () => fieldEconomyStep(this, DT * 2), budget: 4 },
      { name: 'production', every: 3, phase: 1, fn: () => productionStep(this, DT * 3), budget: 4 },
      { name: 'visibility', every: 4, phase: 1, fn: () => this.refreshVisibility(), budget: 9 },
      { name: 'weather', every: 10, phase: 2, fn: () => this.weather.step(1, (this.time / 600) % 1), budget: 3 },
      { name: 'warzone', every: 10, phase: 5, fn: () => {
        battlefieldStep(this, 1, { fieldPositions: false });
        this.engagementReports();
        reportStep(this);   // fb/matchreport: army samples, AI moves, Blight waves (matchReport.js)
        this.world.dirty.clear();
      }, budget: 4 },
      { name: 'ai', every: 3, deferrable: true, fn: () => this.runAI(), budget: 15 },
      { name: 'victory', every: 10, fn: () => { this.checkVictory(); supplyStep(this); }, budget: 4 },   // + the late supply raises (actionProduction)
      { name: 'map events', every: 10, phase: 7, fn: () => mapEventsStep(this), budget: 1 },   // Round 4 (mapEvents.js)
      ...(this.horde ? [{ name: 'horde', fn: () => hordeStep(this), budget: 8 }] : []),
    ], { adaptive: !!this.adaptive });
    this.sched.run(this.tickN, this);
  }

  runAI() {
    if (this.sandbox) return;
    // Serve the most overdue civ (smallest aiPlan.next; seat order breaks ties). Serving the first due civ by seat
    // starved the last seats once demand exceeded the ~3.3 plans per second this task gives (8 brutal AIs want 4/s:
    // seat 0 was due again before seat 7's turn came). Oldest-first spreads any shortfall evenly over every AI.
    let next = null;
    for (const c of this.civs) {
      if (!c.alive || !c.aiPlan || !(c.aiPlan.next <= this.time)) continue;
      if (!next || c.aiPlan.next < next.aiPlan.next) next = c;
    }
    if (!next) return;
    // Pass 7 diagnostics: plan time per seat for telemetry (the probe's ai_seats rows); planning itself is untouched
    const tm = this.tm;
    if (!tm) { planActionAI(this, next); mapEventsAI(this, next); return; }
    const t0 = performance.now();
    planActionAI(this, next);
    mapEventsAI(this, next);   // Round 4: storms (actionAIEvents.js)
    tm.aiPlan(next.id, performance.now() - t0);
  }

  checkVictory() {
    if (this.sandbox || this.civs.length < 2) return;
    for (const civ of this.civs) {
      if (!civ.alive || civ.horde) continue;   // The Blight holds no bases (horde.js)
      const sites = this.sites.filter((s) => s.owner === civ.id && s.slots);
      const quit = civ.concede === true;   // polishai (2026-12-28): a beaten all-AI side conceded (endgame.concedeStep)
      if (!quit && sites.some((s) => headquarters(this, s)?.done)) { civ.recoveryUntil = null; continue; }
      if (!quit && civ.recoveryUntil == null) {
        civ.recoveryUntil = this.time + 58;
        this.notify(civ.id, 'Command lost. Secure a ruin and restore a headquarters.', { kind: 'loss', level: 'critical' });
      }
      if (!quit && sites.some((s) => s.hq)) continue;
      const captureForce = [...this.units.values()].some((u) => u.owner === civ.id && !u.auto && ACTION_UNITS[u.type].capture);
      const secured = sites.some((s) => !s.hq) && civ.res.materials >= (civ.emergencyUsed ? ACTION_BUILDINGS.town.cost.materials : 140);
      if (!quit && (captureForce || secured) && this.time < civ.recoveryUntil) continue;
      // blightally (2026-12-22): in the Blight modes a fallen player's units, field works and a share of its stockpile and
      // income pass to its teammates first (hordeAllies.js); what is left falls with it as before
      if (this.horde) hordeHandover(this, civ);
      noteFall(this, civ, quit);   // fb/cinecam: the elimination in the match report's recap timeline (matchReport.js)
      civ.alive = false;
      for (const u of this.units.values()) if (u.owner === civ.id) { u.hp = 0; this.units.delete(u.id); }
      for (const b of [...this.buildings.values()]) if (b.owner === civ.id) this.loseBuilding(b);
      for (const s of this.sites) if (s.owner === civ.id) { s.owner = -1; s.claimedAt = -1; s.tier = 1; }
      this.roadProjects = this.roadProjects.filter((p) => p.owner !== civ.id);   // review S: a fallen player's works stop
      this.refreshTerritory();
      this.notify(-1, `${civ.name} has fallen.`, { kind: 'fall' });
    }
    // the Blight modes decide their own outcome (horde.js); in an Outbreak the normal rules apply without The Blight
    if (this.horde && hordeOutcome(this)) return;
    const alive = this.civs.filter((c) => c.alive && !c.horde);
    const teams = new Set(alive.map((c) => c.team));
    if (teams.size <= 1) {
      if (alive.length) this.endGame(alive[0], this.civs.some((c) => c.concede) ? 'Surrender' : 'Military Domination');
      else {
        this.over = true;
        this.winner = { civ: -1, name: 'Draw', how: 'Both sides lost command' };
        this.revealAtEnd();   // fb/cinecam
        // the post-match summary shows the same table on a draw (REQUESTS.md, ui)
        this.outbox.push([-1, { t: 'over', winner: this.winner, stats: this.civs.filter((c) => !c.isRebel).map((c) => this.civSummary(c)), report: this.overReport() }]);
      }
      return;
    }
    // 0.8.1 (user): the Decisive Domination rule is gone; a 'domination' match ends by eliminating every rival
    if (this.scenario === 'domination') return;
    const objectives = this.scenario === 'operation' ? this.sites.filter((s) => s.kind === 'metro') : this.sites.filter((s) => s.slots);
    if (!objectives.length) return;
    for (const team of teams) {
      const count = objectives.filter((s) => s.owner >= 0 && this.civs[s.owner].team === team && !s.contested).length;
      this.teamHold[team] = count > objectives.length / 2 ? this.teamHold[team] + 1 : 0;
      if (this.teamHold[team] >= (this.scenario === 'operation' ? 80 : 105)) {
        this.endGame(alive.find((c) => c.team === team), this.scenario === 'operation' ? 'Operation secured' : 'Territorial Control');
        break;
      }
    }
  }

  /** fb/matchreport: the end-of-match report for the game-over message (matchReport.reportWire; game.js endGame). */
  overReport() {
    const wire = reportWire(this);
    // fb/cinecam: the recap's beats get their footage; a failure only costs the footage (the recap films the final map)
    try { attachReplay(this, wire); } catch { if (this.replay) this.replay.out = null; }
    return wire;
  }
  /** fb/cinecam: once per snapshot round (Game.snapshots): the recap's footage (matchReplay.js). */
  replayRound(share) { replayRound(this, share); }

  /** fb/cinecam: the match is over; every side sees the whole map from the final snapshot on (the recap films every front). */
  endGame(civ, how) { super.endGame(civ, how); if (this.over) this.revealAtEnd(); }
  revealAtEnd() { for (const c of this.civs) { c.visible?.fill?.(1); c.detect?.fill?.(1); c.explored?.fill?.(1); } }

  civSummary(c) {
    const sites = this.sites.filter((s) => s.owner === c.id && headquarters(this, s)?.done).length;
    return { id: c.id, name: c.name, team: c.team, alive: c.alive, cities: sites, age: c.age, kills: c.kills,
      casualties: c.casualties, posture: c.aiPlan?.state, score: sites * 40 + c.kills * 3,
      // game-over stats (REQUESTS.md, ui): units produced, structures completed and lost, income gathered (materials + energy)
      unitsBuilt: c.unitsBuilt || 0, buildingsBuilt: c.buildingsBuilt || 0, buildingsLost: c.buildingsLost || 0, resources: Math.round(c.gathered || 0) };
  }

  point(raw, tile) {
    if (raw && Number.isFinite(raw.x) && Number.isFinite(raw.z) && Math.abs(raw.x) < 10000 && Math.abs(raw.z) < 1000) {
      const point = { x: wrapX(raw.x), z: raw.z };
      if (tileAt(point.x, point.z) >= 0) return point;
    }
    if (Number.isInteger(tile) && tile >= 0 && tile < N) return centerOf(tile);
    return null;
  }

  command(civId, cmd) {
    applyUnitRules(this.rules);
    const civ = this.civs[civId];
    if (!civ?.alive || this.over) return { error: 'Your faction is no longer active.', code: 'inactive' };
    // 2026-12-23: the Support Truck became the Repair Drone Team; an older replay's or client's truck orders (train, queue,
    // upgrade) name the team instead (repairDrones.js)
    if (cmd.unit === 'supply_truck' || cmd.type === 'supply_truck') {
      const to = (k) => k === 'supply_truck' ? 'repair_drone_team' : k;
      cmd = { ...cmd, unit: to(cmd.unit), type: to(cmd.type) };
    }
    // base engineers (u.auto) are automatic: player and AI orders never move them
    const p = this.point(cmd.point || cmd, cmd.tile), group = ownedUnits(this, civ, cmd.units).filter((u) => !u.auto && !ACTION_UNITS[u.type].drone);   // + repair drones (2026-12-23)
    if (['move', 'capture', 'attack', 'hold', 'withdraw', 'deploy', 'collect'].includes(cmd.c)) for (const u of group) {
      u.supportTask = null; u.enter = 0;
      // Pass 3: a field order replaces a queued group route; fb/qamove (user: "the shift click objective captures still
      // don't work"): a Shift-queued one goes after it (assign). Clearing it lost the first order of every member of a
      // large group still waiting for its route, so the second capture of a quick Shift-click pair was the only one done.
      if (u.groupJob && !(cmd.queue === true && QUEUES_AFTER_JOB.has(cmd.c))) u.groupJob = 0;
      // W4: a garrisoned squad given a field order steps out first ('hold' keeps it inside)
      if (u.inside && cmd.c !== 'hold') leaveBuilding(this, u);
    }
    const site = this.siteById.get(cmd.site) || this.siteById.get(this.buildings.get(cmd.id)?.site);
    switch (cmd.c) {
      case 'move': {
        if (cmd.drive === true) return driveOrder(this, group, p, cmd.stop === true, cmd.dir);
        if (!p) return { error: 'Choose a destination.', code: 'no_point' };
        // VISION (2026-11-20): an order into undiscovered ground never says whether it can be reached (moveGroup opts.unknown)
        const unknown = !civ.explored[tileAt(p.x, p.z)];
        const moved = moveGroup(this, group, p, { mode: cmd.attackMove ? 'assault' : 'move', queue: cmd.queue === true, ...(unknown && { unknown: true }) });
        if (unknown && moved.error) return group.length ? {} : moved;
        // NAV_BRIDGES.md: some vehicles of the group stayed behind for want of a bridge
        if (moved.note && civ.human) this.notify(civ.id, moved.note, { kind: 'unit', quiet: true, tile: tileAt(p.x, p.z) });
        return moved;
      }
      case 'collect': return collectOrder(this, civ, group, cmd.cache, cmd.queue === true);
      case 'capture': {
        // 0.10.1 (user: "you can't send troops to cities you haven't seen yet to claim"): every site is on every player's
        // map from the first sync (fogBase.js, a never-seen one as its neutral match-start record), so a capture order
        // is accepted for any site, seen or not. It was refused ('hidden') unless the site was in sight or in siteIntel.
        // Out of sight it is a move-and-claim: the answer reads nothing of the live site (owner, headquarters, structures,
        // defenders). Like a move into undiscovered ground (opts.unknown) it never says whether the zone can be reached
        // or is walled in; members with no route head for the nearest ground toward it. What is there is resolved on
        // arrival: a free zone is captured (captureStep), a held one is met in assault mode (the units fight).
        // The site is named by its public id only (cmd.site), never through a building id, which could probe for
        // structures out of sight.
        const target = this.siteById.get(cmd.site);
        if (!target) return { error: 'Choose an objective to capture.', code: 'no_site' };
        const unseen = !civ.visible[target.tile];
        return moveGroup(this, group, target, { mode: 'assault', exact: true, queue: cmd.queue === true, capture: target.id, ...(unseen && { unknown: true }) });
      }
      case 'attack': {
        const target = this.units.get(cmd.target) || this.buildings.get(cmd.target);
        if (!target || !this.hostile(civ.id, target.owner) || !this.sees(civ, target)) return { error: 'Select a visible hostile target.', code: 'no_target' };
        const eligible = group.filter((u) => canEngage(u, target));
        if (!eligible.length) return { error: 'Selected weapons cannot engage that target.', code: 'cannot_engage' };
        let ordered = 0;
        const now = [];
        for (const u of eligible) {
          if (cmd.queue === true && (u.goal || u.attack || u.airOrder || u.groupJob)) {
            if (u.orders.length < 8) { u.orders.push({ kind: 'attack', target: target.id }); ordered++; }
            continue;
          }
          u.orders.length = 0;
          stopUnit(this, u);
          u.mode = 'assault';
          u.attack = target.id; u.pursuit = null;
          u.airOrder = null;
          ordered++; now.push(u);
        }
        attackOrder(this, now, target);   // fb/qamove: the members further off march there as one group

        return ordered ? {} : { error: 'The order queue is full.', code: 'queue_full' };
      }
      case 'deploy': {
        const points = (Array.isArray(cmd.points) ? cmd.points : []).slice(0, 96).map((v) => this.point(v)).filter(Boolean);
        if (points.length < 2) return { error: 'Draw a battle line.', code: 'no_line' };
        return deployLine(this, group, points, { mode: cmd.behavior === 'attackMove' ? 'assault' : 'guard', reverse: cmd.reverse === true,
          unknown: (q) => !civ.explored[tileAt(q.x, q.z)],   // VISION: no reachability answer for undiscovered ground
          preview: cmd.preview === true, queue: cmd.queue === true });
      }
      case 'stance': {
        // {c:'stance', units, stance:'aggressive'|'defensive'|'holdFire'}; current orders continue
        if (!STANCES.includes(cmd.stance)) return { error: 'Choose aggressive, defensive or hold fire.', code: 'bad_stance' };
        if (!group.length) return { error: 'Select units to set a stance.', code: 'no_units' };
        for (const u of group) { u.stance = cmd.stance; u.pursuit = null; }
        return { stance: cmd.stance, units: group.length };
      }
      case 'reach':
        if (!p) return { error: 'Choose a destination.', code: 'no_point' };
        // VISION (2026-11-20): reachability of undiscovered ground is unseen terrain: always answered "reachable"
        if (!civ.explored[tileAt(p.x, p.z)]) return { reply: { t: 'ack', reach: { ok: true, all: true, reachable: group.length, units: group.length, reason: null, unknown: true } } };
        return reachQuery(this, group, p, cmd.move);
      case 'hold':
      case 'fortify':
        for (const u of group) { u.orders.length = 0; u.attack = null; u.target = 0; u.airOrder = null; u.braced = true; u.pursuit = null; stopUnit(this, u); u.mode = 'guard'; }
        return {};
      case 'withdraw': {
        const back = p || this.sites.filter((s) => s.slots && s.owner === civ.id && headquarters(this, s)?.done)
          .sort((a, b) => group.length ? distance(a, group[0]) - distance(b, group[0]) : a.id - b.id)[0];
        return back ? moveGroup(this, group, back, { mode: 'move' }) : { error: 'Choose a retreat point.', code: 'no_point' };
      }
      case 'establish': return establish(this, civ, site);
      case 'baseBuild': return construct(this, civ, site, cmd.type, cmd.slot ?? cmd.tile);
      case 'fieldBuild': return constructDefense(this, civ, cmd.type, p, false, cmd.yaw);
      case 'fieldPreview': return constructDefense(this, civ, cmd.type, p, true, cmd.yaw);
      case 'baseDefenses': return fortifyBase(this, civ, site);
      case 'raiseWalls': return raiseBaseWalls(this, civ, site);   // fb/citywalls
      case 'roadBuild': {
        const stroke = (Array.isArray(cmd.points) ? cmd.points : []).slice(0, 96);
        const samples = stroke.length <= 12 ? stroke : Array.from({ length: 12 }, (_, i) => stroke[Math.round(i * (stroke.length - 1) / 11)]);
        // fb/infra: the Infrastructure tool's road quality, bridge type and one-click river crossing
        return roadBuild(this, civ, samples.map((v) => this.point(v)).filter(Boolean), cmd.preview === true,
          { quality: cmd.quality, bridge: cmd.bridge, crossing: cmd.crossing === true, snap: cmd.snap !== false });
      }
      case 'trenchWorld': {
        const points = (Array.isArray(cmd.points) ? cmd.points : []).slice(0, 72).map((v) => this.point(v)).filter(Boolean);
        return points.length >= 2 ? trenchLine(this, civ, points, cmd.reverse === true, cmd.preview === true) : { error: 'Draw a trench line.', code: 'no_line' };
      }
      case 'wireLine': return { error: 'Barbed wire is no longer built.', code: 'removed' };   // artaudit 2026-12-23: an older client
      case 'advance': return advanceBase(this, civ, site);
      case 'research': return startUpgrade(this, civ, cmd.tech, cmd.id || 0);
      case 'cancelResearch': return cancelUpgrade(this, civ, cmd.tech);
      // W1 production commands (docs/gameplay-overhaul/PRODUCTION_SCHEDULER.md); legacy forms keep working
      case 'batchTrain': return train(this, civ, cmd.buildings, cmd.unit ?? cmd.type, cmd.count, cmd.policy === 'each', cmd.priority);
      case 'train': return train(this, civ, Array.isArray(cmd.ids) ? cmd.ids : [cmd.id ?? cmd.building], cmd.type ?? cmd.unit, cmd.count ?? 1, false, cmd.priority);
      case 'cancelTrain': return cmd.index == null && (cmd.type ?? cmd.unit) != null
        ? cancelProduction(this, civ, cmd.id ?? cmd.building, cmd.type ?? cmd.unit, cmd.all === true || cmd.count === 'all' ? 'all' : cmd.count ?? 1)
        : cancelTraining(this, civ, cmd.id ?? cmd.building, cmd.index ?? 0);
      case 'setPriority': return setPriority(this, civ, cmd.id ?? cmd.building, cmd.type ?? cmd.unit, cmd.priority);
      case 'clearQueue': return clearQueue(this, civ, cmd.id ?? cmd.building);
      case 'pauseTrain': return pauseProduction(this, civ, cmd.id ?? cmd.building, cmd.type ?? cmd.unit, cmd.on !== false);
      case 'repeat': return setRepeat(this, civ, cmd.id ?? cmd.building, cmd.unit ?? cmd.type ?? null);
      case 'detach': {
        const ids = new Set(group.map((u) => u.id));
        for (const roster of civ.groups.values()) roster.units = roster.units.filter((id) => !ids.has(id));
        for (const u of group) u.formation = 0;
        return {};
      }
      case 'group': {
        const id = cmd.group;
        if (!Number.isInteger(id) || id < 1 || id > 9) return { error: 'Choose a control group from 1 to 9.', code: 'bad_group' };
        civ.groups.set(id, { id, units: group.map((u) => u.id) });
        return {};
      }
      case 'rallyGroup': {
        if (!civ.groups.has(cmd.group)) return { error: 'Save a control group first.', code: 'no_group' };
        const ids = Array.isArray(cmd.buildings) ? cmd.buildings.slice(0, 40) : [];
        for (const id of ids) {
          const b = this.buildings.get(id);
          if (b?.owner === civ.id && b.done && ACTION_BUILDINGS[b.type].trains) b.rallyGroup = cmd.group;
        }
        return {};
      }
      case 'repair': return repairFacility(this, civ, cmd.id);
      // W4 garrisons (actionGarrison.js): enter, step out, exit rally point
      case 'garrison': return garrisonCommand(this, civ, group, cmd.building ?? cmd.id);
      case 'ungarrison': return ungarrisonCommand(this, civ, cmd.building ?? cmd.id, cmd.all === true ? null : cmd.units);
      case 'garrisonRally': return garrisonRally(this, civ, cmd.building ?? cmd.id, cmd.clear === true ? null : this.point(cmd.point || cmd, cmd.tile));
      case 'demolish': return demolish(this, civ, cmd.id);
      case 'cancelConstruction': return cancelConstruction(this, civ, cmd.id ?? cmd.building);
      case 'cancelProject': return cancelProject(this, civ, cmd.id ?? cmd.building);   // R53: era level, HQ tier, missile (refunded)
      case 'rally': {
        if (!p) return { error: 'Choose a rally point.', code: 'no_point' };
        const ids = Array.isArray(cmd.buildings) ? cmd.buildings.slice(0, 40) : [cmd.id ?? cmd.building];
        // rally action: {action:'move'|'attackMove'} or {attackMove:bool}; unspecified keeps the old attack-move
        const rallyMode = cmd.action === 'move' || cmd.attackMove === false && cmd.action !== 'attackMove' ? 'move' : 'assault';
        let count = 0;
        for (const id of ids) {
          const b = this.buildings.get(id);
          if (b?.owner === civ.id && b.done && ACTION_BUILDINGS[b.type].trains) { b.rally = p; b.rallyMode = rallyMode; count++; }
        }
        return count ? {} : { error: 'Select production facilities.', code: 'no_facility' };
      }
      case 'ability': return useAbility(this, civ, group, cmd.ability, p);
      case 'patrol': return patrolCommand(this, civ, group, cmd);
      case 'airMission': {
        const air = group.filter((u) => ACTION_UNITS[u.type].air);
        if (!air.length) return { error: 'Select aircraft.', code: 'no_aircraft' };
        // R14 (2026-12-18): {mission:'return', base?} lands at the clicked own airfield / headquarters when it can take them
        if (cmd.mission === 'return') { for (const u of air) returnToBase(this, u, null, Number.isInteger(cmd.base) ? cmd.base : 0); return { returning: air.length }; }
        if (cmd.mission === 'attack') return airAttack(this, civ, air, cmd, p);
        if (cmd.mission === 'escort') return airEscort(this, civ, air, cmd, p);   // airctl 2026-12-28: cover a friendly ground unit
        if (!p || !['patrol', 'scout', 'strike', 'intercept', 'support'].includes(cmd.mission)) return { error: 'Choose a flight objective.', code: 'no_point' };
        if (cmd.mission === 'patrol') return Number(cmd.radius) > 0 ? areaPatrol(this, civ, group, p, Number(cmd.radius)) : patrolCommand(this, civ, group, { points: [p] });
        let dispatched = 0;
        for (const u of air) {
          const d = ACTION_UNITS[u.type];
          if (cmd.mission === 'strike' && !d.weapon) continue;
          const result = moveGroup(this, [u], p, { mode: 'assault' });
          if (result.error) continue;
          u.airOrder = { kind: cmd.mission, point: p, phase: 0 };
          u.attack = null; u.run = null;
          dispatched++;
        }
        return dispatched ? { dispatched } : { error: 'Selected aircraft cannot perform that mission.', code: 'cannot_engage' };
      }
      case 'upgradeBuilding': return upgradeBuilding(this, civ, cmd.id);
      case 'unitUpgrade': return unitUpgrade(this, civ, cmd.id ?? cmd.building, cmd.unit ?? cmd.type);   // fb/upgrade1: one upgrade per unit
      case 'engineerUpgrade': return engineerUpgrade(this, civ, site);
      case 'centreTurret': return centreTurret(this, civ, site);
      case 'perimeterUpgrade': return perimeterUpgrade(this, civ, cmd.id ?? cmd.building, cmd.path);
      case 'perimeterTurret': return slotTurret(this, civ, cmd.site, cmd.slot);   // fb/turrets: a turret on an empty defence slot
      case 'outpostBuild': return { error: 'Outposts have left the game.', code: 'removed' };   // fb/nooutpost 2026-12-24
      case 'upgradeDefenses': return upgradeDefenses(this, civ, site);
      case 'terrain': {
        // brush stroke: {points:[{x,z}…], radius}; legacy: a single point / tile
        const stroke = Array.isArray(cmd.points) ? cmd.points.slice(0, 72).map((v) => this.point(v)).filter(Boolean) : null;
        return terrainOrder(this, civ, cmd.op, p, cmd.preview === true, stroke, Number(cmd.radius), cmd.amount == null ? 1 : Number(cmd.amount));
      }
      case 'blightPick': return blightPick(this, civ, cmd.i ?? cmd.index);   // blightally: a breather reward (hordeRewards.js)
      case 'missileBuild': return missileCommand(this, civ, cmd.id, null);
      case 'missileLaunch': return p ? missileCommand(this, civ, cmd.id, p) : { error: 'Choose a strategic target.', code: 'no_point' };
      case 'sandbox': return this.sandbox && cmd.op === 'scenario' ? this.stageScenario(cmd.key) : { error: 'This action requires the combat sandbox.', code: 'unavailable' };
      default: return { error: 'This command is unavailable in the action RTS ruleset.', code: 'unavailable' };
    }
  }

  stageScenario(key) {
    if (typeof key === 'string' && key.startsWith('polish')) return stagePolish(this, key);   // dev capture staging (devPolishScenario.js)
    if (key === 'fbshots') return stageFeedback(this);   // dev capture staging (devFeedbackScenario.js)
    if (key === 'fbmire') return stageMire(this);   // shots2 2026-12-20: the Mire, the Worm and Spore Spires (needs objective 'horde')
    if (key === 'fbfx') return stageFx(this);   // blightfx 2026-12-22: the Mire hurt (craters, MG lanes, fire line; needs objective 'horde')
    if (key === 'fbmoves') return stageMoves(this);   // miremoves 2026-12-22: the Mire's moves, forced in turn (needs objective 'horde')
    if (key === 'fbreward') return stageReward(this);   // blightally 2026-12-22: the breather reward picker (needs objective 'horde')
    if (key === 'fbclaim') return stageClaim(this);   // claimunseen 2026-12-20: a capture order on a never-seen site (fog on)
    if (key === 'fbupgrades') return stageUpgrades(this);   // fb/upgrade1 2026-12-28: upgraded units under fire, the base and barracks wheels
    if (key === 'fbqa') return stageQa(this);   // fb/qamove 2026-12-28: an idle army of 120 and two targets for the UI round (tools/qa-ui-round.ps1)
    if (key === 'fbcrater') return stageCrater(this);   // fb/groundfix 2026-12-29: tanks parked in craters by the base walls
    if (key === 'fbinfantry' || typeof key === 'string' && key.startsWith('fbinfantry@')) return stageInfantry(this, key);   // fb/infantryanim 2026-12-29: flinching, kneeling, digging-in squads and the foot-marks lane
    if (key === 'fbforest' || key === 'fbforestworn') return stageForestDrive(this, key);   // fb/forestdrive 2026-12-29: a tank column in a wood, a worn track network
    if (key === 'fbaircombat') return stageAirCombat(this);   // aircombat 2026-12-28: a bomber on a column, AA missiles against flares and chaff
    if (key === 'fbairflight') return stageAirFlight(this);   // airflight 2026-12-29: dogfights, jets on helicopters, the Warthog's gun run, SAM detonations
    if (key === 'fbbombrun') return stageBombRun(this);   // fb/bombchevron 2026-12-29: bomber runs beside a Black Tide gate lane (needs objective 'horde', a lane map)
    if (key === 'fbair') return stageAir(this);   // airctl 2026-12-28: an air wing over a ground column (the air control captures)
    if (key === 'fbarty') return stageArty(this);   // fb/jank 2026-12-27: a firing line (SP guns, mortar, tank, field gun) on a target group
    if (key === 'fbveh') return stageVehicles(this);   // vehicles 2026-12-22: every vehicle in a row (the realism pass)
    if (key === 'fbref') return stageRef(this);   // shoreline 2026-12-22: the reference views for visual reviews (a quiet sandbox, units on the coast)
    if (key === 'fbmev' || key === 'fbmevoff') return stageMapEvents(this, key);   // mapevents 2026-12-22: a storm (or the scene without it)
    if (key === 'fbturret' || key === 'fbturretoff') return stageTurrets(this, key);   // mapevents 2026-12-23: the turret choice pass
    if (key === 'fbrazed' || key === 'fbrazedold' || key === 'fbrazedfix') return stageRazed(this, key);   // destroyedbase 2026-12-23: a destroyed base (before / after / restored)
    if (key === 'fbruins') return stageRuins(this);   // ruins 2026-12-22: ruined cities of each kind, units for scale, damage bands on your base
    if (key === 'fbinfra') return stageInfra(this);   // fb/infra 2026-12-28: each road quality and bridge type, the river classes
    if (key === 'fbbridges') return stageBridges(this);   // worldart 2026-12-23: intact timber and paved bridges for the bridge captures
    if (key === 'fbroads') return stageCountryRoads(this);   // artaudit 2026-12-23: a country road network (paved, dirt, a river crossing) for the road captures
    if (key === 'fbrubble' || key === 'fbrubbleold') return stageRubble(this, key);   // fb/rubble 2026-12-25: ruins, rubble, wrecks and a battered field
    if (key === 'fbbattlefx' || key === 'fbbattlefxcollapse') return stageBattleFx(this, key);   // fb/battlefx 2026-12-25: destruction and a big battle with artillery
    if (typeof key === 'string' && key.startsWith('fbexit')) return stageExit(this, key);   // fb/unitexit 2026-12-28: units leaving their buildings, gates, hull tilt
    if (key === 'fbsamroof2' || key === 'fbsamroof3' || key === 'fbwallstide' || key === 'fbsitefog' || key === 'fbsitefogdone') return stageRcPolish(this, key);   // rcpolish 2026-12-28
    if (typeof key === 'string' && key.startsWith('fbwalls')) return stageWalls(this, key);   // fb/citywalls 2026-12-23: the city walls captures
    if (key === 'fbally') return stageAlly(this, key);   // fb/allybuild 2026-12-28: a teammate's base helped, your Tier III base without a wall (needs objective 'horde')
    if (typeof key === 'string' && key.startsWith('fbbase')) return stageBaseGround(this, key);   // fb/baseground 2026-12-26: your base at each tier (ground, roads, plots)
    if (key === 'fbconstruct') return process.env.SE_FB_DEFENCES === '1' ? stageDefences(this) : stageConstruct(this);   // fb/construct 2026-12-26: buildings and defences under construction
    if (key === 'fbflames' || key === 'fbfirelate') return stageFlames(this, key);   // fb/flames 2026-12-26: every fire in one place for the flame captures
    if (key === 'fbbldfire') return stageBuildingFire(this);   // fb/buildingfire 2026-12-29: buildings burning at every stage, a collapse, vehicle fires
    if (key === 'fbart') return stageArt(this);   // artaudit 2026-12-23: every facility, field structure, infantry type and aircraft for the art audit
    if (key === 'fbridge') return stageRidge(this);   // fb/cleanup 2026-12-22: aircraft crossing high ground (the client's slow terrain following)
    if (key === 'fbreadable') return stageReadable(this);   // fb/readable 2026-12-23: a big mixed fight (unit icons, team rings, counter tags)
    if (key === 'fbreport') return stageReport(this);
    if (key === 'fbrecap') return stageRecap(this);   // fb/cinecam 2026-12-28: three real fights, then the recap with its footage   // fb/matchreport 2026-12-22: a counter battle, an adaptation notice, then the match report
    const count = { rifles: 10, mixed: 20, armor: 18, artillery: 24, air: 24, strategic: 30, stronghold: 36, nuke: 30, large: 30, massive: 500, stress: 1000, tanks: 30, showcase: 36, review: 20, roads: 8 }[key];
    if (!Number.isInteger(count)) return { error: 'Unknown combat scenario.' };
    if (key === 'stronghold' || key === 'nuke') {   // 2026-12-13 'nuke': the same bases, the silo first and armed (nuke captures)
      // An explicit sandbox setup: developed bases and equipment can be inspected
      // alongside the real terrain, streets and authoritative combined-arms battle.
      const civ = this.civs[0], home = this.sites.find((s) => s.owner === civ.id && s.hq) || this.sites.find((s) => s.slots);
      const sites = this.sites.filter((s) => s.slots && (s.owner === civ.id || s.owner < 0))
        .sort((a, b) => distance(a, home) - distance(b, home)).slice(0, 3);
      const pending = key === 'nuke' ? ['advanced_lab', 'missile_silo', 'motor_works', 'power_plant', 'barracks', 'depot', 'airfield', 'heavy_weapons'] : ['motor_works', 'power_plant', 'airfield', 'heavy_weapons', 'advanced_lab', 'missile_silo', 'barracks', 'depot'];
      civ.age = 2; civ.res = { materials: 4500, energy: 1800 };
      for (const site of sites) {
        site.owner = civ.id; site.tier = 3;
        if (!site.hq) addFacility(this, civ, site, 'town', site.tile, { instant: true });
        for (const tile of openSlots(this, site)) {
          const type = pending.shift(); if (!type) break;
          addFacility(this, civ, site, type, tile, { instant: true });
        }
      }
    }
    this.units.clear();
    this.movers.clear();
    this.projectiles.clear();
    const center = this.sites.find((s) => s.kind === 'metro') || this.sites.find((s) => s.owner < 0);
    const roadsStaged = key === 'roads' ? stageRoads(this, center) : null;   // roads art: a road network and bridges to judge
    const rosters = {
      rifles: ['rifle_squad'], armor: ['tank', 'mech_infantry', 'anti_armor'], artillery: ['mortar_team', 'rifle_squad', 'sp_artillery'],
      air: ['helicopter', 'fighter', 'air_defense', 'recon_drone', 'bomber', 'jet_fighter'],   // 2026-12-19: + the fighter jet
      mixed: ['rifle_squad', 'scout_buggy', 'engineer', 'tank', 'mortar_team'],
      tanks: ['tank', 'rifle_squad', 'autonomous_tank', 'rifle_squad'],   // 2026-11-20 tank pass: main gun blasts and the coax MG
      // 2026-12-12 visual showcase (docs/agents/SHOWCASE.md): a combined-arms engagement for capture work
      // 2026-12-13 unit-art review: the wheeled vehicles, field gun, SP gun, IFV and drones side by side
      review: ['repair_drone_team', 'field_gun', 'missile_battery', 'air_defense', 'mech_infantry', 'sp_artillery', 'recon_drone', 'oneway_drone', 'armored_car', 'rifle_squad'],
      showcase: ['rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'mortar_team', 'rifle_squad', 'anti_armor', 'sp_artillery', 'rifle_squad', 'helicopter', 'armored_car', 'fighter'],
    };
    const types = rosters[key] || ['rifle_squad', 'rifle_squad', 'tank', 'armored_car', 'mortar_team', 'sp_artillery', 'helicopter', 'air_defense'];
    const ids = [[], []], cols = Math.ceil(Math.sqrt(count * 1.5));
    for (let side = 0; side < 2; side++) for (let i = 0; i < count; i++) {
      const x = wrapX(center.x + (side ? 1 : -1) * ((key === 'tanks' ? 2.3 : 3.8) + Math.floor(i / cols) * .51)), z = center.z + (i % cols - cols * .5) * .54;
      const type = types[(i + side) % types.length];
      const u = this.spawn(this.civs[side], type, { x, z }, .13) || this.spawn(this.civs[side], type, center, 2 + i * .017);
      if (!u) continue;
      u.yaw = side === 0 ? Math.PI * .5 : -Math.PI * .5;
      ids[side].push(u.id);
    }
    for (const id of ids[1]) this.units.get(id).mode = 'guard';
    this.refreshVisibility();
    if (key === 'stronghold' || key === 'nuke') {   // 2026-12-13 'nuke': the same bases, the silo first and armed (nuke captures)
      const civ = this.civs[0], home = this.sites.find((s) => s.owner === civ.id && s.hq);
      if (home) fortifyBase(this, civ, home);
      const point = { x: wrapX(center.x - 4.8), z: center.z };
      const trench = trenchLine(this, civ, [{ x: point.x, z: point.z - 1.8 }, { x: point.x, z: point.z + 1.8 }], false, false, { anywhere: true });
      if (!trench.error) {
        const infantry = ids[0].map((id) => this.units.get(id)).filter((u) => ACTION_UNITS[u.type].move === 'infantry').slice(0,3);
        moveGroup(this, infantry, point, { mode: 'guard' });
      }
    }
    if (key === 'nuke') for (const b of this.buildings.values()) if (b.owner === 0 && b.type === 'missile_silo') { b.missiles = 1; b.project = null; }
    return { reply: { t: 'ack', scenario: { name: key, arena: center.tile, A: ids[0], B: ids[1], roads: roadsStaged } } };
  }

  unitSnapshot(civ, view) {
    const units = [], wp = {};
    // extra[7] carried civ-wide equipment bits; none remain (troop upgrades removed 2026-11-19, Networked Command
    // 2026-11-20), so it is always 0 (kept so the record layout does not shift)
    // Scale Phase 2 (perf): inside game.snapshots() a record depends only on (unit, owner view, target shown), so each
    // variant is built once per round and the same array goes to every viewer (delta.js caches its JSON by identity).
    // Outside a round (direct calls) records are built per call, as before.
    // round 5: a snapshot-thread viewer outside a round (a welcome, a spectator's reset) gets a share of its own
    const share = this.snapShare ?? (view.soa ? { list: null, bld: new Map() } : null);
    // Scale Phase 2 (perf): binary viewers (view.flat, snapBinary.js) get each route preview as one flat Int32Array of
    // the same quantised points (x100, as round(p, 100) rounds them) instead of 18 small arrays per unit per round
    const flat = !!view.flat, wpq = flat ? {} : null;
    // Scale Phase 2 (perf, exact): sees() for a rival's unit on a tile this civ does not see is false (not allied, no
    // sandbox reveal, then !visible[tile]); that is most of the world for a fog-of-war viewer, so it is settled here
    // before the call. Same verdict as sees(): allied() is a === b or same team, as below.
    const vis = civ?.visible, myTeam = civ ? this.civs[civ.id]?.team : undefined, reveal = !!(this.sandboxReveal && civ?.human);
    if (share && view.soa) {
      // Scale Phase 2, round 5: the snapshot thread (server/snapPipeline.js). No JSON records: the round's unit table
      // (snapTable, every unit's record fields quantised once) plus this viewer's list of (slot, variant, route) entries,
      // made by the same filter as below. The binary unit section is encoded from them on the helper thread.
      const L = share.list ??= this.snapList();
      const T = L.soa ??= this.snapTable(L);
      const list = L.units, team = L.team, owner = L.owner, tile = L.tile, dead = L.dead, flags = L.flags, n = list.length, cid = civ?.id, god = !!view.god;
      const coarse = !god && !reveal && !!vis && myTeam !== undefined;
      const verify = !!this.snapVerify, vq = verify ? {} : null;
      let m = 0;
      for (let i = 0; i < n; i++) {
        const uo = owner[i];
        const mine = uo === cid, friend = mine || uo >= 0 && cid >= 0 && team[i] === myTeam && myTeam !== undefined;
        if (!god) {
          if (coarse && !mine && !vis[tile[i]] && !friend) continue;
          if (friend ? dead[i] === 1 : !this.sees(civ, list[i])) continue;
        }
        const own = mine || god;
        if (!own) { if (m === SOA_ENTS.length) SOA_ENTS = grow(SOA_ENTS); SOA_ENTS[m++] = i * 8; if (verify) units.push(L.r0[i] ??= this.unitRecord(list[i], false, false)); continue; }
        const u = list[i];
        let shown = false;
        if (flags[i] & 1) {
          let target = L.tgt[i];
          if (target === undefined) L.tgt[i] = target = this.units.get(u.target) || this.buildings.get(u.target) || null;
          shown = !!target && (god || this.sees(civ, target));
        }
        const route = (flags[i] & 2) !== 0;
        if (route) { let r = L.wpq[i]; if (r === undefined) { L.wpq[i] = r = this.routeFlatCached(u); T.routes.set(u.id, r); } }
        if (m === SOA_ENTS.length) SOA_ENTS = grow(SOA_ENTS);
        SOA_ENTS[m++] = i * 8 + (shown ? 2 : 1) + (route ? 4 : 0);
        if (verify) { units.push((shown ? L.r2 : L.r1)[i] ??= this.unitRecord(u, true, shown)); if (route) vq[u.id] = L.wpq[i]; }
      }
      // verify (tools/scale-bench.mjs --verify): the JSON records and previews too, for binaryEncoder's reference frames
      return verify ? { units, paths: {}, wp: {}, wpq: vq, ulist: SOA_ENTS.slice(0, m), usoa: T } : { units: [], paths: {}, wp: {}, ulist: SOA_ENTS.slice(0, m), usoa: T };
    }
    if (share) {
      // Scale Phase 2, round 4 (perf, exact): one pass over the units per round builds a dense list (same order as
      // this.units), each unit's owner team and slots for its three record variants; every viewer then walks the arrays
      // instead of the Map iterator plus a Map lookup per shown unit (unitSnapshot was ~45 % of snapshot time at 8k
      // units: 9 viewers x 8k units a round). Same filter, same records, same order.
      const L = share.list ??= this.snapList();
      const list = L.units, team = L.team, owner = L.owner, tile = L.tile, dead = L.dead, flags = L.flags, n = list.length, cid = civ?.id, god = !!view.god, units2 = units;
      const coarse = !god && !reveal && !!vis && myTeam !== undefined;
      for (let i = 0; i < n; i++) {
        const uo = owner[i];
        const mine = uo === cid, friend = mine || uo >= 0 && cid >= 0 && team[i] === myTeam && myTeam !== undefined;
        if (!god) {
          if (coarse && !mine && !vis[tile[i]] && !friend) continue;
          if (friend ? dead[i] === 1 : !this.sees(civ, list[i])) continue;   // sees(): an allied unit is seen while alive
        }
        const own = mine || god, u = list[i];
        let shown = false;
        if (own && flags[i] & 1) {
          let target = L.tgt[i];
          if (target === undefined) L.tgt[i] = target = this.units.get(u.target) || this.buildings.get(u.target) || null;
          shown = !!target && (god || this.sees(civ, target));
        }
        const recs = own ? shown ? L.r2 : L.r1 : L.r0;
        units2.push(recs[i] ??= this.unitRecord(u, own, shown));
        if (own && flags[i] & 2) {
          if (flat) { let r = L.wpq[i]; if (r === undefined) L.wpq[i] = r = this.routeFlatCached(u); wpq[u.id] = r; }
          else { let r = L.wp[i]; if (r === undefined) L.wp[i] = r = unitRoute(u); wp[u.id] = r; }
        }
      }
      return flat ? { units, paths: {}, wp, wpq } : { units, paths: {}, wp };
    }
    for (const u of this.units.values()) {
      if (!view.god) {
        if (!reveal && vis && myTeam !== undefined && u.owner !== civ.id && !vis[u.tile] && !(u.owner >= 0 && civ.id >= 0 && this.civs[u.owner]?.team === myTeam)) continue;
        if (!this.sees(civ, u)) continue;
      }
      const own = u.owner === civ.id || view.god;
      const target = own ? this.units.get(u.target) || this.buildings.get(u.target) : undefined;
      const shown = !!(own && target && (view.god || this.sees(civ, target)));
      {
        units.push(this.unitRecord(u, own, shown));
        if (own && u.path.length) { if (flat) wpq[u.id] = unitRouteFlat(u); else wp[u.id] = unitRoute(u); }
      }
    }
    return flat ? { units, paths: {}, wp, wpq } : { units, paths: {}, wp };
  }

  /** Scale Phase 2, round 4: a snapshot round's dense unit list (unitSnapshot): units in Map order, owner teams, record slots. */
  // Round 5 (perf, exact): also each unit's owner, tile, hp <= 0 and (flags) target set / path non-empty, read by every
  // viewer's filter from these arrays instead of from 8k unit objects per viewer (the filter was memory-bound). Float64
  // for owner / tile keeps an undefined or fractional value's comparisons as they were (NaN compares false).
  snapList() {
    const n = this.units.size, units = new Array(n), team = new Array(n);
    const owner = new Float64Array(n), tile = new Float64Array(n), dead = new Uint8Array(n), flags = new Uint8Array(n);
    let i = 0;
    for (const u of this.units.values()) {
      units[i] = u; team[i] = u.owner >= 0 ? this.civs[u.owner]?.team : undefined;
      owner[i] = u.owner; tile[i] = u.tile; dead[i] = u.hp <= 0 ? 1 : 0; flags[i] = (u.target ? 1 : 0) | (u.path.length ? 2 : 0);
      i++;
    }
    return { units, team, owner, tile, dead, flags, r0: new Array(n), r1: new Array(n), r2: new Array(n), wp: new Array(n), wpq: new Array(n), tgt: new Array(n) };
  }

  /**
   * Scale Phase 2, round 4 (perf, exact): unitRouteFlat across snapshot rounds. The flat preview depends only on the first 18
   * points of u.path; points are never changed in place, and a path array changes only by shift / push / a new array, so
   * the same array with the same length and the same first and last point objects holds the same first 18 points. The
   * cached Int32Array is shared read-only (the binary encoder keeps it as the client's copy and compares it).
   */
  routeFlatCached(u) {
    const cache = this.wpqCache ??= new Map(), p = u.path, n = p.length;
    const c = cache.get(u.id);
    if (c && c.path === p && c.len === n && c.first === p[0] && c.last === p[n - 1]) return c.a;
    const a = unitRouteFlat(u);
    if (c) { c.path = p; c.len = n; c.first = p[0]; c.last = p[n - 1]; c.a = a; }
    else cache.set(u.id, { path: p, len: n, first: p[0], last: p[n - 1], a });
    if (cache.size > this.units.size * 2 + 1024) for (const id of cache.keys()) if (!this.units.has(id)) cache.delete(id);
    return a;
  }

  /** A unit record's flags field [8] (unitRecord, snapTable). */
  unitFlags(u, d) {
    return (this.time - u.lastCombat < 1.5 ? 1 : 0) | (u.blocked > 9 ? 16 : 0) | (d.cat === 'artillery' && !u.goal ? 64 : 0) | (u.waitingCrossing ? 128 : 0) | (u.assisting ? 256 : 0) |
      (u.deployed ? 512 : 0) | (u.setupUntil ? 1024 : 0) | (u.braced && !u.goal ? 2048 : 0) | (u.auto || d.drone ? 4096 : 0) | (u.inside ? 16384 : 0) | behaviourBits(u, this.time);   // bits 17-21: posture + suppression (behaviour.js)
  }

  /** Scale Phase 2, round 5: a wire string's id in the match's append-only table (snapTable; 0 = null / undefined). */
  snapGid(s) {
    const T = this.snapStrings ??= { map: new Map(), list: [null] };
    if (s == null) return 0;
    let g = T.map.get(s);
    if (g === undefined) { g = T.list.length; T.map.set(s, g); T.list.push(s); }
    return g;
  }

  /**
   * Scale Phase 2, round 5: the snapshot round's unit table for the snapshot thread (snapBinary.js SOA layout): per unit
   * in snapList order, every field its three record variants carry, quantised as the binary encoder quantises the
   * JSON record (Math.round(round(v, s) * s) === Math.round(v * s)). Built once per round, sent to the helper thread
   * (snapPipeline.js); `routes` collects the route previews (unit id -> flat Int32Array) the round's viewers refer to.
   */
  snapTable(L) {
    const list = L.units, n = list.length, K = SOA_K;
    const buf = this.snapPool?.take(n * K) ?? new Int32Array(n * K);
    const time = this.time;
    for (let i = 0; i < n; i++) {
      const u = list[i], d = ACTION_UNITS[u.type], b = i * K, ah = this.ahead(u);
      buf[b] = u.id; buf[b + 1] = u.owner; buf[b + 2] = this.snapGid(u.type); buf[b + 3] = u.tile;
      buf[b + 4] = Math.round(u.hp / u.maxHp * 100); buf[b + 5] = this.unitFlags(u, d);
      buf[b + 6] = STANCES.indexOf(stanceOf(u)); buf[b + 7] = Math.min(3, Math.floor(u.kills / 4));
      buf[b + 8] = Math.round((ah ? wrapX(u.x - u.vx * ah) : u.x) * 1000); buf[b + 9] = Math.round((ah ? u.z - u.vz * ah : u.z) * 1000); buf[b + 10] = Math.round(u.yaw * 1000);
      buf[b + 11] = Math.round(u.vx * 100); buf[b + 12] = Math.round(u.vz * 100); buf[b + 13] = Math.round((u.altitude || 0) * 1000);
      buf[b + 14] = kitBits(u) | 0; buf[b + 15] = menOf(u) | 0;
      buf[b + 16] = this.snapGid(u.mode); buf[b + 17] = Math.round(Math.max(0, u.abilityReady - time) * 2); buf[b + 18] = u.target || 0;
      if (d.air) { soaAir(buf, b + 19, airWire(u, false, this)); soaAir(buf, b + 27, airWire(u, true, this)); }
      else { for (let j = 19; j < 35; j++) buf[b + j] = 0; }
    }
    // strings: the match's string table (snapGid), append-only; the pipeline sends the helper what it has not seen yet
    return { buf, n, routes: new Map(), strings: (this.snapStrings ??= { map: new Map(), list: [null] }).list };
  }

  /**
   * Round 6 (adaptive tick rate): seconds a unit's motion runs ahead of game time (a cruiser's parity step moves it
   * through the next step too, actionOrders.unitMotion). Snapshots show it where it is at game time (back along its
   * velocity), so every unit in a snapshot is stamped with the same time and the client's interpolation stays even.
   */
  ahead(u) { return u.motionTo > this.tickN ? (u.motionTo - this.tickN) * DT : 0; }

  // one unit's wire record (a fresh array: shared records must never be changed after they are built)
  unitRecord(u, own, shown) {
    const d = ACTION_UNITS[u.type], ah = this.ahead(u);
    return [u.id, u.owner, u.type, u.tile, -1, 0, Math.round(u.hp / u.maxHp * 100), 100,
      this.unitFlags(u, d),
      own ? u.mode : null, STANCES.indexOf(stanceOf(u)), shown ? u.target : 0, 0, 100, Math.min(3, Math.floor(u.kills / 4)), 0, 0, 0,
      d.air ? airWire(u, own, this) : null, -1,
      [round(ah ? wrapX(u.x - u.vx * ah) : u.x, 1000), round(ah ? u.z - u.vz * ah : u.z, 1000), round(u.yaw, 1000), round(u.vx), round(u.vz), own ? round(Math.max(0, u.abilityReady - this.time), 2) : 0,
        round(u.altitude || 0, 1000), kitBits(u), menOf(u)]];   // extra[7]: the upgrade kit the client draws
  }

  // Pass 7 (perf): own perimeter defences / base engineers of a site. Inside a batch of siteWire calls (wireIndex !==
  // undefined: refreshVisibility's site loop, a viewer's site list) one pass over the buildings and units counts every
  // site at once instead of a pass per site; outside a batch the direct count, as before. Same numbers either way.
  /** fb/turrets: bitmask of a base's defence slots holding a piece (bit slot), from the batch index inside a batch. */
  slotMask(site, owner) {
    if (this.wireIndex !== undefined) return this.wireIx().ps.get(site + ':' + owner) || 0;
    let m = 0;
    for (const b of this.buildings.values()) if (b.site === site && b.owner === owner && b.perimeterSlot) m |= 1 << b.perimeterSlot;
    return m;
  }

  siteCount(kind, site, owner) {
    if (this.wireIndex === undefined) return kind === 'def' ? [...this.buildings.values()].filter((b) => b.site === site && b.owner === owner && b.perimeterSlot).length
      : [...this.units.values()].filter((u) => u.auto && u.home === site && u.owner === owner).length;
    return this.wireIx()[kind].get(site + ':' + owner) || 0;
  }

  /**
   * Pass 7 / Scale Phase 3: the per-batch index of siteWire's whole-list scans: perimeter defences and base engineers per
   * (site, owner), each site's occupied ring slots (openSlots) and the (site, owner) pairs with an anti-aircraft perimeter
   * defence (baseAirCover). Built on first use in a batch; the batch is one snapshot round (shared by every viewer) or
   * one refreshVisibility site loop. Nothing changes buildings or units inside a batch.
   */
  wireIx() {
    let ix = this.wireIndex;
    if (!ix) {
      ix = this.wireIndex = { def: new Map(), eng: new Map(), slots: new Map(), aa: new Set(), ps: new Map(), aaField: [] };
      for (const b of this.buildings.values()) {
        if (b.perimeterSlot) {
          const k = b.site + ':' + b.owner; ix.def.set(k, (ix.def.get(k) || 0) + 1);
          ix.ps.set(k, (ix.ps.get(k) || 0) | 1 << b.perimeterSlot);   // fb/turrets: the defence slots taken
          if (b.done && b.path === 'aa' && (b.level || 1) >= 2) ix.aa.add(k);
        }
        if (b.type === 'aa_battery') ix.aaField.push(b);   // fb/allybuild: AA Batteries that may cover a base (coversBase)
        if (b.slot) { let set = ix.slots.get(b.site); if (!set) ix.slots.set(b.site, set = new Set()); set.add(b.slot); }
      }
      for (const u of this.units.values()) if (u.auto) { const k = u.home + ':' + u.owner; ix.eng.set(k, (ix.eng.get(k) || 0) + 1); }
    }
    return ix;
  }

  /** openSlots(this, s), from the batch index when inside a batch (same list). */
  openSlotsWire(s) {
    if (this.wireIndex === undefined) return openSlots(this, s);
    const occupied = this.wireIx().slots.get(s.id), count = Math.min(7, 3 + (s.tier - 1) * 2);
    return s.slots.slice(0, count).filter((id) => !occupied?.has(id));
  }

  /** cityAA(s, this) = baseAirCover, from the batch index when inside a batch (same verdict). */
  airCoverWire(s) {
    if (this.wireIndex === undefined) return cityAA(s, this);
    if ((headquarters(this, s)?.gun || 0) >= 2) return true;
    const ix = this.wireIx();
    return ix.aa.has(s.id + ':' + s.owner) || ix.aaField.some((o) => coversBase(this, o, s));   // fb/allybuild
  }

  siteWire(s, civ, live, god = false) {
    const hq = headquarters(this, s);
    const own = s.owner === civ.id;
    return { id: s.id, tile: s.tile, x: s.x, z: s.z, name: s.name, kind: s.kind, base: !!s.slots, radius: s.radius, owner: s.owner,
      by: live ? s.by : -1, capture: live ? round(s.progress / s.captureTime * 100, 1) : 0, contested: live && s.contested, decaying: live && !!s.decaying,
      hq: hq?.id || 0, operational: !!hq?.done, build: hq ? round(hq.progress * 100, 1) : 0, tier: s.tier,
      defenseCount: own ? this.siteCount('def', s.id, civ.id) : undefined,
      dslots: own && s.slots && s.defSlots ? slotWire(this, s, this.slotMask(s.id, civ.id), onRoad) : undefined,   // fb/turrets: the empty defence slots
      slots: own && s.slots ? this.openSlotsWire(s) : undefined, capacity: s.slots ? Math.min(7, 3 + (s.tier - 1) * 2) : undefined,
      defenseLevel: s.slots ? s.defenseLevel || 1 : undefined,
      wall: s.slots && s.wall ? s.wall : undefined, wallBreaches: own && s.wall ? wallBreaches(this, s) : undefined,   // fb/citywalls
      aa: s.slots && this.airCoverWire(s) ? 1 : undefined, founded: s.founded ? 1 : undefined,
      engineers: own && s.slots ? this.siteCount('eng', s.id, s.owner) : undefined,
      ...(own && s.slots ? engineerWire(this, s) : {}),   // engQuota, engLevel, engNext (BASE_MENU_REWORK.md §5)
      // road spokes leaving the hub: hex directions (0-5, the server's NB order) of usable road edges at the
      // centre tile, where the country roads meet the ring road (actionMap.hubRoute keeps roads on spokes)
      gates: s.slots ? [0, 1, 2, 3, 4, 5].filter((d) => NB[s.tile * 6 + d] >= 0 && this.roads.usable(s.tile, NB[s.tile * 6 + d])) : undefined,
      ringVersion: s.ringVersion, developedAt: s.developedAt, visualTier: s.visualTier, tenure: Math.max(0, this.time - (s.claimedAt ?? this.time)),
      maturity: s.everEstablished ? s.maturityElapsed ?? Math.min(35, Math.max(0, this.time - s.developedAt)) : 0,
      // Historical foundations are public geometry once this site is discovered.
      // Occupancy and available construction slots remain owner-only information.
      parcels: s.parcels ? s.parcels.map((p) => [p.tile, p.x, p.z, p.yaw, p.id, p.tier, p.width, p.depth,
        own || god || civ.visible[p.tile] ? s.history?.[p.id]?.type || null : civ.siteIntel.get(s.id)?.parcels?.find((v) => v[4] === p.id)?.[8] || null]) : undefined,
      memory: !live, starting: s.start !== undefined,
      // a destroyed base (loseBuilding) until a headquarters stands there again: the tier of the HQ that fell
      razed: s.razedAt != null && !hq ? s.razedTier || 1 : undefined,
      // 2026-11-18 (ROADS_AND_CLAIMS.md): an own captured city without a headquarters shows its settlement price, the
      // claim road included ({ materials, energy, road: segments, to: base name }); the plan cached at capture time
      settle: own && s.slots && !s.hq ? this.settleWire(s, civ) : undefined,
      wallRubble: s.slots ? rubbleWire(s) : undefined, wallR: s.slots && s.wallR ? round(s.wallR, 1000) : undefined };   // fb/citywalls2: rubble in the wall's gaps (cityWalls.wallRubble)
  }

  settleWire(s, civ) {
    const plan = s.claimRoad?.owner === civ.id && s.claimRoad.edges.length ? s.claimRoad : null, cost = settlementCost(this, civ, plan);
    return { materials: cost.materials || 0, energy: cost.energy || 0, road: plan?.edges.length || 0, to: plan?.name || undefined };
  }

  viewerSnapshot(civ, view, full, econ) {
    const msg = super.viewerSnapshot(civ, view, full, econ);
    msg.pickups = visibleCaches(this, civ, view.god);
    if (this.horde) msg.horde = hordeWire(this, econ, full);   // BLIGHT survival mode: waves, hives, threats (horde.js)
    // review S: income accrues every tick (R22) but the full econ block goes out once a second; every 5 Hz
    // snapshot also carries the stockpile so the resource bar can count up smoothly between econ updates.
    if (!econ && civ) msg.res = { materials: Math.floor(civ.res.materials), energy: Math.floor(civ.res.energy) };
    // Pass 7: one siteWire index for the whole list; Scale Phase 3: for the whole snapshot round (every viewer)
    this.wireIndex = this.snapShare ? this.snapShare.wireIndex ?? null : null;
    // Scale Phase 2 (perf): a live site seen by a viewer that does not own it, with every parcel tile in its view, has the
    // same record for every such viewer (siteWire reads the viewer only through `own` and civ.visible of the parcels), so
    // it is built once per round and shared (delta.js keys its JSON once). Own sites, the god view and partly seen
    // parcels are built per viewer as before.
    const shareSites = this.snapShare ? this.snapShare.sites ??= new Map() : null;
    msg.sites = this.sites.flatMap((s) => {
      if (view.god || s.owner === civ.id || view.vis[s.tile]) {
        if (shareSites && !view.god && s.owner !== civ.id && (!s.parcels || s.parcels.every((p) => civ.visible[p.tile]))) {
          let r = shareSites.get(s.id);
          if (!r) shareSites.set(s.id, r = this.siteWire(s, civ, true, false));
          return [r];
        }
        return [this.siteWire(s, civ, true, view.god)];
      }
      const memory = civ.siteIntel.get(s.id);
      if (memory) return [{ ...memory, slots: undefined, by: -1, capture: 0, contested: false, decaying: false, memory: true }];
      // 0.8.1 Halo Wars fog (fogBase.js): a never-seen town shows as it was at match start (neutral, intact; shared record)
      const start = fogBaseOf(this)?.sites.get(s.id);
      return start ? [start] : [];
    });
    if (this.snapShare) this.snapShare.wireIndex = this.wireIndex;
    this.wireIndex = undefined;
    if (econ) msg.trenchWorld = [...this.fieldworks.values()].filter((f) => view.god || f.owner === civ.id || view.vis[f.tile])
      .map((f) => [f.tile, f.x, f.z, f.facing, trenchRoadMask(this, f.tile)]);
    return msg;
  }

  econSnapshot(civ, view) {
    const vis = view.vis, god = view.god;
    const buildings = [];
    // Scale Phase 2 (perf): inside game.snapshots() a building's record depends only on (building, own), so each variant
    // is built once per round and shared by every viewer (delta.js keys its JSON once per record). Never mutated after.
    const share = this.snapShare?.bld;
    for (const b of this.buildings.values()) {
      if (!god && b.owner !== civ.id && !vis[b.tile]) continue;
      const own = god || b.owner === civ.id;
      if (share) {
        let slot = share.get(b.id);
        if (!slot) share.set(b.id, slot = [null, null]);
        buildings.push(slot[own ? 1 : 0] ??= this.buildingRecord(b, own));
      } else buildings.push(this.buildingRecord(b, own));
    }
    return this.econRest(civ, view, buildings);
  }

  // one building's econ record (a fresh object: shared records must never be changed after they are built)
  buildingRecord(b, own) {
    {
      const site = this.siteById.get(b.site), q = b.queues?.length, p = b.project;
      return ({ id: b.id, o: b.owner, ty: b.type, t: b.tile, px: b.x, pz: b.z, yaw: b.yaw, hp: round(b.hp / b.maxHp * 100, 1),
        d: b.done ? 1 : 0, p: round(b.progress * 100, 1), st: b.state, lv: b.level, ea: b.era, ti: site?.tier || this.civs[b.owner].age + 1, slot: b.slot,
        pa: b.path, gn: b.gun || undefined, ps: b.perimeterSlot || undefined,   // (ol / pi, the outpost plot fields, left with the Outpost: fb/nooutpost)
        wl: b.wr !== undefined ? [round(b.wa, 10000), round(b.wh, 10000), round(b.wr, 1000), b.site, round(b.wcx, 1000), round(b.wcz, 1000)] : undefined,   // fb/citywalls: a wall piece's arc
        f: b.fire > 0 ? 1 : 0, a: b.done && (ACTION_BUILDINGS[b.type].materials || ACTION_BUILDINGS[b.type].energy || q) ? 1 : 0,
        ...(own ? { c: b.site, s: 1, ...(ACTION_BUILDINGS[b.type].trains ? productionWire(this, b) : { q: [], tr: 0 }),
          wk: p ? [p.kind === 'repair' ? 'r' : 'u', round((1 - p.left / p.total) * 100, 1)] : undefined, project: p?.kind,
          mi: b.missiles, rp: b.repeat, rg: b.rallyGroup, ra: b.rally ? [round(b.rally.x), round(b.rally.z), b.rallyMode === 'move' ? 0 : 1] : undefined, rc: 0,   // 2026-11-20: no repair buttons (engineers repair automatically)
          ug: b.ug, rs: b.upg ? [b.upg.kind, b.upg.key, b.upg.level, round((1 - b.upg.left / b.upg.total) * 100, 1)] : undefined, qo: b.order?.length ? b.order.slice(0, 20) : undefined,
          // W4 garrison: occupant unit ids in entry order (the first def.firingSlots fire) and the exit rally point
          gar: garrisonWire(this, b), ge: b.exitRally ? [round(b.exitRally.x), round(b.exitRally.z)] : undefined } : {}),
        // R23: a structural upgrade under way, seen by everyone (the scaffold rises in quarters): 1..4, else omitted
        bu: p && (p.kind === 'level' || p.kind === 'tier' || p.kind === 'perimeter' || p.kind === 'walls') ? Math.min(4, 1 + Math.floor((1 - p.left / (p.total || 1)) * 4)) : undefined });
    }
  }

  econRest(civ, view, buildings) {
    const vis = view.vis, god = view.god;
    if (!god && civ.seenB) for (const b of civ.seenB.values()) if (!vis[b.t]) buildings.push({ ...b, mem: 1 });
    const cities = this.sites.filter((s) => s.slots && s.hq && (god || s.owner === civ.id || vis[s.tile])).map((s) =>
      ({ id: s.id, o: s.owner, n: s.name, t: s.tile, ti: s.tier, r: s.tier, cap: s.start === s.owner ? 1 : 0 }));
    const ruins = god ? [...this.ruins].map(([tile, r]) => [tile, r.type, 0]) : [...civ.ruinIntel].map(([tile, type]) => [tile, type, 0]);
    const econ = {
      res: { materials: Math.floor(civ.res.materials), energy: Math.floor(civ.res.energy) }, rates: civ.rates, age: civ.age,
      capacity: armyCapacity(this, civ), techs: [...civ.techs], objective: this.scenario, hold: this.teamHold[civ.team],
      recovery: civ.recoveryUntil == null ? 0 : Math.max(0, Math.ceil(civ.recoveryUntil - this.time)), tutorialSite: this.tutorialSite,
      research: [...this.buildings.values()].filter((b) => b.owner === civ.id && b.project?.kind === 'upgrade')
        .map((b) => ({ key: b.project.key, progress: round((1 - b.project.left / b.project.total) * 100, 1) })),
      groups: [...civ.groups.values()].map((g) => ({ id: g.id, units: g.units.filter((id) => this.units.has(id)) })),
      // W4 / R6: the open multiplayer speed vote (speedVote.js, MULTIPLAYER_RULES.md), absent when none is open
      speedVote: voteWire(this),
      // polishai: the hostile AI's catch-up boost (+) or handicap (-) in percent, absent when none ({ b, n })
      aiScale: scaleWire(this, civ),
    };
    const civs = this.civs.map((c) => ({ id: c.id, name: c.name, color: c.color, team: c.team, alive: c.alive, human: c.human,
      ...(c.id === civ.id || god ? { age: c.age, summary: this.civSummary(c), posture: c.aiPlan?.state } : {}) }));
    // 2026-12-13 (nuke pass): strategic missiles in flight, for the launcher, anyone warned at launch (forces in the blast)
    // and anyone who sees the aim point: aim x/z, seconds left, total flight f, blast r, owner o, launch point ax/az
    // (`left` counts to the planned impact; an intercepted missile simply disappears). fz: live fallout zones [x, z, s left].
    const ms = [...this.projectiles.values()].filter((p) => p.strategic && (god || p.owner === civ.id || vis[p.to] || p.warn?.includes(civ.id)))
      .map((p) => ({ id: p.id, t: p.to, x: p.x, z: p.z, left: Math.max(0, round((p.land ?? p.arrive) - this.time)),
        f: p.land != null ? round(p.land - p.at) : undefined, r: p.radius, o: p.owner, ax: round(p.ax), az: round(p.az) }));
    const fz = this.fallout?.size ? [...this.fallout.values()].filter((z) => Array.isArray(z) && z[2] > this.time).map((z) => [round(z[0]), round(z[1]), round(z[2] - this.time)]) : undefined;
    // B: player construction projects the engineers are working through (roads and terrain works)
    const projects = this.roadProjects.filter((p) => !p.auto && (god || p.owner === civ.id)).map((p) => ({ id: p.id || 0, o: p.owner,
      kind: p.kind === 'terrain' ? 'terrain' : 'road', op: p.op, t: p.tile, tiles: p.kind === 'terrain' ? p.tiles : undefined,
      edges: p.kind === 'terrain' ? undefined : p.edges.map((e) => [e.a, e.b]), p: round((1 - p.left / (p.total || p.left || 1)) * 100, 1),
      q: p.quality, bk: p.bridgeKind }));   // fb/infra: the project's road quality and bridge type (the construction ghost)
    return { econ, buildings, cities, civs, ruins, bridges: bridgesFor(this, civ, vis), ms, fz, projects, mev: mevWire(this),   // mev: map events (mapEvents.js)
      bf: battlefieldSnapshot(this, vis, view.explored, civ.battlefieldMemory, god),
      ...(god && civ.aiPlan ? { actionPlan: civ.aiPlan } : {}) };
  }
}
