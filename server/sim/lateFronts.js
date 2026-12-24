// The last stretch of 4-player matches (ffapace lane, 2026-12-23). After the pacing pass, AI-only matches on the 2-player
// maps ran 32-39 minutes, but the 4-player maps still ran 42-54 (Crossroads 53, Stepping Stones 54). Traces of the last
// stretch (docs/feedback/2026-12-18/progress/ffapace.md) showed three causes, each answered here. Nothing here acts
// before minute 18 of real time, so the openings, the first pushes and the first battles are untouched.
//
// 1. One objective at a time (SECOND_FRONT). A leader with a crushing army (traced: Crossroads seed 1, 124-157 units
//    against 16-45) took the rivals' bases one by one, about three minutes each, while a beaten rival sat on its last
//    base for eleven minutes until the main army got round to it. Now an AI in a Final Assault with crushing odds
//    (CRUSH.odds, 3:1) detaches a second front against another rival's base: enough troops for SECOND_FRONT.need times
//    what is known to hold it, at most SECOND_FRONT.share of the strike force, and never so many that the main thrust
//    drops below SECOND_FRONT.keep times its own objective. A rival's last base ranks first, then a different rival
//    from the main objective's owner. The front runs as an operation of its own (actionAIOps.runOperation on a shadow
//    of the plan: its own forces, march, muster, capture and timeouts), and ends when it takes the base, is beaten
//    (under SECOND_FRONT.beaten of its strength) or runs past SECOND_FRONT.span s; its troops then rejoin the main army.
//    On a 2-player map the second front only opens against a second base of the one rival when the map has 3+ seats,
//    so 2-player matches play as before.
// 2. Straight-line objectives (ROUTE_RANK). Closing in, the objective ranking measured the straight line from home to
//    each enemy base. On Stepping Stones (seed 1, minutes 25-44) the winning team's two 100-150 unit armies spent 19
//    minutes on a Final Assault on Gullhaven, 125 away as the crow flies; the ground route there runs past Rockpool, the
//    other rival's last base, and the armies jammed at its island while Rockpool itself was never the objective. From
//    minute ROUTE_RANK.from (real time), closing in, the ranking uses the ground route's length (actionAIOps.routeAlong,
//    cached A*), so a base on the way ranks before the one behind it.
// 3. Rivals ally against a runaway leader (COALITION). In a free-for-all with three or more sides alive, from minute
//    COALITION.from, when one side's power (actionAIAdaptive.powers: army, income, bases) reaches COALITION.start times
//    the next strongest, the AI rivals stop fighting each other: a pact (ActionGame.hostile) until the leader falls back
//    under COALITION.end times the next, a rival falls, or only two sides are left. Everyone is told ("Rivals are allying
//    against <leader>"). Only AIs join; when a human is among the rivals there is no pact (a player is never bound by an
//    agreement it did not make, and two AIs are not freed to turn on a weak human together). Their committed troops
//    count together in the odds (actionAI.alliedObjectives) and they converge on the leader's bases.
//    Only against a human leader (COALITION.aiLeader false). Measured in AI-only Crossroads matches with an AI leader
//    as well, it made them longer, not shorter (6 seeds: median 54.5 -> 61 minutes; seed 3 41 -> 63): the rivals stopped
//    wearing each other down and the leader had to beat each one at full strength. Against a runaway human it is the
//    anti-snowball moment it is meant to be; AI-only matches play without it.
//
// Determinism: no randomness; the front lives in the AI plan (p.front, plain data, saved with it), the pact in
// game.coalition (saved by persist.js). Cost: the front's operation is one more runOperation per plan for the AIs that
// have one; the route ranking is a cached coarse A* per enemy base; the pact check runs every 10 s.
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { lateClock } from './mapPace.js';
import { allyClaim, capturer, leavePicket, routeAlong, runOperation } from './actionAIOps.js';
import { CRUSH } from './pacing.js';

export const SECOND_FRONT = {
  from: 1500,   // late-game clock (mapPace.lateClock) s
  real: 1080,   // and never before minute 18 of real time
  lead: 2,      // the AI's side has at least this power ratio over the strongest rival side (actionAIAdaptive a.ratio)
  army: 50,     // ground combat units the AI needs
  need: 1.6,    // the front's strike force against what is known to hold its objective
  share: .35,   // at most this share of the strike force
  keep: 2,      // the main thrust keeps at least these odds on its own objective
  min: 12, max: 45,   // units in the front
  apart: 14,    // the second objective lies at least this far from the main one
  span: 420,    // s a front may run
  stall: 150,   // s without progress (the operation's own measure) end it
  beaten: .35,  // ends below this share of its starting strength
  every: 20,    // s between checks for a new front
  avoid: 240,   // s a beaten front's objective is not chosen again
};
// switches for the balance tools (each rule can be measured alone); all on in play
export const LATE_FRONTS = { front: true, route: true, coalition: true };
export const ROUTE_RANK = { from: 900 };
export const COALITION = { from: 1200, start: 1.8, end: 1.3, every: 10, again: 300, aiLeader: false };

const strength = (u) => ACTION_UNITS[u.type].atk * Math.max(.25, u.hp / u.maxHp);
const fighter = (u) => { const d = ACTION_UNITS[u.type]; return !d.air && d.atk > 0 && u.type !== 'engineer' && u.type !== 'militia' && u.type !== 'scout_buggy' && u.type !== 'recon_drone' && d.ability !== 'repair'; };
function note(game, p, text) {
  game.tm?.aiNote(p, text);
  p.notes.unshift({ time: Math.round(game.time), text });
  if (p.notes.length > 18) p.notes.pop();
}

// ---------------------------------------------------------------- 1. the second front
/** Unit ids the second front holds (kept out of the main operation and the other drafts). */
export const frontIds = (p) => (p.front ? p.front.ids : []);

/**
 * Opens a second front when the main Final Assault has crushing odds. `odds(site, share)`: the strike force's odds on a
 * site with `share` of it; `left(site)`: the bases its owner has left. Called from the planner's objective section.
 */
export function openFront(game, civ, p, owned, target, enemyBases, odds, left, duel = false) {
  if (!LATE_FRONTS.front || p.front || game.horde || p.state !== 'Final Assault' || !target?.hq || game.time < (p.frontAt ?? 0)) return null;
  if (game.time < SECOND_FRONT.real || lateClock(game) < SECOND_FRONT.from) return null;
  p.frontAt = game.time + SECOND_FRONT.every;
  // a clear lead in the match (actionAIAdaptive's side ratio: its side's power over the strongest rival side's), not only
  // crushing local odds: an AI behind in the match that outnumbers one base's garrison keeps its army together
  if (!(odds(target, 1) >= CRUSH.odds) || !((p.adapt?.ratio ?? 0) >= SECOND_FRONT.lead)) return null;
  const pool = owned.filter((u) => fighter(u) && !u.inside && u.hp > u.maxHp * .5);
  if (pool.length < SECOND_FRONT.army) return null;
  // fb/endgame (endgame.js ENDGAME.duel): a decided duel may open the front on another base of the same rival
  const sameOwnerOk = duel || game.civs.filter((c) => !c.horde && !c.isRebel).length >= 3;
  const avoid = p.frontAvoid && p.frontAvoid.until > game.time ? p.frontAvoid.site : null;
  let best = null;
  for (const s of enemyBases) {
    if (s.id === target.id || !s.hq || s.id === avoid || distance(s, target) < SECOND_FRONT.apart) continue;
    if (s.owner === target.owner && !sameOwnerOk) continue;
    if (allyClaim(game, civ, s.id)) continue;
    // the smallest share of the strike force that has SECOND_FRONT.need odds there, if the main thrust can spare it
    const share = SECOND_FRONT.need / Math.max(.01, odds(s, 1));
    if (share > SECOND_FRONT.share || odds(target, 1 - share) < SECOND_FRONT.keep) continue;
    const score = distance(s, target) * .5 + (left(s) === 1 ? -40 : 0) + (s.owner !== target.owner ? -20 : 0) + share * 30;
    if (!best || score < best.score || score === best.score && s.id < best.s.id) best = { s, share, score };
  }
  if (!best) return null;
  // the troops nearest the second objective, enough for the share of the strike force (and 3 squads that can capture)
  const total = pool.reduce((n, u) => n + strength(u), 0), want = total * Math.max(best.share, .15);
  const sorted = [...pool].sort((a, b) => distance(a, best.s) - distance(b, best.s) || a.id - b.id);
  const group = [];
  let got = 0;
  for (const u of sorted) { if (group.length >= SECOND_FRONT.max || group.length >= SECOND_FRONT.min && got >= want) break; group.push(u); got += strength(u); }
  if (group.filter(capturer).length < 3) for (const u of sorted) { if (group.filter(capturer).length >= 3) break; if (capturer(u) && !group.includes(u)) group.push(u); }
  if (group.length < SECOND_FRONT.min) return null;
  const ids = group.map((u) => u.id), taken = new Set(ids);
  p.troops = (p.troops || []).filter((id) => !taken.has(id));
  p.front = { site: best.s.id, owner: best.s.owner, ids, started: game.time, start: Math.round(got), plan: { state: 'Final Assault', target: best.s.id, progressAt: game.time, failures: 0 } };
  p.fronts = (p.fronts || 0) + 1;
  note(game, p, `Second front: ${ids.length} units detached against ${game.siteById.get(best.s.id)?.name || 'a second base'}.`);
  return p.front;
}

// the plan fields the front's operation keeps for itself (the rest is read from the AI's plan)
const OWN = ['state', 'target', 'op', 'lastOp', 'troops', 'progressAt', 'failures', 'capture', 'crush', 'ruinAt', 'axisLog', 'corridorCache', 'nuke', 'waves'];

/** Runs the second front's operation (every plan while there is one); ends it when it is done, beaten or stale. */
export function runFront(game, civ, p, owned, enemy, home) {
  const fr = p.front;
  if (!fr) return;
  const live = game.siteById.get(fr.site);
  const byId = new Map(owned.map((u) => [u.id, u]));
  const units = fr.ids.map((id) => byId.get(id)).filter(Boolean);
  fr.ids = units.map((u) => u.id);
  const end = (text, beaten = false) => {
    if (beaten) p.frontAvoid = { site: fr.site, until: game.time + SECOND_FRONT.avoid };
    p.front = null;
    p.frontAt = game.time + SECOND_FRONT.every;
    if (text) note(game, p, text);
  };
  const name = live?.name || 'the second objective';
  if (!live) return end(null);
  if (live.owner === civ.id) { leavePicket(game, civ, p, owned, live); p.frontsWon = (p.frontsWon || 0) + 1; return end(`Second front took ${name}.`); }
  const hostileOwner = live.owner >= 0 && game.hostile(civ.id, live.owner) && game.civs[live.owner]?.alive;
  if (!hostileOwner && (live.hq || live.owner >= 0) || allyClaim(game, civ, live.id)) return end(null);
  const now = units.reduce((n, u) => n + strength(u), 0);
  if (units.length < 4 || now < fr.start * SECOND_FRONT.beaten) return end(`Second front on ${name} beaten off: the troops rejoin the main army.`, true);
  const sp = Object.create(p);
  for (const k of OWN) sp[k] = fr.plan[k] ?? null;
  sp.state = 'Final Assault'; sp.target = fr.site; sp.troops = fr.ids.slice(); sp.axisLog ??= []; sp.waves = [];
  if (game.time - fr.started > SECOND_FRONT.span || sp.failures >= 5 || game.time - (sp.progressAt ?? game.time) > SECOND_FRONT.stall) return end(`Second front on ${name} called off.`, true);
  // the objective as this AI knows it (the live headquarters once in sight: the operation then takes the ruin)
  const target = civ.siteIntel.get(fr.site) || { id: live.id, x: live.x, z: live.z, radius: live.radius, owner: live.owner, hq: -1, tier: live.tier, presumed: true };
  runOperation(game, civ, sp, units, enemy, home, target);
  const plan = {};
  for (const k of OWN) if (sp[k] != null && k !== 'waves' && k !== 'nuke') plan[k] = sp[k];
  if (plan.axisLog?.length > 12) plan.axisLog = plan.axisLog.slice(-12);
  fr.plan = plan;
}

// ---------------------------------------------------------------- 2. objectives by the ground route
const routeMemo = new WeakMap();
/** The ground-route length from `home` to an objective (straight line when there is none); cached for two minutes. */
export function routeDistance(game, home, s) {
  let memo = routeMemo.get(game);
  if (!memo) routeMemo.set(game, memo = new Map());
  const key = `${Math.round(home.x)}:${Math.round(home.z)}:${s.id}`;
  const hit = memo.get(key);
  if (hit && game.time - hit.at < 120) return hit.d;
  const R = routeAlong(game, home, s);
  const d = R ? Math.max(distance(home, s), R.total) : distance(home, s);
  memo.set(key, { d, at: game.time });
  return d;
}
/** The home-to-objective distance the closing ranking uses. */
export const rankDistance = (game, home, s, closing) => (LATE_FRONTS.route && closing && game.time >= ROUTE_RANK.from ? routeDistance(game, home, s) : distance(s, home));

// ---------------------------------------------------------------- 3. the coalition against a runaway leader
const coalitionAt = new WeakMap();
/** Whether two civs are bound by the coalition's pact (no fighting between them while it lasts). */
export const inPact = (game, a, b) => { const k = game.coalition; return !!k && a !== b && k.members.includes(a) && k.members.includes(b); };

/**
 * Every COALITION.every s (called by the AI planner): forms, keeps or ends the coalition. `powers(game)`: each civ's
 * power (actionAIAdaptive.powers).
 */
export function coalitionStep(game, powers) {
  const bucket = Math.floor(game.time / COALITION.every);
  if (coalitionAt.get(game) === bucket) return game.coalition || null;
  coalitionAt.set(game, bucket);
  if (!LATE_FRONTS.coalition || game.horde || game.teamSize > 1) return null;
  const sides = game.civs.filter((c) => c.alive && !c.horde && !c.isRebel);
  const teams = new Set(sides.map((c) => c.team));
  const k = game.coalition;
  if (teams.size !== sides.length || sides.length < 3) { if (k) dissolve(game, 'Only two sides are left: the alliance against {leader} is over.'); return null; }
  const pw = powers(game);
  const ranked = [...sides].sort((a, b) => pw[b.id] - pw[a.id] || a.id - b.id);
  const [lead, next] = ranked;
  if (k) {
    const leader = game.civs[k.leader];
    const fallen = k.members.some((id) => !game.civs[id]?.alive);
    const others = sides.filter((c) => c.id !== k.leader).sort((a, b) => pw[b.id] - pw[a.id]);
    if (!leader?.alive || fallen || !others.length || pw[k.leader] < COALITION.end * pw[others[0].id]) {
      dissolve(game, leader?.alive && !fallen ? '{leader} is no longer out of reach: the alliance against it breaks up.' : 'The alliance against {leader} breaks up.');
      return null;
    }
    return k;
  }
  if (game.time < COALITION.from || game.time < (game.coalitionEnded ?? -1e9) + COALITION.again) return null;
  if (!(pw[lead.id] >= COALITION.start * Math.max(1, pw[next.id]))) return null;
  const rivals = sides.filter((c) => c !== lead);
  if (rivals.some((c) => !c.isAI || !c.aiPlan)) return null;   // only AIs join, and only when every rival is an AI
  if (lead.isAI && !COALITION.aiLeader) return null;   // only against a human leader (see the header)
  game.coalition = { leader: lead.id, members: rivals.map((c) => c.id), since: Math.round(game.time) };
  game.notify(-1, `Rivals are allying against ${lead.name}: ${rivals.map((c) => c.name).join(', ')} stop fighting each other.`, { kind: 'diplo', level: 'major' });
  return game.coalition;
}
function dissolve(game, text) {
  const k = game.coalition;
  game.coalition = null;
  game.coalitionEnded = game.time;
  if (k && text) game.notify(-1, text.replace('{leader}', game.civs[k.leader]?.name || 'the leader'), { kind: 'diplo', level: 'major' });
}
