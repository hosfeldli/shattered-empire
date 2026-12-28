// Per-building upgrades (2026-11-20, docs/gameplay-overhaul/BASE_MENU_REWORK.md, Ticket 3; R49 2026-12-18,
// docs/balance/UPGRADES.md: four lines per unit).
//
// Commands: unitUpgrade { id, unit, line } (line 0-3 of a unit, next level, at the building that trains it; the base's
// engineers at its headquarters), centreTurret { site }, perimeterUpgrade { id, path? } (a perimeter turret: choose its
// path, then deepen it). One research project per building at a time (b.upg = { kind, key, level, left, total, line }),
// alongside its production and its b.project. Everything is deterministic: no RNG, ordered scans only.
//
// Units carry what their building gave them: u.src (the building id) and u.mods (the merged mechanics of the four lines
// at their levels, and the kit bits the client draws: unit record extra[7]). A completed level restamps the living units
// that building made. The mechanics hook into combat (actionCombat: fireMul, afterFire, incoming, blastRadius, salvoExtra,
// rofMul, suppressMul, afterHit, the range bonus, coax and ATGM secondaries), sight (actionGame.sees / revealSource:
// camouflage and detection), movement (speedMul: terrain, sprint), squads (actionUpgrades crew),
// aircraft fuel (actionAir.maxFuel) and this module's upgradeStep (passives and the scanning secondaries).
import { droneTeamStep } from './repairDrones.js';
import { ACTION_BUILDINGS, ACTION_UNITS, BUILDING_LEVEL, CENTRE_TURRET, PERIMETER_COST, PERIMETER_LEVEL_GAIN, PERIMETER_PATHS, PERIMETER_TIME,
  TIERS, trainsAt } from './actionDefinitions.js';
import { KIT, KIT_FLAME_SHIFT, KIT_TIER_SHIFT, MECH } from './baseMenuDefs.js';
import { WEAPONS, WEAPON_KEYS } from './weapons.js';
import { distance, tileAt, wrapX } from './actionNavigation.js';
import { emit } from './combat.js';
import { addSmoke } from './battlefield.js';
import { disk } from './hex.js';
import { headquarters, setLevel } from './actionBases.js';
import { damageActionTarget, fireAtgm } from './actionCombat.js';
import { flameCone, setAlight } from './flames.js';
import { menOf } from './actionUpgrades.js';
import { unitHp } from './matchRules.js';   // Ticket 4: the match's unit health multiplier
import { T } from './constants.js';
import { researchFactor } from './ruinPerks.js';   // fb/ruinperks

const VID = Object.fromEntries(WEAPON_KEYS.map((key, index) => [key, index]));
const RES = ['materials', 'energy'];
const canPay = (civ, cost) => RES.every((k) => civ.res[k] >= (cost[k] || 0));
const pay = (civ, cost) => { for (const k of RES) civ.res[k] -= cost[k] || 0; };
const funds = { error: 'Insufficient materials or energy.', code: 'funds' };
const AT = new Set([...MECH.AT_WEAPONS, 'atgun']), AA = new Set(MECH.AA_WEAPONS);
const SMALL = new Set(['carbine', 'rifle', 'smg_team', 'mg', 'mg_light', 'pistol', 'coax']);
const ROCKET = new Set(['rockets', 'atgun', 'missile', 'drone_strike', 'warhead']);   // what slat and spaced armour stop
const DRONES = new Set(['oneway_drone', 'recon_drone']);
const unitDef = (o) => o?.isUnit ? ACTION_UNITS[o.type] : null;
const armoured = (v) => { const d = unitDef(v); return d ? !d.air && (d.move === 'tracked' || d.move === 'wheeled') : ACTION_BUILDINGS[v?.type]?.armor === 'fortified'; };
const ROMAN = ['', 'I', 'II', 'III'];

function begin(b, kind, key, level, time, line = 0) { b.upg = { kind, key, level, left: time, total: time, line }; }
const busy = (b) => b.upg ? { error: 'This building is already researching an upgrade.', code: 'busy' } : null;

/** The four line levels of `unit` at building b (an older save's single number is line 0 at that level). */
export function ugOf(b, unit) {
  const v = b?.ug?.[unit];
  if (Array.isArray(v)) return v;
  return [v | 0, 0, 0, 0];
}
/** The level of line `line` of `unit` at building b. */
export const ugLevel = (b, unit, line) => ugOf(b, unit)[line] | 0;

// ---- commands --------------------------------------------------------------------------------------------------

/**
 * Command unitUpgrade { id, unit, line }: the next level of line `line` (0-3) of `unit` at building `id`: a building that
 * trains the unit, or a headquarters for its base's engineers.
 */
export function unitUpgrade(game, civ, id, unit, line = 0) {
  const b = game.buildings.get(id), d = Object.hasOwn(ACTION_UNITS, unit) ? ACTION_UNITS[unit] : null;
  if (b?.owner !== civ.id || !b.done) return { error: 'Select one of your operational buildings.' };
  const k = Number.isInteger(line) ? line : Number.parseInt(line, 10) || 0;
  const spec = d?.upgrades?.[k];
  const engineers = unit === 'engineer' && b.type === 'town';
  if (!spec || !engineers && !ACTION_BUILDINGS[b.type]?.trains?.includes(unit)) return { error: 'This building has no such upgrade for that unit.', code: 'unit' };
  if (!engineers && !trainsAt(b, unit)) return { error: `Requires outpost tier ${ACTION_BUILDINGS[b.type].trainsAt[unit]}.`, code: 'tier' };
  const level = ugLevel(b, unit, k) + 1;
  if (level > 3) return { error: `${spec.name} is fully upgraded here.`, code: 'max' };
  const era = Math.max(level, d.tier);
  if (civ.age + 1 < era) return { error: `${spec.name} ${ROMAN[level]} requires Era ${TIERS[era - 1].label}.`, code: 'era' };
  if (engineers && (game.siteById.get(b.site)?.tier || 1) < level) return { error: `${spec.name} ${ROMAN[level]} requires a Tier ${TIERS[level - 1].label} base.`, code: 'tier' };
  const tier = spec.tiers[level - 1];
  if (busy(b)) return busy(b);
  if (!canPay(civ, tier.cost)) return funds;
  pay(civ, tier.cost);
  begin(b, 'unit', unit, level, tier.time * researchFactor(game, civ.id), k);   // fb/ruinperks: a research complex held
  return { reply: { t: 'ack', upgrade: { unit, line: k, tier: level } } };
}

/** Command engineerUpgrade { site } (R49: the engineers' first line at the base's headquarters; kept for old clients). */
export function engineerUpgrade(game, civ, site) {
  const hq = headquarters(game, site);
  if (!site?.slots || site.owner !== civ.id || !hq?.done) return { error: 'Select an operational headquarters.' };
  return unitUpgrade(game, civ, hq.id, 'engineer', 0);
}

/** Command centreTurret { site }: the headquarters' centre turret, next level (level n needs base tier n). */
export function centreTurret(game, civ, site) {
  const hq = headquarters(game, site);
  if (!site?.slots || site.owner !== civ.id || !hq?.done) return { error: 'Select an operational headquarters.' };
  const level = (hq.gun || 0) + 1, spec = CENTRE_TURRET.levels[level - 1];
  if (!spec) return { error: 'The centre turret is fully upgraded.', code: 'max' };
  if ((site.tier || 1) < level) return { error: `${spec.name} requires a Tier ${TIERS[level - 1].label} base.`, code: 'tier' };
  if (busy(hq)) return busy(hq);
  if (!canPay(civ, spec.cost)) return funds;
  pay(civ, spec.cost);
  begin(hq, 'gun', 'gun', level, spec.time * researchFactor(game, civ.id));
  return { reply: { t: 'ack', upgrade: { gun: level } } };
}

/** Command perimeterUpgrade { id, path? }: a perimeter turret chooses its path (level 1), then deepens it (level n needs era n). */
export function perimeterUpgrade(game, civ, id, path) {
  const b = game.buildings.get(id);
  if (b?.owner !== civ.id || !b.done || b.type !== 'city_turret' || !b.perimeterSlot) return { error: 'Select one of your perimeter turrets.' };
  if (!b.path && !Object.hasOwn(PERIMETER_PATHS, path || '')) return { error: 'Choose a path: anti-air, anti-infantry or anti-vehicle.', code: 'path' };
  if (b.path && path && path !== b.path) return { error: `This turret is on the ${PERIMETER_PATHS[b.path].name} path.`, code: 'path' };
  const level = b.path ? (b.level || 1) + 1 : 1;
  if (level > 3) return { error: 'This turret is fully upgraded.', code: 'max' };
  if (civ.age + 1 < level) return { error: `Level ${level} requires Era ${TIERS[level - 1].label}.`, code: 'era' };
  if (b.project) return { error: 'This turret already has a project underway.', code: 'busy' };
  if (busy(b)) return busy(b);
  const cost = PERIMETER_COST[level - 1];
  if (!canPay(civ, cost)) return funds;
  pay(civ, cost);
  begin(b, 'path', b.path || path, level, PERIMETER_TIME[level - 1] * researchFactor(game, civ.id));
  return { reply: { t: 'ack', upgrade: { path: b.path || path, level } } };
}

/** Advances a building's research (productionStep, every 3 ticks). */
export function researchStep(game, civ, b, dt) {
  const r = b.upg;
  if (!r) return;
  r.left = Math.max(0, r.left - dt);
  if (r.left > 1e-4) return;
  b.upg = null;
  if (r.kind === 'unit') {
    const levels = [...ugOf(b, r.key)];
    levels[r.line | 0] = Math.max(levels[r.line | 0] | 0, r.level);
    (b.ug ??= {})[r.key] = levels;
    if (r.key === 'engineer') {
      const site = game.siteById.get(b.site);
      if (site) site.engLevel = Math.max(...levels);   // the panel's caption (engineerWire)
      for (const u of game.units.values()) if (u.auto && u.home === b.site && u.owner === b.owner) stampEngineer(game, u, site);
    } else for (const u of game.units.values()) if (u.src === b.id && u.type === r.key && u.owner === b.owner && u.hp > 0) stampUnit(game, u, b);   // fb/readable: not a unit that changed hands
    const spec = ACTION_UNITS[r.key].upgrades[r.line | 0];
    game.notify(civ.id, `${ACTION_UNITS[r.key].name}: ${spec.name} ${ROMAN[r.level]} ready at the ${ACTION_BUILDINGS[b.type].name}.`, { kind: 'tech', tile: b.tile });
  } else if (r.kind === 'engineer') {   // a research started before R49 (an older save)
    (b.ug ??= {}).engineer = [Math.max(ugLevel(b, 'engineer', 0), r.level), ...ugOf(b, 'engineer').slice(1)];
    const site = game.siteById.get(b.site);
    for (const u of game.units.values()) if (u.auto && u.home === b.site && u.owner === b.owner) stampEngineer(game, u, site);
  } else if (r.kind === 'gun') {
    b.gun = r.level;
    game.notify(civ.id, `Centre turret: ${CENTRE_TURRET.levels[r.level - 1].name}.`, { kind: 'tech', tile: b.tile });
  } else if (r.kind === 'path') {
    b.path = r.key;
    if (r.level > 1) setLevel(b, r.level);
    game.territoryDirty = true;
    game.notify(civ.id, `Perimeter turret: ${PERIMETER_PATHS[r.key].name} ${r.level} (${PERIMETER_PATHS[r.key].levels[r.level - 1]}).`, { kind: 'building', tile: b.tile });
  }
}

// ---- unit stamps -----------------------------------------------------------------------------------------------

// how two lines' values for one key combine (a unit's lines are designed with distinct keys; this keeps a clash sane)
const MUL = new Set(['rof', 'hp', 'speed', 'fuel', 'setup', 'minRange', 'supp', 'suppOut', 'blast', 'build', 'trench', 'fieldBuild']);
const ADD = new Set(['range', 'vision', 'extra']);
const FACTORS = new Set(['res', 'vs', 'terr']);
const SKIP = new Set(['tier', 'cost', 'time', 'd']);

/**
 * The merged mechanics of a unit's four lines at `levels` (null when none is bought): every level's keys (MUL multiply,
 * ADD add, res/vs/terr multiply per class, secondaries and passives as given, the rest the larger), and the kit word:
 * the lines' kit bits, bits 24-25 the highest level, bits 2-3 the squad's flame troopers.
 */
export function lineMods(d, levels) {
  if (!d?.upgrades || !levels) return null;
  let mods = null, top = 0, flame = 0;
  for (let i = 0; i < d.upgrades.length; i++) {
    const lv = Math.min(3, levels[i] | 0);
    if (!lv) continue;
    const line = d.upgrades[i], spec = line.tiers[lv - 1];
    mods ??= { kit: 0, tier: 0 };
    top = Math.max(top, lv);
    mods.kit |= line.kit;
    for (const k in spec) {
      if (SKIP.has(k)) continue;
      const v = spec[k], had = mods[k];
      if (FACTORS.has(k)) { const o = mods[k] = { ...(had || {}) }; for (const c in v) o[c] = (o[c] ?? 1) * v[c]; }
      else if (typeof v === 'object') mods[k] = { ...v };
      else if (had === undefined) mods[k] = v;
      else if (MUL.has(k)) mods[k] = had * v;
      else if (ADD.has(k)) mods[k] = had + v;
      else if (k === 'crew') mods[k] = Math.min(had, v);
      else mods[k] = Math.max(had, v);
    }
    if (spec.flame && line.kit & KIT.flame) flame = Math.min(3, spec.flame.men);
  }
  if (!mods) return null;
  mods.tier = top;
  mods.kit |= top << KIT_TIER_SHIFT | flame << KIT_FLAME_SHIFT;
  return mods;
}

/** Sets a unit's mods and rescales its health to the new maximum (base hp x mods.hp), keeping its health fraction. */
export function setMods(u, mods) {
  const d = ACTION_UNITS[u.type];
  // Scale Phase 3 (server, perf): cleared to undefined, not deleted (a delete drops the unit off the shared hidden class,
  // unitShape.js); reads, saves and stateHash see the same as an absent field
  if (mods) u.mods = mods; else u.mods = undefined;
  const max = unitHp(d) * (mods?.hp || 1);   // Ticket 4: the match's unit health multiplier (matchRules.js)
  if (u.maxHp > 0 && Math.abs(max - u.maxHp) > 1e-6) {
    u.hp = u.hp > 0 ? Math.max(1e-3, Math.round(u.hp / u.maxHp * max * 1000) / 1000) : 0;
    u.maxHp = max;
  }
}

/** Veterancy rank a production building's level gives the units it trains (BUILDING_LEVEL.rank). */
export const levelRank = (b) => ACTION_BUILDINGS[b?.type]?.levels?.effect === 'production' ? BUILDING_LEVEL.rank[Math.max(0, Math.min(2, (b.level || 1) - 1))] : 0;

/** A unit that left building b: its source, its lines' mods and the building's veterancy. */
export function stampUnit(game, u, b) {
  const d = ACTION_UNITS[u.type];
  u.src = b.id;
  setMods(u, d?.upgrades ? lineMods(d, ugOf(b, u.type)) : null);
  const rank = levelRank(b);
  if (rank) u.kills = Math.max(u.kills || 0, rank * 4);
}

/** A production building reached a new level: the living units it made gain its veterancy. */
export function promoteUnits(game, b) {
  const rank = levelRank(b);
  if (!rank) return;
  for (const u of game.units.values()) if (u.src === b.id && u.owner === b.owner && u.hp > 0) u.kills = Math.max(u.kills || 0, rank * 4);
}

/** A base engineer: the engineer lines bought at its base's headquarters (an outpost engineer: none). */
export function stampEngineer(game, u, site) {
  const hq = site?.slots ? headquarters(game, site) : null;
  setMods(u, hq ? lineMods(ACTION_UNITS.engineer, ugOf(hq, 'engineer')) : null);
}

/** The kit bits of a unit for the client (unit record extra[7]). */
export const kitBits = (u) => u.mods?.kit || 0;

// ---- mechanics: structures --------------------------------------------------------------------------------------

let PATH_DEFS = null;   // built on first use (module cycles: the definitions may not be evaluated yet at import)
/** The combat definition of a structure: a perimeter turret on a path fights with its path's weapon. */
export function structureDef(b) {
  if (!b.path) return ACTION_BUILDINGS[b.type];
  if (!PATH_DEFS) {
    PATH_DEFS = {};
    for (const [key, p] of Object.entries(PERIMETER_PATHS)) PATH_DEFS[key] = { ...ACTION_BUILDINGS.city_turret, weapon: p.weapon, attack: p.attack, range: p.range, vision: p.vision, path: key };
  }
  return PATH_DEFS[b.path] || ACTION_BUILDINGS[b.type];
}

/** Extra range of a structure from its upgrades: the searchlight (anti-infantry 3), the heavy centre gun (3). */
export function structureReach(b) {
  if (b.path === 'ai' && (b.level || 1) >= 3) return .6;
  if (b.type === 'town' && (b.gun || 0) >= 3) return .8;
  return 0;
}

/** True when a base has its anti-aircraft umbrella: an anti-air perimeter turret at level 2+, or the centre turret's airburst fuze
 *  (fb/allybuild: or a finished AA Battery of its owner or a teammate beside it, coversBase). */
export function baseAirCover(game, site, hq = headquarters(game, site)) {
  if (!site) return false;
  if ((hq?.gun || 0) >= 2) return true;
  for (const o of game.buildings.values()) {
    if (o.site === site.id && o.perimeterSlot && o.done && o.path === 'aa' && (o.level || 1) >= 2 && o.owner === site.owner) return true;
    if (coversBase(game, o, site)) return true;
  }
  return false;
}

/**
 * fb/allybuild (2026-12-28; the user: a teammate's defences "should count towards your cover"): a finished AA Battery of the
 * base's owner or of a teammate (never the Blight's) within BASE_AA_REACH of the base centre (its wall line stands 3-3.6 out),
 * gives the base its anti-aircraft umbrella like an anti-air perimeter turret.
 */
export const BASE_AA_REACH = 6;
export const coversBase = (game, o, site) => o.type === 'aa_battery' && o.done && o.hp > 0 && site.owner >= 0 && o.owner >= 0
  && game.allied(o.owner, site.owner) && !game.civs[o.owner]?.horde && distance(o, site) < BASE_AA_REACH;

// ---- mechanics: combat hooks (actionCombat) ----------------------------------------------------------------------

function lob(game, shooter, target, weapon, damage, radius, flag, extra = {}) {
  const w = WEAPONS[weapon], t = tileAt(target.x, target.z);
  if (t < 0) return;
  const flight = (w.flight || .7) * .55 + Math.min(.5, distance(shooter, target) * .04);
  const id = game.id_();
  // flares: a SAM fired at an aircraft whose flares are ready is decoyed at launch (launchDecoy) and flies onto the flares
  const decoy = extra.air ? launchDecoy(game, target, weapon, shooter) : null;
  const aim = decoy || target;
  game.projectiles.set(id, { id, owner: shooter.owner, shooter: shooter.id, from: shooter.tile, ax: shooter.x, az: shooter.z, to: t,
    x: aim.x, z: aim.z, weapon, damage, radius, arrive: game.time + flight, target: radius ? 0 : target.id || 0, air: false, small: true, ...extra,
    ...(decoy ? { decoy: 1 } : {}) });
  emit(game, { k: 'launch', a: shooter.tile, b: t, s: shooter.id, t: target.id || 0, w: VID[weapon], f: flight,
    ax: shooter.x, az: shooter.z, bx: aim.x, bz: aim.z, [flag]: 1, dc: decoy ? 1 : undefined });
}

/** The shooter of a hit: the unit or building behind a projectile's source record (or the source itself). */
const shooterOf = (game, source) => source ? game.units.get(source.id) || game.buildings.get(source.id) || null : null;

/**
 * Damage multiplier on a main-weapon shot: an ambush from camouflage, the ammunition types (vs), the heavy centre gun
 * against vehicles, the anti-vehicle turret's sabot. (flame2 2026-12-20: the Flamethrowers line no longer takes men off
 * the rifles: the flame troopers carry a rifle as well and fire the flamer as an extra weapon, afterFire.)
 */
export function fireMul(game, actor, target) {
  let f = 1;
  const m = actor.mods;
  if (m) {
    if (m.camo?.ambush && actor.hiddenAt && game.time - actor.hiddenAt < 60) f *= m.camo.ambush;
    if (m.vs) {
      const td = unitDef(target), vs = m.vs;
      if (!td) f *= vs.bldg || 1;
      else if (td.air) f *= (DRONES.has(target.type) && vs.drone || 1) * (vs.air || 1);
      else if (td.move === 'infantry') f *= vs.inf || 1;
      else if (armoured(target)) f *= vs.armour || 1;
    }
  }
  if (actor.type === 'town' && (actor.gun || 0) >= 3 && unitDef(target) && !unitDef(target).air && unitDef(target).move !== 'infantry') f *= 1.4;
  if (actor.path === 'av' && (actor.level || 1) >= 2 && armoured(target)) f *= 1.15;
  actor.hiddenAt = 0;   // firing gives the position away
  actor.stillAt = game.time;
  return f;
}

/** Fire-rate multiplier (cooldown x): the unit's own lines, and an ammunition resupply nearby (no line grants one since the support truck left, 2026-12-23). */
export function rofMul(actor, game = null) {
  let f = actor.mods?.rof || 1;
  if (game && actor.resupUntil > game.time) f *= actor.resupRof || 1;
  return f;
}
/** Extra projectiles per attack (salvo, bomb bay, munitions lines). */
export const salvoExtra = (actor) => actor.mods?.extra | 0;
/** A projectile's blast radius with the blast lines (and an HE shell for a gun that has none). */
export function blastRadius(actor, weapon, radius) {
  const m = actor.mods;
  if (!m || !m.blast && !m.shell) return radius;
  let base = radius ?? (WEAPONS[weapon]?.blast ? WEAPONS[weapon].blast * .92 : 0);
  if (!base && m.shell) base = m.shell;
  return base ? base * (m.blast || 1) : radius;
}
/** Extra weapon reach from the unit's lines (actionCombat attackRange / acquire). */
export const rangeBonus = (actor) => actor.mods?.range || 0;
/** Set-up time multiplier (quick setup lines). */
export const setupMul = (u) => u.mods?.setup || 1;
/** Dead-zone multiplier (the missile battery's precision guidance). */
export const minRangeMul = (u) => u.mods?.minRange || 1;
/** Endurance multiplier (drop tanks, fuel cells; actionAir.maxFuel). */
export const fuelMul = (u) => u.mods?.fuel || 1;

const AV_MISSILE = { atgm: { damage: 70, cooldown: 9, range: 4.4 } };   // reach 4.4: past the anti-vehicle cannon (4.0)
const FLAMER_PER_MAN = 16 * 1.65 / 6;   // the old Flame Squad's volley (atk 16, six men) per flame trooper
const GRENADE_SPREAD = [[0, 0], [.22, .12], [-.2, .16]];

/**
 * After a unit or structure fired its main weapon: the squad's flame troopers, grenades and demolition charges, an
 * ATGM from a line, the railgun's over-penetration, and the structures' secondaries.
 */
export function afterFire(game, actor, def, target) {
  const m = actor.mods, tu = unitDef(target);
  if (tu?.air) return;
  const range = distance(actor, target);
  if (m && actor.isUnit) {
    if (m.flame && (actor.flameReady || 0) <= game.time && range <= m.flame.reach + .15) flameVolley(game, actor, def, target, m.flame);
    const g = m.grenade;
    if (g && (actor.grenadeReady || 0) <= game.time && range <= g.reach && (tu ? tu.move === 'infantry' : g.cover)) {
      actor.grenadeReady = game.time + g.cooldown;
      for (let k = 0; k < g.n; k++) {
        const o = GRENADE_SPREAD[k % 3];
        lob(game, actor, k ? { x: target.x + o[0], z: target.z + o[1], id: 0 } : target, 'mortar', g.damage, g.radius, 'gr', { kit: 'grenade' });
      }
    }
    const c = m.charge;
    if (c && (actor.rocketReady || 0) <= game.time && range <= c.reach && (!tu || c.armour && armoured(target))) {
      actor.rocketReady = game.time + c.cooldown;
      lob(game, actor, target, 'atgun', c.damage, 0, 'ch', { kit: 'charge' });
    }
    if (m.atgm && !def.atgm) fireAtgm(game, actor, m, target);
    if (m.pierce) pierce(game, actor, def, target, m.pierce);
  }
  if (!actor.isUnit) {
    if (actor.type === 'town' && (actor.gun || 0) >= 1 && (actor.grenadeReady || 0) <= game.time && tu?.move === 'infantry') {
      actor.grenadeReady = game.time + 4;
      lob(game, actor, target, 'mortar', 16 + 6 * (actor.gun - 1), .5, 'gr', { kit: 'grenade' });
    }
    if (actor.path === 'ai') turretFlame(game, actor, target, range);   // fb/turrets: the flamethrower path (was the grenade launcher)
    if (actor.path === 'av' && (actor.level || 1) >= 3) fireAtgm(game, actor, AV_MISSILE, target);
  }
}

/**
 * R47: the squad's flame troopers fire the flamer (weapons.js 'flamer', flames.js cone and burning ground) on their own
 * cooldown: one volley per trooper still standing (the first men to fall are riflemen). Event: an ordinary 'fire' with
 * w = the flamer, from the squad. flame2 (2026-12-20): an extra weapon: the whole squad's rifle volley is unchanged
 * (fireMul no longer scales it down), the troopers keep their rifles and use the flamer when a target is in reach.
 */
function flameVolley(game, actor, def, target, f) {
  const alive = Math.min(f.men, menOf(actor));
  if (alive <= 0) return;
  const w = WEAPONS.flamer;
  actor.flameReady = game.time + w.cooldown * rofMul(actor, game);
  const damage = FLAMER_PER_MAN * alive;
  emit(game, { k: 'fire', a: actor.tile, b: target.tile, ax: actor.x, az: actor.z, bx: target.x, bz: target.z, s: actor.id, t: target.id, w: VID.flamer, fl: alive });
  damageActionTarget(game, target, actor, damage, 'flamer');
  flameCone(game, actor, { weapon: 'flamer', range: f.reach, burn: f.burn }, target, damage, damageActionTarget);
}

/**
 * fb/turrets: a flamethrower turret's flame projector (PERIMETER_PATHS.ai.flame by level) on its own cooldown, at a ground
 * target inside its reach: the burst on the target, the cone (flames.flameCone: others in it, burning ground from level 2)
 * and the burn on infantry (flames.setAlight). Event: an ordinary 'fire' with w = the flamer from the turret (the client
 * draws the jet from the head's nozzle). Damage grows with the turret's level like its main weapon (PERIMETER_LEVEL_GAIN).
 */
function turretFlame(game, actor, target, range) {
  const level = Math.max(1, Math.min(3, actor.level || 1)), f = PERIMETER_PATHS.ai.flame[level - 1];
  if ((actor.grenadeReady || 0) > game.time || range > f.reach + .15 || !actor.done) return;
  actor.grenadeReady = game.time + f.cooldown;   // (the grenade launcher's cooldown field, now the flame's)
  const damage = f.damage * (1 + PERIMETER_LEVEL_GAIN.attack * (level - 1));
  emit(game, { k: 'fire', a: actor.tile, b: target.tile, ax: actor.x, az: actor.z, bx: target.x, bz: target.z, s: actor.id, t: target.id, w: VID.flamer, fl: 1 });
  damageActionTarget(game, target, actor, damage, 'flamer');
  setAlight(game, target, actor, f.burn.dps, f.burn.s);
  flameCone(game, actor, { weapon: 'flamer', range: f.reach, dot: f.burn, scorch: f.scorch }, target, damage, damageActionTarget);
}

const PIERCE_NEAR = [];
/** The railgun slug goes on through its target: the nearest hostile ground unit just behind it takes a share. */
function pierce(game, actor, def, target, share) {
  const dx = target.x - actor.x, dz = target.z - actor.z, len = Math.hypot(dx, dz) || 1;
  const bx = target.x + dx / len * .55, bz = target.z + dz / len * .55;
  let pick = null, best = Infinity;
  for (const v of game.targets.query(bx, bz, .5, PIERCE_NEAR)) {
    if (v === target || v.hp <= 0 || v.inside || !v.isUnit || ACTION_UNITS[v.type]?.air || !game.hostile(actor.owner, v.owner)) continue;
    const r = Math.hypot(v.x - bx, v.z - bz);
    if (r < best) { best = r; pick = v; }
  }
  if (pick) damageActionTarget(game, pick, actor, (def.atk ?? 0) * 1.65 * share, def.weapon);
}

/** Suppression multiplier on a squad hit: its own steadiness and foxholes, and the shooter's pinning line. */
export function suppressMul(game, target, source) {
  const m = target.mods;
  let f = m?.supp || 1;
  if (m?.dig && dug(game, target)) f *= m.dig.supp;
  const shooter = source?.id ? game.units.get(source.id) : null;
  if (shooter?.mods?.suppOut) f *= shooter.mods.suppOut;
  return f;
}

/** True while a unit with entrenching tools has held still long enough to be dug in. */
export function dug(game, u) {
  const g = u.mods?.dig;
  return !!g && !u.goal && !u.vx && !u.vz && u.haltAt != null && game.time - u.haltAt >= g.delay;
}

/**
 * Damage multiplier on an incoming hit (after the weapon's own multipliers): armour against a weapon class (res), the
 * foxholes of a dug-in squad, reactive armour or active protection against the next anti-armour hit (not against a
 * tandem warhead or sabot), flares against the next anti-aircraft hit. 0: no damage.
 */
export function incoming(game, target, source, weapon, blast = 0) {
  const m = target.mods;
  if (!m) return 1;
  const w = WEAPONS[weapon];
  const isBlast = blast > 0 || !!w?.arc || (w?.blast || 0) > 0;
  const isAir = AA.has(weapon) || !!w?.targets?.includes('air');
  let f = 1;
  if (m.res) {
    const r = m.res;
    if (r.small && SMALL.has(weapon)) f *= r.small;
    if (r.at && AT.has(weapon)) f *= r.at;
    if (r.rocket && ROCKET.has(weapon)) f *= r.rocket;
    if (r.blast && isBlast) f *= r.blast;
    if (r.air && isAir) f *= r.air;
    if (r.flame && (w?.flame || weapon?.startsWith?.('flame'))) f *= r.flame;
  }
  if (m.dig && dug(game, target)) f *= isBlast ? m.dig.blast : SMALL.has(weapon) ? m.dig.small : 1;
  if (m.reactive && AT.has(weapon) && (target.reactiveReady || 0) <= game.time) {
    const by = shooterOf(game, source);
    if (by?.mods?.tandem || by?.path === 'av' && (by.level || 1) >= 2) return f;   // tandem warheads and sabot defeat the tiles
    target.reactiveReady = game.time + m.reactive.cooldown;
    emit(game, { k: 'hit', a: source?.tile ?? target.tile, b: target.tile, s: source?.id || 0, t: target.id, w: VID[weapon], d: 0, bx: target.x, bz: target.z, ar: 1 });
    return f * (1 - m.reactive.cut);
  }
  if (m.flares && isAir && (target.flareReady || 0) <= game.time) {
    target.flareReady = game.time + m.flares.cooldown;
    flareEvent(game, target, source, 'hit');
    return 0;
  }
  return f;
}

// ---- flares (fb/flares 2026-12-21, user: "make flares visually appear when used") ---------------------------------------
// The Flares line decoys one anti-aircraft hit per cooldown (incoming, above). A guided anti-aircraft missile (weapon 'aam':
// the fighter jet's missiles and the SAM launcher) is answered when it is LAUNCHED instead: the aircraft fires its flares at
// the launch warning, spending the same charge, and the missile is pulled off onto them (projectile.decoy: it bursts among
// the flares at its arrival time and deals nothing). Same charges and cooldowns as before; only the moment a charge is spent
// against a missile moves from its arrival to its launch (0.3-1 s earlier). Deterministic (no rng).
/** How far behind the aircraft (map units) a decoyed missile bursts among the flares. */
export const FLARE_DECOY = { back: .55 };

/** The 'flare' event: a salvo of decoy flares from aircraft u. o: 'hit' (an incoming hit decoyed) or 'launch' (a missile
 *  launch answered); s: the shooter it answers (0: unknown); y: altitude; h: heading (rad, forward = (sin h, cos h)). */
function flareEvent(game, u, source, why) {
  emit(game, { k: 'flare', a: u.tile, b: u.tile, s: source?.id || 0, t: u.id, bx: u.x, bz: u.z,
    y: Math.round((u.altitude || 0) * 100) / 100, h: Math.round((u.yaw || 0) * 1000) / 1000, o: why });
}

/**
 * A guided anti-aircraft missile was just launched at `target`: when the aircraft carries flares that are ready, they fire
 * now (the charge is spent) and the missile is decoyed. Returns the point behind the aircraft where the missile will burst
 * among the flares, or null (not decoyed).
 */
export function launchDecoy(game, target, weapon, shooter) {
  const m = target?.mods;
  if (!m?.flares || !target.isUnit || !ACTION_UNITS[target.type]?.air || target.grounded) return null;
  if (!AA.has(weapon) || !WEAPONS[weapon]?.guided || (target.flareReady || 0) > game.time) return null;
  target.flareReady = game.time + m.flares.cooldown;
  flareEvent(game, target, shooter, 'launch');
  const yaw = target.yaw || 0;
  return { x: Math.round(wrapX(target.x - Math.sin(yaw) * FLARE_DECOY.back) * 1000) / 1000,
    z: Math.round((target.z - Math.cos(yaw) * FLARE_DECOY.back) * 1000) / 1000 };
}

/** After a unit took damage: smoke launchers fire below their health threshold. */
export function afterHit(game, target) {
  const s = target.mods?.smoke;
  if (!s || target.hp <= 0 || target.hp > target.maxHp * (s.at || .7) || (target.smokeReady || 0) > game.time) return;
  target.smokeReady = game.time + s.cooldown;
  const t = tileAt(target.x, target.z);
  if (t < 0) return;
  for (const n of s.wide ? disk(t, 1) : [t]) if (n >= 0) addSmoke(game, n, .85, s.seconds);
  emit(game, { k: 'smoke', a: t, b: t, s: target.id, t: target.id, bx: target.x, bz: target.z });
}

// ---- mechanics: sight and movement -------------------------------------------------------------------------------

/** True while a camouflaged unit is concealed: still and silent for its delay (only detection reveals it). */
export function concealed(game, u) {
  const c = u.mods?.camo;
  if (!c || u.goal || u.vx || u.vz) return false;
  const quiet = Math.max(u.lastCombat ?? -999, u.stillAt ?? -999);
  if (game.time - quiet < c.delay) return false;
  u.hiddenAt ||= game.time;
  return true;
}

/** Radius within which a source detects hidden units (0: none beyond the default). */
export function detectRadius(source) {
  if (source.isUnit) return source.mods?.detect || 0;
  if (source.path === 'aa' && (source.level || 1) >= 3) return 5;
  if (source.path === 'ai' && (source.level || 1) >= 3) return 4;
  return 0;
}
/** Extra vision from the unit's lines. */
export const visionBonus = (source) => source.isUnit && source.mods?.vision || 0;

/** Ground pace multiplier: a sprint and the terrain lines (forest, hills, marsh); m.speed if a line ever sets it again. */
export function speedMul(game, u) {
  const m = u.mods;
  if (!m) return 1;
  let f = m.speed || 1;
  if (m.sprint && u.sprintUntil > game.time) f *= m.sprint.mult;
  if (m.terr) {
    const t = game.world.terr[u.tile];
    f *= t === T.FOREST ? m.terr.forest || 1 : t === T.HILLS ? m.terr.hills || 1 : t === T.MARSH ? m.terr.marsh || 1 : 1;
  }
  return f;
}

// ---- passive mechanics (upgradeStep, from productionStep every 3 ticks) -----------------------------------------

const AURA_NEAR = [], SCAN_NEAR = [];
/**
 * Sprint triggers, stillness (camouflage, entrenching), self-repair, the workshop and resupply auras, the repair drone
 * team's launches, and the scanning secondaries: aircraft rockets, the marksman's aimed shot, the SAM launcher.
 */
export function upgradeStep(game, dt) {
  for (const u of game.units.values()) {
    if (u.hp <= 0) continue;
    const d = ACTION_UNITS[u.type], m = u.mods;
    // 2026-12-23: the repair drone team launches and recalls its drones (repairDrones.js; it replaced the support truck's
    // automatic Field Repair burst, 39 HP every 28 s to up to four hurt vehicles or structures within 2.35)
    if (d.droneTeam) droneTeamStep(game, u);
    if (!m) continue;
    const moving = !!(u.goal || u.vx || u.vz);
    if (m.camo && moving) { u.stillAt = game.time; u.hiddenAt = 0; }
    if (m.dig) { if (moving) u.haltAt = game.time; else u.haltAt ??= game.time; }
    if (m.sprint && u.goal && (u.sprintReady || 0) <= game.time) { u.sprintUntil = game.time + m.sprint.seconds; u.sprintReady = game.time + m.sprint.cooldown; }
    if (m.regen && u.hp < u.maxHp) {
      const quiet = game.time - (u.lastCombat ?? -999) > m.regen.wait;
      if (quiet || m.regen.combat) u.hp = Math.min(u.maxHp, u.hp + u.maxHp * m.regen.rate * (quiet ? 1 : m.regen.combat) * dt);
    }
    if (m.aura) aura(game, u, m.aura, dt);
    if (m.resupply && (game.tickN + u.id) % 9 < 3) resupply(game, u, m.resupply);
    if (m.rocket && d.air && (u.rocketReady || 0) <= game.time && (game.tickN + u.id) % 6 < 3) airRocket(game, u, m.rocket);
    if (m.snipe && (u.snipeReady || 0) <= game.time && !u.inside && (game.tickN + u.id) % 6 < 3) snipe(game, u, d, m);
    if (m.sam && (u.samReady || 0) <= game.time && (game.tickN + u.id) % 6 < 3) sam(game, u, m.sam);
  }
}

/** The mobile workshop: up to four hurt allies within reach (vehicles and structures; squads too with medics), most hurt first. */
function aura(game, u, a, dt) {
  let n = 0;
  for (const v of game.targets.query(u.x, u.z, a.radius, AURA_NEAR)) {
    if (v === u || v.hp <= 0 || v.hp >= v.maxHp || !game.allied(u.owner, v.owner) || distance(u, v) > a.radius) continue;
    const vd = unitDef(v);
    if (vd ? vd.air || vd.move === 'infantry' && !a.men : !v.done) continue;
    v.hp = Math.min(v.maxHp, v.hp + a.rate * dt);
    if (++n >= 4) break;
  }
}

/** Ammunition resupply: friendly units within reach reload faster for the next 1.5 s (renewed every 9 ticks). */
function resupply(game, u, r) {
  for (const v of game.targets.query(u.x, u.z, r.radius, AURA_NEAR)) {
    if (v === u || !v.isUnit || v.hp <= 0 || !game.allied(u.owner, v.owner) || distance(u, v) > r.radius) continue;
    v.resupUntil = game.time + 1.5;
    v.resupRof = Math.min(v.resupUntil > game.time && v.resupRof || 1, r.rof);
  }
}

function airRocket(game, u, m) {
  const civ = game.civs[u.owner];
  let pick = null, best = Infinity;
  for (const v of game.targets.query(u.x, u.z, m.range, SCAN_NEAR)) {
    if (v.hp <= 0 || !game.hostile(u.owner, v.owner) || !armoured(v) || !game.sees(civ, v)) continue;
    const r = distance(u, v);
    if (r <= m.range && r < best) { best = r; pick = v; }
  }
  if (!pick) return;
  u.rocketReady = game.time + m.cooldown;
  lob(game, u, pick, 'rockets', m.damage, 0, 'rk', { kit: 'rocket' });
}

/** The marksman's aimed shot: one man of the nearest visible hostile squad within rifle reach + the shot's extra reach. */
function snipe(game, u, d, m) {
  const civ = game.civs[u.owner], reach = d.range + (m.range || 0) + m.snipe.reach;
  let pick = null, best = Infinity;
  for (const v of game.targets.query(u.x, u.z, reach, SCAN_NEAR)) {
    if (!v.isUnit || v.hp <= 0 || v.inside || ACTION_UNITS[v.type]?.move !== 'infantry' || !game.hostile(u.owner, v.owner)) continue;
    const r = distance(u, v);
    if (r > reach || r >= best || !game.sees(civ, v) || !game.nav.clearShot(u, v)) continue;
    best = r; pick = v;
  }
  if (!pick) return;
  u.snipeReady = game.time + m.snipe.cooldown;
  u.lastCombat = game.time;
  emit(game, { k: 'fire', a: u.tile, b: pick.tile, ax: u.x, az: u.z, bx: pick.x, bz: pick.z, s: u.id, t: pick.id, w: VID.rifle, sn: 1 });
  damageActionTarget(game, pick, u, m.snipe.damage, 'pistol');   // the pistol's kill cap: one man
}

/** The SAM launcher: a guided missile at the nearest visible hostile aircraft within reach. */
// fb/ruinperks: the airframes a shoulder-launched missile struggles to lock (the MANPADS line's `jets` factor)
const FAST_JETS = new Set(['fighter', 'jet_fighter', 'bomber']);
function sam(game, u, s) {
  const civ = game.civs[u.owner];
  let pick = null, best = Infinity;
  for (const v of game.targets.query(u.x, u.z, s.range, SCAN_NEAR)) {
    if (!v.isUnit || v.hp <= 0 || !ACTION_UNITS[v.type]?.air || v.grounded || !game.hostile(u.owner, v.owner)) continue;
    const r = distance(u, v);
    // MANPADS (s.jets): a helicopter or drone in reach first; a jet only when nothing slower is there
    const score = s.jets && FAST_JETS.has(v.type) ? r + 100 : r;
    if (r > s.range || score >= best || !game.sees(civ, v)) continue;
    best = score; pick = v;
  }
  if (!pick) return;
  u.samReady = game.time + s.cooldown;
  u.lastCombat = game.time;
  const damage = s.jets && FAST_JETS.has(pick.type) ? s.damage * s.jets : s.damage;
  lob(game, u, pick, 'aam', damage, 0, 'sm', { air: true, target: pick.id, kit: 'sam' });
}
