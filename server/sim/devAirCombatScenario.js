// ------------------------------------------------------------------ 'fbaircombat' (aircombat, 2026-12-28)
// The air combat captures (user: "Improve the flight patterns and effectiveness of bombers to line up a bombing run. All AA
// should launch small missiles that are fast, but easily avoided with flares or chaff"). A sandbox in three parts:
//  - bomb: a column of the other side's tanks (holding fire, kept alive and in place) on open ground out from your
//    headquarters, and your bomber ordered to Strike it: it lines up on the column's long axis, opens its bay and walks a
//    stick along it.
//  - flares: the other side's mobile air defense out on the other heading, and your fighter jet patrolling over it with a
//    dispenser that always fools (charges and spoof forced up): every infrared missile meets flares and veers off.
//  - chaff: the other side's AA Battery at its own base, and your helicopter circling over it, the same: every radar SAM
//    meets chaff.
// The client (GameBootstrap.FeedbackShots.cs, group 'aircombat'; tools/fb-shots.mjs --scenario=aircombat) frames each.
import { isWater, T } from './constants.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { centerOf, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { constructDefense } from './actionBases.js';
import { addDevTask } from './devFeedbackScenario.js';

const ALWAYS = { flares: { cooldown: 2.5, charges: 999, spoof: 1 } };

export function stageAirCombat(game) {
  const me = game.civs[0];
  const foe = game.civs.find((c) => c && c.id !== me.id && !c.horde);
  if (!foe) return { error: 'fbaircombat needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 3); foe.age = Math.max(foe.age, 3);
  foe.res = { materials: 20000, energy: 20000 };
  const home = game.sites.find((s) => s.owner === me.id && s.hq), base = game.sites.find((s) => s.owner === foe.id && s.hq);
  if (!home || !base) return { error: 'No bases to stage on.' };
  const w = game.world;
  const dry = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] < T.MOUNTAIN; };
  const stand = (p) => game.nav.canStand(p.x, p.z, ACTION_UNITS.tank);
  const put = (civ, type, p) => { for (const r of [.05, .3, .6, 1, 1.5]) { const u = game.spawn(civ, type, p, r); if (u) return u; } return null; };
  // the column: 7 tanks .5 apart along heading d, 6-9 out from the HQ, all on dry standing ground
  let best = null;
  for (let a = 0; a < 24 && !best; a++) for (const r of [7, 8, 6, 9]) {
    const ang = a / 24 * Math.PI * 2, d = { x: Math.cos(ang), z: Math.sin(ang) };
    const c = { x: wrapX(home.x + d.x * r), z: home.z + d.z * r };
    const pts = [-3, -2, -1, 0, 1, 2, 3].map((k) => ({ x: wrapX(c.x - d.z * k * .5), z: c.z + d.x * k * .5 }));
    if (pts.every((p) => dry(p) && stand(p))) { best = { c, d, pts }; break; }
  }
  if (!best) { const c = { x: wrapX(home.x + 7), z: home.z }; best = { c, d: { x: 1, z: 0 }, pts: [-3, -2, -1, 0, 1, 2, 3].map((k) => ({ x: c.x, z: c.z + k * .5 })) }; }
  const { c, d, pts } = best;
  const colYaw = Math.atan2(-d.z, d.x);   // the column faces along its own line
  const column = pts.map((p) => put(foe, 'tank', p)).filter(Boolean);
  for (const u of column) Object.assign(u, { mode: 'guard', stance: 'holdFire', yaw: colYaw });
  const bomber = put(me, 'bomber', { x: home.x, z: home.z });
  if (bomber) game.command(me.id, { c: 'airMission', mission: 'strike', units: [bomber.id], point: { x: c.x, z: c.z } });
  // the flares range: a mobile air defense on the opposite heading, the jet patrolling over it
  // (the first standing spot 5.5-7 out, starting opposite the column and swinging round, so it is on land)
  let f = null;
  for (let k = 0; k < 24 && !f; k++) for (const r of [6.5, 5.5, 7]) {
    const ang = Math.atan2(-d.z, -d.x) + (k % 2 ? 1 : -1) * Math.ceil(k / 2) * Math.PI / 12;
    const p = { x: wrapX(home.x + Math.cos(ang) * r), z: home.z + Math.sin(ang) * r };
    const away = dxBetween(home.x, p.x) * dxBetween(home.x, base.x) + (p.z - home.z) * (base.z - home.z) < 0;   // (off the helicopter's way to the foe base)
    if (stand(p) && away && Math.hypot(dxBetween(p.x, c.x), p.z - c.z) > 5) { f = p; break; }
  }
  f ||= { x: wrapX(home.x - d.x * 6.5), z: home.z - d.z * 6.5 };
  const aa = put(foe, 'air_defense', f);
  if (aa) Object.assign(aa, { mode: 'guard' });
  const jet = put(me, 'jet_fighter', { x: home.x, z: home.z });
  if (jet) { jet.mods = { ...ALWAYS }; jet.stance = 'holdFire'; game.command(me.id, { c: 'airMission', mission: 'patrol', units: [jet.id], point: f, radius: 1.6 }); }
  // the chaff range: an AA Battery at the other side's base, a helicopter circling over it
  let battery = null;
  const tiles = [];
  for (let t = 0; t < w.owner.length; t++) if (w.owner[t] === foe.id) { const q = centerOf(t), r = distance(q, base); if (r > 2.6 && r < 5.2) tiles.push([r, t]); }
  tiles.sort((p, q) => p[0] - q[0] || p[1] - q[1]);
  for (const [, t] of tiles) {
    const q = centerOf(t), yaw = Math.atan2(q.x - base.x, q.z - base.z);
    if (constructDefense(game, foe, 'aa_battery', q, true, yaw).error) continue;
    const r = constructDefense(game, foe, 'aa_battery', q, false, yaw);
    const b = r.building ? game.buildings.get(r.building) : null;
    if (!b) continue;
    Object.assign(b, { done: true, progress: 1, hp: b.maxHp, state: 'operational' });
    battery = b; break;
  }
  const heli = put(me, 'helicopter', { x: home.x, z: home.z });
  if (heli) {
    heli.mods = { ...ALWAYS }; heli.stance = 'holdFire';   // (it flies on to the battery instead of fighting the air defense on the way)
    const over = battery || base;
    game.command(me.id, { c: 'airMission', mission: 'patrol', units: [heli.id], point: { x: over.x, z: over.z }, radius: 1.4 });
  }
  // a second helicopter attacks the column's lead tank: its rockets and ATGMs (the 'easier to track' captures)
  const striker = column.length ? put(me, 'helicopter', { x: home.x, z: home.z }) : null;
  if (striker) game.command(me.id, { c: 'attack', target: column[0].id, units: [striker.id] });
  // the column and the launchers stay put and alive; the aircraft too (they are under fire for the whole capture)
  const spots = new Map([...column, aa].filter(Boolean).map((u) => [u.id, { x: u.x, z: u.z }]));
  addDevTask(game, { name: 'fbaircombat', every: 1, phase: 0, budget: 5, deferrable: false, fn: () => {
    for (const u of [...column, aa, bomber, jet, heli, striker]) {
      if (!u || game.units.get(u.id) !== u) continue;
      u.hp = Math.max(u.hp, u.maxHp * .9);
      const s = spots.get(u.id);
      if (s && Math.hypot(dxBetween(u.x, s.x), u.z - s.z) > .4) { u.x = s.x; u.z = s.z; u.tile = tileAt(s.x, s.z); u.goal = null; u.path = []; u.orders = []; }
    }
    if (battery && game.buildings.get(battery.id) === battery) battery.hp = Math.max(battery.hp, battery.maxHp * .9);
    // the bomber comes round for another pass while the capture runs (a Strike is one pass)
    if (bomber && game.units.get(bomber.id) === bomber && !bomber.grounded && bomber.airOrder?.kind === 'return' && (bomber.airRuns || 0) < 3) {
      bomber.airRuns = 0;
      game.command(me.id, { c: 'airMission', mission: 'strike', units: [bomber.id], point: { x: c.x, z: c.z } });
    }
  } });
  game.refreshVisibility();
  const pt = (u) => u ? { id: u.id, x: u.x, z: u.z } : null;
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbaircombat', arena: tileAt(c.x, c.z), A: [bomber, jet, heli, striker].filter(Boolean).map((u) => u.id), B: column.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, column: c, row: { x: -d.z, z: d.x }, bomber: pt(bomber),
        flares: f, aa: pt(aa), jet: pt(jet), battery: pt(battery), base: { id: base.id, x: base.x, z: base.z }, heli: pt(heli), striker: pt(striker) },
    } },
  };
}
