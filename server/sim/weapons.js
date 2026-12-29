// Weapon profiles: how each unit (and armed building) fires, what reaches the target, and what
// it does on arrival. Combat resolution reads these; the client renders the matching effects.
//
// mode: 'hitscan'   resolves on the firing tick (rifles, machine guns): one aggregated volley,
//                   rendered as several tracers.
//       'projectile' an authoritative projectile flies for `flight` seconds; damage on impact.
// arc:  true for indirect fire (mortars, howitzers): no line of fire needed, high trajectory.
// blast: hex radius of area damage (0 = the target only); falloff applies to the ring.
//
// targets: what the weapon can engage at all. Targeting checks these classes, never a unit's
//   other numbers: a ground-only cannon cannot shoot an aircraft.
//     'ground'  units on the ground and structures
//     'air'     any aircraft
//     'lowair'  only low-flying aircraft (helicopters and drones)
//     'missile' strategic missiles (interception)
// airMul / groundMul: effectiveness against that class (default 1).
// airburst: the round bursts in the air near its target (anti-aircraft volleys); never craters.
export const WEAPONS = {
  carbine:  { name: 'Carbines',       mode: 'hitscan', cooldown: 1.5, burst: 2, supp: 5,  vsArmor: 0.5, tracer: 'light', targets: ['ground'] },
  rifle:    { name: 'Rifles',         mode: 'hitscan', cooldown: 1.8, burst: 3, supp: 8,  vsArmor: 0.35, tracer: 'light', targets: ['ground'] },
  smg_team: { name: 'Assault rifles', mode: 'hitscan', cooldown: 1.4, burst: 4, supp: 10, vsArmor: 0.6, tracer: 'light', targets: ['ground'] },
  mg:       { name: 'Machine gun',    mode: 'hitscan', cooldown: 1.6, burst: 6, supp: 16, vsArmor: 0.4, tracer: 'heavy', targets: ['ground'] },
  mg_light: { name: 'Light machine gun', mode: 'hitscan', cooldown: 1.8, burst: 4, supp: 12, vsArmor: 0.3, tracer: 'light', targets: ['ground'] },
  autocannon:{ name: 'Autocannon',    mode: 'hitscan', cooldown: 1.6, burst: 4, supp: 14, vsArmor: 0.9, tracer: 'heavy', targets: ['ground', 'lowair'], airMul: 0.5 },
  flak:     { name: 'Flak',           mode: 'hitscan', cooldown: 1.2, burst: 5, supp: 6,  vsArmor: 0.7, tracer: 'flak', targets: ['air', 'ground'], airMul: 4.5, groundMul: 0.6, missileDefense: true },
  airburst: { name: 'AA guns',        mode: 'projectile', cooldown: 1.6, flight: 0.55, blast: 0, supp: 0, vsArmor: 1, he: 0, impact: 'airburst', airburst: true, burst: 4, targets: ['air'], airMul: 1.5, missileDefense: true },
  aam:      { name: 'Air-to-air missiles', mode: 'projectile', cooldown: 2.0, flight: 0.5, blast: 0, supp: 4, vsArmor: 1, he: 0.3, impact: 'missile', guided: true, targets: ['air', 'ground'], airMul: 1.4, groundMul: 0.25 },
  bombs:    { name: 'Bombs',          mode: 'projectile', arc: true, cooldown: 3.0, flight: 0.9, blast: 1, falloff: 0.5, supp: 34, vsArmor: 1.1, he: 1.8, impact: 'artillery', salvo: 2, targets: ['ground'] },
  warhead:  { name: 'Warhead',        mode: 'projectile', cooldown: 1, flight: 0.3, blast: 1, falloff: 0.35, supp: 24, vsArmor: 1.2, he: 1.2, impact: 'missile', targets: ['ground'] },
  cannon:   { name: 'Tank cannon',    mode: 'projectile', cooldown: 2.2, flight: 0.35, blast: 0, supp: 12, vsArmor: 1.2, he: 0.4, impact: 'cannon', targets: ['ground'] },
  fortgun:  { name: 'Fortress guns',  mode: 'projectile', cooldown: 2.4, flight: 0.5, blast: 0, supp: 14, vsArmor: 1.0, he: 0.5, impact: 'cannon', targets: ['ground'] },
  mortar:   { name: 'Mortar',         mode: 'projectile', arc: true, cooldown: 3.0, flight: 1.6, blast: 1, falloff: 0.4, supp: 22, vsArmor: 0.5, he: 1, impact: 'mortar', targets: ['ground'] },
  howitzer: { name: 'Howitzer',       mode: 'projectile', arc: true, cooldown: 3.5, flight: 2.4, blast: 1, falloff: 0.5, supp: 30, vsArmor: 0.8, he: 1.6, impact: 'artillery', targets: ['ground'] },
  missile:  { name: 'Guided missiles',mode: 'projectile', cooldown: 4.0, flight: 1.4, blast: 1, falloff: 0.3, supp: 26, vsArmor: 1.3, he: 1.2, impact: 'missile', guided: true, targets: ['ground'] },
  rockets:  { name: 'Rocket pods',    mode: 'projectile', cooldown: 2.4, flight: 0.6, blast: 0, supp: 18, vsArmor: 1.1, he: 0.6, impact: 'rocket', salvo: 3, targets: ['ground'] },
  // field guns: direct-fire anti-tank guns (flat trajectory, line of fire needed), strongest against
  // hard targets and vehicles; their high-explosive shells still hurt infantry less
  atgun:    { name: 'Field gun',      mode: 'projectile', cooldown: 2.6, flight: 0.3, blast: 0, supp: 14, vsArmor: 1.6, he: 0.45, impact: 'cannon', targets: ['ground'] },
  drone_strike: { name: 'Loitering munitions', mode: 'projectile', cooldown: 2.0, flight: 0.8, blast: 0, supp: 16, vsArmor: 1.2, he: 0.5, impact: 'rocket', guided: true, targets: ['ground'] },
};

// Which weapon each unit type carries (civilian units carry none).
export const UNIT_WEAPON = {
  // engineers are non-combat: they repair and build, and carry no weapon
  scout_buggy: 'mg', militia: 'carbine', rifle_squad: 'rifle', special_forces: 'smg_team', exo_infantry: 'smg_team',
  mortar_team: 'mortar', armored_car: 'mg', field_gun: 'atgun', mech_infantry: 'autocannon', tank: 'cannon', autonomous_tank: 'cannon',
  sp_artillery: 'howitzer', helicopter: 'rockets', missile_battery: 'missile', air_defense: 'flak',
  fighter: 'gau8', bomber: 'bombs', oneway_drone: 'drone_charge',   // R31: was 'warhead'
  jet_fighter: 'aam',   // 2026-12-19: the fighter jet (airSuperiority.js); the strike swarm's 'drone_strike' stays a profile so weapon indices hold
};
export const BUILDING_WEAPON = { town: 'mg', bunker: 'mg', fort: 'fortgun', camp: 'rifle', guard_post: 'mg_light', aa_battery: 'airburst' };

// Append new profiles so historical event indices remain stable.
WEAPONS.pistol = { name: 'Defensive pistol', mode: 'hitscan', cooldown: 1.4, burst: 1, supp: 1, vsArmor: .08, tracer: 'light', targets: ['ground'] };
// The Warthog's 30 mm rotary cannon: ground targets only, strongest against armour. In the action RTS
// it fires during strafing runs (actionFlight.js): a one-second burst whose impacts walk along the
// aircraft's ground track; the legacy ruleset resolves it as a heavy hitscan burst.
WEAPONS.gau8 = { name: '30 mm rotary cannon', mode: 'hitscan', cooldown: 2.4, burst: 10, supp: 30, vsArmor: 1.3, he: 0.4, tracer: 'heavy', targets: ['ground'] };
// 2026-11-20: a tank's coaxial machine gun (def.coax, actionCombat.coaxStep): a secondary that fires on its own cooldown at
// infantry near the tank. Unit cooldown and damage come from def.coax; this profile sets the burst and kill cap.
WEAPONS.coax = { name: 'Coaxial machine gun', mode: 'hitscan', cooldown: 1.2, burst: 5, supp: 14, vsArmor: 0.2, tracer: 'heavy', targets: ['ground'], packKills: 4 };
// 2026-12-14 (blight-server, docs/balance/BLIGHT_HORDE.md): the flamethrowers (since R47 the rifle squad's flame troopers). A short hitscan burst whose
// `cone` (half-angle, radians) also burns what else stands in it (flames.js) and, in a match with the Blight, leaves the
// ground burning for `burn` s (Blight packs steer round it and lose bodies in it). Against a Blight pack a burst kills
// at most `packKills` bodies (hordePacks.packKillCap); `flame` marks it for trench rules (fieldcraft: flame beats trenches).
// R31 (2026-12-18): the one-way drone's shaped charge. It detonates where the drone dives in (near-instant flight); the
// drone is spent (actionCombat.fire, def.kamikaze). Penetrates like a top-attack munition.
WEAPONS.drone_charge = { name: 'Shaped charge', mode: 'projectile', cooldown: 1, flight: .05, blast: .5, falloff: .4, supp: 22, vsArmor: 1.3, he: 1, impact: 'missile', targets: ['ground'], pen: 18 };
// R42 (2026-12-18, user: "the autonomous tank should have a railgun that has a clear firing with a blue blast when it
// fires. it should fire slower but do more damage"): a hypervelocity slug, effectively instant, armour-piercing (pen 32
// beats any hull at any facing), no blast. The tank charges it first (def.charge, actionCombat.fire: a 'charge' event).
WEAPONS.railgun = { name: 'Railgun', mode: 'projectile', cooldown: 6.4, flight: .04, blast: 0, supp: 20, vsArmor: 1.4, he: .3, impact: 'cannon', targets: ['ground'], pen: 32 };
UNIT_WEAPON.autonomous_tank = 'railgun';   // was 'cannon'
// R30 (2026-12-18, user: missile truck -> "a HIMARS-style launcher"): an unguided long-range rocket. It flies a high
// arc (arc: no line of fire, no lead) to the point the target stood on at launch, so a building or a set-up gun is hit
// and a moving vehicle drives out from under it; `moving` scales the blast on units moving when it lands. Interceptable
// like the old guided round (actionCombat MISSILE_DEFENSE.tactical). The IFV's ATGM keeps the 'missile' profile.
WEAPONS.himars = { name: 'Guided rockets', mode: 'projectile', arc: true, cooldown: 4.8, flight: 2.2, blast: 1.1, falloff: .3, supp: 28, vsArmor: .9, he: 1.4, impact: 'missile', targets: ['ground'], moving: .45, ripple: .7 };
// airhimars (2026-12-20, user: "the ripple between rockets should be deliberate"): an Extra Salvo's extra rockets leave the pod
// `ripple` seconds apart (actionCombat.fire: projectile delay), not all in the same tick; each still does full damage
UNIT_WEAPON.missile_battery = 'himars';   // was 'missile'
WEAPONS.flamer = { name: 'Flamethrowers', mode: 'hitscan', cooldown: 1.7, burst: 6, supp: 24, vsArmor: 0.2, tracer: 'flame', targets: ['ground'], cone: .42, burn: 6, packKills: 6, flame: true };
// 2026-12-12 armour facing (combat agent, vehicleBehaviour.js): penetration against a vehicle's armour at the facing
// the round strikes (front / side / rear / top). Small arms never penetrate an MBT and visibly bounce; the autocannon
// defeats light hulls and the flanks of carriers; anti-tank guns, launchers and missiles defeat an MBT's front most of the
// time and its sides always; top attack (artillery, aircraft) meets the thin roof. Read docs/balance/DESIGN.md §Armour.
const PEN = { pistol: 0, carbine: 1, rifle: 1, smg_team: 2, mg_light: 2, mg: 3, coax: 3, flak: 4, airburst: 4, mortar: 3,
  autocannon: 8, howitzer: 8, flamer: 1, aam: 10, rockets: 12, gau8: 12, bombs: 14, fortgun: 15, cannon: 16, atgun: 22, drone_strike: 18,
  warhead: 20, missile: 22 };
// 2026-12-12 round 2: atgun 19 -> 22. A tank angles its hull 25° off its target, so AT teams spread across a front strike
// its glacis at 25-50° (16.6-22.5 effective): at 19 most of those rounds bounced and six AT teams lost to two MBTs (combat-sim).
// At 22 the angled glacis is still beaten nearly always; only the obliquity-capped edge of the arc (50°) bounces half
for (const [k, pen] of Object.entries(PEN)) if (WEAPONS[k]) WEAPONS[k].pen = pen;
export const WEAPON_KEYS = Object.keys(WEAPONS);
export const weaponOf = (unitType) => WEAPONS[UNIT_WEAPON[unitType]] || null;

// Armoured targets resist small arms; anti-armour weapons do full damage to them.
export const ARMORED = new Set(['wheeled', 'tracked']);

// Effectiveness of a weapon against a target definition: 0 when the weapon cannot engage it.
//   targetDef.air with alt 'low' (helicopters, drones, the Warthog) or 'high' (bombers)
export function weaponVs(wk, targetDef) {
  const w = WEAPONS[wk]; if (!w || !targetDef) return 0;
  if (targetDef.air || targetDef.lowair) {   // mire2: the Mire Swarm (hordeDefs lowair) is a low flier to every weapon
    if (w.targets.includes('air')) return w.airMul || 1;
    if (w.targets.includes('lowair') && targetDef.alt !== 'high') return w.airMul || 1;
    return 0;
  }
  return w.targets.includes('ground') ? w.groundMul || 1 : 0;
}
// 2026-12-19 (user: "Reduce the damage of AA across the game, it should do 1/3 the damage it currently [does], basically
// one shots all"): dedicated anti-aircraft fire (flak vehicles and batteries, AA guns, city AA, perimeter AA turrets) deals a
// third of its old damage to aircraft. airMul is left alone because the AI reads it to classify AA units (constants.js .aa).
export const AA_WEAPONS = new Set(['flak', 'airburst']);
export const AA_DAMAGE = .3;   // aircombat (2026-12-28): .3 (was 1 / 3): the small AA missiles hit a little lighter than the flak did
export const canInterceptMissiles = (wk) => !!WEAPONS[wk]?.missileDefense;
// 2026-12-19 (feedback follow-up): the technical (a pickup with a pintle machine gun in the bed) fires the armoured car's
// machine gun; its edge against infantry is the unit's own vsInfantry (actionDefinitions.js), so every machine-gun rule
// (small-arms armour, the trench and fortification classes, fire at low aircraft) applies to it unchanged.
UNIT_WEAPON.technical = 'mg';
// ---- Counters pass (2026-12-20, user: "increase the rock beats paper balancing on units"; "every unit should have a weakness
// or multiple ... the AT units are super strong with basically no weakness"; docs/feedback/2026-12-18/progress/counters.md).
// vsInf: the weapon's effectiveness against infantry (actionCombat.damageActionTarget; default 1), the infantry twin of
// vsArmor. High-explosive shells shred men in the open; anti-tank rounds, top-attack charges and rocket pods are wasted on them.
//   mortar 2.2 (was 1: a mortar team lost to every infantry type at equal cost, even holding its ground at range)
//   howitzer 1.6 (SP gun, artillery emplacement; 1.4 in round 1); atgun .3 (was the hard-coded .58 in actionCombat: AT squads and field
//   guns barely scratch infantry); drone_charge .5; rockets .4 (helicopters hunt vehicles, not squads: they beat every infantry type 12/12 once small arms stopped
//   reaching them; now a helicopter over infantry is a slow stand-off)
for (const [k, v] of Object.entries({ mortar: 2.2, howitzer: 1.6, atgun: .3, drone_charge: .5, rockets: .4 })) WEAPONS[k].vsInf = v;
//   drone_charge vsArmor 1.3 -> 2.2 against tracked hulls: a one-way drone flight is a top-attack anti-armour munition (it lost
//   to tanks 11/12 at equal cost). vsLight (new: wheeled hulls, actionCombat) keeps the old 1.3, so the AA vehicle still wins.
WEAPONS.drone_charge.vsArmor = 2.2;
WEAPONS.drone_charge.vsLight = 1.3;
//   flak groundMul .6 -> .35: the AA vehicle is the air answer and nothing else (it beat rifle squads 12/12 at equal cost)
WEAPONS.flak.groundMul = .35;
// counters pass, round 2 (2026-12-21, coordinator: "the autonomous tank has no real weakness"): the railgun's slug
// over-penetrates light wheeled hulls (field guns, armoured cars, trucks): vsLight .45, so a battery of field guns is no
// longer one gun a shot. Against tanks and IFVs (tracked) it keeps vsArmor 1.4.
WEAPONS.railgun.vsLight = .45;
// ---- aircombat (2026-12-28, user: "All AA should launch small missiles that are fast, but easily avoided with flares or
// chaff and should do less damage and fire slower"). Every anti-aircraft gun became a launcher of small, fast guided
// missiles: the mobile air defence ('flak': twin launch boxes, infrared seekers), the AA Battery and the headquarters' AA
// umbrella ('airburst': radar-guided SAMs) and the perimeter AA turret ('flak'). Each round is a server projectile (actionCombat
// .projectile) that tracks its aircraft and is answered at launch by the aircraft's countermeasures (countermeasures.js:
// flares against infrared seekers, chaff against radar): a fooled missile veers onto the decoys and bursts harmlessly.
// They engage aircraft only (the AA vehicle's flak no longer shoots at the ground; it was weak there anyway, groundMul .35).
// Slower: the vehicle fires every 1.8 s (was 1.2; 2.4 let a lone helicopter beat AA at equal value in tools/counter-matrix), the battery every 3 s (was 1.6). Damage per hit: AA_DAMAGE above.
// `seeker` picks the decoy an aircraft answers with (client: flares or a chaff cloud); `aaMissile` marks the small AA round.
Object.assign(WEAPONS.flak, { name: 'AA missiles', mode: 'projectile', cooldown: 1.8, burst: 1, flight: .28, blast: 0, supp: 0, he: .2,
  impact: 'missile', guided: true, targets: ['air'], seeker: 'ir', aaMissile: true });
Object.assign(WEAPONS.airburst, { name: 'SAM missiles', cooldown: 3, burst: 1, flight: .3, impact: 'missile', guided: true, airburst: false,
  seeker: 'radar', aaMissile: true });
WEAPONS.aam.seeker = 'ir';   // the fighter jet's missiles (and the SAM Launcher's, actionUnitUpgrades.sam: radar)
// aabal (2026-12-28, user: "Should anti-air counter bombers harder, for example with more range against them? Yes, AA
// should still win 50%"). Every AA missile launcher (mobile air defence, perimeter AA turret, AA Battery, headquarters AA)
// can reach bomberReach further against a bomber, so it locks on while the bomber is still lining up its straight run;
// helicopters, jets, the Warthog and drones are always engaged at the normal range (actionCombat.attackRange / acquire).
// BOMBER_REACH is 0 for now: the "bomber wins 67%" behind the request was a 6-seed run of tools/counter-matrix.mjs that
// does not reproduce. Over 60 seeds equal-value mobile AA already beats bombers 52% / 46% / 71% (budgets 3000 / 4000 /
// 6000), and 75% at the default budget 1500, where the 2 bombers are worth 31% more than the 4 AA. 1.6 gives
// 63% / 55% / 72% and 83%. docs/feedback/2026-12-28b/progress/aabal.md.
export const BOMBER_REACH = 0;
WEAPONS.flak.bomberReach = BOMBER_REACH;
WEAPONS.airburst.bomberReach = BOMBER_REACH;
