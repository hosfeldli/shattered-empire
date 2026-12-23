// Per-map pacing (aimatch, 2026-12-22, fun and visuals plan round 4: matches of 25-40 minutes). A map entry in
// mapCatalog.js may carry `pace`, read through the helpers here (absent: the standard game, every factor 1):
//
//   pace: { late, siege, churn, why }
//     late:  how fast the late-game clock runs on this map. The late-game milestones (the Adaptive AI's closing bars,
//            the end of the beats and of the rubber band, the defender's advantage fading out and structures wearing,
//            the late waves, the strategic programme) read lateClock(game) = match time x late instead of the match
//            time, so with late 1.3 what comes at minute 35 elsewhere comes at minute 27 here. The early game (openings,
//            expansion, the first pushes) is untouched.
//     siege: a factor on the damage structures take while an AI plays (the siege-shield factor, actionAIAdaptive
//            updateStanding), for maps whose bases sit behind chokepoints an assault cannot widen.
//     churn: the strategic programme's stalemate clock ignores a site that keeps changing hands (3+ times in 10
//            minutes; actionAIOps.strategicProgram), so a tug of war over a central objective counts as a stalled front.
//     why:   a note on the measured reason (docs/feedback/2026-12-18/progress/aimatch.md).
//
// These are map parameters, not global ones: maps without `pace` play exactly as before.
export const paceOf = (game) => game?.world?.mapDef?.pace || null;
/** The late-game clock (s): the match time, run faster on maps whose pace says so. */
export const lateClock = (game) => game.time * (paceOf(game)?.late || 1);
/** The map's structure damage factor while an AI plays (1: none). */
export const paceSiege = (game) => paceOf(game)?.siege || 1;
