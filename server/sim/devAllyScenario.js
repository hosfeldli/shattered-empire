// Allies building defences, capture staging (fb/allybuild, 2026-12-28; sandbox only, dev). Key 'fbally' (needs a
// teammate with a base: a horde sandbox, -objective horde, where the AI seat is your co-op ally;
// tools/fb-shots.mjs --scenario=ally, client group 'allybuild' in GameBootstrap.FeedbackShots.cs):
//  - A1 (the reported case): your base at Tier III with a turret on each of its six defence slots and no wall. Its
//    headquarters wheel must offer the wall (City perimeter: "Build the city wall").
//  - A2: your teammate's base at Tier II with its own city wall. Inside it nothing of yours goes up (the staging asks the
//    server for a bunker inside its ring, a turret on its slot and its wall, and logs the refusals); outside it, on its
//    land, your AA Battery (which gives the ally's base its anti-aircraft cover), your bunker, your anti-armour emplacement
//    and your trench.
// The Blight is held in a breather so nothing moves. Everything is ordinary gameplay state, built with the real commands.
import { constructDefense, fortifyBase, slotTurret, baseSlots, trenchLine, siteRefusal } from './actionBases.js';
import { centerOf, distance, tileAt } from './actionNavigation.js';
import { wallBuilt, wallRadius } from './cityWalls.js';
import { ACTION_BUILDINGS } from './actionDefinitions.js';
import { baseAirCover } from './actionUnitUpgrades.js';

export function stageAlly(game, key) {
  const me = game.civs[0], h = game.horde;
  const ally = game.civs.find((c) => c.id !== me.id && !c.horde && game.allied(c.id, me.id) && game.sites.some((s) => s.owner === c.id && s.hq));
  if (!ally) return { error: 'fbally needs a teammate with a base (a horde sandbox: -objective horde).' };
  const home = game.sites.find((s) => s.owner === me.id && s.hq), base = game.sites.find((s) => s.owner === ally.id && s.hq);
  if (!home || !base) return { error: 'No bases to stage on.' };
  if (h) { h.phase = 'breather'; h.phaseEnd = game.time + 1e6; h.clockAt = game.time; }
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2); ally.age = Math.max(ally.age, 1);
  me.res = { materials: 20000, energy: 20000 }; ally.res = { materials: 20000, energy: 20000 };
  const finish = (b) => { if (!b || b.done) return; b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; if (ACTION_BUILDINGS[b.type]?.wall) wallBuilt(game, b); };
  for (const s of [home, base]) { const hq = game.buildings.get(s.hq); finish(hq); if (hq) hq.project = null; }
  // A1: Tier III, six slot turrets, no wall
  home.tier = 3;
  baseSlots(game, home);
  for (let slot = 1; slot <= 6; slot++) { const r = slotTurret(game, me, home.id, slot); if (r.id) finish(game.buildings.get(r.id)); }
  // A2: the teammate's base with its own wall (its City perimeter, bought by the ally)
  base.tier = Math.max(base.tier || 1, 2);
  baseSlots(game, base);
  const walls = fortifyBase(game, ally, base);
  const hqA = game.buildings.get(base.hq); if (hqA) hqA.project = null;
  for (const b of game.buildings.values()) if (b.site === base.id && (b.wr !== undefined || b.perimeterSlot)) finish(b);
  // what you may not do there: the refusals, logged with the staging
  const R = wallRadius(base);
  // a spot just inside its wall line, on its land, that the 'ally' rule refuses (not a pad or a road)
  let inside = { x: base.x + R - .8, z: base.z };
  for (let k = 0; k < 24; k++) {
    const a = k / 24 * Math.PI * 2, q = { x: base.x + Math.sin(a) * (R - .5), z: base.z + Math.cos(a) * (R - .5) };
    if (game.world.owner[tileAt(q.x, q.z)] === ally.id && siteRefusal(game, me, ACTION_BUILDINGS.bunker, 'bunker', q, 0, [])?.code === 'ally') { inside = q; break; }
  }
  const refused = {
    insideBunker: siteRefusal(game, me, ACTION_BUILDINGS.bunker, 'bunker', inside, 0, [])?.code || 'allowed',
    insideBunkerPreview: (({ error, code, reply }) => ({ error, code, snapped: reply?.placement?.snapped, moved: reply?.placement?.moved }))(constructDefense(game, me, 'bunker', inside, true, 0)),
    slotTurret: slotTurret(game, me, base.id, 1).error || 'allowed',
    wall: fortifyBase(game, me, base).error || 'allowed',
  };
  // what you may: on the teammate's land, outside its wall line
  const tiles = [];
  for (let t = 0; t < game.world.owner.length; t++) if (game.world.owner[t] === ally.id) { const d = distance(centerOf(t), base); if (d > R + 1 && d < R + 3.5) tiles.push([d, t]); }
  tiles.sort((p, q) => p[0] - q[0] || p[1] - q[1]);
  const built = {}, used = [];
  for (const type of ['aa_battery', 'bunker', 'turret']) {
    for (const [d, t] of tiles) {
      const c = centerOf(t);
      if (type === 'aa_battery' && d > 5.6) continue;
      if (used.some((u) => distance(u, c) < 1.5)) continue;
      const yaw = Math.atan2(c.x - base.x, c.z - base.z);
      if (constructDefense(game, me, type, c, true, yaw).error) continue;
      const r = constructDefense(game, me, type, c, false, yaw);
      if (!r.building) continue;
      const b = game.buildings.get(r.building); finish(b); built[type] = b; used.push(c); break;
    }
  }
  // a short trench in front of the bunker, across the way out
  let trench = null;
  if (built.bunker) {
    const b = built.bunker, d = Math.max(1e-6, distance(b, base)), ux = (b.x - base.x) / d, uz = (b.z - base.z) / d;
    const a = { x: b.x + ux * .9 - uz * 1.2, z: b.z + uz * .9 + ux * 1.2 }, e = { x: b.x + ux * .9 + uz * 1.2, z: b.z + uz * .9 - ux * 1.2 };
    const r = trenchLine(game, me, [a, e], false, false);
    trench = r.error ? { error: r.error } : { x: (a.x + e.x) / 2, z: (a.z + e.z) / 2, hexes: r.hexes };
    for (const f of game.fieldworks.values()) if (f.owner === me.id && f.progress < 1) { f.progress = 1; f.state = 'built'; }
    game.fwVer++;
  }
  // a free spot of the ally's land outside its base, where a bunker of yours would go (the capture's green ghost)
  let free = null;
  for (const [, t] of tiles) {
    const c = centerOf(t);
    if (used.some((u) => distance(u, c) < 1.5) || game.fieldworks.has(t)) continue;
    const r = constructDefense(game, me, 'bunker', c, true, Math.atan2(c.x - base.x, c.z - base.z));
    if (!r.error && !r.reply?.placement?.snapped) { free = { x: c.x, z: c.z }; break; }
  }
  game.wallsVer = (game.wallsVer || 0) + 1;
  game.nav.invalidate();
  game.refreshTerritory();
  game.refreshVisibility();
  const p = (b) => b ? { id: b.id, x: b.x, z: b.z } : null;
  return { reply: { t: 'ack', scenario: { name: key, arena: base.tile, A: [], B: [], fb: {
    home: { id: home.id, x: home.x, z: home.z, hq: home.hq },
    ally: { id: base.id, x: base.x, z: base.z, owner: ally.id, walls: walls.walls || 0, error: walls.error, airCover: baseAirCover(game, base) },
    inside, free, refused, aa: p(built.aa_battery), bunker: p(built.bunker), turret: p(built.turret), trench } } } };
}
