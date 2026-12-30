// ------------------------------------------------------------------ 'fbinfantry' (fb/infantryanim, 2026-12-29)
// The infantry motion captures (user: "the damage flinch that infantry has look so horrible and so does the kneel and
// there is no transition animation between stances", "The little dig-in lines that infantry get look horrible", "the
// infantry leave wheels tracks, they should not"). A sandbox: on the levellest open ground near your headquarters, in a
// row across heading d,
//   dig     a rifle squad halted there: it digs in at the ordinary rule (infantryBehaviour.js DIG), foxholes about 18 s in,
//           deeper about 48 s in
//   stance  a rifle squad a dev task walks through stand, kneel, prone, kneel, stand and a dive every 24 s, with small
//           hits of 1-2.5 hp (a third of the men or so flinch) and, every third round, one man killed (the casualty's beat)
//   walk    a rifle squad shuttling 1.2 sideways and back: moving and halting every 8 s (the gait to idle blend)
// 2.0-3.1 beyond the row, the marks lane: a rifle squad, the repair drone team and an IFV (mech_infantry) driving 3 across
// and back every 15 s (foot units leave no tread or tyre marks; the IFV keeps its tracks); on the steepest open ground within
// 30 of the HQ a fourth squad on the same round as the stance squad (the kneel and the transitions on a slope), and on the
// nearest desert a fifth digging in (foxholes in sand). Nothing is hurt but the two squads on the round.
// The client (GameBootstrap.InfantryShots.cs, tools/fb-shots.mjs --scenario=infantry) frames each close, by day and night,
// in clear weather, rain (mud) and lying snow.
import { isWater, T } from './constants.js';
import { NB } from './hex.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { moveGroup } from './actionOrders.js';
import { POSTURE, setPosture } from './behaviour.js';
import { addDevTask } from './devFeedbackScenario.js';

const OPEN = [T.GRASS, T.PLAINS];
const ROW = [-1, 0, 1.1];   // dig, stance, walk: their place across d
const LANE = [{ type: 'rifle_squad', along: 2.0 }, { type: 'repair_drone_team', along: 2.5 }, { type: 'mech_infantry', along: 3.1 }];
// the stance squad's round (seconds into the 24 s round): its posture and the hits it takes (hp)
const STANCE = [[0, 'STAND'], [4, 'COVER'], [9, 'PRONE'], [14, 'COVER'], [18, 'STAND'], [20, 'DIVE'], [21.2, 'STAND']];
const HITS = [[1.5, 2], [6, 1.5], [7.2, 2.5], [11, 1.5], [16, 1]];   // 8.5 hp a round: under one man's share (9), so the round's heal keeps them all
const ROUND = 24, KILL_AT = 19;

export function stageInfantry(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const open = (t) => t >= 0 && OPEN.includes(w.terr[t]) && !isWater(w.terr[t]) && !w.road[t] && !w.river[t] && !w.lake?.[t] && !game.urban?.[t] && !game.ruins?.has(t);
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const stand = (p) => game.nav.canStand(p.x, p.z, ACTION_UNITS.mech_infantry);
  const at = (c, d, along, side = 0) => ({ x: wrapX(c.x + d.x * along - d.z * side), z: c.z + d.z * along + d.x * side });
  const ok = (p) => open(tileAt(p.x, p.z)) && stand(p);
  // trees: the client scatters them on open ground beside a wood, so the row keeps 3 (else 2) from any forest hex (and likes open country)
  const forest = []; for (let t = 0; t < w.terr.length; t++) if (w.terr[t] === T.FOREST) forest.push(centerOf(t));
  const woods = (p, r) => { let n = 0; for (const q of forest) if (Math.abs(dxBetween(p.x, q.x)) < r && Math.abs(q.z - p.z) < r && distance(p, q) < r) n++; return n; };
  // of the places round `near` (36 headings, out to maxR) whose points are all open ground, the levellest (grass first)
  const levellest = (near, maxR, pointsOf, heading, clear = 0) => {
    let best = null, bestScore = Infinity;
    for (let a = 0; a < 36; a++) for (let r = 0; r <= maxR; r += 1) {
      const ang = a / 36 * Math.PI * 2, d = heading || { x: Math.cos(ang), z: Math.sin(ang) };
      const c = { x: wrapX(near.x + Math.cos(ang) * r), z: near.z + Math.sin(ang) * r };
      const pts = pointsOf(c, d);
      if (!pts.every(ok)) continue;
      if (clear && pts.some((p) => woods(p, clear))) continue;
      const e = pts.map((p) => elevAt(p.x, p.z));
      const grass = pts.filter((p) => w.terr[tileAt(p.x, p.z)] === T.GRASS).length / pts.length;
      const score = Math.max(...e) - Math.min(...e) + r * .01 + (1 - grass) * .3 + (clear ? woods(c, 4) * .02 : 0);
      if (score < bestScore) { bestScore = score; best = { c, d }; }
    }
    return best;
  };
  // the row (each squad with .4 of open ground round it, the walk squad's whole leg), then the lane beside it on the same heading
  const rowPoints = (c, d) => [...ROW, ROW[2] + 1.2].flatMap((s) => [-.4, 0, .4].flatMap((a) => [at(c, d, a, s - .4), at(c, d, a, s), at(c, d, a, s + .4)]));
  const rowSpot = levellest(home, 30, rowPoints, null, 3) || levellest(home, 30, rowPoints, null, 2) || levellest(home, 30, rowPoints), best = rowSpot || { c: { x: wrapX(home.x + 6), z: home.z }, d: { x: 1, z: 0 } };
  const { c, d } = best;
  const lanePoints = (lc) => LANE.flatMap((l) => [-1.6, -.8, 0, .8, 1.6].map((s) => at(lc, d, l.along - LANE[1].along, s)));
  const laneSpot = levellest(at(c, d, LANE[1].along, 0), 8, lanePoints, d);
  const lc = laneSpot ? laneSpot.c : at(c, d, LANE[1].along, 0);   // the lane's centre (its middle squad's line)
  const laneAt = (i, side) => at(lc, d, LANE[i].along - LANE[1].along, side);
  const yaw = Math.atan2(d.x, d.z);
  // the steepest open ground within 30 of the HQ, away from the row: the kneel on a slope
  let slope = null, steep = 0;
  for (let t = 0; t < w.terr.length; t++) {
    if (!open(t)) continue;
    const ct = centerOf(t);
    if (distance(ct, home) > 30 || distance(ct, c) < 2.5) continue;
    for (let k = 0; k < 6; k++) {
      const n = NB[t * 6 + k];
      if (!open(n)) continue;
      const g = Math.abs(w.elev[n] - w.elev[t]);
      const cn = centerOf(n), p = { x: wrapX(ct.x + dxBetween(ct.x, cn.x) * .5), z: (ct.z + cn.z) * .5 };
      if (g > steep && stand(p)) { steep = g; slope = { x: p.x, z: p.z, facing: Math.atan2(dxBetween(cn.x, ct.x), ct.z - cn.z) }; }
    }
  }
  // the nearest desert to the HQ: a squad digging in on sand
  let sand = null, sandD = Infinity;
  for (let t = 0; t < w.terr.length; t++) {
    if (w.terr[t] !== T.DESERT || w.road[t] || w.river[t] || w.lake?.[t] || game.urban?.[t] || game.ruins?.has(t)) continue;
    const ct = centerOf(t), dd = distance(ct, home);
    if (dd < sandD && stand(ct)) { sandD = dd; sand = { ...ct, kind: 'desert' }; }
  }
  // none within 60: the nearest beach (open ground on the sea, its shore band drawn as sand), a little toward the water
  if (sandD > 60) for (let t = 0; t < w.terr.length; t++) {
    if (!open(t)) continue;
    const ct = centerOf(t), dd = distance(ct, home);
    if (dd >= sandD || dd < 3) continue;
    for (let k = 0; k < 6; k++) {
      const n = NB[t * 6 + k];
      if (n < 0 || !isWater(w.terr[n])) continue;
      const cn = centerOf(n), p = { x: wrapX(ct.x + dxBetween(ct.x, cn.x) * .3), z: ct.z + (cn.z - ct.z) * .3 };
      if (stand(p)) { sandD = dd; sand = { ...p, kind: 'beach' }; break; }
    }
  }
  const put = (type, p) => { for (const r of [.05, .3, .6, 1]) { const u = game.spawn(me, type, p, r); if (u) return u; } return null; };
  const face = (u, a) => { if (u) Object.assign(u, { mode: 'guard', yaw: a }); return u; };
  const [dig, stance, walk] = ROW.map((s) => face(put('rifle_squad', at(c, d, 0, s)), yaw));
  const lane = LANE.map((l, i) => face(put(l.type, laneAt(i, -1.6)), yaw - Math.PI / 2));
  const kneel = slope ? face(put('rifle_squad', slope), slope.facing) : null;
  const sandDig = sand ? face(put('rifle_squad', sand), yaw) : null;
  const t0 = game.time;
  if (dig) dig.haltAt = t0 - 2;
  if (sandDig) sandDig.haltAt = t0 - 2;   // its first foxholes about 18 s in, the deeper ones about 48 s in (DIG.first 20, second 50)
  const walkEnds = [at(c, d, 0, ROW[2]), at(c, d, 0, ROW[2] + 1.2)];
  const laneEnds = (i) => [laneAt(i, -1.6), laneAt(i, 1.6)];
  let walkLeg = -1, laneLeg = -1;
  const alive = (u) => u && game.units.get(u.id) === u && u.hp > 0;
  const still = (u) => { u.haltAt = game.time; u.dug = 0; };   // no digging in for these
  /** The stance round for squad u (its own phase, hits and heal). */
  const rounder = (u) => {
    let phase = -1, hit = -1, round = -1;
    return (t) => {
      if (!alive(u)) return;
      const inRound = t % ROUND, r = Math.floor(t / ROUND);
      still(u);
      const per = u.maxHp / (ACTION_UNITS[u.type].men || 1);
      if (r !== round) {   // a new round: the wounded men's hp back (the dead stay dead), hits from the top
        round = r; hit = -1;
        u.hp = Math.min(u.maxHp, Math.max(per * 4, Math.ceil(u.hp / per - 1e-6) * per));
      }
      let p = 0; while (p + 1 < STANCE.length && STANCE[p + 1][0] <= inRound) p++;
      const want = POSTURE[STANCE[p][1]], until = (p + 1 < STANCE.length ? STANCE[p + 1][0] : ROUND) - inRound;
      if (p !== phase || u.posture !== want) { phase = p; u.postureUntil = 0; setPosture(game, u, want, until + .3); }
      while (hit + 1 < HITS.length && HITS[hit + 1][0] <= inRound) { hit++; u.hp = Math.max(per * 3, u.hp - HITS[hit][1]); }
      if (r % 3 === 2 && hit === HITS.length - 1 && inRound >= KILL_AT) { hit++; u.hp = Math.max(per * 3, u.hp - per); }
    };
  };
  const rounds = [rounder(stance), rounder(kneel)];
  addDevTask(game, { name: 'fbinfantry', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    const t = game.time - t0;
    for (const step of rounds) step(t);
    const wl = Math.floor(t / 8) % 2;
    if (alive(walk) && wl !== walkLeg) { walkLeg = wl; still(walk); moveGroup(game, [walk], walkEnds[1 - wl]); }
    const ll = Math.floor(t / 15) % 2;
    if (ll !== laneLeg) { laneLeg = ll; lane.forEach((u, i) => { if (alive(u)) moveGroup(game, [u], laneEnds(i)[1 - ll]); }); }
    for (const u of [dig, sandDig, walk, ...lane]) if (alive(u)) u.hp = Math.max(u.hp, u.maxHp);
  } });
  game.refreshVisibility();
  const id = (u) => (u ? u.id : -1);
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbinfantry', arena: tileAt(c.x, c.z), A: [dig, stance, walk, kneel, sandDig, ...lane].filter(Boolean).map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: c, row: { x: d.x, z: d.z }, yaw,
        dig: id(dig), stance: id(stance), walk: id(walk), kneel: id(kneel), sandDig: id(sandDig), sand, lane: lane.map(id),
        digAt: at(c, d, 0, ROW[0]), stanceAt: at(c, d, 0, ROW[1]), walkAt: at(c, d, 0, ROW[2] + .6),
        laneAt: lc, found: { row: !!rowSpot, lane: !!laneSpot }, slope: slope ? { x: slope.x, z: slope.z, facing: slope.facing, rise: steep } : null, round: ROUND },
    } },
  };
}
