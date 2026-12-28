// Countermeasures (aircombat 2026-12-28, user: "All AA should launch small missiles that are fast, but easily avoided with
// flares or chaff"). Every crewed aircraft carries a basic dispenser: a few salvos of decoys a sortie, one salvo per
// cooldown, rearmed on the ground at its base (actionAir: the landing). A guided missile fired at an aircraft is answered at
// its LAUNCH (actionCombat.projectile, actionUnitUpgrades.lob): if a salvo is ready the aircraft fires it (flares against an
// infrared seeker, chaff against radar: the weapon's `seeker`), and the missile is fooled with the spec's `spoof` chance. A
// fooled missile flies onto the decoys behind the aircraft and bursts there harmlessly (projectile.decoy); one that sees
// through them flies on and hits. The fighter jet's Flares upgrade (baseMenuDefs: mods.flares) makes the dispenser strong.
// Deterministic: the chance is a hash of the tick and the two ids (no rng draw), so a replay decides the same way.
//
// Counterplay: a salvo per cooldown and a few a sortie, so massed AA (several launchers firing together) and a long fight
// over a SAM belt exhaust them; the Flares jet shrugs off a lone launcher but not a battery line.
import { ACTION_UNITS } from './actionDefinitions.js';
import { WEAPONS } from './weapons.js';
import { wrapX } from './actionNavigation.js';
import { emit } from './combat.js';

// charges: salvos a sortie; cooldown: seconds between salvos; spoof: chance a salvo fools the missile it answers.
export const CM = {
  basic: { charges: 3, cooldown: 4, spoof: .5 },
  // per airframe (the slow helicopter carries a little more; the bomber, a big target, fools fewer, the Warthog flies into the guns)
  helicopter: { charges: 4, cooldown: 4, spoof: .5 },
  bomber: { charges: 3, cooldown: 4, spoof: .45 },
  fighter: { charges: 3, cooldown: 4, spoof: .45 },
  jet_fighter: { charges: 3, cooldown: 4, spoof: .5 },
  // the fighter jet's Flares upgrade (mods.flares: its own cooldown, charges and spoof override these)
  upgraded: { charges: 8, cooldown: 2.5, spoof: .85 },
};
/** How far behind the aircraft (map units) a fooled missile bursts among the decoys. */
export const FLARE_DECOY = { back: .55 };

/** The countermeasures an aircraft carries, or null (drones: none). */
export function cmSpec(u) {
  const d = ACTION_UNITS[u?.type];
  if (!d?.air || d.kamikaze || d.drone || u.type === 'recon_drone' || !u.isUnit) return null;   // drones carry none
  const base = CM[u.type] || CM.basic;
  const f = u.mods?.flares;
  if (f) return { charges: f.charges ?? CM.upgraded.charges, cooldown: f.cooldown ?? CM.upgraded.cooldown, spoof: f.spoof ?? CM.upgraded.spoof };
  return base;
}

/** Salvos left this sortie (the HUD and tests). */
export const cmLeft = (u) => { const s = cmSpec(u); return s ? Math.max(0, s.charges - (u.cmUsed | 0)) : 0; };

const hash = (a, b, c = 0) => {
  let h = (a * 374761393 + b * 668265263 + c * 2147483647) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
};

/** The 'flare' event: a salvo of decoys from aircraft u. o: 'launch' (a missile launch answered); s: the shooter it answers
 *  (0: unknown); y: altitude; h: heading (rad, forward = (sin h, cos h)); ch: 1 chaff (radar), else flares; sp: 1 the missile
 *  was fooled, 0 it saw through them; cm: salvos left (n is the tick, emit). */
function cmEvent(game, u, source, chaff, fooled, left) {
  emit(game, { k: 'flare', a: u.tile, b: u.tile, s: source?.id || 0, t: u.id, bx: u.x, bz: u.z,
    y: Math.round((u.altitude || 0) * 100) / 100, h: Math.round((u.yaw || 0) * 1000) / 1000, o: 'launch',
    ch: chaff ? 1 : undefined, sp: fooled ? 1 : 0, cm: left });
}

/** Whether a weapon is a guided missile that aircraft countermeasures answer. */
export const decoyable = (weapon) => { const w = WEAPONS[weapon]; return !!w?.guided && (w.aaMissile || w.targets?.includes('air')); };

/**
 * A guided anti-aircraft missile was just launched at `target`: when a salvo is ready the aircraft dispenses it (flares, or
 * chaff against a radar seeker) and spends a charge; the missile is fooled with the spec's chance. Returns the point behind
 * the aircraft where a fooled missile bursts among the decoys, or null (no salvo, or not fooled).
 */
export function tryDecoy(game, target, weapon, shooter, seeker = null) {
  if (!target?.isUnit || target.grounded || !decoyable(weapon)) return null;
  const spec = cmSpec(target);
  if (!spec || (target.cmUsed | 0) >= spec.charges || (target.flareReady || 0) > game.time) return null;
  target.flareReady = game.time + spec.cooldown;
  target.cmUsed = (target.cmUsed | 0) + 1;
  const chaff = (seeker || WEAPONS[weapon]?.seeker) === 'radar';
  const fooled = hash(game.tickN, target.id, (shooter?.id | 0) + 17) < spec.spoof;
  cmEvent(game, target, shooter, chaff, fooled, spec.charges - target.cmUsed);
  if (!fooled) return null;
  const yaw = target.yaw || 0;
  return { x: Math.round(wrapX(target.x - Math.sin(yaw) * FLARE_DECOY.back) * 1000) / 1000,
    z: Math.round((target.z - Math.cos(yaw) * FLARE_DECOY.back) * 1000) / 1000 };
}

/** Rearmed on the ground at its base: a full dispenser again. */
export function rearmCountermeasures(u) { if (u.cmUsed) u.cmUsed = 0; }
