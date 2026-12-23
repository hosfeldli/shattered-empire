// The action AI's per-building upgrades and outposts (2026-11-20, BASE_MENU_REWORK.md §8). Called from
// actionAI.developBases. Every purchase goes through the player commands (game.command), so the server's rules apply.
// One purchase per call, a reserve kept for production; deterministic (ordered scans only).
import { ACTION_BUILDINGS, ACTION_UNITS, CENTRE_TURRET, OUTPOST, PERIMETER_COST, PERIMETER_POST } from './actionDefinitions.js';
import { ugOf } from './actionUnitUpgrades.js';
import { constructDefense, headquarters, sandbagTurretBlock } from './actionBases.js';
import { centerOf, distance } from './actionNavigation.js';
import { outpostPlots } from './actionOutposts.js';
import { airThreat, pictureCounts } from './actionAIComposition.js';   // aicomp (2026-12-21): the enemy mix the AI has seen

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
 * One upgrade decision: engineers at the main base, perimeter paths, the line of the unit type it fields most, the
 * centre turret when attacked, outpost tiers and plots, production building levels when rich.
 */
export function aiUpgrades(game, civ, bases, own, observed, p) {
  // the reserve keeps what the field works have saved up (AI_WORKS wallet) out of reach: defenses come first
  // (2026-12-19: the Expert / Brutal lower reserve went with the old difficulty names)
  const keep = { materials: 320, energy: 110 };
  keep.materials += Math.round(p.works?.wallet || 0);
  if (game.time < 600) { keep.materials += 250; keep.energy += 60; }   // the opening goes to the army and the works
  const cmd = (c) => !game.command(civ.id, c).error;
  const mine = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.done);
  // 1. engineers at the main bases (R49: the engineer lines at the headquarters): vests and power tools first, then field fortification
  for (const s of bases.slice(0, 2)) {
    const hq = headquarters(game, s);
    if (!hq?.done || hq.upg) continue;
    const levels = ugOf(hq, 'engineer'), lines = ACTION_UNITS.engineer.upgrades;
    for (const k of ENGINEER_ORDER) {
      const level = (levels[k] | 0) + 1;
      if (level > 3 || level > (s.tier || 1) || level > civ.age + 1 || !has(civ, lines[k].tiers[level - 1].cost, keep)) continue;
      if (cmd({ c: 'unitUpgrade', id: hq.id, unit: 'engineer', line: k })) return 'engineer';
      break;
    }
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
  // 2b. turret choice pass (2026-12-23): once every perimeter turret at a Tier II base has a path, rebuild one sandbag
  // position as a turret, up to two per base (four perimeter turrets in all)
  for (const s of bases) {
    const turrets = mine.filter((b) => b.site === s.id && b.type === 'city_turret' && b.perimeterSlot);
    if (turrets.length >= 4 || turrets.some((t) => !t.path || t.project || t.upg) || !has(civ, PERIMETER_POST.cost, keep)) continue;
    const bag = mine.find((b) => b.site === s.id && b.type === 'barricade' && b.perimeterSlot && !sandbagTurretBlock(game, civ, b));
    if (bag && cmd({ c: 'perimeterTurret', id: bag.id })) return 'perimeter';
  }
  // 3. R49: for the unit types it fields most, the line that answers what it faces (lineScore), at the building that made most
  const count = new Map(), maker = new Map(), need = needs(game, observed, p);
  for (const u of own) {
    if (!ACTION_UNITS[u.type]?.upgrades) continue;
    count.set(u.type, (count.get(u.type) || 0) + 1);
    if (u.src) { const k = u.type + ':' + u.src; maker.set(k, (maker.get(k) || 0) + 1); }
  }
  const types = [...count.entries()].filter(([, n]) => n >= 3).sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1)).map(([t]) => t);
  for (const type of types) {
    const d = ACTION_UNITS[type];
    const hosts = mine.filter((b) => ACTION_BUILDINGS[b.type].trains?.includes(type) && !b.upg && ugOf(b, type).some((v) => (v | 0) < 3))
      .sort((a, b) => (maker.get(type + ':' + b.id) || 0) - (maker.get(type + ':' + a.id) || 0) || a.id - b.id);
    const b = hosts[0];
    if (!b) continue;
    const levels = ugOf(b, type);
    let best = -1, bestScore = 0;
    for (let k = 0; k < d.upgrades.length; k++) {
      const level = (levels[k] | 0) + 1;
      if (level > 3 || Math.max(level, d.tier) > civ.age + 1) continue;
      // a line already started is worth finishing (each level builds on the last); deeper levels cost more, so slightly less
      const score = lineScore(d.upgrades[k], need) * (1 + .25 * (levels[k] | 0)) - .05 * k;
      if (score > bestScore) { bestScore = score; best = k; }
    }
    if (best < 0) continue;
    const spec = d.upgrades[best].tiers[levels[best] | 0];
    if (!has(civ, spec.cost, keep)) continue;
    if (cmd({ c: 'unitUpgrade', id: b.id, unit: type, line: best })) return 'unit';
  }
  // 4. the centre turret, when a base is attacked (or the stock overflows)
  for (const s of bases) {
    const hq = headquarters(game, s), next = CENTRE_TURRET.levels[hq?.gun || 0];
    if (!hq?.done || hq.upg || !next || (s.tier || 1) <= (hq.gun || 0)) continue;
    const attacked = p.state === 'Defending' && p.target === s.id;
    if ((attacked || civ.res.materials > 2200) && has(civ, next.cost, attacked ? { materials: 60, energy: 20 } : keep) && cmd({ c: 'centreTurret', site: s.id })) return 'gun';
  }
  // 5. outposts: tiers, then their plots (processors first, generators when energy binds)
  for (const fort of mine.filter((b) => b.type === 'fort').sort((a, b) => a.id - b.id)) {
    const plots = outpostPlots(game, fort);
    if (plots.length < (fort.level || 1)) {
      const type = civ.res.energy < civ.res.materials * .3 ? 'power_plant' : plots.some((b) => b.type === 'depot') ? 'power_plant' : 'depot';
      if (has(civ, ACTION_BUILDINGS[type].cost, keep) && cmd({ c: 'outpostBuild', id: fort.id, type })) return 'plot';
    } else if ((fort.level || 1) < Math.min(3, civ.age + 1) && !fort.project) {
      const cost = OUTPOST.levelCost[(fort.level || 1) - 1];
      if (has(civ, cost, keep) && cmd({ c: 'upgradeBuilding', id: fort.id })) return 'outpost';
    }
  }
  // 6. production building levels (expensive: veterancy for everything trained there) when the stock is rich
  const factory = mine.filter((b) => ACTION_BUILDINGS[b.type].levels?.effect === 'production' && !b.project && (b.level || 1) < civ.age + 1)
    .sort((a, b) => (a.level || 1) - (b.level || 1) || a.id - b.id)[0];
  if (factory) {
    const cost = ACTION_BUILDINGS[factory.type].levels.cost[(factory.level || 1) - 1];
    if (has(civ, cost, { materials: keep.materials + 700, energy: keep.energy + 200 }) && cmd({ c: 'upgradeBuilding', id: factory.id })) return 'level';
  }
  return null;
}

// R49: the engineer lines in the AI's order (vests, power tools, field fortification, smocks)
const ENGINEER_ORDER = [0, 2, 1, 3];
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

/** How well an upgrade line answers the needs: its first level's mechanics, each counting toward one need. */
function lineScore(line, need) {
  const t = line.tiers[2] || line.tiers[0];
  let s = 0;
  const vs = t.vs || {}, res = t.res || {};
  if (vs.inf || t.grenade || t.coax || t.snipe || t.suppOut || t.blast || t.shell) s += need.inf;
  if (t.flame) s += need.inf * .6 + need.flame;
  if (vs.armour || t.tandem || t.atgm || t.pierce || t.charge?.armour) s += need.armour;
  if (vs.air || vs.drone || t.sam || t.racks) s += need.air * 1.2;   // (racks: the fighter jet's missiles a sortie)
  if (t.sam?.jets) s += need.heli;   // fb/ruinperks: MANPADS (helicopters and drones)
  if (vs.bldg || t.charge) s += need.bldg;
  if (res.small || t.supp || t.dig) s += need.small;
  if (res.at || res.rocket || t.reactive || t.smoke) s += need.at;
  if (res.blast || t.dig) s += need.blast;
  if (res.air || t.flares) s += need.aa;
  if (t.detect || t.camo) s += need.sight;
  if (t.terr || t.sprint || t.setup || t.speed) s += need.mobility;
  if (t.rof || t.range || t.extra || t.regen || t.aura || t.resupply || t.fuel || t.vision || t.hp || t.build || t.crew) s += need.generic;
  return s;
}

/**
 * An outpost (instead of the retired New Base): in own, visible territory, 4-10 hexes out from the main base toward the
 * nearest known enemy base, clear of other bases and outposts. Returns true when one was ordered.
 */
export function aiOutpost(game, civ, bases, p) {
  const home = bases[0];
  if (!home) return false;
  const forts = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.type === 'fort');
  if (forts.length >= Math.min(3, bases.length + 1) || forts.some((b) => !b.done)) return false;
  const enemy = [...civ.siteIntel.values()].filter((s) => s.hq && s.owner >= 0 && game.hostile(civ.id, s.owner))
    .sort((a, b) => distance(home, a) - distance(home, b) || a.id - b.id)[0];
  const w = game.world, candidates = [];
  for (let t = 0; t < w.owner.length; t++) {
    if (w.owner[t] !== civ.id || !civ.visible[t]) continue;
    const c = centerOf(t), d = distance(home, c);
    if (d < 4 || d > 10) continue;
    if (game.sites.some((s) => distance(s, c) < (s.slots ? 3.4 : 2.6)) || forts.some((b) => distance(b, c) < 5)) continue;
    candidates.push({ c, t, score: (enemy ? distance(c, enemy) : -d) + (t % 7) * .01 });
  }
  candidates.sort((a, b) => a.score - b.score || a.t - b.t);
  for (const { c } of candidates.slice(0, 16)) {
    if (constructDefense(game, civ, 'fort', c, true).error) continue;
    if (!constructDefense(game, civ, 'fort', c).error) return true;
  }
  return false;
}
