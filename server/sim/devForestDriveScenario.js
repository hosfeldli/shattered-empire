// fb/forestdrive (2026-12-29): capture stagings for heavy hulls in forest (sandbox only, dev; tools/fb-shots.mjs
// --scenario=forest / forestworn, client group 'forest' in GameBootstrap.FeedbackShots.cs reuses the 'fb' reply point).
//   'fbforest'      the straightest forest run near your headquarters (at least 6 forest hexes, no roads), a column of
//                   four tanks and an armoured car at its near edge ordered through it, two rifle squads following
//                   (the "before" of this staging is the same key on the base build: no slowdown, no lane)
//   'fbforestworn'  the same wood after a long match: the run worn to a dirt road (30 heavy passes), a branch to a
//                   track (12), two trails, and a column of two tanks driving the road
import { T } from './constants.js';
import { NB } from './hex.js';
import { centerOf, distance } from './actionNavigation.js';
import { moveGroup } from './actionOrders.js';
import { notePassage, rutsStep, RUTS } from './forestDrive.js';
import { ACTION_UNITS } from './actionDefinitions.js';

const nbOf = (t, d) => NB[t * 6 + d];
const OPEN = [T.GRASS, T.PLAINS, T.DESERT, T.TUNDRA, T.ASH];
const pt = (o) => ({ x: o.x, z: o.z });

/** Forest runs from hex t in direction d: [open, forest x len, open], or null. */
function runFrom(w, t, d, len) {
  if (!OPEN.includes(w.terr[t]) || w.road[t]) return null;
  const seq = [t]; let c = t;
  for (let k = 0; k <= len; k++) { c = nbOf(c, d); if (c < 0) return null; seq.push(c); }
  const inner = seq.slice(1, len + 1);
  if (!inner.every((x) => w.terr[x] === T.FOREST && !w.road[x])) return null;
  const end = seq[len + 1];
  return OPEN.includes(w.terr[end]) && !w.road[end] ? seq : null;
}

function findRun(game, home) {
  const w = game.world;
  let best = null, bestD = Infinity;
  for (const len of [8, 7, 6, 5]) {
    for (let t = 0; t < w.terr.length; t++) {
      if (!OPEN.includes(w.terr[t])) continue;
      const dd = distance(centerOf(t), home);
      if (dd < 6 || dd > 60 || dd >= bestD) continue;
      for (let d = 0; d < 6; d++) { const s = runFrom(w, t, d, len); if (s) { best = { seq: s, d }; bestD = dd; break; } }
    }
    if (best) return best;
  }
  return null;
}

export function stageForestDrive(game, key) {
  const me = game.civs[0];
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const run = findRun(game, home);
  if (!run) return { error: 'No forest run near your base.' };
  for (const [id, u] of [...game.units]) if (u.owner === me.id) game.units.delete(id);
  game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const { seq, d } = run;
  const start = centerOf(seq[0]), end = centerOf(seq[seq.length - 1]);
  const back = nbOf(seq[0], (d + 3) % 6);
  const behind = back >= 0 ? centerOf(back) : start;
  const put = (type, p) => { for (const r of [.05, .3, .6, 1, 1.5]) { const u = game.spawn(me, type, p, r); if (u) return u; } return null; };
  if (key === 'fbforestworn') {
    const tank = ACTION_UNITS.tank;
    const wear = (path, n) => { for (let i = 0; i < n; i++) for (let k = 0; k + 1 < path.length; k++) notePassage(game, path[k], path[k + 1], tank); };
    wear(seq, RUTS.levels[2]);
    // a branch off the middle of the run, two trails off the branch
    const mid = seq[Math.floor(seq.length / 2)], side = (d + 1) % 6;
    const branch = [mid]; let c = mid;
    for (let k = 0; k < 4; k++) { c = nbOf(c, side); if (c < 0) break; branch.push(c); }
    wear(branch, RUTS.levels[1]);
    for (const off of [2, 5]) {
      const from = branch[Math.min(2, branch.length - 1)], trail = [from]; let x = from;
      for (let k = 0; k < 3; k++) { x = nbOf(x, (d + off) % 6); if (x < 0) break; trail.push(x); }
      wear(trail, RUTS.levels[0]);
    }
    for (const r of game.ruts.values()) if (r.f === 2) r.fa = game.time - RUTS.settle - 1;
    rutsStep(game, 0); rutsStep(game, 0);
    const col = ['tank', 'tank'].map((type, i) => put(type, i ? behind : start)).filter(Boolean);
    if (col.length) moveGroup(game, col, end);
    return { reply: { t: 'ack', scenario: { name: key, arena: seq[0], A: col.map((u) => u.id), B: [], fb: { start: pt(start), end: pt(end), mid: pt(centerOf(mid)) } } } };
  }
  const tanks = [0, 1, 2, 3].map((i) => put('tank', i === 0 ? start : behind)).filter(Boolean);
  const car = put('armored_car', behind);
  const squads = [put('rifle_squad', behind), put('rifle_squad', behind)].filter(Boolean);
  if (tanks.length) moveGroup(game, car ? [...tanks, car] : tanks, end);
  if (squads.length) moveGroup(game, squads, end);
  const ids = [...tanks, ...(car ? [car] : []), ...squads].map((u) => u.id);
  return { reply: { t: 'ack', scenario: { name: key, arena: seq[0], A: ids, B: [], fb: { start: pt(start), end: pt(end), mid: pt(centerOf(seq[Math.floor(seq.length / 2)])) } } } };
}
