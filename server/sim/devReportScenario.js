// Capture staging for counters you can see and the end-of-match report (fb/matchreport, 2026-12-22; sandbox only, dev).
// Key 'fbreport' (tools/fb-shots.mjs --scenario=report; with -objective horde for the Blight report: --scenario=reportblight).
//
// 1. A staged counter battle on open ground beside your headquarters: three of your tanks against four enemy anti-armor
//    squads (EFFECTIVE on your tanks), three of your rifle squads firing on two enemy tanks (RESISTED) and two of your mortar
//    teams on four enemy rifle squads (EFFECTIVE). Ordinary combat; the markers are the ordinary 'cx' events.
// 2. At 8 s, an 'adapt' notice as the AI's composition response sends it (matchReport.pollAI).
// 3. The report: a 38-minute history written into g.matchReport (every side's army value, five battles, captures, AI moves;
//    in a Blight match the Mire's strength, its waves and its big moves), then at END_AT s the match ends in your favour, so
//    the client's post-match card shows the report (group 'report').
// The reply's `fb` map gives the client (GameBootstrap.FeedbackShots.cs) the field and the ids.
import { isWater, T } from './constants.js';
import { centerOf, distance, tileAt, wrapX } from './actionNavigation.js';
import { addDevTask } from './devFeedbackScenario.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { reportState } from './matchReport.js';

const END_AT = 46;   // sim s after staging: the match ends (the card opens 3.5 s later)

export function stageReport(game) {
  const me = game.civs[0], foe = game.civs[1];
  if (!foe) return { error: 'fbreport needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2); foe.age = Math.max(foe.age, 2);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const open = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] !== T.MARSH && w.terr[t] < T.HILLS && !game.sites.some((s) => distance(s, p) < 3.6) && game.nav.canStand(p.x, p.z, ACTION_UNITS.tank); };
  // the field: the most open stretch 6-16 out from the base, clear of every city (the battle's footprint, 6 along by 9 across, sampled)
  let field = null, dir = { x: 1, z: 0 }, best = -Infinity;
  for (let k = 0; k < 24; k++) for (let dist = 6; dist <= 16; dist += 2) {
    const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
    const p = { x: wrapX(home.x + d.x * dist), z: home.z + d.z * dist };
    if (game.sites.some((s) => distance(s, p) < 5.5)) continue;   // never in a town (its plaza is flat and open, but no field)
    let n = 0, lo = Infinity, hi = -Infinity;
    for (let al = -3; al <= 3; al += 1.5) for (let sd = -4.5; sd <= 4.5; sd += 1.5) {
      const q = { x: wrapX(p.x + d.x * al - d.z * sd), z: p.z + d.z * al + d.x * sd };
      if (!open(q)) continue;
      n++;
      const e = w.elev[tileAt(q.x, q.z)]; lo = Math.min(lo, e); hi = Math.max(hi, e);
    }
    // open ground first (35 samples), then flat: a slope or a bluff across the fight hides half of it side-on
    const s = n - (n ? (hi - lo) * 15 : 0) - dist * .05;
    if (s > best) { best = s; field = p; dir = d; }
  }
  if (!field) field = { x: wrapX(home.x + 8), z: home.z };   // towns everywhere: beside the base
  const at = (along, side) => ({ x: wrapX(field.x + dir.x * along - dir.z * side), z: field.z + dir.z * along + dir.x * side });
  const put = (civ, type, p, out) => { const u = game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .5) || game.spawn(civ, type, p, 1); if (u) out.push(u); return u; };
  const mine = [], theirs = [];
  // each pair stands inside both sides' reach (tank 3.5, anti-armor 3.35, rifles 2.8, mortar 5.1), the lanes 4.6 apart
  [-1.4, 0, 1.4].forEach((s) => put(me, 'tank', at(-1.2, s - 2.3), mine));
  [-1.6, -.5, .5, 1.6].forEach((s) => put(foe, 'anti_armor', at(1.2, s - 2.3), theirs));
  [-1, 0, 1].forEach((s) => put(me, 'rifle_squad', at(-1.1, s + 2.3), mine));
  [-.8, .8].forEach((s) => put(foe, 'tank', at(1.3, s + 2.3), theirs));
  [-.6, .6].forEach((s) => put(me, 'mortar_team', at(-2.4, s), mine));
  [-1.5, -.5, .5, 1.5].forEach((s) => put(foe, 'rifle_squad', at(1.8, s), theirs));
  // the tanks are tough enough to stay in the frame for the shots
  for (const u of [...mine, ...theirs]) { u.mode = 'guard'; if (u.type === 'tank') u.hp = u.maxHp; }

  synthReport(game, me, foe);
  game.reportStaged = true;
  const t0 = game.time;
  let told = false, ended = false;
  addDevTask(game, { name: 'fbreport', every: 10, phase: 0, budget: 1, deferrable: false, fn: () => {
    if (!told && game.time - t0 >= 8) {
      told = true;
      game.notify(me.id, `${foe.name || 'The enemy'} is massing anti-armor squads and field guns against your armour.`, { kind: 'adapt', level: 'info' });
    }
    if (!ended && game.time - t0 >= END_AT) { ended = true; game.endGame(me, 'Territorial Control'); }
  } });
  game.refreshVisibility();
  return {
    reply: { t: 'ack', scenario: {
      name: 'fbreport', arena: tileAt(field.x, field.z), A: mine.map((u) => u.id), B: theirs.map((u) => u.id),
      fb: { home: { id: home.id, x: home.x, z: home.z }, field, dir,  endAt: END_AT, mine: mine.map((u) => u.id), theirs: theirs.map((u) => u.id) },
    } },
  };
}

/** A plausible 38-minute history in the report's own format (matchReport.js), every side and, in Blight, the Mire. */
function synthReport(game, me, foe) {
  const rep = reportState(game);
  const step = 20, n = 114, end = n * step;
  const civs = game.civs.filter((c) => !c.isRebel && !c.horde);
  const sites = game.sites.filter((s) => s.slots).sort((a, b) => distance(a, centerOf(0)) - distance(b, centerOf(0)));
  const name = (i) => sites[i % Math.max(1, sites.length)]?.name || 'the Crossing';
  const tile = (i) => sites[i % Math.max(1, sites.length)]?.tile ?? -1;   // fb/cinecam: every moment has a place for the recap
  const battles = [
    { t: 430, e: 520, a: 0, b: 1, l: [6, 11], n: name(1), k: tile(1) }, { t: 905, e: 1010, a: 1, b: 2, l: [14, 9], n: name(2), k: tile(2) },
    { t: 1350, e: 1500, a: 0, b: 1, l: [22, 31], n: name(3), k: tile(3) }, { t: 1760, e: 1840, a: 0, b: 2, l: [8, 17], n: name(4), k: tile(4) },
    { t: 2050, e: 2190, a: 0, b: 1, l: [12, 38], n: name(5), k: tile(5) },
  ];
  rep.step = step; rep.n = n; rep.army = {};
  civs.forEach((c, k) => {
    const v = [];
    for (let i = 0; i < n; i++) {
      const t = i * step, grow = 1 / (1 + Math.exp(-(t - 700 - k * 90) / 260));
      let x = 400 + (5200 + k * 900 * ((k * 37) % 3)) * grow + 260 * Math.sin(t / 170 + k);
      for (const b of battles) if (b.a === c.id || b.b === c.id) {
        const lost = b.a === c.id ? b.l[0] : b.l[1];
        if (t >= b.t) x -= lost * 95 * Math.min(1, (t - b.t) / Math.max(1, b.e - b.t)) * Math.exp(-Math.max(0, t - b.e) / 420);
      }
      if (c.id === foe.id && t > 2100) x *= Math.max(.25, 1 - (t - 2100) / 300);
      v.push(Math.max(0, Math.round(x)));
    }
    rep.army[c.id] = v;
  });
  rep.battles = battles.map((b) => ({ t: b.t, e: b.e, n: b.n, o: [b.a, b.b].filter((o) => o < game.civs.length), l: { [b.a]: b.l[0], [b.b]: b.l[1] }, d: (b.l[0] + b.l[1]) * 160, tile: b.k, so: b.b }));
  rep.caps = [
    { t: 150, o: me.id, p: -1, n: name(6), b: 1, k: tile(6) }, { t: 210, o: foe.id, p: -1, n: name(7), b: 1, k: tile(7) }, { t: 560, o: me.id, p: foe.id, n: 'Ridge Outpost', b: 0, k: tile(8) },
    { t: 1030, o: 2 % game.civs.length, p: 1, n: name(2), b: 1, k: tile(2) }, { t: 1520, o: me.id, p: foe.id, n: name(3), b: 1, k: tile(3) }, { t: 1900, o: me.id, p: 2 % game.civs.length, n: name(4), b: 1, k: tile(4) },
    { t: 2230, o: me.id, p: foe.id, n: name(5), b: 1, k: tile(5) },
  ];
  const ai = civs.filter((c) => c.id !== me.id);
  const who = (k) => ai[k % Math.max(1, ai.length)]?.id ?? foe.id;
  rep.moves = [
    { t: 600, c: who(0), w: 3, x: `Attacked ${name(1)}`, k: tile(1) },
    { t: 840, c: who(0), w: 2, x: 'Countered massed armour with anti-armor squads and field guns' },
    { t: 1290, c: who(0), w: 4, x: `3-axis assault on ${name(3)}`, k: tile(3) },
    { t: 1610, c: who(1), w: 3, x: 'Began a strategic missile programme' },
    { t: 1980, c: who(0), w: 2, x: `Fell back to defend ${name(5)}`, k: tile(5) },
    { t: 2160, c: who(1), w: 5, x: `Final assault on ${name(6)}`, k: tile(6) },
  ];
  // fb/cinecam: the recap's timeline (income curves, first contact, heavy strikes, the enemy's fall)
  rep.econ = {};
  for (const c of civs) rep.econ[c.id] = rep.army[c.id].map((x, i) => Math.round(60 + x * .045 + 20 * Math.sin(i / 7 + c.id)));
  rep.first = { t: 430, k: tile(1), o: [0, 1], n: name(1) };
  rep.strikes = [{ t: 1330, k: tile(3), w: 'howitzer', n: 26, c: -1, v: foe.id }, { t: 2040, k: tile(5), w: 'bomb', n: 14, c: -1, v: foe.id }];
  rep.falls = [{ t: 2250, c: foe.id, k: tile(5), q: 0, by: me.id }];
  if (game.horde) {
    rep.mire = []; rep.waves = []; rep.mm = [];
    for (let i = 0; i < n; i++) { const t = i * step, ph = (t % 150) / 150; rep.mire.push(Math.round((300 + t * .9) * (ph < .55 ? ph / .55 : Math.max(.15, 1 - (ph - .55) / .45)))); }
    for (let wv = 1; wv * 150 <= end; wv++) rep.waves.push({ w: wv, t: wv * 150 - 80 });
    const kinds = ['flank', 'lunge', 'breach', 'flank', 'volley', 'lunge', 'flank', 'breach'];
    kinds.forEach((k, i) => rep.mm.push({ t: 700 + i * 200, k, w: 5 + i }));
    rep.wave = rep.waves.length;
  }
  // the staged clock: the report's end is the latest of the match time and its samples (matchReport.reportWire)
  return end;
}

/**
 * fb/cinecam (2026-12-28): 'fbrecap', the recap's real footage captured end to end (sandbox only, dev; -cine-shots
 * DIR -cine-kind recap -battle fbrecap). Three real fights in turn on open ground round your headquarters: armour and
 * rifles at once, an artillery duel from 22 s, a large mixed fight with helicopters from 44 s; the match ends in your
 * favour at 84 s. Nothing is synthesised: the report, the recap and its footage are what the match recorded.
 */
export function stageRecap(game) {
  const me = game.civs[0], foe = game.civs[1];
  if (!foe) return { error: 'fbrecap needs a second side.' };
  game.units.clear(); game.movers.clear(); game.projectiles.clear();
  me.age = Math.max(me.age, 2); foe.age = Math.max(foe.age, 2);
  const home = game.sites.find((s) => s.owner === me.id && s.hq) || game.sites.find((s) => s.slots);
  if (!home) return { error: 'No base to stage on.' };
  const w = game.world;
  const open = (p) => { const t = tileAt(p.x, p.z); return t >= 0 && !isWater(w.terr[t]) && !w.river[t] && !w.lake?.[t] && w.terr[t] !== T.FOREST && w.terr[t] !== T.MARSH && w.terr[t] < T.HILLS && !game.sites.some((s) => distance(s, p) < 3.6) && game.nav.canStand(p.x, p.z, ACTION_UNITS.tank); };
  const fields = [];
  for (let f = 0; f < 3; f++) {
    let best = -Infinity, field = null, dir = { x: 1, z: 0 };
    for (let k = 0; k < 24; k++) for (let dist = 7; dist <= 18; dist += 2) {
      const a = k * Math.PI / 12, d = { x: Math.cos(a), z: Math.sin(a) };
      const p = { x: wrapX(home.x + d.x * dist), z: home.z + d.z * dist };
      if (game.sites.some((s) => distance(s, p) < 5.5) || fields.some((q) => distance(q.field, p) < 14)) continue;
      let n = 0;
      for (let al = -3; al <= 3; al += 1.5) for (let sd = -4.5; sd <= 4.5; sd += 1.5) if (open({ x: wrapX(p.x + d.x * al - d.z * sd), z: p.z + d.z * al + d.x * sd })) n++;
      const s = n - dist * .05;
      if (s > best) { best = s; field = p; dir = d; }
    }
    if (field) fields.push({ field, dir });
  }
  if (!fields.length) return { error: 'No open ground to stage on.' };
  const put = (civ, type, F, along, side) => {
    const p = { x: wrapX(F.field.x + F.dir.x * along - F.dir.z * side), z: F.field.z + F.dir.z * along + F.dir.x * side };
    const u = game.spawn(civ, type, p, .05) || game.spawn(civ, type, p, .5) || game.spawn(civ, type, p, 1);
    if (u) { u.mode = 'guard'; u.yaw = Math.atan2(F.dir.x * (civ === me ? 1 : -1), F.dir.z * (civ === me ? 1 : -1)); }
    return u;
  };
  const waves = [
    (F) => { [-2, -.7, .7, 2].forEach((s) => put(me, 'tank', F, -1.6, s)); [-1.5, 0, 1.5].forEach((s) => put(me, 'rifle_squad', F, -1.2, s + 3.4));
      [-1.8, -.6, .6, 1.8].forEach((s) => put(foe, 'anti_armor', F, 1.4, s)); [-1, 1].forEach((s) => put(foe, 'tank', F, 1.8, s + 3.4)); [-1.2, 0, 1.2].forEach((s) => put(foe, 'rifle_squad', F, 1.2, s - 3.4)); },
    (F) => { [-1.2, 0, 1.2].forEach((s) => put(me, 'sp_artillery', F, -4.4, s)); [-1.5, 0, 1.5].forEach((s) => put(me, 'mortar_team', F, -3.2, s + 2.5));
      [-2, -.7, .7, 2].forEach((s) => put(foe, 'rifle_squad', F, 1.5, s)); [-1, 1].forEach((s) => put(foe, 'mortar_team', F, 3, s)); [-1.2, 1.2].forEach((s) => put(me, 'rifle_squad', F, -1.4, s)); },
    (F) => { [-2.4, -1.2, 0, 1.2, 2.4].forEach((s) => put(me, 'tank', F, -1.8, s)); [-1.6, 1.6].forEach((s) => put(me, 'helicopter', F, -3, s)); [-3, 3].forEach((s) => put(me, 'rifle_squad', F, -1.2, s));
      [-2.4, -1.2, 0, 1.2, 2.4].forEach((s) => put(foe, 'anti_armor', F, 1.4, s)); [-1.5, 1.5].forEach((s) => put(foe, 'tank', F, 2, s)); put(foe, 'air_defense', F, 3, 0); [-3, 3].forEach((s) => put(foe, 'rifle_squad', F, 1.2, s)); },
  ];
  const at = [0, 22, 44], END_RECAP = 84;
  waves[0](fields[0]);
  game.reportStaged = true;   // a sandbox keeps no report unless staged: this one records the real fights (matchReport.reportStep)
  const t0 = game.time;
  let next = 1, ended = false;
  addDevTask(game, { name: 'fbrecap', every: 10, phase: 0, budget: 1, deferrable: false, fn: () => {
    while (next < waves.length && game.time - t0 >= at[next]) { waves[next](fields[next % fields.length]); next++; }
    if (!ended && game.time - t0 >= END_RECAP) { ended = true; game.endGame(me, 'Military Domination'); }
  } });
  game.refreshVisibility();
  return { reply: { t: 'ack', scenario: { name: 'fbrecap', arena: tileAt(fields[0].field.x, fields[0].field.z), A: [], B: [], fb: { home: { id: home.id, x: home.x, z: home.z }, fields: fields.map((f) => f.field), endAt: END_RECAP } } } };
}
