// BLIGHT survival mode (docs/gameplay-overhaul/HORDE_MODE.md): creature roster and the wave-scaling formulas.
//
// Everything here is pure data and pure functions of (wave, elapsed seconds, players), so the scaling can be tested
// and tuned without a match. The simulation itself lives in horde.js.
//
// The Blight is an original creation for this game: a fungal-flesh contagion that grows out of the ground in hives,
// sends waves of mutated organisms at anything that lives, and raises fallen soldiers as husks.

import { ACTION_UNITS } from './actionDefinitions.js';

export const HORDE_OBJECTIVE = 'horde';
export const HORDE_PREFIX = 'blight_';
export const HORDE_NAME = 'The Blight';
export const HORDE_COLOR = '#8fae2c';   // sickly yellow-green, outside every team palette

/**
 * Creature roster. hp / dmg / speed are the wave-1 values before scaling; `cd` the strike cooldown (s), `reach` the
 * strike distance beyond both bodies (world units; a hex is ~1.73), `vsB` the multiplier against structures, `points`
 * what one costs from a wave's budget. role: swarm (hunts soft targets: troops first), ranged (spits acid from range),
 * brute (smashes structures, defenses first), carrier (bursts into swarmers when it dies), boss (slams everything
 * around it), hive (immobile nest, spawns waves and spreads the corrupted ground).
 */
export const CREATURES = {
  blight_crawler: { name: 'Crawler', glyph: 'CR', role: 'swarm', hp: 30, dmg: 3, cd: .9, speed: 1.18, radius: .1, reach: .16, vsB: .35, points: 3, aggro: 3.4, vision: 4.6,
    climb: { time: 1.4, pile: 3 },   // piles against a wall: once pile are stuck at it, each climbs over in time s
    desc: 'A skittering knot of claws and exposed sinew. Fast, fragile and never alone.' },
  blight_husk: { name: 'Husk', glyph: 'HU', role: 'swarm', hp: 48, dmg: 3.5, cd: 1, speed: .95, radius: .12, reach: .16, vsB: .4, points: 4, aggro: 3.2, vision: 4.4,
    desc: 'A fallen soldier the Blight has raised. It still wears the uniform.' },
  blight_spitter: { name: 'Spitter', glyph: 'SP', role: 'ranged', hp: 52, dmg: 6, cd: 2.3, speed: .82, radius: .13, reach: 2.4, vsB: .7, points: 7, aggro: 3.9, vision: 5,
    splash: .5, desc: 'A swollen throat-sac that hurls corrosive bile over the heads of the swarm.' },
  blight_mauler: { name: 'Mauler', glyph: 'MA', role: 'brute', hp: 260, dmg: 20, cd: 1.8, speed: .74, radius: .22, reach: .2, vsB: 4, points: 16, aggro: 2.6, vision: 4.4,
    desc: 'A hunched slab of armoured gristle with battering-ram forearms. It goes for walls and guns.' },
  blight_broodsac: { name: 'Broodsac', glyph: 'BS', role: 'carrier', hp: 120, dmg: 3, cd: 1.1, speed: .66, radius: .2, reach: .18, vsB: .3, points: 12, aggro: 2.4, vision: 4.2,
    brood: 4, desc: 'A lurching, translucent bladder packed with unborn crawlers. Kill it and they spill out.' },
  blight_colossus: { name: 'Colossus', glyph: 'CO', role: 'boss', hp: 2400, dmg: 45, cd: 2.4, speed: .6, radius: .38, reach: .3, vsB: 5, points: 120, aggro: 3, vision: 5.5,
    slam: .85, slamWindup: .9, charge: { range: 5, min: 2, windup: 1.3, cd: 16, speed: 2.6, dmg: 1.4, width: .6 }, desc: 'A walking mountain of fused bodies. Its slam flattens squads and bunkers alike.' },
  // 2026-12-12 round 1 (docs/blight/DESIGN.md): special creatures with readable telegraphs. First-pass numbers; the
  // balance pass owns them. Ability blocks: windup = telegraph seconds (a 'windup' event goes out first), cd = cooldown.
  blight_leaper: { name: 'Leaper', glyph: 'LP', role: 'leaper', hp: 70, dmg: 9, cd: 1.1, speed: 1.3, radius: .12, reach: .16, vsB: .3, points: 9, aggro: 4.2, vision: 5.2,
    pounce: { range: 3.2, min: 1.2, windup: .8, cd: 9, dmg: 3, pin: 1.5 },
    desc: 'A long-limbed stalker that skirts your guns, coils, and pounces over walls onto the men behind them.' },
  blight_bloater: { name: 'Bloater', glyph: 'BL', role: 'bomber', hp: 150, dmg: 4, cd: 1.5, speed: .55, radius: .2, reach: .2, vsB: .5, points: 14, aggro: 2.6, vision: 4.2,
    blast: { radius: 1.1, windup: 1.4, dmg: 60, vsB: 3.5, dud: .35 },
    desc: 'A waddling sack of caustic gas. It swells against your walls and bursts; shoot it early and it pops short.' },
  blight_screamer: { name: 'Screamer', glyph: 'SC', role: 'support', hp: 90, dmg: 3, cd: 1.2, speed: .8, radius: .13, reach: .16, vsB: .3, points: 15, aggro: 4.6, vision: 6,
    shriek: { radius: 3.2, windup: 1.2, cd: 13, duration: 6, speed: 1.3, dmg: 1.3, keep: 3.4 },
    desc: 'A gaunt thing with a split throat. Its shriek sends every creature around it into a frenzy. Kill it first.' },
  blight_heart: { name: 'Heart of the Blight', glyph: 'HT', role: 'heart', hp: 6000, dmg: 0, cd: 99, speed: 0, radius: .8, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 7,
    shield: .25, desc: 'The root of the infection. While any hive still beats it shrugs off most harm. Burn the hives, then burn it.' },
  blight_hive: { name: 'Blight Hive', glyph: 'HV', role: 'hive', hp: 900, dmg: 0, cd: 99, speed: 0, radius: .5, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 5.5,
    desc: 'A pulsing mound of rot that births the waves and corrupts the ground around it. Burn it for supplies.' },
};
export const HORDE_TYPES = Object.keys(CREATURES);
export const isHordeType = (type) => typeof type === 'string' && type.startsWith(HORDE_PREFIX);

// The creatures join ACTION_UNITS so combat, snapshots and the client's hover card treat them as units. They are
// `auto` (never trainable: actionDefinitions builds the training lists before this module loads) and carry no
// `weapon` (actionCombat skips them; horde.js resolves their strikes).
for (const [key, c] of Object.entries(CREATURES)) {
  if (ACTION_UNITS[key]) continue;
  ACTION_UNITS[key] = {
    name: c.name, glyph: c.glyph, move: 'infantry', cat: 'horde', air: false, tier: 1, age: 0, facility: null, auto: true, horde: c.role,
    cost: { materials: 0, energy: 0 }, capacity: 0, time: 0, hp: c.hp, atk: c.dmg, def: 0, vision: c.vision, speed: c.speed,
    range: Math.max(.3, c.reach), radius: c.radius, weapon: null, antiBuilding: c.vsB, capture: false, desc: c.desc,
  };
}

/**
 * Tuning. `cap` bounds the live creatures (performance budget: the server tick must hold at any wave); strength past
 * it becomes elite levels. `prep` is the build-up before wave 1; breathers shorten from `breather.first` to
 * `breather.min`. Everything else scales smoothly without an upper bound.
 */
export const HORDE = {
  cap: 180,                // one player; + capPerPlayer per extra player, at most capMax (capFor)
  capPerPlayer: 60,
  capMax: 600,
  prep: 75,
  breather: { first: 48, min: 20, perWave: 1.2 },   // 2026-12-13: was 40 / 14 / 1.3
  bossEvery: 5,
  burrowFrom: 8,           // waves from which some groups tunnel up close to a base
  hiveFirst: 2,            // hives at the start (+1 per extra player, at most hiveMax)
  hiveEvery: 3,            // a new hive grows every N waves
  hiveMax: 9,
  blightRadius: { start: 2, max: 7, grow: 30 },   // hexes; +1 hex every `grow` seconds up to max + wave / 6
  riseDelay: 3.5,          // seconds from an infantry squad's death to its husks standing up
  maxWaveSeconds: 80,      // + 2.5 s per wave: after this the next breather starts even with stragglers alive
  supply: { materials: 160, energy: 40, perWaveMaterials: 34, perWaveEnergy: 11 },   // 2026-12-13: was 140 / 35 / 32 / 10
  hiveReward: { materials: 260, energy: 90, score: 600 },
  // Blight lane maps (2026-12-13, docs/blight/BALANCE.md §7): every wave meets a fortified chokepoint, with no flank to
  // turn, so from wave `from` the budget is a little higher and the strains that break static lines (maulers and
  // bloaters breach, spitters outrange) weigh more
  lanes: { from: 4, budget: 1, siege: 1.25 },   // 2026-12-13 difficulty pass: was budget 1.1, siege 1.35
};

/**
 * Difficulty tiers (rules.blightDifficulty; docs/blight/DESIGN.md). Multipliers on the veteran (standard) game:
 * budget = wave points, hp / dmg = creature health and damage, level = how fast the time term of the pressure grows,
 * prep / breather = build-up and breather lengths, rise = husks per fallen man, supply / hiveReward = payouts,
 * cap = live-creature cap. First-pass numbers; the balance pass owns them.
 */
export const BLIGHT_DIFFICULTY = {
  // 2026-12-13 difficulty pass (user: "way too high"): Recruit relaxed, Veteran winnable, Nightmare / Apocalypse the challenge
  recruit: { name: 'Recruit', budget: .6, hp: .8, dmg: .75, level: .7, prep: 1.5, breather: 1.4, rise: .5, supply: 1.35, hiveReward: 1.3, cap: .85 },
  veteran: { name: 'Veteran', budget: 1, hp: 1, dmg: 1, level: 1, prep: 1, breather: 1, rise: 1, supply: 1, hiveReward: 1, cap: 1 },
  nightmare: { name: 'Nightmare', budget: 1.4, hp: 1.15, dmg: 1.12, level: 1.25, prep: .85, breather: .85, rise: 1.2, supply: .95, hiveReward: .9, cap: 1.15 },
  apocalypse: { name: 'Apocalypse', budget: 1.9, hp: 1.3, dmg: 1.25, level: 1.5, prep: .7, breather: .7, rise: 1.5, supply: .85, hiveReward: .8, cap: 1.3 },
};
export const difficultyOf = (key) => BLIGHT_DIFFICULTY[key] || BLIGHT_DIFFICULTY.veteran;

/**
 * Modes (rules.blightMode under the 'horde' objective; rules.blightOutbreak in the other objectives). First-pass numbers.
 *  survival: endless, score.  holdout: survive the set number of waves (per difficulty), the last one is The Tide.
 *  purge: burn every hive, then the Heart.  versus: teams hold out against the same Blight; kills send spite at rivals.
 *  outbreak: a third party in a normal match (low / high).
 */
export const BLIGHT_MODES = {
  survival: { name: 'Survival' },
  holdout: { name: 'Holdout', waves: { recruit: 12, veteran: 15, nightmare: 20, apocalypse: 25 }, tideBosses: 2, tideBudget: 1.6 },
  purge: { name: 'Purge', hives: 3, hivesPerPlayer: 1, heartShield: .25, levelRate: 1.3, regrowEvery: 2, retaliation: .4 },   // 12-13: was 1.6 / .5
  versus: { name: 'Versus', spitePerScore: .02, spiteMax: .5, suddenDeathWave: 20, suddenDeath: 1.5 },   // 12-13: spiteMax was .6
  outbreak: {
    low: { name: 'Outbreak (low)', firstAt: 420, hives: 1, hivesMax: 3, cycle: 150, budget: .4, cap: .5 },     // 12-13: budget was .45
    high: { name: 'Outbreak (high)', firstAt: 300, hives: 2, hivesMax: 5, cycle: 110, budget: .65, cap: .75 },  // 12-13: was .75
  },
};

/** Live-creature cap for a match: grows with the players (huge hordes for big squads), scaled by difficulty and mode. */
export function capFor(players, diff = BLIGHT_DIFFICULTY.veteran, scale = 1) {
  const base = HORDE.cap + HORDE.capPerPlayer * Math.max(0, Math.min(8, players) - 1);
  return Math.max(40, Math.min(HORDE.capMax, Math.round(base * (diff.cap || 1) * scale)));
}

/** Pressure level: wave number plus elapsed time (one extra level every four minutes). 0 at the first wave. */
export function hordeLevel(wave, seconds = 0) {
  // 2026-12-13 (user: "the blight difficulty is way too high"): one extra level every 6 minutes (was 4)
  return Math.max(0, wave - 1) + Math.max(0, seconds) / 360;
}

/** Scaling multipliers at pressure level L. hp and damage grow without bound; speed approaches +35%. */
export function hordeScale(L) {
  return {
    hp: 1 + .06 * L + .001 * L * L,      // 2026-12-13: was .07 L + .0012 L²
    dmg: 1 + .04 * L,                    // was .045 L
    speed: 1 + .35 * (1 - Math.exp(-L / 18)),
  };
}

/**
 * A wave's spawn budget in points, more for more players (co-op). 2026-12-12 (docs/blight/BALANCE.md): 30 (1 + .7 L)^1.45
 * (was 30 (1 + L)^1.3): a gentler opening (wave 2 ~70 points, was ~110; wave 3 ~130, was ~190) so the first waves are
 * winnable with the starting army and a few squads, and a steeper late curve (wave 40 ~4,300) so a big economy is
 * still tested.
 */
export function wavePoints(L, players = 1) {
  const coop = 1 + .55 * Math.max(0, Math.min(8, players) - 1);
  // 2026-12-13 (difficulty pass): 26 (1 + .6 L)^1.4, about 35-45 % below the 12-12 curve through the mid game; still
  // without bound, so Survival always ends in an overrun
  return Math.round(26 * Math.pow(1 + .6 * Math.max(0, L), 1.4) * coop);
}

/** How many creatures one wave may field at once (before elite conversion), never above the live cap. */
export function waveCountLimit(L, cap = HORDE.cap) {
  return Math.max(8, Math.min(Math.floor(cap * .85), Math.round(14 + 5 * L)));
}

const SIEGE = new Set(['blight_mauler', 'blight_bloater', 'blight_spitter']);

/** Composition weights at level L (crawlers always dominate early; heavier strains join as pressure rises). */
export function compositionWeights(L) {
  return {
    blight_crawler: 10,
    // 2026-12-13 (difficulty pass): every strain a level or two later and rarer (specials most)
    blight_spitter: L >= 2 ? Math.min(3.5, .4 + .22 * L) : 0,
    blight_mauler: L >= 3 ? Math.min(3, .3 + .18 * L) : 0,
    blight_broodsac: L >= 5 ? Math.min(2, .15 + .1 * L) : 0,
    blight_leaper: L >= 4 ? Math.min(2.4, .2 + .12 * L) : 0,
    blight_bloater: L >= 6 ? Math.min(1.6, .15 + .08 * L) : 0,
    blight_screamer: L >= 8 ? Math.min(1, .08 + .05 * L) : 0,
  };
}

/** Breather length (s) before the next wave: shortens wave by wave down to a floor. */
export function breatherSeconds(wave) {
  return Math.max(HORDE.breather.min, HORDE.breather.first - HORDE.breather.perWave * Math.max(0, wave - 1));
}

/** Bosses in a wave: one every `bossEvery` waves, one more each 15 waves. */
export function bossCount(wave) {
  return wave > 0 && wave % HORDE.bossEvery === 0 ? 1 + Math.floor(wave / 15) : 0;
}

/** Elite level multipliers: tougher, harder-hitting, bigger blobs; an elite costs 2^level points. */
export const eliteHp = (e) => Math.pow(1.7, e);
export const eliteDmg = (e) => Math.pow(1.32, e);
export const eliteSize = (e) => Math.min(1.6, 1 + .12 * e);

/**
 * Plans a wave's roster from its budget: picks creatures by weight with `rand` (game.rng), then, while the roster is
 * larger than the count limit, promotes the cheapest creatures to the next elite level (two of a level merge into one
 * of the next). The total strength (points) is preserved; only the count is bounded. Returns [[type, elite], ...].
 */
export function planRoster(L, players, rand, cap = HORDE.cap, budgetMul = 1, siege = 1) {
  let budget = Math.round(wavePoints(L, players) * budgetMul);
  const weights = Object.entries(compositionWeights(L)).filter(([, w]) => w > 0).map(([k, w]) => [k, SIEGE.has(k) ? w * siege : w]);
  const total = weights.reduce((s, [, w]) => s + w, 0);
  const roster = [];
  while (budget >= CREATURES.blight_crawler.points) {
    let r = rand() * total, pick = weights[0][0];
    for (const [k, w] of weights) { r -= w; if (r <= 0) { pick = k; break; } }
    const cost = CREATURES[pick].points;
    if (cost > budget) { if (budget >= CREATURES.blight_crawler.points) { roster.push([HORDE_PREFIX + 'crawler', 0]); budget -= CREATURES.blight_crawler.points; } continue; }
    roster.push([pick, 0]);
    budget -= cost;
  }
  return fitRoster(roster, waveCountLimit(L, cap));
}

/**
 * Bounds a roster's size: pairs of the same type and level merge into one of the next level (cheapest, lowest level
 * first) until at most `limit` remain, preserving the points. Groups by count, so a wave of thousands of points plans
 * in microseconds. The result is ordered by type order then level (deterministic).
 */
export function fitRoster(roster, limit) {
  const types = HORDE_TYPES;
  const counts = new Map();   // type index * 64 + level -> count
  for (const [type, e] of roster) { const k = types.indexOf(type) * 64 + Math.min(63, e); counts.set(k, (counts.get(k) || 0) + 1); }
  let total = roster.length;
  while (total > limit) {
    let best = -1, bestCost = Infinity;
    for (const [k, n] of counts) {
      if (n < 2) continue;
      const cost = CREATURES[types[k >> 6]].points * Math.pow(2, k & 63);
      if (cost < bestCost || cost === bestCost && k < best) { bestCost = cost; best = k; }
    }
    if (best < 0) {
      // every group is a single creature: promote the cheapest and drop the next cheapest (rare, tiny rosters)
      const keys = [...counts.keys()].sort((a, b) => a - b);
      const [a, b] = keys;
      counts.delete(a); counts.delete(b);
      counts.set((a & ~63) + Math.min(63, (a & 63) + 1), (counts.get((a & ~63) + Math.min(63, (a & 63) + 1)) || 0) + 1);
      total--;
      continue;
    }
    const n = counts.get(best), pairs = Math.min(Math.floor(n / 2), total - limit);
    counts.set(best, n - 2 * pairs);
    if (!counts.get(best)) counts.delete(best);
    const up = (best & ~63) + Math.min(63, (best & 63) + 1);
    counts.set(up, (counts.get(up) || 0) + pairs);
    total -= pairs;
  }
  const out = [];
  for (const k of [...counts.keys()].sort((a, b) => a - b)) for (let i = 0; i < counts.get(k); i++) out.push([types[k >> 6], k & 63]);
  return out;
}

/** A roster's total strength in points (an elite counts 2^level times its type's cost). */
export function rosterPoints(roster) {
  return roster.reduce((s, [type, e]) => s + CREATURES[type].points * Math.pow(2, e), 0);
}

/** Score multiplier of a difficulty tier (best-run tables are kept per mode and tier). */
export const SCORE_MULT = { recruit: .6, veteran: 1, nightmare: 1.5, apocalypse: 2.2 };
export const scoreMultiplier = (key) => SCORE_MULT[key] ?? 1;

/** Score for killing a creature. */
export const killScore = (type, elite) => Math.round((CREATURES[type]?.points || 1) * 5 * Math.pow(2, elite || 0));
