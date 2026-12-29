// fb/buildingfire (2026-12-29): building and vehicle fires for the captures ('fbbldfire'; tools/fb-shots.mjs
// --scenario=bldfire, client group 'bldfire', GameBootstrap.BuildingFireShots.cs). Your fortified base with four extra
// facilities on fire:
//   * 'cycle': burns through every damage band (100 % down to 4 % over 96 s, then back to 100 %: the stages video);
//   * 'held': three facilities held at 70 %, 45 % and 20 % (bands 1, 2, 3) while they burn, for the stills;
//   * 'doomed': held at 15 % until `doomAfter` seconds, then left to the fire, which brings it down (the collapse);
// and out on open ground three of your vehicles held still: a tank at 55 % (the smoulder), a tank and an armoured car at
// 22 % (on fire), plus a burning tank wreck. Hit points are held by a dev task (the fire's own damage is undone each tick).
// Ordinary gameplay data, sandbox only; nothing changes a rule.
import { isWater, T } from './constants.js';
import { tileAt, wrapX } from './actionNavigation.js';
import { addFacility, openSlots } from './actionBases.js';
import { addWreck } from './battlefield.js';
import { addDevTask, stageTurrets } from './devFeedbackScenario.js';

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
  take('doomed', (t) => t < doomAfter ? .15 : null);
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
      b.hp = b.maxHp * f; b.fire = Math.max(b.fire, 100);
    }
    for (const [u, frac] of keep) if (game.units.get(u.id) === u) { u.hp = u.maxHp * frac; u.attack = null; }
  } });
  game.refreshVisibility();
  Object.assign(fb, { ...roles, doomAfter, cycle, vehicles: { field, smoulder: smoulder?.id ?? null, burning: burning?.id ?? null, car: car?.id ?? null, wreck: wp } });
  staged.reply.scenario.name = 'fbbldfire';
  return staged;
}
