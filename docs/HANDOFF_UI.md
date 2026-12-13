# Handoff: visual fidelity agent to UI/UX agent

- **Date:** 2026-12-12
- **Scope:** what the visual fidelity pass (0.8.0) touched in UI and in-world feedback, what it left alone, and the
  art direction the interface should match. Details of the rendering work are in
  [WORLD_VISUAL_PASS.md](WORLD_VISUAL_PASS.md#visual-fidelity-pass-080).

## UI changes made (finished, consistent)

- `unity/Assets/ShatteredEmpires/Runtime/UI/SettingsView.cs`, `GraphicsTab`: two new rows after Post-processing:
  - **Ambient occlusion**: a segmented Off / On / High control bound to `GameSettings.AmbientOcclusion` (0/1/2);
  - **Depth of field**: a switch bound to `GameSettings.DepthOfField`.

  Both go through the existing `Knob(...)`, so changing one sets the preset to Custom. The note under the section
  was extended to explain them. Restyle or move them freely; keep the `GameSettings` bindings.
- `GameSettings.cs`: the two knobs and preset values (Low/Medium off; High: AO 1 and DoF on; Ultra: AO 2 and DoF on).
  Players who saved settings before this get their preset's value.
- `GameBootstrap.ApplyQuality` passes them to `Atmosphere.ApplyQuality(ao, postProcessing && dof, shadowQuality)`.

## In-world feedback: not touched

Selection circles, stance rings, health readouts, order lines and markers, badges and placement ghosts were **not
changed**. They live in `Military/UnitRenderer.Readability.cs`, `UnitRenderer.Stance.cs`, `UnitRenderer.Badges.cs`
and the HUD. Two rendering changes affect how they read:
- **SSAO** (High and Ultra) adds soft contact shade on the ground around units and buildings. Rings drawn with
  `SE/InstancedLit` or overlays in the opaque queue are darkened slightly where they meet models. Emissive or
  unlit markers drawn in the transparent queue are not affected. If a ring looks muddy, move it to the transparent
  queue or give it a little emission rather than brightening its albedo.
- **The unit rim** (`SE_UnitRim`, surfaces 6 and 8 only) gives troops and vehicles a faint cool edge from zoom 6
  outward. It is subtle and is not a selection cue; selection should still be read from the ring.

## Camera: the split

I changed only camera **feel** in `Camera/RtsCamera.cs`:
- the zoom tilt (`ZoomTilt`, 7 degrees, applied between zoom 32 and 5 inside `Pitch`);
- rotational shake.

Shake is now requested by proximity through `EffectsRenderer.ShakeAt`. `GameBootstrap` sets `fx.ViewFocus` and
`fx.ViewDistance` each frame. No input handling, key bindings or public camera API were changed: `Update`, `Apply`,
`JumpTo`, `FocusTile`, `TryGround`, `ToScreen` and the fields are the same. Camera controls and input are yours.

## Unfinished visual-side items you may meet

- Nothing UI-side is half done.
- I had proposed polishing the selection circles (a soft inner glow, a thicker band at strategic zoom, a short
  pulse when an order is acknowledged), but did not start. It is yours now.

## Art direction for the interface

- **Mood:** grounded modern military, overcast-temperate daylight. The image is graded with slightly cool shadows,
  warm highlights and low saturation (−5 to −15). Grey-green landscape, concrete and steel bases.
- **Palette:** the UI should sit on the cool side of the grade:
  - desaturated slate and gunmetal panels;
  - one warm accent (amber/brass, close to the sun tint `#FFF2DE` / fire `#FF9E47`) for primary actions and
    warnings;
  - team colours kept for ownership only.
  Avoid saturated blues, which compete with the sky rim on units. Avoid pure white text on bright ground. The
  vignette darkens the corners close in (up to 15 %), so corner HUD panels need their own backing.
- **Glow:** bloom is now stronger (intensity .1, threshold 1.35). In-world markers with HDR emission above about
  1.3 will bloom. Keep marker emission at or below 1.2 unless a glow is wanted, such as an attack reticle.
- **Depth of field:** in the low close view, everything beyond about one zoom length behind the focus is blurred.
  World-space labels on far units will blur there; screen-space HUD is unaffected.
- **Fonts:** unchanged. Keep the existing UI fonts in `Runtime/Resources/Fonts`; I made no typography changes.
