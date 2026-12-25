// fb/battlefx (2026-12-25): the destruction and battle captures (tools/fb-shots.mjs --scenario=battlefx; client group
// 'battlefx'). User: "do a pass to improve the visuals of all destruction and battles". Sandbox only, dev.
// Built on the fb/rubble staging (devRubbleScenario.js: the rival's ruined city, your damaged and walled base with a
// breach, the fought-over wreck field), plus:
//   - one wall piece at the damage band beside the breach;
//   - the rival city's last standing facility and its headquarters at low hp (damaged, before they fall);
//   - a big combined-arms battle with artillery on both sides, on open ground away from the wreck field, every unit four
//     times as tough so it lasts through the shots.
// 'fbbattlefxcollapse' (sent mid-run by the capture) brings the damaged facility down with the ordinary rule
// (loseBuilding), so the collapse is framed live.
import { isWater, T } from './constants.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { fortifyBase } from './actionBases.js';
import { stageRubble } from './devRubbleScenario.js';
import { emit } from './combat.js';

export function stageBattleFx(game, key) {
  if (key === 'fbbattlefxcollapse') {
    const b = game.buildings.get(game.fbBattleFxCollapse);
    // loseBuilding alone leaves no event (a building shot down has its combat event; this one falls on cue), so it carries the
    // event a demolition sends, which the client draws as the collapse
    if (b) { emit(game, { k: 'demolish', a: b.tile, b: b.tile, bx: b.x, bz: b.z, t: b.id, ow: b.owner, ty: b.type }); b.hp = 0; game.loseBuilding(b); }
    return { reply: { t: 'ack', scenario: { name: key, fb: { collapsed: !!b } } } };
  }
  const me = game.civs[0], foe = game.civs.find((c) => c.id !== me.id && !c.isRebel && !c.horde) || game.civs[1];
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home || !foe) return { error: 'fbbattlefx needs your base and a second side.' };
  // walls first, so the rubble staging's breach has a wall to open
  me.age = Math.max(me.age, 3);
  home.tier = 3;
  const hq = game.buildings.get(home.hq);
  if (hq) hq.project = null;
  fortifyBase(game, me, home);
  if (hq) hq.project = null;
  for (const b of game.buildings.values()) if (b.site === home.id && (b.perimeterSlot || b.wr !== undefined)) { b.done = true; b.progress = 1; b.hp = b.maxHp; b.state = 'operational'; }
  game.wallsVer = (game.wallsVer || 0) + 1;
  const r = stageRubble(game, 'fbrubble');
  if (r.error) return r;
  const fb = r.reply.scenario.fb;
  // a wall piece beside the breach at the damage band
  const walls = [...game.buildings.values()].filter((b) => b.site === home.id && b.type === 'city_wall').sort((p, q) => p.id - q.id);
  if (walls[2]) walls[2].hp = walls[2].maxHp * .3;
  if (walls[3]) walls[3].hp = walls[3].maxHp * .55;
  // the rival city: its last facility and headquarters badly damaged; the facility falls on cue
  const city = game.sites.find((s) => s.id === fb.city.id);
  const standing = [...game.buildings.values()].filter((b) => b.site === city.id && b.hp > 0).sort((p, q) => p.id - q.id);
  const target = standing.find((b) => b.type !== 'town') || null;
  const cityHq = standing.find((b) => b.type === 'town');
  if (target) { target.hp = target.maxHp * .15; game.fbBattleFxCollapse = target.id; }
  if (cityHq) cityHq.hp = cityHq.maxHp * .3;
  // the engineers would have them mended inside ten seconds: each holds a repair job that never gets anywhere, so the damage
  // stays for the captures (rawJobsFor skips a building whose repair is under way)
  for (const b of [target, cityHq, walls[2], walls[3]]) if (b) b.project = { kind: 'repair', total: 1e9, left: 1e9 };
  // the battle: the most open, flattest stretch 9-24 out from your base, on the side away from the wreck field
  const w = game.world, toward = fb.toward || { x: 1, z: 0 };
  const open = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] !== T.MARSH && w.terr[t] < T.HILLS && !game.sites.some((s) => distance(s, p) < 3) && game.nav.canStand(p.x, p.z, ACTION_UNITS.tank); };
  let field = null, dir = { x: 1, z: 0 }, best = -Infinity;
  // as far from the rival city as the open ground allows: past the longest gun's reach plus the block's half-length
  // neither side shells the staged ruins and damage (2026-12-25: at 10 out the depot fell to your missiles in 5 ticks)
  for (let k = 0; k < 24; k++) for (let dist = 9; dist <= 26; dist += 1) {
    const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * dist), z: home.z + d.z * dist };
    if (game.sites.some((s) => distance(s, p) < 6) || distance(p, fb.field) < 7 || distance(p, city) < 7) continue;
    let n = 0, lo = Infinity, hi = -Infinity;
    for (let al = -6; al <= 6; al += 2) for (let sd = -6; sd <= 6; sd += 2) {
      const q = { x: wrapX(p.x + d.x * al - d.z * sd), z: p.z + d.z * al + d.x * sd };
      if (!open(q)) continue;
      n++;
      const e = w.elev[tileAt(q.x, q.z)]; lo = Math.min(lo, e); hi = Math.max(hi, e);
    }
    if (n < 16) continue;
    const s = n - (n ? (hi - lo) * 12 : 0) - dist * .04 + Math.min(distance(p, city), 18) * 2.5;
    if (s > best) { best = s; field = p; dir = d; }   // the lines face each other along the radial (yours nearer home)
  }
  if (!field) field = { x: wrapX(home.x - toward.x * 12), z: home.z - toward.z * 12 };
  // the lines face along the way to the rival city with yours on the far side, so your guns are out of its reach (at 9 out
  // the depot fell to your missiles in 5 ticks); theirs never fire on their own city
  { const dx = dxBetween(field.x, city.x), dz = city.z - field.z, l = Math.hypot(dx, dz); if (l > .01) dir = { x: dx / l, z: dz / l }; }
  const at = (along, side) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  const put = (civ, type, p, out) => { const u = game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .4) || game.spawn(civ, type, p, .9); if (u) out.push(u); return u; };
  const block = (civ, type, n, along, side, per, gap, out, back = 1) => {
    for (let i = 0; i < n; i++) {
      const rr = Math.floor(i / per), c = i % per;
      put(civ, type, at(along - back * rr * gap, side + (c - (Math.min(per, n - rr * per) - 1) / 2) * gap), out);
    }
  };
  const mine = [], theirs = [];
  block(me, 'tank', 14, -1.7, 0, 7, .62, mine);
  block(me, 'rifle_squad', 10, -1.4, -4.4, 5, .75, mine);
  block(me, 'anti_armor', 4, -1.4, 4.2, 2, .75, mine);
  block(me, 'mortar_team', 4, -4.6, -3.6, 4, .7, mine);
  block(me, 'sp_artillery', 4, -5.8, 0, 4, .8, mine);
  block(me, 'field_gun', 3, -4.8, 3.4, 3, .8, mine);
  block(foe, 'tank', 12, 1.7, .3, 6, .62, theirs, -1);
  block(foe, 'rifle_squad', 10, 1.4, 4.4, 5, .75, theirs, -1);
  block(foe, 'technical', 4, 2.4, -4.6, 4, .6, theirs, -1);
  block(foe, 'mortar_team', 3, 4.8, -2.4, 3, .7, theirs, -1);
  block(foe, 'sp_artillery', 3, 5.8, 1.6, 3, .8, theirs, -1);
  block(foe, 'missile_battery', 1, 6.4, -.6, 1, .9, theirs, -1);
  const yawMine = Math.atan2(dir.x, dir.z), yawTheirs = Math.atan2(-dir.x, -dir.z);
  for (const u of mine) { u.mode = 'guard'; u.yaw = yawMine; u.maxHp *= 4; u.hp = u.maxHp; }
  for (const u of theirs) { u.mode = 'guard'; u.yaw = yawTheirs; u.maxHp *= 4; u.hp = u.maxHp; }
  game.refreshVisibility();
  const pt = (b) => b ? { x: b.x, z: b.z } : null;
  Object.assign(fb, { battle: field, dir, mine: mine.map((u) => u.id), theirs: theirs.map((u) => u.id), collapse: pt(target), cityHq: pt(cityHq),
    wallDamaged: pt(walls[3] || walls[2]) });
  const sc = r.reply.scenario;
  sc.name = key; sc.A = [...sc.A, ...mine.map((u) => u.id)]; sc.B = theirs.map((u) => u.id); sc.arena = tileAt(field.x, field.z);
  return r;
}
