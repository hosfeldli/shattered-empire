// Map-builder sketches (the Unity menu's Map builder, map id 'custom'). A sketch is a coarse paint of the
// battlefield, not the final map: a grid of four classes (ocean, land, mountain, hills) over the whole world
// rectangle plus the bases the player placed. The world generator honours the classes and fills in the
// rest naturally: noisy coastlines and beaches, rolling lowland and knolls, foothills rising into the
// painted ranges with peaks in their hearts, then the normal climate, hydrology (rivers and lakes),
// forests, resources (world.finishTerrain), and cities, outposts and roads around the placed bases
// (actionMap.buildActionMap). Every placed base is a start; with fewer players than bases the spare
// ones stay neutral city ruins (the seating is chooseStarts over sketchMetrics, which the client's lobby
// preview reproduces exactly from the sketch alone).
//
// Wire format (create { map: 'custom', sketch } and the lobby's { t: 'map', map: 'custom', sketch }):
//   { v: 1, name, size: 'small'|'medium'|'large'|'huge', w, h, cells, bases: [[u, v], ...] }
//   cells: run-length rows of the grid, row-major from the north-west corner: a class letter
//          (o ocean, l land, m mountain, h hills) followed by its run length, e.g. "o130l60m4h3o2..." (sum = w * h).
//          'h' (HILLS_MOUNTAINS, 2026-11-19) is new; older sketches use only o / l / m and load unchanged.
//   gen (optional, Ticket 4 2026-11-20): generation options, only the values that differ from SKETCH_GEN (see there):
//          forest coverage, dense forest, season and tree height, hill height and gradient, the style of the neutral ruins,
//          and the standard generation steps turned on or off (rivers, lakes, neutral cities, outposts, supply caches,
//          base streets, power supplies). Absent: the standard generator (older sketches load unchanged).
//   pois (optional, Ticket 4): up to SKETCH_LIMITS.maxPois hand-placed points of interest [u, v, kind]: a neutral city
//          ('city'), an outpost (OUTPOST_TYPES: 'supply', 'energy', 'radar', 'repair', 'defense'), a supply cache ('cache')
//          or a power supply ('power', an energy cache); on land or hills (a city or outpost not on a mountain either).
//   bases: 2..8 normalised [u, v] points (u west → east, v north → south), on land, hills or (older sketches) a
//          mountain: painted mountain within BASE_CLEAR cells of a base is generated as hills, so no start is walled in.
// Painted mountains become MOUNTAIN / PEAK hexes (impassable to every ground unit: actionNavigation.isMountain); painted
// hills become HILLS hexes (passable, infantry slower: actionNavigation.HILL_PACE), rolling high ground below the ranges.
// Grid cell (col, row) covers u ∈ [col / w, (col + 1) / w) and v ∈ [row / h, (row + 1) / h), like the
// lobby preview grid (actionMap.mapPreview).
import { W, H, N } from './constants.js';
import { fbm, hash2 } from './rng.js';
import { pointUV } from './authoredMaps.js';

export const SKETCH_SIZES = { small: 104, medium: 152, large: 208, huge: 232 };   // = matches.js ACTION_SIZES
export const SKETCH_LIMITS = { minGrid: 16, maxGrid: 128, minBases: 2, maxBases: 8, maxCells: 40000, name: 32, maxPois: 24 };
/**
 * Ticket 4: the generation options of a sketch (`gen`) and their standard values. Numbers are validated to their range,
 * choices to their list. What each one does:
 *   forest      0..2   forest coverage (0 none, 1 standard: world.classify's moisture threshold, forestLevelOf)
 *   dense       off | normal | thick   §30 dense forest cores (actionMap.markDenseForest; thick: wider lanes, larger groves)
 *   season      summer | autumn | winter | spring   tree colours (client only: defs.MAP_STYLE)
 *   treeHeight  0.6..1.6   tree size (client only: defs.MAP_STYLE)
 *   hillHeight  0..1   how high painted hills rise (always below mountain height: HILLS ground stays passable)
 *   hillGradient 0..1  how steeply they rise (0 a long gentle climb, 1 a short steep one)
 *   ruins       mixed | city | residential | farm   the kind of the generated neutral city ruins
 *   rivers, lakes, cities, outposts, caches, streets   booleans: rivers and lakes (hydrology), generated neutral
 *               cities, generated outposts, the supply caches beside the cities, the starting bases' compound streets
 *   power       0..3   power supplies (energy caches appearing over time, actionEconomy ENERGY_CACHES): 0 none, 1 standard
 * Maps round 1 (2026-12-12, docs/maps/PROGRESS.md contract 2):
 *   biome       auto | temperate | boreal | wetland | highland | autumn   moisture / temperature bias (climateOf:
 *               world.climate, read by world.finishTerrain); highland also roughens the lowland; boreal turns a summer season
 *               to winter. R13 (feedback 2026-12-18): 'auto', the default, picks one of RANDOM_BIOMES from the world seed
 *               (biomeOf), so random, sketched and catalog maps come up temperate, autumn or boreal tundra.
 *               fb/cleanup (2026-12-22, user: "remove the desert biome, it's too different and looks too bad"): the rocky
 *               desert ('arid') is gone. An old sketch, lobby setting or save that names it is read as temperate
 *               (RETIRED_BIOMES), and the world generator no longer makes desert terrain (world.classify)
 *   water       0..2   river and lake amount (waterOf: world.flowScale / world.lakeScale; 0 dry: no rivers, no lakes)
 *   relief      0..2   roughness of the lowland (swells, knolls; 0 flat, 1 standard)
 *   layout      auto | open | lanes | highlands | rivers | lakes | islands | canyons | blight   procedural random maps only (procMaps.js; blight: Blight matches)
 */
export const SKETCH_GEN = Object.freeze({ forest: 1, dense: 'normal', season: 'summer', treeHeight: 1, hillHeight: .5, hillGradient: .5,
  ruins: 'mixed', rivers: true, lakes: true, cities: true, outposts: true, caches: true, streets: true, power: 1,
  biome: 'auto', water: 1, relief: 1, layout: 'auto' });
const GEN_RANGE = { forest: [0, 2], treeHeight: [.6, 1.6], hillHeight: [0, 1], hillGradient: [0, 1], power: [0, 3], water: [0, 2], relief: [0, 2] };
const GEN_CHOICES = { dense: ['off', 'normal', 'thick'], season: ['summer', 'autumn', 'winter', 'spring'], ruins: ['mixed', 'city', 'residential', 'farm'],
  biome: ['auto', 'temperate', 'boreal', 'wetland', 'highland', 'autumn'], layout: ['auto', 'open', 'lanes', 'highlands', 'rivers', 'lakes', 'islands', 'canyons', 'blight'] };
/**
 * Maps round 1: each biome's bias of the world's moisture and temperature fields (added after finishTerrain computes them;
 * moisture drives forest and marsh, temperature snow and tundra). Temperate: no bias (today's worlds).
 * Decision 2026-12-19 ("make sure world-gen is more dense"): `wood` is the moisture added inside woodland patches (procMaps,
 * world.finishTerrain): broad clustered woods and copses, with the open ground between them left open (roads, bases, armour).
 * Decision 2026-12-23 (user: "there should be more dense forests around the world"): `mass` is the moisture added inside
 * the forest masses, big continuous woodland bodies on a coarser field than the patches; the lanes between the seats and
 * the aprons stay open (procMaps), so armies keep their approaches and room to manoeuvre.
 */
export const BIOME_CLIMATE = Object.freeze({
  temperate: Object.freeze({ moist: 0, temp: 0, wood: .065, mass: .24 }),
  boreal: Object.freeze({ moist: .04, temp: -.25, wood: .05, mass: .17 }),   // R13: the open uplands behind the starts turn to tundra (snowfields)
  wetland: Object.freeze({ moist: .16, temp: .02, wood: .04, mass: .08 }),
  highland: Object.freeze({ moist: -.05, temp: -.1, wood: .05, mass: .12 }),
  autumn: Object.freeze({ moist: .04, temp: -.05, wood: .045, mass: .17 }),   // R13: lots of trees (the user's "temperate with patches of autumn colour")
});
/** fb/cleanup (2026-12-22): retired biome ids and what they now read as (sketches, lobby settings and saves that still name them). */
export const RETIRED_BIOMES = Object.freeze({ arid: 'temperate' });
/** Ticket 4: the kinds of hand-placed points of interest. */
export const POI_KINDS = Object.freeze(['city', 'supply', 'energy', 'radar', 'repair', 'defense', 'cache', 'power']);
const CLASS = 'olmh';   // 0 ocean, 1 land, 2 mountain, 3 hills
export const SKETCH_CLASS = Object.freeze({ ocean: 0, land: 1, mountain: 2, hills: 3 });
// HILLS_MOUNTAINS: painted mountain within this many cells of a base is generated as hills (older sketches allowed bases
// on mountain cells; mountains are impassable now)
const BASE_CLEAR = 2.2;
/** Ground units can cross this class (land or hills): sketchMetrics walks it, and it counts towards the land share. */
const walkable = (c) => c === 1 || c === 3;

const fail = (why) => { throw new Error(`Map sketch: ${why}`); };

/** Run-length encoding of a class grid (Uint8Array of 0..3). */
export function encodeCells(grid) {
  let out = '';
  for (let i = 0; i < grid.length;) {
    let j = i;
    while (j < grid.length && grid[j] === grid[i]) j++;
    out += CLASS[grid[i]] + (j - i);
    i = j;
  }
  return out;
}

/** Decode a run-length cell string into a grid of n cells; throws on anything malformed. */
export function decodeCells(cells, n) {
  if (typeof cells !== 'string' || !cells.length || cells.length > SKETCH_LIMITS.maxCells) fail('cells must be a run-length string');
  const grid = new Uint8Array(n);
  let k = 0;
  const re = /([olmh])(\d{1,6})/y;
  let at = 0;
  while (at < cells.length) {
    re.lastIndex = at;
    const m = re.exec(cells);
    if (!m) fail('cells hold an unknown class or run');
    const run = +m[2];
    if (run < 1 || k + run > n) fail('cell runs do not add up to the grid');
    grid.fill(CLASS.indexOf(m[1]), k, k + run);
    k += run; at = re.lastIndex;
  }
  if (k !== n) fail('cell runs do not add up to the grid');
  return grid;
}

const cellOf = (sk, u, v) => Math.min(sk.h - 1, Math.max(0, Math.floor(v * sk.h))) * sk.w + Math.min(sk.w - 1, Math.max(0, Math.floor(u * sk.w)));

/**
 * Validate and canonicalise a sketch from a client (lobby host or New Skirmish). Returns a fresh object
 * holding only the known fields (the grid re-encoded, base points rounded); throws a readable Error.
 */
export function parseSketch(raw) {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) fail('missing');
  const { minGrid, maxGrid, minBases, maxBases, name: nameMax } = SKETCH_LIMITS;
  const w = raw.w, h = raw.h;
  if (!Number.isInteger(w) || !Number.isInteger(h) || w < minGrid || h < minGrid || w > maxGrid || h > maxGrid) fail(`the grid must be ${minGrid}..${maxGrid} cells a side`);
  const size = typeof raw.size === 'string' && Object.hasOwn(SKETCH_SIZES, raw.size) ? raw.size : null;
  if (!size) fail('unknown map size');
  const grid = decodeCells(raw.cells, w * h);
  let land = 0;
  for (const c of grid) if (walkable(c)) land++;
  if (land < grid.length * .08) fail('paint more land (at least a tenth of the map)');
  if (!Array.isArray(raw.bases) || raw.bases.length < minBases || raw.bases.length > maxBases) fail(`place ${minBases} to ${maxBases} bases`);
  const sk = { v: 1, name: '', size, w, h, cells: encodeCells(grid), bases: [] };
  for (const b of raw.bases) {
    const u = Array.isArray(b) ? b[0] : b?.u, v = Array.isArray(b) ? b[1] : b?.v;
    if (typeof u !== 'number' || typeof v !== 'number' || !Number.isFinite(u) || !Number.isFinite(v) || u < 0 || u > 1 || v < 0 || v > 1) fail('a base is off the map');
    const p = [+Math.min(.98, Math.max(.02, u)).toFixed(4), +Math.min(.98, Math.max(.02, v)).toFixed(4)];
    if (grid[cellOf(sk, p[0], p[1])] === 0) fail('a base stands in the sea');
    sk.bases.push(p);
  }
  // Ticket 4: generation options and hand-placed points of interest (both optional)
  const gen = parseGen(raw.gen);
  if (gen) sk.gen = gen;
  if (raw.pois != null) {
    if (!Array.isArray(raw.pois)) fail('pois must be a list of points');
    if (raw.pois.length > SKETCH_LIMITS.maxPois) fail(`place at most ${SKETCH_LIMITS.maxPois} points of interest`);
    const pois = [];
    for (const p of raw.pois) {
      const u = Array.isArray(p) ? p[0] : p?.u, v = Array.isArray(p) ? p[1] : p?.v, kind = Array.isArray(p) ? p[2] : p?.kind;
      if (!POI_KINDS.includes(kind)) fail(`unknown point of interest "${String(kind).slice(0, 20)}"`);
      if (typeof u !== 'number' || typeof v !== 'number' || !Number.isFinite(u) || !Number.isFinite(v) || u < 0 || u > 1 || v < 0 || v > 1) fail('a point of interest is off the map');
      const q = [+Math.min(.98, Math.max(.02, u)).toFixed(4), +Math.min(.98, Math.max(.02, v)).toFixed(4), kind];
      const c = grid[cellOf(sk, q[0], q[1])];
      if (c === 0) fail('a point of interest stands in the sea');
      if (c === 2 && kind !== 'cache' && kind !== 'power') fail('a city or outpost stands on a mountain');
      pois.push(q);
    }
    if (pois.length) sk.pois = pois;
  }
  const name = typeof raw.name === 'string' ? raw.name.replace(/[\u0000-\u001f\u007f<>]/g, '').trim().slice(0, nameMax).trim() : '';
  sk.name = name || 'Custom map';
  // 2026-11-18 (MAP_BUILDER_TEAMS.md): optional team ownership of the bases, one entry per base: a team index
  // (0-based, the lobby's team = seat / team size) or -1 for a base that stays neutral. Absent: automatic seating.
  if (raw.owners != null) {
    if (!Array.isArray(raw.owners) || raw.owners.length !== sk.bases.length) fail('owners must give one team per base');
    if (!raw.owners.every((t) => Number.isInteger(t) && t >= -1 && t < maxBases)) fail(`a base owner must be a team 1..${maxBases} or neutral`);
    if (raw.owners.some((t) => t >= 0)) sk.owners = raw.owners.slice();
  }
  return sk;
}

/** Ticket 4: validate a sketch's `gen`; returns only the values that differ from SKETCH_GEN (null: all standard). */
export const parseGen = (raw) => genOptions(raw, fail);

/**
 * Maps round 1: validate a random map's generation options from the lobby or New Skirmish (the same schema as a sketch's
 * `gen`); returns only the values that differ from SKETCH_GEN (null: all standard) or throws a readable Error.
 */
export const parseMapGen = (raw) => genOptions(raw, (why) => { throw new Error(`Map options: ${why}`); });

function genOptions(raw, bad) {
  if (raw == null) return null;
  if (typeof raw !== 'object' || Array.isArray(raw)) bad('gen must be an object');
  const out = {};
  for (let [k, v] of Object.entries(raw)) {
    if (k === 'features') continue;   // removed 2026-12-13 (countryside cover features dropped); older sketches still carry it
    if (k === 'biome' && Object.hasOwn(RETIRED_BIOMES, v)) v = RETIRED_BIOMES[v];   // fb/cleanup: an old 'arid' reads as temperate
    if (!Object.hasOwn(SKETCH_GEN, k)) bad(`unknown generation option "${k.slice(0, 20)}"`);
    if (GEN_RANGE[k]) {
      const [lo, hi] = GEN_RANGE[k];
      if (typeof v !== 'number' || !Number.isFinite(v) || v < lo || v > hi) bad(`${k} must be a number from ${lo} to ${hi}`);
      const r = Math.round(v * 100) / 100;
      if (r !== SKETCH_GEN[k]) out[k] = r;
    } else if (GEN_CHOICES[k]) {
      if (!GEN_CHOICES[k].includes(v)) bad(`${k} must be one of ${GEN_CHOICES[k].join(', ')}`);
      if (v !== SKETCH_GEN[k]) out[k] = v;
    } else {
      if (typeof v !== 'boolean') bad(`${k} must be true or false`);
      if (v !== SKETCH_GEN[k]) out[k] = v;
    }
  }
  return Object.keys(out).length ? out : null;
}

/** Ticket 4: a sketch's full generation options (SKETCH_GEN with its own values) plus its points of interest. */
export const sketchGen = (sk) => ({ ...SKETCH_GEN, ...(sk?.gen || {}), pois: sk?.pois ? sk.pois.map((p) => p.slice()) : [] });

/** Ticket 4: world.classify's forest moisture threshold for a forest coverage (standard .53; none: never forest). */
export const forestLevelOf = (gen) => ((gen?.forest ?? 1) <= 0 ? 9 : .53 + (1 - (gen?.forest ?? 1)) * .14);

/**
 * R13 (feedback 2026-12-18): the biomes an 'auto' map draws from, with their weights: the user's new looks (temperate woods
 * with patches of autumn colour, boreal tundra with large patches of spruce and snow) beside the familiar temperate mix.
 * Wetland and highland stay explicit choices (they reshape the battlefield more than its look).
 * fb/cleanup (2026-12-22): the rocky desert's share (the last .23) now goes to temperate. The slots keep their order, so
 * every other seed still resolves the biome it did before.
 */
export const RANDOM_BIOMES = Object.freeze([['temperate', .3], ['autumn', .23], ['boreal', .24], ['temperate', .23]]);

/**
 * R13: the biome a map is played in. An explicit choice is kept; 'auto' (or none) picks from RANDOM_BIOMES by the world
 * seed, so the generator (climateOf / reliefOf) and the client's look (mapStyleOf, defs.MAP_STYLE) always agree, and a
 * restored save (same seed) resolves the same biome.
 */
export function biomeOf(gen, seed = 0) {
  const b = Object.hasOwn(RETIRED_BIOMES, gen?.biome ?? '') ? RETIRED_BIOMES[gen.biome] : gen?.biome;   // fb/cleanup: a retired id (an old save's 'arid') reads as its replacement
  if (b && b !== 'auto' && GEN_CHOICES.biome.includes(b)) return b;
  let x = hash2(311, 977, seed | 0);
  for (const [id, weight] of RANDOM_BIOMES) { if (x < weight) return id; x -= weight; }
  return 'temperate';
}

/**
 * Ticket 4: the map's look for the client (defs.MAP_STYLE): tree season and height, and (maps round 1) the biome, R13:
 * resolved from the seed when 'auto'. A boreal biome turns the standard summer season to winter (bare birches, frosted
 * spruce, straw grass); the autumn biome keeps summer and the client turns patches of its woods to autumn colour (an
 * explicit autumn season still turns most of them). Any season chosen explicitly is kept.
 */
export function mapStyleOf(gen, seed = 0) {
  const biome = biomeOf(gen, seed);
  const season = gen?.season && gen.season !== 'summer' ? gen.season : biome === 'boreal' ? 'winter' : 'summer';
  return { season, treeHeight: gen?.treeHeight ?? 1, biome };
}

/**
 * Map look (mapbiome, 2026-12-23; docs/feedback/2026-12-18/progress/mapbiome.md): the host's override of any map's biome
 * and season (catalog, authored, Blight, sketch and generated maps). It changes the LOOK only: the client's defs.MAP_STYLE
 * (ground palette, tree species and colours, snow, grading, the day-night presets). Terrain, heights, water, sites,
 * lanes, terrain classes, movement and the economy stay exactly as the map makes them (a generated map's own Biome
 * still shapes its generation; this does not). Absent values ('default') keep the map's own look.
 */
export const LOOK_CHOICES = Object.freeze({ biome: Object.freeze(['temperate', 'boreal', 'wetland', 'highland', 'autumn']), season: Object.freeze(['summer', 'autumn', 'winter', 'spring']) });

/** Validate a look override ({ biome?, season? }; 'default' or absent keeps the map's); null when nothing is overridden. */
export function parseLook(raw) {
  if (raw == null) return null;
  if (typeof raw !== 'object' || Array.isArray(raw)) throw new Error('Map look: expected { biome, season }');
  const out = {};
  for (const key of ['biome', 'season']) {
    const v = raw[key];
    if (v == null || v === 'default' || v === 'auto') continue;
    if (!LOOK_CHOICES[key].includes(v)) throw new Error(`Map look: unknown ${key} "${String(v).slice(0, 20)}"`);
    out[key] = v;
  }
  return Object.keys(out).length ? out : null;
}

/**
 * The map's look with the override applied. A biome override re-derives the season as the biome would (boreal: winter,
 * others: summer) unless the map chose a season of its own; an explicit season override always wins.
 */
export function applyLook(style, look, gen = null) {
  if (!look) return style;
  const out = { ...style };
  if (look.biome) {
    out.biome = look.biome;
    out.season = gen?.season && gen.season !== 'summer' ? gen.season : look.biome === 'boreal' ? 'winter' : 'summer';
  }
  if (look.season) out.season = look.season;
  return out;
}

/** Maps round 1: the biome's moisture / temperature bias ({ moist, temp }, added to world.moist / world.temp). */
export const climateOf = (gen, seed = 0) => BIOME_CLIMATE[biomeOf(gen, seed)] || BIOME_CLIMATE.temperate;

/**
 * Maps round 1: the water amount as hydrology knobs: `flow` multiplies world.flowScale (more, larger rivers above 1),
 * `lake` scales the depth a hollow needs to hold a lake (world.lakeScale: lake where depth > .045 / lake); `dry` (water 0)
 * turns rivers and lakes off. Standard (water 1): { flow: 1, lake: 1, dry: false }.
 */
export function waterOf(gen) {
  const wa = gen?.water ?? 1;
  return { flow: wa <= 0 ? 1 : .35 + .65 * wa, lake: wa <= 0 ? 1 : .4 + .6 * wa, dry: wa <= 0 };
}

/** Maps round 1: lowland roughness (0 flat, 1 standard, 2 rough); a highland biome roughens it by a quarter. */
export const reliefOf = (gen, seed = 0) => (gen?.relief ?? 1) * (biomeOf(gen, seed) === 'highland' ? 1.25 : 1);

/** Team n (0-based) as the lobby names it. */
const teamName = (t, ts, ffa) => (ffa ? `Player ${t + 1}` : `Team ${t + 1}`);

/**
 * Why a sketch's base ownership cannot seat these slots (a readable sentence), or null. `slots`: the lobby seats
 * (closed ones are left out), team = seat / teamSize. Every team with an active seat needs at least as many bases
 * assigned to it as it has active seats (each seat keeps at least one base); a base may not name a team the
 * format does not have.
 */
export function baseOwnersProblem(sk, slots, teamSize = 1) {
  if (!sk?.owners) return null;
  const ts = Math.max(1, teamSize | 0), teams = Math.ceil(slots.length / ts), ffa = ts === 1 && teams > 2;
  const seats = new Array(teams).fill(0), bases = new Array(teams).fill(0);
  slots.forEach((s, i) => { if (!s.closed) seats[Math.floor(i / ts)]++; });
  for (const [b, t] of sk.owners.entries()) {
    if (t < 0) continue;
    if (t >= teams) return `Base ${b + 1} belongs to ${teamName(t, ts, ffa)}, which this format does not have: reassign it in the team window.`;
    bases[t]++;
  }
  for (let t = 0; t < teams; t++)
    if (seats[t] > bases[t]) return `${teamName(t, ts, ffa)} has ${seats[t]} player${seats[t] === 1 ? '' : 's'} but ${bases[t] ? 'only ' + bases[t] : 'no'} starting base${bases[t] === 1 ? '' : 's'}: give every player a base in the team window.`;
  return null;
}

/**
 * The sketch the simulation receives: base owners renumbered like the teams when closed seats leave
 * (matches.js dropClosed keeps teams in order); a base of a team with no seat left stays neutral.
 */
export function sketchForTeams(sk, slots, teamSize = 1) {
  if (!sk?.owners) return sk;
  const ts = Math.max(1, teamSize | 0), order = [];
  slots.forEach((s, i) => { const t = Math.floor(i / ts); if (!s.closed && !order.includes(t)) order.push(t); });
  return { ...sk, owners: sk.owners.map((t) => (t < 0 ? -1 : order.indexOf(t))) };
}

/**
 * Which base each civ starts on when the sketch assigns bases to teams: the k-th civ of team T (in civ order)
 * takes T's k-th base (in base order); a team's surplus bases and neutral bases stay neutral city ruins.
 * Returns civ -> base index; throws when a civ has no base left (baseOwnersProblem refuses that earlier).
 */
export function ownedStarts(owners, teams) {
  const next = new Map();
  return teams.map((team, civ) => {
    const from = next.get(team) ?? 0;
    const b = owners.findIndex((t, i) => i >= from && t === team);
    if (b < 0) throw new Error(`This custom map gives no starting base to player ${civ + 1} (team ${team + 1}).`);
    next.set(team, b + 1);
    return b;
  });
}

/** The class grid of a canonical sketch. */
export const sketchGrid = (sk) => decodeCells(sk.cells, sk.w * sk.h);

/**
 * Seating metrics of the placed bases, measured on the sketch grid (so the client's preview seats a
 * lobby exactly as the match will, before any world exists): steps[i][j], 4-neighbour steps over land
 * cells between bases i and j (1e4: no land route), and reach (all 0: no neutral bases are known yet).
 * Ported to the client as MapSketch.Metrics (MapBuilder.cs).
 */
export function sketchMetrics(sk, grid = sketchGrid(sk)) {
  const n = sk.w * sk.h, cells = sk.bases.map(([u, v]) => cellOf(sk, u, v));
  const steps = cells.map((from) => {
    const d = new Int32Array(n).fill(-1), queue = new Int32Array(n);
    let head = 0, tail = 0;
    d[from] = 0; queue[tail++] = from;
    while (head < tail) {
      const c = queue[head++], x = c % sk.w, y = (c / sk.w) | 0;
      const next = [x > 0 ? c - 1 : -1, x < sk.w - 1 ? c + 1 : -1, y > 0 ? c - sk.w : -1, y < sk.h - 1 ? c + sk.w : -1];
      for (const m of next) if (m >= 0 && d[m] < 0 && walkable(grid[m])) { d[m] = d[c] + 1; queue[tail++] = m; }
    }
    return cells.map((t) => (d[t] < 0 ? 1e4 : d[t]));
  });
  return { steps, reach: cells.map(() => 0) };
}

/**
 * The lobby preview of a sketch in mapPreview's format (for tools and tests; the Unity client draws the
 * same thing itself from the sketch): coast cells show as shallows, the flanks of a range as hills.
 */
export function sketchPreview(sk) {
  const grid = sketchGrid(sk), cells = new Uint8Array(grid.length);
  for (let i = 0; i < grid.length; i++) {
    const x = i % sk.w, y = (i / sk.w) | 0;
    let land = false, mountain = false;
    for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
      const nx = x + dx, ny = y + dy;
      if (nx < 0 || ny < 0 || nx >= sk.w || ny >= sk.h) continue;
      const c = grid[ny * sk.w + nx]; if (c) land = true; if (c === 2) mountain = true;
    }
    cells[i] = grid[i] === 0 ? (land ? 1 : 0) : grid[i] === 2 ? 6 : grid[i] === 3 || mountain ? 5 : 2;
  }
  const m = sketchMetrics(sk, grid);
  return { w: sk.w, h: sk.h, aspect: +(Math.sqrt(3) / 1.5).toFixed(4),
    classes: ['deep', 'shallow', 'open', 'forest', 'marsh', 'hills', 'mountains', 'peaks', 'river', 'ford', 'road', 'bridge'],
    cells: Buffer.from(cells).toString('base64'), starts: sk.bases.map(([u, v], i) => ({ seat: i, u, v, name: `Base ${i + 1}` })),
    bases: [], outposts: [], startSteps: m.steps, startReach: m.reach, ...(sk.owners && { startOwners: sk.owners }) };
}

// ---------------------------------------------------------------------------------------------------
// Painting. The class grid is blurred into two soft fields (land, mountain) that are sampled per hex at
// a slightly noise-warped point, so a painted edge becomes a natural coastline or mountain front that
// still follows the paint to within about a cell. The world seed drives the noise: one seed, one world.
function blurred(grid, sk, test) {
  let f = Float32Array.from(grid, (c) => (test(c) ? 1 : 0));
  for (let pass = 0; pass < 2; pass++) {
    const g = new Float32Array(f.length);
    for (let y = 0; y < sk.h; y++) for (let x = 0; x < sk.w; x++) {
      let s = 0, wsum = 0;
      for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
        const nx = Math.min(sk.w - 1, Math.max(0, x + dx)), ny = Math.min(sk.h - 1, Math.max(0, y + dy));
        const k = (dx ? 1 : 2) * (dy ? 1 : 2);
        s += f[ny * sk.w + nx] * k; wsum += k;
      }
      g[y * sk.w + x] = s / wsum;
    }
    f = g;
  }
  return f;
}

function sample(f, sk, gx, gy) {
  gx = Math.min(sk.w - 1, Math.max(0, gx)); gy = Math.min(sk.h - 1, Math.max(0, gy));
  const x0 = Math.floor(gx), y0 = Math.floor(gy), x1 = Math.min(sk.w - 1, x0 + 1), y1 = Math.min(sk.h - 1, y0 + 1);
  const fx = gx - x0, fy = gy - y0;
  const a = f[y0 * sk.w + x0], b = f[y0 * sk.w + x1], c = f[y1 * sk.w + x0], d = f[y1 * sk.w + x1];
  return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
}

const smooth = (t) => t * t * (3 - 2 * t);

/** HILLS_MOUNTAINS: the class grid the relief is painted from: painted mountain within BASE_CLEAR cells of a base is hills. */
function clearBases(sk, grid) {
  const out = Uint8Array.from(grid), aspect = Math.sqrt(3) / 1.5;
  for (const [u, v] of sk.bases) {
    const bx = u * sk.w - .5, by = v * sk.h - .5, r = Math.ceil(BASE_CLEAR / Math.min(1, aspect)) + 1;
    for (let y = Math.floor(by) - r; y <= Math.ceil(by) + r; y++) for (let x = Math.floor(bx) - r; x <= Math.ceil(bx) + r; x++) {
      if (x < 0 || y < 0 || x >= sk.w || y >= sk.h || out[y * sk.w + x] !== 2) continue;
      if (Math.hypot((x - bx) * aspect, y - by) <= BASE_CLEAR) out[y * sk.w + x] = 3;
    }
  }
  return out;
}
const SQ3 = Math.sqrt(3);

/** Paint the sketch's relief into world `w` (World.generate then runs finishTerrain). */
export function paintSketchWorld(w, raw) {
  const sk = parseSketch(raw), grid = sketchGrid(sk), seed = w.seed | 0, gen = sketchGen(sk);
  // Ticket 4: painted hills' height (top elevation .35-.47 before noise, always HILLS ground) and gradient (ramp width)
  const hillBase = .41 + (gen.hillHeight - .5) * .12, hillRamp = .42 * (1.6 - 1.2 * gen.hillGradient);
  // maps round 1: lowland relief scales the swells and the knolls (more and higher knolls when rough; 1: exactly as before)
  const rk = reliefOf(gen, seed), swellAmp = .16 * Math.min(1.6, rk), knollCut = .64 + (1 - Math.min(2, rk)) * .05, knollAmp = 2.4 * Math.min(1.6, rk);
  const relief = clearBases(sk, grid);
  const landF = blurred(grid, sk, (c) => c > 0), mountF = blurred(relief, sk, (c) => c === 2), hillF = blurred(relief, sk, (c) => c === 3);
  // hexes per sketch cell: noise scales follow it, so a coarse sketch on a huge map stays as natural
  const cell = Math.max(1, W / sk.w);
  const warp = .55;   // in cells
  let land = 0;
  for (let i = 0; i < N; i++) {
    const q = i % W, r = (i / W) | 0, x = SQ3 * (q + .5 * (r & 1)), z = 1.5 * r;
    const [u, v] = pointUV({ x, z });
    const wx = (fbm(x / (5 * cell), z / (5 * cell), seed + 101, 3) - .5) * 2 * warp;
    const wz = (fbm(x / (5 * cell), z / (5 * cell), seed + 102, 3) - .5) * 2 * warp;
    const gx = u * sk.w - .5 + wx, gy = v * sk.h - .5 + wz;
    // coastline: the land field's half level, roughened by fine noise
    const coast = sample(landF, sk, gx, gy) - .5 + (fbm(x / 3.2, z / 3.2, seed + 103, 3) - .5) * .32;
    let e;
    if (coast < 0) e = Math.max(-.6, -.02 + coast * 1.5);
    else {
      // lowland: gentle swells, scattered knolls (cover), beaches where it meets the sea
      const swell = (fbm(x / 9, z / 9, seed + 104, 4) - .5) * swellAmp;
      const knoll = Math.min(.26, Math.max(0, fbm(x / 4.5, z / 4.5, seed + 105, 2) - knollCut) * knollAmp);
      const inland = smooth(Math.min(1, coast / .2));
      e = Math.max(.012, .015 + (.13 + swell + knoll - .015) * inland);
    }
    // HILLS_MOUNTAINS: painted hills roll up over a cell or two into HILLS ground (world.classify: elevation .34-.52),
    // a gentle climb (well under every class's slope limit) with swells and saddles, never into mountain heights
    const hf = sample(hillF, sk, gx, gy) + (fbm(x / 4, z / 4, seed + 108, 3) - .5) * .24;
    if (hf > .2 && coast > -.08) {
      const k = smooth(Math.min(1, (hf - .2) / hillRamp));
      const top = Math.min(.49, Math.max(.36, hillBase + (fbm(x / 6, z / 6, seed + 109, 3) - .5) * .22));
      e = Math.max(e, e + (top - e) * k);
    }
    // mountains: foothills climb from about a cell outside the paint; the heart of a range turns to peaks
    const mf = sample(mountF, sk, gx, gy) + (fbm(x / 4, z / 4, seed + 106, 3) - .5) * .28;
    // HILLS_MOUNTAINS: every hex whose (warped) cell is painted mountain is mountain ground (elevation above .52: an
    // impassable MOUNTAIN or PEAK hex), so a painted range is a continuous wall with steep faces, not a row of hills
    const cx = Math.min(sk.w - 1, Math.max(0, Math.round(gx))), cy = Math.min(sk.h - 1, Math.max(0, Math.round(gy)));
    const painted = relief[cy * sk.w + cx] === 2;
    if ((mf > .1 || painted) && coast > -.08) {
      const t = Math.min(1.45, (mf - .1) / .36);
      const crest = Math.max(0, mf - .84) * (1.1 + fbm(x / 3, z / 3, seed + 107, 2) * 1.2);
      let m = Math.min(.97, .27 + t * .27 + crest);
      if (painted) m = Math.max(m, .56 + Math.max(0, mf - .3) * .25 + fbm(x / 2.5, z / 2.5, seed + 110, 2) * .06);
      e = Math.max(e, m);
    }
    w.elev[i] = e;
    if (e >= 0) land++;
    w.stab[i] = 1; w.rate[i] = 0; w.plate[i] = 0;
  }
  w.sketch = sk;
  // Ticket 4: rivers, lakes and forest coverage (world.recomputeHydrology / classify)
  // maps round 1: the water amount (0 dry: neither rivers nor lakes) and the biome's climate bias (world.finishTerrain adds
  // w.climate to its moisture and temperature fields; recomputeHydrology reads w.lakeScale)
  const water = waterOf(gen);
  w.noRivers = !gen.rivers || water.dry; w.noLakes = !gen.lakes || water.dry; w.forestLevel = forestLevelOf(gen);
  // the natural river threshold drains a compact battlefield; a broad painted landmass would be a maze of rivers
  w.flowScale = water.flow / Math.min(5, Math.max(1, land / 2500));
  w.lakeScale = water.lake;
  w.climate = climateOf(gen, seed);
  w.style = 'continents';
  w.volcanoes = []; w.riftTiles = []; w.faultTiles = [];
  return w;
}

