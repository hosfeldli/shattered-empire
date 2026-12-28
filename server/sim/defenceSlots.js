// Defence slots (fb/turrets, 2026-12-26; user: "Remove the sandbag defenses. Have a better way to upgrade defenses like
// turrets where there's clear blue outlines with a defense symbol on the ground of where to build").
//
// Every base has DEFENCE_SLOTS fixed turret positions just outside its wall ring: two beside the gates (slots 5 and 6,
// the City perimeter purchase builds their turrets) and four round the ring's corners (slots 1-4, a Tier II base). The
// four sandbag positions that used to stand on slots 1-4 are gone (persist.retireBuildings refunds an older save's).
//  - Where: worked out once per headquarters (site.defSlots = { hq, p: [[x, z, yaw] | null] x 6 }, saved with the site)
//    when it is operational and its own streets are laid (productionStep), or on the first command or AI pass that needs
//    them, from the headquarters' heading, the wall radius and the roads then (a slot keeps off the carriageway and the
//    building plots: it stands outside the wall ring). A slot whose piece already stands (an older save) is that piece's
//    spot. Deterministic: ordered scans of fixed candidate bearings and radii, no randomness.
//  - Gate slots: slots 5 and 6 take the bearing of the nearest road crossing the ring (a wall gate) within GATE_PULL,
//    swung GATE_FLANK to the side of their own bearing, so the gate turrets flank a gate; with no road near, their bearing.
//  - Building: command perimeterTurret { site, slot } (or { id } of an older client: refused with the reason). The
//    server checks the slot (slotBlock: own operational headquarters, slot empty, base tier, no road, room, no hostile
//    troops) and pays PERIMETER_POST. The turret then chooses its path (actionUnitUpgrades.perimeterUpgrade).
//  - The owner's client gets its empty slots in the site record (siteWire 'dslots': slot, x, z, yaw, state) and draws
//    each as a blue outline with a turret symbol (CityRenderer.DefenceSlots.cs); a click opens the perimeter wheel on it.
import { ACTION_BUILDINGS, PERIMETER_POST, TIERS } from './actionDefinitions.js';
import { LIGHT_GROUND, distance, dxBetween, tileAt, wrapX } from './actionNavigation.js';
import { wallRadius } from './cityWalls.js';
import { allyBuilder } from './allyBuild.js';   // fb/allybuild

export const DEFENCE_SLOTS = 6;
export const GATE_SLOTS = [5, 6];             // the City perimeter purchase's turrets
const GATE_PULL = .75, GATE_FLANK = .34;      // radians: how far a gate slot looks for a gate, how far beside it it stands
const OFFSETS = [0, .14, -.14, .28, -.28, .42, -.42, .56, -.56, .7, -.7];
const SLOT_CLEAR = .55;                       // slots keep this far apart
const SAMPLES = 90;

/** A slot's own bearing from the headquarters (the old perimeter positions' bearings: slots 1-4 the corners, 5-6 between). */
export function slotBearing(hq, slot) {
  return (hq.yaw || 0) + Math.PI / 8 + (slot <= 4 ? (slot - 1) * Math.PI / 2 : Math.PI / 4 + (slot - 5) * Math.PI);
}

/** The base tier a slot needs: the gate slots any base, the others PERIMETER_POST.tier. */
export const slotTier = (slot) => GATE_SLOTS.includes(slot) ? 1 : PERIMETER_POST.tier;

/** The piece standing on a slot of a base (its owner's, or fb/allybuild a teammate's who built it there), or null. */
export function slotPiece(game, site, slot) {
  for (const b of game.buildings.values()) if (b.site === site.id && b.perimeterSlot === slot && (b.owner === site.owner || site.owner >= 0 && game.allied(b.owner, site.owner))) return b;
  return null;
}

/** Bearings where a road's centre line crosses the ring of radius R round the site (the wall's gates). */
function gateBearings(game, site, R) {
  const out = [], nav = game.nav;
  let run = -1;
  const hit = new Uint8Array(SAMPLES);
  for (let k = 0; k < SAMPLES; k++) {
    const a = k * Math.PI * 2 / SAMPLES, x = wrapX(site.x + Math.sin(a) * R), z = site.z + Math.cos(a) * R, t = tileAt(x, z);
    if (t < 0 || !game.world.road[t]) continue;
    const c = nav.laneCentre(t, x, z);
    if (c && Math.hypot(dxBetween(x, c.x), c.z - z) < .3) hit[k] = 1;
  }
  // the middle of each run of road samples (a run may wrap past sample 0)
  let start = 0; while (start < SAMPLES && hit[start]) start++;
  if (start === SAMPLES) return out;
  for (let i = 1; i <= SAMPLES; i++) {
    const k = (start + i) % SAMPLES;
    if (hit[k] && run < 0) run = i;
    if (!hit[k] && run >= 0) { out.push(((start + (run + i - 1) / 2) % SAMPLES) * Math.PI * 2 / SAMPLES); run = -1; }
  }
  return out;
}

const angDiff = (a, b) => { let d = (a - b) % (Math.PI * 2); if (d > Math.PI) d -= Math.PI * 2; if (d < -Math.PI) d += Math.PI * 2; return d; };

/** Work out a base's six slots (null where no spot fits). onRoad: actionBases.onRoad (passed in: no import cycle at load). */
export function computeSlots(game, site, hq, onRoad) {
  const R = wallRadius(site), r = ACTION_BUILDINGS.city_turret.radius, gates = gateBearings(game, site, R);
  const out = [];
  const ok = (x, z) => tileAt(x, z) >= 0 && !onRoad(game, x, z, r + .05) && game.nav.canStand(x, z, { ...LIGHT_GROUND, radius: .2 }) &&
    out.every((q) => !q || distance({ x: q[0], z: q[1] }, { x, z }) >= SLOT_CLEAR);
  for (let slot = 1; slot <= DEFENCE_SLOTS; slot++) {
    const piece = slotPiece(game, site, slot);
    if (piece) { out.push([round(piece.x), round(piece.z), round(piece.yaw || 0)]); continue; }
    let a0 = slotBearing(hq, slot);
    if (GATE_SLOTS.includes(slot)) {
      let best = null;
      for (const g of gates) { const d = angDiff(a0, g); if (Math.abs(d) <= GATE_PULL && (!best || Math.abs(d) < Math.abs(best.d))) best = { g, d }; }
      if (best) a0 = best.g + (best.d >= 0 ? GATE_FLANK : -GATE_FLANK);
    }
    let point = null;
    for (const off of OFFSETS) {
      for (const radius of [R + .55, R + .85, R + 1.15]) {
        const a = a0 + off, x = wrapX(site.x + Math.sin(a) * radius), z = site.z + Math.cos(a) * radius;
        if (ok(x, z)) { point = [round(x), round(z), round(a)]; break; }
      }
      if (point) break;
    }
    out.push(point);
  }
  return out;
}

const round = (v) => Math.round(v * 1000) / 1000;

/**
 * A base's slots (site.defSlots.p), worked out for its current headquarters when missing. Null without an operational
 * headquarters. Only called from the simulation (productionStep, commands, the AI), never from a snapshot.
 */
export function defenceSlots(game, site, hq, onRoad) {
  if (!site?.slots || !hq?.done) return null;
  if (site.defSlots?.hq !== hq.id) site.defSlots = { hq: hq.id, p: computeSlots(game, site, hq, onRoad) };
  return site.defSlots.p;
}

/** Why a turret cannot go up on slot `slot` of `site` now (null: it can). Shared by the command, the AI and the tests. */
export function slotBlock(game, civ, site, slot, hq, onRoad) {
  // fb/allybuild: a teammate's base too (the turret is the builder's; an AI keeps to its own bases)
  if (!site?.slots || site.owner !== civ.id && !allyBuilder(game, civ, site.owner)) return { error: 'Select a defence slot at one of your bases (or a teammate\'s).' };
  if (!hq?.done) return { error: 'This base has no operational headquarters.', code: 'hq' };
  if (!Number.isInteger(slot) || slot < 1 || slot > DEFENCE_SLOTS) return { error: 'There is no such defence slot.', code: 'slot' };
  const piece = slotPiece(game, site, slot);
  if (piece) return { error: piece.done ? 'A turret already stands on this slot.' : 'A turret is already going up on this slot.', code: 'taken' };
  if ((site.tier || 1) < slotTier(slot)) return { error: `This defence slot takes a turret at a Tier ${TIERS[slotTier(slot) - 1].label} base.`, code: 'tier' };
  const p = defenceSlots(game, site, hq, onRoad)?.[slot - 1];
  if (!p) return { error: 'No room for a turret on this slot.', code: 'room' };
  const r = ACTION_BUILDINGS.city_turret.radius;
  if (onRoad(game, p[0], p[1], r)) return { error: 'A road now runs over this slot.', code: 'room' };
  if (!game.nav.canStand(p[0], p[1], { ...LIGHT_GROUND, radius: r })) return { error: 'Something stands on this slot: clear it first.', code: 'room' };
  if (game.hasEnemyAt({ x: p[0], z: p[1], radius: .7 }, civ.id)) return { error: 'Hostile troops stand on this slot.', code: 'contested' };
  return null;
}

/**
 * The owner's empty slots for the site record: [slot, x, z, yaw, state] flattened (state 0 ready, 1 needs a higher base
 * tier, 2 on a road). `occupied`: bitmask of the slots holding a piece (bit slot). Undefined when there is none to show.
 */
export function slotWire(game, site, occupied, onRoad) {
  const p = site.defSlots?.p;
  if (!p || site.defSlots.hq !== site.hq) return undefined;
  const out = [];
  for (let i = 0; i < p.length; i++) {
    const q = p[i], slot = i + 1;
    if (!q || occupied & (1 << slot)) continue;
    const state = (site.tier || 1) < slotTier(slot) ? 1 : onRoad(game, q[0], q[1], ACTION_BUILDINGS.city_turret.radius) ? 2 : 0;
    out.push(slot, q[0], q[1], q[2], state);
  }
  return out.length ? out : undefined;
}
