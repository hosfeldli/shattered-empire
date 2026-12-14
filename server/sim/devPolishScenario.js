// Polish capture scenario (sandbox only, dev staging, polish-2 agent 2026-12-13). Stages the moments the 0.8.1 visual
// checks need, deterministically, so they can be captured on demand instead of waited for in the showcase battle:
//   barrage  - four of your rifle squads (two on a slope, two on flat ground beside it) under an enemy SP-gun battery
//   pinned   - one of your squads pinned on a hillside by enemy riflemen above it (crawl, casualties on the slope)
//   crest    - one of your squads pinned just behind a crest (its reverse slope), enemy riflemen beyond (side-on view)
//   defences - a line of your defences (MG tower, AT gun, AA battery, bunker, perimeter turret, artillery behind) with an
//              enemy combined-arms assault (infantry, tanks, armoured cars, helicopters, fighters) walking into it
//   trench   - a finished trench line held by three of your squads, shelled by an enemy SP-gun battery
// Keys: 'polish' stages all five (each at least 18 map units from the others, out of each other's gun range);
// 'polish_<station>' stages one. Every unit, building and trench is ordinary gameplay data and every shot comes from the
// ordinary combat code; nothing here changes a rule. Your squads hold fire (the enemy must stay alive to keep firing);
// the enemy spotters (scout buggies, holding fire) give the guns their targets. The reply's `polish` map gives each
// station's focus point, the facing toward the enemy and the unit ids, for the client's Showcase.Stage / Go helpers.
import { isWater, N } from './constants.js';
import { NB } from './hex.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, LIGHT_GROUND, tileAt, wrapX } from './actionNavigation.js';
import { moveGroup } from './actionOrders.js';
import { addFacility, trenchLine } from './actionBases.js';
import { suppress } from './actionUpgrades.js';

export const POLISH_STATIONS = ['barrage', 'pinned', 'crest', 'defences', 'trench'];
const staged = new WeakMap();   // game -> { buildings: Set<id>, trenches: Set<tile> } (dev only; never on the game object)

const at = (p, dir, along, side = 0) => ({ x: wrapX(p.x + dir.x * along - dir.z * side), z: p.z + dir.z * along + dir.x * side });
const DIRS = Array.from({ length: 8 }, (_, i) => ({ x: Math.sin(i * Math.PI / 4), z: Math.cos(i * Math.PI / 4) }));

export function stagePolish(game, key) {
  const which = key === 'polish' ? POLISH_STATIONS : POLISH_STATIONS.filter((s) => key === 'polish_' + s);
  if (!which.length) return { error: 'Unknown polish station: ' + POLISH_STATIONS.map((s) => 'polish_' + s).join(', ') };
  // clear the previous staging: every unit (as the other scenarios do), and the buildings and trenches polish added
  const prev = staged.get(game);
  if (prev) {
    for (const id of prev.buildings) { const b = game.buildings.get(id); if (b) game.removeBuilding(b); }
    for (const t of prev.trenches) game.fieldworks.delete(t);
    if (prev.trenches.size) { game.fwVer++; game.territoryDirty = true; }
  }
  const mine = { buildings: new Set(), trenches: new Set() };
  staged.set(game, mine);
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  const me = game.civs[0], foe = game.civs[1];
  me.age = Math.max(me.age, 2);
  me.res = { materials: Math.max(me.res?.materials || 0, 4000), energy: Math.max(me.res?.energy || 0, 1500) };

  const w = game.world, nav = game.nav;
  const centre = game.sites.find((s) => s.kind === 'metro') || game.sites.find((s) => s.owner < 0) || centerOf(N >> 1);
  const elevAt = (p) => { const t = tileAt(p.x, p.z); return t >= 0 ? w.elev[t] : -1; };
  const dry = (t) => t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t];
  const clear = (p, def = LIGHT_GROUND) => {
    const t = tileAt(p.x, p.z);
    return dry(t) && !game.fieldworks.has(t) && nav.canStand(p.x, p.z, def) &&
      !game.sites.some((s) => distance(s, p) < (s.radius || 1) + 1.6) && !game.obstaclesAtTile(t).some((b) => distance(b, p) < b.radius + .5);
  };
  const land = [];
  for (let t = 0; t < N; t++) if (dry(t)) land.push(t);
  land.sort((a, b) => distance(centerOf(a), centre) - distance(centerOf(b), centre) || a - b);
  const anchors = [];
  const free = (p) => anchors.every((q) => distance(p, q) >= 18);

  // each station: find(t) -> a plan { focus, dir } or null; place(plan) -> unit ids
  const unit = (civ, type, p, out) => {
    const u = game.spawn(civ, type, p, .02) || game.spawn(civ, type, p, .3);
    if (u) out.push(u.id);
    return u;
  };
  const face = (ids, dir, sign = 1) => { for (const id of ids) { const u = game.units.get(id); if (u) u.yaw = Math.atan2(dir.x * sign, dir.z * sign); } };
  const holdFire = (ids) => { for (const id of ids) { const u = game.units.get(id); if (u) u.stance = 'holdFire'; } };
  const spotter = (focus, dir, dist, out) => { const s = unit(foe, 'scout_buggy', at(focus, dir, dist, 1.4), out); if (s) s.stance = 'holdFire'; return s; };
  const battery = (focus, dir, targets, out, n = 1, dist = 6.4) => {
    const guns = [];
    for (let i = 0; i < n; i++) { const g = unit(foe, 'sp_artillery', at(focus, dir, dist, (i - (n - 1) / 2) * 1.1), out); if (g) guns.push(g); }
    guns.forEach((g, i) => { g.mode = 'guard'; g.attack = targets[i % targets.length] ?? null; });
    face(guns.map((g) => g.id), dir, -1);
    return guns;
  };

  const STATIONS = {
    barrage: {
      find(t) {
        if (nav.gradientOf(t) < .3 || nav.gradientOf(t) > .75) return null;
        const slope = centerOf(t);
        for (const d of DIRS) {
          const flat = at(slope, d, 2.2), ft = tileAt(flat.x, flat.z);
          if (ft < 0 || nav.gradientOf(ft) > .14 || !clear(flat) || !clear(slope)) continue;
          // the battery and spotter stand off to the side of the pair (perpendicular to slope->flat)
          const mid = at(slope, d, 1.1);
          for (const e of [{ x: -d.z, z: d.x }, { x: d.z, z: -d.x }])
            if ([6.4, 4.6].every((r) => clear(at(mid, e, r), ACTION_UNITS.sp_artillery)) && clear(at(mid, e, 4.6, 1.4), ACTION_UNITS.scout_buggy))
              return { focus: mid, dir: e, slope, flat, across: d };
        }
        return null;
      },
      place(p) {
        const A = [], B = [];
        // two squads on the slope, two on the flat, 1.3 apart: a shell among one squad should dive only that one
        for (const [q, side] of [[p.slope, -.65], [p.slope, .65], [p.flat, -.65], [p.flat, .65]]) unit(me, 'rifle_squad', at(q, p.dir, 0, side * 2), A);
        holdFire(A); face(A, p.dir);
        battery(p.focus, p.dir, A, B);
        spotter(p.focus, p.dir, 4.6, B);
        return { A, B };
      },
    },
    pinned: {
      find(t) {
        const g = nav.gradientOf(t), p = centerOf(t);
        if (g < .35 || g > .8 || !clear(p)) return null;
        // the enemy upslope, 2.5 away (a hillside: the squad lies along the slope, facing up it)
        for (const d of DIRS) {
          const up = at(p, d, 2.5);
          if (elevAt(up) > elevAt(p) && clear(up) && clear(at(up, d, 0, 1.1)) && clear(at(p, d, -2.5))) return { focus: p, dir: d };
        }
        return null;
      },
      place(p) {
        const A = [], B = [];
        const u = unit(me, 'rifle_squad', p.focus, A);
        holdFire(A); face(A, p.dir);
        for (const side of [-.55, .55]) unit(foe, 'rifle_squad', at(p.focus, p.dir, 2.5, side * 2), B);
        face(B, p.dir, -1);
        if (u) suppress(u, game.time, 100);   // pinned from the first tick
        return { A, B, crawlTo: at(p.focus, p.dir, -2.2) };   // a move order back down the slope: crawl or rise and rush
      },
    },
    crest: {
      find(t) {
        const c = centerOf(t);
        if (!clear(c)) return null;
        for (let d = 0; d < 3; d++) {   // a ridge: lower on both sides along one axis
          const a = NB[t * 6 + d], b = NB[t * 6 + d + 3];
          if (!dry(a) || !dry(b) || w.elev[t] - w.elev[a] < .06 || w.elev[t] - w.elev[b] < .06) continue;
          const pa = centerOf(a), l = distance(pa, c) || 1, dir = { x: dxBetween(c.x, pa.x) / l, z: (pa.z - c.z) / l };   // toward the enemy side
          const behind = at(c, dir, -.75), foeAt = at(c, dir, 2.2);
          if (clear(behind) && clear(foeAt) && clear(at(foeAt, dir, 0, 1.1)) && clear(at(c, dir, 4.2))) return { focus: behind, dir, crest: c };
        }
        return null;
      },
      place(p) {
        const A = [], B = [];
        const u = unit(me, 'rifle_squad', p.focus, A);
        holdFire(A); face(A, p.dir);
        if (u) suppress(u, game.time, 100);
        for (const side of [-.55, .55]) unit(foe, 'rifle_squad', at(p.crest, p.dir, 2.2, side * 2), B);
        const mortar = unit(foe, 'mortar_team', at(p.crest, p.dir, 4.2), B);   // indirect fire over the crest keeps them down
        if (mortar && u) mortar.attack = u.id;
        face(B, p.dir, -1);
        return { A, B };
      },
    },
    defences: {
      find(t) {
        const c = centerOf(t);
        if (nav.gradientOf(t) > .25 || !clear(c, { move: 'tracked', radius: .5 })) return null;
        for (const d of DIRS) {
          const slots = [-2.75, -1.65, -.55, .55, 1.65, 2.75].map((s) => at(c, d, 0, s));
          if (!slots.every((q) => clear(q, { move: 'tracked', radius: .4 })) || !clear(at(c, d, -1.6), { move: 'tracked', radius: .45 })) continue;
          if (![4, 7, 10].every((r) => clear(at(c, d, r), ACTION_UNITS.tank))) continue;
          return { focus: c, dir: d, slots };
        }
        return null;
      },
      place(p) {
        const A = [], B = [], yaw = Math.atan2(p.dir.x, p.dir.z);
        const types = ['guard_post', 'turret', 'aa_battery', 'bunker', 'turret', 'city_turret'];
        p.slots.forEach((q, i) => {
          const b = addFacility(game, me, null, types[i], tileAt(q.x, q.z), { instant: true, point: { ...q, yaw } });
          mine.buildings.add(b.id); A.push(b.id);
        });
        const art = at(p.focus, p.dir, -1.6), b = addFacility(game, me, null, 'artillery_post', tileAt(art.x, art.z), { instant: true, point: { ...art, yaw } });
        mine.buildings.add(b.id); A.push(b.id);
        game.territoryDirty = true;
        // the assault: infantry in front, armour behind, aircraft overhead; attack-move through the line
        const ground = [], air = [];
        [['rifle_squad', 9, -1.2], ['rifle_squad', 9, 0], ['rifle_squad', 9, 1.2], ['anti_armor', 9.6, .6],
          ['tank', 10.4, -.9], ['tank', 10.4, .9], ['armored_car', 11.2, 0], ['mech_infantry', 11.2, 1.6]]
          .forEach(([type, r, s]) => { const u = unit(foe, type, at(p.focus, p.dir, r, s), B); if (u) ground.push(u); });
        [['helicopter', 12, -1], ['helicopter', 12, 1], ['fighter', 14, 0], ['fighter', 14, 1.5]]
          .forEach(([type, r, s]) => { const u = unit(foe, type, at(p.focus, p.dir, r, s), B); if (u) air.push(u); });
        face(B, p.dir, -1);
        const target = at(p.focus, p.dir, -2.5);
        if (ground.length) moveGroup(game, ground, target, { mode: 'assault' });
        if (air.length) moveGroup(game, air, target, { mode: 'assault' });
        return { A, B };
      },
    },
    trench: {
      find(t) {
        const c = centerOf(t);
        if (nav.gradientOf(t) > .2 || !clear(c)) return null;
        for (const d of DIRS) {
          const ends = [at(c, d, 0, -1.8), at(c, d, 0, 1.8)];
          if (!ends.every((q) => clear(q)) || !clear(at(c, d, 0, -.9)) || !clear(at(c, d, 0, .9))) continue;
          if (![6.4, 4.6].every((r) => clear(at(c, d, r), ACTION_UNITS.sp_artillery)) || !clear(at(c, d, 4.6, 1.4), ACTION_UNITS.scout_buggy)) continue;
          return { focus: c, dir: d, ends };
        }
        return null;
      },
      place(p) {
        const A = [], B = [];
        const before = new Set(game.fieldworks.keys());
        const res = trenchLine(game, me, p.ends, false, false, { anywhere: true });
        if (res.error) return { A, B, error: res.error };
        for (const [t, f] of game.fieldworks) if (!before.has(t)) { f.progress = 1; f.state = 'built'; mine.trenches.add(t); }
        game.fwVer++; game.territoryDirty = true;
        const nodes = [...mine.trenches].map((t) => game.fieldworks.get(t)).filter(Boolean)
          .sort((a, b) => distance(a, p.focus) - distance(b, p.focus)).slice(0, 3);
        for (const n of nodes) unit(me, 'rifle_squad', n, A);
        holdFire(A); face(A, p.dir);
        // seat them: an idle squad by a trench steps into it (actionCombat seekTrench); a guard move makes it explicit
        for (const id of A) { const u = game.units.get(id), n = nodes[A.indexOf(id)]; if (u && n) moveGroup(game, [u], n, { mode: 'guard' }); }
        battery(p.focus, p.dir, A, B);
        spotter(p.focus, p.dir, 4.6, B);
        return { A, B };
      },
    },
  };

  const out = {}, allA = [], allB = [];
  for (const name of which) {
    const st = STATIONS[name];
    let plan = null;
    for (const t of land) { const c = centerOf(t); if (!free(c)) continue; plan = st.find(t); if (plan) break; }
    if (!plan) { out[name] = { error: 'no ground for this station' }; continue; }
    anchors.push(plan.focus);
    const placed = st.place(plan);
    allA.push(...placed.A); allB.push(...placed.B);
    const r3 = (v) => Math.round(v * 1000) / 1000;
    out[name] = { x: r3(plan.focus.x), z: r3(plan.focus.z), tile: tileAt(plan.focus.x, plan.focus.z),
      // dir: the unit vector toward the enemy (map space); the client turns it into a camera yaw (Showcase.Go)
      dx: r3(plan.dir.x), dz: r3(plan.dir.z), A: placed.A, B: placed.B,
      ...(placed.crawlTo && { crawlTo: { x: r3(placed.crawlTo.x), z: r3(placed.crawlTo.z) } }), ...(placed.error && { error: placed.error }) };
  }
  game.refreshVisibility();
  const first = which.map((n) => out[n]).find((s) => s && s.tile >= 0);
  // A is left empty on purpose: the client's StageBattle fortifies and advances the A list (the showcase's attack),
  // which would move the polish squads off their marks. The unit ids are in polish.<station>.A / B.
  return { reply: { t: 'ack', scenario: { name: key, arena: first ? first.tile : tileAt(centre.x, centre.z), A: [], B: [], polish: out, mine: allA, theirs: allB } } };
}
