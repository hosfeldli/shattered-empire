// Flight for the action RTS: authoritative and deterministic (fixed DT, no randomness).
//
// Fixed-wing aircraft (the Warthog and the bomber), flight model of the air-movement pass (2026-12-12):
//  - Turns are banked. The bank is limited (Warthog 55°, bomber 46°) and the turn rate it gives is
//    AIR_G * tan(bank) / airspeed, so a slow aircraft turns tighter and a fast one wider; below its corner
//    speed the wing has less lift to spare and the turn opens up again. The turn rate itself changes at the
//    roll rate, and the heading controller rolls out early enough never to overshoot (no S-turns).
//  - Energy: airspeed and altitude trade (dv = -AIR_G * climb rate / v * dt). A dive gains speed, a
//    climb-out bleeds it; the throttle only slowly pulls the airspeed back to what the phase wants.
//  - Climb and descent are limited by a flight-path angle (and, climbing, by spare thrust), and the climb
//    rate changes at a pitch rate: the nose comes up and over instead of the altitude stepping.
//  - Takeoff: a ground roll with nose-wheel steering until rotation speed, then a wings-level climb-out.
//  - Landing ('return'): a glide slope down to the landing spot at approach speed, a flare that slows the
//    sink just above the ground, touchdown, and a braking roll on the ground (see rollout).
//  - On station the aircraft flies its racetrack at loiter speed, and waypoints are flown by: it starts
//    the turn onto the next leg a turn radius early instead of overshooting the point and swinging back.
//  - Attack runs:
//      run        -> hold the attack line (cross-track guidance), dive along a line that bottoms out at the run altitude
//                    where the gun window opens; the Warthog fires a one-second cannon burst whose impacts
//                    walk along its ground track through the target, the bomber releases as it passes over
//      pull-out   -> once the burst is over the aircraft pulls up and climbs back to cruise
//      extend     -> carry on straight past the target, climbing out (and bleeding speed)
//      reposition -> a hard banked turn back (alternating sides) until the nose is on the target; the new
//                    attack line is laid from where it rolls out, and the loop repeats until the target dies
//
// Helicopters and drones fly a velocity with momentum: they accelerate along their path and brake into a
// hover, and the sideways (turning) acceleration is limited like a banked turn, so a hard turn at speed is a
// wide curve and the craft slows down for it. They lift off vertically before nosing over, and on landing
// they come to a hover over the pad, then let down gently.
import { DT, H } from './constants.js';
import { WEAPON_KEYS, WEAPONS } from './weapons.js';
import { ACTION_UNITS } from './actionDefinitions.js';
import { distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { emit } from './combat.js';
import { AIR_RUNS, LINE_UP, resumeOf, returnToBase } from './actionAir.js';   // (circular, used at run time only)
import { kamikazeDive } from './droneSwarm.js';
import { dogfightStep } from './airSuperiority.js';

/** Gravity of the flight model (map units/s²): bank b gives turn rate AIR_G * tan(b) / airspeed (client: PROTOCOL.md §6). */
export const AIR_G = 4;
// Energy exchange (map units/s²): airspeed changes by -AIR_ENERGY * climb rate / airspeed. Softer than AIR_G, so a
// glide slope can still be flown at approach speed and a strafing dive gains ~15% speed, not ~25%.
const AIR_ENERGY = 2.5;
const GROUND = .045;         // altitude of an aircraft on the ground

// bank: steepest bank (rad); roll: how fast the turn rate may change (rad/s²); pitch: how fast the climb rate
// may change (units/s²); climb / dive: steepest flight-path climb / dive (fraction of airspeed); cruise / runAlt:
// altitudes; runSpeed: share of top speed on the attack line; loiter: station circle radius, flown at
// loiterSpeed; rotate: lift-off speed and approach: landing speed (share of top speed); thrust / drag: most the
// throttle and speed brakes can change the airspeed (share of top speed per second); glide: glide-slope
// gradient; diveSlope: the dive line onto the run altitude.
// R33 (2026-12-18, user: "raise the flight level and anti-air engagement level so it looks like they are more flying and
// only dip down to attack"): cruise raised (Warthog 1.25 -> 2.1, bomber 2.6 -> 3.4); the Warthog dives to its run
// altitude down a steeper line from further out (runIn), the bomber dips from 3.4 to 2.6 for its bomb run only.
// AA has no altitude ceiling (its range is horizontal), and flak bursts at the aircraft's altitude, so it still reaches.
// airhimars (2026-12-20, user: "raise the flying height and have the flying units go up and down to attack or when in dog
// fights"): every cruise is raised about 1.3x, keeping the order (helicopter 1.65 < drones 1.95 < Warthog 2.8 < jet 3.4 <
// bomber 4.4). The Warthog dives down a steeper line (diveSlope .5 -> .6) onto the same run altitude; the jet dives onto a
// ground target it is ordered to attack and climbs and dives through a dogfight (dogfightAlt); the bomber dips from 4.4 to
// 3.3 for its runs; helicopters drop from 1.65 to .95 to fire. The Mire's reach moved with them (mireSpires SPIRE.maxAlt
// 2.2, mireWorm WORM.swat.low 1.4), so it still reaches only helicopters, drones and aircraft on low attack runs.
// fb/cleanup (2026-12-22, user: "the strategic bomber should fly 2x as high"): the bomber cruises at 8.8 and runs at 6.6
// (were 4.4 / 3.3). Its dive line onto the run height is twice as steep (diveSlope .25 -> .5, dive .26 -> .52), so the dip
// starts as far out as before. It comes home at its old cruise (homeAlt 4.4), so the glide slope onto its airfield is as
// long as before. AA reach is horizontal and flak bursts at the aircraft's altitude, so air defence still reaches it.
// Its bombs fall for longer from the new height (actionCombat.bombFall), and the launch event carries that flight time
// to the client.
export const ROTARY_ALT = { helicopter: { cruise: 1.65, engaged: .95 }, drone: { cruise: 1.95, engaged: 1.2 } };
const FLIGHT = {
  // airflight (2026-12-29, user: "the warthog doesn't shoot out of its nose like it should"): the gun run is a real dive
  // onto the target. The dive line (diveSlope .55, ~29 degrees) aims at the target and bottoms out GUN_PULL short of it; the
  // cannon opens 4.8 out, high in the dive, so the nose points down at the impacts for the whole burst (runIn 4.2 -> 6.4:
  // lined up before the dive starts; dive .5 -> .62: the descent the line asks for)
  fighter: { bank: .96, roll: 1.5, pitch: 2.6, climb: .3, dive: .62, cruise: 2.8, runAlt: .52, runSpeed: .9, loiter: 3.0,
    loiterSpeed: .85, rotate: .5, approach: .6, thrust: .45, drag: .3, glide: .17, diveSlope: .55, runIn: 6.4 },
  // aircombat (2026-12-28): runIn 3.2 -> 5.6, so the bomber is lined up and level before its stick starts to fall (it
  // releases each bomb ahead of its mark: STICK.lead)
  bomber: { bank: .8, roll: .9, pitch: .7, climb: .2, dive: .52, cruise: 8.8, runAlt: 6.6, runSpeed: 1, loiter: 3.8,
    loiterSpeed: .85, rotate: .5, approach: .6, thrust: .35, drag: .25, glide: .2, diveSlope: .5, runIn: 5.6, homeAlt: 4.4 },
  // 2026-12-19 the fighter jet (airSuperiority.js): the most agile and the fastest; in a chase it slows to about its
  // corner speed (chaseSpeed) so it can turn inside a helicopter's circle; it holds near its quarry's height
  jet_fighter: { bank: 1.2, roll: 2.2, pitch: 1.5, climb: .4, dive: .5, cruise: 3.4, runAlt: .8, runSpeed: 1, loiter: 2.6,
    loiterSpeed: .72, rotate: .45, approach: .55, thrust: .6, drag: .4, glide: .17, diveSlope: .4, runIn: 4, chaseSpeed: .78 },
};
for (const f of Object.values(FLIGHT)) f.lift = AIR_G * Math.tan(f.bank);   // most sideways acceleration (map units/s²)
export const isFixedWing = (type) => Object.hasOwn(FLIGHT, type);
/** Racetrack turn radius for this fixed-wing type on station (actionAir.stationPath), or 0. */
export const loiterRadius = (type) => FLIGHT[type]?.loiter || 0;
// Station racetracks: half the straight leg by type, scaled by mission (actionAir.stationPath lays the same oval
// out as waypoints for the route preview; the jet itself flies the oval by guidance, see ovalHeading).
const ORBIT_HALF = { fighter: 3.2, bomber: 3.6, jet_fighter: 3 };
const KIND_SCALE = { scout: 1.3, intercept: 1.15, support: .9, patrol: 1, orbit: 1, route: 1 };
/** {half, radius} of the station racetrack this fixed-wing type flies for an order kind. */
export function racetrackSize(type, kind) {
  const s = KIND_SCALE[kind] ?? 1;
  return { half: (ORBIT_HALF[type] || 3) * s, radius: loiterRadius(type) * s };
}

const EXTEND = 6;            // distance flown past the target before turning back (airflight: 4.5 -> 6, room for the longer run-in)
// airflight (2026-12-29): the cannon opens between GUN_OPEN and GUN_CLOSE short of the target (was 2.5 / .6: a one-second
// burst carried the jet past its own impacts, so it was drawn firing backwards); a longer 1.1 s burst whose impacts walk
// from 1.2 short of the target to .7 past it, finished while the target is still ahead of and below the nose. The dive
// bottoms out GUN_PULL short of the target. STRAFE_TICK .55 -> .63 keeps the damage a pass deals (a target under the walk
// now takes ~5.9 ticks of fire instead of ~6.8).
const GUN_OPEN = 4.8, GUN_CLOSE = 3.0, GUN_PULL = .5;
const BURST_TICKS = 11;      // 1.1 s burst
const IMPACT_BEFORE = 1.2, IMPACT_AFTER = .7;   // the walk of impacts around the target, along the track
const HIT_R = .22;           // impact spread either side of the track
const STRAFE_TICK = .63;     // share of attack per burst tick on each target under the impacts
const VID_GAU8 = WEAPON_KEYS.indexOf('gau8');
const ORBIT_ORDERS = new Set(['patrol', 'intercept', 'scout', 'support', 'orbit', 'route', 'escort']);   // escort: airctl 2026-12-28

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const angleDelta = (a, b) => Math.atan2(Math.sin(b - a), Math.cos(b - a));
const norm = (a) => Math.atan2(Math.sin(a), Math.cos(a));
const turn = (from, to, max) => norm(from + clamp(angleDelta(from, to), -max, max));

// R34 bomber runs: the stick of bombs lands at these distances along the line (either side of the aim point), each bomb
// STICK.share of a full bombing blast; the run racetrack's straight is LINEUP either side of the aim point.
// aircombat (2026-12-28, user: "Improve the flight patterns and effectiveness of bombers to line up a bombing run"): a
// longer stick of smaller bombs: 10 bombs .36 apart over 3.24, radius .78, each .95 of a blast (was 5 over 1.6 at radius
// 1.28; BOMB_SHARE .42 never reached the blast: actionGame.bombard dropped it). By the blast sums of a column of seven
// vehicles .5 apart: a run ALONG it deals about 1.19x the old stick (25 blasts, was 21), a run across it about .6x (10.5,
// was 17.8) and a run 1 off the line about .23x (2.7, was 11.7): the line-up is what makes a bomber deadly, and a column
// that turns or spreads out is the counter. Each bomb is released ahead of its mark by STICK.lead of its forward throw
// (airspeed x fall time) and lands on the bomber's own track. The heading follows the target's long axis (runHeading).
export const STICK = { n: 10, spacing: .36, share: .95, radius: .78, lead: .5, axisReach: 1.9 };
export const BOMB_MARKS = Array.from({ length: STICK.n }, (_, k) => Math.round((k - (STICK.n - 1) / 2) * STICK.spacing * 1000) / 1000);
export const LINEUP = 7;
/** How far ahead of its mark (map units along the run) a bomb leaves the bay: the bomb's forward throw over its fall. */
export function releaseLead(u) {
  const fall = (WEAPONS.bombs.flight || .9) * Math.sqrt(Math.max(3.3, u.altitude || 0) / 3.3);
  return (u.airspeed || 0) * fall * STICK.lead;
}
const bombTurn = (spec, pace) => Math.max(spec.loiter * 1.6, pace / turnLimit(spec, pace, pace) * 1.5);
// The racetrack of a bomber's runs: its +axis leg (on the +perp side, see ovalHeading) runs through (tx, tz) along h.
function bombOval(run, R) {
  return { x: wrapX(run.tx - Math.cos(run.h) * R), z: run.tz + Math.sin(run.h) * R, axis: run.h, half: LINEUP, radius: R };
}

function climb(u, target, up = .055, down = .075) {
  u.altitude = Math.max(GROUND, (u.altitude || 0) + clamp((target - (u.altitude || 0)) * .12, -down, up));
}

// Stop at the end of a route without losing airspeed or heading (stopUnit zeroes both).
function settle(game, u, stopUnit) {
  const yaw = u.yaw;
  u.destinationFacing = null;
  stopUnit(game, u, true);
  u.yaw = yaw;
}

// A rate that reaches `err` without overshoot when it may change by at most `acc` per second: the
// time-optimal approach, softened (gain) near the end and capped at `max`.
const approachRate = (err, acc, gain, max) => Math.sign(err) * Math.min(max, Math.abs(err) * gain, Math.sqrt(2 * acc * Math.abs(err)) * .85);

// ------------------------------------------------------------------ motion

export function flyAircraft(game, u, def, stopUnit) {
  const pace = def.speed * (u.mods?.speed || 1);
  if (isFixedWing(u.type)) fixedWing(game, u, pace, FLIGHT[u.type], stopUnit);
  else rotary(game, u, pace, stopUnit);
}

// Heading error toward a point, or 0 (hold course) while the point is inside the turning circle on
// that side: the aircraft extends until it can turn onto it instead of circling it forever.
function steer(u, p, radius) {
  const dx = dxBetween(u.x, p.x), dz = p.z - u.z;
  const err = angleDelta(u.yaw, Math.atan2(dx, dz));
  if (Math.abs(err) < .3) return err;
  const side = err > 0 ? 1 : -1, cx = Math.cos(u.yaw) * radius * side, cz = -Math.sin(u.yaw) * radius * side;
  return (dx - cx) ** 2 + (dz - cz) ** 2 < radius * radius * .92 ? 0 : err;
}

// Heading error that holds a circle of radius R round c (dir 1: turning right, -1: left).
function orbit(u, c, R, dir) {
  const fx = dxBetween(c.x, u.x), fz = u.z - c.z, r = Math.hypot(fx, fz);
  if (r < 1e-6) return 0;
  guideK = dir / Math.max(r, R * .6);
  return angleDelta(u.yaw, Math.atan2(fx, fz) + dir * (Math.PI / 2 + Math.atan((r - R) * .5)));
}

// The racetrack of the station the aircraft is ordered to hold, or null: a station mission once its axis is set
// (actionAir.stationPath), or a patrol between one or two waypoints. {x, z, axis, half, radius}.
function stationOval(u) {
  const o = u.airOrder;
  if (!o) return null;
  if (o.kind === 'route') {
    const r = o.route;
    if (r?.length === 2) {
      const dx = dxBetween(r[0].x, r[1].x), dz = r[1].z - r[0].z;
      return { x: r[0].x + dx / 2, z: r[0].z + dz / 2, axis: Math.atan2(dx, dz), half: Math.hypot(dx, dz) / 2, radius: loiterRadius(u.type) * .85 };
    }
    if (r?.length !== 1 || o.axis == null) return null;
    return { x: r[0].x, z: r[0].z, axis: o.axis, ...racetrackSize(u.type, 'patrol') };
  }
  if (!o.point || o.axis == null || !ORBIT_ORDERS.has(o.kind)) return null;
  return { x: o.point.x, z: o.point.z, axis: o.axis, ...racetrackSize(u.type, o.kind) };
}

// Heading that flies the oval (the same circulation as actionAir.racetrack: out along the axis on the +perp side):
// tangent to it, turned in or out by how far off it the aircraft is. Also returns the distance off it.
function ovalHeading(u, ov, lead) {
  const ax = Math.sin(ov.axis), az = Math.cos(ov.axis);
  const rx = dxBetween(ov.x, u.x), rz = u.z - ov.z;
  const a = rx * ax + rz * az, c = rx * az - rz * ax;
  const na = a - clamp(a, -ov.half, ov.half), r = Math.hypot(na, c) || 1e-6;
  const k = -clamp((r - ov.radius) * .5, -1.6, 1.6);
  const da = c / r + na / r * k, dc = -na / r + c / r * k;
  ovalOff = r - ov.radius;
  // the arcs turn left (this circulation); the curvature is read `lead` ahead (out along the axis on the +perp
  // side, back on the other), so the roll into and out of each end starts early and is centred on the joint
  guideK = Math.abs(a + (c >= 0 ? lead : -lead)) > ov.half ? -1 / ov.radius : 0;
  return Math.atan2(da * ax + dc * az, da * az - dc * ax);
}
const ENTRY = { x: 0, z: 0 };   // airflight: the entry point being flown to (reused, no allocation)
// set by the guidance above: distance off the oval, and the curvature of the path being flown (1/radius, + right)
let ovalOff = 0, guideK = 0;

// Whether the turn onto the leg after q (to next) should start now, for a turn of radius r.
function flyBy(u, q, next, r) {
  const dx = dxBetween(u.x, q.x), dz = q.z - u.z, d = Math.hypot(dx, dz);
  const change = Math.abs(angleDelta(Math.atan2(dx, dz), Math.atan2(dxBetween(q.x, next.x), next.z - q.z)));
  return d < r * Math.tan(Math.min(change, 2.2) / 2);
}

// Whether a fixed-wing aircraft is done with waypoint q (next: the one after it, r: its turn radius).
// Waypoints are flown by: the turn onto the next leg starts r * tan(half the course change) short of q.
function passed(u, q, next, r) {
  const dx = dxBetween(u.x, q.x), dz = q.z - u.z, d = Math.hypot(dx, dz);
  if (d < Math.max(.3, u.airspeed * DT * 1.6)) return true;
  const bearing = Math.atan2(dx, dz);
  if (d < 1.1 && Math.abs(angleDelta(u.yaw, bearing)) > 1.6) return true;   // abeam or behind: it went by
  if (!next) return false;
  const change = Math.abs(angleDelta(bearing, Math.atan2(dxBetween(q.x, next.x), next.z - q.z)));
  return d < r * Math.tan(Math.min(change, 2.2) / 2);
}

// Position relative to the attack line through the target: s along the attack heading (negative
// short of the target), ct across it (positive to the right).
export function runFrame(u, run) {
  const px = dxBetween(run.tx, u.x), pz = u.z - run.tz, sh = Math.sin(run.h), ch = Math.cos(run.h);
  return { s: px * sh + pz * ch, ct: px * ch - pz * sh };
}

/** Most turn rate at airspeed v (rad/s): the banked-turn limit, with less lift to spare below the corner speed. */
function turnLimit(spec, pace, v) {
  const corner = pace * .75, k = v < corner ? (v / corner) ** 2 : 1;
  return spec.lift * Math.max(.15, k) / Math.max(v, .3);
}

// airhimars (2026-12-20, user: "have the flying units go up and down ... when in dog fights"): the height a fighter jet
// wants while it chases `foe` (fd away, err off its nose).
//  - a ground target (an ordered attack): a strafing dive, down a line onto runAlt as it closes, climbing out once past
//  - an aircraft: a little above the quarry, rolling up and down through the fight (a slow per-jet weave, larger against
//    other fixed-wing aircraft), and trading height for the turn when the quarry is far off the nose (it dives into a
//    hard turn and zooms back up out of it). The energy exchange in fixedWing makes the dives fast and the zooms slow.
// Deterministic (game time and the unit id), no allocation.
const WEAVE = { rate: .5, air: .45, fixed: .9, turnDive: .5, floor: 1, ceil: .8 };
function dogfightAlt(game, u, foe, fd, err, spec) {
  if (!ACTION_UNITS[foe.type]?.air) return clamp(spec.runAlt + Math.max(0, fd - 1.2) * spec.diveSlope, spec.runAlt, spec.cruise);
  const amp = isFixedWing(foe.type) ? WEAVE.fixed : WEAVE.air;
  const weave = amp * Math.sin(game.time * WEAVE.rate + u.id * 2.4);
  const turnDive = WEAVE.turnDive * clamp((Math.abs(err) - .5) / 1.2, 0, 1);
  return clamp((foe.altitude || 1) + .35 + weave - turnDive, WEAVE.floor, spec.cruise + WEAVE.ceil);
}

// airflight (2026-12-29, user: "dog fight or jets doing anti-air don't look correct"): how a fighter jet flies against an
// aircraft (u.dogfight, airSuperiority.js picks it and fires). Returns the heading error to fly; DF holds the wanted
// airspeed and height. Phases in u.dfPhase (until u.dfUntil): 0 pursue, 1 extend, 2 / 3 break turn right / left.
//  - pursue another jet, bomber or Warthog: lead pursuit while far (onto where it will be), easing to lag pursuit close in
//    (aiming a little behind it), so the jet stays behind its quarry and inside its nose cone instead of flying past it
//  - pursue a helicopter or drone: a slashing attack. Full speed, diving in from above along the line of sight, a missile
//    once it sits in the nose cone, then straight through and away
//  - overshoot (the quarry passes behind the wing line close in): extend, wings level at full power (climbing away from a
//    slow quarry) for EXT_JET / EXT_SLOW seconds, then come round for the next pass
//  - break: a hostile jet chasing this one sits close behind it with this jet in its nose: a maximum-rate turn toward the
//    attacker's side, nose low, for BREAK_FOR seconds. Two jets on each other's tails turn into each other: a scissors.
// Deterministic (game time, positions), no allocation.
const DFM = { lagNear: 2.2, lag: .3, leadMax: 1.2, overshoot: 1.5, offTail: 1.45, extJet: 1.5, extSlow: .5,
  slashLow: .3, slashSlope: .45, breakNear: 3.4, breakOff: 2.0, breakCone: .8, breakFor: 1.6 };
const DF = { want: 0, alt: 0 };
function dogfightMove(game, u, foe, fdx, fdz, fd, v, pace, spec) {
  const fixed = isFixedWing(foe.type), bearing = Math.atan2(fdx, fdz), off = angleDelta(u.yaw, bearing);
  const foeAlt = foe.altitude || 1, alt0 = u.altitude || 0;
  if (u.dfPhase && game.time >= u.dfUntil) u.dfPhase = 0;
  if (!u.dfPhase && fixed && foe.dogfight === u.id && fd < DFM.breakNear && Math.abs(off) > DFM.breakOff
    && Math.abs(angleDelta(foe.yaw, bearing + Math.PI)) < DFM.breakCone) {
    u.dfPhase = off >= 0 ? 2 : 3; u.dfUntil = game.time + DFM.breakFor;
  }
  if (u.dfPhase === 1) {
    DF.want = pace;
    DF.alt = fixed ? clamp(foeAlt + .3, WEAVE.floor, spec.cruise + WEAVE.ceil) : spec.cruise;
    return 0;
  }
  if (u.dfPhase >= 2) {
    DF.want = pace * spec.chaseSpeed;
    DF.alt = Math.max(WEAVE.floor, alt0 - .6);
    return (u.dfPhase === 2 ? 1 : -1) * Math.PI;
  }
  const lead = fixed
    ? fd < DFM.lagNear ? -DFM.lag * clamp((DFM.lagNear - fd) / DFM.lagNear * 2, 0, 1) : clamp(fd / Math.max(v, 1), 0, DFM.leadMax)
    : clamp(fd / Math.max(v, 1), 0, DFM.leadMax) * .6;
  const err = angleDelta(u.yaw, Math.atan2(fdx + (foe.vx || 0) * lead, fdz + (foe.vz || 0) * lead));
  if (fd < DFM.overshoot && Math.abs(off) > DFM.offTail) { u.dfPhase = 1; u.dfUntil = game.time + (fixed ? DFM.extJet : DFM.extSlow); }
  if (fixed) {
    DF.want = pace * (fd < 3.5 ? spec.chaseSpeed : 1);
    DF.alt = dogfightAlt(game, u, foe, fd, err, spec);
  } else {
    DF.want = pace;
    DF.alt = clamp(foeAlt + DFM.slashLow + Math.max(0, fd - 1) * DFM.slashSlope, WEAVE.floor * .9, spec.cruise);
  }
  return err;
}

function fixedWing(game, u, pace, spec, stopUnit) {
  // spawned aloft (from a headquarters or a scenario) it is already flying; on a pad it starts from rest
  if (u.airspeed == null) u.airspeed = (u.altitude || 0) > .2 ? pace * .8 : 0;
  if (u.vy == null) u.vy = 0;
  u.turnRate ||= 0;
  if (u.grounded) { rollout(u, pace); return; }
  const v = u.airspeed, alt0 = u.altitude || 0, vrot = spec.rotate * pace;
  const rolling = alt0 <= GROUND + .002 && v < vrot;   // on the ground below lift-off speed
  let wMax = turnLimit(spec, pace, v);
  const r = v / wMax;   // tightest turn radius now
  let err = 0, want = pace, alt = spec.cruise, station = false, final = false, oval, sink = 0;
  guideK = 0;
  const run = u.run;
  const foe = spec.chaseSpeed && u.dogfight ? game.units.get(u.dogfight) : null;
  if (foe && !run && u.airOrder?.kind !== 'return') {
    // fighter jet chase (airSuperiority.js): lead pursuit onto where the quarry will be, at about the corner speed
    // when close (a tighter turn), holding a little above its height; overshot and close: extend, then come round
    const fdx = dxBetween(u.x, foe.x), fdz = foe.z - u.z, fd = Math.hypot(fdx, fdz);
    if (ACTION_UNITS[foe.type]?.air) {
      const m = dogfightMove(game, u, foe, fdx, fdz, fd, v, pace, spec);
      err = m; want = DF.want; alt = DF.alt;
    } else {
      const lead = clamp(fd / Math.max(v, 1), 0, 1.2);
      err = angleDelta(u.yaw, Math.atan2(fdx + (foe.vx || 0) * lead, fdz + (foe.vz || 0) * lead));
      if (fd < .8 && Math.abs(err) > 1.5) err = 0;
      want = pace * (fd < 3.5 ? spec.chaseSpeed : 1);
      alt = dogfightAlt(game, u, foe, fd, err, spec);
    }
  } else if (run) {
    const px = dxBetween(run.tx, u.x), pz = u.z - run.tz, sh = Math.sin(run.h), ch = Math.cos(run.h);
    const s = px * sh + pz * ch;
    if (run.phase === 'run') {
      err = angleDelta(u.yaw, run.h - clamp((px * ch - pz * sh) * 1.3, -.9, .9));
      want = pace * spec.runSpeed;
      // the dive: a line down onto the run altitude where the gun window opens; pull out once the pass is fired
      // (the bomber holds its run height to the end of its stick of bombs, R34)
      const pulled = run.drop !== undefined ? run.drop >= BOMB_MARKS.length : s > -GUN_PULL && !run.burst || s > .2;
      // airflight: the dive line ends in a round-out (a parabola over the run the pitch rate needs to arrest the sink), so the
      // Warthog levels at its run altitude instead of sinking through it
      const xd = Math.max(0, -s - GUN_PULL), x0 = Math.max(.3, spec.diveSlope * v * v / spec.pitch);
      const line = Math.min(spec.cruise, spec.runAlt + spec.diveSlope * (xd < x0 ? xd * xd / (2 * x0) : xd - x0 / 2));
      // (the dive waits until the aircraft is lined up: it holds its height while still turning onto the line)
      // aircombat: the bomber flies its run straight and level at its run height (it let down on the approach leg) and
      // climbs out once the last bomb has left the bay
      alt = pulled ? spec.cruise : run.drop !== undefined ? spec.runAlt : Math.abs(angleDelta(u.yaw, run.h)) < .6 ? line : Math.max(line, Math.min(alt0, spec.cruise));
      // airflight: on the dive line the sink follows the line's own slope at this speed (feed-forward, as on a glide slope),
      // so the Warthog is down the line in a steady ~29 degree dive when it opens fire instead of still pushing over
      if (run.drop === undefined && !pulled && line < spec.cruise && alt === line && alt0 > line - .3) sink = spec.diveSlope * v * Math.min(1, xd / x0);
    } else if (run.drop !== undefined) {
      // R34: the bomber comes round for its next run along the SAME line, on a wide racetrack whose run leg passes
      // through the aim point heading run.h: it extends past the target, makes a long arc, flies back offset, and a
      // second long arc lines it up again (the turns are bombTurn wide, far wider than its tightest turn)
      const R = bombTurn(spec, pace), ov = bombOval(run, R);
      err = angleDelta(u.yaw, ovalHeading(u, ov, v * v / (R * 2 * spec.roll)));
      // aircombat: closing on the target it lets down toward its run height (fully on the lined-up approach leg), so
      // the run itself is flown level
      const ct = px * ch - pz * sh, near = Math.hypot(px, pz);
      alt = Math.min(alt, clamp(spec.runAlt + Math.max(0, near - (LINEUP + 5)) * .3, spec.runAlt, spec.cruise));
      if (s < 0 && s > -(LINEUP + 3) && Math.abs(ct) < 1.2 && Math.abs(angleDelta(u.yaw, run.h)) < .5) alt = spec.runAlt;
    } else if (run.phase === 'extend') err = angleDelta(u.yaw, run.h);
    else if (run.entry) {
      // airflight: out to the entry point of the next pass first (reposition), then round onto the target
      ENTRY.x = run.ex; ENTRY.z = run.ez;
      err = steer(u, ENTRY, r);
    } else {
      // reposition: turn round toward the target, committed to one side while it is behind
      err = angleDelta(u.yaw, Math.atan2(dxBetween(u.x, run.tx), run.tz - u.z));
      if (Math.abs(err) > 2.2) err = (run.side || 1) * Math.PI;
    }
  } else if ((oval = stationOval(u))) {
    // on station: fly the racetrack itself (the waypoints are only the preview; passed ones are dropped)
    err = angleDelta(u.yaw, ovalHeading(u, oval, v * v / (oval.radius * 2 * spec.roll)));
    station = ovalOff < oval.radius * .6;
    want = station ? pace * spec.loiterSpeed : pace;
    if (u.goal) {
      let p = u.path[0];
      while (p && distance(u, p) < .9) { u.path.shift(); p = u.path[0]; }
      if (!p) settle(game, u, stopUnit);
    }
  } else if (u.goal) {
    let p = u.path[0] || u.goal;
    const radius = ORBIT_ORDERS.has(u.airOrder?.kind) ? Math.max(r, spec.loiter) : r * 1.15;
    // the landing spot is only reached on the ground (or just above it): passing it high is a go-around
    const landing = u.airOrder?.kind === 'return';
    while (p && (landing && u.path.length <= 1 ? alt0 < .14 && distance(u, p) < Math.max(.45, v * DT * 1.6) : passed(u, p, u.path[1], radius))) { u.path.shift(); p = u.path[0]; }
    if (!p) {
      const goal = u.goal;
      settle(game, u, stopUnit);
      if (!u.goal) u.anchor = { x: goal.x, z: goal.z };
      p = u.goal ? u.path[0] || u.goal : null;
    }
    const kind = u.airOrder?.kind;
    if (p) {
      err = steer(u, p, r);
      // fb/cleanup: homeward, a bomber lets down from its high cruise to its old one (homeAlt), so it reaches the glide slope
      const top = kind === 'return' ? spec.homeAlt ?? spec.cruise : spec.cruise;
      alt = Math.min(alt, top);
      if (kind === 'return' && u.path.length <= 1) {
        // finals: down the glide slope to the landing spot, slowing to approach speed
        final = true;
        const d = distance(u, p);
        alt = Math.min(top, GROUND + Math.max(0, d - .4) * spec.glide);
        // on the slope the sink follows the closing speed (feed-forward), the controller trims the rest
        if (alt < top && d > .4) sink = spec.glide * v * Math.max(0, Math.cos(angleDelta(u.yaw, Math.atan2(dxBetween(u.x, p.x), p.z - u.z))));
        want = pace * (spec.approach + (spec.loiterSpeed - spec.approach) * clamp((d - 3) / 5, 0, 1));
      } else if (ORBIT_ORDERS.has(kind)) { want = pace * spec.loiterSpeed; station = true; }
    } else { err = orbit(u, u.anchor, spec.loiter, u.id % 2 ? 1 : -1); want = pace * spec.loiterSpeed; station = true; }
  } else {
    if (!u.anchor) u.anchor = { x: wrapX(u.x + Math.sin(u.yaw) * 1.2), z: u.z + Math.cos(u.yaw) * 1.2 };
    err = orbit(u, u.anchor, spec.loiter, u.id % 2 ? 1 : -1);
    want = pace * spec.loiterSpeed; station = true;
  }
  // never fly off the top or bottom of the map: turn back toward its middle
  const ahead = tileAt(wrapX(u.x + Math.sin(u.yaw) * .9), u.z + Math.cos(u.yaw) * .9);
  if (ahead < 0) { err = angleDelta(u.yaw, u.z < H * .75 ? 0 : Math.PI); station = false; }

  // ---- vertical: the climb rate eases toward what closes the altitude gap, within the flight-path limits
  let vyWant;
  if (rolling) vyWant = 0;
  else {
    const up = Math.min(v * spec.climb, spec.thrust * pace * .6 * v / AIR_ENERGY);   // a climb may use 60% of the thrust
    vyWant = approachRate(alt - alt0, spec.pitch, 1.6, Infinity) - sink;
    vyWant = clamp(vyWant, -v * spec.dive, up);
    if (v < vrot * .9) vyWant = Math.min(vyWant, -(vrot * .9 - v) * .5);   // too slow to hold height: nose down
    if (final && alt0 < .2) vyWant = Math.max(vyWant, -.18 - (alt0 - GROUND) * 1.2);   // the flare
  }
  u.vy += clamp(vyWant - u.vy, -spec.pitch * DT, spec.pitch * DT);
  u.altitude = alt0 + u.vy * DT;
  if (u.altitude <= GROUND) { u.altitude = GROUND; if (u.vy < 0) u.vy = 0; }

  // ---- energy: the throttle (or speed brakes) pull toward the wanted airspeed; climbing costs speed, diving buys it
  // (on finals the speed brakes and flaps are out: it slows harder)
  const throttle = final ? clamp((want - v) * 2, -spec.drag * pace * 1.8, spec.thrust * pace) : clamp((want - v) * .8, -spec.drag * pace, spec.thrust * pace);
  const gravity = alt0 > GROUND + .002 ? -AIR_ENERGY * u.vy / Math.max(v, .5) : 0;
  u.airspeed = Math.max(0, v + (throttle + gravity) * DT);

  // ---- turn: banked, never snapped; gentle on the ground roll, in the climb-out and on station
  if (rolling) wMax = Math.min(wMax, .5);
  else if (alt0 < .35 && u.vy > .05) wMax *= .4;
  if (station) wMax = Math.min(wMax, v / (spec.loiter * .85));
  // feed-forward the turn of the circle being flown, the controller trims the heading error on top
  const rate = clamp(v * guideK + approachRate(err, spec.roll, 2.2, wMax), -wMax, wMax);
  const tr = u.turnRate;
  let next = tr + clamp(rate - tr, -spec.roll * DT, spec.roll * DT);
  if (Math.abs(next) > wMax) next = Math.sign(next) * Math.max(wMax, Math.abs(tr) - spec.roll * DT * 2);
  u.turnRate = next;
  u.yaw = norm(u.yaw + next * DT);
  step(u, u.airspeed);
}

// Move along the heading at speed v (map edges stop the move on that axis).
function step(u, v) {
  const d = v * DT, sx = Math.sin(u.yaw) * d, sz = Math.cos(u.yaw) * d;
  let nx = wrapX(u.x + sx), nz = u.z + sz, tile = tileAt(nx, nz);
  if (tile < 0) { nz = u.z; tile = tileAt(nx, nz); }
  if (tile < 0) { nx = u.x; tile = u.tile; }
  u.vx = dxBetween(u.x, nx) / DT; u.vz = (nz - u.z) / DT;
  u.x = nx; u.z = nz; u.tile = tile; u.speed = v;
}

// On the ground after landing: touchdown (a late one settles the last of the height) and a braking roll.
function rollout(u, pace) {
  u.turnRate = 0; u.vy = 0;
  u.altitude = Math.max(GROUND, (u.altitude || 0) - .035);
  if (u.airspeed > 0) {
    u.airspeed = Math.max(0, u.airspeed - pace * .65 * DT);
    step(u, u.airspeed);
  } else { u.airspeed = 0; u.vx = u.vz = u.speed = 0; }
}

function rotary(game, u, pace, stopUnit) {
  const heli = u.type === 'helicopter';
  const alt0 = u.altitude || 0;
  if (u.grounded) {
    // land: let down from the hover, slower in the last stretch
    u.fvx = u.fvz = 0; u.vx = u.vz = u.speed = 0;
    // (airhimars: from the higher cruise a little faster, .06 a tick, so a landing still takes about as long)
    u.altitude = Math.max(GROUND, alt0 - (alt0 > .25 ? .06 : .022));
    return;
  }
  // R33: helicopters and drones cruise higher and dip down only while they are engaging (airhimars: 1.65 / 1.95 cruising,
  // .95 / 1.2 engaged, ROTARY_ALT)
  const engaging = u.target && game.time - (u.lastCombat || -9) < 2.5;
  const band = heli ? ROTARY_ALT.helicopter : ROTARY_ALT.drone;
  climb(u, engaging ? band.engaged : band.cruise, .07, .1);
  kamikazeDive(game, u);   // R31: a one-way drone drops onto its target
  // forward and braking acceleration, and the sideways (turning) acceleration of a banked turn
  const accel = pace * (heli ? .7 : 1.1), brake = pace * (heli ? .75 : 1.2), side = pace * (heli ? .55 : 1.1);
  let vx = u.fvx || 0, vz = u.fvz || 0, wx = 0, wz = 0;
  // fb/heli: flying to its firing spot (actionAir.lineUpStep) it brakes into a hover there, whatever the order
  const hold = heli ? u.heliHold : undefined;
  const kind = u.airOrder?.kind, through = ORBIT_ORDERS.has(kind) && !hold;
  if (u.goal) {
    // on station (patrol, scouting, support) the craft flies through its orbit points without braking
    // flown by: the curve onto the next leg starts early (the turn radius at this speed x tan(half the change))
    const sp0 = Math.hypot(vx, vz), radius = sp0 * sp0 / side;
    let p = u.path[0];
    while (p && (distance(u, p) <= (u.path.length > 1 || through ? .3 : .05) || u.path.length > 1 && flyBy(u, p, u.path[1], radius))) { u.path.shift(); p = u.path[0]; }
    if (!p) { stopUnit(game, u, true); p = u.goal ? u.path[0] || u.goal : null; }
    if (p) {
      const dx = dxBetween(u.x, p.x), dz = p.z - u.z, d = Math.hypot(dx, dz) || 1;
      const final = u.path.length <= 1 && !through;
      let speed = final ? Math.min(pace, Math.sqrt(2 * brake * .8 * Math.max(0, d - .02))) : through ? pace * .6 : pace;
      // slow down for a hard turn, so it is a tighter curve; lift off before nosing over
      const sp = Math.hypot(vx, vz);
      if (sp > pace * .3) speed *= clamp(1 - (Math.abs(angleDelta(Math.atan2(vx, vz), Math.atan2(dx, dz))) - .75) / 1.6, .35, 1);
      // from a hover, the nose comes round toward the new heading before it really gets going
      else speed = Math.min(speed, pace * (.3 + .7 * clamp(1.4 - Math.abs(angleDelta(u.yaw, Math.atan2(dx, dz))), 0, 1)));
      if (alt0 < .25) speed = Math.min(speed, pace * .15);
      wx = dx / d * speed; wz = dz / d * speed;
    }
  }
  // the velocity turns toward what is wanted: along-track and sideways acceleration limited separately
  let ax = wx - vx, az = wz - vz;
  const sp = Math.hypot(vx, vz);
  if (sp > .1) {
    const tx = vx / sp, tz = vz / sp;
    const at = clamp(ax * tx + az * tz, -brake * DT, accel * DT), an = clamp(az * tx - ax * tz, -side * DT, side * DT);
    ax = tx * at - tz * an; az = tz * at + tx * an;
  } else {
    const a = Math.hypot(ax, az), max = accel * DT;
    if (a > max) { ax *= max / a; az *= max / a; }
  }
  vx += ax; vz += az;
  if (!u.goal && Math.hypot(vx, vz) < .01) vx = vz = 0;
  const nx = wrapX(u.x + vx * DT), nz = u.z + vz * DT, tile = tileAt(nx, nz);
  if (tile < 0) vx = vz = 0;
  else { u.x = nx; u.z = nz; u.tile = tile; }
  u.fvx = vx; u.fvz = vz; u.vx = vx; u.vz = vz;
  const v = Math.hypot(vx, vz);
  u.speed = v;
  // nose along the flight path when moving; toward what it is engaging when hovering
  let face = null;
  // fb/heli: lining up a shot, the nose stays on the target while it hovers and while it closes the last stretch to its
  // firing spot or sidesteps (a pedal turn and a side-slip, as an attack helicopter does); on a longer leg it flies nose first
  const held = hold && (game.units.get(hold.t) || game.buildings.get(hold.t));
  if (held && (v <= pace * .18 || Math.hypot(dxBetween(u.x, hold.x), hold.z - u.z) < LINE_UP.faceNear)) face = Math.atan2(dxBetween(u.x, held.x), held.z - u.z);
  else if (v > pace * .18) face = Math.atan2(vx, vz);
  else if (u.target) {
    const t = game.units.get(u.target) || game.buildings.get(u.target);
    if (t) face = Math.atan2(dxBetween(u.x, t.x), t.z - u.z);
  }
  // the yaw rate itself builds up and eases off (pedal turns and banked turns alike)
  const yawMax = heli ? 1.3 : 2.6, yawAcc = heli ? 2.4 : 5;
  const want = face == null ? 0 : approachRate(angleDelta(u.yaw, face), yawAcc, 3, yawMax);
  u.turnRate = (u.turnRate || 0) + clamp(want - (u.turnRate || 0), -yawAcc * DT, yawAcc * DT);
  u.yaw = norm(u.yaw + u.turnRate * DT);
}

// ------------------------------------------------------------------ attack runs

function startRun(game, u, target) {
  const dx = dxBetween(u.x, target.x), dz = target.z - u.z, d = Math.hypot(dx, dz);
  const toward = Math.atan2(dx, dz);
  u.run = { t: target.id, tx: target.x, tz: target.z, h: u.yaw, phase: 'extend', fired: 0, since: game.time, burst: null, passes: 0, ex: 0, ez: 0, entry: 0 };
  const runIn = FLIGHT[u.type].runIn;
  // airflight: straight onto the attack line only when the nose is already on the target and the wings are near level;
  // laid in the middle of a hard turn the line was overshot and the pass missed wide (was any heading within 1.25)
  if (d > runIn + .6 && Math.abs(angleDelta(u.yaw, toward)) < .35 && Math.abs(u.turnRate || 0) < .6) Object.assign(u.run, { phase: 'run', h: toward });
  else if (d > runIn + .6) reposition(game, u, u.run);
}

// Turn back for the next pass (air-movement pass 2026-12-12): a hard banked turn (the way the aircraft is already
// turning, else alternating sides) until the nose comes round onto the target; the attack line is then laid from
// where it rolls out (attackRuns), so it starts the run on the line instead of chasing a far initial point.
// airflight (2026-12-29): the turn goes out to an entry point first, runIn + 2.5 from the target on a bearing swung .9 rad
// round from where the aircraft is (the turn's side), so it rolls out far enough away to line up, dive and fire, and each
// pass comes in on a new heading. (Turning straight back at the target, it often rolled out inside the run-in, extended
// over the target and lost it.)
function reposition(game, u, run) {
  const side = Math.abs(u.turnRate || 0) > .2 ? Math.sign(u.turnRate) : run.passes % 2 ? 1 : -1;
  const spec = FLIGHT[u.type], b = Math.atan2(dxBetween(run.tx, u.x), u.z - run.tz) + side * .9, R = (spec?.runIn || 4) + 2.5;
  Object.assign(run, { phase: 'reposition', side, fired: 0, since: game.time, passes: run.passes + 1,
    ex: wrapX(run.tx + Math.sin(b) * R), ez: run.tz + Math.cos(b) * R, entry: spec?.runIn ? 1 : 0 });
}

function acquireGround(game, u, civ, near) {
  const order = u.airOrder;
  const focused = order?.point && (order.kind === 'gun_run' || order.kind === 'strike');
  const c = order?.point && order.kind !== 'return' ? order.point : !u.goal && u.anchor ? u.anchor : u;
  const radius = focused ? 3.3 : order?.radius && c === order.point ? order.radius + .4 : c === u ? 4.2 : 4.8;   // R14 area patrol
  let best = null, score = Infinity;
  for (const v of game.targets.query(c.x, c.z, radius, near)) {
    if (!(v.hp > 0) || !game.hostile(u.owner, v.owner) || !game.sees(civ, v)) continue;
    const vd = v.isUnit ? ACTION_UNITS[v.type] : null;
    if (vd?.air) continue;
    const armored = vd && (vd.move === 'tracked' || vd.move === 'wheeled');
    const s = distance(c, v) + (v.isUnit ? 0 : 1.2) - (armored ? .9 : 0) - (v.id === u.run?.t ? .5 : 0);
    if (s < score) { score = s; best = v; }
  }
  return best;
}

function startBurst(game, u, run, target, ct) {
  const sh = Math.sin(run.h), ch = Math.cos(run.h);
  // the impacts walk along the aircraft's own ground track, through the target
  const ox = run.tx + ch * ct, oz = run.tz - sh * ct;
  const x0 = wrapX(ox - sh * IMPACT_BEFORE), z0 = oz - ch * IMPACT_BEFORE, x1 = wrapX(ox + sh * IMPACT_AFTER), z1 = oz + ch * IMPACT_AFTER;
  run.burst = { x0, z0, x1, z1, k: 0 };
  run.fired = 1;
  u.airRuns = (u.airRuns || 0) + 1;   // R14: one attack pass flown (AIR_RUNS before it must rearm)
  if (u.airOrder?.once) u.airOrder.done = 1;   // a one-pass Strike has fired its pass
  u.lastCombat = game.time;
  emit(game, { k: 'strafe', a: tileAt(x0, z0), b: tileAt(x1, z1), s: u.id, t: target.id, w: VID_GAU8, f: BURST_TICKS * DT,
    ax: x0, az: z0, bx: x1, bz: z1 });
}

function burstStep(game, u, def, run, damage) {
  const b = run.burst, dx = dxBetween(b.x0, b.x1), dz = b.z1 - b.z0;
  const f0 = b.k / BURST_TICKS, f1 = (b.k + 1) / BURST_TICKS;
  b.k++;
  const ax = b.x0 + dx * f0, az = b.z0 + dz * f0, sx = dx * (f1 - f0), sz = dz * (f1 - f0);
  const len2 = sx * sx + sz * sz || 1;
  let amount = def.atk * STRAFE_TICK;
  if (u.kills) amount *= 1 + Math.min(3, Math.floor(u.kills / 4)) * .04;
  const near = [];
  for (const v of game.targets.query(wrapX(ax + sx / 2), az + sz / 2, Math.sqrt(len2) / 2 + HIT_R + .6, near)) {
    if (!(v.hp > 0) || !game.hostile(u.owner, v.owner) || v.isUnit && ACTION_UNITS[v.type].air) continue;
    const px = dxBetween(ax, v.x), pz = v.z - az, t = clamp((px * sx + pz * sz) / len2, 0, 1);
    if ((px - sx * t) ** 2 + (pz - sz * t) ** 2 > (HIT_R + (v.radius || .2)) ** 2) continue;
    damage(game, v, u, amount * (v.isUnit ? 1 : .55), 'gau8');
  }
  u.lastCombat = game.time;
  if (b.k >= BURST_TICKS) run.burst = null;
}

// R34 (user: "the strike bomber should do a rolling bombing strike that only goes in one direction, but needs to rearm
// every 3 bombing runs and has a long arc to re-line up"). The bomber's runs, on its explicit target (Attack, an area
// Patrol's pick, a right-click attack) or on a Strike point:
//   commit -> the run heading h is fixed (kept on the order, so it survives rearming) and every pass flies it
//   run    -> straight and level down the line; a stick of bombs walks along it, BOMB_MARKS apart, through the aim
//   circuit-> the wide racetrack (fixedWing: bombOval, turns bombTurn wide) back round onto the same line
// After AIR_RUNS.bomber passes it lands to rearm (and comes back to the order); a Strike is one pass, then home.
// aircombat (2026-12-28, user: "Improve the flight patterns and effectiveness of bombers to line up a bombing run"):
//   - the heading follows the target's long axis (runHeading: a column of vehicles, a row of buildings, a unit's road),
//     taking the end nearer the bomber's approach; the stick is centred on the cluster along that axis
//   - approach: the racetrack's run leg is LINEUP (7) long either side of the aim point, flown at run height once lined up
//   - run: straight and level; each bomb leaves the bay STICK.lead of its forward throw ahead of its mark (releaseLead) and
//     lands on the bomber's own track, so a run that is off the line misses by as much
//   - egress: it climbs out straight ahead to the end of the leg, then circles back for the next pass; an Attack order
//     re-reads the target's axis before each pass
// Returns true while it is flying runs, false to leave the bomber to ordinary fire.
const AXIS_NEAR = [];
/**
 * The run heading over aim (and the stick's shift along it): along the long axis of the hostile ground forces and
 * structures within STICK.axisReach (when they lie in a line: the axis's variance over 2.2x the cross one), else a lone
 * moving unit's track, else the bomber's bearing to it. Of the two ends of an axis, the one nearer the bomber's bearing.
 * {h, shift}: shift moves the stick's centre along h onto the cluster's middle (at most 1). Deterministic, one query.
 */
export function runHeading(game, u, aim) {
  const bearing = Math.atan2(dxBetween(u.x, aim.x), aim.z - u.z);
  let n = 0, sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0;
  for (const v of game.targets.query(aim.x, aim.z, STICK.axisReach, AXIS_NEAR)) {
    if (!(v.hp > 0) || !game.hostile(u.owner, v.owner) || v.isUnit && ACTION_UNITS[v.type]?.air) continue;
    const dx = dxBetween(aim.x, v.x), dz = v.z - aim.z;
    n++; sx += dx; sz += dz; sxx += dx * dx; szz += dz * dz; sxz += dx * dz;
  }
  let h = null, mx = 0, mz = 0;
  if (n >= 2) {
    mx = sx / n; mz = sz / n;
    const cxx = sxx / n - mx * mx, czz = szz / n - mz * mz, cxz = sxz / n - mx * mz;
    const half = (cxx + czz) / 2, disc = Math.sqrt(Math.max(0, half * half - (cxx * czz - cxz * cxz)));
    const major = half + disc, minor = half - disc;
    if (major > .03 && major > 2.2 * Math.max(minor, .004)) {
      const phi = .5 * Math.atan2(2 * cxz, cxx - czz);   // the axis direction (cos phi, sin phi) in (x, z)
      h = Math.atan2(Math.cos(phi), Math.sin(phi));
    }
  }
  if (h == null && aim.isUnit && Math.hypot(aim.vx || 0, aim.vz || 0) > .15) h = Math.atan2(aim.vx, aim.vz);   // along its road
  if (h == null) return { h: bearing, shift: 0 };
  if (Math.abs(angleDelta(bearing, h)) > Math.PI / 2) h = norm(h + Math.PI);
  return { h, shift: n >= 2 ? clamp(mx * Math.sin(h) + mz * Math.cos(h), -1, 1) : 0 };
}

function bomberRuns(game, u) {
  const o = u.airOrder, civ = game.civs[u.owner];
  let explicit = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
  if (u.attack && !(explicit?.hp > 0)) { u.attack = null; explicit = null; }
  const aim = explicit && game.sees(civ, explicit) ? explicit : o?.kind === 'strike' && o.point ? o.point : null;
  let run = u.run;
  if (!aim) {
    // the target is gone: a stick already falling is finished, otherwise the runs are over
    if (!run || run.phase !== 'run' || !run.drop) { u.run = null; if (u.target && !explicit) u.target = 0; return false; }
  }
  const id = aim?.id || 0;
  if (aim && !run && (u.airRuns || 0) >= AIR_RUNS.bomber) {
    // bomb bay empty (a cancelled order left it so): land to rearm first, then come back to this
    const resume = resumeOf(game, u);
    u.attack = null; u.target = 0;
    returnToBase(game, u, resume);
    return true;
  }
  if (aim && (!run || run.t !== id && run.phase !== 'run')) {
    const dx = dxBetween(u.x, aim.x), dz = aim.z - u.z, d = Math.hypot(dx, dz);
    const keep = o && o.h != null && (o.kind === 'strike' || o.target === id);
    const line = keep ? { h: o.h, shift: o.shift || 0 } : d > .5 ? runHeading(game, u, aim) : { h: u.yaw, shift: 0 };
    if (o && (o.kind === 'strike' || o.kind === 'attack')) { o.h = line.h; o.shift = line.shift; }
    run = u.run = { t: id, tx: aim.x, tz: aim.z, h: line.h, phase: 'circuit', fired: 0, since: game.time, burst: null, passes: 0, drop: 0, shift: line.shift };
    // coming in from afar already pointing along the line: the first run is the approach itself
    if (d > FLIGHT.bomber.runIn + 1.5 && Math.abs(angleDelta(u.yaw, line.h)) < .35 && Math.abs(runFrame(u, run).ct) < .6) run.phase = 'run';
  }
  // between passes the aim follows the target (shifted along the line onto the cluster's middle); the heading does not
  if (run.phase !== 'run' && aim) { run.tx = wrapX(aim.x + Math.sin(run.h) * (run.shift || 0)); run.tz = aim.z + Math.cos(run.h) * (run.shift || 0); }
  const { s, ct } = runFrame(u, run);
  if (run.phase === 'run') {
    if (id) u.target = id;
    const lead = releaseLead(u), sh = Math.sin(run.h), ch = Math.cos(run.h);
    while (run.drop < BOMB_MARKS.length && s >= BOMB_MARKS[run.drop] - lead) {
      const m = BOMB_MARKS[run.drop++];
      // on the bomber's own track (ct across the line), at the mark
      if (Math.abs(ct) < 1.1) { game.bombard(u, { x: wrapX(run.tx + sh * m + ch * ct), z: run.tz + ch * m - sh * ct }, STICK.share, STICK.radius); run.fired = 1; }
    }
    if (s > BOMB_MARKS[BOMB_MARKS.length - 1] + .35 || Math.abs(ct) > 2.2 || game.time - run.since > 20) {
      // the pass is over: count it, then rearm, finish a Strike, or come round on the racetrack
      if (run.fired) u.airRuns = (u.airRuns || 0) + 1;
      Object.assign(run, { phase: 'circuit', since: game.time, drop: 0, passes: run.passes + 1, fired: 0 });
      const once = o?.kind === 'strike';
      if (once || (u.airRuns || 0) >= AIR_RUNS.bomber) {
        const resume = once ? null : resumeOf(game, u);
        u.run = null; u.attack = null; u.target = 0;
        if (once) u.airOrder = null;
        returnToBase(game, u, resume);
      } else if (aim?.isUnit || explicit) {
        // the next pass: re-read the target's long axis (a column turns); the circuit comes round onto the new line
        const line = runHeading(game, u, aim);
        if (Math.abs(angleDelta(line.h, run.h)) > .35) { run.h = line.h; run.shift = line.shift; if (o?.kind === 'attack') { o.h = line.h; o.shift = line.shift; } }
      }
    }
    return true;
  }
  // on the racetrack: start the run once lined up on the line short of the aim point (before the first bomb's release)
  const first = BOMB_MARKS[0] - releaseLead(u);
  if (s < Math.min(-FLIGHT.bomber.runIn, first - .8) && s > -(LINEUP + 1.5) && Math.abs(ct) < .5 && Math.abs(angleDelta(u.yaw, run.h)) < .3)
    Object.assign(run, { phase: 'run', since: game.time, drop: 0, fired: 0 });
  return true;
}

// Combat side of fixed-wing attack runs; called every tick. Returns true when it has handled the
// aircraft (the Warthog always: its cannon only fires on runs), false to fall back to ordinary fire.
export function attackRuns(game, u, def, hooks, stopUnit) {
  if (!isFixedWing(u.type)) return false;
  if (def.dogfight) return dogfightStep(game, u, def, hooks);   // 2026-12-19 the fighter jet: missiles, no runs
  const strafe = !!def.strafe;
  if (u.run?.burst) burstStep(game, u, def, u.run, hooks.damage);
  if (u.grounded || u.fuel <= 0 || u.airOrder?.kind === 'return') { u.run = null; return strafe; }
  if (!strafe) return bomberRuns(game, u);
  const civ = game.civs[u.owner], near = [];
  let explicit = u.attack ? game.units.get(u.attack) || game.buildings.get(u.attack) : null;
  if (u.attack && !(explicit?.hp > 0)) {
    u.attack = null; explicit = null;
    if (u.run) u.anchor = { x: u.run.tx, z: u.run.tz };
    settle(game, u, stopUnit);
  }
  const ground = (v) => v?.hp > 0 && (!v.isUnit || !ACTION_UNITS[v.type].air) && game.sees(civ, v);
  let target = ground(explicit) ? explicit : null;
  if (!target && u.run && !explicit) {
    const t = game.units.get(u.run.t) || game.buildings.get(u.run.t);
    const order = u.airOrder?.point && u.airOrder.kind !== 'return' ? u.airOrder.point : u.anchor || t;
    if (ground(t) && game.hostile(u.owner, t.owner) && distance(t, order || t) < 6.5) target = t;
  }
  // looking for a new target is staggered (every third tick per aircraft): a spatial query, not every tick
  const scan = strafe && !explicit && u.mode !== 'move' && (game.tickN + u.id) % 3 === 0;
  if (!target && scan) target = acquireGround(game, u, civ, near);
  if (!target) {
    if (u.run) {
      if (!u.goal && !u.airOrder?.point) u.anchor = { x: u.run.tx, z: u.run.tz };
      if (u.run.burst) u.run.phase = 'extend'; else u.run = null;
    }
    // a gun run with nothing left in the area becomes a patrol over it; a one-pass Strike (R14) goes home instead
    // (only decided on a tick that searched, and once over the area: it used to flip on the first tick)
    const o = u.airOrder;
    if (strafe && scan && (o?.kind === 'gun_run' || o?.kind === 'strike') && !u.run && distance(u, o.point) < 2.6) {
      if (o.once) returnToBase(game, u);
      else u.airOrder = { kind: 'patrol', point: o.point, phase: 0 };
    }
    if (strafe) u.target = 0;
    return strafe || !!explicit;
  }
  // R35 (user: "the fire currently changes direction during the run"): once the aircraft is on its attack line the line
  // is locked: neither a moving target nor a new one re-aims it until the pass is over (aim point and heading fixed)
  if (!u.run || u.run.t !== target.id && u.run.phase !== 'run' && !u.run.burst) startRun(game, u, target);
  const run = u.run;
  if (run.phase !== 'run') { run.tx = target.x; run.tz = target.z; }
  u.target = target.id;
  const { s, ct } = runFrame(u, run);
  if (run.phase === 'run') {
    const aligned = Math.abs(angleDelta(u.yaw, run.h));
    if (strafe) {
      if (!run.fired && s >= -GUN_OPEN && s <= -GUN_CLOSE && Math.abs(ct) < .4 && aligned < .4) startBurst(game, u, run, target, ct);
    } else if (!run.fired && s >= -.7 && s <= .25 && Math.abs(ct) < .7) {
      hooks.fire(game, u, def, target);
      run.fired = 1;
    }
    if (s > .45) Object.assign(run, { phase: 'extend', since: game.time });
    else if (game.time - run.since > 20) reposition(game, u, run);
  } else if (!run.burst && (u.airOrder?.done || (u.airRuns || 0) >= (AIR_RUNS[u.type] || Infinity))) {
    // R14: once the burst is over, a one-pass Strike goes home; out of passes (AIR_RUNS), it lands to rearm and comes back
    const resume = u.airOrder?.once ? null : resumeOf(game, u);
    u.run = null; u.attack = null; u.target = 0;
    returnToBase(game, u, resume);
  } else if (run.phase === 'extend') {
    if (s > EXTEND || game.time - run.since > 5.5) reposition(game, u, run);
  } else if (run.entry) {
    // airflight: flying out to the entry point (the target may have moved: it is re-read each tick, the point is not)
    // (done once there, or once as far out from the target as the point is: from there the turn back still leaves the run-in)
    if (Math.hypot(dxBetween(u.x, run.ex), run.ez - u.z) < 1.3 || Math.hypot(dxBetween(u.x, run.tx), run.tz - u.z) > FLIGHT[u.type].runIn + 2.2
      || game.time - run.since > 9) Object.assign(run, { entry: 0, since: game.time });
  } else {
    // rolled out with the nose on the target: lay the attack line from here; too close for a run-in, extend again first
    const tdx = dxBetween(u.x, run.tx), tdz = run.tz - u.z, toward = Math.atan2(tdx, tdz), d = Math.hypot(tdx, tdz);
    if (Math.abs(angleDelta(u.yaw, toward)) < .25 && Math.abs(u.turnRate || 0) < .6) {
      if (d > (u.type === 'fighter' ? GUN_OPEN + 1.8 : FLIGHT[u.type].runIn + .4)) Object.assign(run, { phase: 'run', h: toward, since: game.time, fired: 0 });   // airflight: lined up and level, the Warthog needs only its gun range and a second
      else Object.assign(run, { phase: 'extend', h: u.yaw, since: game.time });
    } else if (game.time - run.since > 16) reposition(game, u, run);
  }
  return true;
}
