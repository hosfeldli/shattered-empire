// fb/groundfix (2026-12-29; sandbox only, dev): the "tanks sit in craters near the base walls and appear under the ground"
// captures (tools/fb-shots.mjs --scenario=crater; client group 'crater', GameBootstrap.GroundFixShots.cs).
//   'fbcrater'  your headquarters (Tier III) walled and finished, every unit cleared; shell and bomb craters stamped with the
//               ordinary rule (addCrater at an offset from the hex centre, as actionCombat does) at five spots, a tank parked on
//               each: inside the court beside a wall piece, in the yard between plots, on the approach road just outside a
//               gate, in the gate itself, and on open ground outside the wall (the control: plain terrain); plus a rifle squad
//               in a crater in the court. The reply's `fb.spots` lists them ({ x, z, kind, yaw }: yaw, the camera's heading).
import { isWater } from './constants.js';
import { centerOf, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addCrater } from './battlefield.js';
import { fortifyBase } from './actionBases.js';

export function stageCrater(game) {
  const me = game.civs[0];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2);
  me.res = { materials: 9000, energy: 9000 };
  home.tier = 3;
  const hq = game.buildings.get(home.hq);
  if (hq) hq.project = null;
  fortifyBase(game, me, home);
  if (hq) hq.project = null;
  for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
  game.wallsVer = (game.wallsVer || 0) + 1;
  game.nav.invalidate();
  const pieces = [...game.buildings.values()].filter((b) => b.site === home.id && b.wr !== undefined).sort((p, q) => p.id - q.id);
  const gates = pieces.filter((b) => b.type === 'city_gate'), walls = pieces.filter((b) => b.type === 'city_wall');
  const R = pieces[0]?.wr || 3.3, cx = pieces[0]?.wcx ?? home.x, cz = pieces[0]?.wcz ?? home.z;
  const at = (a, r) => ({ x: wrapX(cx + Math.sin(a) * r), z: cz + Math.cos(a) * r });
  const crater = (p, depth, cls) => {
    const t = tileAt(p.x, p.z); if (t < 0 || isWater(game.world.terr[t])) return;
    const c = centerOf(t);
    addCrater(game, t, depth, cls, { x: dxBetween(c.x, p.x), z: p.z - c.z });
  };
  const spots = [];
  const park = (type, p, kind, a, depth, cls) => {
    const u = game.spawn(me, type, p, .02);
    const q = u ? { x: u.x, z: u.z } : p;
    if (u) u.yaw = a + Math.PI / 2;
    crater(q, depth, cls);
    // the camera looks at the spot from the base centre's side, a little round
    spots.push({ x: q.x, z: q.z, kind, yaw: a * 180 / Math.PI + 180 + 35, unit: u?.id ?? 0 });
  };
  const gate = gates[0], wall = walls[Math.floor(walls.length / 3)] || pieces[1], far = walls[Math.floor(walls.length * 2 / 3)] || pieces[2];
  if (wall) park('tank', at(wall.wa, R - .5), 'court', wall.wa, 3, 'bomb');
  if (wall) park('tank', at(wall.wa + .45, R - 1.15), 'yard', wall.wa + .45, 2, 'shell');
  if (gate) park('tank', at(gate.wa, R + .55), 'approach', gate.wa, 2, 'shell');
  if (gate) park('tank', at(gate.wa, R), 'gate', gate.wa, 2, 'shell');
  if (far) park('tank', at(far.wa, R + 1.3), 'outside', far.wa, 3, 'bomb');
  if (far) park('rifle_squad', at(far.wa, R - .55), 'squad', far.wa, 2, 'shell');
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbcrater', arena: home.tile, A: spots.map((s) => s.unit).filter(Boolean), B: [], fb: { home: { id: home.id, x: home.x, z: home.z }, wall: R, spots } } } };
}
