// 0.10.1 user report: "There were also some pathing issues around a bridge in a recent match." Reproduced with
// tools/bridge-probe.mjs (player-style orders over bridges laid on the authored maps): a vehicle that sidestepped out of
// the crowd at a bridge end stopped in a pocket of standable ground at a lane edge and stood there until its order was
// given up (a tank on the deck, a technical and a scout buggy at the bank), and wheeled vehicles started their BACK
// three-point turn on the one-lane deck. Mirefen Gap, the bridges the probe lays nearest the first start.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { MAPS_BY_ID } from '../server/sim/mapCatalog.js';

globalThis.SE_MAP_SIZE = MAPS_BY_ID.mirefen_gap.size;
globalThis.SE_WRAP = false;
const { ActionGame } = await import('../server/sim/actionGame.js');
const { ACTION_UNITS } = await import('../server/sim/actionDefinitions.js');
const { centerOf, tileAt } = await import('../server/sim/actionNavigation.js');
const { isWater } = await import('../server/sim/constants.js');
const { NB } = await import('../server/sim/hex.js');
const { connect } = await import('../server/sim/actionMap.js');
const { bridgeProbe } = await import('../tools/bridge-probe-lib.mjs');

function staged(bridge) {
  const P = bridgeProbe({ ACTION_UNITS, centerOf, tileAt, isWater, NB, connect }, { bridge, minutes: 3 });
  const g = new ActionGame({ id: 'bridge-traffic', seed: 1, map: 'mirefen_gap', slots: [{ human: true }, { human: true }] });
  for (let i = 0; i < 3; i++) g.tick();
  for (const c of g.civs) c.ai = null;
  const stage = P.stageBridge(g);
  assert.ok(!stage.error, stage.error);
  return { P, g, stage };
}

function assertClean(r, bound) {
  const why = `${r.name}: ${JSON.stringify({ arrived: r.arrived, units: r.units, allIn: r.allIn, left: r.left, gaveUp: r.gaveUp, stuckEp: r.stuckEp, backOnDeck: r.backOnDeck })}`;
  assert.equal(r.arrived, r.units, 'every unit arrives: ' + why);
  assert.ok(r.allIn <= bound, `all in within ${bound} s: ` + why);
  assert.equal(r.gaveUp, 0, 'no order given up: ' + why);
  assert.equal(r.stuckEp, 0, 'no unit stuck 30 s by the bridge: ' + why);
  assert.equal(r.wet, 0, 'nobody on the water beside the deck: ' + why);
  assert.equal(r.backOnDeck, 0, 'no three-point turn on the deck: ' + why);
}

test('a mixed group crosses a bridge as a column and as a blob both ways (a tank used to stall on the deck, a technical at the bank)', () => {
  const { P, g, stage } = staged(2);
  for (const r of P.orderTrials(g, stage, ['blob across', 'blob back', 'column across'])) assertClean(r, 120);
});

test('opposing traffic over one bridge does not deadlock (a scout buggy used to stay at the bank; wheeled vehicles backed on the deck)', () => {
  for (const bridge of [1, 2]) {
    const { P, g, stage } = staged(bridge);
    const [r] = P.orderTrials(g, stage, ['both ways']);
    assertClean(r, 150);
  }
});
