// BREATHER REWARDS: PICK ONE OF THREE (blightally, 2026-12-22; docs/blight/DESIGN.md §10, BALANCE.md §10).
//
// DESIGN.md §1, pillar 1: "a breather with a reward". At the start of each breather of a co-op Blight run (the modes the
// wave director sizes: Survival, Endless, Holdout, Purge) every living player is offered three rewards, drawn from a pool
// that grows with the wave and the era; the player picks one before the next wave (command blightPick { i: 0-2 }).
//   squad    Reinforcements: infantry squads at the headquarters, free (they still count against the army limit).
//   armour   A vehicle group: technicals at Tier I, carriers, tanks and SP guns later.
//   works    A turret section at the gate the next wave comes through (or the front toward the nearest hive): a bunker or
//            emplacement with a bunker or watchtower, placed and paid by the server (built by the base engineers as usual).
//   upgrade  A weapon upgrade: the next level of a line of the unit type the player fields most, finished at once.
//   barrage  An artillery charge: salvos from the headquarters onto the thickest mass in front of the player's line,
//            fired on their own once the next wave reaches it (no friendly fire: they act on the Mire's field only).
//   cache    A materials cache: materials and energy.
// Amounts grow with the wave (REWARDS.value) and shrink a little on the hard tiers; the barrage and the upgrade join the
// pool from REWARDS.from. The three options come from a hash of the match seed, the wave and the seat (never game.rng:
// the offer does not shift the match's random stream), so the draw is deterministic and the same after a restore.
// An unpicked offer is settled when the wave starts: the AI's own choice is made for that seat ("chosen for you").
// AI seats pick at once (aiRewardPick: short of army -> troops, works short at their lanes -> works, ...).
// The director (hordeDirector.js) needs nothing: troops and works count in its strength, a cache is income spent later,
// a barrage's kills shrink what the wave costs the defence.
//
// State (saved with the horde): h.offers { [civ]: { w, p, o: [{ k, n, t, d }] } } (wave, picked index or -1, options:
// kind, amount, title, detail), h.picks [[wave, civ, kind]], h.barrages [{ c, n, at }], h.shells [{ c, x, z, at }].
// Wire: rw [[civ, wave, picked, [kind index, amount, title, detail] x3]] while offers are open.
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { armyCapacity, constructDefense } from './actionBases.js';
import { researchStep, ugLevel } from './actionUnitUpgrades.js';
import { mireBlast, mireThreats } from './mire.js';
import { emit } from './combat.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { WEAPON_KEYS } from './weapons.js';
import { blightFront, laneHold } from './horde.js';

export const REWARD_KINDS = ['squad', 'armour', 'works', 'upgrade', 'barrage', 'cache'];
export const REWARDS = {
  value: { base: 220, perWave: 42 },     // a reward's value (materials + energy at list price) before the tier
  tier: { recruit: 1.15, veteran: 1, nightmare: .9, apocalypse: .85 },
  from: { upgrade: 3, barrage: 4 },      // the first wave whose breather offers it
  // by era (civ.age 0-2): what a reinforcement brings, in order, until its value is met (at least `min`, at most `max`)
  squad: { min: 2, max: 8, list: [['rifle_squad', 'rifle_squad', 'mortar_team'], ['rifle_squad', 'mortar_team', 'rifle_squad', 'anti_armor'], ['special_forces', 'rifle_squad', 'mortar_team', 'special_forces']] },
  armour: { min: 1, max: 5, list: [['technical', 'technical', 'scout_buggy'], ['mech_infantry', 'tank', 'sp_artillery'], ['tank', 'autonomous_tank', 'sp_artillery']] },
  // artaudit 2026-12-23: barbed wire removed; fb/turrets 2026-12-26: the sandbag barricades too (a watchtower in their place)
  works: [['bunker', 'guard_post'], ['turret', 'bunker', 'guard_post'], ['artillery_post', 'turret', 'bunker']],
  barrage: { salvos: 3, perWaves: 10, maxSalvos: 6, shells: 6, gap: 4, radius: 1.5, spread: 2.2, damage: 520, reach: 26, flight: 2.4, mass: 30 },
  cache: { materials: .8, energy: .3 },
};
const HOWITZER = Math.max(0, WEAPON_KEYS.indexOf('howitzer'));

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const val = (d) => (d?.cost?.materials || 0) + (d?.cost?.energy || 0);

/** Whether this run offers breather rewards (the co-op modes the director sizes). */
export const rewarding = (game) => !!game.horde && game.scenario === 'horde' && game.horde.mode !== 'versus' && game.horde.mode !== 'outbreak';

/** A small deterministic generator from (seed, wave, seat): the draw never touches game.rng. */
function hashRng(a, b, c) {
  let s = (Math.imul(a | 0, 0x9E3779B1) ^ Math.imul(b + 0x632BE5AB | 0, 0x85EBCA77) ^ Math.imul(c + 0x1B873593 | 0, 0xC2B2AE3D)) >>> 0;
  return () => {
    s = s + 0x6D2B79F5 >>> 0;
    let t = s;
    t = Math.imul(t ^ t >>> 15, t | 1);
    t ^= t + Math.imul(t ^ t >>> 7, t | 61);
    return ((t ^ t >>> 14) >>> 0) / 4294967296;
  };
}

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
/** Where a seat's line is: the gate it holds for the next (or current) wave, the front toward a hive, else its base. */
export function frontOf(game, c) {
  const home = homeOf(game, c) || game.sites[c.id];
  if (!home) return null;
  return laneHold(game, home) || blightFront(game, home) || { x: home.x, z: home.z, ox: 0, oz: 0 };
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

function plural(n, one, many) { return `${n} ${n === 1 ? one : many}`; }
function describeUnits(types) {
  const counts = new Map();
  for (const t of types) counts.set(t, (counts.get(t) || 0) + 1);
  return [...counts].map(([t, n]) => `${n} ${ACTION_UNITS[t].name}${n > 1 && !/s$/.test(ACTION_UNITS[t].name) ? 's' : ''}`).join(', ');
}

/** The upgrade a seat would get: [facility, unit, line], the unit it fields most that has a next level it may take. */
function upgradeTarget(game, c) {
  const count = new Map();
  for (const u of game.units.values()) if (u.owner === c.id && u.src && !u.auto) count.set(u.src + ':' + u.type, (count.get(u.src + ':' + u.type) || 0) + 1);
  let best = null, bn = -1;
  for (const b of game.buildings.values()) {
    if (b.owner !== c.id || !b.done || b.upg) continue;
    const trains = ACTION_BUILDINGS[b.type]?.trains;
    if (!trains) continue;
    for (const unit of trains) {
      const d = ACTION_UNITS[unit];
      if (!d?.upgrades || d.tier > c.age + 1) continue;
      const n = count.get(b.id + ':' + unit) || 0;
      for (let line = 0; line < Math.min(2, d.upgrades.length); line++) {
        const level = ugLevel(b, unit, line) + 1;
        if (level > 3 || Math.max(level, d.tier) > c.age + 1 || !d.upgrades[line]?.tiers?.[level - 1]) continue;
        const score = n * 4 - line - (level - 1) * .5;
        if (score > bn || score === bn && best && b.id < best[0].id) { bn = score; best = [b, unit, line, level]; }
        break;
      }
    }
  }
  return best;
}

/** The three options for seat c after wave h.wave: [{ k, n, t, d }]. */
export function drawOffer(game, h, c) {
  const wave = h.wave + 1, V = rewardValue(wave, h.diff), age = Math.max(0, Math.min(2, c.age | 0));
  const pool = [];
  { const g = groupOf(REWARDS.squad, age, V); pool.push({ k: 'squad', n: g.length, t: 'Reinforcements', d: describeUnits(g) }); }
  { const g = groupOf(REWARDS.armour, age, V * (age ? 1.15 : .8)); pool.push({ k: 'armour', n: g.length, t: age ? 'Armoured group' : 'Vehicle group', d: describeUnits(g) }); }
  { const w = REWARDS.works[age].filter((t) => ACTION_BUILDINGS[t] && ACTION_BUILDINGS[t].tier <= age + 1); pool.push({ k: 'works', n: w.length, t: 'Turret section', d: `${w.map((t) => ACTION_BUILDINGS[t].name).join(', ')} at your gate` }); }
  if (wave >= REWARDS.from.upgrade) {
    const u = upgradeTarget(game, c);
    if (u) pool.push({ k: 'upgrade', n: 1, t: 'Weapon upgrade', d: `${ACTION_UNITS[u[1]].name}: ${ACTION_UNITS[u[1]].upgrades[u[2]].name} ${['', 'I', 'II', 'III'][u[3]]}, ready at once` });
  }
  if (wave >= REWARDS.from.barrage) {
    const B = REWARDS.barrage, n = Math.min(B.maxSalvos, B.salvos + Math.floor(wave / B.perWaves));
    pool.push({ k: 'barrage', n, t: 'Artillery barrage', d: `${plural(n, 'salvo', 'salvos')} on the mass at your line when the wave comes` });
  }
  { const m = Math.round(V * REWARDS.cache.materials / 10) * 10, e = Math.round(V * REWARDS.cache.energy / 10) * 10; pool.push({ k: 'cache', n: m, t: 'Supply cache', d: `+${m} materials, +${e} energy` }); }
  const rng = hashRng(game.seed ?? 1, wave, c.id);
  for (let i = pool.length - 1; i > 0; i--) { const j = Math.floor(rng() * (i + 1)); const t = pool[i]; pool[i] = pool[j]; pool[j] = t; }
  return pool.slice(0, 3).sort((a, b) => REWARD_KINDS.indexOf(a.k) - REWARD_KINDS.indexOf(b.k));
}

/** The AI's choice for its own seat (and an unpicked human's when the wave comes): the index of the best option. */
export function aiRewardPick(game, h, c, offer) {
  const cap = armyCapacity(game, c);
  const used = (cap.used + cap.queued) / Math.max(1, cap.limit);
  const front = frontOf(game, c);
  let works = 0;
  if (front) for (const b of game.buildings.values()) if (b.owner === c.id && ACTION_BUILDINGS[b.type]?.field && distance(b, front) < 9) works++;
  const score = (o) => {
    switch (o.k) {
      case 'squad': return 1 + 1.6 * Math.max(0, 1 - used);
      case 'armour': return (c.age ? 1.15 : .85) + 1.4 * Math.max(0, 1 - used);
      case 'works': return works < 6 ? 1.5 : works < 12 ? 1.05 : .6;
      case 'upgrade': return 1.05 + .15 * (c.age | 0);
      case 'barrage': return 1.1 + .015 * h.wave;
      case 'cache': return .9 + ((c.res.materials || 0) < 300 ? .5 : 0);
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
    else game.notify(c.id, `Breather reward: choose one of ${o.map((x) => x.t.toLowerCase()).join(', ')} (1 / 2 / 3).`, { kind: 'info', level: 'minor', title: 'Choose a reward' });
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
  if (!rewarding(game) || !h) return { error: 'There is no Blight reward to choose.', code: 'unavailable' };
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
  switch (o.k) {
    case 'squad': case 'armour': {
      const types = groupOf(REWARDS[o.k], age, o.k === 'armour' ? V * (age ? 1.15 : .8) : V);
      const hq = hqOf(game, c);
      if (!hq) { c.res.materials += Math.round(V * .8); return `No headquarters to muster at: +${Math.round(V * .8)} materials instead.`; }
      let n = 0;
      for (const t of types) { const u = game.spawn(c, t, hq, 1.6); if (u) n++; }
      return `${describeUnits(types.slice(0, n))} at ${game.siteById.get(hq.site)?.name || 'your headquarters'}.`;
    }
    case 'works': {
      const at = frontOf(game, c);
      const list = REWARDS.works[age].filter((t) => ACTION_BUILDINGS[t] && ACTION_BUILDINGS[t].tier <= age + 1);
      const keep = { materials: c.res.materials, energy: c.res.energy };
      c.res.materials += 1e5; c.res.energy += 1e5;   // the server pays: every placement is free, the stock is restored after
      const ox = at.ox || 0, oz = at.oz || (at.ox ? 0 : 1), yaw = Math.atan2(ox, oz);
      const spots = [[0, 1.6], [0, 3.6], [-1.6, 3.4], [1.6, 3.4], [-1.4, 2.2], [1.4, 2.2]];
      let n = 0;
      for (let k = 0; k < list.length; k++) {
        const [side, out] = spots[k % spots.length];
        for (const back of [0, 2, 4]) {
          const p = { x: wrapX(at.x + ox * (out - back) - oz * side), z: at.z + oz * (out - back) + ox * side };
          const r = constructDefense(game, c, list[k], p, false, yaw);
          if (!r.error) { n++; break; }
        }
      }
      c.res.materials = keep.materials; c.res.energy = keep.energy;
      if (!n) { c.res.materials += Math.round(V * .8); return `No ground for it at your line: +${Math.round(V * .8)} materials instead.`; }
      return `${plural(n, 'work', 'works')} placed at your line; your engineers build them.`;
    }
    case 'upgrade': {
      const u = upgradeTarget(game, c);
      if (!u) { c.res.materials += Math.round(V * .6); c.res.energy += Math.round(V * .3); return 'No upgrade left to take: a supply cache instead.'; }
      const [b, unit, line, level] = u;
      b.upg = { kind: 'unit', key: unit, level, left: 0, total: 1, line };
      researchStep(game, c, b, 1);
      return `${ACTION_UNITS[unit].name}: ${ACTION_UNITS[unit].upgrades[line].name} ${['', 'I', 'II', 'III'][level]} is ready.`;
    }
    case 'barrage': {
      (h.barrages ??= []).push({ c: c.id, n: o.n, at: 0 });
      return `${plural(o.n, 'salvo', 'salvos')} will fall on the mass at your line when the wave comes.`;
    }
    case 'cache': default: {
      const m = Math.round(V * REWARDS.cache.materials / 10) * 10, e = Math.round(V * REWARDS.cache.energy / 10) * 10;
      c.res.materials += m; c.res.energy += e;
      return `+${m} materials, +${e} energy.`;
    }
  }
}
const offer2wave = (h, c) => (h.offers?.[c.id]?.w ?? h.wave) + 1;

/** Every tick (hordeStep): the barrages fire once the wave reaches their seat's line; their shells land. */
export function rewardsStep(game, h) {
  if (h.shells?.length) {
    const B = REWARDS.barrage;
    for (let i = 0; i < h.shells.length; i++) {
      const s = h.shells[i];
      if (s.at > game.time) continue;
      h.shells.splice(i--, 1);
      mireBlast(game, s, B.radius, B.damage, s.c);
    }
  }
  if (!h.barrages?.length || h.phase !== 'wave' || game.tickN % 5 !== 2) return;
  const B = REWARDS.barrage;
  let threats = null;
  for (let i = 0; i < h.barrages.length; i++) {
    const br = h.barrages[i], c = game.civs[br.c];
    if (!c || !c.alive || br.n <= 0) { h.barrages.splice(i--, 1); continue; }
    if (game.time < br.at) continue;
    const front = frontOf(game, c), hq = hqOf(game, c);
    if (!front || !hq) continue;
    threats ??= mireThreats(h, []);
    let best = null;
    for (const t of threats) if (t[2] >= B.mass && Math.hypot(dxBetween(front.x, t[0]), t[1] - front.z) < B.reach && (!best || t[2] > best[2])) best = t;
    if (!best) { br.at = r2(game.time + 1); continue; }
    for (let k = 0; k < B.shells; k++) {
      const a = k * 2.39996 + br.n, r = B.spread * Math.sqrt((k + .5) / B.shells);
      const x = wrapX(best[0] + Math.sin(a) * r), z = best[1] + Math.cos(a) * r, t = tileAt(x, z);
      if (t < 0) continue;
      const f = r2(B.flight + k * .12);
      (h.shells ??= []).push({ c: c.id, x: r3(x), z: r3(z), at: r2(game.time + f) });
      emit(game, { k: 'launch', a: hq.tile, b: t, s: hq.id, w: HOWITZER, f, ax: hq.x, az: hq.z, bx: r3(x), bz: r3(z) });
    }
    br.n--; br.at = r2(game.time + B.gap);
    if (br.n <= 0) h.barrages.splice(i--, 1);
  }
}

/** The wire's open offers: [[civ, wave, picked, [kind index, amount, title, detail] x3]] (undefined when none are open). */
export function rewardsWire(h) {
  if (!h.offers || h.phase === 'wave') return undefined;
  let out;
  for (const [id, offer] of Object.entries(h.offers)) (out ??= []).push([+id, offer.w, offer.p, ...offer.o.map((o) => [REWARD_KINDS.indexOf(o.k), o.n, o.t, o.d])]);
  return out;
}
