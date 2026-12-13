// Scale Phase 2, round 5 (2026-12-12, server engine): long-lived objects keep one hidden class all match.
//
// A field the game, the navigation or a civ first gets mid-match is a map transition; a declared field written for the
// first time is a constness generalization (const -> mutable). Either changes a map that nearly all optimised code
// depends on, and V8 then deoptimises dozens of hot functions at once (--trace-deopt: "dependent prototype chain
// changed"; ~400 in 250 ticks of a small bench match, in bursts of up to 75). These helpers declare such fields at
// construction and make them mutable there, before any code is optimised. (Not for units: their numeric fields must keep
// their double / Smi representation; see unitShape.js.)

/** Declare `keys` on o (those it does not have yet) as mutable, tagged fields holding undefined. */
export function lateFields(o, keys) {
  for (const k of keys) {
    if (k in o) continue;
    o[k] = 0; o[k] = undefined;   // two different values: the field is mutable and tagged from the start
  }
  return o;
}

/** Make o's existing small-integer counters mutable (each written twice), keeping their Smi representation. */
export function mutableCounters(o) {
  for (const k of Object.keys(o)) if (typeof o[k] === 'number') { const v = o[k]; o[k] = v + 1; o[k] = v; }
  return o;
}
