// Feedback-pass capture scenario (sandbox only, dev staging, perf lane 2026-12-19). Key 'fbshots': next to your
// headquarters, a barracks (so its 4x4 upgrade grid can be opened on a base you own), two of your missile batteries
// ordered onto an enemy group in range, two of your Warthogs ordered onto the same group, and a forest set alight
// nearby. Visfix lane (2026-12-19): two of your rifle squads with Flamethrowers III burning out an enemy pair that also
// spots the enemy group for the missile batteries (artillery fires only on what is seen), and the aircraft framed by the
// client's follow camera. Everything is ordinary gameplay data driven by the ordinary combat and wildfire code; nothing changes a
// rule. The reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs) the ids and points to frame.
import { isWater, N, T } from './constants.js';
import { disk, NB } from './hex.js';
import { ACTION_BUILDINGS, ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addFacility, fortifyBase, openSlots, setLevel, siteRefusal, slotTurret } from './actionBases.js';
import { fuelOf, igniteTile } from './wildfire.js';
import { addCrater, addRubble, addWreck, RUBBLE_KIND } from './battlefield.js';   // fb/flames: burning wrecks in 'fbflames'
import { KIT } from './baseMenuDefs.js';
import { setMods, upgradeMods } from './actionUnitUpgrades.js';
import { mirePour, mireState, mireTotal } from './mire.js';
import { wormMass, wormPlan } from './mireWorm.js';
import { constructDefense } from './actionBases.js';
import { movesForce, movesState } from './mireMoves.js';
import { offerRewards } from './hordeRewards.js';
import { strainState, strainsSpawn } from './mireStrains.js';
import { MUT } from './mireMutations.js';   // mire2   // fb/mire: strains in the 'fbmire' tide
import { stageRoads } from './devRoadScenario.js';   // worldart: the bridge captures reuse its river crossings
import { forceMapEvent, MEV_KIND } from './mapEvents.js';   // mapevents lane: 'fbmev' staging
import { connect } from './actionMap.js';   // artaudit: 'fbroads' staging
import { manDefence } from './aiTrenches.js';   // fb/aitrench: the AI's trench line in 'fbart'
import { moveGroup } from './actionAIOps.js';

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
  // flame2 (2026-12-20): the staged tanks hung off a ridge edge. Of every standable spot over the side of the field, take the
  // levellest: the four places (two squads, two tanks) and the ground 0.55 round each, scored by the largest height step
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const bump = (p) => { const e = elevAt(p.x, p.z); let m = 0; for (let k = 0; k < 6; k++) m = Math.max(m, Math.abs(elevAt(p.x + Math.cos(k * 1.047) * .55, p.z + Math.sin(k * 1.047) * .55) - e)); return m; };
  let fa = 5.2, fs = 3, flameFlat = false, flatBest = Infinity;
  for (let side = -6; side <= 6; side += .6) for (let along = 2; along <= 8; along += .6) {
    if (Math.abs(side) < 1.6 && along > 6.4) continue;   // keep clear of the enemy group at 8 down the field
    const spots = [0, 1.2].flatMap((o) => [at(along, side + o), at(along + 1.4, side + o)]);
    if (!spots.every((p) => dry(p) && stand(p, 'tank') && stand(p, 'rifle_squad'))) continue;
    const score = Math.max(...spots.map(bump)) + Math.abs(side) * .002;
    if (score < flatBest) { flatBest = score; fa = along; fs = side; flameFlat = true; }
  }
  // flame2: a tight spawn (.05) was refused here and the fallback dropped the pair 3 or more apart, out of flame reach: widen
  // round the spot itself first
  const close = (civ, type, p, out) => { for (const r of [.05, .25, .5, .8]) { const u = game.spawn(civ, type, p, r); if (u) { out.push(u); return u; } } return spawn(civ, type, p, out); };
  for (let i = 0; i < 2; i++) close(foe, 'tank', at(fa + 1.4, fs + i * 1.2), burnt);
  // flame2: the flamer series now comes after the HIMARS and air groups; the pair must still be alive (a burning wreck is no
  // target, so the squads stopped flaming before the camera arrived): ten times the health
  for (const u of burnt) { u.maxHp *= 10; u.hp = u.maxHp; }
  const rifle = ACTION_UNITS.rifle_squad, flameLine = rifle.upgrade?.kit & KIT.flame ? 0 : -1;   // fb/upgrade1: its one upgrade
  for (let i = 0; i < 2; i++) {
    const u = close(me, 'rifle_squad', at(fa, fs + i * 1.2), flamers);
    if (u && flameLine >= 0) setMods(u, upgradeMods(rifle));
  }
  for (const u of [...enemy, ...burnt]) { u.mode = 'guard'; u.stance = 'holdFire'; }
  for (const [k, u] of flamers.entries()) { u.mode = 'guard'; u.attack = burnt[k % Math.max(1, burnt.length)]?.id ?? null; u.coverReady = 1e9; }   // flame2: hold the staged spot (no dash for cover out of flame reach)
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
  // the jets carry their upgrade (Missile Racks), so the remodel's upgrade kit is in the shots
  const jetDef = ACTION_UNITS.jet_fighter;
  for (const u of jet) if (u) setMods(u, upgradeMods(jetDef));
  const yaw = Math.atan2(dir.x, dir.z);
  for (const [k, u] of [...warthog, ...jet].entries()) { u.yaw = yaw; u.mode = 'guard'; u.attack = enemy[k % enemy.length]?.id ?? null; }

  // airhimars (2026-12-20): the pair fire 2.4 s apart (not in the same tick); a third battery beside them parked side-on
  // to the mark (its pod traverses ~100 degrees on the turntable before it fires), with Extra Salvo I (a two-rocket
  // ripple), holding its first shot 25 s so the capture sees the traverse; the mark is made to last. Air: an enemy
  // Fighter Jet and helicopter (hold fire, made to last) for the second jet to dogfight, and a helicopter of yours on the
  // enemy group (it drops down to fire)
  const himarsTurn = [], foeAir = [], heli = [];
  if (himars[1]) himars[1].readyAt = game.time + 2.4;
  const mk = mark[0];
  if (mk) { mk.maxHp *= 40; mk.hp = mk.maxHp; }
  if (h0 && mk) {
    // 5.2 from the mark (well outside the 3.5 dead zone), off the pair's line of fire by ~30 degrees
    const ba = Math.atan2(h0.z - mk.z, dxBetween(mk.x, h0.x));
    turn: for (const r of [5.2, 4.6, 5.8, 6.4]) for (const da of [.5, -.5, .8, -.8, 1.1, -1.1, .3, -.3, 1.5, -1.5]) {
      const p = { x: wrapX(mk.x + Math.cos(ba + da) * r), z: mk.z + Math.sin(ba + da) * r };
      if (stand(p, 'missile_battery') && near(me, 'missile_battery', p, himarsTurn)) break turn;
    }
    const bat = ACTION_UNITS.missile_battery;
    for (const u of himarsTurn) {
      u.mode = 'guard'; u.attack = mk.id; u.deployed = true; u.setupUntil = 0; u.readyAt = game.time + 25;
      u.yaw = Math.atan2(dxBetween(u.x, mk.x), mk.z - u.z) + 1.75; u.turretYaw = u.yaw;
      setMods(u, upgradeMods(bat));
    }
  }
  spawn(foe, 'jet_fighter', at(9, 3), foeAir); spawn(foe, 'helicopter', at(9.5, -2.5), foeAir);
  for (const u of foeAir) { u.mode = 'guard'; u.stance = 'holdFire'; u.maxHp *= 6; u.hp = u.maxHp; }
  if (jet[1] && foeAir[0]) jet[1].attack = foeAir[0].id;
  spawn(me, 'helicopter', at(-1.5, 3), heli);
  for (const u of heli) { u.mode = 'guard'; u.attack = enemy[0]?.id ?? null; }
  // fb/heli (2026-12-23): a helicopter of yours lining up its shots on a made-to-last hold-fire enemy tank clear of the group
  // (group 'helilaunch': hovering and yawing onto it, then the missiles leaving its rails side-on, from behind and through its nose sight)
  const heliLine = [], heliMark = [];
  // the levellest open, dry spot off the far side of the field (clear of the group, the flamers and the base)
  let markAt = at(3, -6), markBest = Infinity;
  for (let side = -9; side <= 9; side += .7) for (let along = -2; along <= 8; along += .7) {
    if (Math.abs(side) < 3.4) continue;
    const p = at(along, side);
    if (!stand(p, 'tank') || tileAt(p.x, p.z) < 0 || isWater(w.terr[tileAt(p.x, p.z)])) continue;
    const sc = bump(p) + (dry(p) ? 0 : .5) + (dry(at(along - 2.2, side)) ? 0 : .3) + Math.abs(along - 3) * .01 + (side > 0 ? .02 : 0);
    if (sc < markBest) { markBest = sc; markAt = p; }
  }
  close(foe, 'tank', markAt, heliMark);
  for (const u of heliMark) { u.mode = 'guard'; u.stance = 'holdFire'; u.braced = true; u.maxHp *= 60; u.hp = u.maxHp; }
  spawn(me, 'helicopter', { x: wrapX(markAt.x - dir.x * 3.2), z: markAt.z - dir.z * 3.2 }, heliLine);
  for (const u of heliLine) { u.mode = 'guard'; u.fuel = 1e4; u.attack = heliMark[0]?.id ?? null; }
  // airhimars (zoom-compressed heights): a bomber flying runs on the (40x hp) mark, so a battle-zoom shot can hold a jet and
  // a bomber at their cruise heights in one frame
  const bomber = [];
  spawn(me, 'bomber', at(-3, -3), bomber);
  for (const u of bomber) { u.mode = 'guard'; u.attack = mk?.id ?? enemy[0]?.id ?? null; }

  // shots2 (2026-12-20): the technical parked by the base next to a scout buggy and an armoured car (hold fire, so they stay put)
  const technical = [], parked = [];
  const tech = spawn(me, 'technical', at(-6.5, 1.5), technical);
  if (tech) for (const type of ['scout_buggy', 'armored_car']) { const u = game.spawn(me, type, tech, .62) || game.spawn(me, type, tech, 1); if (u) parked.push(u); }
  for (const u of [...technical, ...parked]) { u.mode = 'guard'; u.stance = 'holdFire'; u.yaw = yaw + .6; }

  // aamodel (2026-12-20): two mobile air defenses (the 8x8 SPAAG remodel) off the far side of the field, out of reach of the
  // hold-fire enemy group, on a hold-fire enemy helicopter of their own (made to last); the first carries its upgrade
  // (Proximity Fuzes, fb/upgrade1). They traverse, elevate and fire at it
  const aa = [], aaAir = [];
  for (const [along, side] of [[4.5, 6.5], [4, 5.2]]) spawn(me, 'air_defense', at(along, side), aa);
  spawn(foe, 'helicopter', at(7.5, 8), aaAir);
  // fb/flares (2026-12-21): it carries flares (a salvo every 10 s at most), so the flak sets off its flares ('flares' shots). A staging
  // device since fb/upgrade1: no helicopter upgrade grants flares (the bomber's Countermeasures do)
  const heliDef = ACTION_UNITS.helicopter;
  for (const u of aaAir) {
    u.mode = 'guard'; u.stance = 'holdFire';
    setMods(u, { ...upgradeMods(heliDef), flares: { cooldown: 10 } });
    u.maxHp *= 30; u.hp = u.maxHp;
  }
  const aaDef = ACTION_UNITS.air_defense;
  for (const [k, u] of aa.entries()) {
    u.mode = 'guard'; u.attack = aaAir[0]?.id ?? null; u.maxHp *= 6; u.hp = u.maxHp; u.yaw = yaw - .9;
    if (k === 0) setMods(u, upgradeMods(aaDef));
  }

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
        enemy: enemy.map((u) => u.id), field, fire: fc, lit: lit.length, flamers: flamers.map((u) => u.id), flameFlat, flameBump: Number.isFinite(flatBest) ? +flatBest.toFixed(3) : null, burnt: burnt.map((u) => u.id),
        technical: technical.map((u) => u.id), parked: parked.map((u) => u.id),
        himarsTurn: himarsTurn.map((u) => u.id), foeAir: foeAir.map((u) => u.id), heli: heli.map((u) => u.id), bomber: bomber.map((u) => u.id),
        heliLine: heliLine.map((u) => u.id), heliMark: heliMark.map((u) => u.id),
        aa: aa.map((u) => u.id), aaAir: aaAir.map((u) => u.id) },
    } },
  };
}

void ACTION_UNITS;

// ------------------------------------------------------------------ 'fbmire' (shots2 lane, 2026-12-20)
// The Mire captures: a sandbox started with objective 'horde' (the Blight is the last civ, hives grown as in Survival). The
// staging pours a Mire tide 12 out from your headquarters toward the middle of the map, behind a defended line 5.5 out
// (rifle and flamethrower squads, tanks, an armoured car, all kept alive so the edge holds and the creatures pile at it),
// a Worm gathering at its own pool off to one side, and four of your helicopters held low over a third pool so Spore
// Spires grow under them and lob globs at them. A dev task in the scheduler (before the horde step) keeps the staging
// alive: it tops the pools up, holds the helicopters, and heals your units, structures and the Worm (so it keeps
// leaping). Ordinary Mire, Worm and spire code does the rest. The reply's `fb` map gives the client the points.

export function stageMire(game) {
  const me = game.civs[0], h = game.horde;
  if (!h) return { error: 'fbmire needs a horde sandbox (-objective horde).' };
  for (const [id, u] of [...game.units]) if (!game.civs[u.owner]?.horde) game.units.delete(id);
  game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 9000, energy: 4000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t]; };
  const mid = centerOf(N >> 1);
  // the direction with dry ground out to 13 (the tide's road to the base)
  let dir = null;
  const a0 = Math.atan2(mid.z - home.z, dxBetween(home.x, mid.x));
  for (let k = 0; k < 16 && !dir; k++) {
    const a = a0 + (k >> 1) * .35 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    if ([4, 6, 8, 10, 12, 13].every((r) => dry({ x: wrapX(home.x + d.x * r), z: home.z + d.z * r }))) dir = d;
  }
  dir ??= { x: Math.cos(a0), z: Math.sin(a0) };
  const at = (along, side = 0) => ({ x: wrapX(home.x + dir.x * along - dir.z * side), z: home.z + dir.z * along + dir.x * side });
  const spawn = (type, p, out) => { const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .5) || game.spawn(me, type, p, 1.2); if (u) out.push(u); return u; };

  // the defended edge: a line across the tide's road, 5.5 out
  const line = [];
  const rifle = ACTION_UNITS.rifle_squad, flameLine = rifle.upgrade?.kit & KIT.flame ? 0 : -1;   // fb/upgrade1: its one upgrade
  const roster = ['tank', 'rifle_squad', 'rifle_squad', 'flame', 'armored_car', 'flame', 'rifle_squad', 'rifle_squad', 'tank'];
  roster.forEach((type, i) => {
    const u = spawn(type === 'flame' ? 'rifle_squad' : type, at(5.5, (i - (roster.length - 1) / 2) * .75), line);
    if (u && type === 'flame' && flameLine >= 0) setMods(u, upgradeMods(rifle));
    if (u) { u.mode = 'guard'; u.yaw = Math.atan2(dir.x, dir.z); }
  });

  // the tide, the Worm's pool (60 degrees off to one side) and the spire pool (off to the other side)
  mireState(h);
  const tide = at(12), wormP = at(10.5, 6), spireP = at(9, -6.5);
  for (let left = 15000; left > 0; left -= 1500) mirePour(game, h, tide.x, tide.z, 1500, 2);
  mirePour(game, h, wormP.x, wormP.z, wormMass() + 300, 2);
  mirePour(game, h, spireP.x, spireP.z, 2600, 1.6);
  h.worms ??= [];
  wormPlan(game, h, [{ x: wormP.x, z: wormP.z }], game.time + 4);
  h.mc = MUT.hides | MUT.acid;   // mire2: a mutated wave, for the HUD and its captures
  h.wave = Math.max(h.wave, 5); h.phase = 'wave'; h.waveStart = game.time; h.waveLimit = 1e9; h.waveTotal = Math.round(mireTotal(h)); h.clockAt = game.time;

  // helicopters held low over the spire pool (a spire grows within two hexes of an aircraft over thick slick)
  const helis = [], holds = [];
  for (let i = 0; i < 4; i++) {
    const p = { x: wrapX(spireP.x + (i % 2 ? 1 : -1) * 1.6), z: spireP.z + (i < 2 ? -1.6 : 1.6) };
    const u = game.spawn(me, 'helicopter', p, .05) || game.spawn(me, 'helicopter', p, .6);
    if (u) { helis.push(u); holds.push(p); u.mode = 'guard'; u.stance = 'holdFire'; }
  }

  // the dev task: tops the pools up, holds the helicopters, heals the defenders, the base and the Worm
  const t0 = game.time;
  const task = { name: 'fbstage', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    const t = game.time - t0, k = game.tickN;
    if (k % 20 === 0 && t < 600) mirePour(game, h, tide.x, tide.z, 1200, 2);   // fb/mire: 600 s (was 300): the later groups keep a tide
    if (k % 40 === 20) mirePour(game, h, spireP.x, spireP.z, 500, 1.6);
    // fb/mire: three Brutes and two Spitters in the tide (born at its far side, they walk in with it)
    // mire2: and a Bulwark, a Delver (it tunnels toward the base) and two Swarms
    // by the clock, not the tick number: a live match's task may not see every tick (mire2: no strain came on an odd tick)
    if (t - (task.strainAt ?? -99) >= 5 && t < 900) {
      task.strainAt = t;
      const list = strainState(h).list, n = (kk) => list.filter((x) => x.k === kk).length;
      const want = [3 - n('brute'), 2 - n('spitter'), 1 - n('bulwark'), 1 - n('delver'), 2 - n('swarm')].map((v) => (v > 0 ? 1 : 0));
      if (want.some((v) => v)) { const p = at(11, (k % 3 - 1) * 1.2); strainsSpawn(game, h, { x: p.x, z: p.z, st: want }); }
    }
    if (k % 30 === 10 && !h.worms.length) { mirePour(game, h, wormP.x, wormP.z, wormMass() + 300, 2); wormPlan(game, h, [{ x: wormP.x, z: wormP.z }], game.time + 2); }
    for (const u of line) if (game.units.get(u.id) === u) u.hp = Math.max(u.hp, u.maxHp * .8);
    helis.forEach((u, i) => {
      if (game.units.get(u.id) !== u) return;
      const p = holds[i];
      u.hp = Math.max(u.hp, u.maxHp * .8);
      u.x = p.x; u.z = p.z; u.tile = tileAt(p.x, p.z); u.altitude = 1; u.vx = u.vz = u.fvx = u.fvz = 0;
      u.grounded = false; u.goal = null; u.path = []; u.orders = []; u.airOrder = null;
    });
    for (const b of game.buildings.values()) if (b.owner === me.id && b.hp < b.maxHp * .7) b.hp = b.maxHp * .7;
    for (const wv of h.worms) { const u = wv.uid && game.units.get(wv.uid); if (u && u.hp < u.maxHp * .6) u.hp = u.maxHp * .6; }
  } };
  addDevTask(game, task);   // mire2: also before the scheduler exists (the live match stages before its first tick)
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbmire', arena: tileAt(at(8).x, at(8).z), A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, dir, tide, worm: wormP, spire: spireP, edge: at(5.5), line: line.map((u) => u.id), helis: helis.map((u) => u.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbfx' (blightfx lane, 2026-12-22)
// The Mire hurt, for the captures: a horde sandbox (objective 'horde') with a dense tide 11 out running onto a line 5.5 out
// of machine guns (armoured cars, technicals, buggies, an autocannon IFV) and flamethrower squads, with self-propelled guns
// and mortar teams 2.5 out shelling the mass. So the client shows its craters, machine-gun lanes, fire line, husks and
// scorch with the ordinary combat and Mire code. A dev task tops the tide up and keeps the line and the guns alive.
export function stageFx(game) {
  const me = game.civs[0], h = game.horde;
  if (!h) return { error: 'fbfx needs a horde sandbox (-objective horde).' };
  for (const [id, u] of [...game.units]) if (!game.civs[u.owner]?.horde) game.units.delete(id);
  game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 9000, energy: 4000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t]; };
  const mid = centerOf(N >> 1);
  let dir = null;
  const a0 = Math.atan2(mid.z - home.z, dxBetween(home.x, mid.x));
  for (let k = 0; k < 16 && !dir; k++) {
    const a = a0 + (k >> 1) * .35 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    if ([3, 5, 7, 9, 11, 12].every((r) => dry({ x: wrapX(home.x + d.x * r), z: home.z + d.z * r }))) dir = d;
  }
  dir ??= { x: Math.cos(a0), z: Math.sin(a0) };
  const at = (along, side = 0) => ({ x: wrapX(home.x + dir.x * along - dir.z * side), z: home.z + dir.z * along + dir.x * side });
  const spawn = (type, p, out) => { const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .5) || game.spawn(me, type, p, 1.2); if (u) out.push(u); return u; };
  const keep = [];
  const rifle = ACTION_UNITS.rifle_squad, flameLine = rifle.upgrade?.kit & KIT.flame ? 0 : -1;   // fb/upgrade1: its one upgrade
  const roster = ['armored_car', 'flame', 'technical', 'mech_infantry', 'flame', 'scout_buggy', 'armored_car', 'flame', 'technical'];
  const yaw = Math.atan2(dir.x, dir.z);
  roster.forEach((type, i) => {
    const u = spawn(type === 'flame' ? 'rifle_squad' : type, at(5.5, (i - (roster.length - 1) / 2) * .7), keep);
    if (u && type === 'flame' && flameLine >= 0) setMods(u, upgradeMods(rifle));
    if (u) { u.mode = 'guard'; u.yaw = yaw; }
  });
  ['sp_artillery', 'mortar_team', 'mortar_team', 'mortar_team', 'sp_artillery'].forEach((type, i) => {
    const u = spawn(type, at(2.5, (i - 2) * 1.1), keep);
    if (u) { u.mode = 'guard'; u.yaw = yaw; }
  });
  mireState(h);
  const tide = at(11);
  for (let left = 9000; left > 0; left -= 1500) mirePour(game, h, tide.x, tide.z, 1500, 2.2);
  h.wave = Math.max(h.wave, 3); h.phase = 'wave'; h.waveStart = game.time; h.waveLimit = 1e9; h.waveTotal = Math.round(mireTotal(h)); h.clockAt = game.time;
  const t0 = game.time;
  addDevTask(game, { name: 'fbstage', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    const t = game.time - t0, k = game.tickN;
    if (k % 20 === 0 && t < 400 && mireTotal(h) < 12000) mirePour(game, h, tide.x, tide.z, 900, 2.2);
    for (const u of keep) if (game.units.get(u.id) === u) u.hp = Math.max(u.hp, u.maxHp * .8);
    for (const b of game.buildings.values()) if (b.owner === me.id && b.hp < b.maxHp * .7) b.hp = b.maxHp * .7;
  } });
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbfx', arena: tileAt(at(7).x, at(7).z), A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, dir, tide, edge: at(5.5), guns: at(2.5), line: keep.map((u) => u.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbmoves' (miremoves lane, 2026-12-22)
// The Mire's moves (mireMoves.js) for the captures: a horde sandbox (objective 'horde') with a short defended line of
// bunkers and wire 5.5 out across the tide's road (troops kept alive behind it), nothing on the left flank (the weak side a
// flank surge swings to), a self-propelled gun standing alone and unscreened 4.5 out on the right (a tendril's prize), a
// depot 3 behind the line (a tar volley's target) and a tide of 5,000 12 out, topped up to about 7,000 (a mid-game wave's
// mass: more buries the whole base and the tells with it). A dev task forces the moves in turn,
// each until it starts (flank, lunge, breach, volley, then again), heals the line and keeps the gun in place, so every tell
// and every move plays out with the ordinary code. The reply's `fb` map gives the client the points.
/**
 * Puts a dev task in the scheduler before the horde step. A live sandbox can be staged before its first tick, when the
 * scheduler does not exist yet: then the task goes in on the next tick (the game's own tick, wrapped once).
 */
export function addDevTask(game, task) {
  const put = () => {
    const tasks = game.sched.tasks;
    if (tasks.some((x) => x.name === task.name)) return;
    const i = tasks.findIndex((x) => x.name === 'horde');
    tasks.splice(i < 0 ? tasks.length : i, 0, task);
  };
  if (game.sched?.tasks) { put(); return; }
  const tick = game.tick;
  game.tick = function (...a) {
    if (this.sched?.tasks) { delete this.tick; put(); }
    return tick.apply(this, a);
  };
}

export function stageMoves(game) {
  const me = game.civs[0], h = game.horde;
  if (!h) return { error: 'fbmoves needs a horde sandbox (-objective horde).' };
  for (const [id, u] of [...game.units]) if (!game.civs[u.owner]?.horde) game.units.delete(id);
  game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 20000, energy: 8000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t]; };
  const mid = centerOf(N >> 1);
  let dir = null;
  const a0 = Math.atan2(mid.z - home.z, dxBetween(home.x, mid.x));
  for (let k = 0; k < 16 && !dir; k++) {
    const a = a0 + (k >> 1) * .35 * (k & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    if ([4, 6, 8, 10, 12, 13].every((r) => dry({ x: wrapX(home.x + d.x * r), z: home.z + d.z * r }))) dir = d;
  }
  dir ??= { x: Math.cos(a0), z: Math.sin(a0) };
  const at = (along, side = 0) => ({ x: wrapX(home.x + dir.x * along - dir.z * side), z: home.z + dir.z * along + dir.x * side });
  const built = (type, p, yaw) => {
    const r = constructDefense(game, me, type, p, false, yaw);
    const b = r.building && game.buildings.get(r.building);
    if (b) { b.done = true; b.progress = 1; b.state = 'operational'; b.hp = b.maxHp; game.buildingsVer = (game.buildingsVer || 0) + 1; }
    return b;
  };
  const yawOut = Math.atan2(dir.x, dir.z);
  const works = [];
  for (let i = -3; i <= 3; i++) { const b = built(i % 2 ? 'guard_post' : 'bunker', at(5.5, i * 1.1), yawOut); if (b) works.push(b); }
  const depot = built('city_turret', at(3, -.6), yawOut);
  if (depot) works.push(depot);
  const line = [];
  const spawn = (type, p) => { const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .5) || game.spawn(me, type, p, 1.2); if (u) { u.mode = 'guard'; u.yaw = yawOut; line.push(u); } return u; };
  for (let i = -2; i <= 2; i++) spawn(i === 0 ? 'tank' : 'rifle_squad', at(4.6, i * 1.2));
  const gunP = at(6.5, 5.2);
  const gun = game.spawn(me, 'sp_artillery', gunP, .05) || game.spawn(me, 'sp_artillery', gunP, .6);
  if (gun) { gun.mode = 'guard'; gun.stance = 'holdFire'; }
  mireState(h);
  const tide = at(12);
  for (let left = 5000; left > 0; left -= 1000) mirePour(game, h, tide.x, tide.z, 1000, 2.2);
  h.wave = Math.max(h.wave, 12); h.phase = 'wave'; h.waveStart = game.time; h.waveLimit = 1e9; h.waveTotal = Math.round(mireTotal(h)); h.clockAt = game.time;
  movesState(h).left = 0;   // no planned moves: the task below forces them in turn
  const order = ['flank', 'lunge', 'breach', 'volley'];
  let turn = 0, nextAt = game.time + 8;
  const t0 = game.time;
  const task = { name: 'fbstage', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    const t = game.time - t0, k = game.tickN;
    if (k % 20 === 0 && t < 600 && mireTotal(h) < 7000) mirePour(game, h, tide.x, tide.z, 700, 2.2);
    for (const u of line) if (game.units.get(u.id) === u) u.hp = Math.max(u.hp, u.maxHp * .8);
    if (gun && game.units.get(gun.id) === gun) {
      gun.hp = Math.max(gun.hp, gun.maxHp * .6);
      if (Math.hypot(dxBetween(gun.x, gunP.x), gun.z - gunP.z) > .4) { gun.x = gunP.x; gun.z = gunP.z; gun.tile = tileAt(gunP.x, gunP.z); gun.goal = null; gun.path = []; gun.orders = []; }
    }
    for (const b of game.buildings.values()) if (b.owner === me.id && b.hp < b.maxHp * .6) b.hp = b.maxHp * .6;
    const live = h.mv?.list?.some((e) => e.ph < 3);
    if (!live && game.time >= nextAt && k % 5 === 0) {
      if (movesForce(game, h, order[turn % order.length])) { turn++; nextAt = game.time + 6; }
      else if (game.time > nextAt + 20) { turn++; nextAt = game.time; }   // no target for it here: the next one
    }
  } };
  addDevTask(game, task);
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbmoves', arena: tileAt(at(8).x, at(8).z), A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, dir, tide, edge: at(5.5), gun: gun?.id ?? -1, gunP, works: works.map((b) => b.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbclaim' (claimunseen lane, 2026-12-20)
// A capture order on a site you have never seen (user: "you can't send troops to cities you haven't seen yet to claim").
// The sandbox reveals the whole map to humans (worker.js sandboxReveal), so this staging turns that off for the match and
// forgets what you have seen (explored, site intel, remembered structures and ruins), then puts two of your rifle
// squads at your headquarters. claimSite is the nearest neutral site (no headquarters, on land) out of your sight: your
// map shows it as its match-start record (fogBase.js). The client (GameBootstrap.FeedbackShots.cs, group 'claim')
// right-clicks it with the squads selected, logs the order's answer and follows them until it is captured.
export function stageClaim(game) {
  const me = game.civs[0];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  game.sandboxReveal = false;
  me.explored.fill(0); me.siteIntel.clear(); me.ruinIntel?.clear?.(); me.seenB?.clear?.();
  game.visPasses?.delete(me);
  const claim = [];
  for (let i = 0; i < 2; i++) { const u = game.spawn(me, 'rifle_squad', home, 1.2 + i * .5); if (u) claim.push(u); }
  game.refreshVisibility();
  const claimSite = game.sites.filter((s) => s.owner < 0 && !s.hq && !me.visible[s.tile] && !me.siteIntel.has(s.id) && !isWater(game.world.terr[s.tile]))
    .sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbclaim', arena: home.tile, A: claim.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, claim: claim.map((u) => u.id), claimSite: claimSite?.id ?? -1,
        claimX: claimSite?.x ?? null, claimZ: claimSite?.z ?? null },
    } },
  };
}

// ------------------------------------------------------------------ 'fbreward' (blightally lane, 2026-12-22)
// The breather reward picker: a horde sandbox (-objective horde) held in a long breather after wave 6, with Tier II
// and the troops a seat of that wave fields, and an offer drawn as endWave draws it (hordeRewards.offerRewards). The
// client (GameBootstrap.FeedbackShots.cs, group 'reward') captures the cards, picks one with the 2 key's path and
// captures the chosen card.
export function stageReward(game) {
  const me = game.civs[0], h = game.horde;
  if (!h) return { error: 'fbreward needs a horde sandbox (-objective horde).' };
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  me.age = Math.max(me.age, 1);
  me.res = { materials: 1400, energy: 600 };
  for (const t of ['rifle_squad', 'rifle_squad', 'mortar_team', 'tank', 'sp_artillery']) game.spawn(me, t, home, 1.6);
  // the breather is held (1e6 s): the HUD reads HELD for a countdown that long (HordeHud.Countdown)
  h.wave = Math.max(h.wave, 6); h.phase = 'breather'; h.phaseEnd = game.time + 1e6; h.clockAt = game.time;
  offerRewards(game, h);
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbreward', arena: home.tile, A: [], B: [], fb: { home: { id: home.id, x: home.x, z: home.z } } } } };
}

// ------------------------------------------------------------------ 'fbref' (shoreline lane, 2026-12-22)
// Reference views for visual reviews (user: "a professional visual standard"). A quiet sandbox: no staged battle, no
// fire, nothing left moving. Two rifle squads and a tank of yours stand on the coast nearest your headquarters (land
// beside the sea, two to four sea neighbours: a stretch of coastline, not a spit), so the coast close-ups show units on
// the drawn beach. The client (GameBootstrap.FeedbackShots.cs, group 'ref') finds the river crossing and the mountain
// itself and frames every view.
export function stageRef(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world, sea = (t) => t >= 0 && isWater(w.terr[t]) && !w.lake?.[t];
  let coast = -1, best = Infinity;
  for (let t = 0; t < N; t++) {
    if (sea(t) || isWater(w.terr[t]) || w.river[t] || w.lake?.[t] || w.terr[t] >= T.MOUNTAIN) continue;
    let s = 0; for (let d = 0; d < 6; d++) if (sea(NB[t * 6 + d])) s++;
    if (s < 2 || s > 4) continue;
    const d = distance(centerOf(t), home);
    if (d < best) { best = d; coast = t; }
  }
  const units = [];
  let seaward = { x: 1, z: 0 };
  if (coast >= 0) {
    const c = centerOf(coast);
    let sx = 0, sz = 0;
    for (let d = 0; d < 6; d++) { const n = NB[coast * 6 + d]; if (!sea(n)) continue; const p = centerOf(n); sx += dxBetween(c.x, p.x); sz += p.z - c.z; }
    const l = Math.hypot(sx, sz) || 1; seaward = { x: sx / l, z: sz / l };
    // along the coast, a little inland of the hex centre (the drawn beach runs between this hex and the sea)
    const along = (k, back) => ({ x: wrapX(c.x - seaward.z * k - seaward.x * back), z: c.z + seaward.x * k - seaward.z * back });
    for (const [k, type] of [[-.5, 'rifle_squad'], [.5, 'rifle_squad'], [0, 'tank']]) {
      const p = along(k, type === 'tank' ? .45 : .1);
      const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .3) || game.spawn(me, type, p, .7);
      if (u) { u.mode = 'guard'; u.stance = 'holdFire'; units.push(u); }
    }
  }
  // trees2 (vehicles lane, 2026-12-23): units at a wood's edge, so the trees can be judged by how much of the ground and
  // the units under and beside them stays in view (two squads and a tank of yours in the open, an enemy squad among the
  // first trees; everyone holds fire, so the scene stays quiet for the other views)
  let edge = -1, edgeBest = Infinity, open = -1;
  for (let t = 0; t < N; t++) {
    if (w.terr[t] !== T.FOREST || w.river[t]) continue;
    let o = -1; for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0 && (w.terr[n] === T.GRASS || w.terr[n] === T.PLAINS) && !w.river[n]) { o = n; break; } }
    if (o < 0) continue;
    const d = distance(centerOf(t), home);
    if (d > 4 && d < edgeBest) { edgeBest = d; edge = t; open = o; }
  }
  const edgeUnits = [];
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (edge >= 0) {
    const fc = centerOf(edge), oc = centerOf(open);
    const ex = dxBetween(fc.x, oc.x), ez = oc.z - fc.z, el = Math.hypot(ex, ez) || 1, ux = ex / el, uz = ez / el;
    const at = (k, side) => ({ x: wrapX(fc.x + ux * k - uz * side), z: fc.z + uz * k + ux * side });
    const place = (civ, type, p) => { const u = civ && (game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .3)); if (u) { u.mode = 'guard'; u.stance = 'holdFire'; edgeUnits.push(u); } return u; };
    place(me, 'rifle_squad', at(.62, -.18)); place(me, 'rifle_squad', at(.62, .2)); place(me, 'tank', at(.82, 0));
    place(foe, 'rifle_squad', at(.05, 0));
  }
  game.refreshVisibility();
  const cp = coast >= 0 ? centerOf(coast) : null;
  const ec = edge >= 0 ? centerOf(edge) : null, eo = edge >= 0 ? centerOf(open) : null;
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbref', arena: home.tile, A: units.concat(edgeUnits.filter((u) => u.owner === me.id)).map((u) => u.id), B: edgeUnits.filter((u) => u.owner !== me.id).map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: { x: home.x, z: home.z }, coast: cp ? { x: cp.x, z: cp.z } : null, seaward, coastUnits: units.map((u) => u.id), forestEdge: ec ? { x: ec.x, z: ec.z, ox: eo.x, oz: eo.z } : null, edgeUnits: edgeUnits.map((u) => u.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbveh' (vehicles lane, 2026-12-22)
// Every vehicle side by side for the realism pass (user: "the vehicles ... look too cartoonish"). A quiet sandbox: one of
// each ground vehicle of yours parked in a row on the flattest open ground near your headquarters, all facing the same
// way and holding fire, a rifle squad and an engineer squad at the end of the row for scale, and the aircraft (helicopter,
// Warthog, Fighter Jet, bomber, both drones) up over the row on guard. The client (GameBootstrap.FeedbackShots.cs, group
// 'veh') frames each vehicle close from three sides, the row at battle and operational zoom, and follows each aircraft.
export const FB_VEHICLES = ['tank', 'autonomous_tank', 'exo_infantry', 'mech_infantry', 'sp_artillery', 'missile_battery', 'air_defense',
  'armored_car', 'technical', 'scout_buggy', 'repair_drone_team', 'field_gun'];
export const FB_AIRCRAFT = ['helicopter', 'fighter', 'jet_fighter', 'bomber', 'recon_drone', 'oneway_drone'];
export function stageVehicles(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const stand = (p, type) => game.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
  // the rows: two rows of 7 places 1.15 apart, 1.7 between the rows, across a heading; of the headings and distances
  // round the HQ, the levellest open pair of rows with no forest within a tile of any place (trees hide the close shots)
  const n = FB_VEHICLES.length + 2, per = Math.ceil(n / 2), gap = 1.15, rowGap = 1.7;
  const open = (p) => { for (const ox of [-1, 0, 1]) for (const oz of [-1, 0, 1]) { const t = tileAt(wrapX(p.x + ox), p.z + oz); if (t < 0 || w.terr[t] === T.FOREST) return false; } return true; };
  const rowsAt = (c, d) => { const pts = []; for (let i = 0; i < n; i++) { const o = (i % per - (per - 1) / 2) * gap, back = i < per ? 0 : -rowGap; pts.push({ x: wrapX(c.x - d.z * o + d.x * back), z: c.z + d.x * o + d.z * back }); } return pts; };
  let best = null, bestScore = Infinity;
  for (let a = 0; a < 24; a++) for (const r of [4, 5, 6, 7.5, 9, 11, 13, 15, 18]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = rowsAt(c, d);
    if (!pts.every((p) => dry(p) && stand(p, 'tank'))) continue;
    const e = pts.map((p) => elevAt(p.x, p.z)), score = Math.max(...e) - Math.min(...e) + r * .004 + (pts.every(open) ? 0 : 1);
    if (score < bestScore) { bestScore = score; best = { c, d, pts }; }
  }
  if (!best) { const d = { x: 1, z: 0 }, c = { x: wrapX(home.x + 6), z: home.z }; best = { c, d, pts: rowsAt(c, d) }; }
  // facing out from the base, a little turned, so a three-quarter view of one is a three-quarter view of all
  const yaw = Math.atan2(best.d.x, best.d.z) + .35;
  const veh = [], types = [], scale = [], air = [], airTypes = [];
  const put = (type, p, out, kinds) => { for (const r of [.05, .3, .6, 1]) { const u = game.spawn(me, type, p, r); if (u) { out.push(u); kinds.push(type); return u; } } return null; };
  FB_VEHICLES.forEach((type, i) => put(type, best.pts[i], veh, types));
  ['rifle_squad', 'engineer'].forEach((type, i) => put(type, best.pts[n - 2 + i], scale, []));
  FB_AIRCRAFT.forEach((type, i) => put(type, { x: wrapX(best.c.x - best.d.x * 3.6), z: best.c.z - best.d.z * 3.6 + (i - 2.5) * 1.2 }, air, airTypes));
  for (const u of [...veh, ...scale, ...air]) { u.mode = 'guard'; u.stance = 'holdFire'; u.yaw = yaw; if ('turretYaw' in u) u.turretYaw = yaw; }
  // 2026-12-23: the tank is hurt, so the repair drone team (3.9 from it in the rows) launches its drone and welds it for
  // about a minute (the client's 'veh' group frames the drone at work: veh_repair_drone_*)
  const tank = veh[types.indexOf('tank')];
  if (tank) tank.hp = Math.round(tank.maxHp * .3);
  // bodycam2 (2026-12-23): an enemy tank (hold fire) square off the tank's flank, 5 out on the side away from the rows, so
  // the body cam captures can order the tank to engage it (the turret traverses about 90 degrees and the gun fires)
  let target = null;
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (tank && foe) {
    const sides = [1, -1].map((s) => ({ x: wrapX(tank.x + Math.sin(yaw + s * 1.57) * 5), z: tank.z + Math.cos(yaw + s * 1.57) * 5 }));
    sides.sort((a, b) => Math.hypot(dxBetween(best.c.x, b.x), b.z - best.c.z) - Math.hypot(dxBetween(best.c.x, a.x), a.z - best.c.z));
    for (const p of sides) { if (!dry(p) || !stand(p, 'tank')) continue; target = game.spawn(foe, 'tank', p, .3); if (target) break; }
    if (target) Object.assign(target, { mode: 'guard', stance: 'holdFire', yaw: yaw + Math.PI });
  }
  // and an enemy rifle squad (hold fire) 1.7 in front of your rifle squad, inside its range, for the body cam's weapon-raise
  // frames: men facing infantry kneel and shoot from the shoulder (enemy armour within 6 would put them flat on the ground)
  let rifleTarget = null;
  const ours = scale[0];
  if (ours && foe) {
    for (const k of [1.7, 1.5, 1.9, 1.3]) {
      const p = { x: wrapX(ours.x + Math.sin(yaw) * k), z: ours.z + Math.cos(yaw) * k };
      if (!dry(p) || !stand(p, 'rifle_squad')) continue;
      rifleTarget = game.spawn(foe, 'rifle_squad', p, .05);
      if (rifleTarget) break;
    }
    if (rifleTarget) Object.assign(rifleTarget, { mode: 'guard', stance: 'holdFire', yaw: yaw + Math.PI });
    ours.coverReady = 1e9;   // fights where it stands (no dash into the bushes for cover out of the frames)
  }
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbveh', arena: tileAt(best.c.x, best.c.z), A: veh.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: best.c, row: { x: best.d.x, z: best.d.z }, yaw,
        veh: veh.map((u) => u.id), vehTypes: types, scale: scale.map((u) => u.id), air: air.map((u) => u.id), airTypes, target: target?.id ?? 0, rifleTarget: rifleTarget?.id ?? 0 },
    } },
  };
}

// ------------------------------------------------------------------ 'fbruins' (ruins lane, 2026-12-22)
// The ruin overhaul's reference views (user: "do an overhaul of the ruins so that they are scaled better to the game").
// A quiet sandbox. Up to four neutral ruined cities of different kinds (the Metropolitan Ruins first), a tank and a
// rifle squad of yours parked beside each for scale; on the nearest one the ring parcels remember destroyed facilities
// (site.history, drawn as their burnt-out shells); a point objective (radar, energy...) ruin; and on your own base four
// facilities at the four damage bands (100 / 70 / 45 / 20 %) plus one lost outright (its ruin). The client
// (GameBootstrap.FeedbackShots.cs, group 'ruins') frames each at close, tactical and operational zoom.
export function stageRuins(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.res = { materials: Math.max(me.res?.materials || 0, 6000), energy: Math.max(me.res?.energy || 0, 2500) };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  // ruins pass 3: the home base shows its upgraded perimeter wall (brick town wall with gate piers at level 2)
  if (home.slots) home.defenseLevel = Math.max(home.defenseLevel || 1, 2);
  const land = (s) => !isWater(game.world.terr[s.tile]);
  const neutral = game.sites.filter((s) => s.slots && s.owner < 0 && !s.hq && land(s)).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id);
  const picked = [], kinds = new Set();
  const metro = neutral.find((s) => s.kind === 'metro');
  if (metro) { picked.push(metro); kinds.add('metro'); }
  for (const s of neutral) { if (picked.length >= 4) break; if (!kinds.has(s.kind)) { picked.push(s); kinds.add(s.kind); } }
  const units = [];
  const park = (s) => {
    const dx = dxBetween(s.x, home.x), dz = home.z - s.z, l = Math.hypot(dx, dz) || 1;
    const p = { x: wrapX(s.x + dx / l * 1.15), z: s.z + dz / l * 1.15 };
    for (const [type, side] of [['tank', -.25], ['rifle_squad', .3]]) {
      const q = { x: wrapX(p.x - dz / l * side), z: p.z + dx / l * side };
      const u = game.spawn(me, type, q, .05) || game.spawn(me, type, q, .4) || game.spawn(me, type, q, .9);
      if (u) { u.mode = 'guard'; u.stance = 'holdFire'; units.push(u); }
    }
  };
  for (const s of picked) park(s);
  // the nearest ruined city remembers burnt-out facilities on its ring parcels
  const remembered = picked.find((s) => s.kind !== 'metro') || picked[0];
  if (remembered) {
    const types = ['barracks', 'motor_works', 'power_plant', 'depot', 'airfield', 'advanced_lab'];
    let k = 0;
    for (const p of remembered.parcels || []) if (p.id && k < types.length) (remembered.history ??= {})[p.id] = { type: types[k++], owner: me.id, at: game.time };
  }
  const point = game.sites.filter((s) => !s.slots && s.owner < 0 && land(s)).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
  if (point) park(point);
  // your base: the four damage bands and one facility lost outright
  const damaged = [];
  // the base engineers would patch the damage up before the shots: none are staffed for this staging
  for (const s of game.sites) if (s.owner === me.id && s.slots) { s.engineerHq = s.hq; s.engineerAt = Infinity; }
  // one facility is lost outright (a ruin on its parcel; that slot is then left alone), then the bands fill the other slots
  const first = openSlots(game, home)[0], lost = first === undefined ? null : addFacility(game, me, home, 'barracks', first, { instant: true });
  if (lost?.id) { damaged.push({ id: -1, x: lost.x, z: lost.z, hp: 0 }); game.loseBuilding(lost); }
  for (const [type, f] of [['depot', .45], ['power_plant', .2], ['motor_works', .7]]) {
    const tile = openSlots(game, home).find((t) => t !== first);
    if (tile === undefined) break;
    const b = addFacility(game, me, home, type, tile, { instant: true });
    if (!b?.id) continue;
    b.hp = b.maxHp * f;
    damaged.push({ id: b.id, x: b.x, z: b.z, hp: Math.round(f * 100) });
  }
  game.refreshVisibility();
  const at = (s) => ({ id: s.id, kind: s.kind, x: s.x, z: s.z });
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbruins', arena: home.tile, A: units.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: { x: home.x, z: home.z }, cities: picked.map(at),
        remembered: remembered ? remembered.id : -1, point: point ? at(point) : null, damaged },
    } },
  };
}

// ------------------------------------------------------------------ 'fbrazed' (fb/destroyedbase, 2026-12-23)
/**
 * A destroyed base for the destroyed-base captures (tools/fb-shots.mjs --scenario=razed, group 'razed'): the nearest
 * neutral ring city becomes a Tier II base of the rival with four facilities, and its headquarters is destroyed
 * (actionGame.loseBuilding, as in a match). 'fbrazedold' then puts back what the old rule left (the site's generated
 * city ruin on the HQ tile, no razed record): the before frames. 'fbrazedfix' (sent mid-run by the capture) has you
 * capture the site and stand a new headquarters and a barracks on it: the restored frames.
 */
export function stageRazed(game, key) {
  const me = game.civs[0], rival = game.civs[1] || me;
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  if (key === 'fbrazedfix') {
    const s = game.sites.find((x) => x.id === game.fbRazedSite);
    if (!s) return { error: 'Stage fbrazed first.' };
    s.owner = me.id; s.progress = 0; s.by = -1; s.claimedAt = game.time; s.everEstablished = true;
    addFacility(game, me, s, 'town', s.tile, { instant: true });
    const slot = openSlots(game, s)[0];
    if (slot !== undefined) addFacility(game, me, s, 'barracks', slot, { instant: true });
    s.engineerHq = s.hq; s.engineerAt = Infinity;
    game.refreshTerritory(); game.refreshVisibility();
    return { reply: { t: 'ack', scenario: { name: key, fb: { site: { id: s.id, x: s.x, z: s.z } } } } };
  }
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const land = (s) => !isWater(game.world.terr[s.tile]);
  const s = game.sites.filter((x) => x.slots && x.owner < 0 && !x.hq && x.start === undefined && land(x))
    .sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
  if (!s) return { error: 'No neutral city to stage on.' };
  game.fbRazedSite = s.id;
  s.owner = rival.id; s.claimedAt = game.time; s.everEstablished = true; s.developedAt = game.time;
  s.tier = 2; s.visualTier = 2;
  addFacility(game, rival, s, 'town', s.tile, { instant: true });
  for (const type of ['barracks', 'motor_works', 'power_plant', 'depot']) {
    const slot = openSlots(game, s)[0];
    if (slot !== undefined) addFacility(game, rival, s, type, slot, { instant: true });
  }
  const hq = [...game.buildings.values()].find((b) => b.site === s.id && b.type === 'town');
  if (hq) game.loseBuilding(hq);
  // fixall: the battle that razed it left the compound shelled and strewn with rubble (cleared when it is re-founded)
  let k = 0;
  for (const t of disk(s.tile, 2)) {
    const c = centerOf(t);
    addCrater(game, t, 1 + (k % 2));
    addRubble(game, t, RUBBLE_KIND.concrete, c.x + ((k * 37) % 7 - 3) * .06, c.z + ((k * 53) % 7 - 3) * .06, .3, .45);
    k++;
  }
  if (key === 'fbrazedold' && hq) {
    // the rule before 2026-12-23: the generated city ruin on the HQ tile, nothing to say the base was razed
    const r = game.ruins.get(hq.tile);
    if (r) r.type = s.ruin;
    delete s.razedAt; delete s.razedTier;
  }
  // a tank and a rifle squad of yours on the near side, for scale and sight
  const units = [];
  const dx = dxBetween(s.x, home.x), dz = home.z - s.z, l = Math.hypot(dx, dz) || 1;
  const p = { x: wrapX(s.x + dx / l * 2.4), z: s.z + dz / l * 2.4 };
  for (const [type, side] of [['tank', -.25], ['rifle_squad', .3]]) {
    const q = { x: wrapX(p.x - dz / l * side), z: p.z + dx / l * side };
    const u = game.spawn(me, type, q, .05) || game.spawn(me, type, q, .4) || game.spawn(me, type, q, .9);
    if (u) { u.mode = 'guard'; u.stance = 'holdFire'; units.push(u); }
  }
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: key, arena: s.tile, A: units.map((u) => u.id), B: [],
    fb: { home: { id: home.id, x: home.x, z: home.z }, field: { x: s.x, z: s.z }, site: { id: s.id, x: s.x, z: s.z, kind: s.kind } } } } };
}

// ------------------------------------------------------------------ 'fbridge' (fb/cleanup lane, 2026-12-22)
// Aircraft crossing high ground, for the captures of the client's slow terrain following (UnitRenderer.Flight.cs
// FollowTerrain; user: "planes shouldn't so tightly sit at their height above the ground"). A quiet sandbox: the highest
// mountain, peak or hill hex within 24 of your headquarters is the ridge. A Warthog, a helicopter and a bomber of yours
// fly a two-point patrol 7 either side of it, across it and back, held on hold fire with fuel topped up by a dev task.
// The reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs, group 'ridge') the ridge, the line and the ids.
export function stageRidge(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  let ridge = -1, top = -Infinity;
  for (let t = 0; t < N; t++) {
    if (w.terr[t] !== T.HILLS && w.terr[t] !== T.MOUNTAIN && w.terr[t] !== T.PEAK) continue;
    const d = distance(centerOf(t), home);
    if (d > 24 || d < 4) continue;
    const score = w.elev[t] - d * .004;
    if (score > top) { top = score; ridge = t; }
  }
  if (ridge < 0) return { error: 'No high ground near the base.' };
  const r = centerOf(ridge);
  // the line crosses the ridge square to the bearing from the base (along the base side of it and out the far side)
  const l = Math.hypot(dxBetween(home.x, r.x), r.z - home.z) || 1, dir = { x: dxBetween(home.x, r.x) / l, z: (r.z - home.z) / l };
  const end = (k) => { for (let s = 7; s > 2; s -= .5) { const p = { x: wrapX(r.x + dir.x * s * k), z: r.z + dir.z * s * k }; if (tileAt(p.x, p.z) >= 0) return p; } return { x: r.x, z: r.z }; };
  const from = end(-1), to = end(1);
  const air = [];
  for (const [type, side] of [['fighter', 0], ['helicopter', .8], ['bomber', -.9]]) {
    const p = { x: wrapX(from.x - dir.z * side), z: from.z + dir.x * side };
    const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .6) || game.spawn(me, type, home, 2);
    if (!u) continue;
    Object.assign(u, { grounded: false, altitude: type === 'helicopter' ? 1.6 : 2.6, mode: 'guard', stance: 'holdFire', yaw: Math.atan2(dir.x, dir.z) });
    air.push(u);
  }
  game.command(me.id, { c: 'patrol', units: air.map((u) => u.id), points: [to, from] });
  addDevTask(game, { name: 'fbridge', every: 1, phase: 0, budget: 1, deferrable: false, fn: () => {
    for (const u of air) if (game.units.get(u.id) === u) { u.fuel = ACTION_UNITS[u.type].fuel ?? u.fuel; u.hp = u.maxHp; }
  } });
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbridge', arena: home.tile, A: air.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: { x: r.x, z: r.z }, ridge: { x: r.x, z: r.z }, dir, from, to, ridgeAir: air.map((u) => u.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbart' (artaudit lane, 2026-12-23)
// The art audit's line-up (user: "they don't match the rest of the game"; plan visual area 7, one art direction). A quiet
// sandbox. Your home base at tier 3 with every ring facility (the Advanced Lab on a second base of yours, since a ring holds
// seven), a line of every field structure (barricade to outpost) on open ground beside it, every infantry type in a row
// with a tank at the end for scale, the aircraft over the base on guard, and the nearest neutral settlements and point
// sites (energy, supply, radar, defense, repair). Everything is ordinary gameplay data; nothing changes a rule. The
// client (GameBootstrap.FeedbackShots.cs, group 'art') frames each, plus a road bridge it finds itself.
export const FB_ART_FACILITIES = ['depot', 'power_plant', 'barracks', 'motor_works', 'heavy_weapons', 'airfield', 'missile_silo'];
export const FB_ART_FIELD = ['guard_post', 'bunker', 'turret', 'aa_battery', 'sensor_post', 'repair_point', 'artillery_post'];
export const FB_ART_INFANTRY = ['rifle_squad', 'militia', 'engineer', 'anti_armor', 'mortar_team', 'special_forces', 'exo_infantry'];
export function stageArt(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: Math.max(me.res?.materials || 0, 9000), energy: Math.max(me.res?.energy || 0, 4000) };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  home.tier = Math.max(home.tier || 1, 3);
  const w = game.world;
  const land = (s) => !isWater(w.terr[s.tile]);
  const facilities = [];
  const fac = (site, type) => {
    const have = [...game.buildings.values()].find((b) => b.site === site.id && b.type === type);
    if (have) { facilities.push({ id: have.id, type, x: have.x, z: have.z }); return; }
    const tile = openSlots(game, site)[0];
    if (tile === undefined) return;
    const b = addFacility(game, me, site, type, tile, { instant: true });
    if (b?.id) facilities.push({ id: b.id, type, x: b.x, z: b.z });
  };
  for (const type of FB_ART_FACILITIES) fac(home, type);
  // a second base of yours (the nearest neutral ring site) for the Advanced Lab
  const neutral = game.sites.filter((s) => s.slots && s.owner < 0 && !s.hq && land(s)).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id);
  const second = neutral[0];
  if (second) {
    second.owner = me.id; second.tier = Math.max(second.tier || 1, 2);
    if (!second.hq) addFacility(game, me, second, 'town', second.tile, { instant: true });
    fac(second, 'advanced_lab');
  }
  // open ground beside the base: the field structures in a line, the infantry in a row behind them
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const gap = .95, nF = FB_ART_FIELD.length;
  const lineAt = (c, d, n, back = 0) => { const pts = []; for (let i = 0; i < n; i++) { const o = (i - (n - 1) / 2) * gap; pts.push({ x: wrapX(c.x - d.z * o + d.x * back), z: c.z + d.x * o + d.z * back }); } return pts; };
  let best = null, bestScore = Infinity;
  for (let a = 0; a < 24; a++) for (const r of [4.5, 5.5, 6.5, 8, 9.5, 11]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [...lineAt(c, d, nF), ...lineAt(c, d, FB_ART_INFANTRY.length + 1, -1.4)];
    if (!pts.every((p) => dry(p) && w.owner[tileAt(p.x, p.z)] === me.id)) continue;
    const e = pts.map((p) => elevAt(p.x, p.z)), score = Math.max(...e) - Math.min(...e) + r * .004;
    if (score < bestScore) { bestScore = score; best = { c, d }; }
  }
  if (!best) { const d = { x: 1, z: 0 }; best = { c: { x: wrapX(home.x + 6), z: home.z }, d }; }
  const yaw = Math.atan2(best.d.x, best.d.z);
  const field = [];
  lineAt(best.c, best.d, nF).forEach((p, i) => {
    const type = FB_ART_FIELD[i], def = ACTION_BUILDINGS[type];
    // the line's place, else the nearest clear spot round it
    // (fb/nooutpost: out to 1.6 and 12 bearings: the radar and the Field Repair were refused at every spot of the old 0.8 ring)
    for (const r of [0, .25, .5, .8, 1.2, 1.6]) for (let k = 0; k < (r ? 12 : 1); k++) {
      const q = { x: wrapX(p.x + Math.sin(k * Math.PI / 6) * r), z: p.z + Math.cos(k * Math.PI / 6) * r };
      if (siteRefusal(game, me, def, type, q, yaw, [])) continue;
      const b = addFacility(game, me, null, type, tileAt(q.x, q.z), { instant: true, point: { x: q.x, z: q.z, yaw } });
      if (b?.id) { field.push({ id: b.id, type, x: b.x, z: b.z }); return; }
    }
  });
  const inf = [], infTypes = [], air = [], airTypes = [];
  const put = (type, p, out, kinds) => { for (const r of [.05, .3, .6, 1]) { const u = game.spawn(me, type, p, r); if (u) { out.push(u); kinds.push(type); return u; } } return null; };
  lineAt(best.c, best.d, FB_ART_INFANTRY.length + 1, -1.4).forEach((p, i) => put(i < FB_ART_INFANTRY.length ? FB_ART_INFANTRY[i] : 'tank', p, inf, infTypes));
  FB_AIRCRAFT.forEach((type, i) => put(type, { x: wrapX(home.x - best.d.x * 2.5 + (i - 2.5) * .9), z: home.z - best.d.z * 2.5 }, air, airTypes));
  for (const u of [...inf, ...air]) { u.mode = 'guard'; u.stance = 'holdFire'; u.yaw = yaw + Math.PI; if ('turretYaw' in u) u.turretYaw = u.yaw; }
  // fb/nooutpost (2026-12-24): the Field Repair at work: two damaged vehicles parked in front of it (client: art_fieldrepair_*)
  const fr = field.find((f) => f.type === 'repair_point'), mending = [];
  if (fr) for (const [i, type] of ['tank', 'armored_car'].entries()) {
    // the first standing spot round it, toward the line's front first (it may sit on a slope)
    let u = null;
    for (const r of [.8, 1.1, 1.4]) for (let k = 0; k < 12 && !u; k++) {
      const a = Math.atan2(best.d.x, best.d.z) + (k % 2 ? 1 : -1) * Math.ceil(k / 2) * Math.PI / 6 + i * .9;
      const q = { x: wrapX(fr.x + Math.sin(a) * r), z: fr.z + Math.cos(a) * r };
      if (game.nav.canStand(q.x, q.z, ACTION_UNITS[type])) u = game.spawn(me, type, q, .05);
    }
    if (u) { u.hp = Math.round(u.maxHp * .35); u.mode = 'guard'; u.stance = 'holdFire'; u.yaw = yaw + Math.PI; if ('turretYaw' in u) u.turretYaw = u.yaw; mending.push(u.id); }
  }
  // fb/aitrench (2026-12-24): the AI's defence of a trench line (client: art_aitrench_*). Another side's line of five
  // sections out past your field line, facing your base, its rifle squads posted by the AI's own code (aiTrenches.manDefence,
  // which the AI runs when it defends a base) against three of your squads holding fire, then walked in and on the fire step.
  const them = game.civs.find((c) => c.id !== me.id), aiTrench = { units: [] };
  if (them) {
    const putFor = (civ, p) => { for (const r of [.05, .3, .6]) { const u = game.spawn(civ, 'rifle_squad', p, r); if (u) return u; } return null; };
    // open dry ground out from your base (the field line's bearing first), the line across the bearing, facing your base
    // (the most open of the candidates: archipelago and continent seeds rarely have the whole patch clear)
    let spot = null, d = null, most = 9;
    const a0 = Math.atan2(best.d.z, best.d.x);
    const clear = (p) => dry(p) && game.nav.canStand(p.x, p.z, ACTION_UNITS.rifle_squad) && !game.buildingAtTile(tileAt(p.x, p.z)) && !game.fieldworks.has(tileAt(p.x, p.z));
    for (const r of [7, 8.5, 10, 12, 14]) for (let k = 0; k < 24; k++) {
      const ang = a0 + (k % 2 ? 1 : -1) * Math.ceil(k / 2) * Math.PI / 12, dd = { x: Math.cos(ang), z: Math.sin(ang) };
      const c = { x: wrapX(home.x + dd.x * r), z: home.z + dd.z * r };
      const line = lineAt(c, dd, 5).filter(clear).length;
      const n = line * 2 + lineAt(c, dd, 5, .9).filter(clear).length + lineAt(c, dd, 3, -3).filter(clear).length;
      if (line >= 4 && n > most) { most = n; spot = c; d = dd; }
    }
    const tyaw = d ? Math.atan2(-d.x, -d.z) : 0;
    if (spot) {
      for (const p of lineAt(spot, d, 5)) {
        const t = tileAt(p.x, p.z); if (t < 0 || !clear(p)) continue;
        const c = centerOf(t); game.fieldworks.set(t, { tile: t, x: c.x, z: c.z, owner: them.id, progress: 1, facing: tyaw, hp: 100 });
      }
      const squads = lineAt(spot, d, 5, .9).map((p) => putFor(them, p)).filter(Boolean);
      const foes = lineAt(spot, d, 3, -3).map((p) => putFor(me, p)).filter(Boolean);
      for (const u of foes) { u.mode = 'guard'; u.stance = 'holdFire'; u.yaw = tyaw + Math.PI; }
      const plan = {};
      const site = { x: wrapX(spot.x + d.x * 1.5), z: spot.z + d.z * 1.5 };
      manDefence(game, them, plan, squads, site, foes[0] || { x: wrapX(spot.x - d.x * 3), z: spot.z - d.z * 3 }, foes, moveGroup);
      for (let i = 0; i < 160; i++) game.tick();
      Object.assign(aiTrench, { x: spot.x, z: spot.z, yaw: tyaw, owner: them.id, units: squads.map((u) => u.id), posted: plan.trenchManned || 0 });
    }
  }
  // the nearest neutral settlements (one of each kind) and point sites (one of each kind)
  const at = (s) => ({ id: s.id, kind: s.kind, x: s.x, z: s.z });
  const seen = new Set(), cities = [];
  for (const s of neutral.slice(1)) { if (cities.length >= 4) break; if (!seen.has(s.kind)) { seen.add(s.kind); cities.push(at(s)); } }
  const pseen = new Set(), points = [];
  for (const s of game.sites.filter((s) => !s.slots && land(s)).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id))
    if (!pseen.has(s.kind)) { pseen.add(s.kind); points.push(at(s)); }
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbart', arena: home.tile, A: inf.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: best.c, row: { x: best.d.x, z: best.d.z }, yaw,
        second: second ? at(second) : null, facilities, fieldworks: field, inf: inf.map((u) => u.id), infTypes,
        air: air.map((u) => u.id), airTypes, cities, points, fieldRepair: fr ? { id: fr.id, x: fr.x, z: fr.z } : null, mending,
        aiTrench: aiTrench.units.length ? aiTrench : null },
    } },
  };
}

// ------------------------------------------------------------------ 'fbroads' (artaudit, 2026-12-23)
// A country road network for the road and bridge captures (a fresh sandbox has almost no roads outside the base
// compounds: claim roads come later in a match). Paved roads from your headquarters to the three nearest neutral
// cities (the road planner's own routes, bridges where they cross a river), a dirt lane to the nearest point site, and
// a paved road over the nearest river crossing 4-30 units from home when none of those crossed one. A tank and a rifle
// squad of yours stand by the headquarters for scale. The client frames it (GameBootstrap.FeedbackShots.cs, group 'roads').
// ------------------------------------------------------------------ 'fbbridges' (worldart, 2026-12-23)
// Bridges to judge close up: a paved trunk road across the river nearest your headquarters and four more crossings along
// it, all intact: two timber (dirt road) and two paved (stone or painted steel: the client picks per crossing from its
// deck level, so three paved crossings show both). The client frames each (GameBootstrap.FeedbackShots.cs, 'bridges').
export function stageBridges(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const r = stageRoads(game, home, [[1, 100], [2, 100], [1, 100], [2, 100]]);
  if (!r || r.error) return { error: r?.error || 'no river crossing' };
  const at = (t, type) => { const c = centerOf(t); return { x: c.x, z: c.z, type }; };
  const bridges = [at(r.bridge, 2), ...r.crossings.map((c) => at(c.tile, c.type))];
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbbridges', arena: home.tile, A: [], B: [], fb: { home: { id: home.id, x: home.x, z: home.z }, bridges } } } };
}

export function stageCountryRoads(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world, routes = [];
  const lay = (to, kind) => { const r = connect(game, home.tile, to, kind); if (r.length > 1) routes.push({ to, kind, len: r.length, wet: r.some((t) => w.river[t]) }); };
  const cities = game.sites.filter((s) => s.slots && s !== home && !isWater(w.terr[s.tile])).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id);
  for (const s of cities.slice(0, 3)) lay(s.tile, 2);
  const point = game.sites.filter((s) => !s.slots && !isWater(w.terr[s.tile])).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
  if (point) lay(point.tile, 1);
  if (!routes.some((r) => r.wet)) {
    // the nearest river hex with dry banks: a road from home to the far bank
    let far = -1, best = Infinity;
    for (let t = 0; t < N; t++) {
      if (!w.river[t] || w.lake?.[t] || isWater(w.terr[t])) continue;
      const d = distance(centerOf(t), home);
      if (d < 4 || d > 30 || d >= best) continue;
      const c = centerOf(t), hx = dxBetween(c.x, home.x), hz = home.z - c.z, hl = Math.hypot(hx, hz) || 1;
      let o = -1, od = -Infinity;
      for (let k = 0; k < 6; k++) {
        const n = NB[t * 6 + k]; if (n < 0 || w.river[n] || isWater(w.terr[n]) || w.terr[n] >= T.MOUNTAIN) continue;
        const p = centerOf(n), away = -(dxBetween(c.x, p.x) * hx + (p.z - c.z) * hz) / hl;
        if (away > od) { od = away; o = n; }
      }
      if (o >= 0 && od > .5) { best = d; far = o; }
    }
    if (far >= 0) lay(far, 2);
  }
  const units = [];
  for (const [type, k] of [['tank', 0], ['rifle_squad', 1]]) {
    const p = { x: wrapX(home.x + 3.2 + k * .6), z: home.z + .4 };
    const u = game.spawn(me, type, p, .05) || game.spawn(me, type, p, .4) || game.spawn(me, type, p, 1);
    if (u) { u.mode = 'guard'; u.stance = 'holdFire'; units.push(u); }
  }
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbroads', arena: home.tile, A: units.map((u) => u.id), B: [], fb: { home: { id: home.id, x: home.x, z: home.z }, routes } } } };
}

// ------------------------------------------------------------------ 'fbmev' / 'fbmevoff' (mapevents lane, 2026-12-22)
// The map events (mapEvents.js) staged for captures. A fordable river stretch 6-30 units from your headquarters: a
// column of yours (rifle squads and tanks) ordered across it, and a supply crate's landing point on dry ground beside it
// with two of your squads waiting there; a storm front over the whole scene with two of your helicopters ordered into it.
// 'fbmev' then forces the storm with a short warning (12 s); 'fbmevoff' stages the same scene with no events (the "before"
// frames). (The flood and the supply drop were removed 2026-12-28; the ford and the waiting squads stay as scenery.) The client frames it (GameBootstrap.FeedbackShots.cs, group 'mev').
export function stageMapEvents(game, key) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  // the ford: the nearest narrow river hex without a bridge with walkable banks on both sides
  let ford = -1, best = Infinity;
  for (let t = 0; t < N; t++) {
    if (!w.river[t] || w.flow[t] >= 94 || w.road[t] || w.lake[t] || isWater(w.terr[t])) continue;
    const c = centerOf(t), d = distance(c, home);
    if (d < 6 || d > 30) continue;
    let banks = 0;
    for (let k = 0; k < 6; k++) { const n = NB[t * 6 + k]; if (n >= 0 && !w.river[n] && !isWater(w.terr[n]) && w.terr[n] < T.MOUNTAIN) banks++; }
    if (banks < 2) continue;
    const s = d + w.elev[t] * 8 - banks * .5;
    if (s < best) { best = s; ford = t; }
  }
  if (ford < 0) return { error: 'No ford near the base.' };
  const f = centerOf(ford);
  // across the river: the bank hexes on either side, farthest apart
  const banks = [];
  for (let k = 0; k < 6; k++) { const n = NB[ford * 6 + k]; if (n >= 0 && !w.river[n] && !isWater(w.terr[n]) && w.terr[n] < T.MOUNTAIN) banks.push(centerOf(n)); }
  let A = banks[0], B = banks[banks.length - 1], far = -1;
  for (const a of banks) for (const b of banks) { const d = distance(a, b); if (d > far) { far = d; A = a; B = b; } }
  if (distance(A, home) > distance(B, home)) [A, B] = [B, A];
  const dir = { x: dxBetween(A.x, B.x) / (far || 1), z: (B.z - A.z) / (far || 1) };
  const from = game.nav.nearest({ x: wrapX(f.x - dir.x * 7), z: f.z - dir.z * 7 }, ACTION_UNITS.tank, 2) || A;
  const to = game.nav.nearest({ x: wrapX(f.x + dir.x * 4), z: f.z + dir.z * 4 }, ACTION_UNITS.tank, 2) || B;
  // the drop: dry open ground beside the ford, on the near bank, off the column's line
  const side = { x: -dir.z, z: dir.x };
  const drop = game.nav.nearest({ x: wrapX(f.x - dir.x * 2 + side.x * 3.5), z: f.z - dir.z * 2 + side.z * 3.5 }, ACTION_UNITS.rifle_squad, 2.5) || from;
  const column = [], waiting = [], air = [];
  const put = (type, p, out) => { for (const r of [.05, .4, .8, 1.2]) { const u = game.spawn(me, type, p, r); if (u) { out.push(u); return u; } } return null; };
  for (const type of ['tank', 'rifle_squad', 'tank', 'rifle_squad', 'rifle_squad', 'armored_car']) put(type, from, column);
  for (const type of ['rifle_squad', 'rifle_squad']) put(type, drop, waiting);
  for (const type of ['helicopter', 'helicopter']) put(type, { x: wrapX(home.x + side.x * 2), z: home.z + side.z * 2 }, air);
  for (const u of [...column, ...waiting]) { u.mode = 'guard'; u.stance = 'holdFire'; }
  for (const u of air) Object.assign(u, { grounded: false, altitude: 1.6, mode: 'guard', stance: 'holdFire' });
  const live = key === 'fbmev';
  // the column sets off once the warnings are out (the flood rises in front of it and it turns for another way)
  game.command(me.id, { c: 'move', units: column.map((u) => u.id), x: to.x, z: to.z });
  game.command(me.id, { c: 'patrol', units: air.map((u) => u.id), points: [f, { x: wrapX(f.x + side.x * 6), z: f.z + side.z * 6 }] });
  if (live) {
    forceMapEvent(game, MEV_KIND.STORM, { at: { x: f.x, z: f.z }, radius: 16, warn: 12, live: 240, whole: false });
  }
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: key, arena: ford, A: column.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: f, ford: f, drop, from, to, dir, live, column: column.map((u) => u.id), air: air.map((u) => u.id) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbturret' / 'fbturretoff' (mapevents lane, 2026-12-23)
// The turret choice pass (user: "Improve the turret choice and upgrade experience. There are sandbag placements that never
// become turrets but are clickable, which is confusing"). Your headquarters at Tier II with its perimeter built. In
// 'fbturret' defence slots 1 and 3 hold turrets (fb/turrets 2026-12-26: perimeterTurret { site, slot }): slot 1 on the
// anti-vehicle path at level II, slot 3 still choosing its path; turret 5 is the flamethrower III and turret 6 anti-air I,
// with two hostile squads just outside turret 5 (the flame frames). 'fbturretoff' is the same base without them. The client
// (GameBootstrap.FeedbackShots.cs, group 'turret') frames the base and each turret, and opens the wheel on an empty slot.
const slotSpot = (site, slot) => { const p = site.defSlots?.p?.[slot - 1]; return p ? { id: 0, x: p[0], z: p[1], type: 'slot', slot, site: site.id } : null; };
export function stageTurrets(game, key) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2);
  me.res = { materials: 9000, energy: 9000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  home.tier = Math.max(home.tier || 1, 2);
  const hq = game.buildings.get(home.hq);
  if (hq) hq.project = null;
  fortifyBase(game, me, home);
  if (hq) hq.project = null;
  const finish = (b) => { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; };
  const pieces = () => [...game.buildings.values()].filter((b) => b.site === home.id && b.owner === me.id && b.perimeterSlot);
  for (const b of pieces()) finish(b);
  const at = (slot) => pieces().find((b) => b.perimeterSlot === slot);
  // fb/turrets: slots 1 and 3 hold turrets built on their empty defence slots; 2 and 4 stay empty (their blue outlines)
  const flames = key === 'fbflames';   // fb/flames: the flamethrower at levels I, II and III (slots 1, 3, 5), each with riflemen in reach
  if (key === 'fbturret' || flames) for (const slot of [1, 3]) { const r = slotTurret(game, me, home.id, slot); if (r.id) finish(game.buildings.get(r.id)); }
  const path = (slot, p, level) => { const b = at(slot); if (b?.type !== 'city_turret') return; b.path = p; if (level > 1) setLevel(b, level); };
  if (flames) { path(1, 'ai', 1); path(3, 'ai', 2); } else path(1, 'av', 2);
  path(5, 'ai', 3); path(6, 'aa', 1);
  // fb/turrets: hostile riflemen walking at the flamethrower turret (slot 5), inside its flame reach, so it fires at once
  const foe = game.civs.find((c) => c.id !== me.id && !c.eliminated);
  const flamer = at(5), hostile = [];
  for (const fl of flames ? [at(1), at(3), flamer] : [flamer]) {
    if (!(key === 'fbturret' || flames) || !foe || !fl) continue;
    const ox = fl.x - home.x, oz = fl.z - home.z, ol = Math.hypot(ox, oz) || 1;
    for (const [along, side] of [[1.7, -.5], [2, .5]]) {
      const p = { x: wrapX(fl.x + ox / ol * along - oz / ol * side), z: fl.z + oz / ol * along + ox / ol * side };
      const u = game.spawn(foe, 'rifle_squad', p, .3) || game.spawn(foe, 'rifle_squad', p, .8);
      if (u) { u.mode = 'guard'; hostile.push(u.id); if (flames) { u.maxHp *= 40; u.hp = u.maxHp; u.stance = 'holdFire'; } }   // fbflames: they last the run
    }
  }
  game.territoryDirty = true;
  game.refreshVisibility();
  const spot = (b) => b ? { id: b.id, x: b.x, z: b.z, type: b.type, slot: b.perimeterSlot } : null;
  return {
    reply: { t: 'ack', scenario: {
      name: key, arena: home.tile, A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: { x: home.x, z: home.z },
        bag: spot(at(2)) || slotSpot(home, 2), conv: spot(at(1)), open: spot(at(3)), ai3: spot(at(5)), aa1: spot(at(6)), empty4: slotSpot(home, 4), hostile,
        ...(flames ? { ai1: spot(at(1)), ai2: spot(at(3)) } : {}) },
    } },
  };
}

// ------------------------------------------------------------------ 'fbflames' (fb/flames, 2026-12-26)
// Every fire in one place for the flame captures (user: "fix the flames all around to look even better"; tools/fb-shots.mjs
// --scenario=flames, client group 'flames'). The 'fbturret' base with the flamethrower at levels I, II and III (slots 1, 3, 5),
// each burning two made-to-last hostile rifle squads that hold fire; two of your rifle squads with Flamethrowers III burning a
// made-to-last enemy pair off the far side of the base; two of your facilities burning (one at the damage band); three
// burning tank wrecks by the troopers; and the nearest forest set alight. Ordinary gameplay data, sandbox only.
// 'fbfirelate' (fb/firelook, 2026-12-30; client group 'firelate'): the same staging with the forest fires lit only SE_FB_FIRELATE seconds
// into the match (default 430), so the client can film a front that has run for three minutes in a match over ten minutes old.
export function stageFlames(game, key = 'fbflames') {
  const staged = stageTurrets(game, 'fbflames');
  if (staged.error) return staged;
  const me = game.civs[0], foe = game.civs.find((c) => c.id !== me.id && !c.eliminated);
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  const fb = staged.reply.scenario.fb, w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && !game.buildingAtTile?.(t); };
  // the troopers' field: dry open ground 5.5 out on the side away from the slot-5 flamer
  const ai3 = fb.ai3 || { x: home.x + 1, z: home.z };
  let base = Math.atan2(home.z - ai3.z, dxBetween(ai3.x, home.x)), field = null, dir = null;
  for (let tries = 0; tries < 12 && !field; tries++) {
    const a = base + (tries >> 1) * .45 * (tries & 1 ? -1 : 1), d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * 5.5), z: home.z + d.z * 5.5 }, q = { x: wrapX(p.x + d.x * 2), z: p.z + d.z * 2 };
    if (dry(p) && dry(q)) { field = p; dir = d; }
  }
  if (!field) { dir = { x: Math.cos(base), z: Math.sin(base) }; field = { x: wrapX(home.x + dir.x * 5.5), z: home.z + dir.z * 5.5 }; }
  const at = (along, side = 0) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  const place = (civ, type, p) => { for (const r of [.05, .25, .5, .8]) { const u = game.spawn(civ, type, p, r); if (u) return u; } return null; };
  const troopers = [], targets = [];
  const rifle = ACTION_UNITS.rifle_squad, flameLine = rifle.upgrade?.kit & KIT.flame ? 0 : -1;   // fb/upgrade1: its one upgrade
  for (let i = 0; i < 2; i++) {
    const t = foe && place(foe, 'rifle_squad', at(1.5, (i - .5) * 1.3));
    if (t) { t.maxHp *= 40; t.hp = t.maxHp; t.mode = 'guard'; t.stance = 'holdFire'; targets.push(t); }
    const u = place(me, 'rifle_squad', at(0, (i - .5) * 1.3));
    if (u && flameLine >= 0) setMods(u, upgradeMods(rifle));
    if (u) troopers.push(u);
  }
  for (const [k, u] of troopers.entries()) { u.mode = 'guard'; u.attack = targets[k % Math.max(1, targets.length)]?.id ?? null; u.coverReady = 1e9; }
  // fb/firelook (2026-12-29): a third flame squad burning an ordinary enemy squad to death (not made to last: its men die
  // burning, one by one, over the run; the client's 'flames' group films the burning deaths)
  const victims = [], burners = [];
  {
    const v = foe && place(foe, 'rifle_squad', at(1.4, 3.6));
    if (v) { v.maxHp *= 4; v.hp = v.maxHp; v.mode = 'guard'; v.stance = 'holdFire'; victims.push(v); }
    const u = place(me, 'rifle_squad', at(0, 3.6));
    if (u && flameLine >= 0) setMods(u, upgradeMods(rifle));
    if (u) { u.mode = 'guard'; u.attack = v?.id ?? null; u.coverReady = 1e9; burners.push(u); }
  }
  // burning wrecks beside the troopers (made to burn the whole run)
  const wrecks = [];
  for (const [along, side] of [[.4, 2.2], [1.1, 2.6], [.2, -2.4]]) {
    const p = at(along, side), t = tileAt(p.x, p.z);
    if (t < 0 || isWater(w.terr[t])) continue;
    addWreck(game, t, 'tank', foe?.id ?? 1, { x: p.x, z: p.z, yaw: wrecks.length * 1.9 });
    const list = game.wrecks?.get(t), wr = list?.[list.length - 1];
    if (wr) { wr.burn = 1e5; wrecks.push({ x: p.x, z: p.z }); }
  }
  // two of your facilities on fire (one also at the damage band, so its breaches burn); the staged base has none, so build two
  for (const type of ['barracks', 'depot']) {
    const tile = openSlots(game, home)[0];
    if (tile !== undefined) addFacility(game, me, home, type, tile, { instant: true });
  }
  const burning = [];
  for (const b of game.buildings.values()) {
    if (burning.length >= 2) break;
    if (b.site !== home.id || b.owner !== me.id || !b.done || b.perimeterSlot || b.wr !== undefined || b.id === home.hq) continue;
    b.fire = 1e5;
    if (!burning.length) b.hp = Math.round(b.maxHp * .3);
    burning.push({ id: b.id, x: b.x, z: b.z });
  }
  // the nearest stand of forest, alight over a few hexes
  let fire = -1, best = Infinity;
  for (let t = 0; t < N; t++) {
    if (fuelOf(game, t) <= 0) continue;
    const d = distance(centerOf(t), home);
    if (d > 3 && d < best) { best = d; fire = t; }
  }
  const lit = [], late = key === 'fbfirelate' ? Math.max(0, +(process.env.SE_FB_FIRELATE ?? 430) || 0) : -1;
  if (fire >= 0 && late < 0) {
    const queue = [fire], seen = new Set(queue);
    while (queue.length && lit.length < 8) {
      const t = queue.shift();
      if (igniteTile(game, t)) lit.push(t);
      for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0 && !seen.has(n) && fuelOf(game, n) > 0) { seen.add(n); queue.push(n); } }
    }
  }
  // fb/firelook (2026-12-29): a second forest fire, lit at one hex in the deepest stand within reach, so it spreads as a
  // front through unburnt forest (the first, eight hexes by the base, is penned in by a river)
  let fire2 = -1, deep = 0;
  for (let t = 0; t < N; t++) {
    if (fuelOf(game, t) <= 0) continue;
    const d = distance(centerOf(t), home);
    if (d < 7 || d > 16) continue;
    let k = 0;
    for (const n of disk(t, 3)) if (fuelOf(game, n) > 0) k++;
    if (k > deep) { deep = k; fire2 = t; }
  }
  const light2 = () => { igniteTile(game, fire2); for (let d = 0; d < 2; d++) { const n = NB[fire2 * 6 + d]; if (n >= 0 && fuelOf(game, n) > 0) igniteTile(game, n); } };
  if (fire2 >= 0 && late < 0) light2();
  // late: lit then, and again in the deepest stand left within 10 units whenever fewer than eight hexes burn (the proof takes minutes)
  if (fire2 >= 0 && late >= 0) {
    let litAt = -1;
    addDevTask(game, { name: 'fbfirelate', every: 1, phase: 0, budget: 4, deferrable: false, fn: () => {
      if (game.time < late || (litAt >= 0 && (game.time - litAt < 25 || game.wildfire.burn.size >= 8))) return;
      if (litAt < 0) light2();
      else {
        let at = -1, most = 6;
        for (const t of disk(fire2, 6)) { if (fuelOf(game, t) <= 0 || game.wildfire.burn.has(t)) continue; let k = 0; for (const n of disk(t, 2)) if (fuelOf(game, n) > 0) k++; if (k > most) { most = k; at = t; } }
        if (at >= 0) igniteTile(game, at);
      }
      litAt = game.time;
    } });
  }
  game.world.touch?.(home.tile);
  game.refreshVisibility();
  Object.assign(fb, { victims: victims.map((u) => u.id), burners: burners.map((u) => u.id), troopers: troopers.map((u) => u.id), targets: targets.map((u) => u.id), wrecks, burning, fire: fire >= 0 ? centerOf(fire) : null, lit: lit.length, flameField: field, fire2: fire2 >= 0 ? centerOf(fire2) : null, fireLate: late });
  staged.reply.scenario.name = key;
  return staged;
}

// ------------------------------------------------------------------ 'fbconstruct' (fb/construct, 2026-12-26)
// Buildings going up, for the construction captures (user: "work on the construction graphics and visuals"). Your
// headquarters at Tier III with base facilities under construction at fixed progress (10, 35, 60 and 85 %), one finished
// facility in the middle of a level upgrade, one finished beside them for comparison, and one facility a few percent short
// of done that completes about 40 s after staging (the finishing moment). Out on the field line: a turret, a bunker, an
// AA battery and a guard post under construction. Progress is held still by a very long build time (the ordinary
// construction step keeps running; no engineers are near, so field structures stand still too). The client
// (GameBootstrap.FeedbackShots.cs, group 'construct') frames each at combat and tactical zoom and the base at operational zoom.
export function stageConstruct(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 9000, energy: 9000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  home.tier = Math.max(home.tier || 1, 3);
  const hold = (b, p, seconds) => {
    b.done = false; b.state = 'construction'; b.progress = p;
    // the remaining work takes `seconds` at the base rate (1); otherwise practically forever
    b.buildTime = seconds ? seconds / Math.max(1e-3, 1 - p) : 1e9;
    b.hp = b.maxHp * (.34 + .66 * p);
  };
  const sites = [];
  const plan = [['depot', .10], ['power_plant', .35], ['barracks', .60], ['motor_works', .85], ['heavy_weapons', 1], ['airfield', .97, 40], ['missile_silo', 1]];
  for (const [type, p, seconds] of plan) {
    let b = [...game.buildings.values()].find((x) => x.site === home.id && x.type === type);
    if (!b) {
      const tile = openSlots(game, home)[0];
      if (tile === undefined) continue;
      b = addFacility(game, me, home, type, tile, { instant: true });
    }
    if (!b?.id) continue;
    if (p < 1) hold(b, p, seconds);
    sites.push({ id: b.id, type, x: b.x, z: b.z, yaw: b.yaw || 0, progress: Math.round(p * 100), finisher: !!seconds });
  }
  // a finished facility in the middle of a level upgrade (the scaffold at its second quarter)
  const upg = sites.find((s) => s.type === 'heavy_weapons');
  if (upg) { const b = game.buildings.get(upg.id); b.project = { kind: 'level', level: 2, left: 6e8, total: 1e9 }; upg.upgrading = true; }
  // the field line: defences under construction on open ground beside the base
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  // fixall: a turret at 87 % (its gun lowered on by crane, 80-94 %)
  const fieldPlan = [['turret', .45], ['bunker', .70], ['aa_battery', .20], ['guard_post', .90], ['turret', .87], ['turret', 1]];
  const gap = 1.0, nF = fieldPlan.length;
  const lineAt = (c, d, n) => { const pts = []; for (let i = 0; i < n; i++) { const o = (i - (n - 1) / 2) * gap; pts.push({ x: wrapX(c.x - d.z * o), z: c.z + d.x * o }); } return pts; };
  let best = null, bestScore = Infinity;
  for (let a = 0; a < 24; a++) for (const r of [4.5, 5.5, 6.5, 8, 9.5]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = lineAt(c, d, nF);
    if (!pts.every((p) => dry(p) && w.owner[tileAt(p.x, p.z)] === me.id)) continue;
    const e = pts.map((p) => elevAt(p.x, p.z)), score = Math.max(...e) - Math.min(...e) + r * .004;
    if (score < bestScore) { bestScore = score; best = { c, d }; }
  }
  if (!best) best = { c: { x: wrapX(home.x + 6), z: home.z }, d: { x: 1, z: 0 } };
  const yaw = Math.atan2(best.d.x, best.d.z);
  const field = [];
  lineAt(best.c, best.d, nF).forEach((p, i) => {
    const [type, prog] = fieldPlan[i], def = ACTION_BUILDINGS[type];
    for (const r of [0, .25, .5, .8, 1.2]) for (let k = 0; k < (r ? 12 : 1); k++) {
      const q = { x: wrapX(p.x + Math.sin(k * Math.PI / 6) * r), z: p.z + Math.cos(k * Math.PI / 6) * r };
      if (siteRefusal(game, me, def, type, q, yaw, [])) continue;
      const b = addFacility(game, me, null, type, tileAt(q.x, q.z), { instant: true, point: { x: q.x, z: q.z, yaw } });
      if (!b?.id) continue;
      if (prog < 1) hold(b, prog);
      field.push({ id: b.id, type, x: b.x, z: b.z, yaw, progress: Math.round(prog * 100) });
      return;
    }
  });
  // fixall: perimeter turrets going up on the base's defence slots (the round drum in its formwork at 55 %, its gun craned on at 86 %)
  for (const [slot, prog] of [[5, .55], [6, .86]]) {
    const r = slotTurret(game, me, home.id, slot), b = r?.id && game.buildings.get(r.id);
    if (!b) continue;
    hold(b, prog);
    field.push({ id: b.id, type: 'city_turret', x: b.x, z: b.z, yaw: b.yaw || 0, progress: Math.round(prog * 100) });
  }
  game.territoryDirty = true;
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbconstruct', arena: home.tile, A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: best.c, row: { x: best.d.x, z: best.d.z }, yaw, sites, defences: field },
    } },
  };
}
