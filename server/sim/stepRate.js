// Adaptive tick rate (2026-12-13, server engine; docs/performance/IMPLEMENTATION_LOG.md "Round 6").
//
// The simulation's unit of time stays the 0.1 s tick: game.tickN counts ticks, game.time = tickN * DT, and every rule
// (cooldowns, projectiles, economy, timers, the tick-slot cadences in combat, AI and the economy) is written against it.
// A *step* covers 1 or 2 ticks (its span). ActionGame.tick(span) runs every system once per tick as before, except unit
// motion: in a 2-tick step ground units integrate once over 0.2 s (unitMotion(game, 2)), and on the step's second tick
// only aircraft fly (unitMotion(game, 0)). Motion is ~60-70 % of a tick at 8,000 units, so a 2-tick step costs ~1.2-1.4x
// a 1-tick step for twice the game time.
//
// The worker's StepClock picks each step's span from measured load: 1 while the match keeps up (10 Hz motion), 2 when it
// has fallen two ticks behind real time and a 1-tick step would not catch up in the interval. Mixed spans give any motion
// rate between 5 and 10 Hz while game time keeps pace with real time. The choice depends on the wall clock, so it is
// recorded (game.stepLog, saved): replaying the same commands with spanAt(log, tick) gives the identical game.

export const MAX_SPAN = 2;

/** Record a step of `span` ticks starting after tick `tickN` (the tick count before the step). Only 2-tick steps are
 * kept, as runs [firstTick, count]: a run covers ticks firstTick+1 .. firstTick+2*count. */
export function recordStep(game, span) {
  if (span === 1) return;
  const log = game.stepLog ??= [];
  const last = log.length ? log[log.length - 1] : null;
  if (last && last[0] + 2 * last[1] === game.tickN) last[1]++;
  else log.push([game.tickN, 1]);
}

/** The span of the step that starts after tick `tickN`, by the recorded log (replays and restore tests). */
export function spanAt(log, tickN) {
  if (!log?.length) return 1;
  // binary search for the last run starting at or before tickN
  let lo = 0, hi = log.length - 1, k = -1;
  while (lo <= hi) { const m = (lo + hi) >> 1; if (log[m][0] <= tickN) { k = m; lo = m + 1; } else hi = m - 1; }
  if (k < 0) return 1;
  const [start, count] = log[k], off = tickN - start;
  return off >= 0 && off < 2 * count && off % 2 === 0 ? 2 : 1;
}

/** True when one of the `n` ticks k, k+1, .. k+n-1 is a multiple of p (a tick-slot cadence over a step's window). */
export const slotIn = (k, p, n) => ((p - (k % p)) % p) < n;

/**
 * The worker's step pacing. Per loop interval: accrue(now, speed) adds the real time since the last interval as ticks
 * owed; then while next(elapsedInInterval) returns a span, run game.tick(span) and report it with done(span, ms).
 * Spans are 1 unless the backlog is two ticks or more and the measured 1-tick cost would not clear it inside the
 * interval budget. A backlog beyond what 2-tick steps can absorb is dropped (the match then runs slower than real time,
 * as before; `pace` reports it).
 */
export class StepClock {
  constructor({ adaptive = true, intervalMs = 100, budget = .85, maxMs = 70, force = 0 } = {}) {
    this.adaptive = adaptive; this.intervalMs = intervalMs; this.budget = budget; this.maxMs = maxMs;
    this.force = force === 2 ? 2 : force === 1 ? 1 : 0;   // every step this span (SE_STEP_SPAN: tests, client checks)
    this.due = 0; this.last = null; this.speed = 1;
    this.c1 = 0; this.c2 = 0;          // EWMA wall ms of a 1-tick and a 2-tick step
    this.steps = 0; this.ticks = 0; this.dropped = 0;
    this.lastSpan = 1;
  }
  reset() { this.due = 0; this.last = null; }
  /** Ticks owed for the real time since the last call (speed: game speed, 0 = paused). */
  accrue(now, speed) {
    this.speed = speed;
    if (this.last == null || !(speed > 0)) { this.last = now; if (!(speed > 0)) { this.due = 0; return 0; } this.due = Math.max(this.due, 1); return this.due; }
    const owed = (now - this.last) * speed / this.intervalMs;
    this.last = now;
    this.due += owed;
    // what 2-tick steps can still catch up within a couple of intervals; the rest is dropped (slower than real time)
    const cap = 2 * speed + 2;
    if (this.due > cap) { this.dropped += this.due - cap; this.due = cap; }
    return this.due;
  }
  /** The span of the next step, or 0 when this interval is done. `spent`: wall ms already used in this interval. */
  next(spent, first) {
    if (this.due < 1 || (!first && spent >= this.maxMs)) return 0;
    if (this.force) return this.due >= this.force ? this.force : 0;
    if (!this.adaptive || this.due < 2) return 1;
    // a 1-tick step would leave the backlog standing: cost of clearing it at 1 tick per step against what is left
    const left = this.intervalMs * this.budget - spent;
    const c1 = this.c1 || this.intervalMs;
    return c1 * Math.floor(this.due) > left ? 2 : 1;
  }
  done(span, ms) {
    this.due -= span; this.steps++; this.ticks += span; this.lastSpan = span;
    if (span === 1) this.c1 = this.c1 ? this.c1 * .8 + ms * .2 : ms;
    else this.c2 = this.c2 ? this.c2 * .8 + ms * .2 : ms;
  }
}
