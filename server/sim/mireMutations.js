// THE MIRE'S MUTATIONS (mire2, 2026-12-28; the user: "additional enemies and modifiers that make it more difficult and
// fun"; docs/blight/DESIGN.md §14).
//
// A mutation changes how one wave plays. It is rolled for the next wave when a breather starts (horde.js endWave, a hash
// of the seed and the wave: no randomness drawn) and announced through the whole breather (the breather notice, the HUD's
// banner, the wire's `mu`), so the squad can prepare: AA guns for a swarm night, engineers for acid rain. A lobby rule can
// also make one mutation a standing modifier of every wave (rules.blightModifier), and set how often they roll
// (rules.blightMutations: rolled, off, every wave).
//
//   fast   Fast Tide            the Mire and its strains move a fifth faster (h.mSpeed)
//   hides  Armoured Hides       creatures and strains are 35 % tougher (h.mHp)
//   swarm  Night of the Swarm   the wave comes after dark with three times the swarms, from wave 4 (mireStrains.strainsFor)
//   acid   Acid Rain            corrosive rain eats every player structure during the wave (mutationStep), never below a
//                               floor of its health: it wears a static defence down, engineers keep it standing
//   split  Splitting Dead       strains burst into three times the tar; a Brute splits into two half Brutes (mireStrains.died)
//   hives  Swollen Hives        every hive sends a quarter more strains (EFFECT.hives), and the wave comes down every open approach
//                               (horde.js pickLanes)
//
// Fast Tide can come from wave 2 (with 'every'), the rest later (their `from`). Rolled (Veteran): none before wave 4; none on the breather wave after a surge (wave % 5 === 1); a chance that grows with
// the wave (CHANCE.base + perWave x wave, at most CHANCE.max) x the tier; always one on a surge, two on a surge from wave
// 20 and on the finale. 'every': one each wave from wave 2 (two on a surge). The kinds are taken in hash order among
// those whose `from` has come, without the standing modifier or a repeat of the last wave's.
//
// State: h.mu (bits of the next wave's, decided at the breather), h.mc (bits of the current wave's, from startWave),
// h.mod (the standing modifier's bit), h.mut1 (the last wave's bits). Effects read mutOn(h, bit): the current wave's
// and the standing ones. Saved with the horde state (plain numbers).

import { hash2 } from './rng.js';
import { ENEMY_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

export const MUTATIONS = [
  { key: 'fast', name: 'Fast Tide', from: 2, text: `${ENEMY_NAME} runs a fifth faster this wave.` },
  { key: 'hides', name: 'Armoured Hides', from: 5, text: 'Creatures and strains come a third tougher.' },
  { key: 'swarm', name: 'Night of the Swarm', from: 6, text: 'Night falls and swarms fill the sky. Bring anti-aircraft guns and machine guns.' },
  { key: 'acid', name: 'Acid Rain', from: 6, text: 'Corrosive rain eats at every structure while the wave lasts. Keep engineers repairing.' },
  { key: 'split', name: 'Splitting Dead', from: 5, text: 'Strains burst into three times the tar, and Brutes split in two when they fall.' },
  { key: 'hives', name: 'Swollen Hives', from: 12, text: 'Every hive sends a quarter more strains, and the wave comes down every open approach.' },
];
export const MUT = Object.fromEntries(MUTATIONS.map((m, i) => [m.key, 1 << i]));
export const MUT_KEYS = MUTATIONS.map((m) => m.key);
const CHANCE = { base: .2, perWave: .015, max: .7, tier: { recruit: .5, veteran: 1, nightmare: 1.15, apocalypse: 1.3 } };
export const ACID = { perSecond: .0022, floor: .25 };   // share of max health a second; never below floor
// mass: a mutated wave brings this share of the director's creatures per mutation (the twist replaces some of the mass)
export const EFFECT = { fast: 1.2, hides: 1.35, hives: 1.25, mass: .85 };

/** Whether mutation `bit` acts on the current wave (rolled for it, or the lobby's standing modifier). */
export const mutOn = (h, bit) => !!h && (((h.mc | 0) | (h.mod | 0)) & bit) !== 0;

/** The bits of a list of keys; the keys of bits. */
export const mutBits = (keys) => keys.reduce((b, k) => b | (MUT[k] || 0), 0);
export const mutKeys = (bits) => MUT_KEYS.filter((k) => bits & MUT[k]);
/** How many mutations a set of bits holds. */
export const mutCount = (bits) => { let n = 0; for (let b = bits | 0; b; b &= b - 1) n++; return n; };
export const mutNames = (bits) => MUTATIONS.filter((m) => bits & MUT[m.key]).map((m) => m.name);

/**
 * The mutations of wave `wave` as bits. `how` the rule ('rolled', 'off', 'every'); `standing` the lobby's modifier bit
 * (never rolled on top of itself); `last` the bits of the wave before (not repeated); `finale` The Tide or the relief wave;
 * `seed` the match seed.
 */
export function mutationsFor(wave, diffKey, how = 'rolled', standing = 0, last = 0, finale = false, seed = 1) {
  if (how === 'off') return 0;
  const surge = wave > 0 && wave % 5 === 0;
  let n = 0;
  if (how === 'every') n = wave >= 2 ? (surge || finale ? 2 : 1) : 0;
  else {
    if (wave < 4 || wave % 5 === 1 && !finale) return 0;
    if (finale || surge && wave >= 20) n = 2;
    else if (surge) n = 1;
    else {
      const p = Math.min(CHANCE.max, (CHANCE.base + CHANCE.perWave * wave) * (CHANCE.tier[diffKey] ?? 1));
      n = hash2(wave * 131 + 7, 41, (seed | 0) ^ 0x5bd1e995) < p ? 1 : 0;
    }
  }
  if (!n) return 0;
  // the kinds in a hashed order, those already come (from), not standing, not last wave's
  const pool = MUTATIONS.map((m, i) => [hash2(wave * 17 + i, 97, (seed | 0) ^ 0x2c1b3c6d), m]).filter(([, m]) => wave >= m.from && !(standing & MUT[m.key]) && !(last & MUT[m.key]))
    .sort((a, b) => a[0] - b[0]);
  let bits = 0;
  for (let i = 0; i < pool.length && i < n; i++) bits |= MUT[pool[i][1].key];
  return bits;
}

/**
 * One tick of the current wave's mutations (horde.js hordeStep, during a wave): acid rain. Once a second (h.acidAt:
 * game time of the next pass; the horde step does not run every tick, so not keyed on the tick number) each player
 * structure loses ACID.perSecond of its health, never below ACID.floor of it; a headquarters at a third of that. Acid
 * wear is not the director's loss (it would teach it to shrink the waves for wear the squad repairs). No allocation.
 */
export function mutationStep(game, h) {
  if (h.phase !== 'wave' || !mutOn(h, MUT.acid) || game.time < (h.acidAt || 0)) return;
  h.acidAt = Math.round((game.time + 1) * 100) / 100;
  for (const b of game.buildings.values()) {
    if (!(b.hp > 0) || b.done === false) continue;
    const c = game.civs[b.owner];
    if (!c || c.horde || c.isRebel) continue;
    const max = b.maxHp || b.hp, floor = max * ACID.floor;
    if (b.hp <= floor) continue;
    const amount = Math.min(b.hp - floor, Math.max(1, Math.round(max * ACID.perSecond * (b.type === 'town' ? .33 : 1))));
    b.hp -= amount;
    b.hitAt = game.time;
  }
}
