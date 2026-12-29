// THE AI AS A BLIGHT DEFENDER AND ALLY (blightally, 2026-12-22; docs/blight/DESIGN.md §10, BALANCE.md §10).
//
// Evidence: in the user's 0.12.0 Survival run (match e61a5e, Last Bastion, Veteran) the AI ally fell at about minute 70;
// its telemetry shows its income falling from ~1,750 to ~460 a minute with 1,000-1,700 materials banked (a "stalemate"
// strategic missile programme saved for a silo against the Blight) and its army shrinking from 70 to 13. In blight-sim the
// AI pair lost every tier on Citadel Hill and Last Bastion seed 5 Veteran on wave 11, when the third lane opens: the AI
// held only the gate of the coming wave nearest its base and within 50 of it (horde.laneHold), so Last Bastion's East Gate
// (51 from both starts, open from wave 1) was held by nobody, and both AIs stacked on the same gate.
//
// What the AI does now in the co-op Blight modes (actionAI.blightStep calls in here):
//   - Sectors (blightSectors): every lane has an owner. A lane a human (or the sims' scripted stand-in) visibly holds
//     (its army and works within 14 of the gate, SECTOR.claim) is the human's; the AIs share the rest, nearest first with
//     a load penalty so two AIs split the gates instead of stacking. Recomputed every pass: when a lane opens, a seat falls
//     or the human moves, the sectors follow (re-garrison).
//   - Deployment (blightDefend): at each of its lanes in use (the coming wave's from the last 25 s of the breather, a lane
//     opening for the first time from the start of the breather) an infantry screen stands just inside the gate,
//     artillery stands behind it (by its range), and the vehicles are a mobile reserve behind the screen that goes to the
//     lane under the heaviest pressure (the Mire's mass at the gate). With none of its lanes in use it sends its guns and
//     reserve to support the teammate's lane under pressure (behind that line), and keeps its screen on its own nearest
//     lane.
//   - Falling back (breaking): a lane's local strength under 35 % of its peak this wave, with the Mire massed at the gate,
//     breaks: its troops disengage to the nearest line a teammate holds (the human's first), else the base, and hold there
//     for the rest of the wave instead of dying in place.
//   - Field works (fortifyLanes): between waves, the gate works (fortifyGate: bunker, turrets, then the
//     emplacements) at every lane of its sector that is open or opens within two waves (the coming wave's and a newly
//     opened lane's first), plus a trench across each gate (a fire line the Mire must fill before it flows on). Lost
//     works are rebuilt (the slots remember their structure).
//   - The miremoves hook: blightThreat() adds any `h.moves` entry ({ x, z, n }: an active Mire move such as a flank
//     surge or a breach pile, written by mire.js) near a gate to that lane's pressure, so the reserve answers it.
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { constructDefense, trenchLine } from './actionBases.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { moveGroup, needsOrder } from './actionAIOps.js';
import { mireThreats } from './mire.js';

export const SECTOR = { claim: 250, claimShare: .25, near: 14, load: 15 };
export const DEFEND = { screenOut: .8, gunsBack: 2.6, reserveBack: 2.4, supportBack: 3, near: 3.5, breakAt: .35, breakMass: 40, breakPeak: 300, local: 10,
  preWave: 25, mass: 14 };

const r2 = (n) => Math.round(n * 100) / 100;
const r3 = (n) => Math.round(n * 1000) / 1000;
const val = (u) => { const d = ACTION_UNITS[u.type]; return ((d?.cost?.materials || 0) + (d?.cost?.energy || 0)) * Math.min(1, u.hp / (u.maxHp || d?.hp || 1)); };
const humanLike = (c) => !c.isAI || !!c.standIn;   // standIn: a scripted stand-in for a human (tools/blight-sim --turtle)

/** A seat's main base (highest tier, then lowest id), else its start. */
export function homeOf(game, c) {
  let best = null;
  for (const s of game.sites) if (s.owner === c.id && s.slots && s.hq && (!best || s.tier > best.tier || s.tier === best.tier && s.id < best.id)) best = s;
  return best || game.sites[c.id] || null;
}

/** horde.laneHold for one lane: a point 6 inside its gate toward `home`, with (ox, oz) the unit direction out through it. */
export function laneHoldFor(L, home) {
  const dx = dxBetween(L.gx, home.x), dz = home.z - L.gz, len = Math.hypot(dx, dz) || 1, k = Math.min(len, 6) / len;
  return { x: r2(wrapX(L.gx + dx * k)), z: r2(L.gz + dz * k), ox: r3(-dx / len), oz: r3(-dz / len) };
}

/** The pressure at a lane's gate: the Mire's mass near it, plus any active Mire move there (the miremoves hook). */
export function blightThreat(game, L, threats) {
  let n = 0;
  for (const t of threats) if (Math.hypot(dxBetween(L.gx, t[0]), t[1] - L.gz) < DEFEND.mass + (L.width || 0) * .5) n += t[2];
  const moves = game.horde?.moves;
  if (Array.isArray(moves)) for (const m of moves) if (m && Number.isFinite(m.x) && Math.hypot(dxBetween(L.gx, m.x), m.z - L.gz) < DEFEND.mass + 6) n += m.n || 60;
  return n;
}

const cache = new WeakMap();
/**
 * The owner of every lane (lane index -> civ id, -1 none) for the co-op team: a lane a human visibly holds is the human's,
 * the AIs share the rest (nearest first, SECTOR.load per lane already taken). Null off lane maps. One pass per tick.
 */
export function blightSectors(game) {
  const h = game.horde;
  if (!h?.lanes?.length) return null;
  const hit = cache.get(game);
  if (hit && hit.tick === game.tickN) return hit.owner;
  const seats = game.civs.filter((c) => !c.horde && c.alive).sort((a, b) => a.id - b.id);
  const owner = h.lanes.map(() => -1);
  const humans = seats.filter(humanLike), ais = seats.filter((c) => !humanLike(c));
  if (humans.length) {
    const idx = new Map(humans.map((c, i) => [c.id, i]));
    const pres = h.lanes.map(() => humans.map(() => 0)), total = humans.map(() => 0);
    const add = (o, x, z, v) => {
      const i = idx.get(o);
      if (i === undefined) return;
      total[i] += v;
      for (let l = 0; l < h.lanes.length; l++) { const L = h.lanes[l]; if (Math.hypot(dxBetween(L.gx, x), z - L.gz) < SECTOR.near) pres[l][i] += v; }
    };
    for (const u of game.units.values()) if (u.hp > 0 && idx.has(u.owner) && !u.auto && !ACTION_UNITS[u.type]?.air) add(u.owner, u.x, u.z, val(u));
    for (const b of game.buildings.values()) if (b.hp > 0 && idx.has(b.owner) && ACTION_BUILDINGS[b.type]?.field) { const d = ACTION_BUILDINGS[b.type]; add(b.owner, b.x, b.z, (d.cost?.materials || 0) + (d.cost?.energy || 0)); }
    for (let l = 0; l < h.lanes.length; l++) {
      let best = -1, bv = 0;
      for (let i = 0; i < humans.length; i++) if (pres[l][i] >= Math.max(SECTOR.claim, total[i] * SECTOR.claimShare) && pres[l][i] > bv) { bv = pres[l][i]; best = i; }
      if (best >= 0) owner[l] = humans[best].id;
    }
  }
  const pool = ais.length ? ais : humans;
  const homes = pool.map((c) => homeOf(game, c));
  const dist = (l, i) => (homes[i] ? Math.hypot(dxBetween(homes[i].x, h.lanes[l].gx), h.lanes[l].gz - homes[i].z) : 1e9);
  const open = [];
  for (let l = 0; l < h.lanes.length; l++) if (owner[l] < 0) open.push(l);
  open.sort((a, b) => Math.min(...pool.map((_, i) => dist(a, i))) - Math.min(...pool.map((_, i) => dist(b, i))) || a - b);
  const load = pool.map(() => 0);
  for (const l of open) {
    let best = -1, bc = Infinity;
    for (let i = 0; i < pool.length; i++) { const c = dist(l, i) + SECTOR.load * load[i]; if (c < bc - 1e-9) { bc = c; best = i; } }
    if (best >= 0) { owner[l] = pool[best].id; load[best]++; }
  }
  cache.set(game, { tick: game.tickN, owner });
  return owner;
}

const roleOf = (u) => { const d = ACTION_UNITS[u.type]; return d.cat === 'artillery' ? 'gun' : d.move === 'infantry' ? 'screen' : 'reserve'; };

function behind(hold, back, side = 0) {
  return { x: wrapX(hold.x - hold.ox * back - hold.oz * side), z: hold.z - hold.oz * back + hold.ox * side };
}

/** Units sent to a point: those that need the order, in groups (the urgent ones bypass the plan's group-order budget). */
function send(game, units, point, mode, urgent = false) {
  const go = units.filter((u) => needsOrder(game, u, point, DEFEND.near));
  for (let i = 0; i < go.length; i += 24) moveGroup(game, go.slice(i, i + 24), point, { mode, ...(urgent && { urgent: true }) });
  return go.length;
}

/**
 * The co-op deployment (blightStep, lane maps): returns true when it placed the army (false: nothing to hold now).
 * `ground`: the armed ground units free for the hold (not striking, not on another job, not broken or in a tactical move).
 */
export function blightDefend(game, civ, p, home, ground) {
  const h = game.horde, owner = blightSectors(game);
  if (!owner || !home) return false;
  const wave = h.phase === 'wave';
  const list = wave ? h.cur : h.next;
  const fresh = !wave && list.some((i) => h.lanes[i]?.opens === h.wave + 1 && h.wave + 1 > 1 && owner[i] === civ.id);
  if (!wave && !fresh && h.phaseEnd - game.time > DEFEND.preWave) return false;
  const threats = wave ? mireThreats(h, []) : [];
  // the fall-back record of this wave (per lane: the local peak, and where a broken lane fell back to)
  const bl = p.blightLines && p.blightLines.wave === h.wave && wave ? p.blightLines : (p.blightLines = { wave: wave ? h.wave : -1, peak: {}, fell: {} });
  const mine = list.filter((i) => owner[i] === civ.id);
  const holds = mine.map((i) => laneHoldFor(h.lanes[i], home));
  const roles = { screen: [], gun: [], reserve: [] };
  for (const u of [...ground].sort((a, b) => a.id - b.id)) roles[roleOf(u)].push(u);
  if (!mine.length) {
    // none of its lanes in use: guns and reserve support the teammate's lane under the most pressure (behind that line);
    // the screen holds its own nearest open lane (or the base)
    let sup = null, sv = -1;
    for (const i of list) {
      const L = h.lanes[i], o = game.civs[owner[i]];
      if (!L || !o || o.id === civ.id) continue;
      const v = wave ? blightThreat(game, L, threats) : 0, d = Math.hypot(dxBetween(home.x, L.gx), L.gz - home.z);
      if (v > sv + 1e-9 || v === sv && sup && d < sup.d) { sv = v; sup = { L, o, d }; }
    }
    let own = null, od = Infinity;
    for (let i = 0; i < h.lanes.length; i++) {
      const L = h.lanes[i];
      if (owner[i] !== civ.id || L.opens > h.wave + 1) continue;
      const d = Math.hypot(dxBetween(home.x, L.gx), L.gz - home.z);
      if (d < od) { od = d; own = L; }
    }
    const post = own ? laneHoldFor(own, home) : { x: home.x, z: home.z, ox: 0, oz: 0 };
    send(game, roles.screen, own ? { x: wrapX(post.x + post.ox * DEFEND.screenOut), z: post.z + post.oz * DEFEND.screenOut } : post, 'assault');
    if (sup) {
      const line = laneHoldFor(sup.L, homeOf(game, sup.o) || home);
      send(game, roles.reserve, behind(line, DEFEND.supportBack), 'assault');
      for (const g of roles.gun) send(game, [g], behind(line, DEFEND.supportBack + Math.min(5, ACTION_UNITS[g.type].range * .45)), 'assault');
    } else {
      send(game, roles.reserve, behind(post, DEFEND.reserveBack), 'assault');
      for (const g of roles.gun) send(game, [g], behind(post, DEFEND.gunsBack + Math.min(5, ACTION_UNITS[g.type].range * .45)), 'assault');
    }
    return true;
  }
  // each lane's share: screen and guns spread over the lanes (nearest first, balanced), the reserve to the most pressed
  const split = (units) => {
    const out = holds.map(() => []);
    for (const u of units) {
      let best = 0, bc = Infinity;
      const least = Math.min(...out.map((a) => a.length));
      for (let k = 0; k < holds.length; k++) { const c = distance(u, holds[k]) + 6 * (out[k].length - least); if (c < bc - 1e-9) { bc = c; best = k; } }
      out[best].push(u);
    }
    return out;
  };
  const screens = split(roles.screen), guns = split(roles.gun);
  let hot = 0, hv = -1;
  const press = mine.map((i) => (wave ? blightThreat(game, h.lanes[i], threats) : 0));
  press.forEach((v, k) => { if (v > hv + 1e-9) { hv = v; hot = k; } });
  for (let k = 0; k < mine.length; k++) {
    const i = mine[k], L = h.lanes[i], hold = holds[k];
    let line = hold;
    if (wave) {
      // breaking: the local strength against its peak this wave, with the Mire massed at the gate
      let local = 0;
      for (const u of ground) if (distance(u, hold) < DEFEND.local) local += val(u);
      bl.peak[i] = Math.max(bl.peak[i] || 0, local);
      if (!bl.fell[i] && bl.peak[i] >= DEFEND.breakPeak && local < bl.peak[i] * DEFEND.breakAt && press[k] >= DEFEND.breakMass) {
        bl.fell[i] = fallbackPoint(game, civ, owner, i, home);
        game.tm?.aiNote?.(p, `Falling back from ${L.name}.`);
      }
      if (bl.fell[i]) {
        // the lane's troops disengage to the line behind and hold there for the rest of the wave
        const back = bl.fell[i];
        send(game, [...screens[k], ...guns[k], ...(hot === k ? roles.reserve : [])], back, 'move', true);
        continue;
      }
    }
    send(game, screens[k], { x: wrapX(line.x + line.ox * DEFEND.screenOut), z: line.z + line.oz * DEFEND.screenOut }, 'assault');
    for (const g of guns[k]) send(game, [g], behind(line, DEFEND.gunsBack + Math.min(5, ACTION_UNITS[g.type].range * .45)), 'assault');
  }
  if (!bl.fell[mine[hot]]) send(game, roles.reserve, behind(holds[hot], DEFEND.reserveBack), 'assault');
  return true;
}

/** Where a broken lane falls back to: the nearest line a teammate holds (a human's first), its base, else this seat's own. */
function fallbackPoint(game, civ, owner, lane, home) {
  const h = game.horde, from = h.lanes[lane];
  let best = null, bd = Infinity;
  for (let i = 0; i < h.lanes.length; i++) {
    const o = game.civs[owner[i]];
    if (i === lane || !o || o.id === civ.id || !o.alive || h.lanes[i].opens > h.wave) continue;
    const d = Math.hypot(dxBetween(from.gx, h.lanes[i].gx), h.lanes[i].gz - from.gz) - (humanLike(o) ? 10 : 0);
    if (d < bd) { bd = d; best = laneHoldFor(h.lanes[i], homeOf(game, o) || home); }
  }
  if (best) return { x: best.x, z: best.z };
  for (const o of game.civs) {
    if (o.horde || !o.alive || o.id === civ.id || o.team !== civ.team) continue;
    const s = homeOf(game, o);
    if (s) return { x: s.x, z: s.z };
  }
  return { x: home.x, z: home.z };
}

/**
 * Blight lane maps (2026-12-13, blight maps): the works a defender puts across a gate, in order: [type, across, out]
 * (world units along the gate line and outward from the hold point). One per call while the money lasts (a reserve
 * stays for the army); a slot whose structure was lost is built again. Inside the ring of influence first: a slot
 * outside it steps back toward the base before it pays the surcharge.
 */
// artaudit 2026-12-23: the wire in front of the barricades (blight round 2) is gone with barbed wire itself; fb/turrets
// 2026-12-26: and the sandbag barricades with the barricade: watchtowers stand where they stood (the cheap first works
// of a bare gate: without them a seat short of money left its far gate empty, test/blight-ally 'ally AI')
const GATE_WORKS = [['bunker', 0, 1.2], ['guard_post', -1.7, 2.4], ['guard_post', 1.7, 2.4], ['city_turret', -2.8, .2], ['city_turret', 2.8, .2],
  ['turret', 0, -.6], ['bunker', -2.2, -1.6], ['bunker', 2.2, -1.6], ['artillery_post', 0, -4.5],
  ['aa_battery', 2, -3.6]];   // mire2 (2026-12-28): the Mire Swarm flies over the line (mireStrains.js); an AA battery behind it
export function fortifyGate(game, civ, p, hold, reserve = 150, skip = false) {
  const yaw = Math.atan2(hold.ox, hold.oz);
  // behaviour pass (2026-12-19): each slot remembers the structure built for it (p.gateWorks, by gate and slot). A slot
  // whose structure went up stepped back or snapped away from it looked empty on the next pass, so the AI laid the same
  // wire post again every 6 s (35 posts stacked on a few spots at one gate, 18 bunkers at another)
  const built = p ? (p.gateWorks ??= {}) : {};
  for (let i = 0; i < GATE_WORKS.length; i++) {
    const [type, side, out] = GATE_WORKS[i];
    const def = ACTION_BUILDINGS[type];
    if (!def || def.tier > civ.age + 1) continue;
    const key = Math.round(hold.x) + ':' + Math.round(hold.z) + ':' + i;
    if (built[key] && game.buildings.get(built[key])?.owner === civ.id) continue;
    const want = { x: hold.x + hold.ox * out - hold.oz * side, z: hold.z + hold.oz * out + hold.ox * side };
    let mine = false;
    for (const b of game.buildings.values()) if (b.owner === civ.id && ACTION_BUILDINGS[b.type]?.field && distance(b, want) < 1.1) { mine = true; break; }
    if (mine) continue;
    let at = null;
    for (const back of [0, 2.5, 5]) {
      const dry = constructDefense(game, civ, type, { x: want.x - hold.ox * back, z: want.z - hold.oz * back }, true, yaw);
      const pl = dry.reply?.placement;
      if (pl && (!at || (at.surcharge || 1) > 1)) at = pl;
      if (pl && (pl.surcharge || 1) <= 1) break;
      if (dry.code === 'funds' || dry.code === 'influence') { if (skip) break; return false; }   // wait for the money (a bare gate: the cheaper works first)
    }
    if (!at) continue;   // no ground for this one: the next
    if (civ.res.materials < (at.cost.materials || 0) + reserve || civ.res.energy < (at.cost.energy || 0) + reserve * .25) { if (skip) continue; return false; }
    const r = constructDefense(game, civ, type, { x: at.x, z: at.z }, false, yaw);
    if (r.building) built[key] = r.building;
    return !r.error;
  }
  return false;
}

/** A trench across a gate (a fire line the Mire must fill before it flows on): dug once, re-dug where lost (150 s apart). */
function gateTrench(game, civ, p, L, hold, reserve) {
  const built = p.gateWorks ??= {}, key = 'T:' + L.key;
  if (game.time - (built[key] ?? -1e9) < 150 || civ.res.materials < 240 + reserve) return false;
  built[key] = game.time;
  const half = Math.min(4.4, Math.max(2.6, (L.width || 5) * .45)), c = { x: hold.x + hold.ox * 2.6, z: hold.z + hold.oz * 2.6 };
  const points = [-1, 0, 1].map((k) => ({ x: wrapX(c.x - hold.oz * half * k), z: c.z + hold.ox * half * k }));
  if (points.some((q) => tileAt(q.x, q.z) < 0)) return false;
  const r = trenchLine(game, civ, points, false, false);
  return !r.error && (r.hexes || 0) > 0;
}

/**
 * Between waves: the works at every lane of this seat's sector that is open or opens within two waves, the coming wave's
 * (a newly opened lane's first) before the rest; up to `per` structures a pass, and a trench across each fortified gate.
 */
export function fortifyLanes(game, civ, p, home, { per = 2, reserve = 150, scouts = [] } = {}) {
  const h = game.horde, owner = blightSectors(game);
  if (!owner || !home) return 0;
  const lanes = [];
  for (let i = 0; i < h.lanes.length; i++) if (owner[i] === civ.id && h.lanes[i].opens <= h.wave + 2) lanes.push(i);
  const rank = (i) => (h.next.includes(i) ? (h.lanes[i].opens === h.wave + 1 ? 0 : 1) : h.lanes[i].opens <= h.wave + 1 ? 2 : 3);
  lanes.sort((a, b) => rank(a) - rank(b) || a - b);
  let n = 0;
  const spare = [...scouts].sort((a, b) => a.id - b.id);
  for (const i of lanes) {
    const L = h.lanes[i], hold = laneHoldFor(L, home);
    // fb/defpass2: a construction site no longer lifts the fog (actionGame.refreshVisibility), so works go only on ground
    // in sight: a gate of the sector out of sight gets a lookout (the nearest free unit, infantry first) to the hold
    if (rank(i) <= 2 && spare.length && !civ.visible[tileAt(hold.x, hold.z)]) {
      let k = -1, kc = Infinity;
      for (let j = 0; j < spare.length; j++) { const c = distance(spare[j], hold) + (roleOf(spare[j]) === 'screen' ? 0 : 20); if (c < kc - 1e-9) { kc = c; k = j; } }
      send(game, spare.splice(k, 1), hold, 'move');
    }
    // a bare gate the coming wave uses: its first works before the army (a low reserve, the cheaper works first
    // when the bunker is out of reach). fb/turrets: and an open gate with no works at all (rank 2), which the 60-material
    // sandbag barricade used to cover even at the army's reserve; a watchtower or perimeter turret now (test/blight-ally)
    let near = 0;
    if (rank(i) <= 2) for (const b of game.buildings.values()) if (b.owner === civ.id && ACTION_BUILDINGS[b.type]?.field && distance(b, hold) < 8) near++;
    const bare = rank(i) <= 1 && near < 4 || rank(i) === 2 && near === 0;
    for (let k = 0; k < per - n; k++) { if (!fortifyGate(game, civ, p, hold, bare ? Math.min(reserve, 40) : reserve, bare)) break; n++; }
    if (n >= per) break;
    if (rank(i) <= 2 && gateTrench(game, civ, p, L, hold, reserve)) n++;
    if (n >= per) break;
  }
  return n;
}
