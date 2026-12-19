// Troop micro behaviour (combat agent, 2026-12-12): the server decides what each ground unit is doing tactically
// (standing, in cover, prone, rushing, broken and falling back, diving from a blast; hull-down or reversing for a
// vehicle) and the client plays the matching animation from a compact posture code on the wire.
//
// Cost: one pass over the units per tick, but each unit thinks only every THINK_EVERY ticks (time-sliced by id), and
// only a unit that is in or near combat does any spatial query. No allocation per tick: the helpers reuse module arrays.
//
// Wire (proposed to the server agent in docs/agents/REQUESTS.md; documented in docs/balance/DESIGN.md §Behaviour):
//   unit record flags [8], bits 17-19: posture (POSTURE below), bits 20-21: suppression level (0 calm .. 3 pinned),
//   bits 22-23: dig-in level (R51, infantryBehaviour.DIG).
//   Changes are rare (a posture holds for >= 0.5 s by construction), so the extra full records stay cheap.
import { ACTION_UNITS } from './actionDefinitions.js';
import { suppressionOf } from './actionUpgrades.js';
import { infantryThink } from './infantryBehaviour.js';
import { vehicleThink } from './vehicleBehaviour.js';

export const POSTURE = Object.freeze({
  STAND: 0,      // default: standing, walking, idle
  COVER: 1,      // crouched / kneeling behind cover, firing from it
  PRONE: 2,      // lying down: pinned by suppression or prone firing position
  RUSH: 3,       // bounding: sprinting from one cover to the next, weapons low
  RETREAT: 4,    // broken: falling back, not firing (infantry); a vehicle withdrawing
  DIVE: 5,       // transient (about 1.2 s): hit the dirt after a blast or grenade landed close
  HULL_DOWN: 6,  // vehicle: halted behind a crest, hull masked, turret exposed
  REVERSE: 7,    // vehicle: backing away, front armour still to the enemy
});
export const POSTURE_NAMES = Object.keys(POSTURE).map((k) => k.toLowerCase());
export const POSTURE_SHIFT = 17;
export const SUPP_SHIFT = 20;
export const DUG_SHIFT = 22;   // R51: bits 22-23, the squad's dig-in level (infantryBehaviour.DIG: 1 foxholes, 2 a scrape line)
// suppression points (0..100) at which a squad reads as shaken (1), suppressed (2) and pinned (3)
export const SUPP_LEVELS = [15, 40, 75];
export const THINK_EVERY = 5;   // ticks between two decisions of one unit (0.5 s at 10 Hz)

export function suppLevel(u, time) {
  const s = u.supp ? suppressionOf(u, time) : 0;
  return s >= SUPP_LEVELS[2] ? 3 : s >= SUPP_LEVELS[1] ? 2 : s >= SUPP_LEVELS[0] ? 1 : 0;
}

/** The behaviour bits OR-ed into a unit's wire flags (actionGame.unitRecord). */
export function behaviourBits(u, time) {
  return ((u.posture || 0) & 7) << POSTURE_SHIFT | (suppLevel(u, time) & 3) << SUPP_SHIFT | ((u.dug | 0) & 3) << DUG_SHIFT;
}

/** Set a posture, holding it at least `hold` seconds (no flicker on the wire). Returns true when it changed. */
export function setPosture(game, u, posture, hold = .5) {
  if (u.posture === posture) { if (hold > 0) u.postureUntil = Math.max(u.postureUntil || 0, game.time + hold); return false; }
  if (u.postureUntil > game.time && posture !== POSTURE.DIVE && posture !== POSTURE.RETREAT) return false;
  u.posture = posture;
  u.postureUntil = game.time + hold;
  return true;
}

/** Once per tick, before targeting (actionCombat). Time-sliced: each unit thinks every THINK_EVERY ticks. */
export function behaviourStep(game) {
  const slice = game.tickN % THINK_EVERY;
  for (const u of game.units.values()) {
    if (u.inside || u.hp <= 0 || (u.id % THINK_EVERY) !== slice) continue;
    const def = ACTION_UNITS[u.type];
    if (!def || def.air) continue;
    if (def.move === 'infantry') infantryThink(game, u, def);
    else vehicleThink(game, u, def);
  }
}
