// blightcore (2026-12-22, docs/blight/DESIGN.md §9): the wave director, the Blight army limit and Survival's finish line.
//  - the director sizes a co-op wave from the defenders' strength, inside the curve's floor and ceiling; it learns from
//    what each wave cost (more after a cheap wave, less after a bloody one); it is saved with the horde state and a
//    restored match continues identically; Versus keeps the plain curve;
//  - the army limit against the Blight: by era, tier and players; production waits at the limit;
//  - Survival ends with the relief wave (per tier: 20 / 30 / 35 / 40): holding it to its end wins; 'endless' goes on past
//    it and the run stays won; Holdout keeps its own count and The Tide.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const H = await import('../server/sim/hordeDefs.js');
const D = await import('../server/sim/hordeDirector.js');
const { armyCapacity, train } = await import('../server/sim/actionProduction.js');
const { parseRules } = await import('../server/sim/matchRules.js');

const create = (extra = {}) => new ActionGame({ id: 'director', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999, ...extra });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { g.tick(); g.outbox.length = 0; if (each?.(i) === false) break; } };
const diff = H.difficultyOf('veteran');
// the wave stays in the ground (its groups never come due): the squad survives it untouched, the wave runs to its limit
const hold = (g) => () => { for (const gr of g.horde.groups) gr.at = g.time + 999; };

test('director: strength counts the army, works and structures at health, and the income', () => {
  const g = create(), h = g.horde;
  const s0 = D.strengthOf(g, h);
  assert.ok(s0.army > 0 && s0.structs > 0, 'the starting army and base count');
  const u = [...g.units.values()].find((v) => v.owner === 0 && !v.auto);
  u.hp = u.maxHp / 2;
  const s1 = D.strengthOf(g, h);
  assert.ok(s1.army < s0.army, 'a hurt unit counts at its health');
  h.dir.inc = 10;
  assert.equal(D.strengthOf(g, h).income, 10 * D.DIRECTOR.incomeHorizon);
});

test('director: a wave grows with the defence, inside the curve floor and ceiling', () => {
  const g = create(), h = g.horde;
  const curve = 2000;
  const n0 = D.directorSize(g, h, curve, 12, 20, diff, false, false);
  h.dir.inc = 400;   // a far stronger squad (income counts as strength)
  const n1 = D.directorSize(g, h, curve, 12, 20, diff, false, false);
  assert.ok(n1 > n0, `${n1} > ${n0}`);
  const ph = D.phaseOf(12);
  assert.ok(n0 >= Math.floor(curve * D.DIRECTOR.floor * ph * D.timePressure(20)) && n1 <= curve * D.DIRECTOR.ceil * ph + 1);
  h.dir.inc = 1e7;
  assert.ok(D.directorSize(g, h, curve, 12, 20, diff, false, false) <= curve * D.DIRECTOR.ceil * ph + 1, 'never past the ceiling');
  // the surge is the heaviest wave of its cycle, the wave after it the lightest
  assert.ok(D.phaseOf(10) > D.phaseOf(9) && D.phaseOf(11) < D.phaseOf(12));
});

test('director: it learns: a wave that cost nothing brings a bigger one, a bloody one a smaller one', () => {
  const g = create(), h = g.horde, d = h.dir;
  const size = () => { d.p0 = 10000; d.n0 = 3000; d.ph = 1; d.tgt = .08; return D.directorSize(g, h, 2000, 13, 25, diff); };
  d.lossV = 0; d.dmgV = 0;
  size();
  const cheap = d.c;
  // mire2: a wave that cost almost nothing (under a quarter of the target) grows faster: upFast
  assert.ok(Math.abs(cheap - .3 * D.DIRECTOR.upFast) < .01, `untouched: x${D.DIRECTOR.upFast} (${cheap})`);
  d.lossV = 5000; d.dmgV = 5000;   // half the defence lost
  size();
  assert.ok(Math.abs(d.c - .3 * D.DIRECTOR.down) < .01, `bloody: x${D.DIRECTOR.down} (${d.c})`);
  assert.equal(d.log.length, 2);
  // the target pressure rises with the wave and the minutes, and with the tier
  assert.ok(D.targetPressure(25, 40, diff) > D.targetPressure(10, 15, diff));
  assert.ok(D.targetPressure(20, 30, H.difficultyOf('apocalypse')) > D.targetPressure(20, 30, H.difficultyOf('recruit')));
});

test('director: the Mire striking a defender counts as loss; a wave start resets the measure', () => {
  const g = create(), h = g.horde;
  const u = [...g.units.values()].find((v) => v.owner === 0 && !v.auto);
  const before = u.hp;
  u.hp = 0;
  D.directorLoss(h, u, before, 0);
  assert.ok(h.dir.lossV > 0 && h.dir.dmgV > 0);
  h.phaseEnd = g.time + .1;
  run(g, 3);
  assert.equal(h.wave, 1);
  assert.equal(h.dir.lossV, 0);
  assert.ok(h.dir.last && h.dir.last.n === h.waveTotal, 'the director sized wave 1');
});

test('director: deterministic, saved with the horde state; a restored match continues identically', () => {
  const play = () => { const g = create({ hordePrep: 20 }); run(g, 900); return g; };
  const a = play(), b = play();
  assert.equal(stateHash(a), stateHash(b), 'same seed, same run');
  assert.deepEqual(a.horde.dir, b.horde.dir);
  const saved = serializeGame(a);
  const r = restoreGame(JSON.parse(JSON.stringify(saved)));
  assert.deepEqual(r.horde.dir, a.horde.dir);
  run(a, 300); run(r, 300);
  assert.equal(stateHash(r), stateHash(a));
});

test('director: the next wave is previewed between waves on the wire; Versus keeps the plain curve', () => {
  const g = create({ hordePrep: 15 }), h = g.horde;
  run(g, 120);
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.ok(msg.horde.nx > 0, 'next wave size in the prep');
  assert.ok(msg.horde.wv === 30, 'Survival shows its relief wave');
  const v = create({ teamSize: 1, slots: [{ human: true }, { human: false }], rules: { blightMode: 'versus' }, hordePrep: 5 });
  assert.equal(D.directed(v.horde), false);
  run(v, 80);
  assert.equal(v.horde.dir.last, null, 'not sized by the director');
});

test('army limit: by era, tier and players; production waits at the limit', () => {
  assert.equal(H.blightArmyLimit(2, 'veteran', 1), 360);
  assert.ok(H.blightArmyLimit(2, 'recruit', 1) > 360 && H.blightArmyLimit(2, 'apocalypse', 1) < 360);
  assert.ok(H.blightArmyLimit(0, 'veteran', 1) < H.blightArmyLimit(1, 'veteran', 1));
  assert.ok(H.blightArmyLimit(2, 'veteran', 8) < 360 && H.blightArmyLimit(2, 'veteran', 8) >= 360 * H.BLIGHT_ARMY.minShare - 10);
  const g = create(), civ = g.civs[0];
  const cap = armyCapacity(g, civ);
  assert.equal(cap.limit, H.blightArmyLimit(civ.age, 'veteran', 1));
  const b = [...g.buildings.values()].find((x) => x.owner === 0 && x.type === 'town');
  civ.res.materials = 1e6; civ.res.energy = 1e6;
  // fill the limit, then ask for one more: it is queued and waits on capacity
  const free = cap.limit - cap.used;
  const r = train(g, civ, [b.id], 'militia', Math.min(40, Math.ceil(free / 2) + 1));
  assert.ok(r.reply);
  run(g, 4000);
  const after = armyCapacity(g, civ);
  assert.ok(after.used <= after.limit, `${after.used} <= ${after.limit}`);
});

test('Survival: the relief wave per tier; holding it to its end wins the run', () => {
  assert.deepEqual(parseRules({ blightMode: 'endless' }), { blightMode: 'endless' });
  for (const [k, w] of Object.entries(H.BLIGHT_MODES.survival.relief)) assert.equal(create({ rules: { blightDifficulty: k } }).horde.final, w);
  const g = create({ rules: { blightDifficulty: 'recruit' } }), h = g.horde;
  assert.equal(h.mode, 'survival');
  h.wave = h.final - 1; h.phaseEnd = g.time + .1;
  run(g, 3);
  assert.equal(h.wave, h.final);
  assert.equal(h.waveLimit, H.BLIGHT_MODES.survival.reliefSeconds, 'the last stand has a timer: the relief column');
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.ok(msg.horde.rl > 0 && msg.horde.rl <= H.BLIGHT_MODES.survival.reliefSeconds);
  const score = h.stats.score;
  run(g, H.BLIGHT_MODES.survival.reliefSeconds * 10 + 20, hold(g));
  assert.equal(g.over, true);
  assert.equal(g.winner.horde.won, true);
  assert.match(g.winner.how, /relief column/);
  assert.ok(h.stats.score >= score + H.BLIGHT_MODES.survival.reliefScore * H.scoreMultiplier('recruit'));
});

test('Endless: the relief wave is banked as a win and the waves go on; falling later stays a won run', () => {
  const g = create({ rules: { blightMode: 'endless', blightDifficulty: 'recruit' } }), h = g.horde;
  assert.equal(h.mode, 'survival');
  assert.equal(h.endless, 1);
  h.wave = h.final - 1; h.phaseEnd = g.time + .1;
  const fin = h.final;
  run(g, 3);
  run(g, H.BLIGHT_MODES.survival.reliefSeconds * 10 + 20, hold(g));
  assert.equal(g.over, false, 'the run goes on');
  assert.equal(h.relieved, fin);
  assert.equal(h.final, 0);
  assert.equal(h.phase, 'breather');
  g.civs[0].alive = false;
  g.checkVictory();
  assert.equal(g.over, true);
  assert.equal(g.winner.horde.won, true);
  assert.equal(g.winner.horde.mode, 'endless');
  assert.match(g.winner.how, /Relieved on wave/);
});

test('Holdout stays distinct: its own count, The Tide has no timer and must be cleared', () => {
  const g = create({ rules: { blightMode: 'holdout' } }), h = g.horde;
  assert.equal(h.final, H.BLIGHT_MODES.holdout.waves.veteran);
  assert.ok(h.final < H.BLIGHT_MODES.survival.relief.veteran);
  h.wave = h.final - 1; h.phaseEnd = g.time + .1;
  run(g, 3);
  assert.ok(h.waveLimit > 1e8);
  run(g, 2000);
  assert.ok(!(g.over && g.winner?.horde?.won), 'The Tide is not won by waiting');
});

// blightatmo (2026-12-22): night waves. The director picks them (hordeDirector.nightFor), the breather announces them,
// they are saved (h.night) and sent on the wire ('nt'); presentation only.
test('night waves: never early, never the breather wave or two running, always the finale; a surge is likelier', () => {
  assert.equal(D.nightFor(3, 'veteran', false, false, 0), false, 'not before wave 4');
  assert.equal(D.nightFor(11, 'veteran', false, false, 0), false, 'the breather wave after a surge is daylight');
  assert.equal(D.nightFor(8, 'veteran', false, true, 0), false, 'never two nights running');
  assert.equal(D.nightFor(20, 'recruit', true, true, .99), true, 'the finale comes after dark');
  let surge = 0, plain = 0;
  for (let i = 0; i < 1000; i++) { const f = i / 1000; if (D.nightFor(10, 'veteran', false, false, f)) surge++; if (D.nightFor(8, 'veteran', false, false, f)) plain++; }
  assert.ok(surge > plain && plain > 0 && surge < 1000, `surge ${surge} > plain ${plain}`);
  let tough = 0;
  for (let i = 0; i < 1000; i++) if (D.nightFor(8, 'apocalypse', false, false, i / 1000)) tough++;
  assert.ok(tough > plain, 'the hard tiers see more nights');
});

test('night waves: decided as the breather starts, on the wire, saved and restored; off in Versus', () => {
  const g = create({ hordePrep: 5 }), h = g.horde;
  run(g, 120, () => h.phase !== 'wave');
  assert.equal(h.phase, 'wave');
  assert.equal(h.night, 0, 'wave 1 is by day');
  // the wave before the last stand: the last stand comes after dark
  h.wave = h.final - 1; h.groups.length = 0; h.waveStart = g.time - h.waveLimit - 1;   // its time is up
  run(g, 1);
  assert.equal(h.phase, 'breather');
  assert.equal(h.night, 1);
  const msg = g.snapshots(0, true).find(([id]) => id === 0)[1];
  assert.equal(msg.horde.nt, 1, 'on the wire through the breather');
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.equal(r.horde.night, 1, 'saved');
  assert.equal(stateHash(r), stateHash(g));
  const v = create({ teamSize: 1, slots: [{ human: true }, { human: false }], rules: { blightMode: 'versus' }, hordePrep: 5 });
  run(v, 120, () => v.horde.phase !== 'wave');
  v.horde.wave = 9; v.horde.groups.length = 0; v.horde.waveStart = v.time - v.horde.waveLimit - 1;
  run(v, 1);
  assert.equal(v.horde.night, 0, 'Versus waves are not directed');
});
