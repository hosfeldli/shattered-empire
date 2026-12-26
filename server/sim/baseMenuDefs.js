// Base menu rework (2026-11-20, docs/gameplay-overhaul/BASE_MENU_REWORK.md): the data tables of the per-building
// upgrades. No imports (actionDefinitions re-exports them and sends them to clients). Every upgrade is a mechanic with a
// visual (`kit`: the equipment bit drawn by the client, unit record extra[7]; bits 24-25 carry the highest level owned,
// bits 2-3 the squad's flame troopers, R47).

const r5 = (v) => Math.round(v / 5) * 5;
export const KIT = { reactive: 2, grenades: 32, rockets: 64, armour: 128, smoke: 512, camo: 1024, mast: 2048, exhaust: 4096,
  tools: 8192, ammo: 16384, flares: 32768, pods: 65536, hardpoints: 262144,   // 131072 (the engineers' car) retired 2026-12-19
  // R49 (2026-12-18): flame tanks (rifle squad, the men in bits 2-3), optics/scopes, slat or spaced armour, missile rails, entrenching tools
  flame: 524288, optics: 1048576, slat: 2097152, atgm: 4194304, dig: 8388608 };
export const KIT_TIER_SHIFT = 24, KIT_FLAME_SHIFT = 2;   // flame troopers in bits 2-3 (free low bits: the record stays 4 varint bytes)
const AT_WEAPONS = ['cannon', 'atgun', 'missile', 'rockets', 'drone_strike', 'warhead', 'gau8'];
const AA_WEAPONS = ['flak', 'airburst', 'aam', 'autocannon'];

// R49 (2026-12-18, docs/balance/UPGRADES.md): every unit has FOUR upgrade lines of three levels, bought per building
// (b.ug[unit] = [level of line 0..3]). A level's object is that line's whole effect at that level (`d`: the player-facing
// text; the rest: mechanics merged into the unit's u.mods by actionUnitUpgrades.lineMods). Mechanic keys:
//   range / vision (+hexes), detect (hidden-unit detection radius), rof (reload x), hp (max health x), speed (pace x: no line
//   sets it since the engineers' car went, 2026-12-19), fuel (endurance x), setup (set-up time x), minRange (dead zone x), extra (+projectiles per
//   attack), blast (blast radius x), shell (a blast radius for a weapon that has none), suppOut (suppression inflicted x),
//   supp (suppression taken x), crew (men needed to work a team weapon at full rate), tandem (defeats reactive armour),
//   pierce (over-penetration share), silent (firing keeps Infiltrate), steady / build / trench / underFire / fieldBuild (engineers);
//   res { small, at, rocket, blast, air, flame }: incoming damage x by weapon class; vs { inf, armour, bldg, air, drone }:
//   outgoing damage x by target class (ammunition types); terr { forest, hills, marsh }: pace x in that terrain;
//   secondaries: flame { men, reach, burn } (flame troopers in the squad), grenade { damage, cooldown, radius, reach, n,
//   cover }, snipe { damage, cooldown, reach }, charge { damage, cooldown, reach, armour }, atgm { damage, cooldown, range },
//   sam { damage, cooldown, range }, rocket { damage, cooldown, range } (aircraft), coax { atk, range, cooldown };
//   passives: camo { delay, ambush }, smoke { cooldown, seconds, wide, at }, sprint { mult, seconds, cooldown },
//   regen { rate, wait, combat }, aura { rate, radius, men }, resupply { radius, rof }, reactive { cut, cooldown },
//   flares { cooldown }, dig { delay, blast, small, supp }.
// `kit`: the equipment bit the client draws for the line (0: nothing visible); `w`: price weight (default 1).
const line = (key, name, kit, desc, t, w = 1) => ({ key, name, kit, desc, t, w });
const SMOKE = (cooldown, seconds, wide, at) => ({ smoke: { cooldown, seconds, wide, at } });
export const UNIT_UPGRADE_LINES = {
  // ---- Barracks ----
  rifle_squad: [
    line('flame', 'Flamethrowers', KIT.flame, 'Men of the squad carry a flamethrower on their back as well as their rifle: a short cone that burns everything in it and sets the ground alight (the Blight will not cross it). The whole squad keeps firing its rifles; the flamers are an extra weapon on their own cooldown when a target is close.', [
      { d: 'One flame trooper joins the squad (reach 1.9, the ground burns 6 s).', flame: { men: 1, reach: 1.9, burn: 6 } },
      { d: 'Two flame troopers; reach 2.1, burning 7 s.', flame: { men: 2, reach: 2.1, burn: 7 } },
      { d: 'Three flame troopers; reach 2.4, burning 9 s.', flame: { men: 3, reach: 2.4, burn: 9 } }], 1.45),   // flame2: 1.3 -> 1.45 (the rifles now keep full strength)
    line('grenades', 'Grenades', KIT.grenades, 'Thrown frag grenades: a short-range blast against bunched infantry and, from level II, into cover.', [
      { d: 'One grenade every 9 s at infantry within 1.7 (blast 0.45).', grenade: { damage: 16, cooldown: 9, radius: .45, reach: 1.7, n: 1, cover: 0 } },
      { d: 'Two grenades a throw, also into bunkers, garrisons and trenches; every 8 s.', grenade: { damage: 16, cooldown: 8, radius: .5, reach: 1.9, n: 2, cover: 1 } },
      { d: 'Three grenades a throw, blast 0.6, every 6 s.', grenade: { damage: 18, cooldown: 6, radius: .6, reach: 2.1, n: 3, cover: 1 } }]),
    line('dig', 'Entrenching Tools', KIT.dig, 'Shovels and sandbags: a squad that holds still digs in, and keeps the bonus until it moves.', [
      { d: 'Shell scrapes after 10 s halted: blast damage x0.75.', dig: { delay: 10, blast: .75, small: 1, supp: 1 } },
      { d: 'Sandbagged scrapes after 7 s: blast x0.7 and small arms x0.85.', dig: { delay: 7, blast: .7, small: .85, supp: 1 } },
      { d: 'Foxholes after 4 s: blast x0.6, small arms x0.8, suppression x0.6.', dig: { delay: 4, blast: .6, small: .8, supp: .6 } }]),
    // 2026-12-23: Marksman restored (the user: MANPADS in its place would break infantry pushes); the MANPADS line is retired.
    line('marksman', 'Marksman', KIT.optics, 'A designated marksman with a scoped rifle.', [
      { d: 'The squad reaches 0.35 further.', range: .35 },
      { d: 'Aimed shot: every 10 s he drops one man up to 1.2 beyond rifle range.', range: .35, snipe: { damage: 14, cooldown: 10, reach: 1.2 } },
      { d: 'Scope and spotter: +0.6 reach, +0.8 sight, an aimed shot every 7 s.', range: .6, vision: .8, snipe: { damage: 18, cooldown: 7, reach: 1.4 } }]),
  ],
  anti_armor: [
    line('camo', 'Ghillie Camouflage', KIT.camo, 'Hidden from sight once still and silent (only detection reveals it).', [
      { d: 'Hidden after 5 s still and silent.', camo: { delay: 5 } },
      { d: 'Hidden after 4 s; its first shot from hiding hits x1.25.', camo: { delay: 4, ambush: 1.25 } },
      { d: 'Shoot and vanish: hidden again 2 s after firing; ambush x1.35.', camo: { delay: 2, ambush: 1.35 } }]),
    line('tandem', 'Tandem Warheads', KIT.ammo, 'Better rockets for the launchers.', [
      { d: 'A precursor charge: its hits ignore reactive armour tiles.', tandem: 1 },
      { d: 'Top-attack mode: strikes the thin roof, x1.15 against armour.', tandem: 1, vs: { armour: 1.15 } },
      { d: 'Dual-purpose HEAT-frag: also x1.6 against infantry.', tandem: 1, vs: { armour: 1.15, inf: 1.6 } }]),
    line('optics', 'Thermal Sights', KIT.optics, 'Sights for the launchers.', [
      { d: 'Long-range sight: +0.3 reach.', range: .3 },
      { d: 'Thermal imaging: +0.8 sight, detects hidden units within 2.5.', range: .3, vision: .8, detect: 2.5 },
      { d: 'Laser rangefinder: +0.55 reach, detection 3.', range: .55, vision: 1, detect: 3 }]),
    line('crew', 'Spare Launchers', KIT.rockets, 'More tubes than gunners.', [
      { d: 'Full rate of fire down to two men (was three).', crew: 2 },
      { d: 'Reload drills: reload x0.85.', crew: 2, rof: .85 },
      { d: 'Every man carries a launcher: full rate to the last man, reload x0.75.', crew: 1, rof: .75 }]),
  ],
  mortar_team: [
    line('bombs', 'Heavy Bombs', KIT.ammo, 'Heavier mortar bombs.', [
      { d: 'Blast x1.2.', blast: 1.2 },
      { d: 'Pinning barrage: blast x1.25 and suppression x1.6 on every squad caught.', blast: 1.25, suppOut: 1.6 },
      { d: 'Delay fuzes: blast x1.4 and x1.35 against structures.', blast: 1.4, suppOut: 1.6, vs: { bldg: 1.35 } }]),
    line('setup', 'Quick Setup', 0, 'Crew drills for laying the tube.', [
      { d: 'Sets up in 60% of the time.', setup: .6 },
      { d: 'Sets up in 40%; reload x0.9.', setup: .4, rof: .9 },
      { d: 'Fires a second after halting; reload x0.8.', setup: .25, rof: .8 }]),
    line('observer', 'Forward Observer', 0, 'A spotter with a radio who calls the fire.', [
      { d: '+1 sight.', vision: 1 },
      { d: 'Called fire: +1 reach.', vision: 1, range: 1 },
      { d: 'Rangefinder: +1.8 reach, detects hidden units within 3.', vision: 1.5, range: 1.8, detect: 3 }]),
    line('crew', 'Dispersed Crew', 0, 'The crew works the tube from separate pits.', [
      { d: 'Blast damage x0.7.', res: { blast: .7 } },
      { d: 'Stays on the tube under fire: suppression x0.6.', res: { blast: .7 }, supp: .6 },
      { d: 'One man works the tube at full rate; blast x0.6.', res: { blast: .6 }, supp: .5, crew: 1 }]),
  ],
  special_forces: [
    line('armour', 'Body Armour', KIT.armour, 'Plate carriers: they keep firing under fire.', [
      { d: 'Small arms x0.8, suppression x0.6.', res: { small: .8 }, supp: .6 },
      { d: 'Fire-retardant suits: small arms x0.7, flame x0.6, suppression x0.45.', res: { small: .7, flame: .6 }, supp: .45 },
      { d: 'Blast inserts: small arms x0.6, flame x0.5, blast x0.75, suppression x0.3.', res: { small: .6, flame: .5, blast: .75 }, supp: .3 }]),
    line('charges', 'Demolition Charges', KIT.grenades, 'Satchel charges planted at close range.', [
      { d: 'A satchel charge against a structure within 1.1, every 20 s.', charge: { damage: 70, cooldown: 20, reach: 1.1, armour: 0 } },
      { d: 'Also against vehicles; every 16 s.', charge: { damage: 80, cooldown: 16, reach: 1.1, armour: 1 } },
      { d: 'Shaped charges: 110 damage, reach 1.3, every 12 s.', charge: { damage: 110, cooldown: 12, reach: 1.3, armour: 1 } }]),
    line('stealth', 'Silenced Weapons', KIT.camo, 'Camouflage and suppressors.', [
      { d: 'Hidden after 4 s still and silent.', camo: { delay: 4 } },
      { d: 'Suppressors: firing no longer ends Infiltrate.', camo: { delay: 4 }, silent: 1 },
      { d: 'Hidden after 3 s; first shot from hiding x1.4.', camo: { delay: 3, ambush: 1.4 }, silent: 1 }]),
    line('recon', 'Night Vision', KIT.optics, 'Night-vision goggles and optics.', [
      { d: '+1 sight.', vision: 1 },
      { d: 'Detects hidden units within 3.', vision: 1, detect: 3 },
      { d: 'Night optics: +0.4 reach, detection 3.5.', vision: 1.5, detect: 3.5, range: .4 }]),
  ],
  // ---- Vehicle Works ----
  armored_car: [
    line('smoke', 'Smoke Launchers', KIT.smoke, 'Smoke dischargers: a screen that hides it and blocks sight through it.', [
      { d: 'Fires a smoke screen when below 70% health (every 45 s).', ...SMOKE(45, 7, 0, .7) },
      { d: 'Fires at the first hit (below 90%), every 35 s.', ...SMOKE(35, 9, 0, .9) },
      { d: 'A wide screen over the hexes around it, every 25 s.', ...SMOKE(25, 11, 1, .9) }]),
    line('tyres', 'Off-road Tyres', 0, 'Tyres and suspension for broken ground.', [
      { d: 'Forest pace x1.3.', terr: { forest: 1.3 } },
      { d: 'Hills pace x1.3 as well.', terr: { forest: 1.3, hills: 1.3 } },
      { d: 'Run-flats: marsh pace x1.5.', terr: { forest: 1.35, hills: 1.35, marsh: 1.5 } }]),
    line('hmg', 'Heavy Machine Gun', 0, 'A .50-calibre gun on the roof ring.', [
      { d: 'Armour-piercing rounds: x1.6 against vehicles.', vs: { armour: 1.6 } },
      { d: 'AA mount: x2 against helicopters and drones.', vs: { armour: 1.6, air: 2 } },
      { d: 'Heavy barrel: +0.4 reach.', vs: { armour: 1.6, air: 2 }, range: .4 }]),
    line('recon', 'Recon Suite', KIT.mast, 'Sensors for the scout role.', [
      { d: '+1 sight.', vision: 1 },
      { d: 'Detects hidden units within 3.', vision: 1, detect: 3 },
      { d: 'Hides once parked 5 s; detection 3.5.', vision: 1.5, detect: 3.5, camo: { delay: 5 } }]),
  ],
  mech_infantry: [
    line('sprint', 'Turbo Diesel', KIT.exhaust, 'Sprints for a few seconds when ordered to move.', [
      { d: 'Sprint x1.35 for 6 s (every 24 s).', sprint: { mult: 1.35, seconds: 6, cooldown: 24 } },
      { d: 'Sprint x1.45 for 8 s (every 18 s).', sprint: { mult: 1.45, seconds: 8, cooldown: 18 } },
      { d: 'Sprint x1.5 (every 14 s); forest pace x1.3.', sprint: { mult: 1.5, seconds: 8, cooldown: 14 }, terr: { forest: 1.3 } }]),
    line('slat', 'Slat Armour', KIT.slat, 'Bar armour and skirts.', [
      { d: 'Bar armour: rockets, launchers and missiles x0.7.', res: { rocket: .7 } },
      { d: 'Side skirts: small arms x0.6.', res: { rocket: .7, small: .6 } },
      { d: 'Roof plates: blast x0.7; rockets x0.6.', res: { rocket: .6, small: .6, blast: .7 } }]),
    line('ammo', 'Autocannon Ammunition', KIT.ammo, 'Ammunition types for the autocannon.', [
      { d: 'APDS: x1.3 against vehicles.', vs: { armour: 1.3 } },
      { d: 'HE-frag belt: x1.25 against infantry.', vs: { armour: 1.3, inf: 1.25 } },
      { d: 'Programmable airburst: x2 against helicopters and drones.', vs: { armour: 1.3, inf: 1.25, air: 2 } }]),
    line('ports', 'Firing Ports', 0, 'The squad inside fights from the vehicle.', [
      { d: 'A machine gun through the ports at infantry within 2.', coax: { atk: 6, range: 2, cooldown: 1.2 } },
      { d: 'Every port manned: heavier fire out to 2.2.', coax: { atk: 9, range: 2.2, cooldown: 1.1 } },
      { d: 'An automatic grenade launcher on the hatch.', coax: { atk: 9, range: 2.2, cooldown: 1.1 }, grenade: { damage: 16, cooldown: 8, radius: .5, reach: 2.2, n: 1, cover: 1 } }]),
  ],
  exo_infantry: [
    line('repair', 'Field Repair Kit', KIT.tools, 'The crew patches the vehicle up.', [
      { d: 'Repairs 1%/s after 6 s out of combat.', regen: { rate: .01, wait: 6, combat: 0 } },
      { d: 'Repairs 1.5%/s after 3 s out of combat.', regen: { rate: .015, wait: 3, combat: 0 } },
      { d: 'Keeps repairing under fire, at a third of the rate.', regen: { rate: .02, wait: 3, combat: .33 } }]),
    line('missile', 'Missile Upgrades', KIT.atgm, 'Better anti-tank missiles.', [
      { d: 'Quick reload: a missile every 5 s.', atgm: { damage: 62, cooldown: 5, range: 3.6 } },
      { d: 'Tandem warhead (defeats reactive armour), reach 4.0.', atgm: { damage: 70, cooldown: 5, range: 4 }, tandem: 1 },
      { d: 'Twin launcher: a missile every 4 s, reach 4.4.', atgm: { damage: 80, cooldown: 4, range: 4.4 }, tandem: 1 }]),
    line('thermal', 'Thermal Sights', KIT.optics, 'Gunner and commander thermals.', [
      { d: '+1 sight.', vision: 1 },
      { d: 'Detects hidden units within 3.', vision: 1, detect: 3 },
      { d: 'Fire control: +0.4 reach.', vision: 1, detect: 3, range: .4 }]),
    line('spaced', 'Spaced Armour', KIT.slat, 'Add-on armour.', [
      { d: 'Rockets, launchers and missiles x0.8.', res: { rocket: .8 } },
      { d: 'Anti-tank rounds x0.85 as well.', res: { rocket: .8, at: .85 } },
      { d: 'Roof plates: blast x0.7.', res: { rocket: .75, at: .8, blast: .7 } }]),
  ],
  tank: [
    line('reactive', 'Reactive Armour', KIT.reactive, 'Explosive tiles blunt an anti-armour hit, then need time to be replaced.', [
      { d: 'Side tiles: the next anti-armour hit x0.5; a fresh tile every 14 s.', reactive: { cut: .5, cooldown: 14 } },
      { d: 'Turret cheeks: x0.4, every 11 s.', reactive: { cut: .6, cooldown: 11 } },
      { d: 'Full coverage: x0.3, every 8 s.', reactive: { cut: .7, cooldown: 8 } }]),
    line('ammo', 'Tank Ammunition', KIT.ammo, 'Ammunition types for the main gun.', [
      { d: 'APFSDS: x1.2 against armour and it defeats reactive tiles.', vs: { armour: 1.2 }, tandem: 1 },
      { d: 'HE-frag: blast x1.25, x1.2 against infantry.', vs: { armour: 1.2, inf: 1.2 }, tandem: 1, blast: 1.25 },
      { d: 'Gun-launched missile: an anti-armour missile out to 4.4 every 14 s.', vs: { armour: 1.2, inf: 1.2 }, tandem: 1, blast: 1.25, atgm: { damage: 80, cooldown: 14, range: 4.4 } }]),
    line('smoke', 'Smoke Dischargers', KIT.smoke, 'Turret smoke grenades.', [
      { d: 'Smoke when below 70% health (every 40 s).', ...SMOKE(40, 6, 0, .7) },
      { d: 'A wide screen, every 30 s.', ...SMOKE(30, 8, 1, .7) },
      { d: 'Fires at the first hit (below 85%), every 22 s.', ...SMOKE(22, 9, 1, .85) }]),
    line('optics', 'Hunter-Killer Sights', KIT.optics, 'Gunner and commander sights.', [
      { d: '+1 sight.', vision: 1 },
      { d: 'Stabilised sight: +0.3 reach.', vision: 1, range: .3 },
      { d: 'Independent commander sight: reload x0.85 (the next target is already laid).', vision: 1, range: .3, rof: .85 }]),
  ],
  // ---- Heavy Weapons ----
  field_gun: [
    line('camo', 'Camouflage Nets', KIT.camo, 'Hidden once still and silent: an ambush gun.', [
      { d: 'Hidden after 5 s still and silent.', camo: { delay: 5 } },
      { d: 'Hidden after 4 s; first shot from hiding x1.25.', camo: { delay: 4, ambush: 1.25 } },
      { d: 'Hidden again 2.5 s after firing; ambush x1.4.', camo: { delay: 2.5, ambush: 1.4 } }]),
    line('tractor', 'Gun Drill', 0, 'Crew and tractor drills.', [
      { d: 'Sets up in 60% of the time.', setup: .6 },
      { d: 'Sets up in 40%; hills pace x1.3.', setup: .4, terr: { hills: 1.3 } },
      { d: 'Sets up in 25%; forest pace x1.25.', setup: .25, terr: { hills: 1.3, forest: 1.25 } }]),
    line('ammo', 'Gun Ammunition', KIT.ammo, 'Ammunition types.', [
      { d: 'APDS: x1.2 against armour.', vs: { armour: 1.2 } },
      { d: 'HE shells: a 0.3 blast, x1.5 against infantry.', vs: { armour: 1.2, inf: 1.5 }, shell: .3 },
      { d: 'Sabot and a long barrel: defeats reactive tiles, +0.4 reach.', vs: { armour: 1.25, inf: 1.5 }, shell: .3, tandem: 1, range: .4 }]),
    line('shield', 'Gun Shield', 0, 'A thicker shield and dug-in trails.', [
      { d: 'Small arms x0.7.', res: { small: .7 } },
      { d: 'Blast x0.8 as well.', res: { small: .7, blast: .8 } },
      { d: 'Sloped plate: anti-tank rounds x0.85.', res: { small: .6, blast: .75, at: .85 } }]),
  ],
  sp_artillery: [
    line('airburst', 'Airburst Shells', KIT.ammo, 'Shells that burst above the target.', [
      { d: 'Blast x1.2, suppression x1.5.', blast: 1.2, suppOut: 1.5 },
      { d: 'Fragmentation: blast x1.35, x1.15 against infantry.', blast: 1.35, suppOut: 1.5, vs: { inf: 1.15 } },
      { d: 'Blast x1.5, suppression x2.', blast: 1.5, suppOut: 2, vs: { inf: 1.15 } }]),
    line('loader', 'Autoloader', 0, 'A mechanised loader.', [
      { d: 'Reload x0.85.', rof: .85 },
      { d: 'MRSI: a second shell in every salvo.', rof: .85, extra: 1 },
      { d: 'Reload x0.75, two shells a salvo.', rof: .75, extra: 1 }]),
    line('range', 'Rocket-Assisted Shells', 0, 'Base-bleed and rocket-assisted rounds.', [
      { d: '+1 reach.', range: 1 },
      { d: '+2 reach.', range: 2 },
      { d: '+3 reach.', range: 3 }]),
    line('scoot', 'Shoot and Scoot', 0, 'Displaces before counter-battery fire lands.', [
      { d: 'Sprint x1.4 for 5 s when ordered to move (every 20 s).', sprint: { mult: 1.4, seconds: 5, cooldown: 20 } },
      { d: 'Counter-battery protection: blast x0.75.', sprint: { mult: 1.4, seconds: 5, cooldown: 20 }, res: { blast: .75 } },
      { d: 'Hidden after 5 s still and silent.', sprint: { mult: 1.4, seconds: 5, cooldown: 16 }, res: { blast: .75 }, camo: { delay: 5 } }]),
  ],
  air_defense: [
    line('radar', 'Search Radar', KIT.mast, 'A search radar: detects hidden units and aircraft around it.', [
      { d: 'Detects hidden units within 3.5; +0.5 sight.', detect: 3.5, vision: .5 },
      { d: 'Detection 4.5; +0.5 reach.', detect: 4.5, vision: 1, range: .5 },
      { d: 'Detection 5.5; +0.8 reach.', detect: 5.5, vision: 1.5, range: .8 }]),
    line('fuzes', 'Proximity Fuzes', 0, 'Fuzes for the flak.', [
      { d: 'x1.2 against aircraft.', vs: { air: 1.2 } },
      { d: 'Swarm fuze: x1.6 against drones and swarms.', vs: { air: 1.2, drone: 1.6 } },
      { d: 'Reload x0.8.', vs: { air: 1.2, drone: 1.6 }, rof: .8 }]),
    line('sam', 'SAM Launcher', KIT.atgm, 'A surface-to-air missile pod beside the guns.', [
      { d: 'A guided missile at aircraft within 5 (13 damage), every 12 s.', sam: { damage: 13, cooldown: 12, range: 5 } },
      { d: '18 damage, every 10 s.', sam: { damage: 18, cooldown: 10, range: 5 } },
      { d: '23 damage, reach 6, every 9 s.', sam: { damage: 23, cooldown: 9, range: 6 } }]),
    line('ground', 'Ground Mode', 0, 'Fights on the ground too.', [
      { d: 'HE ground shells: x1.4 against infantry.', vs: { inf: 1.4 } },
      { d: 'Armoured cab: small arms x0.7.', vs: { inf: 1.4 }, res: { small: .7 } },
      { d: 'Smoke when below 70% health (every 35 s).', vs: { inf: 1.4 }, res: { small: .7 }, ...SMOKE(35, 8, 0, .7) }]),
  ],
  // 2026-12-23: the Repair Drone Team (repairDrones.js) replaced the Support Truck; its lines keep the truck's order so a
  // save's truck levels carry over line for line (workshop -> welder, resupply -> drone bay, smoke -> rotors, cab -> link).
  // The drones carry no ammunition: the truck's resupply role is gone (only the legacy convoys used trucks for supply).
  repair_drone_team: [
    line('weld', 'Fast Welder', KIT.tools, 'A hotter welding head on the drone: repairs faster.', [
      { d: 'Repairs x1.35 (6.75/s).', weld: { rate: 1.35, men: 0 } },
      { d: 'Repairs x1.7 (8.5/s).', weld: { rate: 1.7, men: 0 } },
      { d: 'Field medic kit: also treats infantry squads (the wounded return).', weld: { rate: 1.7, men: 1 } }]),
    line('bay', 'Drone Bay', KIT.pods, 'A second launch case: more drones aloft.', [
      { d: 'A second drone.', bay: { drones: 2, relaunch: 25 } },
      { d: 'Relaunch after 15 s (was 25).', bay: { drones: 2, relaunch: 15 } },
      { d: 'A third drone.', bay: { drones: 3, relaunch: 15 } }]),
    line('rotors', 'Hardened Rotors', KIT.armour, 'Guarded rotors and an armoured frame for the drones.', [
      { d: 'Drone health x1.5.', rotors: { hp: 1.5 } },
      { d: 'Health x2; small arms x0.6.', rotors: { hp: 2, res: { small: .6 } } },
      { d: 'Health x2.5; small arms x0.5, anti-air x0.7.', rotors: { hp: 2.5, res: { small: .5, air: .7 } } }]),
    line('link', 'Long-Range Link', KIT.mast, 'A mast antenna for the controller: a longer leash and a camera feed.', [
      { d: 'Leash 8 (was 6).', leash: 8 },
      { d: 'Leash 10; vision +1.5.', leash: 10, vision: 1.5 },
      { d: 'Leash 12; the camera feed detects hidden units within 3 of the team.', leash: 12, vision: 2, detect: 3 }]),
  ],
  // ---- Airfield ----
  helicopter: [
    line('flares', 'Flares', KIT.flares, 'Decoy flares: the first anti-aircraft hit in a while misses.', [
      { d: 'Decoys a hit every 18 s.', flares: { cooldown: 18 } },
      { d: 'Every 14 s.', flares: { cooldown: 14 } },
      { d: 'Every 10 s; exhaust suppressors: anti-aircraft x0.85.', flares: { cooldown: 10 }, res: { air: .85 } }]),
    line('atgm', 'Anti-tank Missiles', KIT.atgm, 'Missile rails: it fires an anti-armour missile beside its rockets.', [
      { d: 'A missile at armour within 3.4 every 12 s.', atgm: { damage: 60, cooldown: 12, range: 3.4 } },
      { d: '70 damage, reach 3.8, every 10 s.', atgm: { damage: 70, cooldown: 10, range: 3.8 } },
      { d: '85 damage, reach 4.2, every 8 s.', atgm: { damage: 85, cooldown: 8, range: 4.2 } }]),
    line('armour', 'Armoured Tub', 0, 'Armour around the crew and engines.', [
      { d: 'Small arms x0.6.', res: { small: .6 } },
      { d: 'Anti-aircraft x0.85; small arms x0.5.', res: { small: .5, air: .85 } },
      { d: 'Self-sealing tanks: repairs 0.8%/s after 8 s out of combat.', res: { small: .5, air: .8 }, regen: { rate: .008, wait: 8, combat: 0 } }]),
    line('loiter', 'Extended Tanks', 0, 'Fuel and a mast sight.', [
      { d: 'Endurance x1.3.', fuel: 1.3 },
      { d: 'Mast sight: +1.5 sight.', fuel: 1.3, vision: 1.5 },
      { d: 'Endurance x1.5; reload x0.85.', fuel: 1.5, vision: 1.5, rof: .85 }]),
  ],
  fighter: [
    line('rockets', 'Hardpoint Rockets', KIT.hardpoints, 'Rocket pods: it fires a rocket at armour during its runs.', [
      { d: 'A rocket at armour within 2.4 every 10 s.', rocket: { damage: 40, cooldown: 10, range: 2.4 } },
      { d: '55 damage, every 9 s.', rocket: { damage: 55, cooldown: 9, range: 2.4 } },
      { d: '70 damage, every 8 s.', rocket: { damage: 70, cooldown: 8, range: 2.4 } }]),
    line('flares', 'Flares', KIT.flares, 'Decoy flares: the first anti-aircraft hit in a while misses.', [
      { d: 'Decoys a hit every 20 s.', flares: { cooldown: 20 } },
      { d: 'Every 15 s.', flares: { cooldown: 15 } },
      { d: 'Every 11 s.', flares: { cooldown: 11 } }]),
    line('tub', 'Titanium Tub', 0, 'An armoured cockpit and redundant controls.', [
      { d: 'Anti-aircraft x0.85.', res: { air: .85 } },
      { d: 'Small arms x0.5 as well.', res: { air: .8, small: .5 } },
      { d: 'Anti-aircraft x0.7.', res: { air: .7, small: .5 } }]),
    line('tanks', 'Drop Tanks', 0, 'Endurance for longer patrols.', [
      { d: 'Endurance x1.25.', fuel: 1.25 },
      { d: 'Endurance x1.5.', fuel: 1.5 },
      { d: 'Endurance x1.75; cannon reload x0.85.', fuel: 1.75, rof: .85 }]),
  ],
  // 2026-12-19: the fighter jet (airSuperiority.js). `racks` adds missiles to a sortie (u.aam).
  jet_fighter: [
    line('missile', 'Long-Range Missiles', 0, 'Bigger motors and a better seeker for the air-to-air missiles.', [
      { d: '+0.5 reach.', range: .5 },
      { d: '+1 reach.', range: 1 },
      { d: '+1.5 reach; x1.15 against aircraft.', range: 1.5, vs: { air: 1.15 } }]),
    line('racks', 'Missile Racks', KIT.hardpoints, 'More pylons: more missiles a sortie.', [
      { d: 'Two more missiles a sortie (8).', racks: 2 },
      { d: 'Four more missiles a sortie (10).', racks: 4 },
      { d: 'Six more missiles a sortie (12); reload x0.85.', racks: 6, rof: .85 }]),
    line('afterburner', 'Afterburner', 0, 'Reheat for the chase.', [
      { d: 'Speed x1.1.', speed: 1.1 },
      { d: 'Speed x1.18; endurance x1.2.', speed: 1.18, fuel: 1.2 },
      { d: 'Speed x1.25; endurance x1.35.', speed: 1.25, fuel: 1.35 }]),
    line('flares', 'Flares', KIT.flares, 'Decoy flares: the first anti-aircraft hit or missile in a while misses.', [
      { d: 'Decoys a hit every 18 s.', flares: { cooldown: 18 } },
      { d: 'Every 14 s.', flares: { cooldown: 14 } },
      { d: 'Every 10 s; anti-aircraft x0.85.', flares: { cooldown: 10 }, res: { air: .85 } }]),
  ],
  bomber: [
    line('flares', 'Flares', KIT.flares, 'Decoy flares: the first anti-aircraft hit in a while misses.', [
      { d: 'Decoys a hit every 20 s.', flares: { cooldown: 20 } },
      { d: 'Every 16 s.', flares: { cooldown: 16 } },
      { d: 'Every 12 s.', flares: { cooldown: 12 } }]),
    line('bombs', 'Heavy Bombs', 0, 'Heavier bombs.', [
      { d: 'Blast x1.2.', blast: 1.2 },
      { d: 'Bunker busters: x1.3 against structures.', blast: 1.2, vs: { bldg: 1.3 } },
      { d: 'Blast x1.4; x1.5 against structures.', blast: 1.4, vs: { bldg: 1.5 } }]),
    line('bay', 'Extended Bomb Bay', 0, 'More bombs a pass.', [
      { d: 'One more bomb a release.', extra: 1 },
      { d: 'Faster release: reload x0.9.', extra: 1, rof: .9 },
      { d: 'Two more bombs a release.', extra: 2, rof: .9 }]),
    line('ecm', 'ECM Suite', 0, 'Jammers against air defence.', [
      { d: 'Anti-aircraft x0.85.', res: { air: .85 } },
      { d: 'Anti-aircraft x0.75; endurance x1.2.', res: { air: .75 }, fuel: 1.2 },
      { d: 'Anti-aircraft x0.65; endurance x1.3.', res: { air: .65 }, fuel: 1.3 }]),
  ],
  // ---- Advanced Lab ----
  oneway_drone: [
    line('warhead', 'Warhead', KIT.ammo, 'A bigger warhead.', [
      { d: 'Blast x1.2.', blast: 1.2 },
      { d: 'Shaped charge: x1.25 against armour.', blast: 1.2, vs: { armour: 1.25 } },
      { d: 'Thermobaric: blast x1.4, x1.3 against structures.', blast: 1.4, vs: { armour: 1.25, bldg: 1.3 } }]),
    line('lowfly', 'Terrain-Hugging Flight', 0, 'Flies under the radar.', [
      { d: 'Anti-aircraft x0.8.', res: { air: .8 } },
      { d: 'Anti-aircraft x0.65.', res: { air: .65 } },
      { d: 'Anti-aircraft x0.5; decoy flares every 20 s.', res: { air: .5 }, flares: { cooldown: 20 } }]),
    line('seeker', 'Seeker Head', 0, 'Terminal guidance.', [
      { d: 'Homes in from 0.5 further.', range: .5 },
      { d: 'Thermal seeker: +1.5 sight.', range: .5, vision: 1.5 },
      { d: 'Detects hidden units within 3; +0.8 reach.', range: .8, vision: 1.5, detect: 3 }]),
    // 2026-12-23: one-way drones no longer carry fuel, so Fuel Cells became a tougher airframe
    line('airframe', 'Reinforced Airframe', 0, 'A sturdier frame that survives more fire on the way in.', [
      { d: '+25% health.', hp: 1.25 },
      { d: '+50% health.', hp: 1.5 },
      { d: '+75% health; small arms x0.7.', hp: 1.75, res: { small: .7 } }]),
  ],
  recon_drone: [
    line('thermal', 'Thermal Camera', KIT.mast, 'A thermal sensor ball: detects hidden units below it.', [
      { d: 'Detects hidden units within 4.', detect: 4, vision: .5 },
      { d: 'Detection 5.', detect: 5, vision: 1 },
      { d: 'Detection 6.', detect: 6, vision: 1.5 }]),
    line('stealth', 'Low-Observable Airframe', 0, 'Harder for air defence to track.', [
      { d: 'Anti-aircraft x0.75.', res: { air: .75 } },
      { d: 'Decoy flares every 20 s.', res: { air: .7 }, flares: { cooldown: 20 } },
      { d: 'Anti-aircraft x0.5; flares every 14 s.', res: { air: .5 }, flares: { cooldown: 14 } }]),
    line('endurance', 'Endurance', 0, 'A bigger battery and fuel cell.', [
      { d: 'Endurance x1.4.', fuel: 1.4 },
      { d: 'Endurance x1.8.', fuel: 1.8 },
      { d: 'Endurance x2.2; +1 sight.', fuel: 2.2, vision: 1 }]),
    line('strike', 'Strike Kit', 0, 'A small munition under the wing.', [
      { d: 'A missile at armour within 2 every 14 s.', rocket: { damage: 25, cooldown: 14, range: 2 } },
      { d: '35 damage, every 12 s.', rocket: { damage: 35, cooldown: 12, range: 2.2 } },
      { d: '45 damage, every 10 s.', rocket: { damage: 45, cooldown: 10, range: 2.4 } }]),
  ],
  autonomous_tank: [
    line('maint', 'Self-Maintenance', KIT.tools, 'Maintenance drones repair the hull.', [
      { d: 'Repairs 0.8%/s after 6 s out of combat.', regen: { rate: .008, wait: 6, combat: 0 } },
      { d: '1.2%/s after 4 s.', regen: { rate: .012, wait: 4, combat: 0 } },
      { d: 'Keeps repairing under fire, at a third of the rate.', regen: { rate: .016, wait: 4, combat: .33 } }]),
    line('capacitor', 'Capacitor Banks', 0, 'Faster charging for the main gun.', [
      { d: 'Reload x0.85.', rof: .85 },
      { d: 'Reload x0.75.', rof: .75 },
      { d: 'Reload x0.65.', rof: .65 }]),
    line('rail', 'Rail Penetrator', 0, 'A denser slug.', [
      { d: 'Over-penetration: the slug also hits the next enemy behind its target at half damage.', pierce: .5 },
      { d: 'It defeats reactive tiles.', pierce: .5, tandem: 1 },
      { d: '+0.5 reach; the slug behind keeps 60%.', pierce: .6, tandem: 1, range: .5 }]),
    line('aps', 'Active Protection', 0, 'Hard-kill interceptors against incoming rounds.', [
      { d: 'The next anti-armour hit x0.5; ready again every 14 s.', reactive: { cut: .5, cooldown: 14 } },
      { d: 'x0.3, every 10 s.', reactive: { cut: .7, cooldown: 10 } },
      { d: 'Every 8 s; anti-aircraft x0.8.', reactive: { cut: .7, cooldown: 8 }, res: { air: .8 } }]),
  ],
  missile_battery: [
    line('salvo', 'Extra Salvo', KIT.pods, 'Extra launch tubes: more missiles in every salvo.', [
      { d: 'One more missile a salvo.', extra: 1 },
      { d: 'Reload x0.9.', extra: 1, rof: .9 },
      { d: 'Two more missiles a salvo.', extra: 2, rof: .9 }]),
    line('deploy', 'Quick Deploy', 0, 'Hydraulic jacks and a drilled crew.', [
      { d: 'Sets up in 70% of the time.', setup: .7 },
      { d: 'Sets up in 50%.', setup: .5 },
      { d: 'Sets up in 35%; sprints x1.3 for 6 s when ordered to move.', setup: .35, sprint: { mult: 1.3, seconds: 6, cooldown: 20 } }]),
    line('warheads', 'Warheads', KIT.ammo, 'Warheads for the missiles.', [
      { d: 'Bunker buster: x1.3 against structures.', vs: { bldg: 1.3 } },
      { d: 'Cluster: blast x1.25, x1.25 against infantry.', vs: { bldg: 1.3, inf: 1.25 }, blast: 1.25 },
      { d: 'Precision guidance: dead zone x0.6, +1 reach.', vs: { bldg: 1.3, inf: 1.25 }, blast: 1.25, minRange: .6, range: 1 }]),
    line('camo', 'Launcher Camouflage', KIT.camo, 'Nets and a cold exhaust: hidden once still and silent.', [
      { d: 'Hidden after 6 s still and silent.', camo: { delay: 6 } },
      { d: 'Hidden after 4 s.', camo: { delay: 4 } },
      { d: 'Hidden after 3 s; first salvo from hiding x1.25.', camo: { delay: 3, ambush: 1.25 } }]),
  ],
  // ---- Headquarters (and outposts) ----
  militia: [
    line('grenades', 'Rifle Grenades', KIT.grenades, 'The squad lobs rifle grenades at bunched infantry.', [
      { d: 'One grenade every 7 s at infantry within 2.2 (blast 0.45).', grenade: { damage: 18, cooldown: 7, radius: .45, reach: 2.2, n: 1, cover: 0 } },
      { d: 'Also into bunkers, garrisons and trenches; every 6 s.', grenade: { damage: 22, cooldown: 6, radius: .55, reach: 2.2, n: 1, cover: 1 } },
      { d: 'Two grenades a volley, blast 0.65, every 5 s.', grenade: { damage: 24, cooldown: 5, radius: .65, reach: 2.4, n: 2, cover: 1 } }]),
    line('molotov', 'Molotov Cocktails', 0, 'Bottles of fuel thrown at close range: they set the ground alight (the Blight will not cross it).', [
      { d: 'One man throws molotovs (reach 1.5, burning 5 s).', flame: { men: 1, reach: 1.5, burn: 5 } },
      { d: 'Two men; burning 6 s.', flame: { men: 2, reach: 1.6, burn: 6 } },
      { d: 'Three men; reach 1.8, burning 7 s.', flame: { men: 3, reach: 1.8, burn: 7 } }]),
    line('local', 'Local Knowledge', KIT.camo, 'They know the ground.', [
      { d: 'Forest pace x1.3.', terr: { forest: 1.3 } },
      { d: 'Hidden after 6 s still and silent; hills pace x1.25.', terr: { forest: 1.3, hills: 1.25 }, camo: { delay: 6 } },
      { d: 'Hidden after 4 s; +1 sight.', terr: { forest: 1.3, hills: 1.25 }, camo: { delay: 4 }, vision: 1 }]),
    line('drills', 'Militia Drills', KIT.dig, 'Basic training.', [
      { d: 'Steadier under fire: suppression x0.7.', supp: .7 },
      { d: 'Dig in after 8 s halted: blast x0.75, small arms x0.9.', supp: .7, dig: { delay: 8, blast: .75, small: .9, supp: 1 } },
      { d: 'Fire drills: reload x0.85.', supp: .6, dig: { delay: 8, blast: .75, small: .9, supp: 1 }, rof: .85 }]),
  ],
  scout_buggy: [
    line('mast', 'Spotter Mast', KIT.mast, 'A telescopic sensor mast: detects camouflaged, infiltrating and smoke-hidden units nearby.', [
      { d: 'Detects hidden units within 3; +0.5 sight.', detect: 3, vision: .5 },
      { d: 'Detection 4; +1 sight.', detect: 4, vision: 1 },
      { d: 'Detection 5; +1.5 sight.', detect: 5, vision: 1.5 }]),
    line('suspension', 'Rally Suspension', 0, 'Long-travel suspension for broken ground.', [
      { d: 'Forest pace x1.3.', terr: { forest: 1.3 } },
      { d: 'Hills pace x1.3 as well.', terr: { forest: 1.3, hills: 1.3 } },
      { d: 'Marsh pace x1.5.', terr: { forest: 1.35, hills: 1.35, marsh: 1.5 } }]),
    line('recoilless', 'Recoilless Rifle', KIT.atgm, 'A recoilless rifle on the roll bar.', [
      { d: 'An anti-armour round at vehicles within 2.8 every 14 s.', atgm: { damage: 40, cooldown: 14, range: 2.8 } },
      { d: '50 damage, reach 3, every 12 s.', atgm: { damage: 50, cooldown: 12, range: 3 } },
      { d: '60 damage, reach 3.2, every 10 s.', atgm: { damage: 60, cooldown: 10, range: 3.2 } }]),
    line('smoke', 'Smoke Launchers', KIT.smoke, 'Smoke dischargers for breaking contact.', [
      { d: 'Smoke when below 70% health (every 45 s).', ...SMOKE(45, 7, 0, .7) },
      { d: 'At the first hit (below 90%), every 35 s.', ...SMOKE(35, 8, 0, .9) },
      { d: 'A wide screen, every 25 s.', ...SMOKE(25, 10, 1, .9) }]),
  ],
  // 2026-12-19 (feedback follow-up): the technical, the headquarters' raider (docs/balance/UPGRADES.md)
  technical: [
    line('gun', 'Heavy Gun', 0, 'A bigger gun on the pintle.', [
      { d: '12.7 mm armour-piercing belts: x1.4 against vehicles.', vs: { armour: 1.4 } },
      { d: 'AA ring sight: also x2 against helicopters and drones.', vs: { armour: 1.4, air: 2 } },
      { d: 'Twin guns on the mount: reload x0.75.', vs: { armour: 1.4, air: 2 }, rof: .75 }]),
    line('agl', 'Grenade Launcher', KIT.grenades, 'An automatic grenade launcher on the cab roof, lobbing 40 mm bombs over cover.', [
      { d: 'One grenade every 8 s at infantry within 2.4 (blast 0.45).', grenade: { damage: 14, cooldown: 8, radius: .45, reach: 2.4, n: 1, cover: 0 } },
      { d: 'Also into bunkers, garrisons and trenches; reach 2.6, every 7 s.', grenade: { damage: 16, cooldown: 7, radius: .5, reach: 2.6, n: 1, cover: 1 } },
      { d: 'Two grenades a burst, blast 0.55, every 6 s.', grenade: { damage: 16, cooldown: 6, radius: .55, reach: 2.8, n: 2, cover: 1 } }]),
    line('raid', 'Hit and Run', 0, 'A tuned engine and a driver who knows the back roads.', [
      { d: 'Sprint x1.35 for 6 s when ordered to move (every 22 s).', sprint: { mult: 1.35, seconds: 6, cooldown: 22 } },
      { d: 'Sprint x1.45 (every 16 s); forest pace x1.3.', sprint: { mult: 1.45, seconds: 7, cooldown: 16 }, terr: { forest: 1.3 } },
      { d: 'Sprint x1.5 (every 12 s); hills pace x1.3 as well.', sprint: { mult: 1.5, seconds: 8, cooldown: 12 }, terr: { forest: 1.3, hills: 1.3 } }]),
    line('armour', 'Improvised Armour', KIT.armour, 'Steel plate and sandbags welded and lashed on in the workshop.', [
      { d: 'Sandbagged bed and doors: small arms x0.75.', res: { small: .75 } },
      { d: 'Gun shield and welded plates: small arms x0.6, blast x0.8.', res: { small: .6, blast: .8 } },
      { d: 'Bar armour over the cab: rockets, launchers and missiles x0.75.', res: { small: .6, blast: .8, rocket: .75 } }]),
  ],
  // the base's automatic engineers: bought at its headquarters, they apply to that base's engineers
  engineer: [
    line('vests', 'Armoured Vests', KIT.armour, 'Vests and helmets.', [
      { d: '+60% health.', hp: 1.6 },
      { d: 'Steady: they stay on the job under fire (they fall back only below half health).', hp: 1.6, steady: 1 },
      { d: 'Blast inserts: blast x0.6.', hp: 1.6, steady: 1, res: { blast: .6 } }], 2),
    // 2026-12-19 (the user's decision): the Utility Car line is gone, engineers never drive. Field Fortification takes its
    // slot, so a save's levels in the second engineer line now count for this one.
    line('works', 'Field Fortification', KIT.dig, 'Sapper training, sandbags and entrenching tools for the field works.', [
      { d: 'Trenches dug x1.5 faster.', trench: 1.5 },
      { d: 'Trenches x2; repairs keep full pace under fire.', trench: 2, underFire: 1 },
      { d: 'Trenches x2.5; field defences and new bases go up x1.4 faster.', trench: 2.5, underFire: 1, fieldBuild: 1.4 }], 2),
    line('tools', 'Power Tools', KIT.tools, 'Power drills, saws and a portable generator.', [
      { d: 'Build, dig and repair x1.3.', build: 1.3 },
      { d: 'x1.6.', build: 1.6 },
      { d: 'x2.', build: 2 }], 2),
    line('smocks', 'Camouflage Smocks', KIT.camo, 'Hard to spot at work.', [
      { d: 'Hidden after 6 s still.', camo: { delay: 6 } },
      { d: 'Hidden after 4 s.', camo: { delay: 4 } },
      { d: 'Hidden after 2 s.', camo: { delay: 2 } }], 2),
  ],
};
export const UPGRADE_TIME = [18, 26, 34];
const TIER_PRICE = [.5, .85, 1.3];
/** Price of level `tier` (1..3) of an upgrade line, from the unit's own cost and the line's weight. */
export function unitUpgradeCost(unitCost, tier, weight = 1) {
  const f = TIER_PRICE[tier - 1] * weight, out = { materials: Math.max(30, r5((unitCost.materials || 0) * f)) };
  if (unitCost.energy) out.energy = r5(unitCost.energy * f);
  return out;
}
export const MECH = { AT_WEAPONS, AA_WEAPONS };

// Engineers (per base): R49 (2026-12-18) their three upgrades became the engineer's four lines (UNIT_UPGRADE_LINES.engineer),
// bought at the base's headquarters like any unit line. Kept empty for importers.
export const ENGINEER_UPGRADES = [];
export const ENGINEERS_BY_TIER = [3, 5, 8];

// Perimeter turret paths (the two city_turret positions). Level 1 chooses the path; 2 and 3 deepen it.
export const PERIMETER_PATHS = {
  aa: { name: 'Anti-air', weapon: 'flak', attack: 15, range: 4.2, vision: 7,
    levels: ['Flak guns: engage aircraft at long range', 'City air umbrella: the headquarters fires flak too', 'Search radar: detects hidden units and aircraft (5 hexes)'] },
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
