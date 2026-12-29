# Lane tideclean: progress (2026-12-29)

Branch `fb/tideclean` (from main e81c9d3b). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

The user, shown a close-up of a Black Tide mass form (a Brute) attacking a base: the red-orange glow and the red rings on
the ground "should be removed". The user also dislikes coloured washes on the ground in general.

## Items

| # | Item | Status |
|---|---|---|
| 1 | Find what draws the glow and the rings | done (below) |
| 2 | Remove the ground glow / wash | done |
| 3 | Remove the red ground rings (harmful wind-ups restyled as chevrons) | done |
| 4 | Keep the orange markings on the creatures | done (untouched: they never lit the ground) |
| 5 | Performance no worse | done (fewer batches and lights; FPS below) |
| 6 | Verification | see below |
| 7 | Release notes | below |

## 1. What drew each effect

Found by capture: the base build with `-perf-off fxlights,fireglow,strainring`, then `fxlights` alone, against the plain
base build, on the `fbwallstide` staging (`--scenario=tideclean`, new: the first Brute at a base).

**The red-orange glow (a wash under and round the swarm and the form, lighting the creatures):** three things on top of
each other.
- **Fire heat lights** (the orange part, and most of it). `EffectsRenderer.Flames.SubmitFlameSpotLights`: every fire spot
  (a burning building, a flamer jet, burning ground) near the view submits a pooled point light (`EffectsRenderer.Lights`
  `LightCandidate`), FireColor, range `.45 + 2.4 x spread` (up to 1.65 units, ~40 m round a burning base). The burning base
  under attack lit a wide orange pool over the ground and the swarm, and lit the creatures from below. With
  `-perf-off fxlights` the whole orange pool is gone.
- **Fire-spot ground glow**: `EffectsRenderer.Wildfire.DrawFireGlow` → `AddFlameSpotGlow`, an additive SE/GroundGlow
  decal under each fire spot (the small orange patch left with lights off).
- **The telegraphs' filled red discs** (the red part): `HordeTelegraphs` kind 1 "soft disc" fills under every ring
  (slam/swell/shriek, reticles, the moves' flank, breach, lunge and volley markers). The moves' markers were drawn at
  `Top()` = ground + the Mire field's pile height (`MireBodies.HeapTop`), which under the GPU crowd floats over the
  creatures' feet: the alpha-blended red disc lay over the bodies and tinted them red.
- Not a cause: the creatures' own orange (MireCreature / HordeLit emission) lights nothing; MireForms' `Glow` and the
  maws are on the forms only; MireCrowd's `Heat` only colours burning bodies; BlightNight's flares are pale; the
  corruption (`MireCorruption`, Terrain.shader) is grey.

**The red rings / bands:** `HordeTelegraphs` kind 0 "crisp ring" (and Flank's chevron arcs, which read as smooth bands at
play zoom):
- the ring round the attacked base: the Brute's slam wind-up ring (kind 0 + kind 1 fill, on its aim point) and the
  moves' rings (Flank 6 units across at the weak side, Breach 4.2 on the mound, Volley, Lunge reticle);
- the arc across the lower right: a Flank move's arc of chevrons round the perimeter plus its ring;
- also on the ground, coloured: the strains' rings (`MireStrains.AddRing`, SE/MireStrainRing, a ring of each strain's
  accent round its feet, amber for the Brute: an amber glow under the form) and, for the old pack specials, the halo
  rings (`HordeRenderer.Packs.Halo`, Colossus red); on lane maps a ring on each gate.
- Corrupted ground round hives (`HordeRenderer.RebuildGround`): the advancing front ring was tinted 1.15/1.3/.75 (a
  glowing bile-green band), the Heart's rot redder, and the decal's veins bright bile.

## 2-4. What changed

- **Telegraphs → gradient chevrons** (`Horde/HordeTelegraphs.cs`). No ring and no disc batch is made any more (one
  lane batch instead of three). Every marker uses the lane texture (kind 2, the Tide attack lanes' chevrons; the texture
  code and the gate-lane path are unchanged), at 45 % of the old strength, amber → red as the wind-up fills, the
  segments brightening toward the blow's end and lighting up in turn, a brief flash on landing:
  - **Brute / Delver strike** (`slam` from a strain, the only warning of a blow that hurts): chevrons from the strain in
    to its aim point and on over the ground it hits. New ability key `slamat` (GameBootstrap.Horde passes the strain as
    the origin; before, the ring sat on the aim point only).
  - **Spitter spit, pounce** (hurt): chevrons running in to the target, the last 1.2 + r of the way.
  - **Blows all round** (`slam` of the old Colossus, `swell`, `shriek`, the Delver's `rise` break-out point): six short
    chevrons pointing outward, sliding out to the blow's edge as it fills.
  - **Charge**: its lane, without the fill.
  - **Climb, Delver tunnel trail**: a small chevron along the way (the trail now points toward the Delver's goal, `dig`).
  - **Moves**: Flank has no marker any more (a move, not a blow; its perimeter arc was the red band across the lower right); Breach is chevrons over the line where the mound will
    spill, lit as it fills (rings gone); Lunge keeps its lane (fill, reticle and disc gone); Volley is chevrons running
    in to the targeted structure (both rings gone). Under the crowd the markers lie on the ground (`Top()` no longer lifts
    them to the field's pile height, so they can't wash over the creatures).
  - **Gates**: the gate ring is gone; the approach chevrons are unchanged.
- **Strain rings removed** (`Horde/MireStrains.cs`; `Resources/Shaders/MireStrainRing.shader` deleted). The strains keep
  their accent seams, eyes and rim. `PerfFlags.OffStrainRing` (`-perf-off strainring`) is left in PerfFlags (shared file)
  but now does nothing.
- **Pack specials' halo rings** no longer made (`Horde/HordeRenderer.Packs.cs`).
- **Fire light: left standard** (the user, 2026-12-29: "We'll leave the fire standard"). A `TideCalm` switch that shrank
  fire heat lights and dropped fire-spot ground glows in Blight matches was tried (stills `after1`, `after2`, `final`)
  and reverted: `EffectsRenderer.*` is identical to main. The orange part of the old glow (a burning base's heat light) stays.
- **Corrupted ground** (`Horde/HordeRenderer.cs`): front ring tint .9/.9/.88 at .4 (a fading edge, not a glowing band),
  the Heart's rot .85 (a little darker, not redder), veins dull (.24/.25/.15 at .6, were .62/.74/.2 at .8).
- **Kept**: the creatures' orange markings, the forms' accent glow and maws, the fires themselves, the night flares.
- Capture: `--scenario=tideclean` (`tools/fb-shots.mjs`, `GameBootstrap.RcPolishShots.cs`): the first Brute followed as in
  tidespecials, then close / mid / far by day with "FB-SHOTS tideclean fps <zoom>" lines, the same by night, then three
  frames of wind-up markers as they fill (`HordeTelegraphs.TryFilling`).

## Merge notes

- `HordeTelegraphs.cs`: airflight may reuse the lane-chevron path. Untouched: `Texture()` (kind 2), `Batch()`, `Mat()`,
  the gate chevrons in `Gates()`. Rewritten round them: `Begin` (new `slamat`, `dig`), `Update`, `Moves`, `Draw`,
  `Dispose`, new `Chevrons()`, `Burst()`, `TryFilling()`; the `rings` / `fills` batches are gone.
- `GameBootstrap.Horde.cs`: two one-line edits (`slamat`, `dig`).

## Verification

- Unity player build (Mono, BuildScript.BuildWindows): succeeded, 0 errors, no new warnings in the touched files (builds after1, after2, final).
- Server: Horde/Blight/Mire tests `node --test test/blight-*.test.js test/horde-*.test.js test/mire-*.test.js`: 109/109 pass.
  Full `npm test` (ran once before the coordinator dropped it): 1058/1058 pass; `test:load` 1/1 pass. (Server code is unchanged.)
- Stills (`--scenario=tideclean`, fbwallstide, 1920x1080 High), in `D:/Projects/se_scratch/fb/tideclean_shots/`:
  before `before/tc_brute_{close,mid,far}[_night].png`, after `after2/…` (and `final/…` with the last narrowing),
  side by side `compare/brute_*_before_after.jpg`, wind-up markers `after2/tc_tele_{0,1,2}.png`. Diagnostics:
  `diag_lights/` (base, -perf-off fxlights,fireglow,strainring) and `diag_fxlights/` (base, -perf-off fxlights).
- FPS (avg over 4 s, close / mid / far; the PC was shared with other lanes' Unity builds, so runs swing ±30): base runs
  49/43/50, 35/38/14, 55/50/46, 98/99/94, 98/97/69; after runs 28/32/29, 47/49/59, 40/46/40, 78/80/68, 104/104/87. In the
  two quiet back-to-back pairs: base 98/99/94 then after 104/104/87; after 78/80/68 then base 98/97/69. No measurable
  change either way within the noise; the work removed (2 ring/disc draws, 5 strain-ring draws, pack halos)
  can only make frames cheaper. (These FPS runs included the reverted fire change.)

## Open decisions

- Marker strength `Subtle = .45` and widths: under a dense crowd the chevrons are faint; raise if the Brute's blow
  becomes hard to read (the form's rear-up still telegraphs it).
- The strain rings were the user's earlier request ("special units are hard to distinguish"); now removed per this
  feedback; the accent seams/eyes/rim remain.
- The dark red footprint under the attacked building is the base presentation's apron (team colour), not the Tide; untouched.

## Release notes

### Black Tide
- The Black Tide no longer floods the ground with a red-orange glow or paints red rings around its attacks.
- Its attacks are now marked by faint chevrons pointing where the blow will land, in place of red rings and filled discs, and the strains no longer stand in coloured rings.
