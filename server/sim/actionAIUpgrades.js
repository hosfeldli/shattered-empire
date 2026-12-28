// The action AI's per-building upgrades (2026-11-20, BASE_MENU_REWORK.md §8). Called from
// actionAI.developBases. Every purchase goes through the player commands (game.command), so the server's rules apply.
// One purchase per call, a reserve kept for production; deterministic (ordered scans only).
import { ACTION_BUILDINGS, ACTION_UNITS, CENTRE_TURRET, PERIMETER_COST, PERIMETER_POST } from './actionDefinitions.js';
import { ugLevel } from './actionUnitUpgrades.js';
import { headquarters, slotTurretBlock } from './actionBases.js';
import { DEFENCE_SLOTS, GATE_SLOTS } from './defenceSlots.js';   // fb/turrets
import { airThreat, pictureCounts } from './actionAIComposition.js';   // aicomp (2026-12-21): the enemy mix the AI has seen

// fb/turrets: the slots the AI fills, in order (the gate slots, then the corners), and how many turrets a base holds at most
const SLOT_ORDER = [...GATE_SLOTS, ...Array.from({ length: DEFENCE_SLOTS }, (_, i) => i + 1).filter((k) => !GATE_SLOTS.includes(k))];
const SLOT_TURRETS = 4;
const has = (civ, cost, keep) => civ.res.materials >= (cost.materials || 0) + keep.materials && civ.res.energy >= (cost.energy || 0) + keep.energy;

/**
 * The path a perimeter turret takes: what the AI has seen (in sight now, or in its picture of the enemy mix,
 * actionAIComposition), complementing the base's other turret.
 */
export function choosePath(p, observed, other) {
  let armour = observed.filter((u) => ['wheeled', 'tracked'].includes(ACTION_UNITS[u.type]?.move)).length, pic = 0;
  for (const [t, n] of Object.entries(pictureCounts(p))) if (['wheeled', 'tracked'].includes(ACTION_UNITS[t]?.move)) pic += n;
  armour = Math.max(armour, pic);
  const want = Math.max(p.enemyAir || 0, airThreat(p).all) >= 2 ? 'aa' : armour >= 3 ? 'av' : 'ai';
  if (other !== want) return want;
  return want === 'aa' ? 'av' : want === 'av' ? 'ai' : armour >= 1 ? 'av' : 'aa';
}

/**
 * One upgrade decision: engineers at the main base, perimeter paths, the upgrade of the unit types it fields most (the
 * one that answers what it faces first), the centre turret when attacked, production building levels when rich.
 */
export function aiUpgrades(game, civ, bases, own, observed, p) {
  // the reserve keeps what the field works have saved up (AI_WORKS wallet) out of reach: defenses come first
  // (2026-12-19: the Expert / Brutal lower reserve went with the old difficulty names)
  const keep = { materials: 320, energy: 110 };
  keep.materials += Math.round(p.works?.wallet || 0);
  if (game.time < 600) { keep.materials += 250; keep.energy += 60; }   // the opening goes to the army and the works
  const cmd = (c) => !game.command(civ.id, c).error;
  const mine = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.done);
  // 1. engineers at the main bases (fb/upgrade1: their one upgrade, Power Tools, at the headquarters)
  const eng = ACTION_UNITS.engineer.upgrade;
  for (const s of bases.slice(0, 2)) {
    const hq = headquarters(game, s);
    if (!eng || !hq?.done || hq.upg || ugLevel(hq, 'engineer') || !has(civ, eng.cost, keep)) continue;
    if (cmd({ c: 'unitUpgrade', id: hq.id, unit: 'engineer' })) return 'engineer';
  }
  // 2. perimeter turrets: a path answering what it sees, then deeper
  for (const s of bases) {
    const turrets = mine.filter((b) => b.site === s.id && b.type === 'city_turret' && b.perimeterSlot && !b.upg && !b.project);
    for (const t of turrets) {
      const level = t.path ? (t.level || 1) + 1 : 1;
      if (level > 3 || level > civ.age + 1 || !has(civ, PERIMETER_COST[level - 1], keep)) continue;
      const other = turrets.find((o) => o !== t && o.path)?.path || mine.find((o) => o.site === s.id && o !== t && o.path)?.path;
      if (cmd({ c: 'perimeterUpgrade', id: t.id, path: t.path || choosePath(p, observed, other) })) return 'perimeter';
    }
  }
  // 2b. defence slots (fb/turrets 2026-12-26; was the sandbag conversion of the turret choice pass): once every perimeter
  // turret at a base has a path, a turret on its next empty slot (the gate slots first, then 1-4 at a Tier II base), up
  // to SLOT_TURRETS per base. The gate turrets come with the City perimeter (actionAIWorks); a lost one is rebuilt here too.
  for (const s of bases) {
    const turrets = [...game.buildings.values()].filter((b) => b.site === s.id && b.owner === civ.id && b.type === 'city_turret' && b.perimeterSlot);
    if (!turrets.length || turrets.length >= SLOT_TURRETS || turrets.some((t) => !t.done || !t.path || t.project || t.upg) || !has(civ, PERIMETER_POST.cost, keep)) continue;
    for (const slot of SLOT_ORDER) if (!slotTurretBlock(game, civ, s, slot)) { if (cmd({ c: 'perimeterTurret', site: s.id, slot })) return 'perimeter'; break; }
  }
  // 3. fb/upgrade1: for the unit types it fields (three or more), their one upgrade at the building that made most of
  // them; the types in order of how many it fields times how well the upgrade answers what it faces (upgradeScore: against
  // the Blight the rifle squads' Flamethrowers come first)
  const count = new Map(), maker = new Map(), need = needs(game, observed, p);
  for (const u of own) {
    if (!ACTION_UNITS[u.type]?.upgrade) continue;
    count.set(u.type, (count.get(u.type) || 0) + 1);
    if (u.src) { const k = u.type + ':' + u.src; maker.set(k, (maker.get(k) || 0) + 1); }
  }
  const worth = (t, n) => n * (.5 + upgradeScore(ACTION_UNITS[t].upgrade, need));
  const types = [...count.entries()].filter(([, n]) => n >= 3).sort((a, b) => worth(b[0], b[1]) - worth(a[0], a[1]) || (a[0] < b[0] ? -1 : 1)).map(([t]) => t);
  for (const type of types) {
    const d = ACTION_UNITS[type];
    if (d.tier > civ.age + 1 || !has(civ, d.upgrade.cost, keep)) continue;
    const hosts = mine.filter((b) => ACTION_BUILDINGS[b.type].trains?.includes(type) && !b.upg && !ugLevel(b, type))
      .sort((a, b) => (maker.get(type + ':' + b.id) || 0) - (maker.get(type + ':' + a.id) || 0) || a.id - b.id);
    if (hosts[0] && cmd({ c: 'unitUpgrade', id: hosts[0].id, unit: type })) return 'unit';
  }
  // 4. the centre turret, when a base is attacked (or the stock overflows)
  for (const s of bases) {
    const hq = headquarters(game, s), next = CENTRE_TURRET.levels[hq?.gun || 0];
    if (!hq?.done || hq.upg || !next || (s.tier || 1) <= (hq.gun || 0)) continue;
    const attacked = p.state === 'Defending' && p.target === s.id;
    if ((attacked || civ.res.materials > 2200) && has(civ, next.cost, attacked ? { materials: 60, energy: 20 } : keep) && cmd({ c: 'centreTurret', site: s.id })) return 'gun';
  }
  // 5. (outposts left the game, fb/nooutpost 2026-12-24)
  // 6. production building levels (expensive: veterancy for everything trained there) when the stock is rich
  const factory = mine.filter((b) => ACTION_BUILDINGS[b.type].levels?.effect === 'production' && !b.project && (b.level || 1) < civ.age + 1)
    .sort((a, b) => (a.level || 1) - (b.level || 1) || a.id - b.id)[0];
  if (factory) {
    const cost = ACTION_BUILDINGS[factory.type].levels.cost[(factory.level || 1) - 1];
    if (has(civ, cost, { materials: keep.materials + 700, energy: keep.energy + 200 }) && cmd({ c: 'upgradeBuilding', id: factory.id })) return 'level';
  }
  return null;
}

const ARMOURED = new Set(['wheeled', 'tracked']);

/**
 * What the AI needs from an upgrade, 0..1 per counter, from the enemy units it has seen (observed) and its plan: their
 * infantry, armour, aircraft and structures (what to kill), and what threatens its own units (small arms, anti-armour
 * weapons, artillery, air defence), hidden units (detection), the Blight (area fire and flame).
 */
function needs(game, observed, p) {
  let inf = 0, arm = 0, air = 0, arty = 0, at = 0, stealth = 0, n = 0, heli = 0;
  // aicomp (2026-12-21): the units counted are the AI's picture of the enemy mix (seen, remembered with decay;
  // actionAIComposition.pictureCounts) when it has one, else those in sight
  const pic = Object.entries(pictureCounts(p));
  const seen = pic.length ? pic : observed.map((u) => [u.type, 1]);
  for (const [type, k] of seen) {
    const d = ACTION_UNITS[type];
    if (!d) continue;
    n += k;
    if (d.air) air += k;
    if (type === 'helicopter' || type === 'oneway_drone') heli += k;   // fb/ruinperks: what a MANPADS gunner can lock
    else if (d.move === 'infantry') inf += k;
    else if (ARMOURED.has(d.move)) arm += k;
    if (d.ability === 'bombard') arty += k;
    if (['anti_armor', 'tank', 'field_gun', 'exo_infantry', 'autonomous_tank', 'helicopter'].includes(type)) at += k;
    if (type === 'special_forces') stealth += k;
  }
  for (const u of observed) if (u.mods?.camo) stealth++;
  const share = (k) => n ? Math.min(1, k / n * 1.6) : 0;
  const horde = !!game.horde;
  return {
    inf: horde ? 1 : share(inf) || .4, armour: horde ? .2 : share(arm) || .3, air: Math.max(share(air), (p.enemyAir || 0) >= 2 ? .7 : 0),
    bldg: horde ? .1 : .35, small: horde ? .4 : share(inf) || .3, at: share(at), blast: horde ? .2 : share(arty), aa: share(air) * .8,
    sight: stealth ? .8 : .25, mobility: .3, flame: horde ? 1.2 : .25, generic: .45,
    // fb/ruinperks: a couple of helicopters seen is reason enough for MANPADS on the line squads (the infantry army's answer)
    heli: heli >= 2 ? Math.min(1.3, .75 + share(heli)) : 0,
  };
}

/** How well a unit's upgrade answers the needs: its mechanics, each counting toward one need. */
function upgradeScore(spec, need) {
  const t = spec?.mech || {};
  let s = 0;
  const vs = t.vs || {}, res = t.res || {};
  if (vs.inf || t.grenade || t.coax || t.snipe || t.suppOut || t.blast || t.shell || t.napalm || t.cluster) s += need.inf;
  if (t.smokeShell) s += (need.inf + need.at) * .5;   // fb/upgrade1: the mortar's smoke rounds blind what they land on
  if (t.flame) s += need.inf * .6 + need.flame;
  if (vs.armour || t.tandem || t.atgm || t.pierce || t.charge?.armour) s += need.armour;
  if (vs.air || vs.drone || t.sam || t.racks) s += need.air * 1.2;   // (racks: the fighter jet's missiles a sortie)
  if (t.sam?.jets) s += need.heli;   // fb/ruinperks: MANPADS (helicopters and drones)
  if (vs.bldg || t.charge) s += need.bldg;
  if (res.small || t.supp || t.dig) s += need.small;
  if (res.at || res.rocket || t.reactive || t.smoke || t.aps) s += need.at;
  if (res.blast || t.dig) s += need.blast;
  if (res.air || t.flares) s += need.aa;
  if (t.detect || t.camo || t.star) s += need.sight;
  if (t.terr || t.sprint || t.setup || t.speed) s += need.mobility;
  if (t.rof || t.range || t.extra || t.minRange || t.regen || t.aura || t.resupply || t.fuel || t.vision || t.hp || t.build || t.crew) s += need.generic;
  return s;
}

