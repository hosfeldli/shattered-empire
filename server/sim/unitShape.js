// Scale Phase 3 (2026-12-12, server engine): one hidden class for every unit.
//
// Units used to start from the spawn literal and gain optional fields as systems first wrote them (stall ladder, convoy,
// posture, suppression, chase, cover, ...). In a running match the units then had ~80 different hidden classes, so
// every property read in the hot loops (unitMotion, combat, visibility, snapshots) went through megamorphic inline
// caches. makeUnit builds each unit from ONE object literal holding every known field (absent ones undefined), so all
// units created here share one hidden class with in-object fields.
//
// Undefined fields behave exactly like absent ones for every read in server/ (no 'in' / hasOwnProperty / Object.keys use
// on units), and JSON.stringify omits them, so saves and stateHash are unchanged apart from key ORDER: a unit's keys now
// follow UNIT_KEYS. restoreUnit keeps a restored unit in that same order (its hash equals the uninterrupted one's).
// A field not listed here still works (it is added to that unit as before); list it to keep the unit on the shared class.
export const UNIT_KEYS = Object.freeze(["id","owner","type","isUnit","x","z","tile","yaw","vx","vz","speed","hp","maxHp","radius","mode","goal","path","orders","lastCombat","readyAt","abilityReady","abilityUntil","blocked","target","kills","altitude","airBase","grounded","formation","waitingCrossing","pursuit","auto","home","job","paceMul","lossAt","groupJob","airOrder","attack","braced","coverAnchor","manned","tacticalResume","tacticalUntil","alignFacing","captureSite","captureWait","destinationFacing","convoy","convoySpeed","stall","stallAx","stallAz","stallWz","stallWx","stallBest","stuckReplans","blockedReplans","stuckEpisodes","navVer","goalBest","goalStall","crossWait","goalBx","goalBz","sideStep","wreckHeld","supportTask","enter","assisting","avoidSide","avoidUntil","src","ghostUntil","mods","stillAt","hiddenAt","jobAt","chaseFail","setupUntil","lossMen","posture","postureUntil","supp","suppAt","hitAt","shellCount","shelledAt","shellX","shellZ","hitFromX","hitFromZ","hitFromAt","deployed","scatterReady","coverReady","rocketReady","brokenResume","brokenUntil","brokeAt","retreatGoal","atgmReady","wreckPassUntil","fvx","fvz","fuel","stormHeld","onPad","hullReady","coaxReady","faceAt","turretYaw","hullSet","bingo","airResume","chase","bombardAt","skip","skipUntil","reverse","routeWait","routeFront","replanWant","retreatUntil","smokeReady","stance","inside","crossPassUntil","unstuckAt","pinnedUntil","sprintUntil","sprintReady","vet","airspeed","turnRate","vy","run","anchor","motionTo","airRuns","chargeAt","packUntil","grenadeReady","reactiveReady","flareReady","flameReady","snipeReady","samReady","haltAt","resupUntil","resupRof","dug","dogfight","aam","backUntil","drones","droneReady","lastLaunch","droneOf","droneJob","heliHold","wallAt","trenchPost","settle","pressedUntil","cmUsed","dfPhase","dfUntil","atBase"]);
const INDEX = new Map(UNIT_KEYS.map((k, i) => [k, i]));

/** A unit object with every UNIT_KEYS field in order, values from f (undefined where f has none). */
export function makeUnit(f) {
  return {
    id: f.id, owner: f.owner, type: f.type, isUnit: f.isUnit, x: f.x, z: f.z, tile: f.tile, yaw: f.yaw, vx: f.vx,
    vz: f.vz, speed: f.speed, hp: f.hp, maxHp: f.maxHp, radius: f.radius, mode: f.mode, goal: f.goal, path: f.path,
    orders: f.orders, lastCombat: f.lastCombat, readyAt: f.readyAt, abilityReady: f.abilityReady,
    abilityUntil: f.abilityUntil, blocked: f.blocked, target: f.target, kills: f.kills, altitude: f.altitude,
    airBase: f.airBase, grounded: f.grounded, formation: f.formation, waitingCrossing: f.waitingCrossing,
    pursuit: f.pursuit, auto: f.auto, home: f.home, job: f.job, paceMul: f.paceMul, lossAt: f.lossAt,
    groupJob: f.groupJob, airOrder: f.airOrder, attack: f.attack, braced: f.braced, coverAnchor: f.coverAnchor,
    manned: f.manned, tacticalResume: f.tacticalResume, tacticalUntil: f.tacticalUntil, alignFacing: f.alignFacing,
    captureSite: f.captureSite, captureWait: f.captureWait, destinationFacing: f.destinationFacing, convoy: f.convoy,
    convoySpeed: f.convoySpeed, stall: f.stall, stallAx: f.stallAx, stallAz: f.stallAz, stallWz: f.stallWz,
    stallWx: f.stallWx, stallBest: f.stallBest, stuckReplans: f.stuckReplans, blockedReplans: f.blockedReplans,
    stuckEpisodes: f.stuckEpisodes, navVer: f.navVer, goalBest: f.goalBest, goalStall: f.goalStall,
    crossWait: f.crossWait, goalBx: f.goalBx, goalBz: f.goalBz, sideStep: f.sideStep, wreckHeld: f.wreckHeld,
    supportTask: f.supportTask, enter: f.enter, assisting: f.assisting, avoidSide: f.avoidSide,
    avoidUntil: f.avoidUntil, src: f.src, ghostUntil: f.ghostUntil, mods: f.mods, stillAt: f.stillAt,
    hiddenAt: f.hiddenAt, jobAt: f.jobAt, chaseFail: f.chaseFail, setupUntil: f.setupUntil, lossMen: f.lossMen,
    posture: f.posture, postureUntil: f.postureUntil, supp: f.supp, suppAt: f.suppAt, hitAt: f.hitAt,
    shellCount: f.shellCount, shelledAt: f.shelledAt, shellX: f.shellX, shellZ: f.shellZ, hitFromX: f.hitFromX,
    hitFromZ: f.hitFromZ, hitFromAt: f.hitFromAt, deployed: f.deployed, scatterReady: f.scatterReady,
    coverReady: f.coverReady, rocketReady: f.rocketReady, brokenResume: f.brokenResume, brokenUntil: f.brokenUntil,
    brokeAt: f.brokeAt, retreatGoal: f.retreatGoal, atgmReady: f.atgmReady, wreckPassUntil: f.wreckPassUntil,
    fvx: f.fvx, fvz: f.fvz, fuel: f.fuel, stormHeld: f.stormHeld, onPad: f.onPad, hullReady: f.hullReady,
    coaxReady: f.coaxReady, faceAt: f.faceAt, turretYaw: f.turretYaw, hullSet: f.hullSet, bingo: f.bingo,
    airResume: f.airResume, chase: f.chase, bombardAt: f.bombardAt, skip: f.skip, skipUntil: f.skipUntil,
    reverse: f.reverse, routeWait: f.routeWait, routeFront: f.routeFront, replanWant: f.replanWant,
    retreatUntil: f.retreatUntil, smokeReady: f.smokeReady, stance: f.stance, inside: f.inside,
    crossPassUntil: f.crossPassUntil, unstuckAt: f.unstuckAt, pinnedUntil: f.pinnedUntil, sprintUntil: f.sprintUntil,
    sprintReady: f.sprintReady, vet: f.vet, airspeed: f.airspeed, turnRate: f.turnRate, vy: f.vy, run: f.run, anchor: f.anchor,
    motionTo: f.motionTo,   // Round 6 (adaptive tick rate): the last tick this unit's motion is integrated through (actionOrders.unitMotion)
    airRuns: f.airRuns, chargeAt: f.chargeAt, packUntil: f.packUntil,   // 2026-12-18 R14/R34: attack passes flown since the last rearm (actionAir AIR_RUNS)
    // R49 upgrade lines (actionUnitUpgrades): secondary weapon and passive cooldowns, entrenching, ammunition resupply
    grenadeReady: f.grenadeReady, reactiveReady: f.reactiveReady, flareReady: f.flareReady, flameReady: f.flameReady, snipeReady: f.snipeReady,
    samReady: f.samReady, haltAt: f.haltAt, resupUntil: f.resupUntil, resupRof: f.resupRof,
    dug: f.dug ?? 0,   // R51: dig-in level of a halted infantry squad (infantryBehaviour.digIn): 0 none, 1 foxholes, 2 a scrape line
    dogfight: f.dogfight, aam: f.aam,   // 2026-12-19 fighter jet (airSuperiority.js): the air target it is chasing, missiles fired this sortie
    backUntil: f.backUntil,   // 2026-12-19 AI follow-up: a wedged wheeled vehicle backs out until then (actionOrders BACK)
    drones: f.drones, droneReady: f.droneReady, lastLaunch: f.lastLaunch, droneOf: f.droneOf, droneJob: f.droneJob, wallAt: f.wallAt, trenchPost: f.trenchPost,   // fb/aitrench: an AI trench post (aiTrenches.js); drone: its team, its target; 2026-12-23 repair drone team (repairDrones.js): drones aloft, relaunch time, last launch
    heliHold: f.heliHold,   // fb/heli: an attack helicopter's firing spot {x, z, t, shots, side} while it lines up its shots (actionAir.lineUpStep)
    settle: f.settle ?? 0, pressedUntil: f.pressedUntil, cmUsed: f.cmUsed,
    dfPhase: f.dfPhase ?? 0, dfUntil: f.dfUntil ?? 0,   // airflight 2026-12-29: a fighter jet's dogfight phase (actionFlight.dogfightMove) and its end
    atBase: f.atBase ?? 0,   // airflight: 1 while an aircraft flies over its own airfield or headquarters (actionAir.airStep: no fuel burnt)   // aircombat: countermeasure salvos spent this sortie (countermeasures.js)   // fb/jank: ticks left easing out of other bodies after a halt; an ally behind is pressing on it until then (actionOrders)
  };
}

/**
 * A unit read back from a save (plain JSON object). When its keys follow UNIT_KEYS order (a unit made by makeUnit; any
 * unlisted extras after them, in their saved order) it is rebuilt on the shared class with the same key order; any other
 * unit (a Blight creature, an older save) is returned unchanged, so its JSON key order (and stateHash) is kept.
 */
export function restoreUnit(saved) { return reshape(saved, INDEX, makeUnit); }

function reshape(saved, index, make) {
  let last = -1, extra = false;
  for (const k in saved) {
    const i = index.get(k);
    if (i === undefined) { extra = true; continue; }
    if (extra || i < last) return saved;   // a listed key after an extra one, or out of order
    last = i;
  }
  const o = make(saved);
  if (extra) for (const k in saved) if (!index.has(k)) o[k] = saved[k];
  return o;
}

// ---- buildings (Scale Phase 3): the same for structures. A building made by addFacility had 8-14 hidden classes in a
// running match (perimeter slot, upgrade path, burst fire, camouflage stamps ... added on first write).
export const BUILDING_KEYS = Object.freeze(["id","owner","site","slot","type","tile","x","z","radius","hp","maxHp","done","progress","buildTime","yaw","queues","rally","readyAt","level","era","fire","lastCombat","missiles","project","state","perimeterSlot","path","upg","gun","ug","order","hitAt","hiddenAt","stillAt","burstLeft","burstTarget","grenadeReady","garrison","engineerAt","staffed","aaReadyAt","exitRally","outpost","plot","repeat","route","wcx","wcz","wr","wa","wh"]);
const B_INDEX = new Map(BUILDING_KEYS.map((k, i) => [k, i]));

/** A building object with every BUILDING_KEYS field in order, values from f (undefined where f has none). */
export function makeBuilding(f) {
  return {
    id: f.id, owner: f.owner, site: f.site, slot: f.slot, type: f.type, tile: f.tile, x: f.x, z: f.z,
    radius: f.radius, hp: f.hp, maxHp: f.maxHp, done: f.done, progress: f.progress, buildTime: f.buildTime,
    yaw: f.yaw, queues: f.queues, rally: f.rally, readyAt: f.readyAt, level: f.level, era: f.era, fire: f.fire,
    lastCombat: f.lastCombat, missiles: f.missiles, project: f.project, state: f.state,
    perimeterSlot: f.perimeterSlot, path: f.path, upg: f.upg, gun: f.gun, ug: f.ug, order: f.order, hitAt: f.hitAt,
    hiddenAt: f.hiddenAt, stillAt: f.stillAt, burstLeft: f.burstLeft, burstTarget: f.burstTarget,
    grenadeReady: f.grenadeReady, garrison: f.garrison, engineerAt: f.engineerAt, staffed: f.staffed,
    aaReadyAt: f.aaReadyAt, exitRally: f.exitRally, outpost: f.outpost, plot: f.plot, repeat: f.repeat,
    route: f.route,
    wcx: f.wcx, wcz: f.wcz, wr: f.wr, wa: f.wa, wh: f.wh   // fb/citywalls: a wall piece's arc (cityWalls.js, wallShape.js)
  };
}

/** restoreUnit for buildings: rebuilt on the shared class when its saved keys follow BUILDING_KEYS order, else unchanged. */
export function restoreBuilding(saved) { return reshape(saved, B_INDEX, makeBuilding); }
