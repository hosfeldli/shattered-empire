// ------------------------------------------------------------------ 'fbupgrades' (fb/upgrade1, 2026-12-28)
// The upgrade captures (the user: "Pick unique and visually apparent upgrades that can change gameplay and are useful").
// A sandbox: on open ground near your headquarters a line of your units WITH their upgrade (tank: reactive armour, exo:
// active protection, armoured car: smoke dischargers, mortar: smoke rounds, SP gun: star shells, anti-armour: ghillie,
// militia: foxholes, technical: grenade launcher, scout buggy: recoilless rifle, field gun: HE shells) faces a group of the
// other side's (anti-armour squads that fire rockets at the armour, rifle squads, a tank) about 3 out. Everyone is kept in
// place and alive (the armoured car below 80% health, so every hit after its cooldown fires its smoke). Your base gets a
// barracks with the rifle squads' upgrade done and the anti-armour's researching, for the wheel captures. The client
// (GameBootstrap.FeedbackShots.cs, group 'upgrades') frames the line, the tank and exo under rocket fire, the smoke screens,
// the star shell, and the headquarters' and the barracks' wheels.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addDevTask } from './devFeedbackScenario.js';
import { addFacility, openSlots } from './actionBases.js';
import { setMods, upgradeMods } from './actionUnitUpgrades.js';

export const FB_UPGRADE_LINE = ['militia', 'anti_armor', 'scout_buggy', 'technical', 'armored_car', 'tank', 'exo_infantry', 'field_gun', 'mortar_team', 'sp_artillery'];
const FOES = ['anti_armor', 'rifle_squad', 'tank', 'rifle_squad', 'anti_armor'];
const RANGE = 3;
// how far behind the front each piece stands (the SP gun and the mortar out of the rifles' reach)
const BACK = { sp_artillery: 2.6, mortar_team: 1.4, field_gun: .6, exo_infantry: .5 };

export function stageUpgrades(game) {
  const me = game.civs[0];
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (!foe) return { error: 'fbupgrades needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 1e5, energy: 1e5 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const stand = (p, type) => game.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
  const at = (c, d, along, side = 0) => ({ x: wrapX(c.x + d.x * along - d.z * side), z: c.z + d.z * along + d.x * side });
  const n = FB_UPGRADE_LINE.length, gap = .7;
  let best = null, bestScore = Infinity;
  for (let a = 0; a < 24; a++) for (const r of [5, 6, 7.5, 9, 11, 13, 15]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [];
    for (let i = 0; i < n; i++) pts.push(at(c, d, -(BACK[FB_UPGRADE_LINE[i]] || 0), (i - (n - 1) / 2) * gap));
    for (let i = 0; i < FOES.length; i++) pts.push(at(c, d, RANGE, (i - (FOES.length - 1) / 2) * 1.1));
    if (!pts.every((p) => dry(p) && stand(p, 'tank'))) continue;
    const e = pts.map((p) => elevAt(p.x, p.z)), score = Math.max(...e) - Math.min(...e) + r * .01;
    if (score < bestScore) { bestScore = score; best = { c, d }; }
  }
  if (!best) best = { c: { x: wrapX(home.x + 7), z: home.z }, d: { x: 1, z: 0 } };
  const { c, d } = best;
  const yaw = Math.atan2(d.x, d.z);
  const put = (civ, type, p) => { for (const r of [.05, .3, .6, 1]) { const u = game.spawn(civ, type, p, r); if (u) return u; } return null; };
  const line = [], types = [];
  FB_UPGRADE_LINE.forEach((type, i) => {
    const u = put(me, type, at(c, d, -(BACK[type] || 0), (i - (n - 1) / 2) * gap));
    if (!u) return;
    setMods(u, upgradeMods(ACTION_UNITS[type]));
    Object.assign(u, { mode: 'guard', yaw }); if ('turretYaw' in u) u.turretYaw = yaw;
    line.push(u); types.push(type);
  });
  const targets = [];
  FOES.forEach((type, i) => {
    const u = put(foe, type, at(c, d, RANGE, (i - (FOES.length - 1) / 2) * 1.1));
    if (u) { Object.assign(u, { mode: 'guard', yaw: yaw + Math.PI }); targets.push(u); }
  });
  // the barracks for the wheel captures: the rifle squads' upgrade done, the anti-armour's researching
  let barracks = null;
  const slot = openSlots(game, home)[0];
  if (slot != null) {
    barracks = addFacility(game, me, home, 'barracks', slot, { instant: true });
    if (barracks) { barracks.ug = { rifle_squad: 1 }; game.command(me.id, { c: 'unitUpgrade', id: barracks.id, unit: 'anti_armor' }); }
  }
  const spots = new Map([...line, ...targets].map((u) => [u.id, { x: u.x, z: u.z }]));
  addDevTask(game, { name: 'fbupgrades', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    for (const u of [...line, ...targets]) {
      if (game.units.get(u.id) !== u) continue;
      // the armoured car rides below its smoke threshold, so a hit after the cooldown fires the dischargers
      u.hp = u.type === 'armored_car' && u.owner === me.id ? Math.min(Math.max(u.hp, u.maxHp * .6), u.maxHp * .78) : Math.max(u.hp, u.maxHp * .9);
      const s = spots.get(u.id);
      if (Math.hypot(dxBetween(u.x, s.x), u.z - s.z) > .4) { u.x = s.x; u.z = s.z; u.tile = tileAt(s.x, s.z); u.goal = null; u.path = []; u.orders = []; }
    }
    if (barracks?.upg) barracks.upg.left = Math.max(barracks.upg.left, barracks.upg.total * .45);   // held at about half way
  } });
  game.refreshVisibility();
  const of = (type) => line.find((u) => u.type === type)?.id || 0;
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbupgrades', arena: tileAt(c.x, c.z), A: line.map((u) => u.id), B: targets.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, site: home.id, field: c, target: at(c, d, RANGE), row: { x: d.x, z: d.z }, yaw,
        line: line.map((u) => u.id), lineTypes: types, targets: targets.map((u) => u.id), barracks: barracks?.id || 0,
        tank: of('tank'), exo: of('exo_infantry'), car: of('armored_car'), mortar: of('mortar_team'), gun: of('sp_artillery') },
    } },
  };
}
