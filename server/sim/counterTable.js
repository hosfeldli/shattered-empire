// The counter table (aicomp, 2026-12-21): who beats whom at equal value under the current balance. The AI's army
// composition response (actionAIComposition.js) reads it; nothing else does.
//
// Source: tools/counter-matrix.mjs (every pair of the main units fights on open ground at equal value, materials +
// 2 x energy, 1500 a side, 180 s, sides swapped on odd seeds), counters pass round 2, 8 seeds
// (docs/feedback/2026-12-18/progress/counters.md "Matrix after round 2"). Regenerate it after a balance change with
//   node tools/counter-matrix.mjs 8 --module=server/sim/counterTable.js
// COUNTER_WIN[i][j] is the row unit's score (wins + half the draws, %) against the column unit. A cell of 50 between a
// unit and one it cannot engage at all (the fighter jet against ground units) means "no contest", not "even".
export const COUNTER_UNITS = ['rifle_squad', 'anti_armor', 'mortar_team', 'special_forces', 'militia', 'technical', 'scout_buggy',
  'armored_car', 'exo_infantry', 'mech_infantry', 'tank', 'autonomous_tank', 'field_gun', 'sp_artillery', 'air_defense',
  'missile_battery', 'helicopter', 'fighter', 'jet_fighter', 'bomber', 'oneway_drone'];
export const COUNTER_SEEDS = 8;
export const COUNTER_WIN = [
  [ 50,100,  0, 13,100,  0,100,  0,  0,  0,  0,  0,100,  0,100,100,  0,  0, 50,  0,100],   // rifle_squad
  [  0, 50,  0,  0,  0,100,100,100,100,100,100,100,100, 25,100,100,  0, 13, 50,  0,100],   // anti_armor
  [100,100, 50,  0,100, 13,100, 13, 13, 13,  0,  0, 25,  0, 75, 75,  6,  6, 50,  0, 94],   // mortar_team
  [ 88,100,100, 50,100, 50,100, 38,  0,  0,  0,  0, 88,  0,100,100, 75,  0, 50,  0,100],   // special_forces
  [  0,100,  0,  0, 50,  0,100, 13,  0,  0,  0,  0, 94,  0,100,100,  0,  0, 50,  0,100],   // militia
  [100,  0, 88, 50,100, 50,100,  0,  0,  0,  0,  0,  0,  0, 88, 88,  0,  0, 50,  0,100],   // technical
  [  0,  0,  0,  0,  0,  0, 50,  0,  0,  0,  0,  0,  0,  0, 88, 88,  0,  0, 50,  0, 13],   // scout_buggy
  [100,  0, 88, 63, 88,100,100, 50,  0,  0,  0,  0,  0,  0,100, 88, 13,  6, 50,  0,100],   // armored_car
  [100,  0, 88,100,100,100,100,100, 50,100,  0,  0,  0, 88,100, 88, 88,  0, 50,  0,100],   // exo_infantry
  [100,  0, 88,100,100,100,100,100,  0, 50,  0,  0,  0, 13,100, 88,100,  0, 50,  0,100],   // mech_infantry
  [100,  0,100,100,100,100,100,100,100,100, 50,  0,  0,100,100, 88,  0,  0, 50,  0, 19],   // tank
  [100,  0,100,100,100,100,100,100,100,100,100, 50,  0, 88,100,100,  0,  0, 50,  0, 44],   // autonomous_tank
  [  0,  0, 75, 13,  6,100,100,100,100,100,100,100, 50, 94,100,100,  6,  6, 50,  0,  6],   // field_gun
  [100, 75,100,100,100,100,100,100, 13, 88,  0, 13,  6, 50,100,100,  6,  0, 50,  0,  0],   // sp_artillery
  [  0,  0, 25,  0,  0, 13, 13,  0,  0,  0,  0,  0,  0,  0, 50,  0,100,100,100, 88, 88],   // air_defense
  [  0,  0, 25,  0,  0, 13, 13, 13, 13, 13, 13,  0,  0,  0,100, 50,  0,  6, 50,  0,  0],   // missile_battery
  [100,100, 94, 25,100,100,100, 88, 13,  0,100,100, 94, 94,  0,100, 50, 50,  0, 50, 50],   // helicopter
  [100, 88, 94,100,100,100,100, 94,100,100,100,100, 94,100,  0, 94, 50, 50,  0, 50, 50],   // fighter
  [ 50, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50, 50,  0, 50,100,100, 50,100,100],   // jet_fighter
  [100,100,100,100,100,100,100,100,100,100,100,100,100,100, 13,100, 50, 50,  0, 50, 50],   // bomber
  [  0,  0,  6,  0,  0,  0, 88,  0,  0,  0, 81, 56, 94,100, 13,100, 50, 50,  0, 50, 50],   // oneway_drone
];
