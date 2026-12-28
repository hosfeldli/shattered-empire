// fb/buildfeel (2026-12-28): every defence on one field, for the defence-visuals captures (user: "defense visuals need
// to be improved to better match the other changes"). Dev staging only, reached through the 'fbconstruct' key with
// SE_FB_DEFENCES=1 in the server's environment (or { variant: 'defences' } on the sandbox command), so the construct
// capture group of any client build (GameBootstrap.FeedbackShots.cs, group 'construct') frames each one; that lets the
// same staging be shot with an older player for the "before" frames.
//   - your headquarters at Tier III with its defence slots filled: the perimeter turret on each path (machine gun,
//     anti-air, flamethrower, anti-vehicle), the upgraded heads, one turret chipped and one breached, and one a few
//     percent short of done that completes about 30 s after staging (the finishing moment, sites[].finisher);
//   - a field line of every field defence finished (watchtower, bunker, anti-armour, AA battery, sensor post,
//     artillery), then a row of the same chipped, breached and wrecked, a trench line and trench sections being dug,
//     and three defences under construction (15, 50 and 80 %).
// The reply's `type` is a capture label (cons_def_<label>_<progress>), not always the building type.
import { isWater, T } from './constants.js';
import { ACTION_BUILDINGS } from './actionDefinitions.js';
import { centerOf, tileAt, wrapX } from './actionNavigation.js';
import { addFacility, siteRefusal, slotTurret } from './actionBases.js';

export function stageDefences(game) {
  const me = game.civs[0];
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3);
  me.res = { materials: 99999, energy: 99999 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  home.tier = Math.max(home.tier || 1, 3);
  const hold = (b, p, seconds) => {
    b.done = false; b.state = 'construction'; b.progress = p;
    b.buildTime = seconds ? seconds / Math.max(1e-3, 1 - p) : 1e9;
    b.hp = b.maxHp * (.34 + .66 * p);
  };
  const hurt = (b, frac) => { b.hp = Math.max(1, Math.round(b.maxHp * frac)); };
  const defences = [], sites = [];
  // the perimeter turrets on the defence slots
  const slotPlan = [
    ['city_turret_mg', null, 1], ['city_turret_aa', 'aa', 1], ['city_turret_flame', 'ai', 1], ['city_turret_av', 'av', 1],
    ['city_turret_finish', null, 1, 1, .9], ['city_turret_av3', 'av', 3], ['city_turret_aa3', 'aa', 3], ['city_turret_flame3', 'ai', 3],
  ];
  let slot = 1;
  for (const [label, path, level, hp = 1, prog = 1] of slotPlan) {
    let r = null;
    while (slot <= 16 && !r?.id) r = slotTurret(game, me, home.id, slot++);
    const b = r?.id && game.buildings.get(r.id);
    if (!b) break;
    if (prog < 1) { hold(b, prog, 30); sites.push({ id: b.id, type: label, x: b.x, z: b.z, yaw: b.yaw || 0, progress: Math.round(prog * 100), finisher: true }); continue; }
    b.done = true; b.state = 'ok'; b.progress = 1; b.hp = b.maxHp;
    if (path) { b.path = path; b.level = level; }
    if (hp < 1) hurt(b, hp);
    defences.push({ id: b.id, type: label, x: b.x, z: b.z, yaw: b.yaw || 0, progress: 100 });
  }
  // the field rows on open ground beside the base
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const elevAt = (x, z) => w.elev[tileAt(wrapX(x), z)] ?? 0;
  const rows = [
    [['guard_post', 1], ['bunker', 1], ['turret', 1], ['aa_battery', 1], ['sensor_post', 1], ['artillery_post', 1]],
    [['bunker', 1, .7, 'bunker_chipped'], ['turret', 1, .45, 'turret_breached'], ['aa_battery', 1, .2, 'aa_battery_wrecked'], ['artillery_post', 1, .45, 'artillery_post_breached'], ['guard_post', 1, .2, 'guard_post_wrecked']],
    [['bunker', .15], ['artillery_post', .5], ['aa_battery', .8]],
  ];
  const gap = 1.05, n = 6;
  const lineAt = (c, d, k, off = 0) => { const pts = []; for (let i = 0; i < k; i++) { const o = (i - (k - 1) / 2) * gap; pts.push({ x: wrapX(c.x - d.z * o + d.x * off), z: c.z + d.x * o + d.z * off }); } return pts; };
  let best = null, bestScore = Infinity;
  // level, inland, owned ground: the elevation spread over the rows and a ring round each spot (1.5 out), penalised for
  // water and for spots off your land (a scored search, so a coastal or hilly start still gets the best patch it has)
  for (let a = 0; a < 36; a++) for (const r of [5, 6.5, 8, 9.5, 11, 13, 15]) {
    const ang = a / 36 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [...lineAt(c, d, n), ...lineAt(c, d, n, 1.2), ...lineAt(c, d, n, 2.4), ...lineAt(c, d, 7, -1.3)];
    const bad = pts.filter((p) => !dry(p) || w.owner[tileAt(p.x, p.z)] !== me.id).length;
    const ring = pts.flatMap((p) => [0, 1, 2, 3, 4, 5].map((k) => ({ x: wrapX(p.x + Math.cos(k * Math.PI / 3) * 1.5), z: p.z + Math.sin(k * Math.PI / 3) * 1.5 })));
    const wet = ring.filter((q) => { const t = tileAt(q.x, q.z); return t < 0 || isWater(w.terr[t]) || w.river[t] || w.lake?.[t]; }).length;
    const e = [...pts, ...ring].map((p) => elevAt(p.x, p.z));
    const score = (Math.max(...e) - Math.min(...e)) * 4 + wet * .3 + bad * .6 + r * .004;
    if (score < bestScore) { bestScore = score; best = { c, d }; }
  }
  if (!best) best = { c: { x: wrapX(home.x + 7), z: home.z }, d: { x: 1, z: 0 } };
  const yaw = Math.atan2(best.d.x, best.d.z);
  rows.forEach((row, ri) => {
    game.refreshVisibility();
    lineAt(best.c, best.d, row.length, ri * 1.2).forEach((p, i) => {
      const [type, prog, hp = 1, label = type] = row[i], def = ACTION_BUILDINGS[type];
      for (const r of [0, .25, .5, .8, 1.2]) for (let k = 0; k < (r ? 12 : 1); k++) {
        const q = { x: wrapX(p.x + Math.sin(k * Math.PI / 6) * r), z: p.z + Math.cos(k * Math.PI / 6) * r };
        const no = siteRefusal(game, me, def, type, q, yaw, []); if (no) { if (process.env.SE_FB_DEBUG) console.log(type, no.code || no.error); continue; }
        const b = addFacility(game, me, null, type, tileAt(q.x, q.z), { instant: true, point: { x: q.x, z: q.z, yaw } });
        if (!b?.id) continue;
        if (prog < 1) hold(b, prog); else if (hp < 1) hurt(b, hp);
        defences.push({ id: b.id, type: label, x: b.x, z: b.z, yaw, progress: Math.round(prog * 100) });
        return;
      }
    });
  });
  // a trench line out in front (dug), and two sections still being dug
  const front = lineAt(best.c, best.d, 7, -1.3);
  const trench = [];
  front.forEach((p, i) => {
    const t = tileAt(p.x, p.z);
    if (t < 0 || !dry(p) || game.buildingAtTile(t) || game.fieldworks.has(t)) return;
    const c = centerOf(t);
    game.fieldworks.set(t, { tile: t, x: c.x, z: c.z, owner: me.id, progress: i >= 5 ? (i === 5 ? .35 : .7) : 1, facing: yaw, hp: 100 });
    trench.push({ x: c.x, z: c.z, i });
  });
  if (trench.length) {
    const mid = trench[Math.floor(trench.length / 2)];
    defences.push({ id: 0, type: 'trench_line', x: mid.x, z: mid.z, yaw, progress: 100 });
    const dig = trench.find((t) => t.i === 5);
    if (dig) defences.push({ id: 0, type: 'trench_dig', x: dig.x, z: dig.z, yaw, progress: 35 });
  }
  game.territoryDirty = true;
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbconstruct', arena: home.tile, A: [], B: [],
      fb: { home: { id: home.id, x: home.x, z: home.z }, field: lineAt(best.c, best.d, 1, 1.2)[0], row: { x: best.d.x, z: best.d.z }, yaw, sites, defences },
    } },
  };
}
