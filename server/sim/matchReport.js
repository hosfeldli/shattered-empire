// Counters you can see, and the end-of-match report (fb/matchreport, 2026-12-22; Round 4 of the fun and visuals plan).
//
// 1. Counter markers. damageActionTarget (actionCombat.js) calls counterMark on every unit hit. The class multiplier of the
//    hit (counterClass: the same weapon-class factors the damage uses, nothing situational like cover or facing) is read
//    against two bars: at or over EFFECTIVE the hit is a counter ("Effective"), at or under RESISTED it is the target's
//    armour or class shrugging it off ("Resisted"). A marker is a compact 'cx' event { k, a = b = the target's hex, t, d: 1
//    effective / -1 resisted } (~45 bytes), at most one per target per CX.per seconds and CX.budget a second per match, so a
//    large battle adds a small, bounded stream. The client pools and aggregates them (Hud.Counters.cs).
// 2. Battle counter summaries. recordEngagement (actionGame.js) tallies each kill by victim owner, killer owner, victim type
//    and killer type (battle.kt); engagementReports puts counterLine's sentence in each side's after-action notice ("Your
//    tanks lost 6 to anti-armor squads (a hard counter).").
// 3. Adaptation notices. When the AI's composition response (actionAIComposition.announce) tells a human side it is
//    answering its army (c.told), reportStep sends that side a short 'adapt' notice ("The Red Pact is massing anti-armor
//    squads and field guns against your armour."); the client shows it as a small intel strip (Hud.Counters.cs).
// 4. The match report. reportStep (once a second, the 'warzone' task) samples every side's army value (materials + 2 x
//    energy of its units, actionAIComposition.unitValue) every `step` seconds into one shared time axis, halving the samples
//    (pairwise means) and doubling the step whenever REPORT.cap is reached, so a 100-minute 8-player match keeps at most
//    8 x 120 numbers. It also keeps the key battles (engagementReports, merged by place and time, the biggest REPORT.battles),
//    base captures and outposts taken from a player (actionCapture.js), the AIs' biggest moves (objective changes and plan
//    notes, read from civ.aiPlan; actionAI*.js is untouched) and, in the Blight modes, the waves, the Mire's strength and its
//    big moves (horde.js h.wave / h.count, mireMoves.js h.mv). reportWire puts it on the game-over message (`report`).
//
// The report is plain JSON on the game (g.matchReport), saved with the match (persist.js) and never read by the simulation.
import { ACTION_UNITS } from './actionDefinitions.js';
import { WEAPONS, AA_WEAPONS, AA_DAMAGE, weaponVs } from './weapons.js';
import { SMALL_ARMS } from './actionUpgrades.js';
import { COUNTER_UNITS, COUNTER_WIN } from './counterTable.js';
import { emit } from './combat.js';
import { WEAPON_KEYS } from './weapons.js';
import { centerOf, distance } from './actionNavigation.js';
import { directRecap } from './matchRecap.js';   // fb/cinecam: the end-of-match recap's director
import { ENEMY_LOWER } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names

// (actionAIComposition's unitValue and edge, repeated here: importing the AI from combat would close an import cycle)
const unitValue = (t) => { const d = ACTION_UNITS[t], c = d?.cost || {}; return ((c.materials || 0) + 2 * (c.energy || 0)) / (d?.batch || 1); };
const IDX = Object.fromEntries(COUNTER_UNITS.map((t, i) => [t, i]));
const edge = (a, b) => { const i = IDX[a], j = IDX[b]; return i == null || j == null ? 0 : (COUNTER_WIN[i][j] - COUNTER_WIN[j][i]) / 100; };

export const CX = { effective: 1.45, resisted: .4, per: 2, budget: 30 };
export const REPORT = { step: 10, cap: 120, battles: 24, captures: 80, moves: 48, waves: 120, mire: 60, wireMoves: 10, every: 2,
  // fb/cinecam (the recap's timeline): eliminations kept, heavy strikes kept, the window strikes are counted over (s), the
  // heavy impacts in one coarse cell (strikeCell hexes) that make a strike
  falls: 16, strikes: 24, strikeWindow: 20, strikeMin: 8, strikeCell: 6 };
// heavy indirect and air-delivered weapons whose impacts make a strike (fb/cinecam)
const STRIKE_WEAPONS = new Set(['howitzer', 'himars', 'bombs', 'missile', 'rockets', 'mortar', 'drone_strike']);
const STRIKE_IDX = new Set(WEAPON_KEYS.map((k, i) => STRIKE_WEAPONS.has(k) ? i : -1).filter((i) => i >= 0));

// ------------------------------------------------------------------ counter markers

/** The weapon-class part of a hit's damage multiplier (actionCombat.damageActionTarget's class factors, in its order). */
export function counterClass(weapon, d) {
  const profile = WEAPONS[weapon];
  if (!profile || !d) return 1;
  let m = weaponVs(weapon, d);
  if (!m) return 0;
  if (d.air && !d.kamikaze && AA_WEAPONS.has(weapon)) m *= AA_DAMAGE;
  if (d.aaVulnerable && (profile.targets.includes('air') || profile.targets.includes('lowair'))) m *= d.aaVulnerable;
  if (d.groundFireVulnerable && (AA_WEAPONS.has(weapon) || weapon === 'autocannon')) m *= d.groundFireVulnerable;
  if (d.move === 'tracked') m *= profile.vsArmor ?? 1;
  else if (d.move === 'wheeled') m *= profile.vsLight ?? profile.vsArmor ?? 1;
  if (d.move === 'tracked' && SMALL_ARMS.has(weapon)) m *= .5;
  else if (d.move === 'infantry') m *= profile.vsInf ?? 1;
  return m;
}

/**
 * From damageActionTarget, for a unit target (d its definition) hit by a hostile source: a 'cx' marker event when the
 * class multiplier is strong either way, within the per-target and per-second limits. Blight creatures (either side)
 * make none: the Mire's mass would only be clutter.
 */
export function counterMark(game, target, source, weapon, d) {
  const sec = Math.floor(game.time);
  if (game.cxSec !== sec) { game.cxSec = sec; game.cxLeft = CX.budget; }
  if (!(game.cxLeft > 0) || d.cat === 'horde' || target.inside) return;
  const m = counterClass(weapon, d);
  const eff = m >= CX.effective, res = m > 0 && m <= CX.resisted;
  if (!eff && !res) return;
  const shooter = game.units.get(source.id);
  if (shooter && ACTION_UNITS[shooter.type]?.cat === 'horde') return;
  const seen = game.cxSeen ??= new Map();
  const last = seen.get(target.id);
  if (last !== undefined && game.time - last < CX.per) return;
  if (seen.size >= 256) for (const [id, t] of seen) if (game.time - t >= CX.per) seen.delete(id);
  seen.set(target.id, game.time);
  game.cxLeft--;
  emit(game, { k: 'cx', a: target.tile, b: target.tile, t: target.id, d: eff ? 1 : -1 });
}

// ------------------------------------------------------------------ battle counter summaries

const PLURAL = {
  rifle_squad: 'rifle squads', militia: 'militia', engineer: 'engineers', anti_armor: 'anti-armor squads', mortar_team: 'mortar teams',
  special_forces: 'special forces', exo_infantry: 'IFVs', scout_buggy: 'scout buggies', armored_car: 'armored cars', technical: 'technicals',
  repair_drone_team: 'repair drone teams', repair_drone: 'repair drones', field_gun: 'field guns', mech_infantry: 'mechanized infantry', tank: 'tanks', sp_artillery: 'SP guns',
  air_defense: 'AA vehicles', missile_battery: 'missile batteries', helicopter: 'helicopters', fighter: 'Warthogs', jet_fighter: 'fighter jets',
  bomber: 'bombers', oneway_drone: 'strike drones', autonomous_tank: 'autonomous tanks', recon_drone: 'recon drones',
  defence: 'defences', mire: ENEMY_LOWER,
};
/** A unit type's plural for the summaries (falls back on its name). */
export const plural = (t) => PLURAL[t] || (ACTION_UNITS[t]?.name ? ACTION_UNITS[t].name.toLowerCase() + 's' : 'units');
const killerKind = (game, source) => {
  const u = game.units.get(source.id);
  if (!u) return source.isUnit ? null : 'defence';
  return ACTION_UNITS[u.type]?.cat === 'horde' ? 'mire' : u.type;
};

/** From recordEngagement when a unit target dies: the kill by victim and killer (owner and type). */
export function tallyKill(game, battle, target, source) {
  if (!target.isUnit || ACTION_UNITS[target.type]?.cat === 'horde') return;
  const kt = killerKind(game, source);
  if (!kt) return;
  const key = target.owner + '|' + source.owner + '|' + target.type + '|' + kt;
  const m = battle.kt ??= {};   // plain: engagements are saved with the match
  m[key] = (m[key] || 0) + 1;
}

/**
 * One side's counter sentence for a battle's notice, or '' (needs three kills of one kind). The pair told is the one that
 * says most about counters: kills count more where the killer's type beats the victim's (the counter table's edge) and
 * half where a type killed its own kind (an even trade says nothing about counters).
 */
export function counterLine(battle, side) {
  if (!battle.kt) return '';
  let loss = null, kill = null;
  const score = (n, vt, kt) => n * (vt === kt ? .5 : 1 + Math.max(0, edge(kt, vt)));
  for (const [key, n] of Object.entries(battle.kt)) {
    if (n < 3) continue;
    const [vo, ko, vt, kt] = key.split('|');
    const s = score(n, vt, kt);
    if (+vo === side && (!loss || s > loss.s)) loss = { n, vt, kt, s };
    else if (+ko === side && +vo !== side && (!kill || s > kill.s)) kill = { n, vt, kt, s };
  }
  if (loss && loss.s >= (kill?.s || 0)) {
    const hard = edge(loss.kt, loss.vt) >= .5 ? ' (a hard counter)' : '';
    return `Your ${plural(loss.vt)} lost ${loss.n} to ${loss.kt === 'defence' ? 'enemy defences' : plural(loss.kt)}${hard}.`;
  }
  if (kill) return `Your ${plural(kill.kt)} destroyed ${kill.n} ${plural(kill.vt)}.`;
  return '';
}

// ------------------------------------------------------------------ the report

export function reportState(g) {
  return g.matchReport ??= { v: 2, step: REPORT.step, army: {}, econ: {}, mire: [], n: 0, battles: [], caps: [], moves: [], waves: [], mm: [],
    ai: {}, told: {}, wave: 0, mvSeq: 0, pollAt: 0,
    // fb/cinecam: the recap's timeline (first contact, eliminations, strikes) and the event-stream cursor the strikes read from
    first: null, falls: [], strikes: [], evSeq: g.eventSeq || 0, sw: null, swAt: 0 };
}

const sides = (g) => g.civs.filter((c) => !c.isRebel && !c.horde);

function sample(g, rep) {
  const vals = new Float64Array(g.civs.length);
  for (const u of g.units.values()) {
    const d = ACTION_UNITS[u.type];
    if (!d || d.cat === 'horde' || d.cat === 'support' || !(u.hp > 0)) continue;
    if (u.owner >= 0 && u.owner < vals.length) vals[u.owner] += unitValue(u.type);
  }
  for (const c of sides(g)) (rep.army[c.id] ??= new Array(rep.n).fill(0)).push(Math.round(vals[c.id]));
  // fb/cinecam: every side's income (materials + 2 x energy a minute) on the same axis: the recap's economy curve
  const econ = rep.econ ??= {};
  for (const c of sides(g)) (econ[c.id] ??= new Array(rep.n).fill(0)).push(c.alive ? Math.round(((c.rates?.materials || 0) + 2 * (c.rates?.energy || 0)) * 60) : 0);
  if (g.horde) rep.mire.push(Math.round(g.horde.count || 0));
  rep.n++;
  if (rep.n >= REPORT.cap) {
    const half = (a) => { const out = []; for (let i = 0; i < a.length; i += 2) out.push(i + 1 < a.length ? Math.round((a[i] + a[i + 1]) / 2) : a[i]); return out; };
    for (const k of Object.keys(rep.army)) rep.army[k] = half(rep.army[k]);
    for (const k of Object.keys(rep.econ || {})) rep.econ[k] = half(rep.econ[k]);
    if (rep.mire.length) rep.mire = half(rep.mire);
    rep.n = Math.ceil(rep.n / 2);
    rep.step *= 2;
  }
}

/** Keeps the list at cap by dropping the least weighty entry (the oldest of equals). */
function capList(list, cap, weight) {
  while (list.length > cap) {
    let k = 0;
    for (let i = 1; i < list.length; i++) if (weight(list[i]) < weight(list[k])) k = i;
    list.splice(k, 1);
  }
}

function addMove(g, rep, civ, w, text, tile = -1) {
  const t = Math.round(g.time);
  if (rep.moves.some((m) => m.c === civ.id && m.x === text && t - m.t < 600)) return;
  rep.moves.push({ t, c: civ.id, w, x: text, k: tile });   // k (fb/cinecam): the target site's hex, where the recap films it; -1 none
  capList(rep.moves, REPORT.moves, (m) => m.w * 1e6 + m.t);
}

const NOTE_MOVES = [
  [/^(\d+)-axis assault on (.+)\.$/, 4, (m) => `${m[1]}-axis assault on ${m[2]}`, 2],
  [/^Strategic strike on (.+)\.$/, 5, (m) => `Strategic strike on ${m[1]}`, 1],
  [/^Massed (.+) seen: shifting production to (.+)\.$/, 2, (m) => `Countered massed ${m[1]} with ${answerPlural(m[2])}`, 0],
  [/^Artillery preparation on (.+)\.$/, 2, (m) => `Artillery preparation on ${m[1]}`, 1],
  [/^Strategic Missile Facility under construction/, 3, () => 'Began a strategic missile programme', 0],
  [/^Raiders sent to (.+)\.$/, 1, (m) => `Raided ${m[1]}`, 1],
];   // [pattern, weight, text, the group naming the target site (0: none; fb/cinecam)]

/** fb/cinecam: the hex of the site of this name, or -1. */
const siteTile = (g, name) => { if (!name) return -1; const s = g.sites?.find((x) => x.name === name); return s ? s.tile : -1; };
const STATE_MOVES = { 'Final Assault': [5, (s) => `Final assault on ${s}`], Attacking: [3, (s) => `Attacked ${s}`], Defending: [2, (s) => `Fell back to defend ${s}`] };

let NAME_TYPE = null;
/** "Anti-Armor Squad and Field Gun" (the AI's note) -> "anti-armor squads and field guns". */
function answerPlural(names) {
  NAME_TYPE ??= new Map(Object.entries(ACTION_UNITS).map(([t, d]) => [d.name, t]));
  const parts = names.split(/, | and /).map((n) => NAME_TYPE.has(n) ? plural(NAME_TYPE.get(n)) : n.toLowerCase());
  return parts.length > 1 ? parts.slice(0, -1).join(', ') + ' and ' + parts.at(-1) : parts[0];
}

function pollAI(g, rep) {
  for (const civ of g.civs) {
    const p = civ.aiPlan;
    if (!p || !civ.alive || civ.human) continue;
    const st = rep.ai[civ.id] ??= { s: p.state, tg: p.target, nt: g.time };
    // objective changes
    if (p.state !== st.s || p.target !== st.tg) {
      st.s = p.state; st.tg = p.target;
      const mv = STATE_MOVES[p.state], site = g.siteById?.get(p.target)?.name;
      if (mv && site) addMove(g, rep, civ, mv[0], mv[1](site), g.siteById.get(p.target)?.tile ?? -1);
    }
    // plan notes (newest first) since the last poll
    const notes = p.notes || [];
    let newest = st.nt;
    for (let i = 0; i < notes.length && notes[i].time > st.nt; i++) {
      newest = Math.max(newest, notes[i].time);
      for (const [re, w, text, at] of NOTE_MOVES) { const m = re.exec(notes[i].text); if (m) { addMove(g, rep, civ, w, text(m), at ? siteTile(g, m[at]) : -1); break; } }
    }
    st.nt = newest;
    // the composition response told a human side it is answering its army: a short notice of its own
    const told = p.comp?.told;
    if (told) for (const o of Object.keys(told)) {
      const key = civ.id + ':' + o;
      if (rep.told[key] === told[o]) continue;
      const first = rep.told[key] === undefined && g.time - told[o] > REPORT.every + 1;
      rep.told[key] = told[o];
      if (first) continue;   // told before this report began (a restored older save): not news
      const note = notes.find((n) => /^Massed .+ seen: shifting production to /.test(n.text));
      const m = note && /^Massed (.+) seen: shifting production to (.+)\.$/.exec(note.text);
      if (!m) continue;
      g.notify(+o, `${civ.name || 'The enemy'} is massing ${answerPlural(m[2])} against your ${m[1]}.`, { kind: 'adapt', level: 'info' });   // (no title: a titled note is an outcome card)
    }
  }
}

function pollHorde(g, rep) {
  const h = g.horde;
  if (!h) return;
  if (h.wave > rep.wave) {
    for (let w = rep.wave + 1; w <= h.wave; w++) rep.waves.push({ w, t: Math.round(g.time) });
    rep.wave = h.wave;
    if (rep.waves.length > REPORT.waves) rep.waves.splice(0, rep.waves.length - REPORT.waves);
  }
  for (const e of h.mv?.list || []) if (e.id > rep.mvSeq) {
    rep.mvSeq = e.id;
    rep.mm.push({ t: Math.round(e.t0 ?? g.time), k: e.k, w: h.wave });
    if (rep.mm.length > REPORT.mire) rep.mm.shift();
  }
}

/** Once a second from the 'warzone' task (actionGame.js). */
export function reportStep(g) {
  if (g.over || g.sandbox && !g.reportStaged) return;
  const rep = reportState(g);
  while (g.time >= rep.n * rep.step) sample(g, rep);
  if (g.time >= rep.pollAt) { rep.pollAt = g.time + REPORT.every; pollAI(g, rep); pollHorde(g, rep); }
  scanStrikes(g, rep);
}

/**
 * fb/cinecam: heavy strikes for the recap, read once a second from the event stream since the last read (no hook in the
 * combat code). Each heavy indirect or air-delivered impact counts in a coarse cell (REPORT.strikeCell hexes) for
 * REPORT.strikeWindow s; a cell with strikeMin impacts or more becomes a strike { t, k (hex), w (dominant weapon), n,
 * v (the side struck most), c -1 }. A strategic warhead ('mimpact') is always one { w: 'warhead', c: its owner }.
 * Bounded: one small map per window (256 cells at most), the REPORT.strikes heaviest kept. The window is plain objects
 * (integer keys), so a save restores it exactly and a restored match records the same strikes.
 */
function scanStrikes(g, rep) {
  const ev = g.events;
  rep.falls ??= []; rep.strikes ??= []; rep.econ ??= {};
  if (ev?.length) readStrikes(g, rep, ev);
  // the window closes on the clock alone (a restored match with no events yet keeps the same cadence)
  if (g.time >= rep.swAt) closeStrikes(g, rep);
}

/** The heavy impacts since the last read, counted into the window's cells. */
function readStrikes(g, rep, ev) {
  let lo = 0, hi = ev.length;
  while (lo < hi) { const m = (lo + hi) >> 1; if (ev[m].i <= rep.evSeq) lo = m + 1; else hi = m; }
  for (let k = lo; k < ev.length; k++) {
    const e = ev[k];
    if (e.k === 'mimpact') {
      if (!e.h && e.b >= 0) addStrike(rep, { t: Math.round(g.time), k: e.b, w: 'warhead', n: 1, c: e.o ?? -1, v: -1 });
      continue;
    }
    if (e.k !== 'impact' || !STRIKE_IDX.has(e.w) || !(e.b >= 0) || e.bx == null || e.bz == null) continue;
    const key = Math.floor(e.bx / REPORT.strikeCell) * 4096 + Math.floor(e.bz / REPORT.strikeCell);
    const sw = rep.sw ??= { cells: {}, size: 0 };
    let c = sw.cells[key];
    if (!c) { if (sw.size >= 256) continue; c = sw.cells[key] = { n: 0, k: e.b, w: {}, v: {} }; sw.size++; }
    c.n++;
    c.w[e.w] = (c.w[e.w] || 0) + 1;
    const victim = e.t != null ? (g.units.get(e.t) ?? g.buildings?.get(e.t)) : null;
    if (victim && victim.owner >= 0) c.v[victim.owner] = (c.v[victim.owner] || 0) + 1;
  }
  rep.evSeq = ev[ev.length - 1].i;
}

function closeStrikes(g, rep) {
  rep.swAt = g.time + REPORT.strikeWindow;
  if (!rep.sw) return;
  const top = (m) => { let best = -1, n = -1; for (const key in m) if (m[key] > n) { n = m[key]; best = +key; } return best; };
  for (const key in rep.sw.cells) {
    const c = rep.sw.cells[key];
    if (c.n >= REPORT.strikeMin) addStrike(rep, { t: Math.round(g.time - REPORT.strikeWindow * .5), k: c.k, w: WEAPON_KEYS[top(c.w)] || 'howitzer', n: c.n, c: -1, v: top(c.v) });
  }
  rep.sw = null;
}

function addStrike(rep, s) {
  // the same weapon on the same place within a minute: one longer strike
  const same = rep.strikes.find((x) => x.w === s.w && x.k === s.k && s.t - x.t <= 60);
  if (same) { same.n += s.n; return; }
  rep.strikes.push(s);
  capList(rep.strikes, REPORT.strikes, (x) => (x.w === 'warhead' ? 1e9 : 0) + x.n * 1e4 + x.t / 1e4);
}

/**
 * fb/cinecam: a side was eliminated (actionGame.checkVictory, before its bases are cleared): when, where its last base
 * stood, whether it conceded (q) and who last took a site from it (by), for the recap.
 */
export function noteFall(g, civ, quit) {
  if (g.sandbox && !g.reportStaged) return;
  const rep = reportState(g);
  if (rep.falls.some((f) => f.c === civ.id)) return;
  const base = g.sites.find((s) => s.owner === civ.id && s.hq) || g.sites.find((s) => s.owner === civ.id && s.slots) || g.sites.find((s) => s.owner === civ.id);
  let last = null;
  for (let i = rep.caps.length - 1; i >= 0; i--) if (rep.caps[i].p === civ.id) { last = rep.caps[i]; break; }
  rep.falls.push({ t: Math.round(g.time), c: civ.id, k: base?.tile ?? last?.k ?? -1, q: quit ? 1 : 0, by: last ? last.o : -1 });
  if (rep.falls.length > REPORT.falls) rep.falls.shift();
}

/** From engagementReports: a reported engagement, merged with one at the same place a moment before. */
export function noteBattle(g, b) {
  if (g.sandbox && !g.reportStaged) return;
  const rep = reportState(g);
  const same = rep.battles.find((r) => r.n === b.name && r.e >= b.from - 45);
  // so (fb/cinecam): who held the battle's site when it was first reported, so who was attacking
  const r = same || { t: Math.round(b.from), e: 0, n: b.name, o: [], l: {}, d: 0, tile: b.tile, so: g.sites?.find((s) => s.name === b.name)?.owner ?? -1 };
  if (!same) rep.battles.push(r);
  // fb/cinecam: first contact, the earliest reported fighting (kept even when its battle is capped away)
  if (!rep.first || b.from < rep.first.t) rep.first = { t: Math.round(b.from), k: b.tile, o: [...b.owners], n: b.name };
  r.e = Math.round(Math.max(r.e, b.last)); r.t = Math.min(r.t, Math.round(b.from)); r.d = Math.round(r.d + b.damage);
  for (const o of b.owners) if (!r.o.includes(o)) r.o.push(o);
  for (const [o, n] of Object.entries(b.losses || {})) r.l[o] = (r.l[o] || 0) + n;
  capList(rep.battles, REPORT.battles, battleSize);
}
const battleSize = (r) => Object.values(r.l).reduce((s, n) => s + n, 0) * 400 + r.d;

/** From actionCapture.js: a site changed hands (prev: its owner before, -1 neutral). Outposts count when taken from a player. */
export function noteCapture(g, site, prev) {
  if (g.sandbox && !g.reportStaged) return;
  if (!site.slots && prev < 0) return;
  const rep = reportState(g);
  rep.caps.push({ t: Math.round(g.time), o: site.owner, p: prev, n: site.name, b: site.slots ? 1 : 0, k: site.tile ?? -1 });
  capList(rep.caps, REPORT.captures, (c) => c.b * 1e7 + (c.p >= 0 ? 5e6 : 0) + c.t);
}

/** The report on the game-over message: a final sample, the key battles, captures, the AIs' biggest moves, the Blight's waves. */
export function reportWire(g) {
  const rep = g.matchReport;
  if (!rep) return undefined;
  const end = Math.round(Math.max(g.time, (rep.n - 1) * rep.step));   // (the later only in a staged capture: devReportScenario.js)
  const army = [], econ = [];
  for (const c of sides(g)) army.push({ c: c.id, v: (rep.army[c.id] || []).slice() });
  // fb/cinecam: every side's income on the same axis, with its own last point
  for (const c of sides(g)) econ.push({ c: c.id, v: (rep.econ?.[c.id] || []).slice() });
  if (!g.reportStaged) for (const e of econ) { const c = g.civs[e.c]; e.v.push(c?.alive ? Math.round(((c.rates?.materials || 0) + 2 * (c.rates?.energy || 0)) * 60) : 0); }
  // the last point: the armies as they stand at the end
  const tail = new Float64Array(g.civs.length);
  for (const u of g.units.values()) { const d = ACTION_UNITS[u.type]; if (d && d.cat !== 'horde' && d.cat !== 'support' && u.hp > 0 && u.owner >= 0 && u.owner < tail.length) tail[u.owner] += unitValue(u.type); }
  if (!g.reportStaged) for (const a of army) a.v.push(Math.round(tail[a.c]));   // (a staged capture's history ends with its own samples)
  // the weightiest moves; among equals, spread over the match (each next pick the furthest in time from those taken)
  const moves = [], pool = [...rep.moves].sort((a, b) => b.w - a.w || a.t - b.t);
  while (moves.length < REPORT.wireMoves && pool.length) {
    const w = pool[0].w;
    let k = 0, far = -1;
    for (let i = 0; i < pool.length && pool[i].w === w; i++) {
      const d = moves.length ? Math.min(...moves.map((m) => Math.abs(m.t - pool[i].t))) : -pool[i].t;
      if (d > far) { far = d; k = i; }
    }
    moves.push(pool.splice(k, 1)[0]);
  }
  moves.sort((a, b) => a.t - b.t);
  const wire = {
    v: 2, step: rep.step, end, army, econ,
    ...(g.horde ? { mire: [...rep.mire, Math.round(g.horde.count || 0)], waves: rep.waves, mm: rep.mm, mc: g.horde.civ } : {}),
    battles: [...rep.battles].sort((a, b) => a.t - b.t).map((r) => ({ t: r.t, e: r.e, n: r.n, o: r.o, l: r.l, s: Math.round(battleSize(r) / 400), k: r.tile ?? -1, so: r.so ?? -1 })),
    caps: rep.caps, moves,
    // fb/cinecam: the recap's timeline (first contact, eliminations, heavy strikes)
    first: rep.first || null, falls: rep.falls || [], strikes: [...(rep.strikes || [])].sort((a, b) => a.t - b.t),
  };
  // fb/cinecam: the director's cut of the match (matchRecap.js), from the report and every AI intent with a place
  // (the card above shows only the top ten moves); a failure only costs the recap, never the game-over message
  try { wire.recap = directRecap(wire, recapContext(g), (rep.moves || []).filter((m) => m.k >= 0)); }
  catch (e) { wire.recap = null; }
  return wire;
}

/** fb/cinecam: the names, teams and result the recap director reads (plain data, so directRecap stays a pure function). */
function recapContext(g) {
  const names = {}, teams = {};
  for (const c of g.civs) { names[c.id] = c.name || `Side ${c.id + 1}`; teams[c.id] = c.team ?? c.id; }
  // the nearest named site to a hex: where a strike or a fall is said to be
  const named = (g.sites || []).filter((s) => s.name);
  const placeOf = (tile) => {
    if (!(tile >= 0) || !named.length) return null;
    const p = centerOf(tile);
    let best = null, d = Infinity;
    for (const s of named) { const e = distance(p, s); if (e < d) { d = e; best = s; } }
    return best?.name || null;
  };
  return { names, teams, winner: g.winner || null, horde: g.horde ? { civ: g.horde.civ } : null, placeOf };
}
