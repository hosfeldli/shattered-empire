// Bridge traffic probe library (claimunseen lane, 2026-12-20): the staging and measurements behind
// tools/bridge-probe.mjs and test/bridge-traffic-2026-12-20.test.js. `sim` carries the simulation modules (so the CLI can
// run a before snapshot of server/sim): { ACTION_UNITS, centerOf, tileAt, isWater, NB, connect }.

export function bridgeProbe(sim, opts = {}) {
  const { ACTION_UNITS, centerOf, tileAt, isWater, NB, connect } = sim;
  const flags = opts;
  const WATCH = opts.watch ? String(opts.watch).split(':').map((v, i) => (i < 3 ? +v : v)) : null;   // id:from:to:trial_name
  const D = (g, a, b) => Math.hypot(g.dx(a.x, b.x), a.z - b.z);
  const stats = (g) => g.navStats?.stuck || {};
  /** Per-tick sampler over units near crossings. */
  function sampler(g, filter) {
    const per = new Map(), out = { samples: 0, stuckEp: 0, stuckSec: 0, maxWait: 0, maxQueue: 0, wet: 0, backOnDeck: 0, reversals: 0, unitsNear: new Set(), stuckLog: [] };
    let near = null, nearVer = -1;
    const nearSet = () => {
      if (nearVer === g.nav.crossingVersion && near) return near;
      near = new Uint8Array(g.world.terr.length);
      for (const t of g.nav.crossings.keys()) {
        const q = [t], seen = new Set(q);
        for (let r = 0; r < 3; r++) for (const x of q.splice(0)) for (let d = 0; d < 6; d++) { const n = NB[x * 6 + d]; if (n >= 0 && !seen.has(n)) { seen.add(n); q.push(n); } }
        for (const x of seen) near[x] = 1;
      }
      nearVer = g.nav.crossingVersion; return near;
    };
    return {
      out,
      sample() {
        if (!g.nav.crossings.size) return;
        const m = nearSet(), queue = new Map();
        for (const u of g.units.values()) {
          const d = ACTION_UNITS[u.type]; if (!d || d.air || u.auto || u.hp <= 0) continue;
          if (filter && !filter(u)) continue;
          const onNear = m[u.tile] === 1;
          let s = per.get(u.id);
          if (!onNear && !s) continue;
          if (!s) per.set(u.id, s = { trail: [], still: 0, goals: [] });
          if (!onNear) { per.delete(u.id); continue; }
          out.samples++; out.unitsNear.add(u.id);
          s.trail.push(u.x, u.z); if (s.trail.length > 32) s.trail.splice(0, 2);
          if (u.goal) {
            const last = s.goals.at(-1);
            if (!last || D(g, last, u.goal) > 3) { s.goals.push({ x: u.goal.x, z: u.goal.z }); if (s.goals.length > 3) s.goals.shift(); if (s.goals.length === 3 && D(g, s.goals[0], s.goals[2]) < 3) out.reversals++; }
          }
          if (typeof u.waitingCrossing === 'number' && u.waitingCrossing) { const k = u.waitingCrossing; queue.set(k, (queue.get(k) || 0) + 1); out.maxWait = Math.max(out.maxWait, u.crossWait || 0); }
          if (isWater(g.world.terr[u.tile]) && !g.nav.crossings.has(u.tile) && !g.nav.canStand(u.x, u.z, d)) out.wet++;
          if (u.backUntil > g.time && g.nav.crossings.has(u.tile)) out.backOnDeck++;
          if (u.goal && s.trail.length >= 32 && g.time - (u.lastCombat ?? -99) > 5 && !u.setupUntil && !u.braced) {
            if (Math.hypot(g.dx(u.x, s.trail[0]), u.z - s.trail[1]) < .4) {
              s.still++; out.stuckSec++;
              if (s.still === 30) {
                out.stuckEp++;
                if (out.stuckLog.length < 40) out.stuckLog.push(`${Math.round(g.time)}s civ${u.owner} #${u.id} ${u.type} at (${u.x.toFixed(1)},${u.z.toFixed(1)}) tile ${u.tile}${g.nav.crossings.has(u.tile) ? ' DECK' : ''} goal (${u.goal.x.toFixed(1)},${u.goal.z.toFixed(1)}) wait ${u.waitingCrossing} crossWait ${u.crossWait} blocked ${u.blocked} stall ${u.stall} canStand ${g.nav.canStand(u.x, u.z, d)} path ${u.path?.length} | ${diag(g, u, d)}`);
              }
            } else s.still = 0;
          } else s.still = 0;
        }
        for (const v of queue.values()) out.maxQueue = Math.max(out.maxQueue, v);
      },
    };
  }
  
  function summary(o) { const { unitsNear, ...rest } = o; return { ...rest, unitsNear: unitsNear.size }; }
  /**
   * Roads between every main site and its two nearest (bridges laid with them, as the road planner lays them), then the
   * bridge nearest civ 0's headquarters whose two banks are road-linked land: near / far are standable points 1.1 from
   * the banks' road four hexes out from the deck.
   */
  function stageBridge(g) {
    const main = g.sites.filter((s) => s.slots);
    for (const s of main) for (const o of main.filter((o) => o !== s).sort((a, b) => D(g, s, a) - D(g, s, b)).slice(0, 2)) connect(g, s.tile, o.tile);
    g.nav.invalidate();
    g.nav.beginTraffic(g.units);
    const home = g.sites.find((s) => s.owner === 0 && s.hq) || main[0];
    // authored maps whose site roads ford every river: lay bridges by hand over the vehicle-stopping river hexes nearest
    // civ 0 (a straight Reinforced Road Bridge, 1-3 river hexes, with 4 hexes of road on each bank)
    if (!g.nav.crossings.size || flags.lay) {
      const w = g.world, land = (t) => t >= 0 && !w.river[t] && !isWater(w.terr[t]) && w.terr[t] !== 0;
      const river = []; for (let t = 0; t < w.terr.length; t++) if (w.river[t] && !w.lake?.[t] && w.flow?.[t] >= 94) river.push(t);
      river.sort((a, b) => D(g, centerOf(a), home) - D(g, centerOf(b), home));
      let laid = 0; const used = new Set();
      for (const t of river) {
        if (laid >= 3 || used.has(t)) continue;
        for (let d = 0; d < 3; d++) {
          // walk both ways along direction d through river hexes (up to 3) to land
          const walk = (dir) => { const run = []; let at = t; for (let k = 0; k < 4; k++) { const n = NB[at * 6 + dir]; if (n < 0) return null; if (land(n)) return { run, bank: n }; if (!w.river[n] || isWater(w.terr[n])) return null; run.push(n); at = n; } return null; };
          const A = walk(d), B = walk(d + 3);
          if (!A || !B || A.run.length + B.run.length + 1 > 3) continue;
          const span = [...A.run.reverse(), t, ...B.run];
          if ([...span, A.bank, B.bank].some((x) => used.has(x))) continue;
          const line = [A.bank, ...span, B.bank];
          // 4 hexes of road out on each bank, straight on while dry land
          const out = (from, dir) => { const r = []; let at = from; for (let k = 0; k < 4; k++) { const n = NB[at * 6 + dir]; if (!land(n)) break; r.push(n); at = n; } return r; };
          const full = [...out(A.bank, d).reverse(), ...line, ...out(B.bank, (d + 3) % 6)];
          if (full.length < line.length + 4) continue;
          for (let i = 1; i < full.length; i++) g.roads.set(full[i - 1], full[i], 2);
          for (const x of full) for (let e = 0; e < 6; e++) { const n = NB[x * 6 + e]; if (n >= 0) used.add(n); }
          laid++; break;
        }
      }
      g.nav.invalidate(); g.nav.beginTraffic(g.units);
      if (flags.debug) console.log("laid", laid, "river", river.length, "crossings", g.nav.crossings.size);
    }
    const tank = ACTION_UNITS.tank;
    const cands = [];
    for (const c of new Set(g.nav.crossings.values())) {
      const banks = [];
      for (const t of c.tiles) for (let d = 0; d < 6; d++) {
        const n = NB[t * 6 + d];
        if (n < 0 || c.tiles.includes(n) || !g.roads.usable(t, n)) continue;
        let at = n, prev = t;
        for (let k = 0; k < 4; k++) {
          let next = -1;
          for (let dd = 0; dd < 6; dd++) { const m = NB[at * 6 + dd]; if (m >= 0 && m !== prev && !c.tiles.includes(m) && g.roads.usable(at, m) && !g.world.river[m] && !isWater(g.world.terr[m])) { next = m; break; } }
          if (next < 0) break;
          prev = at; at = next;
        }
        banks.push(at);
      }
      if (banks.length < 2) continue;
      const pt = (t) => { const c0 = centerOf(t); for (let a = 0; a < 8; a++) { const p = { x: c0.x + Math.sin(a * Math.PI / 4) * 1.1, z: c0.z + Math.cos(a * Math.PI / 4) * 1.1 }; if (g.nav.canStand(p.x, p.z, tank) && !g.world.river[tileAt(p.x, p.z)]) return p; } return g.nav.nearest(c0, tank, 1.5); };
      const near = pt(banks[0]), far = pt(banks[banks.length - 1]);
      if (!near || !far || D(g, near, far) < 3) continue;
      const mid = centerOf(c.tiles[0]);
      cands.push({ near, far, d: D(g, mid, home), info: { tiles: c.tiles.length, deck: c.tiles[0], wide: c.tiles.some((t) => g.world.flow?.[t] >= 94), span: +D(g, near, far).toFixed(1) } });
    }
    cands.sort((a, b) => a.d - b.d);
    if (!cands.length) return { error: 'no bridge laid' };
    const k = Math.min(cands.length - 1, +(flags.bridge || 0));
    return { ...cands[k], info: { ...cands[k].info, of: cands.length } };
  }
  
  /** Which ways the unit could step (16 directions from north clockwise; '#' blocked), heading against its waypoint, movers near. */
  function diag(g, u, d) {
    let ring = '';
    for (let k = 0; k < 16; k++) { const a = k * Math.PI / 8; ring += g.nav.canMove(u, u.x + Math.sin(a) * .15, u.z + Math.cos(a) * .15, d) ? '.' : '#'; }
    let ground = '';
    for (let k = 0; k < 16; k++) { const a = k * Math.PI / 8; ground += g.nav.canStand(u.x + Math.sin(a) * .15, u.z + Math.cos(a) * .15, d) ? '.' : '#'; }
    const wp = u.path?.[0] || u.goal;
    const near = g.movers.query(u.x, u.z, 1.2, []).filter((v) => v !== u && v.hp > 0).map((v) => `${v.type}#${v.id}${v.goal ? '' : '/idle'}@${D(g, u, v).toFixed(2)}`);
    return `ring ${ring} ground ${ground} yaw ${Math.atan2(Math.sin(u.yaw), Math.cos(u.yaw)).toFixed(2)} want ${wp ? Math.atan2(g.dx(u.x, wp.x), wp.z - u.z).toFixed(2) : '-'} wp ${wp ? `(${wp.x.toFixed(2)},${wp.z.toFixed(2)})` : '-'} path ${(u.path || []).slice(0, 4).map((q) => `(${q.x.toFixed(1)},${q.z.toFixed(1)})`).join(' ')} line ${wp ? g.nav.line(u, wp, d) : '-'} rev ${u.reverse} back ${(u.backUntil ?? -1) > g.time} near ${near.join(' ') || '-'}`;
  }
  

  /**
   * Player-style orders on the staged bridge with civ 0's units: each trial a mixed group of 18 (8 rifle squads, 4 tanks,
   * 2 armoured cars, 2 technicals, 2 scout buggies). Trials: 'blob across', 'blob back', 'column across' (one order per
   * unit a second apart, nearest first), 'both ways' (a second group from the far bank at the same time).
   */
  function orderTrials(g, stage, which = ['blob across', 'blob back', 'column across', 'both ways']) {
  const civ = g.civs[0];
  civ.res = { materials: 1e6, energy: 1e6 };
  const TYPES = [...Array(8).fill('rifle_squad'), ...Array(4).fill('tank'), 'armored_car', 'armored_car', 'technical', 'technical', 'scout_buggy', 'scout_buggy'];
  const clearAll = () => { for (const u of [...g.units.values()]) if (!u.auto && !ACTION_UNITS[u.type].air) { g.units.delete(u.id); } g.movers.clear(); };
  const reindex = () => { g.movers.clear(); for (const v of g.units.values()) if (!ACTION_UNITS[v.type].air && !v.inside) g.movers.add(v); };
  const group = (at) => { const out = []; for (const t of TYPES) { const u = g.spawn(civ, t, at, 2.2); if (u) out.push(u); } reindex(); return out; };
  const minutes = +(flags.minutes || 6);
  const run = (name, legs) => {
    // legs: [{ units, to, column }]
    const s = sampler(g, (u) => u.owner === 0);
    const all = legs.flatMap((l) => l.units);
    const t0 = g.time, pass0 = stats(g).crossPass || 0, gave0 = stats(g).gaveUp || 0, hop0 = stats(g).laneHop || 0;
    const pending = [];
    for (const l of legs) {
      if (!l.column) { const r = g.command(0, { c: 'move', units: l.units.map((u) => u.id), point: l.to }); if (r.error) return { name, error: r.error }; }
      else l.units.slice().sort((a, b) => D(g, a, l.to) - D(g, b, l.to)).forEach((u, k) => pending.push({ at: g.time + k * 1, u, to: l.to }));
    }
    const arrived = new Map();
    for (let i = 1; i <= minutes * 600; i++) {
      for (let k = pending.length - 1; k >= 0; k--) if (pending[k].at <= g.time) { const p = pending.splice(k, 1)[0]; g.command(0, { c: 'move', units: [p.u.id], point: p.to }); }
      g.tick(); g.outbox.length = 0;
      if (WATCH && WATCH[3] === name.replace(/ /g, '_') && g.time >= WATCH[1] && g.time <= WATCH[2]) {
        const u = g.units.get(WATCH[0]), d = u && ACTION_UNITS[u.type];
        if (u) { const wp = u.path?.[0] || u.goal; const want = wp ? Math.atan2(g.dx(u.x, wp.x), wp.z - u.z) : 0;
          const probe = [.01, .03, .07, .15].map((r) => g.nav.canMoveXZ(u.x, u.z, u.x + Math.sin(want) * r, u.z + Math.cos(want) * r, d, 0) ? 1 : 0).join('');
          console.log(`  t${g.time.toFixed(1)} #${u.id} (${u.x.toFixed(3)},${u.z.toFixed(3)}) tile ${u.tile} speed ${u.speed.toFixed(3)} blocked ${u.blocked} stall ${u.stall} probe ${probe} waiting ${u.waitingCrossing} ${diag(g, u, d)}`); }
      }
      if (i % 10 === 0) {
        s.sample();
        for (const l of legs) for (const u of l.units) if (!arrived.has(u.id) && u.hp > 0 && D(g, u, l.to) < 3.2 && !u.goal) arrived.set(u.id, g.time - t0);
        if (arrived.size === all.length) break;
      }
    }
    const left = all.filter((u) => !arrived.has(u.id));
    return { name, units: all.length, arrived: arrived.size, allIn: arrived.size === all.length ? +Math.max(...arrived.values()).toFixed(1) : null,
      median: +[...arrived.values()].sort((a, b) => a - b)[arrived.size >> 1]?.toFixed(1),
      left: left.map((u) => `${u.type}#${u.id}@(${u.x.toFixed(1)},${u.z.toFixed(1)})${g.nav.crossings.has(u.tile) ? 'DECK' : ''} goal ${u.goal ? 'yes' : 'no'} wait ${u.waitingCrossing} blocked ${u.blocked}`).slice(0, 8),
      crossPass: (stats(g).crossPass || 0) - pass0, gaveUp: (stats(g).gaveUp || 0) - gave0, laneHop: (stats(g).laneHop || 0) - hop0, ...summary(s.out) };
  };
  const results = [];
  clearAll(); let A = group(stage.near);
  if (which.includes('blob across') || which.includes('blob back')) {
    if (which.includes('blob across')) results.push(run('blob across', [{ units: A, to: stage.far }]));
    else { clearAll(); A = group(stage.far); }
    if (which.includes('blob back')) results.push(run('blob back', [{ units: A, to: stage.near }]));
  }
  if (which.includes('column across')) { clearAll(); A = group(stage.near); results.push(run('column across', [{ units: A, to: stage.far, column: true }])); }
  if (which.includes('both ways')) { clearAll(); A = group(stage.near); const B = group(stage.far); results.push(run('both ways', [{ units: A, to: stage.far }, { units: B, to: stage.near }])); }
    return results;
  }
  return { sampler, summary, stageBridge, orderTrials, diag, D, stats };
}
