# turrets: defence slots, concrete turrets and the flamethrower

Lane `fb/turrets`, cut from 8f2cb951. The user asked: "Remove the sandbag defenses. Have a better way to upgrade defenses like turrets where there's clear blue outlines with a defense symbol on the ground of where to build and improve the turret designs, they don't really match the game's design. The anti-infantry upgrades should give it a flamethrower, these turrets should connect with the base and colors and themes naturally".

## What changed

### Sandbags removed (server)
- The Sandbag Barricade has left the game: `ACTION_BUILDINGS.barricade` is gone and `REMOVED_BUILDINGS.barricade` holds its refund.
- The City perimeter purchase (`baseDefenses`) lays the wall ring and the two gate turrets only. The four sandbag positions are gone. Its price is 200/50 for two pieces (`CITY_DEFENSES.pieces`); a rebuild pays pro rata.
- Old saves: `persist.retireBuildings` drops every barricade and refunds it. A field barricade refunds 20 materials plus its levels (10, 15). A perimeter sandbag position refunds its share of the perimeter purchase (40/10).
- The road rule no longer has a barricade exception (`actionNavigation`, `actionAIWorks.blocksVehicleRoad`, `Commander.Rings`, `Hud.Base`).

### Defence slots (server, `server/sim/defenceSlots.js`)
- Every base has six fixed slots just outside its wall ring. Slots 5 and 6 flank the nearest wall gate (any base). Slots 1-4 stand at the ring's corners and need a Tier II base.
- They are worked out once per headquarters from its heading, the wall radius and the roads, then saved with the site (`site.defSlots`). A slot keeps off the carriageway and the building plots and stays 0.55 from the next slot. The scan is ordered with no randomness, so it is deterministic.
- Command `perimeterTurret { site, slot }` is validated on the server (`slotBlock`). It checks the owner, an operational headquarters, the slot number, an empty slot, the base tier, room, roads, hostile troops and funds. It pays `PERIMETER_POST` (110/30, 22 s). An older client's `{ id }` gets a reason.
- The owner's site record carries its empty slots (`dslots`: slot, x, z, yaw, state). The states are ready, needs Tier II, and road over it.
- The AI fills the gate slots, then the corners, once its existing turrets have chosen paths. It holds at most four turrets a base (`actionAIUpgrades`).

### Defence slots (client)
- `CityRenderer.DefenceSlots.cs` draws each empty slot of your own bases as a ground decal (`SE/GroundDecal`, instanced). The decal is a double blue ring with corner brackets and a shield holding a turret symbol.
- A ready slot is blue and breathes. A slot that needs Tier II is grey-blue. One under a road is faint red. A hovered slot brightens and grows.
- The decal scales with camera distance, so slots read at tactical zoom.
- Clicking a slot opens the perimeter wheel on it ("Defence slot N"). The wheel puts the slot's turret first, with its cost, time and tier reason, then the other turrets and the wall work. The turret's path and upgrades use the same wheel.
- The UI, tooltip, field guide and console text was updated; sandbags and barricades are no longer mentioned.

### Turret designs (Blender, `tools/blender/build_turrets.py`, `build_defense_bodies.py d_mg2`)
- New body `Bld_city_turret2` (stages s0-s3 with LODs) uses the base's own concrete (`conc_hq`).
  - It has a chamfered pad with a precast kerb, expansion joints and a drain grate.
  - Above that is a battered octagonal drum with a coping, a steel race ring, four buttresses, a door, a hatch and rungs.
  - It has team-colour rank plates, lockers, a cable trunk and a floodlight post.
- New heads, each with two LODs, in blue-grey steel:
  - `Def_pt_mg`: the unpathed twin machine gun.
  - `Def_pt_fl1..3`: the flamethrower.
    - L1: a projector, a coaxial MG, upright fuel tanks with hazard bands, and hoses.
    - L2: adds armour side plates and cooling fins.
    - L3: twin projectors, three tanks in an armoured box with chevrons, and a searchlight.
  - `Def_pt_aa1..3`: an open gunhouse with twin guns (L1), then quad guns at 52°. L3 also has the radar kit.
  - `Def_pt_av1..3`: a shielded open mount (L1), then a closed turret (L2), then a missile box (L3).
- Each head is chosen per path and level in `CityRenderer.UpgradeKit.UpgradeMount`. Triangles: body s0 1,488; heads 632-2,208.

### Flamethrower (anti-infantry path)
- The `ai` path keeps a coaxial MG (attack 13, range 3.6) and adds a flame projector (`actionUnitUpgrades.turretFlame`).
- Inside its reach the projector fires a burst on its own cooldown. The burst hits the target, then a cone hits up to six others (`flames.flameCone`). Infantry that is hit burns: damage over time from `flames.setAlight` and `game.burns`, applied once a second by `burnStep` and saved with the match. Vehicles do not burn.

| Level | Reach | Burst | Cooldown | Burn | Burning ground |
|---|---|---|---|---|---|
| I | 2.3 | 14 | 2.2 s | 3/s for 4 s | none |
| II | 2.7 | 18 x1.25 | 2.0 s | 4/s for 5 s | 7 s |
| III | 2.7 | 18 x1.5 | 2.0 s | 4/s for 5 s | 7 s, plus searchlight |

- Burst damage grows with level like the main weapon (x1 + 0.25 per level).
- Client:
  - the flame jet comes from the head's nozzle (`GameBootstrap.Horde.Flamer`);
  - napalm leaves burning ground (`blaze` events, visual only outside the Blight);
  - the fuel tanks are on the model.

### Blight AI
- The gate works (`actionAIBlight.GATE_WORKS`) put watchtowers where the barricades stood. The Blight reward "Turret section" gives a watchtower in place of sandbags.
- An open gate with no works at all may now be fortified at the low "bare gate" reserve.
  - The 60-material barricade used to cover a far gate even at the army's reserve. Without that rule, an ally seat short of money left its far gate empty (test/blight-ally).
  - Its first work there is now a perimeter turret or a watchtower.

### Perf flags
- `-perf-off defslots`, `turret2` and `turretflame`, or all three at once with `turrets`.

### Construction
- The body is an ordinary staged mesh (`Bld_city_turret2_s0..s3`) on the existing stage path. Its origin is the pad centre, with the ground at y 0; the pad runs from -0.04 to 0.003.
- Heads appear only once the turret is done (`AnimateTurrets` checks `b.Done`, unchanged).
- Nothing here changes how construction progress reaches the renderer (see fb/construct).

## Checks
Shots, sheets and logs are in `D:\Projects\se_scratch\fb\turrets_shots`. The machine was shared with other lanes throughout.

### Pacing (4v4 AI, Iron Front and Compass Rose)
The run used `tools/action-balance.mjs ... 75 --teams=0,0,0,0,1,1,1,1`: seeds 1-12 on both maps, plus Compass Rose 13-20 as a variance check. That makes 32 matches each side. Before is 8f2cb951.

| | Matches | Ended | Median | Quartiles | Shortest | 55 min or more | Mean |
|---|---|---|---|---|---|---|---|
| Before | 32 | 31 | 43.0 | 39.3-47.3 | 36.1 | 3 | 45.3 |
| After | 32 | 31 | 43.1 | 38.9-51.6 | 35.5 | 5 | 45.8 |

- First contact and first kill are unchanged: Compass Rose 2:09 and 3:34, Iron Front 5:14 and 5:28.
- One match on each side hit the 75-minute limit (before: Compass Rose 14; after: Compass Rose 7). Each was a 1v1 remnant with many turreted bases.
  - On seeds 1-12 alone, after had a longer tail (6 matches of 55 minutes or more, against 1).
  - Seeds 13-20 reversed it: the before limit-hit was there, and after ended every match in 36-52 minutes.
  - A test rule (no new slot turrets at a besieged base) gave identical results on three long seeds, so it was dropped.
- Perimeter turrets per match at 30 minutes: 5.5 before, 4.5 after. Paths aa/ai/av: 0.8/1.0/1.2 before, 0.8/0.6/1.0 after.
- Before also had 7.3 sandbag pieces per match at 30 minutes; after has none.
- Structure kills on seeds 1-12: perimeter turrets 104 before, 167 after; bunkers 217 before, 305 after.

### Tick cost (`tools/scale-bench.mjs --ai`, 8 x 1,000 units, 4,000 buildings)
The bench's field mix now uses watchtowers in place of barricades, in both trees. Runs alternated before, after, before, after.

| Pair | Interval mean | Step mean | Tick + snapshots | Combat | AI |
|---|---|---|---|---|---|
| Before 2 | 318 ms | 269 ms | 158.7 ms | 38.2 | 6.45 |
| After 2 | 315 ms | 266 ms | 156.9 ms | 38.2 | 6.07 |

Pair 1 overlapped a pacing run (after 1: 184 ms against before 1's 145 ms on a different, adaptive-rate sim) and is not comparable. Pair 2 shows no growth.

### FPS (stress A/B)
Settings: `stress_ab.sh`, `-mode stress -stress-scale -stress-civs 8 -stress-units 1000 -stress-buildings 4000 -stress-warmup 90` at 1920x1080 windowed. Before and after alternated three times, plus one after run with `-perf-off turrets`. Pacing jobs ran at the same time, so results swing ±20 %. Values are means of fps / frame ms / city phase ms.

| Segment | Before | After | After, turrets off |
|---|---|---|---|
| warmup | 25.3 / 40.2 / 7.7 | 24.2 / 41.5 / 8.1 | 24.5 / 40.8 / 7.5 |
| far | 29.6 / 33.8 / 5.8 | 30.8 / 32.6 / 5.8 | 24.3 / 41.1 / 6.6 |
| middle | 24.4 / 41.2 / 5.7 | 25.6 / 39.4 / 6.5 | 20.9 / 47.9 / 7.1 |
| close | 21.5 / 47.2 / 8.4 | 22.5 / 47.1 / 9.9 | 22.9 / 43.6 / 8.5 |

There is no FPS regression. The close city phase average is pulled up by one outlier run (after 3: 14.2 ms); the other two after runs were 6.3 and 9.2. The stress scene's defence mix now starts with a bunker and watchtowers where it had two barricades, which slightly penalises after.

### Screenshots
- Before shots (8f2cb951) are in `turrets_shots\before\turret` and `before\flamer`. After shots are in `after\turret`.
- `sheets\ba_*.jpg` compare before and after side by side.
- Picks for the release notes are in `turrets_shots\picks`:
  - `turrets_1_flame_1.jpg`: the L3 flamethrower turret firing, with a slot decal.
  - `turrets_2_ai3.jpg`: the concrete flamer turret where the sandbag ring stood.
  - `turrets_3_bag.jpg`: an empty defence slot close up.
  - `turrets_4_wheel_slot.jpg`: the slot wheel and its tooltip.

### Tests
- `test/defence-slots-2026-12-26.test.js` replaces the sandbag-turret test. It covers:
  - slot placement and determinism on five seeds;
  - command validation;
  - building and the wire;
  - the barricade save conversion and its refunds;
  - flamethrower damage over time;
  - a live flamethrower firing;
  - burns and slots across a save, plus determinism;
  - the AI.
- Eleven older tests were updated for the retired barricade.
- `npm test`: the first run found three failures. Two were stale test expectations: the perimeter price now divides by `CITY_DEFENSES.pieces`, and the watchtower stand-in needs energy. The third was the Blight ally gate works (fixed above). The rerun passed 952 of 953, with none failing, and the load test passed.
- Unity batch import and compile: exit 0, no CS errors (`turrets_shots\check_final.log`).

## Open issues
- The flame jet's drawn length at close zoom can look longer than its 2.7 reach when the target backs away.
- An empty slot can sit under a decorative tree. Trees are client-side scatter, and the decal draws under the canopy.
- The empty-slot close shot (`turret_after_empty4`) is half hidden by such a tree.
- The pacing long tail (1v1 remnants with many turreted bases) exists on both sides; it is not caused by this change, but it remains.

## Release notes
- Sandbag defences are gone. Every base now shows blue defence slots on the ground outside its walls, each marked with a turret symbol. Click one to build a turret there; saves with sandbags are refunded.
- Two slots beside the gates come with the City perimeter. The four corner slots open at a Tier II base. A slot under a road shows red, and a locked slot shows grey.
- Perimeter turrets are redesigned as concrete and steel emplacements that match the base. Each has a paved pad, team-colour plates, lockers and a floodlight, and a new head for every path and level.
- The anti-infantry path is now a flamethrower. Its flame cone sets infantry alight with damage over time. From level II, napalm tanks give a longer, hotter flame that leaves the ground burning. It keeps a coaxial machine gun.
- The anti-air path now has twin, then quad, flak guns. The anti-vehicle path goes from a shielded cannon to a closed turret, then adds a missile box.
- The AI builds turrets on its defence slots and chooses their paths.
