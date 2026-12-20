// Feedback-pass capture scenario (sandbox only, dev staging, perf lane 2026-12-19). Key 'fbshots': next to your
// headquarters, a barracks (so its 4x4 upgrade grid can be opened on a base you own), two of your missile batteries
// ordered onto an enemy group in range, two of your Warthogs ordered onto the same group, and a forest set alight
// nearby. Visfix lane (2026-12-19): two of your rifle squads with Flamethrowers III burning out an enemy pair that also
// spots the enemy group for the missile batteries (artillery fires only on what is seen), and the aircraft framed by the
// client's follow camera. Everything is ordinary gameplay data driven by the ordinary combat and wildfire code; nothing changes a
// rule. The reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs) the ids and points to frame.
import { isWater, N, T } from './constants.js';
import { NB } from './hex.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addFacility, openSlots } from './actionBases.js';
import { fuelOf, igniteTile } from './wildfire.js';
import { KIT } from './baseMenuDefs.js';
import { lineMods, setMods } from './actionUnitUpgrades.js';

export function stageFeedback(game) {
  const me = game.civs[0], foe = game.civs[1];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: Math.max(me.res?.materials || 0, 6000), energy: Math.max(me.res?.energy || 0, 2500) };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots && s.owner < 0);
  if (!home) return { error: 'No base to stage on.' };
  if (home.owner !== me.id) { home.owner = me.id; home.tier = Math.max(home.tier || 1, 2); }

  // a barracks on the base (the 4x4 grid of its four units' upgrade lines)
  let barracks = [...game.buildings.values()].find((b) => b.owner === me.id && b.type === 'barracks');
  if (!barracks) {
    const tile = openSlots(game, home)[0];
    if (tile !== undefined) barracks = addFacility(game, me, home, 'barracks', tile, { instant: true }) || null;
    if (!barracks || !barracks.id) barracks = [...game.buildings.values()].find((b) => b.owner === me.id && b.type === 'barracks') || null;
  }

  // the field: dry, open ground 9-14 units out from the base, toward the middle of the map
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST; };
  const mid = centerOf(N >> 1);
  let dir = { x: Math.sign(mid.x - home.x) || 1, z: 0 };
  let field = null;
  for (let tries = 0; tries < 16 && !field; tries++) {
    const a = Math.atan2(dir.z, dir.x) + (tries >> 1) * .4 * (tries & 1 ? -1 : 1);
    const d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * 9), z: home.z + d.z * 9 }, q = { x: wrapX(p.x + d.x * 8), z: p.z + d.z * 8 };
    if (dry(p) && dry(q)) { field = p; dir = d; }
  }
  if (!field) field = { x: wrapX(home.x + dir.x * 9), z: home.z };
  const at = (along, side = 0) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  // a wheeled launcher can be refused on broken ground at the field: then nearer the base, then beside it
  const spawn = (civ, type, p, out) => { const u = game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .6) || game.spawn(civ, type, { x: wrapX((p.x + home.x) / 2), z: (p.z + home.z) / 2 }, 1) || game.spawn(civ, type, home, 2); if (u) out.push(u); return u; };

  const enemy = [], himars = [], warthog = [], jet = [], flamers = [], burnt = [];
  for (let i = 0; i < 6; i++) spawn(foe, i < 4 ? 'rifle_squad' : 'tank', at(8 + (i % 2) * .8, (i - 2.5) * .9), enemy);
  // the flamethrower pair: two enemy tanks (armour: they burn for a long while) on dry, open ground off to the side of
  // the group, your flame squads 1.4 short of them (inside the flamers' reach of 2.4); while they fight, your squads
  // are the batteries' spotters on the group
  const stand = (p, type) => game.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
  const flat = (p) => dry(p) && stand(p, 'tank') && stand(p, 'rifle_squad') && Math.abs((w.elev[tileAt(p.x, p.z)] ?? 0) - (w.elev[tileAt(field.x, field.z)] ?? 0)) < .25;
  let fa = 5.2, fs = 3;
  search: for (const side of [3, -3, 4.2, -4.2, 2.2, -2.2, 5.4, -5.4]) for (const along of [5.2, 4, 6.2, 3, 7, 2]) {
    if ([0, .9].every((o) => flat(at(along, side + o)) && flat(at(along + 1.4, side + o)))) { fa = along; fs = side; break search; }
  }
  for (let i = 0; i < 2; i++) spawn(foe, 'tank', at(fa + 1.4, fs + i * .9), burnt);
  const rifle = ACTION_UNITS.rifle_squad, flameLine = rifle.upgrades?.findIndex((l) => l.kit & KIT.flame) ?? -1;
  for (let i = 0; i < 2; i++) {
    const u = spawn(me, 'rifle_squad', at(fa, fs + i * .9), flamers);
    if (u && flameLine >= 0) { const lv = [0, 0, 0, 0]; lv[flameLine] = 3; setMods(u, lineMods(rifle, lv)); }
  }
  for (const u of [...enemy, ...burnt]) { u.mode = 'guard'; u.stance = 'holdFire'; }
  for (const [k, u] of flamers.entries()) { u.mode = 'guard'; u.attack = burnt[k % Math.max(1, burnt.length)]?.id ?? null; }
  // the HIMARS pair (visfix follow-up: no launch reached the client before): on flat open ground off the other side, already
  // deployed and facing a hold-fire enemy tank 5 away (range 8), which a squad of yours spots from 1.2 short of it
  let ha = 1, hs = -6.5;
  hsearch: for (const side of [-6.5, 6.5, -7.8, 7.8, -5.4, 5.4, -9, 9]) for (const along of [1, 2, 0, 3, -1]) {
    if ([0, 1.2].every((o) => flat(at(along, side + o)) && stand(at(along, side + o), 'missile_battery'))) { ha = along; hs = side; break hsearch; }
  }
  const near = (civ, type, p, out) => { const u = game.spawn(civ, type, p, .3) || game.spawn(civ, type, p, .8) || game.spawn(civ, type, p, 1.6); if (u) out.push(u); return u; };
  for (let i = 0; i < 2; i++) near(me, 'missile_battery', at(ha, hs + i * 1.2), himars) || spawn(me, 'missile_battery', at(2.5, (i - .5) * 1.6), himars);
  // the mark goes where the batteries actually stand: the first flat spot 4.5-6 down the field from the first one
  const mark = [], spot = [];
  const h0 = himars[0];
  if (h0) {
    let mp = null;
    marks: for (const r of [5, 4.5, 5.5, 6, 4]) for (const da of [0, .3, -.3, .6, -.6, .9, -.9, 1.3, -1.3, 1.8, -1.8, 2.5, -2.5, 3.1]) {
      const a = Math.atan2(dir.z, dir.x) + da, p = { x: wrapX(h0.x + Math.cos(a) * r), z: h0.z + Math.sin(a) * r };
      const q = { x: wrapX(h0.x + Math.cos(a) * (r - 1.2)), z: h0.z + Math.sin(a) * (r - 1.2) };
      if (flat(p) && stand(q, 'rifle_squad')) { mp = [p, q]; break marks; }
    }
    if (mp) { near(foe, 'tank', mp[0], mark); near(me, 'rifle_squad', mp[1], spot); }
  }
  for (const u of mark) { u.mode = 'guard'; u.stance = 'holdFire'; }
  for (const u of spot) { u.mode = 'guard'; u.stance = 'holdFire'; }
  for (const u of himars) {
    const t = mark[0];
    u.mode = 'guard'; u.attack = t?.id ?? null; u.deployed = true; u.setupUntil = 0;
    if (t) u.yaw = Math.atan2(dxBetween(u.x, t.x), t.z - u.z);
  }
  for (let i = 0; i < 2; i++) spawn(me, 'fighter', at(-2, (i - .5) * 2.2), warthog);
  for (let i = 0; i < 2; i++) spawn(me, 'jet_fighter', at(-3, (i - .5) * 2.2), jet);   // the air-wing lane's Fighter Jet
  // the jets carry Missile Racks III and Flares III, so the remodel's upgrade kit is in the shots
  const jetDef = ACTION_UNITS.jet_fighter, jetLv = (jetDef?.upgrades ?? []).map((l) => (l.kit & (KIT.hardpoints | KIT.flares)) ? 3 : 0);
  for (const u of jet) if (u) setMods(u, lineMods(jetDef, jetLv));
  const yaw = Math.atan2(dir.x, dir.z);
  for (const [k, u] of [...warthog, ...jet].entries()) { u.yaw = yaw; u.mode = 'guard'; u.attack = enemy[k % enemy.length]?.id ?? null; }

  // the nearest stand of forest, set alight over a few hexes
  let fire = -1, best = Infinity;
  for (let t = 0; t < N; t++) {
    if (fuelOf(game, t) <= 0) continue;
    const d = distance(centerOf(t), field);
    if (d > 4 && d < best) { best = d; fire = t; }
  }
  const lit = [];
  if (fire >= 0) {
    const queue = [fire], seen = new Set(queue);
    while (queue.length && lit.length < 10) {
      const t = queue.shift();
      if (igniteTile(game, t)) lit.push(t);
      for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0 && !seen.has(n) && fuelOf(game, n) > 0) { seen.add(n); queue.push(n); } }
    }
  }
  game.refreshVisibility();
  const fc = fire >= 0 ? centerOf(fire) : null;
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbshots', arena: tileAt(field.x, field.z), A: [...himars, ...warthog].map((u) => u.id), B: enemy.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, barracks: barracks?.id ?? -1, himars: himars.map((u) => u.id), himarsTarget: mark[0]?.id ?? -1, warthog: warthog.map((u) => u.id), jet: jet.map((u) => u.id),
        enemy: enemy.map((u) => u.id), field, fire: fc, lit: lit.length, flamers: flamers.map((u) => u.id), burnt: burnt.map((u) => u.id) },
    } },
  };
}

void ACTION_UNITS;
