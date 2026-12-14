// Halo Wars style fog of war (0.8.1, fog agent): the map itself is not hidden information. A viewer's first sync
// carries the WHOLE static map; land it has never seen comes as it was at match start, land it has seen as it last saw
// it (the existing rules: geo and tile records re-sent only in sight, remembered sites / buildings / ruins /
// battlefield). Units, live structures and every change stay limited to vision and last-seen, as before.
//
// fogBase is captured once, at the end of the action game's constructor (match start): per tile the geo bytes and the
// tile record with every changing part neutral (no owner, no ruin / drought / ash / lava, no stability), the developed
// districts, and per base site a neutral "memory" record with its historical parcels (an intact town). A restored save
// (built with restore: true, then filled) has no capture: it is taken lazily from the restored world, sanitised the same
// way (only roads built since the start could show; acceptable for saves, which are past games).
import { N, T } from './constants.js';
import { geoBytes, GEO_STRIDE } from './terrainGeo.js';
import { tileRecord } from './render.js';

/** Capture the match-start map for never-seen ground (see the header). */
export function captureFogBase(game) {
  const w = game.world;
  const geo = new Uint8Array(N * GEO_STRIDE);
  const tiles = new Array(N);
  const urban = new Uint8Array(N);
  for (let i = 0; i < N; i++) {
    const o = i * GEO_STRIDE;
    geoBytes(game, i, geo, o);
    // flags byte: keep river | lake | volcanic soil | headwater stream; drop ruin, drought, ash, live lava
    geo[o + 3] &= w.terr[i] === T.LAVA ? 1 | 2 | 4 | 64 | 128 : 1 | 2 | 4 | 128;
    // tile records only where they add to the geo bytes: roads (an owner-less, ruin-less record is the client's default;
    // sending all 16k records cost ~550 KB of JSON per join, the road tiles a few KB)
    const roads = game.roads ? game.roads.packTile(i) : 0;
    if (roads) {
      const r = tileRecord(w, i, false, roads, 0);
      r[5] &= 1 | 2 | 4;   // river | lake | soil
      r[8] = -1;           // nobody's territory
      tiles[i] = r;
    } else tiles[i] = null;
    urban[i] = game.urban?.[i] ? 1 : 0;
  }
  const sites = new Map();
  if (game.sites && typeof game.siteWire === 'function') {
    const seeAll = new Uint8Array(N).fill(1);
    const nobody = { id: -99, visible: seeAll, siteIntel: new Map() };
    const keep = game.wireIndex;
    game.wireIndex = undefined;
    try {
      for (const s of game.sites) {
        const r = game.siteWire(s, nobody, false, false);
        sites.set(s.id, Object.freeze({ ...r, owner: -1, by: -1, capture: 0, contested: false, decaying: false, hq: 0, operational: false, build: 0,
          defenseCount: undefined, slots: undefined, engineers: undefined, aa: undefined, founded: undefined, tenure: 0, maturity: 0, memory: true, settle: undefined }));
      }
    } finally { game.wireIndex = keep; }
  }
  return { geo, tiles, urban, sites };
}

/** The match-start map (captured lazily for a restored save); null for a game without the field (the legacy ruleset
 *  keeps its classic explored-only sync). ActionGame declares fogBase in GAME_LATE. */
export function fogBaseOf(game) {
  if (!('fogBase' in game)) return null;
  if (!game.fogBase) game.fogBase = captureFogBase(game);
  return game.fogBase;
}
