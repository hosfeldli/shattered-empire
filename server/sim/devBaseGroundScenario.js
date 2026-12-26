// Base ground capture staging (fb/baseground, 2026-12-26; sandbox only, dev). Your headquarters grown in three steps, so
// the client (GameBootstrap.FeedbackShots.cs, group 'baseground'; tools/fb-shots.mjs --scenario=base) can frame the
// compound's ground, roads and plots at every base tier:
//   'fbbase1'  Tier I: a barracks and a depot on two of the three sockets (one left open), paved roads out to the two
//              nearest cities and a dirt lane to the nearest point site, so the compound's entrances meet a road network.
//   'fbbase2'  Tier II: a power plant and a motor works added (one socket left open, two locked), the perimeter bought
//              (the level 1 city wall).
//   'fbbase3'  Tier III: every socket built (airfield, heavy weapons, missile silo), the wall raised to level 2.
// Everything is ordinary gameplay state; the reply's `fb` map gives the points to frame: home, a socket and its causeway
// (pad), the compound's edge (edge) and the first entrance road past the foundation (entry).
import { isWater } from './constants.js';
import { centerOf, distance, dxBetween, wrapX } from './actionNavigation.js';
import { addFacility, fortifyBase, openSlots } from './actionBases.js';
import { wallsRaised } from './cityWalls.js';
import { connect } from './actionMap.js';

const STEPS = {
  fbbase1: { tier: 1, add: ['barracks', 'depot'] },
  fbbase2: { tier: 2, add: ['power_plant', 'motor_works'] },
  fbbase3: { tier: 3, add: ['airfield', 'heavy_weapons', 'missile_silo'] },
};

const entries = new Map();   // site id -> the entrance point found when the roads were laid

export function stageBaseGround(game, key) {
  const step = STEPS[key];
  const me = game.civs[0];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!step || !home) return { error: 'No base to stage on.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2);
  me.res = { materials: 9000, energy: 9000 };
  home.tier = Math.max(home.tier || 1, step.tier);
  const hq = game.buildings.get(home.hq);
  if (hq) hq.project = null;
  for (const type of step.add) {
    if ([...game.buildings.values()].some((b) => b.site === home.id && b.type === type)) continue;
    const tile = openSlots(game, home)[0];
    if (tile !== undefined) addFacility(game, me, home, type, tile, { instant: true });
  }
  const w = game.world;
  let entry = null;
  if (key === 'fbbase1') {
    // the outside road network the compound's entrances join
    const routes = [];
    const cities = game.sites.filter((s) => s.slots && s !== home && !isWater(w.terr[s.tile])).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id);
    for (const s of cities.slice(0, 2)) routes.push(connect(game, home.tile, s.tile, 2));
    const point = game.sites.filter((s) => !s.slots && !isWater(w.terr[s.tile])).sort((p, q) => distance(p, home) - distance(q, home) || p.id - q.id)[0];
    if (point) routes.push(connect(game, home.tile, point.tile, 1));
    find: for (const r of routes) for (const t of r || []) {
      const c = centerOf(t);
      if (distance(c, home) >= 3.9) { entry = { x: c.x, z: c.z }; break find; }
    }
    entries.set(home.id, entry);
  } else entry = entries.get(home.id) || null;
  if (key === 'fbbase2' || key === 'fbbase3') {
    if (hq) hq.project = null;
    fortifyBase(game, me, home);
    if (hq) hq.project = null;
    if (key === 'fbbase3') wallsRaised(game, home, 2);
    const finish = (b) => { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; };
    for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) finish(b);
    game.wallsVer = (game.wallsVer || 0) + 1;
    game.nav.invalidate();
  }
  // a built socket (its pad and causeway) and the compound's edge beyond it
  const built = [...game.buildings.values()].filter((b) => b.site === home.id && b.slot).sort((p, q) => p.slot - q.slot);
  const pad = built[0] ? { x: built[0].x, z: built[0].z } : { x: home.x, z: home.z };
  const ex = dxBetween(home.x, pad.x), ez = pad.z - home.z, el = Math.hypot(ex, ez) || 1;
  // the edge half-way round between the first two sockets (where no pad stands), just inside the foundation's rim
  const b2 = built[1] ? { x: built[1].x, z: built[1].z } : null;
  let ax = ex / el, az = ez / el;
  if (b2) { const bx = dxBetween(home.x, b2.x), bz = b2.z - home.z, bl = Math.hypot(bx, bz) || 1; ax += bx / bl; az += bz / bl; }
  const al = Math.hypot(ax, az) || 1;
  const edge = { x: wrapX(home.x + ax / al * 2.75), z: home.z + az / al * 2.75 };
  game.territoryDirty = true;
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: key, arena: home.tile, A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, tier: home.tier, pad, edge, entry, sockets: built.length },
    } },
  };
}
