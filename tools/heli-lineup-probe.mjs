// fb/heli probe: attack-helicopter time-to-kill, damage per second, nose error at launch and AA survival, before/after
// the line-up change. node tools/heli-lineup-probe.mjs
globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt, dxBetween } = await import('../server/sim/actionNavigation.js');
const { WEAPON_KEYS } = await import('../server/sim/weapons.js');
const ROCKETS = WEAPON_KEYS.indexOf('rockets');

function reindex(g) { g.movers.clear(); for (const u of g.units.values()) if (!ACTION_UNITS[u.type].air) g.movers.add(u); }
function place(g, owner, type, p) { const u = g.spawn(g.civs[owner], type, p, .5); u.x = p.x; u.z = p.z; u.tile = tileAt(u.x, u.z); reindex(g); return u; }
function world(seed) {
  const g = new ActionGame({ id: 'heliprobe', seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
  g.units.clear(); g.projectiles.clear(); reindex(g);
  for (const c of g.civs) c.revealAll = true;
  g.sees = () => true;
  const s = g.sites.find((x) => x.slots && x.owner < 0) || g.sites[2];
  return { g, s };
}
const ang = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
function heli(g, s, dx = -5) {
  const h = place(g, 0, 'helicopter', { x: s.x + dx, z: s.z + .4 });
  Object.assign(h, { altitude: 1.65, fuel: 999, grounded: false });
  return h;
}
function noseErr(g, h, e, errs) {
  if (e.k === 'launch' && e.s === h.id && e.w === ROCKETS) {
    const t = g.units.get(e.t) || g.buildings.get(e.t);
    if (t) errs.push(Math.abs(ang(h.yaw, Math.atan2(dxBetween(h.x, t.x), t.z - h.z))) * 180 / Math.PI);
  }
}
const mean = (a) => a.length ? a.reduce((s, x) => s + x, 0) / a.length : 0;

// A: time to kill one tank (hold fire) from 5 away, attack order; and damage per second on a 1e5 HP tank over 60 s
function duel(seed, tough) {
  const { g, s } = world(seed);
  const tank = place(g, 1, 'tank', { x: s.x, z: s.z });
  Object.assign(tank, { mode: 'guard', stance: 'holdFire', braced: true });
  if (tough) tank.maxHp = tank.hp = 1e5;
  const h = heli(g, s);
  g.command(0, { c: 'airMission', mission: 'attack', units: [h.id], target: tank.id });
  const hp0 = tank.hp, errs = [];
  let first = -1, launches = 0;
  for (let i = 0; i < 600; i++) {
    g.tick(); h.fuel = 999;
    for (const e of g.events.splice(0)) { noseErr(g, h, e, errs); if (e.k === 'launch' && e.s === h.id) { launches++; if (first < 0) first = g.time; } }
    if (!(tank.hp > 0) || !g.units.has(tank.id)) return { ttk: g.time, first, launches, err: mean(errs) };
  }
  return { ttk: Infinity, dps: (hp0 - tank.hp) / 60, first, launches, err: mean(errs) };
}
// B: area patrol over three hold-fire tanks: damage in 60 s
function patrol(seed) {
  const { g, s } = world(seed);
  const tanks = [0, 1, 2].map((k) => { const t = place(g, 1, 'tank', { x: s.x + k * .8, z: s.z + (k - 1) * .9 }); Object.assign(t, { mode: 'guard', stance: 'holdFire', braced: true }); t.maxHp = t.hp = 1e5; return t; });
  const h = heli(g, s, -6);
  g.command(0, { c: 'airMission', mission: 'patrol', units: [h.id], point: { x: s.x, z: s.z }, radius: 4 });
  const errs = [];
  for (let i = 0; i < 600; i++) { g.tick(); h.fuel = 999; for (const e of g.events.splice(0)) noseErr(g, h, e, errs); }
  return { dmg: tanks.reduce((a, t) => a + 1e5 - t.hp, 0) / 60, err: mean(errs) };
}
// C: attack a tank covered by one air-defense vehicle: seconds the helicopter survives and damage it does first
function covered(seed) {
  const { g, s } = world(seed);
  const tank = place(g, 1, 'tank', { x: s.x, z: s.z });
  Object.assign(tank, { mode: 'guard', stance: 'holdFire', braced: true });
  tank.maxHp = tank.hp = 1e5;
  place(g, 1, 'air_defense', { x: s.x + 1.2, z: s.z - .5 });
  const h = heli(g, s);
  g.command(0, { c: 'airMission', mission: 'attack', units: [h.id], target: tank.id });
  for (let i = 0; i < 900; i++) {
    g.tick(); h.fuel = 999;
    g.events.length = 0;
    if (!(h.hp > 0) || !g.units.has(h.id)) return { alive: g.time, dmg: 1e5 - tank.hp };
  }
  return { alive: Infinity, dmg: 1e5 - tank.hp };
}
const seeds = [41, 7, 99, 1234];
const A = seeds.map((s) => duel(s, false)), D = seeds.map((s) => duel(s, true)), B = seeds.map(patrol), C = seeds.map(covered);
const f = (x) => Number.isFinite(x) ? x.toFixed(1) : 'inf';
console.log('A  time to kill a tank (s):      ', A.map((r) => f(r.ttk)).join(' '), ' mean', f(mean(A.map((r) => r.ttk))));
console.log('A  first launch at (s):           ', A.map((r) => f(r.first)).join(' '));
console.log('A  nose error at launch (deg):    ', A.map((r) => f(r.err)).join(' '));
console.log('D  damage/s on a 1e5-HP tank:     ', D.map((r) => f(r.dps)).join(' '), ' mean', f(mean(D.map((r) => r.dps))));
console.log('D  nose error at launch (deg):    ', D.map((r) => f(r.err)).join(' '));
console.log('B  patrol damage/s on three tanks:', B.map((r) => f(r.dmg)).join(' '), ' mean', f(mean(B.map((r) => r.dmg))));
console.log('B  nose error at launch (deg):    ', B.map((r) => f(r.err)).join(' '));
console.log('C  survives vs one AA vehicle (s):', C.map((r) => f(r.alive)).join(' '), ' damage first', C.map((r) => f(r.dmg)).join(' '));
