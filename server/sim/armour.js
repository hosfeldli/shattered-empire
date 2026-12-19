// Vehicle armour and penetration tables (combat agent, 2026-12-12). Pure data + math, no game imports beyond the
// definitions, so tools (tools/balance-catalog.mjs) can load it. Used by vehicleBehaviour.armourFacing.
import { WEAPONS } from './weapons.js';
import { ACTION_UNITS } from './actionDefinitions.js';

// ---- Armour (thickness in the same units as WEAPONS[k].pen) ----
// front / side / rear / top. A round penetrates with probability p = clamp(.5 + (pen - armour) / spread); otherwise it
// bounces (armour result 1, a fraction of the damage). An MBT's glacis (15) stops its own gun (16) about a third of the
// time once angled (15 / cos 25° = 16.6), its sides (9) never; a light hull (armoured car 4) stops rifles and machine
// guns but nothing heavier; an IFV's front (8) shrugs off autocannon fire (8) when angled.
export const ARMOUR = {
  tank: { front: 15, side: 9, rear: 6, top: 5 },
  autonomous_tank: { front: 15, side: 10, rear: 6, top: 6 },   // glacis as an MBT's: its 700 HP carry it
  exo_infantry: { front: 8, side: 5, rear: 4, top: 3 },
  mech_infantry: { front: 7, side: 5, rear: 3, top: 3 },
  armored_car: { front: 4, side: 3, rear: 2, top: 2 },
  sp_artillery: { front: 6, side: 4, rear: 3, top: 2 },
  air_defense: { front: 4, side: 3, rear: 2, top: 2 },
  scout_buggy: { front: 1, side: 1, rear: 1, top: 1 },
  technical: { front: 2, side: 1, rear: 1, top: 1 },   // 2026-12-19: a soft-skin pickup (the engine block in front); rifles go through
  missile_battery: { front: 2, side: 2, rear: 1, top: 1 },
  supply_truck: { front: 1, side: 1, rear: 1, top: 1 },
  field_gun: { front: 4, side: 0, rear: 0, top: 0 },   // gun shield only
};
// the client reads each vehicle's armour from the unit definitions it receives (ui request): ACTION_UNITS[key].armour
for (const [key, armour] of Object.entries(ARMOUR)) if (ACTION_UNITS[key]) ACTION_UNITS[key].armour = armour;
export const FACING = {
  frontArc: 50 * Math.PI / 180, rearArc: 140 * Math.PI / 180,   // |angle| from the nose: front <= 50°, rear >= 140°
  obliquityCap: 1.5,                                           // effective frontal armour at most 1.5x (thickness / cos)
  mult: { front: .9, side: 1.15, rear: 1.45, top: 1.2 },       // damage share of a penetrating hit, by facing
  bounce: .35,        // damage share of a round that does not penetrate (spall, tracks, optics)
  spread: 6,          // pen margin over which penetration goes from 50% to certain
  hullDown: .65,      // extra share for direct fire into a hull-down vehicle's masked front
  hullDownArmour: 3,  // and only the turret front shows: it counts this much thicker than the glacis
};
// a halted turreted vehicle holds its hull this far off the threat (sidescraping its glacis); vehicleBehaviour.faceTarget
export const ANGLE = .44;
export const penChance = (pen, armour) => Math.max(0, Math.min(1, .5 + (pen - armour) / FACING.spread));

const KEYS = new Map(); for (const [k, d] of Object.entries(ACTION_UNITS)) KEYS.set(d, k);
const EXPECT = { mult: 1, p: 1 };
/** Expected damage share of `weapon` against vehicle definition `def` from `facing` (pure; for tools). */
export function armourVs(def, weapon, facing, indirect = false, cosO = Math.cos(ANGLE), hullDown = false) {
  const A = ARMOUR[KEYS.get(def)], pen = WEAPONS[weapon]?.pen;
  EXPECT.mult = 1; EXPECT.p = 1;
  if (!A || pen == null) return EXPECT;
  const face = indirect ? 'top' : facing;
  let armour = A[face];
  if (face === 'front') armour = armour / Math.max(cosO, 1 / FACING.obliquityCap) + (hullDown ? FACING.hullDownArmour : 0);
  const p = penChance(pen, armour);
  EXPECT.p = p;
  EXPECT.mult = (FACING.bounce + (FACING.mult[face] - FACING.bounce) * p) * (hullDown && face === 'front' ? FACING.hullDown : 1);
  return EXPECT;
}
