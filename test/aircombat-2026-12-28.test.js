// aircombat (2026-12-28). User: "Improve the flight patterns and effectiveness of bombers to line up a bombing run. All AA
// should launch small missiles that are fast, but easily avoided with flares or chaff and should do less damage and fire
// slower."
//  - every anti-aircraft weapon is a small guided missile (server projectile), aircraft only, slower to fire
//  - every crewed aircraft carries a basic flare / chaff dispenser (countermeasures.js): a few salvos a sortie, one per
//    cooldown, rearmed on landing; flares answer infrared seekers, chaff radar; the jet's Flares upgrade makes it strong
//  - a bomber lines up on its target's long axis and walks a stick of bombs along it (actionFlight bomberRuns)
import { test } from 'node:test';
import assert from 'node:assert/strict';

globalThis.SE_MAP_SIZE = 64;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { WEAPONS, WEAPON_KEYS, AA_DAMAGE } = await import('../server/sim/weapons.js');
const { CM, FLARE_DECOY, cmSpec, cmLeft, tryDecoy, rearmCountermeasures } = await import('../server/sim/countermeasures.js');
const { STICK, BOMB_MARKS, runHeading, releaseLead } = await import('../server/sim/actionFlight.js');
const { airWire } = await import('../server/sim/actionAir.js');

const create = (seed = 41) => new ActionGame({ id: 'aircombat' + seed, seed, style: 'pangaea', slots: [{ human: true }, { human: true }] });
const hqOf = (g, owner) => [...g.buildings.values()].find((b) => b.owner === owner && b.type === 'town');
const W = (k) => WEAPON_KEYS.indexOf(k);
function run(g, ticks, each) {
  for (let i = 0; i < ticks; i++) { g.tick(); const ev = g.events.splice(0); g.outbox.length = 0; if (each && each(ev, i) === false) break; }
}
const aloft = (u, alt = 1.4) => { u.grounded = false; u.altitude = alt; u.yaw = 0; return u; };

// ---------------------------------------------------------------- AA missiles

test('every AA weapon is a small, fast guided missile that only engages aircraft, slower than the old guns', () => {
  for (const k of ['flak', 'airburst']) {
    const w = WEAPONS[k];
    assert.equal(w.mode, 'projectile', `${k}: a projectile`);
    assert.ok(w.guided && w.aaMissile, `${k}: a guided AA missile`);
    assert.deepEqual(w.targets, ['air'], `${k}: aircraft only`);
    assert.ok(w.flight <= .3, `${k}: fast (${w.flight} s base flight)`);
    assert.ok(!w.airburst, `${k}: no flak airburst any more`);
  }
  assert.ok(WEAPONS.flak.cooldown >= 2.4 && WEAPONS.airburst.cooldown >= 3, 'fires slower (was 1.2 and 1.6 s)');
  assert.equal(WEAPONS.flak.seeker, 'ir'); assert.equal(WEAPONS.airburst.seeker, 'radar');
  assert.ok(AA_DAMAGE < 1 / 3, 'and hits a little lighter');
});

test('a mobile air defense launches missiles at a helicopter (launch events, no flak); it cannot shoot at the ground', () => {
  const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
  const aa = g.spawn(g.civs[1], 'air_defense', enemy, 1.5);
  const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
  heli.hp = heli.maxHp = 50000;
  const tank = g.spawn(g.civs[0], 'tank', enemy, 2.4);
  tank.hp = tank.maxHp = 50000; tank.stance = 'holdFire';
  aa.hp = aa.maxHp = 50000;
  g.command(0, { c: 'patrol', units: [heli.id], points: [{ x: aa.x, z: aa.z }] });
  const launches = [], flak = [], hits = [];
  run(g, 700, (ev) => { for (const e of ev) {
    if (e.s !== aa.id) continue;
    if (e.k === 'launch') launches.push(e);
    if (e.k === 'flak' || e.k === 'fire') flak.push(e);
  } for (const e of ev) if (e.k === 'hit' && e.t === tank.id && e.s === aa.id) hits.push(e); });
  assert.ok(launches.length >= 3, `missiles launched (${launches.length})`);
  for (const l of launches) { assert.equal(l.w, W('flak')); assert.equal(l.t, heli.id, 'at the helicopter'); assert.ok(l.f < .9, `a fast flight (${l.f})`); }
  for (let i = 1; i < launches.length; i++) assert.ok(launches[i].n - launches[i - 1].n >= 23, 'one missile per 2.4 s');
  assert.equal(flak.length, 0, 'no flak volleys or gunfire');
  assert.equal(hits.length, 0, 'it never fires at the tank');
  assert.ok(heli.hp < heli.maxHp, 'the missiles that saw through the decoys hit');
});

// ---------------------------------------------------------------- countermeasures

test('every crewed aircraft carries a basic dispenser; drones carry none; the Flares upgrade makes it strong', () => {
  const g = create(), hq = hqOf(g, 0);
  for (const t of ['helicopter', 'fighter', 'jet_fighter', 'bomber']) {
    const u = g.spawn(g.civs[0], t, hq, 1.2);
    const s = cmSpec(u);
    assert.ok(s && s.charges >= 3 && s.spoof >= .45 && s.spoof <= .5, `${t}: a basic dispenser`);
    assert.equal(cmLeft(u), s.charges);
  }
  for (const t of ['recon_drone', 'oneway_drone']) assert.equal(cmSpec(g.spawn(g.civs[0], t, hq, 1.2)), null, `${t}: none`);
  const jet = g.spawn(g.civs[0], 'jet_fighter', hq, 1.2);
  jet.mods = { flares: { cooldown: 2.5, charges: 8, spoof: .85 } };
  const up = cmSpec(jet), base = CM.jet_fighter;
  assert.ok(up.charges > base.charges * 2 && up.cooldown < base.cooldown && up.spoof > base.spoof + .3, 'the upgrade: more salvos, faster, far likelier to fool');
});

test('a decoy salvo answers a missile launch: one per cooldown, a few a sortie, chaff for radar, flares for infrared; landing rearms', () => {
  const g = create(), hq = hqOf(g, 0);
  const heli = aloft(g.spawn(g.civs[0], 'helicopter', hq, 1.2));
  const src = { id: 7, tile: heli.tile };
  const spec = cmSpec(heli);
  const results = [];
  assert.equal(tryDecoy(g, heli, 'rockets', src), null, 'not an AA missile');
  assert.equal(tryDecoy(g, heli, 'cannon', src), null);
  for (let k = 0; k < spec.charges + 2; k++) {
    results.push(tryDecoy(g, heli, k % 2 ? 'airburst' : 'flak', src));
    assert.equal(tryDecoy(g, heli, 'flak', src), null, 'nothing again inside the cooldown');
    g.time += spec.cooldown + .01; g.tickN += 37;
  }
  const salvos = g.events.filter((e) => e.k === 'flare');
  assert.equal(salvos.length, spec.charges, 'a salvo per charge, then the dispenser is empty');
  salvos.forEach((e, k) => {
    assert.equal(e.o, 'launch');
    assert.equal(e.ch, k % 2 ? 1 : undefined, k % 2 ? 'chaff against the radar SAM' : 'flares against the infrared missile');
    assert.equal(e.cm, spec.charges - k - 1, 'salvos left');
    assert.equal(e.sp, results[k] ? 1 : 0, 'the event says whether the missile was fooled');
    assert.ok(e.y > 0 && Number.isFinite(e.h));
  });
  for (const p of results.filter(Boolean)) assert.ok(Math.abs(Math.hypot(p.x - heli.x, p.z - heli.z) - FLARE_DECOY.back) < .01, 'a fooled missile flies onto the decoys behind it');
  assert.equal(cmLeft(heli), 0);
  rearmCountermeasures(heli);
  assert.equal(cmLeft(heli), spec.charges, 'rearmed at base');
  // a grounded aircraft never dispenses
  heli.grounded = true; g.time += 10;
  assert.equal(tryDecoy(g, heli, 'flak', src), null);
});

test('decoys are deterministic, and a basic dispenser fools about half the missiles it answers', () => {
  const fooled = (seedTick) => {
    const g = create(), hq = hqOf(g, 0);
    let n = 0, tries = 0;
    for (let k = 0; k < 40; k++) {
      const u = aloft(g.spawn(g.civs[0], 'helicopter', hq, 1.2 + (k % 5) * .2));
      g.tickN = seedTick + k * 13;
      const e0 = g.events.length;
      tryDecoy(g, u, 'flak', { id: 100 + k, tile: u.tile });
      if (g.events.length > e0) { tries++; if (g.events[g.events.length - 1].sp) n++; }
    }
    return { n, tries };
  };
  const a = fooled(5), b = fooled(5);
  assert.deepEqual(a, b, 'the same decision on a replay');
  assert.ok(a.tries === 40 && a.n >= 12 && a.n <= 28, `about half fooled (${a.n} of ${a.tries})`);
});

test('the Flares jet shrugs off a lone launcher better than a plain jet; massed AA still brings aircraft down', () => {
  const engage = (mods, launchers, ticks = 900) => {
    const g = create(), hq = hqOf(g, 0), enemy = hqOf(g, 1);
    const aas = []; for (let k = 0; k < launchers; k++) aas.push(g.spawn(g.civs[1], 'air_defense', enemy, 1.4 + k * .35));
    for (const a of aas) a.hp = a.maxHp = 1e5;
    const heli = g.spawn(g.civs[0], 'helicopter', hq, 1.2);
    if (mods) heli.mods = mods;
    const hp0 = heli.hp;
    g.command(0, { c: 'patrol', units: [heli.id], points: [{ x: enemy.x, z: enemy.z }] });
    let launches = 0, decoyed = 0, down = -1;
    run(g, ticks, (ev, i) => {
      for (const e of ev) if (e.k === 'launch' && e.t === heli.id && e.w === W('flak')) { launches++; if (e.dc) decoyed++; }
      if (!g.units.has(heli.id) && down < 0) { down = i; return false; }
    });
    return { launches, decoyed, down, lost: g.units.has(heli.id) ? hp0 - heli.hp : hp0 };
  };
  const plain = engage(null, 1, 500), strong = engage({ flares: { cooldown: 2.5, charges: 8, spoof: .85 } }, 1, 500);
  assert.ok(plain.launches > 3 && strong.launches > 3, `both were engaged (${plain.launches}, ${strong.launches})`);
  assert.ok(strong.decoyed / strong.launches > plain.decoyed / plain.launches + .15,
    `the upgrade fools far more (${strong.decoyed}/${strong.launches} vs ${plain.decoyed}/${plain.launches})`);
  const massed = engage(null, 4, 1500);
  assert.ok(massed.down >= 0, `four launchers shot the helicopter down (${massed.launches} missiles, ${massed.decoyed} decoyed)`);
});

// ---------------------------------------------------------------- bombing runs

/** A column of enemy armour along the map's x axis (n vehicles gap apart) at the middle of the map, kept alive. */
function column(g, n = 7, gap = .5, along = 'x') {
  const enemy = hqOf(g, 1), hq = hqOf(g, 0);
  const c = { x: (hq.x + enemy.x) / 2, z: (hq.z + enemy.z) / 2 };
  const out = [];
  for (let k = 0; k < n; k++) {
    const u = g.spawn(g.civs[1], 'tank', c, .1 + k * .05);
    const o = (k - (n - 1) / 2) * gap;
    u.x = along === 'x' ? c.x + o : c.x; u.z = along === 'x' ? c.z : c.z + o;
    u.hp = u.maxHp = 1e5; u.stance = 'holdFire'; u.goal = null; u.path = [];
    out.push(u);
  }
  return { c, units: out };
}
const damageOf = (units) => units.reduce((s, u) => s + (u.maxHp - u.hp), 0);

test('a stick of bombs walked along a column does far more than one across it, and almost nothing off the line', () => {
  const stick = (heading, offset = 0) => {
    const g = create();
    const { c, units } = column(g);
    g.tick(); g.events.length = 0;
    const bomber = aloft(g.spawn(g.civs[0], 'bomber', hqOf(g, 0), 1.2), 6.6);
    const sh = Math.sin(heading), ch = Math.cos(heading);
    for (const m of BOMB_MARKS) g.bombard(bomber, { x: c.x + sh * m + ch * offset, z: c.z + ch * m - sh * offset }, STICK.share, STICK.radius);
    run(g, 40);
    return damageOf(units);
  };
  const along = stick(Math.PI / 2), across = stick(0), off = stick(Math.PI / 2, 1.2);
  assert.ok(along > across * 1.6, `along ${along.toFixed(0)} vs across ${across.toFixed(0)}`);
  assert.ok(off < along * .25, `a stick a cell off the line (${off.toFixed(0)}) mostly misses`);
  assert.equal(BOMB_MARKS.length, STICK.n);
  assert.ok(Math.abs(BOMB_MARKS[1] - BOMB_MARKS[0] - STICK.spacing) < 1e-6 && Math.abs(BOMB_MARKS[0] + BOMB_MARKS[STICK.n - 1]) < 1e-6, 'evenly spaced, centred on the aim');
});

test('runHeading: a column\'s long axis (either end, the nearer to the approach), a moving unit\'s road, else the bearing', () => {
  const g = create();
  const { c, units } = column(g, 6, .45, 'z');
  g.tick();
  const bomber = aloft(g.spawn(g.civs[0], 'bomber', hqOf(g, 0), 1.2), 6.6);
  bomber.x = c.x - 6; bomber.z = c.z - 1;   // approaching from the west, a little south
  const r = runHeading(g, bomber, { x: c.x, z: c.z });
  assert.ok(Math.abs(Math.sin(r.h)) < .05, `along the column (north-south): h ${r.h.toFixed(2)}`);
  assert.ok(Math.cos(r.h) > 0, 'from the end nearer the approach (it comes from the south)');
  // a lone target: the bearing
  for (const u of units) u.hp = 0;
  const lone = runHeading(g, bomber, { x: c.x + 3, z: c.z + 3 });
  assert.ok(Math.abs(lone.h - Math.atan2(c.x + 3 - bomber.x, c.z + 3 - bomber.z)) < 1e-6 && lone.shift === 0);
});

test('a bomber on a Strike lines up on the column, flies a level run and walks ten bombs along its axis in one pass', () => {
  const g = create();
  const { c, units } = column(g);
  const hq = hqOf(g, 0);
  const bomber = g.spawn(g.civs[0], 'bomber', hq, 1.2);
  bomber.hp = bomber.maxHp = 1e5;
  g.command(0, { c: 'airMission', units: [bomber.id], mission: 'strike', point: { x: c.x, z: c.z } });
  const bombs = [], wire = [];
  let runAlt = null;
  run(g, 2400, (ev) => {
    for (const e of ev) if (e.k === 'launch' && e.s === bomber.id && e.w === W('bombs')) bombs.push({ ...e, alt: bomber.altitude, yaw: bomber.yaw, h: bomber.run?.h });
    if (bomber.run?.phase === 'run' && bomber.run.drop > 0 && bomber.run.drop < STICK.n) {
      runAlt ??= bomber.altitude;
      wire.push({ own: airWire(bomber, true, g), other: airWire(bomber, false, g), run: { ...bomber.run } });
    }
    if (bombs.length >= STICK.n) return false;
  });
  assert.equal(bombs.length, STICK.n, `a full stick (${bombs.length})`);
  const h = bombs[0].h;
  assert.ok(Math.abs(Math.cos(h)) < .2, `the run lines up along the column (east-west): h ${h.toFixed(2)}`);
  for (const b of bombs) {
    assert.ok(Math.abs(Math.sin(b.yaw - h)) < .2, 'flying the run heading as it releases');
    assert.ok(Math.abs(b.alt - runAlt) < .6, `level (${b.alt.toFixed(2)} vs ${runAlt.toFixed(2)})`);
  }
  // the impacts walk along the line, STICK.spacing apart, over the column
  const sh = Math.sin(h), ch = Math.cos(h);
  const along = bombs.map((b) => (b.bx - c.x) * sh + (b.bz - c.z) * ch), across = bombs.map((b) => (b.bx - c.x) * ch - (b.bz - c.z) * sh);
  for (let k = 1; k < along.length; k++) assert.ok(Math.abs(along[k] - along[k - 1] - STICK.spacing) < .02, `spacing ${(along[k] - along[k - 1]).toFixed(3)}`);
  assert.ok(Math.max(...across) - Math.min(...across) < .25, 'on one track');
  assert.ok(Math.abs(along.reduce((s, x) => s + x, 0) / along.length) < 1, 'centred on the column');
  // released ahead of each mark (the bombs carry forward as they fall)
  assert.ok(releaseLead(bomber) > 0);
  // the wire: the run line for the owner (heading, aim, the bay open), the open bay only for others
  assert.ok(wire.length > 0);
  for (const { own, other, run: r } of wire) {
    const hv = -own[2] - 1;
    assert.ok(hv >= 10000, 'own: the bay is open');
    assert.ok(Math.abs(Math.sin((hv % 10000) / 1000 - r.h)) < .01, 'own: the run heading');
    const av = -own[5] - 2;
    assert.ok(Math.abs(Math.floor(av / 8192) / 10 - r.tx) < .06 && Math.abs((av % 8192) / 10 - r.tz) < .06, 'own: the aim point');
    assert.equal(other[2], own[2], 'others see the open bay');
    assert.equal(other[5], -1, 'but never the aim');
  }
  run(g, 90);   // the stick falls
  assert.ok(damageOf(units) > 0, 'the stick hit the column');
});
