# Economy and match pacing (pacing lane, 2026-12-22)

Goal: normal matches against the AI that run 25-40 minutes at the regular (Adaptive) difficulty, without a faster early
game. The slack was in the mid and late game. Code: `server/sim/pacing.js` (constants and helpers, with the reasons), hooks
in `actionAI.js`, `actionAIWorks.js`, `actionAIOps.js`, `actionAIAdaptive.js` and `actionDefinitions.js`. Numbers, tables
and the tuning runs: docs/feedback/2026-12-18/progress/pacing.md. Probe: `node tools/pacing-probe.mjs eight 1..8 100`
(64 AI-only matches, 8 maps x 8 seeds, 100-minute cap; `--sim=<dir>` runs another snapshot, `--from=a.json,b.json`
prints before / after).

## What the measurements showed
- **The AI's economy stood still in the mid game.** Median materials income 926 a minute at minute 10, 994 at minute 15 and
  994 at minute 20, then a slow climb. Human seats in the telemetry (player_minute, December) had about twice the AI's
  income by minutes 10-15 (1,322 / 1,914 against 692 / 1,003).
- **Cities captured and never settled.** A third or fourth city ruin waited 15-30 minutes for its headquarters (R19: a
  third city costs 800 materials, a fourth 1,000). The AI spent every material on troops while its army was under 70 % of
  its floor, and in an attrition war it nearly always was.
- **Materials short, energy banked.** The AI's materials stock sat at 400-550 all match while energy piled up: 830 at
  minute 15, 2,000 at 35, 4,300 left at the end. Most units cost about 3:1 materials to energy (rifle squads none), and a
  base's build list carries one Energy Generator per base. A strategic missile (2,160 materials) was 1.5 minutes of all
  the materials an AI made.
- **A long last stretch.** From the moment one side had twice the strongest rival's army to the end took 15 minutes on
  average. Two causes in traces: an operation that kept a fallen headquarters' ruin as its objective for up to nine minutes
  while the rival held other bases, and a 150-strong late army taking the rival's last bases one by one, about three
  minutes each (a bounded approach march, then up to a minute of muster, then a fall in under 30 s).
- **Even AIs trading a site for an hour.** A site that changed hands every few minutes reset the strategic programme's
  stalemate clock every time (twin_rivers seed 1 reached the 100-minute cap in one tuning run).

## Changes
1. **Settle captured cities first** (`SETTLE_FIRST`, `settleFirst`). From minute 10, a city held 60 s without a
   headquarters is settled before anything else: the army only counts as pressed (and spends the settlement's price on
   troops) below 45 % of its floor, not 70 %; new facilities other than processors and generators, the unit lines and
   perimeter paths and the field works keep the price in hand; Tier III waits for it at most 150 s. The first expansion
   (minutes 5-9) is untouched.
2. **Energy-rich build lists** (`ENERGY_RICH`, `energyRich`, `keepsGenerators`, `materialsList`). While an AI is at Tier II+,
   past minute 10, with more than 1,200 energy banked and more than 2.5 times its materials, the Energy Generator on an outer
   base's build list becomes a second Materials Processor, as long as the AI keeps one generator per two bases. It mirrors the
   late-game `energyBound` rule (generators where a second processor would go). The first tuning run swapped every outer
   generator and starved energy from minute 30, hence the floor.
3. **Strategic missile price toward energy** (`MISSILE_PROJECT.cost`, the silo). 2,160 / 1,710 becomes 1,800 / 2,070, and the
   silo 750 / 500 becomes 680 / 570. Both totals are unchanged, so the missile is still 1.5 times its 0.11 price (R26). This
   applies to players too, who bank both resources late (telemetry: 4-11k materials and 4-9k energy at minutes 40-55).
   A first try at 1,440 / 2,430 cost too much energy once item 2 had shifted the AI's economy toward materials.
4. **A Final Assault moves on from a ruin** (`RUIN_MOVE_ON`, `ruinMoveOn`). When the objective's headquarters has fallen and
   the rival holds another base, the assault gives the ruin 60 s (up to 150 s while its own capture is under way), then
   moves on to that base. The ruin is avoided for 120 s, and a passing squad takes it as a picket.
5. **An overwhelming Final Assault does not walk in step** (`CRUSH`). With odds of 3:1 or better against everything known to
   hold the objective (garrison and armed works, the planner's `odds`), the late approach march advances in bounds twice as
   long, and the muster waits at most 15 s instead of a minute. Even fights keep the careful approach.
6. **The anti-snowball windows end five minutes sooner** (`actionAIAdaptive` `ADAPT.fade`, `ADAPT.band`, `SHIELD.fade`,
   `SHIELD.late`). These are the leader's ease (now minutes 20-30), the trailing side's skill band (30-40), the defender's
   shield (25-35) and the late structure wear (30-40). They were set for matches decided near minute 38. With the mid-game
   economy the 2:1 lead comes 8-10 minutes sooner, and the beaten side kept its protection through most of the last
   stretch. None of them starts before minute 20. Maps with a `pace.late` factor (mapPace) scale them as before.
7. **A tug of war is a stalemate on every map** (`CHURN_EVERYWHERE`). The `churn` rule (aimatch) is now the default: a site that
   changed hands 3+ times in 10 minutes stays out of the stalemate key, so the strategic programme can start. A map's pace
   may opt out with `churn: false`.

## What did not change
- Everything before minute 10: the openings, the first expansion, Tier II (median 4.0-4.1 min), the first pushes (style
  openings 8.3-11.5 min) and the first battle (14-15 min, unchanged or later).
- Prices of units, facilities, cities and eras; income rates; the supply limit and war production.
- `actionAIRush.js` and `actionAIStyles.js`.

## Not taken
- **An AI that concedes a lost match.** Checked offline against the per-minute data: a side under 15-25 % of the strongest
  rival's power with two bases or fewer would have ended matches only 0-1.4 minutes sooner. The last stretch is the leader
  taking a rival's remaining bases, not a hopeless rival hiding.
- **Global price or income multipliers.** These speed up the opening too.

## The 4-player last stretch (ffapace lane, 2026-12-23)
`server/sim/lateFronts.js`; numbers in docs/feedback/2026-12-18/progress/ffapace.md.
- **Second front**: a Final Assault with crushing odds (3:1), a 2x lead in the match and 50+ units detaches a second
  operation against another rival's base (a rival's last base first), never below 2:1 for the main thrust.
- **Objectives by the ground route**: closing in, from minute 15, the objective ranking uses the ground route's length.
- **Rivals ally against a runaway human leader** in free-for-alls (1.8x the next side, from minute 20; ends under
  1.3x). It is not used against an AI leader, because in AI-only Crossroads it made matches longer.
- Result (64 matches): Stepping Stones 50.4 → 45.9, Highland Fork 44.9 → 43.9, Saltmarsh 34.5 → 33.9, Crossroads 51.9 →
  54.6 (seed noise; still open). The early game is identical; the anti-snowball windows are unchanged (snowball check
  in the progress doc).
