// fb/tidemass (2026-12-29; the user: "remove the alerts and information on what the AI is doing and what's being
// attacked, the notifications are just annoying"): the Black Tide sends no text about what it is doing - no wave
// countdowns or "on the move" warnings, no flank, tremor, lunge, breach or volley tells, no strain callouts, no new-hive,
// retaliation, Heart or Worm alerts, no rot tips. The Tide's strains and moves must read from what is seen alone.
// The players' own results stay (a wave cleared, a hive burned, the relief column, an ally fallen, rewards).
//
// Every such call goes through tideNotify, which drops it unless TIDE.notices is set (kept for a debug session only).
export const TIDE = { notices: false };

/** game.notify for a Tide alert: silent unless TIDE.notices. */
export function tideNotify(game, id, text, opts) {
  if (TIDE.notices) game.notify(id, text, opts);
}
