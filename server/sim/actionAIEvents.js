// The AI's answers to map events (Round 4, 2026-12-22; mapEvents.js), run after each AI plan (actionGame.runAI). Kept
// apart from the planner (actionAI*.js) on purpose: one call, read-mostly, and it only ever re-orders a few units.
//   storm  no aircraft into it: an airborne aircraft whose mission point lies under a storm that is live or breaks
//          within STORM_LEAD seconds turns for home now instead of being turned back at the edge (the simulation keeps
//          those on the ground from taking off under it).
// (The flood and the supply drop, and the AI's drop contest, were removed 2026-12-28.)
import { ACTION_UNITS } from './actionDefinitions.js';
import { returnToBase } from './actionAir.js';
import { MEV_KIND, stormOver } from './mapEvents.js';

const STORM_LEAD = 20;

export function mapEventsAI(game, civ) {
  const M = game.mapEvents;
  if (!M || !M.list.length || !civ.alive || civ.horde || !civ.aiPlan) return;
  for (const e of M.list) {
    if (e.ph === 2) continue;
    if (e.k === MEV_KIND.STORM) { stormAvoid(game, civ); return; }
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
