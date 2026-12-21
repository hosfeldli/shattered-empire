// 0.10.1 bridge pathing (see bridge-traffic-2026-12-20.test.js), Twin Rivers: in opposing traffic a technical pushed to
// the outer edge of the deck lane where it bends found every step toward its waypoint off the lane, and a vehicle cannot
// sidestep: it stood there until its order was given up (it now steps back toward the road centre line, nav.laneCentre).
// Before the fix wheeled vehicles also started their BACK three-point turn on this deck.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { MAPS_BY_ID } from '../server/sim/mapCatalog.js';

globalThis.SE_MAP_SIZE = MAPS_BY_ID.twin_rivers.size;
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
  const g = new ActionGame({ id: 'bridge-traffic', seed: 2, map: 'twin_rivers', slots: [{ human: true }, { human: true }] });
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

test('opposing traffic on a bent deck: nobody is left at the lane edge, nobody backs on the deck', () => {
  for (const bridge of [0, 1]) {
    const { P, g, stage } = staged(bridge);
    const [r] = P.orderTrials(g, stage, ['both ways']);
    assertClean(r, 150);
  }
});
