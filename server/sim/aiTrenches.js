// The AI fights from trenches (fb/aitrench, 2026-12-24, user: "the AI still doesn't know how to use trenches, they never
// put troops in trenches"). Traced (docs/feedback/2026-12-18/progress/aitrench.md): the AI digs lines at its bases, its
// fronts and its forward posts (actionAIWorks), but only idle infantry at a base that belonged to no operation, picket
// or guard walked into them (actionAIWorks.manLines), so in the fights that matter they stood empty: when a base was
// attacked the Defending branch sent every defender to a point toward the attackers (actionAI approach) and re-ordered
// them there every pass, through the trenches and out the other side. In 3 traced matches the defenders spent 0.3 of
// 177 infantry-minutes in a trench.
//
// Now (actionAI calls these):
//  - manDefence: a defence (the Defending branch and a guard against a smaller raid) first puts infantry into the
//    completed trench sections within AI_TRENCH.reach of the defended base that face the attackers (or run across
//    their way in): one squad a section, the nearest free one within AI_TRENCH.pick, militia and rifles first. They are
//    left out of the defence's other orders while they hold (u.trenchPost), and refilled every pass.
//  - holdGround: idle infantry anywhere (a consolidated line, a picket, a forward post, an old or captured line) step
//    into a completed section within AI_TRENCH.idle of them that no one holds.
//  - Leaving: a holder is released (its post cleared, the ordinary orders take it again) when the operation draws it
//    for an attack, when the enemy within AI_TRENCH.flankRange is behind the line (flanked: cos < AI_TRENCH.flank of
//    the bearing to the fire step), when the attackers there outweigh all the AI's ground troops there AI_TRENCH.lost
//    to 1 (the position is lost), or after AI_TRENCH.hold s without an enemy in sight of it. A released squad rests
//    AI_TRENCH.rest s before it takes a post again (no churn). Posts are walked to in move mode (an attack-move would
//    chase the attackers off the line) and held in guard mode.
//  - actionAIWorks.emergencyTrench: an attacked base with fewer than three sections facing the attack digs a short
//    line toward it (paid like the AI's other works).
// Usable sections: completed, seen by the AI (the player's rule, actionNavigation.trenchPosition: your own or any you
// can see), not held by a hostile squad. The player's trench rules are unchanged: a squad still takes its firing
// position through actionCombat.manTrenches, one squad a bay.
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, trenchPosition } from './actionNavigation.js';
import { ENDGAME } from './endgame.js';

export const AI_TRENCH = { enabled: true, reach: 8, pick: 9, idle: 5, hold: 45, flank: -.3, flankRange: 4.5, lost: 2.2, most: 12, every: 4, rest: 20 };
// a released squad (u.trenchPost.off: until when) is not posted again for AI_TRENCH.rest s (no churn in and out)
// Pacing (the 48-match set fell from 35 to 30 ended): once the match is decided against this side (fb/endgame's own
// thresholds: past ENDGAME.real, the strongest rival ENDGAME.lead times its power) it no longer holds trenches, so the
// finishing assault is not stalled at every line. A close match, and every defence before minute 25, is unchanged.
export const beaten = (game, p) => game.time >= ENDGAME.real && !game.horde && (p?.adapt?.ratio ?? 1) <= 1 / ENDGAME.lead;
const quit = (own) => { for (const u of own) if (u.trenchPost && !u.trenchPost.off) u.trenchPost = null; };
const holds = (u) => !!u.trenchPost && !u.trenchPost.off;
const resting = (game, u) => !!u.trenchPost?.off && game.time < u.trenchPost.off;
const release = (game, u) => { u.trenchPost = { off: game.time + AI_TRENCH.rest }; };

const rifle = (u) => { const d = ACTION_UNITS[u.type]; return d.move === 'infantry' && !d.air && d.atk > 0 && d.cat !== 'artillery' && u.type !== 'engineer' && !d.defensiveOnly; };
const power = (u) => (ACTION_UNITS[u.type].atk || 0) * Math.max(.25, u.hp / u.maxHp);
/** True when u holds a trench firing position (stopped in a completed section). */
export const inTrench = (game, u) => !u.goal && !u.inside && !!trenchPosition(game, u, u.owner, .13);
/** Front of a section (unit vector the fire step faces): actionCombat.trenchCover, cos(bearing - facing) > 0 is the front. */
const front = (f) => ({ x: Math.sin(f.facing), z: Math.cos(f.facing) });
function facingOf(f, from, to) {
  const dx = dxBetween(from.x, to.x), dz = to.z - from.z, d = Math.hypot(dx, dz) || 1, n = front(f);
  return (dx * n.x + dz * n.z) / d;
}

/** The completed, usable sections within r of point (nearest first). */
export function sectionsNear(game, civ, point, r, enemy = []) {
  const out = [];
  for (const f of game.fieldworks.values()) {
    if (f.progress < 1 || !(f.owner === civ.id || civ.visible?.[f.tile])) continue;
    const c = { x: f.x ?? centerOf(f.tile).x, z: f.z ?? centerOf(f.tile).z };
    const d = distance(c, point);
    if (d > r) continue;
    if (enemy.some((e) => ACTION_UNITS[e.type].move === 'infantry' && distance(e, c) < .7)) continue;   // held by the enemy
    out.push({ f, c, d });
  }
  return out.sort((a, b) => a.d - b.d || a.f.tile - b.f.tile);
}

const heldBy = (own, c, skip) => own.some((u) => u.id !== skip && ACTION_UNITS[u.type].move === 'infantry' && (holds(u) && u.trenchPost.tile === c.tile || !u.goal && distance(u, c) < .55));

function post(game, u, s) {
  u.trenchPost = { tile: s.f.tile, x: s.c.x, z: s.c.z, at: game.time, seen: game.time };
}

/**
 * Release holders whose post no longer makes sense (see the header); returns the ids that still hold. `drafted`: ids the
 * caller is about to send elsewhere (an attack).
 */
export function reviewPosts(game, civ, own, enemy, drafted = null) {
  const keep = new Set();
  for (const u of own) {
    const tp = u.trenchPost;
    if (!tp || tp.off) { if (tp && game.time >= tp.off) u.trenchPost = null; continue; }
    const f = game.fieldworks.get(tp.tile);
    if (!f || f.progress < 1 || drafted?.has(u.id) || u.hp <= 0) { u.trenchPost = null; continue; }
    const near = enemy.filter((e) => !ACTION_UNITS[e.type].air && distance(e, tp) < AI_TRENCH.flankRange);
    if (near.length) tp.seen = game.time;
    const flanked = near.some((e) => facingOf(f, tp, e) < AI_TRENCH.flank);
    // the side's whole local strength (holders and the troops fighting round them), not the holders alone
    const mine = own.filter((v) => !ACTION_UNITS[v.type].air && distance(v, tp) < AI_TRENCH.flankRange);
    const lost = near.reduce((n, e) => n + power(e), 0) > AI_TRENCH.lost * Math.max(1, mine.reduce((n, v) => n + power(v), 0));
    if (flanked || lost) { release(game, u); continue; }
    if (game.time - tp.seen > AI_TRENCH.hold) { u.trenchPost = null; continue; }
    // arrived (a post is walked to in move mode, so an attack-move does not chase it off the way): guard mode, and
    // actionCombat.manTrenches sets it on the fire step
    if (!u.goal && u.mode === 'move' && distance(u, tp) < 1.2) { u.mode = 'guard'; u.manned = false; }
    keep.add(u.id);
  }
  return keep;
}

/**
 * A defence of `site` against attackers coming from `vanguard`: fills the sections facing them with infantry from
 * `group` (nearest first) and returns the ids now holding a post (the caller leaves them out of its other orders).
 */
export function manDefence(game, civ, p, group, site, vanguard, enemy, moveGroup) {
  if (!AI_TRENCH.enabled) return new Set();
  const own = group.filter((u) => !ACTION_UNITS[u.type].air);
  if (beaten(game, p)) { quit(own); return new Set(); }
  const holding = reviewPosts(game, civ, own, enemy);
  // a holder that was drawn off its post (a fight beside it) walks back when it is free again
  for (const u of own) if (holding.has(u.id) && !u.goal && !u.attack && distance(u, u.trenchPost) > 1.2) moveGroup(game, [u], u.trenchPost, { mode: 'move', urgent: true, exact: true });
  if (!vanguard) return holding;
  const sections = sectionsNear(game, civ, site, AI_TRENCH.reach, enemy)
    // the ones that face the attackers' way in (their fire step toward the vanguard), not those behind the base
    .filter((s) => facingOf(s.f, s.c, vanguard) > .2)
    .slice(0, AI_TRENCH.most);
  const free = own.filter((u) => rifle(u) && !holds(u) && !resting(game, u) && !u.inside && !(u.brokenUntil > game.time))
    .sort((a, b) => Number(b.type === 'militia') - Number(a.type === 'militia') || a.id - b.id);
  const taken = new Set();
  for (const s of sections) {
    if (heldBy(own, { ...s.c, tile: s.f.tile })) continue;
    let best = null, bd = AI_TRENCH.pick;
    for (const u of free) { if (taken.has(u.id)) continue; const d = distance(u, s.c); if (d < bd) { bd = d; best = u; } }
    if (!best) continue;
    taken.add(best.id);
    post(game, best, s);
    holding.add(best.id);
    if (!inTrench(game, best) || distance(best, s.c) > .8) moveGroup(game, [best], s.c, { mode: 'move', urgent: true, exact: true });
  }
  if (taken.size) p.trenchManned = (p.trenchManned || 0) + taken.size;
  return holding;
}

/**
 * Idle infantry that are not on a job step into a free section within AI_TRENCH.idle (a held line, a forward post, a
 * captured or abandoned one). At most `orders` orders.
 */
export function holdGround(game, civ, p, own, enemy, busy, moveGroup, orders = 4) {
  if (!AI_TRENCH.enabled || game.time < (p.trenchHoldAt || 0)) return;
  p.trenchHoldAt = game.time + AI_TRENCH.every;
  if (beaten(game, p)) { quit(own); return; }
  reviewPosts(game, civ, own, enemy, busy);
  const idle = own.filter((u) => rifle(u) && !busy.has(u.id) && !holds(u) && !resting(game, u) && !u.goal && !u.attack && !u.inside && !u.groupJob &&
    !(u.brokenUntil > game.time) && game.time - (u.lastCombat ?? -99) > 5 && !inTrench(game, u));
  for (const u of idle) {
    if (orders <= 0) break;
    const s = sectionsNear(game, civ, u, AI_TRENCH.idle, enemy).find((s) => !heldBy(own, { ...s.c, tile: s.f.tile }, u.id));
    if (!s) continue;
    post(game, u, s);
    moveGroup(game, [u], s.c, { mode: 'move', urgent: true, exact: true });
    orders--;
  }
}
