// Roads-art capture scenario (sandbox only, 2026-12-13): lays a small road network round the river nearest the sandbox
// centre so the road and bridge art can be judged in game without building roads by hand. Dev staging only: it uses
// the ordinary road network (RoadNet.set), so every road and bridge is real gameplay data with real condition, and no
// road or bridge rule changes. Layout: a paved trunk road across the river (an operational bridge), a dirt track
// crossing it at a crossroads on the near bank, a timber crossing upstream left damaged (cond 30), a paved crossing
// downstream destroyed (cond 0), and a railway crossing further along.
import { N, T, isWater } from './constants.js';
import { NB } from './hex.js';
import { RoadNet } from './roads.js';
import { centerOf, distance, tileAt, wrapX } from './actionNavigation.js';

const dry = (w, t) => t >= 0 && !isWater(w.terr[t]) && !w.river[t] && w.terr[t] !== T.PEAK;

function along(w, t, dx, dz, steps, step = 1.5) {
  const c = centerOf(t), out = [];
  for (let i = 0; i <= steps; i++) out.push(tileAt(wrapX(c.x + dx * i * step), c.z + dz * i * step));
  return out;
}

/** A line of hexes from bank to bank through river hex t, perpendicular to the river there. */
function crossing(w, t, reach) {
  let fx = 0, fz = 0;
  const c = centerOf(t);
  for (let d = 0; d < 6; d++) {
    const n = NB[t * 6 + d];
    if (n < 0 || !w.river[n]) continue;
    const p = centerOf(n), s = (d === w.flowDir[t]) ? 1 : -1;
    fx += (p.x - c.x) * s; fz += (p.z - c.z) * s;
  }
  const l = Math.hypot(fx, fz) || 1;
  const px = -fz / l, pz = fx / l;   // across the flow
  const a = along(w, t, px, pz, reach, .87), b = along(w, t, -px, -pz, reach, .87);
  if (!dry(w, a[reach]) || !dry(w, b[reach])) return null;
  return { line: RoadNet.densify([...b.reverse(), ...a.slice(1)]), flow: { x: fx / l, z: fz / l }, across: { x: px, z: pz } };
}

// worldart 2026-12-23: `kinds` ([road type, condition] per further crossing) lets the bridge captures ('fbbridges') lay
// intact timber and paved crossings instead of the damaged and destroyed ones.
// fb/infra: `accept` (optional) limits the river hexes considered (the 'fbinfra' staging bridges deep rivers).
export function stageRoads(game, center, kinds = [[1, 30], [2, 0], [4, 100]], accept = null) {
  const w = game.world;
  // river hexes near the centre, nearest first, whose crossing reaches dry land within 4 hexes on both sides
  const rivers = [];
  for (let t = 0; t < N; t++) if (w.river[t] && !isWater(w.terr[t]) && (!accept || accept(t))) rivers.push(t);
  rivers.sort((a, b) => distance(centerOf(a), center) - distance(centerOf(b), center));
  let main = null, at = -1;
  for (const t of rivers.slice(0, 400)) { const c = crossing(w, t, 4); if (c) { main = c; at = t; break; } }
  if (!main) return { error: 'no river crossing near the centre' };
  const set = (line, type, cond = 100) => { for (let i = 1; i < line.length; i++) if (NB.subarray(line[i - 1] * 6, line[i - 1] * 6 + 6).includes(line[i])) game.roads.set(line[i - 1], line[i], type, cond); };
  set(main.line, 2);
  // a dirt track crossing the trunk road three hexes before the river
  const cross = main.line[Math.max(0, main.line.indexOf(at) - 3)];
  const track = RoadNet.densify([...along(w, cross, main.flow.x, main.flow.z, 4).reverse(), ...along(w, cross, -main.flow.x, -main.flow.z, 4).slice(1)]).filter((t) => dry(w, t));
  set(track, 1);
  // more crossings along the river: timber (damaged), paved (destroyed), rail
  const found = [];
  const seen = new Set(main.line);
  for (const t of rivers.slice(0, 600)) {
    if (found.length >= kinds.length) break;
    if (distance(centerOf(t), centerOf(at)) < 3.2 * (found.length + 1) || seen.has(t)) continue;
    const c = crossing(w, t, 3);
    if (!c || c.line.some((x) => seen.has(x))) continue;
    if (found.some((f) => distance(centerOf(f.at), centerOf(t)) < 3.2)) continue;
    found.push({ at: t, line: c.line });
    for (const x of c.line) seen.add(x);
  }
  found.forEach((f, i) => set(f.line, kinds[i][0], kinds[i][1]));
  return { bridge: at, crossings: found.map((f, i) => ({ tile: f.at, type: kinds[i][0], cond: kinds[i][1] })) };
}
