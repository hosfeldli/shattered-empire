// Blight world generator (lane blightmaps, 2026-12-29; the user: "create a blight world generator that generates maps that
// are playable in the blight mode"). docs/maps/DESIGN.md §8, docs/blight/DESIGN.md §8.
//
// A random map with the 'blight' layout (procMaps.js, the default for a Blight match on a random map) is planned around a
// walled heartland instead of a ring of rival seats:
//   - the co-op seats stand close together on a small ring about the map centre (one player: in the middle);
//   - a mountain wall rings the heartland, broken by G gates (G = the seats, at least 3; one or two seats get 3): each gate faces a
//     seat (n >= 3) or lies between them, so every player stands the same march from a gate. A gate is a 4-6 hex
//     corridor through the wall (its cheeks run out along the lane), with a hill platform either side of its inner mouth:
//     a wall and turret line can hold it, but there are several and they open one after another;
//   - inside: the starts' aprons, one expansion behind the wall between each pair of gates (safe, behind the front), open
//     fields and woods for cover, and a clear way from each seat to its gate;
//   - outside, the Tide's wilds: rough ground (knolls, hills, dead woods), split into one valley per gate by mountain spurs
//     on the bisectors; down each valley a lane of open ground runs from a hive meadow near the coast (the lane's spawn:
//     its waves and hives come from there) through a bend to the gate. An outlying town in every valley pays for its risk;
//   - the lanes open one after another (the first on wave 1, the last by wave 12), as on the authored lane maps.
// The plan is built in gate-sector space (every gate sector the same ground, mirror-symmetric about its axis) and painted
// by procMaps' per-hex loop (blightShape); actionMap seats the starts on it and turns its lanes into game.mapHints.lanes,
// so horde.js plays it exactly like an authored lane map (hives at the spawns, waves down the lanes, the AI holding gates).
// Deterministic per seed. tools/blight-maps.mjs validates many seeds (reachability, fairness, chokepoints, buildability).
import { fbm } from './rng.js';

const smooth = (t) => (t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t));
const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);
const COMPASS = ['East', 'South-East', 'South', 'South-West', 'West', 'North-West', 'North', 'North-East'];

/** Gates for n co-op seats: one per seat, at least 3; two seats get 4 (one each, and two between them). At most 8. */
// The user (2026-12-29): two players get three gates (four was too many for two seats to hold on Veteran).
export const blightGates = (n) => (n <= 2 ? 3 : Math.min(8, n));

/** The sector (of G) seat i stands in front of. */
export const seatSector = (i, n, G) => (n <= 1 ? 0 : Math.round(i * G / n) % G);

/** The wave lane j (in opening order) first opens on: 1 for the first, the last by wave 12. */
export const laneOpens = (j, G) => (j === 0 || G <= 1 ? 1 : 1 + Math.round(j * 11 / (G - 1)));

function segDist(px, pz, ax, az, bx, bz) {
  const dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz || 1;
  const t = clamp(((px - ax) * dx + (pz - az) * dz) / l, 0, 1);
  return Math.hypot(px - ax - dx * t, pz - az - dz * t);
}

/**
 * The plan of a Blight map. n seats, R the battlefield circle (world units), gap the city gap (actionMap), angle0 the
 * plan's bearing, (cx, cz) the map centre. Distances are world units. Sector space: `a` along the gate's bearing, `b` the
 * signed lateral offset (positive clockwise).
 */
export function blightPlan(n, R, gap, angle0, cx, cz) {
  const G = blightGates(n), sg = 2 * Math.PI / G;
  // the seat ring: the starts a little more than the layout branch's minimum gap apart (actionMap: 1.6 city gaps)
  const Rs = n <= 1 ? 0 : Math.max(9, gap * 1.72 / (2 * Math.sin(Math.PI / n)));
  const Rw = clamp(Rs + 31, R * .4, R * .58);           // the wall's centre line
  const wallW = 6;                                       // the wall's half-width (mountain over about 3.2 of it)
  const gateHalf = 5.1;                                  // half the gate's width: ~5-6 hexes across
  const throat = 6;                                      // the gate's cheeks run this far out along the lane
  const Rcoast = R * .89;
  const Rsp = Rw + (Rcoast - Rw) * .74;                  // the lanes' spawns (hive meadows)
  const Rspur = Rw + (Rcoast - Rw) * .62;                // the spurs between the valleys end here
  const Re = Rs + (Rw - wallW - 9 - Rs) * .62;           // inner expansions (behind the wall, between the gates)
  const Rt = (Rw + wallW + throat + Rsp) / 2;            // outlying towns (beyond the gates)
  const valley = Rt * Math.sin(sg / 2) - 4;              // half-width of a valley at the towns, inside the spurs
  const bend = Math.min(9, valley * .34);                // the lane's bend: off the axis at its middle point
  const town = Math.min(valley - 7, bend + 13);          // the town: across the lane from the bend
  const P = (k, a, b) => { const th = angle0 + k * sg, c = Math.cos(th), s = Math.sin(th); return { x: +(cx + a * c - b * s).toFixed(3), z: +(cz + a * s + b * c).toFixed(3) }; };
  const seats = [];
  for (let i = 0; i < n; i++) seats.push(n <= 1 ? { x: +cx.toFixed(3), z: +cz.toFixed(3) } : P(seatSector(i, n, G), Rs, 0));
  const inner = [], outer = [], lanes = [];
  for (let k = 0; k < G; k++) {
    inner.push(P(k + .5, Re, 0));
    outer.push(P(k, Rt, -town));
  }
  // the lanes' opening order: the first faces seat 0, then round the ring alternately (so neighbouring gates open apart)
  const order = [];
  for (let j = 0; j < G; j++) order.push(j % 2 === 0 ? (j / 2) % G : (G - Math.ceil(j / 2)) % G);
  for (let j = 0; j < G; j++) {
    const k = order[j], th = angle0 + k * sg;
    const deg = ((th * 180 / Math.PI) % 360 + 360) % 360;
    lanes.push({
      sector: k, opens: laneOpens(j, G), name: `the ${COMPASS[Math.round(deg / 45) % 8]} Gate`,
      spawn: P(k, Rsp, 0),
      // waypoints from the spawn inward; the last is the gate's inner mouth (horde.js: the gate)
      path: [P(k, (Rsp + Rw + wallW + throat) / 2 + 2, bend), P(k, Rw + wallW + throat + 2, 0), P(k, Rw - wallW - 2.5, 0)],
      width: 3,   // hexes: the half-width of the last stretch (the gate)
    });
  }
  return { G, sg, n, angle0, cx, cz, R, Rs, Rw, wallW, gateHalf, throat, Rcoast, Rsp, Rspur, Re, Rt, bend, town, seats, inner, outer, lanes, seed: 0 };
}

/**
 * The Blight plan's ground at world point (x, z), applied to the generic lowland (e, m) procMaps painted there.
 * `sSeed` is procMaps' sector-space seed. Returns [e, m].
 */
export function blightShape(P, x, z, e, m, sSeed) {
  const dx = x - P.cx, dz = z - P.cz, rr = Math.hypot(dx, dz);
  let rel = Math.atan2(dz, dx) - P.angle0;
  rel = ((rel % P.sg) + P.sg) % P.sg;
  if (rel > P.sg / 2) rel -= P.sg;
  const ad = Math.abs(rel);
  const along = rr * Math.cos(rel), lat = rr * Math.sin(ad), b = rr * Math.sin(rel);   // lat >= 0; b signed
  const latB = rr * Math.sin(Math.max(0, P.sg / 2 - ad));                              // distance to the bisector (the spurs)
  // the wall's line wobbles a little, the same in every sector (sector-space noise, mirror-symmetric)
  const Rw = P.Rw + (fbm(along / 16, lat / 16, sSeed + 41, 2) - .5) * 5;
  const inside = rr < Rw - P.wallW, outside = rr > Rw + P.wallW;
  // ---- the heartland: a faint dome (it drains out through the gates), open ground on each seat's way to its gate
  if (rr < Rw) {
    e += .05 * smooth(1 - rr / Rw);
    // woods for cover between the bases and the wall (not on the ways to the gates, nor on the expansions)
    const belt = smooth((rr - P.Rs - 13) / 5) * smooth((Rw - P.wallW - 3 - rr) / 4);
    m += belt * .42 * smooth((fbm(along / 6, lat / 6, sSeed + 46, 3) - .46) / .1);
    // and knolls in the belt: cover hills and dead ground for a second line behind the gates
    const kn = Math.max(0, fbm(along / 4.5, lat / 4.5, sSeed + 47, 2) - .56) * 1.6;
    if (kn > 0) e = Math.max(e, Math.min(.42, e + kn * belt));
    const dI = Math.hypot(along - P.Re * Math.cos(P.sg / 2), lat - P.Re * Math.sin(P.sg / 2));
    if (dI < 10) m = Math.min(m, .44 + .1 * smooth((dI - 7) / 3));
    const way = segDist(along, b, Math.max(0, P.Rs - 2), 0, Rw - P.wallW, 0);
    if (way < 5) m = Math.min(m, .42 + .1 * smooth((way - 2) / 3));
  }
  // ---- the wilds: rougher, wooded (dead woods under the corruption), knolls and hills, the valleys between the spurs
  if (outside) {
    const k = smooth((rr - Rw - P.wallW) / 8);
    const knoll = Math.max(0, fbm(along / 5.5, lat / 5.5, sSeed + 43, 3) - .5) * 1.15;
    e = Math.max(e, Math.min(.46, e + knoll * k));
    m += k * (.06 + .34 * smooth((fbm(along / 9, lat / 9, sSeed + 44, 3) - .45) / .12));
    // the spurs: a mountain ridge on each bisector from the wall out toward the coast, tapering into hills at its end
    if (rr < P.Rspur + 10) {
      const fade = smooth((P.Rspur + 10 - rr) / 14);
      const sp = smooth(1 - latB / 4.6);
      if (sp > 0) e = Math.max(e, .3 + (.66 - .3) * sp * fade);
    }
  }
  // ---- the wall, its gates and their cheeks
  const dW = Math.abs(rr - Rw);
  let dWall = dW;
  if (lat < P.gateHalf + 5 && rr > Rw) dWall = Math.max(0, rr - Rw - P.throat);   // the cheeks: the wall thickens outward beside the gate
  const ridge = smooth(1 - dWall / P.wallW);
  const open = smooth((lat - P.gateHalf) / 1.1);            // 0 in the gate, 1 beyond its edge
  if (ridge > 0 && open > 0) e = Math.max(e, .3 + (.66 - .3) * ridge * open + (fbm(along / 4, lat / 4, sSeed + 45, 2) - .5) * .04 * ridge);
  // the gate floor: level lowland falling gently outward (water leaves the heartland here), no woods
  const inGate = lat < P.gateHalf + .3 && rr > Rw - P.wallW - 3 && rr < Rw + P.throat + P.wallW + 2;
  if (inGate) {
    const fall = clamp((rr - (Rw - P.wallW)) / (P.wallW * 2 + P.throat), 0, 1);
    e = Math.min(e, .19 - .05 * fall); e = Math.max(e, .1);
    m = Math.min(m, .4);
  }
  // hill platforms either side of the gate's inner mouth (guns over the gate)
  const pf = Math.hypot(along - (Rw - P.wallW - 4), lat - (P.gateHalf + 3.2));
  if (pf < 3.4) e = Math.max(e, .3 + .13 * smooth(1 - pf / 3.4));
  // ---- the lane: open ground from the spawn through the bend to the gate, and the hive meadow at its spawn
  if (outside || rr > Rw) {
    const a0 = P.Rsp, a1 = (P.Rsp + P.Rw + P.wallW + P.throat) / 2 + 2, a2 = P.Rw + P.wallW + P.throat + 2;
    const bb = b;   // signed: the bend is on the same side in every sector (rotational symmetry)
    const dl = Math.min(segDist(along, bb, a0, 0, a1, P.bend), segDist(along, bb, a1, P.bend, a2, 0), segDist(along, bb, a2, 0, Rw, 0));
    const meadow = Math.hypot(along - a0, bb);
    const clear = Math.max(smooth(1 - (dl - 4.8) / 4), smooth(1 - (meadow - 8) / 4));
    if (clear > 0) {
      const ce = clamp(e, .1, .26);
      e = e + (ce - e) * clear;
      m = m + (Math.min(m, .4) - m) * clear;
    }
    // around the outlying town: a clearing
    const dt = Math.hypot(along - P.Rt, bb + P.town);
    if (dt < 11) { const c = smooth(1 - (dt - 7) / 4); e = e + (clamp(e, .12, .26) - e) * c; m = m + (Math.min(m, .44) - m) * c; }
  }
  return [e, m];
}

/** The planned points actionMap levels after erosion: [point, inner, outer, height, dome]. */
export function blightAprons(P) {
  return [
    ...P.inner.map((p) => [p, 6.5, 10, .17, .025]),
    ...P.outer.map((p) => [p, 6.5, 10, .16, .025]),
  ];
}

/** w.layout.blight (saved with the world's generation, read by actionMap): the plan's points. */
export function blightLayout(P) {
  return { gates: P.G, seatRing: +P.Rs.toFixed(3), wall: +P.Rw.toFixed(3), seats: P.seats, inner: P.inner, outer: P.outer,
    lanes: P.lanes.map((l) => ({ name: l.name, opens: l.opens, sector: l.sector, width: l.width, spawn: l.spawn, path: l.path })) };
}

/**
 * The Tide's wilds (the thematic Blight look): how corrupted each hex of a Blight world looks, 0..15, from the saved lane
 * state (horde.js h.lanes: spawns and gates, h.cx / h.cz the defended centre), so a restored match draws the same. Clean
 * inside the wall, greying out beyond it toward the hive meadows (dead woods, ash-grey ground), patchy, never over the
 * heartland. The client lays it under the Mire's own corruption (MireCorruption floor): a look only, nothing in the
 * simulation reads it. `W`, `H` the grid, `elev` (optional) the heights: no wilds on the sea. Returns a Uint8Array (one level per hex) or null.
 */
export function blightWilds(h, W, H, elev = null) {
  if (!h?.lanes?.length) return null;
  const SQ3 = Math.sqrt(3), N = W * H, out = new Uint8Array(N);
  const gate = h.lanes.reduce((a, L) => a + Math.hypot(L.gx - h.cx, L.gz - h.cz), 0) / h.lanes.length;
  const spawn = h.lanes.reduce((a, L) => a + Math.hypot(L.x - h.cx, L.z - h.cz), 0) / h.lanes.length;
  // (the gate point is inside the wall: the wall is ~8.5 out); full grey a little over half way out to the spawns
  const r0 = gate + 12, r1 = r0 + Math.max(7, (spawn - 4 - r0) * .55);
  for (let t = 0; t < N; t++) {
    const q = t % W, r = (t / W) | 0, x = SQ3 * (q + .5 * (r & 1)), z = 1.5 * r;
    let k = smooth((Math.hypot(x - h.cx, z - h.cz) - r0) / (r1 - r0));
    for (const L of h.lanes) { const d = Math.hypot(x - L.x, z - L.z); if (d < 16) k = Math.max(k, smooth(1 - (d - 7) / 9)); }
    if (k <= 0 || elev && elev[t] < 0) continue;   // (land only)
    const patch = .62 + .38 * smooth((fbm(x / 7, z / 7, 5153, 3) - .4) / .2);
    out[t] = Math.round(clamp(k * patch, 0, 1) * 15);
  }
  return out;
}

/** blightWilds as the welcome's defs.BLIGHT_WILDS: base64 of two hexes a byte (hex t in the low nibble when t is even). */
export function blightWildsWire(h, W, H, elev = null) {
  const lv = blightWilds(h, W, H, elev);
  if (!lv) return undefined;
  const b = new Uint8Array((lv.length + 1) >> 1);
  for (let t = 0; t < lv.length; t++) b[t >> 1] |= (t & 1) ? lv[t] << 4 : lv[t];
  return Buffer.from(b).toString('base64');
}
