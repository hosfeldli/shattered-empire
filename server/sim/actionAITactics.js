// AI battle tactics (balance and AI round 3, 2026-12-13; docs/balance/AI.md "Round 3").
//
// The planner (actionAI.js) and the task forces (actionAIOps.js) decide where the army goes; the server's micro
// (behaviour.js: postures, bounding, breaking, hull-down) decides how each unit fights. This layer sits between them and
// gives the AI the small, visible decisions a good player makes in a firefight, scaled by difficulty (skill.level:
// Relaxed 0, Standard 1, Hard 2, Expert 3, Brutal 4):
//   - Flanking (Standard+: anti-tank squads; Hard+: also IFVs, field guns and tanks): a unit shooting at an enemy tank's
//     front armour moves round to its side, where the same weapon penetrates (armour facing, CATALOG.md).
//   - Support for pinned and broken squads (Standard+): the nearest free tank, carrier or armoured car attack-moves onto
//     whatever pins them, and a mortar or SP gun in reach shells it.
//   - Pull-backs (Hard+): a damaged vehicle in contact backs out of the fight for a moment instead of dying in place.
//   - Artillery stand-off (Standard+): mortars and SP guns that enemies have closed on step back behind the line.
//   - A broken squad (falling back) is never given a new order (an order would cancel the break: the AI let its
//     routed squads be shot in the back by marching them straight back in).
// Relaxed does none of this: its armies are readable and beatable by plain flanking.
//
// Cost: runs once per plan call (2-4 s per AI), at most TACTICS_ORDERS single-unit orders, over the units in contact.
// No per-tick work and no new unit fields: the cooldowns live in the AI plan (p.tac, plain numbers, saved with it).
import { aiProfile } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { enemyGrid, moveGroup } from './actionAIOps.js';
import { suppLevel } from './behaviour.js';

const TACTICS_ORDERS = 8;
const ARMOURED = (d) => d.move === 'tracked' || d.move === 'wheeled';
const angleGap = (a, b) => Math.abs(Math.atan2(Math.sin(a - b), Math.cos(a - b)));
const bearingTo = (game, from, to) => Math.atan2(game.dx(from.x, to.x), to.z - from.z);

/** Whether the AI should leave this unit alone this plan: broken and falling back, garrisoned, in a group route. */
export function aiHandsOff(game, u) {
  return u.brokenUntil > game.time || u.inside || u.groupJob;
}

function order(game, civ, p, u, point, mode, key, wait) {
  const tac = p.tac;
  if (tac.left <= 0) return false;
  const spot = game.nav.nearest(point, ACTION_UNITS[u.type], 1.4);
  if (!spot) return false;
  if (moveGroup(game, [u], spot, { mode }).error) return false;
  tac.left--;
  tac.cd[key + u.id] = game.time + wait;
  tac.n[key] = (tac.n[key] || 0) + 1;   // decisions taken, by kind (tools/action-balance.mjs reports them)
  return true;
}

const ready = (game, p, key, u) => !(p.tac.cd[key + u.id] > game.time);

export function aiTactics(game, civ, owned, enemy, p) {
  const skill = aiProfile(civ).skill, level = skill.level || 0;
  if (level < 1 || !enemy.length) return;
  const tac = p.tac ??= { cd: {}, n: {} };
  tac.left = TACTICS_ORDERS;
  // forget expired cooldowns (the table stays as small as the fighting)
  for (const k of Object.keys(tac.cd)) if (tac.cd[k] <= game.time) delete tac.cd[k];
  const grid = enemyGrid(enemy);
  const contact = owned.filter((u) => game.time - (u.lastCombat ?? -99) < 4 && !ACTION_UNITS[u.type].air && u.hp > 0);
  if (!contact.length) return;
  const own = enemyGrid(owned);

  // ---- flanking: hit tanks from the side
  for (const u of contact) {
    if (tac.left <= 0) break;
    const d = ACTION_UNITS[u.type];
    const flanker = u.type === 'anti_armor' || level >= 2 && (u.type === 'exo_infantry' || u.type === 'tank' || u.type === 'autonomous_tank');
    if (!flanker || aiHandsOff(game, u) || !ready(game, p, 'f', u) || u.hp < u.maxHp * .4) continue;
    const t = game.units.get(u.target);
    if (!t || t.hp <= 0 || ACTION_UNITS[t.type].move !== 'tracked') continue;
    const from = bearingTo(game, t, u);
    if (angleGap(t.yaw || 0, from) > .85) continue;   // already on its side or rear
    // the side the unit is already leaning to, at ~75 degrees off the tank's nose, just inside the weapon's range
    const side = Math.sin(from - (t.yaw || 0)) >= 0 ? 1 : -1, a = (t.yaw || 0) + side * 1.3, r = d.range * .82;
    const point = { x: t.x + Math.sin(a) * r, z: t.z + Math.cos(a) * r };
    if (distance(u, point) > 4.5) continue;
    // an AT squad does not walk into enemy riflemen to get there
    if (d.move === 'infantry' && grid.near(point, 1.6).some((e) => ACTION_UNITS[e.type].move === 'infantry' && ACTION_UNITS[e.type].atk > 0)) continue;
    order(game, civ, p, u, point, 'assault', 'f', 14);
  }

  // ---- support for pinned or broken squads: armour onto the shooter, shells on it
  const supporters = owned.filter((u) => !aiHandsOff(game, u) && !ACTION_UNITS[u.type].air && u.hp > u.maxHp * .5 &&
    ['tank', 'mech_infantry', 'exo_infantry', 'armored_car', 'autonomous_tank'].includes(u.type) && !u.attack);
  const guns = owned.filter((u) => ACTION_UNITS[u.type].ability === 'bombard' && (u.abilityReady || 0) <= game.time && !u.goal && !aiHandsOff(game, u));
  for (const u of contact) {
    if (tac.left <= 0) break;
    if (ACTION_UNITS[u.type].move !== 'infantry' || !ready(game, p, 's', u)) continue;
    if (suppLevel(u, game.time) < 3 && !(u.brokenUntil > game.time)) continue;
    const threats = grid.near(u, 5.5).filter((e) => !ACTION_UNITS[e.type].air);
    if (!threats.length) continue;
    const threat = threats.reduce((a, b) => distance(a, u) <= distance(b, u) ? a : b);
    tac.cd['s' + u.id] = game.time + 15;
    const gun = guns.find((g) => { const r = distance(g, threat); return r <= ACTION_UNITS[g.type].range && r >= (ACTION_UNITS[g.type].minRange || 0); });
    if (gun && !game.command(civ.id, { c: 'ability', ability: 'bombard', units: [gun.id], point: { x: threat.x, z: threat.z } }).error) { guns.splice(guns.indexOf(gun), 1); tac.n.b = (tac.n.b || 0) + 1; }
    const helpers = own.near(u, 7).filter((v) => supporters.includes(v) && !(v.target && game.time - (v.lastCombat ?? -99) < 3)).slice(0, level >= 2 ? 2 : 1);
    for (const v of helpers) { order(game, civ, p, v, threat, 'assault', 's', 12); supporters.splice(supporters.indexOf(v), 1); }
  }

  // ---- artillery stand-off: mortars and SP guns step back from enemies that closed in
  for (const u of contact) {
    if (tac.left <= 0) break;
    const d = ACTION_UNITS[u.type];
    if (d.cat !== 'artillery' || u.type === 'field_gun' || aiHandsOff(game, u) || !ready(game, p, 'a', u)) continue;
    const close = grid.near(u, Math.max(2.6, d.range * .45)).filter((e) => !ACTION_UNITS[e.type].air && ACTION_UNITS[e.type].atk > 0);
    if (!close.length) continue;
    const e = close.reduce((a, b) => distance(a, u) <= distance(b, u) ? a : b), a = bearingTo(game, e, u), r = d.range * .7;
    order(game, civ, p, u, { x: e.x + Math.sin(a) * r, z: e.z + Math.cos(a) * r }, 'move', 'a', 12);
  }

  // ---- pull-backs (Hard+): a damaged vehicle backs out of the fight, then the operation takes it back in
  if (level >= 2) {
    for (const u of contact) {
      if (tac.left <= 0) break;
      const d = ACTION_UNITS[u.type];
      if (!ARMOURED(d) || d.cat === 'artillery' || aiHandsOff(game, u) || u.hp > u.maxHp * .42 || !ready(game, p, 'p', u)) continue;
      const threats = grid.near(u, d.range + 1.5).filter((e) => ACTION_UNITS[e.type].atk > 0 && !ACTION_UNITS[e.type].air);
      if (!threats.length) continue;
      const e = threats.reduce((a, b) => distance(a, u) <= distance(b, u) ? a : b), a = bearingTo(game, e, u);
      order(game, civ, p, u, { x: u.x + Math.sin(a) * 2.8, z: u.z + Math.cos(a) * 2.8 }, 'move', 'p', 20);
    }
  }
}

/**
 * Strength of `ours` against `theirs` (round 3: the old estimate, attack x health, ignored armour, so infantry looked
 * as strong against tanks as against infantry, and dug-in defenders as weak as troops in the open). Each attacker's
 * attack is weighted by what its weapon can do against the armoured share of the opposing force (small arms bounce off
 * armour; AT weapons are wasted on infantry), and each side's posture: units dug in, hull-down, garrisoned or in a
 * hull-down count 1.35x, squads in cover or prone 1.2x, broken squads 0.4x.
 */
export function battleForce(game, ours, theirs) {
  let armoured = 0, total = 0;
  for (const e of theirs) { const d = ACTION_UNITS[e.type]; if (!d || d.air) continue; total++; if (d.move === 'tracked' || d.move === 'wheeled') armoured++; }
  const share = total ? armoured / total : 0;
  let sum = 0;
  for (const u of ours) {
    const d = ACTION_UNITS[u.type];
    if (!d) continue;
    const at = d.weapon === 'atgun' || d.weapon === 'cannon' || d.weapon === 'missile' || u.type === 'exo_infantry' || d.weapon === 'howitzer';
    const small = !at && (d.move === 'infantry' || d.weapon === 'mg' || d.weapon === 'autocannon' || d.weapon === 'carbine' || d.weapon === 'rifle');
    const eff = at ? (d.move === 'infantry' && d.weapon === 'atgun' ? .45 + .9 * share : .7 + .3 * share) : small ? 1 - (d.weapon === 'autocannon' ? .45 : .8) * share : 1;
    // posture codes (behaviour.js): 1 cover, 2 prone, 6 hull-down; garrisoned troops (u.inside) shoot from structures
    const posture = u.brokenUntil > game.time ? .4 : u.inside || u.posture === 6 ? 1.35 : u.posture === 1 || u.posture === 2 ? 1.2 : 1;
    sum += d.atk * Math.max(.25, u.hp / u.maxHp) * eff * posture;
  }
  return sum;
}
