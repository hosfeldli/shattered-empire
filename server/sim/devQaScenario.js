// QA staging (fb/qamove, 2026-12-28; sandbox only, dev). Key 'fbqa': the behavioural UI round drives a real player build
// with real mouse and keyboard input (tools/qa-ui-round.ps1), so the field must hold still until it is given orders:
//  - your army of 120 (rifles, anti-armour, mortars, tanks, carriers, cars, field guns, eight helicopters and four fighter
//    jets) standing in a block on open ground beside your headquarters, idle, holding fire;
//  - an enemy squad and a guard post 20 to the east as targets (invulnerable, holding fire), nothing else on the field.
// The reply's A is empty, so the client's sandbox stager orders nothing (GameBootstrap.StageBattle).
import { ACTION_UNITS } from './actionDefinitions.js';
import { dxBetween, wrapX } from './actionNavigation.js';
import { constructDefense } from './actionBases.js';

const ROSTER = ['rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'anti_armor', 'armored_car', 'rifle_squad', 'tank', 'mortar_team', 'rifle_squad', 'exo_infantry', 'scout_buggy', 'rifle_squad', 'tank', 'field_gun'];

export function stageQa(game) {
  const me = game.civs[0], foe = game.civs.find((c) => c.id !== me.id && game.hostile(me.id, c.id) && !c.horde);
  const home = game.sites.find((s) => s.owner === me.id && s.hq);
  if (!home || !foe) return { error: 'fbqa needs your base and a rival.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.res = { materials: 50000, energy: 50000 }; me.age = Math.max(me.age, 3);
  // open ground beside the headquarters: the direction with the most standable samples out to 12
  const tank = ACTION_UNITS.tank;
  let best = null, score = -1;
  for (let k = 0; k < 16; k++) {
    const a = k * Math.PI / 8, d = { x: Math.cos(a), z: Math.sin(a) };
    let n = 0;
    for (let r = 4; r <= 12; r += .5) for (const s of [-2, 0, 2]) if (game.nav.canStand(wrapX(home.x + d.x * r - d.z * s), home.z + d.z * r + d.x * s, tank)) n++;
    if (n > score) { score = n; best = d; }
  }
  const c = { x: wrapX(home.x + best.x * 7), z: home.z + best.z * 7 }, ids = [], cols = 12;
  for (let i = 0; i < 108; i++) {
    const r = Math.floor(i / cols), col = i % cols, side = (col - (cols - 1) / 2) * .6, back = -r * .6;
    const p = { x: wrapX(c.x + best.x * back - best.z * side), z: c.z + best.z * back + best.x * side };
    const u = game.spawn(me, ROSTER[i % ROSTER.length], p, .02) || game.spawn(me, ROSTER[i % ROSTER.length], p, .4);
    if (u) { u.stance = 'holdFire'; u.yaw = Math.atan2(best.x, best.z); ids.push(u.id); }
  }
  for (let i = 0; i < 12; i++) {
    const u = game.spawn(me, i < 8 ? 'helicopter' : 'jet_fighter', home, 2.2 + i * .2);
    if (u) { u.stance = 'holdFire'; ids.push(u.id); }
  }
  const t = { x: wrapX(c.x + best.x * 20), z: c.z + best.z * 20 };
  const squad = game.spawn(foe, 'rifle_squad', game.nav.nearest(t, ACTION_UNITS.rifle_squad, 3) || t, .1);
  if (squad) { squad.hp = squad.maxHp = 1e6; squad.stance = 'holdFire'; squad.mode = 'guard'; }
  const post = constructDefense(game, foe, 'guard_post', { x: wrapX(t.x + 2), z: t.z + 2 }, false, 0);
  const pb = post?.id && game.buildings.get(post.id);
  if (pb) { pb.done = true; pb.progress = 1; pb.hp = pb.maxHp = 1e6; pb.state = 'operational'; }
  game.refreshVisibility();
  // the in-player checks (-fb-shots with -battle fbqa, GameBootstrap.QaChecks.cs): the two free sites nearest the army for a
  // Shift-queued capture pair, and the army itself for the select-like-units check
  const D = (a, b) => Math.hypot(dxBetween(a.x, b.x), a.z - b.z);
  const free = game.sites.filter((s) => !s.hq && s.owner < 0).sort((a, b) => D(a, c) - D(b, c)).slice(0, 2).map((s) => s.id);
  const qa = { army: ids, centre: c, target: t, squad: squad?.id || 0, post: pb?.id || 0, sites: free };
  return { reply: { t: 'ack', scenario: { name: 'fbqa', arena: home.tile, A: [], B: [], qa, fb: qa } } };
}
