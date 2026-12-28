// fb/cinecam (2026-12-28): the end-of-match recap. The match report's recap timeline (first contact, eliminations, heavy
// strikes, income curves, AI intents with a place; matchReport.js) and the deterministic director that cuts it into a
// 45-90 s story in chapters (matchRecap.js directRecap). No external service: the same report gives the same recap.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { directRecap, turningPoint, verbify, RECAP } = await import('../server/sim/matchRecap.js');
const { reportState, reportStep, reportWire, noteBattle, noteCapture, noteFall } = await import('../server/sim/matchReport.js');
const { WEAPON_KEYS } = await import('../server/sim/weapons.js');

const names = { 0: 'Ashfall', 1: 'The Iron Front', 2: 'Red Pact' };
const ctx = (winner = { civ: 0, name: 'Ashfall', how: 'Military Domination' }) => ({ names, teams: { 0: 0, 1: 1, 2: 2 }, winner, placeOf: (k) => 'Hex ' + k });

/** A 30-minute two-sided report: Ashfall behind until minute 17, then ahead for good; battles, captures, a fall. */
function report() {
  const step = 20, n = 91, end = 1800;
  const a = [], b = [];
  for (let i = 0; i < n; i++) { const t = i * step; a.push(t < 1000 ? 2000 + t : 3000 + (t - 1000) * 3); b.push(t < 1000 ? 2600 + t * 1.2 : Math.max(300, 3800 - (t - 1000) * 3)); }
  return {
    v: 2, step, end, army: [{ c: 0, v: a }, { c: 1, v: b }], econ: [{ c: 0, v: a.map((x) => x / 5) }, { c: 1, v: b.map((x) => x / 5) }],
    battles: [
      { t: 300, e: 360, n: 'Signal Point', o: [0, 1], l: { 0: 4, 1: 3 }, s: 9, k: 120, so: -1 },
      { t: 640, e: 760, n: 'River Ford', o: [0, 1], l: { 0: 14, 1: 6 }, s: 25, k: 300, so: 0 },
      { t: 990, e: 1080, n: 'Old Mill', o: [0, 1], l: { 0: 5, 1: 21 }, s: 30, k: 410, so: 1 },
      { t: 1500, e: 1600, n: 'Iron Gate', o: [0, 1], l: { 0: 9, 1: 30 }, s: 40, k: 700, so: 1 },
    ],
    caps: [
      { t: 90, o: 0, p: -1, n: 'Dawn Hill', b: 1, k: 50 }, { t: 120, o: 1, p: -1, n: 'East Yard', b: 1, k: 60 },
      { t: 1090, o: 0, p: 1, n: 'Old Mill', b: 1, k: 410 }, { t: 1610, o: 0, p: 1, n: 'Iron Gate', b: 1, k: 700 },
    ],
    moves: [], first: { t: 300, k: 120, o: [0, 1], n: 'Signal Point' },
    falls: [{ t: 1790, c: 1, k: 700, q: 0, by: 0 }],
    strikes: [{ t: 1450, k: 690, w: 'howitzer', n: 30, c: -1, v: 1 }],
  };
}
const intents = [{ t: 950, c: 1, w: 2, x: 'Fell back to defend Old Mill', k: 410 }, { t: 1400, c: 0, w: 4, x: '3-axis assault on Iron Gate', k: 700 }];

test('the director tells the match in order: opening, escalation, turning point, finale, within 45-90 s', () => {
  const r = directRecap(report(), ctx(), intents);
  assert.ok(r, 'a recap');
  const keys = r.chapters.map((c) => c.key);
  assert.deepEqual(keys.filter((k) => ['opening', 'escalation', 'turning', 'finale'].includes(k)), keys, 'known chapters');
  assert.equal(keys[0], 'opening');
  assert.equal(keys[keys.length - 1], 'finale');
  assert.ok(keys.includes('turning'), 'a turning point: ' + keys);
  const beats = r.chapters.flatMap((c) => c.beats);
  for (let i = 1; i < beats.length; i++) assert.ok(beats[i].t >= beats[i - 1].t, 'beats in match order');
  for (const b of beats) {
    assert.match(b.cap, /^Minute \d+: /, b.cap);
    assert.ok(b.k >= 0, 'every beat has a place');
    assert.ok(['wide', 'track', 'orbit', 'command', 'strike'].includes(b.shot), b.shot);
    assert.ok(b.d >= RECAP.shot.min && b.d <= RECAP.shot.max, 'shot length ' + b.d);
  }
  assert.ok(r.dur >= RECAP.minTotal - .5 && r.dur <= RECAP.maxTotal + .5, 'length ' + r.dur);
  assert.equal(r.outro.cap, 'Ashfall wins');
  assert.match(r.outro.sub, /Military Domination · match length 30:00/);
  // the last beat closes the story: the Iron Front's fall
  assert.match(beats[beats.length - 1].cap, /Ashfall destroys The Iron Front/);
  // a battle won by taking the site is a storming, with the AI's intent under it
  const storm = beats.find((b) => /storms Iron Gate/.test(b.cap));
  assert.ok(storm || beats.some((b) => /Iron Gate/.test(b.cap)), 'Iron Gate is in the recap: ' + beats.map((b) => b.cap).join(' | '));
  // deterministic
  assert.deepEqual(directRecap(report(), ctx(), intents), r);
});

test('turning point: a comeback is the last crossing from behind', () => {
  const tp = turningPoint(report(), ctx());
  assert.ok(tp && tp.comeback, JSON.stringify(tp));
  assert.ok(tp.t > 900 && tp.t < 1300, 'near minute 17-21: ' + tp.t);
  assert.equal(turningPoint(report(), ctx({ civ: -1, name: 'Draw' })), null, 'no winner, no turning point');
});

test('captions read as sentences', () => {
  assert.equal(verbify('Ashfall', '3-axis assault on Iron Gate'), 'Ashfall opens a 3-axis assault on Iron Gate');
  assert.equal(verbify('Red Pact', 'Fell back to defend Old Mill'), 'Red Pact falls back to defend Old Mill');
  assert.equal(verbify('Red Pact', 'Something new'), 'Red Pact: Something new');
  const r = directRecap(report(), ctx({ civ: -1, name: 'Draw', how: 'Both sides lost command' }), []);
  assert.equal(r.outro.cap, 'Draw');
  assert.ok(!r.chapters.some((c) => c.key === 'turning'));
});

test('nothing recorded: no recap', () => {
  assert.equal(directRecap({ v: 2, step: 10, end: 300, army: [], battles: [], caps: [], moves: [], strikes: [], falls: [] }, ctx(), []), null);
  assert.equal(directRecap(null, ctx(), []), null);
});

test('the report records strikes, first contact, falls, income and sends a recap on game over', () => {
  const g = new ActionGame({ id: 'recap-1', seed: 7, style: 'pangaea', slots: [{ human: true }, { human: false, difficulty: 'normal' }] });
  const [me, foe] = g.civs;
  const rep = reportState(g);
  g.time = 200;
  const site = g.sites.find((s) => s.slots && s.owner !== me.id) || g.sites[0];
  // a howitzer barrage: 12 impacts on one place within the window
  const how = WEAPON_KEYS.indexOf('howitzer');
  for (let i = 0; i < 12; i++) g.events.push({ i: ++g.eventSeq, k: 'impact', b: site.tile, bx: site.x + (i % 3) * .2, bz: site.z, w: how });
  g.events.push({ i: ++g.eventSeq, k: 'impact', b: site.tile, bx: site.x, bz: site.z, w: WEAPON_KEYS.indexOf('rifle') });
  reportStep(g);
  g.time = 230; reportStep(g);
  assert.equal(rep.strikes.length, 1, JSON.stringify(rep.strikes));
  assert.equal(rep.strikes[0].w, 'howitzer');
  assert.equal(rep.strikes[0].n, 12);
  assert.ok(rep.econ[me.id]?.length > 0, 'income sampled');
  noteBattle(g, { name: site.name, from: 150, last: 190, owners: [me.id, foe.id], losses: { [foe.id]: 4 }, damage: 600, tile: site.tile });
  assert.equal(rep.first.t, 150);
  assert.equal(rep.battles[0].so, site.owner);
  noteCapture(g, site, foe.id);
  assert.equal(rep.caps.at(-1).k, site.tile);
  noteFall(g, foe, false);
  assert.equal(rep.falls.length, 1);
  noteFall(g, foe, false);
  assert.equal(rep.falls.length, 1, 'one fall per side');
  g.time = 600; reportStep(g);
  g.winner = { civ: me.id, name: me.name, how: 'Military Domination', team: me.team };
  const wire = reportWire(g);
  assert.equal(wire.v, 2);
  assert.equal(wire.econ.length, wire.army.length);
  assert.equal(wire.econ[0].v.length, wire.army[0].v.length, 'income on the army axis');
  assert.ok(wire.battles[0].k >= 0);
  assert.ok(wire.recap && wire.recap.chapters.length >= 1, 'a recap: ' + JSON.stringify(wire.recap));
  assert.ok(JSON.stringify(wire).length < 64 * 1024, 'compact');
});

test('game over reveals the map to every side', () => {
  const g = new ActionGame({ id: 'recap-2', seed: 9, style: 'pangaea', slots: [{ human: true }, { human: false, difficulty: 'normal' }] });
  g.refreshVisibility();
  const [me] = g.civs;
  assert.ok(me.visible.some((v) => !v), 'fog before');
  g.endGame(me, 'Test');
  assert.ok(me.visible.every((v) => v === 1), 'all visible after the end');
});

test('the recap replays real footage: windows round the fighting, bounded, matched to beats and encoded for the clients', async () => {
  const { REPLAY, replayBytes } = await import('../server/sim/matchReplay.js');
  const g = new ActionGame({ id: 'recap-footage', seed: 3, style: 'pangaea', slots: [{ human: true }, { human: false }], sandbox: true });
  const staged = g.stageScenario('fbrecap');
  assert.ok(!staged.error, staged.error);
  let over = null, peak = 0, opened = 0;
  for (let i = 0; i < 1200 && !over; i++) {
    g.tick();
    for (const m of g.outbox) if (m[1].t === 'over') over = m[1];
    g.outbox.length = 0;
    if (i % 2 === 0) g.snapshots();   // the 5 Hz snapshot rounds the recorder rides on
    if (g.replay) { peak = Math.max(peak, replayBytes(g)); opened = Math.max(opened, g.replay.windows.length); }
  }
  assert.ok(over, 'the staged match ends');
  assert.ok(opened >= 2, 'windows opened round the fights: ' + opened);
  assert.ok(peak < REPLAY.budget, 'bounded: ' + peak);
  const rp = over.report.replay;
  assert.ok(rp && rp.n >= 1, 'footage on the wire: ' + JSON.stringify(rp));
  const beats = over.report.recap.chapters.flatMap((c) => c.beats);
  const filmed = beats.filter((b) => b.rw >= 0);
  assert.ok(filmed.length >= 2, 'beats with footage: ' + filmed.length + ' of ' + beats.length);
  const out = g.replay.out;
  assert.equal(out.length, rp.n);
  for (const b of filmed) {
    const w = JSON.parse(out[b.rw]);
    assert.equal(w.F, REPLAY.F);
    const first = w.frames[0][0], last = w.frames.at(-1)[0];
    assert.ok(b.rt >= first - .01 && b.rt <= last, `playback start ${b.rt} inside the footage ${first}-${last}`);
    // real units: positions near the window, known types, and real combat events among the frames
    const units = Buffer.from(w.frames[Math.floor(w.frames.length / 2)][1], 'base64');
    const a = new Int32Array(units.buffer, units.byteOffset, units.byteLength / 4);
    assert.ok(a.length >= w.F, 'units in frame');
    for (let o = 0; o < a.length; o += w.F) {
      assert.ok(w.types[a[o + 2]], 'type name for ' + a[o + 2]);
      assert.ok(Math.hypot(a[o + 6] / 1000 - w.x, a[o + 7] / 1000 - w.z) <= w.r + .01, 'cropped to the window');
    }
  }
  const combat = filmed.filter((b) => JSON.parse(out[b.rw]).frames.some((f) => f[2].some((e) => e.k === 'fire' || e.k === 'hit' || e.k === 'impact')));
  assert.ok(combat.length >= 1, 'the fighting itself is recorded (fire, hits, impacts)');
});
