// R22 (2026-12-19, user: "have the barbed wire be drawn more like a trench line and not as a defense and also add tank
// spikes to the barbed wire"): what a wire run does to the troops that cross it. A run is a line of `wire` posts
// (ACTION_BUILDINGS.wire, placed by wireWorks.wireLine), each a WIRE.span stretch of concertina on pickets along its
// width axis (cos yaw, -sin yaw) with a row of Czech hedgehogs on its front side (sin yaw, cos yaw). Wire stays
// `passable` (no obstacle cells, nothing paths round it, the Blight's own wire map in hordePacks is unchanged); instead
// hostile troops are slowed while they cross it: infantry pick their way through the coils, vehicles hang up on the
// hedgehogs and grind over them at a crawl. The owner's own troops (and allies) know the lanes through their wire.
//
// Kept apart from wireWorks.js (placement) so actionOrders can import it without the actionBases import cycle.
import { N } from './constants.js';
import { NB } from './hex.js';
import { dxBetween } from './actionNavigation.js';

/**
 * span       length of one post's stretch of wire (map units; 1 = 25 m). Must match the client (CityRenderer.WireRuns
 *            WireSpan) and ACTION_BUILDINGS.wire.width.
 * band       half depth of the coil belt (centre line ± band, plus the unit's radius) that slows infantry
 * spikesFrom / spikesTo  the hedgehog row in front of the coils (local z, toward the front)
 * infantry   pace multiplier for hostile infantry inside the belt
 * wheeled / tracked      pace multipliers for hostile vehicles touching the belt or the hedgehogs
 */
export const WIRE = Object.freeze({ span: .6, band: .045, spikesFrom: .02, spikesTo: .12, infantry: .4, wheeled: .08, tracked: .14 });

// The posts by hex: each post on its own hex and the six around it (a .6 stretch reaches into its neighbours). Rebuilt
// lazily when the building set changes (game.buildingsVer / size, as hordePacks.wireStep does); module state, one game
// at a time (a second game in the same process rebuilds on its first query). Posts are read live (done, hp, owner).
let G = null, ver = -1, size = -1, any = false;
let mark = null;
const cells = new Map();

function index(game) {
  const v = game.buildingsVer || 0;
  if (G === game && v === ver && size === game.buildings.size) return any;
  G = game; ver = v; size = game.buildings.size; any = false;
  if (mark) mark.fill(0);
  for (const list of cells.values()) list.length = 0;
  for (const b of game.buildings.values()) {
    if (b.type !== 'wire' || b.tile < 0) continue;
    mark ??= new Uint8Array(N);
    any = true;
    for (let i = -1; i < 6; i++) {
      const t = i < 0 ? b.tile : NB[b.tile * 6 + i];
      if (t < 0) continue;
      mark[t] = 1;
      let list = cells.get(t);
      if (!list) cells.set(t, list = []);
      list.push(b);
    }
  }
  return any;
}

/** The wire posts registered on hex t (own hex or a neighbour's; read only), or null. */
export function wireNear(game, t) {
  if (!index(game) || t < 0 || !mark[t]) return null;
  const list = cells.get(t);
  return list?.length ? list : null;
}

/**
 * Pace multiplier for unit u (movement definition def) from hostile wire it stands in (1 = none). Called once per
 * moving ground unit per motion step: a typed-array test for the common case, no allocation.
 */
export function wirePace(game, u, def) {
  if (!index(game) || u.tile < 0 || !mark[u.tile]) return 1;
  const list = cells.get(u.tile);
  if (!list) return 1;
  const infantry = def.move === 'infantry', r = def.radius || 0, half = WIRE.span * .5;
  let pace = 1;
  for (let i = 0; i < list.length; i++) {
    const b = list[i];
    if (!b.done || b.hp <= 0 || !game.hostile(u.owner, b.owner)) continue;
    const dx = dxBetween(b.x, u.x), dz = u.z - b.z;
    if (dx * dx + dz * dz > (half + WIRE.spikesTo + r) ** 2) continue;
    const sn = Math.sin(b.yaw || 0), cs = Math.cos(b.yaw || 0);
    const along = dx * cs - dz * sn, across = dx * sn + dz * cs;
    if (Math.abs(along) > half + r * .5) continue;
    let p = 1;
    if (infantry) { if (Math.abs(across) < WIRE.band + r) p = WIRE.infantry; }
    else if (across > -WIRE.band - r && across < WIRE.spikesTo + r) p = def.move === 'wheeled' ? WIRE.wheeled : WIRE.tracked;
    if (p < pace) pace = p;
  }
  return pace;
}
