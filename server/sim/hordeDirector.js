// THE WAVE DIRECTOR (blightcore, 2026-12-22; docs/blight/DESIGN.md §9, BALANCE.md §9).
//
// The user's 0.12.0 Survival run (match e61a5e, Last Bastion, Veteran) could not be lost: with no army limit and waves
// sized by the wave number alone, the squad grew to 4,235 units, killed 844,000 creatures by minute 130 for 292 units
// lost and quit on wave 70 after four hours. The waves no longer read the defence; this module makes them.
//
// Each co-op wave (Survival, Holdout, Purge; not Versus or an Outbreak) is sized from the defenders' measured strength:
//
//   strength P = army at health (cost x hp share) + field works at health + other structures x .3 at health
//              + income (10 s samples, ~3 min average) x 2 minutes (what the squad can rebuild).
//   size n     = c x P x phase(wave), held between the wave curve's floor (hordeDefs.wavePoints x .55, x the steady time
//              pressure) and its ceiling (x 4, at most DIRECTOR.absMax creatures).
//
// c (creatures per unit of strength) is learned, wave by wave: the director aims each wave at a share of the defenders'
// value to destroy (the target pressure, rising with the wave and the minutes), measures what the wave really cost them
// (value destroyed + half the value of damage dealt, from hordeCreatures.wound) over the whole cycle up to the next wave,
// and moves c by (target / measured)^gain, at most x1.22 up and x.8 down a wave. A defence that loses nothing meets waves
// that grow ~22 % a wave until it does; one that bleeds gets smaller waves. The phase factor keeps the tension curve of
// DESIGN.md §1: two build-up waves, a heavier one, the surge (every fifth wave, with the Worm), then a breather wave.
//
// Steady time pressure: the target rises with the minutes as well as the wave (strong play buys time, not safety), and
// the floor grows with the minutes, so a squad that falls back to nothing still meets a growing tide.
//
// Cost: one pass over the units and buildings per wave and per 10 s sample (no per-tick work); deterministic (no
// randomness at all); everything lives in h.dir, a plain object saved with the horde state.

import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';

export const DIRECTOR = {
  sample: 100,             // ticks between samples (10 s): the income average and the next wave's preview
  incomeTau: 180,          // s: time constant of the income average
  incomeHorizon: 120,      // s of income counted as strength
  structWeight: .3,        // a non-field structure's value counts this much (field works count in full)
  damageWeight: .5,        // damage that did not kill counts this much of its value as loss
  c0: .55,                 // creatures per unit of strength at the start (learned from there)
  cMin: .05, cMax: 60,
  up: 1.15, down: .8, gain: .4,
  // mire2 (2026-12-28; the user: "it's impossible to lose once you survive the 2nd round"): the 0.18.0 run 2c5273 (Hollow
  // Vale, Veteran, two humans) lost a few rifle squads every five minutes from minute 10 to the relief at minute 67 while
  // killing 550,000 creatures and banking 112,000 materials. A wall that loses nothing caps the director at its ceiling
  // (more mass only dies at the wall) and its learning crawled at x1.15 a wave. Now:
  //  - a cycle that cost the defence under upFastBelow of its target moves c by upFast (x1.3), not up;
  //  - the siege grade sg (0..sgMax) rises one a wave the defence loses under sgUp of its target (from wave sgFrom) and falls
  //    one when it loses over sgDown of it: each grade brings more strains against the static defence (mireStrains.js:
  //    brutes, bulwarks, delvers, swarms), a bigger flank (horde.js FLANK) and lifts the ceiling by ceilPerGrade;
  upFast: 1.3, upFastBelow: .25,
  sgUp: .35, sgDown: 1.4, sgFrom: 3, sgMax: 10, ceilPerGrade: .12,
  floor: .55,              // the wave curve's share a wave never goes under (x the time pressure; floorEarly at wave 1,
  floorEarly: .3,          // rising to `floor` by wave floorRamp: an early defence that bleeds gets room to stand)
  floorRamp: 12,
  ceil: 4,                 // the wave curve's multiple a wave never goes over (from ceilFull waves on; 1 + ceilRamp a wave before)
  ceilRamp: .12,
  phaseRamp: 15,           // the tension curve's swing grows to its full size by this wave (the first surges are milder)
  absMax: 150000,          // creatures in one wave at most
  // the share of the defenders' value a standard (phase 1) wave should destroy: base + perWave x wave + perMinute x minutes
  target: { base: .02, perWave: .0025, perMinute: .0005, max: .2 },
  // steady time pressure on the floor: x(1 + perMinute x minutes past `from`)
  time: { from: 8, perMinute: .012 },
  // the tension curve over each five-wave cycle (wave % 5: 1 the breather wave after a surge ... 0 the surge itself);
  // size x phase, target x phase^1.5 (a bigger wave costs the defence more than in proportion)
  phase: [1.35, .65, .85, 1, 1.12],
  finale: 1.35,            // The Tide (Holdout) and the relief wave (Survival) on top of the surge
};

/** Whether the director sizes this horde's waves: the co-op modes (Survival, Holdout, Purge). */
export const directed = (h) => !!h && h.mode !== 'versus' && h.mode !== 'outbreak';

/** The director's saved state (h.dir). */
export function directorState(h) {
  return h.dir ??= { c: DIRECTOR.c0, inc: 0, incAt: -1, p0: 0, n0: 0, tgt: 0, ph: 1, lossV: 0, dmgV: 0, nx: 0, last: null, log: [], sg: 0 };
}

const val = (cost) => (cost?.materials || 0) + (cost?.energy || 0);

/** The defenders' strength now: { army, works, structs, income, total } (value units: materials + energy). */
export function strengthOf(game, h) {
  const d = directorState(h);
  let army = 0, works = 0, structs = 0;
  for (const u of game.units.values()) {
    if (u.owner === h.civ || !(u.hp > 0) || u.auto) continue;
    const c = game.civs[u.owner];
    if (!c || c.horde || !c.alive) continue;
    const def = ACTION_UNITS[u.type];
    if (!def || def.auto) continue;
    army += val(def.cost) * Math.min(1, u.hp / (u.maxHp || def.hp || 1));
  }
  for (const b of game.buildings.values()) {
    if (!(b.hp > 0)) continue;
    const c = game.civs[b.owner];
    if (!c || c.horde || !c.alive) continue;
    const def = ACTION_BUILDINGS[b.type];
    if (!def) continue;
    const v = val(def.cost) * Math.min(1, b.hp / (b.maxHp || def.hp || 1)) * (b.done === false ? .5 : 1);
    if (def.field) works += v; else structs += v;
  }
  const income = (d.inc || 0) * DIRECTOR.incomeHorizon;
  return { army: Math.round(army), works: Math.round(works), structs: Math.round(structs), income: Math.round(income),
    total: Math.round(army + works + structs * DIRECTOR.structWeight + income) };
}

/** Every DIRECTOR.sample ticks (hordeStep): the squad's income average. */
export function directorSample(game, h) {
  if (!directed(h) || game.tickN % DIRECTOR.sample !== 3) return false;
  const d = directorState(h);
  let rate = 0;
  for (const c of game.civs) if (!c.horde && c.alive) rate += (c.rates?.materials || 0) + (c.rates?.energy || 0);
  const dt = d.incAt < 0 ? DIRECTOR.incomeTau : Math.max(0, game.time - d.incAt);
  const k = 1 - Math.exp(-dt / DIRECTOR.incomeTau);
  d.inc = r3(d.inc + (rate - d.inc) * k);
  d.incAt = r2(game.time);
  return true;
}

/** What the Blight's strike cost a defender (hordeCreatures.wound): `before` and `after` the target's health. */
export function directorLoss(h, target, before, after) {
  const d = h.dir;
  if (!d || !(before > after)) return;
  const def = target.isUnit ? ACTION_UNITS[target.type] : ACTION_BUILDINGS[target.type];
  if (!def || def.auto || target.auto) return;
  const v = val(def.cost), max = target.maxHp || def.hp || 1;
  d.dmgV += v * Math.min(1, (before - Math.max(0, after)) / max);
  if (after <= 0) d.lossV += v;
}

/** The target pressure of a wave: the share of the defenders' value it should destroy (phase 1, before the phase). */
export function targetPressure(wave, minutes, diff) {
  const t = DIRECTOR.target;
  return Math.min(t.max, t.base + t.perWave * wave + t.perMinute * Math.max(0, minutes)) * (diff.press ?? 1);
}

/** The tension curve's factor for a wave (finale: The Tide or the relief wave). */
export function phaseOf(wave, finale = false) {
  const swing = Math.min(1, Math.max(0, wave) / DIRECTOR.phaseRamp);
  return r3((1 + (DIRECTOR.phase[wave % 5] - 1) * swing) * (finale ? DIRECTOR.finale : 1));
}

/** The floor (share of the curve) at a wave: it closes in over the first waves. */
export const floorOf = (wave) => DIRECTOR.floorEarly + (DIRECTOR.floor - DIRECTOR.floorEarly) * Math.min(1, Math.max(0, wave - 1) / (DIRECTOR.floorRamp - 1));

/** The ceiling (multiple of the curve) at a wave: it opens up over the first waves. */
export const ceilingOf = (wave) => Math.min(DIRECTOR.ceil, 1 + DIRECTOR.ceilRamp * Math.max(0, wave - 1));

/** The steady time pressure on the floor at `minutes` into the run. */
export const timePressure = (minutes) => 1 + DIRECTOR.time.perMinute * Math.max(0, minutes - DIRECTOR.time.from);

/**
 * A wave's size (creatures). `curve`: the wave curve's size with every multiplier of the mode (horde.js startWave);
 * `wave` the wave number; `minutes` since the first wave; `finale` The Tide or the relief wave; `commit` false for the
 * breather's preview (nothing is learned or stored). Before sizing a committed wave, the last cycle's measured cost
 * updates c.
 */
export function directorSize(game, h, curve, wave, minutes, diff, finale = false, commit = true) {
  const d = directorState(h), D = DIRECTOR;
  const s = strengthOf(game, h);
  let c = d.c;
  // learn from the last cycle (wave start to now): its real coefficient, moved toward the target
  const learn = d.p0 > 0 && d.n0 > 0 && d.tgt > 0;
  let lost = 0, f = 1;
  if (learn) {
    lost = (d.lossV + D.damageWeight * Math.max(0, d.dmgV - d.lossV)) / d.p0;
    f = Math.min(lost < d.tgt * D.upFastBelow ? D.upFast : D.up, Math.max(D.down, Math.pow(d.tgt / Math.max(lost, 1e-4), D.gain)));
    const used = d.n0 / Math.max(1, d.p0 * d.ph);   // the coefficient the last wave really fielded (floor and ceiling included)
    c = Math.min(D.cMax, Math.max(D.cMin, used * f));
  }
  // mire2: the siege grade (committed waves only; the preview reads the grade as it stands)
  let sg = d.sg || 0;
  if (learn && wave - 1 >= D.sgFrom) sg = lost < d.tgt * D.sgUp ? Math.min(D.sgMax, sg + 1) : lost > d.tgt * D.sgDown ? Math.max(0, sg - 1) : sg;
  const ph = phaseOf(wave, finale);
  // the floor takes the phase only downward (a weak defence is not hit by a surge it cannot meet); the ceiling all of it
  const lo = curve * floorOf(wave) * Math.min(1, ph) * timePressure(minutes), hi = Math.min(D.absMax, Math.max(lo, curve * ceilingOf(wave) * (1 + D.ceilPerGrade * sg) * ph));
  const want = c * Math.max(1, s.total) * ph;
  const n = Math.max(20, Math.round(Math.min(hi, Math.max(lo, want))));
  if (!commit) return n;
  if (learn) {
    d.log.push([wave - 1, Math.round(d.p0), d.n0, r3(lost), r3(d.tgt), r3(f), sg]);
    if (d.log.length > 12) d.log.shift();
  }
  d.sg = sg;
  d.c = r3(c); d.p0 = s.total; d.n0 = n; d.ph = r3(ph);
  d.tgt = r3(targetPressure(wave, minutes, diff) * Math.pow(ph, 1.5));
  d.lossV = 0; d.dmgV = 0;
  d.last = { wave, curve: Math.round(curve), n, p: s.total, army: s.army, works: s.works, structs: s.structs, income: s.income, tgt: d.tgt, sg };
  return n;
}

/**
 * The Mire's moves (miremoves, 2026-12-22; mireMoves.js, DESIGN.md §10): how many a wave plays, on the tension curve.
 * MOVE_BEATS by wave % 5 (0 the surge ... 1 the breather wave after it): none on the breather, one on each build-up wave,
 * two on the surge; one more every 15 waves (not on the breather), one more on the finale; x the tier (MOVE_TIER), the
 * fraction kept when `frac` (a hash in [0, 1)) falls under it. None before wave 3 (the first waves teach the basics).
 */
export const MOVE_BEATS = [2, 0, 1, 1, 1];
export const MOVE_TIER = { recruit: .55, veteran: 1, nightmare: 1.2, apocalypse: 1.5 };
export function movesFor(wave, diffKey, finale = false, frac = 0) {
  if (wave < 3) return 0;
  const beat = MOVE_BEATS[wave % 5];
  if (!beat && !finale) return 0;
  const n = (beat + Math.floor(wave / 15) + (finale ? 1 : 0)) * (MOVE_TIER[diffKey] ?? 1);
  return Math.floor(n) + (frac < n - Math.floor(n) ? 1 : 0);
}

/**
 * Night waves (blightatmo, 2026-12-22): some co-op waves come after dark. Presentation only (the client darkens the sky
 * and lights the field with flares, muzzle flashes and fire); the rules are the same as by day. Decided for the next wave
 * when a breather starts (horde.js planNight), saved as h.night and sent on the wire ('nt'), so the squad sees it coming
 * through the whole breather. Never before wave NIGHT.from, never on the breather wave after a surge (wave % 5 === 1),
 * never two nights running; always for the finale (The Tide, the relief wave). Otherwise a chance that grows with the
 * wave, higher for a surge, x the tier, held under NIGHT.max; `frac` is a hash of the seed and the wave in [0, 1).
 */
export const NIGHT = { from: 4, base: .18, surge: .45, perWave: .004, max: .65, tier: { recruit: .6, veteran: 1, nightmare: 1.2, apocalypse: 1.4 } };
export function nightFor(wave, diffKey, finale = false, prev = false, frac = 0) {
  if (wave < NIGHT.from) return false;
  if (finale) return true;
  if (wave % 5 === 1 || prev) return false;
  const p = Math.min(NIGHT.max, ((wave % 5 === 0 ? NIGHT.surge : NIGHT.base) + NIGHT.perWave * wave) * (NIGHT.tier[diffKey] ?? 1));
  return frac < p;
}

/** The kill bounty's multiplier for a wave the director grew past the curve (the bounty per wave grows as its root). */
export const bountyScale = (curve, n) => (n > curve ? r3(Math.sqrt(curve / n)) : 1);

function r2(n) { return Math.round(n * 100) / 100; }
function r3(n) { return Math.round(n * 1000) / 1000; }
