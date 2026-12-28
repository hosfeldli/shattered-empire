// The Adaptive AI's opening economy (fb/aiplay, 2026-12-25; the user: "Make the AI play better, it's so easy to beat
// them"). Diagnosis (docs/feedback/2026-12-18/progress/aiplay.md): in the user's human-vs-AI matches (se_telemetry
// player_minute) a human's materials income was 2.1x the AI's by minute 4 (668 vs 322 a minute) and stayed about 2x
// to minute 20, with 2.3 bases at minute 8 against the AI's 1.3. The human took three or four outposts with the starting
// troops in the first 100 s, settled a second headquarters at minute 3 and bought processor levels; the AI held its first
// captured city 6-7 minutes without a headquarters (it spent the price on its tier and on troops), took one outpost at a
// time with its expansion group and bought processor levels only once its army stood at 70 % of its floor.
//
//  1. settleEarly: from minute 2 a city held EARLY.wait s without a headquarters is settled before new facilities and
//     troops beyond a screen (actionAI.buildArmy treats it as pacing.settleFirst does from minute 10, except that the
//     next tier is not held back: the user buys Tier II first, and the vehicle works it opens).
//  2. grabOutposts: up to GRAB.most pairs of infantry take the free outposts near home in parallel (supply relays and
//     energy plants first) during the first GRAB.until s, instead of one at a time with the expansion group.
//  3. ecoUpgrades: processor and generator levels (+40 % output each, paid back in about two minutes) are bought as
//     soon as their price is in hand with a small margin, not only once the army is near its floor.
//
// Determinism: no randomness; state is plain data on the plan (p.grab), saved with it.
import { ACTION_BUILDINGS } from './actionDefinitions.js';
import { upgradeBuilding } from './actionBases.js';
import { distance } from './actionNavigation.js';
import { SETTLE_FIRST, settleFirst } from './pacing.js';
import { taperAt } from './economyTaper.js';   // baseui 2026-12-28b

// from: s; wait: s a city is held first; floor: share of the army floor below which troops come first; opening: the same
// in the first five minutes without a city to settle
// tierAt / tierArmy: Tier II is saved for from this time with this many units
// rifles / quiet: at most this many line infantry before this time unless pressed or defending
export const EARLY = { from: 120, wait: 15, floor: 1, opening: .7, tierAt: 60, tierArmy: 6, rifles: 8, quiet: 420 };
/** A city to settle before anything else in the opening (pacing.settleFirst takes over from minute 10), or null. */
export function settleEarly(game, civ, bases, until) {
  if (game.time < EARLY.from || game.time >= until || game.horde) return null;
  let best = null;
  for (const s of bases) {
    if (s.hq || s.contested || s.owner !== civ.id) continue;
    if (game.time - (s.claimedAt ?? game.time) < EARLY.wait) continue;
    if (!best || (s.claimedAt ?? 0) < (best.claimedAt ?? 0) || s.claimedAt === best.claimedAt && s.id < best.id) best = s;
  }
  return best;
}

// most: pairs out at once; until: s (the opening); reach: from home; hold: s a pair may take; kinds in order of value
export const GRAB = { stay: 90, most: 3, until: 540, reach: 30, hold: 110, every: 6, size: 2, kinds: { supply: 0, energy: 1, repair: 3, defense: 4, radar: 5 } };
/**
 * Small detachments that take the free outposts near home in parallel. `free`: the AI's units no other job holds;
 * `secure`: actionAIOps.secureSite. Returns the ids now out on a grab (kept out of other drafts through probeIds).
 */
export function grabOutposts(game, civ, p, free, enemy, home, secure, moveGroup) {
  if (game.horde || !home) { p.grab = null; return; }
  const open = (s) => s.owner !== civ.id && (s.owner < 0 || game.hostile(civ.id, s.owner));
  const busy = new Set((p.grab || []).map((g) => g.site));
  const list = (p.grab || []).filter((g) => {
    let site = game.siteById.get(g.site);
    const units = g.ids.map((id) => game.units.get(id)).filter((u) => u && u.owner === civ.id && u.hp > 0);
    g.ids = units.map((u) => u.id);
    const inside = (s) => units.some((u) => distance(u, s) <= s.radius);
    // a pair that walks into another open outpost on its way takes that one first (instead of walking through it), and a
    // pair in its outpost's zone stays until the capture is done (up to GRAB.stay s past its time)
    if (site && units.length && !inside(site)) {
      const on = game.sites.find((s) => s !== site && !s.slots && GRAB.kinds[s.kind] != null && !busy.has(s.id) && open(s) && inside(s));
      if (on) { busy.delete(site.id); busy.add(on.id); g.site = on.id; site = on; g.orderAt = 0; }
    }
    g.last ??= g.until + GRAB.stay;
    if (site && units.length && inside(site) && game.time > g.until - GRAB.every) g.until = Math.min(g.last, game.time + GRAB.every * 2);
    const done = !site || site.owner === civ.id || !units.length || game.time > g.until || !open(site);
    if (done) return false;
    // re-ordered every GRAB.every s, except while one of the pair already stands in the zone with no enemy near it
    // (re-ordering it there stepped it in and out of the small outpost zone)
    const settled = inside(site) && !enemy.some((e) => distance(e, site) < site.radius + 3);
    if (game.time >= (g.orderAt || 0) && !settled) { g.orderAt = game.time + GRAB.every; secure(game, civ, g, units, site, enemy); }
    return true;
  });
  if (game.time < GRAB.until && list.length < GRAB.most && game.time >= (p.grabAt || 0)) {
    p.grabAt = game.time + GRAB.every;
    const taken = new Set(list.map((g) => g.site));
    if (p.target) taken.add(p.target);
    const sites = game.sites.filter((s) => !s.slots && (civ.siteIntel.get(s.id)?.owner ?? -1) < 0 && !taken.has(s.id) && GRAB.kinds[s.kind] != null && distance(s, home) < GRAB.reach &&
      !enemy.some((e) => distance(e, s) < 7))   // the map's sites are known from the start (fogBase), as to a player
      .sort((a, b) => GRAB.kinds[a.kind] - GRAB.kinds[b.kind] || distance(a, home) - distance(b, home) || a.id - b.id);
    const pool = free.filter((u) => (u.type === 'rifle_squad' || u.type === 'militia' || u.type === 'technical') && !u.inside && !u.attack && u.hp > u.maxHp * .6);
    for (const s of sites) {
      if (list.length >= GRAB.most || pool.length < GRAB.size) break;
      pool.sort((a, b) => distance(a, s) - distance(b, s) || a.id - b.id);
      const units = pool.splice(0, GRAB.size);
      list.push({ site: s.id, ids: units.map((u) => u.id), until: game.time + GRAB.hold, orderAt: game.time + GRAB.every });
      moveGroup(game, units, s, { mode: 'assault' });
    }
  }
  p.grab = list.length ? list : null;
}
export const grabIds = (p) => (p.grab ? p.grab.flatMap((g) => g.ids) : []);

/**
 * Economy levels as soon as they pay: the lowest-level processor (or generator, when energy is short) that can go up a
 * level, bought with `margin` materials to spare. Not while the strategic programme saves (its bank comes first).
 */
export function ecoUpgrades(game, civ, p, margin = 90) {
  if (p.nuke?.saving || game.time < 150) return false;
  const energyShort = civ.res.energy < 150 && (civ.rates?.energy || 0) * 3 < (civ.rates?.materials || 0);
  let best = null;
  for (const b of game.buildings.values()) {
    if (b.owner !== civ.id || !b.done || b.project || (b.type !== 'depot' && b.type !== 'power_plant') || (b.level || 1) >= civ.age + 1) continue;
    const want = (b.type === 'power_plant') === energyShort ? 0 : 1;
    if (!best || want < best.want || want === best.want && ((b.level || 1) < (best.b.level || 1) || (b.level || 1) === (best.b.level || 1) && b.id < best.b.id)) best = { b, want };
  }
  if (!best) return false;
  const cost = ACTION_BUILDINGS[best.b.type].levels?.cost[(best.b.level || 1) - 1];
  if (!cost || civ.res.materials < cost.materials + margin || civ.res.energy < (cost.energy || 0) + 30) return false;
  return !upgradeBuilding(game, civ, best.b.id).error;
}

// from: s; stock: energy banked; over: energy over materials
export const FLUSH = { from: 240, stock: 450, over: 1.4 };
/** Energy piling up early (pacing.energyRich from minute 4 and at a lower stock): outer bases build processors instead. */
export const energyFlush = (game, civ) => !game.horde && game.time > FLUSH.from && civ.res.energy > FLUSH.stock && civ.res.energy > FLUSH.over * Math.max(0, civ.res.materials);

/** The city an AI is saving for (pacing.settleFirst from minute 10, settleEarly before), or null. */
export const waitingCity = (game, civ, bases, p) => settleFirst(game, civ, bases) || (p?.script ? null : settleEarly(game, civ, bases, SETTLE_FIRST.from));

// baseui (2026-12-28b, economyTaper.js): each further processor or generator a player owns yields less. An AI builds
// another only while it would still yield at least TAPER_FLOOR of a full one (the 5th of a kind at the 0.85 decay); the
// ring site goes to the next building on the list instead.
export const TAPER_FLOOR = .5;
/** Whether another building of this kind is still worth a ring site to an AI (always for untapered kinds). */
export function worthBuilding(game, civ, type) {
  if (!ACTION_BUILDINGS[type]?.taper) return true;
  let n = 0;
  for (const b of game.buildings.values()) if (b.owner === civ.id && b.type === type) n++;
  return taperAt(type, n) >= TAPER_FLOOR;
}
