import { T, aiLevel, aiProfile } from './constants.js';
import { NB, disk } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS, MISSILE_PROJECT, TIERS, trainsAt } from './actionDefinitions.js';
import { manDefence } from './aiTrenches.js';   // fb/aitrench (2026-12-24): defenders fight from the trenches
import { aiUpgrades } from './actionAIUpgrades.js';   // 2026-11-20 per-building upgrades (BASE_MENU_REWORK.md §8)
import { advanceBase, armyCapacity, canPay, construct, constructDefense, demolish, establish, facilitiesAt, fieldCost, fortifyBase, headquarters, openSlots, train,
  upgradeBuilding, settlementCost } from './actionBases.js';
import { aiArmyLimit, productionCommitment, queuedCount } from './actionProduction.js';
import { centerOf, distance, tileAt } from './actionNavigation.js';
import { GROUP_ROUTE } from './actionOrders.js';
import { aiOrders, allyClaim, bridgeToward, canReach, cutOff, enemyGrid, moveGroup, knownDefences, leavePicket, managePickets, nearAny, needsOrder, picketIds, runOperation, secureSite,
  pointAlong, programmeHold, routeAlong, routeClasses, routeStaging, runRaid, strategicProgram } from './actionAIOps.js';
import { aiEmergencyWorks, aiWorks, braceAxis } from './actionAIWorks.js';
import { rushAnswer, rushGuns, rushHolds, rushStage, rushStep, rushWatch, counterBar, RUSH } from './actionAIRush.js';
import { raidParty, styleNotice } from './actionAIStyles.js';
import { CRUSH, RUIN_MOVE_ON, SETTLE_FIRST, energyRich, keepsGenerators, keepsReserve, materialsList, ruinMoveOn, settleFirst } from './pacing.js';   // pacing (2026-12-22): settle captured cities, energy-rich build lists
import { lateClock } from './mapPace.js';   // aimatch (2026-12-22): per-map pacing (the late-game clock)   // aimatch (2026-12-22): recognisable match styles   // aimatch (2026-12-22): the answer to an early armoured push
import { blightFront, laneHold } from './horde.js';
import { blightDefend, fortifyGate, fortifyLanes } from './actionAIBlight.js';   // blightally (2026-12-22): sectors, layered lines, fall-back, lane works   // Blight lane maps: where to hold for the coming wave (2026-12-13, blight maps)
import { mireMoveReact } from './actionAIMireMoves.js';   // miremoves (2026-12-22): the counters to the Mire's moves   // Blight lane maps: where to hold for the coming wave (2026-12-13, blight maps)
import { aiTactics, battleForce } from './actionAITactics.js';   // round 3 (2026-12-13): flanks, support for pinned squads, pull-backs
import { ADAPT, adaptStep, opening as adaptiveOpening, patient, powers, probeIds, pushAllowed, pushSize, runProbe, styleOf } from './actionAIAdaptive.js';   // R9/R20/R10 (2026-12-18)
import { digConsolidation } from './actionAIWorks.js';
import { AIR_DIAG, AIR_WING, airPick, airWing, wingShort } from './actionAIAir.js';   // R55 (2026-12-18): the air arm's budget and doctrine
import { wantFighter } from './actionAIFighters.js';
import { COMP, ROLES, airThreat, airTilt, announce, answers, pictureCounts, updatePicture, weights } from './actionAIComposition.js';   // aicomp (2026-12-21): the answer to the enemy's army mix
import { huntFirst, presumeBases, teamBias } from './actionAIWaves.js';   // 2026-12-19: late-game team offensives
import { proxyEconomy, proxySettles } from './actionAIProxy.js';
import { fogBaseOf } from './fogBase.js';
import { EARLY, ecoUpgrades, energyFlush, grabOutposts, settleEarly, waitingCity, worthBuilding } from './actionAIEconomy.js';   // fb/aiplay (2026-12-25): the opening economy   // fb/aiplay (2026-12-25): the probes' human stand-ins (never set in play)
import { perkValue } from './ruinPerks.js';   // fb/ruinperks: ruin perks in the expansion choice
import { ENDGAME, decided, nearestOnward, stagingHome } from './endgame.js';   // fb/endgame (2026-12-24): a dominant AI finishes the match
import { coalitionStep, frontIds, inPact, openFront, rankDistance, runFront } from './lateFronts.js';   // ffapace (2026-12-23): second fronts, objectives by ground route, rivals allying against a runaway leader
import { HIVE_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

const force = (u) => ACTION_UNITS[u.type].atk * Math.max(.25, u.hp / u.maxHp);
/**
 * AI behaviour pass (2026-12-19): the units another AI job holds right now (pickets, probes, a guard on duty, the wounded
 * going home, a Blight hive strike, the scout). A job that drafts from the free units skips them: two jobs ordering the
 * same squad made it walk back and forth between their points every few seconds (a picket taken as the scout swung
 * between its site and a frontier point for minutes; a militia picket drafted into a base guard did the same).
 */
function reservedIds(game, p) {
  const ids = picketIds(p);
  for (const id of probeIds(p)) ids.add(id);
  for (const id of p.wounded || []) ids.add(id);
  for (const id of p.hiveStrike?.ids || []) ids.add(id);
  if (p.guard && p.guard.until > game.time) for (const id of p.guard.ids) ids.add(id);
  if (p.scoutId != null) ids.add(p.scoutId);
  return ids;
}
// brutal's surplus fill (balance pass 2026-11-18): materials kept above the reserve before an idle facility trains
// past its role shares
const FILL_MARGIN = 150;
// the standing army an AI keeps before it saves for expansion or tiers: 8 at the start, ~28 by minute 20
export const SIEGE_GUNS = 1.8;   // aisiege: indirect-fire weight against known walled enemy bases
export function siegeWeights(game, civ, mult) {
  if (!game.wallsVer || !game.sites.some((s) => s.wall && s.hq && s.owner >= 0 && s.owner !== civ.id && game.hostile(civ.id, s.owner) && civ.siteIntel?.has(s.id))) return mult;
  const out = { ...(mult || {}) };
  for (const t of ['mortar_team', 'sp_artillery', 'missile_battery']) out[t] = (out[t] ?? 1) * SIEGE_GUNS;
  return out;
}
export const SIEGE_BYPASS = 14;  // aisiege: closing in, a walled base that is not its owner's last ranks this much further
export const wallBypass = (game, s, closing, left) => closing && game.wallsVer && s.wall && left > 1 ? SIEGE_BYPASS : 0;
const armyFloor = (game) => Math.min(40, 8 + Math.floor(game.time / 60));
// Stalemate pass (2026-11-19, TELEMETRY_ANALYSIS B6: late 4v4 AIs banked 10-17k materials with 150-500 energy): energy is
// the binding constraint once materials pile up and energy income is under a quarter of the materials income. Then
// the build lists put Energy Generators where a second Materials Processor would go (and in any free ring site), the
// economy upgrades go to generators first, and a surplus processor may be pulled down for a generator (developBases).
export const energyBound = (game, civ) => civ.age >= 1 && game.time > 600 && civ.res.materials > 2000 && civ.res.energy < 500 &&
  (civ.rates?.energy || 0) * 4 < (civ.rates?.materials || 0);
function energyList(build) {
  let depots = 0;
  return build.map((t) => t === 'depot' && depots++ ? 'power_plant' : t).concat(['power_plant', 'power_plant']);
}

function note(game, p, message) {
  game.tm?.aiNote(p, message);   // telemetry (read-only, docs/TELEMETRY.md)
  p.notes.unshift({ time: Math.round(game.time), text: message });
  if (p.notes.length > 18) p.notes.pop();
}

function objective(game, p, state, target = 0) {
  if (p.state === state && p.target === target) return;
  game.tm?.aiObjective(p, state, target);   // telemetry (read-only): state change and operation end
  const was = p.state, wasTarget = p.target;
  p.state = state;
  p.target = target;
  p.since = game.time;
  p.phase = 'assemble';
  p.flankDone = false;
  p.pressure = null;
  p.troops = [];
  p.failures = 0;
  p.issued = 0;
  p.best = 1e6;
  p.progressAt = game.time;
  p.rallied = false;
  if (p.op) p.lastOp = { ...p.op, endedAt: game.time };   // AI_OPERATIONS.md: task forces belong to one objective (resumable)
  // R20: how a push ended (the first change away from an attack; the adaptive beats read it)
  if ((was === 'Attacking' || was === 'Final Assault') && state !== 'Attacking' && state !== 'Final Assault' && !(p.pushEnd && p.pushEnd.at === game.time)) p.pushEnd = { to: state, target: wasTarget, at: game.time };
  p.op = null;
  p.capture = null;
  note(game, p, target ? `${state} at ${game.siteById.get(target)?.name || 'the objective'}` : state);
}

const live = (game, site) => game.siteById.get(site.id);
// failed assaults per objective: rank other weak points first, and feed the stalemate test (actionAIOps)
function failed(game, p, target) {
  p.failedAt ??= {};
  p.failedAt[target] = (p.failedAt[target] || 0) + 1;
}

// (R55: what the airfields and the advanced lab train is actionAIAir.airPick, a share of the army value; airChoice went)

// The target ground-army composition by era (ROLES) lives in actionAIComposition.js with the answer to the enemy's mix.
const ROLE_OF = Object.fromEntries(ROLES.flatMap((r) => r.types.map(([t]) => [t, r.role])));
/**
 * The ground production order for a facility: the role furthest below its share first, and within it the type furthest
 * below its weight. aicomp (2026-12-21): `mult` (actionAIComposition.weights: a multiplier per type from the enemy mix
 * the AI has seen) moves the role shares (the mean multiplier of the role's types; every role keeps COMP.floor of its
 * share, line infantry at least COMP.lineMin of the army) and the weights within a role; a type under COMP.drop leaves
 * its role's list while the role has another type.
 */
export function compositionPick(own, count, highest, personality, style = null, mult = null) {
  const era = Math.max(0, Math.min(2, highest - 1));
  const ground = own.filter((u) => ROLE_OF[u.type]);
  const size = ground.length + 1;
  const tilt = personality?.aggression > .65 ? .06 : 0;   // aggressive AIs lean on armour
  // R20: the match style tilts the mix (a raider more armour, a turtler more guns), paid for by the line infantry
  const sa = era ? style?.armour || 0 : 0, sg = style?.artillery || 0;
  const base = (r) => r.share[era] + (r.role === 'armour' ? tilt + sa : r.role === 'indirect' ? sg : r.role === 'line' ? -tilt - sa - sg : 0);
  const m = (t) => mult?.[t] ?? 1;
  const avail = (r) => r.types.filter(([t, , tier]) => (tier || ACTION_UNITS[t].tier) <= highest);
  // (when every type of a role is under COMP.drop, the role keeps its best one)
  const kept = (r) => { const a = avail(r), keep = a.filter(([t]) => m(t) >= COMP.drop), best = Math.max(...a.map(([t]) => m(t))); return keep.length ? keep : a.filter(([t]) => m(t) >= best); };
  const shares = new Map(), cutRoles = new Set();
  let total = 0, moved = 0;
  for (const r of ROLES) { total += base(r); const a = avail(r), w = a.reduce((n, [, x]) => n + x, 0); const s = base(r) * (mult && w ? a.reduce((n, [t, x]) => n + x * m(t), 0) / w : 1); shares.set(r, s); moved += s; }
  for (const r of ROLES) {
    let s = shares.get(r) * total / moved;
    // (a role whose every type the mix hard-counters has no floor and no share: against massed AT squads the armour
    // share went to a stream of cheap armoured cars, each lost at once; the answers can still ask for one of its types)
    const cut = mult && avail(r).length && avail(r).every(([t]) => m(t) < COMP.drop);
    if (cut) cutRoles.add(r);
    s = cut ? 0 : Math.max(base(r) * COMP.floor, Math.min(base(r) * COMP.roleMax, s));
    if (mult && r.role === 'line') s = Math.max(s, COMP.lineMin);
    shares.set(r, s);
  }
  const roleCount = (role) => ground.filter((u) => ROLE_OF[u.type] === role).length;
  return (facility, allowOver) => {
    const picks = [];
    for (const r of ROLES) {
      const gap = shares.get(r) * size - roleCount(r.role);
      const types = kept(r).filter(([t]) => !!ACTION_BUILDINGS[facility]?.trains?.includes(t));
      // (nor does a surplus fill, allowOver, train past its share into a role the mix hard-counters entirely)
      if (!types.length || gap <= 0 && (!allowOver || cutRoles.has(r))) continue;
      const sum = types.reduce((n, [t, w]) => n + w * m(t), 0), have = types.reduce((n, [t]) => n + count(t), 0) + 1;
      // a type the answer leans away from (multiplier under .9) is not trained past its own share of the role, so its
      // facility leaves the role's gap to the types that answer (the motor works stops adding tanks against massed tanks
      // while the field guns catch up)
      const all = kept(r), allW = all.reduce((n, [t, w]) => n + w * m(t), 0), allHave = all.reduce((n, [t]) => n + count(t), 0) + 1;
      const over = (t, w) => m(t) < .9 && w * m(t) / allW * allHave - count(t) <= 0;
      const order = types.filter(([t, w]) => allowOver || !over(t, w)).map(([t, w]) => ({ t, g: w * m(t) / sum * have - count(t) }))
        .sort((a, b) => b.g - a.g).map((x) => x.t);
      picks.push({ gap, order });
    }
    return picks.sort((a, b) => b.gap - a.gap).flatMap((x) => x.order);
  };
}

function buildArmy(game, civ, bases, own, observed, p, proxyReserve = null) {
  const byType = {};
  for (const u of own) byType[u.type] = (byType[u.type] || 0) + 1;
  const count = (type) => byType[type] || 0;
  const ground = observed.filter((u) => !ACTION_UNITS[u.type].air);
  // 0.8.1: a scout buggy, a supply truck or an engineer vehicle is not armour to answer with anti-tank squads (a Standard AI
  // bought three AT squads at minute 2 against one buggy and lost the early infantry fights)
  const enemyArmor = ground.filter((u) => ['wheeled', 'tracked'].includes(ACTION_UNITS[u.type].move) && ACTION_UNITS[u.type].atk >= 10 && u.type !== 'scout_buggy').length;
  const enemyAir = observed.length - ground.length;
  // aicomp (2026-12-21): the enemy mix the AI has seen (actionAIComposition: p.comp, updated in plan) and its answer to it.
  // Not against the Blight (its creatures are not in the counter table; blightStep and the horde rules below answer them).
  const counter = aiProfile(civ).skill.counter || 0;
  let mult = game.horde ? null : weights(p, counter, civ.age + 1);
  // aisiege (2026-12-24): against walled enemy bases it knows of, more indirect fire (it fires over walls; direct fire
  // does not cross them, and the defenders shoot out from behind them): SIEGE_GUNS x the indirect types' weights
  if (!game.horde) mult = siegeWeights(game, civ, mult);
  const seenAir = airThreat(p);
  // the Heavy Weapons Works (field guns, SP guns, AA vehicles) comes before the airfield against enemy air, and when the
  // answer to the mix leans on its guns
  // aimatch: and while an armoured push is coming (actionAIRush: field guns)
  const gunsFirst = Math.max(enemyAir, p.enemyAir || 0, seenAir.all) >= 1 || (mult?.field_gun || 1) > 1.5 || (mult?.sp_artillery || 1) > 1.5 || rushGuns(game, p);
  // 2026-12-12 (blight request): before each Blight wave the AI fortifies (walls, bunkers) like a defender
  const defensive = p.state === 'Defending' || (game.horde?.phase === 'prep' || game.horde?.phase === 'breather');
  const highest = civ.age + 1, starved = energyBound(game, civ);
  // pacing (2026-12-22, pacing.js): from minute 10 a city held a minute without a headquarters is settled first, and an AI
  // banking energy it cannot spend builds Materials Processors where an outer base's list has an Energy Generator
  // fb/aiplay (actionAIEconomy.settleEarly): in the opening too, a captured city is settled before the next tier and new
  // facilities (the user's second headquarters stood at minute 3, the AI's at minute 9-10)
  const early = !settleFirst(game, civ, bases) && !p.script ? settleEarly(game, civ, bases, SETTLE_FIRST.from) : null;
  const settle = settleFirst(game, civ, bases) || early, settleReserve = settle ? settlementCost(game, civ, settle.claimRoad).materials : 0;
  // fb/aiplay: and from minute 4 while energy piles up (actionAIEconomy.energyFlush): every unit costs about three
  // materials to one energy, and the AI sat on 1,000-3,000 energy with 100-300 materials through minutes 6-15
  const rich = !starved && (energyRich(game, civ) || !p.script && energyFlush(game, civ)) && keepsGenerators(game, civ, bases);
  for (const s of bases) {
    const hq = headquarters(game, s);
    if (!hq?.done || proxyReserve != null) continue;   // fb/aiplay: a probe's human stand-in builds its own economy (actionAIProxy)
    const facilities = facilitiesAt(game, s);
    if (defensive && game.time > 150 && civ.res.materials > 460 && civ.res.energy > 135 && !hq.project)
      fortifyBase(game, civ, s);
    // (no repairs to order: the base engineers repair automatically, 2026-11-20)
    const exists = (type) => facilities.some((b) => b.type === type);
    const main = s === bases[0];
    // a second Materials Processor early: materials, not energy, limit how many troops an AI can field
    // W2: enemy air seen in the last couple of minutes (p.enemyAir) brings the Heavy Weapons Works (AA vehicles) forward
    // fb/aiair (2026-12-23, user: "The AI also has an aversion to using air vehicles"): the main base's airfield takes the
    // fifth slot, the last a Tier II base has (ai-air-probe: behind the second processor it waited for Tier III, minute 20
    // at the median, and a fifth of the AIs never built one); against enemy air the Heavy Weapons Works still comes first
    let build = main ? ['depot', 'barracks', 'power_plant', 'motor_works', ...(gunsFirst ? ['depot', 'heavy_weapons', 'airfield'] : ['airfield', 'depot', 'heavy_weapons']), 'advanced_lab'] :
      s.kind === 'research' ? ['power_plant', 'advanced_lab', 'depot', 'missile_silo', 'airfield'] :
      // W2: the second base puts up the airfield (or, against enemy air, the AA-producing Heavy Weapons Facility) fourth,
      // so the AI fields an air arm at all (Wave 1: airfields only appeared at the seventh slot of a tier-3 base)
      bases.indexOf(s) === 1 ? ['depot', 'power_plant', s.kind === 'military' ? 'barracks' : 'motor_works',
        ...(gunsFirst ? ['heavy_weapons', 'airfield'] : ['airfield', 'heavy_weapons']), 'barracks', 'advanced_lab'] :
      ['depot', 'power_plant', s.kind === 'military' ? 'barracks' : 'motor_works', 'barracks', 'heavy_weapons', 'airfield', 'advanced_lab'];
    if (starved) build = energyList(build);
    else if (rich && !main) build = materialsList(build);
    // AI_OPERATIONS.md: the strategic programme's host base keeps its free ring sites for the lab and silo (aimatch
    // 2026-12-22: also while it only prepares, through programmeHold; a site it cleared was refilled at once before)
    const held = p.nuke?.saving && p.nuke.host === s.id ? Infinity : programmeHold(game, p, s);
    if (openSlots(game, s).length > held && !facilities.some((b) => !b.done)) {
      const have = {}, wanted = {};
      for (const b of facilities) have[b.type] = (have[b.type] || 0) + 1;
      const type = build.find((t) => (wanted[t] = (wanted[t] || 0) + 1) > (have[t] || 0) && ACTION_BUILDINGS[t].tier <= highest &&
        (!ACTION_BUILDINGS[t].needs || facilities.some((b) => b.type === ACTION_BUILDINGS[t].needs && b.done)) && worthBuilding(game, civ, t));   // baseui: no processor past the taper's useful point
      // outposts build out only once the army floor is met: facilities everywhere and no troops loses wars
      // fb/aiplay: an opening settlement (settleEarly) does not hold back the first vehicle works (it waited seven minutes
      // behind the third and fourth cities' prices); the airfield and the rest wait for the city
      const firstOfKind = early && type === 'motor_works' && ![...game.buildings.values()].some((b) => b.owner === civ.id && b.type === type);
      if (type && keepsReserve(civ, type, firstOfKind ? 0 : settleReserve) && (main || own.length >= armyFloor(game) * .6 && civ.res.materials >= ACTION_BUILDINGS[type].cost.materials + 60)) construct(game, civ, s, type);
    }
    // the next era waits for a city that has waited less than SETTLE_FIRST.era s beyond its minute (tuning runs: always
    // first, Tier III slipped from minute 19 to 25; never, the settlement bank bought it at minute 14)
    // (fb/aiplay: not for an opening settlement: Tier II comes first, as the user plays it; waiting for the city kept the
    // vehicle works out of reach to minute 8 and the army all rifle squads)
    const eraWaits = settle && !early && s.tier === 2 && game.time - settle.claimedAt < SETTLE_FIRST.wait + SETTLE_FIRST.era && civ.res.materials - TIERS[s.tier].cost.materials < settleReserve;
    if (s.tier < 3 && !hq.project && game.time >= (s.tier === 1 ? 110 : 420) && !eraWaits && (main || !p.nuke?.saving && !openSlots(game, s).length && civ.res.materials > 780))
      advanceBase(game, civ, s);
  }
  const cap = armyCapacity(game, civ);
  // blight round 2 (2026-12-14): in a no-limit Blight match the AI still plans to an era army size (aiArmyLimit)
  if (aiArmyLimit(game, civ, cap) <= cap.used + cap.queued) return;
  // Saving for a new headquarters or the next tier never starves the army below its floor (which grows
  // with the match), so the AI keeps fielding troops instead of banking materials for minutes at a time.
  const belowFloor = own.length < armyFloor(game);
  // round 3 (difficulty trace: a Standard AI raided all game stayed below its floor and in "Defending", spent every material
  // on rifle squads and was still at Tier I at minute 12 with 700 energy banked, while a Relaxed AI teched at minute 5):
  // saving for a settlement or the next tier stops only while the army is badly short (under 70 % of its floor, or below
  // the floor in the first five minutes), not whenever it is a squad or two under it or a raid is being fought off
  // fb/aiplay: an opening settlement (settleEarly) holds the troops back only while the army stands at EARLY.floor of its
  // floor (holding everything back for the city price left the army at a dozen rifle squads from minute 2 to 9)
  // and in the first five minutes the army is pressed (spends everything on troops) only while under EARLY.opening of its
  // floor or defending: a dozen rifle squads by minute 3 cost the AI its Tier II and its processors, while the user
  // fields four or five units and a tank at minute 5
  const pressed = belowFloor && (own.length < armyFloor(game) * (early ? EARLY.floor : settle ? SETTLE_FIRST.floor : .7) ||
    game.time < 300 && !early && (p.script || game.horde || p.state === 'Defending' || own.length < armyFloor(game) * EARLY.opening));
  // round 2 (blight-sim): in the co-op Blight modes the next tier comes before another settlement; the AI expanded all
  // game at tier I with 500 energy unspent, and infantry alone cannot hold wave 5
  const hordeCoop = !!game.horde && game.horde.mode !== 'versus' && game.horde.mode !== 'outbreak';
  // round 3 (difficulty trace: a Standard AI captured a city ruin at minute 3, moved on to the next target and never saved
  // the 400/120 of its headquarters, so it fought on half the income of a Relaxed AI): the AI saves for the headquarters of
  // any settlement it holds without one, not only while that settlement is its current target
  const unsettled = settle || bases.find((s) => !s.hq && !s.contested);
  const reserveForBase = !pressed && !!unsettled && !(hordeCoop && highest === 1 && game.time > 135);
  // fb/aiplay: from minute 1 with six units (was 135 s and seven): before, the opening's materials all went on rifle squads
  // (fifteen by minute 2) and Tier II came at minute 3-4; the user buys it at 2.5 and fields a tank at 4
  const plainOpening = !!p.script || !!game.horde;   // (a probe's stand-in and the Blight modes keep the old opening)
  const tierArmy = plainOpening ? 7 : EARLY.tierArmy;
  const reserveForTier = !pressed && highest === 1 && game.time > (plainOpening ? 135 : EARLY.tierAt) && !headquarters(game, bases[0])?.project;
  // the settlement price includes the claim road planned at capture (ROADS_AND_CLAIMS.md)
  // AI_OPERATIONS.md: a stalemate's strategic programme banks the missile price (silo / missile) above the army floor
  // (also while defending: stalemates are full of raids, and spending the bank on each one kept the missile out of
  // reach in every 45-minute test match), but only above 80 % of the army floor, so the bank never starves the army
  // balance pass 2026-11-18: brutal banks only once its army is at the full floor (it must stay the strongest AI). Any
  // AI whose stock already holds the step's materials (with 400 to spare) banks its energy from 60 % of the floor:
  // energy is what the late game runs short of, and in 48-minute stalemates hard AIs sat on 3000 materials for 20
  // minutes without ever holding the 600 energy of Tier III. Troops that cost no energy keep coming meanwhile.
  const bankAt = Math.min(28, armyFloor(game) * .8);
  const step = p.nuke?.saving && p.nuke.reserve;
  const materialsBanked = step && civ.res.materials >= (step.materials || 0) + 400 && own.length >= armyFloor(game) * .6;
  const nukeReserve = step && (own.length >= bankAt || materialsBanked) ? step : null;
  const minimum = proxyReserve != null ? proxyReserve : nukeReserve ? nukeReserve.materials || 0 : pressed || defensive && belowFloor ? 0 : reserveForBase ? settlementCost(game, civ, unsettled.claimRoad).materials : reserveForTier && own.length >= tierArmy ? TIERS[1].cost.materials : 38;
  // 0.8.1 (difficulty separation): Relaxed keeps 160 materials and 50 energy unspent beyond its saving (it builds up more
  // slowly and leaves the player room; behaviour, not a hidden number)
  // R10: a side far ahead (adapt.ease) keeps some of its surplus unspent, so a lead grows more slowly
  const ease = p.adapt?.ease || 0;
  const slack = ease > 0 ? { materials: Math.round(160 * ease), energy: Math.round(50 * ease) } : null;
  const armorCount = own.filter((u) => ACTION_UNITS[u.type].move === 'tracked' || ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0).length;
  const needsArmor = highest >= 2 && armorCount < Math.max(3, own.length * .22);
  const lineCap = !p.script && !game.horde && game.time < EARLY.quiet && !pressed && p.state !== 'Defending' && !defensive;
  // Urgent picks first (a minimum infantry screen, one scout, answers to enemy air and armour), then the
  // balanced composition (compositionPick): the AI used to fall through to rifle squads at every barracks and
  // spammed infantry; now each facility trains whatever its share of the target army is shortest of.
  const preferred = [];
  if (count('rifle_squad') + count('militia') < 4 || own.length < 6) preferred.push('rifle_squad');
  // round 3: a lost scout is replaced after two minutes, not at once (222 buggies were built and 192 lost in 8 matches)
  if (count('scout_buggy') === 0 && game.time - (p.scoutBuiltAt ?? -1e9) > 120) preferred.push('scout_buggy');
  // 2026-11-20: a small militia screen from the headquarters and outposts (their only infantry), never a militia army
  if (game.time > 480 && count('militia') < 1 + bases.length && civ.res.materials > 400) preferred.push('militia');
  // W2: air defence answers the enemy air seen recently: one AA vehicle per two enemy aircraft (up to 6); upgraded city
  // perimeters add AA in developBases (Warthogs cannot intercept). aicomp: the aircraft counted are the most of those in
  // sight, the short memory (p.enemyAir) and the composition picture (actionAIComposition.airThreat)
  const airSeen = Math.max(enemyAir, p.enemyAir || 0, seenAir.all);
  // R55: plus one per further base against a real air arm (4+ aircraft), up to 8
  if (airSeen >= 1 && count('air_defense') < Math.min(8, Math.ceil(airSeen * .5) + (airSeen >= 4 ? bases.length - 1 : 0))) preferred.push('air_defense');
  // 2026-12-19: fighter jets against enemy air (actionAIFighters.js); aicomp: against the helicopters and strike aircraft
  // of the picture (drones count half)
  if (wantFighter(count, highest, Math.max(enemyAir, p.enemyAir || 0, seenAir.jets))) preferred.push('jet_fighter');
  // aicomp (2026-12-21): the answer to the enemy's army mix (actionAIComposition.answers, from the counter table) replaces
  // the hand-written counters (armour -> AT, massed infantry -> armour and mortars, AT squads -> rifles and HE, defences ->
  // artillery): for each threat class with a real share of what the AI has seen, while the value of its own units that
  // beat it is short of the value seen, the best answers it can train go to the front of the list.
  const trainable = new Set();
  for (const s of bases) for (const b of facilitiesAt(game, s)) if (b.done) for (const t of ACTION_BUILDINGS[b.type].trains || []) if (ACTION_UNITS[t].tier <= highest) trainable.add(t);
  // aimatch (2026-12-22): an armoured push seen coming is answered at once, from the raw picture (actionAIRush)
  preferred.push(...rushAnswer(game, p, own, (t) => trainable.has(t)));
  const answer = mult ? answers(p, counter, own, (t) => trainable.has(t)) : [];
  for (const a of answer.slice(0, 2)) preferred.push(...a.types);
  announce(game, civ, p, answer.find((a) => a.threat !== 'defences') || answer[0], (text) => note(game, p, text));
  // before the AI has seen enough to have a picture (or against the Blight), the plain rule: armour in sight is met with
  // anti-tank weapons
  if (!mult) {
    const atCap = count('anti_armor') + count('tank') + 1.5 * count('field_gun') + count('exo_infantry') + 1.5 * count('autonomous_tank');
    if (enemyArmor * (1 + .8 * counter) > atCap) preferred.push('anti_armor', 'tank');
  }
  // round 2 (blight-sim): against the Blight the answer to swarms is area fire and armour, every wave, not only while a swarm
  // is in sight at planning time (the AI fielded rifle squads alone and banked its energy): from Tier II an SP gun per eight
  // units and carriers and tanks for a fifth of the army (tier I mortars were tried: they cost the screen, blight-sim A/B)
  if (game.horde) {
    if (highest >= 2 && count('sp_artillery') < own.length / 8) preferred.push('sp_artillery');
    if (highest >= 2 && count('tank') + count('mech_infantry') + count('autonomous_tank') < own.length / 5) preferred.push('mech_infantry', 'tank');
    // blight round 2 (2026-12-14): a Flame Squad per seven units. R47 (2026-12-18): the Flame Squad is now the rifle squad's
    // Flamethrowers line (bought by actionAIUpgrades against the Blight), so rifle squads hold a quarter of the army
    if (count('rifle_squad') < own.length / 4) preferred.push('rifle_squad');
  }
  // R55: air is bought to a share of the army's value from Tier II (actionAIAir.airPick); drones from the advanced lab.
  // aicomp: the enemy AA counted is the most of that in sight and in the picture, and the airframe mix and the air share
  // lean with the answer to the enemy mix (fewer helicopters against massed AA and autocannons, more against armour)
  const enemyAA = Math.max(observed.filter((u) => u.type === 'air_defense').length, Math.round(pictureCounts(p).air_defense || 0));
  const airLean = airTilt(mult, highest);
  let airNext = { airfield: airPick(own, count, highest, 'airfield', enemyAA, true, mult, airLean),
    advanced_lab: airPick(own, count, highest, 'advanced_lab', enemyAA, game.time - (p.reconAt ?? -1e9) > AIR_WING.recon, mult, airLean) };
  // (round 3's "no armoured cars against an AT-heavy army" is now the composition answer: a type the enemy mix
  // hard-counters drops out of its role, COMP.drop)
  let comp = compositionPick(own, count, highest, civ.personality, styleOf(civ), mult);
  // aicomp probe hook (tools/ai-comp-probe.mjs; never set in play): a scripted side that trains only p.script.only (in
  // order of preference; rifle squads until one is unlocked), to test the answer against a mono composition
  if (p.script?.only) {
    const only = p.script.only, unlocked = only.some((t) => trainable.has(t));
    preferred.length = 0;
    comp = (facility) => {
      const o = only.filter((t) => ACTION_UNITS[t].tier <= highest && !!ACTION_BUILDINGS[facility]?.trains?.includes(t));
      return o.length ? o : facility === 'barracks' && !unlocked ? ['rifle_squad'] : [];
    };
    airNext = { airfield: only.find((t) => ACTION_UNITS[t].air && ACTION_UNITS[t].tier <= highest && ACTION_BUILDINGS.airfield.trains.includes(t)) || null, advanced_lab: null };
  }
  // the raider's fast vehicle, for raids and harassment (the Adaptive AI's probes and raid forces take fast vehicles
  // first): the armoured car since the technical was retired (2026-12-30), so from Tier II. A Raider-style AI
  // (STYLES.raider) keeps two and one more per base after minute 10; Combined arms one; a Turtler none. A lost one is
  // replaced after 40 s.
  const raidStyle = styleOf(civ).raid || 0;
  const raidCars = raidStyle > 0 ? (game.time < 90 ? 0 : game.time < 600 ? 2 : Math.min(5, 2 + bases.length)) : raidStyle === 0 && game.time > 240 ? 1 : 0;
  if (trainable.has('armored_car') && count('armored_car') < raidCars && game.time - (p.raidCarAt ?? -1e9) > 40 && !p.script) preferred.push('armored_car');
  // 2026-12-23 (repair drone team, which replaced the support truck): from Tier II, one team per ten ground vehicles (two
  // at most). Operations never draft it (ability 'repair', actionAIOps.poolOf), so it stays at home with the Heavy
  // Weapons Facility, where it patches up the base and the wounded that evacuateWounded sends back
  const hulls = own.reduce((n, u) => n + (!ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].move !== 'infantry' ? 1 : 0), 0);
  if (highest >= 2 && !p.script && trainable.has('repair_drone_team') && count('repair_drone_team') < Math.min(2, Math.floor(hulls / 10))) preferred.push('repair_drone_team');
  // W1: production is paid progressively as it is built, so what is already queued is a commitment against the
  // stockpile: the AI queues only what the stock left after those commitments can sustain, keeps at most two items
  // per facility, and gives urgent answers (air defence, anti-armour) high priority and scouts low priority.
  const owed = productionCommitment(game, civ), stock = { materials: civ.res.materials - owed.materials, energy: civ.res.energy - owed.energy };
  const fillSurplus = !!nukeReserve && !p.script;   // every AI keeps producing while it banks (not the probe's scripted side)
  // aicomp: an answer well short of the threat (half or more) is urgent too
  const urgent = new Set([...preferred.filter((key) => key === 'air_defense' || key === 'anti_armor' || key === 'tank'), ...answer.filter((a) => a.short >= .5).flatMap((a) => a.types)]);
  // 2026-11-20: the headquarters (militia, scout buggies) and outposts train too (BASE_MENU_REWORK.md §2)
  // 0.8.1 (difficulty separation: Relaxed out-produced Standard): Relaxed keeps one item queued per facility, so its
  // facilities idle between plans and it builds up more slowly (a readable, forgiving handicap; no hidden numbers)
  const queueCap = ease >= .6 ? 1 : 2;
  const hqs = bases.map((s) => headquarters(game, s)).filter(Boolean);
  const light = (b) => b.type === 'barracks' || b.type === 'town';
  // R55 verify (2026-12-19: 1 bomber in 20 4v4s): when the wing's next airframe is a bomber, the airfield buys first.
  // Last in line, it found the stock spent on cheaper units every plan and idled (no helicopters either) waiting for it.
  // fb/aiair: so does the airfield whenever the wing is short of its share (airPick names an airframe only then): last in
  // line it found the stock spent by the vehicle works first, and 85 % of its free plans bought nothing (ai-air-probe)
  const first = (b) => b.type === 'airfield' && !!airNext.airfield;
  // fb/aiair: and while the wing is well short of its share the other facilities leave its next airframe's price in the
  // stock (not while the army is badly short, nor for urgent answers), so the airfield is not starved plan after plan
  let airSave = null;
  const facilities = [...bases.flatMap((s) => facilitiesAt(game, s)), ...hqs].filter((b) => b.done && ACTION_BUILDINGS[b.type].trains && queuedCount(b) < queueCap)
    .sort((a, b) => Number(first(b)) - Number(first(a)) || Number(light(a)) - Number(light(b)) || a.id - b.id);
  // shorestuck (2026-12-21): the rally lies on the ground route to the objective (routeStaging), not on the straight line
  // (on an archipelago that line crosses the sea, and new units gathered on whatever shore was nearest it)
  const operation = game.siteById.get(p.target), staging = operation && bases[0] ? routeStaging(game, p, bases[0], operation,
    p.state === 'Attacking' || p.state === 'Final Assault' ? .38 : .10) : null;
  if (airNext.airfield && !pressed && !hordeCoop && !p.script && facilities.some((b) => b.type === 'airfield') && wingShort(own, highest, enemyAA, airLean)) airSave = ACTION_UNITS[airNext.airfield].cost;
  for (const b of facilities) {
    if (staging) b.rally = staging;
    const s = game.siteById.get(b.site);
    const affordable = (key) => {
      const d = ACTION_UNITS[key];
      if (!d || !trainsAt(b, key) || d.tier > highest) return false;
      if (needsArmor && b.type === 'barracks' && own.length > 8 && stock.materials < 215 + d.cost.materials) return false;
      // fb/aiplay: in a quiet opening at most EARLY.rifles line infantry; the rest is kept for Tier II, the cities and the
      // first armour (fifteen rifle squads by minute 3 were 1,000 materials the user put into processors and a tank)
      if (lineCap && (key === 'rifle_squad' || key === 'militia') && count('rifle_squad') + count('militia') >= EARLY.rifles) return false;
      // (fb/aiplay: an opening settlement keeps its whole energy price: energy, not materials, held the city back to minute 10)
      const energyReserve = nukeReserve ? nukeReserve.energy || 0 : reserveForBase ? (early ? settlementCost(game, civ, null).energy || 120 : 120) : reserveForTier && own.length >= tierArmy ? TIERS[1].cost.energy : 0;
      // balance pass 2026-11-18: the strategic bank holds energy only against units that cost energy, so troops that
      // need none keep coming while the missile's energy is saved (energy is what an AI runs short of)
      const energyOk = nukeReserve && !d.cost.energy || stock.energy - (d.cost.energy || 0) >= energyReserve;
      if (airSave && b.type !== 'airfield' && b.type !== 'advanced_lab' && !urgent.has(key) && (stock.materials - d.cost.materials < minimum + airSave.materials || (d.cost.energy || 0) && stock.energy - d.cost.energy < (airSave.energy || 0))) return false;
      if (slack && (stock.materials - d.cost.materials < minimum + slack.materials || (d.cost.energy || 0) && stock.energy - d.cost.energy < slack.energy)) return false;
      // fb/aiplay: an army of rifle squads gets its first armour before an opening settlement's price is complete (the AI
      // held fifteen rifle squads and a scout from minute 3 to 8 while it saved, and met the user's tanks with them)
      if (early && needsArmor && b.type === 'motor_works' && ROLE_OF[key] === 'armour') return stock.materials - d.cost.materials >= 38 && canPay({ res: stock }, d.cost);
      return stock.materials - d.cost.materials >= minimum && energyOk && canPay({ res: stock }, d.cost);
    };
    // 2026-12-19: a wanted fighter jet waits while the wing's next airframe is a bomber (it would take the airfield's slot)
    let type = preferred.find((key) => !(key === 'jet_fighter' && airNext.airfield === 'bomber') && affordable(key));
    if (!type && airNext[b.type] && affordable(airNext[b.type])) type = airNext[b.type];
    if (AIR_DIAG.on && b.type === 'airfield') { const k = type ? (type === airNext.airfield ? 'air:' : 'pref:') + type : airNext.airfield ? 'poor:' + airNext.airfield : 'idle'; AIR_DIAG.counts[k] = (AIR_DIAG.counts[k] || 0) + 1; }   // probe hook
    // the most under-represented role this facility can train; a facility whose roles are all at or over their
    // share waits (saving materials for the vehicle works), except barracks while no vehicle facility exists yet
    if (!type) {
      const order = comp(b.type, highest < 2 || !facilities.some((f) => !light(f) && f.type !== 'airfield'));
      // round 2 (AI-vs-AI log: 20 tanks built in 46 matches, at 5.5x their value): when a tank tops the list but is not
      // yet affordable, the vehicle works saves for it (from half its price) instead of buying the cheaper hull below it
      const top = order[0], heavy = (top === 'tank' || top === 'autonomous_tank') && !affordable(top);
      type = heavy && stock.materials >= ACTION_UNITS[top].cost.materials * .5 ? null : order.find(affordable);
    }
    // balance pass 2026-11-18: brutal never lets a facility idle on a surplus beyond its reserves. It trains its most
    // under-represented role even over that role's share and, when energy runs short (energy, not materials, limits an
    // AI's late game), a barracks turns the materials into rifle squads.
    if (!type && fillSurplus && stock.materials >= minimum + FILL_MARGIN) {
      type = comp(b.type, true).find(affordable);
      if (!type && b.type === 'barracks' && affordable('rifle_squad')) type = 'rifle_squad';
    }
    if (type && !train(game, civ, [b.id], type, 1, false, type === 'scout_buggy' ? 0 : urgent.has(type) ? 2 : 1).error) {
      stock.materials -= ACTION_UNITS[type].cost.materials || 0; stock.energy -= ACTION_UNITS[type].cost.energy || 0;
      if (type === 'scout_buggy') p.scoutBuiltAt = game.time;
      if (type === 'armored_car') p.raidCarAt = game.time;
      if (type === 'recon_drone') p.reconAt = game.time;
      if (b.type === 'airfield') airSave = null;   // fb/aiair: the airframe is bought   // behaviour pass: a lost recon drone is replaced after AIR_WING.recon s
    }
  }
  // (no upgrades to research: the troop upgrades went 2026-11-19, the Armory and its command upgrades 2026-11-20)
}

// ---- Blight modes (2026-12-12, blight request; docs/blight/DESIGN.md) ----
// Round 2 (combat lead, blight-sim: Veteran Survival overrun at wave 6 and no hive ever burned):
// - Hold: in the co-op modes (survival, holdout, purge: no rival players) the whole ground army, operations included,
//   gathers on the headquarters during a wave (attack-moving, so it fights on the way) and the planner runs no
//   operations then; the wave meets one army behind the works instead of squads strung out to the expansions. In versus
//   and outbreak games (rival players) only idle infantry fall back, as before (husks).
// - Burn: hive positions are public (every player is told where a hive erupts), so an army above its floor sends a strike
//   group to the nearest hive (or the Heart) within 60, whatever the phase: vehicles and guns first, infantry only to make
//   up the numbers (husks). The group is exempt from the recall and is relieved when it falls below three units or its
//   target dies; a new strike waits 20 s.
// Returns true while the planner should skip its operations (a co-op wave).
const BLIGHT_STRIKE = { reach: 60, min: 6, max: 16, maxInfantry: 8, cooldown: 20 };
function blightStep(game, civ, owned, enemy, home, p) {
  const h = game.horde;
  if (!home) return false;
  const coop = h.mode !== 'versus' && h.mode !== 'outbreak';
  const wave = h.phase === 'wave';
  if (game.time < (p.blightAt || 0)) return coop && (wave || game.time < (p.blightPre || 0));
  p.blightAt = game.time + 6;
  const byId = new Map(owned.map((u) => [u.id, u]));
  // ---- the strike group on a hive ----
  const strike = p.hiveStrike;
  if (strike) {
    const hive = game.units.get(strike.hive);
    const hurt = new Set(p.wounded || []);   // behaviour pass: a member sent home wounded leaves the strike (it was ordered back out)
    strike.ids = strike.ids.filter((id) => byId.has(id) && !hurt.has(id));
    // blightally (2026-12-22): in the co-op modes a strike comes home when the wave starts (its vehicles are the reserve)
    if (!hive || hive.hp <= 0 || strike.ids.length < 3 || game.time - strike.at > 240 || coop && wave) {
      const left = strike.ids.map((id) => byId.get(id)).filter((u) => !u.inside);
      if (left.length) moveGroup(game, left, home, { mode: 'assault' });
      p.hiveStrike = null; p.strikeReady = game.time + BLIGHT_STRIKE.cooldown;
    } else {
      const idle = strike.ids.map((id) => byId.get(id)).filter((u) => !u.goal && !u.attack && !u.inside);
      if (idle.length) {
        if (game.sees(civ, hive)) game.command(civ.id, { c: 'attack', target: hive.id, units: idle.map((u) => u.id) });
        else moveGroup(game, idle, hive, { mode: 'assault' });
      }
    }
  }
  const striking = new Set(p.hiveStrike?.ids || []);
  // ---- hold the base during a wave ----
  // blightally (2026-12-22): on lane maps in the co-op modes the AI holds its own sector (actionAIBlight.blightDefend:
  // every lane has an owner, a human's visibly held lanes are the human's, the AIs share the rest): an infantry screen at
  // each of its gates in use, artillery behind it and the vehicles as a mobile reserve, a broken lane falling back to the
  // teammate's line; between waves it fortifies every lane of its sector (fortifyLanes: works and a trench at each gate)
  // (civ.standIn: the sims' scripted stand-in for a human, tools/blight-sim --turtle, keeps the old gate hold below)
  if (coop && h.lanes?.length && !civ.standIn) {
    const held = reservedIds(game, p), tac = p.tac?.cd || {};
    for (const id of striking) held.delete(id);
    const moved = (u) => tac['a' + u.id] > game.time || tac['p' + u.id] > game.time || tac['f' + u.id] > game.time || tac['s' + u.id] > game.time;
    const ground = owned.filter((u) => !ACTION_UNITS[u.type].air && !u.inside && !striking.has(u.id) && ACTION_UNITS[u.type].weapon && !held.has(u.id) &&
      !(u.brokenUntil > game.time) && !moved(u));
    const placed = blightDefend(game, civ, p, home, ground);
    p.blightPre = placed && !wave ? h.phaseEnd : 0;
    if (placed && p.troops?.length) p.troops = [];
    if (!wave) {
      const cap = armyCapacity(game, civ), short = cap.used + cap.queued < cap.limit * .6;
      fortifyLanes(game, civ, p, home, { per: 2, reserve: short ? 280 : 150, scouts: placed ? [] : ground });   // fb/defpass2: lookouts while the army is not deployed
    }
  } else {
    // Blight lane maps (2026-12-13): hold just inside the gate the wave comes through (from the last 15 s of the breather,
    // when the gate is announced), not on the headquarters, so the swarm meets the army in the chokepoint
    // blight round 2 (2026-12-14): on maps without lanes, the front toward the nearest hive (horde.blightFront)
    const lane = coop ? laneHold(game, home) || blightFront(game, home) : null;
    // AI follow-up pass: the last 15 s before a wave hold too (blightPre: when the wave comes), and the planner runs no
    // operations then either; an expansion sent its troops out to the site every plan while this hold pulled them back
    // to the gate (3 s order flips at saltcliff)
    p.blightPre = !wave && lane && h.phaseEnd - game.time < 15 ? h.phaseEnd : 0;
    if (wave || p.blightPre) {
      const hold = lane || home;
      // behaviour pass (2026-12-19: Blight maps had 3-4x the order reversals of the others): pickets, the wounded going home
      // and the scout keep their jobs, a squad falling back or a unit the battle tactics just moved is left alone for that
      // order, and guns hold further back (a mortar stepped back from the swarm and was marched straight in again, every 6 s)
      const held = reservedIds(game, p), tac = p.tac?.cd || {};
      for (const id of striking) held.delete(id);
      const moved = (u) => tac['a' + u.id] > game.time || tac['p' + u.id] > game.time || tac['f' + u.id] > game.time || tac['s' + u.id] > game.time;
      const reach = (u) => ACTION_UNITS[u.type].cat === 'artillery' ? 4.5 + ACTION_UNITS[u.type].range * .7 : 4.5;
      const ground = owned.filter((u) => !ACTION_UNITS[u.type].air && !u.inside && !striking.has(u.id) && ACTION_UNITS[u.type].weapon && !held.has(u.id) &&
        !(u.brokenUntil > game.time) && !moved(u));
      const back = coop
        ? ground.filter((u) => distance(u, hold) > reach(u) && !(u.goal && distance(u.goal, hold) < 4))
        : ground.filter((u) => ACTION_UNITS[u.type].move === 'infantry' && !u.goal && !u.attack && distance(u, home) > 3.5 && !(p.troops || []).includes(u.id));
      if (back.length) moveGroup(game, back.slice(0, 24), hold, { mode: coop ? 'assault' : 'move' });
      if (coop && p.troops?.length) p.troops = [];
    }
    // ---- Blight lane maps: between waves, fortify the gate the next one comes through ----
    if (lane && !wave) fortifyGate(game, civ, p, lane);
  }
  // ---- launch a strike ----
  // blightally (2026-12-22): in the co-op modes only early in a breather (it must be back before the wave) and from an
  // army near its limit (a strike out of a thin army left the gates to the works alone)
  const strikeOk = !coop || !wave && h.phaseEnd - game.time > 35 && (() => { const cap = armyCapacity(game, civ); return cap.used >= cap.limit * .7; })();
  if (!p.hiveStrike && strikeOk && game.time >= (p.strikeReady || 0) && owned.length >= armyFloor(game)) {
    let hive = null, best = BLIGHT_STRIKE.reach;
    for (const v of game.units.values()) {
      if (v.owner !== h.civ || (v.type !== 'blight_hive' && v.type !== 'blight_heart') || v.hp <= 0) continue;
      const d = distance(v, home);
      if (d < best || d === best && hive && v.id < hive.id) { best = d; hive = v; }
    }
    if (hive) {
      const busy = reservedIds(game, p);   // behaviour pass: not the pickets, the wounded or the scout (a picket swung between its site and the hive)
      const armed = owned.filter((u) => { const d = ACTION_UNITS[u.type]; return !d.air && d.weapon && !u.inside && !d.defensiveOnly && d.cat !== 'artillery' && !busy.has(u.id); });
      const heavy = armed.filter((u) => ACTION_UNITS[u.type].move !== 'infantry');
      const foot = armed.filter((u) => ACTION_UNITS[u.type].move === 'infantry' && u.type !== 'mortar_team' && u.hp > u.maxHp * .6);
      const group = heavy.slice(0, BLIGHT_STRIKE.max);
      // infantry make up the numbers only from a surplus over the floor, so the base keeps its defenders
      const spare = Math.max(0, owned.length - armyFloor(game) - group.length);
      for (const u of foot) { if (group.length >= BLIGHT_STRIKE.max || group.length - heavy.length >= Math.min(BLIGHT_STRIKE.maxInfantry, spare)) break; group.push(u); }
      if (group.length >= BLIGHT_STRIKE.min) {
        p.hiveStrike = { hive: hive.id, ids: group.map((u) => u.id), at: game.time };
        if (p.troops?.length) { const s = new Set(p.hiveStrike.ids); p.troops = p.troops.filter((id) => !s.has(id)); }
        if (game.sees(civ, hive)) game.command(civ.id, { c: 'attack', target: hive.id, units: p.hiveStrike.ids });
        else moveGroup(game, group, hive, { mode: 'assault' });
        note(game, p, `Strike on a ${HIVE_NAME}.`);
      }
    }
  }
  return coop && (wave || !!p.blightPre);
}

// fortifyGate (the works across a gate) moved to actionAIBlight.js (blightally, 2026-12-22); re-exported for the tools
export { fortifyGate } from './actionAIBlight.js';

function frontier(game, civ, start, p) {
  const explored = civ.explored;
  const candidates = [];
  for (let t = 0; t < explored.length; t++) {
    if (!explored[t] || game.world.terr[t] <= T.SHALLOW || game.world.terr[t] >= T.MOUNTAIN) continue;
    for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0 && !explored[n]) { candidates.push(t); break; } }
  }
  // perf: one key per tile (the comparator computed two distances per comparison)
  const key = new Map(candidates.map((t) => [t, distance(start, centerOf(t)) - ((t + civ.id + p.notes.length) % 11) * .13]));
  candidates.sort((a, b) => key.get(a) - key.get(b));
  return candidates.slice(0, 9).map(centerOf);
}

function scout(game, civ, own, home, p, enemy) {
  if (game.time < (p.scoutAt || 0) || p.state === 'Defending') return;
  // behaviour pass: a rifle squad scouts only when no other job holds it (a picket drafted as the scout swung between its
  // site and the frontier for minutes); the current scout keeps the job
  const held = own.length >= 4 ? reservedIds(game, p) : null;
  if (held) held.delete(p.scoutId);
  const candidate = own.find((u) => u.type === 'scout_buggy' || u.type === 'recon_drone') ||
    (own.length >= 4 ? own.find((u) => u.type === 'rifle_squad' && !p.troops.includes(u.id) && !held.has(u.id) && !(u.brokenUntil > game.time)) : null);
  if (!candidate) return;
  if (candidate.goal) {
    if (p.scoutId === candidate.id && p.scoutPoint && distance(candidate, p.scoutPoint) < .30 && game.time - (p.scoutProgress || 0) > 22) {
      game.command(civ.id, { c: 'hold', units: [candidate.id] });
      p.scoutSkip = candidate.tile;
    } else {
      if (!p.scoutPoint || distance(candidate, p.scoutPoint) > .45) { p.scoutPoint = { x: candidate.x, z: candidate.z }; p.scoutProgress = game.time; }
      return;
    }
  }
  p.scoutId = candidate.id;
  p.scoutAt = game.time + 9;
  if (!ACTION_UNITS[candidate.type].air) {
    const grid = enemyGrid(enemy);
    const caches = [...game.materialCaches.values()].filter((c) => c.active && civ.visible[c.tile] && distance(c, candidate) < 12 && !grid.any(c, 3.5));
    caches.sort((a, b) => distance(candidate, a) - distance(candidate, b) - (a.amount - b.amount) * .012);
    if (caches[0] && !game.command(civ.id, { c: 'collect', cache: caches[0].id, units: [candidate.id] }).error) return;
  }
  // aimatch (2026-12-22): between cache runs, a look at the nearest enemy base's outskirts every couple of minutes in the
  // early game, so an armoured push is seen massing (actionAIRush.rushWatch), not first met in the field
  const watch = rushWatch(game, civ, p, candidate, home);
  if (watch && !moveGroup(game, [candidate], watch, { mode: 'move' }).error) { p.scoutAt = game.time + 20; return; }
  const enemyBases = [...civ.siteIntel.values()].filter((s) => s.hq && game.hostile(civ.id, s.owner));
  for (const point of frontier(game, civ, candidate, p).concat(frontier(game, civ, home, p))) {
    if (distance(point, candidate) < 1.5 || distance(point, centerOf(p.scoutSkip ?? candidate.tile)) < 1) continue;
    if (enemyBases.some((s) => distance(point, s) < 6)) continue;
    if (!moveGroup(game, [candidate], point, { mode: 'move' }).error) break;
  }
}

function chooseExpansion(game, civ, known, home, enemy) {
  const open = known.filter((s) => !s.hq && (s.owner < 0 || game.hostile(civ.id, s.owner)));
  // The reach follows the map's spacing: on spread-out and hand-authored maps the nearest free ruins
  // can lie beyond the compact maps' 27-unit radius, and an AI must still expand to them.
  const reach = Math.max(27, Math.min(...open.map((s) => distance(home, s))) + 14);
  return open.filter((s) => distance(home, s) < reach)
    .map((s) => ({
      // fb/ruinperks: a city ruin's perk is worth a detour (ruinPerks.perkValue, in hexes; less once a non-stacking one is held)
      s, score: distance(home, s) + (s.base ? -perkValue(game, civ, s.kind) : 2.8) + enemyGrid(enemy).near(s, 4).length * 2,
    })).sort((a, b) => a.score - b.score || a.s.id - b.s.id)[0]?.s;
}

const sumForce = (list) => list.reduce((n, u) => n + force(u), 0);

// Badly wounded ground units that are still under fire fall back to the main base, where engineers and
// repair drone teams repair them; they rejoin operations once patched up (troopsFor skips them until then).
function evacuateWounded(game, civ, own, home, p) {
  p.wounded = (p.wounded || []).filter((id) => { const u = game.units.get(id); return u && u.hp < u.maxHp * .8; });
  if (!home || game.time < (p.evacAt || 0)) return;
  p.evacAt = game.time + 4;
  // the base's automatic engineers (not in `own`) or a repair drone team patch them up at home
  if (![...game.units.values()].some((u) => u.owner === civ.id && ACTION_UNITS[u.type].ability === 'repair' && distance(u, home) < 6)) return;
  // round 3: Hard+ sends its damaged units back earlier (38 % health), so a lost fight costs it fewer units
  // R20: the Adaptive band sends damaged units back from 30 % health (Standard) to 38 % (Expert)
  const below = .3 + .04 * Math.max(0, aiLevel(civ) - 1);
  const out = own.filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].ability !== 'repair' && !p.wounded.includes(u.id) &&
    u.hp < u.maxHp * below && game.time - (u.lastCombat ?? -99) < 6 && distance(u, home) > 5 && !(u.brokenUntil > game.time)).slice(0, 6);
  if (!out.length) return;
  const ids = out.map((u) => u.id);
  if (game.command(civ.id, { c: 'withdraw', units: ids }).error) return;
  p.wounded.push(...ids);
  p.troops = p.troops.filter((id) => !ids.includes(id));
}

// (artillery standoff positioning now lives with the task forces: actionAIOps.positionArtillery)

/**
 * AI behaviour pass (2026-12-19, tools/ai-behaviour-probe.mjs: ~2 % of AI unit time was spent alone, over 8 from any
 * friendly unit and 12 from any own structure, for minutes): units no job holds (released by an expansion, a guard or a
 * probe where it ended) stood wherever they were left, a lone mortar or squad in the middle of the map. Every 15 s the
 * idle ones that are out of contact and alone rejoin the nearest base, where the next operation drafts them.
 */
const STRAGGLE = { every: 15, quiet: 15, apart: 8, base: 12, most: 12, edge: 3.5 };
const NEAR_UNITS = [];
function regroupStragglers(game, civ, p, owned, bases) {
  if (!bases.length || game.time < (p.regroupAt || 0)) return;
  p.regroupAt = game.time + STRAGGLE.every;
  const held = reservedIds(game, p);
  for (const id of p.troops || []) held.add(id);
  for (const f of p.op?.forces || []) for (const id of f.ids) held.add(id);
  let mine = null;
  const lone = [];
  for (const u of owned) {
    const d = ACTION_UNITS[u.type];
    if (d.air || d.cat === 'support' || !(d.atk > 0) || u.type === 'scout_buggy' || held.has(u.id) || u.goal || u.attack || u.inside || u.groupJob ||
      u.braced || u.brokenUntil > game.time || game.time - (u.lastCombat ?? -99) < STRAGGLE.quiet) continue;
    let company = false;
    for (const v of game.movers.query(u.x, u.z, STRAGGLE.apart, NEAR_UNITS)) if (v !== u && v.hp > 0 && !v.auto && game.allied(v.owner, civ.id)) { company = true; break; }
    if (company) continue;
    mine ??= [...game.buildings.values()].filter((b) => b.owner === civ.id);
    if (mine.some((b) => distance(b, u) < STRAGGLE.base)) continue;
    lone.push(u);
    if (lone.length >= STRAGGLE.most) break;
  }
  if (!lone.length) return;
  const to = new Map();
  for (const u of lone) {
    const base = bases.reduce((a, b) => distance(b, u) < distance(a, u) ? b : a);
    (to.get(base) || to.set(base, []).get(base)).push(u);
  }
  // AI follow-up pass: to the base's edge on their side (STRAGGLE.edge out), not into the headquarters' court, where
  // vehicles parked nose-in against the walls
  for (const [base, group] of to) {
    const c = group.reduce((a, u) => ({ x: a.x + game.dx(base.x, u.x) / group.length, z: a.z + (u.z - base.z) / group.length }), { x: 0, z: 0 });
    const far = Math.hypot(c.x, c.z), at = far > STRAGGLE.edge ? game.lerpPoint(base, { x: base.x + c.x, z: base.z + c.z }, STRAGGLE.edge / far) : base;
    moveGroup(game, group, game.nav.nearest(at, ACTION_UNITS[group[0].type], 1.5) || base, { mode: 'assault' });
  }
  p.regrouped = (p.regrouped || 0) + lone.length;
}

/**
 * AI follow-up pass (2026-12-19): expansion troops march together. secureSite sends the three nearest capturers to the
 * zone first and the escorts on their own timer, each from wherever it stood, and troopsFor tops the group up as units
 * come out of the factories, so an expansion crossed the map as a string of single squads (the probe's largest source of
 * isolated units: 968 of 1,954 episodes over 50 matches). Now the troops more than MARCH.far from the site first muster:
 * where most of them already stand when that crowd is out in the field, else MARCH.lead out from the base nearest the
 * site, on the side facing it; once MARCH.ready of them are there (or MARCH.wait has
 * passed and some are), the mustered batch leaves as one group order (a convoy at its slowest member's pace) for a
 * staging point just short of the zone. Units joining later muster and follow in batches of MARCH.batch. Only the troops already
 * within MARCH.far of the site are handed to secureSite. A site close to home (under MARCH.home from the nearest base) is
 * walked to directly, as before. While the batches muster and close in the plan's progress clock is kept, so the
 * expansion does not time out on the walk; with nobody mustered after MARCH.give the old behaviour takes over.
 */
const MARCH = Object.freeze({ far: 11, home: 18, lead: 5, muster: 4, ready: .7, wait: 35, give: 90, reissue: 12, batch: 3, cluster: 6 });
function marchTogether(game, civ, p, group, site, bases) {
  const live = game.siteById.get(site.id) || site;
  const ground = [], there = [];
  for (const u of group) {
    if (ACTION_UNITS[u.type].air || distance(u, live) <= MARCH.far || !canReach(game, u, live)) there.push(u);
    else ground.push(u);
  }
  if (!ground.length || !bases.length) { if (!ground.length) p.march = null; return group; }
  let m = p.march;
  if (!m || m.site !== live.id || m.since !== p.since) {
    const base = bases.reduce((a, b) => distance(b, live) < distance(a, live) ? b : a), far = distance(base, live);
    if (far < MARCH.home) { p.march = { site: live.id, since: p.since, off: true }; return group; }
    // where most of the troops already are: the member with the most others within MARCH.cluster, if that crowd stands
    // away from every base (troops out in the field gather there); else the base's edge facing the site
    let hub = null, best = 0;
    for (const u of ground) {
      let n = 0;
      for (const v of ground) if (distance(u, v) <= MARCH.cluster) n++;
      if (n > best || n === best && hub && distance(u, live) < distance(hub, live)) { best = n; hub = u; }
    }
    // shorestuck (2026-12-21): the base's edge on the ground route to the site, not on the line (which may cross the sea)
    const lane = routeAlong(game, base, live, routeClasses(ground)), edge = lane ? pointAlong(game, lane, MARCH.lead) : game.lerpPoint(base, live, MARCH.lead / far);
    const field = hub && best >= Math.max(2, ground.length * .4) && distance(hub, live) > MARCH.far + 2 &&
      (!bases.some((b) => distance(b, hub) < MARCH.home) || distance(hub, live) < distance(edge, live));   // a crowd already past the base's edge is not walked back
    const at = field ? hub : edge;
    const spot = game.nav.nearest(at, ACTION_UNITS[(field ? hub : ground[0]).type], 1.5) || at;
    const stage = game.lerpPoint(live, spot, Math.min(.5, (live.radius + 2.2) / Math.max(.1, distance(live, spot))));
    m = p.march = { site: live.id, since: p.since, off: false, x: spot.x, z: spot.z, sx: stage.x, sz: stage.z, at: game.time, orderAt: -99, sent: [], best: 1e6, batches: 0 };
  }
  if (m.off || game.time - m.at > MARCH.give && !m.batches) return group;   // close to home, or the muster never formed
  const muster = { x: m.x, z: m.z }, stage = { x: m.sx, z: m.sz };
  const sent = new Set(m.sent), onWay = [], ready = [], coming = [];
  // a unit already further along than the muster (it reached the site and stepped out, or was out ahead) is never sent back
  // to it: it is handed to secureSite as before
  const reach = distance(muster, live) - MARCH.muster;
  for (const u of ground) (sent.has(u.id) ? onWay : distance(u, muster) <= MARCH.muster ? ready : distance(u, live) < reach ? there : coming).push(u);
  // the batch on its way: members that stopped short (a fight, a block) are sent on together, the clock kept while it closes in
  if (onWay.length) {
    const nearest = Math.min(...onWay.map((u) => distance(u, live)));
    if (nearest < m.best - .65) { m.best = nearest; p.progressAt = game.time; }
    const idle = onWay.filter((u) => needsOrder(game, u, stage, 2.8) && !(u.target && game.time - (u.lastCombat ?? -99) < 3) && !(u.brokenUntil > game.time));
    if (idle.length && game.time - (m.walkAt ?? -99) > MARCH.reissue) { if (!moveGroup(game, idle, stage, { mode: 'assault' }).deferred) m.walkAt = game.time; }
  }
  // the rest muster at the base's edge, facing the site
  if (game.time - m.orderAt > MARCH.reissue) {
    const fresh = coming.filter((u) => needsOrder(game, u, muster, 2.5) && !(u.brokenUntil > game.time));
    if (fresh.length && !moveGroup(game, fresh, muster, { mode: 'assault' }).deferred) m.orderAt = game.time;
  }
  // the first batch leaves when most are there (or after MARCH.wait); a later one (reinforcements) once MARCH.batch are
  // there, or a smaller one after twice the wait with nobody else coming
  const first = !m.batches && (ready.length >= Math.ceil((ready.length + coming.length) * MARCH.ready) || game.time - m.at > MARCH.wait);
  const later = m.batches && (ready.length >= MARCH.batch || !coming.length && game.time - m.at > MARCH.wait * 2);
  if (ready.length && (first || later)) {
    const r = moveGroup(game, ready, stage, { mode: 'assault' });
    if (!r.deferred && !r.error) { m.sent = [...m.sent.filter((id) => game.units.has(id)), ...ready.map((u) => u.id)]; m.at = game.time; m.batches++; m.best = 1e6; }
  }
  if (!m.batches || coming.length || ready.length) p.progressAt = Math.max(p.progressAt, Math.min(game.time, m.at + MARCH.wait + 10));   // mustering is progress (bounded)
  return there;
}

/**
 * R20 consolidation: after a push took its objective, the troops that are free gather on the captured ground on the side
 * facing the enemy, and the works dig a fire line there (actionAIWorks.digConsolidation: a trench across the line of
 * contact and, when the wallet allows, a bunker or an anti-armour emplacement). Runs during the consolidate beat.
 */
function consolidate(game, civ, p, bases, owned, foe) {
  const a = p.adapt, site = game.siteById.get(a.hold);
  if (!site || site.owner !== civ.id) return;
  const toward = foe || bases.find((s) => s !== site) || null;
  if (!toward) return;
  const line = game.lerpPoint(site, toward, Math.min(.5, 2.6 / Math.max(.1, distance(site, toward))));
  if (game.time >= (a.gatherAt || 0)) {
    a.gatherAt = game.time + 15;
    const busy = new Set([...(p.troops || []), ...picketIds(p), ...(p.wounded || []), ...probeIds(p), p.scoutId]);
    const idle = owned.filter((u) => !busy.has(u.id) && !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 && !u.goal && !u.attack && !u.inside &&
      distance(u, site) < 22 && distance(u, line) > 3).slice(0, 16);
    if (idle.length) moveGroup(game, idle, line, { mode: 'assault' });
  }
  digConsolidation(game, civ, p, bases, owned, line, toward);
}

/**
 * R10: the enemy bases allied AIs are attacking right now (their objectives), each with the force of the troops the
 * allies have committed to it (R10 verify: counted in the odds of a team's final assault).
 */
function alliedObjectives(game, civ) {
  const out = new Map();
  for (const c of game.civs) {
    const q = c.aiPlan;
    if (c === civ || !c.alive || !q || !(game.allied(civ.id, c.id) || inPact(game, civ.id, c.id))) continue;   // ffapace: + coalition partners
    if (!((q.state === 'Attacking' || q.state === 'Final Assault') && q.target)) continue;
    let f = 0;
    for (const id of q.troops || []) { const u = game.units.get(id); if (u) f += force(u); }
    out.set(q.target, (out.get(q.target) || 0) + f);
  }
  return out;
}

/**
 * R10 team play: a teammate's base (human or AI) under an attack its own forces there cannot hold gets a relief force
 * from this AI when it is within reach (45 of our main base), so a team is not taken apart one member at a time. Every
 * 10 s, one relief at a time (p.guard, 60 s): units outside the current operation first, up to 40 % of the army,
 * enough for 1.2x the attackers' strength over the defenders'. The teammate is told help is coming.
 */
const RELIEF = { reach: 45, radius: 7, share: .4, every: 10, duty: 60 };
function relieveAllies(game, civ, p, owned, grid, home) {
  if (!home || game.time < (p.reliefAt || 0) || p.guard && p.guard.until > game.time) return;
  p.reliefAt = game.time + RELIEF.every;
  let best = null;
  for (const s of game.sites) {
    if (!s.slots || !s.hq || s.owner < 0 || s.owner === civ.id || !game.allied(civ.id, s.owner) || distance(s, home) > RELIEF.reach) continue;
    const foes = grid.near(s, RELIEF.radius).filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0);
    if (foes.length < 3) continue;
    let held = 0;
    for (const u of game.movers.query(s.x, s.z, RELIEF.radius, [])) if (u.hp > 0 && !u.auto && u.owner !== civ.id && game.allied(civ.id, u.owner) && ACTION_UNITS[u.type].atk > 0) held += force(u);
    const gap = sumForce(foes) * 1.2 - held;
    if (gap <= 0) continue;
    const score = gap - distance(s, home) * 2;
    if (!best || score > best.score || score === best.score && s.id < best.s.id) best = { s, gap, score, foes };
  }
  if (!best) return;
  const busy = new Set([...picketIds(p), ...(p.wounded || []), ...probeIds(p), p.scoutId]), operation = new Set(p.troops);
  const pool = owned.filter((u) => !busy.has(u.id) && !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 && !u.inside && !u.grounded && u.type !== 'militia' && !(u.brokenUntil > game.time))
    .sort((a, b) => Number(operation.has(a.id)) - Number(operation.has(b.id)) || distance(a, best.s) - distance(b, best.s) || a.id - b.id);
  const most = Math.max(4, Math.floor(owned.length * RELIEF.share)), group = [];
  for (const u of pool) { if (group.length >= most || group.length >= 3 && sumForce(group) >= best.gap) break; if (distance(u, best.s) < RELIEF.reach + 10) group.push(u); }
  if (group.length < 3) return;
  const ids = new Set(group.map((u) => u.id));
  p.guard = { ids: [...ids], until: game.time + RELIEF.duty };
  p.troops = p.troops.filter((id) => !ids.has(id));
  moveGroup(game, group, game.lerpPoint(best.s, best.foes[0], .5), { mode: 'assault', urgent: true });
  note(game, p, `Relieving an ally at ${best.s.name}.`);
  if (game.civs[best.s.owner]?.human) {} /* quiet alerts (2026-12-29, user: "remove the alerts and information on what the AI is doing and what's being attacked"): no message */
}

/**
 * R54: our objective is an ally's site now. When hostile ground forces are near it, the troops already committed to it
 * (or the nearest few) guard it for 45 s (p.guard keeps them out of other drafts); otherwise they are simply released.
 * The site is avoided as an objective for two minutes either way.
 */
function supportAllySite(game, civ, p, owned, grid, site) {
  const live = game.siteById.get(site.id) || site;
  const threat = grid.near(live, 7).filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0);
  const sent = new Set(p.troops);
  objective(game, p, 'Preparing');
  p.avoid = live.id; p.avoidUntil = game.time + 120;
  if (!threat.length) { note(game, p, `${live.name} is held by an ally: objective dropped.`); return; }
  const held = reservedIds(game, p);   // behaviour pass: pickets, probes and the scout keep their jobs
  const pool = owned.filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 && !u.grounded && !held.has(u.id))
    .sort((a, b) => Number(sent.has(b.id)) - Number(sent.has(a.id)) || distance(a, live) - distance(b, live) || a.id - b.id);
  const want = sumForce(threat) * 1.4, guard = [];
  for (const u of pool) { if (guard.length >= 4 && sumForce(guard) >= want || guard.length >= 16) break; if (distance(u, live) < 25) guard.push(u); }
  if (!guard.length) return;
  p.guard = { ids: guard.map((u) => u.id), until: game.time + 45 };
  moveGroup(game, guard, game.lerpPoint(live, threat[0], .5), { mode: 'assault', urgent: true });
  note(game, p, `Helping an ally hold ${live.name}.`);
}

function troopsFor(p, own, n, requireCapture, game = null) {
  const wounded = new Set([...(p.wounded || []), ...(p.hiveStrike?.ids || []), ...(game && p.guard && p.guard.until > game.time ? p.guard.ids : []), ...probeIds(p)]), pickets = picketIds(p);   // + a Blight hive strike group, + a guard on duty, + a probe (R20)
  // AI_OPERATIONS.md: squads holding a capture that is under way are not recalled (a defence used to pull them off a
  // ruin at 14-17 of 20 s, and the progress decayed)
  const keep = game && p.keepCapture && game.siteById.get(p.keepCapture.site);
  const held = keep && keep.by === p.keepCapture.civ && keep.progress > 0 && keep.owner !== p.keepCapture.civ ? keep : null;
  if (p.keepCapture && !held) p.keepCapture = null;
  const available = own.filter((u) => !ACTION_UNITS[u.type].air && !wounded.has(u.id) && !pickets.has(u.id) &&
    !(held && distance(u, held) <= held.radius));
  const active = new Map(available.map((u) => [u.id, u]));
  let group = p.troops.map((id) => active.get(id)).filter(Boolean);
  if (group.length < n) {
    const assigned = new Set(group.map((u) => u.id));
    const sorted = available.filter((u) => u.id !== p.scoutId && !assigned.has(u.id)).sort((a, b) =>
      Number(ACTION_UNITS[b.type].capture && requireCapture) - Number(ACTION_UNITS[a.type].capture && requireCapture) ||
      force(b) - force(a) || a.id - b.id);
    group.push(...sorted.slice(0, n - group.length));
    p.troops = group.map((u) => u.id);
  }
  return group;
}

function approach(game, p, group, point, mode) {
  if (!group.length) return false;
  if (group.filter((u) => distance(u, point) < 2.8).length >= Math.max(1, Math.ceil(group.length * .7))) return true;
  const nearest = Math.min(...group.map((u) => distance(u, point)));
  if (p.best > nearest + .65) { p.best = nearest; p.progressAt = game.time; }
  const moving = group.some((u) => u.goal);
  if (p.issued && (moving && game.time - p.progressAt < 19 || game.time - p.issued < 8)) return true;
  // perf: only members that are not already on their way (or fighting) are ordered again
  const fresh = group.filter((u) => needsOrder(game, u, point, 2.8));
  const result = fresh.length ? moveGroup(game, fresh, point, { mode, exact: mode === 'assault' }) : {};
  if (result.deferred) return true;
  p.issued = game.time;
  if (result.error || p.progressAt + 24 < game.time) {
    p.failures++;
    p.progressAt = game.time;
    note(game, p, result.error || 'Regrouping after a stalled approach.');
  }
  return !result.error;
}

function tacticalSupport(game, civ, own, observed) {
  let decisions = 0;
  const grid = enemyGrid(observed), aa = observed.filter((a) => a.type === 'air_defense');
  for (const u of own) {
    if (decisions >= 8) break;
    const d = ACTION_UNITS[u.type];
    if (d.air && d.ability !== 'scan') continue;   // R55: the air wing flies the aircraft (actionAIAir.airWing)
    if (u.abilityReady > game.time) continue;
    let use = false, point;
    if (d.ability === 'repair' && d.passive) use = false;   // automatic (the repair drone team, 2026-12-23; the support truck before it)
    else if (d.ability === 'repair') use = own.some((v) => v.hp < v.maxHp * .70 && distance(u, v) < 3.2) || game.roads.edgesOf(u.tile).some((e) => e.cond < 70);
    else if (d.ability === 'cover') use = !u.goal && game.time - u.lastCombat < 3;
    else if (d.ability === 'scan') use = !!u.goal && grid.any(u, d.vision + 2);
    else if (d.ability === 'focused_fire' || d.ability === 'intercept') use = !!u.target && observed.some((v) => v.id === u.target);
    else if (d.ability === 'bombard' && !u.goal) {
      // perf: the cluster size of each candidate is counted once (it was counted inside the sort comparator)
      const inRange = grid.near(u, d.range).filter((v) => !ACTION_UNITS[v.type].air && distance(u, v) >= (d.minRange || 0));
      const crowd = new Map(inRange.map((v) => [v, grid.near(v, 1).length]));
      point = inRange.sort((a, b) => crowd.get(b) - crowd.get(a))[0];
      use = !!point;
    } else if (d.ability === 'strike' && !u.airOrder) {
      point = observed.find((v) => ['tracked', 'wheeled'].includes(ACTION_UNITS[v.type].move) && distance(u, v) < 12);
      use = !!point;
    } else if (d.ability === 'gun_run' && !u.grounded && !['gun_run', 'return'].includes(u.airOrder?.kind)) {
      // Warthog: strafe ground forces (armour first) that no observed air defense covers; it is fragile under AA
      const covered = (v) => aa.some((a) => distance(a, v) < 4.5);
      const ground = grid.near(u, 12).filter((v) => !ACTION_UNITS[v.type].air && !covered(v));
      point = ground.find((v) => ['tracked', 'wheeled'].includes(ACTION_UNITS[v.type].move)) || ground[0];
      use = !!point;
    }
    if (use) { game.command(civ.id, { c: 'ability', ability: d.ability, units: [u.id], point: point && { x: point.x, z: point.z } }); decisions++; }
  }
  // strategic missiles: actionAIOps.strategicProgram (stalemates, silo, build, launch)
}

// Era upgrades on economy buildings and perimeters, and a New Base (1000) once the AI banks a surplus
// and has no ruin left to expand to. Placement follows the player rules (own territory, beside a road).
function developBases(game, civ, bases, own, p) {
  if (game.time < (p.developAt || 0)) return;
  // balance pass 2026-11-18: brutal invests in its economy first. Output upgrades (+40 % for 150-255 materials) pay
  // for themselves in about two minutes, so it buys them every 5 s, below its army floor, with a small margin and while
  // the strategic programme saves: that income is what pays for its army, its works and its missile.
  const eager = false;   // (Brutal's economy-first upgrades: retired with the single Adaptive difficulty, R9)
  p.developAt = game.time + (eager ? 5 : 10);
  const mine = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.done);
  const saving = !!p.nuke?.saving;
  const upgradeEconomy = () => {
    const starved = energyBound(game, civ);
    const economy = mine.filter((b) => (b.type === 'power_plant' || b.type === 'depot' && (eager || !saving) && !starved) && !b.project && (b.level || 1) < civ.age + 1)
      .sort((a, b) => (a.level || 1) - (b.level || 1) || Number(b.type === 'depot') - Number(a.type === 'depot') || a.id - b.id)[0];
    const cost = economy && ACTION_BUILDINGS[economy.type].levels.cost[(economy.level || 1) - 1];
    if (economy && civ.res.materials > cost.materials + (eager ? 60 : 280) && civ.res.energy > (cost.energy || 0) + (eager ? 20 : 60)) upgradeBuilding(game, civ, economy.id);
  };
  if (eager && civ.age >= 1) upgradeEconomy();
  // a base full of Materials Processors while energy binds: one processor beyond the first at a base with no free ring
  // site is pulled down (every 2 minutes at most); buildArmy puts an Energy Generator in its place
  if (energyBound(game, civ) && civ.res.materials > 4000 && game.time >= (p.convertAt || 0) && !bases.some((s) => openSlots(game, s).length)) {
    p.convertAt = game.time + 120;
    for (const s of bases) {
      const depots = facilitiesAt(game, s).filter((b) => b.type === 'depot' && b.done && !b.project).sort((a, b) => (a.level || 1) - (b.level || 1) || a.id - b.id);
      if (depots.length < 2) continue;
      if (!demolish(game, civ, depots[0].id).error) { note(game, p, `Converting a Materials Processor at ${s.name} to energy.`); break; }
    }
  }
  // fb/aiplay: processor and generator levels as soon as they pay (actionAIEconomy.ecoUpgrades; they waited for 70 % of
  // the army floor, which an AI under any pressure rarely had), not while a city waits for its headquarters
  if (!p.script && !game.horde && civ.age >= 1 && !waitingCity(game, civ, bases, p) && own.length >= armyFloor(game) * .45 && ecoUpgrades(game, civ, p)) return;
  if (own.length < armyFloor(game) * .7) return;
  if (civ.age >= 1) {
    if (!eager) upgradeEconomy();
  }
  // 2026-11-20 (BASE_MENU_REWORK.md §8): engineers, perimeter paths (anti-air answers enemy air), unit lines, the centre
  // turret, outposts and building levels, one purchase per pass
  // pacing (2026-12-22): a city waiting for its headquarters comes before the unit lines and the perimeter paths
  const settle = waitingCity(game, civ, bases, p);   // fb/aiplay: an opening settlement too
  if (!saving && (!settle || civ.res.materials > settlementCost(game, civ, settle.claimRoad).materials + 300)) aiUpgrades(game, civ, bases, own, p.observed || [], p);
  // (the New Base left the game 2026-11-20 and its replacement, the Outpost, fb/nooutpost 2026-12-24: the AI expands by
  // capturing settlements, the Expanding state)
}

// Perf (2026-11-19, TELEMETRY_ANALYSIS_2026-11-19 B1): a plan call is bounded.
//  * At most AI_SYNC_ROUTES members of the call's group orders are routed inside the call (none: a single late-game route can
//    take 100-300 ms); moveGroup queues the rest on game.groupJobs (saved with the game, routed a few a tick under
//    the tick's routing budget, as large AI orders already were). Routing was two thirds of all plan time (late-game
//    routes average ~6 ms, the worst take 100-300 ms) and the source of the 0.5-1.9 s calls.
//  * The two heavy stages alternate between calls (p.stage, saved with the plan): stage 0 the strategic programme and
//    base development, stage 1 the AI works pass. Perception, production, tactics, pickets and the operation run on
//    every call.
//  * At most AI_GROUP_ORDERS group orders per call (actionAIOps.moveGroup): the flow field each one primes was the
//    next largest cost once routing left the call; a deferred order goes out on a later call.
//  * Seen enemies are bucketed once per call (enemyGrid); site and unit queries no longer filter the whole list.
export const AI_SYNC_ROUTES = 0;
// group orders (4+ ground units, each priming a flow field) per plan call; urgent withdrawals are not counted
export const AI_GROUP_ORDERS = 3;
function capSyncRoutes(game) {
  const limit = GROUP_ROUTE?.aiTick;
  if (!limit || !Array.isArray(game.groupJobs)) return;
  const spent = game.groupSpent ??= { tick: -1, n: 0 };
  if (spent.tick !== game.tickN) { spent.tick = game.tickN; spent.n = 0; }
  spent.n = Math.max(spent.n, limit - AI_SYNC_ROUTES);
}

export function planActionAI(game, civ) {
  aiOrders.left = AI_GROUP_ORDERS;
  try { plan(game, civ); } finally { aiOrders.left = Infinity; }
}

// 0.8.1: [first new headquarters (s), then at most one per (s)] by difficulty; Hard and up: no limit
const SETTLE = { easy: [360, 300] };   // (a Standard limit of [240, 150] was tried: it lost to Relaxed again)
function plan(game, civ) {
  const p = civ.aiPlan;
  // R9: the Adaptive band plans every ~2.9 s at Standard down to ~1.9 s at Expert
  p.next = game.time + Math.round((3.4 - .5 * aiLevel(civ)) * 10) / 10;
  capSyncRoutes(game);
  coalitionStep(game, powers);   // ffapace: rivals ally against a runaway leader (lateFronts.js, every 10 s)
  const stage = p.stage = ((p.stage ?? 1) + 1) % 2;
  // base engineers (u.auto) work on their own and are never drafted into operations
  const owned = [...game.units.values()].filter((u) => u.owner === civ.id && !u.auto && !ACTION_UNITS[u.type].drone);   // repair drones fly themselves
  const bases = game.sites.filter((s) => s.owner === civ.id && s.slots).sort((a, b) => b.tier - a.tier || a.id - b.id);
  const home = bases[0] || game.sites[civ.id];
  const known = [...civ.siteIntel.values()];
  // fb/aiplay (2026-12-25): the map is not hidden information (fogBase: a player sees every site as it was at match start),
  // so a site never seen counts as known in that state, rival start positions excepted; the AI expanded only to sites its
  // scout had passed, a minute or more after a player could head for them
  if (!game.horde && !p.script) { const fb = fogBaseOf(game); if (fb) for (const s of game.sites) if (s.start === undefined && !civ.siteIntel.has(s.id)) { const r = fb.sites.get(s.id); if (r) known.push(r); } }
  // 2026-12-23: an enemy repair drone is no threat to answer (no weapon): left out of the picture
  const enemy = [...game.units.values()].filter((u) => game.hostile(civ.id, u.owner) && game.sees(civ, u) && !ACTION_UNITS[u.type].drone);
  // W2: short strategic memory. Enemy air seen recently (decays to half in ~2.3 min) drives AA and fighter
  // production; the strongest enemy force seen recently (half-life ~3.5 min) is what field superiority is judged against.
  p.enemyAir = Math.max(enemy.filter((u) => ACTION_UNITS[u.type].air).length, (p.enemyAir || 0) * .985);
  Object.defineProperty(p, 'observed', { value: enemy, writable: true, configurable: true, enumerable: false });   // not saved
  // aicomp (2026-12-21): the picture of each enemy's army mix (seen units, remembered with decay, and scouted defences),
  // read by production, the air arm and the upgrades (actionAIComposition.js); it works every COMP.every s
  if (!game.horde) updatePicture(game, p, enemy, knownDefences(game, civ, p), aiProfile(civ).skill.counter || 0);
  p.enemyPeak = Math.max(sumForce(enemy), (p.enemyPeak || 0) * .99);
  p.checked ??= {};
  for (const s of game.sites) if (s.slots && civ.visible[s.tile]) p.checked[s.id] = game.time;
  // 0.8.1 (difficulty separation): Relaxed expands slowly and readably: its first new headquarters from minute 6, then one
  // every five minutes (it out-grew Standard by settling its second base at minute 3-4)
  // Expansion tempo is the clearest difficulty axis in AI-vs-AI runs (Relaxed slow, the others whenever they can afford it)
  const tempo = null;   // (Relaxed's slow settling, SETTLE, retired with the single Adaptive difficulty, R9)
  const settleOk = (!tempo || game.time >= Math.max(tempo[0], (p.settledAt ?? -1e9) + tempo[1])) && (!p.script?.proxy || proxySettles(game, civ));
  for (const s of bases) if (!s.hq && settleOk && !establish(game, civ, s).error) { p.settledAt = game.time; break; }
  const grid = enemyGrid(enemy);
  // aimatch (2026-12-22): an early armoured push seen massing or coming (actionAIRush): alert, works on the approach
  rushStep(game, civ, p, owned, bases, enemy, (s, toward) => braceAxis(game, civ, p, s, toward), (text) => note(game, p, text));
  if (stage === 0) strategicProgram(game, civ, p, owned, enemy, bases);
  buildArmy(game, civ, bases, owned, enemy, p, p.script?.proxy ? proxyEconomy(game, civ, bases, owned) : null);
  if (stage === 0) developBases(game, civ, bases, owned, p);
  else aiWorks(game, civ, bases, owned, enemy, p);
  tacticalSupport(game, civ, owned, enemy);
  airWing(game, civ, p, owned, enemy, bases, home);   // R55: fighters, helicopters, bombers, drones and recon by role
  const blightHold = !!game.horde && blightStep(game, civ, owned, enemy, home, p);
  if (game.horde) mireMoveReact(game, civ, owned);   // the Mire's tells: shells on the pile and the bulge, a reserve to the flank
  const adapt = adaptStep(game, civ, p, owned, armyFloor(game));   // R9/R20: the rubber band and the beats
  styleNotice(game, civ, p, enemy);   // aimatch: the player is told which way this commander leans, on first contact
  evacuateWounded(game, civ, owned, home, p);
  managePickets(game, civ, p, owned, enemy);
  // fb/aiplay: in the opening, pairs of infantry take the free outposts near home in parallel (actionAIEconomy.grabOutposts)
  if (!p.script && (p.grab || game.time < 600)) {
    const held = reservedIds(game, p), troops = new Set(p.troops);
    for (const g of p.grab || []) for (const id of g.ids) held.delete(id);
    grabOutposts(game, civ, p, owned.filter((u) => !held.has(u.id) && !troops.has(u.id)), enemy, home, secureSite, moveGroup);
  }
  if (!blightHold) regroupStragglers(game, civ, p, owned, bases);   // behaviour pass: lone idle units rejoin a base
  aiTactics(game, civ, owned, enemy, p);   // round 3: battle tactics by difficulty (actionAITactics.js)
  if (!blightHold) runFront(game, civ, p, owned, enemy, home);   // ffapace: a second front runs its own operation
  if (blightHold) return;   // a co-op Blight wave: the army holds the base (blightStep), no operations

  // Retreats commit for a bounded period. The operation cannot flip back into attack
  // on the next planning tick, and threat estimates use observed forces only.
  if (p.recoverUntil > game.time) {
    // (repairs at home are automatic: base engineers and the repair drone teams)
    scout(game, civ, owned, home, p, enemy);
    return;
  }
  const troopSet = new Set(p.troops);
  const committed = owned.filter((u) => troopSet.has(u.id));
  const opposed = nearAny(enemy, committed, 5.5);
  // a Final Assault (a concentrated attack on an objective judged assailable) is only broken off at 2.4x
  // round 3: strength judged by battleForce (armour against the weapons that can hurt it, posture), not attack x health
  const outmatched = committed.length >= 3 && opposed.length >= 3 &&
    battleForce(game, opposed, committed) > battleForce(game, committed, opposed) * (p.state === 'Final Assault' ? 2.4 : 1.85);
  if (outmatched && !grid.any(home, 4)) {
    if ((p.state === 'Attacking' || p.state === 'Final Assault') && p.target) failed(game, p, p.target);
    // round 3: a broken squad keeps falling back on its own (an order would cancel the break)
    game.command(civ.id, { c: 'withdraw', units: committed.filter((u) => !(u.brokenUntil > game.time)).map((u) => u.id) });
    // Relaxed takes a long breather after a beaten attack (the player gets time to counter); the others regroup faster
    objective(game, p, 'Recovering'); p.recoverUntil = game.time + 23;
    note(game, p, 'Withdrawing to repair and gather a mixed reinforcement force.');
    return;
  }

  // round 3: a lone scout or an unarmed truck at a base no longer recalls the whole army (one buggy could pull an AI's
  // army home, and the recall cost Standard its economy: Relaxed, with a smaller radius, out-teched it); it takes two
  // armed ground units or one with real punch (a tank, an armoured car)
  const raiders = (s, r) => { let n = 0, f = 0; for (const u of grid.near(s, r)) { const d = ACTION_UNITS[u.type]; if (d.atk > 0 && (!d.air || d.atk >= 20)) { n++; f += force(u); } } return n >= 2 || f >= 11; };
  const defended = bases.find((s) => raiders(s, 6.3));
  const enemiesNearHome = defended ? grid.near(defended, 7) : [];
  // A raid on a base that a large army can absorb is met by a proportional garrison while the main
  // operation continues; a real threat recalls everything.
  const operating = p.state === 'Attacking' || p.state === 'Final Assault' || p.state === 'Expanding';
  const raidForce = sumForce(enemiesNearHome), armyForce = sumForce(owned);
  // Stalemate pass (2026-11-19, TELEMETRY_ANALYSIS B6: 9 of 49 operations were recalled to defend): an operation is
  // recalled only by a real threat, an attack worth 45 % of the whole army, or a quarter of it with the headquarters
  // already under fire. Anything smaller is met by a proportional guard (up to half the army) while the operation
  // carries on. Small armies (under 12) still defend with everything.
  const hq = defended && headquarters(game, defended);
  const besieged = !!hq && hq.hp < hq.maxHp * .7 && grid.any(hq, 4.5, (u) => !ACTION_UNITS[u.type].air);
  // R10 (2026-12-19): a late operation already far out on its march (approachMarch) is recalled only by a siege of the
  // headquarters or an attack worth most of the army; a recall from 100+ away arrived too late and abandoned the attack
  const away = (p.state === 'Final Assault' || lateClock(game) > ADAPT.free) && p.state !== 'Expanding' && committed.length >= 6 && committed.reduce((n, u) => n + distance(u, home), 0) / committed.length > 40;
  const realThreat = owned.length < 12 || raidForce >= armyForce * (away ? .8 : .45) || besieged && raidForce >= armyForce * .25;
  if (defended && operating && !realThreat) {
    const vanguard = enemiesNearHome.find((u) => !ACTION_UNITS[u.type].air) || enemiesNearHome[0];
    if (game.time > (p.guardAt || 0)) {
      p.guardAt = game.time + 9;
      // behaviour pass: pickets, probes, the scout and the wounded keep their jobs (a picket in the guard walked between
      // its site and the guard post every few seconds); a previous guard may be drafted again
      const wounded = reservedIds(game, p), operation = new Set(p.troops);
      if (p.guard) for (const id of p.guard.ids) wounded.delete(id);
      // 2026-12-19 (order reversals): a Final Assault's troops stay with it; the guard comes from the rest of the army
      const keepOp = p.state === 'Final Assault';
      const pool = owned.filter((u) => !wounded.has(u.id) && !u.grounded && ACTION_UNITS[u.type].atk > 0 && !ACTION_UNITS[u.type].air && !(u.brokenUntil > game.time) && !(keepOp && operation.has(u.id)))
        .sort((a, b) => Number(operation.has(a.id)) - Number(operation.has(b.id)) || distance(a, defended) - distance(b, defended) || a.id - b.id);
      const guard = [];
      const most = Math.max(30, Math.floor(owned.length * .5));
      for (const u of pool) { if (sumForce(guard) >= raidForce * 1.7 && guard.length >= 3 || guard.length >= most) break; guard.push(u); }
      const ids = new Set(guard.map((u) => u.id));
      p.troops = p.troops.filter((id) => !ids.has(id));
      p.guard = { ids: [...ids], until: game.time + 20 };
      // fb/aitrench: the guard fills the trenches facing the raid first (aiTrenches.manDefence); the rest go to the post
      const holders = manDefence(game, civ, p, guard, defended, vanguard, enemy, moveGroup);
      const post = game.lerpPoint(defended, vanguard, .72), fresh = guard.filter((u) => !holders.has(u.id) && needsOrder(game, u, post, 2.8));
      if (fresh.length) moveGroup(game, fresh, post, { mode: 'assault', urgent: true });
    }
  } else if (defended) {
    // a capture under way keeps its holders while the rest of the army defends (troopsFor skips them)
    const capturing = p.state === 'Expanding' && game.siteById.get(p.target);
    if (capturing && capturing.by === civ.id && capturing.progress >= capturing.captureTime * .5 && capturing.owner !== civ.id) p.keepCapture = { site: capturing.id, civ: civ.id };
    objective(game, p, 'Defending', defended.id);
    const group = troopsFor(p, owned, Math.min(80, owned.length), false, game);
    const vanguard = enemiesNearHome.find((u) => !ACTION_UNITS[u.type].air) || enemiesNearHome[0];
    // fb/aitrench: infantry first man the trenches facing the attackers (aiTrenches.manDefence) and are left out of the
    // approach while they hold
    const holders = manDefence(game, civ, p, group, defended, vanguard, enemy, moveGroup);
    approach(game, p, holders.size ? group.filter((u) => !holders.has(u.id)) : group, game.lerpPoint(defended, vanguard, .72), 'assault');
    if (game.time > (p.defenseAt || 0)) {
      aiEmergencyWorks(game, civ, defended, vanguard, enemiesNearHome, p);   // AI_WORKS.md: list price only, sets p.defenseAt
    }
    return;
  }
  if (p.state === 'Defending') { objective(game, p, 'Recovering'); p.repelledAt = game.time; }
  // aimatch (2026-12-22): an armoured column close to a base while the anti-tank answer is still short: no attack (a
  // Final Assault excepted) and the army falls back to a line in front of its defences, to meet the tanks with its
  // works and its anti-tank squads rather than in the open (actionAIRush.rushStage)
  const rushLine = p.state !== 'Final Assault' && rushStage(game, p, owned);
  if (rushLine) {
    if (p.state === 'Attacking') { objective(game, p, 'Preparing'); note(game, p, 'Enemy armour close: falling back to the defences.'); }
    if (game.time >= (p.rush.stagedAt ?? -1e9) + 12) {
      p.rush.stagedAt = game.time;
      const held = reservedIds(game, p);
      const line = owned.filter((u) => !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 && !held.has(u.id) && !u.inside && !(u.brokenUntil > game.time) && !u.attack && needsOrder(game, u, rushLine, 3.5));
      if (line.length) moveGroup(game, line, rushLine, { mode: 'assault' });
    }
    scout(game, civ, owned, home, p, enemy);
    return;
  }
  relieveAllies(game, civ, p, owned, grid, home);   // R10: team play, a teammate's base under attack gets a relief force
  const attackCount = 13;
  // R10: the first push comes at 8-11 minutes (the style's opening), not at minute 4-5
  const opening = adaptiveOpening(game, civ);
  // R20: new attacks only in the push beat (after ADAPT.free, minute 35, the beats no longer hold an attack back)
  // polishai: not while easing off against a passive human (actionAIAdaptive.patient): the beats keep holding pushes back
  const beatOk = pushAllowed(civ) || lateClock(game) > ADAPT.free && !patient(game, civ);
  const clock = lateClock(game);   // aimatch: the closing bars run on the map's late-game clock (mapPace)
  const level = aiProfile(civ).skill.level || 0;
  // round 3 (timed push, Hard+): an attack just beaten off at home is answered at once while the attacker is weak, if
  // the army is still most of an attack force and at least the strongest force it has seen recently
  // aimatch: a repelled armoured push opens the counter-attack at any level (actionAIRush)
  // and a Turtler counter-attacks at any level (actionAIStyles)
  const counterPush = (level >= 2 || styleOf(civ).counter || game.time < (p.rushCounterUntil ?? -1e9)) && game.time - (p.repelledAt ?? -1e9) < 45 && owned.length >= attackCount * .8 && sumForce(owned) >= (p.enemyPeak || 0) * counterBar(game, p);   // polishai: 1.25 while a tank column is massed
  // W2: closing out. From minute 12 with clear field superiority (a 24-strong army, 1.8x the strongest enemy force
  // seen recently), or past minute 16 with a 30-strong army, the AI stops expanding and commits to a Final Assault
  // on the weakest enemy headquarters, keeps feeding it reinforcements and stays on that target until it falls
  // (or the assault is beaten back).
  // round 3 (no stalemates: 4 of 8 large-map AI matches were undecided at 25 min): the bar falls as the match ages, to a
  // 22-strong army at parity from minute 19 and any 16-strong army from minute 23, so every match builds to a conclusion
  // R10 (4v4s ended in 15 minutes): the closing bars come later (R10 verify 2026-12-19, ADAPT.close: superiority from minute 20, a
  // 30-strong army from 25, parity from 30, any 16-strong army from 35), and only in the push beat
  const [c1, c2, c3, c4] = ADAPT.close;
  const closing = beatOk && clock > c1 && (owned.length >= 24 && sumForce(owned) > Math.max(p.enemyPeak, 1) * 1.8 || clock > c2 && owned.length >= 30 ||
    clock > c3 && owned.length >= 22 && sumForce(owned) > (p.enemyPeak || 0) * .9 || clock > c4 && owned.length >= 16);
  const final = p.state === 'Final Assault';
  if (p.target && (p.failures >= (final ? 5 : 3) || game.time - p.progressAt > (final ? 150 : 85))) {
    if (p.state === 'Attacking' || final) failed(game, p, p.target);
    p.avoid = p.target;
    p.avoidUntil = game.time + 50;
    note(game, p, 'Operation ended after bounded recovery.');
    objective(game, p, 'Recovering');
  }
  // (the region lookup only for sites chooseExpansion can take: a fresh region table costs a flood fill)
  // round 2 (blight-sim): in the co-op Blight modes only settlements within 18 of the main base, which one army can hold
  const nearOnly = game.horde && game.horde.mode !== 'versus' && game.horde.mode !== 'outbreak';
  // Blight lane maps (2026-12-13): everything inside the gates is held ground (nearer the players' middle than any gate)
  const lanes = nearOnly ? game.horde.lanes : null, inside = lanes?.length ? Math.min(...lanes.map((L) => Math.hypot(L.gx - game.horde.cx, L.gz - game.horde.cz))) - 4 : 0;
  const heldGround = (s) => distance(s, home) < 18 || inside > 0 && Math.hypot(s.x - game.horde.cx, s.z - game.horde.cz) < inside;
  // R54: never a site an ally holds or is capturing (allyClaim reads the live site, not stale intel)
  const expansion = chooseExpansion(game, civ, known.filter((s) => !s.hq && (s.owner < 0 || game.hostile(civ.id, s.owner)) && !allyClaim(game, civ, s.id) && (!nearOnly || heldGround(s)) && (s.id !== p.avoid || game.time > p.avoidUntil) &&
    canReach(game, { type: 'rifle_squad', x: home.x, z: home.z }, s)), home, enemy);
  // 2026-12-12 (blight request): The Blight's civ (civ.horde) has no bases to plan operations against
  const rival = (id) => id >= 0 && game.hostile(civ.id, id) && game.civs[id]?.alive && !game.civs[id].horde;
  const enemyBases = known.filter((s) => s.hq && rival(s.owner) && (s.id !== p.avoid || game.time > p.avoidUntil));
  // W2: a rival's capital that was never scouted is presumed to be held by that rival (start positions are known)
  for (const c of game.civs) {
    const capital = game.sites[c.id];
    if (rival(c.id) && capital && !civ.siteIntel.has(capital.id) && (capital.id !== p.avoid || game.time > p.avoidUntil))
      enemyBases.push({ id: capital.id, x: capital.x, z: capital.z, radius: capital.radius, owner: c.id, hq: -1, tier: 1, presumed: true });
  }
  // 2026-12-19 late game (actionAIWaves): a rival's base last seen without its headquarters is presumed rebuilt, and with
  // no enemy base known at all a large army hunts for one instead of taking neutral sites
  presumeBases(game, civ, p, known, enemyBases, rival);
  const hunt = huntFirst(game, civ, enemyBases, closing, owned.length, rival);
  // nearest first; when closing, the weakest first: lightly garrisoned, and belonging to the rival with the fewest
  // bases left (finishing a player ends the match). The current target is sticky, so the AI stops dithering.
  const garrisonAt = (s) => sumForce(grid.near(s, 8));
  const defences = knownDefences(game, civ, p);
  // Stalemate pass (2026-11-19): what holds an objective is its garrison plus the armed works seen around it (attack
  // value x1.4 for their armour; works seen before this pass count 18). The odds compare it with the army's strike
  // force; closing in, the weakest objective ranks first by those odds, not by its garrison alone.
  const strikeForce = armyForce * .85;
  const defenceAt = (s) => garrisonAt(s) + defences.reduce((n, d) => n + (distance(d, s) < 6 ? (d.atk ?? 18) * 1.4 : 0), 0);
  // R10 verify (2026-12-19): the troops allied AIs have committed to the same objective count too. Judged alone, one AI's
  // army never had the odds on a base a whole enemy team stood around, so 4v4 AIs kept taking outposts instead
  const odds = (s) => (strikeForce + (allyTargets.get(s.id) || 0) * .85) / Math.max(1, defenceAt(s) * 1.2);
  // round 3: Standard+ weighs how well held an objective is (and how close its owner is to elimination) at any time, not
  // only when closing, so it goes for the weak rival rather than the nearest fortress
  // 0.8.1 (no Decisive Domination any more: a beaten rival on its last base kept the match alive while the leader took a
  // stronger rival apart base by base): closing in, a rival's last base ranks 14 nearer, each further base 8 further
  const left = (s) => enemyBases.filter((o) => o.owner === s.owner).length;
  // ffapace (lateFronts ROUTE_RANK): closing in from minute 15, the distance is the ground route's (a base on the way first)
  const rank = (s) => rankDistance(game, home, s, closing) + (closing ? Math.min(40, defenceAt(s) / Math.max(1, strikeForce) * 30) + (left(s) - 1) * 8 - (left(s) === 1 ? 14 : 0) :
    level >= 1 ? Math.min(15, defenceAt(s) / Math.max(1, strikeForce) * 12) + (enemyBases.filter((o) => o.owner === s.owner).length - 1) * 2 : 0) -
    (s.id === p.target ? 12 : 0) + (p.failedAt?.[s.id] || 0) * 9 + defences.filter((d) => distance(d, s) < 6).length * 1.5 +
    // aisiege (2026-12-24): closing in, an open base before a walled one, unless the walled one finishes its owner
    wallBypass(game, s, closing, left(s)) +
    // R10: shared fronts. Teammates spread their pushes over different enemy bases (a base an allied AI is already
    // attacking ranks 8 further), except when closing in, where joining the ally's final assault finishes a rival (R10
    // verify: 25 nearer, was 6; base-to-base distances on the 4v4 maps run to 100-200, so 6 rarely changed the choice)
    // 2026-12-19 late game (actionAIWaves.teamBias): the team converges on one base, with a feint on another
    teamBias(game, civ, s.id, closing, allyTargets);
  // perf: one rank per site (the comparator filtered the enemy and defence lists twice per comparison)
  const allyTargets = alliedObjectives(game, civ);
  const ranks = new Map(enemyBases.map((s) => [s, rank(s)]));
  enemyBases.sort((a, b) => ranks.get(a) - ranks.get(b) || a.id - b.id);
  // R20: a probe feels out the nearest enemy base's front; a consolidating army digs in where its push ended
  runProbe(game, civ, p, owned, enemy, home, enemyBases[0], moveGroup);
  // aimatch (2026-12-22): a Raider's raid party between pushes, at outposts, supply relays and lightly held economies
  if (adapt?.style === 'raider' || p.party) {
    const busy = reservedIds(game, p);
    for (const id of p.party?.ids || []) busy.delete(id);
    if (['Attacking', 'Final Assault', 'Expanding'].includes(p.state)) for (const id of p.troops) busy.add(id);
    raidParty(game, civ, p, owned, enemy, home, busy, runRaid, moveGroup);
  }
  if (adapt.beat === 'consolidate') consolidate(game, civ, p, bases, owned, enemyBases[0]);
  let target = known.find((s) => s.id === p.target) || enemyBases.find((s) => s.presumed && s.id === p.target);
  if (target && hunt && p.state === 'Expanding') { objective(game, p, 'Preparing'); target = null; }
  // pacing (2026-12-22, pacing.js): a Final Assault on a fallen headquarters moves on to the rival's next base after a minute
  // fb/endgame: a decided match moves on sooner, to the rival's base nearest the fallen one (endgame.js)
  const finishing = !!target && !target.hq && decided(game, p, target, enemyBases);
  let onward = target && p.state === 'Final Assault' ? ruinMoveOn(game, civ, p, target, enemyBases, finishing ? ENDGAME.hold : RUIN_MOVE_ON.hold) : null;
  if (onward && finishing && ENDGAME.onward) onward = nearestOnward(target, enemyBases) || onward;
  if (onward) {
    note(game, p, `${game.siteById.get(target.id)?.name || 'The objective'} has fallen: the assault moves on to ${game.siteById.get(onward.id)?.name || 'the next base'}.`);
    p.avoid = target.id; p.avoidUntil = game.time + RUIN_MOVE_ON.avoid; p.ruinAt = null;
    objective(game, p, 'Final Assault', onward.id);
    target = onward;
  }
  if (target?.owner === civ.id) { leavePicket(game, civ, p, owned, target); objective(game, p, 'Consolidating'); target = null; }
  // R54: the objective was taken (or is being taken) by an ally meanwhile: drop it. The troops on their way stood in a
  // zone they can never capture; if enemies threaten the ally's site they guard it for a while instead.
  if (target && p.state !== 'Defending' && allyClaim(game, civ, target.id)) { supportAllySite(game, civ, p, owned, grid, target); target = null; }
  // Stalemate pass: a Final Assault is called only on an objective the army can take (odds >= 1.25). Closing in on a
  // fortress it cannot take (78 % of AI minutes were "Final Assault" in the 4v4, 18 % of operations captured anything),
  // the AI keeps taking the enemy's outposts and lesser bases instead (expansion, below) and the strategic programme
  // works on the fortress.
  const assailable = !!enemyBases[0] && odds(enemyBases[0]) >= 1.25;
  // superiority interrupts expansion and lesser operations for the final assault (or the hunt, below)
  if (target && closing && assailable && !['Attacking', 'Final Assault', 'Defending'].includes(p.state)) target = null;
  if (target && closing && assailable && p.state === 'Attacking' && enemyBases[0].id === target.id) objective(game, p, 'Final Assault', target.id);
  // Do not march into a defence that is visibly stronger than the army that would attack it.
  const garrison = enemyBases[0] ? garrisonAt(enemyBases[0]) : 0;
  // round 3 (difficulty separation: Relaxed beat Standard 14-0 in 2-player AI matches): Standard+ judges an unscouted
  // objective by the strongest enemy force it has seen recently, not as empty, so it no longer throws its army at a
  // defended headquarters at minute 7. The bar falls after minute 15. Relaxed keeps the old, readable mistake.
  const expected = level >= 1 ? Math.max(garrison, (p.enemyPeak || 0) * (game.time < 900 ? .9 : .6)) : garrison;
  const canAssault = beatOk && !rushHolds(game, p, owned) && owned.length >= Math.max(attackCount, level >= 1 ? armyFloor(game) : 0, pushSize(game, civ, armyFloor(game))) && game.time > opening && sumForce(owned) * .85 > expected * 1.2 ||
    counterPush && owned.length >= 8;
  if (counterPush && !p.target && enemyBases.length && !p.pushNoted) { p.pushNoted = true; if (adapt) adapt.counters = (adapt.counters || 0) + 1; note(game, p, 'Counter-attack while the enemy regroups.'); }
  if (!counterPush) p.pushNoted = false;
  // R20 verify (2026-12-19): a push that ended this very plan (its objective taken, or the operation timed out) does not
  // chain straight into the next attack: the beat (consolidate / breather) is decided at the next plan. Before, the
  // next push was launched in the same plan and the consolidate beat was never held (0 % of AI time in the 4v4 check).
  const ended = p.pushEnd?.at === game.time && clock <= ADAPT.free;
  if (!target) {
    if (expansion && !hunt && (!closing || !assailable || ended) && (bases.length < 3 || !canAssault || !enemyBases.length || closing || ended)) objective(game, p, bases.length ? 'Expanding' : 'Recovering', expansion.id);
    else if ((canAssault || closing) && enemyBases.length && !ended) // round 3: Relaxed never all-ins before it is closing (it breaks off a losing attack at 1.85x, not 2.4x)
      objective(game, p, closing && assailable || enemyBases.length === 1 && owned.length >= 19 && level >= 1 && (clock > RUSH.finalFrom || !!p.script?.proxy) ? 'Final Assault' : 'Attacking', enemyBases[0].id);   // polishai: not before minute 18
    else if (game.time > 40) objective(game, p, 'Preparing');
    target = known.find((s) => s.id === p.target) || enemyBases.find((s) => s.presumed && s.id === p.target);
  }
  // behaviour pass (2026-12-19): not in a co-op Blight match, where there is no rival base to find: the hunt marched three
  // quarters of the army across the map every 20 s and the wave hold marched it back (60-100 tile swings)
  if (!target && !enemyBases.length && !nearOnly && (closing || owned.length >= attackCount * 1.6) && game.time > opening) {
    // W2: a large army with no known enemy base hunts for one: it sweeps the base sites it has not seen for 2.5
    // minutes (where a rival may have rebuilt), nearest to the army first. Before this it probed unexplored ground
    // near the map's centre, and expanded instead whenever a ruin was free, so beaten rivals survived for good.
    if (game.time > (p.probeAt || 0)) {
      p.probeAt = game.time + 20;
      const group = owned.filter((u) => !ACTION_UNITS[u.type].air && !u.attack && !(p.wounded || []).includes(u.id))
        .slice(0, Math.max(6, Math.floor(owned.length * .75)));
      const centre = group.length ? { x: group.reduce((n, u) => n + u.x, 0) / group.length, z: group.reduce((n, u) => n + u.z, 0) / group.length } : home;
      const site = game.sites.filter((s) => s.slots && !(s.owner >= 0 && game.allied(civ.id, s.owner)) && game.time - (p.checked[s.id] ?? -1e9) > 150)
        .sort((a, b) => distance(a, centre) - distance(b, centre) || a.id - b.id)[0];
      const ahead = site || frontier(game, civ, home, p)[0];
      const fresh = ahead ? group.filter((u) => needsOrder(game, u, ahead)) : [];
      if (ahead && group.length && (!fresh.length || !moveGroup(game, fresh, ahead, { mode: 'assault' }).error)) note(game, p, 'Hunting for the enemy.');
      else if (site) p.checked[site.id] = game.time;
    }
    scout(game, civ, owned, home, p, enemy);
    return;
  }
  if (!target) { scout(game, civ, owned, home, p, enemy); return; }
  const attacking = p.state === 'Attacking' || p.state === 'Final Assault';
  // an outpost held by a rival is taken by a stronger group once the army is closing in (stalemate pass)
  const held = !attacking && closing && target.owner >= 0 && target.owner !== civ.id;
  // 0.8.1: Standard+ takes a contested settlement (enemies seen within 9 of it) with most of its army, not a detachment
  const contestedSite = !attacking && level >= 1 && enemy.some((e) => !ACTION_UNITS[e.type].air && distance(e, target) < 9);
  const group = troopsFor(p, owned, Math.min(attacking ? 160 : held || contestedSite ? Math.min(30, Math.max(12, Math.round(owned.length * (contestedSite ? .6 : .3)))) : Math.min(16, Math.max(9, Math.round(owned.length * .25))),Math.max(1, owned.length - (attacking ? Math.max(2, Math.floor(owned.length * .14)) : 1))), true, game);
  if (!group.length) return;
  // pacing (2026-12-22, pacing.js CRUSH): a Final Assault with overwhelming odds marches in longer bounds and musters briefly
  p.crush = p.state === 'Final Assault' && odds(target) >= CRUSH.odds;
  if (attacking) {
    // AI_OPERATIONS.md: task forces on separate corridors, mustered and launched together; the ruin left by a
    // destroyed headquarters is then taken and held (secureSite)
    // ffapace (lateFronts SECOND_FRONT): crushing odds open a second front on another rival's base; its troops leave the
    // main operation
    if (p.state === 'Final Assault') openFront(game, civ, p, owned, target, enemyBases, (s, share) => (strikeForce * share + (allyTargets.get(s.id) || 0) * .85) / Math.max(1, defenceAt(s) * 1.2), left, ENDGAME.duel && decided(game, p, target, enemyBases));
    const front = p.front ? new Set(frontIds(p)) : null;
    const done = decided(game, p, target, enemyBases);
    p.finish = ENDGAME.march && done;
    if (group.length >= 3 || p.op) runOperation(game, civ, p, front ? owned.filter((u) => !front.has(u.id)) : owned, enemy, done ? stagingHome(home, bases, target) : home, target);
  } else {
    // Expanding: hold the zone until it flips (R7: progress decays as soon as nobody stands in it). Vehicles cut off by
    // an unbridged river stay behind (infantry wade and take it); the engineers are ordered to bridge it meanwhile.
    const cutUnits = cutOff(game, group, target);
    if (cutUnits.length) bridgeToward(game, civ, p, home, target, 'site:' + target.id, cutUnits);   // fb/infra: the bridge type they need
    const result = secureSite(game, civ, p, marchTogether(game, civ, p, group, target, bases), target, enemy);   // AI follow-up: batches march together
    if (result.holders && !result.contested && live(game, target)?.owner !== civ.id) p.progressAt = game.time;
    else if ((p.capture?.progressAt ?? 0) > p.progressAt) p.progressAt = p.capture.progressAt;
    p.failures = p.capture?.failures || 0;
  }
  scout(game, civ, owned, home, p, enemy);
}

// behaviour pass (2026-12-19): internals the regression tests call directly (test/ai-behaviour-2026-12-19.test.js)
export const _behaviour = { reservedIds, regroupStragglers, STRAGGLE, marchTogether, MARCH };
