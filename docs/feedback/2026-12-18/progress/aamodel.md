# aamodel: the mobile air defense (SPAAG) model

Lane `fb/aamodel`. The user asked: "Also improve the AA model".

## What changed

### Model (tools/blender/build_military.py `air_defense_*`)

The old AirDefense was the cargo truck with a radar branch. It is now an 8x8 self-propelled anti-aircraft gun, built in four parts.

**AirDefense (the hull)**
- V belly, side sponsons, bolted armour modules, wheel-arch liners and mud flaps.
- Glacis intake grille, a driver hatch with periscopes, lights and mirrors.
- Tow cables, jerry cans, a stowage bin with a tarp, and pioneer tools.
- A rear door, an exhaust, antennas, the turret race and roof panel lines.
- It rides on the shared Wheel on four axles. The second axle steers.

**AirDefenseTurret**
- A faceted turret with cheek armour.
- A tracking-radar dish on the turret front, with a tripod feed.
- Commander and gunner hatches with vision blocks, a gunner sight and an EO tracker.
- 2x4 smoke dischargers, a stowage basket, grab rails, whip antennas and the radar pedestal.

**AirDefenseGuns**
- Twin 35 mm autocannons on one trunnion.
- Armoured gun housings and fluted barrels with muzzle brakes.
- Muzzle-velocity sensors, ammo feed chutes and case ejection chutes.

**AirDefenseRadar**
- A curved, slatted search-radar reflector on a yoke and turntable.
- A feed horn and an IFF bar.

**Paint (build_atlas_vehicles.py)**
- Atlas bake with the same green camo, edge wear and grime as the other vehicles.
- Team colour (`MK_AD`) goes on sponson bands, turret cheeks and a turret-roof panel.

### Animation (Unity, `Military/UnitRenderer.AirDefense.cs`)

**Turret**
- `TurretSlew` traverses it toward the target, as before.
- It is drawn on the ring with the swivel, the same way the Launcher's turret is.

**Guns**
- `AirDefenseStep` sets the elevation, easing at about 57 deg/s.
- **Against an aircraft:** the guns follow the angle to where the aircraft is drawn. That angle is the zoom-compressed `DrawAlt` over the ground range. The height is lifted 1.5x, and the result is clamped to 20-78 deg. At battle zoom, a true lay on a helicopter a few cells away foreshortens to almost level, so the extra lift is needed.
- **Against a ground target:** 3 deg.
- **Idle:** they rest raised at 24 deg, so the vehicle reads as AA.
- Each burst kicks the guns back along the bore. They then run out again.

**Search radar**
- Spins at about one turn per 2 s, with a phase per slot.

**Tracers and muzzle flashes**
- These come from the two barrel tips.
- The rig records the muzzle midpoint and the barrel half-separation per slot (`TryAirDefenseMuzzle`).
- Air volleys: `PresentAAVolley` draws twin flashes, and `EffectsRenderer.AAStream` alternates rounds between the barrels.
- Ground fire: an AA-specific branch in `GameBootstrap` fires twin flashes and twin tracers, then a flak burst.
- `WeaponMuzzle` uses the tip too.

**Merged LODs**
- Beyond the detail distance, the merged LODs are split into `AirDefenseBase` (hull and wheels), `AirDefenseTop` (turret and radar) and `AirDefenseGuns`.
- Traverse and elevation still show at range.
- The radar spins only in the detail model.

**Upgrade kits (R49, `UnitRenderer.UpgradeKit.cs`)**
- **Search Radar:** a telescoping mast at the left rear of the hull with a spinning antenna. It widens by tier, and tier 3 adds an IFF bar.
- **SAM line:** canisters on rails on both turret sides. There is one per side, and two per side from tier 2. They traverse with the turret.
- The kit scale now matches `AirDefenseScale`.

**Removed:** the old cargo-truck 'radar' branch (in `build_military.py` and `se_lod.py`).

**Unchanged:** stats and server rules.

**Feedback scenario (`server/sim/devFeedbackScenario.js`)**
- Two of my air defenses and an enemy helicopter that holds fire. The first air defense has Search Radar III and SAM III.
- The new `fb-shots` group `aa` takes 14 close orbit shots and 12 battle-zoom shots.

## Triangles and LODs

| mesh | triangles |
|---|---|
| AirDefense (hull) | 2592 |
| AirDefenseTurret | 2476 |
| AirDefenseGuns | 1960 |
| AirDefenseRadar | 392 |
| close-up total | 7420 plus 8 wheels (shared Wheel, 1322 each) |
| AirDefense_lod1 / _lod2 (whole, rest pose; fallback) | 1300 / 340 |
| AirDefenseBase_lod1 / Top_lod1 / Guns_lod1 | 1000 / 520 / 300 (1820) |
| AirDefenseBase_lod2 / Top_lod2 / Guns_lod2 | 420 / 200 / 100 (720) |

The close-up hull and turret are close to the tank's. The split lod1 is close to the tracked split (1100 + 700). The lod2 is a little above the tank's (340 + 180). I raised it from 280/150/90 because the lower budget left the radar and guns in pieces.

## Shots (all looked at)

Best shots are in `D:/Projects/se_scratch/shots/aamodel/best/`.

**Blender, old vs new, same camera and lighting:**
- `D:/Projects/se_scratch/shots/aamodel/best/old_front_three_quarter.png` vs `D:/Projects/se_scratch/shots/aamodel/best/new_front_three_quarter.png`
- `D:/Projects/se_scratch/shots/aamodel/best/old_side.png` vs `D:/Projects/se_scratch/shots/aamodel/best/new_side.png`
- `D:/Projects/se_scratch/shots/aamodel/best/old_lineup_tank_aa_ifv.png` vs `D:/Projects/se_scratch/shots/aamodel/best/new_lineup_tank_aa_ifv.png`
- `D:/Projects/se_scratch/shots/aamodel/best/old_rts_zoom.png` vs `D:/Projects/se_scratch/shots/aamodel/best/new_rts_zoom.png`

**Blender, new model only:**
- `D:/Projects/se_scratch/shots/aamodel/best/new_rear_three_quarter.png`
- `D:/Projects/se_scratch/shots/aamodel/best/new_aim_high.png`
- `D:/Projects/se_scratch/shots/aamodel/best/new_lods.png`: lod2, lod1 and the close model, left to right.

**In game (Windows player, `fb-shots --only=aa`):**
- `D:/Projects/se_scratch/shots/aamodel/best/ingame_close_guns_raised.png`: the guns are raised toward the helicopter, and the SAM canisters and radar mast are visible.
- `D:/Projects/se_scratch/shots/aamodel/best/ingame_battle_firing_at_heli.png`: battle zoom. Both SPAAGs are laid on the helicopter, with tracers and flak bursts around it.
- `D:/Projects/se_scratch/shots/aamodel/best/ingame_battle_wide.png`
- `D:/Projects/se_scratch/shots/aamodel/best/ingame_close_kit_side.png` and `D:/Projects/se_scratch/shots/aamodel/best/ingame_close_kit_rear.png`: taken before the 1.5x elevation lift, so the guns sit lower.

All in-game shots are in `D:/Projects/se_scratch/shots/aamodel/ingame/` (first run) and `D:/Projects/se_scratch/shots/aamodel/ingame2/`.

## Open issues

- **lod2 is rough up close.** Decimation leaves gaps in the radar and gun slats. It is only drawn at far zoom, where the vehicle is a few pixels tall.
- **Trees block some close orbit shots.** In the aa_close set, pines hide the vehicle in some frames (for example aa_close_05 and aa_close_07).
- **The radar is static in the merged LODs.** The search radar does not spin there.

## Release notes

**Visuals & audio**
- The mobile air defense is now a detailed 8x8 anti-aircraft gun: an armoured hull, a turret with twin 35 mm cannons and ammo feeds, a tracking radar on the front, a spinning search radar on top, plus smoke launchers, hatches, stowage and team-colour panels.
- The air defense's turret now turns toward its target and its twin guns elevate toward the aircraft it is shooting at, recoil with each burst, and rest raised when idle; tracers and muzzle flashes now leave both barrel tips.
- The air defense's Search Radar upgrade now raises a mast with a spinning antenna, and the SAM upgrade mounts missile canisters on the turret sides that turn with it.
