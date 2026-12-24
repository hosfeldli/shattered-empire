// City walls capture staging (fb/citywalls, 2026-12-23; sandbox only, dev). Keys:
//   'fbwalls'       your headquarters (Tier III) with its perimeter and the wall at level 1 (a barrier line), finished; an
//                   enemy rifle squad and tank ordered into the city (the gate turns them back, they attack it) and one of
//                   your rifle squads walking in through another gate; the nearest server rock to frame.
//   'fbwalls2' / 'fbwalls3'   the same wall raised to sandbag walls / concrete walls (wallsRaised, as the project ends).
//   'fbwallsbreach' one wall piece destroyed (a breach, as combat leaves it).
// Everything is ordinary gameplay state; the reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs, group
// 'walls') the points to frame.
import { fortifyBase } from './actionBases.js';
import { dxBetween, wrapX } from './actionNavigation.js';
import { wallsRaised } from './cityWalls.js';

export function stageWalls(game, key) {
  const me = game.civs[0], foe = game.civs.find((c) => c.id !== me.id && game.hostile(me.id, c.id));
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home) return { error: 'No base to stage on.' };
  const pieces = () => [...game.buildings.values()].filter((b) => b.site === home.id && b.wr !== undefined);
  const finish = (b) => { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; };
  if (key === 'fbwalls') {
    game.units.clear(); game.movers.clear(); game.projectiles.clear();
    me.age = Math.max(me.age, 2);
    me.res = { materials: 9000, energy: 9000 };
    home.tier = 3;
    const hq = game.buildings.get(home.hq);
    if (hq) hq.project = null;
    fortifyBase(game, me, home);
    if (hq) hq.project = null;
    for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) { finish(b); }
    game.wallsVer = (game.wallsVer || 0) + 1;
    game.nav.invalidate();
  } else if (key === 'fbwalls2' || key === 'fbwalls3') {
    wallsRaised(game, home, key === 'fbwalls2' ? 2 : 3);
    for (const b of pieces()) finish(b);
  }
  let breach = null;
  if (key === 'fbwallsbreach') {
    const wall = pieces().filter((b) => b.type === 'city_wall').sort((p, q) => p.id - q.id)[2];
    if (wall) { breach = { x: wall.x, z: wall.z }; wall.hp = 0; game.loseBuilding(wall); }
  }
  const all = pieces();
  const gates = all.filter((b) => b.type === 'city_gate').sort((p, q) => p.id - q.id);
  const gate = gates[0] || all[0];
  const out = (b, d) => b ? { x: wrapX(b.wcx + Math.sin(b.wa) * (b.wr + d)), z: b.wcz + Math.cos(b.wa) * (b.wr + d) } : { x: home.x, z: home.z };
  const reply = { home: { id: home.id, x: home.x, z: home.z }, gate: out(gate, 0), level: home.wall || 0, pieces: all.length, gates: gates.length };
  if (key === 'fbwalls') {
    // the visitors: a hostile squad and tank outside the first gate, ordered to the city's centre; a squad of yours at the second
    const goal = { x: wrapX(home.x + Math.sin(gate.wa) * 1.3), z: home.z + Math.cos(gate.wa) * 1.3 };
    const hostile = [];
    if (foe) for (const type of ['rifle_squad', 'tank']) { const u = game.spawn(foe, type, out(gate, 1.3), .2); if (u) hostile.push(u); }
    if (hostile.length) game.command(foe.id, { c: 'move', units: hostile.map((u) => u.id), point: goal });
    const second = gates[1];
    const friend = second ? game.spawn(me, 'rifle_squad', out(second, 1.3), .2) : null;
    if (friend) game.command(me.id, { c: 'move', units: [friend.id], point: { x: wrapX(home.x + Math.sin(second.wa) * 1.3), z: home.z + Math.cos(second.wa) * 1.3 } });
    reply.hostile = hostile.map((u) => u.id); reply.friend = friend?.id ?? 0; reply.gate2 = out(second, 0);
  }
  // the nearest large rock (an outcrop first) to frame
  let rock = null, best = Infinity;
  const R = game.rocks || [];
  for (let k = 0; k < R.length; k += 6) {
    const d = Math.hypot(dxBetween(home.x, R[k + 1]), R[k + 2] - home.z) - (R[k + 4] === 1 ? 4 : 0);
    if (d < best) { best = d; rock = { x: R[k + 1], z: R[k + 2], size: R[k + 3], kind: R[k + 4] }; }
  }
  reply.rock = rock;
  reply.breach = breach;
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: key, arena: home.tile, A: [], B: [], fb: reply } } };
}
