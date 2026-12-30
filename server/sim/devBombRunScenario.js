// ------------------------------------------------------------------ 'fbbombrun' (fb/bombchevron, 2026-12-29)
// The bomb run captures (user: "change the bombing run line to something more resembling the gradient chevrons for the
// tide attack lanes"). Staged on a Blight lane map (tools/fb-shots.mjs --scenario=bombrun: -map-id hollow_vale
// -objective horde), so the Black Tide's gate lane for the first wave is drawn (amber chevrons into the gate); the
// breather is held open for the whole capture. Two of your bombers fly Strike orders whose planned runs the client draws:
//  - flat: on the flattest open ground beside the gate lane's approach, running the same way as the lane
//  - hill: on the steepest open slope beside the lane on its other side, heading with the lane or 45 degrees off it,
//    whichever crosses the most relief
// Both lie beside the drawn lane (its last 10 units into the gate), so a frame looking down the lane shows the Tide's lane
// and the bomb run side by side.
//  - shore (when there is one within 30 of the gate): along a shore, the run dry but its centre line within 1.7 of the
//    water for at least half its length, so it crosses the beach sand the client draws there
// They circle on their racetracks but never open the bay (no craters on the ground being compared), kept fuelled and
// alive. The client (GameBootstrap.BombRunShots.cs, group 'bombrun') selects each and frames its run at close, mid and
// far zoom with the gate lane in view.
import { isWater, T } from './constants.js';
import { dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { maxFuel } from './actionAir.js';
import { addDevTask } from './devFeedbackScenario.js';

// the run as the client draws it (Commander.AirWing.cs): line-up 7 short of the aim point, egress to about 4.8 past it
const RUN_FROM = -7, RUN_TO = 4.8;

export function stageBombRun(game) {
  const me = game.civs[0];
  const h = game.horde, lanes = h?.lanes || [];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  // hold the breather: the first wave's lane stays announced (state 'next') and nothing comes down it
  if (h && h.phase === 'prep') h.phaseEnd = game.time + 1800;
  const li = h?.next?.length ? h.next[0] : 0, L = lanes[li];
  const w = game.world;
  // the lane's last stretch into the gate (the client draws at most 10 of it), else a heading out from your base
  const gate = L ? { x: L.gx, z: L.gz } : { x: wrapX(home.x + 8), z: home.z };
  let ux = 1, uz = 0;
  if (L) { const dx = dxBetween(L.ax, L.gx), dz = L.gz - L.az, len = Math.hypot(dx, dz) || 1; ux = dx / len; uz = dz / len; }
  const laneH = Math.atan2(ux, uz);
  // a candidate run (aim point, heading): its ground along the whole run, sampled every half unit on its centre line
  // and a blast to either side; null where any of it is water, mountain or off the map
  const sample = (ax, az, hd) => {
    const fx = Math.sin(hd), fz = Math.cos(hd);
    let lo = Infinity, hi = -Infinity, forest = 0, n = 0;
    for (let s = RUN_FROM; s <= RUN_TO; s += .5) for (const c of [-.8, 0, .8]) {
      const t = tileAt(wrapX(ax + fx * s + fz * c), az + fz * s - fx * c);
      if (t < 0 || isWater(w.terr[t]) || w.river[t] || w.lake?.[t] || w.terr[t] >= T.MOUNTAIN) return null;
      const e = w.elev[t]; lo = Math.min(lo, e); hi = Math.max(hi, e);
      if (w.terr[t] === T.FOREST) forest++;
      n++;
    }
    return { range: hi - lo, forest: forest / n };
  };
  // flat: beside the approach (2-9 units out from the gate, 3.5-6 to either side: clear of the lane's 3.2 width), the
  // flattest with the fewest trees
  let flat = null;
  for (let t = 2; t <= 9; t += 1) for (const side of [-1, 1]) for (let off = 3.5; off <= 6; off += .5) {
    const ax = wrapX(gate.x - ux * t + side * uz * off), az = gate.z - uz * t - side * ux * off;
    const r = sample(ax, az, laneH);
    if (!r) continue;
    const score = r.range + r.forest * .3 + Math.abs(off - 4.5) * .01;
    if (!flat || score < flat.score) flat = { x: ax, z: az, h: laneH, score, range: r.range, side };
  }
  // hill: beside the lane on the other side (1-10 out from the gate, 3-6.5 off it), the most relief under the run
  // (few trees); if that side has no room, the same side as the flat run but clear of it
  let hill = null;
  for (const pass of [0, 1]) {
    for (let t = 1; t <= 10; t += 1) for (const side of [-1, 1]) for (let off = 3; off <= 6.5; off += .5) {
      if (flat && (pass === 0) !== (side !== flat.side)) continue;
      const ax = wrapX(gate.x - ux * t + side * uz * off), az = gate.z - uz * t - side * ux * off;
      if (flat && Math.hypot(dxBetween(flat.x, ax), az - flat.z) < 6) continue;
      for (const turn of [0, -1, 1]) {
        const hd = laneH + turn * Math.PI / 4, r = sample(ax, az, hd);
        if (!r || r.forest > .25) continue;
        const score = r.range - r.forest * .2 - Math.abs(turn) * .01;
        if (!hill || score > hill.score) hill = { x: ax, z: az, h: hd, score, range: r.range };
      }
    }
    if (hill) break;
  }
  // shore: the run on dry ground hugging the water's edge (the client's beach sand), any heading of eight
  const wet = (x, z) => { const t = tileAt(wrapX(x), z); return t >= 0 && (isWater(w.terr[t]) || w.river[t] || w.lake?.[t]); };
  const nearWater = (x, z) => { for (let k = 0; k < 6; k++) { const a = k * Math.PI / 3; for (const r of [1.1, 1.7]) if (wet(x + Math.sin(a) * r, z + Math.cos(a) * r)) return true; } return false; };
  let shore = null;
  for (let iz = -30; iz <= 30; iz += 1) for (let ix = -30; ix <= 30; ix += 1) {
    if (ix * ix + iz * iz > 900) continue;
    const ax = wrapX(gate.x + ix), az = gate.z + iz;
    if ([flat, hill].some((o) => o && Math.hypot(dxBetween(o.x, ax), az - o.z) < 6)) continue;
    for (let k = 0; k < 8; k++) {
      const hd = k * Math.PI / 4, r = sample(ax, az, hd);
      if (!r || r.forest > .25) continue;
      let wetN = 0, n = 0;
      for (let s = RUN_FROM; s <= RUN_TO; s += .5, n++) if (nearWater(ax + Math.sin(hd) * s, az + Math.cos(hd) * s)) wetN++;
      const score = wetN / n - r.forest * .2;
      if (wetN / n >= .5 && (!shore || score > shore.score)) shore = { x: ax, z: az, h: hd, score, range: r.range, wet: wetN / n };
    }
  }
  const bombers = [];
  for (const [kind, spot] of [['flat', flat], ['hill', hill], ['shore', shore]]) {
    if (!spot) continue;
    let u = null;
    for (const r of [.05, .3, .6, 1, 1.5]) { u = game.spawn(me, 'bomber', { x: home.x, z: home.z }, r); if (u) break; }
    if (!u) continue;
    game.command(me.id, { c: 'airMission', mission: 'strike', units: [u.id], point: { x: spot.x, z: spot.z } });
    if (u.airOrder) { u.airOrder.h = spot.h; u.airOrder.shift = 0; }
    bombers.push({ kind, u, spot });
  }
  addDevTask(game, { name: 'fbbombrun', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    if (h && h.phase === 'prep' && h.phaseEnd < game.time + 600) h.phaseEnd = game.time + 1800;
    for (const { u, spot } of bombers) {
      if (game.units.get(u.id) !== u) continue;
      u.hp = Math.max(u.hp, u.maxHp * .9);
      u.fuel = maxFuel(game, u);
      // circle the racetrack, never open the bay: a run that lines up is put back on the circuit
      if (u.run && u.run.phase === 'run') { u.run.phase = 'circuit'; u.run.drop = 0; u.run.since = game.time; }
      if (u.airOrder?.kind !== 'strike' && !u.grounded) {
        game.command(me.id, { c: 'airMission', mission: 'strike', units: [u.id], point: { x: spot.x, z: spot.z } });
        if (u.airOrder) { u.airOrder.h = spot.h; u.airOrder.shift = 0; }
      }
    }
  } });
  game.refreshVisibility();
  const runOf = (b) => ({ id: b.u.id, kind: b.kind, x: b.spot.x, z: b.spot.z, h: b.spot.h, range: b.spot.range, ...(b.spot.wet != null && { wet: b.spot.wet }) });
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbbombrun', arena: tileAt(gate.x, gate.z), A: bombers.map((b) => b.u.id), B: [],
      fb: { map: game.mapId, home: { id: home.id, x: home.x, z: home.z }, gate: { x: gate.x, z: gate.z, ux, uz, lane: L ? L.name : null }, runs: bombers.map(runOf) },
    } },
  };
}
