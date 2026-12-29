// BLIGHT modes (docs/blight/DESIGN.md): the Blight's unit types and the wave-scaling formulas.
//
// Everything here is pure data and pure functions of (wave, players), so the scaling can be tested and tuned without a
// match. The simulation lives in horde.js (modes, waves, hives, lanes), mire.js (the Mire: the horde as a density field),
// hordeCreatures.js (the shared flow fields, the field's strikes) and hordePacks.js (knots taking damage, kills, bounty).
//
// The Blight is an original creation for this game: a contagion that grows out of the ground in hives and sends waves of
// the Mire, a tide of tar creatures, at anything that lives; the fallen sink into it and come back as part of it.
//
// Flat strength, growing numbers (2026-12-14): a wave fields wavePoints(wave) x MIRE.perPoint creatures without an upper
// bound; health grows 1 % a wave (at most x1.5), damage not at all, speed at most +20 %. Every fifth wave is a surge.
// 2026-12-19 (decision): the old creature roster (Crawler, Husk, Spitter, Mauler, Broodsac, Leaper, Bloater, Screamer,
// the Colossus) and its packs are removed; the Mire is the only Blight.

import { ACTION_UNITS } from './actionDefinitions.js';
import { ENEMY_NAME, HEART_NAME, HIVE_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

export const HORDE_OBJECTIVE = 'horde';
export const HORDE_PREFIX = 'blight_';
export const HORDE_NAME = ENEMY_NAME;   // baseui 2026-12-28b: 'The Black Tide' (modeNames.js)
export const HORDE_COLOR = '#8fae2c';   // sickly yellow-green, outside every team palette

/**
 * The Blight's unit types. hp / dmg / speed are the wave-1 values before scaling; `vsB` the multiplier against
 * structures, `points` a creature's worth in wave points (score: killScore).
 *  blight_mire: the knot (2026-12-18, R7; server mire.js). The Mire is one kind of creature simulated as a density
 *    field; a knot is one Blight unit per occupied 2x2 block near the players that combat targets (a pack of n bodies;
 *    hp a body, points and bounty must match mire.js MIRE.hp / MIRE.points / MIRE.bounty).
 *  blight_heart (Purge) and blight_hive: immobile nests; hives birth the waves and spread the rot.
 */
export const CREATURES = {
  blight_mire: { name: 'Tide', glyph: 'MI', role: 'swarm', hp: 3.5, dmg: 1, cd: 1, speed: 1.05, radius: .7, reach: .2, vsB: .55, points: .25, aggro: 0, vision: 2.5,
    pack: { max: 1e9 }, bounty: .06, desc: 'A hunched thing of living tar on four clawed limbs, embers in its cracks. Where enough of them gather they fuse into one heaving slick that climbs whatever stands in its way.' },
  // the Worm (2026-12-19; server mireWorm.js): on a boss wave part of the Mire fuses into one huge tar worm that leaps over
  // the lines, splashes back into the slick and burrows under them. This entry is its unit while it is above ground (a
  // single creature: hp is set by mireWorm.js from its mass; it never moves or strikes on its own). Never planned by planRoster.
  blight_worm: { name: 'The Worm', glyph: 'WO', role: 'boss', hp: 2400, dmg: 70, cd: 99, speed: 0, radius: .5, reach: 0, vsB: 3.7, points: 120, aggro: 0, vision: 5,
    desc: 'Tar fused into one ridged worm of tar with a ringed maw. It leaps over your lines, splashes into a pool where it lands and burrows under the ground to burst out again. Shell the mound.' },
  // Spore Spire (2026-12-19; server mireSpires.js): the Mire's anti-air, grown out of thick slick where aircraft work.
  // Its unit (hp, damage set by mireSpires.js) never moves or strikes the ground; it lobs globs at low aircraft. Never planned.
  blight_spire: { name: 'Spore Spire', glyph: 'SR', role: 'spire', hp: 200, dmg: 22, cd: 3.6, speed: 0, radius: .3, reach: 0, vsB: 0, points: 6, aggro: 0, vision: 6,
    desc: 'A tall stalk of tar rooted in the slick, ringed with glowing bands. It lobs burning globs at low aircraft. Ground fire and shells bring it down; burning the slick under it kills it.' },
  // the strains (fb/mire, 2026-12-28; server mireStrains.js): born at the hives, walking with the tide. hp / dmg here are for the
  // hover card; mireStrains.js STRAINS sets them per wave. `hide`: small arms hit it at this share (actionCombat), AT in full.
  blight_brute: { name: 'Brute', glyph: 'BR', role: 'strain', hp: 420, dmg: 40, cd: 2.6, speed: .78, radius: .3, reach: 1.1, vsB: 3.4, points: 12, aggro: 0, vision: 4,
    hide: .4, bounty: 3, desc: 'A hulking mass of tar three times a creature\'s height, walking with the tide. It rears and smashes walls and guns. Small arms barely scratch it: bring anti-tank weapons and tanks.' },
  blight_spitter: { name: 'Spitter', glyph: 'SP', role: 'strain', hp: 150, dmg: 28, cd: 5.2, speed: .9, radius: .22, reach: 6.5, vsB: 1, points: 6, aggro: 0, vision: 7,
    bounty: 1.5, desc: 'A lean tar thing with a glowing sac that hangs back in the slick and lobs burning tar over it at your troops. The tar lands alive. Outrange it with artillery or mortars, or move off the marked ground.' },
  // mire2 (2026-12-28; mireStrains.js): the Bulwark (the shield), the Delver (the tunneller), the Swarm (the fliers: lowair,
  // so only anti-aircraft fire, autocannons and machine guns hit it well: weapons.weaponVs)
  blight_bulwark: { name: 'Bulwark', glyph: 'BW', role: 'strain', hp: 950, dmg: 0, cd: 99, speed: .58, radius: .34, reach: .2, vsB: 0, points: 16, aggro: 0, vision: 4,
    hide: .25, bounty: 4, desc: 'A slow mound of plated tar that leads the tide. The mass round it is shielded from your fire while it lives. Kill it first with anti-tank guns, artillery and tanks; fire still burns what it shields.' },
  blight_delver: { name: 'Delver', glyph: 'DV', role: 'strain', hp: 340, dmg: 32, cd: 2.4, speed: .85, radius: .26, reach: 1.1, vsB: 3, points: 10, aggro: 0, vision: 4,
    hide: .5, bounty: 2.5, desc: 'A burrowing tar thing that tunnels under your line and surfaces beside your guns and factories with a pool of tar. Watch for its mound and keep a reserve inside the walls.' },
  blight_swarm: { name: 'Swarm', glyph: 'SW', role: 'strain', hp: 150, dmg: 7, cd: .5, speed: 1.7, radius: .3, reach: .95, vsB: 1.5, points: 6, aggro: 0, vision: 7,
    lowair: true, bounty: 1.5, desc: 'A cloud of winged tar that flies straight over your walls at your guns and factories. Anti-aircraft guns, flak, autocannons and machine guns bring it down.' },
  blight_heart: { name: HEART_NAME, glyph: 'HT', role: 'heart', hp: 6000, dmg: 0, cd: 99, speed: 0, radius: .8, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 7,
    shield: .25, desc: 'The root of the infection. While any hive still beats it shrugs off most harm. Burn the hives, then burn it.' },
  blight_hive: { name: HIVE_NAME, glyph: 'HV', role: 'hive', hp: 900, dmg: 0, cd: 99, speed: 0, radius: .5, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 5.5,
    desc: 'A pulsing mound of rot that births the waves and corrupts the ground around it. Burn it for supplies.' },
};
export const HORDE_TYPES = Object.keys(CREATURES);
export const isHordeType = (type) => typeof type === 'string' && type.startsWith(HORDE_PREFIX);

// The Blight's types join ACTION_UNITS so combat, snapshots and the client's hover card treat them as units. They are
// `auto` (never trainable: actionDefinitions builds the training lists before this module loads) and carry no
// `weapon` (actionCombat skips them; the Mire's field strikes: mire.js). `pack`: the unit is a pack of bodies (a knot;
// the wire's men field carries its body count, actionUpgrades.menOf).
for (const [key, c] of Object.entries(CREATURES)) {
  if (ACTION_UNITS[key]) continue;
  ACTION_UNITS[key] = {
    name: c.name, glyph: c.glyph, move: 'infantry', cat: 'horde', air: false, tier: 1, age: 0, facility: null, auto: true, horde: c.role,
    cost: { materials: 0, energy: 0 }, capacity: 0, time: 0, hp: c.hp, atk: c.dmg, def: 0, vision: c.vision, speed: c.speed,
    range: Math.max(.3, c.reach), radius: c.radius, weapon: null, antiBuilding: c.vsB, capture: false, desc: c.desc,
    ...(c.pack && { pack: true, packMax: c.pack.max }),
    ...(c.hide && { hide: c.hide }),
    ...(c.lowair && { lowair: true, alt: 'low' }),   // mire2: the Swarm is a low flier to every weapon (weapons.weaponVs)
  };
}

/**
 * Tuning. `cap` is the live creature budget of the Mire's field (creatures past it wait at the spawns and pour in as
 * the front dies; 2026-12-18: ten times the old creature roster's body budget, as the field costs the same at any
 * count). `prep` is the build-up before wave 1; breathers shorten from `breather.first` to `breather.min`.
 */
export const HORDE = {
  cap: 60000,              // creatures, one player; + capPerPlayer per extra player, at most capMax (capFor)
  capPerPlayer: 15000,
  capMax: 150000,
  prep: 75,
  breather: { first: 48, min: 20, perWave: 1.2 },   // 2026-12-13: was 40 / 14 / 1.3
  surgeEvery: 5,           // every fifth wave is a surge: it brings the Worm (mireWorm.js; was a Colossus until 2026-12-18)
  burrowFrom: 8,           // waves from which some groups tunnel up close to a base
  hiveFirst: 2,            // hives at the start (+1 per extra player, at most hiveMax)
  hiveEvery: 3,            // a new hive grows every N waves
  hiveMax: 9,
  blightRadius: { start: 2, max: 7, grow: 30 },   // hexes; +1 hex every `grow` seconds up to max + wave / 6
  riseDelay: 3.5,          // seconds from an infantry squad's death to the fallen sinking into the Mire
  maxWaveSeconds: 80,      // + 2.5 s per wave: after this the next breather starts even with stragglers alive
  directedWave: { base: 70, perWave: 2 },   // the co-op modes (the wave director, blightcore 2026-12-22): 70 s + 2 s a wave
  supply: { materials: 160, energy: 40, perWaveMaterials: 34, perWaveEnergy: 11 },   // 2026-12-13: was 140 / 35 / 32 / 10
  hiveReward: { materials: 260, energy: 90, score: 600 },
  // Blight lane maps (2026-12-13, docs/blight/BALANCE.md §7): every wave meets a fortified chokepoint, with no flank to
  // turn, so from wave `from` the budget may be a little higher
  lanes: { from: 4, budget: 1 },   // 2026-12-13 difficulty pass: was budget 1.1
};

/**
 * Difficulty tiers (rules.blightDifficulty; docs/blight/DESIGN.md). Multipliers on the veteran (standard) game:
 * budget = wave points (the creature count), hp / dmg = creature health and damage, prep / breather = build-up and
 * breather lengths, rise = the fallen that sink into the Mire, supply / hiveReward = payouts, cap = live budget.
 * (`level` scaled the old time pressure, which is gone; kept for the record.)
 */
export const BLIGHT_DIFFICULTY = {
  // 2026-12-13 difficulty pass (user: "way too high"): Recruit relaxed, Veteran winnable, Nightmare / Apocalypse the challenge
  // blightcore (2026-12-22): `press` scales the wave director's target pressure (hordeDirector.js), `army` the army limit
  recruit: { name: 'Recruit', budget: .6, hp: .8, dmg: .75, level: .7, prep: 1.5, breather: 1.4, rise: .5, supply: 1.35, hiveReward: 1.3, cap: .85, press: .6, army: 1.15 },
  veteran: { name: 'Veteran', budget: 1, hp: 1, dmg: 1, level: 1, prep: 1, breather: 1, rise: 1, supply: 1, hiveReward: 1, cap: 1, press: 1, army: 1 },
  nightmare: { name: 'Nightmare', budget: 1.4, hp: 1.15, dmg: 1.12, level: 1.25, prep: .85, breather: .85, rise: 1.2, supply: .95, hiveReward: .9, cap: 1.15, press: 1.3, army: .92 },
  apocalypse: { name: 'Apocalypse', budget: 1.9, hp: 1.3, dmg: 1.25, level: 1.5, prep: .7, breather: .7, rise: 1.5, supply: .85, hiveReward: .8, cap: 1.3, press: 1.6, army: .85 },
};
export const difficultyOf = (key) => BLIGHT_DIFFICULTY[key] || BLIGHT_DIFFICULTY.veteran;

/**
 * Modes (rules.blightMode under the 'horde' objective; rules.blightOutbreak in the other objectives). First-pass numbers.
 *  survival: waves up to the relief wave (per tier), score; 'endless' (a rule value) goes on past it.  holdout: survive the set number of waves (per difficulty), the last one is The Tide.
 *  purge: burn every hive, then the Heart.  versus: teams hold out against the same Blight; kills send spite at rivals.
 *  outbreak: a third party in a normal match (low / high).
 * Versus spite counts creatures killed. Purge: at half and a quarter health the Heart spews out the Worm (2026-12-19:
 * was a Colossus). Holdout: The Tide brings `tideWorms` more worms.
 */
export const BLIGHT_MODES = {
  // blightcore (2026-12-22): Survival has a finish line. The relief wave (`relief`, per tier) is the run's last stand: every
  // lane, the director's finale, `reliefWorms` more worms; hold for `reliefSeconds` (or wipe it out) and the relief column
  // arrives: the run is won. rules.blightMode 'endless' is Survival that goes on past the relief wave, for score.
  survival: { name: 'Survival', relief: { recruit: 20, veteran: 30, nightmare: 35, apocalypse: 40 }, reliefSeconds: 180, reliefWorms: 1, reliefBudget: 1.3, reliefScore: 5000 },
  holdout: { name: 'Holdout', waves: { recruit: 12, veteran: 15, nightmare: 20, apocalypse: 25 }, tideWorms: 2, tideBudget: 1.6 },
  purge: { name: 'Purge', hives: 3, hivesPerPlayer: 1, heartShield: .25, regrowEvery: 2, retaliation: .4 },   // 12-13: was 1.6 / .5
  versus: { name: 'Versus', spitePerScore: .002, spiteMax: .5, suddenDeathWave: 20, suddenDeath: 1.5 },   // 12-14: per body (was .02 per creature)
  outbreak: {
    low: { name: 'Outbreak (low)', firstAt: 420, hives: 1, hivesMax: 3, cycle: 150, budget: .4, cap: .5 },     // 12-13: budget was .45
    high: { name: 'Outbreak (high)', firstAt: 300, hives: 2, hivesMax: 5, cycle: 110, budget: .65, cap: .75 },  // 12-13: was .75
  },
};

/**
 * The army limit against the Blight (blightcore, 2026-12-22; there was none from 2026-12-14). The user's 0.12.0 Survival
 * run fielded 4,235 units and could not be lost: mass, not positions, carried it. Capacity by era (Tier I, II, III), x the
 * tier's `army`, x a share that shrinks 3.5 % per player past the second (at most 20 %: 8 players x 290 at Tier III
 * Veteran stays inside the 8,000-unit scale target). Field works need no capacity: strength comes from positions.
 */
export const BLIGHT_ARMY = { era: [160, 260, 360], perPlayer: .035, minShare: .8 };
export function blightArmyLimit(age, diffKey, players = 1) {
  const A = BLIGHT_ARMY, base = A.era[Math.max(0, Math.min(2, age | 0))];
  const share = Math.max(A.minShare, 1 - A.perPlayer * Math.max(0, Math.min(8, players) - 2));
  return Math.round(base * (difficultyOf(diffKey).army ?? 1) * share / 10) * 10;
}

/** Live creature budget for a match: grows with the players, scaled by difficulty and mode. */
export function capFor(players, diff = BLIGHT_DIFFICULTY.veteran, scale = 1) {
  const base = HORDE.cap + HORDE.capPerPlayer * Math.max(0, Math.min(8, players) - 1);
  return Math.max(4000, Math.min(HORDE.capMax, Math.round(base * (diff.cap || 1) * scale)));
}

/** The wave level: 0 at the first wave. 2026-12-14: the time pressure is gone (the count rises per wave only). */
export function hordeLevel(wave) {
  return Math.max(0, wave - 1);
}

/** Scaling at level L (wave L + 1): health +1 % a wave (at most x1.5), damage flat, speed approaching +20 %. */
export function hordeScale(L) {
  return {
    hp: Math.min(1.5, 1 + .01 * (Math.max(0, L) + 1)),
    dmg: 1,
    speed: 1 + .2 * (1 - Math.exp(-Math.max(0, L) / 18)),
  };
}

/** Co-op factor: 1 + 0.55 per extra player. */
export const coopFactor = (players) => 1 + .55 * Math.max(0, Math.min(8, players) - 1);

/**
 * A wave's budget in points (MIRE.perPoint creatures a point): 20 x wave^1.75 for one Veteran player, x the co-op
 * factor, without an upper bound (wave 10 ~1,100, 20 ~3,800, 40 ~12,700). The difficulty's budget multiplies it (startWave).
 */
export const WAVE_CURVE = { base: 20, exp: 1.75 };
export function wavePoints(wave, players = 1) {
  // blight round 2 (2026-12-14): 30 w^1.6 -> 20 w^1.75 (gentler waves 2-9, steeper from wave 15: solo AI runs spread 7-22)
  return Math.round(WAVE_CURVE.base * Math.pow(Math.max(1, wave), WAVE_CURVE.exp) * coopFactor(players));
}

/** Breather length (s) before the next wave: shortens wave by wave down to a floor. */
export function breatherSeconds(wave) {
  return Math.max(HORDE.breather.min, HORDE.breather.first - HORDE.breather.perWave * Math.max(0, wave - 1));
}

/** Whether a wave is a surge: every HORDE.surgeEvery-th wave, which brings the Worm (2026-12-19: was a Colossus). */
export const isSurge = (wave) => wave > 0 && wave % HORDE.surgeEvery === 0;

/** Worms in a surge wave (mireWorm.js): one, and one more each 15 waves (the Colossus count it replaced). */
export const wormCount = (wave) => (isSurge(wave) ? 1 + Math.floor(wave / 15) : 0);

/** A roster's creatures ([[type, n], ...]: a wave group's entries). */
export const rosterBodies = (roster) => roster.reduce((s, [, n]) => s + n, 0);

/** Score multiplier of a difficulty tier (best-run tables are kept per mode and tier). */
export const SCORE_MULT = { recruit: .6, veteran: 1, nightmare: 1.5, apocalypse: 2.2 };
export const scoreMultiplier = (key) => SCORE_MULT[key] ?? 1;

/** Score for killing one creature. */
export const killScore = (type) => Math.round((CREATURES[type]?.points || 1) * 5);
