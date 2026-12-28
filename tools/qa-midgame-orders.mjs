// QA mid-game orders (fb/qamove, 2026-12-28): the group-move failures players report happen in real matches, not on a
// clean field: armies spread over the map, half of them fighting, bases and rubble everywhere. This runs an all-AI match
// for --minutes (the save is cached), then takes seat 0 away from its AI and gives its army the orders a player gives,
// through ActionGame.command, measuring the same behaviour as tools/qa-group-moves.mjs:
//   orders  move / amove to the nearest enemy base, capture (objective move) of the nearest site we do not hold (no HQ,
//           as the client sends it), attack (the client's right-click on a visible enemy structure: the nearest one)
//   groups  army (every unit, as Ctrl+A), near<N> (the N units nearest our HQ), far<N> (the N furthest)
// Usage: node tools/qa-midgame-orders.mjs [--map=random --style=continents --seed=1529124093 --size=104 --seats=4 --teamSize=2]
//          [--minutes=12] [--groups=army,near50,far50] [--orders=move,amove,capture,attack] [--watch=60] [--sim=dir] [--trace] [--json=f]
import { pathToFileURL } from 'node:url';
import fs from 'node:fs';

const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const MAP = String(flags.map || 'random'), STYLE = String(flags.style || 'continents'), SEED = +(flags.seed ?? 1529124093);
const SEATS = +(flags.seats || 4), TEAM = +(flags.teamSize || 2), MIN = +(flags.minutes || 12), WATCH = +(flags.watch || 60);
const { MAP_CATALOG } = await import(SIM + 'mapCatalog.js');
globalThis.SE_MAP_SIZE = MAP === 'random' ? +(flags.size || 104) : MAP_CATALOG.find((m) => m.id === MAP).size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS } = await import(SIM + 'actionDefinitions.js');
const { dxBetween } = await import(SIM + 'actionNavigation.js');
const { serializeGame, restoreGame } = await import(SIM + 'persist.js');
const D = (a, b) => Math.hypot(dxBetween(a.x, b.x), b.z - a.z);

const cache = `D:/Projects/se_scratch/fb/qamove_mid_${MAP}_${STYLE}_${SEED}_${SEATS}_${MIN}.json`;
let save;
if (fs.existsSync(cache) && !flags.fresh) save = fs.readFileSync(cache, 'utf8');
else {
  const slots = Array.from({ length: SEATS }, () => ({ human: false, difficulty: 'adaptive' }));
  const g = new ActionGame({ id: 'qamid', seed: SEED, ...(MAP === 'random' ? { style: STYLE } : { map: MAP }), slots, teamSize: TEAM });
  const t0 = Date.now();
  for (let i = 0; i < MIN * 600; i++) { g.tick(); g.outbox.length = 0; }
  console.error(`simulated ${MIN} min in ${((Date.now() - t0) / 1000).toFixed(0)} s: ${g.units.size} units, ${g.buildings.size} buildings`);
  save = JSON.stringify(serializeGame(g));
  fs.writeFileSync(cache, save);
}

const GROUPS = String(flags.groups || 'army,near50,far50').split(','), ORDERS = String(flags.orders || 'move,amove,capture,attack').split(',');
function pick(g, kind) {
  const me = g.civs[0], hq = g.sites.find((s) => s.owner === 0 && s.hq) || g.sites[0];
  const all = [...g.units.values()].filter((u) => u.owner === 0 && u.hp > 0 && !u.auto && !ACTION_UNITS[u.type].drone && !u.inside);
  all.sort((a, b) => D(a, hq) - D(b, hq) || a.id - b.id);
  if (kind === 'army') return all.slice(0, 1024);
  const n = +kind.replace(/\D/g, '');
  return kind.startsWith('far') ? all.slice(-n) : all.slice(0, n);
}
function target(g, order, group) {
  const me = g.civs[0];
  let cx = 0, cz = 0; for (const u of group) { cx += u.x; cz += u.z; }
  const c = { x: cx / group.length, z: cz / group.length };
  const near = (list) => list.sort((a, b) => D(a, c) - D(b, c) || a.id - b.id)[0];
  if (order === 'capture') { const s = near(g.sites.filter((s) => !s.hq && s.owner !== 0 && !(s.owner >= 0 && g.allied(s.owner, 0)))); return s && { cmd: { c: 'capture', site: s.id }, at: s, r: s.radius }; }
  if (order === 'attack') { const b = near([...g.buildings.values()].filter((b) => b.hp > 0 && g.hostile(0, b.owner) && g.sees(me, b))); return b && { cmd: { c: 'attack', target: b.id }, at: b, r: 6 }; }
  const base = near(g.sites.filter((s) => s.hq && s.owner >= 0 && g.hostile(0, s.owner)));
  return base && { cmd: { c: 'move', point: { x: base.x, z: base.z }, ...(order === 'amove' && { attackMove: true }) }, at: base, r: 0 };
}

const out = [];
for (const kind of GROUPS) for (const order of ORDERS) {
  const g = restoreGame(JSON.parse(save));
  const me = g.civs[0];
  me.isAI = false; me.aiPlan = null; me.human = true;
  // --boost=N: N more mixed units spread round the sites we hold (a player's army, larger than the AI's at this point)
  if (flags.boost) {
    const mine = g.sites.filter((s) => s.owner === 0), roster = ['rifle_squad', 'tank', 'rifle_squad', 'mech_infantry', 'anti_armor', 'armored_car', 'mortar_team', 'helicopter', 'exo_infantry', 'field_gun'];
    for (let i = 0; i < +flags.boost && mine.length; i++) { const s = mine[i % mine.length]; g.spawn(me, roster[i % roster.length], s, 1.5 + (i % 7) * .45); }
    g.tick();
  }
  const group = pick(g, kind);
  if (!group.length) { console.log(kind, order, 'no units'); continue; }
  const t = target(g, order, group);
  if (!t) { console.log(kind, order, 'no target (none visible / none left)'); continue; }
  const ground = group.filter((u) => !ACTION_UNITS[u.type].air);
  const nav = g.nav, real = nav.route.bind(nav), fails = {};
  let routes = 0, failed = 0;
  nav.route = (a, b, d, ...rest) => { const mine = a?.owner === 0 && a.isUnit !== false && g.units.get(a.id) === a; if (mine) routes++; const p = real(a, b, d, ...rest); if (mine && !p && !d?.air) { failed++; const k = nav.lastFail || 'other'; fails[k] = (fails[k] || 0) + 1; } return p; };
  const busy = ground.filter((u) => u.target || u.attack || u.goal).length;
  const reply = g.command(0, { ...t.cmd, units: group.map((u) => u.id) });
  const start = new Map(ground.map((u) => [u.id, { x: u.x, z: u.z }]));
  const hasOrder = (u) => !!(u.goal || u.groupJob || u.attack || u.orders?.length || u.captureWait != null);
  const noOrder0 = ground.filter((u) => !hasOrder(u)).length;
  const dist0 = new Map(ground.map((u) => [u.id, D(u, t.at)]));
  const moved = new Map(), stalled5 = [];
  let ms = 0, noOrder3 = 0;
  for (let k = 1; k <= WATCH * 10; k++) {
    const a = process.hrtime.bigint(); g.tick(); g.outbox.length = 0; ms += Number(process.hrtime.bigint() - a) / 1e6;
    for (const u of ground) if (!moved.has(u.id) && u.hp > 0 && D(start.get(u.id), u) > .12) moved.set(u.id, k / 10);
    if (k === 30) noOrder3 = ground.filter((u) => u.hp > 0 && !hasOrder(u) && D(u, t.at) > (t.r || 4) + 3).length;
    if (k === 50) for (const u of ground) if (u.hp > 0 && !moved.has(u.id) && D(u, t.at) > (t.r || 4) + 3) stalled5.push(u);
  }
  nav.route = real;
  const live = ground.filter((u) => u.hp > 0), closer = live.filter((u) => D(u, t.at) < dist0.get(u.id) - 3 || D(u, t.at) < (t.r || 4) + 4).length;
  const in2 = ground.filter((u) => (moved.get(u.id) ?? 99) <= 2).length;
  const why = {};
  for (const u of stalled5) {
    const k = u.groupJob ? 'queued' : !hasOrder(u) ? 'noOrder' : u.attack && !u.goal ? 'attackNoPath' : u.goal && !u.path?.length ? 'goalNoPath' : u.target ? 'fighting' : u.routeWait != null ? 'routeWait' : 'heldWithPath';
    why[k] = (why[k] || 0) + 1;
  }
  if (flags.trace) for (const u of stalled5.slice(0, 25)) console.error(kind, order, u.id, u.type.padEnd(13), 'dist', D(u, t.at).toFixed(1), 'goal', !!u.goal, 'path', u.path?.length, 'attack', u.attack || 0, 'target', u.target || 0, 'mode', u.mode, 'blk', u.blocked, 'wait', u.routeWait, 'chaseFail', JSON.stringify(u.chaseFail), 'tile', u.tile);
  const r = { kind, order, units: ground.length, busy, reply: reply?.error ? 'ERR ' + reply.error : reply?.placed ?? 'ok', dist: +(ground.reduce((a, u) => a + dist0.get(u.id), 0) / ground.length).toFixed(1),
    start2s: +(in2 / ground.length).toFixed(3), noOrder: noOrder0, noOrder3s: noOrder3, stalled5s: stalled5.length, why, closer: +(closer / Math.max(1, live.length)).toFixed(3), lost: ground.length - live.length,
    routes, routeFail: failed, failRate: routes ? +(failed / routes).toFixed(3) : 0, fails, msTick: +(ms / (WATCH * 10)).toFixed(2) };
  out.push(r);
  console.log(JSON.stringify(r));
}
if (flags.json) fs.writeFileSync(String(flags.json), JSON.stringify(out, null, 1));
