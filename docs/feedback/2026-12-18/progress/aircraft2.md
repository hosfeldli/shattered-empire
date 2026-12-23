# Aircraft realism pass: attack helicopter and Warthog

Lane: fb/vehicles (units and effects). Rebuilt from the headless Blender scripts (`tools/blender/build_military.py`, `build_atlas_vehicles.py`); no hand-edited meshes.

## What changed

- **Helicopter (`helicopter`)**: replaced the broad pod with a slim attack helicopter. Lofted fuselage no wider than 0.11 model units, with a stepped tandem cockpit (gunner front and low, pilot rear and high) and a framed canopy. It has a nose sensor turret, a chin gun, shoulder engine nacelles with dark exhausts, avionics sponsons and stub wings. Each wing carries a rocket pod and a four-missile rack. It also has main gear, a mast fairing, a tapered boom, a swept fin with a tail-rotor gearbox, a tailplane and a tail wheel.
- **Warthog (`fighter`)**: rebuilt from 13 lofted stations. It has the nose GAU-8 fairing with a six-barrel cluster, a bubble canopy with a spine fairing, and a straight wing with an inner panel, a dihedral outer panel and drooped tips. Main-gear fairings sit under the wing, and three stores hang per side (bomb, missile, rocket pod) on pylons. Twin engine pods sit high on the rear fuselage on pylons, with intake grilles and sooted exhausts, behind which are the tailplane and twin fins.
- **Finish**: a new `CAMO_WARTHOG` grey with a lower panel-line contrast (0.14) for both aircraft, giving a matte, weathered surface. Markings are small faded wing roundels and fin plates, and there are no emissive or nav-light keys.
- **Rotors**: the main rotor disc was cut from 1.55× to 1.05× the unit scale so its diameter matches the fuselage length, as on a real attack helicopter. The tail rotor was cut from 0.27× to 0.20×.
- **Upgrade kit**: the Warthog rocket-pod kit was re-anchored to the new wing hardpoints at 0.275, 0.385 and 0.50, with slimmer pylons, a slimmer pod and a dark front cap.
- **Preview tool**: `render_vehicles.py` lifts meshes whose bottom is below the ground plane, so aircraft undersides and wing stores show in the Blender previews.

## Budget

| Model | LOD0 tris (before → after) | LOD1 / LOD2 |
|---|---|---|
| Warthog | 3704 → 2996 | 1300 / 339 (budget 1300 / 340) |
| Helicopter | 2912 → 3062 | 1300 / 338 |

## Evidence

- Blender before/after: `D:\Projects\se_scratch\fb\vehicles_shots\blender\before_Warthog_*` → `air3_Warthog_*`, and `before_Helicopter_*` → `air3_Helicopter_*`.
- In-game, followed in flight: `D:\Projects\se_scratch\fb\vehicles_shots\after2_ingame\veh_air_*` (before) → `D:\Projects\se_scratch\fb\air_shots\after\veh_air_*` (after). In `veh_air_fighter_1.png` the Warthog reads at tactical zoom from its twin tails, high engine pods and straight wing. In `veh_air_helicopter_1.png` the helicopter's slim body and tandem cockpit show.
- Player build `player_air_after`: 0 `error CS`.

## Known limits

- The follow camera in `veh_air_fighter_0` frames only the shadow; the scenario framing was not changed.
- The rotor is still the existing disc and blade sprite, now at a believable diameter. Blade droop and motion blur were not reworked.

## Release notes

- The attack helicopter was rebuilt with real proportions: a slim body with a stepped two-seat cockpit, a nose sensor and chin gun, engines on the shoulders, stub wings with rocket pods and missiles, and a proper tail boom, fin and tail rotor.
- The Warthog was rebuilt to match the real aircraft: a straight wing with stores under it, twin engine pods high on the rear fuselage, twin tails, the big nose cannon and a bubble canopy. It has a matte grey finish with faded markings.
- The helicopter's rotor is smaller, sized to its body instead of covering nearby units.
