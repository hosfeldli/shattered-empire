// The end-of-match recap's director (fb/cinecam, 2026-12-28; user: "make an end of match summary cinematic using AI and
// played moves").
//
// A deterministic "director" that reads what the match recorded (matchReport.js reportWire: every side's army and income
// over the match, the key battles with where they were and who held the ground, captures, first contact, eliminations,
// heavy strikes, and the AI commanders' intents: their objective changes and plan notes with the site they named) and cuts
// it into a 45-90 s story in four chapters:
//   The Opening        the first bases claimed and first contact;
//   Escalation         the heaviest fighting, strikes and AI offensives before the turning point;
//   The Turning Point  the moment the eventual winner took the lead for good (the army curves: the last time its lead
//                      crossed from behind to ahead, else the steepest rise of its lead) and the event that made it;
//   The Final Act      the last captures and eliminations, then the result.
// Each chosen moment is a beat { t, k (hex), kind, cap ("Minute 23: Ashfall storms Signal Point"), sub (the AI's intent
// when one led to it: "Ashfall's plan: 3-axis assault on Signal Point"), shot (the client's shot type), d (seconds), o }.
// Nothing here calls out of the process or reads the simulation: plain data in, plain data out (the client films it:
// Unity Hud.Recap.cs / GameBootstrap.Recap.cs). Same report, same recap.

export const RECAP = {
  v: 1,
  title: 4, card: 3.4, outro: 5.5,          // seconds of the title card, each chapter card and the closing card
  minTotal: 45, maxTotal: 90,               // the whole recap's length
  shot: { min: 5.5, base: 7, max: 11 },     // a beat's length (the turning point and the final beat hold longer)
  spacing: 50,                              // seconds of match time between two beats of one chapter
};

const CHAPTERS = { opening: 'The Opening', escalation: 'Escalation', turning: 'The Turning Point', finale: 'The Final Act' };

const minute = (t) => Math.max(1, Math.round(t / 60));
const sum = (o) => Object.values(o || {}).reduce((s, n) => s + (+n || 0), 0);

/** "Attacked Signal Point" (a report move) as a sentence with its commander: "Ashfall attacks Signal Point". */
export function verbify(name, text) {
  const rules = [
    [/^(\d+)-axis assault on (.+)$/, (m) => `${name} opens a ${m[1]}-axis assault on ${m[2]}`],
    [/^Strategic strike on (.+)$/, (m) => `${name} orders a strategic strike on ${m[1]}`],
    [/^Countered massed (.+) with (.+)$/, (m) => `${name} answers massed ${m[1]} with ${m[2]}`],
    [/^Artillery preparation on (.+)$/, (m) => `${name} shells ${m[1]} ahead of the assault`],
    [/^Began a strategic missile programme$/, () => `${name} begins a strategic missile programme`],
    [/^Raided (.+)$/, (m) => `${name} raids ${m[1]}`],
    [/^Final assault on (.+)$/, (m) => `${name} begins its final assault on ${m[1]}`],
    [/^Attacked (.+)$/, (m) => `${name} attacks ${m[1]}`],
    [/^Fell back to defend (.+)$/, (m) => `${name} falls back to defend ${m[1]}`],
  ];
  for (const [re, f] of rules) { const m = re.exec(text); if (m) return f(m); }
  return `${name}: ${text}`;
}

/** The time of sample i of n on the report's axis (the last sample is the end of the match). */
const timeOf = (rep, i, n) => i === n - 1 ? rep.end : Math.min(rep.end, i * rep.step);

/** Every team's army value at each sample (from rep.army; sides grouped by ctx.teams). */
function teamSeries(rep, ctx) {
  const teams = new Map();
  let n = 0;
  for (const a of rep.army || []) n = Math.max(n, a.v?.length || 0);
  for (const a of rep.army || []) {
    const team = ctx.teams?.[a.c] ?? a.c;
    const s = teams.get(team) || (teams.set(team, new Array(n).fill(0)).get(team));
    for (let i = 0; i < (a.v?.length || 0); i++) s[i] += +a.v[i] || 0;
  }
  return { teams, n };
}

/**
 * The turning point: the time the winner's team took the lead for good, and how. A comeback (it was clearly behind, then
 * its lead crossed above zero and stayed there) is the last such crossing; otherwise the steepest three-sample rise of its
 * lead in the middle of the match. Null without a winner or curves.
 */
export function turningPoint(rep, ctx) {
  const win = ctx.winner?.civ;
  if (win == null || win < 0 || !(rep.end > 0)) return null;
  const { teams, n } = teamSeries(rep, ctx);
  const mine = teams.get(ctx.teams?.[win] ?? win);
  if (!mine || n < 4 || teams.size < 2) return null;
  const lead = new Array(n);
  for (let i = 0; i < n; i++) {
    let rival = 0;
    for (const [t, s] of teams) if (s !== mine) rival = Math.max(rival, s[i]);
    lead[i] = (mine[i] - rival) / Math.max(1, mine[i] + rival);
  }
  // a comeback: the last crossing from behind, after being clearly behind, that the lead never gave back
  let cross = -1, behind = false;
  for (let i = 1; i < n; i++) {
    if (lead[i - 1] < -.08) behind = true;
    if (behind && lead[i - 1] <= .02 && lead[i] > .02) cross = i;
  }
  if (cross > 0 && lead.slice(cross).every((x) => x > -.02)) return { t: Math.round(timeOf(rep, cross, n)), comeback: true };
  // else the steepest rise of the lead between 15% and 92% of the match
  let best = -1, rise = -Infinity;
  for (let i = 3; i < n; i++) {
    const t = timeOf(rep, i, n);
    if (t < rep.end * .15 || t > rep.end * .92) continue;
    const d = lead[i] - lead[i - 3];
    if (d > rise) { rise = d; best = i; }
  }
  if (best < 0 || rise < .05) return null;
  return { t: Math.round((timeOf(rep, best - 2, n) + timeOf(rep, best, n)) / 2), comeback: false };
}

/** Every moment the match recorded, as a candidate beat with a weight. */
function candidates(rep, ctx, intents) {
  const N = (id) => ctx.names?.[id] ?? `Side ${id + 1}`;
  const place = (k, fallback) => fallback || ctx.placeOf?.(k) || 'the front';
  const out = [];
  const capsUsed = new Set();
  // the AI's intent behind a fight: its latest move naming this place shortly before or during it
  const intentFor = (owners, k, n, t0, t1) => {
    let best = null;
    for (const m of intents || []) {
      if (!owners.includes(m.c) || m.t < t0 - 240 || m.t > t1) continue;
      if (m.k !== k && !(n && typeof m.x === 'string' && m.x.endsWith(n))) continue;
      if (!best || m.w > best.w || m.w === best.w && m.t > best.t) best = m;
    }
    return best;
  };
  const plan = (m) => m ? `${N(m.c)}'s plan: ${m.x.charAt(0).toLowerCase()}${m.x.slice(1)}` : '';

  if (rep.first && rep.first.k >= 0 && rep.first.o?.length >= 2) {
    const [a, b] = rep.first.o;
    out.push({ t: rep.first.t, k: rep.first.k, kind: 'first', w: 4, o: [a, b], shot: 'track',
      cap: `First contact: ${N(a)} and ${N(b)} clash near ${place(rep.first.k, rep.first.n)}` });
  }
  for (const b of rep.battles || []) {
    if (!(b.k >= 0)) continue;
    const owners = (b.o || []).filter((o) => o >= 0), n = b.n || place(b.k);
    if (owners.length < 2) continue;
    const loss = (o) => +(b.l?.[o] || 0), total = sum(b.l);
    const held = b.so >= 0 && owners.includes(b.so) ? b.so : -1;
    // the side that came to fight: not the holder; the one that lost or dealt the most otherwise
    const att = held >= 0 ? owners.filter((o) => o !== held).sort((x, y) => loss(y) - loss(x))[0] : owners[0];
    const cap = (rep.caps || []).find((c) => c.n === n && c.t >= b.t - 20 && c.t <= (b.e || b.t) + 90 && c.p === held && held >= 0 && c.o !== held);
    const intent = intentFor(owners, b.k, n, b.t, b.e || b.t);
    let text, w = 2 + (b.s || 0), shot = held >= 0 ? 'orbit' : 'track';
    if (cap) { text = `${N(cap.o)} storms ${n}`; capsUsed.add(cap); w += 4; }
    else if (held >= 0 && loss(att) >= Math.max(3, loss(held) * 1.5)) text = `${N(held)} holds ${n} against ${N(att)}`;
    else if (held >= 0 && loss(held) >= Math.max(3, loss(att) * 1.5)) text = `${N(att)} breaks the defenders of ${n}`;
    else {
      const [x, y] = [...owners].sort((p, q) => loss(p) - loss(q));   // x lost least
      if (loss(y) >= Math.max(3, loss(x) * 1.8)) text = `${N(x)} routs ${N(y)} near ${n}`;
      else if (total >= 10) text = `${N(x)} and ${N(y)} trade heavy losses near ${n}`;
      else text = `${N(owners[0])} and ${N(owners[1])} skirmish near ${n}`;
    }
    if (total >= 30) shot = 'command';
    out.push({ t: b.t, e: b.e || b.t, k: b.k, kind: 'battle', w, o: owners, shot, cap: text, sub: plan(intent), lost: total, n });
  }
  for (const c of rep.caps || []) {
    if (capsUsed.has(c) || !(c.k >= 0)) continue;
    if (!c.b && c.p < 0) continue;
    const text = c.p >= 0 ? `${N(c.o)} takes ${c.n} from ${N(c.p)}` : `${N(c.o)} claims ${c.n}`;
    out.push({ t: c.t, k: c.k, kind: 'capture', w: (c.b ? 3 : 1.2) + (c.p >= 0 ? 3 : 0), o: c.p >= 0 ? [c.o, c.p] : [c.o], shot: 'orbit', cap: text, n: c.n, base: !!c.b });
  }
  for (const s of rep.strikes || []) {
    if (!(s.k >= 0)) continue;
    const at = place(s.k), v = s.v >= 0 ? N(s.v) : null;
    let text;
    if (s.w === 'warhead') text = s.c >= 0 ? `${N(s.c)} launches a strategic strike on ${at}` : `A strategic warhead falls on ${at}`;
    else if (s.w === 'bombs') text = v ? `Bombers pound ${v} near ${at}` : `Bombers pound ${at}`;
    else if (s.w === 'missile') text = v ? `Missiles rain on ${v} near ${at}` : `Missiles rain on ${at}`;
    else if (s.w === 'drone_strike') text = v ? `Strike drones hit ${v} near ${at}` : `Strike drones hit ${at}`;
    else text = v ? `Artillery hammers ${v}'s lines near ${at}` : `Artillery hammers ${at}`;
    out.push({ t: s.t, k: s.k, kind: 'strike', w: s.w === 'warhead' ? 10 : Math.min(6, 1.5 + s.n / 10), o: [s.c, s.v].filter((o) => o >= 0), shot: s.w === 'warhead' ? 'strike' : 'wide', cap: text });
  }
  for (const f of rep.falls || []) {
    if (!(f.k >= 0)) continue;
    const text = f.q ? `${N(f.c)} concedes` : f.by >= 0 ? `${N(f.by)} destroys ${N(f.c)}` : `${N(f.c)} falls`;
    out.push({ t: f.t, k: f.k, kind: 'fall', w: 8, o: [f.c, f.by].filter((o) => o >= 0), shot: 'command', cap: text });
  }
  // AI offensives that were not one of the battles above (their own beat, filmed wide over the target)
  for (const m of intents || []) {
    if (!(m.k >= 0) || m.w < 3) continue;
    if (out.some((c) => c.kind === 'battle' && c.sub && c.sub.endsWith(m.x.charAt(0).toLowerCase() + m.x.slice(1)) && Math.abs(c.t - m.t) < 300)) continue;
    out.push({ t: m.t, k: m.k, kind: 'move', w: m.w * .8, o: [m.c], shot: 'wide', cap: verbify(N(m.c), m.x) });
  }
  return out;
}

/** Picks up to `n` beats from a chapter's candidates: the heaviest first, kept apart in time and place, then in time order. */
function pick(list, n, taken) {
  const out = [];
  const sorted = [...list].sort((a, b) => b.w - a.w || a.t - b.t);
  for (const c of sorted) {
    if (out.length >= n) break;
    if (taken.has(c)) continue;
    if (out.some((o) => Math.abs(o.t - c.t) < RECAP.spacing || o.k === c.k && Math.abs(o.t - c.t) < 240)) continue;
    out.push(c); taken.add(c);
  }
  return out.sort((a, b) => a.t - b.t);
}

/**
 * The recap: { v, end, dur, title: { cap, sub }, chapters: [{ n, cap, sub, t0, t1, beats }], outro: { cap, sub, k } }, or
 * null when the match left nothing to show (no recorded moment with a place).
 * rep: the wire report (reportWire). ctx: { names: {id: name}, teams: {id: team}, winner: { civ, name, how, horde? },
 * placeOf(hex) -> nearest site name }. intents: every AI move with a place ({ t, c, w, x, k }).
 */
export function directRecap(rep, ctx, intents = []) {
  if (!rep || !(rep.end > 0)) return null;
  const N = (id) => ctx.names?.[id] ?? `Side ${id + 1}`;
  const all = candidates(rep, ctx, intents).filter((c) => c.t >= 0 && c.t <= rep.end + 5);
  if (!all.length) return null;
  const E = rep.end;
  const firstT = rep.first?.t ?? Math.min(...all.filter((c) => c.kind === 'battle').map((c) => c.t), E * .2);
  const tp = turningPoint(rep, ctx);
  const b1 = Math.min(Math.max(firstT + 45, E * .15), E * .4);
  const tw = Math.max(90, E * .07);
  const tTurn = tp && tp.t > b1 + tw * .5 && tp.t < E * .95 ? tp.t : null;
  let b3 = tTurn != null ? tTurn + tw : E * .75;
  let b2 = tTurn != null ? tTurn - tw : b3;
  const beatsTarget = E < 600 ? 5 : E < 1800 ? 7 : 8;
  const taken = new Set();
  const chapters = [];
  const inRange = (a, b) => all.filter((c) => c.t >= a && c.t < b);

  const opening = pick(inRange(0, b1), 2, taken);
  // the turning point first (its beat is the heaviest event near it, the winner's own first)
  let turning = [];
  if (tTurn != null) {
    const win = ctx.winner?.civ, wTeam = ctx.teams?.[win] ?? win;
    // a quiet window round the turn: the chapter widens to the nearest recorded moment (within 2.5 windows)
    if (!inRange(b2, b3).length) {
      const nearest = all.filter((c) => c.t > b1 && Math.abs(c.t - tTurn) <= tw * 2.5).sort((x, y) => Math.abs(x.t - tTurn) - Math.abs(y.t - tTurn))[0];
      if (nearest) { b2 = Math.min(b2, nearest.t); b3 = Math.max(b3, nearest.t + 1); }
    }
    const near = inRange(b2, b3).map((c) => ({ ...c, w: c.w + (c.o?.some((o) => (ctx.teams?.[o] ?? o) === wTeam) ? 3 : 0) - Math.abs(c.t - tTurn) / tw }));
    turning = pick(near, 1, new Set()).map((c) => { const orig = all.find((a) => a.t === c.t && a.k === c.k && a.kind === c.kind); taken.add(orig); return { ...orig, turning: true }; });
  }
  const finaleList = inRange(b3, E + 6);
  // the end: the last elimination or base capture always closes the story
  const closer = [...finaleList].filter((c) => c.kind === 'fall' || c.kind === 'capture' && c.base || c.kind === 'battle').sort((a, b) => b.t - a.t)[0];
  if (closer) taken.add(closer);
  const left = Math.max(1, beatsTarget - opening.length - turning.length - (closer ? 1 : 0));
  const finale = pick(finaleList, Math.min(2, Math.max(0, Math.floor(left / 2))), taken);
  if (closer) finale.push({ ...closer, last: true });
  finale.sort((a, b) => a.t - b.t);
  const escalation = pick(inRange(b1, b2), Math.max(1, beatsTarget - opening.length - turning.length - finale.length), taken);

  const battlesIn = (a, b) => (rep.battles || []).filter((x) => x.t >= a && x.t < b);
  const capsIn = (a, b) => (rep.caps || []).filter((x) => x.t >= a && x.t < b && x.b);
  const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
  const add = (key, t0, t1, beats, sub) => { if (beats.length) chapters.push({ n: CHAPTERS[key], key, t0: Math.round(t0), t1: Math.round(Math.min(E, t1)), sub, beats }); };
  {
    const caps = capsIn(0, b1).length;
    add('opening', 0, b1, opening, [caps ? plural(caps, 'base claimed', 'bases claimed') : '', rep.first ? `first contact at minute ${minute(rep.first.t)}` : ''].filter(Boolean).join(' · '));
  }
  {
    const bs = battlesIn(b1, b2);
    const n = bs.reduce((s, b) => s + sum(b.l), 0);
    add('escalation', b1, b2, escalation, [bs.length ? plural(bs.length, 'battle', 'battles') : '', n ? `${n} units lost` : ''].filter(Boolean).join(' · '));
  }
  if (tTurn != null) {
    const win = ctx.winner?.civ;
    add('turning', b2, b3, turning, tp.comeback ? `${N(win)} fights back and takes the lead` : `${N(win)} pulls ahead`);
  }
  {
    const falls = (rep.falls || []).filter((f) => f.t >= b3).length;
    add('finale', b3, E, finale, falls ? plural(falls, 'side falls', 'sides fall') : `the last ${minute(E - b3)} minutes`);
  }
  if (!chapters.length) return null;

  // captions and shot lengths, then fit the whole into RECAP.minTotal..maxTotal
  const beats = chapters.flatMap((c) => c.beats);
  for (const b of beats) {
    b.cap = `Minute ${minute(b.t)}: ${b.cap}`;
    b.d = b.turning ? RECAP.shot.base + 2 : b.last ? RECAP.shot.base + 1 : RECAP.shot.base;
    if (b.turning && b.shot === 'track') b.shot = 'orbit';   // the turning point is circled, not passed
  }
  const fixed = RECAP.title + chapters.length * RECAP.card + RECAP.outro;
  const shots = () => beats.reduce((s, b) => s + b.d, 0);
  const scale = (target) => { const k = (target - fixed) / Math.max(1, shots()); for (const b of beats) b.d = Math.min(RECAP.shot.max, Math.max(RECAP.shot.min, b.d * k)); };
  if (fixed + shots() > RECAP.maxTotal) scale(RECAP.maxTotal);
  if (fixed + shots() < RECAP.minTotal) scale(RECAP.minTotal);
  for (const b of beats) b.d = Math.round(b.d * 10) / 10;

  const winner = ctx.winner;
  const sides = Object.keys(ctx.names || {}).map(Number).filter((id) => (rep.army || []).some((a) => a.c === id));
  const len = E >= 3600 ? `${Math.floor(E / 3600)}:${String(Math.floor(E / 60) % 60).padStart(2, '0')}:${String(Math.round(E) % 60).padStart(2, '0')}` : `${Math.floor(E / 60)}:${String(Math.round(E) % 60).padStart(2, '0')}`;
  const outroCap = winner?.horde ? (winner.horde.won ? 'The line held' : 'Overrun')
    : winner && winner.civ >= 0 ? `${winner.name || N(winner.civ)} wins` : 'Draw';
  const lastBeat = beats[beats.length - 1];
  const out = {
    v: RECAP.v, end: Math.round(E),
    title: { cap: 'Match recap', sub: sides.slice(0, 4).map(N).join(' v ') + (sides.length > 4 ? ` and ${sides.length - 4} more` : '') },
    chapters: chapters.map((c) => ({ n: c.n, key: c.key, t0: c.t0, t1: c.t1, sub: c.sub,
      beats: c.beats.map((b) => ({ t: Math.round(b.t), k: b.k, kind: b.kind, cap: b.cap, ...(b.sub ? { sub: b.sub } : {}), shot: b.shot, d: b.d, o: b.o || [] })) })),
    outro: { cap: outroCap, sub: [winner?.how || '', `match length ${len}`].filter(Boolean).join(' · '), k: lastBeat?.k ?? -1 },
  };
  out.dur = Math.round((fixed + shots()) * 10) / 10;
  return out;
}
