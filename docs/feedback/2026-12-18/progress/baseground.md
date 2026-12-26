# baseground: one paving scheme for the base

Lane `fb/baseground` (cut from 8f2cb951). The user asked: "Improve the ground and roads of the base so that it feels more cohesive."

## Why it looked patchy

The base floor was built from several systems that were never tuned together:

- **Foundation.** A grid of grey concrete panels whose tones varied per panel, crossed by tyre-smear lines.
- **Dirt rings.** Hex-ish jagged dirt aprons ringed the foundation and the plots.
- **Plot borders.** Salmon/team-washed plot rims stood out against everything else.
- **Spokes.** The HQ spokes were concrete strips that overlapped the asphalt ring road instead of joining it.
- **Road colour.** The ring road and trunk roads used a different grey from the spokes, so they looked pasted on.
- **Scuffs.** Tan scuff decals sat on top of the paving.
- **Edge.** The terrain apron stopped in a hard line where the base met the grass.

## What changed (client only, visual only)

All new work sits behind the scheme switch in `CityRenderer.BaseGround.cs`. `-perf-off baseground` brings back the old look for A/B tests.

**Materials and shading**
- Four materials: concrete for aprons and the plaza, asphalt for roads, compacted gravel for the hardstand, and paint.
- Surfaces in the scheme carry a new bit (256 without the road bit 128), and `SE_BaseYard2` in `SEBaseYard.hlsl` shades them:
  - concrete in a single tone, with joints that fade with distance, cracks and oil;
  - asphalt with aggregate, cracks and patches, and on lanes, wheel paths, white edge lines, a dashed centre line and a gutter;
  - gravel with stones, compacted tyre tracks and damp patches;
  - chipped paint.
- Biome response through `_SE_YardLook`: snow lies on the yard in boreal (lightly in highland), wetland yards are damp, and the gravel tone follows the biome.

**Hardstand and plaza**
- `BaseHardstand` replaces the gridded foundation and the dirt rings.
- One gravel hardstand fills the area inside the wall. Its edge fades out over a worn band, with loose stones and tyre tracks running into the terrain apron (`Terrain.shader`). The apron radius was widened so the fade meets the wall.
- Around the HQ: a concrete plaza with a kerb, a drain ring, a painted ring with a faint team tint, and lamps.

**Roads**
- **Spokes.** `DockingSpoke` turns each HQ spoke into an asphalt service lane with kerbs and chevrons. It meets the ring road in a plain asphalt junction box instead of overlapping it.
- **Shared asphalt.** The ring road, trunk roads, aprons and approaches all use the same asphalt (`RoadAsphalt`).
- **Lanes.** Ring lanes are drawn in longer segments, so the centre dashes run evenly.
- **Causeways.** Under the scheme they are asphalt, with paved ends.
- **Verges.** Concrete kerbs in the same family as the aprons.

**Plots**
- **Built plots** (`SocketPadV2`): a concrete apron, a kerb, a white lot line, the facility accent as two small ticks, and the hazard threshold.
- **Open plots** (`OpenSocketV2`): bright concrete with a thick white outline, a dashed team line, a white build cross and team-lit corner lamps. They still stand out.
- **Locked plots** (`LockedSocketV2`): gravel with a dashed white survey line.
- **Facility paint.** The barracks drill yard, the motor works turntable and the vehicle pad use white-mixed paint instead of raw team colour.
- **Old perimeter.** The old gravel band from the base perimeter is drawn only when the scheme is off.

**Craters**
- A new `PavedMark` pass (ColorMask 0) writes stencil bit 16 for paved scheme surfaces. Craters on concrete and asphalt keep the paved look. Craters on the gravel hardstand show as earth.

**Cache**
- The base compose cache key now includes the scheme flag and the biome.

## Capture tooling (committed separately)

- **Server staging.** `server/sim/devBaseGroundScenario.js` stages `fbbase1`, `fbbase2` and `fbbase3` (tiers 1 to 3, with roads to nearby cities and a point site, and walls at tiers 2 and 3).
- **Capture command.** `node tools/fb-shots.mjs --scenario=base` shoots group `baseground` with 7 views per tier in temperate, autumn and boreal.

## Screenshots

`D:\Projects\se_scratch\fb\baseground_shots\`
- `before\` and `after\`: 63 PNGs each, as `bg_<biome>_l<tier>_<view>.png`.
- `pairs\`: side-by-side sheets, before on the left.
- `picks\`: release-note JPGs.

## Performance

The stress test ran at 1920x1080 with 8 civs, 8,000 units and 4,000 buildings, alternating the before and after players. Figures are SCALE segment fps.

The machine was shared with other lanes, so load varied between runs. Runs 1–3 overlapped other work. Runs 4–5 had a quiet machine:

| run | far | middle | close |
|---|---|---|---|
| before4 | 36.2 | 29.7 | 24.8 |
| after4 | 37.3 | 32.2 | 33.6 |
| before5 | 36.9 | 31.8 | 32.9 |
| after5 | 39.7 | 32.9 | 32.7 |

Runs 1–3 (busy machine):

| | far | middle | close |
|---|---|---|---|
| before | 30.1, 28.9, 26.5 | 24.1, 23.1, 24.2 | 24.3, 24.7, 28.9 |
| after | 28.8, 27.0, 39.7 | 24.3, 23.8, 34.8 | 24.4, 28.5, 36.6 |

The frame-rate differences are within noise, and no regression is visible. The `-perf-off baseground` runs fell in load swings (42.5 and 26.9 far), so they are not a usable control.

At far zoom the counters rise slightly: about 20–70 more draw calls, 5–80 more setpass, and up to 1–2M more triangles. Most of this is the new PavedMark stencil pass and the hardstand edge band.

## Open issues

- **Junction boxes.** Where spokes meet the ring road they still read as round asphalt patches at combat zoom.
- **Stepped verges.** Where access roads join the ring road, the compound road network's verge pieces step in places. That geometry was left as it was.
- **Dark squares by the plots.** These appear in both before and after shots, at one outer corner of each plot. They look like turret-lane pads and were not touched.
- **Wall gates.** At the gates, the road crosses a short gravel gap under the wall.

## Release notes

- The base floor is now one scheme: a compacted gravel hardstand with tyre tracks, concrete aprons with kerbs, and asphalt roads with white edge lines and dashed centre lines.
- HQ spokes are now asphalt service lanes that join the ring road at junction boxes. Ring road, trunk roads and causeways share one asphalt.
- Plot borders now use white lot lines and kerbs, with the team colour only as a faint accent. Open plots keep a bright outline and build cross.
- The base edge now fades into the terrain through a worn gravel verge with loose stones and tyre tracks, instead of a hard line.
- Base yards follow the biome: snow drifts in boreal and highland, damp patches in wetland, and the gravel tone matches the land.
