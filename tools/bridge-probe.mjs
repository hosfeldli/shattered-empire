// Bridge traffic probe (claimunseen lane, 2026-12-20; user: "There were also some pathing issues around a bridge in a
// recent match"). Matches start without bridges (NAV_BRIDGES.md): every crossing is built in play (the Bridge tool, the
// AI's road works, claim roads). Two modes:
//
//   node tools/bridge-probe.mjs ai <map> <seed> <minutes>   (FFA maps are FFA by their catalogue entry)
//     One AI-only match. Once a second, every ground unit with an order within 3 tiles of a bridge (a crossing of nav's
//     traffic control) is sampled: stuck episodes (moved under .4 in 15 s for 30 s, waiting at a crossing INCLUDED, unlike
//     ai-stuck-trace.mjs), the longest crossing wait, crossing passes (PUSH.cross), queues (units held at one crossing at
//     once), units standing on water off the deck, wheeled vehicles backing out (BACK) on a deck, goal reversals near a
//     bridge. Prints a JSON summary line (BRIDGE {...}).
//
//   node tools/bridge-probe.mjs orders <map> <seed> [--minutes=6]
//     Player-style orders on a bridge built for the probe: on a 2-player match with the AIs switched off, a river crossing
//     close to civ 0 gets a Reinforced Road Bridge (with its approach roads), then four trials, each a mixed group
//     (8 rifle squads, 4 tanks, 2 armoured cars, 2 technicals, 2 scout buggies): blob across, blob back, column across
//     (one order per unit, nearest first, a second apart), and both directions at once (a second group on the far bank).
//     Reports per trial the time until every unit has arrived, units that never arrived, stuck episodes, and the
//     traffic counters. Prints BRIDGE-ORDERS {...}.
import { MAPS_BY_ID } from '../server/sim/mapCatalog.js';
import { pathToFileURL } from 'node:url';
import { bridgeProbe } from './bridge-probe-lib.mjs';
const flags = Object.fromEntries(process.argv.slice(2).filter((a) => a.startsWith('--')).map((a) => { const [k, v] = a.slice(2).split('='); return [k, v ?? true]; }));
const SIM = flags.sim ? pathToFileURL(String(flags.sim).replace(/[\\/]?$/, '/')).href : new URL('../server/sim/', import.meta.url).href;
const [mode = 'orders', map = 'twin_rivers', seedArg = '1', minArg = '30'] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
const def = MAPS_BY_ID[map];
globalThis.SE_MAP_SIZE = def.size; globalThis.SE_WRAP = false;
const { ActionGame } = await import(SIM + 'actionGame.js');
const { ACTION_UNITS } = await import(SIM + 'actionDefinitions.js');
const { centerOf, tileAt } = await import(SIM + 'actionNavigation.js');
const { isWater } = await import(SIM + 'constants.js');
const { NB } = await import(SIM + 'hex.js');
const { connect } = await import(SIM + 'actionMap.js');
const seed = +seedArg;
const P = bridgeProbe({ ACTION_UNITS, centerOf, tileAt, isWater, NB, connect }, flags);

if (mode === 'ai') {
  const n = def.players, PERS = ['warlord', 'merchant', 'builder'];
  const slots = Array.from({ length: n }, (_, i) => ({ human: false, difficulty: 'adaptive', personality: PERS[(i + seed) % 3] }));
  const g = new ActionGame({ id: 'bridge-ai', seed, map, slots });
  const s = P.sampler(g);
  let crossings = 0;
  for (let i = 1; i <= +minArg * 600 && !g.over; i++) {
    g.tick(); g.outbox.length = 0;
    if (i % 10 === 0) s.sample();
    if (i % 600 === 0) crossings = Math.max(crossings, new Set(g.nav.crossings.values()).size);
  }
  const st = P.stats(g);
  console.log('BRIDGE ' + JSON.stringify({ map, seed, minutes: +minArg, over: g.over ? Math.round(g.time) : null, bridges: new Set(g.nav.crossings.values()).size, maxBridges: crossings, crossPass: st.crossPass || 0, gaveUp: st.gaveUp || 0, laneHop: st.laneHop || 0, ...P.summary(s.out), stuckLog: undefined }));
  for (const l of s.out.stuckLog) console.log('  ' + l);
} else {
  const g = new ActionGame({ id: 'bridge-orders', seed, map, slots: Array.from({ length: def.players }, () => ({ human: true })) });
  for (let i = 0; i < 3; i++) g.tick();
  for (const c of g.civs) c.ai = null;
  const stage = P.stageBridge(g);
  if (stage.error) { console.log('BRIDGE-ORDERS ' + JSON.stringify({ map, seed, error: stage.error })); process.exit(0); }
  const results = P.orderTrials(g, stage);
  console.log('BRIDGE-ORDERS ' + JSON.stringify({ map, seed, bridge: stage.info, results: results.map(({ stuckLog, ...r }) => r) }));
  for (const r of results) for (const l of r.stuckLog || []) console.log(`  [${r.name}] ${l}`);
}
