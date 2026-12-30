import { BUILDINGS, UNITS } from './constants.js';
import { BUILDING_WEAPON, UNIT_WEAPON } from './weapons.js';
import { HILL_PACE, MAX_GRADIENT, MAX_SLOPE_DEG } from './actionNavigation.js';
import { INFRASTRUCTURE } from './infrastructure.js';   // fb/infra: road qualities and bridge types (RULESET.infrastructure)
import { BUILDING_LEVEL, CENTRE_TURRET, ENGINEER_UPGRADES, ENGINEERS_BY_TIER, KIT, PERIMETER_COST, PERIMETER_LEVEL_GAIN, PERIMETER_PATHS, PERIMETER_POST, PERIMETER_TIME, UNIT_UPGRADES, UPGRADE_TIME,
  unitUpgradeCost, WALLS } from './baseMenuDefs.js';
export { WALLS } from './baseMenuDefs.js';   // fb/citywalls
export { BUILDING_LEVEL, CENTRE_TURRET, ENGINEER_UPGRADES, ENGINEERS_BY_TIER, KIT, PERIMETER_COST, PERIMETER_LEVEL_GAIN, PERIMETER_PATHS, PERIMETER_POST, PERIMETER_TIME, UNIT_UPGRADES } from './baseMenuDefs.js';   // the climb limits, for the client's hover card (RULESET.mobility)

const cost = (materials, energy = 0) => energy ? { materials, energy } : { materials };
const building = (key, name, tier, materials, energy, time, extra = {}) => ({
  name, glyph: BUILDINGS[key]?.glyph || '', cat: BUILDINGS[key]?.cat || 'military', tier, age: tier - 1, cost: cost(materials, energy), time,
  hp: BUILDINGS[key]?.hp || 380, radius: .45, ...extra,
});

export const ACTION_BUILDINGS = {
  // R19 (feedback 2026-12-18, user: "buff the electric production ... balance this out by making building new cities x2
  // expensive"): headquarters energy 12 -> 20 / min, the Energy Generator 65 -> 110 / min; a new city's price scales with
  // the cities already held (actionBases.settlementCost, CITY_PRICE_STEP)
  // 2026-12-30: radius .51 -> .68 with the larger headquarters (its yard wall, tools/blender/build_buildings.py HQ_SCALE)
  town: building('town', 'Headquarters', 1, 400, 120, 30, { hp: 1450, radius: .68, materials: 140 / 60, energy: 20 / 60, vision: 8, attack: 8, range: 2.6, desc: 'The city command center. Trains militia, scout buggies and technicals. Local upgrades unlock 3, 5, then 7 ring sites. Each base keeps its own automatic engineers (3 / 5 / 8 by tier).' }),
  // baseui (2026-12-28b): taper, each further processor (or generator) a player owns yields less (economyTaper.js)
  depot: building('depot', 'Materials Processor', 1, 150, 0, 15, { materials: 170 / 60, taper: { decay: .85, floor: .4 }, desc: 'Generates Materials. Competes for a headquarters ring site. Each further processor you own yields less.' }),
  power_plant: building('power_plant', 'Energy Generator', 1, 160, 30, 18, { energy: 110 / 60, taper: { decay: .85, floor: .4 }, desc: 'Generates Energy for technology and advanced forces. Each further generator you own yields less.' }),
  barracks: building('barracks', 'Barracks', 1, 170, 0, 17, { desc: 'Trains rifle squads, anti-armor squads, mortar teams and special forces.' }),
  motor_works: building('motor_works', 'Vehicle Works', 2, 300, 110, 30, { radius: .57, desc: 'Produces armored cars, infantry carriers, infantry fighting vehicles and main battle tanks.' }),
  heavy_weapons: building('heavy_assembly', 'Heavy Weapons Facility', 2, 310, 180, 32, { radius: .55, desc: 'Produces field guns, self-propelled artillery, mobile air defense and repair drone teams.' }),
  airfield: building('airfield', 'Airfield', 2, 360, 220, 38, { radius: .45, vision: 7, desc: 'Produces and services aircraft.' }),
  advanced_lab: building('advanced_lab', 'Advanced Systems Lab', 3, 450, 300, 42, { desc: 'Produces one-way drones, recon drones, autonomous tanks and missile batteries.' }),
  missile_silo: building('missile_silo', 'Strategic Missile Facility', 3, 680, 570, 60, { hp: 1250, radius: .5, needs: 'advanced_lab', desc: 'Produces limited strategic missiles in a headquarters ring site.' }),
  // fb/turrets (2026-12-26, user: "Remove the sandbag defenses"): the Sandbag Barricade has left the game with the sandbag
  // positions round the bases (those are empty defence slots now, defenceSlots.js); an older save's are refunded (REMOVED_BUILDINGS)
  // 2026-11-20 (user: "perimeter turrets need more range and line of sight"): range 2.6 -> 3.4 and vision 6 -> 7. At
  // 2.6 every rifle squad (2.79), armored car (2.79) and AT squad (3.25) outranged the base's own guns and shot them
  // from outside their reach; 3.4 outranges infantry and light vehicles, tanks (3.49) and artillery still outrange it
  // ("vulnerable to armor and artillery"). `tower`: a raised gun tower (eye .14 above its hex) that overlooks its own
  // base's facilities and defenses (actionCombat hitChance / nav.clearShot), so the ring covers the ground around it.
  city_turret: building('guard_post', 'Perimeter Turret', 1, 85, 20, 20, { field: true, radius: .14, hp: 360, vision: 7, attack: 13, range: 3.4, tower: .14, weapon: 'mg', desc: 'A concrete-and-steel machine-gun emplacement on one of the base\'s defence slots. It sees over its own base and outranges infantry; vulnerable to armor and artillery. Click it to choose its path: anti-air, flamethrower or anti-vehicle.' }),
  guard_post: building('guard_post', 'Watchtower', 1, 100, 15, 16, { field: true, radius: .18, vision: 6, attack: 10, range: 2.3, claims: 1,
    desc: 'A compact machine-gun watchtower. Claims the hexes around it as territory.' }),
  // 2026-11-18 (user: "longer bursts"): the bunker MG fires sustained bursts (actionCombat.fire, `burst`): `shots` rounds
  // `gap` s apart, then `rest` s; each round does `share` of a volley. Cycle 1.5 + 2.7 = 4.2 s on the structure cadence.
  // attack 14 -> 16: sustained DPS 12.8 -> 14.7 (it trailed the 85/20 perimeter turret's 11.9 at twice the price).
  // R24 (feedback 2026-12-18, user: "have bunkers SPRAY machine gun fire in a much more continuous stream, bunkers should
  // be the anti-infantry choice"): 12 rounds .2 s apart (a 2.2 s stream), .6 s rest (cycle 2.8 s, was 6 / .3 / 2.7 = 4.2 s),
  // each round .13 of a volley; vsInfantry 1.6 and vsArmor .55 (actionCombat.fire). Against a rifle squad in the open the
  // net DPS (after its def) rises 13.0 -> 18.4 (+41 %); against structures it stays ~14.6, against vehicles it falls.
  bunker: building('bunker', 'Bunker', 1, 165, 45, 23, { field: true, radius: .32, attack: 16, range: 2.7, claims: 1, burst: { shots: 12, gap: .2, rest: .6, share: .13 }, vsInfantry: 1.6, vsArmor: .55 }),
  turret: building('bunker', 'Anti-Armor Emplacement', 2, 195, 85, 26, { field: true, radius: .30, attack: 26, range: 3.3, weapon: 'cannon', claims: 1 }),
  aa_battery: building('aa_battery', 'AA Battery', 2, 200, 125, 28, { field: true, radius: .29, attack: 19, range: 5.5, vision: 7, claims: 1 }),
  sensor_post: building('comms_tower', 'Radar / Sensor Post', 2, 140, 85, 22, { field: true, radius: .23, vision: 11 }),
  // fb/nooutpost (2026-12-24, user: "remove the outpost from the game and replace its spot with field repair"): the Forward
  // Repair Station is the Field Repair, in the Outpost's build-wheel segment: it mends friendly units and structures
  // within 2.4 (actionBases, repairAround) at 3.5 HP/s each
  repair_point: building('depot', 'Field Repair', 2, 165, 70, 28, { field: true, radius: .25, repair: 3.5,
    desc: 'A field repair point: mends friendly units and structures within 2.4 of it, 3.5 health a second each.' }),
  artillery_post: building('fort', 'Artillery Emplacement', 2, 340, 220, 52, { field: true, radius: .38, attack: 29, range: 7.5, weapon: 'howitzer', claims: 1 }),
  // fb/citywalls (2026-12-23): the city wall ring's pieces (cityWalls.js). Built only with the City perimeter (never
  // from the build wheel: `wall`); a gate is no obstacle in the shared navigation (`passable`) and is closed to hostile
  // units by the movement rule instead (cityWalls.gateRefusal). hp is set by the wall level (WALLS.levels).
  city_wall: building('bunker', 'City Wall', 1, 0, 0, 25, { field: true, wall: true, radius: .3, hp: 700, desc: 'A piece of the city wall. Blocks hostile ground units and direct fire; artillery and aircraft strike over it. Destroy it to open a breach.' }),
  city_gate: building('bunker', 'City Gate', 1, 0, 0, 25, { field: true, wall: true, passable: true, radius: .3, hp: 700, desc: 'A gate in the city wall: open to its own side, closed to hostile ground units. Destroy it to force the way in.' }),
  // (2026-11-20, BASE_MENU_REWORK.md: "remove the build a new base option": the New Base `base_site` left the build wheel;
  // an older save's is refunded, REMOVED_BUILDINGS. fb/nooutpost 2026-12-24: the Outpost (`fort`) has left too.)
};

// artaudit 2026-12-23 (user: "remove the barbed wire line"): the Barbed Wire field structure (2026-12-14, the R22 wireLine
// drag tool and wireField pace) has left the game; an older save's wire is dropped and refunded (REMOVED_BUILDINGS).
for (const [key, def] of Object.entries(ACTION_BUILDINGS)) if (!def.weapon) def.weapon = BUILDING_WEAPON[key];
// Fortified structures resist small arms and light explosives (actionCombat.structureArmour, 2026-11-17).
for (const key of ['town', 'city_turret', 'guard_post', 'bunker', 'turret', 'aa_battery', 'artillery_post', 'missile_silo', 'city_wall', 'city_gate'])
  ACTION_BUILDINGS[key].armor = 'fortified';
// Ring of influence (2026-11-17). Defensive structures (`def.defense`: anything armed, plus barricades) may be
// placed on your own territory or on neutral ground (never in another player's territory); every other build-wheel
// structure stays territory-only. The ring of influence is your territory plus `reach` hexes beyond its border:
// inside it a defense costs its listed price, outside it `factor` times that. Support posts (radar, repair) and a
// New Base are never surcharged. Computed by actionBases.influenceRing: a BFS from every owned hex, capped at reach + 1.
// 2026-11-18 (user): reach 8 -> 3 hexes; the client draws its edge with the territory border shading (TerritoryField).
export const DEFENSE_INFLUENCE = { reach: 3, factor: 3, note: 'Outside your influence: ×3 cost' };
for (const def of Object.values(ACTION_BUILDINGS)) if (def.field && !def.newBase && (def.attack || def.lowCover)) def.defense = true;
// W2 neutral infrastructure (overhaul §13, 2026-11-17): non-defensive support structures flagged `neutral` may also
// go on neutral ground (never another player's territory). They claim no territory (no `claims`), and like defenses
// they cost DEFENSE_INFLUENCE.factor × beyond the ring of influence. A New Base stays territory-only.
for (const key of ['sensor_post', 'repair_point']) ACTION_BUILDINGS[key].neutral = true;
// W2 placement leniency (overhaul §14, 2026-11-17), used by actionBases.constructDefense:
//  slope      rotated footprints: allowed |Δelev| between a footprint sample's hex and the centre hex is
//             base + perSpan × the footprint's half-diagonal (a sandbag wall: .10 + .30 × .30 ≈ .19; was a flat .10,
//             which refused ~14% of adjacent land hex pairs on hills)
//  edge       water / cliff samples are taken at this fraction of the radius (obstacles still at the full radius)
//  hubMargin  extra clearance beyond a site's capture radius (was .10)
//  parcelMargin clearance from a planned ring parcel's centre (the largest facility radius .57 + .03; was .62)
//  hostileHq  keep-out from an enemy headquarters (unchanged)
//  contest    radius of the hostile-troops check (unchanged)
//  roadClear  (2026-11-18) a defense other than the sandbag barricade keeps its disc this far beyond the centre line of
//             every road edge (the widest road's half-width .31 + .04), and never stands on a road hex
//  snapHexes  (2026-11-18) a refused structure moves to the nearest valid hex centre within this many hexes (actionBases
//             snapCandidates, SNAP_CODES)
export const PLACEMENT = { slope: { base: .10, perSpan: .30 }, edge: .75, hubMargin: .04, parcelMargin: .60, hostileHq: 2.65, contest: .75, roadClear: .35, snapHexes: 2 };
// W2 capture (requirement R7, 2026-11-17). `base` / `outpost`: seconds of uncontested presence to capture a city
// ruin / an outpost. `decay`: seconds for abandoned progress to fall from full to zero (no grace period). A
// non-allied new claimant first drains the previous claimant's progress at the same rate, then builds its own.
// Contested zones freeze progress (no gain, no decay).
export const CAPTURE = { base: 20, outpost: 12, decay: 15 };
// W4 garrison (requirement R4, 2026-11-17; actionGarrison.js, docs/gameplay-overhaul/CAPTURE_AND_GARRISON.md).
// def.garrison: squads the structure shelters; def.firingSlots: how many of them (the first to enter) fire out.
// Only capture-capable infantry squads (rifle, militia, anti-armor, special forces) may enter, one slot each.
//  reach       enter when within the structure's radius + reach (world units)
//  protection  occupants take this much less of a blast that hits their structure (direct fire cannot reach them)
//  rangeBonus  range added to a firing occupant's weapon; fireBonus: its damage multiplier (steadier aim)
//  ejectDamage share of max HP an occupant loses when its structure is destroyed and it is thrown out
export const GARRISON = { reach: .9, protection: .6, rangeBonus: .6, fireBonus: 1.15, ejectDamage: .3 };
for (const [key, garrison, firingSlots] of [['town', 4, 2], ['bunker', 2, 2], ['guard_post', 1, 1], ['barracks', 3, 0]])
  Object.assign(ACTION_BUILDINGS[key], { garrison, firingSlots });
export const BASE_FACILITIES = Object.keys(ACTION_BUILDINGS).filter((key) => key !== 'town' && !ACTION_BUILDINGS[key].field);
export const FIELD_FACILITIES = Object.keys(ACTION_BUILDINGS).filter((key) => ACTION_BUILDINGS[key].field && !ACTION_BUILDINGS[key].wall);
// fb/turrets (2026-12-26): the purchase lays the wall ring and the two gate turrets (defence slots 5 and 6). The four
// sandbag positions it also laid are gone, and its price with them (240 / 60 for six pieces -> 200 / 50 for two); the
// base's other defence slots take a turret each (command perimeterTurret, PERIMETER_POST).
export const CITY_DEFENSES = { name: 'City perimeter', cost: cost(200, 50), time: 25, pieces: 2,
  desc: 'Constructs a concrete wall with gates round the base (it stops hostile troops and direct fire) and two machine-gun turrets on the defence slots beside its gates. Uses no development sites. A lost turret or a breach is rebuilt at proportional cost. The other defence slots (blue outlines round your base) take a turret each from a Tier II base; every turret chooses an anti-air, flamethrower or anti-vehicle path.' };
// 2026-11-20 (BASE_MENU_REWORK.md §6): the old perimeter upgrade (command `upgradeDefenses`, site.defenseLevel 2-3, every
// piece hardened) is replaced by per-turret paths (PERIMETER_PATHS). What its levels cost, refunded to an older save.
export const REMOVED_PERIMETER_LEVELS = [cost(260, 140), cost(420, 240)];

// Era upgrades bought on an individual building (command `upgradeBuilding`). A building starts at level 1;
// each global era unlocks one more level (era II: level 2, era III: level 3). cost[i] / time[i] buy level i + 2.
const LEVELS = {
  output: { desc: 'Output +40% per level.' },
  production: { desc: 'Training time -15% per level.' },
  defense: { desc: 'Health +30%, firepower +25% and range +0.35 per level.' },
};
const levelCost = (def, f) => cost(Math.round(def.cost.materials * f / 5) * 5, Math.round((def.cost.energy || 0) * f / 5) * 5);
for (const [key, def] of Object.entries(ACTION_BUILDINGS)) {
  const effect = ['depot', 'power_plant'].includes(key) ? 'output' : ['barracks', 'motor_works', 'heavy_weapons', 'airfield', 'advanced_lab'].includes(key) ? 'production'
    : def.field && def.attack ? 'defense' : null;
  if (effect) def.levels = { max: 3, effect, desc: LEVELS[effect].desc, cost: effect === 'output' ? [levelCost(def, 1), levelCost(def, 1.6)] : [levelCost(def, .5), levelCost(def, .8)], time: [20, 30] };
  // 2026-11-20 (BASE_MENU_REWORK.md §4): a production building's level is its building upgrade, an expensive one: units
  // trained there leave with veterancy (rank 1 / 2) on top of the faster training
  if (effect === 'production') Object.assign(def.levels, { desc: BUILDING_LEVEL.desc, cost: BUILDING_LEVEL.price.map((f) => levelCost(def, f)), time: [...BUILDING_LEVEL.time] });
}

function unit(key, facility, tier, materials, energy, capacity, extra = {}) {
  const old = UNITS[key] || UNITS.rifle_squad;
  return { name: old.name, glyph: old.glyph, move: old.move, cat: old.cat, air: !!old.air, alt: old.alt, tier, age: tier - 1, facility,
    cost: cost(materials, energy), capacity, time: old.time, hp: old.hp, atk: old.atk, def: old.def,
    vision: old.vision * 1.55 + 1, speed: old.speed * (old.air ? 1.27 : .92), range: old.range * 1.17 + .45,
    radius: old.move === 'infantry' ? .139 : old.air ? .14 : old.move === 'tracked' ? .235 : .193,
    weapon: UNIT_WEAPON[key], antiBuilding: old.vsBuildings || (old.move === 'infantry' && old.cat !== 'artillery' ? .38 : old.move === 'wheeled' ? .60 : 1), capture: old.move === 'infantry', garrison: old.move === 'infantry' && old.cat !== 'artillery',
    ...extra,
  };
}

export const ACTION_UNITS = {
  // W3 (2026-11-17): 12 men (was 8): 80 -> 90 materials, atk 9 -> 12 (per-man fire with range falloff), 12 -> 10 s
  // 2026-11-18 (user: "disposable grunts"): 90 -> 65 materials, atk 12 -> 9, 10 -> 7 s, 14 -> 9 HP per man (168 -> 108)
  rifle_squad: unit('rifle_squad', 'barracks', 1, 65, 0, 2, { ability: 'cover', time: 7, atk: 9 }),
  // W3: 10 men (was 6): 54 -> 60 materials, atk 6 -> 9, 10 -> 8 s (the cheapest, fastest way to hold ground)
  // 2026-11-18: 60 -> 40 materials, atk 9 -> 6, 8 -> 5 s, 13 -> 8 HP per man (130 -> 80)
  militia: unit('militia', 'town', 1, 40, 0, 2, { ability: 'cover', time: 5, atk: 6 }),
  // Not trainable: every base fields its own automatic engineers (actionEngineers.js), free and uncommandable.
  // R46 (feedback 2026-12-18, user: "engineers should not count towards the troop limit"): capacity 2 -> 0
  engineer: unit('engineer', 'barracks', 1, 100, 25, 0, { ability: 'repair', radius: .122, atk: 4, range: 1.2, weapon: 'pistol', defensiveOnly: true, time: 15, auto: true }),
  // W3: 5 men (was 3): 100/25 -> 110/30, atk 15 -> 18, 18 -> 16 s
  anti_armor: unit('anti_armor', 'barracks', 1, 110, 30, 3, { name: 'Anti-Armor Squad', glyph: 'AT', weapon: 'atgun', atk: 16, range: 3.25, antiBuilding: .72, ability: 'focused_fire', time: 15 }),   // 2026-12-12 (combat balance): atk 16 -> 22 below (ACTION_BALANCE). 2026-11-18: atk 18 -> 16, 16 -> 15 s, 26 -> 22 HP per man
  // 2026-11-17: mortar 120/30 -> 150/45, fires every 4.5 s (was 3.0), 80 -> 120 HP (40 per man), shell atk 13 -> 15
  // (sustained fire -23%: a heavier, slower bomb that still digs entrenched infantry out)
  mortar_team: unit('mortar_team', 'barracks', 1, 150, 45, 3, { ability: 'bombard', time: 21, fireCooldown: 4.5, hp: 120, atk: 15 }),
  // W3: 8 men (was 5; hp 196 -> 240): 125/40 -> 140/45, atk 19 -> 26, capacity 4 -> 3, 23 -> 20 s
  // 2026-11-18: atk 26 -> 24, 30 -> 26 HP per man (240 -> 208); cost and time unchanged (it stays the elite squad)
  special_forces: unit('special_forces', 'barracks', 2, 140, 45, 3, { ability: 'infiltrate', time: 20, atk: 24 }),
  // 2026-11-18 (user: "make them more like a Bradley"): the exo-armored squad is now an Infantry Fighting Vehicle. The key
  // stays `exo_infantry` (saves, AI, client tables). Tracked hull from the Vehicle Works, tier II (was a tier III barracks
  // squad: 260/130, 6 men x 85 HP, atk 44): 235/85 (tuned from 215/75 after the sims; the carrier is 195/65, the tank 235/80), capacity 5, 27 s,
  // 240 HP (tuned from 270), def 15, autocannon atk 15 (tuned from 18; 4-seed sims: value ratio 2.90, the tank's) (infantry, light vehicles, low aircraft) and a TOW-style missile (`atgm`, fired by
  // actionCombat.fireAtgm at armour or fortified structures in reach): 62 damage, 10 s reload, reach 3.6 (the tank's gun
  // reaches 2.8). No dismount squad. It does not clear forest (a light hull) and takes the vehicle upgrade line.
  exo_infantry: unit('exo_infantry', 'motor_works', 2, 235, 85, 5, { name: 'Infantry Fighting Vehicle', glyph: 'IF', move: 'tracked', cat: 'tracked',
    ability: 'focused_fire', time: 27, hp: 240, def: 15, atk: 15, weapon: 'autocannon', range: 3.0, speed: 1.0, radius: .235, antiBuilding: 1, capture: false,
    atgm: { damage: 62, cooldown: 10, range: 3.6 } }),
  scout_buggy: unit('scout_buggy', 'town', 1, 85, 10, 3, { ability: 'scan', vision: 8.8, time: 17 }),
  armored_car: unit('armored_car', 'motor_works', 2, 125, 30, 4, { ability: 'scan', time: 21 }),
  // 2026-12-19 (feedback follow-up, user-approved): the technical, a civilian pickup with a machine gun on a pintle in the
  // bed, trained at the headquarters and tier-2 outposts. The cheap, fast, fragile harasser between the scout buggy (85/10,
  // 60 HP, sight 8.8, a light gun) and the armoured car (110/25 at the Vehicle Works, 150 HP, armour that bounces rifles):
  // 80/10, 14 s, 100 HP, soft skin (armour.js: rifles go through), speed 1.75, the armoured car's 'mg' (atk 8, reach 2.45)
  // with vsInfantry 1.3, so against infantry it fires nearly as hard as the armoured car (10.7 vs 12.4 DPS) and against
  // armour two thirds as hard. Short sight (6.2): it needs the buggy's eyes. Focused Fire for the hit-and-run burst.
  // 2026-12-30 (user: "Remove the technical"): retired. No building trains it, the AI and the Blight rewards no longer
  // field it; the definition stays so saved matches and replays that hold one still run.
  technical: unit('technical', 'town', 1, 80, 10, 3, { retired: true, name: 'Technical', glyph: 'Te', move: 'wheeled', cat: 'wheeled', ability: 'focused_fire', time: 14,
    hp: 100, atk: 8, def: 3, vision: 6.2, speed: 1.75, range: 2.45, radius: .18, weapon: 'mg', antiBuilding: .6, capture: false, vsInfantry: 1.3 }),
  // 2026-11-20 (BASE_MENU_REWORK.md): Heavy Weapons (was the Vehicle Works); its Field Repair is automatic (no button)
  // 2026-12-23 (user: "Remove supply trucks from the game, replace them with something else"): the Support Truck is
  // replaced by the Repair Drone Team (repairDrones.js), same facility, tier, cost (140/35), capacity and training time.
  // Three men (a controller with a tablet, two with the launch case), 20 HP a man, carbines for self-defence only. It
  // launches a quadcopter (repair_drone below) onto hurt friendly vehicles, grounded aircraft and structures within its
  // leash (6), which hovers over each welding 5 HP/s. Saves and replays: a truck becomes a team (persist.js).
  repair_drone_team: unit('repair_drone_team', 'heavy_weapons', 2, 140, 35, 3, { name: 'Repair Drone Team', glyph: 'RD', ability: 'repair', passive: true,
    droneTeam: true, time: 21, atk: 3, range: 2.2, weapon: 'carbine', defensiveOnly: true, garrison: false, antiBuilding: .2,
    desc: 'A three-man team that flies a repair quadcopter onto damaged friendly vehicles, grounded aircraft and structures within 6, welding 5 HP/s. Small arms and anti-air can shoot the drone down; the team relaunches after 25 s.' }),
  // the team's quadcopter: not trained (auto), launched and flown by its team (repairDrones.droneFly); 40 HP, no weapon,
  // half damage from small arms (actionCombat.weaponVs) and x2 from anti-aircraft fire
  repair_drone: unit('repair_drone', 'heavy_weapons', 2, 0, 0, 0, { name: 'Repair Drone', glyph: 'rd', move: 'aircraft', cat: 'air', air: true, alt: 'low',
    auto: true, drone: true, hp: 40, atk: 0, def: 0, weapon: undefined, vision: 3.2, speed: 2.6, radius: .1, capture: false, antiBuilding: 0, aaVulnerable: 2, time: 0 }),
  field_gun: unit('field_gun', 'heavy_weapons', 2, 170, 60, 4, { ability: 'focused_fire', time: 24, hp: 130, atk: 27 }), // W2: hp 90 -> 130; 2026-11-17: atk 24 -> 27 (tanks gained HP)
  mech_infantry: unit('mech_infantry', 'motor_works', 2, 195, 65, 5, { ability: 'focused_fire', time: 26 }),
  // 2026-11-17: hp 280 -> 330, HE vs infantry. 2026-11-20 tank pass (TANK PASS below the table): 235/80 -> 295/100,
  // hp 330 -> 495, atk 28 -> 67 per (slower, area-blast) round, range 2.79 -> 3.49, coaxial machine gun
  tank: unit('tank', 'motor_works', 2, 295, 100, 6, { ability: 'focused_fire', radius: .25, time: 29, hp: 495, atk: 67, range: 3.49, vsInfantry: 1.25,
    fireCooldown: 3.5, blast: .46, coax: { atk: 8, range: 2.3, cooldown: 1.2 } }),
  sp_artillery: unit('sp_artillery', 'heavy_weapons', 2, 250, 115, 6, { ability: 'bombard', time: 32 }),
  air_defense: unit('air_defense', 'heavy_weapons', 2, 180, 95, 4, { ability: 'intercept', time: 25 }),
  missile_battery: unit('missile_battery', 'advanced_lab', 3, 310, 185, 7, { ability: 'bombard', time: 38 }),
  helicopter: unit('helicopter', 'airfield', 2, 280, 130, 6, { ability: 'strike', time: 32 }),
  // 'fighter' is the Warthog (id kept for saves and the protocol): strafing runs with a 30 mm cannon
  // (actionFlight.js), ground targets only, slow for a jet and fragile under anti-aircraft fire
  fighter: unit('fighter', 'airfield', 2, 315, 160, 7, { ability: 'gun_run', strafe: true, aaVulnerable: 1.35, time: 35,
    desc: 'Ground-attack jet. Strafing runs with a 30 mm rotary cannon shred armor and troops along the line of the pass. Cannot engage aircraft; slow and fragile under air defense.' }),
  // 2026-12-19 (user: "add an actual fighter jet"): the air-superiority jet. Air-to-air missiles ('aam': x1.4 vs aircraft,
  // x.25 vs ground) from pylons, six a sortie (airSuperiority.js), then back to the airfield to rearm. 51 a missile: a
  // helicopter takes 3, a Warthog 2 (it is fragile), a bomber 4, another fighter jet 4 (about 6 s), a drone 1. The fastest
  // aircraft (2.9 x 1.27 x 1.6 = 5.9 hexes/s), short endurance (50 s), and it shoots down missiles in reach (MISSILE_DEFENSE).
  jet_fighter: unit('jet_fighter', 'airfield', 2, 340, 180, 7, { name: 'Fighter Jet', glyph: 'FJ', move: 'aircraft', cat: 'air', air: true, alt: 'high',
    ability: 'patrol', dogfight: true, time: 36, hp: 170, atk: 22, def: 10, vision: 9.5, speed: 2.9 * 1.27, range: 4.2, radius: .14, antiBuilding: .2,
    capture: false, aam: 6, vsHelicopter: 1.6,   // fb/ruinperks: x1.6 against helicopters (actionCombat.fire): two missiles down one
    desc: 'Air-superiority jet. Hunts aircraft and drones with air-to-air missiles and shoots down incoming missiles; deadly to helicopters (x1.6). Six missiles a sortie; weak against ground targets.' }),
  bomber: unit('bomber', 'airfield', 3, 470, 250, 9, { ability: 'strike', time: 46 }),
  // R31 (feedback 2026-12-18): a cheap swarm munition (droneSwarm.js). One production item is a flight of 5 (cost and time
  // per flight: 45 / 25 and 3 s a drone; was 125 / 80 and 18 s for one), capacity 1 a drone (was 2); it dives onto what
  // it reaches and blows up (kamikaze, weapon drone_charge, blast .5); 30 HP and 3x damage from anti-aircraft weapons.
  oneway_drone: unit('oneway_drone', 'advanced_lab', 3, 225, 125, 1, { ability: 'strike', time: 15, batch: 5, kamikaze: true, hp: 30, atk: 34, range: .32,
    blast: .5, aaVulnerable: 3, desc: 'Built in flights of five. Cheap one-way drones that swarm a target, dive onto it and explode. Very weak to anti-air: one hit downs a drone.' }),
  // 2026-11-17: hp 420 -> 480, HE vs infantry. 2026-11-20 tank pass: 340/150 -> 425/190, hp 480 -> 760, def 26 -> 32,
  // atk 40 -> 100 per round (autoloader 3.2 s), range 3.96 -> 4.95, wider blast, twin coaxial machine guns
  // R42 (feedback 2026-12-18): a railgun (weapons.js 'railgun'): atk 100 -> 200 a slug, one shot every 6.4 s (a .6 s charge,
  // then 5.8 s; was 3.2 s), so the same DPS in half the shots; armour-piercing, no HE blast (blast .52 and vsInfantry 1.2
  // gone: the twin coaxial MGs answer infantry, a slug kills at most its cap of a squad)
  autonomous_tank: unit('autonomous_tank', 'advanced_lab', 3, 425, 190, 8, { ability: 'focused_fire', radius: .255, time: 42, hp: 760, def: 32, atk: 200, range: 4.95,
    fireCooldown: 5.8, charge: .6, coax: { atk: 12, range: 2.6, cooldown: 1.0 } }),
  // 2026-12-19 (user: "move the drones to the advanced unit building"): the recon drone moves from the airfield to the lab,
  // tier II -> III (the lab's tier); cost and time unchanged. The Strike Drone Swarm (strike_swarm) is gone: the one-way
  // drone flight already is the lab's swarm (old saves drop it: persist.js).
  recon_drone: unit('recon_drone', 'advanced_lab', 3, 115, 65, 2, { ability: 'scan', vision: 10.5, time: 19 }),
};
// Aircraft cross the (larger) battlefield noticeably faster than any ground force, scaled by role:
// one-way drones fastest, then bombers and the Warthog (slow for a jet: 2.3 x 1.27 x 1.3 = 3.8, was the 6.5
// fighter), with helicopters as the slow low-level attackers and the fighter jet the fastest of all.
// Resulting speeds (hexes/s): fighter jet 5.9, Warthog 3.8, oneway 5.5, recon 4.3, bomber 4.2, helicopter 3.4.
const AIR_PACE = { fighter: 1.3, oneway_drone: 1.55, bomber: 1.5, recon_drone: 1.4, helicopter: 1.35, jet_fighter: 1.6 };
for (const [key, pace] of Object.entries(AIR_PACE)) ACTION_UNITS[key].speed *= pace;
// Endurance in seconds of flight (actionAir.js fuel): aircraft refuel at an airfield or headquarters.
const AIR_FUEL = { fighter: 51, bomber: 76, helicopter: 102, recon_drone: 42, oneway_drone: 30, jet_fighter: 50 };
for (const [key, fuel] of Object.entries(AIR_FUEL)) ACTION_UNITS[key].fuel = fuel;
// Crew-served weapons must stop and set up before their first shot (seconds).
// W2: the field gun sets up in 1.5 s (was 3: tanks closed its whole range advantage while it set up) and,
// as a direct-fire gun, holds its position for `setupHold` s after a shot so it retargets instead of packing up.
ACTION_UNITS.mortar_team.setup = 2.5;
ACTION_UNITS.field_gun.setup = 1.5;
ACTION_UNITS.field_gun.setupHold = 3.2;
// 2026-11-19 (user: "make it so that missile trucks need to setup"): the missile battery halts, lowers its stabilisers
// and raises the launch rails before its first salvo; moving off packs it up again.
ACTION_UNITS.missile_battery.setup = 5;
// R30 (2026-12-18, HIMARS-style launcher): mobile -> deploying (setup 6 s) -> deployed -> packing (pack 5 s, a move order
// waits for it: actionOrders.unitMotion, u.packUntil) -> mobile. Its 'himars' rockets (weapons.js) hit buildings hard.
Object.assign(ACTION_UNITS.missile_battery, { setup: 6, pack: 5, antiBuilding: 1.35 });
// 2026-11-19 (user: "decrease indirect fire units damage and fire rate"): mortar team, self-propelled artillery and
// missile battery hit 15 % softer and fire 20 % slower (sustained damage x0.71). Per-unit fireCooldown overrides the
// weapon's cooldown (actionCombat.fire); the artillery emplacement building keeps the howitzer profile.
for (const [key, base] of [['mortar_team', 4.5], ['sp_artillery', 3.5], ['missile_battery', 4.0]]) {
  const d = ACTION_UNITS[key];
  d.atk = Math.round(d.atk * .85);
  d.fireCooldown = +(base * 1.2).toFixed(2);
}
// 2026-11-19 (user: "make it so that missile trucks cannot attack close in troops"): a minimum range (hexes) inside
// which nothing is engaged, by auto-fire, attack orders (the battery backs off: actionOrders.chase) or Area
// Bombardment. 3.5 = ~36% of its 9.8 reach: everything that closes to direct-fire distance (tank 2.8, IFV missile
// 3.6, AT squads 3.25) is inside the dead zone, so the battery needs an escort, while its own sight (~5.7) still
// leaves it a band to defend itself in.
ACTION_UNITS.missile_battery.minRange = 3.5;
// 2026-11-20 TANK PASS (user: "Tanks are too weak and too small"). Both tanks: health x1.5, range x1.25, cost x1.25,
// speed and hitbox (radius) unchanged (the client draws them 25% larger). The main gun fires slower (2.2 s -> fireCooldown
// 3.5 s; the autonomous tank's autoloader 3.2 s) but each round is a high-explosive area blast (`blast`: projectile radius,
// damage falling to 34% at the rim, actionCombat.resolveProjectiles), so atk rises past x1.5 to hold the sustained rate:
//   tank        atk 28 -> 67: 46 -> 111 per round; vs armour (def 18) 52 -> 129 per round, 23.5 -> 36.9 DPS (x1.57)
//   autonomous  atk 40 -> 100: 66 -> 165 per round; vs armour 76 -> 194, 34.4 -> 60.8 DPS (x1.77)
// Against infantry a round kills the men inside its lethal core (actionUpgrades.killCap by blast radius) and splashes
// any squad beside them. `coax` is a coaxial machine gun (weapon 'coax', actionCombat.coaxStep) firing on its own
// cooldown at hostile infantry within its short range, whatever the main gun is doing: tank 13 per burst every 1.2 s out
// to 2.3, the autonomous tank's twin guns 20 every 1.0 s out to 2.6. The autonomous tank (no crew, pop 0) is the best
// ground unit by a margin: 1.56x the tank's cost for 1.54x its health, 1.63x its gun DPS, 1.42x its reach (4.95: outside
// AT squads 3.25, the IFV missile 3.6 and the missile battery's dead zone) and the stronger coax.
// 2026-12-14 the Flame Squad (blight-server) was a Tier I barracks unit. R47 (2026-12-18) folded it into the rifle squad:
// its Flamethrowers line gives 1-3 of the squad's men a flamethrower as well as their rifle (weapon 'flamer', flames.js;
// actionUnitUpgrades.js afterFire); flame2 (2026-12-20): the squad's rifle fire stays at full strength.
for (const [key, def] of Object.entries(ACTION_UNITS)) {
  if (def.auto) continue;
  const factory = ACTION_BUILDINGS[def.facility];
  (factory.trains ??= []).push(key);
}
// 2026-11-20 (BASE_MENU_REWORK.md §2): four units per production building, in wheel order; militia and scout buggies
// at the headquarters
Object.assign(ACTION_BUILDINGS.barracks, { trains: ['rifle_squad', 'anti_armor', 'mortar_team', 'special_forces'] });
Object.assign(ACTION_BUILDINGS.motor_works, { trains: ['armored_car', 'mech_infantry', 'exo_infantry', 'tank'] });
Object.assign(ACTION_BUILDINGS.heavy_weapons, { trains: ['field_gun', 'sp_artillery', 'air_defense', 'repair_drone_team'] });
Object.assign(ACTION_BUILDINGS.airfield, { trains: ['helicopter', 'fighter', 'jet_fighter', 'bomber'] });
Object.assign(ACTION_BUILDINGS.advanced_lab, { trains: ['oneway_drone', 'recon_drone', 'autonomous_tank', 'missile_battery'] });
Object.assign(ACTION_BUILDINGS.town, { trains: ['militia', 'scout_buggy'] });   // 2026-12-30: the technical is retired
/** True when building `b` (its type and, for an outpost, its tier) trains unit `type` (BASE_MENU_REWORK.md §2). */
export function trainsAt(b, type) {
  const def = ACTION_BUILDINGS[b?.type];
  if (!def?.trains?.includes(type)) return false;
  return !def.trainsAt?.[type] || (b.level || 1) >= def.trainsAt[type];
}
// Production scheduler (W1, actionProduction.js): each producing building has one capacity budget of
// `production` work units per simulation second (scaled by site bonus and era level) shared by its per-unit-type
// queues; an item needs ACTION_UNITS[type].time work units. maxQueued caps the items queued per building.
export const PRODUCTION = { maxQueued: 20, priorities: ['low', 'normal', 'high'] };
for (const def of Object.values(ACTION_BUILDINGS)) if (def.trains) def.production ??= 1;
// Squads are made of men (shared with E for balance, J for visuals): maxHp = men × HP per man. Men die one at a
// time (actionUpgrades.squadHit: the wounded man first, a hit killing at most its weapon's cap) and a squad's
// firepower is its living men × the per-man weapon (squadFirepower). The client draws unit extra[8] = living men.
// W3 (2026-11-17, user decision R3: squads stay single entities, with more men): rifle 8 -> 12, militia 6 -> 10,
// special forces 5 -> 8, exo 4 -> 6, anti-armor 3 -> 5, mortar 3 -> 4. HP per man stays near its old value
// (rifle 14, militia 13 (was 15), special forces 30 (was 39), exo 85 (was 100), anti-armor 26 (was 33), mortar 30
// (was 40; the team keeps its 120 HP)), so squads are tougher but every hit still costs men.
// 2026-11-18 (user: infantry are cheap, disposable grunts): HP per man rifle 14 -> 9 (168 -> 108), militia 13 -> 8
// (130 -> 80), special forces 30 -> 26 (240 -> 208), anti-armor 26 -> 22 (130 -> 110); mortar 30 unchanged.
// exo_infantry left both tables: it is an Infantry Fighting Vehicle now (no men, no squad casualties).
export const SQUAD_MEN = { rifle_squad: 12, militia: 10, special_forces: 8, anti_armor: 5, mortar_team: 4, engineer: 1, repair_drone_team: 3 };
// 2026-12-12 (counter web, round 2): anti_armor 22 -> 26 per man (110 -> 130): a dispersed team, each man a separate
// target for a tank's HE; at 22 a team lost 40% to every round and could not live long enough to kill its MBT
// special_forces 26 -> 32 per man (208 -> 256, round 2: body armour; see ACTION_BALANCE)
export const SQUAD_HP_PER_MAN = { rifle_squad: 9, militia: 8, special_forces: 32, anti_armor: 26, mortar_team: 30, repair_drone_team: 20 };
for (const [key, men] of Object.entries(SQUAD_MEN)) ACTION_UNITS[key].men = men;
for (const [key, per] of Object.entries(SQUAD_HP_PER_MAN)) ACTION_UNITS[key].hp = SQUAD_MEN[key] * per;
// Heavy tracked hulls flatten forest they drive through (battlefield.js forest clearing, R5).
for (const key of ['tank', 'autonomous_tank', 'sp_artillery']) ACTION_UNITS[key].clearsForest = true;
// fb/forestdrive: the large vehicles push through forest (slower), fell the trees in their way and wear tracks (forestDrive.js)
for (const key of ['tank', 'autonomous_tank', 'sp_artillery', 'mech_infantry', 'air_defense', 'missile_battery', 'field_gun']) ACTION_UNITS[key].heavyHull = true;
for (const [key, s] of Object.entries({ tank: 1, autonomous_tank: 1, sp_artillery: .85, missile_battery: .8, air_defense: .75, mech_infantry: .7, field_gun: .6 })) ACTION_UNITS[key].fellStrength = s;   // forestDrive.FELL_STRENGTH

// 2026-12-12 combat balance pass (docs/balance/DESIGN.md, before/after in docs/balance/CATALOG.md). Applied last so the
// history comments above stay readable; every number here is the live value.
//   anti_armor atk 16 -> 22 (round 2: 23): with armour facing (vehicleBehaviour.js) an AT team must beat an MBT at equal cost frontally
//     and decisively from a flank; it was losing 3 teams to one tank (one HE round wiped a team)
//   autonomous_tank: round 1 cut it (range 4.3, hp 700, atk 85); REVERTED in round 2 to 4.95 / 760 / 100. Round 1 measured
//     it while every tank round wrongly struck the roof (blasts counted as indirect fire), and with that fixed the cut unit
//     lost 0/3 to two MBTs (combat-sim); the original numbers fight two MBTs evenly. Round 1 note: with its frontal armour it took 62 s for an MBT to kill it
//     head-on; now 1.63 MBTs (its price) narrowly beat one, while it keeps the reach, the twin coax and the best armour.
//     Range: it outranged every direct-fire counter (AT 3.3, IFV missile 3.6, field gun 5.1 only
//     just) and was the best ground unit by 2.6x in DPS ratio; it stays the longest-reaching tank
//   helicopter atk 22 -> 28: rockets from above meet top armour, but at 33 s to kill an MBT it was no armour counter for
//     its price (540 vs 495); now ~21 s, with fuel, ammo and AA as its limits
//   anti_armor range 3.25 -> 3.35 (round 2): nearly level with the MBT's gun (3.49; the perimeter turret's 3.4 still outranges
//     all infantry), so tanks no longer open every fight against
//     their counter with free rounds from beyond its reach
//   field_gun atk 27 -> 33, hp 130 -> 170 and lowProfile .5 (round 2): a set-up gun sits low behind its shield in a scrape and takes half of
//     every hit (actionCombat.damageActionTarget); three guns lost 5/5 to two MBTs at equal value, one HE round crippling two
//   rifle_squad atk 9 -> 10 (round 2): 25 militia beat 15 rifles at equal value (militia carry more HP and fire per cost);
//     the line squad must win the infantry fight it is bought for, on its range
//   special_forces atk 24 -> 28, cost 140/45 -> 125/40, 32 HP a man, marksmen (no accuracy fall-off with range,
//     actionUpgrades.squadFirepower) (round 2): at equal value the elite lost 3/3 to rifles, having less HP and fire per cost
//   mech_infantry atk 17 -> 15, hp 190 -> 170 (round 2): the carrier beat the IFV that costs 1.5x it (combat-sim) and traded at 1.85x its
//     value in AI-vs-AI games; it stays the quick anti-infantry hull (still 3/3 against rifles at equal value)
//   exo_infantry (IFV) ATGM cooldown 10 -> 6.5, autocannon atk 15 -> 13 (round 2): its missile is what sets it apart from the
//     carrier; it lost 3/4 to carriers at equal value. The cannon cut keeps its anti-infantry value where it was strong
Object.assign(ACTION_UNITS.exo_infantry.atgm, { cooldown: 6.5 });
const ACTION_BALANCE = { exo_infantry: { atk: 14 }, mech_infantry: { atk: 15, hp: 170 }, rifle_squad: { atk: 10 }, special_forces: { atk: 28, cost: { materials: 125, energy: 40 } }, anti_armor: { atk: 25, range: 3.35 }, field_gun: { atk: 33, lowProfile: .5, hp: 170 }, helicopter: { atk: 28 } };
for (const [key, patch] of Object.entries(ACTION_BALANCE)) Object.assign(ACTION_UNITS[key], patch);
//   mech_infantry (carrier) 195/65 -> 165/50 and 15% faster: the IFV (235/85) is the carrier plus an ATGM and a thicker
//     glacis, so the carrier's job is the cheap, quick anti-infantry hull that keeps up with a raid (its upgrade sprints)
Object.assign(ACTION_UNITS.mech_infantry, { cost: { materials: 165, energy: 50 }, speed: +(ACTION_UNITS.mech_infantry.speed * 1.15).toFixed(2) });
// round 3 (2026-12-13, AI-vs-AI: armoured cars traded at 0.56x their value): armoured car 125/30 -> 110/25, the cheap fast
//   anti-infantry raider and scout; it still dies to any AT weapon (the AI stops buying it against AT-heavy armies)
Object.assign(ACTION_UNITS.armored_car, { cost: { materials: 110, energy: 25 } });

// Counters pass (2026-12-20, user: "increase the rock beats paper balancing on units"; "every unit should have a weakness or
// multiple ... the AT units are super strong with basically no weakness"). Cost-equal duel matrix before / after:
// docs/feedback/2026-12-18/progress/counters.md (tools/counter-matrix.mjs). Weapon-side changes are in weapons.js (vsInf,
// the drone's charge) and actionCombat.js (small arms vs low aircraft, no 1-damage floor for small arms on vehicles).
//   helicopter groundFireVulnerable 2 (actionCombat): low and slow, it takes double from flak, AA guns and autocannons (it
//     beat the AA vehicle 10/12 at equal cost once AA damage was cut to a third, 2026-12-19; that cut stays for every other
//     aircraft); the fighter jet's missiles are unchanged
//   anti_armor: speed x.75 (heavy launchers: .58, the slowest squad, so shells and machine guns catch it in the open),
//     atk 25 -> 30 (the launcher hits armour harder, while its rounds barely touch infantry: atgun vsInf .3, was .58).
//     A set-up time (.4-.8 s, no shot on the move) was tried: bounding overwatch packs the team up every few seconds and it
//     lost to MBTs 10/12 at equal cost, so the weakness is speed and soft targets instead.
//   round 2 (2026-12-21, coordinator: AT beat MBTs 88% but kept only ~20% of its value): AT reach against vehicles 3.35 -> 3.85
//     (def.armourReach .5, actionCombat.attackRange; 3.35 against infantry and structures, under the perimeter turret's 3.4), outreaching
//     the MBT's gun (3.49) so the team gets the first shots (MBT duel now 100%, keeping ~33%); howitzer vsInf 1.4 -> 1.6
//     (weapons.js) so SP guns still beat the longer-reaching teams (75%).
//   autonomous_tank vision 7.2 -> 4.5: an unmanned hull sees poorly on its own and needs spotters to use its 4.95 reach;
//     with the railgun's over-penetration of light hulls (weapons.js railgun.vsLight .45) field guns now beat it (0 -> 100%).
const COUNTERS = { helicopter: { groundFireVulnerable: 2 }, anti_armor: { speed: +(ACTION_UNITS.anti_armor.speed * .75).toFixed(2), atk: 30, armourReach: .5 },
  autonomous_tank: { vision: 4.5 } };
for (const [key, patch] of Object.entries(COUNTERS)) Object.assign(ACTION_UNITS[key], patch);

// fb/upgrade1 (2026-12-28, docs/balance/UPGRADES.md; was R49's four lines of three levels): one upgrade per unit with one
// level, bought per building (b.ug[unit] = 1), priced from the unit's final cost (after the balance patches above):
// d.upgrade = { key, name, desc, kit, cost, time, mech: { ...mechanics } }
for (const [key, spec] of Object.entries(UNIT_UPGRADES)) {
  const d = ACTION_UNITS[key];
  if (!d) continue;
  d.upgrade = { key: spec.key, name: spec.name, desc: spec.desc, kit: spec.kit, cost: unitUpgradeCost(d.cost, spec.w), time: UPGRADE_TIME[Math.max(1, Math.min(3, d.tier)) - 1], mech: spec.mech };
}

export const TIERS = [
  { name: 'Reclamation', label: 'I', desc: 'Infantry, reconnaissance and early defenses.' },
  { name: 'Mechanized Warfare', label: 'II', desc: 'Global mechanized technology and two additional local ring sites.', cost: cost(480, 240), time: 40 },
  { name: 'Advanced Warfare', label: 'III', desc: 'Global advanced technology and the final two local ring sites.', cost: cost(1000, 600), time: 65 },
];

// Upgrades (actionBases.startUpgrade): none remain. Kept as an (empty) table for importers and the client's TECHS.
// 2026-11-19 (user: "Remove the upgrade system for troops"): the troop upgrades, one per unit class (infantry kit at
// the barracks, Infantry Training, Heavy Armor, Field Engineering, Aircraft Systems; UPGRADES.md), are gone.
// 2026-11-20 (user: "Remove the armory from the game"): the Armory went, and with it its two command upgrades,
// Improved Logistics (reinforcement haste) and Networked Command (+1.5 vision, 2.5-hex detection for every unit and
// structure). Nothing depended on them: hidden units are still found by Recon Scan, radar posts and outposts.
// Research of any removed upgrade is refused (code 'upgrade_removed'); an older save refunds each one owned or in
// progress (persist.js, REMOVED_UPGRADES), and removes an Armory it holds with its full cost refunded (REMOVED_BUILDINGS).
export const ACTION_UPGRADES = {};
// The removed upgrades and what each cost (refunded to an older save that owned it or had it in progress).
export const REMOVED_UPGRADES = {
  improved_logistics: { name: 'Improved Logistics', cost: cost(240, 130) },
  networked_command: { name: 'Networked Command', cost: cost(340, 180) },
  infantry_training: { name: 'Infantry Training', cost: cost(170, 42) },
  field_engineering: { name: 'Field Engineering', cost: cost(255, 90) },
  heavy_armor: { name: 'Heavy Armor', cost: cost(285, 120) },
  aircraft_systems: { name: 'Aircraft Systems', cost: cost(225, 135) },
  grenades: { name: 'Hand Grenades', cost: cost(60, 110) },
  rocket_teams: { name: 'Rocket Teams', cost: cost(80, 150) },
  body_armor: { name: 'Body Armour', cost: cost(110, 190) },
  marksmen: { name: 'Designated Marksmen', cost: cost(100, 160) },
};
// Buildings that have left the game and what each cost. An older save's are removed on load and their full cost
// refunded to the owner (persist.js); construction is paid when ordered, so an unfinished one is refunded in full too.
export const REMOVED_BUILDINGS = {
  armory: { name: 'Armory', cost: cost(240, 90) },   // 2026-11-20
  base_site: { name: 'New Base', cost: cost(1000) },   // 2026-11-20 (BASE_MENU_REWORK.md: outposts replace it)
  wire: { name: 'Barbed Wire', cost: cost(12, 0) },   // artaudit 2026-12-23 (user: remove the barbed wire line)
  // fb/turrets 2026-12-26 (user: "Remove the sandbag defenses"): a field barricade is refunded at its price, a perimeter
  // sandbag position (perimeterSlot 1-4) at its share of the old City perimeter purchase (240 / 60 for six pieces); its
  // slot is an empty defence slot again (persist.retireBuildings)
  barricade: { name: 'Sandbag Barricade', cost: cost(20, 0), perimeter: cost(40, 10), levels: [cost(10, 0), cost(15, 0)] },
  // fb/nooutpost 2026-12-24 (user: remove the outpost). keepRuins: 'fort' is also the ruin art of Military Installation
  // sites (RUIN_TYPES), so ruins and memories of that type stay; its tier upgrades are refunded too (persist.js)
  fort: { name: 'Outpost', cost: cost(300, 90), keepRuins: true, levels: [cost(200, 80), cost(320, 140)] },
};

export const ABILITIES = {
  cover: { name: 'Take Cover', cooldown: 23, duration: 8, desc: 'Reduce incoming ground fire while holding position.' },
  repair: { name: 'Field Repair', cooldown: 28, desc: 'Restore nearby friendly units and structures. Repair nearby roads or bridges for 20 materials per segment; clear nearby wrecks for 10 materials each.' },
  scan: { name: 'Recon Scan', cooldown: 32, duration: 9, desc: 'Extend vision and detect hidden units.' },
  focused_fire: { name: 'Focused Fire', cooldown: 28, duration: 8, desc: 'Increase damage while engaging a target.' },
  bombard: { name: 'Area Bombardment', cooldown: 27, point: true, desc: 'Fire an area attack at a position in range.' },
  intercept: { name: 'Priority Intercept', cooldown: 26, duration: 9, desc: 'Increase range and damage against aircraft.' },
  patrol: { name: 'Air Superiority Patrol', cooldown: 22, point: true, desc: 'Patrol the selected airspace for enemy aircraft.' },
  strike: { name: 'Targeted Strike', cooldown: 25, point: true, desc: 'Fly to the target and strike the selected area.' },
  gun_run: { name: 'Gun Run', cooldown: 20, point: true, desc: 'Strafe ground forces around the selected point: repeated cannon passes until nothing is left there.' },
  infiltrate: { name: 'Tactical Infiltration', cooldown: 31, duration: 12, desc: 'Remain concealed until firing or detected at close range.' },
};

// fb/ruinperks (2026-12-22): one clear perk per ruin kind while held with an operational headquarters (ruinPerks.js holds
// the numbers). `bonus`: the line on the ruin's card and establish wheel; `perk`: the short form in the notices.
export const RUIN_TYPES = [
  { key: 'town', name: 'Provincial Town', ruin: 'suburb', slots: 4, expansion: 4, perk: '+40 Materials/min',
    bonus: 'Tax base: +40 Materials/min while held (stacks). Its headquarters goes up 20% faster' },
  { key: 'industrial', name: 'Industrial City', ruin: 'plant', slots: 4, expansion: 4, perk: 'its Vehicle Works and Heavy Weapons Facility build 15% faster',
    bonus: 'Vehicle plant: its Vehicle Works and Heavy Weapons Facility build 15% faster' },
  { key: 'metro', name: 'Metropolitan Ruins', ruin: 'city', slots: 4, expansion: 4, perk: 'your infantry move 20% faster on your own territory',
    bonus: 'Metro tunnels: your infantry move 20% faster on your own territory while held. Headquarters has 15% more health' },
  { key: 'military', name: 'Military Installation', ruin: 'fort', slots: 4, expansion: 4, perk: 'its barracks train 12% faster',
    bonus: 'Armoury: two free rifle squads when you establish it. Its barracks train 12% faster' },
  { key: 'coastal', name: 'Coastal City', ruin: 'port', slots: 4, expansion: 4, perk: '+20 army limit',
    bonus: 'Port supply: +20 army limit while held (up to two ports). Its airfield builds 12% faster' },
  { key: 'research', name: 'Research Complex', ruin: 'academy', slots: 4, expansion: 4, perk: 'all your upgrades research 35% faster',
    bonus: 'Laboratories: all your unit and turret upgrades research 35% faster while held (does not stack)' },
  // Ticket 4 (2026-11-20): farm ruins, generated only on map-builder maps with the "farm" ruins setting (sketchMaps gen.ruins);
  // its supply cache restocks (actionEconomy.seedMaterialCaches). Appended: the indices above are used by actionMap.
  { key: 'farm', name: 'Farmstead', ruin: 'farmstead', slots: 4, expansion: 4, bonus: 'Its supply cache restocks' },
];
export const OUTPOST_TYPES = {
  supply: { name: 'Materials Relay', benefit: '+90 Materials/min', materials: 1.5, ruin: 'depot' },
  energy: { name: 'Abandoned Energy Plant', benefit: '+30 Energy/min', energy: .5, ruin: 'power_plant' },
  radar: { name: 'Radar Station', benefit: 'Reveals nearby terrain and units', vision: 10, ruin: 'comms_tower' },
  repair: { name: 'Repair Station', benefit: 'Repairs nearby units', repair: 3, ruin: 'motor_works' },
  defense: { name: 'Defensive Position', benefit: 'Ground forces gain cover within the zone', cover: .27, ruin: 'bunker' },
};

export const ACTION_RESOURCES = ['materials', 'energy'];
// 2026-11-18 (user): strategic missiles cost 3x (was 480 / 380). No separate missile-defense building; interception
// stays with aa_battery / air_defense (actionCombat MISSILE_DEFENSE). The missile_battery vehicle is unchanged.
// 2026-11-19 (user: "nukes barely do any damage considering how expensive they are"): a strategic warhead is now
// devastating (docs/gameplay-overhaul/NUKES.md). Was one flat 480 damage within 2.7, falling to a third at the rim
// (a headquarters lost a third of its HP). Now everything within `core` takes the full blast, which then falls off
// smoothly (nukeFalloff) to `edge` of it at `radius`, nothing beyond. Units take `damage` x falloff; structures lose a
// share of their own max HP: `structure` x falloff (ring facilities and defenses in the core are destroyed), a
// headquarters `hq` x falloff (a direct hit leaves the command centre on a tenth of its HP with the city around it
// gone). `radius` is the outer ring: the AI's own-forces safety check and the client's targeting circle use it.
// 2026-12-13 (nuke pass, docs/balance/NUKE.md; user: "a fun late-game decisive tool, not an instant win"):
// - charge 52 -> 120 s (the silo's long assembly is the cooldown: one missile at a time per silo);
// - flight 5 + .09 d (7-10 s) -> nukeFlight(d) = 14 + .2 d (18-26 s): a global launch warning, and the victim sees the
//   aim point and its blast rings long enough to scatter, dig in or move air defence under the path;
// - interception is decided at `decide` (60 %) of the flight, not at launch: interceptors that arrive in time count;
// - structures: 1.05 -> .82 of max HP in the core (a facility at full health survives on ~18 %, a damaged one falls),
//   headquarters .9 -> .72; fortified structures (bunkers, forts, the silo, AA, the HQ) take `hardened` (x .7) of that;
// - fallout: `fallout` seconds of contamination within `falloutRadius` of ground zero, hurting hostile ground troops
//   (`falloutDps` of their max HP a second, fading out); armour shrugs most of it off, infantry suffer.
// R26 (feedback 2026-12-18, user: "50% more expensive and 50% more damaging. Two missiles should wipe a base
// completely"): cost 1440 / 1140 -> 2160 / 1710; unit damage 1500 -> 2250. Structures are not a flat x1.5 (that would
// erase the headquarters with one warhead): `structure` .82 -> .95 (a facility in the core keeps 5 %), `hq` .72 -> .85
// (the command centre survives one warhead on 15 % and dies to the second even after ~70 % of repairs), `hardened`
// .7 -> .85 (a fortified piece in the core keeps 19 %). `core` 3.2 -> 4.2 so the whole base (ring parcels at ~2,
// perimeter positions at 3-3.7) takes the full blast, `radius` 7.5 -> 9 for the wider blast. Two warheads leave 0 HP on
// every structure of a tier III base (test/nuke-two-strikes-2026-12-18.test.js).
// pacing (2026-12-22, docs/balance/ECONOMY_PACING.md): the same total price (3,870, still 1.5x the 0.11 missile) moved
// toward energy, 2160 / 1710 -> 1800 / 2070, and the silo 750 / 500 -> 680 / 570. In 64 AI-only matches materials ran out
// (a median stock of 400-550 all match) while energy piled up (2,000 at minute 35, 4,300 left at the end), so a missile
// meant 1.5 minutes of every material an AI made; players banked both (telemetry: 4-11k materials, 4-9k energy at
// minutes 40-55). The strategic weapon now draws on the late game's spare energy instead of starving the army.
export const MISSILE_PROJECT = { cost: cost(1800, 2070), time: 120, range: 58, radius: 9, core: 4.2, damage: 2250,
  structure: .95, hq: .85, hardened: .85, edge: .1, falloff: 1.6, flightBase: 14, flightPerUnit: .2, decide: .6,
  fallout: 60, falloutRadius: 4.2, falloutDps: .012 };
/** Seconds a strategic missile flies `d` world units (the warning its target gets). */
export const nukeFlight = (d, m = MISSILE_PROJECT) => m.flightBase + d * m.flightPerUnit;
/** Share of the full strategic blast `d` world units from ground zero: 1 in the core, `edge` at the rim, 0 beyond. */
export function nukeFalloff(d, m = MISSILE_PROJECT) {
  if (d <= m.core) return 1;
  if (d > m.radius) return 0;
  const t = (d - m.core) / (m.radius - m.core);
  return m.edge + (1 - m.edge) * (1 - t) ** m.falloff;
}
// A new base keeps this distance (world units) from every other base site, and 3.5 from outposts.
export const NEW_BASE_GAP = 5;
// Terrain works (command `terrain`): engineers reshape ground in your own territory or on neutral ground (W2,
// 2026-11-17: `neutral`; never another player's territory). A legacy single-point order
// reshapes the 7 hexes around the point for `cost` / `time`; a brush stroke (`points` + `radius` 0..maxRadius) covers
// every hex within `radius` of the stroke (at most maxHexes) and costs `cost` / `time` per 7 hexes (minimum minCost).
export const TERRAIN_WORKS = { ops: ['raise', 'lower', 'flatten', 'smooth'], cost: cost(60), time: 6, step: .06, min: .02, max: .5,
  maxRadius: 2, maxHexes: 60, minCost: 10, neutral: true,
  // 2026-11-20 (terrain tool height): raise / lower by 1..maxAmount steps in one order; price and time scale with it
  maxAmount: 4,
  desc: 'Engineers raise, lower, flatten or smooth the ground in your territory or on neutral ground: drag a brush stroke across visible open ground (never water, never into mountains). The cost grows with the hexes painted.' };

// (0.8.1, user: the Decisive Domination rule (W2, 2026-11-16: 65 % of the headquarters with 2.5x the army for 90 s from
// minute 18) is removed; matches end by elimination or territorial control, and the AI closes matches out itself.)

export function actionDefinitions(base) {
  // per unit type, the steepest slope it climbs in degrees (actionNavigation MAX_SLOPE_DEG by movement class; null for
  // aircraft), for the client's hover card. Set here, at call time: actionNavigation imports this module.
  for (const d of Object.values(ACTION_UNITS)) d.maxSlope = d.air ? null : MAX_SLOPE_DEG[d.move] ?? null;
  return {
    W: base.W, H: base.H, TERRAIN: base.TERRAIN, ROAD_TYPES: base.ROAD_TYPES, DIFFICULTY: base.DIFFICULTY,
    CIV_COLORS: base.CIV_COLORS, STANCES: base.STANCES, FORMATIONS: base.FORMATIONS, WEAPON_KEYS: base.WEAPON_KEYS,
    AGES: TIERS, TECHS: ACTION_UPGRADES, CITY_DEFENSES, WALLS, GOODS: ACTION_RESOURCES, GOOD_NAMES: { materials: 'Materials', energy: 'Energy' },
    RULESET: { id: 'action-v2', ringVersion: 1, cancelConstruction: true, upgradeLines: false, cancelResearch: true, placementSnap: 2, slots: [3, 5, 7], commandCapacity: [80, 120, 160], fieldConstruction: 'engineers', engineerRequired: false,
      autoEngineers: [...ENGINEERS_BY_TIER], territoryBuild: true,
      // 2026-11-20 base menu rework (BASE_MENU_REWORK.md): per-building unit upgrades, building levels with veterancy,
      // engineer upgrades, perimeter turret paths, the centre turret; repairs are automatic (no repair
      // command); production runs in the order queued
      baseMenu: 2, repairButtons: false, productionOrder: 'queued', engineerUpgrades: ENGINEER_UPGRADES, perimeterPaths: PERIMETER_PATHS,
      perimeterCost: PERIMETER_COST, perimeterTime: PERIMETER_TIME, perimeterPost: PERIMETER_POST, perimeterGain: PERIMETER_LEVEL_GAIN, centreTurret: CENTRE_TURRET, kit: KIT,
      terrain: TERRAIN_WORKS, influence: DEFENSE_INFLUENCE, capture: CAPTURE, garrison: GARRISON, infrastructure: INFRASTRUCTURE,
      // 2026-11-19 (client hover card: "slopes needed for pathfinding"): steepest climbable gradient (rise over run) per
      // movement class, wide-river flow, and who wades; read live from the navigation so the card never goes stale
      mobility: { maxGradient: { ...MAX_GRADIENT }, wadeInfantry: true, wideRiverNeedsBridge: ['wheeled', 'tracked'],
        // HILLS_MOUNTAINS (2026-11-19): mountains and peaks are walls for every ground class; infantry climb hills slower
        impassableTerrain: ['mountain', 'peak'], hillPace: { ...HILL_PACE } } },
    BUILDINGS: ACTION_BUILDINGS, UNITS: ACTION_UNITS, ABILITIES, RUIN_TYPES, OUTPOST_TYPES, MISSILE: MISSILE_PROJECT,
  };
}
