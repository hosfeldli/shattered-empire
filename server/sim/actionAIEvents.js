// The AI's answers to map events (Round 4, 2026-12-22; mapEvents.js), run after each AI plan (actionGame.runAI). Kept
// apart from the planner (actionAI*.js) on purpose: one call, read-mostly, and it only ever re-orders a few units.
//   storm  no aircraft into it: an airborne aircraft whose mission point lies under a storm that is live or breaks
//          within STORM_LEAD seconds turns for home now instead of being turned back at the edge (the simulation keeps
//          those on the ground from taking off under it).
//   flood  nothing to do here: the navigation routes around the water and re-plans the routes it cut (mapEvents.js).
//   drop   contest it when near and strong enough: with the crate landing within DROP.lead seconds or down, the AI's own
//          ground forces within DROP.reach of it are weighed against the enemy forces it sees near the crate; with the
//          edge (DROP.edge times theirs, plus a margin), up to DROP.squad of the nearest (idle first) go for it: a
//          collect order once the crate is down and in sight, an assault move to it before. Re-ordered at most every
//          DROP.every seconds per drop, so the planner and this hook never hand units back and forth each plan.
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { moveGroup } from './actionOrders.js';
import { returnToBase } from './actionAir.js';
import { MEV_KIND, stormOver } from './mapEvents.js';

const STORM_LEAD = 20;
export const DROP = { lead: 15, reach: 18, enemyReach: 9, edge: 1.3, margin: 4, squad: 6, min: 2, every: 12 };
const power = (u) => (ACTION_UNITS[u.type].atk || 0) * Math.max(.25, u.hp / u.maxHp);

export function mapEventsAI(game, civ) {
  const M = game.mapEvents;
  if (!M || !M.list.length || !civ.alive || civ.horde || !civ.aiPlan) return;
  for (const e of M.list) {
    if (e.ph === 2) continue;
    if (e.k === MEV_KIND.STORM) stormAvoid(game, civ);
    else if (e.k === MEV_KIND.DROP && (e.ph === 1 || e.at - game.time <= DROP.lead)) contestDrop(game, civ, civ.aiPlan, e);
  }
}

function stormAvoid(game, civ) {
  for (const u of game.units.values()) {
    if (u.owner !== civ.id || u.grounded || u.hp <= 0 || !ACTION_UNITS[u.type].air) continue;
    const o = u.airOrder;
    if (o?.kind === 'return') continue;
    const p = o?.point || o?.route?.[0] || u.goal;
    if (p && stormOver(game, p, STORM_LEAD)) returnToBase(game, u, null);
  }
}

function contestDrop(game, civ, p, e) {
  const held = p.mevDrop;
  if (held && held.id === e.id && game.time - held.at < DROP.every) return;
  const mine = [], foes = [];
  for (const u of game.units.values()) {
    if (u.hp <= 0 || u.inside) continue;
    const d = ACTION_UNITS[u.type];
    if (d.air || !(d.atk > 0)) continue;
    if (u.owner === civ.id) { if (!u.auto && distance(u, e) < DROP.reach) mine.push(u); }
    else if (game.hostile(civ.id, u.owner) && distance(u, e) < DROP.enemyReach && game.sees(civ, u)) foes.push(u);
  }
  if (mine.length < DROP.min) return;
  let ours = 0, theirs = 0;
  for (const u of foes) theirs += power(u);
  // idle units first, then the nearest
  mine.sort((a, b) => (a.goal ? 1 : 0) - (b.goal ? 1 : 0) || distance(a, e) - distance(b, e) || a.id - b.id);
  const squad = mine.slice(0, Math.max(DROP.squad, Math.min(mine.length, foes.length + 2)));
  for (const u of squad) ours += power(u);
  if (ours < theirs * DROP.edge + DROP.margin) return;
  const cache = game.materialCaches.get(e.cache);
  const order = cache?.active && civ.visible[cache.tile]
    ? game.command(civ.id, { c: 'collect', cache: cache.id, units: squad.map((u) => u.id) })
    : moveGroup(game, squad, { x: e.x, z: e.z }, { mode: 'assault' });
  if (order?.error) return;
  p.mevDrop = { id: e.id, at: game.time, ids: squad.map((u) => u.id) };
}
