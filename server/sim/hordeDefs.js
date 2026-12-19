// BLIGHT modes (docs/blight/DESIGN.md; horde rework docs/balance/BLIGHT_HORDE.md, docs/blight/HORDE_PACKS.md): creature
// roster and the wave-scaling formulas.
//
// Everything here is pure data and pure functions of (wave, players), so the scaling can be tested and tuned without a
// match. The simulation lives in horde.js, hordeCreatures.js and hordePacks.js.
//
// The Blight is an original creation for this game: a fungal-flesh contagion that grows out of the ground in hives,
// sends waves of mutated organisms at anything that lives, and raises fallen soldiers as husks.
//
// 2026-12-14 horde rework: flat strength, growing numbers. Swarm creatures are about a third as tough as before and are
// simulated in packs of bodies; a wave fields 30 x wave^1.6 points of swarm (a Crawler is one point) without an upper
// bound; health grows 1 % a wave (at most x1.5), damage not at all, speed at most +20 %. Elites are gone: bodies past the
// live budget wait in a reserve at the spawns. Specials come a few per wave on top, bosses every fifth wave.

import { ACTION_UNITS } from './actionDefinitions.js';

export const HORDE_OBJECTIVE = 'horde';
export const HORDE_PREFIX = 'blight_';
export const HORDE_NAME = 'The Blight';
export const HORDE_COLOR = '#8fae2c';   // sickly yellow-green, outside every team palette

/**
 * Creature roster. hp / dmg / speed are the wave-1 values before scaling (per body for the swarm kinds); `cd` the strike
 * cooldown (s), `reach` the strike distance beyond both bodies (world units; a hex is ~1.73), `vsB` the multiplier
 * against structures, `points` what one body costs from a wave's budget. role: swarm (hunts soft targets: troops first),
 * ranged (spits acid from range), brute (smashes structures, defenses first), carrier (bursts into crawlers when it
 * dies), boss (slams everything around it), hive (immobile nest, spawns waves and spreads the corrupted ground).
 * `pack`: a swarm kind simulated as packs of bodies (hordePacks.js): `max` bodies a pack at most (x2 / x3 when the
 * horde is huge), the pack's footprint grows with the square root of its bodies (packRadius).
 */
export const CREATURES = {
  // 2026-12-14 horde rework: was crawler 30 / 3 / 3 points, husk 48 / 3.5 / 4, spitter 52 / 6 / 7, mauler 260 / 20 / 16,
  // broodsac 120 / 3 / 12 (brood 4), leaper 70, bloater 150, screamer 90 hp
  blight_crawler: { name: 'Crawler', glyph: 'CR', role: 'swarm', hp: 8, dmg: 1.5, cd: .9, speed: 1.18, radius: .1, reach: .16, vsB: .35, points: 1, aggro: 3.4, vision: 4.6,
    pack: { max: 40 }, climb: { pile: 12, rate: 4 },   // a pile of 12 bodies against a wall, then 4 bodies a second climb over
    desc: 'A skittering knot of claws and exposed sinew. Fast, fragile and never alone.' },
  blight_husk: { name: 'Husk', glyph: 'HU', role: 'swarm', hp: 12, dmg: 2, cd: 1, speed: .95, radius: .12, reach: .16, vsB: .4, points: 1, aggro: 3.2, vision: 4.4,
    pack: { max: 40 }, desc: 'A fallen soldier the Blight has raised. It still wears the uniform.' },
  blight_spitter: { name: 'Spitter', glyph: 'SP', role: 'ranged', hp: 18, dmg: 3, cd: 2.3, speed: .82, radius: .13, reach: 2.4, vsB: .7, points: 3, aggro: 3.9, vision: 5,
    pack: { max: 20 }, splash: .5, desc: 'A swollen throat-sac that hurls corrosive bile over the heads of the swarm.' },
  blight_mauler: { name: 'Mauler', glyph: 'MA', role: 'brute', hp: 90, dmg: 10, cd: 1.8, speed: .74, radius: .22, reach: .2, vsB: 4, points: 8, aggro: 2.6, vision: 4.4,
    pack: { max: 10 }, desc: 'A hunched slab of armoured gristle with battering-ram forearms. It goes for walls and guns.' },
  blight_broodsac: { name: 'Broodsac', glyph: 'BS', role: 'carrier', hp: 40, dmg: 1.5, cd: 1.1, speed: .66, radius: .2, reach: .18, vsB: .3, points: 5, aggro: 2.4, vision: 4.2,
    pack: { max: 8 }, brood: 6, desc: 'A lurching, translucent bladder packed with unborn crawlers. Kill it and they spill out.' },
  blight_colossus: { name: 'Colossus', glyph: 'CO', role: 'boss', hp: 2400, dmg: 45, cd: 2.4, speed: .6, radius: .38, reach: .3, vsB: 5, points: 120, aggro: 3, vision: 5.5,
    slam: .85, slamWindup: .9, charge: { range: 5, min: 2, windup: 1.3, cd: 16, speed: 2.6, dmg: 1.4, width: .6 }, desc: 'A walking mountain of fused bodies. Its slam flattens squads and bunkers alike.' },
  // 2026-12-12 round 1 (docs/blight/DESIGN.md): special creatures with readable telegraphs. Ability blocks: windup =
  // telegraph seconds (a 'windup' event goes out first), cd = cooldown. 2026-12-14: they come a few per wave on top of
  // the swarm: one per `every` waves from wave `from` (x the co-op factor; specialCount).
  blight_leaper: { name: 'Leaper', glyph: 'LP', role: 'leaper', hp: 35, dmg: 9, cd: 1.1, speed: 1.3, radius: .12, reach: .16, vsB: .3, points: 9, aggro: 4.2, vision: 5.2,
    pounce: { range: 3.2, min: 1.2, windup: .8, cd: 9, dmg: 3, pin: 1.5 }, every: 4, from: 4,
    desc: 'A long-limbed stalker that skirts your guns, coils, and pounces over walls onto the men behind them.' },
  blight_bloater: { name: 'Bloater', glyph: 'BL', role: 'bomber', hp: 60, dmg: 4, cd: 1.5, speed: .55, radius: .2, reach: .2, vsB: .5, points: 14, aggro: 2.6, vision: 4.2,
    blast: { radius: 1.1, windup: 1.4, dmg: 60, vsB: 3.5, dud: .35 }, every: 5, from: 6,
    desc: 'A waddling sack of caustic gas. It swells against your walls and bursts; shoot it early and it pops short.' },
  blight_screamer: { name: 'Screamer', glyph: 'SC', role: 'support', hp: 40, dmg: 3, cd: 1.2, speed: .8, radius: .13, reach: .16, vsB: .3, points: 15, aggro: 4.6, vision: 6,
    shriek: { radius: 3.2, windup: 1.2, cd: 13, duration: 6, speed: 1.3, dmg: 1.3, keep: 3.4 }, every: 8, from: 8,
    desc: 'A gaunt thing with a split throat. Its shriek sends every creature around it into a frenzy. Kill it first.' },
  // the Mire (2026-12-18, R7 R8 R21 R56; server mire.js): one kind of creature, simulated as a density field. This entry is
  // the knot: one Blight unit per occupied 2x2 block near the players that combat targets (a pack of n bodies; hp a body
  // and points must match mire.js MIRE.hp / MIRE.points). Never planned by planRoster (it has no composition weight).
  blight_mire: { name: 'Mire', glyph: 'MI', role: 'swarm', hp: 3.5, dmg: 1, cd: 1, speed: 1.05, radius: .7, reach: .2, vsB: .55, points: .25, aggro: 0, vision: 2.5,
    pack: { max: 1e9 }, bounty: .06, desc: 'A hunched thing of living tar on four clawed limbs, embers in its cracks. Where enough of them gather they fuse into one heaving slick that climbs whatever stands in its way.' },
  // the Worm (2026-12-19; server mireWorm.js): on a boss wave part of the Mire fuses into one huge tar worm that leaps over
  // the lines, splashes back into the slick and burrows under them. This entry is its unit while it is above ground (a
  // single creature: hp is set by mireWorm.js from its mass; it never moves or strikes on its own). Never planned by planRoster.
  blight_worm: { name: 'The Worm', glyph: 'WO', role: 'boss', hp: 2400, dmg: 70, cd: 99, speed: 0, radius: .5, reach: 0, vsB: 3.7, points: 120, aggro: 0, vision: 5,
    desc: 'Mire fused into one ridged worm of tar with a ringed maw. It leaps over your lines, splashes into a pool where it lands and burrows under the ground to burst out again. Shell the mound.' },
  // Spore Spire (2026-12-19; server mireSpires.js): the Mire's anti-air, grown out of thick slick where aircraft work.
  // Its unit (hp, damage set by mireSpires.js) never moves or strikes the ground; it lobs globs at low aircraft. Never planned.
  blight_spire: { name: 'Spore Spire', glyph: 'SR', role: 'spire', hp: 200, dmg: 22, cd: 3.6, speed: 0, radius: .3, reach: 0, vsB: 0, points: 6, aggro: 0, vision: 6,
    desc: 'A tall stalk of tar rooted in the slick, ringed with glowing bands. It lobs burning globs at low aircraft. Ground fire and shells bring it down; burning the slick under it kills it.' },
  blight_heart: { name: 'Heart of the Blight', glyph: 'HT', role: 'heart', hp: 6000, dmg: 0, cd: 99, speed: 0, radius: .8, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 7,
    shield: .25, desc: 'The root of the infection. While any hive still beats it shrugs off most harm. Burn the hives, then burn it.' },
  blight_hive: { name: 'Blight Hive', glyph: 'HV', role: 'hive', hp: 900, dmg: 0, cd: 99, speed: 0, radius: .5, reach: 0, vsB: 0, points: 0, aggro: 0, vision: 5.5,
    desc: 'A pulsing mound of rot that births the waves and corrupts the ground around it. Burn it for supplies.' },
};
export const HORDE_TYPES = Object.keys(CREATURES);
export const isHordeType = (type) => typeof type === 'string' && type.startsWith(HORDE_PREFIX);
/** The swarm kinds simulated as packs, in roster order. */
export const PACK_TYPES = HORDE_TYPES.filter((k) => CREATURES[k].pack);
export const isPackType = (type) => !!CREATURES[type]?.pack;
/** A pack's footprint radius (world units) for `n` bodies of `type`; the client uses the same formula (HORDE_PACKS.md §1.2). */
export function packRadius(type, n) {
  const r = CREATURES[type].radius;
  return Math.round(r * (1 + 1.2 * (Math.sqrt(Math.max(1, n)) - 1)) * 1000) / 1000;
}

// The creatures join ACTION_UNITS so combat, snapshots and the client's hover card treat them as units. They are
// `auto` (never trainable: actionDefinitions builds the training lists before this module loads) and carry no
// `weapon` (actionCombat skips them; horde.js resolves their strikes). `pack`: the unit is a pack of bodies (the wire's
// men field carries its body count, actionUpgrades.menOf).
for (const [key, c] of Object.entries(CREATURES)) {
  if (ACTION_UNITS[key]) continue;
  ACTION_UNITS[key] = {
    name: c.name, glyph: c.glyph, move: 'infantry', cat: 'horde', air: false, tier: 1, age: 0, facility: null, auto: true, horde: c.role,
    cost: { materials: 0, energy: 0 }, capacity: 0, time: 0, hp: c.hp, atk: c.dmg, def: 0, vision: c.vision, speed: c.speed,
    range: Math.max(.3, c.reach), radius: c.radius, weapon: null, antiBuilding: c.vsB, capture: false, desc: c.desc,
    ...(c.pack && { pack: true, packMax: c.pack.max }),
  };
}

/**
 * Tuning. `cap` is the live BODY budget (bodies past it wait in the reserve at the spawns and pour in as the front
 * dies); `packCap` bounds the live packs (the server's entity budget: the horde step must hold 3 ms at 500 packs).
 * When the live packs reach packGrow x packCap the largest pack size doubles, at packCap it triples (BLIGHT_HORDE.md,
 * "When the horde gets too big"). `prep` is the build-up before wave 1; breathers shorten from `breather.first` to
 * `breather.min`.
 */
export const HORDE = {
  cap: 6000,               // bodies, one player; + capPerPlayer per extra player, at most capMax (capFor)
  capPerPlayer: 1500,
  capMax: 16000,
  packCap: 500,
  packGrow: .8,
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
  // 2026-12-14: the kill bounty (materials to whoever made the kill): per swarm body, per special, per Colossus
  bounty: { body: .25, special: 3, boss: 60 },
  // Blight lane maps (2026-12-13, docs/blight/BALANCE.md §7): every wave meets a fortified chokepoint, with no flank to
  // turn, so from wave `from` the budget is a little higher and the strains that break static lines (maulers and
  // bloaters breach, spitters outrange) weigh more
  lanes: { from: 4, budget: 1, siege: 1.25 },   // 2026-12-13 difficulty pass: was budget 1.1, siege 1.35
};

/**
 * Difficulty tiers (rules.blightDifficulty; docs/blight/DESIGN.md). Multipliers on the veteran (standard) game:
 * budget = wave points (now the body count), hp / dmg = creature health and damage, prep / breather = build-up and
 * breather lengths, rise = husks per fallen man, supply / hiveReward = payouts, cap = live body budget.
 * (`level` scaled the old time pressure, which is gone; kept for the record.)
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
 * 2026-12-14: versus spite counts bodies now (a kill is a body), so it is a tenth per kill of what it was per creature.
 */
export const BLIGHT_MODES = {
  survival: { name: 'Survival' },
  holdout: { name: 'Holdout', waves: { recruit: 12, veteran: 15, nightmare: 20, apocalypse: 25 }, tideBosses: 2, tideBudget: 1.6 },
  purge: { name: 'Purge', hives: 3, hivesPerPlayer: 1, heartShield: .25, levelRate: 1.3, regrowEvery: 2, retaliation: .4 },   // 12-13: was 1.6 / .5
  versus: { name: 'Versus', spitePerScore: .002, spiteMax: .5, suddenDeathWave: 20, suddenDeath: 1.5 },   // 12-14: per body (was .02 per creature)
  outbreak: {
    low: { name: 'Outbreak (low)', firstAt: 420, hives: 1, hivesMax: 3, cycle: 150, budget: .4, cap: .5 },     // 12-13: budget was .45
    high: { name: 'Outbreak (high)', firstAt: 300, hives: 2, hivesMax: 5, cycle: 110, budget: .65, cap: .75 },  // 12-13: was .75
  },
};

/** Live body budget for a match: grows with the players, scaled by difficulty and mode. */
export function capFor(players, diff = BLIGHT_DIFFICULTY.veteran, scale = 1) {
  const base = HORDE.cap + HORDE.capPerPlayer * Math.max(0, Math.min(8, players) - 1);
  return Math.max(400, Math.min(HORDE.capMax, Math.round(base * (diff.cap || 1) * scale)));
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
 * A wave's swarm budget in points (a Crawler body is one point): 30 x wave^1.6 for one Veteran player, x the co-op
 * factor, without an upper bound (wave 10 ~1,200, 20 ~3,600, 40 ~11,000). The difficulty's budget multiplies it (startWave).
 */
export const WAVE_CURVE = { base: 20, exp: 1.75 };
export function wavePoints(wave, players = 1) {
  // blight round 2 (2026-12-14): 30 w^1.6 -> 20 w^1.75 (gentler waves 2-9, steeper from wave 15: solo AI runs spread 7-22)
  return Math.round(WAVE_CURVE.base * Math.pow(Math.max(1, wave), WAVE_CURVE.exp) * coopFactor(players));
}

const SIEGE = new Set(['blight_mauler', 'blight_bloater', 'blight_spitter']);

/** The swarm's mix at a wave, as shares of the points budget (crawlers always dominate; heavier kinds join later). */
export function compositionWeights(wave) {
  return {
    blight_crawler: 10,
    blight_spitter: wave >= 3 ? Math.min(1.6, .3 + .08 * wave) : 0,
    blight_mauler: wave >= 4 ? Math.min(1.8, .3 + .09 * wave) : 0,
    blight_broodsac: wave >= 6 ? Math.min(1, .15 + .05 * wave) : 0,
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

/** Specials of a type in a wave: one per `every` waves from wave `from`, x the co-op factor (rounded). */
export function specialCount(type, wave, players = 1) {
  const c = CREATURES[type];
  if (!c?.every || wave < c.from) return 0;
  return Math.round(Math.floor(wave / c.every) * coopFactor(players));
}

/** Elites are gone (2026-12-14); kept as identities for any older caller. */
export const eliteHp = () => 1;
export const eliteDmg = () => 1;
export const eliteSize = () => 1;

/**
 * Plans a wave: the swarm budget split over the kinds by weight (deterministic: shares of the budget, the remainder in
 * crawlers), each kind chunked into packs of at most its pack size, then the wave's specials. Returns
 * [[type, n], ...]: n bodies for a pack kind, 1 for a special. `siege` weighs the wall-breaking kinds (lane maps).
 * `rand` (game.rng) only shuffles nothing here; the caller shuffles the order.
 */
export function planRoster(wave, players, budgetMul = 1, siege = 1, specials = true) {
  const budget = Math.max(1, Math.round(wavePoints(wave, players) * budgetMul));
  const weights = Object.entries(compositionWeights(wave)).filter(([, w]) => w > 0).map(([k, w]) => [k, SIEGE.has(k) ? w * siege : w]);
  const total = weights.reduce((s, [, w]) => s + w, 0);
  const bodies = {};
  let spent = 0;
  for (const [k, w] of weights) {
    if (k === 'blight_crawler') continue;
    const n = Math.floor(budget * w / total / CREATURES[k].points);
    bodies[k] = n; spent += n * CREATURES[k].points;
  }
  bodies.blight_crawler = Math.max(0, budget - spent);
  const roster = [];
  for (const k of PACK_TYPES) {
    const n = bodies[k] || 0;
    if (!n) continue;
    const max = CREATURES[k].pack.max, packs = Math.ceil(n / max);
    for (let i = 0; i < packs; i++) roster.push([k, Math.floor(n / packs) + (i < n % packs ? 1 : 0)]);
  }
  if (specials) for (const k of ['blight_leaper', 'blight_bloater', 'blight_screamer']) for (let i = specialCount(k, wave, players); i > 0; i--) roster.push([k, 1]);
  return roster;
}

/** A roster's total strength in points. */
export function rosterPoints(roster) {
  return roster.reduce((s, [type, n]) => s + CREATURES[type].points * n, 0);
}

/** A roster's bodies (a special counts one). */
export const rosterBodies = (roster) => roster.reduce((s, [, n]) => s + n, 0);

/** Score multiplier of a difficulty tier (best-run tables are kept per mode and tier). */
export const SCORE_MULT = { recruit: .6, veteran: 1, nightmare: 1.5, apocalypse: 2.2 };
export const scoreMultiplier = (key) => SCORE_MULT[key] ?? 1;

/** Score for killing one body (or one special). */
export const killScore = (type) => Math.round((CREATURES[type]?.points || 1) * 5);
