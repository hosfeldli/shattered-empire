// BLIGHT survival mode (objective 'horde', docs/gameplay-overhaul/HORDE_MODE.md): wave scaling, infection,
// determinism with save/restore mid-wave, the live-creature cap at high waves, the snapshot wire and the outcome.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
globalThis.SE_RELIEF = 0;   // fb/infra: seed-tuned Mire scenarios (hive spots, open ground by the map edge) keep the ground without the relief pass
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');
const H = await import('../server/sim/hordeDefs.js');
const { PROFILE } = await import('../server/sim/horde.js');
const { MIRE, mireClear, mirePour } = await import('../server/sim/mire.js');
const { wormClear } = await import('../server/sim/mireWorm.js');

// (blightmaps 2026-12-29: a random Blight map now uses the Blight world generator; these mechanics tests keep the map they were
// measured on, the 'open' layout this seed drew before: test/blight-maps.test.js covers the generator)
const create = (extra = {}) => new ActionGame({ id: 'horde', seed: 7, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 15, mapGen: { layout: 'open' }, ...extra });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const creatures = (g) => [...g.units.values()].filter((u) => u.owner === g.horde.civ && u.type !== 'blight_hive' && u.type !== 'blight_heart');

test('scaling (2026-12-14 horde rework): the body count grows without bound; health barely, damage not at all; speed levels off', () => {
  let last = 0;
  for (const w of [1, 2, 5, 10, 20, 50, 100, 200]) {
    const s = H.hordeScale(H.hordeLevel(w)), pts = H.wavePoints(w, 1);
    assert.ok(pts > last, `wave ${w} brings more bodies than the one before`);
    assert.ok(s.hp >= 1 && s.hp <= 1.5 && s.dmg === 1, 'flat strength: health at most x1.5, damage flat');
    assert.ok(s.speed >= 1 && s.speed < 1.2, 'speed approaches +20%');
    last = pts;
  }
  // 20 x wave^1.75 for one Veteran player (blight round 2): wave 1 20, wave 10 ~1,125, wave 20 ~3,780, wave 40 ~12,700
  assert.equal(H.wavePoints(1, 1), 20);
  assert.ok(Math.abs(H.wavePoints(10, 1) - 1125) < 5 && Math.abs(H.wavePoints(20, 1) - 3783) < 5 && Math.abs(H.wavePoints(40, 1) - 12724) < 10);
  assert.equal(H.wavePoints(5, 3), Math.round(20 * 5 ** 1.75 * 2.1), 'co-op: x(1 + 0.55 per extra player)');
  assert.equal(H.hordeLevel(5, 720), H.hordeLevel(5, 0), 'no time pressure any more');
  assert.equal(H.hordeScale(H.hordeLevel(10)).hp, 1.1);
  assert.equal(H.breatherSeconds(1), H.HORDE.breather.first);
  assert.ok(H.breatherSeconds(10) < H.breatherSeconds(2));
  assert.equal(H.breatherSeconds(500), H.HORDE.breather.min);
  assert.ok(!H.isSurge(0) && !H.isSurge(4) && H.isSurge(5) && H.isSurge(30), 'a surge every fifth wave');
});

test('a horde match: The Blight is the last civ, alone on its team, with hives far from the players', () => {
  const g = create({ slots: [{ human: true }, { human: false }] });
  const blight = g.civs[g.horde.civ];
  assert.equal(blight.horde, true);
  assert.equal(g.horde.civ, g.civs.length - 1);
  assert.deepEqual(g.civs.filter((c) => !c.horde).map((c) => c.team), [0, 0]);
  assert.ok(g.horde.hives.length >= 2);
  for (const v of g.horde.hives) for (const b of g.buildings.values()) assert.ok(Math.hypot(v.x - b.x, v.z - b.z) > 15, 'hive away from bases');
  assert.ok(g.units.get(g.horde.hives[0].id)?.type === 'blight_hive');
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.equal(msg.horde.w, 0);
  assert.equal(msg.horde.ph, 0);   // prep
  assert.equal(msg.horde.hv.length, g.horde.hives.length);
});

test('waves arrive, creatures hunt the base, and a cleared wave pays a supply drop', () => {
  const g = create();
  run(g, 160);
  assert.equal(g.horde.wave, 1);
  assert.equal(g.horde.phase, 'wave');
  run(g, 60);
  const live = creatures(g);
  assert.ok(live.length > 0);
  // they move toward the players
  const hq = [...g.buildings.values()].find((b) => b.type === 'town');
  const before = live.map((u) => Math.hypot(u.x - hq.x, u.z - hq.z));
  // (2026-12-19: 50 -> 130 ticks; denser world-gen puts woods on this seed's approach, and the Mire flows slower through forest)
  run(g, 130);
  const after = live.filter((u) => g.units.has(u.id)).map((u) => Math.hypot(u.x - hq.x, u.z - hq.z));
  assert.ok(after.reduce((a, b) => a + b, 0) / after.length < before.reduce((a, b) => a + b, 0) / before.length - 1, 'the wave closes in');
  // clear the wave by hand: the breather starts and every player is paid
  const res = g.civs[0].res.materials;
  for (const u of creatures(g)) { u.hp = 0; g.units.delete(u.id); }
  mireClear(g, g.horde);   // the Mire's field (the default roster) goes with them
  g.horde.groups.length = 0;
  run(g, 2);
  assert.equal(g.horde.phase, 'breather');
  assert.equal(g.horde.stats.cleared, 1);
  assert.ok(g.civs[0].res.materials >= res + H.HORDE.supply.materials);
});

test('infection: infantry the Mire kills rise again and pour back into the field', () => {
  const g = create({ hordePrep: 9999 });
  const squad = [...g.units.values()].find((u) => u.owner === 0 && u.type === 'rifle_squad');
  const h = g.horde;
  h.mDmg = 6;   // a hard-hitting mass, so the squad falls quickly
  let infected = 0, risen = 0;
  run(g, 600, (i) => {
    if (i % 20 === 0 && g.units.has(squad.id)) mirePour(g, h, squad.x, squad.z, 600, 3);
    for (const e of g.events) if (e.k === 'horde' && e.i > (g.lastSeen || 0)) { if (e.o === 'infect') infected++; if (e.o === 'rise') risen += e.d; }
    g.lastSeen = g.eventSeq;
    return !(risen >= 1 && !g.units.has(squad.id));
  });
  assert.ok(!g.units.has(squad.id), 'the squad was overrun');
  assert.ok(infected >= 1 && risen >= 1, `infected ${infected}, risen ${risen}`);
  assert.ok(h.stats.risen >= 1);
  assert.ok(creatures(g).every((u) => u.type === 'blight_mire'), 'no husks: the fallen rise as the Mire');
});

test('determinism: two runs match, and a save restored mid-wave continues identically', () => {
  const a = create(), b = create();
  run(a, 230); run(b, 230);
  assert.equal(a.horde.phase, 'wave');
  assert.equal(stateHash(a), stateHash(b));
  const restored = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.equal(stateHash(restored), stateHash(a));
  assert.equal(restored.horde.wave, a.horde.wave);
  run(a, 150); run(restored, 150);
  assert.equal(stateHash(restored), stateHash(a), 'restored match diverged');
  assert.equal(restored.horde.stats.score, a.horde.stats.score);
});

test('performance: wave 50 holds the live body budget and the knot limit and keeps the step cheap', () => {
  const g = create({ slots: [{ human: true }, { human: true }] });
  const h = g.horde;
  h.wave = 49; h.phaseEnd = g.time + .1;
  // a defended base keeps the fight going
  for (const hq of [...g.buildings.values()].filter((b) => b.type === 'town')) for (let i = 0; i < 25; i++) g.spawn(g.civs[hq.owner], 'tank', hq, 1.4 + (i % 8) * .3);
  PROFILE.on = true; PROFILE.creatures.length = 0; PROFILE.field.length = 0;
  let worst = 0;
  run(g, 450, () => { worst = Math.max(worst, creatures(g).length); for (const b of g.buildings.values()) if (b.type === 'town') b.hp = b.maxHp; });
  PROFILE.on = false;
  assert.equal(h.wave, 50);
  assert.ok(worst <= MIRE.knotCap, `live knots ${worst} <= ${MIRE.knotCap}`);
  // (risings may overshoot by a few: their bodies come from dying ones)
  assert.ok(h.stats.peak <= h.cap + 60, `live bodies ${h.stats.peak} <= budget ${h.cap}`);
  assert.ok(h.stats.peak >= 2000, `the wave fields a big horde (${h.stats.peak} bodies)`);
  const sorted = [...PROFILE.creatures].sort((x, y) => x - y), median = sorted[Math.floor(sorted.length / 2)];
  // generous: CI and busy machines; a quiet machine measures ~0.5 ms
  assert.ok(median < 15, `creature step median ${median.toFixed(2)} ms`);
});

test('the run ends when every player has fallen, with a summary for the defeat screen', () => {
  const g = create();
  run(g, 200);
  const sent = [];
  g.civs[0].alive = false;
  g.checkVictory();
  assert.equal(g.over, true);
  assert.equal(g.winner.civ, g.horde.civ);
  assert.match(g.winner.how, /Overrun on wave \d+/);
  assert.equal(g.winner.horde.wave, g.horde.wave);
  assert.ok(Number.isFinite(g.winner.horde.score));
  void sent;
});

test('a creature type never appears in any training list', async () => {
  const { ACTION_BUILDINGS, ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
  for (const t of H.HORDE_TYPES) {
    assert.ok(ACTION_UNITS[t]?.auto, t);
    for (const b of Object.values(ACTION_BUILDINGS)) assert.ok(!(b.trains || []).includes(t), t);
  }
});

test('New Skirmish / Watch AI: the format sets the co-op squad (1v1 solo, 2v2 one ally, up to four)', async () => {
  const { MatchManager } = await import('../server/matches.js');
  const mm = new MatchManager({ info() {}, warn() {}, error() {} }, null);
  const seats = (mode, format) => mm.create({ mode, format, ruleset: 'action-v2', objective: 'horde', name: 'T' }).slots.map((s) => s.human ? 'H' : 'A').join('');
  assert.equal(seats('ai', '1v1'), 'H');
  assert.equal(seats('ai', '2v2'), 'HA');
  assert.equal(seats('ai', '4v4'), 'HAAA');
  assert.equal(seats('ai', 'ffa3'), 'HAA');
  assert.equal(seats('ai', 'ffa6'), 'HAAAAA');   // mire2: a player count up to eight
  assert.equal(seats('observe', '2v2'), 'AA');
  assert.equal(mm.create({ mode: 'ai', format: '1v1', ruleset: 'action-v2', objective: 'horde', name: 'T' }).objective, 'horde');
});

// ------------------------------------------------------------------ 2026-12-12: modes, tiers, specials (docs/blight/DESIGN.md)

test('rules: Blight mode, difficulty and outbreak are named choices; defaults are dropped; bad values refused', async () => {
  const { parseRules, normalizeRules, describeRules } = await import('../server/sim/matchRules.js');
  assert.deepEqual(parseRules({ blightMode: 'holdout', blightDifficulty: 'nightmare' }), { blightMode: 'holdout', blightDifficulty: 'nightmare' });
  assert.deepEqual(parseRules({ blightMode: 'survival', blightDifficulty: 'veteran', blightOutbreak: 'off' }), {});
  assert.throws(() => parseRules({ blightMode: 'zombies' }), /Black Tide mode must be one of/);
  assert.equal(normalizeRules({ blightOutbreak: 'high' }).blightOutbreak, 'high');
  assert.match(describeRules({ blightMode: 'purge' }), /Black Tide: mode purge/);
});

test('difficulty tiers: harder tiers bring bigger budgets, tougher creatures, a higher cap and a better score', () => {
  const tiers = ['recruit', 'veteran', 'nightmare', 'apocalypse'].map((k) => H.difficultyOf(k));
  for (let i = 1; i < tiers.length; i++) {
    assert.ok(tiers[i].budget > tiers[i - 1].budget && tiers[i].hp >= tiers[i - 1].hp && tiers[i].cap >= tiers[i - 1].cap);
    assert.ok(H.capFor(4, tiers[i]) >= H.capFor(4, tiers[i - 1]));
  }
  assert.ok(H.capFor(8) <= H.HORDE.capMax && H.capFor(4) > H.capFor(1), 'the cap grows with the squad, bounded');
  assert.ok(H.scoreMultiplier('apocalypse') > H.scoreMultiplier('veteran'));
});

test('Holdout: clearing The Tide (the last wave) wins the match for the squad', () => {
  const g = create({ rules: { blightMode: 'holdout', blightDifficulty: 'recruit' } });
  const h = g.horde;
  assert.equal(h.mode, 'holdout');
  assert.equal(h.final, H.BLIGHT_MODES.holdout.waves.recruit);
  h.wave = h.final - 1; h.phaseEnd = g.time + .1;
  run(g, 3);
  assert.equal(h.wave, h.final);
  assert.ok(h.waveLimit > 1e8, 'The Tide has no time limit');
  // clear the wave by hand (broodsacs spill crawlers when they die: keep clearing)
  run(g, 40, () => { for (const u of creatures(g)) { u.hp = 0; g.units.delete(u.id); } mireClear(g, h); wormClear(g, h); h.groups.length = 0; h.risings.length = 0; });
  assert.equal(g.over, true);
  assert.equal(g.winner.civ, 0);
  assert.equal(g.winner.horde.won, true);
  assert.match(g.winner.how, /Tide/);
});

test('Purge: the Heart is shielded while hives live; burning everything wins', () => {
  const g = create({ rules: { blightMode: 'purge' } });
  const h = g.horde;
  assert.ok(h.heart > 0, 'a Heart of the Blight');
  const heart = g.units.get(h.heart);
  assert.equal(heart.type, 'blight_heart');
  const hives = h.hives.filter((v) => !v.heart);
  assert.ok(hives.length >= H.BLIGHT_MODES.purge.hives);
  run(g, 1);
  const hp0 = heart.hp;
  heart.hp -= 1000;
  run(g, 1);
  assert.ok(hp0 - heart.hp <= 1000 * .3, `shielded: took ${hp0 - heart.hp}`);
  for (const v of hives) { const u = g.units.get(v.id); u.hp = 0; g.units.delete(u.id); }
  run(g, 2);
  assert.equal(h.hives.filter((v) => !v.heart).length, 0);
  h.wave = Math.max(1, h.wave);
  heart.hp = 0; g.units.delete(heart.id);
  run(g, 25);
  assert.equal(g.over, true);
  assert.equal(g.winner.horde.won, true);
  assert.match(g.winner.how, /purged/);
});

test('Versus: teams are kept and the last team standing wins', () => {
  const g = create({ teamSize: 1, slots: [{ human: true }, { human: false }], rules: { blightMode: 'versus' } });
  const teams = g.civs.filter((c) => !c.horde).map((c) => c.team);
  assert.notEqual(teams[0], teams[1], 'each player on their own side');
  assert.equal(g.horde.teams.length, 2);
  run(g, 5);
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.equal(msg.horde.md, 3);
  assert.equal(msg.horde.vs.length, 2);
  g.civs[1].alive = false;
  g.checkVictory();
  assert.equal(g.over, true);
  assert.equal(g.winner.civ, 0);
});

test('Outbreak: The Blight joins a domination match as a third party and never decides it', () => {
  const g = new ActionGame({ id: 'ob', seed: 7, style: 'pangaea', objective: 'domination', slots: [{ human: true }, { human: false }], rules: { blightOutbreak: 'high' }, hordePrep: 20 });
  const h = g.horde;
  assert.ok(h && h.mode === 'outbreak' && h.outbreak === 'high');
  assert.equal(h.hives.length, 0, 'no hives before the outbreak');
  run(g, 700);
  assert.ok(h.hives.length >= 1, 'hives erupted');
  assert.ok(h.wave >= 1, 'a first wave');
  g.checkVictory();
  assert.ok(!g.over || g.winner.civ !== h.civ, 'The Blight never wins a domination match');
});

test('the rot: a deterministic organic edge, the same rule the client draws; a burned hive recedes', async () => {
  const { rotJitter } = await import('../server/sim/horde.js');
  for (const t of [0, 1, 77, 5000]) { const j = rotJitter(t); assert.ok(j >= -1 && j < 1); assert.equal(rotJitter(t), j); }
  const g = create();
  const h = g.horde, v = h.hives[0], u = g.units.get(v.id);
  u.hp = 0; g.units.delete(u.id);
  run(g, 2);
  assert.ok(h.receding.length >= 1, 'the rot recedes instead of vanishing');
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.ok(msg.horde.hv.some((r) => r[5] === 2), 'receding rot is on the wire');
  run(g, 260);
  assert.equal(h.receding.length, 0, 'and is gone after a while');
});
