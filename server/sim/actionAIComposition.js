// The AI's answer to the enemy's army composition (aicomp, 2026-12-21; user: "Have the AI dynamically respond to your
// army composition"). One data-driven response replaces the hand-written counter rules of actionAI.buildArmy.
//
//  1. The picture (updatePicture, every COMP.every s from the plan): per hostile side, the value of each unit type the AI
//     has actually seen (visible this pass; no map hacks), remembered as a decaying peak (half-life COMP.half), plus the
//     static defences it has scouted (actionAIOps.knownDefences). From it, a belief of the enemy mix (shares of value)
//     that moves toward what it sees with a time constant (COMP.tau) that shortens with skill.counter: a player who
//     switches composition gets a window before the AI catches on, and an AI the rubber band has pushed up (behind)
//     catches on faster.
//  2. The counter table (counterTable.js: the cost-equal duel matrix of tools/counter-matrix.mjs, the current balance)
//     gives every pair of unit types an edge (-1..1). Against the believed mix each of the AI's own types scores its
//     mean edge, less its mean edge against a reference army (the AI's own baseline composition for the era), so an
//     ordinary combined-arms enemy changes nothing and only the departures from it count.
//  3. weights(): a production multiplier per own type (exp of gain x strength x that score, clamped), which
//     actionAI.compositionPick applies to its roles' shares and to the types within each role (both directions: more of
//     what beats the mix, less of what the mix beats). Role shares keep a floor (combined arms) and line infantry a
//     minimum share (capture). Strength = skill.counter x confidence (how much it has seen).
//  4. answers(): the urgent part. For each threat class holding a real share of the picture, the value of the AI's own
//     units that beat it against the value seen; short, the best answers it can train go to the front of the build
//     list (never past COMP.cap of the army each).
//  5. The same picture feeds the air arm (aircraft and AA seen: AA vehicles, fighter jets, the airfield's mix through
//     airTilt) and the upgrade choices (actionAIUpgrades: pictureCounts).
//  6. A new main threat is noted in the plan (spectators) and told, once in a while, to a human side that fields it,
//     through the AI's existing player notices ("... is shifting to anti-armour").
//
// Deterministic (no randomness; ordered scans), saved with the plan (p.comp: plain numbers keyed by owner and type),
// cheap (one pass over the visible enemies every few seconds; the weights are cached per update).
import { ACTION_UNITS } from './actionDefinitions.js';
import { WEAPONS, UNIT_WEAPON } from './weapons.js';
import { AIR_WING } from './actionAIAir.js';
import { COUNTER_UNITS, COUNTER_WIN } from './counterTable.js';

export const COMP = {
  every: 4,           // s between picture updates
  half: 180,          // s: half-life of a remembered sighting
  tau: [130, 35],     // s: the belief's time constant at skill.counter 0 and 1 (Adaptive band .35-.85: ~95-50 s)
  gain: 2.4,          // weight change per unit of score at full strength (a multiplier of exp(gain x strength x score))
  min: .3, max: 2.8,  // multiplier clamp
  drop: .5,           // a type whose multiplier falls under this leaves its role's list while the role has another
  massed: .45,        // a threat class holding this share of the believed mix is "massed"
  hard: -.6,          // against a massed mix, a type whose mean edge is this low or lower is cut below `drop`
  hardShare: .6,      // against any mix, a direct-fire type this much of the mix beats outright is cut too (weights)
  floor: .45,         // a role never falls below this share of its baseline share
  roleMax: 2.2,       // nor above this multiple of it
  lineMin: .16,       // line infantry keeps at least this share of the ground army (captures)
  confident: 1400,    // value seen for full confidence
  notice: [.24, .12], // share of the picture a threat class needs to be answered, at skill.counter 0 and 1
  need: [.45, .95],   // value of own answers wanted per value of the threat seen, at skill.counter 0 and 1
  cap: .3,            // an answer type is not pushed past this share of the army's units
  tell: 300,          // s between notices to one player
  defence: 60,        // value a scouted defence counts for
  defenceMax: .25,    // scouted defences count for at most this share of the value of the units seen
};

const IDX = Object.fromEntries(COUNTER_UNITS.map((t, i) => [t, i]));
export const DEFENCE = 'defence';
/** A unit's value in the counter table's terms (materials + 2 x energy; a batch item, the one-way drones, per airframe). */
export const unitValue = (t) => { const d = ACTION_UNITS[t], c = d?.cost || {}; return ((c.materials || 0) + 2 * (c.energy || 0)) / (d?.batch || 1); };
const lerp = (a, k) => a[0] + (a[1] - a[0]) * Math.max(0, Math.min(1, k));
const round = (x, d = 1000) => Math.round(x * d) / d;

/**
 * The edge of type a over type b (-1..1) from both cells of the table (a's score against b and b's against a, which
 * differ by seed noise). Against scouted defences, derived from the weapon: indirect fire (mortars, howitzers, rockets,
 * bombs) cracks them; infantry walking into their guns does badly.
 */
export function edge(a, b) {
  if (b === DEFENCE) {
    const w = WEAPONS[UNIT_WEAPON[a]];
    return !w ? 0 : w.arc ? .7 : ACTION_UNITS[a]?.move === 'infantry' ? -.3 : 0;
  }
  const i = IDX[a], j = IDX[b];
  if (i == null || j == null) return 0;
  return (COUNTER_WIN[i][j] - COUNTER_WIN[j][i]) / 100;
}

/** Threat classes: how the picture is read out (answers, notices). */
export const THREATS = {
  infantry: { name: 'infantry', types: ['rifle_squad', 'militia', 'special_forces'] },
  antitank: { name: 'anti-tank weapons', types: ['anti_armor', 'field_gun'] },
  armour: { name: 'armour', types: ['tank', 'exo_infantry', 'mech_infantry'] },
  robots: { name: 'autonomous tanks', types: ['autonomous_tank'] },
  light: { name: 'light vehicles', types: ['technical', 'scout_buggy', 'armored_car'] },
  artillery: { name: 'artillery', types: ['mortar_team', 'sp_artillery', 'missile_battery'] },
  helicopters: { name: 'helicopters', types: ['helicopter'] },
  strike: { name: 'strike aircraft', types: ['fighter', 'bomber', 'jet_fighter'] },
  drones: { name: 'drones', types: ['oneway_drone'] },
  aa: { name: 'air defences', types: ['air_defense'] },
  defences: { name: 'fortifications', types: [DEFENCE] },
};
const CLASS_KEYS = Object.keys(THREATS);
// what the answers may push (the air arm, the scout, militia and the headquarters' raiders have their own rules; AA
// vehicles have one too, by aircraft count, and the answers add to it by value)
const ANSWER_TYPES = COUNTER_UNITS.filter((t) => !ACTION_UNITS[t].air && !['scout_buggy', 'militia', 'technical'].includes(t));

/**
 * Target ground-army composition by era (shares of the ground army). Indirect fire (mortars, SP artillery, missile
 * batteries) is kept to about a tenth: some, never a mortar carpet. Each role lists its unit types with weights (and a
 * tier where it differs from the unit's); the role and type furthest below target is trained next (actionAI.compositionPick).
 */
export const ROLES = [
  { role: 'line', share: [.56, .32, .26], types: [['rifle_squad', 1], ['special_forces', .12, 2]] },
  { role: 'antitank', share: [.22, .14, .12], types: [['anti_armor', 1]] },
  { role: 'indirect', share: [.1, .1, .1], types: [['mortar_team', 1], ['sp_artillery', 1, 2], ['missile_battery', .5, 3]] },
  { role: 'armour', share: [.12, .44, .52], types: [['armored_car', .5], ['tank', 1.6, 2], ['mech_infantry', .7, 2], ['exo_infantry', .8, 2], ['field_gun', .35, 2], ['autonomous_tank', 1, 3]] },
];
const tierOf = (t, tier) => tier || ACTION_UNITS[t].tier;

// The reference army per era (value shares): what an ordinary AI enemy fields, so that facing one moves nothing and only
// the departures from it count. Tier I: the AI's baseline ground mix (ROLES). From Tier II: what Adaptive AIs actually
// fielded (FIELDED; the target shares are not what gets built: tanks are dear, field guns and carriers cheap), restricted
// to the tier's units.
// FIELDED: value of the units Adaptive AIs built in six iron_front 4v4s (seeds 1-6, before aicomp; tools/action-balance.mjs
// byType, built x unitValue). Refresh it when the AI's production changes a lot.
export const FIELDED = { mech_infantry: .142, field_gun: .135, tank: .103, anti_armor: .101, exo_infantry: .088, rifle_squad: .086,
  air_defense: .069, mortar_team: .059, oneway_drone: .037, armored_car: .031, helicopter: .026, scout_buggy: .022, jet_fighter: .022,
  sp_artillery: .021, militia: .018, technical: .018, special_forces: .010, missile_battery: .005, fighter: .005, autonomous_tank: .002 };
export const REFERENCE = [0, 1, 2].map((era) => {
  const highest = era + 1, mix = {};
  let sum = 0;
  if (era) {
    for (const [t, v] of Object.entries(FIELDED)) if (ACTION_UNITS[t].tier <= highest) { mix[t] = v; sum += v; }
  } else {
    for (const r of ROLES) {
      const types = r.types.filter(([t, , tier]) => tierOf(t, tier) <= highest);
      const w = types.reduce((n, [, x]) => n + x, 0);
      for (const [t, x] of types) { const v = r.share[era] * x / w * unitValue(t); mix[t] = (mix[t] || 0) + v; sum += v; }
    }
  }
  for (const t of Object.keys(mix)) mix[t] /= sum;
  return mix;
});

const meanEdge = (t, mix) => { let s = 0; for (const e in mix) s += mix[e] * edge(t, e); return s; };

/**
 * Update the picture (call once per plan; it works every COMP.every s). enemy: the hostile units visible now;
 * defences: the scouted static defences (actionAIOps.knownDefences), or null. k: skill.counter.
 */
export function updatePicture(game, p, enemy, defences, k) {
  const c = p.comp ??= { at: -1e9, foes: {}, mix: {}, seen: 0, lead: null, told: {} };
  const dt = game.time - c.at;
  if (dt < COMP.every) return c;
  c.at = game.time;
  const decay = .5 ** (Math.min(dt, 900) / COMP.half);
  const now = {};
  for (const u of enemy) {
    if (IDX[u.type] == null || !(u.hp > 0)) continue;
    const o = now[u.owner] ??= {};
    o[u.type] = (o[u.type] || 0) + unitValue(u.type);
  }
  for (const d of defences || []) if (d.owner != null && d.owner >= 0) { const o = now[d.owner] ??= {}; o[DEFENCE] = (o[DEFENCE] || 0) + COMP.defence; }
  const foes = c.foes;
  for (const o of Object.keys(now)) foes[o] ??= {};
  const obs = {};
  let sum = 0;
  for (const o of Object.keys(foes)) {
    const m = foes[o], n = now[o] || {};
    if (game.civs[o] && !game.civs[o].alive) { delete foes[o]; continue; }
    for (const t of Object.keys(n)) m[t] ??= 0;
    for (const t of Object.keys(m)) {
      const v = Math.max(n[t] || 0, m[t] * decay);
      if (v < 30) { delete m[t]; continue; }
      m[t] = Math.round(v);
      if (t !== DEFENCE) { obs[t] = (obs[t] || 0) + m[t]; sum += m[t]; }
    }
    if (!Object.keys(m).length) delete foes[o];
  }
  // scouted defences count for at most COMP.defenceMax of the units seen (a dug-in side is still mostly its army)
  let def = 0;
  for (const o of Object.keys(foes)) def += foes[o][DEFENCE] || 0;
  def = Math.min(def, sum * COMP.defenceMax);
  if (def > 0) { obs[DEFENCE] = def; sum += def; }
  c.seen = Math.round(sum);
  // the belief follows what is seen with a lag (the first sighting is not taken at face value either)
  const a = 1 - Math.exp(-Math.min(dt, COMP.every * 2) / lerp(COMP.tau, k));
  for (const t of Object.keys(obs)) c.mix[t] ??= 0;
  for (const t of Object.keys(c.mix)) {
    const v = c.mix[t] + ((sum ? (obs[t] || 0) / sum : 0) - c.mix[t]) * a;
    if (v < .004) delete c.mix[t]; else c.mix[t] = round(v);
  }
  return c;
}

/** The believed mix, normalised, without the shares too small for this skill to pick out. */
function believed(c, k) {
  const cut = lerp(COMP.notice, k) * .25;
  let sum = 0;
  const mix = {};
  for (const t of Object.keys(c.mix)) if (c.mix[t] >= cut) { mix[t] = c.mix[t]; sum += c.mix[t]; }
  if (!sum) return null;
  for (const t of Object.keys(mix)) mix[t] /= sum;
  return mix;
}

const memo = new WeakMap();
/**
 * Production multipliers per own unit type (COUNTER_UNITS; others read 1), or null when the AI has seen too little or
 * plays without counters. highest: the AI's tier (1-3). Cached per picture update.
 */
export function weights(p, k, highest) {
  const c = p.comp;
  if (!c || !(k > 0)) return null;
  const era = Math.max(0, Math.min(2, highest - 1)), key = c.at + '|' + era + '|' + k;
  const hit = memo.get(c);
  if (hit && hit.key === key) return hit.w;
  const strength = k * Math.min(1, c.seen / COMP.confident), mix = strength >= .05 ? believed(c, k) : null;
  let w = null;
  if (mix) {
    w = {};
    const ref = REFERENCE[era];
    // A type the mix hard-counters is cut below COMP.drop, so it leaves its role, even where it is no worse off than
    // against the usual enemy: against a massed mix (one threat class holding COMP.massed of it), any type that loses to
    // most of what it sees (mean edge <= COMP.hard); against any mix, a direct-fire ground type that most of the mix
    // beats outright (COMP.hardShare of it with edge <= -.75) and that is behind on balance (the armoured car into
    // anti-tank weapons; round 3's "no armoured cars" rule, generalised). Rifle squads stay (captures); indirect fire is
    // spared the second test (it stands off: the open-ground duels understate it), the air arm too (its own budget).
    let top = 0;
    for (const key of CLASS_KEYS) { let s = 0; for (const t of THREATS[key].types) s += mix[t] || 0; top = Math.max(top, s); }
    const massed = top >= COMP.massed;
    for (const t of COUNTER_UNITS) {
      const abs = meanEdge(t, mix);
      let m = Math.max(COMP.min, Math.min(COMP.max, Math.exp(COMP.gain * strength * (abs - meanEdge(t, ref)))));
      let hard = 0;
      for (const e in mix) if (edge(t, e) <= -.75) hard += mix[e];
      const direct = !ACTION_UNITS[t].air && !WEAPONS[UNIT_WEAPON[t]]?.arc;
      if (t !== 'rifle_squad' && (massed && abs <= COMP.hard || direct && strength >= .15 && hard >= COMP.hardShare && abs <= -.2)) m = Math.min(m, COMP.drop * .9);
      w[t] = round(m, 100);
    }
  }
  memo.set(c, { key, w });
  return w;
}

/** The share of the believed mix in each threat class (cached with weights' inputs; small). */
function classShares(c, k) {
  const mix = believed(c, k), out = {};
  if (!mix) return out;
  for (const key of CLASS_KEYS) {
    let s = 0;
    for (const t of THREATS[key].types) s += mix[t] || 0;
    if (s > 0) out[key] = s;
  }
  return out;
}

/**
 * The urgent answers: per threat class that holds a real share of the picture, the value of own units that beat it
 * against what was seen of it; short, the best types the AI can train for it. own: the AI's units; can(type): whether
 * a facility can train it now. Returns [{ threat, types, short, share }], the biggest gap (short x share) first (short:
 * 0..1 of the value wanted; share: of the believed mix).
 */
export function answers(p, k, own, can) {
  const c = p.comp;
  if (!c || !(k > 0) || c.seen < 200) return [];
  const shares = classShares(c, k), notice = lerp(COMP.notice, k), need = lerp(COMP.need, k);
  const byType = {};
  for (const u of own) if (IDX[u.type] != null) byType[u.type] = (byType[u.type] || 0) + 1;
  const out = [];
  for (const key of CLASS_KEYS) {
    const share = shares[key] || 0;
    if (share < notice) continue;
    const types = THREATS[key].types, mix = {};
    let tw = 0;
    for (const t of types) tw += c.mix[t] || 0;
    if (!tw) continue;
    for (const t of types) if (c.mix[t]) mix[t] = c.mix[t] / tw;
    const vs = (t) => meanEdge(t, mix);
    let have = 0;
    for (const t of Object.keys(byType)) { const e = vs(t); if (e > 0) have += byType[t] * unitValue(t) * e; }
    const want = c.seen * share * need;
    if (have >= want) continue;
    const n = own.length || 1;
    const picks = ANSWER_TYPES.map((t) => ({ t, e: vs(t) })).filter((x) => x.e >= .4 && can(x.t) && (byType[x.t] || 0) < Math.max(2, n * COMP.cap))
      .sort((a, b) => b.e - a.e || unitValue(a.t) - unitValue(b.t) || (a.t < b.t ? -1 : 1)).slice(0, 2).map((x) => x.t);   // ties: the cheaper (sooner fielded)
    if (picks.length) out.push({ threat: key, types: picks, short: round(1 - have / want, 100), share: round(share, 100) });
  }
  // the biggest gap first: how short the answer is, times how much of the picture the threat is
  return out.sort((a, b) => b.short * b.share - a.short * a.share || (a.threat < b.threat ? -1 : 1));
}

/**
 * Counts of each enemy type in the picture (value / unit value, all hostile sides), for the air arm and the upgrades.
 * Empty before anything was seen.
 */
export function pictureCounts(p) {
  const out = {};
  for (const m of Object.values(p.comp?.foes || {})) for (const [t, v] of Object.entries(m)) if (t !== DEFENCE) out[t] = (out[t] || 0) + v / unitValue(t);
  return out;
}

/** Aircraft in the picture: all of them (AA vehicles) and those fighter jets should hunt (helicopters, strike aircraft; drones half). */
export function airThreat(p) {
  const n = pictureCounts(p);
  let all = 0, jets = 0;
  for (const [t, x] of Object.entries(n)) {
    if (!ACTION_UNITS[t]?.air) continue;
    all += x;
    jets += t === 'oneway_drone' ? x * .5 : x;
  }
  return { all, jets };
}

/** How much the air share should grow or shrink against the believed mix: the value-weighted mean multiplier of the airframes. */
export function airTilt(w, highest) {
  if (!w) return 1;
  let s = 0, n = 0;
  for (const [t, x] of Object.entries(AIR_WING.mix)) if (ACTION_UNITS[t].tier <= highest) { s += x * (w[t] ?? 1); n += x; }
  return n ? Math.max(.5, Math.min(1.4, s / n)) : 1;
}

const typeName = (t) => ACTION_UNITS[t]?.name || t;
const list = (names) => names.length > 1 ? names.slice(0, -1).join(', ') + ' and ' + names.at(-1) : names[0];
/**
 * Note a new main threat (the AI's plan notes, seen by spectators) and tell a human side that fields most of it, at most
 * once per COMP.tell s per side, through the AI's existing player notices. top: answers()[0] or undefined.
 */
export function announce(game, civ, p, top, note) {
  const c = p.comp;
  if (!c) return;
  if (!top || top.short < .3) { if (!top) c.lead = null; return; }
  if (c.lead === top.threat) return;
  c.lead = top.threat;
  const what = THREATS[top.threat].name, with_ = list(top.types.map(typeName));
  note(`Massed ${what} seen: shifting production to ${with_}.`);
  // the side fielding most of it, if human
  let owner = null, most = 0;
  for (const o of Object.keys(c.foes)) {
    let v = 0;
    for (const t of THREATS[top.threat].types) v += c.foes[o][t] || 0;
    if (v > most) { most = v; owner = +o; }
  }
  const foe = owner != null && game.civs[owner];
  if (!foe?.human || game.time - (c.told[owner] ?? -1e9) < COMP.tell) return;
  c.told[owner] = game.time;
  game.notify(owner, `${civ.name || 'The enemy'} has scouted your ${what} and is answering with ${with_}.`, { kind: 'war', level: 'info' });
}
