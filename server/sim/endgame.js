// A dominant AI finishes the match (fb/endgame, 2026-12-24). After the siege pass 33 of 48 two-player AI matches ended
// inside 40 minutes. In the open ones the leader typically had 100-145 units against a rival on one or two bases and
// took them one at a time: the army held the fallen headquarters' ruin for a minute (RUIN_MOVE_ON.hold), then the next
// objective was the base ranked nearest the leader's capital, not the one nearest the army, its rallies were laid out on
// the capital's side of it, and the second-front rule (lateFronts SECOND_FRONT) never opened in a 2-player match. Traced
// on serpentine seed 3, each base cost about three minutes of march and muster from 40-80 out, then fell in 1-2.
//
// Only when the match is decided: the AI's side has ENDGAME.lead times the strongest rival side's power (actionAIAdaptive
// a.ratio), its Final Assault has crushing odds on the objective (CRUSH.odds, p.crush), and the objective's owner holds
// at most ENDGAME.left bases. A close match, or a rival with a strong garrison at its choke (the odds fall below CRUSH.odds),
// plays as before. Nothing here acts before ENDGAME.real (minute 25 of real time).
//   0. No approach bounds (p.finish): the late approach march (actionAIOps.approachMarch) is skipped; the forces go
//      straight for their rallies and the short crushing muster (CRUSH.muster).
//   1. Forward staging: the operation's rallies and the march's way back are laid out from the AI's own base nearest the
//      objective (a captured city), when that is nearer the objective than its capital.
//   2. Onward to the nearest: when the objective's headquarters falls, the next objective is the rival's base nearest the
//      fallen one, after ENDGAME.hold s at the ruin (not RUIN_MOVE_ON.hold); a picket takes the ruin (managePickets).
//   3. Parallel fronts in a duel: the second front (lateFronts.openFront) may go to another base of the same rival, which
//      it otherwise does only with three or more sides.
import { distance } from './actionNavigation.js';

// polishai (2026-12-28): or, at ENDGAME.crushing times the rival side's power, a rival with up to ENDGAME.most bases (the
// compass_rose 4v4s: a last civ on 5 bases with a quarter of the leaders' power held out for 10-15 minutes)
export const ENDGAME = { real: 1500, lead: 2.5, left: 3, hold: 20, forward: true, onward: true, duel: true, march: true, crushing: 3.5, most: 6 };

/** True when `civ` (plan p) has the match won and is finishing a rival that holds at most ENDGAME.left bases. */
export function decided(game, p, target, enemyBases) {
  if (!target || p.state !== 'Final Assault' || !p.crush || game.horde || game.time < ENDGAME.real) return false;
  const ratio = p.adapt?.ratio ?? 0;
  if (!(ratio >= ENDGAME.lead)) return false;
  const left = enemyBases.filter((s) => s.owner === target.owner && s.hq).length;
  return left <= ENDGAME.left || ratio >= ENDGAME.crushing && left <= ENDGAME.most;
}

/** The anchor the operation stages from: the AI's base nearest the objective, if nearer than its capital. */
export function stagingHome(home, bases, target) {
  if (!ENDGAME.forward || !target) return home;
  let best = home, d = distance(home, target);
  for (const s of bases) { const e = distance(s, target); if (e < d - 1e-6 || e === d && s.id < best.id) { best = s; d = e; } }
  return best;
}

/** The next base for an army whose objective has fallen: the owner's base nearest the fallen site, others after. */
export function nearestOnward(fallen, enemyBases) {
  const left = enemyBases.filter((s) => s.id !== fallen.id && s.hq);
  const own = left.filter((s) => s.owner === fallen.owner), pool = own.length ? own : left;
  return pool.sort((a, b) => distance(a, fallen) - distance(b, fallen) || a.id - b.id)[0] || null;
}

// ---------------------------------------------------------------- a beaten side concedes (polishai, 2026-12-28)
// Jank list 34 ("1v1 matches drag on when the loser has many turreted bases") and the compass_rose 4v4s that ran to the
// 75-minute cap: a side with no chance left held out behind its works for 5-11 minutes after the match was decided (the
// strong-stand-in 1v1s: mean 4.9 min from a lasting 3:1 to the end, up to 11). A side made up only of AIs now concedes
// once it is plainly beaten: from minute CONCEDE.real, its power (actionAIAdaptive.powers: army, income, bases) at most
// CONCEDE.ratio of the strongest hostile side's and its headquarters at most CONCEDE.bases of that side's, both for
// CONCEDE.hold s without a break. Its civs fall as if their last headquarters had (actionGame.checkVictory, civ.concede)
// and the match ends as a 'Surrender' when no other rival is left. A side with a living human seat never concedes (a
// person decides that), nor does any side in a Blight match or the tutorial. Turrets stay what they were: a side that
// still holds a fair share of the map, or an army worth a quarter of the leader's, keeps fighting.
export const CONCEDE = { real: 1500, ratio: .3, bases: .5, hold: 180 };
/**
 * Every 10 s (actionAIAdaptive.updateStanding): `pw` each civ's power, `tp` team -> power. Marks civ.concede on every civ
 * of a beaten all-AI side and tells everyone; returns the number of civs that conceded this call.
 */
export function concedeStep(game, pw, tp, humanSide) {
  if (game.horde || game.tutorial || game.sandbox || game.over || game.time < CONCEDE.real) return 0;
  const hqs = new Map();
  for (const s of game.sites) if (s.slots && s.hq && s.owner >= 0 && game.civs[s.owner]?.alive) { const t = game.civs[s.owner].team; hqs.set(t, (hqs.get(t) || 0) + 1); }
  let fell = 0;
  for (const [team, mine] of tp) {
    const side = game.civs.filter((c) => c.alive && !c.horde && c.team === team);
    if (!side.length || side.some((c) => humanSide(c) || !c.aiPlan)) continue;
    let theirs = 0, lead = -1;
    for (const [t, v] of tp) if (t !== team && v > theirs && side.some((c) => game.civs.some((o) => o.alive && o.team === t && game.hostile(c.id, o.id)))) { theirs = v; lead = t; }
    const beaten = lead >= 0 && mine <= theirs * CONCEDE.ratio && (hqs.get(team) || 0) <= (hqs.get(lead) || 0) * CONCEDE.bases;
    const p0 = side[0].aiPlan;
    if (!beaten) { for (const c of side) c.aiPlan.concedeSince = undefined; continue; }
    const since = p0.concedeSince ?? game.time;
    for (const c of side) c.aiPlan.concedeSince = since;
    if (game.time - since < CONCEDE.hold) continue;
    for (const c of side) { c.concede = true; fell++; }
    const names = side.map((c) => c.name || 'The enemy').join(', ');
    game.notify(-1, `${names} ${side.length > 1 ? 'concede' : 'concedes'} the war: their last forces lay down their arms.`, { kind: 'fall' });
  }
  return fell;
}
