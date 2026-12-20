// Late-game tempo: waves, team offensives and the aggression curve (2026-12-19, user: "over time, the troop caps should
// increase past 300 to speed up the late game and the AI should become more aggressive and have better pushes and
// waves"). The strategic layer on top of the Adaptive beats (actionAIAdaptive) and the operations (actionAIOps); the
// early game (raids, probes, the first pushes, the anti-snowball guard before minute 15) is untouched.
//
//  1. Aggression curve. tempo(game) rises from 0 at WAVES.ramp[0] (minute 20, when the supply limit starts to grow:
//     actionProduction.SUPPLY_GROWTH) to 1 at WAVES.ramp[1]. With it the breathers and the consolidation between
//     pushes shorten, a push needs less of a lead in the field, and the home reserve shrinks.
//  2. Waves. A late operation (approachMarch) used to be fed one unit at a time: every new unit walked alone from its
//     factory to the front and met the defenders alone. Now units that join a late operation after it set out gather at
//     the staging point and go forward together as a follow-up wave once WAVES.packet of them are there (or the oldest
//     has waited WAVES.hold s), so the defender faces wave after wave instead of a trickle, and has no quiet minute to
//     rebuild between them.
//  3. Team offensives (4v4). Late in a match a team's AIs converge on one enemy base (the team focus: the lead AI's
//     objective) with a feint: one AI of three or more goes for a different base at the same time, to pull defenders
//     away. When a teammate launches a push, an AI whose army is nearly ready joins in at once (WAVES.join), so the
//     prongs step off together.
//  4. Wave log. p.waves records every wave launched (time, size, kind) for the balance tools and the spectator.
// Determinism: no randomness; all state lives in the AI plan (plain numbers) and is saved with it.
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';

export const WAVES = {
  ramp: [1200, 1800],   // s: the aggression curve rises from minute 20 to minute 30
  packet: 8,            // units that make a follow-up wave (or WAVES.share of the force, whichever is larger, at most 18)
  share: .2,
  hold: 70,             // s the first unit of a follow-up waits for the rest before the wave goes anyway
  behind: 22,           // a member this far behind the body of a late operation is a reinforcement, not part of it
  join: 40,             // s after a teammate's push starts in which a nearly ready AI joins it
  ready: .6,            // the share of its push size an AI needs to join a teammate's push
  log: 60,              // waves kept in p.waves
  solo: 2.5,
  beaten: 2,            // a rival down to this many bases is tracked down late (presumeBases)            // odds at which a late AI leaves a base an ally is already taking and goes for another one
};

/** The late-game aggression, 0 before minute 20 to 1 from minute 30. */
export function tempo(game) {
  const [a, b] = WAVES.ramp;
  return Math.max(0, Math.min(1, (game.time - a) / (b - a)));
}

/** Record a wave (balance tools, spectator). */
export function logWave(game, p, n, kind) {
  if (n <= 0) return;
  const log = p.waves ??= [];
  log.push({ t: Math.round(game.time), n, kind });
  if (log.length > WAVES.log) log.shift();
}

// ---------------------------------------------------------------- follow-up waves
/**
 * For a late operation's assault forces: the members that are reinforcements still gathering (far behind the body)
 * are held at `staging` until a packet forms; returns the set of held unit ids (the operation leaves them out of its
 * orders this plan). A packet that is ready is released (its members join the march) and logged as a wave.
 */
export function followUps(game, civ, p, op, assault, unitsOf, target, staging, moveGroup) {
  const held = new Set();
  if (!staging || tempo(game) <= 0) return held;
  const w = op.wave ??= { since: -1, n: 0 };
  let total = 0, gathering = [];
  for (const f of assault) {
    const ground = unitsOf(f).filter((u) => !ACTION_UNITS[u.type].air);
    total += ground.length;
    if (ground.length < 4) continue;
    const ds = ground.map((u) => distance(u, target)).sort((a, b) => a - b);
    const body = ds[Math.floor(ds.length * .35)];   // the leading third's depth: where the fight is
    // behind the body and not yet past the staging point (members already on the road between the two march on)
    const back = Math.max(body + WAVES.behind, distance(staging, target) - 4);
    for (const u of ground) if (distance(u, target) > back) gathering.push(u);
  }
  if (!gathering.length) { w.since = -1; return held; }
  const need = Math.min(18, Math.max(WAVES.packet, Math.round(total * WAVES.share)));
  if (w.since < 0) w.since = game.time;
  const there = gathering.filter((u) => distance(u, staging) < 6);
  if (there.length >= need || game.time - w.since >= WAVES.hold && there.length >= 3) {
    // release: the packet joins the march (approachMarch / march order it with the force)
    w.n++; w.since = -1;
    logWave(game, p, there.length, 'follow-up');
    return held;
  }
  for (const u of gathering) held.add(u.id);
  if (game.time - (w.orderAt ?? -99) > 12) {
    w.orderAt = game.time;
    const stray = gathering.filter((u) => distance(u, staging) > 5 && !u.attack && !(u.goal && distance(u.goal, staging) < 4));
    if (stray.length) moveGroup(game, stray, staging, { mode: 'assault' });
  }
  return held;
}

// ---------------------------------------------------------------- team offensives
const lateAIs = (game, civ) => game.civs.filter((c) => c.alive && c.aiPlan && !c.horde && game.allied(civ.id, c.id)).sort((a, b) => a.id - b.id);

/**
 * The rank bias (actionAI's objective ranking, lower is preferred) for an enemy base, from the allied AIs' objectives.
 * Early: teammates spread over different bases (+8), closing in they join a final assault (-25). Late (tempo): the
 * team converges on the lead AI's objective (the team focus), except the feint, which avoids it. A base this AI can take
 * on its own (`solo`: its strike force against the base's known defence, WAVES.solo or better) is not worth a second
 * army: a team that has won the field spreads over the enemy's remaining bases and takes them together (traced:
 * iron_front seed 5, four 85-145-unit armies marched 60-250 to one last base while the other rival lived on).
 */
export function teamBias(game, civ, siteId, closing, allyTargets, solo = 0) {
  const t = tempo(game), ally = allyTargets.has(siteId);
  const early = ally ? (closing ? -25 : 8) : 0;
  if (t <= 0) return early;
  if (ally && solo >= WAVES.solo) return 10;   // already in hand: go for another base
  const team = lateAIs(game, civ);
  if (team.length < 2) return early;
  const lead = team.find((c) => c !== civ && (c.aiPlan.state === 'Attacking' || c.aiPlan.state === 'Final Assault') && c.aiPlan.target);
  const focus = lead ? lead.aiPlan.target : 0;
  const feint = team.length >= 3 && team[team.length - 1] === civ;
  if (feint) return (focus === siteId ? 30 : ally ? 10 : 0) * t + early * (1 - t);
  return (focus === siteId ? -40 : ally ? -15 : 0) * t + early * (1 - t);
}

// ---------------------------------------------------------------- finding the last bases
/**
 * Late (tempo > 0): every base site the AI last saw held by a living rival, but without a headquarters, is presumed
 * rebuilt and becomes an objective (enemyBases gains it, marked presumed). Traced (compass_rose seed 9, minutes 39-53):
 * the winning team's 130-145-unit armies took neutral sites for 14 minutes while the last rival rebuilt out of sight on
 * sites they remembered as ruins. The army that marches there sees the truth (siteIntel refreshes in sight).
 * From the end of the ramp (tempo 1), a beaten rival (WAVES.beaten bases or fewer) whose bases the AI knows none of is
 * tracked down: its headquarters sites become presumed objectives (traced: compass_rose seed 2, a rival on one base
 * the winners had never seen survived 20 minutes against two 110-137-unit armies; its raids showed where it came from).
 */
export function presumeBases(game, civ, p, known, enemyBases, rival) {
  if (tempo(game) <= 0) return;
  const have = new Set(enemyBases.map((s) => s.id));
  for (const s of known) {
    if (!s.base || s.hq || have.has(s.id) || !rival(s.owner) || s.id === p.avoid && game.time <= p.avoidUntil) continue;
    enemyBases.push({ id: s.id, x: s.x, z: s.z, radius: s.radius, owner: s.owner, hq: -1, tier: s.tier || 1, presumed: true });
    have.add(s.id);
  }
  if (tempo(game) < 1) return;
  for (const c of game.civs) {
    if (c === civ || !rival(c.id) || enemyBases.some((s) => s.owner === c.id)) continue;
    const held = game.sites.filter((s) => s.slots && s.owner === c.id && s.hq);
    if (!held.length || held.length > WAVES.beaten) continue;
    for (const s of held) if (!have.has(s.id) && !(s.id === p.avoid && game.time <= p.avoidUntil))
      enemyBases.push({ id: s.id, x: s.x, z: s.z, radius: s.radius, owner: c.id, hq: -1, tier: 1, presumed: true });
  }
}

/** Late, closing in, a large army and no enemy base known while a rival lives: hunt for it before expanding. */
export function huntFirst(game, civ, enemyBases, closing, armySize, rival) {
  return tempo(game) > 0 && closing && !enemyBases.length && armySize >= 30 && game.civs.some((c) => c !== civ && rival(c.id));
}

/**
 * Late, closing in: the best-ranked base the army can take (odds >= 1.25) moves to the front of the objective list.
 * The planner judged only the top-ranked base; when that was a fortress it took neutral sites instead (seen for whole
 * minutes with 140-unit armies), although a weaker enemy base was within reach.
 */
export function preferAssailable(game, enemyBases, odds, closing) {
  if (!closing || tempo(game) <= 0 || enemyBases.length < 2 || odds(enemyBases[0]) >= 1.25) return;
  const i = enemyBases.findIndex((s) => odds(s) >= 1.25);
  if (i > 0) enemyBases.unshift(...enemyBases.splice(i, 1));
}

/** Whether a teammate's push started in the last WAVES.join s (late only): the AI joins it if nearly ready. */
export function teamPushing(game, civ) {
  if (tempo(game) <= 0) return null;
  for (const c of lateAIs(game, civ)) {
    if (c === civ) continue;
    const a = c.aiPlan.adapt;
    if (a && a.beat === 'push' && game.time - a.beatAt <= WAVES.join) return c;
  }
  return null;
}
