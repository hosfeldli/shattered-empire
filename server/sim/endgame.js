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

export const ENDGAME = { real: 1500, lead: 2.5, left: 3, hold: 20, forward: true, onward: true, duel: true, march: true };

/** True when `civ` (plan p) has the match won and is finishing a rival that holds at most ENDGAME.left bases. */
export function decided(game, p, target, enemyBases) {
  if (!target || p.state !== 'Final Assault' || !p.crush || game.horde || game.time < ENDGAME.real) return false;
  if (!((p.adapt?.ratio ?? 0) >= ENDGAME.lead)) return false;
  return enemyBases.filter((s) => s.owner === target.owner && s.hq).length <= ENDGAME.left;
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
