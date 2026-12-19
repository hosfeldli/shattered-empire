// Infantry micro behaviour (combat agent, 2026-12-12). The server decides what a squad is doing tactically; the client
// plays the matching animation from the posture code (behaviour.js POSTURE, unit flags bits 17-19). docs/balance/DESIGN.md
// §Behaviour lists every state, its trigger and its effect.
//
// API (behaviour.js and actionCombat.js):
//   infantryThink(game, u, def)                      time-sliced decision (every behaviour.THINK_EVERY ticks)
//   postureDefence(game, u, indirect, blast, source) damage multiplier from the squad's posture
//   onBlastNear(game, u, aim, radius, source)        a blast landed in or near a squad that survived it: dive, scatter
//
// States: STAND (calm), COVER (kneeling in cover / overwatch), PRONE (pinned or hugging the ground under shellfire),
// RUSH (bounding forward), RETREAT (broken: falls back, does not fire, rallies when the fire stops), DIVE (hit the dirt).
// Movement effects go through u.paceMul (unitMotion multiplies the pace by it; undefined = 1).
// Cost: per squad every 0.5 s a few field reads; only halted squads in contact call coverAt() (tile lookups). Routing
// (fall back, scatter) is rare and goes through the per-tick routing budget (budgetRoute). No allocation except the goal
// object of a new manoeuvre.
import { ACTION_UNITS } from './actionDefinitions.js';
import { isWater } from './constants.js';
import { dxBetween, distance, tileAt, trenchPosition, wrapX } from './actionNavigation.js';
import { budgetRoute, DEFERRED } from './actionOrders.js';
import { menOf, suppress, suppressionOf } from './actionUpgrades.js';
import { POSTURE, setPosture, SUPP_LEVELS } from './behaviour.js';
import { coverAt } from './actionCombat.js';
import { seekShooter } from './vehicleBehaviour.js';

export const INFANTRY = {
  prone: { direct: .6, blast: .55 },     // lying flat: a smaller target, under the fragments (a direct hit still kills)
  dive: { direct: .6, blast: .55 },
  cover: { direct: .9, blast: 1 },       // kneeling behind cover (the cover itself is counted in actionCombat.cover)
  rush: { direct: .85, blast: 1.1 },     // sprinting men are hard to track, but caught upright by a blast
  retreat: { direct: 1.1, blast: 1.1 },  // backs turned, bunched
  // 2026-12-13 (user: prone men "sliding around at full speed"): crawl .35 -> .25; `rise` is the pace while a prone squad
  // given somewhere to go gets up (one think, 0.5 s: the client's from_prone), then it rushes. unitMotion also caps the
  // pace of any prone squad at `crawl` (a diving one at `dive`) every tick, so posture and speed always agree.
  pace: { crawl: .25, dive: .1, rise: .2, suppressed: .7, rush: 1.25, overwatch: .15, retreat: 1.15 },
  bound: 3,              // seconds per bound: half of an advancing group rushes while the other half covers, then swap
  contact: 4,            // seconds since the last shot fired or taken that still count as "in contact"
  break: { menShare: .35, suddenShare: .4, suddenMin: 3, window: 2.5, rally: 7, maxBroken: 14, fallBack: 2.2 },
  scatter: { blasts: 3, window: 8, distance: 1.1, cooldown: 10 },
  diveHold: 1.2, proneAfterDive: 2.5,
  diveReach: [.45, .12],   // a squad dives when its centre is within radius x .45 + .12 of a blast (2026-12-13; was radius + .57)
  shelledProne: 2,         // blasts within the scatter window before a halted, unsuppressed squad goes prone under shellfire
};
const P = INFANTRY;

/**
 * R51 (2026-12-19, user: "have troops passively dig-in by building smaller fox-holes and trenches and by laying down and
 * sitting towards the game's expected level of engagement"). Every infantry squad that holds still on open ground digs
 * in by itself: foxholes after `first` seconds (dug 1), then a shallow scrape line joining them after `second` (dug 2).
 * Each level is cover (actionCombat.cover: `cover[dug]`, never added to other cover, the best one counts), lost the
 * moment the squad moves. Not in towns, on roads, in rivers or water, in ruins (the rubble is cover already) or in a
 * trench. The Entrenching Tools line (R49, u.mods.dig) digs faster: its delay replaces `first` (and scales `second`),
 * and its own damage and suppression cuts (actionUnitUpgrades.dug) stack on top. Under heavy fire (suppressed) the men
 * keep their heads down and dig no further. The level goes to the client in unit flags bits 22-23 (behaviour.js).
 *
 * Expected engagement (`alert`): a halted squad out of contact reads the threat around it every `alertEvery` thinks
 * and takes the posture for it: prone when it was shelled lately or enemy guns or armour are in sight within `near`,
 * kneeling in its holes when enemy troops are in sight within `near`, standing at ease otherwise.
 */
export const DIG = { first: 20, second: 50, cover: [0, .15, .25], near: 6, shelled: 40, alertEvery: 4 };
const NEAR = [];

function digIn(game, u, time, supp) {
  const moving = !!(u.goal || u.vx || u.vz);
  if (moving || u.inside || u.tile < 0) { u.haltAt = time; if (u.dug) u.dug = 0; return; }
  u.haltAt ??= time;
  const w = game.world, t = u.tile;
  if (game.urban?.[t] || w.road[t] || w.river[t] || w.lake?.[t] || isWater(w.terr[t]) || game.ruins?.has(t) || trenchPosition(game, u, u.owner, .13)) {
    if (u.dug) u.dug = 0;
    return;
  }
  if (supp >= SUPP_LEVELS[1]) { u.haltAt = Math.min(time, u.haltAt + .5); return; }   // heads down: the digging waits
  const tools = u.mods?.dig, first = tools?.delay ? Math.min(DIG.first, tools.delay) : DIG.first;
  const held = time - u.haltAt;
  const level = held >= first * DIG.second / DIG.first ? 2 : held >= first ? 1 : 0;
  if (level > (u.dug | 0)) u.dug = level;
}

/** The posture a halted squad out of contact takes for the fight it expects (DIG above); null: leave it be. */
function expected(game, u, time) {
  if (u.shelledAt != null && time - u.shelledAt < DIG.shelled) return POSTURE.PRONE;
  const civ = game.civs[u.owner];
  let near = false;
  for (const v of game.movers.query(u.x, u.z, DIG.near, NEAR)) {
    if (v.hp <= 0 || !v.isUnit || !game.hostile(u.owner, v.owner) || civ && v.tile >= 0 && !civ.visible[v.tile]) continue;
    const d = ACTION_UNITS[v.type];
    if (!d || d.air) continue;
    if (d.cat === 'artillery' || d.move !== 'infantry') return POSTURE.PRONE;
    near = true;
  }
  return near ? POSTURE.COVER : POSTURE.STAND;
}

/** Damage multiplier for a squad by posture (applied after cover). Also notes where direct fire came from. */
export function postureDefence(game, u, indirect, blast, source) {
  if (!indirect && source) { u.hitFromX = source.x; u.hitFromZ = source.z; u.hitFromAt = game.time; u.hitFromId = source.id || 0; }
  const s = u.posture === POSTURE.PRONE ? P.prone : u.posture === POSTURE.DIVE ? P.dive : u.posture === POSTURE.COVER ? P.cover
    : u.posture === POSTURE.RUSH ? P.rush : u.posture === POSTURE.RETREAT ? P.retreat : null;
  if (!s) return 1;
  return blast > 0 ? s.blast : s.direct;
}

const THREAT = { x: 0, z: 0 };
function threatPoint(game, u) {
  const t = u.target ? game.units.get(u.target) || game.buildings.get(u.target) : null;
  if (t && t.hp > 0) { THREAT.x = t.x; THREAT.z = t.z; return THREAT; }
  if (u.hitFromAt != null && game.time - u.hitFromAt < 6) { THREAT.x = u.hitFromX; THREAT.z = u.hitFromZ; return THREAT; }
  if (u.shelledAt != null && game.time - u.shelledAt < 6) { THREAT.x = u.shellX; THREAT.z = u.shellZ; return THREAT; }
  return null;
}

/** A prone or diving squad that has somewhere to go and is not pinned gets up and rushes. The lying posture's hold does
 *  not apply (lying flat at a run is what read as "sliding"); for one think it is getting up, at the rise pace. */
function rise(game, u) {
  u.posture = POSTURE.RUSH; u.postureUntil = game.time + 1.2;
  u.paceMul = P.pace.rise;
}
const lying = (u) => u.posture === POSTURE.PRONE || u.posture === POSTURE.DIVE;

const STEPS = [1, .6];
/** Move a squad `dist` away from point `p` (sideways: at 60° off), as a short manoeuvre that resumes the player's order. */
function fallBack(game, u, def, p, dist, sideways, until) {
  let dx = dxBetween(p.x, u.x), dz = u.z - p.z;
  const l = Math.hypot(dx, dz) || 1; dx /= l; dz /= l;
  if (sideways) { const s = u.id % 2 ? 1 : -1, nx = dx * .5 - dz * s * .87, nz = dz * .5 + dx * s * .87; dx = nx; dz = nz; }
  for (const k of STEPS) {
    const x = wrapX(u.x + dx * dist * k), z = u.z + dz * dist * k;
    if (tileAt(x, z) < 0 || !game.nav.canStand(x, z, def)) continue;
    const goal = { x, z };
    const path = budgetRoute(game, u, u, goal, def);
    if (path === DEFERRED || !path) return null;
    if (!u.tacticalResume) u.tacticalResume = { goal: u.goal };
    u.tacticalUntil = game.time + until;
    u.goal = goal; u.path = path; u.blocked = 0; u.coverReady = game.time + until;
    return goal;
  }
  return null;
}

export function infantryThink(game, u, def) {
  if (!(def.men > 1) || def.defensiveOnly || def.cat === 'artillery' && u.deployed) {
    if (u.dug) u.dug = 0;
    if (u.posture) setPosture(game, u, POSTURE.STAND, 0);
    u.paceMul = undefined;
    return;
  }
  const time = game.time;
  const supp = u.supp ? suppressionOf(u, time) : 0;
  digIn(game, u, time, supp);   // R51
  const contact = time - (u.lastCombat ?? -99) < P.contact || supp > 0;
  if (!contact && !u.brokenUntil) {
    if (u.goal && lying(u) && (u.posture !== POSTURE.DIVE || u.postureUntil <= time)) { rise(game, u); u.lossAt = null; return; }
    // R51: halted out of contact, it takes the posture of the fight it expects (re-read every DIG.alertEvery thinks)
    if (!u.goal && !u.vx && !u.vz && (Math.floor(game.tickN / 5) + u.id) % DIG.alertEvery === 0) {
      const want = expected(game, u, time);
      if (want !== POSTURE.STAND) { if (u.posture !== want) u.postureUntil = 0; setPosture(game, u, want, 2.5); }
    }
    if (u.posture && u.postureUntil <= time) setPosture(game, u, POSTURE.STAND, 0);
    u.paceMul = undefined; u.lossAt = null;
    return;
  }
  const men = menOf(u), max = def.men;
  // casualties in a short window (a sudden heavy loss can break a squad that is still fairly whole)
  if (u.lossAt == null || time - u.lossAt > P.break.window) { u.lossMen = men; u.lossAt = time; }
  // 2026-12-12 (counter web): at least P.break.suddenMin men: a 5-man AT team broke from every HE round (2 men) it took,
  // so it spent the fight running instead of firing at the tank it is there to kill
  const sudden = (u.lossMen || men) - men >= Math.max(P.break.suddenMin, Math.ceil(max * P.break.suddenShare));

  // ---- broken: falling back, not firing, until the fire stops ----
  if (u.brokenUntil) {
    // a new order from the player (the goal is no longer our fall-back point) ends it at once: never trap the player
    if (u.goal && u.goal !== u.retreatGoal) { u.brokenUntil = time; u.brokenResume = null; }
    const underFire = time - (u.hitFromAt ?? -99) < 2 || supp >= SUPP_LEVELS[1];
    if (underFire && time - u.brokeAt < P.break.maxBroken) u.brokenUntil = Math.max(u.brokenUntil, time + 3);
    if (time < u.brokenUntil) {
      setPosture(game, u, POSTURE.RETREAT, .5);
      u.paceMul = u.goal ? P.pace.retreat : undefined;
      u.readyAt = Math.max(u.readyAt || 0, time + .6);
      return;
    }
    u.brokenUntil = 0; u.retreatGoal = null;
    u.supp = Math.min(supp, SUPP_LEVELS[0]); u.suppAt = time;   // rallied
    const back = u.brokenResume; u.brokenResume = null;
    if (back && !u.goal) { const path = budgetRoute(game, u, u, back, def); if (path) { u.goal = back; u.path = path; u.blocked = 0; } }
    setPosture(game, u, POSTURE.COVER, 1.5);
    u.paceMul = undefined;
    return;
  }
  const pinned = supp >= SUPP_LEVELS[2], suppressed = supp >= SUPP_LEVELS[1];
  if (!u.braced && u.mode !== 'move' && (pinned && men <= Math.max(1, Math.floor(max * P.break.menShare)) || sudden && suppressed)) {
    const th = threatPoint(game, u);
    const resume = u.tacticalResume ? u.tacticalResume.goal : u.goal;
    const goal = th && fallBack(game, u, def, th, P.break.fallBack, false, P.break.maxBroken);
    if (goal) {
      // the player's order waits until the squad rallies (arriving at the fall-back point must not march it straight back)
      u.tacticalResume = null; u.tacticalUntil = 0; u.brokenResume = resume || null;
      u.brokenUntil = time + P.break.rally; u.brokeAt = time; u.retreatGoal = goal;
      setPosture(game, u, POSTURE.RETREAT, .5);
      u.paceMul = P.pace.retreat;
      return;
    }
  }

  // ---- dive, then prone ----
  if (u.posture === POSTURE.DIVE) {
    if (u.postureUntil > time) { u.paceMul = P.pace.dive; return; }
    u.postureUntil = 0;
    // halted: it stays down only when suppressed; otherwise it comes up to a knee (a squad on the move gets up, below)
    if (!u.goal) setPosture(game, u, supp >= SUPP_LEVELS[1] ? POSTURE.PRONE : POSTURE.COVER, P.proneAfterDive);
  }

  // ---- moving ----
  if (u.goal) {
    // pinned: down and crawling, whatever it was doing (never upright at a crawl's pace, never lying at a run)
    if (pinned) { if (u.posture !== POSTURE.PRONE) u.postureUntil = 0; setPosture(game, u, POSTURE.PRONE, .8); u.paceMul = P.pace.crawl; return; }
    if (lying(u)) { rise(game, u); return; }
    if (u.mode === 'assault' && !u.tacticalResume && time - (u.lastCombat ?? -99) < P.contact) {
      // bounding overwatch: half the squads (by id) rush while the other half kneel and cover them, then they swap
      if ((Math.floor(time / P.bound) + u.id) % 2 === 0) { setPosture(game, u, POSTURE.RUSH, .5); u.paceMul = suppressed ? P.pace.suppressed : P.pace.rush; }
      else { setPosture(game, u, POSTURE.COVER, .5); u.paceMul = P.pace.overwatch; }
      return;
    }
    setPosture(game, u, suppressed ? POSTURE.RUSH : POSTURE.STAND, .5);
    u.paceMul = suppressed ? P.pace.suppressed : undefined;
    return;
  }

  // ---- halted in contact ----
  u.paceMul = undefined;
  if (!suppressed && seekShooter(game, u, def)) { setPosture(game, u, POSTURE.RUSH, .5); return; }
  const th = threatPoint(game, u);
  const c = th ? coverAt(game, u, th, false) : 0;
  const shelled = u.shelledAt != null && time - u.shelledAt < 6;
  // shelled: only a sustained barrage (P.shelledProne blasts in the window) puts an unsuppressed squad down; one stray
  // round no longer lays the whole battlefield flat
  if (suppressed || shelled && c < .2 && u.shellCount >= P.shelledProne) setPosture(game, u, POSTURE.PRONE, 1.5);
  else if (c >= .15 || time - (u.lastCombat ?? -99) < 2) setPosture(game, u, POSTURE.COVER, 1);
  else setPosture(game, u, POSTURE.STAND, .5);
}

/** A blast landed in or within ~.6 of the squad (and it survived): hit the dirt; under a barrage, scatter out of it. */
export function onBlastNear(game, u, aim, radius, source) {
  if (u.inside || u.hp <= 0) return;
  const time = game.time;
  if (Math.max(0, distance(aim, u) - radius) > 0) suppress(u, time, 10);   // the near miss (a hit is suppressed already)
  if (u.shelledAt == null || time - u.shelledAt > P.scatter.window) u.shellCount = 0;
  u.shellCount = (u.shellCount || 0) + 1; u.shelledAt = time; u.shellX = aim.x; u.shellZ = aim.z;
  if (u.brokenUntil > time) return;
  // 2026-12-13 (user: "whenever an explosion goes off everyone just lays down"): only a squad the blast lands among dives
  // (its centre within P.diveReach of the blast's radius, about half the radius plus a man's reach); one further off is
  // suppressed and shaken but stays on its feet (the client shows heads down and flinches). A prone squad stays down.
  if (distance(aim, u) <= radius * P.diveReach[0] + P.diveReach[1] && u.posture !== POSTURE.PRONE) setPosture(game, u, POSTURE.DIVE, P.diveHold);
  const def = ACTION_UNITS[u.type];
  // 2026-12-14 (fieldcraft): a squad holding a trench hugs its bottom under shellfire instead of scattering out of it
  if (u.shellCount >= P.scatter.blasts && !u.braced && u.mode !== 'move' && (u.scatterReady || 0) <= time && def?.men > 1 && !trenchPosition(game, u, u.owner, .13)) {
    u.scatterReady = time + P.scatter.cooldown;
    if (fallBack(game, u, def, aim, P.scatter.distance, true, 6)) { u.shellCount = 0; u.postureUntil = 0; setPosture(game, u, POSTURE.RUSH, 1); }
  }
}
