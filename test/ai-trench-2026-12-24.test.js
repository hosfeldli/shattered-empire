// fb/aitrench (2026-12-24, user: "the AI still doesn't know how to use trenches, they never put troops in trenches").
// server/sim/aiTrenches.js: the AI mans the sections facing an attack on a base it defends, idle infantry step into a
// section near them (own, captured or neutral, if visible), and holders leave when they are flanked, outmatched or sent
// on an attack. actionAIWorks digs a short line at an attacked base that has none facing the attack.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_WRAP = false;
const { MAP_CATALOG } = await import('../server/sim/mapCatalog.js');
globalThis.SE_MAP_SIZE = MAP_CATALOG.find((m) => m.id === 'twin_rivers').size;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { centerOf, tileAt, distance } = await import('../server/sim/actionNavigation.js');
const { moveGroup } = await import('../server/sim/actionAIOps.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');
const T = await import('../server/sim/aiTrenches.js');

const create = (seed = 41) => new ActionGame({ id: 'trench-' + seed, seed, map: 'twin_rivers', slots: [{ human: true }, { human: true }] });

// open ground beside civ 1's base, the attack axis pointing at civ 0's base
function field(g) {
  g.tick();
  const home = g.sites.find((s) => s.owner === 1), foe = g.sites.find((s) => s.owner === 0);
  const dx = g.dx(home.x, foe.x), dz = foe.z - home.z, L = Math.hypot(dx, dz);
  const ux = dx / L, uz = dz / L, facing = Math.atan2(ux, uz);
  const ok = (m) => { for (let d = -1; d <= 6; d++) for (let s = -2; s <= 2; s++) if (!g.nav.canStand(m.x + ux * d + uz * s, m.z + uz * d - ux * s, ACTION_UNITS.rifle_squad)) return false; return true; };
  let M = null;
  for (const f of [.2, .25, .3, .35, .4, .45, .5, .55]) for (const sh of [0, 2, -2, 4, -4]) {
    const m = { x: home.x + ux * L * f + uz * sh, z: home.z + uz * L * f - ux * sh };
    if (!M && ok(m)) M = m;
  }
  assert.ok(M, 'open ground between the bases');
  const at = (d, side = 0) => ({ x: M.x + ux * d + uz * side, z: M.z + uz * d - ux * side });
  for (const c of g.civs) c.visible?.fill?.(1);
  return { M, at, facing };
}
function dig(g, at, owner, facing, n = 4, d = 1.5) {
  const tiles = new Set();
  for (let k = 0; k < n * 4 && tiles.size < n; k++) { const t = tileAt(at(d, (k / 4 - n / 2) * .9).x, at(d, (k / 4 - n / 2) * .9).z); if (t >= 0 && !g.fieldworks.has(t)) tiles.add(t); }
  for (const t of tiles) { const c = centerOf(t); g.fieldworks.set(t, { tile: t, x: c.x, z: c.z, owner, progress: 1, facing, hp: 100 }); }
  return [...tiles];
}
const squads = (g, civ, type, n, at, d) => { const out = []; for (let i = 0; i < n; i++) { const u = g.spawn(g.civs[civ], type, at(d, (i - n / 2) * .5), .2); if (u) out.push(u); } return out; };
const run = (g, n) => { for (let i = 0; i < n; i++) g.tick(); };

test('aitrench: a defended base fills the sections facing the attack with infantry, not those behind or with vehicles', () => {
  const g = create(); const { M, at, facing } = field(g);
  const front = dig(g, at, 1, facing, 4, 1.5);
  const rear = dig(g, at, 1, facing + Math.PI, 2, -1.5);
  const def = [...squads(g, 1, 'rifle_squad', 4, at, 0), ...squads(g, 1, 'engineer', 1, at, 0), ...squads(g, 1, 'scout_buggy', 1, at, 0)];
  const enemy = squads(g, 0, 'rifle_squad', 3, at, 9);
  const p = {};
  const holders = T.manDefence(g, g.civs[1], p, def, M, at(9), enemy, moveGroup);
  assert.ok(holders.size >= 3, `holders ${holders.size}`);
  for (const u of def) if (holders.has(u.id)) {
    assert.equal(ACTION_UNITS[u.type].move, 'infantry');
    assert.notEqual(u.type, 'engineer');
    assert.ok(front.includes(u.trenchPost.tile), 'posted to a section facing the attack');
    assert.ok(!rear.includes(u.trenchPost.tile));
  }
  assert.equal(p.trenchManned, holders.size);
  // they walk in and are on the fire step
  run(g, 200);
  const manned = def.filter((u) => holders.has(u.id) && T.inTrench(g, u));
  assert.ok(manned.length >= 3, `in trench ${manned.length}`);
  // a second pass keeps the same holders (no churn)
  const again = T.manDefence(g, g.civs[1], p, def, M, at(9), enemy, moveGroup);
  for (const id of holders) assert.ok(again.has(id));
});

test('aitrench: holders leave a flanked or outmatched post, and a drafted holder leaves at once', () => {
  const g = create(); const { M, at, facing } = field(g);
  dig(g, at, 1, facing, 3, 1.5);
  const def = squads(g, 1, 'rifle_squad', 3, at, 0);
  const p = {};
  const holders = T.manDefence(g, g.civs[1], p, def, M, at(9), [], moveGroup);
  assert.equal(holders.size, 3);
  run(g, 120);
  // an enemy behind the line (the fire step faces away from it)
  const behind = squads(g, 0, 'rifle_squad', 1, at, -.5);
  const kept = T.reviewPosts(g, g.civs[1], def, behind);
  assert.equal(kept.size, 0, 'flanked: every holder released');
  for (const u of def) assert.ok(u.trenchPost?.off > g.time, 'resting before it takes a post again');
  assert.equal(T.manDefence(g, g.civs[1], p, def, M, at(9), behind, moveGroup).size, 0, 'no new posts while resting');

  const g2 = create(); const f2 = field(g2);
  dig(g2, f2.at, 1, f2.facing, 2, 1.5);
  const few = squads(g2, 1, 'rifle_squad', 2, f2.at, 0);
  T.manDefence(g2, g2.civs[1], {}, few, f2.M, f2.at(9), [], moveGroup);
  const horde = squads(g2, 0, 'rifle_squad', 8, f2.at, 3.5);
  assert.equal(T.reviewPosts(g2, g2.civs[1], few, horde).size, 0, 'outmatched: released');

  const g3 = create(); const f3 = field(g3);
  dig(g3, f3.at, 1, f3.facing, 2, 1.5);
  const sq = squads(g3, 1, 'rifle_squad', 2, f3.at, 0);
  T.manDefence(g3, g3.civs[1], {}, sq, f3.M, f3.at(9), [], moveGroup);
  assert.equal(T.reviewPosts(g3, g3.civs[1], sq, [], new Set([sq[0].id])).size, 1, 'the drafted squad gives up its post');
  assert.equal(sq[0].trenchPost, null);
});

test('aitrench: idle infantry step into a visible section near them, including another side\'s or a neutral one', () => {
  const g = create(); const { at, facing } = field(g);
  dig(g, at, 0, facing, 2, 1.5); // the other side's line (captured ground, abandoned works)
  const idle = squads(g, 1, 'rifle_squad', 2, at, -.5);
  const busy = squads(g, 1, 'rifle_squad', 1, at, -.5);
  T.holdGround(g, g.civs[1], {}, [...idle, ...busy], [], new Set(busy.map((u) => u.id)), moveGroup);
  for (const u of idle) assert.ok(u.trenchPost?.tile >= 0, 'an idle squad took a post');
  assert.equal(busy[0].trenchPost ?? null, null, 'a squad on a job is left alone');
  run(g, 200);
  assert.ok(idle.filter((u) => T.inTrench(g, u)).length >= 1);
});

test('aitrench: an equal infantry attack on a manned line is held; the same troops in the open lose more', () => {
  const trial = (useTrench) => {
    const g = create(43); const { M, at, facing } = field(g);
    dig(g, at, 1, facing, 5, 1.5);
    const def = squads(g, 1, 'rifle_squad', 5, at, 0), att = squads(g, 0, 'rifle_squad', 5, at, 8);
    moveGroup(g, att, M, { mode: 'assault', urgent: true });
    const p = {};
    for (let s = 0; s < 1000; s++) {
      g.tick();
      if (s % 20) continue;
      const enemy = att.filter((u) => u.hp > 0);
      const holders = useTrench ? T.manDefence(g, g.civs[1], p, def.filter((u) => u.hp > 0), M, enemy[0] || at(9), enemy, moveGroup) : new Set();
      if (s % 80 === 0) moveGroup(g, def.filter((u) => u.hp > 0 && !holders.has(u.id) && !u.goal), at(1), { mode: 'assault', urgent: true });
      if (s % 100 === 0) moveGroup(g, enemy.filter((u) => !u.goal && !u.attack), M, { mode: 'assault', urgent: true });
    }
    const hp = (l) => l.reduce((n, u) => n + Math.max(0, g.units.get(u.id)?.hp || 0), 0) / l.reduce((n, u) => n + u.maxHp, 0);
    return { def: hp(def), att: hp(att) };
  };
  const open = trial(false), dug = trial(true);
  assert.ok(dug.def > open.def, `trench ${dug.def.toFixed(2)} vs open ${open.def.toFixed(2)}`);
  assert.ok(dug.def > dug.att, `the line holds: ${dug.def.toFixed(2)} vs ${dug.att.toFixed(2)}`);
});

test('aitrench: a trench post survives a save and restore', () => {
  const g = create(); const { M, at, facing } = field(g);
  dig(g, at, 1, facing, 1, 1.5);
  const [u] = squads(g, 1, 'rifle_squad', 1, at, 0);
  T.manDefence(g, g.civs[1], {}, [u], M, at(9), [], moveGroup);
  const back = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(back.units.get(u.id).trenchPost.tile, u.trenchPost.tile);
});

test('aitrench: a side the match has been decided against (minute 25 on, a rival 2.5 times as strong) stops holding trenches', () => {
  const g = create(); const { M, at, facing } = field(g);
  dig(g, at, 1, facing, 3, 1.5);
  const def = squads(g, 1, 'rifle_squad', 3, at, 0);
  const p = { adapt: { ratio: .3 } };
  assert.ok(T.manDefence(g, g.civs[1], p, def, M, at(9), [], moveGroup).size >= 2, 'early in the match it still holds');
  g.time = Math.max(g.time, 1600);
  assert.equal(T.beaten(g, p), true);
  assert.equal(T.manDefence(g, g.civs[1], p, def, M, at(9), [], moveGroup).size, 0);
  for (const u of def) assert.ok(!u.trenchPost, 'posts given up');
  p.adapt.ratio = .8;
  assert.equal(T.beaten(g, p), false, 'a close match plays as before');
});
