// ------------------------------------------------------------------ 'fbairflight' (airflight, 2026-12-29)
// The jet flight captures (user: "improve the flying paths of jets, they don't look like they are flying the way a plane
// does when they turn, their nose doesn't lead and dog fight or jets doing anti-air don't look correct ... Also the warthog
// doesn't shoot out of its nose like it should" and "I also don't see any explosions for the sam site missiles").
// A sandbox in four ranges, all out from your headquarters:
//  - dogfight: two of your fighter jets and two of the other side's patrolling the same point (kept alive): they turn,
//    pursue, overshoot, extend and break.
//  - antiair: the other side's helicopters (with Flares) and a recon drone circling a point, your fighter jet patrolling
//    over them: diving passes, missiles off the rails, flares.
//  - gunrun: a column of the other side's tanks (holding fire, kept alive and in place), your Warthog attacking it:
//    diving gun runs, the burst from the nose.
//  - sam: the other side's AA Battery at its base and a mobile air defense with the SAM Launcher beside it, your fighter jet
//    and helicopter patrolling over them, NOT kept alive: each one shot down falls burning and a new one takes its place.
// The client (GameBootstrap.AirFlightShots.cs, group 'airflight'; tools/fb-shots.mjs --scenario=airflight) frames each.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { constructDefense } from './actionBases.js';
import { addDevTask } from './devFeedbackScenario.js';

const FLARES = { flares: { cooldown: 2.5, charges: 8, spoof: .85 } };
const SAM = { sam: { damage: 36, cooldown: 9, range: 7 } };

export function stageAirFlight(game) {
  const me = game.civs[0];
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (!foe) return { error: 'fbairflight needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3); foe.age = Math.max(foe.age, 3);
  foe.res = { materials: 20000, energy: 20000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq), base = game.sites.find((s) => s.owner === foe.id && s.hq);
  if (!home || !base) return { error: 'No bases to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const stand = (p) => game.nav.canStand(p.x, p.z, ACTION_UNITS.tank);
  const put = (civ, type, p) => { for (const r of [.05, .3, .6, 1, 1.5]) { const u = game.spawn(civ, type, p, r); if (u) return u; } return null; };
  const at = (ang, r) => ({ x: wrapX(home.x + Math.cos(ang) * r), z: home.z + Math.sin(ang) * r });
  const toFoe = Math.atan2(base.z - home.z, dxBetween(home.x, base.x));
  // the gun-run column: 5 tanks .55 apart on dry standing ground 6-8 out, away from the foe base
  let col = null;
  for (let a = 0; a < 24 && !col; a++) for (const r of [7, 6, 8]) {
    const ang = toFoe + Math.PI + (a % 2 ? 1 : -1) * Math.ceil(a / 2) * Math.PI / 12, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = at(ang, r);
    const pts = [-2, -1, 0, 1, 2].map((k) => ({ x: wrapX(c.x - d.z * k * .55), z: c.z + d.x * k * .55 }));
    if (pts.every((p) => dry(p) && stand(p))) { col = { c, ang, pts }; break; }
  }
  if (!col) { const c = at(toFoe + Math.PI, 7); col = { c, ang: toFoe + Math.PI, pts: [-2, -1, 0, 1, 2].map((k) => ({ x: c.x, z: c.z + k * .55 })) }; }
  const column = col.pts.map((p) => put(foe, 'tank', p)).filter(Boolean);
  for (const u of column) Object.assign(u, { mode: 'guard', stance: 'holdFire', yaw: Math.atan2(Math.cos(col.ang), Math.sin(col.ang)) });
  const hog = put(me, 'fighter', { x: home.x, z: home.z });
  if (hog && column.length) game.command(me.id, { c: 'attack', target: column[2]?.id ?? column[0].id, units: [hog.id] });
  // the dogfight point and the anti-air point: a quarter turn either side of the column, 6.5 out
  const dog = at(col.ang + Math.PI / 2, 6.5), hunt = at(col.ang - Math.PI / 2, 6.5);
  const mine = [put(me, 'jet_fighter', home), put(me, 'jet_fighter', home)].filter(Boolean);
  const theirs = [put(foe, 'jet_fighter', base), put(foe, 'jet_fighter', base)].filter(Boolean);
  if (mine.length) game.command(me.id, { c: 'airMission', mission: 'patrol', units: mine.map((u) => u.id), point: dog, radius: 2 });
  if (theirs.length) game.command(foe.id, { c: 'airMission', mission: 'patrol', units: theirs.map((u) => u.id), point: dog, radius: 2 });
  const prey = [put(foe, 'helicopter', base), put(foe, 'helicopter', base), put(foe, 'recon_drone', base)].filter(Boolean);
  for (const u of prey) { u.mods = { ...FLARES }; u.stance = 'holdFire'; }
  if (prey.length) game.command(foe.id, { c: 'airMission', mission: 'patrol', units: prey.map((u) => u.id), point: hunt, radius: 1.3 });
  const hunter = put(me, 'jet_fighter', home);
  if (hunter) game.command(me.id, { c: 'airMission', mission: 'patrol', units: [hunter.id], point: hunt, radius: 1.6 });
  // the SAM range: an AA Battery at the foe base and a SAM-armed air defense beside it
  let battery = null;
  const tiles = [];
  for (let t = 0; t < w.owner.length; t++) if (w.owner[t] === foe.id) { const q = centerOf(t), r = distance(q, base); if (r > 2.6 && r < 5.2) tiles.push([r, t]); }
  tiles.sort((p, q) => p[0] - q[0] || p[1] - q[1]);
  for (const [, t] of tiles) {
    const q = centerOf(t), yaw = Math.atan2(q.x - base.x, q.z - base.z);
    if (constructDefense(game, foe, 'aa_battery', q, true, yaw).error) continue;
    const r = constructDefense(game, foe, 'aa_battery', q, false, yaw);
    const b = r.building ? game.buildings.get(r.building) : null;
    if (!b) continue;
    Object.assign(b, { done: true, progress: 1, hp: b.maxHp, state: 'operational' });
    battery = b; break;
  }
  let launcher = null;
  for (let k = 0; k < 16 && !launcher; k++) {
    const p = { x: wrapX(base.x + Math.cos(k * .785) * 3.4), z: base.z + Math.sin(k * .785) * 3.4 };
    if (stand(p)) launcher = put(foe, 'air_defense', p);
  }
  if (launcher) Object.assign(launcher, { mode: 'guard', mods: { ...SAM } });
  const over = { x: base.x, z: base.z };
  const targets = { jet_fighter: null, helicopter: null };
  const send = (type) => {
    const u = put(me, type, home);
    if (!u) return null;
    u.stance = 'holdFire';
    game.command(me.id, { c: 'airMission', mission: 'patrol', units: [u.id], point: over, radius: 1.5 });
    return u;
  };
  for (const type of Object.keys(targets)) targets[type] = send(type);
  const kept = [...column, launcher, hog, ...mine, ...theirs, ...prey, hunter].filter(Boolean);
  const spots = new Map([...column, launcher].filter(Boolean).map((u) => [u.id, { x: u.x, z: u.z }]));
  addDevTask(game, { name: 'fbairflight', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    for (const u of kept) {
      if (game.units.get(u.id) !== u) continue;
      u.hp = Math.max(u.hp, u.maxHp * .9);
      if (ACTION_UNITS[u.type].air) u.fuel = Math.max(u.fuel ?? 0, 20);
      const s = spots.get(u.id);
      if (s && Math.hypot(dxBetween(u.x, s.x), u.z - s.z) > .4) { u.x = s.x; u.z = s.z; u.tile = tileAt(s.x, s.z); u.goal = null; u.path = []; u.orders = []; }
    }
    if (battery && game.buildings.get(battery.id) === battery) battery.hp = Math.max(battery.hp, battery.maxHp * .9);
    // the SAM range's aircraft: a new one takes the place of each shot down (a few seconds on)
    if (game.tickN % 30 === 0) for (const type of Object.keys(targets)) {
      const u = targets[type];
      if (u && game.units.get(u.id) === u) { if ((u.fuel ?? 0) < 15) u.fuel = 30; continue; }
      targets[type] = send(type);
    }
  } });
  game.refreshVisibility();
  const pt = (u) => u ? { id: u.id, x: u.x, z: u.z } : null;
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbairflight', arena: tileAt(dog.x, dog.z), A: [hog, ...mine, hunter].filter(Boolean).map((u) => u.id), B: [...column, ...theirs, ...prey].map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, base: { id: base.id, x: base.x, z: base.z }, column: col.c,
        hog: pt(hog), dog, hunt, mine: mine.map((u) => u.id), theirs: theirs.map((u) => u.id), prey: prey.map((u) => u.id), hunter: pt(hunter),
        battery: pt(battery), launcher: pt(launcher), samJet: pt(targets.jet_fighter), samHeli: pt(targets.helicopter) },
    } },
  };
}

