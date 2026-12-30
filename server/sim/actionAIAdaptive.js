// The Adaptive AI (feedback 2026-12-18: R9 / R20 one difficulty that plays like a fun human, R10 no snowballed 4v4s).
//
// One difficulty replaces Relaxed / Standard / Hard / Expert / Brutal (constants.DIFFICULTY). This module is the layer
// that makes it adaptive and human-paced; actionAI.planActionAI calls adaptStep at the top of every plan and asks
// pushAllowed before it launches an attack.
//
//  1. Rubber band (R9). Every ADAPT.every s the AI measures its side's power (army value at its health, three minutes of
//     income, its bases by tier) against the strongest hostile side. Behind, its level climbs toward ADAPTIVE.max
//     (Expert's planning: counters, flanks, pull-backs, earlier evacuations, more task-force axes); ahead, it eases
//     toward ADAPTIVE.min (Standard), each in proportion to the gap (ADAPT.span); a fair fight (within ADAPT.dead)
//     brings it back to ADAPTIVE.start. The level is never a
//     resource bonus: it only changes how well the AI plays (constants.aiProfile interpolates the skill).
//     A side far ahead also *eases off* (p.adapt.ease 0..1): longer breathers and a bigger army before each push, so a
//     lead is pressed home over several pushes instead of one avalanche. The ease fades out between minutes 20 and 30 (ADAPT.fade),
//     so every match still comes to an end.
//  2. Beats (R20). build -> (probe) -> push -> consolidate | breather -> build. A probe is a small fast detachment that
//     feels out the enemy's front and harasses its outskirts. A push is the existing task-force operation, opened by a
//     telegraphed artillery preparation (actionAIOps.runOperation: the guns shell the objective for PREP s and the
//     defender is told an attack is coming). A successful push consolidates: the troops hold the captured ground and
//     dig a line facing the enemy (actionAIWorks.digConsolidation). Then a breather, during which the AI rebuilds and
//     does not attack (it still defends, counter-attacks a beaten assault and expands).
//  3. A personality per match (R20): the lobby personality (warlord / merchant / builder) still steers economy and
//     research; on top, each AI draws a style for the match (STYLES: combined arms, raider, turtler), deterministic from
//     the match seed and its seat and weighted by that personality. The style sets the opening, push size, breathers,
//     probes, works budget and its composition tilt.
//  4. Standing (R10). updateStanding gives every civ (human or AI) civ.siegeShield: the damage its structures take, which
//     falls to SHIELD.min when the strongest hostile side is far ahead of its own, and its field defences are cheaper
//     by the same factor while it is under attack (actionBases.fieldCost). The defender's advantage grows with the
//     attacker's lead, so a snowball slows down at every base it reaches; it fades out over SHIELD.fade (minutes
//     25-35 since the pacing pass, 2026-12-22), so a beaten side cannot hold its last bases for good.
//
// Determinism: no randomness (styles come from a hash of the seed and seat). Saved with the plan (p.adapt: plain
// numbers and strings). Cost: one O(units) power pass every 10 s for the whole game, the rest per plan call.
import { ADAPTIVE, aiLevel } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { WAVES, tempo, teamPushing } from './actionAIWaves.js';
import { proxyOf } from './actionAIProxy.js';   // fb/aiplay: the probes' human stand-ins (never set in play)
import { lateClock, paceSiege } from './mapPace.js';   // aimatch (2026-12-22): per-map pacing   // 2026-12-19: late-game waves and team offensives
import { concedeStep } from './endgame.js';   // polishai (2026-12-28): a beaten all-AI side concedes

export const ADAPT = {
  every: 20,        // s between strength evaluations
  step: .12,        // the largest level change per evaluation
  span: 4,          // level target: start + span x (the gap beyond the dead band) behind; ahead it eases at 60 % of that
  dead: .12,        // ratios within 1 +- dead: the level returns to ADAPTIVE.start
  lead: [1.3, 2],   // team power ratio where the leader starts to ease off, and where it eases off fully
  fade: [1200, 1800],   // s: the ease fades out over this window (20 -> 30 min), so matches still end (pacing 2026-12-22: was 25 -> 35)
  // s: the closing bars (actionAI: superiority, a 30-strong army, parity, any 16-strong army) and the time after which
  // the beats no longer hold an attack back
  // pacing (2026-12-22, pacing.js item 5): band [2100, 2700] -> [1800, 2400] (minutes 30-40)
  close: [1200, 1500, 1800, 2100], free: 1800, band: [1800, 2400],   // 2026-12-19 late-game tempo: free 2100 -> 1800 (minute 30)
};
// the defender's advantage (updateStanding): structures take x shield damage, field defences cost x shield under attack
// fade: s, the window over which the advantage fades out late in a match (R10 verify: a beaten side kept it for good, and
// with it the last bases of a 4v4 held out for 15-30 minutes)
// late: [from s, full s, factor]: from minute 35 to 45 every structure takes up to 1.6x damage (2026-12-19 late-game tempo:
// 4v4s ground on for 15-30 minutes once one side had won the field; long sieges now end)
// pacing (2026-12-22, pacing.js item 5): fade [1800, 2400] -> [1500, 2100] and late [2100, 2700] -> [1800, 2400] (five minutes
// earlier: the economy pass brings the decisive lead about ten minutes sooner)
export const SHIELD = { from: 1.2, full: 2.4, min: .72, siege: 60, fade: [1500, 2100], late: [1800, 2400, 1.6] };   // 2026-12-19: fade [2100, 2700] -> [1800, 2400]

/**
 * Match styles. opening: earliest push (s); push: army needed for a push, as a share of the army floor; probes per
 * cycle; breather: [min, max] s after a push; consolidate: s holding a captured front; works: works budget factor;
 * armour / artillery: composition tilt; raid: task-force raiders (+1 always when large enough, -1 never); prep: s of
 * artillery preparation before a push steps off.
 * aimatch (2026-12-22, actionAIStyles): fort: armed works per base beyond the tables (actionAIWorks.defendBase);
 * worksStart: s added to the planned works' start; counter: counter-attacks a beaten attack at any level (actionAI);
 * a raider (raid 1) also sends raid parties between pushes (actionAIStyles.raidParty).
 */
export const STYLES = {
  combined: { name: 'Combined arms', opening: 570, push: 1, probes: 1, breather: [80, 120], consolidate: 80, works: 1, armour: .03, artillery: .02, raid: 0, prep: 24, fort: 0, worksStart: 0, counter: false },
  raider: { name: 'Raider', opening: 500, push: .85, probes: 2, breather: [55, 85], consolidate: 55, works: .8, armour: .06, artillery: -.02, raid: 1, prep: 16, fort: -1, worksStart: 60, counter: false },
  turtler: { name: 'Turtler', opening: 690, push: 1.2, probes: 1, breather: [110, 160], consolidate: 120, works: 1.45, armour: -.02, artillery: .06, raid: -1, prep: 32, fort: 2, worksStart: -150, counter: true },
};
const STYLE_WEIGHTS = { warlord: { raider: 5, combined: 3, turtler: 1 }, merchant: { combined: 4, turtler: 3, raider: 2 }, builder: { turtler: 5, combined: 3, raider: 1 } };
const BEATS = ['build', 'probe', 'push', 'consolidate', 'breather'];

// a small integer hash (deterministic per seed and seat)
function hash(a, b) {
  let h = (Math.imul(a | 0, 0x9e3779b1) ^ Math.imul((b | 0) + 0x7f4a7c15, 0x85ebca6b)) >>> 0;
  h = Math.imul(h ^ (h >>> 15), 0x2c1b3c6d) >>> 0;
  return (h ^ (h >>> 13)) >>> 0;
}

/** The style an AI plays this match (STYLES key). */
export function styleFor(game, civ) {
  const w = STYLE_WEIGHTS[civ.personality] || STYLE_WEIGHTS.merchant;
  const keys = Object.keys(w), total = keys.reduce((n, k) => n + w[k], 0);
  let r = hash(Number(game.seed) || 0, civ.id) % total;
  for (const k of keys) { if (r < w[k]) return k; r -= w[k]; }
  return 'combined';
}
export const styleOf = (civ) => STYLES[proxyOf(civ)?.style || civ.aiPlan?.adapt?.style] || STYLES.combined;

// ---------------------------------------------------------------- power and standing
const unitValue = (d) => (d.cost?.materials || 0) + 1.5 * (d.cost?.energy || 0);
/** Each living civ's power: army value at its health + three minutes of income + 300 per base tier. */
export function powers(game) {
  const out = new Float64Array(game.civs.length);
  for (const u of game.units.values()) {
    if (u.owner < 0 || u.owner >= out.length || u.auto || u.hp <= 0) continue;
    const d = ACTION_UNITS[u.type];
    if (!d || d.cat === 'horde' || d.civilian) continue;
    out[u.owner] += unitValue(d) * Math.max(.2, u.hp / (u.maxHp || 1));
  }
  for (const c of game.civs) {
    if (!c.alive || c.horde || c.id >= out.length) { if (c.id < out.length) out[c.id] = 0; continue; }
    out[c.id] += ((c.rates?.materials || 0) + 1.5 * (c.rates?.energy || 0)) * 180;
  }
  for (const s of game.sites) if (s.slots && s.owner >= 0 && s.owner < out.length && s.hq) out[s.owner] += 300 * (s.tier || 1);
  return out;
}
/** Total power per team (team id -> power) of the living, non-Blight civs. */
function teamPowers(game, pw) {
  const t = new Map();
  for (const c of game.civs) if (c.alive && !c.horde) t.set(c.team, (t.get(c.team) || 0) + pw[c.id]);
  return t;
}
/** [own side's power, the strongest hostile side's power] for a civ. */
function sides(game, civ, tp) {
  let mine = tp.get(civ.team) || 0, worst = 0;
  for (const [team, v] of tp) if (team !== civ.team && v > worst) worst = v;
  return [mine, worst];
}

// ---------------------------------------------------------------- against a human (fb/aiplay, 2026-12-25)
// The user: "Make the AI play better, it's so easy to beat them, if the player is advancing quickly quickly scale their
// difficulty to match". The band above re-measured every 20 s, moved at most .12 a step (Standard to Expert took four
// minutes), stopped at Expert, and the AI eased off when the comparison put it ahead. Against a side with a human player
// (humanRival), from the first measurement:
//  - it measures every HUMAN.every s and looks ahead: the gap is the human side's power over its own, projected
//    HUMAN.ahead s on along its trend over the last HUMAN.window s (a human pulling away is answered before the gap is
//    wide: income and new bases count in the power at once, the army they pay for comes later);
//  - the level climbs toward start + (gap - 1 - dead) x HUMAN.span, up to HUMAN.max (Brutal's planning), by up to
//    HUMAN.up a step (Standard to Brutal in about a minute and a half), and comes down by HUMAN.down a step (a struggling
//    player is not crushed by a sudden swing back);
//  - it never eases off while the human side is level with it or gaining (the ease is for a lead over a human, and then
//    builds up slowly);
//  - when skill is not enough, a catch-up boost: its income is raised by up to HUMAN.boost.max (40 %) in proportion to
//    the projected gap past HUMAN.boost.from, rising by HUMAN.boost.up a step and fading by HUMAN.boost.down a step
//    (from the full boost to none in about three minutes) once the match is even. actionBases.productionStep applies it;
//  - well ahead of a human side (a struggling player), the other way: the ease without its late fade and an income
//    handicap of up to HUMAN.lead.max (35 %), both building up over a minute or more, and a level down to HUMAN.lead.min
//    (below Standard) (HUMAN.lead).
// Never in a Blight match (its difficulty is tuned separately) and never against AI-only sides (Watch AI Match).
export const HUMAN = {
  every: 10, window: 120, ahead: 90, span: 5.5, max: 4, up: .35, down: .05, dead: .08,
  boost: { from: 1.2, full: 2.2, max: .4, up: .05, down: .02 },
  // well ahead of the human side: the ease (bigger pushes, longer breathers, a surplus kept unspent) without the late fade,
  // and an income handicap of up to `max` (25 %) from `from` to `full` times the human side's power, both building up slowly
  lead: { ease: [1.25, 1.9], from: 1.25, full: 2, max: .35, low: [1.4, 2], min: .6 },
  // polishai (2026-12-28, jank list 34: "1v1 matches drag on"): the catch-up boost fades out over this window of the
  // map's late-game clock (minutes 30-45). Kept up all match, it held a beaten AI level with a human 1.3-1.7x ahead:
  // 6 of 8 strong-stand-in 1v1s that reached the 60-minute cap had the stand-in ahead and the AI on a +6-28 % boost
  late: [1800, 2700],
  // polishai (2026-12-28, jank list 35: "passive players almost always lose"): against a passive human side (none of the
  // AI side's structures hit for `quiet` s: 0 at the first, full at the second) the handicap starts sooner and goes deeper
  // (lead.from - from, lead.full - full, lead.max + max), the ease and the lower level start sooner (ease, low: shifts of
  // the two thresholds), and late in the match the beats keep holding pushes back (patient). A strike on the AI side's
  // structures ends it at once (the handicap then unwinds at boost.up a step, from the deepest in about 100 s). All of it
  // fades out with the boost over `late` (first probe: kept on, a beaten turtle was never finished, 5 of 24 capped)
  passive: { quiet: [300, 540], from: .2, full: .5, max: .15, ease: [.2, .4], low: [.25, .4], up: .1 },
};
/** A seat played by a person (or a probe's stand-in for one, actionAIProxy). */
export const humanSide = (civ) => !!civ && (!!civ.human || !!civ.aiPlan?.script?.human);
/**
 * The power of the strongest hostile team with a living human seat, or 0 (none, a Blight match, or this AI is itself a
 * probe's stand-in).
 */
export function humanRival(game, civ, pw) {
  if (game.horde || humanSide(civ)) return 0;
  const teams = new Map();
  let any = false;
  for (const c of game.civs) {
    if (!c.alive || c.horde || !game.hostile(civ.id, c.id)) continue;
    teams.set(c.team, (teams.get(c.team) || 0) + pw[c.id]);
    if (humanSide(c)) any = true;
  }
  if (!any) return 0;
  let best = 0;
  for (const c of game.civs) if (c.alive && !c.horde && humanSide(c) && game.hostile(civ.id, c.id)) best = Math.max(best, teams.get(c.team) || 0);
  return best;
}
/** The human-facing level, ease and boost (see HUMAN). `mine`: own side's power, `theirs`: the human side's. */
export function humanStep(game, a, mine, theirs, band = 1, passive = 0) {
  const fadeK = Math.max(0, Math.min(1, (HUMAN.late[1] - lateClock(game)) / (HUMAN.late[1] - HUMAN.late[0])));
  const pv = Math.max(0, Math.min(1, passive)) * fadeK, PV = HUMAN.passive;   // polishai: 0 = the old behaviour
  const gap = theirs / Math.max(1, mine);
  // the trend: ln gap over the last HUMAN.window s (a few samples, saved with the plan)
  const hist = (a.gaps ??= []);
  hist.push([Math.round(game.time), Math.round(Math.log(Math.max(.01, gap)) * 1000) / 1000]);
  while (hist.length > 2 && game.time - hist[0][0] > HUMAN.window) hist.shift();
  const [t0, g0] = hist[0], span = game.time - t0;
  const slope = span >= 30 ? (Math.log(Math.max(.01, gap)) - g0) / span : 0;   // per s
  const projected = slope > 0 ? gap * Math.exp(Math.min(.7, slope * HUMAN.ahead)) : gap;
  a.gap = Math.round(projected * 100) / 100;
  // the level: up fast behind, down gently ahead; late in a match the band still fades, but never below half
  // level with the human side the level holds (it came down as soon as the gap closed, and the human pulled away again)
  const past = projected - 1 - HUMAN.dead, lv = a.level ?? ADAPTIVE.start;
  const want = past > 0 ? Math.max(lv, ADAPTIVE.start + past * HUMAN.span * Math.max(.5, band)) : gap > 1 - HUMAN.dead ? lv :
    ADAPTIVE.start + Math.max(-1, gap - 1 + HUMAN.dead) * ADAPT.span * .6 * band;
  // far ahead (HUMAN.lead.low), the bottom of the band drops below Standard toward HUMAN.lead.min
  const lead0 = 1 / Math.max(.01, gap), low = [HUMAN.lead.low[0] - PV.low[0] * pv, HUMAN.lead.low[1] - PV.low[1] * pv];
  const bottom = ADAPTIVE.min - (ADAPTIVE.min - HUMAN.lead.min) * Math.max(0, Math.min(1, (lead0 - low[0]) / (low[1] - low[0])));
  const goal = Math.max(bottom, Math.min(HUMAN.max, want));
  a.level = Math.round((lv + Math.max(-HUMAN.down, Math.min(HUMAN.up, goal - lv))) * 1000) / 1000;
  // no easing off while the human side is level or gaining; well ahead of it, the ease builds up a step at a time and
  // does not fade late (a struggling player is pressed slowly, not overrun)
  const L = HUMAN.lead, lead = 1 / Math.max(.01, gap), clamp = (x) => Math.max(0, Math.min(1, x));
  const e0 = L.ease[0] - PV.ease[0] * pv, e1 = L.ease[1] - PV.ease[1] * pv;
  if (gap > .85 + .1 * pv || slope > 1e-4 * (1 + 4 * pv)) a.ease = 0;
  else a.ease = Math.round(Math.min((a.prevEase || 0) + .1, clamp((lead - e0) / (e1 - e0))) * 100) / 100;
  a.prevEase = a.ease;
  // the catch-up boost behind, the handicap well ahead
  // none in a match whose lobby set seat income multipliers: a handicap the players chose is not evened out
  const tuned = game.civs.some((c) => (c.income ?? 1) !== 1);
  // polishai: the boost fades late (HUMAN.late), so whoever leads by then can close the match out
  const lateK = fadeK;
  const lFrom = L.from - PV.from * pv, lFull = L.full - PV.full * pv, lMax = L.max + PV.max * pv;
  const B = HUMAN.boost, target = tuned ? 0 : B.max * clamp((projected - B.from) / (B.full - B.from)) * lateK - lMax * clamp((lead - lFrom) / (lFull - lFrom));
  const b = a.boost || 0;
  a.boost = Math.round((b + Math.max(-B.down, Math.min(B.up, target - b))) * 1000) / 1000;
}
/** polishai: whether a living human seat (other than this civ) plays on the civ's team. */
export const carried = (game, civ) => game.civs.some((c) => c.alive && c.id !== civ.id && c.team === civ.team && humanSide(c));
/**
 * polishai: how passive the human side has been (0..1, HUMAN.passive.quiet): the time since any structure of this AI's
 * side was last hit (civ.underAttackAt). Rises by at most HUMAN.passive.up a measurement, drops at once on a strike.
 */
export function passiveOf(game, civ, a) {
  let struck = 0;
  for (const c of game.civs) if (c.alive && !c.horde && c.team === civ.team && !humanSide(c)) struck = Math.max(struck, c.underAttackAt ?? 0);
  const q = HUMAN.passive.quiet, want = Math.max(0, Math.min(1, (game.time - struck - q[0]) / (q[1] - q[0])));
  const was = a.passive || 0;
  return Math.round((want <= was ? want : Math.min(want, was + HUMAN.passive.up)) * 100) / 100;
}
/**
 * polishai (jank list 35: "the catch-up boost isn't shown"): the human seats facing this AI are told when its catch-up
 * boost or its handicap starts, grows by 20 points or more (at most every SCALE_TELL.every s) and ends. The HUD shows the
 * standing figure (scaleWire).
 */
export const SCALE_TELL = { every: 180 };
function scaleNotice(game, civ, a) {
  const b = a.boost || 0, step = b >= .1 ? Math.floor(b * 10 + 1e-6) : b <= -.1 ? -Math.floor(-b * 10 + 1e-6) : 0, told = a.told || 0;
  if (step === told) return;
  const flip = Math.sign(step) !== Math.sign(told);
  if (!flip && Math.abs(step) < Math.abs(told)) { a.told = step; return; }   // shrinking: judged from here
  if (!flip && (Math.abs(step - told) < 2 || game.time - (a.toldAt ?? -1e9) < SCALE_TELL.every)) return;
  a.told = step; a.toldAt = game.time;
  const name = civ.name || 'The enemy', pct = Math.round(Math.abs(b) * 100);
  const text = step > 0 ? (told > 0 ? `${name} digs deeper into its reserves: +${pct}% income while your side leads.` : `${name} is drawing on its reserves: +${pct}% income while your side leads.`)
    : step < 0 ? `${name} is easing off while you recover: ${pct}% less income${(a.passive || 0) >= .5 ? ' while you hold back' : ''}.`
    : `${name} is back on its normal income.`;
  for (const c of game.civs) if (c.alive && c.human && game.hostile(civ.id, c.id)) {} /* quiet alerts (2026-12-29, user: "remove the alerts and information on what the AI is doing and what's being attacked"): no message */
}
/**
 * polishai: the HUD figure for a viewer (snapshot econ.aiScale): the hostile AI with the largest catch-up boost or
 * handicap, as { b: percent (negative for a handicap), n: its name }, or undefined when none is past 5 %.
 */
export function scaleWire(game, viewer) {
  let best = null;
  for (const c of game.civs) {
    const b = c.aiPlan?.adapt?.boost || 0;
    if (!c.alive || c.human || c.horde || !viewer || !game.hostile(viewer.id, c.id) || Math.abs(b) < .05) continue;
    if (!best || Math.abs(b) > Math.abs(best.b)) best = { b, n: c.name };
  }
  return best ? { b: Math.round(best.b * 100), n: best.n } : undefined;
}
/** The income factor of an AI's catch-up boost (1 when none applies). */
export const boostOf = (civ) => 1 + (civ?.aiPlan?.adapt?.boost || 0);

const standingAt = new WeakMap();
/**
 * Every 10 s: civ.siegeShield for every living civ (the defender's advantage, R10). 1 while the strongest hostile side
 * is within SHIELD.from of its own; SHIELD.min from SHIELD.full. Called from the AI planner (a match without AIs has
 * no snowballing AI side to slow down, and a PvP match keeps its plain rules).
 */
export function updateStanding(game) {
  const bucket = Math.floor(game.time / 10);
  if (standingAt.get(game) === bucket) return;
  standingAt.set(game, bucket);
  const pw = powers(game), tp = teamPowers(game, pw);
  for (const c of game.civs) {
    if (!c.alive || c.horde) { if (c.siegeShield !== undefined) c.siegeShield = 1; continue; }
    const [mine, theirs] = sides(game, c, tp);
    const lead = theirs / Math.max(1, mine);
    const clock = lateClock(game);
    const late = Math.max(0, Math.min(1, (SHIELD.fade[1] - clock) / (SHIELD.fade[1] - SHIELD.fade[0])));
    const k = Math.max(0, Math.min(1, (lead - SHIELD.from) / (SHIELD.full - SHIELD.from))) * late;
    const [l0, l1, lf] = SHIELD.late, worn = (1 + (lf - 1) * Math.max(0, Math.min(1, (clock - l0) / (l1 - l0)))) * paceSiege(game);
    c.siegeShield = Math.round((1 - (1 - SHIELD.min) * k) * worn * 1000) / 1000;
  }
  concedeStep(game, pw, tp, humanSide);
}
/** The damage factor on a civ's structures (1 when none applies). */
export const siegeShield = (civ) => (civ && civ.siegeShield > 0 ? civ.siegeShield : 1);
/** The field-defence price factor for a civ under attack (R10: cheaper defences under siege). */
export function siegeDiscount(game, civ) {
  const s = siegeShield(civ);
  return s < 1 && game.time - (civ.underAttackAt ?? -1e9) < SHIELD.siege ? s : 1;
}

// ---------------------------------------------------------------- the per-plan step
function initAdapt(game, civ) {
  return { level: ADAPTIVE.start, style: styleFor(game, civ), beat: 'build', beatAt: 0, until: 0, evalAt: 0, ratio: 1, ease: 0, pushes: 0, won: 0, lost: 0, probes: 0, endSeen: -1, hold: 0, gatherAt: 0, log: [] };
}

function setBeat(game, p, a, beat, until, why) {
  if (a.beat === beat) return;
  a.beat = beat; a.beatAt = game.time; a.until = until;
  a.log.unshift({ t: Math.round(game.time), beat, why });
  if (a.log.length > 12) a.log.pop();
  if (why) { p.notes.unshift({ time: Math.round(game.time), text: why }); if (p.notes.length > 18) p.notes.pop(); }
}

/** The army a push needs (the operation's minimum, the style's share of the army floor, more while easing off). */
export function pushSize(game, civ, floor) {
  const a = civ.aiPlan.adapt, st = styleOf(civ);
  const px = proxyOf(civ);
  if (px) return px.pushAt;
  return Math.round(Math.max(13, floor * st.push * (1 + .3 * (a?.ease || 0))));
}

/**
 * Called at the top of every plan: measures the match (every ADAPT.every s), moves the level and the ease, and moves
 * the beat on. `owned`: the AI's units (engineers of the bases excluded), `floor`: actionAI.armyFloor.
 */
export function adaptStep(game, civ, p, owned, floor) {
  const a = p.adapt ??= initAdapt(game, civ);
  updateStanding(game);
  // ---- rubber band
  if (game.time >= a.evalAt) {
    const pw = powers(game), tp = teamPowers(game, pw), [mine, theirs] = sides(game, civ, tp);
    const human = humanRival(game, civ, pw);
    a.evalAt = game.time + (human ? HUMAN.every : ADAPT.every);
    const ratio = theirs > 0 ? mine / theirs : 1;   // no rival side (a co-op Blight match): nothing to adapt to
    a.ratio = Math.round(ratio * 100) / 100;
    // R10 verify (2026-12-19): the level moves toward a target set by how far behind or ahead the side is. It used to
    // integrate (+0.12 every 20 s while behind at all), so a lasting 15 % gap pinned the trailing team at Expert and the
    // leader at Standard for good: the skill gap cancelled the lead and evenly matched 4v4s ground on past 60 minutes.
    const off = 1 - ratio, past = Math.abs(off) - ADAPT.dead;
    // 2026-12-19 late-game tempo: the band fades out over ADAPT.band (minutes 30-40 since pacing 2026-12-22), so an even late match is decided by
    // play, not held level by the trailing side's skill boost (20-match check: 2v2 remnants of 4v4s ground on past 75 min)
    const clock = lateClock(game);   // aimatch: the map's late-game clock (mapPace)
    const band = Math.max(0, Math.min(1, (ADAPT.band[1] - clock) / (ADAPT.band[1] - ADAPT.band[0])));
    const want = past <= 0 ? ADAPTIVE.start : ADAPTIVE.start + Math.sign(off) * past * ADAPT.span * (off < 0 ? .6 : 1) * band;
    const lv = a.level ?? ADAPTIVE.start, goal = Math.max(ADAPTIVE.min, Math.min(ADAPTIVE.max, want));
    if (human) a.level = lv;   // fb/aiplay: humanStep moves it instead
    else a.level = Math.round((lv + Math.max(-ADAPT.step, Math.min(ADAPT.step, goal - lv))) * 1000) / 1000;
    const fade = Math.max(0, Math.min(1, (ADAPT.fade[1] - clock) / (ADAPT.fade[1] - ADAPT.fade[0])));
    a.ease = Math.round(Math.max(0, Math.min(1, (ratio - ADAPT.lead[0]) / (ADAPT.lead[1] - ADAPT.lead[0]))) * fade * 100) / 100;
    // fb/aiplay: against a human side the level, the ease and the catch-up boost follow that side (humanStep)
    // polishai (2026-12-28): with how passive the human side has been (passiveOf), and the human side told when the boost
    // or the handicap starts, grows or ends (scaleNotice)
    if (human) { a.passive = passiveOf(game, civ, a); humanStep(game, a, mine, human, band, a.passive); }
    else if (a.boost) a.boost = Math.max(0, Math.round((a.boost - HUMAN.boost.down) * 1000) / 1000);
    // polishai: an AI on a human's team never eases off or drops below the start of the band for being ahead: the lead
    // was its human teammate's (match 96d292: the human's AI ally eased off behind the human's army and was overrun)
    if (!human && carried(game, civ)) { a.ease = 0; a.level = Math.max(a.level, ADAPTIVE.start); }
    const px = proxyOf(civ);
    if (px) { a.level = px.level; a.ease = 0; a.boost = 0; }   // a stand-in plays at its own fixed level and never eases off
    else if (human) scaleNotice(game, civ, a);
  }
  // ---- beats
  const st = styleOf(civ), now = p.state, end = p.pushEnd;
  const attacking = (s) => s === 'Attacking' || s === 'Final Assault';
  if (end && end.at > (a.endSeen ?? -1)) {
    a.endSeen = end.at;
    // a push ended (actionAI.objective records the first state after it): it took its objective (consolidate there),
    // or it was beaten off / ran out of steam (breather). A recall to defend home is not an end: the operation resumes.
    if (end.to === 'Consolidating') {
      a.won++;
      a.hold = end.target;
      // late (actionAIWaves.tempo): a shorter hold, so the next wave follows before the defender recovers
      setBeat(game, p, a, 'consolidate', game.time + st.consolidate * (1 - .5 * tempo(game)), 'Consolidating the new front: digging in.');
      return a;
    }
    if (end.to !== 'Defending') {
      a.lost++;
      setBeat(game, p, a, 'breather', game.time + breather(game, civ, a, st) * 1.2, 'Pulling back to regroup before the next push.');
      return a;
    }
  }
  if (attacking(now) && a.beat !== 'push') { setBeat(game, p, a, 'push', 0, ''); return a; }   // a counter-push or a resumed operation
  if (a.beat === 'consolidate' && game.time >= a.until) setBeat(game, p, a, 'breather', game.time + breather(game, civ, a, st), 'Taking a breather to rebuild.');
  else if (a.beat === 'breather' && game.time >= a.until) setBeat(game, p, a, 'build', 0, '');
  else if (a.beat === 'build') {
    const ready = game.time >= opening(game, civ, st) && owned.length >= pushSize(game, civ, floor);
    // behaviour pass (2026-12-19): not straight after the last probe; its units, just turned for home, were sent back out
    // 6 s later (a 60-tile march out, back and out again)
    const probeDue = a.probes < st.probes * (a.pushes + 1) && game.time >= opening(game, civ, st) - 150 && owned.length >= Math.max(10, pushSize(game, civ, floor) * .6) &&
      game.time >= (p.probeEnd ?? -1e9) + 90;
    // late (actionAIWaves): a teammate's push that just started is joined by an AI with most of a push ready
    const joining = !ready && game.time >= opening(game, civ, st) && owned.length >= pushSize(game, civ, floor) * WAVES.ready && teamPushing(game, civ);
    if (probeDue && !p.probe && !joining) setBeat(game, p, a, 'probe', game.time + 75, 'Probing the enemy lines.');
    else if (ready) { a.pushes++; setBeat(game, p, a, 'push', 0, 'Massing for a combined-arms push.'); }
    else if (joining) { a.pushes++; setBeat(game, p, a, 'push', 0, `Joining ${joining.name}'s offensive.`); }
  } else if (a.beat === 'breather' && game.time >= a.beatAt + 20 && owned.length >= pushSize(game, civ, floor) * WAVES.ready && teamPushing(game, civ)) {
    a.pushes++; setBeat(game, p, a, 'push', 0, 'Cutting the breather short to join the team offensive.');
  } else if (a.beat === 'probe' && !p.probe && game.time >= a.beatAt + 4) setBeat(game, p, a, 'build', 0, '');
  return a;
}

/** The earliest push of the match: the style's opening (R10: first pushes at 8-11 minutes). */
export function opening(game, civ, st = styleOf(civ)) { return proxyOf(civ)?.opening ?? st.opening; }

function breather(game, civ, a, st) {
  const px = proxyOf(civ);
  if (px) return px.breather;
  const [lo, hi] = st.breather;
  return (lo + (hash(Number(game.seed) || 0, civ.id * 31 + a.pushes) % 1000) / 1000 * (hi - lo)) * (1 + .8 * (a.ease || 0)) * (1 - .6 * tempo(game));   // late: shorter breathers between waves (actionAIWaves)
}

/** polishai: easing off against a passive human side (HUMAN.passive): late in the match the beats still hold pushes back. */
export const patient = (game, civ) => { const a = civ.aiPlan?.adapt; return !!a && (a.passive || 0) >= .5 && (a.ease || 0) >= .3 && lateClock(game) < HUMAN.late[1]; };
/** Whether the beat allows the AI to launch a new attack now (defence, counter-pushes and expansion are never held). */
export function pushAllowed(civ) {
  const a = civ.aiPlan?.adapt;
  return !a || a.beat === 'push';
}

// ---------------------------------------------------------------- probes
/**
 * A probe: 3-5 fast units (armoured cars, scout buggies, else rifle squads) attack-move to the edge of an enemy base or
 * the nearest hostile outpost, look and shoot, and come home after ~70 s or when they lose half their strength. What
 * they see feeds the enemy-strength memory the push is judged against. The units are out of other drafts meanwhile.
 */
export function runProbe(game, civ, p, owned, enemy, home, target, moveGroup) {
  const a = p.adapt;
  if (!a) return;
  const byId = new Map(owned.map((u) => [u.id, u]));
  if (p.probe) {
    const pr = p.probe, units = pr.ids.map((id) => byId.get(id)).filter(Boolean);
    const strength = units.reduce((n, u) => n + ACTION_UNITS[u.type].atk * (u.hp / u.maxHp), 0);
    pr.ids = units.map((u) => u.id);
    if (!units.length || game.time >= pr.until || strength < pr.start * .5) {
      if (units.length) moveGroup(game, units, home, { mode: 'move', urgent: true });
      p.probe = null; p.probeEnd = game.time;
      return;
    }
    if (game.time >= (pr.orderAt || 0)) {
      pr.orderAt = game.time + 12;
      const idle = units.filter((u) => !u.goal && !u.attack);
      if (idle.length) moveGroup(game, idle, pr.point, { mode: 'assault' });
    }
    return;
  }
  if (a.beat !== 'probe') return;
  if (!target || a.probeAt === a.beatAt) { a.probes += target ? 0 : 1; return; }   // nothing known to probe: skip it
  a.probeAt = a.beatAt;
  const busy = new Set([...(p.troops || []), ...((p.pickets || []).map((k) => k.unit)), ...(p.wounded || []), p.scoutId]);
  const free = owned.filter((u) => !busy.has(u.id) && !ACTION_UNITS[u.type].air && ACTION_UNITS[u.type].atk > 0 && ACTION_UNITS[u.type].cat !== 'artillery' && !u.inside && u.hp > u.maxHp * .7);
  const fast = free.filter((u) => u.type === 'technical' || u.type === 'armored_car' || u.type === 'scout_buggy' || u.type === 'mech_infantry');   // 2026-12-19: technicals lead the probes
  const foot = free.filter((u) => u.type === 'rifle_squad' || u.type === 'special_forces');
  const group = [...fast, ...foot].slice(0, 5);
  if (group.length < 3) { a.probes++; return; }   // nobody to spare: skip this probe
  const point = game.lerpPoint(home, target, Math.max(.5, 1 - 7 / Math.max(8, distance(home, target))));
  p.probe = { ids: group.map((u) => u.id), point: { x: point.x, z: point.z }, until: game.time + 70, start: group.reduce((n, u) => n + ACTION_UNITS[u.type].atk, 0), orderAt: game.time + 12 };
  a.probes++;
  moveGroup(game, group, point, { mode: 'assault' });
}
/** Unit ids a probe holds (kept out of operations and expansions). */
// aimatch (2026-12-22): and the raider's raid party between pushes (actionAIStyles.raidParty)
// ffapace (2026-12-23, lateFronts.js): and a second front's troops
// fb/aiplay (2026-12-25): and the opening's outpost grabs (actionAIEconomy.grabOutposts)
export const probeIds = (p) => [...(p.probe ? p.probe.ids : []), ...(p.party ? p.party.ids : []), ...(p.front ? p.front.ids : []), ...(p.grab ? p.grab.flatMap((g) => g.ids) : [])];

/** A short summary for diagnostics and the spectator inspector. */
export function adaptReport(civ) {
  const a = civ.aiPlan?.adapt;
  if (!a) return null;
  return { level: Math.round(aiLevel(civ) * 100) / 100, style: STYLES[a.style]?.name || a.style, beat: a.beat, ratio: a.ratio, ease: a.ease, pushes: a.pushes, won: a.won, lost: a.lost,
    raids: a.raids || 0, counters: a.counters || 0 };
}
export const _test = { hash, BEATS, scaleNotice };
