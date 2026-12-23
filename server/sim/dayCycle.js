// daynight (2026-12-23; user: "add a day-night cycle to the game"): the match's day-night cycle, sent to the clients as
// defs.DAY_CYCLE. The hour is the match clock (game.time, which persist.js saves and restores), so every player and
// spectator, a restored save and a rejoin all see the same time of day: the client turns the snapshots' match time into
// light (Unity Atmosphere.CycleFrame). Visual only: night changes no vision or combat.

/** One cycle: 20 minutes, 16 of daylight (dawn and dusk at its ends) and 4 of night; a match starts 90 s after sunrise. */
export const DAY_CYCLE = Object.freeze({ period: 1200, day: 960, start: 90 });

/** The cycle a match runs, or null: Blight matches keep their own scripted wave nights, and tutorials stay in the day. */
export function dayCycleOf(game) {
  if (!game || game.scenario === 'horde' || game.horde || game.tutorial) return null;
  return { ...DAY_CYCLE };
}

/** The phase at match time t: seconds into the cycle (0 sunrise) and 'dawn' | 'day' | 'dusk' | 'night' (the nearest preset). */
export function timeOfDayAt(t, cycle = DAY_CYCLE) {
  const c = (((t + cycle.start) % cycle.period) + cycle.period) % cycle.period;
  const a = cycle.day * .125, n = (cycle.period - cycle.day) * .25;
  const phase = c < a * .5 ? 'dawn' : c < cycle.day - a * .5 ? 'day' : c < cycle.day + n * .5 ? 'dusk' : c < cycle.period - n * .5 ? 'night' : 'dawn';
  return { seconds: c, phase };
}
