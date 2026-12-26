// fb/rubble (2026-12-25): the destruction captures (tools/fb-shots.mjs --scenario=rubble / rubbleold; client group 'rubble').
// User: "improve the destruction visuals and make it more playable and ease pathing while keeping battlefields evolving".
// A quiet sandbox, staged with the ordinary rules (loseBuilding, addWreck, addCrater, scrapWreck), nothing changes a rule:
//   - the nearest neutral ring city is the rival's Tier II base, its headquarters and two facilities destroyed long ago
//     (their ruins and settled rubble aprons) and one just now (fresh dust);
//   - on your base three facilities at the damage bands (70 / 45 / 20 %), one lost outright, and, with walls, a breach;
//   - a fought-over field between the two: a dozen craters, a burning tank, a smouldering carrier, cold hulls (one with
//     its turret thrown clear by a catastrophic kill) and two hulls crushed flat into scrap; a tank and squad of yours.
// 'fbrubbleold' stages the same scene as the rules before fb/rubble left it: no rubble heaps, every hull standing.
import { isWater, T } from './constants.js';
import { NB } from './hex.js';
import { addFacility, openSlots } from './actionBases.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addCrater, addWreck, crushWreck } from './battlefield.js';

export function stageRubble(game, key) {
  const old = key === 'fbrubbleold';
  const me = game.civs[0], rival = game.civs.find((c) => c.id !== me.id) || me;
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.res = { materials: Math.max(me.res?.materials || 0, 9000), energy: Math.max(me.res?.energy || 0, 9000) };
  for (const s of game.sites) if (s.slots) { s.engineerHq = s.hq; s.engineerAt = Infinity; }   // nobody patches the damage before the shots
  const land = (s) => !isWater(game.world.terr[s.tile]);
  const city = game.sites.filter((x) => x.slots && x.owner < 0 && !x.hq && x.start === undefined && land(x))
    .sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
  if (!city) return { error: 'No neutral city to stage on.' };
  // the rival's base, mostly destroyed: an older wave of losses (settled) and one just now (fresh)
  city.owner = rival.id; city.claimedAt = game.time; city.everEstablished = true; city.developedAt = game.time; city.tier = 2; city.visualTier = 2;
  addFacility(game, rival, city, 'town', city.tile, { instant: true });
  for (const type of ['barracks', 'motor_works', 'power_plant', 'depot']) {
    const slot = openSlots(game, city)[0];
    if (slot !== undefined) addFacility(game, rival, city, type, slot, { instant: true });
  }
  const theirs = [...game.buildings.values()].filter((b) => b.site === city.id).sort((p, q) => p.id - q.id);
  const lostThere = theirs.filter((b) => b.type !== 'town').slice(0, 3);
  for (const b of lostThere) game.loseBuilding(b);
  const aged = (t0) => { if (game.rubble) for (const list of game.rubble.values()) for (const h of list) if (h.at >= t0) h.at = Math.round(game.time - 900); };
  aged(-Infinity);
  // your base: damage bands, one lost outright, a breach when it has walls
  home.defenseLevel = Math.max(home.defenseLevel || 1, 2);
  const damaged = [];
  const first = openSlots(game, home)[0];
  const lost = first === undefined ? null : addFacility(game, me, home, 'barracks', first, { instant: true });
  for (const [type, f] of [['depot', .45], ['power_plant', .2], ['motor_works', .7]]) {
    const tile = openSlots(game, home).find((t) => t !== first);
    if (tile === undefined) break;
    const b = addFacility(game, me, home, type, tile, { instant: true });
    if (!b?.id) continue;
    b.hp = b.maxHp * f;
    damaged.push({ id: b.id, x: b.x, z: b.z, hp: Math.round(f * 100) });
  }
  let lostAt = null;
  if (lost?.id) { lostAt = { x: lost.x, z: lost.z }; game.loseBuilding(lost); }
  let breach = null;
  const wall = [...game.buildings.values()].filter((b) => b.site === home.id && b.type === 'city_wall').sort((p, q) => p.id - q.id)[2];
  if (wall) { breach = { x: wall.x, z: wall.z }; wall.hp = 0; game.loseBuilding(wall); }
  // the field: two thirds of the way from your base toward the city, on open land
  const dx = dxBetween(home.x, city.x), dz = city.z - home.z, l = Math.hypot(dx, dz) || 1;
  // the first open, flat hex (grass or plains, its ring too) from half way along, then either side of the line
  const flat = (t) => t >= 0 && (game.world.terr[t] === T.GRASS || game.world.terr[t] === T.PLAINS) && !game.world.road[t] && !(game.tileB?.[t] >= 0);
  const level = (t) => { const e = game.world.elev; let hi = 0; for (let d = 0; d < 6; d++) { const n = NB[t * 6 + d]; if (n >= 0) hi = Math.max(hi, Math.abs(e[n] - e[t])); } return hi; };
  const mid = { x: wrapX(home.x + dx * .55), z: home.z + dz * .55 };
  let field = null, best = Infinity;
  for (let iz = -30; iz <= 30; iz++) for (let ix = -30; ix <= 30; ix++) {
    const p = { x: wrapX(mid.x + ix * .6), z: mid.z + iz * .6 }, t = tileAt(p.x, p.z);
    if (!flat(t) || NB.slice(t * 6, t * 6 + 6).filter(flat).length < 5 || level(t) > .035) continue;
    const c = centerOf(t), score = Math.hypot(dxBetween(mid.x, c.x), c.z - mid.z) + level(t) * 60;
    if (score < best && distance(c, home) > 3 && distance(c, city) > 3) { best = score; field = c; }
  }
  const tank = game.defs.UNITS.tank;
  field = field || game.nav.nearest?.({ x: wrapX(home.x + dx * .55), z: home.z + dz * .55 }, tank, 2) || { x: wrapX(home.x + dx * .55), z: home.z + dz * .55 };
  const ux = dx / l, uz = dz / l, side = (a, b) => ({ x: wrapX(field.x + ux * a - uz * b), z: field.z + uz * a + ux * b });
  const at = (p) => tileAt(p.x, p.z);
  for (let k = 0; k < 14; k++) {
    const a = k * 2.399, r = .25 + (k % 5) * .28, p = { x: wrapX(field.x + Math.cos(a) * r), z: field.z + Math.sin(a) * r };
    // fb/fxweak: addCrater takes the hit's offset from its hex centre (actionCombat), not the map point: the map point put
    // every staged crater far off its hex, so the field showed almost none
    const t = at(p); if (t >= 0) { const c = centerOf(t); addCrater(game, t, 1 + (k % 3) * .6, k % 4 ? 'shell' : 'bomb', { x: dxBetween(c.x, p.x), z: p.z - c.z }); }
  }
  const hulls = [
    ['tank', side(0, 0), { burn: 600 }],                  // still burning
    ['mech_infantry', side(.9, -.5), { burn: 0, out: game.time }],   // just burnt out, smouldering
    ['tank', side(-.9, -.3), { burn: 0, out: -1, cat: 1 }],  // cold, its turret thrown clear
    ['technical', side(-.3, 1), { burn: 0, out: -1 }],
    ['tank', side(.8, .9), { burn: 0, out: -1 }],          // crushed into scrap after
    ['armored_car', side(-1, .8), { burn: 0, out: -1 }],   // crushed into scrap after
  ];
  const placed = [];
  for (const [type, p, extra] of hulls) {
    const t = at(p); if (t < 0) continue;
    addWreck(game, t, type, rival.id, { x: p.x, z: p.z, yaw: (placed.length * 1.7) % 6.28 });
    const list = game.wrecks.get(t), wr = list?.[list.length - 1];
    if (wr) { Object.assign(wr, extra); wr.ck = 0; placed.push([t, wr]); }
  }
  if (!old) for (const [t, wr] of placed.slice(Math.max(3, placed.length - 2))) crushWreck(game, t, wr);
  // the old rules: nothing but ruins and standing hulls
  if (old && game.rubble) {
    game.rubble.clear(); game.rubbleMask?.fill(0); game.rubbleCells?.fill(undefined); game.rubbleCount = 0; game.rubbleVer = (game.rubbleVer || 0) + 1;
    for (const [, wr] of placed) wr.out = -1;
  }
  game.nav.invalidate?.();
  // yours for scale, at the field's near edge
  const units = [];
  for (const [type, b] of [['tank', -.3], ['rifle_squad', .3]]) {
    const q = side(-2, b);
    const u = game.spawn(me, type, q, .05) || game.spawn(me, type, q, .4) || game.spawn(me, type, q, .9);
    if (u) { u.mode = 'guard'; u.stance = 'holdFire'; units.push(u); }
  }
  game.refreshVisibility();
  const pt = (s) => ({ x: s.x, z: s.z });
  return { reply: { t: 'ack', scenario: { name: key, arena: home.tile, A: units.map((u) => u.id), B: [],
    fb: { home: { id: home.id, x: home.x, z: home.z }, field, city: { id: city.id, ...pt(city) }, lost: lostAt, breach, damaged,
      ruin: lostThere[0] ? pt(lostThere[0]) : pt(city), toward: { x: ux, z: uz } } } } };
}
