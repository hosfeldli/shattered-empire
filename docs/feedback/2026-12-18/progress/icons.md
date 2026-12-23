# Smooth unit icons, appearing further out (fb/icons, 2026-12-23)

The user: "The icons in game are glitchy, smooth them out so they don't jolt, and increase the level where they appear." These are the zoomed-out unit icons from fb/readable (0.13.0, 1142373).

## Sources of jolting found

The 0.13.0 icons (`UnitRenderer.Icons.cs`) were rebuilt from scratch every frame:

- **Grid clustering.** Units were binned into a grid of screen-sized cells, and the cell size changed with every zoom step. An icon jumped whenever a unit crossed a cell edge, and the whole layout reshuffled while zooming.
- **Hard merge test.** Bins merged when their centres were closer than one cell, with no hysteresis. A group near that distance flickered between one icon and two, and its count flicked with it.
- **Centre jumps.** A group's icon sat at the instantaneous centre of its members, so it jumped when a member joined or left.
- **Rows.** Rows of class icons (a mixed army standing together) were laid out from a coarse grid and ordered by the unit loop. They split and reshuffled as units moved.
- **Size steps.** The icon size stepped with the count.
- **Draw order.** Overlapping icons drew in cluster-creation order, which followed the unit loop, so they could swap.
- **Zoom fade.** The fade was a smooth function of zoom, but a mouse-wheel step jumps the zoom, so the fade could pop in one frame.
- **Not a cause:** icon positions. They already came from the units' smoothed draw positions (squad points, interpolated vehicles and aircraft). The shader does no snapping.

## Fixes (`UnitRenderer.IconTracks.cs`)

Each icon is now a track that lives across frames.
- **Hysteresis on membership.** A unit stays in its track while it is within the track's keep radius, 1.45 times the join radius. Two tracks of one owner, class and selection merge only when their centres come within .85 of a cell.
- **Merge and split glide.**
  - Merge: the absorbed icon glides into the survivor while fading out.
  - Split: a unit that leaves starts its own track at the group's drawn position, then glides out while fading in. That is the cross-fade.
- **Easing.** The drawn position, row offset and size ease toward their targets (about 90 ms), and icons fade in and out over .18 s. Nothing snaps, and the size changes continuously.
- **Rows.** Each row is held by an anchor track. Last frame's anchors stay anchors, and members keep their row until they are well clear of it. Rows are ordered by class, then by track, at most six to a row, and never chain into one long line.
- **Draw order.** Icons draw in track order, which is stable for a track's lifetime.
- **Zoom fade.** The fade also eases over time (.2 s for a full fade), so wheel steps glide.
- **Before shots.** `-perf-off iconsmooth` restores 0.13.0 exactly: grid clusters and the old thresholds.

## Where they appear

Measured as camera distance:

| | Icons start fading in | Icons fully opaque | Team rings |
|---|---|---|---|
| Old (0.13.0) | 17 | 32 | in 6.5–11, out as the icons arrive (17–32) |
| New | **30** | **46** | in 6.5–11, full until 30, out as the icons arrive (30–46) |

- The 3D models now carry the whole mid range (operational zoom 22 shows models and rings only).
- The icons are still fully opaque before 52, the strategic level where the models stop drawing.
- The team rings fade out exactly as the icons fade in, so there is no gap where neither shows.

## Captures

Command: `node tools/fb-shots.mjs --scenario=icons --only=icons`, with `--perf-off=iconsmooth` for the before run. It uses the fbreadable three-sided fight, 1920×1080.

Shots are in `D:/se_ffapace/shots/icons_before` and `/icons_after`:
- `icons_zoom_{14,22,30,38,46,60,100}`;
- still-camera frame sequences at zoom 56, four frames a second: `icons_move_NN` (your army driving off), `icons_split_NN` (half of it peeling away), `icons_merge_NN` (it rejoining);
- `icons_zoomout_NN`: zoom 24 to 60 over 8 s.

Flicker is counted as frame-to-frame changes in the number of icons drawn. Each one is a group flipping between one icon and two, or a pop:

| Sequence | Before | After |
|---|---|---|
| Army moving (4 s) | 26 | 4 |
| Split (4 s) | 36 | 2 |
| Merge (4 s) | 32 | 2 |
| Zoom out across the fade (8 s) | 39 | 19 (icons first appear in it) |

**Cost.** FB-SHOTS perf icons lines, unit build in ms (icons included):

| Zoom | 22 | 38 | 46 | 70 | 140 |
|---|---|---|---|---|---|
| Before | 13.2 | 2.11 | 1.49 | .59 | .57 |
| After | 11.8 | 1.11 | 1.06 | .51 | .48 |

There is no regression. The frame rate in the before run (22–27) was lower than in the after run (36–47) because another lane was building at the time, so compare the build times rather than fps.

## Tests

- `npm test`: 840 of 841 passed, 1 skipped, 0 failed.
- The Windows player build compiled with 0 CS errors.

## Release notes

Interface
- Unit map icons no longer jolt: each icon now glides with its units, groups merge and split smoothly with a short cross-fade instead of flickering at the edge, and icon sizes and draw order stay steady.
- Unit map icons now appear only further out (from camera distance 30, fully shown by 46; was 17 to 32), so you see the actual soldiers and vehicles with their team rings through the whole middle zoom range.
