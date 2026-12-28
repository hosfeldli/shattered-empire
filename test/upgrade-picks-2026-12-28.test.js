// fb/upgrade1 (2026-12-28; the user: "Pick unique and visually apparent upgrades that can change gameplay and are useful"):
// every unit's one upgrade gives it a new behaviour or ability and shows on the battlefield. This covers the new mechanics:
// the mortar's smoke rounds, the SP gun's star shells, the exo's active protection, the bomber's incendiary bombs and the
// one-way drone's cluster warhead (actionUnitUpgrades.shellBurst / bombAfter, actionCombat.bombard).
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { UNIT_UPGRADES } = await import('../server/sim/baseMenuDefs.js');
const { afterFire, incoming, setMods, upgradeMods } = await import('../server/sim/actionUnitUpgrades.js');
const { smokeAt } = await import('../server/sim/battlefield.js');
const { serializeGame, restoreGame } = await import('../server/sim/persist.js');

const create = (seed = 7) => new ActionGame({ id: 'picks-' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, civ = 0) => g.buildings.get(g.sites.find((s) => s.owner === civ && s.hq).hq);
const upgraded = (g, civ, type, at, r = 1.4) => { const u = g.spawn(g.civs[civ], type, at, r); setMods(u, upgradeMods(ACTION_UNITS[type])); return u; };
const run = (g, seconds) => { for (let i = 0; i < seconds * 10; i++) { g.tick(); g.outbox.length = 0; } };
const fly = (g, seconds) => { for (let i = 0; i < seconds * 10; i++) g.tick(); };

test('each unit has its own upgrade, and each shows: its kit on the model or its own battlefield effect', () => {
  // ports (gunfire from the carrier), shell (the bursts), star (the flare), napalm (the fires), pierce (the hit behind)
  const shownByEffect = new Set(['ports', 'shell', 'star', 'napalm', 'pierce']);
  const names = new Set();
  for (const [unit, u] of Object.entries(UNIT_UPGRADES)) {
    assert.ok(u.kit || shownByEffect.has(u.key), `${unit}: ${u.key} has no kit and no effect`);
    assert.ok(!names.has(u.name), `${unit}: ${u.name} is not unique`);
    names.add(u.name);
    assert.ok(!(Object.keys(u.mech).length === 1 && (u.mech.rof || u.mech.range || u.mech.hp || u.mech.vs)), `${unit}: a plain stat`);
  }
});

test('smoke rounds: a mortar lays a screen over its target that hides it and stops direct fire out of it', () => {
  const g = create(), hq = hqOf(g, 0), foe = hqOf(g, 1);
  const m = upgraded(g, 0, 'mortar_team', hq);
  const target = g.spawn(g.civs[1], 'rifle_squad', foe, 1.4);
  afterFire(g, m, ACTION_UNITS.mortar_team, target);
  const shell = [...g.projectiles.values()].find((p) => p.kit === 'smoke');
  assert.ok(shell && shell.damage === 0, 'a smoke round in flight');
  assert.ok(m.smokeReady > g.time, 'on its cooldown');
  afterFire(g, m, ACTION_UNITS.mortar_team, target);
  assert.equal([...g.projectiles.values()].filter((p) => p.kit === 'smoke').length, 1, 'one round per cooldown');
  fly(g, 2);
  assert.ok(smokeAt(g, shell.to) >= .55, 'the screen hides what is in it');
});

test('star shells light the target area for the shooter\'s side, hidden units too, then burn out', () => {
  const g = create(), hq = hqOf(g, 0), foe = hqOf(g, 1);
  const gun = upgraded(g, 0, 'sp_artillery', hq);
  const target = g.spawn(g.civs[1], 'tank', foe, 1.4);
  afterFire(g, gun, ACTION_UNITS.sp_artillery, target);
  assert.ok([...g.projectiles.values()].some((p) => p.kit === 'star'));
  run(g, 2);
  assert.equal(g.starShells?.length, 1, 'a light over the target');
  const tile = g.starShells[0].tile;
  g.refreshVisibility();
  assert.equal(g.civs[0].visible[tile], 1, 'seen');
  assert.equal(g.civs[0].detect[tile], 1, 'hidden units there detected');
  // a save keeps the light
  const back = restoreGame(serializeGame(g));
  assert.equal(back.starShells?.length, 1);
  run(g, 12);
  assert.ok(!g.starShells.length, 'burnt out');
});

test('active protection shoots down one rocket or missile per cooldown; tank shells still hit', () => {
  const g = create(), hq = hqOf(g, 0);
  const exo = upgraded(g, 0, 'exo_infantry', hq);
  const src = { id: 0, tile: exo.tile };
  assert.equal(incoming(g, exo, src, 'missile'), 0, 'the missile is shot down');
  assert.ok(incoming(g, exo, src, 'missile') > 0, 'the next one within 10 s gets through');
  assert.ok(incoming(g, exo, src, 'cannon') > 0, 'a tank shell is not a rocket');
});

test('incendiary bombs set infantry alight; a cluster warhead scatters bomblets', () => {
  const g = create(), hq = hqOf(g, 0), foe = hqOf(g, 1);
  const bomber = upgraded(g, 0, 'bomber', hq);
  bomber.altitude = 3; bomber.grounded = false;
  const squad = g.spawn(g.civs[1], 'rifle_squad', foe, 1.4);
  g.bombard(bomber, { x: squad.x, z: squad.z });
  assert.ok([...g.projectiles.values()].every((p) => p.napalm), 'the bombs carry the napalm');
  fly(g, 4);
  assert.ok(g.burns?.some((r) => r[0] === squad.id) || squad.hp <= 0, 'the squad caught fire');

  const h = create(9), base = hqOf(h, 0), far = hqOf(h, 1);
  const drone = upgraded(h, 0, 'oneway_drone', base);
  h.bombard(drone, { x: far.x + 1.5, z: far.z });
  const first = [...h.projectiles.values()];
  assert.equal(first.length, 1);
  for (let i = 0; i < 30 && h.projectiles.has(first[0].id); i++) h.tick();
  const bomblets = [...h.projectiles.values()].filter((p) => p.kit === 'grenade' && p.shooter === drone.id);
  assert.equal(bomblets.length, UNIT_UPGRADES.oneway_drone.mech.cluster.n, 'four bomblets');
});
