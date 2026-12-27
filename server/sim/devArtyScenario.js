// ------------------------------------------------------------------ 'fbarty' (fb/jank, 2026-12-27)
// The artillery captures (user: "the artillery's shells don't leave the actual gun at the correct angle and don't feel
// powerful enough when launched and need a slight trail on them"). A sandbox: on the flattest open ground near your
// headquarters a firing line of yours (two SP guns, a mortar team, a tank and a field gun) faces a target group of the
// other side's (tanks and rifle squads, holding fire, kept alive) about 5.5 out. The client (GameBootstrap.FeedbackShots.cs,
// group 'arty') frames an SP gun close from the side as it lays and fires, the line at tactical zoom, and the shells in
// flight over the target, as stills and as frame sequences.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { addDevTask } from './devFeedbackScenario.js';

export const FB_ARTY_LINE = ['sp_artillery', 'sp_artillery', 'mortar_team', 'tank', 'field_gun'];
const RANGE = 5.4;
// how far forward of the guns each piece stands, so each is within its own range of the targets (SP gun 6, mortar and
// field gun 4, tank 2 hexes)
const FORWARD = { sp_artillery: 0, mortar_team: 2.2, field_gun: 2.2, tank: 3.8 };

export function stageArty(game) {
  const me = game.civs[0];
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (!foe) return { error: 'fbarty needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const stand = (p, type) => game.nav.canStand(p.x, p.z, ACTION_UNITS[type]);
  const at = (c, d, along, side = 0) => ({ x: wrapX(c.x + d.x * along - d.z * side), z: c.z + d.z * along + d.x * side });
  // the line across heading d at c, the targets RANGE beyond it: of the headings and distances round the HQ, the levellest
  let best = null, bestScore = Infinity;
  for (let a = 0; a < 24; a++) for (const r of [4, 5, 6, 7.5, 9, 11]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [];
    for (let i = 0; i < FB_ARTY_LINE.length; i++) pts.push(at(c, d, FORWARD[FB_ARTY_LINE[i]], (i - (FB_ARTY_LINE.length - 1) / 2) * 1.2));
    for (let i = -1; i <= 1; i++) pts.push(at(c, d, RANGE, i * 1.1));
    if (!pts.every((p) => dry(p) && stand(p, 'tank'))) continue;
    const e = pts.map((p) => elevAt(p.x, p.z)), score = Math.max(...e) - Math.min(...e) + r * .01;
    if (score < bestScore) { bestScore = score; best = { c, d }; }
  }
  if (!best) best = { c: { x: wrapX(home.x + 6), z: home.z }, d: { x: 1, z: 0 } };
  const { c, d } = best;
  const yaw = Math.atan2(d.x, d.z);
  const put = (civ, type, p) => { for (const r of [.05, .3, .6, 1]) { const u = game.spawn(civ, type, p, r); if (u) return u; } return null; };
  const line = [], types = [];
  FB_ARTY_LINE.forEach((type, i) => {
    const u = put(me, type, at(c, d, FORWARD[type], (i - (FB_ARTY_LINE.length - 1) / 2) * 1.2));
    if (u) { Object.assign(u, { mode: 'guard', yaw }); if ('turretYaw' in u) u.turretYaw = yaw; line.push(u); types.push(type); }
  });
  const targets = [];
  ['tank', 'rifle_squad', 'tank'].forEach((type, i) => {
    const u = put(foe, type, at(c, d, RANGE, (i - 1) * 1.1));
    if (u) { Object.assign(u, { mode: 'guard', stance: 'holdFire', yaw: yaw + Math.PI }); targets.push(u); }
  });
  // everyone stays put and alive: the line keeps firing at the same targets for the whole capture
  const spots = new Map([...line, ...targets].map((u) => [u.id, { x: u.x, z: u.z }]));
  addDevTask(game, { name: 'fbarty', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    for (const u of [...line, ...targets]) {
      if (game.units.get(u.id) !== u) continue;
      u.hp = Math.max(u.hp, u.maxHp * .9);
      const s = spots.get(u.id);
      if (Math.hypot(dxBetween(u.x, s.x), u.z - s.z) > .4) { u.x = s.x; u.z = s.z; u.tile = tileAt(s.x, s.z); u.goal = null; u.path = []; u.orders = []; }
    }
  } });
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbarty', arena: tileAt(c.x, c.z), A: line.map((u) => u.id), B: targets.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: c, target: at(c, d, RANGE), row: { x: d.x, z: d.z }, yaw,
        line: line.map((u) => u.id), lineTypes: types, targets: targets.map((u) => u.id) },
    } },
  };
}
