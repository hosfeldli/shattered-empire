// Global pacing and economy (pacing lane, 2026-12-22, fun and visuals plan: normal matches of 25-40 minutes without a
// faster early game). Numbers and before/after tables: docs/feedback/2026-12-18/progress/pacing.md; design notes:
// docs/balance/ECONOMY_PACING.md. Measured in 64 AI-only matches (tools/pacing-probe.mjs, 8 maps x 8 seeds): the AI's
// materials income stood still from minute 10 to minute 20 (median 926 -> 994 a minute) while its energy stock grew
// from 600 to 1,100 and on to 2,000-5,000 later; human seats in the telemetry had twice the AI's materials income by
// minute 10-15. Two causes, both in how the AI spends, not in the game's prices:
//
//  1. Cities captured and never settled. A captured city ruin waited 15-30 minutes for its headquarters (a 3rd city
//     costs 800 materials, a 4th 1,000: R19's rising city price), because the AI spent every material on troops as
//     long as its army was under 70 % of its floor, which in an attrition war it nearly always was. From minute 10 a
//     city held for SETTLE_FIRST.wait s without a headquarters is settled first: the army is only "pressed" (spending
//     the reserve) below SETTLE_FIRST.floor of its floor, new facilities and field works keep the price in hand, and
//     the next era waits for it. The first expansion (minutes 5-9) is untouched.
//  2. Energy banked while materials ran out. AI armies are mostly materials (rifle squads cost none; most units run
//     3:1), so a base's Energy Generator turned into unspent energy. While an AI is ENERGY_RICH (Tier II, past minute 10,
//     energy stock over ENERGY_RICH.stock and over ENERGY_RICH.over x its materials) the generator of an outer base's
//     build list becomes a second Materials Processor, the mirror of the late-game energyBound rule (actionAI).
//
// Both are AI behaviour (a human player decides for themself); the strategic missile's price moved toward energy
// (actionDefinitions MISSILE_PROJECT, the same total) for everyone.
import { ACTION_BUILDINGS } from './actionDefinitions.js';

export const SETTLE_FIRST = {
  from: 600,    // s: from minute 10 (the first expansion, minutes 5-9, is not touched)
  wait: 60,     // s a captured city has been held without a headquarters
  floor: .45,   // the army is pressed (spends the settlement reserve on troops) only below this share of its floor
  era: 150,     // s: the next era waits for a waiting city at most this long (then the era goes first)
};

/** The city an AI holds without a headquarters that it should settle before anything else, or null. */
export function settleFirst(game, civ, bases) {
  if (game.time < SETTLE_FIRST.from || game.horde) return null;
  let best = null;
  for (const s of bases) {
    if (s.hq || s.contested || s.owner !== civ.id) continue;
    if (game.time - (s.claimedAt ?? game.time) < SETTLE_FIRST.wait) continue;
    if (!best || (s.claimedAt ?? 0) < (best.claimedAt ?? 0) || s.claimedAt === best.claimedAt && s.id < best.id) best = s;
  }
  return best;
}

export const ENERGY_RICH = { from: 600, stock: 1200, over: 2.5 };
/** True while an AI banks energy it cannot spend (its materials run out first). */
export const energyRich = (game, civ) => civ.age >= 1 && game.time > ENERGY_RICH.from && !game.horde &&
  civ.res.energy > ENERGY_RICH.stock && civ.res.energy > ENERGY_RICH.over * Math.max(0, civ.res.materials);

/** An AI keeps at least one Energy Generator per two bases (the swap stops there: tuning run v2 overshot, energy ran
 *  short from minute 30 and 2,000-5,000 materials sat idle late). */
export function keepsGenerators(game, civ, bases) {
  let n = 0;
  for (const b of game.buildings.values()) if (b.owner === civ.id && b.type === 'power_plant') n++;
  return n >= Math.ceil(bases.filter((s) => s.hq).length / 2);
}

/** An outer base's build list while energy-rich: its Energy Generators become Materials Processors. */
export const materialsList = (build) => build.map((t) => (t === 'power_plant' ? 'depot' : t));

/** Whether a facility build keeps `reserve` materials in hand (economy buildings always go ahead). */
export const keepsReserve = (civ, type, reserve) => !reserve || type === 'depot' || type === 'power_plant' ||
  civ.res.materials - (ACTION_BUILDINGS[type]?.cost.materials || 0) >= reserve;

// 3. A Final Assault stuck on a ruin. When the objective's headquarters falls, the operation turns to taking the ruin
//    (actionAIOps.runOperation, secureSite) with the whole army. Traced (twin_rivers seed 2, minutes 51-60): the ruin of
//    the rival's capital stayed the objective for nine minutes, the army 40 out and never taking it, while the rival
//    held two more bases. Now, while the rival holds another base, a Final Assault gives the ruin RUIN_MOVE_ON.hold s
//    (more while its own capture is under way, at most RUIN_MOVE_ON.most s), then moves on to that base; the ruin stays
//    out of the objectives for RUIN_MOVE_ON.avoid s and a passing squad takes it as a picket (managePickets).
export const RUIN_MOVE_ON = { hold: 60, most: 150, avoid: 120 };
/** The next enemy base a Final Assault on a fallen headquarters should move on to, or null to keep at the ruin. */
export function ruinMoveOn(game, civ, p, target, enemyBases, hold = RUIN_MOVE_ON.hold) {
  const live = game.siteById.get(target?.id);
  if (!live || !live.slots || live.hq || live.owner === civ.id) { if (p.ruinAt) p.ruinAt = null; return null; }
  if (p.ruinAt?.site !== live.id) p.ruinAt = { site: live.id, at: game.time };
  const held = game.time - p.ruinAt.at;
  if (held < hold) return null;
  if (held < RUIN_MOVE_ON.most && live.by === civ.id && live.progress > 0 && !live.contested) return null;   // nearly taken: finish it
  return enemyBases.find((s) => s.id !== live.id && s.hq) || null;
}

// 4. An overwhelming Final Assault walks in step. Late in a won match (traced: crossroads seed 2, minutes 40-61) a
//    150-strong army took the rival's last seven bases one at a time, about three minutes each: the late approach march
//    advances in bounds of APPROACH.bound (14) for the body to keep together, then the forces muster up to a minute
//    before stepping off, and each base fell in under 30 s once they did. When the strike force has CRUSH.odds or more
//    against everything known to hold the objective (its garrison and armed works, actionAI odds), the bound is CRUSH.bound
//    times longer and the muster waits at most CRUSH.muster s. Even fights keep the careful approach.
export const CRUSH = { odds: 3, bound: 2, muster: 15 };

// 5. The anti-snowball protections end with the mid game they were tuned for. The leader's ease (ADAPT.fade), the
//    trailing side's skill band (ADAPT.band), the defender's shield (SHIELD.fade) and the late structure wear
//    (SHIELD.late) were set (2026-12-19) for matches decided at about minute 38. With the AI's economy growing through
//    the mid game, the decisive army lead now comes 8-10 minutes sooner, and with the old windows a beaten side kept its
//    protection through most of the last stretch (tuning run v2: the time from a 2:1 army lead to the end rose from 15
//    to 17 minutes). Each window moves five minutes earlier (actionAIAdaptive ADAPT / SHIELD); none starts before
//    minute 20, so the first pushes and the early fights are untouched.
//
// 6. A tug of war is a stalemate on every map. The strategic programme's stalemate clock ignores a site that changed
//    hands 3+ times in 10 minutes (aimatch's `churn`, only on Fortress Pass and Stepping Stones). Traced (twin_rivers
//    seed 1, tuning run v3): two even AIs traded Ford Camp and Ridgeway for 60 minutes, every flip reset the clock and
//    the match reached the 100-minute cap. CHURN_EVERYWHERE makes it the default; a map's pace may still say
//    `churn: false`.
export const CHURN_EVERYWHERE = true;
