// Unit exit capture staging (fb/unitexit, 2026-12-28; sandbox only, dev). Keys (all start 'fbexit'):
//   'fbexit'            your headquarters at Tier III with its wall finished and a Barracks, Motor Works, Heavy Weapons
//                       Plant and Airfield beside it (built), no units: the base to frame (decoration vehicles gone).
//   'fbexit:<type>:<unit>'  one <unit> delivered at your <type> facility now, as production delivers it (spawn at the
//                       door, then game.emerge): the client films it coming out (doors, roll-out, filing out).
//   'fbexit:gate'       a column of yours (two tanks, an armoured car, a rifle squad) inside the court ordered out
//                       through the first gate, and a hostile tank outside a second gate ordered in (it stays shut).
//   'fbexit:slope'      a row of vehicles (tank, armoured car, SP artillery, field gun, APC) on the steepest open
//                       ground near your base, ordered across it (the hull tilt).
//   'fbexit:mass:<n>'   n of your units (vehicles and squads, about 2:1) round your base ordered across it, for the
//                       tilt / gate frame-time A/B (the client toggles PerfFlags in the same run).
// Everything is ordinary gameplay state; the reply's `fb` map gives the client (GameBootstrap.UnitExitShots.cs, group
// 'unitexit') the points to frame.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { tileAt, wrapX } from './actionNavigation.js';
import { addFacility, fortifyBase, openSlots } from './actionBases.js';

const FACILITIES = ['barracks', 'motor_works', 'heavy_weapons', 'airfield'];

export function stageExit(game, key) {
  const me = game.civs[0], foe = game.civs.find((c) => c.id !== me.id && game.hostile(me.id, c.id));
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  const [, what, unit] = String(key).split(':');
  const fac = (type) => [...game.buildings.values()].find((b) => b.site === home.id && b.type === type && b.done);
  const at = (b) => b && { id: b.id, type: b.type, x: b.x, z: b.z, yaw: b.yaw || 0, r: b.radius || .5 };
  const reply = { home: { id: home.id, x: home.x, z: home.z } };
  if (!what) {
    game.units.clear(); game.movers.clear(); game.projectiles.clear();
    me.age = Math.max(me.age, 3);
    me.res = { materials: 20000, energy: 20000 };
    home.tier = 3;
    const hq = game.buildings.get(home.hq);
    if (hq) hq.project = null;
    for (const type of FACILITIES) if (!fac(type)) { const tile = openSlots(game, home)[0]; if (tile !== undefined) addFacility(game, me, home, type, tile, { instant: true }); }
    fortifyBase(game, me, home);
    if (hq) hq.project = null;
    for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
    game.wallsVer = (game.wallsVer || 0) + 1;
    game.nav.invalidate();
  } else if (FACILITIES.includes(what) || what === 'advanced_lab') {
    const b = fac(what), d = ACTION_UNITS[unit];
    if (!b || !d) return { error: 'No such facility or unit.' };
    const u = game.spawn(me, unit, b, 1.2, true);
    if (!u) return { error: 'Exit blocked.' };
    game.emerge(b, u);
    reply.unit = u.id; reply.at = { x: u.x, z: u.z };
  } else if (what === 'gate') {
    const gates = [...game.buildings.values()].filter((b) => b.site === home.id && b.type === 'city_gate').sort((p, q) => p.id - q.id);
    const out = (b, dd) => ({ x: wrapX(b.wcx + Math.sin(b.wa) * (b.wr + dd)), z: b.wcz + Math.cos(b.wa) * (b.wr + dd) });
    const g0 = gates[0];
    if (!g0) return { error: 'No gate.' };
    const column = [];
    ['tank', 'armored_car', 'tank', 'rifle_squad'].forEach((type, i) => {
      const p = game.nav.nearest(out(g0, -1.1 - i * .42), ACTION_UNITS[type], 1);
      const u = p && game.spawn(me, type, p, .05);
      if (u) column.push(u);
    });
    const goal = game.nav.nearest(out(g0, 2.6), ACTION_UNITS.tank, 1.5);
    if (column.length && goal) game.command(me.id, { c: 'move', units: column.map((u) => u.id), point: goal });
    const g1 = gates[1];
    if (foe && g1) {
      const u = game.spawn(foe, 'tank', out(g1, 1.4), .2);
      if (u) { game.command(foe.id, { c: 'move', units: [u.id], point: { x: home.x, z: home.z } }); reply.hostile = u.id; reply.gate2 = out(g1, 0); }
    }
    reply.gate = out(g0, 0); reply.inward = { x: -Math.sin(g0.wa), z: -Math.cos(g0.wa) };
    reply.column = column.map((u) => u.id);
  } else if (what === 'slope') {
    const across = unit === 'across';
    const w = game.world;
    const dry = (x, z) => { const t = tileAt(wrapX(x), z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN && !game.buildingAtTile(t); };
    const elev = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
    let best = null, bestRise = -1;
    for (let r = 4; r <= 20; r += 1) for (let k = 0; k < 36; k++) {
      const a = k / 36 * Math.PI * 2, x = wrapX(home.x + Math.sin(a) * r), z = home.z + Math.cos(a) * r;
      if (!dry(x, z)) continue;
      // the steepest dry run across 2.5 units through this point
      for (let j = 0; j < 8; j++) {
        const b = j / 8 * Math.PI, dx = Math.sin(b) * 1.25, dz = Math.cos(b) * 1.25;
        if (!dry(x + dx, z + dz) || !dry(x - dx, z - dz)) continue;
        if (![-1, -.5, 0, .5, 1].every((f) => [-1, 0, 1].every((o) => game.nav.canStand(wrapX(x + dx * f + dz * o * .8), z + dz * f - dx * o * .8, ACTION_UNITS.tank)))) continue;   // drivable all the way, the row's width
        const rise = Math.abs(elev(x + dx, z + dz) - elev(x - dx, z - dz));
        if (rise > bestRise) { bestRise = rise; best = { x, z, dx, dz }; }
      }
    }
    if (!best) return { error: 'No slope.' };
    const row = [];
    ['tank', 'armored_car', 'sp_artillery', 'field_gun', 'mech_infantry'].forEach((type, i) => {
      // up the slope ('fbexit:slope', side by side: pitch), or along it ('fbexit:slope:across', one behind another: roll)
      const o = (i - 2) * .5, gx = best.dx / 1.25, gz = best.dz / 1.25;
      const start = across ? { x: wrapX(best.x + gz * (1.2 - i * .5) + gx * .2), z: best.z - gx * (1.2 - i * .5) + gz * .2 }
        : { x: wrapX(best.x - best.dx + gz * o), z: best.z - best.dz - gx * o };
      const p = game.nav.nearest(start, ACTION_UNITS[type], .6);
      const u = p && game.spawn(me, type, p, .05);
      if (u) row.push(u);
    });
    for (const u of row) game.command(me.id, { c: 'move', units: [u.id], point: across ? { x: wrapX(u.x - best.dz * 2.4), z: u.z + best.dx * 2.4 } : { x: wrapX(u.x + best.dx * 2), z: u.z + best.dz * 2 } });
    reply.slope = { x: best.x, z: best.z, dx: best.dx, dz: best.dz, rise: +bestRise.toFixed(3) };
    reply.row = row.map((u) => u.id);
  } else if (what === 'mass') {
    const n = Math.min(8000, Math.max(100, +unit || 3000)), types = ['tank', 'armored_car', 'rifle_squad', 'mech_infantry', 'sp_artillery', 'rifle_squad'];
    const made = [];
    const side = Math.ceil(Math.sqrt(n)), gap = .32;
    for (let i = 0; i < n * 3 && made.length < n; i++) {
      const ix = i % side, iz = Math.floor(i / side);
      const x = wrapX(home.x + (ix - side / 2) * gap), z = home.z + (iz - side / 2) * gap;
      const t = tileAt(x, z);
      if (t < 0 || isWater(game.world.terr[t])) continue;
      const type = types[i % types.length];
      if (!game.nav.canStand(x, z, ACTION_UNITS[type])) continue;
      const u = game.spawn(me, type, { x, z }, .02);
      if (u) made.push(u);
    }
    // half walk east, half west across the base (wheels and tracks on every slope and road there)
    const east = made.filter((u, i) => i % 2 === 0), west = made.filter((u, i) => i % 2);
    if (east.length) game.command(me.id, { c: 'move', units: east.map((u) => u.id), point: { x: wrapX(home.x + side * gap * .7), z: home.z } });
    if (west.length) game.command(me.id, { c: 'move', units: west.map((u) => u.id), point: { x: wrapX(home.x - side * gap * .7), z: home.z } });
    reply.mass = made.length;
  }
  reply.facilities = FACILITIES.concat('advanced_lab').map(fac).filter(Boolean).map(at);
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbexit', arena: home.tile, A: [], B: [], fb: reply } } };
}
