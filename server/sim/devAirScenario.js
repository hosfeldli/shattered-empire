// ------------------------------------------------------------------ 'fbair' (airctl, 2026-12-28)
// The air control captures (user: "There needs to be a better way to select air troops and control them"). A sandbox:
// your headquarters with an air wing (three helicopters, two fighters, a bomber) and a ground column (tanks and rifle
// squads) a few hexes out on open ground. Two helicopters escort the lead tank, the fighters patrol an area beyond the
// column, one helicopter hovers idle over the column and the bomber waits on the ground. The client
// (GameBootstrap.FeedbackShots.cs, group 'airctl') shows the air wing chip, a mixed selection with its split buttons, the
// aircraft split off with their order lines, and the whole wing selected.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { tileAt, wrapX } from './actionNavigation.js';

export function stageAir(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const stand = (p) => game.nav.canStand(p.x, p.z, ACTION_UNITS.tank);
  // the column 5-7 out from the HQ, on the heading with the most open ground for it and the patrol beyond
  let best = null;
  for (let a = 0; a < 24 && !best; a++) for (const r of [5, 6, 7, 4.5]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [-1.5, -.5, .5, 1.5].flatMap((s) => [0, 1].map((k) => ({ x: wrapX(c.x - d.z * s * .9 + d.x * k), z: c.z + d.x * s * .9 + d.z * k })));
    if (pts.every((p) => dry(p) && stand(p))) { best = { c, d }; break; }
  }
  if (!best) best = { c: { x: wrapX(home.x + 6), z: home.z }, d: { x: 1, z: 0 } };
  const { c, d } = best;
  const yaw = Math.atan2(d.x, d.z);
  const put = (type, p) => { for (const r of [.05, .3, .6, 1, 1.5]) { const u = game.spawn(me, type, p, r); if (u) return u; } return null; };
  const ground = [];
  [-1.5, -.5, .5, 1.5].forEach((s, i) => {
    for (const [k, type] of [[1, 'tank'], [0, 'rifle_squad']]) {
      const u = put(type, { x: wrapX(c.x - d.z * s * .9 + d.x * k), z: c.z + d.x * s * .9 + d.z * k });
      if (u) { Object.assign(u, { mode: 'guard', yaw }); ground.push(u); }
    }
  });
  const hq = { x: home.x, z: home.z };
  const helis = [0, 1, 2].map(() => put('helicopter', hq)).filter(Boolean);
  const fighters = [0, 1].map(() => put('fighter', hq)).filter(Boolean);
  const bomber = put('bomber', hq);
  const lead = ground.find((u) => u.type === 'tank');
  if (lead && helis.length >= 2) game.command(me.id, { c: 'airMission', mission: 'escort', units: helis.slice(0, 2).map((u) => u.id), target: lead.id });
  const patrol = { x: wrapX(c.x + d.x * 4), z: c.z + d.z * 4 };
  if (fighters.length) game.command(me.id, { c: 'airMission', mission: 'patrol', units: fighters.map((u) => u.id), point: patrol, radius: 2.5 });
  if (helis[2]) game.command(me.id, { c: 'move', units: [helis[2].id], point: { x: wrapX(c.x - d.x), z: c.z - d.z } });
  if (bomber) game.command(me.id, { c: 'airMission', mission: 'return', units: [bomber.id] });   // on the ground, serviced
  game.refreshVisibility();
  const air = [...helis, ...fighters, bomber].filter(Boolean);
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbair', arena: tileAt(c.x, c.z), A: ground.map((u) => u.id), B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, column: c, patrol, row: { x: d.x, z: d.z },
        ground: ground.map((u) => u.id), air: air.map((u) => u.id), lead: lead?.id ?? 0, idle: helis[2]?.id ?? 0 },
    } },
  };
}
