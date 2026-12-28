// Stand-ins for a human seat (fb/aiplay, 2026-12-25; tools/ai-play-probe.mjs). Never set in play: a probe sets
// civ.aiPlan.script = { proxy: 'strong' | 'weak', human: true } on an AI seat, and the AI planner then plays that seat
// the way the user plays (telemetry, se_telemetry 639edc / 57da70 / 4b0879: human-vs-Adaptive matches won in 23-41 min).
//
//  strong: the user's opening. Materials Processors and Energy Generators in every ring site before troops, a captured
//          city settled as soon as its headquarters is affordable (the user's second headquarters stood at minute 3,
//          the AI's at minute 9-10), the next tier as soon as it can be paid, processor levels bought at once, and an
//          early armoured push (the user's five tanks at minute 7) pressed home with no breathers. It plans at the top
//          of the skill band (level 4: Brutal's reactions and judgment).
//  weak:   a slow, passive player: Standard's skill (level 1), no attack before minute 22, a turtle's works and a slow
//          build-up. Used to check that the AI does not crush a struggling player in the first minutes.
//
// `human: true` makes the rest of the AI treat the seat as a human player (actionAIAdaptive.humanSide). Its economy runs
// here, outside the AI's own build lists, so improving the AI's economy does not improve the proxy's; its tactics and
// production share the AI's code (a stronger AI makes a stronger proxy there, which only makes the after-numbers
// conservative).
import { ACTION_BUILDINGS } from './actionDefinitions.js';
import { worthBuilding } from './actionAIEconomy.js';   // baseui 2026-12-28b: the resource-building taper
import { advanceBase, construct, facilitiesAt, headquarters, openSlots, upgradeBuilding, settlementCost } from './actionBases.js';
import { TIERS } from './actionDefinitions.js';

export const PROXY = {
  strong: { level: 4, opening: 390, style: 'raider', pushAt: 13, breather: 0 },
  weak: { level: 1, opening: 1320, style: 'turtler', pushAt: 26, breather: 240 },
};
/** The proxy definition a seat plays (null for every real seat). */
export const proxyOf = (civ) => PROXY[civ?.aiPlan?.script?.proxy] || null;
// the strong proxy's cities by minute, as the user's (639edc: a second headquarters at minute 3, a third at 7.5, a fourth at
// 24, a fifth at 34; the human seats' mean, 2.3 bases at minute 8 and 3 at minute 15): [from s, cities]
const CITIES = [[0, 2], [420, 3], [1380, 4], [1980, 5], [2700, 6]];
export function proxyCities(game) { let n = 1; for (const [t, c] of CITIES) if (game.time >= t) n = c; return n; }
/** Whether a proxy seat may settle another city now (always for a real seat). */
export function proxySettles(game, civ) {
  if (civ.aiPlan?.script?.proxy !== 'strong') return true;
  let held = 0;
  for (const s of game.sites) if (s.owner === civ.id && s.hq) held++;
  return held < proxyCities(game);
}

// the strong proxy's build lists (the user's order: processors and generators first, then the vehicle works)
const MAIN = ['depot', 'power_plant', 'depot', 'motor_works', 'depot', 'barracks', 'heavy_weapons'];
const OUTER = ['depot', 'depot', 'power_plant', 'barracks', 'depot', 'motor_works', 'airfield'];

/**
 * The strong proxy's economy, run before production each plan. Returns the materials production must leave in hand
 * (a settlement or the next tier being saved for), or null when the seat is not a strong proxy.
 */
export function proxyEconomy(game, civ, bases, own) {
  const px = civ.aiPlan?.script?.proxy;
  if (px !== 'strong') return null;
  const highest = civ.age + 1;
  for (const s of bases) {
    const hq = headquarters(game, s);
    if (!hq?.done) continue;
    const facilities = facilitiesAt(game, s);
    if (openSlots(game, s).length && !facilities.some((b) => !b.done)) {
      const list = s === bases[0] ? MAIN : OUTER, have = {}, wanted = {};
      for (const b of facilities) have[b.type] = (have[b.type] || 0) + 1;
      const type = list.find((t) => (wanted[t] = (wanted[t] || 0) + 1) > (have[t] || 0) && ACTION_BUILDINGS[t].tier <= highest && worthBuilding(game, civ, t));
      if (type) construct(game, civ, s, type);
    }
    if (s.tier < 3 && !hq.project && (s === bases[0] || civ.res.materials > 900)) advanceBase(game, civ, s);
  }
  // processor and generator levels as soon as they can be paid (they pay back in about two minutes)
  const eco = [...game.buildings.values()].filter((b) => b.owner === civ.id && b.done && !b.project && (b.type === 'depot' || b.type === 'power_plant') && (b.level || 1) < highest)
    .sort((a, b) => (a.level || 1) - (b.level || 1) || a.id - b.id)[0];
  const cost = eco && ACTION_BUILDINGS[eco.type].levels?.cost[(eco.level || 1) - 1];
  if (cost && civ.res.materials > cost.materials + 40 && civ.res.energy > (cost.energy || 0) + 20) upgradeBuilding(game, civ, eco.id);
  // production keeps a settlement's price in hand, then the main base's next tier (a small screen first)
  const unsettled = proxySettles(game, civ) && bases.find((s) => !s.hq && !s.contested);
  if (own.length < 6) return 0;
  if (unsettled) return settlementCost(game, civ, unsettled.claimRoad).materials;
  const main = bases[0], hq = main && headquarters(game, main);
  if (main && main.tier < 3 && hq?.done && !hq.project) return TIERS[main.tier].cost.materials;
  return 0;
}
