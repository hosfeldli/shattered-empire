// The Mire, second pass (mire2, 2026-12-28; server/sim/mireStrains.js, mireMutations.js, horde.js, hordeDirector.js;
// docs/blight/DESIGN.md §14). The user: "additional enemies and modifiers that make it more difficult and fun ... it's
// impossible to lose once you survive the 2nd round".
//  - new strains: the Bulwark (wards the mass round it), the Delver (tunnels to the rear and erupts), the Swarm (flies
//    over the walls; only anti-aircraft fire, autocannons and machine guns hit it well);
//  - mutations rolled per wave and announced at the breather, and a standing modifier from the lobby: fast tide,
//    armoured hides, night of the swarm, acid rain, splitting dead, double hives;
//  - the director's siege grade and the flank against a defence that loses nothing.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const S = await import('../server/sim/mireStrains.js');
const M = await import('../server/sim/mireMutations.js');
const { DIRECTOR } = await import('../server/sim/hordeDirector.js');
const { mireClear, mirePour, mireState } = await import('../server/sim/mire.js');
const { hordeWard } = await import('../server/sim/hordePacks.js');
const { weaponVs } = await import('../server/sim/weapons.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { damageActionTarget } = await import('../server/sim/actionCombat.js');
const { parseRules } = await import('../server/sim/matchRules.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');

const create = (seed = 5, rules = {}) => new ActionGame({ id: 'mire2', seed, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 9999, rules });
const step = (g, n = 1) => { for (let i = 0; i < n && !g.over; i++) { g.tick(); g.outbox.length = 0; } };
const events = (g, from, o) => g.events.filter((e) => e.i > from && e.k === 'horde' && (!o || e.o === o));
const town = (g) => [...g.buildings.values()].find((b) => b.owner === 0 && b.type === 'town');
const quiet = (g) => { for (const gr of g.horde.groups) gr.at = g.time + 1e6; };
const KI = Object.fromEntries(S.STRAIN_KINDS.map((k, i) => [k, i]));
/** Strains of kind k at (x, z), as a wave group's pool would bring them. */
function strainAt(g, k, x, z) {
  const h = g.horde, n0 = S.strainState(h).list.length, st = S.STRAIN_KINDS.map(() => 0);
  st[KI[k]] = 1;
  S.strainsSpawn(g, h, { x, z, st });
  const s = h.st.list[n0];
  assert.ok(s, `a ${k} was born`);
  const u = s.uid ? g.units.get(s.uid) : null;
  if (u) { u.x = x; u.z = z; u.tile = tileAt(x, z); s.tile = u.tile; s.ready = g.time; }
  return { s, u };
}
function unitAt(g, type, x, z) {
  const u = g.spawn(g.civs[0], type, town(g), 2);
  assert.ok(u, `${type} spawned`);
  u.x = x; u.z = z; u.tile = tileAt(x, z); u.orders = []; u.goal = null; u.path = [];
  return u;
}
/** Starts wave `wave` on the next tick with mutation bits `mu` (as the breather would have rolled them). */
function startAt(g, wave, mu = 0) {
  const h = g.horde;
  h.wave = wave - 1; h.phase = 'breather'; h.phaseEnd = g.time; h.mu = mu;
  step(g);
  assert.equal(h.wave, wave);
}

test('mutations roll by the rules: none early or on the breather wave, always on a surge, never the standing one or a repeat', () => {
  for (let seed = 1; seed < 40; seed++) {
    for (const w of [1, 2, 3]) assert.equal(M.mutationsFor(w, 'veteran', 'rolled', 0, 0, false, seed), 0, `none on wave ${w}`);
    for (const w of [11, 16, 21]) assert.equal(M.mutationsFor(w, 'veteran', 'rolled', 0, 0, false, seed), 0, `none on the breather wave ${w}`);
    for (const w of [5, 10]) assert.equal(M.mutKeys(M.mutationsFor(w, 'veteran', 'rolled', 0, 0, false, seed)).length, 1, `one on the surge ${w}`);
    assert.equal(M.mutKeys(M.mutationsFor(20, 'veteran', 'rolled', 0, 0, false, seed)).length, 2, 'two on a late surge');
    assert.equal(M.mutationsFor(20, 'veteran', 'off', 0, 0, false, seed), 0, 'off: none');
    assert.ok(M.mutationsFor(2, 'veteran', 'every', 0, 0, false, seed) > 0, 'every wave: from wave 2');
    const standing = M.MUT.acid, last = M.mutationsFor(9, 'veteran', 'every', standing, 0, false, seed);
    const b = M.mutationsFor(10, 'veteran', 'every', standing, last, false, seed);
    assert.ok(!(b & standing) && !(b & last), 'never the standing modifier or last wave\'s');
    for (const m of M.MUTATIONS) assert.ok(!(M.mutationsFor(m.from - 1, 'veteran', 'every', 0, 0, false, seed) & M.MUT[m.key]), `${m.key} not before wave ${m.from}`);
  }
  // over a run the rolled ones come about every other wave and use every kind
  const seen = new Set();
  let n = 0;
  for (let seed = 1; seed < 20; seed++) for (let w = 4; w <= 30; w++) { const b = M.mutationsFor(w, 'veteran', 'rolled', 0, 0, false, seed); if (b) n++; M.mutKeys(b).forEach((k) => seen.add(k)); }
  assert.equal(seen.size, M.MUTATIONS.length, 'every kind comes');
  assert.ok(n > 19 * 27 * .35 && n < 19 * 27 * .85, `rolled on ${n} of ${19 * 27} waves`);
});

test('the lobby rules: blightMutations and blightModifier are named choices; the standing modifier acts on every wave', () => {
  assert.deepEqual(parseRules({ blightMutations: 'every', blightModifier: 'acid' }), { blightMutations: 'every', blightModifier: 'acid' });
  assert.deepEqual(parseRules({ blightMutations: 'rolled', blightModifier: 'none' }), {}, 'defaults are not stored');
  assert.throws(() => parseRules({ blightModifier: 'lava' }), /Black Tide modifier/);
  const g = create(5, { blightModifier: 'hides', blightMutations: 'off' }), h = g.horde;
  assert.equal(h.mod, M.MUT.hides); assert.equal(h.mrule, 'off');
  step(g, 3); quiet(g);
  startAt(g, 3);
  const base = create(5), hb = base.horde;
  step(base, 3); quiet(base);
  startAt(base, 3);
  assert.ok(h.mHp > hb.mHp * (M.EFFECT.hides - .02), `armoured hides on wave 3 too: ${h.mHp} vs ${hb.mHp}`);
});

test('fast tide and armoured hides change the wave; night of the swarm brings the night and three times the swarms', () => {
  const g = create(), h = g.horde, b = create(), hb = b.horde;
  step(g, 3); step(b, 3);
  startAt(g, 8, M.MUT.fast | M.MUT.hides); startAt(b, 8, 0);
  assert.ok(Math.abs(h.mSpeed / hb.mSpeed - M.EFFECT.fast) < .01, 'faster');
  assert.ok(Math.abs(h.mHp / hb.mHp - M.EFFECT.hides) < .01, 'tougher');
  assert.ok(S.strainHp(h, 'brute', 8) > S.strainHp(hb, 'brute', 8) * (M.EFFECT.hides - .02), 'the strains too');
  assert.equal(h.mc, M.MUT.fast | M.MUT.hides, 'this wave\'s mutations');
  // the swarm night: planned at the breather, night with it; three times the swarms
  const s = create(), hs = s.horde;
  step(s, 3);
  hs.mc = M.MUT.swarm;
  const plain = (() => { const t = create(); return S.strainsFor(t.horde, 9, 2); })();
  const swarmed = S.strainsFor(hs, 9, 2);
  assert.ok(swarmed[KI.swarm] >= plain[KI.swarm] * 3 && swarmed[KI.swarm] > 0, `swarms ${swarmed[KI.swarm]} vs ${plain[KI.swarm]}`);
  assert.ok(S.strainsFor(hs, 4, 1)[KI.swarm] > 0, 'swarms from wave 4 on a swarm night');
  hs.wave = 7; hs.mc = 0; hs.mod = M.MUT.swarm; hs.phase = 'wave';
  hs.waveStart = s.time - 1e4; hs.waveLimit = 1;   // the wave ends: the breather plans the next
  mireClear(s, hs); hs.groups.length = 0;
  step(s, 2);
  assert.equal(hs.phase, 'breather'); assert.equal(hs.night, 1, 'the swarm night comes after dark');
});

test('double hives: twice the strains, and the wave comes down every open approach', () => {
  const g = create(), h = g.horde;
  const plain = S.strainsFor(h, 12, 2);
  h.mc = M.MUT.hives;
  const doubled = S.strainsFor(h, 12, 2);
  for (const k of ['brute', 'spitter', 'bulwark']) assert.ok(doubled[KI[k]] >= Math.min(Math.ceil(plain[KI[k]] * M.EFFECT.hives), S.STRAINS[k].max), `${k} ${doubled[KI[k]]} vs ${plain[KI[k]]}`);
  const lane = new ActionGame({ id: 'lanes', seed: 3, objective: 'horde', map: 'last_bastion', slots: [{ human: true }, { human: false, difficulty: 'brutal' }], hordePrep: 9999 });
  const hl = lane.horde;
  assert.ok(hl.lanes.length >= 2, 'a lane map');
  step(lane, 3);
  hl.wave = 5; hl.phase = 'wave'; hl.waveStart = lane.time - 1e4; hl.waveLimit = 1; hl.groups.length = 0; mireClear(lane, hl);
  for (const L of hl.lanes) L.opens = 1;
  hl.mod = M.MUT.hives;
  step(lane, 2);
  assert.equal(hl.phase, 'breather');
  assert.equal(hl.next.length, hl.lanes.length, 'every open lane is announced');
});

test('acid rain wears every structure during the wave, never under its floor; nothing without it', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  startAt(g, 7, M.MUT.acid); quiet(g);
  // no engineers: they would repair the wear (which is the counter to acid rain)
  for (const [id, u] of [...g.units]) if (u.owner === 0) g.units.delete(id);
  const b = town(g), works = [...g.buildings.values()].filter((x) => x.owner === 0);
  const hp0 = new Map(works.map((x) => [x.id, x.hp]));
  step(g, 300);   // 30 s
  let worn = 0;
  for (const x of works) if (g.buildings.has(x.id)) { if (x.hp < hp0.get(x.id)) worn++; assert.ok(x.hp >= Math.floor(x.maxHp * M.ACID.floor), 'never under the floor'); }
  assert.ok(worn >= works.length * .8, `${worn} of ${works.length} worn`);
  // one pass: the headquarters loses a third of the share a structure does
  b.hp = b.maxHp; h.acidAt = 0; M.mutationStep(g, h);
  assert.equal(b.maxHp - b.hp, Math.max(1, Math.round(b.maxHp * M.ACID.perSecond * .33)), 'the headquarters wears slower');
  const c = create(), hc = c.horde;
  step(c, 3); quiet(c); startAt(c, 7, 0); quiet(c);
  for (const [id, u] of [...c.units]) if (u.owner === 0) c.units.delete(id);
  const t = town(c);
  t.hp = t.maxHp; hc.acidAt = 0; M.mutationStep(c, hc);
  assert.equal(t.hp, t.maxHp, 'no wear without acid');
});

test('splitting dead: a fallen brute splits into two half brutes and spills three times the tar', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 8; h.mc = M.MUT.split;
  const b = town(g);
  const { u } = strainAt(g, 'brute', b.x + 7, b.z + 7);
  const shooter = unitAt(g, 'rifle_squad', b.x + 3, b.z + 3);
  const e0 = g.eventSeq;
  damageActionTarget(g, u, shooter, 1e6, 'atgun');
  step(g);
  const halves = h.st.list.filter((s) => s.k === 'brute' && s.half);
  assert.equal(halves.length, 2, 'two half brutes');
  for (const s of halves) assert.ok(g.units.get(s.uid).maxHp < u.maxHp * .5, 'each a smaller one');
  const die = events(g, e0, 'strain').find((e) => e.ty === 'die');
  assert.ok(die.f >= S.STRAINS.brute.spill * 2, `spilled ${die.f}`);
  // a half brute does not split again
  for (const s of halves) damageActionTarget(g, g.units.get(s.uid), shooter, 1e6, 'atgun');
  step(g);
  assert.equal(h.st.list.filter((s) => s.k === 'brute').length, 0, 'halves stay dead');
});

test('a bulwark wards the mass round it: knots near it take a fraction of every hit; far ones and its death end it', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 8;
  const b = town(g);
  const { u } = strainAt(g, 'bulwark', b.x + 9, b.z + 2);
  step(g);
  assert.equal(h.ward.length, 2, 'its position is the ward');
  assert.equal(hordeWard(g, { x: u.x + 1, z: u.z }), S.STRAINS.bulwark.wardMul, 'warded beside it');
  assert.equal(hordeWard(g, { x: u.x + 6, z: u.z }), 1, 'not far from it');
  // a real knot: pour the mass round it and let the field build its knots
  mirePour(g, h, u.x + .8, u.z, 400, 1.5);
  const shooter = unitAt(g, 'rifle_squad', b.x + 4, b.z + 1);
  step(g, 12);
  const knot = [...g.units.values()].find((k) => k.type === 'blight_mire' && Math.hypot(k.x - u.x, k.z - u.z) < 2);
  if (knot) {
    const hp = knot.hp;
    damageActionTarget(g, knot, shooter, 30, 'mg');
    const warded = hp - knot.hp;
    h.ward.length = 0;
    const hp2 = knot.hp;
    damageActionTarget(g, knot, shooter, 30, 'mg');
    assert.ok(warded < (hp2 - knot.hp) * .75 || hp2 - knot.hp === 0, `warded ${warded} vs ${hp2 - knot.hp}`);
  }
  // small arms barely hurt the bulwark; anti-tank fire does
  const rb = (() => { const h0 = u.hp; damageActionTarget(g, u, shooter, 40, 'rifle'); return h0 - u.hp; })();
  const ab = (() => { const h0 = u.hp; damageActionTarget(g, u, shooter, 40, 'atgun'); return h0 - u.hp; })();
  assert.ok(ab > rb * 2.5, `anti-tank ${ab} vs rifle ${rb}`);
  damageActionTarget(g, u, shooter, 1e6, 'atgun');
  step(g);
  assert.equal(h.ward.length, 0, 'the ward falls with it');
});

test('a delver tunnels to the rear with no unit, trembles, then surfaces with a pool of the Mire beside its goal', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 9;
  const b = town(g);
  const { s } = strainAt(g, 'delver', b.x + 22, b.z + 4);
  assert.equal(s.uid, 0, 'under the ground: no unit');
  assert.ok(s.tgt > 0, 'a goal behind the line');
  const e0 = g.eventSeq, d0 = Math.hypot(s.ax - s.hx, s.az - s.hz);
  step(g, 30);
  assert.ok(Math.hypot(s.ax - s.hx, s.az - s.hz) < d0 - 3, 'it tunnels toward its goal');
  assert.ok(S.strainsWire(g, h)?.length === 1, 'on the wire while it digs');
  let rise = null, erupt = null;
  for (let i = 0; i < 400 && !erupt; i++) { step(g); for (const e of events(g, e0, 'strain')) { if (e.ty === 'rise' && !rise) rise = { ...e, at: g.time }; if (e.ty === 'erupt' && !erupt) erupt = { ...e, at: g.time }; } }
  assert.ok(rise && erupt, 'it trembles, then erupts');
  assert.ok(erupt.at - rise.at >= S.STRAINS.delver.rise - .15, 'the tremor first');
  const goal = g.buildings.get(s.tgt) || b;
  assert.ok(Math.hypot(erupt.bx - goal.x, erupt.bz - goal.z) < 3, 'beside its goal');
  assert.ok(erupt.f > 0 && s.uid > 0 && g.units.has(s.uid), 'its unit and the pool');
  assert.equal(S.strainsWire(g, h), undefined, 'off the wire once up');
});

test('a swarm flies straight over the line at the rear and eats it; only AA, autocannons and machine guns hurt it well', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 8;
  const b = town(g);
  const { u } = strainAt(g, 'swarm', b.x + 9, b.z + 6);
  assert.ok(u.altitude > 0, 'it flies');
  const hp0 = b.hp;
  for (let i = 0; i < 150; i++) step(g);
  assert.ok(Math.hypot(u.x - b.x, u.z - b.z) < 2.5, 'over its target');
  assert.ok(b.hp < hp0, 'it eats it');
  const def = ACTION_UNITS.blight_swarm;
  assert.ok(def.lowair, 'a low flier');
  assert.equal(weaponVs('cannon', def), 0, 'tank guns cannot target it');
  assert.ok(weaponVs('airburst', def) > 0 && weaponVs('flak', def) > 0 && weaponVs('autocannon', def) > 0, 'anti-aircraft fire can');
  const shooter = unitAt(g, 'rifle_squad', b.x + 2, b.z + 2);
  const hr = (() => { const h0 = u.hp; damageActionTarget(g, u, shooter, 40, 'rifle'); return h0 - u.hp; })();
  const hm = (() => { const h0 = u.hp; damageActionTarget(g, u, shooter, 40, 'mg'); return h0 - u.hp; })();
  assert.ok(hm > hr * 3, `machine guns ${hm} vs rifles ${hr}`);
});

test('the siege grade rises while the defence loses nothing and falls when it bleeds; it adds strains and a flank', () => {
  const g = create(), h = g.horde;
  step(g, 3);
  const d = h.dir;
  d.sg = 0;
  for (let w = 4; w < 9; w++) { quiet(g); mireClear(g, h); h.groups.length = 0; d.lossV = 0; d.dmgV = 0; startAt(g, w); }
  assert.ok(d.sg >= 3, `grade ${d.sg} after waves without loss`);
  const hi = S.strainsFor(h, 10, 2);
  const g0 = create(), lo = S.strainsFor(g0.horde, 10, 2);
  assert.ok(hi.reduce((a, b) => a + b, 0) > lo.reduce((a, b) => a + b, 0), `more strains at grade ${d.sg}`);
  const sg = d.sg;
  quiet(g); mireClear(g, h); h.groups.length = 0;
  d.lossV = d.p0 * d.tgt * (DIRECTOR.sgDown + 1); d.dmgV = d.lossV;
  startAt(g, 9);
  assert.equal(d.sg, sg - 1, 'a bleeding defence lowers it');
});

test('the flank: on a lane map part of the main body comes down another open lane, on the wire as it rises', () => {
  const g = new ActionGame({ id: 'flank', seed: 4, objective: 'horde', map: 'last_bastion', slots: [{ human: true }, { human: false, difficulty: 'brutal' }], hordePrep: 9999 });
  const h = g.horde, notes = [];
  const notify = g.notify.bind(g);
  g.notify = (c, text, extra) => { notes.push(text); notify(c, text, extra); };
  step(g, 3);
  for (const L of h.lanes) L.opens = 1;
  h.next = [0];
  startAt(g, 7);
  assert.ok(h.fk >= 0 && !h.cur.includes(h.fk), `a flank lane ${h.fk} off the announced ${h.cur}`);
  const flank = h.groups.filter((gr) => gr.flank);
  assert.ok(flank.length > 0 && flank.every((gr) => gr.ln === h.fk), 'its groups');
  const e0 = g.eventSeq;
  for (let i = 0; i < 600 && !events(g, e0, 'flank').length; i++) step(g);
  assert.equal(events(g, e0, 'flank').length, 1, 'the flank is told once');
  assert.ok(!notes.some((t) => /coming round through/.test(t)), 'with no text notice');
});

test('the new strains and the mutations are saved: a restored match continues identically', () => {
  const g = create(), h = g.horde;
  step(g, 3); quiet(g);
  h.wave = 9; h.mc = M.MUT.acid | M.MUT.split; h.mu = M.MUT.fast; h.phase = 'wave'; h.waveStart = g.time; h.waveLimit = 1e4;
  const b = town(g);
  strainAt(g, 'bulwark', b.x + 6, b.z + 3);
  strainAt(g, 'delver', b.x + 20, b.z - 4);
  strainAt(g, 'swarm', b.x + 8, b.z - 6);
  mirePour(g, h, b.x + 5, b.z + 2, 300, 1.5);
  step(g, 9);
  const r = restoreGame(JSON.parse(JSON.stringify(serializeGame(g))));
  assert.deepEqual(r.horde.st, h.st, 'the strains\' state is saved');
  assert.equal(r.horde.mc, h.mc); assert.equal(r.horde.mu, h.mu);
  assert.equal(stateHash(r), stateHash(g));
  step(g, 60); step(r, 60);
  assert.equal(stateHash(r), stateHash(g), 'the same match after the restore');
});
