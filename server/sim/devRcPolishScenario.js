// rcpolish (2026-12-28): stagings for the pre-release check's open items (sandbox only, dev; the client's capture groups
// in GameBootstrap.RcPolishShots.cs, tools/fb-shots.mjs --scenario=samroof / tidewalls / sitefog). Keys:
//   'fbsamroof2' / 'fbsamroof3'  your headquarters (Tier III) with its perimeter finished at defence level 2 / 3: the city
//                                AA launcher on the HQ roof (CityRenderer HeadquartersAaMount / HeadquartersTierDressing)
//   'fbwallstide'                (needs -objective horde) the same base walled (reinforced concrete), perimeter level 3, an
//                                army inside the wall on the side the Black Tide comes from, and the tide poured ~14 out from
//                                that wall: it reaches the wall in about 15 s. A dev task keeps the wall and the HQ standing
//                                for 90 s (the clip's base holds until the wave has hit) and tops the tide up.
//                                Why the 'fbwalls' staging lost the base before wave 1 in a Black Tide match: it clears every
//                                unit (your army too) and orders a hostile rifle squad and tank, owned by the only hostile civ
//                                (the Black Tide's), into the city; level 1 gate turrets do not stop the tank, it breaks a gate
//                                and kills the HQ in ~60 s (a 104-hex seed-3 probe: HQ 1450 -> 0 by t=105, wave 1 at t=75).
//   'fbsitefog' / 'fbsitefogdone'  fog on: a guard post site of yours, 40 % built, on open ground out in the fog, then the same
//                                post finished (defpass2: a construction site lifts no fog; the finished post does)
import { isWater, T } from './constants.js';
import { disk } from './hex.js';
import { ACTION_BUILDINGS } from './actionDefinitions.js';
import { centerOf, tileAt, wrapX } from './actionNavigation.js';
import { addFacility, constructDefense, fortifyBase, setLevel } from './actionBases.js';
import { wallsRaised } from './cityWalls.js';
import { mirePour, mireState, mireTotal } from './mire.js';
import { strainState, strainsSpawn } from './mireStrains.js';
import { addDevTask } from './devFeedbackScenario.js';

const siteFog = new WeakMap();   // game -> the staged site's id (no game field)
const finish = (b) => { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; };

/** Your HQ at Tier III with the perimeter and wall finished, at defence level `level`. */
function fortified(game, level, wall) {
  const me = game.civs[0];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  for (const [id, u] of [...game.units]) if (!game.civs[u.owner]?.horde) game.units.delete(id);
  game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2);
  me.res = { materials: 9000, energy: 9000 };
  home.tier = 3;
  const hq = game.buildings.get(home.hq);
  if (hq) { hq.project = null; hq.gun = 0; }
  if (!home.wall) fortifyBase(game, me, home);
  if (hq) hq.project = null;
  for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) finish(b);
  if (wall > 1) wallsRaised(game, home, wall);
  for (const b of game.buildings.values()) if (b.site === home.id && b.wr !== undefined) finish(b);
  home.defenseLevel = level;
  for (const d of game.buildings.values()) if (d.site === home.id && d.owner === me.id && d.perimeterSlot) { setLevel(d, level); d.hp = d.maxHp; }
  if (hq) hq.hp = hq.maxHp;
  game.wallsVer = (game.wallsVer || 0) + 1;
  game.nav.invalidate();
  return { me, home, hq };
}

export function stageRcPolish(game, key) {
  if (key === 'fbsamroof2' || key === 'fbsamroof3') {
    const f = fortified(game, key === 'fbsamroof3' ? 3 : 2, 1);
    if (f.error) return f;
    game.refreshVisibility();
    return ack(key, f.home, { home: pt(f.home), hq: f.hq ? pt(f.hq) : pt(f.home), level: f.home.defenseLevel });
  }
  if (key === 'fbwallstide') return stageTide(game);
  if (key === 'fbsitefog' || key === 'fbsitefogdone') return stageSiteFog(game, key);
  return { error: 'Unknown combat scenario.' };
}

const pt = (o) => ({ x: o.x, z: o.z });
const ack = (key, home, fb) => ({ reply: { t: 'ack', scenario: { name: key, arena: home.tile, A: [], B: [], fb } } });

function stageTide(game) {
  const h = game.horde;
  if (!h) return { error: 'fbwallstide needs a horde sandbox (-objective horde).' };
  const f = fortified(game, 3, 2);
  if (f.error) return f;
  const { me, home, hq } = f;
  const w = game.world;
  const pieces = [...game.buildings.values()].filter((b) => b.site === home.id && b.wr !== undefined);
  const walls = pieces.filter((b) => b.type === 'city_wall');
  const R = pieces[0]?.wr || 3.3;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] < T.MOUNTAIN; };
  // the wall piece with the most open dry ground beyond it (the tide's road in), away from a gate
  let best = null, bestScore = -1;
  for (const b of walls) {
    const d = { x: Math.sin(b.wa), z: Math.cos(b.wa) };
    let score = 0;
    for (const r of [1.5, 3, 4.5, 6, 7.5, 9]) for (const s of [-1.2, 0, 1.2]) if (dry({ x: wrapX(b.wcx + d.x * (R + r) - d.z * s), z: b.wcz + d.z * (R + r) + d.x * s })) score++;
    if (score > bestScore) { bestScore = score; best = b; }
  }
  if (!best) return { error: 'No wall to stage the tide on.' };
  const dir = { x: Math.sin(best.wa), z: Math.cos(best.wa) };
  const at = (along, side = 0) => ({ x: wrapX(best.wcx + dir.x * along - dir.z * side), z: best.wcz + dir.z * along + dir.x * side });
  // the army: tanks and rifle squads inside the wall on that side, mechanised infantry, an AA vehicle and a mortar further in
  const army = [];
  const roster = [['tank', R - .9, -1.4], ['tank', R - .9, 0], ['tank', R - .9, 1.4], ['rifle_squad', R - .55, -.7], ['rifle_squad', R - .55, .7],
    ['rifle_squad', R - .55, -2], ['rifle_squad', R - .55, 2], ['mech_infantry', R - 1.6, -.8], ['air_defense', R - 1.6, .8], ['mortar_team', R - 2.2, 0]];
  for (const [type, along, side] of roster) {
    const p = at(along, side);
    const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .4) || game.spawn(me, type, p, .9);
    if (u) { u.mode = 'guard'; u.yaw = Math.atan2(dir.x, dir.z); army.push(u); }
  }
  // fb/tidemass (2026-12-29): outworks on the tide's road, a few hexes out from the wall (bunkers, a SAM site, a field repair
  // depot, a radar post): the crowd breaks round them and piles on them before it reaches the wall
  const outworks = [];
  const yawOut = Math.atan2(dir.x, dir.z);
  for (const [type, along, side] of [['bunker', R + 4.6, -2.2], ['bunker', R + 4.6, 2.2], ['aa_battery', R + 6.4, .4], ['repair_point', R + 4.2, 0], ['sensor_post', R + 7.6, -2.6]]) {
    const r = constructDefense(game, me, type, at(along, side), false, yawOut);
    const b = r.building && game.buildings.get(r.building);
    if (b) { finish(b); outworks.push(b); }
  }
  if (outworks.length) game.buildingsVer = (game.buildingsVer || 0) + 1;
  // the tide: a broad pour out beyond the wall, the strains walking in with it
  mireState(h);
  const tide = at(R + 14);
  // fb/tidemass (2026-12-29; "they should continue all surging together"): a whole wave at once (9,000), so the clip shows one surge
  for (let left = 9000; left > 0; left -= 1500) mirePour(game, h, tide.x, tide.z, 1500, 3);
  h.wave = Math.max(h.wave, 3); h.phase = 'wave'; h.waveStart = game.time; h.waveLimit = 1e9; h.waveTotal = Math.round(mireTotal(h)); h.clockAt = game.time;
  const t0 = game.time;
  const task = { name: 'fbtidewalls', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    const t = game.time - t0, k = game.tickN;
    if (k % 20 === 0 && t < 40) mirePour(game, h, tide.x, tide.z, 300, 2.4);
    if (t - (task.strainAt ?? -99) >= 6 && t < 60) {
      task.strainAt = t;
      const list = strainState(h).list, n = (kk) => list.filter((x) => x.k === kk).length;
      // fb/tidemass: every strain (the bulwark and a delver too) for the specials' gallery and clip
      const want = [2 - n('brute'), 1 - n('spitter'), 1 - n('bulwark'), t < 8 && !task.delver ? 1 : 0, 1 - n('swarm')].map((v) => (v > 0 ? 1 : 0));
      if (want[3]) task.delver = 1;
      if (want.some((v) => v)) { const p = at(R + 13.5, (k % 3 - 1) * 1.4); strainsSpawn(game, h, { x: p.x, z: p.z, st: want }); }
    }
    // the base holds while the clip runs: the wall pieces are battered (never below a third) but stand, the HQ too
    if (t < 90) {
      for (const b of pieces) if (game.buildings.get(b.id) === b && b.hp < b.maxHp * .34) b.hp = b.maxHp * .34;
      for (const b of outworks) if (game.buildings.get(b.id) === b && b.hp < b.maxHp * .4) b.hp = b.maxHp * .4;
      if (hq && game.buildings.get(hq.id) === hq && hq.hp < hq.maxHp * .6) hq.hp = hq.maxHp * .6;
      for (const u of army) if (game.units.get(u.id) === u && u.hp < u.maxHp * .5) u.hp = u.maxHp * .5;
    }
  } };
  addDevTask(game, task);
  game.refreshVisibility();
  return ack('fbwallstide', home, { home: pt(home), hq: hq ? pt(hq) : pt(home), wall: { x: wrapX(best.wcx + dir.x * R), z: best.wcz + dir.z * R }, tide: tide, dir, army: army.map((u) => u.id), level: home.wall,
    outworks: outworks.map((b) => b.id), post: at(R + 5.4, 0) });
}

function stageSiteFog(game, key) {
  const me = game.civs[0];
  if (key === 'fbsitefogdone') {
    const b = game.buildings.get(siteFog.get(game));
    if (!b) return { error: 'Stage fbsitefog first.' };
    finish(b);
    game.refreshVisibility();
    return ack(key, game.sites.find((s) => s.owner === me.id && s.hq) || { tile: b.tile }, { site: pt(b), id: b.id, done: true, visible: me.visible[b.tile] });
  }
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2);
  me.res = { materials: 9000, energy: 9000 };
  game.sandboxReveal = false;
  game.refreshVisibility();
  const w = game.world, def = 'guard_post';
  // open dry ground in the fog (nothing within two hexes seen) with seen ground within five: the fog's edge in frame
  let pick = null, bestD = Infinity;
  for (let t = 0; t < w.terr.length; t++) {
    if (me.visible[t] || isWater(w.terr[t]) || w.river[t] || w.lake?.[t] || w.terr[t] === T.FOREST || w.terr[t] >= T.MOUNTAIN || w.owner[t] >= 0 && w.owner[t] !== me.id) continue;
    if (disk(t, 2).some((n) => me.visible[n])) continue;
    if (!disk(t, 5).some((n) => me.visible[n])) continue;
    const c = centerOf(t), d = Math.hypot(c.x - home.x, c.z - home.z);
    if (d < bestD) { bestD = d; pick = t; }   // (siteRefusal refuses unseen ground: the site is laid directly, as a staging)
  }
  if (pick === null) return { error: 'No fogged ground to stage the site on.' };
  const c = centerOf(pick);
  const b = addFacility(game, me, null, def, pick, { instant: true, point: { x: c.x, z: c.z, yaw: 0 } });
  if (!b?.id) return { error: 'The guard post site could not be laid.' };
  b.done = false; b.state = 'construction'; b.progress = .4; b.buildTime = 1e9; b.hp = b.maxHp * .6;
  siteFog.set(game, b.id);
  game.refreshVisibility();
  return ack(key, home, { home: pt(home), site: pt(b), id: b.id, done: false, visible: me.visible[pick], type: def });
}
