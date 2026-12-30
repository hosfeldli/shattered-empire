// BREATHER REWARDS: PICK ONE OF THREE (blightally, 2026-12-22; docs/blight/DESIGN.md §10, BALANCE.md §10).
//
// DESIGN.md §1, pillar 1: "a breather with a reward". At the start of each breather of a co-op Blight run (the modes the
// wave director sizes: Survival, Endless, Holdout, Purge) every living player is offered the same three rewards and
// picks one before the next wave (command blightPick { i: 0-2 }):
//   squad    Reinforcements: infantry squads at the headquarters, free (they still count against the army limit).
//   armour   A vehicle group: armoured cars and a scout buggy at Tier I, carriers, tanks and SP guns later.
//   cache    A supply cache: materials and energy.
//
// fb/mire (2026-12-28; the user: "remove the rewards like turrets and artillery barrages that aren't very good"): the
// turret section, the artillery barrage and the weapon upgrade are gone, with nothing in their place. The turret section
// was a couple of works the engineers still had to build, at a gate the player had usually fortified already; the
// barrage was a few salvos the player never aimed, fired late on whatever mass the server picked; the upgrade read the
// old three-level weapon lines that the single-upgrade system replaces. What is left is one plain choice each breather:
// troops, vehicles or money, each worth the same (REWARDS.value), so the pick says what the defence needs now.
// Amounts grow with the wave and shrink a little on the hard tiers. The offer is fixed (no draw), so it is the same after
// a restore. An unpicked offer is settled when the wave starts: the AI's own choice is made for that seat ("chosen for
// you"). AI seats pick at once (aiRewardPick: short of army -> troops or vehicles, poor -> the cache).
// The director (hordeDirector.js) needs nothing: troops count in its strength, a cache is income spent later.
//
// State (saved with the horde): h.offers { [civ]: { w, p, o: [{ k, n, t, d }] } } (wave, picked index or -1, options:
// kind, amount, title, detail), h.picks [[wave, civ, kind]].
// Wire: rw [[civ, wave, picked, [kind index, amount, title, detail] x3]] while offers are open.
import { ACTION_UNITS } from './actionDefinitions.js';
import { armyCapacity } from './actionBases.js';
import { MODE_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

export const REWARD_KINDS = ['squad', 'armour', 'cache'];
export const REWARDS = {
  value: { base: 220, perWave: 42 },     // a reward's value (materials + energy at list price) before the tier
  tier: { recruit: 1.15, veteran: 1, nightmare: .9, apocalypse: .85 },
  // by era (civ.age 0-2): what a reinforcement brings, in order, until its value is met (at least `min`, at most `max`)
  squad: { min: 2, max: 8, list: [['rifle_squad', 'rifle_squad', 'mortar_team'], ['rifle_squad', 'mortar_team', 'rifle_squad', 'anti_armor'], ['special_forces', 'rifle_squad', 'mortar_team', 'special_forces']] },
  armour: { min: 1, max: 5, list: [['armored_car', 'scout_buggy', 'armored_car'], ['mech_infantry', 'tank', 'sp_artillery'], ['tank', 'autonomous_tank', 'sp_artillery']] },
  cache: { materials: .8, energy: .3 },
};

const val = (d) => (d?.cost?.materials || 0) + (d?.cost?.energy || 0);

/** Whether this run offers breather rewards (the co-op modes the director sizes). */
export const rewarding = (game) => !!game.horde && game.scenario === 'horde' && game.horde.mode !== 'versus' && game.horde.mode !== 'outbreak';

/** The value of one reward on wave `wave` of tier `diff` (materials + energy). */
export const rewardValue = (wave, diff) => Math.round((REWARDS.value.base + REWARDS.value.perWave * Math.max(1, wave)) * (REWARDS.tier[diff] ?? 1));

function homeOf(game, c) {
  let best = null;
  for (const s of game.sites) if (s.owner === c.id && s.slots && s.hq && (!best || s.tier > best.tier || s.tier === best.tier && s.id < best.id)) best = s;
  return best;
}
function hqOf(game, c) {
  const s = homeOf(game, c);
  if (!s) return null;
  for (const b of game.buildings.values()) if (b.site === s.id && b.type === 'town' && b.owner === c.id && b.done) return b;
  return null;
}

/** A reinforcement's units (by era): the list in order until its value is met. */
function groupOf(spec, age, value) {
  const list = spec.list[Math.max(0, Math.min(2, age))].filter((t) => ACTION_UNITS[t]);
  const out = [];
  let v = 0;
  for (let i = 0; out.length < spec.max && (out.length < spec.min || v < value) && list.length; i++) {
    const t = list[i % list.length];
    out.push(t); v += val(ACTION_UNITS[t]);
  }
  return out;
}

function describeUnits(types) {
  const counts = new Map();
  for (const t of types) counts.set(t, (counts.get(t) || 0) + 1);
  return [...counts].map(([t, n]) => `${n} ${ACTION_UNITS[t].name}${n > 1 && !/s$/.test(ACTION_UNITS[t].name) ? 's' : ''}`).join(', ');
}

const armourValue = (V, age) => V * (age ? 1.15 : .8);
const cacheOf = (V) => [Math.round(V * REWARDS.cache.materials / 10) * 10, Math.round(V * REWARDS.cache.energy / 10) * 10];

/** The three options for seat c after wave h.wave: [{ k, n, t, d }], always troops, vehicles and supplies in that order. */
export function drawOffer(game, h, c) {
  const wave = h.wave + 1, V = rewardValue(wave, h.diff), age = Math.max(0, Math.min(2, c.age | 0));
  const squad = groupOf(REWARDS.squad, age, V), armour = groupOf(REWARDS.armour, age, armourValue(V, age));
  const [m, e] = cacheOf(V);
  return [
    { k: 'squad', n: squad.length, t: 'Reinforcements', d: `${describeUnits(squad)} at your headquarters` },
    { k: 'armour', n: armour.length, t: age ? 'Armoured group' : 'Vehicle group', d: `${describeUnits(armour)} at your headquarters` },
    { k: 'cache', n: m, t: 'Supply cache', d: `+${m} materials, +${e} energy` },
  ];
}

/** The AI's choice for its own seat (and an unpicked human's when the wave comes): the index of the best option. */
export function aiRewardPick(game, h, c, offer) {
  const cap = armyCapacity(game, c);
  const used = (cap.used + cap.queued) / Math.max(1, cap.limit);
  const score = (o) => {
    switch (o.k) {
      case 'squad': return 1 + 1.6 * Math.max(0, 1 - used);
      case 'armour': return (c.age ? 1.15 : .85) + 1.4 * Math.max(0, 1 - used);
      // at the army limit new troops would barely fit: take the money
      case 'cache': return .9 + ((c.res.materials || 0) < 300 ? .5 : 0) + (used > .95 ? 1.2 : 0);
      default: return 0;
    }
  };
  let best = 0, bs = -Infinity;
  offer.o.forEach((o, i) => { const s = score(o); if (s > bs + 1e-9) { bs = s; best = i; } });
  return best;
}

/** At the start of a breather (horde.js endWave): an offer for every living player; AI seats pick at once. */
export function offerRewards(game, h) {
  if (!rewarding(game)) return;
  h.offers = {};
  for (const c of game.civs) {
    if (c.horde || !c.alive) continue;
    const o = drawOffer(game, h, c);
    if (!o.length) continue;
    h.offers[c.id] = { w: h.wave, p: -1, o };
    if (c.isAI) applyPick(game, h, c, aiRewardPick(game, h, c, h.offers[c.id]), false);
    else game.notify(c.id, 'Breather reward: choose reinforcements, vehicles or a supply cache (1 / 2 / 3).', { kind: 'info', level: 'minor', title: 'Choose a reward' });
  }
}

/** When the next wave starts (horde.js startWave): an open offer is settled with the AI's choice, then the offers close. */
export function settleRewards(game, h) {
  if (!h.offers) return;
  for (const [id, offer] of Object.entries(h.offers)) {
    const c = game.civs[+id];
    if (!c || !c.alive || offer.p >= 0) continue;
    applyPick(game, h, c, aiRewardPick(game, h, c, offer), true);
  }
  h.offers = {};
}

/** Command blightPick { i }: the player's choice of the open offer (validated; the server applies it). */
export function blightPick(game, civ, i) {
  const h = game.horde;
  if (!rewarding(game) || !h) return { error: `There is no ${MODE_NAME} reward to choose.`, code: 'unavailable' };
  const offer = h.offers?.[civ.id];
  if (!offer) return { error: 'No reward is on offer now.', code: 'none' };
  if (offer.p >= 0) return { error: 'You have already chosen this breather\'s reward.', code: 'picked' };
  if (h.phase === 'wave' || h.phase === 'over' || offer.w !== h.wave) return { error: 'The reward closed when the wave began.', code: 'closed' };
  const k = typeof i === 'number' ? i : Number.parseInt(i, 10);
  if (!Number.isInteger(k) || k < 0 || k >= offer.o.length) return { error: 'Choose one of the three rewards.', code: 'invalid' };
  applyPick(game, h, civ, k, false);
  return { reply: { t: 'ack', reward: offer.o[k].k } };
}

function applyPick(game, h, c, i, auto) {
  const offer = h.offers?.[c.id];
  if (!offer || offer.p >= 0) return;
  offer.p = i;
  const o = offer.o[i];
  const done = grant(game, h, c, o);
  (h.picks ??= []).push([offer.w, c.id, o.k]);
  if (!c.isAI) game.notify(c.id, `${auto ? 'Reward chosen for you' : 'Reward'}: ${o.t}. ${done}`, { kind: 'result', level: 'major', title: o.t });
}

/** Applies a reward to seat c. Returns the line for the notice. */
function grant(game, h, c, o) {
  const age = Math.max(0, Math.min(2, c.age | 0)), V = rewardValue(offer2wave(h, c), h.diff);
  if (o.k === 'squad' || o.k === 'armour') {
    const types = groupOf(REWARDS[o.k], age, o.k === 'armour' ? armourValue(V, age) : V);
    const hq = hqOf(game, c);
    if (!hq) { c.res.materials += Math.round(V * .8); return `No headquarters to muster at: +${Math.round(V * .8)} materials instead.`; }
    let n = 0;
    for (const t of types) { const u = game.spawn(c, t, hq, 1.6); if (u) n++; }
    return `${describeUnits(types.slice(0, n))} at ${game.siteById.get(hq.site)?.name || 'your headquarters'}.`;
  }
  const [m, e] = cacheOf(V);
  c.res.materials += m; c.res.energy += e;
  return `+${m} materials, +${e} energy.`;
}
const offer2wave = (h, c) => (h.offers?.[c.id]?.w ?? h.wave) + 1;

/** The wire's open offers: [[civ, wave, picked, [kind index, amount, title, detail] x3]] (undefined when none are open). */
export function rewardsWire(h) {
  if (!h.offers || h.phase === 'wave') return undefined;
  let out;
  for (const [id, offer] of Object.entries(h.offers)) (out ??= []).push([+id, offer.w, offer.p, ...offer.o.map((o) => [REWARD_KINDS.indexOf(o.k), o.n, o.t, o.d])]);
  return out;
}
