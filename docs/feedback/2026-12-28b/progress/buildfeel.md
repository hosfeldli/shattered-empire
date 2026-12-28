# Lane buildfeel — progress (2026-12-28b)

Branch `fb/buildfeel` (from feature/unity-client 20f81a85). User: "Also defense visuals need to be improved to better
match the other changes. Additionally building them isn't very easy and it's unrewarding visually."

## B1 — Defence visuals — DONE (client)

**What was weak (before frames, `D:/Projects/se_scratch/fb/buildfeel_shots/raw/def_before`):** every defence stood
alone on a bare pad: a clean, toy-like turret on a concrete plate with two green boxes; field emplacements with nobody
at them; damage only showed as the staged model's own cracks plus smoke, so a chipped and a breached position looked
much the same from the command view.

**Change:** `Cities/CityRenderer.DefenceDress.cs` (new), called from `AuthoredDefense` after the body:
- **Perimeter turrets** (concrete and steel only, the user's earlier rule for base defences, so no sandbags): a steel
  ready-ammo locker with a yellow ammunition band, a four-crate stack, two concrete blast barriers flanking the rear,
  spent brass by the drum (fuel jerrycans on a flamethrower), a two-man crew.
- **Anti-armour, AA battery, artillery:** a camo-net lean-to (four poles, a mottled scrim of overlapping patches and a
  front drape) over the ammunition dump at the rear, crate stacks and a ready rack of shells, a two- or three-man crew.
  **Bunker:** net patches over the roof, crates and a sentry at the rear door. **Watchtower:** crates and a sentry.
  **Sensor post:** a generator with its exhaust, a cable drum, jerrycans and an operator.
- **Damage in three readable steps** (record damage band): *chipped* (spalled chunks at the front foot, a scorch, a
  crate knocked over), *breached* (the net torn down into a heap, crates scattered, a rubble mound against the front,
  a burn scar, no crew), *wrecked* (a second rubble heap on the flank, a wide burn, nothing standing).
- **Crew figures:** new `Part.Crew` (the construction kit's posed figure, `Cn_worker_b`, drawn olive) with a 48-triangle
  stand-in as its GPU LOD past the model LOD distance (`RegisterCrewLods`), so thousands of positions cost little at
  strategic zoom. Excluded from Mire obstacles.
- **No shrubs through defences:** every finished field defence now keeps a foliage clearing (its reach + .22) like the
  slot turrets do (`SyncSlotClearings`); before, bushes and trees grew up through bunkers and gun pits.
- Composed once with the building (cell instances): about a dozen boxes and up to three figures per defence, no
  per-frame work. `-perf-off defdress` turns it off.

## B2 — Building defences is quick, clear and rewarding — DONE (client)

`Session/Commander.BuildFeel.cs` (new) and small hooks in `Commander.Rings.cs`, `Commander.cs` (PointMode),
`Commander.Action.cs` (overlay, hint):
- **Auto-facing:** a build-wheel defence's ghost faces out from your nearest base (15° steps) until you rotate it
  yourself (Q/E as before): no rotating in the usual case.
- **Line snap:** near one of your field defences the ghost lines up beside it (one to three spacings along its row,
  exactly on the row, same facing) with a green guide line from the neighbour. Alt places freely.
- **Drag to place a line:** press, drag and release lays a row of the armed defence at its spacing (up to 12), facing out
  from your base. Every spot is checked by the server as the line moves (green valid, red refused, amber waiting, a
  facing tick on each); the HUD hint shows "4 × Bunker · 660 Materials · 1 refused · release to build". A plain click
  still places one (now on release). The summary says how many went up and why any were refused.
- **Placement feedback:** every accepted placement (single, line, and the one-click slot turret) stamps the spot: a warm
  placement ring that closes onto the footprint in a quarter second and fades (the ghost "settles",
  `CityRenderer.StampPlacement`, drawn in the defence-slot batches), a thud (`cn_place`, synthesized) and a puff of dust.
- **Completion moment:** when a turret, emplacement or AA battery finishes, a beat after the scaffold drops its head
  comes alive: a fast sweep out to each side and back to rest, with a traverse-motor whine and the bolt racked
  (`cn_alive`). The existing completion flash, pale dust and `cn_done` stay.
- Kept: one-click slot turrets, turret ghosts, pale completion dust, rubble clearing on rebuild, the staged build-up
  (survey, foundations, frame, walls, finishing) with workers, sparks and dust. The allybuild rules are untouched
  (all placement still goes through the server's `fieldPreview` / `fieldBuild`; refusals keep their reasons).
- `-perf-off buildfeel` restores the old placement (click on press, no snap, no auto-facing, no stamp, no wake).

## Dev staging

`server/sim/devDefencesScenario.js`: every defence on one field (slot turrets on each path and upgraded, a slot turret
completing ~30 s in, the field defences intact / chipped / breached / wrecked, three under construction, a trench line),
reached through the `fbconstruct` key with `SE_FB_DEFENCES=1` in the server's environment, so the construct capture
group of any player build (before or after) frames each one:
`SE_FB_DEFENCES=1 node tools/fb-shots.mjs --player=<exe> --out=<dir> --scenario=construct`.

## Merge notes
- `CityRenderer.cs`: `Part.Crew` and `Part.Net` appended after `Part.Shrub` (enum and mesh list; test/allruins-2026-12-23.test.js now expects Shrub, Crew, Net, Count); anyone appending a Part must keep the
  mesh order.
- `Commander.cs` PointMode: the fieldBuild branch defers to `FieldPressBegin` (click on release). qamove owns movement and
  routing in the Commander; my edits stay in the placement branch, the overlay call and the mode hint.
- `AudioDirector.Construction`: kinds 5 (placement) and 6 (turret waking). `GameBootstrap.cs`: kind 5 also puffs dust.
- `CityRenderer.Defenses.cs` AnimateTurrets: the wake sweep; upgrade1 may touch turret heads in
  `CityRenderer.UpgradeKit.cs`, which this lane did not edit.
- `GameBootstrap.FeedbackShots.cs`: two extra frames in the construct finisher sequence (3b_wake, 3c_sweep).

## Verification
- Construction/placement test files: 76/76; new staging test 1/1.
- Full `npm test`: 995 tests, 993 pass, 1 fail (the allruins part-table test assumed Shrub was the last Part; updated, it
  and the staging test now pass, 6/6).
- Unity player builds: 4, all 0 errors.
- Screenshots: D:/Projects/se_scratch/fb/buildfeel_shots/pairs/ (before | after sheets) and raw/ (def_before, def_after*,
  walls_before, walls_after; the cons_finish_* frame sequence).
- Walls, gates and trenches look the same as before: this lane dressed turrets, emplacements, bunkers, watchtowers and
  sensor posts.

## Check in Play Mode
- Arm a bunker: the ghost faces away from your base; move next to an existing bunker: it snaps beside it with a guide.
- Drag across open ground: a row of rings (amber, then green/red), the cost at the cursor; release: the row goes up with
  stamps and thuds.
- Watch a slot turret finish: scaffold down, dust, then the head sweeps left, right and settles with a whir and a clack.
- Damage a bunker to ~70 %, ~45 %, ~20 %: chipped, breached, wrecked dressing.

## Release notes
### Gameplay
- Placing defences is quicker: a defence now faces away from your base on its own, lines up beside the defence next to it, and you can drag to lay a whole row of bunkers, emplacements or watchtowers in one go, with each spot checked and the row's cost shown.
### Visuals
- Defences look manned and supplied: crews, ammunition crates and lockers, camo nets over the gun pits, spent brass and jerrycans; damage now reads in three steps, from chipped concrete to a torn-down net and rubble to a burnt-out wreck.
- Finishing a defence is a moment: the placed spot settles with a thud and a puff of dust, and when a turret is built its gun comes alive and sweeps its arc before it settles.
