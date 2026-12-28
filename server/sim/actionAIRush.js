// The AI's answer to an early armoured push (aimatch, 2026-12-22, fun and visuals plan round 4). A tank column that
// arrived at minutes 8-10 still beat the Adaptive AI on 2 of 8 seeds (tools/ai-comp-probe.mjs tanks): the AI first saw
// the tanks when its own push walked into them at minute 12, its composition answer (actionAIComposition) then lagged
// another minute or two behind the belief, and its army was spent in the open.
//
//  1. Watch (rushWatch, from actionAI.scout): from minute 5 to 21 the scout looks at the nearest enemy base's outskirts
//     every RUSH.watchEvery s (WATCH.off short of it, never into it), so what is massing there enters the picture.
//  2. Alert (rushStep, every plan): armour (tanks, exo suits, carriers, autonomous tanks) holding RUSH.share of the
//     enemy units in the picture and worth RUSH.value raises p.rush for RUSH.hold s (refreshed while it lasts) inside
//     RUSH.window. Raw picture, not the lagged belief: a column seen is answered at once. An ordinary combined-arms
//     enemy (about a third armour) never raises it.
//  3. Answer while the alert stands and the AI's anti-tank value is short of RUSH.need x the armour seen:
//     - production: Anti-Armor Squads and Field Guns to the front of the build list (rushAnswer), the Heavy Weapons
//       Works brought forward (rushGuns);
//     - works: the approach to the base nearest the column counts as an attack axis (actionAIWorks.braceAxis: Anti-Armor
//       Emplacements and a fire line on it);
//     - posture: no new push (rushHolds), an Attacking operation (not a Final Assault) is called off and the army falls
//       back to a line in front of its defences (rushStage), so it fights the column with its works, not in the open.
//  4. Counter (rushStep): once most of the armour that came near its bases is dead, the alert ends as repelled and the
//     AI counter-attacks while the attacker regroups (actionAI's counter-push, open to every level for RUSH.counter s).
//
// Deterministic (no randomness), plain data in p.rush (saved with the plan), one pass over the picture per plan.
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance } from './actionNavigation.js';
import { unitValue } from './actionAIComposition.js';

export const RUSH = {
  window: [300, 1260],     // s: the alert can be raised in this part of the match (the early game; later the composition answer copes)
  value: 900,              // value of armour seen (materials + 2 x energy: two tanks are 990) that can raise it
  share: .5,               // armour's share of the enemy units in the picture that raises it
  hold: 150,               // s the alert stands after the last sighting that kept it up
  need: .8,                // own anti-tank value wanted per value of armour seen
  repelled: .35,           // the alert ends as repelled when the armour seen falls under this share of its peak
  counter: 60,             // s a repelled rush opens the counter-attack for
  watch: [360, 1260],      // s: the scout watches the nearest enemy base in this window
  watchEvery: 140,         // s between watches
  stage: 4.5,              // the fall-back line: this far out from the threatened base toward the column
  near: 34,                // a column seen within this of a base falls the army back
  // polishai (2026-12-28, jank list 35: "an early tank rush still wins some 1v1s"). Traced on mirefen_gap seed 3 against
  // the strong stand-in (won at 17.8 min): two tanks of the column died at a base at minute 10, the alert ended as
  // "repelled" while eight tanks and nine anti-tank squads stood intact, the counter-attack went in as a Final Assault
  // (a rival with one known base) at 21 units against 31, was only broken off at 2.4x and lost the AI its army.
  spent: 2,                // the alert ends as repelled only when at most this many of the column's armour is still in sight
  counterOdds: 1.25,       // the counter-attack while a column is massed in the picture: own force over the strongest seen
  finalFrom: 1080,         // s: before this, an attack on a rival with one known base is an Attacking push, not a Final Assault
};
export const ARMOUR = ['tank', 'exo_infantry', 'mech_infantry', 'autonomous_tank'];
const AT = { anti_armor: 1, field_gun: 1, autonomous_tank: .6, tank: .5 };

/** Value of armour and of all units per hostile owner in the picture (p.comp.foes, the decaying peak of what was seen). */
export function armourSeen(p) {
  let armour = 0, all = 0, owner = -1, most = 0;
  for (const [o, m] of Object.entries(p.comp?.foes || {})) {
    let a = 0;
    for (const [t, v] of Object.entries(m)) {
      if (t === 'defence' || !ACTION_UNITS[t] || ACTION_UNITS[t].air) continue;
      all += v;
      if (ARMOUR.includes(t)) a += v;
    }
    armour += a;
    if (a > most) { most = a; owner = Number(o); }
  }
  return { armour, all, share: all ? armour / all : 0, owner };
}

/** The AI's anti-tank value (units that beat armour, weighted). */
export function antiTankValue(own) {
  let v = 0;
  for (const u of own) if (AT[u.type]) v += unitValue(u.type) * AT[u.type];
  return v;
}

/** Whether the alert stands (and the anti-tank answer is still short). */
export const rushOn = (game, p) => !!p.rush && game.time < p.rush.until;
export const rushShort = (game, p, own) => rushOn(game, p) && antiTankValue(own) < p.rush.peak * RUSH.need;

/**
 * Every plan: raise, hold or end the alert. Returns p.rush (or null). bases: the AI's bases (main first); enemy: the
 * hostile units it sees now; brace(site, toward): actionAIWorks.braceAxis; note(text): the plan notes.
 */
export function rushStep(game, civ, p, own, bases, enemy, brace, note) {
  // (not the probe's scripted side, tools/ai-comp-probe.mjs: its push must not be held back by the AI's own armour)
  if (game.horde || p.script) return null;
  const r = p.rush;
  const seen = armourSeen(p);
  const inWindow = game.time >= RUSH.window[0] && game.time <= RUSH.window[1];
  const massed = seen.armour >= RUSH.value && seen.share >= RUSH.share;
  if (r && game.time < r.until) {
    r.peak = Math.max(r.peak, seen.armour);
    if (massed) r.until = Math.max(r.until, game.time + RUSH.hold);
    // the column broke on the defences: most of the armour the AI saw of it near its bases is dead (it watched it die)
    const dead = r.ids.filter((id) => !game.units.has(id)).length;
    // polishai: and the rest of the column is no longer in sight (RUSH.spent): a few tanks lost at a base are not the push
    const left = enemy.reduce((n, u) => n + (u.owner === r.owner && ARMOUR.includes(u.type) ? 1 : 0), 0);
    if (r.fought && dead >= Math.max(2, r.ids.length * (1 - RUSH.repelled)) && left <= RUSH.spent) {
      r.until = game.time; r.repelled = true;
      p.repelledAt = game.time; p.rushCounterUntil = game.time + RUSH.counter;
      p.rushRepelled = (p.rushRepelled || 0) + 1;
      note('The armoured push is spent: counter-attacking.');
      return null;
    }
  } else if (massed && inWindow) {
    p.rush = { at: game.time, until: game.time + RUSH.hold, peak: seen.armour, owner: seen.owner, repelled: false, fought: false, ids: [] };
    p.rushes = (p.rushes || 0) + 1;
    note('Enemy armour massing: anti-tank squads and guns first, digging in on the approach.');
  } else return null;
  const rush = p.rush;
  // where the column is: the nearest visible armour of that owner to any base, else the nearest base toward its home
  const column = enemy.filter((u) => u.owner === rush.owner && ARMOUR.includes(u.type));
  let site = null, toward = null, best = Infinity;
  for (const s of bases) for (const u of column) { const d = distance(s, u); if (d < best) { best = d; site = s; toward = u; } }
  if (!site) {
    const capital = game.sites[rush.owner];
    if (capital) for (const s of bases) { const d = distance(s, capital); if (d < best) { best = d; site = s; toward = capital; } }
  }
  // the armour of the column seen near the AI's bases (what a repelled push is judged by)
  for (const u of column) if (rush.ids.length < 40 && !rush.ids.includes(u.id) && bases.some((s) => distance(s, u) < 12)) { rush.ids.push(u.id); rush.fought = true; }
  if (site && toward) {
    rush.site = site.id; rush.near = column.length > 0 && best < RUSH.near;
    rush.toward = { x: toward.x, z: toward.z };
    if (game.time >= (rush.bracedAt ?? -1e9) + 20) { rush.bracedAt = game.time; brace(site, toward); }
  }
  return rush;
}

/** Anti-tank types to put first in the build list while the answer is short (trainable: a type the AI can train now). */
export function rushAnswer(game, p, own, trainable) {
  if (!rushShort(game, p, own)) return [];
  return ['anti_armor', 'field_gun'].filter((t) => trainable(t));
}
/**
 * polishai: the force a counter-attack needs over the strongest enemy force seen recently (actionAI counterPush): .9
 * normally, RUSH.counterOdds while an armour mass stands in the picture in the early window (a column that lost a few
 * tanks at a base is still there to meet the counter-attack in the open).
 */
export function counterBar(game, p) {
  if (game.horde || p.script || game.time > RUSH.window[1]) return .9;
  const seen = armourSeen(p);
  return seen.armour >= RUSH.value && seen.share >= RUSH.share ? RUSH.counterOdds : .9;
}
/** Whether to bring the Heavy Weapons Works (field guns) forward. */
export const rushGuns = (game, p) => rushOn(game, p);
/** Whether the alert holds new pushes back (the answer is short). */
export const rushHolds = (game, p, own) => rushShort(game, p, own);

/**
 * The fall-back line while a column is near and the answer short: a point RUSH.stage out from the threatened base
 * toward the column, or null.
 */
export function rushStage(game, p, own) {
  const r = p.rush;
  if (!rushShort(game, p, own) || !r.near || !r.toward) return null;
  const site = game.siteById.get(r.site);
  if (!site) return null;
  const d = Math.max(.1, distance(site, r.toward));
  return game.lerpPoint(site, r.toward, Math.min(.6, RUSH.stage / d));
}

/** The scout buggy's watch point short of the nearest enemy base (from actionAI.scout), when a watch is due, or null. */
export const WATCH = { off: 9 };
export function rushWatch(game, civ, p, scout, home) {
  if (game.horde || p.script || game.time < RUSH.watch[0] || game.time > RUSH.watch[1] || game.time < (p.watchAt ?? -1e9)) return null;
  if (!scout || ACTION_UNITS[scout.type].air || scout.type !== 'scout_buggy') return null;
  let target = null, best = Infinity;
  for (const s of civ.siteIntel.values()) if (s.hq && game.hostile(civ.id, s.owner) && !game.civs[s.owner]?.horde) { const d = distance(home, s); if (d < best) { best = d; target = s; } }
  for (const c of game.civs) {
    const cap = game.sites[c.id];
    if (!c.alive || c.horde || !cap || !game.hostile(civ.id, c.id) || civ.siteIntel.has(cap.id)) continue;
    const d = distance(home, cap);
    if (d < best) { best = d; target = cap; }
  }
  if (!target) return null;
  p.watchAt = game.time + RUSH.watchEvery;
  p.watches = (p.watches || 0) + 1;
  const d = Math.max(.1, distance(home, target));
  return game.lerpPoint(target, home, Math.min(.9, WATCH.off / d));
}
