// City walls capture staging (fb/citywalls, 2026-12-23; sandbox only, dev). Keys:
//   'fbwalls'       your headquarters (Tier III) with its perimeter and the wall at level 1 (concrete), finished; an
//                   enemy rifle squad and tank ordered into the city (the gate turns them back, they attack it) and one of
//                   your rifle squads walking in through another gate; the nearest server rock to frame.
//   'fbwalls2' / 'fbwalls3'   the same wall raised to reinforced / fortress walls (wallsRaised, as the project ends).
//   'fbwallsbreach' one wall piece destroyed (a breach, as combat leaves it: its rubble in the gap).
//   fb/citywalls2: 'fbwallsdamage' pieces knocked down to the damage bands (cracks, chunks missing);
//   'fbwallsforms'  two pieces destroyed and mended (wallWork): their concrete forms, half poured;
//   'fbwallsexit'   your troops (rifle squads, tanks) inside the court ordered out in six directions: each leaves by
//                   its nearest gate (the reply's 'gates' lists them).
// Everything is ordinary gameplay state; the reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs, group
// 'walls') the points to frame.
import { fortifyBase } from './actionBases.js';
import { dxBetween, wrapX } from './actionNavigation.js';
import { wallWork, wallsRaised } from './cityWalls.js';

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
  if (key === 'fbwallsdamage') {
    const list = pieces().filter((b) => b.type === 'city_wall').sort((p, q) => p.id - q.id);
    list.forEach((b, i) => { if (i % 3 === 0) b.hp = b.maxHp * .45; else if (i % 3 === 1) b.hp = b.maxHp * .18; });
  }
  if (key === 'fbwallsforms') {
    const list = pieces().filter((b) => b.type === 'city_wall').sort((p, q) => p.id - q.id).slice(3, 5);
    for (const b of list) { b.hp = 0; game.loseBuilding(b); }
    wallWork(game, me, home, { duration: 20 });
    pieces().filter((b) => !b.done).forEach((b, i) => { b.progress = i ? .7 : .35; });
  }
  let exits = null;
  if (key === 'fbwallsexit') {
    game.units.clear(); game.movers.clear(); game.projectiles.clear();
    const R = pieces()[0]?.wr || 3.3, out = [];
    for (let k = 0; k < 6; k++) {
      const a = k * Math.PI / 3 + .35, type = k % 2 ? 'tank' : 'rifle_squad', from = { x: wrapX(home.x + Math.sin(a + 2.2) * 1.6), z: home.z + Math.cos(a + 2.2) * 1.6 };
      const units = [];
      for (let j = 0; j < 3; j++) { const p = game.nav.nearest({ x: from.x + j * .3, z: from.z }, game.defs.UNITS[type], 1.2); const u = p && game.spawn(me, type, p, .05); if (u) units.push(u); }
      // the first reachable ground out that way (a cliff or the shore can shut the straight-out point)
      for (const [d, t] of [[4, 0], [3, 0], [5, 0], [4, .4], [4, -.4], [6, .7], [6, -.7]]) {
        const goal = units.length && game.nav.nearest({ x: wrapX(home.x + Math.sin(a + t) * (R + d)), z: home.z + Math.cos(a + t) * (R + d) }, game.defs.UNITS.tank, 1.5);
        if (goal && !game.command(me.id, { c: 'move', units: units.map((u) => u.id), point: goal })?.error) break;
      }
      out.push(...units.map((u) => u.id));
    }
    exits = out;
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
  if (exits) reply.exits = exits;
  reply.gateList = gates.map((b) => out(b, 0));
  const forms = all.filter((b) => !b.done);
  if (forms.length) reply.forms = out(forms[0], 0);
  const hurt = all.filter((b) => b.done && b.hp < b.maxHp * .3);
  if (hurt.length) reply.hurt = out(hurt[0], 0);
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: key, arena: home.tile, A: [], B: [], fb: reply } } };
}
