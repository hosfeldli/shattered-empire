// Procedural RTS battlefields (maps agent, round 1; docs/maps/PROGRESS.md contract 3, docs/maps/DESIGN.md).
//
// A random action map is planned before it is painted. The seats stand on a ring about the map centre, one per sector
// of 360°/n (n = the number of seats, a half-turn for two). Every macro feature (home uplands and woods, the natural
// expansion's apron, ridges and passes, river valleys, lakes, islands, the central objective's ground) is defined once
// in SECTOR SPACE: (a, b), where a runs from the centre out along the seat's own bearing and b >= 0 is the lateral
// distance from that bearing (each sector is mirror-symmetric about its seat's axis). So every seat gets the same
// ground to within the hex sampling, while low-amplitude world-space detail noise keeps it from looking stamped.
// The world is a true circle in world units (the rectangle's extra width is coast and sea), so no seat stands nearer
// the centre than another.
//
// Layouts (gen.layout, 'auto' picks one from the seed and the lobby style):
//   open       rolling fields, scattered woods and knolls; a low rise in the centre
//   lanes      mountain spines between neighbouring seats, broken by hill passes: the centre lane and the flank passes
//   canyons    impassable peak walls between the seats; narrow canyon floors are the only ways through
//   highlands  a central hill plateau walled by cliffs, one ramp facing each seat; uplands behind the starts
//   rivers     a watershed dome in the centre; river valleys run out between the seats to the coast (fordable upstream,
//              wide downstream: the flanks need bridges, the centre does not)
//   lakes      lakes between neighbouring seats and tarns in the home sectors split the approaches
//   islands    every seat holds its own island; causeways join it to the central isle and to its neighbours
// After painting: a few passes of thermal erosion soften every slope below the mountains, a flow-based carve deepens
// valleys where water gathers (so rivers lie in valleys), the planned aprons are levelled again, then the hydrology,
// climate (biome) and terrain classes are computed. The result is `world.layout` (contract 3):
//   { center: {x, z}, angle, ring, symmetry, layout, anchors: [{x, z}], expansions: [{x, z, seat}], lanes: [[{x, z}...]] }
// actionMap.buildActionMap seats start i nearest anchors[i].
// Deterministic per seed (hash and fbm noise, the world's own rng), a few O(N) passes: well under 400 ms on a 232 map.
import { W, H, N } from './constants.js';
import { NB, qOf, rOf } from './hex.js';
import { fbm, hash2 } from './rng.js';
import { MinHeap } from './world.js';
import { SKETCH_GEN, climateOf, forestLevelOf, reliefOf, waterOf } from './sketchMaps.js';
import { blightAprons, blightGates, blightLayout, blightPlan, blightShape } from './blightMaps.js';   // blightmaps (2026-12-29)

// blightmaps (2026-12-29): 'blight' is the Blight world generator (blightMaps.js): a walled co-op heartland, gates and the
// Tide's lanes. Never drawn by 'auto'; a Blight match on a random map uses it unless the host chose another layout
// (ActionGame), and any other match reads it as 'auto'
export const LAYOUTS = Object.freeze(['open', 'lanes', 'canyons', 'highlands', 'rivers', 'lakes', 'islands', 'blight']);
// 'auto' by lobby style: the layouts a style draws from
const BY_STYLE = {
  pangaea: ['open', 'lanes', 'highlands', 'rivers', 'canyons', 'lakes', 'open', 'rivers'],
  continents: ['rivers', 'lanes', 'open', 'lakes', 'highlands'],
  archipelago: ['islands', 'islands', 'lakes'],
  inlandSea: ['lakes', 'rivers', 'islands'],
};
const SQ3 = Math.sqrt(3);
const CX = SQ3 * (W - .5) / 2, CZ = 1.5 * (H - 1) / 2;
/** Test hook: scales the forest masses (0 turns them off, for before / after measurements). */
export const MASS_SCALE = +(globalThis.SE_FOREST_MASS ?? globalThis.process?.env?.SE_FOREST_MASS ?? 1);
/**
 * fb/infra 2026-12-28 (user: "make the default map generator have more interesting ground level height changes"): the open
 * ground's relief, in sector space like every macro feature (every seat gets the same ground). Four fields over the base
 * swells: rolling hills, ridgelines (a ridged field, only where a coarse mask allows), terraces (a broad field stepped into
 * level shelves with short escarpments, so low plateaus and benches read from the camera) and dales (broad, gentle
 * depressions that drain into the valleys). The relief never lifts lowland into the hills class (it tops out in a level
 * plateau just under it) nor sinks it toward the water, fades out where the layout shaped the ground (ridges, passes,
 * cliffs, valleys, lake shores), and every slope it makes stays well inside the wheeled climb limit (a limiter pass after
 * erosion, RELIEF_GRADE). The aprons (starts, expansions, the centre) are levelled after it, as before.
 * Test hook: SE_RELIEF scales it (0 turns it off, the generator as it was: before / after measurements).
 */
export const RELIEF_SCALE = +(globalThis.SE_RELIEF ?? globalThis.process?.env?.SE_RELIEF ?? 1);
/** The steepest step (elevation per hex) the relief may leave between two lowland hexes: about 80 % of the wheeled limit. */
export const RELIEF_GRADE = .135;
const smooth = (t) => (t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t));
const clamp = (v, lo, hi) => (v < lo ? lo : v > hi ? hi : v);

/** The layout a random map draws (gen.layout unless 'auto'). */
export function pickLayout(gen, style, seed) {
  if (gen?.layout && gen.layout !== 'auto' && LAYOUTS.includes(gen.layout)) return gen.layout;
  const pool = BY_STYLE[style] || BY_STYLE.pangaea;
  return pool[Math.floor(hash2(71, 29, seed) * pool.length) % pool.length];
}

/** Paint, erode and finish a random action battlefield into `w` (World.generate for bounded maps). */
export function generateProcedural(w, nCivs, rawGen = null) {
  const gen = { ...SKETCH_GEN, ...(rawGen || {}) };
  const seed = w.seed | 0;
  const style = ['continents', 'pangaea', 'archipelago', 'inlandSea'].includes(w.opts?.style) ? w.opts.style : 'pangaea';
  const layout = pickLayout(gen, style, seed);
  const blight = layout === 'blight';
  const seats = Math.max(1, Math.min(8, nCivs | 0));
  // (a Blight plan's sectors are its gates: every gate sector gets the same ground)
  const n = blight ? blightGates(seats) : Math.max(2, Math.min(8, nCivs | 0));
  const s = 2 * Math.PI / n, half = s / 2;
  const R = 1.5 * (H - 1) / 2 - 9;                       // the battlefield circle (world units), inside a 6-row sea band
  const angle0 = hash2(13, 57, seed) * Math.PI * 2;
  const BP = blight ? blightPlan(seats, R, W <= 64 ? 6.2 : Math.min(13, 8.2 + (W - 80) * .045), angle0, CX, CZ) : null;
  // the start ring: rush distances close to the former generator's (two seats ~68 units apart on a 104 map)
  const Ra = blight ? BP.Rs : R * (n <= 2 ? .5 : n <= 4 ? .55 : n <= 6 ? .58 : .6);
  const rk = reliefOf(gen, seed), water = waterOf(gen), climate = climateOf(gen, seed);   // R13: an auto biome resolves from the seed
  // sector-space positions (a along the seat's bearing, b lateral)
  const Ea = Ra - Math.max(18, R * .2);                  // the natural expansion, toward the centre
  const passAb = n === 2 ? R * .55 : Ra * Math.cos(half) * .98;
  const Ri = Math.min(R * .3, Ra * Math.sin(half) * .78);   // a home island's radius
  const ridgeW = layout === 'canyons' ? 8.5 : 5.2;
  const ridgeH = layout === 'canyons' ? .9 : .66;
  // (canyons: the passes widen on crowded maps, where a narrow cut sends one seat a long way round)
  const passW = layout === 'canyons' ? (n >= 6 ? 5 : 3.4) : 6;
  const r0 = n === 2 ? R * .17 : R * .3;                 // where the boundary spines start (the centre stays open)
  const elev = w.elev, moist = w.moist, temp = w.temp;
  const reliefAdded = RELIEF_SCALE > 0 ? new Float32Array(N) : null;   // fb/infra: what the relief added per hex (the pit guard)
  const sSeed = seed + 4021;                             // sector-space noise
  const wSeed = seed + 9127;                             // world-space detail noise

  for (let i = 0; i < N; i++) {
    const q = qOf(i), r = rOf(i);
    const x = SQ3 * (q + .5 * (r & 1)), z = 1.5 * r;
    const dx = x - CX, dz = z - CZ, rr = Math.hypot(dx, dz);
    let rel = Math.atan2(dz, dx) - angle0;
    rel = ((rel % s) + s) % s;
    if (rel > half) rel -= s;
    const pb = Math.abs(rel);
    // a warp in sector space (symmetric) makes every shape natural without breaking fairness
    let a = rr * Math.cos(pb), b = rr * Math.sin(pb);
    const wa = (fbm(a / 22, b / 22, sSeed + 1, 3) - .5) * 7, wb = (fbm(a / 22, b / 22, sSeed + 2, 3) - .5) * 7;
    a += wa; b = Math.abs(b + wb);
    const rho = rr / R;
    const bd = rr * Math.sin(Math.max(0, half - pb));      // distance to the boundary with the neighbouring sector
    const ab = rr * Math.cos(Math.max(0, half - pb));      // position along that boundary
    // (Blight: the seats stand in some sectors only; the plan's expansions are levelled after erosion)
    let dA = Math.hypot(a - Ra, b);
    if (blight) { dA = 1e9; for (const p of BP.seats) dA = Math.min(dA, Math.hypot(x - p.x, z - p.z)); }
    const dE = blight ? 1e9 : Math.hypot(a - Ea, b), dC = rr;

    // lowland: swells and knolls (cover hills) from sector noise, a little world detail
    const swell = (fbm(a / 14, b / 14, sSeed + 3, 4) - .5) * .14 * Math.min(1.6, rk);
    const knoll = Math.min(.26, Math.max(0, fbm(a / 6.5, b / 6.5, sSeed + 4, 2) - (.66 + (1 - Math.min(2, rk)) * .05)) * 2.6 * Math.min(1.6, rk));
    const detail = (fbm(x / 5, z / 5, wSeed + 1, 3) - .5) * .05;
    let e = .13 + swell + knoll + detail;
    let m = .46 + climate.moist + (fbm(a / 16, b / 16, sSeed + 5, 4) - .5) * .32 + (fbm(x / 7, z / 7, wSeed + 2, 2) - .5) * .04;   // (small: forest edges stay even per seat)

    // decision 2026-12-19 (denser world-gen): woodland patches, broad clustered woods and copses in sector space (every seat
    // the same), by the biome's `wood`; the open ground between them stays open, and the aprons below clear them again
    m += (climate.wood || 0) * smooth((fbm(a / 7.5, b / 7.5, sSeed + 12, 3) - .47) / .14);
    // decision 2026-12-23 (user: "more dense forests around the world"): forest masses, big continuous woods on a coarse field
    // (sector space, every seat the same), by the biome's `mass`. They keep off the seat's lanes (start - expansion - centre,
    // and start - shared pass), so the approaches stay open fields; the aprons below clear the bases and the centre again
    if (climate.mass && !blight) {
      const lane = Math.min(segDist(a, b, Ra, 0, 0, 0), segDist(a, b, Ra, 0, passAb * Math.cos(half), passAb * Math.sin(half)));
      m += climate.mass * MASS_SCALE * smooth((fbm(a / 12, b / 12, sSeed + 14, 3) - .43) / .16) * smooth((lane - 2.5) / 3.5);
    }
    // home uplands behind each seat (a view over the base, cover on the back approaches)
    const up = Math.hypot((a - (Ra + R * .2)) / 1.4, b / 2.2);
    if (up < 14 && !blight) e = Math.max(e, .26 + .15 * smooth(1 - up / 14) + (fbm(a / 5, b / 5, sSeed + 6, 2) - .5) * .06);
    // home woods on both flanks of the start and a copse by the natural expansion
    const wood = Math.hypot(a - (Ra - R * .03), b - R * .13);
    if (wood < 11 && !blight) m += .3 * smooth(1 - wood / 11);
    const copse = Math.hypot(a - Ea, b - 13);
    if (copse < 7 && !blight) m += .26 * smooth(1 - copse / 7);

    const eLow = e;   // fb/infra: the ground before the layout shaped it (the relief fades where the layout changed it)
    // ---- the layout
    if (blight) {
      [e, m] = blightShape(BP, x, z, e, m, sSeed);
    } else if (layout === 'lanes' || layout === 'canyons') {
      if (ab > r0 && ab < R * .95) {
        const inPass = Math.abs(ab - passAb) < passW + 2 || (n === 2 && ab < R * .17);
        let h = ridgeH + (fbm(a / 4, b / 4, sSeed + 7, 2) - .5) * .1;
        if (inPass) h = layout === 'canyons' ? .2 : .42;
        const fade = smooth((ab - r0) / 6) * smooth((R * .95 - ab) / 6);
        const width = ridgeW * (inPass && layout === 'canyons' ? 1.4 : 1);
        if (bd < width) e = Math.max(e, .3 + (h - .3) * smooth(1 - bd / width) * fade);
        else if (bd < width + 5) e = Math.max(e, .3 * smooth(1 - (bd - width) / 5) * fade + e * (1 - fade));
        if (inPass && layout === 'canyons' && bd < width) e = Math.min(e, .22);
      }
      // canyons: the seat's own spurs funnel the way out toward the passes and the centre
      if (layout === 'canyons' && n >= 3) { const sp = Math.hypot(a - Ra * .62, b - Ra * .62 * Math.tan(half) * .5); if (sp < 5) e = Math.max(e, .3 + .25 * smooth(1 - sp / 5)); }
    } else if (layout === 'highlands') {
      const Rp = R * .28;
      if (dC < Rp) e = Math.max(e, .38 + (fbm(a / 5, b / 5, sSeed + 8, 2) - .5) * .05);
      // the cliff ring, broken by a ramp facing each seat
      const ring = Math.abs(dC - Rp);
      if (ring < 4.2 && b > 6.5) e = Math.max(e, .3 + .42 * smooth(1 - ring / 4.2));
      if (b <= 6.5 && dC > Rp - 4 && dC < Rp + 10) e = Math.max(e, .18 + .2 * smooth(1 - (dC - (Rp - 4)) / 14));
      // hill spurs between the seats
      if (bd < 6 && ab > Rp + 4 && ab < R * .8) e = Math.max(e, .3 + .14 * smooth(1 - bd / 6) * smooth((ab - Rp - 4) / 8));
      m -= dC < Rp ? .12 : 0;
    } else if (layout === 'rivers') {
      // a watershed dome in the middle drains out along the sector boundaries
      if (dC < R * .22) e = Math.max(e, .16 + .12 * smooth(1 - dC / (R * .22)));
      if (bd < 9 && ab > R * .12) {
        const floor = .045 + (1 - rho) * .07;
        e = Math.min(e, floor + (e - floor) * smooth(bd / 9));
        m += .12 * smooth(1 - bd / 9);
      }
      // spurs either side of each valley keep it a valley
      if (bd > 9 && bd < 15 && ab > R * .3) e = Math.max(e, .2 + .08 * smooth(1 - Math.abs(bd - 12) / 3));
    } else if (layout === 'lakes') {
      const lk = Math.hypot(ab - R * .5, bd) / (R * .085);
      if (lk < 1.4) e = Math.min(e, -.14 + (.14 + e) * smooth((lk - .75) / .65));
      const tarn = Math.hypot(a - (Ra - R * .12), b - R * .22) / (R * .035);
      if (tarn < 1.5) e = Math.min(e, -.1 + (.1 + e) * smooth((tarn - .7) / .8));
      // the lakes already wet the land around them (climate, hydrology): open lake country, not a forest
      m -= .05;
    } else if (layout === 'islands') {
      // sea everywhere but the islands and their causeways
      let land = Math.max(smooth(1 - (dA - Ri) / 5), smooth(1 - (dC - R * .18) / 5));
      const toCentre = segDist(a, b, Ra - Ri * .7, 0, R * .14, 0);
      land = Math.max(land, smooth(1 - (toCentre - 2.6) / 2));
      // to the neighbour: a causeway from the island toward the shared boundary point
      const bx = passAb * Math.cos(half), bz = passAb * Math.sin(half);
      const toNb = segDist(a, b, Ra - Ri * .2, Ri * .55, bx, bz);
      land = Math.max(land, smooth(1 - (toNb - 2.6) / 2));
      e = -.26 + (e + .26) * land;
      if (land > .4 && land < .95 && e > 0) e = Math.min(e, .09);
    } else {
      // open: a low rise in the centre and more scattered woods
      if (dC < R * .16) e = Math.max(e, .18 + .1 * smooth(1 - dC / (R * .16)));
      m += (fbm(a / 9, b / 9, sSeed + 9, 3) - .5) * .18;
    }

    // fb/infra: the open ground's relief (RELIEF_SCALE)
    if (RELIEF_SCALE > 0 && layout !== 'islands') {
      const k = RELIEF_SCALE * Math.min(1.5, rk);
      // (fbm sits mostly within .5 +- .15: each field is scaled from that spread)
      const roll = (fbm(a / 7.5, b / 7.5, sSeed + 21, 3) - .5) * .5;
      // ridgelines: narrow crests where a broad field crosses its middle value, only where a coarse mask allows
      const rn = fbm(a / 13, b / 13, sSeed + 22, 3);
      const ridge = .14 * smooth(1 - Math.abs(rn - .5) / .05) * smooth((fbm(a / 21, b / 21, sSeed + 23, 2) - .47) / .1);
      // terraces: level shelves a step (.07) apart, each ending in a short escarpment
      const tf = (fbm(a / 17, b / 17, sSeed + 24, 3) - .5) * 11, step = Math.floor(tf), fr = tf - step;
      const terrace = (step + smooth((fr - .86) / .14) + .4) * .07;   // (+.4: the floor of a centred field averages -.4 steps)
      const dale = -.08 * smooth((fbm(a / 15, b / 15, sSeed + 25, 2) - .55) / .1);
      const shaped = Math.abs(e - eLow);
      const rel = (roll + ridge + terrace + dale + .004) * k * (1 - smooth(shaped / .08));
      if (e < .34 && e > .02) { const e0 = e; e = clamp(e + rel, Math.min(e, .05), Math.max(e, .335)); reliefAdded[i] = e - e0 || 1e-6; }
    }
    // the planned aprons: the start, its natural expansion and the centre stand on level, dry, open ground
    if (dA < 15) { e = e + (.15 - e) * smooth(1 - (dA - 9) / 6); if (dA < 10) m = Math.min(m, .44); }
    if (dE < 10) { e = e + (.15 - e) * smooth(1 - (dE - 6) / 4); if (dE < 7) m = Math.min(m, .45); }
    if (layout !== 'highlands' && dC < 12) { e = e + (.16 - e) * smooth(1 - (dC - 7) / 5); if (dC < 8) m = Math.min(m, .45); }

    // the coast: the battlefield circle falls into the sea (headlands and bays from sector noise)
    const coastAt = R * (.9 + (fbm(a / 18, b / 18, sSeed + 10, 3) - .5) * .12);
    if (rr > coastAt) e = e - (e + .42) * smooth((rr - coastAt) / (R * .1));
    elev[i] = e;
    moist[i] = clamp(m, 0, 1);
    w.stab[i] = 1; w.rate[i] = 0; w.plate[i] = 0;
    w.river[i] = 0; w.lake[i] = 0; w.res[i] = 0; w.soil[i] = 0;
  }
  // the rectangle's outer rows and columns end in deep sea (the client's ocean meets it)
  for (let i = 0; i < N; i++) {
    const edge = Math.min(qOf(i), W - 1 - qOf(i), rOf(i), H - 1 - rOf(i));
    if (edge < 4) { const c = 1 - edge / 4; elev[i] = Math.min(elev[i], -.55 * c * c); }
  }

  // ---- erosion: thermal (softens slopes below the mountains), then a flow carve (valleys where water gathers)
  const delta = new Float32Array(N);
  for (let pass = 0; pass < 3; pass++) {
    delta.fill(0);
    for (let i = 0; i < N; i++) {
      const e = elev[i];
      if (e < 0 || e > .52) continue;
      for (let k = 0; k < 6; k++) {
        const j = NB[i * 6 + k];
        if (j < 0 || elev[j] < 0 || elev[j] > .52) continue;
        const d = e - elev[j];
        if (d > .07) { const mv = (d - .07) * .12; delta[i] -= mv; delta[j] += mv; }
      }
    }
    for (let i = 0; i < N; i++) elev[i] += delta[i];
  }
  // fb/infra: the relief's slopes stay inside the wheeled climb limit (two lowland hexes, both under the hills class)
  if (RELIEF_SCALE > 0) { limitLowlandGrade(elev, RELIEF_GRADE); guardReliefPits(elev, reliefAdded, .6 * .045 / (water.lake || 1)); }
  const nonSea = countLand(elev);
  w.noRivers = !gen.rivers || water.dry; w.noLakes = !gen.lakes || water.dry;
  // (blightmaps: fewer, smaller streams: the heartland drains through its gates, and rivers would carve up the bases)
  w.flowScale = water.flow / Math.min(5, Math.max(1, nonSea / 2600)) * (layout === 'rivers' ? 1.25 : blight ? .6 : 1);
  w.lakeScale = water.lake;
  w.recomputeHydrology(true);
  for (let i = 0; i < N; i++) {
    const e = elev[i];
    if (e <= .02 || e > .5 || w.flow[i] < 14) continue;
    elev[i] = Math.max(.02, e - Math.min(.07, .011 * Math.log2(1 + w.flow[i] / 14)));
  }
  if (RELIEF_SCALE > 0) guardReliefPits(elev, reliefAdded, .6 * .045 / (water.lake || 1));   // fb/infra: and again once the valleys are carved

  // ---- the plan, in world coordinates; the aprons are levelled again after erosion
  const at = (k, aa, bb) => {
    const th = angle0 + k * s, c = Math.cos(th), sn = Math.sin(th);
    return { x: +(CX + aa * c - bb * sn).toFixed(3), z: +(CZ + aa * sn + bb * c).toFixed(3) };
  };
  const anchors = [], expansions = [], lanes = [];
  for (let k = 0; k < n && !blight; k++) {
    anchors.push(at(k, Ra, 0));
    expansions.push({ ...at(k, Ea, 0), seat: k });
    lanes.push([at(k, Ra, 0), at(k, Ea, 0), { x: +CX.toFixed(3), z: +CZ.toFixed(3) }]);
    // toward the next seat clockwise, through the shared boundary point (the pass, ford or causeway)
    lanes.push([at(k, Ra, 0), at(k, passAb * Math.cos(half), passAb * Math.sin(half)), at(k + 1, Ra, 0)]);
  }
  const level = (p, inner, outer, h, dome = .025) => {
    const r2 = outer * outer;
    const q0 = Math.floor((p.x - outer) / SQ3) - 1, q1 = Math.ceil((p.x + outer) / SQ3) + 1;
    const rA = Math.max(0, Math.floor((p.z - outer) / 1.5) - 1), rB = Math.min(H - 1, Math.ceil((p.z + outer) / 1.5) + 1);
    for (let r = rA; r <= rB; r++) for (let q = Math.max(0, q0); q <= Math.min(W - 1, q1); q++) {
      const i = r * W + q, x = SQ3 * (q + .5 * (r & 1)), z = 1.5 * r, d2 = (x - p.x) ** 2 + (z - p.z) ** 2;
      if (d2 > r2) continue;
      // a faint dome (+.025 at the centre, more for a start) sheds water around the apron, so no stream settles through a city's ring
      const dd = Math.sqrt(d2), k = smooth(1 - (dd - inner) / (outer - inner));
      if (elev[i] >= 0) elev[i] += (h + dome * (1 - dd / outer) - elev[i]) * k;
    }
  };
  // the start apron is a low dome (+.06): the home uplands behind it drain round the city, not through its ring
  if (blight) { anchors.push(...BP.seats); for (const [p, i0, o0, h0, d0] of blightAprons(BP)) level(p, i0, o0, h0, d0); }
  for (const p of anchors) level(p, 9.5, 15, .17, .06);
  for (const p of expansions) level(p, 6.5, 10, .15);
  if (layout !== 'highlands') level({ x: CX, z: CZ }, 7, 12, .16);

  if (RELIEF_SCALE > 0) guardReliefPits(elev, reliefAdded, .6 * .045 / (water.lake || 1));   // fb/infra: and once the aprons are level
  // blightmaps: a Blight world holds no lakes: a walled heartland is a basin, and a lake in a gate or a lane would close it
  // (every hollow is raised until it holds at most .02: a dip, not a lake; the water runs out through the gates)
  if (blight) for (let pass = 0; pass < 4; pass++) {
    const depth = pitDepth(elev);
    let raised = 0;
    for (let i = 0; i < N; i++) if (elev[i] >= 0 && depth[i] > .02) { elev[i] += depth[i] - .02; raised++; }
    if (!raised) break;
  }
  // ---- climate (biome), hydrology, classes
  for (let i = 0; i < N; i++) {
    const q = qOf(i), r = rOf(i);
    temp[i] = clamp(.62 + climate.temp - Math.max(0, elev[i]) * .45 + (fbm(q / 30, r / 30, wSeed + 5, 3) - .5) * .12, 0, 1);
  }
  w.climate = climate;
  w.forestLevel = forestLevelOf(gen);
  w.recomputeHydrology(true);
  for (let i = 0; i < N; i++) { w.terr[i] = 255; w.classify(i); }
  w.style = style;
  w.layoutName = layout;
  w.layout = { center: { x: +CX.toFixed(3), z: +CZ.toFixed(3) }, angle: +angle0.toFixed(5), ring: +Ra.toFixed(3), symmetry: n, layout, anchors, expansions, lanes,
    ...(blight && { blight: blightLayout(BP) }) };
  w.volcanoes = []; w.riftTiles = []; w.faultTiles = [];
  w.placeResources(w.rng);
  w.moveRiverResources();
  w.starts = []; w.fairness = [];
  w.wiped.clear(); w.dirty.clear();
  return w;
}

function segDist(px, pz, ax, az, bx, bz) {
  const dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz || 1;
  const t = clamp(((px - ax) * dx + (pz - az) * dz) / l, 0, 1);
  return Math.hypot(px - ax - dx * t, pz - az - dz * t);
}

/** Pull apart-lying lowland neighbours together until no step between two lowland hexes exceeds `grade` (a few sweeps). */
function limitLowlandGrade(elev, grade) {
  const low = (v) => v > .02 && v < .34;
  for (let pass = 0; pass < 6; pass++) {
    let moved = 0;
    for (let i = 0; i < N; i++) {
      if (!low(elev[i])) continue;
      for (let k = 0; k < 3; k++) {
        const j = NB[i * 6 + k];
        if (j < 0 || !low(elev[j])) continue;
        const d = elev[i] - elev[j];
        if (Math.abs(d) <= grade) continue;
        const mv = (Math.abs(d) - grade) * .5 * Math.sign(d);
        elev[i] -= mv; elev[j] += mv; moved++;
      }
    }
    if (!moved) break;
  }
}

/** Water depth a depression would hold (priority flood from the sea and the map edge): filled level minus the ground. */
function pitDepth(elev) {
  const filled = new Float32Array(N), done = new Uint8Array(N), heap = new MinHeap();
  for (let i = 0; i < N; i++) {
    const q = qOf(i), r = rOf(i);
    if (elev[i] < 0 || q === 0 || r === 0 || q === W - 1 || r === H - 1) { filled[i] = elev[i]; done[i] = 1; heap.push(i, elev[i]); }
  }
  while (heap.size) {
    const i = heap.pop();
    for (let k = 0; k < 6; k++) {
      const n = NB[i * 6 + k]; if (n < 0 || done[n]) continue;
      done[n] = 1; filled[n] = Math.max(elev[n], filled[i] + 1e-5); heap.push(n, filled[n]);
    }
  }
  for (let i = 0; i < N; i++) filled[i] -= elev[i];
  return filled;
}

/**
 * fb/infra: the relief must not drown the open ground. A dale or a terrace basin is a closed hollow; deeper than the
 * hydrology's lake threshold (.045) it would become a lake, a new obstacle on the approaches. Hollows the relief deepened
 * are raised until they hold at most .03 (a dip, not a lake), never above the ground the layout itself painted there.
 */
function guardReliefPits(elev, added, hold = .03) {
  // the hollows the ground had without the relief keep their depth (their lakes are the layout's)
  // (measured once, on the first call: the painted ground less the relief; the carve and the aprons come later)
  let before = guardReliefPits.before;
  if (!before || before.length !== N || guardReliefPits.seedOf !== added) {
    const plain = new Float32Array(N);
    for (let i = 0; i < N; i++) plain[i] = elev[i] - added[i];
    before = guardReliefPits.before = pitDepth(plain); guardReliefPits.seedOf = added;
  }
  for (let pass = 0; pass < 3; pass++) {
    const depth = pitDepth(elev);
    let raised = 0;
    for (let i = 0; i < N; i++) {
      if (elev[i] < 0) continue;
      const lift = depth[i] - Math.max(hold, before[i]);
      if (lift > 1e-4) { elev[i] += lift; raised++; }
    }
    if (!raised) break;
  }
}

function countLand(elev) { let n = 0; for (let i = 0; i < N; i++) if (elev[i] >= 0) n++; return n; }
