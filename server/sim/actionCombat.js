import { N, T, aiTier } from './constants.js';
import { REPAIR_DRONE } from './repairDrones.js';
import { AA_DAMAGE, AA_WEAPONS, WEAPON_KEYS, WEAPONS, weaponVs as baseVs } from './weapons.js';
import { ACTION_BUILDINGS, ACTION_UNITS, MISSILE_PROJECT, nukeFalloff, nukeFlight, OUTPOST_TYPES } from './actionDefinitions.js';
import { disk } from './hex.js';
import { addCrater, addIntensity, addSmoke, addWreck, rubbleCover, scarCover, smokeAt } from './battlefield.js';
import { blastForest, blastTrees } from './shockwave.js';
import { emit } from './combat.js';
import { centerOf, distance, dxBetween, tileAt, touchesWreck, trenchPosition, wrapX, wreckHull } from './actionNavigation.js';
import { attackLost, budgetRoute, chase, DEFERRED, moveGroup, stanceOf, stopUnit } from './actionOrders.js';
import { airStep, CITY_AA, cityHasAA, flakBurst, lineUpFire, linesUp, noseOn } from './actionAir.js';
import { attackRuns } from './actionFlight.js';
import { SMALL_ARMS, squadFirepower, squadHit, structureDamage, structureRange, suppress } from './actionUpgrades.js';
import { firingSlot, garrisonRange, shelterBlast, sightFrom } from './actionGarrison.js';
import { GARRISON } from './actionDefinitions.js';
// 2026-11-20 per-building upgrades (BASE_MENU_REWORK.md): the mechanics' combat hooks
import { afterFire, afterHit, blastRadius, bombAfter, fireMul, shellBurst, incoming, launchDecoy, minRangeMul, rangeBonus, rofMul, salvoExtra, setupMul, structureDef, suppressMul } from './actionUnitUpgrades.js';
// 2026-12-12 troop micro behaviour (combat agent): postures, armour facing, blast reactions (behaviour.js)
import { behaviourStep } from './behaviour.js';
import { DIG, onBlastNear, postureDefence } from './infantryBehaviour.js';
import { armourFacing, armourResult, faceTarget } from './vehicleBehaviour.js';
import { hordeHit, hordeWard, packHit } from './hordePacks.js';   // Blight packs (2026-12-14, docs/blight/HORDE_PACKS.md)
import { MIRE_TYPE, mireBlast } from './mire.js';   // the Mire (R7): blasts act on the horde's density field
import { wormBlast } from './mireWorm.js';   // the Worm: a blast on its mound reaches it under the ground
import { flameCone } from './flames.js';
import { wallOpen } from './cityWalls.js';   // combined-check2: a breached wall is no target of opportunity

const VID = Object.fromEntries(WEAPON_KEYS.map((key, index) => [key, index]));
const unitOf = (obj) => obj?.isUnit ? ACTION_UNITS[obj.type] : null;
const alive = (obj) => obj && obj.hp > 0;
const NOT_AIR = Object.freeze({ air: false });   // Scale Phase 2 (perf, exact): the `{ air: false }` weaponVs reads, made once
// W2 (2026-11-16): in the action ruleset small arms and machine guns also engage low-flying aircraft (helicopters,
// drones) at a heavy penalty, so helicopters are no longer immune to everything but dedicated AA. The shared
// WEAPONS table (legacy ruleset) is unchanged.
// Counters pass (2026-12-20): rifles .12 -> .05, carbines .1 -> .04, assault rifles .15 -> .06, LMG .2 -> .15: massed rifle squads
// beat helicopters 12/12 at equal cost; small arms now only harass them. Machine guns keep .3 (vehicle MGs still bite).
export const SMALL_ARMS_VS_LOWAIR = { carbine: .04, rifle: .05, smg_team: .06, mg: .3, mg_light: .15, pistol: 0 };
// 2026-12-23: a repair drone (def.drone) is slow, low and unarmoured: small arms hit it at REPAIR_DRONE.smallArms
const weaponVs = (wk, d) => baseVs(wk, d) || ((d?.air || d?.lowair) && d.alt !== 'high' ? (d.drone && wk in SMALL_ARMS_VS_LOWAIR ? REPAIR_DRONE.smallArms : SMALL_ARMS_VS_LOWAIR[wk] || 0) : 0);

function attackRange(game, actor, def, target) {
  const enemy = unitOf(target);
  const elevated = !enemy?.air && game.world.elev[actor.tile] - game.world.elev[target.tile] > .09;
  // era-upgraded defenses reach further (B: building levels); marksmen fire their own shots (actionUpgrades)
  // counters pass round 2 (2026-12-21): def.armourReach, extra reach against ground vehicles only (the AT squad's launchers
  // outrange a tank's gun, while its reach against infantry and structures stays below the perimeter turret's)
  const vsVehicle = def.armourReach && (enemy?.move === 'tracked' || enemy?.move === 'wheeled') ? def.armourReach : 0;
  return def.range + vsVehicle + rangeBonus(actor) + structureRange(actor) + garrisonRange(actor) + (actor.abilityUntil > game.time && def.ability === 'intercept' && enemy?.air ? 1.6 : 0) + (elevated ? .35 : 0) +
    (target.type === 'bomber' && target.isUnit ? WEAPONS[def.weapon]?.bomberReach || 0 : 0);   // aabal: AA reaches further against bombers
}

function hitChance(game, shooter, profile, target, range) {
  const d = unitOf(target);
  if (!weaponVs(profile, d || NOT_AIR)) return false;
  const len = distance(shooter, target);
  if (len > range) return false;
  // 2026-11-19 minimum range (def.minRange, the missile battery): nothing inside the dead zone is engaged
  if (len < (unitOf(shooter)?.minRange || 0) * minRangeMul(shooter)) return false;   // R49: precision guidance shrinks it
  // smoke blinds both ways (round 2): sees() hides a unit in thick smoke from its rivals, and a direct-fire shooter in
  // thick smoke cannot pick out a target beyond its own hex either (it used to fire out of the screen unseen)
  if (!WEAPONS[profile].arc && shooter.tile !== target.tile && game.smoke?.size && smokeAt(game, shooter.tile) >= .55 && !unitOf(shooter)?.air && !d?.air) return false;   // (aircraft stand clear above it)
  return WEAPONS[profile].arc || unitOf(shooter)?.air || d?.air || game.nav.clearShot(sightFrom(game, shooter), target, towerOf(shooter));
}
// 2026-11-20: a raised gun tower (def.tower: its eye height) sees over low rises and over its own side's structures
const towerOf = (s) => { const rise = !s.isUnit && ACTION_BUILDINGS[s.type]?.tower; return rise ? { rise, owner: s.owner } : null; };

// Trench protection (fieldcraft, 2026-12-14; user: "trench cover is weak, especially against artillery"; was .43 from the
// front, .27 from behind and .21 against any arcing blast). Infantry holding a finished trench (trenchPosition within .13)
// are covered by what hits them ([front, behind] for direct fire):
//   small arms and machine guns .66 / .32; heavy direct fire (tank HE, field guns, autocannon, rockets, gun runs) .48 / .26;
//   an arcing blast (mortar, howitzer, bombs) .68, unless the shell drops straight into the bay: a direct hit, decided per
//   shell and squad (TRENCH.directHit chance, deterministic), then .10. Grenades .12 and flame .04 stay the counters; a
//   strategic warhead .21 (as before). A squad in a trench also takes TRENCH.suppress less suppression and is never
//   shelled out of it (infantryBehaviour.onBlastNear). R17 (2026-12-18): sections no longer wear (trenches cannot be
//   destroyed; TRENCH.wear is gone). Measured with tools/trench-sim.mjs (docs/balance/LOG.md).
export const TRENCH = {
  small: [.66, .32], heavy: [.48, .26], blast: .68, hit: .10, grenade: .12, flame: .04, strategic: .21,
  directHit: { mortar: .15, howitzer: .15, bombs: .22 }, suppress: .5,
};
const STRATEGIC_WEAPONS = new Set(['warhead', 'fallout']);
let BLAST_DIRECT = false;   // the blast being resolved dropped straight into the squad's trench bay (resolveProjectiles)
let TRENCH_HELD = false;    // set by cover(): the unit it was asked about holds a trench position
const isFlame = (weapon) => !!weapon && (WEAPONS[weapon]?.flame || weapon.startsWith('flame'));
function trenchCover(trench, target, source, indirect, weapon) {
  if (isFlame(weapon)) return TRENCH.flame;
  if (source?.kit === 'grenade') return TRENCH.grenade;
  if (STRATEGIC_WEAPONS.has(weapon)) return TRENCH.strategic;
  if (indirect) return BLAST_DIRECT ? TRENCH.hit : TRENCH.blast;
  const src = Math.atan2(dxBetween(target.x, source.x), source.z - target.z);
  const band = !weapon || SMALL_ARMS.has(weapon) ? TRENCH.small : TRENCH.heavy;
  return band[Math.cos(src - trench.facing) > 0 ? 0 : 1];
}
/** Deterministic per-shell, per-squad roll in [0, 1) (no game.rng draw: the stream other systems read is unchanged). */
const shellRoll = (pid, vid) => (Math.imul((pid | 0) ^ Math.imul(vid | 0, 0x9e3779b1), 0x85ebca6b) >>> 0) / 4294967296;

function cover(game, target, source, indirect, weapon = null) {
  TRENCH_HELD = false;
  const d = unitOf(target);
  if (!d || d.air) return 0;
  const tile = target.tile, w = game.world;
  let c = w.terr[tile] === T.FOREST ? (d.move === 'infantry' ? .22 : .09) : w.terr[tile] === T.HILLS ? .13 : 0;
  if (game.urban[tile] && d.move === 'infantry') c = Math.max(c, .18);
  // rubble of a destroyed structure (game.ruins): broken walls and debris to fight from (2026-12-12)
  if (d.move === 'infantry' && game.ruins?.has(tile)) c = Math.max(c, .3);
  if (d.move === 'infantry') {
    c = Math.max(c, scarCover(game, tile));
    // fb/rubble: a rubble heap to fight from, and a wreck's hull between the squad and a direct-fire shooter
    if (game.rubbleCells?.[tile]) c = Math.max(c, rubbleCover(game, tile, target.x, target.z));
    if (!indirect && source && game.wrecks?.size) c = Math.max(c, wreckShield(game, target, source));
    if (target.dug && !target.goal) c = Math.max(c, DIG.cover[target.dug]);   // R51: foxholes / a scrape line it dug itself
    const trench = trenchPosition(game, target, target.owner, .13);
    if (trench) { TRENCH_HELD = true; c = Math.max(c, trenchCover(trench, target, source, indirect, weapon)); }
    if (d.ability === 'cover' && target.abilityUntil > game.time && !target.goal) c = Math.max(c, .40);
    // Friendly armor between the squad and the shooter is a moving wall: infantry tucked in behind a
    // tank or carrier (within half a hex, on the side away from the fire) take reduced fire.
    const armor = armorShield(game, target, source);
    if (armor) c = Math.max(c, indirect ? .12 : .34);
    for (const b of game.obstaclesAtTile(tile)) {
      if (!b.done) continue;
      const bd = ACTION_BUILDINGS[b.type], gap = distance(b, target);
      if (bd.cover && game.allied(target.owner, b.owner) && gap <= b.radius + .45) c = Math.max(c, bd.cover);
      // 2026-12-12: any structure (anyone's) between the squad and a direct-fire shooter is a wall to crouch behind
      else if (!indirect && gap <= b.radius + .3) {
        const bx = dxBetween(target.x, b.x), bz = b.z - target.z, sx = dxBetween(target.x, source.x), sz = source.z - target.z;
        if ((bx * sx + bz * sz) / ((Math.hypot(bx, bz) * Math.hypot(sx, sz)) || 1) > .45) c = Math.max(c, .3);
      }
    }
  }
  for (const s of game.sites) if (!s.slots && s.owner === target.owner && OUTPOST_TYPES[s.kind].cover && distance(s, target) <= s.radius + .45)
    c = Math.max(c, OUTPOST_TYPES[s.kind].cover);
  return c;
}

/**
 * fb/rubble: infantry tucked in behind a wreck (within WRECK_SHIELD.reach of its hull, the hull toward the shooter) take
 * WRECK_SHIELD.cover from direct fire. Reads the navigation's per-hex wreck lists (nothing per tick).
 */
export const WRECK_SHIELD = Object.freeze({ reach: .2, cover: .26, cos: .45 });
function wreckShield(game, target, source) {
  const near = game.nav.wrecksNear?.(target.tile);
  if (!near) return 0;
  const sx = dxBetween(target.x, source.x), sz = source.z - target.z, sl = Math.hypot(sx, sz) || 1;
  for (let i = 0; i < near.length; i++) {
    const w = near[i];
    if (!touchesWreck(w, target.x, target.z, WRECK_SHIELD.reach)) continue;
    const wx = dxBetween(target.x, w.x), wz = w.z - target.z, wl = Math.hypot(wx, wz) || 1;
    if ((wx * sx + wz * sz) / (wl * sl) > WRECK_SHIELD.cos) return WRECK_SHIELD.cover;
  }
  return 0;
}

const SHIELD_NEAR = [];
/** Cover a unit would have against fire from `source` (behaviour: infantry pick their posture from it). */
export const coverAt = (game, u, source, indirect, weapon = null) => cover(game, u, source, indirect, weapon);
const DENSITY_NEAR = [];
const ARMOR = (d) => d && !d.air && (d.move === 'tracked' || d.move === 'wheeled') && d.cat !== 'artillery' && d.hp >= 150;
function armorShield(game, unit, source) {
  const sx = dxBetween(unit.x, source.x), sz = source.z - unit.z, sl = Math.hypot(sx, sz) || 1;
  // Scale Phase 2 (perf, exact): a reused result array (the loop runs no other movers query) instead of one per hit
  for (const v of game.movers.query(unit.x, unit.z, .55, SHIELD_NEAR)) {
    if (v === unit || v.hp <= 0 || v.owner !== unit.owner || !ARMOR(ACTION_UNITS[v.type])) continue;
    const vx = dxBetween(unit.x, v.x), vz = v.z - unit.z, vl = Math.hypot(vx, vz);
    if (vl < .5 && (vx * sx + vz * sz) / (vl * sl || 1) > .55) return v;
  }
  return null;
}

// Structure armour (2026-11-17). Fortified defenses (`def.armor === 'fortified'`: bunkers, outposts, gun and AA
// emplacements, towers, headquarters) shrug off most small-arms fire and light explosives; demolition
// is the job of tanks, field guns, artillery, missiles and aircraft. `kit` is the barracks kit (grenade, rocket).
// Other structures (ring facilities, support posts) take full damage. Applied after the shooter's antiBuilding.
export const FORTIFIED_VS = { smallArms: .35, autocannon: .6, flak: .5, mortar: .65, grenade: .4, rocket: .55 };
export function structureArmour(target, weapon, kit) {
  if (ACTION_BUILDINGS[target.type]?.armor !== 'fortified') return 1;
  if (kit) return FORTIFIED_VS[kit] ?? 1;
  if (SMALL_ARMS.has(weapon)) return FORTIFIED_VS.smallArms;
  return FORTIFIED_VS[weapon] ?? 1;
}

let BLAST_AIM = 0;   // the unit a resolving blast was aimed at (resolveProjectiles)
// R45 (feedback 2026-12-18, user: "in everything but the blight game-mode have nuclear missiles do friendly damage as
// well"): while a strategic blast or its fallout resolves outside a Blight match, own and allied forces are hit too
let FRIENDLY_FIRE = false;
/** R45: strategic warheads (and their fallout) hurt everyone, the launcher and its allies included, except in Blight. */
export const strategicFriendlyFire = (game) => game.scenario !== 'horde';
export function damageActionTarget(game, target, source, amount, weapon, indirect = false, blast = 0) {
  if (!alive(target) || !(FRIENDLY_FIRE || game.hostile(source.owner, target.owner))) return;
  const d = unitOf(target), profile = WEAPONS[weapon];
  // W4: a blast on a garrisoned structure reaches its occupants, reduced by GARRISON.protection (actionGarrison.js)
  if (!d && blast > 0 && target.garrison?.length) shelterBlast(game, target, source, amount, weapon, blast, damageActionTarget);
  // suppression (W3): every round that reaches a squad pins it a little, whether or not it hurts
  // cover is read once, before suppression: a squad holding a trench is pinned less (TRENCH.suppress), except by its counters
  const cv = d ? cover(game, target, source, indirect, weapon) : 0;
  const dug = TRENCH_HELD && !isFlame(weapon) && source.kit !== 'grenade' ? 1 - TRENCH.suppress : 1;
  if (d?.move === 'infantry' && d.men > 1 && profile?.supp && source.kit !== 'burn') suppress(target, game.time, profile.supp * (blast > 0 ? 1.5 : 1) * suppressMul(game, target, source) * dug);
  let mult = profile ? weaponVs(weapon, d || NOT_AIR) : 1;
  if (mult && target.mods) mult *= incoming(game, target, source, weapon, blast);   // armour by weapon class, foxholes, reactive armour, flares (R49)
  if (!mult) return;
  // the low, slow Warthog (def.aaVulnerable) takes extra damage from anti-aircraft weapons
  // (one-way drones are exempt: a single anti-aircraft hit still downs one, 2026-12-19 airwing)
  if (d?.air && !d.kamikaze && AA_WEAPONS.has(weapon)) mult *= AA_DAMAGE;   // 2026-12-19: anti-aircraft fire at a third (weapons.js)
  if (d?.aaVulnerable && profile && (profile.targets.includes('air') || profile.targets.includes('lowair'))) mult *= d.aaVulnerable;
  // counters pass (2026-12-20): a helicopter (def.groundFireVulnerable) takes extra from flak, AA guns and autocannons, the
  // ground-based fire that is meant to bring it down; a fighter jet's missiles are unchanged
  if (d?.groundFireVulnerable && (AA_WEAPONS.has(weapon) || weapon === 'autocannon')) mult *= d.groundFireVulnerable;
  // counters pass (2026-12-20): a weapon may hit light wheeled hulls at its own rate (weapons.js vsLight), else at vsArmor
  if (d?.move === 'tracked') mult *= profile?.vsArmor ?? 1;
  else if (d?.move === 'wheeled') mult *= profile?.vsLight ?? profile?.vsArmor ?? 1;
  // 2026-11-17: tracked armour shrugs off small arms (rifles, carbines, machine guns) at half their vehicle rate
  if (d?.move === 'tracked' && SMALL_ARMS.has(weapon)) mult *= .5;
  // counters pass (2026-12-20): a weapon's effectiveness against infantry (weapons.js vsInf; the AT gun's .58 became vsInf .3).
  // The Blight's creatures (cat 'horde', move 'infantry') keep the old rule, so the Blight balance is untouched by the pass.
  // fb/mire (2026-12-28): a Mire Brute's hide (def.hide) takes small arms at that share and anti-tank fire in full
  else if (d?.move === 'infantry') mult *= d.cat === 'horde' ? d.hide ? SMALL_ARMS.has(weapon) ? d.hide : 1 : weapon === 'atgun' ? .58 : 1 : profile?.vsInf ?? 1;
  if (!d) mult *= structureArmour(target, weapon, source.kit);
  // R10 (2026-12-18): the defender's advantage grows with the attacking side's lead (actionAIAdaptive.updateStanding)
  if (!d && game.civs[target.owner]?.siegeShield > 0 && game.civs[target.owner].siegeShield !== 1) mult *= game.civs[target.owner].siegeShield;   // 2026-12-19: > 1 late (SHIELD.late)
  if (d) mult *= 1 - cv;
  // behaviour (2026-12-12): a squad's posture (prone, rushing) and where a round strikes a hull (front / side / rear)
  if (d?.move === 'infantry') mult *= postureDefence(game, target, indirect, blast, source);
  else if (d && !d.air) mult *= armourFacing(game, target, d, source, weapon, indirect);
  const ar = d && !d.air && d.move !== 'infantry' ? armourResult() : 0;
  if (d?.lowProfile && target.deployed) mult *= d.lowProfile;   // a set-up field gun, low behind its shield (2026-12-12)   // 1 bounced, 2 frontal / 3 flank penetration
  // counters pass (2026-12-20): small arms against a tracked hull or an aircraft have no 1-damage floor: a bounced rifle round
  // does nothing, so a mass of cheap squads can no longer grind down an IFV, a tank or a helicopter by the floor alone
  // (militia beat IFVs 10/12 and rifles beat helicopters 12/12 at equal cost). Light wheeled hulls keep the floor.
  let damage = Math.max(d && (d.move === 'tracked' || d.air) && SMALL_ARMS.has(weapon) ? 0 : 1, Math.round(amount * mult - (d?.def || 0) * .20));
  // 2026-12-23: the 'Effective' / 'Resisted' hit markers were removed at the user's request (matchReport.counterMark is no longer called)
  // squads lose men one at a time, a hit killing at most its weapon's cap (actionUpgrades.squadHit, W3)
  if (d?.move === 'infantry' && d.men > 1 && damage > 0) {
    const shooter = game.units.get(source.id);
    damage = squadHit(game, target, d, weapon, damage, blast, !!(shooter && ACTION_UNITS[shooter.type]?.vsInfantry) && (!blast || target.id === BLAST_AIM));
  }
  // a Blight pack loses bodies one at a time, a hit killing at most its weapon's limit (hordePacks.packHit)
  if (d?.pack === true && damage > 0) damage = packHit(target, weapon, damage * hordeWard(game, target), blast);   // mire2: a Bulwark wards the mass
  if (damage <= 0) { target.lastCombat = game.time; return; }
  target.hp = Math.max(0, target.hp - damage);
  target.lastCombat = game.time;
  target.hitAt = game.time; // W2: structures too (repairs slow down under fire)
  if (target.mods) afterHit(game, target);   // smoke launchers
  const tile = target.tile;
  game.recordEngagement(source, target, weapon, damage);
  if (d?.cat === 'horde') hordeHit(game, target, source);   // bodies killed: score, kill bounty
  if (d) {
    if (target.hp <= 0) {
      game.units.delete(target.id);
      game.civs[target.owner].casualties++;
      if (game.civs[source.owner] && (!FRIENDLY_FIRE || game.hostile(source.owner, target.owner))) game.civs[source.owner].kills++;
      const unit = game.units.get(source.id);
      if (unit) unit.kills++;
      const dv = deathVariant(d, profile, weapon, blast, damage, target.maxHp, ar);
      if ((!d.air || target.z >= 0) && !d.drone) addWreck(game, tile, target.type, target.owner, { x: target.x, z: target.z, yaw: target.yaw, air: d.air, burn: WRECK_BURN[dv], cat: dv === DV.CATASTROPHIC ? 1 : 0 });
      emit(game, { k: 'kill', a: source.tile, b: tile, s: source.id, t: target.id, ow: target.owner, ty: target.type, bx: target.x, bz: target.z, dv });
    } else if ((damage >= 6 || ar === 1) && (game.tickN + target.id) % 3 === 0)
      emit(game, { k: 'hit', a: source.tile, b: tile, s: source.id, t: target.id, w: VID[weapon], d: damage, bx: target.x, bz: target.z, ar: ar || undefined });
  } else {
    if (target.hp < target.maxHp * .35) target.fire = Math.max(target.fire, 9);
    emit(game, { k: 'bhit', a: source.tile, b: tile, s: source.id, t: target.id, d: damage, bx: target.x, bz: target.z, o: target.hp <= 0 ? 'destroyed' : 'damaged' });
    if (target.hp <= 0) game.loseBuilding(target);
  }
  addIntensity(game, tile, Math.min(6, damage * .045));
}

// ---- Death variants (2026-12-12, combat: "varied deaths"). The kill event's `dv` picks the death the client plays:
// 0 shot down (small arms), 1 thrown by a blast, 2 burning (a penetrated vehicle brews up), 3 crushed (reserved: run over),
// 4 catastrophic (turret pop / ammo cook-off: a heavy overkill, a flank penetration by a heavy round, a bomb or missile).
// The wreck's burn time follows it (seconds of fire and smoke on the client).
export const DV = { SHOT: 0, BLAST: 1, BURN: 2, CRUSH: 3, CATASTROPHIC: 4 };
const WRECK_BURN = [30, 35, 60, 20, 90];
const HEAVY_KILL = new Set(['bombs', 'warhead', 'missile', 'drone_strike', 'himars']);
function deathVariant(d, profile, weapon, blast, damage, maxHp, ar) {
  // fb/firelook (2026-12-29): infantry killed by a flame weapon (the burst, its cone, or the burn it leaves: flames.js burnStep
  // hits as 'flamer') die burning (the client's burning death: UnitRenderer.BurnDeath.cs)
  if (d.move === 'infantry') return WEAPONS[weapon]?.flame ? DV.BURN : blast > 0 || (profile?.he || 0) >= 1 ? DV.BLAST : DV.SHOT;
  if (d.air) return DV.BLAST;
  if (HEAVY_KILL.has(weapon) || damage >= maxHp * .45 || ar === 3 && (profile?.pen || 0) >= 16) return DV.CATASTROPHIC;
  if (ar >= 2 || (profile?.pen || 0) >= 12) return DV.BURN;
  return blast > 0 ? DV.BLAST : DV.BURN;
}

// delay (airhimars): the round leaves the launcher that many seconds after this tick (a HIMARS ripple); the launch event
// carries it (dl) and the round lands as much later
/**
 * fb/cleanup (2026-12-22): a bomb's fall time from the bomber's altitude. Free fall goes as the square root of the height.
 * Bombs from the old run height (BOMB_REF_ALT) or lower keep the weapon's flight; from the doubled run height (6.6) they
 * fall about 1.4 times as long. The launch event's `f` carries it, so the client's bomb lands with the server's impact.
 */
const BOMB_REF_ALT = 3.3;
export const bombFall = (w, altitude) => (w?.flight || .7) * Math.sqrt(Math.max(BOMB_REF_ALT, altitude || 0) / BOMB_REF_ALT);

function projectile(game, shooter, target, weapon, damage, radius = null, delay = 0) {
  const w = WEAPONS[weapon], index = VID[weapon];
  const flight = (weapon === 'bombs' ? bombFall(w, shooter.altitude) : w?.flight || .7) + Math.min(.65, distance(shooter, target) * .04);
  const id = game.id_();
  const point = { x: target.x, z: target.z };
  // 2026-12-12 (counter web): direct-fire gunners lead a moving ground target (its velocity over the flight time); aimed at
  // where it stood, AT rounds flew behind tanks charging at them and most missed
  if (!w?.arc && !w?.guided && target.isUnit && (target.vx || target.vz) && !unitOf(target)?.air) { point.x = wrapX(point.x + target.vx * flight); point.z += target.vz * flight; }
  const t = tileAt(point.x, point.z);
  if (t < 0) return;
  // flares (fb/flares 2026-12-21): a guided missile launched at an aircraft whose flares are ready is decoyed now
  // (actionUnitUpgrades.launchDecoy): the flares fire and the missile flies onto them, behind the aircraft
  const decoy = w?.guided && unitOf(target)?.air ? launchDecoy(game, target, weapon, shooter) : null;
  if (decoy && tileAt(decoy.x, decoy.z) >= 0) { point.x = decoy.x; point.z = decoy.z; }
  game.projectiles.set(id, {
    id, owner: shooter.owner, shooter: shooter.id, from: shooter.tile, ax: shooter.x, az: shooter.z, to: t,
    ...point, weapon, damage, radius: radius ?? (w.blast ? w.blast * .92 : 0),
    arrive: game.time + delay + flight, target: target.id || 0, air: !!unitOf(target)?.air || !!w?.airburst,
    ...(decoy ? { decoy: 1 } : {}),
  });
  emit(game, { k: 'launch', a: shooter.tile, b: t, s: shooter.id, t: target.id, w: index, f: flight,
    ax: shooter.x, az: shooter.z, bx: point.x, bz: point.z, ab: w?.airburst ? 1 : undefined, dl: delay > 0 ? Math.round(delay * 100) / 100 : undefined,
    dc: decoy ? 1 : undefined });
  if (MISSILE_DEFENSE.tactical.has(weapon)) armIntercept(game, game.projectiles.get(id), game.time + delay);
  return game.projectiles.get(id);
}

// ---- Missile defense (§44, W3 2026-11-17) ----
// AA batteries and mobile air defense shoot down strategic missiles and tactical guided missiles (missile
// battery rounds). The outcome is decided ONCE per projectile, at launch: one spatial query around the aim
// point finds hostile interceptors in range, each ready one (lowest id first, at most maxShots) spends its
// cooldown on the missile and kills it with its chance, drawn from game.rng (deterministic, saved). A killed
// missile is resolved early, at `at` of its flight, with the event
//   {k:'mintercept', a: launch tile, b: intercept tile, s: interceptor id, t: missile id, ax, az: interceptor
//    position, bx, bz: intercept point, w: weapon index, st: 1 strategic / 0 tactical}
// Counterplay: saturation (every interceptor fires once per cooldown, so salvos get through) and range.
export const MISSILE_DEFENSE = {
  interceptors: { aa_battery: { range: 5.5, strategic: .38, tactical: .3 }, air_defense: { range: 5, strategic: .3, tactical: .4 },
    jet_fighter: { range: 3.5, strategic: .25, tactical: .35 } },   // 2026-12-19: fighter jets shoot missiles down too (airborne only)
  cooldown: { strategic: 8, tactical: 3.5 }, maxShots: 4, at: .82, tactical: new Set(['missile', 'himars']),
};
const INTERCEPT_REACH = Math.max(...Object.values(MISSILE_DEFENSE.interceptors).map((s) => s.range));

/** Decide whether projectile `p` is shot down (call once, when it is created). Returns the interceptor or null. */
export function interceptMissile(game, p) {
  const kind = p.strategic ? 'strategic' : 'tactical';
  const shooters = [];
  for (const v of game.targets.query(p.x, p.z, INTERCEPT_REACH + .5, [])) {
    const spec = MISSILE_DEFENSE.interceptors[v.type];
    if (!spec || !alive(v) || !game.hostile(p.owner, v.owner) || (v.mintReady || 0) > game.time) continue;
    if (v.isUnit ? !!v.grounded : !v.done) continue;
    if (distance(v, p) <= spec.range) shooters.push(v);
  }
  shooters.sort((a, b) => a.id - b.id);
  for (const v of shooters.slice(0, MISSILE_DEFENSE.maxShots)) {
    v.mintReady = game.time + MISSILE_DEFENSE.cooldown[kind];
    if (game.rng() < MISSILE_DEFENSE.interceptors[v.type][kind]) return v;
  }
  return null;
}

function armIntercept(game, p, launched) {
  const v = interceptMissile(game, p);
  p.mint = 0;
  if (!v) return;
  const k = MISSILE_DEFENSE.at, ix = wrapX(p.ax + dxBetween(p.ax, p.x) * k), iz = p.az + (p.z - p.az) * k;
  p.mint = { by: v.id, x: ix, z: iz, vx: v.x, vz: v.z };
  p.arrive = launched + (p.arrive - launched) * k;
}

function resolveIntercept(game, p) {
  const m = p.mint, t = tileAt(m.x, m.z);
  emit(game, { k: 'mintercept', a: p.from, b: t, s: m.by, t: p.id, ax: m.vx, az: m.vz, bx: m.x, bz: m.z, w: VID[p.weapon], st: p.strategic ? 1 : 0 });
  if (p.strategic) {
    game.notify(p.owner, 'Strategic missile intercepted.', { kind: 'war', tile: p.to });
    const by = game.units.get(m.by) || game.buildings.get(m.by);
    if (by && game.civs[by.owner]) game.notify(by.owner, 'Air defenses shot down a strategic missile.', { kind: 'war', tile: t >= 0 ? t : p.to });
  }
}

export function bombard(game, shooter, point, bonus = 1, size = 0) {
  const def = ACTION_UNITS[shooter.type];
  // aircombat (2026-12-28): a bomber's stick passes each bomb's own radius (size; actionFlight STICK), smaller and more of them
  const radius = size > 0 ? size : shooter.type === 'bomber' ? 1.28 : shooter.type === 'oneway_drone' ? .85 : .97;
  // fb/upgrade1: a bomber's incendiary bombs and a one-way drone's cluster warhead ride on the projectile (actionUnitUpgrades.bombAfter)
  const m = shooter.mods, tag = (p) => { if (p && m) { if (m.napalm) p.napalm = m.napalm; if (m.cluster) p.cluster = m.cluster; } };
  tag(projectile(game, shooter, point, def.weapon, def.atk * 1.75 * bonus, blastRadius(shooter, def.weapon, radius)));
  for (let k = salvoExtra(shooter); k > 0; k--) tag(projectile(game, shooter, { x: point.x + (k % 2 ? .3 : -.3), z: point.z + (k > 1 ? .3 : -.2) }, def.weapon, def.atk * 1.75 * bonus, blastRadius(shooter, def.weapon, radius)));
  shooter.lastCombat = game.time;
}

// 2026-12-13 (nuke pass, docs/balance/NUKE.md): a launch is a global event. Every player hears of it at once; the
// players with anything inside the blast (plus anyone who sees the aim point) are warned of the target and see it on
// the map (snapshot `ms`, p.warn) for the whole 18-26 s flight. Interception is decided at MISSILE_PROJECT.decide of
// the flight (p.mint null until then), so air defence moved under the path in time counts. AI players scatter.
export function launchStrategic(game, b, point) {
  const M = MISSILE_PROJECT, id = game.id_();
  const flight = nukeFlight(distance(b, point));
  const t = tileAt(point.x, point.z);
  const warn = strategicWarned(game, b.owner, point);
  game.projectiles.set(id, { id, owner: b.owner, shooter: b.id, from: b.tile, ax: b.x, az: b.z, to: t, ...point,
    strategic: true, weapon: 'warhead', damage: M.damage, radius: M.radius, arrive: game.time + flight, target: 0,
    at: game.time, land: game.time + flight, decide: game.time + flight * M.decide, mint: null, warn });
  // gl: a global event, sent whole to every viewer (combat.eventsFor): every player is told of the launch and its site
  // anyway, and without its origin a client drew the missile rising from under the ground (R18)
  emit(game, { k: 'launch', a: b.tile, b: t, s: b.id, ax: b.x, az: b.z, bx: point.x, bz: point.z, f: flight, w: VID.warhead, gl: 1 });
  const secs = Math.round(flight);
  for (const civ of game.civs) {
    if (!civ.alive || civ.horde) continue;
    if (civ.id === b.owner) game.notify(civ.id, `Strategic missile launched. Impact in ${secs} s.`, { kind: 'warning', tile: t, level: 'critical' });
    else if (warn.includes(civ.id)) game.notify(civ.id, `NUCLEAR MISSILE INBOUND: impact in ${secs} s. Scatter your forces from the marked zone.`, { kind: 'warning', tile: t, level: 'critical' });
    else game.notify(civ.id, 'Strategic missile launch detected.', { kind: 'warning', tile: b.tile, level: 'critical' });
  }
  strategicDodge(game, game.projectiles.get(id));
}

/** Civs (other than the launcher) with a unit or structure within the blast radius + 3 of `point`, or eyes on it. */
function strategicWarned(game, owner, point) {
  const out = [], t = tileAt(point.x, point.z);
  for (const v of game.targets.query(point.x, point.z, MISSILE_PROJECT.radius + 3, [])) if (v.owner !== owner && v.owner >= 0 && !out.includes(v.owner) && alive(v)) out.push(v.owner);
  for (const civ of game.civs) if (civ.id !== owner && !out.includes(civ.id) && civ.visible?.[t]) out.push(civ.id);
  return out.sort((a, b) => a - b);
}

/** AI players scatter their ground troops out of an inbound strike (at launch, and again at the decision point). */
function strategicDodge(game, p) {
  const R = MISSILE_PROJECT.radius, sectors = new Map(), ff = strategicFriendlyFire(game);   // R45: own and allied AI troops clear out too
  for (const u of game.units.values()) {
    const civ = game.civs[u.owner];
    if (!civ || civ.human || civ.horde || u.auto || u.inside || !ff && (u.owner === p.owner || !game.hostile(p.owner, u.owner))) continue;
    const d = ACTION_UNITS[u.type];
    if (d.air) continue;
    const dx = dxBetween(p.x, u.x), dz = u.z - p.z;
    if (dx * dx + dz * dz > (R + 1) ** 2) continue;
    const s = (Math.round(Math.atan2(dz, dx) / (Math.PI / 3)) + 6) % 6, key = u.owner * 8 + s;
    (sectors.get(key) || sectors.set(key, []).get(key)).push(u.id);
  }
  for (const [key, ids] of [...sectors].sort((a, b) => a[0] - b[0])) {
    const a = (key % 8) * Math.PI / 3, point = { x: wrapX(p.x + Math.cos(a) * (R + 3)), z: p.z + Math.sin(a) * (R + 3) };
    game.command(Math.floor(key / 8), { c: 'move', units: ids, point });
  }
}

/** The deferred interception decision (MISSILE_PROJECT.decide of the flight); a kill happens at MISSILE_DEFENSE.at. */
function decideStrategic(game, p) {
  const v = interceptMissile(game, p);
  p.mint = 0;
  strategicDodge(game, p);
  if (!v) return;
  const k = MISSILE_DEFENSE.at, ix = wrapX(p.ax + dxBetween(p.ax, p.x) * k), iz = p.az + (p.z - p.az) * k;
  p.mint = { by: v.id, x: ix, z: iz, vx: v.x, vz: v.z };
  p.arrive = p.at + (p.arrive - p.at) * k;
}

// Fallout (2026-12-13): game.fallout (the legacy Map, saved by persist.js) holds, per detonation, [x, z, until, owner].
// Once a second every hostile ground unit outside a structure within falloutRadius loses falloutDps of its max HP, fading
// to nothing by `until` (armour's def subtracts, so vehicles barely notice; squads lose men).
const FALLOUT_NEAR = [];
function falloutStep(game) {
  const M = MISSILE_PROJECT;
  for (const [key, z] of game.fallout) {
    const [x, zz, until, owner] = z;
    if (game.time >= until) { game.fallout.delete(key); continue; }
    const fade = (until - game.time) / M.fallout, source = { id: 0, owner, tile: tileAt(x, zz), x, z: zz }, ff = strategicFriendlyFire(game);
    for (const v of game.targets.query(x, zz, M.falloutRadius, FALLOUT_NEAR)) {
      if (!v.isUnit || v.inside || unitOf(v)?.air || !alive(v) || !ff && !game.hostile(owner, v.owner)) continue;   // R45: everyone's troops outside Blight
      if (Math.hypot(dxBetween(x, v.x), v.z - zz) > M.falloutRadius) continue;
      FRIENDLY_FIRE = ff;
      damageActionTarget(game, v, source, v.maxHp * M.falloutDps * fade, 'fallout', true, 0);
      FRIENDLY_FIRE = false;
    }
  }
}

// ---- Strategic blast (2026-11-19, docs/gameplay-overhaul/NUKES.md) ----
// R45 (2026-12-18): outside Blight matches "hostile" reads "every": own and allied forces in the blast are hit as well.
// Every hostile ground unit and structure within MISSILE_PROJECT.radius of ground zero (distance to its edge, as for
// any blast) takes nukeFalloff(d) of the full blast: units MISSILE_PROJECT.damage (then armour, cover, squads man by
// man with no kill cap), structures a share of their own max HP (structure / hq, so tiers and upgrades never make a
// city nuke-proof). Structures are hit before units and headquarters last, so a city whose headquarters falls
// leaves ruins of the facilities the blast already levelled. Aircraft in flight are spared (as before). The order is
// the spatial query's (deterministic); no rng.
const isHeadquarters = (b) => b.type === 'town' || !!ACTION_BUILDINGS[b.type]?.newBase;
function strategicBlast(game, aim, source, near) {
  const M = MISSILE_PROJECT;
  const hit = [];
  if (game.horde) wormBlast(game, aim, M.radius, M.damage, source.owner);   // wormdeath (2026-12-22): a warhead reaches the Worm's mound too
  for (const v of game.targets.query(aim.x, aim.z, M.radius + .6, near)) {
    if (unitOf(v)?.air || !alive(v)) continue;
    const f = nukeFalloff(Math.max(0, distance(aim, v) - (v.radius || 0)));
    if (f > 0) hit.push({ v, f, order: v.isUnit ? 2 : isHeadquarters(v) ? 1 : 0 });
  }
  hit.sort((a, b) => a.order - b.order || a.v.id - b.v.id);
  const struck = new Set();
  FRIENDLY_FIRE = strategicFriendlyFire(game);
  try { strategicHits(game, hit, source, struck); } finally { FRIENDLY_FIRE = false; }
}
function strategicHits(game, hit, source, struck) {
  const M = MISSILE_PROJECT;
  for (const { v, f } of hit) {
    if (!alive(v) || (v.isUnit ? !game.units.has(v.id) : !game.buildings.has(v.id))) continue;   // gone with its headquarters
    if (v.isUnit) { damageActionTarget(game, v, source, M.damage * f, 'warhead', true, M.radius); continue; }
    // 2026-12-13: fortified structures other than the headquarters (bunkers, forts, AA, the silo) are hardened
    const share = isHeadquarters(v) ? M.hq : M.structure * (ACTION_BUILDINGS[v.type]?.armor === 'fortified' ? M.hardened : 1);
    damageActionTarget(game, v, source, (v.maxHp || v.hp) * share * f, 'warhead', true, M.radius);
    const site = game.siteById?.get(v.site);
    if (site && isHeadquarters(v) && game.civs[v.owner] && !struck.has(site.id)) {
      struck.add(site.id);
      game.notify(v.owner, `${site.name} was struck by a strategic missile.`, { kind: 'loss', tile: site.tile, level: 'critical' });
    }
  }
}

// Ground effects of a strategic burst beyond the crater, smoke and forest: roads are torn up across the core (the
// centre hex hardest). R17: trenches are indestructible, so the blast no longer wears them (the troops inside still suffer).
function strategicGround(game, t, aim) {
  const M = MISSILE_PROJECT;
  for (const x of disk(t, Math.ceil(M.radius / 1.5))) {
    const c = centerOf(x), d = Math.hypot(dxBetween(aim.x, c.x), c.z - aim.z);
    if (d <= M.core) game.roads.damageTile(x, x === t ? 110 : 80, game.rng, .7);
  }
  game.nav.invalidate();
}

function resolveProjectiles(game, near) {
  for (const p of game.projectiles.values()) {
    if (p.mint === null && p.decide <= game.time) decideStrategic(game, p);   // 2026-12-13: the deferred interception decision
    if (p.arrive > game.time + .00001) continue;
    game.projectiles.delete(p.id);
    // §44: a missile shot down at launch-time decision ends here, short of its target
    if (p.mint) { resolveIntercept(game, p); continue; }
    const target = game.units.get(p.target) || game.buildings.get(p.target);
    const w = WEAPONS[p.weapon];
    // Guided and proximity-fused rounds track their target; fast aircraft get a wider tracking envelope
    // so faster planes are not immune to air defenses.
    const fast = unitOf(target)?.air ? 1.8 : 0;
    // a decoyed missile (flares, launchDecoy) bursts among the flares it was pulled onto, harmlessly
    const aim = !p.decoy && (w.guided || w.airburst) && alive(target) && distance(p, target) < (w.airburst ? 3.8 : 2) + fast ? target : p;
    const t = tileAt(aim.x, aim.z);
    if (t < 0 || t >= N) continue;
    const source = { id: p.shooter, owner: p.owner, tile: p.from, x: p.ax, z: p.az, kit: p.kit };
    if (p.kit === 'smoke' || p.kit === 'star') { shellBurst(game, p, aim, t); continue; }   // fb/upgrade1: a smoke round, a star shell
    // a strategic missile from a save made before §44 (no launch-time decision): decide now, at impact
    if (p.strategic && p.mint === undefined) {
      const v = interceptMissile(game, p);
      if (v) { p.mint = { by: v.id, x: aim.x, z: aim.z, vx: v.x, vz: v.z }; resolveIntercept(game, p); continue; }
    }
    if (p.strategic) strategicBlast(game, aim, source, near);
    else if (p.radius > 0) {
      if (game.horde) { mireBlast(game, aim, p.radius, p.damage, p.owner); wormBlast(game, aim, p.radius, p.damage, p.owner); }   // the Mire: a hole in the field, bodies thrown clear; the Worm's mound
      for (const v of game.targets.query(aim.x, aim.z, p.radius + .57, near)) {
        if (unitOf(v)?.air || !alive(v) || v.type === MIRE_TYPE) continue;
        const range = Math.max(0, distance(aim, v) - v.radius);
        const squad = v.isUnit && ACTION_UNITS[v.type].move === 'infantry';
        // behaviour: a squad the blast misses narrowly still hits the dirt (onBlastNear); one it hits reacts if it lives
        if (range > p.radius) { if (squad) onBlastNear(game, v, aim, p.radius, source); continue; }
        // 2026-12-12 (counter web): a squad the round was not aimed at is caught by the edge of the blast only: the lethal core
        // over it shrinks with its distance (killCap reads the radius), and a tank's HE kill floor is for the aimed squad alone
        BLAST_AIM = p.target;
        const edge = squad && v.id !== p.target ? Math.max(.08, p.radius - range) : p.radius;
        // a direct-fire round's blast (a tank's HE) only sprays fragments over vehicles and guns it was not aimed at
        // (and it strikes hulls from the side it was fired from, not from above: indirect only for arcing fire; it was
        // always true, so every tank round met the thin roof armour of the tank it hit)
        const frag = !w.arc && v.isUnit && !squad && v.id !== p.target ? .25 : 1;
        // trenches (TRENCH): an arcing shell that lands on a squad's own spot may drop straight into its bay
        BLAST_DIRECT = squad && !!w.arc && distance(aim, v) <= v.radius + .1 && shellRoll(p.id, v.id) < (TRENCH.directHit[p.weapon] ?? .15);
        const moving = w.moving && v.isUnit && (v.vx || v.vz) ? w.moving : 1;   // R30: the HIMARS round, on a unit on the move
        damageActionTarget(game, v, source, p.damage * frag * moving * (1 - range / p.radius * .66), p.weapon, !!w.arc, edge);
        BLAST_DIRECT = false;
        if (squad && alive(v)) onBlastNear(game, v, aim, p.radius, source);
      }
    } else if (!p.decoy && alive(target) && distance(aim, target) <= target.radius + .32)
      damageActionTarget(game, target, source, p.damage, p.weapon, !!w.arc);
    emit(game, { k: p.strategic ? 'mimpact' : 'impact', a: p.from, b: t, ax: p.ax, az: p.az, bx: aim.x, bz: aim.z, o: p.decoy ? 'decoy' : undefined,
      t: target?.id, w: VID[p.weapon], r: p.strategic ? MISSILE_PROJECT.radius : p.radius, ab: p.air ? 1 : undefined,
      gr: p.kit === 'grenade' ? 1 : undefined, rk: p.kit === 'rocket' ? 1 : undefined });   // R48: a squad's grenade or rocket lands small
    if (p.napalm || p.cluster) bombAfter(game, p, aim, t);   // fb/upgrade1: incendiary bombs, a cluster warhead
    if (w.airburst) flakBurst(game, source, target, aim, p.weapon, aim === target);
    if (p.air || p.small) continue;
    const ctr = centerOf(t);
    if (p.radius > 0 || ['cannon', 'atgun', 'fortgun', 'rockets'].includes(p.weapon))
      addCrater(game, t, p.strategic ? 2.6 : p.radius > .6 ? .63 : p.radius > 0 ? .4 : .26, p.strategic ? 'strategic' : p.weapon === 'mortar' ? 'mortar' : p.weapon === 'bombs' ? 'bomb' : p.weapon === 'missile' || p.weapon === 'himars' ? 'missile' : 'shell',
        { x: dxBetween(ctr.x, aim.x), z: aim.z - ctr.z });
    // round 2: a direct-fire round's burst (tank HE, ATGM) leaves a thin, short puff; a few of them used to screen the hex
    // they hit (.55 hides a unit), so the more a target was hit the less its attackers could see it
    if (p.radius > 0) addSmoke(game, t, p.strategic ? .89 : w.arc ? .36 : .18, p.strategic ? 50 : w.arc ? 13 : 7);
    // effects pass (2026-11-18): a warhead flattens the forest in its core and fells more along its height-aware
    // shock front (shockwave.js); a heavy conventional blast may fell the forest on the hex it hits
    if (p.strategic) blastForest(game, aim.x, aim.z);
    else if (p.radius > 0) blastTrees(game, t, p.radius, aim.x, aim.z);
    if (p.strategic) { strategicGround(game, t, aim); game.fallout?.set(p.id, [aim.x, aim.z, game.time + MISSILE_PROJECT.fallout, p.owner]); continue; }
    if (p.radius >= 1.0) {
      game.roads.damageTile(t, 16, game.rng, .7);
      game.nav.invalidate();
    }
  }
}

function fire(game, actor, def, target) {
  const w = WEAPONS[def.weapon];
  // R42: a railgun charges (def.charge s) before each shot. The first call starts the charge (a 'charge' event: the
  // client's muzzle glow) and holds the gun; the call after it fires. A charge left stale (target lost) starts over.
  if (def.charge && actor.isUnit) {
    if (!(actor.chargeAt > 0 && game.time >= actor.chargeAt - .01 && game.time < actor.chargeAt + 1.5)) {
      actor.chargeAt = game.time + def.charge; actor.readyAt = actor.chargeAt - .01; actor.lastCombat = game.time;
      emit(game, { k: 'charge', a: actor.tile, b: target.tile, s: actor.id, t: target.id, ax: actor.x, az: actor.z, bx: target.x, bz: target.z, f: def.charge, w: VID[def.weapon] });
      return;
    }
    actor.chargeAt = 0;
  }
  let damage = (def.atk ?? def.attack) * 1.65;
  if (!unitOf(target)) damage *= def.antiBuilding || .85;
  // 2026-11-17: tanks fire high-explosive at infantry (def.vsInfantry: tank 1.25, autonomous tank 1.2)
  else if (def.vsInfantry && unitOf(target).move === 'infantry') damage *= def.vsInfantry;
  // R24 (2026-12-18): a defence's own weak multiplier against vehicles (def.vsArmor: the bunker MG .55)
  else if (def.vsArmor && !actor.isUnit && (unitOf(target).move === 'tracked' || unitOf(target).move === 'wheeled')) damage *= def.vsArmor;
  // fb/ruinperks (plan "Air balance follow-ups": jets lost their anti-helicopter role): the fighter jet's missiles x1.6
  // against helicopters (def.vsHelicopter), two hits instead of three, so it reads as the helicopter's hunter again
  if (def.vsHelicopter && target.type === 'helicopter' && target.isUnit) damage *= def.vsHelicopter;
  if (actor.abilityUntil > game.time && (def.ability === 'focused_fire' || def.ability === 'intercept' && unitOf(target)?.air)) damage *= 1.40;
  // squads fire with the men still standing; era-upgraded defenses hit harder (B)
  damage *= (actor.isUnit ? squadFirepower(actor, game, def, target) : structureDamage(actor));
  if (actor.kills) damage *= 1 + Math.min(3, Math.floor(actor.kills / 4)) * .04;
  if (actor.inside) damage *= GARRISON.fireBonus;   // W4: firing from a garrisoned structure (steadier aim)
  damage *= fireMul(game, actor, target);   // upgrades: an ambush from camouflage, the heavy centre gun, sabot
  actor.readyAt = game.time + (def.fireCooldown ?? w.cooldown) * rofMul(actor, game);   // per-unit override (mortar team, 2026-11-17)
  // Sustained bursts (2026-11-18, the bunker: def.burst): `shots` rounds `gap` s apart on one target, each `share` of a
  // volley, then `rest` s. The building loop polls a structure mid-burst every 2 ticks (R24: the .2 s gap; was 3) instead of 6.
  // Event flag bu: the round's place in the burst (1..shots), so the client can draw one continuous stream.
  let round;
  if (def.burst && !actor.isUnit) {
    const left = (actor.burstLeft > 0 ? actor.burstLeft : def.burst.shots) - 1;
    round = def.burst.shots - left;
    actor.burstLeft = left; actor.burstTarget = left > 0 ? target.id : 0;
    actor.readyAt = game.time + (left > 0 ? def.burst.gap : def.burst.rest) - .01;
    damage *= def.burst.share;
  }
  actor.lastCombat = game.time;
  if (def.ability === 'infiltrate' && !actor.mods?.silent) actor.abilityUntil = 0;   // R49: suppressors keep it hidden
  // 2026-11-20 tank pass: def.blast turns a unit's direct-fire round into an area blast of that radius (both tanks)
  if (w.mode === 'projectile') {
    const radius = blastRadius(actor, def.weapon, actor.isUnit ? def.blast ?? null : null);
    projectile(game, actor, target, def.weapon, damage, radius);
    // extra salvo / munitions (airhimars: a HIMARS ripples them out of the pod w.ripple apart)
    const extra = salvoExtra(actor);
    for (let k = 1; k <= extra; k++) projectile(game, actor, target, def.weapon, damage, radius, (w.ripple || 0) * k);
    // R31: a one-way drone's charge goes off where it dives in, and the drone with it (droneSwarm.js)
    if (def.kamikaze && actor.isUnit) { game.units.delete(actor.id); return; }
  }
  else {
    emit(game, { k: 'fire', a: actor.tile, b: target.tile, ax: actor.x, az: actor.z, bx: target.x, bz: target.z,
      s: actor.id, t: target.id, w: VID[def.weapon], bu: round });
    damageActionTarget(game, target, actor, damage, def.weapon);
    if (def.weapon === 'flak' && unitOf(target)?.air) flakBurst(game, actor, target, target, 'flak', true);
    // the Flame Squad (2026-12-14, flames.js): the cone burns what else stands in it and sets the ground alight
    if (w.cone) flameCone(game, actor, def, target, damage, damageActionTarget);
  }
  if (def.atgm && actor.isUnit) fireAtgm(game, actor, actor.mods?.atgm ? actor.mods : def, target);   // R49: the IFV's missile line
  if (actor.mods || !actor.isUnit) afterFire(game, actor, def, target);   // flame troopers, grenades, charges, turret secondaries (R47/R49)
}

// ---- Coaxial machine gun (2026-11-20 tank pass: def.coax = { atk, range, cooldown }, weapon 'coax') ----
// A secondary that fires on its own cooldown, independently of the main gun: one burst at the hostile infantry squad
// within coax.range it can see and has a line of fire to, the main gun's target when that is such a squad, otherwise
// the nearest (one spatial query, only while the gun is ready). Hold fire silences it unless the unit is attacking
// infantry by order. Event: an ordinary 'fire' (hitscan) with w = the coax weapon index.
const COAX = VID.coax;
// Scale Phase 2 (perf, exact): the hostile-side scans below (coax, ATGM, nearestHostile) read only the other sides of the
// target index (TargetIndex.hostileQuery with SpatialIndex.read's position test), into a reused array per caller instead
// of a fresh `[]`. Every entry they skip is on the actor's own side (same team, or the same negative owner), which
// game.hostile() rejects before any other test, so every test that ran on a hostile entry (sees() included: camouflage
// stamps hiddenAt there) still runs on it, with the same result. The pick is the lowest score, ties to the lowest rank
// (the entry's position in query()'s order), which is the entry the old `<` walk over query() kept. hostileRanks[i] is
// out[i]'s rank (null: no side index, ranks are positions). Callers read it before any other query.
let hostileRanks = null;
const COAX_NEAR = [], ATGM_NEAR = [], HOSTILE_NEAR = [];
function hostileNear(game, actor, x, z, r, out) {
  const ix = game.targets;
  if (!ix.hostileQuery) { hostileRanks = null; return ix.query(x, z, r, out); }
  const side = ix.sideOf(actor.owner);
  // Scale Phase 2, round 2 (exact): no other side's entry within reach this tick (targetIndex quietAround): the empty
  // result hostileQuery would give, without reading the cells
  if (ix.quietAround?.(x, z, r, side)) { out.length = 0; ix.ranks.length = 0; hostileRanks = ix.ranks; return out; }
  ix.hostileQuery(x, z, r, out, side, true);
  hostileRanks = ix.ranks;
  return out;
}
function coaxStep(game, u, def) {
  const spec = def.coax;
  if ((u.coaxReady || 0) > game.time || (game.tickN + u.id) % 3 !== 1) return;
  const civ = game.civs[u.owner];
  const usable = (v) => alive(v) && !v.inside && unitOf(v)?.move === 'infantry' && game.hostile(u.owner, v.owner) &&
    distance(u, v) <= spec.range && game.sees(civ, v) && game.nav.clearShot(u, v);
  const main = game.units.get(u.target);
  let pick = main && usable(main) ? main : null;
  if (!pick && stanceOf(u) === 'holdFire' && !(u.goal && u.mode === 'assault')) return;
  if (!pick) {
    // Scale Phase 2 (perf, exact): other sides only (hostileNear); same tests on every hostile entry, nearest wins and a
    // tie goes to the entry the full query listed first (its rank), as walking query() with `<` did
    let best = Infinity, bestRank = Infinity;
    const list = hostileNear(game, u, u.x, u.z, spec.range + .2, COAX_NEAR), ranks = hostileRanks;
    for (let i = 0; i < list.length; i++) {
      const v = list[i], rank = ranks ? ranks[i] : i;
      if (!v.isUnit || !usable(v)) continue;
      const d = distance(u, v);
      if (d < best || d === best && pick && rank < bestRank) { best = d; pick = v; bestRank = rank; }
    }
  }
  if (!pick) return;
  u.coaxReady = game.time + spec.cooldown;
  u.lastCombat = game.time;
  emit(game, { k: 'fire', a: u.tile, b: pick.tile, ax: u.x, az: u.z, bx: pick.x, bz: pick.z, s: u.id, t: pick.id, w: COAX });
  damageActionTarget(game, pick, u, spec.atk * 1.65, 'coax');
}

// ---- IFV anti-tank missile (2026-11-18, exo_infantry as an Infantry Fighting Vehicle: def.atgm) ----
// After its autocannon fires, a ready IFV launches a wire-guided missile at an armoured vehicle (tracked / wheeled,
// not aircraft) or a fortified structure within atgm.range it can see and has a line of fire to: its current target
// when that qualifies, otherwise the nearest such target (one spatial query, only while the missile is ready).
// A guided 'missile' projectile (vsArmor 1.3) that is never intercepted (not a battery round); launch flag tw:1.
const atgmTarget = (v) => { const d = unitOf(v); return d ? !d.air && (d.move === 'tracked' || d.move === 'wheeled') : ACTION_BUILDINGS[v.type]?.armor === 'fortified'; };
export function fireAtgm(game, actor, def, target) {
  if ((actor.atgmReady || 0) > game.time) return;
  const spec = def.atgm, civ = game.civs[actor.owner];
  // fb/heli: a helicopter's rail missile goes at what is in front of it (within 3x its rocket cone), not over its shoulder
  const usable = (v) => alive(v) && game.hostile(actor.owner, v.owner) && atgmTarget(v) && distance(actor, v) <= spec.range && game.sees(civ, v) && (!actor.isUnit || !linesUp(actor) || noseOn(actor, v, .5)) && game.nav.clearShot(actor, v);
  let pick = usable(target) ? target : null;
  if (!pick) {
    // Scale Phase 2 (perf, exact): other sides only, ties to the lower rank (see hostileNear)
    let score = Infinity, bestRank = Infinity;
    const list = hostileNear(game, actor, actor.x, actor.z, spec.range, ATGM_NEAR), ranks = hostileRanks;
    for (let i = 0; i < list.length; i++) {
      const v = list[i], rank = ranks ? ranks[i] : i;
      if (!usable(v)) continue;
      const s = distance(actor, v) + (v.isUnit ? 0 : 1.5);   // armour first, then bunkers
      if (s < score || s === score && pick && rank < bestRank) { score = s; pick = v; bestRank = rank; }
    }
  }
  if (!pick) return;
  actor.atgmReady = game.time + spec.cooldown;
  const t = tileAt(pick.x, pick.z);
  if (t < 0) return;
  const flight = .45 + Math.min(.6, distance(actor, pick) * .1), id = game.id_();
  game.projectiles.set(id, { id, owner: actor.owner, shooter: actor.id, from: actor.tile, ax: actor.x, az: actor.z, to: t,
    x: pick.x, z: pick.z, weapon: 'missile', damage: spec.damage, radius: 0, arrive: game.time + flight, target: pick.id, air: false, small: true });
  emit(game, { k: 'launch', a: actor.tile, b: t, s: actor.id, t: pick.id, w: VID.missile, f: flight,
    ax: actor.x, az: actor.z, bx: pick.x, bz: pick.z, tw: 1 });
}

// Troops under fire look for better cover nearby: trenches, forest, ruins or friendly armor
// to crouch behind. Only units actually taking fire move, they only move for a clear gain, and each
// squad re-evaluates at most every ~10-14 s, so engaged lines settle instead of shuffling.
function seekCover(game, u, target) {
  const def = ACTION_UNITS[u.type];
  if (u.braced || u.formation || u.tacticalResume || u.coverReady > game.time || def.air || def.defensiveOnly ||
    def.cat === 'artillery' || u.goal && u.mode !== 'assault' || distance(u, target) > def.range ||
    game.time - (u.hitAt ?? -99) > 4) return;
  u.coverReady = game.time + 10 + u.id % 5;
  const infantry = def.move === 'infantry', anchor = u.coverAnchor || { x: u.x, z: u.z };
  // flame2 (2026-12-20): a flamethrower squad already inside its flame reach takes cover inside it too (out at rifle range
  // the flamers fell silent)
  const fl = u.mods?.flame, reach = fl && distance(u, target) <= fl.reach + .15 ? Math.min(def.range, fl.reach) : def.range;
  const score = (p) => {
    const range = distance(p, target);
    if (range > reach || range < (infantry ? .38 : .7) || !game.nav.clearShot(p, target)) return -100;
    // squads spread out: fewer friendly bodies near a spot score higher (a counting loop over a reused array)
    let density = 0;
    for (const v of game.movers.query(p.x, p.z, .42, DENSITY_NEAR)) if (v.id !== u.id && game.allied(v.owner, u.owner)) density++;
    return cover(game, { ...u, ...p, tile: tileAt(p.x, p.z) }, target, false) * 2 - density * .20
      - Math.abs(range - reach * .76) * .12 - distance(u, p) * .06;
  };
  let best = null, quality = score(u) + .16;
  const candidates = [];
  const trench = infantry && trenchPosition(game, u, u.owner, 1.05);
  if (trench) candidates.push(trench);
  for (let k = 0; k < 10; k++) {
    const a = k * Math.PI / 5, r = infantry ? .65 : .85;
    candidates.push({ x: anchor.x + Math.sin(a) * r, z: anchor.z + Math.cos(a) * r });
  }
  // fb/rubble: infantry take to the rubble and wrecks nearby (a heap's middle, a hull's far side from the shooter)
  if (infantry) coverSpots(game, u, target, def, candidates);
  // Infantry near a friendly tank tuck in on its far side from the shooter.
  if (infantry) for (const v of game.movers.query(u.x, u.z, 1.3, [])) {
    if (v.owner !== u.owner || v.hp <= 0 || !ARMOR(ACTION_UNITS[v.type])) continue;
    const dx = dxBetween(target.x, v.x), dz = v.z - target.z, l = Math.hypot(dx, dz) || 1, gap = v.radius + def.radius + .06;
    candidates.push({ x: v.x + dx / l * gap, z: v.z + dz / l * gap });
  }
  for (const p of candidates) {
    if (distance(anchor, p) > 1.4 || !game.nav.canStand(p.x, p.z, def)) continue;
    const value = score(p);
    if (value > quality) { quality = value; best = p; }
  }
  if (!best) return;
  const path = budgetRoute(game, u, u, best, def);
  if (path === DEFERRED) { u.coverReady = game.time + 1; return; }   // Pass 6: the tick's routing budget is spent; again in 1 s
  if (!path) return;
  // A short local maneuver retains the player's destination, attack target and queue.
  // It cannot permanently replace an operation with an unrelated cover order.
  u.tacticalResume = { goal: u.goal }; u.tacticalUntil = game.time + 9;
  u.goal = best; u.path = path; u.blocked = 0; u.coverAnchor = anchor;
}

/** fb/rubble: rubble heaps and wreck sides within reach of u, as seekCover candidates (at most 6). */
function coverSpots(game, u, target, def, out) {
  let n = 0;
  const heaps = game.rubbleCells?.[u.tile];
  if (heaps) for (let i = 0; i < heaps.length && n < 3; i++) { const h = heaps[i]; if (distance(u, h) < 1.3) { out.push({ x: h.x, z: h.z }); n++; } }
  const wrecks = game.wrecks?.size ? game.nav.wrecksNear?.(u.tile) : null;
  if (wrecks) for (let i = 0; i < wrecks.length && n < 6; i++) {
    const w = wrecks[i];
    if (distance(u, w) > 1.3) continue;
    const dx = dxBetween(target.x, w.x), dz = w.z - target.z, l = Math.hypot(dx, dz) || 1, gap = wreckHull(w.type).hl + def.radius + .05;
    out.push({ x: wrapX(w.x + dx / l * gap), z: w.z + dz / l * gap }); n++;
  }
}

// Round 3 (balance and AI, 2026-12-13): AI focus fire by difficulty. An AI-owned shooter choosing its own target prefers a
// damaged one (score - focus x the share of health lost), so its units finish what they hit instead of spreading their
// fire. Humans and the Blight 0 (their acquisition is unchanged); set per tick in actionCombat (no per-shot lookup).
const FOCUS = { easy: 0, normal: .25, hard: .55, expert: .7, brutal: .8 };
const focusBy = new Float64Array(256);
function acquire(game, actor, def, near) {
  const civ = game.civs[actor.owner];
  const focus = actor.owner >= 0 && actor.owner < 256 ? focusBy[actor.owner] : 0;
  const range = def.range + (def.armourReach || 0) + (WEAPONS[def.weapon]?.bomberReach || 0) + rangeBonus(actor) + structureRange(actor) + garrisonRange(actor) + (def.ability === 'intercept' && actor.abilityUntil > game.time ? 1.7 : .45);
  let best = null, score = Infinity, bestRank = Infinity;
  const profile = WEAPONS[def.weapon];
  // Pass 7 (perf): only the other sides' entries are read (TargetIndex.hostileQuery), each with its rank in the order the
  // full query() would have listed it; a tie in score goes to the lower rank, i.e. the one the full list met first. The
  // score is worked out first, and a candidate that cannot beat the best so far is skipped before the visibility, range
  // and line-of-sight checks (all side-effect free). The target chosen is the same as walking the full list.
  const ix = game.targets, side = ix.hostileQuery ? ix.sideOf(actor.owner) : undefined;
  // Scale Phase 2, round 2 (exact): nothing of another side within reach this tick: no candidate, so no target (and no
  // sees() call, as before)
  if (side !== undefined && ix.quietAround?.(actor.x, actor.z, range, side)) return null;
  const list = side !== undefined ? ix.hostileQuery(actor.x, actor.z, range, near, side) : ix.query(actor.x, actor.z, range, near);
  const ranks = side !== undefined ? ix.ranks : null;
  for (let i = 0; i < list.length; i++) {
    const v = list[i], rank = ranks ? ranks[i] : i;
    if (!alive(v) || !game.hostile(actor.owner, v.owner)) continue;
    const targetDef = unitOf(v);
    // combined-check2: troops assault-moving into a breached city shot at the standing wall pieces round the gap
    // (they are buildings in range) instead of going through it, while the owner mended the breach behind them. A wall
    // piece is still a target when ordered, and when the ring is closed (then it is the way in).
    if (!targetDef && ACTION_BUILDINGS[v.type]?.wall && v.id !== actor.attack && wallOpen(game, v.site)) continue;
    const armored = targetDef?.move === 'tracked' || targetDef?.move === 'wheeled';
    const counter = targetDef?.air ? weaponVs(def.weapon, targetDef) * .20 : armored && profile?.vsArmor >= 1.1 ? .48 : 0;
    const d = distance(actor, v) + (targetDef ? 0 : .31) - counter - (v.id === actor.target ? .26 : 0) - (v.hp < 20 ? .18 : 0) -
      (focus > 0 && v.maxHp > 0 ? focus * (1 - v.hp / v.maxHp) : 0);
    if (!(d < score || (d === score && rank < bestRank))) continue;
    if (!game.sees(civ, v)) continue;
    const r = attackRange(game, actor, def, v);
    if (!hitChance(game, actor, def.weapon, v, r)) continue;
    score = d; best = v; bestRank = rank;
  }
  return best;
}

// W4 garrison (actionGarrison.js): an occupant never moves, chases or seeks cover. Only the holders of the
// structure's firing slots shoot, from the structure (garrisonRange / sightFrom / GARRISON.fireBonus); an explicit
// attack target is preferred while it is in reach, and hold fire keeps them silent unless ordered.
function garrisonShot(game, u, def, near) {
  if (!def.weapon || u.hp <= 0 || u.readyAt > game.time || (game.tickN + u.id) % 3 !== 0) return;
  if (!firingSlot(game, u)) { u.target = 0; return; }
  const explicit = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
  let target = alive(explicit) && game.sees(game.civs[u.owner], explicit) && hitChance(game, u, def.weapon, explicit, attackRange(game, u, def, explicit)) ? explicit : null;
  if (!target && stanceOf(u) !== 'holdFire') target = acquire(game, u, def, near);
  u.target = target?.id || 0;
  if (target) fire(game, u, def, target);
}

// Aircraft missions, fuel, refuelling, patrol routes and flight paths live in actionAir.js (D).
const aircraftMission = airStep;
// Fixed-wing attack runs (strafing passes, bombing runs) live in actionFlight.js.
const RUN_HOOKS = { fire: (game, u, def, target) => fire(game, u, def, target), damage: (...args) => damageActionTarget(...args) };

// Upgraded city defenses give a headquarters built-in AA (actionAir.cityHasAA): flak airbursts at aircraft.
function cityAntiAir(game, b, near) {
  if ((b.aaReadyAt || 0) > game.time || !cityHasAA(game, b)) return;
  const target = acquire(game, b, CITY_AA, near);
  if (!target || !unitOf(target)?.air) return;
  b.aaReadyAt = game.time + CITY_AA.cooldown;
  b.lastCombat = game.time;
  projectile(game, b, target, CITY_AA.weapon, CITY_AA.attack * 1.65);
}

// Idle infantry beside a friendly trench man it: each squad takes a free firing position along the line
// (spreading out rather than piling onto one spot), so a dug line is held by troops standing in it.
// A squad does this once per halt (`u.manned`, cleared by any new order): squads already in the
// trench, or already placed, never reshuffle along the line.
function manTrenches(game) {
  if (!game.fieldworks?.size || game.tickN % 20 !== 0) return;
  for (const u of game.units.values()) {
    const def = ACTION_UNITS[u.type];
    if (u.manned || u.inside || def.move !== 'infantry' || def.air || u.goal || u.attack || u.mode === 'move' || u.hp <= 0) continue;
    const spot = trenchPosition(game, u, u.owner, .8);
    if (!spot) continue;
    u.manned = true;
    if (trenchPosition(game, u, u.owner, .13)) continue;
    const sn = Math.sin(spot.facing), cs = Math.cos(spot.facing);
    let pick = null;
    for (const shift of [0, .16, -.16, .32, -.32, .48, -.48]) {
      const p = { x: spot.x - cs * shift, z: spot.z + sn * shift };
      const taken = game.movers.query(p.x, p.z, .1, []).some((v) => v.id !== u.id && v.owner === u.owner && ACTION_UNITS[v.type].move === 'infantry');
      if (!taken && game.nav.canStand(p.x, p.z, def)) { pick = p; break; }
    }
    if (!pick || distance(u, pick) < .07) continue;
    const path = budgetRoute(game, u, u, pick, def);
    if (path === DEFERRED) { u.manned = false; continue; }   // Pass 6: asked again on the next trench round
    if (!path) continue;
    u.goal = pick; u.path = path; u.blocked = 0; u.mode = u.mode || 'guard';
  }
}

// ---- Stances and attack-move (workstream C, 2026-11-16) ----
// aggressive: idle units pursue hostiles they can see (leashed to where they stood);
// defensive (default): fire at what comes into range, never pursue; holdFire: never choose targets
// (explicit attack orders and attack-moves still fire). Hold position (`hold` command, `braced`) never moves.
const PURSUIT_LEASH = 4.5;
function nearestHostile(game, u, def, radius) {
  const civ = game.civs[u.owner];
  let best = null, score = Infinity, bestRank = Infinity;
  // Scale Phase 2 (perf, exact): other sides only, ties to the lower rank (see hostileNear)
  const list = hostileNear(game, u, u.x, u.z, radius, HOSTILE_NEAR), ranks = hostileRanks;
  for (let i = 0; i < list.length; i++) {
    const v = list[i], rank = ranks ? ranks[i] : i;
    if (!alive(v) || !game.hostile(u.owner, v.owner) || !game.sees(civ, v) || !weaponVs(def.weapon, unitOf(v) || NOT_AIR)) continue;
    if (def.defensiveOnly && !v.isUnit) continue;
    const d = distance(u, v) + (v.isUnit ? 0 : .6);
    if (d < score || d === score && best && rank < bestRank) { score = d; best = v; bestRank = rank; }
  }
  return best;
}

function stanceStep(game, u, def) {
  if (def.defensiveOnly || u.braced || u.formation && u.goal) return;
  const range = def.range;
  // Attack-move: an enemy seen near the line of advance (but out of range) draws the unit off its path to
  // engage; the original destination resumes afterwards (tacticalResume), as in a normal RTS attack-move.
  if (u.goal && u.mode === 'assault' && !u.tacticalResume && !u.target) {
    const foe = nearestHostile(game, u, def, Math.min(def.vision || 5, range + 2.6));
    if (foe && distance(u, foe) > range * .95) {
      const resume = u.goal, convoy = u.convoy, convoySpeed = u.convoySpeed;
      chase(game, u, foe, range);
      if (u.goal !== resume) {
        u.tacticalResume = { goal: resume }; u.tacticalUntil = game.time + 9;
        u.convoy = convoy; u.convoySpeed = convoySpeed;
      }
    }
    return;
  }
  if (stanceOf(u) !== 'aggressive') { u.pursuit = null; return; }
  if (u.goal && !u.pursuit) return;
  const anchor = u.pursuit || { x: u.x, z: u.z };
  const away = distance(u, anchor);
  const foe = away < PURSUIT_LEASH ? nearestHostile(game, u, def, Math.min(def.vision || 5, 6.5)) : null;
  if (foe && distance(foe, anchor) < PURSUIT_LEASH + range) {
    // (a foe inside a minimum range is not "in reach": chase() backs the unit off to its stand-off distance)
    if (distance(u, foe) <= range * .9 && distance(u, foe) >= (def.minRange || 0) * minRangeMul(u) && game.nav.clearShot(u, foe)) { if (u.goal && u.pursuit) stopUnit(game, u); u.pursuit = anchor; return; }
    u.pursuit = anchor;
    chase(game, u, foe, range);
    return;
  }
  if (!u.pursuit) return;
  if (away < .9) { u.pursuit = null; if (u.goal) stopUnit(game, u); return; }
  if (!u.goal || u.goal.x !== anchor.x || u.goal.z !== anchor.z) {
    const path = budgetRoute(game, u, u, anchor, def);
    if (path === DEFERRED) return;   // Pass 6: asked again on the unit's next stance turn
    if (!path) { u.pursuit = null; return; }
    u.goal = { x: anchor.x, z: anchor.z }; u.path = path; u.blocked = 0; u.mode = 'guard';
  }
}

// A bombardment ordered while a setup weapon (def.setup: mortar, field gun, missile battery) was not yet deployed
// (actionBases useAbility): the unit faces the point and sets up, then fires. A new move order (or any motion) cancels it
// and returns the cooldown.
function pendingBombard(game, u, def) {
  if (!def.setup || !alive(u) || u.grounded || u.inside) { u.bombardAt = null; return; }
  if (u.vx || u.vz || u.goal) { u.bombardAt = null; u.abilityReady = Math.min(u.abilityReady || 0, game.time); return; }
  const p = u.bombardAt;
  u.yaw = Math.atan2(dxBetween(u.x, p.x), p.z - u.z);
  if (!u.deployed) {
    if (!u.setupUntil) u.setupUntil = game.time + def.setup * setupMul(u);   // R49 quick setup
    if (game.time < u.setupUntil) return;
    u.deployed = true; u.setupUntil = 0;
  }
  u.bombardAt = null;
  game.bombard(u, p);
}

export function actionCombat(game) {
  for (const c of game.civs) if (c.id >= 0 && c.id < 256) focusBy[c.id] = c.human || c.horde ? 0 : FOCUS[aiTier(c)] || 0;   // R9: by the Adaptive AI's current tier
  manTrenches(game);
  const near = [];
  game.targets.clear();
  for (const u of game.units.values()) if (!u.inside) game.targets.add(u);   // W4: occupants are not targets
  for (const b of game.buildings.values()) game.targets.add(b);
  behaviourStep(game);   // 2026-12-12: time-sliced posture decisions (behaviour.js), before anyone fires this tick
  const tm = game.tm, t0 = tm ? performance.now() : 0;   // Pass 7 diagnostics: projectile sub-timing for telemetry
  resolveProjectiles(game, near);
  if (tm) tm.span('combat.projectiles', performance.now() - t0);
  if (game.fallout?.size && game.tickN % 10 === 0) falloutStep(game);   // 2026-12-13: strategic fallout, once a second
  for (const u of game.units.values()) {
    const def = ACTION_UNITS[u.type];
    if (u.inside) { garrisonShot(game, u, def, near); continue; }
    if (def.drone) continue;   // 2026-12-23: a repair drone has no weapon, fuel or air mission (repairDrones.js)
    if (def.air && aircraftMission(game, u)) continue;
    if (def.air && attackRuns(game, u, def, RUN_HOOKS, stopUnit)) continue;
    if (def.setup && (u.vx || u.vz) && (u.deployed || u.setupUntil)) { u.deployed = false; u.setupUntil = 0; }
    // a set-up that ran its course while the target slipped out of sight still completes (no endless "setting up")
    else if (def.setup && u.setupUntil && game.time >= u.setupUntil && !u.goal) { u.deployed = true; u.setupUntil = 0; }
    if (u.bombardAt) pendingBombard(game, u, def);
    if (u.packUntil > game.time) continue;   // R30: a launcher packing up (actionOrders.unitMotion) neither fires nor sets up
    if (!def.weapon || u.mode === 'move' || u.grounded || !alive(u) || def.air && u.fuel <= 0) continue;
    if (def.coax || u.mods?.coax) coaxStep(game, u, def.coax ? def : u.mods);   // R49: the carrier's firing ports
    const civ = game.civs[u.owner];
    const explicit = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
    const seen = alive(explicit) && game.sees(civ, explicit);
    // fb/qamove (2026-12-28, an army ordered onto an enemy structure stood still): a structure does not move, so one
    // that was attacked is driven to even while it is out of sight a moment (it is fired on only when seen); a unit out
    // of sight is sought where it was last chased (attackLost)
    const known = seen || alive(explicit) && !explicit.isUnit;
    if (known && !def.defensiveOnly && (game.tickN + u.id) % 9 === 0 && !(def.air && linesUp(u))) {   // fb/heli: a line-up aircraft flies its own approach (actionAir.lineUpStep)
      const r = attackRange(game, u, def, explicit);
      if (!seen || !hitChance(game, u, def.weapon, explicit, r)) {
        // Pass 6: a chase deferred by the routing budget is asked again on the unit's next turn (u.chase left as it was)
        // fb/qamove: a member still queued for its group approach (attackOrder) waits for that route
        if (!u.groupJob && (!u.goal || !u.chase || distance(u.chase, explicit) > 1.6) && chase(game, u, explicit, r) !== DEFERRED) u.chase = { x: explicit.x, z: explicit.z };
      } else if (u.goal && !def.air && !u.tacticalResume) stopUnit(game, u);
    } else if (u.attack && (!explicit || explicit.hp <= 0)) {
      // fb/qamove: a member of a group approach (u.chase.approach) marches on into the target's ground, attack-moving
      if (u.chase?.approach && u.goal) u.attack = null; else { u.attack = null; stopUnit(game, u, true); }
    } else if (explicit && !seen && (game.tickN + u.id) % 9 === 0) attackLost(game, u, def);
    if (!def.air && !u.attack && (game.tickN + u.id) % 9 === 4) stanceStep(game, u, def);
    if (u.readyAt > game.time || (game.tickN + u.id) % 3 !== 0) continue;
    let target = seen && hitChance(game, u, def.weapon, explicit, attackRange(game, u, def, explicit)) ? explicit : null;
    // hold fire: no self-chosen targets, except while carrying out an attack-move
    if (!target && (stanceOf(u) !== 'holdFire' || u.goal && u.mode === 'assault')) target = acquire(game, u, def, near);
    u.target = target?.id || 0;
    if (target) {
      // behaviour: infantry and guns turn bodily; a turreted vehicle keeps its hull angled and lets the turret traverse
      if (!u.goal && !def.air) { if (def.move === 'infantry') u.yaw = Math.atan2(dxBetween(u.x, target.x), target.z - u.z); else if (faceTarget(game, u, def, target) === false) continue; }
      if (def.air && linesUp(u) && !lineUpFire(u, target)) continue;   // fb/heli: an attack helicopter fires only with its nose on the target
      // Mortars and towed guns halt (unitMotion holds them while a target is in range), set up, then fire.
      if (def.setup && !u.deployed) {
        if (!u.setupUntil) u.setupUntil = game.time + def.setup * setupMul(u);   // R49 quick setup
        if (game.time < u.setupUntil || u.vx || u.vz) continue;
        u.deployed = true; u.setupUntil = 0;
      }
      fire(game, u, def, target);
      if ((game.tickN + u.id) % 9 === 0) seekCover(game, u, target);
    }
  }
  for (const b of game.buildings.values()) {
    const def = structureDef(b);   // a perimeter turret on a path fights with its path's weapon (BASE_MENU_REWORK.md)
    if (b.type === 'town' && b.done && (game.tickN + b.id) % 6 === 3) cityAntiAir(game, b, near);
    // a structure mid-burst (def.burst, the bunker) is polled every 2 ticks (R24, was 3) and keeps its target while it stays valid
    const bursting = def.burst && b.burstLeft > 0;
    // R24: a bunker still in its short rest keeps the fast poll, so the next stream starts on time (cycle ~2.8 s, not 3.4)
    const streaming = bursting || def.burst && game.time - b.lastCombat < def.burst.rest + .3;
    if (!b.done || !def.attack || b.readyAt > game.time || (game.tickN + b.id) % (streaming ? 2 : 6) !== 0) continue;
    let target = null;
    if (bursting) {
      const held = game.units.get(b.burstTarget) || game.buildings.get(b.burstTarget);
      if (alive(held) && !held.inside && game.hostile(b.owner, held.owner) && game.sees(game.civs[b.owner], held) && hitChance(game, b, def.weapon, held, attackRange(game, b, def, held))) target = held;
    }
    target ||= acquire(game, b, def, near);
    if (target) fire(game, b, def, target);
    else if (bursting) { b.burstLeft = 0; b.burstTarget = 0; }
  }
}

export function canEngage(unit, target) {
  const def = ACTION_UNITS[unit.type];
  if (def.defensiveOnly && (!target.isUnit || distance(unit, target) > def.range + .4)) return false;
  return !!def.weapon && !!weaponVs(def.weapon, unitOf(target) || NOT_AIR);
}

