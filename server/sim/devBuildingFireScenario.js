// fb/buildingfire (2026-12-29): building and vehicle fires for the captures ('fbbldfire'; tools/fb-shots.mjs
// --scenario=bldfire, client group 'bldfire', GameBootstrap.BuildingFireShots.cs). Your fortified base with four extra
// facilities on fire:
//   * 'cycle': burns through every damage band (100 % down to 4 % over 96 s, then back to 100 %: the stages video);
//   * 'held': three facilities held at 70 %, 45 % and 20 % (bands 1, 2, 3) while they burn, for the stills;
//   * 'doomed': held at 14.5 % until `doomAfter` seconds, then brought down over 14 s and felled (the collapse); the
//     rework: `doomGap` seconds after it falls a new one is raised on its plot, burning, held, and doomed again, so the
//     captures can film a collapse by day and another by night whenever they get there;
// and out on open ground three of your vehicles held still: a tank at 55 % (the smoulder), a tank and an armoured car at
// 22 % (on fire), plus a burning tank wreck. Hit points are held by a dev task (the fire's own damage is undone each tick).
// The rework (2026-12-29): two made-to-last hostile rifle squads, holding fire, in reach of the level-III flamethrower turret
// (slot 5), so it keeps firing (the jet and its landing fire) and its napalm catches (the pool fire).
// Ordinary gameplay data, sandbox only; nothing changes a rule.
import { isWater, T } from './constants.js';
import { tileAt, wrapX } from './actionNavigation.js';
import { addFacility, openSlots } from './actionBases.js';
import { addWreck } from './battlefield.js';
import { addDevTask, stageTurrets } from './devFeedbackScenario.js';
import { stopUnit } from './actionOrders.js';
import { damageBuilding } from './military.js';

export function stageBuildingFire(game) {
  const staged = stageTurrets(game, 'fbbldfire');
  if (staged.error) return staged;
  const me = game.civs[0], w = game.world;
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  const fb = staged.reply.scenario.fb;
  for (const type of ['barracks', 'depot', 'motor_works', 'power_plant', 'barracks']) {
    const tile = openSlots(game, home)[0];
    if (tile !== undefined) addFacility(game, me, home, type, tile, { instant: true });
  }
  const pool = [...game.buildings.values()].filter((b) => b.site === home.id && b.owner === me.id && b.done && !b.perimeterSlot && b.id !== home.hq && b.wr === undefined);
  const hold = new Map();   // building id -> held hp fraction (or a function of the staging's age)
  const roles = {};
  const spot = (b) => ({ id: b.id, x: b.x, z: b.z, type: b.type });
  const take = (role, frac) => {
    const b = pool.shift();
    if (!b) return;
    b.fire = 1e5; b.hp = Math.round(b.maxHp * (typeof frac === 'number' ? frac : 1));
    hold.set(b.id, frac);
    roles[role] = spot(b);
  };
  const t0 = game.time, doomAfter = 70, cycle = 96;
  take('cycle', (t) => Math.max(.04, 1 - ((t % cycle) / cycle) * .96));
  take('band1', .7);
  take('band2', .45);
  take('band3', .2);
  // held at 14.5 %, then brought down over 14 s and felled (rework10: let go at .5 % the base's repair brought it back to
  // full health, so it never fell, and the collapse clips filmed nothing)
  const doomRamp = (from) => (t) => t < from ? .145 : t < from + 14 ? Math.max(.005, .145 - (t - from) * (.14 / 14)) : 'fall';
  take('doomed', doomRamp(doomAfter));
  // the next collapse: raised doomGap after the last fell, held at 14.5 % for doomHold, then brought down the same way
  // (rework12: at 60 s the next one rose on the plot while the capture still filmed the rubble; the capture takes about 140 s
  // of real time over a fall, its rubble and their stills; 200 s leaves room at 30 fps)
  const doomGap = 200, doomHold = 20, doomType = roles.doomed?.type || 'barracks';
  let doomId = roles.doomed?.id ?? null, doomAt = doomAfter, fellAt = null;
  // open dry ground about five units out from the headquarters for the vehicles
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && !game.buildingAtTile?.(t); };
  let field = null, dir = { x: 1, z: 0 };
  for (let k = 0; k < 24 && !field; k++) {
    const a = k * .2618, d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * 5), z: home.z + d.z * 5 }, q = { x: wrapX(p.x + d.x * 1.2), z: p.z + d.z * 1.2 };
    if (dry(p) && dry(q)) { field = p; dir = d; }
  }
  if (!field) field = { x: wrapX(home.x + 5), z: home.z };
  const at = (along, side) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  const keep = [];
  const place = (type, p, frac) => {
    for (const r of [.05, .25, .5]) {
      const u = game.spawn(me, type, p, r);
      if (!u) continue;
      u.mode = 'guard'; u.stance = 'holdFire'; u.hp = u.maxHp * frac;
      keep.push([u, frac]);
      return u;
    }
    return null;
  };
  // the flamethrower's targets: two hostile squads in its reach, made to last (as 'fbflames' does)
  const foe = game.civs.find((c) => c.id !== me.id && !c.eliminated), flamer = fb.ai3, hostile = [], pinned = [];
  if (foe && flamer) {
    const ox = flamer.x - home.x, oz = flamer.z - home.z, ol = Math.hypot(ox, oz) || 1;
    for (const [along, side] of [[1.6, -.45], [1.9, .45]]) {
      const p = { x: wrapX(flamer.x + ox / ol * along - oz / ol * side), z: flamer.z + oz / ol * along + ox / ol * side };
      const u = game.spawn(foe, 'rifle_squad', p, .3) || game.spawn(foe, 'rifle_squad', p, .8);
      if (u) { u.mode = 'guard'; u.stance = 'holdFire'; u.maxHp *= 40; u.hp = u.maxHp; hostile.push(u.id); pinned.push(u); }
    }
  }
  const smoulder = place('tank', at(0, -.5), .55), burning = place('tank', at(0, .5), .22), car = place('armored_car', at(.9, 0), .22);
  const wp = at(-.9, 0), wt = tileAt(wp.x, wp.z);
  if (wt >= 0) {
    addWreck(game, wt, 'tank', me.id, { x: wp.x, z: wp.z, yaw: .7 });
    const list = game.wrecks?.get(wt), wr = list?.[list.length - 1];
    if (wr) wr.burn = 1e5;
  }
  addDevTask(game, { name: 'fbbldfire', every: 1, phase: 0, budget: 2, deferrable: false, fn: () => {
    const t = game.time - t0;
    for (const [id, frac] of hold) {
      const b = game.buildings.get(id);
      if (!b) continue;
      const f = typeof frac === 'function' ? frac(t) : frac;
      if (f === null) continue;
      if (f === 'fall') { hold.set(id, null); damageBuilding(game, b, b.hp + 1, null, 'fire'); continue; }
      b.hp = b.maxHp * f; b.fire = Math.max(b.fire, 100);
    }
    for (const [u, frac] of keep) if (game.units.get(u.id) === u) { u.hp = u.maxHp * frac; u.attack = null; }
    // the flamethrower's targets stay where they were put (a burning squad would run off out of its reach) and live
    for (const u of pinned) if (game.units.get(u.id) === u) { u.hp = u.maxHp; u.attack = null; u.pursuit = null; if (u.goal) stopUnit(game, u); }
    if (doomId !== null && !game.buildings.has(doomId)) {
      if (fellAt === null) fellAt = t;
      const tile = t - fellAt >= doomGap ? openSlots(game, home)[0] : undefined;
      if (tile !== undefined) {
        const nb = addFacility(game, me, home, doomType, tile, { instant: true });
        hold.delete(doomId);
        doomId = nb.id; doomAt = t + doomHold; fellAt = null;
        nb.fire = 1e5; nb.hp = nb.maxHp * .145;
        hold.set(nb.id, doomRamp(doomAt));
      }
    }
  } });
  game.refreshVisibility();
  Object.assign(fb, { ...roles, doomAfter, doomGap, doomHold, cyclePeriod: cycle, flamer: flamer ?? null, hostile, vehicles: { field, smoulder: smoulder?.id ?? null, burning: burning?.id ?? null, car: car?.id ?? null, wreck: wp } });
  staged.reply.scenario.name = 'fbbldfire';
  return staged;
}
