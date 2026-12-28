import { ENEMY_NAME } from './modeNames.js';   // baseui 2026-12-28b: the mode's player-facing names
// Base menu rework (2026-11-20, docs/gameplay-overhaul/BASE_MENU_REWORK.md): the data tables of the per-building
// upgrades. No imports (actionDefinitions re-exports them and sends them to clients). Every upgrade is a mechanic with a
// visual (`kit`: the equipment bit drawn by the client, unit record extra[7]; bits 24-25 the kit's look, 3 (full) once
// the upgrade is bought, fb/upgrade1; bits 2-3 the squad's flame troopers, R47).

const r5 = (v) => Math.round(v / 5) * 5;
export const KIT = { reactive: 2, grenades: 32, rockets: 64, armour: 128, smoke: 512, camo: 1024, mast: 2048, exhaust: 4096,
  tools: 8192, ammo: 16384, flares: 32768, pods: 65536, hardpoints: 262144,   // 131072 (the engineers' car) retired 2026-12-19
  // R49 (2026-12-18): flame tanks (rifle squad, the men in bits 2-3), optics/scopes, slat or spaced armour, missile rails, entrenching tools
  flame: 524288, optics: 1048576, slat: 2097152, atgm: 4194304, dig: 8388608 };
export const KIT_TIER_SHIFT = 24, KIT_FLAME_SHIFT = 2;   // flame troopers in bits 2-3 (free low bits: the record stays 4 varint bytes)
const AT_WEAPONS = ['cannon', 'atgun', 'missile', 'rockets', 'drone_strike', 'warhead', 'gau8'];
const AA_WEAPONS = ['flak', 'airburst', 'aam', 'autocannon'];

// Upgrade simplification (fb/upgrade1, 2026-12-28; the user: "Change the upgrade system so that each unit only has 1 upgrade
// that has a single level"; was R49 2026-12-18: four lines of three levels per unit). Every unit has ONE upgrade with ONE
// level, bought per building (b.ug[unit] = 1; the engineers' at their base's headquarters). Each gives the unit a new
// behaviour or ability (or changes what it counters) that shows on the battlefield, at about the strength of the old
// line at level III. `desc`: the player-facing text, one short line. Mechanic keys (merged into the
// unit's u.mods by actionUnitUpgrades.upgradeMods; the hooks are generic, docs/balance/UPGRADES.md):
//   range / vision (+hexes), detect (hidden-unit detection radius), rof (reload x), hp (max health x), extra (+projectiles
//   per attack), blast (blast radius x), suppOut (suppression inflicted x), tandem (defeats reactive armour), build
//   (engineers); res { small, at, rocket, blast, air, flame }: incoming damage x by weapon class; vs { inf, armour, bldg,
//   air, drone }: outgoing damage x by target class; secondaries: flame { men, reach, burn } (flame troopers in the squad),
//   grenade { damage, cooldown, radius, reach, n, cover }, charge { damage, cooldown, reach, armour }, atgm { damage,
//   cooldown, range }, rocket { damage, cooldown, range } (aircraft), coax { atk, range, cooldown }, racks (missiles a
//   sortie), bay { drones, relaunch } (repair drones), sam { damage, cooldown, range }, pierce (railgun share), shell
//   (a blast for a gun without one), minRange (dead zone x); passives: reactive { cut, cooldown }, flares { cooldown },
//   camo { delay, ambush }, dig { delay, small, blast, supp }, smoke { cooldown, seconds, wide, at }; fb/upgrade1:
//   smokeShell { cooldown, seconds, wide } and star { cooldown, seconds, radius } (shells that burst over the target:
//   actionUnitUpgrades.shellBurst), aps { cooldown } (shoots down a rocket or missile), napalm { dps, seconds, ground } and
//   cluster { n, damage, radius, spread } (on the bombs: actionUnitUpgrades.bombAfter).
// `kit`: the equipment bit the client draws (0: nothing visible); `w`: price weight (default 1).
const upgrade = (key, name, kit, desc, mech, w = 1) => ({ key, name, kit, desc, mech, w });
export const UNIT_UPGRADES = {
  // fb/upgrade1 (2026-12-28, the user: "Pick unique and visually apparent upgrades that can change gameplay and are useful"):
  // each upgrade gives the unit a new behaviour or ability, or changes what it counters, and shows on the battlefield (its
  // kit on the model, or its own effect). The reasoning per unit: docs/feedback/2026-12-28b/progress/upgrade1.md.
  // ---- Barracks ----
  // R47 / flame2: the flame troopers carry a rifle too and fire the flamer as an extra weapon when a target is close
  rifle_squad: upgrade('flame', 'Flamethrowers', KIT.flame, 'Three men carry flamethrowers: a short flame cone that sets the ground alight. ' + ENEMY_NAME + ' will not cross it.',
    { flame: { men: 3, reach: 2.4, burn: 9 } }, 1.2),
  anti_armor: upgrade('camo', 'Ghillie Ambush', KIT.camo, 'Hidden after 4 s still and silent; the first volley from hiding hits 50% harder.', { camo: { delay: 4, ambush: 1.5 } }),
  mortar_team: upgrade('smoke', 'Smoke Rounds', KIT.ammo, 'Every 20 s a smoke round: a 12 s screen over the target. Enemies in it are blind and cannot shoot out.',
    { smokeShell: { cooldown: 20, seconds: 12, wide: 1 } }),
  special_forces: upgrade('charges', 'Demolition Charges', KIT.grenades, 'A satchel charge every 12 s at a structure or vehicle within 1.3 (110 damage).',
    { charge: { damage: 110, cooldown: 12, reach: 1.3, armour: 1 } }),
  // ---- Vehicle Works ----
  armored_car: upgrade('smoke', 'Smoke Dischargers', KIT.smoke, 'Below 80% health it fires a smoke screen round itself (every 25 s) and slips away unseen.',
    { smoke: { cooldown: 25, seconds: 10, wide: 1, at: .8 } }),
  mech_infantry: upgrade('ports', 'Firing Ports', 0, 'The squad inside fights from the carrier: a machine gun at infantry within 2.2 and a grenade every 8 s.',
    { coax: { atk: 9, range: 2.2, cooldown: 1.1 }, grenade: { damage: 16, cooldown: 8, radius: .5, reach: 2.2, n: 1, cover: 1 } }),
  exo_infantry: upgrade('aps', 'Active Protection', KIT.optics, 'Shoots down the next rocket, missile or anti-tank shell fired at it, every 10 s.', { aps: { cooldown: 10 } }),
  tank: upgrade('reactive', 'Reactive Armour', KIT.reactive, 'Explosive tiles blow off the next anti-armour hit and cut it by 70%; a fresh tile every 8 s.', { reactive: { cut: .7, cooldown: 8 } }),
  // ---- Heavy Weapons ----
  field_gun: upgrade('shell', 'HE Shells', 0, 'Every round bursts: the anti-tank gun now hits squads and crews round its target too.', { shell: .5, vs: { inf: 1.6 } }),
  sp_artillery: upgrade('star', 'Star Shells', 0, 'Every 20 s a star shell over its target lights 3 hexes for 12 s: your side sees all there, hidden units too.',
    { star: { cooldown: 20, seconds: 12, radius: 3 } }),
  // aircombat (2026-12-28): radar-guided (aircraft answer it with chaff); 36 damage every 9 s (was 40 every 8 s)
  air_defense: upgrade('sam', 'SAM Launcher', KIT.atgm, 'A long-range radar-guided missile at aircraft out to 7, past its short-range missiles, every 9 s (36 damage).', { sam: { damage: 36, cooldown: 9, range: 7 } }),
  // repairDrones.js: the team's drones aloft and their relaunch time
  repair_drone_team: upgrade('bay', 'Drone Bay', KIT.pods, 'Three repair drones aloft instead of one; a lost drone relaunches after 15 s (was 25).', { bay: { drones: 3, relaunch: 15 } }),
  // ---- Airfield ----
  helicopter: upgrade('atgm', 'Anti-tank Missiles', KIT.atgm, 'Fires an anti-tank missile beside its rockets: 85 damage within 4.2, every 8 s.', { atgm: { damage: 85, cooldown: 8, range: 4.2 } }),
  fighter: upgrade('rockets', 'Hardpoint Rockets', KIT.hardpoints, 'Fires a rocket at armour on its gun runs: 70 damage within 2.4, every 8 s.', { rocket: { damage: 70, cooldown: 8, range: 2.4 } }),
  // aircombat (2026-12-28): every aircraft carries a basic dispenser (countermeasures.js: 3 salvos, 50% fooled); Flares make it strong
  jet_fighter: upgrade('flares', 'Flares', KIT.flares, 'Heavy flare and chaff dispensers: 8 decoy salvos a sortie (was 3), one every 2.5 s, fooling 85% of missiles (was 50%).',
    { flares: { cooldown: 2.5, charges: 8, spoof: .85 } }),
  bomber: upgrade('napalm', 'Incendiary Bombs', 0, 'Its bombs set the infantry they catch alight and leave the ground burning.', { napalm: { dps: 4, seconds: 6, ground: 10 } }),
  // ---- Advanced Lab ----
  oneway_drone: upgrade('cluster', 'Cluster Warhead', KIT.ammo, 'Bursts into four bomblets round its target: deadly to squads and crews.', { cluster: { n: 4, damage: 22, radius: .45, spread: .7 } }),
  recon_drone: upgrade('thermal', 'Thermal Camera', KIT.mast, 'Detects hidden units within 6 and sees 1.5 further.', { detect: 6, vision: 1.5 }),
  autonomous_tank: upgrade('pierce', 'Over-penetration', 0, 'Each railgun slug goes on through and hits the next enemy behind its target for 60%.', { pierce: .6 }),
  missile_battery: upgrade('guidance', 'Close-in Guidance', KIT.pods, 'Two guided tubes: it fires at targets right up close (no dead zone), one more missile a salvo.',
    { minRange: .01, extra: 1 }),
  // ---- Headquarters ----
  militia: upgrade('dig', 'Foxholes', KIT.dig, 'Hold still 4 s and they dig in: half damage from bullets, 40% less from blasts, hard to pin.',
    { dig: { delay: 4, small: .5, blast: .6, supp: .6 } }),
  scout_buggy: upgrade('recoilless', 'Recoilless Rifle', KIT.atgm, 'An anti-tank round every 8 s within 3.2 (50 damage): the scout can now kill light armour.',
    { atgm: { damage: 50, cooldown: 8, range: 3.2 } }),
  technical: upgrade('grenades', 'Grenade Launcher', KIT.grenades, 'Three grenades every 6 s at infantry within 2.4, into trenches and bunkers too.',
    { grenade: { damage: 20, cooldown: 6, radius: .6, reach: 2.4, n: 3, cover: 1 } }),
  // the base's automatic engineers: bought at its headquarters, it applies to that base's engineers
  engineer: upgrade('tools', 'Power Tools', KIT.tools, 'Engineers build, dig trenches and repair twice as fast.', { build: 2 }, 1.6),
};
// Price: the unit's own cost x 1.25 x the weight (at least 40 materials); time by the unit's tier.
export const UPGRADE_TIME = [30, 40, 50];
/** Price of a unit's upgrade, from the unit's own cost and the upgrade's weight. */
export function unitUpgradeCost(unitCost, weight = 1) {
  const f = 1.25 * weight, out = { materials: Math.max(40, r5((unitCost.materials || 0) * f)) };
  if (unitCost.energy) out.energy = r5(unitCost.energy * f);
  return out;
}
export const MECH = { AT_WEAPONS, AA_WEAPONS };

// Engineers (per base): their upgrade is UNIT_UPGRADES.engineer, bought at the base's headquarters. Kept empty for importers.
export const ENGINEER_UPGRADES = [];
export const ENGINEERS_BY_TIER = [3, 5, 8];

// Perimeter turret paths (the two city_turret positions). Level 1 chooses the path; 2 and 3 deepen it.
export const PERIMETER_PATHS = {
  aa: { name: 'Anti-air', weapon: 'flak', attack: 15, range: 4.2, vision: 7,
    levels: ['Missile launcher: small, fast guided missiles at aircraft', 'City air umbrella: the headquarters launches AA missiles too', 'Search radar: detects hidden units and aircraft (5 hexes)'] },
  // 2026-11-20: the base perimeter turret now reaches 3.4 (was 2.6) with vision 7; the paths keep their margin over it
  // fb/turrets (2026-12-26, user: "The anti-infantry upgrades should give it a flamethrower"): the anti-infantry path is
  // the flamethrower turret. Its coaxial MG (attack 13, range 3.6: a little under the old twin MG's 16 / 3.8) holds the
  // ground out to range; inside `flame[level - 1].reach` the flame projector fires its own burst every `cooldown` s
  // (actionUnitUpgrades.turretFlame): `damage` on the target ('flamer': x.2 against vehicles, beats trenches) and .6 of it
  // on up to six others in the cone (flames.flameCone), and infantry it hits burns for `burn.s` s at `burn.dps` (flames.
  // setAlight; vehicles do not burn). From level 2 the napalm leaves the ground burning `scorch` s. Replaces the twin MG
  // (level 1) and the grenade launcher (level 2); the level 3 searchlight stays.
  ai: { name: 'Flamethrower', weapon: 'mg', attack: 13, range: 3.6, vision: 7,
    levels: ['Flame projector: a flame cone (reach 2.3) that sets infantry alight, with a coaxial machine gun', 'Napalm tanks: a hotter, longer flame (reach 2.7) that leaves the ground burning', 'Searchlight: detects hidden units (4 hexes), +0.6 machine-gun range'],
    flame: [{ reach: 2.3, damage: 14, cooldown: 2.2, burn: { dps: 3, s: 4 }, scorch: 0 },
      { reach: 2.7, damage: 18, cooldown: 2, burn: { dps: 4, s: 5 }, scorch: 7 },
      { reach: 2.7, damage: 18, cooldown: 2, burn: { dps: 4, s: 5 }, scorch: 7 }] },
  av: { name: 'Anti-vehicle', weapon: 'cannon', attack: 24, range: 4.0, vision: 7,
    levels: ['Anti-tank cannon', 'Sabot rounds: defeat reactive armour, pierce fortification', 'Guided missile launcher: an anti-armour missile (reach 4.4)'] },
};
// Each path's role and what it counters (the turret menu's choice cards; turret choice pass 2026-12-23).
Object.assign(PERIMETER_PATHS.aa, { role: 'Air defence', counters: 'Helicopters, gunships, jets and drones' });
Object.assign(PERIMETER_PATHS.ai, { role: 'Infantry killer', counters: 'Infantry squads, crews and dug-in trench lines (weak against armour)' });
Object.assign(PERIMETER_PATHS.av, { role: 'Tank killer', counters: 'Tanks, armoured cars and other vehicles' });
// What each level adds to a perimeter turret on any path, on top of the path's own line (actionBases.setLevel,
// actionUpgrades.structureDamage / structureRange: the 'defense' building levels).
export const PERIMETER_LEVEL_GAIN = { hp: .3, attack: .25, range: .35 };
// A turret on an empty defence slot (fb/turrets 2026-12-26: the blue outlines round a base, defenceSlots.js; slots 1-4
// once the base is Tier II, the gate slots 5-6 at any tier). It then chooses a path like the City perimeter's two gate
// turrets. Command perimeterTurret { site, slot } (actionBases.slotTurret). (Was: a sandbag position rebuilt as a turret.)
export const PERIMETER_POST = { tier: 2, cost: { materials: 110, energy: 30 }, time: 22 };
export const PERIMETER_COST = [{ materials: 140, energy: 60 }, { materials: 240, energy: 120 }, { materials: 360, energy: 200 }];
export const PERIMETER_TIME = [20, 28, 36];

// The headquarters' centre turret (provisional, BASE_MENU_REWORK.md §6).
export const CENTRE_TURRET = {
  name: 'Centre turret', provisional: true,
  levels: [
    { name: 'High-Explosive Shells', desc: 'Its shots burst, hitting infantry around the target.', cost: { materials: 160, energy: 60 }, time: 20 },
    { name: 'Airburst Fuze', desc: 'It engages aircraft.', cost: { materials: 280, energy: 130 }, time: 30 },
    { name: 'Heavy Gun', desc: 'Range +0.8 and x1.4 damage against vehicles.', cost: { materials: 420, energy: 220 }, time: 40 },
  ],
};

// (Outposts, the 'fort' structure, left the game: fb/nooutpost 2026-12-24.)

// Production building levels (the top wedge): veterancy for every unit trained there.
export const BUILDING_LEVEL = { price: [1, 1.6], time: [25, 35], rank: [0, 1, 2],
  desc: 'Instructors and an assembly line: training -15% time per level, and every unit trained here leaves with veterancy (rank 1 at level 2, rank 2 at level 3).' };

// City walls (fb/citywalls, 2026-12-23, user: "Have the walls around the cities be tied to building up the city perimeter
// and actually have it block hostiles"; rules in cityWalls.js). Level 1 comes with the City perimeter purchase (a barrier
// line; fb/citywalls2: every level is concrete); levels 2 and 3 are headquarters projects (command raiseWalls), each needing that base tier. `hp`: each wall and
// gate piece's health at that level. `ring`: the price of a whole level-1 ring inside the perimeter purchase; a breached
// piece is rebuilt (with the perimeter's rebuild) at ring x level x its share of the pieces.
export const WALLS = {
  levels: [
    { level: 1, name: 'Concrete Wall', hp: 700, desc: 'A cast concrete wall round the base, with gates on the roads and all round the ring.' },
    { level: 2, name: 'Reinforced Walls', hp: 1200, tier: 2, cost: { materials: 200, energy: 40 }, time: 30,
      desc: 'Taller, thicker concrete with towers at the joints and steel gates.' },
    { level: 3, name: 'Fortress Walls', hp: 1900, tier: 3, cost: { materials: 320, energy: 120 }, time: 40,
      desc: 'High concrete walls with a parapet, tall towers and gatehouses.' },
  ],
  ring: { materials: 120 },
  rules: 'Hostile ground units cannot cross the wall or pass its gates (your own and allied units use the gates). Direct fire cannot cross it either way, except your own side shooting out; artillery, mortars, missiles, grenades and aircraft still strike inside. Every piece can be destroyed: a breach lets anyone through.',
};
