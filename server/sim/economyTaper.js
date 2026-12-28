// Diminishing returns on resource buildings (baseui 2026-12-28b; the user: "Have additional resource buildings'
// effectiveness and production taper down as you build more").
//
// Per player and per kind: a player's first Materials Processor yields in full, the second 85 %, the third 72 %, ...
// (TAPER.decay per building, never under TAPER.floor). Per player, not per base: the user's words are "as you build
// more", and per base would only have moved the spam to the next base. Generators and processors taper separately.
// Their levels still add +40 % each; the taper applies to the sum of a kind's output, so all of a player's processors
// run at the same (average) efficiency and none is "the bad one" worth demolishing. The headquarters' own income, the
// outposts and the towns' tax are not resource buildings and do not taper.
//
// The constants travel to the client with the building definitions (ACTION_BUILDINGS.depot.taper), which shows the
// current and the next building's yield in the build tooltip and the base panel (Hud.Base.cs). Pure functions: no state.
import { ACTION_BUILDINGS } from './actionDefinitions.js';

/** The share the i-th (0-based) building of a kind yields. */
export function taperAt(type, i) {
  const t = ACTION_BUILDINGS[type]?.taper;
  if (!t || i <= 0) return 1;
  return Math.max(t.floor, Math.pow(t.decay, i));
}

/** The summed shares of n buildings of a kind (1 + .85 + .72 ...). */
export function taperSum(type, n) {
  let s = 0;
  for (let i = 0; i < n; i++) s += taperAt(type, i);
  return s;
}

/** The average share at which n buildings of a kind run (1 for none or one). */
export const taperAverage = (type, n) => (n > 1 ? taperSum(type, n) / n : 1);

/**
 * A player's yield of one kind: `count` operational buildings, `each` their share (the average), `next` the share
 * the next one would add (its marginal yield), `rate` the per-second output of the kind after the taper.
 */
export function taperInfo(game, civId, type) {
  let count = 0, out = 0;
  const def = ACTION_BUILDINGS[type];
  for (const b of game.buildings.values()) {
    if (b.owner !== civId || b.type !== type || !b.done) continue;
    count++;
    out += def.levels?.effect === 'output' ? 1 + .4 * ((b.level || 1) - 1) : 1;
  }
  const each = taperAverage(type, count);
  return { count, each, next: taperAt(type, count), rate: (def.materials || def.energy || 0) * out * each };
}
