// The Flame Squad's flamethrowers (2026-12-14, docs/balance/BLIGHT_HORDE.md "Two additions", docs/blight/HORDE_PACKS.md
// §1.4). Owner: blight-server.
//
// A `flamer` volley (weapons.js: hitscan, `cone` half-angle, `burn` seconds) strikes its target through the ordinary
// combat path (actionCombat.fire), then flameCone burns what else stands in the cone (a share of the volley each, at
// most CONE_MAX more targets) and, in a match with the Blight, sets the ground at the target alight: a burning-ground
// row in the horde state (h.blaze, saved with it; hordePacks.blazeStep keeps the burning hexes), which Blight packs will
// not step into and lose bodies in while they stand in it. Without the Blight there is no ground fire.
// Deterministic (no randomness); a reused scratch array (no per-tick allocation in steady state).

import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, tileAt } from './actionNavigation.js';
import { emit } from './combat.js';
import { WEAPONS } from './weapons.js';
import { addFireHeat, FIRE } from './wildfire.js';

const CONE_MAX = 6;        // other targets one burst can catch
const CONE_SHARE = .6;     // of the volley's damage, on each of them
const NEAR = [], HITS = [];
const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;

/** The cone of a flamer volley from `actor` at `target`; `hit` is actionCombat.damageActionTarget (passed in: no cycle). */
export function flameCone(game, actor, def, target, damage, hit) {
  const w = WEAPONS[def.weapon];
  if (!w?.cone) return;
  const range = (def.range || 2) + .2;
  const dx = dxBetween(actor.x, target.x), dz = target.z - actor.z, len = Math.hypot(dx, dz) || 1;
  const ux = dx / len, uz = dz / len, cosCone = Math.cos(w.cone);
  const near = game.targets.query(actor.x, actor.z, range + .6, NEAR);
  HITS.length = 0;
  for (let i = 0; i < near.length && HITS.length < CONE_MAX; i++) {
    const v = near[i];
    if (v === target || v === actor || v.hp <= 0 || v.inside || !game.hostile(actor.owner, v.owner)) continue;
    if (v.isUnit && ACTION_UNITS[v.type]?.air) continue;
    const ox = dxBetween(actor.x, v.x), oz = v.z - actor.z, d = Math.hypot(ox, oz);
    if (d - (v.radius || .2) > range || d < 1e-4) continue;
    // inside the cone, with the target's own spread as slack (a pack's footprint is wide)
    const along = (ox * ux + oz * uz) / d, slack = Math.min(.5, (v.radius || .2) / d);
    if (along < cosCone - slack) continue;
    HITS.push(v);
  }
  for (let i = 0; i < HITS.length; i++) {
    hit(game, HITS[i], actor, damage * CONE_SHARE, def.weapon);
    if (def.dot) setAlight(game, HITS[i], actor, def.dot.dps, def.dot.s);   // fb/turrets: the turret's flame sets them alight
  }
  HITS.length = 0;
  // fb/turrets: a turret's flame (def.scorch: seconds of burning ground, 0 none) leaves its ground fire in any match
  if (def.scorch != null) { if (def.scorch > 0) scorch(game, actor.owner, target.x, target.z, def.scorch); }
  else ignite(game, actor.owner, target.x, target.z, def.burn || w.burn || 6);   // R47: the Flamethrowers level sets the burn time
  // R1 (feedback 2026-12-18): flame in a forest heats it toward a wildfire (any match, not only the Blight's)
  addFireHeat(game, tileAt(target.x, target.z), FIRE.flamer);
}

/**
 * Burning ground at (x, z) for `seconds` (Blight matches only): one row per hex, a hex already burning burns longer.
 * Event 'blaze' when a hex catches or its fire is renewed by more than 2 s.
 */
export function ignite(game, owner, x, z, seconds) {
  const h = game.horde;
  if (!h || !h.blaze) return;
  const tile = tileAt(x, z);
  if (tile < 0) return;
  const until = r2(game.time + seconds);
  let row = null;
  for (const f of h.blaze) if (f[0] === tile) { row = f; break; }
  if (row) {
    if (until - row[1] < 2) { row[1] = Math.max(row[1], until); return; }
    row[1] = until; row[2] = owner;
  } else {
    h.blaze.push([tile, until, owner, r3(x), r3(z), .6]);
    h.blazeVer = (h.blazeVer || 0) + 1;
  }
  emit(game, { k: 'blaze', a: tile, b: tile, bx: r3(x), bz: r3(z), r: .6, f: seconds, ow: owner });
}

void distance;

// ---- burning (fb/turrets, 2026-12-26) -------------------------------------------------------------------------------
// The perimeter turret's flamethrower path (PERIMETER_PATHS.ai.flame) sets the infantry it hits alight: damage over time
// after the burst (vehicles and aircraft do not burn; the flame's vsArmor already makes it weak against hulls). One row
// per burning unit in game.burns ([id, until, dps, owner, shooter], saved with the match, persist.js), renewed by a new
// hit (the longer burn and the hotter flame), applied once a second (burnStep, from the combat task) as 'flamer' damage
// without its suppression (source kit 'burn': damageActionTarget), so fire-retardant suits and trenches count as for any
// flame. Deterministic: rows in the order they caught fire.

/** Set an infantry unit alight: `dps` damage a second for `seconds`, credited to `actor`. */
export function setAlight(game, v, actor, dps, seconds) {
  if (!v?.isUnit || v.hp <= 0 || !(dps > 0) || !(seconds > 0)) return;
  const d = ACTION_UNITS[v.type];
  if (!d || d.air || d.move !== 'infantry' || d.cat === 'horde') return;
  const rows = game.burns || (game.burns = []), until = r2(game.time + seconds);
  for (const r of rows) if (r[0] === v.id) { r[1] = Math.max(r[1], until); r[2] = Math.max(r[2], dps); r[3] = actor.owner; r[4] = actor.id; return; }
  rows.push([v.id, until, dps, actor.owner, actor.id]);
}

/** Once a second: every burning unit takes its burn (`hit` = actionCombat.damageActionTarget); out or dead rows go. */
export function burnStep(game, dt, hit) {
  const rows = game.burns;
  if (!rows?.length) return;
  let w = 0;
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i], u = game.units.get(r[0]);
    if (!u || u.hp <= 0 || u.inside || game.time > r[1] + 1e-6) continue;
    hit(game, u, { id: r[4], owner: r[3], x: u.x, z: u.z, isUnit: false, type: 'city_turret', kit: 'burn' }, r[2] * dt, 'flamer');
    if (u.hp > 0 && game.time + 1e-6 < r[1]) rows[w++] = r;
  }
  rows.length = w;
}

/** Visual burning ground where a turret's napalm lands in a match without the Blight (the Blight's own rows: ignite). */
export function scorch(game, owner, x, z, seconds) {
  if (game.horde?.blaze) { ignite(game, owner, x, z, seconds); return; }
  const tile = tileAt(x, z);
  if (tile >= 0) emit(game, { k: 'blaze', a: tile, b: tile, bx: r3(x), bz: r3(z), r: .5, f: seconds, ow: owner });
}
