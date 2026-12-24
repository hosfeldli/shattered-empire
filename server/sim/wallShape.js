// City walls (fb/citywalls, 2026-12-23): the pure geometry of a wall piece and the static obstacles (large rocks,
// settlement centres). A leaf module (constants and hex only), so the navigation can import it without a cycle.
//
// A wall piece (building type city_wall or city_gate, cityWalls.js) is an arc of the ring round its base:
//   b.wcx, b.wcz  the ring's centre (the site), b.wr its radius, b.wa the bearing of the piece's middle
//   (atan2(dx, dz), the convention of actionBases.fortifyBase), b.wh its half-span in radians.
// The band is WALL_HALF either side of the ring line, with round ends.
import { W } from './constants.js';
import { WRAP } from './hex.js';

const PERIOD = W * Math.sqrt(3);
const dxW = (a, b) => { const d = b - a; return WRAP ? d - Math.round(d / PERIOD) * PERIOD : d; };
const TAU = Math.PI * 2;

/** Half the thickness of a wall band (world units). The thinnest ground body (.122) makes a blocked band over .4 wide. */
export const WALL_HALF = .08;

/** Signed angle b - a in (-pi, pi]. */
export function angleOff(a, b) {
  let d = (b - a) % TAU;
  if (d > Math.PI) d -= TAU; else if (d <= -Math.PI) d += TAU;
  return d;
}

/**
 * How far a disc of radius r at (x, z) reaches into wall piece b (> 0: it overlaps the band). Cheap when far from
 * the ring line (one square root, no trigonometry).
 */
export function wallDepth(b, x, z, r) {
  const dx = dxW(b.wcx, x), dz = z - b.wcz, d = Math.sqrt(dx * dx + dz * dz);
  const radial = Math.abs(d - b.wr) - WALL_HALF;
  if (radial >= r) return radial > r + 1 ? -1 : r - radial;   // (negative: clear)
  const off = Math.abs(angleOff(b.wa, Math.atan2(dx, dz))) - b.wh;
  if (off <= 0) return r - radial;
  // past the piece's end: the round end cap
  const ea = b.wa + (angleOff(b.wa, Math.atan2(dx, dz)) > 0 ? b.wh : -b.wh);
  const ex = Math.sin(ea) * b.wr - dx, ez = Math.cos(ea) * b.wr - dz;
  return r - (Math.sqrt(ex * ex + ez * ez) - WALL_HALF);
}

/** Distance of (x, z) from wall piece b's ring centre. */
export function ringDistance(b, x, z) {
  const dx = dxW(b.wcx, x), dz = z - b.wcz;
  return Math.sqrt(dx * dx + dz * dz);
}

/** Whether bearing a (from the ring centre) lies on wall piece b's span. */
export const onSpan = (b, a) => Math.abs(angleOff(b.wa, a)) <= b.wh;

// ---- static obstacles: settlement centres and large rocks --------------------------------------------------------
// One flat list per hex (the obstacle's own hex and its six neighbours, as buildings are registered): x, z, r, and the
// hex of the obstacle (a rock on a hex a road was later built through no longer blocks: the road clears it).
// Built by staticObstacles.js; read by the navigation's obstacleAt / escape test.

/** Whether a disc (x, z, r) touches a static obstacle disc (ox, oz, or). */
export function touchesDisc(ox, oz, or, x, z, r) {
  const dx = dxW(ox, x), dz = z - oz, rr = or + r;
  return dx * dx + dz * dz < rr * rr;
}

export { dxW };
