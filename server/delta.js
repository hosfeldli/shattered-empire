// Per-viewer snapshot deltas (capability 'udelta'). Outside the deterministic simulation: the
// worker keeps, per connected viewer, what it last sent and transmits only the unit records and
// path previews that changed, plus the ids that left view. A full set goes out first and every
// `fullEvery` snapshots, so a viewer can never drift for long.
//
// S4 (perf): the 1 Hz econ block's battlefield ('bf') and trench lists ('fw' with 'trenchWorld') were
// resent whole, and the battlefield grows with the match. A udelta viewer keeps its previous copy when
// they are absent (Unity ClientSession / Godot WorldState apply them only when present), so they are
// left out while identical to what this viewer last received. They always go out on this encoder's
// first message (welcome / rejoin), after resyncEcon() (a congested connection catching up), and on every
// `econFullEvery`-th econ message.
//
// Pass 4 (perf, 2026-11-18): keyed deltas (capability 'econ-delta-v1', opts.keyed). Three fields grow with the
// match and were resent whole: 'sites' in every 5 Hz snapshot, 'buildings' and 'bf' in every 1 Hz econ block.
// For a viewer that negotiated the capability each becomes a versioned keyed list:
//   full:  sites + sv, buildings + bv, bf + bfv           (the whole field and its version; the client replaces its copy)
//   delta: sd / bd = { v, u: [changed or added records], r: [removed keys] }      (sites by id, buildings by id)
//          bfd     = { v, u: { sub: [rows] }, r: { sub: [tiles] } }              (battlefield rows grouped by tile:
//                    a tile listed in u replaces every row that tile had in that sub-list)
//   nothing at all when the field is unchanged (the version does not move).
// ruins and cities (small, rarely changing) are left out while identical to the last econ message, as bf / fw are
// for udelta viewers.
// A delta applies only on top of version v - 1; a client that sees any other version drops it and asks for a
// resync (cmd { c: 'resync' } -> resyncEcon()), and the next message carries the field whole. Full fields go out on
// the encoder's first message (welcome / rejoin: a new encoder), after resyncEcon(), and as a slow safety refresh.
// Sites carry two time anchors instead of values that change every frame: 'ta' (time the site was claimed:
// tenure = time - ta) and 'ml' (maturity is still growing: maturity = min(35, time - developedAt)). keyedReceiver()
// below is the reference client (test/econ-delta-2026-11-18.test.js; Unity ClientSession mirrors it).
//
// Scale Phase 2 (2026-12-12): compact unit deltas (capability 'snap-compact-v1', opts.compact; the Unity client).
//   um:  [id, tile, x, z, yaw, vx, vz, id, tile, ...]   flat; a unit whose record changed ONLY in its tile and the first
//        five motion values (extra[0..4]) since this viewer last got it. The client patches the record it holds.
//        (A moving unit was resent whole every round: ~120 bytes of JSON against ~40 here.)
//   wpt: { id: k }    drop the first k points of the route preview the client holds ('wp'): the unit walked past them.
//        A route is resent whole only when it is not a continuation of the client's copy, or when fewer than
//        WP_KEEP of its points would remain on the client.
//   interest: encode.view(rect) (the client's camera, { x, z, hw, hh } in world units, sent ~2 Hz as {c:'view'}):
//        motion-only changes of units outside the rect (plus INTEREST_MARGIN) go out once a second instead of every
//        round. Anything else about such a unit (hp, flags, orders, appearing, leaving) still goes out at once; a unit
//        that enters the rect gets its motion in the next round. A rect older than INTEREST_TTL_MS is ignored.
//   With compact on, the full safety refresh of the unit list is every COMPACT_FULL_EVERY rounds instead of fullEvery.
// Records are shared between viewers within a round (ActionGame.unitSnapshot), so their JSON / key strings are cached
// by identity here: built once per record, not once per viewer.
export const KEYED_CAP = 'econ-delta-v1';
export const COMPACT_CAP = 'snap-compact-v1';
const WP_KEEP = 10, INTEREST_MARGIN = 6, INTEREST_TTL_MS = 5000, INTEREST_SLOW = 5, COMPACT_FULL_EVERY = 300;
const jsonOf = new WeakMap(), splitOf = new WeakMap(), pointsOf = new WeakMap();
/** JSON of a record or route, once per object (records are never changed after they are built). */
function keyOf(r) {
  if (r === null || typeof r !== 'object') return JSON.stringify(r);
  let k = jsonOf.get(r);
  if (k === undefined) { k = JSON.stringify(r); jsonOf.set(r, k); }
  return k;
}
const recJson = (r) => keyOf(r);
/** A unit record split into its non-motion part and its motion (tile + extra[0..4]); legacy records have no motion. */
function splitOfRecord(r) {
  let s = splitOf.get(r);
  if (s) return s;
  const e = r[20];
  if (Array.isArray(e) && e.length >= 5) {
    const rest = r.slice(); rest[3] = 0; rest[20] = e.slice(5);
    s = { rest: JSON.stringify(rest), mot: r[3] + ',' + e[0] + ',' + e[1] + ',' + e[2] + ',' + e[3] + ',' + e[4] };
  } else s = { rest: keyOf(r), mot: '' };
  splitOf.set(r, s);
  return s;
}
/** A route's points as strings, once per route array. */
function pointKeys(route) {
  let p = pointsOf.get(route);
  if (!p) { p = route.map((q) => Array.isArray(q) ? q[0] + ',' + q[1] : String(q)); pointsOf.set(route, p); }
  return p;
}// keyed mode also leaves these econ fields out while unchanged (resent identical 96-99% of the time late in a match)
const WHOLE_GATED = ['ruins', 'cities'];
const BF_SUBS = ['c', 'w', 's', 'i', 'fp', 'm', 'sc', 'wr', 'hs', 'fb', 'bn', 'rb', 'tk'];   // tk: worn tracks (fb/forestdrive)   // rb: rubble heaps (fb/rubble)   // fb / bn: wildfire (sim/wildfire.js)

export function deltaEncoder(fullEvery = 50, econFullEvery = 10, opts = {}) {
  let units = new Map(), paths = new Map(), worldPaths = new Map(), n = 0;
  let bfKey = null, fwKey = null, econN = 0, econForce = true;
  const wholeKeys = {};   // keyed mode: ruins / cities, left out while identical (the Unity client keeps its copy)
  const keyed = !!opts.keyed;
  // keyed mode: the safety refresh is slow (a version gap asks for a resync instead)
  const keyedEconFull = opts.keyedEconFull ?? 300, keyedSitesFull = opts.keyedSitesFull ?? 1500;
  const ks = keyed ? { sites: keyedList((r) => r.id, true), buildings: keyedList((r) => r.id, true), bf: keyedBattlefield(), sitesN: 0, sitesForce: true } : null;
  // Scale Phase 2: compact unit deltas (see the header). dx(a, b): the world's signed x offset (wrapping), for interest.
  const compact = !!opts.compact, dx = opts.dx || ((a, b) => b - a);
  const unitsFullEvery = compact ? Math.max(fullEvery, COMPACT_FULL_EVERY) : fullEvery;
  let rect = null, rectAt = 0, wpHeld = new Map();
  const inView = (r) => {
    const e = r[20];
    if (!rect || !Array.isArray(e)) return true;
    return Math.abs(dx(rect.x, e[0])) <= rect.hw + INTEREST_MARGIN && Math.abs(e[1] - rect.z) <= rect.hh + INTEREST_MARGIN;
  };
  const encode = (msg) => {
    if (msg.t !== 's' || !Array.isArray(msg.units)) return msg;
    const round = n++;
    const full = round % unitsFullEvery === 0;
    const nu = new Map(), list = [], moves = [];
    if (compact) {
      if (rect && Date.now() - rectAt > INTEREST_TTL_MS) rect = null;
      const slowRound = round % INTEREST_SLOW === 0;
      for (const r of msg.units) {
        const s = splitOfRecord(r), h = units.get(r[0]);
        if (full || !h || h.rest !== s.rest) { list.push(r); nu.set(r[0], s); continue; }
        if (h.mot === s.mot) { nu.set(r[0], s); continue; }   // unchanged (legacy records: mot is '' on both sides)
        // motion only: every round in view, once a second outside it (the client keeps the last position it got)
        if (!slowRound && !inView(r)) { nu.set(r[0], h); continue; }
        const e = r[20];
        moves.push(r[0], r[3], e[0], e[1], e[2], e[3], e[4]);
        nu.set(r[0], s);
      }
    } else for (const r of msg.units) { const k = keyOf(r); nu.set(r[0], k); if (full || units.get(r[0]) !== k) list.push(r); }
    const gone = []; if (!full) for (const id of units.keys()) if (!nu.has(id)) gone.push(id);
    units = nu;
    const np = new Map(), pl = {};
    for (const [id, p] of Object.entries(msg.paths || {})) { const k = p.join(','); np.set(id, k); if (full || paths.get(id) !== k) pl[id] = p; }
    const pg = []; if (!full) for (const id of paths.keys()) if (!np.has(id)) pg.push(Number(id));
    paths = np;
    const out = { ...msg, units: list, paths: pl };
    if (moves.length) out.um = moves;
    if (ks && Array.isArray(msg.sites)) {
      const force = ks.sitesN++ % keyedSitesFull === 0 || ks.sitesForce;
      ks.sitesForce = false;
      const sites = msg.sites.map((r) => siteAnchored(r, msg.time));
      delete out.sites;
      if (force) { out.sites = sites; out.sv = ks.sites.full(sites); } else { const d = ks.sites.delta(sites); if (d) out.sd = d; }
    }
    if (msg.econ) {
      const force = econN++ % (keyed ? keyedEconFull : econFullEvery) === 0 || econForce;
      econForce = false;
      if (ks) {
        if (Array.isArray(msg.buildings)) {
          delete out.buildings;
          if (force) { out.buildings = msg.buildings; out.bv = ks.buildings.full(msg.buildings); } else { const d = ks.buildings.delta(msg.buildings); if (d) out.bd = d; }
        }
        if (msg.bf !== undefined) {
          delete out.bf;
          if (force) { out.bf = msg.bf; out.bfv = ks.bf.full(msg.bf); } else { const d = ks.bf.delta(msg.bf); if (d) out.bfd = d; }
        }
        for (const f of WHOLE_GATED) if (msg[f] !== undefined) { const k = JSON.stringify(msg[f]); if (!force && k === wholeKeys[f]) delete out[f]; wholeKeys[f] = k; }
      } else if (msg.bf !== undefined) { const k = JSON.stringify(msg.bf); if (!force && k === bfKey) delete out.bf; bfKey = k; }
      if (msg.fw !== undefined) {
        const k = JSON.stringify(msg.fw) + '|' + JSON.stringify(msg.trenchWorld ?? null);
        if (!force && k === fwKey) { delete out.fw; delete out.trenchWorld; }
        fwKey = k;
      }
    }
    if (!full) { out.d = 1; if (gone.length) out.ug = gone; if (pg.length) out.pg = pg; }
    if (msg.wp && compact) {
      // Scale Phase 2: wpHeld holds, per unit, the points the client holds (as strings). The route now must continue
      // that copy (the client's copy minus k walked-past points is a prefix of it) for a trim to do.
      const nw = new Map(), next = {}, trims = {}, removed = [];
      let anyTrim = false;
      for (const id in msg.wp) {
        const route = msg.wp[id], cur = pointKeys(route), h = wpHeld.get(id);
        let keep = null;
        if (!full && h) {
          const k = h.indexOf(cur[0]), remain = k < 0 ? 0 : h.length - k;
          if (k >= 0 && remain <= cur.length && (remain >= WP_KEEP || remain === cur.length)) {
            let same = true;
            for (let j = 0; j < remain; j++) if (h[k + j] !== cur[j]) { same = false; break; }
            if (same) { keep = k ? h.slice(k) : h; if (k) { trims[id] = k; anyTrim = true; } }
          }
        }
        if (keep) nw.set(id, keep); else { nw.set(id, cur); next[id] = route; }
      }
      if (!full) for (const id of wpHeld.keys()) if (!nw.has(id)) removed.push(Number(id));
      wpHeld = nw;
      out.wp = next;
      if (anyTrim) out.wpt = trims;
      if (removed.length) out.wpg = removed;
    } else if (msg.wp) {
      const nw = new Map(), next = {}, removed = [];
      for (const [id, route] of Object.entries(msg.wp)) {
        const key = keyOf(route);
        nw.set(id, key);
        if (full || worldPaths.get(id) !== key) next[id] = route;
      }
      if (!full) for (const id of worldPaths.keys()) if (!nw.has(id)) removed.push(Number(id));
      worldPaths = nw;
      out.wp = next;
      if (removed.length) out.wpg = removed;
    }
    return out;
  };
  /** The next econ message carries the battlefield and trenches in full (a connection catching up); keyed fields too. */
  encode.resyncEcon = () => { econForce = true; if (ks) ks.sitesForce = true; };
  /** Scale Phase 2 (compact): the viewer's camera rect { x, z, hw, hh } in world units, or null for no interest filter. */
  encode.view = (r) => {
    const ok = r && [r.x, r.z, r.hw, r.hh].every((v) => typeof v === 'number' && Number.isFinite(v)) && r.hw >= 0 && r.hh >= 0;
    rect = ok ? { x: r.x, z: r.z, hw: Math.min(r.hw, 1e4), hh: Math.min(r.hh, 1e4) } : null; rectAt = Date.now();
  };
  encode.keyed = keyed;
  encode.compact = compact;
  return encode;
}

// A site record with its per-frame clocks replaced by anchors (constant while nothing else changes). Remembered
// sites (memory) are frozen copies and keep their literal values.
// (Rest-spread copies, not delete: a deleted key turns the object slow for JSON.stringify.)
// Scale Phase 2 (perf): site records are shared by the viewers of a round (ActionGame.viewerSnapshot), so the anchored
// copy is made once per (record, time) and shared too; its JSON is then keyed once (recJson).
const anchoredOf = new WeakMap();
function siteAnchored(r, time) {
  if (!r || typeof r !== 'object') return r;
  const c = anchoredOf.get(r);
  if (c && c.time === time) return c.o;
  const o = siteAnchoredRaw(r, time);
  anchoredOf.set(r, { time, o });
  return o;
}
function siteAnchoredRaw(r, time) {
  if (!r || r.memory || typeof time !== 'number') return r;
  const anchor = r.tenure > 0, live = r.maturity > 0 && r.maturity < 35 && typeof r.developedAt === 'number' && Math.abs(r.maturity - (time - r.developedAt)) < 0.06;
  if (!anchor && !live) return r;
  const { tenure, maturity, ...o } = r;
  if (anchor) o.ta = Math.round((time - tenure) * 10) / 10; else o.tenure = tenure;
  if (live) o.ml = 1; else o.maturity = maturity;
  return o;
}

// A list of records keyed by `keyOf`; a key that repeats keeps its last record (as the clients' dictionaries do).
// whole: first compare the whole list as one string (cheap when it is often unchanged, e.g. buildings).
// Scale Phase 2 (perf): buildings are records shared by every viewer of a round (ActionGame.econSnapshot), so their JSON
// is taken from the identity cache (jsonOf, once per record per round) and the whole-list string (one ~1 MB stringify
// per viewer per econ round at 4,000 buildings) is no longer built: the per-record comparison alone gives the same
// result (null exactly when no record changed and none left).
function keyedList(keyOf, whole = false) {
  let held = new Map(), v = 0, all = null;
  const json = whole ? recJson : (r) => JSON.stringify(r);
  const index = (list) => { const m = new Map(); for (const r of list) m.set(keyOf(r), r); return m; };
  return {
    full(list) { all = null; held = new Map(); for (const [k, r] of index(list)) held.set(k, json(r)); return ++v; },
    delta(list) {
      void all;
      const next = new Map(), u = [], r = [];
      for (const [k, rec] of index(list)) { const j = json(rec); next.set(k, j); if (held.get(k) !== j) u.push(rec); }
      for (const k of held.keys()) if (!next.has(k)) r.push(k);
      held = next;
      if (!u.length && !r.length) return null;
      const d = { v: ++v, u }; if (r.length) d.r = r;
      return d;
    },
  };
}

// The battlefield's sub-lists, each a list of rows whose first element is the tile, grouped by tile.
function groupRows(rows) {
  const m = new Map();
  for (const row of rows || []) { const t = row[0], g = m.get(t); if (g) g.push(row); else m.set(t, [row]); }
  return m;
}
function keyedBattlefield() {
  let held = {}, whole = {}, v = 0;
  return {
    full(bf) { held = {}; whole = {}; for (const sub of BF_SUBS) whole[sub] = JSON.stringify(bf[sub] || []); for (const sub of BF_SUBS) { const m = new Map(); for (const [t, g] of groupRows(bf[sub])) m.set(t, JSON.stringify(g)); held[sub] = m; } return ++v; },
    delta(bf) {
      const u = {}, r = {}, next = {};
      let any = false;
      for (const sub of BF_SUBS) {
        // a sub-list identical to the last one as a whole (the common case) skips the per-tile comparison
        const w = JSON.stringify(bf[sub] || []);
        if (w === whole[sub] && held[sub]) { next[sub] = held[sub]; continue; }
        whole[sub] = w;
        const prev = held[sub] || new Map(), m = new Map(), up = [], gone = [];
        for (const [t, g] of groupRows(bf[sub])) { const j = JSON.stringify(g); m.set(t, j); if (prev.get(t) !== j) for (const row of g) up.push(row); }
        for (const t of prev.keys()) if (!m.has(t)) gone.push(t);
        next[sub] = m;
        if (up.length) { u[sub] = up; any = true; }
        if (gone.length) { r[sub] = gone; any = true; }
      }
      held = next;
      if (!any) return null;
      const d = { v: ++v, u }; if (Object.keys(r).length) d.r = r;
      return d;
    },
  };
}

// ------------------------------------------------------------------------------------------- reference client
// What a keyed-delta client holds, applying messages in wire order exactly as Unity ClientSession does. view(time)
// returns sites / buildings / bf as a full snapshot would carry them (sites with tenure and maturity re-derived).
// apply() returns { resync: true } when a delta did not follow the version held (the client must ask for a resync).
export function keyedReceiver() {
  const st = { sites: null, sv: -1, buildings: null, bv: -1, bf: null, bfv: -1, gaps: 0, ruins: undefined, cities: undefined };
  const putAll = (map, list, keyOf) => { for (const r of list) map.set(keyOf(r), r); };
  const applyList = (field, verKey, fullList, fullV, d) => {
    if (fullList !== undefined) { const m = new Map(); putAll(m, fullList, (r) => r.id); st[field] = m; st[verKey] = fullV ?? -1; return false; }
    if (!d) return false;
    if (st[field] == null || st[verKey] < 0 || d.v !== st[verKey] + 1) return true;
    for (const r of d.u || []) st[field].set(r.id, r);
    for (const k of d.r || []) st[field].delete(k);
    st[verKey] = d.v;
    return false;
  };
  const apply = (msg) => {
    let gap = false;
    if (msg.sites !== undefined || msg.sd) gap = applyList('sites', 'sv', msg.sites, msg.sv, msg.sd) || gap;
    if (msg.buildings !== undefined || msg.bd) gap = applyList('buildings', 'bv', msg.buildings, msg.bv, msg.bd) || gap;
    if (msg.bf !== undefined) { st.bf = {}; for (const sub of BF_SUBS) st.bf[sub] = groupRows(msg.bf[sub]); st.bfv = msg.bfv ?? -1; }
    else if (msg.bfd) {
      const d = msg.bfd;
      if (st.bf == null || st.bfv < 0 || d.v !== st.bfv + 1) gap = true;
      else {
        for (const sub of BF_SUBS) {
          const m = st.bf[sub];
          for (const [t, g] of groupRows(d.u?.[sub])) m.set(t, g);
          for (const t of d.r?.[sub] || []) m.delete(t);
        }
        st.bfv = d.v;
      }
    }
    for (const f of WHOLE_GATED) if (msg[f] !== undefined) st[f] = msg[f];
    if (gap) st.gaps++;
    return { resync: gap };
  };
  const view = (time) => ({
    sites: st.sites && [...st.sites.values()].map((r) => {
      if (r.ta === undefined && !r.ml) return r;
      const o = { ...r };
      if (o.ta !== undefined) { o.tenure = Math.max(0, time - o.ta); delete o.ta; }
      if (o.ml) { o.maturity = Math.min(35, Math.max(0, time - o.developedAt)); delete o.ml; }
      return o;
    }),
    buildings: st.buildings && [...st.buildings.values()],
    ruins: st.ruins, cities: st.cities,
    bf: st.bf && Object.fromEntries(BF_SUBS.map((sub) => [sub, [...st.bf[sub].values()].flat()])),
  });
  return { apply, view, state: st };
}
