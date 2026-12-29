// Headless Blight simulations (docs/blight/BALANCE.md): every mode x tier with AI defenders, until the run ends or a
// time limit. Prints one row per run: outcome, waves, peak creatures, kills by type, losses, husks, hives burned, and
// the cost of the Blight's step (median / p95 ms of the flow fields and of the creatures) and of the whole tick.
//
//   node tools/blight-sim.mjs [--mode survival|holdout|purge|versus|outbreak|all] [--tier veteran|...|all]
//        [--players 2] [--ai brutal] [--minutes 30] [--seed 3] [--outbreak high] [--size 152] [--json out.json]
//        [--map hollow_vale]   (a catalog map: its own size; Blight lane maps report spawns per lane)
//        [--human]   (lane maps: a human-like defence; each defender puts 300 materials of its start and 60 % of every
//                     supply drop into works across the gate the next wave comes through (actionAI.fortifyGate), the rest
//                     into its army as the AI plays it)
//
// Every run also checks where the waves came up (2026-12-13, blight maps): `clear` is the smallest distance from a
// spawn ('spawn', 'roar', 'burrow' events) to any player building or ground unit (horde.js SPAWN_CLEAR is 14), and
// on a lane map `behind` counts spawns nearer the players' starts than the nearest gate (must be 0).
//
// --mode outbreak runs a domination match with rules.blightOutbreak (--outbreak low|high).
//
// blightcore (2026-12-22): --turtle N makes the first N defenders a scripted turtle (the strategy of the user's 0.12.0 run):
// the AI's economy, but no sorties on hives, every facility training its heaviest unit whenever the army limit and the money
// allow, and every spare material between waves going into works (the gate's works, the base perimeter, then a ring of
// turrets, bunkers and wire in front of the line). Every run reports each wave: its size, the defenders' units and value
// lost, creatures killed, the army; and per run the kills-to-losses ratio. --seeds 3,4,5 runs each cell per seed.
//
// miremoves (2026-12-22): every run also reports the Mire's moves (mireMoves.js): per kind how many fired, landed and were
// beaten, and the value the defenders lost to them; each wave's record has the moves it played (`mv`).
import { performance } from 'node:perf_hooks';

const arg = (k, d) => { const i = process.argv.indexOf('--' + k); return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : d; };
const MODES = arg('mode', 'all') === 'all' ? ['survival', 'holdout', 'purge', 'versus', 'outbreak'] : arg('mode', 'survival').split(',');
const TIERS = arg('tier', 'veteran') === 'all' ? ['recruit', 'veteran', 'nightmare', 'apocalypse'] : arg('tier', 'veteran').split(',');
const PLAYERS = +arg('players', 2), AI = arg('ai', 'brutal'), MINUTES = +arg('minutes', 30), SEED = +arg('seed', 3), OUTBREAK = arg('outbreak', 'high');
const MAP = arg('map', ''), JSON_OUT = arg('json', ''), HUMAN = process.argv.includes('--human');
const TRACE = process.argv.includes('--trace');   // blightally: every 30 s, each seat's army, base, stock and the creatures near its HQ
const TURTLE = +arg('turtle', 0), INCOME = +arg('income', 1), SEEDS = arg('seeds', '') ? arg('seeds', '').split(',').map(Number) : [SEED];
const { MAPS_BY_ID } = await import('../server/sim/mapCatalog.js');
if (MAP && !MAPS_BY_ID[MAP]) throw new Error(`unknown map ${MAP}`);
const SIZE = MAP ? MAPS_BY_ID[MAP].size : +arg('size', 152);

globalThis.SE_MAP_SIZE = SIZE; globalThis.SE_WRAP = false;
const SIM = '../server/sim/';
const { ActionGame } = await import(SIM + 'actionGame.js');
const { PROFILE, laneHold } = await import(SIM + 'horde.js');
const { fortifyGate } = await import(SIM + 'actionAI.js');
const { armyCapacity, constructDefense, fortifyBase, facilitiesAt, train } = await import(SIM + 'actionBases.js');
const { ACTION_UNITS, ACTION_BUILDINGS } = await import(SIM + 'actionDefinitions.js');


// ---- the scripted turtle (--turtle) ----
const TURTLE_TRAIN = { barracks: ['mortar_team', 'rifle_squad', 'rifle_squad'], motor_works: ['tank', 'mech_infantry'], heavy_weapons: ['sp_artillery'], advanced_lab: ['missile_battery', 'autonomous_tank'], airfield: ['helicopter'] };
// mire2 (2026-12-28): an AA battery in the ring too (a human answers the Mire Swarm with AA)
const RING = ['turret', 'bunker', 'wire', 'city_turret', 'wire', 'bunker', 'artillery_post', 'guard_post', 'aa_battery'];
function turtleStep(g, c, i) {
  const p = c.aiPlan;
  if (p) p.strikeReady = 1e12;   // no sorties
  if (i % 20 !== (c.id * 3) % 20) return;
  const h = g.horde;
  // works between waves: the gate, the perimeter, then a growing ring in front of the line
  if (h.phase !== 'wave' && i % 40 === (c.id * 3) % 40) {
    const home = g.sites[c.id], hold = laneHold(g, home) || (home && { x: home.x, z: home.z, ox: 0, oz: 0 });
    if (hold && p && h.lanes?.length) for (let k = 0; k < 4 && c.res.materials > 400; k++) if (!fortifyGate(g, c, p, hold, 200)) break;
    for (const s of g.sites) if (s.owner === c.id && s.slots && c.res.materials > 500) fortifyBase(g, c, s);
    c.ring ??= 0;
    for (let k = 0; k < 3 && c.res.materials > 900 && c.res.energy > 200 && c.ring < 160; k++) {
      const type = RING[c.ring % RING.length];
      if (!ACTION_BUILDINGS[type] || ACTION_BUILDINGS[type].tier > c.age + 1) { c.ring++; continue; }
      const a = (c.ring * 2.39996) % (Math.PI * 2), r = 4 + (c.ring % 7) * .9;
      const dir = hold.ox || hold.oz ? Math.atan2(hold.ox, hold.oz) + (a - Math.PI) * .45 : a;
      const pt = { x: hold.x + Math.sin(dir) * r, z: hold.z + Math.cos(dir) * r };
      constructDefense(g, c, type, pt, false, dir);
      c.ring++;
    }
  }
  // the heaviest unit at every facility, while the limit and the money allow
  const cap = armyCapacity(g, c);
  for (const s of g.sites) {
    if (s.owner !== c.id || !s.slots) continue;
    for (const b of facilitiesAt(g, s)) {
      const list = TURTLE_TRAIN[b.type];
      if (!b.done || !list) continue;
      const queued = (b.queues || []).reduce((n, q) => n + q.count, 0);
      if (queued >= 2) continue;
      const type = list.find((t) => ACTION_UNITS[t] && ACTION_UNITS[t].tier <= c.age + 1 && (ACTION_UNITS[t].cost.materials || 0) + 60 <= c.res.materials && (ACTION_UNITS[t].cost.energy || 0) <= c.res.energy);
      if (!type || cap.limit - cap.used - cap.queued < ACTION_UNITS[type].capacity) continue;
      train(g, c, [b.id], type, 1);
    }
  }
}
// value of a unit / building (materials + energy), for the per-wave losses
const val = (d) => (d?.cost?.materials || 0) + (d?.cost?.energy || 0);

const q = (a, p) => { if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(s.length * p))]; };
const r2 = (n) => Math.round(n * 100) / 100;

function runOne(mode, tier, SEED) {
  const versus = mode === 'versus', outbreak = mode === 'outbreak';
  const players = versus ? Math.max(2, PLAYERS) : PLAYERS;
  const slots = Array.from({ length: players }, (_, i) => ({ human: false, difficulty: AI, personality: ['builder', 'warlord', 'merchant'][(i + SEED) % 3] }));
  // mire2: --mutations rolled|off|every, --modifier <kind> (the lobby's Mire rules)
  const rules = outbreak ? { blightOutbreak: OUTBREAK } : { blightMode: mode, blightDifficulty: tier, ...(arg('mutations', '') && { blightMutations: arg('mutations', '') }), ...(arg('modifier', '') && { blightModifier: arg('modifier', '') }) };
  const g = new ActionGame({ id: `blight-${mode}-${tier}`, seed: SEED, style: 'pangaea', objective: outbreak ? 'domination' : 'horde',
    teamSize: versus ? Math.max(1, players / 2) : outbreak ? 1 : players, slots, rules, ...(MAP && { map: MAP }) });
  const h = g.horde;
  // spawn safety: every wave's spawn point against the players' buildings and ground units at that moment
  let seq = g.eventSeq, clear = Infinity, behind = 0, spawns = 0;
  const perLane = {};
  const gateR = h.lanes?.length ? Math.min(...h.lanes.map((L) => Math.hypot(L.gx - h.cx, L.gz - h.cz))) : 0;
  const checkSpawns = () => {
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > seq; k--) {
      const e = g.events[k];
      if (e.k !== 'horde' || (e.o !== 'spawn' && e.o !== 'roar' && e.o !== 'burrow')) continue;
      spawns++;
      let d = Infinity;
      for (const b of g.buildings.values()) if (!g.civs[b.owner]?.horde && b.hp > 0) d = Math.min(d, Math.hypot(b.x - e.bx, b.z - e.bz));
      for (const u of g.units.values()) if (!g.civs[u.owner]?.horde && u.hp > 0 && !u.inside && !(u.altitude > 0)) d = Math.min(d, Math.hypot(u.x - e.bx, u.z - e.bz));
      clear = Math.min(clear, d);
      if (gateR && Math.hypot(e.bx - h.cx, e.bz - h.cz) < gateR) behind++;
      if (h.lanes?.length) {
        let best = 0, bd = Infinity;
        h.lanes.forEach((L, i) => { const dd = Math.hypot(L.x - e.bx, L.z - e.bz); if (dd < bd) { bd = dd; best = i; } });
        perLane[h.lanes[best].key] = (perLane[h.lanes[best].key] || 0) + 1;
      }
    }
    seq = g.eventSeq;
  };
  // wormtarget (2026-12-22): every headquarters ('town') that falls, when and to what (the Worm when one of its blows
  // landed within reach in the 30 s before), and per worm: the wave, its leaps, how long it lived, whether it died, the health
  // it drank back under the ground, its blows within 4 of a headquarters and its telegraphs ('mark')
  let wseq = g.eventSeq;
  const hqFalls = [], wormLog = new Map(), wormHp = new Map(), towns = new Map();
  const wormEvents = () => {
    const blows = [];
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > wseq; k--) {
      const e = g.events[k];
      if (e.k !== 'horde' || e.o !== 'worm') continue;
      const r = wormLog.get(e.s) || { id: e.s, wave: h.wave, at: r2(g.time / 60), leaps: 0, hqBlows: 0, died: null, healed: 0, tel: 0 };
      wormLog.set(e.s, r);
      if (e.ty === 'impact' || e.ty === 'erupt') {
        blows.push(e);
        if (e.ty === 'impact') r.leaps++;
        for (const b of g.buildings.values()) if (b.type === 'town' && !g.civs[b.owner]?.horde && Math.hypot(b.x - e.bx, b.z - e.bz) < 4) { r.hqBlows++; break; }
      }
      if (e.ty === 'die') r.died = r2(g.time / 60);
      if (e.ty === 'mark') r.tel++;
    }
    wseq = g.eventSeq;
    if (blows.length) for (const b of g.buildings.values()) if (b.type === 'town' && blows.some((w) => Math.hypot(w.bx - b.x, w.bz - b.z) < (w.r || 1.7) + 1.5)) b.wormHit = g.time;
    // a headquarters that left the match: the Worm's when one of its blows reached it in the last 30 s (its splash leaves
    // a pool of the Mire on it, which often lands the last blow)
    for (const [id, t] of towns) if (!g.buildings.has(id)) { hqFalls.push({ min: r2(g.time / 60), wave: h.wave, by: g.time - t.hit < 30 ? 'worm' : 'mire', seat: t.owner }); towns.delete(id); }
    for (const b of g.buildings.values()) if (b.type === 'town' && !g.civs[b.owner]?.horde) towns.set(b.id, { owner: b.owner, hit: b.wormHit ?? -99 });
    for (const w of h.worms || []) {
      const prev = wormHp.get(w.id);
      if (prev != null && w.ph === 2 && w.hp > prev) { const r = wormLog.get(w.id); if (r) r.healed = Math.round(r.healed + w.hp - prev); }
      wormHp.set(w.id, w.hp);
    }
  };
  PROFILE.on = true; PROFILE.field.length = 0; PROFILE.creatures.length = 0; PROFILE.settled.length = 0;
  const ticks = [], waves = [];
  let lastWave = 0, waveAt = 0;
  const turtles = new Set(g.civs.filter((c) => !c.horde).slice(0, TURTLE).map((c) => c.id));
  // --income: the turtles' resource multiplier (a stronger economy than the AI's: a proxy for a good human player)
  for (const id of turtles) g.civs[id].income = INCOME;
  // blightally: a turtle stands in for a human: the AI ally's sectors read its held lanes as a human's (actionAIBlight)
  for (const id of turtles) g.civs[id].standIn = true;
  // per-wave bookkeeping: units and value the defenders lost (a defender's unit or building that left the match)
  const known = new Map();
  let waveLost = 0, waveLostV = 0, killedAt = 0, peakArmy = 0, peakUnits = 0, lostV = 0, movesAt = 0;
  // fb/tidemass: the strains each wave brought (born, or dug in for a delver), by kind (mireStrains.js STRAIN_KINDS order)
  let sseq = g.eventSeq, waveSt = [0, 0, 0, 0, 0], waveWorm = 0;
  const firstSt = {};
  const strainEvents = () => {
    for (let k = g.events.length - 1; k >= 0 && g.events[k].i > sseq; k--) {
      const e = g.events[k];
      if (e.k !== 'horde') continue;
      if (e.o === 'strain' && (e.ty === 'born' || e.ty === 'dig') && e.d >= 0 && e.d < 5) { waveSt[e.d]++; firstSt[e.d] ??= { wave: h.wave, min: r2(g.time / 60) }; }
      if (e.o === 'worm' && e.ty === 'rise') { waveWorm++; firstSt.worm ??= { wave: h.wave, min: r2(g.time / 60) }; }
    }
    sseq = g.eventSeq;
  };
  const census = () => {
    let army = 0, units = 0;
    const seen = new Set();
    for (const u of g.units.values()) {
      if (g.civs[u.owner]?.horde || u.auto || ACTION_UNITS[u.type]?.auto) continue;
      seen.add(u.id); units++; army += ACTION_UNITS[u.type]?.capacity || 0;
      if (!known.has(u.id)) known.set(u.id, val(ACTION_UNITS[u.type]));
    }
    for (const b of g.buildings.values()) { if (g.civs[b.owner]?.horde) continue; const k = 'b' + b.id; seen.add(k); if (!known.has(k)) known.set(k, val(ACTION_BUILDINGS[b.type])); }
    for (const [k, v] of known) if (!seen.has(k)) { known.delete(k); waveLostV += v; lostV += v; if (typeof k === 'number') waveLost++; }
    peakArmy = Math.max(peakArmy, army); peakUnits = Math.max(peakUnits, units);
    return { army, units };
  };
  const end = MINUTES * 60 * 10;
  const works = {}, before = {}, fell = {};
  let lastPhase = h.phase;
  for (let i = 0; i < end && !g.over; i++) {
    const t0 = performance.now();
    g.tick();
    ticks.push(performance.now() - t0);
    g.outbox.length = 0;
    checkSpawns();
    wormEvents();
    strainEvents();
    for (const id of turtles) { const c = g.civs[id]; if (c.alive) turtleStep(g, c, i); }
    if (i % 20 === 0) census();
    if (TRACE && i % (+arg("every", 300)) === 0) {
      const line = [];
      for (const c of g.civs) {
        if (c.horde) continue;
        const hq = [...g.buildings.values()].find((b) => b.owner === c.id && b.type === 'town');
        let n = 0, v = 0, near = 0;
        for (const u of g.units.values()) if (u.owner === c.id && !u.auto && u.hp > 0) { n++; v += val(ACTION_UNITS[u.type]); if (hq && Math.hypot(u.x - hq.x, u.z - hq.z) < 12) near++; }
        let nb = 0; for (const b of g.buildings.values()) if (b.owner === c.id) nb++;
        let threat = 0; if (hq) for (const u of g.units.values()) if (g.civs[u.owner]?.horde && Math.hypot(u.x - hq.x, u.z - hq.z) < 14) threat++;
        const note = (c.aiPlan?.notes?.[0]?.text || '') + (hq ? ' @' + Math.round(hq.x) + ',' + Math.round(hq.z) : '');
        line.push(`#${c.id}${turtles.has(c.id) ? 'T' : 'A'}${c.alive ? '' : '(dead)'} u${n}/${near} v${Math.round(v)} b${nb} hq${hq ? Math.round(100 * hq.hp / hq.maxHp) : '-'} m${Math.round(c.res.materials)} thr${threat} "${note.slice(0, 40)}"`);
      }
      if (h.worms?.length) line.push('worms ' + h.worms.map((w) => `${w.ph}:${Math.round(w.x0)},${Math.round(w.z0)}>${Math.round(w.x1)},${Math.round(w.z1)}`).join(' '));
      console.log(`  t${Math.round(g.time)} w${h.wave} ${h.phase} mire${Math.round(h.stats?.peak ? (h.waveTotal || 0) : 0)} | ${line.join(' | ')}`);
    }
    // blightally: when each defender fell (minute, wave), for the ally's survival time
    if (i % 10 === 0) for (const c of g.civs) if (!c.horde && !c.alive && !fell[c.id]) fell[c.id] = { min: r2(g.time / 60), wave: h.wave };
    if (HUMAN && h.lanes?.length) {
      // the works budget: 300 at the start, then 60 % of each supply drop (a drop lands when a breather starts)
      if (h.phase !== lastPhase) {
        if (h.phase === 'breather' && lastPhase === 'wave') for (const c of g.civs) if (!c.horde) works[c.id] = (works[c.id] || 0) + Math.max(0, c.res.materials - (before[c.id] ?? c.res.materials)) * .6;
        lastPhase = h.phase;
      }
      for (const c of g.civs) if (!c.horde) before[c.id] = c.res.materials;
      if (h.phase !== 'wave' && i % 30 === 7) for (const c of g.civs) {
        if (c.horde || !c.alive || !c.aiPlan) continue;
        const hold = laneHold(g, g.sites[c.id]);
        if (!hold) continue;
        for (let k = 0; k < 3; k++) {
          const m0 = c.res.materials;
          if ((works[c.id] ??= 300) < 20 || !fortifyGate(g, c, c.aiPlan, hold, Math.max(0, m0 - works[c.id]))) break;
          works[c.id] -= m0 - c.res.materials;
        }
        before[c.id] = c.res.materials;
      }
    }
    if (h.wave !== lastWave || g.over) {
      const cs = census();
      if (lastWave) waves.push({ wave: lastWave, min: r2(waveAt / 60), seconds: r2(g.time - waveAt), size: lastWaveSize, lost: waveLost, lostV: Math.round(waveLostV),
        killed: h.stats.killed - killedAt, army: cs.army, units: cs.units, p: lastP, tgt: lastTgt, mv: (h.mv?.seq || 0) - movesAt, sg: lastSg, mu: lastMu, st: waveSt, worm: waveWorm });
      waveSt = [0, 0, 0, 0, 0]; waveWorm = 0;
      waveLost = 0; waveLostV = 0; killedAt = h.stats.killed; movesAt = h.mv?.seq || 0;
      lastWave = h.wave; waveAt = g.time; lastWaveSize = h.waveTotal; lastP = h.dir?.last?.p ?? 0; lastTgt = h.dir?.last?.tgt ?? 0; lastSg = h.dir?.sg ?? 0; lastMu = h.mc | 0;
      if (g.over) break;
    }
  }
  PROFILE.on = false;
  const s = h.stats;
  return {
    map: MAP || 'random', human: HUMAN, mode, tier: outbreak ? OUTBREAK : tier, players, ai: AI, seed: SEED, minutes: r2(g.time / 60), over: !!g.over,
    spawns, clear: r2(clear), behind, perLane,
    outcome: g.over ? (g.winner?.horde?.won ? 'won' : g.winner?.civ === h.civ ? 'overrun' : `winner civ ${g.winner?.civ} (${g.winner?.how})`) : 'time limit',
    how: g.winner?.how || '', wave: h.wave, final: h.final || 0, cleared: s.cleared, score: s.score, peak: s.peak, cap: h.cap, killed: s.killed, kills: s.kills,
    lost: s.lost, risen: s.risen, bounty: Math.round(s.bounty || 0), hivesBurned: s.hivesBurned, hivesLeft: h.hives.length, bosses: s.bosses,
    fieldMs: { median: r2(q(PROFILE.field, .5)), p95: r2(q(PROFILE.field, .95)) },
    creatureMs: { median: r2(q(PROFILE.creatures, .5)), p95: r2(q(PROFILE.creatures, .95)) },
    tickMs: { median: r2(q(ticks, .5)), p99: r2(q(ticks, .99)) },
    turtles: TURTLE, income: INCOME, peakArmy, peakUnits, lostValue: Math.round(lostV), relieved: h.relieved || 0,
    kd: s.lost ? Math.round(s.killed / s.lost) : s.killed,
    moves: movesRecord(h),
    // blightally: per seat (turtles first): 'T' turtle or 'A' AI, and when it fell (null: standing at the end); handovers
    seats: g.civs.filter((c) => !c.horde).map((c) => ({ id: c.id, kind: turtles.has(c.id) ? 'T' : 'A', fell: fell[c.id] || (c.alive ? null : { min: r2(g.time / 60), wave: h.wave }) })),
    firstStrains: firstSt,
    handovers: (h.handovers || []).length, rewards: (h.picks || []).length, hqFalls, worms: [...wormLog.values()],
    waves,
  };
}
let lastWaveSize = 0, lastP = 0, lastTgt = 0, lastSg = 0, lastMu = 0;
// the Mire's moves: per kind { fired, landed, beaten, cost } (the live ones' cost included)
function movesRecord(h) {
  const out = {};
  for (const [k, s] of Object.entries(h.mv?.st || {})) out[k] = { fired: s[0], landed: s[1], beaten: s[2], cost: s[3] };
  for (const e of h.mv?.list || []) if (out[e.k]) out[e.k].cost += Math.round(e.cost || 0);
  return out;
}

const results = [];
for (const seed of SEEDS) for (const mode of MODES) for (const tier of mode === 'outbreak' ? ['-'] : TIERS) {
  const t0 = performance.now();
  const r = runOne(mode, tier, seed);
  r.wallSeconds = r2((performance.now() - t0) / 1000);
  results.push(r);
  if (JSON_OUT) { const fs = await import('node:fs'); fs.writeFileSync(JSON_OUT, JSON.stringify(results, null, 2)); }
  // mire2: --waves prints each wave (size, the defence's strength, value lost / share of it, kills, army, siege grade, mutations)
  if (process.argv.includes('--waves')) for (const w of r.waves) console.log(`    w${String(w.wave).padStart(2)} ${String(w.min).padStart(6)}m size ${String(w.size).padStart(6)} P ${String(w.p).padStart(6)} lost ${String(w.lost).padStart(3)} / ${String(w.lostV).padStart(5)} (${w.p ? (100 * w.lostV / w.p).toFixed(1) : '-'} %) tgt ${(100 * (w.tgt || 0)).toFixed(1)} % killed ${String(w.killed).padStart(6)} army ${String(w.army).padStart(4)} sg ${w.sg ?? '-'} mu ${w.mu ?? '-'} st ${(w.st || []).join('/')} worm ${w.worm || 0}`);
  if (process.argv.includes('--waves')) console.log('    first strains (kind: wave/min; 0 brute 1 spitter 2 bulwark 3 delver 4 swarm): ' + JSON.stringify(r.firstStrains));
  console.log(`seed ${seed} ${mode.padEnd(9)} ${String(r.tier).padEnd(10)} ${r.outcome.padEnd(12)} wave ${String(r.wave).padStart(3)}${r.final ? '/' + r.final : ''}  ${r.minutes} min  peak ${r.peak}/${r.cap}  killed ${r.killed}  lost ${r.lost}  k/l ${r.kd}  army peak ${r.peakArmy} (${r.peakUnits} units)  hives burned ${r.hivesBurned}  ` +
    `field ${r.fieldMs.median}/${r.fieldMs.p95} ms  creatures ${r.creatureMs.median}/${r.creatureMs.p95} ms  tick ${r.tickMs.median}/${r.tickMs.p99} ms  (${r.wallSeconds} s)` +
    `  spawns ${r.spawns} clear ${r.clear} behind ${r.behind}${Object.keys(r.perLane).length ? ' lanes ' + JSON.stringify(r.perLane) : ''}` +
    `  moves ${Object.entries(r.moves).map(([k, v]) => `${k} ${v.fired}/${v.landed}/${v.beaten} cost ${v.cost}`).join(', ') || 'none'}` +
    `  seats ${r.seats.map((x) => x.kind + (x.fell ? `@${x.fell.min}m/w${x.fell.wave}` : ':up')).join(' ')}  handovers ${r.handovers}  rewards ${r.rewards}` +
    `  hq falls ${r.hqFalls.map((f) => `${f.by}@w${f.wave}/${f.min}m#${f.seat}`).join(" ") || "-"}  worms ${r.worms.map((w) => `w${w.wave}:${w.leaps}l/${w.hqBlows}hq/${w.tel}tel/${w.died != null ? "dead+" + r2(w.died - w.at) + "m" : "alive"}/+${w.healed}hp`).join(" ") || "-"}`);
}
if (JSON_OUT) { const fs = await import('node:fs'); fs.writeFileSync(JSON_OUT, JSON.stringify(results, null, 2)); }
