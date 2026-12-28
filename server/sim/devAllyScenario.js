// Allies building defences, capture staging (fb/allybuild, 2026-12-28; sandbox only, dev). Key 'fbally' (needs a
// teammate with a base: a horde sandbox, -objective horde, where the AI seat is your co-op ally;
// tools/fb-shots.mjs --scenario=ally, client group 'allybuild' in GameBootstrap.FeedbackShots.cs):
//  - A1 (the reported case): your base at Tier III with a turret on each of its six defence slots and no wall. Its
//    headquarters wheel must offer the wall (the Upgrades · perimeter ring's "Build the city wall").
//  - A2: your teammate's base at Tier II with its city wall, which you paid for (the ring is its own), your turret on one of
//    its slots (a gate slot when one takes it) and your bunker on its land; its other defence slots empty (blue outlines you can click).
// The Blight is held in a breather so nothing moves. Everything is ordinary gameplay state, built with the real commands.
import { constructDefense, fortifyBase, slotTurret, baseSlots } from './actionBases.js';
import { centerOf, distance } from './actionNavigation.js';
import { wallBuilt, wallRadius } from './cityWalls.js';
import { ACTION_BUILDINGS } from './actionDefinitions.js';

export function stageAlly(game, key) {
  const me = game.civs[0], h = game.horde;
  const ally = game.civs.find((c) => c.id !== me.id && !c.horde && game.allied(c.id, me.id) && game.sites.some((s) => s.owner === c.id && s.hq));
  if (!ally) return { error: 'fbally needs a teammate with a base (a horde sandbox: -objective horde).' };
  const home = game.sites.find((s) => s.owner === me.id && s.hq), base = game.sites.find((s) => s.owner === ally.id && s.hq);
  if (!home || !base) return { error: 'No bases to stage on.' };
  if (h) { h.phase = 'breather'; h.phaseEnd = game.time + 1e6; h.clockAt = game.time; }
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2); ally.age = Math.max(ally.age, 1);
  me.res = { materials: 20000, energy: 20000 };
  const finish = (b) => { if (!b || b.done) return; b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; if (ACTION_BUILDINGS[b.type]?.wall) wallBuilt(game, b); };
  for (const s of [home, base]) { const hq = game.buildings.get(s.hq); finish(hq); if (hq) hq.project = null; }
  // A1: Tier III, six slot turrets, no wall
  home.tier = 3;
  baseSlots(game, home);
  for (let slot = 1; slot <= 6; slot++) { const r = slotTurret(game, me, home.id, slot); if (r.id) finish(game.buildings.get(r.id)); }
  // A2: the teammate's base, helped
  base.tier = Math.max(base.tier || 1, 2);
  baseSlots(game, base);
  // a gate slot first (5, 6), else the first slot that takes one
  let turret = {}, turretSlot = 0; const turretErrors = [];
  for (const slot of [5, 6, 1, 2, 3, 4]) { turret = slotTurret(game, me, base.id, slot); if (turret.id) { turretSlot = slot; break; } turretErrors.push(`${slot}: ${turret.error}`); }
  finish(game.buildings.get(turret.id));
  const walls = fortifyBase(game, me, base);
  for (const b of game.buildings.values()) if (b.site === base.id && b.wr !== undefined) finish(b);
  // a bunker on the teammate's land, outside its wall line, clear of its slots
  let bunker = null;
  const R = wallRadius(base);
  const tiles = [];
  for (let t = 0; t < game.world.owner.length; t++) if (game.world.owner[t] === ally.id) { const d = distance(centerOf(t), base); if (d > R + 1.3 && d < R + 3.5) tiles.push([d, t]); }
  tiles.sort((p, q) => p[0] - q[0] || p[1] - q[1]);
  for (const [, t] of tiles) {
    const c = centerOf(t), yaw = Math.atan2(c.x - base.x, c.z - base.z);
    if (constructDefense(game, me, 'bunker', c, true, yaw).error) continue;
    const r = constructDefense(game, me, 'bunker', c, false, yaw);
    if (r.building) { bunker = game.buildings.get(r.building); finish(bunker); break; }
  }
  game.wallsVer = (game.wallsVer || 0) + 1;
  game.nav.invalidate();
  game.refreshTerritory();
  game.refreshVisibility();
  const p = (b) => b ? { id: b.id, x: b.x, z: b.z } : null;
  const empty = (base.defSlots?.p || []).map((q, i) => q && i + 1).filter((n) => n && n !== turretSlot)[0] || 0;
  const q = empty ? base.defSlots.p[empty - 1] : null;
  return { reply: { t: 'ack', scenario: { name: key, arena: base.tile, A: [], B: [], fb: {
    home: { id: home.id, x: home.x, z: home.z, hq: home.hq }, ally: { id: base.id, x: base.x, z: base.z, owner: ally.id, walls: walls.walls || 0, error: walls.error },
    slot: q ? { site: base.id, slot: empty, x: q[0], z: q[1] } : null, turret: p(game.buildings.get(turret.id)), turretSlot, turretErrors, bunker: p(bunker) } } } };
}
