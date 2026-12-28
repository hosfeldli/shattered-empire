// Capture staging for readable units (fb/readable, 2026-12-23; sandbox only, dev). Key 'fbreadable'
// (tools/fb-shots.mjs --scenario=readable; before shots with --perf-off=readable).
//
// A big mixed fight on open ground near your headquarters: your combined-arms army (tanks, IFVs, rifle and anti-armor
// squads, mortars, self-propelled guns, air defence, helicopters, armoured cars, supply trucks) against an enemy force of
// the same mix, both inside each other's reach so the fight starts at once, and a third side's company on the flank (a
// third colour in the frame). Every unit is made three times as tough so the fight lasts through the shots. The counter
// tags (EFFECTIVE / RESISTED) and the battle smoke come from ordinary combat.
// The reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs) the field, its direction and the ids.
import { isWater, T } from './constants.js';
import { distance, tileAt, wrapX } from './actionNavigation.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { addFacility, openSlots, setLevel } from './actionBases.js';

export function stageReadable(game) {
  const me = game.civs[0], foe = game.civs[1], third = game.civs.find((c, i) => i >= 2 && !c.isRebel && !c.horde) || null;
  if (!foe) return { error: 'fbreadable needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  for (const c of [me, foe, third]) if (c) c.age = Math.max(c.age, 3);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const open = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] !== T.MARSH && w.terr[t] < T.HILLS && !game.sites.some((s) => distance(s, p) < 3) && game.nav.canStand(p.x, p.z, ACTION_UNITS.tank); };
  // the field: the most open, flattest stretch 8-24 out from the base (the fight's footprint, 12 along by 14 across, sampled)
  let field = null, dir = { x: 1, z: 0 }, best = -Infinity;
  for (let k = 0; k < 24; k++) for (let dist = 8; dist <= 24; dist += 2) {
    const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * dist), z: home.z + d.z * dist };
    if (game.sites.some((s) => distance(s, p) < 6)) continue;
    let n = 0, lo = Infinity, hi = -Infinity;
    for (let al = -6; al <= 6; al += 2) for (let sd = -7; sd <= 7; sd += 2) {
      const q = { x: wrapX(p.x + d.x * al - d.z * sd), z: p.z + d.z * al + d.x * sd };
      if (!open(q)) continue;
      n++;
      const e = w.elev[tileAt(q.x, q.z)]; lo = Math.min(lo, e); hi = Math.max(hi, e);
    }
    const s = n - (n ? (hi - lo) * 12 : 0) - dist * .04;
    if (s > best) { best = s; field = p; dir = d; }
  }
  if (!field) field = { x: wrapX(home.x + 12), z: home.z };
  const at = (along, side) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  const put = (civ, type, p, out) => { const u = game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .4) || game.spawn(civ, type, p, .9); if (u) out.push(u); return u; };
  // a block of units: rows of `per` along the side axis, `gap` apart, starting `along` from the centre line
  const block = (civ, type, n, along, side, per, gap, out, back = 1) => {
    for (let i = 0; i < n; i++) {
      const r = Math.floor(i / per), c = i % per;
      put(civ, type, at(along - back * r * gap, side + (c - (Math.min(per, n - r * per) - 1) / 2) * gap), out);
    }
  };
  const mine = [], theirs = [], others = [];
  // yours (the -along side), front to back: tanks and IFVs in the centre, infantry on the wings, support behind
  block(me, 'tank', 24, -1.6, 0, 8, .62, mine);
  block(me, 'exo_infantry', 8, -3.6, 0, 8, .62, mine);
  block(me, 'rifle_squad', 10, -1.4, -5.2, 5, .75, mine);
  block(me, 'anti_armor', 6, -1.4, 5.0, 3, .75, mine);
  block(me, 'armored_car', 3, -2.4, 7.2, 3, .6, mine);
  block(me, 'mortar_team', 4, -5.2, -4.6, 4, .7, mine);
  block(me, 'sp_artillery', 4, -6.2, 0, 4, .8, mine);
  block(me, 'air_defense', 2, -5.2, 3.6, 2, .8, mine);
  block(me, 'repair_drone_team', 2, -7.4, 2.4, 2, .8, mine);   // 770aa89: the Repair Drone Team replaced the supply truck
  block(me, 'helicopter', 3, -4.4, -1.2, 3, .9, mine);
  // theirs (the +along side), the same mix facing back
  block(foe, 'tank', 18, 1.6, .4, 6, .62, theirs, -1);
  block(foe, 'rifle_squad', 10, 1.4, 5.0, 5, .75, theirs, -1);
  block(foe, 'anti_armor', 6, 1.4, -5.0, 3, .75, theirs, -1);
  block(foe, 'technical', 4, 2.6, -7.2, 4, .6, theirs, -1);
  block(foe, 'field_gun', 3, 4.4, 2.2, 3, .8, theirs, -1);
  block(foe, 'mortar_team', 3, 5.0, -2.6, 3, .7, theirs, -1);
  block(foe, 'missile_battery', 2, 6.4, 0, 2, .9, theirs, -1);
  block(foe, 'air_defense', 2, 5.2, 4.4, 2, .8, theirs, -1);
  block(foe, 'helicopter', 2, 4.2, -.6, 2, .9, theirs, -1);
  // a third side's company on the far flank, closing on the enemy (a third colour)
  if (third) {
    block(third, 'tank', 6, 2.2, 10.4, 3, .62, others, -1);
    block(third, 'mech_infantry', 3, 3.6, 10.4, 3, .62, others, -1);
    block(third, 'rifle_squad', 4, 1.4, 12.6, 2, .75, others, -1);
  }
  const yawMine = Math.atan2(dir.x, dir.z), yawTheirs = Math.atan2(-dir.x, -dir.z);
  for (const u of mine) { u.mode = 'guard'; u.yaw = yawMine; u.maxHp *= 3; u.hp = u.maxHp; }
  for (const u of [...theirs, ...others]) { u.mode = 'guard'; u.yaw = yawTheirs; u.maxHp *= 3; u.hp = u.maxHp; }
  // the facility level badges (UnitRenderer.RankBadges.cs): production facilities at levels 1, 2 and 3 on your base's open
  // pads (the motor works with two tank lines bought), so the badges can be judged against the menus
  const facilities = [];
  const pads = openSlots(game, home);
  for (const [k, [type, level]] of [['motor_works', 3], ['heavy_weapons', 2], ['depot', 1], ['airfield', 2], ['barracks', 3]].entries()) {
    if (k >= pads.length) break;
    const b = addFacility(game, me, home, type, pads[k], { instant: true });
    if (!b) continue;
    if (level > 1) setLevel(b, level);
    if (type === 'motor_works') b.ug = { tank: 1 };   // fb/upgrade1: one upgrade per unit
    facilities.push({ id: b.id, type, level, x: b.x, z: b.z });
  }
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbreadable', arena: tileAt(field.x, field.z), A: mine.map((u) => u.id), B: theirs.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, field, dir, mine: mine.map((u) => u.id), theirs: theirs.map((u) => u.id), others: others.map((u) => u.id), facilities },
    } },
  };
}
