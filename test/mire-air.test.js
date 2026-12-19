// The Mire against aircraft (2026-12-19, "the mire need something to deal with air troops"): Spore Spires grow out of
// thick slick only while the players field aircraft, lob globs at aircraft alone, burn with the ground under them; the
// Worm swats aircraft out of the air as it leaps. server/sim/mireSpires.js, server/sim/mireWorm.js.
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 104;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { serializeGame, restoreGame, stateHash } = await import('../server/sim/persist.js');
const { hordeWire } = await import('../server/sim/horde.js');
const { mirePour } = await import('../server/sim/mire.js');
const { SPIRE, SPIRE_TYPE } = await import('../server/sim/mireSpires.js');
const { WORM } = await import('../server/sim/mireWorm.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { tileAt } = await import('../server/sim/actionNavigation.js');

const create = () => new ActionGame({ id: 'mire-air', seed: 11, style: 'pangaea', objective: 'horde', slots: [{ human: true }], hordePrep: 400 });
const run = (g, ticks, each) => { for (let i = 0; i < ticks && !g.over; i++) { each?.(i); g.tick(); g.outbox.length = 0; } };
const keepBase = (g) => { for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde) b.hp = b.maxHp; };
const hqOf = (g) => [...g.buildings.values()].find((b) => b.owner === 0 && b.type === 'town');
const hordeEvents = (g, o, seen) => { const out = []; for (const e of g.events) if (e.k === 'horde' && e.o === o && !seen.has(e.i)) { seen.add(e.i); out.push(e); } return out; };

/** A pool of slick off the HQ, kept topped up so it stays thick where the test needs it. */
function slickAt(g) {
  const hq = hqOf(g);
  const p = { x: hq.x + 9, z: hq.z + 1 };
  const top = (i) => { if (i % 20 === 0) mirePour(g, g.horde, p.x, p.z, 900, 1.5); };
  mirePour(g, g.horde, p.x, p.z, 2400, 1.5);
  return { hq, p, top };
}
/** Holds an aircraft over (x, z) at a given altitude (the flight step would fly it off: put back before each tick). */
const hold = (u, p, alt) => { u.x = p.x; u.z = p.z; u.tile = tileAt(p.x, p.z); u.altitude = alt; u.vx = 0; u.vz = 0; u.fvx = 0; u.fvz = 0; u.grounded = false; u.goal = null; u.path = []; u.orders = []; u.airOrder = null; };

test('Spore Spires grow out of thick slick only while the players field aircraft, at most as many as allowed', () => {
  const g = create();
  const h = g.horde;
  const { hq, p, top } = slickAt(g);
  run(g, 150, (i) => { keepBase(g); top(i); });
  assert.equal((h.spires || []).length, 0, 'no aircraft: no spires');
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  const seen = new Set(), grew = [];
  run(g, 400, (i) => { keepBase(g); top(i); if (heli.hp > 0) hold(heli, p, 1); grew.push(...hordeEvents(g, 'spire', seen).filter((e) => e.ty === 'grow')); });
  assert.ok(grew.length >= 1, 'a spire grew under the aircraft');
  assert.ok(h.spires.length <= Math.ceil(1 * SPIRE.perAir), 'one aircraft allows one spire');
  const s = h.spires[0];
  const u = g.units.get(s.uid);
  assert.equal(u?.type, SPIRE_TYPE, 'it is a Blight unit');
  assert.ok(Math.hypot(s.x - p.x, s.z - p.z) < 5, 'under or near the aircraft');
  assert.ok(!h.live.has(u.id), 'not one of the steered creatures');
  const out = hordeWire(g, false);
  assert.ok(Array.isArray(out.sp) && out.sp[0].length === 6, 'the horde block carries it (sp)');
});

test('a spire lobs globs at low aircraft only; ground units and high aircraft are never shot at', () => {
  const g = create();
  const h = g.horde;
  const { hq, p, top } = slickAt(g);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2), squad = g.spawn(g.civs[0], 'rifle_squad', hq, 1.2);
  const seen = new Set(), globs = [], hits = [];
  let alt = 1;
  const hp0 = heli.hp;
  run(g, 500, (i) => {
    keepBase(g); top(i);
    if (heli.hp > 0) { heli.hp = Math.max(heli.hp, 60); hold(heli, p, alt); }
    const s = h.spires?.[0];
    if (s && squad.hp > 0) { squad.x = s.x + .8; squad.z = s.z; squad.tile = tileAt(squad.x, squad.z); }
    globs.push(...hordeEvents(g, 'glob', seen)); hits.push(...hordeEvents(g, 'globhit', seen));
  });
  assert.ok(globs.length >= 2, `the spire fired (${globs.length} globs)`);
  for (const e of globs) assert.ok(ACTION_UNITS[g.units.get(e.t)?.type ?? 'helicopter'].air, 'only aircraft are targeted');
  assert.ok(globs.every((e) => e.t === heli.id && e.f >= SPIRE.flight), 'at the helicopter, a lob with a flight time');
  assert.ok(hits.some((e) => e.d > 0), 'a glob that arrives where the aircraft is hurts it');
  assert.ok(heli.hp < hp0 || hits.some((e) => e.d > 0));
  // above its reach: no more globs
  alt = SPIRE.maxAlt + .8;
  run(g, 20, (i) => { keepBase(g); top(i); if (heli.hp > 0) hold(heli, p, alt); });
  hordeEvents(g, 'glob', seen);
  const later = [];
  run(g, 120, (i) => { keepBase(g); top(i); if (heli.hp > 0) hold(heli, p, alt); later.push(...hordeEvents(g, 'glob', seen)); });
  assert.equal(later.length, 0, 'an aircraft above maxAlt is out of reach');
});

test('burning ground under a spire kills it', () => {
  const g = create();
  const h = g.horde;
  const { hq, p, top } = slickAt(g);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  run(g, 400, (i) => { keepBase(g); top(i); if (heli.hp > 0) { heli.hp = heli.maxHp; hold(heli, p, 1); } return h.spires?.length; });
  assert.ok(h.spires.length >= 1, 'a spire stands');
  const s = h.spires[0], uid = s.uid;
  const seen = new Set(), ends = [];
  hordeEvents(g, 'spire', seen);
  run(g, 80, (i) => { keepBase(g); if (heli.hp > 0) { heli.hp = heli.maxHp; hold(heli, p, 1); } g.fireMask[s.tile] = 1; ends.push(...hordeEvents(g, 'spire', seen).filter((e) => e.s === uid)); });
  assert.ok(!g.units.has(uid), 'the spire is gone');
  assert.ok(!h.spires.some((x) => x.uid === uid));
  assert.ok(ends.some((e) => e.ty === 'burn'), 'it burned');
});

test('spires save and restore exactly', () => {
  const a = create();
  const { hq, p, top } = slickAt(a);
  const heli = a.spawn(a.civs[0], 'helicopter', hq, 1.2);
  run(a, 260, (i) => { keepBase(a); top(i); if (heli.hp > 0) hold(heli, p, 1); });
  assert.ok(a.horde.spires.length >= 1);
  const b = restoreGame(JSON.parse(JSON.stringify(serializeGame(a))));
  assert.equal(stateHash(b), stateHash(a));
  assert.deepEqual(b.horde.spires, a.horde.spires);
  const hb = b.units.get(heli.id);
  run(a, 120, (i) => { keepBase(a); if (heli.hp > 0) hold(heli, p, 1); });
  run(b, 120, (i) => { keepBase(b); if (hb?.hp > 0) hold(hb, p, 1); });
  assert.equal(stateHash(b), stateHash(a), 'restored match diverged');
  assert.deepEqual(b.horde.globs, a.horde.globs);
});

test('the Worm swats an aircraft in the way of its leap', () => {
  const g = create();
  const h = g.horde;
  h.wave = 4; h.phaseEnd = g.time + .1;
  run(g, 3);
  assert.equal(h.worms.length, 1);
  const hq = hqOf(g);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  const hp0 = heli.hp;
  const seen = new Set(), swats = [];
  let at = null;
  run(g, 900, () => {
    keepBase(g);
    const w = h.worms[0];
    if (heli.hp > 0) heli.hp = Math.max(heli.hp, 1);
    // when it leaps, put the helicopter in the middle of the arc, at the arc's height
    if (w && w.ph === 1 && !at) at = { x: w.x0 + (w.x1 - w.x0) * .55, z: w.z0 + (w.z1 - w.z0) * .55, y: 4 * w.apex * .55 * .45 };
    if (at && heli.hp > 0) hold(heli, at, at.y);
    swats.push(...hordeEvents(g, 'worm', seen).filter((e) => e.ty === 'swat'));
    if (swats.length) return;
  });
  assert.ok(at, 'the worm leapt');
  assert.ok(swats.length >= 1, 'the aircraft was swatted');
  assert.equal(swats[0].t, heli.id);
  assert.ok(swats[0].d >= WORM.swat.dmg * .9, 'heavy damage');
  assert.ok(heli.hp < hp0, 'it hurt');
  assert.equal(swats.filter((e) => e.t === heli.id).length, 1, 'once a leap');
});
